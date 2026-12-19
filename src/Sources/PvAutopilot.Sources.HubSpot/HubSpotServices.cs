using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.Mastr;
using PvAutopilot.Core.Notifications;
using PvAutopilot.Core.Processes;
using PvAutopilot.Core.Submission;
using PvAutopilot.Sources.HubSpot.Api;

namespace PvAutopilot.Sources.HubSpot;

// Lesen: HubSpotCrmProjectSource. Schreiben: die Sinks unten, nur bei HubSpot:WriteEnabled = true; sonst wird
// nur auf Debug geloggt und nichts geworfen, damit ein DryRun die Strecke durchlaufen kann.
// Logs enthalten nur Typ, Deal-ID und Schlüssel – nie Inhalte, Dateinamen, Property-Werte oder Response-Bodies.

/// <summary>
/// Legt ein CRM-Objekt höchstens einmal je Schlüssel an (<see cref="ICrmWriteLedger"/>).
/// </summary>
/// <remarks>
/// Reihenfolge: Ledger prüfen → in HubSpot anlegen → sofort im Ledger festhalten (ohne Abbruch-Token, damit ein
/// Abbruch des Jobs nicht genau dazwischen fällt). Verbleibende Lücke: stürzt der Prozess zwischen dem erfolgreichen
/// HubSpot-Request und dem Ledger-Eintrag ab (oder ist die Datenbank genau dann weg), legt der Retry das Objekt ein
/// zweites Mal an. Ebenso, wenn HubSpot das Objekt anlegt, aber mit 5xx antwortet: der Backoff wiederholt anlegende
/// POSTs nur bei 429 (dann ist nichts angelegt), den 5xx wiederholt der Job – ohne Ledger-Eintrag greift die Prüfung dort
/// nicht. Eine Dublette ist das kleinere Übel gegenüber einer verlorenen Aufgabe (docs/konzept/hubspot-adapter.md).
/// </remarks>
public sealed class HubSpotWriteOnce(ICrmWriteLedger ledger, ILogger<HubSpotWriteOnce> logger)
{
    public async Task<string> RunAsync(string writeType, string dealId, string key, Func<CancellationToken, Task<string>> write, CancellationToken ct)
    {
        if (await ledger.FindAsync(key, ct) is { } existing)
        {
            logger.LogDebug("HubSpot-{WriteType} für Deal {DealId} übersprungen: {WriteKey} schon angelegt", writeType, dealId, key);
            return existing.ExternalId;
        }

        var externalId = await write(ct);
        if (!await ledger.RecordAsync(key, externalId, CancellationToken.None))
            logger.LogWarning("HubSpot-{WriteType} für Deal {DealId}: {WriteKey} wurde parallel ein zweites Mal angelegt", writeType, dealId, key);

        logger.LogInformation("HubSpot-{WriteType} für Deal {DealId} angelegt: {WriteKey}", writeType, dealId, key);
        return externalId;
    }

    /// <summary>Kurzer SHA-256-Hash (16 Hex-Zeichen) für Schlüsselbestandteile, die selbst nicht in Schlüssel und Log gehören.</summary>
    public static string ShortHash(string value) => Sha256(Encoding.UTF8.GetBytes(value))[..16];

    public static string Sha256(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));
}

/// <summary>Text für HubSpot-Rich-Text-Felder (Notiz, Aufgabe): HTML-kodiert, Zeilenumbrüche als <c>&lt;br&gt;</c>.</summary>
internal static class HubSpotText
{
    /// <summary>Beginn jeder Notiz des Autopiloten: <c>HubSpot:NotePrefix</c> + „: “.</summary>
    public static string NotePrefix(HubSpotOptions o) => $"{o.NotePrefix.Trim()}: ";

    public static string Html(string text) =>
        WebUtility.HtmlEncode(text).ReplaceLineEndings("<br>");

