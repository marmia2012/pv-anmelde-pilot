using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Datasheets;
using PvAutopilot.Core.Notifications;
using PvAutopilot.Core.Orders;
using PvAutopilot.Core.Processes;
using PvAutopilot.Core.Processes.Steps;
using PvAutopilot.Core.Registry;
using PvAutopilot.Core.Sources;
using PvAutopilot.Core.Submission;

namespace PvAutopilot.Core;

public static class DependencyInjection
{
    public static IServiceCollection AddAutopilotCore(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        // Ohne Konfiguration kein Instanz-Errichter: der Aggregator meldet dann „Anlagenerrichter“ als fehlend.
        services.AddOptions<ErrichterOptions>().Bind(configuration.GetSection(ErrichterOptions.SectionName));
        services.AddSingleton<ErrichterSignature>();
        services.AddOptions<DocumentContentOptions>()
            .Bind(configuration.GetSection(DocumentContentOptions.SectionName))
            .Validate(o => o.MaxBytes > 0, "Documents:MaxBytes muss größer als 0 sein.")
            .ValidateOnStart();
        services.AddScoped<IDocumentContentResolver, DocumentContentResolver>();
        // Ohne KI-Anbindung (AddOpenAi) liest der Standard-Reader nichts; die Werte bleiben leer.
        services.TryAddScoped<IDatasheetReader, NullDatasheetReader>();
        services.AddScoped<DatasheetValueService>();
        // Ohne Register-Anbindung (AddZerez) ist der ZEREZ-Leser aus; Katalog und KI-Datenblatt gelten dann.
        services.TryAddScoped<IUnitRegister, NullUnitRegister>();
        services.AddScoped<UnitRegisterService>();
        services.AddScoped<AuditLog>();
        services.AddScoped<NabDataCardAggregator>();
        services.AddScoped<SubmissionGate>();
        services.AddScoped<ProcessEngine>();
        services.AddScoped<ProcessTriggerHandler>();
        services.AddScoped<ProcessFailureHandler>();
        services.AddScoped<ProcessWatchdog>();

        // Auftragsübernahme Planungssoftware → CRM, eigener Ablauf außerhalb der State-Machine.
        services.AddOptions<OrderTransferOptions>().Bind(configuration.GetSection(OrderTransferOptions.SectionName));
        services.AddScoped<OrderTransferService>();
        // Angebotslinks an den Deal („Detailplanung fertig“).
        services.AddScoped<OfferLinksService>();

        // Je Zustand genau ein Schritt; ProcessEngine prüft das beim Erzeugen.
        services.AddScoped<IProcessStep, AggregateDataCardStep>();
        services.AddScoped<IProcessStep, ResolveNetzbetreiberStep>();
        foreach (var stage in new[] { SubmissionStages.Netzanmeldung, SubmissionStages.Inbetriebnahme, SubmissionStages.Zaehlerwechsel })
            services.AddScoped<IProcessStep>(sp => ActivatorUtilities.CreateInstance<NetzbetreiberSubmissionStep>(sp, stage));
        services.AddScoped<IProcessStep, AwaitNetzbetreiberResponseStep>();
        services.AddScoped<IProcessStep, AwaitInbetriebnahmeStep>();
        services.AddScoped<IProcessStep, AwaitZaehlerwechselStep>();
        services.AddScoped<IProcessStep, MastrRegistrationStep>();
        services.AddScoped<IProcessStep, CompleteStep>();

        return services;
    }
}
