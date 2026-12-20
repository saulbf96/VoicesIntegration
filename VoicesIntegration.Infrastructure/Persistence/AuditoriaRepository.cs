using System.Collections.Concurrent;
using System.Data;
using System.Net;
using Dapper;
using Microsoft.Extensions.Logging;
using VoicesIntegration.Application.Abstractions.Auditoria;

namespace VoicesIntegration.Infrastructure.Persistence;

// TBL_AUDITORIA_VOICES (SP 45 y 46). Si la base no responde, el evento queda en el log y la accion NO se detiene.
internal sealed class AuditoriaRepository(ISqlConnectionFactory connectionFactory, ILogger<AuditoriaRepository> logger) : IAuditoria
{
    public async Task RegistrarAsync(EventoAuditoria e, CancellationToken ct = default)
    {
        var equipo = await EquipoAsync(e.Actor.Ip);
        logger.LogInformation("Auditoria {Accion} {Resultado} usuario={Usuario} objetivo={Objetivo} ip={Ip} equipo={Equipo} {Detalle}",
            e.Accion, e.Resultado, e.Actor.Usuario, e.Objetivo, e.Actor.Ip, equipo, e.Detalle);
        try
        {
            var p = new DynamicParameters();
            p.Add("@Usuario", Corta(e.Actor.Usuario, 50), DbType.String, size: 50);
            p.Add("@Accion", Corta(e.Accion, 40), DbType.AnsiString, size: 40);
            p.Add("@Resultado", Corta(e.Resultado, 10), DbType.AnsiString, size: 10);
            p.Add("@Objetivo", Corta(e.Objetivo, 100), DbType.String, size: 100);
            p.Add("@Detalle", Corta(e.Detalle, 1000), DbType.String, size: 1000);
            p.Add("@Ip", Corta(e.Actor.Ip, 45), DbType.AnsiString, size: 45);
            p.Add("@Equipo", Corta(equipo, 255), DbType.String, size: 255);
            p.Add("@Navegador", Corta(e.Actor.Navegador, 300), DbType.String, size: 300);

            await using var c = connectionFactory.Create();
            // Sin el token de la peticion: aunque el usuario cierre la pagina, el registro se guarda
            await c.ExecuteAsync(new CommandDefinition("dbo.USP_AUDITORIA_REGISTRAR_VOICES", p,
                commandType: CommandType.StoredProcedure, commandTimeout: 15, cancellationToken: CancellationToken.None));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "No se pudo guardar la auditoria {Accion} de {Usuario}", e.Accion, e.Actor.Usuario);
        }
    }

    public async Task<PaginaAuditoria> ConsultarAsync(FiltroAuditoria f, CancellationToken ct)
    {
        var p = new DynamicParameters();
        p.Add("@Desde", f.Desde?.ToDateTime(TimeOnly.MinValue), DbType.Date);
        p.Add("@Hasta", f.Hasta?.ToDateTime(TimeOnly.MinValue), DbType.Date);
        p.Add("@Usuario", Corta(f.Usuario, 50), DbType.String, size: 50);
        p.Add("@Accion", Corta(f.Accion, 40), DbType.AnsiString, size: 40);
        p.Add("@Resultado", Corta(f.Resultado, 10), DbType.AnsiString, size: 10);
        p.Add("@Q", Corta(f.Q, 100), DbType.String, size: 100);
        p.Add("@Page", f.Page, DbType.Int32);
        p.Add("@Size", f.Size, DbType.Int32);

        await using var c = connectionFactory.Create();
        await using var r = await c.QueryMultipleAsync(new CommandDefinition("dbo.USP_AUDITORIA_CONSULTAR_VOICES", p,
            commandType: CommandType.StoredProcedure, commandTimeout: 30, cancellationToken: ct));
        var total = await r.ReadSingleAsync<long>();
        var items = (await r.ReadAsync<RegistroAuditoria>()).ToList();
        return new PaginaAuditoria(total, items);
    }

    // Nombre del equipo por DNS inverso de la IP (red interna / VPN). Maximo 1.5 s y se recuerda 30 min por IP.
    private static readonly ConcurrentDictionary<string, (string? Nombre, DateTime Vence)> Equipos = new();

    private async Task<string?> EquipoAsync(string? ip)
    {
        if (string.IsNullOrEmpty(ip) || !IPAddress.TryParse(ip, out var dir)) return null;
        if (IPAddress.IsLoopback(dir)) return Environment.MachineName + " (servidor)";
        if (Equipos.TryGetValue(ip, out var c) && c.Vence > DateTime.UtcNow) return c.Nombre;

        string? nombre = null;
        try
        {
            var buscar = Dns.GetHostEntryAsync(dir);
            if (await Task.WhenAny(buscar, Task.Delay(1500)) == buscar && buscar.IsCompletedSuccessfully
                && !string.Equals(buscar.Result.HostName, ip, StringComparison.Ordinal))
                nombre = buscar.Result.HostName;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Sin nombre de equipo para {Ip}", ip);
        }

        if (Equipos.Count > 5000) Equipos.Clear();
        Equipos[ip] = (nombre, DateTime.UtcNow.AddMinutes(30));
        return nombre;
    }

    private static string? Corta(string? s, int max) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Length <= max ? s : s[..max];
}
