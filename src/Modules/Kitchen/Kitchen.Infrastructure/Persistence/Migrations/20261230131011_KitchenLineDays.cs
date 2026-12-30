using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261230131011_KitchenLineDays : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "LineFinishDays",
            schema: "kit",
            table: "ProductionSettings",
            type: "integer",
            nullable: false,
            defaultValue: 1);

        migrationBuilder.AddColumn<int>(
            name: "LineShortDays",
            schema: "kit",
            table: "ProductionSettings",
            type: "integer",
            nullable: false,
            defaultValue: 3);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "LineFinishDays",
            schema: "kit",
            table: "ProductionSettings");

        migrationBuilder.DropColumn(
            name: "LineShortDays",
            schema: "kit",
            table: "ProductionSettings");
    }
}
