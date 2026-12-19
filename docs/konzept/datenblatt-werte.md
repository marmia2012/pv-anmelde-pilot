# Datenblattwerte, Dokumentabruf und SharePoint

Stand: 06.12.2026 · Plan: [2026-12-06-netze-duisburg-netzanmeldung-komplett.md](../plans/2026-12-06-netze-duisburg-netzanmeldung-komplett.md), PR B.

Die Formulare E.2, E.3 und E.8 brauchen technische Werte, die weder Reonic-Katalog noch HubSpot liefern (Scheinleistung, Bemessungsstrom, Verschiebungsfaktor, nutzbare Kapazität …). Sie stehen im **Datenblatt** des Produkts. Eine KI liest sie aus; das Ergebnis wird je Produkt zwischengespeichert und lässt sich korrigieren. Konfiguration: [konfiguration.md](../konfiguration.md) (Abschnitte OpenAI, SharePoint, Graph, Dokumentabruf).

## Ablauf in der Datenkarte

1. Der Reonic-Adapter hängt jedem Wechselrichter und dem Speicher das Katalog-Datenblatt an (`Datenblatt`, Quelle `reonic-catalog`).
2. Der `NabDataCardAggregator` holt je Produkt (Hersteller + Modell + Produktart, ein Gerät nur einmal je Lauf) über den `DatasheetValueService` die Werte. Ist dasselbe Gerät in der Datenkarte Wechselrichter **und** Speicher (z. B. Reonic `allInOneEnergyStorageSystem`), wird es mit der Produktart `Hybrid` gelesen: Der Prompt nennt es „Hybridgerät“, alle Felder sind relevant. (Vorher wurde es als Wechselrichter gelesen und die Speicherfelder blieben leer.)
   1. Das Datenblatt wird über den Dokumentabruf geladen und mit SHA-256 gehasht.
   2. Gibt es für (Hersteller, Modell) einen **manuellen** Eintrag, gilt er immer. Ist das Datenblatt inzwischen ein anderes (anderer Hash), warnt das Log „Datenblatt geändert, manuelle Werte prüfen“; die manuellen Werte bleiben.
   3. Sonst Cache-Treffer für (Hersteller, Modell, Hash) → Werte ohne KI-Aufruf.
   4. Sonst liest der `IDatasheetReader` (OpenAI) das PDF; das Ergebnis wird gespeichert. Zwei gleichzeitige Läufe ergeben einen Eintrag (Unique-Constraint, der Verlierer liest den Gewinner). Ein Ergebnis ohne Auslesen (KI aus, Antwort nicht verwertbar) wird **nicht** gespeichert.
3. Die Werte landen in `WechselrichterPosition` (`BemessungsstromA`, `Verschiebungsfaktor`, `UGroesserV`) und `Batteriespeicher` (`NutzbareKapazitaetKwh`, `Phasen`, `Inselnetzfaehig`, `Umrichter…`, Leistungswerte). `ScheinleistungKva` (Wechselrichter), `Phasen` (Wechselrichter) und `Kopplung` werden nur gefüllt, wenn der Katalog sie nicht kennt. Alle neuen Felder sind optional; ältere gespeicherte Datenkarten bleiben lesbar.
4. `WerteHerkunft` (`Ki`/`Manuell`) merkt sich je Produkt, woher die Werte stammen. Die Audit-Notiz `datasheet-values` („Datenblattwerte per KI gelesen, bitte prüfen: …“) nennt die Produkte mit KI-Werten; als Notiz am Deal nur mit `HubSpot__WriteEnabled=true`, immer im technischen Log. Im Modus `Review` prüft ein Mensch die erzeugten Formulare vor dem Absenden.

Datenblatt über dem Größenlimit (`Documents:MaxBytes`) → die Datenkarte meldet „Datenblatt zu groß für das automatische Auslesen: Hersteller Modell“ (fachlich, HubSpot-Task).

Die Datenblattwerte sind **optional** und blockieren den Vorgang nicht (bewusste Anpassung gegenüber Plan B3, dort waren 401/403/404 technische Fehler):

| Fall | Ergebnis |
|---|---|
| Datenblatt nicht abrufbar (`DocumentUnavailableException`: Link tot, abgelaufen, keine https-URL) | Werte leer, Hinweis „Datenblatt nicht abrufbar … Hersteller Modell“ (ohne URL), Vorgang läuft weiter |
| OpenAI 401/403/404 (Key/Modell falsch), 429 mit Fehlercode `insufficient_quota` | Reader liefert „nicht gelesen“ mit Grund (`DatasheetReadResult.Failed`); Werte leer, Hinweis mit Grund und Produkt (je Produkt und Lauf einmal), **nichts im Cache** (nächster Lauf versucht es erneut) |
| OpenAI 429 Rate-Limit (ohne `insufficient_quota`), 5xx, Timeout | technischer Fehler (Exception, Retry der Prozesssteuerung) |
| 400, unvollständige oder nicht schemakonforme Antwort | Werte leer, Warnung im Log, nichts im Cache |

