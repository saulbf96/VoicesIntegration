using Microsoft.Extensions.Options;
using VoicesIntegration.Api.Security;
using VoicesIntegration.Application.Abstractions.Auditoria;
using VoicesIntegration.Application.Abstractions.Configuracion;
using VoicesIntegration.Application.Features.Usuarios;
using VoicesIntegration.Domain.Auditoria;
using VoicesIntegration.Domain.Usuarios;

namespace VoicesIntegration.Api.Endpoints;

// Entrar, salir (boton o inactividad), cambiar mi contrasena, paginas vistas y el mantenimiento. Todo a la auditoria.
public static class AuthEndpoints
{
    public sealed record LoginRequest(string? Usuario, string? Contrasena);
    public sealed record LogoutRequest(string? Motivo);
    public sealed record CambiarContrasenaRequest(string? Actual, string? Nueva);
    public sealed record VistaRequest(string? Pagina);
    public sealed record MantenimientoRequest(bool Activo, string? Mensaje);

    public sealed record UsuarioSesion(int Id, string Usuario, string Nombre, string Rol, IReadOnlyList<string> Paginas, bool DebeCambiar);
    public sealed record MantenimientoDto(bool Activo, string? Mensaje, DateTime? Fecha, string? Por);
    public sealed record SesionResponse(bool Autenticado, UsuarioSesion? Usuario, string Csrf, int MinutosInactividad, MantenimientoDto Mantenimiento);

    // Las paginas que la pantalla avisa que se abrieron
    private static readonly string[] Vistas = ["recuperar", "usuarios", "auditoria", "cambiar-contrasena", "mantenimiento"];

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/auth").WithTags("Sesión");

        g.MapGet("/sesion", async (HttpContext ctx, IOptions<UsuariosOptions> o) => Results.Ok(await SesionAsync(ctx, o.Value)))
            .AllowAnonymous();

        g.MapPost("/login", async (LoginRequest r, HttpContext ctx, UsuariosService svc, IAuditoria auditoria, IOptions<UsuariosOptions> o, CancellationToken ct) =>
        {
            if (ctx.User.Identity?.IsAuthenticated == true)
                await AutenticacionVoices.CerrarSesionAsync(ctx);

            var res = await svc.LoginAsync(r.Usuario, r.Contrasena, ctx.Actor(), ct);
            switch (res.Estado)
            {
                case EstadoLogin.Ok:
                    var m = await MantenimientoVoices.EstadoAsync(ctx);
                    if (m.Activo && res.Usuario!.Rol != Roles.Root)
                    {
                        await auditoria.RegistrarAsync(new(ctx.Actor() with { Usuario = res.Usuario.UsuarioNombre, IdUsuario = res.Usuario.IdUsuario },
                            AccionesAuditoria.AccesoNegado, ResultadosAuditoria.Negado, "login", "Contraseña correcta, pero la pantalla está en mantenimiento."), ct);
                        return MantenimientoVoices.Rechazo(m.Mensaje);
                    }
                    await AutenticacionVoices.IniciarSesionAsync(ctx, res.Usuario!);
                    return Results.Ok(await SesionAsync(ctx, o.Value));
                case EstadoLogin.Bloqueado:
                    return Results.Problem(statusCode: 401, title: "Usuario bloqueado",
                        detail: $"Tu usuario está bloqueado por intentos fallidos hasta las {res.BloqueadoHasta:HH:mm}. Espera o pide a un administrador que te desbloquee.");
                case EstadoLogin.Desactivado:
                    return Results.Problem(statusCode: 403, title: "Usuario desactivado", detail: "Tu usuario está desactivado. Pide acceso a un administrador.");
                default:
                    return Results.Problem(statusCode: 401, title: "No se pudo entrar",
                        detail: $"Usuario o contraseña incorrectos. Después de {o.Value.MaxIntentos} intentos fallidos el usuario se bloquea {o.Value.MinutosBloqueo} minutos.");
            }
        }).AllowAnonymous().RequireRateLimiting(AutenticacionVoices.LimiteLogin);

        // Motivo "inactividad": la pantalla cerro la sesion por tiempo sin usar
        g.MapPost("/logout", async (HttpContext ctx, IAuditoria auditoria, IOptions<UsuariosOptions> o, LogoutRequest? r) =>
        {
            if (ctx.User.Identity?.IsAuthenticated == true)
            {
                var inactividad = string.Equals(r?.Motivo, "inactividad", StringComparison.OrdinalIgnoreCase);
                await auditoria.RegistrarAsync(new(ctx.Actor(),
                    inactividad ? AccionesAuditoria.SesionExpirada : AccionesAuditoria.Logout, ResultadosAuditoria.Ok,
                    Detalle: inactividad ? $"Sesión cerrada por {o.Value.MinutosInactividad} min sin usar la pantalla." : "Salió con el botón Salir."));
            }
            await AutenticacionVoices.CerrarSesionAsync(ctx);
            return Results.Ok(await SesionAsync(ctx, o.Value));
        }).AllowAnonymous();

