# Fortschritt: Netzanmeldung Netze Duisburg komplett

Plan: [2026-12-06-netze-duisburg-netzanmeldung-komplett.md](2026-12-06-netze-duisburg-netzanmeldung-komplett.md)

Diese Datei ist der Wiedereinstieg, falls die Arbeit unterbrochen wird (z. B. Usage-Limit). Bei jedem Zwischenstand aktualisieren und committen.

## Vorgehen (Vorgabe Martin, 06.12.)
- A, B, C parallel in eigenen Branches/Worktrees (Subagents), am Ende alles in `feature/duisburg-netzanmeldung` zusammenführen, **ein** PR auf `main` (nicht selbst mergen).
- Zwischendurch beschreibende Commits. Selbst prüfen und testen, bis es läuft.
- Fragen an Martin per Push-Benachrichtigung.
- Am Ende: To-do-Liste für Martin (Konfiguration vor dem ersten Lauf, Einrichtung in HubSpot usw.).

## Stand
| Teil | Stand |
|---|---|
| A Korrekturen | fertig, gemergt. 14/14 Mutationen erkannt |
| B Datenblätter | fertig, gemergt. 30/30 Mutationen erkannt; Fix EZE-Muster (Unterstrich) |
| C Portal | Gerüst fertig, gemergt. 19/19 Mutationen erkannt. 08.12.: Klickstrecke aus der codegen-Aufzeichnung (PR #5, gemergt in diesen Branch): Probelauf bis „Speichern & beenden“, Absenden gesperrt bis zur Nachaufnahme |
| Zusammengeführt | `feature/duisburg-netzanmeldung`, 1361 Tests grün, 0 Warnungen. Smoke-Test lokal: Host startet (Development, ValidateOnBuild), `/health` 200, Migration `product_datasheet_values` angelegt, Admin ohne Key 401 |
| Review (opus) | 5 wichtige + 6 kleine Befunde; alle behoben außer Nr. 6 (Screenshot nicht in Alarm-Mail, bewusst). `7e6614c`, 1387 grün, 12/12 Fix-Mutationen erkannt |
| A6 instance.json | **blockiert:** Token stand unter `HubSpot:ApiKey` (kein `pat-`-Format, 401), `HubSpot:AccessToken` leer. Martin legt Private App an und trägt `pat-…` unter `HubSpot:AccessToken` ein. Danach: `GET /crm/v3/pipelines/deals` und `GET /crm/v3/properties/deals` (nur eigene Properties) per PowerShell lesen, Zuordnung vorschlagen, nach Bestätigung eintragen |

## Nächste Schritte
1. ~~Review-Befunde beheben~~ erledigt.
2. ~~Status-Doku 06.12.~~ erledigt.
3. ~~PR~~ erledigt: https://github.com/marmia2012/pv-anmelde-pilot/pull/4
4. ~~To-do-Liste für Martin~~ erledigt: [2026-12-08-todo-erster-lauf-duisburg.md](2026-12-08-todo-erster-lauf-duisburg.md)
5. A6 nach Token (08.12. geprüft: `HubSpot:AccessToken` weiter leer).
6. ~~Worktrees entfernen~~ erledigt.

## Für PR und To-do-Liste gemerkt
- Inbetriebnahme über das Portal nicht umgesetzt: mit Kanal Portal endet sie in Review/Live blockiert (vor Live bauen).
- Screenshots nur auf dem Volume, nicht in der Alarm-Mail (Kundendaten) – bewusste Abweichung von der Architektur.
- SharePoint: Dokumentmuster (Einheitenzertifikat, NA-Schutz, Prüfbericht) sind geraten → mit Michaels Ordnerstruktur abgleichen; Graph-App fehlt. `SiteId` wird nicht benutzt (nur `DriveId`).
- Nutzbare Speicherkapazität bei modularen Speichern (je Modul × Anzahl?) offen.
- OpenAI: Modell muss gesetzt werden, sobald ein Key da ist (Startabbruch sonst).
- Errichter-Kontaktdaten (Straße, PLZ/Ort, Telefon, E-Mail) liefert Martin.
- Doppelte Portal-Entwürfe bei wiederholtem DryRun akzeptiert.

## Log
- 06.12.: Plan freigegeben, Basis-Branch angelegt; A/B/C parallel in Worktrees `C:/projects/pv-wt-{a-fixes,b-datasheets,c-portal}`; je Teil Entwicklung → Tests → Mutationsprüfung; Merge A → B → C (nur Doku-Konflikte in `netze-duisburg-adapter.md`, gelöst).
- 08.12.: Portal-Klickstrecke (PR #5) in `feature/duisburg-netzanmeldung` gemergt; To-do-Liste für Martin erstellt; A6 weiter blockiert (kein Token).
