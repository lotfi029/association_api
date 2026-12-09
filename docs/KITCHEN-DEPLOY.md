**Deploy only from a commit that includes FIX-6 (`kitchen-fix6` merged). Master between `2a48074` and that merge must not be
deployed** - its `FIX2Costing` backfill can fail its own check on real data (a PO line shared by many orders, rounding) and stop
the deploy. FIX-6 edited that migration in place; it had run only on the dev database and the `*_fresh` databases.

# Kitchen deploy runbook (the `kw-a` chain: KW, DS, KS, SE, MC, FIX-1..6)

How to take a database from `master` (or any earlier point of the chain) to `kw-a`, check it, and roll it back. Written by
KITCHEN-API-FIX FIX-3 (C11/F5). Every step is idempotent except the restore. **Never promote the dev database** - it holds
KPROOF test data and hand-shifted test rows; build UAT and production from migrations only.

## 0. Requirements

- **PostgreSQL 15 or later.** `UX_IngredientPrices_Active` (FIX-2 B7) is `NULLS NOT DISTINCT`, which needs 15+ - FIX-5
  drops that table again, but `FIX2PriceUnique` still runs on the way there; `IX_MaterialRequests_SourcePlanId_Live`
  (SE-A2) is `NULLS NOT DISTINCT` too. Dev runs `postgres:17`; the cloud fallback is 16. Check: `SHOW server_version;`.
