# Finance (Accountant) Module — Plan

**Repository:** `D:\Freelance\Association\repos\accosiation_api` (`Ams.Modular`)
**Date:** 2026-09-29
**Scope:** backend only (API), in the same architecture as Hr, Inventory, Suppliers, Beneficiaries and Kitchen. No Angular work (a separate web plan follows once the API is reviewed). No tests (repository rule); proofs go in the kproof suite.
**Source:** the owner's functional requirements FR-01…FR-52 (§10 maps each one to where it is built). There is no WPF source, so **this plan is the specification**. Where it is silent, the session stops and asks.

> The Finance module keeps the association's money: cash boxes and bank accounts, grouped into separate funds (General Charity Fund, Kitchen Fund). It records income, expenses and transfers through an approval workflow, posts approved movements to an insert-only money ledger, tracks sponsorships (kafala) and their payment schedules, reconciles cash counts and bank statements, and reports per fund, account, category and kitchen.

---

## 0. Decisions

### Owner decisions (2026-09-29)

| # | Decision |
|---|---|
| **D-FIN-1** | **Fund ledger, not double-entry.** Accounts + funds + one insert-only signed money ledger (the same shape as `inv` / `kit` stock ledgers). No chart of accounts, no debit/credit journals, no trial balance. |
| **D-FIN-2** | **The sponsor is a `sup.Suppliers` donor.** A sponsorship's sponsor is a supplier row whose type is not `Vendor` (DonorIndividual, DonorOrganisation, Government, Other), read through `ISupplierDirectory`. No sponsor table in Finance. |
| **D-FIN-3** | **Kitchen purchases create draft expenses automatically.** A confirmed kitchen purchase receipt from a vendor raises an integration event; Finance creates a **Draft** Kitchen-Fund expense. The accountant picks the paying account, submits, and it is approved like any other expense. The meal-cost seam (`IIngredientValueSource`) is **not** replaced in v1. |
| **D-FIN-4** | **API first.** The web screens get their own plan after the API review. |

### Defaults this plan applies (change any before execution)

