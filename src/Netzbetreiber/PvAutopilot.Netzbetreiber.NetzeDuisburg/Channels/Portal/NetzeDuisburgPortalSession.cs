using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Logging;
using PvAutopilot.Core.Submission;

namespace PvAutopilot.Netzbetreiber.NetzeDuisburg.Channels;

/// <summary>
/// Eine Datei für den Upload im Portal: ein erzeugtes Formular (<see cref="Kind"/> = <c>null</c>) oder ein Anhang
/// der Datenkarte. <see cref="FileName"/> kann Kundennamen enthalten und wird nie geloggt.
/// </summary>
public sealed record PortalUpload(
    DocumentKind? Kind,
    [property: PersonalData] string FileName,
    string ContentType,
    byte[] Content);

/// <summary>
/// Schmale Schnittstelle zum PV-Anmeldeportal Netze Duisburg (eine Browser-Sitzung je Lauf). Die Reihenfolge der
/// Schritte steuert <see cref="NetzeDuisburgPortalFlow"/>; so ist der Ablauf ohne Browser testbar.
/// Implementierungen leiten von <see cref="NetzeDuisburgPortalSession"/> ab, damit die Absenden-Sperre immer greift.
/// </summary>
public interface INetzeDuisburgPortalSession : IAsyncDisposable
{
    /// <summary>Kann das Portal einen Antrag als Entwurf speichern? (Klären beim codegen-Skript.)</summary>
    bool SupportsDraft { get; }

    /// <summary>Absenden freigegeben? Wird nur vom Versand (<see cref="NetzeDuisburgPortalFlow.SendAsync"/>) gesetzt.</summary>
    bool SubmitAllowed { get; }

    Task LoginAsync(CancellationToken ct);

    Task CreateApplicationAsync(SubmissionKind kind, CancellationToken ct);

    /// <summary>Füllt alle Portalseiten aus der Datenkarte.</summary>
    Task FillPagesAsync(NabDataCard card, CancellationToken ct);

    Task UploadAsync(PortalUpload upload, CancellationToken ct);

    /// <summary>Speichert den Antrag als Entwurf; liefert die Entwurfsnummer, falls das Portal eine anzeigt.</summary>
    Task<string?> SaveDraftAsync(CancellationToken ct);

    /// <summary>Gibt das Absenden für diese Sitzung frei. Nur im echten Versand aufrufen.</summary>
    void AllowSubmit();

    /// <summary>
    /// Sendet den Antrag ab und liefert die Vorgangsnummer. Ohne <see cref="AllowSubmit"/> →
    /// <see cref="InvalidOperationException"/>. <see cref="SubmissionNotSentException"/> nur, wenn sicher ist, dass
    /// der Absenden-Klick nicht stattgefunden hat.
    /// </summary>
    Task<string> SubmitAsync(CancellationToken ct);

    /// <summary>
    /// Legt einen Screenshot der aktuellen Seite auf dem Volume ab und liefert seine ID (Dateiname ohne
    /// personenbezogene Daten) oder <c>null</c>, wenn Screenshots nicht konfiguriert sind. Der Screenshot selbst
    /// enthält Kundendaten und wird nie geloggt.
    /// </summary>
    Task<string?> CaptureScreenshotAsync(string label, CancellationToken ct);
}

/// <summary>Öffnet eine neue Portal-Sitzung (Browser) für einen Lauf.</summary>
public interface INetzeDuisburgPortalSessionFactory
{
    /// <param name="runId">ID des Laufs ohne personenbezogene Daten (z. B. Einreichungsschlüssel), für Screenshot-Namen.</param>
    Task<INetzeDuisburgPortalSession> OpenAsync(string runId, CancellationToken ct);
}

/// <summary>
/// Basis jeder Portal-Sitzung mit der zweiten Absenden-Sperre: <see cref="SubmitAsync"/> wirft ohne
/// <see cref="AllowSubmit"/>. Die erste Sperre ist der Ablauf selbst (nur der Versand ruft das Absenden auf).
/// </summary>
public abstract class NetzeDuisburgPortalSession : INetzeDuisburgPortalSession
{
    public abstract bool SupportsDraft { get; }

    public bool SubmitAllowed { get; private set; }

    public void AllowSubmit() => SubmitAllowed = true;

    public Task<string> SubmitAsync(CancellationToken ct)
    {
        if (!SubmitAllowed)
            throw new InvalidOperationException(
                "Absenden im Portal Netze Duisburg ist in dieser Sitzung nicht freigegeben (Probelauf/DryRun).");
        return SubmitCoreAsync(ct);
    }

    /// <summary>Der eigentliche Absenden-Klick; wird nur nach der Freigabe erreicht.</summary>
    protected abstract Task<string> SubmitCoreAsync(CancellationToken ct);

    public abstract Task LoginAsync(CancellationToken ct);

    public abstract Task CreateApplicationAsync(SubmissionKind kind, CancellationToken ct);

    public abstract Task FillPagesAsync(NabDataCard card, CancellationToken ct);

    public abstract Task UploadAsync(PortalUpload upload, CancellationToken ct);

    public abstract Task<string?> SaveDraftAsync(CancellationToken ct);

    public abstract Task<string?> CaptureScreenshotAsync(string label, CancellationToken ct);

    public abstract ValueTask DisposeAsync();
}
