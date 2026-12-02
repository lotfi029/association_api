using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KPWReceiptUpdatePrice : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.AddColumn<bool>(
            name: "UpdateSupplierPrice",
            schema: "inv",
            table: "StockDocumentItems",
            type: "boolean",
            nullable: false,
            defaultValue: false);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn(
            name: "UpdateSupplierPrice",
            schema: "inv",
            table: "StockDocumentItems");
}
