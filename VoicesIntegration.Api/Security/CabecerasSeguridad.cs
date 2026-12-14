using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;

namespace VoicesIntegration.Api.Security;

// Cabeceras que pide OWASP en TODAS las respuestas, la pagina (Angular) con CSP de nonce y la revision anti-CSRF.
public static class CabecerasSeguridad
{
    public const string MarcaNonce = "__CSP_NONCE__";

    // Para todo lo que no es la pagina (JSON, archivos): no se puede ejecutar ni incrustar nada
    private const string CspApi = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";

    public static IApplicationBuilder UseCabecerasSeguridad(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        ctx.Response.OnStarting(() =>
        {
            var h = ctx.Response.Headers;
            h.Remove("Server");
            h.Remove("X-Powered-By");
            h.XContentTypeOptions = "nosniff";
            h.XFrameOptions = "DENY";
            h["Referrer-Policy"] = "no-referrer";
            h["Permissions-Policy"] = "accelerometer=(), camera=(), geolocation=(), gyroscope=(), magnetometer=(), microphone=(), payment=(), usb=(), interest-cohort=()";
            h["Cross-Origin-Opener-Policy"] = "same-origin";
            h["Cross-Origin-Resource-Policy"] = "same-origin";
            h["Cross-Origin-Embedder-Policy"] = "require-corp";
            h["X-Permitted-Cross-Domain-Policies"] = "none";
            if (!h.ContainsKey("Content-Security-Policy"))
                h.ContentSecurityPolicy = CspApi;

            var path = ctx.Request.Path;
            if (path.StartsWithSegments("/api") || path.StartsWithSegments("/health") || path.StartsWithSegments("/webhooks")
                || ctx.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true)
            {
                h.CacheControl = "no-store, max-age=0";
                h.Pragma = "no-cache";
            }
            return Task.CompletedTask;
        });
        await next();
    });

    // POST/PUT/PATCH/DELETE a /api con sesion de navegador: deben traer el token anti-CSRF.
    // Las llamadas con X-Api-Key (sistemas) y los webhooks no usan cookies, no aplica.
    public static IApplicationBuilder UseValidacionCsrf(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var req = ctx.Request;
        if (!HttpMethods.IsGet(req.Method) && !HttpMethods.IsHead(req.Method) && !HttpMethods.IsOptions(req.Method)
            && req.Path.StartsWithSegments("/api") && !req.Headers.ContainsKey(SecurityEndpointExtensions.ApiKeyHeader))
        {
            var valido = false;
            if (req.Headers.ContainsKey(AutenticacionVoices.HeaderCsrf))
            {
                try
                {
                    await ctx.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(ctx);
                    valido = true;
                }
                catch (AntiforgeryValidationException) { }
            }
            if (!valido)
            {
                await Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Token de seguridad inválido",
                    detail: "La página se quedó abierta mucho tiempo o la sesión cambió. Recarga la página.").ExecuteAsync(ctx);
                return;
            }
        }
        await next();
    });

    // Rutas de la pantalla Angular (/login, /recuperar, /usuarios, ...): index.html con un nonce nuevo en cada peticion
    public static void MapPantalla(this WebApplication app)
    {
        string? cache = null;
        // Direcciones de la pantalla vieja (favoritos / accesos directos): a la nueva
        app.MapGet("/recuperar/index.html", () => Results.Redirect("/recuperar", permanent: true)).AllowAnonymous();
        app.MapGet("/recuperar/mantenimiento.html", () => Results.Redirect("/mantenimiento", permanent: true)).AllowAnonymous();
        app.MapFallback(async (HttpContext ctx, IWebHostEnvironment env) =>
        {
            var path = ctx.Request.Path;
            if (path.StartsWithSegments("/api") || path.StartsWithSegments("/webhooks") || path.StartsWithSegments("/health")
                || !(HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method)) || Path.HasExtension(path.Value))
                return Results.NotFound();

            var html = cache;
            if (html is null)
            {
                var archivo = env.WebRootFileProvider.GetFileInfo("index.html");
                if (!archivo.Exists)
                    return Results.Problem(statusCode: 503, title: "Pantalla no instalada", detail: "Falta compilar el front (npm run build en VoicesIntegration.Web).");
                await using var s = archivo.CreateReadStream();
                using var sr = new StreamReader(s);
                html = await sr.ReadToEndAsync();
                if (!env.IsDevelopment()) cache = html;
            }

            var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));
            var https = ctx.Request.IsHttps ? "; upgrade-insecure-requests" : "";
            ctx.Response.Headers.ContentSecurityPolicy =
                $"default-src 'self'; script-src 'self' 'nonce-{nonce}'; style-src 'self' 'nonce-{nonce}'; img-src 'self' data:; " +
                $"font-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'; manifest-src 'self'{https}";
            return Results.Content(html.Replace(MarcaNonce, nonce, StringComparison.Ordinal), "text/html; charset=utf-8");
        });
    }
}
