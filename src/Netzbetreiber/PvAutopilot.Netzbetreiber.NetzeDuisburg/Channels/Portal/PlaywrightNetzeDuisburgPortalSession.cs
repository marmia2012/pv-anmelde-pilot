using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Submission;

namespace PvAutopilot.Netzbetreiber.NetzeDuisburg.Channels;

/// <summary>Startet je Lauf einen eigenen headless Chromium (Playwright) für das Portal Netze Duisburg.</summary>
public sealed class PlaywrightNetzeDuisburgPortalSessionFactory(
    IOptions<NetzeDuisburgOptions> options,
    TimeProvider time,
    ILogger<PlaywrightNetzeDuisburgPortalSession> logger) : INetzeDuisburgPortalSessionFactory
{
    public async Task<INetzeDuisburgPortalSession> OpenAsync(string runId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var playwright = await Playwright.CreateAsync();
        try
        {
            var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
            var context = await browser.NewContextAsync(new BrowserNewContextOptions { Locale = "de-DE", TimezoneId = "Europe/Berlin" });
            var page = await context.NewPageAsync();
            return new PlaywrightNetzeDuisburgPortalSession(playwright, browser, page, options.Value, runId, time, logger);
        }
        catch
        {
            playwright.Dispose();
            throw;
        }
    }
}

/// <summary>
/// Klickstrecke im PV-Anmeldeportal Netze Duisburg (SAP UI5) mit den Selektoren aus <see cref="NetzeDuisburgSelectors"/>.
/// TEMPORÄR ohne aufgenommene Klickstrecke: wird erst erreicht, wenn <see cref="NetzeDuisburgSelectors.IsComplete"/> gilt.
/// Werte aus der Datenkarte und Zugangsdaten werden nie geloggt.
/// </summary>
public sealed class PlaywrightNetzeDuisburgPortalSession : NetzeDuisburgPortalSession
{
    private static readonly TimeSpan SubmitButtonTimeout = TimeSpan.FromSeconds(15);

    private readonly IPlaywright _playwright;
    private readonly IBrowser _browser;
    private readonly IPage _page;
    private readonly NetzeDuisburgOptions _options;
    private readonly string _runId;
    private readonly TimeProvider _time;
    private readonly ILogger<PlaywrightNetzeDuisburgPortalSession> _logger;

    internal PlaywrightNetzeDuisburgPortalSession(
        IPlaywright playwright, IBrowser browser, IPage page, NetzeDuisburgOptions options, string runId,
        TimeProvider time, ILogger<PlaywrightNetzeDuisburgPortalSession> logger)
    {
        _playwright = playwright;
        _browser = browser;
        _page = page;
        _options = options;
        _runId = runId;
        _time = time;
        _logger = logger;
    }

    public override bool SupportsDraft => NetzeDuisburgSelectors.SupportsDraft;

    public override async Task LoginAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await _page.GotoAsync(_options.PortalUrl.ToString());
        await _page.Locator(NetzeDuisburgSelectors.Login.User).FillAsync(_options.PortalUser);
        await _page.Locator(NetzeDuisburgSelectors.Login.Password).FillAsync(_options.PortalPassword);
        await _page.Locator(NetzeDuisburgSelectors.Login.Submit).ClickAsync();
        await _page.Locator(NetzeDuisburgSelectors.Login.LoggedIn).WaitForAsync();
        _logger.LogDebug("Portal Netze Duisburg: angemeldet ({RunId})", _runId);
    }

    public override async Task CreateApplicationAsync(SubmissionKind kind, CancellationToken ct)
    {
        if (kind != SubmissionKind.Netzanmeldung)
            throw new NotSupportedException($"Portal Netze Duisburg: {kind} ist nicht umgesetzt (nur Netzanmeldung).");
        ct.ThrowIfCancellationRequested();
        await _page.Locator(NetzeDuisburgSelectors.Antrag.Neu).ClickAsync();
        await _page.Locator(NetzeDuisburgSelectors.Antrag.Netzanmeldung).ClickAsync();
    }

    public override Task FillPagesAsync(NabDataCard card, CancellationToken ct) =>
        // aus codegen-Skript: Seite für Seite Felder aus der Datenkarte füllen (NetzeDuisburgSelectors.Seiten),
        // dazwischen NetzeDuisburgSelectors.Antrag.Weiter. Zuordnung in docs/konzept/netze-duisburg-adapter.md.
        throw new NotImplementedException("Portal Netze Duisburg: Feldzuordnung der Portalseiten ist noch nicht aufgenommen.");

    public override async Task UploadAsync(PortalUpload upload, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await _page.Locator(NetzeDuisburgSelectors.UploadFor(upload.Kind)).SetInputFilesAsync(new FilePayload
        {
            Name = upload.FileName,
            MimeType = upload.ContentType,
            Buffer = upload.Content,
        });
    }

    public override async Task<string?> SaveDraftAsync(CancellationToken ct)
    {
        if (!SupportsDraft)
            return null;
        ct.ThrowIfCancellationRequested();
        await _page.Locator(NetzeDuisburgSelectors.Entwurf.Speichern).ClickAsync();
        if (string.IsNullOrWhiteSpace(NetzeDuisburgSelectors.Entwurf.Nummer))
            return null;
        var nummer = await _page.Locator(NetzeDuisburgSelectors.Entwurf.Nummer).InnerTextAsync();
        return string.IsNullOrWhiteSpace(nummer) ? null : nummer.Trim();
    }

    protected override async Task<string> SubmitCoreAsync(CancellationToken ct)
    {
        var button = _page.Locator(NetzeDuisburgSelectors.Absenden.Button);
        try
        {
            ct.ThrowIfCancellationRequested();
            await button.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = (float)SubmitButtonTimeout.TotalMilliseconds,
            });
        }
        catch (Exception ex) when (ex is PlaywrightException or OperationCanceledException)
        {
            // Die Schaltfläche wurde nicht geklickt – sicher nichts angekommen.
            // Ohne innere Exception: Playwright-Meldungen können Seiteninhalte (personenbezogene Daten) enthalten.
            throw new SubmissionNotSentException($"Portal Netze Duisburg: Absenden-Schaltfläche nicht gefunden ({ex.GetType().Name}).");
        }

        // Ab hier ist der Versand unklar, wenn etwas schiefgeht.
        await button.ClickAsync();
        var nummer = await _page.Locator(NetzeDuisburgSelectors.Absenden.Vorgangsnummer).InnerTextAsync();
        if (string.IsNullOrWhiteSpace(nummer))
            throw new InvalidOperationException("Portal Netze Duisburg: keine Vorgangsnummer nach dem Absenden.");
        return nummer.Trim();
    }

    public override async Task<string?> CaptureScreenshotAsync(string label, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.ScreenshotDirectory))
            return null;
        Directory.CreateDirectory(_options.ScreenshotDirectory);
        var id = $"{_time.GetUtcNow():yyyyMMdd-HHmmss}-{_runId}-{label}.png";
        await _page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(_options.ScreenshotDirectory, id),
            FullPage = true,
        });
        return id;
    }

    public override async ValueTask DisposeAsync()
    {
        try
        {
            await _browser.CloseAsync();
        }
        finally
        {
            _playwright.Dispose();
        }
    }
}
