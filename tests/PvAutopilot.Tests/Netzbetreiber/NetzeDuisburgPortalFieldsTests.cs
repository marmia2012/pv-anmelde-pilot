using PvAutopilot.Core.DataCard;
using PvAutopilot.Netzbetreiber.NetzeDuisburg.Channels;
using PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms;

namespace PvAutopilot.Tests.Netzbetreiber;

/// <summary>Feldzuordnung Datenkarte → Portal Netze Duisburg (ohne Browser).</summary>
public class NetzeDuisburgPortalFieldsTests
{
    private static NabDataCard Card() => NetzeDuisburgFixtures.PortalCard();

    private static NabDataCard WithErrichter(Func<Anlagenerrichter, Anlagenerrichter> change)
    {
        var card = Card();
        return card with { Errichter = change(card.Errichter) };
    }

    private static NabDataCard WithWechselrichter(int leistungW, int anzahl) => Card() with
    {
        Wechselrichter = [new WechselrichterPosition("Hersteller B", "WR", null, leistungW, anzahl, null, 3)],
    };

    // ---- Erzeugungsleistung ----

    [Fact]
    public void Erzeugungsleistung_is_the_inverter_power_not_the_kWp()
    {
        var card = Card();
        // Testdaten: Module 20 x 450 W = 9 kWp, Wechselrichter 8 kW.
        Assert.NotEqual(card.WechselrichterLeistungKw, card.Module.Sum(m => m.LeistungWp * m.Anzahl) / 1000m);

        var application = NetzeDuisburgPortalFields.Map(card);

        Assert.Equal("8", application.Anlage.Erzeugungsleistung);
    }

    [Theory]
    [InlineData(11000, 1, "11")]
    [InlineData(4800, 2, "9,6")]
    [InlineData(8250, 1, "8,25")]
    public void Erzeugungsleistung_is_formatted_german_without_trailing_zeros(int leistungW, int anzahl, string expected)
    {
        var application = NetzeDuisburgPortalFields.Map(WithWechselrichter(leistungW, anzahl));

        Assert.Equal(expected, application.Anlage.Erzeugungsleistung);
    }

    [Fact]
    public void Erzeugungsleistung_is_required_without_inverters()
    {
        var ex = Assert.Throws<PortalDataException>(() => NetzeDuisburgPortalFields.Map(Card() with { Wechselrichter = [] }));

        Assert.Equal(["Anlage.Erzeugungsleistung"], ex.MissingFields);
    }

    [Fact]
    public void Erzeugungsleistung_of_zero_is_required()
    {
        var ex = Assert.Throws<PortalDataException>(() => NetzeDuisburgPortalFields.Map(WithWechselrichter(0, 1)));

        Assert.Contains("Anlage.Erzeugungsleistung", ex.MissingFields);
    }

    // ---- Anlage ----

    [Fact]
    public void Anlage_takes_address_and_main_meter_number()
    {
        var anlage = NetzeDuisburgPortalFields.Map(Card()).Anlage;

        Assert.Equal(new PortalAddress("47228", NetzeDuisburgFixtures.Strasse, NetzeDuisburgFixtures.Hausnummer), anlage.Adresse);
        Assert.Equal(NetzeDuisburgFixtures.Hauptzaehlernummer, anlage.Zaehlernummer);
    }

    [Theory]
    [InlineData(Einspeiseart.Teileinspeisung)]
    [InlineData(Einspeiseart.Volleinspeisung)]
    public void Einspeisung_follows_the_feed_in_type(Einspeiseart art)
    {
        var application = NetzeDuisburgPortalFields.Map(Card() with { Einspeiseart = art });

        Assert.Equal(NetzeDuisburgSelectors.Optionen.Einspeisung[art].Trim(), application.Anlage.Einspeisung);
    }

