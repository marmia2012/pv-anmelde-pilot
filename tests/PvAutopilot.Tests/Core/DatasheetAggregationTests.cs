using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Datasheets;
using PvAutopilot.Core.Notifications;
using PvAutopilot.Core.Processes;
using PvAutopilot.Core.Processes.Steps;
using PvAutopilot.Core.Sources;

namespace PvAutopilot.Tests.Core;

public class DatasheetAggregationTests
{
    private static readonly DocumentRef Sheet = new(DocumentKind.Datenblatt, "reonic-catalog", "https://files.example/x.pdf", "x.pdf");

    private CrmProjectData _crm = new()
    {
        PlanningProjectId = "reonic-1",
        Anlagenbetreiber = TestData.Card().Anlagenbetreiber,
        Anlagenadresse = TestData.Card().Anlagenadresse,
        Errichter = TestData.Card().Errichter,
    };

    private PlanningData _plan = new()
    {
        Installationsart = Installationsart.Neuerrichtung,
        Hauptzaehlernummer = "1ESY0000000001",
        Module = [new ModulPosition("H", "Modul", 450, 20)],
        Wechselrichter = [new WechselrichterPosition("Hersteller B", "WR 8K", null, 8000, 1, null, null, Sheet)],
    };

    private readonly ByModelReader _reader = new();
    private readonly InMemoryDatasheetStore _store = new();
    private readonly DatasheetValueServiceTests.FakeContentResolver _documents = new() { Bytes = [1] };

    private NabDataCardAggregator Aggregator(bool withDatasheets = true) =>
        new(new Crm(_crm), new Planning(_plan), new NoProductDocuments(), Options.Create(new ErrichterOptions()),
            withDatasheets
                ? new DatasheetValueService(_documents, _reader, _store, new FixedTime(TestData.Now), NullLogger<DatasheetValueService>.Instance)
                : null);

    private async Task<NabDataCard> Card(bool withDatasheets = true) => (await Aggregator(withDatasheets).AggregateAsync("crm-1", default)).Card!;

    [Fact]
    public async Task Empty_catalog_fields_are_filled_from_the_datasheet_and_marked_as_ki()
    {
        _reader.Values["WR 8K"] = new DatasheetValues { ScheinleistungKva = 8.8m, Phasen = 3, BemessungsstromA = 12.7m, Verschiebungsfaktor = 0.8m, UGroesserV = 253m };

        var wr = Assert.Single((await Card()).Wechselrichter);

        Assert.Equal(8.8m, wr.ScheinleistungKva);
        Assert.Equal(3, wr.Phasen);
        Assert.Equal(12.7m, wr.BemessungsstromA);
        Assert.Equal(0.8m, wr.Verschiebungsfaktor);
        Assert.Equal(253m, wr.UGroesserV);
        Assert.Equal(DatasheetOrigin.Ki, wr.WerteHerkunft);
    }

    [Fact]
    public async Task Existing_catalog_values_for_scheinleistung_and_phasen_are_kept()
    {
        _plan = _plan with { Wechselrichter = [new WechselrichterPosition("Hersteller B", "WR 8K", null, 8000, 1, 7m, 1, Sheet)] };
        _reader.Values["WR 8K"] = new DatasheetValues { ScheinleistungKva = 99m, Phasen = 3, BemessungsstromA = 5m };

        var wr = Assert.Single((await Card()).Wechselrichter);

        Assert.Equal(7m, wr.ScheinleistungKva);
        Assert.Equal(1, wr.Phasen);
        Assert.Equal(5m, wr.BemessungsstromA); // nicht aus dem Katalog: kommt vom Datenblatt
    }

    [Fact]
    public async Task Manual_values_are_marked_as_manuell()
    {
        await _store.AddOrGetAsync(new ProductDatasheetValues
        {
            Id = Guid.NewGuid(), Hersteller = "Hersteller B", Modell = "WR 8K", DatasheetHash = "alt", Origin = DatasheetOrigin.Manuell,
            Values = new DatasheetValues { ScheinleistungKva = 8m }, CreatedAt = TestData.Now, UpdatedAt = TestData.Now,
        }, default);

        var wr = Assert.Single((await Card()).Wechselrichter);

        Assert.Equal(DatasheetOrigin.Manuell, wr.WerteHerkunft);
        Assert.Equal(0, _reader.Calls);
    }

