using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class MSPSponsorsNoPlanning : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_ProductionLines_OperationalPlans_OperationalPlanId",
            schema: "kit",
            table: "ProductionLines");

        migrationBuilder.DropForeignKey(
            name: "FK_ProductionLines_SeasonMealPlans_MealPlanId",
            schema: "kit",
            table: "ProductionLines");

        migrationBuilder.DropTable(
            name: "OperationalPlanHistory",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "SeasonMealPlanHistory",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "OperationalPlans",
            schema: "kit");

        migrationBuilder.DropTable(
            name: "SeasonMealPlans",
            schema: "kit");

        migrationBuilder.DropIndex(
            name: "IX_ProductionLines_MealPlanId",
            schema: "kit",
            table: "ProductionLines");

        migrationBuilder.DropIndex(
            name: "IX_ProductionLines_OperationalPlanId",
            schema: "kit",
            table: "ProductionLines");

        migrationBuilder.DropIndex(
            name: "IX_ProductionExtras_PlanId",
            schema: "kit",
            table: "ProductionExtras");

        migrationBuilder.DropCheckConstraint(
            name: "CK_MealDistributions_Mode",
            schema: "kit",
            table: "MealDistributions");

        migrationBuilder.DropColumn(
            name: "MealPlanId",
            schema: "kit",
            table: "ProductionLines");

        migrationBuilder.DropColumn(
            name: "OperationalPlanId",
            schema: "kit",
            table: "ProductionLines");

        migrationBuilder.DropColumn(
            name: "PlanId",
            schema: "kit",
            table: "ProductionExtras");

        migrationBuilder.DropColumn(
            name: "Method",
            schema: "kit",
            table: "MealDistributions");

        migrationBuilder.AddColumn<Guid>(
            name: "SupplierId",
            schema: "kit",
            table: "MealDistributionLines",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_MealDistributions_Mode",
            schema: "kit",
            table: "MealDistributions",
            sql: "\"Mode\" BETWEEN 1 AND 4");

        migrationBuilder.CreateIndex(
            name: "IX_MealDistributionLines_SupplierId",
            schema: "kit",
            table: "MealDistributionLines",
            column: "SupplierId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_MealDistributionLines_Recipient",
            schema: "kit",
            table: "MealDistributionLines",
            sql: "\"FamilyId\" IS NULL OR \"SupplierId\" IS NULL");

        // MSP: the planning history tables are gone, so purge_rows no longer lists them.
        // check-ledgers: dropped kit."OperationalPlanHistory"
        // check-ledgers: dropped kit."SeasonMealPlanHistory"
        migrationBuilder.Sql("""
    CREATE OR REPLACE FUNCTION kit.purge_rows(p_table text, p_ids uuid[]) RETURNS integer
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = kit, pg_temp AS $$
    DECLARE n integer;
    BEGIN
      IF p_table NOT IN ('MealTransactions','ProductionExtraStatusHistory','ProductionLineStatusHistory') THEN
        RAISE EXCEPTION 'kit.purge_rows: % is not a purgeable insert-only table', p_table;
      END IF;
      PERFORM set_config('kit.purge', 'on', true);
      EXECUTE format('DELETE FROM kit.%I WHERE "Id" = ANY($1)', p_table) USING p_ids;
      GET DIAGNOSTICS n = ROW_COUNT;
      PERFORM set_config('kit.purge', 'off', true);
      RETURN n;
    END $$;
    REVOKE ALL ON FUNCTION kit.purge_rows(text, uuid[]) FROM PUBLIC;
    """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException(
            "MSPSponsorsNoPlanning drops the planning tables and the distribution method. Roll back by restoring the pre-MSP dump.");
}
