# Plan: Netzanmeldung Netze Duisburg komplett (Review-Termin 08.12.2026)

Stand: 06.12.2026 · Martin + Claude

## Ziel

Die Netzanmeldung Netze Duisburg läuft aus einem echten HubSpot-Deal im DryRun durch. Die Formulare sind mit Kundenadresse, Errichter-Kontakt und Datenblattwerten vollständig gefüllt. Die Anhänge kommen aus Reonic und SharePoint. Die Portal-Klickstrecke füllt den Antrag im Portal bis vor „Absenden“ aus. Umgesetzt wird nur, was ohne Michael geht. Was von ihm abhängt, ist konfigurierbar vorbereitet.

## Festgelegt (Klärung 06.12.)

| Thema | Entscheidung |
|---|---|
| Schnitt | **3 PRs nacheinander:** A (Korrekturen + instance.json) → B (SharePoint + KI-Datenblätter + Dokumentabruf) → C (Portal-Klickstrecke). C setzt auf B auf (Upload braucht den Dokumentabruf). |
| 25-kW-Grenze | nur **kWp** (`GesamtleistungKwp ≥ 25` → fachliches Problem), Beschluss 09.11. |
| Komponenten | aus der **unterschriebenen** Reonic-Variante (jüngste Signaturanfrage `signed`). **Ohne unterschriebenes Angebot: fachlicher Fehler** (HubSpot-Task „Kein unterschriebenes Angebot in Reonic“), kein Fallback auf die Hauptvariante. |
| Adressen | Betreiberadresse (Kundenadresse): **Anschlussnehmer/Eigentümer und Anlagenbetreiber (E.1)**. Anlagenadresse bleibt: Anlagenanschrift (E.1–E.8), Zählerstandort und **Anschlussnutzer (Zählerantrag)**; Anschlussnutzer-Name = Name des Eigentümers (Anlagenbetreiber). |
| Errichter-Kontakt | neue Optionen `Errichter:Strasse`, `:PlzOrt`, `:Telefon`, `:Email` in `instance.json`; Martin liefert die Werte, bis dahin leer. |
| instance.json | Claude startet den Host lokal mit Martins HubSpot-Token (**nur lesend**), ruft `GET /admin/hubspot/structure` ab und schlägt die Zuordnung vor; Martin bestätigt, dann wird eingetragen. |
| Versandkanal | **Portal** (Beschluss 09.11.): Default von `Netzbetreiber:NetzeDuisburg:Channel` wird `Portal`; der Mail-Kanal bleibt als Code, ist aber nicht mehr Default. |
| SharePoint | Graph-App und Ordnerstruktur gibt es noch nicht. Adapter gegen die angenommene Struktur `{ProductRootPath}/{Hersteller}/{Modell}/`, **Dokumentart über konfigurierbare Dateinamen-Muster**; Tests nur mit simulierten Graph-Antworten. |
| KI-Werte | **OpenAI liest nur das Datenblatt aus dem Reonic-Katalog** (`DatasheetUrl`). SharePoint liefert nur Zertifikats-Anhänge. |
| KI-Ergebnis | **Cache in Postgres** je Produkt + Datenblatt-Hash; Admin-Endpunkt zum Ansehen/Korrigieren; Werte gehen direkt ins Formular, Herkunft „KI“ in der Audit-Notiz; Kontrolle über den Review-Modus. |
| OpenAI | Modell konfigurierbar (`OpenAI:Model`), **kein Default im Code**; Martin trägt es ein. Entwicklung/Test mit Martins eigenem Key lokal (`appsettings.Local.json`). |
| DryRun + Portal | **DryRun klickt immer mit**: Klickstrecke im echten Portal bis vor „Absenden“, Absenden im DryRun per Code gesperrt. Antrag bleibt als **Entwurf** stehen, sofern das Portal das kann (prüfen beim codegen). **Doppelte Entwürfe bei wiederholten DryRuns werden in Kauf genommen.** |
| Portal-Vorlage | Martin nimmt mit `playwright codegen` einen Testantrag bis vor „Absenden“ auf (Skript + Screenshots in den Scratchpad); daraus entsteht der Adapter. Umfang **nur Netzanmeldung**; Fertigmeldung im Portal ist ein eigenes Feature. |

