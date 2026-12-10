# Übergabe: Stand nach der Umsetzung von Termin 5 (10.12.2026)

Einstieg für die nächste Session. Zuerst lesen, dann `docs/context/05-status-offene-fragen.md`.

## Wo der Code steht

Die Beschlüsse aus Termin 5 waren in drei gestapelten PRs umgesetzt. Am 10.12. wurde #11 (B) in `feature/reonic-order-flow` gemergt und #10 (C) in `feature/hubspot-project`. Offen ist nur noch **PR #9** (`feature/hubspot-project` → `main`). Er enthält A, B und C.

| PR | Branch | Inhalt | Stand |
|---|---|---|---|
| #9 | `feature/hubspot-project` → `main` | A: HubSpot-Projekt als Arbeitsobjekt, StatusProperties, Notizen „PV-Pilot“, NAB-Karte aus | offen, enthält jetzt alles |
| #10 | `feature/reonic-order-flow` | C: Angebotslinks, „Auftrag erhalten“ in Reonic und am Deal, Rückzug → Aufgabe, Schalter Artikel/PDF | in #9 gemergt |
| #11 | `feature/duisburg-reonic-zerez` | B: Checkliste v15, Schaltplan, ZEREZ-ID, Mantelbogen, Unterschrift, Screenshots; dazu Status-Doku und Konzept Paket 8 | in #10 gemergt |

- **Plan:** `docs/plans/2026-12-09-termin-5-umsetzung.md`. Er nennt alle Schritte, Abweichungen und Nachträge vom 10.12.
- **Tests:** Auf #9 laufen 2050 Tests grün. Der Inhalt ist identisch mit dem getesteten Stand von #11.
- **Qualitätssicherung:** Jedes Feature hatte ein Review (Opus) und zwei Runden Mutationsprüfung. Am Ende wird jede Mutation erkannt.
- **Konflikte:** Zwischen A, C und B sind sie aufgelöst. A, B und C liegen jetzt zusammen auf `feature/hubspot-project`.
- **Worktrees:** `C:\projects\pv-anmelde-pilot-wt-b` (B) und `C:\projects\pv-anmelde-pilot-wt-c` (C) gibt es noch. Sie werden nicht mehr gebraucht. Entfernen mit `git worktree remove`.
- **Hauptverzeichnis:** `c:\projects\pv-anmelde-pilot` steht auf `feature/hubspot-project`.

## Entscheidungen von Martin (09./10.12.), die nicht im Protokoll stehen

| Thema | Entscheidung |
|---|---|
| Schreibrechte | Der Autopilot darf in Reonic und HubSpot schreiben, vorerst nur an Testprojekten. Es gilt jeweils ein Schalter mit Default aus (`HubSpot__WriteEnabled`, `Reonic__WriteEnabled`). **Claude liest nur**, auch die Subagents. |
| Mehrere Kontakte | Genommen wird der Kontakt mit dem Zuordnungslabel (`HubSpot:ContactAssociationLabel`), sonst entsteht eine Aufgabe. |
| Schaltplan | Er wird direkt aus dem Platz „Schaltplan“ der Checkliste Baustellendokumentation geladen. Der PDF-Export mit Seitenschnitt bleibt nur als Rückfall für nicht einbettbare Bilder. |
| ZEREZ | Gelesen wird die ZEREZ-ID aus der Reonic-Komponente. Weitere Werte kommen aus dem öffentlichen Register per Playwright (Aufnahme per codegen durch Martin), dann aus dem Katalog, zuletzt per KI. |
| Unterschriftsbild | Es steht nur in Errichter-, Installateur- und Fachplanerfeldern: E.3, E.8, Zählerantrag und (Entscheidung 10.12.) im **Mantelbogen als Bevollmächtigter**. In E.1 und E.2 nicht, weil diese nur Felder für den Anschlussnehmer haben. |
| Screenshots | Nur lokal bzw. auf dem Volume, nie in HubSpot oder im Log. |
| Angebots-PDF, Artikel | Die Übernahme nach HubSpot entfällt (`Reonic:OrderTransfer:LineItems`/`SignedPdf` = false). |
| Echo-Regel | Der Autopilot schreibt nie einen Wert, der eine Trigger-Regel auf derselben Property auslöst. Werte wie „bestätigt“, „Rückfrage“ und „Zugangsdaten erhalten“ setzt nur Michael. |

## Nächste Schritte (Reihenfolge)

