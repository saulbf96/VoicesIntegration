using VoicesIntegration.Application.Abstractions.Inbox;
using VoicesIntegration.Application.Abstractions.Monitoring;
using VoicesIntegration.Application.Abstractions.Recovery;

namespace VoicesIntegration.Application.Features.Recovery;

// Estado de un día por tipo (lo que antes calculaba "Revisar día" en la pantalla)
public static class EstadosDia
{
    public const string Completo = "COMPLETO";                  // no hubo cortes o ya se recuperó todo
    public const string FaltaSubir = "FALTA_SUBIR";             // hubo cortes y nadie ha subido el reporte
    public const string FaltaInsertar = "FALTA_INSERTAR";       // ya se revisó el reporte, falta dar "Insertar faltantes"
    public const string Recuperando = "RECUPERANDO";            // insertando en este momento
    public const string EsperandoBandeja = "ESPERANDO_BANDEJA"; // la bandeja aún tiene avisos de ese día
    public const string SinDatos = "SIN_DATOS";                 // la API estuvo sin servicio y no hay con qué estimar: puede faltar todo
    public const string Hoy = "HOY";                            // hoy no se recupera: lo guarda el webhook
}

public sealed record CorteDia(DateTime Desde, DateTime Hasta, int Minutos, string Estado);

// Guardados = avisos que el webhook guardó ese día. Faltan = estimado (ritmo de avisos alrededor del corte × minutos sin servicio)
// salvo cuando ya se revisó el reporte: ahí es el número exacto que falta insertar.
public sealed record CanalDia(string Canal, string Estado, int Guardados, int Faltan, bool FaltanEsEstimado, int EnVoices,
    int MinutosSinServicio, IReadOnlyList<CorteDia> Cortes);

public sealed record DiaFaltantes(DateOnly Fecha, bool Hoy, IReadOnlyList<CanalDia> Canales)
{
    public int TotalFaltan => Canales.Sum(c => c.Faltan);
    public bool ConFaltantes => Canales.Any(c => c.Estado is not (EstadosDia.Completo or EstadosDia.Hoy));
}

public static class FaltantesPorDia
{
    // Avisos (Blaster o SMS) en los 5 min antes y después del corte para decir que ese tipo tenía campaña
    public const int Umbral = 50;
    // Minutos sin servicio (en horario) desde los que, sin avisos alrededor, ya no se puede decir que el día está completo
    public const int MinutosSinDatos = 60;
    // Minutos que cubre AVISOS_*_CERCA (5 antes + 5 después): da el ritmo por minuto
    private const double MinutosCerca = 10;

    private const string SinServicio = "SIN_SERVICIO";   // TIPO que da USP_REPORTE_HUECOS_VOICES cuando la API estaba apagada

    private static readonly string[] Canales = [RecoveryChannels.Blaster, RecoveryChannels.Sms];

    private static readonly TimeZoneInfo Mexico = BuscarMexico();

