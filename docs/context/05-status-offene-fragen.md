# 05 – Status, To-dos, offene Fragen (Stand 09.12.2026)

## Erledigt
- Kickoff (07.10.), Termin 2 (20.10.), Konzept-Review (26.10.), Review-Termin 4 (09.11.) – Architektur abgestimmt, Beschlüsse siehe `meetings/2026-11-09-termin-4-review.md`
- Zugänge: HubSpot (Martin Super-Admin seit 09.11.), SharePoint, RheinNetz, Westnetz, WebGo, Portal Netze Duisburg
- Reonic-API-Key (read-only) angelegt
- Hosting (Railway) und KI (OpenAI-API) entschieden
- MaStR einmal komplett durchgeklickt (03.11.)
- Skizze Reonic-Checkliste Duisburg für Michael (03.11.): `docs/konzept/reonic-checkliste.md` – 33 statt 71 Felder, Komponenten aus der unterschriebenen Reonic-Variante + Katalog
- Vorschlag Kundenformular: `docs/konzept/reonic-checkliste-vorschlag.md`, Abschnitt 5
- Lageplan: Geobasis NRW WMS ALKIS als Quelle gefunden (dl-de/zero-2-0); TIM-online-API noch offen

### Code (Stand 06.12., 1361+ Tests grün)
- Grundgerüst: .NET 10, Postgres/EF Core, Hangfire, Docker, Serilog mit Maskierung personenbezogener Daten, Instanz-Konfiguration (`docs/konfiguration.md`)
- Prozesssteuerung komplett (`docs/konzept/prozesssteuerung.md`): alle Stufen von der Netzanmeldung bis MaStR, Ereignisse als Fakten, Modi DryRun/Review/Live, Versand-Ledger (nie doppelt), Watchdog, Blockiert/Storno, Admin-Endpunkte zum Simulieren von Ereignissen und zum Auflösen unklarer Versände. **Seit 06.12.: DryRun ruft den Probelauf des Versandkanals auf** (Netze Duisburg: Portal bis vor „Absenden“) – bewusste Abweichung vom Beschluss „DryRun ohne externen Kontakt“, Entscheidung Martin
- HubSpot-Webhook (Signatur v3) und konfigurierbare Trigger-Regeln; Deal-Ereignisse (`deal.propertyChange`, Start über `dealstage` (reinsolar ohne Storno-Regel); Kundendaten vom verknüpften Kontakt)
- HubSpot-Adapter auf Deal-Basis (`docs/konzept/hubspot-adapter.md`): lesen, Struktur-Endpunkt `GET /admin/hubspot/structure`; Schreiben gebaut, aber hinter `HubSpot__WriteEnabled` (Default `false`)
- Reonic-Adapter: **unterschriebene Variante** (jüngste Signaturanfrage `signed`; ohne Unterschrift fachlicher Fehler), Katalog, Zählernummer, Checkliste, Backoff 2/4/8/16 s
- Netzbetreiber-Ermittlung per PLZ-Tabelle
- Auftragsübernahme Reonic → HubSpot (`docs/konzept/reonic-hubspot-auftrag.md`), schreibt nur mit `HubSpot__WriteEnabled`; **seit 09.12. inkl. NAB-Karte** (`nab__datenkarte`, `nab__status`, `nab__fehlende_daten`, `nab__zuletzt_aktualisiert`) einmal je Deal und Signatur; MaStR-Login wird vom Kontakt gelesen (`mstr__benutzername`, `mstr___passwort`)
- Netze-Duisburg-Adapter (`docs/konzept/netze-duisburg-adapter.md`): Formulare E.1, E.2, E.3, E.8 und Zählerantrag; 25-kW-Grenze auf **kWp**; Kundenadresse bei Anschlussnehmer/Anlagenbetreiber (E.1); Errichter-Kontakt aus der Instanz; **Kanal Portal** (Default) mit Klickstrecke aus der codegen-Aufzeichnung: Probelauf bis „Speichern & beenden“, Absenden gesperrt bis zur Nachaufnahme, doppelte Absenden-Sperre
- Datenblätter (`docs/konzept/datenblatt-werte.md`): Dokumentabruf je Quelle, SharePoint-Adapter (Graph, Dateinamen-Muster), KI-Auslesen des Reonic-Datenblatts (OpenAI, Structured Outputs), Cache je Produkt + Hash mit Admin-Korrektur; Werte in E.2/E.3/E.8