Die Hinweise stehen in `DataCardAggregation.Warnings`; der Schritt „Datenkarte“ schreibt sie als Audit-Eintrag `datacard-warning` („Datenkarte mit Hinweisen, bitte prüfen: …“; Serilog immer, Notiz am Deal nur mit `HubSpot__WriteEnabled=true`).

## Werte

| Wert | Wechselrichter | Speicher |
|---|---|---|
| Scheinleistung (kVA), Wirkleistung (kW), Bemessungsstrom (A) | ja | Umrichter des Speichers |
| Verschiebungsfaktor cos φ (kleinster Wert) | ja | Umrichter des Speichers |
| Phasen (1/3) | ja | Umrichter des Speichers |
| Spannungssteigerungsschutz U> (V), falls angegeben | ja | – |
| Nutzbare Kapazität (kWh) | – | ja |
| Kopplung AC/DC | – | ja |
| Inselnetz-/Ersatzstromfähigkeit | – | ja |
| Umrichter Hersteller / Typ | – | ja |

Alle Werte sind nullable: `null` = im Datenblatt nicht angegeben. Die KI bekommt immer das volle Schema (ein Hybridgerät ist Wechselrichter und Speicher); der Prompt verlangt `null` statt einer Schätzung und erlaubt nur Einheitenumrechnung. Unplausible Werte (≤ 0, cos φ > 1, Phasen außerhalb 1–3) werden verworfen. Offen: bei mehreren gleichen Speichermodulen gilt der Datenblattwert für das Produkt, nicht multipliziert mit der Anzahl.

## ZEREZ (Termin 5, 09.12.2026)

Reihenfolge je Wert: **ZEREZ → Katalog → KI** (Quelle je Wert im Debug-Log, nur Feldname und Quelle). ZEREZ liefert Scheinleistung (`ScheinleistungKva` aus „max. Scheinleistung“), Bemessungsstrom sowie beim Speicher Wirk-/Scheinleistung und Strom; cosφ, U>, Phasen, nutzbare Kapazität und Kopplung bleiben Katalog/KI. Die ZEREZ-ID kommt aus Reonic ([reonic-adapter.md](reonic-adapter.md)).

- `IUnitRegister` (Core) → `PlaywrightUnitRegister` (`src/Sources/PvAutopilot.Sources.Zerez`): nur lesend, ohne Login, Selektoren zentral in `ZerezSelectors` (Platzhalter bis zur Aufnahme per Codegen; **ohne aufgenommene Selektoren ist der Leser inaktiv**, Warnung beim Start). Ergebnisse (`RegisteredUnit`) werden im Postgres-Cache `zerez_units` gehalten (Migration `ZerezUnits`); ein Treffer im Cache ruft den Leser nicht mehr auf, „nicht gefunden“ wird nicht gespeichert. Admin-Endpunkte zum Ansehen, Korrigieren (Herkunft `manuell`, hat Vorrang) und Löschen: [konfiguration.md](../konfiguration.md).
- Die ZEREZ-ID steht in E.2/E.3 in den **Bemerkungen** (die Formulare haben kein Feld für die Zertifikatsnummer). **E.8 hat weder Bemerkungs- noch Freitextfeld**, dort steht die ZEREZ-ID nicht (bewusste Abweichung, mit Michael klären).
- Im Log nie Seiteninhalte, nur ID und Trefferzahlen.

## Gesamtkapazität des Speichers (B4, geschlossen)

E.3 „Nutzbare Speicherkapazität“ = **Katalogsumme** (`Batteriespeicher.KapazitaetKwh`, Summe aller Speicherpositionen). Die KI-Angabe „nutzbare Kapazität“ aus dem Datenblatt überschreibt sie nicht und wird nicht mit der Anzahl multipliziert; sie ist nur Fallback, wenn die Katalogsumme fehlt (0). Die frühere offene Frage ist damit entschieden.

## Formularfelder

| Formular | Feld | Quelle |
|---|---|---|
| E.2, E.8 | Max. Scheinleistung (kVA) | Summe Scheinleistung × Anzahl, **nur wenn für alle Wechselrichter bekannt**, sonst leer |
| E.3 | Nutzbare Speicherkapazität | `Speicher.NutzbareKapazitaetKwh` |
| E.3 | Inselnetz bildendes System | angehakt, wenn `Inselnetzfaehig = true` |
| E.3 | Wechselstrom / Drehstrom | Phasen des Speicher-Umrichters: 1 → Wechselstrom, 3 → Drehstrom (statt der Dataflow-Regel „AC → Wechselstrom, DC → Drehstrom“) |
| E.3 | Umrichter Hersteller/Typ, Anzahl (1) | `UmrichterHersteller`, `UmrichterTyp`; Anzahl nur, wenn der Umrichter genannt ist |
| E.3 | Umrichter Verschiebungsfaktor, Scheinleistung, Wirkleistung, Bemessungsstrom | `Speicher.Verschiebungsfaktor`, `ScheinleistungKva`, `WirkleistungKw`, `BemessungsstromA` |
| E.8 | Integrierter NA-Schutz: eingestellter Wert U> | `UGroesserV`, nur wenn alle Wechselrichter denselben Wert haben |

