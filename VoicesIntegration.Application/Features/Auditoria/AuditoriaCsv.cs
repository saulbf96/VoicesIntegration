using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using VoicesIntegration.Application.Abstractions.Auditoria;

namespace VoicesIntegration.Application.Features.Auditoria;

// Exportar la auditoría a CSV (Excel en español: separador ";" y UTF-8 con BOM).
// Usa la misma consulta paginada (SP 46) que la pantalla: nada de SQL nuevo.
public static class AuditoriaCsv
{
    public const int MaxFilas = 50_000;
    private const int TamanoPagina = 100;   // el máximo que acepta el SP 46

    public static readonly string[] Columnas =
        ["Id", "Fecha", "Usuario", "Uso de root", "Acción", "Resultado", "Sobre qué", "Detalle", "IP", "Equipo", "Navegador"];

    public static string Encabezado() => string.Join(';', Columnas.Select(Campo));

    public static string Fila(RegistroAuditoria r) => string.Join(';', new[]
    {
        r.IdAuditoria.ToString(CultureInfo.InvariantCulture),
        r.Fecha.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        r.Usuario,
        EsRoot(r.Usuario) ? "Sí" : "",
        r.Accion, r.Resultado, r.Objetivo, r.Detalle, r.Ip, r.Equipo, r.Navegador,
    }.Select(Campo));

    public static bool EsRoot(string? usuario) => string.Equals(usuario, "root", StringComparison.OrdinalIgnoreCase);

    // Comillas si hace falta y sin fórmulas: un texto que empieza con = + - @ (o tab / retorno) se antepone con ' para que Excel no lo ejecute
    public static string Campo(string? valor)
    {
        if (string.IsNullOrEmpty(valor)) return string.Empty;
        var v = valor;
        if (v[0] is '=' or '+' or '-' or '@' or '\t' or '\r') v = "'" + v;
        return v.IndexOfAny([';', '"', '\n', '\r', ',']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }

    // Recorre todas las páginas del filtro (más nuevas primero). Si mientras tanto entran registros nuevos,
    // las páginas se recorren un lugar: los repetidos se saltan por Id y no se pierde ninguno.
    public static async IAsyncEnumerable<RegistroAuditoria> LeerTodoAsync(IAuditoria auditoria, FiltroAuditoria filtro,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var vistos = new HashSet<long>();
        for (var page = 1; vistos.Count < MaxFilas; page++)
        {
            var p = await auditoria.ConsultarAsync(filtro with { Page = page, Size = TamanoPagina }, ct);
            foreach (var r in p.Items)
            {
                if (!vistos.Add(r.IdAuditoria)) continue;
                yield return r;
                if (vistos.Count >= MaxFilas) yield break;
            }
            if (p.Items.Count < TamanoPagina) yield break;
        }
    }

    public static readonly Encoding Utf8ConBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
}
