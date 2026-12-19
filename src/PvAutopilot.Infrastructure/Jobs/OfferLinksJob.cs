using Hangfire;
using Hangfire.Server;
using Microsoft.Extensions.Logging;
using PvAutopilot.Core.Notifications;
using PvAutopilot.Core.Orders;

namespace PvAutopilot.Infrastructure.Jobs;

/// <summary>
/// Hangfire-Job: schreibt die Angebotslinks eines Reonic-Projekts an den Deal (<see cref="OfferLinksService"/>), ausgelöst
/// durch <c>project_kanbanColumnChanged</c> in die Spalte „Detailplanung fertig“.
/// </summary>
/// <remarks>
/// Dedupe über die Reonic-Event-ID (<see cref="EventKey"/> im <see cref="ICrmWriteLedger"/>): festgehalten erst nach einem
/// erfolgreichen Lauf, damit Retries weiterlaufen; ein doppelt zugestelltes Ereignis läuft danach nicht noch einmal.
/// Dasselbe Lock wie die Auftragsübernahme (<see cref="OrderTransferJob.LockId"/>): je Reonic-Projekt ein Lauf. Scheitert der
/// letzte Versuch technisch, geht ein Alarm an den Betreiber und der Job endet ohne Fehler (Muster <see cref="OrderTransferJob"/>).
/// </remarks>
public sealed class OfferLinksJob(
    OfferLinksService service,
    IProcessRunLock runLock,
    IBackgroundJobClient jobs,
    ICrmWriteLedger ledger,
    IOperatorAlert alert,
    ILogger<OfferLinksJob> logger)
{
    public const int MaxRetries = OrderTransferJob.MaxRetries;

    public static string EventKey(string eventId) => $"reonic-event:{eventId}";

    [AutomaticRetry(Attempts = MaxRetries, DelaysInSeconds = new[] { 30, 120, 600, 1800 })]
    public Task RunAsync(string planningProjectId, string? eventId, PerformContext? context, CancellationToken ct) =>
        RunCoreAsync(planningProjectId, eventId, context?.GetJobParameter<int>("RetryCount") ?? 0, ct);

    /// <param name="retryCount">Bisherige Retries dieses Jobs (Hangfire-Jobparameter <c>RetryCount</c>).</param>
    internal async Task RunCoreAsync(string planningProjectId, string? eventId, int retryCount, CancellationToken ct)
    {
        await using var held = await runLock.TryAcquireAsync(OrderTransferJob.LockId(planningProjectId), OrderTransferJob.LockWait, ct);
        if (held is null)
        {
            logger.LogInformation("Angebotslinks für Reonic-Projekt {ReonicProjectId}: Projekt belegt; Lauf in {Delay} neu eingeplant",
                planningProjectId, OrderTransferJob.RescheduleWhenBusy);
            jobs.Schedule<OfferLinksJob>(j => j.RunAsync(planningProjectId, eventId, null, CancellationToken.None), OrderTransferJob.RescheduleWhenBusy);
            return;
        }

        // Im Lock prüfen: zwei Jobs zum selben Ereignis laufen nacheinander, der zweite sieht den Eintrag.
        if (eventId is not null && await ledger.FindAsync(EventKey(eventId), ct) is not null)
        {
            logger.LogInformation("Angebotslinks: Reonic-Ereignis {ReonicEventId} für Projekt {ReonicProjectId} schon verarbeitet", eventId, planningProjectId);
            return;
        }

        try
        {
            await service.PublishAsync(planningProjectId, ct);
            if (eventId is not null)
                await ledger.RecordAsync(EventKey(eventId), planningProjectId, CancellationToken.None);
        }
        // Nur ein Shutdown ist kein Fehler; ein HttpClient-Timeout (OperationCanceledException) zählt als technischer Fehler.
        catch (Exception ex) when (!ct.IsCancellationRequested && retryCount >= MaxRetries)
        {
            logger.LogError("Angebotslinks für Reonic-Projekt {ReonicProjectId} (Ereignis {ReonicEventId}) nach {RetryCount} Retries gescheitert: {ExceptionType}",
                planningProjectId, eventId, retryCount, ex.GetType().Name);
            try
            {
                await alert.SendAsync($"Angebotslinks für Reonic-Projekt {planningProjectId} gescheitert",
                    $"Reonic-Projekt {planningProjectId}, Ereignis {eventId ?? "–"}: technischer Fehler {OrderTransferJob.Describe(ex)} nach allen Retries. "
                    + "Nach der Behebung das Projekt in Reonic erneut in die Spalte „Detailplanung fertig“ setzen.",
                    null, CancellationToken.None);
            }
            catch (Exception alertError)
            {
                logger.LogError("Alarm zu den Angebotslinks für Reonic-Projekt {ReonicProjectId} nicht gesendet: {ExceptionType}",
                    planningProjectId, alertError.GetType().Name);
            }
        }
    }
}

public sealed class HangfireOfferLinksScheduler(IBackgroundJobClient jobs) : IOfferLinksScheduler
{
    public void Enqueue(string planningProjectId, string? eventId) =>
        jobs.Enqueue<OfferLinksJob>(j => j.RunAsync(planningProjectId, eventId, null, CancellationToken.None));
}
