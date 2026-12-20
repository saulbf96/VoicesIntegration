using System.Security.Claims;
using Microsoft.Extensions.Caching.Memory;
using VoicesIntegration.Application.Abstractions.Configuracion;
using VoicesIntegration.Domain.Usuarios;

namespace VoicesIntegration.Api.Security;

// Mantenimiento de la pantalla: lo prende/apaga root desde Usuarios (TBL_CONFIGURACION_VOICES).
// Tambien cuenta el archivo MANTENIMIENTO-RECUPERAR.txt en la carpeta del sitio (como antes, por si no hay pantalla).
// Activo: solo root usa la pantalla; los demas ven el mensaje y la API les responde 503. El webhook sigue igual.
public static class MantenimientoVoices
{
    public const string Archivo = "MANTENIMIENTO-RECUPERAR.txt";
    public const string MensajePorDefecto = "Estamos actualizando el sistema. Intenta en otro momento.";
    private const string CacheKey = "mantenimiento";

    public static async Task<EstadoMantenimiento> EstadoAsync(HttpContext ctx)
    {
        var cache = ctx.RequestServices.GetRequiredService<IMemoryCache>();
        return (await cache.GetOrCreateAsync(CacheKey, async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(5);
            if (DelArchivo(ctx.RequestServices.GetRequiredService<IWebHostEnvironment>()) is { } m)
                return new EstadoMantenimiento(true, m, null, "archivo");
            try
            {
                var bd = await ctx.RequestServices.GetRequiredService<IMantenimientoRepository>().LeerAsync(CancellationToken.None);
                return bd.Activo ? bd with { Mensaje = bd.Mensaje ?? MensajePorDefecto } : bd;
            }
            catch (Exception ex)
            {
                // Si la base no responde no se bloquea la pantalla por esto (el health ya lo avisa)
                ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Mantenimiento").LogWarning(ex, "No se pudo leer el mantenimiento");
                return EstadoMantenimiento.Apagado;
            }
        }))!;
    }

    public static void Olvidar(HttpContext ctx) => ctx.RequestServices.GetRequiredService<IMemoryCache>().Remove(CacheKey);

    public static bool EsRoot(this ClaimsPrincipal p) => p.IsInRole(Roles.Root);

    public static IResult Rechazo(string? motivo) =>
        Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "En mantenimiento", detail: motivo ?? MensajePorDefecto);

    // Subir / insertar: nadie mas que root mientras haya mantenimiento (tampoco la API Key)
    public static async ValueTask<object?> SoloRootEnMantenimiento(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var m = await EstadoAsync(ctx.HttpContext);
        return m.Activo && !ctx.HttpContext.User.EsRoot() ? Rechazo(m.Mensaje) : await next(ctx);
    }

    // Con mantenimiento, las personas (menos root) no usan la API; si pueden ver /api/auth/* y /api/mantenimiento
    public static IApplicationBuilder UseMantenimiento(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var ruta = ctx.Request.Path;
        if (ruta.StartsWithSegments("/api") && !ruta.StartsWithSegments("/api/auth") && !ruta.StartsWithSegments("/api/mantenimiento")
            && ctx.User.Identity?.IsAuthenticated == true && ctx.User.Identity.AuthenticationType == AutenticacionVoices.CookieScheme
            && !ctx.User.EsRoot())
        {
            var m = await EstadoAsync(ctx);
            if (m.Activo)
            {
                await Rechazo(m.Mensaje).ExecuteAsync(ctx);
                return;
            }
        }
        await next();
    });

    private static string? DelArchivo(IWebHostEnvironment env)
    {
        var ruta = Path.Combine(env.ContentRootPath, Archivo);
        if (!File.Exists(ruta)) return null;
        try
        {
            var texto = File.ReadAllText(ruta).Trim();
            return string.IsNullOrEmpty(texto) ? MensajePorDefecto : texto.Length <= 500 ? texto : texto[..500];
        }
        catch (IOException) { return MensajePorDefecto; }
        catch (UnauthorizedAccessException) { return MensajePorDefecto; }
    }
}
