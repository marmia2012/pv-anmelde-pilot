using System.Net;
using Microsoft.Extensions.Configuration;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Processes;
using PvAutopilot.Sources.HubSpot;
using PvAutopilot.Sources.HubSpot.Mapping;
using K = PvAutopilot.Sources.HubSpot.HubSpotPropertyKeys;

namespace PvAutopilot.Tests.Sources.HubSpot;

/// <summary>Kundendaten vom verknüpften Kontakt statt vom Deal (HubSpot:ContactProperties). Alle Daten erfunden.</summary>
public class HubSpotContactValidationTests
{
    private static readonly string[] CustomerKeys =
        [K.KundeAnrede, K.KundeVorname, K.KundeNachname, K.KundeEmail, K.KundeTelefon, K.KundeStrasse, K.KundeHausnummer, K.KundePlz, K.KundeOrt];

    [Fact]
    public void Key_with_a_value_in_both_properties_and_contact_properties_is_a_startup_error()
    {
        var options = HubSpotRig.DefaultOptions();
        options.ContactProperties[K.KundeVorname] = "firstname";

        var error = Assert.Single(HubSpotOptionsValidator.Errors(options));
        Assert.Contains(K.KundeVorname, error);
        Assert.Contains("ContactProperties", error);
    }

    [Theory]
    [InlineData("AnlagePlz")]
    [InlineData("Foo")]
    [InlineData("ReonicProjectId")]
    public void Key_not_allowed_for_the_contact_is_a_startup_error(string key)
    {
        var options = HubSpotRig.DefaultOptions();
        options.ContactProperties[key] = "something";

        var error = Assert.Single(HubSpotOptionsValidator.Errors(options));
        Assert.Contains(key, error);
        Assert.Contains("ContactProperties", error);
    }

    [Fact]
    public void Empty_contact_value_with_the_same_key_in_properties_is_no_error()
    {
        var options = HubSpotRig.DefaultOptions();
        options.ContactProperties[K.KundeVorname] = "";
        options.ContactProperties[K.KundeNachname] = "   ";

        Assert.Empty(HubSpotOptionsValidator.Errors(options));
    }

    [Fact]
    public void Contact_keys_moved_out_of_properties_are_valid()
    {
        var options = HubSpotRig.DefaultOptions();
        foreach (var key in CustomerKeys)
        {
            options.Properties.Remove(key);
            options.ContactProperties[key] = "contact_" + key;
        }

        Assert.Empty(HubSpotOptionsValidator.Errors(options));
    }

    [Fact]
    public void Error_messages_name_the_key_but_never_a_value()
    {
        var options = HubSpotRig.DefaultOptions();
        options.ContactProperties[K.KundeVorname] = "geheimer_kontakt_wert";
        options.ContactProperties["Foo"] = "anderer_geheimer_wert";

        var errors = HubSpotOptionsValidator.Errors(options);

        Assert.Equal(2, errors.Count);
        Assert.All(errors, e =>
        {
            Assert.DoesNotContain("geheimer_kontakt_wert", e);
            Assert.DoesNotContain("anderer_geheimer_wert", e);
            Assert.DoesNotContain(HubSpotRig.PropertyName(K.KundeVorname), e);
        });
        Assert.Contains(errors, e => e.Contains(K.KundeVorname));
        Assert.Contains(errors, e => e.Contains("Foo"));
    }

    [Fact]
    public void Contact_key_in_different_case_is_valid()
    {
        var options = HubSpotRig.DefaultOptions();
        options.Properties.Remove(K.KundeVorname);
        options.ContactProperties["kundeVorname"] = "firstname";

        Assert.Empty(HubSpotOptionsValidator.Errors(options));
        Assert.Equal("firstname", options.ContactPropertyName(K.KundeVorname));
    }

