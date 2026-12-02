using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KDKitchenDepartment : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ProductionRequestCostSheets",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                Json = table.Column<string>(type: "jsonb", nullable: false),
                FrozenAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionRequestCostSheets", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProductionRequestCostSheets_ProductionRequests_RequestId",
                    column: x => x.RequestId,
                    principalSchema: "kit",
                    principalTable: "ProductionRequests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProductionRequestPriceOverrides",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                Price = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionRequestPriceOverrides", x => x.Id);
                table.CheckConstraint("CK_ProductionRequestPriceOverrides_Price", "\"Price\" > 0");
                table.ForeignKey(
                    name: "FK_ProductionRequestPriceOverrides_ProductionRequests_RequestId",
                    column: x => x.RequestId,
                    principalSchema: "kit",
                    principalTable: "ProductionRequests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ProductionRequestCostSheets_RequestId",
            schema: "kit",
            table: "ProductionRequestCostSheets",
            column: "RequestId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProductionRequestPriceOverrides_RequestId_ItemId",
            schema: "kit",
            table: "ProductionRequestPriceOverrides",
            columns: new[] { "RequestId", "ItemId" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ProductionRequestCostSheets",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionRequestPriceOverrides",
            schema: "kit");
    }
}
