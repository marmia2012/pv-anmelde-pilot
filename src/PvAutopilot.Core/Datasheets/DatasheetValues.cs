using System.Text.Json.Serialization;
using PvAutopilot.Core.DataCard;

namespace PvAutopilot.Core.Datasheets;

/// <summary>
/// Produktart, für die ein Datenblatt gelesen wird. <see cref="Hybrid"/>: dasselbe Gerät ist in der Datenkarte Wechselrichter
/// und Speicher (z. B. All-in-One-Speichersystem) – alle Felder sind relevant.
/// </summary>
public enum ProductKind { Wechselrichter, Speicher, Hybrid }

/// <summary>Woher die Werte eines Produkts stammen: aus dem Datenblatt per KI oder von Hand korrigiert.</summary>
public enum DatasheetOrigin { Ki, Manuell }

/// <summary>
/// Technische Werte aus dem Datenblatt eines Wechselrichters oder Speichers. Alle Werte sind nullable:
/// <c>null</c> = nicht im Datenblatt angegeben (nie geschätzt). Beim Speicher gehören die Leistungswerte,
/// <see cref="Phasen"/> und <see cref="Verschiebungsfaktor"/> zum Umrichter des Speichersystems.
/// </summary>
public sealed record DatasheetValues
{
    /// <summary>Max. Scheinleistung in kVA.</summary>
    public decimal? ScheinleistungKva { get; init; }

    /// <summary>Max. Wirkleistung in kW.</summary>
    public decimal? WirkleistungKw { get; init; }

    /// <summary>Bemessungsstrom (AC) in A.</summary>
    public decimal? BemessungsstromA { get; init; }

    /// <summary>Verschiebungsfaktor cos φ, kleinster einstellbarer Wert (z. B. 0,8).</summary>
    public decimal? Verschiebungsfaktor { get; init; }

    /// <summary>Anzahl der Phasen des (Netz-)Anschlusses des Wechselrichters bzw. Umrichters (1 oder 3).</summary>
    public int? Phasen { get; init; }

    /// <summary>Eingestellter Wert des Spannungssteigerungsschutzes U&gt; in V, falls angegeben.</summary>
    public decimal? UGroesserV { get; init; }

    /// <summary>Nutzbare Speicherkapazität in kWh (nur Speicher).</summary>
    public decimal? NutzbareKapazitaetKwh { get; init; }

    /// <summary>AC- oder DC-Kopplung (nur Speicher).</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public Speicherkopplung? Kopplung { get; init; }

    /// <summary>Inselnetz-/Ersatzstromfähigkeit (nur Speicher).</summary>
    public bool? Inselnetzfaehig { get; init; }

    public string? UmrichterHersteller { get; init; }
    public string? UmrichterTyp { get; init; }

    /// <summary>Anzahl der Werte, die gefunden wurden (nicht <c>null</c>).</summary>
    [JsonIgnore]
    public int FoundCount =>
        new object?[]
        {
            ScheinleistungKva, WirkleistungKw, BemessungsstromA, Verschiebungsfaktor, Phasen, UGroesserV,
            NutzbareKapazitaetKwh, Kopplung, Inselnetzfaehig, NullIfBlank(UmrichterHersteller), NullIfBlank(UmrichterTyp),
        }.Count(v => v is not null);

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}

/// <summary>Auftrag an den <see cref="IDatasheetReader"/>. Hersteller und Modell sind Produktnamen, keine personenbezogenen Daten.</summary>
public sealed record DatasheetRequest(string Hersteller, string Modell, ProductKind Kind);

/// <param name="Values">Gelesene Werte; leer, wenn nichts gelesen wurde.</param>
/// <param name="Model">
/// Name des KI-Modells, das gelesen hat. <c>null</c> = es wurde nicht gelesen (Reader deaktiviert, Antwort nicht
/// verwertbar oder dauerhafter Fehler); ein solches Ergebnis wird nicht zwischengespeichert.
/// </param>
/// <param name="Problem">
/// Grund, warum nicht gelesen werden konnte, wenn ein Mensch davon wissen sollte (dauerhafter Fehler wie ungültiger Key oder
/// aufgebrauchtes Kontingent). Ohne personenbezogene Daten und ohne Antwort-Body; wird als Warnung am Vorgang vermerkt.
/// </param>
public sealed record DatasheetReadResult(DatasheetValues Values, string? Model, string? Problem = null)
{
    public static DatasheetReadResult NotRead { get; } = new(new DatasheetValues(), null);

    /// <summary>Nicht gelesen wegen eines dauerhaften Fehlers; der Vorgang läuft ohne Werte weiter.</summary>
    public static DatasheetReadResult Failed(string problem) => new(new DatasheetValues(), null, problem);
}

/// <summary>
/// Liest technische Werte aus einem Datenblatt (PDF). Vorübergehende technische Fehler (Rate-Limit, 5xx, Timeout) werfen eine
/// Exception (Retry). Ein deaktivierter Reader oder eine nicht verwertbare Antwort liefert <see cref="DatasheetReadResult.NotRead"/>,
/// ein dauerhafter Fehler (z. B. ungültiger Key, Kontingent aufgebraucht) <see cref="DatasheetReadResult.Failed"/>: Die Werte sind
/// optional und dürfen den Vorgang nicht blockieren.
/// </summary>
public interface IDatasheetReader
{
    Task<DatasheetReadResult> ReadAsync(DatasheetRequest request, byte[] pdf, CancellationToken ct);
}

/// <summary>Standard ohne KI-Anbindung: liest nichts. Eine KI-Anbindung (z. B. <c>AddOpenAi()</c>) ersetzt ihn.</summary>
public sealed class NullDatasheetReader : IDatasheetReader
{
    public Task<DatasheetReadResult> ReadAsync(DatasheetRequest request, byte[] pdf, CancellationToken ct) =>
        Task.FromResult(DatasheetReadResult.NotRead);
}