- The .NET SDK and `dotnet-ef` (the repo's tool manifest) on the machine that generates the scripts.
- The API stopped while the scripts run (background jobs and the outbox must not write mid-migration).

## 1. Back up (always)

```bash
pg_dump -Fc -h <host> -p <port> -U postgres -f ams_modular_pre_kitchen_<date>.dump ams_modular
ls -l ams_modular_pre_kitchen_<date>.dump   # must be > 0 bytes
```

Keep the dump until the post-checks pass and the API has run for a day. The dump is the rollback (section 5).

## 2. Pre-checks (read-only; run with `psql -v ON_ERROR_STOP=1`)

```sql
-- a) KW's ProductionOrders.MaterialRequestId (only while it still exists - SE-A2 moves it into ProductionOrderRequests
--    and verifies the copy count before dropping it; record this number, the migration raises if the copy disagrees).
DO $$ DECLARE n bigint; BEGIN
  IF EXISTS (SELECT 1 FROM information_schema.columns
             WHERE table_schema = 'kit' AND table_name = 'ProductionOrders' AND column_name = 'MaterialRequestId') THEN
    EXECUTE 'SELECT count(*) FROM kit."ProductionOrders" WHERE "MaterialRequestId" IS NOT NULL' INTO n;
    RAISE NOTICE 'material_request_links = %', n;
  ELSE
    RAISE NOTICE 'MaterialRequestId not present (already migrated, or before KW)';
  END IF;
END $$;

-- b) IngredientPrices duplicates FIX2PriceUnique will deactivate (keeps the newest; nothing is deleted). Only once the
--    table exists (MC-A1).
SELECT "ProductId", "KitchenId", "EffectiveFrom", count(*)
FROM kit."IngredientPrices" WHERE "IsActive"
GROUP BY 1, 2, 3 HAVING count(*) > 1;

-- c) Open documents on inactive kitchens. After FIX-1 (A8) an inactive kitchen refuses user writes (409
--    Kitchen.Inactive); these can then only be edited after a season is activated on that kitchen. Decide before deploying.
WITH ik AS (SELECT "Id" FROM kit."Kitchens" WHERE NOT "IsActive")
SELECT 'plans', count(*) FROM kit."ProductionPlans" WHERE "KitchenId" IN (SELECT "Id" FROM ik) AND "Status" IN (1,2)
UNION ALL SELECT 'orders', count(*) FROM kit."ProductionOrders" WHERE "KitchenId" IN (SELECT "Id" FROM ik) AND "Status" IN (1,4,5,6,7)
UNION ALL SELECT 'requests', count(*) FROM kit."MaterialRequests" WHERE "KitchenId" IN (SELECT "Id" FROM ik) AND "Status" IN (1,2,3)
UNION ALL SELECT 'deliveries', count(*) FROM kit."KitchenDeliveries" WHERE "KitchenId" IN (SELECT "Id" FROM ik) AND "Status" = 1
UNION ALL SELECT 'meal distributions', count(*) FROM kit."MealDistributions" WHERE "KitchenId" IN (SELECT "Id" FROM ik) AND "Status" = 1;

-- d) FIX-5 drops the costing module's 6 tables (owner decision). Record their row counts (only where they exist - MC-A1/A2).
SELECT 'IngredientPrices', count(*) FROM kit."IngredientPrices" UNION ALL SELECT 'MealCostExtras', count(*) FROM kit."MealCostExtras"
UNION ALL SELECT 'MealStandardCosts', count(*) FROM kit."MealStandardCosts" UNION ALL SELECT 'ProductionOrderExtras', count(*) FROM kit."ProductionOrderExtras"
UNION ALL SELECT 'DonationQuotes', count(*) FROM kit."DonationQuotes" UNION ALL SELECT 'DonationQuoteLines', count(*) FROM kit."DonationQuoteLines";
```

**FIX-5 (V11): export the 6 costing tables to CSV before the migration** - readable without restoring the whole dump:

```bash
for t in IngredientPrices MealCostExtras MealStandardCosts ProductionOrderExtras DonationQuotes DonationQuoteLines; do
  psql -h <host> -p <port> -U postgres -d ams_modular -c "\copy (select * from kit.\"$t\" order by 1) to 'fix5_costing_${t}_<date>.csv' with (format csv, header true, encoding 'UTF8')"
done
```

(`kit` tables that don't exist yet on an older database simply make that query fail - run only the parts that apply.)

## 3. Migrate - one idempotent script per context, in `SchemaOrder`

`BuildingBlocks.Web.ModuleDependencyOrder.SchemaOrder`: **shared, hr, inventory, suppliers, beneficiaries, kitchen**. The
design-time factories hard-code the dev connection string, so never point `dotnet ef database update` at another
database - generate scripts and apply them with `psql`:

```bash
for pair in \
  "SharedDbContext src/BuildingBlocks/BuildingBlocks.csproj" \
  "HrDbContext src/Modules/Hr/Hr.Infrastructure/Hr.Infrastructure.csproj" \
  "InventoryDbContext src/Modules/Inventory/Inventory.Infrastructure/Inventory.Infrastructure.csproj" \
  "SuppliersDbContext src/Modules/Suppliers/Suppliers.Infrastructure/Suppliers.Infrastructure.csproj" \
  "BeneficiariesDbContext src/Modules/Beneficiaries/Beneficiaries.Infrastructure/Beneficiaries.Infrastructure.csproj" \
  "KitchenDbContext src/Modules/Kitchen/Kitchen.Infrastructure/Kitchen.Infrastructure.csproj"; do
  set -- $pair
  dotnet ef migrations script --idempotent --context "$1" --project "$2" --startup-project "$2" -o "$1.sql"
  psql -h <host> -p <port> -U postgres -d ams_modular -v ON_ERROR_STOP=1 -q -f "$1.sql"
done
```

Each script runs every missing migration in its own transaction and stops at the first error (nothing half-applied).
Migrations that move or check data, in order: `KWProductionWorkflow`, `DSDistributionSource`, `KSKitchenStore`,
`KSPurchaseOrders`, `SESeasonIds` / `SESeasons` (a «موسم سابق» per existing kitchen, every historic header stamped),
`SESplitRelease` (copies `MaterialRequestId` into `ProductionOrderRequests`, raises on a count mismatch, then drops the
column; writes one `migrated` history row per order), `SEReports`, `MCCosting`, `MCQuotes`, `FIX2Costing` (backfills
`ProductionOrderPurchaseShares` pro-rata and raises if any PO line's shares don't add up), `FIX2PriceUnique`,
`FIX4ZeroShares` (adds a 0 share row for every order on a PO that has shares but none of its own - FIX-4 M3; idempotent,
adds rows only; 0 on a fresh database), `FIX5MealCost` (adds the 4 batch-money override columns on `ProductionOrders`,
then **drops** `DonationQuoteLines`, `DonationQuotes`, `ProductionOrderExtras`, `MealStandardCosts`, `MealCostExtras`,
`IngredientPrices` and `kit.dq_number_seq`; its `Down()` throws).

Then start the API once: the seeders run the role markers (`Seed.KitchenRolesV2..V4`, `Seed.InventoryRolesV4..V6`) and
`Seed.CostingCleanupV1` (FIX-5), which deletes the two removed `Kitchen.DonationQuotes.*` permission names from every role's
claims, user claims and user permission overrides, and logs the count per table (also kept in the marker's description:
`SELECT "Description" FROM hr.settings WHERE "Key" = 'Seed.CostingCleanupV1';`).

## 4. Post-checks

```sql
-- role claims (the catalog is 161 - GET /api/permissions/catalog as Admin)
SELECT r."Name", count(*) FROM hr."AspNetRoleClaims" c JOIN hr."AspNetRoles" r ON r."Id"=c."RoleId" GROUP BY 1 ORDER BY 1;
-- expected: Admin 161, Cook 25, Employee 3, HR 27, InventoryManager 78, KitchenManager 45, Manager 7, Storekeeper 39

SELECT (SELECT count(*) FROM pg_tables WHERE schemaname='kit') AS kit,   -- 31 (FIX-5)
       (SELECT count(*) FROM pg_tables WHERE schemaname='inv') AS inv;   -- 28

-- every kitchen has a season. Run right after the migration: SE-A1 gives each existing kitchen one; a kitchen created
-- later starts with none until a season is created for it (by design), so on a live database expect only those.
SELECT count(*) FROM kit."Kitchens" k WHERE NOT EXISTS (SELECT 1 FROM kit."Seasons" s WHERE s."KitchenId"=k."Id");  -- 0

-- no season-stamped header without a season
SELECT (SELECT count(*) FROM kit."ProductionPlans" WHERE "SeasonId" IS NULL) + (SELECT count(*) FROM kit."ProductionOrders" WHERE "SeasonId" IS NULL)
     + (SELECT count(*) FROM kit."MaterialRequests" WHERE "SeasonId" IS NULL) + (SELECT count(*) FROM kit."KitchenDeliveries" WHERE "SeasonId" IS NULL)
     + (SELECT count(*) FROM kit."MaterialWriteOffs" WHERE "SeasonId" IS NULL) + (SELECT count(*) FROM kit."KitchenMaterialReturns" WHERE "SeasonId" IS NULL)
     + (SELECT count(*) FROM kit."MealBatches" WHERE "SeasonId" IS NULL) + (SELECT count(*) FROM kit."MealDistributions" WHERE "SeasonId" IS NULL)
     + (SELECT count(*) FROM kit."MealWaste" WHERE "SeasonId" IS NULL) AS unstamped;  -- 0

-- insert-only ledgers: 8 triggers
SELECT n.nspname || '.' || c.relname || ' : ' || t.tgname FROM pg_trigger t JOIN pg_class c ON c.oid=t.tgrelid
JOIN pg_namespace n ON n.oid=c.relnamespace WHERE NOT t.tgisinternal AND n.nspname IN ('kit','inv') ORDER BY 1;
-- inv.StockTransactions (immutable, no_truncate), kit.KitchenStockTransactions (2), kit.MealTransactions (2),
-- kit.ProductionOrderStatusHistory (2)

-- the chain's sequences
SELECT sequence_schema || '.' || sequence_name FROM information_schema.sequences
WHERE sequence_name IN ('sea_number_seq', 'dq_number_seq', 'po_number_seq');  -- kit.sea, inv.po (FIX-5 dropped kit.dq)

-- no removed permission name left anywhere (FIX-5)
SELECT (SELECT count(*) FROM hr."AspNetRoleClaims" WHERE "ClaimValue" LIKE 'Kitchen.DonationQuotes.%')
     + (SELECT count(*) FROM hr."AspNetUserClaims" WHERE "ClaimValue" LIKE 'Kitchen.DonationQuotes.%')
     + (SELECT count(*) FROM hr.user_permission_overrides WHERE "Permission" LIKE 'Kitchen.DonationQuotes.%');  -- 0

-- PO shares add up to every PO line that has orders
SELECT count(*) FROM inv."PurchaseOrderLines" pl
WHERE EXISTS (SELECT 1 FROM kit."ProductionOrders" o WHERE o."PurchaseOrderId" = pl."PurchaseOrderId")
  AND abs(pl."Quantity" - COALESCE((SELECT sum(s."MissingQty") FROM kit."ProductionOrderPurchaseShares" s
                                  WHERE s."PurchaseOrderId"=pl."PurchaseOrderId" AND s."ProductId"=pl."ProductId"), 0)) > 0.001;  -- 0
```

Then `GET /health` → 200, and optionally the regression suite against a copy (never production - it creates KPROOF
data and changes the global `Inventory.KitchenStoreManagedFrom` setting, which `run.mjs` puts back at the end). It targets
the API at `AMS_API_URL` (default `http://localhost:5280`) and the database named by `AMS_KPROOF_DB` (default
`ams_modular`), in the `ams-modular-postgres` container (LOCAL) or on `localhost:5544` (CLOUD). Steps (FIX-4 m9, V9):

1. **Restore the copy as `ams_modular_<name>`** (for example `ams_modular_uatcopy`) - the suite's target guard refuses
   any database not named `ams_modular` or `ams_modular_<name>`. In LOCAL mode the copy must live in the
   `ams-modular-postgres` dev container (the suite runs `psql` there); in CLOUD mode on `localhost:5544`.
2. **Seed the kproof users first** - a UAT or production copy has none: `scripts/cloud-seed-users.sh` (CLOUD) or
   `node scripts/kproof/seed-users.mjs` (LOCAL), against an API instance pointed at the copy.
3. Point an API instance at the copy (`ConnectionStrings__DefaultConnection`), give the suite the same
   `AMS_SEED_ADMIN_PASSWORD` / `AMS_ADMIN_*` credentials, and **confirm the target by name** with `AMS_KPROOF_CONFIRM`
   (it must equal `AMS_KPROOF_DB`, or the suite stops before any API call):

```bash
AMS_API_URL=http://localhost:5281 AMS_KPROOF_DB=ams_modular_uatcopy AMS_KPROOF_CONFIRM=ams_modular_uatcopy node scripts/kproof/proofs/run.mjs
```

## 5. Rollback = restore the backup

**Everything written after the deploy is lost** - the restore brings back the pre-deploy database. Dump the current
database first (FIX-4 m9), so those writes can still be read and re-entered by hand.

The chain's migrations are not reversible: `FIX5MealCost.Down()` throws (the costing tables' data is gone - restore the
pre-FIX-5 dump, or read the V11 CSVs), and `SESplitRelease.Down()` throws `NotSupportedException` (the old single-column
unique index can't be recreated once a plan has several live requests, and the dropped column can't hold several links),
and data backfills (seasons, stamps, history rows, shares, deactivated duplicate prices) are not undone by any `Down`.

```bash
# API stopped
pg_dump -h <host> -p <port> -U postgres -Fc -d ams_modular -f ams_modular_before_rollback_<date>.dump   # check size > 0
dropdb -h <host> -p <port> -U postgres ams_modular
createdb -h <host> -p <port> -U postgres ams_modular
pg_restore -h <host> -p <port> -U postgres -d ams_modular --no-owner ams_modular_pre_kitchen_<date>.dump
```

Then deploy the previous API build.

## 6. KL and KLF (kitchen warehouses, extras without approval, «جهات الصرف» removed)

`KLExtrasNoApproval` and `KLA6KitchenWarehouses` already ran in production on 2026-12-05 (see the comment in
`KLExtrasNoApproval`); they are shipped and never edited. This section is for any other copy (UAT, a restored dump) and for
`KLFRemoveDestinations`.

1. **Dump first** (section 1). `KLExtrasNoApproval` deletes Pending and Rejected extras and their history;
   `KLFRemoveDestinations` drops the destinations table and two columns. Neither `Down` brings data back.
2. **Pre-checks** (read-only):

```sql
-- KLExtrasNoApproval (only if it has not run yet): the extras it will delete. Stop if the second count is not 0 -
-- an extra that already reached a line or a request must not be deleted.
SELECT count(*) AS extras_to_delete FROM kit."ProductionExtras" WHERE "Status" IN (1, 3);
SELECT count(*) AS referenced FROM kit."ProductionExtras" e
 WHERE e."Status" IN (1, 3)
   AND (EXISTS (SELECT 1 FROM kit."ProductionLineIngredients" i WHERE i."ExtraId" = e."Id")
     OR EXISTS (SELECT 1 FROM kit."MaterialRequests" r WHERE r."ExtraId" = e."Id"));

-- KLFRemoveDestinations: both must be 0, or the migration stops with a message.
SELECT count(*) AS destinations FROM kit."DistributionDestinations";
SELECT count(*) AS destination_mode FROM kit."MealDistributions" WHERE "Mode" = 3;

-- The kitchen warehouse list and the default the store retirement will use.
SELECT kw."WarehouseId", w."NameAr", w."IsActive", kw."IsDefault", kw."IsActive" AS listed
  FROM kit."KitchenWarehouses" kw JOIN inv."Warehouses" w ON w."Id" = kw."WarehouseId" ORDER BY kw."SortOrder";

-- What the hidden kitchen store still holds (moved to the default at the first boot).
SELECT w."NameAr", b."ItemId", b."ActualQty" FROM inv."StockBalances" b
  JOIN inv."Warehouses" w ON w."Id" = b."WarehouseId"
 WHERE w."KitchenId" IS NOT NULL AND w."IsActive" AND b."ActualQty" <> 0;
```

3. `KLFRemoveDestinations` also fixes an inactive default kitchen warehouse: it moves the default to the first active
   listed warehouse. If none is active it leaves the list alone and the store retirement reports the problem.
4. **After the first boot:** `GET /api/kitchen/warehouses/store-retirement` must answer `None` or `Done`. `Failed` gives the
   code and the message - fix it (usually: set an active default in «مخازن المطبخ») and run
   `POST /api/kitchen/warehouses/store-retirement/run`. The boot log line `KitchenStoreRetirement` also prints how many
   closed lines still hold materials; they stay with their line until returned by hand (owner decision 2026-12-09) and
   are listed at `GET /api/kitchen/production-lines/leftovers`.
5. **Counts after deploy:** catalog 178 (`deploy/migrate/expect.env`).
