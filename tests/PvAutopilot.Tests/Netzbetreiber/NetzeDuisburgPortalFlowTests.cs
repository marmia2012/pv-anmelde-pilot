using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Notifications;
using PvAutopilot.Core.Sources;
using PvAutopilot.Core.Submission;
using PvAutopilot.Netzbetreiber.NetzeDuisburg.Channels;

namespace PvAutopilot.Tests.Netzbetreiber;

/// <summary>Ablauf der Portal-Klickstrecke Netze Duisburg gegen eine Fake-Sitzung (kein Browser).</summary>
public class NetzeDuisburgPortalFlowTests
{
    private const string FormFile = "E1_Mueller-Luedenscheidt_Antrag.pdf";
    private const string ResolvedFilePrefix = "Vollmacht-Mueller-Luedenscheidt-";

    private readonly FakeSession _session = new();
    private readonly FakeFactory _factory;
    private readonly FakeResolver _resolver = new();
    private readonly CapturingLogger<NetzeDuisburgPortalFlow> _log = new();

    public NetzeDuisburgPortalFlowTests() => _factory = new FakeFactory(_session);

    private NetzeDuisburgPortalFlow Flow() => new(_factory, _resolver, _log);

    private static ApplicationPackage Package(bool withCard = true) => new(
        Guid.NewGuid(), SubmissionKind.Netzanmeldung, "netze-duisburg",
        [new GeneratedDocument(FormFile, "application/pdf", [1]), new GeneratedDocument("E2.pdf", "application/pdf", [2])],
        [new DocumentRef(DocumentKind.EvuVollmacht, "test", "ref-a", "geheim-a.pdf"),
         new DocumentRef(DocumentKind.Schaltplan, "test", "ref-b", "geheim-b.pdf")],
        DataCard: withCard ? NetzeDuisburgFixtures.Card() : null);

    // ---- Fakes ----

    private sealed class FakeSession : NetzeDuisburgPortalSession
    {
        public List<string> Calls { get; } = [];
        public List<string> Screenshots { get; } = [];
        public Dictionary<string, Exception> Failures { get; } = [];
        public bool Draft { get; set; } = true;
        public bool ScreenshotThrows { get; set; }
        public bool ScreenshotReturnsNull { get; set; }
        public bool DisposeThrows { get; set; }
        public bool Disposed { get; private set; }
        public int SubmitCoreCalls { get; private set; }
        public bool AllowedAtSubmit { get; private set; }

        public override bool SupportsDraft => Draft;

        private Task Step(string name, string call)
        {
            Calls.Add(call);
            return Failures.TryGetValue(name, out var ex) ? Task.FromException(ex) : Task.CompletedTask;
        }

        public override Task LoginAsync(CancellationToken ct) => Step("Login", "Login");
        public override Task CreateApplicationAsync(SubmissionKind kind, CancellationToken ct) => Step("Create", $"Create:{kind}");
        public override Task FillPagesAsync(NabDataCard card, CancellationToken ct) => Step("Fill", "Fill");
        public override Task UploadAsync(PortalUpload upload, CancellationToken ct) =>
            Step("Upload", $"Upload:{upload.Kind?.ToString() ?? "Form"}:{upload.FileName}");

        public override Task<string?> SaveDraftAsync(CancellationToken ct)
        {
            Calls.Add("SaveDraft");
            return Failures.TryGetValue("Draft", out var ex) ? Task.FromException<string?>(ex) : Task.FromResult<string?>("ENT-7");
        }

        protected override Task<string> SubmitCoreAsync(CancellationToken ct)
        {
            SubmitCoreCalls++;
            Calls.Add("Submit");
            AllowedAtSubmit = SubmitAllowed;
            return Failures.TryGetValue("Submit", out var ex) ? Task.FromException<string>(ex) : Task.FromResult("V-2026-1");
        }

        public override Task<string?> CaptureScreenshotAsync(string label, CancellationToken ct)
        {
            Screenshots.Add(label);
            if (ScreenshotThrows)
                throw new IOException("Volume voll");
            return Task.FromResult<string?>(ScreenshotReturnsNull ? null : $"shot-{Screenshots.Count}");
        }

