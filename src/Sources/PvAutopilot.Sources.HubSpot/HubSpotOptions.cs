using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Notifications;
using PvAutopilot.Core.Processes;
using PvAutopilot.Core.Submission;

namespace PvAutopilot.Sources.HubSpot;

/// <summary>
/// HubSpot-Anbindung. Objekttypen, Property-Namen und Pipeline-Stages sind kundenspezifisch
/// und kommen ausschließlich aus der Konfiguration.
/// </summary>
public sealed class HubSpotOptions
{
    public const string SectionName = "HubSpot";

    public Uri BaseUrl { get; set; } = new("https://api.hubapi.com/");

    /// <summary>Token der Private App, nur über Umgebungsvariable <c>HubSpot__AccessToken</c>.</summary>
    public string AccessToken { get; set; } = string.Empty;

    /// <summary>Client-Secret der App für die Webhook-Signatur v3, nur über Umgebungsvariable.</summary>
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>
    /// Objekttyp-ID des CRM-Objekts, an dem der Vorgang hängt. Default <c>0-3</c> (Deal);
    /// für HubSpot-Projekte z. B. <c>0-970</c> bzw. die ID eines Custom Objects.
    /// </summary>
    public string ObjectTypeId { get; set; } = "0-3";

    /// <summary>
    /// Veralteter Schlüssel (vor <see cref="ObjectTypeId"/>). Wird nicht mehr ausgewertet; ist er gesetzt, warnt der Start,
    /// damit eine alte Konfiguration nicht unbemerkt auf den Default <c>0-3</c> fällt.
    /// </summary>
    public string? ProjectObjectTypeId { get; set; }

    /// <summary>
    /// IANA-Zeitzone der Instanz für Datum-Uhrzeit-Werte aus HubSpot (z. B. Termine): solche Werte werden in diese Zone
    /// umgerechnet, bevor der Kalendertag genommen wird. Reine Datumswerte (Mitternacht UTC, <c>yyyy-MM-dd</c>) bleiben, wie sie sind.
    /// </summary>
    public string TimeZone { get; set; } = "Europe/Berlin";

    /// <summary>Die Zeitzone aus <see cref="TimeZone"/>; die Startvalidierung stellt sicher, dass sie existiert.</summary>
    public TimeZoneInfo ResolveTimeZone() => TimeZoneInfo.FindSystemTimeZoneById(TimeZone.Trim());

    /// <summary>
    /// Schreibzugriffe (Aufgaben, Notizen, Dateien, Status) aktiv. Default <c>false</c>: es wird nur geloggt.
    /// </summary>
    public bool WriteEnabled { get; set; }

    /// <summary>Welche Audit-Ereignisse als Notiz am Deal landen: <c>Verbose</c> (alles), <c>Info</c> (wichtige Ereignisse), <c>Error</c> (nur Fehler).</summary>
    public AuditLevel AuditLevel { get; set; } = AuditLevel.Info;

    /// <summary>HubSpot-Owner-ID für Aufgaben, wenn der Deal keinen Inhaber hat. Leer = Aufgabe ohne Zuweisung.</summary>
    public string DefaultTaskOwnerId { get; set; } = string.Empty;

    /// <summary>
    /// Teil des Dateinamens, an dem die EVU-Vollmacht unter den PDF-Anhängen des Deals erkannt wird
    /// (Groß-/Kleinschreibung egal).
    /// </summary>
    public string VollmachtFileNamePattern { get; set; } = "Vollmacht";

    /// <summary>
    /// Zuordnung der internen Optionswerte der Einspeiseart-Property zu <see cref="Einspeiseart"/>
    /// (Groß-/Kleinschreibung egal). Leerer Wert am Deal = Default (Teileinspeisung), unbekannter Wert = fachliches Problem.
    /// </summary>
    public Dictionary<string, Einspeiseart> EinspeiseartValues { get; set; } = [];

    /// <summary>Welche Property-Änderung welches Ereignis auslöst (docs/konzept/prozesssteuerung.md).</summary>
    public List<HubSpotTriggerRule> TriggerRules { get; set; } = [];

