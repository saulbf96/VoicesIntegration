using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using VoicesIntegration.Application.Abstractions.Recovery;
using VoicesIntegration.Infrastructure.Persistence;
using Xunit.Abstractions;

namespace VoicesIntegration.Tests.Infrastructure;

// Necesita una base de PRUEBAS vacia en VOICES_PRUEBA_BLOQUE; sin la variable no hace nada
public sealed class RecoveryBloqueTests(ITestOutputHelper output)
{
    private const string Columnas = "[identifier],[campaign_id],[campaign_name],[channel],[phone_number],[type],[data],[message],[call_attempts]," +
        "[duration_minutes],[duration_seconds],[duration_transfer_minutes],[duration_transfer_seconds],[credits],[dialed_at],[failed_at],[sip_code]," +
        "[sip_description],[transfer],[sip_code_transfer],[sip_description_transfer],[a_num],[status],ORIGEN,FECHA_ULTIMO_EVENTO,FECHA_LLAMADA";

    [Fact]
    public async Task El_bloque_guarda_lo_mismo_que_el_lote_y_no_duplica()
    {
        var cs = Environment.GetEnvironmentVariable("VOICES_PRUEBA_BLOQUE");
        if (string.IsNullOrWhiteSpace(cs)) { output.WriteLine("Sin VOICES_PRUEBA_BLOQUE: no se prueba."); return; }

        var repo = new RecoveryRepository(new SqlConnectionFactory(cs), NullLogger<RecoveryRepository>.Instance);
        var filas = Enumerable.Range(0, 3000).Select(Fila).ToList();
        await using var c = new SqlConnection(cs);
        await c.OpenAsync();
        Assert.Equal(0, await Escalar(c, "SELECT COUNT(*) FROM dbo.TBL_LLAMADAS_RECUPERADAS_VOICES"));

        // Una ya la guardo el webhook
        await Correr(c, $"INSERT dbo.TBL_LLAMADAS_VOICES ([identifier]) VALUES ('{filas[0].Identifier}')");

        var viejo = await Trabajo(c, 7_000_000);
        await repo.BulkLoadBatchAsync(viejo, 0, filas, CancellationToken.None);
        await repo.InsertBatchAsync(viejo, 0, CancellationToken.None);
        await Correr(c, $"SELECT {Columnas} INTO dbo.PRUEBA_VIEJO FROM dbo.TBL_LLAMADAS_RECUPERADAS_VOICES; TRUNCATE TABLE dbo.TBL_LLAMADAS_RECUPERADAS_VOICES;");

        var nuevo = await Trabajo(c, 7_000_000);
        var esperas = 0;
        Task Antes() { Interlocked.Increment(ref esperas); return Task.CompletedTask; }
        // Bloques encimados y a la vez, y luego todo repetido (como un reintento)
        var n = await Task.WhenAll(repo.InsertBlockAsync(nuevo, filas[..2000], Antes, default), repo.InsertBlockAsync(nuevo, filas[1000..], Antes, default));
        var repetido = await repo.InsertBlockAsync(nuevo, filas, Antes, default);

        Assert.Equal(2999, n.Sum());
        Assert.Equal(0, repetido);
        Assert.Equal(3, esperas);
        Assert.Equal(2999, await Escalar(c, $"SELECT INSERTADAS FROM dbo.TBL_RECUPERACIONES_VOICES WHERE JOB_ID = '{nuevo}'"));
        Assert.Equal(2999, await Escalar(c, "SELECT COUNT(*) FROM dbo.PRUEBA_VIEJO"));
        Assert.Equal(0, await Escalar(c, $"SELECT COUNT(*) FROM (SELECT {Columnas} FROM dbo.TBL_LLAMADAS_RECUPERADAS_VOICES EXCEPT SELECT * FROM dbo.PRUEBA_VIEJO) x"));
        Assert.Equal(0, await Escalar(c, $"SELECT COUNT(*) FROM (SELECT * FROM dbo.PRUEBA_VIEJO EXCEPT SELECT {Columnas} FROM dbo.TBL_LLAMADAS_RECUPERADAS_VOICES) x"));
        output.WriteLine("Bloque = lote, sin duplicados.");
    }

