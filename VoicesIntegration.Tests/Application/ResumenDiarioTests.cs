using VoicesIntegration.Application.Abstractions.Inbox;
using VoicesIntegration.Application.Abstractions.Monitoring;
using VoicesIntegration.Application.Abstractions.Recovery;
using VoicesIntegration.Application.Abstractions.Resumen;
using VoicesIntegration.Application.Features.Recovery;
using VoicesIntegration.Application.Features.Resumen;

namespace VoicesIntegration.Tests.Application;

public class ResumenDiarioTests
{
    private static readonly DateOnly Dia = new(2026, 12, 10);
    private static readonly DateOnly Hoy = new(2026, 12, 15);
    private static readonly TimeOnly Ini = new(7, 0), Fin = new(22, 0);

    private static GapReport Reporte(params DowntimeWindow[] cortes) => new(Dia,
        [new HourCoverage { Hora = "10:00 - 10:59", Avisos_Blaster = 6_000, Avisos_Sms = 1_000 }], cortes);

    private static DowntimeWindow Corte(int blaster = 1_000, int sms = 20) => new()
    {
        Desde = Dia.ToDateTime(new TimeOnly(10, 0)), Hasta = Dia.ToDateTime(new TimeOnly(10, 30)),
        Minutos = 30, Avisos_Blaster_Cerca = blaster, Avisos_Sms_Cerca = sms,
    };

    private static DiaFaltantes Calcular(GapReport r, IReadOnlyList<RecoveryJob>? cargas = null, InboxStatus? bandeja = null, DateOnly? pendiente = null,
        DateOnly? dia = null) =>
        FaltantesPorDia.Calcular(dia ?? Dia, Hoy, r, cargas ?? [], bandeja ?? new(0, 0, null), Ini, Fin, pendiente);

    // ---- Cálculo del resumen ----

    [Fact]
    public void Dia_sin_cortes_queda_completo_en_los_dos_tipos()
    {
        var r = ResumenDiario.DesdeDia(Calcular(Reporte()));
        Assert.Equal(2, r.Count);
        var llamadas = r.Single(x => x.Tipo == ResumenDiario.Llamadas);
        Assert.Equal(6_000, llamadas.Guardados);
        Assert.Equal(6_000, llamadas.EnVoices);
        Assert.Equal(0, llamadas.Faltantes);
        Assert.False(llamadas.FaltantesEsEstimado);
        Assert.Equal(1_000, r.Single(x => x.Tipo == ResumenDiario.Sms).Guardados);
    }

    [Fact]
    public void Dia_sin_datos_se_guarda_en_cero_y_marcado_como_estimado()
    {
        var corte = new DowntimeWindow { Desde = Dia.ToDateTime(TimeOnly.MinValue), Hasta = Dia.AddDays(1).ToDateTime(TimeOnly.MinValue), Minutos = 1440, Tipo = "SIN_SERVICIO" };
        var r = ResumenDiario.DesdeDia(Calcular(new GapReport(Dia, [], [corte])));
        Assert.Equal(2, r.Count);
        Assert.All(r, x => { Assert.Equal(0, x.Faltantes); Assert.True(x.FaltantesEsEstimado); });
    }

    [Fact]
    public void Con_corte_sin_reporte_guarda_faltantes_estimados()
    {
        var llamadas = ResumenDiario.DesdeDia(Calcular(Reporte(Corte()))).Single(x => x.Tipo == ResumenDiario.Llamadas);
        Assert.Equal(3_000, llamadas.Faltantes);          // 1,000 avisos en 10 min × 30 min
        Assert.Equal(9_000, llamadas.EnVoices);
        Assert.True(llamadas.FaltantesEsEstimado);
    }

    [Fact]
    public void Con_reporte_revisado_los_faltantes_son_exactos()
    {
        var carga = new RecoveryJob
        {
            Estado = RecoveryStates.Revisado, Canal = RecoveryChannels.Blaster, Faltantes = 2_500, Insertadas = 0,
            Desde = Dia.ToDateTime(new TimeOnly(0, 5)), Hasta = Dia.ToDateTime(new TimeOnly(23, 50)),
        };
        var llamadas = ResumenDiario.DesdeDia(Calcular(Reporte(Corte()), [carga])).Single(x => x.Tipo == ResumenDiario.Llamadas);
        Assert.Equal(2_500, llamadas.Faltantes);
        Assert.False(llamadas.FaltantesEsEstimado);
    }

    [Fact]
    public void Recuperacion_terminada_deja_el_dia_completo()
    {
        var carga = new RecoveryJob
        {
            Estado = RecoveryStates.Terminado, Canal = RecoveryChannels.Blaster, Faltantes = 2_500, Insertadas = 2_500,
            Desde = Dia.ToDateTime(TimeOnly.MinValue), Hasta = Dia.ToDateTime(new TimeOnly(23, 59)),
        };
        var llamadas = ResumenDiario.DesdeDia(Calcular(Reporte(Corte()), [carga])).Single(x => x.Tipo == ResumenDiario.Llamadas);
        Assert.Equal(0, llamadas.Faltantes);
    }

