using System.Text.Json;
using VoicesIntegration.Application.Abstractions.Persistence;
using VoicesIntegration.Application.Abstractions.Sms;
using VoicesIntegration.Infrastructure.Persistence;

namespace VoicesIntegration.Tests.Infrastructure;

public class SmsAvisoCamposTests
{
    private static readonly DateTime Fecha = new(2026, 12, 28, 17, 12, 3);

    private static System.Data.DataRow Fila(string json, SmsMessageDetail? det = null) =>
        SmsRepository.BuildBatchTable([new SmsToSave(json, new byte[32], DateTimeOffset.UtcNow, det)]).Rows[0];

    [Fact]
    public void Enviado_GuardaNumeroYFechaDelAviso_SinMarcarDetalle()
    {
        var f = Fila("""{"message_id":"A","status":"SENT","datetime":"2026-12-28T17:12:03.000Z","number":"5555555555","operator":"TELCEL"}""");

        Assert.Equal("5555555555", f["D_TO"]);
        Assert.Equal(Fecha, f["D_SENT_AT_UTC"]);
        Assert.Equal(DBNull.Value, f["D_FAILED_AT_UTC"]);
        Assert.Equal(DBNull.Value, f["D_MESSAGE"]);
        Assert.False((bool)f["D_OBTENIDO"]);
    }

    [Theory]
    [InlineData("FAILED")]
    [InlineData("EXPIRED")]
    [InlineData("IN_BLACKLIST")]
    public void Fallo_GuardaLaFechaEnFailedAt(string estado)
    {
        var f = Fila($$"""{"message_id":"A","status":"{{estado}}","datetime":"2026-12-28T17:12:03.000Z","number":"5555555555"}""");

        Assert.Equal(Fecha, f["D_FAILED_AT_UTC"]);
        Assert.Equal(DBNull.Value, f["D_SENT_AT_UTC"]);
    }

    [Theory]
    [InlineData("""{"message_id":"A","status":"SENT"}""")]
    [InlineData("""{"message_id":"A","status":"SENT","datetime":"ayer","number":null}""")]
    [InlineData("""{"message_id":"A","status":"QUEUED_PROVIDER","datetime":"2026-12-28T17:12:03.000Z","number":"  "}""")]
    public void SinDatosUtiles_QuedaVacio(string json)
    {
        var f = Fila(json);

        Assert.Equal(DBNull.Value, f["D_TO"]);
        Assert.Equal(DBNull.Value, f["D_SENT_AT_UTC"]);
        Assert.Equal(DBNull.Value, f["D_FAILED_AT_UTC"]);
    }

    [Fact]
    public void SiHayDetalleDeVoices_ElDetalleManda()
    {
        var envio = new DateTimeOffset(2026, 12, 28, 17, 0, 0, TimeSpan.Zero);
        var f = Fila("""{"message_id":"A","status":"SENT","datetime":"2026-12-28T17:12:03.000Z","number":"5555555555"}""",
            new SmsMessageDetail("5511111111", "Hola", "telcel", null, envio, null));

        Assert.Equal("5511111111", f["D_TO"]);
        Assert.Equal(envio.UtcDateTime, f["D_SENT_AT_UTC"]);
        Assert.True((bool)f["D_OBTENIDO"]);
    }

    [Fact]
    public void ResumenDeLote_NoSeLeeComoMensaje()
    {
        using var doc = JsonDocument.Parse("""{"type":"BATCH","batch_id":"B","status":"FAILED","datetime":"2026-12-28T17:12:03.000Z"}""");
        Assert.Equal(default, SmsRepository.LeerAviso(doc.RootElement));
    }
}
