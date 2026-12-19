using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Mastr;
using PvAutopilot.Core.Notifications;
using PvAutopilot.Core.Processes;
using PvAutopilot.Core.Sources;
using PvAutopilot.Core.Submission;
using PvAutopilot.Sources.HubSpot;
using K = PvAutopilot.Sources.HubSpot.HubSpotPropertyKeys;

namespace PvAutopilot.Tests.Sources.HubSpot;

/// <summary>Arbeitsobjekt ist das Projekt (kein Deal): simuliertes HubSpot, alle Daten erfunden.</summary>
internal sealed class ProjectObjectRig
{
    public const string ObjectType = "0-970";
    public const string ProjectId = "9001";
    public const string LinkedDealId = "301";

    public HubSpotRig Rig { get; } = new();
    public HubSpotHandler Handler => Rig.Handler;
    public HubSpotOptions Options => Rig.Options;

    public ProjectObjectRig()
    {
        Options.ObjectTypeId = ObjectType;
        SetProject(HubSpotRig.BaseDeal());
    }

    /// <summary>Probleme ohne die fehlende EVU-Vollmacht (der Aufbau hat keine Notizen am Projekt).</summary>
    public static IEnumerable<string> WithoutVollmacht(CrmProjectData data) =>
        data.Problems.Where(p => !p.StartsWith("EVU-Vollmacht fehlt", StringComparison.Ordinal));

    public Task<CrmProjectData> Read() => Rig.Source().GetProjectAsync(ProjectId, default);

    /// <summary>Werte des Projekts unter ihren konfigurierten Property-Namen.</summary>
    public void SetProject(Dictionary<string, string?> byKey) =>
        Handler.Get($"crm/v3/objects/{ObjectType}/{ProjectId}", new
        {
            id = ProjectId,
            properties = byKey.ToDictionary(kv => Options.PropertyName(kv.Key) ?? kv.Key, kv => kv.Value),
        });

    /// <summary>Verschiebt Schlüssel vom Projekt an den verknüpften Deal (eigener Property-Name <c>deal_...</c>).</summary>
    public void MoveToLinkedDeal(params string[] keys)
    {
        foreach (var key in keys)
        {
            Options.Properties.Remove(key);
            Options.DealProperties[key] = DealName(key);
        }
    }

    public static string DealName(string key) => "deal_" + HubSpotRig.PropertyName(key);

    public void MapDealAssociations(params string[] ids) =>
        Handler.Get($"crm/v4/objects/{ObjectType}/{ProjectId}/associations/deals",
            new { results = ids.Select(i => new { toObjectId = long.Parse(i) }) });

    public void SetLinkedDeal(Dictionary<string, string?> byKey, string id = LinkedDealId) =>
        Handler.Get($"crm/v3/objects/deals/{id}", new
        {
            id,
            properties = byKey.ToDictionary(kv => Options.DealPropertyName(kv.Key) ?? kv.Key, kv => kv.Value),
        });

    public void MapContactAssociations(params (string Id, string[] Labels)[] contacts) =>
        Handler.Get($"crm/v4/objects/{ObjectType}/{ProjectId}/associations/contacts",
            new
            {
                results = contacts.Select(c => new
                {
                    toObjectId = long.Parse(c.Id),
                    associationTypes = c.Labels.Select(l => new { category = "USER_DEFINED", typeId = 1, label = l }),
                }),
            });

    public void SetContact(string id, Dictionary<string, string?> properties) =>
        Handler.Get($"crm/v3/objects/contacts/{id}", new { id, properties });

    public IEnumerable<RecordedRequest> Requests(string path) => Handler.Requests.Where(r => r.Path == path);

    public bool Asked(string pathPart) => Handler.Requests.Any(r => r.Path.Contains(pathPart, StringComparison.Ordinal));
}

/// <summary>A1: Werte aus <c>HubSpot:DealProperties</c> kommen vom verknüpften Deal.</summary>
public class HubSpotLinkedDealTests
{
    private readonly ProjectObjectRig _p = new();

    public HubSpotLinkedDealTests()
    {
        _p.MoveToLinkedDeal(K.ReonicProjectId);
        _p.SetLinkedDeal(new() { [K.ReonicProjectId] = "reonic-777" });
    }

    [Fact]
    public async Task Value_is_read_from_the_single_linked_deal_and_not_from_the_project()
    {
        _p.MapDealAssociations(ProjectObjectRig.LinkedDealId);

        var data = await _p.Read();

        Assert.Equal("reonic-777", data.PlanningProjectId);
        Assert.Empty(ProjectObjectRig.WithoutVollmacht(data));
        var dealGet = Assert.Single(_p.Requests($"crm/v3/objects/deals/{ProjectObjectRig.LinkedDealId}"));
        Assert.Equal([ProjectObjectRig.DealName(K.ReonicProjectId)], dealGet.RequestedProperties);
        var projectGet = Assert.Single(_p.Requests($"crm/v3/objects/{ProjectObjectRig.ObjectType}/{ProjectObjectRig.ProjectId}"));
        Assert.DoesNotContain(ProjectObjectRig.DealName(K.ReonicProjectId), projectGet.RequestedProperties);
        Assert.DoesNotContain(HubSpotRig.PropertyName(K.ReonicProjectId), projectGet.RequestedProperties);
        Assert.Empty(_p.Handler.Writes);
    }

