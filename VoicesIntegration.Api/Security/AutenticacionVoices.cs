using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using VoicesIntegration.Application.Abstractions.Auditoria;
using VoicesIntegration.Application.Abstractions.Usuarios;
using VoicesIntegration.Application.Features.Usuarios;
using VoicesIntegration.Domain.Auditoria;
using VoicesIntegration.Domain.Usuarios;

namespace VoicesIntegration.Api.Security;

// Login con cookie + API Key para sistemas, permisos por rol y token anti-CSRF.
public static class AutenticacionVoices
{
    public const string CookieScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    public const string CookieNombre = "voices_sesion";
    public const string HeaderCsrf = "X-XSRF-TOKEN";
    public const string LimiteLogin = "login";

    // Politicas (quien puede que). Las personas ademas necesitan la PAGINA (la API Key no tiene paginas).
    public const string Consulta = "Consulta";           // ver recuperacion: pagina RECUPERAR (cualquier rol) o API Key
    public const string Operador = "Operador";           // recuperar: ROOT/ADMIN/OPERADOR con pagina RECUPERAR, o API Key
    public const string Admin = "Admin";                 // usuarios: ROOT/ADMIN con pagina USUARIOS
    public const string Auditoria = "Auditoria";         // auditoria: ROOT/ADMIN con pagina AUDITORIA
    public const string Root = "Root";                   // mantenimiento: solo root
    public const string AdminOSistema = "AdminOSistema"; // diagnosticos: ROOT/ADMIN o API Key
    public const string Estado = "Estado";               // estado del sistema: cualquiera con sesion (sin cambio pendiente) o API Key
    public const string Sesion = "Sesion";               // cualquiera con sesion (aunque deba cambiar contrasena)

    private static string CacheKey(int id) => "sesion:" + id.ToString(CultureInfo.InvariantCulture);

    public static IServiceCollection AddAutenticacionVoices(this IServiceCollection services, IConfiguration config)
    {
        var soloHttps = config.GetValue<bool>($"{SecurityOptions.SectionName}:CookieSoloHttps");
        var secure = soloHttps ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
        var usuarios = config.GetSection(UsuariosOptions.SectionName).Get<UsuariosOptions>() ?? new UsuariosOptions();

        services.AddMemoryCache();
        // Llaves que firman/cifran la cookie: en disco (cifradas con DPAPI de la maquina) para que las sesiones sobrevivan a un reinicio
        var carpetaLlaves = config[$"{SecurityOptions.SectionName}:CarpetaLlaves"]
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "VoicesIntegration", "llaves");
        var dp = services.AddDataProtection().SetApplicationName("VoicesIntegration")
            .PersistKeysToFileSystem(new DirectoryInfo(carpetaLlaves));
        if (OperatingSystem.IsWindows()) dp.ProtectKeysWithDpapi(protectToLocalMachine: true);

