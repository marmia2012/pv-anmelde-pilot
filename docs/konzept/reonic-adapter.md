# Reonic-Adapter: interne Checkliste und Datenabruf

Stand: 03.11.2026 · intern (nicht für reinsolar). Code: `src/Sources/PvAutopilot.Sources.Reonic/`.
Das Dokument für Michael ist [reonic-checkliste.md](reonic-checkliste.md). Der Adapter setzt dessen **Empfehlung** um, nicht die vollständige 71-Felder-Tabelle. Bestätigt Michael die Empfehlung nicht, muss der Adapter angepasst werden (siehe „Offen“).

## Umgesetzte Variante (keine Doppelstrukturen)

| Daten | Quelle | Konzept |
|---|---|---|
| Module, WR, Speicher, Wallbox inkl. Hersteller, Modell, Anzahl | unterschriebene Variante (`signedVariantId` der jüngsten Signaturanfrage mit Status `signed`) → `systems.*.lineItems` + ausgewählte `optionalBundles` | 4.1 |
| Wp, AC-Leistung, Phasen, Kapazität, Ladeleistung | Katalog, **angebotene** Komponentenversion (`componentVersionId`) | 4.1 |
| Datenblätter | Katalog `datasheetUrl` | 4.1 / 4.7 |
| Hauptzählernummer | Projektfeld `meterNumber` | 4.3 |
| Schaltplan | Datei im Schaltplan-Platz der Checkliste „Baustellendokumentation“ (`Reonic:Schaltplan:*`; PDF-Export nur Rückfall), Fallback: Platz „Übersichtsschaltplan“ der Beratung | siehe „Schaltplan aus der Baustellendokumentation“ unten |
| Kaskade, Bestandszähler 1–4, Neuerrichtung/Erweiterung, Messkonzept, Fotos, Schaltplan-Fallback | Checkliste „Beratung“ (Vorlage `Reonic:ChecklistTemplateId`, Segment „Netzanmeldung – Zähler und Messkonzept“), seit Termin 5 (09.12.2026) | siehe „Checkliste Beratung“ unten |
| ZEREZ-ID je Wechselrichter/Speicher (Wallbox optional) | Komponentenfeld laut `Reonic:ZerezId:Field`/`Pattern` (Default `articleNumber`) | siehe „ZEREZ-ID“ unten |
| Formularwerte aus Datenblättern (kVA, Kopplung, nutzbare kWh, Inselnetz …) | noch nicht umgesetzt (Produktstamm + KI) | 4.7 |

Damit entfallen in der Checkliste #1, #34–66 und #68–71. Die Checkliste ist in `Checklist/NetzanmeldungChecklist.cs` beschrieben (Keys, Titel-Fallback, Auswahlwerte).

## Ablauf `ReonicPlanningDataSource`

1. `GET /residentialProjects/{id}` → `meterNumber`
2. `GET /residentialProjects/{id}/signatureRequests` → jüngste Anfrage mit Status `signed` (gemeinsame Auswahl mit der Auftragsübernahme, `Mapping/SignatureSelector`); dann `GET /residentialProjects/{id}/variants/{signedVariantId}`. Die Hauptvariante (`primaryOfferVariantId`) wird nicht mehr gelesen; ohne unterschriebenes Angebot: Problem „Reonic: kein unterschriebenes Angebot“, kein Fallback
3. je eindeutiger Komponentenversion **relevanter Typen** `GET /components/{componentId}/versions/{versionId}` (Module, WR, Mikro-WR, All-in-one, Speicher, Wallbox; Montage, Kabel, Optimierer usw. werden nicht geladen)
4. `GET /checklists/{id}/{Reonic:ChecklistTemplateId}` (Antwort `{ "data": … }`). Der frühere Endpunkt `GET /checklists/{id}?stage=…` ist bei Reonic seit 04.12.2026 veraltet (Abschaltung 31.03.2027) und liefert die alten Typen `radio`/`image`; `Reonic:ChecklistStage` entfällt.

## Checkliste Beratung (Vorlage Version 15, Termin 5)

Typen: `selection` (`selectedOptionId` + `options[{id,title}]`), `freetext` (`text`), `files` (`slots[].attachments[{attachmentType,url}]`). Blöcke, Segmente und Items haben `visible`; **`visible=false` wird ignoriert** (durch Bedingung ausgeblendet). Zuordnung über den Titel (`NetzanmeldungChecklist.TitleFallback`; ein `[key: …]` in der Beschreibung hat weiter Vorrang). Fehlt die Vorlage im Projekt (404), ist das ein fachliches Problem „Checkliste „Beratung“ nicht im Projekt“.

