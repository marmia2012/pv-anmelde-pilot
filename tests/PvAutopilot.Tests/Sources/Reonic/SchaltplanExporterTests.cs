using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PdfSharp.Pdf;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Sources;
using PvAutopilot.Core.Submission;
using PvAutopilot.Sources.Reonic;
using PvAutopilot.Sources.Reonic.Api;
using PvAutopilot.Sources.Reonic.Schaltplan;
using PvAutopilot.Tests.Sources.HubSpot;
using static PvAutopilot.Tests.Sources.Reonic.ReonicFixtures;

namespace PvAutopilot.Tests.Sources.Reonic;

public class SchaltplanExporterTests
{
    private const string BaseUrl = "https://api.reonic.test/rest/v3/";
    private const string SiteTemplateId = "33333333-3333-4333-8333-333333333333";
    private const string FileId = "file-export-1";
    private const string DownloadUrl = "https://download.example/exports/file-export-1.pdf";

    private readonly RoutingHandler _api = new();
    private readonly RoutingHandler _download = new();
    private readonly InMemoryCrmWriteLedger _ledger = new();
    private readonly ReonicOptions _options = new()
    {
        ChecklistTemplateId = ChecklistTemplateId,
        WriteEnabled = true,
        Schaltplan = new SchaltplanExportOptions { ChecklistTemplateId = SiteTemplateId },
    };
    private SubmissionMode _mode = SubmissionMode.DryRun;
    private int _posts;

    private static string SiteChecklistPath => $"checklists/{ProjectId}/{SiteTemplateId}";
    private static string ExportPath => $"{SiteChecklistPath}/export";

    public SchaltplanExporterTests()
    {
        _api.Routes[("GET", SiteChecklistPath)] = _ => Json(SiteChecklist());
        _api.Routes[("POST", ExportPath)] = _ =>
        {
            _posts++;
            return Json($$"""{ "fileId": "{{FileId}}" }""");
        };
        _api.Routes[("GET", $"files/{FileId}")] = _ => Json(FileResponse());
        _download.Routes[("GET", "/exports/file-export-1.pdf")] = _ => Pdf(TestPdf("Deckblatt Baustellendokumentation", "Schaltplan", "Fotos Montage"));
    }

    private SchaltplanExporter Exporter() =>
        new(new ReonicApiClient(new HttpClient(_api) { BaseAddress = new Uri(BaseUrl) }),
            new ReonicFileDownloader(new HttpClient(_download)),
            _ledger,
            Options.Create(_options),
            Options.Create(new SubmissionOptions { Mode = _mode }),
            Options.Create(new DocumentContentOptions()),
            NullLogger<SchaltplanExporter>.Instance);

    // ---- Ablauf und Idempotenz ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Export_is_started_once_and_the_schaltplan_document_points_to_the_file()
    {
        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Null(outcome.Problem);
        var document = Assert.IsType<DocumentRef>(outcome.Document);
        Assert.Equal((DocumentKind.Schaltplan, SchaltplanExporter.DocumentSource, FileId), (document.Kind, document.Source, document.Reference));
        Assert.Equal(1, _posts);
        var record = Assert.Single(_ledger.Records);
        Assert.StartsWith($"schaltplan-export:{ProjectId}:", record.Key);
        Assert.Equal(FileId, record.Value.ExternalId);
    }

    [Fact]
    public async Task Ledger_entry_is_reused_without_a_second_post()
    {
        await Exporter().GetAsync(ProjectId, default);
        var second = await Exporter().GetAsync(ProjectId, default);

        Assert.NotNull(second.Document);
        Assert.Equal(1, _posts);
    }

    [Fact]
    public async Task Existing_ledger_entry_is_used_even_without_write_permission()
    {
        _ledger.Records[SchaltplanExporter.LedgerKey(ProjectId, Signature(SiteChecklist()))] =
            new() { Key = "x", ExternalId = FileId, CreatedAt = DateTimeOffset.UnixEpoch };
        _options.WriteEnabled = false;

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(FileId, outcome.Document?.Reference);
        Assert.Equal(0, _posts);
    }

