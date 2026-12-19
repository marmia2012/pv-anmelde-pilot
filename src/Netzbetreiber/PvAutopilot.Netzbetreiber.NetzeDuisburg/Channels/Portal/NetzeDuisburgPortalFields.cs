using System.Globalization;
using System.Text.RegularExpressions;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Logging;
using PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms;

namespace PvAutopilot.Netzbetreiber.NetzeDuisburg.Channels;

/// <summary>
/// Pflichtwerte für das Portal fehlen oder lassen sich nicht herauslösen. Die Meldung nennt nur Feldnamen, nie Werte.
/// Der Ablauf behandelt sie wie jeden Fehler vor dem Absenden (Probelauf: technisch; Versand: nicht versendet).
/// </summary>
public sealed class PortalDataException(IReadOnlyList<string> missingFields)
    : Exception($"Portal Netze Duisburg: Pflichtwerte fehlen ({string.Join(", ", missingFields)}).")
{
    /// <summary>Feldnamen wie <c>Errichter.Plz</c>, ohne Werte.</summary>
    public IReadOnlyList<string> MissingFields { get; } = missingFields;
}

/// <summary>Adressblock im Portal: PLZ (Feld „PLZ / Ort“), Straße, Hausnummer.</summary>
public sealed record PortalAddress(
    string Plz,
    [property: PersonalData] string Strasse,
    [property: PersonalData] string Hausnummer)
{
    public override string ToString() => nameof(PortalAddress);
}

/// <summary>
/// Person in einem Portal-Dialog. <see cref="Anrede"/> ist der Optionstext im Portal (leer = keine Auswahl).
/// Leere Strings bedeuten „nicht ausfüllen“.
/// </summary>
public sealed record PortalPerson(
    string Anrede,
    [property: PersonalData] string Vorname,
    [property: PersonalData] string Nachname,
    [property: PersonalData] string Telefon,
    [property: PersonalData] string Email,
    PortalAddress Adresse)
{
    public override string ToString() => nameof(PortalPerson);
}

/// <summary>Seite „Anlage“. <see cref="Einspeisung"/> und <see cref="Messkonzept"/> sind Optionstexte (leer = keine Auswahl).</summary>
public sealed record PortalAnlage(
    PortalAddress Adresse,
    [property: PersonalData] string Zaehlernummer,
    string Einspeisung,
    string Erzeugungsleistung,
    string Messkonzept,
    string? Kommentar = null)
{
    public override string ToString() => nameof(PortalAnlage);
}

/// <summary>Dialog „Anlagenerrichter“: Firma, Rechtsform (Optionstext, leer = keine Auswahl) und Ansprechperson.</summary>
public sealed record PortalErrichter(string Firma, string Rechtsform, PortalPerson Ansprechpartner)
{
    public override string ToString() => nameof(PortalErrichter);
}

/// <summary>
/// Alle Werte der Netzanmeldung im Portal, je Feld ein String. Entsteht ohne Browser aus der Datenkarte
/// (<see cref="NetzeDuisburgPortalFields.Map"/>). Enthält personenbezogene Daten – nie loggen; <c>ToString</c> nennt nur den Typ.
/// </summary>
public sealed record PortalApplication(
    PortalAnlage Anlage,
    PortalPerson Anschlussnehmer,
    PortalPerson Anlagenbetreiber,
    PortalErrichter Errichter)
{
    /// <summary>Namen der Felder, die leer bleiben (für das Debug-Log, ohne Werte).</summary>
    public IReadOnlyList<string> EmptyFields()
    {
        var empty = new List<string>();
        void Check(string name, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                empty.Add(name);
        }
        void CheckAddress(string prefix, PortalAddress a)
        {
            Check($"{prefix}.Plz", a.Plz);
            Check($"{prefix}.Strasse", a.Strasse);
            Check($"{prefix}.Hausnummer", a.Hausnummer);
        }
        void CheckPerson(string prefix, PortalPerson p)
        {
            Check($"{prefix}.Anrede", p.Anrede);
            Check($"{prefix}.Vorname", p.Vorname);
            Check($"{prefix}.Nachname", p.Nachname);
            Check($"{prefix}.Telefon", p.Telefon);
            Check($"{prefix}.Email", p.Email);
            CheckAddress(prefix, p.Adresse);
        }

        CheckAddress("Anlage", Anlage.Adresse);
        Check("Anlage.Zaehlernummer", Anlage.Zaehlernummer);
        Check("Anlage.Einspeisung", Anlage.Einspeisung);
        Check("Anlage.Erzeugungsleistung", Anlage.Erzeugungsleistung);
        Check("Anlage.Messkonzept", Anlage.Messkonzept);
        CheckPerson("Anschlussnehmer", Anschlussnehmer);
        CheckPerson("Anlagenbetreiber", Anlagenbetreiber);
        Check("Errichter.Firma", Errichter.Firma);
        Check("Errichter.Rechtsform", Errichter.Rechtsform);
        CheckPerson("Errichter", Errichter.Ansprechpartner);
        return empty;
    }

    public override string ToString() => nameof(PortalApplication);
}

