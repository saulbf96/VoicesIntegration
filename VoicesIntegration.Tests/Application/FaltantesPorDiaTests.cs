using VoicesIntegration.Application.Abstractions.Inbox;
using VoicesIntegration.Application.Abstractions.Monitoring;
using VoicesIntegration.Application.Abstractions.Recovery;
using VoicesIntegration.Application.Features.Recovery;

namespace VoicesIntegration.Tests.Application;

public class FaltantesPorDiaTests
{
    private static readonly DateOnly Dia = new(2026, 12, 10);
    private static readonly DateOnly Hoy = new(2026, 12, 15);
    private static readonly TimeOnly Ini = new(7, 0), Fin = new(22, 0);
    private static readonly InboxStatus BandejaVacia = new(0, 0, null);

    private static GapReport Reporte(params DowntimeWindow[] cortes) => new(Dia,
        [new HourCoverage { Hora = "10:00 - 10:59", Avisos_Blaster = 6_000, Avisos_Sms = 1_000 },
         new HourCoverage { Hora = "11:00 - 11:59", Avisos_Blaster = 4_000, Avisos_Sms = 500 }],
        cortes);

    // Corte de 30 min (10:00 a 10:30) con 1,000 llamadas y 20 SMS en los 10 min alrededor
    private static DowntimeWindow Corte(int blaster = 1_000, int sms = 20, int h1 = 10, int m1 = 0, int h2 = 10, int m2 = 30) => new()
    {
        Desde = Dia.ToDateTime(new TimeOnly(h1, m1)), Hasta = Dia.ToDateTime(new TimeOnly(h2, m2)),
        Minutos = (h2 - h1) * 60 + m2 - m1, Avisos_Blaster_Cerca = blaster, Avisos_Sms_Cerca = sms,
    };

    private static RecoveryJob Carga(string estado, int? faltantes = null, int? insertadas = null, string canal = RecoveryChannels.Blaster) => new()
    {
        Estado = estado, Canal = canal, Faltantes = faltantes, Insertadas = insertadas,
        Desde = Dia.ToDateTime(new TimeOnly(0, 5)), Hasta = Dia.ToDateTime(new TimeOnly(23, 50)),
    };

    private static CanalDia Calcular(GapReport r, IReadOnlyList<RecoveryJob>? cargas = null, InboxStatus? bandeja = null,
        DateOnly? diaPendiente = null, string canal = RecoveryChannels.Blaster) =>
        FaltantesPorDia.Calcular(Dia, Hoy, r, cargas ?? [], bandeja ?? BandejaVacia, Ini, Fin, diaPendiente).Canales.Single(c => c.Canal == canal);

    [Fact]
    public void Sin_cortes_esta_completo_y_cuenta_los_guardados()
    {
        var c = Calcular(Reporte());
        Assert.Equal(EstadosDia.Completo, c.Estado);
        Assert.Equal(10_000, c.Guardados);
        Assert.Equal(0, c.Faltan);
        Assert.Equal(10_000, c.EnVoices);
    }

    [Fact]
    public void Corte_sin_carga_falta_subir_con_estimado_por_ritmo()
    {
        var c = Calcular(Reporte(Corte()));
        Assert.Equal(EstadosDia.FaltaSubir, c.Estado);
        Assert.True(c.FaltanEsEstimado);
        Assert.Equal(3_000, c.Faltan);            // 1,000 / 10 min = 100 por minuto × 30 min
        Assert.Equal(13_000, c.EnVoices);
        Assert.Equal(30, c.MinutosSinServicio);
    }

    [Fact]
    public void Tipo_sin_campana_alrededor_del_corte_no_cuenta()
    {
        var sms = Calcular(Reporte(Corte(sms: FaltantesPorDia.Umbral - 1)), canal: RecoveryChannels.Sms);
        Assert.Equal(EstadosDia.Completo, sms.Estado);
        Assert.Empty(sms.Cortes);
    }

    [Fact]
    public void Corte_fuera_del_horario_no_cuenta_y_se_recorta_al_horario()
    {
        Assert.Equal(EstadosDia.Completo, Calcular(Reporte(Corte(h1: 3, m1: 0, h2: 5, m2: 0))).Estado);
        var c = Calcular(Reporte(Corte(h1: 6, m1: 30, h2: 7, m2: 20)));
        Assert.Equal(20, c.MinutosSinServicio);
        Assert.Equal(new DateTime(2026, 12, 10, 7, 0, 0), c.Cortes.Single().Desde);
    }

    // Todo el día apagada (p. ej. el servidor aún no existía): sin avisos alrededor no se puede decir "completo"
    private static GapReport SinServicioTodoElDia() => new(Dia, [], [new DowntimeWindow
    {
        Desde = Dia.ToDateTime(TimeOnly.MinValue), Hasta = Dia.AddDays(1).ToDateTime(TimeOnly.MinValue), Minutos = 1440, Tipo = "SIN_SERVICIO",
    }]);

