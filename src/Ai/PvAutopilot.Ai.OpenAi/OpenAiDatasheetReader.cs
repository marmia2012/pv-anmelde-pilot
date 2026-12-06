using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Datasheets;

namespace PvAutopilot.Ai.OpenAi;

/// <summary>
/// Liest Datenblätter über die OpenAI Responses API: PDF als <c>input_file</c> (base64), Antwort als Structured Output
/// (<c>json_schema</c>, strict). Ohne API-Key deaktiviert (leere Werte). Es wird nie ein Antwort-Body geloggt – nur Produkt,
/// Anzahl gefundener Werte und Tokens.
/// </summary>
/// <remarks>
/// 429, 5xx, 401/403/404 und Timeout werfen (technischer Fehler, Retry bzw. Blockade). Ein abgelehntes Dokument (400), eine
/// unvollständige Antwort oder eine nicht schemakonforme Antwort ergeben <see cref="DatasheetReadResult.NotRead"/> mit Warnung.
/// </remarks>
public sealed class OpenAiDatasheetReader(HttpClient http, IOptions<OpenAiOptions> options, ILogger<OpenAiDatasheetReader> logger)
    : IDatasheetReader
{
    public async Task<DatasheetReadResult> ReadAsync(DatasheetRequest request, byte[] pdf, CancellationToken ct)
    {
        var o = options.Value;
        if (!o.IsEnabled)
        {
            logger.LogDebug("KI-Auslesen deaktiviert (OpenAI:ApiKey leer): {Hersteller} {Modell}", request.Hersteller, request.Modell);
            return DatasheetReadResult.NotRead;
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, "responses") { Content = JsonContent.Create(BuildBody(o, request, pdf)) };
        using var response = await http.SendAsync(message, ct);

        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            logger.LogWarning("OpenAI lehnte das Datenblatt ab (HTTP 400): {Hersteller} {Modell}", request.Hersteller, request.Modell);
            return DatasheetReadResult.NotRead;
        }
        if (!response.IsSuccessStatusCode)
        {
            var hint = response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound
                ? " – OpenAI:ApiKey und OpenAI:Model prüfen"
                : string.Empty;
            // Kein Body: er kann Teile des Dokuments zitieren.
            throw new HttpRequestException($"OpenAI Responses API: HTTP {(int)response.StatusCode}{hint}", null, response.StatusCode);
        }

        JsonDocument? doc;
        try
        {
            doc = await response.Content.ReadFromJsonAsync<JsonDocument>(ct);
        }
        catch (JsonException)
        {
            doc = null;
        }
        using var _ = doc;

        var tokens = Tokens(doc);
        if (doc is null || !TryGetOutputText(doc.RootElement, out var text) || DatasheetValuesParser.Parse(text) is not { } values)
        {
            logger.LogWarning("OpenAI-Antwort nicht verwertbar: {Hersteller} {Modell}, {Tokens} Tokens", request.Hersteller, request.Modell, tokens);
            return DatasheetReadResult.NotRead;
        }

        logger.LogInformation("Datenblatt ausgelesen: {Hersteller} {Modell}, {ValueCount} Werte, {Tokens} Tokens",
            request.Hersteller, request.Modell, values.FoundCount, tokens);
        return new DatasheetReadResult(values, o.Model);
    }

    private static object BuildBody(OpenAiOptions o, DatasheetRequest request, byte[] pdf) => new
    {
        model = o.Model,
        instructions = DatasheetSchema.Instructions,
        input = new object[]
        {
            new
            {
                role = "user",
                content = new object[]
                {
                    new { type = "input_file", filename = "datenblatt.pdf", file_data = "data:application/pdf;base64," + Convert.ToBase64String(pdf) },
                    new
                    {
                        type = "input_text",
                        text = $"Gerät: {request.Hersteller} {request.Modell}. Geräteart: {(request.Kind == ProductKind.Speicher ? "Batteriespeicher (ggf. mit Hybrid-/Speicherumrichter)" : "Wechselrichter")}. "
                            + "Lies die Werte aus dem beigefügten Datenblatt.",
                    },
                },
            },
        },
        text = new
        {
            format = new { type = "json_schema", name = DatasheetSchema.Name, strict = true, schema = DatasheetSchema.Create() },
        },
        store = false,
    };

    /// <summary>Text der ersten <c>output_text</c>-Ausgabe einer abgeschlossenen Antwort; Verweigerung oder Abbruch ergeben <c>false</c>.</summary>
    private static bool TryGetOutputText(JsonElement root, out string text)
    {
        text = string.Empty;
        if (root.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String && status.GetString() != "completed")
            return false;
        if (!root.TryGetProperty("output", out var output) || output.ValueKind != JsonValueKind.Array)
            return false;

        foreach (var item in output.EnumerateArray())
        {
            if (!item.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var part in content.EnumerateArray())
            {
                if (part.TryGetProperty("type", out var type) && type.GetString() == "output_text"
                    && part.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
                {
                    text = t.GetString()!;
                    return true;
                }
            }
        }
        return false;
    }

    private static long Tokens(JsonDocument? doc) =>
        doc?.RootElement.TryGetProperty("usage", out var usage) == true && usage.ValueKind == JsonValueKind.Object
            && usage.TryGetProperty("total_tokens", out var total) && total.TryGetInt64(out var n)
            ? n
            : 0;
}

