# Netze-Duisburg-Adapter: Unterlagen erzeugen

Stand: 08.12.2026 · intern. Code: `src/Netzbetreiber/PvAutopilot.Netzbetreiber.NetzeDuisburg/`. Plan: [docs/plans/2026-11-06-netze-duisburg-formulare.md](../plans/2026-11-06-netze-duisburg-formulare.md).

Der Adapter füllt die Formulare von Netze Duisburg aus der NAB-Datenkarte und stellt das Antragspaket zusammen. Der Versand ist davon getrennt. Kanal laut Beschluss 09.11.2026: **Portal** (Default von `Netzbetreiber:NetzeDuisburg:Channel`) in `Channels/Portal/` (Probelauf möglich, Absenden gesperrt bis zur Nachaufnahme), siehe [Versand über das Portal](#versand-über-das-portal). Der Mail-Kanal (`Channels/Channels.cs`, Platzhalter) bleibt als Code.

## Bausteine

| Datei | Aufgabe |
|---|---|
| `Forms/Templates/*.pdf` | Vorlagen als eingebettete Ressourcen (`NetzeDuisburg.Templates.<Datei>`), kopiert aus `docs/context/netze-duisburg-formulare/` und in ASCII-Dateinamen umbenannt |
| `Forms/NetzeDuisburgTemplates.cs` | Formular → Vorlage/Dateiname |
| `Forms/NetzeDuisburgFormFields.cs` | **alle** Feldnamen je Formular (voll qualifiziert, exakt wie in der PDF) und die Export-Werte der Radio-Gruppen |
| `Forms/PdfFormFiller.cs` | Text/Checkbox/Radio setzen. Unbekannter Feldname, falscher Feldtyp oder unbekannte Radio-Option → `InvalidOperationException` (Vorlagenwechsel fällt sofort auf). Nicht flatten, `NeedAppearances = true`. Werte werden direkt als `/V`/`/AS` geschrieben, ohne Appearance-Rendering, damit PDFsharp im Container keine Schriften braucht; bei gesetzten Textfeldern wird `/AP` entfernt, damit der Viewer neu zeichnet. Texte über `/MaxLen` werden gekürzt und gezählt |
| `Forms/NetzeDuisburgFormGenerator.cs` | Mapping Datenkarte → Felder je Formular |
| `NetzeDuisburgAdapter.cs` | `Validate`, `PrepareAsync` (Paket je Einreichungsart), Option `RequiredAttachments` |

PDFsharp ist bewusst auf **6.1.1** (MIT) festgelegt, siehe [konfiguration.md](../konfiguration.md#netzbetreiber-netzbetreibercode).

## Mantelbogen und Unterschrift

**Mantelbogen für steuerbare Verbrauchseinrichtungen** (Netze Duisburg, Stand 01/2024; Vorlage in `docs/context/netze-duisburg-formulare/`, eingebettet in `Forms/Templates/`). Er wird mit der Netzanmeldung erzeugt (`Mantelbogen_steuerbare_Verbrauchseinrichtung.pdf`), wenn `Wallbox.LeistungKw > Netzbetreiber:NetzeDuisburg:MantelbogenWallboxKw` (Default 4,2). Felder: Objekt = Anlagenadresse; Anschlussnutzer/-nehmer = Anlagenbetreiber (Betreiberadresse); separater Zähler = ja; gewünschtes Messkonzept = „MK 2“; Fachunternehmen = **Fachplaner** mit den Errichterdaten; Bemerkung = Wallbox (Hersteller, Modell, kW, Anzahl, ZEREZ-ID). Ort/Datum bleiben leer. Portal: Upload-Zeile ist Platzhalter (`NetzeDuisburgSelectors.Upload.Formulare[Mantelbogen] = None`); sie gehört nicht zu `CanSubmit`. Ist der Mantelbogen nötig und die Zeile nicht aufgenommen, meldet `ValidateNetzanmeldung` schon vor dem Öffnen des Portals ein fachliches Problem (Portal wird nicht berührt); im DryRun nur eine Warnung im Log, damit die Testläufe weiterlaufen.

**Unterschriftsbild** des Errichters (`Errichter__UnterschriftBildPfad` oder `…Base64`, nie im Repo) wird mit PDFsharp **nur in die Unterschriftsfelder von Errichter/Installateur/Fachplaner** gelegt (`Forms/NetzeDuisburgSignatures.cs`): E.3 (Unterschrift Errichter), E.8 (Unterschrift Anlagenerrichter), Zählerantrag (Installateur, Seite 1), Mantelbogen (Seite 2, Feld „Anschlussnutzer/Beauftragter/Bevollmächtigter“: der Errichter unterschreibt als Bevollmächtigter, Entscheidung Martin 10.12.2026), E.1 (Feld „Unterschrift des Anschlussnehmers“, ebenfalls als Bevollmächtigter, Entscheidung Martin 10.12.2026). **Nicht** in Felder, die nur der Anlagenbetreiber/Anschlussnutzer unterschreibt (E.8, Zählerantrag); E.2 hat keine Unterschrift. Die Rechtecke sind aus den Feldern bzw. Linien der Vorlagen geschätzt und vor Go-live optisch zu prüfen. Fehlt das Bild, bleiben die Felder leer (Warnung beim Start).

## Paket je Einreichungsart

| Einreichung | Formulare | Anhänge aus der Datenkarte |
|---|---|---|
| Netzanmeldung | `E1_Antragstellung.pdf`, `E2_Datenblatt_Erzeugungsanlage.pdf`, `E3_Datenblatt_Speicher.pdf` (nur mit Speicher) | Lageplan, Schaltplan, Datenblatt, Einheitenzertifikat, NA-Schutz-Zertifikat (E.6), Prüfbericht NA-Schutz (E.7, `DocumentKind.NaSchutzPruefbericht`), EVU-Vollmacht – soweit vorhanden |
| Inbetriebnahme | `E8_Inbetriebsetzungsprotokoll.pdf`, `Zaehlerantrag_<n>.pdf` je gewechseltem Zähler, ohne Zählerwechsel genau eine Fertigmeldung | keine |
| Zählerwechsel | – (Zählerantrag geht mit dem E.8, keine eigene Einreichung) | – |

Nicht ausgefüllt und nicht eingebettet: Messkonzept-Auswahlblatt (Auswahl steht als Text in E.2 „Bemerkungen“), E.6 und E.7 (Herstellerdokumente, werden nur beigelegt).

Log: `Formular erzeugt: {Formular}, {GesetzteFelder} Felder gesetzt, {LeereFelder} Felder leer, {GekuerzteFelder} Felder gekürzt` je Formular, `Paket vorbereitet: {Einreichungsart}, {Formulare} Formulare, {Anhaenge} Anhänge`, Warnung `Optionaler Anhang fehlt: {DocumentKind}`. Nie Feldinhalte.

## Prüfung (`Validate`)

| Einreichung | Fachliches Problem (→ HubSpot-Task) |
|---|---|
| Netzanmeldung | Gesamtleistung ≥ 25 kWp (nur kWp, nicht die WR-Leistung; Beschluss 09.11.) · keine Module · keine Wechselrichter · Hauptzählernummer fehlt · Pflichtanhang aus `RequiredAttachments` fehlt (Default EVU-Vollmacht, Übersichtsschaltplan) |
| Inbetriebnahme | Zählernummer fehlt bei Tausch, Ausbau, Kaskaden-Umbau · Zählerbauform fehlt bei Tausch, Neusetzung, Kaskaden-Umbau |

Optionale Anhänge (alle übrigen der Netzanmeldung: Lageplan und Herstellerdokumente haben noch keinen Adapter) → nur Warnung im Log.
Das **Inbetriebnahmedatum** steht nicht in der Datenkarte, sondern am Vorgang. `Validate` bekommt nur die Datenkarte; die Prozesssteuerung startet die Stufe erst mit bekanntem und erreichtem Datum, und zwar nach der MaStR-Registrierung (`MastrRegistered`, seit 19.12.). Fehlt es trotzdem, wirft `PrepareAsync` (technischer Fehler).

## Gemeinsame Werte

- **Name** = Vorname + Nachname des Anlagenbetreibers (Eigentümer) · **Adresse** = Straße + Hausnummer; PLZ + Ort.
- **Adressen (Entscheidung 06.12.2026):** Betreiberadresse (Kundenadresse, ohne Angabe Fallback Anlagenadresse) gilt für Anschlussnehmer/Eigentümer und Anlagenbetreiber (E.1). Die Anlagenadresse gilt für die Anlagenanschrift (alle Formulare), den Zählerstandort und den Anschlussnutzer (Zählerantrag). Der Name des Anschlussnutzers ist der Name des Anlagenbetreibers (Eigentümer).
- Zahlen deutsch formatiert ohne Einheit (`0.##`, Einheit steht im Formular), Datum `dd.MM.yyyy`.
- Keine Unterschrift in diesem Feature.

## E.1 Antragstellung

| Feld | Quelle / Festwert |
|---|---|
| Anlagenanschrift: Vorname, Name / Straße, Hausnummer / PLZ, Ort | Betreiber-Name, Anlagenadresse |
| Anlagenanschrift: Telefon, E-Mail | Betreiber Telefon, E-Mail („Telefon, E-Mail“) |
| Anschlussnehmer/Eigentümer: Name, Straße, PLZ/Ort, Kontakt | Betreiber-Name, **Betreiberadresse** (Fallback Anlagenadresse), Betreiber Telefon/E-Mail |
| Anlagenbetreiber: Name, Straße, PLZ/Ort, Kontakt | wie Anschlussnehmer |
| Anlagenerrichter: Firma / Ort / Eintragungsnummer bei Netzbetreiber | `Errichter.Firma` / `.Ort` / `.Eintragungsnummer` |
| Anlagenart: Neuerrichtung bzw. Erweiterung | `Installationsart` |
| Lageplan beigefügt | nur wenn Lageplan in der Datenkarte |
| Datenblatt für EZA beigefügt | immer (E.2 wird erzeugt) |
| Einheitenzertifikate liegen vor | nur wenn Einheitenzertifikat in der Datenkarte |
| Zertifikat für NA-Schutz beigefügt | nur wenn NA-Schutz-Zertifikat in der Datenkarte |
| Übersichtsschaltplan ab NAP beigefügt | nur wenn Schaltplan in der Datenkarte |
| Geplanter Inbetriebsetzungstermin | `Installationstermin` |
| Datum, Ort | „Ort der Anlage, Antragsdatum“: Eintritt der aktuellen Revision in `NetzbetreiberResolved` (Europe/Berlin), stabil bei erneutem Erzeugen, siehe „Nachträge und erneutes Erzeugen“ |

Bewusst leer: Anlagenart Rückbau · Anmeldevordruck „Anmeldung zum Netzanschluss“ (nicht Teil des Pakets) · Zertifikat Leistungsflussüberwachung (nicht erforderlich). Unterschrift des Anschlussnehmers: Bild des Errichters als Bevollmächtigter (10.12.), kein Text.

## E.2 Datenblatt Erzeugungsanlage

| Feld | Quelle / Festwert |
|---|---|
| Anlagenanschrift (3 Felder) | Betreiber-Name, Anlagenadresse |
| Energieart: Sonne | ja |
| Erzeugungseinheiten: Hersteller / Typ / Anzahl baugleicher Einheiten | **erster** Wechselrichter: Hersteller / Modell / Anzahl |
| EZA: Max. Wirkleistung (kW) | Summe WR-Leistung (`WechselrichterLeistungKw`) |
| EZA: Max. Scheinleistung (kVA) | Summe `ScheinleistungKva` × Anzahl, **nur wenn für alle WR bekannt** (Katalog oder Datenblatt, [datenblatt-werte.md](datenblatt-werte.md)), sonst leer |
| Netzeinspeisung | nur wenn alle WR dieselbe Phasenzahl aus dem Katalog haben: 1 → 1-phasig, 2 → 2-phasig, 3 → **Drehstrom** (dreiphasiger Umrichter; „3-phasig“ steht für drei einphasige Einheiten). Sonst leer |
| Inselbetrieb vorgesehen? | ja (Dataflow) |
| Motorischer Anlauf vorgesehen? | nein (Dataflow) |
| Überschusseinspeisung? / Volleinspeisung? | aus `Einspeiseart`: Teileinspeisung → Überschuss ja, Voll nein; Volleinspeisung → umgekehrt |
| Blindleistungskompensationsanlage: nicht vorhanden | ja (Dataflow „Blindleistung = nicht vorhanden“) |
| Bemerkungen (1) | Messkonzept, z. B. „Messkonzept MK 2 gem. Netze-Duisburg-Messkonzepte 2026“ |
| Bemerkungen (2)–(4) | weitere WR-Typen „Weitere Erzeugungseinheit: Hersteller Modell, Anzahl n“; was nicht passt, steht mit „; “ in Zeile 4 |

Messkonzept-Zuordnung (neutraler Wert der Datenkarte → Netze-Duisburg-Katalog 2026):

| Datenkarte (`NabDataCard.Messkonzept`) | Netze Duisburg |
|---|---|
| Volleinspeisung – Erzeugungszähler | MK 1 |
| Überschusseinspeisung – Zweirichtungszähler | MK 2 |
| Kaskade – Zweirichtungs- + Erzeugungszähler | MK 3 (Annahme: Erzeugungszähler Z2 für den Selbstverbrauch) |
| Überschuss + separater Zähler steuerbare Verbrauchseinrichtung (§ 14a) | MK 8 |
| Sonstiges (siehe Bemerkung) | „Messkonzept: <Bemerkung>“ |
| unbekannter Wert | „Messkonzept: <Wert>“ |

Bewusst leer: Energieart Wind/Wasser/Sonstige · BHKW-Felder · Blindleistungskompensation „vorhanden mit“, Stufen, kleinste Stufe, Verdrosselungsgrad.

## E.3 Datenblatt Speicher (nur mit Speicher)

| Feld | Quelle / Festwert |
|---|---|
| Anlagenanschrift (3 Felder) | Betreiber-Name, Anlagenadresse |
| Anlagenerrichter: Firma, Ort | `Errichter.Firma`, `Errichter.PlzOrt` (sonst `.Ort`) |
| Speichersystem: Hersteller/Typ / Anzahl | `Speicher.Hersteller Speicher.Modell` / 1 (die Datenkarte kennt genau einen Speicher) |
| AC-gekoppelt / DC-gekoppelt | `Speicher.Kopplung` (Katalog, sonst Datenblatt), nur wenn bekannt |
| Anschluss: Nutzbare Speicherkapazität (kWh) | `Speicher.NutzbareKapazitaetKwh` (Datenblatt) |
| Anschluss: Inselnetz bildendes System | angehakt bei `Speicher.Inselnetzfaehig = true` (Datenblatt) |
| Anschluss: Wechselstrom / Drehstrom | Phasen des Speicher-Umrichters (Datenblatt): 1 → Wechselstrom, 3 → Drehstrom; sonst leer. Ersetzt die Dataflow-Regel „AC → Wechselstrom, DC → Drehstrom“ |
| Umrichter: Hersteller/Typ, Anzahl | `UmrichterHersteller UmrichterTyp` (Datenblatt), Anzahl 1 nur wenn der Umrichter genannt ist |
| Umrichter: Verschiebungsfaktor, Scheinleistung, Wirkleistung, Bemessungsstrom | `Speicher.Verschiebungsfaktor`, `ScheinleistungKva`, `WirkleistungKw`, `BemessungsstromA` (Datenblatt) |
| Allpolige Trennung vom Netz bei Netzersatzbetrieb | ja (Dataflow) |
| NA-Schutz nach VDE-AR-N 4105 vorhanden | ja (Dataflow) |
| Anschlusskonzept: Nummer der Abbildung | 8 (Dataflow) |
| Übersichtsschaltplan beigefügt | nur wenn Schaltplan in der Datenkarte |
| Verwendete Primärenergieträger | Sonne |
| Energie des Speichersystems wird nicht vom Netz bezogen … | ja (Dataflow) |
| Nachweise: Einheitenzertifikate liegen vor | nur wenn Einheitenzertifikat in der Datenkarte |
| Einspeisemanagement: Ferngesteuert | nein (Dataflow) |
| dauerhaft auf % begrenzt / ja | 60 / ja (Dataflow) |
| Nachweis Errichter: Ausweis-Nr / bei Netzbetreiber | `Errichter.Eintragungsnummer` / `Errichter.EingetragenBeiNetzbetreiber` |

Errichter Straße sowie Telefon, E-Mail (Feld „Telefon, E-Mail“) kommen aus `Errichter.Strasse` / `.Telefon` / `.Email` (aus der Instanz-Konfiguration; leer = Feld bleibt leer). Die Instanz-Kontaktdaten gelten nur für den Errichter der Instanz oder einen Deal-Override mit derselben Firma (getrimmt, Groß/klein egal); bei einer fremden Firma am Deal bleiben Straße, PLZ/Ort, Telefon und E-Mail leer.

Bewusst leer: Wechselstrom L1/L2/L3 (Außenleiter) · Datenblattfelder, die das Datenblatt nicht nennt · Primärenergieträger getrennt erfasst, Einspeisevergütungen korrekt erfasst (nicht im Dataflow) · Ferngesteuert ja · Bemerkungen · Unterschrift Errichter, Ort/Datum.

## E.8 Inbetriebsetzungsprotokoll

| Feld | Quelle / Festwert |
|---|---|
| Anlagenanschrift (3 Felder) | Betreiber-Name, Anlagenadresse |
| Anlagenerrichter: Firma, Ort | `Errichter.Firma`, `Errichter.PlzOrt` (sonst `.Ort`) |
| Max. Wirkleistung (kW) | Summe WR-Leistung, wie in E.2 (Übereinstimmung E.2/E.8) |
| Max. Scheinleistung (kVA) | wie E.2 (nur wenn für alle WR bekannt) |
| Modulleistung (kWp) | `GesamtleistungKwp` (Dataflow „installierte kWp“) |
| Übereinstimmung von E.2 und E.3 mit Anlagenaufbau | ja |
| Abrechnungsmessung: Vorinbetriebsetzung & Inbetriebsetzungsprüfung | ja |
| Einheitenzertifikate vorhanden? | ja |
| Zertifikat für Leistungsflussüberwachung am NAP | nein (Dataflow „Leistungsüberwachung = Nein“) |
| Zertifikat für NA-Schutz vorhanden | ja |
| Integrierter NA-Schutz: eingestellter Wert U> (V) | `WechselrichterPosition.UGroesserV` (Datenblatt), nur wenn alle WR denselben Wert haben |
| Drosselung auf 70 % im Umrichter | ja (Dataflow „Drosselung = Ja“) |
| Energieflussrichtungssensor – Funktionstest bestanden | ja |
| Datum der Inbetriebsetzung | `AnmeldeProcess.Inbetriebnahmedatum` |

Bewusst leer:
- Errichter Straße, Telefon, E-Mail: aus der Instanz-Konfiguration wie bei E.3 (leer, wenn nicht konfiguriert oder bei fremder Firma am Deal).
- Integrierter NA-Schutz: Dataflow „ja“, das Formular fragt nur den eingestellten Wert U> ab; leer, wenn das Datenblatt ihn nicht nennt oder die Wechselrichter verschiedene Werte haben.
- Zentraler NA-Schutz (Wert U>, Auslösetest, Ruhestromprinzip) – integrierter NA-Schutz.
- Zertifizierte technische Steuerung 70 %, fernsteuerbare Leistungsreduzierung (E.3: ferngesteuert nein).
- **Ab Abschnitt „Symmetrie“ (offen, Martin klärt):** Symmetriebedingung (dreiphasiger Umrichter, Aufteilung L1–L3 vorhanden/neu, Symmetrieeinrichtung), Blindleistungsverfahren (Q(U), cos φ(P), fester cos φ + Wert), TF-Sperren (gefordert ja/nein, eingebaut, Prüfprotokoll), PAV,E-Überwachung (Funktionstest, eingestellte Wirkleistung).
- Unterschrift Anlagenbetreiber, Unterschrift Anlagenerrichter, Ort/Datum.

## Zählerantrag (Antrag auf Zählermontage – Netznutzung Strom)

Ein Antrag je **gewechseltem** Zähler der Datenkarte (Tausch, Ausbau, Neusetzung, Kaskaden-Umbau; Vorgabe im Formular). Zähler ohne Wechsel bekommen keinen eigenen Antrag. Wird gar kein Zähler gewechselt, entsteht genau **eine Fertigmeldung/Inbetriebsetzung** für die Anlage (`Zaehlerantrag_1.pdf`). Feldnamen der Vorlage sind teils irreführend (`Stromlieferant_2` = Installateur); die Lage im Formular steht in `NetzeDuisburgFormFields.Zaehlerantrag`. Radio-Export-Werte über Tooltips und Lage der Widgets ermittelt.

| Feld | Quelle / Festwert |
|---|---|
| Auftrag (Radio) | aus `Zaehler.Wechseltyp`: Tausch Zweirichtungszähler → 4 Zählerwechsel · Kaskaden-Umbau → 4 Zählerwechsel (Annahme, kein eigener Auftrag) · Ausbau → 3 Zählerausbau · Neusetzung → 2 Zählereinbau · kein Zähler gewechselt → 1 Fertigmeldung/Inbetriebsetzung |
| Auszuwechselnder Zähler / Zählernummer Ausbau | `Zaehlernummer` beim Zählerwechsel bzw. Ausbau |
| Bemerkungen des Installateurs (`Stromlieferant`) | immer „PV-Anlage <kWp> kWp – Netzanmeldung Erzeugungsanlage“; bei der Fertigmeldung zusätzlich „; Hauptzähler <Hauptzählernummer>“ (das Formular hat dort kein Feld für die Zählernummer). Dasselbe im Kommentarfeld des Portals (Selektor `Anlage.Kommentar` noch Platzhalter) |
| Grundstückseigentümer | Betreiber-Name |
| Zählerstandort Straße / PLZ, Ort | Anlagenadresse |
| Lage der Verbrauchsstelle | `LageVerbrauchsstelle`, `BezeichnungVerbrauchsstelle` (Fertigmeldung: leer) |
| Einbauort | `Einbauort` (Fertigmeldung: leer) |
| Anschlussnutzer Name / Adresse / PLZ, Ort / E-Mail / Telefon | Betreiber-Name (Eigentümer), **Anlagenadresse**, Betreiber E-Mail, Telefon |
| Gewünschte Messeinrichtung (Radio `Zaehler`) | nur wenn ein Zähler gesetzt wird (Tausch, Neusetzung, Kaskade): 3-Punkt → 2 Zweirichtungszähler 3-Punkt · eHZ → 8 eHZ Zweirichtungszähler. **Nicht** beim MK-8-Zusatzzähler (siehe unten) |
| Messebene (Radio `NSP`) | 1 Niederspannung |
| Absicherung im vorhandenen HAK 3x … A | `NhSicherungAmpere` (Default 63) |
| Es handelt sich um (Radio `WIB`) | Ausbau → 7 Zusammenlegung · sonst bei `Installationsart.Erweiterung` → 6 Erweiterung · sonst 5 „Eine Anlage kann in Betrieb gehen“ |
| Nutzungsart (Radio `HH`) | 6 Eigenerzeugung – nicht beim Ausbau und nicht beim MK-8-Zusatzzähler |
| maximale erzeugte Leistung kW/kWp (`eegPeak`) | `GesamtleistungKwp` – nicht beim Ausbau und nicht beim MK-8-Zusatzzähler |

**MK 8** (Messkonzept „Überschuss + separater Zähler steuerbare Verbrauchseinrichtung (§ 14a)“): Der neu gesetzte Zähler (`Neusetzung`) gilt als Zusatzzähler der steuerbaren Verbrauchseinrichtung. Messeinrichtung, Nutzungsart und Peakleistung bleiben dort leer, bis mit Michael geklärt ist, was einzutragen ist (z. B. Drehstromzähler, Wärmepumpe/Ladepunkt).

**Zu bestätigen mit Michael:** MK-8-Zusatzzähler (Erkennung über `Neusetzung` und Werte) · MK 1 (Volleinspeisung) und MK 3 (Kaskade): welche Messeinrichtung (Erzeugungs- bzw. Einrichtungszähler statt Zweirichtungszähler)? · Ausbau als „Zusammenlegung“ · „Erweiterung“ bei Erweiterung einer Bestandsanlage · Fertigmeldung mit Hauptzählernummer in den Bemerkungen.

Bewusst leer: intelligentes Messsystem · Wandlergröße (die Vorlage hat „5“ als Sekundärstrom vorbelegt) · Leistungsbedarf, Jahresverbrauch · installierte Gesamtleistung vorhanden/neu · Versorgung aus, Art der Maßnahme, Messstellenbetreiber · Art des Gewerbes · erwartete Jahreseinspeisung · Bemerkungen des Installateurs (außer Fertigmeldung), Installateur, Terminwunsch · Ort/Datum, verantwortliche Fachkraft, Unterschriften.

Hinweis: Die Feldschrift (`/DA`) einiger Felder im Zählerantrag verweist auf eine Schrift, die die Vorlage nicht mitliefert. Viewer, die wegen `NeedAppearances` neu zeichnen, nehmen eine Ersatzschrift (xpdf meldet „Unknown font in field's DA string“). Darstellung vor Go-live prüfen (siehe „Offen“).

## Nachträge und erneutes Erzeugen

- Fehlende oder falsche Werte werden **in der Datenkarte** nachgetragen (HubSpot bzw. Reonic), nicht im PDF. Die Felder bleiben zwar editierbar, aber jedes erneute Erzeugen (Retry, Wechsel DryRun → Review, Neueinreichung) baut die Formulare aus der Datenkarte neu und überschreibt Änderungen im PDF.
- Damit ein neu erzeugtes Formular dem archivierten gleicht, ist das E.1-Datum stabil: Eintritt der aktuellen Revision in `NetzbetreiberResolved` (ein Resume nach Blockade zählt nicht), ohne solchen Übergang der Anlagezeitpunkt des Vorgangs. Die anderen Formulare enthalten kein Erzeugungsdatum (E.8: Inbetriebnahmedatum des Vorgangs).

## Versand über das Portal

Code: `Channels/Portal/`. Umfang: nur die **Netzanmeldung**; die Fertigmeldung (E.8) im Portal ist ein eigenes Feature (Probelauf: Warnung und übersprungen; Versand: `SubmissionNotSentException`).

| Datei | Aufgabe |
|---|---|
| `NetzeDuisburgPortalChannel.cs` | `ISubmissionChannel`: `RehearseAsync` (DryRun-Probelauf) und `SendAsync` (Review/Live) → `NetzeDuisburgPortalFlow` |
| `NetzeDuisburgPortalFlow.cs` | Ablauf ohne Browser-Details, mit einer Fake-Sitzung testbar |
| `NetzeDuisburgPortalSession.cs` | Schnittstelle `INetzeDuisburgPortalSession` (Login, Antrag anlegen, Seiten füllen, Upload, Entwurf, Absenden, Screenshot), Basis `NetzeDuisburgPortalSession` mit der Absenden-Sperre, `INetzeDuisburgPortalSessionFactory` |
| `PlaywrightNetzeDuisburgPortalSession.cs` | Playwright-Implementierung (headless Chromium je Lauf, `de-DE`), Klickstrecke nach der codegen-Aufzeichnung |
| `NetzeDuisburgSelectors.cs` | **alle** Selektoren zentral (`PortalLocator`: Rolle + Name, Text oder CSS; leer = nicht aufgenommen), Optionstexte, Timeouts, `CanRehearse`/`CanSubmit` |
| `NetzeDuisburgPortalFields.cs` | Feldzuordnung Datenkarte → `PortalApplication` ohne Browser, `PortalDataException` bei fehlenden Pflichtwerten |

Referenz der Klickstrecke: [AufzeichnungAnmeldungDuisburg.cs](../context/netze-duisburg-formulare/AufzeichnungAnmeldungDuisburg.cs) (codegen 08.12.2026, bereinigt, wird nicht kompiliert).

**Ablauf**

- Vor dem Login (Probelauf und Versand), zuerst: Feldzuordnung `NetzeDuisburgPortalFields.Map(card)`. Fehlen Pflichtwerte (Anlagenadresse bzw. Betreiberadresse: PLZ/Straße/Hausnummer; Errichter: PLZ aus `PlzOrt`, Straße/Hausnummer aus `Strasse`, Ansprechperson Vor-/Nachname), bricht der Lauf mit `PortalDataException` ab – die Meldung nennt nur Feldnamen. Im Probelauf `AutomationException` (Retry, dann blockiert, Mail an Martin), im Versand `SubmissionNotSentException`. Das Portal wird nicht berührt. Debug-Log: Namen der leeren Felder.
- Danach, ebenfalls vor dem Login: alle Anhänge der Datenkarte über `IDocumentContentResolver` laden. Ein zu großer Anhang (`DocumentTooLargeException`) bricht mit der Meldung „Anhang zu groß“ (Dokumentart, Quelle, Limit; nie Dateiname) ab, bevor das Portal berührt wird: im Probelauf `AutomationException`, im Versand `SubmissionNotSentException`. Ein nicht abrufbarer Anhang (`DocumentUnavailableException`, z. B. abgelaufene signierte URL) bleibt technisch (Retry). Hinweis: Für Kanäle gibt es keinen Weg, ein fachliches Problem als HubSpot-Task zu melden (fachliche Prüfungen laufen nur über `INetzbetreiberAdapter.Validate`); „Anhang zu groß“ ist deshalb ein technischer Fehler mit eindeutiger Meldung im technischen Log.
- Fehlermeldungen der Klickstrecke tragen nie die innere Browser-/Sitzungs-Exception (deren Meldung kann Seiteninhalte mit personenbezogenen Daten enthalten), sondern Schritt und Exception-Typname.
- Probelauf (DryRun): Login → Kachel „Anmeldung PV-Anlagen bis 25 kW“ → Weiter → Seite Anlage → Weiter → Dialoge Anschlussnehmer, Anlagenbetreiber, Anlagenerrichter → Weiter → Upload (erzeugte Formulare aus dem Paket, vorab geladene Anhänge) → Weiter → „Speichern & beenden“ (Entwurf). „Antrag auf Zählermontage“ wird nie angeklickt (Zählermontage läuft mit dem E.8). Rückgabe: Entwurfsnummer, solange nicht aufgenommen `null`. Eine Datei ohne bekannte Upload-Zeile wird im Probelauf übersprungen (Warnung „Upload übersprungen: keine Portalzeile für {Formular}/{Dokumentart}“, ohne Dateiname); im Versand ist das ein Fehler vor dem Absenden. Das Formular einer erzeugten Datei ergibt sich aus ihrem festen Dateinamen (`NetzeDuisburgTemplates.FormOf`). Jeder Fehler → `AutomationException` (technisch: Retry, dann blockiert), Ledger bleibt `DryRun`. Doppelte Entwürfe bei wiederholten DryRuns sind akzeptiert (Beschluss 06.12.).
- Versand (Review nach Freigabe, Live): dieselbe Strecke ohne Entwurf, dann Absenden; Vorgangsnummer → `ExternalReference`. Fehler **vor** dem Absenden-Klick (inkl. Sitzung öffnen, Abbruch, Absenden-Schaltfläche nicht gefunden) → `SubmissionNotSentException` (gefahrlos wiederholbar). Fehler **beim oder nach** dem Klick (z. B. keine Vorgangsnummer) → `AutomationException`; der Ledger bleibt auf `Sending` und meldet den Versand als „unklar“ (manuelle Prüfung). Das Schließen des Browsers nach dem Absenden kann den Versand nicht mehr „unklar“ machen (Fehler dort nur Warnung).
- Die Datenkarte reist im `ApplicationPackage` mit (`DataCard`, als personenbezogen markiert; Paket nie loggen).

**Absenden-Sperre (doppelt)**

1. Nur `NetzeDuisburgPortalFlow.SendAsync` ruft den Absenden-Schritt auf; der Probelauf kennt ihn nicht.
2. `NetzeDuisburgPortalSession.SubmitAsync` wirft `InvalidOperationException`, solange `SubmitAllowed` nicht gesetzt ist. `AllowSubmit()` ruft nur `SendAsync` auf, direkt vor dem Klick.

**Stand 08.12.2026: Probelauf möglich, Absenden gesperrt.** Die Klickstrecke ist aus der codegen-Aufzeichnung übernommen; was die Aufzeichnung nicht zeigt, ist ein Platzhalter (`// Nachaufnahme`). Die Freigaben stehen in `NetzeDuisburgSelectors`:
- `CanRehearse` (heute `true`): alle Selektoren bis einschließlich „Speichern & beenden“ gesetzt. Ist er `false`, loggt `RehearseAsync` die Warnung „Portal-Probelauf übersprungen: Klickstrecke noch nicht aufgenommen“ und gibt `null` zurück.
- `CanSubmit` (TEMPORÄR `false`): zusätzlich Absenden-Button, Vorgangsnummer, alle Upload-Zeilen (Formulare und jede Anhangsart der Netzanmeldung inkl. Default-Pflichtanhänge) und alle Optionstexte (Einspeisung, Messkonzept, Anrede Herr **und** Frau, jede Rechtsform der Liste). Solange `false`, wirft `SendAsync` `SubmissionNotSentException` (nichts versendet, Ledger `Failed`), ohne das Portal zu öffnen.
- `PortalUser`/`PortalPassword` sind Pflicht, sobald `CanRehearse` gilt und `Channel=Portal` ist – schon der DryRun-Probelauf meldet sich an. Ohne Zugangsdaten bricht der Start ab.
- Leere Optionstexte (Einspeisung, Messkonzept, Anrede „Frau“, Rechtsformen außer „GmbH“) überspringen die Auswahl (Debug-Log mit Feldname); der Probelauf läuft weiter.

**Robustheit:**
- Generierte UI5-IDs werden über ihre Endung gesucht (`[id$='--userName-inner']`, `[id$='--PasswordInput-inner']`, `[id$='--streetInput-inner']`); Labels aus der Aufzeichnung mit `Exact` (Weiter, Anmeldung, Zählernummer, Vorname, Nachname, Telefonnummer, E-Mail, Firma).
- Hausnummer: Sie hat nur eine generierte ID. Nach Tab aus der Straße muss genau ein `input` im Scope fokussiert sein, und es darf nicht das Straßenfeld sein; dann `Fill` und Kontrolle des Eingabewerts (ohne Wert im Log). Sonst Fehler mit Feldname.
- Nach „PLZ / Ort“ drückt die Sitzung Tab (das Portal lädt den Ort nach) und wartet auf das Straßenfeld.
- Personen-Dialoge: Felder nur im geöffneten Dialog suchen (dieselben Labels stehen mehrfach im DOM); Dialog = sichtbarer Dialog mit „Übernehmen“, bei mehreren der oberste.
- Warten auf UI5: „networkidle“ greift in der SPA nicht. Die Sitzung wartet per `WaitForFunction`, bis kein Busy-Indikator sichtbar ist (`#sapUiBusyIndicator`, `.sapUiLocalBusyIndicator`, Selektor in `NetzeDuisburgSelectors.BusyIndicators`) und – falls vorhanden – `sap.ui.getCore().getUIDirty()` `false` ist. Zeitüberschreitung: Debug-Log, weiter.
- Nach jedem „Weiter“ wartet die Sitzung auf ein Element der Zielseite: Seite Anlage („Adresse manuell eingeben“), Personen (Tabelle „Anschlussnehmer (Eigentümer)“), Upload (Datei-Inputs der Upload-Tabelle), letzte Seite („Speichern & beenden“). Nach „Speichern & beenden“ muss der Button verschwinden, sonst technischer Fehler.
- Absenden: Fehler vor dem Klick (Playwright-Fehler, `TimeoutException`, Abbruch, fehlende Selektoren) → `SubmissionNotSentException` (`IsSafelyNotClicked`); alles andere bleibt „unklar“.
- Timeouts zentral in `NetzeDuisburgSelectors` (Aktion 30 s, UI5-Busy 15 s, Absenden-Button 15 s).

**Screenshots** je Portalseite nach dem Ausfüllen (`…-seite-1-anlage`, `-seite-2-personen`, `-seite-3-upload`, Dateiname enthält Einreichungsschlüssel und Seitennummer), nach dem Upload, nach Entwurf/Absenden und bei Fehlern, nur wenn `Netzbetreiber:NetzeDuisburg:ScreenshotDirectory` gesetzt ist (Volume). Sie enthalten Kundendaten: nie ins Log, nie in Fehlermeldungen; dort steht nur die Screenshot-ID (Zeit, Einreichungsschlüssel, Schritt). Sie gehen derzeit auch nicht als Anhang in die Alarm-Mail.

**Feldzuordnung Portal ← Datenkarte** (`NetzeDuisburgPortalFields`, Beschlüsse 06.12. und 08.12.2026):

| Portal (Seite/Dialog → Feld) | Datenkarte | Hinweis |
|---|---|---|
| Anlage → „Adresse manuell eingeben“ | – | immer gewählt |
| Anlage → Zählernummer | `Hauptzaehlernummer` | |
| Anlage → PLZ / Ort, Straße, Hausnummer | `Anlagenadresse` | Pflicht |
| Anlage → Einspeisung | `Einspeiseart` → Optionstext | Optionstexte: Nachaufnahme |
| Anlage → Erzeugungsleistung in kW | `WechselrichterLeistungKw` | Pflicht (fehlt/0 → Pflichtfehler). Wechselrichter-Leistung, nicht kWp; `de-DE`, ohne überflüssige Nachkommastellen (11 → „11“, 9,6 → „9,6“). Die 25-kW-Prüfung bleibt auf kWp |
| Anlage → Messkonzept | `Messkonzept` → Katalognummer (`NetzeDuisburgMesskonzepte`, wie E.2) → Optionstext | unbekannt oder „Sonstiges“ → keine Auswahl; Optionstexte: Nachaufnahme |
| Anschlussnehmer (Eigentümer) → Anrede, Vorname, Nachname, Telefonnummer, E-Mail | `Anlagenbetreiber` | Anrede „Herr“ (aufgenommen), „Frau“ (Nachaufnahme), sonst keine Auswahl |
| Anschlussnehmer → PLZ / Ort, Straße, Hausnummer | `Betreiberadresse`, sonst `Anlagenadresse` | wie E.1; Pflicht |
| Anlagenbetreiber → alle Felder | wie Anschlussnehmer | |
| Anlagenerrichter → Firma | `Errichter.Firma` | |
| Anlagenerrichter → Rechtsform | Ende von `Errichter.Firma` | längste passende Endung aus `GmbH & Co. KG`, `GmbH`, `UG (haftungsbeschränkt)`, `UG`, `AG`, `KG`, `OHG`, `GbR`, `e.K.`; keine → keine Auswahl. Optionstext heute nur für „GmbH“ aufgenommen, Rest Nachaufnahme |
| Anlagenerrichter → Anrede, Vorname, Nachname | `Errichter:AnsprechpartnerAnrede/-Vorname/-Nachname` | Vor- und Nachname Pflicht |
| Anlagenerrichter → Telefonnummer, E-Mail | `Errichter:Telefon`, `Errichter:Email` | |
| Anlagenerrichter → PLZ / Ort | führende 5 Ziffern aus `Errichter:PlzOrt` | Pflicht; Format „PLZ Ort“ |
| Anlagenerrichter → Straße, Hausnummer | `Errichter:Strasse` | Hausnummer = letztes Token mit Ziffer am Ende, mit Zusatz (`12a`, `12 a`, `12-14`); „Straße des 17. Juni 5“ → „Straße des 17. Juni“ / „5“. Mit Komma (z. B. „Werkstraße 5, Halle 3“) keine Hausnummer → Pflichtfehler. Pflicht |
| Upload → Zeile 1 / Zeile 2 | E.1 / E.2 aus dem Paket | Datei-Input per Zeilenindex in der Upload-Tabelle (`input[type=file][id*=-__table][id$=-1-fu]`), muss eindeutig sein; weitere Zeilen (E.3, Anhänge): Nachaufnahme |
| Antrag auf Zählermontage | – | nie gewählt |

**Checkliste Nachaufnahme** (codegen mit **Testdaten**, danach Login und Passwort in der Aufzeichnung bereinigen):
- [ ] Optionstexte „Einspeisung“ (Teileinspeisung/Überschuss, Volleinspeisung)
- [ ] Optionstexte „Messkonzept“ für MK 1, MK 2, MK 3, MK 8
- [ ] Optionstexte „Anrede (Titel)“ (Herr ist aufgenommen, „Frau“ fehlt)
- [ ] Optionstexte „Rechtsform“ für alle Einträge der Liste (nur „GmbH“ ist aufgenommen)
- [ ] Beschriftung aller Upload-Zeilen (Zeile 0 und Zeile 4 sind unklar, E.3, Lageplan, Schaltplan, Datenblätter, Einheiten-/NA-Schutz-Zertifikat, Prüfbericht, EVU-Vollmacht) – jede Anhangsart der Netzanmeldung inkl. Pflichtanhänge braucht eine Zeile
- [ ] Upload-Zeilen über ihre Beschriftung statt über den Zeilenindex suchen (heute Index 1 = E.1, 2 = E.2)
- [ ] Login-Fehlermeldung aufnehmen (falsches Passwort), damit ohne Retry blockiert wird – sonst Sperrgefahr des Portal-Zugangs durch Hangfire-Retries
- [ ] Feld „Hausnummer“ (Label, falls vorhanden)
- [ ] Speicher-Angaben (in der Aufzeichnung nicht zu sehen – fragt das Portal sie ab oder nur über E.3?)
- [ ] Entwurfsnummer nach „Speichern & beenden“
- [ ] Absenden-Button und Anzeige der Vorgangsnummer

**Zugangsdaten:** `Netzbetreiber__NetzeDuisburg__PortalUser` / `__PortalPassword` (nur ENV), siehe [konfiguration.md](../konfiguration.md#netzbetreiber-netzbetreibercode).

## Offen

- Datenblattwerte sind umgesetzt ([datenblatt-werte.md](datenblatt-werte.md)); offen bleibt die Prüfung der KI-Werte an echten Datenblättern.
- Unterschrift (Bild von Michael) für E.1, E.3, E.8, Zählerantrag.
- Errichter Straße/Telefon/E-Mail (E.3, E.8): Werte liefert Martin; bis dahin bleiben die Felder leer.
- Abgelaufene signierte URLs der Anhänge (Reonic-Katalog/-Checkliste, HubSpot-Dateien): heute technischer Fehler mit Retry; solange die Datenkarte nicht neu aggregiert wird, bleibt die URL abgelaufen und jeder Retry scheitert. Offen: URLs vor dem Upload neu holen oder als fachliches Problem melden.
- E.8 ab „Symmetrie“, Vorgaben aus der Einspeisezusage (Blindleistungsverfahren, TF-Sperren).
- **Versand nach Freigabe:** ob die archivierten (geprüften) Dokumente oder neu erzeugte gesendet werden, entscheidet das Versandkanal-Feature.
- **Darstellung vor Go-live prüfen** in macOS-Vorschau, Chrome und der HubSpot-Vorschau (Felder ohne `/AP`, Darstellung über `NeedAppearances`); ggf. Appearances mit eingebetteter Schrift erzeugen.
- Gekürzte Texte (`/MaxLen`, z. B. Zählernummer 14 Zeichen): Anzahl steht im Log (`GekuerzteFelder`); ggf. als fachliches Problem melden.
- **Mit Michael klären:**
  - Messkonzept MK 3 für „Kaskade“ und „Drehstrom“ für dreiphasige WR (E.2).
  - Bedeutung „Kaskaden-Umbau“ (heute: Zählerwechsel mit Zweirichtungszähler).
  - Zählerantrag: MK 8, MK 1/MK 3, Ausbau/Erweiterung (siehe Abschnitt Zählerantrag); Anhänge zur Inbetriebnahme (z. B. Installateurausweis, wenn nicht bei ND eingetragen).
  - Wallbox > 4,2 kW Ladeleistung → Mantelbogen: umgesetzt (siehe Abschnitt „Mantelbogen und Unterschrift“); offen: Portal-Upload-Zeile, Anlage Ladeeinrichtungen (nur zusammen mit dem Mantelbogen gültig, nicht befüllt).
  - E.2 „Inselbetrieb vorgesehen = ja“ (Dataflow) auch bei Anlagen ohne Speicher bzw. Notstrom?
  - E.8 „Drosselung auf 70 % im Umrichter“ vs. E.3 dauerhafte Begrenzung auf 60 %.
- Portal (Beschluss 09.11.: immer Portal): Nachaufnahme laut Checkliste (danach `CanSubmit`); manueller DryRun mit Martin gegen das echte Portal (Endungs-Selektoren, Anrede Pflicht?); Inbetriebnahme/Fertigmeldung über das Portal; Aufräumen alter Screenshots; Lageplan-Adapter.