## Bezug zu Konzepten und Beschlüssen

- `docs/context/meetings/2026-11-09-termin-4-review.md`: Portal, kWp, unterschriebene Variante – wird umgesetzt.
- `docs/konzept/prozesssteuerung.md` + `02-architektur.md`: **Bewusste Abweichung** – DryRun war „kein externer Kontakt“. Ab PR C füllt DryRun das Portal Netze Duisburg aus (ohne Absenden). Wird in beiden Dokumenten nachgezogen.
- `02-architektur.md`, Abschnitt Reonic: „Die NAB-Datenkarte liest die Komponenten weiter aus Reonic (Hauptvariante)“ → wird auf die unterschriebene Variante geändert.
- `02-architektur.md`, Abschnitt Netze Duisburg: „Portal oder Mail ist offen“ → Portal entschieden.
- `docs/konzept/netze-duisburg-adapter.md`: Adressen, Errichter, Datenblattwerte, 25 kW, Versand.
- Harte Regeln: keine PII in Logs (Screenshots des Portals enthalten Kundendaten → nie ins Log, nur auf das Volume), DryRun bleibt Default, nie doppelt absenden (Ledger bleibt der einzige Weg nach draußen).
- Memory: **Reonic und HubSpot nur lesend.** Kein Schreiben nach HubSpot (`HubSpot__WriteEnabled` bleibt `false`), keine Schreibzugriffe in Reonic. Gilt für alle Subagents.

---

## PR A – Korrekturen Netzanmeldung (`feature/duisburg-netzanmeldung-fixes`)

### A1 25-kW-Grenze auf kWp
- `src/Netzbetreiber/PvAutopilot.Netzbetreiber.NetzeDuisburg/NetzeDuisburgAdapter.cs`: `ValidateNetzanmeldung` prüft nur `card.GesamtleistungKwp >= MaxLeistungKw`; Meldung „Anlage mit {x} kWp: Verfahren ab 25 kWp ist noch nicht automatisiert.“; TODO entfernen.
- Tests: 24,99 kWp mit 30 kW WR-Leistung → kein Problem; 25,0 kWp → Problem.

### A2 Unterschriebene Reonic-Variante
- `src/Sources/PvAutopilot.Sources.Reonic/ReonicPlanningDataSource.cs`: statt `primaryOfferVariantId` die Variante `signedVariantId` der jüngsten Signaturanfrage mit Status `signed` laden. Auswahl der Signaturanfrage aus `ReonicSignedOrderSource` in einen gemeinsamen Helfer ziehen (keine Duplikation).
- Keine unterschriebene Signaturanfrage → Problem „Reonic: kein unterschriebenes Angebot“ (fachlich, landet wie die übrigen `PlanningData.Problems` als HubSpot-Task). Variante nicht ladbar → „Reonic: unterschriebene Variante nicht gefunden“.
- Doku-Kommentar und `NetzanmeldungChecklist`-Kommentar anpassen.
- Log: `Reonic-Projekt {ReonicProjectId}: unterschriebene Variante {VariantId} aus Signatur {SignatureRequestId}` (Information).
- Tests: jüngste `signed` gewinnt gegen ältere und gegen `awaitingSignature`; keine `signed` → Problem, keine Komponenten; Hauptvariante wird nicht mehr gelesen.

### A3 Betreiberadresse in den Formularen
- `src/Netzbetreiber/PvAutopilot.Netzbetreiber.NetzeDuisburg/Forms/NetzeDuisburgFormGenerator.cs`: E.1 Anschlussnehmer/Eigentümer und Anlagenbetreiber → `card.Betreiberadresse ?? card.Anlagenadresse`. Anlagenanschrift, Zählerstandort und Anschlussnutzer bleiben `Anlagenadresse`; Anschlussnutzer-Name = Anlagenbetreiber (unverändert, im Code kommentieren).
- Tests: Datenkarte mit abweichender Betreiberadresse → E.1-Felder Anschlussnehmer/Betreiber = Betreiberadresse, Anlagenanschrift = Anlagenadresse, Zählerantrag Anschlussnutzer = Anlagenadresse; ohne Betreiberadresse (alte Datenkarte) → Anlagenadresse.

