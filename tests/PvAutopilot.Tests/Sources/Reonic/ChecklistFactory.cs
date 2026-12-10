using PvAutopilot.Sources.Reonic.Api;
using Keys = PvAutopilot.Sources.Reonic.Checklist.NetzanmeldungChecklist.Keys;

namespace PvAutopilot.Tests.Sources.Reonic;

/// <summary>
/// Baut Reonic-Checklisten „Beratung“ (Template 0b10b277-…, Version 15, Segment „Netzanmeldung – Zähler und Messkonzept“) für Tests.
/// Typen: <c>selection</c>, <c>freetext</c>, <c>files</c>. Nur fiktive Werte.
/// </summary>
internal static class ChecklistFactory
{
    public const string SegmentName = "Netzanmeldung – Zähler und Messkonzept";

    public static string Key(string key) => $"Bitte vollständig ausfüllen.\n[key: {key}]";

    /// <summary>Auswahlfeld; <paramref name="selected"/> <c>null</c> = nichts gewählt.</summary>
    public static ReonicChecklistItem Radio(string? title, string? description, string? selected, params string[] options)
    {
        var all = options.ToList();
        if (selected is not null && !all.Contains(selected))
            all.Add(selected);
        return new ReonicChecklistItem("selection", title, description, null, false, selected,
            all.Select(o => new ReonicChecklistOption(o, o)).ToList());
    }

    public static ReonicChecklistItem FreeText(string? title, string? description, string? text) =>
        new("freetext", title, description, text, false);

    /// <summary>Datei-Element mit einem oder mehreren Plätzen.</summary>
    public static ReonicChecklistItem Image(string? title, params ReonicChecklistSlot[] slots) =>
        new("files", title, null, null, false, Slots: slots);

    public static ReonicChecklistSlot Request(string? title, string? description, string type, params string[] urls) =>
        new(title, description, false, urls.Select(u => new ReonicAttachment(type, u)).ToList());

    public static ReonicChecklistItem Hidden(ReonicChecklistItem item) => item with { Visible = false };

    public static ReonicChecklist Checklist(IEnumerable<ReonicChecklistItem> items) =>
        new([new ReonicChecklistBlock("Netzanmeldung", [new ReonicChecklistSegment(SegmentName, items.ToList())])]);

    public static ReonicChecklist Checklist(params ReonicChecklistItem[] items) => Checklist((IEnumerable<ReonicChecklistItem>)items);

    /// <summary>Vollständig ausgefüllte Checkliste mit einem Bestandszähler. Schlüssel → Element, damit Tests einzelne Felder ersetzen/entfernen.</summary>
    public static Dictionary<string, ReonicChecklistItem> Complete()
    {
        var items = new Dictionary<string, ReonicChecklistItem>
        {
            [Keys.FotoHauptzaehler] = Image("Fotos Zähleranlage", Request("Foto Hauptstromzähler (Nummer lesbar)", Key(Keys.FotoHauptzaehler), "image", "https://files.example/hz.jpg")),
            [Keys.FotoZaehlerschrank] = Image("Fotos Zählerschrank", Request("Foto Zählerschrank (geöffnet, komplett)", Key(Keys.FotoZaehlerschrank), "image", "https://files.example/zs1.jpg", "https://files.example/zs2.jpg")),
            [Keys.FotoHak] = Image("Fotos HAK", Request("Foto Hausanschlusskasten (HAK) mit Sicherungen", Key(Keys.FotoHak), "image", "https://files.example/hak.jpg")),
            [Keys.Kaskade] = Radio("Ist eine Kaskadenschaltung geplant?", Key(Keys.Kaskade), "Nein", "Ja", "Nein"),
            [Keys.AnlageArt] = Radio("PV-Anlage: Neuerrichtung oder Erweiterung einer bestehenden PV-Anlage?", Key(Keys.AnlageArt), "Neuerrichtung", "Neuerrichtung", "Erweiterung einer bestehenden Anlage"),
            [Keys.Messkonzept] = Radio("Geplantes Messkonzept", Key(Keys.Messkonzept), "Überschusseinspeisung (MK2)",
                "Volleinspeisung (MK1)", "Überschusseinspeisung (MK2)", "Kaskade mit Haushalt und Wärmepumpe bzw. steuerbarer Verbrauchseinrichtung (MK8)"),
            [Keys.MesskonzeptBemerkung] = FreeText("Bemerkung Messkonzept", Key(Keys.MesskonzeptBemerkung), null),
            [Keys.Schaltplan] = Image("Unterlagen", Request("Übersichtsschaltplan", Key(Keys.Schaltplan), "pdf", "https://files.example/schaltplan.pdf")),
        };
        foreach (var (key, item) in Zaehler(1, "Wird gewechselt", "1ESY0000000001"))
            items[key] = item;
        return items;
    }

    /// <summary>Bestandszähler <paramref name="n"/>: Nummer, Nutzung, Bezeichnung, Schicksal („Was passiert mit dem bisherigen Zähler?“).</summary>
    public static IEnumerable<KeyValuePair<string, ReonicChecklistItem>> Zaehler(int n, string aktion, string? nummer)
    {
        yield return new(Keys.ZaehlerNummer(n), FreeText($"Bestandszähler {n} – Zählernummer", Key(Keys.ZaehlerNummer(n)), nummer));
        yield return new(Keys.ZaehlerVerbrauchsstelle(n), Radio($"Bestandszähler {n} – Was versorgt er derzeit?", Key(Keys.ZaehlerVerbrauchsstelle(n)), "Wohnung"));
        yield return new(Keys.ZaehlerVerbrauchsstelleText(n), FreeText($"Bestandszähler {n} – Genaue Bezeichnung", Key(Keys.ZaehlerVerbrauchsstelleText(n)), "Wohnung EG links"));
        yield return new(Keys.ZaehlerAktion(n), Radio($"Bestandszähler {n} – Was passiert mit dem bisherigen Zähler?", Key(Keys.ZaehlerAktion(n)), aktion,
            "Bleibt bestehen", "Wird gewechselt", "Wird abgemeldet und ausgebaut", "Noch zu prüfen"));
    }
}