/// <summary>
/// Feldzuordnung Datenkarte → Portal Netze Duisburg, ohne Browser (Tabelle in <c>docs/konzept/netze-duisburg-adapter.md</c>).
/// <list type="bullet">
/// <item>Erzeugungsleistung = Wechselrichter-Leistung in kW (nicht kWp), deutsch, ohne überflüssige Nachkommastellen.</item>
/// <item>Anschlussnehmer und Anlagenbetreiber = Kunde mit Betreiberadresse, sonst Anlagenadresse (wie E.1).</item>
/// <item>Errichter: Rechtsform aus dem Ende der Firma, PLZ aus <c>PlzOrt</c>, Straße/Hausnummer aus <c>Strasse</c>,
/// Ansprechperson aus der Instanz.</item>
/// <item>„Antrag auf Zählermontage“ wird nie gewählt – dafür gibt es kein Feld.</item>
/// </list>
/// </summary>
internal static class NetzeDuisburgPortalFields
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>Rechtsformen, längste zuerst („GmbH &amp; Co. KG“ vor „KG“, „UG (haftungsbeschränkt)“ vor „UG“).</summary>
    internal static readonly IReadOnlyList<string> Rechtsformen =
        new[] { "GmbH & Co. KG", "GmbH", "UG (haftungsbeschränkt)", "UG", "AG", "KG", "OHG", "GbR", "e.K." }
            .OrderByDescending(r => r.Length).ToList();

    /// <summary>Fünfstellige PLZ am Anfang von „PLZ Ort“.</summary>
    private static readonly Regex PlzPattern = new(@"^\s*(?<plz>\d{5})(?!\d)", RegexOptions.CultureInvariant);

    /// <summary>
    /// „Straße Hausnummer“: Die Hausnummer ist das letzte Token mit Ziffer am Ende, mit Zusatz (<c>12a</c>, <c>12 a</c>,
    /// <c>12-14</c>, <c>12/1</c>). Die Straße darf selbst Ziffern enthalten („Straße des 17. Juni 5“).
    /// </summary>
    private static readonly Regex StrassePattern = new(
        @"^\s*(?<strasse>.*?\S)\s+(?<nr>\d+(?:\s?[A-Za-z])?(?:\s*[-/]\s*\d+(?:\s?[A-Za-z])?)?)\s*$",
        RegexOptions.CultureInvariant);

    /// <exception cref="PortalDataException">Pflichtwerte fehlen; die Meldung nennt nur Feldnamen.</exception>
    public static PortalApplication Map(NabDataCard card)
    {
        var missing = new List<string>();

        var anlageAdresse = Address("Anlage", card.Anlagenadresse, missing);
        var betreiberAdresse = Address("Anlagenbetreiber", card.Betreiberadresse ?? card.Anlagenadresse, missing);

        // Erzeugungsleistung ist Pflicht im Portal: ohne Wechselrichter-Leistung kein Antrag.
        var erzeugungsleistung = card.WechselrichterLeistungKw > 0
            ? card.WechselrichterLeistungKw.ToString("0.###", German)
            : string.Empty;
        if (erzeugungsleistung.Length == 0)
            missing.Add("Anlage.Erzeugungsleistung");

        var anlage = new PortalAnlage(
            anlageAdresse,
            Clean(card.Hauptzaehlernummer),
            Option(NetzeDuisburgSelectors.Optionen.Einspeisung, card.Einspeiseart),
            erzeugungsleistung,
            NetzeDuisburgMesskonzepte.Nummer(card.Messkonzept) is { } nummer
                ? Option(NetzeDuisburgSelectors.Optionen.Messkonzept, nummer)
                : string.Empty,
            // Kommentarfeld des Portals (Selektor: Nachaufnahme): derselbe Hinweis wie in „Bemerkungen des Installateurs“.
            NetzeDuisburgFormGenerator.InstallateurBemerkung(card, fertigmeldung: false));

        var kunde = card.Anlagenbetreiber;
        var betreiber = new PortalPerson(
            Anrede(kunde.Anrede), Clean(kunde.Vorname), Clean(kunde.Nachname), Clean(kunde.Telefon), Clean(kunde.Email),
            betreiberAdresse);

        var errichter = Errichter(card.Errichter, missing);

        if (missing.Count > 0)
            throw new PortalDataException(missing);

        // Anschlussnehmer (Eigentümer) = Anlagenbetreiber mit derselben Adresse (Beschluss 06.12.2026, wie E.1).
        return new PortalApplication(anlage, betreiber, betreiber, errichter);
    }

    private static PortalErrichter Errichter(Anlagenerrichter errichter, List<string> missing)
    {
        var plz = errichter.PlzOrt is { } plzOrt && PlzPattern.Match(plzOrt) is { Success: true } m ? m.Groups["plz"].Value : null;
        if (plz is null)
            missing.Add("Errichter.Plz");

        var (strasse, hausnummer) = SplitStrasse(errichter.Strasse);
        if (strasse is null)
            missing.Add("Errichter.Strasse");
        if (hausnummer is null)
            missing.Add("Errichter.Hausnummer");

        var vorname = Clean(errichter.AnsprechpartnerVorname);
        var nachname = Clean(errichter.AnsprechpartnerNachname);
        if (vorname.Length == 0)
            missing.Add("Errichter.AnsprechpartnerVorname");
        if (nachname.Length == 0)
            missing.Add("Errichter.AnsprechpartnerNachname");

        var person = new PortalPerson(
            Anrede(errichter.AnsprechpartnerAnrede), vorname, nachname, Clean(errichter.Telefon), Clean(errichter.Email),
            new PortalAddress(plz ?? string.Empty, strasse ?? string.Empty, hausnummer ?? string.Empty));
        // Rechtsform → Optionstext im Portal; nicht aufgenommen (Nachaufnahme) → keine Auswahl.
        var rechtsform = Rechtsform(errichter.Firma);
        var rechtsformOption = rechtsform.Length == 0 ? string.Empty : Option(NetzeDuisburgSelectors.Optionen.Rechtsform, rechtsform);
        return new PortalErrichter(Clean(errichter.Firma), rechtsformOption, person);
    }

    /// <summary>Längste passende Rechtsform am Ende der Firma (Groß/klein egal); keine → leer. Fachwert, nicht der Optionstext.</summary>
    internal static string Rechtsform(string? firma)
    {
        var name = Clean(firma);
        foreach (var rechtsform in Rechtsformen)
        {
            if (name.Equals(rechtsform, StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(" " + rechtsform, StringComparison.OrdinalIgnoreCase))
                return rechtsform;
        }
        return string.Empty;
    }

    /// <summary>
    /// „Straße Hausnummer“ → Teile; Hausnummer <c>null</c>, wenn keine am Ende steht. Ein Komma (z. B. „Werkstraße 5,
    /// Halle 3“) gilt als nicht eindeutig: keine Hausnummer, damit der Pflichtfehler greift statt einer falschen Nummer.
    /// (Der Adress-Parser des HubSpot-Adapters ist bewusst nicht referenziert: Netzbetreiber und Datenquellen bleiben entkoppelt.)
    /// </summary>
    internal static (string? Strasse, string? Hausnummer) SplitStrasse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Contains(',') || StrassePattern.Match(value) is not { Success: true } m)
            return (string.IsNullOrWhiteSpace(value) ? null : value.Trim(), null);
        return (m.Groups["strasse"].Value.Trim(), m.Groups["nr"].Value.Trim());
    }

    private static PortalAddress Address(string prefix, PostalAddress address, List<string> missing)
    {
        var result = new PortalAddress(Clean(address.Plz), Clean(address.Strasse), Clean(address.Hausnummer));
        if (result.Plz.Length == 0)
            missing.Add($"{prefix}.Plz");
        if (result.Strasse.Length == 0)
            missing.Add($"{prefix}.Strasse");
        if (result.Hausnummer.Length == 0)
            missing.Add($"{prefix}.Hausnummer");
        return result;
    }

    private static string Anrede(string? anrede) =>
        anrede is { } a && NetzeDuisburgSelectors.Optionen.Anrede.TryGetValue(a.Trim(), out var option) ? option : string.Empty;

    private static string Option<TKey>(IReadOnlyDictionary<TKey, string> options, TKey key) where TKey : notnull =>
        options.TryGetValue(key, out var option) ? option.Trim() : string.Empty;

    private static string Clean(string? value) => value?.Trim() ?? string.Empty;
}
