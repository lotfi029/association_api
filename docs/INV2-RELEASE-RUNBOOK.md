# INV2 release runbook (inventory simplification: stock entries + stock counts)

**Release API and web together; never merge or deploy one alone.** The API release deletes the old inventory routes
(`/api/inventory/receipts`, `/distributions`, `/returns`, `/transfers`, `/adjustments`, `/kitchen-issues`,
`/kitchen-return-receipts`, `/documents`) and 29 permissions that the current web reads. The new web reads routes the
old API does not have.

| | API | Web |
|---|---|---|
| PR | lotfi029/association_api#41 | lotfi029/association_web#26 |
| Branch | `claude/festive-mayer-tn3amq` | `claude/festive-mayer-tn3amq` |
| Migrations (Inventory, in order) | `INV2_S1_StockEntries` (additive: new tables, sequences, columns), then `INV2_S5_MigrateDocuments` (copies the old documents, moves 15 old tables to `inv_legacy`) | — |
| Catalog after | **188** (Inventory 40) | mirror 188 |
| `inv` tables after | 28 in `inv` + 15 in `inv_legacy` | — |

Production deploys from `master`; a merge in either repo deploys itself (`docs/DEPLOY-HOSTINGER.md` §5, §9).
**Merge out of hours, API first, then the web at once, with nobody using the app in between.**

Every command below runs on the VPS from `/opt/ams` unless it says otherwise (`source ./lib.sh` gives `db_psql`).

---

## 0. Before the release

1. Read `docs/INV2-RUN-STATE.md` (DECISIONS, DEVIATIONS, SKIPPED PROOFS, OPEN QUESTIONS) and `docs/INV2-RUN-REPORT.md`.
2. **Finish or cancel open drafts** of the old documents if you can (not required: drafts migrate as Draft entries).
   Dispatched transfers migrate as InTransit entries and Pending kitchen returns as Draft KitchenReturn entries; both are
   received through the new screens after the release.
3. **Custom roles.** `Seed.InventorySimplifyGrantsV1` copies every holder of an old document permission to its new name,
   and `Seed.InventorySimplifyV1` then removes the old names (denies are carried over). Nothing to do by hand; the
   marker texts in `hr.settings` record the counts.
4. **Production rehearsal (P10 — SKIPPED in the INV2 run, no production dump was available).** Restore a fresh production
   dump into a scratch database, apply the release's idempotent scripts with the production mechanism
   (`deploy/migrate/run.sh`), then run `bash scripts/inv2/verify.sh <scratch> <baseline>` — invariants must be identical.
   Do this before step 2.

## 1. Read-only checks on production (before anything else)

```bash
source ./lib.sh
db_psql -c "select tableowner from pg_tables where schemaname='inv' and tablename='StockTransactions';"
```

The owner must be the `POSTGRES_USER` the migrate step connects as (S5 disables the ledger's row trigger for one
statement, which needs ownership).

## 2. Backups and the baseline

`deploy.sh` takes its own dump, but take one first and copy it off the VPS:

```bash
docker compose -f compose.prod.yml exec -T db sh -c 'pg_dump -U "$POSTGRES_USER" -Fc "$POSTGRES_DB"' > backups/pre-inv2-$(date +%Y%m%d_%H%M).dump
```

Record the stock and ledger baseline (from the API repo's `scripts/inv2/`, copied to the VPS):

```bash
bash scripts/inv2/baseline.sh "$POSTGRES_DB" backups/inv2-pre-$(date +%Y%m%d).txt
```

## 3. Merge and deploy

1. Merge API PR #41 (CI green). Wait for the deploy to finish (`checks.sh` must pass: catalog **188**).
2. Merge web PR #26 straight after.

`deploy/migrate/expect.env` on the release commit already carries the new counts (catalog 188).

## 4. After the deploy

```bash
bash scripts/inv2/verify.sh "$POSTGRES_DB" backups/inv2-pre-<date>.txt
db_psql -c "select count(*) from pg_tables where schemaname='inv_legacy';"                              # 15
db_psql -c "select tgenabled from pg_trigger where tgname='trg_stock_transactions_immutable';"          # O
db_psql -c "select \"Key\", \"Description\" from hr.settings where \"Key\" like 'Seed.InventorySimplify%';"  # both markers
```

`verify.sh` must report the stock and ledger invariants **identical**.

In the browser (as an inventory manager and as a storekeeper):

- «حركات المخزون» lists the migrated documents with their old numbers (`RCV_…`, `DST_…`, `TRF_…`); search finds one by
  number; a new entry gets `IN-` / `OUT-` / `TRF-`.
- «الجرد» lists the migrated adjustments.
- Receive a migrated in-transit transfer and a waiting kitchen return, if any exist.
- An old bookmark (`/inventory/receipts?open=<id>`, `/inventory/documents/receipt/<id>`) opens the same document.

## 5. Rollback

- **Right after the deploy, before anyone acts on a migrated document:** the migration's Down is exact (proved Up → Down
  → row-level hashes identical, `scripts/inv2/rowhash.sql`). `./rollback.sh <previous-api-sha> <dump> <previous-web-sha>`
  restores images and the dump (`docs/DEPLOY-HOSTINGER.md` §6). The Down refuses, changing nothing, once a migrated
  document was changed through the new API or a new entry points at a migrated one.
- **Otherwise:** restore the pre-INV2 dump (data entered after the release is lost — re-enter it).

Full migration detail: `deploy/INV2-MIGRATION.md`.

## 6. Later (a separate release, owner sign-off required — NOT part of INV2)

After the owner has used the new screens and signed off, drop the history schema and the receipt back-pointers:

```sql
-- INV2 D9 follow-up (plan S9). Owner sign-off required. Not built and not run in the INV2 run.
DROP SCHEMA inv_legacy CASCADE;
ALTER TABLE inv."ProductBatches" DROP COLUMN "SourceReceiptId";
ALTER TABLE inv."LendableUnits" DROP COLUMN "SourceReceiptId";
```

Build it as an EF migration on its own branch, with a fresh dump taken first.

## Sign-off table

| Step | Done by | Result |
|---|---|---|
| Rehearsal on a production copy (`verify.sh` identical) | | |
| Owner of `inv."StockTransactions"` | | |
| Dump + baseline | | |
| API deploy, `checks.sh` (catalog 188) | | |
| Web deploy | | |
| `verify.sh` identical; inv_legacy 15; trigger O; markers | | |
| Browser checks | | |
