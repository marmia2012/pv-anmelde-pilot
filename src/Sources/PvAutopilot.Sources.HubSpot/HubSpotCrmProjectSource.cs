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
/// <item>nur wenn das Objekt kein Deal ist und Schlüssel in <see cref="HubSpotOptions.DealProperties"/> stehen: den verknüpften Deal (genau einer,
/// <see cref="HubSpotLinkedDealReader"/>) lesen</item>
/// <item>nur wenn Kunde*-Werte in <see cref="HubSpotOptions.ContactProperties"/> stehen: den verknüpften Kontakt (genau einer,
/// <see cref="HubSpotContactReader"/>) lesen</item>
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
    public const string DealMissing = HubSpotLinkedDealReader.DealMissing;
    public const string DealNotLinked = HubSpotLinkedDealReader.DealNotFound;
    public static string DealAmbiguous(int count) => HubSpotLinkedDealReader.DealAmbiguous(count);
    public const string ContactMissing = HubSpotContactReader.ContactMissing;
    public const string ContactNotFound = HubSpotContactReader.ContactNotFound;
    public static string ContactAmbiguous(int count) => HubSpotContactReader.ContactAmbiguous(count);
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
        var unconfigured = HubSpotPropertyKeys.DataCardKeys.Where(k => o.PropertyName(k) is null && o.ContactPropertyName(k) is null && (o.ObjectIsDeal || o.DealPropertyName(k) is null)).ToList();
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
            // Nur die Werte der Datenkarte; ein MaStR-Login am Kontakt wird hier nie abgefragt.
            var contactProperties = HubSpotPropertyKeys.DataCardKeys
                .Select(o.ContactPropertyName)
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var read = await new HubSpotContactReader(api, logger, o.ContactAssociationLabel).ReadAsync(o.ObjectTypeId, crmProjectId, contactProperties, ct);
            contact = read.Contact;
            if (read.Problem is { } problem)
                problems.Add(problem);
        }

        HubSpotObject? linkedDeal = null;
        if (o.UsesLinkedDeal)
        {
            // Arbeitsobjekt ist kein Deal: die Schlüssel aus DealProperties stehen am verknüpften Deal (genau einer).
            var dealProperties = HubSpotPropertyKeys.DataCardKeys
                .Select(o.DealPropertyName)
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var dealRead = await new HubSpotLinkedDealReader(api, logger).ReadAsync(o.ObjectTypeId, crmProjectId, dealProperties, ct);
            linkedDeal = dealRead.Deal;
            if (dealRead.Problem is { } dealProblem)
                problems.Add(dealProblem);
        }

        var mapped = DealMapper.Map(deal, o, contact, linkedDeal);
        var (data, missingKeys) = mapped;
        problems.AddRange(data.Problems);
        if (mapped.IgnoredKeys.Count > 0)
            // Optionaler Wert ungültig: Feld bleibt leer, keine Lücke. Nur der Schlüssel, nie der Wert.
            logger.LogWarning("HubSpot-Deal {DealId}: ungültige optionale Felder bleiben leer: {IgnoredKeys}", crmProjectId, mapped.IgnoredKeys);

        var vollmachtRef = await vollmacht.FindAsync(crmProjectId, ct);
        if (vollmachtRef is null)
            problems.Add(VollmachtMissing(o.VollmachtFileNamePattern.Trim()));

        if (missingKeys.Count > 0)
            // Nur fachliche Schlüssel, nie Werte.
            logger.LogWarning("HubSpot-Deal {DealId}: Felder fehlen oder sind ungültig: {MissingKeys}", crmProjectId, missingKeys.Distinct().ToList());

        logger.LogInformation("HubSpot-Deal {DealId} gelesen: {FieldCount} Felder gefüllt, {ProblemCount} Lücken",
            crmProjectId, DealMapper.CountFilled(deal, o, contact, linkedDeal), problems.Count);

        return data with
        {
            Dokumente = vollmachtRef is null ? [] : [vollmachtRef],
            Problems = problems,
        };
    }
}
