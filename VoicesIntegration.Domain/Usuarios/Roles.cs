namespace VoicesIntegration.Domain.Usuarios;

// Quien puede hacer que en la pantalla:
// ROOT     = el usuario "root" (lo crea el script 49). Todo, siempre: administradores, mantenimiento, entra aunque haya mantenimiento.
// ADMIN    = recuperar + usuarios (operadores y consulta) + auditoria + diagnosticos
// OPERADOR = recuperar (subir, insertar, cancelar) y ver
// CONSULTA = solo ver (historial, estado, revisar dia)
// Ademas cada usuario tiene sus PAGINAS permitidas (Paginas.cs): si no la tiene, ni le aparece.
public static class Roles
{
    public const string Root = "ROOT";
    public const string Admin = "ADMIN";
    public const string Operador = "OPERADOR";
    public const string Consulta = "CONSULTA";

    // Llave de la API (scripts/sistemas): puede recuperar y ver, nunca administrar usuarios
    public const string Sistema = "SISTEMA";

    // Los que se pueden asignar desde la pantalla (ROOT no)
    public static readonly IReadOnlyList<string> Asignables = [Admin, Operador, Consulta];

    public static bool EsValido(string? rol) => rol is Admin or Operador or Consulta;

    public static bool Administra(string? rol) => rol is Root or Admin;
}

// Paginas de la pantalla que se pueden dar o quitar a cada usuario
public static class Paginas
{
    public const string Recuperar = "RECUPERAR";
    public const string Usuarios = "USUARIOS";
    public const string Auditoria = "AUDITORIA";

    public static readonly IReadOnlyList<string> Todas = [Recuperar, Usuarios, Auditoria];

    // Usuarios y Auditoria solo tienen sentido para ADMIN/ROOT
    public static IReadOnlyList<string> PermitidasPara(string rol) => Roles.Administra(rol) ? Todas : [Recuperar];

    public static IReadOnlyList<string> Leer(string? permisos) =>
        (permisos ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.ToUpperInvariant()).Where(Todas.Contains).Distinct().ToList();

    // Orden fijo, sin repetidos, solo las que el rol puede tener
    public static string Normalizar(IEnumerable<string>? paginas, string rol)
    {
        var validas = PermitidasPara(rol);
        var pedidas = (paginas ?? []).Select(p => (p ?? string.Empty).Trim().ToUpperInvariant()).ToHashSet();
        return string.Join(',', validas.Where(pedidas.Contains));
    }
}