    [Fact]
    public void Hoy_y_dias_con_avisos_en_bandeja_no_se_guardan()
    {
        Assert.Empty(ResumenDiario.DesdeDia(Calcular(Reporte(), dia: Hoy)));
        // Tipo con corte mientras la bandeja tiene avisos de ese día: no se guarda
        Assert.DoesNotContain(ResumenDiario.DesdeDia(Calcular(Reporte(Corte()), bandeja: new(500, 0, null))), r => r.Tipo == ResumenDiario.Llamadas);
        // y el servicio se salta el día completo
        Assert.True(ResumenDiario.BandejaConAvisosDelDia(new(500, 0, null), null, Dia));
        Assert.True(ResumenDiario.BandejaConAvisosDelDia(new(500, 0, null), Dia, Dia));
        Assert.False(ResumenDiario.BandejaConAvisosDelDia(new(500, 0, null), Dia.AddDays(1), Dia));
        Assert.False(ResumenDiario.BandejaConAvisosDelDia(new(0, 0, null), null, Dia));
    }

    [Fact]
    public void Se_puede_pedir_un_solo_tipo()
    {
        var r = ResumenDiario.DesdeDia(Calcular(Reporte(Corte())), ResumenDiario.Sms);
        Assert.Equal(ResumenDiario.Sms, Assert.Single(r).Tipo);
    }

    [Fact]
    public void Dias_por_calcular_son_los_que_no_tienen_los_dos_tipos()
    {
        var calc = DateTime.Now;
        ResumenDia R(DateOnly f, string t) => new(f, t, 0, 0, 0, false, calc, "x");
        var existentes = new[]
        {
            R(Hoy.AddDays(-1), ResumenDiario.Llamadas), R(Hoy.AddDays(-1), ResumenDiario.Sms),   // completo
            R(Hoy.AddDays(-2), ResumenDiario.Llamadas),                                          // le falta SMS
        };
        var dias = ResumenDiario.DiasPorCalcular(existentes, Hoy, 5);
        Assert.Equal([Hoy.AddDays(-2), Hoy.AddDays(-3), Hoy.AddDays(-4), Hoy.AddDays(-5)], dias);
        Assert.Equal(ResumenDiario.DiasHistoria, ResumenDiario.DiasPorCalcular([], Hoy).Count);
        Assert.DoesNotContain(Hoy, ResumenDiario.DiasPorCalcular([], Hoy));
    }

    [Theory]
    [InlineData("Llamadas", true)]
    [InlineData("SMS", true)]
    [InlineData("sms", false)]
    [InlineData("BLASTER", false)]
    [InlineData(null, false)]
    [InlineData("'; DROP TABLE x--", false)]
    public void Tipo_valido(string? tipo, bool esperado) => Assert.Equal(esperado, ResumenDiario.TipoValido(tipo));

    // ---- Rango de fechas ----

    [Fact]
    public void Mes_futuro_o_invalido_se_rechaza()
    {
        Assert.Null(ResumenDiario.RangoMes(2026, 12, Hoy, out var d, out var h));
        Assert.Equal(new DateOnly(2026, 12, 1), d);
        Assert.Equal(new DateOnly(2026, 12, 31), h);
        Assert.Null(ResumenDiario.RangoMes(2026, 2, Hoy, out _, out h));
        Assert.Equal(new DateOnly(2026, 2, 28), h);
        Assert.NotNull(ResumenDiario.RangoMes(2027, 1, Hoy, out _, out _));
        Assert.NotNull(ResumenDiario.RangoMes(2026, 13, Hoy, out _, out _));
        Assert.NotNull(ResumenDiario.RangoMes(1900, 1, Hoy, out _, out _));
    }

    [Fact]
    public void Recalcular_solo_dias_terminados_y_dentro_de_90()
    {
        Assert.Null(ResumenDiario.DiaRecalculable(Hoy.AddDays(-1), Hoy));
        Assert.Null(ResumenDiario.DiaRecalculable(Hoy.AddDays(-90), Hoy));
        Assert.NotNull(ResumenDiario.DiaRecalculable(Hoy, Hoy));
        Assert.NotNull(ResumenDiario.DiaRecalculable(Hoy.AddDays(1), Hoy));
        Assert.NotNull(ResumenDiario.DiaRecalculable(Hoy.AddDays(-91), Hoy));
    }

    // ---- Límite de 7 días del rango del asistente ----

    [Fact]
    public void Rango_de_hasta_7_dias_es_valido()
    {
        Assert.Equal(7, ResumenDiario.MaxDiasRango);
        Assert.Null(ResumenDiario.ValidarRango(new(2026, 12, 1), new(2026, 12, 7), Hoy));
        Assert.Null(ResumenDiario.ValidarRango(new(2026, 12, 3), new(2026, 12, 3), Hoy));
    }

    [Fact]
    public void Rango_de_8_dias_o_al_reves_o_con_hoy_se_rechaza()
    {
        Assert.Contains("Máximo 7", ResumenDiario.ValidarRango(new(2026, 12, 1), new(2026, 12, 8), Hoy));
        Assert.NotNull(ResumenDiario.ValidarRango(new(2026, 12, 7), new(2026, 12, 1), Hoy));
        Assert.NotNull(ResumenDiario.ValidarRango(new(2026, 12, 10), new(2026, 12, 15), Hoy));
    }

    [Fact]
    public void Dias_de_una_carga_tope_7()
    {
        Assert.Equal([new DateOnly(2026, 12, 9), new DateOnly(2026, 12, 10)],
            ResumenDiario.DiasDeCarga(new DateTime(2026, 12, 9, 8, 0, 0), new DateTime(2026, 12, 10, 21, 0, 0)));
        Assert.Equal(7, ResumenDiario.DiasDeCarga(new DateTime(2026, 12, 1), new DateTime(2026, 12, 12)).Count);
        Assert.Empty(ResumenDiario.DiasDeCarga(null, new DateTime(2026, 12, 1)));
    }
}
