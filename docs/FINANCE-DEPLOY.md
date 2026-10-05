# Finance deploy runbook (the `finance` chain: F0-F9)

How to take a database from `master` (the Kitchen chain, catalog 161, no `fin` schema) to `finance`, check it, and roll it
back. Written by F9. Every step is idempotent except the restore. **Never promote the dev database** - it holds KPROOF test
data and hand-shifted test rows; build UAT and production from migrations only.

**What the chain adds.** One new module (`Finance`, schema `fin`, 15 tables, 8 sequences, 4 insert-only triggers, 2
migrations: `InitialFin`, `F3LiveReversalIndex`), 23 permissions (catalog 161 → **184**), two seeded roles (`FinanceManager`
23, `Accountant` 17), two seeded funds and seven categories, six settings, and three cross-module changes: Inventory
publishes `VendorReceiptConfirmed`/`VendorReceiptCancelled` from receipt confirm/cancel; the Kitchen contracts gain two
search methods; `/api/suppliers/lookup` admits two Finance permissions. **No existing table is altered** - Inventory,
Kitchen, Suppliers and Beneficiaries have no migration in this chain.

## Rev. 2 + R2-FIX-1 + R2-FIX-2 (the `finance-r2` chain) - what changes in this runbook

The sections below were written for the v1 chain (F0-F9). On top of it, rev. 2 (L1-L8) and R2-FIX-1 add:

- **Migrations:** `FinanceR2` (rev. 2: loans, entries, assets, payroll) and `FinanceR2b` (R2-FIX-1: `Loans.IsOpeningBalance`,
  `Loans.OpeningAsOfDate`, `LoanAllocations.TransactionId` nullable + `IsOpening`, CHECKs `CK_Loans_OpeningAsOf` and
  `CK_LoanAllocations_Opening`; no table). Section 3's loop applies them like any other (one idempotent script per context).
