using System.Globalization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using VoicesIntegration.Api.Security;
using VoicesIntegration.Application.Abstractions.Auditoria;
using VoicesIntegration.Application.Abstractions.Inbox;
using VoicesIntegration.Application.Abstractions.Recovery;
using VoicesIntegration.Application.Features.Recovery;
using VoicesIntegration.Infrastructure.Recovery;
using VoicesIntegration.Domain.Auditoria;

namespace VoicesIntegration.Api.Endpoints;

// Recuperacion desde el reporte de Voices (pantalla /recuperar/)
public static class RecoveryEndpoints
{
    private static readonly string[] Allowed = [".csv", ".zip"];

    // En mantenimiento solo root sube o inserta (antes de leer el archivo). Detener/cancelar si se permite.
    private static readonly Func<EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> SinMantenimiento =
        MantenimientoVoices.SoloRootEnMantenimiento;

    public static IEndpointRouteBuilder MapRecoveryEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/recuperacion").WithTags("Recuperación").RequireAuthorization(AutenticacionVoices.Consulta);

        g.MapPost("/", UploadAsync).DisableAntiforgery().AddEndpointFilter(SinMantenimiento).RequireAuthorization(AutenticacionVoices.Operador);
        g.MapGet("/", async (IRecoveryRepository repo, CancellationToken ct) => Results.Ok(await repo.ListAsync(ct)));
        // Para root no cuenta (el sigue trabajando); la pantalla le avisa aparte que esta prendido
        // Task<IResult> explicito: con solo (HttpContext) .NET lo toma como RequestDelegate y tira la respuesta (200 vacio)
        g.MapGet("/mantenimiento", async Task<IResult> (HttpContext ctx) =>
            await MantenimientoVoices.EstadoAsync(ctx) is { Activo: true } m && !ctx.User.EsRoot()
                ? Results.Ok(new { activo = true, mensaje = m.Mensaje })
                : Results.Ok(new { activo = false, mensaje = (string?)null }));
        g.MapGet("/{id:guid}", async (Guid id, IRecoveryRepository repo, CancellationToken ct) =>
            await repo.GetAsync(id, ct) is { } job ? Results.Ok(job) : Results.NotFound());

