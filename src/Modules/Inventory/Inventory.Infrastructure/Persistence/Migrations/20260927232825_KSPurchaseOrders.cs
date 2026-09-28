using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KSPurchaseOrders : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // KS-A2 (P7): PO_000001 numbering (DocumentNumbering reads this sequence).
        migrationBuilder.Sql("CREATE SEQUENCE inv.po_number_seq AS bigint START WITH 1 INCREMENT BY 1;");

        migrationBuilder.AddColumn<Guid>(
            name: "PurchaseOrderId",
            schema: "inv",
            table: "StockReceipts",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "PurchaseOrders",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                SupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                Source = table.Column<byte>(type: "smallint", nullable: false),
                SourceKitchenId = table.Column<Guid>(type: "uuid", nullable: true),
                SourceProductionOrderId = table.Column<Guid>(type: "uuid", nullable: true),
                SourcePlanId = table.Column<Guid>(type: "uuid", nullable: true),
                SourceMealId = table.Column<Guid>(type: "uuid", nullable: true),
                Servings = table.Column<int>(type: "integer", nullable: true),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CreatedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                SentAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                SentByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PurchaseOrders", x => x.Id);
                table.ForeignKey(
                    name: "FK_PurchaseOrders_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "PurchaseOrderLines",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                PurchaseOrderId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                ReceivedQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PurchaseOrderLines", x => x.Id);
                table.CheckConstraint("CK_PurchaseOrderLines_Quantity", "\"Quantity\" > 0");
                table.CheckConstraint("CK_PurchaseOrderLines_ReceivedQuantity", "\"ReceivedQuantity\" >= 0");
                table.ForeignKey(
                    name: "FK_PurchaseOrderLines_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PurchaseOrderLines_PurchaseOrders_PurchaseOrderId",
                    column: x => x.PurchaseOrderId,
                    principalSchema: "inv",
                    principalTable: "PurchaseOrders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_StockReceipts_PurchaseOrderId",
            schema: "inv",
            table: "StockReceipts",
            column: "PurchaseOrderId");

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrderLines_ProductId",
            schema: "inv",
            table: "PurchaseOrderLines",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrderLines_PurchaseOrderId_ProductId",
            schema: "inv",
            table: "PurchaseOrderLines",
            columns: new[] { "PurchaseOrderId", "ProductId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrders_Number",
            schema: "inv",
            table: "PurchaseOrders",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrders_SourceKitchenId",
            schema: "inv",
            table: "PurchaseOrders",
            column: "SourceKitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrders_SourceProductionOrderId",
            schema: "inv",
            table: "PurchaseOrders",
            column: "SourceProductionOrderId");

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrders_SupplierId",
            schema: "inv",
            table: "PurchaseOrders",
            column: "SupplierId");

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrders_WarehouseId",
            schema: "inv",
            table: "PurchaseOrders",
            column: "WarehouseId");

        migrationBuilder.AddForeignKey(
            name: "FK_StockReceipts_PurchaseOrders_PurchaseOrderId",
            schema: "inv",
            table: "StockReceipts",
            column: "PurchaseOrderId",
            principalSchema: "inv",
            principalTable: "PurchaseOrders",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS inv.po_number_seq;");

        migrationBuilder.DropForeignKey(
            name: "FK_StockReceipts_PurchaseOrders_PurchaseOrderId",
            schema: "inv",
            table: "StockReceipts");

        migrationBuilder.DropTable(
            name: "PurchaseOrderLines",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "PurchaseOrders",
            schema: "inv");

        migrationBuilder.DropIndex(
            name: "IX_StockReceipts_PurchaseOrderId",
            schema: "inv",
            table: "StockReceipts");

        migrationBuilder.DropColumn(
            name: "PurchaseOrderId",
            schema: "inv",
            table: "StockReceipts");
    }
}
