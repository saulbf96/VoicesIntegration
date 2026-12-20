namespace VoicesIntegration.Application.Abstractions.Usuarios;

// Renglon de TBL_USUARIOS_VOICES. HashContrasena solo viene lleno cuando se pide (login / cambiar contrasena).
public sealed class Usuario
{
    public int IdUsuario { get; init; }
    public string UsuarioNombre { get; init; } = string.Empty;
    public string Nombre { get; init; } = string.Empty;
    public string? Correo { get; init; }
    public string Rol { get; init; } = string.Empty;
    public string Permisos { get; init; } = string.Empty;   // paginas separadas por coma: RECUPERAR,USUARIOS,AUDITORIA
    public string? HashContrasena { get; init; }
    public bool DebeCambiar { get; init; }
    public bool Activo { get; init; }
    public int IntentosFallidos { get; init; }
    public bool Bloqueado { get; init; }
    public DateTime? BloqueadoHasta { get; init; }
    public Guid Sello { get; init; }
    public DateTime? UltimoAcceso { get; init; }
    public DateTime? UltimoCambioContrasena { get; init; }
    public DateTime FechaAlta { get; init; }
    public string? CreadoPor { get; init; }
    public DateTime FechaActualizacion { get; init; }
    public string? ActualizadoPor { get; init; }
}

public sealed record ResultadoAcceso(int IntentosFallidos, DateTime? BloqueadoHasta);

public interface IUsuarioRepository
{
    Task<IReadOnlyList<Usuario>> ListarAsync(CancellationToken ct);

    Task<Usuario?> ObtenerPorIdAsync(int idUsuario, bool incluirHash, CancellationToken ct);

    Task<Usuario?> ObtenerPorUsuarioAsync(string usuario, bool incluirHash, CancellationToken ct);

    // Devuelve el ID
    Task<int> CrearAsync(string usuario, string nombre, string? correo, string rol, string permisos, string hashContrasena,
        bool debeCambiar, string? por, CancellationToken ct);

    Task ActualizarAsync(int idUsuario, string nombre, string? correo, string rol, string permisos, bool activo, string? por, CancellationToken ct);

    // Devuelve el sello nuevo (las demas sesiones se cierran)
    Task<Guid> CambiarContrasenaAsync(int idUsuario, string hashContrasena, bool debeCambiar, string? por, CancellationToken ct);

    Task<ResultadoAcceso> RegistrarAccesoAsync(int idUsuario, bool exito, int maxIntentos, int minutosBloqueo, CancellationToken ct);

    Task DesbloquearAsync(int idUsuario, bool desbloquear, bool cerrarSesiones, string? por, CancellationToken ct);
}

public interface IHasherContrasenas
{
    string Hash(string contrasena);

    bool Verificar(string contrasena, string hash, out bool necesitaRehash);

    // Gasta el mismo tiempo que Verificar: el usuario que no existe no se distingue por lo que tarda
    void SimularVerificacion(string contrasena);
}
