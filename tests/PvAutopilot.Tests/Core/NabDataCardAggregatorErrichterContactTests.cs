using Microsoft.Extensions.Options;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Sources;

namespace PvAutopilot.Tests.Core;

/// <summary>A3/A4: Betreiberadresse-Fallback und Errichter-Kontakt aus der Instanz-Konfiguration.</summary>
public class NabDataCardAggregatorErrichterContactTests
{
    private static readonly PostalAddress Kunde = new("Kundenweg", "7", "40213", "Düsseldorf");

    private static readonly ErrichterOptions Instance = new()
    {
        Firma = "Instanz Elektro GmbH", Ort = "Duisburg", Eintragungsnummer = "E-1", EingetragenBeiNetzbetreiber = "netze-duisburg",
        Strasse = " Werkstraße 5 ", PlzOrt = "47051 Duisburg", Telefon = "0203 111222", Email = "info@instanz.example",
    };

    private static Task<DataCardAggregation> Aggregate(CrmProjectData crm, ErrichterOptions options) =>
        new NabDataCardAggregator(new Crm(crm), new Planning(), new NoDocuments(), Options.Create(options)).AggregateAsync("crm-1", default);

    private static CrmProjectData Crm_(Anlagenerrichter? errichter = null, PostalAddress? betreiberadresse = null) => new()
    {
        PlanningProjectId = "reonic-1",
        Anlagenbetreiber = TestData.Card().Anlagenbetreiber,
        Anlagenadresse = TestData.Card().Anlagenadresse,
        Betreiberadresse = betreiberadresse,
        Errichter = errichter,
    };

    [Fact]
    public async Task Betreiberadresse_of_the_crm_reaches_the_card_and_falls_back_to_anlagenadresse()
    {
        var abweichend = await Aggregate(Crm_(TestData.Card().Errichter, Kunde), Instance);
        var ohne = await Aggregate(Crm_(TestData.Card().Errichter, null), Instance);

        Assert.Equal(Kunde, abweichend.Card!.Betreiberadresse);
        Assert.Equal(TestData.Card().Anlagenadresse, abweichend.Card.Anlagenadresse);
        Assert.Equal(TestData.Card().Anlagenadresse, ohne.Card!.Betreiberadresse);
    }

    [Fact]
    public async Task Instance_errichter_carries_trimmed_contact_fields()
    {
        var result = await Aggregate(Crm_(), Instance);

        Assert.Equal(new Anlagenerrichter("Instanz Elektro GmbH", "Duisburg", "E-1", "netze-duisburg",
            "Werkstraße 5", "47051 Duisburg", "0203 111222", "info@instanz.example"), result.Card!.Errichter);
    }

    [Fact]
    public async Task Overridden_errichter_of_another_firm_keeps_firm_and_place_and_gets_no_instance_contact()
    {
        var ueberschrieben = new Anlagenerrichter("Andere GmbH", "Köln", "E-9", "rheinnetz", "Fremdweg 1", "50667 Köln", "0221 1", "a@b.example");

        var result = await Aggregate(Crm_(ueberschrieben), Instance);

        var errichter = result.Card!.Errichter;
        Assert.True(result.IsComplete);
        Assert.Equal(("Andere GmbH", "Köln", "E-9", "rheinnetz"),
            (errichter.Firma, errichter.Ort, errichter.Eintragungsnummer, errichter.EingetragenBeiNetzbetreiber));
        Assert.Equal((null, null, null, null),
            (errichter.Strasse, errichter.PlzOrt, errichter.Telefon, errichter.Email));
    }

    [Theory]
    [InlineData("Instanz Elektro GmbH")]
    [InlineData("  instanz elektro gmbh ")]
    public async Task Overridden_errichter_of_the_instance_firm_takes_contact_from_instance(string firma)
    {
        var ueberschrieben = new Anlagenerrichter(firma, "Duisburg-Nord", "E-2", "netze-duisburg");

        var result = await Aggregate(Crm_(ueberschrieben), Instance);

        var errichter = result.Card!.Errichter;
        Assert.Equal(("Duisburg-Nord", "E-2"), (errichter.Ort, errichter.Eintragungsnummer));
        Assert.Equal(("Werkstraße 5", "47051 Duisburg", "0203 111222", "info@instanz.example"),
            (errichter.Strasse, errichter.PlzOrt, errichter.Telefon, errichter.Email));
    }

