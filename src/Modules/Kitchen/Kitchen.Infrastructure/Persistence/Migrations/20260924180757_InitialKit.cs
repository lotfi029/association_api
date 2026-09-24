using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class InitialKit : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "kit");

        // M10/C9 precedent (INV-FIX-5): idempotent, so a safe no-op when hr/inv have already
        // created this collation on the same database - load-bearing only for a hypothetical
        // deploy of the Kitchen migrations alone.
        migrationBuilder.Sql(
            "CREATE COLLATION IF NOT EXISTS public.ar_eg_icu (provider = icu, locale = 'ar-EG', deterministic = true);");

        migrationBuilder.CreateTable(
            name: "Kitchens",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                NameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                Location = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_Kitchens", x => x.Id));

        migrationBuilder.CreateTable(
            name: "Meals",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                NameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                YieldServings = table.Column<int>(type: "integer", nullable: false),
                ShelfLifeHours = table.Column<int>(type: "integer", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_Meals", x => x.Id));

        migrationBuilder.CreateTable(
            name: "KitchenMaterialReturns",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_KitchenMaterialReturns", x => x.Id);
                table.ForeignKey(
                    name: "FK_KitchenMaterialReturns_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "KitchenStaff",
            schema: "kit",
            columns: table => new
            {
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                AssignedOn = table.Column<DateOnly>(type: "date", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_KitchenStaff", x => new { x.KitchenId, x.EmployeeId });
                table.ForeignKey(
                    name: "FK_KitchenStaff_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "KitchenStock",
            schema: "kit",
            columns: table => new
            {
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceBatchId = table.Column<Guid>(type: "uuid", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                BatchNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                ExpiryDate = table.Column<DateOnly>(type: "date", nullable: true),
                UnitValue = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                FirstReceivedOn = table.Column<DateOnly>(type: "date", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_KitchenStock", x => new { x.KitchenId, x.ProductId, x.SourceBatchId, x.WarehouseId });
                table.CheckConstraint("CK_KitchenStock_Quantity", "\"Quantity\" >= 0");
                table.ForeignKey(
                    name: "FK_KitchenStock_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "KitchenStockTransactions",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceBatchId = table.Column<Guid>(type: "uuid", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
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
                table.PrimaryKey("PK_KitchenStockTransactions", x => x.Id);
                table.ForeignKey(
                    name: "FK_KitchenStockTransactions_KitchenStockTransactions_ReversalO~",
                    column: x => x.ReversalOfTransactionId,
                    principalSchema: "kit",
                    principalTable: "KitchenStockTransactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_KitchenStockTransactions_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "MaterialRequests",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                NeededBy = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                RejectReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                SourcePlanId = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MaterialRequests", x => x.Id);
                table.ForeignKey(
                    name: "FK_MaterialRequests_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "MaterialWriteOffs",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                Reason = table.Column<byte>(type: "smallint", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                ConfirmedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MaterialWriteOffs", x => x.Id);
                table.ForeignKey(
                    name: "FK_MaterialWriteOffs_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "MealDistributions",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                Date = table.Column<DateOnly>(type: "date", nullable: false),
                Mode = table.Column<byte>(type: "smallint", nullable: false),
                RecipientNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MealDistributions", x => x.Id);
                table.UniqueConstraint("AK_MealDistributions_Id_Mode", x => new { x.Id, x.Mode });
                table.CheckConstraint("CK_MealDistributions_RecipientNote", "\"Mode\" <> 2 OR \"RecipientNote\" IS NOT NULL");
                table.ForeignKey(
                    name: "FK_MealDistributions_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProductionPlans",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                PlanDate = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionPlans", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProductionPlans_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "RecipeIngredients",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                MealId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                QuantityPerYield = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecipeIngredients", x => x.Id);
                table.ForeignKey(
                    name: "FK_RecipeIngredients_Meals_MealId",
                    column: x => x.MealId,
                    principalSchema: "kit",
                    principalTable: "Meals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "KitchenMaterialReturnLines",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ReturnId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceBatchId = table.Column<Guid>(type: "uuid", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_KitchenMaterialReturnLines", x => x.Id);
                table.ForeignKey(
                    name: "FK_KitchenMaterialReturnLines_KitchenMaterialReturns_ReturnId",
                    column: x => x.ReturnId,
                    principalSchema: "kit",
                    principalTable: "KitchenMaterialReturns",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "KitchenDeliveries",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceIssueId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceIssueNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                RequestId = table.Column<Guid>(type: "uuid", nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                DiscrepancyReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                HandlerNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_KitchenDeliveries", x => x.Id);
                table.ForeignKey(
                    name: "FK_KitchenDeliveries_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_KitchenDeliveries_MaterialRequests_RequestId",
                    column: x => x.RequestId,
                    principalSchema: "kit",
                    principalTable: "MaterialRequests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "MaterialRequestLines",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                RequestedQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                IssuedQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MaterialRequestLines", x => x.Id);
                table.ForeignKey(
                    name: "FK_MaterialRequestLines_MaterialRequests_RequestId",
                    column: x => x.RequestId,
                    principalSchema: "kit",
                    principalTable: "MaterialRequests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "MaterialWriteOffLines",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                WriteOffId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceBatchId = table.Column<Guid>(type: "uuid", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MaterialWriteOffLines", x => x.Id);
                table.ForeignKey(
                    name: "FK_MaterialWriteOffLines_MaterialWriteOffs_WriteOffId",
                    column: x => x.WriteOffId,
                    principalSchema: "kit",
                    principalTable: "MaterialWriteOffs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "MealDistributionLines",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DistributionId = table.Column<Guid>(type: "uuid", nullable: false),
                Mode = table.Column<byte>(type: "smallint", nullable: false),
                MealId = table.Column<Guid>(type: "uuid", nullable: false),
                Qty = table.Column<int>(type: "integer", nullable: false),
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MealDistributionLines", x => x.Id);
                table.CheckConstraint("CK_MealDistributionLines_BeneficiaryId", "(\"Mode\" = 1 AND \"BeneficiaryId\" IS NOT NULL) OR (\"Mode\" = 2 AND \"BeneficiaryId\" IS NULL)");
                table.ForeignKey(
                    name: "FK_MealDistributionLines_MealDistributions_DistributionId_Mode",
                    columns: x => new { x.DistributionId, x.Mode },
                    principalSchema: "kit",
                    principalTable: "MealDistributions",
                    principalColumns: new[] { "Id", "Mode" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProductionPlanLines",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                PlanId = table.Column<Guid>(type: "uuid", nullable: false),
                MealId = table.Column<Guid>(type: "uuid", nullable: false),
                PlannedServings = table.Column<int>(type: "integer", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionPlanLines", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProductionPlanLines_Meals_MealId",
                    column: x => x.MealId,
                    principalSchema: "kit",
                    principalTable: "Meals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductionPlanLines_ProductionPlans_PlanId",
                    column: x => x.PlanId,
                    principalSchema: "kit",
                    principalTable: "ProductionPlans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "KitchenDeliveryLines",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DeliveryId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceBatchId = table.Column<Guid>(type: "uuid", nullable: false),
                BatchNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                ExpiryDate = table.Column<DateOnly>(type: "date", nullable: true),
                UnitValue = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                IssuedQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                ReceivedQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_KitchenDeliveryLines", x => x.Id);
                table.ForeignKey(
                    name: "FK_KitchenDeliveryLines_KitchenDeliveries_DeliveryId",
                    column: x => x.DeliveryId,
                    principalSchema: "kit",
                    principalTable: "KitchenDeliveries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProductionOrders",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                MealId = table.Column<Guid>(type: "uuid", nullable: false),
                PlanLineId = table.Column<Guid>(type: "uuid", nullable: true),
                Servings = table.Column<int>(type: "integer", nullable: false),
                ProductionDate = table.Column<DateOnly>(type: "date", nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                TotalCost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                ValuedQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                UnvaluedQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionOrders", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProductionOrders_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductionOrders_Meals_MealId",
                    column: x => x.MealId,
                    principalSchema: "kit",
                    principalTable: "Meals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductionOrders_ProductionPlanLines_PlanLineId",
                    column: x => x.PlanLineId,
                    principalSchema: "kit",
                    principalTable: "ProductionPlanLines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "MealBatches",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                MealId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductionOrderId = table.Column<Guid>(type: "uuid", nullable: false),
                ProducedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UseByUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ProducedQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                RemainingQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                UnitCost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                IsPartiallyValued = table.Column<bool>(type: "boolean", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MealBatches", x => x.Id);
                table.CheckConstraint("CK_MealBatches_RemainingQty", "\"RemainingQty\" >= 0");
                table.ForeignKey(
                    name: "FK_MealBatches_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_MealBatches_Meals_MealId",
                    column: x => x.MealId,
                    principalSchema: "kit",
                    principalTable: "Meals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_MealBatches_ProductionOrders_ProductionOrderId",
                    column: x => x.ProductionOrderId,
                    principalSchema: "kit",
                    principalTable: "ProductionOrders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProductionConsumption",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceBatchId = table.Column<Guid>(type: "uuid", nullable: false),
                WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                UnitValue = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionConsumption", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProductionConsumption_ProductionOrders_OrderId",
                    column: x => x.OrderId,
                    principalSchema: "kit",
                    principalTable: "ProductionOrders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProductionOrderLines",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                PlannedQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                ActualQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionOrderLines", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProductionOrderLines_ProductionOrders_OrderId",
                    column: x => x.OrderId,
                    principalSchema: "kit",
                    principalTable: "ProductionOrders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "MealDistributionAllocations",
            schema: "kit",
            columns: table => new
            {
                LineId = table.Column<Guid>(type: "uuid", nullable: false),
                MealBatchId = table.Column<Guid>(type: "uuid", nullable: false),
                Qty = table.Column<int>(type: "integer", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MealDistributionAllocations", x => new { x.LineId, x.MealBatchId });
                table.ForeignKey(
                    name: "FK_MealDistributionAllocations_MealBatches_MealBatchId",
                    column: x => x.MealBatchId,
                    principalSchema: "kit",
                    principalTable: "MealBatches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_MealDistributionAllocations_MealDistributionLines_LineId",
                    column: x => x.LineId,
                    principalSchema: "kit",
                    principalTable: "MealDistributionLines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "MealTransactions",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                MealBatchId = table.Column<Guid>(type: "uuid", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                TransactionType = table.Column<byte>(type: "smallint", nullable: false),
                TransactionDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                SourceDocumentType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                SourceDocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MealTransactions", x => x.Id);
                table.CheckConstraint("CK_MealTransactions_EmployeeId", "\"EmployeeId\" IS NOT NULL OR \"TransactionType\" = 3");
                table.ForeignKey(
                    name: "FK_MealTransactions_MealBatches_MealBatchId",
                    column: x => x.MealBatchId,
                    principalSchema: "kit",
                    principalTable: "MealBatches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "MealWaste",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                MealBatchId = table.Column<Guid>(type: "uuid", nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                Reason = table.Column<byte>(type: "smallint", nullable: false),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MealWaste", x => x.Id);
                table.ForeignKey(
                    name: "FK_MealWaste_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_MealWaste_MealBatches_MealBatchId",
                    column: x => x.MealBatchId,
                    principalSchema: "kit",
                    principalTable: "MealBatches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_KitchenDeliveries_KitchenId",
            schema: "kit",
            table: "KitchenDeliveries",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenDeliveries_Number",
            schema: "kit",
            table: "KitchenDeliveries",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_KitchenDeliveries_RequestId",
            schema: "kit",
            table: "KitchenDeliveries",
            column: "RequestId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenDeliveries_SourceIssueId",
            schema: "kit",
            table: "KitchenDeliveries",
            column: "SourceIssueId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_KitchenDeliveryLines_DeliveryId",
            schema: "kit",
            table: "KitchenDeliveryLines",
            column: "DeliveryId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenMaterialReturnLines_ReturnId",
            schema: "kit",
            table: "KitchenMaterialReturnLines",
            column: "ReturnId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenMaterialReturns_KitchenId",
            schema: "kit",
            table: "KitchenMaterialReturns",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenMaterialReturns_Number",
            schema: "kit",
            table: "KitchenMaterialReturns",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_KitchenStaff_EmployeeId",
            schema: "kit",
            table: "KitchenStaff",
            column: "EmployeeId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenStock_KitchenId_ProductId",
            schema: "kit",
            table: "KitchenStock",
            columns: new[] { "KitchenId", "ProductId" });

        migrationBuilder.CreateIndex(
            name: "IX_KitchenStockTransactions_KitchenId_ProductId_SourceBatchId_~",
            schema: "kit",
            table: "KitchenStockTransactions",
            columns: new[] { "KitchenId", "ProductId", "SourceBatchId", "WarehouseId" });

        migrationBuilder.CreateIndex(
            name: "IX_KitchenStockTransactions_ReversalOfTransactionId",
            schema: "kit",
            table: "KitchenStockTransactions",
            column: "ReversalOfTransactionId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenStockTransactions_SourceDocumentType_SourceDocumentId",
            schema: "kit",
            table: "KitchenStockTransactions",
            columns: new[] { "SourceDocumentType", "SourceDocumentId" });

        migrationBuilder.CreateIndex(
            name: "IX_MaterialRequestLines_RequestId",
            schema: "kit",
            table: "MaterialRequestLines",
            column: "RequestId");

        migrationBuilder.CreateIndex(
            name: "IX_MaterialRequests_KitchenId",
            schema: "kit",
            table: "MaterialRequests",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_MaterialRequests_Number",
            schema: "kit",
            table: "MaterialRequests",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MaterialRequests_SourcePlanId",
            schema: "kit",
            table: "MaterialRequests",
            column: "SourcePlanId");

        migrationBuilder.CreateIndex(
            name: "IX_MaterialWriteOffLines_WriteOffId",
            schema: "kit",
            table: "MaterialWriteOffLines",
            column: "WriteOffId");

        migrationBuilder.CreateIndex(
            name: "IX_MaterialWriteOffs_KitchenId",
            schema: "kit",
            table: "MaterialWriteOffs",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_MaterialWriteOffs_Number",
            schema: "kit",
            table: "MaterialWriteOffs",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MealBatches_KitchenId",
            schema: "kit",
            table: "MealBatches",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_MealBatches_MealId_UseByUtc",
            schema: "kit",
            table: "MealBatches",
            columns: new[] { "MealId", "UseByUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_MealBatches_ProductionOrderId",
            schema: "kit",
            table: "MealBatches",
            column: "ProductionOrderId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MealDistributionAllocations_MealBatchId",
            schema: "kit",
            table: "MealDistributionAllocations",
            column: "MealBatchId");

        migrationBuilder.CreateIndex(
            name: "IX_MealDistributionLines_BeneficiaryId",
            schema: "kit",
            table: "MealDistributionLines",
            column: "BeneficiaryId");

        migrationBuilder.CreateIndex(
            name: "IX_MealDistributionLines_DistributionId",
            schema: "kit",
            table: "MealDistributionLines",
            column: "DistributionId");

        migrationBuilder.CreateIndex(
            name: "IX_MealDistributionLines_DistributionId_Mode",
            schema: "kit",
            table: "MealDistributionLines",
            columns: new[] { "DistributionId", "Mode" });

        migrationBuilder.CreateIndex(
            name: "IX_MealDistributions_KitchenId",
            schema: "kit",
            table: "MealDistributions",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_MealDistributions_Number",
            schema: "kit",
            table: "MealDistributions",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Meals_Code",
            schema: "kit",
            table: "Meals",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MealTransactions_MealBatchId",
            schema: "kit",
            table: "MealTransactions",
            column: "MealBatchId");

        migrationBuilder.CreateIndex(
            name: "IX_MealTransactions_SourceDocumentType_SourceDocumentId",
            schema: "kit",
            table: "MealTransactions",
            columns: new[] { "SourceDocumentType", "SourceDocumentId" });

        migrationBuilder.CreateIndex(
            name: "IX_MealWaste_KitchenId",
            schema: "kit",
            table: "MealWaste",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_MealWaste_MealBatchId",
            schema: "kit",
            table: "MealWaste",
            column: "MealBatchId");

        migrationBuilder.CreateIndex(
            name: "IX_MealWaste_Number",
            schema: "kit",
            table: "MealWaste",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProductionConsumption_OrderId",
            schema: "kit",
            table: "ProductionConsumption",
            column: "OrderId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionOrderLines_OrderId",
            schema: "kit",
            table: "ProductionOrderLines",
            column: "OrderId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionOrders_KitchenId",
            schema: "kit",
            table: "ProductionOrders",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionOrders_MealId",
            schema: "kit",
            table: "ProductionOrders",
            column: "MealId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionOrders_Number",
            schema: "kit",
            table: "ProductionOrders",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_ProductionOrders_PlanLineId_Live",
            schema: "kit",
            table: "ProductionOrders",
            column: "PlanLineId",
            unique: true,
            filter: "\"PlanLineId\" IS NOT NULL AND \"Status\" <> 3");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionPlanLines_MealId",
            schema: "kit",
            table: "ProductionPlanLines",
            column: "MealId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionPlanLines_PlanId",
            schema: "kit",
            table: "ProductionPlanLines",
            column: "PlanId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionPlans_KitchenId",
            schema: "kit",
            table: "ProductionPlans",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionPlans_Number",
            schema: "kit",
            table: "ProductionPlans",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_RecipeIngredients_MealId_ProductId",
            schema: "kit",
            table: "RecipeIngredients",
            columns: new[] { "MealId", "ProductId" },
            unique: true,
            filter: "\"IsActive\"");

        // FR-TRX-003-equivalent immutability, mirroring N1/INV-FIX-5's own two-trigger
        // shape exactly (see StockTransactionConfiguration's/that migration's own doc
        // comments): a BEFORE UPDATE OR DELETE row trigger for ordinary DML, plus a
        // statement-level BEFORE TRUNCATE trigger reusing the identical function (it
        // references neither NEW nor OLD, so it is valid at both levels) - K1 ships both from
        // the start rather than adding the second one later, the way Inventory's own history
        // did. REVOKE is kept for a real least-privilege deployment role, even though the
        // local dev connection (a superuser/table owner) bypasses it - the trigger is what
        // actually enforces immutability here.
        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION kit.kitchen_stock_transactions_immutable() RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION 'kit.KitchenStockTransactions is insert-only; UPDATE and DELETE are not permitted.';
            END;
            $$ LANGUAGE plpgsql;
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_kitchen_stock_transactions_immutable
            BEFORE UPDATE OR DELETE ON kit."KitchenStockTransactions"
            FOR EACH ROW EXECUTE FUNCTION kit.kitchen_stock_transactions_immutable();
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_kitchen_stock_transactions_no_truncate
            BEFORE TRUNCATE ON kit."KitchenStockTransactions"
            FOR EACH STATEMENT EXECUTE FUNCTION kit.kitchen_stock_transactions_immutable();
            """);
        migrationBuilder.Sql(
            "REVOKE UPDATE, DELETE ON kit.\"KitchenStockTransactions\" FROM PUBLIC;");

        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION kit.meal_transactions_immutable() RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION 'kit.MealTransactions is insert-only; UPDATE and DELETE are not permitted.';
            END;
            $$ LANGUAGE plpgsql;
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_meal_transactions_immutable
            BEFORE UPDATE OR DELETE ON kit."MealTransactions"
            FOR EACH ROW EXECUTE FUNCTION kit.meal_transactions_immutable();
            """);
        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_meal_transactions_no_truncate
            BEFORE TRUNCATE ON kit."MealTransactions"
            FOR EACH STATEMENT EXECUTE FUNCTION kit.meal_transactions_immutable();
            """);
        migrationBuilder.Sql(
            "REVOKE UPDATE, DELETE ON kit.\"MealTransactions\" FROM PUBLIC;");

        // Plan §1's own sequence list, plus meal_code (MEAL_0001, K3) - not gapless, matching
        // Inventory's own DocumentNumbering.NextAsync doc comment verbatim: a sequence trades
        // gaplessness for never serialising two concurrent creations behind one another, and
        // no plan text requires gapless numbering.
        migrationBuilder.Sql("CREATE SEQUENCE kit.kmr_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("CREATE SEQUENCE kit.kdl_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("CREATE SEQUENCE kit.kmw_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("CREATE SEQUENCE kit.kpl_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("CREATE SEQUENCE kit.kpo_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("CREATE SEQUENCE kit.kmd_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("CREATE SEQUENCE kit.kmx_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("CREATE SEQUENCE kit.krt_number_seq AS bigint START WITH 1 INCREMENT BY 1;");
        migrationBuilder.Sql("CREATE SEQUENCE kit.meal_code_seq AS bigint START WITH 1 INCREMENT BY 1;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS kit.meal_code_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS kit.krt_number_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS kit.kmx_number_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS kit.kmd_number_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS kit.kpo_number_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS kit.kpl_number_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS kit.kmw_number_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS kit.kdl_number_seq;");
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS kit.kmr_number_seq;");

        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_meal_transactions_no_truncate ON kit.\"MealTransactions\";");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_meal_transactions_immutable ON kit.\"MealTransactions\";");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS kit.meal_transactions_immutable();");

        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_kitchen_stock_transactions_no_truncate ON kit.\"KitchenStockTransactions\";");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_kitchen_stock_transactions_immutable ON kit.\"KitchenStockTransactions\";");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS kit.kitchen_stock_transactions_immutable();");

        migrationBuilder.DropTable(
            name: "KitchenDeliveryLines",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "KitchenMaterialReturnLines",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "KitchenStaff",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "KitchenStock",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "KitchenStockTransactions",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "MaterialRequestLines",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "MaterialWriteOffLines",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "MealDistributionAllocations",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "MealTransactions",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "MealWaste",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionConsumption",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionOrderLines",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "RecipeIngredients",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "KitchenDeliveries",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "KitchenMaterialReturns",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "MaterialWriteOffs",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "MealDistributionLines",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "MealBatches",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "MaterialRequests",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "MealDistributions",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionOrders",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionPlanLines",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "Meals",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionPlans",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "Kitchens",
            schema: "kit");
    }
}
