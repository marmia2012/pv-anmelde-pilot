using Microsoft.Extensions.Logging;
using PvAutopilot.Sources.HubSpot.Api;

namespace PvAutopilot.Sources.HubSpot;

/// <summary>
/// Liest den verknüpften Kontakt eines Objekts nach der gemeinsamen Regel „genau einer“ (Datenkarte:
/// <see cref="HubSpotCrmProjectSource"/>, MaStR-Login: <see cref="HubSpotMastrCredentialStore"/>):
/// <c>GET crm/v4/objects/{type}/{id}/associations/contacts</c> → bei genau einem Kontakt
/// <c>GET crm/v3/objects/contacts/{id}?properties=…</c>. Sind mehrere Kontakte verknüpft und ist ein
/// <paramref name="associationLabel"/> konfiguriert (<see cref="HubSpotOptions.ContactAssociationLabel"/>), gilt der eine
/// Kontakt, dessen Verknüpfungslabel (ohne Groß-/Kleinschreibung) passt; null oder mehr als ein Treffer ist
/// <see cref="ContactAmbiguous"/>. Kein, mehrere oder ein nicht gefundener Kontakt sind fachlich
/// (<see cref="HubSpotContactReadResult.Problem"/>); 401/403/5xx werfen <see cref="HttpRequestException"/> (technisch).
/// </summary>
/// <remarks>
/// Loggt mit dem Logger des Aufrufers (gleiche Kategorie und Texte wie vor dem Auszug); nur Objekt-/Kontakt-ID und Anzahlen,
/// nie Werte.
/// </remarks>
public sealed class HubSpotContactReader(HubSpotApiClient api, ILogger logger, string? associationLabel = null)
{
    public const string ContactMissing = "HubSpot: kein Kontakt am Vorgang verknüpft (Kundendaten fehlen)";
    public const string ContactNotFound = "HubSpot: verknüpfter Kontakt nicht gefunden";
    public static string ContactAmbiguous(int count) =>
        $"HubSpot: mehrere Kontakte am Vorgang ({count}), Kunde unklar – genau einen Kontakt verknüpfen";
    public static string ContactAmbiguousByLabel(int count, string label) =>
        $"HubSpot: mehrere Kontakte am Vorgang, davon {count} mit dem Label '{label}' – Kunde unklar, genau einen Kontakt mit diesem Label verknüpfen";

    private readonly string? _label = string.IsNullOrWhiteSpace(associationLabel) ? null : associationLabel.Trim();

