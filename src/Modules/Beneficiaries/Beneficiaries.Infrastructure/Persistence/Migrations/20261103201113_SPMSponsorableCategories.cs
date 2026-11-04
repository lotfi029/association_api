using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beneficiaries.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class SPMSponsorableCategories : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsSponsorable",
            schema: "ben",
            table: "NeedCategories",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddCheckConstraint(
            name: "CK_NeedCategories_Sponsorable",
            schema: "ben",
            table: "NeedCategories",
            sql: "\"Level\" = 1 OR NOT \"IsSponsorable\"");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_NeedCategories_Sponsorable",
            schema: "ben",
            table: "NeedCategories");

        migrationBuilder.DropColumn(
            name: "IsSponsorable",
            schema: "ben",
            table: "NeedCategories");
    }
}
