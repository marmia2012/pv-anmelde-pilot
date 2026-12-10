using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Datasheets;
using PvAutopilot.Core.Registry;
using PvAutopilot.Core.Sources;
using PvAutopilot.Tests.Netzbetreiber;

namespace PvAutopilot.Tests.Core;

/// <summary>B3: Werte-Reihenfolge ZEREZ, dann Katalog, dann KI-Datenblatt (je Feld), Herkunft und Logs.</summary>
public class ZerezPrecedenceTests
{
    private static readonly DocumentRef Sheet = new(DocumentKind.Datenblatt, "reonic-catalog", "https://files.example/x.pdf", "x.pdf");
    private const string WrId = "ZEREZ-WR-1";
    private const string SpId = "ZEREZ-SP-1";

    private PlanningData _plan = Plan(catalogKva: null);
    private DatasheetValues? _ki;
    private RegisteredUnit? _wrUnit;
    private RegisteredUnit? _spUnit;
    private readonly CapturingLogger<NabDataCardAggregator> _log = new();

    private static PlanningData Plan(decimal? catalogKva) => new()
    {
        Installationsart = Installationsart.Neuerrichtung,
        Hauptzaehlernummer = "1ESY0000000001",
        Module = [new ModulPosition("H", "Modul", 450, 20)],
        Wechselrichter = [new WechselrichterPosition("Hersteller B", "WR 8K", null, 8000, 1, catalogKva, 3, Sheet, ZerezId: WrId)],
        Speicher = new Batteriespeicher("Hersteller C", "Akku", 10m, Speicherkopplung.Ac, Sheet, ZerezId: SpId),
    };

    private async Task<NabDataCard> CardAsync(bool kiAvailable = true)
    {
        var register = new FakeRegister(new Dictionary<string, RegisteredUnit?> { [WrId] = _wrUnit, [SpId] = _spUnit });
        var units = new UnitRegisterService(register, new InMemoryZerezUnitStore(), TimeProvider.System, NullLogger<UnitRegisterService>.Instance);
        var datasheets = kiAvailable
            ? new DatasheetValueService(new DatasheetValueServiceTests.FakeContentResolver { Bytes = [1] }, new Reader(_ki), new InMemoryDatasheetStore(),
                new FixedTime(TestData.Now), NullLogger<DatasheetValueService>.Instance)
            : null;
        var crm = new CrmProjectData
        {
            PlanningProjectId = "reonic-1",
            Anlagenbetreiber = TestData.Card().Anlagenbetreiber,
            Anlagenadresse = TestData.Card().Anlagenadresse,
            Errichter = TestData.Card().Errichter,
        };
        var aggregator = new NabDataCardAggregator(new Crm(crm), new Planning(_plan), new NoProductDocuments(),
            Options.Create(new ErrichterOptions()), datasheets, units, _log);
        return (await aggregator.AggregateAsync("crm-1", default)).Card!;
    }

    [Fact]
    public async Task Only_zerez_gives_the_zerez_values()
    {
        _wrUnit = new RegisteredUnit { MaxScheinleistungKva = 8.2m, BemessungsstromA = 11.9m };
        _spUnit = new RegisteredUnit { MaxScheinleistungKva = 5.1m, MaxWirkleistungKw = 4.9m, BemessungsstromA = 7.1m };
        _ki = null;

        var card = await CardAsync(kiAvailable: false);

        var wr = Assert.Single(card.Wechselrichter);
        Assert.Equal(8.2m, wr.ScheinleistungKva);
        Assert.Equal(11.9m, wr.BemessungsstromA);
        Assert.Equal((5.1m, 4.9m, 7.1m), (card.Speicher!.ScheinleistungKva, card.Speicher.WirkleistungKw, card.Speicher.BemessungsstromA));
        Assert.Null(wr.WerteHerkunft); // nichts stammt aus dem KI-Datenblatt
        Assert.Null(card.Speicher.WerteHerkunft);
    }

    [Fact]
    public async Task Zerez_wins_over_catalog_and_ki()
    {
        _plan = Plan(catalogKva: 7m);
        _wrUnit = new RegisteredUnit { MaxScheinleistungKva = 8.2m, BemessungsstromA = 11.9m };
        _spUnit = new RegisteredUnit { MaxScheinleistungKva = 5.1m, MaxWirkleistungKw = 4.9m, BemessungsstromA = 7.1m };
        _ki = new DatasheetValues
        {
            ScheinleistungKva = 99m, BemessungsstromA = 98m, WirkleistungKw = 97m, Phasen = 1, Verschiebungsfaktor = 0.95m,
        };

        var card = await CardAsync();

        var wr = Assert.Single(card.Wechselrichter);
        Assert.Equal(8.2m, wr.ScheinleistungKva);
        Assert.Equal(11.9m, wr.BemessungsstromA);
        Assert.Equal((5.1m, 4.9m, 7.1m), (card.Speicher!.ScheinleistungKva, card.Speicher.WirkleistungKw, card.Speicher.BemessungsstromA));
        // Felder ohne ZEREZ-Wert kommen weiter aus dem Datenblatt.
        Assert.Equal(0.95m, wr.Verschiebungsfaktor);
        Assert.Equal(DatasheetOrigin.Ki, wr.WerteHerkunft);
    }

