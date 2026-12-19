using PvAutopilot.Core.Notifications;
using PvAutopilot.Core.Processes;
using PvAutopilot.Core.Processes.Steps;
using PvAutopilot.Core.Submission;

namespace PvAutopilot.Tests.Core;

public class ProcessStepTests
{
    private readonly ProcessHarness _h = new();

    private AnmeldeProcess Process(params ProcessState[] path)
    {
        var process = _h.Store.Add(new AnmeldeProcess(ProcessHarness.ProjectId, TestData.Now));
        process.AttachDataCard(TestData.Card(), TestData.Now);
        process.AssignNetzbetreiber(FakeAdapter.TestCode, TestData.Now);
        foreach (var state in path)
            process.TransitionTo(state, TestData.Now);
        return process;
    }

    private AnmeldeProcess NetzanmeldungSubmitted() => Process(
        ProcessState.DataCardAggregated, ProcessState.NetzbetreiberResolved, ProcessState.NetzanmeldungSubmitted);

    private AnmeldeProcess MastrReady() => Process(
        ProcessState.DataCardAggregated, ProcessState.NetzbetreiberResolved, ProcessState.NetzanmeldungSubmitted,
        ProcessState.EinspeisezusageReceived, ProcessState.MastrReady);

    private AnmeldeProcess MastrRegistered() => Process(
        ProcessState.DataCardAggregated, ProcessState.NetzbetreiberResolved, ProcessState.NetzanmeldungSubmitted,
        ProcessState.EinspeisezusageReceived, ProcessState.MastrReady, ProcessState.MastrRegistered);

    // Rückmeldung des Netzbetreibers

    [Fact]
    public async Task Response_step_waits_without_facts()
    {
        var process = NetzanmeldungSubmitted();

        var result = await new AwaitNetzbetreiberResponseStep(_h.Time).ExecuteAsync(process, default);

        Assert.IsType<StepResult.WaitResult>(result);
        Assert.Equal(ProcessState.NetzanmeldungSubmitted, process.State);
    }

    [Fact]
    public async Task Einspeisezusage_moves_on()
    {
        var process = NetzanmeldungSubmitted();
        process.RecordEinspeisezusage(new DateOnly(2026, 11, 20), null, TestData.Now);

        var result = await new AwaitNetzbetreiberResponseStep(_h.Time).ExecuteAsync(process, default);

        Assert.Same(StepResult.Continue, result);
        Assert.Equal(ProcessState.EinspeisezusageReceived, process.State);
    }

    [Fact]
    public async Task Rueckfrage_opens_task_with_revision_and_timestamp_in_key()
    {
        var process = NetzanmeldungSubmitted();
        process.RecordRueckfrage(TestData.Now);

        var result = await new AwaitNetzbetreiberResponseStep(_h.Time).ExecuteAsync(process, default);

        var action = Assert.IsType<StepResult.HumanActionResult>(result);
        Assert.Equal($"rueckfrage:{process.Id:N}:r0:20261103120000", action.TaskKey);
        Assert.Equal(ProcessState.RueckfrageOpen, process.State);
        Assert.DoesNotContain("Mustermann", action.Body);
    }

    [Fact]
    public async Task Open_rueckfrage_without_resolution_waits()
    {
        var process = NetzanmeldungSubmitted();
        process.RecordRueckfrage(TestData.Now);
        process.TransitionTo(ProcessState.RueckfrageOpen, TestData.Now);

        var result = await new AwaitNetzbetreiberResponseStep(_h.Time).ExecuteAsync(process, default);

        Assert.IsType<StepResult.WaitResult>(result);
    }

    [Fact]
    public async Task Rueckfrage_answered_directly_returns_to_waiting_for_zusage()
    {
        var process = NetzanmeldungSubmitted();
        process.RecordRueckfrage(TestData.Now);
        process.TransitionTo(ProcessState.RueckfrageOpen, TestData.Now);
        process.ResolveRueckfrage(RueckfrageResolution.AnsweredDirectly, TestData.Now);

        var result = await new AwaitNetzbetreiberResponseStep(_h.Time).ExecuteAsync(process, default);

        Assert.Same(StepResult.Continue, result);
        Assert.Equal(ProcessState.NetzanmeldungSubmitted, process.State);
        Assert.Null(process.RueckfrageOffenSeit);
        Assert.Equal(0, process.Revision);
    }

