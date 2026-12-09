# 02 – Architektur und Technikentscheidungen (Stand 26.10.2026, mit reinsolar abgestimmt; Änderungen aus Termin 5 am 09.12.2026)

> **Termin 5 (09.12.):** Die Zeilen unten beschreiben den gebauten Stand. Folgende Beschlüsse sind noch nicht umgesetzt, siehe `docs/plans/2026-12-09-aenderungen-termin-5.md`:
> - **CRM-Objekt = HubSpot-Projekt** (Projektpipeline; entsteht bei Deal-Stage „Auftrag erhalten“, ist mit dem Deal verknüpft). Start, Status, Aktivitäten und Dokumente laufen am Projekt; die Umsetzungs-Pipeline der Deals entfällt.
> - **NAB-Datenkarte am Deal, `Auftrag*` und Artikel entfallen.** HubSpot ist das Cockpit, die Daten bleiben in Reonic, verlinkt über das Projekt.
> - **ZEREZ-ID statt Datenblätter** (Wechselrichter, Speicher), aus einem Feld der Reonic-Komponente. SharePoint für Datenblätter entfällt.
> - **Reonic → HubSpot:** Angebotslinks bei „Detailplanung fertig“ an den Deal; bei Unterschrift das Angebot in Reonic und den Deal in HubSpot auf „Auftrag erhalten“ setzen (braucht Schreibrechte).
> - **MaStR-Auslöser:** Projekt-Status „Zugangsdaten erhalten“ (Michaels Formular); Login, IBAN und Steuernummer am Projekt, Geburtsdatum am Kontakt. Passwort bleibt (bestätigt 09.12.).

## Grundsatz
- Hybrid: Code als wiederverwendbares Produkt („Anmeldepilot“), **Single-Tenant-Instanz je Kunde**.
- Datenquellen- und Netzbetreiber-Anbindungen strikt entkoppelt.
- Tech-Stack: .NET 10, Hangfire, PostgreSQL/EF Core, Playwright, PDFsharp, Serilog, Docker.

## Bausteine
| Baustein | Entscheidung |
|---|---|
| Prozesssteuerung | Eigene State-Machine (Postgres) + Hangfire-Jobs; idempotent, ereignisgesteuert |
| Trigger | HubSpot-Webhook auf die Deal-Stage (`dealstage`, Umsetzungs-Pipeline: „Termine an Kunde gesendet“, Stage `1439058114`; früher „… & unterschriebene Vollmacht zurück“). Objekttyp konfigurierbar (`HubSpot:ObjectTypeId`, Default Deal `0-3`), falls reinsolar später HubSpot-Projekte nutzt (Klärung 06.11.) |
| NB-Anbindung | Reiner Code-Adapter je Netzbetreiber |
| NB-Ermittlung | PLZ-Tabelle in der Prozess-DB, pflegbar per Admin-Endpoint/CSV |
| Einreichung | Vollautomatisch; Go-live in drei Stufen: Dry-Run auf Staging → Einreichung mit Prüfschritt vor dem Absenden → live. **Seit 06.12. (Entscheidung Martin, bewusste Abweichung von „DryRun ohne externen Kontakt“):** Im Dry-Run läuft der Versandkanal als Probelauf mit – das Portal Netze Duisburg wird bis vor „Absenden“ ausgefüllt und bleibt als Entwurf stehen, sofern das Portal das kann; Absenden ist im Dry-Run per Code gesperrt, doppelte Entwürfe bei Wiederholung werden in Kauf genommen. Details: `docs/konzept/prozesssteuerung.md` |
| UI | Nur HubSpot (Status, Timeline, Tasks) |
| Audit-Log | HubSpot (Notizen am Deal, gefiltert nach `HubSpot:AuditLevel`) + technisches Log (Serilog, vollständig) |
| Ablage erzeugter Dokumente | HubSpot-Dateien (privat, `/pv-autopilot/<dealId>`) + Notiz mit Anhängen am Deal |
| Postfach anschlussplanung@reinsolar.de | Exchange/M365 → Microsoft Graph |
| KI | OpenAI-API über reinsolars Plattformzugang; eigene Usage-Limits, kein Training. Einsatz: Mails klassifizieren, Datenblätter auslesen, Antwortentwürfe (Mensch sendet). **Datenblätter auslesen ist umgesetzt** (Dez. 2026): Responses API mit PDF-Eingabe und Structured Outputs, Modell konfigurierbar (`OpenAI:Model`), nur das Reonic-Katalog-Datenblatt, Ergebnis je Produkt und Datenblatt-Hash in Postgres gecacht und per Admin-Endpunkt korrigierbar. Konzept: `docs/konzept/datenblatt-werte.md` |
| MaStR | Playwright im Webportal mit Kundenlogin aus HubSpot (kommt über ein Webformular auf der reinsolar-Website; reinsolar führt ihn am verknüpften Kontakt, `mstr__benutzername`/`mstr___passwort`, Auslöser ist die Option „MStR registriert“ der Deal-Checkbox `checklist`). SOAP-Webdienst scheidet aus (bräuchte Vollmacht für alle Kunden). Passwort wird nach der Registrierung **nicht** gelöscht, es bleibt in HubSpot (Deal bzw. Kontakt): bewusste Abweichung vom Beschluss 26.10. (Termin 3) auf Martins Wunsch, Bestätigung durch Michael am 09.11. offen |
| Lageplan | TIM-online bzw. WMS Geobasis NRW (ALKIS) – Schnittstelle noch zu prüfen |
| Datenblätter | Datenblatt je Produkt aus dem Reonic-Katalog (Werte per KI, s. o.); Zertifikate aus SharePoint (`{Wurzel}/{Hersteller}/{Modell}/`, Dateinamen-Muster in der Instanzkonfiguration, Adapter umgesetzt, Graph-App und Ordner stehen noch aus). Dokumentabruf über `IDocumentContentResolver` |
| Auftragsübernahme Reonic → HubSpot | Nach der Unterschrift in Reonic (Webhook `residentialOffer_signed`, HMAC) überträgt ein eigener Job außerhalb der Anmelde-State-Machine die unterschriebene Variante an den Deal: alle Positionen als Artikel mit Bruttopreis, `Auftrag*`-Properties, Unterschriftsdatum, PDF und einmal je Deal und Signatur die lesbare NAB-Karte in den `nab__`-Feldern (Text, Status, fehlende Daten, Zeitstempel; seit 09.12., ersetzt Michaels Handpflege). Deal nur über `integrations.hubspotDealId`; nie ersetzen oder löschen. Ersetzt die KI-Übertragung (Termin 4, 09.11.). Konzept: `docs/konzept/reonic-hubspot-auftrag.md` |
| Fehler fachlich | HubSpot-Task |
| Fehler technisch | 3–5 Retries, dann Mail an Martin (mit Screenshot), Status „blockiert“ am Deal |

