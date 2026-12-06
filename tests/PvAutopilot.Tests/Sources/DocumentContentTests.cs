using System.Net;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Sources;
using PvAutopilot.Sources.HubSpot.Api;
using PvAutopilot.Sources.HubSpot.Documents;
using PvAutopilot.Sources.Reonic;
using PvAutopilot.Sources.Reonic.Api;
using PvAutopilot.Tests.Sources.HubSpot;
using LogCapture = PvAutopilot.Tests.Sources.HubSpot.CapturingLogger<PvAutopilot.Core.Sources.DocumentContentResolver>;

namespace PvAutopilot.Tests.Sources;

public class DocumentContentResolverTests
{
    private readonly LogCapture _log = new();

    private DocumentContentResolver Resolver(long maxBytes, params IDocumentContentSource[] sources) =>
        new(sources, Options.Create(new DocumentContentOptions { MaxBytes = maxBytes }), _log);

    private static DocumentRef Doc(string source) => new(DocumentKind.Datenblatt, source, "geheime-referenz", "Geheim Müller.pdf");

    [Fact]
    public async Task Each_document_goes_to_the_source_that_serves_its_source_name()
    {
        var a = new StubSource(["reonic-catalog", "reonic-checklist"], [1]);
        var b = new StubSource(["sharepoint"], [2, 2]);
        var resolver = Resolver(100, a, b);

        var fromB = await resolver.GetContentAsync(Doc("sharepoint"), default);
        var fromA = await resolver.GetContentAsync(Doc("reonic-checklist"), default);

        Assert.Equal([2, 2], fromB.Bytes);
        Assert.Equal([1], fromA.Bytes);
        Assert.Equal(1, a.Calls);
        Assert.Equal(1, b.Calls);
    }

    [Fact]
    public async Task Unknown_source_is_a_technical_error_naming_source_and_kind_but_not_the_reference()
    {
        var ex = await Assert.ThrowsAsync<DocumentUnavailableException>(() =>
            Resolver(100, new StubSource(["sharepoint"], [1])).GetContentAsync(Doc("irgendwas"), default));

        Assert.Contains("irgendwas", ex.Message);
        Assert.DoesNotContain("geheime-referenz", ex.Message);
        Assert.DoesNotContain("Müller", ex.Message);
    }

    [Fact]
    public async Task Source_names_are_compared_exactly()
    {
        await Assert.ThrowsAsync<DocumentUnavailableException>(() =>
            Resolver(100, new StubSource(["sharepoint"], [1])).GetContentAsync(Doc("SharePoint"), default));
    }

    [Fact]
    public async Task Document_over_the_limit_is_too_large()
    {
        var ex = await Assert.ThrowsAsync<DocumentTooLargeException>(() =>
            Resolver(3, new StubSource(["s"], new byte[4])).GetContentAsync(Doc("s"), default));

        Assert.Equal(DocumentKind.Datenblatt, ex.Kind);
        Assert.Equal("s", ex.DocumentSource);
        Assert.DoesNotContain("geheime-referenz", ex.Message);
    }

    [Fact]
    public async Task Document_exactly_at_the_limit_is_accepted()
    {
        var content = await Resolver(4, new StubSource(["s"], new byte[4])).GetContentAsync(Doc("s"), default);

        Assert.Equal(4, content.Bytes.Length);
    }

    [Fact]
    public async Task Log_has_source_kind_and_size_but_never_reference_or_file_name()
    {
        await Resolver(100, new StubSource(["s"], new byte[7])).GetContentAsync(Doc("s"), default);

        Assert.Contains("DocumentSource=s", _log.All);
        Assert.Contains("Bytes=7", _log.All);
        Assert.DoesNotContain("geheime-referenz", _log.All);
        Assert.DoesNotContain("Müller", _log.All);
    }

    private sealed class StubSource(string[] sources, byte[] bytes) : IDocumentContentSource
    {
        public IReadOnlyCollection<string> Sources { get; } = sources;
        public int Calls { get; private set; }

        public Task<DocumentContent> GetContentAsync(DocumentRef document, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new DocumentContent(bytes, "application/pdf", document.FileName));
        }
    }
}

public class ReonicDocumentContentSourceTests
{
    private readonly FakeHttp _http = new();

    private ReonicDocumentContentSource Source(long max = 100) =>
        new(new ReonicFileDownloader(new HttpClient(_http)), Options.Create(new DocumentContentOptions { MaxBytes = max }));

    private static DocumentRef Doc(string url = "https://files.example/d.pdf?sig=1") =>
        new(DocumentKind.Datenblatt, "reonic-catalog", url, "datenblatt.pdf");

    [Fact]
    public void Serves_the_three_reonic_sources()
    {
        Assert.Equivalent(new[] { "reonic-catalog", "reonic-checklist", "reonic-signature" }, Source().Sources);
    }