| Frage | Datenkarte |
|---|---|
| Bestandszähler 1–4: Nummer, „Was versorgt er derzeit?“, „Genaue Bezeichnung“ | `Zaehler` (Nummer, Lage, Bezeichnung); Einbauort und Bauform fehlen in der Checkliste: **leer, kein Problem** |
| „Was passiert mit dem bisherigen Zähler?“ | „Bleibt bestehen“ = kein Wechsel, „Wird gewechselt“ = Tausch gegen Zweirichtungszähler, „Wird abgemeldet und ausgebaut“ = Ausbau, „Noch zu prüfen“ = fachliches Problem |
| „Gibt es noch weitere Netzbetreiberzähler?“ / Freitext „Weitere Zähler“ / „mehr als 4“ | fachliches Problem: manuelle Prüfung, **kein automatischer Versand** |
| „Wie viele Netzbetreiberzähler sind aktuell vorhanden?“ | wird nicht verlangt (die Zählerliste ergibt sich aus den sichtbaren Bestandszählern) |
| Kaskadenschaltung, Zählernummer der Wärmepumpe | `Kaskadenschaltung`; Wärmepumpen-Zähler Pflicht bei Kaskade, sofern die Frage sichtbar ist |
| Neuerrichtung / „Erweiterung einer bestehenden Anlage“ | `Installationsart`; Erweiterung = Bestandsanlage |
| Geplantes Messkonzept (MK1 / MK2 / MK8, Bemerkung bei „Sonstiges“) | `Messkonzept` (kanonischer Wert); **Einspeiseart wird daraus abgeleitet**: MK1 = Volleinspeisung, sonst Teileinspeisung. Weicht sie von der HubSpot-Einspeiseart ab, ist das ein fachliches Problem („Widerspruch“) |
| Fotos (Hauptzähler, Zählerschrank, HAK), Übersichtsschaltplan | `Dokumente`; nur verlangt, wenn der Platz in der Checkliste existiert |

## Schaltplan aus der Baustellendokumentation

