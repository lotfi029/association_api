using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KIT1KitchenIssuesAndReturns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "KitchenIssues",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                RequestId = table.Column<Guid>(type: "uuid", nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                IssuedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_KitchenIssues", x => x.Id);
                table.ForeignKey(
                    name: "FK_KitchenIssues_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "KitchenReturnReceipts",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceReturnId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceReturnNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                DiscrepancyReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_KitchenReturnReceipts", x => x.Id);
                table.ForeignKey(
                    name: "FK_KitchenReturnReceipts_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "KitchenIssueItems",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IssueId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                IsBatchOverridden = table.Column<bool>(type: "boolean", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_KitchenIssueItems", x => x.Id);
                table.ForeignKey(
                    name: "FK_KitchenIssueItems_KitchenIssues_IssueId",
                    column: x => x.IssueId,
                    principalSchema: "inv",
                    principalTable: "KitchenIssues",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_KitchenIssueItems_ProductBatches_BatchId",
                    column: x => x.BatchId,
                    principalSchema: "inv",
                    principalTable: "ProductBatches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_KitchenIssueItems_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "KitchenReturnReceiptItems",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ReceiptId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceBatchId = table.Column<Guid>(type: "uuid", nullable: false),
                ReturnedQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                ReceivedQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_KitchenReturnReceiptItems", x => x.Id);
                table.ForeignKey(
                    name: "FK_KitchenReturnReceiptItems_KitchenReturnReceipts_ReceiptId",
                    column: x => x.ReceiptId,
                    principalSchema: "inv",
                    principalTable: "KitchenReturnReceipts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_KitchenReturnReceiptItems_ProductBatches_SourceBatchId",
                    column: x => x.SourceBatchId,
                    principalSchema: "inv",
                    principalTable: "ProductBatches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_KitchenReturnReceiptItems_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_KitchenIssueItems_BatchId",
            schema: "inv",
            table: "KitchenIssueItems",
            column: "BatchId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenIssueItems_IssueId",
            schema: "inv",
            table: "KitchenIssueItems",
            column: "IssueId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenIssueItems_ProductId",
            schema: "inv",
            table: "KitchenIssueItems",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenIssues_KitchenId",
            schema: "inv",
            table: "KitchenIssues",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenIssues_Number",
            schema: "inv",
            table: "KitchenIssues",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_KitchenIssues_RequestId",
            schema: "inv",
            table: "KitchenIssues",
            column: "RequestId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenIssues_WarehouseId",
            schema: "inv",
            table: "KitchenIssues",
            column: "WarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenReturnReceiptItems_ProductId",
            schema: "inv",
            table: "KitchenReturnReceiptItems",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenReturnReceiptItems_ReceiptId",
            schema: "inv",
            table: "KitchenReturnReceiptItems",
            column: "ReceiptId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenReturnReceiptItems_SourceBatchId",
            schema: "inv",
            table: "KitchenReturnReceiptItems",
            column: "SourceBatchId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenReturnReceipts_KitchenId",
            schema: "inv",
            table: "KitchenReturnReceipts",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenReturnReceipts_Number",
            schema: "inv",
            table: "KitchenReturnReceipts",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_KitchenReturnReceipts_SourceReturnId_WarehouseId",
            schema: "inv",
            table: "KitchenReturnReceipts",
            columns: new[] { "SourceReturnId", "WarehouseId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_KitchenReturnReceipts_WarehouseId",
            schema: "inv",
            table: "KitchenReturnReceipts",
            column: "WarehouseId");

        // Plan §1: KIS_/KRR_ document numbering, matching N1's own six-sequence precedent
        // (DocumentNumbering.NextAsync's own "not gapless" doc comment applies identically).
        migrationBuilder.Sql("CREATE SEQUENCE inv.kis_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("CREATE SEQUENCE inv.krr_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS inv.krr_number_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS inv.kis_number_seq;");

        migrationBuilder.DropTable(
            name: "KitchenIssueItems",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "KitchenReturnReceiptItems",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "KitchenIssues",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "KitchenReturnReceipts",
            schema: "inv");
    }
}