    // Día en hora de México (las fechas de la base están en hora de México)
    public static DateOnly DiaMexico(DateTimeOffset utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utc, Mexico).DateTime);

    private static TimeZoneInfo BuscarMexico()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Central Standard Time (Mexico)"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("America/Mexico_City"); }
    }

    public static DiaFaltantes Calcular(DateOnly dia, DateOnly hoy, GapReport reporte, IReadOnlyList<RecoveryJob> cargas,
        InboxStatus bandeja, TimeOnly horarioInicio, TimeOnly horarioFin, DateOnly? diaPendienteMasViejo)
    {
        var guardados = new Dictionary<string, int>
        {
            [RecoveryChannels.Blaster] = reporte.Horas.Sum(h => h.Avisos_Blaster),
            [RecoveryChannels.Sms] = reporte.Horas.Sum(h => h.Avisos_Sms),
        };

        if (dia >= hoy)
            return new(dia, true, Canales.Select(c => new CanalDia(c, EstadosDia.Hoy, guardados[c], 0, false, guardados[c], 0, [])).ToList());

        // Avisos de ese día todavía en la bandeja: no se puede decir qué falta
        var esperando = bandeja.Pending > 0 && (diaPendienteMasViejo is null || diaPendienteMasViejo <= dia);

        // Cortes dentro del horario de operación, por tipo
        var cortes = reporte.VentanasSinServicio.Select(v =>
        {
            var ini = dia.ToDateTime(horarioInicio);
            var fin = dia.ToDateTime(horarioFin);
            var a = v.Desde < ini ? ini : v.Desde;
            var b = v.Hasta > fin ? fin : v.Hasta;
            return new { A = a, B = b, Min = (int)Math.Round((b - a).TotalMinutes), V = v };
        }).Where(c => c.Min >= 1).ToList();

        var resultado = new List<CanalDia>();
        foreach (var canal in Canales)
        {
            var delCanal = cortes
                .Select(c => new { c.A, c.B, c.Min, Cerca = canal == RecoveryChannels.Blaster ? c.V.Avisos_Blaster_Cerca : c.V.Avisos_Sms_Cerca })
                .Where(c => c.Cerca >= Umbral)
                .ToList();

            // Sin servicio mucho rato y sin avisos alrededor (p. ej. el servidor aún no existía): no se sabe si hubo campañas
            var sinDatos = false;
            if (delCanal.Count == 0)
            {
                var largos = cortes.Where(c => c.V.Tipo == SinServicio)
                    .Select(c => new { c.A, c.B, c.Min, Cerca = canal == RecoveryChannels.Blaster ? c.V.Avisos_Blaster_Cerca : c.V.Avisos_Sms_Cerca })
                    .ToList();
                if (largos.Sum(c => c.Min) >= MinutosSinDatos) { delCanal = largos; sinDatos = true; }
            }

            var cargasCanal = cargas.Where(j => (string.IsNullOrEmpty(j.Canal) ? RecoveryChannels.Blaster : j.Canal) == canal).ToList();
            var lista = delCanal.Select(c => new CorteDia(c.A, c.B, c.Min, esperando ? EstadosDia.EsperandoBandeja : EstadoCorte(dia, cargasCanal))).ToList();

            string estado;
            if (lista.Count == 0 || lista.All(c => c.Estado == EstadosDia.Completo)) estado = EstadosDia.Completo;
            else if (esperando) estado = EstadosDia.EsperandoBandeja;
            else if (lista.Any(c => c.Estado == EstadosDia.FaltaSubir)) estado = sinDatos ? EstadosDia.SinDatos : EstadosDia.FaltaSubir;
            else if (lista.Any(c => c.Estado == EstadosDia.FaltaInsertar)) estado = EstadosDia.FaltaInsertar;
            else estado = EstadosDia.Recuperando;

            int faltan;
            var estimado = true;
            if (estado == EstadosDia.Completo) { faltan = 0; estimado = false; }
            else if (estado == EstadosDia.SinDatos) faltan = 0;   // no se sabe cuántos: queda como estimado
            else if (estado is EstadosDia.FaltaInsertar or EstadosDia.Recuperando
                     && Cubren(dia, cargasCanal).Where(j => j.Estado is RecoveryStates.Revisado or RecoveryStates.Detenido
                         or RecoveryStates.PorInsertar or RecoveryStates.Insertando).ToList() is { Count: > 0 } revisadas)
            {
                // El reporte ya se revisó: se sabe exacto cuántas faltan
                faltan = revisadas.Sum(j => Math.Max(0, (j.Faltantes ?? 0) - (j.Insertadas ?? 0)));
                estimado = false;
            }
            else
            {
                faltan = (int)Math.Round(delCanal.Where((c, i) => lista[i].Estado != EstadosDia.Completo)
                    .Sum(c => c.Cerca / MinutosCerca * c.Min));
            }

            resultado.Add(new CanalDia(canal, estado, guardados[canal], faltan, estimado, guardados[canal] + faltan,
                lista.Sum(c => c.Minutos), lista));
        }

        return new(dia, false, resultado);
    }

    private static IEnumerable<RecoveryJob> Cubren(DateOnly dia, IEnumerable<RecoveryJob> cargas) =>
        cargas.Where(j => j.Desde is { } d && j.Hasta is { } h && DateOnly.FromDateTime(d) <= dia && dia <= DateOnly.FromDateTime(h));

    // Igual que "Revisar día": una carga de ese tipo que cubra el día decide el estado del corte
    private static string EstadoCorte(DateOnly dia, IReadOnlyList<RecoveryJob> cargas)
    {
        var js = Cubren(dia, cargas).ToList();
        if (js.Any(j => j.Estado == RecoveryStates.Terminado || (j.Estado == RecoveryStates.Revisado && j.Faltantes == 0)))
            return EstadosDia.Completo;
        if (js.Any(j => j.Estado is RecoveryStates.Revisado or RecoveryStates.Detenido && (j.Faltantes ?? 0) > 0))
            return EstadosDia.FaltaInsertar;
        if (js.Any(j => j.Estado is RecoveryStates.PorInsertar or RecoveryStates.Insertando))
            return EstadosDia.Recuperando;
        return EstadosDia.FaltaSubir;
    }
}
