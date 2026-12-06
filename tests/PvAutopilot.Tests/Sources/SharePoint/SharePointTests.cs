using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Sources;
using PvAutopilot.Sources.SharePoint;
using PvAutopilot.Tests.Sources.HubSpot;

namespace PvAutopilot.Tests.Sources.SharePoint;

public class SharePointProductDocumentSourceTests
{
    private readonly FakeHttp _http = new();
    private readonly CapturingLogger<SharePointProductDocumentSource> _log = new();
    private SharePointOptions _options = new() { DriveId = "drive-1", ProductRootPath = "Produkte" };

    private SharePointProductDocumentSource Source() => new(
        new HttpClient(_http) { BaseAddress = new Uri("https://graph.microsoft.com/v1.0/") }, Options.Create(_options), _log);

    private static string Listing(params (string Id, string Name, bool IsFile)[] items) =>
        "{\"value\":[" + string.Join(",", items.Select(i =>
            $"{{\"id\":\"{i.Id}\",\"name\":\"{i.Name}\",\"{(i.IsFile ? "file" : "folder")}\":{{}}}}")) + "]}";

    [Fact]
    public async Task Files_are_assigned_to_document_kinds_by_the_default_patterns()
    {
        _http.Respond = _ => FakeHttp.Json(Listing(
            ("1", "Einheitenzertifikat WR 8K.pdf", true),
            ("2", "NA-Schutz Zertifikat.pdf", true),
            ("3", "NA-Schutz Prüfbericht.pdf", true),
            ("4", "EZE Hersteller.PDF", true)));

        var docs = await Source().GetProductDocumentsAsync("Hersteller B", "WR 8K", default);

        Assert.Equal(
            [(DocumentKind.Einheitenzertifikat, "1"), (DocumentKind.NaSchutzZertifikat, "2"), (DocumentKind.NaSchutzPruefbericht, "3"), (DocumentKind.Einheitenzertifikat, "4")],
            docs.Select(d => (d.Kind, d.Reference)));
        Assert.All(docs, d => Assert.Equal("sharepoint", d.Source));
        Assert.Equal("Einheitenzertifikat WR 8K.pdf", docs[0].FileName);
    }

    [Fact]
    public async Task Unmatched_files_and_folders_are_ignored()
    {
        _http.Respond = _ => FakeHttp.Json(Listing(("1", "Preisliste.pdf", true), ("2", "Einheitenzertifikat", false), ("3", "Einheitenzertifikat.pdf", true)));

        var doc = Assert.Single(await Source().GetProductDocumentsAsync("H", "M", default));

        Assert.Equal("3", doc.Reference);
    }

    [Fact]
    public async Task Configured_patterns_replace_the_defaults_of_that_kind_only()
    {
        _options.DocumentPatterns = new() { ["Einheitenzertifikat"] = ["konformit"], ["datenblatt"] = ["datasheet"] };
        _http.Respond = _ => FakeHttp.Json(Listing(("1", "Konformitätserklärung.pdf", true), ("2", "Einheitenzertifikat.pdf", true),
            ("3", "NA-Schutz Zertifikat.pdf", true), ("4", "Datasheet.pdf", true)));

        var docs = await Source().GetProductDocumentsAsync("H", "M", default);

        Assert.Equivalent(
            new[] { (DocumentKind.Datenblatt, "4"), (DocumentKind.Einheitenzertifikat, "1"), (DocumentKind.NaSchutzZertifikat, "3") },
            docs.Select(d => (d.Kind, d.Reference)).ToArray());
        Assert.Equal(3, docs.Count);
    }

    [Fact]
    public async Task Missing_folder_gives_an_empty_list_and_a_warning_with_the_product()
    {
        var docs = await Source().GetProductDocumentsAsync("Hersteller B", "WR 8K", default); // Fake antwortet 404

        Assert.Empty(docs);
        Assert.Contains(_log.Messages, m => m.StartsWith("Warning") && m.Contains("Hersteller B") && m.Contains("WR 8K"));
    }

