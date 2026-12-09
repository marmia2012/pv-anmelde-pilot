using Microsoft.Extensions.Logging;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Submission;
using PvAutopilot.Netzbetreiber.NetzeDuisburg;
using static PvAutopilot.Tests.Netzbetreiber.NetzeDuisburgFixtures;
using F = PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms.NetzeDuisburgFormFields;

namespace PvAutopilot.Tests.Netzbetreiber;

/// <summary>Korrekturen A1 (25-kWp-Grenze), A3 (Betreiberadresse), A4 (Errichter-Kontakt) und A5 (Kanal-Default).</summary>
public class NetzeDuisburgCorrectionsATests
{
    private static readonly PostalAddress Kundenadresse = new("Kundenweg", "7", "40213", "Düsseldorf");

    private static NabDataCard WithErrichter(Anlagenerrichter errichter, NabDataCard? card = null) =>
        (card ?? Card(speicher: Speicher)) with { Errichter = errichter };

    private static Anlagenerrichter Errichter(string? strasse = "Werkstraße 5", string? plzOrt = "45468 Mülheim an der Ruhr",
        string? telefon = "0208 998877", string? email = "info@sonnenschein.example") =>
        new("Sonnenschein Elektro GmbH", "Mülheim", "E-4711", "netze-duisburg", strasse, plzOrt, telefon, email);

    // ---- A1 ----

    [Fact]
    public void A1_24_99_kwp_with_30_kw_inverter_has_no_power_problem()
    {
        var card = Card() with
        {
            Module = [new ModulPosition("A", "M", 24990, 1)],
            Wechselrichter = [new WechselrichterPosition("B", "W", null, 30000, 1, null)],
        };

        Assert.Empty(Adapter().Validate(SubmissionKind.Netzanmeldung, card));
    }

    [Fact]
    public void A1_exactly_25_kwp_is_a_problem_reported_in_kwp()
    {
        var card = Card() with { Module = [new ModulPosition("A", "M", 25000, 1)] };

        var problems = Adapter().Validate(SubmissionKind.Netzanmeldung, card);

        Assert.Contains(problems, p => p.Contains("kWp"));
    }

    // ---- A3 ----

    [Fact]
    public void A3_E1_uses_operator_address_for_anschlussnehmer_and_betreiber_but_installation_address_for_anlage()
    {
        var e1 = PdfReadback.Of(Generator().CreateE1(Card() with { Betreiberadresse = Kundenadresse }, [], Heute).Content);

        Assert.Equal("Kundenweg 7", e1.Text(F.E1.AnschlussnehmerStrasse));
        Assert.Equal("40213 Düsseldorf", e1.Text(F.E1.AnschlussnehmerPlzOrt));
        Assert.Equal("Kundenweg 7", e1.Text(F.E1.BetreiberStrasse));
        Assert.Equal("40213 Düsseldorf", e1.Text(F.E1.BetreiberPlzOrt));
        Assert.Equal("Äußere Gärtnerstraße 12b", e1.Text(F.E1.AnlageStrasse));
        Assert.Equal("47228 Duisburg", e1.Text(F.E1.AnlagePlzOrt));
    }

    [Fact]
    public void A3_E1_without_operator_address_falls_back_to_installation_address()
    {
        var e1 = PdfReadback.Of(Generator().CreateE1(Card() with { Betreiberadresse = null }, [], Heute).Content);

        Assert.Equal("Äußere Gärtnerstraße 12b", e1.Text(F.E1.AnschlussnehmerStrasse));
        Assert.Equal("47228 Duisburg", e1.Text(F.E1.AnschlussnehmerPlzOrt));
        Assert.Equal("Äußere Gärtnerstraße 12b", e1.Text(F.E1.BetreiberStrasse));
        Assert.Equal("47228 Duisburg", e1.Text(F.E1.BetreiberPlzOrt));
    }

    [Fact]
    public void A3_Zaehlerantrag_uses_installation_address_for_standort_and_anschlussnutzer_with_operator_name()
    {
        var antrag = PdfReadback.Of(Generator().CreateZaehlerantrag(Card() with { Betreiberadresse = Kundenadresse }, Zaehler(), 1).Content);

        Assert.Equal("Äußere Gärtnerstraße 12b", antrag.Text(F.Zaehlerantrag.StandortStrasse));
        Assert.Equal("47228 Duisburg", antrag.Text(F.Zaehlerantrag.StandortPlzOrt));
        Assert.Equal("Äußere Gärtnerstraße 12b", antrag.Text(F.Zaehlerantrag.AnschlussnutzerStrasse));
        Assert.Equal("47228 Duisburg", antrag.Text(F.Zaehlerantrag.AnschlussnutzerPlzOrt));
        Assert.Equal("Jürgen Müller-Lüdenscheidt", antrag.Text(F.Zaehlerantrag.AnschlussnutzerName));
    }

