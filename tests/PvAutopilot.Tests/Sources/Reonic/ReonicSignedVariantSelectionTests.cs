using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PvAutopilot.Sources.Reonic;
using PvAutopilot.Sources.Reonic.Api;
using static PvAutopilot.Tests.Sources.Reonic.ReonicFixtures;

namespace PvAutopilot.Tests.Sources.Reonic;

/// <summary>A2: Netzanmeldung nimmt die Komponenten aus der unterschriebenen Variante, nie aus der Hauptvariante.</summary>
public class ReonicSignedVariantSelectionTests
{
    private const string PrimaryId = "primary-variant-id";
    private const string OldVariantId = "variant-old";
    private const string NewVariantId = "variant-new";
    private const string PendingVariantId = "variant-pending";

    private readonly Routes _routes = new();

    public ReonicSignedVariantSelectionTests()
    {
        _routes.Json[$"residentialProjects/{ProjectId}"] = Project(primaryVariantId: PrimaryId);
        // Hauptvariante bewusst nicht geroutet (404): ein Abruf wäre sichtbar in Calls.
        _routes.Json[ChecklistPath(ProjectId)] = Checklist();
        foreach (var (path, json) in Components)
            _routes.Json[path] = json;
    }

    private static string WithModuleCount(int count) => Variant().Replace("\"quantity\": 12,", $"\"quantity\": {count},").Replace("\"quantity\": 8,", "\"quantity\": 0,");

    private static string Sig(string id, string status, string? variantId, string signedAt) => $$"""
        { "id": "{{id}}", "status": "{{status}}", "signedVariantId": {{(variantId is null ? "null" : $"\"{variantId}\"")}},
          "signedPdfUrl": null, "signedAt": "{{signedAt}}" }
        """;

    private void Signatures(params string[] items) =>
        _routes.Json[$"residentialProjects/{ProjectId}/signatureRequests"] = $$"""{ "data": [ {{string.Join(",", items)}} ] }""";

    private Task<PvAutopilot.Core.Sources.PlanningData> Read(string? signatureRequestId = null) =>
        new ReonicPlanningDataSource(new ReonicApiClient(new HttpClient(_routes) { BaseAddress = new Uri("https://api.reonic.test/rest/v3/") }),
            Options.Create(new ReonicOptions { ChecklistTemplateId = ChecklistTemplateId }), NullLogger<ReonicPlanningDataSource>.Instance)
            .GetPlanningDataAsync(ProjectId, default, signatureRequestId);

    [Fact]
    public async Task Newest_signed_request_wins_over_older_signed_and_newer_unsigned()
    {
        _routes.Json[$"residentialProjects/{ProjectId}/variants/{OldVariantId}"] = WithModuleCount(5);
        _routes.Json[$"residentialProjects/{ProjectId}/variants/{NewVariantId}"] = WithModuleCount(7);
        _routes.Json[$"residentialProjects/{ProjectId}/variants/{PendingVariantId}"] = WithModuleCount(9);
        Signatures(
            Sig("s-new", "signed", NewVariantId, "2026-11-20T10:00:00Z"),
            Sig("s-old", "signed", OldVariantId, "2026-11-01T10:00:00Z"),
            Sig("s-pending", "awaitingSignature", PendingVariantId, "2026-12-01T10:00:00Z"));

        var data = await Read();

        Assert.Empty(data.Problems);
        Assert.Equal(7m, Assert.Single(data.Module).Anzahl);
        Assert.Contains($"residentialProjects/{ProjectId}/variants/{NewVariantId}", _routes.Calls);
        Assert.DoesNotContain($"residentialProjects/{ProjectId}/variants/{OldVariantId}", _routes.Calls);
        Assert.DoesNotContain($"residentialProjects/{ProjectId}/variants/{PendingVariantId}", _routes.Calls);
    }

    [Fact]
    public async Task Primary_variant_is_never_requested()
    {
        _routes.Json[$"residentialProjects/{ProjectId}/variants/{NewVariantId}"] = WithModuleCount(7);
        Signatures(Sig("s-new", "signed", NewVariantId, "2026-11-20T10:00:00Z"));

        await Read();

        Assert.DoesNotContain(_routes.Calls, c => c.Contains(PrimaryId));
    }

    [Fact]
    public async Task Without_signed_request_there_is_a_problem_and_no_components_and_no_variant_call()
    {
        _routes.Json[$"residentialProjects/{ProjectId}/variants/{PendingVariantId}"] = WithModuleCount(9);
        Signatures(Sig("s-pending", "awaitingSignature", PendingVariantId, "2026-12-01T10:00:00Z"));

        var data = await Read();

        Assert.Contains("Reonic: kein unterschriebenes Angebot", data.Problems);
        Assert.Empty(data.Module);
        Assert.Empty(data.Wechselrichter);
        Assert.DoesNotContain(_routes.Calls, c => c.Contains("/variants/"));
    }

    [Fact]
    public async Task Unloadable_signed_variant_is_reported()
    {
        Signatures(Sig("s-new", "signed", NewVariantId, "2026-11-20T10:00:00Z")); // Variante nicht geroutet -> 404

        var data = await Read();

        Assert.Contains("Reonic: unterschriebene Variante nicht gefunden", data.Problems);
        Assert.Empty(data.Module);
    }

    private sealed class Routes : HttpMessageHandler
    {
        public Dictionary<string, string> Json { get; } = [];
        public List<string> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath)["/rest/v3/".Length..];
            Calls.Add(path);
            return Task.FromResult(Json.TryGetValue(path, out var json)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    [Fact]
    public async Task Given_signature_selects_its_variant_even_if_a_newer_one_is_signed()
    {
        _routes.Json[$"residentialProjects/{ProjectId}/variants/{OldVariantId}"] = WithModuleCount(5);
        _routes.Json[$"residentialProjects/{ProjectId}/variants/{NewVariantId}"] = WithModuleCount(7);
        Signatures(
            Sig("s-new", "signed", NewVariantId, "2026-11-20T10:00:00Z"),
            Sig("s-old", "signed", OldVariantId, "2026-11-01T10:00:00Z"));

        var data = await Read(" s-old ");

        Assert.Empty(data.Problems);
        Assert.Equal(5m, Assert.Single(data.Module).Anzahl);
        Assert.DoesNotContain($"residentialProjects/{ProjectId}/variants/{NewVariantId}", _routes.Calls);
    }

    [Theory]
    [InlineData("s-pending")]
    [InlineData("s-unknown")]
    public async Task Given_signature_that_is_unknown_or_unsigned_is_a_problem_without_fallback(string signature)
    {
        _routes.Json[$"residentialProjects/{ProjectId}/variants/{NewVariantId}"] = WithModuleCount(7);
        _routes.Json[$"residentialProjects/{ProjectId}/variants/{PendingVariantId}"] = WithModuleCount(9);
        Signatures(
            Sig("s-new", "signed", NewVariantId, "2026-11-20T10:00:00Z"),
            Sig("s-pending", "awaitingSignature", PendingVariantId, "2026-12-01T10:00:00Z"));

        var data = await Read(signature);

        Assert.Contains("Reonic: übertragene Signatur nicht gefunden oder nicht unterschrieben", data.Problems);
        Assert.Empty(data.Module);
        Assert.DoesNotContain(_routes.Calls, c => c.Contains("/variants/"));
    }
}
