# Finance rev. 2 backend plan: interest-free loans, simple entries, fixed assets, payroll posting

**Repository:** `D:\Freelance\Association\repos\accosiation_api` (`Ams.Modular`, .NET 10, PostgreSQL schema `fin`)
**Date:** 2026-10-04
**Scope:** backend only (API) inside the existing **Finance** module. No Angular. No test projects (repository rule); proofs go in the kproof suite.
**Run:** **one Claude Code session**, steps L0 → L8, one commit per step on branch **`finance-r2`**.
**Specification:** this plan. Background:
- `FINANCE-R2-ANALYSIS.md`: the sheet formulas, the worked table, the money flow, constraints K-1…K-8;
- `FINANCE-V2-SIMPLIFIED.md`, rev. 2: §3.5–3.8, §6.2;
- the v1 plan `FINANCE-MODULE-PLAN.md`: D-FIN-1…24 still apply.

Where this plan is silent, the session takes the safest default, records it under "Decisions taken", and **never invents a business rule**.

> Rev. 2 adds four features to Finance:
> - the association's **interest-free loan** sheet (funding types, borrowers, payout, collections with the sheet's checks, dashboard, statement);
> - **simple entries** (from → to, no debit/credit, never cash);
> - a **fixed-asset register** with automatic depreciation;
> - **payroll posting** by department totals.
>
> Every cash movement reuses the v1 Income/Expense document, approval, `MoneyLedgerEngine` and reversal.

---

## 0. Decisions

### Owner decisions (2026-10-04)

| # | Decision |
|---|---|
| **D-R2-1** | The borrower **receives the full value and repays the net**. The discount is a grant: never collected, never written off. |
| **D-R2-2** | **One system loan fund** «صندوق القرض الحسن». Donors can give to the whole fund with ordinary income. |
| **D-R2-3** | **Write-off of the remainder**: requested by a Loans user, approved by another person (an E5 entry). |
| **D-R2-4** | **One optional guarantor per loan**: name, national ID, phone. |
| **D-R2-5** | **Cancel before payout** (Draft / AwaitingApproval / PayoutPending). |
| **D-R2-6** | **Concurrent loans are allowed**, but a loan created while the borrower already has an Active or PayoutPending loan needs **manager approval** before payout. |
| **D-R2-7** | **No Excel import.** |

### Defaults this plan applies

| # | Default | Why |
|---|---|---|
| **D-R2-8** | Add `FundKind.Loan` and `CategoryAppliesTo.Loan`, using the names L0 finds. Seed one system fund «صندوق القرض الحسن», code `LOAN`, `IsSystem`, and treated as restricted. Unique active fund of kind Loan. | K-1: one fund per account. Loan money lives in loan-fund accounts. |
| **D-R2-9** | **`TransactionCategories.Kind`** (smallint, default 0): <br>0 Normal, 1 LoanPayout, 2 LoanRepayment, 3 AssetPurchase, 4 Payroll, 5 Settlement. <br>Seeded system categories: <br>• «صرف قرض حسن» (Expense, Loan, Kind 1); <br>• «سداد قرض حسن» (Income, Loan, Kind 2); <br>• «تبرعات للقرض الحسن» (Income, Loan, Kind 0); <br>• «شراء أصل» (Expense, Any, Kind 3); <br>• «بيع أصول» (Income, Any, Kind 0); <br>• «الرواتب والأجور» (Expense, Any, Kind 4 — reuse it if it exists, and set its Kind); <br>• «حصة الجمعية في التأمينات» (Expense, Any, Kind 4); <br>• «سداد مستحقات» (Expense, Any, Kind 5); <br>• «تحصيل مستحقات» (Income, Any, Kind 5); <br>• «إعفاءات وديون معدومة» (Expense, Any, Kind 0, used by entries only). <br>Kind 1/2/5 categories are **system-only**: they are refused on manual income/expense (409 `Finance.SystemCategory`). | Reports label them; one money path. |
| **D-R2-10** | A **loan collection is an Income document** with `LoanId`, created **PendingApproval** (the sponsorship-payment pattern). It is allocated **oldest first at approval**. A **payout is an Expense** with `LoanId`. | The ledger stays the single truth; the reconciliation lock and pending-outflow checks apply for free. |
| **D-R2-11** | The **sheet math is a pure `LoanMath`** in `Finance.Domain`, with *today* and the settings injected. Statuses and the sheet columns are **computed on read** and never stored. Only the lifecycle `Status` is stored. | It must equal the sheet; the grace days change statuses live, as in the sheet. |
| **D-R2-12** | **The schedule follows the execution date**, not the payout date. The payout document date ≤ today (the v1 rule). An execution date in the future is allowed (status «لم يبدأ»). | Sheet rule; avoids future-dated money. |
| **D-R2-13** | **A warned collection** (\|amount − installment\| > 0.50) is saved with the existing `NeedsReview = true` and the reason «المبلغ يختلف عن القسط». The review endpoint clears it. **No separate repayments table.** | Reuses the v1 field. |
| **D-R2-14** | **Entries are numbered `STL_`** (`ADJ_` is taken). They never write `MoneyLedger`. The date rule: the entry date must be **after** the latest approved reconciliation `AsOfDate` of any account in the entry's fund (409 `Finance.PeriodReconciled`). No future date. | K-2, K-6. |
| **D-R2-15** | **Depreciation is an explicit Finance-Manager run** for a month (`POST /assets/depreciation`). It is idempotent, catches up missing months, and can undo only the latest run. Month close calls it later. | K-2. |
| **D-R2-16** | **Payroll is department totals**, typed in Finance. Headcount is read from HR. Other deductions (advances, penalties) only reduce net pay. | K-5, Q-5. |
| **D-R2-17** | **New role «مسؤول القروض»** (`LoansOfficer`): Loans View/Manage/Collect. No `AllFunds`; the Finance Manager grants FundAccess to the loan fund. Marker `Seed.FinanceRolesV2`. | Q-3. |
| **D-R2-18** | **Settings** (the existing settings store): <br>• `Finance.Loans.DaysToExecution` = 0; <br>• `Finance.Loans.LateGraceDays` = 5; <br>• `Finance.Assets.MinValue` = 5000; <br>• `Finance.Entries.OpeningBalancesUntil` = null (E4 is refused while null). | Sheet tab الإعدادات + SR-7.3. |
| **D-R2-19** | Money is `numeric(18,2)`, EGP only, amount > 0, ≤ 100,000,000 (D-FIN-6). The national ID is `char(14)` digits only (`CHECK ~ '^[0-9]{14}$'`). The phone is `varchar(20)`. | Sheet validations. |

