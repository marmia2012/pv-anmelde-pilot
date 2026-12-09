using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.DataCard;

namespace PvAutopilot.Core.Sources;

public sealed class DocumentContentOptions
{
    public const string SectionName = "Documents";
    public const long DefaultMaxBytes = 25L * 1024 * 1024;

    /// <summary>Größtes Dokument, das abgerufen wird (Bytes). Größere Dokumente sind ein fachliches Problem.</summary>
    public long MaxBytes { get; set; } = DefaultMaxBytes;
}

/// <summary>Das Dokument ist größer als <see cref="DocumentContentOptions.MaxBytes"/>. Fachliches Problem, kein Retry. Enthält nie Referenz oder Dateiname.</summary>
public sealed class DocumentTooLargeException(DocumentKind kind, string source, long maxBytes)
    : Exception($"Dokument ({kind}, Quelle {source}) ist größer als {maxBytes / (1024 * 1024)} MB")
{
    public DocumentKind Kind { get; } = kind;
    public string DocumentSource { get; } = source;
}

/// <summary>
/// Das Dokument konnte nicht abgerufen werden (Quelle unbekannt, Datei fehlt, Signatur abgelaufen). Beim Versand ein technischer Fehler
/// (Retry); beim Auslesen optionaler Datenblattwerte nur ein Hinweis (Werte bleiben leer). Enthält nie Referenz oder Dateiname.
/// </summary>
public sealed class DocumentUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Liest Antwortinhalte höchstens bis zu einer Größe; schützt Quellen davor, riesige Dateien in den Speicher zu laden.</summary>
public static class BoundedContent
{
    /// <exception cref="DocumentTooLargeException">Inhalt größer als <paramref name="maxBytes"/>.</exception>
    public static async Task<byte[]> ReadAsync(HttpContent content, DocumentKind kind, string source, long maxBytes, CancellationToken ct)
    {
        if (content.Headers.ContentLength is { } length && length > maxBytes)
            throw new DocumentTooLargeException(kind, source, maxBytes);

        await using var stream = await content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > maxBytes)
                throw new DocumentTooLargeException(kind, source, maxBytes);
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    public static string ContentTypeFromFileName(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".pdf" => "application/pdf",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".json" => "application/json",
            _ => "application/octet-stream",
        };
}

/// <summary>
/// Wählt anhand von <see cref="DocumentRef.Source"/> die passende <see cref="IDocumentContentSource"/> und prüft das
/// Größenlimit. Unbekannte Quelle → <see cref="DocumentUnavailableException"/> (technisch). Log: Quelle, Dokumentart, Größe –
/// nie Referenz oder Dateiname.
/// </summary>
public sealed class DocumentContentResolver(
    IEnumerable<IDocumentContentSource> sources,
    IOptions<DocumentContentOptions> options,
    ILogger<DocumentContentResolver> logger) : IDocumentContentResolver
{
    public async Task<DocumentContent> GetContentAsync(DocumentRef document, CancellationToken ct)
    {
        var source = sources.FirstOrDefault(s => s.Sources.Contains(document.Source, StringComparer.Ordinal))
            ?? throw new DocumentUnavailableException($"Dokumentquelle „{document.Source}“ ist unbekannt (Dokumentart {document.Kind})");

        var content = await source.GetContentAsync(document, ct);
        var max = options.Value.MaxBytes;
        if (content.Bytes.LongLength > max)
            throw new DocumentTooLargeException(document.Kind, document.Source, max);

        logger.LogInformation("Dokument abgerufen: Quelle {DocumentSource}, Art {DocumentKind}, {Bytes} Bytes",
            document.Source, document.Kind, content.Bytes.Length);
        return content;
    }
}
