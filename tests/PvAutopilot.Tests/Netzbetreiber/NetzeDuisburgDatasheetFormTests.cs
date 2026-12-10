using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Datasheets;
using static PvAutopilot.Tests.Netzbetreiber.NetzeDuisburgFixtures;
using F = PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms.NetzeDuisburgFormFields;

namespace PvAutopilot.Tests.Netzbetreiber;

/// <summary>Datenblattwerte in E.2, E.3 und E.8: gefüllt nur bei bekannten Werten, sonst leer.</summary>
public class NetzeDuisburgDatasheetFormTests
{
    private static readonly NetzeDuisburgFormGeneratorAlias Gen = new();

    private sealed class NetzeDuisburgFormGeneratorAlias
    {
        private readonly PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms.NetzeDuisburgFormGenerator _gen = Generator();
        public PdfReadback E2(NabDataCard card) => PdfReadback.Of(_gen.CreateE2(card).Content);
        public PdfReadback E3(NabDataCard card) => PdfReadback.Of(_gen.CreateE3(card, []).Content);
        public PdfReadback E8(NabDataCard card) => PdfReadback.Of(_gen.CreateE8(card, new DateOnly(2027, 3, 20)).Content);
    }

    private static WechselrichterPosition Wr(decimal? kva, decimal anzahl = 1, decimal? u = null, string modell = "WR") =>
        new("H", modell, null, 8000, anzahl, kva, 3, UGroesserV: u);

    private static NabDataCard WithWr(params WechselrichterPosition[] wr) => Card() with { Wechselrichter = wr };

    // ---- E.2 / E.8 Scheinleistung ----

    [Fact]
    public void Max_apparent_power_is_the_sum_of_kva_times_count()
    {
        var card = WithWr(Wr(5m, 2), Wr(3.6m, 1, modell: "Klein"));

        Assert.Equal("13,6", Gen.E2(card).Text(F.E2.MaxScheinleistung));
        Assert.Equal("13,6", Gen.E8(card).Text(F.E8.MaxScheinleistung));
    }

    [Fact]
    public void Max_apparent_power_stays_empty_when_one_inverter_is_unknown()
    {
        var card = WithWr(Wr(5m), Wr(null, modell: "Unbekannt"));

        Assert.Null(Gen.E2(card).Text(F.E2.MaxScheinleistung));
        Assert.Null(Gen.E8(card).Text(F.E8.MaxScheinleistung));
    }

    [Fact]
    public void Max_apparent_power_stays_empty_for_zero_value()
    {
        Assert.Null(Gen.E2(WithWr(Wr(0m))).Text(F.E2.MaxScheinleistung));
    }

    // ---- E.8 U> ----

    [Fact]
    public void E8_U_greater_is_filled_when_all_inverters_have_the_same_value()
    {
        var card = WithWr(Wr(5m, u: 253m), Wr(5m, u: 253m, modell: "Zwei"));

        Assert.Equal("253", Gen.E8(card).Text(F.E8.IntegrierterNaSchutzUMax));
    }

    [Fact]
    public void E8_U_greater_stays_empty_when_values_differ()
    {
        var card = WithWr(Wr(5m, u: 253m), Wr(5m, u: 255m, modell: "Zwei"));

        Assert.Null(Gen.E8(card).Text(F.E8.IntegrierterNaSchutzUMax));
    }

    [Fact]
    public void E8_U_greater_stays_empty_when_only_some_inverters_have_a_value()
    {
        var card = WithWr(Wr(5m, u: 253m), Wr(5m, u: null, modell: "Zwei"));

        Assert.Null(Gen.E8(card).Text(F.E8.IntegrierterNaSchutzUMax));
    }

    [Fact]
    public void E8_U_greater_stays_empty_without_a_value()
    {
        Assert.Null(Gen.E8(WithWr(Wr(5m))).Text(F.E8.IntegrierterNaSchutzUMax));
    }

    // ---- E.3 Speicher ----

