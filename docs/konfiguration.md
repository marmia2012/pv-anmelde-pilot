# Konfiguration

Referenz aller Einstellungen: wo sie gesetzt werden, was sie bewirken und was beim Start geprüft wird.

> **Pflege:** Jede neue Einstellung (Options-Property, `Configuration["…"]`, Umgebungsvariable, Docker-/Railway-Variable) wird im selben Change hier eingetragen – und, falls geheim oder umgebungsabhängig, zusätzlich in [config/instances/reinsolar/.env.example](../config/instances/reinsolar/.env.example).

## 1. Wo wird was konfiguriert?

Die Quellen werden in dieser Reihenfolge geladen, **spätere überschreiben frühere** ([Program.cs](../src/PvAutopilot.Host/Program.cs)):

| # | Quelle | Inhalt | Im Repo? |
|---|---|---|---|
| 1 | `src/PvAutopilot.Host/appsettings.json` | nur, was vom Code-Default abweicht und für alle Kunden gilt (heute: Log-Level). Die Defaults selbst (DryRun, MaStR-Testsystem, Kanal Portal …) stehen in den Options-Klassen und in den Tabellen unten | ja |
| 2 | `src/PvAutopilot.Host/appsettings.<Umgebung>.json` | Abweichungen je Umgebung: `Development` (lokale DB, MaStR-Browser sichtbar), `Staging` (`ContinueAfterDryRun`). Für `Production` gibt es keine Datei: dort gelten die Code-Defaults plus ENV. Im Solution Explorer und im VS-Code-Explorer unter `appsettings.json` eingehängt | ja |
| 3 | `config/instances/<instanz>/instance.json` | kundenspezifisch, **nicht geheim**: HubSpot-Properties, Pipeline-Stages, Trigger-Regeln, SharePoint-IDs, Errichter; nur Werte, die vom Code-Default abweichen. Wird nur geladen, wenn `Instance__ConfigFile` gesetzt ist | ja |
| 4 | `src/PvAutopilot.Host/appsettings.Local.json` | lokaler Ersatz für die Umgebungsvariablen (Secrets) bei der Entwicklung. Schlüssel wie in [.env.example](../config/instances/reinsolar/.env.example), `__` als Verschachtelung, z. B. `{ "HubSpot": { "AccessToken": "…" } }` | **nein** (git-ignoriert) |
| 5 | Umgebungsvariablen | alle Secrets und Umgebungsschalter; auf Railway als Service-Variablen | **nein** |
| 6 | Kommandozeile | z. B. `--Submission:Mode=Review` für Einzeltests | – |

Faustregeln:

- **Geheim** (Token, Keys, Passwörter, Connection-String) → nur Umgebungsvariable bzw. lokal `appsettings.Local.json`. Nie in eine JSON-Datei im Repo.
- **Kundenspezifisch, nicht geheim** → `instance.json` der Instanz.
- **Für alle Kunden gleich** → Default in der Options-Klasse; nur abweichende Werte in `appsettings.json`, je Umgebung abweichend → `appsettings.<Umgebung>.json`. Leere Platzhalter gehören nicht in die appsettings.
- **Schreibweise:** In Umgebungsvariablen ersetzt `__` (doppelter Unterstrich) den Doppelpunkt der Verschachtelung: `Reonic:ApiKey` → `Reonic__ApiKey`, Listen per Index: `HubSpot__TriggerRules__0__Values__0`.

### Umgebungen

| Umgebung | `ASPNETCORE_ENVIRONMENT` | Wo | Besonderheiten |
|---|---|---|---|
| Lokal | `Development` (über [launchSettings.json](../src/PvAutopilot.Host/Properties/launchSettings.json)) | `dotnet run` | Postgres aus `docker compose`, MaStR-Browser sichtbar (`Headless=false`), Hangfire-Dashboard unter `/hangfire` |
| Staging | `Staging` | Railway (eigener Service) | `DryRun` + `ContinueAfterDryRun=true` für Demos der ganzen Strecke |
| Produktion | `Production` | Railway (eigener Service) | Default ebenfalls `DryRun`; `ContinueAfterDryRun` technisch gesperrt |

## 2. Checkliste neue Umgebung / neue Instanz

1. Instanzordner `config/instances/<name>/` anlegen (Vorlage: `reinsolar`), `instance.json` mit HubSpot-IDs füllen (Abschnitt 4).
2. Railway-Service anlegen, Variablen aus [.env.example](../config/instances/reinsolar/.env.example) setzen – mindestens:
   `ASPNETCORE_ENVIRONMENT`, `Instance__ConfigFile`, `ConnectionStrings__Autopilot`, `Admin__ApiKey`, `HubSpot__AccessToken`, `HubSpot__ClientSecret`, `Reonic__ApiKey`.
