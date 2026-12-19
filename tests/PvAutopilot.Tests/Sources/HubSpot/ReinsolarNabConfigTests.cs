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
    public void Nab_and_order_properties_are_not_mapped_for_reinsolar()
    {
        var o = Load();

        foreach (var key in new[]
        {
            K.NabDatenkarte, K.NabStatus, K.NabFehlendeDaten, K.NabZuletztAktualisiert,
            K.AuftragUnterschriftsdatum, K.AuftragKwp, K.AuftragModule, K.AuftragWechselrichter, K.AuftragWrLeistungKw,
            K.AuftragSpeicherVorhanden, K.AuftragSpeicher, K.AuftragSpeicherKwh,
            K.AuftragWallboxVorhanden, K.AuftragWallbox, K.AuftragWallboxKw,
        })
            Assert.Null(o.PropertyName(key));
    }

    [Fact]
    public void Nab_status_values_are_removed_from_the_instance()
    {
        var o = Load();

        Assert.Equal(string.Empty, o.NabStatusValues.Complete);
        Assert.Equal(string.Empty, o.NabStatusValues.Incomplete);
    }

    [Fact]
    public void Project_structure_settings_start_empty_and_note_prefix_is_the_default()
    {
        var o = Load();

        Assert.True(o.ObjectIsDeal);
        Assert.Empty(o.ContactAssociationLabel);
        Assert.Equal("PV-Pilot", o.NotePrefix);
        Assert.All(o.DealProperties.Values, v => Assert.True(string.IsNullOrWhiteSpace(v)));
    }

    [Fact]
    public void Status_properties_per_card_are_prepared_but_inactive_until_the_structure_is_read()
    {
        var o = Load();

        Assert.Equal(3, o.StatusProperties.Count);
        Assert.All(o.StatusProperties, p => Assert.True(string.IsNullOrWhiteSpace(p.PropertyName)));
        Assert.All(o.StatusProperties, p => Assert.Empty(p.Values));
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
