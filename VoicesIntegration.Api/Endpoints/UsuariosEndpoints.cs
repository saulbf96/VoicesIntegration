using System.Globalization;
using VoicesIntegration.Api.Security;
using VoicesIntegration.Application.Abstractions.Auditoria;
using VoicesIntegration.Application.Abstractions.Usuarios;
using VoicesIntegration.Application.Features.Auditoria;
using VoicesIntegration.Application.Features.Usuarios;
using VoicesIntegration.Domain.Auditoria;
using VoicesIntegration.Domain.Usuarios;

namespace VoicesIntegration.Api.Endpoints;

// Administracion de usuarios (ROOT/ADMIN con pagina USUARIOS) y auditoria (ROOT/ADMIN con pagina AUDITORIA)
public static class UsuariosEndpoints
{
    public sealed record CrearUsuarioRequest(string? Usuario, string? Nombre, string? Correo, string? Rol, IReadOnlyList<string>? Paginas);
    public sealed record EditarUsuarioRequest(string? Nombre, string? Correo, string? Rol, IReadOnlyList<string>? Paginas, bool Activo);

    public sealed record UsuarioDto(int Id, string Usuario, string Nombre, string? Correo, string Rol, IReadOnlyList<string> Paginas, bool Activo, bool Bloqueado,
        DateTime? BloqueadoHasta, int IntentosFallidos, bool DebeCambiar, DateTime? UltimoAcceso, DateTime? UltimoCambioContrasena,
        DateTime FechaAlta, string? CreadoPor, DateTime FechaActualizacion, string? ActualizadoPor);

    private static UsuarioDto Dto(Usuario u) => new(u.IdUsuario, u.UsuarioNombre, u.Nombre, u.Correo, u.Rol,
        u.Rol == Roles.Root ? Paginas.Todas : Paginas.Leer(u.Permisos), u.Activo, u.Bloqueado,
        u.BloqueadoHasta, u.IntentosFallidos, u.DebeCambiar, u.UltimoAcceso, u.UltimoCambioContrasena, u.FechaAlta, u.CreadoPor,
        u.FechaActualizacion, u.ActualizadoPor);

    public static IEndpointRouteBuilder MapUsuariosEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/usuarios").WithTags("Usuarios").RequireAuthorization(AutenticacionVoices.Admin);

        g.MapGet("/", async (UsuariosService svc, CancellationToken ct) => Results.Ok((await svc.ListarAsync(ct)).Select(Dto)));

        g.MapGet("/roles", () => Results.Ok(new { roles = Roles.Asignables, paginas = Paginas.Todas }));

        g.MapPost("/", async (CrearUsuarioRequest r, HttpContext ctx, UsuariosService svc, CancellationToken ct) =>
        {
            var (u, temporal) = await svc.CrearAsync(r.Usuario, new DatosUsuario(r.Nombre, r.Correo, r.Rol, r.Paginas), ctx.Actor(), RolDe(ctx), ct);
            return Results.Created($"/api/usuarios/{u.IdUsuario}", new { usuario = Dto(u), contrasenaTemporal = temporal });
        });

        g.MapPut("/{id:int}", async (int id, EditarUsuarioRequest r, HttpContext ctx, UsuariosService svc, CancellationToken ct) =>
        {
            var u = await svc.ActualizarAsync(id, new DatosUsuario(r.Nombre, r.Correo, r.Rol, r.Paginas, r.Activo), ctx.Actor(), RolDe(ctx), ct);
            AutenticacionVoices.OlvidarSesion(ctx, id);
            return Results.Ok(Dto(u));
        });

        g.MapPost("/{id:int}/restablecer", async (int id, HttpContext ctx, UsuariosService svc, CancellationToken ct) =>
        {
            var temporal = await svc.RestablecerContrasenaAsync(id, ctx.Actor(), RolDe(ctx), ct);
            AutenticacionVoices.OlvidarSesion(ctx, id);
            return Results.Ok(new { contrasenaTemporal = temporal });
        });

        g.MapPost("/{id:int}/desbloquear", async (int id, HttpContext ctx, UsuariosService svc, CancellationToken ct) =>
        {
            await svc.DesbloquearAsync(id, ctx.Actor(), RolDe(ctx), ct);
            return Results.NoContent();
        });

        g.MapPost("/{id:int}/cerrar-sesiones", async (int id, HttpContext ctx, UsuariosService svc, CancellationToken ct) =>
        {
            await svc.CerrarSesionesAsync(id, ctx.Actor(), RolDe(ctx), ct);
            AutenticacionVoices.OlvidarSesion(ctx, id);
            return Results.NoContent();
        });

