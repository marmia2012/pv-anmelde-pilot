# Nötige Änderungen aus Termin 5 (09.12.2026)

Grundlage: [Protokoll Termin 5](../context/meetings/2026-12-09-termin-5-review.md). Diese Liste ist eine Übersicht und kein Feature-Plan. Jedes Paket läuft einzeln über `/develop-feature` (Fragen → Plan → Go → Branch → PR).

**Ziel:** Ab ca. 16.12. Testläufe gegen das Portal Netze Duisburg (DryRun, nicht absenden), Prüfung durch Michael per Screenshot. Danach der erste echte Kunde.

## Kurzfassung

| # | Änderung | Warum | Wann |
|---|---|---|---|
| 1 | Arbeitsobjekt **HubSpot-Projekt** statt Deal (Start, Kontakt, Vollmacht, Status, Notizen, Dokumente) | Umsetzungs-Pipeline der Deals fällt weg | **vor den Testläufen** |
| 2 | **Reonic-Daten vollständig für Duisburg:** Mapping Checkliste „Beratung“ (Zähler 1–4 + Freitext), Schaltplan, ZEREZ-ID | Formulare bzw. Portal sind sonst lückenhaft | **vor den Testläufen** |
| 3 | Kleine Duisburg-Korrekturen: Speicher-Gesamtkapazität, Wallbox > 4,2 kW → Mantelbogen, Hinweis „PV-Anlage“ im Zählerantrag, Unterschrift als Bild | fachlich geklärt | **vor den Testläufen** |
| 4 | Testlauf-Nachweis: Screenshots je Portalseite für Michael | Entwürfe im Portal sind nicht abrufbar | **vor den Testläufen** |
| 5 | NAB-Karte und `Auftrag*`/Artikel am Deal abschalten | Beschluss: keine Doppelablage | vor Live (Konfig sofort) |
| 6 | Neuer Reonic-Ablauf: Angebotslinks bei „Detailplanung fertig“; bei Unterschrift Reonic → „Auftrag erhalten“ und Deal → „Auftrag erhalten“ | Automatisierung Sales → Projekt | nach Duisburg-Testlauf |
| 7 | MaStR: Auslöser Status „Zugangsdaten erhalten“, Login/IBAN/Steuernummer am Projekt, Geburtsdatum am Kontakt | Michaels Formular | vor MaStR-Live |
| 8 | Bestätigung „Änderungen vor der Fertigmeldung“ (Module, Speicher, WR, Messkonzept) | Beschluss | vor Fertigmeldung-Live |
| 9 | Datenblätter: KI-Auslesen und SharePoint zurückstellen | ZEREZ ersetzt Datenblätter | Aufräumen, nicht dringend |

## 1. HubSpot-Projekt als Arbeitsobjekt

Heute ist der Deal (`0-3`) das Arbeitsobjekt. Der Objekttyp ist bereits konfigurierbar (`HubSpot:ObjectTypeId`), und Sinks setzen für unbekannte Typen die Standard-Verknüpfung. Der Umbau ist deshalb vor allem Zuordnung plus Prüfung.

- **Struktur lesen:** `GET /admin/hubspot/structure` für den Projekt-Objekttyp (HubSpot-Projekte, vermutlich `0-970`; prüfen): Pipeline, Stage „Termine an Kunde gesendet“, Statusfelder der Karten „Netzanmeldung & Vollmacht“, „Marktstammdatenregister“ und „Projektdetails“.
- **`instance.json`:**
  - `ObjectTypeId`
  - Start-Regel auf die Projekt-Stage
  - `Properties` neu zuordnen: Status Netzanmeldung, Status MaStR, Status Zählerwechsel, MaStR-Login, IBAN, Steuernummer, Reonic-Link
  - Die bisherigen Deal-Felder (`reonic_projekt_id`, `elektroinstallation`, `dachmontage`, `pv_gesamtleistung_kwp`) gegen die Projektfelder prüfen