        public override ValueTask DisposeAsync()
        {
            Disposed = true;
            Calls.Add("Dispose");
            return DisposeThrows ? throw new InvalidOperationException("Browser hängt") : ValueTask.CompletedTask;
        }
    }

    private sealed class FakeFactory(FakeSession session) : INetzeDuisburgPortalSessionFactory
    {
        public int Opened { get; private set; }
        public string? RunId { get; private set; }
        public Exception? Failure { get; set; }

        public Task<INetzeDuisburgPortalSession> OpenAsync(string runId, CancellationToken ct)
        {
            Opened++;
            RunId = runId;
            if (Failure is not null)
                throw Failure;
            return Task.FromResult<INetzeDuisburgPortalSession>(session);
        }
    }

    private sealed class FakeResolver : IDocumentContentResolver
    {
        public Exception? Failure { get; set; }

        public Task<DocumentContent> GetContentAsync(DocumentRef document, CancellationToken ct) =>
            Failure is not null
                ? throw Failure
                : Task.FromResult(new DocumentContent([9], "application/pdf", ResolvedFilePrefix + document.Reference + ".pdf"));
    }

    // ---- Probelauf ----

    [Fact]
    public async Task Rehearsal_runs_login_create_fill_uploads_then_draft_and_never_submits()
    {
        var draft = await Flow().RehearseAsync(Package(), default);

        Assert.Equal("ENT-7", draft);
        Assert.Equal(
        [
            "Login", "Create:Netzanmeldung", "Fill",
            $"Upload:Form:{FormFile}", "Upload:Form:E2.pdf",
            $"Upload:EvuVollmacht:{ResolvedFilePrefix}ref-a.pdf", $"Upload:Schaltplan:{ResolvedFilePrefix}ref-b.pdf",
            "SaveDraft", "Dispose",
        ], _session.Calls);
        Assert.Equal(0, _session.SubmitCoreCalls);
        Assert.False(_session.SubmitAllowed);
    }

    [Fact]
    public async Task Rehearsal_without_draft_support_returns_null_and_saves_nothing()
    {
        _session.Draft = false;

        var draft = await Flow().RehearseAsync(Package(), default);

        Assert.Null(draft);
        Assert.DoesNotContain("SaveDraft", _session.Calls);
        Assert.Contains("Upload:Schaltplan:" + ResolvedFilePrefix + "ref-b.pdf", _session.Calls);
        Assert.True(_session.Disposed);
    }

