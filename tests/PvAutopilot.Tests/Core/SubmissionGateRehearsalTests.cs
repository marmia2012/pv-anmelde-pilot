using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.Submission;
using PvAutopilot.Tests.Netzbetreiber;

namespace PvAutopilot.Tests.Core;

/// <summary>DryRun-Probelauf des Versandkanals (C1): nur im DryRun, nie Absenden.</summary>
public class SubmissionGateRehearsalTests
{
    private readonly InMemoryLedger _ledger = new();
    private readonly RehearsingChannel _channel = new();
    private readonly CapturingLogger<SubmissionGate> _log = new();
    private readonly ApplicationPackage _package = new(Guid.NewGuid(), SubmissionKind.Netzanmeldung, "netze-duisburg", [], []);

    private SubmissionGate Gate(SubmissionMode mode) =>
        new(_ledger, Options.Create(new SubmissionOptions { Mode = mode }), _log);

    private sealed class RehearsingChannel : ISubmissionChannel
    {
        public int Rehearsals { get; private set; }
        public int Sends { get; private set; }
        public Exception? RehearseFailure { get; set; }
        public string? RehearseReference { get; set; } = "ENT-42";
        public string Name => "rehearsing";

        public Task<SubmissionReceipt> SendAsync(ApplicationPackage package, CancellationToken ct)
        {
            Sends++;
            return Task.FromResult(new SubmissionReceipt("NB-1"));
        }

        public Task<string?> RehearseAsync(ApplicationPackage package, CancellationToken ct)
        {
            Rehearsals++;
            if (RehearseFailure is not null)
                throw RehearseFailure;
            return Task.FromResult(RehearseReference);
        }
    }

    [Fact]
    public async Task DryRun_rehearses_and_never_sends()
    {
        var result = await Gate(SubmissionMode.DryRun).SubmitAsync(_package, _channel, reviewApproved: true, default);

        Assert.Equal(SubmissionOutcome.DryRun, result.Outcome);
        Assert.Equal(1, _channel.Rehearsals);
        Assert.Equal(0, _channel.Sends);
        Assert.Equal(SubmissionStatus.DryRun, _ledger.Records[_package.IdempotencyKey].Status);
    }

    [Theory]
    [InlineData(SubmissionMode.Review, false)]
    [InlineData(SubmissionMode.Review, true)]
    [InlineData(SubmissionMode.Live, false)]
    [InlineData(SubmissionMode.Live, true)]
    public async Task Review_and_Live_never_rehearse(SubmissionMode mode, bool approved)
    {
        await Gate(mode).SubmitAsync(_package, _channel, approved, default);

        Assert.Equal(0, _channel.Rehearsals);
    }

    [Fact]
    public async Task Review_approved_sends_without_rehearsal()
    {
        var result = await Gate(SubmissionMode.Review).SubmitAsync(_package, _channel, true, default);

        Assert.Equal(SubmissionOutcome.Sent, result.Outcome);
        Assert.Equal(1, _channel.Sends);
        Assert.Equal(0, _channel.Rehearsals);
    }

    [Fact]
    public async Task Rehearsal_failure_propagates_and_ledger_stays_DryRun()
    {
        _channel.RehearseFailure = new InvalidOperationException("Portal kaputt");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Gate(SubmissionMode.DryRun).SubmitAsync(_package, _channel, false, default));

        Assert.Equal(SubmissionStatus.DryRun, _ledger.Records[_package.IdempotencyKey].Status);
        Assert.Equal(0, _channel.Sends);
    }

    [Fact]
    public async Task Second_DryRun_rehearses_again()
    {
        var gate = Gate(SubmissionMode.DryRun);

        await gate.SubmitAsync(_package, _channel, false, default);
        await gate.SubmitAsync(_package, _channel, false, default);

        Assert.Equal(2, _channel.Rehearsals);
        Assert.Equal(0, _channel.Sends);
    }

    [Fact]
    public async Task Rehearsal_after_failure_can_be_retried_and_then_succeeds()
    {
        var gate = Gate(SubmissionMode.DryRun);
        _channel.RehearseFailure = new HttpRequestException("Timeout");
        await Assert.ThrowsAsync<HttpRequestException>(() => gate.SubmitAsync(_package, _channel, false, default));

        _channel.RehearseFailure = null;
        var result = await gate.SubmitAsync(_package, _channel, false, default);

        Assert.Equal(SubmissionOutcome.DryRun, result.Outcome);
        Assert.Equal(2, _channel.Rehearsals);
    }

    [Fact]
    public async Task Already_sent_submission_is_not_rehearsed_in_DryRun()
    {
        await Gate(SubmissionMode.Live).SubmitAsync(_package, _channel, false, default);

        var result = await Gate(SubmissionMode.DryRun).SubmitAsync(_package, _channel, false, default);

        Assert.Equal(SubmissionOutcome.AlreadySent, result.Outcome);
        Assert.Equal(0, _channel.Rehearsals);
    }

    [Fact]
    public async Task ExecuteAsync_without_rehearse_behaves_as_before()
    {
        var sends = 0;
        var key = _package.Key;

        var result = await Gate(SubmissionMode.DryRun).ExecuteAsync(
            key, "mastr", _ => { sends++; return Task.FromResult(new SubmissionReceipt("M-1")); }, false, default);

        Assert.Equal(SubmissionOutcome.DryRun, result.Outcome);
        Assert.Equal(0, sends);
        Assert.Equal(SubmissionStatus.DryRun, _ledger.Records[key.Value].Status);
        Assert.DoesNotContain(_log.Entries, e => e.Message.Contains("Probelauf"));
    }

    [Fact]
    public async Task ExecuteAsync_with_rehearse_delegate_calls_it_only_in_DryRun()
    {
        var rehearsals = 0;
        Task<string?> Rehearse(CancellationToken _) { rehearsals++; return Task.FromResult<string?>(null); }
        Task<SubmissionReceipt> Send(CancellationToken _) => Task.FromResult(new SubmissionReceipt("X"));

        await Gate(SubmissionMode.DryRun).ExecuteAsync(_package.Key, "c", Send, false, default, Rehearse);
        Assert.Equal(1, rehearsals);

        await Gate(SubmissionMode.Live).ExecuteAsync(new SubmissionKey(Guid.NewGuid(), SubmissionKind.Mastr), "c", Send, false, default, Rehearse);
        Assert.Equal(1, rehearsals);
    }

    [Fact]
    public async Task Rehearsal_reference_is_logged()
    {
        await Gate(SubmissionMode.DryRun).SubmitAsync(_package, _channel, false, default);

        Assert.Contains(_log.Entries, e => e.Message.Contains("ENT-42"));
    }

    [Fact]
    public async Task Null_rehearsal_reference_creates_no_rehearsal_log_entry()
    {
        _channel.RehearseReference = null;

        await Gate(SubmissionMode.DryRun).SubmitAsync(_package, _channel, false, default);

        Assert.Equal(1, _channel.Rehearsals);
        Assert.DoesNotContain(_log.Entries, e => e.Message.Contains("Probelauf"));
    }

    [Fact]
    public async Task Channel_without_own_rehearsal_is_a_no_op_in_DryRun()
    {
        var plain = new FakeChannel();

        var result = await Gate(SubmissionMode.DryRun).SubmitAsync(_package, plain, false, default);

        Assert.Equal(SubmissionOutcome.DryRun, result.Outcome);
        Assert.Empty(plain.Sent);
    }
}
