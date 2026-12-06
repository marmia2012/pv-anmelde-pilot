using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Datasheets;
using PvAutopilot.Core.Processes;
using PvAutopilot.Host.Endpoints;
using PvAutopilot.Infrastructure.Jobs;
using PvAutopilot.Tests.Core;

namespace PvAutopilot.Tests.Host;

/// <summary><c>/admin/products/datasheet-values</c> über einen echten lokalen Kestrel; der Speicher ist ein Fake.</summary>
public sealed class AdminDatasheetValuesEndpointTests : IAsyncLifetime
{
    private const string AdminKey = "test-admin-key";
    private static readonly DateTimeOffset Later = TestData.Now.AddDays(3);

    private readonly FilteringStore _store = new();
    private readonly FixedTime _time = new(Later);
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Admin:ApiKey"] = AdminKey });
        var h = new ProcessHarness();
        var rig = new PvAutopilot.Tests.Sources.HubSpot.HubSpotRig();
        builder.Services.AddSingleton(new PvAutopilot.Sources.HubSpot.HubSpotStructureReader(rig.Api, PvAutopilot.Tests.Sources.HubSpot.HubSpotRig.Wrap(rig.Options),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<PvAutopilot.Sources.HubSpot.HubSpotStructureReader>.Instance));
        builder.Services.AddSingleton<IProductDatasheetStore>(_store);
        builder.Services.AddSingleton<TimeProvider>(_time);
        // Die übrigen Admin-Routen brauchen ihre Dienste nur zur Laufzeit; Attrappen, damit das Routing aufgebaut werden kann.
        builder.Services.AddSingleton<IProcessStore>(h.Store);
        builder.Services.AddSingleton(h.Handler());
        builder.Services.AddSingleton<IProcessScheduler>(h.Scheduler);
        builder.Services.AddSingleton<PvAutopilot.Core.Submission.ISubmissionLedger>(h.Ledger);
        builder.Services.AddSingleton(new PvAutopilot.Core.Notifications.AuditLog([]));
        builder.Services.AddSingleton<IProcessRunLock>(new FakeRunLock());

        _app = builder.Build();
        _app.MapAdminEndpoints();
        await _app.StartAsync();

        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        _client = new HttpClient { BaseAddress = new Uri(address) };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    private Task<HttpResponseMessage> Send(HttpMethod method, string url, string? json = null, string? key = AdminKey)
    {
        var request = new HttpRequestMessage(method, url);
        if (key is not null)
            request.Headers.Add("X-Admin-Key", key);
        if (json is not null)
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return _client.SendAsync(request);
    }

    private ProductDatasheetValues Seed(string hersteller = "H", string modell = "WR", DatasheetOrigin origin = DatasheetOrigin.Ki)
    {
        var entry = new ProductDatasheetValues
        {
            Id = Guid.NewGuid(), Hersteller = hersteller, Modell = modell, DatasheetHash = Guid.NewGuid().ToString("N"), Origin = origin,
            AiModel = origin == DatasheetOrigin.Ki ? "gpt-test" : null, Produktart = ProductKind.Wechselrichter,
            Values = new DatasheetValues { ScheinleistungKva = 8m, Phasen = 3, UmrichterTyp = "alt" },
            CreatedAt = TestData.Now, UpdatedAt = TestData.Now,
        };
        _store.Entries.Add(entry);
        return entry;
    }

    // ---- Auth ----

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task Without_or_with_wrong_admin_key_every_route_is_unauthorized_and_nothing_changes(string method)
    {
        var entry = Seed();
        var url = method == "GET" ? "/admin/products/datasheet-values" : $"/admin/products/datasheet-values/{entry.Id}";
        var body = method == "PUT" ? "{\"phasen\":1}" : null;

        using var none = await Send(new HttpMethod(method), url, body, key: null);
        using var wrong = await Send(new HttpMethod(method), url, body, key: "falsch");

        Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        var kept = Assert.Single(_store.Entries);
        Assert.Equal(DatasheetOrigin.Ki, kept.Origin);
        Assert.Equal(3, kept.Values.Phasen);
        Assert.Equal(0, _store.Saves);
    }

