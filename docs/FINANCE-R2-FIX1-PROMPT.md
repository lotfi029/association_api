# Claude Code prompt: R2-FIX-1, the review fixes + the reads the web needs (API, one session)

Paste everything below the line into Claude Code at `D:\Freelance\Association\repos\accosiation_api`. Start in **plan mode**.

This session must run **before** the web session (`FINANCE-R2-WEB-PROMPT.md`), because the web needs A-1…A-5.

---

You are fixing the findings of the rev. 2 implementation review and adding the reads the Angular client needs. Work on branch **`finance-r2-fix1`**, taken from `finance-r2` @ `2f45c62`.

**Read first:**
- `D:\Freelance\Association\docs\FINANCE-R2-IMPLEMENTATION-REVIEW.md` (findings I-1…I-6);
- `D:\Freelance\Association\docs\FINANCE-R2-WEB-PLAN.md` §0 (the reads A-1…A-5);
- `FINANCE-R2-PLAN.md` and `FINANCE-R2-EXEC-REVIEW.md`, which hold for everything not named here;
- the repo's `CLAUDE.md` «Finance rev. 2» sections;
- PROGRESS `## FINANCE R2-L0…L8`.

## Owner decisions

- **I-1 = option A, opening loans.** Existing loans are entered once, with "collected so far". No cash moves. (This is the recommended option. If the owner chose B or C, drop the I-1 row and record that.)
- **G4 = quick dialog.** There is no batch collection endpoint.

## Scope

