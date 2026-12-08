using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Tests.Core;
using PvAutopilot.Core.Sources;
using PvAutopilot.Core.Submission;
using PvAutopilot.Netzbetreiber.NetzeDuisburg;
using PvAutopilot.Netzbetreiber.NetzeDuisburg.Channels;
using Microsoft.Extensions.Options;
using DI = PvAutopilot.Netzbetreiber.NetzeDuisburg.DependencyInjection;

namespace PvAutopilot.Tests.Netzbetreiber;

/// <summary>Portal-Kanal Netze Duisburg: Klickstrecke-Sperre, Einreichungsarten, Optionen und Paket.</summary>
public class NetzeDuisburgPortalChannelTests
{
    private readonly Session _session = new();
    private readonly Factory _factory;
    private readonly CapturingLogger<NetzeDuisburgPortalChannel> _log = new();

    public NetzeDuisburgPortalChannelTests() => _factory = new Factory(_session);

    private NetzeDuisburgPortalChannel Channel(bool clickPathRecorded) =>
        new(new NetzeDuisburgPortalFlow(_factory, new Resolver(), NullLogger<NetzeDuisburgPortalFlow>.Instance), _log)
        {
            CanRehearse = clickPathRecorded,
            CanSubmit = clickPathRecorded,
        };

    private NetzeDuisburgPortalChannel Channel(bool canRehearse, bool canSubmit) =>
        new(new NetzeDuisburgPortalFlow(_factory, new Resolver(), NullLogger<NetzeDuisburgPortalFlow>.Instance), _log)
        {
            CanRehearse = canRehearse,
            CanSubmit = canSubmit,
        };

    private static ApplicationPackage Package(SubmissionKind kind = SubmissionKind.Netzanmeldung) =>
        new(Guid.NewGuid(), kind, "netze-duisburg", [], [], DataCard: NetzeDuisburgFixtures.PortalCard());

    private sealed class Session : NetzeDuisburgPortalSession
    {
        public int Submits { get; private set; }
        public override bool SupportsDraft => true;
        public override Task LoginAsync(CancellationToken ct) => Task.CompletedTask;
        public override Task CreateApplicationAsync(SubmissionKind kind, CancellationToken ct) => Task.CompletedTask;
        public override Task FillPagesAsync(PortalApplication application, CancellationToken ct) => Task.CompletedTask;
        public override Task UploadAsync(PortalUpload upload, CancellationToken ct) => Task.CompletedTask;
        public override Task<string?> SaveDraftAsync(CancellationToken ct) => Task.FromResult<string?>("ENT-1");
        public override Task<string?> CaptureScreenshotAsync(string label, CancellationToken ct) => Task.FromResult<string?>(null);
        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
        protected override Task<string> SubmitCoreAsync(CancellationToken ct)
        {
            Submits++;
            return Task.FromResult("V-1");
        }
    }

    private sealed class Factory(Session session) : INetzeDuisburgPortalSessionFactory
    {
        public int Opened { get; private set; }

        public Task<INetzeDuisburgPortalSession> OpenAsync(string runId, CancellationToken ct)
        {
            Opened++;
            return Task.FromResult<INetzeDuisburgPortalSession>(session);
        }
    }

    private sealed class Resolver : IDocumentContentResolver
    {
        public Task<DocumentContent> GetContentAsync(DocumentRef document, CancellationToken ct) =>
            Task.FromResult(new DocumentContent([1], "application/pdf", "x.pdf"));
    }

    // ---- Klickstrecke noch nicht aufgenommen ----

