# Finance rev. 2: analysis of the requirement (loans, simple entries, assets, payroll)

**Date:** 2026-10-04
**Sources:**
- `FINANCE-V2-SIMPLIFIED.md`, rev. 2: §2.2, §3.5–3.8, §6.2, Appendices A–C;
- the association's sheet `شيت اقساط جمعيه رواد_1.xlsx`;
- the owner's answers of 2026-10-04 (§2 below).

**Next:** `FINANCE-R2-PLAN.md` (backend plan) and `FINANCE-R2-PROMPT.md` (Claude Code prompt).

---

## 1. What is being asked, in one page

| Feature | What it really is | Money effect |
|---|---|---|
| **Interest-free loans** «القرض الحسن» | The association's Excel sheet turned into screens and rules. <br>1. It defines **funding types** (value, discount %, months). <br>2. It registers a **borrower** for a loan, which gets an **execution date**. <br>3. It **pays out** the full value from a restricted loan fund. <br>4. It **collects** monthly installments with the sheet's checks. <br>5. It shows the sheet's **dashboard** and **account statement**. | **Real cash moves** both ways: <br>• the payout is an Expense; <br>• each collection is an Income. <br>The money returns to the same fund, so it revolves. |
| **Simple entries** «تسويات بسيطة» | A replacement for manual journals that non-accountants can use. One amount moves **from** a place **to** a place: <br>• expense type or income type; <br>• we owe / owed to us; <br>• assets; <br>• loans; <br>• opening balances. <br>Five templates plus one free entry for the Finance Manager. | **No cash ever moves.** Cash boxes and banks are not even offered. |
| **Fixed assets** | A register of what the association owns. Depreciation is straight-line and runs automatically per month. Assets can be disposed of. | No cash. A purchase is an ordinary expense, which is then linked to the asset. |
| **Payroll posting** | A monthly salary sheet **per department** (HR has no payroll run). Posting creates a net-pay expense per fund, and records insurance and tax as "we owe". | Cash moves only when the net-pay expense and the later insurance/tax payments are approved. |

**The key design idea:** everything reuses the v1 money path that is already built and proved. That path is the Income/Expense document, maker-checker approval, `MoneyLedgerEngine`, reversal, and the reconciliation period lock. Loans hook into approval exactly like sponsorship payments already do. Entries, depreciation and the asset register live in their own tables and **never** touch `MoneyLedger`. So the "cash is the single truth" guarantee stays intact.

---

## 2. Owner decisions (2026-10-04) and what they change

| # | Question | Answer | Effect on the design |
|---|---|---|---|
| **D-R2-1** | What does the borrower receive? | **The full value, and repays the net.** | The payout is an Expense of `Amount` (e.g. 12,000). The loan receivable is `NetDue` (10,800). The discount (1,200) is a **grant**, so it is never collected and never written off. No extra posting is needed, because the reports derive it from `Loans.DiscountAmount`. |
| **D-R2-2** | Which fund? | **One loan fund**, and **sponsors sometimes give to the whole fund**. | A system fund «صندوق القرض الحسن» (restricted, kind Loan) is seeded. Payouts and collections always use it. Donations "for the fund" are ordinary «استلمت مبلغًا» incomes into the loan fund from a donor (category «تبرعات للقرض الحسن»), and a **loan-fund summary** shows them. *Interpretation; see Q-1.* |
| **D-R2-3** | Forgive the remainder | **Yes** | Write-off = template E5 on the loan. A Loans user requests it and **another person approves** it (maker-checker). Status becomes «معفى». |
| **D-R2-4** | Guarantor | **Yes** | One guarantor per loan: name, national ID (14 digits), phone. Optional. |
| **D-R2-5** | Cancel before payout | **Yes** | Allowed while the loan is Draft, AwaitingApproval or PayoutPending. Cancelling a PayoutPending loan cancels its pending payout document too. |
| **D-R2-6** | More than one loan | **A borrower can hold several loans at the same time, but a second concurrent loan must be approved by the manager.** | A new loan for a borrower who already has an Active or PayoutPending loan starts in **AwaitingApproval**. A `Loans.Approve` holder who is not the creator must approve it before payout. A first loan needs no extra approval; its payout approval is enough. |
| **D-R2-7** | Import from Excel | **No import.** | SR-5.16 and Appendix C are dropped. Old loans are typed in manually. The **execution date override** and normal collections already allow back-dated history. |

---

## 3. The sheet, translated into rules

### 3.1 Formulas the system must reproduce exactly

Notation:
- *P* = execution date, *M* = number of installments, *Q* = installments paid, *N* = installment, *O* = net due;
- *T* = remaining balance, *S* = collected, *g* = late grace days.

