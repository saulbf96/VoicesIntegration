using System.Globalization;
using System.Security.Claims;
using VoicesIntegration.Application.Abstractions.Auditoria;
using VoicesIntegration.Application.Abstractions.Usuarios;

namespace VoicesIntegration.Api.Security;

// Lo que lleva la cookie de sesion (firmada y cifrada por ASP.NET Data Protection)
public static class ClaimsVoices
{
    public const string Sello = "voices:sello";
    public const string DebeCambiar = "voices:debe_cambiar";
    public const string Inicio = "voices:inicio";       // segundos Unix en que entro (limite de horas de la sesion)
    public const string Nombre = "voices:nombre";
    public const string Paginas = "voices:paginas";      // RECUPERAR,USUARIOS,AUDITORIA

    public static ClaimsPrincipal Crear(Usuario u, DateTimeOffset inicio) => new(new ClaimsIdentity(
    [
        new Claim(ClaimTypes.NameIdentifier, u.IdUsuario.ToString(CultureInfo.InvariantCulture)),
        new Claim(ClaimTypes.Name, u.UsuarioNombre),
        new Claim(Nombre, u.Nombre),
        new Claim(ClaimTypes.Role, u.Rol),
        new Claim(Paginas, u.Rol == Domain.Usuarios.Roles.Root ? string.Join(',', Domain.Usuarios.Paginas.Todas) : u.Permisos),
        new Claim(Sello, u.Sello.ToString("N")),
        new Claim(DebeCambiar, u.DebeCambiar ? "1" : "0"),
        new Claim(Inicio, inicio.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture))
    ], AutenticacionVoices.CookieScheme));

    public static int? IdUsuario(this ClaimsPrincipal p) =>
        int.TryParse(p.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

    public static bool DebeCambiarContrasena(this ClaimsPrincipal p) => p.FindFirstValue(DebeCambiar) == "1";

    public static IReadOnlyList<string> PaginasPermitidas(this ClaimsPrincipal p) =>
        p.IsInRole(Domain.Usuarios.Roles.Root) ? Domain.Usuarios.Paginas.Todas : Domain.Usuarios.Paginas.Leer(p.FindFirstValue(Paginas));

    public static bool TienePagina(this ClaimsPrincipal p, string pagina) => p.PaginasPermitidas().Contains(pagina);

    // Quien hace la accion, para la auditoria
    public static Actor Actor(this HttpContext ctx)
    {
        var ua = ctx.Request.Headers.UserAgent.ToString();
        var ip = ctx.Connection.RemoteIpAddress;
        if (ip is { IsIPv4MappedToIPv6: true }) ip = ip.MapToIPv4();
        return new Actor(
            ctx.User.Identity?.IsAuthenticated == true ? ctx.User.Identity.Name : null,
            ctx.User.IdUsuario(),
            ip?.ToString(),
            ua.Length > 300 ? ua[..300] : ua);
    }
}
