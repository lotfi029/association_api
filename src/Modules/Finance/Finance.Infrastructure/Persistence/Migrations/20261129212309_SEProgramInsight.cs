using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class SEProgramInsight : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_ProgramEvents_Kind",
            schema: "fin",
            table: "ProgramEvents");

        migrationBuilder.CreateTable(
            name: "ProgramGoodsContributions",
            schema: "fin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                SponsorSupplierId = table.Column<Guid>(type: "uuid", nullable: false),
                ProgramItemId = table.Column<Guid>(type: "uuid", nullable: false),
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                UnitValue = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                Value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                ReceivedOn = table.Column<DateOnly>(type: "date", nullable: false),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                RecordedBy = table.Column<Guid>(type: "uuid", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProgramGoodsContributions", x => x.Id);
                table.CheckConstraint("CK_ProgramGoodsContributions_Amounts", "\"Quantity\" > 0 AND \"UnitValue\" > 0 AND \"Value\" >= 0");
                table.ForeignKey(
                    name: "FK_ProgramGoodsContributions_ProgramItems_ProgramItemId",
                    column: x => x.ProgramItemId,
                    principalSchema: "fin",
                    principalTable: "ProgramItems",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProgramGoodsContributions_Programs_ProgramId",
                    column: x => x.ProgramId,
                    principalSchema: "fin",
                    principalTable: "Programs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_ProgramEvents_Kind",
            schema: "fin",
            table: "ProgramEvents",
            sql: "\"Kind\" BETWEEN 1 AND 31");

        migrationBuilder.CreateIndex(
            name: "IX_ProgramGoodsContributions_ProgramId_SponsorSupplierId",
            schema: "fin",
            table: "ProgramGoodsContributions",
            columns: new[] { "ProgramId", "SponsorSupplierId" });

        migrationBuilder.CreateIndex(
            name: "IX_ProgramGoodsContributions_ProgramItemId",
            schema: "fin",
            table: "ProgramGoodsContributions",
            column: "ProgramItemId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ProgramGoodsContributions",
            schema: "fin");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ProgramEvents_Kind",
            schema: "fin",
            table: "ProgramEvents");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ProgramEvents_Kind",
            schema: "fin",
            table: "ProgramEvents",
            sql: "\"Kind\" BETWEEN 1 AND 30");
    }
}
