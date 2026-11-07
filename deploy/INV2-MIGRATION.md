# INV2 — migrating the old inventory documents (runbook)

**Release API and web together; never merge or deploy one alone.** The API release deletes the old inventory routes
(`/api/inventory/receipts`, `/distributions`, `/returns`, `/transfers`, `/adjustments`, `/kitchen-issues`,
`/kitchen-return-receipts`, `/documents`) that the current web reads.

## What the migration does

`INV2_S5_MigrateDocuments` (Inventory context) runs in one transaction (the deploy applies each context's idempotent
script with `psql -v ON_ERROR_STOP=1 --single-transaction`, as the superuser that owns `inv."StockTransactions"`):

1. Copies every old document into `inv."StockEntries"` / `inv."StockCounts"` with the **same id and number** (D5):
   receipts → Receipt/Donation|Purchase, distributions → Issue/Family (+ proof files → `inv."Attachments"`, same ids),
   returns → Receipt/FamilyReturn or Issue/SupplierReturn, transfers → Transfer (Dispatched → InTransit, Received →
   Submitted), kitchen issues → Issue/Kitchen, kitchen return receipts → Receipt/KitchenReturn, adjustments → counts.
2. Items: a submitted receipt's lines are its original ledger rows (one per line, with the real batch); a Draft receipt
   keeps its old lines with no batch; every other item table is copied with its own ids (A6).
3. The ledger: **only `SourceDocumentType` changes** (old type → `StockEntry`, adjustments → `StockCount`), with the
   immutability row trigger disabled for that one statement and enabled again in the same transaction.
   `inv."Stock"` and every ledger quantity, product, warehouse and batch are untouched.
4. Backfills `ProductBatches.SourceEntryId` / `LendableUnits.SourceEntryId` from `SourceReceiptId` (same ids).
5. Post-checks inside the transaction (any failure aborts everything): trigger enabled; no old type left; every ledger
   row resolves; one new row per old document per status; receipt line groups equal the ledger; no old number uses a
   new prefix (`IN-`/`OUT-`/`TRF-`/`CNT-`).
6. Moves the 15 old tables to schema **`inv_legacy`** (D9). Nothing is dropped.

## Before the deploy

1. Take a full dump: `pg_dump -Fc -U <superuser> <db> > ../backups/pre-INV2-<date>.dump` (outside the repo).
2. Confirm the migration role owns `inv."StockTransactions"` (it disables a trigger):
   `select tableowner from pg_tables where schemaname='inv' and tablename='StockTransactions';` must be the
   `POSTGRES_USER` the migrate step connects as.
3. Record the baseline: `bash scripts/inv2/baseline.sh <db> ../backups/inv2-pre-<date>.txt`.
4. **Production rehearsal (P10, skipped in the INV2 run — no production dump was available):** restore the production
   dump into a scratch database, apply the release's Inventory script there with the same flags, then
   `bash scripts/inv2/verify.sh <scratch> ../backups/inv2-pre-<date>.txt` (invariants identical) before deploying.

## After the deploy

1. `bash scripts/inv2/verify.sh <db> ../backups/inv2-pre-<date>.txt` — the stock and ledger invariants must be identical.
2. `select count(*) from pg_tables where schemaname='inv_legacy'` = 15.
3. `select tgenabled from pg_trigger where tgname='trg_stock_transactions_immutable'` = `O`.
4. Smoke: open a migrated receipt, distribution and transfer by number in the web (search), and the stock-entries list.

## Rolling back

- **The full rollback is the pre-INV2 dump** (images back to the previous release, the dump restored —
  `docs/DEPLOY-HOSTINGER.md` §6). Use it whenever the new API has booted, which is always the case after a deploy.
- **The migration's Down restores the data only.** `dotnet ef migrations script INV2_S5_MigrateDocuments <previous>
  --context InventoryDbContext`, applied with the same psql flags, is exact for the inventory rows (proved Up → Down →
  row-level hashes identical, `scripts/inv2/rowhash.sql`) and refuses, changing nothing, once a migrated document was
  changed through the new API or a new entry points at a migrated one. It does **not** bring back:
  - the 29 old document permissions: the API's first boot ran `Seed.InventorySimplifyV1`, which removed them from role
    claims, user claims and overrides, and the old seeders' one-time markers never grant them again;
  - `ams_app`'s write grants on the 15 tables (revoked while they sat in `inv_legacy`): re-run `deploy/migrate/99-grants.sql`
    from the previous release.
  So after a Down the old roles and per-user grants must be restored by hand — prefer the dump.

## Later (not part of this release)

After the owner signs off, drop the legacy tables in a separate release:

```sql
-- INV2 D9 follow-up, owner sign-off required. Not built in the INV2 run.
DROP SCHEMA inv_legacy CASCADE;
```
