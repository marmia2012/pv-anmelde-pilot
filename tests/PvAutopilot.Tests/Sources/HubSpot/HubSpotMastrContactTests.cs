using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using PvAutopilot.Core.Mastr;
using PvAutopilot.Sources.HubSpot;
using K = PvAutopilot.Sources.HubSpot.HubSpotPropertyKeys;

namespace PvAutopilot.Tests.Sources.HubSpot;

/// <summary>MaStR-Login vom verknüpften Kontakt statt vom Deal (S3). Alle Daten erfunden.</summary>
public class HubSpotMastrContactTests
{
    private const string Deal = HubSpotRig.DealId;
    private const string ContactId = "555";
    private const string UserProperty = "mstr__benutzername";
    private const string PasswordProperty = "mstr___passwort";

    private readonly HubSpotRig _rig = new();
    private readonly CapturingLogger<HubSpotMastrCredentialStore> _log = new();

    private HubSpotMastrCredentialStore Store() => new(_rig.Api, HubSpotRig.Wrap(_rig.Options), _log);

    private void LoginAtContact(bool user = true, bool password = true)
    {
        if (user)
        {
            _rig.Options.Properties.Remove(K.MastrBenutzername);
            _rig.Options.ContactProperties[K.MastrBenutzername] = UserProperty;
        }
        if (password)
        {
            _rig.Options.Properties.Remove(K.MastrPasswort);
            _rig.Options.ContactProperties[K.MastrPasswort] = PasswordProperty;
        }
    }

    private void MapAssociations(params string[] ids) =>
        _rig.Handler.Get($"crm/v4/objects/0-3/{Deal}/associations/contacts",
            new { results = ids.Select(i => new { toObjectId = long.Parse(i) }) });

    private void MapContact(string? user = "kontakt-login", string? password = "kontakt-pw-9", string id = ContactId) =>
        _rig.Handler.Get($"crm/v3/objects/contacts/{id}", new
        {
            id,
            properties = new Dictionary<string, string?> { [UserProperty] = user, [PasswordProperty] = password },
        });

    private IEnumerable<RecordedRequest> Requests(string path) => _rig.Handler.Requests.Where(r => r.Path == path);

    [Fact]
    public async Task Login_is_read_from_the_single_linked_contact_and_the_deal_is_not_asked()
    {
        LoginAtContact();
        MapAssociations(ContactId);
        MapContact();

        var credentials = await Store().GetAsync(Deal, default);

        Assert.Equal(new MastrCredentials("kontakt-login", "kontakt-pw-9"), credentials);
        var contactGet = Assert.Single(Requests($"crm/v3/objects/contacts/{ContactId}"));
        Assert.Equal([UserProperty, PasswordProperty], contactGet.RequestedProperties.Order().Reverse());
        Assert.Empty(Requests($"crm/v3/objects/0-3/{Deal}"));
        Assert.Empty(_rig.Handler.Writes);
    }

    [Fact]
    public async Task Mixed_sources_read_each_key_where_it_is_mapped()
    {
        LoginAtContact(password: false);
        _rig.SetDeal(new() { [K.MastrPasswort] = "deal-pw-1" });
        MapAssociations(ContactId);
        MapContact(password: null);

        var credentials = await Store().GetAsync(Deal, default);

        Assert.Equal(new MastrCredentials("kontakt-login", "deal-pw-1"), credentials);
        Assert.Equal(["mastr_passwort"], Assert.Single(Requests($"crm/v3/objects/0-3/{Deal}")).RequestedProperties);
        Assert.Equal([UserProperty], Assert.Single(Requests($"crm/v3/objects/contacts/{ContactId}")).RequestedProperties);
    }

    [Fact]
    public async Task Deal_only_configuration_behaves_as_before_and_never_asks_for_a_contact()
    {
        var deal = HubSpotRig.BaseDeal();
        deal[K.MastrBenutzername] = "deal-login";
        deal[K.MastrPasswort] = "deal-pw";
        _rig.SetDeal(deal);

        var credentials = await Store().GetAsync(Deal, default);

        Assert.Equal(new MastrCredentials("deal-login", "deal-pw"), credentials);
        Assert.DoesNotContain(_rig.Handler.Requests, r => r.Path.Contains("contacts", StringComparison.Ordinal));
    }

    [Fact]
    public async Task No_linked_contact_gives_null_without_reading_a_contact_and_warns_with_the_count()
    {
        LoginAtContact();
        MapAssociations();

        Assert.Null(await Store().GetAsync(Deal, default));

        Assert.DoesNotContain(_rig.Handler.Requests, r => r.Path.StartsWith("crm/v3/objects/contacts/", StringComparison.Ordinal));
        Assert.Contains(_log.Messages, m => m.StartsWith("Warning:", StringComparison.Ordinal) && m.Contains("ContactCount=0"));
    }

    [Fact]
    public async Task Several_contacts_give_null_and_no_contact_is_read()
    {
        LoginAtContact();
        MapAssociations("555", "556");
        MapContact();

        Assert.Null(await Store().GetAsync(Deal, default));

        Assert.DoesNotContain(_rig.Handler.Requests, r => r.Path.StartsWith("crm/v3/objects/contacts/", StringComparison.Ordinal));
        Assert.Contains(_log.Messages, m => m.StartsWith("Warning:", StringComparison.Ordinal) && m.Contains("ContactCount=2"));
    }