### A4 Errichter Straße, PLZ/Ort, Telefon, E-Mail
- `src/PvAutopilot.Core/DataCard/ErrichterOptions.cs` und `Anlagenerrichter` um `Strasse`, `PlzOrt`, `Telefon`, `Email` (optional) erweitern. Kontaktfelder kommen immer aus der Instanz, auch wenn Firma/Ort am Deal überschrieben sind (Annahme, siehe unten).
- Formulare E.3 und E.8: Errichter-Straße/Telefon/E-Mail füllen, soweit die Vorlage Felder dafür hat (`NetzeDuisburgFormFields`); E.1 nur, wenn die Vorlage Felder hat.
- `config/instances/reinsolar/instance.json`: Schlüssel leer anlegen.
- Kein Logging der Werte.
- Tests: Werte gesetzt → Felder gefüllt; leer → Felder leer, kein Fehler.

### A5 Kanal Portal als Default
- `NetzeDuisburgOptions.Channel` Default `Portal`, Kommentar „Beschluss 09.11.“; `instance.json` `"Channel": "Portal"`.
- Test: ohne Konfiguration liefert `Channel` den Portal-Kanal.

### A6 instance.json mit echten HubSpot-Namen (Hauptsitzung, kein Code)
- Host lokal mit `Instance__ConfigFile` und HubSpot-Token aus `appsettings.Local.json` starten, `GET /admin/hubspot/structure` abrufen (nur Struktur, keine Deal-Daten), Ausgabe nicht ins Repo.
- Zuordnungsvorschlag (Start-Stage, Storno-Stage, `Properties.*`, `EinspeiseartValues`) Martin vorlegen; nach Bestätigung eintragen. Properties, die es in HubSpot noch nicht gibt (Freigaben, Einspeisezusage, MaStR-Login …), bleiben leer → Regel inaktiv (Warnung beim Start, gewolltes Verhalten).

