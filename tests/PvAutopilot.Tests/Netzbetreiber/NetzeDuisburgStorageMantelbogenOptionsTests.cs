using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Netzbetreiber.NetzeDuisburg;
using PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms;
using static PvAutopilot.Tests.Netzbetreiber.NetzeDuisburgFixtures;
using F = PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms.NetzeDuisburgFormFields;

namespace PvAutopilot.Tests.Netzbetreiber;

/// <summary>B4 (Fallback der Speicherkapazität), B5 (Validierung der Mantelbogen-Schwelle) und B7 (Unterschriftsdatei fehlt oder ist kaputt).</summary>
public class NetzeDuisburgStorageMantelbogenOptionsTests
{
    private static NetzeDuisburgFormGenerator Gen(ErrichterSignature? signature = null) => new(NullLogger<NetzeDuisburgFormGenerator>.Instance, signature);

    // ---- B4 ----

    [Fact]
    public void E3_capacity_falls_back_to_the_datasheet_value_only_when_the_catalog_sum_is_zero()
    {
        var speicher = Speicher with { KapazitaetKwh = 0m, NutzbareKapazitaetKwh = 9.5m };

        Assert.Equal("9,5", PdfReadback.Of(Gen().CreateE3(Card(speicher: speicher), []).Content).Text(F.E3.NutzbareKapazitaet));
    }

    [Fact]
    public void E3_capacity_stays_empty_without_catalog_sum_and_datasheet_value()
    {
        var speicher = Speicher with { KapazitaetKwh = 0m, NutzbareKapazitaetKwh = null };

        Assert.Null(PdfReadback.Of(Gen().CreateE3(Card(speicher: speicher), []).Content).Text(F.E3.NutzbareKapazitaet));
    }

    [Fact]
    public void E3_capacity_is_the_catalog_sum_even_when_the_datasheet_value_is_larger()
    {
        var speicher = Speicher with { KapazitaetKwh = 12.8m, NutzbareKapazitaetKwh = 99m };

        Assert.Equal("12,8", PdfReadback.Of(Gen().CreateE3(Card(speicher: speicher), []).Content).Text(F.E3.NutzbareKapazitaet));
    }

    // ---- B5 ----

    private static IOptions<NetzeDuisburgOptions> Options(string? threshold)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Netzbetreiber:NetzeDuisburg:PortalUser"] = "u",
            ["Netzbetreiber:NetzeDuisburg:PortalPassword"] = "p",
        };
        if (threshold is not null)
            settings["Netzbetreiber:NetzeDuisburg:MantelbogenWallboxKw"] = threshold;
        var services = new ServiceCollection();
        services.AddNetzeDuisburg(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        return services.BuildServiceProvider().GetRequiredService<IOptions<NetzeDuisburgOptions>>();
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public void Mantelbogen_threshold_must_be_greater_than_zero(string value)
    {
        var options = Options(value);

        var error = Assert.Throws<OptionsValidationException>(() => options.Value);
        Assert.Contains("MantelbogenWallboxKw", error.Message);
    }

    [Fact]
    public void Mantelbogen_threshold_defaults_to_4_2_kw_and_accepts_positive_values()
    {
        Assert.Equal(4.2m, Options(null).Value.MantelbogenWallboxKw);
        Assert.Equal(7m, Options("7").Value.MantelbogenWallboxKw);
    }

    // ---- B7 ----

    [Fact]
    public void Missing_or_broken_signature_file_gives_no_image_and_no_error()
    {
        var broken = Path.Combine(Path.GetTempPath(), $"sig-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(broken, [1, 2, 3]);
        try
        {
            foreach (var path in new[] { Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.png"), broken })
            {
                var signature = new ErrichterSignature(
                    Microsoft.Extensions.Options.Options.Create(new ErrichterOptions { UnterschriftBildPfad = path }),
                    NullLogger<ErrichterSignature>.Instance);

                Assert.Null(signature.Image);
                Assert.NotEmpty(Gen(signature).CreateE8(Card(), Heute).Content);
                Assert.NotEmpty(Gen(signature).CreateMantelbogen(Card() with { Wallbox = new Wallbox("H", "W", 11m) }).Content);
            }
        }
        finally
        {
            File.Delete(broken);
        }
    }
}
