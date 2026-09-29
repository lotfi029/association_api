# Review: Finance execution plan (F0–F9, owner decisions O1–O9)

**Verdict: accepted with revisions. Start Step 0 / F0 after applying R1–R12.**
- The plan follows `FINANCE-MODULE-PLAN.md` faithfully, and O1–O9 are consistent owner decisions (O3, O4, O5 change the plan on purpose; recorded correctly).
- The reuse design (Kitchen skeleton, `KitchenStockEngine` → `MoneyLedgerEngine`, scope classes, `KitchenRoleSeeder`, `MaterialsIssuedToKitchenHandler`) is right.
- **Three MAJOR gaps** (R1–R3): a failed multi-account post can leave a balance changed with no ledger row; two approvals of the *same* transaction can double-post; and the F3 concurrency proof, as written, can't be set up because submit reserves pending outflows.

---

## 1. What is right (keep)

| Area | Why it's good |
|---|---|
| O1 environment gate | Stops before writing anything if the hosts or the two secrets are missing. |
| O5 event names `VendorReceiptConfirmed/Cancelled` | Correct call: events can't be renamed after shipping, and the widened scope makes the kitchen-only name wrong. |
| O7 snapshot recompute at approve | Closes the gap between submit and approve. |
| O9 `fin.Settings` + borrowed `Settings.View/Update` | Keeps the catalog at 184; follows the Inventory precedent. |
| F0 disagreements 1–9 | Real findings (season reader exists, cancel handler has two branches, private CSV guard, `FileValidation` location). |
| Proof set | Tries forbidden things as non-admin users, ends every money proof with the ledger check. |
| F6 before/after Inventory diff | The right proof that the publish changes nothing in Inventory. |

---

## 2. Revisions

### MAJOR

| # | Finding | Required change |
|---|---|---|
| **R1** | **Partial post on failure.** `MoneyLedgerEngine.PostAsync` runs `ExecuteSqlInterpolatedAsync` per account, immediately, in Id order. On a transfer where the credit side (higher balance, +delta) is updated first and the debit side then affects 0 rows, the plan "returns 409 before staging anything" — but the first `UPDATE` has **already run**. If the handler's failure `Result` does not roll the DB transaction back, account B keeps the extra money with no ledger row. The plan says "inside the decorator transaction" without proving one exists or that a failure `Result` rolls it back. | **F0:** confirm with file:line (a) which decorator/handler opens the transaction around a command, (b) that a **failure `Result`** (not only an exception) rolls it back. If either is false, the engine opens its own transaction (`db.Database.BeginTransactionAsync` when none is current) and rolls back on 0 rows. **Also:** process **all debits (negative deltas) first**, then credits, each group in Id order — a failure then happens before any credit is applied. **F4 proof:** transfer A→B where A is short, B.Id < A.Id → 409, and B's `Balance` unchanged, ledger check 0 rows. Same for the opening-balance path ("save the account first, then post") — both must be one transaction. |
| **R2** | **Double approval of the same transaction.** Two concurrent `POST /transactions/{id}/approve` on one PendingApproval transaction both pass the status check, both run the engine → money posted twice. `xmin` on the transaction row would only fail at `SaveChangesAsync`, **after** the raw `UPDATE`s already ran (and see R1). | `TransactionApproval.ApproveAsync` takes `SELECT … FOR UPDATE` on the transaction row **as its first read** (the R10 "reader after lock" rule), re-checks `Status == PendingApproval` (409 `Finance.InvalidTransition`), then scope → self-approval → active → period lock → engine. Same for reject/cancel/reverse and for reconciliation approve. **F3 proof:** two concurrent approvals of the **same** transaction → one 200, one 409, exactly one set of ledger rows. |
| **R3** | **The F3 concurrency proof can't be set up as written.** Plan §2 Submit reserves `balance − Σ other PendingApproval outflows`. So two pending expenses can never together exceed the balance, and "approve a third expense so the balance drops" needs a third submit that the reservation refuses. | Lower the balance through a path with no submit reservation, and state which: **approve a reversal of an approved income** (decide and record: reversal *creation* is not subject to the pending-outflow reservation; its approval still goes through the conditional update). Set-up: income 1000 approved → E1 500, E2 500 submitted → reversal of a 300 income approved → balance 700 → approve E1 and E2 concurrently → one 200, one 409 `InsufficientBalance`, ledger check 0 rows. Apply the same thinking to F5 (see R7). |