### Noch nicht umgesetzt bzw. nicht nutzbar
| Baustein | Hängt an |
|---|---|
| Kontakt-Zuordnung verifizieren; Properties für Einspeiseart, Freigaben, Datums-Trigger, MaStR, Status, `Auftrag*` | Scope `crm.objects.contacts.read`; Michael legt die Properties an (Stand 08.12.: Start-Stage und 4 Deal-Properties zugeordnet, Kundendaten vom Kontakt) |
| HubSpot schreiben aktivieren (`HubSpot__WriteEnabled=true`) | Freigabe der Schreibrechte, Schreib-Scopes am Token |
| Absenden im Portal Netze Duisburg (Probelauf bis Entwurf ist umgesetzt, Absenden gesperrt) | Nachaufnahme (Optionstexte, Upload-Zeilen, Absenden, Vorgangsnummer) |
| Inbetriebnahme/Fertigmeldung über das Portal | eigenes Feature nach der Netzanmeldung |
| SharePoint-Unterlagen (Zertifikate E.6/E.7, Einheitenzertifikat) | Graph-App-Registrierung + Ordnerstruktur (Michael); Dateinamen-Muster abgleichen |
| KI-Auslesen produktiv | OpenAI-Key (reinsolar) + `OpenAI:Model` |
| Unterschrift in E.1, E.3, E.8, Zählerantrag | Unterschrift als Bild (Michael) |
| Errichter Straße/PLZ-Ort/Telefon/E-Mail/Ansprechperson (Portal: Pflicht) | Werte in `instance.json` (Martin) |
| E.8 ab Abschnitt „Symmetrie“ | Klärung, Vorgaben aus der Einspeisezusage |
| Lageplan-Adapter | TIM-online/WMS ALKIS |
| MaStR-Klickstrecke (Playwright) | Login am Kontakt pflegen (Michael; Formular optional) |
| Alarm-Mail an Martin (Graph) | Graph-Zugang |
| Bestätigung „Änderungen an der Anlage“ vor der Fertigmeldung | Konzept vor Go-live (Termin 4) |
| Wallbox > 4,2 kW → Mantelbogen Netze Duisburg | Klärung mit Michael |
| Auftragsübernahme gegen echte Daten | `Reonic__WebhookSecret`, `Auftrag*`-Properties, Schreibfreigabe |

## In Arbeit (Martin)
- [ ] PR #4 „Netzanmeldung Netze Duisburg komplett“ (inkl. Portal-Klickstrecke aus PR #5) prüfen und mergen; Reihenfolge bis zum ersten DryRun: `docs/plans/2026-12-08-todo-erster-lauf-duisburg.md`
- [x] ~~HubSpot Private App anlegen, Token lokal~~ (08.12.); offen: Scope `crm.objects.contacts.read`, Token auf Railway
- [x] ~~Portal-Login Netze Duisburg reparieren, codegen-Aufnahme~~ (08.12.: Aufzeichnung übernommen, Probelauf bis „Speichern & beenden“ umgesetzt)
- [ ] Nachaufnahme Portal Netze Duisburg mit Testdaten (Checkliste im Konzept „Versand über das Portal“: Optionstexte inkl. Anrede „Frau“ und Rechtsformen, Upload-Zeilen über Beschriftung, Login-Fehlermeldung, Hausnummer-Label, Speicher-Angaben, Entwurfsnummer, Absenden, Vorgangsnummer); danach Absenden freischalten (`CanSubmit`)
- [ ] `instance.json`: `Errichter:Strasse` („Straße Hausnummer“) und `PlzOrt` („PLZ Ort“) füllen; Ansprechperson nur per ENV (`Errichter__AnsprechpartnerAnrede/-Vorname/-Nachname`); manueller DryRun gegen das Portal mit Martin
- [ ] **Deploy-Reihenfolge (Portal Netze Duisburg):** vor dem Deploy dieses Stands in Railway setzen: `Errichter:Strasse`/`PlzOrt` im richtigen Format, Ansprechpartner-ENV, Portal-Zugangsdaten (`Netzbetreiber__NetzeDuisburg__PortalUser`/`__PortalPassword`). Sonst bricht der Start ab (fehlende Zugangsdaten bei `Channel=Portal`) bzw. jeder DryRun blockiert (fehlende Errichter-Pflichtwerte)
- [ ] Staging auf Railway bereitstellen, Dry-Run mit einem echten Deal
- [ ] Darstellung der Duisburg-PDFs in macOS-Vorschau, Chrome und HubSpot-Vorschau prüfen
- [ ] KI-Werte an 1–2 echten Datenblättern prüfen (eigener Key lokal)
- [ ] Lageplan: TIM-online-API prüfen
- [ ] E.8 Symmetrie und folgende Abschnitte klären

