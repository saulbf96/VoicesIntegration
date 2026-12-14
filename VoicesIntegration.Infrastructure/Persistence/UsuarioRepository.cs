using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using VoicesIntegration.Application.Abstractions.Usuarios;
using VoicesIntegration.Application.Common.Exceptions;

namespace VoicesIntegration.Infrastructure.Persistence;

// TBL_USUARIOS_VOICES por sus SP (40 a 44). Los errores 5000x del SP se vuelven mensajes para la pantalla.
internal sealed class UsuarioRepository(ISqlConnectionFactory connectionFactory) : IUsuarioRepository
{
    private const int Timeout = 15;

    public async Task<IReadOnlyList<Usuario>> ListarAsync(CancellationToken ct)
    {
        await using var c = connectionFactory.Create();
        return (await c.QueryAsync<Usuario>(Sp("dbo.USP_USUARIOS_CONSULTAR_VOICES", new { IncluirHash = false }, ct))).ToList();
    }

    public async Task<Usuario?> ObtenerPorIdAsync(int idUsuario, bool incluirHash, CancellationToken ct)
    {
        await using var c = connectionFactory.Create();
        return await c.QuerySingleOrDefaultAsync<Usuario>(Sp("dbo.USP_USUARIOS_CONSULTAR_VOICES", new { IdUsuario = idUsuario, IncluirHash = incluirHash }, ct));
    }

    public async Task<Usuario?> ObtenerPorUsuarioAsync(string usuario, bool incluirHash, CancellationToken ct)
    {
        var p = new DynamicParameters();
        p.Add("@Usuario", usuario, DbType.String, size: 50);
        p.Add("@IncluirHash", incluirHash, DbType.Boolean);
        await using var c = connectionFactory.Create();
        return await c.QuerySingleOrDefaultAsync<Usuario>(Sp("dbo.USP_USUARIOS_CONSULTAR_VOICES", p, ct));
    }

    public async Task<int> CrearAsync(string usuario, string nombre, string? correo, string rol, string permisos, string hashContrasena,
        bool debeCambiar, string? por, CancellationToken ct)
    {
        var p = new DynamicParameters();
        p.Add("@Usuario", usuario, DbType.String, size: 50);
        p.Add("@Nombre", nombre, DbType.String, size: 100);
        p.Add("@Correo", correo, DbType.String, size: 150);
        p.Add("@Rol", rol, DbType.AnsiString, size: 20);
        p.Add("@Permisos", permisos, DbType.AnsiString, size: 200);
        p.Add("@Activo", true, DbType.Boolean);
        p.Add("@HashContrasena", hashContrasena, DbType.AnsiString, size: 200);
        p.Add("@DebeCambiar", debeCambiar, DbType.Boolean);
        p.Add("@Por", por, DbType.String, size: 50);
        return await ConErrores(async c => await c.ExecuteScalarAsync<int>(Sp("dbo.USP_USUARIOS_GUARDAR_VOICES", p, ct)));
    }

    public Task ActualizarAsync(int idUsuario, string nombre, string? correo, string rol, string permisos, bool activo, string? por, CancellationToken ct)
    {
        var p = new DynamicParameters();
        p.Add("@IdUsuario", idUsuario, DbType.Int32);
        p.Add("@Nombre", nombre, DbType.String, size: 100);
        p.Add("@Correo", correo, DbType.String, size: 150);
        p.Add("@Rol", rol, DbType.AnsiString, size: 20);
        p.Add("@Permisos", permisos, DbType.AnsiString, size: 200);
        p.Add("@Activo", activo, DbType.Boolean);
        p.Add("@Por", por, DbType.String, size: 50);
        return ConErrores(async c => await c.ExecuteScalarAsync<int>(Sp("dbo.USP_USUARIOS_GUARDAR_VOICES", p, ct)));
    }

    public Task<Guid> CambiarContrasenaAsync(int idUsuario, string hashContrasena, bool debeCambiar, string? por, CancellationToken ct)
    {
        var p = new DynamicParameters();
        p.Add("@IdUsuario", idUsuario, DbType.Int32);
        p.Add("@HashContrasena", hashContrasena, DbType.AnsiString, size: 200);
        p.Add("@DebeCambiar", debeCambiar, DbType.Boolean);
        p.Add("@Por", por, DbType.String, size: 50);
        return ConErrores(async c => await c.ExecuteScalarAsync<Guid>(Sp("dbo.USP_USUARIOS_CONTRASENA_VOICES", p, ct)));
    }

    public async Task<ResultadoAcceso> RegistrarAccesoAsync(int idUsuario, bool exito, int maxIntentos, int minutosBloqueo, CancellationToken ct)
    {
        await using var c = connectionFactory.Create();
        return await c.QuerySingleAsync<ResultadoAcceso>(Sp("dbo.USP_USUARIOS_ACCESO_VOICES",
            new { IdUsuario = idUsuario, Exito = exito, MaxIntentos = maxIntentos, MinutosBloqueo = minutosBloqueo }, ct));
    }

    public Task DesbloquearAsync(int idUsuario, bool desbloquear, bool cerrarSesiones, string? por, CancellationToken ct)
    {
        var p = new DynamicParameters();
        p.Add("@IdUsuario", idUsuario, DbType.Int32);
        p.Add("@Desbloquear", desbloquear, DbType.Boolean);
        p.Add("@CerrarSesiones", cerrarSesiones, DbType.Boolean);
        p.Add("@Por", por, DbType.String, size: 50);
        return ConErrores(async c => { await c.ExecuteAsync(Sp("dbo.USP_USUARIOS_DESBLOQUEAR_VOICES", p, ct)); return 0; });
    }

    private static CommandDefinition Sp(string nombre, object parametros, CancellationToken ct) =>
        new(nombre, parametros, commandType: CommandType.StoredProcedure, commandTimeout: Timeout, cancellationToken: ct);

    private async Task<T> ConErrores<T>(Func<SqlConnection, Task<T>> accion)
    {
        try
        {
            await using var c = connectionFactory.Create();
            return await accion(c);
        }
        catch (SqlException ex) when (ex.Number is 50001 or 50002 or 50003 or 50005)
        {
            throw new ConflictoException(ex.Message);
        }
        catch (SqlException ex) when (ex.Number == 50004)
        {
            throw new NoEncontradoException(ex.Message);
        }
        catch (SqlException ex) when (ex.Number is 2627 or 2601)   // indice unico (dos altas al mismo tiempo)
        {
            throw new ConflictoException("Ya existe un usuario con ese nombre.");
        }
    }
}
