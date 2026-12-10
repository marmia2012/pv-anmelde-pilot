using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Microsoft.Extensions.Logging.Abstractions;
using PvAutopilot.Core.Orders;
using PvAutopilot.Infrastructure.Jobs;
using PvAutopilot.Tests.Sources.HubSpot;

namespace PvAutopilot.Tests.Core;

/// <summary>C2 und C3 im Ablauf der Auftragsübernahme (<see cref="OrderTransferService"/>) mit Fakes.</summary>
public class OrderTransferOrderReceivedTests
{
    private const string Project = "reonic-proj-1";
    private const string Sig = "sig-1";
    private const string Deal = "4711";

    private readonly FakeOrderSource _source = new();
    private readonly FakeOrderSink _sink = new();
    private readonly OrderAlertRecorder _alert = new();
    private readonly InMemoryCrmWriteLedger _ledger = new();
    private readonly FakePlanningBoard _board = new();
    private readonly OrderTransferOptions _switches = new();
    private readonly CapturingLogger<OrderTransferService> _log = new();

    private static readonly DocumentRefFactory Pdf = new();

    public OrderTransferOrderReceivedTests()
    {
        _source.Order = new SignedOrder
        {
            PlanningProjectId = Project, SignatureRequestId = Sig, IsSigned = true, CrmProjectId = Deal, VariantId = "v1",
            Positions = [new OrderPosition("module", "M", "N", null, null, 1, 1m, null)],
            SignedPdf = Pdf.Create(),
        };
        _source.Pdf = [0x25];
    }

    private OrderTransferService Service() => new(_source, new FakePlanningSource(), _sink, _alert, _ledger, TimeProvider.System, _board,
        Microsoft.Extensions.Options.Options.Create(_switches), _log);

    private Task<OrderTransferResult> TransferAsync() => Service().TransferAsync(Project, Sig, default);

    [Fact]
    public async Task After_the_transfer_reonic_is_moved_and_the_deal_marked_with_project_deal_and_signature()
    {
        var result = await TransferAsync();

        Assert.Equal([Project], _board.Moves);
        Assert.Equal([(Deal, Project, Sig)], _sink.Received);
        Assert.Equal(nameof(PlanningMoveOutcome.Moved), result.PlanningMove);
        Assert.True(result.DealStageChanged);
        Assert.True(result.PlanningProjectIdSet);
    }

    [Fact]
    public async Task Second_signature_moves_nothing()
    {
        _sink.Result = new OrderPublishResult { SkipReason = OrderSkipReasons.SecondSignature };

        var result = await TransferAsync();

        Assert.Empty(_board.Moves);
        Assert.Empty(_sink.Received);
        Assert.Null(result.PlanningMove);
    }

    [Fact]
    public async Task Missing_variant_or_unsigned_order_moves_nothing()
    {
        _source.Order = _source.Order! with { VariantId = null, Positions = [] };
        await TransferAsync();

        _source.Order = _source.Order with { IsSigned = false };
        await Service().TransferAsync(Project, null, default);

        Assert.Empty(_board.Moves);
        Assert.Empty(_sink.Received);
    }

    [Fact]
    public async Task Rejected_reonic_move_alerts_exactly_once_per_signature_and_the_deal_is_still_marked()
    {
        _board.Result = new PlanningMoveResult(PlanningMoveOutcome.Rejected, 422);

        var first = await TransferAsync();
        await TransferAsync();

        var alert = Assert.Single(_alert.Sent);
        Assert.Contains(Project, alert.Subject);
        Assert.Contains("HTTP 422", alert.Body);
        Assert.Contains("alert:reonic-move:sig-1", _ledger.Records.Keys);
        Assert.Equal(nameof(PlanningMoveOutcome.Rejected), first.PlanningMove);
        Assert.Equal(2, _sink.Received.Count);
    }

    [Fact]
    public async Task Technical_reonic_error_is_not_swallowed()
    {
        var service = new OrderTransferService(_source, new FakePlanningSource(), _sink, _alert, _ledger, TimeProvider.System, new ThrowingBoard(),
            Microsoft.Extensions.Options.Options.Create(_switches), _log);

        await Assert.ThrowsAsync<HttpRequestException>(() => service.TransferAsync(Project, Sig, default));
        Assert.Empty(_alert.Sent);
    }

