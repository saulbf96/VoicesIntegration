using System.Data;
using Dapper;
using VoicesIntegration.Application.Abstractions.Resumen;

namespace VoicesIntegration.Infrastructure.Persistence;

// dbo.ResumenDiarioVoices (database/001_ResumenDiarioVoices.sql). Todo por SP y con parámetros.
internal sealed class ResumenDiarioRepository(ISqlConnectionFactory connectionFactory) : IResumenDiarioRepository
{
    public async Task GuardarAsync(ResumenNuevo r, string calculadoPor, CancellationToken ct)
    {
        var p = new DynamicParameters();
        p.Add("@Fecha", r.Fecha.ToDateTime(TimeOnly.MinValue), DbType.Date);
        p.Add("@Tipo", r.Tipo, DbType.AnsiString, size: 10);
        p.Add("@EnVoices", r.EnVoices, DbType.Int32);
        p.Add("@Guardados", r.Guardados, DbType.Int32);
        p.Add("@Faltantes", r.Faltantes, DbType.Int32);
        p.Add("@FaltantesEsEstimado", r.FaltantesEsEstimado, DbType.Boolean);
        p.Add("@CalculadoPor", calculadoPor.Length <= 50 ? calculadoPor : calculadoPor[..50], DbType.String, size: 50);

        await using var c = connectionFactory.Create();
        await c.ExecuteAsync(new CommandDefinition("dbo.USP_RESUMEN_DIARIO_GUARDAR_VOICES", p,
            commandType: CommandType.StoredProcedure, commandTimeout: 30, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<ResumenDia>> ConsultarAsync(DateOnly desde, DateOnly hasta, string? tipo, CancellationToken ct)
    {
        var p = new DynamicParameters();
        p.Add("@Desde", desde.ToDateTime(TimeOnly.MinValue), DbType.Date);
        p.Add("@Hasta", hasta.ToDateTime(TimeOnly.MinValue), DbType.Date);
        p.Add("@Tipo", tipo, DbType.AnsiString, size: 10);

        await using var c = connectionFactory.Create();
        var filas = await c.QueryAsync<Fila>(new CommandDefinition("dbo.USP_RESUMEN_DIARIO_CONSULTAR_VOICES", p,
            commandType: CommandType.StoredProcedure, commandTimeout: 30, cancellationToken: ct));
        return filas.Select(f => new ResumenDia(DateOnly.FromDateTime(f.Fecha), f.Tipo, f.EnVoices, f.Guardados, f.Faltantes,
            f.FaltantesEsEstimado, f.FechaCalculo, f.CalculadoPor)).ToList();
    }

    private sealed class Fila
    {
        public DateTime Fecha { get; init; }
        public string Tipo { get; init; } = string.Empty;
        public int EnVoices { get; init; }
        public int Guardados { get; init; }
        public int Faltantes { get; init; }
        public bool FaltantesEsEstimado { get; init; }
        public DateTime FechaCalculo { get; init; }
        public string CalculadoPor { get; init; } = string.Empty;
    }
}
