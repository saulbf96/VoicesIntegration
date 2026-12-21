using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using CsvHelper;
using CsvHelper.Configuration;
using VoicesIntegration.Application.Abstractions.Recovery;
using VoicesIntegration.Domain.Common;

namespace VoicesIntegration.Infrastructure.Recovery;

// Lee el reporte de Voices (.csv o .zip) por streaming
internal sealed class CsvRecoveryFileReader : IRecoveryFileReader
{
    // Tamano de cada pedazo del archivo y cuantos se interpretan a la vez (quedan nucleos para el webhook)
    internal int CaracteresPorPedazo { get; init; } = 1 << 20;
    internal const int PedazosALaVez = 4;

    public static readonly string[] Required =
        ["identifier", "campaign_id", "campaign_name", "phone_number", "dialed_at", "failed_at", "sip_code", "sip_description"];

    private static readonly string[] DateFormats = ["yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss.fff", "yyyy-MM-ddTHH:mm:ss", "dd/MM/yyyy HH:mm:ss"];

    // Nombres posibles de cada columna del reporte de SMS
    private static readonly Dictionary<string, string[]> SmsAliases = new()
    {
        ["message_id"] = ["message_id", "identifier", "id_mensaje", "sms_id", "id"],
        ["to"] = ["to", "phone_number", "phone", "telefono", "teléfono", "numero", "número", "destinatario"],
        ["message"] = ["message", "mensaje", "text", "texto", "body", "content"],
        ["status"] = ["status", "estado", "estatus"],
        ["operator"] = ["operator", "operador", "carrier"],
        ["batch_id"] = ["batch_id", "batch", "lote", "campaign_id"],
        ["origin_identifier"] = ["origin_identifier"],
        ["created_at"] = ["created_at", "fecha_creacion", "fecha_creación", "created"],
        ["sent_at"] = ["sent_at", "fecha_envio", "fecha_envío", "sent", "dialed_at"],
        ["failed_at"] = ["failed_at", "fecha_fallo", "failed"],
        ["status_at"] = ["status_at", "datetime", "updated_at", "fecha_estado", "delivered_at"],
    };

    public IAsyncEnumerable<SmsRecoveryRow> ReadSmsAsync(string path, CancellationToken ct) =>
        LeerAsync(path, h => new ColumnasSms(h), InterpretarSms, ct);

    private sealed class ColumnasSms
    {
        public readonly int Id, To, Msg, Status, Op, Batch, Origin, Created, Sent, Failed, StatusAt;

        public ColumnasSms(string[] encabezado)
        {
            var header = encabezado.Select(h => h.Trim().ToLowerInvariant().Replace(' ', '_')).ToList();
            int Col(string name) => SmsAliases[name].Select(a => header.IndexOf(a)).FirstOrDefault(i => i >= 0, -1);

            Id = Col("message_id"); To = Col("to"); Msg = Col("message"); Status = Col("status"); Op = Col("operator");
            Batch = Col("batch_id"); Origin = Col("origin_identifier"); Created = Col("created_at"); Sent = Col("sent_at");
            Failed = Col("failed_at"); StatusAt = Col("status_at");

            var faltan = new List<string>();
            if (Id < 0) faltan.Add("message_id");
            if (Status < 0) faltan.Add("status");
            if (header.Contains("sip_code") || faltan.Count > 0)
                throw new DomainException(header.Contains("sip_code")
                    ? "Este archivo es un reporte de LLAMADAS (Blaster), no de mensajes. Cambia el tipo a \"Llamadas\"."
                    : "El archivo no parece el reporte de MENSAJES (SMS) de Voices. ¿Elegiste el tipo correcto? Faltan columnas: " +
                      string.Join(", ", faltan) + ". Columnas del archivo: " + string.Join(", ", header));
        }
    }