---

## 1. Domain model (new `fin` tables, 15)

The same rules as v1 apply:
- PascalCase; `Entity` + `IAuditable`; `xmin`; `IsActive` where it makes sense;
- other modules' ids are bare Guids with no FK;
- Arabic names use `ar_eg_icu`.

### 1.1 Loans (8 tables)

| # | Table | Key columns | Notes |
|---|---|---|---|
| 1 | `LoanCenters` «المراكز» | Id, NameAr, IsActive | Unique active name. |
| 2 | `LoanVillages` «القرى» | Id, CenterId FK, NameAr, IsActive | Unique (CenterId, NameAr). |
| 3 | `LoanProjects` «المشروعات» | Id, NameAr, IsActive | Unique active name. |
| 4 | `LoanProducts` «أنواع التمويل» | Id, NameAr, Amount, DiscountRate `numeric(5,4)` 0–1, Months 1–120, Notes?, **NetDue**, **Installment**, **LastInstallment** (computed and stored at save), IsLocked, IsActive | Unique name (sheet DV). NetDue = ROUND(Amount × (1 − rate), 2); Installment = ROUND(NetDue / Months, 2); Last = NetDue − Installment × (Months − 1). `IsLocked` is set when the first loan is created, and an update then returns 409 `Loan.ProductLocked`. Copying is a client call: GET, then POST a new product. |
| 5 | `Borrowers` «المستفيدون» | Id, FullName, **NationalId** `char(14)` UK, Phone, CenterId FK, VillageId FK, BeneficiaryId? (bare Guid), Notes?, IsActive | The village must belong to the center (domain + composite check by query). |
| 6 | `Loans` «القروض» | Id, Number `LN_`, BorrowerId FK, ProductId FK, ProjectId FK, FundId FK (the loan fund); RegistrationDate, ExecutionDateOverride?, **ExecutionDate**; copied terms: **Amount, DiscountRate, DiscountAmount, NetDue, InstallmentCount, InstallmentAmount, LastInstallmentAmount**; **CollectedAmount** (approval-maintained), **WrittenOffAmount** (default 0); GuarantorName?, GuarantorNationalId? `char(14)`, GuarantorPhone?; **Status** (1 Draft, 2 AwaitingApproval, 3 PayoutPending, 4 Active, 5 Paid, 6 WrittenOff, 7 Cancelled); IsConcurrent, ConcurrentApprovedBy?/At?; PayoutTransactionId?; CancelReason?; Notes? | CHECKs: <br>• `CollectedAmount BETWEEN 0 AND NetDue`; <br>• `WrittenOffAmount >= 0`; <br>• `CollectedAmount + WrittenOffAmount <= NetDue`; <br>• `InstallmentCount BETWEEN 1 AND 120`. <br>Unique `PayoutTransactionId` where not null. |
| 7 | `LoanInstallments` «أقساط القرض» | Id, LoanId FK, SeqNo, DueDate, Amount, **PaidAmount** `CHECK BETWEEN 0 AND Amount` | Unique (LoanId, SeqNo). Generated at payout approval. |
| 8 | `LoanAllocations` | Id, TransactionId (the collection Income), InstallmentId FK, Amount > 0, IsReversed, ReversedByTransactionId? | The `SponsorshipAllocations` shape. |

### 1.2 Shared

| # | Table | Key columns | Notes |
|---|---|---|---|
| 9 | `ContactLog` «سجل التواصل» | Id, PartyType (1 Sponsor, 2 Borrower), PartyId, SponsorshipId?, LoanId?, Reason (1 Overdue, 2 DueThisMonth, 3 EndingSoon, 4 Other), Outcome (1 Promised, 2 NoAnswer, 3 AlreadyPaid, 4 Travelling/Ill, 5 Refuses, 6 WillRenew, 7 WillStop), FollowUpOn?, Note?, ContactedBy, ContactedAtUtc | Insert-only by API (no update/delete endpoints). Only borrowers use it now (K-4). |

### 1.3 Simple entries

| # | Table | Key columns | Notes |
|---|---|---|---|
| 10 | `SimpleEntries` «التسويات» | Id, Number `STL_`; Template (1 Bill, 2 OwedToUs, 3 Retype, 4 Opening, 5 Forgive, 6 Free, 7 Payroll); Date, Amount; FromPlace / ToPlace (1 ExpenseType, 2 IncomeType, 3 WeOwe, 4 OwedToUs, 5 Assets, 6 Loans, 7 Opening); FromCategoryId? / ToCategoryId?; PartySupplierId? / PartyText?; FundId FK; RelatedTransactionId? (E3); LoanId? (E5 on a loan); PayrollPostingId?; **OpenAmount** (WeOwe / OwedToUs only, maintained by settlements); Description, Reference?, AttachmentPath?; Status (1 Draft, 2 Pending, 3 Approved, 4 Rejected, 5 Cancelled, 6 Reversed); ReversalOfId? (unique where not null); IsSystemGenerated; CreatedBy, SubmittedBy/At, ApprovedBy/At, RejectedBy/At/Reason | CHECKs: <br>• `FromPlace <> ToPlace OR FromCategoryId IS DISTINCT FROM ToCategoryId`; <br>• Amount > 0; <br>• `OpenAmount BETWEEN 0 AND Amount`; <br>• a category is required when the place is 1/2; a party is required when it is 3/4. |

### 1.4 Fixed assets

