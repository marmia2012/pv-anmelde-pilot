using System.Net;

namespace PvAutopilot.Tests.Sources;

/// <summary>Aufgezeichnete Anfrage (Body schon gelesen, weil die Anfrage nach dem Senden entsorgt wird).</summary>
internal sealed record SeenRequest(HttpMethod Method, Uri Uri, string? Authorization, string? Body)
{
    public string PathAndQuery => Uri.PathAndQuery;
}

/// <summary>HTTP-Attrappe für Adaptertests: eine Antwortfunktion, alle Anfragen werden aufgezeichnet.</summary>
internal sealed class FakeHttp(Func<SeenRequest, HttpResponseMessage>? respond = null) : HttpMessageHandler
{
    public Func<SeenRequest, HttpResponseMessage> Respond { get; set; } = respond ?? (_ => new HttpResponseMessage(HttpStatusCode.NotFound));
    public List<SeenRequest> Requests { get; } = [];

    /// <summary>Wirft statt zu antworten (Timeout/Netzwerk).</summary>
    public Exception? Throw { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        var seen = new SeenRequest(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), body);
        Requests.Add(seen);
        if (Throw is not null)
            throw Throw;
        return Respond(seen);
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Bytes(byte[] data, string? contentType = null) =>
        new(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(data)
            {
                Headers = { ContentType = contentType is null ? null : new System.Net.Http.Headers.MediaTypeHeaderValue(contentType) },
            },
        };
}
