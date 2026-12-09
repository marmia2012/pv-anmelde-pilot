using Microsoft.Playwright;

namespace PvAutopilot.Sources.Zerez;

/// <summary>
/// Ein Element im Register: Rolle + Name, Text oder CSS. <see cref="None"/> = noch nicht aufgenommen (Platzhalter bis zur
/// codegen-Aufzeichnung).
/// </summary>
internal sealed record ZerezLocator
{
    private ZerezLocator() { }

    public AriaRole? Role { get; private init; }
    public string? Name { get; private init; }
    public string? Text { get; private init; }
    public string? Css { get; private init; }

    public static ZerezLocator None { get; } = new();

    public static ZerezLocator ByRole(AriaRole role, string? name = null) => new() { Role = role, Name = name };

    public static ZerezLocator ByText(string text) => new() { Text = text };

    public static ZerezLocator ByCss(string css) => new() { Css = css };

    public bool IsSet => Role is not null || !string.IsNullOrWhiteSpace(Text) || !string.IsNullOrWhiteSpace(Css);

    public ILocator Resolve(IPage page)
    {
        if (!IsSet)
            throw new InvalidOperationException("ZEREZ: Selektor noch nicht aufgenommen.");
        if (Role is { } role)
            return page.GetByRole(role, Name is null ? null : new PageGetByRoleOptions { Name = Name });
        if (!string.IsNullOrWhiteSpace(Text))
            return page.GetByText(Text);
        return page.Locator(Css!);
    }
}

/// <summary>Felder der Detailseite einer Einheit (Namen wie in der App).</summary>
internal enum ZerezDetailField
{
    UnitCode,
    ModelName,
    ModelNumber,
    Manufacturer,
    RatedActivePower,
    RatedApparentPower,
    MaxActivePower,
    MaxApparentPower,
    RatedVoltage,
    RatedCurrent,
    ShortCircuitPeakCurrent,
    InitialShortCircuitAlternatingCurrent,
}

/// <summary>
/// Alle Selektoren des öffentlichen ZEREZ-Registers (www.zerez.net, SPA) an einer Stelle.
/// <para>
/// <b>Platzhalter:</b> Martin zeichnet die Suche und die Detailseite mit <c>playwright codegen https://www.zerez.net</c> auf und trägt
/// die Selektoren hier ein. Solange etwas fehlt (<see cref="IsRecorded"/> = <c>false</c>), ist der Leser nicht aktiv: Er fragt das
/// Register nicht ab (Warnung beim Start), die Datenkarte nimmt Katalog und KI-Datenblatt.
/// </para>
/// </summary>
internal static class ZerezSelectors
{
    /// <summary>Suche nach dem Einheiten-Code.</summary>
    public static class Suche
    {
        public static readonly ZerezLocator Eingabe = ZerezLocator.None; // Nachaufnahme
        public static readonly ZerezLocator Absenden = ZerezLocator.None; // Nachaufnahme

        /// <summary>Link/Zeile eines Treffers; die Detailseite öffnet sich mit Klick (URL <c>/units/&lt;guid&gt;</c>).</summary>
        public static readonly ZerezLocator Treffer = ZerezLocator.None; // Nachaufnahme

        /// <summary>Optional: Anzeige „keine Treffer“; beschleunigt „nicht gefunden“ (sonst Zeitüberschreitung).</summary>
        public static readonly ZerezLocator KeineTreffer = ZerezLocator.None;
    }

    public static class Detail
    {
        /// <summary>Nur auf der geladenen Detailseite sichtbar.</summary>
        public static readonly ZerezLocator Container = ZerezLocator.None; // Nachaufnahme

        /// <summary>Wert je Feld; jede Zeile enthält Bezeichnung und Wert (der Leser liest den Text des Elements).</summary>
        public static readonly IReadOnlyDictionary<ZerezDetailField, ZerezLocator> Felder =
            Enum.GetValues<ZerezDetailField>().ToDictionary(f => f, _ => ZerezLocator.None); // Nachaufnahme

        /// <summary>Zeilen der Zertifikate (Nummer, Gültigkeit); optional.</summary>
        public static readonly ZerezLocator Zertifikate = ZerezLocator.None;
    }

    /// <summary>Alles aufgenommen, was der Leser braucht? (Zertifikate und „keine Treffer“ sind optional.)</summary>
    public static bool IsRecorded =>
        Suche.Eingabe.IsSet && Suche.Absenden.IsSet && Suche.Treffer.IsSet
        && Detail.Container.IsSet && Detail.Felder.Values.All(l => l.IsSet);
}
