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
| A Korrekturen | `feature/duisburg-a-fixes` | offen |
| B Datenblätter | `feature/duisburg-b-datasheets` | offen |
| C Portal | `feature/duisburg-c-portal` | offen (Selektoren warten auf codegen-Skript von Martin) |
| A6 instance.json | – | offen (Zuordnung braucht Bestätigung von Martin) |

## Log
- 06.12.: Plan freigegeben, Basis-Branch angelegt.