    public async Task<HubSpotContactReadResult> ReadAsync(
        string objectTypeId, string dealId, IReadOnlyList<string> properties, CancellationToken ct)
    {
        var linked = await api.GetAssociationsAsync(objectTypeId, dealId, HubSpotOptions.ContactObjectType, ct);
        if (linked.Count == 0)
        {
            logger.LogWarning("HubSpot-Deal {DealId}: kein Kontakt verknüpft ({ContactCount})", dealId, linked.Count);
            return new HubSpotContactReadResult(null, ContactMissing, linked.Count);
        }

        var chosen = linked[0];
        if (linked.Count > 1)
        {
            if (_label is null)
            {
                logger.LogWarning("HubSpot-Deal {DealId}: mehrere Kontakte verknüpft ({ContactCount})", dealId, linked.Count);
                return new HubSpotContactReadResult(null, ContactAmbiguous(linked.Count), linked.Count);
            }

            var matches = linked
                .Where(c => c.Labels.Any(l => string.Equals(l, _label, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (matches.Count != 1)
            {
                logger.LogWarning("HubSpot-Deal {DealId}: {ContactCount} Kontakte verknüpft, {MatchCount} mit dem konfigurierten Label",
                    dealId, linked.Count, matches.Count);
                return new HubSpotContactReadResult(null, ContactAmbiguousByLabel(matches.Count, _label), linked.Count);
            }
            chosen = matches[0];
        }

        var contact = await api.GetObjectAsync(HubSpotOptions.ContactObjectType, chosen.Id, properties, ct);
        if (contact is null)
        {
            logger.LogWarning("HubSpot-Deal {DealId}: verknüpfter Kontakt {ContactId} nicht gefunden", dealId, chosen.Id);
            return new HubSpotContactReadResult(null, ContactNotFound, linked.Count);
        }

        logger.LogInformation("HubSpot-Deal {DealId}: Kontakt {ContactId} gelesen ({PropertyCount} Properties)",
            dealId, chosen.Id, properties.Count);
        return new HubSpotContactReadResult(contact, null, linked.Count);
    }
}

/// <param name="Contact">Der Kontakt; <c>null</c> bei <paramref name="Problem"/>.</param>
/// <param name="Problem">Fachliches Problem ohne personenbezogene Daten; <c>null</c>, wenn genau ein Kontakt gelesen wurde.</param>
/// <param name="ContactCount">Anzahl verknüpfter Kontakte.</param>
public sealed record HubSpotContactReadResult(HubSpotObject? Contact, string? Problem, int ContactCount);

/// <summary>
/// Liest den mit dem Arbeitsobjekt (z. B. Projekt) verknüpften Deal für die Schlüssel in
/// <see cref="HubSpotOptions.DealProperties"/>: <c>GET crm/v4/objects/{type}/{id}/associations/deals</c> → bei genau einem
/// Deal <c>GET crm/v3/objects/deals/{id}?properties=…</c>. Kein oder mehrere Deals sind fachlich
/// (<see cref="DealMissing"/>, <see cref="DealAmbiguous"/>); 401/403/5xx werfen <see cref="HttpRequestException"/> (technisch).
/// </summary>
/// <remarks>Loggt nur Objekt-/Deal-ID und Anzahlen, nie Werte.</remarks>
public sealed class HubSpotLinkedDealReader(HubSpotApiClient api, ILogger logger)
{
    public const string DealMissing = "HubSpot: kein Deal am Vorgang verknüpft (Werte aus HubSpot:DealProperties fehlen)";
    public const string DealNotFound = "HubSpot: verknüpfter Deal nicht gefunden";
    public static string DealAmbiguous(int count) =>
        $"HubSpot: mehrere Deals am Vorgang verknüpft ({count}), Deal unklar – genau einen Deal verknüpfen";

    public async Task<HubSpotDealReadResult> ReadAsync(
        string objectTypeId, string objectId, IReadOnlyList<string> properties, CancellationToken ct)
    {
        var ids = await api.GetAssociatedIdsAsync(objectTypeId, objectId, HubSpotOptions.DealObjectType, ct);
        if (ids.Count == 0)
        {
            logger.LogWarning("HubSpot-Objekt {ObjectId}: kein Deal verknüpft ({DealCount})", objectId, ids.Count);
            return new HubSpotDealReadResult(null, DealMissing, ids.Count);
        }
        if (ids.Count > 1)
        {
            logger.LogWarning("HubSpot-Objekt {ObjectId}: mehrere Deals verknüpft ({DealCount})", objectId, ids.Count);
            return new HubSpotDealReadResult(null, DealAmbiguous(ids.Count), ids.Count);
        }

        var deal = await api.GetObjectAsync(HubSpotOptions.DealObjectType, ids[0], properties, ct);
        if (deal is null)
        {
            logger.LogWarning("HubSpot-Objekt {ObjectId}: verknüpfter Deal {LinkedDealId} nicht gefunden", objectId, ids[0]);
            return new HubSpotDealReadResult(null, DealNotFound, ids.Count);
        }

        logger.LogInformation("HubSpot-Objekt {ObjectId}: Deal {LinkedDealId} gelesen ({PropertyCount} Properties)",
            objectId, ids[0], properties.Count);
        return new HubSpotDealReadResult(deal, null, ids.Count);
    }
}

/// <param name="Deal">Der verknüpfte Deal; <c>null</c> bei <paramref name="Problem"/>.</param>
/// <param name="Problem">Fachliches Problem ohne personenbezogene Daten; <c>null</c>, wenn genau ein Deal gelesen wurde.</param>
/// <param name="DealCount">Anzahl verknüpfter Deals.</param>
public sealed record HubSpotDealReadResult(HubSpotObject? Deal, string? Problem, int DealCount);
