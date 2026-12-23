using System.Collections;
using System.Data.Common;
using VoicesIntegration.Application.Abstractions.Recovery;

namespace VoicesIntegration.Infrastructure.Persistence;

// Filas al vuelo para SqlBulkCopy sin cargar todo en memoria
internal sealed class RecoveryRowDataReader : DbDataReader
{
    internal static readonly string[] LightColumns = ["JOB_ID", "LOTE", "identifier", "sip_code", "dialed_at", "failed_at"];
    internal static readonly string[] FullColumns =
    [
        "JOB_ID", "LOTE", "identifier", "campaign_name", "phone_number", "type", "data", "message",
        "call_attempts", "duration_minutes", "duration_seconds", "credits", "dialed_at", "failed_at",
        "transfer", "sip_description_transfer", "sip_code"
    ];
    // sip_code va al final de FullColumns: la tabla final no lo guarda, solo el status que sale de el
    internal static readonly string[] FinalColumns =
        [.. FullColumns.Skip(2).SkipLast(1), "status", "ORIGEN", "FECHA_REGISTRO", "FECHA_ULTIMO_EVENTO", "FECHA_ACTUALIZACION", "JOB_ID"];
    internal const int TamanoLigero = 50_000;

    private enum Mode { Light, Full, Final }

    private readonly Guid _jobId;
    private readonly Mode _mode;
    private readonly int _fixedLote;
    private readonly DateTime _nowMx;
    private readonly string[] _columns;
    private readonly IAsyncEnumerator<RecoveryRow> _e;
    private RecoveryRow? _row;

    public int Count { get; private set; }

    public static RecoveryRowDataReader LightBlock(Guid jobId, int lote, IReadOnlyList<RecoveryRow> rows) =>
        new(jobId, Mode.Light, lote, new ListEnumerator(rows));

    public static RecoveryRowDataReader Full(Guid jobId, int lote, IReadOnlyList<RecoveryRow> rows) =>
        new(jobId, Mode.Full, lote, new ListEnumerator(rows));

    public static RecoveryRowDataReader Final(Guid jobId, IReadOnlyList<RecoveryRow> rows, DateTime nowMx) =>
        new(jobId, Mode.Final, -1, new ListEnumerator(rows), nowMx);

    public static RecoveryRowDataReader Final(Guid jobId, IAsyncEnumerable<RecoveryRow> rows, DateTime nowMx, CancellationToken ct) =>
        new(jobId, Mode.Final, -1, rows.GetAsyncEnumerator(ct), nowMx);

    private RecoveryRowDataReader(Guid jobId, Mode mode, int lote, IAsyncEnumerator<RecoveryRow> e, DateTime nowMx = default)
    {
        _jobId = jobId; _mode = mode; _fixedLote = lote; _e = e; _nowMx = nowMx;
        _columns = mode switch { Mode.Light => LightColumns, Mode.Full => FullColumns, _ => FinalColumns };
    }

