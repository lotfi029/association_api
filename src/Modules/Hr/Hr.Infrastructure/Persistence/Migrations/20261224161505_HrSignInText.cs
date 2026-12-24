using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hr.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261224161505_HrSignInText : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "SignInLine1",
            schema: "hr",
            table: "organization_profile",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SignInLine2",
            schema: "hr",
            table: "organization_profile",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "SignInLine1",
            schema: "hr",
            table: "organization_profile");

        migrationBuilder.DropColumn(
            name: "SignInLine2",
            schema: "hr",
            table: "organization_profile");
    }
}
