# 05 – Status, To-dos, offene Fragen (Stand 10.12.2026, nach Termin 5)

> **Termin 5 (09.12.) ändert die Richtung in vier Punkten.** Protokoll: `meetings/2026-12-09-termin-5-review.md`, Änderungsübersicht: `docs/plans/2026-12-09-aenderungen-termin-5.md`.
> 1. Arbeitsobjekt ist das **HubSpot-Projekt** (Projektpipeline), nicht mehr der Deal. Die Umsetzungs-Pipeline fällt weg.
> 2. Die **NAB-Datenkarte am Deal entfällt**, ebenso `Auftrag*` und Artikel. Die Daten bleiben in Reonic, HubSpot ist das Cockpit mit Status, Aktivitäten (Notizen „PV-Pilot“) und Dokumenten am Projekt.
> 3. **ZEREZ-ID statt Datenblätter** (nur Wechselrichter und Speicher). SharePoint für Datenblätter entfällt.
> 4. Neuer Reonic-Ablauf: Angebotslinks an den Deal bei „Detailplanung fertig“; bei Unterschrift Reonic und Deal automatisch auf „Auftrag erhalten“.

## Erledigt
- Kickoff (07.10.), Termin 2 (20.10.), Konzept-Review (26.10.), Review-Termin 4 (09.11.), Review-Termin 5 (09.12.) – Beschlüsse siehe `meetings/`
- Fachlich geklärt am 09.12.: Speicher = Gesamtkapazität; Wallbox > 4,2 kW → Mantelbogen; MaStR-Passwort bleibt (Abweichung vom 26.10. bestätigt); Reonic-Checkliste „Beratung“ fertig (Zähler 1–4 + Freitext); Unterschrift als Bild liegt vor; Martin ist Owner im OpenAI-Projekt „PV Pilot“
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

### Code Termin 5 (10.12., 2049 Tests grün; PRs #9 → #10 → B, in dieser Reihenfolge mergen)
Plan: `docs/plans/2026-12-09-termin-5-umsetzung.md`.
- **A, PR #9 – HubSpot-Projekt als Arbeitsobjekt:**
  - Werte vom verknüpften Deal (`DealProperties`), Kontakt per Association-Label.
  - Status auf mehreren Karten-Properties (`StatusProperties`, eigener PATCH, überschreibt keine menschlichen Auslöser), Echo-Startprüfung.
  - Notizen „PV-Pilot“ mit Versand-Notiz; Steuernummer und Geburtsdatum.
  - NAB-Karte und `Auftrag*` für reinsolar aus.
  - Umschalten auf das Projekt per Konfiguration, Checkliste in `docs/konfiguration.md`.
- **C, PR #10 – Reonic-Ablauf:**
  - „Detailplanung fertig“ → Angebotslinks (extern/intern) an den Deal.
  - Unterschrift → Reonic-Projekt nach „Auftrag erhalten“ (nur Zielplatzierung, nie zurück) und Deal-Stage vorwärts.
  - Rückzug der Unterschrift → Aufgabe; Schalter für Artikel/PDF (reinsolar aus).
  - Schreibt nur mit `Reonic__WriteEnabled`/`HubSpot__WriteEnabled`.
- **B – Duisburg-Daten:**
  - Checkliste „Beratung“ v15 über `GET /checklists/{projectId}/{templateId}`.
  - Schaltplan direkt aus dem Platz der Baustellendokumentation (Export mit Seitenschnitt nur Rückfall).
  - ZEREZ-ID aus Reonic plus Register-Cache; Playwright-Leser inaktiv bis zur codegen-Aufnahme. Vorrang ZEREZ → Katalog → KI.
  - Speicher = Katalogsumme.
  - Mantelbogen > 4,2 kW (Prüfung vor dem Portal).
  - Zählerantrag „PV-Anlage“.
  - Unterschriftsbild in E.3/E.8/Zählerantrag/Mantelbogen (Mantelbogen: als Bevollmächtigter, 10.12.); E.1 ebenfalls als Bevollmächtigter (10.12.); nicht in E.2.
  - Screenshots je Portalseite lokal.