    [Fact]
    public async Task Not_configured_gives_an_empty_list_without_any_request()
    {
        _options = new SharePointOptions { DriveId = " " };

        Assert.Empty(await Source().GetProductDocumentsAsync("H", "M", default));
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task Request_goes_to_the_drive_folder_of_manufacturer_and_model_with_special_characters_cleaned()
    {
        _http.Respond = _ => FakeHttp.Json(Listing());

        await Source().GetProductDocumentsAsync("A/B GmbH", "WR 5.0: Plus? #1 %", default);

        var request = Assert.Single(_http.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        var url = request.Uri.OriginalString;
        Assert.Contains("drives/drive-1/root:/Produkte/A-B%20GmbH/WR%205.0-%20Plus-%20-1%20-:/children", url);
        Assert.DoesNotContain("A/B", url);
    }

    [Theory]
    [InlineData("A/B", "A-B")]
    [InlineData("a\\b", "a-b")]
    [InlineData("a:b*c?d\"e<f>g|h#i%j", "a-b-c-d-e-f-g-h-i-j")]
    [InlineData("  Modell X  ", "Modell X")]
    [InlineData("Modell...", "Modell")]
    [InlineData("Wechselrichter\tTab", "Wechselrichter-Tab")]
    public void SanitizeName_replaces_forbidden_characters(string input, string expected) =>
        Assert.Equal(expected, SharePointProductDocumentSource.SanitizeName(input));

    [Fact]
    public void FolderPath_handles_root_with_slashes_backslashes_and_umlauts()
    {
        var path = SharePointProductDocumentSource.FolderPath("/Produkte\\Wechselrichter/", "Müller & Söhne", "Typ 1");

        Assert.Equal("Produkte/Wechselrichter/M%C3%BCller%20%26%20S%C3%B6hne/Typ%201", path);
    }

    [Fact]
    public void FolderPath_without_root_starts_with_the_manufacturer()
    {
        Assert.Equal("H/M", SharePointProductDocumentSource.FolderPath("", "H", "M"));
    }

    [Fact]
    public async Task Paging_follows_the_odata_next_link_until_the_end()
    {
        _http.Respond = r => r.Uri.ToString().Contains("skiptoken")
            ? FakeHttp.Json(Listing(("2", "NA-Schutz Zertifikat.pdf", true)))
            : FakeHttp.Json(Listing(("1", "Einheitenzertifikat.pdf", true)).TrimEnd('}')
                + ",\"@odata.nextLink\":\"https://graph.microsoft.com/v1.0/drives/drive-1/items/x/children?$skiptoken=abc\"}");

        var docs = await Source().GetProductDocumentsAsync("H", "M", default);

        Assert.Equal(["1", "2"], docs.Select(d => d.Reference));
        Assert.Equal(2, _http.Requests.Count);
        Assert.Contains("skiptoken=abc", _http.Requests[1].Uri.ToString());
    }

    [Fact]
    public async Task Paging_is_capped_so_an_endless_next_link_cannot_loop_forever()
    {
        _http.Respond = _ => FakeHttp.Json("{\"value\":[],\"@odata.nextLink\":\"https://graph.microsoft.com/v1.0/again\"}");

        await Source().GetProductDocumentsAsync("H", "M", default);

        Assert.Equal(20, _http.Requests.Count);
    }

    [Fact]
    public async Task Paging_cap_with_a_remaining_next_link_warns_with_product_and_page_count()
    {
        _http.Respond = _ => FakeHttp.Json("{\"value\":[],\"@odata.nextLink\":\"https://graph.microsoft.com/v1.0/again\"}");

        await Source().GetProductDocumentsAsync("Hersteller B", "WR 8K", default);

        var warning = Assert.Single(_log.Messages, m => m.StartsWith("Warning") && m.Contains("abgebrochen"));
        Assert.Contains("Hersteller=Hersteller B", warning);
        Assert.Contains("Modell=WR 8K", warning);
        Assert.Contains("PageCount=20", warning);
        Assert.DoesNotContain("again", warning);
    }

    [Fact]
    public async Task Complete_listing_does_not_warn_about_the_paging_cap()
    {
        _http.Respond = _ => FakeHttp.Json(Listing(("1", "Einheitenzertifikat.pdf", true)));

        await Source().GetProductDocumentsAsync("H", "M", default);

        Assert.DoesNotContain(_log.Messages, m => m.StartsWith("Warning"));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Access_denied_is_a_technical_error_with_a_hint_and_without_body_or_product(HttpStatusCode status)
    {
        _http.Respond = _ => FakeHttp.Json("{\"error\":{\"message\":\"Geheim-Detail Hersteller B\"}}", status);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => Source().GetProductDocumentsAsync("Hersteller B", "WR 8K", default));

        Assert.Contains("Zugriff verweigert", ex.Message);
        Assert.Contains(((int)status).ToString(), ex.Message);
        Assert.DoesNotContain("Geheim-Detail", ex.Message);
        Assert.DoesNotContain("Hersteller B", ex.Message);
        Assert.Equal(status, ex.StatusCode);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Throttling_and_server_errors_are_thrown_for_retry(HttpStatusCode status)
    {
        _http.Respond = _ => new HttpResponseMessage(status);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => Source().GetProductDocumentsAsync("H", "M", default));

        Assert.DoesNotContain("Zugriff verweigert", ex.Message);
    }

    [Fact]
    public async Task Log_has_counts_but_never_file_names()
    {
        _http.Respond = _ => FakeHttp.Json(Listing(("1", "Einheitenzertifikat Geheim.pdf", true), ("2", "Preisliste Vertraulich.pdf", true)));

        await Source().GetProductDocumentsAsync("H", "M", default);

        Assert.DoesNotContain("Geheim", _log.All);
        Assert.DoesNotContain("Vertraulich", _log.All);
        Assert.Contains("FileCount=2", _log.All);
        Assert.Contains("DocumentCount=1", _log.All);
    }
}

public class SharePointOptionsTests
{
    [Fact]
    public void Default_patterns_cover_three_kinds_and_datenblatt_has_none()
    {
        var kinds = new SharePointOptions().CompilePatterns().Select(p => p.Kind).ToList();

        Assert.Equal([DocumentKind.Einheitenzertifikat, DocumentKind.NaSchutzZertifikat, DocumentKind.NaSchutzPruefbericht], kinds);
    }

    [Fact]
    public void Unknown_document_kind_is_rejected()
    {
        var o = new SharePointOptions { DocumentPatterns = new() { ["Gibtsnicht"] = ["x"] } };

        var ex = Assert.Throws<ArgumentException>(() => o.CompilePatterns());

        Assert.Contains("Gibtsnicht", ex.Message);
    }

    [Fact]
    public void Numeric_enum_value_outside_the_enum_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => new SharePointOptions { DocumentPatterns = new() { ["999"] = ["x"] } }.CompilePatterns());
    }

