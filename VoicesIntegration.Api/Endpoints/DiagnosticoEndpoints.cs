using VoicesIntegration.Api.Security;
using VoicesIntegration.Application.Abstractions.Auditoria;
using VoicesIntegration.Application.Abstractions.Monitoring;
using VoicesIntegration.Application.Abstractions.Notifications;
using VoicesIntegration.Domain.Auditoria;

namespace VoicesIntegration.Api.Endpoints;

// Herramientas (solo ADMIN o API Key). Quedan en la auditoria.
public static class DiagnosticoEndpoints
{
    public static IEndpointRouteBuilder MapDiagnosticoEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/diagnostico/correo-prueba", async (INotificador notificador, HttpContext ctx, IAuditoria auditoria, CancellationToken ct) =>
            {
                var error = await notificador.ProbarAsync(ct);
                await auditoria.RegistrarAsync(new(ctx.Actor(), AccionesAuditoria.CorreoPrueba,
                    error is null ? ResultadosAuditoria.Ok : ResultadosAuditoria.Fallo, Detalle: error), ct);
                return error is null
                    ? Results.Ok(new { enviado = true, mensaje = "Correo de prueba enviado. Revisa la bandeja (y spam)." })
                    : Results.Ok(new { enviado = false, mensaje = error });
            })
            .RequireAuthorization(AutenticacionVoices.AdminOSistema);

        // Mide red vs servidor de BD (tarda ~1 min)
        app.MapGet("/api/diagnostico/bd", async (IDiagnosticoBd diag, HttpContext ctx, IAuditoria auditoria, CancellationToken ct) =>
            {
                await auditoria.RegistrarAsync(new(ctx.Actor(), AccionesAuditoria.DiagnosticoBd, ResultadosAuditoria.Ok), ct);
                return Results.Ok(await diag.MedirAsync(ct));
            })
            .RequireAuthorization(AutenticacionVoices.AdminOSistema);

        return app;
    }
}
