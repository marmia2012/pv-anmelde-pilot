using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.Http;
using PvAutopilot.Core.Orders;
using PvAutopilot.Sources.Reonic;
using PvAutopilot.Sources.Reonic.Api;
using PvAutopilot.Tests.Sources.HubSpot;

namespace PvAutopilot.Tests.Sources.Reonic;

/// <summary>Simulierte Reonic-API für den Ablauf Sales → Projekt (Feature C). Fiktive Daten, kein echter Aufruf.</summary>
internal static class ReonicOrderFlowFixtures
{
    public const string BaseUrl = "https://api.reonic.test/rest/v3/";
    public const string ProjectId = "proj-1";
    public const string BoardId = "board-sales";
    public const string ColumnId = "col-auftrag-erhalten";
    public const string TenantId = "tenant-77";
    public const string VariantId = "var-9";

    public static string Project(string? stage = "offer", string placements = "[]", string? portalUrl = null, string? variantId = VariantId,
        string? dealId = "4711") => $$"""
        {
          "id": "{{ProjectId}}",
          "name": "Testprojekt",
          "stage": {{Json(stage)}},
          "kanbanPlacements": {{placements}},
          "deal": { "state": "won" },
          "primaryOfferVariantId": {{Json(variantId)}},
          "customerPortalUrl": {{Json(portalUrl ?? $"https://portal.reonic.de/public/{TenantId}/customer-portal/{ProjectId}")}},
          "integrations": { "hubspotDealId": {{Json(dealId)}} },
          "meterNumber": null
        }
        """;

    public static string Placement(string board, string column) => $$"""{ "boardId": "{{board}}", "columnId": "{{column}}" }""";

    private static string Json(string? value) => value is null ? "null" : $"\"{value}\"";

    public static string Path(SeenRequest r) => Uri.UnescapeDataString(r.Uri.AbsolutePath)["/rest/v3/".Length..];

    public static ReonicApiClient Api(FakeHttp http, bool withBackoff = false)
    {
        HttpMessageHandler handler = http;
        if (withBackoff)
            handler = new ExponentialBackoffHandler((_, _) => Task.CompletedTask) { InnerHandler = http };
        return new ReonicApiClient(new HttpClient(handler) { BaseAddress = new Uri(BaseUrl) });
    }
}

/// <summary>C2: Verschieben nach „Auftrag erhalten“ – nur wenn noch nicht dort, nie zurück, nur mit Reonic:WriteEnabled.</summary>
public class ReonicProjectBoardTests
{
    private readonly ReonicOptions _options = new()
    {
        WriteEnabled = true,
        AuftragErhalten = new() { BoardId = ReonicOrderFlowFixtures.BoardId, ColumnId = ReonicOrderFlowFixtures.ColumnId },
    };
    private readonly CapturingLogger<ReonicProjectBoard> _log = new();
    private string _project = ReonicOrderFlowFixtures.Project();
    private Func<HttpResponseMessage> _post = () => new HttpResponseMessage(HttpStatusCode.OK);
    private readonly FakeHttp _http;

