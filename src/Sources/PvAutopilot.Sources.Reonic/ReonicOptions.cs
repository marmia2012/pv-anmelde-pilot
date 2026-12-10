namespace PvAutopilot.Sources.Reonic;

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

    /// <summary>Phase, deren Checkliste den Block „Netzanmeldung“ enthält (<c>request</c>, <c>offer</c>, <c>installation</c>).</summary>
    public string ChecklistStage { get; set; } = "offer";

    /// <summary>
    /// Secret des Reonic-Webhooks (HMAC-SHA256, Header <c>X-Reonic-Signature</c>), nur über Umgebungsvariable
    /// <c>Reonic__WebhookSecret</c>. Leer = Webhook aus: <c>POST /webhooks/reonic</c> lehnt alles mit 401 ab.
    /// </summary>
    public string WebhookSecret { get; set; } = string.Empty;

    /// <summary>
    /// Schreibzugriffe nach Reonic aktiv (Verschieben nach „Auftrag erhalten“). Default <c>false</c>: nur lesen, Vorschau im Log.
    /// Umgebungsabhängig, deshalb per Umgebungsvariable <c>Reonic__WriteEnabled</c>.
    /// </summary>
    public bool WriteEnabled { get; set; }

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
