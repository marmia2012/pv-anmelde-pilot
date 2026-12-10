using PvAutopilot.Core.Datasheets;
using PvAutopilot.Core.Logging;

namespace PvAutopilot.Core.DataCard;

/// <summary>
/// NAB-Datenkarte: alle Daten, die für Netzanmeldung, Inbetriebnahme, Zählerwechsel und MaStR
/// gebraucht werden – aggregiert aus CRM (HubSpot), Planung (Reonic) und Dokumentenablage (SharePoint).
/// Wird als JSON in der Prozess-DB gespeichert.
/// </summary>
public sealed record NabDataCard
{
    public required Person Anlagenbetreiber { get; init; }

    /// <summary>
    /// Anschrift des Anlagenbetreibers (Formulare: Anschlussnehmer/Anlagenbetreiber). Der Aggregator füllt sie immer
    /// (Fallback <see cref="Anlagenadresse"/>); <c>null</c> nur bei Datenkarten aus der Zeit vor diesem Feld.
    /// Straße und Hausnummer sind über <see cref="PostalAddress"/> als personenbezogen markiert.
    /// </summary>
    public PostalAddress? Betreiberadresse { get; init; }

    public required PostalAddress Anlagenadresse { get; init; }
    public required Anlagenerrichter Errichter { get; init; }

    public Einspeiseart Einspeiseart { get; init; } = Einspeiseart.Teileinspeisung;
    public int NhSicherungAmpere { get; init; } = 63;
    public DateOnly? Installationstermin { get; init; }

    /// <summary>Führende Quelle ist die Planung (Reonic-Checkliste), nicht das CRM.</summary>
    public Installationsart Installationsart { get; init; } = Installationsart.Neuerrichtung;

    public bool BestandsanlageVorhanden => Installationsart == Installationsart.Erweiterung;

    [PersonalData] public string? Hauptzaehlernummer { get; init; }
    public bool Kaskadenschaltung { get; init; }
    public IReadOnlyList<Zaehler> Zaehler { get; init; } = [];

    public IReadOnlyList<ModulPosition> Module { get; init; } = [];
    public IReadOnlyList<WechselrichterPosition> Wechselrichter { get; init; } = [];
    public Batteriespeicher? Speicher { get; init; }
    public Wallbox? Wallbox { get; init; }

    /// <summary>Netzbetreiberneutraler Wert; die Zuordnung zur Formularnummer liegt im Netzbetreiber-Adapter.</summary>
    public string? Messkonzept { get; init; }

    [PersonalData] public string? MesskonzeptBemerkung { get; init; }

    /// <summary>Vorhandene Zählernummer der Wärmepumpe (Kaskade), aus der Reonic-Checkliste. Optional (ältere Datenkarten).</summary>
    [PersonalData] public string? WaermepumpeZaehlernummer { get; init; }

    public IReadOnlyList<DocumentRef> Dokumente { get; init; } = [];

    public decimal GesamtleistungKwp => Module.Sum(m => m.LeistungWp * m.Anzahl) / 1000m;
    public decimal WechselrichterLeistungKw => Wechselrichter.Sum(w => w.LeistungW * w.Anzahl) / 1000m;
}

/// <summary>Steuernummer und Geburtsdatum werden vorerst nur durchgereicht (die MaStR-Klickstrecke nutzt sie später).</summary>
public sealed record Person(
    [property: PersonalData] string? Anrede,
    [property: PersonalData] string Vorname,
    [property: PersonalData] string Nachname,
    [property: PersonalData] string? Email,
    [property: PersonalData] string? Telefon,
    [property: PersonalData] string? Iban,
    [property: PersonalData] string? Steuernummer = null,
    [property: PersonalData] DateOnly? Geburtsdatum = null);

/// <summary>PLZ und Ort bleiben lesbar (für die Netzbetreiber-Ermittlung im Log), Straße wird maskiert.</summary>
public sealed record PostalAddress(
    [property: PersonalData] string Strasse,
    [property: PersonalData] string Hausnummer,
    string Plz,
    string Ort);

/// <summary>
/// Kontaktfelder (Strasse, PlzOrt, Telefon, Email) und Ansprechperson (Anrede, Vorname, Nachname) sind optional;
/// ältere gespeicherte Datenkarten ohne diese Felder bleiben lesbar.
/// </summary>
public sealed record Anlagenerrichter(
    string Firma,
    string Ort,
    string? Eintragungsnummer,
    string? EingetragenBeiNetzbetreiber,
    string? Strasse = null,
    string? PlzOrt = null,
    string? Telefon = null,
    string? Email = null,
    [property: PersonalData] string? AnsprechpartnerAnrede = null,
    [property: PersonalData] string? AnsprechpartnerVorname = null,
    [property: PersonalData] string? AnsprechpartnerNachname = null);

/// <summary>Ein Zähler, an dem etwas passiert (Tausch, Abmeldung, Neusetzung …). Zählernummer fehlt bei Neusetzung.</summary>
public sealed record Zaehler(
    [property: PersonalData] string? Zaehlernummer,
    ZaehlerwechselTyp Wechseltyp,
    string? LageVerbrauchsstelle,
    [property: PersonalData] string? BezeichnungVerbrauchsstelle,
    string? Einbauort,
    Zaehlerbauform? Bauform)
{
    public bool Abmelden => Wechseltyp == ZaehlerwechselTyp.Ausbau;
}

