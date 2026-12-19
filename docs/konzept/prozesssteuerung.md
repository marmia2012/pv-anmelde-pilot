# Prozesssteuerung: der komplette Ablauf eines Vorgangs

Stand 06.11.2026 (HubSpot-Deal statt -Projekt). Interne Doku. Beschreibt, wie der Kern einen Vorgang von der Vollmacht über die MaStR-Registrierung und das E.8 bis zum Zählerwechsel führt (Reihenfolge seit 19.12.: MaStR vor dem E.8).

## Grundprinzip: Ereignisse halten Fakten fest, Schritte entscheiden

- Ein **Vorgang** (`AnmeldeProcess`) gehört zu genau einem HubSpot-Deal (Objekttyp `HubSpot:ObjectTypeId`, Default `0-3`) und hat genau einen Zustand (`ProcessState`).
- **Ereignisse** von außen (HubSpot-Webhook, später Postfach, Admin-Endpunkt) ändern **nie direkt den Zustand**. Sie halten nur einen **Fakt** am Vorgang fest, zum Beispiel „Einspeisezusage am 12.11. erhalten“ oder „Inbetriebnahme am 20.01.“. Danach wird ein Lauf eingeplant.
- **Schritte** (`IProcessStep`) laufen im Hangfire-Job. Sie lesen Zustand und Fakten und entscheiden über den nächsten Zustand.

Dadurch ist die Reihenfolge der Ereignisse egal. Ein Ereignis, das zu früh kommt (z. B. Inbetriebnahmedatum vor der Zusage), geht nicht verloren, sondern wird genutzt, sobald der Vorgang dort ankommt.

Doppelte Ereignisse sind harmlos, mit Einschränkungen bei Freigabe und Rückfrage:
- **Daten-Fakten** (Zusage, Inbetriebnahme, Zählerwechsel, Storno) sind idempotent; ein späteres Ereignis korrigiert ein früheres.
- **Freigabe** gilt nur, wenn das Ereignis nicht älter ist als der Eintritt in den Freigabe-Zustand (`ProcessTrigger.OccurredAt`, bei HubSpot das `occurredAt` des Webhooks, beim Admin-Endpunkt „jetzt“). Ein verspätet oder erneut zugestelltes altes Freigabe-Ereignis gibt also keine neue Revision und keine fortgesetzte Stufe frei.
- **Rückfrage**: Ist schon eine offen, ändert ein weiteres Rückfrage-Ereignis nichts – auch eine bereits erfasste Erledigung bleibt bestehen. Ist sie geschlossen (`RueckfrageGeschlossenAm`), zählt ein Rückfrage-Ereignis nur, wenn es danach eingetreten ist; ein altes, erneut zugestelltes Ereignis öffnet sie nicht wieder. Ohne `OccurredAt` gilt ein Ereignis als aktuell.

## Zustände

```
Created ─► DataCardAggregated ─► NetzbetreiberResolved
   ▲
   │ Neueinreichung nach Rückfrage (Revision + 1)
   │
Netzanmeldung:  [NetzbetreiberResolved] ─► NetzanmeldungPrepared ─► NetzanmeldungAwaitingReview ─► NetzanmeldungSubmitted
                                                                                                   │        ▲
                                                                                                   ▼        │ direkt beantwortet
                                                                                             RueckfrageOpen ┘
                                                                                                   │
                                                                     NetzanmeldungSubmitted / RueckfrageOpen ─► EinspeisezusageReceived

MaStR:          EinspeisezusageReceived ─(Fakt Inbetriebnahmedatum, Datum erreicht)─► MastrReady
                [MastrReady] ─► MastrPrepared ─► MastrAwaitingReview ─► MastrRegistered
                (MastrReady wartet ggf. auf den Kundenlogin; das E.8 wartet mit)

Inbetriebnahme: [MastrRegistered] ─► InbetriebnahmePrepared ─► InbetriebnahmeAwaitingReview ─► InbetriebnahmeSubmitted

Zählerwechsel:  [InbetriebnahmeSubmitted] ─► ZaehlerwechselPrepared ─► ZaehlerwechselAwaitingReview ─► ZaehlerwechselRequested
                (Netze Duisburg: Zählerantrag geht mit dem E.8 raus → direkt InbetriebnahmeSubmitted ─► ZaehlerwechselRequested)
                ZaehlerwechselRequested ─(Fakt Zählerwechseldatum)─► ZaehlerwechselCompleted ─► Completed

Jederzeit:      ─► Blocked   (technischer Fehler nach allen Retries, unklarer Versand)
                ─► Cancelled (Deal storniert)
```