- **Reonic-Projekt-ID finden:** Das Projekt hat sie nicht von selbst. Vorschlag: Projekt → verknüpfter Deal → `reonic_projekt_id`. Der Autopilot setzt die ID am Deal bei der Unterschrift aus Reonics `integrations.hubspotDealId`, siehe Punkt 6. Er schreibt außerdem den Reonic-Link in „Projektdetails“. Dafür braucht es einen Lesezugriff Projekt → Deal (Verknüpfung). **Entscheidung im Feature-Plan.**
- **Kontakt:** Die Kundendaten kommen vom Kontakt am Projekt. Neu ist die Regel bei mehreren Kontakten: Der erste bzw. verantwortliche Kontakt zählt (heute: genau einer, sonst Aufgabe). Festlegen, was „erster“ technisch heißt (primäre Verknüpfung oder ältester Kontakt). Betrifft `HubSpotContactReader`.
- **Vollmacht:** DocuSign legt das unterschriebene PDF als Anhang am Projekt ab. Prüfen, ob es als Notiz mit Anhang ankommt (`VollmachtFinder` liest Notizen und E-Mails) und ob `HubSpot:VollmachtFileNamePattern` auf den DocuSign-Dateinamen passt.
- **Status statt Felder:** Die Zustände der State-Machine auf die Statuswerte der Karten abbilden, z. B. offen / eingereicht / bestätigt / Rückfrage-Mangel für die Netzanmeldung. Dafür braucht es eine Zuordnung Zustand → Optionswert je Stufe in der Konfiguration statt eines einzelnen Felds `Status`. Freigaben im Modus Review und Ereignisse wie Einspeisezusage und Inbetriebnahme möglichst ebenfalls über diese Statuswerte auslösen (`TriggerRules`).
- **Protokoll:** Audit-Notizen und Dokumente hängen am Projekt. Jede Notiz beginnt mit „PV-Pilot:“, damit Michael danach filtern kann. Jede Versandnotiz nennt Zeitpunkt, Empfänger bzw. Kanal und die angehängten Dateien (Nachweis gegenüber dem Netzbetreiber). Dateiordner `/pv-autopilot/<objektId>`.
- **Webhook:** Das HubSpot-Abo braucht `object.propertyChange` für Projekte statt `deal.propertyChange`. Prüfen, ob die Private App Webhooks für Projekte anbietet und welche Scopes dafür nötig sind.
- **Doku:** `konfiguration.md`, `hubspot-adapter.md`, `02-architektur.md`, CLAUDE.md (Trigger).

## 2. Reonic-Daten für Duisburg vervollständigen

- **Checkliste „Beratung“ mappen**, am eigenen Testprojekt mit unterschriebenem Testangebot:
  - Zähler 1–4 mit Nummer und Verwendung
  - Freitext „weitere Zähler“: Ist er gefüllt, entsteht eine Aufgabe, und es gibt keinen automatischen Versand
  - Kaskade, Messkonzept, Neuerrichtung/Erweiterung, Einspeiseart, Bestandsanlage

  Einspeiseart und Bestandsanlage kamen bisher aus HubSpot und sollen jetzt aus Reonic kommen.
- **Schaltplan** über die Reonic-API (Datenpunkt laut Doku) als Anhang `DocumentKind.Schaltplan`.
- **ZEREZ-ID:**
  - Aus dem von Michael gewählten Feld der Reonic-Komponente lesen. Der Feldname kommt in die Konfiguration, weil das Feld zweckentfremdet ist (Artikelnummer oder Beschreibung).
  - Gilt nur für Wechselrichter und Speicher, eventuell auch Wallbox. Fehlt die ID, ist das ein fachliches Problem.
  - In Portal und Formularen eintragen, wo nach Zertifikat bzw. Register-ID gefragt wird. Prüfen, ob das Portal ein ZEREZ-Feld hat (Nachaufnahme).
  - Klären, ob E.2/E.3 weiterhin Werte wie Bemessungsstrom und Wirkleistung brauchen. Wenn ja, kommen sie vorerst weiter aus dem Datenblatt-Cache, später eventuell aus dem öffentlichen ZEREZ-Register.

## 3. Kleine Duisburg-Korrekturen

- **Speicher:** Es gilt die Gesamtkapazität (Komponente bzw. Datenblatt), nicht je Modul × Anzahl. Prüfen, woher der Wert heute kommt (`datenblatt-werte.md`), und die offene Frage schließen.
- **Wallbox > 4,2 kW:** Mantelbogen Netze Duisburg erzeugen bzw. hochladen. Laut Feldmapping: separater Zähler = Ja, MK = 2, Fachplaner und Unterschrift Michael. Vorlage beschaffen, falls nicht in `netze-duisburg-formulare/`.
- **Zählerantrag:** Bemerkung „PV-Anlage …“ ergänzen (`NetzeDuisburgFormGenerator`, Feld `BemerkungenInstallateur`, heute nur „Hauptzähler …“) und, falls vorhanden, ein Kommentarfeld im Portal nutzen. Die Zählerabteilung sieht sonst nicht, worum es geht.
- **Unterschrift:** Michaels Bild unter E.1, E.3, E.8 und Zählerantrag. Das Bild kommt **nicht ins Repo**: Pfad bzw. Base64 per ENV oder Volume, Schlüssel in `konfiguration.md` und `.env.example`.

## 4. Testlauf-Nachweis für Michael

- Entwürfe sind im Portal nicht wieder abrufbar. Deshalb im DryRun je Portalseite vor dem Weiterklicken einen Screenshot (gibt es teilweise, `ScreenshotDirectory`) plus die erzeugten PDFs.
- Die Screenshots enthalten Kundendaten. Sie bleiben auf dem Volume bzw. lokal. Für die Testläufe mit dem Testprojekt schickt Martin sie an Michael.
- Optional: die Screenshots als Anhang an der DryRun-Notiz am Projekt. Michael sieht sie dann direkt in HubSpot, und es gibt keinen Mailversand. Das wäre eine Abweichung von „Screenshots nur auf dem Volume“ → im Feature-Plan entscheiden.