    public ReonicProjectBoardTests()
    {
        _http = new FakeHttp(r => r.Method == HttpMethod.Get && ReonicOrderFlowFixtures.Path(r) == $"residentialProjects/{ReonicOrderFlowFixtures.ProjectId}"
            ? FakeHttp.Json(_project)
            : r.Method == HttpMethod.Post && ReonicOrderFlowFixtures.Path(r) == $"residentialProjects/{ReonicOrderFlowFixtures.ProjectId}/update"
                ? _post()
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private ReonicProjectBoard Board(bool withBackoff = false) =>
        new(ReonicOrderFlowFixtures.Api(_http, withBackoff), Options.Create(_options), _log);

    private Task<PlanningMoveResult> MoveAsync(bool withBackoff = false) =>
        Board(withBackoff).MoveToOrderReceivedAsync(ReonicOrderFlowFixtures.ProjectId, default);

    private IEnumerable<SeenRequest> Posts => _http.Requests.Where(r => r.Method == HttpMethod.Post);

    [Fact]
    public async Task Project_in_offer_on_an_offer_board_is_moved_with_only_the_target_placement_on_the_installation_board()
    {
        // Zwei Boards in zwei Phasen: Angebots-Board (offer) und Ziel-Board (installation). Reonic verlangt eine Phase je Liste;
        // die Zielplatzierung verschiebt das Projekt in die Phase des Ziel-Boards, die Angebots-Platzierung darf nicht mit.
        _project = ReonicOrderFlowFixtures.Project("offer", $"[ {ReonicOrderFlowFixtures.Placement("board-angebote", "col-angebot")} ]");

        var result = await MoveAsync();

        Assert.Equal(PlanningMoveOutcome.Moved, result.Outcome);
        var post = Assert.Single(Posts);
        var body = JsonDocument.Parse(post.Body!).RootElement;
        Assert.Equal(["kanbanPlacements"], body.EnumerateObject().Select(p => p.Name));
        var placements = body.GetProperty("kanbanPlacements").EnumerateArray()
            .Select(p => (p.GetProperty("boardId").GetString(), p.GetProperty("columnId").GetString())).ToList();
        Assert.Equal([(ReonicOrderFlowFixtures.BoardId, ReonicOrderFlowFixtures.ColumnId)], placements);
    }

    [Fact]
    public async Task Target_board_in_the_offer_stage_replaces_the_placement_of_the_same_stage()
    {
        _options.AuftragErhalten.Stage = "offer";
        _project = ReonicOrderFlowFixtures.Project("offer", $"[ {ReonicOrderFlowFixtures.Placement(ReonicOrderFlowFixtures.BoardId, "col-angebot")} ]");

        Assert.Equal(PlanningMoveOutcome.Moved, (await MoveAsync()).Outcome);
        var placements = JsonDocument.Parse(Assert.Single(Posts).Body!).RootElement.GetProperty("kanbanPlacements").EnumerateArray()
            .Select(p => p.GetProperty("columnId").GetString()).ToList();
        Assert.Equal([ReonicOrderFlowFixtures.ColumnId], placements);
    }

    [Fact]
    public async Task Project_in_a_stage_after_the_target_board_stage_is_not_moved_back()
    {
        _options.AuftragErhalten.Stage = "request";
        _project = ReonicOrderFlowFixtures.Project("offer");

        Assert.Equal(PlanningMoveOutcome.LaterStage, (await MoveAsync()).Outcome);
        Assert.Empty(Posts);
    }

    [Fact]
    public async Task State_before_the_write_is_always_read_without_cache_even_when_bypass_cache_is_off()
    {
        _options.BypassCache = false;
        var headers = new List<string?>();
        var capture = new HeaderCapture(headers) { InnerHandler = _http };
        var bypass = new CacheBypassHandler(Options.Create(_options)) { InnerHandler = capture };
        var api = new ReonicApiClient(new HttpClient(bypass) { BaseAddress = new Uri(ReonicOrderFlowFixtures.BaseUrl) });

        await new ReonicProjectBoard(api, Options.Create(_options), _log).MoveToOrderReceivedAsync(ReonicOrderFlowFixtures.ProjectId, default);

        Assert.Equal("no-cache", headers[0]);
        // Andere Lesezugriffe folgen weiter Reonic:BypassCache.
        await api.GetVariantAsync(ReonicOrderFlowFixtures.ProjectId, "v", default);
        Assert.Null(headers[^1]);
    }

    private sealed class HeaderCapture(List<string?> headers) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            headers.Add(request.Headers.TryGetValues("Reonic-Cache-Control", out var v) ? string.Join(",", v) : null);
            return base.SendAsync(request, ct);
        }
    }