    [Fact]
    public async Task Rueckfrage_resubmit_starts_new_revision()
    {
        var process = NetzanmeldungSubmitted();
        process.RecordRueckfrage(TestData.Now);
        process.TransitionTo(ProcessState.RueckfrageOpen, TestData.Now);
        process.ResolveRueckfrage(RueckfrageResolution.Resubmit, TestData.Now);

        var result = await new AwaitNetzbetreiberResponseStep(_h.Time).ExecuteAsync(process, default);

        Assert.Same(StepResult.Continue, result);
        Assert.Equal(ProcessState.Created, process.State);
        Assert.Equal(1, process.Revision);
        Assert.Null(process.DataCard);
    }

    [Fact]
    public async Task Rueckfrage_resolved_before_run_needs_no_task()
    {
        var process = NetzanmeldungSubmitted();
        process.RecordRueckfrage(TestData.Now);
        process.ResolveRueckfrage(RueckfrageResolution.AnsweredDirectly, TestData.Now);

        var result = await new AwaitNetzbetreiberResponseStep(_h.Time).ExecuteAsync(process, default);

        Assert.Same(StepResult.Continue, result);
        Assert.Equal(ProcessState.RueckfrageOpen, process.State);
    }

    [Fact]
    public async Task Zusage_wins_over_open_rueckfrage()
    {
        var process = NetzanmeldungSubmitted();
        process.RecordRueckfrage(TestData.Now);
        process.TransitionTo(ProcessState.RueckfrageOpen, TestData.Now);
        process.ResolveRueckfrage(RueckfrageResolution.Resubmit, TestData.Now);
        process.RecordEinspeisezusage(new DateOnly(2026, 11, 20), null, TestData.Now);

        await new AwaitNetzbetreiberResponseStep(_h.Time).ExecuteAsync(process, default);

        Assert.Equal(ProcessState.EinspeisezusageReceived, process.State);
        Assert.Null(process.RueckfrageOffenSeit);
        Assert.Equal(0, process.Revision);
    }

    // Warten auf Inbetriebnahme, Zählerwechsel, Abschluss

    [Fact]
    public async Task Inbetriebnahme_step_waits_for_date()
    {
        var process = Process(ProcessState.DataCardAggregated, ProcessState.NetzbetreiberResolved,
            ProcessState.NetzanmeldungSubmitted, ProcessState.EinspeisezusageReceived);
        var step = new AwaitInbetriebnahmeStep(_h.Time);

        Assert.IsType<StepResult.WaitResult>(await step.ExecuteAsync(process, default));

        // Vorab gemeldetes Datum: weder MaStR noch E.8 vor der Inbetriebnahme.
        process.RecordInbetriebnahme(new DateOnly(2027, 1, 20), TestData.Now);
        Assert.IsType<StepResult.WaitResult>(await step.ExecuteAsync(process, default));
        Assert.Equal(ProcessState.EinspeisezusageReceived, process.State);

        // 19.01. 23:30 UTC ist in Berlin schon der 20.01.
        _h.Time.Now = new DateTimeOffset(2027, 1, 19, 22, 59, 0, TimeSpan.Zero);
        Assert.IsType<StepResult.WaitResult>(await step.ExecuteAsync(process, default));
        _h.Time.Now = new DateTimeOffset(2027, 1, 19, 23, 30, 0, TimeSpan.Zero);
        Assert.Same(StepResult.Continue, await step.ExecuteAsync(process, default));
        Assert.Equal(ProcessState.MastrReady, process.State);
    }

    [Fact]
    public async Task Zaehlerwechsel_step_waits_for_date()
    {
        var process = Process(ProcessState.DataCardAggregated, ProcessState.NetzbetreiberResolved,
            ProcessState.NetzanmeldungSubmitted, ProcessState.EinspeisezusageReceived, ProcessState.MastrReady, ProcessState.MastrRegistered,
            ProcessState.InbetriebnahmeSubmitted, ProcessState.ZaehlerwechselRequested);
        var step = new AwaitZaehlerwechselStep(_h.Time);

        Assert.IsType<StepResult.WaitResult>(await step.ExecuteAsync(process, default));

        process.RecordZaehlerwechsel(new DateOnly(2027, 2, 1), TestData.Now);
        Assert.Same(StepResult.Continue, await step.ExecuteAsync(process, default));
        Assert.Equal(ProcessState.ZaehlerwechselCompleted, process.State);
    }

