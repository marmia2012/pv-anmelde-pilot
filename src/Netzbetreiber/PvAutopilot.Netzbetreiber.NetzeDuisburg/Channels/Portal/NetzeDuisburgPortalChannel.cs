using Microsoft.Extensions.Logging;
using PvAutopilot.Core.Submission;

namespace PvAutopilot.Netzbetreiber.NetzeDuisburg.Channels;

/// <summary>
/// Versand über das PV-Anmeldeportal Netze Duisburg (SAP UI5) per Playwright (Beschluss 09.11.: Portal).
/// Im DryRun füllt der Probelauf das Portal bis vor das Absenden (Entscheidung Martin, 06.12.); Absenden nur im Versand.
/// Umfang: nur die Netzanmeldung; die Fertigmeldung (E.8) im Portal ist ein eigenes Feature.
/// </summary>
public sealed class NetzeDuisburgPortalChannel(NetzeDuisburgPortalFlow flow, ILogger<NetzeDuisburgPortalChannel> logger)
    : ISubmissionChannel
{
    public const string ChannelName = "netze-duisburg-portal";

    public string Name => ChannelName;

    /// <summary>
    /// TEMPORÄR: Klickstrecke aus dem codegen-Skript übernommen? Default <see cref="NetzeDuisburgSelectors.IsComplete"/>;
    /// in Tests überschreibbar.
    /// </summary>
    internal bool ClickPathRecorded { get; init; } = NetzeDuisburgSelectors.IsComplete;

    public async Task<string?> RehearseAsync(ApplicationPackage package, CancellationToken ct)
    {
        if (!ClickPathRecorded)
        {
            // TEMPORÄR, bis Martins codegen-Skript übernommen ist: nicht blockieren, damit DryRun-Demos auf Staging laufen.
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
        if (!ClickPathRecorded)
            throw new SubmissionNotSentException(
                "Portalversand Netze Duisburg: Klickstrecke noch nicht aufgenommen (Selektoren fehlen).");
        if (package.Kind != SubmissionKind.Netzanmeldung)
            throw new SubmissionNotSentException($"Portalversand Netze Duisburg: {package.Kind} ist noch nicht umgesetzt.");

        var vorgangsnummer = await flow.SendAsync(package, ct);
        return new SubmissionReceipt(vorgangsnummer);
    }
}
