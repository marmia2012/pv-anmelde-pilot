using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Orders;
using PvAutopilot.Core.Sources;
using PvAutopilot.Tests.Sources.HubSpot;

namespace PvAutopilot.Tests.Core;

/// <summary>NAB-Karte bei der Auftragsübernahme (S2, Service-Seite). Fakes, keine echten Systeme.</summary>
public class OrderTransferNabCardTests
{
    private const string Project = "reonic-proj-1";
    private const string Sig = "sig-1";
    private const string Deal = "4711";

    private sealed class PlanningFake : IPlanningDataSource
    {
        public PlanningData Data { get; set; } = new() { Hauptzaehlernummer = "1ESY-GEHEIM-123" };
        public Exception? Throw { get; set; }
        public Action? OnRead { get; set; }
        public List<string> Reads { get; } = [];
        public List<string?> Signatures { get; } = [];

        public Task<PlanningData> GetPlanningDataAsync(string planningProjectId, CancellationToken ct, string? signatureRequestId = null)
        {
            Reads.Add(planningProjectId);
            Signatures.Add(signatureRequestId);
            OnRead?.Invoke();
            return Throw is null ? Task.FromResult(Data) : throw Throw;
        }
    }

    private readonly FakeOrderSource _source = new();
    private readonly FakeOrderSink _sink = new();
    private readonly PlanningFake _planning = new();
    private readonly OrderAlertRecorder _alert = new();
    private readonly InMemoryCrmWriteLedger _ledger = new();
    private readonly CapturingLogger<OrderTransferService> _log = new();
    private readonly FixedTime _time = new(new DateTimeOffset(2026, 12, 9, 23, 30, 0, TimeSpan.Zero));

    public OrderTransferNabCardTests() => _source.Order = Order();

    private OrderTransferService Service() => new(_source, _planning, _sink, _alert, _ledger, _time, new FakePlanningBoard(), OrderFlowFakes.Switches(), _log);

    private static SignedOrder Order(string? signature = Sig, bool signed = true, string? variant = "v1", int positions = 2,
        IReadOnlyList<string>? problems = null) => new()
    {
        PlanningProjectId = Project,
        SignatureRequestId = signature,
        IsSigned = signed,
        CrmProjectId = Deal,
        VariantId = variant,
        Positions = Enumerable.Range(0, positions).Select(i => new OrderPosition("module", "Marke", $"Modul {i}", null, null, 1, 100m, 19m)).ToList(),
        Problems = problems ?? [],
    };

    [Fact]
    public async Task Successful_transfer_publishes_one_card_for_deal_and_signature_with_the_current_time()
    {
        var result = await Service().TransferAsync(Project, Sig, default);

        var (deal, signature, card) = Assert.Single(_sink.NabCards);
        Assert.Equal(Deal, deal);
        Assert.Equal(Sig, signature);
        Assert.Equal(_time.Now, card.CreatedAt);
        Assert.Contains("Hauptzählernummer: 1ESY-GEHEIM-123", card.Text);
        Assert.Equal([Project], _planning.Reads);
        Assert.True(result.NabCardWritten);
        Assert.True(result.NabCardComplete);
    }

    [Fact]
    public async Task Planning_data_is_read_for_the_transferred_signature_also_without_a_reported_one()
    {
        _source.Order = Order(signature: "sig-jüngste");

        await Service().TransferAsync(Project, null, default);

        Assert.Equal(["sig-jüngste"], _planning.Signatures);
        Assert.Equal("sig-jüngste", Assert.Single(_sink.NabCards).Signature);
    }

    [Fact]
    public async Task Planning_problems_make_the_card_incomplete_without_an_extra_task()
    {
        _planning.Data = new PlanningData { Problems = ["Zählernummer fehlt"] };

        var result = await Service().TransferAsync(Project, Sig, default);

        Assert.False(result.NabCardComplete);
        Assert.True(result.NabCardWritten);
        Assert.Equal("- Zählernummer fehlt", Assert.Single(_sink.NabCards).Card.MissingText);
        Assert.Empty(_sink.Tasks.Calls);
    }

    [Fact]
    public async Task Preview_without_write_enabled_still_renders_but_reports_not_written()
    {
        _sink.Result = new OrderPublishResult { Written = false, SkipReason = OrderSkipReasons.WriteDisabled, LineItemCount = 2 };
        _sink.NabCardResult = false;

        var result = await Service().TransferAsync(Project, Sig, default);

        Assert.Single(_sink.NabCards);
        Assert.False(result.NabCardWritten);
        Assert.True(result.NabCardComplete);
        Assert.Equal(OrderSkipReasons.WriteDisabled, result.SkipReason);
    }

    [Fact]
    public async Task Order_problems_create_their_task_before_the_card_is_published()
    {
        _source.Order = Order(problems: ["Reonic: Auftrags-PDF fehlt"]);
        var tasksAtRead = -1;
        _planning.OnRead = () => tasksAtRead = _sink.Tasks.Calls.Count;

        var result = await Service().TransferAsync(Project, Sig, default);

        Assert.Equal(1, tasksAtRead);
        Assert.Single(_sink.NabCards);
        Assert.True(result.NabCardWritten);
    }

    [Fact]
    public async Task Second_signature_writes_no_card_and_does_not_even_read_planning_data()
    {
        _sink.Result = new OrderPublishResult { SkipReason = OrderSkipReasons.SecondSignature };

        var result = await Service().TransferAsync(Project, Sig, default);

        Assert.Empty(_sink.NabCards);
        Assert.Empty(_planning.Reads);
        Assert.False(result.NabCardWritten);
    }