    [Fact]
    public void Same_key_in_properties_and_contact_properties_with_different_case_is_a_startup_error()
    {
        var options = HubSpotRig.DefaultOptions();
        options.Properties.Remove(K.KundeVorname);
        options.Properties["kundevorname"] = "kunde_vorname";
        options.ContactProperties[K.KundeVorname] = "firstname";

        var error = Assert.Single(HubSpotOptionsValidator.Errors(options));
        Assert.Contains(K.KundeVorname, error);
        Assert.DoesNotContain("firstname", error);
        Assert.DoesNotContain("kunde_vorname", error);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Two_entries_differing_only_in_case_are_a_startup_error_naming_both_keys_but_no_value(bool inContactProperties)
    {
        var options = HubSpotRig.DefaultOptions();
        var map = inContactProperties ? options.ContactProperties : options.Properties;
        if (!inContactProperties)
            map.Remove(K.KundeVorname);
        map[K.KundeVorname] = "wert_eins_geheim";
        map["kundevorname"] = "wert_zwei_geheim";
        if (inContactProperties)
            options.Properties.Remove(K.KundeVorname);

        var errors = HubSpotOptionsValidator.Errors(options);

        var error = Assert.Single(errors, e => e.Contains("doppelt"));
        Assert.Contains(K.KundeVorname, error);
        Assert.Contains("kundevorname", error);
        Assert.All(errors, e =>
        {
            Assert.DoesNotContain("wert_eins_geheim", e);
            Assert.DoesNotContain("wert_zwei_geheim", e);
        });
    }
}

public class HubSpotContactSourceTests
{
    private const string ContactId = "555";
    private const string Vorname = "Zacharias";
    private const string Nachname = "Quellenberg";
    private const string Email = "zacharias.quellenberg@example.org";
    private const string Telefon = "0203 999888";

    private static readonly Dictionary<string, string> ContactNames = new()
    {
        [K.KundeAnrede] = "salutation",
        [K.KundeVorname] = "firstname",
        [K.KundeNachname] = "lastname",
        [K.KundeEmail] = "email",
        [K.KundeTelefon] = "phone",
        [K.KundeStrasse] = "address",
        [K.KundePlz] = "zip",
        [K.KundeOrt] = "city",
    };

    private readonly HubSpotRig _rig = new();

    public HubSpotContactSourceTests()
    {
        _rig.AddAttachments("1001", "f1", "2026-11-01T10:00:00Z");
        _rig.AddFile("f1", "Vollmacht_Test", "pdf", "2026-11-01T10:00:00Z");
    }

    private void MoveCustomerToContact()
    {
        foreach (var (key, name) in ContactNames)
        {
            _rig.Options.Properties.Remove(key);
            _rig.Options.ContactProperties[key] = name;
        }
        // Hausnummer bleibt am Deal (in diesem Aufbau gibt es sie am Kontakt nicht).
        var deal = HubSpotRig.BaseDeal();
        foreach (var key in ContactNames.Keys)
            deal.Remove(key);
        _rig.SetDeal(deal);
    }

    private void MapAssociations(params string[] ids) =>
        _rig.Handler.Get($"crm/v4/objects/0-3/{HubSpotRig.DealId}/associations/contacts",
            new { results = ids.Select(i => new { toObjectId = long.Parse(i) }) });

    private void MapContact(string id = ContactId, Dictionary<string, string?>? extra = null)
    {
        var properties = new Dictionary<string, string?>
        {
            ["salutation"] = "Herr", ["firstname"] = Vorname, ["lastname"] = Nachname, ["email"] = Email, ["phone"] = Telefon,
            ["address"] = "Kontaktstraße", ["zip"] = "47059", ["city"] = "Duisburg",
        };
        foreach (var (k, v) in extra ?? [])
            properties[k] = v;
        _rig.Handler.Get($"crm/v3/objects/contacts/{id}", new { id, properties });
    }

    private IEnumerable<RecordedRequest> ContactRequests =>
        _rig.Handler.Requests.Where(r => r.Path.Contains("contacts", StringComparison.Ordinal));

