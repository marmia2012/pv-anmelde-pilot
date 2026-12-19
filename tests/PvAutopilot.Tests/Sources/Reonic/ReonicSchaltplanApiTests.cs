using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using PvAutopilot.Sources.Reonic;
using PvAutopilot.Sources.Reonic.Api;

namespace PvAutopilot.Tests.Sources.Reonic;

/// <summary>B2: Request und Antwort des Checklisten-Exports gegen simulierte HTTP-Antworten.</summary>
public class ReonicSchaltplanApiTests
{
    private sealed class Recorder(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(ct));
            return respond(request);
        }
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static ReonicApiClient Client(HttpMessageHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("https://api.reonic.test/rest/v3/") });

    [Fact]
    public async Task Export_request_hides_contact_details_and_irrelevant_items()
    {
        var recorder = new Recorder(_ => Json("""{ "data": { "fileId": "f-1" } }"""));

        var result = await Client(recorder).ExportChecklistAsync("p1", "t1", default);

        Assert.Equal(ChecklistExportStatus.Started, result.Status);
        Assert.Equal("f-1", result.FileId);
        var request = Assert.Single(recorder.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.EndsWith("checklists/p1/t1/export", request.RequestUri!.AbsolutePath);
        using var body = System.Text.Json.JsonDocument.Parse(recorder.Bodies[0]);
        Assert.False(body.RootElement.GetProperty("showContactDetails").GetBoolean());
        Assert.False(body.RootElement.GetProperty("showIrrelevant").GetBoolean());
        // Kein Beispielbild und kein Titelblatt im Export (sonst landen sie im Seitenschnitt).
        Assert.False(body.RootElement.GetProperty("showExamples").GetBoolean());
        Assert.False(body.RootElement.GetProperty("showTitle").GetBoolean());
    }

    [Theory]
    [InlineData("""{ "data": {} }""")]
    [InlineData("""{ "data": { "id": "other-id" } }""")]
    [InlineData("""{ }""")]
    public async Task Export_response_without_file_id_is_a_technical_error(string json)
    {
        var client = Client(new Recorder(_ => Json(json)));

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ExportChecklistAsync("p1", "t1", default));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Files_request_always_bypasses_the_reonic_cache(bool bypassCache)
    {
        var recorder = new Recorder(_ => Json("""{ "data": { "url": "https://download.example/x.pdf" } }"""));
        var handler = new CacheBypassHandler(Options.Create(new ReonicOptions { BypassCache = bypassCache })) { InnerHandler = recorder };

        await Client(handler).GetFileAsync("f-1", default);

        var request = Assert.Single(recorder.Requests);
        Assert.Equal("no-cache", Assert.Single(request.Headers.GetValues("Reonic-Cache-Control")));
    }

    [Fact]
    public async Task Without_bypass_only_the_files_endpoint_is_fetched_fresh()
    {
        var recorder = new Recorder(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var handler = new CacheBypassHandler(Options.Create(new ReonicOptions { BypassCache = false })) { InnerHandler = recorder };

        await Client(handler).GetComponentVersionAsync("c1", "v1", default);
        await Client(handler).GetChecklistAsync("p1", "t1", default);

        Assert.False(recorder.Requests[0].Headers.Contains("Reonic-Cache-Control"));
        Assert.False(recorder.Requests[1].Headers.Contains("Reonic-Cache-Control"));
    }
}