Fehlender Wert → Feld bleibt leer, kein Fehler.

## Korrektur und Cache

Tabelle `product_datasheet_values` (Hersteller, Modell, Produktart, SHA-256 des Datenblatts, Werte als JSON, Herkunft `ki`/`manuell`, KI-Modell, Zeitstempel), eindeutig je (Hersteller, Modell, Hash). Hersteller und Modell werden beim Schreiben und Suchen gleich auf die Spaltenlänge (200 Zeichen) gekürzt. Nur eine Unique-Verletzung (Postgres `23505`) gilt als Konflikt paralleler Läufe; andere Datenbankfehler laufen als technischer Fehler weiter.

Die Produktart ist **nicht** Teil des Cache-Schlüssels. Einträge von All-in-One-Geräten, die vor der Hybrid-Regel einseitig als `Wechselrichter` gelesen wurden (nur lokal/Staging), gelten weiter, bis sie per `DELETE /admin/products/datasheet-values/{id}` entfernt und dadurch neu (als `Hybrid`) ausgelesen werden.

Admin-Endpunkte (Header `X-Admin-Key`):

- `GET /admin/products/datasheet-values` – ansehen
- `PUT /admin/products/datasheet-values/{id}` – korrigieren, setzt die Herkunft auf `manuell`; die KI überschreibt manuelle Werte nie
- `DELETE /admin/products/datasheet-values/{id}` – erzwingt neues Auslesen

Korrigierte Werte gelten für spätere Datenkarten; bereits erzeugte Datenkarten ändern sich nicht (neue Revision bzw. erneuter Lauf).

## KI-Adapter (OpenAI)

`src/Ai/PvAutopilot.Ai.OpenAi`, Schnittstelle `IDatasheetReader` (Core). `POST https://api.openai.com/v1/responses`, das PDF als `input_file` (base64), Antwort als Structured Output (`text.format` = `json_schema`, `strict`), `store = false`. Modell: `OpenAI:Model`, kein Default im Code. Ohne `OpenAI:ApiKey` ist der Reader aus (Werte leer, einmalige Warnung beim Start). Nur Datenblätter aus dem Reonic-Katalog werden gelesen; SharePoint liefert keine Datenblätter. Später kann ein weiterer Reader (z. B. ZEREZ) hinter dieselbe Schnittstelle.

Datenschutz: Datenblätter sind Herstellerdokumente ohne Personenbezug. Gesendet wird nur das PDF samt Gerätename; die Logs enthalten Produkt, Anzahl gefundener Werte und Tokens, nie Antwort-Bodies.

## Dokumentabruf

`IDocumentContentResolver` (Core) liefert Bytes, Content-Type und Dateiname zu einem `DocumentRef`; je Quelle eine `IDocumentContentSource`:

| `DocumentRef.Source` | Quelle | Abruf |
|---|---|---|
| `reonic-catalog`, `reonic-checklist`, `reonic-signature` | Reonic | `ReonicFileDownloader` (https, ohne API-Key) |
| `sharepoint` | SharePoint | Graph `drives/{drive}/items/{id}/content` |
| `hubspot` | HubSpot-Dateien | signierte Download-URL (`files/v3/files/{id}/signed-url`), Download ohne Bearer-Token |

Unbekannte Quelle, fehlende Datei, abgelaufene Signatur → `DocumentUnavailableException` (beim Portal-Upload technisch, beim Datenblatt-Auslesen nur ein Hinweis). Größer als `Documents:MaxBytes` → `DocumentTooLargeException` (fachlich). Das Log nennt Quelle, Dokumentart und Größe, nie Referenz, URL oder Dateiname. Der Resolver ist die Grundlage für den Portal-Upload (PR C).

## SharePoint

Zertifikate je Produkt liegen unter `{ProductRootPath}/{Hersteller}/{Modell}/` (Annahme; Ordnerstruktur und Graph-App-Registrierung liefert Michael). Der Adapter listet den Ordner über Graph und ordnet die Dateien über `SharePoint:DocumentPatterns` (Dokumentart → Regex-Liste auf den Dateinamen) zu. Standardarten: `Einheitenzertifikat`, `NaSchutzZertifikat`, `NaSchutzPruefbericht`; kein Standard für `Datenblatt`. Namen im Pfad werden bereinigt und URL-kodiert (Sonderzeichen im Modellnamen). `DocumentRef.Reference` ist die Drive-Item-ID.

Nicht konfiguriert → leere Liste, einmalige Startwarnung. Ordner fehlt → leere Liste und Warnung `Keine Produktunterlagen in SharePoint: <Hersteller> <Modell>` (kein fachliches Problem; das Paket weist fehlende optionale Anhänge ohnehin aus). Mehr als 20 Seiten (je 200 Einträge) → Abbruch mit Warnung (Hersteller, Modell, Seitenzahl). Graph 401 → Token verwerfen, Anfrage einmal mit neuem Token wiederholen. Datei ohne passendes Muster → Debug-Log mit Anzahl.
