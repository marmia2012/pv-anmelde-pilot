using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Logging;

namespace PvAutopilot.Core.Sources;

/// <summary>Inhalt eines Dokuments. <see cref="FileName"/> kann Kundennamen enthalten und wird nie geloggt.</summary>
public sealed record DocumentContent(byte[] Bytes, string ContentType, [property: PersonalData] string FileName);

/// <summary>
/// Lädt den Inhalt zu einem <see cref="DocumentRef"/> aus seiner Quelle (<see cref="DocumentRef.Source"/>,
/// z. B. <c>reonic-catalog</c>, <c>reonic-checklist</c>, <c>reonic-signature</c>, <c>sharepoint</c>, HubSpot-Dateien).
/// Gebraucht für das KI-Auslesen der Datenblätter und den Upload im Portal.
/// Unbekannte Quelle oder Abruffehler → technischer Fehler (Exception).
/// </summary>
public interface IDocumentContentResolver
{
    Task<DocumentContent> GetContentAsync(DocumentRef document, CancellationToken ct);
}

/// <summary>Holt Dokumente einer bestimmten Quelle; der <see cref="IDocumentContentResolver"/> wählt anhand von <see cref="Sources"/>.</summary>
public interface IDocumentContentSource
{
    /// <summary>Werte von <see cref="DocumentRef.Source"/>, die diese Quelle bedient.</summary>
    IReadOnlyCollection<string> Sources { get; }

    Task<DocumentContent> GetContentAsync(DocumentRef document, CancellationToken ct);
}
