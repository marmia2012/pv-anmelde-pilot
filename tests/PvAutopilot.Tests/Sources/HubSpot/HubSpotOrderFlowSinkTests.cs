using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PvAutopilot.Core.Orders;
using PvAutopilot.Sources.HubSpot;
using K = PvAutopilot.Sources.HubSpot.HubSpotPropertyKeys;

namespace PvAutopilot.Tests.Sources.HubSpot;

/// <summary>
/// Ablauf Sales → Projekt am Deal (Feature C) gegen simuliertes HubSpot: „Auftrag erhalten“ (Stage, Reonic-Projekt-ID),
/// Angebotslinks und die Schalter der Auftragsübernahme.
/// </summary>
public class HubSpotOrderFlowSinkTests
{
    private const string Deal = HubSpotRig.DealId;
    private const string Sig = "sig-1";
    private const string Project = "reonic-1";
    private const string Offered = "stage-angebot-versendet";
    private const string Received = "stage-auftrag-erhalten";
    private const string External = "https://angebot.example/t/p?variant=v";
    private const string Internal = "https://app.example/intern/p";

    private readonly HubSpotRig _rig = new();
    private readonly InMemoryCrmWriteLedger _ledger = new();
    private readonly CapturingLogger<HubSpotOrderSink> _log = new();
    private readonly PvAutopilot.Tests.Core.OrderAlertRecorder _alert = new();
    private readonly OrderTransferOptions _transfer = new();
    private HttpStatusCode? _patchStatus;
    private Func<RecordedRequest, HttpStatusCode?>? _patchFor;

    public HubSpotOrderFlowSinkTests()
    {
        _rig.Options.WriteEnabled = true;
        _rig.Options.OrderReceivedDealStage = Received;
        _rig.Options.OrderReceivedFromStages = [Offered, "stage-verhandlung"];
        SetDeal(Offered, null);
        _rig.Handler.Map(HttpMethod.Patch, $"crm/v3/objects/0-3/{Deal}", r =>
            (_patchFor?.Invoke(r) ?? _patchStatus) is { } status ? HubSpotHandler.Status(status) : HubSpotHandler.Json(new { id = Deal }));
        _rig.Handler.Map(HttpMethod.Post, "crm/v3/objects/line_items", _ => HubSpotHandler.Json(new { id = "L1" }));
        _rig.Handler.Map(HttpMethod.Get, $"crm/v4/objects/0-3/{Deal}/associations/line_items", _ => HubSpotHandler.Json(new { results = Array.Empty<object>() }));
    }

    private void SetDeal(string? stage, string? reonicId, string? external = null, string? intern = null) =>
        _rig.SetDeal(new()
        {
            ["dealstage"] = stage,
            [K.ReonicProjectId] = reonicId,
            [K.ReonicAngebotExtern] = external,
            [K.ReonicAngebotIntern] = intern,
        });

    private HubSpotOrderSink Sink()
    {
        var options = HubSpotRig.Wrap(_rig.Options);
        var once = new HubSpotWriteOnce(_ledger, NullLogger<HubSpotWriteOnce>.Instance);
        var time = new FixedTime(TestData.Now);
        return new HubSpotOrderSink(_rig.Api, once, _ledger,
            new HubSpotTaskSink(_rig.Api, once, options, time, NullLogger<HubSpotTaskSink>.Instance),
            new HubSpotDocumentArchive(_rig.Api, once, options, time, NullLogger<HubSpotDocumentArchive>.Instance),
            _alert, options, Microsoft.Extensions.Options.Options.Create(_transfer), _log);
    }

    private IEnumerable<RecordedRequest> Patches => _rig.Handler.Writes.Where(r => r.Method == HttpMethod.Patch);

