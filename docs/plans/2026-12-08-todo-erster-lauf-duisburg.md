# To-do: erster Lauf Netze Duisburg (Stand 08.12.2026)

Abschluss von Plan [2026-12-06-netze-duisburg-netzanmeldung-komplett.md](2026-12-06-netze-duisburg-netzanmeldung-komplett.md), Schritt 4 („To-do-Liste für Martin“). Grundlage ist der Code in PR #4 inklusive Portal-Klickstrecke (PR #5).

> **Nach Termin 5 (09.12.):** Arbeitsobjekt wird das HubSpot-Projekt statt des Deals, die NAB-Karte am Deal entfällt, und ZEREZ-ID ersetzt die Datenblätter. Block 2 und Block 6 gelten deshalb nur noch eingeschränkt. Die neuen Pakete und ihre Reihenfolge bis zu den Testläufen ab ca. 16.12. stehen in [2026-12-09-aenderungen-termin-5.md](2026-12-09-aenderungen-termin-5.md).

Reihenfolge = Abhängigkeit: Jeder Block setzt die vorherigen voraus. Schlüssel und Wirkung stehen in [konfiguration.md](../konfiguration.md), die Railway-Vorlage in [.env.example](../../config/instances/reinsolar/.env.example).

## 1. Code übernehmen (Martin)

