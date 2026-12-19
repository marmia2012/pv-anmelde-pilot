using PvAutopilot.Core.DataCard;
using PvAutopilot.Sources.Reonic;
using PvAutopilot.Sources.Reonic.Api;
using PvAutopilot.Sources.Reonic.Mapping;

namespace PvAutopilot.Tests.Sources.Zerez;

/// <summary>B3: ZEREZ-ID ist für Wechselrichter und Speicher Pflicht (fachliches Problem), für Wallbox und Module optional.</summary>
public class ZerezIdRequirementTests
{
    private static PlannedComponent C(string type, string name, decimal? zerez, ReonicComponentAttributes attributes)
    {
        var item = new ReonicLineItem(name, "v1", type, name, "Marke", 1);
        var component = new ReonicComponent(name, "v1", name, "Marke", type, "item", "https://files.example/d.pdf", attributes,
            ArticleNumber: zerez is null ? null : $"E-{zerez}");
        return new PlannedComponent(item, component);
    }

    private static readonly ReonicComponentAttributes Attr = new(450m, 8000m, 3, 10240m, 11000m);
    private static readonly ZerezIdExtractor Extractor = new(new ZerezIdOptions());

    [Theory]
    [InlineData("inverter")]
    [InlineData("microinverter")]
    [InlineData("batteryStorage")]
    public void Missing_zerez_id_is_a_business_problem_for_inverter_and_storage(string type)
    {
        var data = ComponentMapper.Map([C(type, "Gerät", null, Attr)], Extractor);

        var problem = Assert.Single(data.ProblemDetails);
        Assert.Equal(ComponentProblemKind.MissingZerezId, problem.Kind);
        Assert.Contains("ZEREZ-ID", problem.Text);
    }

    [Fact]
    public void All_in_one_without_zerez_id_is_reported()
    {
        var data = ComponentMapper.Map([C("allInOneEnergyStorageSystem", "AIO", null, Attr)], Extractor);

        Assert.Contains(data.ProblemDetails, p => p.Kind == ComponentProblemKind.MissingZerezId);
    }

    [Fact]
    public void Missing_zerez_id_on_wallbox_and_module_is_no_problem()
    {
        var data = ComponentMapper.Map([C("evCharger", "Wallbox", null, Attr), C("module", "Modul", null, Attr)], Extractor);

        Assert.Empty(data.Problems);
        Assert.Null(data.Wallbox!.ZerezId);
    }

    [Fact]
    public void Present_zerez_id_is_taken_over_without_problem()
    {
        var data = ComponentMapper.Map(
            [C("inverter", "WR", 1, Attr), C("batteryStorage", "Akku", 2, Attr), C("evCharger", "Wallbox", 3, Attr)], Extractor);

        Assert.Empty(data.Problems);
        Assert.Equal("E-1", data.Wechselrichter[0].ZerezId);
        Assert.Equal("E-2", data.Speicher!.ZerezId);
        Assert.Equal("E-3", data.Wallbox!.ZerezId);
    }

    [Fact]
    public void Without_extractor_zerez_is_not_evaluated()
    {
        var data = ComponentMapper.Map([C("inverter", "WR", null, Attr)]);

        Assert.Empty(data.Problems);
    }
}
