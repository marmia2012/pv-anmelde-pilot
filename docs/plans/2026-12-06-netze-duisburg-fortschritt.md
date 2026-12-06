# Fortschritt: Netzanmeldung Netze Duisburg komplett

Plan: [2026-12-06-netze-duisburg-netzanmeldung-komplett.md](2026-12-06-netze-duisburg-netzanmeldung-komplett.md)

Diese Datei ist der Wiedereinstieg, falls die Arbeit unterbrochen wird (z. B. Usage-Limit). Bei jedem Zwischenstand aktualisieren und committen.

## Vorgehen (Vorgabe Martin, 06.12.)
- A, B, C parallel in eigenen Branches/Worktrees (Subagents), am Ende alles in `feature/duisburg-netzanmeldung` zusammenführen, **ein** PR auf `main` (nicht selbst mergen).
- Zwischendurch beschreibende Commits. Selbst prüfen und testen, bis es läuft.
- Fragen an Martin per Push-Benachrichtigung.
- Am Ende: To-do-Liste für Martin (Konfiguration vor dem ersten Lauf, Einrichtung in HubSpot usw.).
- Gemeinsame Schnittstelle `IDocumentContentResolver`/`IDocumentContentSource` liegt im Basis-Commit (`src/PvAutopilot.Core/Sources/DocumentContent.cs`): B implementiert, C nutzt.

## Branches
| Teil | Branch | Stand |
|---|---|---|
| Basis (Plan + Schnittstelle) | `feature/duisburg-netzanmeldung` | committet |
| A Korrekturen | `feature/duisburg-a-fixes` | **fertig und in den Basis-Branch gemergt** (`9333266`): 1074 grün, Mutationsprüfung 14/14 erkannt |
| B Datenblätter | `feature/duisburg-b-datasheets` | umgesetzt (`b231f4a`, `e569211`) + Tests (`c6d2a00`) + Fix EZE-Muster (`f0b8a5e`), 1271 grün; Mutationsprüfung (30 Mutationen) läuft. Probe-Merge: nur Doku-Konflikt in `netze-duisburg-adapter.md` |
| C Portal | `feature/duisburg-c-portal` | Gerüst + Tests (`cf9d1bf`, 1124 grün), Mutationsprüfung 19/19 erkannt – **bereit zum Merge nach B**. Selektoren blockiert (Portal-Login Martin geht nicht) → Probelauf überspringt mit Warnung. Merge erst nach B (braucht `IDocumentContentResolver`-Implementierung). Offen für Live: Inbetriebnahme über Portal nicht umgesetzt; Screenshots nur auf Volume, nicht in Alarm-Mail (PII) |
| A6 instance.json | – | **blockiert:** Token stand unter `HubSpot:ApiKey` (kein `pat-`-Format, 401), `HubSpot:AccessToken` leer. Martin legt Private App an und trägt `pat-…` unter `HubSpot:AccessToken` ein. Danach Pipelines + eigene Deal-Properties lesen (Skript-Idee: PowerShell, Ausgabe nach %TEMP%audehs-structure), Zuordnung vorschlagen |

## Log
- 06.12.: Plan freigegeben, Basis-Branch angelegt. Drei Entwicklungs-Agents (A sonnet, B sonnet, C opus) in den Worktrees `C:/projects/pv-wt-{a-fixes,b-datasheets,c-portal}` gestartet.
- Danach je Teil: Test-Agent (sonnet) → Testlauf (haiku) → Mutationsprüfung (haiku) → zusammenführen in `feature/duisburg-netzanmeldung` → ein Review (opus) über den Gesamt-Diff → PR.
