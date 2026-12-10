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
/// Schaltplan aus der Checkliste „Baustellendokumentation“ (<see cref="ReonicOptions.Schaltplan"/>).
/// <list type="number">
/// <item>Checkliste lesen, Signatur des Stands bilden (<see cref="ChecklistSignature"/>) und den Schaltplan-Platz suchen
/// (<see cref="SchaltplanAttachmentFinder"/>). Kein Platz oder leer → fachliches Problem, <b>kein Export</b>.</item>
/// <item><b>Direktweg (Regelfall):</b> die hochgeladenen Dateien über ihre signierten URLs laden (nicht speichern) und zu einem PDF
/// zusammensetzen – PDFs unverändert, Bilder je auf eine Seite. Kein Schreiben in Reonic, nichts Asynchrones, keine Nachbar-Items.</item>
/// <item><b>Export (Rückfall)</b>, nur wenn ein Bild nicht einbettbar ist (z. B. HEIC/WebP) und nur mit
/// <see cref="ReonicOptions.WriteEnabled"/>: Ledger <c>schaltplan-export:&lt;projekt&gt;:&lt;signatur&gt;</c> → sonst <c>POST …/export</c> und
/// <c>fileId</c> sofort festhalten → <c>GET /files/{fileId}</c> (404 = noch nicht fertig → <see cref="SchaltplanExportPendingException"/>, Job-Retry)
/// → Seiten mit dem Marker schneiden. Bleibt die Datei über eine Stunde nach dem Eintrag 404 (Generierung in Reonic fehlgeschlagen), wird
/// einmal neu exportiert (Schlüssel mit <c>:2</c>); bleibt auch dieser Export über eine Stunde aus → fachliches Problem.</item>
/// </list>
/// Den Inhalt erzeugt <see cref="ReonicSchaltplanContentSource"/> beim Upload aus der Referenz neu (<see cref="DirectReference"/> bzw.
/// <see cref="ExportReference"/>).
/// </summary>
/// <remarks>
/// Idempotenz des Exports: höchstens ein Export je Stand (plus ein Neuversuch nach Fehlschlag). Verbleibendes Fenster: Absturz zwischen
/// POST-Antwort und Ledger-Eintrag oder 5xx trotz angelegtem Export → ein zweiter Export (eine zusätzliche PDF-Datei in Reonic).
/// <para>Log: nur Projekt-ID, <c>fileId</c>, Signatur, Seitenzahlen und Zustände – nie URLs, Dateiinhalte oder Antwort-Bodies.</para>
/// </remarks>
public sealed class SchaltplanExporter(
    ReonicApiClient api,
    ReonicFileDownloader downloader,
    ICrmWriteLedger ledger,
    IOptions<ReonicOptions> options,
    IOptions<SubmissionOptions> submission,
    IOptions<DocumentContentOptions> documents,
    ILogger<SchaltplanExporter> logger,
    TimeProvider? time = null)
{
    /// <summary><see cref="DocumentRef.Source"/> des Schaltplans; <see cref="DocumentRef.Reference"/> siehe <see cref="DirectReference"/>/<see cref="ExportReference"/>.</summary>
    public const string DocumentSource = "reonic-schaltplan";

    public const string FileName = "schaltplan.pdf";

    /// <summary>Nach dieser Zeit ohne fertiges PDF gilt ein Export als in Reonic fehlgeschlagen.</summary>
    public static readonly TimeSpan ExportTimeout = TimeSpan.FromHours(1);

    public const string ProblemChecklistMissing = "Reonic: Checkliste „Baustellendokumentation“ nicht im Projekt (Schaltplan)";
    public const string ProblemNotUploaded = "Schaltplan in der Baustellendokumentation nicht hochgeladen";
    public const string ProblemUnreadable = "Reonic: Schaltplan in der Baustellendokumentation ist kein lesbares PDF";
    public const string ProblemExportRejected = "Reonic: Schaltplan-Export abgelehnt (Checkliste „Baustellendokumentation“ leer?)";
    public const string ProblemExportFailed = "Export in Reonic fehlgeschlagen (Schaltplan aus der Baustellendokumentation, auch nach erneutem Export nicht verfügbar)";
    public const string ProblemMarkerNotFound = "Schaltplan nicht im Export gefunden";
    public const string ProblemWriteDisabled =
        "Reonic: Schaltplan-Bild nur über den Export lesbar, der Export ist nicht angestoßen, weil Reonic:WriteEnabled aus ist. Schreibrecht freigeben oder den Schaltplan als PDF/JPEG/PNG hochladen";

    private const string DirectPrefix = "checklist:";
    private const string ExportPrefix = "export:";

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public bool IsEnabled => options.Value.Schaltplan.IsEnabled;

    public static string LedgerKey(string projectId, string signature) => $"schaltplan-export:{projectId}:{signature}";

    /// <summary>Referenz für den Direktweg: Signatur und Projekt, nie die (signierte) Anhang-URL.</summary>
    public static string DirectReference(string signature, string projectId) => $"{DirectPrefix}{signature}:{projectId}";

    public static string ExportReference(string fileId) => ExportPrefix + fileId;

    private string TemplateId => options.Value.Schaltplan.ChecklistTemplateId.Trim();

    private string Marker => options.Value.Schaltplan.PageMarker;

    public async Task<SchaltplanOutcome> GetAsync(string projectId, CancellationToken ct)
    {
        var checklist = await api.GetChecklistJsonAsync(projectId, TemplateId, ct);
        if (checklist is not { } content)
            return new SchaltplanOutcome(null, ProblemChecklistMissing);

        var signature = ChecklistSignature.Compute(content);
        var attachments = SchaltplanAttachmentFinder.Find(content, Marker);
        if (!attachments.SlotFound || attachments.Files.Count == 0)
        {
            logger.LogInformation("Reonic-Projekt {ReonicProjectId}: Schaltplan-Platz der Baustellendokumentation {SlotState}",
                projectId, attachments.SlotFound ? "leer" : "nicht gefunden");
            return new SchaltplanOutcome(null, ProblemNotUploaded);
        }

        var direct = await AssembleAsync(attachments.Files, ct);
        switch (direct.Status)
        {
            case DirectStatus.Ok:
                logger.LogInformation(
                    "Schaltplan für Reonic-Projekt {ReonicProjectId} direkt aus {FileCount} Anhängen (Stand {ChecklistSignature}): {PageCount} Seiten",
                    projectId, attachments.Files.Count, signature, direct.PageCount);
                return Found(DirectReference(signature, projectId));
            case DirectStatus.TooLarge:
                return new SchaltplanOutcome(null, TooLargeProblem());
            case DirectStatus.UnreadablePdf:
                logger.LogInformation("Reonic-Projekt {ReonicProjectId}: Schaltplan-PDF nicht lesbar", projectId);
                return new SchaltplanOutcome(null, ProblemUnreadable);
            default:
                logger.LogInformation("Reonic-Projekt {ReonicProjectId}: Schaltplan-Bild nicht einbettbar, Rückfall auf den Checklisten-Export", projectId);
                return await ExportAsync(projectId, signature, ct);
        }
    }

    /// <summary>Inhalt eines früher ermittelten Schaltplans für den Upload.</summary>
    /// <exception cref="DocumentUnavailableException">Nicht (mehr) abrufbar (technisch).</exception>
    /// <exception cref="DocumentTooLargeException">Größer als <see cref="DocumentContentOptions.MaxBytes"/>.</exception>
    public async Task<byte[]> GetContentAsync(string reference, CancellationToken ct)
    {
        if (reference.StartsWith(DirectPrefix, StringComparison.Ordinal))
            return await GetDirectContentAsync(reference[DirectPrefix.Length..], ct);

        var fileId = reference.StartsWith(ExportPrefix, StringComparison.Ordinal) ? reference[ExportPrefix.Length..] : reference;
        var cut = await LoadAndCutAsync(fileId, ct);
        return cut.Status switch
        {
            LoadStatus.Ok => cut.Pdf!,
            LoadStatus.TooLarge => throw new DocumentTooLargeException(DocumentKind.Schaltplan, DocumentSource, documents.Value.MaxBytes),
            _ => throw new DocumentUnavailableException($"Reonic-Schaltplan nicht abrufbar (Export {fileId}: {cut.Status})"),
        };
    }

    private async Task<byte[]> GetDirectContentAsync(string signatureAndProject, CancellationToken ct)
    {
        var separator = signatureAndProject.IndexOf(':');
        if (separator <= 0)
            throw new DocumentUnavailableException("Reonic-Schaltplan: ungültige Referenz");
        var signature = signatureAndProject[..separator];
        var projectId = signatureAndProject[(separator + 1)..];

        var checklist = await api.GetChecklistJsonAsync(projectId, TemplateId, ct)
            ?? throw new DocumentUnavailableException("Reonic-Schaltplan nicht abrufbar: Checkliste „Baustellendokumentation“ nicht mehr im Projekt");
        if (ChecklistSignature.Compute(checklist) != signature)
            logger.LogWarning("Reonic-Projekt {ReonicProjectId}: Baustellendokumentation seit der Datenkarte geändert, Schaltplan im aktuellen Stand", projectId);

        var direct = await AssembleAsync(SchaltplanAttachmentFinder.Find(checklist, Marker).Files, ct);
        return direct.Status switch
        {
            DirectStatus.Ok => direct.Pdf!,
            DirectStatus.TooLarge => throw new DocumentTooLargeException(DocumentKind.Schaltplan, DocumentSource, documents.Value.MaxBytes),
            _ => throw new DocumentUnavailableException($"Reonic-Schaltplan nicht abrufbar ({direct.Status})"),
        };
    }

    private SchaltplanOutcome Found(string reference) =>
        new(new DocumentRef(DocumentKind.Schaltplan, DocumentSource, reference, FileName), null);

    private string TooLargeProblem() =>
        $"Reonic: Schaltplan aus der Baustellendokumentation ist größer als {documents.Value.MaxBytes / (1024 * 1024)} MB";

    // ---- Direktweg ----------------------------------------------------------------------------------------------------------

    private enum DirectStatus { Ok, NoFiles, TooLarge, UnreadablePdf, UnsupportedImage }

    private sealed record DirectResult(DirectStatus Status, byte[]? Pdf = null, int PageCount = 0);

    private async Task<DirectResult> AssembleAsync(IReadOnlyList<SchaltplanFile> files, CancellationToken ct)
    {
        if (files.Count == 0)
            return new DirectResult(DirectStatus.NoFiles);

        var max = documents.Value.MaxBytes;
        var contents = new List<(SchaltplanFileType, byte[])>(files.Count);
        long total = 0;
        foreach (var file in files)
        {
            var download = await downloader.FetchAsync(file.Url, max, ct);
            switch (download.Status)
            {
                case FileFetchStatus.TooLarge:
                    return new DirectResult(DirectStatus.TooLarge);
                case FileFetchStatus.Unavailable:
                    // Die URL ist gerade frisch gelesen: nicht abrufbar ist technisch (Retry), nie mit URL in der Meldung.
                    throw new HttpRequestException("Reonic-Schaltplan-Anhang: Download über die signierte URL nicht möglich");
            }
            total += download.Content!.LongLength;
            if (total > max)
                return new DirectResult(DirectStatus.TooLarge);
            contents.Add((file.Type, download.Content));
        }

        var assembly = SchaltplanPdf.Assemble(contents);
        return assembly.Status switch
        {
            SchaltplanAssemblyStatus.Ok when assembly.Pdf!.LongLength > max => new DirectResult(DirectStatus.TooLarge),
            SchaltplanAssemblyStatus.Ok => new DirectResult(DirectStatus.Ok, assembly.Pdf, assembly.PageCount),
            SchaltplanAssemblyStatus.UnreadablePdf => new DirectResult(DirectStatus.UnreadablePdf),
            _ => new DirectResult(DirectStatus.UnsupportedImage),
        };
    }

    // ---- Export (Rückfall) -------------------------------------------------------------------------------------------------

    private async Task<SchaltplanOutcome> ExportAsync(string projectId, string signature, CancellationToken ct)
    {
        var key = LedgerKey(projectId, signature);
        var retryKey = key + ":2";

        string fileId;
        DateTimeOffset startedAt;
        bool isRetry;
        if (await ledger.FindAsync(retryKey, ct) is { } second)
            (fileId, startedAt, isRetry) = (second.ExternalId, second.CreatedAt, true);
        else if (await ledger.FindAsync(key, ct) is { } first)
            (fileId, startedAt, isRetry) = (first.ExternalId, first.CreatedAt, false);
        else
        {
            if (!options.Value.WriteEnabled)
                return WriteDisabled(projectId);
            var started = await StartExportAsync(projectId, signature, key, ct);
            if (started.Outcome is { } rejected)
                return rejected;
            (fileId, startedAt, isRetry) = (started.FileId!, _time.GetUtcNow(), false);
        }

        var cut = await LoadAndCutAsync(fileId, ct);
        switch (cut.Status)
        {
            case LoadStatus.Pending:
                if (_time.GetUtcNow() - startedAt <= ExportTimeout)
                {
                    logger.LogInformation("Schaltplan-Export {FileId} für Reonic-Projekt {ReonicProjectId} noch nicht fertig, Retry", fileId, projectId);
                    throw new SchaltplanExportPendingException(fileId);
                }
                if (isRetry)
                {
                    logger.LogWarning("Schaltplan-Export {FileId} für Reonic-Projekt {ReonicProjectId} auch nach Neuversuch nicht fertig", fileId, projectId);
                    return new SchaltplanOutcome(null, ProblemExportFailed);
                }
                logger.LogWarning("Schaltplan-Export {FileId} für Reonic-Projekt {ReonicProjectId} seit über {TimeoutMinutes} min nicht fertig, einmal neu exportieren",
                    fileId, projectId, ExportTimeout.TotalMinutes);
                if (!options.Value.WriteEnabled)
                    return new SchaltplanOutcome(null, ProblemExportFailed);
                var again = await StartExportAsync(projectId, signature, retryKey, ct);
                if (again.Outcome is { } rejectedAgain)
                    return rejectedAgain;
                throw new SchaltplanExportPendingException(again.FileId!);
            case LoadStatus.TooLarge:
                return new SchaltplanOutcome(null, TooLargeProblem());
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
        return Found(ExportReference(fileId));
    }

    private SchaltplanOutcome WriteDisabled(string projectId)
    {
        var dryRun = submission.Value.Mode == SubmissionMode.DryRun;
        logger.LogInformation("Schaltplan-Export für Reonic-Projekt {ReonicProjectId} nicht angestoßen: Reonic:WriteEnabled aus (DryRun: {DryRun})",
            projectId, dryRun);
        return new SchaltplanOutcome(null, ProblemWriteDisabled, WarningOnly: dryRun);
    }

    /// <summary>POST, dann die <c>fileId</c> sofort im Ledger festhalten (ohne Abbruch-Token). Bei parallelem Lauf gilt der erste Eintrag.</summary>
    private async Task<(string? FileId, SchaltplanOutcome? Outcome)> StartExportAsync(string projectId, string signature, string key, CancellationToken ct)
    {
        var export = await api.ExportChecklistAsync(projectId, TemplateId, ct);
        if (export.Status == ChecklistExportStatus.Rejected)
        {
            logger.LogInformation("Schaltplan-Export für Reonic-Projekt {ReonicProjectId} abgelehnt: HTTP {StatusCode}", projectId, export.HttpStatus);
            return (null, new SchaltplanOutcome(null, ProblemExportRejected));
        }

        var fileId = export.FileId!;
        if (!await ledger.RecordAsync(key, fileId, CancellationToken.None))
        {
            var winner = (await ledger.FindAsync(key, CancellationToken.None))?.ExternalId ?? fileId;
            logger.LogWarning(
                "Schaltplan-Export für Reonic-Projekt {ReonicProjectId}, Stand {ChecklistSignature}: parallel zweimal angestoßen, Datei {FileId} wird genommen, {DuplicateFileId} nicht",
                projectId, signature, winner, fileId);
            return (winner, null);
        }
        logger.LogInformation("Schaltplan-Export für Reonic-Projekt {ReonicProjectId}, Stand {ChecklistSignature} angestoßen: Datei {FileId} ({LedgerKey})",
            projectId, signature, fileId, key);
        return (fileId, null);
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
                throw new HttpRequestException($"Reonic-Datei {fileId}: Download über die signierte URL nicht möglich");
        }

        var cut = SchaltplanPdf.Cut(download.Content!, Marker);
        return cut.Status switch
        {
            SchaltplanCutStatus.Ok => new LoadResult(LoadStatus.Ok, cut.Pdf, cut.Pages, cut.TotalPages),
            SchaltplanCutStatus.MarkerNotFound => new LoadResult(LoadStatus.MarkerNotFound, TotalPages: cut.TotalPages),
            _ => new LoadResult(LoadStatus.Unreadable),
        };
    }
}

/// <summary>Liefert den Inhalt des Schaltplans (<see cref="SchaltplanExporter.DocumentSource"/>).</summary>
public sealed class ReonicSchaltplanContentSource(SchaltplanExporter exporter) : IDocumentContentSource
{
    public IReadOnlyCollection<string> Sources { get; } = [SchaltplanExporter.DocumentSource];

    public async Task<DocumentContent> GetContentAsync(DocumentRef document, CancellationToken ct) =>
        new(await exporter.GetContentAsync(document.Reference, ct), "application/pdf", document.FileName);
}
