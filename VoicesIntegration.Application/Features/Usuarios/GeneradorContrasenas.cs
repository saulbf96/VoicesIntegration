using System.Security.Cryptography;

namespace VoicesIntegration.Application.Features.Usuarios;

// Contrasena temporal para altas y restablecer: 3 grupos de 4 (ej. Kp7d-Q2mR-h9Tz), sin letras que se confunden (0/O, 1/l/I)
public static class GeneradorContrasenas
{
    private const string Letras = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz";
    private const string Numeros = "23456789";
    private const string Todos = Letras + Numeros;

    public static string Temporal()
    {
        while (true)
        {
            var c = new char[14];
            for (var i = 0; i < c.Length; i++)
                c[i] = i is 4 or 9 ? '-' : Todos[RandomNumberGenerator.GetInt32(Todos.Length)];
            var s = new string(c);
            if (s.Any(char.IsDigit) && s.Any(char.IsUpper) && s.Any(char.IsLower))
                return s;
        }
    }
}
