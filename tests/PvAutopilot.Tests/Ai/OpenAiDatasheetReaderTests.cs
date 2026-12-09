using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PvAutopilot.Ai.OpenAi;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Core.Datasheets;
using PvAutopilot.Tests.Sources;
using PvAutopilot.Tests.Sources.HubSpot;

namespace PvAutopilot.Tests.Ai;

public class OpenAiDatasheetReaderTests
{
    private const string ApiKey = "sk-test-geheim-4711";
    private static readonly byte[] Pdf = [0x25, 0x50, 0x44, 0x46, 1, 2, 3];
    private static readonly DatasheetRequest Request = new("Hersteller B", "WR 8K", ProductKind.Wechselrichter);

    private readonly FakeHttp _http = new();
    private readonly CapturingLogger<OpenAiDatasheetReader> _log = new();
    private OpenAiOptions _options = new() { ApiKey = ApiKey, Model = "gpt-test-model" };

    private OpenAiDatasheetReader Reader() =>
        new(new HttpClient(_http) { BaseAddress = new Uri("https://api.openai.com/v1/") }, Options.Create(_options), _log);

    /// <summary>Alle Eigenschaften des strikten Schemas; <paramref name="overrides"/> ersetzt Werte, <c>null</c> entfernt nichts.</summary>
    private static JsonObject AnswerObject(Action<JsonObject>? change = null)
    {
        var o = new JsonObject();
        foreach (var p in DatasheetSchema.Properties)
            o[p] = null;
        o["scheinleistung_kva"] = 8.8m;
        o["phasen"] = 3;
        change?.Invoke(o);
        return o;
    }

    private static string Response(string outputText, string status = "completed", int tokens = 1234) =>
        new JsonObject
        {
            ["status"] = status,
            ["output"] = new JsonArray(new JsonObject
            {
                ["content"] = new JsonArray(new JsonObject { ["type"] = "output_text", ["text"] = outputText }),
            }),
            ["usage"] = new JsonObject { ["total_tokens"] = tokens },
        }.ToJsonString();

    private void Answer(JsonObject answer) => _http.Respond = _ => FakeHttp.Json(Response(answer.ToJsonString()));

    // ---- Anfrage ----

    [Fact]
    public async Task Request_carries_the_pdf_as_base64_input_file_and_a_strict_json_schema_with_the_configured_model()
    {
        Answer(AnswerObject());

        await Reader().ReadAsync(Request, Pdf, default);

        var sent = Assert.Single(_http.Requests);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("https://api.openai.com/v1/responses", sent.Uri.ToString());
        var body = JsonNode.Parse(sent.Body!)!;
        Assert.Equal("gpt-test-model", body["model"]!.GetValue<string>());
        var content = body["input"]![0]!["content"]!.AsArray();
        var file = content.Single(c => c!["type"]!.GetValue<string>() == "input_file")!;
        Assert.Equal("data:application/pdf;base64," + Convert.ToBase64String(Pdf), file["file_data"]!.GetValue<string>());
        var text = content.Single(c => c!["type"]!.GetValue<string>() == "input_text")!["text"]!.GetValue<string>();
        Assert.Contains("Hersteller B WR 8K", text);
        var format = body["text"]!["format"]!;
        Assert.Equal("json_schema", format["type"]!.GetValue<string>());
        Assert.True(format["strict"]!.GetValue<bool>());
        Assert.False(format["schema"]!["additionalProperties"]!.GetValue<bool>());
        Assert.Equal(DatasheetSchema.Properties.Length, format["schema"]!["required"]!.AsArray().Count);
        Assert.Equal(DatasheetSchema.Properties.Length, format["schema"]!["properties"]!.AsObject().Count);
        Assert.False(body["store"]!.GetValue<bool>());
        Assert.NotNull(body["instructions"]);
    }

    [Theory]
    [InlineData(ProductKind.Speicher, "Batteriespeicher")]
    [InlineData(ProductKind.Wechselrichter, "Wechselrichter")]
    [InlineData(ProductKind.Hybrid, "Hybridgerät (Wechselrichter mit integriertem Batteriespeicher) – alle Felder sind relevant")]
    public async Task Request_names_the_device_kind(ProductKind kind, string expected)
    {
        Answer(AnswerObject());

        await Reader().ReadAsync(Request with { Kind = kind }, Pdf, default);

        Assert.Contains($"Geräteart: {expected}", JsonNode.Parse(_http.Requests[0].Body!)!["input"]![0]!["content"]![1]!["text"]!.GetValue<string>());
    }

