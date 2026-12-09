using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Sources;
using PvAutopilot.Sources.Reonic.Api;
using PvAutopilot.Sources.Reonic.Checklist;
using PvAutopilot.Sources.Reonic.Mapping;
using PvAutopilot.Sources.Reonic.Schaltplan;

namespace PvAutopilot.Sources.Reonic;

/// <summary>
/// Liest die Planungsdaten eines Projekts aus Reonic (Konzept: docs/konzept/reonic-checkliste.md, Abschnitt 6):
/// <list type="number">
/// <item>Projekt → Hauptzählernummer (<c>meterNumber</c>); Signaturanfragen → die gegebene (Auftragsübernahme), sonst die jüngste mit Status <c>signed</c> (<c>signedVariantId</c>)</item>
/// <item>unterschriebene Variante → Positionen; je Position die angebotene Komponentenversion aus dem Katalog</item>
/// <item>Checkliste „Beratung“ (<see cref="ReonicOptions.ChecklistTemplateId"/>) → Vor-Ort-Angaben, Fotos, Schaltplan-Fallback</item>
/// <item>Schaltplan aus dem PDF-Export der Baustellendokumentation (<see cref="SchaltplanExporter"/>), nur für die Netzanmeldung
/// (ohne <c>signatureRequestId</c>; die Auftragsübernahme braucht keinen Schaltplan und stößt keinen Export an)</item>
/// <item>ZEREZ-ID je Wechselrichter/Speicher aus dem konfigurierten Feld der Komponente (<see cref="ReonicOptions.ZerezId"/>)</item>
/// </list>
/// Fehlende Daten werden als <see cref="PlanningData.Problems"/> gemeldet (fachlich, kein Retry).
/// </summary>
public sealed class ReonicPlanningDataSource(
    ReonicApiClient api,
    IOptions<ReonicOptions> options,
    ILogger<ReonicPlanningDataSource> logger,
    SchaltplanExporter? schaltplan = null) : IPlanningDataSource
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

        IReadOnlyList<DocumentRef> checklistDocuments = checklistData?.Dokumente ?? [];
        var warnings = new List<string>();
        if (schaltplan is { IsEnabled: true } && signatureRequestId is null)
            checklistDocuments = await ApplySchaltplanExportAsync(project.Id, checklistDocuments, problems, warnings, ct);

        logger.LogInformation(
            "Reonic-Projekt {ReonicProjectId} gelesen: {ComponentCount} Positionen, {ProblemCount} Lücken, {WarningCount} Hinweise",
            project.Id, components.Count, problems.Count, warnings.Count);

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
            Dokumente = [.. checklistDocuments, .. componentData.Datenblaetter],
            Problems = problems,
            Warnings = warnings,
        };
    }

    /// <summary>
    /// Schaltplan aus dem Export der Baustellendokumentation; der Platz in der Checkliste „Beratung“ ist der Fallback:
    /// <list type="bullet">
    /// <item>Export gefunden → er ersetzt den Platz (dessen Dateien und Lücken entfallen).</item>
    /// <item>Export mit Problem, Platz gefüllt → Platz gilt, das Problem wird zum Hinweis.</item>
    /// <item>Export mit Problem, Platz leer → fachliches Problem; fehlende Schreibfreigabe im DryRun nur Hinweis.</item>
    /// </list>
    /// </summary>
    private async Task<IReadOnlyList<DocumentRef>> ApplySchaltplanExportAsync(
        string projectId, IReadOnlyList<DocumentRef> checklistDocuments, List<string> problems, List<string> warnings, CancellationToken ct)
    {
        var outcome = await schaltplan!.GetAsync(projectId, ct);
        if (outcome.Document is { } exported)
        {
            problems.RemoveAll(p => p.StartsWith(ChecklistMapper.SchaltplanProblemPrefix, StringComparison.Ordinal));
            return [.. checklistDocuments.Where(d => d.Kind != DocumentKind.Schaltplan), exported];
        }

        var problem = outcome.Problem!;
        if (checklistDocuments.Any(d => d.Kind == DocumentKind.Schaltplan))
        {
            logger.LogInformation("Reonic-Projekt {ReonicProjectId}: Schaltplan aus dem Checklisten-Platz (Fallback)", projectId);
            warnings.Add($"{problem} – Schaltplan aus der Checkliste „Beratung“ verwendet");
        }
        else if (outcome.WarningOnly)
            warnings.Add(problem);
        else
            problems.Add(problem);
        return checklistDocuments;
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
