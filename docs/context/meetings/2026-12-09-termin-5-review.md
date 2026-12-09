# Termin 5 – 09.12.2026 (Review mit Michael)

Teilnehmer: Michael Roquet (reinsolar), Martin Miazek · Dauer ca. 1:35 h
Quelle: Teams-Transkript (Dropbox `Projekte/Reinsolar/Review reinsolar-091226.docx`)

## Stand, den Martin gezeigt hat
- Netze Duisburg: Die erste Implementierung ist so weit, dass ein Dry-Run möglich ist (Portal ausfüllen, nicht absenden). Die Klickstrecke ist aufgezeichnet und nachgebaut, die Formulare sind teilweise mit Reonic-Daten befüllt.
- Errichter-Daten, HubSpot-Zuordnung (Start-Stage, Kundendaten vom Kontakt) und Auftragsübernahme Reonic → HubSpot inkl. NAB-Karte sind gebaut.

## Beschlüsse

### HubSpot: Projekt statt Deal
- **reinsolar arbeitet jetzt mit der Projektpipeline.** Bei „Auftrag erhalten“ in der Sales-Pipeline erzeugt HubSpot automatisch ein Projekt, das mit dem Deal verknüpft ist. Michael hat am Deal eine Zuordnungskarte zum Projekt ergänzt, damit beide Richtungen sichtbar sind.
- **Das Projekt ist das Arbeitsobjekt des Autopiloten.** Alles, was Richtung Netzbetreiber geht, liegt am Projekt. Die Umsetzungs-Pipeline der Deals fällt weg. Am Deal bleiben nur die Sales-Phasen.
- **DocuSign-Vollmacht:** Beim Schieben des Projekts auf „Termine an Kunde gesendet“ schickt HubSpot über DocuSign die Vollmacht zur Unterschrift. Das unterschriebene PDF landet automatisch als Anhang am Projekt.
- **Karten am Projekt**, in die der Autopilot schreibt:
  - „Projektdetails“: Link zum Reonic-Projekt (die Projekt-ID nur, wenn Michael sie sehen will)
  - „Netzanmeldung & Vollmacht“: Status Netzanmeldung (offen, eingereicht, bestätigt, Rückfrage/Mangel …). Michael ergänzt einen Status Zählerwechsel.
  - „Marktstammdatenregister“: Status MaStR (angefordert, Zugangsdaten erhalten, Registrierung erfolgt …), MaStR-Benutzername und -Passwort
- **Status statt vieler Felder:** Fortschritt und Freigaben werden über Statuswerte abgebildet, nicht über zusätzliche Eigenschaften.

### NAB-Datenkarte und Daten in HubSpot
- **Die NAB-Datenkarte am Deal entfällt.** HubSpot ist das Cockpit (Status, Zugangsdaten, Aufgaben, Protokoll). Die technischen Daten, die an den Netzbetreiber gehen, bleiben in Reonic. Keine Doppelablage, kein Hin- und Herschieben. Bei Rückfragen schaut Michael über den Link in Reonic nach.
- **Die `Auftrag*`-Eigenschaften am Deal braucht es nicht mehr.** Die Artikelliste nach HubSpot zu übertragen, brauchen weder Michael noch Martin. Sie liegt im Reonic-Angebot.
- **Protokoll:** Jede Aktion des Autopiloten wird als Aktivität (Notiz) am Projekt festgehalten, erkennbar und durchsuchbar über „PV-Pilot“. Erzeugte und versendete Dokumente hängen am Projekt, wie das DocuSign-PDF. Michael braucht den Nachweis, was wann an wen ging (etwa jeder vierte oder fünfte Fall: „haben wir nicht erhalten“). Kein laufend aktualisiertes PDF. Reicht die Aktivitätenliste nicht, kommt später eine Textdatei als Protokoll dazu.

### Reonic ↔ HubSpot (neuer Ablauf)
1. **Detailplanung fertig (Reonic):** Der Autopilot holt den Weblink des Kundenangebots und schreibt ihn an den Deal. Der Link steht unter „Finalisieren → Web“ und enthält alle Angebotsvarianten. Zusätzlich kommt der interne Angebotslink mit Margen dazu, sofern die API ihn liefert. Den Versand der Angebotsmail kann Michael dann als HubSpot-Workflow automatisieren.
2. **Angebot unterschrieben (Reonic):** Der Autopilot schiebt das Angebot in Reonic in den Installationsstatus „Auftrag erhalten“ (heute manuell). Danach setzt er den Deal in der Sales-Pipeline auf „Auftrag erhalten“. HubSpot erzeugt daraus das Projekt.
- **Verknüpfung Deal ↔ Reonic** über die vorhandene Reonic-HubSpot-Integration (`integrations.hubspotDealId`). Michael muss die Reonic-Projekt-ID nicht von Hand eintragen.
- Michael sendet mehrere Angebotsvarianten. Maßgeblich bleibt die **unterschriebene** Variante, die in Reonic danach gesperrt ist (wie gebaut).