    [Fact]
    public async Task File_id_is_recorded_before_the_file_is_requested()
    {
        bool? recordedBeforeGet = null;
        _api.Routes[("GET", $"files/{FileId}")] = _ =>
        {
            recordedBeforeGet = _ledger.Records.Values.Any(r => r.ExternalId == FileId);
            return Json(FileResponse());
        };

        await Exporter().GetAsync(ProjectId, default);

        Assert.True(recordedBeforeGet);
    }

    [Fact]
    public async Task Export_not_ready_is_a_technical_error_and_the_retry_does_not_export_again()
    {
        _api.Routes[("GET", $"files/{FileId}")] = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        var error = await Assert.ThrowsAsync<SchaltplanExportPendingException>(() => Exporter().GetAsync(ProjectId, default));
        Assert.IsAssignableFrom<HttpRequestException>(error);
        Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);
        Assert.Equal(FileId, Assert.Single(_ledger.Records).Value.ExternalId);

        // Job-Retry: der Export ist inzwischen fertig.
        _api.Routes[("GET", $"files/{FileId}")] = _ => Json(FileResponse());
        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.NotNull(outcome.Document);
        Assert.Equal(1, _posts);
    }

    [Fact]
    public async Task Changed_checklist_starts_a_new_export()
    {
        await Exporter().GetAsync(ProjectId, default);
        _api.Routes[("GET", SiteChecklistPath)] = _ => Json(SiteChecklist(schaltplanUrl: "https://files.example/schaltplan-neu.pdf"));

        await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(2, _posts);
        Assert.Equal(2, _ledger.Records.Count);
    }

    [Fact]
    public async Task Parallel_export_uses_the_file_id_of_the_first_ledger_entry()
    {
        var key = SchaltplanExporter.LedgerKey(ProjectId, Signature(SiteChecklist()));
        _api.Routes[("POST", ExportPath)] = _ =>
        {
            _posts++;
            // Ein paralleler Lauf hat zwischen Prüfung und Eintrag schon exportiert.
            _ledger.Records[key] = new() { Key = key, ExternalId = FileId, CreatedAt = DateTimeOffset.UnixEpoch };
            return Json("""{ "fileId": "file-export-duplicate" }""");
        };

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(FileId, outcome.Document?.Reference);
        Assert.Equal(FileId, _ledger.Records[key].ExternalId);
    }

    [Fact]
    public async Task Export_post_uses_the_site_documentation_template_and_is_not_retried_on_server_errors()
    {
        HttpRequestMessage? post = null;
        _api.Routes[("POST", ExportPath)] = request =>
        {
            post = request;
            return new HttpResponseMessage(HttpStatusCode.BadGateway);
        };

        await Assert.ThrowsAsync<HttpRequestException>(() => Exporter().GetAsync(ProjectId, default));

        Assert.NotNull(post);
        Assert.True(post!.Options.TryGetValue(PvAutopilot.Core.Http.ExponentialBackoffHandler.RateLimitOnly, out var rateLimitOnly) && rateLimitOnly);
        Assert.Empty(_ledger.Records);
    }

    // ---- Schnitt ---------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Only_pages_with_the_marker_are_cut_out()
    {
        _download.Routes[("GET", "/exports/file-export-1.pdf")] = _ =>
            Pdf(TestPdf("Deckblatt", "Schaltplan Seite 1", "Fotos", "Uebersichtsschaltplan Seite 2"));

        var outcome = await Exporter().GetAsync(ProjectId, default);
        var content = await new ReonicSchaltplanContentSource(Exporter()).GetContentAsync(outcome.Document!, default);

        Assert.Equal("application/pdf", content.ContentType);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(content.Bytes);
        var texts = pdf.GetPages().Select(p => p.Text).ToList();
        Assert.Equal(2, texts.Count);
        Assert.Contains("Seite1", texts[0].Replace(" ", ""));
        Assert.Contains("Seite2", texts[1].Replace(" ", ""));
    }

    [Fact]
    public async Task Configured_marker_is_used_case_insensitive()
    {
        _options.Schaltplan.PageMarker = "einpolig";
        _download.Routes[("GET", "/exports/file-export-1.pdf")] = _ => Pdf(TestPdf("Schaltplan Hinweis", "EINPOLIGE Darstellung"));

        var outcome = await Exporter().GetAsync(ProjectId, default);
        var bytes = await Exporter().GetContentAsync(outcome.Document!.Reference, default);

        using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
        Assert.Equal(1, pdf.NumberOfPages);
    }

    [Fact]
    public async Task Missing_marker_is_a_business_problem()
    {
        _download.Routes[("GET", "/exports/file-export-1.pdf")] = _ => Pdf(TestPdf("Deckblatt", "Fotos"));

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Null(outcome.Document);
        Assert.Equal(SchaltplanExporter.ProblemMarkerNotFound, outcome.Problem);
        Assert.False(outcome.WarningOnly);
    }

    [Fact]
    public async Task Unreadable_export_is_a_business_problem()
    {
        _download.Routes[("GET", "/exports/file-export-1.pdf")] = _ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent("kein pdf"u8.ToArray()) };

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(SchaltplanExporter.ProblemUnreadable, outcome.Problem);
    }

    // ---- Fachliche Fehler ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Rejected_export_is_a_business_problem_without_ledger_entry()
    {
        _api.Routes[("POST", ExportPath)] = _ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{ "message": "Checklist is empty" }""", Encoding.UTF8, "application/json"),
        };

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Null(outcome.Document);
        Assert.Equal(SchaltplanExporter.ProblemExportRejected, outcome.Problem);
        Assert.Empty(_ledger.Records);
        Assert.DoesNotContain(_api.Calls, c => c.StartsWith("GET files/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Missing_site_checklist_is_a_business_problem()
    {
        _api.Routes.Remove(("GET", SiteChecklistPath));

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(SchaltplanExporter.ProblemChecklistMissing, outcome.Problem);
        Assert.Equal(0, _posts);
    }

    [Theory]
    [InlineData(SubmissionMode.DryRun, true)]
    [InlineData(SubmissionMode.Review, false)]
    [InlineData(SubmissionMode.Live, false)]
    public async Task Without_write_permission_nothing_is_exported(SubmissionMode mode, bool warningOnly)
    {
        _options.WriteEnabled = false;
        _mode = mode;

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(0, _posts);
        Assert.DoesNotContain(_api.Calls, c => c.StartsWith("POST", StringComparison.Ordinal));
        Assert.Empty(_ledger.Records);
        Assert.Equal(SchaltplanExporter.ProblemWriteDisabled, outcome.Problem);
        Assert.Equal(warningOnly, outcome.WarningOnly);
    }

    // ---- Signatur ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void Signature_ignores_property_order_signed_url_queries_and_expiry()
    {
        var a = Signature("""{ "data": { "a": 1, "url": "https://files.example/x.pdf?sig=1&exp=10", "expiresAt": "2026-12-10T00:00:00Z" } }""");
        var b = Signature("""{ "data": { "expiresAt": "2026-12-11T00:00:00Z", "url": "https://files.example/x.pdf?sig=2&exp=20", "a": 1 } }""");
        var changedFile = Signature("""{ "data": { "a": 1, "url": "https://files.example/y.pdf?sig=1" } }""");
        var changedValue = Signature("""{ "data": { "a": 2, "url": "https://files.example/x.pdf?sig=1" } }""");

        Assert.Equal(a, b);
        Assert.NotEqual(a, changedFile);
        Assert.NotEqual(a, changedValue);
        Assert.Equal(16, a.Length);
    }

    // ---- Planungsquelle: Fallback auf den Checklisten-Platz -----------------------------------------------------------------

    private ReonicPlanningDataSource PlanningSource()
    {
        _api.Routes[("GET", $"residentialProjects/{ProjectId}")] = _ => Json(Project());
        _api.Routes[("GET", $"residentialProjects/{ProjectId}/variants/{VariantId}")] = _ => Json(Variant());
        _api.Routes[("GET", $"residentialProjects/{ProjectId}/signatureRequests")] = _ => Json(SignatureRequests());
        _api.Routes[("GET", ChecklistPath(ProjectId))] = _ => Json(Checklist());
        foreach (var (path, json) in Components)
            _api.Routes[("GET", path)] = _ => Json(json);
        return new ReonicPlanningDataSource(new ReonicApiClient(new HttpClient(_api) { BaseAddress = new Uri(BaseUrl) }),
            Options.Create(_options), NullLogger<ReonicPlanningDataSource>.Instance, Exporter());
    }

    [Fact]
    public async Task Exported_schaltplan_replaces_the_checklist_slot()
    {
        var data = await PlanningSource().GetPlanningDataAsync(ProjectId, default);

        var schaltplan = Assert.Single(data.Dokumente, d => d.Kind == DocumentKind.Schaltplan);
        Assert.Equal((SchaltplanExporter.DocumentSource, FileId), (schaltplan.Source, schaltplan.Reference));
        Assert.Empty(data.Problems);
        Assert.Empty(data.Warnings);
    }

    [Fact]
    public async Task Checklist_slot_is_the_fallback_when_the_export_fails()
    {
        _options.WriteEnabled = false;
        _mode = SubmissionMode.Live;

        var data = await PlanningSource().GetPlanningDataAsync(ProjectId, default);

        var schaltplan = Assert.Single(data.Dokumente, d => d.Kind == DocumentKind.Schaltplan);
        Assert.Equal(("reonic-checklist", "https://files.example/schaltplan.pdf"), (schaltplan.Source, schaltplan.Reference));
        Assert.Empty(data.Problems);
        Assert.Contains(data.Warnings, w => w.StartsWith(SchaltplanExporter.ProblemWriteDisabled, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_slot_and_export_the_missing_schaltplan_is_a_problem()
    {
        _download.Routes[("GET", "/exports/file-export-1.pdf")] = _ => Pdf(TestPdf("Deckblatt"));
        var source = PlanningSource();
        _api.Routes[("GET", ChecklistPath(ProjectId))] = _ => Json(Checklist().Replace("Übersichtsschaltplan", "Sonstige Unterlage"));

        var data = await source.GetPlanningDataAsync(ProjectId, default);

        Assert.DoesNotContain(data.Dokumente, d => d.Kind == DocumentKind.Schaltplan);
        Assert.Contains(SchaltplanExporter.ProblemMarkerNotFound, data.Problems);
    }

    [Fact]
    public async Task Missing_write_permission_without_slot_is_only_a_warning_in_dry_run()
    {
        _options.WriteEnabled = false;
        var source = PlanningSource();
        _api.Routes[("GET", ChecklistPath(ProjectId))] = _ => Json(Checklist().Replace("Übersichtsschaltplan", "Sonstige Unterlage"));

        var data = await source.GetPlanningDataAsync(ProjectId, default);

        Assert.Empty(data.Problems);
        Assert.Contains(SchaltplanExporter.ProblemWriteDisabled, data.Warnings);
    }

    [Fact]
    public async Task Order_transfer_does_not_export()
    {
        var data = await PlanningSource().GetPlanningDataAsync(ProjectId, default, signatureRequestId: "sig-1");

        Assert.Equal(0, _posts);
        Assert.DoesNotContain(_api.Calls, c => c.Contains(SiteTemplateId, StringComparison.Ordinal));
        Assert.Equal("reonic-checklist", Assert.Single(data.Dokumente, d => d.Kind == DocumentKind.Schaltplan).Source);
    }

    [Fact]
    public async Task Disabled_export_leaves_the_checklist_slot_untouched()
    {
        _options.Schaltplan.ChecklistTemplateId = "";

        var data = await PlanningSource().GetPlanningDataAsync(ProjectId, default);

        Assert.Equal("reonic-checklist", Assert.Single(data.Dokumente, d => d.Kind == DocumentKind.Schaltplan).Source);
        Assert.DoesNotContain(_api.Calls, c => c.Contains(SiteTemplateId, StringComparison.Ordinal));
    }

    // ---- Optionen --------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("", "tpl", false)]
    [InlineData("Schaltplan", "", true)]
    [InlineData("Schaltplan", "tpl-site", true)]
    [InlineData("Schaltplan", "a/b", false)]
    public void Validator_checks_marker_and_template(string marker, string templateId, bool valid)
    {
        var options = new ReonicOptions { Schaltplan = new SchaltplanExportOptions { PageMarker = marker, ChecklistTemplateId = templateId } };

        Assert.Equal(valid, new SchaltplanExportOptionsValidator().Validate(null, options).Succeeded);
    }

    [Fact]
    public void Defaults_keep_export_off_and_writing_disabled()
    {
        var options = new ReonicOptions();

        Assert.False(options.WriteEnabled);
        Assert.False(options.Schaltplan.IsEnabled);
        Assert.Equal("Schaltplan", options.Schaltplan.PageMarker);
    }

    // ---- Hilfen ------------------------------------------------------------------------------------------------------------

    /// <summary>Checkliste „Baustellendokumentation“ (fiktiv); Anhang-URLs signiert, Query wechselt je Abruf.</summary>
    private static string SiteChecklist(string schaltplanUrl = "https://files.example/schaltplan.pdf") => $$"""
        {
          "data": {
            "blocks": [ { "name": "Montage", "visible": true, "segments": [ { "name": "Elektro", "visible": true, "items": [
              { "type": "files", "title": "Schaltplan", "visible": true, "slots": [
                { "title": "Schaltplan", "attachments": [ { "attachmentType": "pdf", "url": "{{schaltplanUrl}}?sig={{Guid.NewGuid():N}}" } ] } ] }
            ] } ] } ]
          }
        }
        """;

    private static string FileResponse() => $$"""
        { "data": { "id": "{{FileId}}", "name": "export.pdf", "url": "{{DownloadUrl}}?token=secret" } }
        """;

    private static string Signature(string json)
    {
        using var document = JsonDocument.Parse(json);
        return ChecklistSignature.Compute(document.RootElement.GetProperty("data"));
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Pdf(byte[] pdf) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(pdf) };

    /// <summary>
    /// PDF mit je einer Seite pro Text, Standardschrift Helvetica (ohne Font-Resolver), nur ASCII. Erzeugt mit PDFsharp.
    /// </summary>
    internal static byte[] TestPdf(params string[] pageTexts)
    {
        using var document = new PdfDocument();
        foreach (var text in pageTexts)
        {
            var page = document.AddPage();
            var font = new PdfDictionary(document);
            font.Elements.SetName("/Type", "/Font");
            font.Elements.SetName("/Subtype", "/Type1");
            font.Elements.SetName("/BaseFont", "/Helvetica");
            document.Internals.AddObject(font);
            var fonts = new PdfDictionary(document);
            fonts.Elements.SetReference("/F1", font);
            var resources = new PdfDictionary(document);
            resources.Elements["/Font"] = fonts;
            page.Elements["/Resources"] = resources;

            var content = new PdfDictionary(document);
            content.CreateStream(Encoding.ASCII.GetBytes($"BT /F1 18 Tf 72 720 Td ({text}) Tj ET"));
            document.Internals.AddObject(content);
            page.Elements.SetReference("/Contents", content);
        }
        using var buffer = new MemoryStream();
        document.Save(buffer, closeStream: false);
        return buffer.ToArray();
    }

    /// <summary>Antwortet je (Methode, Pfad ohne Query, relativ zu <c>/rest/v3/</c>); unbekannte Routen → 404.</summary>
    private sealed class RoutingHandler : HttpMessageHandler
    {
        public Dictionary<(string Method, string Path), Func<HttpRequestMessage, HttpResponseMessage>> Routes { get; } = [];
        public List<string> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath);
            if (path.StartsWith("/rest/v3/", StringComparison.Ordinal))
                path = path["/rest/v3/".Length..];
            Calls.Add($"{request.Method.Method} {path}");
            return Task.FromResult(Routes.TryGetValue((request.Method.Method, path), out var respond)
                ? respond(request)
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
