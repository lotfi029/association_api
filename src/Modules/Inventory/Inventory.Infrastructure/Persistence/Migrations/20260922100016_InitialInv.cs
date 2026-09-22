using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class InitialInv : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "inv");

        migrationBuilder.CreateTable(
            name: "CaseTypes",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                NameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_CaseTypes", x => x.Id));

        migrationBuilder.CreateTable(
            name: "ContributionKinds",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                NameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                RoutesToInventory = table.Column<bool>(type: "boolean", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_ContributionKinds", x => x.Id));

        migrationBuilder.CreateTable(
            name: "ProductCategories",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                NameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                ParentCategoryId = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductCategories", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProductCategories_ProductCategories_ParentCategoryId",
                    column: x => x.ParentCategoryId,
                    principalSchema: "inv",
                    principalTable: "ProductCategories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "SocialStatuses",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                NameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_SocialStatuses", x => x.Id));

        migrationBuilder.CreateTable(
            name: "Suppliers",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                NameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                SupplierType = table.Column<byte>(type: "smallint", nullable: false),
                Phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                Email = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                ContactPerson = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                TaxNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_Suppliers", x => x.Id));

        migrationBuilder.CreateTable(
            name: "UnitsOfMeasure",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                NameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                Symbol = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                AllowsFractions = table.Column<bool>(type: "boolean", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_UnitsOfMeasure", x => x.Id));

        migrationBuilder.CreateTable(
            name: "Warehouses",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                NameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                WarehouseType = table.Column<byte>(type: "smallint", nullable: false),
                Address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_Warehouses", x => x.Id));

        migrationBuilder.CreateTable(
            name: "Beneficiaries",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                BeneficiaryNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                FullNameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                FullNameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                NationalId = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                DateOfBirth = table.Column<DateOnly>(type: "date", nullable: true),
                Phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                SocialStatusId = table.Column<Guid>(type: "uuid", nullable: false),
                CaseTypeId = table.Column<Guid>(type: "uuid", nullable: false),
                HouseholdSize = table.Column<int>(type: "integer", nullable: true),
                Address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                RegisteredOn = table.Column<DateOnly>(type: "date", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Beneficiaries", x => x.Id);
                table.ForeignKey(
                    name: "FK_Beneficiaries_CaseTypes_CaseTypeId",
                    column: x => x.CaseTypeId,
                    principalSchema: "inv",
                    principalTable: "CaseTypes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Beneficiaries_SocialStatuses_SocialStatusId",
                    column: x => x.SocialStatusId,
                    principalSchema: "inv",
                    principalTable: "SocialStatuses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Products",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Sku = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                NameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                CategoryId = table.Column<Guid>(type: "uuid", nullable: false),
                UnitOfMeasureId = table.Column<Guid>(type: "uuid", nullable: false),
                IsBatchTracked = table.Column<bool>(type: "boolean", nullable: false),
                ShelfLifeDays = table.Column<int>(type: "integer", nullable: true),
                Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Products", x => x.Id);
                table.ForeignKey(
                    name: "FK_Products_ProductCategories_CategoryId",
                    column: x => x.CategoryId,
                    principalSchema: "inv",
                    principalTable: "ProductCategories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Products_UnitsOfMeasure_UnitOfMeasureId",
                    column: x => x.UnitOfMeasureId,
                    principalSchema: "inv",
                    principalTable: "UnitsOfMeasure",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockAdjustments",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AdjustmentNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                AdjustmentDate = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                Reason = table.Column<byte>(type: "smallint", nullable: false),
                ReasonText = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CreatedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                ConfirmedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockAdjustments", x => x.Id);
                table.CheckConstraint("CK_Adjustments_OtherRequiresText", "\"Reason\" <> 7 OR \"ReasonText\" IS NOT NULL");
                table.ForeignKey(
                    name: "FK_StockAdjustments_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockReceipts",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ReceiptNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                SupplierId = table.Column<Guid>(type: "uuid", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                ContributionKindId = table.Column<Guid>(type: "uuid", nullable: false),
                ReceiptDate = table.Column<DateOnly>(type: "date", nullable: false),
                ReferenceNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                ReceivedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                CancelledByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockReceipts", x => x.Id);
                table.ForeignKey(
                    name: "FK_StockReceipts_ContributionKinds_ContributionKindId",
                    column: x => x.ContributionKindId,
                    principalSchema: "inv",
                    principalTable: "ContributionKinds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockReceipts_Suppliers_SupplierId",
                    column: x => x.SupplierId,
                    principalSchema: "inv",
                    principalTable: "Suppliers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockReceipts_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockTransfers",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TransferNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                SourceWarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                DestinationWarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                DispatchDate = table.Column<DateOnly>(type: "date", nullable: true),
                DispatchedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                ReceiptDate = table.Column<DateOnly>(type: "date", nullable: true),
                ReceivedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                DiscrepancyReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockTransfers", x => x.Id);
                table.CheckConstraint("CK_Transfers_DifferentWarehouses", "\"SourceWarehouseId\" <> \"DestinationWarehouseId\"");
                table.ForeignKey(
                    name: "FK_Transfers_DestinationWarehouse",
                    column: x => x.DestinationWarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Transfers_SourceWarehouse",
                    column: x => x.SourceWarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "WarehouseKeepers",
            schema: "inv",
            columns: table => new
            {
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                AssignedOn = table.Column<DateOnly>(type: "date", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WarehouseKeepers", x => new { x.WarehouseId, x.EmployeeId });
                table.ForeignKey(
                    name: "FK_WarehouseKeepers_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Distributions",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DistributionNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                DistributionDate = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                IssuedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                ProofFileId = table.Column<Guid>(type: "uuid", nullable: true),
                EntitlementOverrideReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Distributions", x => x.Id);
                table.ForeignKey(
                    name: "FK_Distributions_Beneficiaries_BeneficiaryId",
                    column: x => x.BeneficiaryId,
                    principalSchema: "inv",
                    principalTable: "Beneficiaries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Distributions_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "BeneficiaryNeeds",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                RequiredQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                Frequency = table.Column<byte>(type: "smallint", nullable: false),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BeneficiaryNeeds", x => x.Id);
                table.ForeignKey(
                    name: "FK_BeneficiaryNeeds_Beneficiaries_BeneficiaryId",
                    column: x => x.BeneficiaryId,
                    principalSchema: "inv",
                    principalTable: "Beneficiaries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_BeneficiaryNeeds_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProductStockLevels",
            schema: "inv",
            columns: table => new
            {
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                MinimumQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                LowStockNotifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductStockLevels", x => new { x.ProductId, x.WarehouseId });
                table.ForeignKey(
                    name: "FK_ProductStockLevels_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductStockLevels_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "SupplierProducts",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SupplierId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                SupplierSku = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                LastKnownUnitValue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                IsPreferred = table.Column<bool>(type: "boolean", nullable: false),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SupplierProducts", x => x.Id);
                table.ForeignKey(
                    name: "FK_SupplierProducts_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SupplierProducts_Suppliers_SupplierId",
                    column: x => x.SupplierId,
                    principalSchema: "inv",
                    principalTable: "Suppliers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProductBatches",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                BatchNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                ExpiryDate = table.Column<DateOnly>(type: "date", nullable: true),
                ProductionDate = table.Column<DateOnly>(type: "date", nullable: true),
                SupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                SourceReceiptId = table.Column<Guid>(type: "uuid", nullable: true),
                UnitValue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductBatches", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProductBatches_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductBatches_StockReceipts_SourceReceiptId",
                    column: x => x.SourceReceiptId,
                    principalSchema: "inv",
                    principalTable: "StockReceipts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductBatches_Suppliers_SupplierId",
                    column: x => x.SupplierId,
                    principalSchema: "inv",
                    principalTable: "Suppliers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockReceiptItems",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ReceiptId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                BatchNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                ExpiryDate = table.Column<DateOnly>(type: "date", nullable: true),
                UnitValue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockReceiptItems", x => x.Id);
                table.ForeignKey(
                    name: "FK_StockReceiptItems_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockReceiptItems_StockReceipts_ReceiptId",
                    column: x => x.ReceiptId,
                    principalSchema: "inv",
                    principalTable: "StockReceipts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockReturns",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ReturnNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Direction = table.Column<byte>(type: "smallint", nullable: false),
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: true),
                SupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                ReturnDate = table.Column<DateOnly>(type: "date", nullable: false),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                PerformedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceDistributionId = table.Column<Guid>(type: "uuid", nullable: true),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockReturns", x => x.Id);
                table.CheckConstraint("CK_Returns_DirectionParty", "(\"Direction\" = 1 AND \"BeneficiaryId\" IS NOT NULL AND \"SupplierId\" IS NULL) OR (\"Direction\" = 2 AND \"SupplierId\" IS NOT NULL AND \"BeneficiaryId\" IS NULL)");
                table.ForeignKey(
                    name: "FK_StockReturns_Beneficiaries_BeneficiaryId",
                    column: x => x.BeneficiaryId,
                    principalSchema: "inv",
                    principalTable: "Beneficiaries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockReturns_Distributions_SourceDistributionId",
                    column: x => x.SourceDistributionId,
                    principalSchema: "inv",
                    principalTable: "Distributions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockReturns_Suppliers_SupplierId",
                    column: x => x.SupplierId,
                    principalSchema: "inv",
                    principalTable: "Suppliers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockReturns_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DistributionItems",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DistributionId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                NeedId = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DistributionItems", x => x.Id);
                table.ForeignKey(
                    name: "FK_DistributionItems_BeneficiaryNeeds_NeedId",
                    column: x => x.NeedId,
                    principalSchema: "inv",
                    principalTable: "BeneficiaryNeeds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DistributionItems_Distributions_DistributionId",
                    column: x => x.DistributionId,
                    principalSchema: "inv",
                    principalTable: "Distributions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DistributionItems_ProductBatches_BatchId",
                    column: x => x.BatchId,
                    principalSchema: "inv",
                    principalTable: "ProductBatches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DistributionItems_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Stock",
            schema: "inv",
            columns: table => new
            {
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Stock", x => new { x.ProductId, x.WarehouseId, x.BatchId });
                table.CheckConstraint("CK_Stock_Quantity", "\"Quantity\" >= 0");
                table.ForeignKey(
                    name: "FK_Stock_ProductBatches_BatchId",
                    column: x => x.BatchId,
                    principalSchema: "inv",
                    principalTable: "ProductBatches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Stock_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Stock_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockAdjustmentItems",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AdjustmentId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                SystemQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                CountedQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockAdjustmentItems", x => x.Id);
                table.ForeignKey(
                    name: "FK_StockAdjustmentItems_ProductBatches_BatchId",
                    column: x => x.BatchId,
                    principalSchema: "inv",
                    principalTable: "ProductBatches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockAdjustmentItems_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockAdjustmentItems_StockAdjustments_AdjustmentId",
                    column: x => x.AdjustmentId,
                    principalSchema: "inv",
                    principalTable: "StockAdjustments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockTransactions",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                TransactionType = table.Column<byte>(type: "smallint", nullable: false),
                TransactionDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                SourceDocumentType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                SourceDocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                ReversalOfTransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockTransactions", x => x.Id);
                table.ForeignKey(
                    name: "FK_StockTransactions_ProductBatches_BatchId",
                    column: x => x.BatchId,
                    principalSchema: "inv",
                    principalTable: "ProductBatches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockTransactions_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockTransactions_StockTransactions_ReversalOfTransactionId",
                    column: x => x.ReversalOfTransactionId,
                    principalSchema: "inv",
                    principalTable: "StockTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockTransactions_Warehouses_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "inv",
                    principalTable: "Warehouses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockTransferItems",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TransferId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                DispatchedQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                ReceivedQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockTransferItems", x => x.Id);
                table.ForeignKey(
                    name: "FK_StockTransferItems_ProductBatches_BatchId",
                    column: x => x.BatchId,
                    principalSchema: "inv",
                    principalTable: "ProductBatches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockTransferItems_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockTransferItems_StockTransfers_TransferId",
                    column: x => x.TransferId,
                    principalSchema: "inv",
                    principalTable: "StockTransfers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockReturnItems",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ReturnId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockReturnItems", x => x.Id);
                table.ForeignKey(
                    name: "FK_StockReturnItems_ProductBatches_BatchId",
                    column: x => x.BatchId,
                    principalSchema: "inv",
                    principalTable: "ProductBatches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockReturnItems_Products_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "inv",
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockReturnItems_StockReturns_ReturnId",
                    column: x => x.ReturnId,
                    principalSchema: "inv",
                    principalTable: "StockReturns",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Beneficiaries_CaseTypeId",
            schema: "inv",
            table: "Beneficiaries",
            column: "CaseTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_Beneficiaries_NationalId_Search",
            schema: "inv",
            table: "Beneficiaries",
            column: "NationalId");

        migrationBuilder.CreateIndex(
            name: "IX_Beneficiaries_SocialStatusId",
            schema: "inv",
            table: "Beneficiaries",
            column: "SocialStatusId");

        migrationBuilder.CreateIndex(
            name: "UX_Beneficiaries_NationalId",
            schema: "inv",
            table: "Beneficiaries",
            column: "NationalId",
            unique: true,
            filter: "\"NationalId\" IS NOT NULL AND \"IsActive\"");

        migrationBuilder.CreateIndex(
            name: "UX_Beneficiaries_Number",
            schema: "inv",
            table: "Beneficiaries",
            column: "BeneficiaryNumber",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_BeneficiaryNeeds_BeneficiaryId_ProductId",
            schema: "inv",
            table: "BeneficiaryNeeds",
            columns: new[] { "BeneficiaryId", "ProductId" });

        migrationBuilder.CreateIndex(
            name: "IX_BeneficiaryNeeds_ProductId",
            schema: "inv",
            table: "BeneficiaryNeeds",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_DistributionItems_BatchId",
            schema: "inv",
            table: "DistributionItems",
            column: "BatchId");

        migrationBuilder.CreateIndex(
            name: "IX_DistributionItems_DistributionId",
            schema: "inv",
            table: "DistributionItems",
            column: "DistributionId");

        migrationBuilder.CreateIndex(
            name: "IX_DistributionItems_NeedId",
            schema: "inv",
            table: "DistributionItems",
            column: "NeedId");

        migrationBuilder.CreateIndex(
            name: "IX_DistributionItems_ProductId",
            schema: "inv",
            table: "DistributionItems",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_Distributions_BeneficiaryId",
            schema: "inv",
            table: "Distributions",
            column: "BeneficiaryId");

        migrationBuilder.CreateIndex(
            name: "IX_Distributions_DistributionNumber",
            schema: "inv",
            table: "Distributions",
            column: "DistributionNumber",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Distributions_WarehouseId",
            schema: "inv",
            table: "Distributions",
            column: "WarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductBatches_ProductId_BatchNumber",
            schema: "inv",
            table: "ProductBatches",
            columns: new[] { "ProductId", "BatchNumber" },
            unique: true,
            filter: "\"IsActive\"");

        migrationBuilder.CreateIndex(
            name: "IX_ProductBatches_SourceReceiptId",
            schema: "inv",
            table: "ProductBatches",
            column: "SourceReceiptId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductBatches_SupplierId",
            schema: "inv",
            table: "ProductBatches",
            column: "SupplierId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductCategories_ParentCategoryId",
            schema: "inv",
            table: "ProductCategories",
            column: "ParentCategoryId");

        migrationBuilder.CreateIndex(
            name: "IX_Products_CategoryId",
            schema: "inv",
            table: "Products",
            column: "CategoryId");

        migrationBuilder.CreateIndex(
            name: "IX_Products_Sku",
            schema: "inv",
            table: "Products",
            column: "Sku",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Products_UnitOfMeasureId",
            schema: "inv",
            table: "Products",
            column: "UnitOfMeasureId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductStockLevels_WarehouseId",
            schema: "inv",
            table: "ProductStockLevels",
            column: "WarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_Stock_BatchId",
            schema: "inv",
            table: "Stock",
            column: "BatchId");

        migrationBuilder.CreateIndex(
            name: "IX_Stock_WarehouseId",
            schema: "inv",
            table: "Stock",
            column: "WarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_StockAdjustmentItems_AdjustmentId",
            schema: "inv",
            table: "StockAdjustmentItems",
            column: "AdjustmentId");

        migrationBuilder.CreateIndex(
            name: "IX_StockAdjustmentItems_BatchId",
            schema: "inv",
            table: "StockAdjustmentItems",
            column: "BatchId");

        migrationBuilder.CreateIndex(
            name: "IX_StockAdjustmentItems_ProductId",
            schema: "inv",
            table: "StockAdjustmentItems",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_StockAdjustments_AdjustmentNumber",
            schema: "inv",
            table: "StockAdjustments",
            column: "AdjustmentNumber",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_StockAdjustments_WarehouseId",
            schema: "inv",
            table: "StockAdjustments",
            column: "WarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_StockReceiptItems_ProductId",
            schema: "inv",
            table: "StockReceiptItems",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_StockReceiptItems_ReceiptId",
            schema: "inv",
            table: "StockReceiptItems",
            column: "ReceiptId");

        migrationBuilder.CreateIndex(
            name: "IX_StockReceipts_ContributionKindId",
            schema: "inv",
            table: "StockReceipts",
            column: "ContributionKindId");

        migrationBuilder.CreateIndex(
            name: "IX_StockReceipts_ReceiptNumber",
            schema: "inv",
            table: "StockReceipts",
            column: "ReceiptNumber",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_StockReceipts_SupplierId",
            schema: "inv",
            table: "StockReceipts",
            column: "SupplierId");

        migrationBuilder.CreateIndex(
            name: "IX_StockReceipts_WarehouseId",
            schema: "inv",
            table: "StockReceipts",
            column: "WarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_StockReturnItems_BatchId",
            schema: "inv",
            table: "StockReturnItems",
            column: "BatchId");

        migrationBuilder.CreateIndex(
            name: "IX_StockReturnItems_ProductId",
            schema: "inv",
            table: "StockReturnItems",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_StockReturnItems_ReturnId",
            schema: "inv",
            table: "StockReturnItems",
            column: "ReturnId");

        migrationBuilder.CreateIndex(
            name: "IX_StockReturns_BeneficiaryId",
            schema: "inv",
            table: "StockReturns",
            column: "BeneficiaryId");

        migrationBuilder.CreateIndex(
            name: "IX_StockReturns_ReturnNumber",
            schema: "inv",
            table: "StockReturns",
            column: "ReturnNumber",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_StockReturns_SourceDistributionId",
            schema: "inv",
            table: "StockReturns",
            column: "SourceDistributionId");

        migrationBuilder.CreateIndex(
            name: "IX_StockReturns_SupplierId",
            schema: "inv",
            table: "StockReturns",
            column: "SupplierId");

        migrationBuilder.CreateIndex(
            name: "IX_StockReturns_WarehouseId",
            schema: "inv",
            table: "StockReturns",
            column: "WarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_StockTransactions_BatchId",
            schema: "inv",
            table: "StockTransactions",
            column: "BatchId");

        migrationBuilder.CreateIndex(
            name: "IX_StockTransactions_ProductId_WarehouseId_BatchId",
            schema: "inv",
            table: "StockTransactions",
            columns: new[] { "ProductId", "WarehouseId", "BatchId" });

        migrationBuilder.CreateIndex(
            name: "IX_StockTransactions_ReversalOfTransactionId",
            schema: "inv",
            table: "StockTransactions",
            column: "ReversalOfTransactionId");

        migrationBuilder.CreateIndex(
            name: "IX_StockTransactions_SourceDocumentType_SourceDocumentId",
            schema: "inv",
            table: "StockTransactions",
            columns: new[] { "SourceDocumentType", "SourceDocumentId" });

        migrationBuilder.CreateIndex(
            name: "IX_StockTransactions_WarehouseId",
            schema: "inv",
            table: "StockTransactions",
            column: "WarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_StockTransferItems_BatchId",
            schema: "inv",
            table: "StockTransferItems",
            column: "BatchId");

        migrationBuilder.CreateIndex(
            name: "IX_StockTransferItems_ProductId",
            schema: "inv",
            table: "StockTransferItems",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_StockTransferItems_TransferId",
            schema: "inv",
            table: "StockTransferItems",
            column: "TransferId");

        migrationBuilder.CreateIndex(
            name: "IX_StockTransfers_DestinationWarehouseId",
            schema: "inv",
            table: "StockTransfers",
            column: "DestinationWarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_StockTransfers_SourceWarehouseId",
            schema: "inv",
            table: "StockTransfers",
            column: "SourceWarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_StockTransfers_TransferNumber",
            schema: "inv",
            table: "StockTransfers",
            column: "TransferNumber",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SupplierProducts_ProductId",
            schema: "inv",
            table: "SupplierProducts",
            column: "ProductId",
            unique: true,
            filter: "\"IsPreferred\" AND \"IsActive\"");

        migrationBuilder.CreateIndex(
            name: "IX_SupplierProducts_SupplierId_ProductId",
            schema: "inv",
            table: "SupplierProducts",
            columns: new[] { "SupplierId", "ProductId" },
            unique: true,
            filter: "\"IsActive\"");

        migrationBuilder.CreateIndex(
            name: "IX_WarehouseKeepers_EmployeeId",
            schema: "inv",
            table: "WarehouseKeepers",
            column: "EmployeeId");

        migrationBuilder.CreateIndex(
            name: "IX_Warehouses_Code",
            schema: "inv",
            table: "Warehouses",
            column: "Code",
            unique: true);

        // FR-TRX-003 / plan §2.4: PostgreSQL has no DENY, and REVOKE alone is not a guarantee
        // - grants are additive-only, and the local dev connection runs as a superuser/table
        // owner, which bypasses privilege checks entirely (confirmed: REVOKE has no effect on
        // an owner's own statements). A BEFORE UPDATE OR DELETE trigger is what actually
        // enforces immutability regardless of who is connected - triggers fire for every
        // role, including the owner, and are what N1's own exit criterion ("UPDATE ... SET
        // quantity = 0 raises") is verified against. REVOKE FROM PUBLIC is kept alongside it
        // as the correct posture for a real least-privilege deployment role, once one exists.
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION inv.stock_transactions_immutable() RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION 'inv.StockTransactions is insert-only; UPDATE and DELETE are not permitted (FR-TRX-003).';
            END;
            $$ LANGUAGE plpgsql;
            """);

        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_stock_transactions_immutable
            BEFORE UPDATE OR DELETE ON inv."StockTransactions"
            FOR EACH ROW EXECUTE FUNCTION inv.stock_transactions_immutable();
            """);

        migrationBuilder.Sql(
            "REVOKE UPDATE, DELETE ON inv.\"StockTransactions\" FROM PUBLIC;");

        // Plan §2.5: no source document specifies how a document number (BEN_0001, SKU_00001,
        // RCV_000001, DST_000001, RET_000001, TRF_000001) is generated - one PostgreSQL SEQUENCE
        // per document type, read with nextval inside the same transaction as the insert,
        // formatted PREFIX_ || lpad(n, width, '0') in C# (N3/N5-N8). Not gapless - a sequence
        // trades gaplessness for never serialising two concurrent creations behind one another,
        // and no FR requires gapless numbering.
        // ADJUSTMENT NUMBER DIVERGENCE: unlike the other six, no FR section specifies a format
        // for StockAdjustments.AdjustmentNumber at all (confirmed by grep across the whole FR
        // document - BEN_/SKU_/RCV_/DST_/RET_/TRF_ each have one, ADJ_ has none). Given the same
        // treatment as the documented six for consistency (an adjustment still needs a number),
        // formatted ADJ_000001 - recorded here as a gap this session found, not one the plan named.
        migrationBuilder.Sql("CREATE SEQUENCE inv.ben_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("CREATE SEQUENCE inv.sku_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("CREATE SEQUENCE inv.rcv_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("CREATE SEQUENCE inv.dst_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("CREATE SEQUENCE inv.ret_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("CREATE SEQUENCE inv.trf_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("CREATE SEQUENCE inv.adj_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS inv.adj_number_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS inv.trf_number_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS inv.ret_number_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS inv.dst_number_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS inv.rcv_number_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS inv.sku_number_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS inv.ben_number_seq;");

        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_stock_transactions_immutable ON inv.\"StockTransactions\";");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS inv.stock_transactions_immutable();");

        migrationBuilder.DropTable(
            name: "DistributionItems",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "ProductStockLevels",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "Stock",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "StockAdjustmentItems",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "StockReceiptItems",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "StockReturnItems",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "StockTransactions",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "StockTransferItems",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "SupplierProducts",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "WarehouseKeepers",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "BeneficiaryNeeds",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "StockAdjustments",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "StockReturns",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "ProductBatches",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "StockTransfers",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "Distributions",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "Products",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "StockReceipts",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "Beneficiaries",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "ProductCategories",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "UnitsOfMeasure",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "ContributionKinds",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "Suppliers",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "Warehouses",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "CaseTypes",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "SocialStatuses",
            schema: "inv");
    }
}
