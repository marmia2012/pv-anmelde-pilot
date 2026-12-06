using System.Text.RegularExpressions;
using PvAutopilot.Core.DataCard;

namespace PvAutopilot.Sources.SharePoint;

/// <summary>
/// Zugang zu Microsoft Graph (Client-Credentials der App-Registrierung). Die Werte sind Secrets bzw. umgebungsabhängig und
/// kommen nur über Umgebungsvariablen (<c>Graph__TenantId</c>, <c>Graph__ClientId</c>, <c>Graph__ClientSecret</c>).
/// Dieselbe Registrierung nutzt später das Postfach (Graph-Mail).
/// </summary>
public sealed class GraphOptions
{
    public const string SectionName = "Graph";

    public string TenantId { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(TenantId) && !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
}

public sealed class SharePointOptions
{
    public const string SectionName = "SharePoint";

    /// <summary>Website-ID der SharePoint-Site (nur zur Dokumentation; die Abrufe laufen über <see cref="DriveId"/>).</summary>
    public string SiteId { get; set; } = string.Empty;

    /// <summary>ID der Dokumentbibliothek (Graph-Drive). Leer = SharePoint nicht konfiguriert.</summary>
    public string DriveId { get; set; } = string.Empty;

    /// <summary>Wurzelordner der Produktunterlagen, darunter <c>{Hersteller}/{Modell}/</c>.</summary>
    public string ProductRootPath { get; set; } = string.Empty;

    /// <summary>
    /// Dokumentart (Name von <see cref="DocumentKind"/>) → Liste von Regex-Mustern für den Dateinamen (Groß-/Kleinschreibung egal).
    /// Nicht gesetzte Arten haben die Standardmuster aus <see cref="DefaultDocumentPatterns"/>; eine gesetzte Art ersetzt ihre
    /// Standardmuster. <see cref="DocumentKind.Datenblatt"/> hat keinen Standard (kommt aus Reonic).
    /// </summary>
    public Dictionary<string, string[]>? DocumentPatterns { get; set; }

    public static readonly IReadOnlyDictionary<DocumentKind, string[]> DefaultDocumentPatterns = new Dictionary<DocumentKind, string[]>
    {
        [DocumentKind.Einheitenzertifikat] = [@"einheiten[-_ ]?zertifikat", @"(?<![a-z0-9])EZE(?![a-z0-9])"],
        [DocumentKind.NaSchutzZertifikat] = [@"na[-_ ]?schutz.*zertifikat", @"zertifikat.*na[-_ ]?schutz"],
        [DocumentKind.NaSchutzPruefbericht] = [@"na[-_ ]?schutz.*pr(ü|ue|u)fbericht", @"pr(ü|ue|u)fbericht.*na[-_ ]?schutz"],
    };

    public bool IsSharePointConfigured => !string.IsNullOrWhiteSpace(DriveId);

    /// <summary>
    /// Wirksame Muster je Dokumentart in fester Reihenfolge (Standardarten zuerst). Eine Datei bekommt die erste passende Art.
    /// </summary>
    /// <exception cref="ArgumentException">Unbekannte Dokumentart oder ungültiger regulärer Ausdruck.</exception>
    public IReadOnlyList<(DocumentKind Kind, Regex[] Patterns)> CompilePatterns()
    {
        var effective = DefaultDocumentPatterns.ToDictionary(p => p.Key, p => p.Value);
        foreach (var (name, patterns) in DocumentPatterns ?? [])
        {
            if (!Enum.TryParse<DocumentKind>(name, ignoreCase: true, out var kind) || !Enum.IsDefined(kind))
                throw new ArgumentException($"SharePoint:DocumentPatterns: unbekannte Dokumentart „{name}“.");
            effective[kind] = patterns;
        }

        return effective
            .Where(p => p.Value.Length > 0)
            .OrderBy(p => p.Key)
            .Select(p => (p.Key, p.Value.Select(Compile).ToArray()))
            .ToList();
    }

    private static Regex Compile(string pattern)
    {
        try
        {
            return new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        }
        catch (ArgumentException ex)
        {
            throw new ArgumentException($"SharePoint:DocumentPatterns: ungültiger regulärer Ausdruck „{pattern}“ ({ex.Message}).", ex);
        }
    }
}
