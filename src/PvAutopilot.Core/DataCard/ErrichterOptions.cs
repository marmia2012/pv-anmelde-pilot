namespace PvAutopilot.Core.DataCard;

/// <summary>
/// Anlagenerrichter der Instanz (in der Regel der Solarteur selbst). Gilt für jeden Vorgang,
/// sofern das CRM am Vorgang keinen abweichenden Errichter liefert.
/// </summary>
public sealed class ErrichterOptions
{
    public const string SectionName = "Errichter";

    public string Firma { get; set; } = string.Empty;
    public string Ort { get; set; } = string.Empty;

    /// <summary>Eintragungsnummer im Installateurverzeichnis.</summary>
    public string Eintragungsnummer { get; set; } = string.Empty;

    /// <summary>Netzbetreiber, bei dem der Errichter eingetragen ist.</summary>
    public string EingetragenBeiNetzbetreiber { get; set; } = string.Empty;

    /// <summary>Kontakt des Errichters für die Formulare (E.3, E.8); leer = Felder bleiben leer. Gilt für den Errichter der Instanz und für einen Override am Deal mit derselben Firma, nicht für fremde Firmen.</summary>
    public string Strasse { get; set; } = string.Empty;
    public string PlzOrt { get; set; } = string.Empty;
    public string Telefon { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;

    /// <summary>
    /// Ansprechperson des Errichters für das Portal Netze Duisburg (Dialog „Anlagenerrichter“); leer = fehlt (dann bricht
    /// die Portal-Klickstrecke vor dem Login ab). Gilt wie die Kontaktfelder nur für den Errichter der Instanz bzw. einen
    /// Override am Deal mit derselben Firma.
    /// </summary>
    public string AnsprechpartnerAnrede { get; set; } = string.Empty;
    public string AnsprechpartnerVorname { get; set; } = string.Empty;
    public string AnsprechpartnerNachname { get; set; } = string.Empty;

    /// <summary>
    /// Unterschrift des Errichters als Bild (PNG/JPEG) für die Unterschriftsfelder des Errichters bzw. Fachplaners. Pfad einer Datei
    /// (z. B. auf dem Railway-Volume) <b>oder</b> Base64-Inhalt; die Datei hat Vorrang. Beides nur über Umgebungsvariablen
    /// (<c>Errichter__UnterschriftBildPfad</c> / <c>Errichter__UnterschriftBildBase64</c>), nie im Repo. Leer = Felder bleiben leer.
    /// </summary>
    public string UnterschriftBildPfad { get; set; } = string.Empty;
    public string UnterschriftBildBase64 { get; set; } = string.Empty;

    /// <summary><c>null</c>, solange Firma oder Ort nicht konfiguriert sind.</summary>
    public Anlagenerrichter? ToErrichter() =>
        string.IsNullOrWhiteSpace(Firma) || string.IsNullOrWhiteSpace(Ort)
            ? null
            : new Anlagenerrichter(Firma.Trim(), Ort.Trim(), NullIfEmpty(Eintragungsnummer), NullIfEmpty(EingetragenBeiNetzbetreiber),
                NullIfEmpty(Strasse), NullIfEmpty(PlzOrt), NullIfEmpty(Telefon), NullIfEmpty(Email),
                NullIfEmpty(AnsprechpartnerAnrede), NullIfEmpty(AnsprechpartnerVorname), NullIfEmpty(AnsprechpartnerNachname));

    /// <summary>
    /// Kontaktfelder und Ansprechperson für einen am Deal überschriebenen Errichter: Ist er die Firma der Instanz (getrimmt,
    /// Groß/klein egal), bekommt er Kontakt und Ansprechperson der Instanz; bei einer fremden Firma bleiben sie leer – der
    /// Instanz-Kontakt gehört nicht zu ihr.
    /// </summary>
    public Anlagenerrichter WithContact(Anlagenerrichter errichter) => IsInstanceFirm(errichter.Firma)
        ? errichter with
        {
            Strasse = NullIfEmpty(Strasse),
            PlzOrt = NullIfEmpty(PlzOrt),
            Telefon = NullIfEmpty(Telefon),
            Email = NullIfEmpty(Email),
            AnsprechpartnerAnrede = NullIfEmpty(AnsprechpartnerAnrede),
            AnsprechpartnerVorname = NullIfEmpty(AnsprechpartnerVorname),
            AnsprechpartnerNachname = NullIfEmpty(AnsprechpartnerNachname),
        }
        : errichter with
        {
            Strasse = null, PlzOrt = null, Telefon = null, Email = null,
            AnsprechpartnerAnrede = null, AnsprechpartnerVorname = null, AnsprechpartnerNachname = null,
        };

    private bool IsInstanceFirm(string firma) =>
        !string.IsNullOrWhiteSpace(Firma) && string.Equals(firma?.Trim(), Firma.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
