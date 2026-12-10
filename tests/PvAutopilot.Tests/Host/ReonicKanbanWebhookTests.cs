using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.Orders;
using PvAutopilot.Core.Processes;
using PvAutopilot.Host.Endpoints;
using PvAutopilot.Sources.HubSpot;
using PvAutopilot.Sources.Reonic;
using PvAutopilot.Sources.Reonic.Webhooks;
using PvAutopilot.Tests.Sources.HubSpot;
using PvAutopilot.Tests.Sources.Reonic;

namespace PvAutopilot.Tests.Host;

internal sealed class RecordingOfferLinksScheduler : IOfferLinksScheduler
{
    public List<(string Project, string? EventId)> Enqueued { get; } = [];
    public void Enqueue(string planningProjectId, string? eventId) => Enqueued.Add((planningProjectId, eventId));
}

/// <summary>C1: <c>project_kanbanColumnChanged</c> → Job „Angebotslinks“ nur für Wohnprojekte in der Spalte „Detailplanung fertig“.</summary>
public class ReonicKanbanWebhookTests
{
    private const string Secret = "test-webhook-secret";
    private const string Column = "col-detailplanung-fertig";

    private readonly FixedTime _time = new(TestData.Now);
    private readonly RecordingOrderScheduler _orders = new();
    private readonly RecordingOfferLinksScheduler _links = new();
    private readonly CapturingLogger<ReonicWebhookValidator> _log = new();

    private static string Body(string? column = Column, string projectType = "residential", string? projectId = "proj-1") => $$$"""
        {"version":1,"type":"project_kanbanColumnChanged","occurredAt":"2026-12-10T08:00:00Z","triggeredById":"user-1",
         "data":{"projectId":{{{(projectId is null ? "null" : $"\"{projectId}\"")}}},"projectType":"{{{projectType}}}","previousStage":"offer","newStage":"offer",
                 "previousKanbanColumnId":"col-vorher","newKanbanColumnId":{{{(column is null ? "null" : $"\"{column}\"")}}}}}
        """;

    private int? Post(string body, string eventId = "evt-1", string? configuredColumn = Column, bool withScheduler = true)
    {
        var timestamp = TestData.Now.ToUnixTimeSeconds().ToString();
        var headers = new HeaderDictionary
        {
            [ReonicWebhookValidator.EventIdHeader] = eventId,
            [ReonicWebhookValidator.TimestampHeader] = timestamp,
            [ReonicWebhookValidator.SignatureHeader] = ReonicWebhookValidatorTests.Sign(body, timestamp),
        };
        var validator = new ReonicWebhookValidator(Options.Create(new ReonicOptions { WebhookSecret = Secret }), _time);
        var result = ReonicWebhookEndpoints.Handle(Encoding.UTF8.GetBytes(body), headers, validator, _orders, _log,
            withScheduler ? _links : null, configuredColumn);
        return ((IStatusCodeHttpResult)result).StatusCode;
    }

    [Fact]
    public void Matching_column_enqueues_the_links_job_with_project_and_event_id()
    {
        Assert.Equal(200, Post(Body()));

        Assert.Equal([("proj-1", (string?)"evt-1")], _links.Enqueued);
        Assert.Empty(_orders.Enqueued);
    }

    [Fact]
    public void Column_id_is_compared_trimmed_and_case_insensitive()
    {
        Assert.Equal(200, Post(Body(), configuredColumn: "  COL-DETAILPLANUNG-FERTIG "));

        Assert.Single(_links.Enqueued);
    }

    [Theory]
    [InlineData("col-andere")]
    [InlineData(null)]
    public void Other_column_is_ignored_with_200(string? column)
    {
        Assert.Equal(200, Post(Body(column)));

        Assert.Empty(_links.Enqueued);
    }

