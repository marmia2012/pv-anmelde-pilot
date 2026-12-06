using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace PvAutopilot.Sources.SharePoint;

/// <summary>
/// Holt per Client-Credentials ein Graph-Token (<c>https://graph.microsoft.com/.default</c>) und hält es bis kurz vor Ablauf vor.
/// Fehlermeldungen enthalten nie Secret, Token oder Antwort-Body.
/// </summary>
public sealed class GraphTokenProvider(IHttpClientFactory factory, IOptions<GraphOptions> options, TimeProvider time)
{
    public const string HttpClientName = "graph-token";

    private static readonly TimeSpan Margin = TimeSpan.FromMinutes(2);
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>Token und Ablauf als ein unveränderliches Objekt: Leser sehen immer ein zusammengehöriges Paar.</summary>
    private CachedToken? _cached;

    public async Task<string> GetTokenAsync(CancellationToken ct)
    {
        if (Valid(Volatile.Read(ref _cached)) is { } cachedToken)
            return cachedToken;

        await _lock.WaitAsync(ct);
        try
        {
            if (Valid(Volatile.Read(ref _cached)) is { } current)
                return current;

            var o = options.Value;
            if (!o.IsConfigured)
                throw new InvalidOperationException("Graph ist nicht konfiguriert (Graph:TenantId, Graph:ClientId, Graph:ClientSecret).");

            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"https://login.microsoftonline.com/{Uri.EscapeDataString(o.TenantId.Trim())}/oauth2/v2.0/token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "client_credentials",
                    ["client_id"] = o.ClientId.Trim(),
                    ["client_secret"] = o.ClientSecret,
                    ["scope"] = "https://graph.microsoft.com/.default",
                }),
            };
            using var response = await factory.CreateClient(HttpClientName).SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                var hint = response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized
                    ? " – Graph:TenantId, Graph:ClientId und Graph:ClientSecret prüfen"
                    : string.Empty;
                throw new HttpRequestException($"Graph-Token: HTTP {(int)response.StatusCode}{hint}", null, response.StatusCode);
            }

            var token = await response.Content.ReadFromJsonAsync<TokenResponse>(ct);
            if (string.IsNullOrEmpty(token?.AccessToken))
                throw new InvalidOperationException("Graph-Token: Antwort ohne Token.");

            Volatile.Write(ref _cached,
                new CachedToken(token.AccessToken, time.GetUtcNow().AddSeconds(Math.Max(token.ExpiresIn, 0)) - Margin));
            return token.AccessToken;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Verwirft das Token, wenn Graph es abgelehnt hat (401). Nur das abgelehnte Token wird verworfen; hat ein paralleler Aufruf
    /// schon ein neues geholt, bleibt es.
    /// </summary>
    public void Invalidate(string rejectedToken)
    {
        var cached = Volatile.Read(ref _cached);
        if (cached is not null && cached.Value == rejectedToken)
            Interlocked.CompareExchange(ref _cached, null, cached);
    }

    private string? Valid(CachedToken? cached) => cached is not null && time.GetUtcNow() < cached.ExpiresAt ? cached.Value : null;

    private sealed record CachedToken(string Value, DateTimeOffset ExpiresAt);

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}

/// <summary>
/// Setzt das Bearer-Token – nur für Graph-Hosts, damit es nie an andere Hosts (z. B. Download-Weiterleitungen) geht.
/// Antwortet Graph mit 401 (Token vorzeitig ungültig, z. B. widerrufen), wird das Token verworfen und die Anfrage genau einmal mit
/// neuem Token wiederholt – nur für Anfragen ohne Inhalt (alle Graph-Aufrufe hier sind GET), damit kein Body doppelt gesendet wird.
/// </summary>
public sealed class GraphAuthHandler(GraphTokenProvider tokens) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri is not { Host: "graph.microsoft.com" })
            return await base.SendAsync(request, ct);

        var token = await tokens.GetTokenAsync(ct);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await base.SendAsync(request, ct);
        if (response.StatusCode != HttpStatusCode.Unauthorized || request.Content is not null)
            return response;

        response.Dispose();
        tokens.Invalidate(token);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await tokens.GetTokenAsync(ct));
        return await base.SendAsync(request, ct);
    }
}