    public override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        if (!await _e.MoveNextAsync()) { _row = null; return false; }
        _row = _e.Current;
        Count++;
        return true;
    }

    public override bool Read() => ReadAsync(CancellationToken.None).GetAwaiter().GetResult();

    public override object GetValue(int ordinal)
    {
        var r = _row!;
        if (_mode == Mode.Final)
        {
            object? f = ordinal switch
            {
                14 => r.SipCode == 200 ? "SENT" : "FAILED",
                15 => "RECUPERACION",
                16 or 18 => _nowMx,
                17 => r.FailedAt ?? r.DialedAt,
                19 => _jobId,
                12 => r.Transfer ?? false,
                _ => FullValue(r, ordinal + 2)
            };
            return f ?? DBNull.Value;
        }
        if (ordinal == 0) return _jobId;
        if (ordinal == 1) return _fixedLote;
        object? v = _mode == Mode.Full
            ? FullValue(r, ordinal)
            : ordinal switch
            {
                2 => r.Identifier, 3 => r.SipCode, 4 => r.DialedAt, 5 => r.FailedAt,
                _ => throw new IndexOutOfRangeException()
            };
        return v ?? DBNull.Value;
    }

    private static object? FullValue(RecoveryRow r, int ordinal) => ordinal switch
    {
        2 => r.Identifier, 3 => r.CampaignName, 4 => r.PhoneNumber, 5 => r.Type, 6 => r.Data, 7 => r.Message,
        8 => r.CallAttempts, 9 => r.DurationMinutes, 10 => r.DurationSeconds, 11 => r.Credits, 12 => r.DialedAt, 13 => r.FailedAt,
        14 => r.Transfer, 15 => r.SipDescriptionTransfer, 16 => r.SipCode,
        _ => throw new IndexOutOfRangeException()
    };

    public override Type GetFieldType(int ordinal)
    {
        if (_mode == Mode.Final)
            return ordinal switch { 14 or 15 => typeof(string), 16 or 17 or 18 => typeof(DateTime), 19 => typeof(Guid), _ => FullType(ordinal + 2) };
        if (ordinal == 0) return typeof(Guid);
        if (ordinal == 1) return typeof(int);
        if (_mode == Mode.Light) return ordinal switch { 3 => typeof(int), 4 or 5 => typeof(DateTime), _ => typeof(string) };
        return FullType(ordinal);
    }

    private static Type FullType(int ordinal) => ordinal switch
    {
        8 or 9 or 10 or 16 => typeof(int), 11 => typeof(decimal),
        12 or 13 => typeof(DateTime), 14 => typeof(bool), _ => typeof(string)
    };

    public override int FieldCount => _columns.Length;
    public override string GetName(int ordinal) => _columns[ordinal];
    public override int GetOrdinal(string name) => Array.IndexOf(_columns, name);
    public override bool IsDBNull(int ordinal) => GetValue(ordinal) is DBNull;
    public override object this[int ordinal] => GetValue(ordinal);
    public override object this[string name] => GetValue(GetOrdinal(name));
    public override int GetValues(object[] values) { for (var i = 0; i < FieldCount; i++) values[i] = GetValue(i); return FieldCount; }
    public override bool HasRows => true;
    public override bool IsClosed => false;
    public override int RecordsAffected => -1;
    public override int Depth => 0;
    public override bool NextResult() => false;
    public override IEnumerator GetEnumerator() => throw new NotSupportedException();
    public override string GetDataTypeName(int ordinal) => GetFieldType(ordinal).Name;
    public override bool GetBoolean(int ordinal) => (bool)GetValue(ordinal);
    public override byte GetByte(int ordinal) => (byte)GetValue(ordinal);
    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();
    public override char GetChar(int ordinal) => (char)GetValue(ordinal);
    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();
    public override DateTime GetDateTime(int ordinal) => (DateTime)GetValue(ordinal);
    public override decimal GetDecimal(int ordinal) => (decimal)GetValue(ordinal);
    public override double GetDouble(int ordinal) => Convert.ToDouble(GetValue(ordinal));
    public override float GetFloat(int ordinal) => Convert.ToSingle(GetValue(ordinal));
    public override Guid GetGuid(int ordinal) => (Guid)GetValue(ordinal);
    public override short GetInt16(int ordinal) => Convert.ToInt16(GetValue(ordinal));
    public override int GetInt32(int ordinal) => (int)GetValue(ordinal);
    public override long GetInt64(int ordinal) => Convert.ToInt64(GetValue(ordinal));
    public override string GetString(int ordinal) => (string)GetValue(ordinal);

    public override async ValueTask DisposeAsync() { await _e.DisposeAsync(); await base.DisposeAsync(); }

    private sealed class ListEnumerator(IReadOnlyList<RecoveryRow> rows) : IAsyncEnumerator<RecoveryRow>
    {
        private int _i = -1;
        public RecoveryRow Current => rows[_i];
        public ValueTask<bool> MoveNextAsync() => ValueTask.FromResult(++_i < rows.Count);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