    [Fact]
    public async Task Single_contact_supplies_customer_name_email_phone_and_requests_the_contact_property_names()
    {
        MoveCustomerToContact();
        MapAssociations(ContactId);
        MapContact();

        var data = await _rig.ReadAsync();

        Assert.NotNull(data.Anlagenbetreiber);
        Assert.Equal(("Herr", Vorname, Nachname, Email, Telefon),
            (data.Anlagenbetreiber.Anrede, data.Anlagenbetreiber.Vorname, data.Anlagenbetreiber.Nachname, data.Anlagenbetreiber.Email, data.Anlagenbetreiber.Telefon));

        var contactGet = Assert.Single(_rig.Handler.Requests, r => r.Path == $"crm/v3/objects/contacts/{ContactId}");
        Assert.Equal(ContactNames.Values.Order(), contactGet.RequestedProperties.Order());
        // Die Kontakt-Namen stehen nicht im Deal-Abruf.
        var dealGet = Assert.Single(_rig.Handler.Requests, r => r.Path == $"crm/v3/objects/0-3/{HubSpotRig.DealId}");
        Assert.DoesNotContain("firstname", dealGet.RequestedProperties);
        Assert.Empty(_rig.Handler.Writes);
    }

    [Fact]
    public async Task Plant_address_is_the_contact_address_when_the_deal_has_no_plant_values()
    {
        MoveCustomerToContact();
        MapAssociations(ContactId);
        MapContact();
        var deal = HubSpotRig.BaseDeal();
        foreach (var key in ContactNames.Keys)
            deal.Remove(key);
        deal[K.KundeHausnummer] = "12";
        _rig.SetDeal(deal);

        var data = await _rig.ReadAsync();

        Assert.Equal(new PostalAddress("Kontaktstraße", "12", "47059", "Duisburg"), data.Anlagenadresse);
    }

    [Fact]
    public async Task Plant_values_on_the_deal_take_precedence_over_the_contact_address()
    {
        MoveCustomerToContact();
        MapAssociations(ContactId);
        MapContact();
        var deal = HubSpotRig.BaseDeal();
        foreach (var key in ContactNames.Keys)
            deal.Remove(key);
        deal[K.AnlageStrasse] = "Sonnenallee";
        deal[K.AnlageHausnummer] = "3b";
        deal[K.AnlagePlz] = "47137";
        deal[K.AnlageOrt] = "Oberhausen";
        _rig.SetDeal(deal);

        var data = await _rig.ReadAsync();

        Assert.Equal(new PostalAddress("Sonnenallee", "3b", "47137", "Oberhausen"), data.Anlagenadresse);
        Assert.Equal(Vorname, data.Anlagenbetreiber!.Vorname);
    }

    [Fact]
    public async Task Key_only_in_properties_is_read_from_the_deal_even_with_a_contact()
    {
        MoveCustomerToContact();
        MapAssociations(ContactId);
        // Der Kontakt führt zufällig auch eine Property mit dem Deal-Namen; sie darf nicht gelesen werden.
        MapContact(extra: new() { [HubSpotRig.PropertyName(K.KundeIban)] = "DE00 0000 0000 0000 0000 00" });

        var data = await _rig.ReadAsync();

        // KundeIban steht nur in Properties -> vom Deal (BaseDeal).
        Assert.Equal("DE02120300000000202051", data.Anlagenbetreiber!.Iban);
        Assert.Equal("reonic-42", data.PlanningProjectId);
    }

