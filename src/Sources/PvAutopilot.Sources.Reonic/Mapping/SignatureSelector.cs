using PvAutopilot.Sources.Reonic.Api;

namespace PvAutopilot.Sources.Reonic.Mapping;

/// <summary>
/// Wählt die maßgebliche Signaturanfrage eines Reonic-Projekts: die gegebene (per ID),
/// sonst die jüngste mit Status <c>signed</c>. Gemeinsam genutzt von Netzanmeldung und Auftragsübernahme.
/// </summary>
internal static class SignatureSelector
{
    public static ReonicSignatureRequest? Select(IEnumerable<ReonicSignatureRequest> requests, string? requestedId) =>
        requestedId is not null
            ? requests.FirstOrDefault(r => r.Id == requestedId)
            : requests.Where(r => r.IsSigned).OrderByDescending(r => r.SignedAt ?? DateTimeOffset.MinValue).FirstOrDefault();
}