| # | Table | Key columns | Notes |
|---|---|---|---|
| 11 | `AssetCategories` «فئات الأصول» | Id, NameAr UK, DefaultLifeYears (0–50; 0 = none), IsActive | Seeded per SR-7.1. |
| 12 | `FixedAssets` «الأصول الثابتة» | Id, Number `FA_`, NameAr, CategoryId FK, FundId FK, Source (1 Purchase, 2 InKind, 3 Opening), AcquiredOn, Cost > 0, OpeningDepreciation ≥ 0 (Opening only), LifeYears 0–50, PurchaseTransactionId? (UK where not null), DonorSupplierId?, Location?, CustodianEmployeeId?, Status (1 Active, 2 Disposed), DisposedOn?, DisposalType? (1 Sold, 2 Scrapped, 3 Donated, 4 Lost), SaleTransactionId?, DisposalReason? | `CHECK (OpeningDepreciation <= Cost)`. |
| 13 | `AssetDepreciation` | PK (AssetId, Year, Month), Amount > 0, AccumulatedAfter, RunId (Guid), CreatedAtUtc | Insert by the run, delete only by "undo latest run". |

### 1.5 Payroll

| # | Table | Key columns | Notes |
|---|---|---|---|
| 14 | `PayrollPostings` «ترحيل الرواتب» | Id, Number `PRL_`, Year, Month, NoPayroll, PayAccountId?, Gross, Insurance, Tax, Other, EmployerShare, Net, Status (1 Draft, 2 Posted, 3 Reversed), PostedBy/At, ReversedBy/At/Reason | Partial unique (Year, Month) where Status <> 3. |
| 15 | `PayrollPostingLines` | Id, PostingId FK, DepartmentId (bare), DepartmentName (snapshot), Headcount, Gross, Insurance, Tax, Other, EmployerShare, **Net** (= Gross − Insurance − Tax − Other, `CHECK >= 0`), FundId FK, TransactionId? | Unique (PostingId, DepartmentId). |

### 1.6 Column changes to v1 tables

| Table | Change |
|---|---|
| `FinancialTransactions` | `+ LoanId?` (indexed), `+ SettlesEntryId?` (indexed), `+ PayrollPostingId?`. CHECK: at most one of `SponsorshipId`, `LoanId`, `SettlesEntryId` is set. |
| `TransactionCategories` | `+ Kind smallint NOT NULL DEFAULT 0` |
| `Funds` | The kind enum gains Loan (no column change if Kind already exists). Unique active Kind Loan. |
| Sequences | `ln`, `stl`, `fa`, `prl` (with the "not gapless" comment). |

**Count:** `\dt fin.*` goes from 15 to **30**. Record the real number.

---

## 2. `LoanMath` (pure, `Finance.Domain/Loans/LoanMath.cs`)

```
Input:  LoanTerms (NetDue, N, Last, M, ExecutionDate, Status, WrittenOff), installments (SeqNo, DueDate, Amount, PaidAmount),
        collections this month (sum), today, lateGraceDays
Output: LoanFigures { Collected S, Remaining T, PaidCount Q, RemainingCount, PaymentRatio U,
                      DueToDate V, Late W, RequiredThisMonth X, AmountThisMonth Y, PaidThisMonth Z,
                      FirstUnpaid AA, LastInstallmentDate AB, DisplayStatus }
```

| Rule | Formula |
|---|---|
| Q | count of installments with `PaidAmount = Amount` (allocation is oldest first, so they are the first Q) |
| T | `MAX(0, NetDue − S − WrittenOff)` |
| V | `today − g <= P ? 0 : MIN(M, MonthsDatedif(P, today − g))`, where MonthsDatedif = whole months, minus one if the end day < the start day |
| W | `MAX(0, V − Q)` |
| X | `MAX(0, MIN(M, (today.Year − P.Year) × 12 + today.Month − P.Month) − Q)` |
| Y | `MIN(T, X × N)` |
| AA | `T > 0 ? installments[Q].DueDate : null` |
| AB | `AddMonthsClamped(P, M)`: reuse the clamp of `SponsorshipScheduleBuilder` |
| DisplayStatus | WrittenOff → «معفى»; Cancelled → «ملغي»; Draft/AwaitingApproval/PayoutPending → «لم يبدأ»; T = 0 → «مسدد بالكامل»; W > 0 → «متأخر»; P > today → «لم يبدأ»; else «منتظم» |
| Schedule builder | SeqNo k = 1…M, DueDate = AddMonthsClamped(P, k), Amount = N except k = M → Last |
| Coverage preview | Walk the open installments oldest first with the amount and return `[ {SeqNo, Applied, Completes} ]`, plus `InstallmentsLeftAfter` and `RemainingAfter` |

**Proof:** `LoanMath` must reproduce **every cell of `FINANCE-R2-ANALYSIS.md` §3.2** for today = 2026-10-04 and g = 5. The proof seeds those 10 loans through the API (payouts back-dated by override and payout dates within the open period), then compares `GET /loans` against the table.

---

## 3. Flows and rules

### 3.1 Loan lifecycle

```
Register ──► Draft ──(payout)──► PayoutPending ──(payout approved)──► Active ──(T = 0)──► Paid
   │  borrower has Active/PayoutPending loan                                │
   └──► AwaitingApproval ──(Loans.Approve, not creator)──► Draft            ├──(E5 approved)──► WrittenOff
Cancel: Draft | AwaitingApproval | PayoutPending (cancels the pending payout doc) ──► Cancelled
Payout reversed (approved reversal) and no live collections ──► Cancelled
Collection reversed on a Paid loan ──► Active
```