    // ---- GET ----

    [Fact]
    public async Task Get_lists_all_entries_with_origin_model_and_values()
    {
        Seed();
        Seed("H2", "Akku", DatasheetOrigin.Manuell);

        using var response = await Send(HttpMethod.Get, "/admin/products/datasheet-values");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        Assert.Equal(2, list.Count);
        var ki = list.Single(e => e.GetProperty("hersteller").GetString() == "H");
        Assert.Equal("ki", ki.GetProperty("herkunft").GetString());
        Assert.Equal("gpt-test", ki.GetProperty("aiModel").GetString());
        Assert.Equal(8m, ki.GetProperty("values").GetProperty("scheinleistungKva").GetDecimal());
        var manuell = list.Single(e => e.GetProperty("hersteller").GetString() == "H2");
        Assert.Equal("manuell", manuell.GetProperty("herkunft").GetString());
    }

    [Fact]
    public async Task Get_filters_by_hersteller_and_modell()
    {
        Seed("H", "WR");
        Seed("H", "Akku");
        Seed("X", "WR");

        var byHersteller = await List("?hersteller=H");
        var byBoth = await List("?hersteller=H&modell=Akku");
        var byNone = await List("?hersteller=Gibtsnicht");

        Assert.Equal(2, byHersteller.Count);
        Assert.Equal("Akku", Assert.Single(byBoth).GetProperty("modell").GetString());
        Assert.Empty(byNone);
    }

