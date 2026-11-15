using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class KV2Schema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_MaterialRequests_ProductionExtras_SourceExtraId",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropForeignKey(
            name: "FK_MealBatches_ProductionOrders_ProductionOrderId",
            schema: "kit",
            table: "MealBatches");

        migrationBuilder.DropForeignKey(
            name: "FK_MealDistributionLines_MealDistributions_DistributionId_Mode",
            schema: "kit",
            table: "MealDistributionLines");

        migrationBuilder.DropForeignKey(
            name: "FK_ProductionExtras_ProductionOrders_ProductionOrderId",
            schema: "kit",
            table: "ProductionExtras");

        migrationBuilder.DropForeignKey(
            name: "FK_ProductionExtras_ProductionPlans_PlanId",
            schema: "kit",
            table: "ProductionExtras");

        migrationBuilder.DropForeignKey(
            name: "FK_ProductionExtras_Seasons_SeasonId",
            schema: "kit",
            table: "ProductionExtras");

        migrationBuilder.DropTable(
            name: "KitchenDeliveryLines",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "KitchenMaterialReturnLines",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "KitchenStock",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "KitchenStockTransactions",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionConsumption",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionOrderLines",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionOrderPurchaseShares",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionOrderRequests",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionOrderStatusHistory",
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
            name: "ProductionOrders",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionPlanLines",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionPlans",
            schema: "kit");

        migrationBuilder.DropIndex(
            name: "IX_ProductionExtras_SeasonId",
            schema: "kit",
            table: "ProductionExtras");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_MealDistributions_Id_Mode",
            schema: "kit",
            table: "MealDistributions");

        migrationBuilder.DropIndex(
            name: "IX_MealDistributionLines_DistributionId_Mode",
            schema: "kit",
            table: "MealDistributionLines");

        migrationBuilder.DropCheckConstraint(
            name: "CK_MealDistributionLines_BeneficiaryId",
            schema: "kit",
            table: "MealDistributionLines");

        migrationBuilder.DropPrimaryKey(
            name: "PK_MealDistributionAllocations",
            schema: "kit",
            table: "MealDistributionAllocations");

        migrationBuilder.DropIndex(
            name: "IX_MealBatches_ProductionOrderId",
            schema: "kit",
            table: "MealBatches");

        migrationBuilder.DropCheckConstraint(
            name: "CK_MealBatches_RemainingQty",
            schema: "kit",
            table: "MealBatches");

        migrationBuilder.DropIndex(
            name: "IX_MaterialWriteOffLines_WriteOffId",
            schema: "kit",
            table: "MaterialWriteOffLines");

        migrationBuilder.DropIndex(
            name: "IX_MaterialRequests_SourcePlanId_Live",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropIndex(
            name: "UX_MaterialRequests_SourceExtra_Live",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropIndex(
            name: "IX_MaterialRequestLines_ExtraId",
            schema: "kit",
            table: "MaterialRequestLines");

        migrationBuilder.DropIndex(
            name: "IX_MaterialRequestLines_RequestId",
            schema: "kit",
            table: "MaterialRequestLines");

        migrationBuilder.DropColumn(
            name: "YieldServings",
            schema: "kit",
            table: "Meals");

        migrationBuilder.DropColumn(
            name: "Mode",
            schema: "kit",
            table: "MealDistributionLines");

        migrationBuilder.DropColumn(
            name: "IsPartiallyValued",
            schema: "kit",
            table: "MealBatches");

        migrationBuilder.DropColumn(
            name: "ProductId",
            schema: "kit",
            table: "MaterialWriteOffLines");

        migrationBuilder.DropColumn(
            name: "SourceBatchId",
            schema: "kit",
            table: "MaterialWriteOffLines");

        migrationBuilder.DropColumn(
            name: "Purpose",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.RenameColumn(
            name: "ProductionOrderLineId",
            schema: "kit",
            table: "ProductionExtras",
            newName: "ProductionLineIngredientId");

        migrationBuilder.RenameColumn(
            name: "ProductionOrderId",
            schema: "kit",
            table: "ProductionExtras",
            newName: "ProductionLineId");

        migrationBuilder.RenameIndex(
            name: "IX_ProductionExtras_ProductionOrderId",
            schema: "kit",
            table: "ProductionExtras",
            newName: "IX_ProductionExtras_ProductionLineId");

        migrationBuilder.RenameColumn(
            name: "SponsorSupplierId",
            schema: "kit",
            table: "Meals",
            newName: "CategoryId");

        migrationBuilder.RenameIndex(
            name: "IX_Meals_SponsorSupplierId",
            schema: "kit",
            table: "Meals",
            newName: "IX_Meals_CategoryId");

        migrationBuilder.RenameColumn(
            name: "Date",
            schema: "kit",
            table: "MealDistributions",
            newName: "PlannedDate");

        migrationBuilder.RenameColumn(
            name: "Qty",
            schema: "kit",
            table: "MealDistributionLines",
            newName: "RequestedQty");

        migrationBuilder.RenameColumn(
            name: "ProductionOrderId",
            schema: "kit",
            table: "MealBatches",
            newName: "RequestId");

        migrationBuilder.RenameColumn(
            name: "WarehouseId",
            schema: "kit",
            table: "MaterialWriteOffLines",
            newName: "ItemId");

        migrationBuilder.RenameColumn(
            name: "Quantity",
            schema: "kit",
            table: "MaterialWriteOffLines",
            newName: "Qty");

        migrationBuilder.RenameColumn(
            name: "SourcePurchaseOrderId",
            schema: "kit",
            table: "MaterialRequests",
            newName: "TransferDocumentId");

        migrationBuilder.RenameColumn(
            name: "SourcePlanId",
            schema: "kit",
            table: "MaterialRequests",
            newName: "LineId");

        migrationBuilder.RenameColumn(
            name: "SourceExtraId",
            schema: "kit",
            table: "MaterialRequests",
            newName: "ExtraId");

        migrationBuilder.RenameIndex(
            name: "IX_MaterialRequests_SourcePurchaseOrderId",
            schema: "kit",
            table: "MaterialRequests",
            newName: "IX_MaterialRequests_TransferDocumentId");

        migrationBuilder.RenameIndex(
            name: "IX_MaterialRequests_SourcePlanId",
            schema: "kit",
            table: "MaterialRequests",
            newName: "IX_MaterialRequests_LineId");

        migrationBuilder.RenameColumn(
            name: "ProductId",
            schema: "kit",
            table: "MaterialRequestLines",
            newName: "ItemId");

        migrationBuilder.RenameColumn(
            name: "IssuedQty",
            schema: "kit",
            table: "MaterialRequestLines",
            newName: "ReceivedQty");

        migrationBuilder.RenameColumn(
            name: "ExtraId",
            schema: "kit",
            table: "MaterialRequestLines",
            newName: "TransferLineId");

        migrationBuilder.AddColumn<string>(
            name: "CancelReason",
            schema: "kit",
            table: "Seasons",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CarryOverToSeasonId",
            schema: "kit",
            table: "Seasons",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Description",
            schema: "kit",
            table: "Seasons",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsStale",
            schema: "kit",
            table: "SeasonReportSnapshots",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AlterColumn<Guid>(
            name: "SeasonId",
            schema: "kit",
            table: "MealWaste",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.AlterColumn<int>(
            name: "Quantity",
            schema: "kit",
            table: "MealWaste",
            type: "integer",
            nullable: false,
            oldClrType: typeof(decimal),
            oldType: "numeric(18,3)",
            oldPrecision: 18,
            oldScale: 3);

        migrationBuilder.AddColumn<Guid>(
            name: "ProductionLineId",
            schema: "kit",
            table: "MealWaste",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SourceDistributionId",
            schema: "kit",
            table: "MealWaste",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "ProductionLineId",
            schema: "kit",
            table: "MealTransactions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Description",
            schema: "kit",
            table: "Meals",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<byte>(
            name: "ShelfLifeUnit",
            schema: "kit",
            table: "Meals",
            type: "smallint",
            nullable: false,
            defaultValue: (byte)1);

        migrationBuilder.AddColumn<string>(
            name: "UnitLabel",
            schema: "kit",
            table: "Meals",
            type: "character varying(50)",
            maxLength: 50,
            nullable: false,
            defaultValue: "وجبة");

        migrationBuilder.AlterColumn<Guid>(
            name: "SeasonId",
            schema: "kit",
            table: "MealDistributions",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "ActualDate",
            schema: "kit",
            table: "MealDistributions",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "CancelReason",
            schema: "kit",
            table: "MealDistributions",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "DestinationId",
            schema: "kit",
            table: "MealDistributions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "DestinationNameCopy",
            schema: "kit",
            table: "MealDistributions",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "DispatchedAtUtc",
            schema: "kit",
            table: "MealDistributions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "EmployeeId",
            schema: "kit",
            table: "MealDistributions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<byte>(
            name: "Method",
            schema: "kit",
            table: "MealDistributions",
            type: "smallint",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.AddColumn<Guid>(
            name: "ProofFileId",
            schema: "kit",
            table: "MealDistributions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ProofFileName",
            schema: "kit",
            table: "MealDistributions",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ReceiverName",
            schema: "kit",
            table: "MealDistributions",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ShortfallReason",
            schema: "kit",
            table: "MealDistributions",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "DeliveredQty",
            schema: "kit",
            table: "MealDistributionLines",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "DispatchedQty",
            schema: "kit",
            table: "MealDistributionLines",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<Guid>(
            name: "OverrideBatchId",
            schema: "kit",
            table: "MealDistributionLines",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "Id",
            schema: "kit",
            table: "MealDistributionAllocations",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "DistributionId",
            schema: "kit",
            table: "MealDistributionAllocations",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AlterColumn<Guid>(
            name: "SeasonId",
            schema: "kit",
            table: "MealBatches",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.AlterColumn<int>(
            name: "RemainingQty",
            schema: "kit",
            table: "MealBatches",
            type: "integer",
            nullable: false,
            oldClrType: typeof(decimal),
            oldType: "numeric(18,3)",
            oldPrecision: 18,
            oldScale: 3);

        migrationBuilder.AlterColumn<int>(
            name: "ProducedQty",
            schema: "kit",
            table: "MealBatches",
            type: "integer",
            nullable: false,
            oldClrType: typeof(decimal),
            oldType: "numeric(18,3)",
            oldPrecision: 18,
            oldScale: 3);

        migrationBuilder.AddColumn<string>(
            name: "Number",
            schema: "kit",
            table: "MealBatches",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<Guid>(
            name: "ProductionLineId",
            schema: "kit",
            table: "MealBatches",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "ProductionRunId",
            schema: "kit",
            table: "MealBatches",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AlterColumn<Guid>(
            name: "SeasonId",
            schema: "kit",
            table: "MaterialWriteOffs",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ConfirmedAtUtc",
            schema: "kit",
            table: "MaterialWriteOffs",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "LineId",
            schema: "kit",
            table: "MaterialWriteOffs",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Notes",
            schema: "kit",
            table: "MaterialWriteOffs",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SaDocumentId",
            schema: "kit",
            table: "MaterialWriteOffs",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SaDocumentNumber",
            schema: "kit",
            table: "MaterialWriteOffs",
            type: "character varying(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "Value",
            schema: "kit",
            table: "MaterialWriteOffLines",
            type: "numeric(18,2)",
            precision: 18,
            scale: 2,
            nullable: true);

        migrationBuilder.AlterColumn<Guid>(
            name: "SeasonId",
            schema: "kit",
            table: "MaterialRequests",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Notes",
            schema: "kit",
            table: "MaterialRequests",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SourceWarehouseId",
            schema: "kit",
            table: "MaterialRequests",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<DateTime>(
            name: "SubmittedAtUtc",
            schema: "kit",
            table: "MaterialRequests",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TransferDocumentNumber",
            schema: "kit",
            table: "MaterialRequests",
            type: "character varying(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "StoreWarehouseId",
            schema: "kit",
            table: "Kitchens",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddPrimaryKey(
            name: "PK_MealDistributionAllocations",
            schema: "kit",
            table: "MealDistributionAllocations",
            column: "Id");

        migrationBuilder.CreateTable(
            name: "DeletionLog",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                SeasonId = table.Column<Guid>(type: "uuid", nullable: true),
                Entity = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                EntityId = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                SnapshotJson = table.Column<string>(type: "jsonb", nullable: false),
                CancelledInvDocs = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                RowCount = table.Column<int>(type: "integer", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_DeletionLog", x => x.Id));

        migrationBuilder.CreateTable(
            name: "DistributionDestinations",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Type = table.Column<byte>(type: "smallint", nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false, collation: "ar_eg_icu"),
                Address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                Contact = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DistributionDestinations", x => x.Id);
                table.CheckConstraint("CK_DistributionDestinations_Type", "\"Type\" BETWEEN 1 AND 5");
            });

        migrationBuilder.CreateTable(
            name: "MealCategories",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_MealCategories", x => x.Id));

        migrationBuilder.CreateTable(
            name: "ProductionRequests",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                SponsorSupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                RequestedOn = table.Column<DateOnly>(type: "date", nullable: false),
                PeriodFrom = table.Column<DateOnly>(type: "date", nullable: true),
                PeriodTo = table.Column<DateOnly>(type: "date", nullable: true),
                ResponsibleEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                CreatedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionRequests", x => x.Id);
                table.CheckConstraint("CK_ProductionRequests_Period", "\"PeriodTo\" IS NULL OR \"PeriodFrom\" IS NULL OR \"PeriodTo\" >= \"PeriodFrom\"");
                table.ForeignKey(
                    name: "FK_ProductionRequests_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductionRequests_Seasons_SeasonId",
                    column: x => x.SeasonId,
                    principalSchema: "kit",
                    principalTable: "Seasons",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "RecipeVersions",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                MealId = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                Version = table.Column<int>(type: "integer", nullable: false),
                Mode = table.Column<byte>(type: "smallint", nullable: false),
                YieldServings = table.Column<int>(type: "integer", nullable: false),
                IsFrozen = table.Column<bool>(type: "boolean", nullable: false),
                FrozenAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecipeVersions", x => x.Id);
                table.CheckConstraint("CK_RecipeVersions_Mode", "\"Mode\" BETWEEN 1 AND 2");
                table.CheckConstraint("CK_RecipeVersions_Yield", "\"YieldServings\" > 0 AND (\"Mode\" = 2 OR \"YieldServings\" = 1)");
                table.ForeignKey(
                    name: "FK_RecipeVersions_Meals_MealId",
                    column: x => x.MealId,
                    principalSchema: "kit",
                    principalTable: "Meals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "SeasonMealPlans",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                MealId = table.Column<Guid>(type: "uuid", nullable: false),
                Target = table.Column<int>(type: "integer", nullable: true),
                IsAuto = table.Column<bool>(type: "boolean", nullable: false),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SeasonMealPlans", x => x.Id);
                table.CheckConstraint("CK_SeasonMealPlans_Target", "\"Target\" IS NULL OR \"Target\" > 0");
                table.ForeignKey(
                    name: "FK_SeasonMealPlans_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SeasonMealPlans_Meals_MealId",
                    column: x => x.MealId,
                    principalSchema: "kit",
                    principalTable: "Meals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SeasonMealPlans_Seasons_SeasonId",
                    column: x => x.SeasonId,
                    principalSchema: "kit",
                    principalTable: "Seasons",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "RecipeVersionIngredients",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                VersionId = table.Column<Guid>(type: "uuid", nullable: false),
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                UomId = table.Column<Guid>(type: "uuid", nullable: false),
                ConversionFactor = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                Qty = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                Notes = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecipeVersionIngredients", x => x.Id);
                table.CheckConstraint("CK_RecipeVersionIngredients_Qty", "\"Qty\" > 0 AND \"ConversionFactor\" > 0");
                table.ForeignKey(
                    name: "FK_RecipeVersionIngredients_RecipeVersions_VersionId",
                    column: x => x.VersionId,
                    principalSchema: "kit",
                    principalTable: "RecipeVersions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "OperationalPlans",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                MealPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                MealId = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                PlannedQty = table.Column<int>(type: "integer", nullable: false),
                FromDate = table.Column<DateOnly>(type: "date", nullable: false),
                ToDate = table.Column<DateOnly>(type: "date", nullable: false),
                Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                EndedOn = table.Column<DateOnly>(type: "date", nullable: true),
                MissedQty = table.Column<int>(type: "integer", nullable: true),
                MissedReason = table.Column<byte>(type: "smallint", nullable: true),
                MissedReasonText = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OperationalPlans", x => x.Id);
                table.CheckConstraint("CK_OperationalPlans_Dates", "\"ToDate\" >= \"FromDate\"");
                table.CheckConstraint("CK_OperationalPlans_MissedReason", "\"MissedReason\" IS NULL OR \"MissedReason\" BETWEEN 1 AND 9");
                table.CheckConstraint("CK_OperationalPlans_Qty", "\"PlannedQty\" > 0");
                table.CheckConstraint("CK_OperationalPlans_Status", "\"Status\" BETWEEN 1 AND 6");
                table.ForeignKey(
                    name: "FK_OperationalPlans_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_OperationalPlans_SeasonMealPlans_MealPlanId",
                    column: x => x.MealPlanId,
                    principalSchema: "kit",
                    principalTable: "SeasonMealPlans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_OperationalPlans_Seasons_SeasonId",
                    column: x => x.SeasonId,
                    principalSchema: "kit",
                    principalTable: "Seasons",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "SeasonMealPlanHistory",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                MealPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                OldTarget = table.Column<int>(type: "integer", nullable: true),
                NewTarget = table.Column<int>(type: "integer", nullable: true),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SeasonMealPlanHistory", x => x.Id);
                table.ForeignKey(
                    name: "FK_SeasonMealPlanHistory_SeasonMealPlans_MealPlanId",
                    column: x => x.MealPlanId,
                    principalSchema: "kit",
                    principalTable: "SeasonMealPlans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "OperationalPlanHistory",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                PlanId = table.Column<Guid>(type: "uuid", nullable: false),
                FromStatus = table.Column<byte>(type: "smallint", nullable: true),
                ToStatus = table.Column<byte>(type: "smallint", nullable: false),
                Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OperationalPlanHistory", x => x.Id);
                table.ForeignKey(
                    name: "FK_OperationalPlanHistory_OperationalPlans_PlanId",
                    column: x => x.PlanId,
                    principalSchema: "kit",
                    principalTable: "OperationalPlans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProductionLines",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                MealId = table.Column<Guid>(type: "uuid", nullable: false),
                MealPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                OperationalPlanId = table.Column<Guid>(type: "uuid", nullable: true),
                SponsorSupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                RecipeVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                PlannedServings = table.Column<int>(type: "integer", nullable: false),
                PlannedDate = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                ClosedReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                EstCost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                EstPerServing = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                EstReadyDate = table.Column<DateOnly>(type: "date", nullable: true),
                ApprovedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ProducedServings = table.Column<int>(type: "integer", nullable: false),
                RunCount = table.Column<int>(type: "integer", nullable: false),
                FirstRunAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                LastRunAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ClosedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionLines", x => x.Id);
                table.CheckConstraint("CK_ProductionLines_Servings", "\"PlannedServings\" > 0 AND \"ProducedServings\" >= 0");
                table.CheckConstraint("CK_ProductionLines_Status", "\"Status\" BETWEEN 1 AND 10");
                table.ForeignKey(
                    name: "FK_ProductionLines_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductionLines_Meals_MealId",
                    column: x => x.MealId,
                    principalSchema: "kit",
                    principalTable: "Meals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductionLines_OperationalPlans_OperationalPlanId",
                    column: x => x.OperationalPlanId,
                    principalSchema: "kit",
                    principalTable: "OperationalPlans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductionLines_ProductionRequests_RequestId",
                    column: x => x.RequestId,
                    principalSchema: "kit",
                    principalTable: "ProductionRequests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductionLines_RecipeVersions_RecipeVersionId",
                    column: x => x.RecipeVersionId,
                    principalSchema: "kit",
                    principalTable: "RecipeVersions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductionLines_SeasonMealPlans_MealPlanId",
                    column: x => x.MealPlanId,
                    principalSchema: "kit",
                    principalTable: "SeasonMealPlans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductionLines_Seasons_SeasonId",
                    column: x => x.SeasonId,
                    principalSchema: "kit",
                    principalTable: "Seasons",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "KitchenReturns",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                LineId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetWarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                TransferDocumentId = table.Column<Guid>(type: "uuid", nullable: true),
                TransferDocumentNumber = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                ConfirmedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                ConfirmedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_KitchenReturns", x => x.Id);
                table.ForeignKey(
                    name: "FK_KitchenReturns_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_KitchenReturns_ProductionLines_LineId",
                    column: x => x.LineId,
                    principalSchema: "kit",
                    principalTable: "ProductionLines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_KitchenReturns_Seasons_SeasonId",
                    column: x => x.SeasonId,
                    principalSchema: "kit",
                    principalTable: "Seasons",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "LineMaterialMovements",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                LineId = table.Column<Guid>(type: "uuid", nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                Qty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                Value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                InvDocumentId = table.Column<Guid>(type: "uuid", nullable: true),
                InvDocumentNumber = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                SourceId = table.Column<Guid>(type: "uuid", nullable: true),
                SourceType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LineMaterialMovements", x => x.Id);
                table.CheckConstraint("CK_LineMaterialMovements_Kind", "\"Kind\" BETWEEN 1 AND 6");
                table.CheckConstraint("CK_LineMaterialMovements_Qty", "\"Qty\" > 0");
                table.ForeignKey(
                    name: "FK_LineMaterialMovements_ProductionLines_LineId",
                    column: x => x.LineId,
                    principalSchema: "kit",
                    principalTable: "ProductionLines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "LineSnapshots",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                LineId = table.Column<Guid>(type: "uuid", nullable: false),
                Json = table.Column<string>(type: "jsonb", nullable: false),
                FrozenAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LineSnapshots", x => x.Id);
                table.ForeignKey(
                    name: "FK_LineSnapshots_ProductionLines_LineId",
                    column: x => x.LineId,
                    principalSchema: "kit",
                    principalTable: "ProductionLines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProductionLineIngredients",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                LineId = table.Column<Guid>(type: "uuid", nullable: false),
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                PlannedPerServing = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                PlannedTotal = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                IsExtra = table.Column<bool>(type: "boolean", nullable: false),
                ExtraId = table.Column<Guid>(type: "uuid", nullable: true),
                ChargeToOverhead = table.Column<bool>(type: "boolean", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionLineIngredients", x => x.Id);
                table.CheckConstraint("CK_ProductionLineIngredients_Qty", "\"PlannedTotal\" > 0");
                table.ForeignKey(
                    name: "FK_ProductionLineIngredients_ProductionLines_LineId",
                    column: x => x.LineId,
                    principalSchema: "kit",
                    principalTable: "ProductionLines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProductionLineStatusHistory",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                LineId = table.Column<Guid>(type: "uuid", nullable: false),
                FromStatus = table.Column<byte>(type: "smallint", nullable: true),
                ToStatus = table.Column<byte>(type: "smallint", nullable: false),
                Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionLineStatusHistory", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProductionLineStatusHistory_ProductionLines_LineId",
                    column: x => x.LineId,
                    principalSchema: "kit",
                    principalTable: "ProductionLines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProductionRuns",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                LineId = table.Column<Guid>(type: "uuid", nullable: false),
                KitchenId = table.Column<Guid>(type: "uuid", nullable: false),
                SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                RunDate = table.Column<DateOnly>(type: "date", nullable: false),
                StartAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                EndAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Servings = table.Column<int>(type: "integer", nullable: false),
                Cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                WasteCost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                SiDocumentId = table.Column<Guid>(type: "uuid", nullable: true),
                SiDocumentNumber = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                SaDocumentId = table.Column<Guid>(type: "uuid", nullable: true),
                SaDocumentNumber = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                BatchId = table.Column<Guid>(type: "uuid", nullable: true),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionRuns", x => x.Id);
                table.CheckConstraint("CK_ProductionRuns_Servings", "\"Servings\" > 0");
                table.CheckConstraint("CK_ProductionRuns_Times", "\"EndAtUtc\" > \"StartAtUtc\"");
                table.ForeignKey(
                    name: "FK_ProductionRuns_Kitchens_KitchenId",
                    column: x => x.KitchenId,
                    principalSchema: "kit",
                    principalTable: "Kitchens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductionRuns_ProductionLines_LineId",
                    column: x => x.LineId,
                    principalSchema: "kit",
                    principalTable: "ProductionLines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProductionRuns_Seasons_SeasonId",
                    column: x => x.SeasonId,
                    principalSchema: "kit",
                    principalTable: "Seasons",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "KitchenReturnLines",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ReturnId = table.Column<Guid>(type: "uuid", nullable: false),
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                Qty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                Value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_KitchenReturnLines", x => x.Id);
                table.CheckConstraint("CK_KitchenReturnLines_Qty", "\"Qty\" > 0");
                table.ForeignKey(
                    name: "FK_KitchenReturnLines_KitchenReturns_ReturnId",
                    column: x => x.ReturnId,
                    principalSchema: "kit",
                    principalTable: "KitchenReturns",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProductionRunLines",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                RunId = table.Column<Guid>(type: "uuid", nullable: false),
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                Planned = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                Consumed = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                Wasted = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                Rate = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                FromShared = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                VarianceReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductionRunLines", x => x.Id);
                table.CheckConstraint("CK_ProductionRunLines_Qty", "\"Consumed\" >= 0 AND \"Wasted\" >= 0 AND \"FromShared\" >= 0");
                table.ForeignKey(
                    name: "FK_ProductionRunLines_ProductionRuns_RunId",
                    column: x => x.RunId,
                    principalSchema: "kit",
                    principalTable: "ProductionRuns",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Seasons_CarryOverToSeasonId",
            schema: "kit",
            table: "Seasons",
            column: "CarryOverToSeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_MealWaste_ProductionLineId",
            schema: "kit",
            table: "MealWaste",
            column: "ProductionLineId");

        migrationBuilder.CreateIndex(
            name: "IX_MealWaste_SourceDistributionId",
            schema: "kit",
            table: "MealWaste",
            column: "SourceDistributionId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_MealWaste_Qty",
            schema: "kit",
            table: "MealWaste",
            sql: "\"Quantity\" > 0");

        migrationBuilder.CreateIndex(
            name: "IX_MealTransactions_ProductionLineId",
            schema: "kit",
            table: "MealTransactions",
            column: "ProductionLineId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Meals_ShelfLife",
            schema: "kit",
            table: "Meals",
            sql: "\"ShelfLifeHours\" > 0");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Meals_ShelfLifeUnit",
            schema: "kit",
            table: "Meals",
            sql: "\"ShelfLifeUnit\" BETWEEN 1 AND 2");

        migrationBuilder.CreateIndex(
            name: "IX_MealDistributions_DestinationId",
            schema: "kit",
            table: "MealDistributions",
            column: "DestinationId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_MealDistributions_Destination",
            schema: "kit",
            table: "MealDistributions",
            sql: "\"Mode\" <> 3 OR \"DestinationNameCopy\" IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "CK_MealDistributions_Mode",
            schema: "kit",
            table: "MealDistributions",
            sql: "\"Mode\" BETWEEN 1 AND 3");

        migrationBuilder.AddCheckConstraint(
            name: "CK_MealDistributions_Status",
            schema: "kit",
            table: "MealDistributions",
            sql: "\"Status\" BETWEEN 1 AND 5");

        migrationBuilder.CreateIndex(
            name: "IX_MealDistributionLines_MealId",
            schema: "kit",
            table: "MealDistributionLines",
            column: "MealId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_MealDistributionLines_Qty",
            schema: "kit",
            table: "MealDistributionLines",
            sql: "\"RequestedQty\" > 0 AND \"DispatchedQty\" >= 0 AND (\"DeliveredQty\" IS NULL OR \"DeliveredQty\" BETWEEN 0 AND \"DispatchedQty\")");

        migrationBuilder.CreateIndex(
            name: "IX_MealDistributionAllocations_DistributionId",
            schema: "kit",
            table: "MealDistributionAllocations",
            column: "DistributionId");

        migrationBuilder.CreateIndex(
            name: "IX_MealDistributionAllocations_LineId",
            schema: "kit",
            table: "MealDistributionAllocations",
            column: "LineId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_MealDistributionAllocations_Qty",
            schema: "kit",
            table: "MealDistributionAllocations",
            sql: "\"Qty\" > 0");

        migrationBuilder.CreateIndex(
            name: "IX_MealBatches_Number",
            schema: "kit",
            table: "MealBatches",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MealBatches_ProductionLineId",
            schema: "kit",
            table: "MealBatches",
            column: "ProductionLineId");

        migrationBuilder.CreateIndex(
            name: "IX_MealBatches_ProductionRunId",
            schema: "kit",
            table: "MealBatches",
            column: "ProductionRunId",
            unique: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_MealBatches_Qty",
            schema: "kit",
            table: "MealBatches",
            sql: "\"ProducedQty\" > 0 AND \"RemainingQty\" >= 0 AND \"RemainingQty\" <= \"ProducedQty\"");

        migrationBuilder.CreateIndex(
            name: "IX_MaterialWriteOffs_LineId",
            schema: "kit",
            table: "MaterialWriteOffs",
            column: "LineId");

        migrationBuilder.CreateIndex(
            name: "IX_MaterialWriteOffLines_WriteOffId_ItemId",
            schema: "kit",
            table: "MaterialWriteOffLines",
            columns: new[] { "WriteOffId", "ItemId" },
            unique: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_MaterialWriteOffLines_Qty",
            schema: "kit",
            table: "MaterialWriteOffLines",
            sql: "\"Qty\" > 0");

        migrationBuilder.CreateIndex(
            name: "IX_MaterialRequests_ExtraId",
            schema: "kit",
            table: "MaterialRequests",
            column: "ExtraId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_MaterialRequests_Status",
            schema: "kit",
            table: "MaterialRequests",
            sql: "\"Status\" BETWEEN 1 AND 7");

        migrationBuilder.CreateIndex(
            name: "IX_MaterialRequestLines_RequestId_ItemId",
            schema: "kit",
            table: "MaterialRequestLines",
            columns: new[] { "RequestId", "ItemId" },
            unique: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_MaterialRequestLines_Qty",
            schema: "kit",
            table: "MaterialRequestLines",
            sql: "\"RequestedQty\" > 0 AND \"ReceivedQty\" >= 0");

        migrationBuilder.CreateIndex(
            name: "IX_Kitchens_StoreWarehouseId",
            schema: "kit",
            table: "Kitchens",
            column: "StoreWarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_DeletionLog_AtUtc",
            schema: "kit",
            table: "DeletionLog",
            column: "AtUtc");

        migrationBuilder.CreateIndex(
            name: "IX_DeletionLog_Entity_EntityId",
            schema: "kit",
            table: "DeletionLog",
            columns: new[] { "Entity", "EntityId" });

        migrationBuilder.CreateIndex(
            name: "IX_DeletionLog_KitchenId",
            schema: "kit",
            table: "DeletionLog",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenReturnLines_ReturnId_ItemId",
            schema: "kit",
            table: "KitchenReturnLines",
            columns: new[] { "ReturnId", "ItemId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_KitchenReturns_KitchenId",
            schema: "kit",
            table: "KitchenReturns",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenReturns_LineId",
            schema: "kit",
            table: "KitchenReturns",
            column: "LineId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenReturns_Number",
            schema: "kit",
            table: "KitchenReturns",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_KitchenReturns_SeasonId",
            schema: "kit",
            table: "KitchenReturns",
            column: "SeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_KitchenReturns_TransferDocumentId",
            schema: "kit",
            table: "KitchenReturns",
            column: "TransferDocumentId");

        migrationBuilder.CreateIndex(
            name: "IX_LineMaterialMovements_InvDocumentId",
            schema: "kit",
            table: "LineMaterialMovements",
            column: "InvDocumentId");

        migrationBuilder.CreateIndex(
            name: "IX_LineMaterialMovements_KitchenId_ItemId",
            schema: "kit",
            table: "LineMaterialMovements",
            columns: new[] { "KitchenId", "ItemId" });

        migrationBuilder.CreateIndex(
            name: "IX_LineMaterialMovements_LineId_ItemId",
            schema: "kit",
            table: "LineMaterialMovements",
            columns: new[] { "LineId", "ItemId" });

        migrationBuilder.CreateIndex(
            name: "IX_LineMaterialMovements_SourceType_SourceId",
            schema: "kit",
            table: "LineMaterialMovements",
            columns: new[] { "SourceType", "SourceId" });

        migrationBuilder.CreateIndex(
            name: "IX_LineSnapshots_LineId",
            schema: "kit",
            table: "LineSnapshots",
            column: "LineId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MealCategories_NameAr",
            schema: "kit",
            table: "MealCategories",
            column: "NameAr",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_OperationalPlanHistory_PlanId",
            schema: "kit",
            table: "OperationalPlanHistory",
            column: "PlanId");

        migrationBuilder.CreateIndex(
            name: "IX_OperationalPlans_KitchenId",
            schema: "kit",
            table: "OperationalPlans",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_OperationalPlans_MealPlanId",
            schema: "kit",
            table: "OperationalPlans",
            column: "MealPlanId");

        migrationBuilder.CreateIndex(
            name: "IX_OperationalPlans_Number",
            schema: "kit",
            table: "OperationalPlans",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_OperationalPlans_SeasonId",
            schema: "kit",
            table: "OperationalPlans",
            column: "SeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_OperationalPlans_Status_ToDate",
            schema: "kit",
            table: "OperationalPlans",
            columns: new[] { "Status", "ToDate" });

        migrationBuilder.CreateIndex(
            name: "IX_ProductionLineIngredients_ExtraId",
            schema: "kit",
            table: "ProductionLineIngredients",
            column: "ExtraId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionLineIngredients_LineId",
            schema: "kit",
            table: "ProductionLineIngredients",
            column: "LineId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionLines_KitchenId",
            schema: "kit",
            table: "ProductionLines",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionLines_MealId",
            schema: "kit",
            table: "ProductionLines",
            column: "MealId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionLines_MealPlanId",
            schema: "kit",
            table: "ProductionLines",
            column: "MealPlanId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionLines_Number",
            schema: "kit",
            table: "ProductionLines",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProductionLines_OperationalPlanId",
            schema: "kit",
            table: "ProductionLines",
            column: "OperationalPlanId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionLines_RecipeVersionId",
            schema: "kit",
            table: "ProductionLines",
            column: "RecipeVersionId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionLines_RequestId",
            schema: "kit",
            table: "ProductionLines",
            column: "RequestId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionLines_SeasonId",
            schema: "kit",
            table: "ProductionLines",
            column: "SeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionLines_SponsorSupplierId",
            schema: "kit",
            table: "ProductionLines",
            column: "SponsorSupplierId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionLines_Status_PlannedDate",
            schema: "kit",
            table: "ProductionLines",
            columns: new[] { "Status", "PlannedDate" });

        migrationBuilder.CreateIndex(
            name: "IX_ProductionLineStatusHistory_LineId",
            schema: "kit",
            table: "ProductionLineStatusHistory",
            column: "LineId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionRequests_KitchenId",
            schema: "kit",
            table: "ProductionRequests",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionRequests_Number",
            schema: "kit",
            table: "ProductionRequests",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProductionRequests_SeasonId",
            schema: "kit",
            table: "ProductionRequests",
            column: "SeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionRequests_SponsorSupplierId",
            schema: "kit",
            table: "ProductionRequests",
            column: "SponsorSupplierId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionRunLines_RunId_ItemId",
            schema: "kit",
            table: "ProductionRunLines",
            columns: new[] { "RunId", "ItemId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProductionRuns_KitchenId",
            schema: "kit",
            table: "ProductionRuns",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionRuns_LineId",
            schema: "kit",
            table: "ProductionRuns",
            column: "LineId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionRuns_Number",
            schema: "kit",
            table: "ProductionRuns",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProductionRuns_RunDate",
            schema: "kit",
            table: "ProductionRuns",
            column: "RunDate");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionRuns_SeasonId",
            schema: "kit",
            table: "ProductionRuns",
            column: "SeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_RecipeVersionIngredients_VersionId_ItemId",
            schema: "kit",
            table: "RecipeVersionIngredients",
            columns: new[] { "VersionId", "ItemId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RecipeVersions_Code",
            schema: "kit",
            table: "RecipeVersions",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RecipeVersions_MealId_Version",
            schema: "kit",
            table: "RecipeVersions",
            columns: new[] { "MealId", "Version" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_RecipeVersions_CurrentPerMeal",
            schema: "kit",
            table: "RecipeVersions",
            column: "MealId",
            unique: true,
            filter: "\"IsActive\"");

        migrationBuilder.CreateIndex(
            name: "IX_SeasonMealPlanHistory_MealPlanId",
            schema: "kit",
            table: "SeasonMealPlanHistory",
            column: "MealPlanId");

        migrationBuilder.CreateIndex(
            name: "IX_SeasonMealPlans_KitchenId",
            schema: "kit",
            table: "SeasonMealPlans",
            column: "KitchenId");

        migrationBuilder.CreateIndex(
            name: "IX_SeasonMealPlans_MealId",
            schema: "kit",
            table: "SeasonMealPlans",
            column: "MealId");

        migrationBuilder.CreateIndex(
            name: "IX_SeasonMealPlans_SeasonId",
            schema: "kit",
            table: "SeasonMealPlans",
            column: "SeasonId");

        migrationBuilder.CreateIndex(
            name: "IX_SeasonMealPlans_SeasonId_MealId",
            schema: "kit",
            table: "SeasonMealPlans",
            columns: new[] { "SeasonId", "MealId" },
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_MaterialRequests_ProductionLines_LineId",
            schema: "kit",
            table: "MaterialRequests",
            column: "LineId",
            principalSchema: "kit",
            principalTable: "ProductionLines",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_MaterialWriteOffs_ProductionLines_LineId",
            schema: "kit",
            table: "MaterialWriteOffs",
            column: "LineId",
            principalSchema: "kit",
            principalTable: "ProductionLines",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_MealBatches_ProductionLines_ProductionLineId",
            schema: "kit",
            table: "MealBatches",
            column: "ProductionLineId",
            principalSchema: "kit",
            principalTable: "ProductionLines",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_MealBatches_ProductionRuns_ProductionRunId",
            schema: "kit",
            table: "MealBatches",
            column: "ProductionRunId",
            principalSchema: "kit",
            principalTable: "ProductionRuns",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_MealDistributionAllocations_MealDistributions_DistributionId",
            schema: "kit",
            table: "MealDistributionAllocations",
            column: "DistributionId",
            principalSchema: "kit",
            principalTable: "MealDistributions",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_MealDistributionLines_MealDistributions_DistributionId",
            schema: "kit",
            table: "MealDistributionLines",
            column: "DistributionId",
            principalSchema: "kit",
            principalTable: "MealDistributions",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_MealDistributionLines_Meals_MealId",
            schema: "kit",
            table: "MealDistributionLines",
            column: "MealId",
            principalSchema: "kit",
            principalTable: "Meals",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_Meals_MealCategories_CategoryId",
            schema: "kit",
            table: "Meals",
            column: "CategoryId",
            principalSchema: "kit",
            principalTable: "MealCategories",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_ProductionExtras_ProductionLines_ProductionLineId",
            schema: "kit",
            table: "ProductionExtras",
            column: "ProductionLineId",
            principalSchema: "kit",
            principalTable: "ProductionLines",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_Seasons_Seasons_CarryOverToSeasonId",
            schema: "kit",
            table: "Seasons",
            column: "CarryOverToSeasonId",
            principalSchema: "kit",
            principalTable: "Seasons",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        // KV2 (ADR-KV2-2): insert-only history tables + the one purge path the delete engine uses.
        // check-ledgers: dropped kit."KitchenStockTransactions"
        migrationBuilder.Sql("""
        DROP FUNCTION IF EXISTS kit.kitchen_stock_transactions_immutable() CASCADE;
        DROP FUNCTION IF EXISTS kit.production_order_status_history_immutable() CASCADE;

        CREATE OR REPLACE FUNCTION kit.insert_only_guard() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF TG_OP = 'DELETE' AND coalesce(current_setting('kit.purge', true), 'off') = 'on' THEN
            RETURN OLD;
          END IF;
          RAISE EXCEPTION 'kit.% is insert-only (KV2: rows leave only through kit.purge_rows)', TG_TABLE_NAME;
        END $$;

        DO $kv2$
        DECLARE t text;
        BEGIN
          FOREACH t IN ARRAY ARRAY['MealTransactions','ProductionExtraStatusHistory','ProductionLineStatusHistory',
                                   'OperationalPlanHistory','SeasonMealPlanHistory','DeletionLog'] LOOP
            EXECUTE format('DROP TRIGGER IF EXISTS trg_%s_insert_only ON kit.%I', lower(t), t);
            EXECUTE format('DROP TRIGGER IF EXISTS trg_%s_no_truncate ON kit.%I', lower(t), t);
            EXECUTE format('CREATE TRIGGER trg_%s_insert_only BEFORE UPDATE OR DELETE ON kit.%I FOR EACH ROW EXECUTE FUNCTION kit.insert_only_guard()', lower(t), t);
            EXECUTE format('CREATE TRIGGER trg_%s_no_truncate BEFORE TRUNCATE ON kit.%I FOR EACH STATEMENT EXECUTE FUNCTION kit.insert_only_guard()', lower(t), t);
          END LOOP;
        END $kv2$;
        DROP TRIGGER IF EXISTS trg_meal_transactions_immutable ON kit."MealTransactions";
        DROP TRIGGER IF EXISTS trg_meal_transactions_no_truncate ON kit."MealTransactions";
        DROP TRIGGER IF EXISTS trg_production_extra_status_history_immutable ON kit."ProductionExtraStatusHistory";
        DROP TRIGGER IF EXISTS trg_production_extra_status_history_no_truncate ON kit."ProductionExtraStatusHistory";
        DROP FUNCTION IF EXISTS kit.meal_transactions_immutable();
        DROP FUNCTION IF EXISTS kit.production_extra_status_history_immutable();

        REVOKE UPDATE, DELETE ON kit."ProductionLineStatusHistory" FROM PUBLIC;
        REVOKE UPDATE, DELETE ON kit."OperationalPlanHistory" FROM PUBLIC;
        REVOKE UPDATE, DELETE ON kit."SeasonMealPlanHistory" FROM PUBLIC;
        REVOKE UPDATE, DELETE ON kit."DeletionLog" FROM PUBLIC;
        REVOKE UPDATE, DELETE ON kit."ProductionExtraStatusHistory" FROM PUBLIC;

        CREATE OR REPLACE FUNCTION kit.purge_rows(p_table text, p_ids uuid[]) RETURNS integer
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = kit, pg_temp AS $$
        DECLARE n integer;
        BEGIN
          IF p_table NOT IN ('MealTransactions','ProductionExtraStatusHistory','ProductionLineStatusHistory',
                             'OperationalPlanHistory','SeasonMealPlanHistory') THEN
            RAISE EXCEPTION 'kit.purge_rows: % is not a purgeable insert-only table', p_table;
          END IF;
          PERFORM set_config('kit.purge', 'on', true);
          EXECUTE format('DELETE FROM kit.%I WHERE "Id" = ANY($1)', p_table) USING p_ids;
          GET DIAGNOSTICS n = ROW_COUNT;
          PERFORM set_config('kit.purge', 'off', true);
          RETURN n;
        END $$;
        REVOKE ALL ON FUNCTION kit.purge_rows(text, uuid[]) FROM PUBLIC;

        CREATE SEQUENCE IF NOT EXISTS kit.kpq_number_seq;
        CREATE SEQUENCE IF NOT EXISTS kit.kop_number_seq;
        CREATE SEQUENCE IF NOT EXISTS kit.krn_number_seq;
        CREATE SEQUENCE IF NOT EXISTS kit.kmb_number_seq;
        CREATE SEQUENCE IF NOT EXISTS kit.rcp_number_seq;
        DROP SEQUENCE IF EXISTS kit.kdl_number_seq;
        DROP SEQUENCE IF EXISTS kit.kpl_number_seq;
        """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("KV2Schema is forward-only - restore the K0 `pg_dump -n kit` (docs/kv2-baseline/).");
}