### MINOR

| # | Finding | Required change |
|---|---|---|
| R4 | `TransactionApproval` order lists no **status** check. | Order = lock row (R2) → status (409) → fund scope (404) → self-approval (409) → active account/fund (409) → period lock (409) → engine (409). Note: the plan's authorization rule puts 404 before 409 — keep scope before the status 409 in the *response* (do the lock and read first, but return 404 if out of scope before any 409). |
| R5 | Engine `WHERE … AND "IsActive"` maps an inactive account to `InsufficientBalance`. | `TransactionApproval` checks active first (it does); in the engine, on 0 rows re-read the account and return `Finance.AccountInactive` or `Finance.InsufficientBalance` accordingly. |
| R6 | `Balance` is changed by raw SQL, which bumps the account row's `xmin`. A handler that later modifies a **tracked** `FinancialAccount` in the same unit will hit a concurrency exception. | Rule in CLAUDE.md: never modify a tracked `FinancialAccount` after calling the engine in the same handler; the opening-balance path saves the account before posting (already planned) — keep it in one transaction (R1). |
| R7 | O4 credit has gaps: (a) **Resume** reopens suspended installments — credit must be applied FIFO then too, not only on Amend; (b) credit left over at **Cancel/Complete** has no rule; (c) a policy change Credit → Reject while credit exists. F5's "two concurrent approvals keep Σ Paid ≤ Expected" can't overpay under Reject (the record-time check), so it doesn't test the real race. | (a) apply credit on Resume and Amend; (b) **stop and ask** the owner (default: credit stays on the sponsorship, shown in totals and in a «رصيد دائن» report column; no refund path in v1; Complete refused while credit > 0 unless Waived explicitly); (c) existing credit stays, only new overpayments follow the new policy. **F5 proof reframed:** two payments of remaining/2 approved concurrently → both 200, `PaidAmount = Σ non-reversed allocations` (no lost update). Add `scripts/kproof/sql/fin_sponsorship_check.sql`: per installment `PaidAmount = Σ allocations`; per approved payment `Σ non-reversed allocations (incl. credit rows) = Amount` → 0 rows, run with the balance check. |
| R8 | O5 and existing data: receipts confirmed before F6 get no draft. | Record under "Decisions taken": **no backfill**. |
| R9 | Handler failure modes (F6): a season that doesn't belong to the kitchen, a missing category, an inactive fund. | The handler never throws: it records the draft with `NeedsReview = true` and the reason. Existence check on `SourceReceiptId` before insert, so the unique index is only a backstop (a unique violation would throw → retry forever). |
| R10 | F4 "no **unmapped** 40P01" is too weak — Id-ordered updates should give **no** deadlock at all. | Proof: concurrent A→B and B→A with enough money → both 200, zero 40P01 in the API log. |
| R11 | Dates. | "Today" (future-date 400, overdue, reversal date, `DueToDate`) = `OrganizationCalendar.Today` (Cairo), never the UTC date. Record in CLAUDE.md. |
| R12 | Two promotions (`FileValidation` → `BuildingBlocks.Web.Files`, CSV guard in F8) change Hr and Kitchen. | Before/after proof for each: the same Hr upload (valid, wrong magic bytes, oversize) gives identical responses; a Kitchen CSV export is byte-identical. |

---

## 3. Counts check

| Item | Plan | OK |
|---|---|---|
| `fin` tables | 13 + `Settings` + `SponsorSettings` = **15** | ✅ |
| Contexts for `has-pending-model-changes` | Hr, Inventory, Suppliers, Beneficiaries, Kitchen, Shared, Finance = **7** | ✅ |
| Catalog | 161 + 23 = **184** (settings borrowed) | ✅ |
| Roles | Admin 184, FinanceManager 23, Accountant 17; others 39/78/45/25/27/7/3 | ✅ matches FIX-6 |
| Sequences | fac, inc, exp, trf, adj, rev, spn, rec = **8** | ✅ |

---

## 4. Next step

Paste `FINANCE-EXEC-CORRECTIONS-PROMPT.md` into the session before Step 0. One owner question is now open (R7b, leftover credit); the session asks it before F5.