    [Fact]
    public async Task Without_click_path_rehearsal_returns_null_warns_and_touches_nothing()
    {
        var result = await Channel(clickPathRecorded: false).RehearseAsync(Package(), default);

        Assert.Null(result);
        Assert.Equal(0, _factory.Opened);
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task Without_click_path_send_is_not_sent_and_touches_nothing()
    {
        await Assert.ThrowsAsync<SubmissionNotSentException>(() => Channel(clickPathRecorded: false).SendAsync(Package(), default));

        Assert.Equal(0, _factory.Opened);
        Assert.Equal(0, _session.Submits);
    }

    [Fact]
    public async Task Default_click_path_flags_follow_the_selectors_and_submit_is_still_locked()
    {
        // TEMPORÄR: Solange Absenden-Selektoren fehlen, darf der Standardkanal nicht versenden.
        var channel = new NetzeDuisburgPortalChannel(
            new NetzeDuisburgPortalFlow(_factory, new Resolver(), NullLogger<NetzeDuisburgPortalFlow>.Instance), _log);

        Assert.Equal(NetzeDuisburgSelectors.CanRehearse, channel.CanRehearse);
        Assert.Equal(NetzeDuisburgSelectors.CanSubmit, channel.CanSubmit);
        if (!NetzeDuisburgSelectors.CanSubmit)
        {
            await Assert.ThrowsAsync<SubmissionNotSentException>(() => channel.SendAsync(Package(), default));
            Assert.Equal(0, _factory.Opened);
        }
    }

    // ---- Probelauf möglich, Absenden noch gesperrt (Stand 08.12.2026) ----

    [Fact]
    public async Task Rehearsal_only_rehearses_and_never_submits()
    {
        var result = await Channel(canRehearse: true, canSubmit: false).RehearseAsync(Package(), default);

        Assert.Equal("ENT-1", result);
        Assert.Equal(1, _factory.Opened);
        Assert.Equal(0, _session.Submits);
        Assert.DoesNotContain(_log.Entries, e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task Rehearsal_only_send_is_not_sent_without_opening_a_session()
    {
        var ex = await Assert.ThrowsAsync<SubmissionNotSentException>(
            () => Channel(canRehearse: true, canSubmit: false).SendAsync(Package(), default));

        Assert.Equal(0, _factory.Opened);
        Assert.Equal(0, _session.Submits);
        Assert.Contains("Nachaufnahme", ex.Message);
    }

    [Fact]
    public async Task Gate_in_Live_with_rehearsal_only_channel_sends_nothing()
    {
        var gate = new SubmissionGate(new InMemoryLedger(),
            Options.Create(new SubmissionOptions { Mode = SubmissionMode.Live }), NullLogger<SubmissionGate>.Instance);

        await Assert.ThrowsAnyAsync<Exception>(
            () => gate.SubmitAsync(Package(), Channel(canRehearse: true, canSubmit: false), false, default));

        Assert.Equal(0, _factory.Opened);
        Assert.Equal(0, _session.Submits);
    }

    [Fact]
    public async Task Without_rehearsal_flow_is_not_called_even_if_submit_flag_is_set()
    {
        var channel = Channel(canRehearse: false, canSubmit: true);

        Assert.Null(await channel.RehearseAsync(Package(), default));

        Assert.Equal(0, _factory.Opened);
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Warning);
    }

    // ---- Mit Klickstrecke ----

    [Fact]
    public async Task With_click_path_rehearsal_runs_flow_and_returns_draft_without_submit()
    {
        var result = await Channel(clickPathRecorded: true).RehearseAsync(Package(), default);

        Assert.Equal("ENT-1", result);
        Assert.Equal(1, _factory.Opened);
        Assert.Equal(0, _session.Submits);
    }

    [Fact]
    public async Task With_click_path_send_submits_and_returns_receipt()
    {
        var receipt = await Channel(clickPathRecorded: true).SendAsync(Package(), default);

        Assert.Equal("V-1", receipt.ExternalReference);
        Assert.Equal(1, _session.Submits);
    }

    [Fact]
    public void Channel_name_is_stable()
    {
        Assert.Equal("netze-duisburg-portal", Channel(true).Name);
    }

    // ---- Andere Einreichungsarten ----

    [Theory]
    [InlineData(SubmissionKind.Inbetriebnahme)]
    [InlineData(SubmissionKind.Zaehlerwechsel)]
    [InlineData(SubmissionKind.Mastr)]
    public async Task Other_kinds_are_skipped_in_rehearsal_and_not_sent(SubmissionKind kind)
    {
        var channel = Channel(clickPathRecorded: true);

        Assert.Null(await channel.RehearseAsync(Package(kind), default));
        await Assert.ThrowsAsync<SubmissionNotSentException>(() => channel.SendAsync(Package(kind), default));

        Assert.Equal(0, _factory.Opened);
        Assert.Equal(0, _session.Submits);
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Warning);
    }

    // ---- Zusammenspiel mit dem Gate ----

    [Fact]
    public async Task Gate_in_DryRun_rehearses_through_the_portal_channel_without_submitting()
    {
        var gate = new SubmissionGate(new InMemoryLedger(),
            Options.Create(new SubmissionOptions { Mode = SubmissionMode.DryRun }), NullLogger<SubmissionGate>.Instance);

        var result = await gate.SubmitAsync(Package(), Channel(clickPathRecorded: true), reviewApproved: true, default);

        Assert.Equal(SubmissionOutcome.DryRun, result.Outcome);
        Assert.Equal(1, _factory.Opened);
        Assert.Equal(0, _session.Submits);
        Assert.False(_session.SubmitAllowed);
    }

    [Fact]
    public async Task Gate_in_Live_submits_through_the_portal_channel()
    {
        var gate = new SubmissionGate(new InMemoryLedger(),
            Options.Create(new SubmissionOptions { Mode = SubmissionMode.Live }), NullLogger<SubmissionGate>.Instance);

        var result = await gate.SubmitAsync(Package(), Channel(clickPathRecorded: true), false, default);

        Assert.Equal(new SubmissionResult(SubmissionOutcome.Sent, "V-1"), result);
        Assert.Equal(1, _session.Submits);
    }

    // ---- Optionen ----

    [Theory]
    // Kanal, Klickstrecke vollständig, Benutzer, Passwort, erwartet gültig
    [InlineData(NetzeDuisburgChannelKind.Mail, false, false, false, true)]
    [InlineData(NetzeDuisburgChannelKind.Mail, false, true, true, true)]
    [InlineData(NetzeDuisburgChannelKind.Mail, true, false, false, true)]
    [InlineData(NetzeDuisburgChannelKind.Mail, true, true, true, true)]
    [InlineData(NetzeDuisburgChannelKind.Portal, false, false, false, true)]
    [InlineData(NetzeDuisburgChannelKind.Portal, false, true, true, true)]
    [InlineData(NetzeDuisburgChannelKind.Portal, true, false, false, false)]
    [InlineData(NetzeDuisburgChannelKind.Portal, true, true, false, false)]
    [InlineData(NetzeDuisburgChannelKind.Portal, true, false, true, false)]
    [InlineData(NetzeDuisburgChannelKind.Portal, true, true, true, true)]
    public void PortalCredentialsPresent_matrix(
        NetzeDuisburgChannelKind channel, bool clickPathRecorded, bool hasUser, bool hasPassword, bool expected)
    {
        var options = new NetzeDuisburgOptions
        {
            Channel = channel,
            PortalUser = hasUser ? "benutzer" : "",
            PortalPassword = hasPassword ? "geheim" : "",
        };

        Assert.Equal(expected, DI.PortalCredentialsPresent(options, clickPathRecorded));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void PortalCredentialsPresent_treats_blank_values_as_missing(string blank)
    {
        var options = new NetzeDuisburgOptions { Channel = NetzeDuisburgChannelKind.Portal, PortalUser = blank, PortalPassword = "x" };

        Assert.False(DI.PortalCredentialsPresent(options, clickPathRecorded: true));
    }

    // ---- Adapter ----

    [Fact]
    public async Task Netzanmeldung_package_carries_the_data_card()
    {
        var card = NetzeDuisburgFixtures.Card();

        var package = await NetzeDuisburgFixtures.Adapter()
            .PrepareAsync(SubmissionKind.Netzanmeldung, NetzeDuisburgFixtures.Process(card), default);

        Assert.NotNull(package.DataCard);
        Assert.Equal(card.Anlagenadresse, package.DataCard!.Anlagenadresse);
        Assert.Equal(card.Hauptzaehlernummer, package.DataCard.Hauptzaehlernummer);
    }
}