### Einreichungsstufen

Jede externe Einreichung durchläuft dieselben vier Zustände. Das beschreibt `SubmissionStages`:

| Stufe | Bereit (Ready) | Vorbereitet (DryRun endet hier) | Wartet auf Freigabe | Eingereicht |
|---|---|---|---|---|
| Netzanmeldung | NetzbetreiberResolved | NetzanmeldungPrepared | NetzanmeldungAwaitingReview | NetzanmeldungSubmitted |
| MaStR | MastrReady | MastrPrepared | MastrAwaitingReview | MastrRegistered |
| Inbetriebnahme (E.8) | MastrRegistered | InbetriebnahmePrepared | InbetriebnahmeAwaitingReview | InbetriebnahmeSubmitted |
| Zählerwechsel | InbetriebnahmeSubmitted | ZaehlerwechselPrepared | ZaehlerwechselAwaitingReview | ZaehlerwechselRequested |

Reihenfolge (Beschluss Termin 4, 09.11., umgesetzt 19.12.): Inbetriebnahmedatum erreicht → MaStR → E.8/Fertigmeldung → Zählerwechsel → fertig. Die MaStR-Registrierungsbestätigung geht mit der Fertigmeldung an den Netzbetreiber; ein E.8 ohne MaStR gibt es nicht. Die MaStR-Nummern bzw. die Bestätigung in E.8/Fertigmeldung einzusetzen, kommt mit dem Feature „Fertigmeldung im Portal“.

