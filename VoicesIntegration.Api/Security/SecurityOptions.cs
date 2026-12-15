using System.ComponentModel.DataAnnotations;

namespace VoicesIntegration.Api.Security;

public sealed class SecurityOptions
{
    public const string SectionName = "Security";

    // Llave para sistemas/scripts (header X-Api-Key). Las personas entran con usuario y contrasena.
    [Required, MinLength(32)]
    public string InternalApiKey { get; init; } = string.Empty;

    [Required, MinLength(32)]
    public string WebhookSecret { get; init; } = string.Empty;

    // true cuando el sitio ya esta en HTTPS: las cookies solo viajan cifradas (Secure)
    public bool CookieSoloHttps { get; init; }

    // IPs de los proxies en los que se confia para leer la IP real del cliente (X-Forwarded-For).
    // Vacio = solo el mismo equipo (IIS / ARR local). Nunca se confia en el header si viene de otra IP.
    public string[] ProxiesConocidos { get; init; } = [];
}
