using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KitFix1ShortageRequestIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.CreateIndex(
            name: "IX_MaterialRequests_SourcePlanId_Live",
            schema: "kit",
            table: "MaterialRequests",
            column: "SourcePlanId",
            unique: true,
            filter: "\"SourcePlanId\" IS NOT NULL AND \"Status\" IN (1,2,3)");

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropIndex(
            name: "IX_MaterialRequests_SourcePlanId_Live",
            schema: "kit",
            table: "MaterialRequests");
}
