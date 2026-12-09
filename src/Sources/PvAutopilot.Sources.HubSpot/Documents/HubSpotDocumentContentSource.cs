using System.Net;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Sources;
using PvAutopilot.Sources.HubSpot.Api;

namespace PvAutopilot.Sources.HubSpot.Documents;

/// <summary>
/// Ruft Dateien aus HubSpot-Dateien ab (Quelle <see cref="VollmachtFinder.Source"/>, <see cref="DocumentRef.Reference"/> = Datei-ID).
/// Die signierte URL kommt vom <see cref="HubSpotApiClient"/>; geladen wird mit einem eigenen HttpClient <b>ohne</b> Bearer-Token,
/// damit das HubSpot-Token nicht an den Download-Host geht.
/// </summary>
public sealed class HubSpotDocumentContentSource(
    HubSpotApiClient api,
    HubSpotFileDownloader downloader,
    IOptions<DocumentContentOptions> options) : IDocumentContentSource
{
    public IReadOnlyCollection<string> Sources { get; } = [VollmachtFinder.Source];

    public async Task<DocumentContent> GetContentAsync(DocumentRef document, CancellationToken ct)
    {
        var max = options.Value.MaxBytes;
        var signed = await api.GetFileSignedUrlAsync(document.Reference, ct);
        if (signed?.Url is not { Length: > 0 } url || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new DocumentUnavailableException($"HubSpot-Datei nicht abrufbar (Art {document.Kind}): Datei fehlt oder keine Download-URL");
        if (signed.Size is { } size && size > max)
            throw new DocumentTooLargeException(document.Kind, document.Source, max);

        var (status, bytes) = await downloader.DownloadAsync(uri, document.Kind, document.Source, max, ct);
        if (status is HttpStatusCode.NotFound or HttpStatusCode.Forbidden or HttpStatusCode.Gone)
            throw new DocumentUnavailableException($"HubSpot-Datei nicht abrufbar (Art {document.Kind}): HTTP {(int)status}");
        return new DocumentContent(bytes!, BoundedContent.ContentTypeFromFileName(document.FileName), document.FileName);
    }
}

/// <summary>Lädt signierte HubSpot-Datei-URLs. Eigener HttpClient ohne Authorization-Header; Fehlermeldungen enthalten nie die URL.</summary>
public sealed class HubSpotFileDownloader(HttpClient http)
{
    public const string HttpClientName = "hubspot-signed-files";

    /// <returns>Status und Inhalt; bei 403/404/410 ist der Inhalt <c>null</c>. Andere Fehler werfen (Retry).</returns>
    public async Task<(HttpStatusCode Status, byte[]? Content)> DownloadAsync(
        Uri url, DocumentKind kind, string source, long maxBytes, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden or HttpStatusCode.Gone)
            return (response.StatusCode, null);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"HubSpot-Datei (signierte URL): HTTP {(int)response.StatusCode}", null, response.StatusCode);
        return (response.StatusCode, await BoundedContent.ReadAsync(response.Content, kind, source, maxBytes, ct));
    }
}