| Sheet | Rule |
|---|---|
| Net due, installment | O = Value × (1 − rate); N = ROUND(O ÷ M, 2); **last installment = O − N × (M − 1)** (system fix I-3) |
| Execution date | P = override ?? registration + DaysToExecution (default 0) |
| Schedule | installment *k* is due on EDATE(P, k), k = 1…M; month end is clamped (31 Jan → 28/29 Feb) |
| Paid count *Q* | **installments fully covered by amount** (system fix I-1; the sheet counts rows) |
| Remaining *T* | MAX(0, ROUND(O − S − WrittenOff, 2)) |
| Due to date *V* | 0 if today − g ≤ P; else MIN(M, DATEDIF(P, today − g, "m")) |
| Late *W* | MAX(0, V − Q) |
| Required this month *X* | MAX(0, MIN(M, calendar months P → today) − Q) |
| Amount this month *Y* | MIN(T, X × N) |
| Paid this month *Z* | Σ approved collections dated in the current month |
| First unpaid *AA* | due date of installment Q + 1 (empty when T = 0) |
| Last installment *AB* | EDATE(P, M) |
| Status | in this order: <br>1. written off → «معفى»; <br>2. cancelled → «ملغي»; <br>3. not paid out yet → «لم يبدأ»; <br>4. **T = 0** → «مسدد بالكامل» (system fix I-2); <br>5. W > 0 → «متأخر»; <br>6. P > today → «لم يبدأ»; <br>7. else «منتظم». <br>A borrower with no loan → «بدون تمويل». |
| Month achievement | collected this month ÷ (collected this month + Σ Y) |
| Collection check | not registered / duplicate name are impossible (the picker uses national ID). The rest, in order: <br>• no active loan → **blocked**; <br>• amount > remaining − pending → **blocked** (the sheet's «زيادة عن عدد الأقساط»); <br>• no date / future / reconciled period → **blocked**; <br>• \|amount − N\| > 0.50 → **warning**, saved with NeedsReview; <br>• else ✔ سليم. |

### 3.2 Worked reference: the prototype's 10 loans on 2026-10-04 (g = 5, days = 0)

These are the expected outputs. The plan uses them as the `LoanMath` proof table.

| # | Type | P | N / last | O | S | T | Q | V | W | X | Y | Z | AA | Status |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 12,000 · 10 % · 12 | 2026-03-15 | 900 | 10,800 | 3,600 | 7,200 | 4 | 6 | 2 | 3 | 2,700 | 0 | 2026-08-15 | متأخر |
| 2 | same | 2026-01-10 | 900 | 10,800 | 7,200 | 3,600 | 8 | 8 | 0 | 1 | 900 | 0 | 2026-10-10 | منتظم |
| 3 | 20,000 · 5 % · 20 | 2025-11-01 | 950 | 19,000 | 9,500 | 9,500 | 10 | 10 | 0 | 1 | 950 | 0 | 2026-10-01 | منتظم |
| 4 | 10,000 · 0 % · 12 | 2025-09-20 | 833.33 / **833.37** | 10,000 | 10,000 | 0 | 12 | 12 | 0 | 0 | 0 | 0 | — | مسدد بالكامل |
| 5 | 12,000 · 10 % · 12 | 2026-05-05 | 900 | 10,800 | 1,800 | 9,000 | 2 | 4 | 2 | 3 | 2,700 | 0 | 2026-08-05 | متأخر |
| 6 | 20,000 · 5 % · 20 | 2026-09-25 | 950 | 19,000 | 0 | 19,000 | 0 | 0 | 0 | 1 | 950 | 0 | 2026-10-25 | منتظم |
| 7 | 10,000 · 0 % · 12 | 2026-10-15 (override) | 833.33 / 833.37 | 10,000 | 0 | 10,000 | 0 | 0 | 0 | 0 | 0 | 0 | 2026-11-15 | لم يبدأ |
| 8 | 12,000 · 10 % · 12 | 2025-12-01 | 900 | 10,800 | 5,400 | 5,400 | 6 | 9 | 3 | 4 | 3,600 | 0 | 2026-07-01 | متأخر |
| 9 | same | 2026-02-20 | 900 | 10,800 | 7,200 | 3,600 | 8 | 7 | 0 | 0 | 0 | 900 | 2026-11-20 | منتظم |
| 10 | 20,000 · 5 % · 20 | 2026-04-10 | 950 | 19,000 | 4,750 | 14,250 | 5 | 5 | 0 | 1 | 950 | 0 | 2026-10-10 | منتظم |

Loan 3 shows the I-1 fix: it paid 500 and then 1,400, and still counts as 10 paid installments by amount. Loan 9 shows a prepayment: it has paid 8 while 7 are due, and is never late.

---

## 4. Money flow per event

| Event | Document | `MoneyLedger` | Loan / entry records | Fund cash | "Loans with borrowers" |
|---|---|---|---|---|---|
| Donor gives 50,000 to the loan fund | Income, loan fund, «تبرعات للقرض الحسن» | +50,000 | — | +50,000 | — |
| Loan registered | none | — | Loan Draft (terms copied) | — | — |
| Payout created | Expense PendingApproval, «صرف قرض حسن», `LoanId` | — | Loan PayoutPending | — (reserved by the v1 pending-outflow check) | — |
| Payout approved | — | −12,000 | Loan Active, schedule of 12 rows | −12,000 | +10,800 (the 1,200 is the grant) |
| Collection created | Income PendingApproval, «سداد قرض حسن», `LoanId`, NeedsReview if the amount differs | — | — | — | — |
| Collection approved | — | +900 | allocations, oldest first; `CollectedAmount` +900 | +900 | −900 |
| Collection reversed (approved) | Reversal | −900 | allocations marked reversed; installments recomputed | −900 | +900 |
| Payout reversed (no collections) | Reversal | +12,000 | Loan back to Cancelled | +12,000 | −10,800 |
| Write-off approved | Entry E5 (no cash) | — | `WrittenOffAmount` = T; status معفى | — | −T |

---

## 5. What the current code base forces (constraints found)

| # | Constraint | Consequence |
|---|---|---|
| K-1 | **D-FIN-9: an account belongs to exactly one fund.** Multi-fund bank accounts (rev. 1 S-11) are not built yet. | The loan fund needs **its own cash box and/or bank account** (e.g. «خزينة القرض الحسن»). Loan payouts and collections can only use loan-fund accounts (409 otherwise). When S-11 ships, a shared bank account becomes possible with no change to loans. |
| K-2 | **No month close yet.** `FinancePeriods` (rev. 1 S-13) is not built; only the reconciliation period lock exists (D-FIN-18). | Collections are Income documents, so they **inherit** the reconciliation lock. Depreciation gets an explicit, idempotent **"run month"** endpoint for the Finance Manager. Month close will call it later. Entries have no account, so the reconciliation lock can't apply to them directly. They get their own rule: the entry date must be **after** the latest approved reconciliation date of any account in the entry's fund. This is simple and safe. |
| K-3 | **No receipts PDF yet** (rev. 1 S-10). | Collections get no printed receipt in this session. The receipt hooks onto Income approval later, so loans need no change. |
| K-4 | **No `SponsorContactLog` yet.** | `ContactLog` is built now in its generic form (PartyType Sponsor/Borrower). Borrowers use it now; sponsors use it when rev. 1 S-15 is built. |
| K-5 | **HR has no payroll.** | Department totals are typed in Finance. Headcount comes from HR through a read-only seam. The session must confirm whether `Hr.Contracts` exposes departments; if not, it adds one additive batch method. |
| K-6 | **`ADJ_` is already taken** by reconciliation adjustment transactions. | Entries are numbered **`STL_`** (from تسوية). The scope doc's `ADJ_` is corrected. |
| K-7 | **v1 reports are cash/ledger based.** | They stay correct for cash. Entries, depreciation and loan receivables appear in **new** endpoints (position report, loan dashboard, asset register, open amounts). The per-fund activity report (rev. 1 S-16) folds them in when it is built. |
| K-8 | Collection approval adds work to `TransactionApproval`, the most sensitive path. | Mirror the sponsorship hook exactly. The lock order is **document → loan → installments (by Id) → entry (settlement) → accounts**. It is proved with concurrent approvals, the same way as F5. |

---

## 6. Risks and how the plan handles them

| Risk | Handling |
|---|---|
| Two collections approved at the same time over-pay the last installment | Lock loan → installments `FOR UPDATE`; re-check overpay at approval; `CHECK (PaidAmount BETWEEN 0 AND Amount)`; concurrency proof. |
| Sheet math drifts from the system | A pure `LoanMath` in Domain with an injected *today*; the §3.2 table is proved row by row. |
| Changing a funding type changes old loans | Terms are copied onto the loan, and the type is locked after its first loan (409). |
| Changing the grace days changes statuses | Intended. Status is computed on read, exactly like the sheet. Days-to-execution only affects **new** loans, because the execution date is stored. |
| Payout reversed after collections | 409 `Loan.HasCollections`. Reverse the collections first. |
| Settlement double counts an expense | A settling expense uses the system category «سداد مستحقات» (Kind Settlement), and E1 already counted the expense. The position report proves Σ open amounts. |
| Payroll posted twice | Partial unique index (Year, Month) where not reversed. |
| Depreciation run twice | PK (AssetId, Year, Month). The run is idempotent and catches up missing months. |

---

## 7. Open points (defaults applied in the plan; correct me before running if wrong)

| # | Point | Default in the plan |
|---|---|---|
| Q-1 | "Sponsors for the whole fund": is this **one-off donations** to the loan fund, or a **recurring sponsorship of the fund** (monthly pledge, no beneficiary)? | **Donations** (ordinary income with donor) + a donors section in the loan-fund summary. A recurring fund sponsorship needs `Sponsorships.BeneficiaryId` nullable; that belongs with the rev. 1 sponsorship work. |
| Q-2 | Who approves collections? | Any `Finance.Transactions.Approve` holder (Finance Manager), the same as every income. |
| Q-3 | A Loans Officer role? | **Yes**: a new seeded role «مسؤول القروض» with Loans View/Manage/Collect. The Finance Manager gives each officer **fund access to the loan fund** (existing FundAccess). |
| Q-4 | Asset minimum value and categories | 5,000 EGP; categories as in SR-7.1. |
| Q-5 | Payroll "other deductions" (advances, penalties) | They only reduce net pay and are owed to nobody. Advances given to employees are not tracked here. |
