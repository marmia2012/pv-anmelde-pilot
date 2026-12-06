using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Datasheets;
using PvAutopilot.Core.Sources;
using LogCapture = PvAutopilot.Tests.Sources.HubSpot.CapturingLogger<PvAutopilot.Core.Datasheets.DatasheetValueService>;

namespace PvAutopilot.Tests.Core;

public class DatasheetValueServiceTests
{
    private static readonly DocumentRef Datasheet = new(DocumentKind.Datenblatt, "reonic-catalog", "https://files.example/a.pdf", "wr.pdf");

    private readonly FakeContentResolver _documents = new() { Bytes = [1, 2, 3] };
    private readonly FakeReader _reader = new();
    private readonly InMemoryDatasheetStore _store = new();
    private readonly LogCapture _log = new();
    private readonly FixedTime _time = new(TestData.Now);

    private DatasheetValueService Service(IProductDatasheetStore? store = null) =>
        new(_documents, _reader, store ?? _store, _time, _log);

    private static string Hash(params byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private Task<DatasheetLookup> Get(ProductKind kind = ProductKind.Wechselrichter) =>
        Service().GetAsync(kind, "Hersteller B", "WR 8K", Datasheet, default);

    private Task<ProductDatasheetValues> Seed(string hash, DatasheetOrigin origin, decimal kva) =>
        _store.AddOrGetAsync(new ProductDatasheetValues
        {
            Id = Guid.NewGuid(), Hersteller = "Hersteller B", Modell = "WR 8K", DatasheetHash = hash, Origin = origin,
            Values = new DatasheetValues { ScheinleistungKva = kva }, CreatedAt = TestData.Now, UpdatedAt = TestData.Now,
        }, default);

    [Fact]
    public async Task Cache_hit_with_same_hash_does_not_call_the_reader()
    {
        await Seed(Hash(1, 2, 3), DatasheetOrigin.Ki, 8m);

        var lookup = await Get();

        Assert.Equal(0, _reader.Calls);
        Assert.Equal(8m, lookup.Values.ScheinleistungKva);
        Assert.Equal(DatasheetOrigin.Ki, lookup.Origin);
    }

    [Fact]
    public async Task New_hash_calls_the_reader_and_stores_the_result_with_model_and_time()
    {
        _reader.Result = new DatasheetReadResult(new DatasheetValues { ScheinleistungKva = 10m, Phasen = 3 }, "gpt-test");

        var lookup = await Get(ProductKind.Speicher);

        Assert.Equal(1, _reader.Calls);
        Assert.Equal(ProductKind.Speicher, _reader.LastRequest!.Kind);
        Assert.Equal("Hersteller B", _reader.LastRequest.Hersteller);
        Assert.Equal([1, 2, 3], _reader.LastPdf);
        Assert.Equal(10m, lookup.Values.ScheinleistungKva);
        Assert.Equal(DatasheetOrigin.Ki, lookup.Origin);
        var stored = Assert.Single(await _store.ListAsync(null, null, default));
        Assert.Equal(Hash(1, 2, 3), stored.DatasheetHash);
        Assert.Equal("gpt-test", stored.AiModel);
        Assert.Equal(DatasheetOrigin.Ki, stored.Origin);
        Assert.Equal(ProductKind.Speicher, stored.Produktart);
        Assert.Equal(TestData.Now, stored.CreatedAt);
    }

    [Fact]
    public async Task Second_call_with_same_datasheet_is_served_from_the_cache()
    {
        _reader.Result = new DatasheetReadResult(new DatasheetValues { ScheinleistungKva = 10m }, "gpt-test");

        await Get();
        var second = await Get();

        Assert.Equal(1, _reader.Calls);
        Assert.Equal(10m, second.Values.ScheinleistungKva);
    }

    [Fact]
    public async Task Changed_datasheet_hash_reads_again_and_keeps_the_old_entry()
    {
        await Seed(Hash(9, 9), DatasheetOrigin.Ki, 5m);
        _reader.Result = new DatasheetReadResult(new DatasheetValues { ScheinleistungKva = 12m }, "gpt-test");

        var lookup = await Get();

        Assert.Equal(1, _reader.Calls);
        Assert.Equal(12m, lookup.Values.ScheinleistungKva);
        Assert.Equal(2, (await _store.ListAsync(null, null, default)).Count);
    }

    [Fact]
    public async Task Manual_entry_wins_without_calling_the_reader_even_for_a_new_hash_and_warns()
    {
        await Seed(Hash(9, 9), DatasheetOrigin.Manuell, 7m);
        _reader.Result = new DatasheetReadResult(new DatasheetValues { ScheinleistungKva = 99m }, "gpt-test");

        var lookup = await Get();

        Assert.Equal(0, _reader.Calls);
        Assert.Equal(7m, lookup.Values.ScheinleistungKva);
        Assert.Equal(DatasheetOrigin.Manuell, lookup.Origin);
        Assert.Single(await _store.ListAsync(null, null, default));
        Assert.Contains(_log.Messages, m => m.StartsWith("Warning") && m.Contains("manuelle Werte prüfen"));
    }

    [Fact]
    public async Task Manual_entry_with_the_same_hash_gives_no_warning()
    {
        await Seed(Hash(1, 2, 3), DatasheetOrigin.Manuell, 7m);

        var lookup = await Get();

        Assert.Equal(DatasheetOrigin.Manuell, lookup.Origin);
        Assert.DoesNotContain(_log.Messages, m => m.StartsWith("Warning"));
    }

    [Fact]
    public async Task Manual_entry_wins_over_a_cached_ki_entry_with_the_same_hash()
    {
        await Seed(Hash(1, 2, 3), DatasheetOrigin.Ki, 5m);
        await Seed(Hash(4), DatasheetOrigin.Manuell, 7m);

        var lookup = await Get();

        Assert.Equal(7m, lookup.Values.ScheinleistungKva);
        Assert.Equal(DatasheetOrigin.Manuell, lookup.Origin);
    }

    [Fact]
    public async Task Result_without_model_is_empty_and_not_stored()
    {
        _reader.Result = DatasheetReadResult.NotRead;

        var lookup = await Get();

        Assert.Null(lookup.Origin);
        Assert.Equal(0, lookup.Values.FoundCount);
        Assert.Empty(await _store.ListAsync(null, null, default));
        Assert.Null(lookup.Problem);
    }

    [Fact]
    public async Task Permanent_reader_failure_gives_the_problem_and_is_not_stored()
    {
        _reader.Result = DatasheetReadResult.Failed("OpenAI HTTP 401");

        var lookup = await Get();

        Assert.Equal("OpenAI HTTP 401", lookup.Problem);
        Assert.Null(lookup.Origin);
        Assert.Equal(0, lookup.Values.FoundCount);
        Assert.Empty(await _store.ListAsync(null, null, default));
    }

    [Fact]
    public async Task Not_stored_result_is_retried_on_the_next_call()
    {
        _reader.Result = DatasheetReadResult.NotRead;
        await Get();
        _reader.Result = new DatasheetReadResult(new DatasheetValues { Phasen = 1 }, "gpt-test");

        var lookup = await Get();

        Assert.Equal(2, _reader.Calls);
        Assert.Equal(1, lookup.Values.Phasen);
    }

    [Fact]
    public async Task The_null_reader_never_stores_anything()
    {
        var service = new DatasheetValueService(_documents, new NullDatasheetReader(), _store, _time, _log);

        var lookup = await service.GetAsync(ProductKind.Wechselrichter, "H", "M", Datasheet, default);

        Assert.Null(lookup.Origin);
        Assert.Empty(await _store.ListAsync(null, null, default));
    }

    [Fact]
    public async Task Parallel_conflict_on_add_returns_the_existing_entry_instead_of_failing()
    {
        _reader.Result = new DatasheetReadResult(new DatasheetValues { ScheinleistungKva = 10m }, "gpt-mine");
        var winner = new ProductDatasheetValues
        {
            Id = Guid.NewGuid(), Hersteller = "Hersteller B", Modell = "WR 8K", DatasheetHash = Hash(1, 2, 3), Origin = DatasheetOrigin.Ki,
            Values = new DatasheetValues { ScheinleistungKva = 11m }, AiModel = "gpt-other", CreatedAt = TestData.Now, UpdatedAt = TestData.Now,
        };

        var lookup = await Service(new ConflictStore(winner)).GetAsync(ProductKind.Wechselrichter, "Hersteller B", "WR 8K", Datasheet, default);

        Assert.Equal(11m, lookup.Values.ScheinleistungKva);
    }

    [Fact]
    public async Task Too_large_datasheet_exception_passes_through_and_reader_is_not_called()
    {
        _documents.Throw = new DocumentTooLargeException(DocumentKind.Datenblatt, "reonic-catalog", 1024);

        await Assert.ThrowsAsync<DocumentTooLargeException>(() => Get());

        Assert.Equal(0, _reader.Calls);
    }

    [Fact]
    public async Task Log_contains_product_but_no_document_reference()
    {
        await Seed(Hash(1, 2, 3), DatasheetOrigin.Ki, 8m);

        await Get();

        Assert.DoesNotContain("files.example", _log.All);
    }

    [Fact]
    public async Task Different_product_with_same_datasheet_bytes_is_cached_separately()
    {
        await Seed(Hash(1, 2, 3), DatasheetOrigin.Ki, 8m);
        _reader.Result = new DatasheetReadResult(new DatasheetValues { ScheinleistungKva = 6m }, "gpt-test");

        var lookup = await Service().GetAsync(ProductKind.Wechselrichter, "Hersteller B", "WR 6K", Datasheet, default);

        Assert.Equal(1, _reader.Calls);
        Assert.Equal(6m, lookup.Values.ScheinleistungKva);
    }

    internal sealed class FakeContentResolver : IDocumentContentResolver
    {
        public byte[] Bytes { get; set; } = [];
        public Exception? Throw { get; set; }
        public int Calls { get; private set; }

        public Task<DocumentContent> GetContentAsync(DocumentRef document, CancellationToken ct)
        {
            Calls++;
            if (Throw is not null)
                throw Throw;
            return Task.FromResult(new DocumentContent(Bytes, "application/pdf", document.FileName));
        }
    }

    internal sealed class FakeReader : IDatasheetReader
    {
        public DatasheetReadResult Result { get; set; } = DatasheetReadResult.NotRead;
        public int Calls { get; private set; }
        public DatasheetRequest? LastRequest { get; private set; }
        public byte[]? LastPdf { get; private set; }

        public Task<DatasheetReadResult> ReadAsync(DatasheetRequest request, byte[] pdf, CancellationToken ct)
        {
            Calls++;
            LastRequest = request;
            LastPdf = pdf;
            return Task.FromResult(Result);
        }
    }

    /// <summary>Simuliert den Unique-Konflikt: Der Eintrag eines parallelen Laufs liegt schon vor, <c>AddOrGetAsync</c> liefert ihn.</summary>
    private sealed class ConflictStore(ProductDatasheetValues winner) : IProductDatasheetStore
    {
        public Task<IReadOnlyList<ProductDatasheetValues>> FindByProductAsync(string hersteller, string modell, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ProductDatasheetValues>>([]);
        public Task<ProductDatasheetValues> AddOrGetAsync(ProductDatasheetValues entry, CancellationToken ct) => Task.FromResult(winner);
        public Task<IReadOnlyList<ProductDatasheetValues>> ListAsync(string? hersteller, string? modell, CancellationToken ct) => throw new NotSupportedException();
        public Task<ProductDatasheetValues?> GetAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task SaveAsync(ProductDatasheetValues entry, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
    }
}
