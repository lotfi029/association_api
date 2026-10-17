using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beneficiaries.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class RemoveEnglishNames : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "NameEn",
            schema: "ben",
            table: "SocialStatuses");

        migrationBuilder.DropColumn(
            name: "NameEn",
            schema: "ben",
            table: "CaseTypes");

        migrationBuilder.DropColumn(
            name: "FullNameEn",
            schema: "ben",
            table: "Beneficiaries");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "NameEn",
            schema: "ben",
            table: "SocialStatuses",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NameEn",
            schema: "ben",
            table: "CaseTypes",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FullNameEn",
            schema: "ben",
            table: "Beneficiaries",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);
    }
}