- [ ] [PR #4](https://github.com/marmia2012/pv-anmelde-pilot/pull/4) prüfen und auf `main` mergen. Er enthält jetzt auch die Portal-Klickstrecke (PR #5).

## 2. Lokal: HubSpot-Zuordnung (A6)

Stand 08.12.: Der Token ist eingetragen, die Struktur ist gelesen. Die Zuordnung steht in `instance.json` ([Plan](2026-12-08-hubspot-zuordnung-kontakt.md)):

- Start-Stage „Termine an Kunde gesendet“ (`1439058114`, Umsetzungs-Pipeline)
- Am Deal: `reonic_projekt_id`, `elektroinstallation`, `dachmontage`, `pv_gesamtleistung_kwp`
- Die Kundendaten kommen vom verknüpften Kontakt. Die Anlagenadresse ist die Kontaktadresse, solange es am Deal keine eigene gibt.
- Keine Storno-Regel (Entscheidung 08.12.)

Offen:

- [x] ~~Scope `crm.objects.contacts.read` am Token ergänzen~~ (09.12.). Offen ist nur noch optional `crm.objects.owners.read`.
- [x] ~~Kontakt-Properties prüfen~~ (09.12.): Alle Standardnamen sind vorhanden. Telefon ist `phone`. Ältere Kontakte haben PLZ/Ort teils nur in `address`, neue meist getrennt.
- [x] **MaStR-Login liegt am Kontakt** (`mstr__benutzername`, `mstr___passwort`): Der Autopilot liest ihn seit 09.12. vom Kontakt (Branch `feature/nab-card-transfer`), neuer Lauf über `checklist` „MStR registriert“. Stand 09.12. ist der Login bei keinem Kontakt gefüllt.
- [ ] Properties, die Michael noch anlegen muss, stehen in Block 6. Bis dahin bleiben die Felder leer, und die zugehörigen Trigger sind inaktiv.
- [ ] Zur Kenntnis: Die Start-Stage kann vor dem Eingang der Vollmacht liegen. Dann gibt es eine Aufgabe, und der Vorgang wartet in `Created` bis zum nächsten Lauf (Watchdog oder `POST /admin/processes/{id}/run`).

## 3. Werte der Instanz (Martin)

`config/instances/reinsolar/instance.json`, Abschnitt `Errichter`:

- [x] `Firma` (mit Rechtsform am Ende, daraus liest das Portal die Rechtsform), `Ort` (09.12.)
- [x] ~~`Eintragungsnummer`, `EingetragenBeiNetzbetreiber`~~: für Netze Duisburg nicht nötig (Martin, 09.12.); bei weiteren Netzbetreibern erneut prüfen
- [x] `Strasse` im Format **„Straße Hausnummer“**, `PlzOrt` im Format **„PLZ Ort“**. Beides ist im Portal Pflicht.
- [x] `Telefon`, `Email` (09.12.)

Nur per ENV (Name einer natürlichen Person, nicht ins Repo):

- [ ] `Errichter__AnsprechpartnerAnrede` (`Herr`; „Frau“ ist im Portal noch nicht aufgenommen), `…Vorname`, `…Nachname`

## 4. Portal Netze Duisburg (Martin)

- [ ] Portal-Zugang lokal bzw. per ENV: `Netzbetreiber__NetzeDuisburg__PortalUser`, `…__PortalPassword`. Bei `Channel=Portal` sind sie beim Start Pflicht.
- [ ] **Nachaufnahme** per codegen mit Testdaten nach der Checkliste in [netze-duisburg-adapter.md](../konzept/netze-duisburg-adapter.md) (Abschnitt „Versand über das Portal“, „Checkliste Nachaufnahme“):
  - Optionstexte: Einspeisung, Messkonzept, Anrede „Frau“, Rechtsformen
  - Upload-Zeilen über ihre Beschriftung
  - Login-Fehlermeldung (wichtig gegen eine Kontosperre durch Retries)
  - Label der Hausnummer
  - Speicher-Angaben
  - Entwurfsnummer, Absenden-Button und Vorgangsnummer

  Danach Login und Passwort in der Aufzeichnung bereinigen. Claude baut die Werte ein und schaltet `CanSubmit` frei.
- [ ] **Manueller DryRun** gegen das echte Portal, gemeinsam mit Claude. Der Lauf geht bis „Speichern & beenden“ und prüft dabei die Endungs-Selektoren und die Anrede. Den dabei entstandenen Entwurf im Portal löschen.

## 5. Staging auf Railway (Martin)

Den Stand erst deployen, wenn die Variablen gesetzt sind. Sonst bricht der Start ab (Portal-Zugang fehlt) oder jeder DryRun blockiert (Pflichtwerte des Errichters fehlen).

- [ ] Variablen nach [.env.example](../../config/instances/reinsolar/.env.example):
  - Laufzeit: `ASPNETCORE_ENVIRONMENT=Staging`, `Instance__*`
  - `ConnectionStrings__Autopilot`, `Admin__ApiKey`
  - `HubSpot__AccessToken`, `HubSpot__ClientSecret`
  - `Reonic__ApiKey`
  - Portal-Zugang, Errichter-Ansprechperson
  - `Submission__Mode=DryRun`
- [ ] Volume für Screenshots einrichten und `Netzbetreiber__NetzeDuisburg__ScreenshotDirectory` setzen. Optional; die Screenshots enthalten Kundendaten.
- [ ] Optional für die Datenblattwerte: `OpenAI__ApiKey` **und** `OpenAI__Model`. Fehlt das Modell, obwohl der Key gesetzt ist, bricht der Start ab. Ohne Key bleiben die Datenblattfelder leer.
- [ ] Nach dem Deploy das Start-Log prüfen: Warnungen zu inaktiven Trigger-Regeln, SharePoint und OpenAI.
- [ ] PLZ-Tabelle per `PUT /admin/netzbetreiber-plz` hochladen.
- [ ] HubSpot-Webhook (`deal.propertyChange`) auf die Staging-URL zeigen lassen.
- [ ] DryRun mit einem echten Deal. Es entstehen Entwürfe im Portal. Doppelte Entwürfe bei wiederholten Läufen sind in Kauf genommen.

## 6. Bei reinsolar / Michael

- [ ] ~~HubSpot-Properties am Deal anlegen~~ **Überholt durch Termin 5:** Status, Freigaben und Ereignisse laufen über die Statusfelder der Projektkarten. MaStR-Login, IBAN und Steuernummer liegen am Projekt, das Geburtsdatum am Kontakt. `Auftrag*` entfällt. Ursprüngliche Liste zur Referenz:
  - Freigabe je Stufe (Netzanmeldung, Inbetriebnahme, Zählerwechsel, MaStR); empfohlen als Datum/Zeitstempel
  - Datum Einspeisezusage, Rückfrage eingegangen, Rückfrage erledigt (Auswahl „direkt beantwortet“ / „neu einreichen“), Inbetriebnahmedatum, Datum Zählerwechsel
  - Einspeiseart (Auswahl Teil-/Volleinspeisung), NH-Sicherung (A), Bestandsanlage vorhanden
  - MaStR-Benutzername und -Passwort (Passwort als sensible Property), MaStR-Nummern für Anlage und Speicher
  - Status, Netzbetreiber, Fehlertext
  - `Auftrag*` außer kWp (Unterschriftsdatum, Module, Wechselrichter, WR-Leistung, Speicher, Wallbox)
  - IBAN (am Kontakt oder am Deal)
- [ ] **NAB-Karte abschalten (Termin 5):** Zuordnungen `Nab*` in `instance.json` leeren. Der folgende Stand gilt nur noch für andere Instanzen.
- [x] `nab__*`-Properties: Der Autopilot schreibt die NAB-Karte bei der Auftragsübernahme (unterschriebenes Angebot) einmal je Deal und Signatur in `nab__datenkarte`, `nab__status` („Karte bereit“ / „Daten fehlen“), `nab__fehlende_daten` und `nab__zuletzt_aktualisiert` (Branch `feature/nab-card-transfer`, Schreiben nur mit `WriteEnabled`). Vor der Freigabe: Typ von `nab__zuletzt_aktualisiert` (Datum oder Datum+Uhrzeit) und die Optionswerte von `nab__status` über `/admin/hubspot/structure` prüfen.
- [ ] HubSpot-Formular für den MaStR-Login: gebaut (08.12.), Test offen. Es setzt den MaStR-Status auf „Zugangsdaten erhalten“.
- [ ] ~~Graph-App-Registrierung für SharePoint / Ordnerstruktur~~: für Datenblätter **entfallen** (Termin 5, ZEREZ-ID). Graph bleibt für Postfach und Alarm-Mail.
- [x] ~~Unterschrift als Bild~~ (liegt vor; Einbau per ENV/Volume)
- [x] ~~Nutzbare Speicherkapazität~~: **Gesamtwert** (09.12.)
- [ ] Reonic: Projektfeld „Zählernummer“ pflegen, Webhook einrichten (`Reonic__WebhookSecret`)
- [ ] ZEREZ-IDs an den Reonic-Komponenten (Wechselrichter, Speicher) eintragen
- [x] ~~Martin im OpenAI-Plattformzugang~~ (09.12., Owner im Projekt „PV Pilot“; Keys legt Martin an)
- [x] ~~MaStR-Passwort nicht löschen: Bestätigung~~ (09.12. bestätigt)
- [ ] Go-live Duisburg: nach den Testläufen ab ca. 16.12. mit einem ersten echten Kunden

## 7. Vor Live (nicht vor dem ersten DryRun)

- [ ] Schreibfreigabe HubSpot: Schreib-Scopes am Token, danach `HubSpot__WriteEnabled=true` je Umgebung
- [ ] Inbetriebnahme/Fertigmeldung über das Portal bauen. Heute endet sie in Review/Live mit „blockiert“.
- [ ] Absenden im Portal freischalten (nach der Nachaufnahme, Block 4)
- [ ] Darstellung der PDFs in macOS-Vorschau, Chrome und der HubSpot-Vorschau prüfen
- [ ] KI-Werte an 1–2 echten Datenblättern prüfen
- [ ] Alarm-Mail an Martin (Graph-Mail, `Alerts__Recipient`)

## Bewusste Abweichungen, zur Kenntnis

- Screenshots liegen nur auf dem Volume und sind nicht in der Alarm-Mail, weil sie Kundendaten enthalten.
- DryRun klickt im Portal bis vor „Absenden“ (Probelauf). Abweichung vom Beschluss „DryRun ohne externen Kontakt“, Entscheidung Martin 06.12.
- `SharePoint:SiteId` wird nicht benutzt, die Abrufe laufen über `DriveId`.
