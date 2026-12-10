using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.Http;
using PvAutopilot.Core.Orders;
using PvAutopilot.Core.Sources;
using PvAutopilot.Sources.Reonic.Api;
using PvAutopilot.Sources.Reonic.Mapping;
using PvAutopilot.Sources.Reonic.Schaltplan;
using PvAutopilot.Sources.Reonic.Webhooks;

namespace PvAutopilot.Sources.Reonic;

public static class DependencyInjection
{
    public static IServiceCollection AddReonic(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ReonicOptions>()
            .Bind(configuration.GetSection(ReonicOptions.SectionName))
            .Validate(o => !string.IsNullOrWhiteSpace(o.ApiKey), "Reonic:ApiKey fehlt (Umgebungsvariable Reonic__ApiKey).")
            .Validate(o => o.BaseUrl.AbsoluteUri.EndsWith('/'), "Reonic:BaseUrl muss mit / enden, sonst fällt /v3 aus relativen Pfaden.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.ChecklistTemplateId), "Reonic:ChecklistTemplateId fehlt (ID der Checklisten-Vorlage „Beratung“, instance.json).")
            .Validate(o => ZerezIdExtractor.IsValidPattern(o.ZerezId.Pattern), "Reonic:ZerezId:Pattern ist kein gültiger regulärer Ausdruck.")
            .Validate(o => Enum.IsDefined(o.ZerezId.Field), "Reonic:ZerezId:Field muss articleNumber, gtin, description oder technicalInfo sein.")
            .Validate(o => o.AuftragErhalten.IsConsistent,
                "Reonic:AuftragErhalten braucht BoardId und ColumnId (beide aus GET /kanbanBoards) oder keinen von beiden.")
            .Validate(o => o.AuftragErhalten.HasKnownStage,
                "Reonic:AuftragErhalten:Stage muss die Phase des Boards sein (request, offer, installation oder finished, aus GET /kanbanBoards).")
            .Validate(o => string.IsNullOrWhiteSpace(o.DetailplanungFertigColumnId)
                    || !string.Equals(o.DetailplanungFertigColumnId.Trim(), o.AuftragErhalten.ColumnId.Trim(), StringComparison.OrdinalIgnoreCase),
                "Reonic:DetailplanungFertigColumnId darf nicht die Spalte Reonic:AuftragErhalten:ColumnId sein: "
                + "das eigene Verschieben nach „Auftrag erhalten“ würde sonst die Angebotslinks auslösen.")
            .Validate(o => string.IsNullOrWhiteSpace(o.OfferWebUrlTemplate)
                    || o.OfferWebUrlTemplate.Trim().StartsWith("https://", StringComparison.OrdinalIgnoreCase),
                "Reonic:OfferWebUrlTemplate muss mit https:// beginnen (oder leer sein).")
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<ReonicOptions>, SchaltplanExportOptionsValidator>();

        services.AddTransient<ExponentialBackoffHandler>(_ => new ExponentialBackoffHandler());
        services.AddTransient<CacheBypassHandler>();
        services.AddHttpClient<ReonicApiClient>((sp, http) =>
            {
                var options = sp.GetRequiredService<IOptions<ReonicOptions>>().Value;
                http.BaseAddress = options.BaseUrl;
                http.DefaultRequestHeaders.Add("X-Authorization", options.ApiKey);
                // Das Timeout umfasst die Wartezeiten des Backoff-Handlers.
                http.Timeout = ExponentialBackoffHandler.MaxTotalDelay + TimeSpan.FromMinutes(1);
            })
            .AddHttpMessageHandler<CacheBypassHandler>()
            .AddHttpMessageHandler<ExponentialBackoffHandler>();
        services.AddScoped<IPlanningDataSource, ReonicPlanningDataSource>();

        // Signierte Datei-URLs (signedPdfUrl): eigener Client ohne X-Authorization und ohne Basis-URL –
        // der API-Key darf nicht an fremde Hosts gehen.
        services.AddHttpClient<ReonicFileDownloader>(ReonicFileDownloader.HttpClientName, http =>
        {
            http.Timeout = TimeSpan.FromMinutes(2);
            http.MaxResponseContentBufferSize = ReonicFileDownloader.MaxBytes;
        });
        services.AddScoped<ISignedOrderSource, ReonicSignedOrderSource>();
        services.AddScoped<IDocumentContentSource, ReonicDocumentContentSource>();
        // Ablauf Sales → Projekt: Angebotslinks lesen, Projekt nach „Auftrag erhalten“ verschieben (nur mit Reonic:WriteEnabled).
        services.AddScoped<IOfferLinkSource, ReonicOfferLinkSource>();
        services.AddScoped<IPlanningProjectBoard, ReonicProjectBoard>();

        // Schaltplan aus dem Export der Baustellendokumentation (POST nur mit Reonic:WriteEnabled; Ledger: ICrmWriteLedger aus Infrastructure).
        services.AddScoped<SchaltplanExporter>();
        services.AddScoped<IDocumentContentSource, ReonicSchaltplanContentSource>();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ReonicWebhookValidator>();
        return services;
    }
}

/// <summary>
/// Setzt <c>Reonic-Cache-Control: no-cache</c> für veränderliche Daten (Projekt, Variante, Checkliste).
/// Komponentenversionen sind unveränderlich und dürfen aus dem Reonic-Cache kommen; das schont das kleinere
/// „uncached“-Rate-Limit.
/// </summary>
public sealed class CacheBypassHandler(IOptions<ReonicOptions> options) : DelegatingHandler
{
    /// <summary>Request-Option: immer ohne Cache, auch mit <see cref="ReonicOptions.BypassCache"/> = <c>false</c> (Lesen vor dem Schreiben).</summary>
    public static readonly HttpRequestOptionsKey<bool> ForceNoCache = new("PvAutopilot.Reonic.ForceNoCache");

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri?.AbsolutePath ?? string.Empty;
        // /files/ immer frisch: GET /files/{id} antwortet 404, bis ein Export fertig ist; eine gecachte 404 (1 h) würde die
        // Retries ins Leere laufen lassen.
        var forced = request.Options.TryGetValue(ForceNoCache, out var force) && force;
        if (forced || ((options.Value.BypassCache || path.Contains("/files/", StringComparison.Ordinal))
            && !path.Contains("/components/", StringComparison.Ordinal)))
            request.Headers.TryAddWithoutValidation("Reonic-Cache-Control", "no-cache");
        return base.SendAsync(request, ct);
    }
}
