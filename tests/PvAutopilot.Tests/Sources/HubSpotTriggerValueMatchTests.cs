using Microsoft.Extensions.Logging.Abstractions;
using PvAutopilot.Core.Processes;
using PvAutopilot.Sources.HubSpot;

namespace PvAutopilot.Tests.Sources;

/// <summary>Mehrfachauswahl-Werte „a;b;c“ in Trigger-Regeln (S4).</summary>
public class HubSpotTriggerValueMatchTests
{
    private static readonly string[] Values = ["MStR registriert"];

    private static HubSpotOptions Options(params string[] values) => new()
    {
        TriggerRules = [new() { Kind = ProcessTriggerKind.MastrCredentialsProvided, PropertyName = "checklist", Values = [.. values] }],
    };

    private static IReadOnlyList<ProcessTrigger> Evaluate(string? value, HubSpotOptions options) =>
        new HubSpotTriggerEvaluator(Microsoft.Extensions.Options.Options.Create(options), NullLogger<HubSpotTriggerEvaluator>.Instance)
            .Evaluate($$"""[{"objectId": 7, "propertyName": "checklist", "propertyValue": {{(value is null ? "null" : $"\"{value}\"")}}}]""");

    [Theory]
    [InlineData("MStR registriert")]
    [InlineData("a;MStR registriert;b")]
    [InlineData("MStR registriert;b")]
    [InlineData("a;MStR registriert")]
    [InlineData("a; MStR registriert ;b")]
    [InlineData("a;mstr REGISTRIERT;b")]
    [InlineData("  MStR registriert  ")]
    [InlineData(";MStR registriert;;")]
    public void Matching_whole_value_or_part_fires(string propertyValue)
    {
        Assert.True(HubSpotTriggerEvaluator.ValueMatches(Values, propertyValue));
        Assert.Equal([new ProcessTrigger(ProcessTriggerKind.MastrCredentialsProvided, "7")], Evaluate(propertyValue, Options(Values)));
    }

    [Theory]
    [InlineData("a;b")]
    [InlineData("MStR registriert nicht")]
    [InlineData("MStR registriert nicht;b")]
    [InlineData("nicht MStR registriert;b")]
    [InlineData("MStR")]
    [InlineData("a,MStR registriert")]
    [InlineData("a MStR registriert b")]
    [InlineData(";;")]
    [InlineData("")]
    public void Other_values_do_not_fire(string propertyValue)
    {
        Assert.False(HubSpotTriggerEvaluator.ValueMatches(Values, propertyValue));
        Assert.Empty(Evaluate(propertyValue, Options(Values)));
    }

    [Fact]
    public void Any_of_several_configured_values_matches_any_part()
    {
        Assert.True(HubSpotTriggerEvaluator.ValueMatches(["x", "y"], "a;y"));
        Assert.False(HubSpotTriggerEvaluator.ValueMatches(["x", "y"], "a;z"));
    }

    [Fact]
    public void Configured_value_containing_a_semicolon_still_matches_as_a_whole()
    {
        Assert.True(HubSpotTriggerEvaluator.ValueMatches(["a;b"], "a;b"));
    }

    [Fact]
    public void Single_values_work_as_before_including_case_and_spaces()
    {
        var options = Options("stage-1");

        Assert.Single(Evaluate("stage-1", options));
        Assert.Single(Evaluate(" STAGE-1 ", options));
        Assert.Empty(Evaluate("stage-2", options));
        Assert.Empty(Evaluate("stage-10", options));
    }

    [Fact]
    public void Rule_without_values_fires_for_any_nonempty_value_including_multi_select()
    {
        var options = Options();

        Assert.Single(Evaluate("a;b", options));
        Assert.Single(Evaluate("x", options));
        Assert.Empty(Evaluate(null, options));
    }

    [Theory]
    [InlineData("a;MStR registriert;b")]
    [InlineData("MStR registriert")]
    public void Configured_values_are_compared_trimmed(string propertyValue)
    {
        Assert.True(HubSpotTriggerEvaluator.ValueMatches(["  MStR registriert "], propertyValue));
        Assert.Equal([new ProcessTrigger(ProcessTriggerKind.MastrCredentialsProvided, "7")],
            Evaluate(propertyValue, Options(" MStR registriert\t")));
    }

    [Fact]
    public void Blank_configured_values_never_match()
    {
        Assert.False(HubSpotTriggerEvaluator.ValueMatches(["  "], "a;b"));
        Assert.False(HubSpotTriggerEvaluator.ValueMatches([""], ";"));
    }
}