| Area | Rule |
|---|---|
| **Register** | `POST /loans` `{borrowerId | newBorrower{…}, productId, projectId, registrationDate, executionDateOverride?, guarantor?, notes?}`. <br>• The product must be active; it is then locked. <br>• The borrower must be active; national ID 14 digits and unique (409 `Loan.NationalIdTaken`, which returns the existing borrower id). <br>• The village must belong to the center (400 `Loan.VillageNotInCenter`). <br>• ExecutionDate = override ?? registration + DaysToExecution. Registration date ≤ today. The override may be in the future. <br>• Terms are copied. `FundId` = the active loan fund (409 `Loan.FundMissing` if none). <br>• If the borrower has a loan in PayoutPending or Active → `IsConcurrent = true`, Status AwaitingApproval. |
| **Edit** | Only Draft or AwaitingApproval: project, dates, guarantor, notes. **The product can't change** (cancel and re-register). |
| **Approve concurrent** | `POST /loans/{id}/approve` needs `Loans.Approve`. The approver must not be the creator when `Finance.RequireDifferentApprover` is on (409 `Loan.SelfApproval`). AwaitingApproval → Draft. |
| **Payout** | `POST /loans/{id}/payout {accountId, date?, method?, reference?}`. <br>• The loan must be Draft (409 `Loan.NotPayable` otherwise; AwaitingApproval → 409 `Loan.NeedsManagerApproval`). <br>• The account must be active and in the loan fund (409 `Loan.AccountNotInLoanFund`). <br>• It creates an **Expense PendingApproval**: Amount = loan Amount, category «صرف قرض حسن», PayeeText = borrower name + national ID, LoanId. Date = `date ?? today`, ≤ today. <br>• The loan moves to PayoutPending and `PayoutTransactionId` is set. <br>• All v1 submit checks apply (pending-outflow balance warning). |
| **Payout approval** | Hook in `TransactionApproval`, the same position as the sponsorship hook. Locks: doc → **loan `FOR UPDATE`**. The loan must be PayoutPending with this doc. Then: <br>• engine posts −Amount; <br>• the schedule is generated (`LoanScheduleBuilder`); <br>• Status Active. <br>All in the same `SaveChangesAsync`. |
| **Payout reject / cancel** | Hook: loan back to **Draft** (it can be paid out again) and `PayoutTransactionId` cleared. |
| **Payout reversal approval** | Hook: lock loan → installments. Any live allocation → 409 `Loan.HasCollections`, and the reversal stays Pending. Otherwise the installments are deleted (no money ever touched them) and Status → Cancelled with the reason «عكس الصرف». |
| **Cancel** | `POST /loans/{id}/cancel {reason}` from Draft, AwaitingApproval or PayoutPending. PayoutPending also cancels the pending payout document through the v1 cancel path, in one transaction. |

### 3.2 Collections

| Area | Rule |
|---|---|
| **Preview** | `GET /loans/{id}/collections/preview?amount=&date=` returns: <br>• scheduled installment; next installment number (Q + 1); <br>• coverage list and its Arabic sentence; installments left after; remaining after; <br>• `check` = `Ok` / `AmountDiffers` / a blocking error code. <br>It writes nothing. The UI calls it live. |
| **Create** | `POST /loans/{id}/collections {date, amount, accountId, method?, notes?}`. The rules apply in the sheet's order: <br>1. the loan must be Active (409 `Loan.NotActive`; payout not approved → `Loan.NotPaidOut`); <br>2. the date is required and ≤ today (v1 400 `Finance.FutureDate`); <br>3. amount > 0; amount ≤ T − Σ pending collections (409 `Loan.Overpaid`, with the remaining amount in `detail`); <br>4. the account must be in the loan fund; <br>5. \|amount − N\| > 0.50 → `NeedsReview = true`, reason «المبلغ يختلف عن القسط». The last installment compares with `Last`. <br>It creates an **Income PendingApproval** (the creator is the recorder): category «سداد قرض حسن», SourceText = borrower, LoanId. The response includes the preview. |
| **Approval** | Hook. Lock order: doc → loan → open installments (`ORDER BY "Id" FOR UPDATE`) → accounts. <br>• Re-check the overpay (409 `Loan.Overpaid`). <br>• Allocate oldest first (`DueDate, SeqNo`); `PaidAmount` += applied; `LoanAllocations` rows; `CollectedAmount` += amount. <br>• T = 0 → Status Paid. <br>• Engine posts +amount. <br>The reconciliation period lock applies (v1). |
| **Reversal approval** | Hook: mark this income's allocations reversed; subtract from the installments and `CollectedAmount`; Paid → Active. The engine posts the opposite (v1). |
| **Review** | `POST /loans/collections/{transactionId}/review` needs `Loans.Approve`: it clears `NeedsReview` (only when the reason is the loan one). |
| **Contact log** | `POST /loans/{id}/contacts {reason, outcome, followUpOn?, note?}`; `GET /loans/{id}/contacts`. |

### 3.3 Write-off (E5 on a loan)

`POST /loans/{id}/write-off {reason, attachment?}` (`Loans.WriteOff`):
- the loan must be Active with T > 0 and **no pending collections** (409 `Loan.HasPendingCollections`);
- it creates `SimpleEntry` Template 5: Pending, From = Loans (6), To = ExpenseType «إعفاءات وديون معدومة», Amount = T, LoanId, FundId = the loan fund.

Approving the entry (`Entries.Approve`, not the creator):
- lock entry → loan;
- re-compute T;
- if T changed since the request → 409 `Loan.WriteOffStale` (the requester re-requests);
- otherwise `WrittenOffAmount` = T and Status WrittenOff.

Reversing the approved entry restores Active (or Paid if T = 0).

### 3.4 Simple entries

| Template | From → To | Fields | Who |
|---|---|---|---|
| E1 Bill not paid | WeOwe(party) → ExpenseType | party, category (Expense), amount, date, fund, attachment? | `Entries.Create` |
| E2 Owed to us | IncomeType → OwedToUs(party) | party, category (Income), amount, date, fund | `Entries.Create` |
| E3 Retype | ExpenseType(old) → ExpenseType(new), or Income likewise | `RelatedTransactionId` (an approved Income/Expense **not** of Kind 1/2/4/5), new category of the same direction and allowed in the same fund, amount ≤ original − Σ earlier approved/pending retypes of it | `Entries.Create` |
| E4 Opening | Opening → WeOwe / OwedToUs / Assets / Loans, or WeOwe → Opening | place, party?, amount, date ≤ `OpeningBalancesUntil` (409 `Entry.OpeningClosed` while null or after it), attachment **required** | `Entries.Create` |
| E5 Forgive | OwedToUs(party) or Loans → «إعفاءات وديون معدومة» | source entry (an OwedToUs entry with OpenAmount ≥ amount) or a loan (through §3.3), reason, attachment **required** | `Entries.Free` |
| E6 Free | any place → any place except the same place+category; cash is never a place | everything, reason, attachment **required** | `Entries.Free` |
| E7 Payroll | WeOwe(insurance / tax authority) → ExpenseType «الرواتب والأجور» / «حصة الجمعية في التأمينات» | system only (§3.6) | — |

