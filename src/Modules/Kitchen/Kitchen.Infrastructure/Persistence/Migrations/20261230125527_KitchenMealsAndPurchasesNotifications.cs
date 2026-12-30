using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261230125527_KitchenMealsAndPurchasesNotifications : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "DraftOrderDays",
            schema: "kit",
            table: "ProductionSettings",
            type: "integer",
            nullable: false,
            defaultValue: 3);

        migrationBuilder.AddColumn<int>(
            name: "MealsExpiringHours",
            schema: "kit",
            table: "ProductionSettings",
            type: "integer",
            nullable: false,
            defaultValue: 24);

        migrationBuilder.AddColumn<DateTime>(
            name: "PurchaseCutShortAtUtc",
            schema: "kit",
            table: "ProductionLines",
            type: "timestamp with time zone",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "DraftOrderDays",
            schema: "kit",
            table: "ProductionSettings");

        migrationBuilder.DropColumn(
            name: "MealsExpiringHours",
            schema: "kit",
            table: "ProductionSettings");

        migrationBuilder.DropColumn(
            name: "PurchaseCutShortAtUtc",
            schema: "kit",
            table: "ProductionLines");
    }
}