        services.AddAuthentication(CookieScheme)
            .AddCookie(CookieScheme, o =>
            {
                o.Cookie.Name = CookieNombre;
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Strict;
                o.Cookie.SecurePolicy = secure;
                o.Cookie.IsEssential = true;
                o.ExpireTimeSpan = TimeSpan.FromMinutes(usuarios.MinutosInactividad);
                o.SlidingExpiration = true;
                o.Events = new CookieAuthenticationEvents
                {
                    // Es una API: nada de redirigir a una pagina de login, solo 401 / 403
                    OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; },
                    OnRedirectToAccessDenied = AccesoNegadoAsync,
                    OnValidatePrincipal = ValidarSesionAsync
                };
            })
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.Scheme, null);

        static bool SinCambioPendiente(AuthorizationHandlerContext c) => !c.User.DebeCambiarContrasena();
        static Func<AuthorizationHandlerContext, bool> ConPagina(string pagina) =>
            c => !c.User.DebeCambiarContrasena() && (c.User.IsInRole(Roles.Sistema) || c.User.TienePagina(pagina));

        services.AddAuthorizationBuilder()
            .AddPolicy(Consulta, p => p.AddAuthenticationSchemes(CookieScheme, ApiKeyAuthenticationHandler.Scheme)
                .RequireRole(Roles.Root, Roles.Admin, Roles.Operador, Roles.Consulta, Roles.Sistema).RequireAssertion(ConPagina(Paginas.Recuperar)))
            .AddPolicy(Operador, p => p.AddAuthenticationSchemes(CookieScheme, ApiKeyAuthenticationHandler.Scheme)
                .RequireRole(Roles.Root, Roles.Admin, Roles.Operador, Roles.Sistema).RequireAssertion(ConPagina(Paginas.Recuperar)))
            .AddPolicy(Admin, p => p.AddAuthenticationSchemes(CookieScheme)
                .RequireRole(Roles.Root, Roles.Admin).RequireAssertion(ConPagina(Paginas.Usuarios)))
            .AddPolicy(Auditoria, p => p.AddAuthenticationSchemes(CookieScheme)
                .RequireRole(Roles.Root, Roles.Admin).RequireAssertion(ConPagina(Paginas.Auditoria)))
            .AddPolicy(Root, p => p.AddAuthenticationSchemes(CookieScheme)
                .RequireRole(Roles.Root).RequireAssertion(SinCambioPendiente))
            .AddPolicy(AdminOSistema, p => p.AddAuthenticationSchemes(CookieScheme, ApiKeyAuthenticationHandler.Scheme)
                .RequireRole(Roles.Root, Roles.Admin, Roles.Sistema).RequireAssertion(SinCambioPendiente))
            .AddPolicy(Estado, p => p.AddAuthenticationSchemes(CookieScheme, ApiKeyAuthenticationHandler.Scheme)
                .RequireAuthenticatedUser().RequireAssertion(SinCambioPendiente))
            .AddPolicy(Sesion, p => p.AddAuthenticationSchemes(CookieScheme).RequireAuthenticatedUser());

        // Token anti-CSRF: la pantalla lo recibe en JSON y lo manda en el header X-XSRF-TOKEN (la cookie de apoyo es HttpOnly)
        services.AddAntiforgery(o =>
        {
            o.HeaderName = HeaderCsrf;
            o.Cookie.Name = "voices_af";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = secure;
            o.SuppressXFrameOptionsHeader = true;   // ya lo pone CabecerasSeguridad
        });

        return services;
    }

    // Limite de intentos de login por IP (ademas del bloqueo por usuario en la base).
    // Con VPN varias personas pueden salir con la MISMA IP: por eso es holgado (Security:LoginPorMinutoPorIp, 30 por defecto).
    public static void AgregarLimiteLogin(this Microsoft.AspNetCore.RateLimiting.RateLimiterOptions o, int porMinuto) =>
        o.AddPolicy(LimiteLogin, ctx => RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress?.ToString() ?? "sin-ip",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = Math.Clamp(porMinuto, 5, 1000), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));

    public static async Task IniciarSesionAsync(HttpContext ctx, Usuario u, DateTimeOffset? inicio = null)
    {
        var principal = ClaimsVoices.Crear(u, inicio ?? DateTimeOffset.UtcNow);
        await ctx.SignInAsync(CookieScheme, principal, new AuthenticationProperties { IsPersistent = false, AllowRefresh = true });
        ctx.User = principal;
        OlvidarSesion(ctx, u.IdUsuario);
    }

    public static async Task CerrarSesionAsync(HttpContext ctx)
    {
        await ctx.SignOutAsync(CookieScheme);
        ctx.User = new ClaimsPrincipal(new ClaimsIdentity());
    }

    // Token anti-CSRF para la identidad actual (cambia al entrar y al salir)
    public static string TokenCsrf(HttpContext ctx) =>
        ctx.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(ctx).RequestToken!;

    // Tras cambiar un usuario desde administracion: su sesion se revisa en la siguiente peticion
    public static void OlvidarSesion(HttpContext ctx, int idUsuario) =>
        ctx.RequestServices.GetRequiredService<IMemoryCache>().Remove(CacheKey(idUsuario));

    private sealed record EstadoSesion(Guid Sello, bool Activo, string Rol, string Permisos);

    // En cada peticion (con 30 s de cache): el usuario sigue activo, con el mismo rol y el mismo sello, y la sesion no se paso de horas.
    // Si no: se cierra la sesion (bloqueado, rol cambiado, contrasena restablecida, "cerrar sesiones").
    private static async Task ValidarSesionAsync(CookieValidatePrincipalContext ctx)
    {
        var p = ctx.Principal!;
        var http = ctx.HttpContext;
        var o = http.RequestServices.GetRequiredService<IOptions<UsuariosOptions>>().Value;
        var id = p.IdUsuario();
        string? motivo = null;

        if (id is null || !long.TryParse(p.FindFirstValue(ClaimsVoices.Inicio), out var inicio))
            motivo = "Sesión con formato viejo.";
        else if (DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(inicio) > TimeSpan.FromHours(o.HorasMaximasSesion))
            motivo = $"La sesión pasó de {o.HorasMaximasSesion} horas.";
        else
        {
            var cache = http.RequestServices.GetRequiredService<IMemoryCache>();
            var estado = await cache.GetOrCreateAsync(CacheKey(id.Value), async e =>
            {
                e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30);
                var u = await http.RequestServices.GetRequiredService<IUsuarioRepository>().ObtenerPorIdAsync(id.Value, false, http.RequestAborted);
                return u is null ? null : new EstadoSesion(u.Sello, u.Activo, u.Rol, u.Permisos);
            });
            if (estado is null) motivo = "El usuario ya no existe.";
            else if (!estado.Activo) motivo = "El usuario fue desactivado.";
            else if (estado.Rol != p.FindFirstValue(ClaimTypes.Role)) motivo = "Le cambiaron el rol.";
            else if (estado.Rol != Roles.Root && estado.Permisos != p.FindFirstValue(ClaimsVoices.Paginas)) motivo = "Le cambiaron las páginas.";
            else if (estado.Sello.ToString("N") != p.FindFirstValue(ClaimsVoices.Sello)) motivo = "Contraseña cambiada o sesiones cerradas.";
        }

        if (motivo is null) return;

        ctx.RejectPrincipal();
        await ctx.HttpContext.SignOutAsync(CookieScheme);
        var actor = new Actor(p.Identity?.Name, id, http.Actor().Ip, http.Actor().Navegador);
        await http.RequestServices.GetRequiredService<IAuditoria>().RegistrarAsync(
            new EventoAuditoria(actor, AccionesAuditoria.SesionCerrada, ResultadosAuditoria.Ok, Detalle: motivo));
    }

    private static async Task AccesoNegadoAsync(RedirectContext<CookieAuthenticationOptions> ctx)
    {
        var http = ctx.HttpContext;
        await http.RequestServices.GetRequiredService<IAuditoria>().RegistrarAsync(new EventoAuditoria(http.Actor(),
            AccionesAuditoria.AccesoNegado, ResultadosAuditoria.Negado, $"{http.Request.Method} {http.Request.Path}",
            http.User.DebeCambiarContrasena() ? "Debe cambiar su contraseña primero." : "Su rol o sus páginas no le dan permiso."));
        // Sin cuerpo: con API Key tambien responde el otro esquema y no se puede escribir dos veces
        http.Response.StatusCode = StatusCodes.Status403Forbidden;
    }
}