- Jede Einreichung läuft über `SubmissionGate`: Modus DryRun/Review/Live, Versand-Ledger und nie doppelt versenden.
- Braucht ein Netzbetreiber eine Einreichung nicht separat, springt die Stufe direkt von „Bereit“ auf „Eingereicht“. Das gibt `INetzbetreiberAdapter.Einreichungen` vor. Bei Netze Duisburg betrifft das den Zählerantrag, der mit dem E.8 rausgeht.
- Die Freigabe im Modus Review gilt **je Stufe**. Jede Stufe hat dafür eine eigene HubSpot-Property, damit eine stehengebliebene Freigabe der Netzanmeldung nicht auch das E.8 freigibt.
- **Freigabe-Property zurücksetzen:** Wir setzen die Property nach der Freigabe nicht zurück (der Adapter schreibt nur Aufgaben, Notizen, Dateien und die Status-Properties). HubSpot meldet eine Property nur bei einer Änderung. Steht die Checkbox einer Stufe noch von einer früheren Freigabe (z. B. vorige Revision nach Rückfrage, oder nach Block/Resume) auf „true“, muss ein Mensch sie **erst zurücksetzen und dann neu setzen**. Das steht auch im Freigabe-Task. Für die Rückfrage-Erledigung gilt dasselbe.
- **Empfehlung:** Freigabe und Rückfrage-Erledigung später als Datum-/Zeitstempel-Property statt Checkbox bzw. Auswahl abbilden (z. B. „Netzanmeldung freigegeben am“, „Rückfrage direkt beantwortet am“). Dann ist jedes Setzen eine Änderung und löst ohne Zurücksetzen aus. Die `TriggerRules` können das schon: `Values` leer = jeder nicht-leere Wert löst aus, Leeren der Property löst nichts aus. Bei der Erledigung braucht es dann je Erledigungsart eine eigene Property, weil `Resolution` an der Regel hängt.
- **Freigabe nach Block/Resume:** Eine Blockade lässt die Freigabe verfallen. Nach dem Fortsetzen in einen Freigabe-Zustand entsteht ein **neuer** Freigabe-Task (der Eintrittszeitpunkt steht im Task-Schlüssel), und ein Mensch muss erneut freigeben.
- **DryRun**: Der Vorgang bleibt in „Vorbereitet“ stehen. Wechselt die Instanz danach auf Review oder Live, plant der Watchdog vorbereitete Vorgänge neu ein und sie laufen weiter; im DryRun selbst nicht (ein erneuter Lauf dort wäre harmlos: kein Versand, keine erneute Ablage, Ledger-Eintrag bleibt; nur der Probelauf des Kanals läuft erneut, siehe nächster Punkt). Für Demos auf Staging lässt `Submission:ContinueAfterDryRun = true` ihn weiterlaufen, als wäre versendet worden. Die Folgeereignisse lassen sich dann über den Admin-Endpunkt simulieren. In Produktion bleibt der Schalter immer aus; in der Umgebung `Production` bricht der Start ab, wenn er gesetzt ist.
- **DryRun mit Probelauf im Kanal** (bewusste Abweichung vom ursprünglichen Beschluss „DryRun ohne externen Kontakt“, Entscheidung Martin 06.12.): Nach `RecordDryRunAsync` ruft das `SubmissionGate` `ISubmissionChannel.RehearseAsync` auf. Der Kanal läuft dabei so weit wie möglich, aber **ohne Absenden** – beim Portal Netze Duisburg: Login → Antrag anlegen → Seiten füllen → Upload → Entwurf speichern (falls das Portal das kann). Die Rückgabe (z. B. Entwurfsnummer, keine personenbezogenen Daten) wird nur geloggt. Fehler im Probelauf sind technische Fehler (Retry, danach blockiert); der Ledger-Eintrag bleibt `DryRun`. Es gibt **keinen Ledger-Abgleich** für Probeläufe: Ein wiederholter DryRun (Retry, erneuter Lauf, neue Revision) kann im Portal einen weiteren Entwurf anlegen – das ist so akzeptiert. Kanäle ohne Probelauf (Default-Implementierung, z. B. Mail, MaStR über `ExecuteAsync`) tun nichts. Review, Live und Doppelversandschutz sind unverändert; das Absenden ist im Portal-Kanal zusätzlich doppelt gesperrt (siehe [netze-duisburg-adapter.md](netze-duisburg-adapter.md)).
- **Unklarer Versand**: Bricht ein Versand ab, bleibt der Ledger-Eintrag auf `Sending`, der Vorgang wird blockiert und es entsteht ein Task. Ein Resume allein blockiert sofort wieder. Nach manueller Prüfung meldet ein Mensch das Ergebnis über `POST /admin/processes/{id}/submissions/{kind}/resolve`: `Sent` (angekommen → `Sent`, weiter ohne erneuten Versand) oder `NotSent` (→ `Failed`, wird erneut versendet). Das geht nur bei blockiertem Vorgang und unter dem Prozess-Lock (sonst 409): Liefe gerade ein Versand, würde `NotSent` ihn sonst doppelt auslösen. Danach wird der Vorgang fortgesetzt; bei `NotSent` im Modus Review erst nach einer neuen Freigabe. Ein tatsächlicher Versand geht im Ledger nie verloren: `MarkSent` setzt `Sent` bei einem Konkurrenzkonflikt ohne Versionsprüfung durch.

## Ereignisse (`ProcessTriggerKind`)

| Ereignis | Quelle heute | Quelle später | Fakt am Vorgang |
|---|---|---|---|
| Start | Deal-Stage (`dealstage`); reinsolar: „Termine an Kunde gesendet“ (`1439058114`) | | legt den Vorgang an; fehlen Daten (z. B. Vollmacht-PDF), Aufgabe und Warten in `Created` bis zum nächsten Lauf (Watchdog) |
| ReviewApproved (je Stufe) | HubSpot-Property je Stufe | | Freigabe der Stufe (nur wenn sie gerade auf Freigabe wartet) |
| EinspeisezusageReceived | HubSpot-Property (Datum) oder Admin | Postfach + KI-Klassifizierung | Datum, ggf. Vorgangsnummer des Netzbetreibers |
| RueckfrageReceived | HubSpot-Property oder Admin | Postfach + KI | Rückfrage offen seit |
| RueckfrageResolved | HubSpot-Property: „direkt beantwortet“ oder „neu einreichen“ | | Erledigungsart |
| InbetriebnahmeReported | HubSpot-Property Inbetriebnahmedatum | | Inbetriebnahmedatum |
| ZaehlerwechselCompleted | HubSpot-Property (Datum) oder Admin | Postfach | Zählerwechseldatum |
| MastrCredentialsProvided | HubSpot-Property am Deal (reinsolar: Mehrfach-Checkbox `checklist` enthält „MStR registriert“; Login selbst am Kontakt) | | keiner; nur ein neuer Lauf |
| Cancelled | Deal-Stage „storniert“ (`dealstage`); **reinsolar: keine Storno-Stage, Regel entfernt** (08.12.), Storno nur per Admin-Endpunkt | | Storno angefordert |

