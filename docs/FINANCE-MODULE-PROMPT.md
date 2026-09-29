# Claude Code prompt — Finance (Accountant) module, backend

Paste this into a fresh session opened at `D:\Freelance\Association\repos\accosiation_api`. The plan is `D:\Freelance\Association\docs\FINANCE-MODULE-PLAN.md`. Execute it one session at a time (F0 → F9). `PROGRESS.md` is the resume point: if a `## FINANCE F<n>` entry already exists, continue from the next session.

---

## Read before writing anything

1. `CLAUDE.md`: the Rules, `## No tests` (AMS0001/AMS0002), the split-sup-ben section, the Kitchen section (K0 outbox/inbox findings, KitchenRoleSeeder markers, FIX-1 readiness lock, FIX-3 C8 supplier lookup rule, C10 no-N+1 rule, C11 suite, FIX-5 permission cleanup).
2. `FINANCE-MODULE-PLAN.md`. Decisions **D-FIN-1…4 are the owner's — do not re-open them.** D-FIN-5…24 are defaults; apply them unless the owner changed them.
3. Templates in the code:
   - `src/Modules/Kitchen` — the newest module: four projects, permission source + `ExpectedCount`, scope context (`IKitchenContext`, `ApplyKitchenScope`, `EnsureKitchenInScopeAsync`) → copy it for **fund scope**; `KitchenStockEngine` + insert-only ledger → copy it for **`MoneyLedgerEngine`** + `MoneyLedger`; `MaterialsIssuedToKitchenHandler` → the idempotent **event handler** shape.
   - `src/Modules/Hr/Hr.Infrastructure/Seeding/KitchenRoleSeeder.cs` → `FinanceRoleSeeder` (`Seed.FinanceRolesV1`).
   - `src/Modules/Inventory` — the receipt confirm / cancel handlers (where F6 publishes), `ContributionKind` (the Money boundary).
   - `scripts/kproof/` — `lib.mjs` (DB guard), `run.mjs`, `seed-users.mjs`.
4. `src/BuildingBlocks/Outbox/*` and `Events/*` — the outbox retries a throwing handler **forever**.

## Branch and hygiene

- **Check first:** PR #9 (`kitchen-fix6`) is merged into master. If not, **stop and tell me**.
- Create branch `finance` from master. One commit per session (`F<n>: <summary>`). **No push, no merge.**
- After every session: `dotnet build Ams.Modular.slnx -warnaserror`; `dotnet format Ams.Modular.slnx --verify-no-changes` (run `dotnet format` after every `migrations add`); `has-pending-model-changes` clean for every context; `scripts/kproof/sql/fin_balance_check.sql` → 0 rows (from F2 on); secret grep 0; no test projects.
- Every new `Error.Code` → both `ErrorMessages.resx` (Arabic) and `ErrorMessages.en.resx`. FluentValidation messages in Arabic at the rule.
- Before any session that migrates the dev DB: `pg_dump -Fc` into `docs/finance-baseline/` (git-ignored). **Never drop the dev database.** Fresh-DB proofs use `ams_modular_fin_fresh`; scratch migrations via `dotnet ef migrations script` + `psql`, never `database update` with an env override (design-time factories ignore it).
- Suite runs: `AMS_KPROOF_DB=ams_modular AMS_KPROOF_CONFIRM=ams_modular node scripts/kproof/proofs/run.mjs`. Add each session's proofs to `scripts/kproof/proofs/fin<n>.mjs` and register them in `run.mjs`.

## The five things most likely to go wrong

1. **Balance integrity (F2–F4, F7).** `FinancialAccounts.Balance` is written **only** by `MoneyLedgerEngine`, with `UPDATE … SET "Balance" = "Balance" + @delta WHERE "Id" = @id AND "Balance" + @delta >= 0 AND "IsActive"`, accounts in **Id order**, ledger rows in the same transaction. Prove with two concurrent approvals as a **non-admin** accountant/manager pair: one 200, one 409 `Finance.InsufficientBalance`, and `fin_balance_check.sql` returns 0 rows. Quote both responses and the psql output.
2. **Fund scope (F2).** Out-of-scope → 404, never 403. Extend AMS0002 (`ScopedSetTypeNames` + gate names) and prove it with a positive control: delete one `ApplyFundScope` call, show the build failing with AMS0002 at that line, restore it.
3. **The Inventory → Finance event (F6).** Prove the whole path against the running API and quote each step: receipt confirm → outbox row → `ProcessedUtc` set → inbox row → `fin.FinancialTransactions` Draft with `SourceReceiptId`. Reset `ProcessedUtc` in psql → **no** second draft. The handler never throws for a business reason. Show that an Inventory receipt confirm's response and stock rows are identical before/after F6, and that a **donor** receipt publishes nothing. Never rename/move the event types after they ship.
4. **Sponsorship schedule and allocation (F5).** `SponsorshipScheduleBuilder` is pure (in `Finance.Domain`). Walk a table of cases with hand-calculated dates in PROGRESS: monthly from 31 Jan (clamp to month end), yearly from 29 Feb, quarterly across a year boundary, custom 10 days, weekly. Allocation happens only when the payment income is **approved**, FIFO by `DueDate, SeqNo`, under `FOR UPDATE`; reversal un-allocates. `PaidAmount` never exceeds `ExpectedAmount` (CHECK).
5. **Roles on existing databases (F1).** `Seed.FinanceRolesV1` creates Accountant and FinanceManager once. Prove on a fresh DB **and** on the dev DB after a restart; quote the permission catalog (expected 184) and per-role claim counts (FinanceManager 23, Accountant 17 — the seeder's real rule wins, record any difference and why).

## Stop and ask (plan §8)

- **Before F3:** maker-checker — may a FinanceManager approve their own transaction when they are the only finance user?
- **Before F5:** grace days (default 7) and overpayment (409 vs credit).
- **Before F6:** kitchen-only auto drafts, or main-warehouse vendor receipts too?
- Anything the plan is silent about, or where the code contradicts the plan in a way that changes behaviour. Never invent a business rule.

If I'm not available to answer, apply the plan's default, write it under "Decisions taken" in PROGRESS, and continue.

## Proof standard (every session's exit in plan §7)

- Verify every security, money or concurrency rule by **trying what it forbids**. Quote the command and the response body.
- Money proofs always end with the ledger check (Σ ledger per account = `Balance`) and, where relevant, the report identity (opening + in − out = closing).
- Run permission and scope proofs as non-admin users (Accountant, FinanceManager, a Kitchen-fund-only accountant, a Cook) so `AllFunds`/Admin can't mask the rule.
- Write "confirmed" only for something you ran. Name the command that would settle anything you only reasoned about.
- If the plan is wrong about the code (a file:line, a count, a type name), say so, fix the real thing, and record it in CLAUDE.md `### F<n> corrections to the plan, made while building it`.

## Each session ends with

1. PROGRESS `## FINANCE F<n>`: a coverage table of that session's plan items, every proof quoted, counts (`\dt fin.*`, catalog, roles), "Decisions taken", and any F0 disagreement resolved.
2. CLAUDE.md corrections section for the session.
3. One commit. Then continue to the next session unless a stop-and-ask point is reached.

After F9: a draft PR `finance` → master (body ends with the standard attribution), plus in PROGRESS the **web-chain notes**: the screens the Angular plan will need (funds & accounts, categories, transactions register + approvals queue, income/expense/transfer forms, reversal, sponsorships with schedule and payments, beneficiary financial tab, reconciliation cash-count and bank screens, reports, dashboard) and every API shape they read.
