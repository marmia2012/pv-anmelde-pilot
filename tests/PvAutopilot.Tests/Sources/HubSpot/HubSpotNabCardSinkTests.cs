using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Orders;
using PvAutopilot.Core.Sources;
using PvAutopilot.Sources.HubSpot;
using K = PvAutopilot.Sources.HubSpot.HubSpotPropertyKeys;

namespace PvAutopilot.Tests.Sources.HubSpot;

/// <summary>NAB-Karte schreiben (S2, Sink-Seite) gegen simuliertes HubSpot. Alle Daten erfunden.</summary>
public class HubSpotNabCardSinkTests
{
    private const string Deal = HubSpotRig.DealId;
    private const string Sig = "sig-1";
    private static readonly DateTimeOffset At = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    private readonly HubSpotRig _rig = new();
    private readonly InMemoryCrmWriteLedger _ledger = new();
    private readonly CapturingLogger<HubSpotOrderSink> _log = new();
    private readonly PvAutopilot.Tests.Core.OrderAlertRecorder _alert = new();
    private HttpStatusCode _patchStatus = HttpStatusCode.OK;

    public HubSpotNabCardSinkTests()
    {
        _rig.Options.WriteEnabled = true;
        _rig.Handler.Map(HttpMethod.Patch, $"crm/v3/objects/0-3/{Deal}", _ =>
            _patchStatus == HttpStatusCode.OK ? HubSpotHandler.Json(new { id = Deal }) : HubSpotHandler.Status(_patchStatus));
    }

    private HubSpotOrderSink Sink()
    {
        var options = HubSpotRig.Wrap(_rig.Options);
        var once = new HubSpotWriteOnce(_ledger, NullLogger<HubSpotWriteOnce>.Instance);
        return new HubSpotOrderSink(_rig.Api, once, _ledger,
            new HubSpotTaskSink(_rig.Api, once, options, new FixedTime(TestData.Now), NullLogger<HubSpotTaskSink>.Instance),
            new HubSpotDocumentArchive(_rig.Api, once, options, new FixedTime(TestData.Now), NullLogger<HubSpotDocumentArchive>.Instance),
            _alert, options, PvAutopilot.Tests.Core.OrderFlowFakes.Switches(), _log);
    }

    private static NabCard Card(bool complete = true, string text = "Kartentext", string missing = "") =>
        new(text, complete, complete ? string.Empty : missing, At) { ProblemCount = complete ? 0 : 1 };

    private IEnumerable<RecordedRequest> Patches => _rig.Handler.Writes.Where(r => r.Method == HttpMethod.Patch);

