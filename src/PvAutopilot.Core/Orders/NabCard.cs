using System.Globalization;
using System.Text;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Processes;
using PvAutopilot.Core.Sources;

namespace PvAutopilot.Core.Orders;

/// <summary>
/// Lesbare NAB-Datenkarte für das CRM (Instanz reinsolar: <c>nab__datenkarte</c> am Deal), erzeugt bei der Auftragsübernahme
/// (docs/konzept/reonic-hubspot-auftrag.md, Schritt NAB-Karte). Enthält Kundendaten (Zählernummern, Komponenten):
/// <see cref="Text"/> und <see cref="MissingText"/> gehen nur ins CRM, nie in Log, Alarm oder Exception.
/// </summary>
/// <param name="Text">Textblock: Kopfzeile, dann Abschnitte mit je einer Zeile „Feld: Wert“, ohne Markdown.</param>
/// <param name="Complete"><c>true</c>, wenn die Planungsdaten keine fachlichen Lücken melden.</param>
/// <param name="MissingText">Lücken als Liste („- …“ je Zeile); leer, wenn <see cref="Complete"/>.</param>
/// <param name="CreatedAt">Erzeugungszeitpunkt (Kopfzeile, Zeitstempel „zuletzt aktualisiert“).</param>
public sealed record NabCard(string Text, bool Complete, string MissingText, DateTimeOffset CreatedAt)
{
    /// <summary>Anzahl der Lücken (für Log und Ergebnis, ohne Inhalt).</summary>
    public int ProblemCount { get; init; }
}

/// <summary>
/// Erzeugt die <see cref="NabCard"/> aus den Planungsdaten. Reine Funktion: leere Werte erscheinen als „–“, ein fehlender
/// Speicher bzw. eine fehlende Wallbox als „keine“, Zahlen in deutscher Schreibweise, Datum in deutscher Zeit.
/// </summary>
public static class NabCardRenderer
{
    public const string Empty = "–";
    public const string None = "keine";
    public const string NewLine = "\n";

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static NabCard Render(PlanningData data, DateTimeOffset at)
    {
        var text = new StringBuilder();
        void Line(string line) => text.Append(line).Append(NewLine);
        void Field(string label, string? value) => Line($"{label}: {Value(value)}");
        void Section(string title)
        {
            Line(string.Empty);
            Line(title);
        }

        Line($"Erstellt vom PV-Autopilot am {ProcessCalendar.ToBerlin(at).ToString("dd.MM.yyyy", German)}, "
            + "Quelle: Reonic (unterschriebenes Angebot)");

        Section("Anlage");
        Field("Neuerrichtung/Erweiterung", data.Installationsart?.ToString());
        Field("Gesamtleistung kWp", data.Module.Count == 0 ? null : Number(data.Module.Sum(m => m.LeistungWp * m.Anzahl) / 1000m, "0.###"));
        Field("Wechselrichterleistung kW", data.Wechselrichter.Count == 0 ? null : Number(data.Wechselrichter.Sum(w => w.LeistungW * w.Anzahl) / 1000m, "0.###"));

        Section("Module");
        if (data.Module.Count == 0)
            Line(None);
        for (var i = 0; i < data.Module.Count; i++)
        {
            var m = data.Module[i];
            if (data.Module.Count > 1)
                Line($"Modul {i + 1}:");
            Field("Hersteller", m.Hersteller);
            Field("Modell", m.Modell);
            Field("Wp", Number(m.LeistungWp));
            Field("Anzahl", Number(m.Anzahl));
        }

        Section("Wechselrichter");
        if (data.Wechselrichter.Count == 0)
            Line(None);
        for (var i = 0; i < data.Wechselrichter.Count; i++)
        {
            var w = data.Wechselrichter[i];
            if (data.Wechselrichter.Count > 1)
                Line($"Wechselrichter {i + 1}:");
            Field("Hersteller", w.Hersteller);
            Field("Modell", w.Modell);
            Field("kW", Number(w.LeistungW / 1000m, "0.###"));
            Field("Anzahl", Number(w.Anzahl));
        }

        Section("Speicher");
        if (data.Speicher is { } s)
        {
            Field("Hersteller", s.Hersteller);
            Field("Modell", s.Modell);
            Field("kWh", Number(s.KapazitaetKwh));
        }
        else
            Line(None);

        Section("Wallbox");
        if (data.Wallbox is { } wb)
        {
            Field("Hersteller", wb.Hersteller);
            Field("Modell", wb.Modell);
            Field("kW", Number(wb.LeistungKw));
            Field("Anzahl", Number(wb.Anzahl));
        }
        else
            Line(None);

        Section("Zähler");
        Field("Hauptzählernummer", data.Hauptzaehlernummer);
        Field("Kaskade", data.Kaskadenschaltung ? "ja" : "nein");
        if (data.Zaehler.Count == 0)
            Field("Zähler", None);
        for (var i = 0; i < data.Zaehler.Count; i++)
        {
            var z = data.Zaehler[i];
            Line($"Zähler {i + 1}:");
            Field("Typ", Wechseltyp(z.Wechseltyp));
            Field("Nummer", z.Zaehlernummer);
            Field("Verbrauchsstelle", Join(z.LageVerbrauchsstelle, z.BezeichnungVerbrauchsstelle));
            Field("Einbauort", z.Einbauort);
            Field("Befestigung", z.Bauform switch
            {
                Zaehlerbauform.DreiPunkt => "3-Punkt",
                Zaehlerbauform.Ehz => "eHZ",
                _ => null,
            });
        }

        Section("Messkonzept");
        Field("Messkonzept", data.Messkonzept);
        Field("Bemerkung", data.MesskonzeptBemerkung);

        var problems = data.Problems.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).ToList();
        return new NabCard(
            text.ToString().TrimEnd('\n'),
            problems.Count == 0,
            string.Join(NewLine, problems.Select(p => "- " + p)),
            at)
        {
            ProblemCount = problems.Count,
        };
    }

    /// <summary>Optionstexte wie in der Reonic-Checkliste „Netzanmeldung“.</summary>
    private static string Wechseltyp(ZaehlerwechselTyp typ) => typ switch
    {
        ZaehlerwechselTyp.TauschZweirichtungszaehler => "Tausch gegen Zweirichtungszähler",
        ZaehlerwechselTyp.Ausbau => "Ausbau – Zähler abmelden",
        ZaehlerwechselTyp.Neusetzung => "Neusetzung zusätzlicher Zähler",
        ZaehlerwechselTyp.UmbauKaskade => "Umbau auf Kaskade (Erzeugungszähler)",
        ZaehlerwechselTyp.KeinWechsel => "Kein Wechsel (nur Bestand)",
        _ => typ.ToString(),
    };

    private static string Value(string? value) => string.IsNullOrWhiteSpace(value) ? Empty : value.Trim();

    private static string Number(decimal value, string format = "0.##") => value.ToString(format, German);

    private static string? Join(params string?[] parts)
    {
        var filled = parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).ToList();
        return filled.Count == 0 ? null : string.Join(", ", filled);
    }
}
