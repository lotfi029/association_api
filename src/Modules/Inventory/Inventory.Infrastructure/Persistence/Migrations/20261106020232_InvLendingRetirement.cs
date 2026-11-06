using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class InvLendingRetirement : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<List<string>>(
            name: "SerialNumbers",
            schema: "inv",
            table: "StockReceiptItems",
            type: "text[]",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "DefaultLoanDays",
            schema: "inv",
            table: "Products",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsLendable",
            schema: "inv",
            table: "Products",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "LendableUnits",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UnitNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                SupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: true),
                SerialNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                Condition = table.Column<byte>(type: "smallint", nullable: false),
                AcquiredOn = table.Column<DateOnly>(type: "date", nullable: false),
                UnitValue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                SourceReceiptId = table.Column<Guid>(type: "uuid", nullable: true),
                TimesLent = table.Column<int>(type: "integer", nullable: false),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LendableUnits", x => x.Id);
                table.CheckConstraint("CK_LendableUnits_Condition", "\"Condition\" BETWEEN 1 AND 5");
                table.CheckConstraint("CK_LendableUnits_Status", "\"Status\" BETWEEN 1 AND 6");
                table.CheckConstraint("CK_LendableUnits_TimesLent", "\"TimesLent\" >= 0");
                table.CheckConstraint("CK_LendableUnits_Warehouse", "(\"Status\" <> 2 OR \"WarehouseId\" IS NULL) AND (\"Status\" NOT IN (1, 3) OR \"WarehouseId\" IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_LendableUnits_ProductBatches_BatchId",
                    column: x => x.BatchId,
                    principalSchema: "inv",
                    principalTable: "ProductBatches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LendableUnits_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LendableUnits_StockReceipts_SourceReceiptId",
                    column: x => x.SourceReceiptId,
                    principalSchema: "inv",
                    principalTable: "StockReceipts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LendableUnits_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "LendingAttachments",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OwnerType = table.Column<byte>(type: "smallint", nullable: false),
                OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                OriginalName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                RelativePath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UploadedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_LendingAttachments", x => x.Id));

        migrationBuilder.CreateTable(
            name: "Lendings",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: true),
                NeedLineId = table.Column<Guid>(type: "uuid", nullable: true),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                Purpose = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                PeriodType = table.Column<byte>(type: "smallint", nullable: false),
                LentOn = table.Column<DateOnly>(type: "date", nullable: false),
                ExpectedReturnDate = table.Column<DateOnly>(type: "date", nullable: true),
                ActualEndDate = table.Column<DateOnly>(type: "date", nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                ReceiverName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                ReceiverNationalId = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                ReceiverPhone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                PledgeAttachmentId = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                HandedOverByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                HandedOverAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                IsHistorical = table.Column<bool>(type: "boolean", nullable: false),
                MergedFromFamilyId = table.Column<Guid>(type: "uuid", nullable: true),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Lendings", x => x.Id);
                table.CheckConstraint("CK_Lendings_ActualEnd", "\"ActualEndDate\" IS NULL OR \"ActualEndDate\" >= \"LentOn\"");
                table.CheckConstraint("CK_Lendings_Period", "(\"PeriodType\" = 1 AND \"ExpectedReturnDate\" IS NOT NULL AND \"ExpectedReturnDate\" >= \"LentOn\") OR (\"PeriodType\" = 2 AND \"ExpectedReturnDate\" IS NULL)");
                table.CheckConstraint("CK_Lendings_Status", "\"Status\" BETWEEN 1 AND 5");
                table.ForeignKey(
                    name: "FK_Lendings_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "LendableUnitEvents",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UnitId = table.Column<Guid>(type: "uuid", nullable: false),
                OccurredAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                EventType = table.Column<byte>(type: "smallint", nullable: false),
                StatusBefore = table.Column<byte>(type: "smallint", nullable: true),
                StatusAfter = table.Column<byte>(type: "smallint", nullable: false),
                ConditionBefore = table.Column<byte>(type: "smallint", nullable: true),
                ConditionAfter = table.Column<byte>(type: "smallint", nullable: false),
                WarehouseIdBefore = table.Column<Guid>(type: "uuid", nullable: true),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: true),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: true),
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: true),
                DocumentType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                DocumentId = table.Column<Guid>(type: "uuid", nullable: true),
                DocumentNumber = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                ByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LendableUnitEvents", x => x.Id);
                table.ForeignKey(
                    name: "FK_LendableUnitEvents_LendableUnits_UnitId",
                    column: x => x.UnitId,
                    principalSchema: "inv",
                    principalTable: "LendableUnits",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "LendingPeriodChanges",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                LendingId = table.Column<Guid>(type: "uuid", nullable: false),
                ChangeType = table.Column<byte>(type: "smallint", nullable: false),
                OldPeriodType = table.Column<byte>(type: "smallint", nullable: false),
                OldDate = table.Column<DateOnly>(type: "date", nullable: true),
                NewPeriodType = table.Column<byte>(type: "smallint", nullable: false),
                NewDate = table.Column<DateOnly>(type: "date", nullable: true),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                ByEmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LendingPeriodChanges", x => x.Id);
                table.ForeignKey(
                    name: "FK_LendingPeriodChanges_Lendings_LendingId",
                    column: x => x.LendingId,
                    principalSchema: "inv",
                    principalTable: "Lendings",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "LendingReturns",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                LendingId = table.Column<Guid>(type: "uuid", nullable: false),
                ReturnedOn = table.Column<DateOnly>(type: "date", nullable: false),
                ReceivedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                ReturnedByName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LendingReturns", x => x.Id);
                table.ForeignKey(
                    name: "FK_LendingReturns_Lendings_LendingId",
                    column: x => x.LendingId,
                    principalSchema: "inv",
                    principalTable: "Lendings",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LendingReturns_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "LendingItems",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                LendingId = table.Column<Guid>(type: "uuid", nullable: false),
                UnitId = table.Column<Guid>(type: "uuid", nullable: false),
                ConditionOut = table.Column<byte>(type: "smallint", nullable: false),
                NotesOut = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                HandedOverAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ReturnedOn = table.Column<DateOnly>(type: "date", nullable: true),
                ClosedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                Outcome = table.Column<byte>(type: "smallint", nullable: true),
                ReturnId = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LendingItems", x => x.Id);
                table.ForeignKey(
                    name: "FK_LendingItems_LendableUnits_UnitId",
                    column: x => x.UnitId,
                    principalSchema: "inv",
                    principalTable: "LendableUnits",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LendingItems_LendingReturns_ReturnId",
                    column: x => x.ReturnId,
                    principalSchema: "inv",
                    principalTable: "LendingReturns",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LendingItems_Lendings_LendingId",
                    column: x => x.LendingId,
                    principalSchema: "inv",
                    principalTable: "Lendings",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "RetirementRequests",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                Reason = table.Column<byte>(type: "smallint", nullable: false),
                Details = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                DisposalMethod = table.Column<byte>(type: "smallint", nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                RequestedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                RequestedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                DecidedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                DecidedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                DecisionNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                SourceReturnId = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RetirementRequests", x => x.Id);
                table.CheckConstraint("CK_RetirementRequests_Decider", "\"DecidedByEmployeeId\" IS NULL OR \"DecidedByEmployeeId\" <> \"RequestedByEmployeeId\"");
                table.CheckConstraint("CK_RetirementRequests_Reason", "\"Reason\" BETWEEN 1 AND 6");
                table.CheckConstraint("CK_RetirementRequests_Status", "\"Status\" BETWEEN 1 AND 4");
                table.ForeignKey(
                    name: "FK_RetirementRequests_LendingReturns_SourceReturnId",
                    column: x => x.SourceReturnId,
                    principalSchema: "inv",
                    principalTable: "LendingReturns",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RetirementRequests_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "LendingReturnItems",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ReturnId = table.Column<Guid>(type: "uuid", nullable: false),
                LendingItemId = table.Column<Guid>(type: "uuid", nullable: false),
                ConditionIn = table.Column<byte>(type: "smallint", nullable: false),
                Outcome = table.Column<byte>(type: "smallint", nullable: false),
                NotesIn = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LendingReturnItems", x => x.Id);
                table.ForeignKey(
                    name: "FK_LendingReturnItems_LendingItems_LendingItemId",
                    column: x => x.LendingItemId,
                    principalSchema: "inv",
                    principalTable: "LendingItems",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LendingReturnItems_LendingReturns_ReturnId",
                    column: x => x.ReturnId,
                    principalSchema: "inv",
                    principalTable: "LendingReturns",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "RetirementRequestItems",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                UnitId = table.Column<Guid>(type: "uuid", nullable: true),
                ProductId = table.Column<Guid>(type: "uuid", nullable: true),
                BatchId = table.Column<Guid>(type: "uuid", nullable: true),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                PreviousUnitStatus = table.Column<byte>(type: "smallint", nullable: true),
                PreviousWarehouseId = table.Column<Guid>(type: "uuid", nullable: true),
                UnitValueSnapshot = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RetirementRequestItems", x => x.Id);
                table.CheckConstraint("CK_RetirementRequestItems_Kind", "(\"UnitId\" IS NOT NULL AND \"ProductId\" IS NULL AND \"BatchId\" IS NULL AND \"Quantity\" IS NULL) OR (\"UnitId\" IS NULL AND \"ProductId\" IS NOT NULL AND \"BatchId\" IS NOT NULL AND \"Quantity\" > 0)");
                table.ForeignKey(
                    name: "FK_RetirementRequestItems_LendableUnits_UnitId",
                    column: x => x.UnitId,
                    principalSchema: "inv",
                    principalTable: "LendableUnits",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RetirementRequestItems_ProductBatches_BatchId",
                    column: x => x.BatchId,
                    principalSchema: "inv",
                    principalTable: "ProductBatches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RetirementRequestItems_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RetirementRequestItems_RetirementRequests_RequestId",
                    column: x => x.RequestId,
                    principalSchema: "inv",
                    principalTable: "RetirementRequests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_Products_DefaultLoanDays",
            schema: "inv",
            table: "Products",
            sql: "\"DefaultLoanDays\" IS NULL OR \"DefaultLoanDays\" BETWEEN 1 AND 3650");

        migrationBuilder.CreateIndex(
            name: "IX_LendableUnitEvents_FamilyId",
            schema: "inv",
            table: "LendableUnitEvents",
            column: "FamilyId");

        migrationBuilder.CreateIndex(
            name: "IX_LendableUnitEvents_UnitId_OccurredAtUtc",
            schema: "inv",
            table: "LendableUnitEvents",
            columns: new[] { "UnitId", "OccurredAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_LendableUnits_BatchId",
            schema: "inv",
            table: "LendableUnits",
            column: "BatchId");

        migrationBuilder.CreateIndex(
            name: "IX_LendableUnits_ProductId_Status",
            schema: "inv",
            table: "LendableUnits",
            columns: new[] { "ProductId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_LendableUnits_SourceReceiptId",
            schema: "inv",
            table: "LendableUnits",
            column: "SourceReceiptId");

        migrationBuilder.CreateIndex(
            name: "IX_LendableUnits_SupplierId",
            schema: "inv",
            table: "LendableUnits",
            column: "SupplierId");

        migrationBuilder.CreateIndex(
            name: "IX_LendableUnits_UnitNumber",
            schema: "inv",
            table: "LendableUnits",
            column: "UnitNumber",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_LendableUnits_WarehouseId_Status",
            schema: "inv",
            table: "LendableUnits",
            columns: new[] { "WarehouseId", "Status" });

        migrationBuilder.CreateIndex(
            name: "UX_LendableUnits_ProductSerial",
            schema: "inv",
            table: "LendableUnits",
            columns: new[] { "ProductId", "SerialNumber" },
            unique: true,
            filter: "\"SerialNumber\" IS NOT NULL AND \"Status\" <> 6");

        migrationBuilder.CreateIndex(
            name: "IX_LendingAttachments_OwnerType_OwnerId",
            schema: "inv",
            table: "LendingAttachments",
            columns: new[] { "OwnerType", "OwnerId" });

        migrationBuilder.CreateIndex(
            name: "IX_LendingItems_LendingId",
            schema: "inv",
            table: "LendingItems",
            column: "LendingId");

        migrationBuilder.CreateIndex(
            name: "IX_LendingItems_ReturnId",
            schema: "inv",
            table: "LendingItems",
            column: "ReturnId");

        migrationBuilder.CreateIndex(
            name: "UX_LendingItems_OpenUnit",
            schema: "inv",
            table: "LendingItems",
            column: "UnitId",
            unique: true,
            filter: "\"ClosedAtUtc\" IS NULL AND \"HandedOverAtUtc\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_LendingPeriodChanges_LendingId_AtUtc",
            schema: "inv",
            table: "LendingPeriodChanges",
            columns: new[] { "LendingId", "AtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_LendingReturnItems_LendingItemId",
            schema: "inv",
            table: "LendingReturnItems",
            column: "LendingItemId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_LendingReturnItems_ReturnId",
            schema: "inv",
            table: "LendingReturnItems",
            column: "ReturnId");

        migrationBuilder.CreateIndex(
            name: "IX_LendingReturns_LendingId",
            schema: "inv",
            table: "LendingReturns",
            column: "LendingId");

        migrationBuilder.CreateIndex(
            name: "IX_LendingReturns_Number",
            schema: "inv",
            table: "LendingReturns",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_LendingReturns_WarehouseId",
            schema: "inv",
            table: "LendingReturns",
            column: "WarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_Lendings_BeneficiaryId",
            schema: "inv",
            table: "Lendings",
            column: "BeneficiaryId");

        migrationBuilder.CreateIndex(
            name: "IX_Lendings_FamilyId_Status",
            schema: "inv",
            table: "Lendings",
            columns: new[] { "FamilyId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_Lendings_NeedLineId",
            schema: "inv",
            table: "Lendings",
            column: "NeedLineId");

        migrationBuilder.CreateIndex(
            name: "IX_Lendings_Number",
            schema: "inv",
            table: "Lendings",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Lendings_WarehouseId_Status",
            schema: "inv",
            table: "Lendings",
            columns: new[] { "WarehouseId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_RetirementRequestItems_BatchId",
            schema: "inv",
            table: "RetirementRequestItems",
            column: "BatchId");

        migrationBuilder.CreateIndex(
            name: "IX_RetirementRequestItems_ProductId",
            schema: "inv",
            table: "RetirementRequestItems",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_RetirementRequestItems_RequestId",
            schema: "inv",
            table: "RetirementRequestItems",
            column: "RequestId");

        migrationBuilder.CreateIndex(
            name: "IX_RetirementRequestItems_UnitId",
            schema: "inv",
            table: "RetirementRequestItems",
            column: "UnitId");

        migrationBuilder.CreateIndex(
            name: "IX_RetirementRequests_Number",
            schema: "inv",
            table: "RetirementRequests",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RetirementRequests_SourceReturnId",
            schema: "inv",
            table: "RetirementRequests",
            column: "SourceReturnId");

        migrationBuilder.CreateIndex(
            name: "IX_RetirementRequests_WarehouseId_Status",
            schema: "inv",
            table: "RetirementRequests",
            columns: new[] { "WarehouseId", "Status" });

        // LR (plan §4.2): the four document sequences (AST_/LND_/LRT_/RTR_), plan §2.5 pattern. Not gapless: a rolled-back
        // creation burns a number, like every other inv sequence.
        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS inv.ast_seq START 1;");
        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS inv.lnd_seq START 1;");
        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS inv.lrt_seq START 1;");
        migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS inv.rtr_seq START 1;");

        // ERD §3: the unit history and the period-change history are insert-only - the StockTransactions shape (a row
        // trigger, a statement trigger for TRUNCATE, and the REVOKE). Triggers fire for the table owner too.
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION inv.lending_history_immutable() RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION '% is insert-only (LR, ERD §3)', TG_TABLE_NAME;
            END;
            $$ LANGUAGE plpgsql;
            """);
        foreach ((string table, string trigger) in new[] { ("LendableUnitEvents", "lendable_unit_events"), ("LendingPeriodChanges", "lending_period_changes") })
        {
            migrationBuilder.Sql(
                $"""
                CREATE TRIGGER trg_{trigger}_immutable
                BEFORE UPDATE OR DELETE ON inv."{table}"
                FOR EACH ROW EXECUTE FUNCTION inv.lending_history_immutable();
                """);
            migrationBuilder.Sql(
                $"""
                CREATE TRIGGER trg_{trigger}_no_truncate
                BEFORE TRUNCATE ON inv."{table}"
                FOR EACH STATEMENT EXECUTE FUNCTION inv.lending_history_immutable();
                """);
        }

        migrationBuilder.Sql("REVOKE UPDATE, DELETE ON inv.\"LendableUnitEvents\" FROM PUBLIC;");
        migrationBuilder.Sql("REVOKE UPDATE, DELETE ON inv.\"LendingPeriodChanges\" FROM PUBLIC;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_lendable_unit_events_immutable ON inv.\"LendableUnitEvents\";");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_lendable_unit_events_no_truncate ON inv.\"LendableUnitEvents\";");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_lending_period_changes_immutable ON inv.\"LendingPeriodChanges\";");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_lending_period_changes_no_truncate ON inv.\"LendingPeriodChanges\";");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS inv.lending_history_immutable();");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS inv.ast_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS inv.lnd_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS inv.lrt_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS inv.rtr_seq;");

        migrationBuilder.DropTable(
            name: "LendableUnitEvents",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "LendingAttachments",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "LendingPeriodChanges",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "LendingReturnItems",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "RetirementRequestItems",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "LendingItems",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "RetirementRequests",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "LendableUnits",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "LendingReturns",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "Lendings",
            schema: "inv");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Products_DefaultLoanDays",
            schema: "inv",
            table: "Products");

        migrationBuilder.DropColumn(
            name: "SerialNumbers",
            schema: "inv",
            table: "StockReceiptItems");

        migrationBuilder.DropColumn(
            name: "DefaultLoanDays",
            schema: "inv",
            table: "Products");

        migrationBuilder.DropColumn(
            name: "IsLendable",
            schema: "inv",
            table: "Products");
    }
}
