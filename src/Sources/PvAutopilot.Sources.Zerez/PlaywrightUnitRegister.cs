using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;
using PvAutopilot.Core.Registry;

namespace PvAutopilot.Sources.Zerez;

/// <summary>
/// Liest eine Einheit aus dem öffentlichen ZEREZ-Register (www.zerez.net) per Browser-Automatisierung: Suche nach dem Einheiten-Code →
/// Detailseite <c>/units/&lt;guid&gt;</c> → Werte. Nur lesend, ohne Login, ohne Formulare außer der Suche. Die Selektoren stehen in
/// <see cref="ZerezSelectors"/> (bis zur codegen-Aufnahme Platzhalter): Sind sie nicht aufgenommen, ist der Leser nicht aktiv und fragt
/// das Register nie ab. Im Log stehen nur die ZEREZ-ID und die Anzahl gelesener Werte, nie Seiteninhalte.
/// </summary>
public sealed class PlaywrightUnitRegister(IOptions<ZerezOptions> options, ILogger<PlaywrightUnitRegister> logger) : IUnitRegister
{
    /// <summary>In Tests überschreibbar; Standard: Selektoren vollständig aufgenommen.</summary>
    internal bool Recorded { get; init; } = ZerezSelectors.IsRecorded;

    public bool IsActive => Recorded;

    /// <summary>Gelesener Einheiten-Code = gesuchte ID (getrimmt, Groß-/Kleinschreibung egal); ohne gelesenen Code kein Treffer.</summary>
    internal static bool IsExactMatch(string zerezId, string? readUnitCode) =>
        !string.IsNullOrWhiteSpace(readUnitCode)
        && string.Equals(readUnitCode.Trim(), zerezId.Trim(), StringComparison.OrdinalIgnoreCase);

    public async Task<RegisteredUnit?> FindAsync(string zerezId, CancellationToken ct)
    {
        if (!Recorded)
            return null;
        ct.ThrowIfCancellationRequested();

        var timeout = (float)TimeSpan.FromSeconds(options.Value.TimeoutSeconds).TotalMilliseconds;
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
        var page = await browser.NewPageAsync(new BrowserNewPageOptions { Locale = "de-DE" });
        page.SetDefaultTimeout(timeout);
        // Playwright kennt kein CancellationToken: bei Abbruch die Seite schließen, damit laufende Aufrufe sofort enden.
        await using var cancel = ct.Register(() => _ = page.CloseAsync());

        await page.GotoAsync(options.Value.BaseUrl.ToString());
        ct.ThrowIfCancellationRequested();
        await ZerezSelectors.Suche.Eingabe.Resolve(page).FillAsync(zerezId);
        await ZerezSelectors.Suche.Absenden.Resolve(page).ClickAsync();
        ct.ThrowIfCancellationRequested();

        // Treffer mit genau diesem Code; ohne Treffer ist die Einheit nicht im Register (kein technischer Fehler).
        var treffer = ZerezSelectors.Suche.Treffer.Resolve(page).Filter(new LocatorFilterOptions { HasText = zerezId });
        var warten = ZerezSelectors.Suche.KeineTreffer.IsSet ? treffer.Or(ZerezSelectors.Suche.KeineTreffer.Resolve(page)) : treffer;
        try
        {
            await warten.First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
        }
        catch (TimeoutException)
        {
            return null;
        }
        if (await treffer.CountAsync() == 0)
            return null;

        ct.ThrowIfCancellationRequested();
        await treffer.First.ClickAsync();
        await ZerezSelectors.Detail.Container.Resolve(page).First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

        var values = new Dictionary<ZerezDetailField, string?>();
        foreach (var (field, locator) in ZerezSelectors.Detail.Felder)
        {
            var element = locator.Resolve(page).First;
            values[field] = await element.CountAsync() == 0 ? null : await element.InnerTextAsync();
        }
        var certificates = new List<string>();
        if (ZerezSelectors.Detail.Zertifikate.IsSet)
        {
            var rows = ZerezSelectors.Detail.Zertifikate.Resolve(page);
            for (var i = 0; i < await rows.CountAsync(); i++)
                certificates.Add(await rows.Nth(i).InnerTextAsync());
        }

        ct.ThrowIfCancellationRequested();

        // Die Suche trifft per Teilstring: nur die Einheit mit genau diesem Code gilt (sonst kein Treffer, nie die „ähnliche“).
        if (!IsExactMatch(zerezId, values.GetValueOrDefault(ZerezDetailField.UnitCode)))
        {
            logger.LogInformation("ZEREZ-Treffer für {ZerezId} hat einen anderen Einheiten-Code: kein Treffer", zerezId);
            return null;
        }

        var unit = ZerezUnitParser.Parse(zerezId, new ZerezPageData(values, certificates));
        logger.LogInformation("ZEREZ-Einheit {ZerezId} gelesen: {WertAnzahl} Werte, {ZertifikatAnzahl} Zertifikate",
            zerezId, values.Values.Count(v => !string.IsNullOrWhiteSpace(v)), unit.Zertifikate.Count);
        return unit;
    }
}
