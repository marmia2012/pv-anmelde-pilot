using PvAutopilot.Core.DataCard;
using PvAutopilot.Sources.Reonic.Api;
using PvAutopilot.Sources.Reonic.Checklist;
using PvAutopilot.Sources.Reonic.Mapping;
using static PvAutopilot.Tests.Sources.Reonic.ChecklistFactory;
using Keys = PvAutopilot.Sources.Reonic.Checklist.NetzanmeldungChecklist.Keys;

namespace PvAutopilot.Tests.Sources.Reonic;

public class ChecklistMapperTests
{
    private static ChecklistData Map(Dictionary<string, ReonicChecklistItem> items) =>
        ChecklistMapper.Map(ChecklistValues.Parse(Checklist(items.Values), NetzanmeldungChecklist.TitleFallback));

    private static void Set(Dictionary<string, ReonicChecklistItem> items, IEnumerable<KeyValuePair<string, ReonicChecklistItem>> entries)
    {
        foreach (var (key, item) in entries)
            items[key] = item;
    }

    [Fact]
    public void Complete_checklist_maps_without_problems()
    {
        var data = Map(Complete());

        Assert.Empty(data.Problems);
        Assert.False(data.Kaskadenschaltung);
        Assert.Equal(Installationsart.Neuerrichtung, data.Installationsart);
        Assert.Equal("Überschusseinspeisung – Zweirichtungszähler", data.Messkonzept);
        Assert.Equal(Einspeiseart.Teileinspeisung, data.Einspeiseart);
        Assert.Null(data.MesskonzeptBemerkung);

        // Einbauort und Bauform stehen nicht mehr in der Checkliste: leer, kein Problem.
        var zaehler = Assert.Single(data.Zaehler);
        Assert.Equal(new Zaehler("1ESY0000000001", ZaehlerwechselTyp.TauschZweirichtungszaehler, "Wohnung", "Wohnung EG links", null, null), zaehler);

        Assert.Equal(5, data.Dokumente.Count);
        Assert.All(data.Dokumente, d => Assert.Equal(ChecklistMapper.DocumentSource, d.Source));
        Assert.Equal(2, data.Dokumente.Count(d => d.Kind == DocumentKind.FotoZaehlerschrank));
        var schaltplan = Assert.Single(data.Dokumente, d => d.Kind == DocumentKind.Schaltplan);
        Assert.Equal("https://files.example/schaltplan.pdf", schaltplan.Reference);
        Assert.EndsWith(".pdf", schaltplan.FileName);
        Assert.EndsWith(".jpg", Assert.Single(data.Dokumente, d => d.Kind == DocumentKind.FotoHauptzaehler).FileName);
        Assert.Single(data.Dokumente, d => d.Kind == DocumentKind.FotoHausanschlusskasten);
    }

    [Fact]
    public void Kaskade_ja_and_erweiterung_are_mapped()
    {
        var items = Complete();
        items[Keys.Kaskade] = Radio("Kaskadenschaltung", Key(Keys.Kaskade), "Ja", "Ja", "Nein");
        items[Keys.AnlageArt] = Radio("x", Key(Keys.AnlageArt), "Erweiterung einer bestehenden Anlage");

        var data = Map(items);

        Assert.True(data.Kaskadenschaltung);
        Assert.Equal(Installationsart.Erweiterung, data.Installationsart);
    }