    [Fact]
    public async Task Complete_step_finishes_process_after_zaehlerwechsel()
    {
        var process = MastrRegistered();
        foreach (var state in new[] { ProcessState.InbetriebnahmeSubmitted, ProcessState.ZaehlerwechselRequested, ProcessState.ZaehlerwechselCompleted })
            process.TransitionTo(state, TestData.Now);
        var step = new CompleteStep(_h.Time);

        Assert.True(step.CanHandle(ProcessState.ZaehlerwechselCompleted));
        Assert.False(step.CanHandle(ProcessState.MastrRegistered));

        await step.ExecuteAsync(process, default);

        Assert.Equal(ProcessState.Completed, process.State);
    }

    [Fact]
    public async Task E8_is_created_and_sent_after_mastr_registration()
    {
        var process = MastrRegistered();

        var result = await _h.SubmissionStep(SubmissionStages.Inbetriebnahme).ExecuteAsync(process, default);

        Assert.Equal(SubmissionKind.Inbetriebnahme, Assert.IsType<StepResult.ContinueResult>(result).Submission?.Kind);
        Assert.Equal(ProcessState.InbetriebnahmeSubmitted, process.State);
        Assert.Equal(SubmissionKind.Inbetriebnahme, Assert.Single(_h.Adapter.FakeChannel.Sent).Kind);
    }

    [Fact]
    public async Task E8_review_needs_its_own_approval_after_the_mastr_approval()
    {
        _h.Submission.Mode = SubmissionMode.Review;
        var process = MastrReady();
        var mastr = _h.MastrStep();
        await mastr.ExecuteAsync(process, default);
        Assert.Equal(ProcessState.MastrAwaitingReview, process.State);
        Assert.True(process.ApproveReview(SubmissionKind.Mastr, TestData.Now));
        await mastr.ExecuteAsync(process, default);
        Assert.Equal(ProcessState.MastrRegistered, process.State);

        var e8 = _h.SubmissionStep(SubmissionStages.Inbetriebnahme);
        var action = Assert.IsType<StepResult.HumanActionResult>(await e8.ExecuteAsync(process, default));

        Assert.StartsWith($"review:{process.Id:N}:Inbetriebnahme:", action.TaskKey);
        Assert.Equal(ProcessState.InbetriebnahmeAwaitingReview, process.State);
        Assert.Empty(_h.Adapter.FakeChannel.Sent);
        // Die MaStR-Freigabe gibt das E.8 nicht frei.
        Assert.False(process.ApproveReview(SubmissionKind.Mastr, TestData.Now));
        Assert.True(process.ApproveReview(SubmissionKind.Inbetriebnahme, TestData.Now));
        await e8.ExecuteAsync(process, default);
        Assert.Equal(ProcessState.InbetriebnahmeSubmitted, process.State);
        Assert.Single(_h.Adapter.FakeChannel.Sent);
    }

    [Theory]
    [InlineData(SubmissionMode.Live)]
    [InlineData(SubmissionMode.Review)]
    public async Task Without_mastr_login_the_process_stays_in_MastrReady_and_no_E8_is_created(SubmissionMode mode)
    {
        _h.Submission.Mode = mode;
        _h.Credentials.Logins.Clear();
        var process = MastrReady();

        var action = Assert.IsType<StepResult.HumanActionResult>(await _h.MastrStep().ExecuteAsync(process, default));

        Assert.Equal("MaStR-Login fehlt", action.Title);
        // Der Mensch muss erfahren, dass das E.8 bzw. die Fertigmeldung auf die Registrierung wartet.
        Assert.Contains("E.8", action.Body);
        Assert.Equal(ProcessState.MastrReady, process.State);
        Assert.False(ProcessState.MastrReady.IsActive());
        Assert.Empty(_h.Ledger.Records);
        Assert.Empty(_h.Adapter.FakeChannel.Sent);
        Assert.Equal(0, _h.Registrar.Calls);
    }


