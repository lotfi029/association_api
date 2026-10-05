# Review: Finance rev. 2 execution plan (L0 → L8)

**Verdict: approved with revisions R1–R11 below.** No step is re-ordered, and nothing is added outside the plan's scope.

**What's good:**
- **The L0 work is excellent.** Every corrected fact comes with file:line:
  - no hooks in reject/cancel;
  - no clamp helper;
  - `ClearNeedsReview` has no caller;
  - the HR seam is missing;
  - `fin9.mjs` already exists;
  - the `(Direction, NameAr)` uniqueness;
  - `Setting.Seed` refuses blanks.
- **The grace-days correction is right.** I re-ran the formula: at g = 0, only loan 3 flips (V 10→11, W 1) and loan 8 goes from W 3 to W 4. Loans 1 and 5 don't move, because 4 Oct is before their 15th / 5th. My spec was wrong, and `FINANCE-R2-PLAN.md` L4 is now corrected.
- **The clock decision is right.** A shifted `TimeProvider` would break JWT validation. The JS mirror, anchored to the literal §3.2 table, is the correct proof design.
- **The lock-order handling is sound:**
  - loan cancel takes document → loan;
  - payroll reverse takes posting → documents → entries;
  - the `num_nonnulls` CHECK makes the approval branches exclusive.
- A1–A3 are applied consistently.

---

## Revisions