    // ---- A4 ----

    [Fact]
    public void A4_E3_and_E8_fill_errichter_street_firm_with_plz_ort_and_contact()
    {
        var card = WithErrichter(Errichter());
        var e3 = PdfReadback.Of(Generator().CreateE3(card, []).Content);
        var e8 = PdfReadback.Of(Generator().CreateE8(card, new DateOnly(2027, 3, 20)).Content);

        Assert.Equal("Werkstraße 5", e3.Text(F.E3.ErrichterStrasse));
        Assert.Equal("Sonnenschein Elektro GmbH, 45468 Mülheim an der Ruhr", e3.Text(F.E3.ErrichterFirmaOrt));
        Assert.Equal("0208 998877, info@sonnenschein.example", e3.Text(F.E3.ErrichterKontakt));
        Assert.Equal("Werkstraße 5", e8.Text(F.E8.ErrichterStrasse));
        Assert.Equal("Sonnenschein Elektro GmbH, 45468 Mülheim an der Ruhr", e8.Text(F.E8.ErrichterFirmaOrt));
        Assert.Equal("0208 998877, info@sonnenschein.example", e8.Text(F.E8.ErrichterKontakt));
    }

    [Theory]
    [InlineData("0208 998877", null, "0208 998877")]
    [InlineData(null, "info@sonnenschein.example", "info@sonnenschein.example")]
    public void A4_single_contact_value_has_no_comma(string? telefon, string? email, string expected)
    {
        var card = WithErrichter(Errichter(telefon: telefon, email: email));
        var e3 = PdfReadback.Of(Generator().CreateE3(card, []).Content);
        var e8 = PdfReadback.Of(Generator().CreateE8(card, new DateOnly(2027, 3, 20)).Content);

        Assert.Equal(expected, e3.Text(F.E3.ErrichterKontakt));
        Assert.Equal(expected, e8.Text(F.E8.ErrichterKontakt));
    }

    [Fact]
    public void A4_without_contact_the_fields_stay_empty_and_firm_line_uses_ort()
    {
        var card = WithErrichter(Errichter(null, null, null, null));
        var e3 = PdfReadback.Of(Generator().CreateE3(card, []).Content);
        var e8 = PdfReadback.Of(Generator().CreateE8(card, new DateOnly(2027, 3, 20)).Content);

        Assert.Null(e3.Text(F.E3.ErrichterStrasse));
        Assert.Null(e3.Text(F.E3.ErrichterKontakt));
        Assert.Null(e8.Text(F.E8.ErrichterStrasse));
        Assert.Null(e8.Text(F.E8.ErrichterKontakt));
        Assert.Equal("Sonnenschein Elektro GmbH, Mülheim", e3.Text(F.E3.ErrichterFirmaOrt));
        Assert.Equal("Sonnenschein Elektro GmbH, Mülheim", e8.Text(F.E8.ErrichterFirmaOrt));
    }

    [Fact]
    public async Task A4_errichter_contact_values_are_not_logged()
    {
        var formLog = new CapturingLogger<PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms.NetzeDuisburgFormGenerator>();
        var adapterLog = new CapturingLogger<NetzeDuisburgAdapter>();
        var adapter = Adapter(formLogger: formLog, adapterLogger: adapterLog);
        var card = WithErrichter(Errichter());

        await adapter.PrepareAsync(SubmissionKind.Netzanmeldung, Process(card), CancellationToken.None);
        await adapter.PrepareAsync(SubmissionKind.Inbetriebnahme, Process(card, new DateOnly(2027, 3, 20)), CancellationToken.None);

        var all = formLog.Entries.Concat(adapterLog.Entries).Select(e => e.Message).ToList();
        Assert.NotEmpty(all);
        foreach (var secret in new[] { "Werkstraße", "0208 998877", "info@sonnenschein.example", "45468" })
            Assert.DoesNotContain(all, m => m.Contains(secret));
    }

    // ---- A5 ----

    [Fact]
    public void A5_without_configuration_the_portal_channel_is_used()
    {
        Assert.Equal(NetzeDuisburgChannelKind.Portal, new NetzeDuisburgOptions().Channel);
        Assert.Equal("netze-duisburg-portal", Adapter().Channel.Name);
    }

    [Fact]
    public void A5_mail_channel_when_configured()
    {
        Assert.Equal("netze-duisburg-mail", Adapter(new NetzeDuisburgOptions { Channel = NetzeDuisburgChannelKind.Mail }).Channel.Name);
    }
}
