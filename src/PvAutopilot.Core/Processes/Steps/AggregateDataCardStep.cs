using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Datasheets;
using PvAutopilot.Core.Notifications;
using PvAutopilot.Core.Submission;

namespace PvAutopilot.Core.Processes.Steps;

public sealed class AggregateDataCardStep(
    NabDataCardAggregator aggregator, IDocumentArchive archive, TimeProvider time, AuditLog? audit = null) : IProcessStep
{
    /// <summary>
    /// JSON der abgelegten Datenkarte. <see cref="DocumentRef.Reference"/> (signierte URLs, Datei-IDs) wird weggelassen:
    /// eine Datei im CRM soll keine wiederverwendbaren Zugriffslinks enthalten; Art, Quelle und Dateiname reichen. Ebenso
    /// <see cref="Person.Steuernummer"/> und <see cref="Person.Geburtsdatum"/> (nur für die MaStR-Klickstrecke, gehören nicht in
    /// eine Datei, die im CRM für viele lesbar liegt).
    /// Die Prozess-DB speichert die Datenkarte vollständig (eigene Serialisierung im DbContext).
    /// </summary>
    private static readonly JsonSerializerOptions DataCardJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { OmitDocumentReference, OmitTaxIdAndBirthDate } },
    };

    public bool CanHandle(ProcessState state) => state == ProcessState.Created;

    public async Task<StepResult> ExecuteAsync(AnmeldeProcess process, CancellationToken ct)
    {
        var result = await aggregator.AggregateAsync(process.CrmProjectId, ct);
        if (!result.IsComplete)
        {
            return StepResult.HumanAction(
                // Revision im Schlüssel: bei einer Neueinreichung nach Rückfrage entsteht ein neuer Task.
                $"datacard-missing:{process.Id:N}:r{process.Revision}",
                "Anmeldung: Daten unvollständig",
                "Bitte ergänzen und den Vorgang erneut anstoßen: " + string.Join(", ", result.MissingFields));
        }

        process.AttachDataCard(result.Card!, time.GetUtcNow());
        // Konzept: Datenkarte in der Prozess-DB und im CRM. Stabiler Ablage-Schlüssel je Vorgang und Revision: ein
        // Wiederholungslauf legt keine zweite Datei ab, auch wenn sich der Inhalt inzwischen geändert hat.
        await archive.StoreAsync(process.CrmProjectId, [DataCardDocument(process.Id, process.Revision, result.Card!)], ct);
        await RecordDatasheetValuesAsync(process, result.Card!, ct);
        // Hinweise halten den Vorgang nicht auf (optionale Datenblattwerte); sie stehen im Audit-Log (Serilog, HubSpot-Notiz).
        if (audit is not null && result.Warnings.Count > 0)
            await audit.RecordAsync(process, new AuditEvent("datacard-warning",
                "Datenkarte mit Hinweisen, bitte prüfen: " + string.Join("; ", result.Warnings), AuditLevel.Info), ct);
        process.TransitionTo(ProcessState.DataCardAggregated, time.GetUtcNow());
        return StepResult.Continue;
    }

    /// <summary>
    /// Audit-Eintrag, wenn Datenblattwerte per KI gelesen wurden: nennt die Produkte (Hersteller und Modell sind keine personenbezogenen
    /// Daten), damit sie im Review geprüft werden. Ohne KI-Werte kein Eintrag.
    /// </summary>
    private async Task RecordDatasheetValuesAsync(AnmeldeProcess process, NabDataCard card, CancellationToken ct)
    {
        if (audit is null)
            return;

        var products = card.Wechselrichter.Where(w => w.WerteHerkunft == DatasheetOrigin.Ki).Select(w => $"{w.Hersteller} {w.Modell}")
            .Concat(card.Speicher is { WerteHerkunft: DatasheetOrigin.Ki } s ? [$"{s.Hersteller} {s.Modell}"] : [])
            .Distinct()
            .ToList();
        if (products.Count > 0)
            await audit.RecordAsync(process, new AuditEvent("datasheet-values",
                "Datenblattwerte per KI gelesen, bitte prüfen: " + string.Join("; ", products), AuditLevel.Info), ct);
    }

    /// <summary>Die Datenkarte als JSON-Dokument, je Revision ein eigener Dateiname und Ablage-Schlüssel.</summary>
    public static GeneratedDocument DataCardDocument(Guid processId, int revision, NabDataCard card) =>
        new($"nab-datenkarte-r{revision}.json", "application/json", JsonSerializer.SerializeToUtf8Bytes(card, DataCardJson),
            ArchiveKey: $"datacard:{processId:N}:r{revision}");

    private static void OmitDocumentReference(JsonTypeInfo info)
    {
        if (info.Type != typeof(DocumentRef))
            return;
        foreach (var property in info.Properties)
        {
            if (property.AttributeProvider is System.Reflection.PropertyInfo { Name: nameof(DocumentRef.Reference) })
                property.ShouldSerialize = static (_, _) => false;
        }
    }

    private static void OmitTaxIdAndBirthDate(JsonTypeInfo info)
    {
        if (info.Type != typeof(Person))
            return;
        foreach (var property in info.Properties)
        {
            if (property.AttributeProvider is System.Reflection.PropertyInfo { Name: nameof(Person.Steuernummer) or nameof(Person.Geburtsdatum) })
                property.ShouldSerialize = static (_, _) => false;
        }
    }
}