3. `Submission__Mode` bewusst setzen (Default `DryRun`).
4. Nach dem Deploy das Start-Log auf Warnungen zu inaktiven Trigger-Regeln prüfen.
5. PLZ-Tabelle per `PUT /admin/netzbetreiber-plz` hochladen (siehe [README](../README.md#admin-endpunkte)).

## 3. Einstellungen im Einzelnen

Spalte **Wo**: `ENV` = Umgebungsvariable (Railway) bzw. lokal `appsettings.Local.json` · `INST` = `instance.json` · `APP` = `appsettings*.json`.
Spalte **Start**: ✗ = Host startet ohne gültigen Wert nicht.

### Laufzeit und Instanz

| Schlüssel (ENV-Schreibweise) | Wo | Default | Wirkung | Start |
|---|---|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | ENV | `Production` | wählt `appsettings.<Umgebung>.json`; `Production` sperrt `ContinueAfterDryRun` | |
| `Instance:Name` | INST | – | Instanzname, wird an jeden Logeintrag gehängt (`Instance`); ohne Wert `unbekannt` | |
| `Instance__ConfigFile` | ENV | – | Pfad zur `instance.json` (relativ zum Content-Root oder absolut). Im Container: `/app/config/instances/<name>/instance.json`. Gesetzt, aber Datei fehlt → Start bricht ab | (✗) |
| `ASPNETCORE_HTTP_PORTS` | Dockerfile | `8080` | HTTP-Port im Container | |
| `PLAYWRIGHT_BROWSERS_PATH` | Dockerfile | `/ms-playwright` | Ablage des beim Build installierten Chromium | |

### Datenbank

| Schlüssel | Wo | Default | Wirkung | Start |
|---|---|---|---|---|
| `ConnectionStrings__Autopilot` | ENV (lokal: `appsettings.Development.json`) | lokal `Host=localhost;Port=5432;Database=pvautopilot;Username=postgres` | Postgres für Prozess-DB **und** Hangfire. Migrationen laufen beim Start automatisch. Railway: `Host=${{Postgres.PGHOST}};Port=${{Postgres.PGPORT}};Database=${{Postgres.PGDATABASE}};Username=${{Postgres.PGUSER}};Password=${{Postgres.PGPASSWORD}}` | ✗ |

### Einreichung (`Submission`)

| Schlüssel | Wo | Default | Wirkung | Start |
|---|---|---|---|---|
| `Submission__Mode` | ENV / APP | `DryRun` | `DryRun`: Unterlagen werden erzeugt und abgelegt, **nichts versendet**; der Versandkanal läuft als Probelauf mit (Portal Netze Duisburg: ausfüllen bis vor „Absenden“, ggf. Entwurf; Entscheidung Martin 06.12., siehe [prozesssteuerung.md](konzept/prozesssteuerung.md)). `Review`: vor jedem Versand ist eine Freigabe in HubSpot nötig (Trigger `ReviewApproved`). `Live`: vollautomatischer Versand | |
| `Submission__ContinueAfterDryRun` | APP (Staging) / ENV | `false` (Staging: `true`) | Nur Demo: nach einem DryRun weiterlaufen, als wäre versendet worden. Nur mit `Mode=DryRun` und nie in `Production` erlaubt. Wer Staging auf `Review`/`Live` stellt, muss hier `false` setzen | ✗ |

### Admin-Endpunkte

| Schlüssel | Wo | Default | Wirkung |
|---|---|---|---|
| `Admin__ApiKey` | ENV | leer | Erwarteter Wert im Header `X-Admin-Key` für alle `/admin/*`-Endpunkte. **Leer = Admin-Endpunkte gesperrt** (immer 401). Langen Zufallswert verwenden |

Datenblattwerte (Produktdaten ohne Personenbezug, Konzept: [datenblatt-werte.md](konzept/datenblatt-werte.md)):

| Endpunkt | Wirkung |
|---|---|
| `GET /admin/products/datasheet-values?hersteller=&modell=` | alle gespeicherten Werte (Filter optional): Id, Hersteller, Modell, Hash des Datenblatts, Herkunft `ki`/`manuell`, KI-Modell, Werte |
| `PUT /admin/products/datasheet-values/{id}` | Werte korrigieren (Body: alle Felder der Werte, nicht angegebene = leer); setzt die Herkunft auf `manuell`. Manuelle Werte überschreibt die KI nie. 400 bei unplausiblen Werten (Phasen nicht 1–3, negative Werte, cos φ außerhalb 0–1) |
| `DELETE /admin/products/datasheet-values/{id}` | Eintrag löschen; der nächste Vorgang liest das Datenblatt neu aus |

### HubSpot (`HubSpot`)

| Schlüssel | Wo | Default | Wirkung | Start |
|---|---|---|---|---|
| `HubSpot__AccessToken` | ENV | – | Token der Private App (Bearer) für die HubSpot-API | |
| `HubSpot__ClientSecret` | ENV | – | Client-Secret der App, prüft die Webhook-Signatur v3. **Leer = jeder Webhook wird abgelehnt** | |
| `HubSpot__BaseUrl` | APP | `https://api.hubapi.com/` | API-Basis-URL, nur für Tests ändern | |
| `HubSpot:ObjectTypeId` | INST | `0-3` (Deal) | Objekttyp-ID des CRM-Objekts, an dem der Vorgang hängt; aus ihm werden Properties, Anhänge, Pipelines gelesen, an ihm hängen Aufgaben, Notizen und der Status. Webhooks für andere Objekte werden ignoriert: akzeptiert werden `deal.propertyChange` (bei `0-3`; analog `contact`/`company`/`ticket` für `0-1`/`0-2`/`0-5`), `object.propertyChange` mit passendem `objectTypeId` und Ereignisse ohne `subscriptionType`. Beim Laden getrimmt; der Objekttyp-Name `deals` (auch `deal`, ohne Groß-/Kleinschreibung) wird zu `0-3` normalisiert, damit Webhook-Filter (vergleicht `objectTypeId`), „Arbeitsobjekt ist der Deal“ und die API-Pfade dasselbe meinen. Ersetzt `ProjectObjectTypeId`. Umstellen auf das Projekt: [Checkliste](#umschalten-deal--projekt-hubspotobjecttypeid). Warnung beim Start: Trigger-Regel auf `dealstage`, obwohl das Objekt nicht der Deal ist, bzw. auf `hs_pipeline_stage` bei `0-3` | ✗ wenn leer |
| `HubSpot:ProjectObjectTypeId` | – | – | **veraltet**, wird nicht ausgewertet. Ist der Schlüssel noch gesetzt, warnt das Start-Log (kein Abbruch); umbenennen in `ObjectTypeId` bzw. entfernen | |
| `HubSpot:TimeZone` | INST / APP | `Europe/Berlin` | IANA-Zeitzone für Datum-Uhrzeit-Werte aus HubSpot (Termine am Deal, Datums-Trigger): ISO 8601 mit Uhrzeit und Epoch-ms ungleich Mitternacht UTC werden in diese Zone umgerechnet, dann zählt der Kalendertag. Reine Datumswerte (`yyyy-MM-dd`, Mitternacht UTC) bleiben unverändert. Start-Log zeigt den Wert | ✗ bei unbekannter Zone |
| `HubSpot__WriteEnabled` | ENV | `false` | Schreibzugriffe nach HubSpot: Aufgaben, Audit-Notizen, Dateien + Ablage-Notiz, Status-PATCH am Deal, Auftragsübernahme (Artikel, `Auftrag*`-Properties, Auftrags-PDF, NAB-Karte in den `Nab*`-Properties, Deal-Stage „Auftrag erhalten“ und Reonic-Projekt-ID), Angebotslinks (`ReonicAngebot*`). `false` = nichts wird geschrieben, nur ein Debug-Log je übersprungenem Write. Lesen (Deal, Vollmacht, MaStR-Login) ist davon unabhängig. Erst nach Freigabe durch Martin je Umgebung auf `true` | |
| `HubSpot:AuditLevel` | INST | `Info` | welche Audit-Ereignisse als Notiz am Deal landen: `Verbose` (alles, auch interne Zwischenschritte), `Info` (wichtige Zustände, Aufgaben, Fehler), `Error` (nur Blockaden). Zuordnung der Stufen: [hubspot-adapter.md](konzept/hubspot-adapter.md#audit-stufen). Das technische Log (Serilog) enthält immer alle Ereignisse. Start-Log zeigt den Wert | ✗ bei ungültigem Wert |
| `HubSpot:DefaultTaskOwnerId` | INST | leer | HubSpot-Owner-ID für Aufgaben, wenn der Deal keinen Inhaber (`hubspot_owner_id`) hat. Leer = Aufgabe ohne Zuweisung | |
| `HubSpot:VollmachtFileNamePattern` | INST | `Vollmacht` | EVU-Vollmacht = neuester PDF-Anhang (Notizen und E-Mails am Deal), dessen Dateiname diesen Text enthält (Groß-/Kleinschreibung egal). Keiner gefunden → fachliches Problem | ✗ wenn leer |
| `HubSpot:EinspeiseartValues` | INST | leer | interner Optionswert der Einspeiseart-Property → `Teileinspeisung` / `Volleinspeisung`, z. B. `{ "voll": "Volleinspeisung" }`. Leerer Wert am Deal = `Teileinspeisung`, unbekannter Wert = fachliches Problem | |
| `HubSpot:NabStatusValues:Complete`, `HubSpot:NabStatusValues:Incomplete` | INST | leer | interne Optionswerte der Auswahl-Property `NabStatus` (NAB-Karte bei der Auftragsübernahme): `Complete` = Karte ohne Lücken, `Incomplete` = Lücken in `NabFehlendeDaten`. reinsolar: nicht gesetzt (NAB-Karte und `Auftrag*` entfallen seit 09.12., Instanz-Konfiguration geleert). Kommentar als Geschwister-Schlüssel (`_commentNabStatusValues`), nicht im Objekt | ✗ wenn `HubSpot:Properties:NabStatus` gesetzt ist und einer der beiden Werte fehlt, und wenn beide gleich sind (getrimmt, ohne Groß-/Kleinschreibung) |
| `HubSpot:TriggerRules` | INST | – | welche Property-Änderung welches Prozessereignis auslöst, siehe [Abschnitt 4](#4-hubspot-trigger-regeln-hubspottriggerrules) | ✗ |
| `HubSpot:StatusProperties` | INST | leer | **Status je Karte** (z. B. Netzanmeldung, MaStR, Zählerwechsel): Liste aus `{ "PropertyName": "<interner Name>", "Values": { "<ProcessState>": "<interner Optionswert>" } }`. Der Status-Sink (nur mit `HubSpot__WriteEnabled=true`) schreibt je Eintrag den Optionswert zum aktuellen Zustand, in einem **eigenen `PATCH` nach** dem Kern-PATCH (`Properties:Status`, `:Fehlertext`, `:Netzbetreiber`, `:MastrNummer*`): ein falscher Optionswert (HubSpot 400) verhindert so nicht Status, Fehlertext und „blockiert“; er löst einmal je Vorgang und Zustand einen eigenen Betreiber-Alarm aus. Geschrieben wird eine Property nur, wenn sich der Optionswert vom **zuletzt erfolgreich geschriebenen** unterscheidet (Merker `status-prop:<prozess>:<property>` in `crm_writes`, gesetzt erst nach erfolgreichem PATCH): ein gescheiterter PATCH wird nachgeholt, ein Wert, den ein Mensch auf derselben Property gesetzt hat (z. B. „Zugangsdaten erhalten“), wird nicht überschrieben, solange der Zustand denselben Optionswert verlangt. Erst ein Zustand mit anderem Optionswert schreibt wieder. Zustandsnamen ohne Groß-/Kleinschreibung; ein nicht genannter Zustand (oder leerer Optionswert) → diese Property wird nicht geschrieben, der alte Wert bleibt (Debug-Log mit Property und Zustand). Geschriebene Werte loggt der Sink mit Property, Optionswert und Zustand (Information). **DryRun:** Mit `Submission__ContinueAfterDryRun=true` (Staging) läuft der Vorgang nach einem simulierten Versand in den „eingereicht“-Zustand weiter; die Karte zeigt dann „eingereicht“ (bzw. den dafür gemappten Optionswert), obwohl nichts versendet wurde – nur die Versand-Notiz sagt „nicht versendet (DryRun)“. Leerer `PropertyName` = Eintrag inaktiv. Die Einzel-Property `Properties:Status` (Zustandsname) bleibt unabhängig davon bestehen. ENV z. B. `HubSpot__StatusProperties__0__Values__NetzanmeldungSubmitted`. reinsolar: drei vorbereitete, inaktive Einträge mit Vorschlag im `_comment` je Eintrag; Kommentare nie in `Values` (würden als Zustand geprüft) | ✗ bei unbekanntem Zustandsnamen in `Values` (auch im inaktiven Eintrag; Zahlen zählen nicht), bei einem Zustand doppelt (nur Groß-/Kleinschreibung verschieden), bei gleichem `PropertyName` in zwei aktiven Einträgen, bei `PropertyName` gleich einer Property aus `Properties:Status`, `:Fehlertext`, `:Netzbetreiber`, `:MastrNummerAnlage`, `:MastrNummerSpeicher`, und bei Verstoß gegen die **Echo-Regel** (siehe unten). Warnung beim Start: aktiver Eintrag ohne Zuordnung |
| `HubSpot:Properties` | INST | leer | Zuordnung fachlicher Feldname → interner HubSpot-Property-Name, siehe [Abschnitt 5](#5-hubspot-property-zuordnung-hubspotproperties). Leerer Name = Feld wird weder gelesen noch geschrieben | |
| `HubSpot:ContactProperties` | INST | leer | Kunde*-Schlüssel, die vom **verknüpften Kontakt** des Deals gelesen werden statt vom Deal (Schlüssel → interner Kontakt-Property-Name, z. B. `KundeVorname` → `firstname`). Erlaubt nur `KundeAnrede`, `KundeVorname`, `KundeNachname`, `KundeEmail`, `KundeTelefon`, `KundeIban`, `KundeSteuernummer`, `KundeGeburtsdatum`, `KundeStrasse`, `KundeHausnummer`, `KundePlz`, `KundeOrt`, `KundeAdresse` sowie `MastrBenutzername`, `MastrPasswort` (MaStR-Login vom Kontakt). Leerer Name = nicht gesetzt. Nur wenn mindestens ein Kunde*-Wert gesetzt ist, liest die Datenkarte den Kontakt (Scope `crm.objects.contacts.read`); der MaStR-Login wird nur beim MaStR-Schritt gelesen, nie mit der Datenkarte. Sonst kein zusätzlicher Request. Kommentare als eigener Schlüssel neben dem Objekt (z. B. `_commentContactProperties`), nicht darin. Siehe [Abschnitt 5](#5-hubspot-property-zuordnung-hubspotproperties) | ✗ bei unbekanntem/nicht erlaubtem Schlüssel und bei einem Schlüssel, der mit Wert auch in `HubSpot:Properties` steht |
| `HubSpot:DealProperties` | INST | leer | Schlüssel, deren Wert nicht am Objekt (`HubSpot:ObjectTypeId`, z. B. Projekt), sondern am **verknüpften Deal** steht (Schlüssel → interner Deal-Property-Name, z. B. `ReonicProjectId` → `reonic_projekt_id`; Termine, solange sie nicht ans Projekt verschoben sind). Erlaubt: alle Datenkarten-Schlüssel (`Kunde*`, `Betreiber*`, `Anlage*`, `ReonicProjectId`, `Einspeiseart`, `NhSicherungAmpere`, `BestandsanlageVorhanden`, `Termin*`, `Errichter*`) sowie `MastrBenutzername`, `MastrPasswort`. Der Deal wird über `GET crm/v4/objects/{type}/{id}/associations/deals` gefunden (genau einer; keiner = fachliches Problem „kein Deal am Vorgang verknüpft“, mehrere = „mehrere Deals … genau einen Deal verknüpfen“, jeweils HubSpot-Aufgabe), dann `GET crm/v3/objects/deals/{id}?properties=…` (Scope Deals lesen). Ein Schlüssel steht in genau einer der Maps `Properties`, `ContactProperties`, `DealProperties`. Kommentare als eigener Schlüssel neben dem Objekt (`_commentDealProperties`) | ✗ bei unbekanntem Schlüssel, bei einem Schlüssel, der mit Wert auch in `Properties` oder `ContactProperties` steht, und wenn `ObjectTypeId` der Deal (`0-3`) ist und `DealProperties` Werte enthält |
| `HubSpot:ContactAssociationLabel` | INST | leer | Verknüpfungslabel (`associationTypes[].label`, ohne Groß-/Kleinschreibung), an dem bei **mehreren** verknüpften Kontakten der Kunde erkannt wird. Genau ein Kontakt wird immer genommen. Bei mehreren: der eine mit passendem Label; keiner oder mehr als einer mit dem Label → fachliches Problem „mehrere Kontakte …“ (HubSpot-Aufgabe). Leer = wie bisher (mehrere Kontakte = Problem). Gilt für Datenkarte und MaStR-Login | |
| `HubSpot:NotePrefix` | INST | `PV-Pilot` | Präfix aller Notizen des Autopiloten (Audit, Dokumentablage, Versand): „`<Präfix>: …`“. Damit lassen sich die Aktivitäten in HubSpot filtern. Die Notiz zum Versand (Zustandswechsel nach „eingereicht“) nennt zusätzlich Zeitpunkt in `HubSpot:TimeZone`, Netzbetreiber, Kanal (technischer Kanalname, z. B. `netze-duisburg-portal`, bzw. „nicht versendet (DryRun)“; ohne Versandangaben „unbekannt“), Vorgangs-/Entwurfsnummer und die Dateien der Stufe („Dateien: …“: Namen der erzeugten Formulare, für Anhänge aus der Datenkarte nur die Dokumentart wie „Anhang EvuVollmacht“, nie Kundennamen oder Inhalte), soweit bekannt – nur in HubSpot, nie im Log. Kanal und Nummer kommen strukturiert aus dem Audit-Ereignis des Zustandswechsels, nicht aus dem Text des Vermerks. Dateiordner der Ablage: `/pv-autopilot/<Objekt-ID>` | ✗ wenn leer |
| `HubSpot:OrderReceivedDealStage` | INST | leer | Deal-Stage-ID „Auftrag erhalten“. Nach der Unterschrift in Reonic (nicht bei zweiter Unterschrift) setzt die Auftragsübernahme `dealstage` am Deal darauf, nur mit `HubSpot__WriteEnabled=true` und **nur wenn die aktuelle Stage in `OrderReceivedFromStages` steht** (schon dort oder eine andere Stage → nichts, nie zurück). Im selben `PATCH` die Reonic-Projekt-ID, wenn am Deal leer. 400/404/409/422 → einmal Alarm je Signatur (`alert:order-received-patch:<signatur>`); wurde Stage und Projekt-ID zusammen abgelehnt (nicht 404), folgt ein zweiter `PATCH` nur mit der Stage. 401/403/429/5xx → Retry. Leer = Stage-Schritt aus. reinsolar: Stage der Sales-Pipeline folgt | ✗ wenn gesetzt ohne `OrderReceivedFromStages`, und (bei `ObjectTypeId` = Deal) wenn der Wert eine aktive Trigger-Regel auf `dealstage` auslöst (Echo-Regel) |
| `HubSpot:OrderReceivedFromStages` | INST | leer | Liste der Deal-Stage-IDs, aus denen nach „Auftrag erhalten“ verschoben werden darf (z. B. „Angebot versendet“); Vergleich getrimmt, ohne Groß-/Kleinschreibung. ENV z. B. `HubSpot__OrderReceivedFromStages__0` | ✗ wenn gesetzt ohne `OrderReceivedDealStage` |

**Echo-Regel (Startabbruch):** Ein Wert, den der Autopilot selbst in eine Property schreibt, darf nicht Auslöserwert einer aktiven Trigger-Regel auf derselben Property sein – sonst meldet HubSpot die eigene Änderung per Webhook zurück und der Autopilot löst sich selbst aus. Geprüft werden die Optionswerte aus `HubSpot:StatusProperties` und für `Properties:Status` jeder Zustandsname. Vergleich wie im Webhook: Property-Name und Werte getrimmt, ohne Groß-/Kleinschreibung, Mehrfachauswahl `a;b` je Teilwert. Eine aktive Trigger-Regel ohne `Values` (auch eine Datumsregel mit `IsDate`) auf einer geschriebenen Property ist immer ein Konflikt. Properties mit frei geschriebenem Inhalt – `Properties:Fehlertext`, `:Netzbetreiber`, `:MastrNummerAnlage`, `:MastrNummerSpeicher` und, nur bei `ObjectTypeId` `0-3`, die `Auftrag*`/`Nab*`-Properties der Auftragsübernahme, `ReonicProjectId` („Auftrag erhalten“) und `ReonicAngebotExtern`/`ReonicAngebotIntern` (Angebotslinks), die immer am Deal schreiben – dürfen **keine** aktive Trigger-Regel tragen, egal mit welchen `Values`. Inaktive Regeln (leerer `PropertyName`, `Start`/`Cancelled` ohne Werte) zählen nicht; eine Regel mit nur leeren `Values` ist ein eigener Startfehler („Values enthält nur leere Werte“, siehe [Abschnitt 4](#4-hubspot-trigger-regeln-hubspottriggerrules)), kein Echo. Die Meldung nennt Regel, Property und Wert. Folge für die Konfiguration: Werte, die ein Mensch als Auslöser setzt (z. B. „bestätigt“, „Rückfrage/Mangel“, „Zugangsdaten erhalten“), schreibt der Autopilot nicht; der zugehörige Zustand bleibt in `Values` dann unbelegt, oder Auslöser und Status liegen auf getrennten Properties.

Start-Log: `HubSpot: Objekttyp …, WriteEnabled …, AuditLevel …`, `Zeitzone …` und `Status-Property (Zustandsname) …, Status-Properties je Karte aktiv …` (ohne Secrets).

Struktur des Objekttyps (Pipelines mit Stage-IDs, Properties mit internen Namen und Optionswerten, zusätzlich `contactProperties` der Kontakte) liefert `GET /admin/hubspot/structure` mit Header `X-Admin-Key` – nur Metadaten, keine Datensätze. Fehlt der Scope `crm.objects.contacts.read` (HTTP 403), bleibt `contactProperties` leer und `contactPropertiesNote` nennt den Grund. Damit `TriggerRules`, `Properties`, `ContactProperties` und `EinspeiseartValues` füllen.

Fest im Code (keine Einstellung): Ablageordner der Dateien `/pv-autopilot/<dealId>` (privat), Datenkarte als `nab-datenkarte-r<Revision>.json` (eine Datei je Vorgang und Revision, ohne `DocumentRef.Reference`, ohne Steuernummer und Geburtsdatum – beide bleiben nur in der Prozess-DB). Ein dauerhaft abgelehnter Status-PATCH (4xx außer 429) löst einmal je Vorgang, Zustand und PATCH (Kern bzw. Status je Karte) einen Betreiber-Alarm aus. Idempotenz der Writes über die Tabelle `crm_writes` (Migration `CrmWrites`, läuft beim Start automatisch; dort auch die Merker `status-prop:…` der Status je Karte), siehe [hubspot-adapter.md](konzept/hubspot-adapter.md#idempotenz).

#### Umschalten Deal → Projekt (`HubSpot:ObjectTypeId`)

Beschluss Termin 5 (09.12.): Arbeitsobjekt wird das HubSpot-Projekt statt des Deals. Ein Vorgang hängt an der ID seines Objekts (`processes.CrmProjectId`); ein Wechsel des Objekttyps bei laufenden Vorgängen würde deren Deal-IDs als Projekt-IDs lesen. Checkliste je Umgebung (erst Staging, dann Produktion):

1. **Keine offenen Vorgänge**: alle Vorgänge der Umgebung sind `Completed` oder `Cancelled` (Admin-Endpunkte); sonst abschließen bzw. abbrechen und nach dem Umschalten am Projekt neu starten.
2. **`HubSpot:ObjectTypeId`** auf die Objekttyp-ID des Projekts setzen (z. B. `0-970`; über `GET /admin/hubspot/structure` prüfen).
3. **Alle `TriggerRules` auf Projekt-Properties**: Start (und ggf. Storno) auf `hs_pipeline_stage` mit den Stage-IDs der Projektpipeline statt `dealstage`; Freigabe-, Datums- und Checkbox-Regeln auf die Properties am Projekt. Der Start warnt, wenn eine Regel noch auf `dealstage` liegt (umgekehrt `hs_pipeline_stage` bei `0-3`); andere Properties prüft er nicht gegen den Objekttyp.
4. **`Properties`, `StatusProperties`** auf Projekt-Properties; Werte, die am Deal bleiben, nach `DealProperties` (Startfehler, wenn ein Schlüssel in zwei Maps steht).
5. **Webhook-Abo** in der HubSpot-App: `object.propertyChange` für den Projekt-Objekttyp, je Property aus den `TriggerRules` ein Abo. Das alte `deal.propertyChange` wird danach ignoriert (anderer Objekttyp) und kann entfallen.
6. **Scopes** der Private App: Projekte lesen und (mit `WriteEnabled`) schreiben, zusätzlich Deals lesen für `DealProperties`.
7. Start-Log prüfen (`HubSpot: Objekttyp …`, keine Warnungen zu `TriggerRules`), dann einen Testvorgang am Projekt im `DryRun` durchlaufen lassen.

Scopes der Private App: Deals, Notizen, E-Mails und Dateien lesen; mit `HubSpot:ContactProperties` zusätzlich `crm.objects.contacts.read` (Kundendaten vom Kontakt; ohne den Scope wirft das Lesen 403 = technischer Fehler, der Strukturendpunkt meldet stattdessen einen Hinweis); mit `WriteEnabled` zusätzlich Deals, Aufgaben, Notizen und Dateien schreiben. Für die Auftragsübernahme Reonic → HubSpot zusätzlich `crm.objects.line_items.read` (fremde Artikel zählen, auch in der Vorschau) und `crm.objects.line_items.write` (Artikel anlegen). Die genaue Scope-Liste kommt mit der Aktualisierung von Michaels Anleitung (Plan, „Annahmen und offene Punkte“).

### Anlagenerrichter (`Errichter`)

Errichter der Instanz für alle Vorgänge. Liefert der Deal einen eigenen Errichter (`HubSpot:Properties` `ErrichterFirma` gesetzt), hat dieser Vorrang. Ohne beide fehlt in der Datenkarte „Anlagenerrichter“ (fachliches Problem, kein Startabbruch).

| Schlüssel | Wo | Default | Wirkung |
|---|---|---|---|
| `Errichter:Firma` | INST | leer | Firma des Elektro-Errichters. Leer = kein Instanz-Errichter |
| `Errichter:Ort` | INST | leer | Ort des Errichters. Leer = kein Instanz-Errichter |
| `Errichter:Eintragungsnummer` | INST | leer | Eintragungsnummer im Installateurverzeichnis |
| `Errichter:EingetragenBeiNetzbetreiber` | INST | leer | Netzbetreiber, bei dem der Errichter eingetragen ist |
| `Errichter:Strasse` | INST | leer | Straße und Hausnummer des Errichters (E.3, E.8, Portal Netze Duisburg). **Format „Straße Hausnummer“** (z. B. `Werkstraße 5`, `Am Hafen 12a`): Das Portal will Straße und Hausnummer einzeln; die Hausnummer ist das letzte Token mit Ziffer am Ende. Gilt für den Instanz-Errichter und für einen Deal-Override mit derselben Firma (getrimmt, Groß/klein egal); bei einer fremden Firma am Deal bleiben alle Kontaktfelder und die Ansprechperson leer. Leer = Feld bleibt leer; im Portal Pflicht (fehlt → Portal-Lauf bricht vor dem Login ab) |
| `Errichter:PlzOrt` | INST | leer | PLZ und Ort des Errichters für die Zeile „Firma, Ort“ (E.3, E.8); leer = `Errichter:Ort`. **Format „PLZ Ort“** (z. B. `47051 Duisburg`): Das Portal braucht die fünfstellige PLZ am Anfang (Pflicht). Gilt wie `Errichter:Strasse` |
| `Errichter:Telefon` | INST | leer | Telefon des Errichters (E.3, E.8, Feld „Telefon, E-Mail“; Portal Netze Duisburg). Gilt wie `Errichter:Strasse` |
| `Errichter:Email` | INST | leer | E-Mail des Errichters (E.3, E.8; Portal Netze Duisburg). Gilt wie `Errichter:Strasse` |
| `Errichter__AnsprechpartnerAnrede` | ENV | leer | Anrede der Ansprechperson des Errichters im Portal Netze Duisburg (Dialog „Anlagenerrichter“): `Herr` oder `Frau`; anderes/leer = keine Auswahl („Frau“ ist im Portal noch nicht aufgenommen). Gilt wie `Errichter:Strasse`. Kein Secret, aber Name einer natürlichen Person: **nur per ENV setzen**, nicht in `instance.json` |
| `Errichter__AnsprechpartnerVorname` | ENV | leer | Vorname der Ansprechperson (Portal Netze Duisburg). Pflicht für das Portal: fehlt er, bricht der Portal-Lauf vor dem Login ab (Probelauf: technischer Fehler mit Mail an Martin; Versand: nicht versendet). Gilt wie `Errichter:Strasse`. Nur per ENV wie `AnsprechpartnerAnrede` |
| `Errichter__AnsprechpartnerNachname` | ENV | leer | Nachname der Ansprechperson; Pflicht wie `AnsprechpartnerVorname`. Gilt wie `Errichter:Strasse`. Nur per ENV wie `AnsprechpartnerAnrede` |
| `Errichter__UnterschriftBildPfad` | ENV | leer | Pfad zu einem PNG/JPEG der Unterschrift des Errichters (z. B. auf dem Railway-Volume, `/data/signatures/errichter.png`). Das Bild wird in die Unterschriftsfelder von **Errichter/Installateur/Fachplaner** eingebettet: E.3, E.8, Zählerantrag, Mantelbogen und E.1 (jeweils als Bevollmächtigter des Anschlussnehmers, Entscheidung 10.12.); **nicht** in Felder, die nur der Anlagenbetreiber unterschreibt (E.8 links, Zählerantrag rechts). Hat Vorrang vor `UnterschriftBildBase64`. Nie ins Repo. Fehlt oder ist unlesbar/kein PNG/JPEG: Felder bleiben leer, Warnung beim Start, kein Fehler |
| `Errichter__UnterschriftBildBase64` | ENV (Secret) | leer | Dasselbe Bild Base64-kodiert in einer Umgebungsvariable, wenn kein Volume genutzt wird. Gilt wie `UnterschriftBildPfad`; der Pfad hat Vorrang. Nie loggen, nie in `instance.json` |

### ZEREZ (`Zerez`)

Leser für das Einheitenzertifikate-Register (zerez.net, nur lesend, ohne Login). **Inaktiv, solange die Selektoren (`ZerezSelectors`) nicht aufgenommen sind** (Warnung beim Start); dann gelten Katalog und KI wie bisher. Reihenfolge der Werte: ZEREZ → Katalog → KI.

| Schlüssel | Wo | Default | Wirkung |
|---|---|---|---|
| `Zerez:BaseUrl` | APP | `https://www.zerez.net/` | Einstieg des Registers; muss eine https-URL sein (Startvalidierung ✗) |
| `Zerez:TimeoutSeconds` | APP | `30` | Zeitlimit je Suche/Seite in Sekunden (1–300, Startvalidierung ✗) |

Admin-Endpunkte für den Cache (Tabelle `zerez_units`, ZEREZ-Daten ohne Personenbezug): `GET /admin/products/zerez-units?zerezId=`, `PUT /admin/products/zerez-units/{id}` (korrigieren, setzt Herkunft `manuell`; manuelle Werte überschreibt der Leser nie), `DELETE /admin/products/zerez-units/{id}` (nächster Vorgang liest neu).

### Reonic (`Reonic`)

| Schlüssel | Wo | Default | Wirkung | Start |
|---|---|---|---|---|
| `Reonic__ApiKey` | ENV | – | v3-Key `rnc_v3_…` (Header `X-Authorization`), Leserechte auf projects, checklists, components, files; mit `Reonic__WriteEnabled` zusätzlich `checklists:write` (Schaltplan-Export, nur Rückfall) bzw. `projects:write` (Verschieben nach „Auftrag erhalten“; `links:read` für den internen Angebotslink). Lokal reicht ein Dummy-Wert zum Starten | ✗ |
| `Reonic__BaseUrl` | APP | `https://api.reonic.com/rest/v3/` | API-Basis-URL, **muss mit `/` enden** | ✗ |
| `Reonic__BypassCache` | APP | `true` | Reonic cacht GET-Antworten bis 1 h. `true` liest Checklisten ungecacht (Komponentenkatalog bleibt gecacht); zählt gegen das kleinere „uncached“-Rate-Limit | |
| `Reonic:ChecklistTemplateId` | INST | – (Pflicht) | ID der Checklisten-Vorlage „Beratung“ (reinsolar: `0b10b277-5aed-4193-9f74-a91155c959f1`, Version 15); gelesen wird `GET /checklists/{projectId}/{ChecklistTemplateId}`, Segment „Netzanmeldung – Zähler und Messkonzept“. Ersetzt `Reonic:ChecklistStage` (der Endpunkt je Phase ist bei Reonic seit 04.12.2026 veraltet, Abschaltung 31.03.2027). Fehlt die ID, startet der Host nicht | ✗ |
| `Reonic:ZerezId:Field` | INST | `articleNumber` | Feld der Reonic-Komponente, in dem die ZEREZ-ID (Einheiten-Code) steht: `articleNumber` (Katalogversion, sonst Position der Variante), `gtin`, `description` (Position der Variante) oder `technicalInfo`. Pflicht für Wechselrichter und Speicher (fehlt sie: fachliches Problem „ohne ZEREZ-ID“), optional für Wallbox. Anderer Wert: Start abgebrochen | ✗ |
| `Reonic:ZerezId:Pattern` | INST | leer | Regulärer Ausdruck, der die ID aus dem Feld herauslöst (benannte Gruppe `id`, sonst erste Gruppe, sonst der ganze Treffer). Leer = der ganze, getrimmte Feldwert. Kein Treffer = keine ZEREZ-ID. Ungültiger Ausdruck: Start abgebrochen | ✗ |
| `Reonic__WriteEnabled` | ENV / INST | `false` | Schreibende Aufrufe an Reonic, zwei Verwendungen. **(1) Schaltplan-Export:** der PDF-Export der Checkliste „Baustellendokumentation“ (`POST /checklists/{projectId}/{templateId}/export`, Scope `checklists:write` am API-Key). Der Export ist nur noch Rückfall, wenn ein hochgeladenes Schaltplan-Bild nicht einbettbar ist (z. B. HEIC); der Regelfall (Datei direkt laden) braucht kein Schreibrecht. `false` = kein Export: ohne Schaltplan im Platz der Beratung ein fachliches Problem „… Reonic:WriteEnabled aus …“, im Modus `DryRun` nur ein Hinweis (Audit). Ein früher angestoßener Export (Ledger) wird weiter gelesen. **(2) Auftrag erhalten:** Verschieben eines Projekts nach der Unterschrift in die Spalte `Reonic:AuftragErhalten` (`POST /residentialProjects/{id}/update`, Scope `projects:write`); `false` = nur lesen, das Log zeigt, was verschoben würde. Erst nach Freigabe durch Martin je Umgebung auf `true`, vorerst nur Testprojekte. instance.json reinsolar: `false` | |
| `Reonic:Schaltplan:ChecklistTemplateId` | INST | leer | ID der Checklisten-Vorlage „Baustellendokumentation“. Aus deren Schaltplan-Platz wird der Schaltplan direkt geladen (PDF unverändert, JPEG/PNG auf eine A4-Seite), der PDF-Export mit Seitenschnitt ist nur Rückfall ([reonic-adapter.md](konzept/reonic-adapter.md#schaltplan-aus-der-baustellendokumentation)). **Leer = aus**: dann gilt nur der Schaltplan-Platz der Checkliste „Beratung“. Gefüllt: Baustellendokumentation hat Vorrang, der Platz der Beratung ist Fallback. Leerer Platz → fachliches Problem „Schaltplan in der Baustellendokumentation nicht hochgeladen“ (kein Export). Nur für die Netzanmeldung, nicht für die Auftragsübernahme. reinsolar: noch einzutragen (ID aus Reonic) | ✗ bei `/` oder `?` in der ID |
| `Reonic:Schaltplan:PageMarker` | INST | `Schaltplan` | Text, an dem der Schaltplan erkannt wird (ohne Leerraum, Groß-/Kleinschreibung egal; „Schaltplan“ trifft auch „Übersichtsschaltplan“): im Titel des Items bzw. Platzes der Baustellendokumentation (zusätzlich gelten Items vom Typ `schematicDiagram`/`circuitPlan`) und im Export-Rückfall auf den Seiten. Kein Treffer im Export = fachliches Problem „Schaltplan nicht im Export gefunden“ | ✗ wenn leer |
| `Reonic__WebhookSecret` | ENV | leer | Secret des Reonic-Webhooks `POST /webhooks/reonic` (HMAC-SHA256 über `${X-Reonic-Timestamp}.${Body}`, Header `X-Reonic-Signature`, Zeitstempel ±5 min; Body höchstens 256 KB, sonst 413). Startet die Auftragsübernahme nach der Unterschrift ([reonic-hubspot-auftrag.md](konzept/reonic-hubspot-auftrag.md)). **Leer = Webhook aus** (jede Anfrage 401, Start-Log warnt einmal „Reonic-Webhook deaktiviert“, kein Startabbruch). Manuell geht die Übernahme immer über `POST /admin/reonic/projects/{projectId}/order-sync` | |
| `Reonic:AuftragErhalten:BoardId`, `Reonic:AuftragErhalten:ColumnId` | INST | leer | Kanban-Spalte „Auftrag erhalten“ (IDs aus `GET /kanbanBoards`). Nach der Unterschrift (`residentialOffer_signed`, nicht bei zweiter Unterschrift) wird das Projekt dorthin verschoben, wenn es noch nicht dort und nicht in einer späteren Phase steht (`installation` mit anderer Spalte, `finished`, eine Phase nach `Reonic:AuftragErhalten:Stage` oder unbekannte Phase → nichts, nie zurück). Gesendet wird nur die Zielplatzierung: `kanbanPlacements` ersetzt alle Platzierungen, alle Einträge müssen in einer Phase liegen, und die Zielplatzierung verschiebt das Projekt in die Phase des Ziel-Boards (bei der Unterschrift `offer` → `installation`); die bisherigen Platzierungen gehören zur alten Phase und fallen weg. Der Zustand wird vor dem Schreiben immer ohne Reonic-Cache gelesen (auch mit `Reonic:BypassCache=false`). 4xx (außer 429) → einmal Alarm je Signatur (`alert:reonic-move:<signatur>`), 5xx/429 → Retry. Beide leer = aus. reinsolar: folgen | ✗ wenn nur einer gesetzt ist |
| `Reonic:AuftragErhalten:Stage` | INST | `installation` | Phase des Ziel-Boards (`projectStage` aus `GET /kanbanBoards`: `request`, `offer`, `installation`, `finished`). Bewusst Konfiguration statt Abfrage: die Phase eines Boards ändert sich nicht, die IDs kommen bei der Einrichtung ohnehin aus `GET /kanbanBoards`, und so braucht der API-Key keinen zusätzlichen Scope `workspace:read` und der Lauf keinen weiteren Request. Steht das Projekt in einer späteren Phase als dieses Board, wird nichts verschoben. Falsch eingetragen → Reonic lehnt ab (4xx) → Alarm | ✗ wenn `AuftragErhalten` gesetzt ist und der Wert keine bekannte Phase ist |
| `Reonic:DetailplanungFertigColumnId` | INST | leer | Spalten-ID „Detailplanung fertig“. Meldet Reonic `project_kanbanColumnChanged` eines Wohnprojekts (`projectType = residential`) mit dieser `newKanbanColumnId`, schreibt ein Job die Angebotslinks (`HubSpot:Properties` `ReonicAngebotExtern`, `ReonicAngebotIntern`) an den Deal (`integrations.hubspotDealId`), nur mit `HubSpot__WriteEnabled=true` und nur geänderte Werte. Dedupe über `X-Reonic-Event-Id` (Ledger `reonic-event:<id>`, nach erfolgreichem Lauf). Leer = aus (Ereignis wird mit 200 ignoriert). Ohne zugeordnete `ReonicAngebot*`-Property liest der Job Reonic gar nicht. `GET /links` mit 401/403 (Scope `links:read` fehlt) → nur der externe Link, einmal Alarm (`alert:offer-links:internal-denied`). reinsolar: folgt | ✗ wenn gleich `Reonic:AuftragErhalten:ColumnId` (das eigene Verschieben löste sonst die Angebotslinks aus) |
| `Reonic:OfferWebUrlTemplate` | INST | leer | URL-Vorlage des externen Angebotslinks (Web-Ansicht „Finalisieren → Web“; die API hat kein Feld) mit `{tenantId}` (Segment nach `/public/` in `customerPortalUrl`), `{projectId}` und `{variantId}` (`primaryOfferVariantId`), Werte URL-kodiert. Leer oder ein benötigter Wert fehlt → kein externer Link (Warnung je Lauf), der interne (`GET /links?type=residentialOffer`, Scope `links:read`) wird trotzdem geschrieben. reinsolar: Muster liest Martin am Testprojekt ab | ✗ wenn gesetzt und nicht `https://` |
| `Reonic:OrderTransfer:LineItems` | INST | `true` | Auftragsübernahme: Positionen als Artikel (Line Items) an den Deal. `false` = keine Line-Item-Aufrufe (weder Anlegen noch Zählen fremder Artikel), `lineItemCount` 0, keine Preisprobleme in der Aufgabe „Auftragsübernahme aus Reonic prüfen“, und eine unterschriebene Variante ohne Positionen blockiert „Auftrag erhalten“ nicht. reinsolar: `false` | |
| `Reonic:OrderTransfer:SignedPdf` | INST | `true` | Auftragsübernahme: unterschriebenes PDF laden und am Deal ablegen. `false` = kein Download, keine Datei, kein PDF-Problem. reinsolar: `false` | |

Einrichtung in Reonic: Webhook-URL `https://<host>/webhooks/reonic`, Events `residentialOffer_signed`, `project_kanbanColumnChanged` und `residentialOffer_signatureWithdrawn` (legt eine Aufgabe „Unterschrift in Reonic zurückgezogen“ am Deal an, nichts wird zurückgesetzt), Secret = `Reonic__WebhookSecret`. Für die Automatisierung braucht der API-Key zusätzlich `links:read` (interner Angebotslink) und mit `Reonic__WriteEnabled=true` `projects:write`. Fest im Code: Webhook-Body höchstens 256 KB; ohne Secret oder Signatur-/Zeitstempel-Header 401, ohne den Body zu lesen. Download von `signedPdfUrl` über einen eigenen HttpClient ohne API-Key, nur https, höchstens 20 MB (Auftragsübernahme; der Dokumentabruf für Portal-Upload und KI nutzt `Documents__MaxBytes`); Job-Retries 30 s/2/10/30 min, danach Alarm. Eine gemeldete, aber in Reonic nicht sichtbare Signatur zählt als technischer Fehler (Retry). Ein HubSpot-Deal wird vor dem ersten Write für die Signatur beansprucht (`order:<dealId>`); ein abgelehnter `PATCH` der `Auftrag*`-Properties (400, 404, 409, 422) alarmiert einmal (`alert:order-patch:<signatur>`, mit Nachhol-Weg über den Admin-Endpunkt mit `signatureRequestId`) und blockiert Artikel und PDF nicht; 401/403/429/5xx sind technisch (Retry, danach Job-Alarm). Die `Auftrag*`-Properties sind nicht write-once: jeder Lauf (Retry, Admin) patcht sie erneut.

Schaltplan, fest im Code: Direktweg ohne Ledger. Export-Rückfall: Ledger-Schlüssel `schaltplan-export:<reonicProjekt>:<signatur>` in `crm_writes`, Signatur = 16 Hex-Zeichen SHA-256 über die stabilen Felder der Checkliste (ohne URLs); höchstens ein Export je Stand. `GET /files/{fileId}`: 404 = noch nicht fertig → technischer Fehler, Job-Retry 30 s/2/10/30 min. Ist der Ledger-Eintrag älter als **1 h** und die Datei weiter 404, wird einmal neu exportiert (Schlüssel `…:2`); bleibt auch der aus → fachliches Problem „Export in Reonic fehlgeschlagen“. Export-Body: `showContactDetails`, `showIrrelevant`, `showExamples`, `showTitle` = `false`. Downloads über signierte URLs mit dem Client ohne API-Key, Grenze `Documents__MaxBytes` (größer = fachliches Problem). Dateien und URLs werden nicht gespeichert; beim Upload wird der Schaltplan aus der Referenz neu geholt.

### Microsoft Graph (`Graph`)

App-Registrierung mit Client-Credentials; dieselbe Registrierung nutzt später das Postfach (Graph-Mail). Token: `https://login.microsoftonline.com/<Tenant>/oauth2/v2.0/token`, Scope `https://graph.microsoft.com/.default`, im Speicher zwischengehalten.

| Schlüssel | Wo | Default | Wirkung | Start |
|---|---|---|---|---|
| `Graph__TenantId` | ENV | leer | Verzeichnis-(Mandanten-)ID der App-Registrierung | |
| `Graph__ClientId` | ENV | leer | Anwendungs-(Client-)ID | |
| `Graph__ClientSecret` | ENV | leer | Client-Secret. Sind die drei Werte nicht gesetzt, schlägt jeder SharePoint-Abruf technisch fehl (Start-Log warnt, wenn SharePoint konfiguriert ist) | |

### SharePoint (`SharePoint`)

Produktunterlagen (Zertifikate) je Komponente; das Datenblatt kommt aus Reonic, nicht von hier. Ordner `{ProductRootPath}/{Hersteller}/{Modell}/`, Namen bereinigt (`/ \ : * ? " < > | # %` → `-`). Konzept: [datenblatt-werte.md](konzept/datenblatt-werte.md#sharepoint).

| Schlüssel | Wo | Default | Wirkung | Start |
|---|---|---|---|---|
| `SharePoint:SiteId` | INST | leer | Graph-Site-ID der Produktunterlagen (zur Dokumentation; die Abrufe laufen über `DriveId`) | |
| `SharePoint:DriveId` | INST | leer | Graph-Drive-ID (Dokumentbibliothek). **Leer = SharePoint nicht konfiguriert**: keine Produktunterlagen von dort, einmalige Warnung beim Start | |
| `SharePoint:ProductRootPath` | INST | leer | Wurzelordner, darunter `{Hersteller}/{Modell}/` | |
| `SharePoint:DocumentPatterns` | INST | Standardmuster für `Einheitenzertifikat`, `NaSchutzZertifikat`, `NaSchutzPruefbericht` (`SharePointOptions.DefaultDocumentPatterns`) | Dokumentart (Name aus `DocumentKind`) → Liste regulärer Ausdrücke für den Dateinamen, Groß-/Kleinschreibung egal. Eine genannte Art ersetzt ihren Standard; eine Datei bekommt höchstens eine Art. Für `Datenblatt` gibt es **keinen** Standard (kommt aus Reonic, keine Doppelanhänge) | ✗ bei unbekannter Art oder ungültigem Ausdruck |

Verhalten: Ordner fehlt → leere Liste und Warnung `Keine Produktunterlagen in SharePoint: <Hersteller> <Modell>`. Graph 401/403 → technischer Fehler mit Hinweis auf App-Registrierung und Sites-Leserecht; 429/5xx → Backoff 2/4/8/16 s, danach technischer Fehler (Retry der Prozesssteuerung). Das Bearer-Token geht nur an `graph.microsoft.com`; lehnt Graph es mit 401 ab, wird es verworfen und die Anfrage (nur ohne Body) genau einmal mit neuem Token wiederholt. Stoppt das Auflisten eines Produktordners an der festen Grenze von 20 Seiten, obwohl Graph weitere meldet, warnt das Log (Hersteller, Modell, Seitenzahl).

### OpenAI (`OpenAI`)

Liest die technischen Werte aus dem Reonic-Datenblatt (Responses API, PDF als Datei-Eingabe, Structured Outputs). Konzept: [datenblatt-werte.md](konzept/datenblatt-werte.md).

| Schlüssel | Wo | Default | Wirkung | Start |
|---|---|---|---|---|
| `OpenAI__ApiKey` | ENV | leer | API-Key aus dem Account des Kunden. **Leer = KI-Auslesen aus**: Datenblattfelder bleiben leer, einmalige Warnung beim Start | |
| `OpenAI__Model` | ENV / INST | leer (kein Default im Code) | Modell der Responses API. **Pflicht, sobald ein Key gesetzt ist** | ✗ wenn Key gesetzt und Modell leer |
| `OpenAI__TimeoutSeconds` | ENV / APP | `120` | Höchstdauer eines Aufrufs in Sekunden (1–600); Timeout = technischer Fehler (Retry) | ✗ außerhalb 1–600 |

Fehler: 429 (Rate-Limit)/5xx/Timeout → technischer Fehler (Retry der Prozesssteuerung, dann „blockiert“). 401/403/404 (Key oder Modell falsch) und 429 mit Fehlercode `insufficient_quota` (Kontingent aufgebraucht) sind dauerhaft: Werte leer, Hinweis am Vorgang (Audit `datacard-warning`), der Vorgang läuft weiter, nichts wird gespeichert (bewusste Abweichung vom Plan B3: die Datenblattwerte sind optional und dürfen nicht blockieren). 400 (Dokument abgelehnt), unvollständige oder nicht schemakonforme Antwort → leere Werte, Warnung im Log, nichts wird gespeichert (nächster Lauf versucht es erneut). Antwort-Bodies werden nie geloggt; das Log nennt Produkt, Anzahl gefundener Werte und Tokens.

### Dokumentabruf (`Documents`)

Abruf der Dateien hinter einem Dokumentverweis (Reonic, SharePoint, HubSpot-Dateien) für das Auslesen der Datenblätter und später den Portal-Upload.

| Schlüssel | Wo | Default | Wirkung | Start |
|---|---|---|---|---|
| `Documents__MaxBytes` | ENV / APP | `26214400` (25 MB) | größtes Dokument in Bytes. Ein größeres Dokument ist ein fachliches Problem; bei einem Datenblatt meldet die Datenkarte „Datenblatt zu groß für das automatische Auslesen“, bei einem Portal-Anhang bricht der Versand vor dem Login mit „Anhang zu groß“ ab. Ein nicht abrufbares Datenblatt ergibt leere Werte und einen Hinweis (kein Abbruch). Der Reonic-Download für das Auftrags-PDF behält sein festes Limit von 20 MB | ✗ wenn ≤ 0 |

### Netzbetreiber (`Netzbetreiber:<Code>`)

Je Netzbetreiber-Adapter ein Unterabschnitt.

| Schlüssel | Wo | Default | Wirkung |
|---|---|---|---|
| `Netzbetreiber:NetzeDuisburg:Channel` | INST | `Portal` | Antragsweg: `Portal` oder `Mail`. Beschluss 09.11.2026: immer Portal; `Mail` bleibt als Code. Unterlagen sind identisch, nur der Versandkanal wechselt |
| `Netzbetreiber:NetzeDuisburg:MailRecipient` | INST | leer | Empfängeradresse beim Kanal `Mail` |
| `Netzbetreiber__NetzeDuisburg__PortalUrl` | APP | Login-URL des SAP-Portals | Einstieg beim Kanal `Portal` |
| `Netzbetreiber__NetzeDuisburg__PortalUser` | ENV (Secret) | leer | Benutzer des Installateur-Zugangs im Portal Netze Duisburg. **Startvalidierung (✗):** Pflicht, sobald `Channel=Portal` **und** die Klickstrecke bis zum Probelauf aufgenommen ist (`NetzeDuisburgSelectors.CanRehearse`, seit 08.12.2026 `true`): Schon der DryRun-Probelauf meldet sich im Portal an. Mit `Channel=Portal` startet die Anwendung also nur noch mit Zugangsdaten (auch auf Staging) |
| `Netzbetreiber__NetzeDuisburg__PortalPassword` | ENV (Secret) | leer | Passwort dazu; gleiche Startvalidierung wie `PortalUser`. Nie loggen, nie in `instance.json` |
| `Netzbetreiber__NetzeDuisburg__ScreenshotDirectory` | ENV | leer | Verzeichnis auf dem Railway-Volume (z. B. `/data/screenshots/netze-duisburg`) für Screenshots der Portal-Klickstrecke (je Portalseite nach dem Ausfüllen: `seite-1-anlage`, `seite-2-personen`, `seite-3-upload`; nach dem Upload, Entwurf/Absenden, bei Fehlern). Dateiname `{UTC-Zeit}-{Vorgang}_{Einreichungsart}[_r{Revision}]-{Schritt}.png`. Screenshots enthalten Kundendaten: nur auf dem Volume, im Log nur die Screenshot-ID. Leer = keine Screenshots. Aufräumen ist noch nicht umgesetzt |
| `Netzbetreiber:NetzeDuisburg:MantelbogenWallboxKw` | INST | `4.2` | Wallbox-Leistung in kW, ab der (**echt größer**) der Mantelbogen für steuerbare Verbrauchseinrichtungen (§ 14a EnWG) mit der Netzanmeldung erzeugt wird: separater Zähler ja, Messkonzept MK 2, Errichter als Fachplaner. Muss größer als 0 sein (Startvalidierung ✗). Die Portal-Upload-Zeile ist noch Platzhalter: Versand scheitert vor dem Absenden, solange sie fehlt |
| `Netzbetreiber:NetzeDuisburg:RequiredAttachments` | INST | `EvuVollmacht`, `Schaltplan` | Pflichtanhänge der Netzanmeldung (Werte von `DocumentKind`, z. B. `Lageplan`, `Datenblatt`, `Einheitenzertifikat`, `NaSchutzZertifikat`, `NaSchutzPruefbericht`). Fehlt einer in der Datenkarte → fachliche Prüfung schlägt fehl (HubSpot-Task). Alle übrigen Anhänge der Netzanmeldung sind optional: fehlen sie, nur Warnung im Log (`Optionaler Anhang fehlt`). Eine gesetzte Liste **ersetzt** den Default komplett, z. B. `"RequiredAttachments": ["EvuVollmacht", "Schaltplan", "Lageplan"]` bzw. ENV `Netzbetreiber__NetzeDuisburg__RequiredAttachments__0=EvuVollmacht` |

Die Formularvorlagen (E.1, E.2, E.3, E.8, Zählerantrag, Mantelbogen) sind im Duisburg-Adapter eingebettet und nicht konfigurierbar; Feld-Mapping in [konzept/netze-duisburg-adapter.md](konzept/netze-duisburg-adapter.md).

**PDFsharp-Version:** bewusst **6.1.1** (MIT), Entscheidung Martin 06.11.2026. 6.5.0 wirft beim Öffnen „The loaded license is not valid“. Vor einem Update das Lizenzmodell ab 6.5 klären. Eine Lizenz-Einstellung gibt es nicht.

### MaStR (`Mastr`)

| Schlüssel | Wo | Default | Wirkung |
|---|---|---|---|
| `Mastr__PortalUrl` | ENV / APP | `https://test.marktstammdatenregister.de/` | **Testsystem.** Produktiv `https://www.marktstammdatenregister.de/` erst zum Go-live und nur per Umgebungsvariable |
| `Mastr__Headless` | APP | `true` (Development: `false`) | Playwright-Browser unsichtbar; lokal zum Zuschauen `false` |

### Watchdog (`Watchdog`)

Täglicher Hangfire-Job `process-watchdog`: Tasks für überfällige Wartezustände, Neueinplanung hängengebliebener Vorgänge. Defaults in `ProcessWatchdogOptions`, Konfiguration optional.

| Schlüssel | Default | Wirkung | Start |
|---|---|---|---|
| `Watchdog__Schedule` | `0 7 * * 1-5` | Cron (UTC, 5 oder 6 Felder) | ✗ bei ungültigem Cron |
| `Watchdog__StalledAfter` | `01:00:00` | so lange in einem aktiven Zustand → Vorgang wird neu eingeplant | ✗ wenn ≤ 0 |
| `Watchdog__MaxWait__<Zustand>` | siehe unten | Frist je Wartezustand, danach HubSpot-Task. Format `d.hh:mm:ss`, z. B. `Watchdog__MaxWait__RueckfrageOpen=5.00:00:00` | ✗ wenn ≤ 0 |

Default-Fristen: `NetzanmeldungSubmitted` 30 d · `RueckfrageOpen` 5 d · `*AwaitingReview` (alle vier Stufen) 2 d · `EinspeisezusageReceived` 180 d · `MastrReady` 7 d (MaStR-Login fehlt, E.8 wartet) · `ZaehlerwechselRequested` 42 d · `Blocked` 1 d.

### Logging (`Serilog`)

| Schlüssel | Default | Wirkung |
|---|---|---|
| `Serilog__MinimumLevel__Default` | `Information` | globales Log-Level |
| `Serilog__MinimumLevel__Override__<Namespace>` | `Warning` für `Microsoft.AspNetCore`, `Microsoft.EntityFrameworkCore`, `System.Net.Http.HttpClient`, `Hangfire` | Level je Namespace, z. B. zum Debuggen `Serilog__MinimumLevel__Override__Hangfire=Information` |

Ausgabe immer als kompaktes JSON auf die Konsole; personenbezogene Daten werden maskiert (unabhängig vom Level).

### Vorgesehen, noch nicht verwendet

Stehen bereits auskommentiert in der `.env.example` und werden mit den jeweiligen Adaptern aktiv:

| Schlüssel | Zweck |
|---|---|
| `Graph__Mailbox` | Postfach `anschlussplanung@` (Graph-Mail; nutzt `Graph__TenantId/ClientId/ClientSecret`, siehe oben) |
| `OpenAI__ApiKey` (weitere Einsätze) | Mails klassifizieren, Antwortentwürfe; Datenblätter lesen ist umgesetzt (siehe oben) |
| `Alerts__Recipient` | Empfänger der Alarm-Mails bei technischen Fehlern |

## 4. HubSpot-Trigger-Regeln (`HubSpot:TriggerRules`)

In `instance.json`. Jede Regel übersetzt eine Property-Änderung am HubSpot-Deal (Objekttyp `HubSpot:ObjectTypeId`) in ein Prozessereignis (Ablauf: [docs/konzept/prozesssteuerung.md](konzept/prozesssteuerung.md)).

| Feld | Bedeutung |
|---|---|
| `Kind` | `Start`, `ReviewApproved`, `EinspeisezusageReceived`, `RueckfrageReceived`, `RueckfrageResolved`, `InbetriebnahmeReported`, `ZaehlerwechselCompleted`, `MastrCredentialsProvided`, `Cancelled` |
| `PropertyName` | interner HubSpot-Name. Leer = Regel inaktiv (Warnung beim Start) |
| `Values` | auslösende Werte, Groß-/Kleinschreibung egal, konfigurierte Werte werden getrimmt (leere zählen nicht; **nur** leere Werte = Startfehler „Values enthält nur leere Werte“). Leer = jeder nicht-leere Wert. `Start` und `Cancelled` **brauchen** Werte (Stage-IDs), sonst inaktiv. **Mehrfachauswahl** (HubSpot-Wert `a;b;c`, z. B. Mehrfach-Checkbox): die Regel löst aus, wenn der ganze Wert oder einer der Teilwerte (getrimmt) einem der `Values` entspricht. Aufgeteilt wird an jedem „;“, auch bei Einzelwert-Properties (z. B. Text mit „;“ – dann genügt ein Teilwert); Werte ohne „;“ verhalten sich wie bisher. HubSpot meldet jede Änderung der Auswahl, also löst die Regel erneut aus, solange die Option gesetzt bleibt und eine andere Option wechselt – für `MastrCredentialsProvided` harmlos (nur ein neuer Lauf) |
| `Submission` | Pflicht bei `ReviewApproved`: `Netzanmeldung`, `Inbetriebnahme`, `Zaehlerwechsel`, `Mastr` |
| `Resolution` | Pflicht bei `RueckfrageResolved`: `AnsweredDirectly` oder `Resubmit` |
| `IsDate` | Wert ist ein Datum (Epoch-Millisekunden oder `yyyy-MM-dd`) und wird als Ereignisdatum übernommen; ungültige Werte werden ignoriert |

Startprüfung: mindestens eine `Start`-Regel mit `PropertyName`; `ReviewApproved` ohne `Submission` bzw. `RueckfrageResolved` ohne `Resolution` → Host startet nicht. Ebenso, wenn `Values` nur leere Werte enthält, und wenn eine aktive Regel auf einen Wert bzw. eine Property reagiert, die der Autopilot selbst schreibt (Echo-Regel, siehe `HubSpot:StatusProperties` unter [HubSpot](#hubspot-hubspot)). Unvollständige Regeln erscheinen als Warnung im Start-Log, ebenso eine Stage-Regel, die nicht zum Objekttyp passt (`dealstage` ohne Deal, `hs_pipeline_stage` am Deal).

Was für reinsolar einzutragen ist:

| Regel | Was eintragen |
|---|---|
| `Start` | `PropertyName` `dealstage`, Stage-ID der Start-Stage der Deal-Pipeline. reinsolar: „Termine an Kunde gesendet“ = `1439058114` (Pipeline „Umsetzungs-Pipeline“ `110365658`); die Vollmacht wird weiter über den PDF-Anhang geprüft. Fehlen beim Start noch Daten (typisch: die Vollmacht ist noch nicht als PDF am Deal, Kontaktdaten unvollständig), entsteht eine HubSpot-Aufgabe „Daten unvollständig“ und der Vorgang bleibt in `Created`. Ein neuer PDF-Anhang oder eine Änderung am Kontakt löst keinen Webhook aus: Weiter geht es mit dem täglichen Watchdog (hängengeblieben > 1 h), sofort per `POST /admin/processes/{id}/run` oder mit einem erneuten Stage-Wechsel. |
| `ReviewApproved` (je Stufe) | je Stufe eine eigene Checkbox- oder (empfohlen) Zeitstempel-Property |
| `EinspeisezusageReceived`, `InbetriebnahmeReported`, `ZaehlerwechselCompleted` | jeweilige Datums-Property |
| `RueckfrageReceived` | Checkbox „Rückfrage eingegangen“ |
| `RueckfrageResolved` | Auswahl-Property mit zwei Optionen; interne Optionswerte (`direkt_beantwortet`, `neu_einreichen`) |
| `MastrCredentialsProvided` | reinsolar (**vor Go-live prüfen**): Die HubSpot-App braucht das Webhook-Abo `deal.propertyChange` für die Property `checklist`, sonst löst die Regel nie aus. `Values` muss der **interne Optionswert** sein, nicht das Label – „MStR registriert“ über `GET /admin/hubspot/structure` bestätigen. Der Login steht am Kontakt, eine Kontaktänderung löst keinen Deal-Webhook aus. Deshalb die Mehrfach-Checkbox `checklist` am Deal mit `Values` = `["MStR registriert"]` (Label „MStR Zugangsdaten erhalten“). Die Option muss jemand setzen, wenn der Login am Kontakt eingetragen ist; ohne den Haken greift auch der Watchdog nicht (ein wartender Vorgang gilt nicht als hängengeblieben). Andere Instanzen: z. B. die MaStR-Benutzername-Property am Deal |
| `Cancelled` | `PropertyName` `dealstage`, Stage-ID „storniert“ der Deal-Pipeline. **reinsolar: keine Storno-Stage, Regel entfernt** (Entscheidung Martin 08.12.); Abbruch nur manuell über den Admin-Endpunkt. Der Code bleibt für andere Instanzen |

**Achtung:** HubSpot schickt einen Webhook nur, wenn sich ein Wert *ändert*, und wir setzen keine Property zurück. Eine noch gesetzte Checkbox muss erst geleert und dann neu gesetzt werden. Datum-/Zeitstempel-Properties mit leeren `Values` vermeiden das.

## 5. HubSpot-Property-Zuordnung (`HubSpot:Properties`)

In `instance.json`: fachlicher Schlüssel → interner HubSpot-Property-Name des Kundenportals (am Objekt `HubSpot:ObjectTypeId`, für reinsolar der Deal). Wird beim Aufbau der NAB-Datenkarte gelesen bzw. (nach Freigabe der Schreibrechte) geschrieben. Leerer Name = Feld wird nicht abgefragt bzw. nicht geschrieben. Stand 06.11.2026: Lesen und Schreiben sind umgesetzt (`HubSpotCrmProjectSource`, `HubSpotServices.cs`); geschrieben wird nur mit `HubSpot__WriteEnabled=true`.

| Schlüssel | Richtung | Inhalt |
|---|---|---|
| `KundeAnrede`, `KundeVorname`, `KundeNachname`, `KundeEmail`, `KundeTelefon`, `KundeIban` | lesen (Objekt, Kontakt oder verknüpfter Deal) | Kunde; ist zugleich Anlagenbetreiber, solange die Betreiber-Felder leer sind. IBAN ohne Leerzeichen übernommen |
| `KundeSteuernummer`, `KundeGeburtsdatum` | lesen (Objekt, Kontakt oder verknüpfter Deal) | Steuernummer (Text) und Geburtsdatum (HubSpot-Datum, `yyyy-MM-dd` oder Epoch-ms; ungültig = Feld bleibt leer, nur Warnung im Log mit dem Schlüssel, keine Lücke) des Kunden. Landen in `Person.Steuernummer` bzw. `Person.Geburtsdatum` der Datenkarte (beide `[PersonalData]`, im Log maskiert); werden vorerst nur durchgereicht, die MaStR-Klickstrecke nutzt sie später. Beide stehen in der Prozess-DB, aber nicht in der in HubSpot abgelegten JSON-Datei der Datenkarte. Beim abweichenden Betreiber bleiben sie die des Kunden (wie die IBAN) |
| `KundeStrasse`, `KundeHausnummer`, `KundePlz`, `KundeOrt` oder `KundeAdresse` | lesen (Projekt, verknüpfter Deal oder Kontakt) | Kundenadresse; wird Anlagenadresse, solange die Anlage-Felder leer sind |
| `BetreiberVorname`, `BetreiberNachname` | lesen | abweichender Anlagenbetreiber. Ist eines gesetzt, gilt der Betreiber als abweichend (beide Pflicht); E-Mail, Telefon und IBAN bleiben die des Kunden, Anrede entfällt. Die Betreiberadresse (`NabDataCard.Betreiberadresse`) ist immer die Kundenadresse (keine eigenen Betreiber-Adressfelder, Entscheidung 06.11.); fehlt sie bei abweichendem Anlagenort, gilt die Anlagenadresse (kein Pflichtfeld) |
| `AnlageStrasse`, `AnlageHausnummer`, `AnlagePlz`, `AnlageOrt` oder `AnlageAdresse` | lesen | abweichender Anlagenort |
| `ReonicProjectId` | lesen, schreiben | Verknüpfung zum Reonic-Projekt. Nach der Unterschrift setzt die Auftragsübernahme die Reonic-Projekt-ID am Deal, **nur wenn sie dort leer ist** (ein abweichender Wert bleibt, Warnung). Am Deal steht der Schlüssel in `HubSpot:Properties`, wenn `ObjectTypeId` der Deal ist, sonst in `HubSpot:DealProperties` |
| `ReonicAngebotExtern`, `ReonicAngebotIntern` | schreiben | Angebotslinks bei „Detailplanung fertig“ (`Reonic:DetailplanungFertigColumnId`) am Deal: Web-Ansicht für den Kunden (`Reonic:OfferWebUrlTemplate`) bzw. interner Reonic-Link. Nur vorhandene Links und nur geänderte Werte; immer am Deal `0-3`. 400/404/409/422 → einmal Alarm je Deal (`alert:offer-links-patch:<dealId>`). reinsolar: Namen folgen |
| `Einspeiseart` | lesen | Auswahlwert, übersetzt über `HubSpot:EinspeiseartValues`; leer = Teileinspeisung |
| `NhSicherungAmpere` | lesen | NH-Sicherung in A (ganze Zahl, „63“ oder „63 A“); leer = 63 A |
| `BestandsanlageVorhanden` | lesen | Bestandsanlage ja/nein (`true`/`false`, auch `ja`/`nein`); nur Gegenprüfung zu Reonic |
| `TerminElektroinstallation`, `TerminDachmontage` | lesen | Datum oder Datum-Uhrzeit; Installationstermin = der spätere von beiden |
| `ErrichterFirma`, `ErrichterOrt`, `ErrichterEintragungsnummer`, `ErrichterNetzbetreiber` | lesen | abweichender Elektro-Errichter je Deal; gilt, wenn `ErrichterFirma` gesetzt ist (dann `ErrichterOrt` Pflicht), sonst Sektion `Errichter` |
| `EvuVollmacht` | – | derzeit nicht gelesen: die Vollmacht wird über die PDF-Anhänge am Deal gefunden (`HubSpot:VollmachtFileNamePattern`) |
| `MastrBenutzername`, `MastrPasswort` | lesen (Projekt, verknüpfter Deal oder Kontakt) | MaStR-Login des Kunden (nur in Review/Live gelesen). Steht der Schlüssel in `HubSpot:ContactProperties` (reinsolar: `mstr__benutzername`, `mstr___passwort`), wird er vom verknüpften Kontakt gelesen – genau einer, sonst kein Login mit Warnung (Anzahl). Fehlt eines → kein Login, Aufgabe „MaStR-Login fehlt“; ist der verknüpfte Deal bzw. Kontakt nicht eindeutig (keiner oder mehrere), nennt die Aufgabe den Grund („MaStR-Login nicht lesbar: kein verknüpfter Deal am Vorgang“ bzw. „mehrere verknüpfte Deals …“). Laut Termin 5 steht der Login künftig am Projekt. Das Passwort wird **nicht** gelöscht (Abweichung vom Beschluss 26.10., von Michael am 09.12. bestätigt) |
| `Status`, `Netzbetreiber`, `Fehlertext` | schreiben | nach jedem Zustandswechsel: Zustandsname (`ProcessState`, z. B. `NetzanmeldungSubmitted`), Netzbetreiber-Code (nur wenn ermittelt), Blockadegrund (nur bei `Blocked`, sonst geleert; ohne personenbezogene Daten). Zusätzlich je Karte eine Auswahl-Property mit Optionswerten über `HubSpot:StatusProperties` (eigener Schlüssel, nicht hier) |
| `MastrNummerAnlage`, `MastrNummerSpeicher` | schreiben | MaStR-Nummern nach Registrierung (nur wenn vorhanden; ein leerer Stand überschreibt keinen Wert am Deal) |
| `AuftragUnterschriftsdatum` | schreiben | Auftragsübernahme: Unterschriftsdatum aus Reonic, Kalendertag in `HubSpot:TimeZone` als `yyyy-MM-dd` (Datums-Property) |
| `AuftragKwp`, `AuftragWrLeistungKw` | schreiben | Summe Modulleistung in kWp bzw. AC-Nennleistung der Wechselrichter in kW (Zahl, Punkt als Dezimaltrenner) |
| `AuftragModule`, `AuftragWechselrichter` | schreiben | Text, z. B. „40 × Hersteller Modell (450 Wp)“, mehrere mit „; “ |
| `AuftragSpeicherVorhanden`, `AuftragWallboxVorhanden` | schreiben | `true`/`false` (Checkbox), immer geschrieben |
| `AuftragSpeicher`, `AuftragSpeicherKwh` | schreiben | Speicher als Text und Nennkapazität in kWh (nur wenn vorhanden) |
| `AuftragWallbox`, `AuftragWallboxKw` | schreiben | Wallbox als Text und Ladeleistung je Stück in kW (nur wenn vorhanden) |
| `NabDatenkarte` | schreiben | Auftragsübernahme: lesbare NAB-Karte (Textblock, Abschnitte mit „Feld: Wert“, ohne Markdown; Inhalt: [reonic-hubspot-auftrag.md](konzept/reonic-hubspot-auftrag.md#nab-karte-nab__-felder)). reinsolar: `nab__datenkarte` |
| `NabStatus` | schreiben | Optionswert aus `HubSpot:NabStatusValues` (`Complete`/`Incomplete`). reinsolar: `nab__status` |
| `NabFehlendeDaten` | schreiben | Lücken der Planungsdaten, je Zeile „- …“; leer, wenn vollständig. reinsolar: `nab__fehlende_daten` |
| `NabZuletztAktualisiert` | schreiben | Erzeugungszeitpunkt als Epoch-ms (Datum-Uhrzeit-Property). reinsolar: `nab__zuletzt_aktualisiert` |

Die `Auftrag*`-Properties schreibt die Auftragsübernahme Reonic → HubSpot ([reonic-hubspot-auftrag.md](konzept/reonic-hubspot-auftrag.md)) immer am **Deal** (`0-3`, ID aus `integrations.hubspotDealId`), unabhängig von `HubSpot:ObjectTypeId`. Texte und Zahlen nur, wenn vorhanden; ein fehlender Wert überschreibt nichts. Michael legt die Properties an (Typen Datum, Zahl, Text, Checkbox); bis dahin leer = nicht geschrieben.

Die `Nab*`-Properties schreibt dieselbe Auftragsübernahme mit einem `PATCH` am Deal, **einmal je Deal und Signatur** (Ledger `nabcard:<dealId>:<signatur>`): eine wiederholte Übernahme überschreibt keine Handkorrekturen, eine neue Unterschrift schon. Nicht zugeordnete Keys werden ausgelassen, ohne Zuordnung wird nichts geschrieben. Ist `NabStatus` zugeordnet, sind `HubSpot:NabStatusValues:Complete` und `:Incomplete` Pflicht (Startabbruch). Ein dauerhaft abgelehnter `PATCH` (400, 404, 409, 422) löst einmal je Signatur einen Alarm aus (`alert:nabcard-patch:<signatur>`) mit dem Nachhol-Weg `POST /admin/reonic/projects/<reonicProjektId>/order-sync?signatureRequestId=<signatur>`; 401/403/429/5xx sind technisch (Retry, danach Job-Alarm). Die Startprüfung verlangt außerdem, dass `Complete` und `Incomplete` verschieden sind (getrimmt, ohne Groß-/Kleinschreibung).

**Mehrere Kontakte (`HubSpot:ContactAssociationLabel`):** Ist ein Label konfiguriert und sind mehrere Kontakte verknüpft, gilt der eine Kontakt, dessen Verknüpfungslabel (`associationTypes[].label` der v4-Antwort, ohne Groß-/Kleinschreibung) passt; keiner oder mehrere mit dem Label → fachliches Problem (Aufgabe). Bei genau einem Kontakt wird dieser genommen, mit oder ohne Label.

**Verknüpfter Deal (`HubSpot:DealProperties`):** Ist das Arbeitsobjekt kein Deal (z. B. Projekt), stehen Schlüssel wie `ReonicProjectId` weiter am Deal. Sie werden in `HubSpot:DealProperties` zugeordnet und über die Verknüpfung Objekt → Deal gelesen (genau ein Deal, sonst Aufgabe). Die Auftragsübernahme (`Auftrag*`, `Nab*`) bleibt unabhängig davon am Deal `0-3`.

**Kontakt als Quelle der Kunde*-Schlüssel und des MaStR-Logins:** Die elf `Kunde*`-Schlüssel sowie `MastrBenutzername` und `MastrPasswort` stehen entweder in `HubSpot:Properties` (am Deal) oder in `HubSpot:ContactProperties` (am verknüpften Kontakt), nie in beiden (Startabbruch). reinsolar führt die Kundendaten am Kontakt (HubSpot-Standardnamen `salutation`, `firstname`, `lastname`, `email`, `phone`, `address`, `zip`, `city`; am 09.12. geprüft: alle vorhanden, Telefon in `phone` statt `mobilephone`; ältere Kontakte haben PLZ/Ort teils nur in `address`, dann Aufgabe „Kundenadresse unvollständig“). Genau ein Kontakt am Deal wird gelesen; kein Kontakt, mehrere Kontakte oder ein nicht gefundener Kontakt sind fachliche Probleme (HubSpot-Aufgabe), 401/403/5xx technische Fehler. Fallbacks und Adressregeln sind unverändert, die Anlagenadresse fällt ohne `Anlage*`-Werte auf die Kundenadresse vom Kontakt zurück. Eine Änderung am Kontakt löst keinen Webhook aus; die Daten werden beim nächsten Lauf neu gelesen (Watchdog täglich bzw. `POST /admin/processes/{id}/run`, siehe Abschnitt 4, Regel `Start`). Der MaStR-Login vom Kontakt folgt derselben Kontaktregel (gemeinsame Klasse `HubSpotContactReader`); kein oder mehrere Kontakte → kein Login, der Vorgang wartet mit der Aufgabe „MaStR-Login fehlt“. Weiter geht es über die Regel `MastrCredentialsProvided` (Abschnitt 4).

**Adressen:** Sind getrennte Felder (Straße, Hausnummer, PLZ, Ort) gesetzt, werden sie verwendet – alle vier Pflicht, PLZ fünfstellig; eine Hausnummer im Straßenfeld („Musterstr. 12a“) wird abgetrennt, wenn das Hausnummernfeld leer ist; sind beide gesetzt → fachliches Problem. Sonst wird die einzeilige Adresse zerlegt: „Straße Nr, PLZ Ort“, auch ohne Komma, mit Zeilenumbruch, `D-` vor der PLZ oder einem Land am Ende („Deutschland“, „Germany“, „DE“, auch ohne Komma). Nicht zerlegbar → fachliches Problem.

Neue fachliche Felder: Schlüssel hier, in `HubSpotPropertyKeys` und in `instance.json` ergänzen, nie einen HubSpot-Namen im Code verdrahten.
