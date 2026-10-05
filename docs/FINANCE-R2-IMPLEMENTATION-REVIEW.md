# Review: Finance rev. 2 run report and implementation (`finance-r2` @ `2f45c62`, draft PR #18)

**Verdict: accepted. Run one small fix session (R2-FIX-1) before merging.** One item (I-1) needs your decision first.

- **The run report is honest and complete:**
  - 9 commits, one per step, all pushed;
  - fresh database 310/310; the dev suite went 308 + 2, the two being token-expiry 401s, and both passed on re-run after the runner fix;
  - every count re-proved; known gaps disclosed.
- **The core money path is correct and matches the plan and R1–R11:**
  - loan hooks sit in the two sponsorship slots of `TransactionApproval`;
  - lock order is document → loan → installments → settled entry → accounts;
  - overpay is re-checked under the locks;
  - payout reject/cancel returns the loan to Draft;
  - payout reversal is blocked by live collections;
  - settlement is re-checked under the entry lock;
  - the write-off is stale-checked with A3 enforced;
  - the depreciation run is fund-scoped and serialised by `AssetLock`;
  - payroll R2/R3/A1 are as specified.
- **I found:**
  - one **design gap** that blocks real go-live (I-1);
  - two behaviour issues (I-2, I-3);
  - three small items.

**What I read:** the committed code, taken from the repo's own git objects at `2f45c62`:
- `TransactionApproval` + `TransactionWorkflow` diffs;
- `ReversalRules`, `SettlementRules`, `LoanLedger`, `Loan` (state methods), `LoanMath` / `LoanScheduleBuilder`;
- `ApproveEntryHandler` + `EntryRules.DateRuleAsync`;
- `PostPayrollHandler`;
- the depreciation run/undo;
- the route and permission table of all six new endpoint files.

I could not build or run here, so build and suite results are as the session reported them.

---

## Findings

