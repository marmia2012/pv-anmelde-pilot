using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.Http;
using PvAutopilot.Core.Sources;

namespace PvAutopilot.Sources.SharePoint;

public static class DependencyInjection
{
    public static IServiceCollection AddSharePoint(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<GraphOptions>().Bind(configuration.GetSection(GraphOptions.SectionName));
        services.AddOptions<SharePointOptions>()
            .Bind(configuration.GetSection(SharePointOptions.SectionName))
            .Validate(o =>
            {
                try { o.CompilePatterns(); return true; }
                catch (ArgumentException) { return false; }
            }, "SharePoint:DocumentPatterns enthält eine unbekannte Dokumentart oder einen ungültigen regulären Ausdruck.")
            .ValidateOnStart();
        services.AddHostedService<SharePointStartupCheck>();

        services.AddSingleton<GraphTokenProvider>();
        services.AddTransient<GraphAuthHandler>();
        services.TryAddTransient<ExponentialBackoffHandler>(_ => new ExponentialBackoffHandler());
        services.AddHttpClient(GraphTokenProvider.HttpClientName, http => http.Timeout = TimeSpan.FromSeconds(30));

        services.AddHttpClient<IProductDocumentSource, SharePointProductDocumentSource>(ConfigureGraph)
            .AddHttpMessageHandler<ExponentialBackoffHandler>()
            .AddHttpMessageHandler<GraphAuthHandler>();
        services.AddHttpClient<SharePointDocumentContentSource>(ConfigureGraph)
            .AddHttpMessageHandler<ExponentialBackoffHandler>()
            .AddHttpMessageHandler<GraphAuthHandler>();
        services.AddScoped<IDocumentContentSource>(sp => sp.GetRequiredService<SharePointDocumentContentSource>());
        return services;
    }

    private static void ConfigureGraph(HttpClient http)
    {
        http.BaseAddress = new Uri("https://graph.microsoft.com/v1.0/");
        // Das Timeout umfasst die Wartezeiten des Backoff-Handlers.
        http.Timeout = ExponentialBackoffHandler.MaxTotalDelay + TimeSpan.FromMinutes(1);
    }
}

/// <summary>Warnt einmalig beim Start, wenn SharePoint nicht (vollständig) konfiguriert ist: dann gibt es keine Produktunterlagen aus SharePoint.</summary>
public sealed class SharePointStartupCheck(
    IOptions<SharePointOptions> sharePoint, IOptions<GraphOptions> graph, ILogger<SharePointStartupCheck> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!sharePoint.Value.IsSharePointConfigured)
            logger.LogWarning("SharePoint ist nicht konfiguriert (SharePoint:DriveId leer): keine Produktunterlagen aus SharePoint");
        else if (!graph.Value.IsConfigured)
            logger.LogWarning("SharePoint ist konfiguriert, aber Graph:TenantId, Graph:ClientId oder Graph:ClientSecret fehlt: Abrufe schlagen fehl");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