    private static Dictionary<string, string> Props(RecordedRequest request) =>
        JsonDocument.Parse(request.Body!).RootElement.GetProperty("properties").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);

    private Task<OrderReceivedResult> MarkAsync() => Sink().MarkOrderReceivedAsync(Deal, Project, Sig, default);

    // Auftrag erhalten: Deal-Stage

    [Fact]
    public async Task Deal_in_an_allowed_stage_is_moved_and_the_empty_reonic_id_is_set_in_one_patch()
    {
        var result = await MarkAsync();

        Assert.Equal(new OrderReceivedResult { Written = true, StageChanged = true, PlanningProjectIdSet = true }, result);
        var patch = Assert.Single(Patches);
        Assert.Equal(new Dictionary<string, string> { ["dealstage"] = Received, ["reonic_project_id"] = Project }, Props(patch));
        var get = Assert.Single(_rig.Handler.Requests, r => r.Method == HttpMethod.Get);
        Assert.Equal(["dealstage", "reonic_project_id"], get.RequestedProperties.Order());
    }

    [Fact]
    public async Task Deal_already_in_order_received_is_not_patched()
    {
        SetDeal(Received, Project);

        var result = await MarkAsync();

        Assert.False(result.StageChanged);
        Assert.Empty(Patches);
    }

    [Theory]
    [InlineData("stage-montage")]
    [InlineData("closedwon")]
    [InlineData(null)]
    public async Task Deal_in_a_stage_outside_the_allowed_list_is_never_moved(string? stage)
    {
        SetDeal(stage, Project);

        var result = await MarkAsync();

        Assert.False(result.StageChanged);
        Assert.Empty(Patches);
    }

    [Fact]
    public async Task Filled_reonic_id_is_never_overwritten_even_if_it_differs()
    {
        SetDeal(Offered, "anderes-projekt");

        var result = await MarkAsync();

        Assert.False(result.PlanningProjectIdSet);
        Assert.Equal(new Dictionary<string, string> { ["dealstage"] = Received }, Props(Assert.Single(Patches)));
        Assert.Contains(_log.Messages, m => m.StartsWith("Warning") && m.Contains("anderes-projekt"));
    }

    [Fact]
    public async Task Without_target_stage_only_the_reonic_id_is_set()
    {
        _rig.Options.OrderReceivedDealStage = "";
        _rig.Options.OrderReceivedFromStages = [];

        var result = await MarkAsync();

        Assert.False(result.StageChanged);
        Assert.Equal(new Dictionary<string, string> { ["reonic_project_id"] = Project }, Props(Assert.Single(Patches)));
    }

    [Fact]
    public async Task Without_write_enabled_there_is_no_patch_but_a_preview()
    {
        _rig.Options.WriteEnabled = false;

        var result = await MarkAsync();

        Assert.Equal(new OrderReceivedResult { Written = false, StageChanged = true, PlanningProjectIdSet = true }, result);
        Assert.Empty(_rig.Handler.Writes);
    }

    [Fact]
    public async Task Rejected_patch_alerts_exactly_once_per_signature()
    {
        _patchStatus = HttpStatusCode.BadRequest;

        var first = await MarkAsync();
        var second = await MarkAsync();

        Assert.True(first.Rejected);
        Assert.True(second.Rejected);
        var alert = Assert.Single(_alert.Sent);
        Assert.Contains(Deal, alert.Subject);
        Assert.Contains("order-sync?signatureRequestId=sig-1", alert.Body);
        Assert.Contains("alert:order-received-patch:sig-1", _ledger.Records.Keys);
    }

    [Fact]
    public async Task Rejected_combined_patch_is_retried_with_the_stage_alone_and_still_alerts()
    {
        _patchFor = r => Props(r).ContainsKey("reonic_project_id") ? HttpStatusCode.BadRequest : null;

        var result = await MarkAsync();

        Assert.Equal(new OrderReceivedResult { Written = true, StageChanged = true, Rejected = true }, result);
        Assert.Equal(2, Patches.Count());
        Assert.Equal(new Dictionary<string, string> { ["dealstage"] = Received }, Props(Patches.Last()));
        Assert.Single(_alert.Sent);
    }

    [Fact]
    public async Task Rejected_stage_only_patch_is_not_retried()
    {
        SetDeal(Offered, Project);
        _patchStatus = HttpStatusCode.BadRequest;

        Assert.Equal(new OrderReceivedResult { Rejected = true }, await MarkAsync());
        Assert.Single(Patches);
    }

    [Fact]
    public async Task Rejected_combined_patch_without_stage_change_is_not_retried()
    {
        SetDeal(Received, null);
        _patchStatus = HttpStatusCode.BadRequest;

        Assert.True((await MarkAsync()).Rejected);
        Assert.Single(Patches);
    }

    [Fact]
    public async Task Offer_links_count_as_configured_when_one_link_property_is_mapped()
    {
        Assert.True(Sink().OfferLinksConfigured);
        _rig.Options.Properties[K.ReonicAngebotExtern] = "";
        Assert.True(Sink().OfferLinksConfigured);
        _rig.Options.Properties[K.ReonicAngebotIntern] = " ";
        Assert.False(Sink().OfferLinksConfigured);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Technical_errors_throw_for_retry_without_alert(HttpStatusCode status)
    {
        _patchStatus = status;

        await Assert.ThrowsAsync<HttpRequestException>(MarkAsync);
        Assert.Empty(_alert.Sent);
    }

    [Fact]
    public async Task Missing_deal_is_reported()
    {
        _rig.Handler.Get($"crm/v3/objects/0-3/{Deal}", HttpStatusCode.NotFound);

        Assert.True((await MarkAsync()).DealNotFound);
        Assert.Empty(Patches);
    }

    // Angebotslinks

    private Task<OfferLinksOutcome> LinksAsync(string? external = External, string? intern = Internal) =>
        Sink().PublishOfferLinksAsync(Deal, external, intern, default);

    [Fact]
    public async Task Both_links_are_written_in_one_patch()
    {
        Assert.Equal(OfferLinksOutcome.Written, await LinksAsync());

        Assert.Equal(new Dictionary<string, string> { ["reonic_angebot_extern"] = External, ["reonic_angebot_intern"] = Internal },
            Props(Assert.Single(Patches)));
    }

    [Fact]
    public async Task Same_values_are_not_written_again()
    {
        SetDeal(Offered, Project, External, Internal);

        Assert.Equal(OfferLinksOutcome.Unchanged, await LinksAsync());
        Assert.Empty(Patches);
    }

    [Fact]
    public async Task Only_the_changed_and_present_link_is_written()
    {
        SetDeal(Offered, Project, External, "https://alt.example/");

        Assert.Equal(OfferLinksOutcome.Written, await LinksAsync(external: External, intern: Internal));
        Assert.Equal(new Dictionary<string, string> { ["reonic_angebot_intern"] = Internal }, Props(Assert.Single(Patches)));

        await LinksAsync(external: "https://neu.example/", intern: null);
        Assert.Equal(new Dictionary<string, string> { ["reonic_angebot_extern"] = "https://neu.example/" }, Props(Patches.Last()));
    }

    [Fact]
    public async Task Without_write_enabled_there_is_no_patch()
    {
        _rig.Options.WriteEnabled = false;

        Assert.Equal(OfferLinksOutcome.WriteDisabled, await LinksAsync());
        Assert.Empty(_rig.Handler.Writes);
    }

    [Fact]
    public async Task Without_mapped_link_properties_nothing_is_read_or_written()
    {
        _rig.Options.Properties[K.ReonicAngebotExtern] = "";
        _rig.Options.Properties[K.ReonicAngebotIntern] = "";

        Assert.Equal(OfferLinksOutcome.NotConfigured, await LinksAsync());
        Assert.Empty(_rig.Handler.Requests);
    }

    [Fact]
    public async Task Rejected_link_patch_alerts_once_and_logs_no_links()
    {
        _patchStatus = HttpStatusCode.UnprocessableEntity;

        Assert.Equal(OfferLinksOutcome.Rejected, await LinksAsync());
        Assert.Equal(OfferLinksOutcome.Rejected, await LinksAsync());

        Assert.Single(_alert.Sent);
        Assert.DoesNotContain("https://", _log.All);
        Assert.DoesNotContain("https://", _alert.Sent[0].Body);
    }

    // Schalter Reonic:OrderTransfer

    [Fact]
    public async Task Without_line_items_and_pdf_there_are_no_line_item_and_file_calls()
    {
        _transfer.LineItems = false;
        _transfer.SignedPdf = false;
        var order = new SignedOrder
        {
            PlanningProjectId = Project, SignatureRequestId = Sig, IsSigned = true, CrmProjectId = Deal, VariantId = "v1",
            Positions = [new OrderPosition("module", "Marke", "Modul", null, null, 10m, 100m, 19m)],
        };

        var result = await Sink().PublishAsync(order, [0x25, 0x50], default);

        Assert.True(result.Written);
        Assert.Equal(0, result.LineItemCount);
        Assert.DoesNotContain(_rig.Handler.Requests, r => r.Path.Contains("line_items", StringComparison.Ordinal));
        Assert.DoesNotContain(_rig.Handler.Requests, r => r.Path.StartsWith("files/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task With_line_items_the_positions_are_still_created()
    {
        var order = new SignedOrder
        {
            PlanningProjectId = Project, SignatureRequestId = Sig, IsSigned = true, CrmProjectId = Deal, VariantId = "v1",
            Positions = [new OrderPosition("module", "Marke", "Modul", null, null, 10m, 100m, 19m)],
        };

        var result = await Sink().PublishAsync(order, null, default);

        Assert.Equal(1, result.LineItemCount);
        Assert.Single(_rig.Handler.Writes, r => r.Method == HttpMethod.Post && r.Path == "crm/v3/objects/line_items");
    }
}