    [Fact]
    public async Task Nothing_found_means_no_origin()
    {
        _reader.Values["WR 8K"] = new DatasheetValues();

        var wr = Assert.Single((await Card()).Wechselrichter);

        Assert.Null(wr.WerteHerkunft);
        Assert.Null(wr.ScheinleistungKva);
    }

    [Fact]
    public async Task Speicher_gets_datasheet_values_and_catalog_kopplung_is_kept()
    {
        _plan = _plan with { Speicher = new Batteriespeicher("S", "Akku", 10m, Speicherkopplung.Ac, Sheet) };
        _reader.Values["Akku"] = new DatasheetValues
        {
            NutzbareKapazitaetKwh = 9.5m, Phasen = 1, Inselnetzfaehig = true, UmrichterHersteller = "U", UmrichterTyp = "T",
            ScheinleistungKva = 5m, WirkleistungKw = 4.6m, BemessungsstromA = 20m, Verschiebungsfaktor = 0.9m, Kopplung = Speicherkopplung.Dc,
        };

        var s = (await Card()).Speicher!;

        Assert.Equal(Speicherkopplung.Ac, s.Kopplung);
        Assert.Equal(9.5m, s.NutzbareKapazitaetKwh);
        Assert.Equal(1, s.Phasen);
        Assert.True(s.Inselnetzfaehig);
        Assert.Equal("U", s.UmrichterHersteller);
        Assert.Equal("T", s.UmrichterTyp);
        Assert.Equal(5m, s.ScheinleistungKva);
        Assert.Equal(4.6m, s.WirkleistungKw);
        Assert.Equal(20m, s.BemessungsstromA);
        Assert.Equal(0.9m, s.Verschiebungsfaktor);
        Assert.Equal(DatasheetOrigin.Ki, s.WerteHerkunft);
    }

    [Fact]
    public async Task Empty_catalog_kopplung_is_taken_from_the_datasheet()
    {
        _plan = _plan with { Speicher = new Batteriespeicher("S", "Akku", 10m, null, Sheet) };
        _reader.Values["Akku"] = new DatasheetValues { Kopplung = Speicherkopplung.Dc };

        Assert.Equal(Speicherkopplung.Dc, (await Card()).Speicher!.Kopplung);
    }

    [Fact]
    public async Task Hybrid_device_with_the_same_datasheet_is_read_only_once()
    {
        _plan = _plan with
        {
            Wechselrichter = [new WechselrichterPosition("Hybrid GmbH", "Hybrid 10", null, 10000, 1, null, null, Sheet)],
            Speicher = new Batteriespeicher("Hybrid GmbH", "Hybrid 10", 10m, Speicherkopplung.Dc, Sheet),
        };
        _reader.Values["Hybrid 10"] = new DatasheetValues { ScheinleistungKva = 10m, NutzbareKapazitaetKwh = 9m };

        var card = await Card();

        Assert.Equal(1, _reader.Calls);
        Assert.Equal(1, _documents.Calls);
        Assert.Equal(10m, card.Wechselrichter[0].ScheinleistungKva);
        Assert.Equal(9m, card.Speicher!.NutzbareKapazitaetKwh);
    }

    [Fact]
    public async Task Device_that_is_inverter_and_storage_is_read_as_hybrid_with_all_fields()
    {
        _plan = _plan with
        {
            Wechselrichter = [new WechselrichterPosition("Hybrid GmbH", "AIO 10", null, 10000, 1, null, null, Sheet)],
            Speicher = new Batteriespeicher("Hybrid GmbH", "AIO 10", 10m, Speicherkopplung.Dc, Sheet),
        };
        _reader.Values["AIO 10"] = new DatasheetValues { ScheinleistungKva = 10m, NutzbareKapazitaetKwh = 9m, Inselnetzfaehig = true };

        var card = await Card();

        Assert.Equal([ProductKind.Hybrid], _reader.Kinds);
        Assert.Equal(ProductKind.Hybrid, Assert.Single(await _store.ListAsync(null, null, default)).Produktart);
        Assert.True(card.Speicher!.Inselnetzfaehig);
    }