- **Counts after (replace section 4's v1 figures):** `fin` tables **30**, `fin` sequences **12**; catalog **200**; Admin 200,
  FinanceManager **39**, Accountant **25**, LoansOfficer **3**, every non-Finance role unchanged (Cook 25, Employee 3, HR 27,
  InventoryManager 78, KitchenManager 45, Manager 7, Storekeeper 39).
- **Three money checks, not two** - all must return no rows: `fin_balance_check.sql`, `fin_sponsorship_check.sql` and
  **`fin_loan_check.sql`** (installments = live allocations, collected = live allocations, the schedule, the payout, each
  collection, and since R2-FIX-1 the filled-prefix «prefix» and «opening» invariants).
- **Startup repair:** `LoanRepackSeeder` runs on every boot after the Finance seeder. On a database with no pre-fix re-pack
  hole (production, a fresh database) it reads once and changes nothing. R2-FIX-2 (F-4): it logs every repair at Warning
  («Loan re-pack: loan LN_… repaired - n allocation rows reversed and m re-inserted, marked with collection reversal REV_…»),
  every hole it cannot repair at Warning («… skipped»), and one Information summary per boot («Loan re-pack: … repaired, …
  skipped» or «no loan with an installment hole»). **First boot on an existing rev. 2 database** (one that ran `finance-r2`
  before R2-FIX-1): take the section 1 `pg_dump`, run `fin_loan_check.sql`, boot, read the «Loan re-pack» lines from the API
  log, then run `fin_loan_check.sql` again - it must return no rows. A «skipped» line is a hole to investigate by hand.
- **Existing loans at go-live are opening loans** (`POST /api/finance/loans/opening`, Loans.Setup): the borrower, product,
  dates and the amount collected so far, as of a date - no payout or collection documents and no cash movement, because the
  loan fund's opening balance already reflects them. Do not enter past loans as back-dated payouts and collections. E4 and E6
  refuse the Assets and Loans places (`Entry.SystemPlaceNotAllowed`); opening assets are assets of source Opening.

**Production starts from the migrations + the seeder only; no kproof data.** Never run `scripts/cloud-kproof-data.sh`,
`scripts/cloud-seed-users.sh` or any `scripts/kproof/proofs/*.mjs` runner against production - they create `KPROOF-` users,
funds, loans and documents. `scripts/kproof/sql/dev-r2-residue.sql` (read-only) lists the known rev. 2 test residue of a dev
database and returns 0 rows on a clean one.

## 0. Requirements

- **PostgreSQL 15 or later** (the Kitchen chain already needs it for `NULLS NOT DISTINCT`). Check: `SHOW server_version;`.
- The ICU collation `ar_eg_icu` (created by the HR migration; `InitialFin` also creates it `IF NOT EXISTS`).
- The .NET SDK and `dotnet-ef` (the repo's tool manifest) on the machine that generates the scripts.
- The API stopped while the scripts run (the background loops and the outbox must not write mid-migration).
- **Secrets, as for the Kitchen chain:** `ConnectionStrings:DefaultConnection`, `JwtSettings:Key`, `AMS_SEED_ADMIN_PASSWORD`
  (a fresh clone needs all three from `README.md` before `dotnet run` starts). Finance adds none.
- A writable `FileStorage:RootPath` (Finance attachments go to `<root>/Finance/Transaction/<id>/`), outside the content root.

## 1. Back up (always)

```bash
pg_dump -Fc -h <host> -p <port> -U postgres -f ams_modular_pre_finance_<date>.dump ams_modular
ls -l ams_modular_pre_finance_<date>.dump   # must be > 0 bytes
```

Keep the dump until the post-checks pass and the API has run for a day. The dump is the rollback (section 5).

## 2. Pre-checks (read-only; run with `psql -v ON_ERROR_STOP=1`)

```sql
-- a) the database is at the end of the Kitchen chain (no fin schema yet, catalog 161's role claims)
SELECT count(*) AS fin_tables FROM pg_tables WHERE schemaname = 'fin';                       -- 0 before, 15 after
SELECT r."Name", count(*) FROM hr."AspNetRoleClaims" c JOIN hr."AspNetRoles" r ON r."Id" = c."RoleId" GROUP BY 1 ORDER BY 1;
-- expected before: Admin 161, Cook 25, Employee 3, HR 27, InventoryManager 78, KitchenManager 45, Manager 7, Storekeeper 39

-- b) the collation Finance's Arabic name columns use
SELECT collname FROM pg_collation WHERE collname = 'ar_eg_icu';                              -- 1 row

-- c) vendor receipts already confirmed: Finance does NOT backfill them (R8) - record the count so nobody expects drafts for them
SELECT count(*) AS confirmed_vendor_receipts
FROM inv."StockReceipts" r JOIN sup."Suppliers" s ON s."Id" = r."SupplierId"
WHERE r."Status" = 2 AND s."SupplierType" = 1;   -- Confirmed receipts, Vendor suppliers
```

## 3. Migrate - one idempotent script per context, in `SchemaOrder`

`BuildingBlocks.Web.ModuleDependencyOrder.SchemaOrder`: **shared, hr, inventory, suppliers, beneficiaries, kitchen, finance**.
The design-time factories hard-code the dev connection string, so never point `dotnet ef database update` at another
database - generate scripts and apply them with `psql`. On a database already at `master` only `FinanceDbContext` has
anything to apply; the other six scripts are no-ops (idempotent), and running all seven in order is the safe habit:

```bash
for pair in \
  "SharedDbContext src/BuildingBlocks/BuildingBlocks.csproj" \
  "HrDbContext src/Modules/Hr/Hr.Infrastructure/Hr.Infrastructure.csproj" \
  "InventoryDbContext src/Modules/Inventory/Inventory.Infrastructure/Inventory.Infrastructure.csproj" \
  "SuppliersDbContext src/Modules/Suppliers/Suppliers.Infrastructure/Suppliers.Infrastructure.csproj" \
  "BeneficiariesDbContext src/Modules/Beneficiaries/Beneficiaries.Infrastructure/Beneficiaries.Infrastructure.csproj" \
  "KitchenDbContext src/Modules/Kitchen/Kitchen.Infrastructure/Kitchen.Infrastructure.csproj" \
  "FinanceDbContext src/Modules/Finance/Finance.Infrastructure/Finance.Infrastructure.csproj"; do
  set -- $pair
  dotnet ef migrations script --idempotent --context "$1" --project "$2" --startup-project "$2" -o "$1.sql"
  psql -h <host> -p <port> -U postgres -d ams_modular -v ON_ERROR_STOP=1 -q -f "$1.sql"
done
```

Each script runs every missing migration in its own transaction and stops at the first error (nothing half-applied). Run
`psql` from a **UTF-8** shell: the seeders write Arabic through the API, not through SQL, but a corrupted pipe would
corrupt any Arabic you insert by hand (the H4 note; on Windows use Git Bash, never a PowerShell pipe).

Then start the API once: the seeders run, all idempotent, and create nothing on a second boot:

- `FinanceSeeder` (from `FinanceModule.SeedAsync`): the funds «صندوق الخير العام» (General) and «صندوق المطبخ» (Kitchen), the
  seven categories, the six settings.
- `FinanceRoleSeeder` (from `HrModule.SeedAsync`, after `KitchenRoleSeeder`): the roles `FinanceManager` and `Accountant`, once,
  behind the marker `Seed.FinanceRolesV1` in `hr.settings`. Admin gets every permission on every boot (`RoleClaimSeeder`).

**No opening balances, no accounts and no sponsorships are seeded.** After the first boot a FinanceManager creates the
accounts (with their opening balances - each one becomes a ledger row through the money engine) and grants fund access.

## 4. Post-checks

```sql
-- catalog 184: GET /api/permissions/catalog as Admin (Hr 38 + Inventory 57 + Kitchen 49 + Suppliers 8 + Beneficiaries 9 + Finance 23)
SELECT r."Name", count(*) FROM hr."AspNetRoleClaims" c JOIN hr."AspNetRoles" r ON r."Id" = c."RoleId" GROUP BY 1 ORDER BY 1;
-- expected: Accountant 17, Admin 184, Cook 25, Employee 3, FinanceManager 23, HR 27, InventoryManager 78, KitchenManager 45,
--           Manager 7, Storekeeper 39     (every non-Finance role is unchanged)

SELECT count(*) FROM pg_tables WHERE schemaname = 'fin';                                     -- 15
SELECT count(*) FROM pg_sequences WHERE schemaname = 'fin';                                  -- 8
SELECT "Kind" || ' ' || "NameAr" FROM fin."Funds" ORDER BY "Kind";                           -- 1 صندوق الخير العام / 2 صندوق المطبخ
SELECT count(*) FROM fin."TransactionCategories";                                            -- 7
SELECT "Key" FROM fin."Settings" ORDER BY 1;                                                 -- 6 keys

-- no foreign key crosses the fin boundary, in either direction (C8)
SELECT count(*) FROM pg_constraint c
JOIN pg_namespace n1 ON n1.oid = c.connamespace
JOIN pg_class rt ON rt.oid = c.confrelid JOIN pg_namespace n2 ON n2.oid = rt.relnamespace
WHERE c.contype = 'f' AND (n1.nspname = 'fin') <> (n2.nspname = 'fin');                      -- 0

-- the ledgers are insert-only: 4 triggers (row + no-truncate on MoneyLedger and on TransactionStatusHistory)
SELECT c.relname || ' : ' || t.tgname FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid
WHERE NOT t.tgisinternal AND c.relnamespace = 'fin'::regnamespace ORDER BY 1;
```

**The two money checks** - run them on any database that has Finance data, any time, and after every incident. Both must
return **no rows**:

```bash
psql -h <host> -p <port> -U postgres -d ams_modular -At -v ON_ERROR_STOP=1 -f scripts/kproof/sql/fin_balance_check.sql
psql -h <host> -p <port> -U postgres -d ams_modular -At -v ON_ERROR_STOP=1 -f scripts/kproof/sql/fin_sponsorship_check.sql
```

`fin_balance_check.sql`: an account whose `Balance` ≠ Σ its ledger rows, or a ledger row whose fund ≠ its account's fund.
`fin_sponsorship_check.sql`: an installment whose `PaidAmount` ≠ Σ its live allocations, an approved payment whose live
allocations ≠ its amount, or a live allocation of a payment that is not approved. **A row from either is a real
discrepancy: stop, take a dump, and investigate before anyone approves anything else.**

Then `GET /health` → 200. **Vendor-receipt integration smoke test** (needs the background loops on, the default): confirm a
goods receipt from a *vendor* supplier into a main warehouse; within a few seconds `shared.outbox_messages` holds a
`Finance.Contracts.Events.VendorReceiptConfirmed` row with `processed_utc` set, `shared.inbox_messages` has a row for
`Finance.Infrastructure.IntegrationEvents.VendorReceiptConfirmedHandler`, and `fin."FinancialTransactions"` has a Draft expense
with that `SourceReceiptId`. A *donor* receipt must raise nothing. **`BackgroundLoops:Enabled=false` stops the outbox** -
no draft appears while it is off (by design; the events wait in the outbox and are delivered when it is on).

Optionally the regression suite against a **copy** (never production - it creates KPROOF data): the same steps as
`docs/KITCHEN-DEPLOY.md` §4 (restore the copy as `ams_modular_<name>`, seed the kproof users, point an API at it, confirm
the target by name with `AMS_KPROOF_CONFIRM`), then `node scripts/kproof/proofs/run.mjs`. The suite is 143 proofs: the
Kitchen chain's 86 plus `fin1..fin8` (57). **Run it with the background loops ON** - `ks2`, `se2` and `fin6` need the outbox.

## 5. What the operator must know

- **Maker-checker.** By default (`Finance.RequireDifferentApprover = false`, O3) a user who holds `Finance.Transactions.Approve`
  may approve what they created. Set it to `true` (`PUT /api/finance/settings/Finance.RequireDifferentApprover`, Admin) to
  forbid it (409 `Finance.SelfApproval`; reconciliation: `Reconciliation.SelfApproval`).
- **Fund scope.** Accountants see every fund by default (`Finance.Funds.AllFunds`). A kitchen-only accountant is: role
  Accountant + a per-user deny of `Finance.Funds.AllFunds` + a `FundAccess` row for the Kitchen fund. The user must sign
  in again for a permission override to reach the token.
- **Vendor receipts make Draft expenses, never money.** An accountant picks the account, checks the amount (0 «بلا سعر»
  when the receipt lines carry no price), submits; a manager approves. A cancelled receipt cancels its draft, or flags an
  approved expense `NeedsReview` - it never reverses money by itself. Receipts confirmed before this deploy get no draft.
- **A reconciled period is closed.** After a reconciliation of an account at date D is approved, no document dated on or
  before D can be approved on that account (409 `Finance.PeriodReconciled`); reverse instead (a reversal is dated today).
- **Reversal is the only way to undo approved money**, at most once per document, and it can itself be refused when the
  original credit has since been spent (409 `Finance.InsufficientBalance` at approval).
- **Exports need `Finance.Reports.Export`**; every report is fund-scoped.
- **A localized error needs a resx entry** (`Finance.*`, `Sponsorship.*`, `Reconciliation.*`, `Report.ExportNotPermitted`
  in both `ErrorMessages.resx` and `ErrorMessages.en.resx`); a missing one falls back to the English description.

## 6. Rollback = restore the backup

**Everything written after the deploy is lost** - the restore brings back the pre-deploy database. Dump the current
database first, so those writes can still be read and re-entered by hand.

`InitialFin.Down()` drops every `fin` table, sequence and trigger, and the `fin` data (accounts, ledger, sponsorships) goes
with them; nothing else in the chain has a `Down` to run. **Do not roll back Finance while money has moved without exporting it first**:

```bash
# API stopped
pg_dump -h <host> -p <port> -U postgres -Fc -d ams_modular -f ams_modular_before_rollback_<date>.dump   # check size > 0
psql -h <host> -p <port> -U postgres -d ams_modular -At -c "\copy (select * from fin.\"MoneyLedger\" order by \"PostedAtUtc\") to 'fin_ledger_<date>.csv' with (format csv, header true, encoding 'UTF8')"
dropdb -h <host> -p <port> -U postgres ams_modular
createdb -h <host> -p <port> -U postgres ams_modular
pg_restore -h <host> -p <port> -U postgres -d ams_modular --no-owner ams_modular_pre_finance_<date>.dump
```

Then deploy the previous API build. Vendor-receipt events already in `shared.outbox_messages` that the old build cannot resolve
(`Finance.Contracts.Events.…` no longer exists) would block the outbox's sweep at that message - the restore removes them
with the rest of the post-deploy writes; if you roll the **code** back without restoring the database, delete the unprocessed
`Finance.Contracts.Events.%` rows first:

```sql
DELETE FROM shared.outbox_messages WHERE processed_utc IS NULL AND type LIKE 'Finance.Contracts.Events.%';
```
