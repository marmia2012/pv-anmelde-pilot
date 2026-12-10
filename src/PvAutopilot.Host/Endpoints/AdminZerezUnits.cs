using Microsoft.AspNetCore.Mvc;
using PvAutopilot.Core.Registry;

namespace PvAutopilot.Host.Endpoints;

/// <summary>
/// Gespeicherte ZEREZ-Einheiten ansehen, korrigieren und zum erneuten Lesen löschen (Gruppe <c>/admin</c>, Admin-Key). Die Werte sind
/// Produkt- und Zertifikatsdaten ohne Personenbezug.
/// </summary>
public static class AdminZerezUnits
{
    public static void MapZerezUnitEndpoints(this RouteGroupBuilder admin)
    {
        admin.MapGet("/products/zerez-units", async (string? zerezId, [FromServices] IZerezUnitStore store, CancellationToken ct) =>
            Results.Ok((await store.ListAsync(zerezId, ct)).Select(Describe)));

        // Korrektur von Hand: überschreibt die Werte des Eintrags und setzt die Herkunft auf „manuell“. Die ZEREZ-ID bleibt, ein
        // manueller Eintrag wird nie vom Register überschrieben.
        admin.MapPut("/products/zerez-units/{id:guid}", async (Guid id, RegisteredUnit unit, [FromServices] IZerezUnitStore store, [FromServices] TimeProvider time, CancellationToken ct) =>
        {
            if (Validate(unit) is { } error)
                return Results.BadRequest(new { error });
            if (await store.GetAsync(id, ct) is not { } entry)
                return Results.NotFound();

            entry.Unit = unit with { ZerezId = entry.ZerezId };
            entry.Origin = UnitOrigin.Manuell;
            entry.UpdatedAt = time.GetUtcNow();
            await store.SaveAsync(entry, ct);
            return Results.Ok(Describe(entry));
        });

        // Löschen erzwingt beim nächsten Vorgang ein neues Lesen aus dem Register.
        admin.MapDelete("/products/zerez-units/{id:guid}", async (Guid id, [FromServices] IZerezUnitStore store, CancellationToken ct) =>
            await store.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound());
    }

    /// <returns>Fehlermeldung oder <c>null</c>.</returns>
    public static string? Validate(RegisteredUnit u)
    {
        var numbers = new[]
        {
            u.BemessungswirkleistungKw, u.BemessungsscheinleistungKva, u.MaxWirkleistungKw, u.MaxScheinleistungKva,
            u.BemessungsspannungV, u.BemessungsstromA, u.KurzschlussspitzenstromA, u.AnfangsKurzschlusswechselstromA,
        };
        return numbers.Any(x => x < 0) ? "Leistungs-, Spannungs- und Stromwerte dürfen nicht negativ sein." : null;
    }

    private static object Describe(ZerezUnitEntry e) => new
    {
        e.Id, e.ZerezId,
        Herkunft = e.Origin == UnitOrigin.Register ? "register" : "manuell",
        e.CreatedAt, e.UpdatedAt,
        e.Unit,
    };
}
