using PvAutopilot.Core.DataCard;

namespace PvAutopilot.Sources.Reonic.Checklist;

/// <summary>
/// Reonic-Checkliste „Beratung“ (Segment „Netzanmeldung – Zähler und Messkonzept“, Termin 5 vom 09.12.2026): Komponenten kommen aus der
/// unterschriebenen Variante + Katalog, die Hauptzählernummer aus dem Projektfeld. Aus der Checkliste kommen die Vor-Ort-Angaben:
/// Bestandszähler 1–4 mit Nutzung und Schicksal, weitere Zähler (Freitext), Kaskade, Neuerrichtung/Erweiterung, Messkonzept, Fotos.
/// Zugeordnet wird über den Titel der Items (Fallback, wenn die Beschreibung keinen <c>[key: …]</c> trägt); Titel und Schlüssel stehen
/// nur hier.
/// </summary>
public static class NetzanmeldungChecklist
{
    public const int MaxZaehler = 4;

    public static class Keys
    {
        public const string FotoHauptzaehler = "na.foto.hauptzaehler";
        public const string FotoZaehlerschrank = "na.foto.zaehlerschrank";
        public const string FotoHak = "na.foto.hak";
        public const string Kaskade = "na.kaskade";
        public const string KaskadeWaermepumpeZaehlernummer = "na.kaskade.zaehlernummer";

        /// <summary>„Wie viele Netzbetreiberzähler sind aktuell vorhanden?“ – soll in Reonic entfallen und wird nie verlangt.</summary>
        public const string ZaehlerAnzahl = "na.zaehler.anzahl";

        public const string WeitereZaehler = "na.zaehler.weitere";
        public const string WeitereZaehlerText = "na.zaehler.weitere.text";
        public const string AnlageArt = "na.anlage.art";
        public const string Messkonzept = "na.messkonzept";
        public const string MesskonzeptBemerkung = "na.messkonzept.bemerkung";
        public const string Schaltplan = "na.schaltplan";

        public static string ZaehlerNummer(int n) => $"na.zaehler{n}.nummer";

        /// <summary>„Was versorgt er derzeit?“</summary>
        public static string ZaehlerVerbrauchsstelle(int n) => $"na.zaehler{n}.verbrauchsstelle";

        /// <summary>„Genaue Bezeichnung“</summary>
        public static string ZaehlerVerbrauchsstelleText(int n) => $"na.zaehler{n}.verbrauchsstelle.text";

        /// <summary>„Was passiert mit dem bisherigen Zähler?“</summary>
        public static string ZaehlerAktion(int n) => $"na.zaehler{n}.aktion";

        /// <summary>„Gibt es einen zweiten/dritten/vierten Netzbetreiberzähler?“ (n = 2–4); steuert nur die Sichtbarkeit in Reonic.</summary>
        public static string ZaehlerVorhanden(int n) => $"na.zaehler{n}.vorhanden";
    }

    /// <summary>Titel der Items → Schlüssel. Verglichen wird normalisiert (siehe <see cref="ChecklistText.Normalize"/>).</summary>
    public static readonly IReadOnlyDictionary<string, string> TitleFallback = BuildTitleFallback();

