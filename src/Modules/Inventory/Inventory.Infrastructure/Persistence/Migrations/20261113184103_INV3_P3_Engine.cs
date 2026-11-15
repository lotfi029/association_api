using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class INV3_P3_Engine : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_LendableUnits_Items_ProductId",
            schema: "inv",
            table: "LendableUnits");

        migrationBuilder.DropForeignKey(
            name: "FK_LendableUnits_ProductBatches_BatchId",
            schema: "inv",
            table: "LendableUnits");

        migrationBuilder.DropForeignKey(
            name: "FK_LendableUnits_StockEntries_SourceEntryId",
            schema: "inv",
            table: "LendableUnits");

        migrationBuilder.DropForeignKey(
            name: "FK_PurchaseOrderLines_Items_ProductId",
            schema: "inv",
            table: "PurchaseOrderLines");

        migrationBuilder.DropForeignKey(
            name: "FK_RetirementRequestItems_Items_ProductId",
            schema: "inv",
            table: "RetirementRequestItems");

        migrationBuilder.DropForeignKey(
            name: "FK_RetirementRequestItems_ProductBatches_BatchId",
            schema: "inv",
            table: "RetirementRequestItems");

        migrationBuilder.DropTable(
            name: "LendingAttachments",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "Stock",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "StockCountItems",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "StockEntryItems",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "StockTransactions",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "StockCounts",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "ProductBatches",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "StockEntries",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "ContributionKinds",
            schema: "inv");

        migrationBuilder.DropIndex(
            name: "IX_RetirementRequestItems_BatchId",
            schema: "inv",
            table: "RetirementRequestItems");

        migrationBuilder.DropCheckConstraint(
            name: "CK_RetirementRequestItems_Kind",
            schema: "inv",
            table: "RetirementRequestItems");

        migrationBuilder.DropIndex(
            name: "IX_PurchaseOrders_SourceProductionOrderId",
            schema: "inv",
            table: "PurchaseOrders");

        migrationBuilder.DropIndex(
            name: "IX_PurchaseOrderLines_PurchaseOrderId_ProductId",
            schema: "inv",
            table: "PurchaseOrderLines");

        migrationBuilder.DropIndex(
            name: "IX_LendableUnits_BatchId",
            schema: "inv",
            table: "LendableUnits");

        migrationBuilder.DropIndex(
            name: "IX_LendableUnits_SourceEntryId",
            schema: "inv",
            table: "LendableUnits");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Attachments_Kind",
            schema: "inv",
            table: "Attachments");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Attachments_OwnerType",
            schema: "inv",
            table: "Attachments");

        migrationBuilder.DropColumn(
            name: "BatchId",
            schema: "inv",
            table: "RetirementRequestItems");

        migrationBuilder.DropColumn(
            name: "Servings",
            schema: "inv",
            table: "PurchaseOrders");

        migrationBuilder.DropColumn(
            name: "SourceMealId",
            schema: "inv",
            table: "PurchaseOrders");

        migrationBuilder.DropColumn(
            name: "SourcePlanId",
            schema: "inv",
            table: "PurchaseOrders");

        migrationBuilder.DropColumn(
            name: "BatchId",
            schema: "inv",
            table: "LendableUnits");

        migrationBuilder.DropColumn(
            name: "SourceEntryId",
            schema: "inv",
            table: "LendableUnits");

        migrationBuilder.RenameColumn(
            name: "UnitValueSnapshot",
            schema: "inv",
            table: "RetirementRequestItems",
            newName: "ValuationRateSnapshot");

        migrationBuilder.RenameColumn(
            name: "ProductId",
            schema: "inv",
            table: "RetirementRequestItems",
            newName: "ItemId");

        migrationBuilder.RenameIndex(
            name: "IX_RetirementRequestItems_ProductId",
            schema: "inv",
            table: "RetirementRequestItems",
            newName: "IX_RetirementRequestItems_ItemId");

        migrationBuilder.RenameColumn(
            name: "SourceKitchenId",
            schema: "inv",
            table: "PurchaseOrders",
            newName: "KitchenId");

        migrationBuilder.RenameColumn(
            name: "SourceProductionOrderId",
            schema: "inv",
            table: "PurchaseOrders",
            newName: "ExternalRefId");

        migrationBuilder.RenameIndex(
            name: "IX_PurchaseOrders_SourceKitchenId",
            schema: "inv",
            table: "PurchaseOrders",
            newName: "IX_PurchaseOrders_KitchenId");

        migrationBuilder.RenameColumn(
            name: "ProductId",
            schema: "inv",
            table: "PurchaseOrderLines",
            newName: "ItemId");

        migrationBuilder.RenameIndex(
            name: "IX_PurchaseOrderLines_ProductId",
            schema: "inv",
            table: "PurchaseOrderLines",
            newName: "IX_PurchaseOrderLines_ItemId");

        migrationBuilder.RenameColumn(
            name: "ProductId",
            schema: "inv",
            table: "LendableUnits",
            newName: "ItemId");

        migrationBuilder.RenameColumn(
            name: "SourceReceiptId",
            schema: "inv",
            table: "LendableUnits",
            newName: "SourceDocumentItemId");

        migrationBuilder.RenameIndex(
            name: "UX_LendableUnits_ProductSerial",
            schema: "inv",
            table: "LendableUnits",
            newName: "UX_LendableUnits_ItemSerial");

        migrationBuilder.RenameIndex(
            name: "IX_LendableUnits_SourceReceiptId",
            schema: "inv",
            table: "LendableUnits",
            newName: "IX_LendableUnits_SourceDocumentItemId");

        migrationBuilder.RenameIndex(
            name: "IX_LendableUnits_ProductId_Status",
            schema: "inv",
            table: "LendableUnits",
            newName: "IX_LendableUnits_ItemId_Status");

        migrationBuilder.AlterColumn<decimal>(
            name: "ValuationRateSnapshot",
            schema: "inv",
            table: "RetirementRequestItems",
            type: "numeric(18,6)",
            precision: 18,
            scale: 6,
            nullable: true,
            oldClrType: typeof(decimal),
            oldType: "numeric(18,2)",
            oldPrecision: 18,
            oldScale: 2,
            oldNullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ExternalRefNumber",
            schema: "inv",
            table: "PurchaseOrders",
            type: "character varying(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ExternalRefType",
            schema: "inv",
            table: "PurchaseOrders",
            type: "character varying(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "ConversionFactor",
            schema: "inv",
            table: "PurchaseOrderLines",
            type: "numeric(28,10)",
            precision: 28,
            scale: 10,
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.AddColumn<Guid>(
            name: "UomId",
            schema: "inv",
            table: "PurchaseOrderLines",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.CreateTable(
            name: "StockBalances",
            schema: "inv",
            columns: table => new
            {
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                ActualQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                ValuationRate = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                StockValue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockBalances", x => new { x.ItemId, x.WarehouseId });
                table.CheckConstraint("CK_StockBalances_ActualQty", "\"ActualQty\" >= 0");
                table.ForeignKey(
                    name: "FK_StockBalances_Items_ItemId",
                    column: x => x.ItemId,
                    principalSchema: "inv",
                    principalTable: "Items",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockBalances_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockDocuments",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                DocType = table.Column<byte>(type: "smallint", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                PostingDate = table.Column<DateOnly>(type: "date", nullable: false),
                SourceWarehouseId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetWarehouseId = table.Column<Guid>(type: "uuid", nullable: true),
                ReceiptKind = table.Column<byte>(type: "smallint", nullable: true),
                SupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                IssueTo = table.Column<byte>(type: "smallint", nullable: true),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: true),
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: true),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: true),
                KitchenRequestId = table.Column<Guid>(type: "uuid", nullable: true),
                PurchaseOrderId = table.Column<Guid>(type: "uuid", nullable: true),
                IsReturn = table.Column<bool>(type: "boolean", nullable: false),
                ReturnAgainstId = table.Column<Guid>(type: "uuid", nullable: true),
                AmendedFromId = table.Column<Guid>(type: "uuid", nullable: true),
                ExternalRefType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                ExternalRefId = table.Column<Guid>(type: "uuid", nullable: true),
                ExternalRefNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ShortfallReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ReferenceNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                SeasonId = table.Column<Guid>(type: "uuid", nullable: true),
                CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CreatedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                SubmittedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                SubmittedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ReceivedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                ReceivedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CancelledByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                CancelledAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockDocuments", x => x.Id);
                table.CheckConstraint("CK_Doc_Adjustment", "\"DocType\" <> 5 OR \"Reason\" IS NOT NULL");
                table.CheckConstraint("CK_Doc_InTransit", "\"Status\" <> 3 OR \"DocType\" = 4");
                table.CheckConstraint("CK_Doc_Issue", "\"DocType\" <> 3 OR \"IsReturn\" OR (\"IssueTo\" = 1 AND \"FamilyId\" IS NOT NULL) OR (\"IssueTo\" = 2 AND \"KitchenId\" IS NOT NULL) OR (\"IssueTo\" = 3 AND \"Reason\" IS NOT NULL)");
                table.CheckConstraint("CK_Doc_Receipt", "(\"DocType\" = 2 AND NOT \"IsReturn\" AND \"SupplierId\" IS NOT NULL AND \"ReceiptKind\" IS NOT NULL) OR ((\"DocType\" <> 2 OR \"IsReturn\") AND \"ReceiptKind\" IS NULL)");
                table.CheckConstraint("CK_Doc_Return", "(NOT \"IsReturn\" OR \"DocType\" IN (2, 3)) AND \"IsReturn\" = (\"ReturnAgainstId\" IS NOT NULL)");
                table.CheckConstraint("CK_Doc_Status", "\"Status\" BETWEEN 1 AND 4");
                table.CheckConstraint("CK_Doc_Type", "\"DocType\" BETWEEN 1 AND 5");
                table.CheckConstraint("CK_Doc_Warehouses", "(\"DocType\" IN (1, 5) AND \"SourceWarehouseId\" IS NULL AND \"TargetWarehouseId\" IS NOT NULL) OR (\"DocType\" = 2 AND NOT \"IsReturn\" AND \"SourceWarehouseId\" IS NULL AND \"TargetWarehouseId\" IS NOT NULL) OR (\"DocType\" = 2 AND \"IsReturn\" AND \"SourceWarehouseId\" IS NOT NULL AND \"TargetWarehouseId\" IS NULL) OR (\"DocType\" = 3 AND NOT \"IsReturn\" AND \"SourceWarehouseId\" IS NOT NULL AND \"TargetWarehouseId\" IS NULL) OR (\"DocType\" = 3 AND \"IsReturn\" AND \"SourceWarehouseId\" IS NULL AND \"TargetWarehouseId\" IS NOT NULL) OR (\"DocType\" = 4 AND \"SourceWarehouseId\" IS NOT NULL AND \"TargetWarehouseId\" IS NOT NULL AND \"SourceWarehouseId\" <> \"TargetWarehouseId\")");
                table.ForeignKey(
                    name: "FK_StockDocuments_PurchaseOrders_PurchaseOrderId",
                    column: x => x.PurchaseOrderId,
                    principalSchema: "inv",
                    principalTable: "PurchaseOrders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockDocuments_StockDocuments_AmendedFromId",
                    column: x => x.AmendedFromId,
                    principalSchema: "inv",
                    principalTable: "StockDocuments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockDocuments_StockDocuments_ReturnAgainstId",
                    column: x => x.ReturnAgainstId,
                    principalSchema: "inv",
                    principalTable: "StockDocuments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockDocuments_Warehouses_SourceWarehouseId",
                    column: x => x.SourceWarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockDocuments_Warehouses_TargetWarehouseId",
                    column: x => x.TargetWarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockLedgerEntries",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                PostingDate = table.Column<DateOnly>(type: "date", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                VoucherType = table.Column<byte>(type: "smallint", nullable: false),
                VoucherId = table.Column<Guid>(type: "uuid", nullable: false),
                VoucherNo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                VoucherLineId = table.Column<Guid>(type: "uuid", nullable: true),
                ActualQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                QtyAfter = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                IncomingRate = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                ValuationRate = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                StockValueDifference = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                StockValueAfter = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                IsReversal = table.Column<bool>(type: "boolean", nullable: false),
                ReversalOfId = table.Column<Guid>(type: "uuid", nullable: true),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockLedgerEntries", x => x.Id);
                table.CheckConstraint("CK_StockLedgerEntries_VoucherType", "\"VoucherType\" BETWEEN 1 AND 9");
                table.ForeignKey(
                    name: "FK_StockLedgerEntries_Items_ItemId",
                    column: x => x.ItemId,
                    principalSchema: "inv",
                    principalTable: "Items",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockLedgerEntries_StockLedgerEntries_ReversalOfId",
                    column: x => x.ReversalOfId,
                    principalSchema: "inv",
                    principalTable: "StockLedgerEntries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockLedgerEntries_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockDocumentItems",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                LineNo = table.Column<int>(type: "integer", nullable: false),
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                UomId = table.Column<Guid>(type: "uuid", nullable: false),
                Qty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                ConversionFactor = table.Column<decimal>(type: "numeric(28,10)", precision: 28, scale: 10, nullable: false),
                StockQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                Rate = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                ValuationRate = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                SystemQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                CountedQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                ReceivedQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                ReturnAgainstLineId = table.Column<Guid>(type: "uuid", nullable: true),
                PurchaseOrderLineId = table.Column<Guid>(type: "uuid", nullable: true),
                SerialNumbers = table.Column<string>(type: "jsonb", nullable: true),
                UnitIds = table.Column<string>(type: "jsonb", nullable: true),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockDocumentItems", x => x.Id);
                table.CheckConstraint("CK_DocItems_Counts", "(\"SystemQty\" IS NULL OR \"SystemQty\" >= 0) AND (\"CountedQty\" IS NULL OR \"CountedQty\" >= 0)");
                table.CheckConstraint("CK_DocItems_Factor", "\"ConversionFactor\" > 0");
                table.CheckConstraint("CK_DocItems_Qty", "\"Qty\" >= 0");
                table.CheckConstraint("CK_DocItems_Received", "\"ReceivedQty\" IS NULL OR (\"ReceivedQty\" >= 0 AND \"ReceivedQty\" <= \"Qty\")");
                table.ForeignKey(
                    name: "FK_StockDocumentItems_Items_ItemId",
                    column: x => x.ItemId,
                    principalSchema: "inv",
                    principalTable: "Items",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockDocumentItems_PurchaseOrderLines_PurchaseOrderLineId",
                    column: x => x.PurchaseOrderLineId,
                    principalSchema: "inv",
                    principalTable: "PurchaseOrderLines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockDocumentItems_StockDocumentItems_ReturnAgainstLineId",
                    column: x => x.ReturnAgainstLineId,
                    principalSchema: "inv",
                    principalTable: "StockDocumentItems",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockDocumentItems_StockDocuments_DocumentId",
                    column: x => x.DocumentId,
                    principalSchema: "inv",
                    principalTable: "StockDocuments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockDocumentItems_UnitsOfMeasure_UomId",
                    column: x => x.UomId,
                    principalSchema: "inv",
                    principalTable: "UnitsOfMeasure",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_RetirementRequestItems_Kind",
            schema: "inv",
            table: "RetirementRequestItems",
            sql: "(\"UnitId\" IS NOT NULL AND \"ItemId\" IS NULL AND \"Quantity\" IS NULL) OR (\"UnitId\" IS NULL AND \"ItemId\" IS NOT NULL AND \"Quantity\" > 0)");

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrders_ExternalRefType_ExternalRefId",
            schema: "inv",
            table: "PurchaseOrders",
            columns: new[] { "ExternalRefType", "ExternalRefId" });

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrderLines_PurchaseOrderId_ItemId_UomId",
            schema: "inv",
            table: "PurchaseOrderLines",
            columns: new[] { "PurchaseOrderId", "ItemId", "UomId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PurchaseOrderLines_UomId",
            schema: "inv",
            table: "PurchaseOrderLines",
            column: "UomId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_PurchaseOrderLines_Factor",
            schema: "inv",
            table: "PurchaseOrderLines",
            sql: "\"ConversionFactor\" > 0");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Attachments_Kind",
            schema: "inv",
            table: "Attachments",
            sql: "\"Kind\" BETWEEN 1 AND 5");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Attachments_OwnerType",
            schema: "inv",
            table: "Attachments",
            sql: "\"OwnerType\" BETWEEN 1 AND 4");

        migrationBuilder.CreateIndex(
            name: "IX_StockBalances_WarehouseId",
            schema: "inv",
            table: "StockBalances",
            column: "WarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_StockDocumentItems_DocumentId_LineNo",
            schema: "inv",
            table: "StockDocumentItems",
            columns: new[] { "DocumentId", "LineNo" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_StockDocumentItems_ItemId",
            schema: "inv",
            table: "StockDocumentItems",
            column: "ItemId");

        migrationBuilder.CreateIndex(
            name: "IX_StockDocumentItems_PurchaseOrderLineId",
            schema: "inv",
            table: "StockDocumentItems",
            column: "PurchaseOrderLineId");

        migrationBuilder.CreateIndex(
            name: "IX_StockDocumentItems_ReturnAgainstLineId",
            schema: "inv",
            table: "StockDocumentItems",
            column: "ReturnAgainstLineId");

        migrationBuilder.CreateIndex(
            name: "IX_StockDocumentItems_UomId",
            schema: "inv",
            table: "StockDocumentItems",
            column: "UomId");

        migrationBuilder.CreateIndex(
            name: "IX_StockDocuments_BeneficiaryId",
            schema: "inv",
            table: "StockDocuments",
            column: "BeneficiaryId");

        migrationBuilder.CreateIndex(
            name: "IX_StockDocuments_DocType_Status_PostingDate",
            schema: "inv",
            table: "StockDocuments",
            columns: new[] { "DocType", "Status", "PostingDate" });

        migrationBuilder.CreateIndex(
            name: "IX_StockDocuments_FamilyId",
            schema: "inv",
            table: "StockDocuments",
            column: "FamilyId");

        migrationBuilder.CreateIndex(
            name: "IX_StockDocuments_Number",
            schema: "inv",
            table: "StockDocuments",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_StockDocuments_PurchaseOrderId",
            schema: "inv",
            table: "StockDocuments",
            column: "PurchaseOrderId");

        migrationBuilder.CreateIndex(
            name: "IX_StockDocuments_ReturnAgainstId",
            schema: "inv",
            table: "StockDocuments",
            column: "ReturnAgainstId");

        migrationBuilder.CreateIndex(
            name: "IX_StockDocuments_SourceWarehouseId",
            schema: "inv",
            table: "StockDocuments",
            column: "SourceWarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_StockDocuments_SupplierId",
            schema: "inv",
            table: "StockDocuments",
            column: "SupplierId");

        migrationBuilder.CreateIndex(
            name: "IX_StockDocuments_TargetWarehouseId",
            schema: "inv",
            table: "StockDocuments",
            column: "TargetWarehouseId");

        migrationBuilder.CreateIndex(
            name: "UX_Doc_Amend",
            schema: "inv",
            table: "StockDocuments",
            column: "AmendedFromId",
            unique: true,
            filter: "\"AmendedFromId\" IS NOT NULL AND \"IsActive\"");

        migrationBuilder.CreateIndex(
            name: "UX_Doc_ExternalRef_Live",
            schema: "inv",
            table: "StockDocuments",
            columns: new[] { "ExternalRefType", "ExternalRefId" },
            unique: true,
            filter: "\"ExternalRefId\" IS NOT NULL AND \"Status\" <> 4 AND \"IsActive\"");

        migrationBuilder.CreateIndex(
            name: "IX_StockLedgerEntries_ItemId_WarehouseId_PostingDate_CreatedAt~",
            schema: "inv",
            table: "StockLedgerEntries",
            columns: new[] { "ItemId", "WarehouseId", "PostingDate", "CreatedAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_StockLedgerEntries_PostingDate",
            schema: "inv",
            table: "StockLedgerEntries",
            column: "PostingDate");

        migrationBuilder.CreateIndex(
            name: "IX_StockLedgerEntries_ReversalOfId",
            schema: "inv",
            table: "StockLedgerEntries",
            column: "ReversalOfId",
            unique: true,
            filter: "\"ReversalOfId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_StockLedgerEntries_VoucherType_VoucherId",
            schema: "inv",
            table: "StockLedgerEntries",
            columns: new[] { "VoucherType", "VoucherId" });

        migrationBuilder.CreateIndex(
            name: "IX_StockLedgerEntries_WarehouseId",
            schema: "inv",
            table: "StockLedgerEntries",
            column: "WarehouseId");

        migrationBuilder.AddForeignKey(
            name: "FK_LendableUnits_Items_ItemId",
            schema: "inv",
            table: "LendableUnits",
            column: "ItemId",
            principalSchema: "inv",
            principalTable: "Items",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_LendableUnits_StockDocumentItems_SourceDocumentItemId",
            schema: "inv",
            table: "LendableUnits",
            column: "SourceDocumentItemId",
            principalSchema: "inv",
            principalTable: "StockDocumentItems",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_PurchaseOrderLines_Items_ItemId",
            schema: "inv",
            table: "PurchaseOrderLines",
            column: "ItemId",
            principalSchema: "inv",
            principalTable: "Items",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_PurchaseOrderLines_UnitsOfMeasure_UomId",
            schema: "inv",
            table: "PurchaseOrderLines",
            column: "UomId",
            principalSchema: "inv",
            principalTable: "UnitsOfMeasure",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_RetirementRequestItems_Items_ItemId",
            schema: "inv",
            table: "RetirementRequestItems",
            column: "ItemId",
            principalSchema: "inv",
            principalTable: "Items",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        // INV3 (ERD §5): the five document sequences (OB-yyyy-nnnn, …); the INV2/old document sequences go.
        foreach (string prefix in new[] { "ob", "pr", "si", "st", "sa" })
        {
            migrationBuilder.Sql($"CREATE SEQUENCE IF NOT EXISTS inv.doc_{prefix}_seq START 1;");
        }

        foreach (string old in new[]
        {
            "adj_number_seq", "dst_number_seq", "kis_number_seq", "krr_number_seq", "rcv_number_seq", "ret_number_seq", "trf_number_seq",
            "stock_count_seq", "stock_entry_in_seq", "stock_entry_out_seq", "stock_entry_trf_seq",
        })
        {
            migrationBuilder.Sql($"DROP SEQUENCE IF EXISTS inv.{old};");
        }

        // D3 (ERD §5): the stock ledger is insert-only - a row trigger, a TRUNCATE statement trigger and the REVOKE
        // (the LR shape; triggers fire for the table owner too). A cancel writes reversal rows, never an update.
        // check-ledgers: dropped inv."StockTransactions"
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS inv.stock_transactions_immutable();");
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION inv.stock_ledger_immutable() RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION 'inv.StockLedgerEntries is insert-only (INV3 D3) - cancel posts reversal rows';
            END;
            $$ LANGUAGE plpgsql;
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_stock_ledger_immutable
            BEFORE UPDATE OR DELETE ON inv."StockLedgerEntries"
            FOR EACH ROW EXECUTE FUNCTION inv.stock_ledger_immutable();
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_stock_ledger_no_truncate
            BEFORE TRUNCATE ON inv."StockLedgerEntries"
            FOR EACH STATEMENT EXECUTE FUNCTION inv.stock_ledger_immutable();
            """);
        migrationBuilder.Sql("REVOKE UPDATE, DELETE ON inv.\"StockLedgerEntries\" FROM PUBLIC;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        // INV3: forward only (D11) - restore the pre-INV3 dump instead (PROGRESS ## INV3-P1).
        throw new NotSupportedException("INV3_P3_Engine is forward-only; restore the pre-INV3 dump.");

}
