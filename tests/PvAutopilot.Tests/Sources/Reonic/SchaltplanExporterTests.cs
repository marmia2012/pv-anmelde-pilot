using System.IO.Compression;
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
using PvAutopilot.Core.Notifications;
using static PvAutopilot.Tests.Sources.Reonic.ReonicFixtures;

namespace PvAutopilot.Tests.Sources.Reonic;

public class SchaltplanExporterTests
{
    private const string BaseUrl = "https://api.reonic.test/rest/v3/";
    private const string SiteTemplateId = "33333333-3333-4333-8333-333333333333";
    private const string FileId = "file-export-1";
    private const string ExportDownloadPath = "/exports/file-export-1.pdf";

    private readonly RoutingHandler _api = new();
    private readonly RoutingHandler _download = new();
    private readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero));
    private readonly TimedLedger _ledger;
    private readonly DocumentContentOptions _documents = new();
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
        _ledger = new TimedLedger(_time);
        SetSiteChecklist(("pdf", "plan.pdf"));
        _download.Routes[("GET", "/plan.pdf")] = _ => Bytes(TestPdf("Plan Seite A", "Plan Seite B"));
        _download.Routes[("GET", "/plan.png")] = _ => Bytes(TestPng());
        _download.Routes[("GET", "/plan.heic")] = _ => Bytes("ftypheic kein einbettbares Bild"u8.ToArray());
        _download.Routes[("GET", ExportDownloadPath)] = _ => Bytes(TestPdf("Deckblatt Baustellendokumentation", "Schaltplan", "Fotos Montage"));

        _api.Routes[("POST", ExportPath)] = _ =>
        {
            _posts++;
            return Json($$"""{ "data": { "fileId": "{{FileId}}-{{_posts}}" } }""");
        };
        _api.Routes[("GET", $"files/{FileId}-1")] = _ => Json(FileResponse());
        _api.Routes[("GET", $"files/{FileId}-2")] = _ => Json(FileResponse());
    }

    private SchaltplanExporter Exporter() =>
        new(new ReonicApiClient(new HttpClient(_api) { BaseAddress = new Uri(BaseUrl) }),
            new ReonicFileDownloader(new HttpClient(_download)),
            _ledger,
            Options.Create(_options),
            Options.Create(new SubmissionOptions { Mode = _mode }),
            Options.Create(_documents),
            NullLogger<SchaltplanExporter>.Instance,
            _time);

    private void SetSiteChecklist(params (string Type, string File)[] attachments) =>
        _api.Routes[("GET", SiteChecklistPath)] = _ => Json(SiteChecklistJson(attachments));

    private void UseExportFallback() => SetSiteChecklist(("image", "plan.heic"));

    private async Task<byte[]> ContentAsync(DocumentRef document) =>
        (await new ReonicSchaltplanContentSource(Exporter()).GetContentAsync(document, default)).Bytes;

    private static List<string> PageTexts(byte[] pdf)
    {
        using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
        return document.GetPages().Select(p => p.Text.Replace(" ", "")).ToList();
    }

    // ---- Direktweg -----------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Pdf_attachment_is_taken_directly_without_export()
    {
        var outcome = await Exporter().GetAsync(ProjectId, default);

        var document = Assert.IsType<DocumentRef>(outcome.Document);
        Assert.Equal((DocumentKind.Schaltplan, SchaltplanExporter.DocumentSource), (document.Kind, document.Source));
        Assert.StartsWith("checklist:", document.Reference);
        Assert.DoesNotContain("https", document.Reference);
        Assert.Equal(0, _posts);
        Assert.DoesNotContain(_api.Calls, c => c.Contains("files/") || c.StartsWith("POST", StringComparison.Ordinal));
        Assert.Empty(_ledger.Records);
        Assert.Equal(["PlanSeiteA", "PlanSeiteB"], PageTexts(await ContentAsync(document)));
    }

    [Fact]
    public async Task Image_attachment_is_set_into_a_pdf_without_export()
    {
        SetSiteChecklist(("image", "plan.png"));

        var outcome = await Exporter().GetAsync(ProjectId, default);
        var pdf = await ContentAsync(outcome.Document!);

        Assert.Equal(0, _posts);
        using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
        Assert.Equal(1, document.NumberOfPages);
        Assert.Single(document.GetPage(1).GetImages());
    }

    [Fact]
    public async Task Several_attachments_are_combined_in_order()
    {
        SetSiteChecklist(("pdf", "plan.pdf"), ("image", "plan.png"));

        var outcome = await Exporter().GetAsync(ProjectId, default);
        var texts = PageTexts(await ContentAsync(outcome.Document!));

        Assert.Equal(3, texts.Count);
        Assert.Equal("PlanSeiteA", texts[0]);
        Assert.Equal(0, _posts);
    }

    [Fact]
    public async Task Empty_slot_is_a_problem_without_export()
    {
        SetSiteChecklist();

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(SchaltplanExporter.ProblemNotUploaded, outcome.Problem);
        Assert.Equal(0, _posts);
        Assert.DoesNotContain(_api.Calls, c => c.StartsWith("POST", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Missing_slot_is_a_problem_without_export()
    {
        _api.Routes[("GET", SiteChecklistPath)] = _ => Json(SiteChecklistJson([("pdf", "plan.pdf")], title: "Fotos Montage"));

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(SchaltplanExporter.ProblemNotUploaded, outcome.Problem);
        Assert.Equal(0, _posts);
    }

    [Theory]
    [InlineData("\"visible\": false")]
    [InlineData("\"markedIrrelevant\": true")]
    public async Task Hidden_or_irrelevant_slot_does_not_count(string flag)
    {
        _api.Routes[("GET", SiteChecklistPath)] = _ => Json(SiteChecklistJson([("pdf", "plan.pdf")], itemFlags: flag));

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(SchaltplanExporter.ProblemNotUploaded, outcome.Problem);
    }

    [Fact]
    public async Task Circuit_plan_reference_item_without_upload_is_a_problem()
    {
        _api.Routes[("GET", SiteChecklistPath)] = _ => Json("""
            { "data": { "blocks": [ { "segments": [ { "items": [ { "type": "circuitPlan", "title": "Plan" } ] } ] } ] } }
            """);

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(SchaltplanExporter.ProblemNotUploaded, outcome.Problem);
    }

    [Fact]
    public async Task Unreadable_pdf_attachment_is_a_problem()
    {
        _download.Routes[("GET", "/plan.pdf")] = _ => Bytes("kein pdf"u8.ToArray());

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(SchaltplanExporter.ProblemUnreadable, outcome.Problem);
        Assert.Equal(0, _posts);
    }

    [Fact]
    public async Task Too_large_attachment_is_a_problem()
    {
        _documents.MaxBytes = 100;

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.StartsWith("Reonic: Schaltplan aus der Baustellendokumentation ist größer", outcome.Problem);
    }

    [Fact]
    public async Task Unavailable_attachment_is_a_technical_error()
    {
        _download.Routes[("GET", "/plan.pdf")] = _ => new HttpResponseMessage(HttpStatusCode.Forbidden);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => Exporter().GetAsync(ProjectId, default));
        Assert.DoesNotContain("https", error.Message);
    }

    // ---- Export als Rückfall -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Unsupported_image_falls_back_to_the_export_with_page_cut()
    {
        UseExportFallback();

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(1, _posts);
        Assert.Equal($"export:{FileId}-1", outcome.Document?.Reference);
        var record = Assert.Single(_ledger.Records);
        Assert.StartsWith($"schaltplan-export:{ProjectId}:", record.Key);
        Assert.Equal(["Schaltplan"], PageTexts(await ContentAsync(outcome.Document!)));
    }

    [Fact]
    public async Task Ledger_entry_is_reused_without_a_second_post()
    {
        UseExportFallback();

        await Exporter().GetAsync(ProjectId, default);
        var second = await Exporter().GetAsync(ProjectId, default);

        Assert.NotNull(second.Document);
        Assert.Equal(1, _posts);
    }

    [Fact]
    public async Task File_id_is_recorded_before_the_file_is_requested()
    {
        UseExportFallback();
        bool? recordedBeforeGet = null;
        _api.Routes[("GET", $"files/{FileId}-1")] = _ =>
        {
            recordedBeforeGet = _ledger.Records.Values.Any(r => r.ExternalId == $"{FileId}-1");
            return Json(FileResponse());
        };

        await Exporter().GetAsync(ProjectId, default);

        Assert.True(recordedBeforeGet);
    }

    [Fact]
    public async Task Export_not_ready_is_a_technical_error_and_the_retry_does_not_export_again()
    {
        UseExportFallback();
        _api.Routes[("GET", $"files/{FileId}-1")] = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        var error = await Assert.ThrowsAsync<SchaltplanExportPendingException>(() => Exporter().GetAsync(ProjectId, default));
        Assert.IsAssignableFrom<HttpRequestException>(error);
        Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);

        _time.Advance(TimeSpan.FromMinutes(30));
        _api.Routes[("GET", $"files/{FileId}-1")] = _ => Json(FileResponse());
        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.NotNull(outcome.Document);
        Assert.Equal(1, _posts);
    }

    [Fact]
    public async Task Failed_generation_is_exported_exactly_once_more_and_then_a_problem()
    {
        UseExportFallback();
        _api.Routes[("GET", $"files/{FileId}-1")] = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
        _api.Routes[("GET", $"files/{FileId}-2")] = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        await Assert.ThrowsAsync<SchaltplanExportPendingException>(() => Exporter().GetAsync(ProjectId, default));
        _time.Advance(TimeSpan.FromMinutes(61));

        // Erster Eintrag älter als 1 h und weiter 404: genau ein Neu-Export unter …:2.
        var retry = await Assert.ThrowsAsync<SchaltplanExportPendingException>(() => Exporter().GetAsync(ProjectId, default));
        Assert.Equal($"{FileId}-2", retry.FileId);
        Assert.Equal(2, _posts);
        Assert.Contains(_ledger.Records.Keys, k => k.EndsWith(":2", StringComparison.Ordinal));

        // Innerhalb der Stunde des Neu-Exports: nur warten.
        await Assert.ThrowsAsync<SchaltplanExportPendingException>(() => Exporter().GetAsync(ProjectId, default));
        Assert.Equal(2, _posts);

        _time.Advance(TimeSpan.FromMinutes(61));
        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(SchaltplanExporter.ProblemExportFailed, outcome.Problem);
        Assert.Equal(2, _posts);
    }

    [Fact]
    public async Task Pending_export_younger_than_an_hour_is_not_exported_again()
    {
        UseExportFallback();
        _api.Routes[("GET", $"files/{FileId}-1")] = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        await Assert.ThrowsAsync<SchaltplanExportPendingException>(() => Exporter().GetAsync(ProjectId, default));
        _time.Advance(TimeSpan.FromMinutes(59));

        var retry = await Assert.ThrowsAsync<SchaltplanExportPendingException>(() => Exporter().GetAsync(ProjectId, default));

        Assert.Equal($"{FileId}-1", retry.FileId);
        Assert.Equal(1, _posts);
    }

    [Fact]
    public async Task Changed_checklist_starts_a_new_export()
    {
        UseExportFallback();
        await Exporter().GetAsync(ProjectId, default);
        _api.Routes[("GET", SiteChecklistPath)] = _ => Json(SiteChecklistJson([("image", "plan.heic")], lastFilledAt: "2026-12-10T08:00:00Z"));

        await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(2, _posts);
        Assert.Equal(2, _ledger.Records.Count);
    }

    [Fact]
    public async Task Parallel_export_uses_the_file_id_of_the_first_ledger_entry()
    {
        UseExportFallback();
        var key = SchaltplanExporter.LedgerKey(ProjectId, Signature(SiteChecklistJson([("image", "plan.heic")])));
        _api.Routes[("POST", ExportPath)] = _ =>
        {
            _posts++;
            _ledger.Records[key] = new() { Key = key, ExternalId = $"{FileId}-1", CreatedAt = _time.GetUtcNow() };
            return Json("""{ "data": { "fileId": "file-export-duplicate" } }""");
        };

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Equal($"export:{FileId}-1", outcome.Document?.Reference);
        Assert.Equal($"{FileId}-1", _ledger.Records[key].ExternalId);
    }

    [Fact]
    public async Task Export_post_is_not_retried_on_server_errors()
    {
        UseExportFallback();
        HttpRequestMessage? post = null;
        _api.Routes[("POST", ExportPath)] = request =>
        {
            post = request;
            return new HttpResponseMessage(HttpStatusCode.BadGateway);
        };

        await Assert.ThrowsAsync<HttpRequestException>(() => Exporter().GetAsync(ProjectId, default));

        Assert.True(post!.Options.TryGetValue(PvAutopilot.Core.Http.ExponentialBackoffHandler.RateLimitOnly, out var rateLimitOnly) && rateLimitOnly);
        Assert.Empty(_ledger.Records);
    }

    [Fact]
    public async Task Missing_marker_in_the_export_is_a_business_problem()
    {
        UseExportFallback();
        _download.Routes[("GET", ExportDownloadPath)] = _ => Bytes(TestPdf("Deckblatt", "Fotos"));

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(SchaltplanExporter.ProblemMarkerNotFound, outcome.Problem);
    }

    [Fact]
    public async Task Configured_marker_is_used_case_insensitive_for_slot_and_pages()
    {
        _options.Schaltplan.PageMarker = "einpolig";
        _api.Routes[("GET", SiteChecklistPath)] = _ => Json(SiteChecklistJson([("image", "plan.heic")], title: "Einpoliger Plan"));
        _download.Routes[("GET", ExportDownloadPath)] = _ => Bytes(TestPdf("Deckblatt", "EINPOLIGER Plan"));

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(["EINPOLIGERPlan"], PageTexts(await ContentAsync(outcome.Document!)));
    }

    [Fact]
    public async Task Rejected_export_is_a_business_problem_without_ledger_entry()
    {
        UseExportFallback();
        _api.Routes[("POST", ExportPath)] = _ => new HttpResponseMessage(HttpStatusCode.BadRequest);

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(SchaltplanExporter.ProblemExportRejected, outcome.Problem);
        Assert.Empty(_ledger.Records);
    }

    [Fact]
    public async Task Missing_site_checklist_is_a_business_problem()
    {
        _api.Routes.Remove(("GET", SiteChecklistPath));

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(SchaltplanExporter.ProblemChecklistMissing, outcome.Problem);
    }

    [Theory]
    [InlineData(SubmissionMode.DryRun, true)]
    [InlineData(SubmissionMode.Review, false)]
    [InlineData(SubmissionMode.Live, false)]
    public async Task Without_write_permission_nothing_is_exported(SubmissionMode mode, bool warningOnly)
    {
        UseExportFallback();
        _options.WriteEnabled = false;
        _mode = mode;

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.Equal(0, _posts);
        Assert.Empty(_ledger.Records);
        Assert.Equal(SchaltplanExporter.ProblemWriteDisabled, outcome.Problem);
        Assert.Equal(warningOnly, outcome.WarningOnly);
    }

    [Fact]
    public async Task Without_write_permission_the_direct_way_still_works()
    {
        _options.WriteEnabled = false;

        var outcome = await Exporter().GetAsync(ProjectId, default);

        Assert.NotNull(outcome.Document);
    }

    // ---- Signatur ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void Signature_uses_only_stable_fields()
    {
        var a = Signature("""{ "data": { "lastFilledAt": "t1", "url": "https://x/a", "blocks": [ { "items": [ { "type": "files", "slots": [ { "attachments": [ { "attachmentType": "image", "url": "https://files.example/a.jpg?sig=1" } ] } ] } ] } ] } }""");
        var reordered = Signature("""{ "data": { "blocks": [ { "items": [ { "slots": [ { "attachments": [ { "url": "https://files.example/OTHER.jpg?sig=2", "attachmentType": "image", "expiresAt": "x" } ] } ], "type": "files" } ] } ], "lastFilledAt": "t1" } }""");
        var refilled = Signature("""{ "data": { "lastFilledAt": "t2", "blocks": [ { "items": [ { "type": "files", "slots": [ { "attachments": [ { "attachmentType": "image" } ] } ] } ] } ] } }""");
        var moreFiles = Signature("""{ "data": { "lastFilledAt": "t1", "blocks": [ { "items": [ { "type": "files", "slots": [ { "attachments": [ { "attachmentType": "image" }, { "attachmentType": "image" } ] } ] } ] } ] } }""");
        var otherId = Signature("""{ "data": { "lastFilledAt": "t1", "blocks": [ { "items": [ { "type": "files", "slots": [ { "attachments": [ { "attachmentType": "image", "id": "att-2" } ] } ] } ] } ] } }""");

        Assert.Equal(a, reordered);
        Assert.NotEqual(a, refilled);
        Assert.NotEqual(a, moreFiles);
        Assert.NotEqual(a, otherId);
        Assert.Equal(16, a.Length);
    }

    // ---- Planungsquelle: Fallback auf den Checklisten-Platz -----------------------------------------------------------------

    private ReonicPlanningDataSource PlanningSource(string? beratung = null)
    {
        _api.Routes[("GET", $"residentialProjects/{ProjectId}")] = _ => Json(Project());
        _api.Routes[("GET", $"residentialProjects/{ProjectId}/variants/{VariantId}")] = _ => Json(Variant());
        _api.Routes[("GET", $"residentialProjects/{ProjectId}/signatureRequests")] = _ => Json(SignatureRequests());
        _api.Routes[("GET", ChecklistPath(ProjectId))] = _ => Json(beratung ?? Checklist());
        foreach (var (path, json) in Components)
            _api.Routes[("GET", path)] = _ => Json(json);
        return new ReonicPlanningDataSource(new ReonicApiClient(new HttpClient(_api) { BaseAddress = new Uri(BaseUrl) }),
            Options.Create(_options), NullLogger<ReonicPlanningDataSource>.Instance, Exporter());
    }

    private static string BeratungWithoutSchaltplan => Checklist().Replace("Übersichtsschaltplan", "Sonstige Unterlage");

    [Fact]
    public async Task Schaltplan_from_site_documentation_replaces_the_checklist_slot()
    {
        var data = await PlanningSource().GetPlanningDataAsync(ProjectId, default);

        var schaltplan = Assert.Single(data.Dokumente, d => d.Kind == DocumentKind.Schaltplan);
        Assert.Equal(SchaltplanExporter.DocumentSource, schaltplan.Source);
        Assert.Empty(data.Problems);
        Assert.Empty(data.Warnings);
    }

    [Fact]
    public async Task Checklist_slot_is_the_fallback_when_nothing_is_uploaded()
    {
        SetSiteChecklist();

        var data = await PlanningSource().GetPlanningDataAsync(ProjectId, default);

        var schaltplan = Assert.Single(data.Dokumente, d => d.Kind == DocumentKind.Schaltplan);
        Assert.Equal(("reonic-checklist", "https://files.example/schaltplan.pdf"), (schaltplan.Source, schaltplan.Reference));
        Assert.Empty(data.Problems);
        Assert.Contains(data.Warnings, w => w.StartsWith(SchaltplanExporter.ProblemNotUploaded, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_any_schaltplan_it_is_a_problem()
    {
        SetSiteChecklist();

        var data = await PlanningSource(BeratungWithoutSchaltplan).GetPlanningDataAsync(ProjectId, default);

        Assert.DoesNotContain(data.Dokumente, d => d.Kind == DocumentKind.Schaltplan);
        Assert.Contains(SchaltplanExporter.ProblemNotUploaded, data.Problems);
    }

    [Fact]
    public async Task Missing_write_permission_without_slot_is_only_a_warning_in_dry_run()
    {
        UseExportFallback();
        _options.WriteEnabled = false;

        var data = await PlanningSource(BeratungWithoutSchaltplan).GetPlanningDataAsync(ProjectId, default);

        Assert.Empty(data.Problems);
        Assert.Contains(SchaltplanExporter.ProblemWriteDisabled, data.Warnings);
    }

    [Fact]
    public async Task Order_transfer_does_not_read_the_site_documentation()
    {
        var data = await PlanningSource().GetPlanningDataAsync(ProjectId, default, signatureRequestId: "sig-1");

        Assert.DoesNotContain(_api.Calls, c => c.Contains(SiteTemplateId, StringComparison.Ordinal));
        Assert.Equal("reonic-checklist", Assert.Single(data.Dokumente, d => d.Kind == DocumentKind.Schaltplan).Source);
    }

    [Fact]
    public async Task Disabled_feature_leaves_the_checklist_slot_untouched()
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
    private static string SiteChecklistJson(
        (string Type, string File)[] attachments, string title = "Schaltplan", string itemFlags = "\"visible\": true",
        string lastFilledAt = "2026-12-09T15:00:00Z") => $$"""
        {
          "data": {
            "templateVersion": 3, "lastFilledAt": "{{lastFilledAt}}",
            "blocks": [ { "name": "Montage", "visible": true, "segments": [ { "name": "Elektro", "visible": true, "items": [
              { "type": "freetext", "title": "Bemerkung", "visible": true, "text": "ok" },
              { "type": "files", "title": "{{title}}", {{itemFlags}}, "slots": [
                { "title": "Datei", "attachments": [ {{string.Join(", ", attachments.Select(a =>
                    $$"""{ "attachmentType": "{{a.Type}}", "url": "https://files.example/{{a.File}}?sig={{Guid.NewGuid():N}}" }"""))}} ] } ] }
            ] } ] } ]
          }
        }
        """;

    private static string FileResponse() =>
        $$"""{ "data": { "id": "{{FileId}}", "name": "export.pdf", "url": "https://download.example{{ExportDownloadPath}}?token=secret" } }""";

    private static string Signature(string json)
    {
        using var document = JsonDocument.Parse(json);
        return ChecklistSignature.Compute(document.RootElement.GetProperty("data"));
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Bytes(byte[] content) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(content) };

    /// <summary>PDF mit je einer Seite pro Text, Standardschrift Helvetica (ohne Font-Resolver), nur ASCII. Erzeugt mit PDFsharp.</summary>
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

    /// <summary>Kleines PNG (4×2 Pixel, RGB), von Hand kodiert.</summary>
    internal static byte[] TestPng()
    {
        const int width = 4, height = 2;
        var raw = new MemoryStream();
        for (var y = 0; y < height; y++)
        {
            raw.WriteByte(0);
            for (var x = 0; x < width; x++)
                raw.Write([(byte)(x * 60), (byte)(y * 120), 200]);
        }
        var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            raw.WriteTo(zlib);

        var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(png, "IHDR", [0, 0, 0, width, 0, 0, 0, height, 8, 2, 0, 0, 0]);
        Chunk(png, "IDAT", compressed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();

        static void Chunk(Stream stream, string type, byte[] data)
        {
            var typeBytes = Encoding.ASCII.GetBytes(type);
            stream.Write(BigEndian((uint)data.Length));
            stream.Write(typeBytes);
            stream.Write(data);
            stream.Write(BigEndian(Crc32([.. typeBytes, .. data])));
        }

        static byte[] BigEndian(uint value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

        static uint Crc32(byte[] data)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var b in data)
            {
                crc ^= b;
                for (var k = 0; k < 8; k++)
                    crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
            return ~crc;
        }
    }

    /// <summary>Ledger wie <c>EfCrmWriteLedger</c>: Erstellzeit aus der (Test-)Uhr, ein Schlüssel nur einmal.</summary>
    private sealed class TimedLedger(TimeProvider time) : ICrmWriteLedger
    {
        public Dictionary<string, CrmWriteRecord> Records { get; } = [];

        public Task<CrmWriteRecord?> FindAsync(string key, CancellationToken ct) => Task.FromResult(Records.GetValueOrDefault(key));

        public Task<bool> RecordAsync(string key, string externalId, CancellationToken ct)
        {
            if (Records.ContainsKey(key))
                return Task.FromResult(false);
            Records[key] = new CrmWriteRecord { Key = key, ExternalId = externalId, CreatedAt = time.GetUtcNow() };
            return Task.FromResult(true);
        }

        public Task SetAsync(string key, string externalId, CancellationToken ct)
        {
            Records[key] = new CrmWriteRecord { Key = key, ExternalId = externalId, CreatedAt = time.GetUtcNow() };
            return Task.CompletedTask;
        }
    }

    private sealed class ManualTime(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public void Advance(TimeSpan by) => _now += by;

        public override DateTimeOffset GetUtcNow() => _now;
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
