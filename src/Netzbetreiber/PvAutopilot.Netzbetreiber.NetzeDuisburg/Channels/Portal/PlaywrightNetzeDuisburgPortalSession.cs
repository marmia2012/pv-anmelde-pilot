using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;
using PvAutopilot.Core.Submission;
using S = PvAutopilot.Netzbetreiber.NetzeDuisburg.Channels.NetzeDuisburgSelectors;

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
            var context = await browser.NewContextAsync(new BrowserNewContextOptions
            {
                Locale = "de-DE",
                TimezoneId = "Europe/Berlin",
                ViewportSize = new ViewportSize { Width = 1280, Height = 900 }, // wie in der Aufzeichnung
            });
            var page = await context.NewPageAsync();
            page.SetDefaultTimeout((float)S.ActionTimeout.TotalMilliseconds);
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
/// Klickstrecke im PV-Anmeldeportal Netze Duisburg (SAP UI5) mit den Selektoren aus <see cref="NetzeDuisburgSelectors"/>,
/// umgesetzt nach Martins codegen-Aufzeichnung (08.12.2026). Werte aus der Datenkarte und Zugangsdaten werden nie geloggt;
/// im Log stehen nur Feldnamen und die Lauf-ID. „Antrag auf Zählermontage“ wird nie angeklickt.
/// </summary>
public sealed class PlaywrightNetzeDuisburgPortalSession : NetzeDuisburgPortalSession
{
    private readonly IPlaywright _playwright;
    private readonly IBrowser _browser;
    private readonly IPage _page;
    private readonly NetzeDuisburgOptions _options;
    private readonly string _runId;
    private readonly TimeProvider _time;
    private readonly ILogger<PlaywrightNetzeDuisburgPortalSession> _logger;

    /// <summary>Die letzte Seite (nach der Upload-Seite) ist erreicht – „Weiter“ nicht doppelt klicken.</summary>
    private bool _onLastPage;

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

    public override bool SupportsDraft => S.SupportsDraft;

