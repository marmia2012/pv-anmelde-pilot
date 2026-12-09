namespace PvAutopilot.Core.Datasheets;

/// <summary>
/// Zwischengespeicherte Datenblattwerte eines Produkts (Tabelle <c>product_datasheet_values</c>), eindeutig je
/// (<see cref="Hersteller"/>, <see cref="Modell"/>, <see cref="DatasheetHash"/>).
/// </summary>
public sealed class ProductDatasheetValues
{
    public Guid Id { get; set; }
    public required string Hersteller { get; set; }
    public required string Modell { get; set; }

    /// <summary>
    /// Produktart beim ersten Lesen (<see cref="ProductKind.Hybrid"/>, wenn das Gerät in der Datenkarte Wechselrichter und Speicher ist).
    /// Nicht Teil des Cache-Schlüssels: Ein früher einseitig gelesener Eintrag gilt weiter, bis er per DELETE-Endpunkt entfernt wird.
    /// </summary>
    public ProductKind Produktart { get; set; }

    /// <summary>SHA-256 (hex, klein) des Datenblatts, aus dem die Werte stammen.</summary>
    public required string DatasheetHash { get; set; }

    public DatasheetValues Values { get; set; } = new();
    public DatasheetOrigin Origin { get; set; }

    /// <summary>KI-Modell, das gelesen hat; <c>null</c> bei manuellen Werten.</summary>
    public string? AiModel { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Ablage der Datenblattwerte (Instanz: Postgres).</summary>
public interface IProductDatasheetStore
{
    /// <summary>Alle Einträge zu einem Produkt (jeder Hash).</summary>
    Task<IReadOnlyList<ProductDatasheetValues>> FindByProductAsync(string hersteller, string modell, CancellationToken ct);

    /// <summary>
    /// Legt den Eintrag an. Gibt es (Hersteller, Modell, Hash) schon (paralleler Lauf), wird der vorhandene Eintrag
    /// zurückgegeben statt eine Ausnahme zu werfen.
    /// </summary>
    Task<ProductDatasheetValues> AddOrGetAsync(ProductDatasheetValues entry, CancellationToken ct);

    Task<IReadOnlyList<ProductDatasheetValues>> ListAsync(string? hersteller, string? modell, CancellationToken ct);
    Task<ProductDatasheetValues?> GetAsync(Guid id, CancellationToken ct);

    /// <summary>Speichert Änderungen an einem geladenen Eintrag.</summary>
    Task SaveAsync(ProductDatasheetValues entry, CancellationToken ct);

    /// <returns><c>false</c>, wenn es den Eintrag nicht gibt.</returns>
    Task<bool> DeleteAsync(Guid id, CancellationToken ct);
}
