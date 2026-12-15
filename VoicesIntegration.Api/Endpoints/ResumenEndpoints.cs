using System.Globalization;
using VoicesIntegration.Api.Security;
using VoicesIntegration.Application.Abstractions.Auditoria;
using VoicesIntegration.Application.Abstractions.Resumen;
using VoicesIntegration.Application.Features.Resumen;
using VoicesIntegration.Domain.Auditoria;

namespace VoicesIntegration.Api.Endpoints;

// Resumen diario por mes (pestaña "Días con faltantes") y recálculo de un día. Lee de dbo.ResumenDiarioVoices.
public static class ResumenEndpoints
{
    public sealed record RecalcularRequest(string? Fecha, string? Tipo);

    public static IEndpointRouteBuilder MapResumenEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/resumen").WithTags("Resumen diario").RequireAuthorization(AutenticacionVoices.Consulta);

        // GET /api/resumen/mes?anio=2026&mes=12&tipo=Llamadas
        g.MapGet("/mes", async (int? anio, int? mes, string? tipo, IResumenDiarioRepository repo, ResumenDiarioService svc, CancellationToken ct) =>
        {
            if (!ResumenDiario.TipoValido(tipo))
                return Results.Problem(statusCode: 400, title: "Tipo inválido", detail: "Usa Llamadas o SMS.");
            var hoy = svc.Hoy();
            if (ResumenDiario.RangoMes(anio ?? hoy.Year, mes ?? hoy.Month, hoy, out var desde, out var hasta) is { } error)
                return Results.Problem(statusCode: 400, title: error);

            var dias = await repo.ConsultarAsync(desde, hasta, tipo, ct);
            return Results.Ok(new
            {
                anio = desde.Year, mes = desde.Month, tipo,
                hoy = Iso(hoy),
                historiaDesde = Iso(hoy.AddDays(-ResumenDiario.DiasHistoria)),
                diasConFaltantes = dias.Count(d => d.Faltantes > 0),
                totalFaltantes = dias.Sum(d => (long)d.Faltantes),
                dias = dias.Select(Dto),
            });
        });

        // POST /api/resumen/recalcular { fecha: "2026-12-14", tipo: "Llamadas" } → queda en la auditoría
        g.MapPost("/recalcular", async (RecalcularRequest r, HttpContext ctx, ResumenDiarioService svc, IResumenDiarioRepository repo,
            IAuditoria auditoria, CancellationToken ct) =>
        {
            if (!ResumenDiario.TipoValido(r.Tipo))
                return Results.Problem(statusCode: 400, title: "Tipo inválido", detail: "Usa Llamadas o SMS.");
            if (!DateOnly.TryParseExact(r.Fecha, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha))
                return Results.Problem(statusCode: 400, title: "Fecha inválida", detail: "Usa el formato AAAA-MM-DD.");
            if (ResumenDiario.DiaRecalculable(fecha, svc.Hoy()) is { } motivo)
                return Results.Problem(statusCode: 400, title: motivo);

            var actor = ctx.Actor();
            var guardados = await svc.RecalcularAsync([fecha], actor.Usuario ?? "SISTEMA", r.Tipo, ct);
            var objetivo = $"{fecha:yyyy-MM-dd} {r.Tipo}";
            if (guardados.Count == 0)
            {
                await auditoria.RegistrarAsync(new(actor, AccionesAuditoria.ResumenRecalculado, ResultadosAuditoria.Fallo, objetivo,
                    "La bandeja del webhook todavía tiene avisos de ese día"), CancellationToken.None);
                return Results.Problem(statusCode: 409, title: "Todavía hay avisos de ese día en la bandeja del webhook",
                    detail: "Intenta de nuevo en unos minutos, cuando termine de guardarlos.");
            }

            var g0 = guardados[0];
            await auditoria.RegistrarAsync(new(actor, AccionesAuditoria.ResumenRecalculado, ResultadosAuditoria.Ok, objetivo,
                $"En Voices {g0.EnVoices:N0} · Guardados {g0.Guardados:N0} · Faltan {g0.Faltantes:N0}{(g0.FaltantesEsEstimado ? " (estimado)" : "")}"),
                CancellationToken.None);
            var dia = (await repo.ConsultarAsync(fecha, fecha, r.Tipo, ct)).FirstOrDefault();
            return dia is null ? Results.NoContent() : Results.Ok(Dto(dia));
        }).RequireAuthorization(AutenticacionVoices.Operador);

        return app;
    }

    private static object Dto(ResumenDia d) => new
    {
        fecha = Iso(d.Fecha), d.Tipo, d.EnVoices, d.Guardados, d.Faltantes, d.FaltantesEsEstimado, d.FechaCalculo, d.CalculadoPor,
    };

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