    [Fact]
    public async Task Project_already_in_the_target_column_is_not_posted_again()
    {
        _project = ReonicOrderFlowFixtures.Project("installation", $"[ {ReonicOrderFlowFixtures.Placement(ReonicOrderFlowFixtures.BoardId, ReonicOrderFlowFixtures.ColumnId)} ]");

        Assert.Equal(PlanningMoveOutcome.AlreadyThere, (await MoveAsync()).Outcome);
        Assert.Empty(Posts);
    }

    [Theory]
    [InlineData("installation")]
    [InlineData("finished")]
    public async Task Project_in_a_later_stage_is_never_moved_back(string stage)
    {
        _project = ReonicOrderFlowFixtures.Project(stage, $"[ {ReonicOrderFlowFixtures.Placement("board-projekt", "col-montage")} ]");

        Assert.Equal(PlanningMoveOutcome.LaterStage, (await MoveAsync()).Outcome);
        Assert.Empty(Posts);
    }

    [Fact]
    public async Task Project_in_an_earlier_stage_is_moved()
    {
        _project = ReonicOrderFlowFixtures.Project("request");

        Assert.Equal(PlanningMoveOutcome.Moved, (await MoveAsync()).Outcome);
        Assert.Single(Posts);
    }

    [Fact]
    public async Task Project_with_unknown_stage_is_not_moved()
    {
        _project = ReonicOrderFlowFixtures.Project(null);

        Assert.Equal(PlanningMoveOutcome.LaterStage, (await MoveAsync()).Outcome);
        Assert.Empty(Posts);
    }

    [Fact]
    public async Task Second_run_after_the_move_does_not_post_again()
    {
        await MoveAsync();
        _project = ReonicOrderFlowFixtures.Project("offer", $"[ {ReonicOrderFlowFixtures.Placement(ReonicOrderFlowFixtures.BoardId, ReonicOrderFlowFixtures.ColumnId)} ]");

        Assert.Equal(PlanningMoveOutcome.AlreadyThere, (await MoveAsync()).Outcome);
        Assert.Single(Posts);
    }