    [Fact]
    public async Task Separate_inverter_and_storage_keep_their_own_kinds()
    {
        _plan = _plan with { Speicher = new Batteriespeicher("S", "Akku", 10m, Speicherkopplung.Ac, Sheet) };
        _reader.Values["WR 8K"] = new DatasheetValues { ScheinleistungKva = 8m };
        _reader.Values["Akku"] = new DatasheetValues { NutzbareKapazitaetKwh = 9m };

        await Card();

        Assert.Equal([ProductKind.Wechselrichter, ProductKind.Speicher], _reader.Kinds);
    }

    // ---- Optionale Werte blockieren nicht ----

    [Fact]
    public async Task Unavailable_datasheet_leaves_values_empty_with_a_warning_and_the_card_is_complete()
    {
        _documents.Throw = new DocumentUnavailableException("Reonic-Dokument nicht abrufbar: https://files.example/x.pdf");

        var result = await Aggregator().AggregateAsync("crm-1", default);

        Assert.True(result.IsComplete);
        var warning = Assert.Single(result.Warnings);
        Assert.Contains("Hersteller B WR 8K", warning);
        Assert.DoesNotContain("files.example", warning);
        Assert.Null(result.Card!.Wechselrichter[0].BemessungsstromA);
        Assert.Null(result.Card.Wechselrichter[0].WerteHerkunft);
    }

    [Fact]
    public async Task Permanent_reader_failure_leaves_values_empty_with_one_warning_per_product_and_nothing_is_cached()
    {
        _plan = _plan with
        {
            Wechselrichter = [new("H", "A", null, 5000, 1, null, null, Sheet), new("H", "A", null, 5000, 1, null, null, Sheet)],
        };
        _reader.Failure = DatasheetReadResult.Failed("OpenAI HTTP 401 – OpenAI:ApiKey und OpenAI:Model prüfen");

        var result = await Aggregator().AggregateAsync("crm-1", default);

        Assert.True(result.IsComplete);
        var warning = Assert.Single(result.Warnings);
        Assert.Contains("OpenAI HTTP 401", warning);
        Assert.Contains("H A", warning);
        Assert.Equal(1, _reader.Calls);
        Assert.Empty(await _store.ListAsync(null, null, default));
    }

    [Fact]
    public async Task Transient_reader_error_is_still_a_technical_error()
    {
        _reader.Throw = new HttpRequestException("OpenAI Responses API: HTTP 503", null, System.Net.HttpStatusCode.ServiceUnavailable);

        await Assert.ThrowsAsync<HttpRequestException>(() => Aggregator().AggregateAsync("crm-1", default));
    }

    [Fact]
    public async Task Step_continues_and_records_the_warnings_in_the_audit_log()
    {
        _documents.Throw = new DocumentUnavailableException("weg");
        var audit = new RecordingAudit();
        var step = new AggregateDataCardStep(Aggregator(), new RecordingArchive(), new FixedTime(TestData.Now), new AuditLog([audit]));
        var process = new AnmeldeProcess("crm-1", TestData.Now);

        var outcome = await step.ExecuteAsync(process, default);

        Assert.IsType<StepResult.ContinueResult>(outcome);
        Assert.Equal(ProcessState.DataCardAggregated, process.State);
        var evt = Assert.Single(audit.Events, e => e.Type == "datacard-warning");
        Assert.Contains("Hersteller B WR 8K", evt.Message);
    }

    [Fact]
    public async Task Two_inverters_of_the_same_model_are_read_once_and_different_models_separately()
    {
        _plan = _plan with
        {
            Wechselrichter =
            [
                new("H", "A", null, 5000, 1, null, null, Sheet), new("H", "A", null, 5000, 1, null, null, Sheet), new("H", "B", null, 6000, 1, null, null, Sheet),
            ],
        };
        _reader.Values["A"] = new DatasheetValues { ScheinleistungKva = 5m };
        _reader.Values["B"] = new DatasheetValues { ScheinleistungKva = 6m };

        await Card();

        Assert.Equal(2, _reader.Calls);
    }