    [Fact]
    public async Task Ok_returns_bytes_with_content_type_from_the_file_name()
    {
        _http.Respond = _ => FakeHttp.Bytes([1, 2, 3]);

        var content = await Source().GetContentAsync(Doc(), default);

        Assert.Equal([1, 2, 3], content.Bytes);
        Assert.Equal("application/pdf", content.ContentType);
        Assert.Equal("datenblatt.pdf", content.FileName);
        Assert.Null(Assert.Single(_http.Requests).Authorization);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Gone)]
    public async Task Unavailable_file_is_a_technical_error_without_the_url(HttpStatusCode status)
    {
        _http.Respond = _ => new HttpResponseMessage(status);

        var ex = await Assert.ThrowsAsync<DocumentUnavailableException>(() => Source().GetContentAsync(Doc(), default));

        Assert.DoesNotContain("files.example", ex.Message);
    }

    [Fact]
    public async Task Non_https_url_is_unavailable_without_a_request()
    {
        await Assert.ThrowsAsync<DocumentUnavailableException>(() => Source().GetContentAsync(Doc("http://files.example/a.pdf"), default));

        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task Too_large_file_throws_too_large_with_the_configured_limit()
    {
        _http.Respond = _ => FakeHttp.Bytes(new byte[11]);

        await Assert.ThrowsAsync<DocumentTooLargeException>(() => Source(max: 10).GetContentAsync(Doc(), default));
    }

    [Fact]
    public async Task Server_error_is_thrown_for_retry()
    {
        _http.Respond = _ => new HttpResponseMessage(HttpStatusCode.BadGateway);

        await Assert.ThrowsAsync<HttpRequestException>(() => Source().GetContentAsync(Doc(), default));
    }

    [Fact]
    public async Task Fetch_distinguishes_ok_unavailable_and_too_large()
    {
        var downloader = new ReonicFileDownloader(new HttpClient(_http));
        _http.Respond = _ => FakeHttp.Bytes([1, 2]);
        var ok = await downloader.FetchAsync("https://files.example/a.pdf", 10, default);
        _http.Respond = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
        var gone = await downloader.FetchAsync("https://files.example/a.pdf", 10, default);
        _http.Respond = _ => FakeHttp.Bytes(new byte[20]);
        var big = await downloader.FetchAsync("https://files.example/a.pdf", 10, default);

        Assert.Equal(FileFetchStatus.Ok, ok.Status);
        Assert.Equal([1, 2], ok.Content);
        Assert.Equal(FileFetchStatus.Unavailable, gone.Status);
        Assert.Equal(FileFetchStatus.TooLarge, big.Status);
        Assert.Null(big.Content);
    }
}

public class HubSpotDocumentContentSourceTests
{
    private readonly HubSpotHandler _api = new();
    private readonly FakeHttp _download = new();

    private HubSpotDocumentContentSource Source(long max = 100) => new(
        new HubSpotApiClient(new HttpClient(_api) { BaseAddress = new Uri(HubSpotRig.BaseUrl) }),
        new HubSpotFileDownloader(new HttpClient(_download)),
        Options.Create(new DocumentContentOptions { MaxBytes = max }));

    private static DocumentRef Doc() => new(DocumentKind.EvuVollmacht, VollmachtFinder.Source, "555", "vollmacht.pdf");

    [Fact]
    public async Task Signed_url_is_downloaded_without_any_authorization_header()
    {
        _api.Get("files/v3/files/555/signed-url", new { url = "https://cdn.example/f.pdf?sig=abc", size = 3 });
        _download.Respond = _ => FakeHttp.Bytes([7, 8, 9]);

        var content = await Source().GetContentAsync(Doc(), default);

        Assert.Equal([7, 8, 9], content.Bytes);
        Assert.Equal("application/pdf", content.ContentType);
        var request = Assert.Single(_download.Requests);
        Assert.Equal("https://cdn.example/f.pdf?sig=abc", request.Uri.ToString());
        Assert.Null(request.Authorization);
        Assert.Single(_api.Requests);
    }

    [Fact]
    public async Task Missing_file_gives_unavailable_without_download()
    {
        var ex = await Assert.ThrowsAsync<DocumentUnavailableException>(() => Source().GetContentAsync(Doc(), default));

        Assert.Empty(_download.Requests);
        Assert.DoesNotContain("555", ex.Message);
    }

    [Theory]
    [InlineData("http://cdn.example/f.pdf")]
    [InlineData("")]
    [InlineData("nicht-absolut")]
    public async Task Non_https_or_missing_url_is_unavailable(string url)
    {
        _api.Get("files/v3/files/555/signed-url", new { url, size = 3 });

        await Assert.ThrowsAsync<DocumentUnavailableException>(() => Source().GetContentAsync(Doc(), default));

        Assert.Empty(_download.Requests);
    }

    [Fact]
    public async Task Announced_size_over_limit_is_too_large_before_downloading()
    {
        _api.Get("files/v3/files/555/signed-url", new { url = "https://cdn.example/f.pdf", size = 101 });

        await Assert.ThrowsAsync<DocumentTooLargeException>(() => Source(100).GetContentAsync(Doc(), default));

        Assert.Empty(_download.Requests);
    }

    [Fact]
    public async Task Download_over_limit_is_too_large()
    {
        _api.Get("files/v3/files/555/signed-url", new { url = "https://cdn.example/f.pdf" });
        _download.Respond = _ => FakeHttp.Bytes(new byte[101]);

        await Assert.ThrowsAsync<DocumentTooLargeException>(() => Source(100).GetContentAsync(Doc(), default));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Gone)]
    public async Task Expired_signature_is_unavailable(HttpStatusCode status)
    {
        _api.Get("files/v3/files/555/signed-url", new { url = "https://cdn.example/f.pdf" });
        _download.Respond = _ => new HttpResponseMessage(status);

        await Assert.ThrowsAsync<DocumentUnavailableException>(() => Source().GetContentAsync(Doc(), default));
    }

    [Fact]
    public async Task Server_error_on_download_is_thrown_for_retry_without_the_url_in_the_message()
    {
        _api.Get("files/v3/files/555/signed-url", new { url = "https://cdn.example/f.pdf?sig=geheim" });
        _download.Respond = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => Source().GetContentAsync(Doc(), default));

        Assert.DoesNotContain("geheim", ex.Message);
    }

    [Fact]
    public void Serves_the_hubspot_files_source()
    {
        Assert.Contains(VollmachtFinder.Source, Source().Sources);
    }
}