    [Fact]
    public async Task Las_piezas_guardan_lo_mismo_que_el_bloque_todo_o_nada()
    {
        var cs = Environment.GetEnvironmentVariable("VOICES_PRUEBA_BLOQUE");
        if (string.IsNullOrWhiteSpace(cs)) { output.WriteLine("Sin VOICES_PRUEBA_BLOQUE: no se prueba."); return; }

        var repo = new RecoveryRepository(new SqlConnectionFactory(cs), NullLogger<RecoveryRepository>.Instance);
        await using var c = new SqlConnection(cs);
        await c.OpenAsync();
        async IAsyncEnumerable<RecoveryRow> Filas(IEnumerable<RecoveryRow> l) { foreach (var f in l) { await Task.Yield(); yield return f; } }
        Task Nada() => Task.CompletedTask;
        Task Avance(int _) => Task.CompletedTask;
        string De(Guid j) => $"FROM dbo.TBL_LLAMADAS_RECUPERADAS_VOICES WHERE JOB_ID = '{j}'";

        var filas = Enumerable.Range(0, 30_000).Select(Fila).ToList();
        var bloque = await Trabajo(c, 30_000);
        Assert.Equal(30_000, await repo.InsertBlockAsync(bloque, filas, Nada, default));
        await Correr(c, $"SELECT {Columnas} INTO dbo.PRUEBA_BLOQUE {De(bloque)}; DELETE {De(bloque)};");

        // Una ya es del webhook, otra ya esta en recuperadas, y tres vienen repetidas (una en mayusculas)
        await Correr(c, $"INSERT dbo.TBL_LLAMADAS_VOICES ([identifier]) VALUES ('{filas[0].Identifier}')");
        var previa = await Trabajo(c, 1);
        Assert.Equal(1, await repo.InsertBlockAsync(previa, [filas[1]], Nada, default));
        var archivo = filas.Concat([filas[5], filas[6], filas[7] with { Identifier = filas[7].Identifier.ToUpperInvariant() }]).ToList();

        // Falla a la mitad: no entra nada, no quedan piezas y el avance regresa
        var j = await Trabajo(c, 29_998);
        await Correr(c, $"UPDATE dbo.TBL_RECUPERACIONES_VOICES SET FILAS_LEIDAS = {archivo.Count} WHERE JOB_ID = '{j}'");
        async IAsyncEnumerable<RecoveryRow> SeCorta()
        {
            foreach (var f in filas.Take(20_000)) yield return f;
            await repo.AddInsertedAsync(j, 20_000, default);
            throw new IOException("se corto");
        }
        await Assert.ThrowsAsync<IOException>(() => repo.InsertPiecesAsync(j, SeCorta(), Avance, Nada, default));
        Assert.Equal(0, await Escalar(c, $"SELECT COUNT(*) {De(j)}"));
        Assert.Equal(0, await Escalar(c, "SELECT COUNT(*) FROM sys.tables WHERE name LIKE 'TBL_RECUPERACION_PIEZA_%'"));
        Assert.Equal(0, await Escalar(c, $"SELECT INSERTADAS FROM dbo.TBL_RECUPERACIONES_VOICES WHERE JOB_ID = '{j}'"));

        Assert.Equal(29_998, await repo.InsertPiecesAsync(j, Filas(archivo), Avance, Nada, default));
        Assert.Equal(0, await repo.InsertPiecesAsync(j, Filas(archivo), Avance, Nada, default));   // repetido: nada nuevo
        Assert.Equal(29_998, await Escalar(c, $"SELECT INSERTADAS FROM dbo.TBL_RECUPERACIONES_VOICES WHERE JOB_ID = '{j}'"));
        Assert.Equal(0, await Escalar(c, "SELECT COUNT(*) FROM (SELECT [identifier] FROM dbo.TBL_LLAMADAS_RECUPERADAS_VOICES GROUP BY [identifier] HAVING COUNT(*) > 1) x"));
        Assert.Equal(0, await Escalar(c, "SELECT COUNT(*) FROM sys.tables WHERE name LIKE 'TBL_RECUPERACION_PIEZA_%'"));

        // Dato por dato igual que el bloque (menos la del webhook, que no entra)
        var todas = $"(JOB_ID = '{j}' OR JOB_ID = '{previa}')";
        Assert.Equal(1, await Escalar(c, $"SELECT COUNT(*) FROM (SELECT * FROM dbo.PRUEBA_BLOQUE EXCEPT SELECT {Columnas} FROM dbo.TBL_LLAMADAS_RECUPERADAS_VOICES WHERE {todas}) x"));
        Assert.Equal(0, await Escalar(c, $"SELECT COUNT(*) FROM (SELECT {Columnas} FROM dbo.TBL_LLAMADAS_RECUPERADAS_VOICES WHERE {todas} EXCEPT SELECT * FROM dbo.PRUEBA_BLOQUE) x"));

        // Despues una carga chica sigue entrando normal, en su propio rango
        var chica = await Trabajo(c, 100);
        Assert.Equal(100, await repo.InsertBlockAsync(chica, Enumerable.Range(0, 100).Select(Fila).ToList(), Nada, default));
        Assert.Equal(1, await Escalar(c, $"SELECT CASE WHEN (SELECT MIN(ID_LLAMADA) {De(chica)}) > (SELECT MAX(ID_LLAMADA) {De(j)}) THEN 1 ELSE 0 END"));
        output.WriteLine("Piezas = bloque, todo o nada.");
    }

