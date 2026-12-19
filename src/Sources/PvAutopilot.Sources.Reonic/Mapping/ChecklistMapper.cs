using PvAutopilot.Core.DataCard;
using PvAutopilot.Sources.Reonic.Checklist;
using Keys = PvAutopilot.Sources.Reonic.Checklist.NetzanmeldungChecklist.Keys;

namespace PvAutopilot.Sources.Reonic.Mapping;

/// <summary>Was die Checkliste „Beratung“ zur Datenkarte beiträgt.</summary>
public sealed record ChecklistData(
    bool Kaskadenschaltung,
    Installationsart? Installationsart,
    string? Messkonzept,
    string? MesskonzeptBemerkung,
    Einspeiseart? Einspeiseart,
    string? WaermepumpeZaehlernummer,
    IReadOnlyList<Zaehler> Zaehler,
    IReadOnlyList<DocumentRef> Dokumente,
    IReadOnlyList<string> Problems);

/// <summary>
/// Liest die Vor-Ort-Angaben aus der Checkliste und prüft die Pflichtfelder, auch die bedingten, die in Reonic bewusst nicht als
/// Pflicht gesetzt sind. Problemtexte nennen nur Feldnamen, nie Werte (Zählernummern, Freitexte).
/// <para>
/// Bestandszähler 1–4: „Bleibt bestehen“ → keine Änderung, „Wird gewechselt“ → Zählerwechsel, „Wird abgemeldet und ausgebaut“ →
/// Abmeldung, „Noch zu prüfen“ → fachliches Problem. „Weitere Zähler“ (Freitext) oder „mehr als 4“ → fachliches Problem, kein
/// automatischer Versand. Einbauort und Bauform fehlen in der Checkliste und bleiben leer (kein Problem).
/// </para>
/// </summary>
public static class ChecklistMapper
{
    public const string DocumentSource = "reonic-checklist";

    /// <summary>Bezeichnung des Schaltplan-Platzes in Problemtexten („Checkliste: Übersichtsschaltplan …“).</summary>
    public const string SchaltplanLabel = "Übersichtsschaltplan";

    /// <summary>Präfix aller Problemtexte zum Schaltplan-Platz; entfällt, wenn der Schaltplan aus dem Export kommt.</summary>
    public const string SchaltplanProblemPrefix = "Checkliste: " + SchaltplanLabel + " ";

    /// <summary>Antwort „mehr als 4“ der (entfallenden) Frage nach der Zähleranzahl.</summary>
    private const string MehrAlsVier = "mehr als 4";

    public static ChecklistData Map(ChecklistValues values)
    {
        var problems = new List<string>();
        problems.AddRange(values.DuplicateKeys.Distinct().Select(k => $"Checkliste: Feld {k} ist mehrfach vorhanden"));

        problems.AddRange(values.UnexpectedTypes.Select(t => $"Checkliste: Feld {t} hat einen unerwarteten Typ und wird nicht gelesen"));

        var documents = new List<DocumentRef>();
        AddAttachments(values, Keys.FotoHauptzaehler, DocumentKind.FotoHauptzaehler, "Foto Hauptstromzähler", problems, documents);
        AddAttachments(values, Keys.FotoZaehlerschrank, DocumentKind.FotoZaehlerschrank, "Foto Zählerschrank", problems, documents);
        AddAttachments(values, Keys.FotoHak, DocumentKind.FotoHausanschlusskasten, "Foto Hausanschlusskasten", problems, documents);
        AddAttachments(values, Keys.Schaltplan, DocumentKind.Schaltplan, SchaltplanLabel, problems, documents);

        var kaskade = Required(values, Keys.Kaskade, NetzanmeldungChecklist.JaNein, "Kaskadenschaltung", problems);
        var art = Required(values, Keys.AnlageArt, NetzanmeldungChecklist.AnlagenArten, "Neuerrichtung oder Erweiterung", problems);

        // Der Wärmepumpen-Zähler gehört zur Kaskade: nur dann gefragt (sonst in Reonic verborgen).
        var waermepumpe = values.Text(Keys.KaskadeWaermepumpeZaehlernummer);
        if (kaskade == true && values.Contains(Keys.KaskadeWaermepumpeZaehlernummer) && waermepumpe is null)
            problems.Add("Checkliste: Zählernummer der Wärmepumpe fehlt (Pflicht bei Kaskadenschaltung)");

        // Gespeichert wird die kanonische Schreibweise, damit Netzbetreiber-Adapter exakt zuordnen können.
        var auswahl = values.Choice(Keys.Messkonzept);
        string? messkonzept = null;
        if (auswahl is not null)
        {
            var normalized = ChecklistText.Normalize(auswahl);
            messkonzept = NetzanmeldungChecklist.MesskonzeptOptionen.GetValueOrDefault(normalized)
                ?? NetzanmeldungChecklist.Messkonzepte.FirstOrDefault(m => ChecklistText.Normalize(m) == normalized);
        }
        var bemerkung = values.Text(Keys.MesskonzeptBemerkung);
        if (auswahl is null)
            problems.Add("Checkliste: Messkonzept fehlt");
        else if (messkonzept is null)
            problems.Add("Checkliste: Messkonzept hat einen unbekannten Wert");
        else if (messkonzept == NetzanmeldungChecklist.MesskonzeptSonstiges && bemerkung is null)
            problems.Add("Checkliste: Bemerkung Messkonzept fehlt (Pflicht bei „Sonstiges“)");

        // MK 1 = Volleinspeisung, jedes andere Messkonzept = Teileinspeisung.
        Einspeiseart? einspeiseart = messkonzept is null
            ? null
            : messkonzept == NetzanmeldungChecklist.MesskonzeptVolleinspeisung ? Einspeiseart.Volleinspeisung : Einspeiseart.Teileinspeisung;

        return new ChecklistData(
            kaskade ?? false,
            art,
            messkonzept,
            bemerkung,
            einspeiseart,
            waermepumpe,
            MapZaehler(values, problems),
            documents,
            problems);
    }

