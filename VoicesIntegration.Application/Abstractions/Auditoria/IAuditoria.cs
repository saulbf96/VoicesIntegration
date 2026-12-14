namespace VoicesIntegration.Application.Abstractions.Auditoria;

// Quien esta haciendo la accion (lo llena la API con la sesion, la IP y el navegador)
public sealed record Actor(string? Usuario, int? IdUsuario, string? Ip, string? Navegador)
{
    public static readonly Actor Sistema = new("SISTEMA", null, null, null);
}

public sealed record EventoAuditoria(Actor Actor, string Accion, string Resultado, string? Objetivo = null, string? Detalle = null);

public sealed class RegistroAuditoria
{
    public long IdAuditoria { get; init; }
    public DateTime Fecha { get; init; }
    public string? Usuario { get; init; }
    public string Accion { get; init; } = string.Empty;
    public string Resultado { get; init; } = string.Empty;
    public string? Objetivo { get; init; }
    public string? Detalle { get; init; }
    public string? Ip { get; init; }
    public string? Equipo { get; init; }
    public string? Navegador { get; init; }
}

public sealed record FiltroAuditoria(DateOnly? Desde, DateOnly? Hasta, string? Usuario, string? Accion, string? Resultado, string? Q, int Page, int Size);

public sealed record PaginaAuditoria(long Total, IReadOnlyList<RegistroAuditoria> Items);

public interface IAuditoria
{
    // Nunca truena: si la base falla se escribe en el log y la accion sigue
    Task RegistrarAsync(EventoAuditoria evento, CancellationToken ct = default);

    Task<PaginaAuditoria> ConsultarAsync(FiltroAuditoria filtro, CancellationToken ct);
}