Welche Property welches Ereignis auslöst, ist pro Instanz konfiguriert (`HubSpot:TriggerRules`). Der Webhook nimmt Property-Änderungen am Deal an (`deal.propertyChange` bzw. `object.propertyChange` mit `objectTypeId` `0-3`); Ereignisse anderer Objekte werden ignoriert.

## Rückfrage

1. Fakt „Rückfrage“: der Vorgang geht nach `RueckfrageOpen`, und es entsteht ein HubSpot-Task.
2. Ein Mensch erledigt die Rückfrage:
   - **Direkt beantwortet** (per Mail oder Telefon): der Vorgang geht zurück nach `NetzanmeldungSubmitted` und wartet weiter auf die Zusage.
   - **Neu einreichen**: Revision + 1, der Vorgang geht nach `Created`. Die Datenkarte wird neu aggregiert, damit korrigierte Daten aus HubSpot/Reonic greifen. Die Neueinreichung hat einen eigenen Idempotenz-Schlüssel (`…:Netzanmeldung:r1`).
3. Kommt die Einspeisezusage, während die Rückfrage offen ist, gewinnt die Zusage.
4. Beim Schließen (direkt beantwortet, Neueinreichung oder Zusage) merkt sich der Vorgang den Zeitpunkt (`RueckfrageGeschlossenAm`). Eine neue Rückfrage zählt nur, wenn ihr Ereignis danach eingetreten ist. Für eine zweite Rückfrage über dieselbe HubSpot-Checkbox gilt: erst zurücksetzen, dann neu setzen.

## Inbetriebnahme (E.8)

MaStR-Registrierung und E.8 melden eine erfolgte Inbetriebnahme. Der Vorgang geht deshalb erst von `EinspeisezusageReceived` nach `MastrReady` weiter, wenn das Inbetriebnahmedatum bekannt **und erreicht** ist (Datum in deutscher Zeit, Europe/Berlin). Ein vorab gemeldetes Datum in der Zukunft wartet; der Watchdog plant den Vorgang an diesem Tag neu ein (bei werktäglichem Lauf ein Wochenend-Datum am folgenden Montag).

## Änderungen vor der Fertigmeldung (Konzept, Termin 5, noch nicht umgesetzt)

Zwischen Netzanmeldung und Fertigmeldung kann sich die Anlage ändern (andere Module, Speicher, Wechselrichter oder ein anderes Messkonzept). Gemeldet werden muss der tatsächlich gebaute Stand. Vorschlag:

1. Sobald das Inbetriebnahmedatum erreicht ist und **bevor die MaStR-Registrierung** läuft, geht der Vorgang (seit 19.12. kommt das MaStR vor dem E.8, und auch das MaStR muss den gebauten Stand enthalten) in einen Wartezustand „Prüfung vor Fertigmeldung“. Der Autopilot setzt den Status am Projekt und legt eine Aufgabe an, die das Gemeldete zusammenfasst: Module, Wechselrichter, Speicher, Messkonzept. Diese Werte stammen aus der Netzanmeldung.
2. Michael antwortet über eine Auswahl-Property am Projekt: „passt“ oder „geändert: Module | Speicher | WR | Messkonzept“ (Mehrfachauswahl). Die Property ist eine Trigger-Regel. Für sie gilt die Echo-Regel: Der Autopilot schreibt sie nie.
3. Bei „passt“ laufen MaStR und Fertigmeldung mit dem gemeldeten Stand weiter. Bei „geändert“ liest der Autopilot die geänderten Werte aus der Baustellendokumentation in Reonic, aggregiert die Datenkarte für MaStR und Fertigmeldung neu und vermerkt die Abweichungen in der Notiz.
4. Später optional: eine HubSpot-App-Karte mit Button statt der Auswahl-Property (Michaels Wunsch).

