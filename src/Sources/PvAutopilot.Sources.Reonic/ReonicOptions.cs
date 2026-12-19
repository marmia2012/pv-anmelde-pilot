using Microsoft.Extensions.Options;

namespace PvAutopilot.Sources.Reonic;

/// <summary>Feld der Reonic-Komponente, aus dem die ZEREZ-ID gelesen wird.</summary>
public enum ZerezIdField { ArticleNumber, Gtin, Description, TechnicalInfo }

/// <summary>
/// Quelle der ZEREZ-ID. Michael trägt die ID an der Reonic-Komponente ein; ein eigenes Feld gibt es dort nicht, deshalb legt
/// <see cref="Field"/> fest, welches Feld sie enthält (Katalogversion zuerst, bei <c>ArticleNumber</c> danach die Position der Variante).
/// </summary>
public sealed class ZerezIdOptions
{
    /// <summary><c>articleNumber</c> (Default), <c>gtin</c>, <c>description</c> oder <c>technicalInfo</c>.</summary>
    public ZerezIdField Field { get; set; } = ZerezIdField.ArticleNumber;

    /// <summary>
    /// Regulärer Ausdruck, der die ID aus dem Feld herauslöst (Gruppe <c>id</c>, sonst erste Gruppe, sonst der ganze Treffer).
    /// Leer = der ganze, getrimmte Feldwert ist die ID.
    /// </summary>
    public string? Pattern { get; set; }
}

public sealed class ReonicOptions
{
    public const string SectionName = "Reonic";

    public Uri BaseUrl { get; set; } = new("https://api.reonic.com/rest/v3/");

    /// <summary>v3-Key (<c>rnc_v3_…</c>), nur über Umgebungsvariable <c>Reonic__ApiKey</c>.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Reonic cacht GET-Antworten bis zu 1 h. Für Checklisten-Werte deshalb ohne Cache lesen
    /// (zählt gegen das kleinere „uncached“-Rate-Limit).
    /// </summary>
    public bool BypassCache { get; set; } = true;

    /// <summary>
    /// ID der Checklisten-Vorlage „Beratung“, aus der die Netzanmeldungsdaten gelesen werden
    /// (<c>GET /checklists/{projectId}/{checklistTemplateId}</c>; der Endpunkt je Phase ist bei Reonic veraltet). Pflicht.
    /// </summary>
    public string ChecklistTemplateId { get; set; } = string.Empty;

    /// <summary>Wo an der Reonic-Komponente die ZEREZ-ID (Einheiten-Code) eingetragen ist.</summary>
    public ZerezIdOptions ZerezId { get; set; } = new();

    /// <summary>
    /// Secret des Reonic-Webhooks (HMAC-SHA256, Header <c>X-Reonic-Signature</c>), nur über Umgebungsvariable
    /// <c>Reonic__WebhookSecret</c>. Leer = Webhook aus: <c>POST /webhooks/reonic</c> lehnt alles mit 401 ab.
    /// </summary>
    public string WebhookSecret { get; set; } = string.Empty;

    /// <summary>
    /// Schreibende Aufrufe an Reonic erlaubt: (1) PDF-Export der Checkliste (Rückfall für nicht einbettbare Schaltplan-Bilder, Scope
    /// <c>checklists:write</c>) und (2) Verschieben des Projekts nach der Unterschrift in die Spalte „Auftrag erhalten“ (Scope <c>projects:write</c>).
    /// Default <c>false</c>: nur lesen, Vorschau im Log, kein Export (ein früher angestoßener Export (Ledger) wird weiter gelesen).
    /// Umgebungsabhängig, deshalb per Umgebungsvariable <c>Reonic__WriteEnabled</c>.
    /// </summary>
    public bool WriteEnabled { get; set; }

    /// <summary>Schaltplan aus der Checkliste „Baustellendokumentation“ (Datei direkt, PDF-Export nur Rückfall).</summary>
    public SchaltplanExportOptions Schaltplan { get; set; } = new();

    /// <summary>
    /// Spalten-ID (<c>newKanbanColumnId</c>) der Kanban-Spalte „Detailplanung fertig“. Erreicht ein Wohnprojekt diese Spalte
    /// (Webhook <c>project_kanbanColumnChanged</c>), werden die Angebotslinks an den Deal geschrieben. Leer = aus.
    /// </summary>
    public string DetailplanungFertigColumnId { get; set; } = string.Empty;