    [Theory]
    [InlineData("na.foto.hauptzaehler", "Foto Hauptstromzähler fehlt")]
    [InlineData("na.foto.zaehlerschrank", "Foto Zählerschrank fehlt")]
    [InlineData("na.foto.hak", "Foto Hausanschlusskasten fehlt")]
    [InlineData("na.schaltplan", "Übersichtsschaltplan fehlt")]
    [InlineData("na.kaskade", "Kaskadenschaltung fehlt")]
    [InlineData("na.anlage.art", "Neuerrichtung oder Erweiterung fehlt")]
    [InlineData("na.messkonzept", "Messkonzept fehlt")]
    public void Each_missing_required_field_is_reported(string key, string expected)
    {
        var items = Complete();
        // Entfernt = die Frage fehlt/ist leer: Datei-Plätze und Auswahlen als leer, nicht als abwesend.
        items[key] = items[key].Type == "files"
            ? Image("Fotos", Request(items[key].Slots![0].Title, items[key].Slots![0].Description, "image"))
            : Radio(items[key].Title, items[key].Description, null, "Ja", "Nein");

        var problems = Map(items).Problems;

        var problem = Assert.Single(problems);
        Assert.Contains(expected, problem);
        Assert.StartsWith("Checkliste:", problem);
    }

    [Fact]
    public void Photos_and_schaltplan_are_not_required_when_the_checklist_has_no_such_slot()
    {
        var items = Complete();
        items.Remove(Keys.FotoHak);
        items.Remove(Keys.Schaltplan);

        Assert.Empty(Map(items).Problems);
    }

    [Theory]
    [InlineData("na.zaehler1.nummer", "Bestandszähler 1: Zählernummer fehlt")]
    [InlineData("na.zaehler1.aktion", "Bestandszähler 1: Was passiert mit dem bisherigen Zähler? fehlt")]
    public void Each_required_meter_field_is_reported(string key, string expected)
    {
        var items = Complete();
        items[key] = items[key].Type == "freetext"
            ? FreeText(items[key].Title, items[key].Description, null)
            : Radio(items[key].Title, items[key].Description, null, "Wird gewechselt");

        Assert.Contains(Map(items).Problems, p => p.Contains(expected));
    }

    [Fact]
    public void Missing_verbrauchsstelle_text_is_optional()
    {
        var items = Complete();
        items.Remove(Keys.ZaehlerVerbrauchsstelleText(1));

        var data = Map(items);

        Assert.Empty(data.Problems);
        Assert.Null(Assert.Single(data.Zaehler).BezeichnungVerbrauchsstelle);
    }

    [Fact]
    public void Hidden_items_are_ignored()
    {
        var items = Complete();
        // Zähler 2 ausgefüllt, aber durch die Bedingung in Reonic ausgeblendet (visible = false).
        foreach (var (key, item) in Zaehler(2, "Wird abgemeldet und ausgebaut", "1ESY0000000002"))
            items[key] = Hidden(item);

        var data = Map(items);

        Assert.Empty(data.Problems);
        Assert.Single(data.Zaehler);
    }

    [Fact]
    public void Four_meters_are_mapped_in_order()
    {
        var items = Complete();
        Set(items, Zaehler(2, "Wird abgemeldet und ausgebaut", "1ESY0000000002"));
        Set(items, Zaehler(3, "Bleibt bestehen", "1ESY0000000003"));
        Set(items, Zaehler(4, "Wird gewechselt", "1ESY0000000004"));

        var data = Map(items);

        Assert.Empty(data.Problems);
        Assert.Equal(
            [ZaehlerwechselTyp.TauschZweirichtungszaehler, ZaehlerwechselTyp.Ausbau, ZaehlerwechselTyp.KeinWechsel, ZaehlerwechselTyp.TauschZweirichtungszaehler],
            data.Zaehler.Select(z => z.Wechseltyp));
        Assert.True(data.Zaehler[1].Abmelden);
    }

    [Fact]
    public void Noch_zu_pruefen_is_a_problem()
    {
        var items = Complete();
        Set(items, Zaehler(1, "Noch zu prüfen", "1ESY0000000001"));

        var data = Map(items);

        Assert.Contains(data.Problems, p => p.Contains("noch zu prüfen"));
        Assert.Empty(data.Zaehler);
    }

