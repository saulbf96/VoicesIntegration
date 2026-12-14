namespace VoicesIntegration.Application.Abstractions.Configuracion;

// Mantenimiento de la pantalla (TBL_CONFIGURACION_VOICES por USP_MANTENIMIENTO_VOICES).
// Activo = solo root puede usar la pantalla; los demas ven el mensaje. El webhook sigue igual.
public sealed record EstadoMantenimiento(bool Activo, string? Mensaje, DateTime? Fecha, string? Por)
{
    public static readonly EstadoMantenimiento Apagado = new(false, null, null, null);
}

public interface IMantenimientoRepository
{
    Task<EstadoMantenimiento> LeerAsync(CancellationToken ct);

    Task<EstadoMantenimiento> CambiarAsync(bool activo, string? mensaje, string? por, CancellationToken ct);
}
