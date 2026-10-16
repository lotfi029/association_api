using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class RemoveEnglishNames : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "NameEn",
            schema: "fin",
            table: "TransactionCategories");

        migrationBuilder.DropColumn(
            name: "NameEn",
            schema: "fin",
            table: "Funds");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "NameEn",
            schema: "fin",
            table: "TransactionCategories",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NameEn",
            schema: "fin",
            table: "Funds",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);
    }
}
