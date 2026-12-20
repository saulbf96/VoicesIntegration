using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VoicesIntegration.Application.Abstractions.Inbox;
using VoicesIntegration.Application.Abstractions.Monitoring;
using VoicesIntegration.Application.Abstractions.Recovery;
using VoicesIntegration.Application.Abstractions.Resumen;
using VoicesIntegration.Application.Features.Recovery;

namespace VoicesIntegration.Application.Features.Resumen;

// Calcula y guarda el resumen de un día con la misma lógica de "Revisar día" (FaltantesPorDia)
public sealed class ResumenDiarioService(
    IMonitoringRepository monitoreo, IRecoveryRepository cargas, IWebhookInbox inbox, IResumenDiarioRepository repo,
    IOptions<HorarioOperacionOptions> horario, TimeProvider time, ILogger<ResumenDiarioService> logger)
{
    public DateOnly Hoy() => FaltantesPorDia.DiaMexico(time.GetUtcNow());

    // Recalcula los días indicados (y solo ese tipo si se pide). Devuelve lo que se guardó.
    public async Task<IReadOnlyList<ResumenNuevo>> RecalcularAsync(IReadOnlyList<DateOnly> dias, string calculadoPor, string? soloTipo, CancellationToken ct)
    {
        var hoy = Hoy();
        var bandeja = inbox.GetStatus();
        DateOnly? diaPendiente = bandeja.OldestPendingUtc is { } o ? FaltantesPorDia.DiaMexico(o) : null;
        var lista = await cargas.ListAsync(ct);
        var ini = Hora(horario.Value.HorarioInicio, new TimeOnly(7, 0));
        var fin = Hora(horario.Value.HorarioFin, new TimeOnly(22, 0));

        var guardados = new List<ResumenNuevo>();
        foreach (var dia in dias.Where(d => d < hoy).Distinct().Order())
        {
            if (ResumenDiario.BandejaConAvisosDelDia(bandeja, diaPendiente, dia)) continue;   // se reintenta después
            var reporte = await monitoreo.GetGapReportAsync(dia, ct);
            var calculo = FaltantesPorDia.Calcular(dia, hoy, reporte, lista, bandeja, ini, fin, diaPendiente);
            foreach (var r in ResumenDiario.DesdeDia(calculo, soloTipo))
            {
                await repo.GuardarAsync(r, calculadoPor, ct);
                guardados.Add(r);
            }
        }
        if (guardados.Count > 0)
            logger.LogInformation("Resumen diario: {Renglones} renglones recalculados ({Dias}) por {Quien}", guardados.Count,
                string.Join(", ", guardados.Select(g => g.Fecha).Distinct().Select(d => d.ToString("dd/MM", CultureInfo.InvariantCulture))), calculadoPor);
        return guardados;
    }

    private static TimeOnly Hora(string? s, TimeOnly porDefecto) =>
        TimeOnly.TryParseExact(s, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : porDefecto;
}