    // ---- Antwort ----

    [Fact]
    public async Task Valid_answer_gives_the_values_and_the_model()
    {
        Answer(AnswerObject(o =>
        {
            o["bemessungsstrom_a"] = 12.7m;
            o["verschiebungsfaktor"] = 0.8m;
            o["u_groesser_v"] = 253;
            o["nutzbare_kapazitaet_kwh"] = 9.5m;
            o["kopplung"] = "DC";
            o["inselnetzfaehig"] = true;
            o["umrichter_hersteller"] = " Umrichter AG ";
            o["umrichter_typ"] = "UX 5";
        }));

        var result = await Reader().ReadAsync(Request, Pdf, default);

        Assert.Equal("gpt-test-model", result.Model);
        var v = result.Values;
        Assert.Equal(8.8m, v.ScheinleistungKva);
        Assert.Equal(3, v.Phasen);
        Assert.Equal(12.7m, v.BemessungsstromA);
        Assert.Equal(0.8m, v.Verschiebungsfaktor);
        Assert.Equal(253m, v.UGroesserV);
        Assert.Equal(9.5m, v.NutzbareKapazitaetKwh);
        Assert.Equal(Speicherkopplung.Dc, v.Kopplung);
        Assert.True(v.Inselnetzfaehig);
        Assert.Equal("Umrichter AG", v.UmrichterHersteller);
        Assert.Equal("UX 5", v.UmrichterTyp);
        Assert.Null(v.WirkleistungKw);
    }

    [Fact]
    public async Task All_null_answer_is_a_valid_read_with_no_values()
    {
        Answer(AnswerObject(o => { o["scheinleistung_kva"] = null; o["phasen"] = null; }));

        var result = await Reader().ReadAsync(Request, Pdf, default);

        Assert.Equal("gpt-test-model", result.Model);
        Assert.Equal(0, result.Values.FoundCount);
    }