    [Fact]
    public async Task No_contact_is_a_problem()
    {
        MoveCustomerToContact();
        MapAssociations();

        var data = await _rig.ReadAsync();

        Assert.Contains(HubSpotCrmProjectSource.ContactMissing, data.Problems);
        Assert.DoesNotContain(_rig.Handler.Requests, r => r.Path.StartsWith("crm/v3/objects/contacts/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Several_contacts_are_ambiguous_and_no_contact_is_read()
    {
        MoveCustomerToContact();
        MapAssociations("555", "556", "557");
        MapContact("555");

        var data = await _rig.ReadAsync();

        Assert.Contains(HubSpotCrmProjectSource.ContactAmbiguous(3), data.Problems);
        Assert.DoesNotContain(HubSpotCrmProjectSource.ContactMissing, data.Problems);
        Assert.DoesNotContain(_rig.Handler.Requests, r => r.Path.StartsWith("crm/v3/objects/contacts/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Contact_that_returns_404_is_a_problem_not_an_exception()
    {
        MoveCustomerToContact();
        MapAssociations(ContactId);
        // Kein Route für den Kontakt -> 404.

        var data = await _rig.ReadAsync();

        Assert.Contains(HubSpotCrmProjectSource.ContactNotFound, data.Problems);
    }

    [Fact]
    public async Task Contact_that_returns_403_is_a_technical_error()
    {
        MoveCustomerToContact();
        MapAssociations(ContactId);
        _rig.Handler.Get($"crm/v3/objects/contacts/{ContactId}", HttpStatusCode.Forbidden);

        await Assert.ThrowsAsync<HttpRequestException>(() => _rig.ReadAsync());
    }

    [Fact]
    public async Task Without_contact_properties_no_contact_association_is_requested_and_the_result_is_unchanged()
    {
        var data = await _rig.ReadAsync();

        Assert.Empty(data.Problems);
        Assert.Equal(new Person("Frau", "Erika", "Mustermann", "erika.mustermann@example.org", "0203 555010", "DE02120300000000202051"),
            data.Anlagenbetreiber);
        Assert.Equal(new PostalAddress("Beispielweg", "7", "47051", "Duisburg"), data.Anlagenadresse);
        Assert.Empty(ContactRequests);
    }

    [Fact]
    public async Task Only_empty_contact_properties_count_as_not_using_the_contact()
    {
        _rig.Options.ContactProperties[K.KundeVorname] = "";

        var data = await _rig.ReadAsync();

        Assert.Empty(data.Problems);
        Assert.Empty(ContactRequests);
    }

    [Fact]
    public async Task Logs_contain_no_contact_values_or_names()
    {
        MoveCustomerToContact();
        MapAssociations(ContactId);
        MapContact();
        await _rig.ReadAsync();

        MapAssociations("555", "556");
        await _rig.ReadAsync();

        var log = _rig.SourceLog.All;
        Assert.NotEmpty(_rig.SourceLog.Messages);
        foreach (var secret in new[] { Vorname, Nachname, Email, Telefon, "Kontaktstraße", "47059" })
            Assert.DoesNotContain(secret, log);
    }

    [Fact]
    public void ResolveValue_prefers_contact_for_contact_keys_and_never_falls_back_to_the_deal()
    {
        MoveCustomerToContact();
        // Auch wenn der Schlüssel (an der Startvalidierung vorbei) zusätzlich am Deal zugeordnet ist und der Deal einen Wert hat,
        // gilt für Kontakt-Schlüssel nur der Kontakt: kein stiller Rückfall auf den Deal.
        _rig.Options.Properties[K.KundeVorname] = "deal_vorname";
        var deal = new PvAutopilot.Sources.HubSpot.Api.HubSpotObject("1",
            new Dictionary<string, string?>
            {
                ["firstname"] = "vom-deal", ["deal_vorname"] = "vom-deal", [HubSpotRig.PropertyName(K.KundeIban)] = "IBAN-DEAL",
            });
        var contactWithoutName = new PvAutopilot.Sources.HubSpot.Api.HubSpotObject("9", new Dictionary<string, string?>());

        Assert.Null(DealMapper.ResolveValue(deal, null, _rig.Options, K.KundeVorname));
        Assert.Null(DealMapper.ResolveValue(deal, contactWithoutName, _rig.Options, K.KundeVorname));
        Assert.Equal("IBAN-DEAL", DealMapper.ResolveValue(deal, null, _rig.Options, K.KundeIban));
    }

    [Fact]
    public async Task Contact_key_configured_in_different_case_is_read_from_the_contact()
    {
        MoveCustomerToContact();
        _rig.Options.ContactProperties.Remove(K.KundeVorname);
        _rig.Options.ContactProperties["kundeVorname"] = "firstname";
        MapAssociations(ContactId);
        MapContact();

        var data = await _rig.ReadAsync();

        Assert.Equal(Vorname, data.Anlagenbetreiber!.Vorname);
    }

    [Fact]
    public async Task Missing_contact_value_is_reported_with_the_contact_as_source()
    {
        MoveCustomerToContact();
        MapAssociations(ContactId);
        MapContact(extra: new() { ["firstname"] = null });

        var data = await _rig.ReadAsync();

        Assert.Null(data.Anlagenbetreiber);
        Assert.Contains(data.Problems, p => p.Contains("Anlagenbetreiber") && p.Contains("KundeVorname (Kontakt)"));
    }

    [Fact]
    public async Task Missing_deal_value_is_reported_without_contact_source()
    {
        var deal = HubSpotRig.BaseDeal();
        deal[K.KundeVorname] = null;
        _rig.SetDeal(deal);

        var data = await _rig.ReadAsync();

        var problem = Assert.Single(data.Problems, p => p.Contains("Anlagenbetreiber"));
        Assert.Contains(K.KundeVorname, problem);
        Assert.DoesNotContain("(Kontakt)", problem);
    }

    [Fact]
    public async Task Association_request_with_403_is_a_technical_error()
    {
        MoveCustomerToContact();
        _rig.Handler.Get($"crm/v4/objects/0-3/{HubSpotRig.DealId}/associations/contacts", HttpStatusCode.Forbidden);

        await Assert.ThrowsAsync<HttpRequestException>(() => _rig.ReadAsync());
    }

    private void MapPagedAssociations(string firstPageId, string secondPageId) =>
        _rig.Handler.Map(HttpMethod.Get, $"crm/v4/objects/0-3/{HubSpotRig.DealId}/associations/contacts", r =>
            r.Query.Contains("after=cursor2", StringComparison.Ordinal)
                ? HubSpotHandler.Json(new { results = new[] { new { toObjectId = long.Parse(secondPageId) } } })
                : HubSpotHandler.Json(new
                {
                    results = new[] { new { toObjectId = long.Parse(firstPageId) } },
                    paging = new { next = new { after = "cursor2" } },
                }));

    [Fact]
    public async Task Same_contact_id_on_two_association_pages_counts_as_one_contact()
    {
        MoveCustomerToContact();
        MapPagedAssociations(ContactId, ContactId);
        MapContact();

        var data = await _rig.ReadAsync();

        Assert.Equal(2, _rig.Handler.Requests.Count(r => r.Path.EndsWith("associations/contacts", StringComparison.Ordinal)));
        Assert.Equal(Vorname, data.Anlagenbetreiber!.Vorname);
        Assert.DoesNotContain(data.Problems, p => p.Contains("Kontakt"));
    }

    [Fact]
    public async Task Different_contact_ids_on_two_association_pages_are_ambiguous()
    {
        MoveCustomerToContact();
        MapPagedAssociations("555", "556");
        MapContact();

        var data = await _rig.ReadAsync();

        Assert.Contains(HubSpotCrmProjectSource.ContactAmbiguous(2), data.Problems);
        Assert.DoesNotContain(_rig.Handler.Requests, r => r.Path.StartsWith("crm/v3/objects/contacts/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Street_with_house_number_in_contact_address_is_split_when_house_number_is_not_mapped()
    {
        MoveCustomerToContact();
        _rig.Options.Properties.Remove(K.KundeHausnummer);
        var deal = HubSpotRig.BaseDeal();
        foreach (var key in ContactNames.Keys.Append(K.KundeHausnummer))
            deal.Remove(key);
        _rig.SetDeal(deal);
        MapAssociations(ContactId);
        MapContact(extra: new() { ["address"] = "Kontaktstraße 12" });

        var data = await _rig.ReadAsync();

        Assert.Empty(data.Problems);
        Assert.Equal(new PostalAddress("Kontaktstraße", "12", "47059", "Duisburg"), data.Anlagenadresse);
    }
}

public class HubSpotContactStructureTests
{
    private readonly HubSpotRig _rig = new();

    private HubSpotStructureReader Reader() =>
        new(_rig.Api, HubSpotRig.Wrap(_rig.Options), Microsoft.Extensions.Logging.Abstractions.NullLogger<HubSpotStructureReader>.Instance);

    [Fact]
    public async Task Structure_contains_the_contact_properties()
    {
        HubSpotStructureReaderTests.MapStructure(_rig.Handler);

        var structure = await Reader().ReadAsync(default);

        var firstname = Assert.Single(structure.ContactProperties);
        Assert.Equal(("firstname", "Vorname", "string"), (firstname.Name, firstname.Label, firstname.Type));
        Assert.Null(structure.ContactPropertiesNote);
        Assert.Contains(_rig.Handler.Requests, r => r.Path == "crm/v3/properties/contacts");
    }

    [Fact]
    public async Task Missing_contact_scope_yields_an_empty_list_and_a_hint_but_no_error()
    {
        HubSpotStructureReaderTests.MapStructure(_rig.Handler);
        _rig.Handler.Get("crm/v3/properties/contacts", HttpStatusCode.Forbidden);

        var structure = await Reader().ReadAsync(default);

        Assert.Empty(structure.ContactProperties);
        Assert.Contains("crm.objects.contacts.read", structure.ContactPropertiesNote);
        Assert.Equal(["p1", "p2"], structure.Pipelines.Select(p => p.Id));
        Assert.NotEmpty(structure.Properties);
    }

    [Fact]
    public async Task Other_contact_property_errors_are_thrown()
    {
        HubSpotStructureReaderTests.MapStructure(_rig.Handler);
        _rig.Handler.Get("crm/v3/properties/contacts", HttpStatusCode.InternalServerError);

        await Assert.ThrowsAsync<HttpRequestException>(() => Reader().ReadAsync(default));
    }
}

public class ReinsolarInstanceConfigTests
{
    private static HubSpotOptions Load()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "config", "instances", "reinsolar", "instance.json")))
            dir = dir.Parent;
        Assert.NotNull(dir);

        var config = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(dir.FullName, "config", "instances", "reinsolar", "instance.json"), optional: false)
            .Build();
        return config.GetSection("HubSpot").Get<HubSpotOptions>()!;
    }

    [Fact]
    public void Reinsolar_instance_config_passes_validation()
    {
        Assert.Empty(HubSpotOptionsValidator.Errors(Load()));
    }

    [Fact]
    public void Start_rule_is_active_for_the_termine_an_kunde_gesendet_stage()
    {
        var start = Assert.Single(Load().TriggerRules, r => r.Kind == ProcessTriggerKind.Start);

        Assert.Equal("dealstage", start.PropertyName);
        Assert.Equal(["1439058114"], start.Values);
    }

    [Fact]
    public void Instance_has_no_cancelled_rule()
    {
        Assert.DoesNotContain(Load().TriggerRules, r => r.Kind == ProcessTriggerKind.Cancelled);
    }

    [Fact]
    public void Contact_properties_and_deal_properties_do_not_overlap_and_contact_is_used()
    {
        var o = Load();

        Assert.True(o.UsesContact);
        Assert.Equal("firstname", o.ContactPropertyName(K.KundeVorname));
        Assert.Equal("email", o.ContactPropertyName(K.KundeEmail));
        var overlap = o.ContactProperties.Where(c => !string.IsNullOrWhiteSpace(c.Value))
            .Select(c => c.Key).Where(k => o.PropertyName(k) is not null).ToList();
        Assert.True(overlap.Count == 0, "Überschneidung: " + string.Join(", ", overlap));
    }

    [Fact]
    public void Deal_properties_are_mapped_to_the_reinsolar_portal_names()
    {
        var o = Load();

        Assert.Equal("reonic_projekt_id", o.PropertyName(K.ReonicProjectId));
        Assert.Equal("elektroinstallation", o.PropertyName(K.TerminElektroinstallation));
        Assert.Equal("dachmontage", o.PropertyName(K.TerminDachmontage));
        Assert.Equal("pv_gesamtleistung_kwp", o.PropertyName(K.AuftragKwp));
    }
}
