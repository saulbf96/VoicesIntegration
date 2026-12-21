using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using VoicesIntegration.Application.Abstractions.Recovery;
using VoicesIntegration.Infrastructure.Persistence;
using Xunit.Abstractions;

namespace VoicesIntegration.Tests.Infrastructure;

public sealed class RecoveryBulkMedicionTests(ITestOutputHelper output)
{
    private const string Prefijo = "MEDICION-BULK-";

    [Fact]
    public async Task Medir_LotesDe2000_ComoLaRecuperacion()
    {
        var cs = Environment.GetEnvironmentVariable("VOICES_MEDICION_BD");
        if (string.IsNullOrWhiteSpace(cs)) { output.WriteLine("Sin VOICES_MEDICION_BD: no se mide."); return; }

        var lotes = int.TryParse(Environment.GetEnvironmentVariable("VOICES_MEDICION_LOTES"), out var l) ? l : 10;
        var repo = new RecoveryRepository(new SqlConnectionFactory(cs), new OutputLogger(output));
        var rnd = new Random(7);
        try
        {
            for (var b = 0; b < lotes; b++)
            {
                var rows = Enumerable.Range(0, 2000).Select(i => Fila(rnd)).ToList();
                Assert.True(await repo.BulkInsertFinalAsync(Guid.NewGuid(), rows, CancellationToken.None));
            }
        }
        finally
        {
            await using var c = new SqlConnection(cs);
            await c.OpenAsync();
            await using var cmd = new SqlCommand($"DELETE FROM dbo.TBL_LLAMADAS_RECUPERADAS_VOICES WHERE [identifier] LIKE '{Prefijo}%'", c) { CommandTimeout = 0 };
            output.WriteLine($"Limpieza: {await cmd.ExecuteNonQueryAsync()} filas de prueba borradas.");
        }
    }

    [Fact]
    public async Task Medir_CaminoTablaDePaso_MasSp20()
    {
        var cs = Environment.GetEnvironmentVariable("VOICES_MEDICION_BD");
        if (string.IsNullOrWhiteSpace(cs)) { output.WriteLine("Sin VOICES_MEDICION_BD: no se mide."); return; }

        var lotes = int.TryParse(Environment.GetEnvironmentVariable("VOICES_MEDICION_LOTES"), out var l) ? l : 10;
        var repo = new RecoveryRepository(new SqlConnectionFactory(cs), new OutputLogger(output));
        var rnd = new Random(11);
        var filas = int.TryParse(Environment.GetEnvironmentVariable("VOICES_MEDICION_FILAS"), out var f) ? f : 2000;
        var job = Guid.NewGuid();
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (var b = 0; b < lotes; b++)
            {
                var rows = Enumerable.Range(0, filas).Select(i => Fila(rnd)).ToList();
                await repo.BulkLoadBatchAsync(job, b, rows, CancellationToken.None);
                await repo.InsertBatchAsync(job, b, CancellationToken.None);
            }
            output.WriteLine($"TOTAL {lotes * filas} filas en {sw.ElapsedMilliseconds} ms ({lotes * filas * 1000.0 / sw.ElapsedMilliseconds:N0} filas/s)");

            await using var c = new SqlConnection(cs);
            await c.OpenAsync();
            await using var n = new SqlCommand($"SELECT COUNT(*) FROM dbo.TBL_LLAMADAS_RECUPERADAS_VOICES WHERE [identifier] LIKE '{Prefijo}%' AND ORIGEN = 'RECUPERACION'", c);
            Assert.Equal(lotes * filas, (int)(await n.ExecuteScalarAsync())!);
        }
        finally
        {
            await using var c = new SqlConnection(cs);
            await c.OpenAsync();
            await using var cmd = new SqlCommand(
                $"DELETE FROM dbo.TBL_LLAMADAS_RECUPERADAS_VOICES WHERE [identifier] LIKE '{Prefijo}%'; DELETE FROM dbo.TBL_RECUPERACION_CARGA_VOICES WHERE JOB_ID = '{job}';", c) { CommandTimeout = 0 };
            output.WriteLine($"Limpieza: {await cmd.ExecuteNonQueryAsync()} filas de prueba borradas.");
        }
    }

    // Lee un reporte REAL (VOICES_MEDICION_ARCHIVO) y lo carga en modo ligero; borra lo que cargo
    [Fact]
    public async Task Medir_LecturaLigera_DelArchivo()
    {
        var cs = Environment.GetEnvironmentVariable("VOICES_MEDICION_BD");
        var archivo = Environment.GetEnvironmentVariable("VOICES_MEDICION_ARCHIVO");
        if (string.IsNullOrWhiteSpace(cs) || string.IsNullOrWhiteSpace(archivo)) { output.WriteLine("Sin base o archivo: no se mide."); return; }

        var max = int.TryParse(Environment.GetEnvironmentVariable("VOICES_MEDICION_FILAS"), out var f) ? f : 1_000_000;
        var repo = new RecoveryRepository(new SqlConnectionFactory(cs), new OutputLogger(output));
        var job = Guid.NewGuid();
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var n = await repo.BulkLoadLightAsync(job, Primeras(new VoicesIntegration.Infrastructure.Recovery.CsvRecoveryFileReader().ReadAsync(archivo, true, null, default), max), _ => Task.CompletedTask, default);
            output.WriteLine($"LIGERO {n} filas en {sw.ElapsedMilliseconds} ms ({n * 1000.0 / sw.ElapsedMilliseconds:N0} filas/s)");
            Assert.Equal(max, n);
        }
        finally
        {
            await using var c = new SqlConnection(cs);
            await c.OpenAsync();
            await using var cmd = new SqlCommand($"DELETE FROM dbo.TBL_RECUPERACION_DETALLE_VOICES WHERE JOB_ID = '{job}'", c) { CommandTimeout = 0 };
            await cmd.ExecuteNonQueryAsync();
        }
    }

    private static async IAsyncEnumerable<RecoveryRow> Primeras(IAsyncEnumerable<RecoveryRow> filas, int max)
    {
        await foreach (var f in filas) { yield return f; if (--max == 0) yield break; }
    }

    private static RecoveryRow Fila(Random r)
    {
        var data = "{" + string.Join(",", Enumerable.Range(0, 20).Select(k => $"\"campo{k}\":\"{new string((char)('a' + r.Next(26)), 60)}\"")) + "}";
        var dial = new DateTime(2026, 11, 7, 8, 0, 0).AddSeconds(r.Next(50_000));
        return new RecoveryRow(Prefijo + Guid.NewGuid().ToString("N"), "c" + r.Next(500), "CAMPAÑA PRUEBA " + r.Next(500), "voice",
            "55" + r.Next(10_000_000, 99_999_999), "ivr", data, "mensaje de prueba", 1, 0, r.Next(60), null, null,
            0.5m, dial, null, 200, "OK", false, null, null, "5512345678");
    }

    private sealed class OutputLogger(ITestOutputHelper o) : ILogger<RecoveryRepository>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => o.WriteLine(formatter(state, exception));
    }
}
