using System.Text.Json;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.Orders;
using PvAutopilot.Sources.Reonic;
using PvAutopilot.Sources.Reonic.Webhooks;

namespace PvAutopilot.Host.Endpoints;

/// <summary>
/// <c>POST /webhooks/reonic</c>: Reonic meldet Ereignisse. Ausgewertet werden <c>residentialOffer_signed</c>
/// (→ Job „Auftragsübernahme“), <c>residentialOffer_signatureWithdrawn</c> (→ Job, der eine Aufgabe am Deal anlegt) und
/// <c>project_kanbanColumnChanged</c> eines Wohnprojekts in die Spalte
/// <c>Reonic:DetailplanungFertigColumnId</c> (→ Job „Angebotslinks“, Dedupe über <c>X-Reonic-Event-Id</c> im Job).
/// Signatur ungültig oder Secret leer → 401, ungültiges JSON → 400, sonst sofort 200.
/// Geloggt werden nur Event-Typ, Event-ID, Projekt-ID, Signatur-ID und Spalten-ID, nie der Body.
/// </summary>
public static class ReonicWebhookEndpoints
{
    public const string Path = "/webhooks/reonic";
    public const string LoggerName = "PvAutopilot.Host.Endpoints.ReonicWebhook";

    public static void MapReonicWebhooks(this IEndpointRouteBuilder app)
    {
        // Feature optional: ohne Secret kein Startabbruch, nur einmal Warning.
        if (!app.ServiceProvider.GetRequiredService<ReonicWebhookValidator>().IsEnabled)
            app.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(LoggerName)
                .LogWarning("Reonic-Webhook deaktiviert: Reonic__WebhookSecret ist nicht gesetzt, {WebhookPath} lehnt alles mit 401 ab", Path);

        app.MapPost(Path, (HttpRequest request, ReonicWebhookValidator validator, IOrderTransferScheduler scheduler,
                ILoggerFactory loggers, CancellationToken ct) =>
            ReceiveAsync(request, validator, scheduler, loggers.CreateLogger(LoggerName), ct,
                request.HttpContext.RequestServices.GetService<IOfferLinksScheduler>(),
                request.HttpContext.RequestServices.GetService<IOptions<ReonicOptions>>()?.Value.DetailplanungFertigColumnId));
    }

    /// <summary>Obergrenze für den Webhook-Body; Reonic-Ereignisse sind wenige hundert Bytes.</summary>
    public const int MaxBodyBytes = 256 * 1024;