    [Fact]
    public async Task Instance_without_contact_leaves_contact_fields_empty()
    {
        var options = new ErrichterOptions { Firma = "Instanz Elektro GmbH", Ort = "Duisburg" };

        var result = await Aggregate(Crm_(), options);

        Assert.True(result.IsComplete);
        Assert.Equal((null, null, null, null),
            (result.Card!.Errichter.Strasse, result.Card.Errichter.PlzOrt, result.Card.Errichter.Telefon, result.Card.Errichter.Email));
    }

    // ---- Ansprechperson des Errichters (Portal Netze Duisburg) ----

    private static readonly ErrichterOptions WithPerson = new()
    {
        Firma = "Instanz Elektro GmbH", Ort = "Duisburg", Eintragungsnummer = "E-1", EingetragenBeiNetzbetreiber = "netze-duisburg",
        AnsprechpartnerAnrede = " Frau ", AnsprechpartnerVorname = " Petra ", AnsprechpartnerNachname = "Beispiel",
    };

    [Fact]
    public async Task Instance_errichter_carries_the_contact_person_from_the_options()
    {
        var result = await Aggregate(Crm_(), WithPerson);

        var errichter = result.Card!.Errichter;
        Assert.Equal(("Frau", "Petra", "Beispiel"),
            (errichter.AnsprechpartnerAnrede, errichter.AnsprechpartnerVorname, errichter.AnsprechpartnerNachname));
    }

    [Fact]
    public async Task Overridden_errichter_of_the_instance_firm_gets_the_contact_person()
    {
        var ueberschrieben = new Anlagenerrichter(" instanz elektro gmbh ", "Duisburg-Nord", "E-2", "netze-duisburg");

        var result = await Aggregate(Crm_(ueberschrieben), WithPerson);

        var errichter = result.Card!.Errichter;
        Assert.Equal(("Frau", "Petra", "Beispiel"),
            (errichter.AnsprechpartnerAnrede, errichter.AnsprechpartnerVorname, errichter.AnsprechpartnerNachname));
    }

    [Fact]
    public async Task Overridden_errichter_of_another_firm_gets_no_contact_person()
    {
        var ueberschrieben = new Anlagenerrichter("Andere GmbH", "Köln", "E-9", "rheinnetz", AnsprechpartnerVorname: "Fremd");

        var result = await Aggregate(Crm_(ueberschrieben), WithPerson);

        var errichter = result.Card!.Errichter;
        Assert.Equal((null, null, null),
            (errichter.AnsprechpartnerAnrede, errichter.AnsprechpartnerVorname, errichter.AnsprechpartnerNachname));
    }

    [Fact]
    public async Task Instance_without_contact_person_leaves_it_empty()
    {
        var result = await Aggregate(Crm_(), Instance);

        var errichter = result.Card!.Errichter;
        Assert.Equal((null, null, null),
            (errichter.AnsprechpartnerAnrede, errichter.AnsprechpartnerVorname, errichter.AnsprechpartnerNachname));
    }

    private sealed class Crm(CrmProjectData data) : ICrmProjectSource
    {
        public Task<CrmProjectData> GetProjectAsync(string crmProjectId, CancellationToken ct) => Task.FromResult(data);
    }

    private sealed class Planning : IPlanningDataSource
    {
        public Task<PlanningData> GetPlanningDataAsync(string planningProjectId, CancellationToken ct, string? signatureRequestId = null) => Task.FromResult(new PlanningData
        {
            Installationsart = Installationsart.Neuerrichtung,
            Hauptzaehlernummer = "1ESY0000000001",
            Module = [new ModulPosition("Hersteller A", "Modul 450", 450, 20)],
            Wechselrichter = [new WechselrichterPosition("Hersteller B", "WR 8K", null, 8000, 1, null, 3)],
            Messkonzept = "Überschusseinspeisung – Zweirichtungszähler",
        });
    }

    private sealed class NoDocuments : IProductDocumentSource
    {
        public Task<IReadOnlyList<DocumentRef>> GetProductDocumentsAsync(string hersteller, string modell, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DocumentRef>>([]);
    }
}
