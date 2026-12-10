using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PvAutopilot.Sources.Reonic.Schaltplan;

/// <summary>
/// Signatur des Stands einer Checkliste: kurzer SHA-256-Hash (16 Hex-Zeichen) über die <b>stabilen</b> Felder der Antwort von
/// <c>GET /checklists/{projectId}/{templateId}</c>. Gleicher Stand → gleiche Signatur → derselbe Export (Ledger); geänderter Stand
/// (Wert, Auswahl, Anzahl oder Art der Anhänge, Ausfüllzeitpunkt) → neue Signatur.
/// </summary>
/// <remarks>
/// Nur eine Positivliste geht ein, damit zwei Abrufe desselben Stands sicher dieselbe Signatur ergeben (sonst stieße jeder Retry einen
/// neuen Export an):
/// <list type="bullet">
/// <item>Stand der Checkliste: <c>templateVersion</c>, <c>lastFilledAt</c>, <c>updatedAt</c>, <c>versionHash</c>, <c>completedAt</c>.</item>
/// <item>Werte: <c>selectedOptionId</c>, <c>text</c>, <c>checked</c>, <c>markedIrrelevant</c>, <c>visible</c>, <c>type</c>.</item>
/// <item>Anhänge: je Anhang Art (<c>attachmentType</c>/<c>type</c>) und – falls vorhanden – <c>id</c>; die Anzahl ergibt sich aus der Liste.</item>
/// </list>
/// Verschachtelung über <c>blocks</c>, <c>segments</c>, <c>items</c>, <c>slots</c>, <c>attachments</c>. URLs gehen <b>nicht</b> ein
/// (signiert, wechseln je Abruf). Grenze: Ersetzt jemand ein Bild durch ein anderes derselben Art, ohne dass sich <c>lastFilledAt</c> oder
/// eine Anhang-ID ändert, bleibt die Signatur gleich.
/// </remarks>
public static class ChecklistSignature
{
    private static readonly HashSet<string> Containers = new(StringComparer.Ordinal) { "blocks", "segments", "items", "slots", "attachments" };

    private static readonly HashSet<string> Values = new(StringComparer.Ordinal)
    {
        "templateVersion", "lastFilledAt", "updatedAt", "versionHash", "completedAt",
        "selectedOptionId", "text", "checked", "markedIrrelevant", "visible", "type", "attachmentType",
    };

    public static string Compute(JsonElement checklist)
    {
        var buffer = new StringBuilder();
        Write(checklist, inAttachment: false, buffer);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(buffer.ToString())))[..16];
    }

    private static void Write(JsonElement element, bool inAttachment, StringBuilder buffer)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return;

        buffer.Append('{');
        foreach (var property in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            if (Containers.Contains(property.Name) && property.Value.ValueKind == JsonValueKind.Array)
            {
                buffer.Append(property.Name).Append(":[");
                foreach (var item in property.Value.EnumerateArray())
                {
                    Write(item, property.Name == "attachments", buffer);
                    buffer.Append(',');
                }
                buffer.Append("],");
            }
            else if ((Values.Contains(property.Name) || (inAttachment && property.Name == "id"))
                     && property.Value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
            {
                buffer.Append(property.Name).Append(':').Append(property.Value.GetRawText()).Append(',');
            }
        }
        buffer.Append('}');
    }
}
