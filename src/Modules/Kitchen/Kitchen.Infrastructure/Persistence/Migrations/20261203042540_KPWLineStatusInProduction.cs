using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KPWLineStatusInProduction : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_ProductionLines_Status",
            schema: "kit",
            table: "ProductionLines");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ProductionLines_Status",
            schema: "kit",
            table: "ProductionLines",
            sql: "\"Status\" BETWEEN 1 AND 11");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_ProductionLines_Status",
            schema: "kit",
            table: "ProductionLines");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ProductionLines_Status",
            schema: "kit",
            table: "ProductionLines",
            sql: "\"Status\" BETWEEN 1 AND 10");
    }
}