    [Theory]
    [InlineData("Überschusseinspeisung – Zweirichtungszähler", NetzeDuisburgMesskonzepte.Mk2)]
    [InlineData("Volleinspeisung – Erzeugungszähler", NetzeDuisburgMesskonzepte.Mk1)]
    public void Messkonzept_of_the_catalog_uses_the_option_of_its_number(string messkonzept, string nummer)
    {
        var application = NetzeDuisburgPortalFields.Map(Card() with { Messkonzept = messkonzept });

        Assert.Equal(NetzeDuisburgSelectors.Optionen.Messkonzept[nummer].Trim(), application.Anlage.Messkonzept);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Irgendein unbekanntes Konzept")]
    [InlineData(NetzeDuisburgMesskonzepte.Sonstiges)]
    public void Messkonzept_unknown_or_sonstiges_stays_empty(string? messkonzept)
    {
        var application = NetzeDuisburgPortalFields.Map(Card() with { Messkonzept = messkonzept });

        Assert.Equal(string.Empty, application.Anlage.Messkonzept);
    }

    // ---- Anschlussnehmer und Betreiber ----

    [Fact]
    public void Anschlussnehmer_and_betreiber_use_the_operator_address_when_present()
    {
        var betreiberadresse = new PostalAddress("Kundenweg", "7", "40213", "Düsseldorf");

        var application = NetzeDuisburgPortalFields.Map(Card() with { Betreiberadresse = betreiberadresse });

        var expected = new PortalAddress("40213", "Kundenweg", "7");
        Assert.Equal(expected, application.Anlagenbetreiber.Adresse);
        Assert.Equal(expected, application.Anschlussnehmer.Adresse);
        Assert.Equal(new PortalAddress("47228", NetzeDuisburgFixtures.Strasse, NetzeDuisburgFixtures.Hausnummer),
            application.Anlage.Adresse);
    }

    [Fact]
    public void Anschlussnehmer_and_betreiber_fall_back_to_the_plant_address()
    {
        var application = NetzeDuisburgPortalFields.Map(Card() with { Betreiberadresse = null });

        var expected = new PortalAddress("47228", NetzeDuisburgFixtures.Strasse, NetzeDuisburgFixtures.Hausnummer);
        Assert.Equal(expected, application.Anlagenbetreiber.Adresse);
        Assert.Equal(expected, application.Anschlussnehmer.Adresse);
    }

    [Fact]
    public void Anschlussnehmer_and_betreiber_are_the_customer()
    {
        var application = NetzeDuisburgPortalFields.Map(Card());

        foreach (var person in new[] { application.Anschlussnehmer, application.Anlagenbetreiber })
        {
            Assert.Equal("Herr", person.Anrede);
            Assert.Equal(NetzeDuisburgFixtures.Vorname, person.Vorname);
            Assert.Equal(NetzeDuisburgFixtures.Nachname, person.Nachname);
            Assert.Equal(NetzeDuisburgFixtures.Telefon, person.Telefon);
            Assert.Equal(NetzeDuisburgFixtures.Email, person.Email);
        }
    }

    [Fact]
    public void Unknown_salutation_stays_empty()
    {
        var card = Card();
        var application = NetzeDuisburgPortalFields.Map(card with { Anlagenbetreiber = card.Anlagenbetreiber with { Anrede = "Divers" } });

        Assert.Equal(string.Empty, application.Anlagenbetreiber.Anrede);
    }

    // ---- Errichter ----

    [Theory]
    [InlineData("reinsolar GmbH", "GmbH")]
    [InlineData("Sonnenschein GmbH & Co. KG", "GmbH & Co. KG")]
    [InlineData("Sonnenschein Energie UG (haftungsbeschränkt)", "UG (haftungsbeschränkt)")]
    [InlineData("Sonnenschein UG", "UG")]
    [InlineData("Sonnenschein AG", "AG")]
    [InlineData("Sonnenschein KG", "KG")]
    [InlineData("Sonnenschein OHG", "OHG")]
    [InlineData("Sonnenschein GbR", "GbR")]
    [InlineData("Max Muster e.K.", "e.K.")]
    [InlineData("  Sonnenschein GmbH  ", "GmbH")]
    public void Rechtsform_comes_from_the_end_of_the_company_name(string firma, string expected)
    {
        Assert.Equal(expected, NetzeDuisburgPortalFields.Rechtsform(firma));

        // Im Portal steht der aufgenommene Optionstext (heute nur „GmbH“; Rest Nachaufnahme → keine Auswahl).
        var application = NetzeDuisburgPortalFields.Map(WithErrichter(e => e with { Firma = firma }));
        Assert.Equal(NetzeDuisburgSelectors.Optionen.Rechtsform[expected], application.Errichter.Rechtsform);
    }

    [Fact]
    public void Recorded_legal_form_gmbh_is_selected_in_the_portal()
    {
        var application = NetzeDuisburgPortalFields.Map(WithErrichter(e => e with { Firma = "reinsolar GmbH" }));

        Assert.Equal("GmbH", application.Errichter.Rechtsform);
    }

    [Fact]
    public void Every_legal_form_has_an_option_entry()
    {
        Assert.All(NetzeDuisburgPortalFields.Rechtsformen,
            r => Assert.True(NetzeDuisburgSelectors.Optionen.Rechtsform.ContainsKey(r), r));
    }

    [Theory]
    [InlineData("Sonnenschein Elektro")]
    [InlineData("Karg")]
    [InlineData("GmbH Sonnenschein")]
    [InlineData("Solartag")]
    [InlineData("MusterGmbH")]
    public void Company_without_legal_form_gives_an_empty_legal_form(string firma)
    {
        var application = NetzeDuisburgPortalFields.Map(WithErrichter(e => e with { Firma = firma }));

        Assert.Equal(string.Empty, application.Errichter.Rechtsform);
        Assert.Equal(firma.Trim(), application.Errichter.Firma);
    }

    [Fact]
    public void Errichter_takes_plz_street_house_number_and_contact_apart()
    {
        var errichter = NetzeDuisburgPortalFields.Map(Card()).Errichter;

        Assert.Equal("Sonnenschein Elektro GmbH", errichter.Firma);
        Assert.Equal(new PortalAddress("45468", "Werkstraße", "5"), errichter.Ansprechpartner.Adresse);
        Assert.Equal("0208 998877", errichter.Ansprechpartner.Telefon);
        Assert.Equal("info@sonnenschein.example", errichter.Ansprechpartner.Email);
    }

    [Fact]
    public void Contact_person_is_taken_from_the_data_card()
    {
        var person = NetzeDuisburgPortalFields.Map(Card()).Errichter.Ansprechpartner;

        // „Frau“ ist noch nicht aufgenommen (Nachaufnahme) → Optionstext leer, keine Auswahl.
        Assert.Equal(NetzeDuisburgSelectors.Optionen.Anrede["Frau"], person.Anrede);
        Assert.Equal("Petra", person.Vorname);
        Assert.Equal("Sonnenschein", person.Nachname);
    }

    [Theory]
    [InlineData("Musterweg 12", "Musterweg", "12")]
    [InlineData("Musterweg 12a", "Musterweg", "12a")]
    [InlineData("Musterweg 12 a", "Musterweg", "12 a")]
    [InlineData("Musterweg 12-14", "Musterweg", "12-14")]
    [InlineData("Musterweg 12/1", "Musterweg", "12/1")]
    [InlineData("  Musterweg   12  ", "Musterweg", "12")]
    [InlineData("Straße des 17. Juni 5", "Straße des 17. Juni", "5")]
    [InlineData("Straße des 17. Juni 5b", "Straße des 17. Juni", "5b")]
    public void SplitStrasse_separates_the_house_number(string value, string strasse, string hausnummer)
    {
        Assert.Equal((strasse, hausnummer), NetzeDuisburgPortalFields.SplitStrasse(value));
    }

    [Theory]
    [InlineData("Musterweg")]
    [InlineData("Straße des 17. Juni")]
    public void SplitStrasse_without_house_number_returns_none(string value)
    {
        var (strasse, hausnummer) = NetzeDuisburgPortalFields.SplitStrasse(value);

        Assert.Null(hausnummer);
        Assert.Equal(value, strasse);
    }

    [Theory]
    [InlineData("Werkstraße 5, Halle 3")]
    [InlineData("Werkstraße, 5")]
    public void SplitStrasse_with_comma_has_no_house_number(string value)
    {
        var (strasse, hausnummer) = NetzeDuisburgPortalFields.SplitStrasse(value);

        Assert.Null(hausnummer);
        Assert.Equal(value, strasse);
    }

    [Fact]
    public void Errichter_street_with_comma_is_a_missing_house_number()
    {
        var ex = Assert.Throws<PortalDataException>(() =>
            NetzeDuisburgPortalFields.Map(WithErrichter(e => e with { Strasse = "Werkstraße 5, Halle 3" })));

        Assert.Equal(["Errichter.Hausnummer"], ex.MissingFields);
        Assert.DoesNotContain("Werkstraße", ex.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void SplitStrasse_of_nothing_returns_nothing(string? value)
    {
        Assert.Equal((null, null), NetzeDuisburgPortalFields.SplitStrasse(value));
    }

    [Theory]
    [InlineData("47051 Duisburg", "47051")]
    [InlineData("  47051 Duisburg-Mitte", "47051")]
    [InlineData("45468 Mülheim an der Ruhr", "45468")]
    public void Plz_is_taken_from_plz_ort(string plzOrt, string plz)
    {
        var application = NetzeDuisburgPortalFields.Map(WithErrichter(e => e with { PlzOrt = plzOrt }));

        Assert.Equal(plz, application.Errichter.Ansprechpartner.Adresse.Plz);
    }

    // ---- Pflichtwerte ----

    private static PortalDataException Missing(NabDataCard card) =>
        Assert.Throws<PortalDataException>(() => NetzeDuisburgPortalFields.Map(card));

    [Fact]
    public void Errichter_street_without_house_number_is_missing_and_message_hides_the_value()
    {
        var ex = Missing(WithErrichter(e => e with { Strasse = "Geheimstraße" }));

        Assert.Equal(["Errichter.Hausnummer"], ex.MissingFields);
        Assert.Contains("Errichter.Hausnummer", ex.Message);
        Assert.DoesNotContain("Geheimstraße", ex.Message);
    }

    [Theory]
    [InlineData("Mülheim")]
    [InlineData("4546 Mülheim")]
    [InlineData("")]
    [InlineData(null)]
    public void Errichter_plz_ort_without_plz_is_missing(string? plzOrt)
    {
        var ex = Missing(WithErrichter(e => e with { PlzOrt = plzOrt }));

        Assert.Equal(["Errichter.Plz"], ex.MissingFields);
        Assert.Contains("Errichter.Plz", ex.Message);
        if (!string.IsNullOrEmpty(plzOrt))
            Assert.DoesNotContain(plzOrt, ex.Message);
    }

    [Fact]
    public void Missing_errichter_street_is_reported_with_house_number()
    {
        var ex = Missing(WithErrichter(e => e with { Strasse = null }));

        Assert.Equal(["Errichter.Strasse", "Errichter.Hausnummer"], ex.MissingFields);
    }

    [Fact]
    public void Empty_contact_person_is_missing_by_field_name()
    {
        var ex = Missing(WithErrichter(e => e with
        {
            AnsprechpartnerAnrede = null, AnsprechpartnerVorname = null, AnsprechpartnerNachname = " ",
        }));

        Assert.Equal(["Errichter.AnsprechpartnerVorname", "Errichter.AnsprechpartnerNachname"], ex.MissingFields);
    }

    [Fact]
    public void Missing_salutation_alone_is_no_error_but_an_empty_field()
    {
        var application = NetzeDuisburgPortalFields.Map(WithErrichter(e => e with { AnsprechpartnerAnrede = null }));

        Assert.Contains("Errichter.Anrede", application.EmptyFields());
    }

    [Fact]
    public void Plant_address_without_house_number_is_missing_with_all_affected_fields()
    {
        var card = Card();
        var ex = Missing(card with { Anlagenadresse = card.Anlagenadresse with { Hausnummer = "" } });

        // Ohne eigene Betreiberadresse gilt die Anlagenadresse auch für Betreiber/Anschlussnehmer.
        Assert.Contains("Anlage.Hausnummer", ex.MissingFields);
        Assert.DoesNotContain(NetzeDuisburgFixtures.Strasse, ex.Message);
        Assert.DoesNotContain(NetzeDuisburgFixtures.Nachname, ex.Message);
    }

    [Fact]
    public void Missing_fields_message_contains_no_personal_data_of_the_card()
    {
        var card = WithErrichter(e => e with { Strasse = null, AnsprechpartnerNachname = null });

        var ex = Missing(card);

        foreach (var value in new[]
        {
            NetzeDuisburgFixtures.Vorname, NetzeDuisburgFixtures.Nachname, NetzeDuisburgFixtures.Strasse, NetzeDuisburgFixtures.Email,
            NetzeDuisburgFixtures.Telefon, NetzeDuisburgFixtures.Hauptzaehlernummer, "Petra", "0208 998877", "sonnenschein.example",
        })
            Assert.DoesNotContain(value, ex.Message);
    }

    [Fact]
    public void Complete_card_maps_without_empty_required_fields()
    {
        var application = NetzeDuisburgPortalFields.Map(Card());

        var empty = application.EmptyFields();

        Assert.DoesNotContain("Errichter.Plz", empty);
        Assert.DoesNotContain("Errichter.Hausnummer", empty);
        Assert.DoesNotContain("Anlage.Erzeugungsleistung", empty);
        Assert.DoesNotContain("Anlage.Zaehlernummer", empty);
    }

    [Fact]
    public void ToString_of_the_records_names_only_the_type()
    {
        var application = NetzeDuisburgPortalFields.Map(Card());

        Assert.Equal(nameof(PortalApplication), application.ToString());
        Assert.Equal(nameof(PortalPerson), application.Anlagenbetreiber.ToString());
        Assert.DoesNotContain(NetzeDuisburgFixtures.Nachname, application.ToString());
    }
}
