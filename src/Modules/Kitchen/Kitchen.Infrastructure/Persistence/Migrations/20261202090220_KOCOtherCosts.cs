using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KOCOtherCosts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ProductionRequestOtherCosts",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                LineId = table.Column<Guid>(type: "uuid", nullable: true),
                NameAr = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                UnitAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                Total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ExpenseId = table.Column<Guid>(type: "uuid", nullable: false),
                ByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                RemovedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                RemovedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionRequestOtherCosts", x => x.Id);
                table.CheckConstraint("CK_ProductionRequestOtherCosts_Amounts", "\"UnitAmount\" > 0 AND \"Quantity\" > 0 AND \"Total\" > 0");
                table.ForeignKey(
                    name: "FK_ProductionRequestOtherCosts_ProductionLines_LineId",
                    column: x => x.LineId,
                    principalSchema: "kit",
                    principalTable: "ProductionLines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductionRequestOtherCosts_ProductionRequests_RequestId",
                    column: x => x.RequestId,
                    principalSchema: "kit",
                    principalTable: "ProductionRequests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ProductionRequestOtherCosts_ExpenseId",
            schema: "kit",
            table: "ProductionRequestOtherCosts",
            column: "ExpenseId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProductionRequestOtherCosts_LineId",
            schema: "kit",
            table: "ProductionRequestOtherCosts",
            column: "LineId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionRequestOtherCosts_RequestId",
            schema: "kit",
            table: "ProductionRequestOtherCosts",
            column: "RequestId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable(
            name: "ProductionRequestOtherCosts",
            schema: "kit");
}
