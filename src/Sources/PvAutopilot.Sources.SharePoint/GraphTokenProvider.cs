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
    private string? _token;
    private DateTimeOffset _expiresAt;

    public async Task<string> GetTokenAsync(CancellationToken ct)
    {
        if (_token is not null && time.GetUtcNow() < _expiresAt)
            return _token;

        await _lock.WaitAsync(ct);
        try
        {
            if (_token is not null && time.GetUtcNow() < _expiresAt)
                return _token;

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

            _expiresAt = time.GetUtcNow().AddSeconds(Math.Max(token.ExpiresIn, 0)) - Margin;
            _token = token.AccessToken;
            return _token;
        }
        finally
        {
            _lock.Release();
        }
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}

/// <summary>Setzt das Bearer-Token – nur für Graph-Hosts, damit es nie an andere Hosts (z. B. Download-Weiterleitungen) geht.</summary>
public sealed class GraphAuthHandler(GraphTokenProvider tokens) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri is { Host: "graph.microsoft.com" })
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await tokens.GetTokenAsync(ct));
        return await base.SendAsync(request, ct);
    }
}