    [Fact]
    public void Invalid_regex_is_rejected_naming_the_pattern()
    {
        var o = new SharePointOptions { DocumentPatterns = new() { ["Datenblatt"] = ["(unbalanced"] } };

        var ex = Assert.Throws<ArgumentException>(() => o.CompilePatterns());

        Assert.Contains("(unbalanced", ex.Message);
    }

    [Fact]
    public void Empty_pattern_list_removes_the_kind()
    {
        var o = new SharePointOptions { DocumentPatterns = new() { ["Einheitenzertifikat"] = [] } };

        Assert.DoesNotContain(o.CompilePatterns(), p => p.Kind == DocumentKind.Einheitenzertifikat);
    }

    [Fact]
    public void Patterns_are_case_insensitive()
    {
        var eze = new SharePointOptions().CompilePatterns().Single(p => p.Kind == DocumentKind.Einheitenzertifikat);

        Assert.Contains(eze.Patterns, r => r.IsMatch("EINHEITENZERTIFIKAT.pdf"));
    }

    [Theory]
    [InlineData("EZE_Hersteller.pdf", true)]
    [InlineData("WR_EZE.pdf", true)]
    [InlineData("WR-eze 2024.pdf", true)]
    [InlineData("Breeze_Datenblatt.pdf", false)]
    [InlineData("EZE2.pdf", false)]
    public void EZE_abbreviation_matches_with_underscores_but_not_inside_words(string fileName, bool expected)
    {
        var eze = new SharePointOptions().CompilePatterns().Single(p => p.Kind == DocumentKind.Einheitenzertifikat);

        Assert.Equal(expected, eze.Patterns.Any(r => r.IsMatch(fileName)));
    }