    [Fact]
    public void Weitere_zaehler_text_is_a_problem()
    {
        var items = Complete();
        items[Keys.WeitereZaehler] = Radio("Gibt es noch weitere Netzbetreiberzähler?", Key(Keys.WeitereZaehler), "Ja", "Ja", "Nein");
        items[Keys.WeitereZaehlerText] = FreeText("Weitere Zähler – Nummer und derzeitige Nutzung", Key(Keys.WeitereZaehlerText), "Zähler 5 Garage");

        var problem = Assert.Single(Map(items).Problems);

        Assert.Contains("weitere Zähler", problem);
        Assert.DoesNotContain("Garage", problem);
    }

    [Fact]
    public void No_meter_at_all_is_a_problem()
    {
        var items = Complete();
        foreach (var key in new[] { Keys.ZaehlerNummer(1), Keys.ZaehlerVerbrauchsstelle(1), Keys.ZaehlerVerbrauchsstelleText(1), Keys.ZaehlerAktion(1) })
            items.Remove(key);

        Assert.Contains(Map(items).Problems, p => p.Contains("kein Bestandszähler"));
    }

    [Theory]
    [InlineData("Volleinspeisung (MK1)", "Volleinspeisung – Erzeugungszähler", Einspeiseart.Volleinspeisung)]
    [InlineData("Überschusseinspeisung (MK2)", "Überschusseinspeisung – Zweirichtungszähler", Einspeiseart.Teileinspeisung)]
    [InlineData("Kaskade mit Haushalt und Wärmepumpe bzw. steuerbarer Verbrauchseinrichtung (MK8)",
        "Überschuss + separater Zähler steuerbare Verbrauchseinrichtung (§ 14a)", Einspeiseart.Teileinspeisung)]
    public void Messkonzept_option_derives_canonical_value_and_einspeiseart(string option, string canonical, Einspeiseart einspeiseart)
    {
        var items = Complete();
        items[Keys.Messkonzept] = Radio("x", Key(Keys.Messkonzept), option);

        var data = Map(items);

        Assert.Empty(data.Problems);
        Assert.Equal(canonical, data.Messkonzept);
        Assert.Equal(einspeiseart, data.Einspeiseart);
    }

    [Fact]
    public void Kaskade_requires_waermepumpe_meter_number_when_the_question_is_visible()
    {
        var items = Complete();
        items[Keys.Kaskade] = Radio("x", Key(Keys.Kaskade), "Ja", "Ja", "Nein");
        items[Keys.KaskadeWaermepumpeZaehlernummer] = FreeText("Welche vorhandene Zählernummer gehört zur Wärmepumpe?", Key(Keys.KaskadeWaermepumpeZaehlernummer), null);

        Assert.Contains(Map(items).Problems, p => p.Contains("Wärmepumpe"));

        items[Keys.KaskadeWaermepumpeZaehlernummer] = FreeText("x", Key(Keys.KaskadeWaermepumpeZaehlernummer), "1ESY0000000009");
        var data = Map(items);

        Assert.Empty(data.Problems);
        Assert.Equal("1ESY0000000009", data.WaermepumpeZaehlernummer);
    }

    [Theory]
    [InlineData("na.kaskade", "Vielleicht", "Kaskadenschaltung hat einen unbekannten Wert")]
    [InlineData("na.anlage.art", "Abriss", "Neuerrichtung oder Erweiterung hat einen unbekannten Wert")]
    [InlineData("na.messkonzept", "Eigenes Konzept", "Messkonzept hat einen unbekannten Wert")]
    [InlineData("na.zaehler1.aktion", "Wandlermessung", "Was passiert mit dem bisherigen Zähler? hat einen unbekannten Wert")]
    public void Unknown_choice_values_are_reported(string key, string value, string expected)
    {
        var items = Complete();
        items[key] = Radio("x", Key(key), value);

        var problems = Map(items).Problems;

        Assert.Contains(problems, p => p.Contains(expected));
        Assert.DoesNotContain(problems, p => p.Contains(value, StringComparison.OrdinalIgnoreCase) && value.Length > 2);
    }

