using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.Sources;
using PvAutopilot.Sources.HubSpot.Api;
using PvAutopilot.Sources.HubSpot.Documents;
using PvAutopilot.Sources.HubSpot.Mapping;

namespace PvAutopilot.Sources.HubSpot;

/// <summary>
/// Liest die CRM-Daten der NAB-Datenkarte vom Deal (Objekttyp <see cref="HubSpotOptions.ObjectTypeId"/>):
/// <list type="number">
/// <item><c>GET crm/v3/objects/{type}/{id}</c> mit allen konfigurierten Properties (<see cref="HubSpotPropertyKeys.DataCardKeys"/>)</item>
/// <item>nur wenn <see cref="HubSpotOptions.ContactProperties"/> gesetzt ist: den verknüpften Kontakt (genau einer) lesen</item>
/// <item>Mapping über <see cref="DealMapper"/> (Fallbacks Betreiber/Anlagenort, späterer Termin, Einspeiseart)</item>
/// <item>EVU-Vollmacht unter den Anhängen am Deal (<see cref="VollmachtFinder"/>)</item>
/// </list>
/// Fehlende oder ungültige Daten werden als <see cref="CrmProjectData.Problems"/> gemeldet (fachlich, kein Retry);
/// 401/403/5xx werfen <see cref="HttpRequestException"/> (technisch, Retry durch den Job).
/// </summary>
public sealed class HubSpotCrmProjectSource(
    HubSpotApiClient api,
    VollmachtFinder vollmacht,
    IOptions<HubSpotOptions> options,
    ILogger<HubSpotCrmProjectSource> logger) : ICrmProjectSource
{
    public const string DealNotFound = "HubSpot: Deal nicht gefunden (Deal-ID bzw. HubSpot:ObjectTypeId prüfen)";
    public const string ContactMissing = "HubSpot: kein Kontakt am Deal (Kundendaten fehlen)";
    public const string ContactNotFound = "HubSpot: verknüpfter Kontakt nicht gefunden";
    public static string ContactAmbiguous(int count) =>
        $"HubSpot: mehrere Kontakte am Deal ({count}), Kunde unklar – genau einen Kontakt verknüpfen";
    /// <summary>Fachliches Problem, wenn keine Vollmacht gefunden wird; das Muster stammt aus der Konfiguration.</summary>
    public static string VollmachtMissing(string pattern) => $"EVU-Vollmacht fehlt (kein PDF-Anhang mit '{pattern}' im Namen am Deal)";

    public async Task<CrmProjectData> GetProjectAsync(string crmProjectId, CancellationToken ct)
    {
        var o = options.Value;
        var properties = HubSpotPropertyKeys.DataCardKeys
            .Select(o.PropertyName)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();

        logger.LogInformation("HubSpot-Deal {DealId} wird gelesen ({PropertyCount} Properties konfiguriert)", crmProjectId, properties.Count);
        var unconfigured = HubSpotPropertyKeys.DataCardKeys.Where(k => o.PropertyName(k) is null && o.ContactPropertyName(k) is null).ToList();
        if (unconfigured.Count > 0)
            logger.LogDebug("HubSpot: nicht konfigurierte Felder werden nicht gelesen: {UnconfiguredKeys}", unconfigured);

        var deal = await api.GetObjectAsync(o.ObjectTypeId, crmProjectId, properties, ct);
        if (deal is null)
        {
            logger.LogWarning("HubSpot-Deal {DealId} nicht gefunden (Objekttyp {ObjectTypeId})", crmProjectId, o.ObjectTypeId);
            return new CrmProjectData { Problems = [DealNotFound] };
        }

        var problems = new List<string>();
        HubSpotObject? contact = null;
        if (o.UsesContact)
        {
            var ids = await api.GetAssociatedIdsAsync(o.ObjectTypeId, crmProjectId, HubSpotOptions.ContactObjectType, ct);
            if (ids.Count == 0)
            {
                logger.LogWarning("HubSpot-Deal {DealId}: kein Kontakt verknüpft ({ContactCount})", crmProjectId, ids.Count);
                problems.Add(ContactMissing);
            }
            else if (ids.Count > 1)
            {
                logger.LogWarning("HubSpot-Deal {DealId}: mehrere Kontakte verknüpft ({ContactCount})", crmProjectId, ids.Count);
                problems.Add(ContactAmbiguous(ids.Count));
            }
            else
            {
                var contactProperties = HubSpotPropertyKeys.ContactKeys
                    .Select(o.ContactPropertyName)
                    .OfType<string>()
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                contact = await api.GetObjectAsync(HubSpotOptions.ContactObjectType, ids[0], contactProperties, ct);
                if (contact is null)
                {
                    logger.LogWarning("HubSpot-Deal {DealId}: verknüpfter Kontakt {ContactId} nicht gefunden", crmProjectId, ids[0]);
                    problems.Add(ContactNotFound);
                }
                else
                    logger.LogInformation("HubSpot-Deal {DealId}: Kontakt {ContactId} gelesen ({PropertyCount} Properties)",
                        crmProjectId, ids[0], contactProperties.Count);
            }
        }

        var (data, missingKeys) = DealMapper.Map(deal, o, contact);
        problems.AddRange(data.Problems);

        var vollmachtRef = await vollmacht.FindAsync(crmProjectId, ct);
        if (vollmachtRef is null)
            problems.Add(VollmachtMissing(o.VollmachtFileNamePattern.Trim()));

        if (missingKeys.Count > 0)
            // Nur fachliche Schlüssel, nie Werte.
            logger.LogWarning("HubSpot-Deal {DealId}: Felder fehlen oder sind ungültig: {MissingKeys}", crmProjectId, missingKeys.Distinct().ToList());

        logger.LogInformation("HubSpot-Deal {DealId} gelesen: {FieldCount} Felder gefüllt, {ProblemCount} Lücken",
            crmProjectId, DealMapper.CountFilled(deal, o, contact), problems.Count);

        return data with
        {
            Dokumente = vollmachtRef is null ? [] : [vollmachtRef],
            Problems = problems,
        };
    }
}
