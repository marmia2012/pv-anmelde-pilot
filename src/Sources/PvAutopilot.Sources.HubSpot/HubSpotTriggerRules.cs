using System.Globalization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.Processes;

namespace PvAutopilot.Sources.HubSpot;

/// <summary>Prüft <see cref="HubSpotOptions.TriggerRules"/> beim Start.</summary>
public sealed class HubSpotOptionsValidator : IValidateOptions<HubSpotOptions>
{
    public ValidateOptionsResult Validate(string? name, HubSpotOptions options)
    {
        var errors = Errors(options);
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    public static IReadOnlyList<string> Errors(HubSpotOptions options)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(options.ObjectTypeId))
            errors.Add("HubSpot:ObjectTypeId darf nicht leer sein (Deal: 0-3).");
        if (string.IsNullOrWhiteSpace(options.TimeZone) || !TimeZoneInfo.TryFindSystemTimeZoneById(options.TimeZone.Trim(), out _))
            errors.Add("HubSpot:TimeZone muss eine gültige IANA-Zeitzone sein (Default Europe/Berlin).");
        if (!Enum.IsDefined(options.AuditLevel))
            errors.Add("HubSpot:AuditLevel muss Verbose, Info oder Error sein.");
        if (string.IsNullOrWhiteSpace(options.NotePrefix))
            errors.Add("HubSpot:NotePrefix darf nicht leer sein (Default PV-Pilot); das Präfix macht die Notizen des Autopiloten filterbar.");
        if (string.IsNullOrWhiteSpace(options.VollmachtFileNamePattern))
            errors.Add("HubSpot:VollmachtFileNamePattern darf nicht leer sein, sonst gälte jedes PDF als EVU-Vollmacht.");
        if (!options.TriggerRules.Any(r => r.Kind == ProcessTriggerKind.Start && !string.IsNullOrWhiteSpace(r.PropertyName)))
            errors.Add("HubSpot:TriggerRules braucht mindestens eine Regel mit Kind=Start und PropertyName.");

        for (var i = 0; i < options.TriggerRules.Count; i++)
        {
            var rule = options.TriggerRules[i];
            if (rule.Kind == ProcessTriggerKind.ReviewApproved && rule.Submission is null)
                errors.Add($"HubSpot:TriggerRules:{i}: ReviewApproved braucht Submission (Stufe).");
            if (rule.Kind == ProcessTriggerKind.RueckfrageResolved && rule.Resolution is null)
                errors.Add($"HubSpot:TriggerRules:{i}: RueckfrageResolved braucht Resolution.");
            // Nur leere Werte: die Regel sähe aktiv aus, löste aber nie aus (leere Werte zählen nicht, ein Teilwert passt nie).
            if (!string.IsNullOrWhiteSpace(rule.PropertyName) && HasOnlyBlankValues(rule))
                errors.Add($"HubSpot:TriggerRules:{i} ({rule.Kind}): Values enthält nur leere Werte; "
                    + "auslösende Werte eintragen oder Values ganz weglassen (= jeder Wert, nicht für Start/Cancelled).");
        }

