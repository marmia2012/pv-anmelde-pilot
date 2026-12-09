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
| Schaltplan | PDF-Export der Checkliste „Baustellendokumentation“ (`Reonic:Schaltplan:*`), Fallback: Platz „Übersichtsschaltplan“ der Beratung | siehe „Schaltplan aus der Baustellendokumentation“ unten |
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

Beschluss 09.12.2026 (Plan B2): Der Schaltplan kommt aus dem **PDF-Export der Checkliste „Baustellendokumentation“**. Code: `Schaltplan/SchaltplanExporter`, aufgerufen von `ReonicPlanningDataSource` nur für die Netzanmeldung (ohne `signatureRequestId`; die Auftragsübernahme stößt keinen Export an). Konfiguration: `Reonic:Schaltplan:ChecklistTemplateId` (leer = aus), `Reonic:Schaltplan:PageMarker` (Default „Schaltplan“), `Reonic:WriteEnabled` (Default `false`), siehe [konfiguration.md](../konfiguration.md#reonic-reonic).

**Ablauf**

1. `GET /checklists/{projectId}/{Schaltplan:ChecklistTemplateId}` → Signatur des Stands (unten). 404 → fachliches Problem „Checkliste „Baustellendokumentation“ nicht im Projekt“.
2. Ledger `schaltplan-export:<reonicProjekt>:<signatur>` (`crm_writes`) hat eine `fileId` → nehmen, weiter mit 4. Das gilt auch ohne Schreibfreigabe.
3. Sonst, nur mit `Reonic:WriteEnabled`: `POST /checklists/{projectId}/{templateId}/export` (Body `{}`, Backoff nur bei 429). Die `fileId` wird **sofort** im Ledger festgehalten (ohne Abbruch-Token), bevor irgendetwas anderes passiert. 400/404 → fachliches Problem „Schaltplan-Export abgelehnt (Checkliste leer?)“, kein Ledger-Eintrag.
4. `GET /files/{fileId}`: 404 = PDF noch nicht fertig → `SchaltplanExportPendingException` (eine `HttpRequestException`, technisch). Der Job wiederholt über Hangfire (30 s/2/10/30 min); kein Warten im Thread. Der Retry findet die `fileId` im Ledger und exportiert nicht erneut.
5. PDF über die signierte URL laden (24 h gültig; eigener Client ohne API-Key, Grenze `Documents__MaxBytes`). PDF und URL werden nicht gespeichert.
6. Seiten schneiden (`Schaltplan/SchaltplanPdf`): PdfPig liest den Text je Seite, PDFsharp setzt die Seiten mit dem Marker neu zusammen. Vergleich ohne Leerraum, Groß-/Kleinschreibung egal. Kein Treffer → fachliches Problem „Schaltplan nicht im Export gefunden“; kein lesbares PDF → fachliches Problem.

Ergebnis ist ein `DocumentRef(Schaltplan, "reonic-schaltplan", fileId, "schaltplan.pdf")`. Den Inhalt erzeugt `ReonicSchaltplanContentSource` beim Upload neu (frische URL aus `GET /files/{fileId}`, gleicher Schnitt).

**Fallback und Fehler**

| Export | Schaltplan-Platz „Beratung“ | Ergebnis |
|---|---|---|
| gefunden | egal | Export ersetzt den Platz; dessen Dateien und Lücken („Checkliste: Übersichtsschaltplan …“) entfallen |
| Problem | gefüllt | Platz gilt; das Problem wird Hinweis „… – Schaltplan aus der Checkliste „Beratung“ verwendet“ |
| Problem | leer | fachliches Problem (HubSpot-Task) |
| `WriteEnabled=false`, kein Ledger-Eintrag | leer | fachliches Problem mit Hinweis auf die Freigabe; im Modus `DryRun` nur Hinweis (Audit) |
| Vorlage nicht konfiguriert | – | wie bisher, nur der Platz |

Hinweise laufen über `PlanningData.Warnings` in `DataCardAggregation.Warnings` und von dort ins Audit-Log.

**Signatur.** Die Checklisten-Antwort hat kein dokumentiertes Versions- oder Änderungsfeld. Die Signatur ist deshalb ein SHA-256 (16 Hex-Zeichen) über eine kanonische Form der ganzen `data`-Antwort: Eigenschaften sortiert, URLs ohne Query/Fragment (signierte Anhang-URLs wechseln je Abruf), Felder mit „expire“ im Namen weggelassen. Gleicher Inhalt → gleiche Signatur → kein zweiter Export, auch nicht über Retries. Jede inhaltliche Änderung (Wert, Auswahl, neue oder ersetzte Datei) ergibt einen neuen Stand und damit einen neuen Export. Liefert Reonic ein `updatedAt`, geht es mit ein. Warum nicht `updatedAt` allein: nicht dokumentiert und nicht im DTO; fehlt es, gäbe es keine Signatur.

**Idempotenz, verbleibendes Fenster.** Stürzt der Prozess zwischen erfolgreicher POST-Antwort und Ledger-Eintrag ab (oder ist die Datenbank genau dann weg), oder legt Reonic den Export an und antwortet mit 5xx, stößt der nächste Versuch einen zweiten Export an. Folge: eine zusätzliche PDF-Datei im Reonic-Projekt, kein falscher Schaltplan. Parallele Läufe: der Ledger nimmt nur den ersten Eintrag, beide arbeiten mit dessen `fileId`.

**Log.** Nur Projekt-ID, `fileId`, Signatur, Seitenzahlen und Zustände. Keine URLs, Dateiinhalte oder Antwort-Bodies.

**Annahmen, am Testprojekt zu prüfen** (die OpenAPI-Spezifikation wurde für diesen Schritt nicht gelesen):
- Die Export-Antwort enthält die ID als `fileId` (oder `id`), direkt oder unter `data`.
- `GET /files/{fileId}` liefert die Download-URL als `url` (oder `downloadUrl`/`signedUrl`/`fileUrl`), direkt oder unter `data`, und antwortet 404, solange das PDF entsteht.
- Der Export nimmt einen leeren JSON-Body an; 400 heißt „Checkliste leer“.
- Das Export-PDF enthält den Schaltplan mit erkennbarer Überschrift auf derselben Seite (Textebene, kein reines Bild). Steht die Überschrift auf einer anderen Seite als das Bild, fehlt die Bildseite im Schnitt.
- Zwei Abrufe desselben Stands ergeben dieselbe Signatur (z. B. keine wechselnden Zeitstempel in der Antwort). Sonst stieße jeder Lauf einen Export an.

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

**Webhook** `POST /webhooks/reonic` (`Webhooks/ReonicWebhookValidator`, `ReonicWebhookParser`): HMAC-SHA256 mit `Reonic__WebhookSecret` über `${timestamp}.${rawBody}`, ±5 min. Ausgewertet wird nur `residentialOffer_signed`; Widerruf wird ignoriert.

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