    private async Task<List<JsonElement>> List(string query)
    {
        using var response = await Send(HttpMethod.Get, "/admin/products/datasheet-values" + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
    }

    // ---- PUT ----

    [Fact]
    public async Task Put_replaces_all_values_sets_origin_manual_clears_the_ai_model_and_stamps_the_time()
    {
        var entry = Seed();

        using var response = await Send(HttpMethod.Put, $"/admin/products/datasheet-values/{entry.Id}",
            "{\"scheinleistungKva\":10.5,\"phasen\":1,\"kopplung\":\"Dc\",\"inselnetzfaehig\":true}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(DatasheetOrigin.Manuell, entry.Origin);
        Assert.Null(entry.AiModel);
        Assert.Equal(Later, entry.UpdatedAt);
        Assert.Equal(TestData.Now, entry.CreatedAt);
        Assert.Equal(10.5m, entry.Values.ScheinleistungKva);
        Assert.Equal(1, entry.Values.Phasen);
        Assert.Equal(Speicherkopplung.Dc, entry.Values.Kopplung);
        Assert.True(entry.Values.Inselnetzfaehig);
        Assert.Null(entry.Values.UmrichterTyp); // frühere Werte werden ersetzt, nicht gemischt
        Assert.Equal(1, _store.Saves);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("manuell", json.GetProperty("herkunft").GetString());
        Assert.Equal(entry.Id, json.GetProperty("id").GetGuid());
    }

    [Theory]
    [InlineData("{\"phasen\":5}")]
    [InlineData("{\"phasen\":0}")]
    [InlineData("{\"scheinleistungKva\":-1}")]
    [InlineData("{\"wirkleistungKw\":-0.1}")]
    [InlineData("{\"bemessungsstromA\":-3}")]
    [InlineData("{\"uGroesserV\":-253}")]
    [InlineData("{\"nutzbareKapazitaetKwh\":-1}")]
    [InlineData("{\"verschiebungsfaktor\":0}")]
    [InlineData("{\"verschiebungsfaktor\":1.2}")]
    public async Task Put_rejects_implausible_values_with_400_and_changes_nothing(string json)
    {
        var entry = Seed();

        using var response = await Send(HttpMethod.Put, $"/admin/products/datasheet-values/{entry.Id}", json);

        Assert.True(HttpStatusCode.BadRequest == response.StatusCode, await response.Content.ReadAsStringAsync());
        Assert.Contains("error", await response.Content.ReadAsStringAsync());
        Assert.Equal(DatasheetOrigin.Ki, entry.Origin);
        Assert.Equal(8m, entry.Values.ScheinleistungKva);
        Assert.Equal(0, _store.Saves);
    }

    [Theory]
    [InlineData("{\"phasen\":1,\"verschiebungsfaktor\":1}")]
    [InlineData("{\"phasen\":2,\"verschiebungsfaktor\":0.8}")]
    [InlineData("{}")]
    public async Task Put_accepts_boundary_values(string json)
    {
        var entry = Seed();

        using var response = await Send(HttpMethod.Put, $"/admin/products/datasheet-values/{entry.Id}", json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(DatasheetOrigin.Manuell, entry.Origin);
    }

    [Fact]
    public async Task Put_for_an_unknown_id_is_404_and_saves_nothing()
    {
        Seed();

        using var response = await Send(HttpMethod.Put, $"/admin/products/datasheet-values/{Guid.NewGuid()}", "{\"phasen\":1}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, _store.Saves);
    }

    // ---- DELETE ----

    [Fact]
    public async Task Delete_removes_the_entry_with_204_and_only_that_entry()
    {
        var entry = Seed();
        var other = Seed("H", "Anderes");

        using var response = await Send(HttpMethod.Delete, $"/admin/products/datasheet-values/{entry.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(other.Id, Assert.Single(_store.Entries).Id);
    }

    [Fact]
    public async Task Delete_for_an_unknown_id_is_404()
    {
        var entry = Seed();

        using var response = await Send(HttpMethod.Delete, $"/admin/products/datasheet-values/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Single(_store.Entries);
        Assert.Equal(entry.Id, _store.Entries[0].Id);
    }

    [Fact]
    public async Task Non_guid_id_is_not_routed()
    {
        using var response = await Send(HttpMethod.Delete, "/admin/products/datasheet-values/keine-guid");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- Validate direkt ----

    [Fact]
    public void Validate_returns_null_for_empty_values_and_a_message_otherwise()
    {
        Assert.Null(AdminDatasheetValues.Validate(new DatasheetValues()));
        Assert.NotNull(AdminDatasheetValues.Validate(new DatasheetValues { Phasen = 4 }));
        Assert.NotNull(AdminDatasheetValues.Validate(new DatasheetValues { Verschiebungsfaktor = 0m }));
        Assert.Null(AdminDatasheetValues.Validate(new DatasheetValues { Verschiebungsfaktor = 1m, Phasen = 2 }));
    }

    private sealed class FilteringStore : IProductDatasheetStore
    {
        public List<ProductDatasheetValues> Entries { get; } = [];
        public int Saves { get; private set; }

        public Task<IReadOnlyList<ProductDatasheetValues>> FindByProductAsync(string hersteller, string modell, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ProductDatasheetValues>>(Entries.Where(e => e.Hersteller == hersteller && e.Modell == modell).ToList());

        public Task<ProductDatasheetValues> AddOrGetAsync(ProductDatasheetValues entry, CancellationToken ct)
        {
            Entries.Add(entry);
            return Task.FromResult(entry);
        }

        public Task<IReadOnlyList<ProductDatasheetValues>> ListAsync(string? hersteller, string? modell, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ProductDatasheetValues>>(Entries
                .Where(e => string.IsNullOrWhiteSpace(hersteller) || e.Hersteller == hersteller)
                .Where(e => string.IsNullOrWhiteSpace(modell) || e.Modell == modell).ToList());

        public Task<ProductDatasheetValues?> GetAsync(Guid id, CancellationToken ct) => Task.FromResult(Entries.FirstOrDefault(e => e.Id == id));

        public Task SaveAsync(ProductDatasheetValues entry, CancellationToken ct)
        {
            Saves++;
            return Task.CompletedTask;
        }

        public Task<bool> DeleteAsync(Guid id, CancellationToken ct) => Task.FromResult(Entries.RemoveAll(e => e.Id == id) > 0);
    }
}
