using System.ComponentModel.DataAnnotations;

namespace VoicesIntegration.Application.Features.Usuarios;

// Seccion "Usuarios" del appsettings
public sealed class UsuariosOptions
{
    public const string SectionName = "Usuarios";

    // Intentos fallidos seguidos antes de bloquear
    [Range(3, 20)]
    public int MaxIntentos { get; init; } = 5;

    [Range(1, 1440)]
    public int MinutosBloqueo { get; init; } = 15;

    // Sin movimiento en la pantalla: se cierra la sesion
    [Range(1, 480)]
    public int MinutosInactividad { get; init; } = 5;

    // Aunque se use, la sesion dura como maximo esto
    [Range(1, 24)]
    public int HorasMaximasSesion { get; init; } = 10;
}
