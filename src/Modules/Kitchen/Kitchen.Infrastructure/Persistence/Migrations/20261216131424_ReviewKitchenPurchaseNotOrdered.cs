using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class ReviewKitchenPurchaseNotOrdered : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "PurchaseNotOrderedQty",
            schema: "kit",
            table: "MaterialRequestLines",
            type: "numeric(18,3)",
            precision: 18,
            scale: 3,
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.AddColumn<string>(
            name: "PurchaseNotOrderedReason",
            schema: "kit",
            table: "MaterialRequestLines",
            type: "character varying(40)",
            maxLength: 40,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "PurchaseNotOrderedQty",
            schema: "kit",
            table: "MaterialRequestLines");

        migrationBuilder.DropColumn(
            name: "PurchaseNotOrderedReason",
            schema: "kit",
            table: "MaterialRequestLines");
    }
}