| # | Default | Why |
|---|---|---|
| **D-FIN-5** | Module `Finance`, schema `fin`, permission prefix `Finance.` with `Module "Finance"`. `SchemaOrder` += `"finance"` (appended). | Same convention as `kit`. |
| **D-FIN-6** | **Single currency, EGP.** Money is `numeric(18,2)`, amounts > 0, max 100,000,000 per transaction. | No FR mentions currency. |
| **D-FIN-7** | **Two system funds are seeded** (`General` «صندوق الخير العام», `Kitchen` «صندوق المطبخ», `IsSystem = true`, can't be deactivated). More funds (e.g. زكاة) can be created with `Kind = Other`. | FR-06/07 need two; associations commonly separate zakat too — costs nothing. |
| **D-FIN-8** | **One Kitchen Fund, not one per kitchen.** Kitchen-fund transactions carry an optional `KitchenId` (and `SeasonId`) dimension for per-kitchen reports. | FR-07/23 say "the Kitchen Fund"; the dimension gives per-kitchen numbers without splitting money. |
| **D-FIN-9** | **Every account belongs to exactly one fund** (FR-03). A fund's balance = Σ its accounts' balances. Moving money between funds = a transfer between accounts of different funds (flagged inter-fund). An account's fund can't change once it has ledger rows. | Keeps "where is the money physically" and "whose money is it" as one fact. |
| **D-FIN-10** | **No negative balances.** Every account keeps a cached `Balance` with `CHECK (Balance >= 0)`, written only by `MoneyLedgerEngine` with a conditional update. No overdraft. | FR-17; the same guarantee as `KitchenStock`. |
| **D-FIN-11** | **Only Approved transactions move money.** Draft / PendingApproval / Rejected / Cancelled never touch the ledger. Reports count Approved only (the register can show any status). | FR-48/49. |
| **D-FIN-12** | **Maker-checker:** the approver must not be the creator (409 `Finance.SelfApproval`). Setting `Finance.RequireDifferentApprover` (default `true`). | Standard control for charity money. |
| **D-FIN-13** | **Corrections are reversals** (FR-50). `Reverse` on an Approved transaction creates a `Reversal` transaction (PendingApproval) that, when approved, posts the exact opposite ledger rows **on its own date**. A transaction is reversed at most once; a reversal can't be reversed. To "edit", reverse and record a new one. | FR-49/50. |
| **D-FIN-14** | **Transfers support Cash→Bank, Bank→Cash, Bank→Bank and Cash→Cash**, within a fund or across funds. Same account → 400. Transfers are never income or expense (FR-21); inter-fund transfers show as "تحويلات واردة / صادرة" in fund reports. | FR-19 lists three; Cash→Cash (general cash box → kitchen cash box) is the common way to fund the kitchen. |
| **D-FIN-15** | **Sponsorship periods = interval unit + count** (`Day`, `Week`, `Month`, `Year` × N). Presets: Weekly (Week×1), Monthly (Month×1), Quarterly (Month×3), SemiAnnual (Month×6), Yearly (Year×1), Custom (any unit × N). **End date is required**; the whole schedule is generated at activation. Month-based due dates clamp to the month's last day (start 31 Jan → 28/29 Feb → 31 Mar). | FR-29/30/31. A required end date avoids a schedule-extender job. |
| **D-FIN-16** | **A sponsorship payment is an Income transaction** (category «كفالات», source = the sponsor, `SponsorshipId` set). It is allocated to installments **only when approved**, oldest open installment first (FIFO), partial allowed (FR-35). Paying more than the remaining total → 409 `Sponsorship.Overpaid` (no credit balance in v1). | One money path; the ledger stays the single source of truth. |
| **D-FIN-17** | **Overdue** = an installment whose `DueDate + GraceDays < today` and `Paid < Expected`. Setting `Finance.SponsorshipGraceDays`, default **7**. Computed on read, never stored. | FR-34. |
| **D-FIN-18** | **Reconciliation locks the period.** After a reconciliation of account A at date D is approved, no transaction on A dated ≤ D can be approved (409 `Finance.PeriodReconciled`). Reversals of old transactions post on today's date, so they are never blocked. | FR-38..40; keeps approved reconciliations true. |
| **D-FIN-19** | **Fund access scope** (like kitchen staff): `FundAccess(FundId, EmployeeId)` rows limit what a user sees and operates; `Finance.Funds.AllFunds` bypasses it. Out of scope → **404**, never 403. Seeded Accountant and FinanceManager get `AllFunds`, so a small association never needs to assign anything. | FR-52 ("role-based"), and lets a kitchen accountant see only the Kitchen Fund. |
| **D-FIN-20** | **Kitchen auto-draft rule** (D-FIN-3): the event fires when a **Goods** receipt is confirmed into a **kitchen store** (`Warehouse.KitchenId`) or against a PO raised by a kitchen, and its supplier is a **Vendor**. Donated (non-vendor) receipts never create an expense — in-kind value is not money spent. Draft amount = Σ(qty × UnitValue) of valued lines; 0 if none are valued (flagged «بلا سعر»). A confirmed receipt later cancelled → its draft/pending expense is cancelled by the system; an **approved** one is only flagged `NeedsReview` (never auto-reversed: money may have been paid). | FR-26. |
| **D-FIN-21** | **Money contributions** stay out of Inventory (the existing `ContributionKind.RoutesToInventory = false` rejection at receipt confirm is unchanged). A money donation is recorded here as Income with the donor as source. Update the `ContributionKind` doc comment to point at Finance. | The boundary Inventory already enforces "for the eventual Accountant module". |
| **D-FIN-22** | Payment methods: `Cash`, `BankTransfer`, `Cheque`, `Card`, `MobileWallet` (InstaPay / محافظ). Optional on income/expense; `Cash` requires a Cash account, `BankTransfer`/`Cheque`/`Card` a Bank account. | Egyptian practice. |
| **D-FIN-23** | **One optional attachment per transaction** (invoice / receipt scan) through the existing `IFileStorage` (`module=Finance, entity=Transaction`), same size/content-type rules as Hr uploads. Removable only while Draft. | Auditors ask for the invoice; the infrastructure already exists. |
| **D-FIN-24** | Roles **Accountant** «محاسب» and **FinanceManager** «مدير مالي» seeded once from Hr (`Seed.FinanceRolesV1`, `FinanceRoleNames` in `Hr.Contracts`), same pattern as `KitchenRoleSeeder`. Admin gets everything through the normal registry path. No Finance permission is granted to existing Kitchen/Inventory roles. | D-KIT-13 precedent. |

---

## 1. Domain model (`fin` schema)

All tables: PascalCase, derive from `Entity` with `IAuditable`, `xmin`, `IsActive` where it makes sense. Other modules' ids (`SupplierId`, `BeneficiaryId`, `KitchenId`, `SeasonId`, `EmployeeId`, receipt/PO/production-order ids) are **bare Guids, no FK**. Arabic name columns use the `ar_eg_icu` collation.

| # | Table (Arabic) | Key columns | Notes |
|---|---|---|---|
| 1 | `Funds` «الصناديق» | Id, Code, NameAr, NameEn?, Kind (General=1, Kitchen=2, Other=3), IsSystem, IsActive | Seeded General + Kitchen. Unique active Kind for General/Kitchen. |
| 2 | `FundAccess` | PK (FundId, EmployeeId), GrantedBy, GrantedAtUtc | Same shape as `KitchenStaff`. |
| 3 | `FinancialAccounts` «الخزائن والحسابات البنكية» | Id, Number `FAC_`, NameAr, Type (Cash=1, Bank=2), FundId, BankName?, BankBranch?, AccountNumber?, Iban?, CustodianEmployeeId? (cash), OpeningBalance, OpeningDate, **Balance** `CHECK >= 0`, IsActive | `Balance` written only by `MoneyLedgerEngine`. Bank fields required when Type = Bank. |
| 4 | `TransactionCategories` «بنود الإيرادات والمصروفات» | Id, Code, NameAr, Direction (Income=1, Expense=2), AppliesTo (AnyFund=0, General=1, Kitchen=2), ParentId? (one level), IsSystem, IsActive | Seeded; system ones: «كفالات» (income), «مشتريات المطبخ» (expense), «فروق تسوية» (both directions via two rows). |
| 5 | `FinancialTransactions` «الحركات المالية» | Id, Number (`INC_`/`EXP_`/`TRF_`/`ADJ_`/`REV_`), Type (Income=1, Expense=2, Transfer=3, Adjustment=4, Reversal=5), Date, Amount, **AccountId?** (income/expense/adjustment), **FromAccountId? / ToAccountId?** (transfer), FundId (copy of the account's fund; transfer: the source fund), ToFundId? (transfer), IsInterFund, CategoryId?, AdjustmentSign? (+1/−1), PaymentMethod?, SourceSupplierId?, SourceText?, PayeeSupplierId?, PayeeBeneficiaryId?, PayeeText?, Reference?, Notes?, KitchenId?, SeasonId?, SponsorshipId?, SourceReceiptId? (unique where not null), SourcePurchaseOrderId?, ProductionOrderId?, ReconciliationId?, ReversesTransactionId? (unique where not null), ReversedByTransactionId?, Status (Draft=1, PendingApproval=2, Approved=3, Rejected=4, Cancelled=5), IsSystemGenerated, NeedsReview, NeedsReviewReason?, AttachmentPath?, CreatedBy, SubmittedBy/At, ApprovedBy/At, RejectedBy/At/Reason, CancelledBy/At/Reason | One table for every money document. **CHECKs per Type**: Income/Expense need AccountId + CategoryId (account may be null only while Draft and `IsSystemGenerated`); Transfer needs From ≠ To and no CategoryId; Reversal needs ReversesTransactionId; KitchenId/SeasonId only when the fund is Kitchen (domain + CHECK on `FundKind` copy). Amount > 0 except a system Draft at 0 («بلا سعر»). |
| 6 | `TransactionStatusHistory` | Id, TransactionId, FromStatus?, ToStatus, EmployeeId?, AtUtc, Reason? | Insert-only. Readable approval trail (FR-51) on top of the audit interceptor. Null employee = system. |
| 7 | `MoneyLedger` «سجل الحركات» | Id, AccountId, FundId, TransactionId, **signed Amount**, EntryType (Opening, Income, Expense, TransferOut, TransferIn, AdjustmentIn, AdjustmentOut, ReversalIn, ReversalOut), Date, CategoryId?, KitchenId?, PostedAtUtc, PostedBy | **Insert-only**: `REVOKE UPDATE, DELETE` + `BEFORE UPDATE OR DELETE` trigger, exactly as the `inv`/`kit` ledgers. Σ Amount per account = `FinancialAccounts.Balance` (proved every session). |
| 8 | `Sponsorships` «الكفالات» | Id, Number `SPN_`, SponsorSupplierId, BeneficiaryId, FundId (default General), CategoryId (default «كفالات»), Amount (per period), IntervalUnit, IntervalCount, Preset, StartDate, EndDate, Status (Draft=1, Active=2, Suspended=3, Completed=4, Cancelled=5), Purpose?, Notes?, SuspendedAtUtc?, CancelReason?, CompletedAtUtc? | `CHECK (EndDate >= StartDate)`, `IntervalCount BETWEEN 1 AND 366`, max 600 installments. |
| 9 | `SponsorshipInstallments` «جدول الاستحقاقات» | Id, SponsorshipId, SeqNo, PeriodStart, PeriodEnd, DueDate, ExpectedAmount, **PaidAmount** `CHECK (PaidAmount BETWEEN 0 AND ExpectedAmount)`, State (Open=1, Suspended=2, Cancelled=3, Waived=4) | Unique (SponsorshipId, SeqNo). Paid/Remaining/Overdue derive from PaidAmount + DueDate. |
| 10 | `SponsorshipAllocations` | Id, TransactionId (the income), InstallmentId, Amount, IsReversed, ReversedByTransactionId? | Written at the income's approval; marked reversed when that income is reversed. |
| 11 | `Reconciliations` «التسويات والجرد» | Id, Number `REC_`, AccountId, Kind (CashCount=1, BankStatement=2), AsOfDate, SystemBalance (ledger Σ as of date, snapshot at submit), CountedBalance? (cash) / StatementBalance? (bank), OutstandingIn, OutstandingOut, Difference, Reason?, Status (Draft=1, PendingApproval=2, Approved=3, Cancelled=4), AdjustmentTransactionId?, PreparedBy, ApprovedBy/At | One open (Draft/Pending) per account (partial unique index). |
| 12 | `CashCountLines` | Id, ReconciliationId, Denomination (numeric(10,2)), Count (int ≥ 0) | Denominations seeded as a setting list: 200, 100, 50, 20, 10, 5, 1, 0.5, 0.25. |
| 13 | `ReconciliationItems` | PK (LedgerEntryId), ReconciliationId | A bank-ledger row marked "cleared" on a statement. The PK means a row can be cleared once, ever (the ledger itself can't be updated). |

**Sequences** in `fin`: `fac`, `inc`, `exp`, `trf`, `adj`, `rev`, `spn`, `rec` (+ the same "not gapless" comment Inventory has). Numbers: `EXP_000001` style.

**13 tables** (`\dt fin.*` = 13). Adjust the count in PROGRESS if F1 finds a reason to differ, and say why.

---

## 2. Flows and rules

```
Income / Expense:  Draft ──Submit──► PendingApproval ──Approve──► Approved ──Reverse──► (Reversal: Pending → Approved)
                     │                   │  └──Reject──► Rejected (final)
                     └──Cancel──► Cancelled ◄──Cancel (creator or FinanceManager)
Transfer:          same states; Approve posts TransferOut on From + TransferIn on To (one DB transaction)
Sponsorship:       Draft ──Activate (schedule generated)──► Active ──Suspend/Resume──► … ──► Completed | Cancelled
                   Record payment ──► Income (PendingApproval) ──Approve──► FIFO allocation to installments
Kitchen purchase:  Inventory receipt Confirm (vendor, kitchen store) ──event──► Draft Expense (Kitchen Fund, «مشتريات المطبخ»)
                   Inventory receipt Cancel ──event──► draft/pending cancelled | approved flagged NeedsReview
Reconciliation:    Draft (count lines / cleared items) ──Submit (snapshot)──► Pending ──Approve──► Approved (+ Adjustment posted) ; period locked
```

| Area | Rule |
|---|---|
| **Editing** | Only a **Draft** can be edited or have its attachment changed (409 `Finance.NotEditable`). Approved can never be edited (FR-49). |
| **Submit** | All required fields present (a system draft needs its account now); account and fund active; category direction and `AppliesTo` match the fund; date ≤ today (400 `Finance.FutureDate`); **Expense/Transfer-out: amount ≤ current balance − Σ other PendingApproval outflows of that account** → else 409 `Finance.InsufficientBalance` (early warning, FR-17). |
| **Approve** | Permission `Transactions.Approve`, fund scope, `SelfApproval` rule, date not in a reconciled period (409 `Finance.PeriodReconciled`), then `MoneyLedgerEngine.PostAsync`: for every account touched, **in account-Id order** (no deadlock between two transfers), `UPDATE fin."FinancialAccounts" SET "Balance" = "Balance" + @delta WHERE "Id" = @id AND "Balance" + @delta >= 0 AND "IsActive"` — 0 rows → 409 `Finance.InsufficientBalance`, nothing written. Ledger rows + status + history in the **same** `SaveChangesAsync` transaction. This is the definitive FR-17 check. |
| **Reject / Cancel** | Reject needs a reason (400). Cancel: Draft or PendingApproval, by the creator or a `Transactions.Approve` holder; system-generated drafts can be cancelled by any `Transactions.Create` holder with a reason. |
| **Reverse** | Approved, not already reversed (409 `Finance.AlreadyReversed`), not itself a Reversal (409 `Finance.CannotReverseReversal`), reason required. Creates a `Reversal` (PendingApproval, date = today by default) mirroring accounts/amount/category/kitchen. Its approval posts the opposite entries (conditional update still applies: reversing an income already spent → 409). On approval the original gets `ReversedByTransactionId`; sponsorship allocations of a reversed income are marked reversed and installments' `PaidAmount` recomputed in the same transaction. |
| **Opening balance** | Creating an account with `OpeningBalance > 0` posts one `Opening` ledger row at `OpeningDate` through the engine (no transaction document; audit + ledger record it). `Accounts.Manage` only. Changing it later → 409 once other rows exist. |
| **Account/fund state** | Deactivating an account with Balance ≠ 0 or open documents → 409 `Finance.AccountNotEmpty`. A system fund can't be deactivated. An inactive account/fund refuses new documents and approvals (409 `Finance.AccountInactive` / `Finance.FundInactive`). |
| **Kitchen dimension** | `KitchenId`/`SeasonId` only on Kitchen-fund documents (400 `Finance.KitchenOnlyOnKitchenFund`); existence checked through `IKitchenDirectory` / `IKitchenSeasonReader` (existence only; inactive allowed — historic seasons). |
| **Sponsorship create** | Sponsor through `ISupplierDirectory`: exists, active, type ≠ Vendor (409 `Sponsorship.SponsorNotDonor`). Beneficiary through `IBeneficiaryDirectory`: exists and active at create and activate (409 `Sponsorship.BeneficiaryInactive`). Draft is editable; Activate generates the schedule (pure `SponsorshipScheduleBuilder` in `Finance.Domain`). |
| **Sponsorship changes** | **Amend** (Active): new amount from an effective date → regenerates the *unpaid, unstarted* installments from that date; paid ones never change. **Suspend** (from a date): open unpaid installments due on/after it → `Suspended` (not expected, not overdue). **Resume**: back to `Open`. **Cancel** (reason): future unpaid → `Cancelled`; refused while a payment is PendingApproval (409 `Sponsorship.HasPendingPayments`). **Complete**: automatic when every non-cancelled installment is paid and `EndDate` has passed (checked on payment approval and on read-time status), or manual (remaining unpaid → `Waived`, reason required). |
| **Sponsorship payment** | `POST /sponsorships/{id}/payments {amount, date, accountId, method, reference, notes}` → Income created **PendingApproval** (creator = recorder). Sponsorship must be Active or Suspended; amount ≤ remaining − pending (409 `Sponsorship.Overpaid`), re-checked at approval. Approval allocates FIFO by `DueDate, SeqNo` over `Open` installments, taking `FOR UPDATE` on them first. |
| **Totals (FR-34)** | Expected (all non-cancelled/waived) · DueToDate (due ≤ today) · Received (Σ PaidAmount) · Pending (Σ pending payments) · Remaining (Expected − Received) · Overdue (D-FIN-17). Same numbers in the detail, the list and the reports — one `SponsorshipTotals` function. |
| **Kitchen event handler** | In `Finance.Infrastructure`. **Idempotent** (inbox + unique `SourceReceiptId`). **Never throws for a business reason** (outbox retries forever — K0): a missing/inactive Kitchen fund or category still records the draft and sets `NeedsReview`. Cancel event: Draft/Pending → Cancelled with history reason «أُلغي إيصال الاستلام»; Approved → `NeedsReview = true`, reason text; already cancelled → no-op. |
| **Reconciliation — cash** | Lines per denomination → `CountedBalance = Σ denomination × count`. Submit snapshots `SystemBalance` = Σ ledger ≤ AsOfDate. `Difference = Counted − System`. |
| **Reconciliation — bank** | The user marks ledger rows of that account dated ≤ AsOfDate as cleared (`ReconciliationItems`); `OutstandingIn/Out` = uncleared rows ≤ AsOfDate (deposits in transit / unpresented payments). `Difference = StatementBalance − (System − OutstandingIn + OutstandingOut)`. A row cleared by another reconciliation → 409 `Reconciliation.ItemAlreadyCleared`. |
| **Reconciliation approve** | `Reconciliation.Approve`, maker-checker. `Difference ≠ 0` needs `Reason` (400 `Reconciliation.ReasonRequired`) and posts an **Adjustment** (Approved, system, category «فروق تسوية», sign from the difference, date = AsOfDate) in the same transaction — a negative adjustment still goes through the conditional update. Then the period lock applies (D-FIN-18). |
| **Audit** | `AuditSaveChangesInterceptor` covers every `IAuditable` change; `TransactionStatusHistory` gives the readable trail; the ledger is insert-only. `GET /transactions/{id}/history` returns both (status history + audit rows for that entity). |

---

## 3. Contracts and module wiring

| Interface / event (public, batch-shaped, `AsNoTracking`) | Owner | Consumer |
|---|---|---|
| `ISupplierDirectory.GetAsync(ids)` (exists) | Suppliers | Finance (sponsor, income source, payee) |
| `IBeneficiaryDirectory.GetAsync(ids)` / `SearchAsync` (exist) | Beneficiaries | Finance (sponsorships, payee, lookup) |
| `IKitchenDirectory.GetAsync(ids)` (exists) **+ `SearchAsync(search, take, activeOnly)`** (new, additive) | Kitchen | Finance (kitchen dimension + lookup) |
| `IKitchenSeasonReader` (exists — add a batch `GetAsync(ids)` if it has none) | Kitchen | Finance (season dimension) |
| `IEmployeeDirectory` (exists) | Hr | Finance (names of creator/approver, fund access) |
| **Events `KitchenPurchaseReceiptConfirmed(EventId, OccurredAtUtc, ReceiptId, ReceiptNumber, ReceiptDate, SupplierId, WarehouseId, KitchenId, PurchaseOrderId?, SeasonId?, ValuedTotal, ValuedLineCount, UnvaluedLineCount)` and `KitchenPurchaseReceiptCancelled(EventId, OccurredAtUtc, ReceiptId, ReceiptNumber, Reason?)`** in `Finance.Contracts.Events` | Finance (declared by the consumer, the Kitchen-events convention) | Published by Inventory's `ConfirmStockReceipt` / confirmed-receipt cancel handlers, in the same `SaveChangesAsync` as the stock write |
| `IFinanceKitchenReader` — **not built in v1**; noted for a future meal-cost seam | Finance | — |

**Project references (Contracts only across modules):** `Finance.Application` → `Suppliers.Contracts`, `Beneficiaries.Contracts`, `Kitchen.Contracts`, `Hr.Contracts`; `Inventory.Application` → `Finance.Contracts` (events only). `Finance.Infrastructure` holds the event handlers (never Application — K0 rule).

**Suppliers lookup gate:** `GET /api/suppliers/lookup` becomes `RequireAnyPermission(Suppliers.View, Kitchen.Store.View, Finance.Transactions.Create, Finance.Sponsorships.View)`. Every Finance donor/vendor picker uses `/lookup` (FIX-3 C8 rule).

**Finance lookups** (`/api/finance/lookups/*`, `Finance.Transactions.View` or `Finance.Sponsorships.View`): `beneficiaries` (via `IBeneficiaryDirectory.SearchAsync`), `kitchens`, `seasons`, `accounts` (in-scope, active), `categories`.

**Event safety:** these two event types are new; once shipped **never rename, move or remove a property** (outbox stores the assembly-qualified name).

### Endpoints (all under `/api/finance`, every route `.RequirePermission(...)` — AMS0001)

| Area | Routes |
|---|---|
| Funds | `GET /funds`, `POST /funds`, `PUT /funds/{id}`, `POST /funds/{id}/status`, `GET/PUT /funds/{id}/access` |
| Accounts | `GET /accounts?fundId&type&activeOnly`, `GET /accounts/{id}`, `POST /accounts`, `PUT /accounts/{id}`, `POST /accounts/{id}/status` |
| Categories | `GET /categories?direction&appliesTo`, `POST`, `PUT /{id}`, `POST /{id}/status` |
| Transactions | `GET /transactions?type&status&fundId&accountId&categoryId&kitchenId&seasonId&from&to&needsReview&page&size`, `GET /transactions/{id}`, `POST /incomes`, `POST /expenses`, `POST /transfers`, `PUT /transactions/{id}`, `POST /transactions/{id}/submit`, `/approve`, `/reject`, `/cancel`, `/reverse`, `PUT/DELETE /transactions/{id}/attachment`, `GET /transactions/{id}/attachment`, `GET /transactions/{id}/history`, `GET /approvals` (my pending queue) |
| Sponsorships | `GET /sponsorships?status&sponsorId&beneficiaryId&overdueOnly`, `GET /sponsorships/{id}` (schedule + totals + payments), `POST`, `PUT /{id}` (Draft), `POST /{id}/activate`, `/amend`, `/suspend`, `/resume`, `/cancel`, `/complete`, `POST /{id}/payments`, `GET /beneficiaries/{beneficiaryId}/sponsorships` (FR-36), `GET /sponsors/{supplierId}/sponsorships` |
| Reconciliation | `GET /reconciliations?accountId&status`, `GET /{id}`, `POST /reconciliations` (kind, account, asOf), `PUT /{id}/cash-count`, `GET /{id}/candidates` (uncleared rows), `PUT /{id}/cleared-items`, `PUT /{id}/statement-balance`, `POST /{id}/submit`, `/approve`, `/cancel` |
| Reports | `GET /reports/fund-statement`, `/account-statement`, `/balances`, `/cash-movement`, `/bank-movement`, `/income-expense`, `/kitchen`, `/sponsorships`, `/sponsorships/overdue`, `/register` — each with `?format=csv` (`Reports.Export`) |
| Dashboard | `GET /dashboard` |

---

## 4. Permissions, scope, roles

**Finance** (`Module "Finance"`; `FinancePermissionSource.ExpectedCount` must equal what it declares — **23**):

| Group | Permissions |
|---|---|
| `Funds` | View, Manage, AssignAccess, **AllFunds** |
| `Accounts` | View, Manage |
| `Categories` | View, Manage |
| `Transactions` | View, Create (create + edit own drafts), Submit, Approve (approve + reject), Cancel, Reverse |
| `Sponsorships` | View, Manage, RecordPayment |
| `Reconciliation` | View, Prepare, Approve |
| `Reports` | View, Export |
| `Dashboard` | View |

Every non-View action is `ImpliedBy` its group's View; `AllFunds` is `IsDangerous`. **Catalog 161 → 184** (the seeder's real count wins; record it).

**Scope (D-FIN-19):** `IFundContext` (scoped per request): `AccessibleFundIds`, `HasAllFunds`. `ApplyFundScope` overloads for every fund-scoped set (`FinancialAccount`, `FinancialTransaction`, `MoneyLedgerEntry`, `Sponsorship`, `Reconciliation`) and `EnsureFundInScopeAsync` → **404**. A transfer is visible if either side's fund is in scope; approving it needs **both**. **AMS0002:** add those type names to `ScopedSetTypeNames` (check no simple-name collisions), add `ApplyFundScope`/`EnsureFundInScopeAsync` to the gate names; the ceiling of 8 handler suppressions applies; positive control required.

**Authorization order:** route claim (403) → fund scope (404) → aggregate state (409).

**Roles (D-FIN-24):**
- **FinanceManager:** every `Finance.*`.
- **Accountant:** all View + `Funds.AllFunds`, `Transactions.Create/Submit/Cancel/Reverse`, `Sponsorships.Manage/RecordPayment`, `Reconciliation.Prepare`, `Reports.Export`, `Dashboard.View`. **Not** `Transactions.Approve`, `Reconciliation.Approve`, `Accounts.Manage`, `Funds.Manage/AssignAccess`, `Categories.Manage`.
- Expected counts: FinanceManager 23, Accountant 17 (recompute from the real list; record).

---

## 5. Reports (FR-41..47)

All: paged where they list rows, fund-scoped, Approved-only (register excepted), filters `from`, `to`, `fundId`, `accountId`, `categoryId`, `type`, `kitchenId`, `seasonId` where meaningful (FR-47). CSV with the B5 injection guard. **Set-based loads, no per-row queries** (the C10 rule) — record the command count for each report.

| Report | Content | Identity to prove |
|---|---|---|
| **Fund statement** (General / Kitchen / any) | Opening balance at `from`, income by category, expenses by category, inter-fund transfers in / out, adjustments ±, reversals, closing at `to`, per account subtotal | opening + income − expense + tin − tout ± adj ± rev = closing = Σ ledger ≤ `to` |
| **Account statement** | Running balance per ledger row with document number, counter-party, category | last running balance = ledger Σ |
| **Balances** (as of date) | Every account grouped by fund and type; fund totals; cash total vs bank total (FR-43/44 balance part) | Σ = Σ ledger ≤ date |
| **Cash movement / Bank movement** | Account statement restricted to Type = Cash / Bank, grouped by account (FR-43/44) | — |
| **Income & expense** | By category × month, by fund, by account; transfers excluded (FR-21) | totals = fund statement's income/expense |
| **Kitchen** (FR-27) | Kitchen Fund: funding received (inter-fund transfers in), expenses by category, by kitchen, by season, auto-drafts pending / needing review, balance | Kitchen totals = Kitchen-fund statement |
| **Sponsorships** (FR-46) | Per sponsorship / sponsor / beneficiary: expected, due, received, remaining, overdue; collection rate | uses `SponsorshipTotals` only |
| **Overdue sponsorships** | Aging buckets 1-30 / 31-60 / 61-90 / 90+ days past due + grace | — |
| **Register** | All transactions, any status, with approver and dates | — |

**Dashboard:** balance per fund (and cash vs bank), pending approvals (count + total), overdue sponsorship installments (count + amount), kitchen drafts awaiting an account, `NeedsReview` count, accounts not reconciled for > 30 days.

---

## 6. Risks

| Risk | Mitigation |
|---|---|
| **Balance race** (two approvals spending the last money) | The conditional `UPDATE … WHERE Balance + delta >= 0` + `CHECK`; F3 proves two concurrent approvals → one 200, one 409, ledger Σ = balance. |
| **Deadlock on transfers** | Accounts updated in Id order; F4 proves A→B and B→A approved concurrently finish (one may 409 on balance, none 40P01 left unmapped). |
| **Cached balance drifts from ledger** | Only the engine writes `Balance`; `scripts/kproof/sql/fin_balance_check.sql` (Σ ledger vs Balance per account → 0 rows) runs at the end of every session and in the suite. |
| **First Finance consumer of an Inventory event** | F6 end-to-end proof: confirm → outbox row → processed → inbox → draft exists; reset `ProcessedUtc` → no second draft. Handler never throws for business reasons. |
| **Inventory behaviour change** | F6 only adds a publish after the existing confirm/cancel writes. Before/after: the same receipt confirm gives identical stock rows and response body; donated receipts publish nothing. |
| **Schedule edge cases** (month ends, leap years, custom intervals) | Pure `SponsorshipScheduleBuilder`; F5 walks a fixed table of cases against hand-calculated dates (31 Jan monthly, 29 Feb yearly, 10-day custom, quarterly crossing a year). |
| **Back-dated expense makes an old "as of" balance negative** | Accepted limitation (current balance is what's enforced); the reconciliation lock stops back-dating into reconciled periods. Recorded in CLAUDE.md. |
| **Existing databases miss the new roles** | `Seed.FinanceRolesV1` marker, proved on a fresh DB **and** the dev DB after restart. |

---

## 7. Sessions

Branch **`finance`** from **master after PR #9 (FIX-6) is merged**. One commit per session, no push, no merge until the owner says. After every session: `dotnet build Ams.Modular.slnx -warnaserror`, `dotnet format --verify-no-changes`, `has-pending-model-changes` clean for every context, `fin_balance_check.sql` → 0 rows, secret grep 0, "no test projects", PROGRESS written before the commit. Every new `Error.Code` in **both** `.resx` files. `pg_dump -Fc` of the dev DB before any migrating session. Fresh-DB proofs on `ams_modular_fin_fresh`.

| Session | Content | Exit (proved by attempting the forbidden thing, output quoted) |
|---|---|---|
| **F0** | Research, no code. Confirm with file:line: outbox/inbox + retry behaviour; `ConfirmStockReceipt` and the confirmed-receipt cancel handler (where to publish, how the kitchen is known: `Warehouse.KitchenId` / PO source kitchen); `ContributionKind` Money rejection point; supplier lookup gate; `IKitchenDirectory` / `IKitchenSeasonReader` shapes; `AuditSaveChangesInterceptor`; `IFileStorage`; permission registry count (161); `KitchenRoleSeeder` pattern; AMS0002 gate lists; kproof `lib.mjs`/`run.mjs`/`seed-users.mjs`. Write the CLAUDE.md "Finance module" header and a F0 disagreements list. | Every plan fact confirmed or corrected in PROGRESS with file:line. Baseline dump taken. |
| **F1** | Four projects, wiring, `SchemaOrder` += `finance`, one migration `InitialFin`: 13 tables, sequences, ledger trigger + REVOKE, CHECKs, partial unique indexes. `FinanceSeeder` (funds, categories, settings: grace days, approver rule, denominations) idempotent. Permissions (23) + `FinanceRoleNames` + `Seed.FinanceRolesV1`. `Api` references. | Fresh + dev migrate clean. `\dt fin.*` = 13. `UPDATE` / `DELETE` on a ledger row → error. `Balance = -1` → CHECK violation. Zero cross-schema FKs (C8 query). Catalog 184; role counts on fresh **and** dev after restart; second boot changes no rows. |
| **F2** | Funds (CRUD, status, access), accounts (CRUD, status, opening balance via `MoneyLedgerEngine`), categories. `IFundContext`, `ApplyFundScope`, `EnsureFundInScopeAsync`, AMS0002 extension. Lookups. | A user with Kitchen-fund access only gets 404 on a General account by id and sees 0 General rows. Removing one `ApplyFundScope` call fails the build (positive control, quoted). System fund deactivate → 409. Opening balance → one ledger row, Balance equal. Change fund of an account with movements → 409. |
| **F3** | Income + expense: create/edit Draft, submit, approve (engine), reject, cancel, attachment, status history, `/approvals`, `/history`. | Expense > balance → 409 at submit and at approve, nothing posted. **Two concurrent approvals draining the last money → one 200, one 409**, Σ ledger = Balance. Approve own → 409. Edit Approved → 409. Future date → 400. Category direction/fund mismatch → 409. Cook / no-permission user → 403. |
| **F4** | Transfers (all four kinds, inter-fund flag, kitchen funding) and reversals (all types). | Transfer excluded from income/expense totals (psql). Same-account → 400. Concurrent A→B / B→A approvals → no unmapped deadlock. Reverse → balances restored exactly; reverse twice → 409; reverse a reversal → 409; reversing a spent income → 409. |
| **F5** | Sponsorships: create/edit/activate (`SponsorshipScheduleBuilder`), amend, suspend, resume, cancel, complete, payments (income PendingApproval), FIFO allocation on approval, reversal un-allocation, `SponsorshipTotals`, beneficiary and sponsor history. | Schedule table cases match by hand. Vendor as sponsor → 409. Inactive beneficiary → 409. Partial payment → first installment PartiallyPaid. Overpay → 409 (record and approve time). Rejected payment leaves installments unpaid. Reversing a payment restores PaidAmount. Cancel with a pending payment → 409. Overdue appears only after grace. Two concurrent payment approvals on the last installment → sums never exceed Expected (CHECK holds). |
| **F6** | Kitchen integration: the two events published by Inventory (vendor + kitchen store/PO only), Finance handlers (idempotent, never throw for business), kitchen/season dimension validation, `IKitchenDirectory.SearchAsync`, supplier lookup gate widened, `ContributionKind` doc comment. | End-to-end event proof + replay (no second draft). Donor receipt → no event. Unvalued receipt → draft 0 «بلا سعر», submit refused until an amount is set. Receipt cancel → draft Cancelled; after approval → `NeedsReview`. Inventory confirm response and stock rows identical before/after. `KitchenId` on a General-fund expense → 400. |
| **F7** | Reconciliation: cash count (denominations), bank (candidates, cleared items, outstanding), submit snapshot, approve with adjustment, cancel, period lock. | Diff 0 → no adjustment. Diff ≠ 0 without reason → 400. Approve posts the adjustment, Balance = counted. Approve own → 409. Clearing a row twice → 409. Approving a transaction dated ≤ the reconciled date → 409; a reversal of it (today) → allowed. Second open reconciliation on the account → 409. |
| **F8** | Reports (§5), dashboard, CSV. | Each §5 identity proved against psql on the dev data. Kitchen report = Kitchen fund statement. CSV injection guard. Command counts recorded (no N+1). Fund scope applied to every report (restricted user sees only its fund). |
| **F9** | Fresh-database bring-up + full kproof suite (existing + `fin*.mjs`) on dev and fresh; `docs/FINANCE-DEPLOY.md`; `FINANCE-TABLES.md` (one card per table, the `KITCHEN-TABLES.md` format) and an ERD; CLAUDE.md "Finance corrections" per session; web-chain notes in PROGRESS; draft PR. | Suite all green on both DBs; counts re-proved (catalog, roles, `\dt fin.*`, balance check). |

**Suite:** `scripts/kproof/proofs/fin1.mjs … fin8.mjs`, registered in `run.mjs`; `seed-users.mjs` gains an Accountant, a FinanceManager and a Kitchen-fund-only accountant. Same DB guard (`AMS_KPROOF_DB` / `AMS_KPROOF_CONFIRM`).

---

## 8. Questions the session must ask, not guess

1. **Before F3:** confirm the maker-checker default (D-FIN-12). Should FinanceManager be allowed to approve their *own* transaction when they are the only finance user?
2. **Before F5:** grace days (default 7) and whether an overpayment should become a credit on the next period instead of 409 (D-FIN-16).
3. **Before F6:** should vendor receipts into the **main** warehouses (not kitchen) also create General-fund draft expenses? Default: no (kitchen only, per FR-26).
4. Anything the plan is silent about. Never invent a business rule.

---

## 9. Out of scope (recorded, not built)

- Angular screens (next plan).
- Double-entry books, chart of accounts, trial balance, fiscal-year closing.
- Multi-currency, overdraft, loans, fixed assets, payroll (HR salaries), budgets.
- Replacing the meal-cost seam `IIngredientValueSource` with paid prices.
- Linking Kitchen season sponsors' `PledgedAmount` to income (possible later: pledge → expected income).
- Bank statement file import (CSV/MT940) and automatic matching.
- Printed receipts / vouchers (PDF) — needs the reporting engine.
- Sponsor portal, reminders / SMS for overdue sponsors.
- Paying beneficiaries automatically from sponsorships (a manual expense with payee = beneficiary and `SponsorshipId` set is supported and shows in the beneficiary's history).

---

## 10. FR traceability

| FR | Where |
|---|---|
| 01–05 | `FinancialAccounts`, D-FIN-9/10, F2 |
| 06–09 | `Funds` (D-FIN-7), fund scope + reports, F1/F2/F8 |
| 10–13 | Income, categories, `SourceSupplierId`/`SourceText`/`SponsorshipId`, F3 |
| 14–17 | Expense, categories, payee, submit + approve balance checks, F3 |
| 18–22 | Transfers (D-FIN-14), F4 |
| 23–27 | Kitchen Fund, inter-fund funding, auto drafts (D-FIN-20), kitchen report, F4/F6/F8 |
| 28–37 | Sponsorships, installments, allocations, totals, statuses, F5 |
| 38–40 | Reconciliations, cash count, cleared items, adjustments, F7 |
| 41–47 | Reports + filters, F8 |
| 48–52 | Status workflow, no edit after approval, reversals, audit + history, permissions + fund scope, F1–F4 |
