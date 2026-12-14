using System.Net.Mail;
using System.Text.RegularExpressions;
using VoicesIntegration.Domain.Common;

namespace VoicesIntegration.Domain.Usuarios;

// Reglas de los datos de un usuario. Si algo no cumple: DomainException (400 con el mensaje).
public static partial class ReglasUsuario
{
    public const int ContrasenaMinima = 10;
    public const int ContrasenaMaxima = 128;

    [GeneratedRegex("^[a-zA-Z0-9._-]{3,50}$")]
    private static partial Regex UsuarioValido();

    public static string NormalizarUsuario(string? usuario)
    {
        var u = (usuario ?? string.Empty).Trim().ToLowerInvariant();
        if (u == "root")
            throw new DomainException("El nombre de usuario 'root' está reservado.");
        if (!UsuarioValido().IsMatch(u))
            throw new DomainException("El usuario debe tener de 3 a 50 caracteres: letras, números, punto, guion o guion bajo (sin espacios).");
        return u;
    }

    public static string NormalizarNombre(string? nombre)
    {
        var n = Regex.Replace((nombre ?? string.Empty).Trim(), @"\s+", " ");
        if (n.Length is < 3 or > 100)
            throw new DomainException("El nombre debe tener de 3 a 100 caracteres.");
        if (n.Any(char.IsControl) || n.IndexOfAny(['<', '>']) >= 0)
            throw new DomainException("El nombre tiene caracteres no permitidos.");
        return n;
    }

    public static string? NormalizarCorreo(string? correo)
    {
        var c = (correo ?? string.Empty).Trim();
        if (c.Length == 0) return null;
        if (c.Length > 150 || !MailAddress.TryCreate(c, out var m) || m.Address != c || !c.Contains('.'))
            throw new DomainException("El correo no es válido.");
        return c.ToLowerInvariant();
    }

    public static string ValidarRol(string? rol)
    {
        var r = (rol ?? string.Empty).Trim().ToUpperInvariant();
        if (!Roles.EsValido(r))
            throw new DomainException("El rol debe ser ADMIN, OPERADOR o CONSULTA.");
        return r;
    }

    // Minimo 10, con letra y numero, que no contenga el usuario
    public static void ValidarContrasena(string? contrasena, string usuario)
    {
        if (string.IsNullOrEmpty(contrasena) || contrasena.Length < ContrasenaMinima)
            throw new DomainException($"La contraseña debe tener al menos {ContrasenaMinima} caracteres.");
        if (contrasena.Length > ContrasenaMaxima)
            throw new DomainException($"La contraseña debe tener como máximo {ContrasenaMaxima} caracteres.");
        if (!contrasena.Any(char.IsLetter) || !contrasena.Any(char.IsDigit))
            throw new DomainException("La contraseña debe tener al menos una letra y un número.");
        if (contrasena.Trim().Length != contrasena.Length)
            throw new DomainException("La contraseña no puede empezar ni terminar con espacio.");
        if (!string.IsNullOrEmpty(usuario) && contrasena.Contains(usuario, StringComparison.OrdinalIgnoreCase))
            throw new DomainException("La contraseña no puede contener el usuario.");
    }
}
