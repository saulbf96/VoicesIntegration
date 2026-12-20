using System.Globalization;
using Microsoft.Extensions.Caching.Memory;
using VoicesIntegration.Api.Security;
using VoicesIntegration.Application.Abstractions.Inbox;
using VoicesIntegration.Application.Abstractions.Monitoring;
using VoicesIntegration.Application.Abstractions.Recovery;
using VoicesIntegration.Application.Features.Recovery;

namespace VoicesIntegration.Api.Endpoints;

// Huecos del dia: horas sin servicio que hay que recuperar
public static class ReportEndpoints
{
    public const int MaxDias = 31;
    private static readonly TimeSpan Cache = TimeSpan.FromMinutes(5);

    public static IEndpointRouteBuilder MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/reportes/huecos", async (string? fecha, IMonitoringRepository repo, TimeProvider time, IConfiguration config, CancellationToken ct) =>
            {
                DateOnly dia;
                if (string.IsNullOrWhiteSpace(fecha))
                    dia = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
                else if (!DateOnly.TryParseExact(fecha, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dia))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Fecha inválida", detail: "Usa el formato yyyy-MM-dd.");

                var r = await repo.GetGapReportAsync(dia, ct);
                return Results.Ok(new
                {
                    r.Fecha, r.Horas, r.VentanasSinServicio,
                    HorarioInicio = config["Alertas:HorarioInicio"] ?? "07:00",
                    HorarioFin = config["Alertas:HorarioFin"] ?? "22:00"
                });
            })
            .WithTags("Reportes")
            .WithName("GetGapReport")
            .RequireAuthorization(AutenticacionVoices.Consulta);

        // Faltantes de los ultimos N dias por tipo (hoy incluido, marcado como HOY). El reporte de huecos de los dias
        // pasados se guarda en cache 5 min; el estado de las cargas y la bandeja se leen siempre al momento.
        app.MapGet("/api/reportes/faltantes", FaltantesAsync)
            .WithTags("Reportes")
            .WithName("GetFaltantesPorDia")
            .RequireAuthorization(AutenticacionVoices.Consulta);

        return app;
    }

    internal static async Task<IResult> FaltantesAsync(int? dias, IMonitoringRepository monitoreo, IRecoveryRepository cargas,
        IWebhookInbox inbox, IMemoryCache cache, TimeProvider time, IConfiguration config, CancellationToken ct)
    {
        var n = dias ?? 14;
        if (n is < 1 or > MaxDias)
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Días inválidos", detail: $"Pide entre 1 y {MaxDias} días.");

        var ini = Hora(config["Alertas:HorarioInicio"], new TimeOnly(7, 0));
        var fin = Hora(config["Alertas:HorarioFin"], new TimeOnly(22, 0));
        var ahora = time.GetUtcNow();
        var hoy = FaltantesPorDia.DiaMexico(ahora);

        var bandeja = inbox.GetStatus();
        DateOnly? diaPendiente = bandeja.OldestPendingUtc is { } o ? FaltantesPorDia.DiaMexico(o) : null;
        var lista = await cargas.ListAsync(ct);

        // Hasta 3 dias a la vez para no cargar la base
        using var limite = new SemaphoreSlim(3);
        var tareas = Enumerable.Range(0, n).Select(i => hoy.AddDays(-i)).Select(async dia =>
        {
            await limite.WaitAsync(ct);
            try
            {
                var reporte = dia >= hoy
                    ? await monitoreo.GetGapReportAsync(dia, ct)
                    : await cache.GetOrCreateAsync($"huecos:{dia:yyyy-MM-dd}", e =>
                    {
                        e.AbsoluteExpirationRelativeToNow = Cache;
                        return monitoreo.GetGapReportAsync(dia, ct);
                    }) ?? await monitoreo.GetGapReportAsync(dia, ct);
                return FaltantesPorDia.Calcular(dia, hoy, reporte, lista, bandeja, ini, fin, diaPendiente);
            }
            finally { limite.Release(); }
        });

        var resultado = await Task.WhenAll(tareas);
        return Results.Ok(new
        {
            generado = ahora,
            bandejaPendientes = bandeja.Pending,
            dias = resultado.Select(d => new
            {
                fecha = d.Fecha.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                d.Hoy,
                d.ConFaltantes,
                d.TotalFaltan,
                canales = d.Canales.Select(c => new
                {
                    canal = c.Canal, c.Estado, c.Guardados, c.Faltan, c.FaltanEsEstimado, c.EnVoices, c.MinutosSinServicio,
                    cortes = c.Cortes.Select(x => new { x.Desde, x.Hasta, x.Minutos, x.Estado })
                })
            })
        });
    }

    private static TimeOnly Hora(string? s, TimeOnly porDefecto) =>
        TimeOnly.TryParseExact(s, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : porDefecto;
}
