using Microsoft.AspNetCore.Mvc;
using PvAutopilot.Core.Datasheets;

namespace PvAutopilot.Host.Endpoints;

/// <summary>
/// Datenblattwerte ansehen, korrigieren und zum erneuten Auslesen löschen (Gruppe <c>/admin</c>, Admin-Key). Die Werte sind
/// Produktdaten ohne Personenbezug.
/// </summary>
public static class AdminDatasheetValues
{
    public static void MapDatasheetValueEndpoints(this RouteGroupBuilder admin)
    {
        admin.MapGet("/products/datasheet-values", async (string? hersteller, string? modell, [FromServices] IProductDatasheetStore store, CancellationToken ct) =>
            Results.Ok((await store.ListAsync(hersteller, modell, ct)).Select(Describe)));

        // [FromServices]: die Route baut auch ohne registrierten Store auf (Tests mit Attrappen); zur Laufzeit ist er immer da.
        // Korrektur von Hand: überschreibt alle Werte des Eintrags und setzt die Herkunft auf „manuell“ (die KI überschreibt sie nie).
        admin.MapPut("/products/datasheet-values/{id:guid}", async (Guid id, DatasheetValues values, [FromServices] IProductDatasheetStore store, [FromServices] TimeProvider time, CancellationToken ct) =>
        {
            if (Validate(values) is { } error)
                return Results.BadRequest(new { error });
            if (await store.GetAsync(id, ct) is not { } entry)
                return Results.NotFound();

            entry.Values = values;
            entry.Origin = DatasheetOrigin.Manuell;
            entry.AiModel = null;
            entry.UpdatedAt = time.GetUtcNow();
            await store.SaveAsync(entry, ct);
            return Results.Ok(Describe(entry));
        });

        // Löschen erzwingt beim nächsten Vorgang ein neues Auslesen.
        admin.MapDelete("/products/datasheet-values/{id:guid}", async (Guid id, [FromServices] IProductDatasheetStore store, CancellationToken ct) =>
            await store.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound());
    }

    /// <returns>Fehlermeldung oder <c>null</c>.</returns>
    public static string? Validate(DatasheetValues v)
    {
        if (v.Phasen is not null and not (1 or 2 or 3))
            return "Phasen muss 1, 2 oder 3 sein.";
        if (new[] { v.ScheinleistungKva, v.WirkleistungKw, v.BemessungsstromA, v.UGroesserV, v.NutzbareKapazitaetKwh }.Any(x => x < 0))
            return "Leistungs-, Strom-, Spannungs- und Kapazitätswerte dürfen nicht negativ sein.";
        if (v.Verschiebungsfaktor is { } cos && (cos <= 0 || cos > 1))
            return "Verschiebungsfaktor muss zwischen 0 (ausgeschlossen) und 1 liegen.";
        return null;
    }

    private static object Describe(ProductDatasheetValues e) => new
    {
        e.Id, e.Hersteller, e.Modell,
        Produktart = e.Produktart.ToString(),
        e.DatasheetHash,
        Herkunft = e.Origin == DatasheetOrigin.Ki ? "ki" : "manuell",
        e.AiModel, e.CreatedAt, e.UpdatedAt,
        e.Values,
    };
}
