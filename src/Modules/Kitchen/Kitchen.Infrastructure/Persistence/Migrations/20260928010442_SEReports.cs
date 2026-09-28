using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class SEReports : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "EstimatedFullCost",
            schema: "kit",
            table: "ProductionOrders",
            type: "numeric(18,4)",
            precision: 18,
            scale: 4,
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "EstimatedUnvaluedValue",
            schema: "kit",
            table: "ProductionOrders",
            type: "numeric(18,4)",
            precision: 18,
            scale: 4,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "SeasonReportSnapshots",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                Section = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                SupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                PayloadJson = table.Column<string>(type: "jsonb", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SeasonReportSnapshots", x => x.Id);
                table.ForeignKey(
                    name: "FK_SeasonReportSnapshots_Seasons_SeasonId",
                    column: x => x.SeasonId,
                    principalSchema: "kit",
                    principalTable: "Seasons",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SeasonReportSnapshots_SeasonId_Section_SupplierId",
            schema: "kit",
            table: "SeasonReportSnapshots",
            columns: new[] { "SeasonId", "Section", "SupplierId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SeasonReportSnapshots",
            schema: "kit");

        migrationBuilder.DropColumn(
            name: "EstimatedFullCost",
            schema: "kit",
            table: "ProductionOrders");

        migrationBuilder.DropColumn(
            name: "EstimatedUnvaluedValue",
            schema: "kit",
            table: "ProductionOrders");
    }
}