| Area | Rule |
|---|---|
| **Workflow** | `POST /entries` (Draft), `PUT /entries/{id}` (Draft), `/submit`, `/approve`, `/reject {reason}`, `/cancel`, `/reverse {reason}`. <br>• Maker-checker as in D-FIN-12 (409 `Entry.SelfApproval`). <br>• Fund scope (404). <br>• The date rule D-R2-14 runs at submit and approve. |
| **OpenAmount** | Set to Amount at approval for From = WeOwe or To = OwedToUs; otherwise null. |
| **Reverse** | Creates a mirror entry (From/To swapped, `ReversalOfId`), Pending. At approval: <br>• the original becomes Reversed; <br>• an entry with settlements (OpenAmount < Amount) can't be reversed → 409 `Entry.HasSettlements` (reverse the settlements first); <br>• reversing E5-on-loan restores the loan (§3.3). |
| **Settlement (pay what we owe)** | `POST /expenses` with `settlesEntryId`: <br>• the entry must be Approved, WeOwe, in the same fund; <br>• the amount must be ≤ OpenAmount − Σ pending settlements (409 `Entry.OverSettled`); <br>• the category is forced to «سداد مستحقات»; <br>• PayeeSupplierId/PayeeText = the entry's party. <br>Approval hook: lock doc → **entry `FOR UPDATE`** → accounts; re-check; OpenAmount −= amount. Reversal restores it. **Collect what is owed to us** is the same with `POST /incomes` + an OwedToUs entry + «تحصيل مستحقات». |
| **Open amounts** | `GET /entries/open?side=weOwe|owedToUs&fundId` lists approved entries with OpenAmount > 0, the party, date, template and source posting. |
| **Effect sentence** | `GET /entries/preview` (or part of the create response) returns the Arabic sentence of SR-6.5, built server-side from the From/To and the category names. The web shows it as-is. |

### 3.5 Fixed assets

| Area | Rule |
|---|---|
| **Create** | `POST /assets` with `source`. <br>• **Purchase:** `purchaseTransactionId` must be an Approved Expense with category Kind 3, not linked yet (unique), and not reversed. Cost, date and fund come from it, and Cost ≥ `MinValue` (else 409 `Asset.BelowMinValue`). <br>• **InKind:** cost, date ≤ today, fund, donor?. <br>• **Opening:** cost, date, OpeningDepreciation. <br>LifeYears defaults from the category. Number `FA_`. |
| **Edit** | Name, location, custodian (a custody change), notes, at any time while Active. Cost, date, life and fund can change only while the asset has no depreciation rows (409 `Asset.HasDepreciation`). |
| **Depreciation run** | `POST /assets/depreciation {year, month}` (`Assets.Depreciate`). <br>• The month must be a **completed** month, i.e. before the current month (409 `Asset.MonthNotClosed`; revised in `FINANCE-R2-EXEC-REVIEW.md` R6). <br>• For every Active asset (or one Disposed after that month) with LifeYears > 0 and AcquiredOn < the first day of month+1, write every **missing** month from the month after acquisition to the requested month. <br>• monthly = ROUND(Cost / (Life × 12), 2); the last month takes `Cost − OpeningDepreciation − accumulated`; it never goes below 0 and stops at fully depreciated. <br>• One `RunId`. It returns the per-asset amounts. A re-run writes 0 rows. |
| **Undo** | `DELETE /assets/depreciation/{year}/{month}`: only the **latest** month that has rows, and only when no row of a later month exists. Finance Manager. |
| **Dispose** | `POST /assets/{id}/dispose {date, type, saleTransactionId?, reason}` (`Assets.Dispose`). <br>• Sold needs an Approved Income linked (optional but recommended); the gain/loss = sale − book value is returned. <br>• Depreciation for months after the disposal month is refused. <br>• Reversal: `POST /assets/{id}/restore` while no later depreciation exists. |
| **Register** | `GET /assets?categoryId&fundId&status&custodianId&format=csv`: cost, accumulated, book value, monthly. `GET /assets/{id}/history` returns the audit rows for custody/location changes (the v1 history pattern). |

### 3.6 Payroll posting

| Area | Rule |
|---|---|
| **Sheet** | `POST /payroll {year, month}`: <br>• creates a Draft with **one line per active HR department**: headcount from HR; amounts copied from the last Posted month if any, else 0; fund = last month's fund, else Kitchen when the department name/kind is kitchen (L0 confirms how to tell), else General. <br>• `PUT /payroll/{id}/lines` (Draft only). <br>• `POST /payroll/{id}/no-payroll` marks the month NoPayroll (no lines needed). |
| **Post** | `POST /payroll/{id}/post {payAccountId}` (`Payroll.Post`): <br>• needs Σ Net > 0, and every line fund in the caller's scope (404). <br>• It creates **one Expense PendingApproval per fund** (Σ Net of that fund's lines), category «الرواتب والأجور», PayrollPostingId, PayeeText «رواتب <month>», through the v1 create + submit path. The pay account fund must equal the expense fund; if the chosen account is not in a line's fund → 409 `Payroll.AccountFundMismatch`, with the funds listed (a second account per fund can be added later). <br>• It creates **auto-approved E7 entries**, `IsSystemGenerated`, ApprovedBy = poster: <br>  – WeOwe «التأمينات الاجتماعية» → «الرواتب والأجور» for Σ Insurance; <br>  – WeOwe «مصلحة الضرائب» → «الرواتب والأجور» for Σ Tax; <br>  – WeOwe «التأمينات الاجتماعية» → «حصة الجمعية في التأمينات» for Σ EmployerShare; <br>  – one entry per fund; skip zero amounts. <br>• Status Posted. One transaction. |
| **Reverse** | `POST /payroll/{id}/reverse {reason}`: <br>• refused if any net-pay expense is Approved (409 `Payroll.HasApprovedPayments`: reverse those through v1 first) or any E7 entry has settlements; <br>• otherwise pending drafts are cancelled, the E7 entries are marked Reversed (system), and Status Reversed. |
| **Privacy** | No employee ids or names in any payroll table (SR-8.5). |

