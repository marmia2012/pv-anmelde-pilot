using System.Text.Json;

namespace PvAutopilot.Sources.Reonic.Schaltplan;

public enum SchaltplanFileType { Pdf, Image }

/// <summary>Ein hochgeladener Schaltplan-Anhang. <see cref="Url"/> ist signiert: nie loggen oder speichern.</summary>
public sealed record SchaltplanFile(SchaltplanFileType Type, string Url);

/// <param name="SlotFound">Die Checkliste hat einen Schaltplan-Platz (sichtbar, nicht „irrelevant“).</param>
public sealed record SchaltplanAttachments(bool SlotFound, IReadOnlyList<SchaltplanFile> Files);

/// <summary>
/// Findet im rohen JSON der Checkliste „Baustellendokumentation“ den Schaltplan-Platz und seine Anhänge:
/// Items vom Typ <c>schematicDiagram</c>/<c>circuitPlan</c> oder mit dem Marker im Titel (alle ihre Plätze), sonst Plätze mit dem Marker
/// im Titel. Ausgeblendete (<c>visible=false</c>) und als irrelevant markierte Items/Plätze zählen nicht. Anhänge: <c>attachmentType</c>
/// (bzw. <c>type</c>) <c>pdf</c> oder <c>image</c>; andere (Video …) werden übergangen.
/// </summary>
public static class SchaltplanAttachmentFinder
{
    private static readonly HashSet<string> SchaltplanItemTypes = new(StringComparer.OrdinalIgnoreCase) { "schematicDiagram", "circuitPlan" };

    public static SchaltplanAttachments Find(JsonElement checklist, string marker)
    {
        var needle = Normalize(marker);
        var found = false;
        var files = new List<SchaltplanFile>();

        foreach (var item in Children(checklist, "blocks").SelectMany(b => Children(b, "segments")).SelectMany(s => Children(s, "items")))
        {
            var itemMatches = SchaltplanItemTypes.Contains(String(item, "type") ?? "") || Matches(String(item, "title"), needle);

            // Ältere Form: Anhänge direkt am Item.
            if (itemMatches && item.TryGetProperty("attachments", out _))
            {
                found = true;
                files.AddRange(Files(item));
            }

            foreach (var slot in Children(item, "slots"))
            {
                if (!itemMatches && !Matches(String(slot, "title"), needle))
                    continue;
                found = true;
                files.AddRange(Files(slot));
            }

            // Item ohne Plätze und ohne Anhänge (z. B. Referenz-Element circuitPlan): Platz vorhanden, aber leer.
            if (itemMatches && !item.TryGetProperty("slots", out _) && !item.TryGetProperty("attachments", out _))
                found = true;
        }
        return new SchaltplanAttachments(found, files);
    }

    private static IEnumerable<SchaltplanFile> Files(JsonElement holder)
    {
        foreach (var attachment in Children(holder, "attachments"))
        {
            var url = String(attachment, "url");
            if (string.IsNullOrWhiteSpace(url))
                continue;
            var type = (String(attachment, "attachmentType") ?? String(attachment, "type") ?? "").ToLowerInvariant();
            if (type == "pdf")
                yield return new SchaltplanFile(SchaltplanFileType.Pdf, url);
            else if (type == "image")
                yield return new SchaltplanFile(SchaltplanFileType.Image, url);
        }
    }

    /// <summary>Kinder unter <paramref name="name"/>, ohne ausgeblendete und als irrelevant markierte.</summary>
    private static IEnumerable<JsonElement> Children(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var array) && array.ValueKind == JsonValueKind.Array
            ? array.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object && !Flag(e, "visible", false) && !Flag(e, "markedIrrelevant", true))
            : [];

    /// <returns><c>true</c>, wenn das Feld den Wert <paramref name="value"/> hat.</returns>
    private static bool Flag(JsonElement element, string name, bool value) =>
        element.TryGetProperty(name, out var flag) && flag.ValueKind == (value ? JsonValueKind.True : JsonValueKind.False);

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool Matches(string? title, string needle) =>
        title is not null && Normalize(title).Contains(needle, StringComparison.OrdinalIgnoreCase);

    internal static string Normalize(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
}
