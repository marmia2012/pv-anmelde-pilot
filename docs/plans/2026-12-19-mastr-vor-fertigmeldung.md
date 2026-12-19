# Plan: MaStR direkt nach der Inbetriebnahme, vor dem E.8

## Ziel
Die MaStR-Registrierung läuft direkt nach der Inbetriebnahme und **vor** dem E.8 bzw. der Fertigmeldung. So liegen die MaStR-Nummern vor, wenn die Fertigmeldung an den Netzbetreiber geht. Der Zählerwechsel ist danach der letzte Schritt.

## Festgelegt (Martin, 19.12.)
- **Reihenfolge:** Inbetriebnahmedatum erreicht → MaStR → E.8/Fertigmeldung → Zählerwechsel → fertig.
- **Fehlt der MaStR-Login**, wartet das E.8. Es gibt die Aufgabe „MaStR-Login fehlt“, der Watchdog mahnt nach 7 Tagen. Ein E.8 ohne MaStR gibt es nicht.
- **Keine Datenmigration:** Es gibt noch keine Vorgänge in den betroffenen Zuständen.
- **Nicht in diesem Feature:**
  - die MaStR-Nummern bzw. die Registrierungsbestätigung im E.8 oder in der Fertigmeldung einsetzen. Das kommt mit der Fertigmeldung im Portal, die ein eigenes Feature ist.
  - die MaStR-Klickstrecke, für die die codegen-Aufnahme noch aussteht.
  - das Konzept „Änderungen vor der Fertigmeldung“.

## Bezug zu Beschlüssen
- Termin 4 (09.11.): MaStR direkt nach der Inbetriebnahme; die Registrierungsbestätigung geht mit der Fertigmeldung, Voraussetzung ist das Inbetriebnahmedatum.
- `docs/konzept/prozesssteuerung.md`: Der offene Punkt „Reihenfolge Zählerwechsel ↔ MaStR“ ist damit erledigt.
- `docs/context/04-dataflow-feldmapping.md`: Das Ablaufdiagramm zeigt noch E.8 → Zählerwechsel → MaStR und wird angepasst.

## Neuer Ablauf

```
EinspeisezusageReceived ─(Inbetriebnahmedatum erreicht)─► MastrReady
MaStR:          [MastrReady] ─► MastrPrepared ─► MastrAwaitingReview ─► MastrRegistered
Inbetriebnahme: [MastrRegistered] ─► InbetriebnahmePrepared ─► InbetriebnahmeAwaitingReview ─► InbetriebnahmeSubmitted
Zählerwechsel:  [InbetriebnahmeSubmitted] ─► … ─► ZaehlerwechselRequested ─(Fakt Datum)─► ZaehlerwechselCompleted ─► Completed
```

| Stufe | Ready | Prepared | AwaitingReview | Submitted |
|---|---|---|---|---|
| MaStR | **MastrReady** (neu) | MastrPrepared | MastrAwaitingReview | MastrRegistered |
| Inbetriebnahme (E.8) | **MastrRegistered** | InbetriebnahmePrepared | InbetriebnahmeAwaitingReview | InbetriebnahmeSubmitted |
| Zählerwechsel | InbetriebnahmeSubmitted | unverändert | | ZaehlerwechselRequested |

`InbetriebnahmeReady` entfällt. Der Wert ist nur als Text gespeichert, Bestandsdaten gibt es nicht. `MastrReady` kommt neu dazu und wartet auf den Kundenlogin, wie bisher `ZaehlerwechselCompleted`.

## Schritte

### 1. Zustände und Übergänge (heikel: Zustandsmaschine)
- `ProcessState`:
  - `MastrReady` neu, mit Doku-Kommentar „Inbetriebnahme erfolgt; wartet ggf. auf den Kundenlogin“.
  - `InbetriebnahmeReady` entfernen.
  - Kommentare an `ZaehlerwechselRequested` und `ZaehlerwechselCompleted` anpassen.
- `ProcessStates.IsActive`:
  - `InbetriebnahmeReady` raus.
  - `ZaehlerwechselCompleted` rein, weil er sofort nach `Completed` weiterläuft.
  - `MastrRegistered` bleibt drin, weil er jetzt der Ready-Zustand des E.8 ist.
  - `MastrReady` kommt **nicht** hinein, weil er auf ein Ereignis wartet.
- `SubmissionStages`: Ready-Zustände wie in der Tabelle. Die Reihenfolge in `All` ist Netzanmeldung, Mastr, Inbetriebnahme, Zaehlerwechsel. Vorher prüfen, ob irgendwo die Reihenfolge von `All` ausgewertet wird.
- `ProcessTransitions`:
  - `EinspeisezusageReceived → MastrReady`
  - `ZaehlerwechselCompleted → Completed`
  - `MastrRegistered → Completed` entfernen.
  - Die Stufen-Kanten ergeben sich aus `SubmissionStages`.

