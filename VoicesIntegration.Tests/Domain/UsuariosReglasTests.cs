using VoicesIntegration.Domain.Common;
using VoicesIntegration.Domain.Usuarios;

namespace VoicesIntegration.Tests.Domain;

public class UsuariosReglasTests
{
    [Theory]
    [InlineData("root")]
    [InlineData(" ROOT ")]
    public void Usuario_root_esta_reservado(string usuario) =>
        Assert.Throws<DomainException>(() => ReglasUsuario.NormalizarUsuario(usuario));

    [Theory]
    [InlineData("ab")]
    [InlineData("con espacio")]
    [InlineData("<script>")]
    public void Usuario_invalido(string usuario) => Assert.Throws<DomainException>(() => ReglasUsuario.NormalizarUsuario(usuario));

    [Fact]
    public void Usuario_se_guarda_en_minusculas() => Assert.Equal("juan.perez", ReglasUsuario.NormalizarUsuario(" Juan.Perez "));

    [Fact]
    public void Rol_ROOT_no_se_puede_asignar() => Assert.Throws<DomainException>(() => ReglasUsuario.ValidarRol("ROOT"));

    [Fact]
    public void Contrasena_de_root_cumple_las_reglas() => ReglasUsuario.ValidarContrasena("devuno123*", "root");

    [Theory]
    [InlineData("corta1")]
    [InlineData("sinnumerosaqui")]
    [InlineData("1234567890")]
    [InlineData("juanperez123")]   // contiene el usuario
    [InlineData(" espacio12345")]
    public void Contrasena_invalida(string c) => Assert.Throws<DomainException>(() => ReglasUsuario.ValidarContrasena(c, "juanperez"));

    [Fact]
    public void Operador_solo_puede_tener_Recuperar() =>
        Assert.Equal("RECUPERAR", Paginas.Normalizar(["USUARIOS", "AUDITORIA", "RECUPERAR"], Roles.Operador));

    [Fact]
    public void Admin_paginas_en_orden_sin_repetidos_ni_inventadas() =>
        Assert.Equal("RECUPERAR,AUDITORIA", Paginas.Normalizar(["auditoria", "RECUPERAR", "recuperar", "HACKEO"], Roles.Admin));

    [Fact]
    public void Leer_paginas_ignora_basura() =>
        Assert.Equal(["RECUPERAR", "USUARIOS"], Paginas.Leer("recuperar, USUARIOS ,,OTRA"));

    [Fact]
    public void Root_y_admin_administran() => Assert.True(Roles.Administra(Roles.Root) && Roles.Administra(Roles.Admin) && !Roles.Administra(Roles.Operador));
}
