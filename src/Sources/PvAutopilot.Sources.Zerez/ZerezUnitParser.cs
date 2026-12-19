using System.Globalization;
using System.Text.RegularExpressions;
using PvAutopilot.Core.Registry;

namespace PvAutopilot.Sources.Zerez;

/// <summary>Rohtexte der Detailseite je Feld (ohne Browser; <c>null</c> = nicht vorhanden) und der Zertifikatszeilen.</summary>
internal sealed record ZerezPageData(
    IReadOnlyDictionary<ZerezDetailField, string?> Values,
    IReadOnlyList<string> Certificates);

/// <summary>
/// Wandelt die Texte der Detailseite in eine <see cref="RegisteredUnit"/>. Zahlen mit Komma oder Punkt als Dezimaltrenner und
/// Einheit (W, kW, VA, kVA, V, kV, A, mA, kA) werden auf kW, kVA, V und A umgerechnet; ohne Einheit gilt die Basiseinheit des Feldes.
/// Werte ≤ 0 oder nicht lesbare Werte werden <c>null</c> (nie geschätzt).
/// </summary>
internal static partial class ZerezUnitParser
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static RegisteredUnit Parse(string zerezId, ZerezPageData data)
    {
        string? Text(ZerezDetailField f) => data.Values.GetValueOrDefault(f) is { } v && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
        decimal? Number(ZerezDetailField f, Quantity q) => ParseNumber(Text(f), q);

        return new RegisteredUnit
        {
            ZerezId = zerezId,
            UnitCode = Text(ZerezDetailField.UnitCode),
            Hersteller = Text(ZerezDetailField.Manufacturer),
            Modell = Text(ZerezDetailField.ModelName),
            Modellnummer = Text(ZerezDetailField.ModelNumber),
            BemessungswirkleistungKw = Number(ZerezDetailField.RatedActivePower, Quantity.Power),
            BemessungsscheinleistungKva = Number(ZerezDetailField.RatedApparentPower, Quantity.Power),
            MaxWirkleistungKw = Number(ZerezDetailField.MaxActivePower, Quantity.Power),
            MaxScheinleistungKva = Number(ZerezDetailField.MaxApparentPower, Quantity.Power),
            BemessungsspannungV = Number(ZerezDetailField.RatedVoltage, Quantity.Voltage),
            BemessungsstromA = Number(ZerezDetailField.RatedCurrent, Quantity.Current),
            KurzschlussspitzenstromA = Number(ZerezDetailField.ShortCircuitPeakCurrent, Quantity.Current),
            AnfangsKurzschlusswechselstromA = Number(ZerezDetailField.InitialShortCircuitAlternatingCurrent, Quantity.Current),
            Zertifikate = data.Certificates.Select(ParseCertificate).Where(c => c is not null).Select(c => c!).ToList(),
        };
    }

    internal enum Quantity { Power, Voltage, Current }

    /// <summary>Zahl + optionale Einheit → Basiseinheit (kW/kVA, V, A).</summary>
    internal static decimal? ParseNumber(string? text, Quantity quantity)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var match = NumberWithUnit().Match(text);
        if (!match.Success)
            return null;

        var raw = match.Groups["n"].Value;
        // 1.234,5 (Punkt = Tausender) und 12,5 (Komma = Dezimal) deutsch; nur Punkt = Dezimal (englische Schreibweise).
        var normalized = raw.Contains(',') ? raw.Replace(".", "").Replace(',', '.') : raw;
        if (!decimal.TryParse(normalized, NumberStyles.Float, Invariant, out var value))
            return null;

        var factor = Factor(match.Groups["u"].Value, quantity);
        if (factor is null)
            return null;
        value *= factor.Value;
        return value > 0 ? value : null;
    }

    /// <summary>Faktor von der angegebenen Einheit auf die Basiseinheit (kW/kVA, V, A); <c>null</c> = unbekannte Einheit.</summary>
    private static decimal? Factor(string unit, Quantity quantity)
    {
        var u = unit.Trim();
        return quantity switch
        {
            Quantity.Power => u.ToLowerInvariant() switch
            {
                "" or "kw" or "kva" => 1m,
                "w" or "va" => 0.001m,
                "mw" or "mva" => 1000m,
                _ => null,
            },
            Quantity.Voltage => u switch { "" or "V" or "v" => 1m, "kV" or "kv" => 1000m, "mV" => 0.001m, _ => null },
            Quantity.Current => u switch { "" or "A" or "a" => 1m, "kA" or "ka" => 1000m, "mA" => 0.001m, _ => null },
            _ => null,
        };
    }

    private static UnitCertificate? ParseCertificate(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return null;
        var text = line.Trim();
        DateOnly? until = null;
        if (DateMatch().Match(text) is { Success: true } m)
        {
            var formats = new[] { "dd.MM.yyyy", "yyyy-MM-dd", "d.M.yyyy" };
            if (DateOnly.TryParseExact(m.Value, formats, Invariant, DateTimeStyles.None, out var parsed))
                until = parsed;
        }
        var number = text.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return new UnitCertificate(number, until);
    }

    [GeneratedRegex(@"^\s*(?<n>[-+]?\d+(?:[.,]\d+)*)\s*(?<u>[A-Za-zµ]*)")]
    private static partial Regex NumberWithUnit();

    [GeneratedRegex(@"\d{4}-\d{2}-\d{2}|\d{1,2}\.\d{1,2}\.\d{4}")]
    private static partial Regex DateMatch();
}