    [Fact]
    public async Task Answer_part_before_the_output_text_is_skipped()
    {
        var json = new JsonObject
        {
            ["status"] = "completed",
            ["output"] = new JsonArray(
                new JsonObject { ["type"] = "reasoning", ["summary"] = new JsonArray() },
                new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "output_text", ["text"] = AnswerObject().ToJsonString() }) }),
        }.ToJsonString();
        _http.Respond = _ => FakeHttp.Json(json);

        var result = await Reader().ReadAsync(Request, Pdf, default);

        Assert.Equal(8.8m, result.Values.ScheinleistungKva);
    }

    [Fact]
    public async Task Answer_violating_the_schema_is_not_read_and_warns_without_content()
    {
        var wrong = AnswerObject(o => o["geheimes_extra_feld"] = "VERTRAULICHER-INHALT");
        Answer(wrong);

        var result = await Reader().ReadAsync(Request, Pdf, default);

        Assert.Null(result.Model);
        Assert.Equal(0, result.Values.FoundCount);
        Assert.Contains(_log.Messages, m => m.StartsWith("Warning"));
        Assert.DoesNotContain("VERTRAULICHER", _log.All);
    }

    [Fact]
    public async Task Answer_with_missing_property_is_not_read()
    {
        var o = AnswerObject();
        o.Remove("phasen");
        Answer(o);

        Assert.Null((await Reader().ReadAsync(Request, Pdf, default)).Model);
    }

    [Theory]
    [InlineData("incomplete")]
    [InlineData("failed")]
    [InlineData("in_progress")]
    public async Task Status_other_than_completed_is_not_read_and_warns(string status)
    {
        _http.Respond = _ => FakeHttp.Json(Response(AnswerObject().ToJsonString(), status));

        var result = await Reader().ReadAsync(Request, Pdf, default);

        Assert.Null(result.Model);
        Assert.Equal(0, result.Values.FoundCount);
        Assert.Contains(_log.Messages, m => m.StartsWith("Warning"));
    }

    [Fact]
    public async Task Refusal_without_output_text_is_not_read()
    {
        var json = new JsonObject
        {
            ["status"] = "completed",
            ["output"] = new JsonArray(new JsonObject
            {
                ["content"] = new JsonArray(new JsonObject { ["type"] = "refusal", ["refusal"] = "Das kann ich nicht" }),
            }),
        }.ToJsonString();
        _http.Respond = _ => FakeHttp.Json(json);

        Assert.Null((await Reader().ReadAsync(Request, Pdf, default)).Model);
    }

    [Theory]
    [InlineData("kein json")]
    [InlineData("[]")]
    [InlineData("{}")]
    public async Task Non_object_or_empty_answer_text_is_not_read(string text)
    {
        _http.Respond = _ => FakeHttp.Json(Response(text));

        Assert.Null((await Reader().ReadAsync(Request, Pdf, default)).Model);
    }

    [Fact]
    public async Task Unparsable_http_body_is_not_read()
    {
        _http.Respond = _ => FakeHttp.Json("<html>Gateway</html>");

        Assert.Null((await Reader().ReadAsync(Request, Pdf, default)).Model);
    }

    [Fact]
    public async Task Bad_request_is_not_read_and_warns_without_the_response_body()
    {
        _http.Respond = _ => FakeHttp.Json("{\"error\":{\"message\":\"Datei zitiert: VERTRAULICHER-INHALT\"}}", HttpStatusCode.BadRequest);

        var result = await Reader().ReadAsync(Request, Pdf, default);

        Assert.Null(result.Model);
        Assert.Contains(_log.Messages, m => m.StartsWith("Warning"));
        Assert.DoesNotContain("VERTRAULICHER", _log.All);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Transient_errors_are_thrown_with_the_status_but_without_body_or_key(HttpStatusCode status)
    {
        _http.Respond = _ => FakeHttp.Json("{\"error\":{\"message\":\"Incorrect API key sk-test-geheim-4711 VERTRAULICHER-INHALT\",\"code\":\"rate_limit_exceeded\"}}", status);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => Reader().ReadAsync(Request, Pdf, default));

        Assert.Contains(((int)status).ToString(), ex.Message);
        Assert.Equal(status, ex.StatusCode);
        Assert.DoesNotContain("VERTRAULICHER", ex.Message);
        Assert.DoesNotContain("sk-", ex.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task Permanent_config_errors_are_not_read_with_a_reason_and_hint_but_without_body_or_key(HttpStatusCode status)
    {
        _http.Respond = _ => FakeHttp.Json("{\"error\":{\"message\":\"Incorrect API key sk-test-geheim-4711 VERTRAULICHER-INHALT\"}}", status);

        var result = await Reader().ReadAsync(Request, Pdf, default);

        Assert.Null(result.Model);
        Assert.Equal(0, result.Values.FoundCount);
        Assert.Contains(((int)status).ToString(), result.Problem);
        Assert.Contains("OpenAI:ApiKey", result.Problem);
        Assert.DoesNotContain("VERTRAULICHER", result.Problem);
        Assert.DoesNotContain("sk-", result.Problem);
        Assert.DoesNotContain("VERTRAULICHER", _log.All);
        Assert.DoesNotContain("sk-test", _log.All);
        Assert.Contains(_log.Messages, m => m.StartsWith("Warning"));
    }

    [Theory]
    [InlineData("{\"error\":{\"message\":\"You exceeded your current quota\",\"type\":\"insufficient_quota\",\"code\":\"insufficient_quota\"}}")]
    [InlineData("{\"error\":{\"message\":\"quota\",\"type\":\"insufficient_quota\",\"code\":null}}")]
    public async Task Rate_limit_with_insufficient_quota_is_permanent_and_not_read(string body)
    {
        _http.Respond = _ => FakeHttp.Json(body, HttpStatusCode.TooManyRequests);

        var result = await Reader().ReadAsync(Request, Pdf, default);

        Assert.Null(result.Model);
        Assert.Contains("insufficient_quota", result.Problem);
        Assert.DoesNotContain("exceeded", result.Problem);
    }

    [Theory]
    [InlineData("")]
    [InlineData("kein json")]
    [InlineData("{\"error\":\"insufficient_quota\"}")]
    public async Task Rate_limit_without_a_quota_code_stays_a_technical_error(string body)
    {
        _http.Respond = _ => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent(body) };

        await Assert.ThrowsAsync<HttpRequestException>(() => Reader().ReadAsync(Request, Pdf, default));
    }

    [Fact]
    public async Task Timeout_is_thrown_as_technical_error()
    {
        _http.Throw = new TaskCanceledException("timeout", new TimeoutException());

        await Assert.ThrowsAsync<TaskCanceledException>(() => Reader().ReadAsync(Request, Pdf, default));
    }

    [Fact]
    public async Task Without_api_key_the_reader_is_disabled_and_sends_nothing()
    {
        _options = new OpenAiOptions { ApiKey = "  ", Model = "gpt-test-model" };

        var result = await Reader().ReadAsync(Request, Pdf, default);

        Assert.Null(result.Model);
        Assert.Equal(0, result.Values.FoundCount);
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task Log_has_product_value_count_and_tokens_but_no_key_body_or_pdf()
    {
        Answer(AnswerObject(o => o["umrichter_hersteller"] = "VERTRAULICHER-INHALT"));

        await Reader().ReadAsync(Request, Pdf, default);

        Assert.Contains("Hersteller B", _log.All);
        Assert.Contains("ValueCount=3", _log.All);
        Assert.Contains("Tokens=1234", _log.All);
        Assert.DoesNotContain("VERTRAULICHER", _log.All);
        Assert.DoesNotContain(ApiKey, _log.All);
        Assert.DoesNotContain(Convert.ToBase64String(Pdf), _log.All);
    }

    [Fact]
    public async Task Disabled_log_does_not_contain_the_key()
    {
        _options = new OpenAiOptions();

        await Reader().ReadAsync(Request, Pdf, default);

        Assert.DoesNotContain(ApiKey, _log.All);
    }

    // ---- Startvalidierung ----

    private static IOptions<OpenAiOptions> Resolve(Dictionary<string, string?> config)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(config).Build();
        var services = new ServiceCollection().AddLogging();
        services.AddOpenAi(configuration);
        return services.BuildServiceProvider().GetRequiredService<IOptions<OpenAiOptions>>();
    }

    [Fact]
    public void Startup_validation_rejects_a_key_without_model()
    {
        var options = Resolve(new() { ["OpenAI:ApiKey"] = "sk-x" });

        var ex = Assert.Throws<OptionsValidationException>(() => options.Value);

        Assert.Contains("OpenAI:Model", ex.Message);
        Assert.DoesNotContain("sk-x", ex.Message);
    }

    [Fact]
    public void Startup_validation_accepts_no_key_and_no_model()
    {
        Assert.False(Resolve([]).Value.IsEnabled);
    }

    [Fact]
    public void Startup_validation_accepts_key_with_model()
    {
        var o = Resolve(new() { ["OpenAI:ApiKey"] = "sk-x", ["OpenAI:Model"] = "m" }).Value;

        Assert.True(o.IsEnabled);
        Assert.Equal(120, o.TimeoutSeconds);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("601")]
    [InlineData("-5")]
    public void Startup_validation_rejects_a_timeout_out_of_range(string seconds)
    {
        var options = Resolve(new() { ["OpenAI:TimeoutSeconds"] = seconds });

        Assert.Throws<OptionsValidationException>(() => options.Value);
    }

    [Fact]
    public void Reader_is_registered_for_the_datasheet_interface()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["OpenAI:ApiKey"] = "k", ["OpenAI:Model"] = "m" }).Build();
        var services = new ServiceCollection().AddLogging();
        services.AddOpenAi(configuration);

        Assert.IsType<OpenAiDatasheetReader>(services.BuildServiceProvider().GetRequiredService<IDatasheetReader>());
    }
}

