using Microsoft.Extensions.Logging;
using PvAutopilot.Core.Submission;

namespace PvAutopilot.Netzbetreiber.NetzeDuisburg.Channels;

/// <summary>
/// Versand über das PV-Anmeldeportal Netze Duisburg (SAP UI5) per Playwright (Beschluss 09.11.: Portal).
/// Im DryRun füllt der Probelauf das Portal bis vor das Absenden (Entscheidung Martin, 06.12.); Absenden nur im Versand.
/// Umfang: nur die Netzanmeldung; die Fertigmeldung (E.8) im Portal ist ein eigenes Feature.
/// <para>
/// Stand 08.12.2026: Probelauf möglich (<see cref="NetzeDuisburgSelectors.CanRehearse"/>), Absenden gesperrt, bis die
/// Nachaufnahme vorliegt (<see cref="NetzeDuisburgSelectors.CanSubmit"/>).
/// </para>
/// </summary>
public sealed class NetzeDuisburgPortalChannel(NetzeDuisburgPortalFlow flow, ILogger<NetzeDuisburgPortalChannel> logger)
    : ISubmissionChannel
{
    public const string ChannelName = "netze-duisburg-portal";

    public string Name => ChannelName;

    /// <summary>Klickstrecke bis zum Entwurf aufgenommen? Default <see cref="NetzeDuisburgSelectors.CanRehearse"/>; in Tests überschreibbar.</summary>
    internal bool CanRehearse { get; init; } = NetzeDuisburgSelectors.CanRehearse;

    /// <summary>
    /// TEMPORÄR <c>false</c>: Absenden, Vorgangsnummer, Upload-Zeilen und Optionstexte aufgenommen? Default
    /// <see cref="NetzeDuisburgSelectors.CanSubmit"/>; in Tests überschreibbar.
    /// </summary>
    internal bool CanSubmit { get; init; } = NetzeDuisburgSelectors.CanSubmit;

    public async Task<string?> RehearseAsync(ApplicationPackage package, CancellationToken ct)
    {
        if (!CanRehearse)
        {
            // Nicht blockieren, damit DryRun-Demos auf Staging laufen, solange die Klickstrecke fehlt.
            logger.LogWarning("Portal-Probelauf übersprungen: Klickstrecke noch nicht aufgenommen ({SubmissionKey})",
                package.IdempotencyKey);
            return null;
        }
        if (package.Kind != SubmissionKind.Netzanmeldung)
        {
            logger.LogWarning("Portal-Probelauf übersprungen: {Einreichungsart} im Portal noch nicht umgesetzt ({SubmissionKey})",
                package.Kind, package.IdempotencyKey);
            return null;
        }
        return await flow.RehearseAsync(package, ct);
    }

    public async Task<SubmissionReceipt> SendAsync(ApplicationPackage package, CancellationToken ct)
    {
        if (!CanSubmit)
            throw new SubmissionNotSentException(
                "Portalversand Netze Duisburg: Klickstrecke für das Absenden noch nicht aufgenommen (Nachaufnahme fehlt).");
        if (package.Kind != SubmissionKind.Netzanmeldung)
            throw new SubmissionNotSentException($"Portalversand Netze Duisburg: {package.Kind} ist noch nicht umgesetzt.");

        var vorgangsnummer = await flow.SendAsync(package, ct);
        return new SubmissionReceipt(vorgangsnummer);
    }
}