## 5. NAB-Karte und `Auftrag*` am Deal abschalten

- **Sofort per Konfiguration:** In `instance.json` die `Nab*`-Zuordnungen und `AuftragKwp` leeren. Ohne Zuordnung schreibt der Code nichts, und `NabStatusValues` ist dann nicht mehr Pflicht. Kein Code nötig, nur Tests der Konfig anpassen (`ReinsolarNabConfigTests`).
- **Artikel (Line Items):** Beide brauchen sie nicht. Eine Option zum Abschalten fehlt heute → kleiner Schalter (z. B. `Reonic:OrderTransfer:LineItems`, Default an für andere Instanzen, reinsolar aus) oder die Übertragung auf Punkt 6 reduzieren. PDF des unterschriebenen Angebots: mit Michael klären, ob es am Deal bleiben soll.
- **Code der Karte** (`NabCardRenderer`, `PublishNabCardAsync`) bleibt vorerst. Er ist ungenutzt, aber für andere Instanzen brauchbar. Später entscheiden, ob er entfernt wird.
- Die interne NAB-Datenkarte der State-Machine (Prozess-DB + JSON-Datei) bleibt. Sie ist der Nachweis, was gesendet wurde.

## 6. Neuer Reonic-Ablauf (Sales → Projekt)

- **Voraussetzung:** Reonic-API-Key mit Schreibrecht, HubSpot-Schreibfreigabe (`WriteEnabled`). Beides ist heute bewusst gesperrt und kommt nur nach ausdrücklicher Freigabe.
- **Detailplanung fertig:**
  - Webhook bzw. Ereignis in Reonic prüfen (Statuswechsel)
  - Web-Link des Kundenangebots (alle Varianten) und den internen Angebotslink aus der API holen
  - beide an den Deal schreiben (`ReonicAngebotExtern`, `ReonicAngebotIntern`, neue Keys)
  - Den Versand der Mail baut Michael als HubSpot-Workflow.
- **Unterschrift** (`residentialOffer_signed`, vorhanden):
  1. Reonic: Angebot in den Installationsstatus „Auftrag erhalten“ verschieben (Write-API prüfen)
  2. HubSpot: Deal in der Sales-Pipeline auf „Auftrag erhalten“ setzen (Stage-ID konfigurierbar)
  3. `reonic_projekt_id` am Deal setzen, siehe Punkt 1

  Idempotent über den Ledger wie bisher.
- **Verknüpfung:** über `integrations.hubspotDealId`, kein manueller Eintrag.

## 7. MaStR

- **Auslöser:** Projekt-Status MaStR = „Zugangsdaten erhalten“, gesetzt von Michaels Formular. Er ersetzt die Deal-Checkbox `checklist` „MStR registriert“.
- **Statusfolge:** Der Autopilot setzt „angefordert“, wenn er den Login braucht, und nach der Registrierung „Registrierung erfolgt“.
- **Login vom Projekt** statt vom Kontakt. Wo genau er liegt, zeigt der Struktur-Endpunkt. Das Passwort bleibt (Abweichung vom 26.10. am 09.12. bestätigt).
- **Neue Felder:**
  - IBAN und Steuernummer am Projekt
  - Geburtsdatum am Kontakt (heute nur `KundeIban` am Kontakt)

  Wo sie gebraucht werden: MaStR und ggf. Fertigmeldung. Maskierung im Log (IBAN ist schon `[PersonalData]`, Steuernummer und Geburtsdatum ergänzen).

## 8. Änderungen vor der Fertigmeldung

- Vor der Fertigmeldung zeigt der Autopilot, was gemeldet wurde, und fragt „Passt das noch?“.
- Bei Nein folgt eine Auswahl: Anzahl Module, Speicher, Wechselrichter, Messkonzept.
- Weg dafür: Wunsch ist eine HubSpot-Aktion bzw. ein Button (App-Karte, Aufwand prüfen). Mindestens eine Aufgabe plus Status-/Auswahlfeld am Projekt.
- Woher die geänderten Werte kommen (Baustellendokumentation in Reonic, Beschluss 09.11.), klärt das Konzept.

## 9. Datenblätter

- SharePoint/Graph für Datenblätter ist erledigt; Graph bleibt für das Postfach und die Alarm-Mail.
- KI-Auslesen nur behalten, solange E.2/E.3 Werte brauchen, die ZEREZ nicht liefert, siehe Punkt 2. Das OpenAI-Projekt „PV Pilot“ ist da, Martin legt die Keys an.

## Reihenfolge-Vorschlag bis 16.12.

1. Testprojekt in Reonic anlegen (Checkliste vollständig, Testangebot unterschreiben).
2. Paket 1 (Projekt) + Paket 5 (Konfig).
3. Paket 2 + 3.
4. Nachaufnahme im Portal (offen aus dem To-do „erster Lauf“), Paket 4.
5. Testläufe mit Screenshots an Michael.