### Noch nicht umgesetzt bzw. nicht nutzbar
| Baustein | Hängt an |
|---|---|
| Kontakt-Zuordnung verifizieren; Properties für Einspeiseart, Freigaben, Datums-Trigger, MaStR, Status, `Auftrag*` | Scope `crm.objects.contacts.read`; Michael legt die Properties an (Stand 08.12.: Start-Stage und 4 Deal-Properties zugeordnet, Kundendaten vom Kontakt) |
| HubSpot schreiben aktivieren (`HubSpot__WriteEnabled=true`) | Freigabe der Schreibrechte, Schreib-Scopes am Token |
| Absenden im Portal Netze Duisburg (Probelauf bis Entwurf ist umgesetzt, Absenden gesperrt) | Nachaufnahme (Optionstexte, Upload-Zeilen, Absenden, Vorgangsnummer) |
| Inbetriebnahme/Fertigmeldung über das Portal | eigenes Feature nach der Netzanmeldung |
| ~~SharePoint-Unterlagen (Zertifikate E.6/E.7, Einheitenzertifikat)~~ | entfällt laut Termin 5 (ZEREZ-ID statt Datenblätter); prüfen, ob E.6/E.7 als Upload trotzdem nötig sind |
| KI-Auslesen produktiv | nur noch, falls E.2/E.3 Werte brauchen, die ZEREZ nicht liefert; Key legt Martin im Projekt „PV Pilot“ an |
| Unterschriftsbild aktivieren (E.1, E.3, E.8, Zählerantrag, Mantelbogen gebaut) | `Errichter__UnterschriftBildPfad`/`Base64` setzen; Positionen am Ausdruck prüfen. E.1 und Mantelbogen mit Bild als Bevollmächtigter (10.12.) |
| HubSpot-Projekt aktivieren (Code fertig, PR #9) | HubSpot-Scopes für das Projekt-Objekt; Struktur lesend auslesen und `instance.json` füllen (ObjectTypeId, Stages, StatusProperties, Label, Trigger); Umschalt-Checkliste in `docs/konfiguration.md` |
| Checkliste „Beratung“, Schaltplan, ZEREZ-ID (Code fertig, PR B) | Testprojekt in Reonic; ZEREZ-Feld/Muster (`Reonic:ZerezId:Field`/`Pattern`); `Reonic:Schaltplan:ChecklistTemplateId` (Baustellendokumentation); prüfen, wie der Schaltplan-Platz heißt und ob Anhang-URLs ohne Key ladbar sind |
| ZEREZ-Register lesen | Playwright-codegen-Aufnahme auf zerez.net (Martin), Selektoren in `ZerezSelectors` |
| Mantelbogen im Portal hochladen | Upload-Zeile und Kommentarfeld bei der Portal-Nachaufnahme aufnehmen (bis dahin im Live-Modus fachliches Problem) |
| Angebotslinks + „Auftrag erhalten“ (Code fertig, PR #10) | Spalten-IDs (`GET /kanbanBoards`), URL-Muster Web-Angebot, Stage-IDs Sales-Pipeline, Link-Properties; Reonic-Key mit `projects:write`, `links:read`, `checklists:write`; `Reonic__WriteEnabled` |
| Errichter Straße/PLZ-Ort/Telefon/E-Mail/Ansprechperson (Portal: Pflicht) | Werte in `instance.json` (Martin) |
| E.8 ab Abschnitt „Symmetrie“ | Klärung, Vorgaben aus der Einspeisezusage |
| Lageplan-Adapter | TIM-online/WMS ALKIS |
| MaStR-Klickstrecke (Playwright), **seit 19.12. Voraussetzung für das E.8** (MaStR läuft vor der Fertigmeldung) | codegen-Aufnahme im MaStR-Testsystem (Martin); Login am Kontakt pflegen (Michael). Übergangsweise manuell registrieren und über `…/submissions/Mastr/resolve` melden (`prozesssteuerung.md`, Offene Punkte) |
| Alarm-Mail an Martin (Graph) | Graph-Zugang |
| Bestätigung „Änderungen an der Anlage“ vor der Fertigmeldung | Konzept steht (`prozesssteuerung.md`, Abschnitt „Änderungen vor der Fertigmeldung“); Feld in der Baustellendokumentation (Michael) |
| Auftragsübernahme gegen echte Daten | `Reonic__WebhookSecret`, Schreibfreigabe; Inhalt ändert sich laut Termin 5 (Paket 6) |

## In Arbeit (Martin)
- [ ] **Ziel: ab ca. 16.12. Testläufe gegen Netze Duisburg** (DryRun, nicht absenden), Screenshots an Michael zur fachlichen Prüfung, danach erster echter Kunde. Reihenfolge: `docs/plans/2026-12-09-aenderungen-termin-5.md`
- [ ] Testprojekt in Reonic anlegen (Checkliste „Beratung“ vollständig, Testangebot selbst unterschreiben)
- [x] ~~PRs Termin 5 mergen~~ (19.12.: #9 mit A, B, C auf `main`)
- [ ] HubSpot-Token: Scopes `crm.objects.projects.read` und `crm.schemas.projects.read` ergänzen (19.12. geprüft: Projekte, Projekt-Properties und -Pipelines liefern 403; Kontakte, Deals, Notizen, Aufgaben, Dateien lesbar). Für den Schreibbetrieb zusätzlich `crm.objects.projects.write`
- [ ] Reonic-Testprojekt: Login braucht den 2FA-Code von Michael (Montag, 21.12.); am 19.12. gab es noch kein Projekt mit „Test“
- [ ] MaStR: codegen-Aufnahme im Testsystem `test.marktstammdatenregister.de` (Login, Solaranlage, Speicher, Abschluss mit SEE/SSE-Nummern und Bestätigungs-PDF; prüfen, ob 2FA oder Captcha)
- [x] ~~Paket 1: Umbau auf HubSpot-Projekt~~ (Code, PR #9; Aktivierung siehe Tabelle)
- [x] ~~Paket 2/3: Checkliste-Mapping, Schaltplan, ZEREZ-ID, Speicher-Gesamtwert, Mantelbogen, Hinweis „PV-Anlage“, Unterschrift~~ (Code, PR B)
- [x] ~~Paket 5: NAB-Karte und `Auftrag*` in `instance.json` abschalten~~ (PR #9)
- [ ] ZEREZ: Playwright-codegen-Aufnahme einer Einheitenseite (z. B. `/units/<id>`)
- [ ] Portal: Inbetriebnahme-Strecke und vereinfachten Anmeldeweg prüfen
- [x] ~~Konzept „Änderungen vor der Fertigmeldung“~~ (`prozesssteuerung.md`)
- [ ] OpenAI-Keys im Projekt „PV Pilot“ anlegen
- [ ] To-do-Zusammenfassung Termin 5 an Michael (Teams)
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
- [x] ~~Reonic-Checkliste „Beratung“ übertragen~~ (09.12.; offen: Auswahl der Zähleranzahl oben entfernen; Feld für Änderungen in der Baustellendokumentation)
- [ ] Reonic-Projektfeld „Zählernummer“ pflegen
- [x] ~~HubSpot-Projektpipeline~~ (läuft seit Dez.; Projekt entsteht bei „Auftrag erhalten“, Karten „Netzanmeldung & Vollmacht“ und „Marktstammdatenregister“ mit Status)
- [ ] Status Zählerwechsel in der Karte „Netzanmeldung & Vollmacht“ ergänzen
- [ ] Deal: Properties „Reonic-Angebot extern“ und „Reonic-Angebot intern“ anlegen; NAB-Eingabedaten und Termine vom Deal entfernen
- [ ] HubSpot-Formular MaStR-Login testen (setzt Status „Zugangsdaten erhalten“); IBAN und Steuernummer am Projekt, Geburtsdatum am Kontakt ergänzen
- [ ] ZEREZ-IDs der Wechselrichter und Speicher an den Reonic-Komponenten eintragen, Feld nennen – **ab dem Merge von PR B Pflicht**: fehlt die ID, wird jeder Vorgang zur Aufgabe
- [ ] Schaltplan in der Baustellendokumentation hochladen (Platz „Schaltplan“); leerer Platz = Aufgabe
- [x] ~~Klären: Unterschrift des Errichters im Mantelbogen (Feld „Anschlussnutzer/Beauftragter/Bevollmächtigter“)~~ – erledigt 10.12.: als Bevollmächtigter, Martin
- [ ] Bei Unterschrift-Widerruf in Reonic kommt eine Aufgabe; Stage/Projekt werden nicht automatisch zurückgesetzt
- [ ] 14.12.: Kollegen bitten, im Portal Netze Duisburg die Netzanmeldungs-Adresse zu hinterlegen (Freigaben kommen per Mail)
- [ ] Testläufe Duisburg ab ca. 16.12. fachlich prüfen (Screenshots)
- [ ] Schreibrechte in HubSpot freigeben; Reonic-Key mit Schreibrecht (für „Auftrag erhalten“)
- [ ] Graph-App-Registrierung (Postfach anschlussplanung@, Alarm-Mail); SharePoint für Datenblätter entfällt
- [ ] Postfach anschlussplanung@reinsolar.de freigeben
- [x] ~~Martin im OpenAI-Plattformzugang~~ (09.12., Owner im Projekt „PV Pilot“)
- [x] ~~Unterschrift als Bild~~ (liegt vor)
- [ ] Annahmen Duisburg-Formulare klären (`docs/konzept/netze-duisburg-adapter.md`, Abschnitt „Offen“)
- [ ] Auftragsübernahme: KI-Übertragung Reonic → HubSpot abschalten, `Auftrag*`-Properties, Webhook in Reonic, Line-Item-Scopes
- [ ] Neuer Go-live-Termin Duisburg (04.12. durch Urlaub verschoben)

## Offene fachliche Fragen
| Frage | Auswirkung auf den Code |
|---|---|
| ~~Antragsweg Netze Duisburg: Portal oder Mail?~~ **Entschieden 09.11.: Portal** | Kanal Portal ist Default |
| ~~25-kW-Grenze: kWp oder WR-Leistung?~~ **Entschieden 09.11.: kWp** | umgesetzt 06.12. |
| ~~MaStR vor oder nach dem Zählerwechsel?~~ **Entschieden 09.11.: direkt nach der Inbetriebnahme**, Registrierungsbestätigung geht mit der Fertigmeldung | Reihenfolge in der State-Machine umgesetzt 19.12. (MaStR → E.8/Fertigmeldung → Zählerwechsel) |
| ~~MaStR-Passwort am Deal löschen?~~ **Entschieden 09.11.: bleibt am Deal**, Kunden ändern es nach Abschluss | Adapter löscht nicht |
| Welche Daten braucht der Zählerwechsel? | Schritt Zählerwechsel noch nicht spezifiziert |
| Wie erfährt die Automatisierung von Einspeisezusage, Rückfrage, Inbetriebnahme, Zählerwechsel und Storno? Vorschlag bis das Postfach angebunden ist: je ein HubSpot-Property (Datum bzw. Auswahl), das Michael setzt | Properties in `HubSpot:TriggerRules` eintragen |
| ~~Nutzbare Speicherkapazität bei modularen Speichern~~ **Entschieden 09.12.: Gesamtwert** (Speicher wird als Ganzes verkauft) | Datenblatt-Werte, `datenblatt-werte.md` |
| ~~Wallbox > 4,2 kW~~ **Entschieden 09.12.: steuerbarer Verbraucher → Mantelbogen** | Mantelbogen im Duisburg-Adapter |
| ~~Welche Herstellerdokumente je Produkt?~~ **09.12.: ZEREZ-ID** für Wechselrichter und Speicher, keine Datenblätter für Module | ZEREZ-ID aus Reonic-Komponente; offen, ob E.2/E.3 weiter Datenblattwerte brauchen |
| Projekt-Objekt: Start-Stage, Objekttyp, Lage von Vollmacht, MaStR-Login, IBAN, Steuernummer, Statusfelder | Struktur lesen, `instance.json` |
| Mehrere Kontakte am Projekt: „erster/verantwortlicher“ technisch = ? | `HubSpotContactReader` (heute: genau einer) |
| Reonic: Webhook für „Detailplanung fertig“? Wo stehen Web-Link und interner Angebotslink? | Paket 6 |
| Portal: vereinfachter vs. normaler Anmeldeweg; Inbetriebnahme über dieselbe Strecke? | Duisburg-Adapter |
| Zweige > 25 kWp und „Rückfrage = Ja“ | Verfahren > 25 kWp folgt |
| Fehlermeldung am Deal zusätzlich zum Status „blockiert“? | HubSpot-Property für Fehlertext |
| Netzform Hausanschluss / Symmetrieprüfung (E.8) | E.8 ab „Symmetrie“ |

## Nächster Termin
Mittwoch, 23.12.2026, 12:00 (1,5 h) – Review mit Michael. Ziel: Ergebnisse der Testläufe Duisburg, Umbau auf das HubSpot-Projekt, erster echter Kunde. Kurze Rückfragen bis dahin per WhatsApp.