    [Fact]
    public void Commercial_project_is_ignored()
    {
        Assert.Equal(200, Post(Body(projectType: "commercial")));

        Assert.Empty(_links.Enqueued);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void Without_configured_column_nothing_is_enqueued(string? configured)
    {
        Assert.Equal(200, Post(Body(), configuredColumn: configured));

        Assert.Empty(_links.Enqueued);
    }

    [Fact]
    public void Without_links_scheduler_nothing_is_enqueued()
    {
        Assert.Equal(200, Post(Body(), withScheduler: false));
    }

    [Fact]
    public void Missing_project_id_is_400()
    {
        Assert.Equal(400, Post(Body(projectId: null)));

        Assert.Empty(_links.Enqueued);
    }

    [Fact]
    public void Same_event_delivered_twice_is_enqueued_with_the_same_event_id_for_the_job_dedupe()
    {
        Post(Body());
        Post(Body());

        Assert.Equal(2, _links.Enqueued.Count);
        Assert.All(_links.Enqueued, e => Assert.Equal("evt-1", e.EventId));
    }

    [Fact]
    public void Wrong_signature_is_401_without_enqueue()
    {
        var timestamp = TestData.Now.ToUnixTimeSeconds().ToString();
        var headers = new HeaderDictionary
        {
            [ReonicWebhookValidator.TimestampHeader] = timestamp,
            [ReonicWebhookValidator.SignatureHeader] = "sha256=" + new string('0', 64),
        };
        var validator = new ReonicWebhookValidator(Options.Create(new ReonicOptions { WebhookSecret = Secret }), _time);

        var result = ReonicWebhookEndpoints.Handle(Encoding.UTF8.GetBytes(Body()), headers, validator, _orders, _log, _links, Column);

        Assert.Equal(401, ((IStatusCodeHttpResult)result).StatusCode);
        Assert.Empty(_links.Enqueued);
    }

    [Fact]
    public void Parser_reads_type_project_type_and_columns()
    {
        var evt = ReonicWebhookParser.Parse(Encoding.UTF8.GetBytes(Body()), null);

        Assert.Equal(new ReonicWebhookEvent(ReonicWebhookParser.KanbanColumnChanged, "proj-1", null, "residential", Column, "offer"), evt);
    }
}

/// <summary>Startprüfungen und Instanz-Konfiguration für Feature C.</summary>
public class OrderFlowConfigTests
{
    [Fact]
    public void Order_received_stage_without_from_stages_is_a_start_error()
    {
        var o = HubSpotRig.DefaultOptions();
        o.OrderReceivedDealStage = "stage-auftrag";

        Assert.Contains(HubSpotOptionsValidator.Errors(o), e => e.Contains("OrderReceivedFromStages"));

        o.OrderReceivedFromStages = ["stage-angebot"];
        Assert.Empty(HubSpotOptionsValidator.Errors(o));
    }

    [Fact]
    public void From_stages_without_target_is_a_start_error()
    {
        var o = HubSpotRig.DefaultOptions();
        o.OrderReceivedFromStages = ["stage-angebot"];

        Assert.Contains(HubSpotOptionsValidator.Errors(o), e => e.Contains("OrderReceivedDealStage"));
    }

    [Fact]
    public void Target_stage_that_triggers_a_rule_on_dealstage_is_an_echo_error()
    {
        var o = HubSpotRig.DefaultOptions();
        o.OrderReceivedDealStage = "stage-start";
        o.OrderReceivedFromStages = ["stage-angebot"];

        Assert.Contains(HubSpotOptionsValidator.Errors(o), e => e.Contains("Echo-Regel") && e.Contains("stage-start"));

        // Ist das Arbeitsobjekt nicht der Deal, betreffen die Trigger-Regeln nicht die Deal-Stage.
        o.ObjectTypeId = "0-970";
        Assert.DoesNotContain(HubSpotOptionsValidator.Errors(o), e => e.Contains("Echo-Regel") && e.Contains("OrderReceived"));
    }

    [Theory]
    [InlineData("board-1", "")]
    [InlineData("", "col-1")]
    public void Kanban_column_needs_board_and_column_or_neither(string board, string column)
    {
        var services = new ServiceCollection();
        services.AddReonic(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Reonic:ApiKey"] = "rnc_v3_test",
            ["Reonic:ChecklistTemplateId"] = "tpl-beratung",
            ["Reonic:AuftragErhalten:BoardId"] = board,
            ["Reonic:AuftragErhalten:ColumnId"] = column,
        }).Build());
        using var provider = services.BuildServiceProvider();

