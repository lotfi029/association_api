using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hr.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class A1LockoutAndRefreshStamp : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "SecurityStampSnapshot",
            schema: "hr",
            table: "refresh_tokens",
            type: "character varying(256)",
            maxLength: 256,
            nullable: false,
            defaultValue: "");

        // A1: LockoutEnabled was never set on a row built through Employee.Create -
        // CreateEmployeeHandler calls db.Users.Add(...) directly, never UserManager.CreateAsync
        // (the only path that sets it, from Lockout.AllowedForNewUsers) - so every employee
        // created through the API before this migration has it false, and
        // UserManager.IsLockedOutAsync returns false unconditionally when it is, regardless of
        // AccessFailedCount. This is a one-time data fix for existing rows; Employee.Create itself
        // now sets LockoutEnabled = true for every row created from here on.
        migrationBuilder.Sql("UPDATE hr.\"AspNetUsers\" SET \"LockoutEnabled\" = true;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn(
            name: "SecurityStampSnapshot",
            schema: "hr",
            table: "refresh_tokens");
}