    /// <summary>
    /// Status je Karte (z. B. Netzanmeldung, MaStR, Zählerwechsel): je Eintrag eine Auswahl-Property am Objekt, in die der
    /// <see cref="HubSpotStatusSink"/> den Optionswert zum aktuellen <see cref="ProcessState"/> schreibt. Zusätzlich zur
    /// Einzel-Property <c>Properties:Status</c> (Zustandsname). Startprüfung: kein geschriebener Wert darf eine Trigger-Regel
    /// auf derselben Property auslösen (Echo-Schleife).
    /// </summary>
    public List<HubSpotStatusProperty> StatusProperties { get; set; } = [];

    /// <summary>
    /// Zuordnung fachlicher Feldnamen (<see cref="HubSpotPropertyKeys"/>) zu HubSpot-Property-Namen
    /// (z. B. <c>ReonicProjectId</c> → <c>reonic_projekt_id</c>). Leerer Name = Feld wird nicht gelesen.
    /// </summary>
    public Dictionary<string, string> Properties { get; set; } = [];

    /// <summary>Interner HubSpot-Name zum fachlichen Schlüssel; <c>null</c>, wenn nicht konfiguriert.</summary>
    public string? PropertyName(string key) =>
        Lookup(Properties, key);

    /// <summary>Schlüssel sind case-insensitiv (Umgebungsvariablen kennen keine Groß-/Kleinschreibung); bevorzugt ein Eintrag mit Wert.</summary>
    private static string? Lookup(Dictionary<string, string> map, string key) =>
        map.Where(e => string.Equals(e.Key, key, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(e.Value))
            .Select(e => e.Value.Trim())
            .FirstOrDefault();

    /// <summary>
    /// Fachliche Kunde*-Schlüssel (<see cref="HubSpotPropertyKeys.ContactKeys"/>), die nicht am Deal, sondern am
    /// verknüpften Kontakt stehen, mit dem internen Property-Namen des Kontakts (z. B. <c>KundeVorname</c> → <c>firstname</c>).
    /// Ein Schlüssel steht entweder hier oder in <see cref="Properties"/>. Leerer Name = nicht gesetzt.
    /// </summary>
    public Dictionary<string, string> ContactProperties { get; set; } = [];

    /// <summary>Interner Kontakt-Property-Name zum fachlichen Schlüssel; <c>null</c>, wenn nicht konfiguriert.</summary>
    public string? ContactPropertyName(string key) =>
        Lookup(ContactProperties, key);

    /// <summary>
    /// Fachliche Schlüssel (<see cref="HubSpotPropertyKeys.DealKeys"/>), die nicht am Objekt (<see cref="ObjectTypeId"/>), sondern am
    /// verknüpften Deal stehen, mit dem internen Property-Namen des Deals (z. B. <c>ReonicProjectId</c> → <c>reonic_projekt_id</c>).
    /// Nur sinnvoll, wenn das Objekt kein Deal ist (Projekt als Arbeitsobjekt); bei <c>0-3</c> ist es ein Startfehler.
    /// Ein Schlüssel steht in genau einer der Maps <see cref="Properties"/>, <see cref="ContactProperties"/>, <see cref="DealProperties"/>.
    /// </summary>
    public Dictionary<string, string> DealProperties { get; set; } = [];

    /// <summary>Interner Property-Name am verknüpften Deal zum fachlichen Schlüssel; <c>null</c>, wenn nicht konfiguriert.</summary>
    public string? DealPropertyName(string key) =>
        Lookup(DealProperties, key);

    /// <summary>Objekttyp-ID der Deals.</summary>
    public const string DealObjectTypeId = "0-3";

    /// <summary>Objekttyp-Name der Deals in den CRM-Pfaden (<c>crm/v3/objects/deals/{id}</c>, <c>…/associations/deals</c>).</summary>
    public const string DealObjectType = "deals";

    /// <summary>
    /// Das Arbeitsobjekt ist selbst der Deal (<c>0-3</c>); dann gibt es keinen „verknüpften Deal“. Nur die ID zählt, wie im
    /// Webhook-Filter; der Name <c>deals</c> wird beim Laden zu <c>0-3</c> normalisiert (<see cref="NormalizeObjectTypeId"/>).
    /// </summary>
    public bool ObjectIsDeal => string.Equals(ObjectTypeId?.Trim(), DealObjectTypeId, StringComparison.Ordinal);

    /// <summary>
    /// Beim Laden (PostConfigure): getrimmt, und der Objekttyp-Name <c>deals</c>/<c>deal</c> (ohne Groß-/Kleinschreibung) wird
    /// zur ID <c>0-3</c>, damit Webhook-Filter (vergleicht <c>objectTypeId</c>), <see cref="ObjectIsDeal"/> und die API-Pfade
    /// dasselbe Objekt meinen.
    /// </summary>
    public static string NormalizeObjectTypeId(string? objectTypeId)
    {
        var trimmed = objectTypeId?.Trim() ?? string.Empty;
        return string.Equals(trimmed, DealObjectType, StringComparison.OrdinalIgnoreCase) || string.Equals(trimmed, "deal", StringComparison.OrdinalIgnoreCase)
            ? DealObjectTypeId
            : trimmed;
    }

    /// <summary>Mindestens ein Wert der Datenkarte wird vom verknüpften Deal gelesen (<see cref="DealProperties"/>, nur wenn das Objekt kein Deal ist).</summary>
    public bool UsesLinkedDeal => !ObjectIsDeal && HubSpotPropertyKeys.DataCardKeys.Any(k => DealPropertyName(k) is not null);

    /// <summary>
    /// Verknüpfungslabel (<c>associationTypes[].label</c>, ohne Groß-/Kleinschreibung), an dem bei mehreren verknüpften
    /// Kontakten der eine Kunde erkannt wird. Leer (Default) = es muss genau ein Kontakt verknüpft sein.
    /// </summary>
    public string ContactAssociationLabel { get; set; } = string.Empty;

    /// <summary>
    /// Präfix aller Notizen des Autopiloten („{Prefix}: …“), damit sich die Aktivitäten in HubSpot filtern lassen.
    /// </summary>
    public string NotePrefix { get; set; } = "PV-Pilot";

    /// <summary>Objekttyp der Kontakte (Verknüpfung Deal → Kontakt, Lesen der Kundendaten).</summary>
    public const string ContactObjectType = "contacts";

    /// <summary>
    /// Mindestens ein Wert der Datenkarte (<see cref="HubSpotPropertyKeys.DataCardKeys"/>, die Kunde*-Schlüssel) wird vom
    /// Kontakt gelesen. Der MaStR-Login am Kontakt zählt nicht: er wird nur vom <see cref="HubSpotMastrCredentialStore"/> gelesen.
    /// </summary>
    public bool UsesContact => HubSpotPropertyKeys.DataCardKeys.Any(k => ContactPropertyName(k) is not null);

    /// <summary>
    /// Optionswerte der Auswahl-Property <see cref="HubSpotPropertyKeys.NabStatus"/>. Pflicht, sobald <c>NabStatus</c>
    /// zugeordnet ist (Startprüfung).
    /// </summary>
    public HubSpotNabStatusValues NabStatusValues { get; set; } = new();

    /// <summary>
    /// Deal-Stage-ID „Auftrag erhalten“: nach der Unterschrift in Reonic setzt der Autopilot den Deal (<c>dealstage</c>) darauf,
    /// aber nur aus einer Stage in <see cref="OrderReceivedFromStages"/> (nie zurück). Leer = Schritt aus.
    /// </summary>
    public string OrderReceivedDealStage { get; set; } = string.Empty;

    /// <summary>Deal-Stage-IDs, aus denen der Deal nach „Auftrag erhalten“ verschoben werden darf (z. B. „Angebot versendet“).</summary>
    public List<string> OrderReceivedFromStages { get; set; } = [];

    /// <summary>Die Stage-ID steht in <see cref="OrderReceivedFromStages"/> (getrimmt, ohne Groß-/Kleinschreibung).</summary>
    public bool IsOrderReceivedFromStage(string? stage) =>
        !string.IsNullOrWhiteSpace(stage)
        && OrderReceivedFromStages.Any(s => string.Equals(s?.Trim(), stage.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Property-Name der Reonic-Projekt-ID am Deal: aus <see cref="Properties"/>, wenn das Objekt der Deal ist, sonst aus
    /// <see cref="DealProperties"/>. <c>null</c>, wenn nicht zugeordnet.
    /// </summary>
    public string? DealReonicProjectIdProperty =>
        ObjectIsDeal ? PropertyName(HubSpotPropertyKeys.ReonicProjectId) : DealPropertyName(HubSpotPropertyKeys.ReonicProjectId);
}

/// <summary>Interne Optionswerte der Property <c>NabStatus</c> (Instanz reinsolar: <c>nab__status</c>).</summary>
public sealed class HubSpotNabStatusValues
{
    /// <summary>Karte vollständig (Planungsdaten ohne Lücken).</summary>
    public string Complete { get; set; } = string.Empty;

    /// <summary>Karte mit Lücken (Liste in <c>NabFehlendeDaten</c>).</summary>
    public string Incomplete { get; set; } = string.Empty;
}

/// <summary>Eine Status-Property (Auswahl) am Objekt mit der Zuordnung Zustand → Optionswert.</summary>
public sealed class HubSpotStatusProperty
{
    /// <summary>Interner HubSpot-Property-Name. Leer = Eintrag inaktiv, wird nicht geschrieben.</summary>
    public string PropertyName { get; set; } = string.Empty;

    /// <summary>
    /// <see cref="ProcessState"/>-Name (ohne Groß-/Kleinschreibung) → interner Optionswert der Property.
    /// Ein nicht genannter Zustand (oder leerer Optionswert) wird in diese Property nicht geschrieben; der alte Wert bleibt stehen.
    /// </summary>
    public Dictionary<string, string> Values { get; set; } = [];

    internal bool IsActive => !string.IsNullOrWhiteSpace(PropertyName);

    /// <summary>Optionswert zum Zustand (getrimmt); <c>null</c>, wenn der Zustand nicht abgebildet ist.</summary>
    public string? ValueFor(ProcessState state) =>
        Values.Where(e => string.Equals(e.Key.Trim(), state.ToString(), StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(e.Value))
            .Select(e => e.Value.Trim())
            .FirstOrDefault();

    /// <summary>Alle Optionswerte, die der Autopilot in diese Property schreiben kann (getrimmt, ohne leere).</summary>
    internal IEnumerable<string> WrittenValues =>
        Values.Values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Eine Property-Änderung am Projekt, die ein Ereignis auslöst.</summary>
public sealed class HubSpotTriggerRule
{
    public ProcessTriggerKind Kind { get; set; }

    /// <summary>Interner HubSpot-Property-Name. Leer = Regel noch nicht konfiguriert, wird ignoriert.</summary>
    public string PropertyName { get; set; } = string.Empty;

    /// <summary>
    /// Werte, die auslösen (z. B. Stage-IDs, <c>true</c>). Leer = jeder nicht-leere Wert;
    /// für <see cref="ProcessTriggerKind.Start"/> und <see cref="ProcessTriggerKind.Cancelled"/> Pflicht.
    /// Bei Mehrfachauswahl (Wert <c>a;b;c</c>) löst die Regel aus, wenn einer der Teilwerte enthalten ist.
    /// </summary>
    public List<string> Values { get; set; } = [];

    /// <summary>Bei <see cref="ProcessTriggerKind.ReviewApproved"/>: welche Stufe freigegeben wird.</summary>
    public SubmissionKind? Submission { get; set; }

    /// <summary>Bei <see cref="ProcessTriggerKind.RueckfrageResolved"/>: wie die Rückfrage erledigt wurde.</summary>
    public RueckfrageResolution? Resolution { get; set; }

    /// <summary>Der Property-Wert ist ein Datum (Epoch-Millisekunden oder <c>yyyy-MM-dd</c>) und wird zu <see cref="ProcessTrigger.Date"/>.</summary>
    public bool IsDate { get; set; }

    /// <summary>
    /// Bei Pipeline-Stages würde „jeder Wert“ bei jedem Stage-Wechsel auslösen. Start und Storno
    /// brauchen deshalb explizite Werte; ohne sie bleibt die Regel inaktiv.
    /// </summary>
    internal bool RequiresValues => Kind is ProcessTriggerKind.Start or ProcessTriggerKind.Cancelled;

    internal bool IsActive => !string.IsNullOrWhiteSpace(PropertyName) && (!RequiresValues || Values.Count > 0);
}
