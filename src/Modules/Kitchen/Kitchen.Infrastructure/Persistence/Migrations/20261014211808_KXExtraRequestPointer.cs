using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KXExtraRequestPointer : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropForeignKey(
            name: "FK_ProductionExtras_MaterialRequests_MaterialRequestId",
            schema: "kit",
            table: "ProductionExtras");

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.AddForeignKey(
            name: "FK_ProductionExtras_MaterialRequests_MaterialRequestId",
            schema: "kit",
            table: "ProductionExtras",
            column: "MaterialRequestId",
            principalSchema: "kit",
            principalTable: "MaterialRequests",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
}
