using Microsoft.Extensions.Options;
using VoicesIntegration.Application.Abstractions.Auditoria;
using VoicesIntegration.Application.Abstractions.Usuarios;
using VoicesIntegration.Application.Common.Exceptions;
using VoicesIntegration.Application.Features.Usuarios;
using VoicesIntegration.Domain.Auditoria;
using VoicesIntegration.Domain.Common;
using VoicesIntegration.Domain.Usuarios;
using VoicesIntegration.Infrastructure.Seguridad;

namespace VoicesIntegration.Tests.Application;

public class UsuariosServiceTests
{
    private sealed class RepoFalso : IUsuarioRepository
    {
        public readonly List<Usuario> Filas = [];
        private int _id;

        public Task<IReadOnlyList<Usuario>> ListarAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<Usuario>>(Filas.ToList());
        public Task<Usuario?> ObtenerPorIdAsync(int id, bool h, CancellationToken ct) => Task.FromResult(Filas.FirstOrDefault(u => u.IdUsuario == id));
        public Task<Usuario?> ObtenerPorUsuarioAsync(string u, bool h, CancellationToken ct) => Task.FromResult(Filas.FirstOrDefault(x => x.UsuarioNombre == u));

        public Task<int> CrearAsync(string usuario, string nombre, string? correo, string rol, string permisos, string hash, bool debeCambiar, string? por, CancellationToken ct)
        {
            if (Filas.Any(f => f.UsuarioNombre == usuario)) throw new ConflictoException("Ya existe un usuario con ese nombre.");
            var u = new Usuario { IdUsuario = ++_id, UsuarioNombre = usuario, Nombre = nombre, Correo = correo, Rol = rol, Permisos = permisos,
                HashContrasena = hash, DebeCambiar = debeCambiar, Activo = true, Sello = Guid.NewGuid() };
            Filas.Add(u);
            return Task.FromResult(u.IdUsuario);
        }

        public Task ActualizarAsync(int id, string nombre, string? correo, string rol, string permisos, bool activo, string? por, CancellationToken ct)
        {
            var i = Filas.FindIndex(f => f.IdUsuario == id);
            var a = Filas[i];
            Filas[i] = new Usuario { IdUsuario = id, UsuarioNombre = a.UsuarioNombre, Nombre = nombre, Correo = correo, Rol = rol, Permisos = permisos,
                HashContrasena = a.HashContrasena, Activo = activo, Sello = Guid.NewGuid() };
            return Task.CompletedTask;
        }

