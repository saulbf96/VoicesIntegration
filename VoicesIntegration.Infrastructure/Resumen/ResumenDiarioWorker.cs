using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VoicesIntegration.Application.Abstractions.Resumen;
using VoicesIntegration.Application.Features.Recovery;
using VoicesIntegration.Application.Features.Resumen;

namespace VoicesIntegration.Infrastructure.Resumen;

// Mantiene dbo.ResumenDiarioVoices al día:
//  - al arrancar (a los 2 min) llena los días que falten de los últimos 90, uno por uno para no cargar la base;
//  - cada madrugada (2:00 hora de México) calcula el día anterior;
//  - cada hora reintenta los días que no se pudieron guardar (p. ej. bandeja con avisos pendientes de ese día).
internal sealed class ResumenDiarioWorker(IServiceScopeFactory scopeFactory, TimeProvider time, ILogger<ResumenDiarioWorker> logger)
    : BackgroundService
{
    public const string Sistema = "SISTEMA";
    private static readonly TimeOnly HoraMadrugada = new(2, 0);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(2), time, stoppingToken); } catch (OperationCanceledException) { return; }

        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), time);
        // Al detenerse se desecha el timer: WaitForNextTickAsync devuelve false en vez de lanzar OperationCanceledException
        using var alDetener = stoppingToken.Register(timer.Dispose);
        DateOnly? ultimaMadrugada = null;
        do
        {
            try
            {
                var ahora = TimeZoneInfo.ConvertTime(time.GetUtcNow(), Mexico).DateTime;
                var hoy = DateOnly.FromDateTime(ahora);
                // De madrugada se recalcula ayer aunque ya exista (el día terminó y la bandeja ya se vació)
                var forzarAyer = TimeOnly.FromDateTime(ahora) >= HoraMadrugada && ultimaMadrugada != hoy;
                await LlenarAsync(hoy, forzarAyer, stoppingToken);
                if (forzarAyer) ultimaMadrugada = hoy;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning("Resumen diario: {Error}", ex.Message); }
        }
        while (await timer.WaitForNextTickAsync());
    }

    private async Task LlenarAsync(DateOnly hoy, bool forzarAyer, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<IResumenDiarioRepository>();
        var servicio = scope.ServiceProvider.GetRequiredService<ResumenDiarioService>();

        var existentes = await repo.ConsultarAsync(hoy.AddDays(-ResumenDiario.DiasHistoria), hoy.AddDays(-1), null, ct);
        var dias = ResumenDiario.DiasPorCalcular(existentes, hoy).ToList();
        if (forzarAyer && !dias.Contains(hoy.AddDays(-1))) dias.Insert(0, hoy.AddDays(-1));
        if (dias.Count == 0) return;

        logger.LogInformation("Resumen diario: calculando {Dias} día(s)", dias.Count);
        foreach (var dia in dias)
        {
            ct.ThrowIfCancellationRequested();
            try { await servicio.RecalcularAsync([dia], Sistema, null, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Resumen diario del {Dia:dd/MM/yyyy}: {Error}", dia, ex.Message);
            }
        }
    }

    private static readonly TimeZoneInfo Mexico = BuscarMexico();

    private static TimeZoneInfo BuscarMexico()
    {
        foreach (var id in new[] { "Central Standard Time (Mexico)", "America/Mexico_City" })
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var tz)) return tz;
        return TimeZoneInfo.Local;
    }
}
