using VoicesIntegration.Application.Abstractions.Auditoria;
using VoicesIntegration.Application.Features.Auditoria;

namespace VoicesIntegration.Tests.Application;

public sealed class AuditoriaCsvTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("root", "root")]
    [InlineData("a;b", "\"a;b\"")]
    [InlineData("dijo \"hola\"", "\"dijo \"\"hola\"\"\"")]
    [InlineData("línea\notra", "\"línea\notra\"")]
    [InlineData("1,234", "\"1,234\"")]
    public void Campo_escapa_separadores_y_comillas(string? valor, string esperado) => Assert.Equal(esperado, AuditoriaCsv.Campo(valor));

    [Theory]
    [InlineData("=HYPERLINK(\"x\")", "\"'=HYPERLINK(\"\"x\"\")\"")]
    [InlineData("+52 55", "'+52 55")]
    [InlineData("-1", "'-1")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    public void Campo_no_deja_formulas_de_Excel(string valor, string esperado) => Assert.Equal(esperado, AuditoriaCsv.Campo(valor));

    [Fact]
    public void Fila_marca_el_uso_de_root_y_usa_fecha_ordenable()
    {
        var r = new RegistroAuditoria
        {
            IdAuditoria = 7, Fecha = new DateTime(2026, 12, 15, 9, 5, 3), Usuario = "root", Accion = "LOGIN_OK", Resultado = "OK",
            Ip = "10.8.0.5", Navegador = "Mozilla/5.0 (Windows NT 10.0; Win64)",
        };
        Assert.Equal("7;2026-12-15 09:05:03;root;Sí;LOGIN_OK;OK;;;10.8.0.5;;\"Mozilla/5.0 (Windows NT 10.0; Win64)\"", AuditoriaCsv.Fila(r));
        Assert.Equal(AuditoriaCsv.Columnas.Length - 1, AuditoriaCsv.Encabezado().Count(c => c == ';'));
    }

    [Fact]
    public void Solo_root_se_marca_como_root()
    {
        Assert.True(AuditoriaCsv.EsRoot("ROOT"));
        Assert.False(AuditoriaCsv.EsRoot("root.admin"));
        Assert.False(AuditoriaCsv.EsRoot(null));
    }

    [Fact]
    public async Task LeerTodo_recorre_todas_las_paginas_con_el_mismo_filtro_y_sin_repetidos()
    {
        // 250 registros; entre la página 1 y la 2 entra uno nuevo (las páginas se recorren un lugar)
        var aud = new AuditoriaFalsa(Enumerable.Range(1, 250).Select(i => (long)i).Reverse().ToList()) { NuevoTrasPagina1 = 251 };
        var filtro = new FiltroAuditoria(new DateOnly(2026, 12, 1), null, "root", null, null, null, 1, 20);

        var ids = new List<long>();
        await foreach (var r in AuditoriaCsv.LeerTodoAsync(aud, filtro, default)) ids.Add(r.IdAuditoria);

        Assert.Equal(250, ids.Count);
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(Enumerable.Range(1, 250).Select(i => (long)i).OrderDescending(), ids);
        Assert.All(aud.Filtros, f => { Assert.Equal("root", f.Usuario); Assert.Equal(new DateOnly(2026, 12, 1), f.Desde); Assert.Equal(100, f.Size); });
    }

    private sealed class AuditoriaFalsa(List<long> ids) : IAuditoria
    {
        public long? NuevoTrasPagina1 { get; init; }
        public List<FiltroAuditoria> Filtros { get; } = [];

        public Task RegistrarAsync(EventoAuditoria evento, CancellationToken ct = default) => Task.CompletedTask;

        public Task<PaginaAuditoria> ConsultarAsync(FiltroAuditoria f, CancellationToken ct)
        {
            Filtros.Add(f);
            if (f.Page == 2 && NuevoTrasPagina1 is { } nuevo && !ids.Contains(nuevo)) ids.Insert(0, nuevo);
            var items = ids.Skip((f.Page - 1) * f.Size).Take(f.Size).Select(i => new RegistroAuditoria { IdAuditoria = i, Accion = "LOGIN_OK", Resultado = "OK" }).ToList();
            return Task.FromResult(new PaginaAuditoria(ids.Count, items));
        }
    }
}
