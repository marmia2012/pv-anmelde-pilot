using Microsoft.Extensions.Options;
using PvAutopilot.Core.Datasheets;
using PvAutopilot.Core.Sources;

namespace PvAutopilot.Core.DataCard;

public sealed record DataCardAggregation(NabDataCard? Card, IReadOnlyList<string> MissingFields)
{
    public bool IsComplete => Card is not null && MissingFields.Count == 0;

    /// <summary>
    /// Hinweise, die den Vorgang nicht aufhalten (z. B. optionale Datenblattwerte nicht auslesbar). Ohne personenbezogene Daten
    /// und ohne URLs; jeder Hinweis höchstens einmal.
    /// </summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>Baut die NAB-Datenkarte aus den konfigurierten Datenquellen zusammen.</summary>
public sealed class NabDataCardAggregator(
    ICrmProjectSource crm,
    IPlanningDataSource planning,
    IProductDocumentSource productDocuments,
    IOptions<ErrichterOptions> errichterOptions,
    DatasheetValueService? datasheets = null)
{
    public async Task<DataCardAggregation> AggregateAsync(string crmProjectId, CancellationToken ct)
    {
        var project = await crm.GetProjectAsync(crmProjectId, ct);
        var missing = new List<string>(project.Problems);

        if (project.PlanningProjectId is null)
            return new DataCardAggregation(null, [.. missing, "Reonic-Projekt-ID"]);

        var plan = await planning.GetPlanningDataAsync(project.PlanningProjectId, ct);
        missing.AddRange(plan.Problems);

        if (project.BestandsanlageVorhanden is { } bestand && plan.Installationsart is { } art
            && bestand != (art == Installationsart.Erweiterung))
            missing.Add("Widerspruch: Neuerrichtung/Erweiterung (Reonic) passt nicht zu „Bestandsanlage vorhanden“ (HubSpot)");

        if (project.Anlagenbetreiber is null) missing.Add("Anlagenbetreiber");
        if (project.Anlagenadresse is null) missing.Add("Anlagenadresse");
        // Errichter: Override am Vorgang vor dem Errichter der Instanz. Die Kontaktfelder der Instanz (Straße, Telefon, E-Mail)
        // gehören nur zur Instanz-Firma: Ein Override einer fremden Firma bekommt sie nicht.
        var errichter = project.Errichter is { } overridden
            ? errichterOptions.Value.WithContact(overridden)
            : errichterOptions.Value.ToErrichter();
        if (errichter is null) missing.Add("Anlagenerrichter");
        if (plan.Module.Count == 0) missing.Add("Module");
        if (plan.Wechselrichter.Count == 0) missing.Add("Wechselrichter");
        if (plan.Hauptzaehlernummer is null) missing.Add("Hauptzählernummer");

        if (project.Anlagenbetreiber is null || project.Anlagenadresse is null || errichter is null)
            return new DataCardAggregation(null, missing);

        var products = plan.Module.Select(m => (m.Hersteller, m.Modell))
            .Concat(plan.Wechselrichter.Select(w => (w.Hersteller, w.Modell)))
            .Concat(plan.Speicher is { } s ? [(s.Hersteller, s.Modell)] : [])
            .Concat(plan.Wallbox is { } w ? [(w.Hersteller, w.Modell)] : [])
            .Distinct();

        var documents = new List<DocumentRef>(project.Dokumente);
        documents.AddRange(plan.Dokumente);
        foreach (var (hersteller, modell) in products)
            documents.AddRange(await productDocuments.GetProductDocumentsAsync(hersteller, modell, ct));

        var warnings = new List<string>();
        var (wechselrichter, speicher) = await ApplyDatasheetValuesAsync(plan.Wechselrichter, plan.Speicher, missing, warnings, ct);

        var card = new NabDataCard
        {
            Anlagenbetreiber = project.Anlagenbetreiber,
            // Kein Pflichtfeld: ohne eigene Betreiberadresse gilt der Anlagenort.
            Betreiberadresse = project.Betreiberadresse ?? project.Anlagenadresse,
            Anlagenadresse = project.Anlagenadresse,
            Errichter = errichter,
            Einspeiseart = project.Einspeiseart ?? Einspeiseart.Teileinspeisung,
            NhSicherungAmpere = project.NhSicherungAmpere ?? 63,
            Installationstermin = project.Installationstermin,
            Installationsart = plan.Installationsart ?? Installationsart.Neuerrichtung,
            Hauptzaehlernummer = plan.Hauptzaehlernummer,
            Kaskadenschaltung = plan.Kaskadenschaltung,
            Zaehler = plan.Zaehler,
            Module = plan.Module,
            Wechselrichter = wechselrichter,
            Speicher = speicher,
            Wallbox = plan.Wallbox,
            Messkonzept = plan.Messkonzept,
            MesskonzeptBemerkung = plan.MesskonzeptBemerkung,
            Dokumente = documents,
        };

        return new DataCardAggregation(card, missing) { Warnings = warnings };
    }

    /// <summary>
    /// Ergänzt Wechselrichter und Speicher um die Datenblattwerte (Datenblatt aus dem Reonic-Katalog, Werte per Cache/KI).
    /// Katalogwerte bleiben: <c>ScheinleistungKva</c>, <c>Phasen</c> und <c>Kopplung</c> werden nur gefüllt, wenn sie leer sind.
    /// Ohne Datenblatt-Dienst oder ohne Datenblatt am Produkt bleibt alles unverändert.
    /// <para>
    /// Die Werte sind optional: Ein nicht abrufbares Datenblatt oder ein dauerhafter Fehler beim Auslesen ergibt leere Werte und
    /// einen Hinweis in <paramref name="warnings"/>; nur ein zu großes Datenblatt ist ein fachliches Problem (<paramref name="missing"/>).
    /// Vorübergehende technische Fehler (Rate-Limit, 5xx, Timeout) laufen als Exception weiter (Retry).
    /// </para>
    /// </summary>
    private async Task<(IReadOnlyList<WechselrichterPosition>, Batteriespeicher?)> ApplyDatasheetValuesAsync(
        IReadOnlyList<WechselrichterPosition> wechselrichter, Batteriespeicher? speicher, List<string> missing, List<string> warnings,
        CancellationToken ct)
    {
        if (datasheets is null)
            return (wechselrichter, speicher);

        void Warn(string warning)
        {
            if (!warnings.Contains(warning))
                warnings.Add(warning);
        }

        // Ist dasselbe Gerät Wechselrichter und Speicher (All-in-One-/Hybridsystem), wird es mit allen Feldern gelesen.
        bool IsHybrid(string hersteller, string modell) =>
            speicher is not null && speicher.Hersteller == hersteller && speicher.Modell == modell
            && wechselrichter.Any(w => w.Hersteller == hersteller && w.Modell == modell);

        // Je Lauf ein Gerät nur einmal auslesen (auch erfolglos); die Produktart gehört zum Schlüssel, damit ein einseitig
        // gelesenes Ergebnis nie für eine andere Art gilt.
        var lookups = new Dictionary<(ProductKind, string, string), DatasheetLookup?>();
        async Task<DatasheetLookup?> LookupAsync(ProductKind kind, string hersteller, string modell, DocumentRef? datasheet)
        {
            if (datasheet is not { Kind: DocumentKind.Datenblatt })
                return null;
            if (IsHybrid(hersteller, modell))
                kind = ProductKind.Hybrid;
            if (lookups.TryGetValue((kind, hersteller, modell), out var known))
                return known;

            DatasheetLookup? lookup;
            try
            {
                lookup = await datasheets.GetAsync(kind, hersteller, modell, datasheet, ct);
                if (lookup.Problem is { } problem)
                    Warn($"Datenblattwerte nicht ausgelesen ({problem}), Felder bleiben leer: {hersteller} {modell}");
            }
            catch (DocumentTooLargeException)
            {
                missing.Add($"Datenblatt zu groß für das automatische Auslesen: {hersteller} {modell}");
                lookup = null;
            }
            catch (DocumentUnavailableException)
            {
                // Keine URL und keine Meldung der Quelle: nur das Produkt.
                Warn($"Datenblatt nicht abrufbar (Link fehlt, abgelaufen oder ungültig), Datenblattwerte bleiben leer: {hersteller} {modell}");
                lookup = null;
            }
            lookups[(kind, hersteller, modell)] = lookup;
            return lookup;
        }

        var result = new List<WechselrichterPosition>(wechselrichter.Count);
        foreach (var w in wechselrichter)
        {
            var lookup = await LookupAsync(ProductKind.Wechselrichter, w.Hersteller, w.Modell, w.Datenblatt);
            result.Add(lookup is null ? w : ApplyTo(w, lookup));
        }

        if (speicher is not null)
        {
            var lookup = await LookupAsync(ProductKind.Speicher, speicher.Hersteller, speicher.Modell, speicher.Datenblatt);
            speicher = lookup is null ? speicher : ApplyTo(speicher, lookup);
        }
        return (result, speicher);
    }

    private static WechselrichterPosition ApplyTo(WechselrichterPosition w, DatasheetLookup lookup)
    {
        var v = lookup.Values;
        return w with
        {
            ScheinleistungKva = w.ScheinleistungKva ?? v.ScheinleistungKva,
            Phasen = w.Phasen ?? v.Phasen,
            BemessungsstromA = v.BemessungsstromA,
            Verschiebungsfaktor = v.Verschiebungsfaktor,
            UGroesserV = v.UGroesserV,
            WerteHerkunft = v.FoundCount > 0 ? lookup.Origin : null,
        };
    }

    private static Batteriespeicher ApplyTo(Batteriespeicher s, DatasheetLookup lookup)
    {
        var v = lookup.Values;
        return s with
        {
            Kopplung = s.Kopplung ?? v.Kopplung,
            NutzbareKapazitaetKwh = v.NutzbareKapazitaetKwh,
            Phasen = v.Phasen,
            Inselnetzfaehig = v.Inselnetzfaehig,
            UmrichterHersteller = v.UmrichterHersteller,
            UmrichterTyp = v.UmrichterTyp,
            ScheinleistungKva = v.ScheinleistungKva,
            WirkleistungKw = v.WirkleistungKw,
            BemessungsstromA = v.BemessungsstromA,
            Verschiebungsfaktor = v.Verschiebungsfaktor,
            WerteHerkunft = v.FoundCount > 0 ? lookup.Origin : null,
        };
    }
}
