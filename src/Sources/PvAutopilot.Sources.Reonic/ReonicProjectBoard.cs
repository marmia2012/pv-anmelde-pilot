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
/// <item>Phase <c>installation</c> (mit anderer Spalte) oder <c>finished</c>, eine Phase nach der des Ziel-Boards
/// (<see cref="ReonicKanbanColumn.Stage"/>) oder eine unbekannte Phase → nichts</item>
/// <item>sonst <c>POST /residentialProjects/{id}/update</c> mit <c>kanbanPlacements = [Ziel]</c>, nur mit <see cref="ReonicOptions.WriteEnabled"/></item>
/// </list>
/// <para>
/// Reonic-Semantik von <c>kanbanPlacements</c>: die Liste ersetzt alle Platzierungen, alle Einträge müssen in derselben Phase
/// liegen, nur Installationsprojekte dürfen auf mehreren Boards stehen, und eine Platzierung in einer anderen Phase verschiebt das
/// Projekt in diese Phase. Deshalb wird genau die Zielplatzierung geschickt: steht das Projekt in einer früheren Phase (bei der
/// Unterschrift <c>offer</c>), gehören seine Platzierungen zu dieser Phase und dürfen nicht mit; steht es in derselben Phase,
/// darf es dort (außer in <c>installation</c>, die übersprungen wird) nur auf einem Board stehen. Platzierungen derselben Phase auf
/// anderen Boards mitzuschicken, kommt damit nicht vor.
/// </para>
/// Der Zustand wird vor jedem Schreiben ohne Reonic-Cache gelesen; damit sind Wiederholungen und doppelte Webhooks idempotent.
/// Logs nur mit Projekt-, Board- und Spalten-ID.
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
        var targetStage = target.Stage.Trim();

        // Vor dem Schreiben immer frisch lesen, auch wenn Reonic:BypassCache aus ist: ein bis zu 1 h alter Stand könnte zurückschieben.
        var project = await api.GetProjectAsync(planningProjectId, ct, fresh: true);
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

        var projectRank = ReonicProject.StageRank(project.Stage);
        if (projectRank < 0
            || projectRank >= ReonicProject.StageRank(ReonicProject.StageInstallation)
            || projectRank > ReonicProject.StageRank(targetStage))
        {
            logger.LogInformation("Reonic-Projekt {ReonicProjectId} ist in Phase {Stage} (Ziel-Board in Phase {TargetStage}), keine Verschiebung zurück",
                planningProjectId, project.Stage, targetStage);
            return new(PlanningMoveOutcome.LaterStage);
        }

        // Nur die Zielplatzierung: ersetzt alle bisherigen und verschiebt das Projekt bei anderer Phase in die Phase des Ziel-Boards.
        List<ReonicKanbanPlacement> updated = [new ReonicKanbanPlacement(boardId, columnId)];

        if (!o.WriteEnabled)
        {
            logger.LogInformation("Reonic-Projekt {ReonicProjectId} (Phase {Stage}) würde nach Board {BoardId}, Spalte {ColumnId} (Phase {TargetStage}) "
                + "verschoben (Reonic:WriteEnabled=false)", planningProjectId, project.Stage, boardId, columnId, targetStage);
            return new(PlanningMoveOutcome.WriteDisabled);
        }

        var rejected = await api.UpdateKanbanPlacementsAsync(project.Id, updated, ct);
        if (rejected is { } status)
        {
            logger.LogError("Reonic-Projekt {ReonicProjectId}: Verschieben nach Board {BoardId}, Spalte {ColumnId} abgelehnt, HTTP {StatusCode}",
                planningProjectId, boardId, columnId, status);
            return new(PlanningMoveOutcome.Rejected, status);
        }

        logger.LogInformation("Reonic-Projekt {ReonicProjectId} von Phase {Stage} nach Board {BoardId}, Spalte {ColumnId} (Phase {TargetStage}) verschoben",
            planningProjectId, project.Stage, boardId, columnId, targetStage);
        return new(PlanningMoveOutcome.Moved);
    }

    private static bool Same(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