    [Fact]
    public async Task Contact_that_returns_404_gives_null()
    {
        LoginAtContact();
        MapAssociations(ContactId);

        Assert.Null(await Store().GetAsync(Deal, default));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Contact_read_with_auth_or_server_error_is_technical(HttpStatusCode status)
    {
        LoginAtContact();
        MapAssociations(ContactId);
        _rig.Handler.Get($"crm/v3/objects/contacts/{ContactId}", status);

        await Assert.ThrowsAsync<HttpRequestException>(() => Store().GetAsync(Deal, default));
    }

    [Theory]
    [InlineData(null, "pw")]
    [InlineData("login", null)]
    [InlineData(" ", "pw")]
    [InlineData("login", " ")]
    public async Task Incomplete_login_at_the_contact_gives_null(string? user, string? password)
    {
        LoginAtContact();
        MapAssociations(ContactId);
        MapContact(user, password);

        Assert.Null(await Store().GetAsync(Deal, default));
    }

    [Fact]
    public async Task Logs_never_contain_the_login_values()
    {
        LoginAtContact();
        MapAssociations(ContactId);
        MapContact("geheimer-login", "geheimes-passwort");

        await Store().GetAsync(Deal, default);
        MapContact(null, null);
        await Store().GetAsync(Deal, default);

        Assert.NotEmpty(_log.Messages);
        Assert.DoesNotContain("geheimer-login", _log.All);
        Assert.DoesNotContain("geheimes-passwort", _log.All);
    }

    [Fact]
    public async Task Delete_still_sends_no_request()
    {
        LoginAtContact();

        await Store().DeleteAsync(Deal, default);

        Assert.Empty(_rig.Handler.Requests);
    }

    // Datenkarte

    [Fact]
    public void Mastr_keys_at_the_contact_alone_do_not_make_the_data_card_read_a_contact()
    {
        LoginAtContact();

        Assert.False(_rig.Options.UsesContact);
    }

    [Fact]
    public async Task Data_card_without_customer_keys_at_the_contact_asks_for_no_contact_even_with_mastr_keys_there()
    {
        LoginAtContact();
        _rig.AddAttachments("1001", "f1", "2026-11-01T10:00:00Z");
        _rig.AddFile("f1", "Vollmacht_Test", "pdf", "2026-11-01T10:00:00Z");

        var data = await _rig.ReadAsync();

        Assert.Empty(data.Problems);
        Assert.DoesNotContain(_rig.Handler.Requests, r => r.Path.Contains("contacts", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Data_card_never_requests_the_mastr_password_from_the_contact()
    {
        LoginAtContact();
        _rig.Options.Properties.Remove(K.KundeVorname);
        _rig.Options.ContactProperties[K.KundeVorname] = "firstname";
        var deal = HubSpotRig.BaseDeal();
        deal.Remove(K.KundeVorname);
        _rig.SetDeal(deal);
        MapAssociations(ContactId);
        _rig.Handler.Get($"crm/v3/objects/contacts/{ContactId}", new
        {
            id = ContactId,
            properties = new Dictionary<string, string?> { ["firstname"] = "Erika", [PasswordProperty] = "geheim", [UserProperty] = "geheim" },
        });
        _rig.AddAttachments("1001", "f1", "2026-11-01T10:00:00Z");
        _rig.AddFile("f1", "Vollmacht_Test", "pdf", "2026-11-01T10:00:00Z");

        await _rig.ReadAsync();

        var contactGet = Assert.Single(Requests($"crm/v3/objects/contacts/{ContactId}"));
        Assert.Equal(["firstname"], contactGet.RequestedProperties);
        Assert.DoesNotContain(PasswordProperty, contactGet.RequestedProperties);
        Assert.DoesNotContain(UserProperty, contactGet.RequestedProperties);
    }

    // Validierung

    [Fact]
    public void Mastr_keys_are_allowed_at_the_contact()
    {
        var options = HubSpotRig.DefaultOptions();
        options.Properties.Remove(K.MastrBenutzername);
        options.Properties.Remove(K.MastrPasswort);
        options.ContactProperties[K.MastrBenutzername] = UserProperty;
        options.ContactProperties[K.MastrPasswort] = PasswordProperty;

        Assert.Empty(HubSpotOptionsValidator.Errors(options));
        Assert.Contains(K.MastrBenutzername, K.ContactKeys);
        Assert.Contains(K.MastrPasswort, K.ContactKeys);
    }

    [Theory]
    [InlineData(K.MastrBenutzername)]
    [InlineData(K.MastrPasswort)]
    public void Mastr_key_at_deal_and_contact_is_a_startup_error_without_values(string key)
    {
        var options = HubSpotRig.DefaultOptions();
        options.ContactProperties[key] = "kontakt_wert_geheim";

        var error = Assert.Single(HubSpotOptionsValidator.Errors(options));
        Assert.Contains(key, error);
        Assert.DoesNotContain("kontakt_wert_geheim", error);
    }

    [Fact]
    public void Other_keys_are_still_not_allowed_at_the_contact()
    {
        var options = HubSpotRig.DefaultOptions();
        options.ContactProperties[K.MastrNummerAnlage] = "x";

        Assert.Contains("MastrNummerAnlage", Assert.Single(HubSpotOptionsValidator.Errors(options)));
    }
}