    private static List<SmsRecoveryRow> InterpretarSms(string texto, ColumnasSms k)
    {
        var filas = new List<SmsRecoveryRow>();
        using var p = new CsvParser(new StringReader(texto), Config());
        string? F(int i) => i < 0 || i >= p.Count ? null : p[i];

        while (p.Read())
        {
            var id = Empty(F(k.Id));
            if (id is null) continue;
            filas.Add(new SmsRecoveryRow(
                MessageId: Cut(id, 100)!,
                To: Cut(F(k.To), 20),
                Message: Empty(F(k.Msg)),
                Status: Cut(F(k.Status), 30)?.ToUpperInvariant(),
                Operator: Cut(F(k.Op), 20),
                BatchId: Cut(F(k.Batch), 100),
                OriginIdentifier: Cut(F(k.Origin), 100),
                CreatedAt: AnyDate(F(k.Created)),
                SentAt: AnyDate(F(k.Sent)),
                FailedAt: AnyDate(F(k.Failed)),
                StatusAt: AnyDate(F(k.StatusAt))));
        }
        return filas;
    }

    private static readonly TimeZoneInfo Mexico = FindMexico();

    // Si trae zona horaria se pasa a hora de Mexico
    private static DateTime? AnyDate(string? v)
    {
        if (Date(v) is { } d) return d;
        return DateTimeOffset.TryParse(Empty(v), CultureInfo.InvariantCulture, DateTimeStyles.None, out var o)
            ? TimeZoneInfo.ConvertTime(o, Mexico).DateTime : null;
    }

