using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <summary>
/// split-sup-ben Phase 3, plan §4 (C3 migration layout). Contains ONLY the three
/// cross-boundary <c>DropForeignKey</c> calls Inventory's own remaining tables need -
/// <c>ProductBatches</c>/<c>StockReceipts</c>/<c>StockReturns</c> still reference
/// <c>Suppliers</c> by a bare <c>SupplierId</c> column, and D-SPL-6 forbids a foreign key
/// between schemas once <c>Suppliers</c> moves to its own. <b>Hand-edited</b>: the scaffolded
/// migration also proposed <c>DropTable("SupplierProducts")</c>/<c>DropTable("Suppliers")</c>
/// (removing the entity from this model, not the table itself, which still exists in <c>inv</c>
/// at this point) - both deleted here. The tables move via <c>InitialSup</c>'s own
/// <c>ALTER TABLE ... SET SCHEMA</c>, never dropped and recreated. <c>FK_SupplierProducts_Products_ProductId</c>
/// is dropped by <c>InitialSup</c> too, not here - at the moment this migration runs,
/// <c>SupplierProducts</c> is still an `inv` table with both its FKs intact.
/// </summary>
public partial class SPLITSUP : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_ProductBatches_Suppliers_SupplierId",
            schema: "inv",
            table: "ProductBatches");

        migrationBuilder.DropForeignKey(
            name: "FK_StockReceipts_Suppliers_SupplierId",
            schema: "inv",
            table: "StockReceipts");

        migrationBuilder.DropForeignKey(
            name: "FK_StockReturns_Suppliers_SupplierId",
            schema: "inv",
            table: "StockReturns");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddForeignKey(
            name: "FK_ProductBatches_Suppliers_SupplierId",
            schema: "inv",
            table: "ProductBatches",
            column: "SupplierId",
            principalSchema: "inv",
            principalTable: "Suppliers",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_StockReceipts_Suppliers_SupplierId",
            schema: "inv",
            table: "StockReceipts",
            column: "SupplierId",
            principalSchema: "inv",
            principalTable: "Suppliers",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_StockReturns_Suppliers_SupplierId",
            schema: "inv",
            table: "StockReturns",
            column: "SupplierId",
            principalSchema: "inv",
            principalTable: "Suppliers",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }
}
