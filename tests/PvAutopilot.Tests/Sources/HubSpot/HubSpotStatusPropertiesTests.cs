using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PvAutopilot.Core.Notifications;
using PvAutopilot.Core.Processes;
using PvAutopilot.Core.Submission;
using PvAutopilot.Sources.HubSpot;

namespace PvAutopilot.Tests.Sources.HubSpot;

/// <summary>
/// Status je Karte (<c>HubSpot:StatusProperties</c>): Zuordnung Zustand → Optionswert im Status-PATCH, Startprüfungen
/// inklusive Echo-Regel gegen die Trigger-Regeln, und die Versand-Notiz aus strukturierten Audit-Angaben.
/// </summary>
public class HubSpotStatusPropertiesTests
{
    private const string Deal = HubSpotRig.DealId;
    private const string Netz = "pv_status_netzanmeldung";
    private const string Mastr = "pv_status_mastr";

    private readonly HubSpotRig _rig = new();
    private readonly InMemoryCrmWriteLedger _ledger = new();
    private readonly CapturingLogger<HubSpotStatusSink> _log = new();

    public HubSpotStatusPropertiesTests()
    {
        _rig.Options.WriteEnabled = true;
        _rig.Options.StatusProperties =
        [
            new()
            {
                PropertyName = Netz,
                Values = new()
                {
                    [nameof(ProcessState.Created)] = "offen",
                    [nameof(ProcessState.NetzanmeldungSubmitted)] = "eingereicht",
                },
            },
            new() { PropertyName = Mastr, Values = new() { ["mastrregistered"] = "registriert" } },
        ];
        _rig.Handler.Map(HttpMethod.Patch, $"crm/v3/objects/0-3/{Deal}", _ => HubSpotHandler.Json(new { id = Deal }));
        _rig.Handler.Map(HttpMethod.Post, "crm/v3/objects/notes", _ => HubSpotHandler.Json(new { id = "N1" }));
    }

    private readonly PvAutopilot.Tests.Core.RecordingAlert _alert = new();

    private HubSpotStatusSink Sink() =>
        new(_rig.Api, _ledger, _alert, HubSpotRig.Wrap(_rig.Options), _log);

    private IReadOnlyList<Dictionary<string, string?>> Patches() =>
        _rig.Handler.Writes.Where(r => r.Method == HttpMethod.Patch).Select(PatchedProperties).ToList();

