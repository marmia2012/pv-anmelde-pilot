using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PvAutopilot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DatasheetValues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "product_datasheet_values",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Hersteller = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Modell = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Produktart = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    DatasheetHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Values = table.Column<string>(type: "jsonb", nullable: false),
                    Origin = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    AiModel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_product_datasheet_values", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_product_datasheet_values_Hersteller_Modell_DatasheetHash",
                table: "product_datasheet_values",
                columns: new[] { "Hersteller", "Modell", "DatasheetHash" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "product_datasheet_values");
        }
    }
}