| # | Severity | Finding | Required change |
|---|---|---|---|
| **R1** | **MUST** | **The RV6 enum-range CHECKs are not in the L1 migration.** The API-review fixes (RV6) added `Kind`/`Status` range CHECKs (the N10 note). If `Funds.Kind` is bounded `BETWEEN 1 AND 3` or `TransactionCategories.AppliesTo` is bounded `0..2`, then inserting the loan fund (Kind 4) or a Loan category (AppliesTo 3) fails **at seed time**. The L0 table doesn't mention them. | L0: list every CHECK on `fin` enum columns (`pg_constraint` where `contype = 'c'`), with file:line in the RV6 migration. L1: drop and recreate the ones touched: `Funds.Kind` → `1..4`, `TransactionCategories.AppliesTo` → `0..3`, plus any CHECK on the category `Kind` default. Add the new enum CHECKs in the same style. Also extend `FinanceEnumLabels` (CSV) for every new enum value. |
| **R2** | **MUST** | **The payroll-reverse condition is wrong as written.** "Any approved document → 409" contradicts the L7 proof 3, where reversing the expense makes payroll reverse **OK**. In v1, a reversed expense stays `Approved` with `ReversedByTransactionId` set. | 409 `Payroll.HasApprovedPayments` only when a net-pay document is Approved **and** has no approved reversal (`ReversedByTransactionId` null, or its reversal not yet Approved). Rejected and Cancelled documents are ignored. Also state the recovery path for D-12: one expense rejected → reverse the posting → re-post. |
| **R3** | **MUST** | **The payroll documents have no date.** The plan doesn't say how the net-pay expenses and the E7 entries are dated. A "30 Sep" date would hit the entry date rule or the reconciliation lock once September is reconciled. | Date both the expenses and the E7 entries **on the posting day** (`OrganizationCalendar.Today`). The month goes in the description, e.g. «رواتب سبتمبر 2026». The E7 entries pass the D-R2-14 date rule like any entry; a fund reconciled today → 409 `Finance.PeriodReconciled` with that fund. If the v1 submit balance check fails for one fund, the whole post rolls back with 409 `Finance.InsufficientBalance` naming the fund. Say so in the error `detail`. |
| **R4** | **MUST** | **The overpay race proof can end as a "Known gap".** Creating two pending collections that together exceed T relies on a lucky create race (up to 5 retries). The definitive approval re-check is the most important loan money check, and it must be proved, not hoped for. | Keep the race attempt. If it serialises, build the second pending document **deterministically**: in psql, clone the first pending collection's `FinancialTransactions` row (new Id, Number `INC_` + next sequence value, same `LoanId`/account/amount, `PendingApproval`). Record it in PROGRESS as a test-only fixture, the same class as the RV N2 poison row. Then approve both concurrently → exactly one 200 and one 409 `Loan.Overpaid`. CHECKs, the loan check and the balance check all return 0, and the `40P01` count is 0. Then cancel the leftover document through the API. **This proof is not allowed under «Known gaps».** |
| **R5** | SHOULD | **D-10 leaves an asset pointing at a reversed purchase** (Known gap). This is a silent inconsistency in the register and the position report. | In `ReverseTransaction` (reverse-create, like D-8): an expense linked to an asset → 409 `Asset.PurchaseLinked`. Add `DELETE /assets/{id}` (`Assets.Manage`), allowed only while the asset has **no depreciation rows** and is Active. With depreciation rows, the user disposes the asset (Scrapped, with a reason) and the link stays. That removes D-10 from Known gaps. Also: `MinValue` applies to **all three sources**, not only Purchase. Proofs: add both to `fin13`. |
| **R6** | SHOULD | **D-16 allows depreciating the current, unfinished month.** Running October on 4 October writes a full month early, and month close will call this later for completed months only. | Only **completed** months: (year, month) < the current month, else 409 `Asset.MonthNotClosed` (this replaces `Asset.MonthInFuture`). The L6 proofs are unchanged (2026-08 and 2026-09 are completed on 2026-10-04). Add one case: the current month → 409. The spec `FINANCE-R2-PLAN.md` §3.5 is updated. |
| **R7** | SHOULD | **`PayrollPostingLines.PayAccountId` (A1) duplicates the truth.** Each fund's net-pay expense already stores its `AccountId`. | Don't add the column. Validate `{accounts:[{fundId, accountId}]}` at post time, and read the account back from the created documents. The table count stays 30. If you prefer to keep it for the read model, it must be written only at post and must equal the document's account (one CHECK in `fin_loan_check.sql`'s payroll section). Choose one and record it. |
| **R8** | SHOULD | **E3 and system categories have gaps.** D-5 blocks Kind 1/2/4/5. The **reserved** v1 categories (SPONSOR, RECON-IN, RECON-OUT) are not blocked, so retyping a sponsorship payment would break `SponsorshipTotals` reporting. There is also no direct proof of `Finance.SystemCategory` on a manual document. | E3 also refuses a source document whose category is reserved (409 `Finance.CategoryReserved`), and refuses a **target** category that is reserved or of Kind 1/2/5. Add `fin12` cases: E3 on a sponsorship income → 409 `CategoryReserved`; `POST /expenses` with `LOAN-PAYOUT` and no `LoanId` → 409 `Finance.SystemCategory`; `POST /incomes` with `SETTLE-COLLECT` and no `SettlesEntryId` → 409. |
| **R9** | SHOULD | **The loan-fund summary has no proof, and the seed makes historic cash negative.** The fin11 seed funds the account with a donation dated **today**, but payouts go back to 2025-09-20. So the as-of cash is negative for a year, and a fund-summary run over that range looks wrong. | Date the seed donation **2025-09-01** (a new, never-reconciled tagged account, so it is allowed). Add a fin11 case: `GET /loans/fund-summary?from=2025-09-01&to=today` for the tagged account's movements. Opening + donations + collections − payouts = closing = Σ `MoneyLedger` of the loan fund ≤ to (psql quoted). Grants = Σ `DiscountAmount` of the loans paid out in range: 1,200 × 5 + 1,000 × 3 = **9,000** for the 10 seeded loans (T1 ×5, T2 ×3, T3 ×2). Report it as a delta when the shared fund holds other runs' data. |
| **R10** | NOTE | **A2 lets ordinary AnyFund expenses be paid from the loan fund** (e.g. «كهرباء ومياه»). Money given for loans can then be spent on running costs. This is the owner's decision (A2) and is **kept**. | Record it in CLAUDE.md «Finance rev. 2» as an accepted risk. The fund-summary shows those outflows on their own line, «مصروفات أخرى من صندوق القرض», so they are visible. No code restriction. |
| **R11** | NOTE | **The additive `IEmployeeDirectory` member can break other implementers.** | L0: grep every `: IEmployeeDirectory` (fakes, cloud stubs, other modules). Implement the method in each, or add it as a **default interface method** returning an empty list, with the real one in `Hr.Infrastructure`. Record which. |

---

## Smaller points (apply, no discussion needed)

- **E7 entries are auto-approved with `ApprovedBy` = poster.** Accept this; they are system entries of a posting whose cash documents still need another approver. Record it under «Decisions taken» as D-19, so a later review doesn't report it as a maker-checker bypass.
- **Payroll reverse marks the E7 entries Reversed directly**, without mirror entries. Accept it for system entries, since the audit interceptor keeps the trail. Record it as D-20.
- **The fin11 seed** approves collections in date order, so the allocation order matches the sheet. Say so in the proof header.
- **The web follow-ups** must also list the new enum values and labels (fund kind, category kind/applies-to, loan status, entry template/place/status, asset source/status/disposal, payroll status) and the `Error.Args` codes (`Loan.Overpaid`).

## Counts (unchanged by these revisions)

| Item | Value |
|---|---|
| `fin` tables / sequences | 30 / 12 (R7: no change either way) |
| Finance permissions / catalog | 39 / 200 |
| Roles | FinanceManager 39; Accountant 25; LoansOfficer 3; all others unchanged |

New error codes from this review, which go in both resx files:
- `Asset.PurchaseLinked`;
- `Asset.MonthNotClosed`, which replaces `Asset.MonthInFuture`.
