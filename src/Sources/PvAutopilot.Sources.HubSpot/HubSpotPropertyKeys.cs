namespace PvAutopilot.Sources.HubSpot;

/// <summary>
/// Fachliche Schlüssel in <see cref="HubSpotOptions.Properties"/>. Der interne HubSpot-Name steht nur in der Konfiguration.
/// Adressen: getrennte Felder (Straße, Hausnummer, PLZ, Ort) haben Vorrang vor der einzeiligen Adresse.
/// </summary>
public static class HubSpotPropertyKeys
{
    // Kunde (Vertragspartner)
    public const string KundeAnrede = nameof(KundeAnrede);
    public const string KundeVorname = nameof(KundeVorname);
    public const string KundeNachname = nameof(KundeNachname);
    public const string KundeEmail = nameof(KundeEmail);
    public const string KundeTelefon = nameof(KundeTelefon);
    public const string KundeIban = nameof(KundeIban);
    public const string KundeSteuernummer = nameof(KundeSteuernummer);
    public const string KundeGeburtsdatum = nameof(KundeGeburtsdatum);
    public const string KundeStrasse = nameof(KundeStrasse);
    public const string KundeHausnummer = nameof(KundeHausnummer);
    public const string KundePlz = nameof(KundePlz);
    public const string KundeOrt = nameof(KundeOrt);
    public const string KundeAdresse = nameof(KundeAdresse);

    // Anlagenbetreiber, nur wenn abweichend vom Kunden
    public const string BetreiberVorname = nameof(BetreiberVorname);
    public const string BetreiberNachname = nameof(BetreiberNachname);

    // Anlagenort, nur wenn abweichend von der Kundenadresse
    public const string AnlageStrasse = nameof(AnlageStrasse);
    public const string AnlageHausnummer = nameof(AnlageHausnummer);
    public const string AnlagePlz = nameof(AnlagePlz);
    public const string AnlageOrt = nameof(AnlageOrt);
    public const string AnlageAdresse = nameof(AnlageAdresse);

    // Anlage und Netzanschluss
    public const string ReonicProjectId = nameof(ReonicProjectId);
    public const string Einspeiseart = nameof(Einspeiseart);
    public const string NhSicherungAmpere = nameof(NhSicherungAmpere);
    public const string BestandsanlageVorhanden = nameof(BestandsanlageVorhanden);
    public const string TerminElektroinstallation = nameof(TerminElektroinstallation);
    public const string TerminDachmontage = nameof(TerminDachmontage);

    // MaStR-Login des Kunden (lesen, HubSpotMastrCredentialStore)
    public const string MastrBenutzername = nameof(MastrBenutzername);
    public const string MastrPasswort = nameof(MastrPasswort);

    // Status-Spiegel am Deal (schreiben, HubSpotStatusSink)
    public const string Status = nameof(Status);
    public const string Netzbetreiber = nameof(Netzbetreiber);
    public const string Fehlertext = nameof(Fehlertext);
    public const string MastrNummerAnlage = nameof(MastrNummerAnlage);
    public const string MastrNummerSpeicher = nameof(MastrNummerSpeicher);

    // Auftrag aus Reonic nach der Unterschrift (schreiben, HubSpotOrderSink; docs/konzept/reonic-hubspot-auftrag.md)
    public const string AuftragUnterschriftsdatum = nameof(AuftragUnterschriftsdatum);
    public const string AuftragKwp = nameof(AuftragKwp);
    public const string AuftragModule = nameof(AuftragModule);
    public const string AuftragWechselrichter = nameof(AuftragWechselrichter);
    public const string AuftragWrLeistungKw = nameof(AuftragWrLeistungKw);
    public const string AuftragSpeicherVorhanden = nameof(AuftragSpeicherVorhanden);
    public const string AuftragSpeicher = nameof(AuftragSpeicher);
    public const string AuftragSpeicherKwh = nameof(AuftragSpeicherKwh);
    public const string AuftragWallboxVorhanden = nameof(AuftragWallboxVorhanden);
    public const string AuftragWallbox = nameof(AuftragWallbox);
    public const string AuftragWallboxKw = nameof(AuftragWallboxKw);

    // Lesbare NAB-Datenkarte bei der Auftragsübernahme (schreiben, HubSpotOrderSink.PublishNabCardAsync)
    public const string NabDatenkarte = nameof(NabDatenkarte);
    public const string NabStatus = nameof(NabStatus);
    public const string NabFehlendeDaten = nameof(NabFehlendeDaten);
    public const string NabZuletztAktualisiert = nameof(NabZuletztAktualisiert);

    // Angebotslinks bei „Detailplanung fertig“ (schreiben am Deal, HubSpotOrderSink.PublishOfferLinksAsync)
    public const string ReonicAngebotExtern = nameof(ReonicAngebotExtern);
    public const string ReonicAngebotIntern = nameof(ReonicAngebotIntern);

    /// <summary>Von HubSpot vorgegebene Property (kein Kundenfeld): Inhaber des Deals, Ziel für Aufgaben.</summary>
    public const string HubSpotOwnerId = "hubspot_owner_id";

    // Errichter-Override je Deal (sonst Sektion Errichter der Instanz)
    public const string ErrichterFirma = nameof(ErrichterFirma);
    public const string ErrichterOrt = nameof(ErrichterOrt);
    public const string ErrichterEintragungsnummer = nameof(ErrichterEintragungsnummer);
    public const string ErrichterNetzbetreiber = nameof(ErrichterNetzbetreiber);

    /// <summary>
    /// Schlüssel, die in <see cref="HubSpotOptions.ContactProperties"/> (Kontakt statt Deal) stehen dürfen: die Kunde*-Werte
    /// der Datenkarte und der MaStR-Login (<see cref="HubSpotMastrCredentialStore"/>).
    /// </summary>
    public static readonly IReadOnlyList<string> ContactKeys =
    [
        KundeAnrede, KundeVorname, KundeNachname, KundeEmail, KundeTelefon, KundeIban, KundeSteuernummer, KundeGeburtsdatum,
        KundeStrasse, KundeHausnummer, KundePlz, KundeOrt, KundeAdresse,
        MastrBenutzername, MastrPasswort,
    ];

    /// <summary>
    /// Schlüssel, die in <see cref="HubSpotOptions.DealProperties"/> (verknüpfter Deal statt Arbeitsobjekt) stehen dürfen:
    /// alle Datenkarten-Schlüssel und der MaStR-Login.
    /// </summary>
    public static IReadOnlyList<string> DealKeys => [.. DataCardKeys, MastrBenutzername, MastrPasswort];

    /// <summary>Alle Schlüssel, die beim Lesen des Objekts für die NAB-Datenkarte abgefragt werden.</summary>
    public static readonly IReadOnlyList<string> DataCardKeys =
    [
        KundeAnrede, KundeVorname, KundeNachname, KundeEmail, KundeTelefon, KundeIban, KundeSteuernummer, KundeGeburtsdatum,
        KundeStrasse, KundeHausnummer, KundePlz, KundeOrt, KundeAdresse,
        BetreiberVorname, BetreiberNachname,
        AnlageStrasse, AnlageHausnummer, AnlagePlz, AnlageOrt, AnlageAdresse,
        ReonicProjectId, Einspeiseart, NhSicherungAmpere, BestandsanlageVorhanden,
        TerminElektroinstallation, TerminDachmontage,
        ErrichterFirma, ErrichterOrt, ErrichterEintragungsnummer, ErrichterNetzbetreiber,
    ];
}
