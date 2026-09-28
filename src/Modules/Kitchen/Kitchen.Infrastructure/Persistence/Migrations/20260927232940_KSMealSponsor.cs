using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KSMealSponsor : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "SponsorSupplierId",
            schema: "kit",
            table: "ProductionOrders",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SponsorSupplierId",
            schema: "kit",
            table: "Meals",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SponsorSupplierId",
            schema: "kit",
            table: "MealBatches",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProductionOrders_SponsorSupplierId",
            schema: "kit",
            table: "ProductionOrders",
            column: "SponsorSupplierId");

        migrationBuilder.CreateIndex(
            name: "IX_Meals_SponsorSupplierId",
            schema: "kit",
            table: "Meals",
            column: "SponsorSupplierId");

        migrationBuilder.CreateIndex(
            name: "IX_MealBatches_SponsorSupplierId",
            schema: "kit",
            table: "MealBatches",
            column: "SponsorSupplierId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_ProductionOrders_SponsorSupplierId",
            schema: "kit",
            table: "ProductionOrders");

        migrationBuilder.DropIndex(
            name: "IX_Meals_SponsorSupplierId",
            schema: "kit",
            table: "Meals");

        migrationBuilder.DropIndex(
            name: "IX_MealBatches_SponsorSupplierId",
            schema: "kit",
            table: "MealBatches");

        migrationBuilder.DropColumn(
            name: "SponsorSupplierId",
            schema: "kit",
            table: "ProductionOrders");

        migrationBuilder.DropColumn(
            name: "SponsorSupplierId",
            schema: "kit",
            table: "Meals");

        migrationBuilder.DropColumn(
            name: "SponsorSupplierId",
            schema: "kit",
            table: "MealBatches");
    }
}
