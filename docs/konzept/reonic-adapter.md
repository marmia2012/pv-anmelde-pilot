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
| Kaskade, Zähler 1–4, Neuerrichtung/Erweiterung, Messkonzept, Fotos, Schaltplan | Checkliste Phase `offer` (Konzept #2–33, #67) | Abschnitt 2 |
| Formularwerte aus Datenblättern (kVA, Kopplung, nutzbare kWh, Inselnetz …) | noch nicht umgesetzt (Produktstamm + KI) | 4.7 |

Damit entfallen in der Checkliste #1, #34–66 und #68–71. Die Checkliste ist in `Checklist/NetzanmeldungChecklist.cs` beschrieben (Keys, Titel-Fallback, Auswahlwerte).

## Ablauf `ReonicPlanningDataSource`

1. `GET /residentialProjects/{id}` → `meterNumber`
2. `GET /residentialProjects/{id}/signatureRequests` → jüngste Anfrage mit Status `signed` (gemeinsame Auswahl mit der Auftragsübernahme, `Mapping/SignatureSelector`); dann `GET /residentialProjects/{id}/variants/{signedVariantId}`. Die Hauptvariante (`primaryOfferVariantId`) wird nicht mehr gelesen; ohne unterschriebenes Angebot: Problem „Reonic: kein unterschriebenes Angebot“, kein Fallback
3. je eindeutiger Komponentenversion **relevanter Typen** `GET /components/{componentId}/versions/{versionId}` (Module, WR, Mikro-WR, All-in-one, Speicher, Wallbox; Montage, Kabel, Optimierer usw. werden nicht geladen)
4. `GET /checklists/{id}?stage=<Reonic:ChecklistStage>`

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