    private static Batteriespeicher FullSpeicher(int? phasen = 3) => new("Speicher GmbH", "Akku 10", 10m, Speicherkopplung.Dc,
        NutzbareKapazitaetKwh: 9.5m, Phasen: phasen, Inselnetzfaehig: true, UmrichterHersteller: "Umrichter AG", UmrichterTyp: "UX 5",
        ScheinleistungKva: 5m, WirkleistungKw: 4.6m, BemessungsstromA: 7.25m, Verschiebungsfaktor: 0.8m);

    [Fact]
    public void E3_fills_all_datasheet_fields_of_the_storage()
    {
        var e3 = Gen.E3(Card(speicher: FullSpeicher()));

        // Gesamtkapazität = Katalogsumme (10 kWh); die KI-„nutzbare Kapazität“ (9,5) überschreibt sie nicht.
        Assert.Equal("10", e3.Text(F.E3.NutzbareKapazitaet));
        Assert.True(e3.IsChecked(F.E3.InselnetzBildend));
        Assert.Equal("Umrichter AG UX 5", e3.Text(F.E3.UmrichterHerstellerTyp));
        Assert.Equal("1", e3.Text(F.E3.UmrichterAnzahl));
        Assert.Equal("0,8", e3.Text(F.E3.UmrichterVerschiebungsfaktor));
        Assert.Equal("5", e3.Text(F.E3.UmrichterScheinleistung));
        Assert.Equal("4,6", e3.Text(F.E3.UmrichterWirkleistung));
        Assert.Equal("7,25", e3.Text(F.E3.UmrichterBemessungsstrom));
    }

    [Fact]
    public void E3_one_phase_is_wechselstrom_three_phases_are_drehstrom()
    {
        var eins = Gen.E3(Card(speicher: FullSpeicher(1)));
        var drei = Gen.E3(Card(speicher: FullSpeicher(3)));

        Assert.True(eins.IsChecked(F.E3.Wechselstrom));
        Assert.False(eins.IsChecked(F.E3.Drehstrom));
        Assert.True(drei.IsChecked(F.E3.Drehstrom));
        Assert.False(drei.IsChecked(F.E3.Wechselstrom));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(2)]
    public void E3_unknown_or_two_phases_check_neither_wechselstrom_nor_drehstrom(int? phasen)
    {
        var e3 = Gen.E3(Card(speicher: FullSpeicher(phasen)));

        Assert.False(e3.IsChecked(F.E3.Wechselstrom));
        Assert.False(e3.IsChecked(F.E3.Drehstrom));
    }

    [Fact]
    public void E3_without_datasheet_values_leaves_the_fields_empty()
    {
        var e3 = Gen.E3(Card(speicher: Speicher));

        Assert.Equal("10", e3.Text(F.E3.NutzbareKapazitaet)); // Katalogsumme
        Assert.False(e3.IsChecked(F.E3.InselnetzBildend));
        Assert.False(e3.IsChecked(F.E3.Wechselstrom));
        Assert.False(e3.IsChecked(F.E3.Drehstrom));
        Assert.Null(e3.Text(F.E3.UmrichterHerstellerTyp));
        Assert.Null(e3.Text(F.E3.UmrichterAnzahl));
        Assert.Null(e3.Text(F.E3.UmrichterVerschiebungsfaktor));
        Assert.Null(e3.Text(F.E3.UmrichterScheinleistung));
        Assert.Null(e3.Text(F.E3.UmrichterWirkleistung));
        Assert.Null(e3.Text(F.E3.UmrichterBemessungsstrom));
    }

    [Fact]
    public void E3_not_island_capable_does_not_check_the_box()
    {
        var e3 = Gen.E3(Card(speicher: FullSpeicher() with { Inselnetzfaehig = false }));

        Assert.False(e3.IsChecked(F.E3.InselnetzBildend));
    }

    [Fact]
    public void E3_converter_with_only_manufacturer_still_gives_a_name_and_count()
    {
        var e3 = Gen.E3(Card(speicher: FullSpeicher() with { UmrichterTyp = null }));

        Assert.Equal("Umrichter AG", e3.Text(F.E3.UmrichterHerstellerTyp));
        Assert.Equal("1", e3.Text(F.E3.UmrichterAnzahl));
    }
}
