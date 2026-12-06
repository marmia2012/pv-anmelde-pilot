using System.Net;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Sources;

namespace PvAutopilot.Sources.SharePoint;

/// <summary>
/// Ruft SharePoint-Dateien ab (Quelle <see cref="SharePointProductDocumentSource.Source"/>, <see cref="DocumentRef.Reference"/> =
/// Drive-Item-ID). Graph antwortet mit einer Weiterleitung auf eine vorab signierte URL; das Bearer-Token geht dabei nicht an den
/// Ziel-Host (<see cref="GraphAuthHandler"/>, .NET entfernt den Header bei Host-Wechsel).
/// </summary>
public sealed class SharePointDocumentContentSource(
    HttpClient http,
    IOptions<SharePointOptions> sharePoint,
    IOptions<DocumentContentOptions> documents) : IDocumentContentSource
{
    public IReadOnlyCollection<string> Sources { get; } = [SharePointProductDocumentSource.Source];

    public async Task<DocumentContent> GetContentAsync(DocumentRef document, CancellationToken ct)
    {
        var o = sharePoint.Value;
        if (!o.IsSharePointConfigured)
            throw new DocumentUnavailableException("SharePoint ist nicht konfiguriert (SharePoint:DriveId).");

        var max = documents.Value.MaxBytes;
        var url = $"drives/{Uri.EscapeDataString(o.DriveId.Trim())}/items/{Uri.EscapeDataString(document.Reference)}/content";
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new DocumentUnavailableException($"SharePoint-Datei nicht gefunden (Art {document.Kind})");
        SharePointProductDocumentSource.EnsureSuccess(response);

        var bytes = await BoundedContent.ReadAsync(response.Content, document.Kind, document.Source, max, ct);
        var contentType = response.Content.Headers.ContentType?.MediaType is { Length: > 0 } type && type != "application/octet-stream"
            ? type
            : BoundedContent.ContentTypeFromFileName(document.FileName);
        return new DocumentContent(bytes, contentType, document.FileName);
    }
}