    [Fact]
    public async Task Without_write_enabled_there_is_no_post_only_the_preview()
    {
        _options.WriteEnabled = false;

        Assert.Equal(PlanningMoveOutcome.WriteDisabled, (await MoveAsync()).Outcome);
        Assert.All(_http.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task Without_configured_column_nothing_is_read_or_written()
    {
        _options.AuftragErhalten = new();

        Assert.Equal(PlanningMoveOutcome.NotConfigured, (await MoveAsync()).Outcome);
        Assert.Empty(_http.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task Client_error_is_reported_as_rejected_without_retry(HttpStatusCode status)
    {
        _post = () => new HttpResponseMessage(status);

        var result = await MoveAsync(withBackoff: true);

        Assert.Equal(new PlanningMoveResult(PlanningMoveOutcome.Rejected, (int)status), result);
        Assert.Single(Posts);
    }

    [Fact]
    public async Task Server_error_throws_for_a_job_retry_and_the_post_is_not_repeated_by_the_backoff()
    {
        _post = () => new HttpResponseMessage(HttpStatusCode.InternalServerError);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => MoveAsync(withBackoff: true));

        Assert.Equal(HttpStatusCode.InternalServerError, ex.StatusCode);
        Assert.Single(Posts);
    }

    [Fact]
    public async Task Rate_limit_on_the_post_is_retried_by_the_backoff()
    {
        var calls = 0;
        _post = () => ++calls == 1 ? new HttpResponseMessage(HttpStatusCode.TooManyRequests) : new HttpResponseMessage(HttpStatusCode.OK);

        Assert.Equal(PlanningMoveOutcome.Moved, (await MoveAsync(withBackoff: true)).Outcome);
        Assert.Equal(2, Posts.Count());
    }

    [Fact]
    public async Task Unknown_project_is_reported_without_post()
    {
        _project = "";
        var board = new ReonicProjectBoard(ReonicOrderFlowFixtures.Api(new FakeHttp()), Options.Create(_options), _log);

        Assert.Equal(PlanningMoveOutcome.ProjectNotFound, (await board.MoveToOrderReceivedAsync("unbekannt", default)).Outcome);
    }
}

/// <summary>C1: Angebotslinks aus Reonic – extern über die URL-Vorlage, intern über <c>GET /links</c>.</summary>
public class ReonicOfferLinkSourceTests
{
    private const string InternalUrl = "https://app.reonic.de/intern/angebot/geheim-intern-123";

    private readonly ReonicOptions _options = new() { OfferWebUrlTemplate = "https://angebot.reonic.de/{tenantId}/offer/{projectId}?variant={variantId}" };
    private readonly CapturingLogger<ReonicOfferLinkSource> _log = new();
    private string _project = ReonicOrderFlowFixtures.Project();
    private bool _linkFound = true;
    private HttpStatusCode? _linkStatus;
    private readonly FakeHttp _http;

    public ReonicOfferLinkSourceTests()
    {
        _http = new FakeHttp(r => ReonicOrderFlowFixtures.Path(r) switch
        {
            $"residentialProjects/{ReonicOrderFlowFixtures.ProjectId}" => FakeHttp.Json(_project),
            "links" when _linkStatus is { } status => new HttpResponseMessage(status),
            "links" when _linkFound => FakeHttp.Json($$"""{ "url": "{{InternalUrl}}" }"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
    }

    private Task<OfferLinks?> GetAsync() =>
        new ReonicOfferLinkSource(ReonicOrderFlowFixtures.Api(_http), Options.Create(_options), _log)
            .GetOfferLinksAsync(ReonicOrderFlowFixtures.ProjectId, default);

    [Fact]
    public async Task Template_is_filled_with_tenant_project_and_variant_and_internal_link_comes_from_links()
    {
        var links = await GetAsync();

        Assert.NotNull(links);
        Assert.Equal("4711", links.CrmDealId);
        Assert.Equal($"https://angebot.reonic.de/{ReonicOrderFlowFixtures.TenantId}/offer/{ReonicOrderFlowFixtures.ProjectId}?variant={ReonicOrderFlowFixtures.VariantId}",
            links.ExternalUrl);
        Assert.Equal(InternalUrl, links.InternalUrl);
        var linkCall = Assert.Single(_http.Requests, r => ReonicOrderFlowFixtures.Path(r) == "links");
        Assert.Equal($"?type=residentialOffer&id={ReonicOrderFlowFixtures.ProjectId}", linkCall.Uri.Query);
        Assert.All(_http.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task Empty_template_gives_no_external_link_and_a_warning()
    {
        _options.OfferWebUrlTemplate = "";

        var links = await GetAsync();

        Assert.Null(links!.ExternalUrl);
        Assert.Equal(InternalUrl, links.InternalUrl);
        Assert.Contains(_log.Messages, m => m.StartsWith("Warning") && m.Contains("OfferWebUrlTemplate"));
    }

    [Fact]
    public async Task Links_404_gives_only_the_external_link()
    {
        _linkFound = false;

        var links = await GetAsync();

        Assert.NotNull(links!.ExternalUrl);
        Assert.Null(links.InternalUrl);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Links_access_denied_gives_the_external_link_and_marks_the_internal_link_as_denied(HttpStatusCode status)
    {
        _linkStatus = status;

        var links = await GetAsync();

        Assert.NotNull(links!.ExternalUrl);
        Assert.Null(links.InternalUrl);
        Assert.True(links.InternalLinkDenied);
    }

    [Fact]
    public async Task Links_server_error_still_throws_for_a_job_retry()
    {
        _linkStatus = HttpStatusCode.InternalServerError;

        await Assert.ThrowsAsync<HttpRequestException>(GetAsync);
    }

    [Fact]
    public async Task Missing_variant_or_portal_url_gives_no_external_link()
    {
        _project = ReonicOrderFlowFixtures.Project(variantId: null);
        Assert.Null((await GetAsync())!.ExternalUrl);

        _project = ReonicOrderFlowFixtures.Project(portalUrl: "https://portal.reonic.de/anders/aufgebaut");
        Assert.Null((await GetAsync())!.ExternalUrl);
    }

    [Fact]
    public async Task Unknown_project_returns_null()
    {
        _project = "";
        var source = new ReonicOfferLinkSource(ReonicOrderFlowFixtures.Api(new FakeHttp()), Options.Create(_options), _log);

        Assert.Null(await source.GetOfferLinksAsync("unbekannt", default));
    }

    [Fact]
    public async Task Logs_contain_neither_links_nor_tenant()
    {
        await GetAsync();
        _options.OfferWebUrlTemplate = "";
        _linkFound = false;
        await GetAsync();

        Assert.DoesNotContain("geheim-intern", _log.All);
        Assert.DoesNotContain(ReonicOrderFlowFixtures.TenantId, _log.All);
        Assert.DoesNotContain("https://", _log.All);
    }

    [Theory]
    [InlineData("https://portal.reonic.de/public/t-1/customer-portal/p-1", "t-1")]
    [InlineData("https://portal.reonic.de/public/t-2", "t-2")]
    [InlineData("https://portal.reonic.de/public/", null)]
    [InlineData("https://portal.reonic.de/x/t-1", null)]
    [InlineData("kein link", null)]
    [InlineData(null, null)]
    public void Tenant_id_is_the_segment_after_public(string? url, string? expected) =>
        Assert.Equal(expected, ReonicOfferLinkSource.TenantId(url));

    [Fact]
    public void Build_escapes_values_and_ignores_unused_placeholders()
    {
        Assert.Equal("https://x/a%2Fb/p", ReonicOfferLinkSource.Build("https://x/{tenantId}/{projectId}", "a/b", "p", null));
        Assert.Null(ReonicOfferLinkSource.Build("https://x/{variantId}", "t", "p", null));
    }
}

/// <summary>C3: Ohne Artikel keine Preisprobleme, ohne PDF kein PDF-Problem.</summary>
public class ReonicSignedOrderSwitchTests
{
    [Fact]
    public async Task Without_line_items_and_pdf_price_and_pdf_problems_are_dropped()
    {
        var routes = new ReonicRoutes();
        routes.Json[$"residentialProjects/{ReonicFixtures.ProjectId}"] = ReonicFixtures.Project();
        routes.Json[$"residentialProjects/{ReonicFixtures.ProjectId}/signatureRequests"] = ReonicFixtures.SignatureRequests();
        routes.Json[$"residentialProjects/{ReonicFixtures.ProjectId}/variants/{ReonicFixtures.VariantId}"] = ReonicFixtures.Variant().Replace("\"gross\": 1, \"vat\": 0, \"vatRate\"", "\"gross\": null, \"vat\": 0, \"vatRate\"");
        foreach (var (path, json) in ReonicFixtures.Components)
            routes.Json[path] = json;

        async Task<IReadOnlyList<string>> ProblemsAsync(bool on)
        {
            var http = new HttpClient(routes) { BaseAddress = new Uri("https://api.reonic.test/rest/v3/") };
            var source = new ReonicSignedOrderSource(new ReonicApiClient(http), new ReonicFileDownloader(new HttpClient(routes)),
                Options.Create(new OrderTransferOptions { LineItems = on, SignedPdf = on }), new CapturingLogger<ReonicSignedOrderSource>());
            return (await source.GetSignedOrderAsync(ReonicFixtures.ProjectId, "sig-1", default))!.Problems;
        }

        var with = await ProblemsAsync(true);
        var without = await ProblemsAsync(false);

        Assert.Contains(with, p => p.Contains("Bruttopreis"));
        Assert.Contains(with, p => p.Contains("signedPdfUrl"));
        Assert.DoesNotContain(without, p => p.Contains("Bruttopreis"));
        Assert.DoesNotContain(without, p => p.Contains("signedPdfUrl"));
    }
}
