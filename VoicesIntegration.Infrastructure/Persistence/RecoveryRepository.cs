using System.Data;
using Dapper;
using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using VoicesIntegration.Application.Abstractions.Recovery;

namespace VoicesIntegration.Infrastructure.Persistence;

internal sealed class RecoveryRepository(ISqlConnectionFactory connectionFactory, ILogger<RecoveryRepository> logger) : IRecoveryRepository
{
    private const string Estado = "dbo.USP_RECUPERACION_ESTADO_VOICES";
    private const string Detalle = "dbo.TBL_RECUPERACION_DETALLE_VOICES";
    private const string Carga = "dbo.TBL_RECUPERACION_CARGA_VOICES";
    internal const int EnviosLigeros = 4;
    // Los envios van SIN EnableStreaming: con textos largos (data, message) mandaba 13 veces menos filas por segundo
    private const string Final = "dbo.TBL_LLAMADAS_RECUPERADAS_VOICES";

    public Task CreateAsync(Guid jobId, string fileName, long sizeBytes, string? user, string canal, CancellationToken ct) =>
        ExecAsync(Estado, new { JobId = jobId, Estado = RecoveryStates.Subido, Archivo = Cut(fileName, 260), TamanoBytes = sizeBytes, Usuario = Cut(user, 100), Canal = canal }, 30, ct);

    // La tabla de SMS conserva su indice (el SP trabaja lote por lote): sin TableLock para que los envios no se esperen
    public Task<int> BulkLoadSmsAsync(Guid jobId, IAsyncEnumerable<SmsRecoveryRow> rows, Func<int, Task> onProgress, CancellationToken ct) =>
        EnviarEnParaleloAsync(rows, "dbo.TBL_RECUPERACION_SMS_VOICES", SmsRecoveryDataReader.Columns, SqlBulkCopyOptions.Default,
            (lote, filas) => new SmsRecoveryDataReader(jobId, lote, filas), onProgress, ct);

    public Task CompareSmsAsync(Guid jobId, CancellationToken ct) =>
        ExecAsync("dbo.USP_RECUPERACION_SMS_COMPARAR_VOICES", new { JobId = jobId }, 0, ct);

    public Task InsertSmsAsync(Guid jobId, CancellationToken ct) =>
        ExecAsync("dbo.USP_RECUPERACION_SMS_INSERTAR_VOICES", new { JobId = jobId, Cancelar = false }, 0, ct);

    public Task UpdateAsync(Guid jobId, string? state, int? rowsRead, string? message, CancellationToken ct) =>
        ExecAsync(Estado, new { JobId = jobId, Estado = state, FilasLeidas = rowsRead, Mensaje = message }, 30, ct);

