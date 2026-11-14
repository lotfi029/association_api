using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kitchen.Infrastructure.Persistence.Migrations;

/// <summary>
/// KV2-K2 (ADR-KV2-3, plan §C.5): the kitchen data reset, on the OLD schema, before <c>KV2Schema</c> reshapes it. Every
/// transactional `kit` row goes (their product / batch ids dangle after <c>INV3_P1_Reset</c>, INV3 follow-up 7); kitchens,
/// staff, seasons, season sponsors and meal headers are kept (the meal sponsor is cleared - D2). Pending outbox rows of the two
/// obsolete kitchen event types are marked processed (F14: the types stay compiled, nothing consumes them). Forward-only:
/// the K0 `pg_dump -n kit` is the rollback; production applies it only with AMS_ALLOW_DATA_RESET=1 (deploy/migrate/run.sh).
/// No recipe is mapped: `docs/inv3-baseline/` holds no old product list with codes, so every kept meal starts with no recipe
/// version (`docs/kv2-baseline/meals-without-recipe.md`).
/// </summary>
[DbContext(typeof(KitchenDbContext))]
[Migration("20261114180000_KV2Reset")]
public partial class KV2Reset : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
        ALTER TABLE kit."KitchenStockTransactions" DISABLE TRIGGER USER;
        ALTER TABLE kit."MealTransactions" DISABLE TRIGGER USER;
        ALTER TABLE kit."ProductionOrderStatusHistory" DISABLE TRIGGER USER;
        ALTER TABLE kit."ProductionExtraStatusHistory" DISABLE TRIGGER USER;

        TRUNCATE kit."MealDistributionAllocations", kit."MealDistributionLines", kit."MealDistributions", kit."MealWaste",
            kit."MealTransactions", kit."MealBatches", kit."ProductionExtraStatusHistory", kit."ProductionExtras",
            kit."ProductionOrderStatusHistory", kit."ProductionOrderPurchaseShares", kit."ProductionOrderRequests",
            kit."ProductionConsumption", kit."ProductionOrderLines", kit."ProductionOrders", kit."ProductionPlanLines",
            kit."ProductionPlans", kit."KitchenMaterialReturnLines", kit."KitchenMaterialReturns", kit."MaterialWriteOffLines",
            kit."MaterialWriteOffs", kit."KitchenDeliveryLines", kit."KitchenDeliveries", kit."KitchenStockTransactions",
            kit."KitchenStock", kit."MaterialRequestLines", kit."MaterialRequests", kit."RecipeIngredients",
            kit."SeasonReportSnapshots";

        ALTER TABLE kit."KitchenStockTransactions" ENABLE TRIGGER USER;
        ALTER TABLE kit."MealTransactions" ENABLE TRIGGER USER;
        ALTER TABLE kit."ProductionOrderStatusHistory" ENABLE TRIGGER USER;
        ALTER TABLE kit."ProductionExtraStatusHistory" ENABLE TRIGGER USER;

        UPDATE kit."Meals" SET "SponsorSupplierId" = NULL WHERE "SponsorSupplierId" IS NOT NULL;

        UPDATE shared.outbox_messages
           SET processed_utc = now(), error = 'KV2Reset: obsolete kitchen event type (F14) - never consumed'
         WHERE processed_utc IS NULL
           AND (type LIKE 'Kitchen.Contracts.Events.MaterialsIssuedToKitchen,%'
             OR type LIKE 'Kitchen.Contracts.Events.MaterialsReturnedFromKitchen,%');
        """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("KV2Reset is forward-only - restore the K0 `pg_dump -n kit` (docs/kv2-baseline/).");
}
