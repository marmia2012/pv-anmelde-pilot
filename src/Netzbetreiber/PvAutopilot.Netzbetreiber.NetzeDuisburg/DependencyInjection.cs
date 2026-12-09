using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
            .ValidateOnStart();
        services.AddSingleton<NetzeDuisburgFormGenerator>();
        services.AddScoped<NetzeDuisburgMailChannel>();
        // IDocumentContentResolver (Upload der Anhänge) registriert der Dokumentabruf (PR B).
        services.AddScoped<INetzeDuisburgPortalSessionFactory, PlaywrightNetzeDuisburgPortalSessionFactory>();
        services.AddScoped<NetzeDuisburgPortalFlow>();
        services.AddScoped<NetzeDuisburgPortalChannel>();
        services.AddScoped<INetzbetreiberAdapter, NetzeDuisburgAdapter>();
        return services;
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