    public override async Task LoginAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await _page.GotoAsync(_options.PortalUrl.ToString());
        await S.Login.User.Resolve(_page).FillAsync(_options.PortalUser);
        await S.Login.Password.Resolve(_page).FillAsync(_options.PortalPassword);
        await S.Login.Submit.Resolve(_page).ClickAsync();
        await S.Login.LoggedIn.Resolve(_page).WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
        _logger.LogDebug("Portal Netze Duisburg: angemeldet ({RunId})", _runId);
    }

    public override async Task CreateApplicationAsync(SubmissionKind kind, CancellationToken ct)
    {
        if (kind != SubmissionKind.Netzanmeldung)
            throw new NotSupportedException($"Portal Netze Duisburg: {kind} ist nicht umgesetzt (nur Netzanmeldung).");
        ct.ThrowIfCancellationRequested();
        await S.Antrag.Netzanmeldung.Resolve(_page).ClickAsync();
        await NextPageAsync(S.Anlage.AdresseManuell, WaitForSelectorState.Visible, ct);
    }

    public override async Task FillPagesAsync(PortalApplication application, CancellationToken ct)
    {
        // 1. Seite Anlage
        ct.ThrowIfCancellationRequested();
        var anlage = application.Anlage;
        await S.Anlage.AdresseManuell.Resolve(_page).ClickAsync();
        await FillTextAsync(S.Anlage.Zaehlernummer.Resolve(_page), anlage.Zaehlernummer, "Anlage.Zaehlernummer");
        await FillAddressAsync(_page.Locator(":root"), anlage.Adresse, "Anlage", ct);
        await SelectOptionAsync(S.Anlage.Einspeisung.Resolve(_page), anlage.Einspeisung, "Anlage.Einspeisung");
        await FillTextAsync(S.Anlage.Erzeugungsleistung.Resolve(_page), anlage.Erzeugungsleistung, "Anlage.Erzeugungsleistung");
        await SelectOptionAsync(S.Anlage.Messkonzept.Resolve(_page), anlage.Messkonzept, "Anlage.Messkonzept");
        if (S.Anlage.Kommentar.IsSet && !string.IsNullOrWhiteSpace(anlage.Kommentar))
            await FillTextAsync(S.Anlage.Kommentar.Resolve(_page), anlage.Kommentar, "Anlage.Kommentar");
        await PageScreenshotAsync(1, "anlage");
        await NextPageAsync(S.Personen.AnschlussnehmerTabelle, WaitForSelectorState.Visible, ct);

        // 2. Personen-Dialoge: Bearbeiten → Felder → Übernehmen
        await EditPersonAsync(S.Personen.AnschlussnehmerTabelle, application.Anschlussnehmer, null, "Anschlussnehmer", ct);
        await EditPersonAsync(S.Personen.AnlagenbetreiberTabelle, application.Anlagenbetreiber, null, "Anlagenbetreiber", ct);
        await EditPersonAsync(S.Personen.ErrichterTabelle, application.Errichter.Ansprechpartner, application.Errichter, "Errichter", ct);
        await PageScreenshotAsync(2, "personen");

        // 3. Zur Upload-Seite (Datei-Inputs sind in UI5 oft unsichtbar → nur im DOM erwarten)
        await NextPageAsync(S.Upload.Bereich, WaitForSelectorState.Attached, ct);
        await PageScreenshotAsync(3, "upload");
        _logger.LogDebug("Portal Netze Duisburg: Seiten ausgefüllt ({RunId})", _runId);
    }

    /// <summary>
    /// Screenshot der Portalseite <paramref name="number"/> nach dem Ausfüllen (nur mit <c>ScreenshotDirectory</c>); der Dateiname
    /// enthält Lauf-ID und Seitennummer. Best effort: ein Fehler stoppt den Antrag nicht.
    /// </summary>
    private async Task PageScreenshotAsync(int number, string name)
    {
        try
        {
            var id = await CaptureScreenshotAsync($"seite-{number}-{name}", CancellationToken.None);
            if (id is not null)
                _logger.LogDebug("Portal Netze Duisburg: Screenshot {ScreenshotId} (Seite {Seite})", id, number);
        }
        catch (Exception ex) when (ex is PlaywrightException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Portal Netze Duisburg: Screenshot Seite {Seite} fehlgeschlagen ({ExceptionType})", number, ex.GetType().Name);
        }
    }

    public override bool CanUpload(PortalUpload upload) => S.UploadFor(upload.Form, upload.Kind).IsSet;

    public override async Task UploadAsync(PortalUpload upload, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var row = S.UploadFor(upload.Form, upload.Kind);
        if (!row.IsSet)
            throw new InvalidOperationException(
                $"Portal Netze Duisburg: keine Portalzeile für {upload.Form?.ToString() ?? "-"}/{upload.Kind?.ToString() ?? "-"}.");
        var input = row.Resolve(_page);
        if (await input.CountAsync() != 1)
            throw new InvalidOperationException(
                $"Portal Netze Duisburg: Upload-Zeile für {upload.Form?.ToString() ?? "-"}/{upload.Kind?.ToString() ?? "-"} nicht eindeutig.");
        await input.SetInputFilesAsync(new FilePayload
        {
            Name = upload.FileName,
            MimeType = upload.ContentType,
            Buffer = upload.Content,
        });
        await WaitForIdleAsync();
    }

    public override async Task<string?> SaveDraftAsync(CancellationToken ct)
    {
        if (!SupportsDraft)
            return null;
        await GoToLastPageAsync(ct);
        ct.ThrowIfCancellationRequested();
        var speichern = S.Entwurf.Speichern.Resolve(_page);
        await speichern.ClickAsync();
        // Nachbedingung: Der Antrag ist geschlossen (Speichern-Button weg). Sonst Exception → technischer Fehler im Flow.
        await speichern.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Hidden });
        await WaitForIdleAsync();
        if (!S.Entwurf.Nummer.IsSet)
            return null; // Entwurfsnummer nicht aufgenommen (Nachaufnahme)
        var nummer = await S.Entwurf.Nummer.Resolve(_page).InnerTextAsync();
        return string.IsNullOrWhiteSpace(nummer) ? null : nummer.Trim();
    }

    protected override async Task<string> SubmitCoreAsync(CancellationToken ct)
    {
        ILocator button;
        try
        {
            if (!S.Absenden.Button.IsSet || !S.Absenden.Vorgangsnummer.IsSet)
                throw new InvalidOperationException("Absenden-Selektoren nicht aufgenommen.");
            await GoToLastPageAsync(ct);
            ct.ThrowIfCancellationRequested();
            button = S.Absenden.Button.Resolve(_page);
            await button.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = (float)S.SubmitButtonTimeout.TotalMilliseconds,
            });
        }
        catch (Exception ex) when (IsSafelyNotClicked(ex))
        {
            // Die Schaltfläche wurde nicht geklickt – sicher nichts angekommen.
            // Ohne innere Exception: Playwright-Meldungen können Seiteninhalte (personenbezogene Daten) enthalten.
            throw new SubmissionNotSentException($"Portal Netze Duisburg: Absenden-Schaltfläche nicht gefunden ({ex.GetType().Name}).");
        }

        // Ab hier ist der Versand unklar, wenn etwas schiefgeht.
        await button.ClickAsync();
        var nummer = await S.Absenden.Vorgangsnummer.Resolve(_page).InnerTextAsync();
        if (string.IsNullOrWhiteSpace(nummer))
            throw new InvalidOperationException("Portal Netze Duisburg: keine Vorgangsnummer nach dem Absenden.");
        return nummer.Trim();
    }

    /// <summary>
    /// Fehler vor dem Absenden-Klick, bei denen sicher nicht geklickt wurde: Playwright-Fehler, Zeitüberschreitung
    /// (Playwright .NET wirft <see cref="TimeoutException"/>), Abbruch, fehlende Selektoren. Alles andere bleibt „unklar“.
    /// </summary>
    internal static bool IsSafelyNotClicked(Exception ex) =>
        ex is PlaywrightException or TimeoutException or OperationCanceledException or InvalidOperationException;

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

    // ---- Bausteine ----

    /// <summary>Öffnet den Dialog der Tabelle, füllt die Person (beim Errichter zusätzlich Firma/Rechtsform) und übernimmt.</summary>
    private async Task EditPersonAsync(
        PortalLocator table, PortalPerson person, PortalErrichter? errichter, string section, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await table.Resolve(_page).GetByTitle(S.Personen.BearbeitenTitel).ClickAsync();
        // Eindeutig: sichtbarer Dialog mit „Übernehmen“, bei mehreren der oberste.
        var dialog = S.Personen.Dialog.Resolve(_page)
            .Filter(new LocatorFilterOptions { Has = S.Personen.Uebernehmen.Resolve(_page) })
            .Last;
        await dialog.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

        if (errichter is not null)
        {
            await FillTextAsync(S.Personen.Firma.Resolve(dialog), errichter.Firma, "Errichter.Firma");
            await SelectOptionAsync(S.Personen.Rechtsform.Resolve(dialog), errichter.Rechtsform, "Errichter.Rechtsform");
        }
        await SelectOptionAsync(S.Personen.Anrede.Resolve(dialog), person.Anrede, $"{section}.Anrede");
        await FillTextAsync(S.Personen.Vorname.Resolve(dialog), person.Vorname, $"{section}.Vorname");
        await FillTextAsync(S.Personen.Nachname.Resolve(dialog), person.Nachname, $"{section}.Nachname");
        await FillTextAsync(S.Personen.Telefon.Resolve(dialog), person.Telefon, $"{section}.Telefon");
        await FillTextAsync(S.Personen.Email.Resolve(dialog), person.Email, $"{section}.Email");
        await FillAddressAsync(dialog, person.Adresse, section, ct);

        await S.Personen.Uebernehmen.Resolve(dialog).ClickAsync();
        await dialog.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Hidden });
        await WaitForIdleAsync();
    }

    /// <summary>
    /// PLZ in „PLZ / Ort“, Tab (das Portal lädt den Ort nach), auf das Straßenfeld warten, Straße, Tab, Hausnummer in das
    /// fokussierte Feld (die Hausnummer hat nur eine generierte ID).
    /// </summary>
    private async Task FillAddressAsync(ILocator scope, PortalAddress address, string section, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var plz = S.Adresse.PlzOrt.Resolve(scope);
        await FillTextAsync(plz, address.Plz, $"{section}.Plz");
        await plz.PressAsync("Tab");
        await WaitForIdleAsync();

        var strasse = S.Adresse.Strasse.Resolve(scope);
        await strasse.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
        await FillTextAsync(strasse, address.Strasse, $"{section}.Strasse");
        await strasse.PressAsync("Tab");

        if (string.IsNullOrWhiteSpace(address.Hausnummer))
        {
            _logger.LogDebug("Portalfeld {Feld} leer, übersprungen ({RunId})", $"{section}.Hausnummer", _runId);
            return;
        }

        // Nach Tab muss genau ein Eingabefeld im Scope fokussiert sein – und nicht mehr die Straße.
        var name = $"{section}.Hausnummer";
        var focused = scope.Locator("input:focus");
        if (await focused.CountAsync() != 1)
            throw new InvalidOperationException($"Portal Netze Duisburg: Feld {name} nicht fokussiert.");
        var id = await focused.GetAttributeAsync("id") ?? string.Empty;
        if (id.EndsWith("--streetInput-inner", StringComparison.Ordinal))
            throw new InvalidOperationException($"Portal Netze Duisburg: Feld {name} nicht erreicht (Fokus auf der Straße).");
        await focused.FillAsync(address.Hausnummer);
        if (!string.Equals(await focused.InputValueAsync(), address.Hausnummer, StringComparison.Ordinal))
            throw new InvalidOperationException($"Portal Netze Duisburg: Feld {name} nicht übernommen.");
    }

    private async Task FillTextAsync(ILocator field, string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            _logger.LogDebug("Portalfeld {Feld} leer, übersprungen ({RunId})", name, _runId);
            return;
        }
        await field.FillAsync(value);
    }

    /// <summary>Combobox öffnen und Option per Rolle <c>Option</c> wählen (Liste liegt außerhalb des Dialogs).</summary>
    private async Task SelectOptionAsync(ILocator combobox, string option, string name)
    {
        if (string.IsNullOrWhiteSpace(option))
        {
            _logger.LogDebug("Portalauswahl {Feld} ohne Optionstext, übersprungen ({RunId})", name, _runId);
            return;
        }
        await combobox.ClickAsync();
        await _page.GetByRole(AriaRole.Option, new PageGetByRoleOptions { Name = option, Exact = true }).ClickAsync();
    }

    /// <summary>„Weiter“, dann warten, bis UI5 fertig ist und ein Element der Zielseite da ist.</summary>
    private async Task NextPageAsync(PortalLocator target, WaitForSelectorState state, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await S.Antrag.Weiter.Resolve(_page).ClickAsync();
        await WaitForIdleAsync();
        await target.Resolve(_page).First.WaitForAsync(new LocatorWaitForOptions { State = state });
    }

    /// <summary>
    /// Von der Upload-Seite auf die letzte Seite (Entwurf/Absenden; Ziel: „Speichern &amp; beenden“). „Antrag auf
    /// Zählermontage“ bleibt unberührt. Erst nach Erfolg gilt die letzte Seite als erreicht.
    /// </summary>
    private async Task GoToLastPageAsync(CancellationToken ct)
    {
        if (_onLastPage)
            return;
        await NextPageAsync(S.Entwurf.Speichern, WaitForSelectorState.Visible, ct);
        _onLastPage = true;
    }

    /// <summary>
    /// Wartet, bis kein UI5-Busy-Indikator sichtbar ist (<see cref="NetzeDuisburgSelectors.BusyIndicators"/>) und – falls
    /// vorhanden – <c>sap.ui.getCore().getUIDirty()</c> <c>false</c> liefert. „networkidle“ greift in der SPA nicht.
    /// Zeitüberschreitung ist kein Fehler (Debug-Log); der nächste Schritt wartet ohnehin auf sein Element.
    /// </summary>
    private async Task WaitForIdleAsync()
    {
        const string script = """
            selector => {
              const visible = el => !!(el.offsetWidth || el.offsetHeight || el.getClientRects().length);
              if (Array.from(document.querySelectorAll(selector)).some(visible)) return false;
              try {
                if (typeof sap !== 'undefined' && sap.ui && typeof sap.ui.getCore === 'function') {
                  const core = sap.ui.getCore();
                  if (core && typeof core.getUIDirty === 'function' && core.getUIDirty()) return false;
                }
              } catch (e) { }
              return true;
            }
            """;
        try
        {
            await _page.WaitForFunctionAsync(script, S.BusyIndicators,
                new PageWaitForFunctionOptions { Timeout = (float)S.BusyTimeout.TotalMilliseconds });
        }
        catch (TimeoutException)
        {
            _logger.LogDebug("Portal Netze Duisburg: UI5 innerhalb des Timeouts nicht fertig ({RunId})", _runId);
        }
    }
}