    // Einreichung beim Netzbetreiber

    [Fact]
    public async Task Netzbetreiber_stage_not_needed_is_skipped()
    {
        _h.Adapter.Einreichungen = new HashSet<SubmissionKind> { SubmissionKind.Netzanmeldung, SubmissionKind.Inbetriebnahme };
        var process = Process(ProcessState.DataCardAggregated, ProcessState.NetzbetreiberResolved,
            ProcessState.NetzanmeldungSubmitted, ProcessState.EinspeisezusageReceived, ProcessState.MastrReady, ProcessState.MastrRegistered,
            ProcessState.InbetriebnahmeSubmitted);

        var result = await _h.SubmissionStep(SubmissionStages.Zaehlerwechsel).ExecuteAsync(process, default);

        Assert.Same(StepResult.Continue, result);
        Assert.Equal(ProcessState.ZaehlerwechselRequested, process.State);
        Assert.Empty(_h.Adapter.FakeChannel.Sent);
    }

    [Fact]
    public async Task Netzbetreiber_validation_problem_creates_task_and_stays()
    {
        _h.Adapter.Problems.Add("Modulleistung fehlt");
        var process = Process(ProcessState.DataCardAggregated, ProcessState.NetzbetreiberResolved);

        var result = await _h.SubmissionStep(SubmissionStages.Netzanmeldung).ExecuteAsync(process, default);

        var action = Assert.IsType<StepResult.HumanActionResult>(result);
        Assert.Equal($"netzanmeldung-invalid:{process.Id:N}:r0", action.TaskKey);
        Assert.Equal(ProcessState.NetzbetreiberResolved, process.State);
    }

    [Fact]
    public async Task Netzanmeldung_live_records_reference_of_netzbetreiber()
    {
        var process = Process(ProcessState.DataCardAggregated, ProcessState.NetzbetreiberResolved);

        await _h.SubmissionStep(SubmissionStages.Netzanmeldung).ExecuteAsync(process, default);

        Assert.Equal(ProcessState.NetzanmeldungSubmitted, process.State);
        Assert.Equal("NB-4711", process.NetzbetreiberReferenz);
    }

    [Fact]
    public async Task Uncertain_submission_blocks_with_task()
    {
        var process = Process(ProcessState.DataCardAggregated, ProcessState.NetzbetreiberResolved);
        _h.Ledger.Put(new SubmissionKey(process.Id, SubmissionKind.Netzanmeldung), SubmissionStatus.Sending);

        var result = await _h.SubmissionStep(SubmissionStages.Netzanmeldung).ExecuteAsync(process, default);

        var action = Assert.IsType<StepResult.HumanActionResult>(result);
        Assert.StartsWith("submission-uncertain:", action.TaskKey);
        Assert.Equal(ProcessState.Blocked, process.State);
        Assert.Equal(ProcessState.NetzbetreiberResolved, process.BlockedFrom);
        Assert.Empty(_h.Adapter.FakeChannel.Sent);
    }

    [Fact]
    public async Task Rerun_of_prepared_stage_in_dry_run_is_harmless()
    {
        _h.Submission.Mode = SubmissionMode.DryRun;
        var process = Process(ProcessState.DataCardAggregated, ProcessState.NetzbetreiberResolved);
        var step = _h.SubmissionStep(SubmissionStages.Netzanmeldung);
        await step.ExecuteAsync(process, default);
        Assert.Equal((ProcessState.NetzanmeldungPrepared, 1), (process.State, _h.Archive.Stored));

        // Watchdog oder Ereignis plant den vorbereiteten Vorgang erneut ein.
        var result = await step.ExecuteAsync(process, default);

        Assert.IsType<StepResult.WaitResult>(result);
        Assert.Equal(ProcessState.NetzanmeldungPrepared, process.State);
        Assert.Equal(1, _h.Archive.Stored);
        Assert.Equal(SubmissionStatus.DryRun, Assert.Single(_h.Ledger.Records.Values).Status);
        Assert.Empty(_h.Adapter.FakeChannel.Sent);
    }

