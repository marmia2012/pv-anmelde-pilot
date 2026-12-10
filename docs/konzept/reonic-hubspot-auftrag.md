# Auftragsübernahme Reonic → HubSpot nach der Unterschrift

Stand: 09.12.2026 · intern. Pläne: [2026-11-10-reonic-hubspot-auftrag.md](../plans/2026-11-10-reonic-hubspot-auftrag.md), [2026-12-09-nab-karte-mastr-kontakt.md](../plans/2026-12-09-nab-karte-mastr-kontakt.md) (NAB-Karte). Beschluss: Termin 4 (09.11.), ersetzt die bisherige Übertragung per KI. Einstellungen: [konfiguration.md](../konfiguration.md#reonic-reonic).

Unterschreibt ein Kunde ein Angebot in Reonic, überträgt der Autopilot die unterschriebene Variante an den HubSpot-Deal: alle Positionen als Artikel (Line Items) mit Bruttopreis, zusammengefasste `Auftrag*`-Properties, Unterschriftsdatum, das unterschriebene PDF und einmal die lesbare NAB-Datenkarte (`nab__`-Felder, Schritt 5b). Eigener Job **außerhalb der Anmelde-State-Machine**; er startet keinen Vorgang (Trigger der Netzanmeldung bleibt die HubSpot-Pipeline).

**Seit Termin 5 (09.12.2026, Plan [2026-12-09-termin-5-umsetzung.md](../plans/2026-12-09-termin-5-umsetzung.md), Feature C):**
- Nach der Übertragung folgt der Schritt **„Auftrag erhalten“**: Reonic-Projekt in die Kanban-Spalte `Reonic:AuftragErhalten` verschieben (nur mit `Reonic:WriteEnabled`), Deal-Stage auf `HubSpot:OrderReceivedDealStage` (nur aus `HubSpot:OrderReceivedFromStages`), Reonic-Projekt-ID am Deal, wenn leer. Siehe [Auftrag erhalten](#auftrag-erhalten-c2).
- Erreicht ein Projekt die Spalte „Detailplanung fertig“, schreibt ein eigener Job die **Angebotslinks** an den Deal. Siehe [Angebotslinks](#angebotslinks-c1).
- Artikel und PDF sind schaltbar (`Reonic:OrderTransfer:LineItems`, `:SignedPdf`, Default an). Bei reinsolar sind beide aus, ebenso `Auftrag*` und NAB-Karte (leere Zuordnungen): dort bleiben vom Ablauf Deal-Anspruch, Problemaufgabe und „Auftrag erhalten“.

## Bausteine

| Baustein | Klasse | Projekt |
|---|---|---|
| Modell, Interfaces | `SignedOrder`, `OrderPosition`, `OrderSummary`, `ISignedOrderSource`, `ICrmOrderSink`, `IOrderTransferScheduler`, `OrderPublishResult`, `OrderTransferResult`, `OrderSkipReasons` | Core `Orders/` |
| NAB-Karte | `NabCard`, `NabCardRenderer` (reine Funktion); Planungsdaten über `IPlanningDataSource` (Reonic: `ReonicPlanningDataSource`) | Core `Orders/NabCard.cs` |
| Ablauf | `OrderTransferService` | Core |
| Lesen | `ReonicSignedOrderSource`, `Mapping/ComponentLoader`, `Api/ReonicFileDownloader` | Reonic |
| Webhook | `Webhooks/ReonicWebhookValidator`, `Webhooks/ReonicWebhookParser`, `Endpoints/ReonicWebhookEndpoints` | Reonic, Host |
| Schreiben | `HubSpotOrderSink`, `Mapping/OrderPropertyMapper` | HubSpot |
| Job | `OrderTransferJob`, `HangfireOrderTransferScheduler` | Infrastructure |
| Admin | `POST /admin/reonic/projects/{projectId}/order-sync` | Host |
| Auftrag erhalten | `IPlanningProjectBoard` (Reonic: `ReonicProjectBoard`), `ICrmOrderSink.MarkOrderReceivedAsync`, `OrderTransferOptions` | Core `Orders/OrderFlow.cs`, Reonic, HubSpot |
| Angebotslinks | `OfferLinksService`, `IOfferLinkSource` (Reonic: `ReonicOfferLinkSource`), `ICrmOrderSink.PublishOfferLinksAsync`, `OfferLinksJob`, `HangfireOfferLinksScheduler` | Core, Reonic, HubSpot, Infrastructure |

## Ablauf

1. **Webhook** `POST /webhooks/reonic`: Secret und Signatur-/Zeitstempel-Header vorhanden? → Rohbody lesen (höchstens 256 KB) → Signatur prüfen → `residentialOffer_signed` → Job einreihen → sofort 200. Alternativ der Admin-Endpunkt (synchron).
2. **Reonic lesen** (`ReonicSignedOrderSource`, nur GET):
   `GET /residentialProjects/{id}` (`integrations.hubspotDealId`) → `GET …/signatureRequests` (die gegebene, sonst die jüngste mit `status = signed`) → `GET …/variants/{signedVariantId}` → alle Positionen (alle Systeme + `optionalBundles` mit `selected`, Reihenfolge der Variante) → Katalog der relevanten Komponenten (`ComponentLoader`, wie bei der Netzanmeldung) → `ComponentMapper` für die Zusammenfassung.
3. **Prüfen** (`OrderTransferService`): Projekt fehlt → Alarm. **Gemeldete** Signatur-ID (Webhook, Admin mit Parameter) nicht sichtbar oder nicht `signed` → technischer Fehler (`SignatureNotVisibleException`, Retry, danach Alarm; Admin: 409). Keine Deal-ID → Alarm. Ohne gemeldete ID keine unterschriebene Signatur → Aufgabe. Keine Variante/Positionen → Aufgabe, nichts übertragen. Aufgaben legt `ICrmOrderSink.CreateOrderTaskAsync` immer am Deal `0-3` an und prüft vorher, ob der Deal existiert; fehlt er → Alarm `deal-not-found`.
4. **PDF laden** über `signedPdfUrl` (eigener HttpClient ohne API-Key, nur https, ≤ 20 MB). Nicht abrufbar → Problem. Mit `Reonic:OrderTransfer:SignedPdf=false` kein Download und kein PDF-Problem.
5. **HubSpot schreiben** (`HubSpotOrderSink`, immer am Deal `0-3`): Deal lesen → Deal beanspruchen (Ledger `order:<dealId>` = Signatur-ID, nur mit `WriteEnabled`) → andere Signatur hat den Anspruch? → nur Aufgabe → fremde Artikel zählen → Artikel anlegen → Properties `PATCH` (400/404/409/422: einmal Alarm, weiter; nicht write-once, jeder Lauf patcht erneut) → PDF + Notiz. Mit `Reonic:OrderTransfer:LineItems=false` entfallen Zählen und Anlegen der Artikel (keine Line-Item-Aufrufe).
6. **Probleme** → genau eine Aufgabe am Deal (`order-problems:<signatur>`), Text listet die Probleme (Produktnamen, keine Werte). Ohne Artikel keine Preisprobleme, ohne PDF kein PDF-Problem.
6a. **Auftrag erhalten** (nicht bei zweiter Unterschrift, fehlendem Deal, fehlender Variante/Positionen oder Abbruch): Reonic-Verschiebung, dann Deal-Stage und Projekt-ID am Deal, siehe [unten](#auftrag-erhalten-c2).
7. **5b NAB-Karte** (nur wenn Schritt 5 übertragen hat oder ohne `WriteEnabled` die Vorschau lieferte; nicht bei zweiter Unterschrift, fehlendem Deal, fehlender Variante/Positionen oder Abbruch): Planungsdaten über `IPlanningDataSource.GetPlanningDataAsync(reonicProjektId, signatureRequestId)` lesen – wie für die Netzanmeldung (Variante, Katalog, Checkliste, Hauptzählernummer), aber zur **übertragenen** Signatur → `NabCardRenderer.Render` → `ICrmOrderSink.PublishNabCardAsync` (ein `PATCH` am Deal, einmal je Deal und Signatur).

Die Netzanmeldung (NAB-Datenkarte der State-Machine) liest Komponenten aus Reonic, und zwar aus der **unterschriebenen** Variante (jüngste Signaturanfrage mit Status `signed`); die Artikel und die `nab__`-Karte in HubSpot sind Anzeige für Menschen. Korrekturen wirken nur, wenn sie in Reonic bzw. in der Checkliste gemacht werden.

## Auftrag erhalten (C2)

Nach Schritt 6, im selben Job und unter demselben Lock je Reonic-Projekt. Jeder Teil liest vorher den Zustand und ist für sich idempotent (doppelte Webhooks, Retries, Admin-Nachholen).

1. **Reonic** (`IPlanningProjectBoard` → `ReonicProjectBoard`):
   - `Reonic:AuftragErhalten` leer → nichts.
   - `GET /residentialProjects/{id}` (immer ohne Reonic-Cache): schon in der Zielspalte → nichts; Phase `installation` (andere Spalte), `finished`, eine Phase nach `Reonic:AuftragErhalten:Stage` oder unbekannt → nichts (nie zurück).
   - sonst ohne `Reonic:WriteEnabled` nur Info-Log; mit Freigabe `POST /residentialProjects/{id}/update` mit `kanbanPlacements` = **nur die Zielplatzierung**. Das ersetzt alle bisherigen Platzierungen und verschiebt das Projekt in die Phase des Ziel-Boards (`offer` → `installation`); die Platzierungen der Angebotsphase fallen weg (Reonic erlaubt nur eine Phase je Liste), siehe [reonic-adapter.md](reonic-adapter.md#ablauf-sales--projekt-termin-5).
   - 4xx außer 429 → Error-Log und **einmal Alarm je Signatur** (`alert:reonic-move:<signatur>`), weiter mit HubSpot. 5xx bzw. 429 nach dem Backoff → Exception, Job-Retry.
2. **HubSpot** (`ICrmOrderSink.MarkOrderReceivedAsync`, Deal `0-3`): `GET` mit `dealstage` und der Reonic-Projekt-ID-Property, dann höchstens ein `PATCH`:
   - `dealstage` → `HubSpot:OrderReceivedDealStage`, nur wenn die aktuelle Stage in `HubSpot:OrderReceivedFromStages` steht (schon dort oder später → nichts, nie zurück),
   - Reonic-Projekt-ID (`ReonicProjectId`; am Deal aus `Properties` bzw. bei einem anderen Arbeitsobjekt aus `DealProperties`), nur wenn leer.
   - nur mit `HubSpot:WriteEnabled`, sonst Vorschau. 400/404/409/422 → einmal Alarm je Signatur (`alert:order-received-patch:<signatur>`); wurde der kombinierte `PATCH` (Stage + Projekt-ID) abgelehnt (nicht 404), folgt ein zweiter nur mit der Stage, damit eine falsche Projekt-ID-Zuordnung die Pipeline nicht blockiert (Alarm bleibt, `orderReceivedRejected = true`). 401/403/429/5xx → Retry.
   - Deal fehlt inzwischen (`DealNotFound`) → Warnung, einmal Alarm (`alert:order:<projekt>:<signatur>:deal-not-found`), `skipReason = DealNotFound`, keine NAB-Karte.
3. **Zweite Unterschrift** (Deal schon von einer anderen Signatur beansprucht): keine Verschiebung, nur die Aufgabe wie bisher.

Ergebnis im `OrderTransferResult`: `planningMove` (`NotConfigured`, `WriteDisabled`, `ProjectNotFound`, `AlreadyThere`, `LaterStage`, `Moved`, `Rejected`; `null` = Schritt nicht erreicht), `dealStageChanged`, `planningProjectIdSet` (in der Vorschau: würde), `orderReceivedRejected`.

Mit `Reonic:OrderTransfer:LineItems=false` braucht die Übernahme keine Positionen: eine unterschriebene Variante ohne Positionen blockiert „Auftrag erhalten“ dann nicht (ohne Variante weiter Aufgabe, nichts übertragen).

**Reonic schreibt, HubSpot nicht** (`Reonic__WriteEnabled=true`, `HubSpot__WriteEnabled=false`): Ohne HubSpot-Freigabe wird der Deal nicht beansprucht (`order:<dealId>`), eine zweite Unterschrift wird deshalb nicht als solche erkannt und durchläuft den Schritt erneut. Unkritisch: die Verschiebung liest vorher den Zustand (schon in der Zielspalte bzw. in `installation` → nichts), es wird also nichts doppelt oder zurück verschoben.

## Angebotslinks (C1)

Webhook `project_kanbanColumnChanged` mit `projectType = residential` und `newKanbanColumnId` = `Reonic:DetailplanungFertigColumnId` → `OfferLinksJob` (Hangfire, Retries wie die Auftragsübernahme, dasselbe Lock je Projekt). Dedupe über `X-Reonic-Event-Id`: Ledger `reonic-event:<id>`, geprüft im Lock und erst nach einem erfolgreichen Lauf gesetzt.

0. Ist keine `ReonicAngebot*`-Property zugeordnet, endet der Job sofort (`NotConfigured`) und liest Reonic nicht.
1. `ReonicOfferLinkSource` (nur GET): Projekt (`integrations.hubspotDealId`, `customerPortalUrl` → Mandanten-ID, `primaryOfferVariantId`).
2. **Extern** (Web-Ansicht für den Kunden): `Reonic:OfferWebUrlTemplate` mit `{tenantId}`, `{projectId}`, `{variantId}`. Vorlage leer oder Wert fehlt → kein externer Link, Warnung.
3. **Intern:** `GET /links?type=residentialOffer&id={projectId}`; 404 → nur extern; 401/403 (Scope `links:read` fehlt) → nur extern und einmal Alarm (`alert:offer-links:internal-denied`, je Instanz).
4. `PATCH` am Deal `0-3`: `ReonicAngebotExtern`, `ReonicAngebotIntern` – nur zugeordnete Properties, nur vorhandene Links, nur geänderte Werte (gleiche Werte → kein Schreiben). Nur mit `HubSpot:WriteEnabled`.

Fehler: Projekt fehlt, keine Deal-ID, Deal existiert nicht → einmal Alarm (`alert:offer-links:<projekt>:not-found|no-deal|deal-not-found`). `PATCH` 400/404/409/422 → einmal Alarm je Deal (`alert:offer-links-patch:<dealId>`). Technisch → Retry, nach dem letzten Versuch Alarm. Nachholen: das Projekt in Reonic erneut in die Spalte setzen (neues Ereignis). Links, Mandanten-ID und `customerPortalUrl` erscheinen nie im Log.

## NAB-Karte (`nab__`-Felder)

Ersetzt Michaels bisherige Pflege der Datenkarten-Felder am Deal. Inhalt von `NabDatenkarte` (lesbarer Textblock ohne Markdown, je Zeile „Feld: Wert“, Zeilenumbruch `\n`):

- Kopfzeile „Erstellt vom PV-Autopilot am {TT.MM.JJJJ, deutsche Zeit}, Quelle: Reonic (unterschriebenes Angebot)“
- **Anlage:** Neuerrichtung/Erweiterung, Gesamtleistung kWp, Wechselrichterleistung kW
- **Module:** Hersteller, Modell, Wp, Anzahl (bei mehreren je Block „Modul n:“)
- **Wechselrichter:** Hersteller, Modell, kW, Anzahl
- **Speicher:** Hersteller, Modell, kWh
- **Wallbox:** Hersteller, Modell, kW, Anzahl
- **Zähler:** Hauptzählernummer, Kaskade (ja/nein), je Zähler Typ, Nummer, Verbrauchsstelle (Lage, Bezeichnung), Einbauort, Befestigung (3-Punkt/eHZ)
- **Messkonzept** mit Bemerkung

Leere Werte erscheinen als „–“, ein leerer Abschnitt (kein Speicher, keine Wallbox, keine Module) als „keine“. Zahlen deutsch (Komma, höchstens zwei bzw. bei kWp/kW drei Nachkommastellen). Die Angaben der Beratungs-Checkliste hängen am Mapping der neuen „Checkliste Beratung“ (folgt nach Martins Beispielprojekt); bis dahin meldet die Quelle sie als Lücke.

| Schlüssel (`HubSpot:Properties`) | Wert |
|---|---|
| `NabDatenkarte` | Textblock oben |
| `NabStatus` | `HubSpot:NabStatusValues:Complete` ohne Lücken, sonst `Incomplete` (reinsolar: „Karte bereit“ / „Daten fehlen“) |
| `NabFehlendeDaten` | Lücken aus `PlanningData.Problems`, je Zeile „- …“; leer, wenn vollständig |
| `NabZuletztAktualisiert` | Zeitpunkt der Erzeugung als Epoch-ms |

Nicht zugeordnete Keys werden ausgelassen; ist keiner zugeordnet, wird nichts geschrieben (Debug-Log). Lücken sind fachlich: sie stehen in Karte und `NabFehlendeDaten`, es entsteht keine weitere Aufgabe (die Aufgabe zu den Auftragsproblemen bleibt). Ein technischer Fehler beim Lesen der Planungsdaten (`HttpRequestException`) wirft weiter, der Job wiederholt; Artikel und PDF sind idempotent, die Karte folgt im nächsten Versuch. **Bestehende, von Hand gepflegte Karten** werden überschrieben, sobald für den Deal eine neue Unterschrift übertragen wird; ältere Deals ohne neue Unterschrift bleiben unberührt. Kartentext und Werte erscheinen nie in Log, Alarm oder Exception.

## Mapping

**Artikel** (`POST crm/v3/objects/line_items`, Verknüpfung `HUBSPOT_DEFINED` 20 = Artikel → Deal, im selben Request). Freie Artikel ohne Produktbibliothek, alle Positionen auch nicht kundensichtbare:

| HubSpot | Reonic |
|---|---|
| `name` | „{brand} {name}“ |
| `quantity` | `quantity` |
| `price` | `unitSalesPrice.gross` (Bruttopreis je Stück); fehlt er → Artikel ohne Preis + Problem |
| `hs_sku` | `articleNumber` (wenn vorhanden) |
| `description` | `description` (Langtext, wenn vorhanden) |
| `hs_position_on_quote` | Index in der Variante (0-basiert) |

Einkaufspreise (`unitPurchasePrice`, `totalPurchasePrice`) stehen nicht im DTO und werden nie gelesen. Der Variantenpreis gesamt ist veraltet und wird nicht genutzt; Rabatte und zahlungsoptionsabhängige Preise bildet der Artikel nicht ab.

**Properties** am Deal (`HubSpot:Properties`, leerer Name = nicht geschrieben). Ja/Nein immer; Texte und Zahlen nur, wenn vorhanden (ein fehlender Wert überschreibt nichts):

| Schlüssel | Wert | Format |
|---|---|---|
| `AuftragUnterschriftsdatum` | `signedAt` | Kalendertag in `HubSpot:TimeZone`, `yyyy-MM-dd` |
| `AuftragKwp` | Σ Wp × Anzahl / 1000 | Zahl, Punkt, ≤ 3 Nachkommastellen |
| `AuftragModule` | „40 × Hersteller Modell (450 Wp)“ | mehrere mit „; “ |
| `AuftragWechselrichter` | „1 × Hersteller Modell (10 kW)“ | mehrere mit „; “ |
| `AuftragWrLeistungKw` | Σ AC-Nennleistung × Anzahl / 1000 | Zahl |
| `AuftragSpeicherVorhanden` / `AuftragWallboxVorhanden` | ja/nein | `true` / `false` |
| `AuftragSpeicher`, `AuftragSpeicherKwh` | „Hersteller Modell (10.24 kWh)“, Nennkapazität | Text, Zahl |
| `AuftragWallbox`, `AuftragWallboxKw` | „1 × Hersteller Modell (11 kW)“, Ladeleistung je Stück | Text, Zahl |

Zusammenfassung nach den Regeln des Reonic-Adapters (gleiche Komponenten addiert, All-in-one zählt als WR + Speicher, nur der erste Speicher-/Wallbox-Typ). Von den Katalogproblemen übernimmt der Auftrag nur fehlende Katalogwerte und Mengeneinheiten; „ohne Datenblatt“ und „mehrere Speicher/Wallboxen“ betreffen nur die Netzanmeldung (`ComponentProblemKind`).

**PDF:** `IDocumentArchive` (Datei privat in `/pv-autopilot/<dealId>` + Notiz am Deal), Dateiname „Auftrag unterschrieben &lt;yyyy-MM-dd&gt;.pdf“ ohne Kundennamen, Ablage-Schlüssel `order-pdf:<signatur>`.

## Idempotenz

| Write / Alarm | Schlüssel (`crm_writes`) |
|---|---|
| Artikel | `lineitem:<dealId>:<signatur>:<index>` (über `HubSpotWriteOnce`) |
| PDF | `file:<dealId>:order-pdf:<signatur>`, Notiz `file-note:<dealId>:<hash>` |
| Anspruch auf den Deal | `order:<dealId>` → ExternalId = Signatur-ID, gesetzt **vor** dem ersten Write |
| Alarm Properties abgelehnt | `alert:order-patch:<signatur>` |
| NAB-Karte (`PATCH` der `nab__`-Felder) | `nabcard:<dealId>:<signatur>` (über `HubSpotWriteOnce`, ExternalId = Deal-ID): eine wiederholte Übernahme (Retry, Admin) überschreibt keine Handkorrekturen |
| Alarm NAB-Karte abgelehnt | `alert:nabcard-patch:<signatur>` |
| Alarm Reonic-Verschiebung abgelehnt (4xx) | `alert:reonic-move:<signatur>` |
| Alarm Deal-Stage/Projekt-ID abgelehnt | `alert:order-received-patch:<signatur>` |
| Reonic-Verschiebung, Deal-Stage, Projekt-ID | kein Ledger: Zustand wird vor jedem Schreiben gelesen (schon dort, spätere Stage, Wert vorhanden → nichts) |
| Angebotslinks je Webhook-Ereignis | `reonic-event:<X-Reonic-Event-Id>` (nach erfolgreichem Lauf); Links selbst nur bei geändertem Wert |
| Alarm Angebotslinks | `alert:offer-links:<projekt>:not-found\|no-deal\|deal-not-found`, `alert:offer-links-patch:<dealId>`, `alert:offer-links:internal-denied` |
| Aufgabe Unterschrift zurückgezogen | `task:order-signature-withdrawn:<signatur>` |
| Aufgabe Probleme | `task:order-problems:<signatur>` |
| Aufgabe zweite Unterschrift | `task:order-second-signature:<signatur>` |
| Aufgabe fremde Artikel | `task:order-foreign-items:<signatur>` |
| Aufgabe nicht unterschrieben | `task:order-not-signed:<projekt>:<signatur\|none>` |
| Alarm Projekt fehlt | `alert:order:<projekt>:not-found` |
| Alarm keine Deal-ID | `alert:order:<projekt>:<signatur\|none>:no-deal` |
| Alarm Deal existiert nicht | `alert:order:<projekt>:<signatur>:deal-not-found` |

- Ein Angebot wird nur einmal unterschrieben und **nie ersetzt oder gelöscht**. Gleiche Signatur-ID erneut (Reonic-Wiederholung, Retry, Admin) → Ledger-Treffer, nichts doppelt; der Properties-`PATCH` ist idempotent.
- **Anspruch statt Abschluss:** `order:<dealId>` wird vor dem ersten Write per `INSERT … ON CONFLICT DO NOTHING` gesetzt; bei Konflikt wird der Eintrag neu gelesen. Gleiche Signatur → weiter (Retry, Wiederaufnahme). **Andere Signatur** bzw. anderes Reonic-Projekt am selben Deal → nichts schreiben, nur Aufgabe – auch wenn die erste Übertragung abgebrochen ist. Ohne `WriteEnabled` wird nichts beansprucht, nur verglichen.
- **Fremde Artikel** = verknüpfte Line Items minus die eigenen dieser Signatur (Ledger). Mehr als 0 → eine Aufgabe; die eigenen werden trotzdem angelegt, fremde bleiben unverändert.
- Nebenläufigkeit: je Reonic-Projekt ein Lauf (`IProcessRunLock` mit `OrderTransferJob.LockId` = Guid aus `order:<projekt>`); belegt → Job in 1 min neu, Admin-Endpunkt 409.
- Verbleibende Lücken wie im [HubSpot-Adapter](hubspot-adapter.md#idempotenz): Absturz zwischen Anlegen und Ledger, 5xx nach dem Anlegen → Dublette möglich.

## Fehlerfälle

| Fall | Behandlung |
|---|---|
| Reonic-Projekt nicht gefunden (404) | einmaliger Alarm, Ende |
| `integrations.hubspotDealId` leer | einmaliger Alarm (ohne Deal keine Aufgabe), Ende |
| HubSpot-Deal existiert nicht (404) | einmaliger Alarm, kein Retry |
| gemeldete Signatur-ID nicht gefunden / Status ≠ `signed` | technisch: Retry, letzter Versuch → Alarm (Reonic-Zwischenstand möglich); Admin-Endpunkt 409 |
| ohne gemeldete ID keine unterschriebene Signatur | Aufgabe am Deal, nichts übertragen |
| `PATCH` der `Auftrag*`-Properties mit 400, 404, 409 oder 422 (Name falsch, Typ passt nicht) | Error-Log, einmal Alarm (`alert:order-patch:<signatur>`) mit Nachhol-Weg `POST /admin/reonic/projects/<reonicProjektId>/order-sync?signatureRequestId=<signatur>`, Artikel und PDF trotzdem; Ergebnis `propertiesRejected = true`. Die `Auftrag*`-Properties sind nicht write-once: jeder Lauf (Retry, Admin) patcht sie erneut |
| `PATCH` (`Auftrag*` oder NAB-Karte) mit 401, 403, 429 oder 5xx | technisch: Exception → Hangfire-Retry, danach Alarm des `OrderTransferJob` (Token/Scope prüfen); kein Konfigurationsalarm |
| `PATCH` der NAB-Karte mit 400, 404, 409 oder 422 | Error-Log, einmal Alarm (`alert:nabcard-patch:<signatur>`; Artikel und PDF sind nicht betroffen), kein Ledger-Eintrag; nach korrigierter Konfiguration nachholen über `POST /admin/reonic/projects/<reonicProjektId>/order-sync?signatureRequestId=<signatur>` (der Alarm nennt die Signatur, die Projekt-ID als Platzhalter). **Ausdrückliche Signatur nötig:** Ist inzwischen eine zweite Unterschrift übertragen bzw. gemeldet, nimmt ein Aufruf ohne `signatureRequestId` die jüngste; die Karte für die erste wird nur mit ihrer Signatur nachgeholt. Ergebnis `nabCardWritten = false` |
| Planungsdaten mit Lücken (Checkliste fehlt, Zählerangaben fehlen …) | Karte mit „–“, `NabStatus` = `Incomplete`, Lücken in `NabFehlendeDaten`; keine weitere Aufgabe |
| keine `signedVariantId`, Variante 404, keine Positionen | Aufgabe, nichts übertragen (auch keine NAB-Karte) |
| Position ohne Bruttopreis, kein bzw. nicht abrufbares PDF, Katalogprobleme | Übertragung läuft, eine Aufgabe mit allen Problemen |
| technisch (5xx nach Backoff, Netzwerk, 401/403, Schreibfehler) | Exception → Hangfire-Retry (30 s/2/10/30 min); letzter Versuch → Alarm-Mail (Projekt-ID, Signatur-ID, Exception-Typ; bei `HttpRequestException` zusätzlich Statuscode und Message, die nur Pfad und Status enthält), Job endet ohne Fehler |
| Webhook `residentialOffer_signatureWithdrawn` | Job (gleiches Lock und Retries wie die Übernahme): Aufgabe „Unterschrift in Reonic zurückgezogen – Auftrag prüfen“ am Deal, einmal je Signatur; **kein automatisches Zurücksetzen** (Daten, Deal-Stage, Reonic-Spalte bleiben). Projekt bzw. Deal fehlt → einmal Alarm wie bei der Übernahme |
| Reonic-Verschiebung mit 4xx (außer 429), z. B. Spalte falsch oder Scope `projects:write` fehlt | Error-Log, einmal Alarm (`alert:reonic-move:<signatur>`), HubSpot-Schritt läuft weiter; `planningMove = Rejected` |
| Reonic-Verschiebung mit 5xx bzw. 429 nach dem Backoff | technisch: Retry (der Zustand wird erneut gelesen, nichts doppelt) |
| `PATCH` Deal-Stage/Projekt-ID mit 400, 404, 409 oder 422 | Error-Log, einmal Alarm (`alert:order-received-patch:<signatur>`) mit Nachhol-Weg über den Admin-Endpunkt |
| Deal steht in einer Stage außerhalb von `OrderReceivedFromStages` | nichts (Info-Log), nie zurück |

Ohne `HubSpot__WriteEnabled=true` schreibt nichts nach HubSpot (auch keine Aufgaben, keine NAB-Karte); Ergebnis `Written=false`, `SkipReason=WriteEnabled=false` mit Vorschau (Anzahl Artikel, Property-Namen, PDF ja/nein, fremde Artikel). Die Planungsdaten werden trotzdem gelesen und die Karte erzeugt, damit die Vorschau `nabCardComplete` zeigt (`nabCardWritten=false`). Gelesen werden Deal, Artikel-Verknüpfungen und die Reonic-Planungsdaten. Alarme gehen unabhängig davon (Betreiber, nicht HubSpot).

## Webhook

`POST /webhooks/reonic`, Header `X-Reonic-Event`, `X-Reonic-Event-Id`, `X-Reonic-Timestamp` (Unix-Sekunden), `X-Reonic-Signature` = `sha256=<hex>` = HMAC-SHA256 mit `Reonic:WebhookSecret` über `${timestamp}.${rawBody}` (Rohbytes), Vergleich in konstanter Zeit, Zeitstempel höchstens ±5 min.

| Fall | Antwort |
|---|---|
| Secret leer oder Signatur-/Zeitstempel-Header fehlt | 401, Body wird nicht gelesen |
| Body größer als 256 KB (`MaxBodyBytes`) | 413 |
| Signatur falsch, Zeitstempel zu alt | 401 |
| ungültiges JSON | 400 |
| `residentialOffer_signed` ohne `projectId`/`signatureRequestId` | 400 |
| `residentialOffer_signed` | Job eingereiht, 200 |
| `project_kanbanColumnChanged`, `projectType = residential`, `newKanbanColumnId` = `Reonic:DetailplanungFertigColumnId` (getrimmt, ohne Groß-/Kleinschreibung) | Job „Angebotslinks“ mit Event-ID eingereiht, 200 |
| `project_kanbanColumnChanged` eines Wohnprojekts ohne `projectId` | 400 |
| `project_kanbanColumnChanged` mit anderer Spalte, `commercial` oder ohne konfigurierte Spalte | 200 ohne Job |
| `residentialOffer_signatureWithdrawn` | Job „zurückgezogene Unterschrift“ eingereiht, 200; ohne `projectId`/`signatureRequestId` 400 |
| andere Typen (inkl. `test`) | 200 ohne Job |

Ohne Secret startet der Host trotzdem; das Start-Log warnt einmal „Reonic-Webhook deaktiviert“. Reonic erwartet eine Antwort < 5 s und wiederholt bis zu 2 Tage.

## Admin-Endpunkt

`POST /admin/reonic/projects/{projectId}/order-sync?signatureRequestId=` (Header `X-Admin-Key`): führt die Übernahme synchron aus und antwortet mit `OrderTransferResult` (Projekt-, Signatur-, Deal-ID, `written`, `skipReason`, `lineItemCount`, `propertyNames`, `pdfStored`, `foreignLineItems`, `propertiesRejected`, `nabCardWritten`, `nabCardComplete`, `planningMove`, `dealStageChanged`, `planningProjectIdSet`, `orderReceivedRejected`, `problems`). Der Aufruf holt auch „Auftrag erhalten“ nach (idempotent). `nabCardWritten` = Karte steht am Deal (jetzt oder in einem früheren Lauf geschrieben); `nabCardComplete` = Planungsdaten ohne Lücken (auch in der Vorschau; `false`, wenn keine Karte erzeugt wurde). `projectId` und `signatureRequestId` werden getrimmt; leere `projectId` → 400, leere `signatureRequestId` = keine (die jüngste unterschriebene). Gemeldete Signatur nicht sichtbar → 409. Technischer Fehler → 502 mit Pfad und Status. Mit `WriteEnabled=false` reine Vorschau, lesend gegen echtes Reonic möglich.

## Logging

Information: Start/Ende je Schritt mit Projekt-, Signatur-, Deal-ID und Anzahlen, „NAB-Karte für Deal {DealId} geschrieben (vollständig: {Complete}, Lücken: {ProblemCount})“; Debug: übersprungene Writes; Warning: Übersprungenes/Unvollständiges; Error: letzter Retry gescheitert. Nie: Namen, Preise, Artikeltexte, Dateinamen, URLs (`signedPdfUrl` ist `[PersonalData]`), Bodies, Kartentext, Komponentenwerte, Zählernummern.

## Einrichtung

- **Reonic:** Webhook-URL `https://<host>/webhooks/reonic`, Events `residentialOffer_signed`, `project_kanbanColumnChanged` und `residentialOffer_signatureWithdrawn`, Secret als `Reonic__WebhookSecret` in Railway. Der API-Key braucht Leserechte auf Projekte inkl. Signaturanfragen, `links:read` (interner Angebotslink) und für die Verschiebung `projects:write` (nur mit `Reonic__WriteEnabled=true`). Spalten-IDs „Detailplanung fertig“ und „Auftrag erhalten“ aus `GET /kanbanBoards`, URL-Muster des Web-Angebots am Testprojekt ablesen und in `instance.json` eintragen.
- **HubSpot (Feature C):** Stage-IDs „Auftrag erhalten“ und der erlaubten Ausgangs-Stages (Sales-Pipeline) über `GET /admin/hubspot/structure` lesen und als `OrderReceivedDealStage`/`OrderReceivedFromStages` eintragen; Link-Properties für `ReonicAngebotExtern`/`ReonicAngebotIntern` anlegen (Text) und zuordnen.
- **HubSpot:** Scopes zusätzlich `crm.objects.line_items.read` und `crm.objects.line_items.write`. `Auftrag*`-Properties am Deal anlegen (Michael; Typen Datum, Zahl, Text, Checkbox) und in `instance.json` eintragen. Die `nab__`-Felder gibt es bei reinsolar schon (`nab__datenkarte`, `nab__status` als Auswahl mit „Karte bereit“/„Daten fehlen“, `nab__fehlende_daten`, `nab__zuletzt_aktualisiert`); Zuordnung und Optionswerte stehen in `instance.json`. Erwartete Typen: mehrzeiliger Text bzw. Datum-Uhrzeit für den Zeitstempel (eine reine Datums-Property lehnt Epoch-ms mit Uhrzeit ab → Alarm `nabcard-patch`); vor `WriteEnabled` über `GET /admin/hubspot/structure` prüfen.
- **Bisherige KI-Übertragung bzw. Handpflege der `nab__`-Felder abschalten** (Michael): der Autopilot befüllt sie bei jeder neuen Unterschrift.
- **Bisherige KI-Übertragung abschalten** (Michael), sonst doppelte Artikel; die Aufgabe „fremde Artikel“ macht Dubletten sichtbar.

## Offen

- **Vor dem Umstieg auf das HubSpot-Projekt als Arbeitsobjekt:** `ReonicAngebotExtern`/`ReonicAngebotIntern` werden immer an den Deal `0-3` geschrieben (wie Stage und Projekt-ID). Klären, ob die Links dann am Projekt stehen sollen; bis dahin gilt die Echo-Prüfung dieser Properties nur bei `ObjectTypeId` `0-3`.

- `integrations.hubspotDealId` nach dem Zusammenführen doppelter Deals gegen echte Daten prüfen (Reonic-Deal ist Master).
- Paginierung von `signatureRequests` ist nicht berücksichtigt (eine Seite angenommen).
- Gültigkeit von `signedPdfUrl` ist nicht dokumentiert → Download direkt im Job.
- Checklisten-Angaben der NAB-Karte hängen am Mapping der neuen „Checkliste Beratung“ (nach Martins Beispielprojekt); bis dahin als Lücke gemeldet.
- `nab__status` hat zwei Optionen; ob eine dritte („übertragen“) gewünscht ist, klärt Michael.
- Erledigt (09.12.): Die Planungsdaten der Karte gehören zur übertragenen Signatur (`IPlanningDataSource.GetPlanningDataAsync(…, signatureRequestId)`); ist sie in Reonic nicht sichtbar oder nicht unterschrieben, meldet die Karte eine Lücke statt auf eine andere Unterschrift auszuweichen. Die Netzanmeldung nimmt weiter die jüngste unterschriebene.