    [Fact]
    public async Task Catalog_wins_over_ki_without_zerez()
    {
        _plan = Plan(catalogKva: 7m);
        _wrUnit = null;
        _spUnit = null;
        _ki = new DatasheetValues { ScheinleistungKva = 99m, BemessungsstromA = 98m, WirkleistungKw = 97m };

        var card = await CardAsync();

        var wr = Assert.Single(card.Wechselrichter);
        Assert.Equal(7m, wr.ScheinleistungKva);
        Assert.Equal(98m, wr.BemessungsstromA); // kein Katalogwert: KI
        Assert.Equal(DatasheetOrigin.Ki, wr.WerteHerkunft);
    }

    [Fact]
    public async Task Only_ki_gives_the_ki_values()
    {
        _wrUnit = null;
        _spUnit = null;
        _ki = new DatasheetValues { ScheinleistungKva = 8.8m, BemessungsstromA = 12.7m, WirkleistungKw = 4.6m };

        var card = await CardAsync();

        Assert.Equal(8.8m, card.Wechselrichter[0].ScheinleistungKva);
        Assert.Equal(12.7m, card.Wechselrichter[0].BemessungsstromA);
        Assert.Equal(4.6m, card.Speicher!.WirkleistungKw);
        Assert.Equal(DatasheetOrigin.Ki, card.Speicher.WerteHerkunft);
    }

    [Fact]
    public async Task Zerez_fills_only_the_fields_it_knows()
    {
        _wrUnit = new RegisteredUnit { BemessungsstromA = 11.9m }; // keine Scheinleistung im Register
        _spUnit = null;
        _plan = Plan(catalogKva: 7m);
        _ki = new DatasheetValues { ScheinleistungKva = 99m, BemessungsstromA = 98m };

        var wr = (await CardAsync()).Wechselrichter[0];

        Assert.Equal(7m, wr.ScheinleistungKva); // Katalog
        Assert.Equal(11.9m, wr.BemessungsstromA); // ZEREZ
    }

    [Fact]
    public async Task Debug_log_names_field_and_source_but_no_values_or_ids()
    {
        _plan = Plan(catalogKva: 7m);
        _wrUnit = new RegisteredUnit { MaxScheinleistungKva = 8.2m };
        _spUnit = null;
        _ki = new DatasheetValues { BemessungsstromA = 98.5m, WirkleistungKw = 97.5m };

        await CardAsync();

        var texts = _log.Entries.Select(e => e.Message).ToList();
        Assert.Contains(texts, t => t.Contains("Scheinleistung") && t.Contains("ZEREZ"));
        Assert.Contains(texts, t => t.Contains("Speicher-Wirkleistung") && t.Contains("Datenblatt (KI)"));
        Assert.DoesNotContain(texts, t => t.Contains("8.2") || t.Contains("8,2") || t.Contains("98.5") || t.Contains("98,5") || t.Contains("97.5") || t.Contains("97,5"));
        Assert.DoesNotContain(texts, t => t.Contains("Hersteller") || t.Contains("reonic-1"));
    }

    [Fact]
    public async Task Catalog_source_is_logged_for_the_catalog_value()
    {
        _plan = Plan(catalogKva: 7m);
        _wrUnit = null;
        _spUnit = null;
        _ki = new DatasheetValues { ScheinleistungKva = 99m };

        await CardAsync();

        Assert.Contains(_log.Entries, e => e.Message.Contains("Scheinleistung") && e.Message.Contains("Katalog"));
    }

    private sealed class FakeRegister(Dictionary<string, RegisteredUnit?> units) : IUnitRegister
    {
        public bool IsActive => true;
        public Task<RegisteredUnit?> FindAsync(string zerezId, CancellationToken ct) => Task.FromResult(units.GetValueOrDefault(zerezId));
    }

    private sealed class Reader(DatasheetValues? values) : IDatasheetReader
    {
        public Task<DatasheetReadResult> ReadAsync(DatasheetRequest request, byte[] pdf, CancellationToken ct) =>
            Task.FromResult(values is null ? DatasheetReadResult.NotRead : new DatasheetReadResult(values, "gpt-test"));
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
