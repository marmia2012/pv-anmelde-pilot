# HubSpot-Adapter: Deal lesen, nach HubSpot schreiben

Stand: 08.12.2026 · intern. Code: `src/Sources/PvAutopilot.Sources.HubSpot/`. Plan: [2026-11-06-hubspot-deal-adapter.md](../plans/2026-11-06-hubspot-deal-adapter.md). Einstellungen: [konfiguration.md](../konfiguration.md#hubspot-hubspot).

## Grundsätze

- CRM-Objekt ist der **Deal** (`HubSpot:ObjectTypeId` = `0-3`). Der Objekttyp bleibt konfigurierbar, falls reinsolar später HubSpot-Projekte oder ein Custom Object nutzt.
- Property-Namen, Stage-IDs und Optionswerte kommen ausschließlich aus `instance.json` (`HubSpot:Properties` für den Deal, `HubSpot:ContactProperties` für den verknüpften Kontakt, `TriggerRules`, `EinspeiseartValues`). Im Code stehen nur HubSpot-eigene Properties (`hubspot_owner_id`, `hs_attachment_ids`, `hs_timestamp`, `hs_note_body`, `hs_task_*`).
- Ein typisierter Client (`Api/HubSpotApiClient`) für Lesen und Schreiben; Bearer-Token, Backoff 2/4/8/16 s und Timeout wie bei Reonic. GET, PATCH, Batch-Read und der Verknüpfungs-PUT (idempotent) werden bei 429 und 5xx wiederholt; **anlegende POSTs** (Aufgabe, Notiz, Datei-Upload) nur bei 429 (`ExponentialBackoffHandler.RateLimitOnly`) – bei 429 legt HubSpot nichts an, ein 5xx geht an den Job-Retry.
- **Geschrieben wird nur mit `HubSpot__WriteEnabled=true`** (Default `false`, Memory „HubSpot nur lesend“). Ohne den Schalter schreibt kein Sink etwas, es entsteht nur ein Debug-Log je übersprungenem Write. Lesen ist davon unabhängig.

## Lesen

| Was | Klasse | Requests |
|---|---|---|
| CRM-Daten der NAB-Datenkarte | `HubSpotCrmProjectSource` + `Mapping/DealMapper` | `GET crm/v3/objects/{type}/{id}?properties=…` (alle konfigurierten Namen) |
| Kundendaten vom Kontakt (nur wenn Kunde*-Schlüssel in `HubSpot:ContactProperties` stehen) | `HubSpotCrmProjectSource` über `HubSpotContactReader` | `GET crm/v4/objects/{type}/{id}/associations/contacts` → bei genau einem Kontakt `GET crm/v3/objects/contacts/{id}?properties=…` (nur Kunde*-Properties, nie der MaStR-Login); Scope `crm.objects.contacts.read` |
| EVU-Vollmacht | `Documents/VollmachtFinder` | `GET crm/v4/objects/{type}/{id}/associations/notes` bzw. `/emails` → `POST crm/v3/objects/{notes,emails}/batch/read` (`hs_attachment_ids`, `hs_timestamp`) → `GET files/v3/files/{id}` |
| Struktur (Admin) | `HubSpotStructureReader` | `GET crm/v3/pipelines/{type}`, `GET crm/v3/properties/{type}`, `GET crm/v3/properties/contacts` – nur Metadaten; bei 403 auf die Kontakt-Properties ein Hinweis statt eines Fehlers |
| MaStR-Login | `HubSpotMastrCredentialStore.GetAsync` | am Deal: `GET crm/v3/objects/{type}/{id}?properties=<MastrBenutzername>,<MastrPasswort>`; am Kontakt (Schlüssel in `HubSpot:ContactProperties`, reinsolar): über `HubSpotContactReader` wie die Kundendaten, nur die beiden Login-Properties |

### Kundendaten vom Kontakt

reinsolar führt die Kundendaten nicht am Deal, sondern am verknüpften Kontakt. Welche `Kunde*`-Schlüssel vom Kontakt kommen, steht in `HubSpot:ContactProperties`; ein Schlüssel steht entweder dort oder in `HubSpot:Properties`. Der `DealMapper` löst jeden fachlichen Schlüssel über `DealMapper.ResolveValue` auf (Kontakt, wenn in `ContactProperties`, sonst Deal); Fallbacks, Adressregeln und Problemtexte bleiben gleich.

| Kontakte am Vorgang | Verhalten |
|---|---|
| keiner | fachliches Problem „HubSpot: kein Kontakt am Vorgang verknüpft (Kundendaten fehlen)“ |
| genau einer | Kontakt wird gelesen; fehlt er (404): Problem „HubSpot: verknüpfter Kontakt nicht gefunden“ |
| mehrere | Problem „HubSpot: mehrere Kontakte am Vorgang ({n}), Kunde unklar – genau einen Kontakt verknüpfen“; kein Kontaktabruf |

In allen Problemfällen fehlen die Kunde*-Werte, der `DealMapper` meldet zusätzlich seine Lücken. 401/403/5xx (typisch: Scope `crm.objects.contacts.read` fehlt) sind technische Fehler (`HttpRequestException`, Retry, dann „blockiert“). Ohne Kunde*-Schlüssel in `ContactProperties` entfällt der Kontaktabruf der Datenkarte komplett. Log: nur Deal-/Kontakt-ID und Anzahlen, nie Werte.

Die Regel „genau ein Kontakt“ steht nur in `HubSpotContactReader` (Assoziationen lesen, bei genau einem Kontakt die angefragten Properties; Ergebnis Kontakt oder fachliches Problem mit Anzahl). Datenkarte und MaStR-Login nutzen sie beide; die Klasse loggt mit dem Logger des Aufrufers. Die Problemtexte sprechen neutral vom „Vorgang“ (Deal oder Projekt, je nach `ObjectTypeId`).

### Mehrere Kontakte: Zuordnungslabel

Bei mehreren verknüpften Kontakten und gesetztem `HubSpot:ContactAssociationLabel` nimmt `HubSpotContactReader` den einen Kontakt, dessen `associationTypes[].label` (ohne Groß-/Kleinschreibung) passt (`HubSpotApiClient.GetAssociationsAsync` liefert die Labels je Kontakt). Null oder mehr als ein Treffer → fachliches Problem (Aufgabe), Log nur mit Anzahlen. Leeres Label = wie bisher. Bei genau einem Kontakt wird immer dieser genommen.

### Verknüpfter Deal bei anderem Arbeitsobjekt

Ist `HubSpot:ObjectTypeId` nicht der Deal (Projekt als Arbeitsobjekt), liest `HubSpotLinkedDealReader` für die Schlüssel in `HubSpot:DealProperties` den verknüpften Deal: `GET crm/v4/objects/{type}/{id}/associations/deals`, bei genau einem Deal `GET crm/v3/objects/deals/{id}?properties=…`. Kein Deal → Problem `DealMissing`, mehrere → `DealAmbiguous` (beide fachlich, Aufgabe), nicht gefunden → `DealNotFound`; 401/403/5xx technisch. `DealMapper.ResolveValue` löst jeden Schlüssel auf: `ContactProperties` → Kontakt, `DealProperties` → verknüpfter Deal, sonst Arbeitsobjekt. Die Startprüfung verlangt, dass ein Schlüssel nur in einer der drei Maps steht und dass `DealProperties` bei `ObjectTypeId` = Deal leer ist. Auch der MaStR-Login (`HubSpotMastrCredentialStore`) kennt die Quelle. Die Auftragsübernahme bleibt bewusst am Deal `0-3`. Log: Objekt-/Deal-ID und Anzahlen, nie Werte.

### Neue Kundenwerte

`KundeSteuernummer` und `KundeGeburtsdatum` (Objekt, Kontakt oder verknüpfter Deal) fließen in `Person.Steuernummer` / `Person.Geburtsdatum` (`[PersonalData]`, von der Serilog-Policy maskiert). Nur durchgereicht; `KundeIban` kann ebenfalls am Objekt (`HubSpot:Properties`) stehen. Ein ungültiges Geburtsdatum ist keine Datenkarten-Lücke: das Feld bleibt leer, der Adapter loggt eine Warnung nur mit dem Schlüssel (`DealMapper.Result.IgnoredKeys`). Steuernummer und Geburtsdatum bleiben in der Prozess-DB, stehen aber **nicht** in der JSON-Datei der Datenkarte, die in HubSpot abgelegt wird.

### MaStR-Login vom Kontakt

reinsolar führt den MaStR-Login am Kontakt (`mstr__benutzername`, `mstr___passwort`). Stehen `MastrBenutzername`/`MastrPasswort` in `HubSpot:ContactProperties`, liest `HubSpotMastrCredentialStore` sie vom verknüpften Kontakt (je Schlüssel dort, wo er zugeordnet ist; „entweder Deal oder Kontakt“ prüft der Start). Kein, mehrere oder ein nicht gefundener Kontakt bzw. verknüpfter Deal → kein Login mit Warnung (Anzahl); `LookupAsync` liefert dann den Grund (z. B. „kein verknüpfter Deal am Vorgang“, „mehrere verknüpfte Deals am Vorgang (2)“), und die Aufgabe heißt „MaStR-Login nicht lesbar: <Grund>“. Fehlen nur die Werte, bleibt es bei der Aufgabe „MaStR-Login fehlt“. 401/403/5xx → technischer Fehler. Benutzername und Passwort erscheinen nie im Log. Eine Änderung am Kontakt löst keinen Deal-Webhook aus; weiter geht es über die Mehrfach-Checkbox `checklist` am Deal (Option „MStR registriert“, Regel `MastrCredentialsProvided`, [konfiguration.md](../konfiguration.md#4-hubspot-trigger-regeln-hubspottriggerrules)).

## Schreiben

Alle Sinks in `HubSpotServices.cs`; Verknüpfung mit dem Deal über den vordefinierten Verknüpfungstyp (`HUBSPOT_DEFINED`, Notiz → Deal 214, Aufgabe → Deal 216). Für Objekttypen ohne bekannten Typ (Projekte, Custom Objects) wird nach dem Anlegen die Standard-Verknüpfung gesetzt (`PUT crm/v4/objects/{from}/{id}/associations/default/{to}/{toId}`).

| Sink | Wann | Request | Inhalt |
|---|---|---|---|
| `IHumanTaskSink` → `HubSpotTaskSink` | fachliches Problem, Freigabe, Frist überschritten, Blockade | `GET` Deal (`hubspot_owner_id`), `POST crm/v3/objects/tasks` | Betreff, Text, Status `NOT_STARTED`, Typ `TODO`, fällig jetzt. Inhaber = Deal-Inhaber, sonst `HubSpot:DefaultTaskOwnerId`, sonst unzugewiesen |
| `IAuditSink` → `HubSpotAuditSink` | jedes Audit-Ereignis mit Stufe ≥ `HubSpot:AuditLevel` | `POST crm/v3/objects/notes` | „{`HubSpot:NotePrefix`}: {Typ}: {Nachricht}“ (Default „PV-Pilot: …“, ohne personenbezogene Daten). Beim Zustandswechsel nach „eingereicht“ (Netzanmeldung, Inbetriebnahme, Zählerwechsel) hängen Zusatzzeilen dran: Zeitpunkt in `HubSpot:TimeZone`, Netzbetreiber, Kanal (bzw. DryRun; fehlen die Angaben: „unbekannt“), Vorgangs-/Entwurfsnummer, soweit bekannt, und „Dateien: …“ (Namen der erzeugten Formulare, für Anhänge aus der Datenkarte nur die Dokumentart wie „Anhang EvuVollmacht“, weil deren Dateinamen Kundennamen enthalten können; `SubmissionStepBase.FileList`); nur in HubSpot, der Schlüssel bleibt unverändert. Kanal, DryRun und Nummer kommen strukturiert aus `AuditEvent.Submission` (`SubmissionAuditDetails`, gesetzt von `SubmissionStepBase` über `StepResult.Submitted`), nicht aus dem Text des Zustandswechsel-Vermerks; die Nummer ersatzweise aus `NetzbetreiberReferenz` |
| `IDocumentArchive` → `HubSpotDocumentArchive` | Antragsunterlagen (je Stufe), NAB-Datenkarte nach der Aggregation | je Dokument `POST files/v3/files` (multipart, `access: PRIVATE`, Ordner `/pv-autopilot/<objektId>`, ID des Arbeitsobjekts), dann `POST crm/v3/objects/notes` mit `hs_attachment_ids` | Notiz beginnt mit dem Präfix `HubSpot:NotePrefix` („PV-Pilot: Dokumente abgelegt:“) und listet die Dateinamen (nur in HubSpot, nie im Log) |
| `ICrmStatusSink` → `HubSpotStatusSink` | nach jedem Zustandswechsel, am Ende jedes Laufs (falls der aktuelle Stand im Lauf noch nicht erfolgreich geschrieben wurde), beim Blockieren, nach Resume | zwei `PATCH crm/v3/objects/{type}/{id}` (Kern, dann Status je Karte) | siehe „Status-Properties“ |
| `ICrmOrderSink` → `HubSpotOrderSink` | Auftragsübernahme nach der Unterschrift in Reonic ([reonic-hubspot-auftrag.md](reonic-hubspot-auftrag.md)) | `GET` Deal, `GET crm/v4/objects/0-3/{id}/associations/line_items`, je Position `POST crm/v3/objects/line_items` (Verknüpfung Artikel → Deal 20), `PATCH` Deal (`Auftrag*`), Datei + Notiz über `HubSpotDocumentArchive` | Artikel mit Name, Menge, Bruttopreis, SKU, Langtext; immer am Deal `0-3` (ID aus `integrations.hubspotDealId`), unabhängig von `ObjectTypeId`. Aufgaben und PDF dafür über die Überladungen `HubSpotTaskSink.CreateTaskAsync(objectTypeId, …)` bzw. `HubSpotDocumentArchive.StoreAsync(objectTypeId, …)`; Aufgaben des Ablaufs über `CreateOrderTaskAsync` (prüft den Deal per GET, `false` = Deal fehlt). `PATCH` (`Auftrag*`, nicht write-once: jeder Lauf patcht erneut) mit 400/404/409/422 (`IsPermanentValidation`) → Error-Log + einmal Alarm mit Nachhol-Weg (Admin `order-sync` mit `signatureRequestId`), Rest läuft weiter; 401/403/429/5xx werfen (Retry, Job-Alarm). Danach `PublishNabCardAsync`: ein `PATCH` Deal (`NabDatenkarte`, `NabStatus`, `NabFehlendeDaten`, `NabZuletztAktualisiert`), einmal je Deal und Signatur (`nabcard:<dealId>:<signatur>` über `HubSpotWriteOnce`), 400/404/409/422 → einmal Alarm `alert:nabcard-patch:<signatur>`, 401/403/429/5xx werfen |
| `IMastrCredentialStore.DeleteAsync` | nach der MaStR-Registrierung | – | **löscht nicht**, nur Info-Log (siehe „MaStR-Passwort“) |

Die NAB-Datenkarte legt `AggregateDataCardStep` nach erfolgreicher Aggregation als `nab-datenkarte-r<Revision>.json` (JSON, Enums als Text) über `IDocumentArchive` ab, mit stabilem Ablage-Schlüssel `datacard:<prozess>:r<Revision>` (`GeneratedDocument.ArchiveKey`): je Vorgang und Revision genau eine Datei, auch wenn ein Wiederholungslauf eine inhaltlich geänderte Karte erzeugt. `DocumentRef.Reference` (signierte URLs, Datei-IDs) sowie `Person.Steuernummer` und `Person.Geburtsdatum` stehen **nicht** in der abgelegten Datei (von den Dokumenten nur Art, Quelle und Dateiname); die Prozess-DB speichert die Karte vollständig. Konzept: Datenkarte in der Prozess-DB und in HubSpot.

### Status-Properties

| Schlüssel (`HubSpot:Properties`) | Wert | Regel |
|---|---|---|
| `Status` | Zustandsname (`ProcessState`, z. B. `NetzanmeldungSubmitted`) | immer |
| `Fehlertext` | `BlockReason` bei `Blocked`, sonst leer | immer (leert den Text nach Resume); `BlockReasons` lässt nur sichere Texte durch |
| `Netzbetreiber` | Netzbetreiber-Code | nur wenn ermittelt |
| `MastrNummerAnlage`, `MastrNummerSpeicher` | MaStR-Nummern | nur wenn vorhanden; ein leerer Stand überschreibt keinen von Hand gepflegten Wert |

Leerer Property-Name = Feld wird nicht geschrieben. Ist keiner gesetzt, entfällt dieser PATCH. Idempotent, da immer der aktuelle Stand geschrieben wird.

**Status je Karte** (`HubSpot:StatusProperties`, Plan Termin 5, A3): Statt bzw. zusätzlich zur Einzel-Property `Status` zeigt je Karte am Projekt (Netzanmeldung, MaStR, Zählerwechsel) eine eigene Auswahl-Property den Stand. Je Eintrag `{ PropertyName, Values: { <ProcessState>: <Optionswert> } }` schreibt der Sink den Optionswert zum aktuellen Zustand – in einem **eigenen PATCH nach dem Kern-PATCH** (Status, Fehlertext, Netzbetreiber, MaStR-Nummern), damit ein falscher Optionswert (HubSpot 400) nicht auch Status, Fehlertext und „blockiert“ verhindert. Ein nicht abgebildeter Zustand (oder leerer Optionswert) lässt die Property unberührt; so bleibt z. B. „eingereicht“ stehen, während der Vorgang in Zwischenzuständen anderer Karten ist. Logging: geschriebene Werte mit Property, Optionswert und Zustand (Information), nicht abgebildete bzw. unveränderte mit Property und Zustand (Debug) – Optionswerte sind Konfiguration, keine Personendaten. Leerer `PropertyName` = Eintrag inaktiv. Die Einzel-Property `Status` (Zustandsname) bleibt für andere Instanzen unverändert.

**Nur bei geändertem Wert schreiben (Merker im Ledger):** Der Sink läuft nach jedem Zustandswechsel und am Ende jedes Laufs. Schriebe er die Status-Property jedes Mal neu, überschriebe er einen Wert, den ein Mensch auf derselben Property gesetzt hat (Autopilot schreibt „angefordert“, Michael setzt „Zugangsdaten erhalten“, der nächste Lauf im Wartezustand schriebe wieder „angefordert“). Deshalb hält der Sink je Vorgang und Property den zuletzt **erfolgreich** geschriebenen Optionswert im `ICrmWriteLedger` fest (Schlüssel `status-prop:<prozess>:<property>`, Wert = Optionswert, gesetzt per `SetAsync` erst nach dem erfolgreichen PATCH) und schreibt nur, wenn der Zustand einen anderen Wert verlangt. Folgen: Ein gescheiterter PATCH wird beim nächsten Lauf nachgeholt (kein Merker); ein Wechsel auf einen anderen Optionswert und auch die Rückkehr zu einem früheren (z. B. nach Blockade und Resume) wird geschrieben; ein von Hand gesetzter Wert bleibt stehen, solange der Zustand denselben Optionswert verlangt wie beim letzten Schreiben. Vorgänge, die vor dieser Änderung schon liefen, haben keinen Merker: beim ersten Lauf wird der Wert einmal geschrieben. Der Kern-PATCH braucht keinen Merker (Status, Netzbetreiber, Fehlertext setzt nur der Autopilot).

**Echo-Schleife (Startprüfung):** HubSpot meldet auch die eigenen Änderungen des Autopiloten per Webhook. Läge ein geschriebener Wert auf einer Property, auf die eine Trigger-Regel mit diesem Wert reagiert, würde der Autopilot sich selbst auslösen. Der Start bricht deshalb ab, wenn ein Optionswert aus `StatusProperties` (bzw. für `Status` ein Zustandsname) Auslöserwert einer aktiven Trigger-Regel auf derselben Property ist (Vergleich wie im Webhook: getrimmt, ohne Groß-/Kleinschreibung, Teilwerte bei Mehrfachauswahl), oder wenn eine aktive Regel ohne `Values` (auch `IsDate`) auf einer geschriebenen Property liegt. Properties mit frei geschriebenem Inhalt – `Fehlertext`, `Netzbetreiber`, `MastrNummerAnlage`, `MastrNummerSpeicher` und, nur bei `ObjectTypeId` `0-3`, die `Auftrag*`/`Nab*`-Properties der Auftragsübernahme – dürfen gar keine aktive Trigger-Regel tragen, unabhängig von deren `Values`. Die Meldung nennt Regel, Property und Wert. Auslöserwerte, die Michael setzt (Einspeisezusage „bestätigt“, „Rückfrage/Mangel“, MaStR „Zugangsdaten erhalten“), schreibt der Autopilot also nie; der zugehörige Zustand bleibt unbelegt. Eine Regel mit nur leeren `Values` ist ein eigener Startfehler („Values enthält nur leere Werte“), kein Echo. Weitere Startprüfungen: unbekannter Zustandsname in `Values`, doppelte Property in zwei Einträgen, Property gleich einer der `Properties` `Status`/`Fehlertext`/`Netzbetreiber`/`MastrNummer*`.

**Dauerhaft abgelehnter PATCH** (4xx außer 429, z. B. falscher Property-Name, fehlender Optionswert der Status-Property, Objekt gelöscht): Wiederholen hilft nicht. Der Sink loggt Error (Prozess-ID, Zustand, Statuscode, Alarm-Schlüssel), schickt **einmal je Vorgang, Zustand und PATCH** einen Alarm an den Betreiber (Ledger-Schlüssel `alert:status:<prozess>:<zustand>` für den Kern, `alert:status-props:<prozess>:<zustand>` für die Status-Properties) und macht weiter: ein abgelehnter Kern-PATCH hindert die Status-Properties nicht und umgekehrt. Transiente Fehler (429, 5xx, Netzwerk) werfen weiter; der Aufrufer loggt Warning, der nächste Lauf holt nach (scheitert der Kern-PATCH transient, entfällt in diesem Lauf auch der zweite).

### Audit-Stufen

`AuditEvent.Level` setzt der Kern (`AuditLevels.ForStateChange`, `ProcessEngine`, `ProcessFailureHandler`, Admin-Endpunkt). Filter: `Verbose` < `Info` < `Error`; eine Notiz entsteht, wenn Stufe ≥ `HubSpot:AuditLevel`. Serilog bekommt immer alle Ereignisse.

| Stufe | Ereignisse |
|---|---|
| `Error` | `blocked` (Blockade nach allen Retries), Zustandswechsel nach `Blocked` |
| `Info` | `human-action` (Aufgabe angelegt), `submission-resolved` (unklarer Versand geklärt), Zustandswechsel nach: Einreichung vorbereitet (`*Prepared`), Freigabe wartet (`*AwaitingReview`), eingereicht (`NetzanmeldungSubmitted`, `InbetriebnahmeSubmitted`, `ZaehlerwechselRequested`), `RueckfrageOpen`, `EinspeisezusageReceived`, `InbetriebnahmeReady`, `ZaehlerwechselCompleted`, `MastrRegistered`, `Completed`, `Cancelled` |
| `Verbose` | Zustandswechsel nach `Created` (neue Revision), `DataCardAggregated`, `NetzbetreiberResolved` |

## Idempotenz

Aufgaben, Notizen und Dateien laufen über `HubSpotWriteOnce` und die Tabelle `crm_writes` (`ICrmWriteLedger` in Core, `EfCrmWriteLedger` in Infrastructure; Spalten `Key` (PK, ≤ 200), `ExternalId` (HubSpot-ID), `CreatedAt`; Migration `CrmWrites`).

| Write | Schlüssel |
|---|---|
| Aufgabe | `task:<taskKey>` (der Task-Schlüssel des Kerns, z. B. `blocked:<prozess>:<zeitpunkt>`) |
| Audit-Notiz | `note:<prozess>:<typ>:<anzahl zustandswechsel>:<hash nachricht>` – ein Retry oder erneuter Lauf mit demselben Ereignis im selben Zustand ergibt dieselbe Notiz |
| Datei mit `ArchiveKey` (Datenkarte) | `file:<dealId>:<ArchiveKey>`, also `file:<dealId>:datacard:<prozess>:r<Revision>` – eine Datei je Schlüssel, unabhängig vom Inhalt |
| Datei ohne `ArchiveKey` (Antragsunterlagen) | `file:<dealId>:<hash dateiname>:<sha-256 inhalt>` – gleicher Name und Inhalt = keine zweite Datei |
| Alarm „Status abgelehnt“ | `alert:status:<prozess>:<zustand>` (Kern-PATCH) bzw. `alert:status-props:<prozess>:<zustand>` (Status je Karte) – ein Alarm je Vorgang, Zustand und PATCH |
| Merker Status je Karte | `status-prop:<prozess>:<property klein>` → zuletzt erfolgreich geschriebener Optionswert; als einziger Schlüssel **überschreibbar** (`SetAsync`, `INSERT … ON CONFLICT DO UPDATE`) |
| Ablage-Notiz | `file-note:<dealId>:<hash der datei-schlüssel>` – dieselben Dateien = keine zweite Notiz |
| Artikel (Auftrag) | `lineitem:<dealId>:<signatur>:<index>` – je Position der unterschriebenen Variante genau ein Artikel |
| Anspruch Auftrag | `order:<dealId>` → Signatur-ID, **vor** dem ersten Write gesetzt (Anspruch, kein Abschluss); eine andere Signatur bzw. ein anderes Projekt am selben Deal schreibt nichts (nur Aufgabe), auch nach abgebrochener erster Übertragung. Ohne `WriteEnabled` nur gelesen |
| Alarm Auftrags-Properties abgelehnt | `alert:order-patch:<signatur>` – `PATCH` mit 400/404/409/422, einmal je Signatur |
| NAB-Karte (Auftrag) | `nabcard:<dealId>:<signatur>` – `PATCH` der `Nab*`-Properties einmal je Deal und Signatur (ExternalId = Deal-ID); eine wiederholte Übernahme überschreibt keine Handkorrekturen |
| Alarm NAB-Karte abgelehnt | `alert:nabcard-patch:<signatur>` – `PATCH` mit 400/404/409/422, einmal je Signatur |
| Auftrags-PDF | Ablage-Schlüssel `order-pdf:<signatur>` → `file:<dealId>:order-pdf:<signatur>` |
| Alarme Auftrag | `alert:order:<projekt>:not-found`, `alert:order:<projekt>:<signatur|none>:no-deal`, `alert:order:<projekt>:<signatur|none>:deal-not-found` |

Hashes (SHA-256, gekürzt auf 16 Hex-Zeichen) statt Klartext, weil Dateinamen und Nachrichten nicht in Schlüssel und Log gehören. Dateien und Ablage-Notiz hängen an der Deal-ID statt an der Prozess-ID, weil `IDocumentArchive` nur die Deal-ID bekommt; Deal und Vorgang sind 1:1 (eindeutiger Index auf `processes.CrmProjectId`).

Ablauf: Ledger prüfen → Treffer: nichts anlegen (Debug-Log) → sonst in HubSpot anlegen → **sofort** festhalten (ohne Abbruch-Token). `RecordAsync` schreibt per `INSERT … ON CONFLICT DO NOTHING` direkt in die Tabelle und speichert keine anderen, halb fertigen Änderungen des DbContexts mit.

**Verbleibende Lücken (bewusst, Dublette statt verlorenem Write):**
- Absturz oder DB-Ausfall genau zwischen erfolgreichem HubSpot-Request und Ledger-Eintrag → der Retry legt das Objekt ein zweites Mal an.
- HubSpot legt an, antwortet aber mit 5xx → der Backoff wiederholt den anlegenden `POST` nicht, der Fehler geht an den Job; der Job-Retry findet keinen Ledger-Eintrag und legt ein zweites Mal an. (Bei 429 legt HubSpot nichts an, dort wiederholt der Backoff gefahrlos.)
- Der Notiz-Schlüssel hängt an `AnmeldeProcess.Transitions.Count`; die Historie wird deshalb nie gekürzt.
- Objekttypen ohne vordefinierten Verknüpfungstyp: Abbruch zwischen Anlegen und Verknüpfen → unverknüpftes Objekt, der Retry legt ein neues an.

Der Kern-Status-PATCH braucht kein Ledger (schreibt immer den aktuellen Stand); die Status-Properties je Karte nutzen den Merker `status-prop:…` (siehe „Status-Properties“).

## Fehlerbehandlung

- **Fachlich** (Deal nicht gefunden, Felder fehlen/ungültig, keine Vollmacht): `CrmProjectData.Problems` → Aggregator → HubSpot-Aufgabe. Kein Retry.
- **Technisch** (401/403/5xx nach Backoff, Netzwerk, beim Schreiben auch 4xx): `HttpRequestException` mit Pfad und Status, nie Body → Hangfire-Retry → danach „blockiert“ + Alarm. Lesen: 404 auf den Deal ist fachlich; beim Schreiben ist jeder Fehlerstatus technisch – Ausnahmen: Status-PATCH mit 4xx außer 429 (dauerhaft, Error-Log + einmaliger Alarm, siehe „Status-Properties“) und die PATCHes der Auftragsübernahme (`Auftrag*`, NAB-Karte) mit 400/404/409/422 (Alarm, weiter); 401/403 bleiben dort technisch.
- MaStR-Login: fehlt eine der beiden Properties (am Objekt, Kontakt bzw. verknüpften Deal oder in der Konfiguration) → kein Login → Aufgabe „MaStR-Login fehlt“ (Kern). Ist nicht genau ein Kontakt bzw. Deal verknüpft (Login dort) → Aufgabe „MaStR-Login nicht lesbar: <Grund>“ (`IMastrCredentialStore.LookupAsync`), gleicher Aufgabenschlüssel.

**Alarm zuerst, HubSpot best effort** (Entscheidung Martin, 06.11.):
- **Blockieren** (`ProcessFailureHandler.BlockAsync`): Vorgang speichern → Alarm-Mail an Martin → Audit-Notiz → Status → Aufgabe. Jeder dieser Schritte ist einzeln abgefangen und wird nur geloggt (Write-Typ, Prozess-ID, Exception-Typ; Alarm auf Error, HubSpot-Writes auf Warning). Der Vorgang bleibt blockiert, die übrigen Schritte laufen weiter. Ist HubSpot die Ursache der Blockade, geht die Mail trotzdem raus.
- **Status** (`ICrmStatusSink`): best effort in `ProcessEngine` (nach jedem Zustandswechsel und am Ende jedes Laufs) und beim Resume. Ein Fehler wird geloggt, der Lauf geht weiter. Weil am Ende jedes Laufs der aktuelle Stand geschrieben wird, falls er im Lauf noch nicht erfolgreich ankam, holt der nächste Lauf einen gescheiterten PATCH nach (idempotent). Endzustände (`Completed`, `Cancelled`) laufen nicht mehr und werden nicht nachgeholt.
- **Audit-Notizen** bleiben nicht best effort: Scheitert die Notiz zu einem Zustandswechsel nach dem Speichern, bricht der Lauf ab (Retry), und der Retry sieht keinen Wechsel mehr – die Notiz fehlt dann in HubSpot. **Akzeptiert**; das technische Log (Serilog) enthält das Ereignis vollständig.
- **Aufgaben** außerhalb der Blockade (fachliche Probleme, Freigaben, Fristen) bleiben technisch: ein Fehler löst den Retry aus, das Ledger verhindert Dubletten.

## Logging

Strukturierte Templates. Information: jeder Write (Typ, Deal-ID, Schlüssel), Lesen Start/Ende mit Anzahl. Debug: übersprungene Writes (`WriteEnabled=false`, Ledger-Treffer, Audit-Stufe zu niedrig). Warning/Error: Fehler. Nie: Namen, Adressen, IBAN, E-Mail, Telefon, Zählernummern, Freitexte, Dateinamen, Notiz- und Aufgabeninhalte, Passwörter, Tokens, Response-Bodies. `DocumentRef.FileName` und `.Reference` sowie `HubSpotFile.Name` sind `[PersonalData]` und werden beim Destrukturieren maskiert.

## Webhook

`POST /webhooks/hubspot` (Signatur v3). Angenommen werden Property-Änderungen am konfigurierten Objekttyp: `deal.propertyChange` (klassisches Deal-Abo, Objekttyp `0-3`), `object.propertyChange` mit passendem `objectTypeId` und Ereignisse ohne `subscriptionType`. Andere Abos (z. B. `contact.propertyChange`, `deal.creation`) werden ignoriert. Start und Storno hängen an `dealstage` mit den Stage-IDs der Deal-Pipeline.

Jede in `TriggerRules` genutzte Property braucht ein eigenes Abo in der HubSpot-App. reinsolar: zusätzlich `deal.propertyChange` für `checklist`, sonst löst `MastrCredentialsProvided` nie aus. Die `Values` sind interne Optionswerte, nicht Labels (vor Go-live über `GET /admin/hubspot/structure` prüfen). Vergleich (`HubSpotTriggerEvaluator.ValueMatches`): beide Seiten getrimmt, ohne Groß-/Kleinschreibung; erst der ganze Wert, dann jeder durch „;“ getrennte Teilwert – auch bei Einzelwert-Properties mit „;“ im Text.

## Mapping-Regeln

- Betreiber-Felder leer → Betreiber = Kunde. Abweichender Betreiber: Vor- und Nachname aus den Betreiber-Feldern; E-Mail, Telefon und IBAN bleiben die des Kunden.
- **Betreiberadresse** (`CrmProjectData.Betreiberadresse` → `NabDataCard.Betreiberadresse`) = immer die Kundenadresse, auch bei abweichendem Betreiber (Entscheidung Martin, 06.11.; keine eigenen Betreiber-Adressfelder). Kein Pflichtfeld: fehlt die Kundenadresse bei abweichendem Anlagenort (oder ist sie dann nicht zerlegbar), meldet der Adapter nichts und der Aggregator nimmt die Anlagenadresse.
- Anlagenort leer → Kundenadresse. Getrennte Adressfelder haben Vorrang vor der einzeiligen Adresse; nicht zerlegbar → fachliches Problem. Endet das Straßenfeld auf eine Hausnummer und ist zugleich das Hausnummernfeld gesetzt → fachliches Problem (nur Feldnamen). Ein Land am Ende der einzeiligen Adresse („Deutschland“, „Germany“, „DE“) wird abgeschnitten, auch ohne Komma.
- Datum/Zeit: reine Datumswerte (`yyyy-MM-dd`, Epoch-ms auf Mitternacht UTC) gelten als Kalendertag, wie sie sind. Werte mit Uhrzeit (ISO 8601 mit Zeit, Epoch-ms ungleich Mitternacht UTC) werden in `HubSpot:TimeZone` (Default `Europe/Berlin`) umgerechnet, dann zählt der Kalendertag. Gilt für die Termine am Deal und für Datums-Trigger.
- Installationstermin = der spätere von Termin Elektroinstallation und Termin Dachmontage.
- Einspeiseart über `HubSpot:EinspeiseartValues`, leer = Teileinspeisung, unbekannter Wert = Problem. NH-Sicherung leer = 63 A.
- Errichter: Deal-Override (`ErrichterFirma` gesetzt) vor Sektion `Errichter` der Instanz; beides leer → fehlendes Feld.
- EVU-Vollmacht: neuester PDF-Anhang an Notizen/E-Mails des Deals, dessen Name `HubSpot:VollmachtFileNamePattern` enthält. Download erst beim Versand.

## MaStR-Passwort

Beschluss Termin 3 (26.10.): Passwort nach erfolgreicher Registrierung löschen. **Bewusste Abweichung** auf Martins Wunsch: Das Passwort bleibt am Deal bzw. Kontakt, `DeleteAsync` loggt nur. Von Michael am 09.12. (Termin 5) bestätigt. Wird das Löschen doch beschlossen, setzt `DeleteAsync` die Passwort-Property per `PATCH` auf leer (nur mit `WriteEnabled`).

## Offen

- reinsolar (08.12.): Start-Stage und vier Deal-Properties zugeordnet, Kundendaten vom Kontakt (Standardnamen, erst nach Scope `crm.objects.contacts.read` verifizierbar); die übrigen Properties legt Michael an, bis dahin leer in `instance.json`.
- Scopes in Michaels Anleitung: Deals, Kontakte (nur lesen, `crm.objects.contacts.read`), Notizen, E-Mails, Aufgaben, Dateien; für die Auftragsübernahme zusätzlich `crm.objects.line_items.read` / `.write`.
- **Endzustände holen keinen gescheiterten Status nach:** Scheitert der PATCH beim Wechsel nach `Completed` oder `Cancelled` (transient), läuft der Vorgang nicht mehr; HubSpot zeigt den vorigen Status, bis jemand eingreift (nur Warning im Log).
- **Kein erneuter Alarm nach gescheitertem Alarm:** Scheitert die Alarm-Mail beim Blockieren, wird das nur geloggt (Error); eine zweite Retry-Kette alarmiert nicht erneut, weil der Vorgang schon blockiert ist. Erinnerung nur über den Watchdog (Frist `Blocked`, 1 Tag), und dessen Aufgabe braucht ein erreichbares HubSpot.
- **Umlaute im Multipart-Dateinamen** (z. B. „Zählerantrag.pdf“) gegen echtes HubSpot prüfen: .NET schreibt zusätzlich `filename*` (RFC 5987); ob die Files API den Namen korrekt übernimmt, ist ungetestet.
- Download der Vollmacht und Einbindung ins Antragspaket kommt mit der PDF-Erzeugung.