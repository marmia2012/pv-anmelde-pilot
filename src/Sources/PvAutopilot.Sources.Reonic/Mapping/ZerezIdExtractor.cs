using System.Text.RegularExpressions;
using PvAutopilot.Sources.Reonic.Api;

namespace PvAutopilot.Sources.Reonic.Mapping;

/// <summary>
/// Liest die ZEREZ-ID (Einheiten-Code) aus dem konfigurierten Feld der Reonic-Komponente (<see cref="ZerezIdOptions"/>).
/// Ist ein Muster gesetzt, löst es die ID heraus (Gruppe <c>id</c>, sonst erste Gruppe, sonst der ganze Treffer); ohne Muster
/// gilt der ganze, getrimmte Feldwert. Kein Treffer oder leeres Feld = <c>null</c>.
/// </summary>
public sealed class ZerezIdExtractor
{
    private readonly ZerezIdField _field;
    private readonly Regex? _pattern;

    public ZerezIdExtractor(ZerezIdOptions options)
    {
        _field = options.Field;
        _pattern = string.IsNullOrWhiteSpace(options.Pattern)
            ? null
            : new Regex(options.Pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }

    /// <summary>Prüft, ob <paramref name="pattern"/> ein gültiger regulärer Ausdruck ist (Startvalidierung).</summary>
    public static bool IsValidPattern(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
            return true;
        try
        {
            _ = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// Feldwert: Artikelnummer bevorzugt aus der Katalogversion (dort trägt Michael sie ein), sonst aus der Position der Variante;
    /// Beschreibung aus der Position der Variante; GTIN und technische Info aus der Katalogversion.
    /// </summary>
    public string? Extract(ReonicLineItem item, ReonicComponent component)
    {
        var raw = _field switch
        {
            ZerezIdField.ArticleNumber => First(component.ArticleNumber, item.ArticleNumber),
            ZerezIdField.Gtin => First(component.Gtin),
            ZerezIdField.Description => First(item.Description),
            ZerezIdField.TechnicalInfo => First(component.TechnicalInfo),
            _ => null,
        };
        if (raw is null)
            return null;
        if (_pattern is null)
            return raw;

        try
        {
            var match = _pattern.Match(raw);
            if (!match.Success)
                return null;
            var group = match.Groups["id"].Success ? match.Groups["id"] : match.Groups.Count > 1 ? match.Groups[1] : match.Groups[0];
            return group.Success && !string.IsNullOrWhiteSpace(group.Value) ? group.Value.Trim() : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static string? First(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();
}
