using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PvAutopilot.Core.Datasheets;
using PvAutopilot.Infrastructure.Persistence;

namespace PvAutopilot.Tests.Infrastructure;

/// <summary><see cref="EfProductDatasheetStore"/> gegen In-Memory-SQLite; nur die Tabelle <c>product_datasheet_values</c> wird angelegt.</summary>
public sealed class EfProductDatasheetStoreTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public EfProductDatasheetStoreTests()
    {
        _connection.Open();
        using var command = _connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE product_datasheet_values (
                "Id" TEXT NOT NULL PRIMARY KEY, "Hersteller" TEXT NOT NULL, "Modell" TEXT NOT NULL, "Produktart" TEXT NOT NULL,
                "DatasheetHash" TEXT NOT NULL, "Values" TEXT NOT NULL, "Origin" TEXT NOT NULL, "AiModel" TEXT NULL,
                "CreatedAt" TEXT NOT NULL, "UpdatedAt" TEXT NOT NULL);
            CREATE UNIQUE INDEX ux_ds ON product_datasheet_values ("Hersteller", "Modell", "DatasheetHash");
            """;
        command.ExecuteNonQuery();
    }

    public void Dispose() => _connection.Dispose();

    private AutopilotDbContext Db() => new(new DbContextOptionsBuilder<AutopilotDbContext>().UseSqlite(_connection).Options);

    private static ProductDatasheetValues Entry(decimal kva, string hash = "h1", string modell = "WR") => new()
    {
        Id = Guid.NewGuid(), Hersteller = "H", Modell = modell, DatasheetHash = hash, Origin = DatasheetOrigin.Ki, AiModel = "m",
        Values = new DatasheetValues { ScheinleistungKva = kva, Kopplung = PvAutopilot.Core.DataCard.Speicherkopplung.Dc },
        CreatedAt = TestData.Now, UpdatedAt = TestData.Now,
    };

    [Fact]
    public async Task Values_round_trip_through_json()
    {
        using (var db = Db())
            await new EfProductDatasheetStore(db).AddOrGetAsync(Entry(8.5m), default);

        using var read = Db();
        var loaded = Assert.Single(await new EfProductDatasheetStore(read).FindByProductAsync("H", "WR", default));
        Assert.Equal(8.5m, loaded.Values.ScheinleistungKva);
        Assert.Equal(PvAutopilot.Core.DataCard.Speicherkopplung.Dc, loaded.Values.Kopplung);
    }

    [Fact]
    public async Task Parallel_conflict_returns_the_existing_entry_instead_of_throwing()
    {
        var first = Entry(8m);
        using (var db = Db())
            await new EfProductDatasheetStore(db).AddOrGetAsync(first, default);

        using var second = Db();
        var result = await new EfProductDatasheetStore(second).AddOrGetAsync(Entry(99m), default);

        Assert.Equal(first.Id, result.Id);
        Assert.Equal(8m, result.Values.ScheinleistungKva);
        using var check = Db();
        Assert.Single(await new EfProductDatasheetStore(check).FindByProductAsync("H", "WR", default));
    }

    [Fact]
    public async Task Same_product_with_other_hash_is_a_separate_entry()
    {
        using var db = Db();
        var store = new EfProductDatasheetStore(db);
        await store.AddOrGetAsync(Entry(8m, "h1"), default);
        await store.AddOrGetAsync(Entry(9m, "h2"), default);

        Assert.Equal(2, (await store.FindByProductAsync("H", "WR", default)).Count);
    }

    [Fact]
    public async Task Delete_removes_and_reports_missing()
    {
        var entry = Entry(8m);
        using var db = Db();
        var store = new EfProductDatasheetStore(db);
        await store.AddOrGetAsync(entry, default);

        Assert.True(await store.DeleteAsync(entry.Id, default));
        Assert.False(await store.DeleteAsync(entry.Id, default));
        Assert.Empty(await store.FindByProductAsync("H", "WR", default));
    }

    [Fact]
    public async Task Other_database_errors_are_not_treated_as_a_conflict()
    {
        var broken = Entry(8m);
        broken.DatasheetHash = null!; // NOT NULL verletzt, kein Unique-Konflikt

        using var db = Db();
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => new EfProductDatasheetStore(db).AddOrGetAsync(broken, default));

        Assert.False(EfProductDatasheetStore.IsUniqueViolation(ex));
    }

    [Fact]
    public async Task Overlong_names_are_cut_to_the_column_length_and_found_with_the_same_long_name()
    {
        var hersteller = new string('H', 250);
        var modell = new string('M', 230);
        var entry = Entry(8m, modell: modell);
        entry.Hersteller = hersteller;

        using (var db = Db())
            await new EfProductDatasheetStore(db).AddOrGetAsync(entry, default);

        using var read = Db();
        var store = new EfProductDatasheetStore(read);
        var loaded = Assert.Single(await store.FindByProductAsync(hersteller, modell, default));
        Assert.Equal(EfProductDatasheetStore.MaxNameLength, loaded.Hersteller.Length);
        Assert.Equal(EfProductDatasheetStore.MaxNameLength, loaded.Modell.Length);
    }

    [Fact]
    public async Task Conflict_with_overlong_names_returns_the_existing_entry()
    {
        var modell = new string('M', 230);
        var first = Entry(8m, modell: modell);
        using (var db = Db())
            await new EfProductDatasheetStore(db).AddOrGetAsync(first, default);

        using var second = Db();
        var result = await new EfProductDatasheetStore(second).AddOrGetAsync(Entry(99m, modell: modell), default);

        Assert.Equal(first.Id, result.Id);
    }
}