    [Fact]
    public async Task Without_signed_pdf_switch_nothing_is_downloaded()
    {
        _switches.SignedPdf = false;

        var result = await TransferAsync();

        Assert.Empty(_source.Downloads);
        Assert.Null(Assert.Single(_sink.Published).Pdf);
        Assert.DoesNotContain(result.Problems, p => p.Contains("PDF"));
    }

    [Fact]
    public async Task With_signed_pdf_switch_the_pdf_is_downloaded_as_before()
    {
        await TransferAsync();

        Assert.Single(_source.Downloads);
        Assert.NotNull(Assert.Single(_sink.Published).Pdf);
    }

    [Fact]
    public async Task Without_line_items_a_variant_without_positions_does_not_block_order_received()
    {
        _switches.LineItems = false;
        _source.Order = _source.Order! with { Positions = [] };

        var result = await TransferAsync();

        Assert.Equal([Project], _board.Moves);
        Assert.Equal([(Deal, Project, Sig)], _sink.Received);
        Assert.Single(_sink.Published);
        Assert.DoesNotContain(result.Problems, p => p.Contains("Positionen"));
        Assert.Empty(_sink.Tasks.Calls);
    }

    [Fact]
    public async Task With_line_items_a_variant_without_positions_still_blocks_and_creates_a_task()
    {
        _source.Order = _source.Order! with { Positions = [] };

        var result = await TransferAsync();

        Assert.Equal(OrderSkipReasons.VariantMissing, result.SkipReason);
        Assert.Empty(_board.Moves);
        Assert.Empty(_sink.Received);
        Assert.Single(_sink.Tasks.Calls);
    }

    [Fact]
    public async Task Deal_missing_at_order_received_alerts_once_and_skips_the_nab_card()
    {
        _sink.ReceivedResult = new OrderReceivedResult { DealNotFound = true };

        var result = await TransferAsync();
        await TransferAsync();

        Assert.Equal(OrderSkipReasons.DealNotFound, result.SkipReason);
        Assert.Empty(_sink.NabCards);
        var alert = Assert.Single(_alert.Sent);
        Assert.Contains(Deal, alert.Subject);
        Assert.Contains(_log.Messages, m => m.StartsWith("Warning") && m.Contains("„Auftrag erhalten“ nicht gefunden"));
    }

    [Fact]
    public async Task Rejected_order_received_is_in_the_result_and_the_log_and_the_transfer_continues()
    {
        _sink.ReceivedResult = new OrderReceivedResult { Rejected = true };

        var result = await TransferAsync();

        Assert.True(result.OrderReceivedRejected);
        Assert.Null(result.SkipReason);
        Assert.Single(_sink.NabCards);
        Assert.Contains(_log.Messages, m => m.StartsWith("Warning") && m.Contains("abgelehnt"));
    }

    [Fact]
    public async Task Withdrawn_signature_creates_one_task_per_signature_on_the_deal_and_rolls_nothing_back()
    {
        _source.Order = _source.Order! with { IsSigned = false };

        Assert.True(await Service().SignatureWithdrawnAsync(Project, Sig, default));

        var task = Assert.Single(_sink.Tasks.Calls);
        Assert.Equal(Deal, task.CrmProjectId);
        Assert.Equal(OrderTransferService.SignatureWithdrawnTaskKey(Sig), task.Key);
        Assert.Equal(OrderTransferService.SignatureWithdrawnTaskTitle, task.Title);
        Assert.Empty(_board.Moves);
        Assert.Empty(_sink.Received);
        Assert.Empty(_sink.Published);
        Assert.Empty(_source.Downloads);
        Assert.Equal([(Project, (string?)Sig)], _source.Reads);
    }

    [Fact]
    public async Task Withdrawn_signature_without_deal_or_with_missing_deal_alerts_once()
    {
        _source.Order = _source.Order! with { CrmProjectId = null };
        Assert.False(await Service().SignatureWithdrawnAsync(Project, Sig, default));
        Assert.False(await Service().SignatureWithdrawnAsync(Project, Sig, default));
        Assert.Single(_alert.Sent);

        _source.Order = _source.Order with { CrmProjectId = Deal };
        _sink.DealExists = false;
        Assert.False(await Service().SignatureWithdrawnAsync(Project, Sig, default));
        Assert.False(await Service().SignatureWithdrawnAsync(Project, Sig, default));
        Assert.Equal(2, _alert.Sent.Count);
        Assert.Empty(_sink.Tasks.Calls);
    }