Beschluss 09.12.2026 (Plan B2), überarbeitet nach Review 10.12.: Der Schaltplan kommt aus der Checkliste **„Baustellendokumentation“**. Regelfall ist der **Direktweg**: Die dort hochgeladene Datei wird direkt geladen. Der PDF-Export der Checkliste mit Seitenschnitt ist nur noch Rückfall. Code: `Schaltplan/SchaltplanExporter`, `SchaltplanAttachmentFinder`, `SchaltplanPdf`. Aufgerufen wird er von `ReonicPlanningDataSource` nur für die Netzanmeldung (ohne `signatureRequestId`; die Auftragsübernahme liest die Baustellendokumentation nicht). Konfiguration: `Reonic:Schaltplan:ChecklistTemplateId` (leer = aus), `Reonic:Schaltplan:PageMarker` (Default „Schaltplan“), `Reonic:WriteEnabled` (Default `false`), siehe [konfiguration.md](../konfiguration.md#reonic-reonic).

**Warum der Direktweg.** Im Export steht der Item-Titel „Schaltplan“ auch dann, wenn der Platz leer ist. Mit Beispielbildern käme das Beispiel dazu, und ein als PDF hochgeladener Schaltplan wird hinten angehängt, ohne Marker. Außerdem landen Nachbar-Items derselben Seite zwangsläufig im Schnitt. Der Direktweg hat keines dieser Probleme. Er schreibt nichts in Reonic, braucht weder `WriteEnabled` noch `checklists:write` und läuft nicht asynchron. Die Datei kommt unverändert: PDFs mit allen Seiten, Bilder (JPEG, PNG) je auf eine A4-Seite gesetzt.

**Ablauf**

1. `GET /checklists/{projectId}/{Schaltplan:ChecklistTemplateId}` → Signatur des Stands (unten). 404 → fachliches Problem „Checkliste „Baustellendokumentation“ nicht im Projekt“.
2. Schaltplan-Platz suchen: Items vom Typ `schematicDiagram`/`circuitPlan` oder mit dem Marker im Titel (alle ihre Plätze), sonst Plätze mit dem Marker im Titel. Ausgeblendete (`visible=false`) und als irrelevant markierte zählen nicht. Kein Platz oder keine PDF-/Bild-Anhänge → fachliches Problem **„Schaltplan in der Baustellendokumentation nicht hochgeladen“**, **kein Export**.
3. **Direktweg:** Anhänge über ihre signierten URLs laden (Client ohne API-Key, Grenze `Documents__MaxBytes` je Datei und gesamt; nicht gespeichert) und in Reihenfolge zu einem PDF zusammensetzen (PDFsharp).
   - Nicht abrufbar (403/404/410) → technischer Fehler (Retry), weil die URL gerade frisch gelesen wurde.
   - PDF nicht lesbar → fachliches Problem.
   - Zu groß → fachliches Problem.
4. **Rückfall Export**, nur wenn ein Bild nicht einbettbar ist (z. B. HEIC/WebP):
   1. Ledger `schaltplan-export:<reonicProjekt>:<signatur>:2`, sonst `…:<signatur>` (`crm_writes`) hat eine `fileId` → nehmen. Das gilt auch ohne Schreibfreigabe.
   2. Sonst, nur mit `Reonic:WriteEnabled`: `POST /checklists/{projectId}/{templateId}/export` mit `showContactDetails`, `showIrrelevant`, `showExamples`, `showTitle` = `false` und festem Dateinamen. Backoff nur bei 429. Die `fileId` wird **sofort** im Ledger festgehalten (ohne Abbruch-Token). 400/404 → fachliches Problem „Schaltplan-Export abgelehnt“, kein Ledger-Eintrag. Ohne `WriteEnabled`: fachliches Problem mit Hinweis, im `DryRun` nur Hinweis.
   3. `GET /files/{fileId}`: 404 = PDF noch nicht fertig → `SchaltplanExportPendingException` (eine `HttpRequestException`, technisch). Hangfire wiederholt (30 s/2/10/30 min); kein Warten im Thread.
   4. **Generierung fehlgeschlagen:** Ist der Ledger-Eintrag älter als 1 h (Erstellzeit aus dem Ledger) und die Datei weiter 404, wird **einmal** neu exportiert (Schlüssel mit Suffix `:2`). Bleibt auch dieser Export über 1 h aus → fachliches Problem „Export in Reonic fehlgeschlagen“. Weil die Job-Retries zusammen nur etwa 42 min dauern, greift das erst bei einem späteren Lauf (Wiederaufnahme oder Admin).
   5. Seiten schneiden: PdfPig liest den Text je Seite, PDFsharp übernimmt die Seiten mit dem Marker. Kein Treffer → fachliches Problem „Schaltplan nicht im Export gefunden“. **Nachbar-Items** derselben Seite lassen sich dabei nicht vermeiden.

Ergebnis ist ein `DocumentRef(Schaltplan, "reonic-schaltplan", Referenz, "schaltplan.pdf")`. Die Referenz ist `checklist:<signatur>:<projekt>` (Direktweg) bzw. `export:<fileId>` und enthält nie eine URL. Den Inhalt erzeugt `ReonicSchaltplanContentSource` beim Upload neu. Beim Direktweg wird die Checkliste neu gelesen; hat sie sich seitdem geändert, gilt der aktuelle Stand (Warnung im Log). Beim Export wird die URL frisch aus `GET /files/{fileId}` geholt und gleich geschnitten.

**Fallback und Fehler**

| Baustellendokumentation | Schaltplan-Platz „Beratung“ | Ergebnis |
|---|---|---|
| Schaltplan gefunden | egal | ersetzt den Platz; dessen Dateien und Lücken („Checkliste: Übersichtsschaltplan …“) entfallen |
| Problem | gefüllt | Platz gilt; das Problem wird Hinweis „… – Schaltplan aus der Checkliste „Beratung“ verwendet“ |
| Problem | leer | fachliches Problem (HubSpot-Task) |
| Export nötig, `WriteEnabled=false`, kein Ledger-Eintrag | leer | fachliches Problem mit Hinweis auf die Freigabe; im Modus `DryRun` nur Hinweis (Audit) |
| Vorlage nicht konfiguriert | – | wie bisher, nur der Platz |

Hinweise laufen über `PlanningData.Warnings` in `DataCardAggregation.Warnings` und von dort ins Audit-Log.

**Signatur.** SHA-256 (16 Hex-Zeichen) nur über **stabile Felder** der `data`-Antwort (Positivliste, Eigenschaften sortiert):
- Stand: `templateVersion`, `lastFilledAt`, `updatedAt`, `versionHash`, `completedAt`.
- Werte: `selectedOptionId`, `text`, `checked`, `markedIrrelevant`, `visible`, `type`.
- Je Anhang: Art (`attachmentType`/`type`) und `id`, falls vorhanden. Die Anzahl ergibt sich aus der Liste.

Durchlaufen werden `blocks`, `segments`, `items`, `slots`, `attachments`. **URLs gehen nicht ein** (signiert, wechseln je Abruf), ebenso wenig alles Unbekannte. Gleicher Stand → kein zweiter Export, auch nicht über Retries. Grenze: Ein ersetztes Bild derselben Art ohne neues `lastFilledAt` und ohne Anhang-ID ergibt keinen neuen Stand. Das betrifft nur den Export-Rückfall; der Direktweg lädt immer die aktuelle Datei.

**Idempotenz, verbleibendes Fenster.** Stürzt der Prozess zwischen erfolgreicher POST-Antwort und Ledger-Eintrag ab (oder ist die Datenbank genau dann weg), oder legt Reonic den Export an und antwortet mit 5xx, stößt der nächste Versuch einen zweiten Export an. Folge: eine zusätzliche PDF-Datei im Reonic-Projekt, kein falscher Schaltplan. Parallele Läufe: der Ledger nimmt nur den ersten Eintrag, beide arbeiten mit dessen `fileId`.

**Log.** Nur Projekt-ID, `fileId`, Signatur, Anzahl Anhänge und Seiten sowie Zustände. Keine URLs, Dateiinhalte oder Antwort-Bodies.

**Annahmen, am Testprojekt zu prüfen**
- Der Schaltplan liegt in einem `files`-Item der Baustellendokumentation, dessen Titel (oder Platz-Titel) den Marker enthält, oder in einem Item vom Typ `schematicDiagram`/`circuitPlan` mit Plätzen.
- Die Anhang-URLs der Checkliste sind ohne API-Key abrufbar (wie bei der Beratung).
- Fotos kommen als JPEG/PNG. Sonst greift der Export-Rückfall; dessen Seitenschnitt braucht den Marker als Text auf der Bildseite.
- Zwei Abrufe desselben Stands ergeben dieselbe Signatur.

## ZEREZ-ID

`ZerezIdExtractor` liest die ID aus `Reonic:ZerezId:Field` (Katalogversion bzw. Position der Variante) und löst sie optional per `Reonic:ZerezId:Pattern` heraus. Fehlt sie bei Wechselrichter oder Speicher: fachliches Problem „… ohne ZEREZ-ID (Feld an der Komponente prüfen)“; bei der Wallbox optional. Die ID steht in `WechselrichterPosition`/`Batteriespeicher`/`Wallbox.ZerezId`; die Werte dazu liest `PvAutopilot.Sources.Zerez` ([datenblatt-werte.md](datenblatt-werte.md)).

Alle Requests mit `X-Authorization`. `Reonic-Cache-Control: no-cache` nur für Projekt, Variante und Checkliste; Komponentenversionen sind unveränderlich und dürfen aus dem Reonic-Cache kommen (schont das „uncached“-Limit). Backoff bei 429/5xx: 2/4/8/16 s, längeres `Retry-After` gewinnt, höchstens 60 s je Wartezeit; das HttpClient-Timeout liegt über der Summe. Fehlt `Reonic__ApiKey` oder endet `BaseUrl` nicht auf `/`, startet der Host nicht.

## Unterschriebener Auftrag (`ReonicSignedOrderSource`)

Für die Auftragsübernahme nach HubSpot ([reonic-hubspot-auftrag.md](reonic-hubspot-auftrag.md)), rein lesend:

1. `GET /residentialProjects/{id}` → zusätzlich `integrations.hubspotDealId`
2. `GET /residentialProjects/{id}/signatureRequests` → gegebene Signatur, sonst die jüngste mit `status = signed`
3. `GET /residentialProjects/{id}/variants/{signedVariantId}` → **alle** Positionen (alle Systeme + gewählte Zusatzpakete) mit `articleNumber`, `description`, `visibleToCustomer`, `unitSalesPrice` (brutto je Stück). Einkaufspreise stehen nicht im DTO.
4. Katalog der relevanten Typen über `Mapping/ComponentLoader` (dieselbe Logik wie bei der Auftragsübernahme, aus `ReonicPlanningDataSource` herausgezogen) → `ComponentMapper`

**Download `signedPdfUrl`** über `Api/ReonicFileDownloader`: eigener benannter HttpClient (`reonic-signed-files`) **ohne** `X-Authorization` und ohne Basis-URL – der API-Key darf nicht an den Host der signierten URL gehen. Nur `https`, höchstens 20 MB; 403/404/410, zu groß oder keine https-URL → `null` (fachlich). `signedPdfUrl` ist `[PersonalData]` und erscheint nie in Log oder Fehlermeldungen.

**Webhook** `POST /webhooks/reonic` (`Webhooks/ReonicWebhookValidator`, `ReonicWebhookParser`): HMAC-SHA256 mit `Reonic__WebhookSecret` über `${timestamp}.${rawBody}`, ±5 min. Ausgewertet werden `residentialOffer_signed` (Auftragsübernahme) und `project_kanbanColumnChanged` (nur `projectType = residential`, `newKanbanColumnId` = `Reonic:DetailplanungFertigColumnId` → Angebotslinks); `residentialOffer_signatureWithdrawn` (→ Job, der eine Aufgabe am Deal anlegt, idempotent je Signatur, kein Zurücksetzen); alle anderen Typen werden ignoriert. Reonic kann Ereignisse doppelt und in beliebiger Reihenfolge zustellen: Der Job „Angebotslinks“ dedupliziert über `X-Reonic-Event-Id` (Ledger `reonic-event:<id>`), die Auftragsübernahme über die Signatur-ID.

**Schalter `Reonic:OrderTransfer`** (`OrderTransferOptions`, Core): Mit `LineItems=false` meldet die Quelle keine fehlenden Bruttopreise, mit `SignedPdf=false` kein fehlendes `signedPdfUrl` (reinsolar: beide aus).

## Ablauf Sales → Projekt (Termin 5)

**Angebotslinks** (`ReonicOfferLinkSource`, nur GET): `GET /residentialProjects/{id}` (`integrations.hubspotDealId`, `customerPortalUrl`, `primaryOfferVariantId`) und `GET /links?type=residentialOffer&id={id}` (Scope `links:read`, interner Link; 404 → keiner; 401/403 → keiner, `InternalLinkDenied`, der Dienst alarmiert einmal, der externe Link wird trotzdem geschrieben). Der externe Link (Web-Ansicht „Finalisieren → Web“) hat kein API-Feld und entsteht aus `Reonic:OfferWebUrlTemplate` mit `{tenantId}` (Segment nach `/public/` in `customerPortalUrl`), `{projectId}`, `{variantId}` (URL-kodiert). Vorlage leer oder ein benötigter Wert fehlt → kein externer Link, Warnung. `customerPortalUrl` und beide Links sind `[PersonalData]` und erscheinen nie im Log.

**Verschieben nach „Auftrag erhalten“** (`ReonicProjectBoard`, `IPlanningProjectBoard`): einziger Schreibpfad des Adapters, `ReonicApiClient.UpdateKanbanPlacementsAsync` = `POST /residentialProjects/{id}/update` mit `kanbanPlacements` (Scope `projects:write`, nie zusammen mit `stage`). Vorher wird das Projekt gelesen, immer ohne Reonic-Cache (`Reonic-Cache-Control: no-cache` auch mit `Reonic:BypassCache=false`, Request-Option `CacheBypassHandler.ForceNoCache`).

Reonic-Semantik von `kanbanPlacements` (Spezifikation 3.25.0): die Liste **ersetzt alle** Platzierungen, alle Einträge müssen **in derselben Phase** liegen, nur Installationsprojekte dürfen auf mehreren Boards stehen, und eine Platzierung in einer anderen Phase **verschiebt das Projekt in diese Phase**. „Auftrag erhalten“ liegt bei reinsolar auf einem Board der Phase `installation`, das Projekt steht bei der Unterschrift in `offer`. Die Phase des Ziel-Boards steht in `Reonic:AuftragErhalten:Stage` (Default `installation`; Konfiguration statt `GET /kanbanBoards`, weil sich die Phase eines Boards nicht ändert, kein Scope `workspace:read` und kein weiterer Request nötig ist).

| Zustand | Aktion |
|---|---|
| `Reonic:AuftragErhalten` leer | nichts (`NotConfigured`), kein Request |
| schon in der Zielspalte | nichts (`AlreadyThere`) |
| Phase `installation` (andere Spalte) oder `finished`, eine Phase nach `Reonic:AuftragErhalten:Stage`, leere oder unbekannte Phase | nichts (`LaterStage`), nie zurück |
| sonst (`request`, `offer`), ohne `Reonic:WriteEnabled` | nur Info-Log (`WriteDisabled`) |
| sonst | `POST` mit **nur der Zielplatzierung** → `Moved`; bei anderer Phase wechselt das Projekt in die Phase des Ziel-Boards |

Warum nur die Zielplatzierung: Steht das Projekt in einer früheren Phase, gehören seine Platzierungen zu dieser Phase und dürfen nicht in dieselbe Liste (Reonic: 400). Steht es in derselben Phase, kann das außerhalb von `installation` nur ein Board sein, das durch die Zielplatzierung ersetzt wird; ein Projekt in `installation` wird nie verschoben. Platzierungen anderer Boards derselben Phase mitzuschicken, kommt damit nicht vor.

Der `POST` wird vom Backoff-Handler nur bei 429 wiederholt (2/4/8/16 s, `RateLimitOnly`); 5xx und 429 nach dem Backoff werfen (Job-Retry, der Zustand wird erneut gelesen), andere 4xx (auch 401/403) gelten als dauerhaft abgelehnt (`Rejected`, einmal Alarm je Signatur im `OrderTransferService`). Logs nur mit Projekt-, Board-, Spalten-ID und Phase.

## Fehlerbehandlung

- **Fachlich** (Daten fehlen oder sind unplausibel): `PlanningData.Problems`, daraus wird über den Aggregator ein HubSpot-Task. Kein Retry. Beispiele: kein unterschriebenes Angebot, unterschriebene Variante nicht gefunden, Katalogwert fehlt, bedingtes Pflichtfeld leer, unbekannter Auswahlwert, Feld doppelt, mehrere Speicher.
- **404** auf Projekt, Variante, Komponente oder Checkliste gilt als fachlich (siehe oben).
- **Technisch** (401/403/5xx nach Backoff, Netzwerk): `HttpRequestException` → Hangfire-Retry → danach „blockiert“ + Alarm. Die Message enthält nur Pfad und Status, nie den Antwort-Body.
- Problemtexte enthalten Feldnamen und Produktnamen, keine Werte wie Zählernummern oder Freitexte.

## Mapping-Regeln

- Wechselrichter: `inverter`, `microinverter`, `allInOneEnergyStorageSystem` (Letzteres zusätzlich als Speicher). Optimierer und Zubehör werden ignoriert.
- Gleiche Komponenten aus mehreren Positionen werden zusammengefasst (Anzahl addiert).
- Speicher-Kapazität = `capacity` (Wh) × Menge / 1000. Das ist die **Nennkapazität**; die nutzbare für das MaStR folgt aus dem Datenblatt.
- Wallboxen behalten ihre Anzahl; gleiche Modelle werden zusammengefasst.
- Mehr als ein Speicher- oder Wallbox-Typ → fachliches Problem (Datenkarte kennt nur einen).
- `quantityUnit` ≠ `item` → fachliches Problem, nur bei relevanten Typen.
- Checkliste: Key aus `[key: …]` in der Beschreibung (Groß-/Kleinschreibung egal), sonst Titel-Fallback. Ein ausdrücklicher Key hat Vorrang vor einem Titel-Treffer in einem anderen Block. `markedIrrelevant` = leer. Zähler werden nur bis „Anzahl Zähler“ gelesen; Zählernummer ist bei „Neusetzung“ optional.
- Messkonzept wird in der kanonischen Schreibweise gespeichert. Anhänge außer Bild/PDF sind ein fachliches Problem.
- `DocumentRef.Reference` (signierte URLs auf Kundenfotos) ist als personenbezogen markiert und wird im Log maskiert.

## Offen

- Abnahme der Empfehlung durch Michael (09.11.). Falls die Planung in Reonic die Komponenten nicht vollständig enthält: Alternative 4.2 (Auswahlliste + Produktstamm) → zusätzliches Mapping der Felder #34–66.
- Gültigkeit der Checklisten-Anhang-URLs ist nicht dokumentiert → Anhänge beim Aggregieren herunterladen und selbst ablegen (Storage fehlt noch).
- Test gegen echte Daten mit dem Read-only-Key (Requests in `reonic-checkliste-vorschlag.md`, Abschnitt 6.3).
