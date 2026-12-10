using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.Notifications;
using PvAutopilot.Core.Sources;

namespace PvAutopilot.Core.Orders;

/// <summary>
/// Überträgt einen unterschriebenen Auftrag aus der Planungssoftware ins CRM (docs/konzept/reonic-hubspot-auftrag.md).
/// Eigener Ablauf außerhalb der Anmelde-State-Machine: startet keinen Vorgang.
/// </summary>
/// <remarks>
/// Fachliche Fehler enden ohne Exception: ohne bekanntes CRM-Objekt mit einem einmaligen Alarm an den Betreiber
/// (Schlüssel <c>alert:order:…</c> im <see cref="ICrmWriteLedger"/>), sonst mit genau einer Aufgabe am Deal
/// (<see cref="ICrmOrderSink.CreateOrderTaskAsync"/>, immer am Deal). Technische Fehler (Quelle/CRM nicht erreichbar)
/// werfen weiter; der Job wiederholt. Ebenso technisch: eine ausdrücklich übergebene Signatur (Webhook, Admin), die die
/// Quelle nicht oder nicht als unterschrieben sieht – das kann ein Zwischenstand in Reonic sein.
/// <para>
/// Nach einer erfolgreichen Übertragung (auch der Vorschau ohne Schreibfreigabe) liest der Dienst die Planungsdaten
/// (<see cref="IPlanningDataSource"/>, dieselben wie für die Netzanmeldung) und schreibt daraus einmal je Deal und Signatur die
/// lesbare NAB-Karte (<see cref="ICrmOrderSink.PublishNabCardAsync"/>). Lücken stehen in der Karte; technische Lesefehler werfen
/// weiter (Retry, Artikel und PDF sind idempotent). Kartentext und Werte erscheinen nie im Log.
/// </para>
/// <para>
/// Schritt „Auftrag erhalten“ (nach der Übertragung, nicht bei zweiter Unterschrift): das Projekt in der Planungssoftware in die
/// konfigurierte Spalte verschieben (<see cref="IPlanningProjectBoard"/>, eigene Schreibfreigabe, nie zurück) und am Deal die Stage
/// vorwärts setzen bzw. die Projekt-ID eintragen (<see cref="ICrmOrderSink.MarkOrderReceivedAsync"/>). Jeder Schritt ist für sich
/// idempotent (Zustand wird vorher gelesen); eine dauerhaft abgelehnte Verschiebung (4xx) alarmiert einmal je Signatur.
/// </para>
/// <para>Schalter <see cref="OrderTransferOptions"/>: ohne <see cref="OrderTransferOptions.SignedPdf"/> wird kein PDF geladen.</para>
/// </remarks>
public sealed class OrderTransferService(
    ISignedOrderSource source,
    IPlanningDataSource planning,
    ICrmOrderSink sink,
    IOperatorAlert alert,
    ICrmWriteLedger ledger,
    TimeProvider time,
    IPlanningProjectBoard board,
    IOptions<OrderTransferOptions> options,
    ILogger<OrderTransferService> logger)
{
    public const string ProblemsTaskTitle = "Auftragsübernahme aus Reonic prüfen";
    public const string NotSignedTaskTitle = "Auftragsübernahme aus Reonic: keine gültige Unterschrift";

    public static string NotFoundAlertKey(string projectId) => $"alert:order:{projectId}:not-found";
    public static string NoDealAlertKey(string projectId, string? signatureRequestId) => $"alert:order:{projectId}:{SignatureOrNone(signatureRequestId)}:no-deal";
    public static string DealNotFoundAlertKey(string projectId, string? signatureRequestId) => $"alert:order:{projectId}:{SignatureOrNone(signatureRequestId)}:deal-not-found";
    public static string ProblemsTaskKey(string? signatureRequestId) => $"order-problems:{SignatureOrNone(signatureRequestId)}";
    public static string NotSignedTaskKey(string projectId, string? signatureRequestId) => $"order-not-signed:{projectId}:{SignatureOrNone(signatureRequestId)}";
    public static string PlanningMoveAlertKey(string signatureRequestId) => $"alert:reonic-move:{signatureRequestId}";
    public static string SignatureWithdrawnTaskKey(string signatureRequestId) => $"order-signature-withdrawn:{signatureRequestId}";

    public const string SignatureWithdrawnTaskTitle = "Unterschrift in Reonic zurückgezogen – Auftrag prüfen";

    /// <summary>
    /// Unterschrift in der Planungssoftware zurückgezogen: fachliche Aufgabe am Deal, idempotent je Signatur (Aufgaben-Schlüssel
    /// <see cref="SignatureWithdrawnTaskKey"/>). Kein automatisches Zurücksetzen: Artikel, Auftragsdaten, Deal-Stage und Spalte
    /// bleiben, ein Mensch entscheidet. Projekt bzw. Deal fehlt → einmal Alarm wie bei der Übernahme.
    /// </summary>
    /// <returns><c>true</c>, wenn die Aufgabe angelegt wurde bzw. (ohne Schreibfreigabe) angelegt würde.</returns>
    public async Task<bool> SignatureWithdrawnAsync(string planningProjectId, string signatureRequestId, CancellationToken ct)
    {
        var signature = signatureRequestId.Trim();
        logger.LogInformation("Zurückgezogene Unterschrift für Reonic-Projekt {ReonicProjectId} (Signatur {SignatureRequestId}) gestartet",
            planningProjectId, signature);

        // Nur für die Deal-ID; die Signatur ist nicht mehr unterschrieben, Positionen werden nicht gebraucht.
        var order = await source.GetSignedOrderAsync(planningProjectId, signature, ct);
        if (order is null)
        {
            logger.LogWarning("Zurückgezogene Unterschrift: Reonic-Projekt {ReonicProjectId} nicht gefunden", planningProjectId);
            await AlertOnceAsync(NotFoundAlertKey(planningProjectId),
                $"Auftragsübernahme: Reonic-Projekt {planningProjectId} nicht gefunden",
                $"Reonic meldete eine zurückgezogene Unterschrift (Signatur {signature}) für Projekt {planningProjectId}, das Projekt ist aber nicht lesbar.",
                ct);
            return false;
        }

        var dealId = string.IsNullOrWhiteSpace(order.CrmProjectId) ? null : order.CrmProjectId.Trim();
        if (dealId is null)
        {
            logger.LogWarning("Zurückgezogene Unterschrift für Reonic-Projekt {ReonicProjectId}: keine HubSpot-Deal-ID am Projekt", planningProjectId);
            await AlertOnceAsync(NoDealAlertKey(planningProjectId, signature),
                $"Auftragsübernahme: Reonic-Projekt {planningProjectId} ohne HubSpot-Deal",
                $"In Reonic wurde die Unterschrift {signature} am Projekt {planningProjectId} zurückgezogen; am Projekt ist kein HubSpot-Deal verknüpft "
                + "(integrations.hubspotDealId). Bitte Deal von Hand prüfen.",
                ct);
            return false;
        }

        var created = await sink.CreateOrderTaskAsync(dealId, SignatureWithdrawnTaskKey(signature), SignatureWithdrawnTaskTitle,
            "In Reonic wurde die Unterschrift zum Angebot zurückgezogen. Der Autopilot hat nichts zurückgenommen: übernommene Daten, "
            + "Deal-Stage und die Spalte in Reonic bleiben unverändert. Bitte prüfen und gegebenenfalls von Hand zurücksetzen.", ct);
        if (!created)
        {
            await DealNotFoundAsync(planningProjectId, signature, dealId, new OrderTransferResult { PlanningProjectId = planningProjectId }, ct);
            return false;
        }

        logger.LogInformation("Zurückgezogene Unterschrift für Reonic-Projekt {ReonicProjectId} (Signatur {SignatureRequestId}): Aufgabe am Deal {DealId}",
            planningProjectId, signature, dealId);
        return true;
    }

    /// <param name="signatureRequestId">Signaturanfrage aus dem Webhook bzw. Admin-Aufruf; <c>null</c> = die jüngste unterschriebene.</param>
    /// <exception cref="SignatureNotVisibleException">
    /// <paramref name="signatureRequestId"/> ist gesetzt, aber in der Quelle nicht vorhanden oder nicht unterschrieben (Retry).
    /// </exception>
    public async Task<OrderTransferResult> TransferAsync(string planningProjectId, string? signatureRequestId, CancellationToken ct)
    {
        signatureRequestId = string.IsNullOrWhiteSpace(signatureRequestId) ? null : signatureRequestId.Trim();
        logger.LogInformation("Auftragsübernahme für Reonic-Projekt {ReonicProjectId} gestartet (Signatur {SignatureRequestId})",
            planningProjectId, signatureRequestId);

        var order = await source.GetSignedOrderAsync(planningProjectId, signatureRequestId, ct);
        if (order is null)
        {
            logger.LogWarning("Auftragsübernahme: Reonic-Projekt {ReonicProjectId} nicht gefunden", planningProjectId);
            await AlertOnceAsync(NotFoundAlertKey(planningProjectId),
                $"Auftragsübernahme: Reonic-Projekt {planningProjectId} nicht gefunden",
                $"Reonic-Projekt {planningProjectId} (Signatur {signatureRequestId ?? "–"}) existiert nicht. Projekt-ID im Webhook bzw. Aufruf prüfen.",
                ct);
            return End(new OrderTransferResult
            {
                PlanningProjectId = planningProjectId, SignatureRequestId = signatureRequestId,
                SkipReason = OrderSkipReasons.ProjectNotFound,
            });
        }

        // Gemeldete Signatur (noch) nicht sichtbar oder nicht unterschrieben: technisch, damit der Job wiederholt und nach
        // dem letzten Versuch alarmiert. Ohne gegebene ID bleibt es fachlich (Aufgabe unten).
        if (signatureRequestId is not null && !order.IsSigned)
        {
            logger.LogWarning("Auftragsübernahme für Reonic-Projekt {ReonicProjectId}: gemeldete Signatur {SignatureRequestId} nicht gefunden oder nicht unterschrieben",
                planningProjectId, signatureRequestId);
            throw new SignatureNotVisibleException(planningProjectId, signatureRequestId);
        }

        var signature = order.SignatureRequestId ?? signatureRequestId;
        var dealId = string.IsNullOrWhiteSpace(order.CrmProjectId) ? null : order.CrmProjectId.Trim();
        var problems = order.Problems.ToList();
        OrderTransferResult Result(string? skipReason, OrderPublishResult? published = null) => new()
        {
            PlanningProjectId = planningProjectId,
            SignatureRequestId = signature,
            CrmProjectId = dealId,
            Written = published?.Written ?? false,
            SkipReason = skipReason ?? published?.SkipReason,
            LineItemCount = published?.LineItemCount ?? 0,
            PropertyNames = published?.PropertyNames ?? [],
            PdfStored = published?.PdfStored ?? false,
            ForeignLineItems = published?.ForeignLineItems ?? 0,
            PropertiesRejected = published?.PropertiesRejected ?? false,
            Problems = problems,
        };

        if (dealId is null)
        {
            logger.LogWarning("Auftragsübernahme für Reonic-Projekt {ReonicProjectId}: keine HubSpot-Deal-ID am Projekt", planningProjectId);
            await AlertOnceAsync(NoDealAlertKey(planningProjectId, signature),
                $"Auftragsübernahme: Reonic-Projekt {planningProjectId} ohne HubSpot-Deal",
                $"Am Reonic-Projekt {planningProjectId} (Signatur {signature ?? "–"}) ist kein HubSpot-Deal verknüpft "
                + "(integrations.hubspotDealId). Verknüpfung in Reonic herstellen und die Übernahme über den Admin-Endpunkt nachholen.",
                ct);
            return End(Result(OrderSkipReasons.NoDeal));
        }

        if (!order.IsSigned || signature is null)
        {
            logger.LogWarning("Auftragsübernahme für Reonic-Projekt {ReonicProjectId}: Signatur {SignatureRequestId} fehlt oder ist nicht unterschrieben",
                planningProjectId, signature);
            var created = await sink.CreateOrderTaskAsync(dealId, NotSignedTaskKey(planningProjectId, signature), NotSignedTaskTitle,
                ProblemText("Der Autopilot hat für dieses Reonic-Projekt keine gültige Unterschrift gefunden und nichts übernommen.", problems), ct);
            if (!created)
                return End(await DealNotFoundAsync(planningProjectId, signature, dealId, Result(OrderSkipReasons.DealNotFound), ct));
            return End(Result(OrderSkipReasons.NotSigned));
        }

        // Ohne Artikelübernahme (Reonic:OrderTransfer:LineItems=false) braucht die Übernahme keine Positionen: eine Variante ohne
        // Positionen blockiert „Auftrag erhalten“ dann nicht.
        if (order.VariantId is null || (order.Positions.Count == 0 && options.Value.LineItems))
        {
            // Ohne Positionen würden nur leere Werte geschrieben und die Unterschrift als übertragen markiert.
            if (order.VariantId is not null)
                problems.Add("Reonic: unterschriebene Variante ohne Positionen");
            logger.LogWarning("Auftragsübernahme für Reonic-Projekt {ReonicProjectId}, Signatur {SignatureRequestId}: keine Positionen, nichts übertragen",
                planningProjectId, signature);
            if (!await TaskForProblemsAsync(dealId, signature, problems, ct))
                return End(await DealNotFoundAsync(planningProjectId, signature, dealId, Result(OrderSkipReasons.DealNotFound), ct));
            return End(Result(OrderSkipReasons.VariantMissing));
        }

        byte[]? pdf = null;
        if (!options.Value.SignedPdf)
            logger.LogDebug("Auftragsübernahme für Reonic-Projekt {ReonicProjectId}: PDF abgeschaltet (Reonic:OrderTransfer:SignedPdf=false)", planningProjectId);
        else if (order.SignedPdf is { } pdfRef)
        {
            pdf = await source.DownloadAsync(pdfRef, ct);
            if (pdf is null)
                problems.Add("Reonic: unterschriebenes Auftrags-PDF nicht abrufbar");
        }

        var published = await sink.PublishAsync(order, pdf, ct);
        if (published.DealNotFound)
            return End(await DealNotFoundAsync(planningProjectId, signature, dealId, Result(null, published), ct));

        // Bei einer zweiten Unterschrift hat der Sink schon eine eigene Aufgabe angelegt und nichts geschrieben.
        if (published.SkipReason == OrderSkipReasons.SecondSignature)
            return End(Result(null, published));

        if (!await TaskForProblemsAsync(dealId, signature, problems, ct))
            return End(await DealNotFoundAsync(planningProjectId, signature, dealId, Result(null, published), ct));

        // „Auftrag erhalten“ in Planungssoftware und CRM, jeweils mit eigener Schreibfreigabe.
        var (move, received) = await MarkOrderReceivedAsync(planningProjectId, dealId, signature, ct);
        var withReceived = Result(null, published) with
        {
            PlanningMove = move.Outcome.ToString(), DealStageChanged = received.StageChanged,
            PlanningProjectIdSet = received.PlanningProjectIdSet, OrderReceivedRejected = received.Rejected,
        };
        // Deal zwischen Übertragung und Stage-Schritt verschwunden: wie in den anderen Pfaden Alarm, keine NAB-Karte.
        if (received.DealNotFound)
        {
            logger.LogWarning("Auftragsübernahme für Reonic-Projekt {ReonicProjectId}: Deal {DealId} beim Schritt „Auftrag erhalten“ nicht gefunden",
                planningProjectId, dealId);
            return End(await DealNotFoundAsync(planningProjectId, signature, dealId, withReceived, ct));
        }
        // Abgelehnt: Error-Log und Alarm (einmal je Signatur) kommen vom Sink; die Übernahme läuft weiter.
        if (received.Rejected)
            logger.LogWarning("Auftragsübernahme für Reonic-Projekt {ReonicProjectId}: „Auftrag erhalten“ am Deal {DealId} abgelehnt (Signatur {SignatureRequestId})",
                planningProjectId, dealId, signature);

        // Übertragen bzw. Vorschau ohne Schreibfreigabe: Karte erzeugen (der Sink schreibt nur mit Freigabe).
        var (cardWritten, cardComplete) = await PublishNabCardAsync(planningProjectId, dealId, signature, ct);
        return End(withReceived with { NabCardWritten = cardWritten, NabCardComplete = cardComplete });
    }

    /// <summary>
    /// Verschiebt das Projekt in der Planungssoftware (nie zurück) und setzt am Deal Stage und Projekt-ID. 4xx der Planungssoftware:
    /// einmal Alarm je Signatur, danach weiter; technische Fehler werfen (Retry, beide Schritte lesen vorher den Zustand).
    /// </summary>
    private async Task<(PlanningMoveResult Move, OrderReceivedResult Received)> MarkOrderReceivedAsync(
        string planningProjectId, string dealId, string signature, CancellationToken ct)
    {
        var move = await board.MoveToOrderReceivedAsync(planningProjectId, ct);
        if (move.Outcome == PlanningMoveOutcome.Rejected)
        {
            logger.LogError("Reonic-Projekt {ReonicProjectId} (Signatur {SignatureRequestId}): Verschieben nach „Auftrag erhalten“ dauerhaft abgelehnt, HTTP {StatusCode}",
                planningProjectId, signature, move.StatusCode);
            await AlertOnceAsync(PlanningMoveAlertKey(signature),
                $"Reonic: Projekt {planningProjectId} nicht nach „Auftrag erhalten“ verschoben",
                $"POST /residentialProjects/{planningProjectId}/update (Signatur {signature}): HTTP {move.StatusCode}. Bitte Reonic:AuftragErhalten "
                + "(BoardId, ColumnId aus GET /kanbanBoards) und den Scope projects:write des API-Keys prüfen. Danach das Projekt in Reonic von Hand "
                + $"verschieben oder nachholen über POST /admin/reonic/projects/{planningProjectId}/order-sync?signatureRequestId={signature} (Header X-Admin-Key).",
                ct);
        }
        else
            logger.LogInformation("Reonic-Projekt {ReonicProjectId} (Signatur {SignatureRequestId}): „Auftrag erhalten“ in Reonic: {PlanningMove}",
                planningProjectId, signature, move.Outcome);

        var received = await sink.MarkOrderReceivedAsync(dealId, planningProjectId, signature, ct);
        return (move, received);
    }

    /// <summary>
    /// Liest die Planungsdaten und schreibt die NAB-Karte. Fachliche Lücken stehen in der Karte (keine weitere Aufgabe);
    /// <see cref="HttpRequestException"/> beim Lesen wirft weiter, der Job wiederholt.
    /// </summary>
    private async Task<(bool Written, bool Complete)> PublishNabCardAsync(string planningProjectId, string dealId, string signature, CancellationToken ct)
    {
        var data = await planning.GetPlanningDataAsync(planningProjectId, ct, signature);
        var card = NabCardRenderer.Render(data, time.GetUtcNow());
        var written = await sink.PublishNabCardAsync(dealId, signature, card, ct);
        if (written)
            logger.LogInformation("NAB-Karte für Deal {DealId} geschrieben (vollständig: {Complete}, Lücken: {ProblemCount})",
                dealId, card.Complete, card.ProblemCount);
        else
            logger.LogDebug("NAB-Karte für Deal {DealId} nicht geschrieben (vollständig: {Complete}, Lücken: {ProblemCount})",
                dealId, card.Complete, card.ProblemCount);
        return (written, card.Complete);
    }

    /// <returns><c>false</c>, wenn der Deal nicht existiert; ohne Probleme immer <c>true</c>.</returns>
    private async Task<bool> TaskForProblemsAsync(string dealId, string signature, IReadOnlyList<string> problems, CancellationToken ct)
    {
        if (problems.Count == 0)
            return true;
        return await sink.CreateOrderTaskAsync(dealId, ProblemsTaskKey(signature), ProblemsTaskTitle,
            ProblemText("Die Auftragsdaten aus Reonic sind unvollständig. Bitte prüfen und in HubSpot bzw. Reonic ergänzen.", problems), ct);
    }

    private async Task<OrderTransferResult> DealNotFoundAsync(
        string planningProjectId, string? signature, string dealId, OrderTransferResult result, CancellationToken ct)
    {
        await AlertOnceAsync(DealNotFoundAlertKey(planningProjectId, signature),
            $"Auftragsübernahme: HubSpot-Deal {dealId} nicht gefunden",
            $"Das Reonic-Projekt {planningProjectId} (Signatur {signature ?? "–"}) verweist auf den HubSpot-Deal {dealId}, den es nicht gibt. "
            + "Verknüpfung in Reonic prüfen und die Übernahme über den Admin-Endpunkt nachholen.",
            ct);
        return result with { SkipReason = OrderSkipReasons.DealNotFound };
    }

    private static string ProblemText(string intro, IReadOnlyList<string> problems) =>
        problems.Count == 0
            ? intro
            : intro + Environment.NewLine + string.Join(Environment.NewLine, problems.Select(p => "• " + p));

    /// <summary>Alarm höchstens einmal je Schlüssel: Ledger prüfen → senden → festhalten.</summary>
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

    private OrderTransferResult End(OrderTransferResult result)
    {
        logger.LogInformation(
            "Auftragsübernahme für Reonic-Projekt {ReonicProjectId} beendet: Signatur {SignatureRequestId}, Deal {DealId}, geschrieben {Written} "
            + "({SkipReason}), {LineItemCount} Artikel, {PropertyCount} Properties, Properties abgelehnt {PropertiesRejected}, PDF {PdfStored}, "
            + "{ForeignLineItems} fremde Artikel, {ProblemCount} Probleme, NAB-Karte geschrieben {NabCardWritten} (vollständig {NabCardComplete}), "
            + "Reonic-Verschiebung {PlanningMove}, Deal-Stage gesetzt {DealStageChanged}, Projekt-ID gesetzt {PlanningProjectIdSet}, "
            + "„Auftrag erhalten“ abgelehnt {OrderReceivedRejected}",
            result.PlanningProjectId, result.SignatureRequestId, result.CrmProjectId, result.Written, result.SkipReason,
            result.LineItemCount, result.PropertyNames.Count, result.PropertiesRejected, result.PdfStored, result.ForeignLineItems, result.Problems.Count,
            result.NabCardWritten, result.NabCardComplete, result.PlanningMove, result.DealStageChanged, result.PlanningProjectIdSet,
            result.OrderReceivedRejected);
        return result;
    }

    private static string SignatureOrNone(string? signatureRequestId) =>
        string.IsNullOrWhiteSpace(signatureRequestId) ? "none" : signatureRequestId.Trim();
}