### Doku A
- `docs/konzept/netze-duisburg-adapter.md` (Prüfung kWp, Adressen, Errichter), `docs/konzept/reonic-adapter.md` + `02-architektur.md` (unterschriebene Variante, Portal entschieden), `docs/konfiguration.md` (Errichter-Schlüssel, Channel-Default).
- `docs/context/05-status-offene-fragen.md` auf Stand 06.12. bringen (Beschlüsse 09.11., PR #3 gemergt, Fortschritt).

---

## PR B – Datenblätter: SharePoint, Dokumentabruf, KI-Werte (`feature/datasheets-sharepoint-ai`)

### B1 Dokumentabruf (Bytes zu einem `DocumentRef`)
- Core: `IDocumentContentResolver` (`DocumentRef` → `Stream`/`byte[]` + Content-Type), je Quelle ein Handler (`reonic-catalog`, `reonic-checklist`, `reonic-signature` über `ReonicFileDownloader` bzw. HTTP, `sharepoint` über Graph, HubSpot-Dateien über den HubSpot-Adapter). Vorher prüfen, ob die Ablage (`IDocumentArchive`) schon etwas Vergleichbares hat – dann das nutzen bzw. herausziehen.
- Unbekannte Quelle → technischer Fehler. Größenlimit (z. B. 25 MB) → fachliches Problem.
- Log: Quelle, Dokumentart, Größe – nie Referenz/URL/Dateiname.
- Tests: Zuordnung je Quelle, unbekannte Quelle, Größenlimit.

### B2 SharePoint-Adapter
- `src/Sources/PvAutopilot.Sources.SharePoint/`: Graph-Token per Client-Credentials (`Graph__TenantId`, `Graph__ClientId`, `Graph__ClientSecret`), Ordner `{ProductRootPath}/{Hersteller}/{Modell}/` auflisten (Namen bereinigt: `/`, `\`, `:` usw. → `-`; URL-kodiert), Dateien über `SharePoint:DocumentPatterns` (Dokumentart → Liste von Regex, Groß/klein egal) zuordnen. Default-Muster für `Einheitenzertifikat`, `NaSchutzZertifikat`, `NaSchutzPruefbericht`; **kein** Default für `Datenblatt` (kommt aus Reonic, keine Doppelanhänge).
- Nicht konfiguriert (`SiteId`/`DriveId` leer) → leere Liste + **einmalige** Warnung beim Start; Ordner nicht vorhanden → leere Liste + Warnung `Keine Produktunterlagen in SharePoint: {Hersteller} {Modell}` (Produktnamen sind keine PII). Datei passt zu keinem Muster → Debug-Log mit Anzahl. Graph 5xx/Timeout → technischer Fehler (Retry der Prozesssteuerung); 401/403 → technischer Fehler mit klarer Meldung.
- Behebt nebenbei: Heute wirft der Aggregator wegen `NotImplementedException` immer.
- Konfiguration in `docs/konfiguration.md` und `config/instances/reinsolar/.env.example` (Graph-Secrets).
- Tests mit simulierten Graph-Antworten: Zuordnung per Muster, unbekannte Datei ignoriert, Ordner fehlt, nicht konfiguriert, Sonderzeichen im Modellnamen, Token-Abruf.

### B3 KI-Auslesen der Datenblätter
- Core: `IDatasheetReader` → `DatasheetValues` (alle Werte nullable). Werte:
  - Wechselrichter: Scheinleistung (kVA), Wirkleistung (kW), Bemessungsstrom (A), Verschiebungsfaktor cos φ (min), Phasen, U>-Einstellwert (V), falls angegeben.
  - Speicher: nutzbare Kapazität (kWh), Kopplung AC/DC, Phasen des Umrichters, Inselnetz-/Ersatzstromfähigkeit, Umrichter Hersteller/Typ, Scheinleistung, Wirkleistung, Bemessungsstrom, Verschiebungsfaktor.
- Neues Projekt `src/Ai/PvAutopilot.Ai.OpenAi` (Adapter wie Reonic: Options mit `SectionName`, `ValidateOnStart`, `AddOpenAi()`): HttpClient gegen die Responses API, PDF als Datei-Eingabe, **Structured Outputs** mit festem JSON-Schema; Prompt verlangt `null` statt Schätzung. Optionen `OpenAI:ApiKey` (ENV, Secret), `OpenAI:Model` (Pflicht, sobald ein Key gesetzt ist – sonst Startabbruch), `OpenAI:TimeoutSeconds`. Ohne Key: Reader deaktiviert, Felder bleiben leer, einmalige Warnung.
- Fehler: 429/5xx/Timeout → technischer Fehler (Retry); Antwort nicht schemakonform → Werte leer + Warnung. Nie Antwort-Bodies loggen; Log: Produkt, Modell, Anzahl gefundener Werte, Tokens.

### B4 Cache und Korrektur
- Tabelle `product_datasheet_values` (EF-Migration): Hersteller, Modell, Produktart, SHA-256 des Datenblatts, Werte (JSON), Herkunft `ki`/`manuell`, KI-Modell, Zeitstempel; eindeutig je (Hersteller, Modell, Hash).
- Ablauf: Hash des Datenblatts → Treffer im Cache nutzen, sonst KI, Ergebnis speichern. **Manuelle Werte gewinnen** und werden nie von der KI überschrieben (auch nicht bei neuem Hash: dann Warnung „Datenblatt geändert, manuelle Werte prüfen“).
- Admin-Endpunkte (wie die übrigen `/admin`-Routen abgesichert): `GET /admin/products/datasheet-values`, `PUT /admin/products/datasheet-values/{id}` (setzt Herkunft `manuell`), `DELETE …/{id}` (erzwingt neues Auslesen).
- Tests: Cache-Treffer ruft KI nicht; neuer Hash ruft KI; manueller Wert bleibt; zwei gleichzeitige Läufe → ein Eintrag (Unique-Constraint, Konflikt wird gelesen statt geworfen).

### B5 Einbindung in Datenkarte und Formulare
- `NabDataCardAggregator`: für jeden Wechselrichter und den Speicher das Reonic-Datenblatt (`DocumentKind.Datenblatt`, Quelle `reonic-catalog`) über B1 laden, Werte über B4 holen und in die Datenkarte übernehmen. Neue nullable Felder an `WechselrichterPosition` (`BemessungsstromA`, `Verschiebungsfaktor`, `UGroesserV`) und `Batteriespeicher` (`NutzbareKapazitaetKwh`, `Phasen`, `Inselnetzfaehig`, `Umrichter…`); `ScheinleistungKva` und `Kopplung` nur füllen, wenn leer. Alte gespeicherte Datenkarten bleiben lesbar.
- Herkunft: Datenkarte merkt sich je Produkt „KI“/„manuell“; die Audit-Notiz der Netzanmeldung nennt die Produkte mit KI-Werten (Mechanismus der bestehenden Audit-Notizen; schreibt nur mit `HubSpot__WriteEnabled`).
- Formulare: E.2 max. Scheinleistung (Summe Scheinleistung × Anzahl, nur wenn für alle WR bekannt); E.3 nutzbare Kapazität, Inselnetz bildendes System, Wechselstrom/Drehstrom aus den Phasen des Speicher-Umrichters (1 → Wechselstrom, 3 → Drehstrom), Umrichter Hersteller/Typ, Anzahl, Verschiebungsfaktor, Scheinleistung, Wirkleistung, Bemessungsstrom; E.8 max. Scheinleistung und U> beim integrierten NA-Schutz.
- Tests: Werte landen in den richtigen Feldern; fehlender Wert → Feld leer; Scheinleistungssumme nur bei vollständigen Werten; Datenkarte ohne neue Felder (Altbestand) erzeugt weiter Formulare.

### Test mit echten Daten (Hauptsitzung, nach grünen Tests)
- 1–2 Datenblätter aus einem echten Reonic-Projekt (nur lesend) mit Martins Key auslesen und Ergebnis mit dem PDF vergleichen. Datenblätter enthalten keine personenbezogenen Daten.

### Doku B
- `docs/konfiguration.md` (SharePoint, Graph, OpenAI, Admin-Endpunkte), `.env.example`, neues Konzept `docs/konzept/datenblatt-werte.md`, `netze-duisburg-adapter.md` (Felder nicht mehr „bewusst leer“), `02-architektur.md` (KI-Einsatz Datenblätter umgesetzt).

---

## PR C – Portal-Klickstrecke Netze Duisburg (`feature/netze-duisburg-portal`)

**Voraussetzung:** Martins codegen-Skript (Netzanmeldung < 25 kWp, mit Speicher, bis vor „Absenden“) + Screenshots jeder Seite; dabei klären: Gibt es „Entwurf speichern“? Wie heißt die Vorgangs-/Entwurfsnummer? Wie läuft der Upload?

### C1 DryRun mit Probelauf im Kanal (heikel)
- `ISubmissionChannel` um `Task<string?> RehearseAsync(ApplicationPackage, CancellationToken)` erweitern (Default-Implementierung: nichts tun, `null`). `SubmissionGate` ruft im DryRun nach `RecordDryRunAsync` den Probelauf auf. Fehler im Probelauf → technischer Fehler wie bisher (Retry, dann blockiert), Ledger bleibt `DryRun`.
- Doppelte Entwürfe bei Wiederholung sind akzeptiert (Festlegung); kein Ledger-Abgleich.
- **Absenden-Sperre doppelt:** (1) `RehearseAsync` und `SendAsync` teilen sich die Ausfüll-Strecke, nur `SendAsync` ruft den Absenden-Schritt auf; (2) der Absenden-Schritt prüft ein Flag der Portal-Sitzung (`SubmitAllowed`, nur in `SendAsync` gesetzt) und wirft sonst `InvalidOperationException`.
- Watchdog/Review/Live unverändert. `Submission:ContinueAfterDryRun` unverändert.

### C2 Portal-Kanal (Playwright)
- `NetzeDuisburgPortalChannel` + `NetzeDuisburgSelectors` (alle Selektoren zentral) + Ablauf-Klasse hinter einer schmalen Schnittstelle (`INetzeDuisburgPortalSession`: Login, Antrag anlegen, Seiten füllen, Dateien hochladen, Entwurf speichern, Absenden), damit der Ablauf ohne Browser testbar ist.
- Felder aus der Datenkarte gemäß codegen (Zuordnung im Konzept dokumentieren); Formulare und Anhänge über B1 hochladen.
- Live/Review: Absenden, Vorgangsnummer als `ExternalReference`; Fehler vor dem Absenden-Klick → `SubmissionNotSentException`, danach → unklarer Versand (bestehender Ledger-Mechanismus).
- Screenshots je Seite und bei Fehlern auf das Volume (`Netzbetreiber:NetzeDuisburg:ScreenshotDirectory`), nie ins Log (enthalten Kundendaten); Pfad im Log nur als Vorgangs-ID.
- Zugangsdaten: `Netzbetreiber__NetzeDuisburg__PortalUser`, `__PortalPassword` (ENV, `.env.example`).
- Dockerfile: Playwright-Browser (Chromium) und Abhängigkeiten installieren, falls noch nicht vorhanden.

### Tests C
- Gate: DryRun ruft `RehearseAsync`, nie `SendAsync`; Live ruft `SendAsync`; Fehler im Probelauf → technischer Fehler, Ledger `DryRun`.
- Ablauf mit Fake-Sitzung: Probelauf ruft nie Absenden; Absenden ohne Flag wirft; Reihenfolge Login → Anlegen → Füllen → Upload → (Entwurf) → (Absenden); Fehler vor/nach Absenden → richtige Exception.
- Selektoren/Playwright selbst: manueller DryRun gegen das echte Portal (Hauptsitzung mit Martin), kein automatisierter Test.

### Doku C
- `docs/konzept/prozesssteuerung.md` + `02-architektur.md` (DryRun mit Portal-Probelauf), `netze-duisburg-adapter.md` (Portal-Feldzuordnung), `docs/konfiguration.md`, `.env.example`.

---

## Annahmen und offene Punkte

- **Errichter-Kontakt** kommt immer aus der Instanz, auch wenn Firma/Ort am Deal überschrieben werden (heute gibt es nur reinsolar als Errichter).
- **Wechselstrom/Drehstrom (E.3)** aus den Phasen des Speicher-Umrichters statt aus der Dataflow-Regel „AC → Wechselstrom, DC → Drehstrom“.
- **Werte von Martin:** Errichter-Kontaktdaten, OpenAI-Modell, codegen-Skript.
- **Von Michael (blockiert nur echte Läufe, nicht den Code):** Graph-App-Registrierung (Sites-Leserecht) und SharePoint-Ordnerstruktur, HubSpot-Properties für Freigaben/Ereignisse, Unterschrift als Bild, Schreibfreigabe HubSpot.
- **Nicht in diesem Plan:** Lageplan-Adapter, Unterschrift, E.8 ab „Symmetrie“, Fertigmeldung im Portal, MaStR, Bestätigung „Änderungen an der Anlage“, Graph-Mail, ZEREZ (API laut FAQ nur für Netzbetreiber – später als weitere Quelle hinter `IDatasheetReader` prüfen).
- **Zeit:** A ist bis Montagmittag realistisch, B bis Montagabend knapp, C hängt am codegen-Skript; für Dienstag mindestens A + B, C als Probelauf, wenn das Skript bis Montagvormittag da ist.