### Kundendaten für MaStR und Fertigmeldung
- **MaStR-Zugangsdaten** kommen über Michaels Formular bzw. Landingpage (seit 08.12. gebaut, noch ungetestet). Das Formular setzt den MaStR-Status automatisch auf **„Zugangsdaten erhalten“**. Das ist der Auslöser für die MaStR-Registrierung. Danach setzt der Autopilot „Registrierung erfolgt“.
- **Das MaStR-Passwort bleibt stehen.** Michael bestätigt damit die Abweichung vom Beschluss 26.10.
- **IBAN, Steuernummer und Geburtsdatum** fragt dasselbe HubSpot-Formular ab:
  - Geburtsdatum am **Kontakt**
  - IBAN und Steuernummer am **Projekt**, weil ein Kunde mehrere Anlagen mit verschiedenen Konten bzw. Gewerben haben kann
- **Mehrere Kontakte an einem Projekt:** Es zählt der erste bzw. verantwortliche Kontakt. Das kommt ins Playbook für reinsolar.

### Reonic-Checkliste „Beratung“
- Die Checkliste ist fertig (Abschnitt „Hausinstallation → Neue Netzanmeldung“). Michael füllt sie beim Kunden aus.
- **Zähler:** Michael musste einen Workaround bauen, weil Reonic nur eine bedingte Logik je Frage erlaubt. Es gibt Zähler 1 bis 4 mit der Folgefrage „Gibt es einen weiteren?“, je Zähler auch, was mit ihm passieren soll. Ab dem fünften Zähler gibt es ein Freitextfeld (Sonderfall, selten). Die Auswahl der Zähleranzahl oben kann weg.
- Enthalten sind außerdem Kaskadenschaltung, Messkonzept, Neuerrichtung/Erweiterung, Einspeiseart (Teil-/Volleinspeisung) und Bestandsanlage.
- **Schaltplan** erzeugt Reonic in der unterschriebenen Variante. Laut Reonic-Doku gibt es einen Datenpunkt dafür.
- Die Komponenten liefert das unterschriebene Angebot bzw. die Komponentenliste der Baustellendokumentation.

### Datenblätter → ZEREZ
- **Statt Datenblättern nutzen wir die ZEREZ-ID** (Zentrales Register für Einheiten- und Komponentenzertifikate). Sie ist eindeutig und existiert nur für Wechselrichter und Speicher, eventuell auch für Wallboxen, aber nicht für Module.
- ZEREZ hat eine API, die aber nur für Netzbetreiber zugänglich ist. Das öffentliche Register ließe sich notfalls per Browser-Automatisierung lesen.
- **Michael sucht die ZEREZ-IDs seiner Komponenten heraus** (Huawei, Fronius, E3/DC) und trägt sie an der Reonic-Komponente ein. Ein eigenes Feld gibt es nicht, deshalb nimmt er die Artikelnummer, die Beschreibung oder ein anderes Feld. Das Feld legt er noch fest.
- **Datenblätter für Module braucht es nicht.** Damit ist auch das Thema SharePoint/Microsoft Graph für Datenblätter erledigt.

### Fachliche Klärungen
- **Modulare Speicher:** Es gilt die **Gesamtkapazität**, z. B. 11 kWh. Michael verkauft den Speicher als Ganzes, nicht Kopf plus Module.
- **Wallbox > 4,2 kW** ist ein steuerbarer Verbraucher. Netze Duisburg verlangt dann den **Mantelbogen**.
- **Änderungen vor der Fertigmeldung:** Vor der Fertigmeldung zeigt der Autopilot, was gemeldet wurde, und fragt „Passt das noch? Ja/Nein“. Bei Nein folgt eine Auswahl, was sich geändert hat: **Anzahl Module, Speicher, Wechselrichter, ggf. Messkonzept**. Michaels Wunsch ist eine Abfrage direkt in HubSpot mit Button bzw. Aktion. Die Mindestlösung ist eine HubSpot-Aufgabe. Martin arbeitet das Konzept aus.
- **Unterschrift:** Michaels Unterschrift (Foto, an Martin geschickt) kommt unter alle Formulare: E.1, E.3, E.8 und Zählerantrag.

### Netze-Duisburg-Portal
- Das Portal ist noch in einer Testphase, und der Netzbetreiber sammelt Feedback.
- Die Zählerabteilung bekommt nur den Zählerantrag, ohne die Unterlagen davor. Ein Hinweis „PV-Anlage“ im Zählerantrag ist deshalb nötig.
- **Entwürfe lassen sich im Portal nicht wieder aufrufen.** Versendete Daten sind dort ebenfalls nicht mehr einsehbar.
- **Einspeisezusage und Freigaben kommen per E-Mail**, nicht im Portal. Im Portal-Konto ist noch eine andere E-Mail-Adresse hinterlegt. Michael spricht am 14.12. mit dem Kollegen, damit die Netzanmeldungs-Adresse von reinsolar genutzt wird.
- Die Inbetriebnahme im Portal läuft offenbar über dieselbe Strecke wie die Netzanmeldung. Martin prüft das.
- Es gibt einen vereinfachten und einen normalen Anmeldeweg; der vereinfachte gilt vermutlich nur für Partnerunternehmen. Martin prüft das.