    [Fact]
    public async Task Too_large_datasheet_is_reported_as_missing_field_and_the_card_is_still_built()
    {
        _documents.Throw = new DocumentTooLargeException(DocumentKind.Datenblatt, "reonic-catalog", 1);

        var result = await Aggregator().AggregateAsync("crm-1", default);

        Assert.NotNull(result.Card);
        Assert.False(result.IsComplete);
        var message = Assert.Single(result.MissingFields, m => m.Contains("zu groß"));
        Assert.Contains("Hersteller B WR 8K", message);
        Assert.DoesNotContain("files.example", message);
        Assert.Null(result.Card!.Wechselrichter[0].ScheinleistungKva);
    }

    [Fact]
    public async Task Product_without_datasheet_is_left_untouched_and_nothing_is_fetched()
    {
        _plan = _plan with { Wechselrichter = [new WechselrichterPosition("H", "WR", null, 8000, 1, 8m, 3)] };

        var wr = Assert.Single((await Card()).Wechselrichter);

        Assert.Equal(0, _documents.Calls);
        Assert.Null(wr.WerteHerkunft);
        Assert.Equal(8m, wr.ScheinleistungKva);
    }

    [Fact]
    public async Task Non_datenblatt_document_is_not_read()
    {
        _plan = _plan with { Wechselrichter = [new WechselrichterPosition("H", "WR", null, 8000, 1, null, null, Sheet with { Kind = DocumentKind.Schaltplan })] };

        await Card();

        Assert.Equal(0, _documents.Calls);
    }

    [Fact]
    public async Task Without_datasheet_service_the_aggregator_behaves_as_before()
    {
        var wr = Assert.Single((await Card(withDatasheets: false)).Wechselrichter);

        Assert.Equal(0, _documents.Calls);
        Assert.Null(wr.ScheinleistungKva);
        Assert.Null(wr.WerteHerkunft);
        Assert.Equal(Sheet, wr.Datenblatt);
    }

    [Fact]
    public void Data_card_json_without_the_new_fields_stays_readable()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
        var card = TestData.Card() with
        {
            Speicher = new Batteriespeicher("S", "Akku", 10m, Speicherkopplung.Dc),
        };
        var json = JsonNode.Parse(JsonSerializer.Serialize(card, options))!;
        // So sah eine vor dieser Änderung gespeicherte Datenkarte aus: ohne die neuen Felder.
        var wr = json["wechselrichter"]![0]!.AsObject();
        foreach (var key in new[] { "datenblatt", "bemessungsstromA", "verschiebungsfaktor", "uGroesserV", "werteHerkunft" })
            wr.Remove(key);
        var sp = json["speicher"]!.AsObject();
        foreach (var key in new[] { "datenblatt", "nutzbareKapazitaetKwh", "phasen", "inselnetzfaehig", "umrichterHersteller", "umrichterTyp",
                     "scheinleistungKva", "wirkleistungKw", "bemessungsstromA", "verschiebungsfaktor", "werteHerkunft" })
            sp.Remove(key);

        var loaded = JsonSerializer.Deserialize<NabDataCard>(json.ToJsonString(), options)!;

