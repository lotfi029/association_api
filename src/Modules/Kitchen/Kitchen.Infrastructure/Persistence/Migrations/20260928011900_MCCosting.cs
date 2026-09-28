using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class MCCosting : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "IngredientPrices",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: true),
                UnitPrice = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IngredientPrices", x => x.Id);
                table.CheckConstraint("CK_IngredientPrices_UnitPrice", "\"UnitPrice\" >= 0");
            });

        migrationBuilder.CreateTable(
            name: "MealCostExtras",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                MealId = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                Basis = table.Column<byte>(type: "smallint", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MealCostExtras", x => x.Id);
                table.CheckConstraint("CK_MealCostExtras_Amount", "\"Amount\" >= 0");
                table.ForeignKey(
                    name: "FK_MealCostExtras_Meals_MealId",
                    column: x => x.MealId,
                    principalSchema: "kit",
                    principalTable: "Meals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "MealStandardCosts",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                MealId = table.Column<Guid>(type: "uuid", nullable: false),
                AsOfDate = table.Column<DateOnly>(type: "date", nullable: false),
                PerMealCost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                BatchCost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                UnpricedCount = table.Column<int>(type: "integer", nullable: false),
                LinesJson = table.Column<string>(type: "jsonb", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MealStandardCosts", x => x.Id);
                table.ForeignKey(
                    name: "FK_MealStandardCosts_Meals_MealId",
                    column: x => x.MealId,
                    principalSchema: "kit",
                    principalTable: "Meals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProductionOrderExtras",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionOrderExtras", x => x.Id);
                table.CheckConstraint("CK_ProductionOrderExtras_Amount", "\"Amount\" >= 0");
                table.ForeignKey(
                    name: "FK_ProductionOrderExtras_ProductionOrders_OrderId",
                    column: x => x.OrderId,
                    principalSchema: "kit",
                    principalTable: "ProductionOrders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_IngredientPrices_ProductId_EffectiveFrom",
            schema: "kit",
            table: "IngredientPrices",
            columns: new[] { "ProductId", "EffectiveFrom" });

        migrationBuilder.CreateIndex(
            name: "IX_MealCostExtras_MealId",
            schema: "kit",
            table: "MealCostExtras",
            column: "MealId");

        migrationBuilder.CreateIndex(
            name: "IX_MealStandardCosts_MealId_AsOfDate_CreatedAtUtc",
            schema: "kit",
            table: "MealStandardCosts",
            columns: new[] { "MealId", "AsOfDate", "CreatedAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_ProductionOrderExtras_OrderId",
            schema: "kit",
            table: "ProductionOrderExtras",
            column: "OrderId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "IngredientPrices",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "MealCostExtras",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "MealStandardCosts",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionOrderExtras",
            schema: "kit");
    }
}
