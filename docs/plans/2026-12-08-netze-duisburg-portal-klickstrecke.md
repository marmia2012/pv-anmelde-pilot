# Plan: Portal-Klickstrecke Netze Duisburg aus der codegen-Aufzeichnung

Stand 08.12.2026 · Fortsetzung von PR C in [2026-12-06-netze-duisburg-netzanmeldung-komplett.md](2026-12-06-netze-duisburg-netzanmeldung-komplett.md#pr-c--portal-klickstrecke-netze-duisburg-feature-netze-duisburg-portal) · Branch `feature/duisburg-portal-klickstrecke` auf `feature/duisburg-netzanmeldung` (PR #4), PR gestapelt gegen diesen Branch.

## Ziel

Die Netzanmeldung (< 25 kW) wird im PV-Anmeldeportal Netze Duisburg aus der Datenkarte ausgefüllt. Grundlage ist Martins codegen-Aufzeichnung `docs/context/netze-duisburg-formulare/AufzeichnungAnmeldungDuisburg.cs`. Der DryRun-Probelauf läuft bis „Speichern & beenden“ (Entwurf). Was die Aufzeichnung nicht zeigt, bleibt als markierter Platzhalter. Das Absenden bleibt gesperrt, bis die Nachaufnahme da ist.

## Festgelegt (08.12.2026, Martin)

| Thema | Entscheidung |
|---|---|
| Lücken der Aufzeichnung | Alles Aufgezeichnete wird robust umgesetzt. Lücken sind Platzhalter: Absenden-Button, Vorgangsnummer, Optionstexte für Einspeisung, Messkonzept und Anrede, Beschriftung der Upload-Zeilen. Martin nimmt sie nach einer Checkliste nach. |
| Aufzeichnung im Repo | Bereinigt einchecken: Login, Passwort und Personendaten werden zu Platzhaltern. |
| Erzeugungsleistung in kW | **Wechselrichter-Leistung** (`WechselrichterLeistungKw`). Die 25-kW-Prüfung bleibt auf kWp. |
| Anschlussnehmer (Eigentümer) | Wie im E.1: Anlagenbetreiber (Kunde) mit der Betreiberadresse, sonst der Anlagenadresse. |
| Anlagenbetreiber | Kunde mit der Betreiberadresse, sonst der Anlagenadresse. |
| Anlagenerrichter | PLZ, Straße und Hausnummer werden aus `Errichter:PlzOrt` und `Errichter:Strasse` herausgelöst. Die Rechtsform kommt aus dem Ende von `Errichter:Firma` (z. B. „reinsolar GmbH“ → `GmbH`). Die Ansprechperson ist neu: `Errichter:AnsprechpartnerAnrede`, `…Vorname`, `…Nachname`. |
| „Antrag auf Zählermontage“ | Wird **nie** ausgewählt. Die Zählermontage läuft später mit dem E.8. |
| Anlagenadresse | Wie aufgezeichnet: „Adresse manuell eingeben“, dazu die Zählernummer (Hauptzählernummer, falls vorhanden). |

## Bezug zu Konzepten und Beschlüssen

- Beschluss 09.11.: Kanal Portal. Entscheidung 06.12.: DryRun klickt mit bis vor das Absenden, doppelte Entwürfe sind in Kauf genommen. Das bleibt unverändert.
- Beschluss 06.12.: Anschlussnehmer und Betreiber bekommen die Kundenadresse wie im E.1. Wird übernommen.
- CLAUDE.md: Selektoren zentral, DryRun als Default, nie doppelt absenden, keine personenbezogenen Daten im Log. Das gilt auch für Werte im Portal, in Fehlermeldungen und für Playwright-Meldungen.
- Keine bewusste Abweichung.

## Schritte

### S1 Aufzeichnung bereinigen
- `AufzeichnungAnmeldungDuisburg.cs`: Login und Passwort werden `<PORTAL_USER>` und `<PORTAL_PASSWORD>`. Namen, Telefon und E-Mail werden zu Platzhaltern. Dateinamen werden neutral. Oben steht ein Kommentar: Referenz, wird nicht kompiliert. Die Datei liegt unter `docs/`, ist also kein Teil eines Projekts.

### S2 Selektoren zentral (`NetzeDuisburgSelectors.cs`) (heikel: Absenden-Sperre)
- Bisher waren Selektoren reine Strings. Neu ist ein kleiner Typ `PortalLocator` mit drei Formen: Rolle und Name (`GetByRole`, optional `Exact`), Text (`GetByText`) und CSS. Dazu kommt eine Auflösung `Resolve(IPage | ILocator scope)`. Ein leerer `PortalLocator` bedeutet „noch nicht aufgenommen“.
- Inhalt aus der Aufzeichnung:
  - **Login:** Feld Benutzer `[id$='--userName-inner']`, Feld Passwort `[id$='--PasswordInput-inner']` (Endung statt generiertem `__xmlview0`), Button „Anmeldung“. „Angemeldet“ erkennt man an der Kachel „Anmeldung PV-Anlagen bis 25 kW“.
  - **Antrag:** Kachel „Anmeldung PV-Anlagen bis 25 kW“ (exakt), Button „Weiter“.
  - **Seite Anlage:** Radio „Adresse manuell eingeben“, Textfelder „Zählernummer“ und „PLZ / Ort“, Straße `[id$='--streetInput-inner']`. Die Hausnummer wird **nach Tab von der Straße ins fokussierte Feld** getippt, weil die Aufzeichnung nur das generierte `__input2` kennt. Dazu kommen Combobox „Einspeisung“, Textfeld „Erzeugungsleistung in kW“ und Combobox „Messkonzept“.
  - **Personen-Dialoge:** Tabellen „Anschlussnehmer (Eigentümer)“, „Anlagenbetreiber“ und „Anlagenerrichter“, jeweils mit Titel „Bearbeiten“. In den Dialogen: Combobox „Anrede (Titel)“, Textfelder „Vorname“, „Nachname“, „Telefonnummer“, „E-Mail“ und „PLZ / Ort“, Straße und Hausnummer wie oben. Für den Errichter zusätzlich Textfeld „Firma“, Combobox „Rechtsform“ und die Option per Rolle `Option`. Abschluss mit Button „Übernehmen“. Alle Felder werden **im geöffneten Dialog** gesucht, weil dieselben Namen mehrfach im DOM stehen können.
  - **Upload:** Bisher nur die Zeilenindizes 1 = E.1 und 2 = E.2 (`[id$='-__table1-1-fu']` bzw. `-2-fu`). Alle anderen Zeilen sind Platzhalter, bis die Beschriftungen bekannt sind. Danach wird die Zeile über ihren Text gesucht.
  - **Entwurf:** Button „Speichern & beenden“. Die Entwurfsnummer ist ein Platzhalter (`null`).
  - **Absenden und Vorgangsnummer:** Platzhalter.
  - **Optionstexte** für Einspeisung, Messkonzept und Anrede: Platzhalter-Zuordnung, die in S3 befüllt wird.
- `IsComplete` wird aufgeteilt:
  - `CanRehearse`: alle Selektoren bis einschließlich Entwurf gesetzt.
  - `CanSubmit`: `CanRehearse` plus Absenden, Vorgangsnummer, alle Upload-Zeilen und alle Optionszuordnungen.
- `NetzeDuisburgPortalChannel`: Der Probelauf wird nur übersprungen, wenn `!CanRehearse` gilt (Warnung im Log). Der Versand wirft `SubmissionNotSentException`, wenn `!CanSubmit` gilt. Die doppelte Absenden-Sperre in Flow und Sitzung bleibt unverändert.

### S3 Feldzuordnung ohne Browser (`NetzeDuisburgPortalFields.cs`, neu)
- Reine Funktion: Datenkarte → `PortalApplication` mit den Abschnitten `Anlage`, `Anschlussnehmer`, `Anlagenbetreiber` und `Errichter`, je Feld ein String. So ist die Zuordnung ohne Browser testbar.
  - **Anlage:** PLZ, Straße und Hausnummer der Anlagenadresse, Zählernummer aus `Hauptzaehlernummer`. Einspeisung aus `Einspeiseart` (Optionstext, Platzhalter-Zuordnung). Erzeugungsleistung aus `WechselrichterLeistungKw`, deutsch formatiert, ohne überflüssige Nachkommastellen. Messkonzept: Nummer aus dem Katalog (dieselbe Zuordnung wie `NetzeDuisburgFormGenerator`, dafür in eine gemeinsame Klasse `NetzeDuisburgMesskonzepte` herausgezogen) → Optionstext (Platzhalter). Ist das Messkonzept unbekannt oder „Sonstiges“, bleibt die Auswahl leer.
  - **Anschlussnehmer und Anlagenbetreiber:** Anrede (Optionstext), Vorname, Nachname, Telefon, E-Mail. Adresse ist die Betreiberadresse, sonst die Anlagenadresse.
  - **Errichter:**
    - Firma.
    - Rechtsform: längstes passendes Ende aus einer Liste (`GmbH & Co. KG`, `GmbH`, `UG (haftungsbeschränkt)`, `UG`, `AG`, `KG`, `OHG`, `GbR`, `e.K.`). Keine passende Endung → leer.
    - Ansprechperson aus der Instanz.
    - PLZ: die fünf Ziffern am Anfang von `PlzOrt`.
    - Straße und Hausnummer: Die Hausnummer ist das letzte Token mit Ziffer, inklusive Zusatz wie `12a`, `12 a` oder `12-14`.
    - Telefon und E-Mail.
  - **Zählermontage:** wird nie gewählt. Es gibt dafür kein Feld.
- Pflichtwerte fehlen oder lassen sich nicht herauslösen: Errichter-PLZ, Hausnummer, Ansprechperson, Anlagenadresse. Dann gibt es eine `PortalDataException` mit **Feldnamen**, ohne Werte. Der Flow behandelt sie wie jeden Fehler vor dem Absenden: Im Probelauf `AutomationException` (technisch, Retry, dann blockiert), im Versand `SubmissionNotSentException`. Dieselben Daten scheitern im Probelauf und lösen damit eine Mail an Martin aus.
- Logging: `Debug` „Portalfelder für {SubmissionKey} zugeordnet, leer: {LeereFelder}“, nur Feldnamen.

### S4 Playwright-Sitzung (`PlaywrightNetzeDuisburgPortalSession.cs`)
- `LoginAsync`: wie aufgezeichnet. `CreateApplicationAsync`: Kachel, dann „Weiter“.
- `FillPagesAsync(card)`:
  1. Seite Anlage ausfüllen, dann „Weiter“.
  2. Drei Dialoge (Bearbeiten → Felder → Übernehmen).
  3. „Weiter“ zur Upload-Seite.
- Comboboxen: öffnen und Option per Rolle `Option` und Text wählen. Bei leerem Optionstext wird der Schritt übersprungen, mit `Debug`-Log und Feldname.
- Nach „PLZ / Ort“ wird Tab gedrückt, wie aufgezeichnet, weil das Portal den Ort nachlädt. Danach wird auf das Straßenfeld gewartet.
- `UploadAsync`: Zeile nach Formular bzw. Dokumentart. `PortalUpload` bekommt dafür das Feld `NetzeDuisburgForm? Form`, der Flow setzt es aus dem Paket. Hat eine Datei keine bekannte Zeile, gilt:
  - Im **Probelauf** wird sie übersprungen, mit `Warning` „Upload übersprungen: keine Portalzeile für {Formular}/{Dokumentart}“.
  - Im **Versand** ist das nicht erreichbar, weil `CanSubmit` alle Zeilen verlangt.
- `SaveDraftAsync`: „Speichern & beenden“, Ergebnis `null` (Nummer unbekannt).
- Die Seite „Antrag auf Zählermontage“ wird nicht angeklickt.
- Wo das Portal UI5-Busy-Indikatoren zeigt, wartet die Sitzung auf `networkidle`. Timeouts sind zentrale Konstanten.
- Fehlermeldungen enthalten nie Playwright-Texte. Das bestehende Muster mit dem Exception-Typnamen bleibt.

### S5 Konfiguration Errichter-Ansprechperson
- `ErrichterOptions` bekommt `AnsprechpartnerAnrede`, `AnsprechpartnerVorname` und `AnsprechpartnerNachname`. `Anlagenerrichter` in der Datenkarte bekommt optionale Parameter, damit gespeicherte Datenkarten lesbar bleiben. Sie gelten wie `Errichter:Strasse` nur für den Instanz-Errichter bzw. für die gleiche Firma.
- `instance.json` (reinsolar) bekommt leere Einträge. `docs/konfiguration.md` wird ergänzt. Es ist keine ENV und kein Secret.

## Tests

- **S2:** Channel: `!CanRehearse` → Probelauf übersprungen und Warnung. `CanRehearse && !CanSubmit` → Probelauf läuft, Versand wirft `SubmissionNotSentException` ohne Flow-Aufruf. Die Werte von `CanRehearse` und `CanSubmit` müssen dafür in Tests überschreibbar sein, wie bisher `ClickPathRecorded`. Selektoren-Test: `CanRehearse == true`, `CanSubmit == false` mit dem heutigen Stand.
- **S3:**
  - Erzeugungsleistung = Wechselrichter-kW (nicht kWp).
  - Anschlussnehmer und Betreiber nehmen die Betreiberadresse, sonst die Anlagenadresse.
  - Rechtsform-Endungen; Firma ohne Rechtsform → leer.
  - Hausnummer-Varianten (`12`, `12a`, `12 a`, `12-14`, Straße mit Ziffer im Namen wie „Straße des 17. Juni 5“).
  - PLZ aus `PlzOrt`.
  - Pflichtfeld fehlt → `PortalDataException` mit Feldnamen und ohne Werte.
  - Messkonzept unbekannt → leer.
  - Ansprechperson aus der Instanz.
- **Flow:** `PortalDataException` → im Probelauf `AutomationException`, im Versand `SubmissionNotSentException`. Upload ohne Zeile im Probelauf → übersprungen und Warnung, der Probelauf läuft weiter. Logs enthalten keine Personendaten (Testlogger).
- **S5:** Ansprechperson aus `ErrichterOptions` landet in der Datenkarte. Bei fremder Firma am Deal bleibt sie leer.
- Playwright-Klickstrecke: manueller DryRun gegen das echte Portal mit Martin, ohne automatisierten Test (wie im Plan C).

## Doku

- `docs/konzept/netze-duisburg-adapter.md`: Abschnitt „Versand über das Portal“ bekommt eine Tabelle Portalfeld ← Datenkarte, den Stand „Probelauf möglich, Absenden gesperrt“ und die **Checkliste Nachaufnahme**: Optionstexte für Einspeisung, Messkonzept und Anrede, Beschriftung aller Upload-Zeilen, Feld „Hausnummer“ (Label), Speicher-Angaben (in der Aufzeichnung nicht zu sehen), Entwurfsnummer, Absenden-Button und Vorgangsnummer. Hinweis: Aufzeichnung mit Testdaten machen, danach Login und Passwort bereinigen.
- `docs/konfiguration.md`: neue `Errichter:Ansprechpartner*`. `Errichter:Strasse` und `PlzOrt` brauchen das Format „Straße Hausnummer“ bzw. „PLZ Ort“, weil das Portal die Teile einzeln will.
- `docs/context/05-status-offene-fragen.md`: To-do „codegen-Aufnahme“ abhaken, Nachaufnahme als neues To-do.

## Annahmen und offene Punkte

- Die Aufzeichnung zeigt keine Speicher-Angaben. Entweder fragt das Portal sie nicht ab (Speicher nur über E.3-Upload), oder sie fehlen in der Aufnahme. → Nachaufnahme.
- Die Upload-Zeile 0 und die Zeile 4 („Messkonzept-Auswahlblatt“?) sind unklar. Das Messkonzept-Auswahlblatt erzeugen wir heute nicht. → Nachaufnahme.
- Die Anrede kann in der Datenkarte fehlen. Dann wird nichts gewählt. Ob das Portal die Anrede verlangt, zeigt der manuelle DryRun.
- Endungs-Selektoren (`[id$='--streetInput-inner']`) sind robuster als generierte IDs, aber nicht garantiert. Prüfung im manuellen DryRun.
