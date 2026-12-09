# Plan: HubSpot-Zuordnung reinsolar (A6) und Kundendaten vom Kontakt

Stand 08.12.2026 · Abschluss von A6 aus [2026-12-06-netze-duisburg-netzanmeldung-komplett.md](2026-12-06-netze-duisburg-netzanmeldung-komplett.md) · Branch `feature/hubspot-contact-mapping`, gestapelt auf `chore/appsettings-aufraeumen` (PR #6 → PR #4). Main enthält diese Stände noch nicht.

## Ziel

`instance.json` bekommt die echten HubSpot-Namen von reinsolar, soweit es sie gibt. Der HubSpot-Adapter liest die Kundendaten (Name, Kontaktdaten, Adresse) vom **verknüpften Kontakt** des Deals, weil reinsolar sie nicht am Deal führt.

## Grundlage: gelesene Struktur (08.12., nur lesend)

- Pipeline „Umsetzungs-Pipeline“ `110365658`. Die Start-Stage „Termine an Kunde gesendet“ hat die ID `1439058114`. Eine Storno-Stage gibt es nicht.
- 70 eigene Deal-Properties. Davon passen sicher: `reonic_projekt_id`, `elektroinstallation`, `dachmontage` (beide Datum) und `pv_gesamtleistung_kwp` (Zahl).
- Am Deal fehlen:
  - Kunde, Adresse, IBAN, Betreiber, Anlagenadresse
  - Einspeiseart, NH-Sicherung, Bestandsanlage
  - Errichter-Override, MaStR-Login und MaStR-Nummern
  - Status, Netzbetreiber, Fehlertext
  - Freigaben, Datums-Trigger
  - die `Auftrag*`-Felder außer kWp
- Assoziation Deal → Kontakt: nur das Standard-Label (typeId 3), keine eigenen Labels.
- Der Token hat keinen Scope für Kontakte, Firmen, Owner und Schemas (403). Die Kontakt-Properties sind deshalb nicht verifiziert.

## Festgelegt (08.12.2026, Martin)

| Thema | Entscheidung |
|---|---|
| Start-Trigger | `dealstage` = `1439058114` („Termine an Kunde gesendet“). Die Vollmacht wird weiter über den PDF-Anhang geprüft. |
| Kundendaten | **vom verknüpften Kontakt** lesen, Zuordnung konfigurierbar. Braucht `crm.objects.contacts.read`. |
| Mehrere Kontakte am Deal | Genau ein Kontakt wird genutzt. Bei mehreren gibt es ein fachliches Problem (HubSpot-Task) „Kunde unklar“. Bei keinem Kontakt ebenfalls ein fachliches Problem. |
| Anlagenadresse | Fehlt sie am Deal, gilt die Kundenadresse (vom Kontakt). Das ist der bestehende Fallback im `DealMapper`. Spätere `Anlage*`-Properties am Deal haben Vorrang. |
| Storno | **ganz weglassen:** Die Regel `Cancelled` wird aus `instance.json` entfernt, Abbrüche laufen nur manuell (Admin-Endpunkt). Der Code bleibt für andere Instanzen. |
| Reonic | **nicht anpassen.** Martin legt am 09.12. ein Beispielprojekt mit der „Checkliste Beratung“ an, danach folgt ein eigener Schritt. |

## Bezug zu Konzepten und Beschlüssen

- `docs/konzept/hubspot-adapter.md`: Der Adapter liest bisher nur Deal-Properties. Neu ist eine zweite Quelle, der Kontakt. Das ist eine Erweiterung, kein Widerspruch zu einem Beschluss. Das Konzept wird ergänzt.
- `docs/konzept/prozesssteuerung.md`: Storno bleibt im Code. Für reinsolar ist die Regel aus. Das wird in der Doku vermerkt.
- Grundsatz „keine Doppelstrukturen“ (08.12.): Ein fachlicher Schlüssel steht **entweder** in `HubSpot:Properties` (Deal) **oder** in `HubSpot:ContactProperties` (Kontakt). Steht er in beiden, bricht der Start ab.
- Memory: HubSpot und Reonic **nur lesend**. Tests laufen ohne echte Systeme.

## Schritte

### S1 Konfiguration `HubSpot:ContactProperties`
- `HubSpotOptions`: `Dictionary<string, string> ContactProperties` mit einer Hilfsmethode `ContactPropertyName(key)`, analog zu `PropertyName`.
- Erlaubt sind nur die Kunde-Schlüssel: `KundeAnrede`, `KundeVorname`, `KundeNachname`, `KundeEmail`, `KundeTelefon`, `KundeIban`, `KundeStrasse`, `KundeHausnummer`, `KundePlz`, `KundeOrt`, `KundeAdresse`. Die Liste steht in `HubSpotPropertyKeys.ContactKeys`.
- Startvalidierung (bestehender Validator in `DependencyInjection`) bricht den Start ab, wenn:
  - ein Schlüssel in `ContactProperties` unbekannt oder nicht erlaubt ist,
  - ein Schlüssel mit Wert in `Properties` **und** in `ContactProperties` steht.
- Leere Werte zählen als nicht gesetzt, wie bei `Properties`.

### S2 Kontakt lesen (`HubSpotCrmProjectSource`)
- Nur wenn mindestens ein `ContactProperties`-Wert gesetzt ist:
  1. Verknüpfte Kontakte des Deals über die bestehende Methode `HubSpotApiClient` (v4-Associations `deals` → `contacts`) holen.
  2. Genau einer: `GET crm/v3/objects/contacts/{id}?properties=…` (bestehendes `GetObjectAsync`).
  3. Keiner: Problem „HubSpot: kein Kontakt am Deal (Kundendaten fehlen)“.
  4. Mehrere: Problem „HubSpot: mehrere Kontakte am Deal ({Anzahl}), Kunde unklar – genau einen Kontakt verknüpfen“. Der Kontakt wird dann nicht gelesen.
  5. Kontakt nicht gefunden (404): Problem „HubSpot: verknüpfter Kontakt nicht gefunden“.
- 401/403/5xx gelten als technischer Fehler (`HttpRequestException`, Retry, dann blockiert). Typischer Fall ist ein fehlender Scope. Die Meldung nennt nur Pfad und Status.
- `DealMapper` liest Werte über einen Resolver je fachlichem Schlüssel: Steht der Schlüssel in `ContactProperties`, kommt der Wert vom Kontakt, sonst vom Deal. Fallbacks, Adressregeln und Problemtexte bleiben unverändert.
- `CountFilled` zählt beide Quellen.
- Logging:
  - `Information` „HubSpot-Deal {DealId}: Kontakt {ContactId} gelesen ({PropertyCount} Properties)“
  - `Warning` bei keinem oder mehreren Kontakten mit `{ContactCount}`
  - nur IDs und Schlüssel, nie Werte

### S3 Strukturendpunkt
- `GET /admin/hubspot/structure` (`HubSpotStructureReader`) liefert zusätzlich die Kontakt-Properties (`crm/v3/properties/contacts`), wenn der Scope fehlt aber als Hinweis „Kontakt-Properties nicht lesbar (HTTP 403, Scope crm.objects.contacts.read)“ statt eines Fehlers. Damit lässt sich die Zuordnung nach dem Scope prüfen.

### S4 `instance.json` reinsolar
- `TriggerRules`:
  - Start `Values: ["1439058114"]`
  - Regel `Cancelled` entfernt
  - alle übrigen Regeln bleiben leer, ihre Properties fehlen in HubSpot
- `Properties`:
  - `ReonicProjectId` = `reonic_projekt_id`
  - `TerminElektroinstallation` = `elektroinstallation`
  - `TerminDachmontage` = `dachmontage`
  - `AuftragKwp` = `pv_gesamtleistung_kwp`
  - Die `Kunde*`-Schlüssel wandern nach `ContactProperties`, alle übrigen bleiben leer.
- `ContactProperties` (HubSpot-Standardnamen, noch **unverifiziert**):
  - `KundeAnrede` = `salutation`
  - `KundeVorname` = `firstname`
  - `KundeNachname` = `lastname`
  - `KundeEmail` = `email`
  - `KundeTelefon` = `phone`
  - `KundeStrasse` = `address` (Straße mit Hausnummer; der `AddressParser` trennt sie)
  - `KundePlz` = `zip`
  - `KundeOrt` = `city`
  - `KundeIban` und `KundeHausnummer` bleiben leer.
- Kommentar mit der Pipeline-ID `110365658` als Hinweis. Ein Pipeline-Filter ist nicht nötig, weil Stage-IDs portalweit eindeutig sind.

## Tests

- **S1:**
  - Schlüssel in beiden Quellen → Start bricht ab.
  - Unbekannter oder nicht erlaubter Schlüssel in `ContactProperties` → Start bricht ab.
  - Leerer Wert zählt nicht als gesetzt.
- **S2** (simulierte HTTP-Antworten):
  - Genau ein Kontakt → Kundendaten in der Datenkarte. Die Anlagenadresse kommt vom Kontakt, wenn der Deal keine hat. `Anlage*` am Deal hat Vorrang.
  - Kein Kontakt bzw. mehrere Kontakte → das jeweilige Problem, kein Kontaktabruf bei mehreren.
  - Kontakt 404 → Problem.
  - Kontakt 403 → `HttpRequestException`.
  - Ohne `ContactProperties` → kein Assoziationsabruf, das Verhalten bleibt wie bisher.
  - Logs enthalten keine Kontaktwerte (Testlogger).
- **S3:** Kontakt-Properties enthalten; bei 403 nur der Hinweis, kein Fehler.
- **S4:** Ladetest von `instance.json`: Start-Regel aktiv, keine `Cancelled`-Regel, Validierung ohne Fehler.

## Doku

- `docs/konfiguration.md`:
  - neuer Schlüssel `HubSpot:ContactProperties` (INST) mit erlaubten Schlüsseln und Startvalidierung
  - Abschnitt 4: Storno für reinsolar aus
  - Abschnitt 5: Kontakt als Quelle
  - Scopes: `crm.objects.contacts.read` ergänzt
- `docs/konzept/hubspot-adapter.md`: Lesen vom Kontakt, Regeln für einen, keinen oder mehrere Kontakte.
- `docs/plans/2026-12-08-todo-erster-lauf-duisburg.md`:
  - A6 erledigt, soweit möglich
  - Scope `crm.objects.contacts.read` setzen
  - Liste der Properties, die Michael anlegen muss
- `docs/context/05-status-offene-fragen.md` und das Fortschrittsdokument nachziehen.

## Annahmen und offene Punkte

- Die Namen der Kontakt-Properties sind HubSpot-Standard und erst nach dem Scope prüfbar. Danach `GET /admin/hubspot/structure` lesen und die Zuordnung bestätigen. Bei `phone` oder `mobilephone` muss geklärt werden, welches Feld reinsolar füllt.
- **Michael legt an** (oder es bleibt aus):
  - Einspeiseart (Auswahl)
  - NH-Sicherung, Bestandsanlage
  - Freigaben je Stufe
  - Datum Einspeisezusage, Rückfrage (eingegangen und erledigt), Inbetriebnahmedatum, Datum Zählerwechsel
  - MaStR-Login und MaStR-Nummern
  - Status, Netzbetreiber, Fehlertext
  - `Auftrag*`
  - IBAN (am Kontakt oder am Deal)
- Vorhandene `nab__*`-Properties (Datenkarte, Status „Daten fehlen/Karte bereit“, fehlende Daten): Sie passen nicht zu `Status`/`Fehlertext` (ProcessState). Sie werden nicht zugeordnet, Michael wird gefragt, wofür sie gedacht sind.
- `crm.objects.owners.read` fehlt. `DefaultTaskOwnerId` bleibt leer, Aufgaben gehen an den Deal-Inhaber (`hubspot_owner_id`).
- Webhook: Eine Änderung am Kontakt löst nichts aus. Die Kundendaten werden beim nächsten Lauf neu gelesen.