    [Fact]
    public async Task Prepared_stage_continues_after_switch_to_live()
    {
        _h.Submission.Mode = SubmissionMode.DryRun;
        var process = Process(ProcessState.DataCardAggregated, ProcessState.NetzbetreiberResolved);
        var step = _h.SubmissionStep(SubmissionStages.Netzanmeldung);
        await step.ExecuteAsync(process, default);

        _h.Submission.Mode = SubmissionMode.Live;
        var submitted = Assert.IsType<StepResult.ContinueResult>(await step.ExecuteAsync(process, default));
        Assert.Equal(new SubmissionAuditDetails(SubmissionKind.Netzanmeldung, _h.Adapter.FakeChannel.Name, DryRun: false, "NB-4711"),
            submitted.Submission! with { Files = null });
        Assert.Equal(["Netzanmeldung.pdf"], submitted.Submission.Files);

        Assert.Equal(ProcessState.NetzanmeldungSubmitted, process.State);
        Assert.Single(_h.Adapter.FakeChannel.Sent);
    }

    [Fact]
    public async Task Failed_entry_in_dry_run_does_not_throw_and_stays_failed()
    {
        // Rückschritt von Live auf DryRun nach einem nachweislich gescheiterten Versand.
        _h.Submission.Mode = SubmissionMode.DryRun;
        var process = Process(ProcessState.DataCardAggregated, ProcessState.NetzbetreiberResolved);
        _h.Ledger.Put(new SubmissionKey(process.Id, SubmissionKind.Netzanmeldung), SubmissionStatus.Failed);

        Assert.IsType<StepResult.WaitResult>(await _h.SubmissionStep(SubmissionStages.Netzanmeldung).ExecuteAsync(process, default));

        Assert.Equal(ProcessState.NetzanmeldungPrepared, process.State);
        Assert.Equal(SubmissionStatus.Failed, _h.Ledger.Records[$"{process.Id:N}:Netzanmeldung"].Status);
        Assert.Empty(_h.Adapter.FakeChannel.Sent);
    }

    [Fact]
    public async Task Missing_data_card_task_key_contains_the_revision()
    {
        var process = _h.Store.Add(new AnmeldeProcess(ProcessHarness.ProjectId, TestData.Now));
        _h.Planning.Problems.Add("Checkliste: Kaskadenschaltung fehlt");

        var result = await _h.Steps().OfType<AggregateDataCardStep>().Single().ExecuteAsync(process, default);

        Assert.Equal($"datacard-missing:{process.Id:N}:r0", Assert.IsType<StepResult.HumanActionResult>(result).TaskKey);
    }

    // MaStR

    [Fact]
    public async Task Mastr_live_registers_records_numbers_and_deletes_password()
    {
        var process = MastrReady();

        var result = await _h.MastrStep().ExecuteAsync(process, default);

        Assert.Equal(SubmissionKind.Mastr, Assert.IsType<StepResult.ContinueResult>(result).Submission?.Kind);
        Assert.Equal(ProcessState.MastrRegistered, process.State);
        Assert.Equal(("SEE900000000001", "SSE900000000002"), (process.MastrNummerAnlage, process.MastrNummerSpeicher));
        Assert.Equal(1, _h.Registrar.Calls);
        Assert.Empty(_h.Credentials.Logins);
        var record = _h.Ledger.Records[new SubmissionKey(process.Id, SubmissionKind.Mastr).Value];
        Assert.Equal(("anlage=SEE900000000001;speicher=SSE900000000002", SubmissionStatus.Sent), (record.ExternalReference, record.Status));
    }

    [Fact]
    public async Task Mastr_without_login_asks_for_it_and_waits()
    {
        _h.Credentials.Logins.Clear();
        var process = MastrReady();

        var result = await _h.MastrStep().ExecuteAsync(process, default);

        var action = Assert.IsType<StepResult.HumanActionResult>(result);
        Assert.Equal($"mastr-login-missing:{process.Id:N}", action.TaskKey);
        Assert.Equal("MaStR-Login fehlt", action.Title);
        // Der Mensch muss erfahren, dass das E.8 bzw. die Fertigmeldung auf die Registrierung wartet.
        Assert.Contains("E.8", action.Body);
        Assert.Equal(ProcessState.MastrReady, process.State);
        Assert.Equal(0, _h.Registrar.Calls);
        Assert.Empty(_h.Ledger.Records);
    }

