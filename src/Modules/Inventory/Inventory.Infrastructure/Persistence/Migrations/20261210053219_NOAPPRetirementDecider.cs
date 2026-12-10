using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class NOAPPRetirementDecider : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropCheckConstraint(
            name: "CK_RetirementRequests_Decider",
            schema: "inv",
            table: "RetirementRequests");

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.AddCheckConstraint(
            name: "CK_RetirementRequests_Decider",
            schema: "inv",
            table: "RetirementRequests",
            sql: "\"DecidedByEmployeeId\" IS NULL OR \"DecidedByEmployeeId\" <> \"RequestedByEmployeeId\"");
}