    public async Task<RecoveryJob?> GetAsync(Guid jobId, CancellationToken ct)
    {
        await using var c = connectionFactory.Create();
        return await c.QueryFirstOrDefaultAsync<RecoveryJob>(new CommandDefinition(Estado, new { JobId = jobId, Consultar = true },
            commandType: CommandType.StoredProcedure, commandTimeout: 30, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<RecoveryJob>> ListAsync(CancellationToken ct)
    {
        await using var c = connectionFactory.Create();
        return (await c.QueryAsync<RecoveryJob>(new CommandDefinition(Estado, new { JobId = (Guid?)null, Consultar = true },
            commandType: CommandType.StoredProcedure, commandTimeout: 30, cancellationToken: ct))).ToList();
    }

    public async Task<RecoveryPage> HistoryAsync(DateOnly? desde, DateOnly? hasta, string? canal, string? q, string? estado, int page, int size, CancellationToken ct)
    {
        await using var c = connectionFactory.Create();
        // @Hasta solo se manda si viene: con el SP 33 anterior (sin @Hasta) el historial sigue funcionando por día
        var p = new DynamicParameters(new { Dia = desde?.ToDateTime(TimeOnly.MinValue), Canal = canal, Q = Cut(q, 260), Estado = estado, Page = page, Size = size });
        if (hasta is { } h) p.Add("Hasta", h.ToDateTime(TimeOnly.MinValue), DbType.Date);
        using var r = await c.QueryMultipleAsync(new CommandDefinition("dbo.USP_RECUPERACION_HISTORIAL_VOICES", p,
            commandType: CommandType.StoredProcedure, commandTimeout: 30, cancellationToken: ct));
        var total = await r.ReadSingleAsync<int>();
        var items = (await r.ReadAsync<RecoveryJob>()).ToList();
        return new RecoveryPage(total, items);
    }

    // La tabla temporal de llamadas no tiene indices: con TableLock los envios no se estorban
    public Task<int> BulkLoadLightAsync(Guid jobId, IAsyncEnumerable<RecoveryRow> rows, Func<int, Task> onProgress, CancellationToken ct) =>
        EnviarEnParaleloAsync(rows, Detalle, RecoveryRowDataReader.LightColumns, SqlBulkCopyOptions.TableLock,
            (lote, filas) => RecoveryRowDataReader.LightBlock(jobId, lote, filas), onProgress, ct);

    // Un lector y varios envios a la vez
    private async Task<int> EnviarEnParaleloAsync<T>(IAsyncEnumerable<T> rows, string tabla, string[] columnas, SqlBulkCopyOptions opciones,
        Func<int, List<T>, System.Data.Common.DbDataReader> crearLector, Func<int, Task> onProgress, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var porEnviar = Channel.CreateBounded<(int Lote, List<T> Filas)>(new BoundedChannelOptions(EnviosLigeros) { SingleWriter = true });
        var enviadas = 0;
        var avance = new SemaphoreSlim(1, 1);

        async Task EnviarAsync()
        {
            try
            {
                await using var c = connectionFactory.CreateForBulk();
                await c.OpenAsync(cts.Token);
                await foreach (var (lote, filas) in porEnviar.Reader.ReadAllAsync(cts.Token))
                {
                    using var bulk = new SqlBulkCopy(c, opciones, null)
                    {
                        DestinationTableName = tabla, BulkCopyTimeout = 0, BatchSize = filas.Count
                    };
                    foreach (var col in columnas) bulk.ColumnMappings.Add(col, col);
                    await using var reader = crearLector(lote, filas);
                    await bulk.WriteToServerAsync(reader, cts.Token);

                    await avance.WaitAsync(cts.Token);
                    try { enviadas += filas.Count; await onProgress(enviadas); }
                    finally { avance.Release(); }
                }
            }
            catch { await cts.CancelAsync(); throw; }
        }

        async Task LeerAsync()
        {
            try
            {
                var lote = 0;
                var filas = new List<T>(RecoveryRowDataReader.TamanoLigero);
                await foreach (var r in rows.WithCancellation(cts.Token))
                {
                    filas.Add(r);
                    if (filas.Count < RecoveryRowDataReader.TamanoLigero) continue;
                    await porEnviar.Writer.WriteAsync((lote++, filas), cts.Token);
                    filas = new List<T>(RecoveryRowDataReader.TamanoLigero);
                }
                if (filas.Count > 0) await porEnviar.Writer.WriteAsync((lote, filas), cts.Token);
            }
            catch { await cts.CancelAsync(); throw; }
            finally { porEnviar.Writer.TryComplete(); }
        }

        var tareas = Enumerable.Range(0, EnviosLigeros).Select(_ => Task.Run(EnviarAsync, CancellationToken.None))
            .Prepend(Task.Run(LeerAsync, CancellationToken.None)).ToArray();
        await EsperarTodasAsync(tareas, ct);
        await onProgress(enviadas);
        return enviadas;
    }

    public async Task<IdentifierSet> GetMissingIdsAsync(Guid jobId, CancellationToken ct)
    {
        var set = new IdentifierSet();
        await using var c = connectionFactory.Create();
        await c.OpenAsync(ct);
        await using var cmd = new SqlCommand("dbo.USP_RECUPERACION_FALTANTES_VOICES", c) { CommandType = CommandType.StoredProcedure, CommandTimeout = 0 };
        cmd.Parameters.Add(new SqlParameter("@JobId", SqlDbType.UniqueIdentifier) { Value = jobId });
        await using var rd = await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess, ct);
        while (await rd.ReadAsync(ct)) set.Add(rd.GetString(0));
        return set;
    }

    public async Task BulkLoadBatchAsync(Guid jobId, int lote, IReadOnlyList<RecoveryRow> rows, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        await BulkLoadBatchOnceAsync(jobId, lote, rows, ct);
        logger.LogInformation("[RECOVERY CARGA] Lote={Lote} Filas={Filas} {Ms}ms (tabla de paso)", lote, rows.Count, sw.ElapsedMilliseconds);
    }

    private async Task BulkLoadBatchOnceAsync(Guid jobId, int lote, IReadOnlyList<RecoveryRow> rows, CancellationToken ct)
    {
        await using var c = connectionFactory.CreateForBulk();
        await c.OpenAsync(ct);
        using var bulk = new SqlBulkCopy(c, SqlBulkCopyOptions.Default, null)
        {
            DestinationTableName = Carga, BulkCopyTimeout = 0, BatchSize = rows.Count
        };
        foreach (var col in RecoveryRowDataReader.FullColumns) bulk.ColumnMappings.Add(col, col);
        await using var reader = RecoveryRowDataReader.Full(jobId, lote, rows);
        await bulk.WriteToServerAsync(reader, ct);
    }



    // Un solo INSERT a la vez en la tabla final: varios juntos se estorban y salen mas lentos
    private static readonly SemaphoreSlim TurnoFinal = new(1, 1);

    public async Task<int> InsertBlockAsync(Guid jobId, IReadOnlyList<RecoveryRow> rows, Func<Task> antesDeGuardar, CancellationToken ct)
    {
        for (var intento = 1; ; intento++)
        {
            try { return await InsertBlockOnceAsync(jobId, rows, antesDeGuardar, ct); }
            catch (SqlException ex) when (ex.Number == 1205 && intento < 3)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(200 * intento), ct);
            }
        }
    }