    private static List<Zaehler> MapZaehler(ChecklistValues values, List<string> problems)
    {
        var zaehler = new List<Zaehler>();
        for (var n = 1; n <= NetzanmeldungChecklist.MaxZaehler; n++)
        {
            var nummer = values.Text(Keys.ZaehlerNummer(n));
            var versorgt = values.Choice(Keys.ZaehlerVerbrauchsstelle(n));
            var bezeichnung = values.Text(Keys.ZaehlerVerbrauchsstelleText(n));
            var aktion = values.Choice(Keys.ZaehlerAktion(n));

            // Verborgene oder leere Zähler (in Reonic nicht angelegt) gibt es nicht.
            if (nummer is null && versorgt is null && bezeichnung is null && aktion is null)
                continue;

            var label = $"Bestandszähler {n}";
            if (nummer is null)
                problems.Add($"Checkliste: {label}: Zählernummer fehlt");

            if (aktion is null)
            {
                problems.Add($"Checkliste: {label}: Was passiert mit dem bisherigen Zähler? fehlt");
                continue;
            }
            if (!NetzanmeldungChecklist.ZaehlerAktionen.TryGetValue(ChecklistText.Normalize(aktion), out var typ))
            {
                problems.Add($"Checkliste: {label}: Was passiert mit dem bisherigen Zähler? hat einen unbekannten Wert");
                continue;
            }
            if (typ is null)
            {
                problems.Add($"Checkliste: {label}: Was passiert mit dem bisherigen Zähler? ist noch zu prüfen – kein automatischer Versand");
                continue;
            }

            // Einbauort und Bauform fehlen in der Checkliste: leer lassen, kein Problem.
            zaehler.Add(new Zaehler(nummer, typ.Value, versorgt, bezeichnung, null, null));
        }

        if (values.Text(Keys.WeitereZaehlerText) is not null
            || IsYes(values.Choice(Keys.WeitereZaehler))
            || ChecklistText.Normalize(values.Choice(Keys.ZaehlerAnzahl)) == MehrAlsVier)
            problems.Add("Checkliste: weitere Zähler angegeben – manuelle Prüfung nötig, kein automatischer Versand");

        if (zaehler.Count == 0 && !problems.Any(p => p.StartsWith("Checkliste: Bestandszähler", StringComparison.Ordinal)))
            problems.Add("Checkliste: kein Bestandszähler angegeben");
        return zaehler;
    }

    private static bool IsYes(string? choice) =>
        choice is not null && NetzanmeldungChecklist.JaNein.TryGetValue(ChecklistText.Normalize(choice), out var yes) && yes;

    private static T? Required<T>(
        ChecklistValues values, string key, IReadOnlyDictionary<string, T> options, string label, List<string> problems)
        where T : struct
    {
        var choice = values.Choice(key);
        if (choice is null)
        {
            problems.Add($"Checkliste: {label} fehlt");
            return null;
        }
        if (options.TryGetValue(ChecklistText.Normalize(choice), out var value))
            return value;

        problems.Add($"Checkliste: {label} hat einen unbekannten Wert");
        return null;
    }

    /// <summary>
    /// Fotos und Schaltplan: Fehlt der Platz in der Checkliste ganz, wird nichts verlangt (die neue Checkliste führt nicht
    /// alle); ist er da, aber leer, fehlt die Datei.
    /// </summary>
    private static void AddAttachments(
        ChecklistValues values, string key, DocumentKind kind, string label, List<string> problems, List<DocumentRef> documents)
    {
        var attachments = values.Attachments(key);
        if (attachments.Count == 0)
        {
            if (values.Contains(key))
                problems.Add($"Checkliste: {label} fehlt");
            return;
        }
        for (var i = 0; i < attachments.Count; i++)
        {
            if (attachments[i].AttachmentType is not ("image" or "pdf"))
            {
                problems.Add($"Checkliste: {label} enthält eine Datei, die weder Bild noch PDF ist");
                continue;
            }
            documents.Add(new DocumentRef(kind, DocumentSource, attachments[i].Url!,
                $"{key}-{i + 1}{Extension(attachments[i])}"));
        }
    }

    /// <summary>Endung aus der URL, sonst nach Typ. Fotos kommen nicht zwingend als JPEG.</summary>
    private static string Extension(Api.ReonicAttachment attachment)
    {
        if (Uri.TryCreate(attachment.Url, UriKind.Absolute, out var uri)
            && Path.GetExtension(uri.AbsolutePath) is { Length: > 1 and <= 5 } fromUrl)
            return fromUrl.ToLowerInvariant();
        return attachment.AttachmentType == "pdf" ? ".pdf" : ".jpg";
    }
}