    private static IOptions<SharePointOptions> Resolve(Dictionary<string, string?> config)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(config).Build();
        var services = new ServiceCollection().AddLogging();
        services.AddSharePoint(configuration);
        return services.BuildServiceProvider().GetRequiredService<IOptions<SharePointOptions>>();
    }

    [Fact]
    public void Startup_validation_fails_for_an_invalid_pattern()
    {
        var options = Resolve(new() { ["SharePoint:DocumentPatterns:Datenblatt:0"] = "(kaputt" });

        Assert.Throws<OptionsValidationException>(() => options.Value);
    }

    [Fact]
    public void Startup_validation_accepts_valid_patterns()
    {
        var options = Resolve(new() { ["SharePoint:DriveId"] = "d", ["SharePoint:DocumentPatterns:Datenblatt:0"] = "datasheet" });

        Assert.Equal("d", options.Value.DriveId);
    }
}

public class SharePointDocumentContentSourceTests
{
    private readonly FakeHttp _http = new();
    private SharePointOptions _options = new() { DriveId = "drive-1" };

    private SharePointDocumentContentSource Source(long max = 100) => new(
        new HttpClient(_http) { BaseAddress = new Uri("https://graph.microsoft.com/v1.0/") },
        Options.Create(_options), Options.Create(new DocumentContentOptions { MaxBytes = max }));

    private static DocumentRef Doc() => new(DocumentKind.Einheitenzertifikat, "sharepoint", "item/1", "eze.pdf");

    [Fact]
    public async Task Content_is_read_from_the_drive_item_with_escaped_ids()
    {
        _http.Respond = _ => FakeHttp.Bytes([1, 2], "application/pdf");

        var content = await Source().GetContentAsync(Doc(), default);

        Assert.Equal([1, 2], content.Bytes);
        Assert.Equal("application/pdf", content.ContentType);
        Assert.Equal("eze.pdf", content.FileName);
        Assert.Contains("drives/drive-1/items/item%2F1/content", Assert.Single(_http.Requests).Uri.OriginalString);
    }

    [Fact]
    public async Task Octet_stream_falls_back_to_the_file_extension()
    {
        _http.Respond = _ => FakeHttp.Bytes([1], "application/octet-stream");

        Assert.Equal("application/pdf", (await Source().GetContentAsync(Doc(), default)).ContentType);
    }

    [Fact]
    public async Task Not_found_is_unavailable_without_reference_in_the_message()
    {
        var ex = await Assert.ThrowsAsync<DocumentUnavailableException>(() => Source().GetContentAsync(Doc(), default));

        Assert.DoesNotContain("item/1", ex.Message);
    }

    [Fact]
    public async Task Not_configured_is_unavailable_without_a_request()
    {
        _options = new SharePointOptions();

        await Assert.ThrowsAsync<DocumentUnavailableException>(() => Source().GetContentAsync(Doc(), default));

        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task Too_large_content_throws_too_large()
    {
        _http.Respond = _ => FakeHttp.Bytes(new byte[101], "application/pdf");

        await Assert.ThrowsAsync<DocumentTooLargeException>(() => Source(100).GetContentAsync(Doc(), default));
    }

    [Fact]
    public async Task Forbidden_is_a_technical_error_with_hint()
    {
        _http.Respond = _ => new HttpResponseMessage(HttpStatusCode.Forbidden);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => Source().GetContentAsync(Doc(), default));

        Assert.Contains("Zugriff verweigert", ex.Message);
    }