1. **PR #9 mergen** (Martin). Er enthält A, B und C.
2. **HubSpot:** Martin ergänzt die Scopes des Tokens für das Projekt-Objekt. Danach die Struktur nur lesend auslesen (`GET /admin/hubspot/structure` mit Projekt-Objekttyp). Damit `instance.json` füllen:
   - `ObjectTypeId`
   - Start-Stage
   - `StatusProperties` mit Optionswerten
   - `ContactAssociationLabel`
   - `DealProperties`
   - `TriggerRules`
   - `OrderReceivedDealStage`/`FromStages`
   - die Link-Properties `ReonicAngebotExtern`/`Intern`

   Danach die Umschalt-Checkliste in `docs/konfiguration.md` abarbeiten.
3. **Reonic-Testprojekt** (Martin legt es an und unterschreibt selbst). Daran nur lesend prüfen:
   - Wie heißt der Schaltplan-Platz in der Baustellendokumentation?
   - Lassen sich die Anhang-URLs ohne Key laden?
   - Vorlagen-ID der Baustellendokumentation → `Reonic:Schaltplan:ChecklistTemplateId`.
   - Spalten-IDs aus `GET /kanbanBoards` → `Reonic:DetailplanungFertigColumnId`, `Reonic:AuftragErhalten`.
   - URL-Muster der Web-Angebotsansicht → `Reonic:OfferWebUrlTemplate`.
   - ZEREZ-Feld → `Reonic:ZerezId:Field`/`Pattern`, sobald Michael es nennt.
4. **ZEREZ:** Martin zeichnet per Playwright-codegen eine Einheitenseite auf, z. B. `https://www.zerez.net/units/4aba9bac-7cfd-4626-4b99-08df3418cdb7`. Die Selektoren kommen nach `src/Sources/PvAutopilot.Sources.Zerez/ZerezSelectors.cs`. Bis dahin ist der Leser inaktiv.
5. **Portal Netze Duisburg:** Nachaufnahme von Optionstexten, Upload-Zeilen (auch Mantelbogen), Kommentarfeld, Absenden und Vorgangsnummer. Danach `CanSubmit` freischalten.
6. **Staging (Railway):**
   - Errichter-Daten setzen.
   - Unterschriftsbild setzen (`Errichter__UnterschriftBildPfad`/`Base64`).
   - `ScreenshotDirectory` setzen.
   - Portal-Zugangsdaten setzen.
   - DryRun-Testläufe ab ca. 16.12., Screenshots an Michael.
   - Die Positionen der Unterschrift am Ausdruck prüfen.
7. **Nächster Termin** am 23.12., 12:00. Dann das Konzept „Änderungen vor der Fertigmeldung“ zeigen (`docs/konzept/prozesssteuerung.md`).

## Offen

- **E.1-Unterschrift:** Michael wollte das Bild auch in E.1. E.1 hat aber nur das Feld des Anschlussnehmers. Klären, ob dort als Bevollmächtigter unterschrieben werden darf.
- **Projekt-Trigger:** Im Testportal prüfen, ob das Anlegen des Projekts durch HubSpot bei „Auftrag erhalten“ selbst einen Start-Trigger am Projekt auslöst.
- **Angebotslinks:** Sie werden immer an den Deal `0-3` geschrieben, auch nach der Umstellung auf das Projekt. Das ist gewollt (Links gehören zum Sales-Deal), sollte aber vor der Umstellung noch einmal bestätigt werden.
- **Alarmtext:** Beim letzten Retry der Rückzugs-Aufgabe verweist er noch auf `order-sync`.

## Arbeitsweise

- **Ablauf:** Features laufen immer über `/develop-feature`: Fragen → Plan → Go → Branch → Subagents → Tests → Mutationsprüfung → Review → PR. Der Skill liegt unter `.claude/skills/develop-feature/`.
- **PowerShell 5.1:** Commit-Nachrichten und `gh`-Titel mit typografischen Anführungszeichen („…“) brechen als Argument. Deshalb `git commit -F <datei>` und einfache Anführungszeichen im Titel verwenden.
- **Testfilter:** Bei Mutationsprüfungen den gesamten Testlauf nehmen (≈10 s), keinen Klassenfilter. Filter haben zweimal Testklassen verfehlt.
- **Worktrees:** Arbeiten mehrere Agents im selben Worktree, darf keiner `git restore` auf Dateien ausführen, die ein anderer gerade ändert.
