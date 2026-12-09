using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Orders;
using PvAutopilot.Core.Sources;

namespace PvAutopilot.Tests.Core;

/// <summary>Lesbare NAB-Karte aus den Planungsdaten (S1). Alle Daten erfunden.</summary>
public class NabCardRendererTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    private static PlanningData Full() => new()
    {
        Installationsart = Installationsart.Neuerrichtung,
        Hauptzaehlernummer = "1ESY0000000001",
        Kaskadenschaltung = true,
        Zaehler =
        [
            new Zaehler("1ESY0000000002", ZaehlerwechselTyp.TauschZweirichtungszaehler, "Keller", "Haus 1", "Hausanschlussraum", Zaehlerbauform.Ehz),
        ],
        Module = [new ModulPosition("Hersteller A", "Modul 450", 450m, 20m)],
        Wechselrichter = [new WechselrichterPosition("Hersteller B", "WR 8K", null, 8000m, 1m, 8m)],
        Speicher = new Batteriespeicher("Hersteller C", "Speicher 10", 10.24m, Speicherkopplung.Dc),
        Wallbox = new Wallbox("Hersteller D", "Box 11", 11m, 2m),
        Messkonzept = "Überschusseinspeisung",
        MesskonzeptBemerkung = "Kaskade wie besprochen",
    };

    private static string[] Lines(NabCard card) => card.Text.Split('\n');

    [Fact]
    public void Complete_data_gives_all_sections_with_values_and_no_gaps()
    {
        var card = NabCardRenderer.Render(Full(), At);

        Assert.True(card.Complete);
        Assert.Equal(string.Empty, card.MissingText);
        Assert.Equal(0, card.ProblemCount);
        Assert.Equal(At, card.CreatedAt);
        var lines = Lines(card);
        foreach (var section in new[] { "Anlage", "Module", "Wechselrichter", "Speicher", "Wallbox", "Zähler", "Messkonzept" })
            Assert.Contains(section, lines);
        Assert.Contains("Neuerrichtung/Erweiterung: Neuerrichtung", lines);
        Assert.Contains("Hersteller: Hersteller A", lines);
        Assert.Contains("Modell: Modul 450", lines);
        Assert.Contains("Hauptzählernummer: 1ESY0000000001", lines);
        Assert.Contains("Kaskade: ja", lines);
        Assert.Contains("Nummer: 1ESY0000000002", lines);
        Assert.Contains("Typ: Tausch gegen Zweirichtungszähler", lines);
        Assert.Contains("Verbrauchsstelle: Keller, Haus 1", lines);
        Assert.Contains("Einbauort: Hausanschlussraum", lines);
        Assert.Contains("Befestigung: eHZ", lines);
        Assert.Contains("Messkonzept: Überschusseinspeisung", lines);
        Assert.Contains("Bemerkung: Kaskade wie besprochen", lines);
        Assert.Contains("Hersteller: Hersteller C", lines);
        Assert.Contains("Hersteller: Hersteller D", lines);
    }

    [Fact]
    public void Text_has_a_header_with_the_berlin_date_uses_plain_newlines_and_no_markdown()
    {
        var card = NabCardRenderer.Render(Full(), At);

        Assert.StartsWith("Erstellt vom PV-Autopilot am 09.12.2026, Quelle: Reonic (unterschriebenes Angebot)", card.Text);
        Assert.DoesNotContain('\r', card.Text);
        Assert.DoesNotContain("**", card.Text);
        Assert.DoesNotContain("#", card.Text);
        Assert.DoesNotContain("|", card.Text);
        Assert.False(card.Text.EndsWith('\n'));
    }

    [Theory]
    [InlineData(2026, 12, 8, 23, 30, "09.12.2026")] // 00:30 Berliner Zeit am Folgetag
    [InlineData(2026, 12, 8, 22, 30, "08.12.2026")]
    [InlineData(2026, 7, 8, 22, 30, "09.07.2026")] // Sommerzeit: UTC+2
    [InlineData(2026, 12, 31, 23, 30, "01.01.2027")] // Jahreswechsel
    public void Date_in_the_header_is_the_german_local_date_around_midnight_utc(int y, int m, int d, int h, int min, string expected)
    {
        var card = NabCardRenderer.Render(Full(), new DateTimeOffset(y, m, d, h, min, 0, TimeSpan.Zero));

        Assert.StartsWith($"Erstellt vom PV-Autopilot am {expected},", card.Text);
    }

    [Fact]
    public void Numbers_use_german_notation_and_totals_are_computed()
    {
        var data = Full() with
        {
            Module = [new ModulPosition("A", "M", 412.5m, 24m)],
            Wechselrichter = [new WechselrichterPosition("B", "W", null, 8250m, 1m, null)],
        };

        var lines = Lines(NabCardRenderer.Render(data, At));

        Assert.Contains("Gesamtleistung kWp: 9,9", lines);
        Assert.Contains("Wechselrichterleistung kW: 8,25", lines);
        Assert.Contains("Wp: 412,5", lines);
        Assert.Contains("Anzahl: 24", lines);
        Assert.Contains("kW: 8,25", lines);
        Assert.Contains("kWh: 10,24", lines);
        Assert.DoesNotContain(lines, l => l.Contains("9.9") || l.Contains("8.25") || l.Contains("10.24"));
    }

    [Fact]
    public void Several_modules_are_numbered_and_the_total_sums_all()
    {
        var data = Full() with
        {
            Module = [new ModulPosition("A", "M1", 400m, 10m), new ModulPosition("B", "M2", 500m, 10m)],
        };

        var lines = Lines(NabCardRenderer.Render(data, At));

        Assert.Contains("Modul 1:", lines);
        Assert.Contains("Modul 2:", lines);
        Assert.Contains("Modell: M1", lines);
        Assert.Contains("Modell: M2", lines);
        Assert.Contains("Gesamtleistung kWp: 9", lines);
    }

    [Fact]
    public void A_single_module_is_not_numbered()
    {
        var lines = Lines(NabCardRenderer.Render(Full(), At));

        Assert.DoesNotContain(lines, l => l.StartsWith("Modul 1"));
    }

    [Fact]
    public void Without_storage_and_wallbox_the_sections_say_keine()
    {
        var card = NabCardRenderer.Render(Full() with { Speicher = null, Wallbox = null }, At);
        var lines = Lines(card);

        Assert.Equal("keine", lines[Array.IndexOf(lines, "Speicher") + 1]);
        Assert.Equal("keine", lines[Array.IndexOf(lines, "Wallbox") + 1]);
        Assert.True(card.Complete);
    }

    [Fact]
    public void Empty_values_show_a_dash()
    {
        var card = NabCardRenderer.Render(new PlanningData
        {
            Hauptzaehlernummer = " ",
            Zaehler = [new Zaehler(null, ZaehlerwechselTyp.Neusetzung, null, null, null, null)],
        }, At);
        var lines = Lines(card);

        Assert.Contains("Neuerrichtung/Erweiterung: –", lines);
        Assert.Contains("Gesamtleistung kWp: –", lines);
        Assert.Contains("Hauptzählernummer: –", lines);
        Assert.Contains("Nummer: –", lines);
        Assert.Contains("Verbrauchsstelle: –", lines);
        Assert.Contains("Befestigung: –", lines);
        Assert.Contains("Messkonzept: –", lines);
        Assert.Contains("Kaskade: nein", lines);
        Assert.Contains("Typ: Neusetzung zusätzlicher Zähler", lines);
    }

    [Fact]
    public void Problems_make_the_card_incomplete_and_are_listed_one_per_line()
    {
        var card = NabCardRenderer.Render(Full() with { Problems = ["Zählernummer fehlt", "  Messkonzept fehlt  ", " ", ""] }, At);

        Assert.False(card.Complete);
        Assert.Equal(2, card.ProblemCount);
        Assert.Equal("- Zählernummer fehlt\n- Messkonzept fehlt", card.MissingText);
    }

    [Fact]
    public void Render_is_deterministic()
    {
        Assert.Equal(NabCardRenderer.Render(Full(), At), NabCardRenderer.Render(Full(), At));
    }

    [Fact]
    public void Unknown_power_or_capacity_shows_a_dash_instead_of_zero()
    {
        var card = NabCardRenderer.Render(Full() with
        {
            Module = [new ModulPosition("Hersteller A", "Modul ?", 0m, 20m)],
            Wechselrichter = [new WechselrichterPosition("Hersteller B", "WR ?", null, 0m, 1m, null)],
            Speicher = new Batteriespeicher("Hersteller C", "Speicher ?", 0m, null),
            Wallbox = new Wallbox("Hersteller D", "Box ?", 0m, 1m),
        }, At);
        var lines = Lines(card);

        Assert.Contains("Wp: –", lines);
        Assert.Contains("kW: –", lines);
        Assert.Contains("kWh: –", lines);
        Assert.Contains("Gesamtleistung kWp: –", lines);
        Assert.Contains("Wechselrichterleistung kW: –", lines);
        Assert.DoesNotContain(lines, l => l.EndsWith(": 0", StringComparison.Ordinal) && !l.StartsWith("Anzahl", StringComparison.Ordinal));
    }

    [Fact]
    public void Total_is_a_dash_when_one_of_several_positions_is_unknown()
    {
        var card = NabCardRenderer.Render(Full() with
        {
            Module = [new ModulPosition("A", "M1", 450m, 20m), new ModulPosition("A", "M2", 0m, 4m)],
            Wechselrichter = [new WechselrichterPosition("B", "W1", null, 8000m, 1m, 8m), new WechselrichterPosition("B", "W2", null, 5000m, 0m, 5m)],
        }, At);
        var lines = Lines(card);

        Assert.Contains("Gesamtleistung kWp: –", lines);
        Assert.Contains("Wechselrichterleistung kW: –", lines);
        Assert.Contains("Wp: 450", lines);
    }

    [Fact]
    public void Multiline_values_are_joined_with_a_slash_on_one_line()
    {
        var card = NabCardRenderer.Render(Full() with { MesskonzeptBemerkung = "Zeile eins\r\n  Zeile zwei \n\nZeile drei" }, At);

        Assert.Contains("Bemerkung: Zeile eins / Zeile zwei / Zeile drei", Lines(card));
        Assert.DoesNotContain("\r", card.Text);
    }

    [Fact]
    public void Duplicate_problems_are_listed_once_in_their_first_order()
    {
        var card = NabCardRenderer.Render(Full() with { Problems = ["B fehlt", "A fehlt", " B fehlt ", "A fehlt"] }, At);

        Assert.Equal(2, card.ProblemCount);
        Assert.Equal("- B fehlt\n- A fehlt", card.MissingText);
    }
}
