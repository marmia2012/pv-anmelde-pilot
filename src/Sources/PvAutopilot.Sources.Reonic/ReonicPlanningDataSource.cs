using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.Sources;
using PvAutopilot.Sources.Reonic.Api;
using PvAutopilot.Sources.Reonic.Checklist;
using PvAutopilot.Sources.Reonic.Mapping;

namespace PvAutopilot.Sources.Reonic;

/// <summary>
/// Liest die Planungsdaten eines Projekts aus Reonic (Konzept: docs/konzept/reonic-checkliste.md, Abschnitt 6):
/// <list type="number">
/// <item>Projekt → Hauptzählernummer (<c>meterNumber</c>); Signaturanfragen → die gegebene (Auftragsübernahme), sonst die jüngste mit Status <c>signed</c> (<c>signedVariantId</c>)</item>
/// <item>unterschriebene Variante → Positionen; je Position die angebotene Komponentenversion aus dem Katalog</item>
/// <item>Checkliste „Beratung“ (<see cref="ReonicOptions.ChecklistTemplateId"/>) → Vor-Ort-Angaben, Fotos, Schaltplan-Fallback</item>
/// <item>ZEREZ-ID je Wechselrichter/Speicher aus dem konfigurierten Feld der Komponente (<see cref="ReonicOptions.ZerezId"/>)</item>
/// </list>
/// Fehlende Daten werden als <see cref="PlanningData.Problems"/> gemeldet (fachlich, kein Retry).
/// </summary>
public sealed class ReonicPlanningDataSource(
    ReonicApiClient api,
    IOptions<ReonicOptions> options,
    ILogger<ReonicPlanningDataSource> logger) : IPlanningDataSource
{
    public async Task<PlanningData> GetPlanningDataAsync(string planningProjectId, CancellationToken ct, string? signatureRequestId = null)
    {
        var project = await api.GetProjectAsync(planningProjectId, ct);
        if (project is null)
            return new PlanningData { Problems = ["Reonic: Projekt nicht gefunden (Reonic-Projekt-ID am HubSpot-Projekt prüfen)"] };

        var problems = new List<string>();

        var components = await LoadSignedVariantAsync(project, signatureRequestId, problems, ct);
        var componentData = ComponentMapper.Map(components, new ZerezIdExtractor(options.Value.ZerezId));
        problems.AddRange(componentData.Problems);

        var checklist = await api.GetChecklistAsync(project.Id, options.Value.ChecklistTemplateId, ct);
        ChecklistData? checklistData = null;
        if (checklist is null)
            problems.Add("Reonic: Checkliste „Beratung“ nicht im Projekt");
        else
        {
            checklistData = ChecklistMapper.Map(ChecklistValues.Parse(checklist, NetzanmeldungChecklist.TitleFallback));
            problems.AddRange(checklistData.Problems);
        }

        logger.LogInformation(
            "Reonic-Projekt {ReonicProjectId} gelesen: {ComponentCount} Positionen, {ProblemCount} Lücken",
            project.Id, components.Count, problems.Count);

        return new PlanningData
        {
            Installationsart = checklistData?.Installationsart,
            Hauptzaehlernummer = string.IsNullOrWhiteSpace(project.MeterNumber) ? null : project.MeterNumber.Trim(),
            Kaskadenschaltung = checklistData?.Kaskadenschaltung ?? false,
            Zaehler = checklistData?.Zaehler ?? [],
            Module = componentData.Module,
            Wechselrichter = componentData.Wechselrichter,
            Speicher = componentData.Speicher,
            Wallbox = componentData.Wallbox,
            Messkonzept = checklistData?.Messkonzept,
            MesskonzeptBemerkung = checklistData?.MesskonzeptBemerkung,
            Einspeiseart = checklistData?.Einspeiseart,
            WaermepumpeZaehlernummer = checklistData?.WaermepumpeZaehlernummer,
            Dokumente = [.. checklistData?.Dokumente ?? [], .. componentData.Datenblaetter],
            Problems = problems,
        };
    }

    private async Task<List<PlannedComponent>> LoadSignedVariantAsync(
        ReonicProject project, string? signatureRequestId, List<string> problems, CancellationToken ct)
    {
        var requests = await api.GetSignatureRequestsAsync(project.Id, ct);
        var requested = string.IsNullOrWhiteSpace(signatureRequestId) ? null : signatureRequestId.Trim();
        var signature = SignatureSelector.Select(requests, requested);
        if (requested is not null && signature is not { IsSigned: true })
        {
            // Gegebene Signatur (noch) nicht sichtbar oder nicht unterschrieben: fachliche Lücke, kein Rückfall auf eine andere.
            problems.Add("Reonic: übertragene Signatur nicht gefunden oder nicht unterschrieben");
            return [];
        }
        if (signature is null)
        {
            problems.Add("Reonic: kein unterschriebenes Angebot");
            return [];
        }

        var variant = string.IsNullOrWhiteSpace(signature.SignedVariantId)
            ? null
            : await api.GetVariantAsync(project.Id, signature.SignedVariantId, ct);
        if (variant is null)
        {
            problems.Add("Reonic: unterschriebene Variante nicht gefunden");
            return [];
        }

        logger.LogInformation("Reonic-Projekt {ReonicProjectId}: unterschriebene Variante {VariantId} aus Signatur {SignatureRequestId}",
            project.Id, variant.Id, signature.Id);
        return await ComponentLoader.LoadAsync(api, variant.SelectedLineItems, problems, ct);
    }
}
