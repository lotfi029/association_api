using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hr.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class H4RoleClaimConstraints : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_AspNetRoleClaims_RoleId",
            schema: "hr",
            table: "AspNetRoleClaims");

        migrationBuilder.AlterColumn<string>(
            name: "ClaimValue",
            schema: "hr",
            table: "AspNetRoleClaims",
            type: "character varying(200)",
            maxLength: 200,
            nullable: false,
            defaultValue: "",
            oldClrType: typeof(string),
            oldType: "text",
            oldNullable: true);

        migrationBuilder.AlterColumn<string>(
            name: "ClaimType",
            schema: "hr",
            table: "AspNetRoleClaims",
            type: "character varying(200)",
            maxLength: 200,
            nullable: false,
            defaultValue: "",
            oldClrType: typeof(string),
            oldType: "text",
            oldNullable: true);

        migrationBuilder.CreateIndex(
            name: "UX_RoleClaims",
            schema: "hr",
            table: "AspNetRoleClaims",
            columns: new[] { "RoleId", "ClaimType", "ClaimValue" },
            unique: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_RoleClaims_Type",
            schema: "hr",
            table: "AspNetRoleClaims",
            sql: "\"ClaimType\" = 'permissions'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "UX_RoleClaims",
            schema: "hr",
            table: "AspNetRoleClaims");

        migrationBuilder.DropCheckConstraint(
            name: "CK_RoleClaims_Type",
            schema: "hr",
            table: "AspNetRoleClaims");

        migrationBuilder.AlterColumn<string>(
            name: "ClaimValue",
            schema: "hr",
            table: "AspNetRoleClaims",
            type: "text",
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(200)",
            oldMaxLength: 200);

        migrationBuilder.AlterColumn<string>(
            name: "ClaimType",
            schema: "hr",
            table: "AspNetRoleClaims",
            type: "text",
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(200)",
            oldMaxLength: 200);

        migrationBuilder.CreateIndex(
            name: "IX_AspNetRoleClaims_RoleId",
            schema: "hr",
            table: "AspNetRoleClaims",
            column: "RoleId");
    }
}