    // La tabla temporal vive en esta conexion: si algo falla o se detiene, SQL la borra sola
    private async Task<int> InsertBlockOnceAsync(Guid jobId, IReadOnlyList<RecoveryRow> rows, Func<Task> antesDeGuardar, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        await using var c = connectionFactory.CreateForBulk();
        await c.OpenAsync(ct);
        await c.ExecuteAsync(new CommandDefinition(
            $"DROP TABLE IF EXISTS #BLOQUE_RECUPERACION; SELECT TOP (0) * INTO #BLOQUE_RECUPERACION FROM {Carga};", commandTimeout: 60, cancellationToken: ct));

        using (var bulk = new SqlBulkCopy(c, SqlBulkCopyOptions.TableLock, null)
               {
                   DestinationTableName = "#BLOQUE_RECUPERACION", BulkCopyTimeout = 0, BatchSize = rows.Count
               })
        {
            foreach (var col in RecoveryRowDataReader.FullColumns) bulk.ColumnMappings.Add(col, col);
            await using var reader = RecoveryRowDataReader.Full(jobId, 0, rows);
            await bulk.WriteToServerAsync(reader, ct);
        }
        var cargaMs = sw.ElapsedMilliseconds;

        await TurnoFinal.WaitAsync(ct);
        try
        {
            await antesDeGuardar();
            var turnoMs = sw.ElapsedMilliseconds;
            var n = await c.ExecuteScalarAsync<int>(new CommandDefinition("dbo.USP_RECUPERACION_INSERTAR_BLOQUE_VOICES", new { JobId = jobId },
                commandType: CommandType.StoredProcedure, commandTimeout: 0, cancellationToken: ct));
            logger.LogInformation("[RECOVERY BLOQUE] Filas={Filas} Insertadas={Insertadas} Carga={Carga}ms Turno={Turno}ms Guardar={Guardar}ms",
                rows.Count, n, cargaMs, turnoMs - cargaMs, sw.ElapsedMilliseconds - turnoMs);
            return n;
        }
        finally { TurnoFinal.Release(); }
    }

    private static readonly TimeZoneInfo Mexico = FindMexico();

