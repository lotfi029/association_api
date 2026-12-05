using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class PNKMealsToWarehouse : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_MealBatches_Qty",
            schema: "kit",
            table: "MealBatches");

        migrationBuilder.AddColumn<Guid>(
            name: "StockItemId",
            schema: "kit",
            table: "Meals",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "ProductionLineId",
            schema: "kit",
            table: "MealDistributionLines",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "InWarehouseQty",
            schema: "kit",
            table: "MealBatches",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddCheckConstraint(
            name: "CK_MealBatches_Qty",
            schema: "kit",
            table: "MealBatches",
            sql: "\"ProducedQty\" > 0 AND \"RemainingQty\" >= 0 AND \"InWarehouseQty\" >= 0 AND \"RemainingQty\" + \"InWarehouseQty\" <= \"ProducedQty\"");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Servings in a warehouse or a meal already valued as stock would be lost: refuse (restore the pre-PNK dump instead).
        migrationBuilder.Sql("""
            DO $guard$
            BEGIN
                IF EXISTS (SELECT 1 FROM kit."MealBatches" WHERE "InWarehouseQty" > 0)
                   OR EXISTS (SELECT 1 FROM kit."MealDistributionLines" WHERE "ProductionLineId" IS NOT NULL) THEN
                    RAISE EXCEPTION 'PNKMealsToWarehouse.Down: meals in warehouses or distribution lines by production line exist - restore the dump instead.';
                END IF;
            END
            $guard$;
            """);

        migrationBuilder.DropCheckConstraint(
            name: "CK_MealBatches_Qty",
            schema: "kit",
            table: "MealBatches");

        migrationBuilder.DropColumn(
            name: "StockItemId",
            schema: "kit",
            table: "Meals");

        migrationBuilder.DropColumn(
            name: "ProductionLineId",
            schema: "kit",
            table: "MealDistributionLines");

        migrationBuilder.DropColumn(
            name: "InWarehouseQty",
            schema: "kit",
            table: "MealBatches");

        migrationBuilder.AddCheckConstraint(
            name: "CK_MealBatches_Qty",
            schema: "kit",
            table: "MealBatches",
            sql: "\"ProducedQty\" > 0 AND \"RemainingQty\" >= 0 AND \"RemainingQty\" <= \"ProducedQty\"");
    }
}