        // Schlüssel sind case-insensitiv; zwei Einträge, die sich nur in der Schreibweise unterscheiden, sind eine Doppelung.
        foreach (var (name, map) in new[] { ("Properties", options.Properties), ("ContactProperties", options.ContactProperties), ("DealProperties", options.DealProperties) })
        {
            foreach (var group in map.Keys.GroupBy(k => k, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                errors.Add($"HubSpot:{name}: Schlüssel doppelt (nur Groß-/Kleinschreibung verschieden): {string.Join(", ", group)}.");
        }

        foreach (var (key, value) in options.ContactProperties)
        {
            if (!HubSpotPropertyKeys.ContactKeys.Contains(key, StringComparer.OrdinalIgnoreCase))
                errors.Add($"HubSpot:ContactProperties:{key}: Schlüssel unbekannt oder nicht für den Kontakt erlaubt "
                    + $"(erlaubt: {string.Join(", ", HubSpotPropertyKeys.ContactKeys)}).");
            else if (!string.IsNullOrWhiteSpace(value) && options.PropertyName(key) is not null)
                errors.Add($"HubSpot:ContactProperties:{key} ist auch in HubSpot:Properties gesetzt; "
                    + "ein Schlüssel steht entweder am Deal oder am Kontakt.");
        }

        // DealProperties: nur für ein Arbeitsobjekt, das kein Deal ist; ein Schlüssel steht in genau einer der drei Maps.
        var configuredDealKeys = options.DealProperties.Where(e => !string.IsNullOrWhiteSpace(e.Value)).Select(e => e.Key).ToList();
        if (options.ObjectIsDeal && configuredDealKeys.Count > 0)
            errors.Add($"HubSpot:DealProperties ist gesetzt ({string.Join(", ", configuredDealKeys)}), aber HubSpot:ObjectTypeId ist der Deal ({options.ObjectTypeId}); "
                + "die Werte gehören dann nach HubSpot:Properties. DealProperties nur für ein anderes Arbeitsobjekt (z. B. Projekt) verwenden.");
        foreach (var (key, value) in options.DealProperties)
        {
            if (!HubSpotPropertyKeys.DealKeys.Contains(key, StringComparer.OrdinalIgnoreCase))
                errors.Add($"HubSpot:DealProperties:{key}: Schlüssel unbekannt oder nicht am Deal erlaubt "
                    + $"(erlaubt: {string.Join(", ", HubSpotPropertyKeys.DealKeys)}).");
            else if (!string.IsNullOrWhiteSpace(value))
            {
                if (options.PropertyName(key) is not null)
                    errors.Add($"HubSpot:DealProperties:{key} ist auch in HubSpot:Properties gesetzt; "
                        + "ein Schlüssel steht nur an einer Stelle (Objekt, Kontakt oder Deal).");
                if (options.ContactPropertyName(key) is not null)
                    errors.Add($"HubSpot:DealProperties:{key} ist auch in HubSpot:ContactProperties gesetzt; "
                        + "ein Schlüssel steht nur an einer Stelle (Objekt, Kontakt oder Deal).");
            }
        }

        if (options.PropertyName(HubSpotPropertyKeys.NabStatus) is not null
            && (string.IsNullOrWhiteSpace(options.NabStatusValues.Complete) || string.IsNullOrWhiteSpace(options.NabStatusValues.Incomplete)))
            errors.Add("HubSpot:Properties:NabStatus ist gesetzt; dann braucht HubSpot:NabStatusValues die Optionswerte Complete und Incomplete.");
        if (!string.IsNullOrWhiteSpace(options.NabStatusValues.Complete)
            && string.Equals(options.NabStatusValues.Complete.Trim(), options.NabStatusValues.Incomplete?.Trim(), StringComparison.OrdinalIgnoreCase))
            errors.Add("HubSpot:NabStatusValues: Complete und Incomplete dürfen nicht gleich sein, sonst ist der Status der NAB-Karte nicht unterscheidbar.");

        errors.AddRange(OrderReceivedErrors(options));
        errors.AddRange(StatusPropertyErrors(options));
        errors.AddRange(EchoErrors(options));
        return errors;
    }

    /// <summary>
    /// „Auftrag erhalten“: Ziel-Stage nur mit erlaubten Ausgangs-Stages (sonst wäre „nie zurückschieben“ nicht prüfbar) und
    /// umgekehrt. Echo-Regel: die Ziel-Stage darf keine aktive Trigger-Regel auf <c>dealstage</c> auslösen.
    /// </summary>
    private static IEnumerable<string> OrderReceivedErrors(HubSpotOptions options)
    {
        var target = options.OrderReceivedDealStage?.Trim();
        var hasFrom = options.OrderReceivedFromStages.Any(s => !string.IsNullOrWhiteSpace(s));
        if (string.IsNullOrEmpty(target))
        {
            if (hasFrom)
                yield return "HubSpot:OrderReceivedFromStages ist gesetzt, aber HubSpot:OrderReceivedDealStage ist leer; beide oder keines setzen.";
            yield break;
        }
        if (!hasFrom)
            yield return "HubSpot:OrderReceivedDealStage ist gesetzt; dann braucht HubSpot:OrderReceivedFromStages mindestens eine Stage-ID, "
                + "aus der der Deal verschoben werden darf (sonst ließe sich ein Zurückschieben nicht ausschließen).";

        // Trigger-Regeln gelten für das Arbeitsobjekt; nur wenn das der Deal ist, meldet der Webhook die eigene Stage-Änderung zurück.
        foreach (var (rule, index) in options.TriggerRules.Select((r, i) => (r, i)))
        {
            if (options.ObjectIsDeal && rule.IsActive && SameProperty(rule.PropertyName, HubSpotOrderSink.DealStageProperty)
                && (rule.Values.Count == 0 || HubSpotTriggerEvaluator.ValueMatches(rule.Values, target)))
                yield return $"HubSpot:OrderReceivedDealStage {target} löst HubSpot:TriggerRules:{index} ({rule.Kind}) auf {HubSpotOrderSink.DealStageProperty} aus "
                    + "(Echo-Regel): der Autopilot würde sich selbst auslösen. Andere Stage oder andere Regel wählen.";
        }
    }

    /// <summary>Property-Namen sind in HubSpot klein geschrieben; verglichen wird getrimmt und ohne Groß-/Kleinschreibung.</summary>
    private static bool SameProperty(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && string.Equals(a.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Schlüssel aus <see cref="HubSpotOptions.Properties"/>, die der <see cref="HubSpotStatusSink"/> schreibt.</summary>
    private static readonly string[] StatusSinkKeys =
    [
        HubSpotPropertyKeys.Status, HubSpotPropertyKeys.Fehlertext, HubSpotPropertyKeys.Netzbetreiber,
        HubSpotPropertyKeys.MastrNummerAnlage, HubSpotPropertyKeys.MastrNummerSpeicher,
    ];

    private static IEnumerable<string> StatusPropertyErrors(HubSpotOptions options)
    {
        var stateNames = Enum.GetNames<ProcessState>();
        for (var i = 0; i < options.StatusProperties.Count; i++)
        {
            var entry = options.StatusProperties[i];
            var label = $"HubSpot:StatusProperties:{i}";

            // Auch ein inaktiver Eintrag (leerer PropertyName) wird geprüft: ein Tippfehler im Zustand fiele sonst erst beim Aktivieren auf.
            foreach (var key in entry.Values.Keys.Where(k => !stateNames.Contains(k.Trim(), StringComparer.OrdinalIgnoreCase)))
                yield return $"{label}:Values: unbekannter Zustand „{key}“ (erlaubt: {string.Join(", ", stateNames)}).";
            foreach (var group in entry.Values.Keys.GroupBy(k => k.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                yield return $"{label}:Values: Zustand doppelt (nur Groß-/Kleinschreibung verschieden): {string.Join(", ", group)}.";

            if (!entry.IsActive)
                continue;

            if (options.StatusProperties.Take(i).Any(earlier => SameProperty(earlier.PropertyName, entry.PropertyName)))
                yield return $"{label}: Property {entry.PropertyName.Trim()} ist schon in einem früheren Eintrag von HubSpot:StatusProperties gesetzt; je Property ein Eintrag.";

            foreach (var key in StatusSinkKeys.Where(k => SameProperty(options.PropertyName(k), entry.PropertyName)))
                yield return $"{label}: Property {entry.PropertyName.Trim()} ist auch HubSpot:Properties:{key}; "
                    + "der Status-Spiegel würde sie im selben PATCH zweimal setzen. Eine eigene Property verwenden.";
        }
    }

    private static bool HasOnlyBlankValues(HubSpotTriggerRule rule) =>
        rule.Values.Count > 0 && rule.Values.All(string.IsNullOrWhiteSpace);

    /// <summary>
    /// Properties aus <see cref="HubSpotOptions.Properties"/> mit frei geschriebenem Inhalt (Fehlertext, Netzbetreiber-Code,
    /// MaStR-Nummern): jede Trigger-Regel darauf ist eine Echo-Schleife, unabhängig von ihren Values.
    /// </summary>
    private static readonly string[] FreeTextStatusSinkKeys =
    [
        HubSpotPropertyKeys.Fehlertext, HubSpotPropertyKeys.Netzbetreiber,
        HubSpotPropertyKeys.MastrNummerAnlage, HubSpotPropertyKeys.MastrNummerSpeicher,
    ];

    /// <summary>
    /// Properties, die die Auftragsübernahme (<see cref="HubSpotOrderSink"/>) immer am Deal (<c>0-3</c>) schreibt – auch die
    /// Reonic-Projekt-ID („Auftrag erhalten“) und die Angebotslinks (<c>ReonicAngebot*</c>). Nur ein Echo,
    /// wenn das Arbeitsobjekt selbst der Deal ist (dann hören die Trigger-Regeln auf Deal-Properties).
    /// </summary>
    private static readonly string[] OrderSinkKeys =
    [
        HubSpotPropertyKeys.AuftragUnterschriftsdatum, HubSpotPropertyKeys.AuftragKwp, HubSpotPropertyKeys.AuftragModule,
        HubSpotPropertyKeys.AuftragWechselrichter, HubSpotPropertyKeys.AuftragWrLeistungKw, HubSpotPropertyKeys.AuftragSpeicherVorhanden,
        HubSpotPropertyKeys.AuftragSpeicher, HubSpotPropertyKeys.AuftragSpeicherKwh, HubSpotPropertyKeys.AuftragWallboxVorhanden,
        HubSpotPropertyKeys.AuftragWallbox, HubSpotPropertyKeys.AuftragWallboxKw,
        HubSpotPropertyKeys.NabDatenkarte, HubSpotPropertyKeys.NabStatus, HubSpotPropertyKeys.NabFehlendeDaten,
        HubSpotPropertyKeys.NabZuletztAktualisiert,
        HubSpotPropertyKeys.ReonicProjectId, HubSpotPropertyKeys.ReonicAngebotExtern, HubSpotPropertyKeys.ReonicAngebotIntern,
    ];

    /// <summary>
    /// Echo-Regel: Was der Autopilot selbst schreibt, darf keine Trigger-Regel auf derselben Property auslösen – sonst meldet HubSpot
    /// die eigene Änderung per Webhook zurück und der Autopilot löst sich selbst aus. Geschrieben werden die Optionswerte aus
    /// <see cref="HubSpotOptions.StatusProperties"/> und in <c>Properties:Status</c> jeder Zustandsname (Vergleich je Wert), dazu
    /// freier Inhalt in <c>Properties:Fehlertext</c>, <c>:Netzbetreiber</c>, <c>:MastrNummerAnlage</c>, <c>:MastrNummerSpeicher</c> und –
    /// nur bei <c>ObjectTypeId</c> <c>0-3</c> – die <c>Auftrag*</c>/<c>Nab*</c>-Properties der Auftragsübernahme, <c>ReonicProjectId</c> und
    /// <c>ReonicAngebot*</c>: jede aktive Regel
    /// darauf ist ein Konflikt. Eine aktive Regel ohne Values (auch eine Datumsregel) löst bei jedem Wert aus und kollidiert deshalb mit
    /// jeder geschriebenen Property. Regeln mit nur leeren Values meldet die eigene Prüfung (kein Echo).
    /// Vergleich wie im Webhook (<see cref="HubSpotTriggerEvaluator.ValueMatches"/>: getrimmt, ohne Groß-/Kleinschreibung, Teilwerte bei „a;b“).
    /// </summary>
    private static IEnumerable<string> EchoErrors(HubSpotOptions options)
    {
        var freeText = FreeTextStatusSinkKeys.Select(k => (Key: k, Property: options.PropertyName(k)))
            .Concat(options.ObjectIsDeal ? OrderSinkKeys.Select(k => (Key: k, Property: options.PropertyName(k))) : [])
            .Where(p => p.Property is not null)
            .ToList();
        for (var r = 0; r < options.TriggerRules.Count; r++)
        {
            var rule = options.TriggerRules[r];
            if (!rule.IsActive || HasOnlyBlankValues(rule))
                continue;
            foreach (var (key, property) in freeText.Where(p => SameProperty(p.Property, rule.PropertyName)))
                yield return $"HubSpot:TriggerRules:{r} ({rule.Kind}) liegt auf der Property {property}, in die der Autopilot selbst "
                    + $"schreibt (HubSpot:Properties:{key}); das wäre eine Echo-Schleife. Eigene Property für den Trigger verwenden.";
        }

        var written = new List<(string Source, string Property, List<string> Values)>();
        if (options.PropertyName(HubSpotPropertyKeys.Status) is { } statusProperty)
            written.Add(("HubSpot:Properties:Status", statusProperty, Enum.GetNames<ProcessState>().ToList()));
        for (var i = 0; i < options.StatusProperties.Count; i++)
        {
            var entry = options.StatusProperties[i];
            if (entry.IsActive)
                written.Add(($"HubSpot:StatusProperties:{i}", entry.PropertyName.Trim(), entry.WrittenValues.ToList()));
        }

        for (var r = 0; r < options.TriggerRules.Count; r++)
        {
            var rule = options.TriggerRules[r];
            if (!rule.IsActive || HasOnlyBlankValues(rule))
                continue;
            var ruleValues = rule.Values.Where(v => !string.IsNullOrWhiteSpace(v)).ToList();

            foreach (var (source, property, values) in written.Where(w => SameProperty(w.Property, rule.PropertyName) && w.Values.Count > 0))
            {
                if (ruleValues.Count == 0)
                {
                    yield return $"HubSpot:TriggerRules:{r} ({rule.Kind}) löst bei jedem Wert der Property {property} aus, "
                        + $"in die der Autopilot schreibt ({source}); das wäre eine Echo-Schleife. Eigene Property für den Trigger verwenden.";
                    continue;
                }

                foreach (var value in values.Where(v => HubSpotTriggerEvaluator.ValueMatches(ruleValues, v)))
                    yield return $"HubSpot:TriggerRules:{r} ({rule.Kind}) löst bei Wert „{value}“ der Property {property} aus, "
                        + $"den der Autopilot selbst schreibt ({source}); das wäre eine Echo-Schleife. Wert oder Property trennen.";
            }
        }
    }

    /// <summary>Deal-Stage-Property (nur am Deal vorhanden).</summary>
    public const string DealStageProperty = "dealstage";

    /// <summary>Pipeline-Stage-Property der übrigen Pipeline-Objekte (Projekt, Ticket, Custom Objects).</summary>
    public const string PipelineStageProperty = "hs_pipeline_stage";

    /// <summary>
    /// Grobe Prüfung, ob eine Trigger-Property zum Objekttyp passt (Umschalten Deal → Projekt): <c>dealstage</c> gibt es nur am
    /// Deal, <c>hs_pipeline_stage</c> nicht am Deal. Andere Properties lassen sich ohne HubSpot-Abfrage nicht zuordnen.
    /// </summary>
    private static string? StageMismatch(HubSpotOptions options, string propertyName)
    {
        var name = propertyName.Trim();
        if (!options.ObjectIsDeal && string.Equals(name, DealStageProperty, StringComparison.OrdinalIgnoreCase))
            return $"die es nur am Deal gibt, aber HubSpot:ObjectTypeId ist {options.ObjectTypeId}; die Regel löst nie aus "
                + $"(Pipeline-Stage am Projekt: {PipelineStageProperty}).";
        if (options.ObjectIsDeal && string.Equals(name, PipelineStageProperty, StringComparison.OrdinalIgnoreCase))
            return $"aber HubSpot:ObjectTypeId ist der Deal (0-3), dessen Stage {DealStageProperty} heißt; die Regel löst nie aus.";
        return null;
    }

    /// <summary>Regeln, die gültig, aber noch nicht vollständig konfiguriert sind und deshalb nichts auslösen.</summary>
    public static IReadOnlyList<string> Warnings(HubSpotOptions options)
    {
        var warnings = new List<string>();
        if (!string.IsNullOrWhiteSpace(options.ProjectObjectTypeId))
            warnings.Add("HubSpot:ProjectObjectTypeId ist veraltet und wird ignoriert; wirksam ist HubSpot:ObjectTypeId "
                + $"({options.ObjectTypeId}). Schlüssel umbenennen bzw. entfernen.");
        for (var i = 0; i < options.TriggerRules.Count; i++)
        {
            var rule = options.TriggerRules[i];
            if (string.IsNullOrWhiteSpace(rule.PropertyName))
                warnings.Add($"HubSpot:TriggerRules:{i} ({rule.Kind}) hat keinen PropertyName und ist inaktiv.");
            else if (!rule.IsActive)
                warnings.Add($"HubSpot:TriggerRules:{i} ({rule.Kind}) hat keine Values und ist inaktiv (sonst löste jeder Wert aus).");
            else if (StageMismatch(options, rule.PropertyName) is { } hint)
                warnings.Add($"HubSpot:TriggerRules:{i} ({rule.Kind}) liegt auf {rule.PropertyName.Trim()}, {hint}");
        }
        for (var i = 0; i < options.StatusProperties.Count; i++)
        {
            var entry = options.StatusProperties[i];
            if (entry.IsActive && !entry.WrittenValues.Any())
                warnings.Add($"HubSpot:StatusProperties:{i} ({entry.PropertyName.Trim()}) hat keine Zuordnung in Values und schreibt nichts.");
        }
        return warnings;
    }
}

/// <summary>
/// Loggt beim Start die wirksame HubSpot-Konfiguration (ohne Secrets) und meldet unvollständige Trigger-Regeln,
/// damit ein fehlendes Ereignis nicht unbemerkt bleibt.
/// </summary>
public sealed class HubSpotTriggerRulesStartupCheck(IOptions<HubSpotOptions> options, ILogger<HubSpotTriggerRulesStartupCheck> logger)
    : IHostedService
{
    public Task StartAsync(CancellationToken ct)
    {
        var o = options.Value;
        logger.LogInformation("HubSpot: Objekttyp {ObjectTypeId}, WriteEnabled {WriteEnabled}, AuditLevel {AuditLevel}",
            o.ObjectTypeId, o.WriteEnabled, o.AuditLevel);
        logger.LogInformation("HubSpot: Zeitzone für Datum-Uhrzeit-Werte {TimeZone}", o.TimeZone);
        logger.LogInformation("HubSpot: Kontaktauswahl über Verknüpfungslabel {UsesContactLabel}, Deal-Properties {DealPropertyCount}",
            !string.IsNullOrWhiteSpace(o.ContactAssociationLabel), o.DealProperties.Count(p => !string.IsNullOrWhiteSpace(p.Value)));
        logger.LogInformation("HubSpot: Status-Property (Zustandsname) {UsesStatusProperty}, Status-Properties je Karte aktiv {StatusPropertyCount}",
            o.PropertyName(HubSpotPropertyKeys.Status) is not null, o.StatusProperties.Count(p => p.IsActive));
        foreach (var warning in HubSpotOptionsValidator.Warnings(options.Value))
            logger.LogWarning("{TriggerRuleWarning}", warning);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}

/// <summary>
/// HubSpot liefert Datums-Properties als Epoch-Millisekunden (Mitternacht UTC) oder als <c>yyyy-MM-dd</c>,
/// Datum-Uhrzeit-Properties als Epoch-Millisekunden mit Uhrzeit bzw. über die CRM-API als ISO 8601.
/// Reine Datumswerte gelten als Kalendertag, wie sie sind. Werte mit Uhrzeit werden in die Instanz-Zeitzone
/// (<see cref="HubSpotOptions.TimeZone"/>) umgerechnet und dann der Kalendertag genommen – sonst wäre ein Termin
/// um 00:30 deutscher Zeit in UTC noch der Vortag.
/// </summary>
public static class HubSpotDate
{
    private const long MillisecondsPerDay = 24L * 60 * 60 * 1000;

    public static bool TryParse(string? value, TimeZoneInfo timeZone, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(value))
            return false;
        value = value.Trim();

        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
            return true;

        if (long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var ms))
        {
            try
            {
                var instant = DateTimeOffset.FromUnixTimeMilliseconds(ms);
                // Mitternacht UTC = reines Datum (Datums-Property): der UTC-Kalendertag ist gemeint.
                date = ms % MillisecondsPerDay == 0 ? DateOnly.FromDateTime(instant.UtcDateTime) : LocalDay(instant, timeZone);
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }
        }

        // Datum-Uhrzeit als ISO 8601 (z. B. 2026-11-20T08:00:00.000Z); ohne Offset gilt UTC.
        if (value.Contains('T') && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var timestamp))
        {
            date = LocalDay(timestamp, timeZone);
            return true;
        }
        return false;
    }

    private static DateOnly LocalDay(DateTimeOffset instant, TimeZoneInfo timeZone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, timeZone).DateTime);
}
