# Plan: NAB-Datenkarte bei der Auftragsübernahme in HubSpot und MaStR-Login vom Kontakt

Stand 09.12.2026 · Branch `feature/nab-card-transfer`, gestapelt auf `feature/duisburg-netzanmeldung` (PR #4).

## Ziel

1. Bei der Auftragsübernahme (Reonic-Unterschrift → HubSpot) füllt der Autopilot **einmal** die vorhandenen `nab__`-Felder am Deal: lesbare Karte, Status, fehlende Daten und Zeitstempel. Das ersetzt Michaels bisherige KI-Übertragung bzw. Handpflege.
2. Der MaStR-Login (Benutzername und Passwort) wird vom **verknüpften Kontakt** gelesen, weil reinsolar ihn dort führt.

## Festgelegt (09.12.2026, Martin)

| Thema | Entscheidung |
|---|---|
| Datenquelle der Netzanmeldung | **bleibt Reonic** (Beschluss 09.11.). Die Karte in HubSpot ist zum Lesen für Menschen da. Korrekturen wirken nur, wenn sie in Reonic bzw. in der Checkliste gemacht werden. |
| Zeitpunkt | **Einmal** bei der Auftragsübernahme nach der Unterschrift, nicht bei der Aggregation der Netzanmeldung. |
| Format `nab__datenkarte` | **lesbarer Textblock**: Abschnitte, je Zeile „Feld: Wert“. Das JSON der Netzanmeldung bleibt zusätzlich als Datei. |
| Inhalt | Komponenten aus der unterschriebenen Variante **und** die Angaben der Beratungs-Checkliste (Zähler, Messkonzept, Neuerrichtung/Erweiterung) sowie die Hauptzählernummer. Das Mapping der neuen Checkliste folgt nach Martins Beispielprojekt. Bis dahin meldet die Karte die Checklisten-Angaben als fehlend. |
| MaStR-Login | **im selben Feature** vom Kontakt (`mstr__benutzername`, `mstr___passwort`) |
| `nab__`-Felder | Das sind Michaels bisherige Datenkarten-Felder. Sie werden jetzt vom Autopiloten befüllt. |

## Bezug zu Konzepten und Beschlüssen

- Beschluss 09.11. ([Protokoll](../context/meetings/2026-11-09-termin-4-review.md)): Die Übertragung nach der Unterschrift ersetzt die KI-Übertragung, die Komponenten für die Netzanmeldung kommen aus der unterschriebenen Variante. Das bleibt so. Die Karte ist eine zusätzliche Ausgabe des Transfers. Keine Abweichung.
- [reonic-hubspot-auftrag.md](../konzept/reonic-hubspot-auftrag.md): Der Ablauf bekommt Schritt 5b „NAB-Karte“. Idempotenz und `WriteEnabled` gelten wie für die übrigen Writes.
- [prozesssteuerung.md](../konzept/prozesssteuerung.md): Wartet ein Vorgang auf den MaStR-Login, ändert sich das nicht. Neu ist nur die Quelle Kontakt. Eine Änderung am Kontakt löst keinen Webhook aus, siehe S4.
- CLAUDE.md: keine personenbezogenen Daten in Logs. Die Karte enthält Kundendaten (Zählernummern, Komponenten). Sie geht nur an HubSpot und erscheint nie im Log, in Alarmtexten oder in Exceptions.
- Memory: HubSpot und Reonic **nur lesend**. Tests laufen ohne echte Systeme. `WriteEnabled` bleibt `false`.

## Schritte

### S1 Karte erzeugen (Core, `src/PvAutopilot.Core/Orders/NabCard.cs`, neu)
- Reine Funktion `NabCardRenderer.Render(PlanningData data, DateTimeOffset at)` → `NabCard(Text, Complete, MissingText)`.
- Abschnitte im Text:
  - **Anlage:** Neuerrichtung/Erweiterung, Gesamtleistung kWp, Wechselrichterleistung kW
  - **Module:** Hersteller, Modell, Wp, Anzahl
  - **Wechselrichter:** Hersteller, Modell, kW, Anzahl
  - **Speicher:** Hersteller, Modell, kWh
  - **Wallbox:** Hersteller, Modell, kW, Anzahl
  - **Zähler:** Hauptzählernummer, Kaskade, je Zähler Typ, Nummer, Verbrauchsstelle, Einbauort, Befestigung
  - **Messkonzept** mit Bemerkung
  - Kopfzeile „Erstellt vom PV-Autopilot am {Datum}, Quelle: Reonic (unterschriebenes Angebot)“
- Leere Werte erscheinen als „–“. Leere Abschnitte (kein Speicher bzw. keine Wallbox) erscheinen als „keine“.
- Zahlen in deutscher Schreibweise. Kein Markdown, weil HubSpot-Textfelder es nicht darstellen.
- `Complete` ist `true`, wenn `PlanningData.Problems` leer ist. `MissingText` = Probleme als Liste, je Zeile „- …“.

### S2 Karte bei der Auftragsübernahme schreiben (heikel: Idempotenz)
- `OrderTransferService.TransferAsync` liest nach erfolgreichem `PublishAsync` (nicht bei `SecondSignature`, `DealNotFound` oder Abbruch) die Planungsdaten über das bestehende `IPlanningDataSource.GetPlanningDataAsync(planningProjectId)`. Das sind dieselben Daten wie in der Netzanmeldung: unterschriebene Variante, Katalog, Checkliste, Zählernummer. Daraus wird die Karte erzeugt, dann folgt `ICrmOrderSink.PublishNabCardAsync(dealId, signature, card)`.
- `HubSpotOrderSink.PublishNabCardAsync`:
  - **einmal je Deal und Signatur** über `HubSpotWriteOnce`, Schlüssel `nabcard:<dealId>:<signatur>`. Eine wiederholte Übernahme (Admin, Retry) überschreibt also keine Handkorrekturen.
  - ein `PATCH` mit den konfigurierten Properties:
    - `NabDatenkarte` = Text
    - `NabStatus` = Optionswert für bereit bzw. unvollständig
    - `NabFehlendeDaten` = Liste oder leer
    - `NabZuletztAktualisiert` = Zeitstempel (Epoch-ms)
  - Ohne `WriteEnabled` nur Debug-Log und Vorschau im Ergebnis (`NabCardWritten=false`).
  - Nicht konfigurierte Keys werden ausgelassen. Ist keiner konfiguriert, wird nichts geschrieben (Debug).
  - `PATCH` mit 4xx außer 429: Error-Log und einmal Alarm `alert:nabcard-patch:<signatur>`, wie beim `Auftrag*`-PATCH.
- Fehler beim Lesen der Planungsdaten:
  - **fachlich**, also Lücken: stehen in der Karte und in `nab__fehlende_daten`, keine weitere Aufgabe; die bestehende Aufgabe zu den Auftragsproblemen bleibt.
  - **technisch** (`HttpRequestException`): Der Job läuft erneut. Artikel und PDF sind idempotent, die Karte wird beim nächsten Versuch geschrieben.
- `OrderTransferResult` bekommt `NabCardWritten` und `NabCardComplete`.
- Logging:
  - `Information` „NAB-Karte für Deal {DealId} geschrieben (vollständig: {Complete}, Lücken: {ProblemCount})“
  - `Debug`, wenn übersprungen
  - nie Kartentext oder Werte
- Konfiguration:
  - `HubSpot:Properties` bekommt die Keys `NabDatenkarte`, `NabStatus`, `NabFehlendeDaten`, `NabZuletztAktualisiert`.
  - neu `HubSpot:NabStatusValues` mit `Complete` und `Incomplete` (Optionswerte der Auswahl-Property).
  - Startprüfung: Ist `NabStatus` gesetzt, müssen beide Werte gesetzt sein, sonst Startabbruch.

### S3 MaStR-Login vom Kontakt
- `HubSpotPropertyKeys.ContactKeys` um `MastrBenutzername` und `MastrPasswort` erweitern. Die Regel „entweder Deal oder Kontakt“ gilt auch hier.
- `HubSpotMastrCredentialStore`: Sind die Keys in `ContactProperties` konfiguriert, holt er den verknüpften Kontakt mit derselben Regel wie die Datenkarte (genau einer).
  - Keiner oder mehrere: `null` mit Warnung, die die Anzahl nennt. Der Vorgang wartet dann wie heute mit der Aufgabe „MaStR-Login fehlt“.
  - 401/403/5xx: technischer Fehler.
- Die Kontaktauswahl wandert in eine gemeinsame Klasse `HubSpotContactReader`, damit die Regel nicht doppelt existiert. `HubSpotCrmProjectSource` nutzt sie ebenfalls.
- Logging unverändert: nie Benutzername oder Passwort.

### S4 Auslöser „MaStR-Login liegt vor“
- Eine Änderung am Kontakt löst keinen Deal-Webhook aus. Am Deal gibt es aber die Mehrfach-Checkbox `checklist` mit der Option „MStR registriert“ (Label „MStR Zugangsdaten erhalten“).
- Trigger-Regeln vergleichen bei Mehrfachauswahl (HubSpot-Wert `a;b;c`) jeden Teilwert. Die Regel löst aus, wenn einer der konfigurierten `Values` enthalten ist. Für einfache Werte ändert sich nichts.
- `instance.json`: `MastrCredentialsProvided` mit `PropertyName` = `checklist` und `Values` = `["MStR registriert"]`.

### S5 `instance.json` reinsolar
- `Properties`: `NabDatenkarte`=`nab__datenkarte`, `NabStatus`=`nab__status`, `NabFehlendeDaten`=`nab__fehlende_daten`, `NabZuletztAktualisiert`=`nab__zuletzt_aktualisiert`
- `NabStatusValues`: `Complete`=`Karte bereit`, `Incomplete`=`Daten fehlen`
- `ContactProperties`: `MastrBenutzername`=`mstr__benutzername`, `MastrPasswort`=`mstr___passwort`
- Trigger wie in S4

## Tests

- **S1:**
  - vollständige Planungsdaten → alle Abschnitte mit Werten, deutsche Zahlen, `Complete`
  - Probleme → `Complete=false`, `MissingText` listet sie
  - kein Speicher/keine Wallbox → „keine“
  - leere Werte → „–“
- **S2** (Fakes bzw. simulierte HTTP-Antworten):
  - erfolgreiche Übernahme schreibt die Karte genau einmal (zweiter Lauf: kein zweiter PATCH)
  - kein Kartenschreiben bei zweiter Signatur, fehlendem Deal oder fehlender Variante
  - ohne `WriteEnabled` kein PATCH
  - nicht konfigurierte Keys werden ausgelassen
  - Status-Optionswerte aus der Konfiguration
  - Startabbruch bei `NabStatus` ohne `NabStatusValues`
  - PATCH 400 → einmal Alarm
  - Planungsdaten mit `HttpRequestException` → Exception wird durchgereicht
  - Logs enthalten keinen Kartentext und keine Werte
- **S3:** Login vom Kontakt; kein oder mehrere Kontakte → `null`; Deal-Variante unverändert; Validierung erlaubt die Mastr-Keys am Kontakt, aber nicht doppelt.
- **S4:** „a;MStR registriert;b“ löst aus, „a;b“ nicht; einfache Werte wie bisher.
- **S5:** Ladetest `instance.json` mit den neuen Zuordnungen.

## Doku

- `docs/konzept/reonic-hubspot-auftrag.md`: Schritt NAB-Karte, Idempotenz-Schlüssel, Inhalt. Der veraltete Satz „Hauptvariante“ in Zeile 29 wird korrigiert, inzwischen gilt die unterschriebene Variante.
- `docs/konfiguration.md`:
  - neue Keys und `NabStatusValues`, Startprüfung
  - Mehrfachauswahl in Trigger-Regeln
  - Mastr-Keys am Kontakt
- `docs/konzept/hubspot-adapter.md`: `HubSpotContactReader`, MaStR vom Kontakt.
- `docs/context/02-architektur.md`: Die Karte geht beim Transfer nach HubSpot (`nab__`), die Netzanmeldung liest weiter Reonic.
- To-do-Liste und Status nachziehen.

## Annahmen und offene Punkte

- Die Checklisten-Angaben in der Karte hängen am Mapping der neuen „Checkliste Beratung“ (nach Martins Beispielprojekt). Bis dahin stehen sie als fehlend in `nab__fehlende_daten`.
- `nab__status` hat nur zwei Optionen. Ob Michael eine dritte Option möchte (z. B. „übertragen“), ist offen.
- Bereits manuell gepflegte Karten an bestehenden Deals werden überschrieben, sobald für diesen Deal eine neue Unterschrift übertragen wird. Alte Deals ohne neue Unterschrift bleiben unberührt.
- MaStR: Die Option „MStR registriert“ muss jemand setzen, wenn der Login am Kontakt eingetragen ist. Ohne den Haken greift der Watchdog nicht, weil ein wartender Vorgang nicht als hängengeblieben gilt.
