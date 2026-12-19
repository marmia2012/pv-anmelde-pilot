using System.Globalization;
using Microsoft.Extensions.Logging;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Submission;
using F = PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms.NetzeDuisburgFormFields;

namespace PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms;

/// <summary>
/// Füllt die Netze-Duisburg-Formulare aus der NAB-Datenkarte. Nur Werte aus der Datenkarte und die Festwerte laut
/// Dataflow (<c>docs/context/04-dataflow-feldmapping.md</c>) sowie die Datenblattwerte der Datenkarte (leer, wenn unbekannt). Unterschriften und der E.8-Abschnitt
/// ab „Symmetrie“ bleiben leer. Mapping je Feld: <c>docs/konzept/netze-duisburg-adapter.md</c>.
/// </summary>
/// <remarks>Geloggt werden nur Formularname und Anzahl der Felder, nie Inhalte.</remarks>
public sealed class NetzeDuisburgFormGenerator(ILogger<NetzeDuisburgFormGenerator> logger, ErrichterSignature? signature = null)
{
    public const string PdfContentType = "application/pdf";

    /// <summary>Abbildung im FNN-Hinweis „Anschluss und Betrieb von Speichern am Niederspannungsnetz“ (Dataflow: 8).</summary>
    public const string Anschlusskonzept = "8";

    /// <summary>Dauerhafte Begrenzung der Einspeiseleistung in % (Dataflow: 60).</summary>
    public const string DauerhafteBegrenzungProzent = "60";

    public const string Primaerenergietraeger = "Sonne";

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>E.1 Antragstellung. <paramref name="attachments"/> steuert die Beilagen-Checkboxen, <paramref name="antragsdatum"/> ist ein stabiler Stichtag des Vorgangs.</summary>
    public GeneratedDocument CreateE1(NabDataCard card, IReadOnlyCollection<DocumentKind> attachments, DateOnly antragsdatum) =>
        Fill(NetzeDuisburgForm.E1, form =>
        {
            var betreiber = card.Anlagenbetreiber;
            var adresse = card.Anlagenadresse;
            var betreiberadresse = card.Betreiberadresse ?? card.Anlagenadresse;

            form.SetText(F.E1.AnlageName, Name(betreiber));
            form.SetText(F.E1.AnlageStrasse, Strasse(adresse));
            form.SetText(F.E1.AnlagePlzOrt, PlzOrt(adresse));
            form.SetText(F.E1.AnlageKontakt, Kontakt(betreiber));

            // Anschlussnehmer/Eigentümer und Betreiber: Betreiberadresse (Kundenadresse), Fallback Anlagenadresse (Beschluss 06.12.2026).
            form.SetText(F.E1.AnschlussnehmerName, Name(betreiber));
            form.SetText(F.E1.AnschlussnehmerStrasse, Strasse(betreiberadresse));
            form.SetText(F.E1.AnschlussnehmerPlzOrt, PlzOrt(betreiberadresse));
            form.SetText(F.E1.AnschlussnehmerKontakt, Kontakt(betreiber));

            form.SetText(F.E1.BetreiberName, Name(betreiber));
            form.SetText(F.E1.BetreiberStrasse, Strasse(betreiberadresse));
            form.SetText(F.E1.BetreiberPlzOrt, PlzOrt(betreiberadresse));
            form.SetText(F.E1.BetreiberKontakt, Kontakt(betreiber));

            form.SetText(F.E1.ErrichterFirma, card.Errichter.Firma);
            form.SetText(F.E1.ErrichterOrt, card.Errichter.Ort);
            form.SetText(F.E1.ErrichterEintragungsnummer, card.Errichter.Eintragungsnummer);

            form.SetCheckBox(F.E1.AnlagenartNeuerrichtung, card.Installationsart == Installationsart.Neuerrichtung);
            form.SetCheckBox(F.E1.AnlagenartErweiterung, card.Installationsart == Installationsart.Erweiterung);

            form.SetCheckBox(F.E1.LageplanBeigefuegt, attachments.Contains(DocumentKind.Lageplan));
            form.SetCheckBox(F.E1.DatenblattBeigefuegt, true); // E.2 wird immer erzeugt.
            form.SetCheckBox(F.E1.EinheitenzertifikateLiegenVor, attachments.Contains(DocumentKind.Einheitenzertifikat));
            form.SetCheckBox(F.E1.NaSchutzZertifikatBeigefuegt, attachments.Contains(DocumentKind.NaSchutzZertifikat));
            form.SetCheckBox(F.E1.SchaltplanBeigefuegt, attachments.Contains(DocumentKind.Schaltplan));

            form.SetText(F.E1.GeplanterInbetriebsetzungstermin, Date(card.Installationstermin));
            form.SetText(F.E1.DatumOrt, $"{adresse.Ort}, {Date(antragsdatum)}");
            // Unterschrift des Anschlussnehmers: Bild des Errichters als Bevollmächtigter (NetzeDuisburgSignatures), das Textfeld bleibt leer.
        });