/// <summary>Prüft die Antwort gegen das Schema und übernimmt nur plausible Werte; alles andere wird <c>null</c>.</summary>
internal static class DatasheetValuesParser
{
    /// <returns><c>null</c>, wenn die Antwort kein schemakonformes Objekt ist.</returns>
    public static DatasheetValues? Parse(string json)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
        if (node is not JsonObject obj)
            return null;

        // Strict-Schema: alle Eigenschaften müssen vorhanden sein, keine weiteren.
        if (obj.Count != DatasheetSchema.Properties.Length || DatasheetSchema.Properties.Any(p => !obj.ContainsKey(p)))
            return null;

        try
        {
            var kopplung = Text(obj, "kopplung")?.ToUpperInvariant() switch
            {
                "AC" => Speicherkopplung.Ac,
                "DC" => Speicherkopplung.Dc,
                null => (Speicherkopplung?)null,
                _ => throw new FormatException(),
            };

            return new DatasheetValues
            {
                ScheinleistungKva = Positive(obj, "scheinleistung_kva"),
                WirkleistungKw = Positive(obj, "wirkleistung_kw"),
                BemessungsstromA = Positive(obj, "bemessungsstrom_a"),
                Verschiebungsfaktor = Positive(obj, "verschiebungsfaktor") is { } cos and <= 1 ? cos : null,
                Phasen = Positive(obj, "phasen") is { } p && p is 1 or 2 or 3 ? (int)p : null,
                UGroesserV = Positive(obj, "u_groesser_v"),
                NutzbareKapazitaetKwh = Positive(obj, "nutzbare_kapazitaet_kwh"),
                Kopplung = kopplung,
                Inselnetzfaehig = obj["inselnetzfaehig"] is JsonValue b && b.TryGetValue<bool>(out var flag) ? flag : null,
                UmrichterHersteller = Text(obj, "umrichter_hersteller"),
                UmrichterTyp = Text(obj, "umrichter_typ"),
            };
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException)
        {
            return null;
        }
    }

    private static decimal? Positive(JsonObject obj, string name)
    {
        if (obj[name] is null)
            return null;
        if (obj[name] is not JsonValue value || !value.TryGetValue<decimal>(out var number))
            throw new FormatException();
        return number > 0 ? number : null;
    }

    private static string? Text(JsonObject obj, string name)
    {
        if (obj[name] is null)
            return null;
        if (obj[name] is not JsonValue value || !value.TryGetValue<string>(out var text))
            throw new FormatException();
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
