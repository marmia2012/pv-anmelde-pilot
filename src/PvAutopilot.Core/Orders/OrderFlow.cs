using PvAutopilot.Core.Logging;

namespace PvAutopilot.Core.Orders;

/// <summary>
/// Schalter der Auftragsübernahme (<c>Reonic:OrderTransfer</c>, docs/konzept/reonic-hubspot-auftrag.md). Default an; die
/// Instanz reinsolar schaltet Artikel und PDF ab (Termin 5, 09.12.2026).
/// </summary>
public sealed class OrderTransferOptions
{
    // Bewusst in Core, obwohl der Abschnitt unter „Reonic“ liegt: die Schalter lesen der Übernahme-Dienst (Core) und beide Adapter
    // (Reonic-Quelle, HubSpot-Sink). Läge die Klasse im Reonic-Adapter, hinge der HubSpot-Adapter vom Reonic-Adapter ab. Der Pfad
    // bleibt unter „Reonic“, weil die Übernahme von der Unterschrift in Reonic ausgeht (Instanz-Konfiguration, Termin 5).
    public const string SectionName = "Reonic:OrderTransfer";

    /// <summary>Positionen als Artikel (Line Items) an den Deal. <c>false</c>: keine Artikel-Aufrufe, keine Preisprobleme.</summary>
    public bool LineItems { get; set; } = true;

    /// <summary>Unterschriebenes PDF laden und am Deal ablegen. <c>false</c>: kein Download, keine Datei, kein PDF-Problem.</summary>
    public bool SignedPdf { get; set; } = true;
}

/// <summary>
/// Kanban-Board der Planungssoftware (Instanz reinsolar: Reonic). Verschiebt ein Projekt nach der Unterschrift in die
/// Spalte „Auftrag erhalten“, nie zurück.
/// </summary>
public interface IPlanningProjectBoard
{
    /// <summary>
    /// Verschiebt das Projekt in die konfigurierte Spalte, wenn es noch nicht dort und nicht in einer späteren Phase steht.
    /// Nur mit Schreibfreigabe; sonst nur Vorschau (<see cref="PlanningMoveOutcome.WriteDisabled"/>).
    /// </summary>
    /// <exception cref="HttpRequestException">Technisch (5xx, 429 nach Backoff, Netzwerk): der Job wiederholt.</exception>
    Task<PlanningMoveResult> MoveToOrderReceivedAsync(string planningProjectId, CancellationToken ct);
}

public enum PlanningMoveOutcome
{
    /// <summary>Zielspalte nicht konfiguriert: nichts gelesen, nichts geschrieben.</summary>
    NotConfigured,

    /// <summary>Ohne Schreibfreigabe: würde verschieben, nichts geschrieben.</summary>
    WriteDisabled,

    ProjectNotFound,

    /// <summary>Projekt steht schon in der Zielspalte.</summary>
    AlreadyThere,

    /// <summary>Projekt steht in einer späteren Phase (<c>installation</c> mit anderer Spalte, <c>finished</c>): nie zurückschieben.</summary>
    LaterStage,

    Moved,

    /// <summary>Die Planungssoftware hat das Verschieben dauerhaft abgelehnt (4xx außer 429), siehe <see cref="PlanningMoveResult.StatusCode"/>.</summary>
    Rejected,
}

public sealed record PlanningMoveResult(PlanningMoveOutcome Outcome, int? StatusCode = null);

/// <summary>
/// Ergebnis bzw. Vorschau des Schritts „Auftrag erhalten“ im CRM (Deal-Stage und Reonic-Projekt-ID am Deal), ohne Werte.
/// Ohne Schreibfreigabe zeigen <see cref="StageChanged"/> und <see cref="PlanningProjectIdSet"/>, was geschrieben würde.
/// </summary>
public sealed record OrderReceivedResult
{
    public bool Written { get; init; }
    public bool StageChanged { get; init; }
    public bool PlanningProjectIdSet { get; init; }

    /// <summary>Das CRM hat den PATCH dauerhaft abgelehnt (400, 404, 409, 422); einmal Alarm je Signatur.</summary>
    public bool Rejected { get; init; }

    public bool DealNotFound { get; init; }
}

/// <summary>Links zum Angebot eines Planungsprojekts. Die URLs erscheinen nie im Log.</summary>
public sealed record OfferLinks(
    string PlanningProjectId,
    string? CrmDealId,
    [property: PersonalData] string? ExternalUrl,
    [property: PersonalData] string? InternalUrl)
{
    /// <summary>
    /// Der interne Link war nicht lesbar, weil die Quelle den Zugriff verweigert (401/403, z. B. fehlender Scope
    /// <c>links:read</c>). Der externe Link bleibt davon unberührt; der Dienst alarmiert einmal.
    /// </summary>
    public bool InternalLinkDenied { get; init; }
}

/// <summary>Quelle der Angebotslinks (Instanz reinsolar: Reonic, nur lesend).</summary>
public interface IOfferLinkSource
{
    /// <returns><c>null</c>, wenn das Projekt nicht existiert.</returns>
    Task<OfferLinks?> GetOfferLinksAsync(string planningProjectId, CancellationToken ct);
}

public enum OfferLinksOutcome
{
    ProjectNotFound,
    NoDeal,

    /// <summary>Weder externer noch interner Link vorhanden.</summary>
    NoLinks,

    /// <summary>Keine Link-Property zugeordnet (<c>ReonicAngebotExtern</c>/<c>ReonicAngebotIntern</c>).</summary>
    NotConfigured,

    DealNotFound,

    /// <summary>Werte am Deal sind schon gleich: kein Schreiben.</summary>
    Unchanged,

    /// <summary>Ohne Schreibfreigabe: würde schreiben.</summary>
    WriteDisabled,

    Written,

    /// <summary>Das CRM hat den PATCH dauerhaft abgelehnt (400, 404, 409, 422); einmal Alarm je Deal.</summary>
    Rejected,
}

/// <summary>Plant das Schreiben der Angebotslinks als Hintergrund-Job ein (Instanz: Hangfire).</summary>
public interface IOfferLinksScheduler
{
    /// <param name="eventId">ID des auslösenden Webhook-Ereignisses (Dedupe); <c>null</c> = ohne Dedupe.</param>
    void Enqueue(string planningProjectId, string? eventId);
}
