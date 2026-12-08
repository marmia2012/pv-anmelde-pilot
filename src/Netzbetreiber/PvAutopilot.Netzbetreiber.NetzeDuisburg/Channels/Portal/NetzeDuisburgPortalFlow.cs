using Microsoft.Extensions.Logging;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Notifications;
using PvAutopilot.Core.Sources;
using PvAutopilot.Core.Submission;
using PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms;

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

        // Feldzuordnung vor dem Login: Fehlen Pflichtwerte, wird das Portal nicht berührt.
        PortalApplication application;
        try
        {
            application = MapFields(package, card);
        }
        catch (PortalDataException ex)
        {
            throw new AutomationException(MissingData(ex) + " (Probelauf)");
        }

        // Anhänge vor dem Login laden: Ein zu großer oder nicht abrufbarer Anhang bricht ab, bevor das Portal berührt wird.
        IReadOnlyList<PortalUpload> attachments;
        try
        {
            attachments = await LoadAttachmentsAsync(package, ct);
        }
        catch (DocumentTooLargeException ex)
        {
            throw new AutomationException(AttachmentTooLarge(ex) + " (Probelauf)");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new AutomationException($"Portal Netze Duisburg: Anhang nicht abrufbar (Probelauf, {ex.GetType().Name}).");
        }

        var progress = new Progress();
        INetzeDuisburgPortalSession session;
        try
        {
            session = await sessions.OpenAsync(RunId(package), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Nie die innere Exception anhängen: Browser-/Sitzungsmeldungen können personenbezogene Daten enthalten.
            throw new AutomationException(
                $"Portal Netze Duisburg: Sitzung konnte nicht geöffnet werden (Probelauf, {ex.GetType().Name}).");
        }

        try
        {
            await FillAsync(session, package, application, attachments, progress, rehearsal: true, ct);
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
                $"Portal Netze Duisburg: Probelauf im Schritt {progress.Step} fehlgeschlagen ({ex.GetType().Name}, Screenshot: {screenshot ?? "keiner"}).");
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

        // Feldzuordnung vor dem Login: Fehlen Pflichtwerte, ist sicher nichts angekommen.
        PortalApplication application;
        try
        {
            application = MapFields(package, card);
        }
        catch (PortalDataException ex)
        {
            throw new SubmissionNotSentException(MissingData(ex));
        }

        // Anhänge vor dem Login laden (Größe, Abrufbarkeit). Bis zum Absenden-Klick ist nichts angekommen.
        IReadOnlyList<PortalUpload> attachments;
        try
        {
            attachments = await LoadAttachmentsAsync(package, ct);
        }
        catch (DocumentTooLargeException ex)
        {
            throw new SubmissionNotSentException(AttachmentTooLarge(ex));
        }
        catch (Exception ex)
        {
            throw new SubmissionNotSentException($"Portal Netze Duisburg: Anhang nicht abrufbar ({ex.GetType().Name}).");
        }

        var progress = new Progress();
        INetzeDuisburgPortalSession session;
        try
        {
            session = await sessions.OpenAsync(RunId(package), ct);
        }
        catch (Exception ex)
        {
            // Nie die innere Exception anhängen: Browser-/Sitzungsmeldungen können personenbezogene Daten enthalten.
            throw new SubmissionNotSentException($"Portal Netze Duisburg: Sitzung konnte nicht geöffnet werden ({ex.GetType().Name}).");
        }

        try
        {
            // Vor dem Absenden-Klick ist sicher nichts beim Netzbetreiber angekommen – auch bei Abbruch.
            try
            {
                await FillAsync(session, package, application, attachments, progress, rehearsal: false, ct);
            }
            catch (Exception ex)
            {
                var screenshot = await TryScreenshotAsync(session, package, "fehler-vor-absenden");
                throw new SubmissionNotSentException(
                    $"Portal Netze Duisburg: Fehler vor dem Absenden im Schritt {progress.Step} ({ex.GetType().Name}, Screenshot: {screenshot ?? "keiner"}).");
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
                    $"Portal Netze Duisburg: Fehler beim oder nach dem Absenden – Versand unklar ({ex.GetType().Name}, Screenshot: {screenshot ?? "keiner"}).");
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

    /// <summary>
    /// Gemeinsame Strecke von Probelauf und Versand – ohne Entwurf und ohne Absenden. Eine Datei ohne bekannte Portalzeile
    /// überspringt der Probelauf (Warnung); im Versand ist das ein Fehler vor dem Absenden (dort verlangt
    /// <see cref="NetzeDuisburgSelectors.CanSubmit"/> ohnehin alle Zeilen).
    /// </summary>
    private async Task FillAsync(
        INetzeDuisburgPortalSession session, ApplicationPackage package, PortalApplication application,
        IReadOnlyList<PortalUpload> attachments, Progress progress, bool rehearsal, CancellationToken ct)
    {
        progress.Step = PortalStep.Login;
        await session.LoginAsync(ct);

        progress.Step = PortalStep.CreateApplication;
        await session.CreateApplicationAsync(package.Kind, ct);

        progress.Step = PortalStep.FillPages;
        await session.FillPagesAsync(application, ct);
        await TryScreenshotAsync(session, package, "ausgefuellt");

        progress.Step = PortalStep.Upload;
        var forms = package.Documents
            .Select(d => new PortalUpload(null, d.FileName, d.ContentType, d.Content, NetzeDuisburgTemplates.FormOf(d.FileName)))
            .ToList();
        int uploadedForms = 0, uploadedAttachments = 0;
        foreach (var upload in forms.Concat(attachments))
        {
            if (!session.CanUpload(upload))
            {
                if (!rehearsal)
                    throw new InvalidOperationException(
                        $"Portal Netze Duisburg: keine Portalzeile für {upload.Form?.ToString() ?? "-"}/{upload.Kind?.ToString() ?? "-"}.");
                logger.LogWarning("Upload übersprungen: keine Portalzeile für {Formular}/{Dokumentart} ({SubmissionKey})",
                    upload.Form?.ToString() ?? "-", upload.Kind?.ToString() ?? "-", package.IdempotencyKey);
                continue;
            }
            await session.UploadAsync(upload, ct);
            if (upload.Kind is null)
                uploadedForms++;
            else
                uploadedAttachments++;
        }
        await TryScreenshotAsync(session, package, "hochgeladen");
        logger.LogInformation("Portal Netze Duisburg {SubmissionKey}: {Formulare} Formulare, {Anhaenge} Anhänge hochgeladen",
            package.IdempotencyKey, uploadedForms, uploadedAttachments);
    }

    /// <summary>Feldzuordnung ohne Browser; im Debug-Log nur die Namen der leeren Felder.</summary>
    private PortalApplication MapFields(ApplicationPackage package, NabDataCard card)
    {
        var application = NetzeDuisburgPortalFields.Map(card);
        logger.LogDebug("Portalfelder für {SubmissionKey} zugeordnet, leer: {LeereFelder}",
            package.IdempotencyKey, string.Join(", ", application.EmptyFields()));
        return application;
    }

    /// <summary>Meldung „Pflichtwerte fehlen“ mit Feldnamen, ohne Werte.</summary>
    private static string MissingData(PortalDataException ex) =>
        $"Portal Netze Duisburg: Datenkarte für das Portal unvollständig – fehlt: {string.Join(", ", ex.MissingFields)}. Portal nicht berührt.";

    /// <summary>
    /// Lädt alle Anhänge, bevor eine Portal-Sitzung geöffnet wird.
    /// <see cref="DocumentTooLargeException"/> und <see cref="DocumentUnavailableException"/> laufen an den Aufrufer.
    /// </summary>
    private async Task<IReadOnlyList<PortalUpload>> LoadAttachmentsAsync(ApplicationPackage package, CancellationToken ct)
    {
        var uploads = new List<PortalUpload>(package.Attachments.Count);
        foreach (var attachment in package.Attachments)
        {
            var content = await documents.GetContentAsync(attachment, ct);
            uploads.Add(new PortalUpload(attachment.Kind, content.FileName, content.ContentType, content.Bytes));
        }
        return uploads;
    }

    /// <summary>Eindeutige Meldung „Anhang zu groß“ mit Dokumentart, Quelle und Limit – ohne Dateiname oder Referenz.</summary>
    private static string AttachmentTooLarge(DocumentTooLargeException ex) =>
        $"Portal Netze Duisburg: Anhang zu groß – {ex.Message}. Nichts hochgeladen; Anhang verkleinern oder Documents:MaxBytes prüfen.";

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
