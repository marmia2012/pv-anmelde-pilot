using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PvAutopilot.Core.Http;

namespace PvAutopilot.Sources.Reonic.Api;

/// <summary>
/// Zugriff auf die Reonic REST API v3: lesend, einziger Schreibpfad ist <see cref="UpdateKanbanPlacementsAsync"/>. Auth-, Cache-Header und Backoff setzt die HttpClient-Konfiguration
/// (<see cref="DependencyInjection"/>).
/// </summary>
public sealed class ReonicApiClient(HttpClient http)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <param name="fresh">Immer ohne Reonic-Cache lesen (<c>Reonic-Cache-Control: no-cache</c>), unabhängig von
    /// <see cref="ReonicOptions.BypassCache"/>: für den Zustand direkt vor einem Schreibzugriff.</param>
    public Task<ReonicProject?> GetProjectAsync(string projectId, CancellationToken ct, bool fresh = false) =>
        GetOrNullAsync<ReonicProject>($"residentialProjects/{Escape(projectId)}", ct, fresh);

    public Task<ReonicVariant?> GetVariantAsync(string projectId, string variantId, CancellationToken ct) =>
        GetOrNullAsync<ReonicVariant>($"residentialProjects/{Escape(projectId)}/variants/{Escape(variantId)}", ct);

    /// <returns>Alle Signaturanfragen des Projekts; leer, wenn das Projekt keine hat bzw. nicht existiert (404).</returns>
    public async Task<IReadOnlyList<ReonicSignatureRequest>> GetSignatureRequestsAsync(string projectId, CancellationToken ct) =>
        (await GetOrNullAsync<ReonicSignatureRequestsResponse>($"residentialProjects/{Escape(projectId)}/signatureRequests", ct))?.Data ?? [];

    public Task<ReonicComponent?> GetComponentVersionAsync(string componentId, string versionId, CancellationToken ct) =>
        GetOrNullAsync<ReonicComponent>($"components/{Escape(componentId)}/versions/{Escape(versionId)}", ct);

    public Task<ReonicChecklist?> GetChecklistAsync(string projectId, string stage, CancellationToken ct) =>
        GetOrNullAsync<ReonicChecklist>($"checklists/{Escape(projectId)}?stage={Escape(stage)}", ct);

    /// <summary><c>GET /links?type=residentialOffer&amp;id={projectId}</c> (Scope <c>links:read</c>): interner Link zum Angebot.</summary>
    /// <returns><c>null</c> bei 404.</returns>
    public Task<ReonicLink?> GetResidentialOfferLinkAsync(string projectId, CancellationToken ct) =>
        GetOrNullAsync<ReonicLink>($"links?type=residentialOffer&id={Escape(projectId)}", ct);

    /// <summary>
    /// Einziger Schreibpfad: <c>POST /residentialProjects/{id}/update</c> (Scope <c>projects:write</c>) mit
    /// <c>kanbanPlacements</c> (Replace-Semantik: die Liste ersetzt alle Platzierungen; nie zusammen mit <c>stage</c>).
    /// Der Backoff-Handler wiederholt diesen POST nur bei 429 (<see cref="ExponentialBackoffHandler.RateLimitOnly"/>).
    /// </summary>
    /// <returns><c>null</c> bei Erfolg; sonst der Statuscode einer dauerhaften Ablehnung (4xx außer 429).</returns>
    /// <exception cref="HttpRequestException">429 nach dem Backoff, 5xx: technisch, der Job wiederholt.</exception>
    public async Task<int?> UpdateKanbanPlacementsAsync(string projectId, IReadOnlyList<ReonicKanbanPlacement> placements, CancellationToken ct)
    {
        var path = $"residentialProjects/{Escape(projectId)}/update";
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(new { kanbanPlacements = placements }, options: Json),
        };
        request.Options.Set(ExponentialBackoffHandler.RateLimitOnly, true);
        using var response = await http.SendAsync(request, ct);
        if (response.IsSuccessStatusCode)
            return null;

        var status = (int)response.StatusCode;
        if (status is >= 400 and < 500 && response.StatusCode != HttpStatusCode.TooManyRequests)
            return status;
        // Nur Pfad und Status – der Body kann Kundendaten enthalten.
        throw new HttpRequestException($"Reonic POST {path}: HTTP {status}", null, response.StatusCode);
    }

    /// <returns><c>null</c> bei 404 (fachlich: nicht vorhanden). Andere Fehler werfen und werden vom Job wiederholt.</returns>
    private async Task<T?> GetOrNullAsync<T>(string path, CancellationToken ct, bool fresh = false) where T : class
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (fresh)
            request.Options.Set(CacheBypassHandler.ForceNoCache, true);
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        if (!response.IsSuccessStatusCode)
            // Nur Pfad und Status – der Body kann Kundendaten enthalten.
            throw new HttpRequestException($"Reonic {path.Split('?')[0]}: HTTP {(int)response.StatusCode}", null, response.StatusCode);

        return await response.Content.ReadFromJsonAsync<T>(Json, ct)
            ?? throw new InvalidOperationException($"Reonic {path.Split('?')[0]}: leere Antwort.");
    }

    private static string Escape(string value) => Uri.EscapeDataString(value);
}
