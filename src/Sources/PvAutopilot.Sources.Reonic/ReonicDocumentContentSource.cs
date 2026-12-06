using Microsoft.Extensions.Options;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Sources;
using PvAutopilot.Sources.Reonic.Api;
using PvAutopilot.Sources.Reonic.Mapping;

namespace PvAutopilot.Sources.Reonic;

/// <summary>
/// Ruft Reonic-Dokumente ab: Katalog-Datenblätter (<c>reonic-catalog</c>), Checklisten-Anhänge (<c>reonic-checklist</c>) und das
/// unterschriebene Auftrags-PDF (<c>reonic-signature</c>). <see cref="DocumentRef.Reference"/> ist eine (signierte) URL; der Abruf
/// läuft über den <see cref="ReonicFileDownloader"/> ohne API-Key.
/// </summary>
public sealed class ReonicDocumentContentSource(ReonicFileDownloader downloader, IOptions<DocumentContentOptions> options)
    : IDocumentContentSource
{
    public IReadOnlyCollection<string> Sources { get; } =
        [ComponentMapper.DocumentSource, ChecklistMapper.DocumentSource, ReonicSignedOrderSource.DocumentSource];

    public async Task<DocumentContent> GetContentAsync(DocumentRef document, CancellationToken ct)
    {
        var max = options.Value.MaxBytes;
        var result = await downloader.FetchAsync(document.Reference, max, ct);
        return result.Status switch
        {
            FileFetchStatus.Ok => new DocumentContent(result.Content!, BoundedContent.ContentTypeFromFileName(document.FileName), document.FileName),
            FileFetchStatus.TooLarge => throw new DocumentTooLargeException(document.Kind, document.Source, max),
            _ => throw new DocumentUnavailableException(
                $"Reonic-Dokument nicht abrufbar (Quelle {document.Source}, Art {document.Kind}): Datei fehlt, Signatur abgelaufen oder URL ungültig"),
        };
    }
}