    public static string Timestamp(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
}

/// <summary>
/// Fachliche Aufgabe am Deal: zugewiesen an den Deal-Inhaber (<c>hubspot_owner_id</c>), sonst an
/// <see cref="HubSpotOptions.DefaultTaskOwnerId"/>, ohne beide unzugewiesen. Je <c>taskKey</c> genau eine Aufgabe.
/// </summary>
public sealed class HubSpotTaskSink(
    HubSpotApiClient api,
    HubSpotWriteOnce once,
    IOptions<HubSpotOptions> options,
    TimeProvider time,
    ILogger<HubSpotTaskSink> logger) : IHumanTaskSink
{
    public const string WriteType = "Aufgabe";

    public Task CreateTaskAsync(string crmProjectId, string taskKey, string title, string body, CancellationToken ct) =>
        CreateTaskAsync(options.Value.ObjectTypeId, crmProjectId, taskKey, title, body, ct);

    /// <summary>
    /// Wie <see cref="IHumanTaskSink.CreateTaskAsync"/>, aber an einem ausdrücklich genannten Objekttyp statt
    /// <see cref="HubSpotOptions.ObjectTypeId"/> (Auftragsübernahme: immer der Deal <c>0-3</c>).
    /// </summary>
    public async Task CreateTaskAsync(string objectTypeId, string crmProjectId, string taskKey, string title, string body, CancellationToken ct)
    {
        var o = options.Value;
        if (!o.WriteEnabled)
        {
            logger.LogDebug("HubSpot-{WriteType} für Deal {DealId} übersprungen (WriteEnabled=false): {WriteKey}", WriteType, crmProjectId, taskKey);
            return;
        }

        await once.RunAsync(WriteType, crmProjectId, $"task:{taskKey}", async token =>
        {
            var properties = new Dictionary<string, string>
            {
                ["hs_timestamp"] = HubSpotText.Timestamp(time.GetUtcNow()),
                ["hs_task_subject"] = title,
                ["hs_task_body"] = HubSpotText.Html(body),
                ["hs_task_status"] = "NOT_STARTED",
                ["hs_task_type"] = "TODO",
            };
            if (await OwnerAsync(objectTypeId, crmProjectId, token) is { } owner)
                properties[HubSpotPropertyKeys.HubSpotOwnerId] = owner;

            return await api.CreateAssociatedObjectAsync("tasks", properties, objectTypeId, crmProjectId, token);
        }, ct);
    }

    private async Task<string?> OwnerAsync(string objectTypeId, string dealId, CancellationToken ct)
    {
        var o = options.Value;
        var deal = await api.GetObjectAsync(objectTypeId, dealId, [HubSpotPropertyKeys.HubSpotOwnerId], ct);
        if (deal?.Value(HubSpotPropertyKeys.HubSpotOwnerId) is { } owner)
            return owner;

        var fallback = string.IsNullOrWhiteSpace(o.DefaultTaskOwnerId) ? null : o.DefaultTaskOwnerId.Trim();
        logger.LogDebug("Deal {DealId} hat keinen Inhaber: Aufgabe {Assignment}", dealId, fallback is null ? "ohne Zuweisung" : "an DefaultTaskOwnerId");
        return fallback;
    }
}

/// <summary>
/// Audit-Ereignis als Notiz am Deal, wenn seine Stufe mindestens <see cref="HubSpotOptions.AuditLevel"/> ist.
/// Der vollständige Audit-Trail steht unabhängig davon im technischen Log (SerilogAuditSink).
/// </summary>
public sealed class HubSpotAuditSink(
    HubSpotApiClient api,
    HubSpotWriteOnce once,
    IOptions<HubSpotOptions> options,
    TimeProvider time,
    ILogger<HubSpotAuditSink> logger) : IAuditSink
{
    public const string WriteType = "Notiz";

    public async Task WriteAsync(AnmeldeProcess process, AuditEvent evt, CancellationToken ct)
    {
        var o = options.Value;
        if (evt.Level < o.AuditLevel)
        {
            logger.LogDebug("HubSpot-Audit {AuditType} für Deal {DealId} übersprungen: Stufe {AuditEventLevel} unter {AuditLevel}",
                evt.Type, process.CrmProjectId, evt.Level, o.AuditLevel);
            return;
        }

        var key = Key(process, evt);
        if (!o.WriteEnabled)
        {
            logger.LogDebug("HubSpot-{WriteType} für Deal {DealId} übersprungen (WriteEnabled=false): {WriteKey}", WriteType, process.CrmProjectId, key);
            return;
        }

        await once.RunAsync(WriteType, process.CrmProjectId, key, token => api.CreateAssociatedObjectAsync("notes",
            new Dictionary<string, string>
            {
                ["hs_timestamp"] = HubSpotText.Timestamp(time.GetUtcNow()),
                ["hs_note_body"] = HubSpotText.Html($"{HubSpotText.NotePrefix(o)}{evt.Type}: {evt.Message}" + SubmissionDetails(process, evt, o)),
            },
            o.ObjectTypeId, process.CrmProjectId, token), ct);
    }

    /// <summary>
    /// Zusatzzeilen für die Notiz zum Versand (Zustandswechsel nach Eingereicht): Zeitpunkt in der Instanz-Zeitzone,
    /// Netzbetreiber, Kanal, Vorgangs-/Entwurfsnummer und die Dateien der Stufe, soweit bekannt. Steht nur in HubSpot, nie im Log; der
    /// Idempotenz-Schlüssel (<see cref="Key"/>) hängt nicht daran. Kanal, DryRun und Nummer stammen strukturiert aus
    /// <see cref="AuditEvent.Submission"/>; die Nummer ersatzweise aus <see cref="AnmeldeProcess.NetzbetreiberReferenz"/>.
    /// </summary>
    internal static string SubmissionDetails(AnmeldeProcess process, AuditEvent evt, HubSpotOptions o)
    {
        if (evt.Type != "state-changed" || !SubmissionStages.All.Any(s => s.Kind != SubmissionKind.Mastr && s.Submitted == process.State))
            return string.Empty;

        var lines = new List<string>
        {
            $"Zeitpunkt: {TimeZoneInfo.ConvertTime(process.StateChangedAt, o.ResolveTimeZone()).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)} Uhr ({o.TimeZone.Trim()})",
        };
        if (!string.IsNullOrWhiteSpace(process.NetzbetreiberCode))
            lines.Add($"Netzbetreiber: {process.NetzbetreiberCode}");

        // Strukturiert aus dem Audit-Ereignis (SubmissionStepBase), nicht aus dem Text des Zustandswechsel-Vermerks.
        // Fehlen die Angaben (anderer Weg in den Zustand), steht „unbekannt“ da statt einer still fehlenden Zeile.
        var submission = evt.Submission;
        lines.Add(submission switch
        {
            null => "Kanal: unbekannt",
            { DryRun: true } => $"Kanal: {submission.Channel} – nicht versendet (DryRun)",
            _ => $"Kanal: {submission.Channel}",
        });

        var reference = string.IsNullOrWhiteSpace(submission?.Reference) ? process.NetzbetreiberReferenz : submission.Reference;
        if (!string.IsNullOrWhiteSpace(reference))
            lines.Add($"Vorgangs-/Entwurfsnummer: {reference.Trim()}");

        // Nur Formularnamen und Dokumentarten (SubmissionStepBase.FileList), keine Inhalte und keine Kundennamen.
        if (submission?.Files is { Count: > 0 } files)
            lines.Add($"Dateien: {string.Join(", ", files)}");

        return Environment.NewLine + string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// Vorgang + Ereignistyp + Anzahl Zustandswechsel + Hash der Nachricht: derselbe Eintrag im selben Zustand
    /// (Retry, erneuter Lauf mit derselben Aufgabe) ergibt dieselbe Notiz, jeder neue Zustandswechsel eine neue.
    /// </summary>
    public static string Key(AnmeldeProcess process, AuditEvent evt) =>
        $"note:{process.Id:N}:{evt.Type}:{process.Transitions.Count}:{HubSpotWriteOnce.ShortHash(evt.Message)}";
}

/// <summary>
/// Legt Dokumente privat in HubSpot-Dateien ab (Ordner <c>/pv-autopilot/&lt;objektId&gt;</c>, ID des Arbeitsobjekts) und hängt sie mit einer
/// Notiz an den Deal. Gleicher Ablage-Schlüssel (bzw. ohne: gleicher Name und Inhalt) = keine zweite Datei;
/// gleiche Dateien = keine zweite Notiz.
/// </summary>
public sealed class HubSpotDocumentArchive(
    HubSpotApiClient api,
    HubSpotWriteOnce once,
    IOptions<HubSpotOptions> options,
    TimeProvider time,
    ILogger<HubSpotDocumentArchive> logger) : IDocumentArchive
{
    public const string FileWriteType = "Datei";
    public const string NoteWriteType = "Ablage-Notiz";
    public const string FolderRoot = "/pv-autopilot";

    public Task StoreAsync(string crmProjectId, IReadOnlyList<GeneratedDocument> documents, CancellationToken ct) =>
        StoreAsync(options.Value.ObjectTypeId, crmProjectId, documents, ct);

    /// <summary>
    /// Wie <see cref="IDocumentArchive.StoreAsync"/>, aber die Notiz hängt an einem ausdrücklich genannten Objekttyp statt
    /// <see cref="HubSpotOptions.ObjectTypeId"/> (Auftragsübernahme: immer der Deal <c>0-3</c>).
    /// </summary>
    public async Task StoreAsync(string objectTypeId, string crmProjectId, IReadOnlyList<GeneratedDocument> documents, CancellationToken ct)
    {
        if (documents.Count == 0)
            return;

        var o = options.Value;
        if (!o.WriteEnabled)
        {
            logger.LogDebug("HubSpot-{WriteType} für Deal {DealId} übersprungen (WriteEnabled=false): {DocumentCount} Dokument(e)",
                FileWriteType, crmProjectId, documents.Count);
            return;
        }

        var keys = documents.Select(d => FileKey(crmProjectId, d)).ToList();
        var fileIds = new List<string>(documents.Count);
        for (var i = 0; i < documents.Count; i++)
        {
            var document = documents[i];
            fileIds.Add(await once.RunAsync(FileWriteType, crmProjectId, keys[i], async token =>
                (await api.UploadFileAsync($"{FolderRoot}/{crmProjectId}", document.FileName, document.ContentType, document.Content, token)).Id,
                ct));
        }

        // Die Notiz macht die Dateien am Deal sichtbar; ihr Schlüssel hängt an genau diesen Dateien.
        var noteKey = $"file-note:{crmProjectId}:{HubSpotWriteOnce.ShortHash(string.Join('|', keys))}";
        await once.RunAsync(NoteWriteType, crmProjectId, noteKey, token => api.CreateAssociatedObjectAsync("notes",
            new Dictionary<string, string>
            {
                ["hs_timestamp"] = HubSpotText.Timestamp(time.GetUtcNow()),
                // Dateinamen stehen nur in HubSpot, nie im Log.
                ["hs_note_body"] = HubSpotText.Html($"{HubSpotText.NotePrefix(o)}Dokumente abgelegt:" + Environment.NewLine
                    + string.Join(Environment.NewLine, documents.Select(d => d.FileName))),
                ["hs_attachment_ids"] = string.Join(';', fileIds),
            },
            objectTypeId, crmProjectId, token), ct);
    }

    /// <summary>
    /// Mit <see cref="GeneratedDocument.ArchiveKey"/>: Deal + dieser stabile Schlüssel (eine Datei je Schlüssel, auch bei
    /// geändertem Inhalt). Sonst Deal + Hash des Dateinamens (kann Kundennamen enthalten) + SHA-256 des Inhalts.
    /// </summary>
    public static string FileKey(string dealId, GeneratedDocument document) =>
        document.ArchiveKey is { Length: > 0 } stable
            ? $"file:{dealId}:{stable}"
            : $"file:{dealId}:{HubSpotWriteOnce.ShortHash(document.FileName)}:{HubSpotWriteOnce.Sha256(document.Content)}";
}

/// <summary>
/// Spiegelt den Stand des Vorgangs an das Arbeitsobjekt, in zwei getrennten <c>PATCH</c>:
/// <list type="number">
/// <item>Kern: Property-Namen aus <see cref="HubSpotOptions.Properties"/> (Status, Fehlertext, Netzbetreiber, MaStR-Nummern);
/// leerer Name = Feld wird nicht geschrieben. Bei jedem Lauf mit dem aktuellen Stand (idempotent).</item>
/// <item>Status je Karte: je aktivem Eintrag aus <see cref="HubSpotOptions.StatusProperties"/> der Optionswert zum aktuellen
/// Zustand (nicht abgebildet = Property bleibt unberührt) – aber nur, wenn er sich vom zuletzt erfolgreich geschriebenen Wert
/// unterscheidet (<see cref="StatusPropertyKey"/> im <see cref="ICrmWriteLedger"/>, gesetzt erst nach dem erfolgreichen PATCH).
/// So holt der nächste Lauf einen gescheiterten PATCH nach, überschreibt aber keinen Wert, den ein Mensch auf derselben
/// Property gesetzt hat, solange der Zustand denselben Optionswert verlangt.</item>
/// </list>
/// Getrennt, damit ein falscher Optionswert (HubSpot 400) nicht auch Status, Netzbetreiber, Fehlertext und „blockiert“ verhindert.
/// </summary>
/// <remarks>
/// Ein 4xx außer 429 (z. B. Property-Name falsch, Optionswert der Status-Property fehlt, Objekt gelöscht) wird durch
/// Wiederholen nicht besser: Error-Log und einmal je Vorgang, Zustand und PATCH ein Alarm an den Betreiber (Schlüssel
/// <see cref="AlertKey"/> bzw. <see cref="StatusPropertiesAlertKey"/> im <see cref="ICrmWriteLedger"/>); danach geht es normal
/// weiter. Transiente Fehler (429, 5xx, Netzwerk) werfen weiter; der Aufrufer loggt sie als Warning und der nächste Lauf holt nach.
/// </remarks>
public sealed class HubSpotStatusSink(
    HubSpotApiClient api,
    ICrmWriteLedger ledger,
    IOperatorAlert alert,
    IOptions<HubSpotOptions> options,
    ILogger<HubSpotStatusSink> logger) : ICrmStatusSink
{
    public const string WriteType = "Status";

    public async Task PublishAsync(AnmeldeProcess process, CancellationToken ct)
    {
        var o = options.Value;
        var properties = Properties(process, o);
        var statusValues = StatusPropertyValues(process, o);
        foreach (var entry in o.StatusProperties.Where(e => e.IsActive && e.ValueFor(process.State) is null))
            logger.LogDebug("HubSpot-{WriteType} für Deal {DealId}: Property {PropertyName} nicht geschrieben, Zustand {State} nicht abgebildet",
                WriteType, process.CrmProjectId, entry.PropertyName.Trim(), process.State);

        if (!o.WriteEnabled || (properties.Count == 0 && statusValues.Count == 0))
        {
            logger.LogDebug("HubSpot-{WriteType} für Deal {DealId} übersprungen ({SkipReason}): {State}", WriteType, process.CrmProjectId,
                o.WriteEnabled ? "keine Status-Property konfiguriert" : "WriteEnabled=false", process.State);
            return;
        }

        if (properties.Count > 0)
            await PatchCoreAsync(process, properties, o, ct);
        if (statusValues.Count > 0)
            await PatchStatusPropertiesAsync(process, statusValues, o, ct);
    }

    private async Task PatchCoreAsync(AnmeldeProcess process, Dictionary<string, string> properties, HubSpotOptions o, CancellationToken ct)
    {
        try
        {
            await api.UpdateObjectAsync(o.ObjectTypeId, process.CrmProjectId, properties, ct);
        }
        catch (HttpRequestException ex) when (IsPermanent(ex.StatusCode))
        {
            await PermanentFailureAsync(process, (int)ex.StatusCode!.Value, AlertKey(process),
                "HubSpot:Properties (Status, Netzbetreiber, Fehlertext, MaStR-Nummern)", ct);
            return;
        }
        logger.LogInformation("HubSpot-{WriteType} für Deal {DealId} geschrieben: {State} ({PropertyCount} Properties)",
            WriteType, process.CrmProjectId, process.State, properties.Count);
    }

    private async Task PatchStatusPropertiesAsync(
        AnmeldeProcess process, Dictionary<string, string> statusValues, HubSpotOptions o, CancellationToken ct)
    {
        var pending = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (property, value) in statusValues)
        {
            var last = await ledger.FindAsync(StatusPropertyKey(process, property), ct);
            if (last is not null && string.Equals(last.ExternalId, value, StringComparison.Ordinal))
            {
                // Schon geschrieben: ein inzwischen von Hand gesetzter Wert bleibt stehen.
                logger.LogDebug("HubSpot-{WriteType} für Deal {DealId}: Property {PropertyName} unverändert ({State}), nicht erneut geschrieben",
                    WriteType, process.CrmProjectId, property, process.State);
                continue;
            }
            pending[property] = value;
        }
        if (pending.Count == 0)
            return;

        try
        {
            await api.UpdateObjectAsync(o.ObjectTypeId, process.CrmProjectId, pending, ct);
        }
        catch (HttpRequestException ex) when (IsPermanent(ex.StatusCode))
        {
            await PermanentFailureAsync(process, (int)ex.StatusCode!.Value, StatusPropertiesAlertKey(process),
                "HubSpot:StatusProperties (Property-Namen und Optionswerte je Zustand)", ct);
            return;
        }

        foreach (var (property, value) in pending)
        {
            // Erst nach dem erfolgreichen PATCH; ohne Abbruch-Token, damit ein Jobabbruch nicht genau dazwischen fällt.
            await ledger.SetAsync(StatusPropertyKey(process, property), value, CancellationToken.None);
            // Optionswerte sind Konfiguration, keine Personendaten.
            logger.LogInformation("HubSpot-{WriteType} für Deal {DealId}: Property {PropertyName} = {OptionValue} ({State})",
                WriteType, process.CrmProjectId, property, value, process.State);
        }
    }

    public static bool IsPermanent(System.Net.HttpStatusCode? status) =>
        status is { } code && (int)code is >= 400 and < 500 && code != System.Net.HttpStatusCode.TooManyRequests;

    /// <summary>Alarm-Schlüssel des Kern-PATCH je Vorgang und Zustand.</summary>
    public static string AlertKey(AnmeldeProcess process) => $"alert:status:{process.Id:N}:{process.State}";

    /// <summary>Alarm-Schlüssel des PATCH der <see cref="HubSpotOptions.StatusProperties"/> je Vorgang und Zustand.</summary>
    public static string StatusPropertiesAlertKey(AnmeldeProcess process) => $"alert:status-props:{process.Id:N}:{process.State}";

    /// <summary>
    /// Merker je Vorgang und Status-Property (Property-Name klein): Wert = zuletzt erfolgreich geschriebener Optionswert
    /// (<see cref="ICrmWriteLedger.SetAsync"/>). Enthält keine personenbezogenen Daten.
    /// </summary>
    public static string StatusPropertyKey(AnmeldeProcess process, string propertyName) =>
        $"status-prop:{process.Id:N}:{propertyName.Trim().ToLowerInvariant()}";

    private async Task PermanentFailureAsync(AnmeldeProcess process, int statusCode, string key, string configHint, CancellationToken ct)
    {
        logger.LogError("HubSpot-{WriteType} für Vorgang {ProcessId} in {State} dauerhaft abgelehnt: HTTP {StatusCode} ({AlertKey})",
            WriteType, process.Id, process.State, statusCode, key);

        if (await ledger.FindAsync(key, ct) is not null)
        {
            logger.LogDebug("Alarm {WriteKey} schon gesendet", key);
            return;
        }

        // Kein Body und keine Werte: nur Vorgang, Zustand, Statuscode.
        await alert.SendAsync($"HubSpot-Status für Vorgang {process.Id} abgelehnt",
            $"PATCH am Objekt {process.CrmProjectId} im Zustand {process.State}: HTTP {statusCode}. Bitte {configHint} prüfen.",
            null, ct);
        await ledger.RecordAsync(key, "alert", CancellationToken.None);
    }

    /// <summary>
    /// Status (Zustandsname) und Fehlertext werden immer geschrieben, der Fehlertext außerhalb von Blocked geleert.
    /// Netzbetreiber und MaStR-Nummern nur, wenn bekannt – ein leerer Stand überschreibt keinen von Hand gepflegten Wert.
    /// Der Fehlertext ist <see cref="AnmeldeProcess.BlockReason"/> und enthält keine personenbezogenen Daten (<see cref="BlockReasons"/>).
    /// </summary>
    public static Dictionary<string, string> Properties(AnmeldeProcess process, HubSpotOptions o)
    {
        var properties = new Dictionary<string, string>(StringComparer.Ordinal);
        void Set(string key, string? value, bool always)
        {
            if (o.PropertyName(key) is { } name && (always || !string.IsNullOrWhiteSpace(value)))
                properties[name] = value ?? string.Empty;
        }

        Set(HubSpotPropertyKeys.Status, process.State.ToString(), always: true);
        Set(HubSpotPropertyKeys.Fehlertext, process.State == ProcessState.Blocked ? process.BlockReason : null, always: true);
        Set(HubSpotPropertyKeys.Netzbetreiber, process.NetzbetreiberCode, always: false);
        Set(HubSpotPropertyKeys.MastrNummerAnlage, process.MastrNummerAnlage, always: false);
        Set(HubSpotPropertyKeys.MastrNummerSpeicher, process.MastrNummerSpeicher, always: false);
        return properties;
    }

    /// <summary>
    /// Status je Karte (<see cref="HubSpotOptions.StatusProperties"/>): Property → Optionswert zum aktuellen Zustand, nur
    /// abgebildete Zustände; sonst bleibt der bisherige Optionswert stehen. Ob geschrieben wird, entscheidet zusätzlich der Merker
    /// (<see cref="StatusPropertyKey"/>).
    /// </summary>
    public static Dictionary<string, string> StatusPropertyValues(AnmeldeProcess process, HubSpotOptions o)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in o.StatusProperties.Where(e => e.IsActive))
        {
            if (entry.ValueFor(process.State) is { } value)
                values[entry.PropertyName.Trim()] = value;
        }
        return values;
    }
}