    /// <summary>
    /// URL-Vorlage des externen Angebotslinks (Web-Ansicht für den Kunden; die API hat dafür kein Feld) mit den Platzhaltern
    /// <c>{tenantId}</c> (Segment nach <c>/public/</c> in <c>customerPortalUrl</c>), <c>{projectId}</c> und <c>{variantId}</c>
    /// (<c>primaryOfferVariantId</c>). Leer = kein externer Link (Warnung je Lauf).
    /// </summary>
    public string OfferWebUrlTemplate { get; set; } = string.Empty;

    /// <summary>
    /// Kanban-Spalte „Auftrag erhalten“: dorthin verschiebt der Autopilot ein Projekt nach der Unterschrift. Leer = aus.
    /// <see cref="ReonicKanbanColumn.Stage"/> ist die Phase des Ziel-Boards (Default <c>installation</c>).
    /// </summary>
    public ReonicKanbanColumn AuftragErhalten { get; set; } = new();
}

/// <summary>Kanban-Spalte in Reonic (IDs aus <c>GET /kanbanBoards</c>). Beide leer = nicht konfiguriert.</summary>
public sealed class ReonicKanbanColumn
{
    public string BoardId { get; set; } = string.Empty;
    public string ColumnId { get; set; } = string.Empty;

    /// <summary>
    /// Phase des Boards (<c>projectStage</c> aus <c>GET /kanbanBoards</c>: <c>request</c>, <c>offer</c>, <c>installation</c>,
    /// <c>finished</c>), Default <c>installation</c>. Eine Platzierung in einer anderen Phase verschiebt das Projekt in diese Phase (Reonic-Semantik).
    /// </summary>
    public string Stage { get; set; } = Api.ReonicProject.StageInstallation;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(BoardId) && !string.IsNullOrWhiteSpace(ColumnId);

    /// <summary>Beide oder keiner gesetzt (Startprüfung).</summary>
    public bool IsConsistent => string.IsNullOrWhiteSpace(BoardId) == string.IsNullOrWhiteSpace(ColumnId);

    /// <summary>Nicht konfiguriert oder eine bekannte Phase (Startprüfung).</summary>
    public bool HasKnownStage => !IsConfigured || Api.ReonicProject.StageRank(Stage) >= 0;
}

/// <summary>
/// Schaltplan aus einer Checkliste (Instanz reinsolar: „Baustellendokumentation“): die hochgeladene Datei direkt, sonst aus dem PDF-Export die Seiten
/// geschnitten, deren Text <see cref="PageMarker"/> enthält. Leere <see cref="ChecklistTemplateId"/> = Export aus; dann gilt nur der
/// Schaltplan-Platz der Checkliste „Beratung“.
/// </summary>
public sealed class SchaltplanExportOptions
{
    public const string DefaultPageMarker = "Schaltplan";

    /// <summary>ID der Checklisten-Vorlage mit dem Schaltplan-Platz. Leer = aus.</summary>
    public string ChecklistTemplateId { get; set; } = string.Empty;

    /// <summary>Text im Titel des Schaltplan-Platzes und auf den Export-Seiten (ohne Leerraum, Groß-/Kleinschreibung egal). Default „Schaltplan“.</summary>
    public string PageMarker { get; set; } = DefaultPageMarker;

    public bool IsEnabled => !string.IsNullOrWhiteSpace(ChecklistTemplateId);
}

/// <summary>Startprüfung der Schaltplan-Optionen (<see cref="ReonicOptions.Schaltplan"/>).</summary>
public sealed class SchaltplanExportOptionsValidator : IValidateOptions<ReonicOptions>
{
    public ValidateOptionsResult Validate(string? name, ReonicOptions options)
    {
        var errors = new List<string>();
        var schaltplan = options.Schaltplan;
        if (string.IsNullOrWhiteSpace(schaltplan.PageMarker))
            errors.Add("Reonic:Schaltplan:PageMarker darf nicht leer sein (Default „Schaltplan“).");
        if (schaltplan.IsEnabled && (schaltplan.ChecklistTemplateId.Trim().Contains('/') || schaltplan.ChecklistTemplateId.Trim().Contains('?')))
            errors.Add("Reonic:Schaltplan:ChecklistTemplateId ist keine gültige Vorlagen-ID.");
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