    /// <summary>
    /// „Was passiert mit dem bisherigen Zähler?“: Bleibt → keine Änderung, Wird gewechselt → Zählerwechsel,
    /// Wird abgemeldet und ausgebaut → Abmeldung. <c>null</c> („Noch zu prüfen“) ist ein fachliches Problem.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, ZaehlerwechselTyp?> ZaehlerAktionen = Options<ZaehlerwechselTyp?>(
        ("Bleibt bestehen", ZaehlerwechselTyp.KeinWechsel),
        ("Wird gewechselt", ZaehlerwechselTyp.TauschZweirichtungszaehler),
        ("Wird abgemeldet und ausgebaut", ZaehlerwechselTyp.Ausbau),
        ("Noch zu prüfen", null));

    public static readonly IReadOnlyDictionary<string, Installationsart> AnlagenArten = Options(
        ("Neuerrichtung", Installationsart.Neuerrichtung),
        ("Erweiterung einer bestehenden Anlage", Installationsart.Erweiterung));

    public static readonly IReadOnlyDictionary<string, bool> JaNein = Options(("Ja", true), ("Nein", false));

    public const string MesskonzeptSonstiges = "Sonstiges (siehe Bemerkung)";

    /// <summary>Netzbetreiberneutrale Werte; die Zuordnung zur Formularnummer macht der Netzbetreiber-Adapter.</summary>
    public static readonly IReadOnlyList<string> Messkonzepte =
    [
        "Überschusseinspeisung – Zweirichtungszähler",
        "Volleinspeisung – Erzeugungszähler",
        "Kaskade – Zweirichtungs- + Erzeugungszähler",
        "Überschuss + separater Zähler steuerbare Verbrauchseinrichtung (§ 14a)",
        MesskonzeptSonstiges,
    ];

    /// <summary>Volleinspeisung (MK 1); jedes andere Messkonzept gilt als Teileinspeisung.</summary>
    public const string MesskonzeptVolleinspeisung = "Volleinspeisung – Erzeugungszähler";

    /// <summary>Optionstexte der Frage „Geplantes Messkonzept“ → kanonischer Wert (<see cref="Messkonzepte"/>).</summary>
    public static readonly IReadOnlyDictionary<string, string> MesskonzeptOptionen = Options(
        ("Volleinspeisung (MK1)", MesskonzeptVolleinspeisung),
        ("Überschusseinspeisung (MK2)", "Überschusseinspeisung – Zweirichtungszähler"),
        ("Kaskade mit Haushalt und Wärmepumpe bzw. steuerbarer Verbrauchseinrichtung (MK8)",
            "Überschuss + separater Zähler steuerbare Verbrauchseinrichtung (§ 14a)"));

    private static Dictionary<string, string> BuildTitleFallback()
    {
        var titles = new Dictionary<string, string>
        {
            ["Foto Hauptstromzähler (Nummer lesbar)"] = Keys.FotoHauptzaehler,
            ["Foto Zählerschrank (geöffnet, komplett)"] = Keys.FotoZaehlerschrank,
            ["Fotos vom Zählerschrank"] = Keys.FotoZaehlerschrank,
            ["Foto Hausanschlusskasten (HAK) mit Sicherungen"] = Keys.FotoHak,
            ["HAK"] = Keys.FotoHak,
            ["Wie viele Netzbetreiberzähler sind aktuell vorhanden?"] = Keys.ZaehlerAnzahl,
            ["Gibt es noch weitere Netzbetreiberzähler?"] = Keys.WeitereZaehler,
            ["Weitere Zähler – Nummer und derzeitige Nutzung"] = Keys.WeitereZaehlerText,
            ["Ist eine Kaskadenschaltung geplant?"] = Keys.Kaskade,
            ["Welche vorhandene Zählernummer gehört zur Wärmepumpe?"] = Keys.KaskadeWaermepumpeZaehlernummer,
            ["PV-Anlage: Neuerrichtung oder Erweiterung einer bestehenden PV-Anlage?"] = Keys.AnlageArt,
            ["Geplantes Messkonzept"] = Keys.Messkonzept,
            ["Bemerkung Messkonzept"] = Keys.MesskonzeptBemerkung,
            ["Übersichtsschaltplan"] = Keys.Schaltplan,
        };
        string[] ordinal = ["", "", "zweiten", "dritten", "vierten"];
        for (var n = 1; n <= MaxZaehler; n++)
        {
            titles[$"Bestandszähler {n} – Zählernummer"] = Keys.ZaehlerNummer(n);
            titles[$"Bestandszähler {n} – Was versorgt er derzeit?"] = Keys.ZaehlerVerbrauchsstelle(n);
            titles[$"Bestandszähler {n} – Genaue Bezeichnung"] = Keys.ZaehlerVerbrauchsstelleText(n);
            titles[$"Bestandszähler {n} – Was passiert mit dem bisherigen Zähler?"] = Keys.ZaehlerAktion(n);
            if (n >= 2)
                titles[$"Gibt es einen {ordinal[n]} Netzbetreiberzähler?"] = Keys.ZaehlerVorhanden(n);
        }
        return titles.ToDictionary(t => ChecklistText.Normalize(t.Key), t => t.Value);
    }

    private static Dictionary<string, T> Options<T>(params (string Text, T Value)[] options) =>
        options.ToDictionary(o => ChecklistText.Normalize(o.Text), o => o.Value);
}