    [Fact]
    public async Task Deal_not_found_in_publish_writes_no_card()
    {
        _sink.Result = new OrderPublishResult { SkipReason = OrderSkipReasons.DealNotFound };

        var result = await Service().TransferAsync(Project, Sig, default);

        Assert.Empty(_sink.NabCards);
        Assert.Empty(_planning.Reads);
        Assert.False(result.NabCardWritten);
    }

    [Fact]
    public async Task Deal_not_found_for_the_problem_task_writes_no_card()
    {
        _source.Order = Order(problems: ["Reonic: irgendwas"]);
        _sink.DealExists = false;

        var result = await Service().TransferAsync(Project, Sig, default);

        Assert.Empty(_sink.NabCards);
        Assert.False(result.NabCardWritten);
    }

    [Theory]
    [InlineData("variant")]
    [InlineData("positions")]
    [InlineData("unsigned")]
    public async Task Missing_variant_positions_or_signature_write_no_card(string case_)
    {
        _source.Order = case_ switch
        {
            "variant" => Order(variant: null, positions: 0),
            "positions" => Order(positions: 0),
            _ => Order(signed: false, variant: null, positions: 0),
        };

        var result = await Service().TransferAsync(Project, case_ == "unsigned" ? null : Sig, default);

        Assert.Empty(_sink.NabCards);
        Assert.Empty(_planning.Reads);
        Assert.Empty(_sink.Published);
        Assert.False(result.NabCardWritten);
    }

    [Fact]
    public async Task Order_without_deal_writes_no_card()
    {
        _source.Order = Order() with { CrmProjectId = null };

        await Service().TransferAsync(Project, Sig, default);

        Assert.Empty(_sink.NabCards);
        Assert.Empty(_planning.Reads);
    }

    [Fact]
    public async Task Technical_error_reading_planning_data_is_rethrown_after_the_transfer_and_problem_task()
    {
        _source.Order = Order(problems: ["Reonic: irgendwas"]);
        _planning.Throw = new HttpRequestException("Reonic nicht erreichbar");

        await Assert.ThrowsAsync<HttpRequestException>(() => Service().TransferAsync(Project, Sig, default));

        Assert.Single(_sink.Published);
        Assert.Single(_sink.Tasks.Calls);
        Assert.Empty(_sink.NabCards);
        Assert.Empty(_alert.Sent);
    }

    [Fact]
    public async Task Retry_after_a_planning_error_publishes_the_card()
    {
        _planning.Throw = new HttpRequestException("Reonic nicht erreichbar");
        await Assert.ThrowsAsync<HttpRequestException>(() => Service().TransferAsync(Project, Sig, default));
        _planning.Throw = null;

        var result = await Service().TransferAsync(Project, Sig, default);

        Assert.Single(_sink.NabCards);
        Assert.True(result.NabCardWritten);
    }

    [Fact]
    public async Task Sink_exception_is_not_swallowed()
    {
        var sink = new ThrowingCardSink();
        var service = new OrderTransferService(_source, _planning, sink, _alert, _ledger, _time, new FakePlanningBoard(), OrderFlowFakes.Switches(), _log);

        await Assert.ThrowsAsync<HttpRequestException>(() => service.TransferAsync(Project, Sig, default));
    }

    [Fact]
    public async Task Logs_contain_neither_card_text_nor_values_but_the_counts()
    {
        _planning.Data = new PlanningData
        {
            Hauptzaehlernummer = "1ESY-GEHEIM-123",
            Module = [new ModulPosition("Geheimhersteller", "Geheimmodell", 450m, 20m)],
            Problems = ["Messkonzept fehlt"],
        };

        await Service().TransferAsync(Project, Sig, default);
        _sink.NabCardResult = false;
        await Service().TransferAsync(Project, Sig, default);

        var all = _log.All;
        foreach (var secret in new[] { "1ESY-GEHEIM-123", "Geheimhersteller", "Geheimmodell", "Erstellt vom PV-Autopilot", "Messkonzept fehlt" })
            Assert.DoesNotContain(secret, all);
        Assert.Contains(Deal, all);
        Assert.Contains("Lücken", all);
    }

    private sealed class ThrowingCardSink : ICrmOrderSink
    {
        public Task<OrderPublishResult> PublishAsync(SignedOrder order, byte[]? signedPdf, CancellationToken ct) =>
            Task.FromResult(new OrderPublishResult { Written = true });

        public Task<bool> CreateOrderTaskAsync(string dealId, string taskKey, string title, string body, CancellationToken ct) =>
            Task.FromResult(true);

        public Task<bool> PublishNabCardAsync(string dealId, string signatureRequestId, NabCard card, CancellationToken ct) =>
            throw new HttpRequestException("HubSpot 500");

        public Task<OrderReceivedResult> MarkOrderReceivedAsync(string dealId, string planningProjectId, string signatureRequestId, CancellationToken ct) =>
            Task.FromResult(new OrderReceivedResult());

        public bool OfferLinksConfigured => true;

        public Task<OfferLinksOutcome> PublishOfferLinksAsync(string dealId, string? externalUrl, string? internalUrl, CancellationToken ct) =>
            Task.FromResult(OfferLinksOutcome.Unchanged);
    }
}