    private static Dictionary<string, string?> PatchedProperties(RecordedRequest patch) =>
        JsonDocument.Parse(patch.Body!).RootElement.GetProperty("properties").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.GetString());

    private IReadOnlyList<string> Errors() => HubSpotOptionsValidator.Errors(_rig.Options);

    // Status-PATCH

    [Fact]
    public async Task Mapped_state_writes_the_option_value_in_a_second_patch_after_the_core_status()
    {
        await Sink().PublishAsync(new AnmeldeProcess(Deal, TestData.Now), default);

        var patches = Patches();
        Assert.Equal(2, patches.Count);
        Assert.Equal("Created", patches[0]["status"]);
        Assert.False(patches[0].ContainsKey(Netz));
        Assert.Equal(new Dictionary<string, string?> { [Netz] = "offen" }, patches[1]);
    }

    // W1: zuletzt geschriebener Optionswert je Vorgang und Property

    [Fact]
    public async Task Next_run_in_the_same_state_does_not_overwrite_a_value_a_human_set_meanwhile()
    {
        var process = new AnmeldeProcess(Deal, TestData.Now);
        await Sink().PublishAsync(process, default);
        // Michael setzt auf derselben Property einen Auslöserwert (z. B. „Zugangsdaten erhalten“); der Vorgang bleibt im Zustand.

        await Sink().PublishAsync(process, default);

        var patches = Patches();
        Assert.Equal(3, patches.Count);
        Assert.Single(patches, p => p.ContainsKey(Netz));
        Assert.Equal("Created", patches[2]["status"]);
        Assert.Equal("offen", _ledger.Records[HubSpotStatusSink.StatusPropertyKey(process, Netz)].ExternalId);
    }

    [Fact]
    public async Task Failed_status_property_patch_is_retried_on_the_next_run()
    {
        var failing = true;
        _rig.Handler.Map(HttpMethod.Patch, $"crm/v3/objects/0-3/{Deal}", r =>
            failing && r.Body!.Contains(Netz, StringComparison.Ordinal)
                ? HubSpotHandler.Status(System.Net.HttpStatusCode.ServiceUnavailable)
                : HubSpotHandler.Json(new { id = Deal }));
        var process = new AnmeldeProcess(Deal, TestData.Now);

        await Assert.ThrowsAsync<HttpRequestException>(() => Sink().PublishAsync(process, default));
        Assert.False(_ledger.Records.ContainsKey(HubSpotStatusSink.StatusPropertyKey(process, Netz)));

        failing = false;
        await Sink().PublishAsync(process, default);

        var last = Patches()[^1];
        Assert.Equal("offen", last[Netz]);
        Assert.Equal("offen", _ledger.Records[HubSpotStatusSink.StatusPropertyKey(process, Netz)].ExternalId);
    }

    [Fact]
    public async Task Changed_option_value_is_written_again_also_when_returning_to_an_earlier_value()
    {
        _rig.Options.StatusProperties[0].Values[nameof(ProcessState.DataCardAggregated)] = "daten_ok";
        _rig.Options.StatusProperties[0].Values[nameof(ProcessState.Blocked)] = "blockiert";
        var process = new AnmeldeProcess(Deal, TestData.Now);
        await Sink().PublishAsync(process, default);

        process.TransitionTo(ProcessState.DataCardAggregated, TestData.Now);
        await Sink().PublishAsync(process, default);
        process.Block("Test", TestData.Now);
        await Sink().PublishAsync(process, default);
        process.Resume(TestData.Now);
        await Sink().PublishAsync(process, default);

        Assert.Equal(["offen", "daten_ok", "blockiert", "daten_ok"],
            Patches().Where(p => p.ContainsKey(Netz)).Select(p => p[Netz]).ToList());
    }

    // W2: eigener PATCH für die Status-Properties

    [Fact]
    public async Task Rejected_option_value_does_not_prevent_the_core_status_and_alerts_once_per_state()
    {
        _rig.Handler.Map(HttpMethod.Patch, $"crm/v3/objects/0-3/{Deal}", r =>
            r.Body!.Contains(Netz, StringComparison.Ordinal)
                ? HubSpotHandler.Status(System.Net.HttpStatusCode.BadRequest, """{"message":"invalid option"}""")
                : HubSpotHandler.Json(new { id = Deal }));
        var process = new AnmeldeProcess(Deal, TestData.Now);
        process.Block("Netzbetreiber nicht ermittelbar", TestData.Now);
        _rig.Options.StatusProperties[0].Values[nameof(ProcessState.Blocked)] = "falscher_wert";

        await Sink().PublishAsync(process, default);
        await Sink().PublishAsync(process, default);

        var core = Patches().Where(p => p.ContainsKey("status")).ToList();
        Assert.Equal(2, core.Count);
        Assert.Equal("Blocked", core[0]["status"]);
        Assert.Equal("Netzbetreiber nicht ermittelbar", core[0]["fehlertext"]);
        // Nicht festgehalten: der nächste Lauf versucht es wieder (Error-Log), der Alarm kommt nur einmal je Zustand.
        Assert.Equal(2, Patches().Count(p => p.ContainsKey(Netz)));
        Assert.False(_ledger.Records.ContainsKey(HubSpotStatusSink.StatusPropertyKey(process, Netz)));
        Assert.Contains(HubSpotStatusSink.StatusPropertiesAlertKey(process), _ledger.Records.Keys);
        Assert.DoesNotContain(HubSpotStatusSink.AlertKey(process), _ledger.Records.Keys);
        var body = Assert.Single(_alert.Bodies);
        Assert.Contains("StatusProperties", body);
        Assert.DoesNotContain("invalid option", body);
    }

    [Fact]
    public async Task Rejected_core_patch_still_writes_the_status_properties()
    {
        _rig.Handler.Map(HttpMethod.Patch, $"crm/v3/objects/0-3/{Deal}", r =>
            r.Body!.Contains("\"status\"", StringComparison.Ordinal)
                ? HubSpotHandler.Status(System.Net.HttpStatusCode.BadRequest)
                : HubSpotHandler.Json(new { id = Deal }));
        var process = new AnmeldeProcess(Deal, TestData.Now);

        await Sink().PublishAsync(process, default);

        Assert.Equal("offen", _ledger.Records[HubSpotStatusSink.StatusPropertyKey(process, Netz)].ExternalId);
        Assert.Contains(HubSpotStatusSink.AlertKey(process), _ledger.Records.Keys);
        Assert.Single(_alert.Bodies);
    }

    [Fact]
    public void State_names_in_values_are_matched_without_case()
    {
        // MastrRegistered ist kleingeschrieben zugeordnet ("mastrregistered").
        Assert.Equal("registriert", _rig.Options.StatusProperties[1].ValueFor(ProcessState.MastrRegistered));
        Assert.Null(_rig.Options.StatusProperties[1].ValueFor(ProcessState.Created));
    }

    [Fact]
    public void New_mastr_ready_state_is_accepted_as_a_value_key()
    {
        _rig.Options.StatusProperties[1].Values[nameof(ProcessState.MastrReady)] = "angefordert";

        Assert.Equal("angefordert", _rig.Options.StatusProperties[1].ValueFor(ProcessState.MastrReady));
        Assert.Empty(Errors());
    }

    [Fact]
    public async Task Unmapped_state_leaves_the_property_out_and_logs_property_and_state_on_debug()
    {
        var process = new AnmeldeProcess(Deal, TestData.Now);
        process.TransitionTo(ProcessState.DataCardAggregated, TestData.Now);

        await Sink().PublishAsync(process, default);

        var properties = PatchedProperties(Assert.Single(_rig.Handler.Writes));
        Assert.False(properties.ContainsKey(Netz));
        Assert.False(properties.ContainsKey(Mastr));
        Assert.Equal("DataCardAggregated", properties["status"]);
        Assert.Contains(_log.Messages, m => m.StartsWith("Debug") && m.Contains(Netz) && m.Contains("DataCardAggregated"));
    }

    [Fact]
    public async Task Without_old_status_and_without_mapping_nothing_is_patched()
    {
        _rig.Options.Properties.Clear();
        var process = new AnmeldeProcess(Deal, TestData.Now);
        process.TransitionTo(ProcessState.DataCardAggregated, TestData.Now);

        await Sink().PublishAsync(process, default);

        Assert.Empty(_rig.Handler.Requests);
    }

    [Fact]
    public async Task Only_status_properties_without_old_status_still_patch_the_mapped_value()
    {
        _rig.Options.Properties.Clear();

        await Sink().PublishAsync(new AnmeldeProcess(Deal, TestData.Now), default);

        var properties = PatchedProperties(Assert.Single(_rig.Handler.Writes));
        Assert.Equal(new Dictionary<string, string?> { [Netz] = "offen" }, properties);
    }

    [Fact]
    public async Task Entry_with_empty_property_name_is_inactive_and_empty_option_value_counts_as_unmapped()
    {
        _rig.Options.StatusProperties =
        [
            new() { PropertyName = "  ", Values = new() { ["Created"] = "offen" } },
            new() { PropertyName = Mastr, Values = new() { ["Created"] = " " } },
        ];

        await Sink().PublishAsync(new AnmeldeProcess(Deal, TestData.Now), default);

        var properties = PatchedProperties(Assert.Single(_rig.Handler.Writes));
        Assert.Equal(["fehlertext", "status"], properties.Keys.Order().ToList());
    }

    [Fact]
    public async Task Written_value_is_logged_with_property_state_and_option_value()
    {
        await Sink().PublishAsync(new AnmeldeProcess(Deal, TestData.Now), default);

        Assert.Contains(_log.Messages, m => m.StartsWith("Information") && m.Contains(Netz) && m.Contains("offen") && m.Contains("Created"));
    }

    [Fact]
    public async Task Without_write_enabled_nothing_is_sent()
    {
        _rig.Options.WriteEnabled = false;

        await Sink().PublishAsync(new AnmeldeProcess(Deal, TestData.Now), default);

        Assert.Empty(_rig.Handler.Requests);
    }

    // Startprüfungen

    [Fact]
    public void Valid_status_properties_pass()
    {
        Assert.Empty(Errors());
    }

    [Theory]
    [InlineData("Eingereicht")]
    [InlineData("3")]
    [InlineData("_comment")]
    [InlineData("InbetriebnahmeReady")] // entfallen: MaStR läuft vor dem E.8
    public void Unknown_state_name_fails_even_for_an_inactive_entry(string key)
    {
        _rig.Options.StatusProperties.Add(new() { PropertyName = "", Values = new() { [key] = "x" } });

        Assert.Contains(Errors(), e => e.Contains("StatusProperties:2") && e.Contains(key));
    }

    [Fact]
    public void State_named_twice_with_different_case_fails()
    {
        _rig.Options.StatusProperties[0].Values["CREATED"] = "neu";

        Assert.Contains(Errors(), e => e.Contains("StatusProperties:0") && e.Contains("doppelt"));
    }

    [Fact]
    public void Duplicate_property_name_fails()
    {
        _rig.Options.StatusProperties.Add(new() { PropertyName = " PV_STATUS_NETZANMELDUNG ", Values = new() { ["Completed"] = "fertig" } });

        Assert.Contains(Errors(), e => e.Contains("StatusProperties:2") && e.Contains("früheren Eintrag"));
    }

    [Theory]
    [InlineData("status")]
    [InlineData("fehlertext")]
    [InlineData("netzbetreiber")]
    public void Property_name_already_written_through_properties_fails(string property)
    {
        _rig.Options.StatusProperties[0].PropertyName = property;

        Assert.Contains(Errors(), e => e.Contains("StatusProperties:0") && e.Contains(property));
    }

    [Fact]
    public void Inactive_entry_is_not_checked_for_duplicates_or_echo()
    {
        _rig.Options.StatusProperties.Add(new() { PropertyName = "", Values = new() { ["Created"] = "offen" } });
        _rig.Options.TriggerRules.Add(new() { Kind = ProcessTriggerKind.RueckfrageReceived, PropertyName = "", Values = ["offen"] });

        Assert.Empty(Errors());
    }

    // Echo-Regel

    [Theory]
    [InlineData("eingereicht")]
    [InlineData(" EINGEREICHT ")]
    public void Trigger_value_equal_to_a_written_option_value_fails_with_property_and_value(string triggerValue)
    {
        _rig.Options.TriggerRules.Add(new()
        {
            Kind = ProcessTriggerKind.RueckfrageReceived, PropertyName = Netz, Values = ["rueckfrage_mangel", triggerValue],
        });

        var echo = Assert.Single(Errors());
        Assert.Contains(Netz, echo);
        Assert.Contains("„eingereicht“", echo);
        Assert.Contains("Echo", echo);
    }

    [Fact]
    public void Written_multi_select_value_echoes_when_one_part_is_a_trigger_value()
    {
        _rig.Options.StatusProperties[0].Values["Completed"] = "abgeschlossen;eingereicht_alt";
        _rig.Options.TriggerRules.Add(new()
        {
            Kind = ProcessTriggerKind.RueckfrageReceived, PropertyName = Netz, Values = ["eingereicht_alt"],
        });

        Assert.Contains(Errors(), e => e.Contains("abgeschlossen;eingereicht_alt") && e.Contains("Echo"));
    }

    [Fact]
    public void Trigger_on_the_same_property_with_another_value_is_allowed()
    {
        _rig.Options.TriggerRules.Add(new()
        {
            Kind = ProcessTriggerKind.RueckfrageReceived, PropertyName = Netz, Values = ["rueckfrage_mangel"],
        });

        Assert.Empty(Errors());
    }

    [Fact]
    public void Property_name_is_compared_without_case_and_whitespace()
    {
        _rig.Options.TriggerRules.Add(new()
        {
            Kind = ProcessTriggerKind.RueckfrageReceived, PropertyName = " PV_Status_Netzanmeldung", Values = ["offen"],
        });

        Assert.Contains(Errors(), e => e.Contains("offen") && e.Contains("Echo"));
    }

    [Fact]
    public void Trigger_without_values_on_a_written_property_fails()
    {
        _rig.Options.TriggerRules.Add(new() { Kind = ProcessTriggerKind.RueckfrageReceived, PropertyName = Mastr });

        Assert.Contains(Errors(), e => e.Contains(Mastr) && e.Contains("jedem Wert"));
    }

    [Fact]
    public void Date_trigger_on_a_written_property_fails_too()
    {
        _rig.Options.TriggerRules.Add(new() { Kind = ProcessTriggerKind.EinspeisezusageReceived, PropertyName = Netz, IsDate = true });

        Assert.Contains(Errors(), e => e.Contains(Netz) && e.Contains("jedem Wert"));
    }

    [Fact]
    public void Inactive_trigger_rule_is_ignored()
    {
        // Start ohne Values ist inaktiv (Pflicht-Values fehlen) und löst nichts aus.
        _rig.Options.TriggerRules.Add(new() { Kind = ProcessTriggerKind.Start, PropertyName = Netz });

        Assert.Empty(Errors());
    }

    [Fact]
    public void Entry_without_written_values_cannot_echo()
    {
        _rig.Options.StatusProperties.Add(new() { PropertyName = "pv_status_zaehler" });
        _rig.Options.TriggerRules.Add(new() { Kind = ProcessTriggerKind.ZaehlerwechselCompleted, PropertyName = "pv_status_zaehler", IsDate = true });

        Assert.Empty(Errors());
        Assert.Contains(HubSpotOptionsValidator.Warnings(_rig.Options), w => w.Contains("pv_status_zaehler"));
    }

    [Fact]
    public void Old_status_property_echoes_state_names()
    {
        _rig.Options.TriggerRules.Add(new()
        {
            Kind = ProcessTriggerKind.RueckfrageReceived, PropertyName = "status", Values = ["rueckfrageopen"],
        });

        var echo = Assert.Single(Errors());
        Assert.Contains("RueckfrageOpen", echo);
        Assert.Contains("Properties:Status", echo);
    }

    [Fact]
    public void Old_status_property_with_a_value_that_is_no_state_name_is_allowed()
    {
        _rig.Options.TriggerRules.Add(new()
        {
            Kind = ProcessTriggerKind.RueckfrageReceived, PropertyName = "status", Values = ["manuell_rueckfrage"],
        });

        Assert.Empty(Errors());
    }

    // K1: nur leere Values

    [Theory]
    [InlineData(ProcessTriggerKind.RueckfrageReceived)]
    [InlineData(ProcessTriggerKind.Start)]
    public void Trigger_with_only_blank_values_is_a_startup_error_not_an_echo(ProcessTriggerKind kind)
    {
        // Auch auf einer geschriebenen Property: gemeldet wird der eigentliche Fehler, nicht ein Echo.
        _rig.Options.TriggerRules.Add(new() { Kind = kind, PropertyName = Netz, Values = ["", "  "] });

        var error = Assert.Single(Errors());
        Assert.Contains("TriggerRules:1", error);
        Assert.Contains("nur leere Werte", error);
        Assert.DoesNotContain("Echo", error);
    }

    [Fact]
    public void Trigger_with_some_blank_values_is_fine()
    {
        _rig.Options.TriggerRules.Add(new() { Kind = ProcessTriggerKind.RueckfrageReceived, PropertyName = "rueckfrage", Values = ["", "ja"] });

        Assert.Empty(Errors());
    }

    // K2: frei geschriebene Properties des Status-Sinks

    [Theory]
    [InlineData("fehlertext")]
    [InlineData("netzbetreiber")]
    [InlineData("mastr_nummer_anlage")]
    [InlineData(" MASTR_NUMMER_SPEICHER ")]
    public void Any_trigger_on_a_free_text_property_written_by_the_status_sink_fails(string property)
    {
        _rig.Options.TriggerRules.Add(new() { Kind = ProcessTriggerKind.RueckfrageReceived, PropertyName = property, Values = ["irgendwas"] });

        var echo = Assert.Single(Errors());
        Assert.Contains("Echo", echo);
        Assert.Contains("TriggerRules:1", echo);
        Assert.Contains(property.Trim().ToLowerInvariant(), echo);
    }

    [Fact]
    public void Trigger_on_an_order_property_fails_only_when_the_object_is_the_deal()
    {
        _rig.Options.TriggerRules.Add(new() { Kind = ProcessTriggerKind.RueckfrageReceived, PropertyName = "nab_status", Values = ["x"] });

        Assert.Contains(Errors(), e => e.Contains("nab_status") && e.Contains("Echo"));

        _rig.Options.ObjectTypeId = "0-970";
        Assert.DoesNotContain(Errors(), e => e.Contains("nab_status"));
    }

    [Fact]
    public void Free_text_property_without_mapping_is_no_echo()
    {
        _rig.Options.Properties.Remove("Fehlertext");
        _rig.Options.TriggerRules.Add(new() { Kind = ProcessTriggerKind.RueckfrageReceived, PropertyName = "fehlertext", Values = ["x"] });

        Assert.Empty(Errors());
    }

    // W4: Stage-Property passt nicht zum Objekttyp

    [Fact]
    public void Dealstage_trigger_with_the_project_as_object_warns()
    {
        _rig.Options.ObjectTypeId = "0-970";

        Assert.Contains(HubSpotOptionsValidator.Warnings(_rig.Options), w => w.Contains("dealstage") && w.Contains("0-970"));
    }

    [Fact]
    public void Pipeline_stage_trigger_with_the_deal_as_object_warns()
    {
        _rig.Options.TriggerRules[0].PropertyName = "hs_pipeline_stage";

        Assert.Contains(HubSpotOptionsValidator.Warnings(_rig.Options), w => w.Contains("hs_pipeline_stage") && w.Contains("0-3"));
    }

    [Fact]
    public void Matching_stage_property_gives_no_warning()
    {
        Assert.Empty(HubSpotOptionsValidator.Warnings(_rig.Options));
    }

    [Fact]
    public void Old_status_property_with_any_value_trigger_fails()
    {
        _rig.Options.TriggerRules.Add(new() { Kind = ProcessTriggerKind.RueckfrageReceived, PropertyName = "status" });

        Assert.Contains(Errors(), e => e.Contains("status") && e.Contains("jedem Wert"));
    }

    [Fact]
    public void Status_properties_bind_from_configuration()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["HubSpot:StatusProperties:0:PropertyName"] = Netz,
            ["HubSpot:StatusProperties:0:Values:NetzanmeldungSubmitted"] = "eingereicht",
            ["HubSpot:StatusProperties:0:_comment"] = "wird ignoriert",
        }).Build();

        var options = configuration.GetSection(HubSpotOptions.SectionName).Get<HubSpotOptions>()!;

        var entry = Assert.Single(options.StatusProperties);
        Assert.Equal("eingereicht", entry.ValueFor(ProcessState.NetzanmeldungSubmitted));
    }

    // Versand-Notiz aus strukturierten Angaben

    private static AnmeldeProcess Submitted(string? transitionNote)
    {
        var process = new AnmeldeProcess(Deal, TestData.Now);
        process.TransitionTo(ProcessState.DataCardAggregated, TestData.Now);
        process.AssignNetzbetreiber("netze-duisburg", TestData.Now);
        process.TransitionTo(ProcessState.NetzbetreiberResolved, TestData.Now);
        process.TransitionTo(ProcessState.NetzanmeldungPrepared, TestData.Now);
        process.TransitionTo(ProcessState.NetzanmeldungSubmitted, TestData.Now, transitionNote);
        return process;
    }

    private HubSpotAuditSink Audit() =>
        new(_rig.Api, new HubSpotWriteOnce(_ledger, NullLogger<HubSpotWriteOnce>.Instance), HubSpotRig.Wrap(_rig.Options),
            new FixedTime(TestData.Now), NullLogger<HubSpotAuditSink>.Instance);

    private string NoteBody() =>
        JsonDocument.Parse(Assert.Single(_rig.Handler.Writes).Body!).RootElement.GetProperty("properties").GetProperty("hs_note_body").GetString()!;

    [Fact]
    public async Task Submission_note_takes_channel_and_reference_from_the_audit_event_not_from_the_transition_text()
    {
        var process = Submitted("ganz anderer Vermerkstext ohne Kanal");
        var evt = new AuditEvent("state-changed", "NetzanmeldungPrepared → NetzanmeldungSubmitted", AuditLevel.Info,
            new SubmissionAuditDetails(SubmissionKind.Netzanmeldung, "netze-duisburg-portal", DryRun: false, "NB-4711"));

        await Audit().WriteAsync(process, evt, default);

        var body = NoteBody();
        Assert.Contains("Kanal: netze-duisburg-portal", body);
        Assert.DoesNotContain("DryRun", body);
        Assert.Contains("Vorgangs-/Entwurfsnummer: NB-4711", body);
        Assert.Contains("Netzbetreiber: netze-duisburg", body);
    }

    [Fact]
    public async Task Dry_run_submission_is_marked_as_not_sent()
    {
        var evt = new AuditEvent("state-changed", "x", AuditLevel.Info,
            new SubmissionAuditDetails(SubmissionKind.Netzanmeldung, "netze-duisburg-portal", DryRun: true, null));

        await Audit().WriteAsync(Submitted(null), evt, default);

        Assert.Contains("nicht versendet (DryRun)", NoteBody());
        Assert.DoesNotContain("Vorgangs-/Entwurfsnummer", NoteBody());
    }

    [Fact]
    public async Task Submission_note_lists_the_files_of_the_stage()
    {
        var evt = new AuditEvent("state-changed", "x", AuditLevel.Info,
            new SubmissionAuditDetails(SubmissionKind.Netzanmeldung, "netze-duisburg-portal", DryRun: true, null,
                ["E1_Antragstellung.pdf", "E2_Datenblatt_Erzeugungsanlage.pdf", "Anhang EvuVollmacht"]));

        await Audit().WriteAsync(Submitted(null), evt, default);

        Assert.Contains("Dateien: E1_Antragstellung.pdf, E2_Datenblatt_Erzeugungsanlage.pdf, Anhang EvuVollmacht", NoteBody());
    }

    [Fact]
    public async Task Submission_note_without_files_has_no_file_line()
    {
        var evt = new AuditEvent("state-changed", "x", AuditLevel.Info,
            new SubmissionAuditDetails(SubmissionKind.Netzanmeldung, "netze-duisburg-portal", DryRun: false, null, []));

        await Audit().WriteAsync(Submitted(null), evt, default);

        Assert.DoesNotContain("Dateien:", NoteBody());
    }

    [Fact]
    public async Task Missing_submission_details_show_unknown_channel_instead_of_dropping_the_line()
    {
        await Audit().WriteAsync(Submitted("Netzanmeldung eingereicht über netze-duisburg-portal"),
            new AuditEvent("state-changed", "x", AuditLevel.Info), default);

        Assert.Contains("Kanal: unbekannt", NoteBody());
    }

    [Fact]
    public void Note_key_does_not_depend_on_the_submission_details()
    {
        var process = Submitted(null);
        var plain = new AuditEvent("state-changed", "NetzanmeldungPrepared → NetzanmeldungSubmitted", AuditLevel.Info);
        var detailed = plain with { Submission = new SubmissionAuditDetails(SubmissionKind.Netzanmeldung, "mail", false, "R-1") };

        Assert.Equal(HubSpotAuditSink.Key(process, plain), HubSpotAuditSink.Key(process, detailed));
        Assert.Equal($"note:{process.Id:N}:state-changed:{process.Transitions.Count}:"
            + HubSpotWriteOnce.ShortHash("NetzanmeldungPrepared → NetzanmeldungSubmitted"), HubSpotAuditSink.Key(process, plain));
    }
}