public class DatasheetValuesParserTests
{
    private static JsonObject Full(Action<JsonObject>? change = null)
    {
        var o = new JsonObject();
        foreach (var p in DatasheetSchema.Properties)
            o[p] = null;
        change?.Invoke(o);
        return o;
    }

    private static DatasheetValues? Parse(Action<JsonObject>? change = null) => DatasheetValuesParser.Parse(Full(change).ToJsonString());

    [Fact]
    public void Implausible_numbers_become_null_but_the_rest_is_kept()
    {
        var v = Parse(o =>
        {
            o["scheinleistung_kva"] = 0;
            o["wirkleistung_kw"] = -4.6m;
            o["bemessungsstrom_a"] = 12m;
            o["u_groesser_v"] = -1;
            o["nutzbare_kapazitaet_kwh"] = 0;
        })!;

        Assert.Null(v.ScheinleistungKva);
        Assert.Null(v.WirkleistungKw);
        Assert.Equal(12m, v.BemessungsstromA);
        Assert.Null(v.UGroesserV);
        Assert.Null(v.NutzbareKapazitaetKwh);
    }

    [Theory]
    [InlineData(0.8, 0.8)]
    [InlineData(1.0, 1.0)]
    [InlineData(1.5, null)]
    [InlineData(0.0, null)]
    [InlineData(-0.9, null)]
    public void Displacement_factor_must_be_in_0_to_1(double input, double? expected)
    {
        var v = Parse(o => o["verschiebungsfaktor"] = input)!;

        Assert.Equal((decimal?)expected, v.Verschiebungsfaktor);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 3)]
    [InlineData(0, null)]
    [InlineData(4, null)]
    [InlineData(5, null)]
    [InlineData(3.5, null)]
    public void Phases_must_be_1_2_or_3(double input, int? expected)
    {
        Assert.Equal(expected, Parse(o => o["phasen"] = input)!.Phasen);
    }

    [Theory]
    [InlineData("AC", Speicherkopplung.Ac)]
    [InlineData("ac", Speicherkopplung.Ac)]
    [InlineData("DC", Speicherkopplung.Dc)]
    public void Coupling_maps_ac_and_dc(string input, Speicherkopplung expected)
    {
        Assert.Equal(expected, Parse(o => o["kopplung"] = input)!.Kopplung);
    }

    [Fact]
    public void Unknown_coupling_value_makes_the_whole_answer_invalid()
    {
        Assert.Null(Parse(o => o["kopplung"] = "Hybrid"));
    }

    [Fact]
    public void Wrong_type_makes_the_whole_answer_invalid()
    {
        Assert.Null(Parse(o => o["scheinleistung_kva"] = "acht"));
        Assert.Null(Parse(o => o["umrichter_typ"] = 5));
    }

    [Fact]
    public void Blank_text_becomes_null_and_text_is_trimmed()
    {
        var v = Parse(o => { o["umrichter_hersteller"] = "   "; o["umrichter_typ"] = "  UX 5 "; })!;

        Assert.Null(v.UmrichterHersteller);
        Assert.Equal("UX 5", v.UmrichterTyp);
    }

    [Fact]
    public void Boolean_island_capability_is_read_and_a_non_boolean_is_ignored()
    {
        Assert.False(Parse(o => o["inselnetzfaehig"] = false)!.Inselnetzfaehig);
        Assert.True(Parse(o => o["inselnetzfaehig"] = true)!.Inselnetzfaehig);
        Assert.Null(Parse(o => o["inselnetzfaehig"] = "ja")!.Inselnetzfaehig);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nicht json")]
    [InlineData("[1,2]")]
    [InlineData("\"text\"")]
    [InlineData("null")]
    public void Anything_that_is_not_a_json_object_is_invalid(string json)
    {
        Assert.Null(DatasheetValuesParser.Parse(json));
    }

    [Fact]
    public void Extra_or_missing_properties_are_invalid()
    {
        Assert.Null(Parse(o => o["zusatz"] = 1));
        Assert.Null(Parse(o => o.Remove("kopplung")));
    }

    [Fact]
    public void The_schema_lists_every_parsed_property_and_marks_the_nullable_ones()
    {
        var schema = DatasheetSchema.Create();

        Assert.Equal(DatasheetSchema.Properties.OrderBy(p => p), schema["properties"]!.AsObject().Select(p => p.Key).OrderBy(p => p));
        Assert.All(schema["properties"]!.AsObject(), p => Assert.Contains("null", p.Value!["type"]!.AsArray().Select(t => t!.GetValue<string>())));
    }
}
