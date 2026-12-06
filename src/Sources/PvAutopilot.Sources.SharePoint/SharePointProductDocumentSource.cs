using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Sources;

namespace PvAutopilot.Sources.SharePoint;

/// <summary>
/// Produktunterlagen je Komponente aus SharePoint (Microsoft Graph): listet den Ordner <c>{ProductRootPath}/{Hersteller}/{Modell}/</c>
/// und ordnet die Dateien über <see cref="SharePointOptions.DocumentPatterns"/> einer Dokumentart zu. Der Inhalt wird erst beim Versand
/// geladen (<see cref="SharePointDocumentContentSource"/>). Geloggt werden nur Produktnamen und Anzahlen, nie Dateinamen.
/// </summary>
/// <remarks>
/// Nicht konfiguriert oder Ordner fehlt → leere Liste (Warnung). Graph 401/403/429/5xx und Timeout → Exception (technisch, Retry
/// der Prozesssteuerung).
/// </remarks>
public sealed class SharePointProductDocumentSource(
    HttpClient http,
    IOptions<SharePointOptions> options,
    ILogger<SharePointProductDocumentSource> logger) : IProductDocumentSource
{
    public const string Source = "sharepoint";

    private const int MaxPages = 20;

    private IReadOnlyList<(DocumentKind Kind, Regex[] Patterns)>? _patterns;

    public async Task<IReadOnlyList<DocumentRef>> GetProductDocumentsAsync(string hersteller, string modell, CancellationToken ct)
    {
        var o = options.Value;
        if (!o.IsSharePointConfigured)
            return []; // Warnung kam beim Start (SharePointStartupCheck)

        var patterns = _patterns ??= o.CompilePatterns();
        var folder = FolderPath(o.ProductRootPath, hersteller, modell);
        var url = $"drives/{Uri.EscapeDataString(o.DriveId.Trim())}/root:/{folder}:/children?$select=id,name,file&$top=200";

        var documents = new List<DocumentRef>();
        var fileCount = 0;
        for (var page = 0; url is not null && page < MaxPages; page++)
        {
            using var response = await http.GetAsync(url, ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                logger.LogWarning("Keine Produktunterlagen in SharePoint: {Hersteller} {Modell}", hersteller, modell);
                return [];
            }
            EnsureSuccess(response);

            var children = await response.Content.ReadFromJsonAsync<ChildrenResponse>(ct)
                ?? throw new InvalidOperationException("Graph: leere Antwort beim Auflisten des Produktordners.");
            foreach (var item in children.Value ?? [])
            {
                if (item.File is null || string.IsNullOrEmpty(item.Id) || string.IsNullOrEmpty(item.Name))
                    continue;
                fileCount++;
                var match = patterns.FirstOrDefault(p => p.Patterns.Any(r => r.IsMatch(item.Name)));
                if (match.Patterns is not null)
                    documents.Add(new DocumentRef(match.Kind, Source, item.Id, item.Name));
            }

            url = children.NextLink;
        }

        if (url is not null)
            logger.LogWarning("SharePoint {Hersteller} {Modell}: Auflistung nach {PageCount} Seiten abgebrochen, weitere Dateien nicht berücksichtigt",
                hersteller, modell, MaxPages);

        logger.LogInformation("SharePoint-Produktunterlagen: {Hersteller} {Modell}, {FileCount} Dateien, {DocumentCount} zugeordnet",
            hersteller, modell, fileCount, documents.Count);
        if (fileCount > documents.Count)
            logger.LogDebug("SharePoint {Hersteller} {Modell}: {UnmatchedCount} Dateien passen zu keinem Muster", hersteller, modell, fileCount - documents.Count);
        return documents;
    }

    /// <summary>Ordnerpfad aus Wurzel, Hersteller und Modell: Namen bereinigt, jedes Segment URL-kodiert.</summary>
    public static string FolderPath(string root, string hersteller, string modell)
    {
        var segments = root.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat([SanitizeName(hersteller), SanitizeName(modell)]);
        return string.Join('/', segments.Select(Uri.EscapeDataString));
    }

    /// <summary>
    /// SharePoint-Ordnernamen dürfen u. a. <c>/ \ : * ? " &lt; &gt; | # %</c> nicht enthalten; die Zeichen werden zu <c>-</c>.
    /// Leerraum am Rand und Punkte am Ende entfallen.
    /// </summary>
    public static string SanitizeName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
            sb.Append(c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' or '#' or '%' || char.IsControl(c) ? '-' : c);
        return sb.ToString().Trim().TrimEnd('.');
    }

    internal static void EnsureSuccess(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
            return;
        // Nur Status, nie Body oder Pfad (Hersteller/Modell stehen im Pfad, der Body kann Details enthalten).
        var hint = response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            ? " – Zugriff verweigert: Graph-App-Registrierung und Sites-Leserecht prüfen"
            : string.Empty;
        throw new HttpRequestException($"Graph/SharePoint: HTTP {(int)response.StatusCode}{hint}", null, response.StatusCode);
    }

    private sealed record ChildrenResponse(
        List<DriveItem>? Value,
        [property: JsonPropertyName("@odata.nextLink")] string? NextLink);

    private sealed record DriveItem(string? Id, string? Name, object? File);
}
