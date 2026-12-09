using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PvAutopilot.Core.Orders;
using PvAutopilot.Sources.Reonic.Api;

namespace PvAutopilot.Sources.Reonic;

/// <summary>
/// Verschiebt ein Reonic-Projekt nach der Unterschrift in die Spalte <see cref="ReonicOptions.AuftragErhalten"/>
/// (docs/konzept/reonic-hubspot-auftrag.md, „Auftrag erhalten“). Nie zurück:
/// <list type="bullet">
/// <item>steht das Projekt schon in der Zielspalte → nichts</item>
/// <item>Phase <c>installation</c> (mit anderer Spalte) oder <c>finished</c> → nichts</item>
/// <item>sonst <c>POST /residentialProjects/{id}/update</c> mit <c>kanbanPlacements</c>, nur mit <see cref="ReonicOptions.WriteEnabled"/></item>
/// </list>
/// Platzierungen auf anderen Boards bleiben erhalten (Replace-Semantik: sie werden mitgeschickt). Der Zustand wird vor jedem
/// Schreiben gelesen; damit sind Wiederholungen und doppelte Webhooks idempotent. Logs nur mit Projekt-, Board- und Spalten-ID.
/// </summary>
public sealed class ReonicProjectBoard(
    ReonicApiClient api,
    IOptions<ReonicOptions> options,
    ILogger<ReonicProjectBoard> logger) : IPlanningProjectBoard
{
    public async Task<PlanningMoveResult> MoveToOrderReceivedAsync(string planningProjectId, CancellationToken ct)
    {
        var o = options.Value;
        var target = o.AuftragErhalten;
        if (!target.IsConfigured)
        {
            logger.LogDebug("Reonic-Projekt {ReonicProjectId}: Reonic:AuftragErhalten nicht konfiguriert, keine Verschiebung", planningProjectId);
            return new(PlanningMoveOutcome.NotConfigured);
        }
        var boardId = target.BoardId.Trim();
        var columnId = target.ColumnId.Trim();

        var project = await api.GetProjectAsync(planningProjectId, ct);
        if (project is null)
        {
            logger.LogWarning("Reonic-Projekt {ReonicProjectId} nicht gefunden, keine Verschiebung", planningProjectId);
            return new(PlanningMoveOutcome.ProjectNotFound);
        }

        var placements = project.KanbanPlacements ?? [];
        if (placements.Any(p => Same(p.BoardId, boardId) && Same(p.ColumnId, columnId)))
        {
            logger.LogInformation("Reonic-Projekt {ReonicProjectId} steht schon in Spalte {ColumnId}, keine Verschiebung", planningProjectId, columnId);
            return new(PlanningMoveOutcome.AlreadyThere);
        }

        if (Same(project.Stage, ReonicProject.StageInstallation) || Same(project.Stage, ReonicProject.StageFinished))
        {
            logger.LogInformation("Reonic-Projekt {ReonicProjectId} ist schon in Phase {Stage}, keine Verschiebung zurück", planningProjectId, project.Stage);
            return new(PlanningMoveOutcome.LaterStage);
        }

        // Replace-Semantik: andere Boards behalten ihre Platzierung, auf dem Ziel-Board gilt nur noch die Zielspalte.
        List<ReonicKanbanPlacement> updated =
            [.. placements.Where(p => !Same(p.BoardId, boardId)), new ReonicKanbanPlacement(boardId, columnId)];

        if (!o.WriteEnabled)
        {
            logger.LogInformation("Reonic-Projekt {ReonicProjectId} (Phase {Stage}) würde nach Spalte {ColumnId} verschoben (Reonic:WriteEnabled=false)",
                planningProjectId, project.Stage, columnId);
            return new(PlanningMoveOutcome.WriteDisabled);
        }

        var rejected = await api.UpdateKanbanPlacementsAsync(project.Id, updated, ct);
        if (rejected is { } status)
        {
            logger.LogError("Reonic-Projekt {ReonicProjectId}: Verschieben nach Board {BoardId}, Spalte {ColumnId} abgelehnt, HTTP {StatusCode}",
                planningProjectId, boardId, columnId, status);
            return new(PlanningMoveOutcome.Rejected, status);
        }

        logger.LogInformation("Reonic-Projekt {ReonicProjectId} von Phase {Stage} nach Board {BoardId}, Spalte {ColumnId} verschoben",
            planningProjectId, project.Stage, boardId, columnId);
        return new(PlanningMoveOutcome.Moved);
    }

    private static bool Same(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