## Offen bei reinsolar / Michael
- [x] ~~Netze Duisburg: Portal oder Mail?~~ **Entschieden 09.11.: immer Portal**
- [x] ~~Angebot/Auftragsbestätigung: in Reonic oder in HubSpot?~~ **Entschieden 09.11.:** in Reonic, Übertragung nach HubSpot per Autopilot
- [ ] Reonic-Checkliste abnehmen und Felder in Reonic übertragen (inkl. Feld für Änderungen in der Baustellendokumentation)
- [ ] Reonic-Projektfeld „Zählernummer“ pflegen
- [ ] HubSpot-Projektpipeline, Properties für Ereignisse und Freigaben je Stufe anlegen
- [ ] HubSpot-Formular für den MaStR-Login
- [ ] Schreibrechte in HubSpot freigeben
- [ ] Graph-App-Registrierung (SharePoint lesen, Postfach anschlussplanung@) und Ordnerstruktur der Datenblätter/Zertifikate
- [ ] Postfach anschlussplanung@reinsolar.de freigeben
- [ ] Martin als Member im OpenAI-Plattformzugang
- [ ] Unterschrift als Bild
- [ ] Annahmen Duisburg-Formulare klären (`docs/konzept/netze-duisburg-adapter.md`, Abschnitt „Offen“)
- [ ] Auftragsübernahme: KI-Übertragung Reonic → HubSpot abschalten, `Auftrag*`-Properties, Webhook in Reonic, Line-Item-Scopes
- [ ] Neuer Go-live-Termin Duisburg (04.12. durch Urlaub verschoben)

## Offene fachliche Fragen
| Frage | Auswirkung auf den Code |
|---|---|
| ~~Antragsweg Netze Duisburg: Portal oder Mail?~~ **Entschieden 09.11.: Portal** | Kanal Portal ist Default |
| ~~25-kW-Grenze: kWp oder WR-Leistung?~~ **Entschieden 09.11.: kWp** | umgesetzt 06.12. |
| ~~MaStR vor oder nach dem Zählerwechsel?~~ **Entschieden 09.11.: direkt nach der Inbetriebnahme**, Registrierungsbestätigung geht mit der Fertigmeldung | Reihenfolge der Stufen in der State-Machine noch anpassen |
| ~~MaStR-Passwort am Deal löschen?~~ **Entschieden 09.11.: bleibt am Deal**, Kunden ändern es nach Abschluss | Adapter löscht nicht |
| Welche Daten braucht der Zählerwechsel? | Schritt Zählerwechsel noch nicht spezifiziert |
| Wie erfährt die Automatisierung von Einspeisezusage, Rückfrage, Inbetriebnahme, Zählerwechsel und Storno? Vorschlag bis das Postfach angebunden ist: je ein HubSpot-Property (Datum bzw. Auswahl), das Michael setzt | Properties in `HubSpot:TriggerRules` eintragen |
| Nutzbare Speicherkapazität bei modularen Speichern (je Modul × Anzahl?) | Datenblatt-Werte, `datenblatt-werte.md` |
| Zweige > 25 kWp und „Rückfrage = Ja“ | Verfahren > 25 kWp folgt |
| Fehlermeldung am Deal zusätzlich zum Status „blockiert“? | HubSpot-Property für Fehlertext |
| Welche Herstellerdokumente braucht es je Produkt, und wo liegen sie? | SharePoint-Muster, Pflichtanhänge |
| Netzform Hausanschluss / Symmetrieprüfung (E.8) | E.8 ab „Symmetrie“ |

## Nächster Termin
Dienstag, 08.12.2026, 10:00 (1,5 h) – Review mit Michael. Ziel: Stand Netzanmeldung Duisburg (Dry-Run, Formulare, Datenblätter), offene Formularfragen klären, neuen Go-live-Termin festlegen.
