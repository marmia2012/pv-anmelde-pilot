using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net.Http.Headers;
using PvAutopilot.Core.Datasheets;

namespace PvAutopilot.Ai.OpenAi;

public static class DependencyInjection
{
    public static IServiceCollection AddOpenAi(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<OpenAiOptions>()
            .Bind(configuration.GetSection(OpenAiOptions.SectionName))
            .Validate(o => !o.IsEnabled || !string.IsNullOrWhiteSpace(o.Model),
                "OpenAI:Model fehlt (Pflicht, sobald OpenAI:ApiKey gesetzt ist; Umgebungsvariable OpenAI__Model).")
            .Validate(o => o.TimeoutSeconds is > 0 and <= 600, "OpenAI:TimeoutSeconds muss zwischen 1 und 600 liegen.")
            .ValidateOnStart();
        services.AddHostedService<OpenAiStartupCheck>();

        services.AddHttpClient<IDatasheetReader, OpenAiDatasheetReader>((sp, http) =>
        {
            var options = sp.GetRequiredService<IOptions<OpenAiOptions>>().Value;
            http.BaseAddress = new Uri("https://api.openai.com/v1/");
            http.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
            if (options.IsEnabled)
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);
        });
        return services;
    }
}

/// <summary>Warnt einmalig beim Start, wenn das KI-Auslesen ohne API-Key deaktiviert ist.</summary>
public sealed class OpenAiStartupCheck(IOptions<OpenAiOptions> options, ILogger<OpenAiStartupCheck> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.IsEnabled)
            logger.LogWarning("OpenAI:ApiKey ist leer: das KI-Auslesen der Datenblätter ist deaktiviert, die Datenblattfelder bleiben leer");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