    /// <summary>
    /// Ohne Secret oder ohne Signatur-/Zeitstempel-Header 401, ohne den Body zu lesen. Body größer als
    /// <see cref="MaxBodyBytes"/> → 413. Sonst <see cref="Handle"/>.
    /// </summary>
    /// <param name="offerLinks">Job „Angebotslinks“; <c>null</c> = Kanban-Ereignisse werden ignoriert.</param>
    /// <param name="detailplanungFertigColumnId"><c>Reonic:DetailplanungFertigColumnId</c>; leer = Kanban-Ereignisse werden ignoriert.</param>
    public static async Task<IResult> ReceiveAsync(HttpRequest request, ReonicWebhookValidator validator,
        IOrderTransferScheduler scheduler, ILogger logger, CancellationToken ct,
        IOfferLinksScheduler? offerLinks = null, string? detailplanungFertigColumnId = null)
    {
        var eventId = request.Headers[ReonicWebhookValidator.EventIdHeader].ToString();
        if (!validator.IsEnabled
            || string.IsNullOrEmpty(request.Headers[ReonicWebhookValidator.SignatureHeader])
            || string.IsNullOrEmpty(request.Headers[ReonicWebhookValidator.TimestampHeader]))
        {
            logger.LogWarning("Reonic-Webhook {ReonicEventId} abgelehnt: Webhook deaktiviert oder Signatur-/Zeitstempel-Header fehlt", eventId);
            return Results.Unauthorized();
        }

        if (request.ContentLength is > MaxBodyBytes)
        {
            logger.LogWarning("Reonic-Webhook {ReonicEventId} abgelehnt: Body größer als {MaxBodyBytes} Bytes", eventId, MaxBodyBytes);
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        var body = await ReadLimitedAsync(request.Body, MaxBodyBytes, ct);
        if (body is null)
        {
            logger.LogWarning("Reonic-Webhook {ReonicEventId} abgelehnt: Body größer als {MaxBodyBytes} Bytes", eventId, MaxBodyBytes);
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        return Handle(body, request.Headers, validator, scheduler, logger, offerLinks, detailplanungFertigColumnId);
    }

    /// <returns>Inhalt; <c>null</c>, wenn der Stream mehr als <paramref name="maxBytes"/> liefert (ohne Content-Length, chunked).</returns>
    private static async Task<byte[]?> ReadLimitedAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > maxBytes)
                return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    /// <summary>
    /// <c>project_kanbanColumnChanged</c>: nur Wohnprojekte (<c>projectType = residential</c>) mit <c>newKanbanColumnId</c> =
    /// <paramref name="detailplanungFertigColumnId"/> → Job „Angebotslinks“ (mit Event-ID zum Dedupe). Ohne <c>projectId</c> 400,
    /// alles andere 200 ohne Job.
    /// </summary>
    private static IResult KanbanColumnChanged(ReonicWebhookEvent evt, string eventId, IOfferLinksScheduler? offerLinks,
        string? detailplanungFertigColumnId, ILogger logger)
    {
        if (!string.Equals(evt.ProjectType, ReonicWebhookParser.ResidentialProjectType, StringComparison.OrdinalIgnoreCase))
        {
            logger.LogDebug("Reonic-Webhook {ReonicEventType} {ReonicEventId} ignoriert: Projekttyp {ReonicProjectType}", evt.Type, eventId, evt.ProjectType);
            return Results.Ok();
        }
        if (evt.ProjectId is null)
        {
            logger.LogWarning("Reonic-Webhook {ReonicEventType} {ReonicEventId} abgelehnt: projectId fehlt", evt.Type, eventId);
            return Results.BadRequest();
        }

        var column = detailplanungFertigColumnId?.Trim();
        if (offerLinks is null || string.IsNullOrEmpty(column)
            || !string.Equals(evt.NewKanbanColumnId, column, StringComparison.OrdinalIgnoreCase))
        {
            logger.LogDebug("Reonic-Webhook {ReonicEventType} {ReonicEventId} für Projekt {ReonicProjectId} ignoriert: Spalte {ReonicColumnId} ist nicht „Detailplanung fertig“",
                evt.Type, eventId, evt.ProjectId, evt.NewKanbanColumnId);
            return Results.Ok();
        }

        offerLinks.Enqueue(evt.ProjectId, string.IsNullOrWhiteSpace(eventId) ? null : eventId.Trim());
        logger.LogInformation("Reonic-Webhook {ReonicEventType} {ReonicEventId}: Angebotslinks für Projekt {ReonicProjectId} eingeplant (Spalte {ReonicColumnId})",
            evt.Type, eventId, evt.ProjectId, evt.NewKanbanColumnId);
        return Results.Ok();
    }

    /// <summary>Verarbeitung ohne HTTP-Pipeline (für Tests): Rohbody und Header rein, Ergebnis raus.</summary>
    /// <param name="offerLinks">Job „Angebotslinks“; <c>null</c> = Kanban-Ereignisse werden ignoriert.</param>
    /// <param name="detailplanungFertigColumnId"><c>Reonic:DetailplanungFertigColumnId</c>; leer = Kanban-Ereignisse werden ignoriert.</param>
    public static IResult Handle(byte[] body, IHeaderDictionary headers, ReonicWebhookValidator validator,
        IOrderTransferScheduler scheduler, ILogger logger, IOfferLinksScheduler? offerLinks = null, string? detailplanungFertigColumnId = null)
    {
        var eventId = headers[ReonicWebhookValidator.EventIdHeader].ToString();
        if (!validator.IsValid(body, headers[ReonicWebhookValidator.SignatureHeader], headers[ReonicWebhookValidator.TimestampHeader]))
        {
            logger.LogWarning("Reonic-Webhook {ReonicEventId} abgelehnt: Signatur oder Zeitstempel ungültig bzw. Webhook deaktiviert", eventId);
            return Results.Unauthorized();
        }

        ReonicWebhookEvent evt;
        try
        {
            evt = ReonicWebhookParser.Parse(body, headers[ReonicWebhookValidator.EventHeader]);
        }
        catch (JsonException)
        {
            logger.LogWarning("Reonic-Webhook {ReonicEventId} abgelehnt: kein gültiges JSON", eventId);
            return Results.BadRequest();
        }

        switch (evt.Type)
        {
            case ReonicWebhookParser.OfferSigned:
                if (evt.ProjectId is null || evt.SignatureRequestId is null)
                {
                    logger.LogWarning("Reonic-Webhook {ReonicEventType} {ReonicEventId} abgelehnt: projectId oder signatureRequestId fehlt",
                        evt.Type, eventId);
                    return Results.BadRequest();
                }
                scheduler.Enqueue(evt.ProjectId, evt.SignatureRequestId);
                logger.LogInformation("Reonic-Webhook {ReonicEventType} {ReonicEventId}: Auftragsübernahme für Projekt {ReonicProjectId}, Signatur {SignatureRequestId} eingeplant",
                    evt.Type, eventId, evt.ProjectId, evt.SignatureRequestId);
                return Results.Ok();

            case ReonicWebhookParser.SignatureWithdrawn:
                if (evt.ProjectId is null || evt.SignatureRequestId is null)
                {
                    logger.LogWarning("Reonic-Webhook {ReonicEventType} {ReonicEventId} abgelehnt: projectId oder signatureRequestId fehlt",
                        evt.Type, eventId);
                    return Results.BadRequest();
                }
                // Kein automatisches Zurücksetzen: nur eine Aufgabe am Deal (idempotent je Signatur).
                scheduler.EnqueueSignatureWithdrawn(evt.ProjectId, evt.SignatureRequestId);
                logger.LogInformation("Reonic-Webhook {ReonicEventType} {ReonicEventId}: Aufgabe zur zurückgezogenen Unterschrift für Projekt {ReonicProjectId}, Signatur {SignatureRequestId} eingeplant",
                    evt.Type, eventId, evt.ProjectId, evt.SignatureRequestId);
                return Results.Ok();

            case ReonicWebhookParser.KanbanColumnChanged:
                return KanbanColumnChanged(evt, eventId, offerLinks, detailplanungFertigColumnId, logger);

            default:
                logger.LogDebug("Reonic-Webhook {ReonicEventType} {ReonicEventId} ignoriert", evt.Type, eventId);
                return Results.Ok();
        }
    }
}
