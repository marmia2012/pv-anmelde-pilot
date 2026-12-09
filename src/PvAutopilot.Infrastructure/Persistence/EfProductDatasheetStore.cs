using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using PvAutopilot.Core.Datasheets;

namespace PvAutopilot.Infrastructure.Persistence;

/// <summary>
/// <see cref="IProductDatasheetStore"/> auf der Tabelle <c>product_datasheet_values</c>. Hersteller und Modell werden beim Schreiben
/// und beim Suchen gleich normalisiert (auf <see cref="MaxNameLength"/> Zeichen gekürzt), damit überlange Katalognamen weder am
/// Spaltenlimit scheitern noch den Cache verfehlen.
/// </summary>
public sealed class EfProductDatasheetStore(AutopilotDbContext db) : IProductDatasheetStore
{
    /// <summary>Spaltenlänge von Hersteller und Modell (siehe <see cref="AutopilotDbContext"/>).</summary>
    public const int MaxNameLength = 200;

    /// <summary>Postgres: unique_violation.</summary>
    private const string UniqueViolationSqlState = "23505";

    /// <summary>SQLite (Tests): SQLITE_CONSTRAINT_UNIQUE.</summary>
    private const int SqliteConstraintUnique = 2067;

    public async Task<IReadOnlyList<ProductDatasheetValues>> FindByProductAsync(string hersteller, string modell, CancellationToken ct)
    {
        var h = NormalizeName(hersteller);
        var m = NormalizeName(modell);
        return await db.DatasheetValues.AsNoTracking().Where(e => e.Hersteller == h && e.Modell == m).ToListAsync(ct);
    }

    public async Task<ProductDatasheetValues> AddOrGetAsync(ProductDatasheetValues entry, CancellationToken ct)
    {
        entry.Hersteller = NormalizeName(entry.Hersteller);
        entry.Modell = NormalizeName(entry.Modell);
        db.DatasheetValues.Add(entry);
        try
        {
            await db.SaveChangesAsync(ct);
            return entry;
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // Paralleler Lauf war schneller: den vorhandenen Eintrag lesen. Andere Datenbankfehler laufen weiter.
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
        {
            var h = NormalizeName(hersteller);
            query = query.Where(e => e.Hersteller == h);
        }
        if (!string.IsNullOrWhiteSpace(modell))
        {
            var m = NormalizeName(modell);
            query = query.Where(e => e.Modell == m);
        }
        return await query.OrderBy(e => e.Hersteller).ThenBy(e => e.Modell).ThenBy(e => e.CreatedAt).ToListAsync(ct);
    }

    public Task<ProductDatasheetValues?> GetAsync(Guid id, CancellationToken ct) =>
        db.DatasheetValues.SingleOrDefaultAsync(e => e.Id == id, ct);

    public Task SaveAsync(ProductDatasheetValues entry, CancellationToken ct) => db.SaveChangesAsync(ct);

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct) =>
        await db.DatasheetValues.Where(e => e.Id == id).ExecuteDeleteAsync(ct) > 0;

    /// <summary>Gleiche Normalisierung für Schreiben und Suchen: auf <see cref="MaxNameLength"/> Zeichen kürzen.</summary>
    internal static string NormalizeName(string name) => name.Length <= MaxNameLength ? name : name[..MaxNameLength];

    /// <summary>
    /// Nur eine Verletzung des Unique-Index ist ein Konflikt paralleler Läufe: Postgres SqlState <c>23505</c>; SQLite (Tests)
    /// erweiterter Fehlercode 2067 (per Reflexion, damit die Instanz kein SQLite-Paket braucht).
    /// </summary>
    internal static bool IsUniqueViolation(DbUpdateException ex) => ex.InnerException is DbException db
        && (db.SqlState == UniqueViolationSqlState
            || db.GetType().GetProperty("SqliteExtendedErrorCode")?.GetValue(db) is SqliteConstraintUnique);
}
