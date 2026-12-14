using Microsoft.Extensions.Options;
using VoicesIntegration.Application.Abstractions.Auditoria;
using VoicesIntegration.Application.Abstractions.Usuarios;
using VoicesIntegration.Application.Common.Exceptions;
using VoicesIntegration.Domain.Auditoria;
using VoicesIntegration.Domain.Common;
using VoicesIntegration.Domain.Usuarios;

namespace VoicesIntegration.Application.Features.Usuarios;

public enum EstadoLogin { Ok, Incorrecto, Bloqueado, Desactivado }

public sealed record ResultadoLogin(EstadoLogin Estado, Usuario? Usuario = null, DateTime? BloqueadoHasta = null);

public sealed record DatosUsuario(string? Nombre, string? Correo, string? Rol, IReadOnlyList<string>? Paginas, bool Activo = true);

// Login, contrasenas y administracion de usuarios. Todo queda en la auditoria.
public sealed class UsuariosService(
    IUsuarioRepository repo,
    IHasherContrasenas hasher,
    IAuditoria auditoria,
    IOptions<UsuariosOptions> options)
{
    private UsuariosOptions O => options.Value;

    public async Task<ResultadoLogin> LoginAsync(string? usuario, string? contrasena, Actor actor, CancellationToken ct)
    {
        var escrito = (usuario ?? string.Empty).Trim();
        var nombre = escrito.ToLowerInvariant();
        contrasena ??= string.Empty;
        var quien = actor with { Usuario = escrito.Length > 50 ? escrito[..50] : escrito };

        var u = nombre.Length is >= 3 and <= 50 && contrasena.Length <= ReglasUsuario.ContrasenaMaxima
            ? await repo.ObtenerPorUsuarioAsync(nombre, incluirHash: true, ct)
            : null;

        if (u is null || u.HashContrasena is null)
        {
            hasher.SimularVerificacion(contrasena);
            await auditoria.RegistrarAsync(new(quien, AccionesAuditoria.LoginFallido, ResultadosAuditoria.Fallo, Detalle: "Usuario no existe."), ct);
            return new(EstadoLogin.Incorrecto);
        }

        quien = quien with { Usuario = u.UsuarioNombre, IdUsuario = u.IdUsuario };

        if (u.Bloqueado)
        {
            await auditoria.RegistrarAsync(new(quien, AccionesAuditoria.LoginBloqueado, ResultadosAuditoria.Negado,
                Detalle: $"Bloqueado por intentos hasta {u.BloqueadoHasta:dd/MM/yyyy HH:mm}."), ct);
            return new(EstadoLogin.Bloqueado, BloqueadoHasta: u.BloqueadoHasta);
        }

        if (!hasher.Verificar(contrasena, u.HashContrasena, out var rehash))
        {
            var r = await repo.RegistrarAccesoAsync(u.IdUsuario, false, O.MaxIntentos, O.MinutosBloqueo, ct);
            var detalle = r.BloqueadoHasta is { } h
                ? $"Contraseña incorrecta. Se bloqueó hasta {h:dd/MM/yyyy HH:mm} ({O.MaxIntentos} intentos)."
                : $"Contraseña incorrecta (intento {r.IntentosFallidos} de {O.MaxIntentos}).";
            await auditoria.RegistrarAsync(new(quien, AccionesAuditoria.LoginFallido, ResultadosAuditoria.Fallo, Detalle: detalle), ct);
            return r.BloqueadoHasta is { } hasta ? new(EstadoLogin.Bloqueado, BloqueadoHasta: hasta) : new(EstadoLogin.Incorrecto);
        }

        if (!u.Activo)
        {
            await auditoria.RegistrarAsync(new(quien, AccionesAuditoria.LoginFallido, ResultadosAuditoria.Negado, Detalle: "Usuario desactivado por un administrador."), ct);
            return new(EstadoLogin.Desactivado);
        }

        await repo.RegistrarAccesoAsync(u.IdUsuario, true, O.MaxIntentos, O.MinutosBloqueo, ct);
        var sello = u.Sello;
        if (rehash)
            sello = await repo.CambiarContrasenaAsync(u.IdUsuario, hasher.Hash(contrasena), u.DebeCambiar, u.UsuarioNombre, ct);

        await auditoria.RegistrarAsync(new(quien, AccionesAuditoria.LoginOk, ResultadosAuditoria.Ok,
            Detalle: u.DebeCambiar ? "Entró con contraseña temporal: debe cambiarla." : null), ct);
        return new(EstadoLogin.Ok, Copia(u, sello, u.DebeCambiar));
    }

    public async Task<Usuario> CambiarContrasenaPropiaAsync(int idUsuario, string? actual, string? nueva, Actor actor, CancellationToken ct)
    {
        var u = await repo.ObtenerPorIdAsync(idUsuario, incluirHash: true, ct) ?? throw new NoEncontradoException("El usuario no existe.");

        if (string.IsNullOrEmpty(actual) || actual.Length > ReglasUsuario.ContrasenaMaxima || !hasher.Verificar(actual, u.HashContrasena!, out _))
        {
            var r = await repo.RegistrarAccesoAsync(u.IdUsuario, false, O.MaxIntentos, O.MinutosBloqueo, ct);
            await auditoria.RegistrarAsync(new(actor, AccionesAuditoria.ContrasenaCambiada, ResultadosAuditoria.Fallo,
                u.UsuarioNombre, "La contraseña actual no es correcta."), ct);
            throw new DomainException(r.BloqueadoHasta is null
                ? "La contraseña actual no es correcta."
                : $"La contraseña actual no es correcta. Tu usuario quedó bloqueado {O.MinutosBloqueo} minutos.");
        }

        ReglasUsuario.ValidarContrasena(nueva, u.UsuarioNombre);
        if (nueva == actual)
            throw new DomainException("La contraseña nueva debe ser distinta de la actual.");

        var sello = await repo.CambiarContrasenaAsync(u.IdUsuario, hasher.Hash(nueva!), false, u.UsuarioNombre, ct);
        await auditoria.RegistrarAsync(new(actor, AccionesAuditoria.ContrasenaCambiada, ResultadosAuditoria.Ok, u.UsuarioNombre), ct);
        return Copia(u, sello, false);
    }

    public Task<IReadOnlyList<Usuario>> ListarAsync(CancellationToken ct) => repo.ListarAsync(ct);

    public Task<Usuario?> ObtenerAsync(int idUsuario, CancellationToken ct) => repo.ObtenerPorIdAsync(idUsuario, false, ct);

    // Devuelve el usuario y su contrasena temporal (se muestra UNA vez al administrador)
    // rolActor: ROOT puede todo; ADMIN solo maneja OPERADOR y CONSULTA
    public async Task<(Usuario Usuario, string ContrasenaTemporal)> CrearAsync(string? usuario, DatosUsuario datos, Actor actor, string rolActor, CancellationToken ct)
    {
        var u = ReglasUsuario.NormalizarUsuario(usuario);
        var n = ReglasUsuario.NormalizarNombre(datos.Nombre);
        var c = ReglasUsuario.NormalizarCorreo(datos.Correo);
        var r = ReglasUsuario.ValidarRol(datos.Rol);
        PuedeAsignarRol(rolActor, r);
        var p = PaginasDe(datos.Paginas, r);

        var temporal = GeneradorContrasenas.Temporal();
        var id = await repo.CrearAsync(u, n, c, r, p, hasher.Hash(temporal), true, actor.Usuario, ct);
        await auditoria.RegistrarAsync(new(actor, AccionesAuditoria.UsuarioCreado, ResultadosAuditoria.Ok, u, $"Rol {r}. Páginas: {p}. Nombre: {n}."), ct);
        var creado = await repo.ObtenerPorIdAsync(id, false, ct) ?? throw new NoEncontradoException("El usuario no existe.");
        return (creado, temporal);
    }



    public async Task<Usuario> ActualizarAsync(int idUsuario, DatosUsuario datos, Actor actor, string rolActor, CancellationToken ct)
    {
        var antes = await repo.ObtenerPorIdAsync(idUsuario, false, ct) ?? throw new NoEncontradoException("El usuario no existe.");
        PuedeTocar(rolActor, actor, antes);
        var n = ReglasUsuario.NormalizarNombre(datos.Nombre);
        var c = ReglasUsuario.NormalizarCorreo(datos.Correo);
        string r, p;
        bool activo;
        if (antes.Rol == Roles.Root)
        {
            // Al root solo se le cambia nombre y correo: siempre activo, con todo
            (r, p, activo) = (Roles.Root, antes.Permisos, true);
        }
        else

        {
            r = ReglasUsuario.ValidarRol(datos.Rol);
            if (r != antes.Rol) PuedeAsignarRol(rolActor, r);
            p = PaginasDe(datos.Paginas, r);
            activo = datos.Activo;
            if (idUsuario == actor.IdUsuario && (!activo || r != antes.Rol || !Paginas.Leer(p).Contains(Paginas.Usuarios)))
                throw new ConflictoException("No puedes quitarte tu propio acceso (rol, página de Usuarios o activo). Pídeselo a root.");
        }

        await repo.ActualizarAsync(idUsuario, n, c, r, p, activo, actor.Usuario, ct);
        datos = datos with { Activo = activo };

        var cambios = new List<string>();
        if (antes.Nombre != n) cambios.Add($"nombre '{antes.Nombre}' → '{n}'");
        if (antes.Correo != c) cambios.Add($"correo '{antes.Correo}' → '{c}'");
        if (antes.Rol != r) cambios.Add($"rol {antes.Rol} → {r} (se cerraron sus sesiones)");
        if (antes.Permisos != p) cambios.Add($"páginas '{antes.Permisos}' → '{p}' (se cerraron sus sesiones)");
        if (cambios.Count > 0)
            await auditoria.RegistrarAsync(new(actor, AccionesAuditoria.UsuarioEditado, ResultadosAuditoria.Ok, antes.UsuarioNombre, string.Join("; ", cambios)), ct);
        if (antes.Activo != datos.Activo)
            await auditoria.RegistrarAsync(new(actor, datos.Activo ? AccionesAuditoria.UsuarioActivado : AccionesAuditoria.UsuarioBloqueado,
                ResultadosAuditoria.Ok, antes.UsuarioNombre, datos.Activo ? "Puede volver a entrar." : "Ya no puede entrar; sus sesiones se cerraron."), ct);

        return await repo.ObtenerPorIdAsync(idUsuario, false, ct) ?? throw new NoEncontradoException("El usuario no existe.");
    }

    public async Task<string> RestablecerContrasenaAsync(int idUsuario, Actor actor, string rolActor, CancellationToken ct)
    {
        var u = await repo.ObtenerPorIdAsync(idUsuario, false, ct) ?? throw new NoEncontradoException("El usuario no existe.");
        PuedeTocar(rolActor, actor, u);
        var temporal = GeneradorContrasenas.Temporal();
        await repo.CambiarContrasenaAsync(idUsuario, hasher.Hash(temporal), true, actor.Usuario, ct);
        await auditoria.RegistrarAsync(new(actor, AccionesAuditoria.ContrasenaRestablecida, ResultadosAuditoria.Ok, u.UsuarioNombre,
            "Contraseña temporal generada; debe cambiarla al entrar. Sesiones cerradas y bloqueo quitado."), ct);
        return temporal;
    }

    public async Task DesbloquearAsync(int idUsuario, Actor actor, string rolActor, CancellationToken ct)
    {
        var u = await repo.ObtenerPorIdAsync(idUsuario, false, ct) ?? throw new NoEncontradoException("El usuario no existe.");
        PuedeTocar(rolActor, actor, u);
        await repo.DesbloquearAsync(idUsuario, true, false, actor.Usuario, ct);
        await auditoria.RegistrarAsync(new(actor, AccionesAuditoria.UsuarioDesbloqueado, ResultadosAuditoria.Ok, u.UsuarioNombre,
            u.Bloqueado ? $"Estaba bloqueado hasta {u.BloqueadoHasta:dd/MM/yyyy HH:mm}." : "No estaba bloqueado; se reiniciaron los intentos."), ct);
    }

    public async Task CerrarSesionesAsync(int idUsuario, Actor actor, string rolActor, CancellationToken ct)
    {
        var u = await repo.ObtenerPorIdAsync(idUsuario, false, ct) ?? throw new NoEncontradoException("El usuario no existe.");
        PuedeTocar(rolActor, actor, u);
        await repo.DesbloquearAsync(idUsuario, false, true, actor.Usuario, ct);
        await auditoria.RegistrarAsync(new(actor, AccionesAuditoria.SesionesCerradas, ResultadosAuditoria.Ok, u.UsuarioNombre), ct);
    }

    // Jerarquia: a root solo lo toca root; a un ADMIN solo lo toca root
    private static void PuedeTocar(string rolActor, Actor actor, Usuario objetivo)
    {
        if (objetivo.Rol == Roles.Root && rolActor != Roles.Root)
            throw new ConflictoException("Al usuario root solo lo puede cambiar root.");
        if (objetivo.Rol == Roles.Admin && rolActor != Roles.Root && objetivo.IdUsuario != actor.IdUsuario)
            throw new ConflictoException("A los administradores solo los puede cambiar root.");
        if (!Roles.Administra(rolActor))
            throw new ConflictoException("No tienes permiso para administrar usuarios.");
    }

    private static void PuedeAsignarRol(string rolActor, string rol)
    {
        if (rol == Roles.Admin && rolActor != Roles.Root)
            throw new ConflictoException("Solo root puede crear administradores o dar el rol de administrador.");
    }

    private static string PaginasDe(IReadOnlyList<string>? paginas, string rol)
    {
        var p = Paginas.Normalizar(paginas, rol);
        if (p.Length == 0)
            throw new DomainException("Marca al menos una página a la que pueda entrar.");
        return p;
    }

    private static Usuario Copia(Usuario u, Guid sello, bool debeCambiar) => new()
    {
        IdUsuario = u.IdUsuario, UsuarioNombre = u.UsuarioNombre, Nombre = u.Nombre, Correo = u.Correo, Rol = u.Rol, Permisos = u.Permisos,
        DebeCambiar = debeCambiar, Activo = u.Activo, Sello = sello, UltimoAcceso = u.UltimoAcceso,
        UltimoCambioContrasena = u.UltimoCambioContrasena, FechaAlta = u.FechaAlta, CreadoPor = u.CreadoPor,
        FechaActualizacion = u.FechaActualizacion, ActualizadoPor = u.ActualizadoPor
    };
}