### Zugänge
- **OpenAI:** Michaels Einladung an Martins Hauptadresse schlug wieder fehl. Martin ist jetzt über eine andere Adresse in der Organisation und **Owner** im Projekt „PV Pilot“, und legt die Keys selbst an.
- **HubSpot-Token:** legt Martin selbst an (erledigt).
- **Reonic:** Login weiter über Michaels Konto mit Anmeldecode.

### Testen und Zeitplan
- Martin legt in Reonic ein eigenes Testangebot an, unterschreibt es selbst (ohne rechtliche Wirkung) und testet damit den ganzen Ablauf inklusive Webhook. Michaels vorhandenes Testangebot ist abgelaufen und hat die Checkliste noch nicht.
- **Ziel:** Duisburg diese Woche fertig. Ab etwa Mitte nächster Woche (16.12.) **Testläufe gegen Netze Duisburg ohne Absenden**. Weil Entwürfe nicht abrufbar sind, prüft Michael die Läufe fachlich anhand von Screenshots. Danach folgt ein erster echter Kunde.
- Kurze Rückfragen laufen über WhatsApp statt Teams. Die To-do-Zusammenfassung schickt Martin über Teams.

## Offene Fragen
- Welche Stage der Projektpipeline startet die Netzanmeldung: „Termine an Kunde gesendet“ oder erst der Eingang der DocuSign-Vollmacht? Wie heißen die Stage-ID und der Objekttyp der Projekte?
- Wo genau liegen Vollmacht-Anhang, MaStR-Login, IBAN und Steuernummer am Projekt? Interne Namen und Optionswerte der Statusfelder klären, über `GET /admin/hubspot/structure` mit Projekt-Objekttyp.
- Gibt es in Reonic einen Webhook für „Detailplanung fertig“ bzw. den Statuswechsel? Wo liefert die API den Web-Link des Angebots und den internen Link?
- Reonic schreiben (Angebot nach „Auftrag erhalten“ verschieben) braucht einen API-Key mit Schreibrechten.
- In welchem Reonic-Feld steht die ZEREZ-ID? Reicht die ZEREZ-ID im Portal bzw. in E.2/E.3, oder braucht es weiterhin Werte wie Bemessungsstrom und Wirkleistung (aus dem öffentlichen ZEREZ-Register)?
- Vereinfachter vs. normaler Anmeldeweg im Portal; Inbetriebnahme über das Portal.

## To-dos
**Michael**
- Deal-Karte: Eigenschaften „Reonic-Angebot extern“ und „Reonic-Angebot intern“ anlegen.
- Projektkarte „Netzanmeldung & Vollmacht“: Status Zählerwechsel ergänzen.
- HubSpot-Formular: IBAN und Steuernummer am Projekt, Geburtsdatum am Kontakt; MaStR-Formular testen, das den Status automatisch auf „Zugangsdaten erhalten“ setzt.
- Deal aufräumen: NAB-Eingabedaten, Termine u. Ä. raus, die gehören zur Projektumsetzung.
- ZEREZ-IDs aller Wechselrichter und Speicher heraussuchen und an der Reonic-Komponente eintragen (Feld festlegen und Martin nennen).
- Reonic-Checkliste: Auswahl der Zähleranzahl oben entfernen.
- Am 14.12. mit dem Kollegen sprechen: Im Portal Netze Duisburg die Netzanmeldungs-E-Mail-Adresse von reinsolar hinterlegen.
- Testläufe Duisburg ab ca. 16.12. fachlich prüfen (Screenshots).

**Martin**
- Umbau auf das HubSpot-Projekt: Start, Status, Aktivitäten und Dokumente am Projekt, NAB-Karte und `Auftrag*` am Deal abschalten.
- Neuer Reonic-Ablauf: Angebotslinks bei „Detailplanung fertig“; bei Unterschrift Reonic → „Auftrag erhalten“ und Deal → „Auftrag erhalten“.
- Schaltplan aus der Reonic-API holen; Mapping der Checkliste „Beratung“ (Zähler 1–4 plus Freitext).
- ZEREZ-ID statt Datenblatt in die Formulare bzw. das Portal.
- Konzept „Änderungen vor der Fertigmeldung“ (HubSpot-Aktion oder Aufgabe).
- Portal: Hinweis „PV-Anlage“ im Zählerantrag; Inbetriebnahme-Strecke und vereinfachten Weg prüfen.
- Testprojekt in Reonic anlegen; Testläufe Duisburg ab ca. 16.12. mit Screenshots an Michael.
- OpenAI-Keys im Projekt „PV Pilot“ anlegen.
- To-do-Zusammenfassung an Michael (Teams).
- Michaels Kontaktdaten an den Kontakt aus dem Unternehmernetzwerk weitergeben (Hersteller von Unterkonstruktionen), mit Michaels Einverständnis.

## Nächster Termin
Mittwoch, 23.12.2026, 12:00 Uhr, 1,5 h.