public sealed record ModulPosition(string Hersteller, string Modell, decimal LeistungWp, decimal Anzahl);

/// <summary>
/// Wechselrichter. Die Parameter ab <see cref="Datenblatt"/> sind optional (gespeicherte Datenkarten ohne sie bleiben lesbar):
/// <see cref="Datenblatt"/> ist das Reonic-Datenblatt des Produkts, <see cref="WerteHerkunft"/> sagt, ob die Datenblattwerte
/// per KI gelesen oder manuell korrigiert sind. <see cref="ScheinleistungKva"/> und <see cref="Phasen"/> kommen sonst aus dem
/// Katalog; das Datenblatt füllt sie nur, wenn sie leer sind. <see cref="ZerezId"/> ist die ZEREZ-ID (Einheiten-Code) aus Reonic;
/// Scheinleistung und Bemessungsstrom folgen der Rangfolge ZEREZ → Katalog → KI-Datenblatt.
/// </summary>
public sealed record WechselrichterPosition(
    string Hersteller,
    string Modell,
    string? Bezeichnung,
    decimal LeistungW,
    decimal Anzahl,
    decimal? ScheinleistungKva,
    int? Phasen = null,
    DocumentRef? Datenblatt = null,
    decimal? BemessungsstromA = null,
    decimal? Verschiebungsfaktor = null,
    decimal? UGroesserV = null,
    DatasheetOrigin? WerteHerkunft = null,
    string? ZerezId = null);

/// <summary>
/// <see cref="KapazitaetKwh"/> ist die Nennkapazität laut Katalog. Die Parameter ab <see cref="Datenblatt"/> sind optional und
/// kommen aus dem Datenblatt (<see cref="NutzbareKapazitaetKwh"/> für E.3 und MaStR); <see cref="Kopplung"/> füllt das
/// Datenblatt nur, wenn sie leer ist. <see cref="Phasen"/>, Leistungswerte und <see cref="Verschiebungsfaktor"/> gehören
/// zum Umrichter des Speichersystems. <see cref="ZerezId"/> ist die ZEREZ-ID (Einheiten-Code) aus Reonic; die Leistungs- und
/// Stromwerte folgen der Rangfolge ZEREZ → Katalog → KI-Datenblatt.
/// </summary>
public sealed record Batteriespeicher(
    string Hersteller,
    string Modell,
    decimal KapazitaetKwh,
    Speicherkopplung? Kopplung,
    DocumentRef? Datenblatt = null,
    decimal? NutzbareKapazitaetKwh = null,
    int? Phasen = null,
    bool? Inselnetzfaehig = null,
    string? UmrichterHersteller = null,
    string? UmrichterTyp = null,
    decimal? ScheinleistungKva = null,
    decimal? WirkleistungKw = null,
    decimal? BemessungsstromA = null,
    decimal? Verschiebungsfaktor = null,
    DatasheetOrigin? WerteHerkunft = null,
    string? ZerezId = null);

/// <summary><see cref="ZerezId"/>: optional (nicht jede Wallbox hat eine); wird nur übernommen, nicht im Register gelesen.</summary>
public sealed record Wallbox(string Hersteller, string Modell, decimal LeistungKw, decimal Anzahl = 1, string? ZerezId = null);

/// <summary>
/// Verweis auf ein Dokument in einer Quelle (z. B. Reonic-Datei, SharePoint-Item, HubSpot-Datei).
/// <see cref="Reference"/> kann eine signierte URL auf Kundenfotos sein, <see cref="FileName"/> den Kundennamen enthalten
/// (z. B. „Vollmacht Mustermann.pdf“); beide werden deshalb im Log maskiert.
/// </summary>
public sealed record DocumentRef(
    DocumentKind Kind,
    string Source,
    [property: PersonalData] string Reference,
    [property: PersonalData] string FileName);

public enum Einspeiseart { Teileinspeisung, Volleinspeisung }

public enum Installationsart { Neuerrichtung, Erweiterung }

public enum Zaehlerbauform { DreiPunkt, Ehz }

public enum ZaehlerwechselTyp
{
    TauschZweirichtungszaehler,
    Ausbau,
    Neusetzung,
    UmbauKaskade,
    KeinWechsel,
}

public enum Speicherkopplung { Ac, Dc }

public enum DocumentKind
{
    Schaltplan,
    FotoHauptzaehler,
    FotoZaehlerschrank,
    FotoHausanschlusskasten,
    Datenblatt,
    Einheitenzertifikat,
    NaSchutzZertifikat,

    /// <summary>Auszug aus dem Prüfbericht zum NA-Schutz (VDE-AR-N 4105, Vordruck E.7), Herstellerdokument.</summary>
    NaSchutzPruefbericht,
    EvuVollmacht,
    Lageplan,
    Einspeisezusage,
    Sonstiges,

    /// <summary>
    /// Unterschriebenes Auftrags-PDF aus der Planungssoftware (Reonic <c>signedPdfUrl</c>). Am Ende angehängt, damit
    /// gespeicherte Zahlenwerte der übrigen Arten gleich bleiben.
    /// </summary>
    Auftrag,
}
