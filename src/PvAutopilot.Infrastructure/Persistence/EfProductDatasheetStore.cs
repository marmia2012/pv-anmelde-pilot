using Microsoft.EntityFrameworkCore;
using PvAutopilot.Core.Datasheets;

namespace PvAutopilot.Infrastructure.Persistence;

/// <summary><see cref="IProductDatasheetStore"/> auf der Tabelle <c>product_datasheet_values</c>.</summary>
public sealed class EfProductDatasheetStore(AutopilotDbContext db) : IProductDatasheetStore
{
    public async Task<IReadOnlyList<ProductDatasheetValues>> FindByProductAsync(string hersteller, string modell, CancellationToken ct) =>
        await db.DatasheetValues.AsNoTracking().Where(e => e.Hersteller == hersteller && e.Modell == modell).ToListAsync(ct);

    public async Task<ProductDatasheetValues> AddOrGetAsync(ProductDatasheetValues entry, CancellationToken ct)
    {
        db.DatasheetValues.Add(entry);
        try
        {
            await db.SaveChangesAsync(ct);
            return entry;
        }
        catch (DbUpdateException)
        {
            // Wahrscheinlich Unique-Konflikt (paralleler Lauf war schneller): den vorhandenen Eintrag lesen. Gibt es keinen,
            // war es ein anderer Fehler.
            db.Entry(entry).State = EntityState.Detached;
            return await db.DatasheetValues.AsNoTracking()
                       .FirstOrDefaultAsync(e => e.Hersteller == entry.Hersteller && e.Modell == entry.Modell && e.DatasheetHash == entry.DatasheetHash, ct)
                   ?? throw new InvalidOperationException("Datenblattwerte konnten nicht gespeichert werden.");
        }
    }

    public async Task<IReadOnlyList<ProductDatasheetValues>> ListAsync(string? hersteller, string? modell, CancellationToken ct)
    {
        var query = db.DatasheetValues.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(hersteller))
            query = query.Where(e => e.Hersteller == hersteller);
        if (!string.IsNullOrWhiteSpace(modell))
            query = query.Where(e => e.Modell == modell);
        return await query.OrderBy(e => e.Hersteller).ThenBy(e => e.Modell).ThenBy(e => e.CreatedAt).ToListAsync(ct);
    }

    public Task<ProductDatasheetValues?> GetAsync(Guid id, CancellationToken ct) =>
        db.DatasheetValues.SingleOrDefaultAsync(e => e.Id == id, ct);

    public Task SaveAsync(ProductDatasheetValues entry, CancellationToken ct) => db.SaveChangesAsync(ct);

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct) =>
        await db.DatasheetValues.Where(e => e.Id == id).ExecuteDeleteAsync(ct) > 0;
}
