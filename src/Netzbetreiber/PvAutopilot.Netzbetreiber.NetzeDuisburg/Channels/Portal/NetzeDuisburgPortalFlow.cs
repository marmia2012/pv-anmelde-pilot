using Microsoft.Extensions.Logging;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Notifications;
using PvAutopilot.Core.Sources;
using PvAutopilot.Core.Submission;

namespace PvAutopilot.Netzbetreiber.NetzeDuisburg.Channels;

/// <summary>Schritte der Portal-Klickstrecke; erscheinen in Fehlermeldungen (ohne personenbezogene Daten).</summary>
public enum PortalStep { OpenSession, Login, CreateApplication, FillPages, Upload, SaveDraft, Submit }

/// <summary>
/// Ablauf der Portal-Klickstrecke Netze Duisburg ohne Browser-Details:
/// Probelauf = Login → Antrag anlegen → Seiten füllen → Upload → Entwurf speichern (falls unterstützt);
/// Versand = dieselbe Strecke (ohne Entwurf) → Absenden.
/// <para>
/// Absenden-Sperre doppelt: (1) nur <see cref="SendAsync"/> ruft den Absenden-Schritt auf, (2) die Sitzung wirft
/// ohne <see cref="INetzeDuisburgPortalSession.AllowSubmit"/>, das nur hier im Versand gesetzt wird.
/// </para>
/// </summary>
public sealed class NetzeDuisburgPortalFlow(
    INetzeDuisburgPortalSessionFactory sessions,
    IDocumentContentResolver documents,
    ILogger<NetzeDuisburgPortalFlow> logger)
{
    /// <summary>
    /// DryRun-Probelauf: füllt das Portal bis vor das Absenden. Liefert die Entwurfsnummer (falls vorhanden).
    /// Jeder Fehler ist technisch (<see cref="AutomationException"/>) – Retry, dann blockiert.
    /// </summary>
    public async Task<string?> RehearseAsync(ApplicationPackage package, CancellationToken ct)
    {
        var card = package.DataCard
            ?? throw new InvalidOperationException("Paket ohne Datenkarte – Portal-Probelauf nicht möglich.");
        var progress = new Progress();
        INetzeDuisburgPortalSession session;
        try
        {
            session = await sessions.OpenAsync(RunId(package), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new AutomationException("Portal Netze Duisburg: Sitzung konnte nicht geöffnet werden (Probelauf).", inner: ex);
        }

        try
        {
            await FillAsync(session, package, card, progress, ct);
            if (!session.SupportsDraft)
            {
                logger.LogInformation("Portal-Probelauf {SubmissionKey}: ausgefüllt, Portal speichert keine Entwürfe",
                    package.IdempotencyKey);
                return null;
            }

            progress.Step = PortalStep.SaveDraft;
            var draft = await session.SaveDraftAsync(ct);
            await TryScreenshotAsync(session, package, "entwurf");
            logger.LogInformation("Portal-Probelauf {SubmissionKey}: Entwurf gespeichert", package.IdempotencyKey);
            return draft;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var screenshot = await TryScreenshotAsync(session, package, "fehler-probelauf");
            throw new AutomationException(
                $"Portal Netze Duisburg: Probelauf im Schritt {progress.Step} fehlgeschlagen (Screenshot: {screenshot ?? "keiner"}).",
                inner: ex);
        }
        finally
        {
            await DisposeQuietlyAsync(session, package);
        }
    }

    /// <summary>
    /// Versand: Strecke ausfüllen und absenden; liefert die Vorgangsnummer. Fehler vor dem Absenden-Klick →
    /// <see cref="SubmissionNotSentException"/> (gefahrlos wiederholbar); Fehler beim oder nach dem Klick →
    /// <see cref="AutomationException"/>, der Ledger meldet dann „unklar“.
    /// </summary>
    public async Task<string> SendAsync(ApplicationPackage package, CancellationToken ct)
    {
        if (package.DataCard is not { } card)
            throw new SubmissionNotSentException("Paket ohne Datenkarte – Portalversand nicht möglich.");

        var progress = new Progress();
        INetzeDuisburgPortalSession session;
        try
        {
            session = await sessions.OpenAsync(RunId(package), ct);
        }
        catch (Exception ex)
        {
            throw new SubmissionNotSentException("Portal Netze Duisburg: Sitzung konnte nicht geöffnet werden.", ex);
        }

        try
        {
            // Vor dem Absenden-Klick ist sicher nichts beim Netzbetreiber angekommen – auch bei Abbruch.
            try
            {
                await FillAsync(session, package, card, progress, ct);
            }
            catch (Exception ex)
            {
                var screenshot = await TryScreenshotAsync(session, package, "fehler-vor-absenden");
                throw new SubmissionNotSentException(
                    $"Portal Netze Duisburg: Fehler vor dem Absenden im Schritt {progress.Step} (Screenshot: {screenshot ?? "keiner"}).",
                    ex);
            }

            progress.Step = PortalStep.Submit;
            session.AllowSubmit();
            string vorgangsnummer;
            try
            {
                vorgangsnummer = await session.SubmitAsync(ct);
            }
            catch (SubmissionNotSentException)
            {
                // Die Sitzung weiß sicher, dass nicht geklickt wurde (z. B. Schaltfläche nicht gefunden).
                await TryScreenshotAsync(session, package, "fehler-vor-absenden");
                throw;
            }
            catch (Exception ex)
            {
                var screenshot = await TryScreenshotAsync(session, package, "fehler-nach-absenden");
                throw new AutomationException(
                    $"Portal Netze Duisburg: Fehler beim oder nach dem Absenden – Versand unklar (Screenshot: {screenshot ?? "keiner"}).",
                    inner: ex);
            }

            await TryScreenshotAsync(session, package, "abgesendet");
            logger.LogInformation("Portal Netze Duisburg: {SubmissionKey} abgesendet, Vorgangsnummer {Vorgangsnummer}",
                package.IdempotencyKey, vorgangsnummer);
            return vorgangsnummer;
        }
        finally
        {
            // Nach erfolgreichem Absenden darf das Schließen des Browsers den Versand nicht „unklar“ machen.
            await DisposeQuietlyAsync(session, package);
        }
    }

    /// <summary>Gemeinsame Strecke von Probelauf und Versand – ohne Entwurf und ohne Absenden.</summary>
    private async Task FillAsync(
        INetzeDuisburgPortalSession session, ApplicationPackage package, NabDataCard card, Progress progress, CancellationToken ct)
    {
        progress.Step = PortalStep.Login;
        await session.LoginAsync(ct);

        progress.Step = PortalStep.CreateApplication;
        await session.CreateApplicationAsync(package.Kind, ct);

        progress.Step = PortalStep.FillPages;
        await session.FillPagesAsync(card, ct);
        await TryScreenshotAsync(session, package, "ausgefuellt");

        progress.Step = PortalStep.Upload;
        foreach (var form in package.Documents)
            await session.UploadAsync(new PortalUpload(null, form.FileName, form.ContentType, form.Content), ct);
        foreach (var attachment in package.Attachments)
        {
            var content = await documents.GetContentAsync(attachment, ct);
            await session.UploadAsync(new PortalUpload(attachment.Kind, content.FileName, content.ContentType, content.Bytes), ct);
        }
        await TryScreenshotAsync(session, package, "hochgeladen");
        logger.LogInformation("Portal Netze Duisburg {SubmissionKey}: {Formulare} Formulare, {Anhaenge} Anhänge hochgeladen",
            package.IdempotencyKey, package.Documents.Count, package.Attachments.Count);
    }

    /// <summary>Screenshot best effort; im Log nur die ID, nie Inhalt oder Pfad mit Kundendaten.</summary>
    private async Task<string?> TryScreenshotAsync(INetzeDuisburgPortalSession session, ApplicationPackage package, string label)
    {
        try
        {
            var id = await session.CaptureScreenshotAsync(label, CancellationToken.None);
            if (id is not null)
                logger.LogDebug("Portal-Screenshot {ScreenshotId} für {SubmissionKey} abgelegt", id, package.IdempotencyKey);
            return id;
        }
        catch (Exception ex)
        {
            logger.LogWarning("Portal-Screenshot für {SubmissionKey} fehlgeschlagen ({ExceptionType})",
                package.IdempotencyKey, ex.GetType().Name);
            return null;
        }
    }

    private async Task DisposeQuietlyAsync(INetzeDuisburgPortalSession session, ApplicationPackage package)
    {
        try
        {
            await session.DisposeAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning("Portal-Sitzung für {SubmissionKey} ließ sich nicht sauber schließen ({ExceptionType})",
                package.IdempotencyKey, ex.GetType().Name);
        }
    }

    /// <summary>Einreichungsschlüssel ohne Doppelpunkte (Dateinamen).</summary>
    private static string RunId(ApplicationPackage package) => package.IdempotencyKey.Replace(':', '_');

    private sealed class Progress
    {
        public PortalStep Step { get; set; } = PortalStep.OpenSession;
    }
}
