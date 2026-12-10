using System.Text;
using System.Text.RegularExpressions;
using PvAutopilot.Sources.Reonic.Api;

namespace PvAutopilot.Sources.Reonic.Checklist;

/// <summary>Textnormalisierung für den Vergleich von Titeln und Auswahlwerten.</summary>
public static partial class ChecklistText
{
    /// <summary>Kleinschreibung, Gedankenstriche → Bindestrich, Mehrfach-Leerzeichen zusammengefasst.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Trim().ToLowerInvariant())
            builder.Append(c is '–' or '—' or '‐' ? '-' : c);
        return Whitespace().Replace(builder.ToString(), " ");
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}

/// <summary>
/// Werte einer Reonic-Checkliste, adressiert über technische Schlüssel. Der Schlüssel steht als <c>[key: …]</c> in der Beschreibung
/// eines Elements; ohne Schlüssel greift der Titel-Fallback. Verborgene Blöcke, Segmente und Elemente (<c>visible = false</c>, durch
/// eine Bedingung ausgeblendet) und als irrelevant markierte Felder gelten als nicht vorhanden bzw. leer. Ausgewertet werden
/// <c>selection</c> (gewählter Optionstitel), <c>freetext</c> und die Plätze (<c>slots</c>) von <c>files</c>.
/// </summary>
public sealed partial class ChecklistValues
{
    private readonly Dictionary<string, string> _choices = [];
    private readonly Dictionary<string, string> _texts = [];
    private readonly Dictionary<string, IReadOnlyList<ReonicAttachment>> _attachments = [];
    private readonly HashSet<string> _found = [];
    private readonly List<string> _duplicateKeys = [];
    private readonly List<string> _unexpectedTypes = [];

    private ChecklistValues() { }

    /// <summary>Schlüssel, die mehrfach vorkommen. Gewertet wird jeweils das erste Vorkommen.</summary>
    public IReadOnlyList<string> DuplicateKeys => _duplicateKeys;

    /// <summary>
    /// Schlüssel von Feldern, die per Titel erkannt wurden, aber einen unerwarteten Typ haben (z. B. `checkboxes` statt `selection`):
    /// Der Wert wird nicht gelesen; still leer wäre falsch. Nur Schlüssel und Typ, nie Werte.
    /// </summary>
    public IReadOnlyList<string> UnexpectedTypes => _unexpectedTypes;

    public static ChecklistValues Parse(ReonicChecklist checklist, IReadOnlyDictionary<string, string> titleFallback)
    {
        var values = new ChecklistValues();
        var fields = Fields(checklist).ToList();

        // Zwei Durchgänge: Ein ausdrücklicher [key: …] hat Vorrang vor einem Titel-Treffer, auch wenn das
        // gleichnamige Feld (z. B. „Messkonzept“ in einem anderen Block) weiter vorne steht.
        foreach (var field in fields)
            if (KeyFromDescription(field.Description) is { } key)
                values.Read(key, field);

        foreach (var block in checklist.Blocks.Where(b => b.Visible))
        foreach (var segment in block.Segments.Where(s => s.Visible))
        foreach (var item in segment.Items.Where(i => i.Visible && i.Type is not ("selection" or "freetext" or "files")))
        {
            var known = titleFallback.GetValueOrDefault(ChecklistText.Normalize(item.Title))
                ?? (KeyFromDescription(item.Description));
            if (known is not null)
                values._unexpectedTypes.Add($"{known} ({item.Type})");
        }

        var explicitKeys = values._found.ToHashSet();
        foreach (var field in fields)
        {
            if (KeyFromDescription(field.Description) is not null)
                continue;
            var key = field.Titles.Select(t => titleFallback.GetValueOrDefault(ChecklistText.Normalize(t))).FirstOrDefault(k => k is not null);
            if (key is not null && !explicitKeys.Contains(key))
                values.Read(key, field);
        }
        return values;
    }

    /// <summary>Ein adressierbares Feld: Auswahl, Freitext oder ein einzelner Platz eines <c>files</c>-Elements.</summary>
    private sealed record Field(
        string Type, IReadOnlyList<string?> Titles, string? Description, bool Irrelevant, ReonicChecklistItem Item, ReonicChecklistSlot? Slot);

    private static IEnumerable<Field> Fields(ReonicChecklist checklist)
    {
        foreach (var block in checklist.Blocks.Where(b => b.Visible))
        foreach (var segment in block.Segments.Where(s => s.Visible))
        foreach (var item in segment.Items.Where(i => i.Visible))
        {
            switch (item.Type)
            {
                case "selection" or "freetext":
                    yield return new Field(item.Type, [item.Title], item.Description, item.MarkedIrrelevant, item, null);
                    break;
                case "files":
                    // Der Titel steht je nach Checkliste am Element oder am Platz: erst der Platz, dann das Element.
                    foreach (var slot in item.Slots ?? [])
                        yield return new Field(item.Type, [slot.Title, item.Title], slot.Description,
                            item.MarkedIrrelevant || slot.MarkedIrrelevant, item, slot);
                    break;
            }
        }
    }

    private void Read(string key, Field field)
    {
        if (!_found.Add(key))
        {
            _duplicateKeys.Add(key);
            return;
        }
        if (field.Irrelevant)
            return;

        switch (field.Type)
        {
            case "selection":
                var selected = field.Item.Options?.FirstOrDefault(o => o.Id == field.Item.SelectedOptionId && field.Item.SelectedOptionId is not null);
                if (!string.IsNullOrWhiteSpace(selected?.Title))
                    _choices[key] = selected.Title.Trim();
                break;
            case "freetext":
                if (!string.IsNullOrWhiteSpace(field.Item.Text))
                    _texts[key] = field.Item.Text.Trim();
                break;
            case "files":
                var files = (field.Slot!.Attachments ?? []).Where(a => !string.IsNullOrWhiteSpace(a.Url)).ToList();
                if (files.Count > 0)
                    _attachments[key] = files;
                break;
        }
    }

    public string? Choice(string key) => _choices.GetValueOrDefault(key);

    public string? Text(string key) => _texts.GetValueOrDefault(key);

    public IReadOnlyList<ReonicAttachment> Attachments(string key) => _attachments.GetValueOrDefault(key) ?? [];

    /// <summary>Gibt es das Feld in der Checkliste (sichtbar, auch leer oder als irrelevant markiert)?</summary>
    public bool Contains(string key) => _found.Contains(key);

    private static string? KeyFromDescription(string? description)
    {
        if (string.IsNullOrEmpty(description))
            return null;
        var match = KeyPattern().Match(description);
        return match.Success ? match.Groups[1].Value.ToLowerInvariant() : null;
    }

    [GeneratedRegex(@"\[key:\s*([A-Za-z0-9_.]+)\s*\]", RegexOptions.IgnoreCase)]
    private static partial Regex KeyPattern();
}
