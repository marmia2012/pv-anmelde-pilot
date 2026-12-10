using Microsoft.Extensions.Logging;

namespace PvAutopilot.Core.Registry;

/// <summary>
/// Lesender Zugriff auf das öffentliche ZEREZ-Register (Instanz: Browser-Automatisierung, <c>PvAutopilot.Sources.Zerez</c>).
/// Kein Login, nie schreibend.
/// </summary>
public interface IUnitRegister
{
    /// <summary>
    /// <c>false</c>, solange der Leser nicht eingerichtet ist (z. B. Selektoren nicht aufgenommen): Die Datenkarte nimmt dann
    /// Katalog und KI-Datenblatt, ohne zu warnen.
    /// </summary>
    bool IsActive { get; }

    /// <returns>Die Einheit oder <c>null</c>, wenn sie nicht gefunden wurde bzw. der Leser nicht aktiv ist. Technische Fehler werfen.</returns>
    Task<RegisteredUnit?> FindAsync(string zerezId, CancellationToken ct);
}

/// <summary>Standard ohne Register-Anbindung: aus. <c>AddZerez()</c> ersetzt ihn.</summary>
public sealed class NullUnitRegister : IUnitRegister
{
    public bool IsActive => false;

    public Task<RegisteredUnit?> FindAsync(string zerezId, CancellationToken ct) => Task.FromResult<RegisteredUnit?>(null);
}

/// <summary>Woher die Werte einer Einheit stammen: aus dem Register gelesen oder von Hand korrigiert.</summary>
public enum UnitOrigin { Register, Manuell }

/// <summary>Zwischengespeicherte Einheit (Tabelle <c>zerez_units</c>), eindeutig je <see cref="ZerezId"/>.</summary>
public sealed class ZerezUnitEntry
{
    public Guid Id { get; set; }
    public required string ZerezId { get; set; }
    public RegisteredUnit Unit { get; set; } = null!;
    public UnitOrigin Origin { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Ablage der ZEREZ-Einheiten (Instanz: Postgres).</summary>
public interface IZerezUnitStore
{
    Task<ZerezUnitEntry?> FindAsync(string zerezId, CancellationToken ct);

    /// <summary>Legt den Eintrag an; gibt es die ZEREZ-ID schon (paralleler Lauf), wird der vorhandene zurückgegeben.</summary>
    Task<ZerezUnitEntry> AddOrGetAsync(ZerezUnitEntry entry, CancellationToken ct);

    Task<IReadOnlyList<ZerezUnitEntry>> ListAsync(string? zerezId, CancellationToken ct);
    Task<ZerezUnitEntry?> GetAsync(Guid id, CancellationToken ct);
    Task SaveAsync(ZerezUnitEntry entry, CancellationToken ct);

    /// <returns><c>false</c>, wenn es den Eintrag nicht gibt.</returns>
    Task<bool> DeleteAsync(Guid id, CancellationToken ct);
}

public sealed record UnitLookup(RegisteredUnit Unit, UnitOrigin Origin);

/// <summary>
/// Liefert die Einheit zu einer ZEREZ-ID: Cache (auch manuell korrigierte Einträge) vor dem Leser. Nicht gefundene Einheiten
/// werden nicht gespeichert; ein späterer Lauf versucht es erneut. Löschen im Admin-Endpunkt erzwingt neues Lesen.
/// </summary>
public sealed class UnitRegisterService(
    IUnitRegister register,
    IZerezUnitStore store,
    TimeProvider time,
    ILogger<UnitRegisterService> logger)
{
    public bool IsActive => register.IsActive;

    public async Task<UnitLookup?> GetAsync(string zerezId, CancellationToken ct)
    {
        var id = Normalize(zerezId);
        if (id.Length == 0)
            return null;

        if (await store.FindAsync(id, ct) is { } cached)
        {
            logger.LogDebug("ZEREZ-Einheit aus dem Cache: {ZerezId} ({Herkunft})", id, cached.Origin);
            return new UnitLookup(cached.Unit, cached.Origin);
        }

        if (!register.IsActive)
            return null;

        var unit = await register.FindAsync(id, ct);
        if (unit is null)
        {
            logger.LogInformation("ZEREZ-Einheit nicht gefunden: {ZerezId}", id);
            return null;
        }

        var now = time.GetUtcNow();
        var saved = await store.AddOrGetAsync(new ZerezUnitEntry
        {
            Id = Guid.NewGuid(),
            ZerezId = id,
            Unit = unit with { ZerezId = id },
            Origin = UnitOrigin.Register,
            CreatedAt = now,
            UpdatedAt = now,
        }, ct);
        return new UnitLookup(saved.Unit, saved.Origin);
    }

    /// <summary>Längste gespeicherte ZEREZ-ID (Spaltenlänge im Cache).</summary>
    public const int MaxIdLength = 100;

    /// <summary>Getrimmte, auf <see cref="MaxIdLength"/> gekürzte ID; die einzige Normalisierung für Cache-Schlüssel, Speichern und Suchbegriff.</summary>
    public static string Normalize(string? zerezId)
    {
        var id = zerezId?.Trim() ?? string.Empty;
        return id.Length <= MaxIdLength ? id : id[..MaxIdLength];
    }
}
