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
/// 429 (Rate-Limit), 5xx und Timeout werfen (technischer Fehler, Retry bzw. Blockade). 401/403/404 und 429 mit Fehlercode
/// <c>insufficient_quota</c> sind dauerhaft: <see cref="DatasheetReadResult.Failed"/> mit Grund (Werte leer, Vorgang läuft weiter,
/// nichts wird zwischengespeichert). Ein abgelehntes Dokument (400), eine unvollständige Antwort oder eine nicht schemakonforme
/// Antwort ergeben <see cref="DatasheetReadResult.NotRead"/> mit Warnung im Log.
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
            var status = (int)response.StatusCode;
            // Dauerhafte Fehler: Ein Retry hilft nicht, die Werte sind optional → nicht gelesen, Vorgang läuft weiter.
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            {
                logger.LogWarning("OpenAI: HTTP {StatusCode}, Datenblatt nicht ausgelesen – OpenAI:ApiKey und OpenAI:Model prüfen: {Hersteller} {Modell}",
                    status, request.Hersteller, request.Modell);
                return DatasheetReadResult.Failed($"OpenAI HTTP {status} – OpenAI:ApiKey und OpenAI:Model prüfen");
            }
            if (response.StatusCode == HttpStatusCode.TooManyRequests && await IsInsufficientQuotaAsync(response, ct))
            {
                logger.LogWarning("OpenAI: Kontingent aufgebraucht (insufficient_quota), Datenblatt nicht ausgelesen: {Hersteller} {Modell}",
                    request.Hersteller, request.Modell);
                return DatasheetReadResult.Failed("OpenAI-Kontingent aufgebraucht (HTTP 429 insufficient_quota) – Abrechnung/Limits prüfen");
            }
            // Vorübergehend (Rate-Limit, 5xx): technischer Fehler, Retry. Kein Body: er kann Teile des Dokuments zitieren.
            throw new HttpRequestException($"OpenAI Responses API: HTTP {status}", null, response.StatusCode);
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
                        text = $"Gerät: {request.Hersteller} {request.Modell}. Geräteart: {DeviceKind(request.Kind)}. "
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

    internal static string DeviceKind(ProductKind kind) => kind switch
    {
        ProductKind.Speicher => "Batteriespeicher (ggf. mit Hybrid-/Speicherumrichter)",
        ProductKind.Hybrid => "Hybridgerät (Wechselrichter mit integriertem Batteriespeicher) – alle Felder sind relevant",
        _ => "Wechselrichter",
    };

    /// <summary>
    /// <c>true</c>, wenn der Fehler-Body den Code <c>insufficient_quota</c> trägt (Kontingent/Abrechnung, kein Rate-Limit).
    /// Nur der Code wird gelesen, der Body nie geloggt.
    /// </summary>
    private static async Task<bool> IsInsufficientQuotaAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            using var doc = await response.Content.ReadFromJsonAsync<JsonDocument>(ct);
            return doc is not null && doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object
                && ((error.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String && code.GetString() == "insufficient_quota")
                    || (error.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "insufficient_quota"));
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            return false;
        }
    }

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
