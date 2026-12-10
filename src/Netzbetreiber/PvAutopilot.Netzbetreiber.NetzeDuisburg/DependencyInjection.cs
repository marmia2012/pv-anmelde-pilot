using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Netzbetreiber.NetzeDuisburg.Channels;
using PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms;
using PvAutopilot.Core.Netzbetreiber;

namespace PvAutopilot.Netzbetreiber.NetzeDuisburg;

public static class DependencyInjection
{
    public static IServiceCollection AddNetzeDuisburg(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<NetzeDuisburgOptions>()
            .Bind(configuration.GetSection(NetzeDuisburgOptions.SectionName))
            .Validate(o => PortalCredentialsPresent(o, NetzeDuisburgSelectors.CanRehearse),
                "Netzbetreiber:NetzeDuisburg:PortalUser und :PortalPassword sind Pflicht, wenn der Kanal Portal ist "
                + "(Umgebungsvariablen Netzbetreiber__NetzeDuisburg__PortalUser/__PortalPassword).")
            .Validate(o => o.MantelbogenWallboxKw > 0,
                "Netzbetreiber:NetzeDuisburg:MantelbogenWallboxKw muss größer als 0 sein.")
            .ValidateOnStart();
        services.AddSingleton<NetzeDuisburgFormGenerator>();
        services.AddHostedService<SignatureStartupCheck>();
        services.AddScoped<NetzeDuisburgMailChannel>();
        // IDocumentContentResolver (Upload der Anhänge) registriert der Dokumentabruf (PR B).
        services.AddScoped<INetzeDuisburgPortalSessionFactory, PlaywrightNetzeDuisburgPortalSessionFactory>();
        services.AddScoped<NetzeDuisburgPortalFlow>();
        services.AddScoped<NetzeDuisburgPortalChannel>();
        services.AddScoped<INetzbetreiberAdapter, NetzeDuisburgAdapter>();
        return services;
    }

    /// <summary>Warnt beim Start, wenn kein (gültiges) Unterschriftsbild des Errichters konfiguriert ist: Die Felder bleiben dann leer.</summary>
    private sealed class SignatureStartupCheck(ErrichterSignature signature, ILogger<SignatureStartupCheck> logger) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            if (!signature.IsConfigured)
                logger.LogWarning(
                    "Kein Unterschriftsbild des Errichters konfiguriert (Errichter__UnterschriftBildPfad/__UnterschriftBildBase64): "
                    + "Die Unterschriftsfelder von Errichter/Installateur/Fachplaner bleiben leer.");
            else if (signature.Image is null)
                logger.LogWarning("Unterschriftsbild des Errichters ist nicht lesbar oder kein PNG/JPEG: Die Unterschriftsfelder bleiben leer.");
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>
    /// Zugangsdaten sind nur Pflicht, wenn der Portal-Kanal gewählt und die Klickstrecke (mindestens bis zum Probelauf) aufgenommen ist
    /// (<see cref="NetzeDuisburgSelectors.CanRehearse"/>): Schon der DryRun-Probelauf meldet sich im Portal an.
    /// </summary>
    internal static bool PortalCredentialsPresent(NetzeDuisburgOptions options, bool clickPathRecorded) =>
        options.Channel != NetzeDuisburgChannelKind.Portal
        || !clickPathRecorded
        || (!string.IsNullOrWhiteSpace(options.PortalUser) && !string.IsNullOrWhiteSpace(options.PortalPassword));
}