Offen: In welchem Feld der Baustellendokumentation stehen die Änderungen (Michael legt es an)? Braucht der Netzbetreiber bei geänderten Komponenten neben dem E.8 eine Änderungsmeldung?

## Storno

Fakt „Storno“. Beim nächsten Lauf geht der Vorgang nach `Cancelled`, auch aus `Blocked`. Wurde schon etwas beim Netzbetreiber eingereicht, entsteht ein Task „Antrag beim Netzbetreiber zurückziehen“. Das erledigt ein Mensch. Maßgeblich ist das Versand-Ledger: Einträge mit Status `Sent` oder `Sending` (unklar) zählen, DryRun-Einträge nicht.

## MaStR-Login

Der Kundenlogin wird nur in Review/Live gebraucht. Fehlt er, entsteht ein Task „MaStR-Login fehlt“ und der Vorgang wartet in `MastrReady`, bis `MastrCredentialsProvided` einen neuen Lauf auslöst. Das E.8 bzw. die Fertigmeldung wartet so lange mit; der Watchdog mahnt nach 7 Tagen. Im DryRun wird der Login weder gelesen noch verlangt, damit die Demo auf Staging durchläuft. Nach der Registrierung ruft der Schritt `IMastrCredentialStore.DeleteAsync` auf, auch im Wiederholungslauf. Der HubSpot-Adapter löscht das Passwort dabei **nicht** (bewusste Abweichung vom Beschluss 26.10., Bestätigung durch Michael am 09.11. offen; siehe [hubspot-adapter.md](hubspot-adapter.md)). Die MaStR-Nummern stehen im Ledger als `anlage=SEE…;speicher=SSE…` und werden daraus wiederhergestellt.

## Fristen und Selbstheilung (Watchdog)

Ein täglicher Hangfire-Job (`ProcessWatchdog`):
- **Überfällig:** Wartet ein Vorgang länger als die konfigurierte Frist in einem Zustand, entsteht ein HubSpot-Task. Der Task-Schlüssel enthält Zustand und Eintrittszeitpunkt: je Aufenthalt in einem Zustand ein Task; wer den Zustand später erneut erreicht (z. B. nach Resume), bekommt einen neuen.

  | Zustand | Frist (Default) | Grund |
  |---|---|---|
  | NetzanmeldungSubmitted | 30 Tage | Netzbetreiber muss bei ≤ 30 kW innerhalb eines Monats antworten |
  | RueckfrageOpen | 5 Tage | |
  | …AwaitingReview | 2 Tage | Freigabe vergessen |
  | EinspeisezusageReceived | 180 Tage | Inbetriebnahmedatum fehlt in HubSpot |
  | MastrReady | 7 Tage | MaStR-Login fehlt, E.8/Fertigmeldung wartet; Registrierungsfrist 1 Monat nach Inbetriebnahme |
  | ZaehlerwechselRequested | 42 Tage | |
  | Blocked | 1 Tag | Erinnerung zusätzlich zu Sofort-Task und Alarm-Mail beim Blockieren |

- **Hängengeblieben:** Steht ein Vorgang länger als eine Stunde in einem Zustand, den ein Schritt sofort weiterführen könnte (z. B. `Created`, `MastrRegistered`, `ZaehlerwechselCompleted`; nicht `MastrReady`, der wartet auf den Login), wird er erneut eingeplant. Das fängt verlorene Jobs ab. Dasselbe gilt für einen angeforderten, aber noch nicht umgesetzten Storno (auch aus `Blocked`). „Vorbereitet“ zählt dazu, aber nur außerhalb von DryRun (siehe Einreichungsstufen).
- **Inbetriebnahmedatum erreicht:** Vorgänge in `EinspeisezusageReceived`, deren Inbetriebnahmedatum heute oder früher ist, werden neu eingeplant.

