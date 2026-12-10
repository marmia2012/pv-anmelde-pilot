using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.Datasheets;
using PvAutopilot.Core.Registry;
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
    DatasheetValueService? datasheets = null,
    UnitRegisterService? unitRegister = null,
    ILogger<NabDataCardAggregator>? logger = null)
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

        // Die Einspeiseart folgt dem Messkonzept der Reonic-Checkliste. Ist zusätzlich die HubSpot-Eigenschaft konfiguriert und
        // gefüllt, darf sie nicht widersprechen.
        if (project.Einspeiseart is { } crmArt && plan.Einspeiseart is { } planArt && crmArt != planArt)
            missing.Add("Widerspruch: Einspeiseart (aus dem Messkonzept in Reonic) passt nicht zur Einspeiseart in HubSpot");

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

        // Hinweise der Planungsquelle (z. B. Schaltplan-Export im DryRun nicht angestoßen) zuerst; jeder höchstens einmal.
        var warnings = plan.Warnings.Distinct().ToList();
        var (wechselrichter, speicher) = await ApplyProductValuesAsync(plan.Wechselrichter, plan.Speicher, missing, warnings, ct);

        var card = new NabDataCard
        {
            Anlagenbetreiber = project.Anlagenbetreiber,
            // Kein Pflichtfeld: ohne eigene Betreiberadresse gilt der Anlagenort.
            Betreiberadresse = project.Betreiberadresse ?? project.Anlagenadresse,
            Anlagenadresse = project.Anlagenadresse,
            Errichter = errichter,
            Einspeiseart = plan.Einspeiseart ?? project.Einspeiseart ?? Einspeiseart.Teileinspeisung,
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
            WaermepumpeZaehlernummer = plan.WaermepumpeZaehlernummer,
            Dokumente = documents,
        };

        return new DataCardAggregation(card, missing) { Warnings = warnings };
    }

    /// <summary>
    /// Ergänzt Wechselrichter und Speicher um technische Werte. Rangfolge je Wert: <b>ZEREZ-Register → Reonic-Katalog → KI-Datenblatt</b>
    /// (Datenblatt aus dem Reonic-Katalog, Werte per Cache/KI). Das Register liefert Scheinleistung, Wirkleistung und Bemessungsstrom;
    /// Verschiebungsfaktor, Phasen, nutzbare Kapazität, Kopplung usw. kommen weiter aus dem Datenblatt. Ohne Register, ohne Datenblatt-Dienst
    /// oder ohne Datenblatt am Produkt bleibt der jeweilige Teil unverändert. Je Wert wird nur Feldname und Quelle protokolliert (Debug).
    /// <para>
    /// Die Werte sind optional: Ein nicht abrufbares Datenblatt oder ein dauerhafter Fehler beim Auslesen ergibt leere Werte und
    /// einen Hinweis in <paramref name="warnings"/>; nur ein zu großes Datenblatt ist ein fachliches Problem (<paramref name="missing"/>).
    /// Vorübergehende technische Fehler (Rate-Limit, 5xx, Timeout) laufen als Exception weiter (Retry).
    /// </para>
    /// </summary>
    private async Task<(IReadOnlyList<WechselrichterPosition>, Batteriespeicher?)> ApplyProductValuesAsync(
        IReadOnlyList<WechselrichterPosition> wechselrichter, Batteriespeicher? speicher, List<string> missing, List<string> warnings,
        CancellationToken ct)
    {
        void Warn(string warning)
        {
            if (!warnings.Contains(warning))
                warnings.Add(warning);
        }

        var units = await LookupUnitsAsync(wechselrichter, speicher, Warn, ct);

        // Ist dasselbe Gerät Wechselrichter und Speicher (All-in-One-/Hybridsystem), wird es mit allen Feldern gelesen.
        bool IsHybrid(string hersteller, string modell) =>
            speicher is not null && speicher.Hersteller == hersteller && speicher.Modell == modell
            && wechselrichter.Any(w => w.Hersteller == hersteller && w.Modell == modell);

        // Je Lauf ein Gerät nur einmal auslesen (auch erfolglos); die Produktart gehört zum Schlüssel, damit ein einseitig
        // gelesenes Ergebnis nie für eine andere Art gilt.
        var lookups = new Dictionary<(ProductKind, string, string), DatasheetLookup?>();
        async Task<DatasheetLookup?> LookupAsync(ProductKind kind, string hersteller, string modell, DocumentRef? datasheet)
        {
            if (datasheets is null || datasheet is not { Kind: DocumentKind.Datenblatt })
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
            result.Add(ApplyTo(w, lookup, UnitOf(units, w.ZerezId)));
        }

        if (speicher is not null)
        {
            var lookup = await LookupAsync(ProductKind.Speicher, speicher.Hersteller, speicher.Modell, speicher.Datenblatt);
            speicher = ApplyTo(speicher, lookup, UnitOf(units, speicher.ZerezId));
        }
        return (result, speicher);
    }

    /// <summary>
    /// Liest die Einheiten zu den ZEREZ-IDs von Wechselrichtern und Speicher (je ID einmal). Nicht gefunden → Hinweis, aber nur,
    /// wenn der Leser aktiv ist; ein nicht eingerichteter Leser ist kein Hinweis (die Werte kommen dann aus Katalog und KI).
    /// </summary>
    private async Task<Dictionary<string, RegisteredUnit>> LookupUnitsAsync(
        IReadOnlyList<WechselrichterPosition> wechselrichter, Batteriespeicher? speicher, Action<string> warn, CancellationToken ct)
    {
        var units = new Dictionary<string, RegisteredUnit>(StringComparer.Ordinal);
        if (unitRegister is null)
            return units;

        var ids = wechselrichter.Select(w => w.ZerezId).Concat([speicher?.ZerezId])
            .Select(UnitRegisterService.Normalize).Where(id => id.Length > 0).Distinct(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            UnitLookup? lookup;
            try
            {
                lookup = await unitRegister.GetAsync(id, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Technischer Fehler des Lesers (Browser, Netz, Datenbank): keine Blockade, Rückfall auf Katalog und KI.
                // Nur der Typ ins Log: Meldungen von Playwright können Seiteninhalte enthalten.
                logger?.LogWarning("ZEREZ-Leser fehlgeschlagen ({ExceptionType}): Werte aus Katalog bzw. Datenblatt", ex.GetType().Name);
                warn($"ZEREZ-Abfrage technisch fehlgeschlagen ({ex.GetType().Name}), Werte aus Katalog bzw. Datenblatt: {id}");
                continue;
            }
            if (lookup is not null)
                units[id] = lookup.Unit;
            else if (unitRegister.IsActive)
                warn($"ZEREZ-ID nicht im Register gefunden, Werte aus Katalog bzw. Datenblatt: {id}");
            else
                logger?.LogDebug("ZEREZ-Leser nicht aktiv: Werte aus Katalog bzw. Datenblatt");
        }
        return units;
    }

    private static RegisteredUnit? UnitOf(Dictionary<string, RegisteredUnit> units, string? zerezId) =>
        units.GetValueOrDefault(UnitRegisterService.Normalize(zerezId));

    private WechselrichterPosition ApplyTo(WechselrichterPosition w, DatasheetLookup? lookup, RegisteredUnit? unit)
    {
        if (lookup is null && unit is null)
            return w;
        var v = lookup?.Values ?? new DatasheetValues();
        return w with
        {
            ScheinleistungKva = Pick("Scheinleistung", unit?.MaxScheinleistungKva, w.ScheinleistungKva, v.ScheinleistungKva),
            Phasen = Pick("Phasen", null, w.Phasen, v.Phasen),
            BemessungsstromA = Pick("Bemessungsstrom", unit?.BemessungsstromA, null, v.BemessungsstromA),
            Verschiebungsfaktor = v.Verschiebungsfaktor,
            UGroesserV = v.UGroesserV,
            WerteHerkunft = lookup is not null && v.FoundCount > 0 ? lookup.Origin : null,
        };
    }

    private Batteriespeicher ApplyTo(Batteriespeicher s, DatasheetLookup? lookup, RegisteredUnit? unit)
    {
        if (lookup is null && unit is null)
            return s;
        var v = lookup?.Values ?? new DatasheetValues();
        return s with
        {
            Kopplung = s.Kopplung ?? v.Kopplung,
            NutzbareKapazitaetKwh = v.NutzbareKapazitaetKwh,
            Phasen = v.Phasen,
            Inselnetzfaehig = v.Inselnetzfaehig,
            UmrichterHersteller = v.UmrichterHersteller,
            UmrichterTyp = v.UmrichterTyp,
            ScheinleistungKva = Pick("Speicher-Scheinleistung", unit?.MaxScheinleistungKva, null, v.ScheinleistungKva),
            WirkleistungKw = Pick("Speicher-Wirkleistung", unit?.MaxWirkleistungKw, null, v.WirkleistungKw),
            BemessungsstromA = Pick("Speicher-Bemessungsstrom", unit?.BemessungsstromA, null, v.BemessungsstromA),
            Verschiebungsfaktor = v.Verschiebungsfaktor,
            WerteHerkunft = lookup is not null && v.FoundCount > 0 ? lookup.Origin : null,
        };
    }

    /// <summary>Rangfolge ZEREZ → Katalog → KI-Datenblatt; protokolliert nur Feldname und Quelle.</summary>
    private T? Pick<T>(string field, T? zerez, T? catalog, T? datasheet) where T : struct
    {
        if (zerez is not null)
        {
            logger?.LogDebug("Datenkarte: {Feld} aus {Quelle}", field, "ZEREZ");
            return zerez;
        }
        if (catalog is not null)
        {
            logger?.LogDebug("Datenkarte: {Feld} aus {Quelle}", field, "Katalog");
            return catalog;
        }
        if (datasheet is not null)
            logger?.LogDebug("Datenkarte: {Feld} aus {Quelle}", field, "Datenblatt (KI)");
        return datasheet;
    }
}
