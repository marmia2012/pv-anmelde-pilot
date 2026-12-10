using System.Text.Json;
using PvAutopilot.Core.Logging;

namespace PvAutopilot.Sources.Reonic.Api;

// Nur die Felder, die der Adapter braucht. Quelle: OpenAPI-Spezifikation v3 (https://api.reonic.com/rest/v3/openapi).
// Einkaufspreise (unitPurchasePrice, totalPurchasePrice, purchase*) werden bewusst nicht gelesen.

/// <summary><c>GET /residentialProjects/{projectId}</c> (<c>getResidentialProjectById</c>).</summary>
/// <remarks>
/// <see cref="Stage"/>: <c>request</c>, <c>offer</c>, <c>installation</c>, <c>finished</c> (oder <c>null</c>).
/// <see cref="CustomerPortalUrl"/> ist ein öffentlicher Link zum Kundenportal (Muster
/// <c>https://portal.reonic.de/public/&lt;tenantId&gt;/customer-portal/&lt;projectId&gt;</c>) und wird nie geloggt.
/// </remarks>
public sealed record ReonicProject(
    string Id,
    string? MeterNumber,
    string? PrimaryOfferVariantId,
    ReonicProjectIntegrations? Integrations = null,
    string? Stage = null,
    IReadOnlyList<ReonicKanbanPlacement>? KanbanPlacements = null,
    [property: PersonalData] string? CustomerPortalUrl = null)
{
    public const string StageInstallation = "installation";
    public const string StageFinished = "finished";

    /// <summary>Phasen in Reihenfolge des Lebenszyklus (<c>projectStage</c> in Reonic).</summary>
    public static readonly IReadOnlyList<string> Stages = ["request", "offer", StageInstallation, StageFinished];

    /// <summary>Position der Phase im Lebenszyklus (0 = <c>request</c>), <c>-1</c> bei leerer oder unbekannter Phase.</summary>
    public static int StageRank(string? stage) =>
        stage is null ? -1 : Stages.ToList().FindIndex(s => string.Equals(s, stage.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Platzierung eines Projekts auf einem Kanban-Board (<c>kanbanPlacements[]</c>, lesen und schreiben).</summary>
public sealed record ReonicKanbanPlacement(string BoardId, string ColumnId);

/// <summary><c>GET /links?type=…&amp;id=…</c>: interne URL in die Reonic-Oberfläche. Wird nie geloggt.</summary>
public sealed record ReonicLink([property: PersonalData] string? Url);

/// <summary>Verknüpfungen des Projekts mit anderen Systemen; <c>hubspotDealId</c> ist der HubSpot-Deal.</summary>
public sealed record ReonicProjectIntegrations(string? HubspotDealId);

/// <summary><c>GET /residentialProjects/{projectId}/signatureRequests</c>.</summary>
public sealed record ReonicSignatureRequestsResponse(IReadOnlyList<ReonicSignatureRequest>? Data);

/// <summary>
/// Signaturanfrage eines Angebots. <see cref="Status"/>: <c>awaitingSignature</c>, <c>signed</c>, <c>expired</c>,
/// <c>withdrawn</c>, <c>revokedByCustomer</c>. <see cref="SignedPdfUrl"/> ist eine signierte URL auf das Kunden-PDF.
/// </summary>
public sealed record ReonicSignatureRequest(
    string Id,
    string? Status,
    string? SignedVariantId,
    [property: PersonalData] string? SignedPdfUrl,
    DateTimeOffset? SignedAt)
{
    public const string StatusSigned = "signed";

    public bool IsSigned => string.Equals(Status, StatusSigned, StringComparison.Ordinal);
}

/// <summary><c>GET /residentialProjects/{projectId}/variants/{variantId}</c> (<c>getResidentialProjectVariantById</c>).</summary>
public sealed record ReonicVariant(
    string Id,
    ReonicVariantSystems Systems,
    IReadOnlyList<ReonicOptionalBundle>? OptionalBundles)
{
    /// <summary>Alle Positionen in Reihenfolge der Variante: alle Systeme, dann die gewählten Zusatzpakete.</summary>
    public IEnumerable<ReonicLineItem> SelectedLineItems =>
        Systems.AllLineItems.Concat((OptionalBundles ?? []).Where(b => b.Selected).SelectMany(b => b.LineItems ?? []));
}

public sealed record ReonicVariantSystems(
    ReonicVariantSystem? Solar,
    ReonicVariantSystem? BatteryStorage,
    ReonicVariantSystem? EvCharger,
    ReonicVariantSystem? Heating,
    ReonicVariantSystem? Additional)
{
    public IEnumerable<ReonicLineItem> AllLineItems =>
        new[] { Solar, BatteryStorage, EvCharger, Heating, Additional }
            .Where(s => s is not null)
            .SelectMany(s => s!.LineItems ?? []);
}

public sealed record ReonicVariantSystem(IReadOnlyList<ReonicLineItem>? LineItems);

public sealed record ReonicOptionalBundle(string Id, bool Selected, IReadOnlyList<ReonicLineItem>? LineItems);

/// <summary>
/// Eine Position der Variante. <see cref="UnitSalesPrice"/> ist der Verkaufspreis je Stück, <see cref="Description"/>
/// der Langtext. Einkaufspreise stehen bewusst nicht im DTO.
/// </summary>
public sealed record ReonicLineItem(
    string ComponentId,
    string ComponentVersionId,
    string ComponentType,
    string Name,
    string Brand,
    decimal Quantity,
    string? ArticleNumber = null,
    string? Description = null,
    bool VisibleToCustomer = true,
    ReonicPrice? UnitSalesPrice = null);

/// <summary>Verkaufspreis je Stück: netto, brutto, Steuerbetrag, Steuersatz.</summary>
public sealed record ReonicPrice(decimal? Net, decimal? Gross, decimal? Vat, decimal? VatRate);

/// <summary><c>GET /components/{componentId}/versions/{versionId}</c> (<c>getComponentVersionById</c>).</summary>
public sealed record ReonicComponent(
    string Id,
    string VersionId,
    string Name,
    string Brand,
    string ComponentType,
    string? QuantityUnit,
    string? DatasheetUrl,
    ReonicComponentAttributes? Attributes,
    string? ArticleNumber = null,
    string? Gtin = null,
    string? TechnicalInfo = null);

/// <summary>Vereinigung der Attribute aller relevanten Komponententypen. Einheiten: Wp, W, Wh.</summary>
public sealed record ReonicComponentAttributes(
    decimal? WattPeak,
    decimal? NominalOutputPower,
    int? NumberOfPhases,
    decimal? Capacity,
    decimal? MaxChargingPower);

/// <summary>
/// <c>GET /checklists/{projectId}/{checklistTemplateId}</c> (<c>getChecklist</c>, Antwort <c>{ "data": … }</c>). Die Blöcke, Segmente
/// und Elemente haben jeweils <c>visible</c>: <c>false</c> = durch eine Bedingung verborgen.
/// </summary>
public sealed record ReonicChecklistResponse(ReonicChecklist? Data);

public sealed record ReonicChecklist(IReadOnlyList<ReonicChecklistBlock> Blocks);

public sealed record ReonicChecklistBlock(string? Name, IReadOnlyList<ReonicChecklistSegment> Segments, bool Visible = true);

public sealed record ReonicChecklistSegment(string? Name, IReadOnlyList<ReonicChecklistItem> Items, bool Visible = true);

/// <summary>
/// Ein Checklisten-Element. Die API liefert je nach <see cref="Type"/> unterschiedliche Felder; hier flach mit allen optionalen
/// Feldern: <c>selection</c> (<see cref="Options"/>, <see cref="SelectedOptionId"/>), <c>freetext</c> (<see cref="Text"/>),
/// <c>files</c> (<see cref="Slots"/> mit Anhängen). Andere Typen (Überschrift, Beschreibung, Unterschrift …) werden ignoriert.
/// </summary>
public sealed record ReonicChecklistItem(
    string Type,
    string? Title,
    string? Description,
    string? Text,
    bool MarkedIrrelevant,
    string? SelectedOptionId = null,
    IReadOnlyList<ReonicChecklistOption>? Options = null,
    IReadOnlyList<ReonicChecklistSlot>? Slots = null,
    bool Visible = true);

public sealed record ReonicChecklistOption(string Id, string? Title);

/// <summary>Foto-/Dateiplatz eines <c>files</c>-Elements.</summary>
public sealed record ReonicChecklistSlot(
    string? Title,
    string? Description,
    bool MarkedIrrelevant,
    IReadOnlyList<ReonicAttachment>? Attachments);

public sealed record ReonicAttachment(string? AttachmentType, string? Url);

public enum ChecklistExportStatus
{
    /// <summary>Export angestoßen; das PDF liegt nach einer Weile unter <see cref="ChecklistExportResult.FileId"/>.</summary>
    Started,

    /// <summary>Reonic lehnt den Export ab (400, z. B. Checkliste leer; 404, Checkliste nicht im Projekt). Fachlich, kein Retry.</summary>
    Rejected,
}

/// <summary>Antwort auf <c>POST /checklists/{projectId}/{checklistTemplateId}/export</c>.</summary>
public sealed record ChecklistExportResult(ChecklistExportStatus Status, string? FileId, int HttpStatus);

/// <summary><c>GET /files/{fileId}</c>; <see cref="Url"/> ist eine signierte Download-URL (24 h gültig), nie loggen oder speichern.</summary>
public sealed record ReonicFile(string Id, [property: PersonalData] string? Url);

/// <summary>
/// Tolerantes Lesen einzelner Felder, deren genaue Lage in der Antwort (oben oder unter <c>data</c>) die Spezifikation offenlässt.
/// </summary>
internal static class ReonicJson
{
    /// <returns>Der erste nicht leere String unter einem der Namen, zuerst direkt, dann unter <c>data</c>.</returns>
    public static string? FindString(JsonElement root, params string[] names)
    {
        if (root.ValueKind != JsonValueKind.Object)
            return null;
        foreach (var scope in Scopes(root))
            foreach (var name in names)
                if (scope.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                    && value.GetString() is { Length: > 0 } text && !string.IsNullOrWhiteSpace(text))
                    return text.Trim();
        return null;
    }

    private static IEnumerable<JsonElement> Scopes(JsonElement root)
    {
        if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
            yield return data;
        yield return root;
    }
}