/// <summary>
/// MaStR-Login aus <c>MastrBenutzername</c>/<c>MastrPasswort</c> (nur lesend): am Deal (<see cref="HubSpotOptions.Properties"/>)
/// oder am verknüpften Kontakt (<see cref="HubSpotOptions.ContactProperties"/>, Instanz reinsolar), je Schlüssel dort, wo er
/// zugeordnet ist. Der Kontakt wird nach derselben Regel wie für die Datenkarte gelesen (<see cref="HubSpotContactReader"/>,
/// genau einer); kein, mehrere oder ein nicht gefundener Kontakt bzw. verknüpfter Deal → kein Login mit Warnung (Anzahl) und
/// Grund in <see cref="MastrCredentialLookup.Problem"/> (für die Aufgabe), 401/403/5xx werfen.
/// <see cref="DeleteAsync"/> löscht bewusst nicht: Abweichung vom Beschluss Termin 3 (26.10.) auf Martins Wunsch,
/// von Michael am 09.12. bestätigt (docs/konzept/hubspot-adapter.md).
/// </summary>
public sealed class HubSpotMastrCredentialStore(
    HubSpotApiClient api,
    IOptions<HubSpotOptions> options,
    ILogger<HubSpotMastrCredentialStore> logger) : IMastrCredentialStore
{
    public async Task<MastrCredentials?> GetAsync(string crmProjectId, CancellationToken ct) =>
        (await LookupAsync(crmProjectId, ct)).Credentials;

    /// <summary>Wie <see cref="GetAsync"/>; ist der verknüpfte Deal oder Kontakt nicht eindeutig, nennt <see cref="MastrCredentialLookup.Problem"/> den Grund.</summary>
    public async Task<MastrCredentialLookup> LookupAsync(string crmProjectId, CancellationToken ct)
    {
        var o = options.Value;
        var user = Source(o, HubSpotPropertyKeys.MastrBenutzername);
        var password = Source(o, HubSpotPropertyKeys.MastrPasswort);
        if (user.Property is null || password.Property is null)
        {
            logger.LogWarning("MaStR-Login für Deal {DealId} nicht lesbar: {MissingKeys} weder in HubSpot:Properties noch in HubSpot:ContactProperties noch in HubSpot:DealProperties konfiguriert", crmProjectId,
                new[] { (HubSpotPropertyKeys.MastrBenutzername, user.Property), (HubSpotPropertyKeys.MastrPasswort, password.Property) }
                    .Where(p => p.Item2 is null).Select(p => p.Item1).ToList());
            return new(null, null);
        }

        var objectProperties = PropertiesFrom(user, password, LoginSource.Object);
        var contactProperties = PropertiesFrom(user, password, LoginSource.Contact);
        var linkedDealProperties = PropertiesFrom(user, password, LoginSource.LinkedDeal);

        HubSpotObject? deal = null;
        if (objectProperties.Count > 0)
            deal = await api.GetObjectAsync(o.ObjectTypeId, crmProjectId, objectProperties, ct);

        HubSpotObject? linkedDeal = null;
        if (linkedDealProperties.Count > 0)
        {
            var read = await new HubSpotLinkedDealReader(api, logger).ReadAsync(o.ObjectTypeId, crmProjectId, linkedDealProperties, ct);
            if (read.Deal is null)
            {
                logger.LogWarning("MaStR-Login für Deal {DealId} nicht lesbar: verknüpfter Deal fehlt oder ist nicht eindeutig ({DealCount} verknüpft)",
                    crmProjectId, read.DealCount);
                return new(null, LinkedDealProblem(read.DealCount));
            }
            linkedDeal = read.Deal;
        }

        HubSpotObject? contact = null;
        if (contactProperties.Count > 0)
        {
            var read = await new HubSpotContactReader(api, logger, o.ContactAssociationLabel).ReadAsync(o.ObjectTypeId, crmProjectId, contactProperties, ct);
            if (read.Contact is null)
            {
                logger.LogWarning("MaStR-Login für Deal {DealId} nicht lesbar: Kontakt fehlt oder ist nicht eindeutig ({ContactCount} verknüpft)",
                    crmProjectId, read.ContactCount);
                return new(null, ContactProblem(read.ContactCount));
            }
            contact = read.Contact;
        }

        string? Value((string? Property, LoginSource From) s) => (s.From switch
        {
            LoginSource.Contact => contact,
            LoginSource.LinkedDeal => linkedDeal,
            _ => deal,
        })?.Value(s.Property);
        var userValue = Value(user);
        var passwordValue = Value(password);
        var found = userValue is not null && passwordValue is not null;
        // Nie Benutzername oder Passwort loggen.
        logger.LogInformation("MaStR-Login für Deal {DealId} gelesen, vollständig: {Found}", crmProjectId, found);
        return new(found ? new MastrCredentials(userValue!, passwordValue!) : null, null);
    }

    private enum LoginSource { Object, Contact, LinkedDeal }

    private static List<string> PropertiesFrom((string? Property, LoginSource From) user, (string? Property, LoginSource From) password, LoginSource from) =>
        new[] { user, password }.Where(s => s.From == from).Select(s => s.Property!).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>Property-Name und Quelle eines Login-Schlüssels: Kontakt oder verknüpfter Deal, wenn dort zugeordnet, sonst das Arbeitsobjekt.</summary>
    private static (string? Property, LoginSource From) Source(HubSpotOptions o, string key) =>
        o.ContactPropertyName(key) is { } contactName ? (contactName, LoginSource.Contact)
        : !o.ObjectIsDeal && o.DealPropertyName(key) is { } dealName ? (dealName, LoginSource.LinkedDeal)
        : (o.PropertyName(key), LoginSource.Object);

    /// <summary>Grund für die Aufgabe, wenn der verknüpfte Deal mit dem Login fehlt oder nicht eindeutig ist (nur Anzahl).</summary>
    public static string LinkedDealProblem(int count) => count switch
    {
        0 => "kein verknüpfter Deal am Vorgang",
        1 => "verknüpfter Deal nicht gefunden",
        _ => $"mehrere verknüpfte Deals am Vorgang ({count}), genau einen verknüpfen",
    };

    /// <summary>Grund für die Aufgabe, wenn der Kontakt mit dem Login fehlt oder nicht eindeutig ist (nur Anzahl).</summary>
    public static string ContactProblem(int count) => count switch
    {
        0 => "kein verknüpfter Kontakt am Vorgang",
        1 => "verknüpfter Kontakt nicht gefunden",
        _ => $"mehrere verknüpfte Kontakte am Vorgang ({count}), Kunde unklar",
    };

    public Task DeleteAsync(string crmProjectId, CancellationToken ct)
    {
        logger.LogInformation("MaStR-Passwort am Deal {DealId} wird nicht gelöscht (bewusste Abweichung, von Michael am 09.12. bestätigt)", crmProjectId);
        return Task.CompletedTask;
    }
}
