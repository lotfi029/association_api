using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class RemoveEnglishNames : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "NameEn",
            schema: "kit",
            table: "Meals");

        migrationBuilder.DropColumn(
            name: "NameEn",
            schema: "kit",
            table: "Kitchens");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "NameEn",
            schema: "kit",
            table: "Meals",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NameEn",
            schema: "kit",
            table: "Kitchens",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);
    }
}
