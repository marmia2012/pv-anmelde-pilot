namespace PvAutopilot.Core.Registry;

/// <summary>
/// Eine Einheit aus dem Zentralen Register für Einheiten- und Komponentenzertifikate (ZEREZ). Alle Werte sind nullable:
/// <c>null</c> = auf der Seite nicht angegeben. Einheiten: kW, kVA, V, A (der Leser rechnet um).
/// Produkt- und Zertifikatsdaten, kein Personenbezug.
/// </summary>
public sealed record RegisteredUnit
{
    /// <summary>ZEREZ-ID, unter der gesucht wurde (Einheiten-Code, wie an der Reonic-Komponente eingetragen); beim Speichern gesetzt.</summary>
    public string ZerezId { get; init; } = string.Empty;

    /// <summary>Einheiten-Code laut Register (<c>unitCode</c>).</summary>
    public string? UnitCode { get; init; }

    public string? Hersteller { get; init; }
    public string? Modell { get; init; }
    public string? Modellnummer { get; init; }

    /// <summary>Bemessungswirkleistung in kW (<c>ratedActivePower</c>).</summary>
    public decimal? BemessungswirkleistungKw { get; init; }

    /// <summary>Bemessungsscheinleistung in kVA (<c>ratedApparentPower</c>).</summary>
    public decimal? BemessungsscheinleistungKva { get; init; }

    /// <summary>Maximale Wirkleistung in kW (<c>maxActivePower</c>).</summary>
    public decimal? MaxWirkleistungKw { get; init; }

    /// <summary>Maximale Scheinleistung in kVA (<c>maxApparentPower</c>).</summary>
    public decimal? MaxScheinleistungKva { get; init; }

    /// <summary>Bemessungsspannung in V (<c>ratedVoltage</c>).</summary>
    public decimal? BemessungsspannungV { get; init; }

    /// <summary>Bemessungsstrom in A (<c>ratedCurrent</c>).</summary>
    public decimal? BemessungsstromA { get; init; }

    /// <summary>Kurzschlussspitzenstrom in A (<c>shortCircuitPeakCurrent</c>).</summary>
    public decimal? KurzschlussspitzenstromA { get; init; }

    /// <summary>Anfangs-Kurzschlusswechselstrom in A (<c>initialShortCircuitAlternatingCurrent</c>).</summary>
    public decimal? AnfangsKurzschlusswechselstromA { get; init; }

    public IReadOnlyList<UnitCertificate> Zertifikate { get; init; } = [];
}

/// <summary>Zertifikat einer Einheit; Gültigkeit nur, soweit sie auf der Seite steht.</summary>
public sealed record UnitCertificate(string? Nummer, DateOnly? GueltigBis);