    [Fact]
    public async Task No_linked_deal_is_a_problem_and_no_deal_is_read()
    {
        _p.MapDealAssociations();

        var data = await _p.Read();

        Assert.Contains(HubSpotCrmProjectSource.DealMissing, data.Problems);
        Assert.Null(data.PlanningProjectId);
        Assert.False(_p.Asked("crm/v3/objects/deals/"));
    }

    [Fact]
    public async Task Several_linked_deals_are_ambiguous_and_no_deal_is_read()
    {
        _p.MapDealAssociations("301", "302", "303");

        var data = await _p.Read();

        Assert.Contains(HubSpotCrmProjectSource.DealAmbiguous(3), data.Problems);
        Assert.DoesNotContain(HubSpotCrmProjectSource.DealMissing, data.Problems);
        Assert.False(_p.Asked("crm/v3/objects/deals/"));
    }

    [Fact]
    public async Task Linked_deal_that_returns_404_is_a_problem_not_an_exception()
    {
        _p.MapDealAssociations("999");
        // Keine Route für Deal 999 -> 404.

        var data = await _p.Read();

        Assert.Contains(HubSpotCrmProjectSource.DealNotLinked, data.Problems);
    }

    [Fact]
    public async Task Linked_deal_that_returns_403_is_a_technical_error()
    {
        _p.MapDealAssociations(ProjectObjectRig.LinkedDealId);
        _p.Handler.Get($"crm/v3/objects/deals/{ProjectObjectRig.LinkedDealId}", HttpStatusCode.Forbidden);

        await Assert.ThrowsAsync<HttpRequestException>(() => _p.Read());
    }

    [Fact]
    public async Task Same_deal_on_two_association_pages_counts_as_one_deal()
    {
        _p.Handler.Map(HttpMethod.Get, $"crm/v4/objects/{ProjectObjectRig.ObjectType}/{ProjectObjectRig.ProjectId}/associations/deals", r =>
            r.Query.Contains("after=", StringComparison.Ordinal)
                ? HubSpotHandler.Json(new { results = new[] { new { toObjectId = 301L } } })
                : HubSpotHandler.Json(new { results = new[] { new { toObjectId = 301L } }, paging = new { next = new { after = "2" } } }));

        var data = await _p.Read();

        Assert.Equal("reonic-777", data.PlanningProjectId);
        Assert.Empty(ProjectObjectRig.WithoutVollmacht(data));
    }

    [Fact]
    public async Task Without_deal_properties_no_deal_association_is_requested()
    {
        var rig = new ProjectObjectRig();

        var data = await rig.Read();

        Assert.Equal("reonic-42", data.PlanningProjectId);
        Assert.False(rig.Asked("associations/deals"));
        Assert.False(rig.Asked("crm/v3/objects/deals/"));
    }

    [Fact]
    public async Task Only_empty_deal_properties_count_as_not_using_the_deal()
    {
        var rig = new ProjectObjectRig();
        rig.Options.DealProperties[K.ReonicProjectId] = "  ";

        await rig.Read();

        Assert.False(rig.Asked("associations/deals"));
    }

