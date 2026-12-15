namespace VoicesIntegration.Application.Abstractions.Resumen;

// Un renglón de dbo.ResumenDiarioVoices (Tipo = "Llamadas" o "SMS")
public sealed record ResumenDia(DateOnly Fecha, string Tipo, int EnVoices, int Guardados, int Faltantes, bool FaltantesEsEstimado,
    DateTime FechaCalculo, string CalculadoPor);

// Lo que se guarda (la fecha del cálculo la pone la base en hora de México)
public sealed record ResumenNuevo(DateOnly Fecha, string Tipo, int EnVoices, int Guardados, int Faltantes, bool FaltantesEsEstimado);

public interface IResumenDiarioRepository
{
    Task GuardarAsync(ResumenNuevo resumen, string calculadoPor, CancellationToken ct);

    // tipo null = los dos
    Task<IReadOnlyList<ResumenDia>> ConsultarAsync(DateOnly desde, DateOnly hasta, string? tipo, CancellationToken ct);
}

// Horario de operación (sección "Alertas" del appsettings): los cortes fuera de él no cuentan
public sealed class HorarioOperacionOptions
{
    public string HorarioInicio { get; set; } = "07:00";
    public string HorarioFin { get; set; } = "22:00";
}
