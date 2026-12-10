using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.Registry;

namespace PvAutopilot.Sources.Zerez;

public static class DependencyInjection
{
    /// <summary>Registriert den ZEREZ-Leser (ersetzt den Standard <see cref="NullUnitRegister"/> des Kerns).</summary>
    public static IServiceCollection AddZerez(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ZerezOptions>()
            .Bind(configuration.GetSection(ZerezOptions.SectionName))
            .Validate(o => o.BaseUrl.IsAbsoluteUri && o.BaseUrl.Scheme == Uri.UriSchemeHttps, "Zerez:BaseUrl muss eine https-URL sein.")
            .Validate(o => o.TimeoutSeconds is > 0 and <= 300, "Zerez:TimeoutSeconds muss zwischen 1 und 300 liegen.")
            .ValidateOnStart();
        services.AddScoped<IUnitRegister, PlaywrightUnitRegister>();
        services.AddHostedService<ZerezStartupCheck>();
        return services;
    }
}

/// <summary>Warnt einmalig beim Start, wenn die Selektoren des ZEREZ-Registers noch nicht aufgenommen sind: Der Leser ist dann nicht aktiv.</summary>
public sealed class ZerezStartupCheck(ILogger<ZerezStartupCheck> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!ZerezSelectors.IsRecorded)
            logger.LogWarning("ZEREZ-Leser nicht aktiv (Selektoren nicht aufgenommen): Werte aus Katalog bzw. KI-Datenblatt");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