    private sealed class DocumentRefFactory
    {
        public PvAutopilot.Core.DataCard.DocumentRef Create() =>
            new(PvAutopilot.Core.DataCard.DocumentKind.Auftrag, "reonic-signature", "https://files.example/x.pdf", "Auftrag unterschrieben.pdf");
    }

    private sealed class ThrowingBoard : IPlanningProjectBoard
    {
        public Task<PlanningMoveResult> MoveToOrderReceivedAsync(string planningProjectId, CancellationToken ct) =>
            throw new HttpRequestException("Reonic POST residentialProjects/x/update: HTTP 503", null, System.Net.HttpStatusCode.ServiceUnavailable);
    }
}

internal sealed class FakeOfferLinkSource : IOfferLinkSource
{
    public OfferLinks? Links { get; set; } = new("reonic-proj-1", "4711", "https://extern.example/a", "https://intern.example/b");
    public Exception? Throw { get; set; }
    public int Reads { get; private set; }

    public Task<OfferLinks?> GetOfferLinksAsync(string planningProjectId, CancellationToken ct)
    {
        Reads++;
        return Throw is null ? Task.FromResult(Links) : throw Throw;
    }
}

/// <summary>C1: <see cref="OfferLinksService"/> und <see cref="OfferLinksJob"/> (Dedupe über die Event-ID).</summary>
public class OfferLinksTests
{
    private const string Project = "reonic-proj-1";

    private readonly FakeOfferLinkSource _source = new();
    private readonly FakeOrderSink _sink = new();
    private readonly OrderAlertRecorder _alert = new();
    private readonly InMemoryCrmWriteLedger _ledger = new();
    private readonly CapturingLogger<OfferLinksService> _log = new();
    private readonly SimpleLock _lock = new();
    private readonly SimpleJobs _jobs = new();

    private OfferLinksService Service() => new(_source, _sink, _alert, _ledger, _log);

    private OfferLinksJob Job() => new(Service(), _lock, _jobs, _ledger, _alert, NullLogger<OfferLinksJob>.Instance);

    [Fact]
    public async Task Links_are_passed_to_the_deal()
    {
        Assert.Equal(OfferLinksOutcome.Written, await Service().PublishAsync(Project, default));

        Assert.Equal([("4711", (string?)"https://extern.example/a", (string?)"https://intern.example/b")], _sink.OfferLinks);
        Assert.Empty(_alert.Sent);
        Assert.DoesNotContain("example", _log.All);
    }

    [Fact]
    public async Task Without_mapped_link_property_reonic_is_not_read()
    {
        _sink.OfferLinksConfigured = false;

        Assert.Equal(OfferLinksOutcome.NotConfigured, await Service().PublishAsync(Project, default));
        Assert.Equal(0, _source.Reads);
        Assert.Empty(_sink.OfferLinks);
    }

    [Fact]
    public async Task Denied_internal_link_alerts_once_and_the_external_link_is_still_written()
    {
        _source.Links = _source.Links! with { InternalUrl = null, InternalLinkDenied = true };

        Assert.Equal(OfferLinksOutcome.Written, await Service().PublishAsync(Project, default));
        await Service().PublishAsync(Project, default);

        var alert = Assert.Single(_alert.Sent);
        Assert.Contains("links:read", alert.Body);
        Assert.Contains(OfferLinksService.InternalLinkDeniedAlertKey, _ledger.Records.Keys);
        Assert.All(_sink.OfferLinks, l => Assert.Equal(("4711", (string?)"https://extern.example/a", (string?)null), l));
    }

    [Fact]
    public async Task Without_deal_id_alerts_once_and_writes_nothing()
    {
        _source.Links = _source.Links! with { CrmDealId = " " };

        Assert.Equal(OfferLinksOutcome.NoDeal, await Service().PublishAsync(Project, default));
        await Service().PublishAsync(Project, default);

        Assert.Single(_alert.Sent);
        Assert.Empty(_sink.OfferLinks);
    }