### 2. Schritte (heikel: Zustandsmaschine)
- `AwaitInbetriebnahmeStep`: geht nach `MastrReady` statt `InbetriebnahmeReady`. Die Datumslogik bleibt unverändert.
- `CompleteStep`: verarbeitet `ZaehlerwechselCompleted` statt `MastrRegistered`.
- `AwaitZaehlerwechselStep`: unverändert.
- `MastrRegistrationStep`: Die Logik bleibt, nur Aufgabentexte und Kommentare werden angepasst. Neu: „E.8/Fertigmeldung wartet auf die Registrierung“, die Frist von 1 Monat nach Inbetriebnahme bleibt.
- Die Engine wählt den Schritt über `CanHandle`. Prüfen, dass `MastrRegistered` jetzt vom Inbetriebnahme-Schritt (`NetzbetreiberSubmissionStep`, Stufe Inbetriebnahme) behandelt wird und von keinem anderen.
- Netze Duisburg: Der Zählerantrag geht weiter mit dem E.8 raus, also direkt `InbetriebnahmeSubmitted → ZaehlerwechselRequested`. Unverändert, nur prüfen.

### 3. Watchdog
- Frist 7 Tage von `ZaehlerwechselCompleted` auf `MastrReady` umziehen, Hinweistext: „MaStR-Registrierung steht aus (meist fehlt der Kundenlogin); E.8/Fertigmeldung wartet. Frist: 1 Monat nach Inbetriebnahme.“
- Erkennen hängengebliebener Vorgänge: Das folgt automatisch aus `IsActive`.
- Neueinplanung, wenn das Inbetriebnahmedatum erreicht ist: unverändert, weil sie an `EinspeisezusageReceived` hängt.

### 4. Konfiguration und Doku
- `instance.json`: Kommentare der StatusProperties anpassen. Für die MaStR-Karte bedeutet `MastrReady` „angefordert“; `ZaehlerwechselCompleted` und `Completed` bedeuten „erfolgt“. Die Werte sind noch leer, also ändern sich nur die Kommentare.
- `docs/konfiguration.md`: Default-Fristen (`MastrReady` 7 d statt `ZaehlerwechselCompleted`).
- `docs/konzept/prozesssteuerung.md`: Zustandsdiagramm, Tabelle der Stufen, Abschnitt MaStR-Login, Watchdog-Tabelle; den offenen Punkt „Reihenfolge“ als erledigt markieren.
- `docs/context/04-dataflow-feldmapping.md`: Ablaufzeile.
- `docs/context/05-status-offene-fragen.md`: Die offene Frage ist umgesetzt.
- Die Validierung der StatusProperties prüft Zustandsnamen. Damit fällt ein konfiguriertes `InbetriebnahmeReady` beim Start auf. Gewollt, nur prüfen.

## Tests
Die bestehenden Tests in `ProcessStepTests`, `ProcessEngineTests`, `ProcessEndToEndTests`, `ProcessWatchdogTests`, `AnmeldeProcessTests`, `HubSpotStatusPropertiesTests` und `HubSpotTriggerRuleTests` werden auf den neuen Ablauf umgestellt. Neu oder ausdrücklich abgesichert wird:
- Ist das Inbetriebnahmedatum erreicht, geht der Vorgang nach `MastrReady`; vor dem Datum wartet er.
- Ohne Login (Review/Live) bleibt er in `MastrReady`, es entsteht die Aufgabe und **kein** E.8-Versand.
- Nach `MastrRegistered` wird das E.8 erzeugt bzw. versendet. Mit Review folgt eine eigene Freigabe je Stufe.
- Nach dem Zählerwechsel geht der Vorgang nach `Completed`; `MastrRegistered → Completed` ist nicht mehr erlaubt.
- End-to-End Live und mit `ContinueAfterDryRun`: Zusage → Inbetriebnahme → MaStR → E.8 (+ Zählerantrag bei Duisburg) → Zählerwechsel → Completed. Die Reihenfolge der Ledger-Einträge ist MaStR vor Inbetriebnahme.
- Watchdog: Frist-Task in `MastrReady` nach 7 Tagen; `ZaehlerwechselCompleted` gilt als hängengeblieben, falls er stehen bleibt.
- Storno aus `MastrReady` funktioniert.

## Annahmen und offene Punkte
- Kein anderer Code wertet die Reihenfolge der Stufen aus (wird in Schritt 1 geprüft).
- Das E.8 braucht heute keine MaStR-Daten. Die Übernahme der Nummern bzw. der Bestätigung in die Fertigmeldung kommt mit dem Feature „Fertigmeldung im Portal“.
- Die HubSpot-Karte MaStR zeigt „angefordert“ ab dem Erreichen des Inbetriebnahmedatums. Die Option nennt Michael, sobald die Struktur gelesen ist.
