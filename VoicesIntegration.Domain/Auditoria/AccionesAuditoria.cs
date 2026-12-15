namespace VoicesIntegration.Domain.Auditoria;

// Lo que se registra en TBL_AUDITORIA_VOICES (columna ACCION)
public static class AccionesAuditoria
{
    // Entrar / salir
    public const string LoginOk = "LOGIN_OK";
    public const string LoginFallido = "LOGIN_FALLIDO";
    public const string LoginBloqueado = "LOGIN_BLOQUEADO";
    public const string Logout = "LOGOUT";                     // boton Salir
    public const string SesionExpirada = "SESION_EXPIRADA";    // 5 min sin usar la pantalla
    public const string PaginaVista = "PAGINA_VISTA";          // abrio una pagina (recuperar, usuarios, auditoria...)
    public const string SesionCerrada = "SESION_CERRADA";      // la API la cerro (usuario bloqueado, rol cambiado, vencida)
    public const string AccesoNegado = "ACCESO_NEGADO";        // entro pero no tiene permiso para esa accion
    public const string ContrasenaCambiada = "CONTRASENA_CAMBIADA";

    // Administracion de usuarios
    public const string RootCreado = "ROOT_CREADO";              // script 49
    public const string RootRestablecido = "ROOT_RESTABLECIDO";  // HERRAMIENTAS\RESTABLECER-ROOT.sql
    public const string UsuarioCreado = "USUARIO_CREADO";
    public const string UsuarioEditado = "USUARIO_EDITADO";
    public const string UsuarioBloqueado = "USUARIO_BLOQUEADO";
    public const string UsuarioActivado = "USUARIO_ACTIVADO";
    public const string ContrasenaRestablecida = "CONTRASENA_RESTABLECIDA";
    public const string UsuarioDesbloqueado = "USUARIO_DESBLOQUEADO";
    public const string SesionesCerradas = "SESIONES_CERRADAS";

    // Recuperacion
    public const string RecuperacionSubida = "RECUPERACION_SUBIDA";
    public const string RecuperacionInsertar = "RECUPERACION_INSERTAR";
    public const string RecuperacionCancelada = "RECUPERACION_CANCELADA";
    public const string RecuperacionDetenida = "RECUPERACION_DETENIDA";

    // Herramientas
    public const string DiagnosticoBd = "DIAGNOSTICO_BD";
    public const string CorreoPrueba = "CORREO_PRUEBA";
    public const string MantenimientoActivado = "MANTENIMIENTO_ACTIVADO";
    public const string MantenimientoDesactivado = "MANTENIMIENTO_DESACTIVADO";
    public const string AuditoriaExportada = "AUDITORIA_EXPORTADA";
    public const string ResumenRecalculado = "RESUMEN_RECALCULADO";

    public static readonly IReadOnlyList<string> Todas =
    [
        LoginOk, LoginFallido, LoginBloqueado, Logout, SesionExpirada, PaginaVista, SesionCerrada, AccesoNegado, ContrasenaCambiada,
        RootCreado, RootRestablecido, UsuarioCreado, UsuarioEditado, UsuarioBloqueado, UsuarioActivado, ContrasenaRestablecida,
        UsuarioDesbloqueado, SesionesCerradas,
        RecuperacionSubida, RecuperacionInsertar, RecuperacionCancelada, RecuperacionDetenida,
        DiagnosticoBd, CorreoPrueba, MantenimientoActivado, MantenimientoDesactivado, AuditoriaExportada, ResumenRecalculado
    ];
}

public static class ResultadosAuditoria
{
    public const string Ok = "OK";
    public const string Fallo = "FALLO";
    public const string Negado = "NEGADO";
}
