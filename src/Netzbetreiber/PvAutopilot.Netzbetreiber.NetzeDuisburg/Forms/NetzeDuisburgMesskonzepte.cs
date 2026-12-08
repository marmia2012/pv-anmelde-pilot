namespace PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms;

/// <summary>
/// Netzbetreiberneutrale Messkonzepte der Datenkarte (Schreibweise wie im Reonic-Adapter,
/// <c>NetzanmeldungChecklist.Messkonzepte</c>) → Nummer im Netze-Duisburg-Katalog „Messkonzepte 2026“.
/// Gemeinsam genutzt von Formularen (E.2-Bemerkung, Zählerantrag) und Portal (Combobox „Messkonzept“).
/// </summary>
internal static class NetzeDuisburgMesskonzepte
{
    public const string Mk1 = "MK 1";
    public const string Mk2 = "MK 2";
    public const string Mk3 = "MK 3";
    public const string Mk8 = "MK 8";

    /// <summary>Freitext-Messkonzept der Datenkarte; die Beschreibung steht in <c>MesskonzeptBemerkung</c>.</summary>
    public const string Sonstiges = "Sonstiges (siehe Bemerkung)";

    private static readonly Dictionary<string, string> Katalog = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Volleinspeisung – Erzeugungszähler"] = Mk1,
        ["Überschusseinspeisung – Zweirichtungszähler"] = Mk2,
        ["Kaskade – Zweirichtungs- + Erzeugungszähler"] = Mk3,
        ["Überschuss + separater Zähler steuerbare Verbrauchseinrichtung (§ 14a)"] = Mk8,
    };

    /// <summary>Alle Katalognummern, die aus der Datenkarte entstehen können.</summary>
    public static IReadOnlyCollection<string> Nummern { get; } = Katalog.Values.Distinct().ToList();

    /// <summary>Katalognummer (z. B. „MK 2“), <c>null</c> bei leer, „Sonstiges“ oder unbekannt.</summary>
    public static string? Nummer(string? messkonzept) =>
        messkonzept is { } m && Katalog.TryGetValue(m.Trim(), out var nummer) ? nummer : null;

    public static bool IsSonstiges(string messkonzept) =>
        string.Equals(messkonzept.Trim(), Sonstiges, StringComparison.OrdinalIgnoreCase);
}
