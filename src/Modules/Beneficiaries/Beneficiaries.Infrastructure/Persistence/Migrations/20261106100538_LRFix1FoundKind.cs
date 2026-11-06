using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beneficiaries.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class LRFix1FoundKind : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_FamilyEvents_Kind",
            schema: "ben",
            table: "FamilyEvents");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FamilyEvents_Kind",
            schema: "ben",
            table: "FamilyEvents",
            sql: "\"Kind\" BETWEEN 1 AND 14");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_FamilyEvents_Kind",
            schema: "ben",
            table: "FamilyEvents");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FamilyEvents_Kind",
            schema: "ben",
            table: "FamilyEvents",
            sql: "\"Kind\" BETWEEN 1 AND 13");
    }
}
