using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <summary>
/// FIX-5 (<c>KITCHEN-MEAL-COST-PLAN.md</c> §5): the batch money override on <c>ProductionOrders</c> (4 columns, CHECK ≥ 0),
/// then the costing module's 6 tables dropped - child tables first - and the donation-quote number sequence. The owner
/// chose to drop the data (a pre-FIX-5 dump and a CSV of each table are taken first, V11). Not reversible: <c>Down()</c>
/// throws - restore the pre-FIX-5 backup.
/// </summary>
public partial class FIX5MealCost : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "BatchMoneyOverride",
            schema: "kit",
            table: "ProductionOrders",
            type: "numeric(18,2)",
            precision: 18,
            scale: 2,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "BatchMoneyOverrideNote",
            schema: "kit",
            table: "ProductionOrders",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "BatchMoneyOverriddenBy",
            schema: "kit",
            table: "ProductionOrders",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "BatchMoneyOverriddenAtUtc",
            schema: "kit",
            table: "ProductionOrders",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_ProductionOrders_BatchMoneyOverride",
            schema: "kit",
            table: "ProductionOrders",
            sql: "\"BatchMoneyOverride\" IS NULL OR \"BatchMoneyOverride\" >= 0");

        // Children first: quote lines before quotes; every other costing table has no child.
        migrationBuilder.DropTable(name: "DonationQuoteLines", schema: "kit");
        migrationBuilder.DropTable(name: "DonationQuotes", schema: "kit");
        migrationBuilder.DropTable(name: "ProductionOrderExtras", schema: "kit");
        migrationBuilder.DropTable(name: "MealStandardCosts", schema: "kit");
        migrationBuilder.DropTable(name: "MealCostExtras", schema: "kit");
        migrationBuilder.DropTable(name: "IngredientPrices", schema: "kit");

        // MCQuotes created the quote numbers' sequence by raw SQL (the model never knew it).
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS kit.dq_number_seq;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("restore the pre-FIX-5 backup");
}
