using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class PNKProductionWithoutKitchens : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Production without kitchens (plan «Data migration»): every kitchen row goes - kitchens, seasons, requests, all
        // transactional data, meals, recipes, meal categories and destinations (D2: masters start empty). Only the deletion
        // log is kept. The insert-only tables' guard triggers are switched off for the truncate only. Forward-only;
        // production applies it only with AMS_ALLOW_DATA_RESET=1 (deploy/migrate/run.sh); rollback is the pg_dump.
        migrationBuilder.Sql("""
            DO $pnk$
            DECLARE t text; names text;
            BEGIN
                SELECT string_agg(format('kit.%I', tablename), ', ') INTO names
                  FROM pg_tables WHERE schemaname = 'kit' AND tablename NOT IN ('DeletionLog', '__EFMigrationsHistory');
                FOR t IN SELECT tablename FROM pg_tables WHERE schemaname = 'kit' AND tablename NOT IN ('DeletionLog', '__EFMigrationsHistory') LOOP
                    EXECUTE format('ALTER TABLE kit.%I DISABLE TRIGGER USER', t);
                END LOOP;
                IF names IS NOT NULL THEN
                    EXECUTE 'TRUNCATE ' || names;
                END IF;
                FOR t IN SELECT tablename FROM pg_tables WHERE schemaname = 'kit' AND tablename NOT IN ('DeletionLog', '__EFMigrationsHistory') LOOP
                    EXECUTE format('ALTER TABLE kit.%I ENABLE TRIGGER USER', t);
                END LOOP;
            END
            $pnk$;
            DROP TABLE IF EXISTS kit."KitchenStaff";
            """);

        migrationBuilder.DropForeignKey(
            name: "FK_KitchenReturns_Kitchens_KitchenId",
            schema: "kit",
            table: "KitchenReturns");

        migrationBuilder.DropForeignKey(
            name: "FK_KitchenReturns_Seasons_SeasonId",
            schema: "kit",
            table: "KitchenReturns");

        migrationBuilder.DropForeignKey(
            name: "FK_MaterialRequests_Kitchens_KitchenId",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropForeignKey(
            name: "FK_MaterialRequests_Seasons_SeasonId",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropForeignKey(
            name: "FK_MaterialWriteOffs_Kitchens_KitchenId",
            schema: "kit",
            table: "MaterialWriteOffs");

        migrationBuilder.DropForeignKey(
            name: "FK_MaterialWriteOffs_Seasons_SeasonId",
            schema: "kit",
            table: "MaterialWriteOffs");

        migrationBuilder.DropForeignKey(
            name: "FK_MealBatches_Kitchens_KitchenId",
            schema: "kit",
            table: "MealBatches");

        migrationBuilder.DropForeignKey(
            name: "FK_MealBatches_Seasons_SeasonId",
            schema: "kit",
            table: "MealBatches");

        migrationBuilder.DropForeignKey(
            name: "FK_MealDistributions_Kitchens_KitchenId",
            schema: "kit",
            table: "MealDistributions");

        migrationBuilder.DropForeignKey(
            name: "FK_MealDistributions_Seasons_SeasonId",
            schema: "kit",
            table: "MealDistributions");

        migrationBuilder.DropForeignKey(
            name: "FK_MealWaste_Kitchens_KitchenId",
            schema: "kit",
            table: "MealWaste");

        migrationBuilder.DropForeignKey(
            name: "FK_MealWaste_Seasons_SeasonId",
            schema: "kit",
            table: "MealWaste");

        migrationBuilder.DropForeignKey(
            name: "FK_ProductionExtras_Kitchens_KitchenId",
            schema: "kit",
            table: "ProductionExtras");

        migrationBuilder.DropForeignKey(
            name: "FK_ProductionLines_Kitchens_KitchenId",
            schema: "kit",
            table: "ProductionLines");

        migrationBuilder.DropForeignKey(
            name: "FK_ProductionLines_ProductionRequests_RequestId",
            schema: "kit",
            table: "ProductionLines");

        migrationBuilder.DropForeignKey(
            name: "FK_ProductionLines_Seasons_SeasonId",
            schema: "kit",
            table: "ProductionLines");

        migrationBuilder.DropForeignKey(
            name: "FK_ProductionRuns_Kitchens_KitchenId",
            schema: "kit",
            table: "ProductionRuns");

        migrationBuilder.DropForeignKey(
            name: "FK_ProductionRuns_Seasons_SeasonId",
            schema: "kit",
            table: "ProductionRuns");

        migrationBuilder.DropTable(
            name: "ProductionRequestCostSheets",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionRequestOtherCosts",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionRequestPriceOverrides",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "SeasonReportSnapshots",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "SeasonSponsors",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "ProductionRequests",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "Seasons",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "Kitchens",
            schema: "kit");

        migrationBuilder.DropIndex(
            name: "IX_ProductionRuns_KitchenId",
            schema: "kit",
            table: "ProductionRuns");

        migrationBuilder.DropIndex(
            name: "IX_ProductionRuns_SeasonId",
            schema: "kit",
            table: "ProductionRuns");

        migrationBuilder.DropIndex(
            name: "IX_ProductionLines_KitchenId",
            schema: "kit",
            table: "ProductionLines");

        migrationBuilder.DropIndex(
            name: "IX_ProductionLines_RequestId",
            schema: "kit",
            table: "ProductionLines");

        migrationBuilder.DropIndex(
            name: "IX_ProductionLines_SeasonId",
            schema: "kit",
            table: "ProductionLines");

        migrationBuilder.DropIndex(
            name: "IX_ProductionExtras_KitchenId",
            schema: "kit",
            table: "ProductionExtras");

        migrationBuilder.DropIndex(
            name: "IX_MealWaste_KitchenId",
            schema: "kit",
            table: "MealWaste");

        migrationBuilder.DropIndex(
            name: "IX_MealWaste_SeasonId",
            schema: "kit",
            table: "MealWaste");

        migrationBuilder.DropIndex(
            name: "IX_MealDistributions_KitchenId",
            schema: "kit",
            table: "MealDistributions");

        migrationBuilder.DropIndex(
            name: "IX_MealDistributions_SeasonId",
            schema: "kit",
            table: "MealDistributions");

        migrationBuilder.DropIndex(
            name: "IX_MealBatches_KitchenId",
            schema: "kit",
            table: "MealBatches");

        migrationBuilder.DropIndex(
            name: "IX_MealBatches_SeasonId",
            schema: "kit",
            table: "MealBatches");

        migrationBuilder.DropIndex(
            name: "IX_MaterialWriteOffs_KitchenId",
            schema: "kit",
            table: "MaterialWriteOffs");

        migrationBuilder.DropIndex(
            name: "IX_MaterialWriteOffs_SeasonId",
            schema: "kit",
            table: "MaterialWriteOffs");

        migrationBuilder.DropIndex(
            name: "IX_MaterialRequests_KitchenId",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropIndex(
            name: "IX_MaterialRequests_SeasonId",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropIndex(
            name: "IX_LineMaterialMovements_KitchenId_ItemId",
            schema: "kit",
            table: "LineMaterialMovements");

        migrationBuilder.DropIndex(
            name: "IX_KitchenReturns_KitchenId",
            schema: "kit",
            table: "KitchenReturns");

        migrationBuilder.DropIndex(
            name: "IX_KitchenReturns_SeasonId",
            schema: "kit",
            table: "KitchenReturns");

        migrationBuilder.DropIndex(
            name: "IX_DeletionLog_KitchenId",
            schema: "kit",
            table: "DeletionLog");

        migrationBuilder.DropColumn(
            name: "KitchenId",
            schema: "kit",
            table: "ProductionRuns");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "ProductionRuns");

        migrationBuilder.DropColumn(
            name: "KitchenId",
            schema: "kit",
            table: "ProductionLines");

        migrationBuilder.DropColumn(
            name: "RequestId",
            schema: "kit",
            table: "ProductionLines");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "ProductionLines");

        migrationBuilder.DropColumn(
            name: "KitchenId",
            schema: "kit",
            table: "ProductionExtras");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "ProductionExtras");

        migrationBuilder.DropColumn(
            name: "KitchenId",
            schema: "kit",
            table: "MealWaste");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "MealWaste");

        migrationBuilder.DropColumn(
            name: "KitchenId",
            schema: "kit",
            table: "MealDistributions");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "MealDistributions");

        migrationBuilder.DropColumn(
            name: "KitchenId",
            schema: "kit",
            table: "MealBatches");

        migrationBuilder.DropColumn(
            name: "RequestId",
            schema: "kit",
            table: "MealBatches");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "MealBatches");

        migrationBuilder.DropColumn(
            name: "KitchenId",
            schema: "kit",
            table: "MaterialWriteOffs");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "MaterialWriteOffs");

        migrationBuilder.DropColumn(
            name: "KitchenId",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "MaterialRequests");

        migrationBuilder.DropColumn(
            name: "KitchenId",
            schema: "kit",
            table: "LineMaterialMovements");

        migrationBuilder.DropColumn(
            name: "KitchenId",
            schema: "kit",
            table: "KitchenReturns");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "KitchenReturns");

        migrationBuilder.DropColumn(
            name: "KitchenId",
            schema: "kit",
            table: "DeletionLog");

        migrationBuilder.DropColumn(
            name: "SeasonId",
            schema: "kit",
            table: "DeletionLog");

        migrationBuilder.AddColumn<Guid>(
            name: "ApprovedByEmployeeId",
            schema: "kit",
            table: "ProductionLines",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "FundId",
            schema: "kit",
            table: "ProductionLines",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "WarehouseId",
            schema: "kit",
            table: "ProductionLines",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "LineOtherCosts",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                LineId = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false, collation: "ar_eg_icu"),
                UnitAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                Total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ExpenseId = table.Column<Guid>(type: "uuid", nullable: false),
                ByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                RemovedByEmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                RemovedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LineOtherCosts", x => x.Id);
                table.CheckConstraint("CK_LineOtherCosts_Amounts", "\"UnitAmount\" > 0 AND \"Quantity\" > 0 AND \"Total\" > 0");
                table.ForeignKey(
                    name: "FK_LineOtherCosts_ProductionLines_LineId",
                    column: x => x.LineId,
                    principalSchema: "kit",
                    principalTable: "ProductionLines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProductionSettings",
            schema: "kit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DefaultFundId = table.Column<Guid>(type: "uuid", nullable: true),
                DefaultWarehouseId = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_ProductionSettings", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_ProductionLines_FundId",
            schema: "kit",
            table: "ProductionLines",
            column: "FundId");

        migrationBuilder.CreateIndex(
            name: "IX_ProductionLines_WarehouseId",
            schema: "kit",
            table: "ProductionLines",
            column: "WarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_LineMaterialMovements_ItemId",
            schema: "kit",
            table: "LineMaterialMovements",
            column: "ItemId");

        migrationBuilder.CreateIndex(
            name: "IX_LineOtherCosts_ExpenseId",
            schema: "kit",
            table: "LineOtherCosts",
            column: "ExpenseId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_LineOtherCosts_LineId",
            schema: "kit",
            table: "LineOtherCosts",
            column: "LineId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => throw new NotSupportedException("PNKProductionWithoutKitchens is forward-only; restore the pre-release pg_dump.");
}
