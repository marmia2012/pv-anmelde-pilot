# Plan: Beschlüsse Termin 5 umsetzen (HubSpot-Projekt, Duisburg-Daten, Reonic-Ablauf)

Stand 09.12.2026. Grundlage: [Protokoll Termin 5](../context/meetings/2026-12-09-termin-5-review.md), [Änderungsübersicht](2026-12-09-aenderungen-termin-5.md).

## Ziel

Die Beschlüsse vom 09.12. so umsetzen, dass ab ca. 16.12. Testläufe gegen das Portal Netze Duisburg mit dem HubSpot-Projekt als Arbeitsobjekt laufen (DryRun). Danach sollen Sales → Projekt und Reonic automatisch zusammenspielen.

Drei Features, je ein Branch und ein PR auf `main` (nach dem Merge von PR #4). A und B laufen parallel in eigenen Worktrees, C startet nach A.

| Feature | Branch | Pakete |
|---|---|---|
| A HubSpot-Projekt als Arbeitsobjekt | `feature/hubspot-project` | 1, 5, 7 |
| B Duisburg-Daten aus Reonic und ZEREZ | `feature/duisburg-reonic-zerez` | 2, 3 (+ Screenshots je Seite, nur lokal) |
| C Reonic-Ablauf Sales → Projekt | `feature/reonic-order-flow` | 6, Rest von 5 |

Paket 8 („Änderungen vor der Fertigmeldung“) ist hier nur Konzept, Paket 9 nur Doku.

## Festgelegt (09.12.2026, Martin)

| Thema | Entscheidung |
|---|---|
| Schreibrechte | Die **Automatisierung** darf in Reonic und HubSpot schreiben (vorerst nur Testprojekte), hinter Schaltern mit Default aus. **Claude** greift nur lesend zu, auch die Subagents. |
| Mehrere Kontakte | Genau ein Kontakt wird genommen. Bei mehreren wird der Kontakt mit dem konfigurierbaren **Zuordnungslabel** genommen. Gibt es keinen eindeutigen, entsteht eine Aufgabe. |
| Schaltplan | Kommt aus dem **PDF-Export der Checkliste Baustellendokumentation** (Reonic-API). Daraus werden die Seiten mit dem Schaltplan herausgeschnitten. |
| ZEREZ | Michael trägt die **ZEREZ-ID (Einheiten-Code)** an der Reonic-Komponente ein. Der Autopilot sucht die Einheit im öffentlichen Register per Playwright. Die Klickstrecke zeichnet Martin per codegen auf. Eine API gibt es nur für Netzbetreiber. |
| Werte-Reihenfolge | ZEREZ → Reonic-Katalog → KI-Datenblatt (Fallback, nur mit OpenAI-Key). SharePoint wird für reinsolar nicht genutzt. |
| Screenshots | **Nur lokal bzw. auf dem Volume.** Martin schickt sie Michael. |
| Mantelbogen | Claude lädt die öffentliche Vorlage von Netze Duisburg. |
| Angebotslink extern | Der Link zur **Web-Ansicht des Angebots** für den Kunden („Finalisieren → Web“). Die API hat kein Feld dafür, deshalb wird er über eine URL-Vorlage gebildet, siehe C1. Intern: `GET /links`. |
| Angebots-PDF, Artikel, `Auftrag*`, NAB-Karte am Deal | **entfallen** für reinsolar (schaltbar, Code bleibt für andere Instanzen) |
| Merge PR #4 | Claude merged PR #4 nach dem Go. Die Branches zweigen von `main` ab. |

## Bezug zu Konzepten und Beschlüssen

- Termin 5 ändert die Beschlüsse vom 09.11. und 09.12. (vormittags):
  - Objekt Deal → Projekt
  - NAB-Karte und `Auftrag*` entfallen
  - Datenblätter → ZEREZ

  Doku: `02-architektur.md`, `hubspot-adapter.md`, `reonic-hubspot-auftrag.md`, `datenblatt-werte.md`, `netze-duisburg-adapter.md`, `konfiguration.md`.
- **Bewusste Abweichungen:**
  - Der Schaltplan kommt aus einem Export, den der Autopilot in Reonic auslöst. Das ist ein Schreibzugriff: Reonic legt dabei eine Datei am Projekt an.
  - Claude darf mergen, abweichend vom Skill „nicht selbst mergen“; nur für PR #4 und auf Martins Anweisung.
- Harte Regeln (CLAUDE.md):
  - keine personenbezogenen Daten in Logs (IBAN, Steuernummer, Geburtsdatum, Zählernummern, ZEREZ-Seiteninhalte)
  - Jobs idempotent
  - Exporte und Links nicht mehrfach erzeugen
  - DryRun bleibt Default

## Voraussetzungen (Martin, nicht im Code)

- HubSpot Private App: Scopes für Projekte (lesen/schreiben, Schema). Danach liest Claude die Struktur: Objekttyp, Pipeline/Stage, Status-Properties und Optionswerte, Zuordnungslabels, Lage des DocuSign-Anhangs.
- Prüfen, ob die Private App Webhooks für Projekte (`object.propertyChange`) anbietet.
- Reonic-Key mit Schreib-Scopes für die Automatisierung: `projects:write`, `checklists:write`, `links:read`, `workspace:read` (zusätzlich zu den Lese-Scopes).
- Testprojekt in Reonic:
  - Checkliste „Beratung“ vollständig
  - Testangebot unterschrieben
  - Baustellendokumentation mit Schaltplan
  - einmal den Web-Link aus „Finalisieren → Web“ ablesen (Muster für C1)
- Codegen-Aufzeichnung ZEREZ: Suche nach Einheiten-Code → Detailseite (Martin). Bis dahin ist der ZEREZ-Leser nicht konfiguriert, und es greift der Fallback.

---

## Feature A – HubSpot-Projekt als Arbeitsobjekt

### A1 Projekt als Objekt, Daten vom verknüpften Deal
- `instance.json`: `ObjectTypeId` = Projekt (vermutlich `0-970`, nach dem Lesen der Struktur eintragen), Start-Regel auf die Projekt-Stage. Bis dahin bleiben die Werte leer bzw. die Deal-Konfiguration aktiv. Ein Wechsel der Konfiguration ist kein Code-Change.
- Neu `HubSpot:DealProperties` (wie `ContactProperties`): Schlüssel, deren Wert am **verknüpften Deal** steht, wenn das Objekt kein Deal ist, z. B. `ReonicProjectId` = `reonic_projekt_id` und Termine, solange Michael sie nicht verschoben hat.
  - Der Deal wird über die Verknüpfungen gelesen (`crm/v4/objects/{type}/{id}/associations/deals`).
  - Genau ein Deal, sonst fachliches Problem `DealMissing`/`DealAmbiguous` → Aufgabe.
  - Regel „ein Schlüssel nur an einer Stelle“ (Objekt, Deal oder Kontakt) in der Validierung.
- Prüfen und korrigieren: alle Stellen, die im Anmeldeprozess fest Deal annehmen. Die Auftragsübernahme bleibt bewusst am Deal.
- Logging: Deal-ID, Anzahl der Verknüpfungen, nie Werte.

### A2 Kontakt-Auswahl mit Zuordnungslabel
- `HubSpotContactReader`:
  - Bei genau einem Kontakt wird dieser genommen.
  - Bei mehreren wird der eine mit dem Label `HubSpot:ContactAssociationLabel` genommen (aus `associationTypes[].label`, ohne Groß-/Kleinschreibung).
  - Sonst gilt `ContactAmbiguous` wie bisher.
- Leeres Label = Verhalten wie heute.

### A3 Status je Karte statt einer Status-Property (heikel: Echo-Schleife)
- Neu `HubSpot:StatusProperties`: Liste aus `{ PropertyName, Values: { <ProcessState>: <Optionswert> } }`.
  - Der `HubSpotStatusSink` schreibt je Eintrag den Wert für den aktuellen Zustand.
  - Ein nicht abgebildeter Zustand → kein Schreiben für diese Property (Debug-Log).
  - Die alte Einzel-Property `Status` bleibt erhalten (andere Instanzen).
- **Startprüfung:** Ein Optionswert, den der Autopilot schreibt, darf nicht gleichzeitig Auslöserwert einer Trigger-Regel auf derselben Property sein. Sonst löst der Autopilot sich selbst aus → Startabbruch mit Nennung von Property und Wert.
- Trigger wie Einspeisezusage (Status „bestätigt“), Rückfrage („Rückfrage/Mangel“) und MaStR („Zugangsdaten erhalten“) sind reine Konfiguration (`TriggerRules`). Mehrfachauswahl ist schon unterstützt.
- `instance.json`: Zuordnung nach dem Lesen der Struktur. Vorschlag (Optionswerte folgen):
  - **Netzanmeldung:**
    - Datenkarte/Einreichen → offen
    - Netzanmeldung eingereicht → eingereicht
    - Einspeisezusage → bestätigt
    - Rückfrage → Rückfrage/Mangel
  - **MaStR:**
    - wartet auf Login → angefordert
    - registriert → Registrierung erfolgt
  - **Zählerwechsel:** analog
- Logging: Property-Name, Zustand, Optionswert (keine Personendaten).

### A4 Protokoll am Projekt
- Notizen (Audit, Ablage, Versand) beginnen mit `HubSpot:NotePrefix` (Default „PV-Pilot“). Darüber kann Michael die Aktivitäten filtern.
- Die Versand-Notiz nennt Zeitpunkt (deutsche Zeit), Netzbetreiber, Kanal (Portal/Mail), Vorgangs- bzw. Entwurfsnummer und die angehängten Dateien. Sie steht nur in HubSpot, nie im Log.
- Dateiordner `/pv-autopilot/<objektId>` (heute `<dealId>`, Name generisch).

### A5 MaStR und Kundendaten
- MaStR-Login: Die Quelle ist schon je Schlüssel wählbar (Objekt oder Kontakt). Bei reinsolar steht er am Projekt (Konfiguration).
- Neue Schlüssel:
  - `KundeSteuernummer` (Objekt)
  - `KundeGeburtsdatum` (Kontakt)
  - `KundeIban` auch am Objekt erlauben (heute nur Kontakt oder Deal; prüfen)
- `Person` bzw. Datenkarte bekommt `Steuernummer` und `Geburtsdatum`, beide `[PersonalData]`. Heute nur durchreichen, die MaStR-Klickstrecke nutzt sie später.

### A6 NAB-Karte und `Auftrag*` aus (Konfiguration)
- `instance.json`: `Nab*`- und `Auftrag*`-Zuordnungen leeren, `NabStatusValues` entfernen.
- Den Konfig-Test (`ReinsolarNabConfigTests`) anpassen.

### Tests A
- **Deal-Verknüpfung:**
  - Schlüssel aus `DealProperties` werden am verknüpften Deal gelesen.
  - 0 oder >1 Deals → Problem.
  - Validierung „nur an einer Stelle“.
  - Objekt = Deal → `DealProperties` ignoriert bzw. Startfehler, je nach Plan im Code.
- **Kontakt:** genau einer; mehrere mit genau einem Label; mehrere ohne bzw. mit zwei Labels → Problem; Label leer → wie bisher.
- **Status:**
  - je Property Wert aus der Zuordnung
  - nicht abgebildeter Zustand → kein PATCH dieser Property
  - Startabbruch bei Überschneidung mit Trigger-Werten
  - alte `Status`-Property unverändert
- **Notiz:** Präfix, Versand-Notiz mit Kanal und Nummer; Log ohne Inhalte.
- **Neue Kundendaten:** gelesen, im Log maskiert.
- **Konfig:** `instance.json` lädt ohne NAB und `Auftrag*`.

---

## Feature B – Duisburg-Daten aus Reonic und ZEREZ

### B1 Checkliste „Beratung“ (Vorlage `0b10b277-…`, Version 15)
- Mapping über die Titel der Items, wie heute in `NetzanmeldungChecklist`. Titel und Schlüssel sind im Code zentral.
- Unsichtbare Items (`visible=false`) werden ignoriert.
- Abschnitt „Netzanmeldung – Zähler und Messkonzept“:
  - **Bestandszähler 1–4:** Zählernummer, „Was versorgt er derzeit?“ (Wohneinheit/Allgemeinstrom/Wärmepumpe/Gewerbe/Sonstiges), Genaue Bezeichnung, „Was passiert …?“
    - Bleibt bestehen → bleibt
    - Wird gewechselt → Zählerwechsel
    - Wird abgemeldet und ausgebaut → Abmeldung
    - Noch zu prüfen → **fachliches Problem**
  - **„Weitere Zähler“** (Freitext) gefüllt → fachliches Problem, kein automatischer Versand.
  - **Kaskadenschaltung** ja/nein; Zählernummer der Wärmepumpe.
  - **Neuerrichtung/Erweiterung.** Bestandsanlage = Erweiterung; das HubSpot-Feld entfällt.
  - **Messkonzept** MK1/MK2/MK8 → kanonische Werte. Die **Einspeiseart** wird abgeleitet: MK1 = Volleinspeisung, sonst Teileinspeisung. Sie ersetzt die HubSpot-Property; ist diese konfiguriert und widersprüchlich → Problem.
- Die bisherigen Felder Einbauort und Befestigung/Bauform fehlen in der neuen Checkliste. Wo die Formulare sie brauchen: Default bzw. leer, Liste im Bericht. Kein Problem melden.
- Die Fotos (Zählerschrank, HAK) bleiben wie heute, sofern noch benötigt.

### B2 Schaltplan aus der Baustellendokumentation (heikel: Idempotenz, asynchron)
- **Konfiguration:**
  - `Reonic:Schaltplan:ChecklistTemplateId` (Baustellendokumentation)
  - `Reonic:Schaltplan:PageMarker` (Default „Schaltplan“)
  - `Reonic:WriteEnabled` (Default `false`)
- **Ablauf:**
  1. Liegt im Ledger `schaltplan-export:<reonicProjekt>:<signatur>` schon eine `fileId`, wird sie genommen.
  2. Sonst `POST /checklists/{projectId}/{templateId}/export` und die `fileId` sofort im Ledger speichern.
  3. `GET /files/{fileId}`: 404 = noch nicht fertig → technischer Fehler mit Retry (Hangfire, kein Warten im Thread).
  4. Danach PDF laden (URL 24 h gültig, nicht speichern).
  5. Seiten mit Marker-Text herausschneiden (PdfPig zum Lesen, PDFsharp zum Schneiden).
- **Fehlerfälle:**
  - kein Marker gefunden → fachliches Problem „Schaltplan nicht im Export gefunden“
  - Export 400 (Checkliste leer) → fachliches Problem
  - `WriteEnabled=false` → kein Export. Es entsteht ein fachliches Problem mit Hinweis, im DryRun nur Warnung.
- `DocumentKind.Schaltplan` mit eigener Quelle; der Checklisten-Slot bleibt als Fallback.
- **Annahme, zu prüfen am Testprojekt:** Das Export-PDF enthält den Schaltplan mit erkennbarer Überschrift.

### B3 ZEREZ-ID und ZEREZ-Leser
- **ZEREZ-ID:** `Reonic:ZerezId:Field` (`articleNumber` | `gtin` | `description` | `technicalInfo`, Default `articleNumber`), `Reonic:ZerezId:Pattern` (Regex, Default: ganzer getrimmter Wert).
  - Pflicht für Wechselrichter und Speicher, Wallbox optional.
  - Fehlt sie → fachliches Problem.
- **Core:** `IUnitRegister.FindAsync(zerezId)` → `RegisteredUnit`:
  - Einheiten-Code, Hersteller, Modell
  - Bemessungswirk- und Scheinleistung, maximale Wirk- und Scheinleistung
  - Bemessungsspannung, Bemessungsstrom, Kurzschlussstrom
  - Zertifikatsnummer, Gültigkeit (soweit auf der Seite)
- **Neues Projekt `PvAutopilot.Sources.Zerez`:**
  - Playwright-Leser: Suche nach dem Code → Detailseite → Werte
  - Selektoren zentral in `ZerezSelectors`, bis zur codegen-Aufnahme Platzhalter
  - nicht konfiguriert → `null` mit Warnung beim Start
  - nur lesend, öffentliche Seite, kein Login
- **Cache** je ZEREZ-ID in Postgres (Migration `ZerezUnits`), Admin-Endpunkt zum Ansehen, Korrigieren und Löschen wie beim Datenblatt-Cache.
- **Werte-Reihenfolge** in der Aggregation: ZEREZ → Katalog → KI-Datenblatt. Je Wert wird die Quelle protokolliert (Debug, nur Feldname und Quelle).
- **Formulare und Portal:** Die ZEREZ-ID kommt in die Zertifikats- bzw. Registerfelder von E.2/E.3/E.8, sonst in die Bemerkungen. Das Portal-Feld folgt der Nachaufnahme (Selektor-Platzhalter). **Abweichung (Review 10.12.):** Die Zertifikatsfelder in E.2/E.3/E.8 sind reine Checkboxen; E.2 und E.3 haben ein Bemerkungsfeld (dort steht die ZEREZ-ID), **E.8 hat weder Bemerkungs- noch Freitextfeld** (geprüft: nur Anschrift, Errichter, Leistungen, Haken, Kennlinien, Datum, Unterschriften). Die ZEREZ-ID steht deshalb nicht im E.8; sie liegt dem Netzbetreiber über E.2/E.3 derselben Anmeldung vor. Alternative nur per Text-Overlay auf die Seite – nicht umgesetzt, mit Michael klären.

### B4 Speicher-Gesamtkapazität
- Es gilt die Gesamtkapazität aus dem Katalog (Summe der Positionen). Ein KI-Wert „nutzbare Kapazität“ wird nicht mit der Anzahl multipliziert und übersteuert die Katalogsumme nicht, wenn beide vorhanden sind.
- Offene Frage in der Doku schließen.

### B5 Mantelbogen Netze Duisburg
- Die öffentliche Vorlage herunterladen und in `docs/context/netze-duisburg-formulare/` sowie die Template-Ressourcen legen.
- Erzeugen, wenn die Wallbox-Leistung über `Netzbetreiber:NetzeDuisburg:MantelbogenWallboxKw` liegt (Default 4,2).
- Felder laut Feldmapping:
  - separater Zähler = Ja
  - MK 2
  - Fachplaner = Errichter
  - Unterschrift
- Upload im Portal über die Upload-Zeile; Beschriftung aus der Nachaufnahme, Platzhalter.

### B6 Zählerantrag mit Hinweis „PV-Anlage“
- Die Bemerkung immer setzen, z. B. „PV-Anlage {kWp} kWp – Netzanmeldung Erzeugungsanlage“, bei der Fertigmeldung zusätzlich „Hauptzähler …“.
- Das Portal-Kommentarfeld, falls vorhanden, über einen Selektor-Platzhalter.

### B7 Unterschrift als Bild
- **Quelle:** `Errichter__UnterschriftBildPfad` (Datei auf dem Volume) oder `Errichter__UnterschriftBildBase64` (ENV). Nie ins Repo.
- **Einbettung:** PNG/JPEG mit PDFsharp **nur in die Unterschriftsfelder des Errichters/Installateurs bzw. Fachplaners** (E.3, E.8, Zählerantrag und **Mantelbogen** (Feld „Anschlussnutzer/Beauftragter/Bevollmächtigter“, Seite 2; wir unterschreiben als Bevollmächtigter, Entscheidung Martin 10.12.); ebenso **E.1** im Feld des Anschlussnehmers als Bevollmächtigter, Nachtrag 10.12.; E.2 hat keine Unterschrift). Die Liste der Felder steht zentral im Code. Felder des Anschlussnehmers bleiben leer (Entscheidung Martin, 09.12.).
- Fehlt das Bild → Felder leer und Warnung beim Start, kein Fehler.

### B8 Screenshots je Portalseite (DryRun, nur lokal)
- Wenn `ScreenshotDirectory` gesetzt ist: ein Screenshot nach dem Ausfüllen jeder Seite (Dateiname mit Vorgangs-ID und Seitennummer).

### Tests B
- **Checkliste:**
  - Zähler 1–4 mit allen Aktionen
  - „Noch zu prüfen“ und „weitere Zähler“ → Problem
  - unsichtbare Items ignoriert
  - MK → Einspeiseart, Erweiterung → Bestandsanlage, Widerspruch zur HubSpot-Property
- **Schaltplan:**
  - Export einmal (Ledger), 404 → Retry
  - Marker gefunden → nur diese Seiten; kein Marker → Problem
  - ohne `WriteEnabled` kein POST
- **ZEREZ:**
  - ID aus dem konfigurierten Feld bzw. Muster; fehlt → Problem
  - Reihenfolge ZEREZ → Katalog → KI
  - Cache-Treffer ohne Leser-Aufruf
  - Leser nicht konfiguriert → Fallback
  - keine Werte im Log
- **Speicher:** Katalogsumme gewinnt.
- **Mantelbogen:** über bzw. unter der Grenze; Felder gesetzt.
- **Zählerantrag:** Hinweis immer.
- **Unterschrift:** Bild eingebettet bzw. fehlend → leer.
- **Screenshots:** einer je Seite, nur mit Verzeichnis.

---

## Feature C – Reonic-Ablauf Sales → Projekt

### C1 „Detailplanung fertig“ → Angebotslinks an den Deal
- Webhook `project_kanbanColumnChanged`: Ist `newKanbanColumnId` = `Reonic:DetailplanungFertigColumnId`, wird ein Job eingereiht (Dedupe über `X-Reonic-Event-Id`).
- **Job:**
  1. Projekt lesen (`integrations.hubspotDealId`, `customerPortalUrl` → Mandanten-ID, `primaryOfferVariantId`).
  2. **Extern:** URL aus der Vorlage `Reonic:OfferWebUrlTemplate` mit `{tenantId}`, `{projectId}`, `{variantId}`. Das Muster liest Martin einmal im Testprojekt ab. Ist die Vorlage leer, wird nichts geschrieben (Warnung).
  3. **Intern:** `GET /links?type=residentialOffer&id={projectId}`.
  4. `PATCH` am Deal: `ReonicAngebotExtern`, `ReonicAngebotIntern` (neue Keys). Gleiche Werte → kein Schreiben nötig, idempotent.
- Nur mit `HubSpot:WriteEnabled`.

### C2 Unterschrift → „Auftrag erhalten“ in Reonic und HubSpot (heikel: Reihenfolge, Duplikate, kein Zurückschieben)
- Erweiterung des bestehenden Jobs zu `residentialOffer_signed`:
  1. **Reonic** (`Reonic:WriteEnabled`):
     - Ist das Projekt noch nicht in der konfigurierten Spalte `Reonic:AuftragErhalten { BoardId, ColumnId }`, folgt `POST /residentialProjects/{id}/update` mit `kanbanPlacements`.
     - Steht es schon dort oder in einer späteren Stage (`installation` mit anderer Spalte, `finished`), wird nichts getan.
  2. **HubSpot** (`HubSpot:WriteEnabled`):
     - `dealstage` auf `HubSpot:OrderReceivedDealStage` setzen, aber nur, wenn die aktuelle Stage in `HubSpot:OrderReceivedFromStages` steht (z. B. „Angebot versendet“). So wird ein Deal nie zurückgeschoben.
     - `reonic_projekt_id` am Deal setzen, wenn leer.
  3. Jeder Schritt einzeln idempotent. Fehler: 4xx → Alarm einmal je Signatur, 5xx/429 → Retry.
- **Zweite Unterschrift:** keine erneute Verschiebung, nur Aufgabe wie heute.

### C3 Auftragsübernahme schlank schalten
- Neue Schalter `Reonic:OrderTransfer:LineItems` und `Reonic:OrderTransfer:SignedPdf` (Default `true` für andere Instanzen; reinsolar `false`).
- `Auftrag*` und NAB-Karte sind schon über leere Zuordnungen aus (A6).
- Die Aufgabe „Auftragsprobleme“ meldet nur noch Probleme, die für die übrigen Schritte relevant sind (keine Preisprobleme ohne Artikel).

### Tests C
- **Webhook:** Spalte passt → Job; andere Spalte → ignoriert; Event doppelt → einmal.
- **Links:** Vorlage gefüllt bzw. leer; `/links` 404 → nur extern; ohne `WriteEnabled` kein PATCH.
- **Reonic-Verschiebung:**
  - nur wenn noch nicht dort; spätere Stage → nichts
  - ohne `Reonic:WriteEnabled` kein POST; 4xx → Alarm einmal
- **Deal-Stage:** nur aus erlaubten Stages; schon „Auftrag erhalten“ oder später → nichts; `reonic_projekt_id` nur wenn leer.
- **Schalter:** ohne Artikel und PDF keine Line-Item- und Datei-Aufrufe.

---

## Paket 8 – Konzept „Änderungen vor der Fertigmeldung“ (kein Code)

Konzeptabschnitt in `prozesssteuerung.md`:
- Vor der Fertigmeldung setzt der Autopilot den Status „Prüfung vor Fertigmeldung“ und eine Aufgabe mit der Zusammenfassung des Gemeldeten (Module, WR, Speicher, Messkonzept).
- Michael antwortet über eine Auswahl-Property am Projekt („passt“ / „geändert: Module | Speicher | WR | Messkonzept“).
- Später optional eine HubSpot-App-Karte mit Button.
- Geänderte Werte kommen aus der Baustellendokumentation.

## Doku (je Feature im selben PR)

- `konfiguration.md`, `.env.example`, `instance.json`
- `hubspot-adapter.md` (A), `reonic-adapter.md` und `datenblatt-werte.md` (B), `netze-duisburg-adapter.md` (B), `reonic-hubspot-auftrag.md` (C)
- `02-architektur.md`, `05-status-offene-fragen.md`, CLAUDE.md, wo Beschlüsse jetzt umgesetzt sind

## Annahmen und offene Punkte

- Objekttyp, Stage, Status-Optionen und Labels der HubSpot-Projekte sind erst nach den Scopes lesbar. Der Code ist konfigurierbar, und `instance.json` wird danach gefüllt.
- HubSpot-Webhooks für Projekte: falls die Private App sie nicht anbietet, ist ein Workflow-Webhook oder Polling nötig (nicht Teil dieses Plans).
- Schaltplan im Export-PDF und Marker-Text: am Testprojekt prüfen.
- URL-Muster des Web-Angebots: am Testprojekt ablesen.
- ZEREZ-Klickstrecke: codegen durch Martin. Format des Einheiten-Codes unbekannt, deshalb das Muster konfigurierbar.
- Die Felder Einbauort und Befestigung des Zählers fehlen in der neuen Checkliste. Wo Netze Duisburg sie braucht, bleiben sie leer.