    [Fact]
    public void Serves_the_sharepoint_source()
    {
        Assert.Contains("sharepoint", Source().Sources);
    }
}

public class GraphTokenProviderTests
{
    private readonly FakeHttp _http = new();
    private readonly FixedTime _time = new(TestData.Now);
    private GraphOptions _options = new() { TenantId = "tenant 1", ClientId = "client-1", ClientSecret = "S3cr3t-Wert" };

    private GraphTokenProvider Provider() => new(new Factory(_http), Options.Create(_options), _time);

    private static HttpResponseMessage Token(string token = "tok-1", int expiresIn = 3600) =>
        FakeHttp.Json($"{{\"access_token\":\"{token}\",\"expires_in\":{expiresIn}}}");

    [Fact]
    public async Task Token_is_requested_with_client_credentials_for_the_graph_scope()
    {
        _http.Respond = _ => Token();

        var token = await Provider().GetTokenAsync(default);

        Assert.Equal("tok-1", token);
        var request = Assert.Single(_http.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://login.microsoftonline.com/tenant%201/oauth2/v2.0/token", request.Uri.AbsoluteUri);
        var form = request.Body!;
        Assert.Contains("grant_type=client_credentials", form);
        Assert.Contains("client_id=client-1", form);
        Assert.Contains("client_secret=S3cr3t-Wert", form);
        Assert.Contains("scope=" + Uri.EscapeDataString("https://graph.microsoft.com/.default"), form);
    }

    [Fact]
    public async Task Token_is_cached_until_shortly_before_expiry_then_refreshed()
    {
        var n = 0;
        _http.Respond = _ => Token($"tok-{++n}", 3600);
        var provider = Provider();

        Assert.Equal("tok-1", await provider.GetTokenAsync(default));
        _time.Now = TestData.Now.AddMinutes(57);
        Assert.Equal("tok-1", await provider.GetTokenAsync(default));
        Assert.Single(_http.Requests);

        _time.Now = TestData.Now.AddMinutes(59); // innerhalb der 2-Minuten-Reserve
        Assert.Equal("tok-2", await provider.GetTokenAsync(default));
        Assert.Equal(2, _http.Requests.Count);
    }

    [Fact]
    public async Task Not_configured_fails_without_a_request()
    {
        _options = new GraphOptions { TenantId = "t" };

        await Assert.ThrowsAsync<InvalidOperationException>(() => Provider().GetTokenAsync(default));

        Assert.Empty(_http.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, true)]
    [InlineData(HttpStatusCode.Unauthorized, true)]
    [InlineData(HttpStatusCode.InternalServerError, false)]
    public async Task Error_message_has_status_and_hint_but_neither_body_nor_secret(HttpStatusCode status, bool hint)
    {
        _http.Respond = _ => FakeHttp.Json("{\"error\":\"invalid_client\",\"error_description\":\"AADSTS7000215 secret S3cr3t-Wert\"}", status);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => Provider().GetTokenAsync(default));

        Assert.Contains(((int)status).ToString(), ex.Message);
        Assert.Equal(hint, ex.Message.Contains("Graph:ClientSecret"));
        Assert.DoesNotContain("AADSTS", ex.Message);
        Assert.DoesNotContain("S3cr3t", ex.Message);
        Assert.DoesNotContain("tenant", ex.Message);
    }

    [Fact]
    public async Task Response_without_token_is_an_error()
    {
        _http.Respond = _ => FakeHttp.Json("{\"expires_in\":3600}");

        await Assert.ThrowsAsync<InvalidOperationException>(() => Provider().GetTokenAsync(default));
    }

