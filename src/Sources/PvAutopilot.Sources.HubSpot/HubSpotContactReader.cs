using Microsoft.Extensions.Logging;
using PvAutopilot.Sources.HubSpot.Api;

namespace PvAutopilot.Sources.HubSpot;

/// <summary>
/// Liest den verknüpften Kontakt eines Deals nach der gemeinsamen Regel „genau einer“ (Datenkarte:
/// <see cref="HubSpotCrmProjectSource"/>, MaStR-Login: <see cref="HubSpotMastrCredentialStore"/>):
/// <c>GET crm/v4/objects/{type}/{id}/associations/contacts</c> → bei genau einem Kontakt
/// <c>GET crm/v3/objects/contacts/{id}?properties=…</c>. Kein, mehrere oder ein nicht gefundener Kontakt sind fachlich
/// (<see cref="HubSpotContactReadResult.Problem"/>); 401/403/5xx werfen <see cref="HttpRequestException"/> (technisch).
/// </summary>
/// <remarks>
/// Loggt mit dem Logger des Aufrufers (gleiche Kategorie und Texte wie vor dem Auszug); nur Deal-/Kontakt-ID und Anzahlen,
/// nie Werte.
/// </remarks>
public sealed class HubSpotContactReader(HubSpotApiClient api, ILogger logger)
{
    public const string ContactMissing = "HubSpot: kein Kontakt am Deal (Kundendaten fehlen)";
    public const string ContactNotFound = "HubSpot: verknüpfter Kontakt nicht gefunden";
    public static string ContactAmbiguous(int count) =>
        $"HubSpot: mehrere Kontakte am Deal ({count}), Kunde unklar – genau einen Kontakt verknüpfen";

    public async Task<HubSpotContactReadResult> ReadAsync(
        string objectTypeId, string dealId, IReadOnlyList<string> properties, CancellationToken ct)
    {
        var ids = await api.GetAssociatedIdsAsync(objectTypeId, dealId, HubSpotOptions.ContactObjectType, ct);
        if (ids.Count == 0)
        {
            logger.LogWarning("HubSpot-Deal {DealId}: kein Kontakt verknüpft ({ContactCount})", dealId, ids.Count);
            return new HubSpotContactReadResult(null, ContactMissing, ids.Count);
        }
        if (ids.Count > 1)
        {
            logger.LogWarning("HubSpot-Deal {DealId}: mehrere Kontakte verknüpft ({ContactCount})", dealId, ids.Count);
            return new HubSpotContactReadResult(null, ContactAmbiguous(ids.Count), ids.Count);
        }

        var contact = await api.GetObjectAsync(HubSpotOptions.ContactObjectType, ids[0], properties, ct);
        if (contact is null)
        {
            logger.LogWarning("HubSpot-Deal {DealId}: verknüpfter Kontakt {ContactId} nicht gefunden", dealId, ids[0]);
            return new HubSpotContactReadResult(null, ContactNotFound, ids.Count);
        }

        logger.LogInformation("HubSpot-Deal {DealId}: Kontakt {ContactId} gelesen ({PropertyCount} Properties)",
            dealId, ids[0], properties.Count);
        return new HubSpotContactReadResult(contact, null, ids.Count);
    }
}

/// <param name="Contact">Der Kontakt; <c>null</c> bei <paramref name="Problem"/>.</param>
/// <param name="Problem">Fachliches Problem ohne personenbezogene Daten; <c>null</c>, wenn genau ein Kontakt gelesen wurde.</param>
/// <param name="ContactCount">Anzahl verknüpfter Kontakte.</param>
public sealed record HubSpotContactReadResult(HubSpotObject? Contact, string? Problem, int ContactCount);
