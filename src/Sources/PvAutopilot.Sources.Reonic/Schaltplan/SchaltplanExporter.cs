using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Notifications;
using PvAutopilot.Core.Sources;
using PvAutopilot.Core.Submission;
using PvAutopilot.Sources.Reonic.Api;

namespace PvAutopilot.Sources.Reonic.Schaltplan;

/// <summary>Ergebnis von <see cref="SchaltplanExporter.GetAsync"/>: genau eins von Dokument oder Problem.</summary>
/// <param name="Problem">Fachliches Problem (ohne personenbezogene Daten).</param>
/// <param name="WarningOnly"><c>true</c> = das Problem ist im DryRun nur ein Hinweis (Export wegen <c>Reonic:WriteEnabled=false</c> nicht angestoßen).</param>
public sealed record SchaltplanOutcome(DocumentRef? Document, string? Problem, bool WarningOnly = false);

/// <summary>Der Checklisten-Export ist angestoßen, das PDF aber noch nicht fertig (<c>GET /files/{fileId}</c> = 404). Technisch: Retry über Hangfire.</summary>
public sealed class SchaltplanExportPendingException(string fileId)
    : HttpRequestException($"Reonic: Checklisten-Export {fileId} noch nicht fertig (GET files: HTTP 404), nächster Versuch per Job-Retry",
        null, HttpStatusCode.NotFound)
{
    public string FileId { get; } = fileId;
}

