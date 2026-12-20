using VoicesIntegration.Infrastructure.Seguridad;

namespace VoicesIntegration.Tests.Infrastructure;

public class HasherPbkdf2Tests
{
    // La misma huella que mete el script 49.USUARIO_ROOT_VOICES.sql (contrasena devuno123*)
    private const string HuellaRootDelScript = "PBKDF2-SHA256$600000$Rj5QnYZOfZ/lzTgEzHazuw==$ygtme8a49o5F4uDCNMq5lvX4p+MDp4cgtO0JHf7dLzw=";

    [Fact]
    public void La_huella_del_script_de_root_es_valida_para_la_API()
    {
        var h = new HasherPbkdf2();
        Assert.True(h.Verificar("devuno123*", HuellaRootDelScript, out var rehash));
        Assert.False(rehash);
        Assert.False(h.Verificar("devuno123", HuellaRootDelScript, out _));
    }

    [Fact]
    public void Hash_y_verificar()
    {
        var h = new HasherPbkdf2(1000);
        var huella = h.Hash("Contrasena123");
        Assert.StartsWith("PBKDF2-SHA256$1000$", huella);
        Assert.True(h.Verificar("Contrasena123", huella, out _));
        Assert.False(h.Verificar("contrasena123", huella, out _));
        Assert.NotEqual(huella, h.Hash("Contrasena123"));   // sal distinta cada vez
    }

    [Fact]
    public void Menos_vueltas_pide_rehash()
    {
        var huella = new HasherPbkdf2(1000).Hash("Contrasena123");
        Assert.True(new HasherPbkdf2(2000).Verificar("Contrasena123", huella, out var rehash));
        Assert.True(rehash);
    }

    [Theory]
    [InlineData("")]
    [InlineData("basura")]
    [InlineData("PBKDF2-SHA256$x$y$z")]
    [InlineData("MD5$1$AAAA$AAAA")]
    public void Huella_mal_formada_no_truena(string huella) => Assert.False(new HasherPbkdf2(1000).Verificar("algo", huella, out _));
}