    private static TimeZoneInfo FindMexico()
    {
        foreach (var id in new[] { "Central Standard Time (Mexico)", "America/Mexico_City" })
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var tz)) return tz;
        return TimeZoneInfo.Utc;
    }

    public async IAsyncEnumerable<RecoveryRow> ReadAsync(string path, bool light, Func<string, bool>? include, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var fila in LeerAsync(path, h => new Columnas(h.Select(c => c.Trim().ToLowerInvariant()).ToList()), (t, k) => Interpretar(t, k, light), ct))
        {
            if (include is not null && !include(fila.Identifier)) continue;
            yield return fila;
        }
    }

    // Comun a llamadas y mensajes: un hilo descomprime y parte el archivo, varios interpretan y las filas salen en orden
    private async IAsyncEnumerable<TFila> LeerAsync<TColumnas, TFila>(string path, Func<string[], TColumnas> leerEncabezado,
        Func<string, TColumnas, List<TFila>> interpretar, [EnumeratorCancellation] CancellationToken ct)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan | FileOptions.Asynchronous);
        ZipArchive? zip = null;
        Stream input = file;
        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            zip = new ZipArchive(file, ZipArchiveMode.Read);
            var entry = zip.Entries.FirstOrDefault(e => e.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                ?? throw new DomainException("El .zip no contiene ningún archivo .csv.");
            input = entry.Open();
        }

        try
        {
            using var sr = new StreamReader(input, detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 16);
            var partes = new CsvPartidor(sr, CaracteresPorPedazo);

            string[]? encabezado = null;
            while (encabezado is null && await partes.SiguienteAsync(soloUno: true, ct) is { } primero)
                encabezado = Registros(primero).FirstOrDefault();
            if (encabezado is null) yield break;

            var columnas = leerEncabezado(encabezado);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var enCurso = Channel.CreateBounded<Task<List<TFila>>>(new BoundedChannelOptions(PedazosALaVez) { SingleReader = true, SingleWriter = true });
            var productor = Task.Run(async () =>
            {
                try
                {
                    while (await partes.SiguienteAsync(soloUno: false, cts.Token) is { } texto)
                        await enCurso.Writer.WriteAsync(Task.Run(() => interpretar(texto, columnas), cts.Token), cts.Token);
                    enCurso.Writer.TryComplete();
                }
                catch (Exception ex) { enCurso.Writer.TryComplete(ex); }
            }, CancellationToken.None);

            try
            {
                await foreach (var tarea in enCurso.Reader.ReadAllAsync(ct))
                    foreach (var fila in await tarea)
                    {
                        ct.ThrowIfCancellationRequested();
                        yield return fila;
                    }
            }
            finally
            {
                await cts.CancelAsync();
                await productor;
            }
        }
        finally
        {
            if (!ReferenceEquals(input, file)) await input.DisposeAsync();
            zip?.Dispose();
        }
    }

    private static IEnumerable<string[]> Registros(string texto)
    {
        using var p = new CsvParser(new StringReader(texto), Config());
        while (p.Read()) yield return p.Record ?? [];
    }

    private static CsvConfiguration Config() => new(CultureInfo.InvariantCulture)
    {
        HasHeaderRecord = false, BadDataFound = null, MissingFieldFound = null
    };

    private sealed class Columnas
    {
        public readonly int Id, CampId, CampName, Channel, Phone, Type, Data, Msg, Attempts, DurMin, DurSec, TrMin, TrSec, Credits,
            Dialed, Failed, Sip, SipDesc, Transfer, SipTr, SipTrDesc, ANum;

        public Columnas(List<string> header)
        {
            var missing = Required.Where(r => !header.Contains(r)).ToList();
            if (missing.Count > 0)
                throw new DomainException("El archivo no parece el reporte de LLAMADAS (Blaster) de Voices. ¿Elegiste el tipo correcto? Faltan columnas: " + string.Join(", ", missing));

            int I(string name) => header.IndexOf(name);
            Id = I("identifier"); CampId = I("campaign_id"); CampName = I("campaign_name"); Channel = I("channel");
            Phone = I("phone_number"); Type = I("type"); Data = I("data"); Msg = I("message"); Attempts = I("call_attempts");
            DurMin = I("duration_minutes"); DurSec = I("duration_seconds"); TrMin = I("duration_transfer_minutes");
            TrSec = I("duration_transfer_seconds"); Credits = I("credits"); Dialed = I("dialed_at"); Failed = I("failed_at");
            Sip = I("sip_code"); SipDesc = I("sip_description"); Transfer = I("transfer"); SipTr = I("sip_code_transfer");
            SipTrDesc = I("sip_description_transfer"); ANum = I("a_num");
        }
    }

    private static List<RecoveryRow> Interpretar(string texto, Columnas k, bool light)
    {
        var filas = new List<RecoveryRow>();
        using var p = new CsvParser(new StringReader(texto), Config());
        string? F(int i) => i < 0 || i >= p.Count ? null : p[i];

        while (p.Read())
        {
            var id = F(k.Id);
            if (string.IsNullOrWhiteSpace(id)) continue;
            id = id.Trim();

            if (light)
            {
                filas.Add(new RecoveryRow(Cut(id, 100)!, null, null, null, null, null, null, null, null, null, null, null, null, null,
                    DialedAt: Date(F(k.Dialed)), FailedAt: Date(F(k.Failed)), SipCode: Int(F(k.Sip)), null, null, null, null,
                    ANum: Cut(F(k.ANum), 20)));
                continue;
            }

            filas.Add(new RecoveryRow(
                Identifier: Cut(id, 100)!,
                CampaignId: Cut(F(k.CampId), 50),
                CampaignName: Cut(F(k.CampName), 300),
                Channel: Cut(F(k.Channel), 20),
                PhoneNumber: Cut(F(k.Phone), 20),
                Type: Cut(F(k.Type), 20),
                Data: Persistence.DatoCliente.Reducir(Empty(F(k.Data))),
                Message: Empty(F(k.Msg)),
                CallAttempts: Int(F(k.Attempts)),
                DurationMinutes: Int(F(k.DurMin)),
                DurationSeconds: Int(F(k.DurSec)),
                DurationTransferMinutes: Int(F(k.TrMin)),
                DurationTransferSeconds: Int(F(k.TrSec)),
                Credits: Dec(F(k.Credits)),
                DialedAt: Date(F(k.Dialed)),
                FailedAt: Date(F(k.Failed)),
                SipCode: Int(F(k.Sip)),
                SipDescription: Cut(F(k.SipDesc), 200),
                Transfer: Bool(F(k.Transfer)),
                SipCodeTransfer: Int(F(k.SipTr)),
                SipDescriptionTransfer: Cut(F(k.SipTrDesc), 200),
                ANum: Cut(F(k.ANum), 20)));
        }
        return filas;
    }

    private static string? Empty(string? v) => string.IsNullOrWhiteSpace(v) || v == "-" ? null : v.Trim();
    private static string? Cut(string? v, int max) { v = Empty(v); return v is null || v.Length <= max ? v : v[..max]; }
    private static int? Int(string? v) => int.TryParse(Empty(v), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : null;
    private static decimal? Dec(string? v) => decimal.TryParse(Empty(v), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;
    private static DateTime? Date(string? v) =>
        DateTime.TryParseExact(Empty(v), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    private static bool? Bool(string? v) => Empty(v) is not { } s ? null
        : s.StartsWith('S') || s.StartsWith('s') || s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase);
}
