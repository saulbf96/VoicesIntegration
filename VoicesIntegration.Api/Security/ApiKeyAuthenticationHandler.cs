using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using VoicesIntegration.Domain.Usuarios;

namespace VoicesIntegration.Api.Security;

// Sistemas y scripts: header X-Api-Key. Entra como "API_KEY" con rol SISTEMA (recuperar y ver; nunca administrar usuarios).
// Sin header no opina (sigue la cookie). Con header equivocado: falla y se registra en el log.
internal sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<SecurityOptions> security) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public new const string Scheme = "ApiKey";
    public const string NombreUsuario = "API_KEY";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(SecurityEndpointExtensions.ApiKeyHeader, out var valor))
            return Task.FromResult(AuthenticateResult.NoResult());

        if (!SecretHeaderFilter.SecretsAreEqual(valor.ToString(), security.Value.InternalApiKey))
        {
            Logger.LogWarning("API Key inválida en {Path} desde {Ip}", Request.Path, Context.Connection.RemoteIpAddress);
            return Task.FromResult(AuthenticateResult.Fail("API Key inválida."));
        }

        var identidad = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Name, NombreUsuario),
            new Claim(ClaimTypes.Role, Roles.Sistema),
            new Claim(ClaimsVoices.DebeCambiar, "0")
        ], Scheme);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identidad), Scheme)));
    }
}