| # | Change | Proof (by attempting the forbidden thing; quote the status, the code and psql) |
|---|---|---|
| **I-1** | **`POST /api/finance/loans/opening`** (`Loans.Setup`). Body: the register body plus `collectedToDate` (≥ 0, < NetDue) and `asOfDate` (≤ today). <br>It creates the loan **Active**, with `IsOpeningBalance = true` and **no payout document**. It generates the schedule from the execution date, then lays `collectedToDate` oldest-first as **opening allocations** (`TransactionId` null, `IsOpening = true`). `CollectedAmount` = collectedToDate; = NetDue is refused (an ended loan isn't entered). <br>The concurrent rule (D-R2-6) applies as for any loan. <br>An opening loan can be **cancelled** (reason) only while it has no document collection, which deletes the schedule and the opening allocations (a recorded BR-007 exception, like `CancelPayout`). `PUT` of its opening figures is refused once a document collection exists (409 `Loan.OpeningLocked`). <br>**Migration `FinanceR2b`:** `Loans.IsOpeningBalance` (bool), `LoanAllocations.TransactionId` nullable + `IsOpening` (bool), CHECK `"IsOpening" = ("TransactionId" IS NULL)`. <br>Update everything that reads these: `fin_loan_check.sql` (opening allocations count toward PaidAmount and CollectedAmount; an opening loan has no payout), the payout-reversal checks (n/a), the fund summary (an opening loan is outstanding, not a payout), and `PositionReport` (unchanged: outstanding = NetDue − Collected − WrittenOff). | The §3.2 loan 1 entered as opening on 2026-10-05: execution 2026-03-15, collected 3,600 → figures = §3.2 row 1, **no** MoneyLedger row (psql count before/after), loan check 0. A document collection of 900 then → Q = 5. Cancel after it → 409. PUT opening figures after it → 409 `Loan.OpeningLocked`. collectedToDate = NetDue → 400. |
| **I-2** | **Re-pack after un-allocation.** After a collection's reversal is approved, re-lay the loan's remaining live allocations oldest-first, in the order of their documents' approval time, with opening allocations first. Reverse the old rows and insert new ones with the same `TransactionId`/`IsOpening`, and re-set `PaidAmount`. Add an invariant to `fin_loan_check.sql`: **no installment with `PaidAmount < Amount` is followed (by SeqNo) by one with `PaidAmount > 0`**. | C1 then C2 (900 each) approved → reverse C1 → installment 1 paid by C2, installment 2 open, Q = 1, the figures as §3.1, loan check 0. |
| **I-3** | E4/E6 refuse a **user-chosen** `Assets` or `Loans` place (400 `Entry.InvalidPlaces`; hint in the Arabic detail: «استخدم «أصل — رصيد افتتاحي» أو «قرض قائم»»). `Loans` stays the system from-place of the loan write-off. First list any dev rows using them (psql, ids only) and change no data. Remove the position-report "known gap" note. | E4 with ToPlace Assets → 400. E6 with FromPlace Loans → 400. The write-off is unchanged (re-run fin12). |
| **I-4** | A payout reversal is refused while the loan has **pending collections**: 409 `Loan.HasPendingCollections`, at reverse-create **and** in the approval re-check. | A pending collection + reverse the payout → 409. Cancel the collection → reverse OK. |
| **I-5** | Coverage lines carry `PaidBefore`. The sentence uses «باقي القسط 5 (600)» when the line completes an installment that was already partly paid, and «600 من القسط 5» when it doesn't complete it. Add `PaidBefore` to `CoverageLineItem` (an additive field). | Installment 5 with 300 paid, collect 600 → «يغطي باقي القسط 5 (600)». The fin11 case is updated. |
| **I-6** | `scripts/kproof/sql/dev-r2-residue.sql`: a read-only SELECT of the known test residue. `docs/FINANCE-DEPLOY.md`: "production starts from the migrations + seeder only; no kproof data". | The SELECT runs and its output is quoted. |
| **A-1** | `LoanId`, `LoanNumber`, `BorrowerName`, `SettlesEntryId`, `PayrollPostingId` on `TransactionSummary` (the list/approvals row) and `TransactionDetail`. Additive, null when not set; names resolved set-based. | The approvals list shows a collection with its loan number and borrower; the command count is unchanged ±1 (quoted). |
| **A-2** | **`GET /api/finance/loans/pending`**: `RequireAnyPermission(Loans.Approve, Transactions.Approve, Entries.Approve)`. Four sections, **each only with its permission**, fund-scoped: <br>• `payouts`: PendingApproval loan payouts (Transactions.Approve), with the loan number, borrower, amount, installments × installment amount; <br>• `collections`: PendingApproval collections (Transactions.Approve), with the borrower, amount, coverage sentence and `needsReview`; plus approved collections still `needsReview` (Loans.Approve, the «تمت المراجعة» list); <br>• `concurrentLoans`: AwaitingApproval loans (Loans.Approve), with the borrower's other live loans; <br>• `writeOffs`: Pending E5-on-loan entries (Entries.Approve), with the remaining balance now and a `stale` flag. <br>Each row says whether the caller may act (`canApprove`: false when it is their own and the maker-checker rule applies). Plus `GET /api/finance/loans/pending/count` returning the total the caller can act on, for a nav badge. | As FinanceManager: all four sections. As the Accountant: none (403 on the endpoint, since it holds none of the three). As LoansOfficer: 403. Own items carry `canApprove: false` with the setting on. |
| **A-3** | **`GET /api/finance/loans/collections`** (`Loans.View`): the loan collections register (the sheet's «التحصيلات»). Filters: from, to, status, needsReview, centerId, villageId, search; paged. Rows: number, date, borrower, national ID, village, installment no., amount, scheduled, check, status, needsReview, reversed. | The 10 fin11 loans' collections are listed. `needsReview=true` → only the warned ones. Paging over > 50 rows. |
| **A-4** | **`GET /api/finance/assets/purchase-candidates`** (`Assets.Manage`): approved, unreversed expenses of category Kind AssetPurchase, in scope, not linked to an active asset, cost ≥ MinValue flag. | A linked purchase is not listed; an unlinked one is. |
| **A-5** | **`GET /api/finance/payroll/{id}/accounts`** (`Payroll.Post`): for each fund in the sheet's lines, the active accounts of that fund in scope (id, name, type, balance less pending outflow), so the posting step can offer them without `Accounts.View`. | For a two-fund sheet: two groups, and the balances equal `/accounts` minus the pending outflow. |
| **A-6** | `GET /api/finance/lookups/employees` also accepts `Finance.Assets.Manage` (`RequireAnyPermission`), so the Accountant can pick a custodian («نقل عهدة»); the employee read is unchanged. | Accountant: 200 (it got 403 before); a role with none of the permissions: still 403. |

## Rules

- Everything in `FINANCE-R2-PLAN.md` §7 "After every step" applies to this one-step session:
  - build `-warnaserror`, format, `has-pending-model-changes`;
  - balance check + loan check 0, secret grep 0, no test projects;
  - every new code in **both** resx files;
  - lock-order check.
- **One migration** `FinanceR2b`. `pg_dump -Fc` of dev before applying it. Fresh DB via the idempotent scripts + psql.
- **Proofs:** extend `fin10`–`fin14` or add `fin15.mjs`. Then the full suite on dev **and** fresh. Quote every exit.
- Counts:
  - permissions unchanged (39 / 200);
  - `fin` tables 30;
  - one new error code at least: `Loan.OpeningLocked` (plus any you add, listed).
- **One commit `R2-FIX-1: …`** + push. Then either a draft PR into `finance-r2`, or push onto PR #18 (record which). Never `master`.
- The only stop: Postgres or the API won't start after 3 retries. **Never invent a business rule**; list every choice under «Decisions taken».

## What I want from you now (plan mode)

An execution plan with:
- the L0-style facts (file:line) for every place you will change;
- the migration contents;
- the exact proof cases;
- the risks;
- the defaults you will take where this prompt is silent.

## Final summary

The commit + PR, the proof table, the gates and counts, «Decisions taken», «Known gaps», and the **web contract notes** for A-1…A-6 and I-1/I-5 (request/response shapes and codes).