### 3.7 Reports and dashboard

| Endpoint | Content |
|---|---|
| `GET /loans?centerId&villageId&projectId&productId&status&search&page&size&format=csv` | Every sheet column (§2) + number, borrower, phone, guarantor. Search covers name, national ID and phone. The status filter is applied after computing (set-based load: loans + installments + this-month collections in **3 queries**). |
| `GET /loans/{id}` / `GET /loans/{id}/statement` | Header, terms, the three figure rows, ratio, **payments list** (number in collection order, date, amount, scheduled, notes, check), **full schedule**, contacts. |
| `GET /borrowers?search` / `GET /borrowers/{id}` | A borrower with all their loans; «بدون تمويل» when there are none. |
| `GET /loans/dashboard?centerId&villageId` | The SR-5.13 blocks: <br>• 6 overall KPIs and 6 month KPIs; <br>• required this month (all rows, paged); <br>• by center, by village (of the center filter), by project; <br>• status counts; last 12 months (amount + count); top 10 late. <br>All follow the filters. Fixed command count, recorded. |
| `GET /loans/fund-summary?from&to` | Loan fund: opening cash, donations in (Kind 0 income), payouts, collections, closing cash; outstanding with borrowers; grants (Σ DiscountAmount of loans paid out in the range); write-offs; donors list (top donors in range). |
| `GET /reports/position?asOf` | «ما نملكه وما علينا»: <br>• cash by fund (v1 balances); <br>• loans outstanding (Σ NetDue − Collected − WrittenOff of Active + Paid); <br>• asset book value (Cost − OpeningDepreciation − Σ depreciation ≤ asOf, Active); <br>• open OwedToUs; open WeOwe; <br>• net. <br>Per fund and total. |
| `GET /entries?template&status&fundId&from&to&format=csv` | Register. |
| `GET /payroll?year` | Postings with lines and linked documents. |

Every endpoint is fund-scoped (the loan fund, or the entry/asset/line fund) and returns 404 outside scope. The v1 CSV injection guard applies.

---

## 4. Permissions and roles

Add 16 permissions (`FinancePermissionSource.ExpectedCount` 23 → **39**, or the real current count + 16; record it):

| Group | Permissions |
|---|---|
| `Loans` | View, Manage (borrowers, register, edit, cancel, payout request), Collect (collections, contacts), Approve (concurrent loans, collection review), WriteOff (request), Setup (centers, villages, projects, products, loan settings) |
| `Entries` | View, Create (E1–E4), Approve, Free (E5, E6) |
| `Assets` | View, Manage, Dispose, Depreciate |
| `Payroll` | View, Post |

Every action is `ImpliedBy` its group's View. `Entries.Free`, `Loans.WriteOff` and `Assets.Depreciate` are `IsDangerous`.

**Roles** (`Seed.FinanceRolesV2`, idempotent, the `KitchenRoleSeeder` pattern):

| Role | Gets |
|---|---|
| FinanceManager | all 39 |
| Accountant | 17 + `Loans.View/Manage/Collect`, `Entries.View/Create`, `Assets.View/Manage`, `Payroll.View` = **25** |
| **LoansOfficer** «مسؤول القروض» (new, `FinanceRoleNames`) | `Loans.View`, `Loans.Manage`, `Loans.Collect` = **3** |

The catalog grows by 16. Record the real numbers. On the dev DB **after restart**, the existing roles must be unchanged except the additions.

**Lookups for the loans officer:** `GET /loans/lookups/accounts` (active loan-fund accounts in scope), `/centers`, `/villages?centerId`, `/projects`, `/products`, gated by `Loans.View`. The officer never needs `Accounts.View`.

**Authorization order (unchanged):** route claim (403) → fund scope (404) → state (409). Add the new scoped types to AMS0002 `ScopedSetTypeNames`: `Loan`, `LoanInstallment`, `LoanAllocation`, `SimpleEntry`, `FixedAsset`, `AssetDepreciation`, `PayrollPosting`, `PayrollPostingLine`, `ContactLog`. Borrowers and the loan lookups are **not** fund-scoped (a borrower has no fund), but every borrower endpoint requires `Loans.View`. Check for simple-name collisions; a positive control is required.

---

## 5. Errors

Every new `Error.Code` goes in **both** resx files (Arabic + English):
- `Loan.*`: NotFound, NationalIdTaken, VillageNotInCenter, ProductLocked, ProductInactive, FundMissing, NeedsManagerApproval, SelfApproval, NotPayable, AccountNotInLoanFund, NotActive, NotPaidOut, Overpaid, HasCollections, HasPendingCollections, WriteOffStale;
- `Entry.*`: NotFound, NotEditable, SelfApproval, OpeningClosed, OverSettled, HasSettlements, InvalidPlaces, CategoryMismatch, RetypeExceedsOriginal, AttachmentRequired;
- `Asset.*`: NotFound, BelowMinValue, PurchaseAlreadyLinked, NotAssetPurchase, HasDepreciation, NotLatestRun, Disposed;
- `Payroll.*`: NotFound, MonthAlreadyPosted, NotDraft, HasApprovedPayments, AccountFundMismatch, NothingToPost;
- `Finance.SystemCategory`.

Arabic texts use the sheet's wording where one exists, e.g. `Loan.Overpaid` = «زيادة عن عدد الأقساط — المتبقي على المستفيد {0} فقط».

---

## 6. Lock order (write it in CLAUDE.md)

| Path | Lock order |
|---|---|
| Transaction approval | **document → sponsorship row → sponsorship installments (by Id) → loan row → loan installments (by Id) → settled entry → accounts (by Id)**. A document has at most one of sponsorship, loan or settled entry (CHECK), so in practice it is one branch. |
| Entry approval | entry → loan (E5) → nothing else. |
| Payroll post | posting row → creates documents (no account locks; submit only). |