        var ex = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<ReonicOptions>>().Value);
        Assert.Contains("AuftragErhalten", ex.Message);
    }

    [Fact]
    public void Offer_web_url_template_must_be_https()
    {
        var services = new ServiceCollection();
        services.AddReonic(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Reonic:ApiKey"] = "rnc_v3_test",
            ["Reonic:ChecklistTemplateId"] = "tpl-beratung",
            ["Reonic:OfferWebUrlTemplate"] = "http://angebot.example/{projectId}",
        }).Build());
        using var provider = services.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<ReonicOptions>>().Value);
    }

    private static Action ReonicOptionsWith(Dictionary<string, string?> values)
    {
        values["Reonic:ApiKey"] = "rnc_v3_test";
        values["Reonic:ChecklistTemplateId"] = "tpl-beratung";
        var services = new ServiceCollection();
        services.AddReonic(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
        return () =>
        {
            using var provider = services.BuildServiceProvider();
            _ = provider.GetRequiredService<IOptions<ReonicOptions>>().Value;
        };
    }

    [Fact]
    public void Target_board_stage_must_be_a_known_stage_and_defaults_to_installation()
    {
        var column = new Dictionary<string, string?> { ["Reonic:AuftragErhalten:BoardId"] = "board-1", ["Reonic:AuftragErhalten:ColumnId"] = "col-1" };
        ReonicOptionsWith(new(column))();
        Assert.Equal("installation", new ReonicOptions().AuftragErhalten.Stage);

        var ex = Assert.Throws<OptionsValidationException>(ReonicOptionsWith(new(column) { ["Reonic:AuftragErhalten:Stage"] = "montage" }));
        Assert.Contains("AuftragErhalten:Stage", ex.Message);
        ReonicOptionsWith(new(column) { ["Reonic:AuftragErhalten:Stage"] = "offer" })();
    }

    [Fact]
    public void Detailplanung_column_equal_to_the_order_received_column_is_a_start_error()
    {
        var ex = Assert.Throws<OptionsValidationException>(ReonicOptionsWith(new()
        {
            ["Reonic:AuftragErhalten:BoardId"] = "board-1",
            ["Reonic:AuftragErhalten:ColumnId"] = "col-1",
            ["Reonic:DetailplanungFertigColumnId"] = " COL-1 ",
        }));
        Assert.Contains("DetailplanungFertigColumnId", ex.Message);

        ReonicOptionsWith(new()
        {
            ["Reonic:AuftragErhalten:BoardId"] = "board-1",
            ["Reonic:AuftragErhalten:ColumnId"] = "col-1",
            ["Reonic:DetailplanungFertigColumnId"] = "col-2",
        })();
    }

    [Theory]
    [InlineData("ReonicProjectId")]
    [InlineData("ReonicAngebotExtern")]
    [InlineData("ReonicAngebotIntern")]
    public void Trigger_rule_on_a_property_the_order_flow_writes_is_an_echo_error_only_when_the_object_is_the_deal(string key)
    {
        var o = HubSpotRig.DefaultOptions();
        var property = HubSpotRig.PropertyName(key);
        o.TriggerRules.Add(new() { Kind = ProcessTriggerKind.Start, PropertyName = property, Values = ["irgendwas"] });

        Assert.Contains(HubSpotOptionsValidator.Errors(o), e => e.Contains("Echo-Schleife") && e.Contains(property));

        o.ObjectTypeId = "0-970";
        Assert.DoesNotContain(HubSpotOptionsValidator.Errors(o), e => e.Contains("Echo-Schleife") && e.Contains(property));
    }

    [Fact]
    public void Defaults_switch_everything_on_but_reonic_writes_off()
    {
        var reonic = new ReonicOptions();
        var transfer = new OrderTransferOptions();

        Assert.False(reonic.WriteEnabled);
        Assert.False(reonic.AuftragErhalten.IsConfigured);
        Assert.True(transfer.LineItems);
        Assert.True(transfer.SignedPdf);
    }

    [Fact]
    public void Reinsolar_instance_turns_line_items_and_pdf_off_and_leaves_the_new_keys_empty()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "config", "instances", "reinsolar", "instance.json")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(dir.FullName, "config", "instances", "reinsolar", "instance.json"), optional: false).Build();

        var transfer = configuration.GetSection(OrderTransferOptions.SectionName).Get<OrderTransferOptions>()!;
        var reonic = configuration.GetSection(ReonicOptions.SectionName).Get<ReonicOptions>()!;
        var hubSpot = configuration.GetSection(HubSpotOptions.SectionName).Get<HubSpotOptions>()!;

        Assert.False(transfer.LineItems);
        Assert.False(transfer.SignedPdf);
        Assert.False(reonic.WriteEnabled);
        Assert.Equal("", reonic.DetailplanungFertigColumnId);
        Assert.Equal("", reonic.OfferWebUrlTemplate);
        Assert.True(reonic.AuftragErhalten.IsConsistent);
        Assert.False(reonic.AuftragErhalten.IsConfigured);
        Assert.Equal("", hubSpot.OrderReceivedDealStage);
        Assert.Empty(hubSpot.OrderReceivedFromStages);
        Assert.Null(hubSpot.PropertyName(HubSpotPropertyKeys.ReonicAngebotExtern));
        Assert.Null(hubSpot.PropertyName(HubSpotPropertyKeys.ReonicAngebotIntern));
        Assert.Empty(HubSpotOptionsValidator.Errors(hubSpot));
        Assert.Equal(ProcessTriggerKind.Start, hubSpot.TriggerRules[0].Kind);
    }
}
