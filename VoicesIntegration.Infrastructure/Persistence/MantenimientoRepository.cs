using System.Data;
using Dapper;
using VoicesIntegration.Application.Abstractions.Configuracion;

namespace VoicesIntegration.Infrastructure.Persistence;

// SP 48: lee o prende/apaga el mantenimiento
internal sealed class MantenimientoRepository(ISqlConnectionFactory connectionFactory) : IMantenimientoRepository
{
    public Task<EstadoMantenimiento> LeerAsync(CancellationToken ct) => Ejecutar(null, null, null, ct);

    public Task<EstadoMantenimiento> CambiarAsync(bool activo, string? mensaje, string? por, CancellationToken ct) =>
        Ejecutar(activo, mensaje, por, ct);

    private async Task<EstadoMantenimiento> Ejecutar(bool? activo, string? mensaje, string? por, CancellationToken ct)
    {
        var p = new DynamicParameters();
        p.Add("@Activo", activo, DbType.Boolean);
        p.Add("@Mensaje", mensaje, DbType.String, size: 500);
        p.Add("@Por", por, DbType.String, size: 50);
        await using var c = connectionFactory.Create();
        return await c.QuerySingleAsync<EstadoMantenimiento>(new CommandDefinition("dbo.USP_MANTENIMIENTO_VOICES", p,
            commandType: CommandType.StoredProcedure, commandTimeout: 15, cancellationToken: ct));
    }
}