    [Fact]
    public void Messkonzept_is_stored_in_canonical_spelling()
    {
        var items = Complete();
        items[Keys.Messkonzept] = Radio("x", Key(Keys.Messkonzept), "ÜBERSCHUSSEINSPEISUNG - Zweirichtungszähler");

        var data = Map(items);

        Assert.Empty(data.Problems);
        Assert.Equal("Überschusseinspeisung – Zweirichtungszähler", data.Messkonzept);
    }

    [Fact]
    public void Attachment_that_is_neither_image_nor_pdf_is_reported()
    {
        var items = Complete();
        items[Keys.Schaltplan] = Image("Unterlagen",
            Request("Übersichtsschaltplan", Key(Keys.Schaltplan), "zip", "https://files.example/plan.zip"));

        var data = Map(items);

        Assert.Contains(data.Problems, p => p.Contains("Übersichtsschaltplan enthält eine Datei, die weder Bild noch PDF ist"));
        Assert.DoesNotContain(data.Dokumente, d => d.Kind == DocumentKind.Schaltplan);
    }

    [Fact]
    public void File_extension_is_taken_from_url()
    {
        var items = Complete();
        items[Keys.FotoHak] = Image("Fotos HAK",
            Request("Foto Hausanschlusskasten (HAK) mit Sicherungen", Key(Keys.FotoHak), "image", "https://files.example/hak.PNG?sig=1"));

        var hak = Assert.Single(Map(items).Dokumente, d => d.Kind == DocumentKind.FotoHausanschlusskasten);

        Assert.EndsWith(".png", hak.FileName);
    }

    [Fact]
    public void Messkonzept_sonstiges_requires_bemerkung()
    {
        var items = Complete();
        items[Keys.Messkonzept] = Radio("x", Key(Keys.Messkonzept), "Sonstiges (siehe Bemerkung)");

        Assert.Contains(Map(items).Problems, p => p.Contains("Bemerkung Messkonzept fehlt"));

        items[Keys.MesskonzeptBemerkung] = FreeText("x", Key(Keys.MesskonzeptBemerkung), "Zusätzlicher Unterzähler für Gewerbe");
        var data = Map(items);

        Assert.Empty(data.Problems);
        Assert.Equal("Zusätzlicher Unterzähler für Gewerbe", data.MesskonzeptBemerkung);
    }

    [Fact]
    public void Problems_never_contain_values()
    {
        var items = Complete();
        items[Keys.ZaehlerNummer(1)] = FreeText("x", Key(Keys.ZaehlerNummer(1)), "SECRET-ZAEHLER-0815");
        items[Keys.ZaehlerAktion(1)] = Radio("x", Key(Keys.ZaehlerAktion(1)), "GEHEIMTYP-4711");
        items[Keys.MesskonzeptBemerkung] = FreeText("x", Key(Keys.MesskonzeptBemerkung), "SECRET-Bemerkung Familie Mustermann");
        items[Keys.Messkonzept] = Radio("x", Key(Keys.Messkonzept), "SECRET-Konzept");

        var problems = Map(items).Problems;

        Assert.NotEmpty(problems);
        Assert.DoesNotContain(problems, p => p.Contains("SECRET") || p.Contains("GEHEIM") || p.Contains("Mustermann"));
    }

    [Fact]
    public void Duplicate_keys_are_reported_once()
    {
        var items = Complete().Values.ToList();
        items.Add(Radio("x", Key(Keys.Kaskade), "Ja"));
        items.Add(Radio("y", Key(Keys.Kaskade), "Ja"));

        var data = ChecklistMapper.Map(ChecklistValues.Parse(Checklist(items), NetzanmeldungChecklist.TitleFallback));

        var problem = Assert.Single(data.Problems);
        Assert.Contains("na.kaskade", problem);
        Assert.Contains("mehrfach", problem);
        Assert.False(data.Kaskadenschaltung); // erstes Vorkommen („Nein“) gewinnt
    }
}
