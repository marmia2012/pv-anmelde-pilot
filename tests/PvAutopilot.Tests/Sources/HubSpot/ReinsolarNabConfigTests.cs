using Microsoft.Extensions.Configuration;
using PvAutopilot.Core.Processes;
using PvAutopilot.Sources.HubSpot;
using K = PvAutopilot.Sources.HubSpot.HubSpotPropertyKeys;

namespace PvAutopilot.Tests.Sources.HubSpot;

/// <summary>Neue Zuordnungen in <c>config/instances/reinsolar/instance.json</c> (S5).</summary>
public class ReinsolarNabConfigTests
{
    private static HubSpotOptions Load()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "config", "instances", "reinsolar", "instance.json")))
            dir = dir.Parent;
        Assert.NotNull(dir);

        return new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(dir.FullName, "config", "instances", "reinsolar", "instance.json"), optional: false)
            .Build().GetSection("HubSpot").Get<HubSpotOptions>()!;
    }

    [Fact]
    public void Instance_loads_and_passes_validation()
    {
        Assert.Empty(HubSpotOptionsValidator.Errors(Load()));
    }

    [Fact]
    public void Nab_properties_are_mapped_to_the_nab_prefixed_deal_properties()
    {
        var o = Load();

        Assert.Equal("nab__datenkarte", o.PropertyName(K.NabDatenkarte));
        Assert.Equal("nab__status", o.PropertyName(K.NabStatus));
        Assert.Equal("nab__fehlende_daten", o.PropertyName(K.NabFehlendeDaten));
        Assert.Equal("nab__zuletzt_aktualisiert", o.PropertyName(K.NabZuletztAktualisiert));
    }

    [Fact]
    public void Nab_status_values_are_the_two_options_of_the_select_property()
    {
        var o = Load();

        Assert.Equal("Karte bereit", o.NabStatusValues.Complete);
        Assert.Equal("Daten fehlen", o.NabStatusValues.Incomplete);
    }

    [Fact]
    public void Mastr_login_is_mapped_at_the_contact_and_not_at_the_deal()
    {
        var o = Load();

        Assert.Equal("mstr__benutzername", o.ContactPropertyName(K.MastrBenutzername));
        Assert.Equal("mstr___passwort", o.ContactPropertyName(K.MastrPasswort));
        Assert.Null(o.PropertyName(K.MastrBenutzername));
        Assert.Null(o.PropertyName(K.MastrPasswort));
    }

    [Fact]
    public void Mastr_login_at_the_contact_does_not_change_whether_the_data_card_reads_a_contact()
    {
        var o = Load();
        Assert.True(o.UsesContact);

        foreach (var key in HubSpotPropertyKeys.DataCardKeys)
            o.ContactProperties.Remove(key);

        Assert.False(o.UsesContact);
    }

    [Fact]
    public void Mastr_credentials_trigger_listens_to_the_checklist_option()
    {
        var rule = Assert.Single(Load().TriggerRules, r => r.Kind == ProcessTriggerKind.MastrCredentialsProvided);

        Assert.Equal("checklist", rule.PropertyName);
        Assert.Equal(["MStR registriert"], rule.Values);
        Assert.True(HubSpotTriggerEvaluator.ValueMatches(rule.Values, "Beratung erledigt;MStR registriert"));
        Assert.False(HubSpotTriggerEvaluator.ValueMatches(rule.Values, "Beratung erledigt"));
    }
}
