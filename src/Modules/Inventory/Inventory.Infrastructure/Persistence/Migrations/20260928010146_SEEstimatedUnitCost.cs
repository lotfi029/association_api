using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class SEEstimatedUnitCost : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.AddColumn<decimal>(
            name: "EstimatedUnitCost",
            schema: "inv",
            table: "PurchaseOrderLines",
            type: "numeric(18,2)",
            precision: 18,
            scale: 2,
            nullable: true);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn(
            name: "EstimatedUnitCost",
            schema: "inv",
            table: "PurchaseOrderLines");
}
