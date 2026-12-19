using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PvAutopilot.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// MaStR läuft vor dem E.8 (Plan 2026-12-19): Der Zustand <c>InbetriebnahmeReady</c> entfällt, an seine Stelle tritt
    /// <c>MastrReady</c> (Inbetriebnahmedatum erreicht). Reine Datenmigration: Alte Werte in Zustand, Blockade-Herkunft und
    /// Verlauf würden sonst beim Laden eines Vorgangs nicht mehr in <c>ProcessState</c> passen.
    /// </summary>
    public partial class MastrBeforeInbetriebnahme : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) =>
            Rename(migrationBuilder, "InbetriebnahmeReady", "MastrReady");

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            // Näherung: Nach dem Rückbau gilt wieder die alte Reihenfolge, „Datum erreicht“ hieß dort InbetriebnahmeReady.
            Rename(migrationBuilder, "MastrReady", "InbetriebnahmeReady");

        private static void Rename(MigrationBuilder migrationBuilder, string oldName, string newName)
        {
            migrationBuilder.Sql($"""UPDATE processes SET "State" = '{newName}' WHERE "State" = '{oldName}';""");
            migrationBuilder.Sql($"""UPDATE processes SET "BlockedFrom" = '{newName}' WHERE "BlockedFrom" = '{oldName}';""");
            migrationBuilder.Sql($"""UPDATE process_transitions SET "From" = '{newName}' WHERE "From" = '{oldName}';""");
            migrationBuilder.Sql($"""UPDATE process_transitions SET "To" = '{newName}' WHERE "To" = '{oldName}';""");
        }
    }
}