/// <summary>
/// Schaltplan aus dem PDF-Export der Checkliste „Baustellendokumentation“ (<see cref="ReonicOptions.Schaltplan"/>):
/// <list type="number">
/// <item>Checkliste lesen und die Signatur ihres Stands bilden (<see cref="ChecklistSignature"/>).</item>
/// <item>Liegt im Ledger <c>schaltplan-export:&lt;reonicProjekt&gt;:&lt;signatur&gt;</c> eine <c>fileId</c>, wird sie genommen.</item>
/// <item>Sonst – nur mit <see cref="ReonicOptions.WriteEnabled"/> – <c>POST …/export</c> und die <c>fileId</c> sofort im Ledger festhalten,
/// bevor irgendetwas anderes passiert.</item>
/// <item><c>GET /files/{fileId}</c>: 404 = PDF noch nicht fertig → <see cref="SchaltplanExportPendingException"/> (technisch, der Job
/// wiederholt später; kein Warten im Thread).</item>
/// <item>PDF über die signierte URL laden (24 h gültig, wird nicht gespeichert) und die Seiten mit dem Marker herausschneiden.</item>
/// </list>
/// Das Ergebnis ist ein <see cref="DocumentRef"/> mit der <c>fileId</c>; den Inhalt erzeugt <see cref="ReonicSchaltplanContentSource"/>
/// beim Abruf erneut (frische URL, gleicher Schnitt).
/// </summary>
/// <remarks>
/// Idempotenz: Für denselben Stand der Checkliste wird höchstens ein Export angestoßen, auch über Retries hinweg. Verbleibendes Fenster:
/// Stürzt der Prozess zwischen der erfolgreichen POST-Antwort und dem Ledger-Eintrag ab (oder ist die Datenbank genau dann weg), oder
/// legt Reonic den Export an und antwortet trotzdem mit 5xx, stößt der nächste Versuch einen zweiten Export an. Das ist harmlos
/// (eine zusätzliche PDF-Datei im Reonic-Projekt) und wird deshalb hingenommen. Zwei parallele Läufe: der Ledger nimmt nur den ersten
/// Eintrag, beide arbeiten danach mit dessen <c>fileId</c>.
/// <para>Log: nur Projekt-ID, <c>fileId</c>, Signatur, Seitenzahlen und Zustände – nie URLs, Dateiinhalte oder Antwort-Bodies.</para>
/// </remarks>
public sealed class SchaltplanExporter(
    ReonicApiClient api,
    ReonicFileDownloader downloader,
    ICrmWriteLedger ledger,
    IOptions<ReonicOptions> options,
    IOptions<SubmissionOptions> submission,
    IOptions<DocumentContentOptions> documents,
    ILogger<SchaltplanExporter> logger)
{
    /// <summary><see cref="DocumentRef.Source"/> des herausgeschnittenen Schaltplans; <see cref="DocumentRef.Reference"/> ist die <c>fileId</c>.</summary>
    public const string DocumentSource = "reonic-schaltplan";

    public const string FileName = "schaltplan.pdf";

    public const string ProblemChecklistMissing = "Reonic: Checkliste „Baustellendokumentation“ nicht im Projekt (Schaltplan)";
    public const string ProblemExportRejected = "Reonic: Schaltplan-Export abgelehnt (Checkliste „Baustellendokumentation“ leer?)";
    public const string ProblemMarkerNotFound = "Schaltplan nicht im Export gefunden";
    public const string ProblemUnreadable = "Reonic: Export der Baustellendokumentation ist kein lesbares PDF (Schaltplan)";
    public const string ProblemWriteDisabled =
        "Reonic: Schaltplan-Export nicht angestoßen, weil Reonic:WriteEnabled aus ist. Schreibrecht freigeben oder Schaltplan in der Checkliste „Beratung“ hochladen";

    public bool IsEnabled => options.Value.Schaltplan.IsEnabled;

    public static string LedgerKey(string projectId, string signature) => $"schaltplan-export:{projectId}:{signature}";

    public async Task<SchaltplanOutcome> GetAsync(string projectId, CancellationToken ct)
    {
        var config = options.Value;
        var templateId = config.Schaltplan.ChecklistTemplateId.Trim();

        var checklist = await api.GetChecklistJsonAsync(projectId, templateId, ct);
        if (checklist is not { } content)
            return new SchaltplanOutcome(null, ProblemChecklistMissing);

        var signature = ChecklistSignature.Compute(content);
        var key = LedgerKey(projectId, signature);

        string fileId;
        if (await ledger.FindAsync(key, ct) is { } known)
        {
            fileId = known.ExternalId;
            logger.LogDebug("Schaltplan-Export für Reonic-Projekt {ReonicProjectId}, Stand {ChecklistSignature}: Datei {FileId} aus dem Ledger",
                projectId, signature, fileId);
        }
        else
        {
            if (!config.WriteEnabled)
            {
                var dryRun = submission.Value.Mode == SubmissionMode.DryRun;
                logger.LogInformation(
                    "Schaltplan-Export für Reonic-Projekt {ReonicProjectId} nicht angestoßen: Reonic:WriteEnabled aus (DryRun: {DryRun})",
                    projectId, dryRun);
                return new SchaltplanOutcome(null, ProblemWriteDisabled, WarningOnly: dryRun);
            }

            var export = await api.ExportChecklistAsync(projectId, templateId, ct);
            if (export.Status == ChecklistExportStatus.Rejected)
            {
                logger.LogInformation("Schaltplan-Export für Reonic-Projekt {ReonicProjectId} abgelehnt: HTTP {StatusCode}", projectId, export.HttpStatus);
                return new SchaltplanOutcome(null, ProblemExportRejected);
            }

            fileId = export.FileId!;
            // Sofort festhalten, ohne Abbruch-Token: ein Abbruch des Jobs soll nicht genau hierhin fallen.
            if (!await ledger.RecordAsync(key, fileId, CancellationToken.None))
            {
                var winner = (await ledger.FindAsync(key, CancellationToken.None))?.ExternalId ?? fileId;
                logger.LogWarning(
                    "Schaltplan-Export für Reonic-Projekt {ReonicProjectId}, Stand {ChecklistSignature}: parallel zweimal angestoßen, Datei {FileId} wird genommen, {DuplicateFileId} nicht",
                    projectId, signature, winner, fileId);
                fileId = winner;
            }
            else
                logger.LogInformation("Schaltplan-Export für Reonic-Projekt {ReonicProjectId}, Stand {ChecklistSignature} angestoßen: Datei {FileId}",
                    projectId, signature, fileId);
        }

        var cut = await LoadAndCutAsync(fileId, ct);
        switch (cut.Status)
        {
            case LoadStatus.Pending:
                logger.LogInformation("Schaltplan-Export {FileId} für Reonic-Projekt {ReonicProjectId} noch nicht fertig, Retry", fileId, projectId);
                throw new SchaltplanExportPendingException(fileId);
            case LoadStatus.TooLarge:
                return new SchaltplanOutcome(null,
                    $"Reonic: Export der Baustellendokumentation ist größer als {documents.Value.MaxBytes / (1024 * 1024)} MB (Schaltplan)");
            case LoadStatus.Unreadable:
                logger.LogInformation("Schaltplan-Export {FileId} für Reonic-Projekt {ReonicProjectId} ist kein lesbares PDF", fileId, projectId);
                return new SchaltplanOutcome(null, ProblemUnreadable);
            case LoadStatus.MarkerNotFound:
                logger.LogInformation("Schaltplan-Export {FileId} für Reonic-Projekt {ReonicProjectId}: Marker auf keiner der {PageCount} Seiten",
                    fileId, projectId, cut.TotalPages);
                return new SchaltplanOutcome(null, ProblemMarkerNotFound);
        }

        logger.LogInformation("Schaltplan aus Export {FileId} für Reonic-Projekt {ReonicProjectId}: Seiten {Pages} von {PageCount}",
            fileId, projectId, string.Join(",", cut.Pages), cut.TotalPages);
        return new SchaltplanOutcome(new DocumentRef(DocumentKind.Schaltplan, DocumentSource, fileId, FileName), null);
    }

    /// <summary>Inhalt eines früher ermittelten Schaltplans (<see cref="DocumentRef.Reference"/> = <c>fileId</c>), für den Upload.</summary>
    /// <exception cref="DocumentUnavailableException">Export nicht (mehr) abrufbar oder Schaltplan nicht mehr darin (technisch).</exception>
    /// <exception cref="DocumentTooLargeException">Export größer als <see cref="DocumentContentOptions.MaxBytes"/>.</exception>
    public async Task<byte[]> GetContentAsync(string fileId, CancellationToken ct)
    {
        var cut = await LoadAndCutAsync(fileId, ct);
        return cut.Status switch
        {
            LoadStatus.Ok => cut.Pdf!,
            LoadStatus.TooLarge => throw new DocumentTooLargeException(DocumentKind.Schaltplan, DocumentSource, documents.Value.MaxBytes),
            _ => throw new DocumentUnavailableException($"Reonic-Schaltplan nicht abrufbar (Export {fileId}: {cut.Status})"),
        };
    }

    private enum LoadStatus { Ok, Pending, TooLarge, Unreadable, MarkerNotFound }

    private sealed record LoadResult(LoadStatus Status, byte[]? Pdf = null, IReadOnlyList<int>? PageList = null, int TotalPages = 0)
    {
        public IReadOnlyList<int> Pages => PageList ?? [];
    }

    private async Task<LoadResult> LoadAndCutAsync(string fileId, CancellationToken ct)
    {
        var file = await api.GetFileAsync(fileId, ct);
        if (file is null)
            return new LoadResult(LoadStatus.Pending);
        if (string.IsNullOrWhiteSpace(file.Url))
            throw new InvalidOperationException($"Reonic GET files/{fileId}: Antwort ohne Download-URL.");

        var download = await downloader.FetchAsync(file.Url, documents.Value.MaxBytes, ct);
        switch (download.Status)
        {
            case FileFetchStatus.TooLarge:
                return new LoadResult(LoadStatus.TooLarge);
            case FileFetchStatus.Unavailable:
                // Die URL ist gerade frisch geholt: nicht abrufbar ist hier technisch (Retry), nie mit URL in der Meldung.
                throw new HttpRequestException($"Reonic-Datei {fileId}: Download über die signierte URL nicht möglich");
        }

        var cut = SchaltplanPdf.Cut(download.Content!, options.Value.Schaltplan.PageMarker);
        return cut.Status switch
        {
            SchaltplanCutStatus.Ok => new LoadResult(LoadStatus.Ok, cut.Pdf, cut.Pages, cut.TotalPages),
            SchaltplanCutStatus.MarkerNotFound => new LoadResult(LoadStatus.MarkerNotFound, TotalPages: cut.TotalPages),
            _ => new LoadResult(LoadStatus.Unreadable),
        };
    }
}

/// <summary>Liefert den Inhalt des herausgeschnittenen Schaltplans (<see cref="SchaltplanExporter.DocumentSource"/>).</summary>
public sealed class ReonicSchaltplanContentSource(SchaltplanExporter exporter) : IDocumentContentSource
{
    public IReadOnlyCollection<string> Sources { get; } = [SchaltplanExporter.DocumentSource];

    public async Task<DocumentContent> GetContentAsync(DocumentRef document, CancellationToken ct) =>
        new(await exporter.GetContentAsync(document.Reference, ct), "application/pdf", document.FileName);
}
