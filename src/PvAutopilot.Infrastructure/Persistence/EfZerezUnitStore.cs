using Microsoft.EntityFrameworkCore;
using PvAutopilot.Core.Registry;

namespace PvAutopilot.Infrastructure.Persistence;

/// <summary><see cref="IZerezUnitStore"/> auf der Tabelle <c>zerez_units</c> (Cache je ZEREZ-ID, Muster wie <see cref="EfProductDatasheetStore"/>).</summary>
public sealed class EfZerezUnitStore(AutopilotDbContext db) : IZerezUnitStore
{
    /// <summary>Spaltenlänge der ZEREZ-ID.</summary>
    public const int MaxIdLength = 100;

    public Task<ZerezUnitEntry?> FindAsync(string zerezId, CancellationToken ct)
    {
        var id = Normalize(zerezId);
        return db.ZerezUnits.AsNoTracking().FirstOrDefaultAsync(e => e.ZerezId == id, ct);
    }

    public async Task<ZerezUnitEntry> AddOrGetAsync(ZerezUnitEntry entry, CancellationToken ct)
    {
        entry.ZerezId = Normalize(entry.ZerezId);
        db.ZerezUnits.Add(entry);
        try
        {
            await db.SaveChangesAsync(ct);
            return entry;
        }
        catch (DbUpdateException ex) when (EfProductDatasheetStore.IsUniqueViolation(ex))
        {
            // Paralleler Lauf war schneller: den vorhandenen Eintrag lesen. Andere Datenbankfehler laufen weiter.
            db.Entry(entry).State = EntityState.Detached;
            return await db.ZerezUnits.AsNoTracking().FirstOrDefaultAsync(e => e.ZerezId == entry.ZerezId, ct)
                   ?? throw new InvalidOperationException("ZEREZ-Einheit konnte nicht gespeichert werden.");
        }
    }

    public async Task<IReadOnlyList<ZerezUnitEntry>> ListAsync(string? zerezId, CancellationToken ct)
    {
        var query = db.ZerezUnits.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(zerezId))
        {
            var id = Normalize(zerezId);
            query = query.Where(e => e.ZerezId == id);
        }
        return await query.OrderBy(e => e.ZerezId).ToListAsync(ct);
    }

    public Task<ZerezUnitEntry?> GetAsync(Guid id, CancellationToken ct) => db.ZerezUnits.SingleOrDefaultAsync(e => e.Id == id, ct);

    public Task SaveAsync(ZerezUnitEntry entry, CancellationToken ct) => db.SaveChangesAsync(ct);

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct) =>
        await db.ZerezUnits.Where(e => e.Id == id).ExecuteDeleteAsync(ct) > 0;

    /// <summary>Gleiche Normalisierung für Schreiben und Suchen: trimmen, auf <see cref="MaxIdLength"/> Zeichen kürzen.</summary>
    internal static string Normalize(string zerezId)
    {
        var id = zerezId.Trim();
        return id.Length <= MaxIdLength ? id : id[..MaxIdLength];
    }
}