    [Fact]
    public async Task Mastr_login_that_cannot_be_read_names_the_reason_in_the_task()
    {
        _h.Credentials.Logins.Clear();
        _h.Credentials.Problem = "mehrere verknüpfte Deals am Vorgang (2), genau einen verknüpfen";
        var process = MastrReady();

        var action = Assert.IsType<StepResult.HumanActionResult>(await _h.MastrStep().ExecuteAsync(process, default));

        Assert.Equal($"mastr-login-missing:{process.Id:N}", action.TaskKey);
        Assert.Contains("mehrere verknüpfte Deals", action.Title);
        Assert.Contains("mehrere verknüpfte Deals", action.Body);
        Assert.Contains("E.8", action.Body);
        Assert.Equal(0, _h.Registrar.Calls);
    }

    [Fact]
    public void File_list_names_generated_documents_and_only_the_kind_of_attachments()
    {
        var package = new ApplicationPackage(Guid.NewGuid(), SubmissionKind.Netzanmeldung, FakeAdapter.TestCode,
            [
                new GeneratedDocument("E1_Antragstellung.pdf", "application/pdf", [1]),
                new GeneratedDocument("E2_Datenblatt_Erzeugungsanlage.pdf", "application/pdf", [2]),
            ],
            [
                new PvAutopilot.Core.DataCard.DocumentRef(PvAutopilot.Core.DataCard.DocumentKind.EvuVollmacht, "hubspot", "https://signed/x", "Vollmacht Mustermann.pdf"),
                new PvAutopilot.Core.DataCard.DocumentRef(PvAutopilot.Core.DataCard.DocumentKind.Datenblatt, "reonic", "r1", "Modul.pdf"),
                new PvAutopilot.Core.DataCard.DocumentRef(PvAutopilot.Core.DataCard.DocumentKind.Datenblatt, "reonic", "r2", "WR.pdf"),
            ]);

        var files = SubmissionStepBase.FileList(package);

        Assert.Equal(["E1_Antragstellung.pdf", "E2_Datenblatt_Erzeugungsanlage.pdf", "Anhang EvuVollmacht", "Anhang Datenblatt (2×)"], files);
        Assert.DoesNotContain(files, f => f.Contains("Mustermann", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Mastr_rerun_after_already_sent_restores_numbers_without_login_and_deletes_again()
    {
        // Erster Lauf hat registriert und das Passwort gelöscht, ist aber vor dem Speichern des Zustands abgebrochen.
        _h.Credentials.Logins.Clear();
        var process = MastrReady();
        _h.Ledger.Put(new SubmissionKey(process.Id, SubmissionKind.Mastr), SubmissionStatus.Sent,
            "anlage=SEE900000000001;speicher=SSE900000000002");

        var result = await _h.MastrStep().ExecuteAsync(process, default);

        Assert.Equal(SubmissionKind.Mastr, Assert.IsType<StepResult.ContinueResult>(result).Submission?.Kind);
        Assert.Equal(ProcessState.MastrRegistered, process.State);
        Assert.Equal(("SEE900000000001", "SSE900000000002"), (process.MastrNummerAnlage, process.MastrNummerSpeicher));
        Assert.Equal(0, _h.Registrar.Calls);
        Assert.Equal(1, _h.Credentials.Deletes);
    }

    [Fact]
    public async Task Mastr_failure_after_registration_is_retried_without_second_registration()
    {
        var process = MastrReady();
        var credentials = new ThrowingOnceDeleteStore(_h.Credentials);
        var step = new MastrRegistrationStep(_h.Registrar, credentials, _h.Ledger, _h.Gate(),
            Microsoft.Extensions.Options.Options.Create(_h.Submission), _h.Time);

        await Assert.ThrowsAsync<HttpRequestException>(() => step.ExecuteAsync(process, default));
        Assert.Equal(ProcessState.MastrReady, process.State);

        await step.ExecuteAsync(process, default);

        Assert.Equal(ProcessState.MastrRegistered, process.State);
        Assert.Equal(1, _h.Registrar.Calls);
        Assert.Empty(_h.Credentials.Logins);
    }

    [Fact]
    public async Task Mastr_dry_run_needs_no_login_and_keeps_it()
    {
        _h.Submission.Mode = SubmissionMode.DryRun;
        var process = MastrReady();

        var result = await _h.MastrStep().ExecuteAsync(process, default);

        Assert.IsType<StepResult.WaitResult>(result);
        Assert.Equal(ProcessState.MastrPrepared, process.State);
        Assert.Equal(0, _h.Credentials.Reads);
        Assert.Equal(0, _h.Credentials.Deletes);
        Assert.Equal(0, _h.Registrar.Calls);
    }

    [Fact]
    public async Task Mastr_dry_run_can_continue_for_staging_demo()
    {
        _h.Submission.Mode = SubmissionMode.DryRun;
        _h.Submission.ContinueAfterDryRun = true;
        _h.Credentials.Logins.Clear();
        var process = MastrReady();

        await _h.MastrStep().ExecuteAsync(process, default);

        Assert.Equal(ProcessState.MastrRegistered, process.State);
        Assert.Null(process.MastrNummerAnlage);
        Assert.Equal(0, _h.Registrar.Calls);
    }

    [Fact]
    public async Task Mastr_review_waits_for_approval_of_its_own_stage()
    {
        _h.Submission.Mode = SubmissionMode.Review;
        var process = MastrReady();
        var step = _h.MastrStep();

        var action = Assert.IsType<StepResult.HumanActionResult>(await step.ExecuteAsync(process, default));
        Assert.Equal($"review:{process.Id:N}:Mastr:r0:20261103120000", action.TaskKey);
        Assert.Equal(ProcessState.MastrAwaitingReview, process.State);
        Assert.Contains("erst zurücksetzen", action.Body);
        // Weiterer Lauf ohne Freigabe: derselbe Schlüssel, der Sink legt keinen zweiten Task an.
        Assert.Equal(action.TaskKey,
            Assert.IsType<StepResult.HumanActionResult>(await step.ExecuteAsync(process, default)).TaskKey);

        Assert.False(process.ApproveReview(SubmissionKind.Netzanmeldung, TestData.Now));
        Assert.True(process.ApproveReview(SubmissionKind.Mastr, TestData.Now));
        await step.ExecuteAsync(process, default);

        Assert.Equal(ProcessState.MastrRegistered, process.State);
        Assert.Equal(1, _h.Registrar.Calls);
    }

    [Fact]
    public async Task Mastr_uncertain_blocks()
    {
        var process = MastrReady();
        _h.Ledger.Put(new SubmissionKey(process.Id, SubmissionKind.Mastr), SubmissionStatus.Sending);

        var result = await _h.MastrStep().ExecuteAsync(process, default);

        Assert.IsType<StepResult.HumanActionResult>(result);
        Assert.Equal(ProcessState.Blocked, process.State);
        Assert.Equal(0, _h.Registrar.Calls);
        Assert.Single(_h.Credentials.Logins);
    }

    [Fact]
    public async Task Mastr_crash_during_registration_leaves_uncertain_state()
    {
        var process = MastrReady();
        _h.Registrar.Failure = new TimeoutException("Portal antwortet nicht");

        await Assert.ThrowsAsync<TimeoutException>(() => _h.MastrStep().ExecuteAsync(process, default));
        _h.Registrar.Failure = null;
        await _h.MastrStep().ExecuteAsync(process, default);

        Assert.Equal(ProcessState.Blocked, process.State);
        Assert.Equal(0, _h.Registrar.Calls);
    }

    private sealed class ThrowingOnceDeleteStore(FakeCredentialStore inner) : PvAutopilot.Core.Mastr.IMastrCredentialStore
    {
        private bool _thrown;

        public Task<PvAutopilot.Core.Mastr.MastrCredentials?> GetAsync(string crmProjectId, CancellationToken ct) =>
            inner.GetAsync(crmProjectId, ct);

        public Task DeleteAsync(string crmProjectId, CancellationToken ct)
        {
            if (_thrown)
                return inner.DeleteAsync(crmProjectId, ct);
            _thrown = true;
            throw new HttpRequestException("HubSpot nicht erreichbar");
        }
    }
}
