using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.Orders;
using PvAutopilot.Sources.Reonic.Api;

namespace PvAutopilot.Sources.Reonic;

/// <summary>
/// Liest die Angebotslinks eines Reonic-Projekts (nur GET):
/// <list type="bullet">
/// <item><b>extern</b> (Web-Ansicht für den Kunden): die API hat kein Feld, deshalb aus <see cref="ReonicOptions.OfferWebUrlTemplate"/>
/// mit <c>{tenantId}</c> (Segment nach <c>/public/</c> in <c>customerPortalUrl</c>), <c>{projectId}</c>, <c>{variantId}</c>
/// (<c>primaryOfferVariantId</c>). Vorlage leer oder ein benötigter Wert fehlt → kein externer Link, Warnung.</item>
/// <item><b>intern</b>: <c>GET /links?type=residentialOffer&amp;id={projectId}</c>; 404 → kein interner Link; 401/403 → kein interner Link,
/// <see cref="OfferLinks.InternalLinkDenied"/> (einmal Alarm), der externe Link bleibt.</item>
/// </list>
/// Links erscheinen nie im Log, nur ob sie vorhanden sind.
/// </summary>
public sealed class ReonicOfferLinkSource(
    ReonicApiClient api,
    IOptions<ReonicOptions> options,
    ILogger<ReonicOfferLinkSource> logger) : IOfferLinkSource
{
    public const string TenantIdPlaceholder = "{tenantId}";
    public const string ProjectIdPlaceholder = "{projectId}";
    public const string VariantIdPlaceholder = "{variantId}";

    public async Task<OfferLinks?> GetOfferLinksAsync(string planningProjectId, CancellationToken ct)
    {
        var project = await api.GetProjectAsync(planningProjectId, ct);
        if (project is null)
        {
            logger.LogInformation("Reonic-Projekt {ReonicProjectId} nicht gefunden", planningProjectId);
            return null;
        }

        var dealId = string.IsNullOrWhiteSpace(project.Integrations?.HubspotDealId) ? null : project.Integrations!.HubspotDealId!.Trim();
        var external = ExternalUrl(project);

        // 401/403 (z. B. Scope links:read fehlt): kein interner Link, der externe wird trotzdem geschrieben; der Dienst alarmiert einmal.
        ReonicLink? link = null;
        var denied = false;
        try
        {
            link = await api.GetResidentialOfferLinkAsync(project.Id, ct);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
        {
            denied = true;
            logger.LogWarning("Reonic-Projekt {ReonicProjectId}: interner Angebotslink nicht lesbar (GET /links HTTP {StatusCode})",
                project.Id, (int)ex.StatusCode!.Value);
        }
        var internalUrl = string.IsNullOrWhiteSpace(link?.Url) ? null : link!.Url!.Trim();
        if (internalUrl is null && !denied)
            logger.LogWarning("Reonic-Projekt {ReonicProjectId}: kein interner Angebotslink (GET /links)", project.Id);

        return new OfferLinks(project.Id, dealId, external, internalUrl) { InternalLinkDenied = denied };
    }

    private string? ExternalUrl(ReonicProject project)
    {
        var template = options.Value.OfferWebUrlTemplate?.Trim();
        if (string.IsNullOrEmpty(template))
        {
            logger.LogWarning("Reonic-Projekt {ReonicProjectId}: Reonic:OfferWebUrlTemplate ist leer, kein externer Angebotslink", project.Id);
            return null;
        }

        var tenantId = TenantId(project.CustomerPortalUrl);
        var variantId = string.IsNullOrWhiteSpace(project.PrimaryOfferVariantId) ? null : project.PrimaryOfferVariantId.Trim();
        var url = Build(template, tenantId, project.Id, variantId);
        if (url is null)
            logger.LogWarning("Reonic-Projekt {ReonicProjectId}: externer Angebotslink nicht gebildet (Mandanten-ID vorhanden {HasTenantId}, Variante vorhanden {HasVariantId})",
                project.Id, tenantId is not null, variantId is not null);
        return url;
    }

    /// <summary>
    /// Setzt die Platzhalter ein (URL-kodiert). <c>null</c>, wenn die Vorlage einen Platzhalter enthält, dessen Wert fehlt.
    /// </summary>
    public static string? Build(string template, string? tenantId, string projectId, string? variantId)
    {
        var url = template;
        foreach (var (placeholder, value) in new[] { (TenantIdPlaceholder, tenantId), (ProjectIdPlaceholder, projectId), (VariantIdPlaceholder, variantId) })
        {
            if (!url.Contains(placeholder, StringComparison.Ordinal))
                continue;
            if (string.IsNullOrWhiteSpace(value))
                return null;
            url = url.Replace(placeholder, Uri.EscapeDataString(value.Trim()), StringComparison.Ordinal);
        }
        return url;
    }

    /// <summary>Mandanten-ID aus <c>https://portal.reonic.de/public/&lt;tenantId&gt;/customer-portal/&lt;projectId&gt;</c>; sonst <c>null</c>.</summary>
    public static string? TenantId(string? customerPortalUrl)
    {
        if (string.IsNullOrWhiteSpace(customerPortalUrl) || !Uri.TryCreate(customerPortalUrl.Trim(), UriKind.Absolute, out var uri))
            return null;
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var index = Array.FindIndex(segments, s => string.Equals(s, "public", StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < segments.Length ? Uri.UnescapeDataString(segments[index + 1]) : null;
    }
}