        g.MapPost("/contrasena", async (CambiarContrasenaRequest r, HttpContext ctx, UsuariosService svc, IOptions<UsuariosOptions> o, CancellationToken ct) =>
        {
            var u = await svc.CambiarContrasenaPropiaAsync(ctx.User.IdUsuario()!.Value, r.Actual, r.Nueva, ctx.Actor(), ct);
            await AutenticacionVoices.IniciarSesionAsync(ctx, u);
            return Results.Ok(await SesionAsync(ctx, o.Value));
        }).RequireAuthorization(AutenticacionVoices.Sesion).RequireRateLimiting(AutenticacionVoices.LimiteLogin);

        // La pantalla avisa que pagina abrio (para la auditoria)
        g.MapPost("/vista", async (VistaRequest r, HttpContext ctx, IAuditoria auditoria, CancellationToken ct) =>
        {
            var pagina = (r.Pagina ?? string.Empty).Trim().ToLowerInvariant();
            if (!Vistas.Contains(pagina)) return Results.Problem(statusCode: 400, title: "Página inválida");
            await auditoria.RegistrarAsync(new(ctx.Actor(), AccionesAuditoria.PaginaVista, ResultadosAuditoria.Ok, "/" + pagina), ct);
            return Results.NoContent();
        }).RequireAuthorization(AutenticacionVoices.Sesion);

        // Mantenimiento: cualquiera puede ver si esta prendido (la pantalla de login lo muestra); solo root lo cambia
        var m = app.MapGroup("/api/mantenimiento").WithTags("Mantenimiento");
        // Task<IResult> explicito: con solo (HttpContext) .NET lo toma como RequestDelegate y tira la respuesta (200 vacio)
        m.MapGet("/", async Task<IResult> (HttpContext ctx) => Results.Ok(Dto(await MantenimientoVoices.EstadoAsync(ctx), ctx.User.EsRoot()))).AllowAnonymous();
        m.MapPut("/", async (MantenimientoRequest r, HttpContext ctx, IMantenimientoRepository repo, IAuditoria auditoria, CancellationToken ct) =>
        {
            var mensaje = (r.Mensaje ?? string.Empty).Trim();
            if (mensaje.Length > 500) return Results.Problem(statusCode: 400, title: "Mensaje muy largo", detail: "Máximo 500 caracteres.");
            if (mensaje.Any(char.IsControl)) return Results.Problem(statusCode: 400, title: "Mensaje inválido");
            var e = await repo.CambiarAsync(r.Activo, mensaje.Length == 0 ? null : mensaje, ctx.User.Identity!.Name, ct);
            MantenimientoVoices.Olvidar(ctx);
            await auditoria.RegistrarAsync(new(ctx.Actor(), r.Activo ? AccionesAuditoria.MantenimientoActivado : AccionesAuditoria.MantenimientoDesactivado,
                ResultadosAuditoria.Ok, "pantalla", r.Activo ? $"Mensaje: {mensaje}" : null), ct);
            return Results.Ok(Dto(await MantenimientoVoices.EstadoAsync(ctx), true));
        }).RequireAuthorization(AutenticacionVoices.Root);

        return app;
    }

    // Quien y cuando solo lo ve root
    private static MantenimientoDto Dto(EstadoMantenimiento e, bool root) =>
        new(e.Activo, e.Activo ? e.Mensaje : null, root ? e.Fecha : null, root ? e.Por : null);

    private static async Task<SesionResponse> SesionAsync(HttpContext ctx, UsuariosOptions o)
    {
        var p = ctx.User;
        UsuarioSesion? u = null;
        if (p.Identity?.IsAuthenticated == true && p.Identity.AuthenticationType == AutenticacionVoices.CookieScheme && p.IdUsuario() is { } id)
            u = new UsuarioSesion(id, p.Identity.Name!, p.FindFirst(ClaimsVoices.Nombre)?.Value ?? p.Identity.Name!,
                p.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value ?? "", p.PaginasPermitidas(), p.DebeCambiarContrasena());
        var m = await MantenimientoVoices.EstadoAsync(ctx);
        return new SesionResponse(u is not null, u, AutenticacionVoices.TokenCsrf(ctx), o.MinutosInactividad, Dto(m, p.EsRoot()));
    }
}