    [Fact]
    public async Task Without_any_link_nothing_is_written()
    {
        _source.Links = _source.Links! with { ExternalUrl = null, InternalUrl = null };

        Assert.Equal(OfferLinksOutcome.NoLinks, await Service().PublishAsync(Project, default));
        Assert.Empty(_sink.OfferLinks);
    }

    [Fact]
    public async Task Unknown_project_and_unknown_deal_alert_once_each()
    {
        _source.Links = null;
        Assert.Equal(OfferLinksOutcome.ProjectNotFound, await Service().PublishAsync(Project, default));
        await Service().PublishAsync(Project, default);

        _source.Links = new(Project, "4711", "https://extern.example/a", null);
        _sink.OfferLinksResult = OfferLinksOutcome.DealNotFound;
        await Service().PublishAsync(Project, default);
        await Service().PublishAsync(Project, default);

        Assert.Equal(2, _alert.Sent.Count);
    }

    [Fact]
    public async Task Same_event_twice_runs_only_once()
    {
        await Job().RunCoreAsync(Project, "evt-1", 0, default);
        await Job().RunCoreAsync(Project, "evt-1", 0, default);

        Assert.Equal(1, _source.Reads);
        Assert.Single(_sink.OfferLinks);
        Assert.Equal(Project, _ledger.Records[OfferLinksJob.EventKey("evt-1")].ExternalId);
    }

    [Fact]
    public async Task Other_event_and_event_without_id_run_again()
    {
        await Job().RunCoreAsync(Project, "evt-1", 0, default);
        await Job().RunCoreAsync(Project, "evt-2", 0, default);
        await Job().RunCoreAsync(Project, null, 0, default);

        Assert.Equal(3, _source.Reads);
    }

    [Fact]
    public async Task Failed_run_is_not_marked_so_the_retry_runs_and_the_last_retry_alerts()
    {
        _source.Throw = new HttpRequestException("Reonic residentialProjects/x: HTTP 503", null, System.Net.HttpStatusCode.ServiceUnavailable);

        await Assert.ThrowsAsync<HttpRequestException>(() => Job().RunCoreAsync(Project, "evt-1", 0, default));
        Assert.DoesNotContain(OfferLinksJob.EventKey("evt-1"), _ledger.Records.Keys);

        await Job().RunCoreAsync(Project, "evt-1", OfferLinksJob.MaxRetries, default);
        var alert = Assert.Single(_alert.Sent);
        Assert.Contains("HTTP 503", alert.Body);

        _source.Throw = null;
        await Job().RunCoreAsync(Project, "evt-1", 0, default);
        Assert.Single(_sink.OfferLinks);
    }

    [Fact]
    public async Task Busy_project_reschedules_and_does_nothing()
    {
        _lock.Busy = true;

        await Job().RunCoreAsync(Project, "evt-1", 0, default);

        Assert.Equal(0, _source.Reads);
        var (job, state) = Assert.Single(_jobs.Created);
        Assert.IsType<ScheduledState>(state);
        Assert.Equal(typeof(OfferLinksJob), job.Type);
        Assert.Equal(OrderTransferJob.LockId(Project), Assert.Single(_lock.Ids));
    }

    [Fact]
    public void Scheduler_enqueues_the_job_with_project_and_event()
    {
        new HangfireOfferLinksScheduler(_jobs).Enqueue(Project, "evt-1");

        var (job, state) = Assert.Single(_jobs.Created);
        Assert.IsType<EnqueuedState>(state);
        Assert.Equal(typeof(OfferLinksJob), job.Type);
        Assert.Equal(Project, job.Args[0]);
        Assert.Equal("evt-1", job.Args[1]);
    }

    private sealed class SimpleLock : IProcessRunLock
    {
        public bool Busy { get; set; }
        public List<Guid> Ids { get; } = [];

        public Task<IAsyncDisposable?> TryAcquireAsync(Guid processId, TimeSpan wait, CancellationToken ct)
        {
            Ids.Add(processId);
            return Task.FromResult<IAsyncDisposable?>(Busy ? null : new Held());
        }

        private sealed class Held : IAsyncDisposable
        {
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class SimpleJobs : IBackgroundJobClient
    {
        public List<(Job Job, IState State)> Created { get; } = [];

        public string Create(Job job, IState state)
        {
            Created.Add((job, state));
            return Created.Count.ToString();
        }

        public bool ChangeState(string jobId, IState state, string expectedState) => false;
    }
}