Enforce it with a grep/`check-lock-order.mjs` check if the repo already has one for kitchen (RV N12). Otherwise extend that script.

---

## 7. Steps (one session, one commit per step, branch `finance-r2`)

Branch from **`master` after the API-review-fixes PR is merged**. L0 checks this and records the head. If it is not merged, branch from `api-review-fixes` and say so.

After every step:
- `dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format --verify-no-changes`;
- `has-pending-model-changes` clean for every context;
- `fin_balance_check.sql` → 0 rows, plus **`fin_loan_check.sql`** → 0 rows from L3 on;
- secret grep 0; "no test projects";
- PROGRESS written before the commit.

Take a `pg_dump -Fc` of the dev DB before L1. Fresh-DB proofs run on `ams_modular_finr2_fresh`.

| Step | Content | Exit: proved by attempting the forbidden thing, output quoted |
|---|---|---|
| **L0** | Research, no code. Confirm with file:line: <br>• `FundKind` / `AppliesTo` enums and how category–fund matching works; <br>• the sponsorship hooks in `TransactionApproval`, reject/cancel and reversal (where to add the loan and settlement hooks); <br>• `SponsorshipScheduleBuilder` month clamp (reuse); <br>• `NeedsReview` fields and any endpoint that clears them; <br>• the seeded categories (does «الرواتب والأجور» exist?); <br>• `IEmployeeDirectory` / `Hr.Contracts`: departments + headcount available? how to tell a kitchen department?; <br>• the settings store API; `IFileStorage` usage; <br>• `FinancePermissionSource.ExpectedCount` and the catalog total today; the role seeder marker pattern; <br>• AMS0002 lists; kproof `run.mjs` / `seed-users.mjs`; the lock-order check script; <br>• the current `\dt fin.*` count and sequences; the master head. <br>Write the CLAUDE.md «Finance rev. 2» header and the L0 disagreements list. | Every plan fact confirmed or corrected in PROGRESS with file:line. Baseline dump taken. |
| **L1** | Migration `FinanceR2`: <br>• 15 tables, the column changes, 4 sequences; <br>• CHECKs and partial unique indexes; <br>• `ContactLog` REVOKE UPDATE/DELETE (insert-only like history). <br>Seeder (idempotent): loan fund, the D-R2-9 categories (+ Kind on the existing ones), asset categories, the D-R2-18 settings. 16 permissions; `LoansOfficer`; `Seed.FinanceRolesV2`. | Fresh + dev migrate clean. `\dt fin.*` = 30. The CHECK violations are attempted and quoted: <br>• collected > net; <br>• national ID `123`; <br>• two live payrolls for the same month; <br>• a second active Loan-kind fund. <br>Zero cross-schema FKs. Catalog and role counts on fresh **and** dev after restart; a second boot changes 0 rows. |
| **L2** | Loan setup: <br>• centers / villages / projects CRUD + status; <br>• products CRUD with computed NetDue/Installment/Last + lock + copy; <br>• the loan settings GET/PUT; <br>• borrowers CRUD + search; <br>• `LoanMath` + `LoanScheduleBuilder` (pure); <br>• lookups. | Product 12,000 / 10 % / 12 → 10,800 / 900 / 900. 10,000 / 0 / 12 → 833.33 / **833.37**. Duplicate product name → 409. Months 0 or 121 → 400. Village of another center → 400. National ID 13 digits → 400; duplicate → 409. A Cook / no-permission user → 403. |
| **L3** | Loan lifecycle: <br>• register (+ new borrower inline), edit, concurrent approval, cancel; <br>• payout → Expense; <br>• approval / reject / cancel / reversal hooks; <br>• schedule generation; <br>• `fin_loan_check.sql`: <br>  – Σ live allocations per installment = PaidAmount; <br>  – Σ live allocations per loan = CollectedAmount; <br>  – Σ installments = NetDue for Active/Paid loans; <br>  – PayoutTransaction approved ⇔ Status ∈ {4, 5, 6}. | Second loan while the first is Active → AwaitingApproval; payout → 409 `NeedsManagerApproval`; the creator approves → 409 `SelfApproval`; another manager approves → Draft. Payout from a General-fund account → 409. Payout approved → 12 installments, the last is 833.37 for the 10,000 product; ledger −10,000; balance check 0 rows. Payout rejected → loan Draft again. Cancel PayoutPending → loan Cancelled **and** the doc Cancelled. A product used by a loan → update 409. |
| **L4** | Collections: <br>• preview, create, approval allocation, reversal, review; <br>• contacts; <br>• list / detail / statement / borrower; <br>• dashboard; fund summary; CSV. | **§3.2 table reproduced cell by cell** (10 loans, today 2026-10-04, g = 5; quote the JSON vs the table). 1,200 on a 900 installment → NeedsReview + coverage «القسط 5 كاملًا و 300 من القسط 6». Amount > remaining → 409 with the remaining in `detail`. Pending 900 + new 9,000 on T = 9,500 → 409 (pending counted). **Two concurrent approvals that together exceed T → one 200, one 409**; the CHECK holds; the loan check returns 0. Reverse a collection on a Paid loan → Active and installments restored. Reversing the payout with live collections → 409 `HasCollections`. Changing LateGraceDays 5 → 0: loan 3 becomes متأخر (V 10→11) and loan 8's W goes 3→4; the others are unchanged (quoted; corrected by the execution plan's L0). Dashboard with center إبشواي → 4 borrowers / 16,200 collected (the prototype figures). Command counts recorded. A loans officer without FundAccess → 404 on a loan; with access → 200; and 403 on `/transactions/{id}/approve`. |
| **L5** | Simple entries: <br>• E1–E7 create / edit / submit / approve / reject / cancel / reverse; <br>• preview sentence; attachment; <br>• open amounts; settlement in income/expense create + approval hook + reversal; <br>• write-off on a loan (§3.3); <br>• the date rule. | E1 3,250 approved → open 3,250. Settle 2,000 → open 1,250; settle 1,500 → 409 `OverSettled`; reverse the settlement → 3,250. Reverse E1 with a settlement → 409. E3 retype more than the original → 409. E3 on a loan collection (Kind 2) → 409. E4 while `OpeningBalancesUntil` is null → 409. E6 by an accountant → 403. Self-approve → 409. Write-off with a pending collection → 409. Write-off approved → WrittenOff, T 0, the position report's loans drop by T. A collection approved between request and approval → 409 `WriteOffStale`. An entry dated on/before the fund's latest reconciliation → 409. **No `MoneyLedger` row is ever written by an entry** (psql count before/after). |
| **L6** | Assets: <br>• categories; <br>• create (3 sources); edit / custody; <br>• depreciation run / undo; <br>• dispose / restore; <br>• register + CSV; history. | From a purchase of a non-asset category → 409. The same purchase twice → 409. Below 5,000 → 409. The prototype's 4 assets: run to 2026-08 → the accumulated values 5,000 / 19,500 / 8,600 / 0 (land); the run for 2026-09 adds **1,450.00**; a re-run adds 0 rows; undo 2026-08 while 2026-09 exists → 409; undo 2026-09 → OK. The last month makes accumulated equal to cost exactly (a 3-year asset walked to the end). Dispose, then run a later month → no row for it. |
| **L7** | Payroll: <br>• sheet create with HR prefill / copy-last; lines; no-payroll; <br>• post (expenses per fund + E7 entries); reverse; list. | The prototype sheet (gross 10,100; insurance 1,050; tax 210; other 100) → net 8,740: General 6,080 + Kitchen 2,660 = two Pending expenses; open WeOwe 1,050 + 210. A second post for September → 409. Reverse after approving one expense → 409; after reversing that expense → OK, and the open amounts vanish. The pay account in a single fund while the lines span two → 409 `AccountFundMismatch`. `\d` shows no employee columns in the payroll tables. |
| **L8** | `GET /reports/position`. Docs: <br>• `FINANCE-TABLES.md` cards for the 15 tables; ERD update; <br>• CLAUDE.md «Finance rev. 2 corrections» + lock order; <br>• the web follow-ups list in PROGRESS (every new endpoint and code). <br>Proofs: `scripts/kproof/proofs/fin9.mjs` (loans) … `fin12.mjs` (payroll) registered in `run.mjs`; `seed-users.mjs` + LoansOfficer. Full suite on dev and fresh. Draft PR into `master`. | Position report identity: cash + loans + assets + owed-to-us − we-owe = net, each part equal to its source query (psql quoted). The suite is all green on both DBs. Counts re-proved (catalog, roles, `\dt fin.*` = 30, balance + loan checks 0). |