        var a = app.MapGroup("/api/auditoria").WithTags("Auditoría").RequireAuthorization(AutenticacionVoices.Auditoria);

        a.MapGet("/", async (string? desde, string? hasta, string? usuario, string? accion, string? resultado, string? q, int? page, int? size,
            IAuditoria auditoria, CancellationToken ct) =>
        {
            if (FiltroInvalido(desde, hasta, usuario, accion, resultado, q, out var filtro) is { } error) return error;
            var p = await auditoria.ConsultarAsync(filtro with { Page = Math.Max(1, page ?? 1), Size = size is 10 or 20 or 50 or 100 ? size.Value : 20 }, ct);
            return Results.Ok(new { total = p.Total, items = p.Items });
        });

        // Exportar a CSV con los mismos filtros (máximo 50,000 filas, las más nuevas). La exportación queda en la auditoría.
        a.MapGet("/csv", async (string? desde, string? hasta, string? usuario, string? accion, string? resultado, string? q,
            HttpContext ctx, IAuditoria auditoria, CancellationToken ct) =>
        {
            if (FiltroInvalido(desde, hasta, usuario, accion, resultado, q, out var filtro) is { } error) return error;

            var nombre = $"auditoria-{DateTime.Now:yyyyMMdd-HHmm}.csv";
            ctx.Response.ContentType = "text/csv; charset=utf-8";
            ctx.Response.Headers.ContentDisposition = $"attachment; filename=\"{nombre}\"";
            ctx.Response.Headers.CacheControl = "no-store";

            var filas = 0;
            await using (var w = new StreamWriter(ctx.Response.Body, AuditoriaCsv.Utf8ConBom, bufferSize: 64 * 1024, leaveOpen: true) { NewLine = "\r\n" })
            {
                await w.WriteLineAsync(AuditoriaCsv.Encabezado());
                await foreach (var r in AuditoriaCsv.LeerTodoAsync(auditoria, filtro, ct))
                {
                    await w.WriteLineAsync(AuditoriaCsv.Fila(r));
                    filas++;
                }
            }

            var detalle = string.Join(", ", new[]
            {
                filtro.Desde is { } fd ? $"desde {fd:yyyy-MM-dd}" : null, filtro.Hasta is { } fh ? $"hasta {fh:yyyy-MM-dd}" : null,
                filtro.Usuario is { } fu ? $"usuario {fu}" : null, filtro.Accion is { } fa ? $"acción {fa}" : null,
                filtro.Resultado is { } fr ? $"resultado {fr}" : null, filtro.Q is { } fq ? $"buscar \"{fq}\"" : null,
            }.Where(x => x is not null));
            await auditoria.RegistrarAsync(new(ctx.Actor(), AccionesAuditoria.AuditoriaExportada, ResultadosAuditoria.Ok, nombre,
                $"{filas:N0} registros{(filas >= AuditoriaCsv.MaxFilas ? " (tope)" : "")}. Filtros: {(detalle.Length > 0 ? detalle : "ninguno")}"), CancellationToken.None);
            return Results.Empty;
        });

        a.MapGet("/acciones", () => Results.Ok(AccionesAuditoria.Todas));

        return app;
    }

    private static string RolDe(HttpContext ctx) => ctx.User.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value ?? string.Empty;

    private static string? Vacio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // Valida los filtros de la auditoría (lista y CSV). Devuelve el error 400 o null si están bien.
    private static IResult? FiltroInvalido(string? desde, string? hasta, string? usuario, string? accion, string? resultado, string? q,
        out FiltroAuditoria filtro)
    {
        filtro = new FiltroAuditoria(null, null, null, null, null, null, 1, 20);
        if (!Fecha(desde, out var d) || !Fecha(hasta, out var h))
            return Results.Problem(statusCode: 400, title: "Fecha inválida", detail: "Usa el formato AAAA-MM-DD.");
        if (accion is { Length: > 0 } && !AccionesAuditoria.Todas.Contains(accion))
            return Results.Problem(statusCode: 400, title: "Acción inválida");
        if (resultado is { Length: > 0 } and not (ResultadosAuditoria.Ok or ResultadosAuditoria.Fallo or ResultadosAuditoria.Negado))
            return Results.Problem(statusCode: 400, title: "Resultado inválido");
        filtro = new FiltroAuditoria(d, h, Vacio(usuario), Vacio(accion), Vacio(resultado), Vacio(q), 1, 20);
        return null;
    }

    private static bool Fecha(string? s, out DateOnly? fecha)
    {
        fecha = null;
        if (string.IsNullOrWhiteSpace(s)) return true;
        if (!DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f)) return false;
        fecha = f;
        return true;
    }
}
