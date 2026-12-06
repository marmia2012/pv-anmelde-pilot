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

    /// <summary>Kontakt des Errichters für die Formulare (E.3, E.8); leer = Felder bleiben leer. Gilt immer, auch bei Errichter-Override am Deal.</summary>
    public string Strasse { get; set; } = string.Empty;
    public string PlzOrt { get; set; } = string.Empty;
    public string Telefon { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;

    /// <summary><c>null</c>, solange Firma oder Ort nicht konfiguriert sind.</summary>
    public Anlagenerrichter? ToErrichter() =>
        string.IsNullOrWhiteSpace(Firma) || string.IsNullOrWhiteSpace(Ort)
            ? null
            : new Anlagenerrichter(Firma.Trim(), Ort.Trim(), NullIfEmpty(Eintragungsnummer), NullIfEmpty(EingetragenBeiNetzbetreiber),
                NullIfEmpty(Strasse), NullIfEmpty(PlzOrt), NullIfEmpty(Telefon), NullIfEmpty(Email));

    /// <summary>Setzt die Kontaktfelder der Instanz auf einen (ggf. am Deal überschriebenen) Errichter.</summary>
    public Anlagenerrichter WithContact(Anlagenerrichter errichter) => errichter with
    {
        Strasse = NullIfEmpty(Strasse),
        PlzOrt = NullIfEmpty(PlzOrt),
        Telefon = NullIfEmpty(Telefon),
        Email = NullIfEmpty(Email),
    };

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
