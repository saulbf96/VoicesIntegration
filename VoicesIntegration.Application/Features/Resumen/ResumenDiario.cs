using VoicesIntegration.Application.Abstractions.Inbox;
using VoicesIntegration.Application.Abstractions.Recovery;
using VoicesIntegration.Application.Abstractions.Resumen;
using VoicesIntegration.Application.Features.Recovery;

namespace VoicesIntegration.Application.Features.Resumen;

// Reglas del resumen diario (sin base de datos: se prueban solas)
public static class ResumenDiario
{
    public const string Llamadas = "Llamadas";
    public const string Sms = "SMS";
    public static readonly IReadOnlyList<string> Tipos = [Llamadas, Sms];

    // Días hacia atrás que el proceso mantiene calculados (la tabla de minutos con servicio se borra a los 90 días)
    public const int DiasHistoria = 90;

    // Máximo de días seguidos por reporte de Voices (lo mismo que valida la carga)
    public const int MaxDiasRango = RecoveryDateFilter.MaxDias;

    public static bool TipoValido(string? t) => t is Llamadas or Sms;

    public static string TipoDeCanal(string canal) => canal == RecoveryChannels.Sms ? Sms : Llamadas;
    public static string CanalDeTipo(string tipo) => tipo == Sms ? RecoveryChannels.Sms : RecoveryChannels.Blaster;

    // Del cálculo de "Revisar día" a lo que se guarda. Hoy y los días con avisos todavía en la bandeja no se guardan:
    // el número aún puede cambiar (se vuelven a intentar después). Faltantes = 0 con estimado = 1 significa SIN DATOS (no "completo").
    public static IReadOnlyList<ResumenNuevo> DesdeDia(DiaFaltantes dia, string? soloTipo = null) =>
        dia.Hoy ? [] : dia.Canales
            .Where(c => c.Estado != EstadosDia.EsperandoBandeja)
            .Select(c => new ResumenNuevo(dia.Fecha, TipoDeCanal(c.Canal), Math.Max(0, c.EnVoices), Math.Max(0, c.Guardados),
                Math.Max(0, c.Faltan), c.Estado == EstadosDia.SinDatos || (c.Faltan > 0 && c.FaltanEsEstimado)))
            .Where(r => soloTipo is null || r.Tipo == soloTipo)
            .ToList();

    // La bandeja del webhook todavía tiene avisos de ese día (o no se sabe de qué día son): los guardados aún pueden subir
    public static bool BandejaConAvisosDelDia(InboxStatus bandeja, DateOnly? diaPendienteMasViejo, DateOnly dia) =>
        bandeja.Pending > 0 && (diaPendienteMasViejo is null || diaPendienteMasViejo <= dia);

    // Mes pedido por la pantalla → rango de días. No se permiten meses futuros.
    public static string? RangoMes(int anio, int mes, DateOnly hoy, out DateOnly desde, out DateOnly hasta)
    {
        desde = hasta = default;
        if (anio < 2020 || anio > 2100 || mes is < 1 or > 12) return "Mes inválido.";
        desde = new DateOnly(anio, mes, 1);
        if (desde > hoy) return "No se pueden consultar meses futuros.";
        hasta = desde.AddMonths(1).AddDays(-1);
        return null;
    }

    // Día que se puede recalcular: que ya haya terminado y que tenga historia para calcularse
    public static string? DiaRecalculable(DateOnly fecha, DateOnly hoy)
    {
        if (fecha >= hoy) return "Hoy no se recalcula: el webhook lo sigue guardando.";
        if (fecha < hoy.AddDays(-DiasHistoria)) return $"Solo se pueden recalcular los últimos {DiasHistoria} días (antes no hay registro de los cortes).";
        return null;
    }

    // Rango de días del asistente: ya terminados y máximo 7 seguidos (el límite del reporte de Voices)
    public static string? ValidarRango(DateOnly desde, DateOnly hasta, DateOnly hoy)
    {
        if (hasta < desde) return "La fecha final es antes de la inicial.";
        if (hasta >= hoy) return "Hoy no se recupera: el webhook lo sigue guardando.";
        if (hasta.DayNumber - desde.DayNumber + 1 > MaxDiasRango) return $"Máximo {MaxDiasRango} días seguidos (es el límite del reporte de Voices).";
        return null;
    }

    // Días (de ayer hacia atrás) que no tienen resumen de los dos tipos: los que el proceso tiene que llenar
    public static IReadOnlyList<DateOnly> DiasPorCalcular(IEnumerable<ResumenDia> existentes, DateOnly hoy, int dias = DiasHistoria)
    {
        var tiene = existentes.GroupBy(r => r.Fecha).Where(g => Tipos.All(t => g.Any(r => r.Tipo == t))).Select(g => g.Key).ToHashSet();
        return Enumerable.Range(1, dias).Select(i => hoy.AddDays(-i)).Where(d => !tiene.Contains(d)).ToList();
    }

    // Días que cubre una carga (de su Desde a su Hasta, máximo 7), para recalcularlos al terminar
    public static IReadOnlyList<DateOnly> DiasDeCarga(DateTime? desde, DateTime? hasta)
    {
        if (desde is not { } d || hasta is not { } h || h < d) return [];
        var ini = DateOnly.FromDateTime(d);
        var fin = DateOnly.FromDateTime(h);
        var n = Math.Min(fin.DayNumber - ini.DayNumber + 1, MaxDiasRango);
        return Enumerable.Range(0, n).Select(i => ini.AddDays(i)).ToList();
    }
}
