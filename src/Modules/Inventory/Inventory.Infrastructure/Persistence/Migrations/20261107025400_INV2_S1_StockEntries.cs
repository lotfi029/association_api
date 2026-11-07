using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class INV2_S1_StockEntries : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "RequireReceiving",
            schema: "inv",
            table: "Warehouses",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AlterColumn<bool>(
            name: "IsBatchTracked",
            schema: "inv",
            table: "Products",
            type: "boolean",
            nullable: false,
            defaultValue: false,
            oldClrType: typeof(bool),
            oldType: "boolean");

        migrationBuilder.AddColumn<Guid>(
            name: "SourceEntryId",
            schema: "inv",
            table: "ProductBatches",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SourceEntryId",
            schema: "inv",
            table: "LendableUnits",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "Attachments",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OwnerType = table.Column<byte>(type: "smallint", nullable: false),
                OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                OriginalName = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                RelativePath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                UploadedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Attachments", x => x.Id);
                table.CheckConstraint("CK_Attachments_Kind", "\"Kind\" BETWEEN 1 AND 3");
                table.CheckConstraint("CK_Attachments_OwnerType", "\"OwnerType\" BETWEEN 1 AND 2");
            });

        migrationBuilder.CreateTable(
            name: "StockCounts",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                CountDate = table.Column<DateOnly>(type: "date", nullable: false),
                IsOpening = table.Column<bool>(type: "boolean", nullable: false),
                Reason = table.Column<byte>(type: "smallint", nullable: false),
                ReasonText = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                CreatedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                SubmittedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                SubmittedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CancelledByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                CancelledAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockCounts", x => x.Id);
                table.CheckConstraint("CK_StockCounts_Opening", "\"IsOpening\" = (\"Reason\" = 8)");
                table.CheckConstraint("CK_StockCounts_Reason", "\"Reason\" BETWEEN 1 AND 8");
                table.CheckConstraint("CK_StockCounts_Status", "\"Status\" BETWEEN 1 AND 3");
                table.ForeignKey(
                    name: "FK_StockCounts_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockEntries",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                EntryType = table.Column<byte>(type: "smallint", nullable: false),
                Purpose = table.Column<byte>(type: "smallint", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                PostingDate = table.Column<DateOnly>(type: "date", nullable: false),
                SourceWarehouseId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetWarehouseId = table.Column<Guid>(type: "uuid", nullable: true),
                SupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: true),
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: true),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: true),
                KitchenRequestId = table.Column<Guid>(type: "uuid", nullable: true),
                PurchaseOrderId = table.Column<Guid>(type: "uuid", nullable: true),
                ContributionKindId = table.Column<Guid>(type: "uuid", nullable: true),
                SourceEntryId = table.Column<Guid>(type: "uuid", nullable: true),
                ExternalRefType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                ExternalRefId = table.Column<Guid>(type: "uuid", nullable: true),
                ExternalRefNumber = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                AmendedFromId = table.Column<Guid>(type: "uuid", nullable: true),
                StockSource = table.Column<byte>(type: "smallint", nullable: true),
                StockSourceSupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ReferenceNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                SeasonId = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                SubmittedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                SubmittedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ReceivedOn = table.Column<DateOnly>(type: "date", nullable: true),
                ReceivedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                CancelledByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                CancelledAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockEntries", x => x.Id);
                table.CheckConstraint("CK_StockEntries_KitchenReturnRef", "\"Purpose\" <> 4 OR (\"ExternalRefType\" IS NOT NULL AND \"ExternalRefId\" IS NOT NULL)");
                table.CheckConstraint("CK_StockEntries_Links", "(\"PurchaseOrderId\" IS NULL OR \"Purpose\" IN (1, 2)) AND (\"KitchenRequestId\" IS NULL OR \"Purpose\" = 11) AND (\"SourceEntryId\" IS NULL OR \"Purpose\" IN (3, 14))");
                table.CheckConstraint("CK_StockEntries_Party", "(\"Purpose\" NOT IN (2, 12) OR \"SupplierId\" IS NOT NULL) AND (\"Purpose\" NOT IN (3, 10) OR \"FamilyId\" IS NOT NULL) AND (\"Purpose\" NOT IN (4, 11) OR \"KitchenId\" IS NOT NULL) AND (\"Purpose\" NOT IN (13, 14) OR (\"Reason\" IS NOT NULL AND btrim(\"Reason\") <> ''))");
                table.CheckConstraint("CK_StockEntries_Status", "\"Status\" BETWEEN 1 AND 4");
                table.CheckConstraint("CK_StockEntries_StockSource", "(\"StockSource\" IS NULL AND \"StockSourceSupplierId\" IS NULL) OR (\"Purpose\" = 10 AND \"StockSource\" BETWEEN 0 AND 2 AND ((\"StockSource\" = 1) = (\"StockSourceSupplierId\" IS NOT NULL)))");
                table.CheckConstraint("CK_StockEntries_TypePurpose", "(\"EntryType\" = 1 AND \"Purpose\" IN (1, 2, 3, 4)) OR (\"EntryType\" = 2 AND \"Purpose\" IN (10, 11, 12, 13, 14)) OR (\"EntryType\" = 3 AND \"Purpose\" = 20)");
                table.CheckConstraint("CK_StockEntries_Warehouses", "(\"EntryType\" = 1 AND \"SourceWarehouseId\" IS NULL AND \"TargetWarehouseId\" IS NOT NULL) OR (\"EntryType\" = 2 AND \"SourceWarehouseId\" IS NOT NULL AND \"TargetWarehouseId\" IS NULL) OR (\"EntryType\" = 3 AND \"SourceWarehouseId\" IS NOT NULL AND \"TargetWarehouseId\" IS NOT NULL AND \"SourceWarehouseId\" <> \"TargetWarehouseId\")");
                table.ForeignKey(
                    name: "FK_StockEntries_ContributionKinds_ContributionKindId",
                    column: x => x.ContributionKindId,
                    principalSchema: "inv",
                    principalTable: "ContributionKinds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockEntries_PurchaseOrders_PurchaseOrderId",
                    column: x => x.PurchaseOrderId,
                    principalSchema: "inv",
                    principalTable: "PurchaseOrders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockEntries_StockEntries_AmendedFromId",
                    column: x => x.AmendedFromId,
                    principalSchema: "inv",
                    principalTable: "StockEntries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockEntries_StockEntries_SourceEntryId",
                    column: x => x.SourceEntryId,
                    principalSchema: "inv",
                    principalTable: "StockEntries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockEntries_Warehouses_SourceWarehouseId",
                    column: x => x.SourceWarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockEntries_Warehouses_TargetWarehouseId",
                    column: x => x.TargetWarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockCountItems",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CountId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                BatchId = table.Column<Guid>(type: "uuid", nullable: true),
                SystemQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                CountedQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                UnitValue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                SupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                BatchNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                ExpiryDate = table.Column<DateOnly>(type: "date", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockCountItems", x => x.Id);
                table.CheckConstraint("CK_StockCountItems_Quantities", "\"SystemQuantity\" >= 0 AND (\"CountedQuantity\" IS NULL OR \"CountedQuantity\" >= 0)");
                table.ForeignKey(
                    name: "FK_StockCountItems_ProductBatches_BatchId",
                    column: x => x.BatchId,
                    principalSchema: "inv",
                    principalTable: "ProductBatches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockCountItems_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockCountItems_StockCounts_CountId",
                    column: x => x.CountId,
                    principalSchema: "inv",
                    principalTable: "StockCounts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockEntryItems",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EntryId = table.Column<Guid>(type: "uuid", nullable: false),
                LineNo = table.Column<int>(type: "integer", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                BatchId = table.Column<Guid>(type: "uuid", nullable: true),
                IsBatchOverridden = table.Column<bool>(type: "boolean", nullable: false),
                BatchNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                ExpiryDate = table.Column<DateOnly>(type: "date", nullable: true),
                UnitValue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                ReceivedQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                SerialNumbers = table.Column<List<string>>(type: "text[]", nullable: true),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockEntryItems", x => x.Id);
                table.CheckConstraint("CK_StockEntryItems_LineNo", "\"LineNo\" >= 1");
                table.CheckConstraint("CK_StockEntryItems_Override", "NOT \"IsBatchOverridden\" OR \"BatchId\" IS NOT NULL");
                table.CheckConstraint("CK_StockEntryItems_Quantity", "\"Quantity\" > 0");
                table.CheckConstraint("CK_StockEntryItems_Received", "\"ReceivedQuantity\" IS NULL OR (\"ReceivedQuantity\" >= 0 AND \"ReceivedQuantity\" <= \"Quantity\")");
                table.ForeignKey(
                    name: "FK_StockEntryItems_ProductBatches_BatchId",
                    column: x => x.BatchId,
                    principalSchema: "inv",
                    principalTable: "ProductBatches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockEntryItems_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockEntryItems_StockEntries_EntryId",
                    column: x => x.EntryId,
                    principalSchema: "inv",
                    principalTable: "StockEntries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ProductBatches_SourceEntryId",
            schema: "inv",
            table: "ProductBatches",
            column: "SourceEntryId");

        migrationBuilder.CreateIndex(
            name: "IX_LendableUnits_SourceEntryId",
            schema: "inv",
            table: "LendableUnits",
            column: "SourceEntryId");

        migrationBuilder.CreateIndex(
            name: "IX_Attachments_OwnerType_OwnerId",
            schema: "inv",
            table: "Attachments",
            columns: new[] { "OwnerType", "OwnerId" });

        migrationBuilder.CreateIndex(
            name: "IX_StockCountItems_BatchId",
            schema: "inv",
            table: "StockCountItems",
            column: "BatchId");

        migrationBuilder.CreateIndex(
            name: "IX_StockCountItems_CountId",
            schema: "inv",
            table: "StockCountItems",
            column: "CountId");

        migrationBuilder.CreateIndex(
            name: "IX_StockCountItems_ProductId",
            schema: "inv",
            table: "StockCountItems",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_StockCounts_Number",
            schema: "inv",
            table: "StockCounts",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_StockCounts_Status",
            schema: "inv",
            table: "StockCounts",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "IX_StockCounts_WarehouseId",
            schema: "inv",
            table: "StockCounts",
            column: "WarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_StockEntries_AmendedFromId",
            schema: "inv",
            table: "StockEntries",
            column: "AmendedFromId",
            unique: true,
            filter: "\"AmendedFromId\" IS NOT NULL AND \"IsActive\"");

        migrationBuilder.CreateIndex(
            name: "IX_StockEntries_ContributionKindId",
            schema: "inv",
            table: "StockEntries",
            column: "ContributionKindId");

        migrationBuilder.CreateIndex(
            name: "IX_StockEntries_EntryType_PostingDate",
            schema: "inv",
            table: "StockEntries",
            columns: new[] { "EntryType", "PostingDate" });

        migrationBuilder.CreateIndex(
            name: "IX_StockEntries_FamilyId",
            schema: "inv",
            table: "StockEntries",
            column: "FamilyId",
            filter: "\"FamilyId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_StockEntries_KitchenId",
            schema: "inv",
            table: "StockEntries",
            column: "KitchenId",
            filter: "\"KitchenId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_StockEntries_Number",
            schema: "inv",
            table: "StockEntries",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_StockEntries_PurchaseOrderId",
            schema: "inv",
            table: "StockEntries",
            column: "PurchaseOrderId");

        migrationBuilder.CreateIndex(
            name: "IX_StockEntries_SeasonId",
            schema: "inv",
            table: "StockEntries",
            column: "SeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_StockEntries_SourceEntryId",
            schema: "inv",
            table: "StockEntries",
            column: "SourceEntryId",
            filter: "\"SourceEntryId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_StockEntries_SourceWarehouseId",
            schema: "inv",
            table: "StockEntries",
            column: "SourceWarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_StockEntries_Status",
            schema: "inv",
            table: "StockEntries",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "IX_StockEntries_SupplierId",
            schema: "inv",
            table: "StockEntries",
            column: "SupplierId",
            filter: "\"SupplierId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_StockEntries_TargetWarehouseId",
            schema: "inv",
            table: "StockEntries",
            column: "TargetWarehouseId");

        migrationBuilder.CreateIndex(
            name: "UX_StockEntries_ExternalRef_Live",
            schema: "inv",
            table: "StockEntries",
            columns: new[] { "ExternalRefType", "ExternalRefId", "TargetWarehouseId" },
            unique: true,
            filter: "\"ExternalRefId\" IS NOT NULL AND \"IsActive\" AND \"Status\" <> 4");

        migrationBuilder.CreateIndex(
            name: "UX_StockEntries_TransitLoss_Live",
            schema: "inv",
            table: "StockEntries",
            column: "SourceEntryId",
            unique: true,
            filter: "\"Purpose\" = 14 AND \"SourceEntryId\" IS NOT NULL AND \"Status\" <> 4");

        migrationBuilder.CreateIndex(
            name: "IX_StockEntryItems_BatchId",
            schema: "inv",
            table: "StockEntryItems",
            column: "BatchId");

        migrationBuilder.CreateIndex(
            name: "IX_StockEntryItems_EntryId_LineNo",
            schema: "inv",
            table: "StockEntryItems",
            columns: new[] { "EntryId", "LineNo" });

        migrationBuilder.CreateIndex(
            name: "IX_StockEntryItems_ProductId",
            schema: "inv",
            table: "StockEntryItems",
            column: "ProductId");

        migrationBuilder.AddForeignKey(
            name: "FK_LendableUnits_StockEntries_SourceEntryId",
            schema: "inv",
            table: "LendableUnits",
            column: "SourceEntryId",
            principalSchema: "inv",
            principalTable: "StockEntries",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_ProductBatches_StockEntries_SourceEntryId",
            schema: "inv",
            table: "ProductBatches",
            column: "SourceEntryId",
            principalSchema: "inv",
            principalTable: "StockEntries",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        // INV2 §2.1: the new document numbers (IN-, OUT-, TRF-, CNT-). Not gapless, like every other sequence here.
        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS inv.stock_entry_in_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS inv.stock_entry_out_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS inv.stock_entry_trf_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS inv.stock_count_seq AS bigint START WITH 1 INCREMENT BY 1;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS inv.stock_entry_in_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS inv.stock_entry_out_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS inv.stock_entry_trf_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS inv.stock_count_seq;");

        migrationBuilder.DropForeignKey(
            name: "FK_LendableUnits_StockEntries_SourceEntryId",
            schema: "inv",
            table: "LendableUnits");

        migrationBuilder.DropForeignKey(
            name: "FK_ProductBatches_StockEntries_SourceEntryId",
            schema: "inv",
            table: "ProductBatches");

        migrationBuilder.DropTable(
            name: "Attachments",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "StockCountItems",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "StockEntryItems",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "StockCounts",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "StockEntries",
            schema: "inv");

        migrationBuilder.DropIndex(
            name: "IX_ProductBatches_SourceEntryId",
            schema: "inv",
            table: "ProductBatches");

        migrationBuilder.DropIndex(
            name: "IX_LendableUnits_SourceEntryId",
            schema: "inv",
            table: "LendableUnits");

        migrationBuilder.DropColumn(
            name: "RequireReceiving",
            schema: "inv",
            table: "Warehouses");

        migrationBuilder.DropColumn(
            name: "SourceEntryId",
            schema: "inv",
            table: "ProductBatches");

        migrationBuilder.DropColumn(
            name: "SourceEntryId",
            schema: "inv",
            table: "LendableUnits");

        migrationBuilder.AlterColumn<bool>(
            name: "IsBatchTracked",
            schema: "inv",
            table: "Products",
            type: "boolean",
            nullable: false,
            oldClrType: typeof(bool),
            oldType: "boolean",
            oldDefaultValue: false);
    }
}
