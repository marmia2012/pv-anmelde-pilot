using Microsoft.Extensions.Logging;
using PvAutopilot.Core.Notifications;

namespace PvAutopilot.Core.Orders;

/// <summary>
/// Schreibt die Angebotslinks eines Planungsprojekts an den CRM-Deal, sobald das Projekt die Spalte „Detailplanung fertig“
/// erreicht (docs/konzept/reonic-hubspot-auftrag.md, Abschnitt „Angebotslinks“): extern (Web-Ansicht für den Kunden, aus einer
/// URL-Vorlage) und intern (Link in die Planungssoftware). Eigener Ablauf außerhalb der Anmelde-State-Machine.
/// </summary>
/// <remarks>
/// Idempotent: der Sink schreibt nur geänderte Werte. Ohne Projekt bzw. Deal-Verknüpfung einmal Alarm an den Betreiber
/// (<see cref="ICrmWriteLedger"/>). Technische Fehler werfen weiter; der Job wiederholt. Die Links erscheinen nie im Log.
/// </remarks>
public sealed class OfferLinksService(
    IOfferLinkSource source,
    ICrmOrderSink sink,
    IOperatorAlert alert,
    ICrmWriteLedger ledger,
    ILogger<OfferLinksService> logger)
{
    public static string NotFoundAlertKey(string projectId) => $"alert:offer-links:{projectId}:not-found";
    public static string NoDealAlertKey(string projectId) => $"alert:offer-links:{projectId}:no-deal";
    public static string DealNotFoundAlertKey(string projectId) => $"alert:offer-links:{projectId}:deal-not-found";

    /// <summary>Einmal je Instanz: der Zugriff auf den internen Link fehlt (Scope), nicht je Projekt.</summary>
    public const string InternalLinkDeniedAlertKey = "alert:offer-links:internal-denied";

    public async Task<OfferLinksOutcome> PublishAsync(string planningProjectId, CancellationToken ct)
    {
        // Ohne zugeordnete Link-Property gibt es nichts zu schreiben: Reonic gar nicht erst lesen.
        if (!sink.OfferLinksConfigured)
        {
            logger.LogDebug("Angebotslinks für Reonic-Projekt {ReonicProjectId} übersprungen: keine ReonicAngebot*-Property zugeordnet", planningProjectId);
            return OfferLinksOutcome.NotConfigured;
        }

        logger.LogInformation("Angebotslinks für Reonic-Projekt {ReonicProjectId} gestartet", planningProjectId);

        var links = await source.GetOfferLinksAsync(planningProjectId, ct);
        if (links is { InternalLinkDenied: true })
            await AlertOnceAsync(InternalLinkDeniedAlertKey,
                "Angebotslinks: interner Reonic-Link nicht lesbar (Zugriff verweigert)",
                $"GET /links für Reonic-Projekt {planningProjectId} lieferte 401/403. Der API-Key braucht den Scope links:read. "
                + "Bis dahin schreibt der Autopilot nur den externen Angebotslink. Dieser Alarm kommt einmal.", ct);
        if (links is null)
        {
            logger.LogWarning("Angebotslinks: Reonic-Projekt {ReonicProjectId} nicht gefunden", planningProjectId);
            await AlertOnceAsync(NotFoundAlertKey(planningProjectId),
                $"Angebotslinks: Reonic-Projekt {planningProjectId} nicht gefunden",
                $"Reonic meldete „Detailplanung fertig“ für Projekt {planningProjectId}, das Projekt ist aber nicht lesbar.", ct);
            return End(planningProjectId, null, OfferLinksOutcome.ProjectNotFound);
        }

        var dealId = string.IsNullOrWhiteSpace(links.CrmDealId) ? null : links.CrmDealId.Trim();
        if (dealId is null)
        {
            logger.LogWarning("Angebotslinks für Reonic-Projekt {ReonicProjectId}: keine HubSpot-Deal-ID am Projekt", planningProjectId);
            await AlertOnceAsync(NoDealAlertKey(planningProjectId),
                $"Angebotslinks: Reonic-Projekt {planningProjectId} ohne HubSpot-Deal",
                $"Am Reonic-Projekt {planningProjectId} ist kein HubSpot-Deal verknüpft (integrations.hubspotDealId). "
                + "Die Angebotslinks wurden nicht geschrieben; nach der Verknüpfung die Spalte „Detailplanung fertig“ erneut setzen.", ct);
            return End(planningProjectId, null, OfferLinksOutcome.NoDeal);
        }

        if (links.ExternalUrl is null && links.InternalUrl is null)
        {
            logger.LogWarning("Angebotslinks für Reonic-Projekt {ReonicProjectId}, Deal {DealId}: weder externer noch interner Link vorhanden", planningProjectId, dealId);
            return End(planningProjectId, dealId, OfferLinksOutcome.NoLinks);
        }

        var outcome = await sink.PublishOfferLinksAsync(dealId, links.ExternalUrl, links.InternalUrl, ct);
        if (outcome == OfferLinksOutcome.DealNotFound)
            await AlertOnceAsync(DealNotFoundAlertKey(planningProjectId),
                $"Angebotslinks: HubSpot-Deal {dealId} nicht gefunden",
                $"Das Reonic-Projekt {planningProjectId} verweist auf den HubSpot-Deal {dealId}, den es nicht gibt. Verknüpfung in Reonic prüfen.", ct);
        return End(planningProjectId, dealId, outcome, links);
    }

    private OfferLinksOutcome End(string planningProjectId, string? dealId, OfferLinksOutcome outcome, OfferLinks? links = null)
    {
        logger.LogInformation("Angebotslinks für Reonic-Projekt {ReonicProjectId} beendet: Deal {DealId}, {Outcome} (extern {HasExternal}, intern {HasInternal})",
            planningProjectId, dealId, outcome, links?.ExternalUrl is not null, links?.InternalUrl is not null);
        return outcome;
    }

    /// <summary>Alarm höchstens einmal je Schlüssel: Ledger prüfen → senden → festhalten.</summary>
    private async Task AlertOnceAsync(string key, string subject, string body, CancellationToken ct)
    {
        if (await ledger.FindAsync(key, ct) is not null)
        {
            logger.LogDebug("Alarm {WriteKey} schon gesendet", key);
            return;
        }
        await alert.SendAsync(subject, body, null, ct);
        await ledger.RecordAsync(key, "alert", CancellationToken.None);
    }
}