---

## 8. Risks

| Risk | Mitigation |
|---|---|
| Changing `TransactionApproval` breaks v1 money paths | Hooks mirror the sponsorship branch. The full v1 suite (`fin1…fin8`) re-runs at L3, L4 and L5, not only at L8. |
| Allocation race | Lock order §6 + CHECK + the L4 concurrency proof. |
| `LoanMath` differs from the sheet | The §3.2 table proof and the fixed *today*. `OrganizationCalendar` is injectable; if it isn't, L0 says how the proofs fix the date (e.g. back-dated data relative to the real today, with the expected values recomputed by the same formula in `lib.mjs`). |
| Back-dating old loans (no import) collides with the reconciliation lock | Documented: enter historic collections **before** reconciling the loan-fund account, or reconcile only after the backlog. The 409 message says so. |
| Category Kind breaks existing category screens | Default 0; existing endpoints return `kind` additively; manual use of system kinds → 409 only for the new system categories. |
| Payroll HR seam missing | L0 decides: an additive batch method in `Hr.Contracts` (no behaviour change in HR), recorded. |
| Dev DB lacks the new roles or categories | Marker V2 + the idempotent seeder, proved after restart. |

---

## 9. Questions the session must not guess

Answer them by the defaults below. Record each one under «Decisions taken».

1. *"Sponsors for the whole fund"* = donations (income) to the loan fund. No recurring fund sponsorship (`FINANCE-R2-ANALYSIS.md` Q-1).
2. A kitchen department is identified by what L0 finds in HR (a kind, a flag, or a name containing «مطبخ»). If none exists, the default fund is General and the Finance Manager picks per line.
3. Anything else the plan is silent about: take the safest option, never invent a business rule, and list it.

---

## 10. Out of scope (recorded, not built)

- Angular screens (the web plan follows; the prototype `finance-v2-prototype.html` already shows every screen).
- Rev. 1 simplified items: <br>• new-operation screen; types / open-ended sponsorships; <br>• donor credit; payouts + shortfall coverage; <br>• receipts PDF; multi-fund accounts; <br>• month close; budget; <br>• sponsor follow-up; simplified activity report; accountant export. <br>Loans plug into receipts, month close and the activity report when those are built.
- Excel import (D-R2-7).
- Rescheduling, early-payoff discounts, penalties on late installments, recurring fund sponsorships.
- Per-employee payroll calculation.

---

## 11. Traceability

| Requirement (`FINANCE-V2-SIMPLIFIED.md`) | Where |
|---|---|
| SR-5.1–5.2 settings and lists | §1.1 tables 1–3, D-R2-18, L2 |
| SR-5.3–5.5 funding types | table 4, L2 |
| SR-5.6–5.8d borrowers, loans, calculations, statuses | tables 5–7, §2, §3.1, L3/L4 |
| SR-5.9–5.12 collections and checks | §3.2, D-R2-10/13, L4 |
| SR-5.13–5.15 dashboard, follow-up, statement | §3.7, `ContactLog`, L4 |
| SR-5.16 import | dropped (D-R2-7) |
| SR-6.1–6.8 simple entries and open amounts | table 10, §3.4, L5 |
| SR-7.1–7.7 fixed assets | tables 11–13, §3.5, L6 |
| SR-8.1–8.5 payroll | tables 14–15, §3.6, L7 |
| SR-4.4(c) what we own and owe | §3.7 position, L8 |
| Owner decisions D-R2-1…7 | §0, §3.1, §3.3 |