    private static Dictionary<string, string> Props(RecordedRequest request) =>
        JsonDocument.Parse(request.Body!).RootElement.GetProperty("properties").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.GetString()!);

    private void MapOnly(params string[] keys)
    {
        foreach (var key in new[] { K.NabDatenkarte, K.NabStatus, K.NabFehlendeDaten, K.NabZuletztAktualisiert }.Except(keys))
            _rig.Options.Properties.Remove(key);
    }

    [Fact]
    public async Task Complete_card_is_patched_once_with_exactly_the_four_mapped_properties()
    {
        var written = await Sink().PublishNabCardAsync(Deal, Sig, Card(text: "Zeile 1\nZeile 2"), default);

        Assert.True(written);
        var props = Props(Assert.Single(Patches));
        Assert.Equal(["nab_datenkarte", "nab_fehlende_daten", "nab_status", "nab_zuletzt_aktualisiert"], props.Keys.Order());
        Assert.Equal("Zeile 1\nZeile 2", props["nab_datenkarte"]);
        Assert.Equal("karte_bereit", props["nab_status"]);
        Assert.Equal(string.Empty, props["nab_fehlende_daten"]);
        Assert.Equal(At.ToUnixTimeMilliseconds().ToString(), props["nab_zuletzt_aktualisiert"]);
        Assert.Contains(NabKey(Deal, Sig), _ledger.Records.Keys);
    }

    [Fact]
    public async Task Incomplete_card_uses_the_incomplete_status_and_lists_the_gaps()
    {
        await Sink().PublishNabCardAsync(Deal, Sig, Card(complete: false, missing: "- Zählernummer fehlt"), default);

        var props = Props(Assert.Single(Patches));
        Assert.Equal("daten_fehlen", props["nab_status"]);
        Assert.Equal("- Zählernummer fehlt", props["nab_fehlende_daten"]);
    }

    [Fact]
    public async Task Complete_card_clears_the_gap_property_even_if_the_card_carries_gap_text()
    {
        var card = new NabCard("Kartentext", true, "- alter Lückentext", At);

        await Sink().PublishNabCardAsync(Deal, Sig, card, default);

        var props = Props(Assert.Single(Patches));
        Assert.Equal("karte_bereit", props["nab_status"]);
        Assert.Equal(string.Empty, props["nab_fehlende_daten"]);
    }

    [Fact]
    public async Task Status_values_come_from_the_configuration()
    {
        _rig.Options.NabStatusValues = new() { Complete = "  Karte bereit ", Incomplete = "Daten fehlen" };

        await Sink().PublishNabCardAsync(Deal, Sig, Card(), default);

        Assert.Equal("Karte bereit", Props(Assert.Single(Patches))["nab_status"]);
    }

    [Fact]
    public async Task Unmapped_keys_are_left_out_of_the_patch()
    {
        MapOnly(K.NabDatenkarte, K.NabZuletztAktualisiert);

        await Sink().PublishNabCardAsync(Deal, Sig, Card(), default);

        Assert.Equal(["nab_datenkarte", "nab_zuletzt_aktualisiert"], Props(Assert.Single(Patches)).Keys.Order());
    }

    [Fact]
    public async Task Whitespace_mapping_counts_as_unmapped()
    {
        MapOnly(K.NabDatenkarte);
        _rig.Options.Properties[K.NabStatus] = "  ";

        await Sink().PublishNabCardAsync(Deal, Sig, Card(), default);

        Assert.Equal(["nab_datenkarte"], Props(Assert.Single(Patches)).Keys);
    }

    [Fact]
    public async Task Without_any_mapping_nothing_is_sent_and_false_is_returned()
    {
        MapOnly();

        var written = await Sink().PublishNabCardAsync(Deal, Sig, Card(), default);

        Assert.False(written);
        Assert.Empty(_rig.Handler.Requests);
        Assert.Empty(_ledger.Records);
    }

    [Fact]
    public async Task Without_write_enabled_no_request_is_sent_and_nothing_is_recorded()
    {
        _rig.Options.WriteEnabled = false;

        var written = await Sink().PublishNabCardAsync(Deal, Sig, Card(), default);

        Assert.False(written);
        Assert.Empty(_rig.Handler.Requests);
        Assert.Empty(_ledger.Records);
    }

    [Fact]
    public async Task Second_call_for_the_same_deal_and_signature_sends_no_second_patch_and_still_reports_written()
    {
        await Sink().PublishNabCardAsync(Deal, Sig, Card(), default);

        var again = await Sink().PublishNabCardAsync(Deal, Sig, Card(text: "Handkorrektur überschrieben?"), default);

        Assert.True(again);
        Assert.Single(Patches);
    }

    [Fact]
    public async Task Another_signature_at_the_same_deal_patches_again()
    {
        await Sink().PublishNabCardAsync(Deal, Sig, Card(text: "alt"), default);

        await Sink().PublishNabCardAsync(Deal, "sig-2", Card(text: "neu"), default);

        Assert.Equal(2, Patches.Count());
        Assert.Equal("neu", Props(Patches.Last())["nab_datenkarte"]);
        Assert.Contains(NabKey(Deal, "sig-2"), _ledger.Records.Keys);
    }

    [Fact]
    public async Task Patch_400_does_not_throw_logs_an_error_and_alerts_once_even_on_the_second_call()
    {
        _patchStatus = HttpStatusCode.BadRequest;

        var first = await Sink().PublishNabCardAsync(Deal, Sig, Card(), default);
        var second = await Sink().PublishNabCardAsync(Deal, Sig, Card(), default);

        Assert.False(first);
        Assert.False(second);
        var alert = Assert.Single(_alert.Sent);
        Assert.Contains(Deal, alert.Subject);
        Assert.Contains("400", alert.Body);
        Assert.Contains($"alert:nabcard-patch:{Sig}", _ledger.Records.Keys);
        Assert.Contains(_log.Messages, m => m.StartsWith("Error:", StringComparison.Ordinal));
        Assert.Equal(2, Patches.Count());
    }

    [Fact]
    public async Task Rejected_card_leaves_no_ledger_entry_so_a_later_run_can_write_it()
    {
        _patchStatus = HttpStatusCode.BadRequest;
        await Sink().PublishNabCardAsync(Deal, Sig, Card(), default);
        Assert.DoesNotContain(NabKey(Deal, Sig), _ledger.Records.Keys);

        _patchStatus = HttpStatusCode.OK;
        var written = await Sink().PublishNabCardAsync(Deal, Sig, Card(), default);

        Assert.True(written);
        Assert.Contains(NabKey(Deal, Sig), _ledger.Records.Keys);
        Assert.Single(_alert.Sent);
    }

    [Fact]
    public async Task Alert_text_names_ids_status_and_property_names_but_no_card_content()
    {
        _patchStatus = HttpStatusCode.BadRequest;

        await Sink().PublishNabCardAsync(Deal, Sig, Card(complete: false, text: "GEHEIMER-KARTENTEXT", missing: "- GEHEIME-LUECKE"), default);

        var alert = Assert.Single(_alert.Sent);
        foreach (var secret in new[] { "GEHEIMER-KARTENTEXT", "GEHEIME-LUECKE" })
        {
            Assert.DoesNotContain(secret, alert.Subject);
            Assert.DoesNotContain(secret, alert.Body);
        }
        Assert.Contains("nab_datenkarte", alert.Body);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task Rate_limit_and_server_errors_are_thrown_so_the_job_retries(HttpStatusCode status)
    {
        _patchStatus = status;

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => Sink().PublishNabCardAsync(Deal, Sig, Card(), default));

        Assert.Equal(status, ex.StatusCode);
        Assert.Empty(_alert.Sent);
        Assert.DoesNotContain(NabKey(Deal, Sig), _ledger.Records.Keys);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Auth_errors_are_technical_and_thrown_so_the_job_retries(HttpStatusCode status)
    {
        // 401/403 = Token bzw. Scope, kein Konfigurationsfehler der Properties: Retry, danach Alarm des OrderTransferJob.
        _patchStatus = status;

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => Sink().PublishNabCardAsync(Deal, Sig, Card(), default));

        Assert.Equal(status, ex.StatusCode);
        Assert.Empty(_alert.Sent);
        Assert.DoesNotContain(NabKey(Deal, Sig), _ledger.Records.Keys);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task Validation_errors_are_permanent_and_alert_once(HttpStatusCode status)
    {
        _patchStatus = status;

        var written = await Sink().PublishNabCardAsync(Deal, Sig, Card(), default);

        Assert.False(written);
        Assert.Single(_alert.Sent);
        Assert.DoesNotContain(NabKey(Deal, Sig), _ledger.Records.Keys);
    }

    [Fact]
    public async Task Alert_names_the_retry_path_with_the_explicit_signature_and_no_longer_claims_order_properties_are_fine()
    {
        _patchStatus = HttpStatusCode.BadRequest;

        await Sink().PublishNabCardAsync(Deal, Sig, Card(), default);

        var body = Assert.Single(_alert.Sent).Body;
        Assert.Contains($"POST /admin/reonic/projects/<Reonic-Projekt>/order-sync?signatureRequestId={Sig}", body);
        Assert.Contains("Artikel und PDF", body);
        Assert.DoesNotContain("Auftrags-Properties", body);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Logs_contain_no_card_text_or_gap_text(bool writeEnabled)
    {
        _rig.Options.WriteEnabled = writeEnabled;
        var card = Card(complete: false, text: "GEHEIMER-KARTENTEXT 1ESY-GEHEIM", missing: "- GEHEIME-LUECKE");

        await Sink().PublishNabCardAsync(Deal, Sig, card, default);
        _patchStatus = HttpStatusCode.BadRequest;
        await Sink().PublishNabCardAsync(Deal, "sig-2", card, default);

        Assert.NotEmpty(_log.Messages);
        foreach (var secret in new[] { "GEHEIMER-KARTENTEXT", "1ESY-GEHEIM", "GEHEIME-LUECKE" })
            Assert.DoesNotContain(secret, _log.All);
        Assert.Contains(Deal, _log.All);
    }

    private static string NabKey(string deal, string sig) => $"nabcard:{deal}:{sig}";
}

/// <summary>Startprüfung für <c>NabStatusValues</c> (S2).</summary>
public class HubSpotNabStatusValuesValidationTests
{
    [Fact]
    public void Default_options_with_both_values_are_valid()
    {
        Assert.Empty(HubSpotOptionsValidator.Errors(HubSpotRig.DefaultOptions()));
    }

    [Theory]
    [InlineData("", "daten_fehlen")]
    [InlineData("karte_bereit", "")]
    [InlineData("  ", "daten_fehlen")]
    [InlineData("karte_bereit", " ")]
    [InlineData("", "")]
    public void Mapped_nab_status_without_both_status_values_is_a_startup_error(string complete, string incomplete)
    {
        var options = HubSpotRig.DefaultOptions();
        options.NabStatusValues = new() { Complete = complete, Incomplete = incomplete };

        var error = Assert.Single(HubSpotOptionsValidator.Errors(options));
        Assert.Contains("NabStatus", error);
        Assert.Contains("NabStatusValues", error);
    }

    [Fact]
    public void Unmapped_nab_status_needs_no_status_values()
    {
        var options = HubSpotRig.DefaultOptions();
        options.Properties.Remove(K.NabStatus);
        options.NabStatusValues = new();

        Assert.Empty(HubSpotOptionsValidator.Errors(options));
    }
}

/// <summary>Startprüfung: gleiche Optionswerte für vollständig und unvollständig.</summary>
public class HubSpotNabStatusValuesDistinctTests
{
    [Theory]
    [InlineData("Karte bereit", "Karte bereit")]
    [InlineData("Karte bereit", " karte BEREIT ")]
    public void Equal_complete_and_incomplete_values_are_a_startup_error(string complete, string incomplete)
    {
        var options = HubSpotRig.DefaultOptions();
        options.NabStatusValues = new() { Complete = complete, Incomplete = incomplete };

        var error = Assert.Single(HubSpotOptionsValidator.Errors(options));
        Assert.Contains("NabStatusValues", error);
        Assert.Contains("nicht gleich", error);
    }
}