## Blockade

Nach dem letzten fehlgeschlagenen Retry blockiert `ProcessFailureHandler` den Vorgang in einem frischen DI-Scope (der DbContext des gescheiterten Laufs kann unbrauchbar sein). Der Blockadegrund geht nach HubSpot und in die Alarm-Mail und enthält deshalb nur sichere Texte: Meldungen eigener Exceptions (`AutomationException`, `SubmissionConflictException`, `InvalidProcessTransitionException`), bei `HttpRequestException` nur unser Format „… HTTP {code}“ bzw. den Statuscode, bei Timeouts einen festen Text, sonst nur den Typnamen. Die volle Exception steht nur im technischen Log. Task-Schlüssel `blocked:…` enthält den Zeitpunkt der Blockade, eine erneute Blockade nach Resume erzeugt einen neuen Task.

Reihenfolge nach dem Speichern: **erst die Alarm-Mail**, dann Audit, Status und Task. Alles nach dem Speichern ist best effort: Fehler werden nur geloggt (Typ, Prozess-ID, Exception-Typ), der Vorgang bleibt blockiert. So geht die Mail auch raus, wenn HubSpot selbst die Ursache ist (Entscheidung Martin, 06.11.).

## HubSpot-Spiegel

Nach jedem Zustandswechsel und zusätzlich am Ende jedes Laufs (wenn der aktuelle Stand im Lauf noch nicht erfolgreich geschrieben wurde) schreibt `ICrmStatusSink` den Stand an den HubSpot-Deal, best effort: ein Fehler bricht den Lauf nicht ab, der nächste Lauf holt den Stand nach. Endzustände laufen nicht mehr. Inhalt: Status, Netzbetreiber, Blockadegrund, MaStR-Nummern. Dazu kommen Audit-Notizen (gefiltert nach `HubSpot:AuditLevel`), Aufgaben und abgelegte Dokumente (Antragsunterlagen, NAB-Datenkarte als JSON). Das ist die einzige UI. **Geschrieben wird nur mit `HubSpot__WriteEnabled=true` (Default `false`, bis Martin es freigibt); sonst nur Debug-Log.** Details, Audit-Stufen und Idempotenz: [hubspot-adapter.md](hubspot-adapter.md).

## Offene Punkte

- ~~**Reihenfolge Zählerwechsel ↔ MaStR.**~~ Erledigt: MaStR läuft direkt nach der Inbetriebnahme und vor dem E.8 (Beschluss Termin 4, 09.11.; umgesetzt 19.12., Plan `docs/plans/2026-12-19-mastr-vor-fertigmeldung.md`).
- **E.8 hängt an der MaStR-Klickstrecke.** Seit MaStR vor dem E.8 läuft, geht in Review/Live kein E.8 raus, solange `MastrPortalRegistrar` nicht umgesetzt ist (codegen-Aufnahme). Bis dahin endet der MaStR-Versand mit einer Exception: Der Ledger bleibt auf `Sending`, der Vorgang wird als „Versand unklar“ blockiert. Ausweg: Registrierung manuell im MaStR, dann `POST /admin/processes/{id}/submissions/Mastr/resolve` mit `Sent` und Referenz `anlage=SEE…;speicher=SSE…`; danach läuft das E.8 weiter.
- **Storno nach der MaStR-Registrierung:** Der Rückzugs-Task nennt nur Einreichungen beim Netzbetreiber, nicht den MaStR-Eintrag. Seit MaStR vor dem E.8 liegt, ist ein Storno nach der Registrierung realistischer. Mit Michael klären, ob dann ein Hinweis „MaStR-Eintrag prüfen“ nötig ist.
- **Woher kommen Einspeisezusage, Rückfrage und Zählerwechsel?** Bis das Postfach (Graph + KI) angebunden ist, über HubSpot-Properties, die Michael setzt, oder über den Admin-Endpunkt.
- **Vorgaben aus der Einspeisezusage für das E.8** (Blindleistungsverfahren, TF-Sperren) sind noch nicht modelliert.
- **Anlagen ≥ 25 kW**: weiterhin Task „nicht automatisiert“.