    public async Task<bool> BulkInsertFinalAsync(Guid jobId, IReadOnlyList<RecoveryRow> rows, CancellationToken ct)
    {
        for (var intento = 1; ; intento++)
        {
            try { return await BulkInsertFinalOnceAsync(jobId, rows, ct); }
            catch (SqlException ex) when (ex.Number == 1205 && intento < 3)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(200 * intento), ct);
            }
        }
    }

    private async Task<bool> BulkInsertFinalOnceAsync(Guid jobId, IReadOnlyList<RecoveryRow> rows, CancellationToken ct)
    {
        var nowMx = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Mexico);
        var sw = Stopwatch.StartNew();
        await using var c = connectionFactory.CreateForBulk();
        var paquete = c.PacketSize;
        await c.OpenAsync(ct);
        var conexionMs = sw.ElapsedMilliseconds;
        await using var tx = (SqlTransaction)await c.BeginTransactionAsync(ct);
        var inicioTxMs = sw.ElapsedMilliseconds;
        try
        {
            using var bulk = new SqlBulkCopy(c, SqlBulkCopyOptions.CheckConstraints | SqlBulkCopyOptions.TableLock, tx)
            {
                DestinationTableName = Final, BulkCopyTimeout = 0, BatchSize = rows.Count
            };
            foreach (var col in RecoveryRowDataReader.FinalColumns) bulk.ColumnMappings.Add(col, col);
            await using var reader = RecoveryRowDataReader.Final(jobId, rows, nowMx);
            var inicioCargaMs = sw.ElapsedMilliseconds;
            await bulk.WriteToServerAsync(reader, ct);
            var finCargaMs = sw.ElapsedMilliseconds;
            await tx.CommitAsync(ct);
            var finCommitMs = sw.ElapsedMilliseconds;

            logger.LogInformation(
                "[RECOVERY BULK] Paquete={Paquete} Filas={Filas} Conexion={Conexion}ms InicioTx={InicioTx}ms BulkCopy={BulkCopy}ms Commit={Commit}ms Total={Total}ms ({FilasPorSeg:N0} filas/s)",
                paquete, rows.Count, conexionMs, inicioTxMs - conexionMs, finCargaMs - inicioCargaMs, finCommitMs - finCargaMs, finCommitMs,
                rows.Count * 1000.0 / Math.Max(1, finCommitMs));
            return true;
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            logger.LogWarning("[RECOVERY BULK] Filas={Filas} CHOCÓ con llave repetida tras {Total}ms → camino seguro (carga + SP 20)",
                rows.Count, sw.ElapsedMilliseconds);
            await SafeRollbackAsync(tx);
            return false;
        }
        catch
        {
            await SafeRollbackAsync(tx);
            throw;
        }
    }

    private static async Task SafeRollbackAsync(SqlTransaction tx)
    {
        try { await tx.RollbackAsync(); } catch (InvalidOperationException) { } catch (SqlException) { }
    }

    private static TimeZoneInfo FindMexico()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Central Standard Time (Mexico)"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("America/Mexico_City"); }
    }

    internal const int Piezas = 4;
    private const int FilasPorEnvio = 5_000;

    private sealed record PiezaDestino(int Pieza, string Tabla, long PrimerId, long Tope);

    // Cada pieza es una tabla vacia con su rango de ID_LLAMADA: se llenan e indexan a la vez sin estorbarse,
    // y al final SQL las enchufa a la tabla de recuperadas sin copiar filas
    public async Task<int> InsertPiecesAsync(Guid jobId, IAsyncEnumerable<RecoveryRow> rows, Func<int, Task> onProgress, Func<Task> onIndices, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var antes = (await GetAsync(jobId, ct))?.Insertadas ?? 0;
        var enchufando = false;
        try
        {
            List<PiezaDestino> piezas;
            await using (var c = connectionFactory.Create())
                piezas = (await c.QueryAsync<PiezaDestino>(new CommandDefinition("dbo.USP_RECUPERACION_PIEZAS_PREPARAR_VOICES", new { JobId = jobId, Piezas },
                    commandType: CommandType.StoredProcedure, commandTimeout: 120, cancellationToken: ct))).ToList();

            var enviadas = await LlenarPiezasAsync(jobId, piezas, rows, onProgress, ct);
            var cargaMs = sw.ElapsedMilliseconds;

            await onIndices();
            await Task.WhenAll(piezas.Select(p => ExecAsync("dbo.USP_RECUPERACION_PIEZA_CERRAR_VOICES", new { p.Pieza, p.PrimerId, p.Tope }, 0, ct)));
            var indicesMs = sw.ElapsedMilliseconds;

            int n;
            enchufando = true;
            await using (var c = connectionFactory.Create())
                n = await c.ExecuteScalarAsync<int>(new CommandDefinition("dbo.USP_RECUPERACION_PIEZAS_ENCHUFAR_VOICES",
                    new { JobId = jobId, Piezas = piezas.Count, piezas[0].PrimerId, Tam = piezas[0].Tope - piezas[0].PrimerId, Antes = antes },
                    commandType: CommandType.StoredProcedure, commandTimeout: 0, cancellationToken: ct));
            logger.LogInformation("[RECOVERY PIEZAS] Filas={Filas} Insertadas={Insertadas} Carga={Carga}ms Indices={Indices}ms Enchufar={Enchufar}ms",
                enviadas, n, cargaMs, indicesMs - cargaMs, sw.ElapsedMilliseconds - indicesMs);
            return n;
        }
        catch
        {
            // Se borran las piezas y el avance vuelve a lo guardado. Si fallo al enchufar pudo haber entrado todo: se cuenta
            try
            {
                await ExecAsync("dbo.USP_RECUPERACION_PIEZAS_PREPARAR_VOICES", new { JobId = jobId, Piezas = 0 }, 120, CancellationToken.None);
                if (enchufando) await RecountInsertedAsync(jobId, CancellationToken.None);
                else if ((await GetAsync(jobId, CancellationToken.None))?.Insertadas is { } sumadas && sumadas != antes)
                    await AddInsertedAsync(jobId, antes - sumadas, CancellationToken.None);
            }
            catch (Exception ex) { logger.LogWarning("Recuperación {JobId}: no se pudieron limpiar las piezas: {Error}", jobId, ex.Message); }
            throw;
        }
    }

    private async Task<int> LlenarPiezasAsync(Guid jobId, List<PiezaDestino> piezas, IAsyncEnumerable<RecoveryRow> rows, Func<int, Task> onProgress, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var canales = piezas.Select(_ => Channel.CreateBounded<List<RecoveryRow>>(new BoundedChannelOptions(4) { SingleWriter = true, SingleReader = true })).ToArray();
        var ahora = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Mexico);
        ahora = ahora.AddTicks(-(ahora.Ticks % TimeSpan.TicksPerSecond));
        var enviadas = 0;

        async IAsyncEnumerable<RecoveryRow> Filas(int i, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
        {
            await foreach (var bloque in canales[i].Reader.ReadAllAsync(token))
                foreach (var fila in bloque) yield return fila;
        }

        async Task EnviarAsync(int i)
        {
            try
            {
                await using var c = connectionFactory.CreateForBulk();
                await c.OpenAsync(cts.Token);
                using var bulk = new SqlBulkCopy(c, SqlBulkCopyOptions.TableLock, null)
                {
                    DestinationTableName = piezas[i].Tabla, BulkCopyTimeout = 0, BatchSize = 0
                };
                // El ID_LLAMADA lo pone SQL: si lo manda la API, SQL ordena toda la pieza otra vez
                foreach (var col in RecoveryRowDataReader.FinalColumns) bulk.ColumnMappings.Add(col, col);
                await using var reader = RecoveryRowDataReader.Final(jobId, Filas(i, cts.Token), ahora, cts.Token);
                // En su propio hilo y sin async es lo mas rapido; al cancelar, el lector lanza y se corta
                await Task.Factory.StartNew(() => bulk.WriteToServer(reader), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            }
            catch { await cts.CancelAsync(); throw; }
        }

        async Task LeerAsync()
        {
            try
            {

                var bloques = piezas.Select(_ => new List<RecoveryRow>(FilasPorEnvio)).ToArray();
                await foreach (var r in rows.WithCancellation(cts.Token))
                {
                    // La misma llamada siempre cae en la misma pieza: ahi se quitan las repetidas
                    var i = PiezaDe(r.Identifier, piezas.Count);
                    bloques[i].Add(r);
                    if (++enviadas % 100_000 == 0) await onProgress(enviadas);
                    if (bloques[i].Count < FilasPorEnvio) continue;
                    await canales[i].Writer.WriteAsync(bloques[i], cts.Token);
                    bloques[i] = new List<RecoveryRow>(FilasPorEnvio);
                }
                for (var i = 0; i < bloques.Length; i++)
                    if (bloques[i].Count > 0) await canales[i].Writer.WriteAsync(bloques[i], cts.Token);
            }
            catch { await cts.CancelAsync(); throw; }
            finally { foreach (var canal in canales) canal.Writer.TryComplete(); }
        }

        await EsperarTodasAsync(Enumerable.Range(0, piezas.Count).Select(i => Task.Run(() => EnviarAsync(i), CancellationToken.None))
            .Prepend(Task.Run(LeerAsync, CancellationToken.None)).ToArray(), ct);
        return enviadas;
    }

    // Igual que SQL al comparar: sin importar mayusculas ni espacios al final
    internal static int PiezaDe(string identifier, int piezas) =>
        (int)((uint)StringComparer.OrdinalIgnoreCase.GetHashCode(identifier.TrimEnd()) % (uint)piezas);

    // Lanza el error que lo causo, no las cancelaciones que provoco
    private static async Task EsperarTodasAsync(Task[] tareas, CancellationToken ct)
    {
        try { await Task.WhenAll(tareas); }
        catch
        {
            var real = tareas.Where(t => t.IsFaulted).SelectMany(t => t.Exception!.InnerExceptions).FirstOrDefault(e => e is not OperationCanceledException);
            if (real is not null && !ct.IsCancellationRequested) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(real);
            throw;
        }
    }

    public Task AddInsertedAsync(Guid jobId, int count, CancellationToken ct) =>
        ExecAsync(Estado, new { JobId = jobId, SumarInsertadas = count }, 30, ct);

    public async Task InsertBatchAsync(Guid jobId, int lote, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        await ExecAsync("dbo.USP_RECUPERACION_INSERTAR_LOTE_VOICES", new { JobId = jobId, Lote = lote }, 0, ct);
        if (lote >= 0) logger.LogInformation("[RECOVERY SP20] Lote={Lote} {Ms}ms", lote, sw.ElapsedMilliseconds);
    }

    public Task CompareAsync(Guid jobId, CancellationToken ct) =>
        ExecAsync("dbo.USP_RECUPERACION_COMPARAR_VOICES", new { JobId = jobId }, 0, ct);

    public Task InsertMissingAsync(Guid jobId, CancellationToken ct) =>
        ExecAsync("dbo.USP_RECUPERACION_INSERTAR_VOICES", new { JobId = jobId, Cancelar = false }, 0, ct);

    public async Task CancelAsync(Guid jobId, CancellationToken ct)
    {
        await ExecAsync("dbo.USP_RECUPERACION_INSERTAR_VOICES", new { JobId = jobId, Cancelar = true }, 0, ct);
        await ExecAsync("dbo.USP_RECUPERACION_SMS_INSERTAR_VOICES", new { JobId = jobId, Cancelar = true }, 0, ct);
    }

    public Task SaveOmittedAsync(Guid jobId, int omitidas, DateTime corte, CancellationToken ct) =>
        ExecAsync(Estado, new { JobId = jobId, Omitidas = omitidas, Corte = corte }, 30, ct);

    public Task RecountInsertedAsync(Guid jobId, CancellationToken ct) =>
        ExecAsync(Estado, new { JobId = jobId, RecontarInsertadas = true }, 0, ct);

    public bool IsTransient(Exception ex) => SqlErroresPasajeros.Es(ex);

    private async Task ExecAsync(string sp, object args, int timeoutSeconds, CancellationToken ct)
    {
        await using var c = connectionFactory.Create();
        await c.ExecuteAsync(new CommandDefinition(sp, args, commandType: CommandType.StoredProcedure,
            commandTimeout: timeoutSeconds, cancellationToken: ct));
    }

    private static string? Cut(string? v, int max) => v is null || v.Length <= max ? v : v[..max];
}