    [Fact]
    public void Dia_sin_servicio_y_sin_avisos_queda_sin_datos_no_completo()
    {
        var d = FaltantesPorDia.Calcular(Dia, Hoy, SinServicioTodoElDia(), [], BandejaVacia, Ini, Fin, null);
        Assert.All(d.Canales, c => { Assert.Equal(EstadosDia.SinDatos, c.Estado); Assert.Equal(0, c.Faltan); Assert.True(c.FaltanEsEstimado); });
        Assert.True(d.ConFaltantes);
    }

    [Fact]
    public void Dia_sin_datos_pasa_a_completo_solo_en_el_tipo_que_se_recupero()
    {
        Assert.Equal(EstadosDia.Completo, Calcular(SinServicioTodoElDia(), [Carga(RecoveryStates.Terminado, 900, 900)]).Estado);
        Assert.Equal(EstadosDia.SinDatos, Calcular(SinServicioTodoElDia(), [Carga(RecoveryStates.Terminado, 900, 900)], canal: RecoveryChannels.Sms).Estado);
        var revisada = Calcular(SinServicioTodoElDia(), [Carga(RecoveryStates.Revisado, 900)]);
        Assert.Equal(EstadosDia.FaltaInsertar, revisada.Estado);
        Assert.Equal(900, revisada.Faltan);
    }

    [Fact]
    public void Reinicio_corto_sin_campana_sigue_completo()
    {
        var c = Calcular(Reporte(Corte(blaster: 0, sms: 0) with { Tipo = "SIN_SERVICIO" }));
        Assert.Equal(EstadosDia.Completo, c.Estado);
    }

    [Fact]
    public void Carga_terminada_lo_deja_completo()
    {
        var c = Calcular(Reporte(Corte()), [Carga(RecoveryStates.Terminado, 2_900, 2_900)]);
        Assert.Equal(EstadosDia.Completo, c.Estado);
        Assert.Equal(0, c.Faltan);
    }

    [Fact]
    public void Carga_revisada_con_faltantes_da_el_numero_exacto()
    {
        var c = Calcular(Reporte(Corte()), [Carga(RecoveryStates.Revisado, 2_874)]);
        Assert.Equal(EstadosDia.FaltaInsertar, c.Estado);
        Assert.False(c.FaltanEsEstimado);
        Assert.Equal(2_874, c.Faltan);
    }

    [Fact]
    public void Detenida_cuenta_lo_que_aun_falta_insertar()
    {
        var c = Calcular(Reporte(Corte()), [Carga(RecoveryStates.Detenido, 2_874, 1_000)]);
        Assert.Equal(EstadosDia.FaltaInsertar, c.Estado);
        Assert.Equal(1_874, c.Faltan);
    }

    [Fact]
    public void Insertando_esta_recuperando()
    {
        var c = Calcular(Reporte(Corte()), [Carga(RecoveryStates.Insertando, 2_874, 500)]);
        Assert.Equal(EstadosDia.Recuperando, c.Estado);
        Assert.Equal(2_374, c.Faltan);
    }

    [Fact]
    public void Carga_de_otro_tipo_o_de_otro_dia_no_cuenta()
    {
        var otroDia = Carga(RecoveryStates.Terminado) with { Desde = new DateTime(2026, 12, 11, 1, 0, 0), Hasta = new DateTime(2026, 12, 11, 23, 0, 0) };
        Assert.Equal(EstadosDia.FaltaSubir, Calcular(Reporte(Corte()), [Carga(RecoveryStates.Terminado, canal: RecoveryChannels.Sms), otroDia]).Estado);
    }

    [Fact]
    public void Con_avisos_de_ese_dia_en_la_bandeja_esta_esperando()
    {
        var c = Calcular(Reporte(Corte()), bandeja: new InboxStatus(1_200, 0, DateTimeOffset.UtcNow), diaPendiente: Dia);
        Assert.Equal(EstadosDia.EsperandoBandeja, c.Estado);
    }

    [Fact]
    public void Pendientes_de_un_dia_posterior_no_lo_detienen()
    {
        var c = Calcular(Reporte(Corte()), bandeja: new InboxStatus(1_200, 0, DateTimeOffset.UtcNow), diaPendiente: Dia.AddDays(1));
        Assert.Equal(EstadosDia.FaltaSubir, c.Estado);
    }

    [Fact]
    public void Hoy_no_se_recupera()
    {
        var d = FaltantesPorDia.Calcular(Hoy, Hoy, Reporte(Corte()), [], BandejaVacia, Ini, Fin, null);
        Assert.True(d.Hoy);
        Assert.All(d.Canales, c => Assert.Equal(EstadosDia.Hoy, c.Estado));
        Assert.False(d.ConFaltantes);
    }

    [Fact]
    public void Dia_mexico_usa_hora_de_mexico_no_utc() =>
        Assert.Equal(new DateOnly(2026, 12, 14), FaltantesPorDia.DiaMexico(new DateTimeOffset(2026, 12, 15, 2, 0, 0, TimeSpan.Zero)));
}
