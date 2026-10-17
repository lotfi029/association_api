using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class RemoveEnglishNames : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "NameEn",
            schema: "inv",
            table: "Warehouses");

        migrationBuilder.DropColumn(
            name: "NameEn",
            schema: "inv",
            table: "UnitsOfMeasure");

        migrationBuilder.DropColumn(
            name: "NameEn",
            schema: "inv",
            table: "Products");

        migrationBuilder.DropColumn(
            name: "NameEn",
            schema: "inv",
            table: "ProductCategories");

        migrationBuilder.DropColumn(
            name: "NameEn",
            schema: "inv",
            table: "ContributionKinds");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "NameEn",
            schema: "inv",
            table: "Warehouses",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NameEn",
            schema: "inv",
            table: "UnitsOfMeasure",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NameEn",
            schema: "inv",
            table: "Products",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NameEn",
            schema: "inv",
            table: "ProductCategories",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NameEn",
            schema: "inv",
            table: "ContributionKinds",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);
    }
}
