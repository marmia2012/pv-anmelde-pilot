using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Sources;

namespace PvAutopilot.Core.Datasheets;

/// <param name="Origin"><c>null</c>, wenn keine Werte vorliegen (Reader deaktiviert, Antwort nicht verwertbar, dauerhafter Fehler).</param>
/// <param name="Problem">Grund für fehlende Werte, den ein Mensch kennen sollte (siehe <see cref="DatasheetReadResult.Problem"/>).</param>
public sealed record DatasheetLookup(DatasheetValues Values, DatasheetOrigin? Origin, string? Problem = null)
{
    public static DatasheetLookup Empty { get; } = new(new DatasheetValues(), null);
}

/// <summary>
/// Liefert die Datenblattwerte eines Produkts: manuelle Werte gewinnen immer, sonst Cache-Treffer je (Hersteller, Modell,
/// SHA-256 des Datenblatts), sonst Auslesen per <see cref="IDatasheetReader"/> und Speichern.
/// </summary>
public sealed class DatasheetValueService(
    IDocumentContentResolver documents,
    IDatasheetReader reader,
    IProductDatasheetStore store,
    TimeProvider time,
    ILogger<DatasheetValueService> logger)
{
    /// <exception cref="DocumentTooLargeException">Datenblatt über dem Größenlimit.</exception>
    /// <exception cref="DocumentUnavailableException">Datenblatt nicht abrufbar (Link tot, abgelaufen, keine https-URL).</exception>
    public async Task<DatasheetLookup> GetAsync(ProductKind kind, string hersteller, string modell, DocumentRef datasheet, CancellationToken ct)
    {
        var content = await documents.GetContentAsync(datasheet, ct);
        var hash = Convert.ToHexStringLower(SHA256.HashData(content.Bytes));

        var entries = await store.FindByProductAsync(hersteller, modell, ct);

        // Manuelle Werte gewinnen immer und werden nie von der KI überschrieben – auch nicht bei neuem Datenblatt.
        if (entries.Where(e => e.Origin == DatasheetOrigin.Manuell).OrderByDescending(e => e.UpdatedAt).FirstOrDefault() is { } manual)
        {
            if (manual.DatasheetHash != hash)
                logger.LogWarning("Datenblatt geändert, manuelle Werte prüfen: {Hersteller} {Modell}", hersteller, modell);
            return new DatasheetLookup(manual.Values, DatasheetOrigin.Manuell);
        }

        if (entries.FirstOrDefault(e => e.DatasheetHash == hash) is { } cached)
        {
            logger.LogDebug("Datenblattwerte aus dem Cache: {Hersteller} {Modell}, {ValueCount} Werte", hersteller, modell, cached.Values.FoundCount);
            return new DatasheetLookup(cached.Values, cached.Origin);
        }

        var read = await reader.ReadAsync(new DatasheetRequest(hersteller, modell, kind), content.Bytes, ct);
        if (read.Model is null)
        {
            // Nichts gelesen (auch bei dauerhaftem Fehler): nicht speichern, damit ein späterer Lauf es erneut versucht.
            return read.Problem is null ? DatasheetLookup.Empty : DatasheetLookup.Empty with { Problem = read.Problem };
        }

        var now = time.GetUtcNow();
        var saved = await store.AddOrGetAsync(new ProductDatasheetValues
        {
            Id = Guid.NewGuid(),
            Hersteller = hersteller,
            Modell = modell,
            Produktart = kind,
            DatasheetHash = hash,
            Values = read.Values,
            Origin = DatasheetOrigin.Ki,
            AiModel = read.Model,
            CreatedAt = now,
            UpdatedAt = now,
        }, ct);
        return new DatasheetLookup(saved.Values, saved.Origin);
    }
}
