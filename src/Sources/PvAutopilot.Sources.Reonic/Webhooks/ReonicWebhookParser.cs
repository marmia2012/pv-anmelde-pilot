using System.Text.Json;

namespace PvAutopilot.Sources.Reonic.Webhooks;

/// <summary>
/// Ein Reonic-Webhook-Ereignis, nur die IDs (der Body selbst wird nie geloggt). <see cref="ProjectType"/>,
/// <see cref="NewKanbanColumnId"/> und <see cref="NewStage"/> nur bei <c>project_kanbanColumnChanged</c>.
/// </summary>
public sealed record ReonicWebhookEvent(
    string? Type,
    string? ProjectId,
    string? SignatureRequestId,
    string? ProjectType = null,
    string? NewKanbanColumnId = null,
    string? NewStage = null);

/// <summary>
/// Liest den Webhook-Body <c>{ version, type, occurredAt, triggeredById, data: { projectId, signatureRequestId, … } }</c>.
/// Fehlt <c>type</c> im Body, gilt der Header <c>X-Reonic-Event</c>.
/// </summary>
public static class ReonicWebhookParser
{
    public const string OfferSigned = "residentialOffer_signed";
    public const string SignatureWithdrawn = "residentialOffer_signatureWithdrawn";

    /// <summary>Kanban-Spalte eines Projekts geändert: <c>data { projectId, projectType, previousStage, newStage, previousKanbanColumnId, newKanbanColumnId }</c>.</summary>
    public const string KanbanColumnChanged = "project_kanbanColumnChanged";

    /// <summary><c>projectType</c> der Wohnprojekte (sonst <c>commercial</c>).</summary>
    public const string ResidentialProjectType = "residential";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <exception cref="JsonException">Body ist kein gültiges JSON-Objekt.</exception>
    public static ReonicWebhookEvent Parse(byte[] body, string? headerType)
    {
        var payload = JsonSerializer.Deserialize<Payload>(body, Json)
            ?? throw new JsonException("Reonic-Webhook: leerer Body.");
        var type = string.IsNullOrWhiteSpace(payload.Type) ? headerType : payload.Type;
        var data = payload.Data;
        return new ReonicWebhookEvent(Clean(type), Clean(data?.ProjectId), Clean(data?.SignatureRequestId),
            Clean(data?.ProjectType), Clean(data?.NewKanbanColumnId), Clean(data?.NewStage));
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed record Payload(string? Type, PayloadData? Data);

    private sealed record PayloadData(
        string? ProjectId,
        string? SignatureRequestId,
        string? ProjectType = null,
        string? NewKanbanColumnId = null,
        string? NewStage = null);
}
