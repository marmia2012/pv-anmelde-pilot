using PvAutopilot.Core.Submission;

namespace PvAutopilot.Netzbetreiber.NetzeDuisburg.Channels;

/// <summary>Versand als Mail aus dem Postfach anschlussplanung@… (Microsoft Graph).</summary>
public sealed class NetzeDuisburgMailChannel : ISubmissionChannel
{
    public string Name => "netze-duisburg-mail";

    public Task<SubmissionReceipt> SendAsync(ApplicationPackage package, CancellationToken ct) =>
        // TODO: Mail mit allen Unterlagen über Graph senden; Message-ID als ExternalReference.
        throw new SubmissionNotSentException("Mailversand Netze Duisburg ist noch nicht umgesetzt.");
}

// Portal-Kanal: siehe Channels/Portal/ (NetzeDuisburgPortalChannel, NetzeDuisburgPortalFlow, NetzeDuisburgSelectors).