    [Fact]
    public async Task Failed_fetch_is_not_cached()
    {
        var ok = false;
        _http.Respond = _ => ok ? Token() : new HttpResponseMessage(HttpStatusCode.InternalServerError);
        var provider = Provider();

        await Assert.ThrowsAsync<HttpRequestException>(() => provider.GetTokenAsync(default));
        ok = true;

        Assert.Equal("tok-1", await provider.GetTokenAsync(default));
    }

    [Fact]
    public async Task Invalidated_token_is_replaced_on_the_next_call()
    {
        var n = 0;
        _http.Respond = _ => Token($"tok-{++n}");
        var provider = Provider();
        var first = await provider.GetTokenAsync(default);

        provider.Invalidate(first);

        Assert.Equal("tok-2", await provider.GetTokenAsync(default));
        Assert.Equal(2, _http.Requests.Count);
    }

    [Fact]
    public async Task Invalidating_an_older_token_keeps_the_current_one()
    {
        var n = 0;
        _http.Respond = _ => Token($"tok-{++n}");
        var provider = Provider();
        await provider.GetTokenAsync(default);

        provider.Invalidate("tok-alt");

        Assert.Equal("tok-1", await provider.GetTokenAsync(default));
        Assert.Single(_http.Requests);
    }

    private sealed class Factory(FakeHttp handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}

public class GraphAuthHandlerTests
{
    private readonly FakeHttp _inner = new(_ => new HttpResponseMessage(HttpStatusCode.OK));
    private readonly FakeHttp _login = new(_ => FakeHttp.Json("{\"access_token\":\"tok\",\"expires_in\":3600}"));

    private HttpClient Client()
    {
        var tokens = new GraphTokenProvider(new SingleFactory(_login),
            Options.Create(new GraphOptions { TenantId = "t", ClientId = "c", ClientSecret = "s" }), new FixedTime(TestData.Now));
        return new HttpClient(new GraphAuthHandler(tokens) { InnerHandler = _inner });
    }

    [Fact]
    public async Task Bearer_is_set_for_the_graph_host()
    {
        await Client().GetAsync("https://graph.microsoft.com/v1.0/x");

        Assert.Equal("Bearer tok", Assert.Single(_inner.Requests).Authorization);
    }

    [Theory]
    [InlineData("https://contoso.sharepoint.com/download?id=1")]
    [InlineData("https://graph.microsoft.com.evil.example/v1.0/x")]
    public async Task Bearer_is_never_sent_to_other_hosts(string url)
    {
        await Client().GetAsync(url);

        Assert.Null(Assert.Single(_inner.Requests).Authorization);
        Assert.Empty(_login.Requests);
    }

    [Fact]
    public async Task Unauthorized_discards_the_token_and_retries_once_with_a_new_one()
    {
        var n = 0;
        _login.Respond = _ => FakeHttp.Json($"{{\"access_token\":\"tok-{++n}\",\"expires_in\":3600}}");
        _inner.Respond = r => new HttpResponseMessage(r.Authorization == "Bearer tok-1" ? HttpStatusCode.Unauthorized : HttpStatusCode.OK);

        var response = await Client().GetAsync("https://graph.microsoft.com/v1.0/x");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Bearer tok-1", "Bearer tok-2"], _inner.Requests.Select(r => r.Authorization));
        Assert.Equal(2, _login.Requests.Count);
    }

    [Fact]
    public async Task Second_unauthorized_is_returned_without_further_retries()
    {
        _inner.Respond = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);

        var response = await Client().GetAsync("https://graph.microsoft.com/v1.0/x");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(2, _inner.Requests.Count);
    }

    [Fact]
    public async Task Request_with_content_is_not_repeated_on_unauthorized()
    {
        _inner.Respond = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);

        var response = await Client().PostAsync("https://graph.microsoft.com/v1.0/x", new StringContent("{}"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Single(_inner.Requests);
    }

    private sealed class SingleFactory(FakeHttp handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
