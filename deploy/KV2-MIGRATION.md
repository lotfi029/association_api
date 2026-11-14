# KV2 migrations (with INV3)

Applied by `deploy/migrate/run.sh` in `MIGRATION_CONTEXTS` order - Inventory before Kitchen. Every one is forward-only; the rollback
is the pre-release `pg_dump` (see `docs/KV2-RELEASE-RUNBOOK.md`).

| Context | Migration | What it does | Data |
|---|---|---|---|
| Inventory | `INV3_P1_Reset` | INV3: deletes every `inv` row, drops `inv_legacy` | **deletes** (guarded) |
| Inventory | `INV3_P2_Masters`, `INV3_P3_Engine` | INV3 items, balances, ledger, the five documents | schema |
| Inventory | `INV3_K1_KitchenRef` | KV2-K3: `StockDocuments.KitchenLineId` + the kitchen external reference | schema |
| Inventory | `INV3_K6_PoDeliveryDate` | KV2-K6: `PurchaseOrders.RequestedDeliveryDate` | schema |
| Kitchen | `KV2Reset` | ADR-KV2-3: deletes every transactional `kit` row (their product / batch ids dangle after `INV3_P1_Reset`); kitchens, staff, seasons, season sponsors and meal headers are kept | **deletes** (guarded) |
| Kitchen | `KV2Schema` | the KV2 model: requests, lines, runs, plans, recipe versions, destinations, meal batches / distributions, the deletion log, `kit.purge_rows`, the insert-only triggers | schema |
| Kitchen | `KV2K6Supply` | material-request purchase columns, movement kind 7 | schema |

## The reset guard (V1)

`run.sh` refuses while `INV3_P1_Reset` or `KV2Reset` is pending (absent from `__EFMigrationsHistory`, a brand-new database included)
unless `AMS_ALLOW_DATA_RESET=1` is set **for that deploy**. `cloud-setup.sh` and `fresh-acceptance.sh` apply migrations without the
guard (development and scratch databases).

## Checks after the deploy

```sql
-- kitchen tables and their insert-only triggers
SELECT count(*) FROM pg_tables WHERE schemaname = 'kit';
SELECT tgrelid::regclass, tgname FROM pg_trigger WHERE tgname LIKE 'trg_%insert_only%' OR tgname LIKE 'trg_%no_truncate%' ORDER BY 1;
-- the purge function exists and is SECURITY DEFINER
SELECT proname, prosecdef FROM pg_proc WHERE proname = 'purge_rows';
-- no kitchen row points at a missing inventory item (run after the first kitchen data is entered)
SELECT count(*) FROM kit."RecipeVersionIngredients" r WHERE NOT EXISTS (SELECT 1 FROM inv."Items" i WHERE i."Id" = r."ItemId");
```

`deploy/migrate/checks.sh` verifies the permission catalog (213) and role counts from `expect.env`, and the Finance money checks.