    /// <summary>E.2 Datenblatt Erzeugungsanlage: Erzeugungseinheiten = Wechselrichter.</summary>
    public GeneratedDocument CreateE2(NabDataCard card) =>
        Fill(NetzeDuisburgForm.E2, form =>
        {
            SetAnlagenanschrift(form, card, F.E2.AnlageName, F.E2.AnlageStrasse, F.E2.AnlagePlzOrt);
            form.SetCheckBox(F.E2.EnergieartSonne, true);

            // Das Formular hat nur eine Zeile: erster Wechselrichter-Typ in die Felder, weitere in die Bemerkungen.
            var bemerkungen = new List<string>();
            if (MesskonzeptText(card) is { } messkonzept)
                bemerkungen.Add(messkonzept);
            if (card.Wechselrichter.Count > 0)
            {
                var erster = card.Wechselrichter[0];
                form.SetText(F.E2.EinheitenHersteller, erster.Hersteller);
                form.SetText(F.E2.EinheitenTyp, erster.Modell);
                form.SetText(F.E2.EinheitenAnzahl, Number(erster.Anzahl));
                bemerkungen.AddRange(card.Wechselrichter.Skip(1).Select(w =>
                    $"Weitere Erzeugungseinheit: {w.Hersteller} {w.Modell}, Anzahl {Number(w.Anzahl)}"));
            }
            form.SetText(F.E2.MaxWirkleistung, card.Wechselrichter.Count > 0 ? Number(card.WechselrichterLeistungKw) : null);
            SetMaxScheinleistung(form, F.E2.MaxScheinleistung, card);

            if (NetzeinspeisungField(card) is { } phasen)
                form.SetCheckBox(phasen, true);

            form.SetCheckBox(F.E2.InselbetriebJa, true);
            form.SetCheckBox(F.E2.MotorischerAnlaufNein, true);
            var volleinspeisung = card.Einspeiseart == Einspeiseart.Volleinspeisung;
            form.SetCheckBox(F.E2.UeberschusseinspeisungJa, !volleinspeisung);
            form.SetCheckBox(F.E2.UeberschusseinspeisungNein, volleinspeisung);
            form.SetCheckBox(F.E2.VolleinspeisungJa, volleinspeisung);
            form.SetCheckBox(F.E2.VolleinspeisungNein, !volleinspeisung);
            form.SetCheckBox(F.E2.BlindleistungskompensationNichtVorhanden, true);

            // Das Formular hat kein Feld für die Einheitenzertifikat-/ZEREZ-Nummer: in die Bemerkungen.
            var zerezIds = card.Wechselrichter.Select(w => w.ZerezId).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id!.Trim()).Distinct().ToList();
            if (zerezIds.Count > 0)
                bemerkungen.Add($"ZEREZ-ID Wechselrichter: {string.Join(", ", zerezIds)}");

            SetLines(form, F.E2.Bemerkungen, bemerkungen);
        });

    /// <summary>E.3 Datenblatt Speicher. Nur aufrufen, wenn die Anlage einen Speicher hat.</summary>
    public GeneratedDocument CreateE3(NabDataCard card, IReadOnlyCollection<DocumentKind> attachments)
    {
        var speicher = card.Speicher ?? throw new InvalidOperationException("E.3 nur für Anlagen mit Speicher.");
        return Fill(NetzeDuisburgForm.E3, form =>
        {
            SetAnlagenanschrift(form, card, F.E3.AnlageName, F.E3.AnlageStrasse, F.E3.AnlagePlzOrt);
            form.SetText(F.E3.ErrichterFirmaOrt, FirmaOrt(card.Errichter));
            form.SetText(F.E3.ErrichterStrasse, card.Errichter.Strasse);
            form.SetText(F.E3.ErrichterKontakt, Join(", ", card.Errichter.Telefon, card.Errichter.Email));

            form.SetText(F.E3.SpeicherHerstellerTyp, $"{speicher.Hersteller} {speicher.Modell}");
            form.SetText(F.E3.SpeicherAnzahl, "1");
            form.SetCheckBox(F.E3.AcGekoppelt, speicher.Kopplung == Speicherkopplung.Ac);
            form.SetCheckBox(F.E3.DcGekoppelt, speicher.Kopplung == Speicherkopplung.Dc);
            form.SetCheckBox(F.E3.AllpoligeTrennung, true);
            form.SetCheckBox(F.E3.NaSchutzVorhanden, true);
            SetSpeicherDatenblatt(form, speicher);

            form.SetText(F.E3.Anschlusskonzept, Anschlusskonzept);
            form.SetCheckBox(F.E3.SchaltplanBeigefuegt, attachments.Contains(DocumentKind.Schaltplan));
            form.SetText(F.E3.Primaerenergietraeger, Primaerenergietraeger);
            form.SetCheckBox(F.E3.SpeicherNichtVomNetz, true);
            form.SetCheckBox(F.E3.EinheitenzertifikateLiegenVor, attachments.Contains(DocumentKind.Einheitenzertifikat));

            form.SetCheckBox(F.E3.FerngesteuertNein, true);
            form.SetText(F.E3.DauerhaftBegrenztProzent, DauerhafteBegrenzungProzent);
            form.SetCheckBox(F.E3.DauerhaftBegrenztJa, true);

            form.SetText(F.E3.ErrichterAusweisNr, card.Errichter.Eintragungsnummer);
            form.SetText(F.E3.ErrichterBeiNetzbetreiber, card.Errichter.EingetragenBeiNetzbetreiber);
            if (!string.IsNullOrWhiteSpace(speicher.ZerezId))
                form.SetText(F.E3.Bemerkungen, $"ZEREZ-ID Speicher: {speicher.ZerezId.Trim()}");
            // Unterschrift Errichter: Bild, falls konfiguriert (Fill); Ort/Datum: bewusst leer.
        });
    }

    /// <summary>E.8 Inbetriebsetzungsprotokoll. Abschnitte ab „Symmetrie“ bleiben leer.</summary>
    public GeneratedDocument CreateE8(NabDataCard card, DateOnly inbetriebnahmedatum) =>
        Fill(NetzeDuisburgForm.E8, form =>
        {
            SetAnlagenanschrift(form, card, F.E8.AnlageName, F.E8.AnlageStrasse, F.E8.AnlagePlzOrt);
            form.SetText(F.E8.ErrichterFirmaOrt, FirmaOrt(card.Errichter));
            form.SetText(F.E8.ErrichterStrasse, card.Errichter.Strasse);
            form.SetText(F.E8.ErrichterKontakt, Join(", ", card.Errichter.Telefon, card.Errichter.Email));

            SetMaxScheinleistung(form, F.E8.MaxScheinleistung, card);
            form.SetText(F.E8.MaxWirkleistung, card.Wechselrichter.Count > 0 ? Number(card.WechselrichterLeistungKw) : null);
            form.SetText(F.E8.Modulleistung, card.Module.Count > 0 ? Number(card.GesamtleistungKwp) : null);

            form.SetCheckBox(F.E8.UebereinstimmungE2E3, true);
            form.SetCheckBox(F.E8.Abrechnungsmessung, true);
            form.SetCheckBox(F.E8.EinheitenzertifikateVorhanden, true);
            form.SetCheckBox(F.E8.LeistungsflussueberwachungZertifikat, false);
            form.SetCheckBox(F.E8.NaSchutzZertifikatVorhanden, true);
            // Integrierter NA-Schutz „ja“: das Formular fragt nur den eingestellten Wert U> ab (Datenblatt).
            SetIntegrierterNaSchutz(form, card);
            form.SetCheckBox(F.E8.DrosselungImUmrichter, true);
            form.SetCheckBox(F.E8.Energieflussrichtungssensor, true);

            // Symmetrie, Blindleistungsverfahren, TF-Sperren, PAV,E: offen (Martin klärt), bleiben leer.
            form.SetText(F.E8.Inbetriebsetzungsdatum, Date(inbetriebnahmedatum));
            // Unterschriften Anlagenbetreiber/-errichter, Ort/Datum: bewusst leer.
        });

    /// <summary>
    /// Alle Zähleranträge der Inbetriebnahme: je Zähler mit Wechsel (Tausch, Ausbau, Neusetzung, Kaskaden-Umbau) ein Antrag
    /// (Vorgabe im Formular). Zähler ohne Wechsel bekommen keinen eigenen Antrag; wird gar kein Zähler gewechselt,
    /// entsteht genau eine Fertigmeldung/Inbetriebsetzung für die Anlage.
    /// </summary>
    public IReadOnlyList<GeneratedDocument> CreateZaehlerantraege(NabDataCard card)
    {
        var gewechselt = card.Zaehler.Where(z => z.Wechseltyp != ZaehlerwechselTyp.KeinWechsel).ToList();
        if (gewechselt.Count == 0)
            return [CreateZaehlerantrag(card, null, 1)];
        return gewechselt.Select((z, i) => CreateZaehlerantrag(card, z, i + 1)).ToList();
    }

    /// <summary>Ein Antrag auf Zählermontage. <paramref name="zaehler"/> <c>null</c> = Fertigmeldung der Anlage ohne Zählerwechsel.</summary>
    public GeneratedDocument CreateZaehlerantrag(NabDataCard card, Zaehler? zaehler, int nummer) =>
        Fill(NetzeDuisburgForm.Zaehlerantrag, form =>
        {
            var z = AuftragFor(zaehler?.Wechseltyp ?? ZaehlerwechselTyp.KeinWechsel);
            form.SetRadio(F.Zaehlerantrag.Auftrag, z.Auftrag);
            if (z.NummerFeld is { } nummerFeld)
                form.SetText(nummerFeld, zaehler?.Zaehlernummer);
            form.SetText(F.Zaehlerantrag.BemerkungenInstallateur, InstallateurBemerkung(card, zaehler is null));

            var betreiber = card.Anlagenbetreiber;
            var adresse = card.Anlagenadresse;
            form.SetText(F.Zaehlerantrag.Grundstueckseigentuemer, Name(betreiber));
            form.SetText(F.Zaehlerantrag.StandortStrasse, Strasse(adresse));
            form.SetText(F.Zaehlerantrag.StandortPlzOrt, PlzOrt(adresse));
            form.SetText(F.Zaehlerantrag.LageVerbrauchsstelle, Join(", ", zaehler?.LageVerbrauchsstelle, zaehler?.BezeichnungVerbrauchsstelle));
            form.SetText(F.Zaehlerantrag.Einbauort, zaehler?.Einbauort);

            // Anschlussnutzer: Anlagenadresse; Name = Anlagenbetreiber (Eigentümer), Beschluss 06.12.2026.
            form.SetText(F.Zaehlerantrag.AnschlussnutzerName, Name(betreiber));
            form.SetText(F.Zaehlerantrag.AnschlussnutzerStrasse, Strasse(adresse));
            form.SetText(F.Zaehlerantrag.AnschlussnutzerPlzOrt, PlzOrt(adresse));
            form.SetText(F.Zaehlerantrag.AnschlussnutzerEmail, betreiber.Email);
            form.SetText(F.Zaehlerantrag.AnschlussnutzerTelefon, betreiber.Telefon);

            // MK 8: der neu gesetzte Zähler ist der Zusatzzähler der steuerbaren Verbrauchseinrichtung (§ 14a) –
            // kein Zweirichtungszähler, keine Eigenerzeugung. Werte offen (mit Michael klären), deshalb leer.
            var zusatzzaehlerMk8 = zaehler?.Wechseltyp == ZaehlerwechselTyp.Neusetzung && MesskonzeptNummer(card) == Mk8;
            var erzeugung = !z.IstAusbau && !zusatzzaehlerMk8;

            if (z.MitMesseinrichtung && !zusatzzaehlerMk8 && zaehler?.Bauform is { } bauform)
            {
                form.SetRadio(F.Zaehlerantrag.Zaehler, bauform == Zaehlerbauform.Ehz
                    ? F.Zaehlerantrag.ZaehlerOption.EhzZweirichtung
                    : F.Zaehlerantrag.ZaehlerOption.DreiPunktZweirichtung);
            }
            form.SetRadio(F.Zaehlerantrag.Messebene, F.Zaehlerantrag.MessebeneOption.Niederspannung);
            form.SetText(F.Zaehlerantrag.SicherungHak, card.NhSicherungAmpere.ToString(German));
            form.SetRadio(F.Zaehlerantrag.Massnahme, MassnahmeFor(card, z));
            if (erzeugung)
            {
                form.SetRadio(F.Zaehlerantrag.Nutzungsart, F.Zaehlerantrag.NutzungsartOption.Eigenerzeugung);
                form.SetText(F.Zaehlerantrag.EegPeakleistung, card.Module.Count > 0 ? Number(card.GesamtleistungKwp) : null);
            }
            // Installateur, Ort/Datum, Fachkraft, Unterschriften, Terminwunsch, Lieferant: bewusst leer.
        }, $"Zaehlerantrag_{nummer}.pdf");

    /// <param name="Auftrag">Export-Wert des Radios „Auftrag“.</param>
    /// <param name="NummerFeld">Feld für die Zählernummer, <c>null</c> = keine Nummer im Formular.</param>
    /// <param name="MitMesseinrichtung">Ein (neuer) Zähler wird gesetzt → gewünschte Messeinrichtung angeben.</param>
    /// <param name="IstAusbau">Zählerausbau: keine Nutzungsart, keine Peakleistung.</param>
    private sealed record ZaehlerAuftrag(string Auftrag, string? NummerFeld, bool MitMesseinrichtung, bool IstAusbau = false);

    /// <summary>
    /// Wechseltyp der Datenkarte → Auftrag im Zählerantrag. Kaskaden-Umbau läuft als Zählerwechsel (Annahme,
    /// das Formular kennt keinen eigenen Auftrag); ohne Wechsel bleibt die Fertigmeldung/Inbetriebsetzung.
    /// </summary>
    private static ZaehlerAuftrag AuftragFor(ZaehlerwechselTyp typ) => typ switch
    {
        ZaehlerwechselTyp.TauschZweirichtungszaehler or ZaehlerwechselTyp.UmbauKaskade =>
            new(F.Zaehlerantrag.AuftragOption.Zaehlerwechsel, F.Zaehlerantrag.ZaehlernummerWechsel, true),
        ZaehlerwechselTyp.Ausbau => new(F.Zaehlerantrag.AuftragOption.Zaehlerausbau, F.Zaehlerantrag.ZaehlernummerAusbau, false, IstAusbau: true),
        ZaehlerwechselTyp.Neusetzung => new(F.Zaehlerantrag.AuftragOption.Zaehlereinbau, null, true),
        _ => new(F.Zaehlerantrag.AuftragOption.FertigmeldungInbetriebsetzung, null, false),
    };

    /// <summary>
    /// „Es handelt sich um“: Ausbau → Zusammenlegung, Erweiterung einer Bestandsanlage → Erweiterung,
    /// sonst „Eine Anlage kann in Betrieb gehen“. Ausbau und Erweiterung sind Annahmen (mit Michael bestätigen).
    /// </summary>
    private static string MassnahmeFor(NabDataCard card, ZaehlerAuftrag auftrag)
    {
        if (auftrag.IstAusbau)
            return F.Zaehlerantrag.MassnahmeOption.Zusammenlegung;
        return card.Installationsart == Installationsart.Erweiterung
            ? F.Zaehlerantrag.MassnahmeOption.Erweiterung
            : F.Zaehlerantrag.MassnahmeOption.AnlageKannInBetriebGehen;
    }

    /// <summary>
    /// „Bemerkungen des Installateurs“: immer der Hinweis auf die Erzeugungsanlage (damit der Netzbetreiber den Zählerantrag der
    /// Netzanmeldung zuordnen kann); bei der Fertigmeldung zusätzlich der Hauptzähler, der den Anschluss identifiziert (kein Feld dafür).
    /// </summary>
    internal static string InstallateurBemerkung(NabDataCard card, bool fertigmeldung)
    {
        var parts = new List<string>();
        parts.Add(card.Module.Count > 0
            ? $"PV-Anlage {Number(card.GesamtleistungKwp)} kWp – Netzanmeldung Erzeugungsanlage"
            : "PV-Anlage – Netzanmeldung Erzeugungsanlage");
        if (fertigmeldung && !string.IsNullOrWhiteSpace(card.Hauptzaehlernummer))
            parts.Add($"Hauptzähler {card.Hauptzaehlernummer.Trim()}");
        return string.Join("; ", parts);
    }

    /// <summary>
    /// Mantelbogen für steuerbare Verbrauchseinrichtungen (Wallbox über der Schwelle, § 14a EnWG): separater Zähler ja,
    /// Messkonzept MK 2, Errichter als Fachplaner. Ort/Datum bleiben leer; die Unterschrift kommt als Bild (falls konfiguriert).
    /// </summary>
    public GeneratedDocument CreateMantelbogen(NabDataCard card) =>
        Fill(NetzeDuisburgForm.Mantelbogen, form =>
        {
            var betreiber = card.Anlagenbetreiber;
            var adresse = card.Anlagenadresse;
            var betreiberadresse = card.Betreiberadresse ?? card.Anlagenadresse;

            form.SetText(F.Mantelbogen.ObjektStrasse, Strasse(adresse));
            form.SetText(F.Mantelbogen.ObjektPlzOrt, PlzOrt(adresse));

            form.SetText(F.Mantelbogen.NutzerName, Name(betreiber));
            form.SetText(F.Mantelbogen.NutzerStrasse, Strasse(betreiberadresse));
            form.SetText(F.Mantelbogen.NutzerPlzOrt, PlzOrt(betreiberadresse));
            form.SetText(F.Mantelbogen.NutzerTelefon, betreiber.Telefon);
            form.SetText(F.Mantelbogen.NutzerEmail, betreiber.Email);

            form.SetText(F.Mantelbogen.NehmerName, Name(betreiber));
            form.SetText(F.Mantelbogen.NehmerStrasse, Strasse(betreiberadresse));
            form.SetText(F.Mantelbogen.NehmerPlzOrt, PlzOrt(betreiberadresse));
            form.SetText(F.Mantelbogen.NehmerTelefon, betreiber.Telefon);
            form.SetText(F.Mantelbogen.NehmerEmail, betreiber.Email);

            form.SetRadio(F.Mantelbogen.SeparaterZaehler, F.Mantelbogen.SeparaterZaehlerOption.Ja);
            form.SetText(F.Mantelbogen.GewuenschtesMesskonzept, MantelbogenMesskonzept);

            var errichter = card.Errichter;
            form.SetRadio(F.Mantelbogen.Fachunternehmen, F.Mantelbogen.FachunternehmenOption.Fachplaner);
            form.SetText(F.Mantelbogen.FachFirma, errichter.Firma);
            form.SetText(F.Mantelbogen.FachAnsprechpartner,
                Join(" ", errichter.AnsprechpartnerVorname, errichter.AnsprechpartnerNachname));
            form.SetText(F.Mantelbogen.FachStrasse, errichter.Strasse);
            form.SetText(F.Mantelbogen.FachPlzOrt, errichter.PlzOrt ?? errichter.Ort);
            form.SetText(F.Mantelbogen.FachTelefon, errichter.Telefon);
            form.SetText(F.Mantelbogen.FachEmail, errichter.Email);

            if (card.Wallbox is { } wallbox)
            {
                var text = $"Wallbox: {Join(" ", wallbox.Hersteller, wallbox.Modell)}, {Number(wallbox.LeistungKw)} kW"
                    + (wallbox.Anzahl > 1 ? $", Anzahl {Number(wallbox.Anzahl)}" : "");
                if (!string.IsNullOrWhiteSpace(wallbox.ZerezId))
                    text += $", ZEREZ-ID {wallbox.ZerezId.Trim()}";
                form.SetText(F.Mantelbogen.Bemerkungen, text);
            }
            // Ort/Datum: bewusst leer.
        });

    /// <summary>Festwert (Beschluss Termin 5): Messkonzept des separaten Zählers der steuerbaren Verbrauchseinrichtung.</summary>
    public const string MantelbogenMesskonzept = "MK 2";

    private GeneratedDocument Fill(NetzeDuisburgForm kind, Action<PdfFormFiller> fill, string? fileName = null)
    {
        using var template = NetzeDuisburgTemplates.Open(kind);
        using var form = PdfFormFiller.Open(kind.ToString(), template);
        fill(form);
        if (signature?.Image is { } image)
        {
            foreach (var slot in NetzeDuisburgSignatures.For(kind))
                form.PlaceImage(image.Content, slot);
        }
        var content = form.Save();
        logger.LogInformation(
            "Formular erzeugt: {Formular}, {GesetzteFelder} Felder gesetzt, {LeereFelder} Felder leer, {GekuerzteFelder} Felder gekürzt",
            kind, form.SetCount, form.EmptyCount, form.TruncatedCount);
        return new GeneratedDocument(fileName ?? NetzeDuisburgTemplates.FileName(kind), PdfContentType, content);
    }

    /// <summary>
    /// Max. Scheinleistung (kVA) der Anlage: Summe aus Scheinleistung × Anzahl, nur wenn sie für <b>alle</b> Wechselrichter bekannt ist
    /// (eine Teilsumme wäre falsch und würde dem Netzbetreiber zu wenig melden).
    /// </summary>
    private static void SetMaxScheinleistung(PdfFormFiller form, string field, NabDataCard card)
    {
        if (card.Wechselrichter.Count > 0 && card.Wechselrichter.All(w => w.ScheinleistungKva is > 0))
            form.SetText(field, Number(card.Wechselrichter.Sum(w => w.ScheinleistungKva!.Value * w.Anzahl)));
    }

    /// <summary>
    /// E.3 Datenblattwerte des Speichers: nutzbare Kapazität, Inselnetz bildendes System, Wechselstrom (1 Phase) bzw. Drehstrom
    /// (3 Phasen) nach den Phasen des Speicher-Umrichters, Umrichter Hersteller/Typ, Anzahl, Verschiebungsfaktor, Scheinleistung,
    /// Wirkleistung und Bemessungsstrom. Fehlende Werte lassen das Feld leer.
    /// </summary>
    private static void SetSpeicherDatenblatt(PdfFormFiller form, Batteriespeicher speicher)
    {
        // Gesamtkapazität = Katalogsumme; die KI-„nutzbare Kapazität“ überschreibt sie nicht (Beschluss Termin 5, B4).
        form.SetText(F.E3.NutzbareKapazitaet, speicher.KapazitaetKwh > 0 ? Number(speicher.KapazitaetKwh)
            : speicher.NutzbareKapazitaetKwh is { } kwh ? Number(kwh) : null);
        if (speicher.Inselnetzfaehig == true)
            form.SetCheckBox(F.E3.InselnetzBildend, true);
        switch (speicher.Phasen)
        {
            case 1:
                form.SetCheckBox(F.E3.Wechselstrom, true);
                break;
            case 3:
                form.SetCheckBox(F.E3.Drehstrom, true);
                break;
        }

        var umrichter = Join(" ", speicher.UmrichterHersteller, speicher.UmrichterTyp);
        form.SetText(F.E3.UmrichterHerstellerTyp, umrichter);
        // Der Umrichter ist genau ein Gerät, sobald das Datenblatt ihn nennt.
        form.SetText(F.E3.UmrichterAnzahl, umrichter is null ? null : "1");
        form.SetText(F.E3.UmrichterVerschiebungsfaktor, speicher.Verschiebungsfaktor is { } cos ? Number(cos) : null);
        form.SetText(F.E3.UmrichterScheinleistung, speicher.ScheinleistungKva is { } kva ? Number(kva) : null);
        form.SetText(F.E3.UmrichterWirkleistung, speicher.WirkleistungKw is { } kw ? Number(kw) : null);
        form.SetText(F.E3.UmrichterBemessungsstrom, speicher.BemessungsstromA is { } a ? Number(a) : null);
    }

    /// <summary>E.8: eingestellter Wert U> (V) des integrierten NA-Schutzes, nur wenn alle Wechselrichter denselben Wert haben.</summary>
    private static void SetIntegrierterNaSchutz(PdfFormFiller form, NabDataCard card)
    {
        var werte = card.Wechselrichter.Select(w => w.UGroesserV).Distinct().ToList();
        if (werte is [{ } u])
            form.SetText(F.E8.IntegrierterNaSchutzUMax, Number(u));
    }

    private static void SetAnlagenanschrift(PdfFormFiller form, NabDataCard card, string name, string strasse, string plzOrt)
    {
        form.SetText(name, Name(card.Anlagenbetreiber));
        form.SetText(strasse, Strasse(card.Anlagenadresse));
        form.SetText(plzOrt, PlzOrt(card.Anlagenadresse));
    }

    /// <summary>Verteilt Zeilen auf die vorhandenen Felder; was nicht passt, kommt in die letzte Zeile.</summary>
    private static void SetLines(PdfFormFiller form, IReadOnlyList<string> fields, IReadOnlyList<string> lines)
    {
        for (var i = 0; i < fields.Count && i < lines.Count; i++)
        {
            var isLast = i == fields.Count - 1;
            form.SetText(fields[i], isLast ? string.Join("; ", lines.Skip(i)) : lines[i]);
        }
    }

    /// <summary>
    /// Phasen nur, wenn alle Wechselrichter dieselbe bekannte Phasenzahl haben. Dreiphasiger Wechselrichter = „Drehstrom“
    /// („3-phasig“ steht für drei einphasige Einheiten auf drei Außenleitern).
    /// </summary>
    private static string? NetzeinspeisungField(NabDataCard card)
    {
        var phasen = card.Wechselrichter.Select(w => w.Phasen).Distinct().ToList();
        return phasen is [{ } p] ? p switch
        {
            1 => F.E2.Netzeinspeisung1Phasig,
            2 => F.E2.Netzeinspeisung2Phasig,
            3 => F.E2.NetzeinspeisungDrehstrom,
            _ => null,
        } : null;
    }

    private const string Mk8 = NetzeDuisburgMesskonzepte.Mk8;

    /// <summary>Netze-Duisburg-Nummer des Messkonzepts (z. B. „MK 2“), <c>null</c> bei „Sonstiges“ oder unbekannt.</summary>
    private static string? MesskonzeptNummer(NabDataCard card) => NetzeDuisburgMesskonzepte.Nummer(card.Messkonzept);

    private static string? MesskonzeptText(NabDataCard card)
    {
        if (string.IsNullOrWhiteSpace(card.Messkonzept))
            return null;
        var messkonzept = card.Messkonzept.Trim();
        if (NetzeDuisburgMesskonzepte.Nummer(messkonzept) is { } nummer)
            return $"Messkonzept {nummer} gem. Netze-Duisburg-Messkonzepte 2026";
        if (NetzeDuisburgMesskonzepte.IsSonstiges(messkonzept))
            return Join(": ", "Messkonzept", card.MesskonzeptBemerkung ?? messkonzept);
        return $"Messkonzept: {messkonzept}";
    }

    private static string Name(Person person) => Join(" ", person.Vorname, person.Nachname) ?? string.Empty;

    private static string Strasse(PostalAddress address) => Join(" ", address.Strasse, address.Hausnummer) ?? string.Empty;

    private static string PlzOrt(PostalAddress address) => Join(" ", address.Plz, address.Ort) ?? string.Empty;

    private static string? Kontakt(Person person) => Join(", ", person.Telefon, person.Email);

    private static string? FirmaOrt(Anlagenerrichter errichter) => Join(", ", errichter.Firma, errichter.PlzOrt ?? errichter.Ort);

    private static string? Join(string separator, params string?[] parts)
    {
        var present = parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).ToList();
        return present.Count == 0 ? null : string.Join(separator, present);
    }

    private static string Number(decimal value) => value.ToString("0.##", German);

    private static string? Date(DateOnly? date) => date?.ToString("dd.MM.yyyy", German);
}