        Assert.Equal(8m, loaded.Wechselrichter[0].ScheinleistungKva);
        Assert.Null(loaded.Wechselrichter[0].WerteHerkunft);
        Assert.Null(loaded.Wechselrichter[0].UGroesserV);
        Assert.Equal(Speicherkopplung.Dc, loaded.Speicher!.Kopplung);
        Assert.Null(loaded.Speicher.NutzbareKapazitaetKwh);
    }

    [Fact]
    public void Data_card_with_new_fields_round_trips()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
        var card = TestData.Card() with
        {
            Wechselrichter = [new WechselrichterPosition("H", "M", null, 8000, 1, 8m, 3, null, 12m, 0.8m, 253m, DatasheetOrigin.Manuell)],
        };

        var loaded = JsonSerializer.Deserialize<NabDataCard>(JsonSerializer.Serialize(card, options), options)!;

        Assert.Equal(DatasheetOrigin.Manuell, loaded.Wechselrichter[0].WerteHerkunft);
        Assert.Equal(253m, loaded.Wechselrichter[0].UGroesserV);
    }

    // ---- Audit-Notiz im Schritt ----

    private async Task<RecordingAudit> RunStepAsync()
    {
        var audit = new RecordingAudit();
        var step = new AggregateDataCardStep(Aggregator(), new RecordingArchive(), new FixedTime(TestData.Now), new AuditLog([audit]));
        await step.ExecuteAsync(new AnmeldeProcess("crm-1", TestData.Now), default);
        return audit;
    }

    [Fact]
    public async Task Step_writes_the_datasheet_values_audit_note_for_ki_values_naming_the_products()
    {
        _plan = _plan with { Speicher = new Batteriespeicher("S", "Akku", 10m, Speicherkopplung.Dc, Sheet) };
        _reader.Values["WR 8K"] = new DatasheetValues { ScheinleistungKva = 8m };
        _reader.Values["Akku"] = new DatasheetValues { NutzbareKapazitaetKwh = 9m };

        var audit = await RunStepAsync();

        var evt = Assert.Single(audit.Events, e => e.Type == "datasheet-values");
        Assert.Contains("Hersteller B WR 8K", evt.Message);
        Assert.Contains("S Akku", evt.Message);
    }

    [Fact]
    public async Task Step_writes_no_audit_note_when_values_are_manual_or_absent()
    {
        await _store.AddOrGetAsync(new ProductDatasheetValues
        {
            Id = Guid.NewGuid(), Hersteller = "Hersteller B", Modell = "WR 8K", DatasheetHash = "x", Origin = DatasheetOrigin.Manuell,
            Values = new DatasheetValues { ScheinleistungKva = 8m }, CreatedAt = TestData.Now, UpdatedAt = TestData.Now,
        }, default);

        Assert.DoesNotContain((await RunStepAsync()).Events, e => e.Type == "datasheet-values");
    }

    [Fact]
    public async Task Step_writes_no_audit_note_when_nothing_was_read()
    {
        Assert.DoesNotContain((await RunStepAsync()).Events, e => e.Type == "datasheet-values");
    }

    [Fact]
    public async Task Step_without_audit_log_still_aggregates()
    {
        _reader.Values["WR 8K"] = new DatasheetValues { ScheinleistungKva = 8m };
        var step = new AggregateDataCardStep(Aggregator(), new RecordingArchive(), new FixedTime(TestData.Now));
        var process = new AnmeldeProcess("crm-1", TestData.Now);

        await step.ExecuteAsync(process, default);

        Assert.Equal(ProcessState.DataCardAggregated, process.State);
    }

    private sealed class ByModelReader : IDatasheetReader
    {
        public Dictionary<string, DatasheetValues> Values { get; } = [];
        public int Calls { get; private set; }
        public List<ProductKind> Kinds { get; } = [];
        public DatasheetReadResult? Failure { get; set; }
        public Exception? Throw { get; set; }

        public Task<DatasheetReadResult> ReadAsync(DatasheetRequest request, byte[] pdf, CancellationToken ct)
        {
            Calls++;
            Kinds.Add(request.Kind);
            if (Throw is not null)
                throw Throw;
            if (Failure is not null)
                return Task.FromResult(Failure);
            return Task.FromResult(Values.TryGetValue(request.Modell, out var v) ? new DatasheetReadResult(v, "gpt-test") : DatasheetReadResult.NotRead);
        }
    }

    private sealed class Crm(CrmProjectData data) : ICrmProjectSource
    {
        public Task<CrmProjectData> GetProjectAsync(string crmProjectId, CancellationToken ct) => Task.FromResult(data);
    }

    private sealed class Planning(PlanningData data) : IPlanningDataSource
    {
        public Task<PlanningData> GetPlanningDataAsync(string planningProjectId, CancellationToken ct, string? signatureRequestId = null) => Task.FromResult(data);
    }
}
