using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PvAutopilot.Sources.Reonic.Schaltplan;

/// <summary>
/// Signatur des Stands einer Checkliste: kurzer SHA-256-Hash (16 Hex-Zeichen) über eine kanonische Form der Antwort von
/// <c>GET /checklists/{projectId}/{templateId}</c>. Gleicher Inhalt → gleiche Signatur → derselbe Export (Ledger), geänderter Inhalt
/// (Wert, Auswahl, neue oder ersetzte Datei) → neue Signatur → neuer Export.
/// </summary>
/// <remarks>
/// Die Antwort hat kein dokumentiertes Versions- oder Änderungsfeld; die Signatur hängt deshalb am Inhalt selbst. Damit sie zwischen
/// zwei Abrufen desselben Stands gleich bleibt (sonst stieße jeder Retry einen neuen Export an), wird kanonisiert:
/// <list type="bullet">
/// <item>Eigenschaften nach Namen sortiert (Reihenfolge der Antwort zählt nicht).</item>
/// <item>URLs ohne Query und Fragment: Anhang-URLs sind signiert, die Signatur in der Query wechselt bei jedem Abruf. Pfad und Host
/// bleiben, damit eine ersetzte Datei den Stand ändert.</item>
/// <item>Eigenschaften, deren Name „expire“ enthält, fallen weg (Ablaufzeit signierter URLs).</item>
/// </list>
/// Liefert Reonic ein <c>updatedAt</c>, geht es wie jeder andere Wert ein.
/// </remarks>
public static class ChecklistSignature
{
    public static string Compute(JsonElement checklist)
    {
        var buffer = new StringBuilder();
        Write(checklist, buffer);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(buffer.ToString())))[..16];
    }

    private static void Write(JsonElement element, StringBuilder buffer)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                buffer.Append('{');
                foreach (var property in element.EnumerateObject()
                             .Where(p => !p.Name.Contains("expire", StringComparison.OrdinalIgnoreCase))
                             .OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    buffer.Append(JsonSerializer.Serialize(property.Name)).Append(':');
                    Write(property.Value, buffer);
                    buffer.Append(',');
                }
                buffer.Append('}');
                break;
            case JsonValueKind.Array:
                buffer.Append('[');
                foreach (var item in element.EnumerateArray())
                {
                    Write(item, buffer);
                    buffer.Append(',');
                }
                buffer.Append(']');
                break;
            case JsonValueKind.String:
                buffer.Append(JsonSerializer.Serialize(StripQuery(element.GetString()!)));
                break;
            default:
                buffer.Append(element.GetRawText());
                break;
        }
    }

    private static string StripQuery(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? uri.GetLeftPart(UriPartial.Path)
            : value;
}