    [Fact]
    public async Task Rehearsal_session_refuses_submit_even_if_called_directly()
    {
        await Flow().RehearseAsync(Package(), default);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _session.SubmitAsync(default));
        Assert.Equal(0, _session.SubmitCoreCalls);
    }

    [Fact]
    public async Task Rehearsal_without_data_card_throws_before_opening_a_session()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => Flow().RehearseAsync(Package(withCard: false), default));

        Assert.Equal(0, _factory.Opened);
    }

    [Fact]
    public async Task Rehearsal_open_failure_is_an_automation_error()
    {
        _factory.Failure = new TimeoutException("Browser startet nicht");

        var ex = await Assert.ThrowsAsync<AutomationException>(() => Flow().RehearseAsync(Package(), default));

        Assert.Null(ex.InnerException);
        Assert.Contains(nameof(TimeoutException), ex.Message);
    }

    [Theory]
    [InlineData("Login", PortalStep.Login)]
    [InlineData("Create", PortalStep.CreateApplication)]
    [InlineData("Fill", PortalStep.FillPages)]
    [InlineData("Upload", PortalStep.Upload)]
    [InlineData("Draft", PortalStep.SaveDraft)]
    public async Task Rehearsal_step_failure_is_an_automation_error_naming_the_step_and_disposes(string failingStep, PortalStep step)
    {
        var inner = new InvalidOperationException("Selektor nicht gefunden");
        _session.Failures[failingStep] = inner;

        var ex = await Assert.ThrowsAsync<AutomationException>(() => Flow().RehearseAsync(Package(), default));

        Assert.IsNotType<SubmissionNotSentException>(ex);
        Assert.Null(ex.InnerException);
        Assert.Contains(nameof(InvalidOperationException), ex.Message);
        Assert.Contains(step.ToString(), ex.Message);
        Assert.Contains("shot-", ex.Message);
        Assert.True(_session.Disposed);
        Assert.Equal(0, _session.SubmitCoreCalls);
    }

    [Fact]
    public async Task Rehearsal_document_fetch_failure_is_an_automation_error_before_any_session()
    {
        _resolver.Failure = new DocumentUnavailableException("SharePoint-Datei nicht gefunden");

        var ex = await Assert.ThrowsAsync<AutomationException>(() => Flow().RehearseAsync(Package(), default));

        Assert.Null(ex.InnerException);
        Assert.Contains(nameof(DocumentUnavailableException), ex.Message);
        Assert.Equal(0, _factory.Opened);
    }

    [Fact]
    public async Task Rehearsal_too_large_attachment_stops_before_login_with_a_clear_message()
    {
        _resolver.Failure = new DocumentTooLargeException(DocumentKind.Schaltplan, "test", 25L * 1024 * 1024);

        var ex = await Assert.ThrowsAsync<AutomationException>(() => Flow().RehearseAsync(Package(), default));

        Assert.Contains("Anhang zu groß", ex.Message);
        Assert.Contains("Schaltplan", ex.Message);
        Assert.Equal(0, _factory.Opened);
        Assert.Empty(_session.Calls);
    }

    // ---- Versand ----

    [Fact]
    public async Task Send_runs_login_create_fill_uploads_then_submit_without_draft()
    {
        var number = await Flow().SendAsync(Package(), default);

        Assert.Equal("V-2026-1", number);
        Assert.Equal(
        [
            "Login", "Create:Netzanmeldung", "Fill",
            $"Upload:Form:{FormFile}", "Upload:Form:E2.pdf",
            $"Upload:EvuVollmacht:{ResolvedFilePrefix}ref-a.pdf", $"Upload:Schaltplan:{ResolvedFilePrefix}ref-b.pdf",
            "Submit", "Dispose",
        ], _session.Calls);
        Assert.True(_session.AllowedAtSubmit);
    }

    [Fact]
    public async Task Send_uploads_forms_before_attachments()
    {
        await Flow().SendAsync(Package(), default);

        var kinds = _session.Calls.Where(c => c.StartsWith("Upload:")).Select(c => c.Split(':')[1]).ToList();
        Assert.Equal(["Form", "Form", "EvuVollmacht", "Schaltplan"], kinds);
    }

    [Fact]
    public async Task Send_without_data_card_is_not_sent_and_opens_no_session()
    {
        await Assert.ThrowsAsync<SubmissionNotSentException>(() => Flow().SendAsync(Package(withCard: false), default));

        Assert.Equal(0, _factory.Opened);
    }

    [Fact]
    public async Task Send_open_failure_is_not_sent()
    {
        _factory.Failure = new TimeoutException("Browser startet nicht");

        await Assert.ThrowsAsync<SubmissionNotSentException>(() => Flow().SendAsync(Package(), default));
    }

    [Theory]
    [InlineData("Login", PortalStep.Login)]
    [InlineData("Create", PortalStep.CreateApplication)]
    [InlineData("Fill", PortalStep.FillPages)]
    [InlineData("Upload", PortalStep.Upload)]
    public async Task Send_failure_before_submit_is_not_sent_and_never_clicks_submit(string failingStep, PortalStep step)
    {
        var inner = new InvalidOperationException("Selektor nicht gefunden");
        _session.Failures[failingStep] = inner;

        var ex = await Assert.ThrowsAsync<SubmissionNotSentException>(() => Flow().SendAsync(Package(), default));

        Assert.Null(ex.InnerException);
        Assert.Contains(nameof(InvalidOperationException), ex.Message);
        Assert.Contains(step.ToString(), ex.Message);
        Assert.Contains("shot-", ex.Message);
        Assert.Equal(0, _session.SubmitCoreCalls);
        Assert.False(_session.SubmitAllowed);
        Assert.True(_session.Disposed);
    }

    [Fact]
    public async Task Send_document_fetch_failure_is_not_sent_and_opens_no_session()
    {
        _resolver.Failure = new HttpRequestException("SharePoint 503");

        var ex = await Assert.ThrowsAsync<SubmissionNotSentException>(() => Flow().SendAsync(Package(), default));

        Assert.Null(ex.InnerException);
        Assert.Contains(nameof(HttpRequestException), ex.Message);
        Assert.Equal(0, _factory.Opened);
        Assert.Equal(0, _session.SubmitCoreCalls);
    }

    [Fact]
    public async Task Send_too_large_attachment_is_not_sent_with_a_clear_message_before_login()
    {
        _resolver.Failure = new DocumentTooLargeException(DocumentKind.EvuVollmacht, "test", 25L * 1024 * 1024);

        var ex = await Assert.ThrowsAsync<SubmissionNotSentException>(() => Flow().SendAsync(Package(), default));

        Assert.Contains("Anhang zu groß", ex.Message);
        Assert.Contains("EvuVollmacht", ex.Message);
        Assert.DoesNotContain("geheim", ex.Message);
        Assert.Equal(0, _factory.Opened);
        Assert.Empty(_session.Calls);
    }

    // ---- Keine personenbezogenen Daten über innere Exceptions ----

    private const string PiiMessage = "Erika Mustermann, Hauptstraße 1, erika@example.org";

    [Fact]
    public async Task Rehearsal_errors_carry_no_inner_exception_and_no_foreign_message()
    {
        _factory.Failure = new InvalidOperationException(PiiMessage);
        var open = await Assert.ThrowsAsync<AutomationException>(() => Flow().RehearseAsync(Package(), default));

        _factory.Failure = null;
        _session.Failures["Fill"] = new InvalidOperationException(PiiMessage);
        var step = await Assert.ThrowsAsync<AutomationException>(() => Flow().RehearseAsync(Package(), default));

        foreach (var ex in new Exception[] { open, step })
        {
            Assert.Null(ex.InnerException);
            Assert.DoesNotContain("Erika", ex.Message);
            Assert.Contains(nameof(InvalidOperationException), ex.Message);
        }
    }

    [Fact]
    public async Task Send_errors_carry_no_inner_exception_and_no_foreign_message()
    {
        _factory.Failure = new InvalidOperationException(PiiMessage);
        var open = await Assert.ThrowsAsync<SubmissionNotSentException>(() => Flow().SendAsync(Package(), default));

        _factory.Failure = null;
        _session.Failures["Fill"] = new InvalidOperationException(PiiMessage);
        var fill = await Assert.ThrowsAsync<SubmissionNotSentException>(() => Flow().SendAsync(Package(), default));

        _session.Failures.Clear();
        _session.Failures["Submit"] = new InvalidOperationException(PiiMessage);
        var submit = await Assert.ThrowsAsync<AutomationException>(() => Flow().SendAsync(Package(), default));

        foreach (var ex in new Exception[] { open, fill, submit })
        {
            Assert.Null(ex.InnerException);
            Assert.DoesNotContain("Erika", ex.Message);
            Assert.Contains(nameof(InvalidOperationException), ex.Message);
        }
    }

    [Fact]
    public async Task Send_passes_session_not_sent_exception_through_unchanged()
    {
        var notSent = new SubmissionNotSentException("Schaltfläche nicht gefunden");
        _session.Failures["Submit"] = notSent;

        var ex = await Assert.ThrowsAsync<SubmissionNotSentException>(() => Flow().SendAsync(Package(), default));

        Assert.Same(notSent, ex);
        Assert.True(_session.Disposed);
    }

    [Fact]
    public async Task Send_failure_in_submit_is_an_unclear_automation_error_not_a_not_sent()
    {
        var inner = new TimeoutException("Antwort blieb aus");
        _session.Failures["Submit"] = inner;

        var ex = await Assert.ThrowsAsync<AutomationException>(() => Flow().SendAsync(Package(), default));

        Assert.IsNotType<SubmissionNotSentException>(ex);
        Assert.Null(ex.InnerException);
        Assert.Contains(nameof(TimeoutException), ex.Message);
        Assert.Contains("unklar", ex.Message);
        Assert.True(_session.Disposed);
    }

    [Fact]
    public async Task Send_dispose_failure_after_successful_submit_still_returns_the_number()
    {
        _session.DisposeThrows = true;

        var number = await Flow().SendAsync(Package(), default);

        Assert.Equal("V-2026-1", number);
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task Rehearsal_dispose_failure_does_not_fail_the_rehearsal()
    {
        _session.DisposeThrows = true;

        Assert.Equal("ENT-7", await Flow().RehearseAsync(Package(), default));
    }

    // ---- Sitzungsbasis ----

    [Fact]
    public async Task Session_submit_without_allow_throws_and_does_not_click()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _session.SubmitAsync(default));

        Assert.Equal(0, _session.SubmitCoreCalls);
        Assert.False(_session.SubmitAllowed);
    }

    [Fact]
    public async Task Session_submit_after_allow_clicks()
    {
        _session.AllowSubmit();

        Assert.Equal("V-2026-1", await _session.SubmitAsync(default));
        Assert.Equal(1, _session.SubmitCoreCalls);
    }

    // ---- Screenshots ----

    [Fact]
    public async Task Screenshot_failure_is_not_critical_and_message_says_none()
    {
        _session.ScreenshotThrows = true;
        _session.Failures["Fill"] = new InvalidOperationException("kaputt");

        var ex = await Assert.ThrowsAsync<AutomationException>(() => Flow().RehearseAsync(Package(), default));
        Assert.Contains("keiner", ex.Message);
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("Screenshot"));
    }

    [Fact]
    public async Task Screenshot_failure_does_not_break_a_successful_send()
    {
        _session.ScreenshotThrows = true;

        Assert.Equal("V-2026-1", await Flow().SendAsync(Package(), default));
    }

    [Fact]
    public async Task Screenshot_not_configured_gives_none_in_the_message()
    {
        _session.ScreenshotReturnsNull = true;
        _session.Failures["Login"] = new InvalidOperationException("kaputt");

        var ex = await Assert.ThrowsAsync<SubmissionNotSentException>(() => Flow().SendAsync(Package(), default));

        Assert.Contains("keiner", ex.Message);
    }

    // ---- Datenschutz ----

    [Fact]
    public async Task Logs_contain_no_file_names_or_data_card_values()
    {
        _session.ScreenshotThrows = true;
        await Flow().RehearseAsync(Package(), default);
        await Flow().SendAsync(Package(), default);
        _session.ScreenshotThrows = false;
        _session.Failures["Upload"] = new InvalidOperationException("kaputt");
        await Assert.ThrowsAsync<AutomationException>(() => Flow().RehearseAsync(Package(), default));
        await Assert.ThrowsAsync<SubmissionNotSentException>(() => Flow().SendAsync(Package(), default));
        _session.Failures.Clear();
        _session.DisposeThrows = true;
        await Flow().SendAsync(Package(), default);

        Assert.NotEmpty(_log.Entries);
        string[] forbidden =
        [
            "Mueller", "Luedenscheidt", "geheim-", "Vollmacht-", FormFile, ".pdf",
            NetzeDuisburgFixtures.Vorname, NetzeDuisburgFixtures.Nachname, NetzeDuisburgFixtures.Strasse,
            NetzeDuisburgFixtures.Email, NetzeDuisburgFixtures.Telefon, NetzeDuisburgFixtures.Hauptzaehlernummer,
        ];
        foreach (var entry in _log.Entries)
            foreach (var word in forbidden)
                Assert.DoesNotContain(word, entry.Message);
    }

    [Fact]
    public async Task Run_id_given_to_the_factory_has_no_colons()
    {
        await Flow().RehearseAsync(Package(), default);

        Assert.DoesNotContain(':', _factory.RunId!);
    }
}