    [Fact]
    public async Task When_the_object_is_a_deal_deal_properties_are_ignored_by_the_reader()
    {
        // Umgehung der Startprüfung: bei 0-3 gibt es keinen "verknüpften Deal".
        var rig = new HubSpotRig();
        rig.Options.DealProperties[K.ReonicProjectId] = "anderer_name";

        var data = await rig.ReadAsync();

        Assert.Equal("reonic-42", data.PlanningProjectId);
        Assert.DoesNotContain(rig.Handler.Requests, r => r.Path.Contains("associations/deals", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Missing_value_at_the_linked_deal_is_reported_with_the_deal_as_source()
    {
        _p.MoveToLinkedDeal(K.KundeNachname);
        _p.MapDealAssociations(ProjectObjectRig.LinkedDealId);
        _p.SetLinkedDeal(new() { [K.ReonicProjectId] = "reonic-777", [K.KundeNachname] = null });

        var data = await _p.Read();

        Assert.Contains(data.Problems, p => p.Contains($"{K.KundeNachname} (Deal)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Logs_contain_deal_ids_and_counts_but_no_values()
    {
        _p.MapDealAssociations(ProjectObjectRig.LinkedDealId);

        await _p.Read();

        Assert.Contains(ProjectObjectRig.LinkedDealId, _p.Rig.SourceLog.All);
        Assert.DoesNotContain("reonic-777", _p.Rig.SourceLog.All);
        Assert.DoesNotContain("Mustermann", _p.Rig.SourceLog.All);
    }

    // MaStR-Login am verknüpften Deal

    private HubSpotMastrCredentialStore Store(CapturingLogger<HubSpotMastrCredentialStore> log) =>
        new(_p.Rig.Api, HubSpotRig.Wrap(_p.Options), log);

    [Fact]
    public async Task Mastr_login_is_read_from_the_single_linked_deal_only()
    {
        _p.MoveToLinkedDeal(K.MastrBenutzername, K.MastrPasswort);
        _p.MapDealAssociations(ProjectObjectRig.LinkedDealId);
        _p.SetLinkedDeal(new() { [K.MastrBenutzername] = "deal-login", [K.MastrPasswort] = "deal-pw-3" });
        var log = new CapturingLogger<HubSpotMastrCredentialStore>();

        var credentials = await Store(log).GetAsync(ProjectObjectRig.ProjectId, default);

        Assert.Equal(new MastrCredentials("deal-login", "deal-pw-3"), credentials);
        Assert.Empty(_p.Requests($"crm/v3/objects/{ProjectObjectRig.ObjectType}/{ProjectObjectRig.ProjectId}"));
        Assert.DoesNotContain("deal-login", log.All);
        Assert.DoesNotContain("deal-pw-3", log.All);
        Assert.Empty(_p.Handler.Writes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task Mastr_login_is_null_when_the_linked_deal_is_missing_or_ambiguous(int dealCount)
    {
        _p.MoveToLinkedDeal(K.MastrBenutzername, K.MastrPasswort);
        _p.MapDealAssociations(Enumerable.Range(301, dealCount).Select(i => i.ToString()).ToArray());

        Assert.Null(await Store(new()).GetAsync(ProjectObjectRig.ProjectId, default));
        Assert.False(_p.Asked("crm/v3/objects/deals/"));
    }

    [Theory]
    [InlineData(0, "kein verknüpfter Kontakt am Vorgang")]
    [InlineData(2, "mehrere verknüpfte Kontakte am Vorgang (2)")]
    public async Task Mastr_lookup_names_the_reason_when_the_contact_is_missing_or_ambiguous(int contactCount, string reason)
    {
        _p.Options.Properties.Remove(K.MastrBenutzername);
        _p.Options.Properties.Remove(K.MastrPasswort);
        _p.Options.ContactProperties[K.MastrBenutzername] = "contact_mastr_user";
        _p.Options.ContactProperties[K.MastrPasswort] = "contact_mastr_pw";
        _p.MapContactAssociations(Enumerable.Range(501, contactCount).Select(i => (i.ToString(), Array.Empty<string>())).ToArray());

        var lookup = await Store(new()).LookupAsync(ProjectObjectRig.ProjectId, default);

        Assert.Null(lookup.Credentials);
        Assert.Contains(reason, lookup.Problem);
    }

    [Theory]
    [InlineData(0, "kein verknüpfter Deal")]
    [InlineData(2, "mehrere verknüpfte Deals am Vorgang (2)")]
    public async Task Mastr_lookup_names_the_reason_when_the_linked_deal_is_missing_or_ambiguous(int dealCount, string reason)
    {
        _p.MoveToLinkedDeal(K.MastrBenutzername, K.MastrPasswort);
        _p.MapDealAssociations(Enumerable.Range(301, dealCount).Select(i => i.ToString()).ToArray());

        var lookup = await Store(new()).LookupAsync(ProjectObjectRig.ProjectId, default);

        Assert.Null(lookup.Credentials);
        Assert.Contains(reason, lookup.Problem);
    }

    [Fact]
    public void Reader_problem_texts_name_the_process_neutrally()
    {
        string[] texts =
        [
            HubSpotContactReader.ContactMissing, HubSpotContactReader.ContactAmbiguous(2), HubSpotContactReader.ContactAmbiguousByLabel(0, "Kunde"),
            HubSpotLinkedDealReader.DealMissing, HubSpotLinkedDealReader.DealAmbiguous(2),
        ];

        Assert.All(texts, t =>
        {
            Assert.Contains("am Vorgang", t);
            Assert.DoesNotContain("am Deal", t);
            Assert.DoesNotContain("am Projekt", t);
        });
    }

    [Fact]
    public async Task Mastr_lookup_without_values_has_no_special_reason()
    {
        _p.MoveToLinkedDeal(K.MastrBenutzername, K.MastrPasswort);
        _p.MapDealAssociations(ProjectObjectRig.LinkedDealId);
        _p.SetLinkedDeal(new() { [K.MastrBenutzername] = "nur-login" });

        var lookup = await Store(new()).LookupAsync(ProjectObjectRig.ProjectId, default);

        Assert.Equal(new MastrCredentialLookup(null, null), lookup);
    }

    [Fact]
    public async Task Mastr_login_with_user_at_the_project_and_password_at_the_linked_deal_combines_both()
    {
        _p.MoveToLinkedDeal(K.MastrPasswort);
        var project = HubSpotRig.BaseDeal();
        project[K.MastrBenutzername] = "projekt-login";
        _p.SetProject(project);
        _p.MapDealAssociations(ProjectObjectRig.LinkedDealId);
        _p.SetLinkedDeal(new() { [K.MastrPasswort] = "deal-pw-4" });

        var credentials = await Store(new()).GetAsync(ProjectObjectRig.ProjectId, default);

        Assert.Equal(new MastrCredentials("projekt-login", "deal-pw-4"), credentials);
    }
}

/// <summary>A1/A4: Startprüfung für <c>HubSpot:DealProperties</c> und <c>HubSpot:NotePrefix</c>.</summary>
public class HubSpotDealPropertiesValidationTests
{
    private static HubSpotOptions ProjectOptions()
    {
        var o = HubSpotRig.DefaultOptions();
        o.ObjectTypeId = "0-970";
        return o;
    }

    [Theory]
    [InlineData("0-3")]
    [InlineData(" 0-3 ")]
    [InlineData("deals")]
    public void Deal_properties_with_the_deal_as_object_is_a_startup_error(string objectType)
    {
        var o = HubSpotRig.DefaultOptions();
        // Wie beim Laden (PostConfigure in AddHubSpot): "deals" wird zu "0-3".
        o.ObjectTypeId = HubSpotOptions.NormalizeObjectTypeId(objectType);
        o.Properties.Remove(K.ReonicProjectId);
        o.DealProperties[K.ReonicProjectId] = "geheimer_wert";

        var error = Assert.Single(HubSpotOptionsValidator.Errors(o));
        Assert.Contains("DealProperties", error);
        Assert.Contains(K.ReonicProjectId, error);
        Assert.DoesNotContain("geheimer_wert", error);
    }

    [Fact]
    public void Empty_deal_properties_with_the_deal_as_object_are_no_error()
    {
        var o = HubSpotRig.DefaultOptions();
        o.DealProperties[K.ReonicProjectId] = " ";

        Assert.Empty(HubSpotOptionsValidator.Errors(o));
    }

    [Fact]
    public void Deal_properties_for_another_object_are_valid_also_with_the_mastr_login()
    {
        var o = ProjectOptions();
        o.Properties.Remove(K.ReonicProjectId);
        o.DealProperties[K.ReonicProjectId] = "reonic_projekt_id";
        o.Properties.Remove(K.MastrBenutzername);
        o.DealProperties[K.MastrBenutzername] = "mastr_user";

        Assert.Empty(HubSpotOptionsValidator.Errors(o));
    }

    [Fact]
    public void Key_in_properties_and_deal_properties_is_a_startup_error_without_values()
    {
        var o = ProjectOptions();
        o.DealProperties[K.ReonicProjectId] = "geheimer_deal_wert";

        var error = Assert.Single(HubSpotOptionsValidator.Errors(o));
        Assert.Contains(K.ReonicProjectId, error);
        Assert.Contains("DealProperties", error);
        Assert.DoesNotContain("geheimer_deal_wert", error);
    }

    [Fact]
    public void Key_in_contact_properties_and_deal_properties_is_a_startup_error()
    {
        var o = ProjectOptions();
        o.Properties.Remove(K.KundeVorname);
        o.ContactProperties[K.KundeVorname] = "firstname";
        o.DealProperties[K.KundeVorname] = "deal_vorname";

        var error = Assert.Single(HubSpotOptionsValidator.Errors(o));
        Assert.Contains(K.KundeVorname, error);
        Assert.Contains("ContactProperties", error);
    }

    [Fact]
    public void Key_in_properties_and_deal_properties_with_different_case_is_a_startup_error()
    {
        var o = ProjectOptions();
        o.DealProperties["reonicprojectid"] = "x";

        Assert.NotEmpty(HubSpotOptionsValidator.Errors(o));
    }

    [Theory]
    [InlineData("Foo")]
    [InlineData("AnlagePlz")]
    public void Key_not_allowed_at_the_deal_is_a_startup_error(string key)
    {
        var o = ProjectOptions();
        o.DealProperties[key] = "something";

        var error = Assert.Single(HubSpotOptionsValidator.Errors(o));
        Assert.Contains(key, error);
        Assert.Contains("DealProperties", error);
    }

    [Fact]
    public void Two_deal_properties_differing_only_in_case_are_a_startup_error_without_values()
    {
        var o = ProjectOptions();
        o.Properties.Remove(K.ReonicProjectId);
        o.DealProperties[K.ReonicProjectId] = "wert_eins_geheim";
        o.DealProperties["reonicprojectid"] = "wert_zwei_geheim";

        var errors = HubSpotOptionsValidator.Errors(o);

        var error = Assert.Single(errors, e => e.Contains("doppelt", StringComparison.Ordinal));
        Assert.Contains(K.ReonicProjectId, error);
        Assert.All(errors, e =>
        {
            Assert.DoesNotContain("wert_eins_geheim", e);
            Assert.DoesNotContain("wert_zwei_geheim", e);
        });
    }

    [Fact]
    public void Empty_deal_value_with_the_same_key_in_properties_is_no_error()
    {
        var o = ProjectOptions();
        o.DealProperties[K.ReonicProjectId] = "";

        Assert.Empty(HubSpotOptionsValidator.Errors(o));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_note_prefix_is_a_startup_error(string prefix)
    {
        var o = HubSpotRig.DefaultOptions();
        o.NotePrefix = prefix;

        Assert.Contains(HubSpotOptionsValidator.Errors(o), e => e.Contains("NotePrefix", StringComparison.Ordinal));
    }

    [Fact]
    public void Default_note_prefix_is_pv_pilot_and_valid()
    {
        var o = HubSpotRig.DefaultOptions();

        Assert.Equal("PV-Pilot", o.NotePrefix);
        Assert.Empty(HubSpotOptionsValidator.Errors(o));
    }
}

/// <summary>A2: Kontaktauswahl über das Zuordnungslabel.</summary>
public class HubSpotContactAssociationLabelTests
{
    private const string Label = "Kunde";
    private readonly ProjectObjectRig _p = new();

    public HubSpotContactAssociationLabelTests()
    {
        foreach (var key in new[] { K.KundeVorname, K.KundeNachname })
        {
            _p.Options.Properties.Remove(key);
            _p.Options.ContactProperties[key] = key == K.KundeVorname ? "firstname" : "lastname";
        }
        _p.Options.ContactAssociationLabel = Label;
        _p.SetContact("555", new() { ["firstname"] = "Anna", ["lastname"] = "Eins" });
        _p.SetContact("556", new() { ["firstname"] = "Berta", ["lastname"] = "Zwei" });
        _p.SetContact("557", new() { ["firstname"] = "Carla", ["lastname"] = "Drei" });
    }

    private IEnumerable<string> ContactGets => _p.Handler.Requests
        .Where(r => r.Path.StartsWith("crm/v3/objects/contacts/", StringComparison.Ordinal)).Select(r => r.Path);

    private static bool IsContactProblem(string p) => p.StartsWith("HubSpot: mehrere Kontakte", StringComparison.Ordinal);

    [Fact]
    public async Task Single_contact_is_taken_even_without_a_label()
    {
        _p.MapContactAssociations(("555", []));

        var data = await _p.Read();

        Assert.Equal("Eins", data.Anlagenbetreiber!.Nachname);
        Assert.DoesNotContain(data.Problems, IsContactProblem);
    }

    [Fact]
    public async Task Single_contact_with_another_label_is_taken_too()
    {
        _p.MapContactAssociations(("555", ["Sonstiges"]));

        Assert.Equal("Eins", (await _p.Read()).Anlagenbetreiber!.Nachname);
    }

    [Theory]
    [InlineData("Kunde")]
    [InlineData("kunde")]
    [InlineData("KUNDE")]
    public async Task Of_several_contacts_the_one_with_the_label_is_taken_regardless_of_case(string actualLabel)
    {
        _p.MapContactAssociations(("555", ["Installateur"]), ("556", [actualLabel]), ("557", []));

        var data = await _p.Read();

        Assert.Equal("Zwei", data.Anlagenbetreiber!.Nachname);
        Assert.Equal(["crm/v3/objects/contacts/556"], ContactGets);
        Assert.DoesNotContain(data.Problems, IsContactProblem);
    }

    [Fact]
    public async Task One_contact_with_several_labels_including_the_configured_one_is_taken()
    {
        _p.MapContactAssociations(("555", ["Sonstiges", "Kunde"]), ("556", ["Sonstiges"]));

        Assert.Equal("Eins", (await _p.Read()).Anlagenbetreiber!.Nachname);
    }

    [Fact]
    public async Task Several_contacts_without_a_matching_label_are_ambiguous_and_no_contact_is_read()
    {
        _p.MapContactAssociations(("555", ["Installateur"]), ("556", []));

        var data = await _p.Read();

        var problem = Assert.Single(data.Problems, IsContactProblem);
        Assert.Contains(Label, problem);
        Assert.Empty(ContactGets);
        Assert.Null(data.Anlagenbetreiber?.Nachname);
    }

    [Fact]
    public async Task Two_contacts_with_the_label_are_ambiguous_and_no_contact_is_read()
    {
        _p.MapContactAssociations(("555", ["Kunde"]), ("556", ["kunde"]), ("557", []));

        var data = await _p.Read();

        var problem = Assert.Single(data.Problems, IsContactProblem);
        Assert.Contains("2", problem);
        Assert.Empty(ContactGets);
    }

    [Fact]
    public async Task Empty_label_with_several_contacts_behaves_as_before()
    {
        _p.Options.ContactAssociationLabel = "  ";
        _p.MapContactAssociations(("555", ["Kunde"]), ("556", []), ("557", []));

        var data = await _p.Read();

        Assert.Contains(HubSpotCrmProjectSource.ContactAmbiguous(3), data.Problems);
        Assert.Empty(ContactGets);
    }

    [Fact]
    public async Task No_contact_is_still_a_problem_with_a_label()
    {
        _p.MapContactAssociations();

        Assert.Contains(HubSpotCrmProjectSource.ContactMissing, (await _p.Read()).Problems);
    }

    [Fact]
    public async Task Same_contact_with_two_associations_counts_once_and_keeps_all_its_labels()
    {
        _p.Handler.Get($"crm/v4/objects/{ProjectObjectRig.ObjectType}/{ProjectObjectRig.ProjectId}/associations/contacts", new
        {
            results = new object[]
            {
                new { toObjectId = 555L, associationTypes = new[] { new { label = "Sonstiges" } } },
                new { toObjectId = 555L, associationTypes = new[] { new { label = "Kunde" } } },
                new { toObjectId = 556L, associationTypes = new[] { new { label = "Sonstiges" } } },
            },
        });

        Assert.Equal("Eins", (await _p.Read()).Anlagenbetreiber!.Nachname);
    }

    [Fact]
    public async Task Mastr_login_uses_the_same_label_rule()
    {
        _p.Options.Properties.Remove(K.MastrBenutzername);
        _p.Options.Properties.Remove(K.MastrPasswort);
        _p.Options.ContactProperties[K.MastrBenutzername] = "mstr_user";
        _p.Options.ContactProperties[K.MastrPasswort] = "mstr_pw";
        _p.MapContactAssociations(("555", []), ("556", ["Kunde"]));
        _p.SetContact("556", new() { ["mstr_user"] = "label-login", ["mstr_pw"] = "label-pw" });
        var store = new HubSpotMastrCredentialStore(_p.Rig.Api, HubSpotRig.Wrap(_p.Options), NullLogger<HubSpotMastrCredentialStore>.Instance);

        Assert.Equal(new MastrCredentials("label-login", "label-pw"), await store.GetAsync(ProjectObjectRig.ProjectId, default));

        _p.MapContactAssociations(("555", []), ("556", []));
        Assert.Null(await store.GetAsync(ProjectObjectRig.ProjectId, default));
    }

    [Fact]
    public async Task Logs_contain_ids_and_counts_but_no_contact_values()
    {
        _p.MapContactAssociations(("555", []), ("556", ["Kunde"]));

        await _p.Read();

        Assert.DoesNotContain("Zwei", _p.Rig.SourceLog.All);
        Assert.DoesNotContain("Berta", _p.Rig.SourceLog.All);
    }
}

/// <summary>A5: Steuernummer und Geburtsdatum.</summary>
public class HubSpotTaxAndBirthDateTests
{
    private const string Steuernummer = "134/5678/9012";
    private readonly ProjectObjectRig _p = new();

    [Fact]
    public async Task Both_values_at_the_object_end_up_in_the_person()
    {
        var project = HubSpotRig.BaseDeal();
        project[K.KundeSteuernummer] = Steuernummer;
        project[K.KundeGeburtsdatum] = "1985-03-17";
        _p.SetProject(project);

        var data = await _p.Read();

        Assert.Equal(Steuernummer, data.Anlagenbetreiber!.Steuernummer);
        Assert.Equal(new DateOnly(1985, 3, 17), data.Anlagenbetreiber.Geburtsdatum);
        Assert.Empty(ProjectObjectRig.WithoutVollmacht(data));
    }

    [Fact]
    public async Task Birth_date_as_hubspot_date_property_milliseconds_is_the_utc_day()
    {
        var project = HubSpotRig.BaseDeal();
        project[K.KundeGeburtsdatum] = new DateTimeOffset(1985, 3, 17, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds().ToString();
        _p.SetProject(project);

        Assert.Equal(new DateOnly(1985, 3, 17), (await _p.Read()).Anlagenbetreiber!.Geburtsdatum);
    }

    [Fact]
    public async Task Birth_date_and_tax_number_are_read_from_the_contact_when_mapped_there()
    {
        foreach (var key in new[] { K.KundeSteuernummer, K.KundeGeburtsdatum })
            _p.Options.Properties.Remove(key);
        _p.Options.ContactProperties[K.KundeGeburtsdatum] = "date_of_birth";
        _p.Options.ContactProperties[K.KundeSteuernummer] = "steuernr";
        _p.MapContactAssociations(("555", []));
        _p.SetContact("555", new() { ["date_of_birth"] = "1990-12-01", ["steuernr"] = Steuernummer });

        var person = (await _p.Read()).Anlagenbetreiber!;

        Assert.Equal(new DateOnly(1990, 12, 1), person.Geburtsdatum);
        Assert.Equal(Steuernummer, person.Steuernummer);
        var contactGet = Assert.Single(_p.Requests("crm/v3/objects/contacts/555"));
        Assert.Contains("date_of_birth", contactGet.RequestedProperties);
        Assert.Contains("steuernr", contactGet.RequestedProperties);
    }

    [Fact]
    public async Task Values_are_read_from_the_linked_deal_when_mapped_there()
    {
        _p.MoveToLinkedDeal(K.KundeSteuernummer, K.KundeGeburtsdatum);
        _p.MapDealAssociations(ProjectObjectRig.LinkedDealId);
        _p.SetLinkedDeal(new() { [K.KundeSteuernummer] = Steuernummer, [K.KundeGeburtsdatum] = "1970-01-31" });

        var person = (await _p.Read()).Anlagenbetreiber!;

        Assert.Equal(Steuernummer, person.Steuernummer);
        Assert.Equal(new DateOnly(1970, 1, 31), person.Geburtsdatum);
    }

    [Fact]
    public async Task Invalid_birth_date_is_only_a_warning_without_value_and_the_date_stays_empty()
    {
        var project = HubSpotRig.BaseDeal();
        project[K.KundeGeburtsdatum] = "31.02.nonsens";
        project[K.KundeSteuernummer] = Steuernummer;
        _p.SetProject(project);

        var data = await _p.Read();

        // Keine Datenkarten-Lücke: der Wert wird vorerst nur durchgereicht.
        Assert.Empty(ProjectObjectRig.WithoutVollmacht(data));
        Assert.Null(data.Anlagenbetreiber!.Geburtsdatum);
        Assert.Equal(Steuernummer, data.Anlagenbetreiber.Steuernummer);
        Assert.Contains(_p.Rig.SourceLog.Messages, m => m.StartsWith("Warning", StringComparison.Ordinal) && m.Contains(K.KundeGeburtsdatum, StringComparison.Ordinal));
        Assert.DoesNotContain("nonsens", _p.Rig.SourceLog.All);
    }

    [Fact]
    public async Task Absent_values_are_no_problem()
    {
        var data = await _p.Read();

        Assert.Empty(ProjectObjectRig.WithoutVollmacht(data));
        Assert.Null(data.Anlagenbetreiber!.Steuernummer);
        Assert.Null(data.Anlagenbetreiber.Geburtsdatum);
    }

    [Fact]
    public async Task Values_never_appear_in_the_adapter_log()
    {
        var project = HubSpotRig.BaseDeal();
        project[K.KundeSteuernummer] = Steuernummer;
        project[K.KundeGeburtsdatum] = "1985-03-17";
        _p.SetProject(project);

        await _p.Read();

        Assert.NotEmpty(_p.Rig.SourceLog.Messages);
        Assert.DoesNotContain(Steuernummer, _p.Rig.SourceLog.All);
        Assert.DoesNotContain("1985", _p.Rig.SourceLog.All);
    }
}

/// <summary>A4: Notiz-Präfix und Versand-Notiz.</summary>
public class HubSpotNoteProtocolTests
{
    private const string Deal = HubSpotRig.DealId;
    private readonly HubSpotRig _rig = new();
    private readonly InMemoryCrmWriteLedger _ledger = new();
    private int _counter;

    public HubSpotNoteProtocolTests()
    {
        _rig.Options.WriteEnabled = true;
        _rig.Handler.Map(HttpMethod.Post, "crm/v3/objects/notes", _ => HubSpotHandler.Json(new { id = $"N{++_counter}" }));
        _rig.Handler.Map(HttpMethod.Post, "files/v3/files", _ => HubSpotHandler.Json(new { id = $"F{++_counter}" }));
    }

    private HubSpotAuditSink Audit(CapturingLogger<HubSpotAuditSink>? log = null) =>
        new(_rig.Api, new HubSpotWriteOnce(_ledger, NullLogger<HubSpotWriteOnce>.Instance), HubSpotRig.Wrap(_rig.Options),
            new FixedTime(TestData.Now), log is null ? NullLogger<HubSpotAuditSink>.Instance : log);

    private HubSpotDocumentArchive Archive(CapturingLogger<HubSpotDocumentArchive>? log = null) =>
        new(_rig.Api, new HubSpotWriteOnce(_ledger, NullLogger<HubSpotWriteOnce>.Instance), HubSpotRig.Wrap(_rig.Options),
            new FixedTime(TestData.Now), log is null ? NullLogger<HubSpotDocumentArchive>.Instance : log);

    private List<string> NoteBodies() => _rig.Handler.Writes.Where(r => r.Path == "crm/v3/objects/notes")
        .Select(r => JsonDocument.Parse(r.Body!).RootElement.GetProperty("properties").GetProperty("hs_note_body").GetString()!)
        .ToList();

    private static AnmeldeProcess Submitted(string? reference = null)
    {
        var process = new AnmeldeProcess(Deal, TestData.Now);
        process.TransitionTo(ProcessState.DataCardAggregated, TestData.Now);
        process.AssignNetzbetreiber("netze-duisburg", TestData.Now);
        process.TransitionTo(ProcessState.NetzbetreiberResolved, TestData.Now);
        process.TransitionTo(ProcessState.NetzanmeldungPrepared, TestData.Now);
        process.TransitionTo(ProcessState.NetzanmeldungSubmitted, TestData.Now);
        if (reference is not null)
            process.RecordNetzbetreiberReferenz(reference, TestData.Now);
        return process;
    }

    private static AuditEvent SubmittedEvent(string channel = "netze-duisburg-portal", bool dryRun = false, string? reference = null) =>
        new("state-changed", "NetzanmeldungPrepared → NetzanmeldungSubmitted", AuditLevel.Info,
            new SubmissionAuditDetails(SubmissionKind.Netzanmeldung, channel, dryRun, reference));

    [Fact]
    public async Task Audit_note_starts_with_the_default_prefix()
    {
        await Audit().WriteAsync(new AnmeldeProcess(Deal, TestData.Now), new AuditEvent("blocked", "Timeout", AuditLevel.Error), default);

        Assert.StartsWith("PV-Pilot: ", Assert.Single(NoteBodies()));
    }

    [Fact]
    public async Task Audit_and_archive_notes_use_the_configured_prefix_trimmed()
    {
        _rig.Options.NotePrefix = "  Autopilot  ";

        await Audit().WriteAsync(new AnmeldeProcess(Deal, TestData.Now), new AuditEvent("blocked", "Timeout", AuditLevel.Error), default);
        await Archive().StoreAsync(Deal, [new GeneratedDocument("datei.json", "application/json", [1])], default);

        var bodies = NoteBodies();
        Assert.Equal(2, bodies.Count);
        Assert.All(bodies, b => Assert.StartsWith("Autopilot: ", b));
        Assert.DoesNotContain(bodies, b => b.Contains("PV-Pilot", StringComparison.Ordinal) || b.Contains("PV Autopilot", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Archive_note_starts_with_the_default_prefix_and_names_the_files()
    {
        await Archive().StoreAsync(Deal, [new GeneratedDocument("datei-a.json", "application/json", [1])], default);

        var body = Assert.Single(NoteBodies());
        Assert.StartsWith("PV-Pilot: ", body);
        Assert.Contains("datei-a.json", body);
    }

    [Fact]
    public async Task Submission_note_lists_time_in_the_instance_time_zone_operator_channel_and_number()
    {
        // 03.11.2026 12:00 UTC = 13:00 in Berlin (Normalzeit).
        await Audit().WriteAsync(Submitted(reference: "NB-4711"), SubmittedEvent(), default);

        var body = Assert.Single(NoteBodies());
        Assert.StartsWith("PV-Pilot: state-changed", body);
        Assert.Contains("Zeitpunkt: 03.11.2026 13:00 Uhr (Europe/Berlin)", body);
        Assert.Contains("Netzbetreiber: netze-duisburg", body);
        Assert.Contains("Kanal: netze-duisburg-portal", body);
        Assert.Contains("Vorgangs-/Entwurfsnummer: NB-4711", body);
        Assert.DoesNotContain("DryRun", body);
    }

    [Fact]
    public async Task Submission_note_follows_a_configured_time_zone()
    {
        _rig.Options.TimeZone = "Asia/Tokyo";

        await Audit().WriteAsync(Submitted(), SubmittedEvent(), default);

        Assert.Contains("Zeitpunkt: 03.11.2026 21:00 Uhr (Asia/Tokyo)", Assert.Single(NoteBodies()));
    }

    [Fact]
    public async Task Submission_note_in_dry_run_has_the_dry_run_line_with_channel()
    {
        await Audit().WriteAsync(Submitted(), SubmittedEvent(channel: "mail", dryRun: true), default);

        Assert.Contains("Kanal: mail – nicht versendet (DryRun)", Assert.Single(NoteBodies()));
    }

    [Fact]
    public async Task Reference_from_the_event_wins_over_the_one_on_the_process()
    {
        await Audit().WriteAsync(Submitted(reference: "PROZESS-1"), SubmittedEvent(reference: "EVENT-2"), default);

        var body = Assert.Single(NoteBodies());
        Assert.Contains("Vorgangs-/Entwurfsnummer: EVENT-2", body);
        Assert.DoesNotContain("PROZESS-1", body);
    }

    [Fact]
    public async Task Reference_falls_back_to_the_process_when_the_event_has_none()
    {
        await Audit().WriteAsync(Submitted(reference: "PROZESS-1"), SubmittedEvent(), default);

        Assert.Contains("Vorgangs-/Entwurfsnummer: PROZESS-1", Assert.Single(NoteBodies()));
    }

    [Fact]
    public async Task Without_a_reference_there_is_no_number_line()
    {
        await Audit().WriteAsync(Submitted(), SubmittedEvent(), default);

        Assert.DoesNotContain("Vorgangs-/Entwurfsnummer", Assert.Single(NoteBodies()));
    }

    [Fact]
    public async Task Other_audit_events_get_no_submission_lines_even_with_details()
    {
        var evt = SubmittedEvent() with { Type = "blocked" };

        await Audit().WriteAsync(Submitted(), evt, default);

        var body = Assert.Single(NoteBodies());
        Assert.DoesNotContain("Zeitpunkt:", body);
        Assert.DoesNotContain("Kanal:", body);
    }

    [Fact]
    public async Task State_change_into_a_non_submitted_state_gets_no_submission_lines()
    {
        var process = new AnmeldeProcess(Deal, TestData.Now);
        process.TransitionTo(ProcessState.DataCardAggregated, TestData.Now);

        await Audit().WriteAsync(process, new AuditEvent("state-changed", "Created → DataCardAggregated", AuditLevel.Info), default);

        Assert.DoesNotContain("Kanal:", Assert.Single(NoteBodies()));
    }

    [Fact]
    public async Task Same_submission_note_is_written_only_once()
    {
        var process = Submitted();

        await Audit().WriteAsync(process, SubmittedEvent(), default);
        await Audit().WriteAsync(process, SubmittedEvent(), default);

        Assert.Single(NoteBodies());
    }

    [Fact]
    public async Task Note_contents_never_appear_in_the_log()
    {
        var auditLog = new CapturingLogger<HubSpotAuditSink>();
        var archiveLog = new CapturingLogger<HubSpotDocumentArchive>();

        await Audit(auditLog).WriteAsync(Submitted(reference: "GEHEIM-REF-99"), SubmittedEvent(), default);
        await Archive(archiveLog).StoreAsync(Deal, [new GeneratedDocument("kunde-mustermann.json", "application/json", [1])], default);

        var logs = auditLog.All + "\n" + archiveLog.All;
        Assert.DoesNotContain("GEHEIM-REF-99", logs);
        Assert.DoesNotContain("kunde-mustermann", logs);
        Assert.DoesNotContain("Zeitpunkt", logs);
        Assert.DoesNotContain("netze-duisburg-portal", logs);
    }
}