        public Task<Guid> CambiarContrasenaAsync(int id, string hash, bool debeCambiar, string? por, CancellationToken ct) => Task.FromResult(Guid.NewGuid());
        public Task<ResultadoAcceso> RegistrarAccesoAsync(int id, bool exito, int max, int min, CancellationToken ct) => Task.FromResult(new ResultadoAcceso(exito ? 0 : 1, null));
        public Task DesbloquearAsync(int id, bool d, bool c, string? por, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class AuditoriaFalsa : IAuditoria
    {
        public readonly List<EventoAuditoria> Eventos = [];
        public Task RegistrarAsync(EventoAuditoria e, CancellationToken ct = default) { Eventos.Add(e); return Task.CompletedTask; }
        public Task<PaginaAuditoria> ConsultarAsync(FiltroAuditoria f, CancellationToken ct) => Task.FromResult(new PaginaAuditoria(0, []));
    }

    private readonly RepoFalso _repo = new();
    private readonly AuditoriaFalsa _aud = new();
    private readonly HasherPbkdf2 _hasher = new(1000);
    private readonly UsuariosService _svc;
    private readonly Usuario _root, _admin, _admin2, _operador;

    public UsuariosServiceTests()
    {
        _svc = new UsuariosService(_repo, _hasher, _aud, Options.Create(new UsuariosOptions()));
        _root = Agregar("root", Roles.Root, "RECUPERAR,USUARIOS,AUDITORIA");
        _admin = Agregar("admin1", Roles.Admin, "RECUPERAR,USUARIOS,AUDITORIA");
        _admin2 = Agregar("admin2", Roles.Admin, "RECUPERAR,USUARIOS");
        _operador = Agregar("oper1", Roles.Operador, "RECUPERAR");
    }

    private Usuario Agregar(string u, string rol, string permisos)
    {
        var id = _repo.CrearAsync(u, "Nombre " + u, null, rol, permisos, _hasher.Hash("Contrasena123"), false, "test", default).Result;
        return _repo.Filas.Single(f => f.IdUsuario == id);
    }

    private static Actor Como(Usuario u) => new(u.UsuarioNombre, u.IdUsuario, "10.0.0.1", "xunit");
    private static DatosUsuario Datos(string rol, params string[] paginas) => new("Nombre Prueba", null, rol, paginas);

    [Fact]
    public async Task Admin_no_puede_crear_administradores()
    {
        await Assert.ThrowsAsync<ConflictoException>(() => _svc.CrearAsync("nuevo", Datos(Roles.Admin, "RECUPERAR"), Como(_admin), Roles.Admin, default));
    }

    [Fact]
    public async Task Root_crea_administrador_con_contrasena_temporal_y_queda_auditado()
    {
        var (u, temporal) = await _svc.CrearAsync("nuevo.admin", Datos(Roles.Admin, "RECUPERAR", "USUARIOS"), Como(_root), Roles.Root, default);
        Assert.Equal(Roles.Admin, u.Rol);
        Assert.Equal("RECUPERAR,USUARIOS", u.Permisos);
        Assert.True(u.DebeCambiar);
        Assert.Matches("^[A-Za-z0-9]{4}-[A-Za-z0-9]{4}-[A-Za-z0-9]{4}$", temporal);
        Assert.True(_hasher.Verificar(temporal, u.HashContrasena!, out _));
        Assert.Contains(_aud.Eventos, e => e.Accion == AccionesAuditoria.UsuarioCreado && e.Objetivo == "nuevo.admin" && e.Actor.Usuario == "root");
    }

    [Fact]
    public async Task Nadie_crea_otro_root()
    {
        await Assert.ThrowsAsync<DomainException>(() => _svc.CrearAsync("otro", Datos(Roles.Root, "RECUPERAR"), Como(_root), Roles.Root, default));
        await Assert.ThrowsAsync<DomainException>(() => _svc.CrearAsync("root", Datos(Roles.Operador, "RECUPERAR"), Como(_root), Roles.Root, default));
    }

    [Fact]
    public async Task Operador_no_recibe_paginas_de_administrador()
    {
        var (u, _) = await _svc.CrearAsync("oper2", Datos(Roles.Operador, "RECUPERAR", "USUARIOS", "AUDITORIA"), Como(_admin), Roles.Admin, default);
        Assert.Equal("RECUPERAR", u.Permisos);
    }

    [Fact]
    public async Task Sin_paginas_no_se_crea()
    {
        await Assert.ThrowsAsync<DomainException>(() => _svc.CrearAsync("oper3", Datos(Roles.Operador, "USUARIOS"), Como(_admin), Roles.Admin, default));
    }

    [Fact]
    public async Task Admin_no_toca_a_root_ni_a_otro_admin()
    {
        await Assert.ThrowsAsync<ConflictoException>(() => _svc.RestablecerContrasenaAsync(_root.IdUsuario, Como(_admin), Roles.Admin, default));
        await Assert.ThrowsAsync<ConflictoException>(() => _svc.ActualizarAsync(_root.IdUsuario, Datos(Roles.Admin, "RECUPERAR"), Como(_admin), Roles.Admin, default));
        await Assert.ThrowsAsync<ConflictoException>(() => _svc.ActualizarAsync(_admin2.IdUsuario, Datos(Roles.Admin, "RECUPERAR") with { Activo = false }, Como(_admin), Roles.Admin, default));
        await Assert.ThrowsAsync<ConflictoException>(() => _svc.CerrarSesionesAsync(_admin2.IdUsuario, Como(_admin), Roles.Admin, default));
        await Assert.ThrowsAsync<ConflictoException>(() => _svc.DesbloquearAsync(_root.IdUsuario, Como(_admin), Roles.Admin, default));
    }

    [Fact]
    public async Task Admin_bloquea_y_quita_paginas_a_un_operador()
    {
        var u = await _svc.ActualizarAsync(_operador.IdUsuario, Datos(Roles.Operador, "RECUPERAR") with { Activo = false }, Como(_admin), Roles.Admin, default);
        Assert.False(u.Activo);
        Assert.Contains(_aud.Eventos, e => e.Accion == AccionesAuditoria.UsuarioBloqueado && e.Objetivo == "oper1");
    }

    [Fact]
    public async Task Admin_no_se_quita_su_propio_acceso()
    {
        await Assert.ThrowsAsync<ConflictoException>(() => _svc.ActualizarAsync(_admin.IdUsuario, Datos(Roles.Admin, "RECUPERAR"), Como(_admin), Roles.Admin, default));
        await Assert.ThrowsAsync<ConflictoException>(() => _svc.ActualizarAsync(_admin.IdUsuario, Datos(Roles.Operador, "RECUPERAR"), Como(_admin), Roles.Admin, default));
        // Su nombre si lo puede cambiar
        var u = await _svc.ActualizarAsync(_admin.IdUsuario, Datos(Roles.Admin, "RECUPERAR", "USUARIOS", "AUDITORIA"), Como(_admin), Roles.Admin, default);
        Assert.Equal("Nombre Prueba", u.Nombre);
    }

    [Fact]
    public async Task Root_no_se_puede_desactivar_ni_quitar_paginas()
    {
        var u = await _svc.ActualizarAsync(_root.IdUsuario, new DatosUsuario("Super Root", null, Roles.Operador, ["RECUPERAR"], false), Como(_root), Roles.Root, default);
        Assert.Equal(Roles.Root, u.Rol);
        Assert.True(u.Activo);
        Assert.Equal("RECUPERAR,USUARIOS,AUDITORIA", u.Permisos);
        Assert.Equal("Super Root", u.Nombre);
    }

    [Fact]
    public async Task Root_puede_cambiar_administradores()
    {
        var u = await _svc.ActualizarAsync(_admin2.IdUsuario, Datos(Roles.Operador, "RECUPERAR", "USUARIOS"), Como(_root), Roles.Root, default);
        Assert.Equal(Roles.Operador, u.Rol);
        Assert.Equal("RECUPERAR", u.Permisos);
    }

    [Fact]
    public async Task Login_correcto_e_incorrecto_quedan_en_la_auditoria_con_ip()
    {
        var ok = await _svc.LoginAsync("ROOT", "Contrasena123", new Actor(null, null, "10.8.0.5", "Chrome"), default);
        Assert.Equal(EstadoLogin.Ok, ok.Estado);
        var mal = await _svc.LoginAsync("root", "otra", new Actor(null, null, "10.8.0.5", "Chrome"), default);
        Assert.Equal(EstadoLogin.Incorrecto, mal.Estado);
        var noExiste = await _svc.LoginAsync("nadie", "otra", new Actor(null, null, "10.8.0.6", "Chrome"), default);
        Assert.Equal(EstadoLogin.Incorrecto, noExiste.Estado);

        Assert.Contains(_aud.Eventos, e => e.Accion == AccionesAuditoria.LoginOk && e.Actor.Usuario == "root" && e.Actor.Ip == "10.8.0.5");
        Assert.Equal(2, _aud.Eventos.Count(e => e.Accion == AccionesAuditoria.LoginFallido));
    }
}