    [Fact]
    public async Task La_limpieza_completa_a_num_y_no_toca_otra_carga()
    {
        var cs = Environment.GetEnvironmentVariable("VOICES_PRUEBA_BLOQUE");
        if (string.IsNullOrWhiteSpace(cs)) { output.WriteLine("Sin VOICES_PRUEBA_BLOQUE: no se prueba."); return; }

        var repo = new RecoveryRepository(new SqlConnectionFactory(cs), NullLogger<RecoveryRepository>.Instance);
        await using var c = new SqlConnection(cs);
        await c.OpenAsync();
        async IAsyncEnumerable<RecoveryRow> Filas(IEnumerable<RecoveryRow> l) { foreach (var f in l) { await Task.Yield(); yield return f; } }
        const string Contar = "SELECT COUNT(*) FROM dbo.TBL_RECUPERACION_DETALLE_VOICES WHERE JOB_ID = ";

        // 0-99 ya las tenia el webhook (la 0 sin a_num y la 1 repetida); 100-199 quedan en recuperadas
        var filas = Enumerable.Range(0, 200).Select(Fila).ToList();
        filas[0] = filas[0] with { ANum = null };
        filas.Add(filas[1]);
        foreach (var f in filas.Take(100)) await Correr(c, $"INSERT dbo.TBL_LLAMADAS_VOICES ([identifier]) VALUES ('{f.Identifier}')");

        var otra = await Trabajo(c, 1);
        var esta = await Trabajo(c, 100);
        Assert.Equal(50, await repo.BulkLoadLightAsync(otra, Filas(Enumerable.Range(0, 50).Select(Fila)), _ => Task.CompletedTask, default));
        Assert.Equal(201, await repo.BulkLoadLightAsync(esta, Filas(filas), _ => Task.CompletedTask, default));
        Assert.Equal(100, await repo.InsertBlockAsync(esta, filas.Take(200).ToList(), () => Task.CompletedTask, default));
        await repo.InsertMissingAsync(esta, default);

        Assert.Equal(99, await Escalar(c, $"SELECT COUNT(*) FROM dbo.TBL_COMPLEMENTO_LLAMADAS_VOICES WHERE JOB_ID = '{esta}' AND [a_num] = '5512345678'"));
        Assert.Equal(1, await Escalar(c, $"SELECT COUNT(*) FROM dbo.TBL_RECUPERACIONES_VOICES WHERE JOB_ID = '{esta}' AND ESTADO = 'TERMINADO' AND INSERTADAS = 100 AND A_NUM_ACTUALIZADOS = 99"));
        Assert.Equal(0, await Escalar(c, $"{Contar}'{esta}'"));
        Assert.Equal(50, await Escalar(c, $"{Contar}'{otra}'"));

        // Ya sola en la tabla: se vacia de golpe
        await repo.InsertMissingAsync(otra, default);
        Assert.Equal(0, await Escalar(c, "SELECT COUNT(*) FROM dbo.TBL_RECUPERACION_DETALLE_VOICES"));
        output.WriteLine("Limpieza correcta.");
    }

    private static RecoveryRow Fila(int i) => new(
        Guid.NewGuid().ToString(), "c" + i % 5, "CAMPAÑA Ñandú " + i % 5, "BLASTER", "5512345678", "MOVIL",
        i % 7 == 0 ? null : "{\"a\":\"é" + i + "\"}", i % 11 == 0 ? null : new string('m', i % 5000), 1, 0, i % 60, null, null, 0.5m,
        i % 4 == 0 ? null : new DateTime(2026, 11, 2, 9, 0, 0).AddMilliseconds(i), i % 4 == 0 ? new DateTime(2026, 11, 2, 9, 0, 0).AddSeconds(i) : null,
        i % 3 == 0 ? 200 : 486, "Busy Here", i % 13 == 0 ? true : i % 2 == 0 ? false : null, i % 13 == 0 ? 200 : null, null, "5512345678");

    private static async Task<Guid> Trabajo(SqlConnection c, int faltantes)
    {
        var id = Guid.NewGuid();
        await Correr(c, $"INSERT dbo.TBL_RECUPERACIONES_VOICES (JOB_ID, ARCHIVO, TAMANO_BYTES, ESTADO, FALTANTES, HASTA) VALUES ('{id}', N'prueba', 1, 'INSERTANDO', {faltantes}, '20261107')");
        return id;
    }

    private static async Task Correr(SqlConnection c, string sql) { await using var k = new SqlCommand(sql, c); await k.ExecuteNonQueryAsync(); }
    private static async Task<int> Escalar(SqlConnection c, string sql) { await using var k = new SqlCommand(sql, c); return Convert.ToInt32(await k.ExecuteScalarAsync()); }
}
