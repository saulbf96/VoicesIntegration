using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using VoicesIntegration.Application.Abstractions.Usuarios;

namespace VoicesIntegration.Infrastructure.Seguridad;

// Huella de contrasena PBKDF2-SHA256 (recomendacion OWASP: 600,000 vueltas, sal aleatoria de 16 bytes).
// Formato guardado: PBKDF2-SHA256$<vueltas>$<sal base64>$<huella base64>
// Si algun dia se suben las vueltas, al entrar se vuelve a calcular (necesitaRehash).
internal sealed class HasherPbkdf2 : IHasherContrasenas
{
    private const string Prefijo = "PBKDF2-SHA256";
    private const int TamanoSal = 16;
    private const int TamanoHuella = 32;

    private readonly int _vueltas;
    private readonly Lazy<string> _huellaFalsa;

    public HasherPbkdf2() : this(600_000) { }

    // Las pruebas usan menos vueltas para ir rapido
    internal HasherPbkdf2(int vueltas)
    {
        _vueltas = vueltas;
        _huellaFalsa = new Lazy<string>(() => Hash(Guid.NewGuid().ToString("N")));
    }

    public string Hash(string contrasena)
    {
        var sal = RandomNumberGenerator.GetBytes(TamanoSal);
        var huella = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(contrasena), sal, _vueltas, HashAlgorithmName.SHA256, TamanoHuella);
        return string.Join('$', Prefijo, _vueltas.ToString(CultureInfo.InvariantCulture), Convert.ToBase64String(sal), Convert.ToBase64String(huella));
    }

    public bool Verificar(string contrasena, string hash, out bool necesitaRehash)
    {
        necesitaRehash = false;
        var partes = hash.Split('$');
        if (partes.Length != 4 || partes[0] != Prefijo || !int.TryParse(partes[1], NumberStyles.None, CultureInfo.InvariantCulture, out var vueltas) || vueltas < 1)
            return false;

        byte[] sal, esperada;
        try
        {
            sal = Convert.FromBase64String(partes[2]);
            esperada = Convert.FromBase64String(partes[3]);
        }
        catch (FormatException) { return false; }

        var calculada = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(contrasena), sal, vueltas, HashAlgorithmName.SHA256, esperada.Length);
        var ok = CryptographicOperations.FixedTimeEquals(calculada, esperada);
        necesitaRehash = ok && vueltas < _vueltas;
        return ok;
    }

    public void SimularVerificacion(string contrasena) => Verificar(contrasena, _huellaFalsa.Value, out _);
}