| # | Severity | Finding | Evidence | Fix |
|---|---|---|---|---|
| **I-1** | **HIGH (design gap; blocks go-live)** | **Loans that exist today can't be entered without fake cash movements.** With no import (D-R2-7), the only way to enter an existing loan is a real payout Expense and real collection Incomes, back-dated. But the loan-fund account starts from its real **opening balance**, which already reflects money paid out and collected before go-live. Re-entering history as documents counts that cash twice: the balance falls by every past payout and rises by every past collection. My analysis said the override "already allows back-dated history"; that was wrong for cash. | `Loan` has no opening flag (`git grep IsOpening` → 0 hits in `Finance.Domain/Loans`); the payout always goes through `RequestPayout` → Expense. | **Your decision (Q below).** Recommended: **opening loans**. Add `POST /loans/opening` with `{borrower…, productId, projectId, registrationDate, executionDateOverride?, guarantor?, collectedToDate, asOfDate}`. It creates the loan directly **Active** with `IsOpeningBalance = true` and **no payout document**, generates the schedule, and fills `PaidAmount` oldest-first up to `collectedToDate` as **opening allocations** (`TransactionId` null, `IsOpening = true`). `CollectedAmount` = collectedToDate. From then on, new collections are normal documents. It needs migration **`FinanceR2b`**: `Loans.IsOpeningBalance`, `LoanAllocations.TransactionId` nullable + `IsOpening`, and a CHECK `(IsOpening) = (TransactionId IS NULL)`. `fin_loan_check.sql` counts opening allocations. Loan-fund summary: opening loans are "outstanding at go-live", not payouts. An opening loan can be **cancelled** only while it has no document collections, and editing its opening amount is refused once a document collection exists. |
| **I-2** | MEDIUM | **A reversed older collection leaves a hole, and the paid count stops counting at it.** `Unallocate` subtracts exactly the reversed collection's allocations. If C1 (installment 1) is reversed while C2 (installment 2) stays, installment 1 is open and installment 2 is paid. `LoanMath.Compute` counts Q **consecutively** (`break` at the first unpaid), so Q = 0 although 900 was collected. Late and required-this-month then grow by one, the remaining count is wrong, and the statement shows installment 2 paid with installment 1 open. This violates sheet fix I-1 ("paid count by amount"). | `LoanLedger.Unallocate`; the `LoanMath.Compute` Q loop. | **Re-pack** inside the same transaction: after un-allocating, re-lay the loan's **remaining live allocations** oldest-first. In order of their collection's approval time, mark them reversed, insert new rows with the same `TransactionId`, and re-set `PaidAmount`. Installments are then always a filled prefix, so Q-by-row = Q-by-amount. Add a check to `fin_loan_check.sql`: no installment with `PaidAmount < Amount` before one with `PaidAmount > 0`. Proof: approve C1 then C2, reverse C1, and expect Q = 1 and the §3.1 figures. |
| **I-3** | MEDIUM | **E4/E6 accept the places Assets and Loans, but nothing reads them**, which the position report lists as a known gap. An E4 "opening loans with borrowers" or "opening assets" entry looks recorded to the user but changes no register and no report. If I-1 lands, it would also double-count with opening loans. | `EntryRules.OpeningSides` = WeOwe, OwedToUs, **Assets, Loans**; E6 allows any place. | Refuse **Assets** and **Loans** as **user-chosen** places in E4 and E6: 400 `Entry.InvalidPlaces`, with the hint text "استخدم «أصل — رصيد افتتاحي» أو «قرض قائم»". `Loans` stays valid only as the system from-place of the loan write-off (E5). Existing dev rows: none expected; L0 of the fix lists any. The position "known gap" disappears. |
| I-4 | LOW | **A payout reversal can strand pending collections.** The reverse-create check looks at `CollectedAmount` (approved only). With a collection still pending, the payout reversal can be approved; the loan becomes Cancelled, and the pending collection then fails approval with 409 `Loan.NotActive` and has to be cancelled by hand. | `ReversalRules`; `LoanLedger.CheckApproval` (payout-reversal branch). | Also refuse when `PendingCollectionsAsync > 0`, with 409 `Loan.HasPendingCollections`: at reverse-create **and** at the approval re-check. |
| I-5 | LOW | **The coverage sentence says «كاملًا» for an installment that was already partly paid.** Paying 600 on installment 5, which already had 300, prints «يغطي القسط 5 كاملًا», which reads as if 900 was paid. The spec's form is «(الباقي 600)». | `LoanMath.CoverageSentence` (`Completes` is the only flag). | Pass `PaidBefore` per line. If it is > 0 and the payment completes the installment → «باقي القسط 5 (600)»; if it doesn't complete it → «600 من القسط 5». Update the fin11 case. |
| I-6 | LOW | **Test residue on dev:** seven `FA__…` assets, a 2095-04 "no payroll" sheet, and open amounts of 300/400 per payroll run. This is dev only, but a later depreciation run on dev will keep writing rows for those assets. | Run report «Known gaps». | No data change (rule). Add `scripts/kproof/sql/dev-r2-residue.sql` (a read-only SELECT listing them) and a PROGRESS note. `docs/FINANCE-DEPLOY.md` must say the production DB starts clean, with no kproof seed. |
| N-1 | NOTE | Global search and the activity feed don't cover loans, entries, assets or payroll (D-18). | — | The web plan adds them as follow-ups; no backend change now. |
| N-2 | NOTE | Daily batch collection (if you choose **G4-C** in the variations page) has no batch endpoint. | — | If chosen: an additive `POST /loans/collections/batch` (all-or-nothing, the same per-row checks, one 207-style result per row). It goes in R2-FIX-1 so the web doesn't loop over N requests. |

---

## Your decision for I-1

| Option | What it means | Recommendation |
|---|---|---|
| **A: opening loans** (`POST /loans/opening`) | Each existing loan is typed once with "collected so far". No fake cash. The loan-fund account keeps its real opening balance. | **Recommended.** |
| B: rebuild the history | The loan-fund account starts at **0** at the first historic date, and every historic donation, payout and collection is entered as a real document, back-dated. | Correct, but it means re-entering years of history, and every back-dated document must come before any reconciliation of the account. |
| C: start fresh | Only new loans go into the system; the old ones stay on the sheet until they end. | The simplest, but you get two places for loans for up to 20 months, and the dashboard is incomplete. |

---

## Counts after R2-FIX-1 (if A)

| Item | Value |
|---|---|
| `fin` tables | 30 (no new table) |
| Migration | `FinanceR2b`: 3 columns + 1 CHECK |
| Permissions | +0. Opening loans use `Loans.Manage`; optionally `Loans.Setup` for the bulk go-live entry (decide in the fix). |
| New error / route | +1 route; `Loan.OpeningLocked` |
