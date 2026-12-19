using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.Notifications;
using PvAutopilot.Core.Orders;
using PvAutopilot.Core.Submission;
using PvAutopilot.Sources.HubSpot.Api;
using PvAutopilot.Sources.HubSpot.Mapping;

namespace PvAutopilot.Sources.HubSpot;

/// <summary>
/// Überträgt einen unterschriebenen Reonic-Auftrag an den HubSpot-Deal (docs/konzept/reonic-hubspot-auftrag.md):
/// je Position ein Artikel (Line Item, Bruttopreis je Stück), die <c>Auftrag*</c>-Properties und das unterschriebene PDF.
/// Ziel ist immer der Deal (<see cref="DealObjectTypeId"/>), weil die ID aus <c>integrations.hubspotDealId</c> stammt –
/// unabhängig von <see cref="HubSpotOptions.ObjectTypeId"/>.
/// </summary>
/// <remarks>
/// Schreibt nur mit <see cref="HubSpotOptions.WriteEnabled"/>; sonst Vorschau (gelesen werden Deal und Artikel-Verknüpfungen).
/// Idempotenz: Artikel über <see cref="HubSpotWriteOnce"/> (<see cref="LineItemKey"/>), PDF über den Ablage-Schlüssel
/// <c>order-pdf:&lt;signatur&gt;</c>. Vor dem ersten Write beansprucht die Signatur den Deal im Ledger (<see cref="OrderKey"/> =
/// Signatur-ID, Anspruch statt Abschluss): eine andere Signatur bzw. ein anderes Projekt am selben Deal schreibt danach nichts,
/// auch wenn die erste Übertragung abgebrochen ist, und legt nur eine Aufgabe an. Nichts wird gelöscht oder ersetzt.
/// Ein dauerhaft abgelehnter PATCH der Auftrags-Properties (400, 404, 409, 422; <see cref="IsPermanentValidation"/>) alarmiert einmal und blockiert den Rest nicht.
/// Die lesbare NAB-Karte (<see cref="PublishNabCardAsync"/>) schreibt der Sink einmal je Deal und Signatur (<see cref="NabCardKey"/>).
/// Schalter <see cref="OrderTransferOptions.LineItems"/> = <c>false</c>: keine Artikel-Aufrufe (weder Anlegen noch Zählen).
/// „Auftrag erhalten“ (<see cref="MarkOrderReceivedAsync"/>) und Angebotslinks (<see cref="PublishOfferLinksAsync"/>) lesen den
/// Deal vorher und schreiben nur Änderungen.
/// Logs enthalten nur Deal-ID, Signatur-ID, Stage-IDs, Anzahlen und Property-Namen – nie Namen, Preise, Texte, Dateinamen, Links.
/// </remarks>
public sealed class HubSpotOrderSink(
    HubSpotApiClient api,
    HubSpotWriteOnce once,
    ICrmWriteLedger ledger,
    HubSpotTaskSink tasks,
    HubSpotDocumentArchive archive,
    IOperatorAlert alert,
    IOptions<HubSpotOptions> options,
    IOptions<OrderTransferOptions> transfer,
    ILogger<HubSpotOrderSink> logger) : ICrmOrderSink
{
    public const string DealObjectTypeId = "0-3";
    public const string LineItemObjectType = "line_items";
    public const string WriteType = "Artikel";
    public const string PropertiesWriteType = "Auftrag-Properties";
    public const string NabCardWriteType = "NAB-Karte";
    public const string OrderReceivedWriteType = "Auftrag-erhalten";
    public const string OfferLinksWriteType = "Angebotslinks";

    /// <summary>Von HubSpot vorgegebene Property des Deals (kein Kundenfeld): Stage in der Pipeline.</summary>
    public const string DealStageProperty = HubSpotOptionsValidator.DealStageProperty;

    public static string OrderReceivedPatchAlertKey(string signatureRequestId) => $"alert:order-received-patch:{signatureRequestId}";
    public static string OfferLinksPatchAlertKey(string dealId) => $"alert:offer-links-patch:{dealId}";

    public bool OfferLinksConfigured =>
        options.Value.PropertyName(HubSpotPropertyKeys.ReonicAngebotExtern) is not null
        || options.Value.PropertyName(HubSpotPropertyKeys.ReonicAngebotIntern) is not null;

    public const string SecondSignatureTaskTitle = "Zweite Unterschrift in Reonic – Auftrag nicht übernommen";
    public const string ForeignItemsTaskTitle = "Artikel am Deal prüfen (nicht vom PV Autopilot)";

    public static string OrderKey(string dealId) => $"order:{dealId}";
    public static string LineItemKey(string dealId, string signatureRequestId, int index) =>
        $"lineitem:{dealId}:{signatureRequestId}:{index.ToString(CultureInfo.InvariantCulture)}";
    public static string PdfArchiveKey(string signatureRequestId) => $"order-pdf:{signatureRequestId}";
    public static string SecondSignatureTaskKey(string signatureRequestId) => $"order-second-signature:{signatureRequestId}";
    public static string ForeignItemsTaskKey(string signatureRequestId) => $"order-foreign-items:{signatureRequestId}";
    public static string PatchAlertKey(string signatureRequestId) => $"alert:order-patch:{signatureRequestId}";
    public static string NabCardKey(string dealId, string signatureRequestId) => $"nabcard:{dealId}:{signatureRequestId}";
    public static string NabCardPatchAlertKey(string signatureRequestId) => $"alert:nabcard-patch:{signatureRequestId}";

    /// <summary>Aufgabe zur Auftragsübernahme, immer am Deal <c>0-3</c>; vorher wird geprüft (lesend), ob der Deal existiert.</summary>
    public async Task<bool> CreateOrderTaskAsync(string dealId, string taskKey, string title, string body, CancellationToken ct)
    {
        if (await api.GetObjectAsync(DealObjectTypeId, dealId, [], ct) is null)
        {
            logger.LogWarning("Aufgabe {WriteKey} nicht angelegt: HubSpot-Deal {DealId} nicht gefunden", taskKey, dealId);
            return false;
        }
        // Ohne WriteEnabled nur Debug-Log (HubSpotTaskSink).
        await tasks.CreateTaskAsync(DealObjectTypeId, dealId, taskKey, title, body, ct);
        return true;
    }

    public async Task<OrderPublishResult> PublishAsync(SignedOrder order, byte[]? signedPdf, CancellationToken ct)
    {
        var dealId = order.CrmProjectId?.Trim();
        var signature = order.SignatureRequestId?.Trim();
        if (string.IsNullOrEmpty(dealId) || string.IsNullOrEmpty(signature))
            throw new ArgumentException("Auftrag ohne Deal-ID oder Signatur-ID kann nicht übertragen werden.", nameof(order));

        var o = options.Value;
        logger.LogInformation("Auftragsübernahme nach HubSpot-Deal {DealId} gestartet: Signatur {SignatureRequestId}, {PositionCount} Positionen",
            dealId, signature, order.Positions.Count);

        // Lesend, auch ohne WriteEnabled: Deal muss existieren.
        if (await api.GetObjectAsync(DealObjectTypeId, dealId, [], ct) is null)
        {
            logger.LogWarning("Auftragsübernahme: HubSpot-Deal {DealId} nicht gefunden (Signatur {SignatureRequestId})", dealId, signature);
            return new OrderPublishResult { SkipReason = OrderSkipReasons.DealNotFound };
        }

        var properties = OrderPropertyMapper.Map(order, o);
        var propertyNames = properties.Keys.Order(StringComparer.Ordinal).ToList();
        // Schalter Reonic:OrderTransfer:LineItems: ohne Artikel keine Line-Item-Aufrufe (auch kein Zählen fremder Artikel).
        var lineItems = transfer.Value.LineItems;
        var lineItemCount = lineItems ? order.Positions.Count : 0;

        // Deal beanspruchen, bevor irgendetwas geschrieben wird. Ohne WriteEnabled nur nachsehen.
        var claim = await ledger.FindAsync(OrderKey(dealId), ct);
        if (claim is null && o.WriteEnabled && !await ledger.RecordAsync(OrderKey(dealId), signature, CancellationToken.None))
            claim = await ledger.FindAsync(OrderKey(dealId), ct);

        // Zweite, andere Unterschrift (oder anderes Projekt) zum selben Deal: nichts schreiben, nur Aufgabe.
        if (claim is { } previous && previous.ExternalId != signature)
        {
            logger.LogWarning("Auftragsübernahme für Deal {DealId}: Signatur {SignatureRequestId} abweichend von der übertragenen {PreviousSignatureRequestId}, nichts geschrieben",
                dealId, signature, previous.ExternalId);
            await tasks.CreateTaskAsync(DealObjectTypeId, dealId, SecondSignatureTaskKey(signature), SecondSignatureTaskTitle,
                "In Reonic wurde zu diesem Deal eine weitere Unterschrift gemeldet. Der Autopilot hat die Daten der ersten Unterschrift "
                + "übernommen und nichts ersetzt. Bitte Artikel und Auftragsdaten am Deal prüfen und gegebenenfalls von Hand anpassen.", ct);
            return new OrderPublishResult
            {
                SkipReason = OrderSkipReasons.SecondSignature, LineItemCount = lineItemCount,
                PropertyNames = propertyNames, PdfStored = signedPdf is not null,
            };
        }

        var foreign = lineItems ? await CountForeignLineItemsAsync(dealId, signature, order.Positions.Count, ct) : 0;

        if (!o.WriteEnabled)
        {
            logger.LogDebug("HubSpot-{WriteType} für Deal {DealId} übersprungen (WriteEnabled=false): Signatur {SignatureRequestId}, "
                + "{LineItemCount} Artikel, Properties {PropertyNames}, PDF {HasPdf}, {ForeignLineItems} fremde Artikel",
                WriteType, dealId, signature, lineItemCount, propertyNames, signedPdf is not null, foreign);
            return new OrderPublishResult
            {
                SkipReason = OrderSkipReasons.WriteDisabled, LineItemCount = lineItemCount,
                PropertyNames = propertyNames, PdfStored = signedPdf is not null, ForeignLineItems = foreign,
            };
        }

        if (foreign > 0)
        {
            logger.LogInformation("Deal {DealId} hat {ForeignLineItems} Artikel, die nicht vom Autopiloten stammen: Aufgabe", dealId, foreign);
            await tasks.CreateTaskAsync(DealObjectTypeId, dealId, ForeignItemsTaskKey(signature), ForeignItemsTaskTitle,
                $"Am Deal hängen {foreign} Artikel, die nicht aus der Reonic-Unterschrift stammen (z. B. aus der bisherigen Übertragung). "
                + "Der Autopilot hat sie nicht verändert und die Artikel des unterschriebenen Angebots zusätzlich angelegt. Bitte Dubletten von Hand entfernen.",
                ct);
        }

        if (lineItems)
        {
            for (var i = 0; i < order.Positions.Count; i++)
            {
                var position = order.Positions[i];
                var index = i;
                await once.RunAsync(WriteType, dealId, LineItemKey(dealId, signature, index), token =>
                    api.CreateAssociatedObjectAsync(LineItemObjectType, LineItemProperties(position, index), DealObjectTypeId, dealId, token), ct);
            }
            logger.LogInformation("Auftragsübernahme Deal {DealId}: {LineItemCount} Artikel angelegt bzw. vorhanden", dealId, order.Positions.Count);
        }
        else
            logger.LogDebug("HubSpot-{WriteType} für Deal {DealId} übersprungen: Reonic:OrderTransfer:LineItems=false", WriteType, dealId);

        var propertiesRejected = false;
        if (properties.Count > 0)
        {
            try
            {
                await api.UpdateObjectAsync(DealObjectTypeId, dealId, properties, ct);
                logger.LogInformation("HubSpot-{WriteType} für Deal {DealId} geschrieben: {PropertyNames}", PropertiesWriteType, dealId, propertyNames);
            }
            catch (HttpRequestException ex) when (IsPermanentValidation(ex.StatusCode))
            {
                propertiesRejected = true;
                await PatchRejectedAsync(dealId, order.PlanningProjectId, signature, (int)ex.StatusCode!.Value, propertyNames, ct);
            }
        }
        else
            logger.LogDebug("HubSpot-{WriteType} für Deal {DealId} übersprungen: keine Auftrag-Property konfiguriert", PropertiesWriteType, dealId);

        // Der Dienst lädt ohne Reonic:OrderTransfer:SignedPdf kein PDF; hier zusätzlich abgesichert.
        if (signedPdf is not null && transfer.Value.SignedPdf)
        {
            await archive.StoreAsync(DealObjectTypeId, dealId,
                [new GeneratedDocument(PdfFileName(order, o), "application/pdf", signedPdf, PdfArchiveKey(signature))], ct);
            logger.LogInformation("Auftragsübernahme Deal {DealId}: unterschriebenes PDF abgelegt (Signatur {SignatureRequestId})", dealId, signature);
        }

        logger.LogInformation("Auftragsübernahme nach HubSpot-Deal {DealId} abgeschlossen: Signatur {SignatureRequestId}", dealId, signature);
        return new OrderPublishResult
        {
            Written = true, LineItemCount = lineItemCount, PropertyNames = propertyNames,
            PdfStored = signedPdf is not null, ForeignLineItems = foreign, PropertiesRejected = propertiesRejected,
        };
    }

    /// <summary>
    /// Schreibt die NAB-Karte mit einem <c>PATCH</c> an den Deal: <c>NabDatenkarte</c> (Text), <c>NabStatus</c> (Optionswert aus
    /// <see cref="HubSpotOptions.NabStatusValues"/>), <c>NabFehlendeDaten</c> (Liste, leer wenn vollständig) und
    /// <c>NabZuletztAktualisiert</c> (Epoch-ms). Nicht zugeordnete Keys werden ausgelassen, ohne Zuordnung wird nichts geschrieben.
    /// Höchstens einmal je Deal und Signatur (<see cref="NabCardKey"/> über <see cref="HubSpotWriteOnce"/>): eine wiederholte
    /// Übernahme überschreibt keine Handkorrekturen. 400/404/409/422 (<see cref="IsPermanentValidation"/>): Error-Log und einmal Alarm (<see cref="NabCardPatchAlertKey"/>),
    /// kein Ledger-Eintrag (ein späterer Lauf nach korrigierter Konfiguration schreibt). Kartentext und Werte nie im Log.
    /// </summary>
    public async Task<bool> PublishNabCardAsync(string dealId, string signatureRequestId, NabCard card, CancellationToken ct)
    {
        var o = options.Value;
        var properties = NabCardProperties(card, o);
        var propertyNames = properties.Keys.Order(StringComparer.Ordinal).ToList();
        if (properties.Count == 0)
        {
            logger.LogDebug("HubSpot-{WriteType} für Deal {DealId} übersprungen: keine Nab*-Property konfiguriert", NabCardWriteType, dealId);
            return false;
        }
        if (!o.WriteEnabled)
        {
            logger.LogDebug("HubSpot-{WriteType} für Deal {DealId} übersprungen (WriteEnabled=false): Signatur {SignatureRequestId}, "
                + "Properties {PropertyNames}, vollständig {Complete}, {ProblemCount} Lücken",
                NabCardWriteType, dealId, signatureRequestId, propertyNames, card.Complete, card.ProblemCount);
            return false;
        }

        try
        {
            await once.RunAsync(NabCardWriteType, dealId, NabCardKey(dealId, signatureRequestId), async token =>
            {
                await api.UpdateObjectAsync(DealObjectTypeId, dealId, properties, token);
                return dealId;
            }, ct);
            return true;
        }
        catch (HttpRequestException ex) when (IsPermanentValidation(ex.StatusCode))
        {
            var statusCode = (int)ex.StatusCode!.Value;
            logger.LogError("HubSpot-{WriteType} für Deal {DealId} (Signatur {SignatureRequestId}) dauerhaft abgelehnt: HTTP {StatusCode}",
                NabCardWriteType, dealId, signatureRequestId, statusCode);
            await AlertOnceAsync(NabCardPatchAlertKey(signatureRequestId),
                $"HubSpot: NAB-Karte für Deal {dealId} abgelehnt",
                $"PATCH der NAB-Karte am Deal {dealId} (Signatur {signatureRequestId}): HTTP {statusCode}. Artikel und PDF "
                + "sind davon nicht betroffen. Bitte HubSpot:Properties (Nab*), HubSpot:NabStatusValues und die Property-Typen prüfen: "
                + $"{string.Join(", ", propertyNames)}. " + RetryHint(null, signatureRequestId),
                ct);
            return false;
        }
    }

    /// <summary>
    /// „Auftrag erhalten“ am Deal <c>0-3</c>: liest <c>dealstage</c> und die Reonic-Projekt-ID (<see cref="HubSpotOptions.DealReonicProjectIdProperty"/>),
    /// dann ein <c>PATCH</c> mit nur den nötigen Änderungen:
    /// <list type="bullet">
    /// <item><c>dealstage</c> → <see cref="HubSpotOptions.OrderReceivedDealStage"/>, nur wenn die aktuelle Stage in
    /// <see cref="HubSpotOptions.OrderReceivedFromStages"/> steht (schon dort oder später → nichts, nie zurück)</item>
    /// <item>Reonic-Projekt-ID, nur wenn am Deal leer (ein abweichender Wert bleibt, Warnung)</item>
    /// </list>
    /// Nur mit <see cref="HubSpotOptions.WriteEnabled"/>, sonst Vorschau. 400/404/409/422: Error-Log und einmal Alarm je Signatur
    /// (<see cref="OrderReceivedPatchAlertKey"/>); 401/403/429/5xx werfen (Retry; der Zustand wird erneut gelesen).
    /// </summary>
    public async Task<OrderReceivedResult> MarkOrderReceivedAsync(string dealId, string planningProjectId, string signatureRequestId, CancellationToken ct)
    {
        var o = options.Value;
        var targetStage = string.IsNullOrWhiteSpace(o.OrderReceivedDealStage) ? null : o.OrderReceivedDealStage.Trim();
        var idProperty = o.DealReonicProjectIdProperty;
        if (targetStage is null && idProperty is null)
        {
            logger.LogDebug("HubSpot-{WriteType} für Deal {DealId} übersprungen: weder OrderReceivedDealStage noch ReonicProjectId konfiguriert",
                OrderReceivedWriteType, dealId);
            return new OrderReceivedResult();
        }

        string[] read = [.. new[] { targetStage is null ? null : DealStageProperty, idProperty }.OfType<string>()];
        var deal = await api.GetObjectAsync(DealObjectTypeId, dealId, read, ct);
        if (deal is null)
        {
            logger.LogWarning("HubSpot-{WriteType}: Deal {DealId} nicht gefunden (Signatur {SignatureRequestId})", OrderReceivedWriteType, dealId, signatureRequestId);
            return new OrderReceivedResult { DealNotFound = true };
        }

        var properties = new Dictionary<string, string>(StringComparer.Ordinal);
        if (targetStage is not null)
        {
            var current = deal.Value(DealStageProperty);
            if (string.Equals(current, targetStage, StringComparison.OrdinalIgnoreCase))
                logger.LogDebug("Deal {DealId} steht schon in Stage {DealStage}", dealId, current);
            else if (o.IsOrderReceivedFromStage(current))
                properties[DealStageProperty] = targetStage;
            else
                logger.LogInformation("Deal {DealId}: Stage {DealStage} ist keine erlaubte Ausgangs-Stage für „Auftrag erhalten“, nicht verschoben",
                    dealId, current);
        }
        if (idProperty is not null)
        {
            var current = deal.Value(idProperty);
            if (current is null)
                properties[idProperty] = planningProjectId;
            else if (!string.Equals(current, planningProjectId, StringComparison.OrdinalIgnoreCase))
                logger.LogWarning("Deal {DealId}: Reonic-Projekt-ID am Deal {DealReonicProjectId} weicht von {ReonicProjectId} ab, nicht überschrieben",
                    dealId, current, planningProjectId);
        }

        var result = new OrderReceivedResult
        {
            StageChanged = properties.ContainsKey(DealStageProperty),
            PlanningProjectIdSet = idProperty is not null && properties.ContainsKey(idProperty),
        };
        var propertyNames = properties.Keys.Order(StringComparer.Ordinal).ToList();
        if (properties.Count == 0)
            return result;
        if (!o.WriteEnabled)
        {
            logger.LogDebug("HubSpot-{WriteType} für Deal {DealId} übersprungen (WriteEnabled=false): Signatur {SignatureRequestId}, Properties {PropertyNames}",
                OrderReceivedWriteType, dealId, signatureRequestId, propertyNames);
            return result;
        }

        try
        {
            await api.UpdateObjectAsync(DealObjectTypeId, dealId, properties, ct);
            logger.LogInformation("HubSpot-{WriteType} für Deal {DealId} geschrieben (Signatur {SignatureRequestId}): {PropertyNames}, Stage {DealStage}",
                OrderReceivedWriteType, dealId, signatureRequestId, propertyNames, result.StageChanged ? targetStage : null);
            return result with { Written = true };
        }
        catch (HttpRequestException ex) when (IsPermanentValidation(ex.StatusCode))
        {
            var statusCode = (int)ex.StatusCode!.Value;
            logger.LogError("HubSpot-{WriteType} für Deal {DealId} (Signatur {SignatureRequestId}) dauerhaft abgelehnt: HTTP {StatusCode}",
                OrderReceivedWriteType, dealId, signatureRequestId, statusCode);
            await AlertOnceAsync(OrderReceivedPatchAlertKey(signatureRequestId),
                $"HubSpot: „Auftrag erhalten“ für Deal {dealId} abgelehnt",
                $"PATCH am Deal {dealId} (Signatur {signatureRequestId}): HTTP {statusCode}. Bitte HubSpot:OrderReceivedDealStage (Stage-ID der Pipeline "
                + $"des Deals) und die Zuordnung ReonicProjectId prüfen: {string.Join(", ", propertyNames)}. "
                + RetryHint(planningProjectId, signatureRequestId),
                ct);

            // Kombinierter PATCH abgelehnt (z. B. Projekt-ID-Property falsch oder falscher Typ): die Stage allein trotzdem setzen,
            // damit eine fehlerhafte Zuordnung die Pipeline nicht blockiert. Der Alarm oben bleibt. Nicht bei 404 (Deal fehlt).
            if (result.StageChanged && properties.Count > 1 && statusCode != 404)
                return await StageOnlyAsync(dealId, targetStage!, signatureRequestId, ct);
            return new OrderReceivedResult { Rejected = true };
        }
    }

    /// <summary>Zweiter Versuch nach abgelehntem kombiniertem PATCH: nur <c>dealstage</c>. Erneut 4xx → abgelehnt (kein zweiter Alarm).</summary>
    private async Task<OrderReceivedResult> StageOnlyAsync(string dealId, string targetStage, string signatureRequestId, CancellationToken ct)
    {
        try
        {
            await api.UpdateObjectAsync(DealObjectTypeId, dealId, new Dictionary<string, string> { [DealStageProperty] = targetStage }, ct);
            logger.LogInformation("HubSpot-{WriteType} für Deal {DealId} (Signatur {SignatureRequestId}): nur Stage {DealStage} geschrieben",
                OrderReceivedWriteType, dealId, signatureRequestId, targetStage);
            return new OrderReceivedResult { Written = true, StageChanged = true, Rejected = true };
        }
        catch (HttpRequestException ex) when (IsPermanentValidation(ex.StatusCode))
        {
            logger.LogError("HubSpot-{WriteType} für Deal {DealId} (Signatur {SignatureRequestId}): auch nur die Stage abgelehnt, HTTP {StatusCode}",
                OrderReceivedWriteType, dealId, signatureRequestId, (int)ex.StatusCode!.Value);
            return new OrderReceivedResult { Rejected = true };
        }
    }

    /// <summary>
    /// Angebotslinks am Deal <c>0-3</c> (<c>ReonicAngebotExtern</c>, <c>ReonicAngebotIntern</c>): nur zugeordnete Properties und
    /// vorhandene Links; der Deal wird vorher gelesen, gleiche Werte werden nicht geschrieben (idempotent). Nur mit
    /// <see cref="HubSpotOptions.WriteEnabled"/>. 400/404/409/422: Error-Log und einmal Alarm je Deal (<see cref="OfferLinksPatchAlertKey"/>).
    /// Die Links erscheinen nie im Log.
    /// </summary>
    public async Task<OfferLinksOutcome> PublishOfferLinksAsync(string dealId, string? externalUrl, string? internalUrl, CancellationToken ct)
    {
        var o = options.Value;
        var wanted = new Dictionary<string, string>(StringComparer.Ordinal);
        if (o.PropertyName(HubSpotPropertyKeys.ReonicAngebotExtern) is { } externalName && !string.IsNullOrWhiteSpace(externalUrl))
            wanted[externalName] = externalUrl.Trim();
        if (o.PropertyName(HubSpotPropertyKeys.ReonicAngebotIntern) is { } internalName && !string.IsNullOrWhiteSpace(internalUrl))
            wanted[internalName] = internalUrl.Trim();
        if (wanted.Count == 0)
        {
            logger.LogDebug("HubSpot-{WriteType} für Deal {DealId} übersprungen: keine ReonicAngebot*-Property zugeordnet bzw. kein Link",
                OfferLinksWriteType, dealId);
            return OfferLinksOutcome.NotConfigured;
        }

        var deal = await api.GetObjectAsync(DealObjectTypeId, dealId, wanted.Keys, ct);
        if (deal is null)
        {
            logger.LogWarning("HubSpot-{WriteType}: Deal {DealId} nicht gefunden", OfferLinksWriteType, dealId);
            return OfferLinksOutcome.DealNotFound;
        }

        var changed = wanted.Where(p => !string.Equals(deal.Value(p.Key), p.Value, StringComparison.Ordinal))
            .ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var propertyNames = changed.Keys.Order(StringComparer.Ordinal).ToList();
        if (changed.Count == 0)
        {
            logger.LogInformation("HubSpot-{WriteType} für Deal {DealId} unverändert", OfferLinksWriteType, dealId);
            return OfferLinksOutcome.Unchanged;
        }
        if (!o.WriteEnabled)
        {
            logger.LogDebug("HubSpot-{WriteType} für Deal {DealId} übersprungen (WriteEnabled=false): Properties {PropertyNames}",
                OfferLinksWriteType, dealId, propertyNames);
            return OfferLinksOutcome.WriteDisabled;
        }

        try
        {
            await api.UpdateObjectAsync(DealObjectTypeId, dealId, changed, ct);
            logger.LogInformation("HubSpot-{WriteType} für Deal {DealId} geschrieben: {PropertyNames}", OfferLinksWriteType, dealId, propertyNames);
            return OfferLinksOutcome.Written;
        }
        catch (HttpRequestException ex) when (IsPermanentValidation(ex.StatusCode))
        {
            var statusCode = (int)ex.StatusCode!.Value;
            logger.LogError("HubSpot-{WriteType} für Deal {DealId} dauerhaft abgelehnt: HTTP {StatusCode}", OfferLinksWriteType, dealId, statusCode);
            await AlertOnceAsync(OfferLinksPatchAlertKey(dealId),
                $"HubSpot: Angebotslinks für Deal {dealId} abgelehnt",
                $"PATCH der Angebotslinks am Deal {dealId}: HTTP {statusCode}. Bitte HubSpot:Properties (ReonicAngebotExtern, ReonicAngebotIntern) "
                + $"und die Property-Typen (Text bzw. URL) prüfen: {string.Join(", ", propertyNames)}. Danach das Projekt in Reonic erneut in die "
                + "Spalte „Detailplanung fertig“ setzen.",
                ct);
            return OfferLinksOutcome.Rejected;
        }
    }

    /// <summary>Properties der NAB-Karte; nur zugeordnete Keys.</summary>
    public static Dictionary<string, string> NabCardProperties(NabCard card, HubSpotOptions o)
    {
        var properties = new Dictionary<string, string>(StringComparer.Ordinal);
        void Set(string key, string value)
        {
            if (o.PropertyName(key) is { } name)
                properties[name] = value;
        }

        Set(HubSpotPropertyKeys.NabDatenkarte, card.Text);
        Set(HubSpotPropertyKeys.NabStatus, (card.Complete ? o.NabStatusValues.Complete : o.NabStatusValues.Incomplete).Trim());
        Set(HubSpotPropertyKeys.NabFehlendeDaten, card.Complete ? string.Empty : card.MissingText);
        Set(HubSpotPropertyKeys.NabZuletztAktualisiert, card.CreatedAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture));
        return properties;
    }

    /// <summary>
    /// 400/404/409/422 (z. B. Property-Name falsch, Wert passt nicht zum Property-Typ): Wiederholen hilft nicht. Error-Log und einmal
    /// je Signatur ein Alarm (<see cref="PatchAlertKey"/>), danach geht die Übertragung weiter.
    /// </summary>
    private async Task PatchRejectedAsync(string dealId, string? planningProjectId, string signature, int statusCode, IReadOnlyList<string> propertyNames, CancellationToken ct)
    {
        logger.LogError("HubSpot-{WriteType} für Deal {DealId} (Signatur {SignatureRequestId}) dauerhaft abgelehnt: HTTP {StatusCode}",
            PropertiesWriteType, dealId, signature, statusCode);

        // Nur IDs, Statuscode und Property-Namen, keine Werte.
        await AlertOnceAsync(PatchAlertKey(signature),
            $"HubSpot: Auftrags-Properties für Deal {dealId} abgelehnt",
            $"PATCH der Auftrags-Properties am Deal {dealId} (Signatur {signature}): HTTP {statusCode}. Artikel und PDF wurden übertragen. "
            + $"Bitte HubSpot:Properties (Auftrag*) und die Property-Typen (Datum, Zahl, Text, Checkbox) prüfen: {string.Join(", ", propertyNames)}. "
            + RetryHint(planningProjectId, signature),
            ct);
    }

    /// <summary>
    /// Dauerhaft abgelehnter Write wegen Konfiguration bzw. Daten: 400, 404, 409, 422. Alles andere (401/403 = Token/Scope,
    /// 429, 5xx) ist technisch und wirft weiter (Hangfire-Retry, danach Alarm des Jobs). Absichtlich enger als
    /// <see cref="HubSpotStatusSink.IsPermanent"/>.
    /// </summary>
    public static bool IsPermanentValidation(System.Net.HttpStatusCode? status) =>
        status is { } code && (int)code is 400 or 404 or 409 or 422;

    /// <summary>
    /// Nachhol-Weg mit ausdrücklicher Signatur (Admin-Endpunkt <c>POST /admin/reonic/projects/{projectId}/order-sync</c>); ohne
    /// bekannte Reonic-Projekt-ID ein Platzhalter.
    /// </summary>
    public static string RetryHint(string? planningProjectId, string signatureRequestId) =>
        "Nach der Korrektur nachholen über POST /admin/reonic/projects/"
        + (string.IsNullOrWhiteSpace(planningProjectId) ? "<Reonic-Projekt>" : planningProjectId.Trim())
        + $"/order-sync?signatureRequestId={signatureRequestId} (Header X-Admin-Key).";

    /// <summary>Alarm höchstens einmal je Schlüssel: Ledger prüfen → senden → festhalten. Betreff und Text nur mit IDs und Namen.</summary>
    private async Task AlertOnceAsync(string key, string subject, string body, CancellationToken ct)
    {
        if (await ledger.FindAsync(key, ct) is not null)
        {
            logger.LogDebug("Alarm {WriteKey} schon gesendet", key);
            return;
        }
        await alert.SendAsync(subject, body, null, ct);
        await ledger.RecordAsync(key, "alert", CancellationToken.None);
    }

    /// <summary>Verknüpfte Artikel des Deals minus die eigenen dieser Signatur (laut Ledger).</summary>
    private async Task<int> CountForeignLineItemsAsync(string dealId, string signature, int positionCount, CancellationToken ct)
    {
        var associated = await api.GetAssociatedIdsAsync(DealObjectTypeId, dealId, LineItemObjectType, ct);
        if (associated.Count == 0)
            return 0;

        var own = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < positionCount; i++)
        {
            if (await ledger.FindAsync(LineItemKey(dealId, signature, i), ct) is { } record)
                own.Add(record.ExternalId);
        }
        return associated.Count(id => !own.Contains(id));
    }

    /// <summary>Artikel-Properties: Name, Menge, Bruttopreis je Stück, Artikelnummer, Langtext, Position.</summary>
    public static Dictionary<string, string> LineItemProperties(OrderPosition position, int index)
    {
        var properties = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["name"] = position.DisplayName,
            ["quantity"] = position.Quantity.ToString(CultureInfo.InvariantCulture),
            ["hs_position_on_quote"] = index.ToString(CultureInfo.InvariantCulture),
        };
        if (position.UnitPriceGross is { } gross)
            properties["price"] = gross.ToString(CultureInfo.InvariantCulture);
        if (position.ArticleNumber is { Length: > 0 } sku)
            properties["hs_sku"] = sku;
        if (position.Description is { Length: > 0 } description)
            properties["description"] = description;
        return properties;
    }

    /// <summary>„Auftrag unterschrieben &lt;yyyy-MM-dd&gt;.pdf“ (Kalendertag in der Instanz-Zeitzone), ohne Kundennamen.</summary>
    public static string PdfFileName(SignedOrder order, HubSpotOptions options) =>
        order.SignedAt is { } at
            ? $"Auftrag unterschrieben {OrderPropertyMapper.SignedDay(at, options.ResolveTimeZone()).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.pdf"
            : "Auftrag unterschrieben.pdf";
}