        g.MapPost("/{id:guid}/insertar", async (Guid id, IRecoveryRepository repo, RecoveryQueue queue, IWebhookInbox inbox,
            TimeProvider time, HttpContext ctx, IAuditoria auditoria, CancellationToken ct) =>
        {
            var job = await repo.GetAsync(id, ct);
            if (job is null) return Results.NotFound();
            if (job.Estado is not (RecoveryStates.Revisado or RecoveryStates.Error or RecoveryStates.Detenido) || job.Faltantes is null)
                return Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "No se puede insertar",
                    detail: $"La recuperación está en estado {job.Estado}.");
            if (RecoveryDayRule.WhyNot(job, inbox.GetStatus(), time.GetUtcNow()) is { } motivo)
                return Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "No se puede insertar todavía", detail: motivo);
            await repo.UpdateAsync(id, RecoveryStates.PorInsertar, null, "En cola para insertar...", ct);
            await queue.EnqueueAsync(new RecoveryWork(id, true, null));
            await auditoria.RegistrarAsync(new(ctx.Actor(), AccionesAuditoria.RecuperacionInsertar, ResultadosAuditoria.Ok, id.ToString(),
                $"{job.Canal} · {job.Archivo} · faltantes {job.Faltantes:N0}"), ct);
            return Results.Accepted($"/api/recuperacion/{id}", new { jobId = id });
        }).AddEndpointFilter(SinMantenimiento).RequireAuthorization(AutenticacionVoices.Operador);

        g.MapGet("/historial", HistoryAsync);

        // Insertando o en cola: se DETIENE (sigue con "Insertar faltantes"). Revisado/detenido/error: se descarta.
        // Lo ya insertado siempre se queda.
        g.MapPost("/{id:guid}/cancelar", async (Guid id, IRecoveryRepository repo, RecoveryCancellations running,
            IOptions<RecoveryOptions> o, HttpContext ctx, IAuditoria auditoria, CancellationToken ct) =>
        {
            var job = await repo.GetAsync(id, ct);
            if (job is null) return Results.NotFound();
            if (job.Estado is RecoveryStates.Terminado or RecoveryStates.Cancelado)
                return Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "No se puede cancelar", detail: $"Estado {job.Estado}.");

            var detener = job.Estado is RecoveryStates.PorInsertar or RecoveryStates.Insertando;
            await auditoria.RegistrarAsync(new(ctx.Actor(), detener ? AccionesAuditoria.RecuperacionDetenida : AccionesAuditoria.RecuperacionCancelada,
                ResultadosAuditoria.Ok, id.ToString(), $"{job.Canal} · {job.Archivo} · estaba {job.Estado} · insertadas {job.Insertadas ?? 0:N0}"), ct);

            if (running.Cancel(id))
                return Results.Accepted($"/api/recuperacion/{id}", job);
            if (detener)
            {
                await repo.UpdateAsync(id, RecoveryStates.Detenido, null, Application.Features.Recovery.RecoveryService.MensajeDetenido(job), ct);
                return Results.Ok(await repo.GetAsync(id, ct));
            }
            await repo.CancelAsync(id, ct);
            foreach (var f in Directory.EnumerateFiles(o.Value.Path, id.ToString("N") + ".*"))
                Application.Features.Recovery.RecoveryService.TryDelete(f);
            return Results.Ok(await repo.GetAsync(id, ct));
        }).RequireAuthorization(AutenticacionVoices.Operador);

        return app;
    }

    private static readonly int[] PageSizes = [5, 10, 20, 50];

    // dia = un solo día de carga (como antes); desde/hasta = rango de días de carga
    private static async Task<IResult> HistoryAsync(string? dia, string? desde, string? hasta, string? tipo, string? q, string? estado, int? page, int? size,
        IRecoveryRepository repo, CancellationToken ct)
    {
        if (!Dia(desde ?? dia, out var d) || !Dia(hasta, out var h))
            return Results.Problem(statusCode: 400, title: "Día inválido", detail: "Usa el formato AAAA-MM-DD.");
        if (d is { } a && h is { } b && b < a) (d, h) = (h, d);

        string? canal;
        switch (tipo?.Trim().ToLowerInvariant())
        {
            case null or "" or "all": canal = null; break;
            case "blaster": canal = RecoveryChannels.Blaster; break;
            case "sms": canal = RecoveryChannels.Sms; break;
            default: return Results.Problem(statusCode: 400, title: "Tipo inválido", detail: "El tipo debe ser all, blaster o sms.");
        }

        // all | proceso (subido, leyendo, en cola, insertando) | revisado | detenido | terminado | error | cancelado
        string? filtroEstado;
        switch (estado?.Trim().ToLowerInvariant())
        {
            case null or "" or "all": filtroEstado = null; break;
            case "proceso": filtroEstado = "EN_PROCESO"; break;
            case "revisado": filtroEstado = RecoveryStates.Revisado; break;
            case "detenido": filtroEstado = RecoveryStates.Detenido; break;
            case "terminado": filtroEstado = RecoveryStates.Terminado; break;
            case "error": filtroEstado = RecoveryStates.Error; break;
            case "cancelado": filtroEstado = RecoveryStates.Cancelado; break;
            default: return Results.Problem(statusCode: 400, title: "Estado inválido", detail: "Usa all, proceso, revisado, detenido, terminado, error o cancelado.");
        }

        var p = Math.Max(1, page ?? 1);
        var s = size is { } v && PageSizes.Contains(v) ? v : 10;
        var r = await repo.HistoryAsync(d, h, canal, string.IsNullOrWhiteSpace(q) ? null : q.Trim(), filtroEstado, p, s, ct);
        return Results.Ok(new { total = r.Total, items = r.Items });
    }

    private static bool Dia(string? s, out DateOnly? dia)
    {
        dia = null;
        if (string.IsNullOrWhiteSpace(s)) return true;
        if (!DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var x)) return false;
        dia = x;
        return true;
    }

    // El archivo se guarda directo a disco, puede pesar varios GB
    private static async Task<IResult> UploadAsync(HttpContext ctx, IRecoveryRepository repo, RecoveryQueue queue,
        IOptions<RecoveryOptions> options, ILoggerFactory logs, IAuditoria auditoria, CancellationToken ct)
    {
        var o = options.Value;
        var max = (long)o.MaxFileGb * 1024 * 1024 * 1024;

        var limit = ctx.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false }) limit.MaxRequestBodySize = max;

        if (!MediaTypeHeaderValue.TryParse(ctx.Request.ContentType, out var mediaType) || !mediaType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
            return Results.Problem(statusCode: 400, title: "Se esperaba un formulario con el archivo (multipart/form-data).");

        var boundary = HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value;
        if (string.IsNullOrWhiteSpace(boundary))
            return Results.Problem(statusCode: 400, title: "Formulario inválido.");

        Directory.CreateDirectory(o.Path);
        var reader = new MultipartReader(boundary, ctx.Request.Body);
        // Quien sube es el usuario de la sesion (o API_KEY); ya no se confia en un campo del formulario
        string? user = ctx.User.Identity?.Name, fileName = null, savedPath = null;
        string canal = RecoveryChannels.Blaster;
        long size = 0;
        var jobId = Guid.NewGuid();

        try
        {
            MultipartSection? section;
            while ((section = await reader.ReadNextSectionAsync(ct)) is not null)
            {
                if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var cd)) continue;

                if (cd.IsFormDisposition() && cd.Name.Value == "canal")
                {
                    using var sr = new StreamReader(section.Body);
                    canal = (await sr.ReadToEndAsync(ct)).Trim().ToUpperInvariant();
                    if (!RecoveryChannels.IsValid(canal))
                        return Results.Problem(statusCode: 400, title: "Tipo inválido", detail: "El tipo debe ser BLASTER o SMS.");
                }
                else if (cd.IsFileDisposition())
                {
                    fileName = Path.GetFileName(cd.FileName.Value ?? cd.FileNameStar.Value ?? "reporte.csv");
                    var ext = Path.GetExtension(fileName).ToLowerInvariant();
                    if (!Allowed.Contains(ext))
                        return Results.Problem(statusCode: 400, title: "Archivo no permitido", detail: "Solo se aceptan .csv o .zip.");

                    savedPath = Path.Combine(o.Path, jobId.ToString("N") + ext);
                    await using var fs = new FileStream(savedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.Asynchronous);
                    await section.Body.CopyToAsync(fs, 1 << 20, ct);
                    size = fs.Length;
                }
            }

            if (savedPath is null || size == 0)
                return Results.Problem(statusCode: 400, title: "No llegó ningún archivo.");

            await repo.CreateAsync(jobId, fileName!, size, user, canal, ct);
            await queue.EnqueueAsync(new RecoveryWork(jobId, false, savedPath));
            logs.CreateLogger("Recuperacion").LogInformation("Recuperación {JobId} ({Canal}): archivo {File} ({Mb} MB) por {Usuario}",
                jobId, canal, fileName, size / (1024 * 1024), user);
            await auditoria.RegistrarAsync(new(ctx.Actor(), AccionesAuditoria.RecuperacionSubida, ResultadosAuditoria.Ok, jobId.ToString(),
                $"{canal} · {fileName} · {size / 1048576.0:N1} MB"), ct);
            return Results.Accepted($"/api/recuperacion/{jobId}", new { jobId });
        }
        catch
        {
            if (savedPath is not null && File.Exists(savedPath)) File.Delete(savedPath);
            throw;
        }
    }
}