## HubSpot
- Plan: Professional.
- Artikel bleiben vorerst am **Deal**, das **Projekt** referenziert den Deal (Artikel lassen sich am Projekt nicht anzeigen).
- Die finale Struktur (Projekte/Artikel) legt Michael fest; der Code adaptiert → Property-Namen und Pipeline-Stages konfigurierbar halten.

## Reonic
- REST API v3, Read-only-API-Key ist vorhanden (seit 26.10.).
- Checklisten-Struktur für Duisburg skizziert Martin, Michael überträgt sie in Reonic.
- Idee: Wechselrichter über die Artikel der Auftragsbestätigung (Reonic → HubSpot) statt als Liste in der Checkliste – noch offen.
- Seit 10.11.: Die Auftragsdaten gehen nach der Unterschrift per API von Reonic nach HubSpot (Artikel am Deal, nur Anzeige). Die NAB-Datenkarte liest die Komponenten aus Reonic, und zwar aus der **unterschriebenen** Variante (jüngste Signaturanfrage mit Status `signed`, Stand 09.11./06.12.); ohne unterschriebenes Angebot gibt es ein fachliches Problem, keinen Fallback auf die Hauptvariante.
- Seit 09.12.: Die Karte geht beim Transfer als lesbarer Text nach HubSpot (`nab__datenkarte`, `nab__status`, `nab__fehlende_daten`, `nab__zuletzt_aktualisiert`). Sie ist nur zum Lesen für Menschen; die Netzanmeldung liest weiter Reonic (Beschluss 09.11.), Korrekturen wirken nur in Reonic bzw. der Checkliste.

## Netze Duisburg
- PV-Anmeldeportal (SAP UI5), Zugang seit 26.10. vorhanden.
- Das Portal verlangt trotz Webformular alle Formulare zusätzlich als Upload (Doppelerfassung).
- **Portal entschieden (Beschluss 09.11.2026):** Der Antrag geht immer über das Portal (`Channel` Default `Portal`). Der Versandkanal bleibt austauschbar, der Mail-Kanal bleibt als Code.

## Hosting
- Railway im Account von reinsolar, Region EU West (Amsterdam), Staging + Produktion.
- Staging nach Go-live abschalten → Kosten etwa halbiert (Start ~45–60 $/Monat geschätzt).
- DSGVO: Hinweis gegeben (US-Anbieter, Logs in den USA), reinsolar trägt das Risiko. **Keine Klarnamen, Adressen oder IBAN in Logs.**
- Azure ausgeschlossen. EU-Alternativen (Hetzner, Clever Cloud, Scaleway) nur Plan B.
- Postgres-Backups: Railway-Snapshots + zusätzlich `pg_dump` offsite (Backups sterben mit dem Volume).
