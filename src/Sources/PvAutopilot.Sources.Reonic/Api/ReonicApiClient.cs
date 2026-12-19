using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PvAutopilot.Core.Http;

namespace PvAutopilot.Sources.Reonic.Api;

/// <summary>
/// Zugriff auf die Reonic REST API v3, lesend bis auf zwei Schreibpfade, beide nur hinter <c>Reonic:WriteEnabled</c>: den Checklisten-Export
/// (<see cref="Schaltplan.SchaltplanExporter"/>) und <see cref="UpdateKanbanPlacementsAsync"/>. Auth-, Cache-Header und Backoff setzt die HttpClient-Konfiguration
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

    /// <returns>Die Checkliste der Vorlage im Projekt; <c>null</c>, wenn das Projekt sie nicht hat (404).</returns>
    public async Task<ReonicChecklist?> GetChecklistAsync(string projectId, string checklistTemplateId, CancellationToken ct) =>
        (await GetOrNullAsync<ReonicChecklistResponse>($"checklists/{Escape(projectId)}/{Escape(checklistTemplateId)}", ct))?.Data;

    /// <returns>
    /// Die Checkliste als rohes JSON (<c>data</c>), um daraus die Signatur ihres Stands zu bilden; <c>null</c> bei 404.
    /// </returns>
    public async Task<JsonElement?> GetChecklistJsonAsync(string projectId, string checklistTemplateId, CancellationToken ct)
    {
        if (await GetJsonOrNullAsync($"checklists/{Escape(projectId)}/{Escape(checklistTemplateId)}", ct) is not { } root)
            return null;
        return root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object ? data : root;
    }

    /// <summary>
    /// <c>POST /checklists/{projectId}/{checklistTemplateId}/export</c> (Scope <c>checklists:write</c>): stößt den PDF-Export an.
    /// Das PDF entsteht asynchron; die Antwort nennt die <c>fileId</c>, unter der es später bei <c>GET /files/{fileId}</c> liegt.
    /// Der Backoff wiederholt den POST nur bei 429 (dann ist nichts angelegt), nicht bei 5xx (der Export kann trotzdem laufen).
    /// </summary>
    /// <returns><see cref="ChecklistExportStatus.Rejected"/> bei 400 (z. B. Checkliste leer) und 404 (Checkliste nicht im Projekt).</returns>
    /// <exception cref="HttpRequestException">Andere Fehler (technisch, Retry).</exception>
    /// <exception cref="InvalidOperationException">Antwort ohne <c>fileId</c> (technisch).</exception>
    public async Task<ChecklistExportResult> ExportChecklistAsync(string projectId, string checklistTemplateId, CancellationToken ct)
    {
        var path = $"checklists/{Escape(projectId)}/{Escape(checklistTemplateId)}/export";
        // Spec 3.25.0: ohne Kontaktdaten (Default false, hier ausdrücklich), ohne „irrelevant“ markierte Items, ohne Beispielbilder
        // (sonst landete das Beispielbild des Schaltplan-Platzes im Schnitt) und ohne Titelblatt. Der Dateiname
        // ist fest (keine Kundendaten) und macht die Datei in Reonic als Export des Autopiloten erkennbar.
        var options = new
        {
            fileName = "PV-Pilot Schaltplan-Export", showContactDetails = false, showIrrelevant = false, showExamples = false, showTitle = false,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(options) };
        request.Options.Set(ExponentialBackoffHandler.RateLimitOnly, true);
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound)
            return new ChecklistExportResult(ChecklistExportStatus.Rejected, null, (int)response.StatusCode);
        if (!response.IsSuccessStatusCode)
            // Nur Pfad-Muster und Status – der Body kann Kundendaten enthalten.
            throw new HttpRequestException($"Reonic POST checklists/…/export: HTTP {(int)response.StatusCode}", null, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
        // Spec: { "data": { "fileId": "…" } }. Kein Rückfall auf "id": eine fremde ID im Ledger wäre schlimmer als ein Retry.
        var fileId = ReonicJson.FindString(body, "fileId")
            ?? throw new InvalidOperationException("Reonic POST checklists/…/export: Antwort ohne fileId.");
        return new ChecklistExportResult(ChecklistExportStatus.Started, fileId, (int)response.StatusCode);
    }

    /// <summary><c>GET /files/{fileId}</c>: Metadaten der Datei mit Download-URL (24 h gültig).</summary>
    /// <returns><c>null</c> bei 404 – beim Checklisten-Export heißt das „PDF noch nicht fertig“.</returns>
    public async Task<ReonicFile?> GetFileAsync(string fileId, CancellationToken ct) =>
        await GetJsonOrNullAsync($"files/{Escape(fileId)}", ct) is { } root
            ? new ReonicFile(fileId, ReonicJson.FindString(root, "url"))
            : null;

    private async Task<JsonElement?> GetJsonOrNullAsync(string path, CancellationToken ct)
    {
        using var response = await http.GetAsync(path, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Reonic {PathPattern(path)}: HTTP {(int)response.StatusCode}", null, response.StatusCode);
        var root = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
        return root.ValueKind == JsonValueKind.Object ? root : null;
    }

    /// <summary>Pfad für Fehlermeldungen ohne Query.</summary>
    private static string PathPattern(string path) => path.Split('?')[0];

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
