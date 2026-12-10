using Microsoft.Extensions.Logging.Abstractions;
using PvAutopilot.Core.Registry;
using PvAutopilot.Sources.Reonic;
using PvAutopilot.Sources.Reonic.Api;
using PvAutopilot.Sources.Reonic.Mapping;
using PvAutopilot.Sources.Zerez;

namespace PvAutopilot.Tests.Sources.Zerez;

public class ZerezIdExtractorTests
{
    private static readonly ReonicLineItem Item = new("c", "v", "inverter", "WR", "Marke", 1, ArticleNumber: "LINE-1", Description: "Zertifikat ID: E-123/45 gültig");
    private static readonly ReonicComponent Component = new("c", "v", "WR", "Marke", "inverter", "item", null, null,
        ArticleNumber: " ART-9 ", Gtin: "4012345678901", TechnicalInfo: "ZEREZ E-777");

    [Fact]
    public void Default_is_the_catalog_article_number_trimmed()
    {
        Assert.Equal("ART-9", new ZerezIdExtractor(new ZerezIdOptions()).Extract(Item, Component));
    }

    [Fact]
    public void Article_number_falls_back_to_the_line_item()
    {
        Assert.Equal("LINE-1", new ZerezIdExtractor(new ZerezIdOptions()).Extract(Item, Component with { ArticleNumber = null }));
    }

    [Theory]
    [InlineData(ZerezIdField.Gtin, null, "4012345678901")]
    [InlineData(ZerezIdField.TechnicalInfo, @"ZEREZ (?<id>E-\d+)", "E-777")]
    [InlineData(ZerezIdField.Description, @"ID: (\S+)", "E-123/45")]
    [InlineData(ZerezIdField.Description, @"Nummer: (\S+)", null)]
    public void Field_and_pattern_select_the_id(ZerezIdField field, string? pattern, string? expected)
    {
        var extractor = new ZerezIdExtractor(new ZerezIdOptions { Field = field, Pattern = pattern ?? string.Empty });

        Assert.Equal(expected, extractor.Extract(Item, Component));
    }

    [Fact]
    public void Empty_field_gives_null_and_invalid_pattern_is_detected()
    {
        Assert.Null(new ZerezIdExtractor(new ZerezIdOptions { Field = ZerezIdField.Gtin }).Extract(Item, Component with { Gtin = " " }));
        Assert.False(ZerezIdExtractor.IsValidPattern("("));
        Assert.True(ZerezIdExtractor.IsValidPattern(""));
    }
}

public class ZerezUnitParserTests
{
    [Theory]
    [InlineData("8,5 kW", "Power", 8.5)]
    [InlineData("8500 W", "Power", 8.5)]
    [InlineData("1.234,5 W", "Power", 1.2345)]
    [InlineData("10 kVA", "Power", 10.0)]
    [InlineData("230 V", "Voltage", 230.0)]
    [InlineData("12,5 A", "Current", 12.5)]
    [InlineData("500 mA", "Current", 0.5)]
    [InlineData("0", "Power", null)]
    [InlineData("n/a", "Power", null)]
    [InlineData("", "Power", null)]
    public void Numbers_are_converted_to_base_units(string text, string quantity, double? expected)
    {
        var parsed = ZerezUnitParser.ParseNumber(text, Enum.Parse<ZerezUnitParser.Quantity>(quantity));

        Assert.Equal(expected is null ? null : (decimal)expected, parsed);
    }

    [Fact]
    public void Selectors_are_placeholders_until_recorded()
    {
        Assert.False(ZerezSelectors.IsRecorded);
    }
}

public class UnitRegisterServiceTests
{
    private sealed class CountingRegister(RegisteredUnit? unit, bool active = true) : IUnitRegister
    {
        public int Calls { get; private set; }
        public bool IsActive => active;

        public Task<RegisteredUnit?> FindAsync(string zerezId, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(unit);
        }
    }

    private static UnitRegisterService Service(CountingRegister register, InMemoryStore store) =>
        new(register, store, TimeProvider.System, NullLogger<UnitRegisterService>.Instance);

    private static RegisteredUnit Unit(decimal kva) => new() { MaxScheinleistungKva = kva, Hersteller = "H" };

    [Fact]
    public async Task Second_lookup_comes_from_the_cache_without_calling_the_reader()
    {
        var register = new CountingRegister(Unit(8m));
        var service = Service(register, new InMemoryStore());

        var first = await service.GetAsync(" E-1 ", default);
        var second = await service.GetAsync("E-1", default);

        Assert.Equal(1, register.Calls);
        Assert.Equal(8m, second!.Unit.MaxScheinleistungKva);
        Assert.Equal(UnitOrigin.Register, first!.Origin);
    }

    [Fact]
    public async Task Manual_correction_wins_and_not_found_is_not_cached()
    {
        var store = new InMemoryStore();
        await store.AddOrGetAsync(new ZerezUnitEntry { Id = Guid.NewGuid(), ZerezId = "E-2", Unit = Unit(5m), Origin = UnitOrigin.Manuell }, default);
        var register = new CountingRegister(null);
        var service = Service(register, store);

        Assert.Equal(UnitOrigin.Manuell, (await service.GetAsync("E-2", default))!.Origin);
        Assert.Null(await service.GetAsync("E-3", default));
        Assert.Null(await service.GetAsync("E-3", default));
        Assert.Equal(2, register.Calls);
        Assert.Null(await store.FindAsync("E-3", default));
    }

    [Fact]
    public async Task Inactive_reader_is_never_called_and_empty_id_is_ignored()
    {
        var register = new CountingRegister(Unit(1m), active: false);
        var service = Service(register, new InMemoryStore());

        Assert.Null(await service.GetAsync("E-4", default));
        Assert.Null(await service.GetAsync("  ", default));
        Assert.Equal(0, register.Calls);
    }

    private sealed class InMemoryStore : IZerezUnitStore
    {
        private readonly List<ZerezUnitEntry> _entries = [];

        public Task<ZerezUnitEntry?> FindAsync(string zerezId, CancellationToken ct) => Task.FromResult(_entries.FirstOrDefault(e => e.ZerezId == zerezId));

        public Task<ZerezUnitEntry> AddOrGetAsync(ZerezUnitEntry entry, CancellationToken ct)
        {
            var existing = _entries.FirstOrDefault(e => e.ZerezId == entry.ZerezId);
            if (existing is null)
                _entries.Add(entry);
            return Task.FromResult(existing ?? entry);
        }

        public Task<IReadOnlyList<ZerezUnitEntry>> ListAsync(string? zerezId, CancellationToken ct) => Task.FromResult<IReadOnlyList<ZerezUnitEntry>>(_entries);
        public Task<ZerezUnitEntry?> GetAsync(Guid id, CancellationToken ct) => Task.FromResult(_entries.FirstOrDefault(e => e.Id == id));
        public Task SaveAsync(ZerezUnitEntry entry, CancellationToken ct) => Task.CompletedTask;
        public Task<bool> DeleteAsync(Guid id, CancellationToken ct) => Task.FromResult(_entries.RemoveAll(e => e.Id == id) > 0);
    }
}
