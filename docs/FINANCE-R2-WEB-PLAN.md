# Plan: Finance rev. 2 in `association_web`: interest-free loans, simple entries, fixed assets, payroll (one session)

**Repos:**
- Web: `D:\Freelance\Association\repos\association_web`. Angular 22, Arabic-only RTL, design v2 done (D0–D9 + RV-WEB + Brand).
- API: `D:\Freelance\Association\repos\accosiation_api`, branch **`finance-r2-fix1`** (= `finance-r2` + R2-FIX-1).

**Run:** **one Claude Code session**, steps **R2W0 → R2W9**, one commit per step, on branch **`finance-r2-web`**.

**Specification, in order of authority:**
1. this plan;
2. the owner's choices in `docs/finance-r2-variations.html`: **G1-B, G2-B, G3-B, G4-B, G5-B, G6-A, G7-B, G8-B, G9-B**;
3. `docs/finance-v2-prototype.html` (the rev. 2 screens: copy, fields, hints);
4. the API contracts (`Finance.Contracts/Loans|Entries|Assets|Payroll|Reports/*`);
5. the web's `CLAUDE.md` + design v2 rules;
6. the closest existing screen.

---

## 0. Before the session (API prerequisites)

The web session starts only when the API's **R2-FIX-1** is merged into the API target. The prompt is `FINANCE-R2-FIX1-PROMPT.md`. The web needs these from it:

| # | API read / change | Used by |
|---|---|---|
| A-1 | `LoanId`, `LoanNumber`, `BorrowerName`, `SettlesEntryId`, `PayrollPostingId` on transaction list/detail rows | The «قرض» / «تسوية» / «رواتب» badges in the register and approvals, and the links back (G9-B general list) |
| A-2 | `GET /api/finance/loans/pending` (+ `/count`) | The «تنتظر اعتمادك» tab and the `lnAppr` badge (G9-B) |
| A-3 | `GET /api/finance/loans/collections` | The «التحصيلات» tab (the sheet's register) |
| A-4 | `GET /api/finance/assets/purchase-candidates` | The asset wizard's "from a purchase" source |
| A-5 | `GET /api/finance/payroll/{id}/accounts` | Payroll step 2 (one account per fund) |
| I-1 | `POST /api/finance/loans/opening` | The «قرض قائم» flow (existing loans at go-live) |
| I-5 | `CoverageLineItem.PaidBefore` | The coverage sentence in the collection dialog |

**Rule:** if R2W0 finds one of these missing, the screen that needs it is built **without** that part, and the gap is recorded under «Deferred». It is never faked.

---

## 1. The choices, as IA

All rev. 2 screens live in the Finance group of `core/nav/ia.ts`, as **3 new pages** plus **tabs on 1 existing page** and **2 new detail routes**. This is the D1 rule: a new screen is a tab on a page, never a new top-level route.

| IA page (nav id) | Path | Tabs (guard `anyOf`) | Header actions | Choice |
|---|---|---|---|---|
| **القرض الحسن** (`floan`, icon `heart` → a new `hand-coins` icon) | `/finance/loans` | `dashboard` «اللوحة» (Loans.View) · `loans` «المستفيدون والقروض» (Loans.View) · `collections` «التحصيلات» (Loans.View) · `pending` «تنتظر اعتمادك» (Loans.Approve \| Transactions.Approve \| Entries.Approve; badge `lnAppr`) · `setup` «أنواع التمويل والإعدادات» (Loans.View) | «+ تحصيل قسط» (Loans.Collect) → G4 dialog with a borrower picker · «+ قرض جديد» (Loans.Manage) → G3 wizard · «قرض قائم» (Loans.Setup) → the wizard in opening mode (I-1) | G1-B, G2-B, G9-B |
| **الحركات والاعتمادات** (`ftx`, existing) | `/finance/transactions` | existing `register`, `approvals` + **`entries` «التسويات»** (Entries.View) + **`open` «المستحقات المفتوحة»** (Entries.View) | + «تسوية جديدة» (Entries.Create) → the G6 form | G6-A |
| **الأصول الثابتة** (`fasset`, icon `box`) | `/finance/assets` | `assets` «الأصول» (Assets.View) · `register` «السجل» (Assets.View) · `depreciation` «نقص القيمة الشهري» (Assets.View; actions need Assets.Depreciate) | «+ أصل» (Assets.Manage) | G7-B |
| **الرواتب** (`fpay`, icon `users`) | `/finance/payroll` | `months` «الشهور» (Payroll.View) | «مسير جديد» (Payroll.Post) | G8-B |
| **Detail:** `finance/loans/:id` | `/finance/loans/:id` | the loan page (G5-B), from the generic `detail()` over `LoanDrawer` | — | G5-B |
| **Detail:** `finance/payroll/:id` | `/finance/payroll/:id` | the month page (G8-B), from `detail()` over `PayrollDrawer` | — | G8-B |
| **Settings hub** (existing) | `/settings?s=` | + `asset-categories` «فئات الأصول» (Assets.View, group الحسابات) | — | — |
| **Reports hub** (existing) | `/reports?m=finance` | + «ما نملكه وما علينا» (Reports.View) · + «صندوق القرض الحسن» (Loans.View) in `FINANCE_REPORTS` | — | — |

**Scope:**
- The loan tabs have `scope: null`. Loans are always the loan fund, and the API scopes them by FundAccess. A caller with Loans.View but no access to the loan fund gets the API's 404 / empty set, and the page shows «ليس لديك وصول إلى صندوق القرض الحسن — اطلب من المدير المالي إضافتك».
- Entries, assets and payroll lists pass the header fund (`scope: 'fund'`), R3.

---

## 2. Screen specifications

### 2.1 Loans page `floan`

**`dashboard` «اللوحة» (G2-B)**, `GET /api/finance/loans/dashboard?centerId&villageId`.
- **Filter bar:** center → village (villages of the chosen center), «الكل» in each. The filters apply to every block on the page, and the choice is kept in the URL (`center`, `village`).
- **Overall KPIs (6):** borrowers, funding, net due, collected, remaining, collection rate. Then **the month's KPIs (6):** required, amount, collected this month, achievement, late, needing review. Use `ui/stat-card`.
- **Worklist «المطلوب منهم هذا الشهر»** (`requiredThisMonth`, all rows, paged on the client at 20). Columns: borrower (link to the loan page), national ID (`dir=ltr`), village, product, required, of which late, amount, paid this month, first unpaid. Row actions:
  - **اتصال** (`tel:`) and **واتساب** (`https://wa.me/2<phone>`) as plain links. A missing phone shows «لا يوجد رقم» with a link to edit the borrower.
  - **تحصيل** → the G4 dialog, prefilled.
  - **نتيجة التواصل** → a small menu of the outcomes → `POST /loans/{id}/contacts`. The row then shows «آخر تواصل: …».
- **Analytics tabs** (`ui/tabs`):
  - «حسب المركز», «حسب القرية», «حسب المشروع» (`LoanGroupRow` tables);
  - «آخر 12 شهر» (a column chart: the `ui/meter` / CSS bars pattern, no chart library);
  - «الحالات» (status counts with bars);
  - «الأكثر تأخرًا» (top 10);
  - «صندوق القرض» (`GET /loans/fund-summary`, the cash identity + grants, write-offs and donors).

**`loans` «المستفيدون والقروض»**, `GET /api/finance/loans?…&page&pageSize` (server paging, `ServerPaging`).
- **Filters:** center, village, project, product, sheet status, lifecycle, search (name / national ID / phone / number).
- **Columns:** the sheet's (prototype `lnlist`), with a column chooser defaulting to 10 visible.
- **CSV** with `Reports.Export` (`?format=csv`, a blob download).
- A row opens the **loan page**; `?open=` keeps the drawer.

**`collections` «التحصيلات»** (A-3), the sheet's register.
- **Filters:** date range (default this month), status, «تحتاج مراجعة», center/village, search.
- The check column shows «✔ سليم» or «⚠ المبلغ يختلف عن القسط».
- Each row links to its transaction (the existing transaction drawer) and its loan.

**`pending` «تنتظر اعتمادك» (G9-B)** (A-2). Four sections, each shown only when the API returns it:
- **صرف قروض:** approve / reject {reason}, through the existing `/transactions/{id}/approve|reject`.
- **تحصيلات:** approve / reject, with the coverage sentence and the «⚠ مبلغ مختلف» chip. The «تحتاج مراجعة» subsection has «تمت المراجعة» (`POST /loans/collections/{id}/review`).
- **قروض متزامنة:** approve (`POST /loans/{id}/approve`), showing the borrower's other live loans.
- **إعفاءات:** approve / reject (`/entries/{id}/approve|reject`), with «الرصيد تغيّر — يجب إعادة الطلب» when `stale`.

A row with `canApprove: false` shows «أنشأته أنت — يعتمده شخص آخر» and no button. After an action: refresh the section, and invalidate the badges `lnAppr`, `fAppr` and `fRev`.

**`setup` «أنواع التمويل والإعدادات»**:
- **أنواع التمويل:** list with borrowers / collected / remaining, active state and «🔒 مستخدم».
  - Create/edit is a drawer with the live computed fields (net, installment, last installment, done on the client with the **same rounding** as the API, `Math.round` half away from zero, and the server values win after save).
  - **«نسخ كنوع جديد»** on a locked type (prefill + a new name).
  - Status toggle.
  - `Loan.ProductLocked` → «النوع مستخدم في قروض — انسخه نوعًا جديدًا».
- **المراكز والقرى:** a two-level list (center → villages), create/edit/status, Loans.Setup.
- **المشروعات:** a list, Loans.Setup.
- **الإعدادات:** «عدد الأيام من التسجيل حتى التنفيذ», «أيام السماح» (`PUT /loans/settings`), each with the hint from the prototype.

**Loan page `/finance/loans/:id` (G5-B)**, `GET /loans/{id}` (`LoanDetail`).
- **Header:**
  - the borrower's name + status pill + number + «قرض متزامن» chip when `isConcurrent`;
  - if the borrower has other loans, chips linking to them (`GET /borrowers/{borrowerId}`).
- **KPI strip:** remaining, late, first unpaid, payment ratio (meter).
- **Actions** (by permission and lifecycle):
  - «تحصيل» (Active; Collect);
  - «طلب صرف» (Draft; Manage → account + date);
  - «إلغاء» (Draft / AwaitingApproval / PayoutPending; reason);
  - «اعتماد القرض المتزامن» (AwaitingApproval; Loans.Approve);
  - «طلب إعفاء» (Active; Loans.WriteOff → reason + optional attachment);
  - «تعديل» (Draft / AwaitingApproval);
  - «طباعة الكشف».
- **Tabs:**
  - «ملخص»: terms, dates, guarantor, the three figure rows of the sheet;
  - «الأقساط»: the full schedule with the state pills Paid / Partial / Late / Due / Upcoming;
  - «المدفوعات»: in collection order, with the check, review flag, document link and reversed mark;
  - «التواصل»: the contact log + «إضافة»;
  - «الإجراءات»: the payout document, the write-off entry and the cancel reason, each linked.
- **Print:** «طباعة الكشف» renders the sheet layout (G5-A) through `ams-print-page` (A4, the letterhead with the logo): header, terms, figures, ratio bar, payments, schedule.
- A 404 shows «غير موجود أو خارج صناديقك» (R3, `missingText`).

### 2.2 Register-loan wizard (G3-B)

The wizard is a full-width drawer with `ui/stepper`, opened by `?new=1` on `floan` (tab `loans`).

1. **المستفيد.**
   - A national ID field (14 digits, validated live) + a lookup through `GET /borrowers?search=<nid>`.
   - **Found:** the borrower card (name, village, phone, live loans). If one is Active or PayoutPending → the warning «قرض متزامن — يحتاج موافقة المدير».
   - **Not found:** the new-borrower fields (name, phone, center → village, notes).
2. **التمويل.**
   - Product (active only), with the copied terms shown read-only and the live computed figures.
   - Project, registration date, execution date override (hint: «فارغ = التسجيل + N يوم»), guarantor (name, national ID, phone; optional, collapsed).
3. **مراجعة وحفظ.**
   - The plain sentence: «سيُصرف 12,000 لـ … من صندوق القرض الحسن يوم … ويسدد 12 قسطًا × 900 …، والخصم 1,200 منحة».
   - **«حفظ»** → `POST /loans`. Then an optional **«طلب الصرف الآن»** (account from `/loans/lookups/accounts` + date), creating the payout draft; it is skipped for a concurrent loan, which shows «بانتظار موافقة المدير».

**Opening mode (I-1)** — the same three steps, plus «المحصَّل حتى الآن» and «حتى تاريخ» in step 2.
- It calls `POST /loans/opening`. It has no payout step.
- The sentence reads «قرض قائم: يُسجَّل بدون أي حركة نقدية».

**Codes with a way out:**
- `Loan.NationalIdTaken` → switch to "found" with `extensions.borrowerId`;
- `Loan.VillageNotInCenter`;
- `Loan.ProductInactive`;
- `Loan.FundMissing`;
- `Loan.AccountNotInLoanFund`;
- `Finance.InsufficientBalance` (on the payout: show the account balance).

### 2.3 Quick collection dialog (G4-B)

One standalone component **`CollectDialog`** (`features/finance/loans/collect-dialog`). It is opened from:
- the dashboard worklist and the loans list rows;
- the loan page;
- the page action «+ تحصيل قسط» — that path adds a **borrower picker** (search by national ID, name or phone, showing the village beside each name, as the sheet rule requires).

**Fields:**
- **Amount:** prefilled with the row's `amountThisMonth`, or the next installment.
- **Date:** today, ≤ today.
- **Account:** the loan-fund accounts from the lookup; the last one used is remembered per user in `localStorage`, wrapped in try/catch.
- **Payment method:** optional.
- **Notes.**

**Live preview:** `GET /loans/{id}/collections/preview?amount&date`, debounced 300 ms. It shows:
- the scheduled installment and the installment number;
- the coverage sentence;
- the remaining after;
- the check: «✔ سليم» (ok tone) or «⚠ المبلغ يختلف عن القسط — يُحفظ ويظهر في «تحتاج مراجعة»» (warn tone).
- A blocking code (`Loan.Overpaid` with the remaining from `detail`, `Loan.NotActive`, `Loan.NotPaidOut`, `Finance.FutureDate`, `Finance.PeriodReconciled`) disables «حفظ» and shows the Arabic `detail`.

**Save:** `POST /loans/{id}/collections`. The toast reads «سُجّل INC_… — ينتظر الاعتماد»; a `needsReview` save adds «سيظهر في «تحتاج مراجعة»». Then refresh the opener, and invalidate `lnAppr` and `fAppr`.

### 2.4 Simple entries (G6-A) — tabs on `ftx`

**`entries` «التسويات».**
- **List:** template, number, date, amount, fund, status, the effect sentence; filters template / status / from-to.
- **«تنتظر الاعتماد»** strip (Entries.Approve), with approve / reject.
- **«تسوية جديدة»** (G6-A): first the yellow question «هل دخلت أو خرجت فلوس من خزينة أو بنك؟». «نعم» links to «تسجيل حركة»; «لا» shows the template cards **E1–E4** (with Entries.Create) and **E6** (with Entries.Free). E5 is started only from the loan page or an owed-to-us row.
- **Each card:** its example line, its 3–4 fields, and an `ⓘ` hint under **every** field (copy from the prototype `adj` screen / SR-6.6).
- **The effect sentence** from `POST /entries/preview`, debounced. The sentence is the server's, shown as-is.
- **Attachment:** required at submit for E4 and E6 (`AttachmentRules` errors).
- **«حفظ كمسودة» / «إرسال للاعتماد».**
- **Draft:** edit and attachment. **Approved:** «عكس» (reason).
- **The «كيف أستخدمها؟» panel:** the 5 steps from the prototype.
- **Codes:**
  - `Entry.OpeningClosed` («أرصدة البداية مقفلة — اطلب من المدير المالي تحديد التاريخ في إعدادات الحسابات»);
  - `Entry.InvalidPlaces`;
  - `Entry.SelfApproval`;
  - `Finance.PeriodReconciled`;
  - `Entry.HasSettlements` («سُدد جزء منها — اعكس السداد أولًا»);
  - `Entry.RetypeExceedsOriginal`;
  - `Finance.SystemCategory`;
  - `Finance.CategoryReserved`.

**`open` «المستحقات المفتوحة».** Two cards: «مستحقات علينا» and «مستحقات لنا» (`GET /entries/open?side`), with the party, what is open, date and source (an E1 or a payroll posting).
- **«سداد الآن»** opens the register's expense drawer with `?new=1&kind=Expense&settles=<entryId>`.
- **«تحصيل الآن»** opens the income drawer with `&settles=`.
- **In both drawers:** the `settles` mode prefills the party and amount, hides the category (the API forces it), shows «يسدد: STL_… (المتبقي X)», and sends `settlesEntryId`.
- **Codes:** `Entry.OverSettled`, `Entry.SettlementInvalid`.
- **«إعفاء»** on an owed-to-us row (Entries.Free) → E5.

### 2.5 Fixed assets (G7-B) — page `fasset`

**`assets` «الأصول».**
- **Category tabs** (from `/assets/categories`).
- **Cards:** name, number, custodian, location, a meter of book value / cost, and the monthly amount.
- **A card opens `AssetDrawer`:** details, history (`/assets/{id}/history`), «نقل عهدة» (custodian from the finance employee lookup, R3; location), «استبعاد» (Assets.Dispose: date, type, sale document, reason → shows the gain/loss), «استعادة» and «حذف» (only an Active asset with no depreciation, R5).
- **Filters:** fund (header), status, custodian.

**`register` «السجل».** The table: number, name, category, fund, acquired, source, cost, monthly, accumulated, book value. CSV with Reports.Export.

**`depreciation` «نقص القيمة الشهري».**
- The months already run (from the register's latest rows).
- **«تشغيل شهر»** (Assets.Depreciate): completed months only. The current month is disabled, with the hint «الشهر الحالي لم يكتمل». The result lists amount per asset.
- **«إلغاء آخر تشغيل»:** confirm dialog.
- The hint «يحسبه النظام وحده؛ عند إقفال الشهر لاحقًا سيعمل تلقائيًا».
- **Codes:** `Asset.MonthNotClosed`, `Asset.NotLatestRun`.

**«+ أصل» wizard** (2 steps):
1. **The source:**
   - **«من مشتريات معتمدة»:** A-4 candidates; the cost, date and fund come from the purchase;
   - **«تبرع عيني»:** donor via `SupplierLookupPicker`;
   - **«رصيد افتتاحي»:** + opening depreciation.
2. **Details:** name, category (default life), life, cost, custodian, location. The live «نقص القيمة الشهري» and «تنتهي قيمته بعد N شهر» are shown with the hint.

**Codes:** `Asset.BelowMinValue` (show the minimum), `Asset.PurchaseAlreadyLinked`, `Asset.NotAssetPurchase`, `Asset.HasDepreciation`.

**Also:** the existing transaction drawer, on an **approved** expense of an asset-purchase category with Assets.Manage, gets the link «سجّل الأصل» → `/finance/assets?new=1&purchase=<id>`.

### 2.6 Payroll (G8-B) — page `fpay` + month page

**`months` «الشهور».** A year switcher + 12 month cards (`GET /payroll?year`): مُرحّل (net, link) / مسودة / «لا رواتب» / معكوس / empty «+ إنشاء المسير».

**Month page `/finance/payroll/:id`** (`detail()` over `PayrollDrawer`, `ui/stepper`):
1. **المسير.**
   - The department table (the headcount is read-only, from HR via the posting): gross, insurance, tax, other, employer share, fund, and the live net per row + totals.
   - **«حفظ»** → `PUT /lines`.
   - **«لا رواتب هذا الشهر»** → `no-payroll` (confirm).
2. **حساب لكل صندوق** (A-5). For each fund with net pay: one account picker (that fund's accounts, with balance − pending). The hint «حساب واحد لكل صندوق» (A1).
3. **مراجعة وترحيل.**
   - The sentence per fund: «مصروف صافي رواتب {month} — {fund}: X من {account}».
   - The owed lines: «تأمينات 1,050 · ضرائب 210 → المستحقات المفتوحة».
   - **«ترحيل»** → `POST /post`. The result shows the documents (links to the register) and the owed entries (link to «المستحقات المفتوحة»).

**Posted months:** read-only, with «عكس» (reason), refused by `Payroll.HasApprovedPayments` with «اعكس مصروف الصافي المعتمد أولًا».

**Codes:**
- `Payroll.AccountFundMismatch` → highlight the funds listed in `extensions.funds`;
- `Finance.PeriodReconciled` / `Finance.InsufficientBalance` with `extensions.fundNameAr` → name the fund in the message;
- `Payroll.MonthAlreadyPosted`;
- `Payroll.NothingToPost`.

The page never shows an employee name (SR-8.5).

### 2.7 Shared changes

| Area | Change |
|---|---|
| `core/permissions/permissions.ts` | **+16:** Loans × 6, Entries × 4, Assets × 4, Payroll × 2 (names verbatim from `FinancePermissions.cs`). The catalog **200**. `/permissions` and the role editor show them. |
| `util/enum-labels.ts` + `ui/status-flow` `STATUS_MAP` | Every new enum value. **The wording must match** `FinanceEnumLabels.cs`, copied, never re-written: <br>• loan status / display status; <br>• installment state; <br>• collection check; <br>• contact reason / outcome; <br>• entry template / place / status; <br>• asset source / status / disposal type; <br>• payroll status; <br>• category kind; fund kind `Loan`; applies-to `Loan`. |
| `data/finance/` | New clients: `loans-api`, `borrowers-api`, `loan-setup-api`, `entries-api`, `assets-api`, `payroll-api`, `position-api`. Models are copied verbatim from the contracts, each with its source path in the doc comment (the house rule). |
| `ReferenceStore` | Borrower, center, village, project, product and asset-category names from the loan lookups' `?ids=` (chunked ≤ 150). |
| `NavBadgeService` | `lnAppr` (A-2 `/count`, only with one of its three permissions); `fAppr` unchanged. |
| Home attention list | + «تحتاج اعتمادك — القرض الحسن» (lnAppr), and the late borrowers count from the dashboard month KPI (only with Loans.View). |
| Register / approvals | The A-1 badges «قرض» / «تسوية» / «رواتب». The approvals row of a loan collection shows the borrower and links to the loan page. |
| e2e users | `kproof.loansofficer` (it exists in the API's `users.json`) in the web proof users; the d9 sweep goes to **10 roles**. |
| Docs | Copy `finance-r2-variations.html`, `finance-v2-prototype.html` and this plan into `association_web/design/` and `docs/`. |

---

## 3. Steps (one session, one commit per step)

**Every step ends with the house gates:**
- `ng lint`;
- `ng test --watch=false`;
- `ng build --configuration production` (offline, `googleapis` 0);
- `scripts/hex-gate.sh` 0 and the secret gate 0;
- the step's e2e proof as the named roles through the real `/login`, with **0 failures, 0 403, 0 GUIDs**;
- PROGRESS `## R2W<n>` written before the commit;
- commit `R2W<n>: …` + push `finance-r2-web`.

| Step | Content | Proof (`e2e/cloud/r2w<n>.mjs`) |
|---|---|---|
| **R2W0** | **Baseline.** <br>• Web on `master`, tree clean; branch `finance-r2-web`. <br>• API target = `finance-r2-fix1` (or wherever R2-FIX-1 is merged) on :5280. Confirm A-1…A-5, I-1 and I-5 with **one live GET each**, recording the shapes. <br>• Contract inventory: extend `scripts/contract-inventory.mjs` → `docs/WEB-CHAIN-CONTRACTS.md` gains every rev. 2 route (expect ≈ 75) marked to-build / step. <br>• Permissions +16 (200). <br>• The IA entries of §1 with **placeholder tabs**, so the nav never dead-ends. <br>• Enum labels. <br>• `kproof.loansofficer` in the e2e users. | FinanceManager, Accountant, LoansOfficer, KitchenAccountant: nav = §1 for their permissions (LoansOfficer sees only «القرض الحسن» + Home); 0 403 on start; `/permissions` lists 200. |
| **R2W1** | **Data layer.** <br>• The 7 clients + models. <br>• `ReferenceStore` resolvers. <br>• `lnAppr` badge. <br>• Unit tests for: the product-terms math (12,000 / 10 % / 12 → 10,800 / 900 / 900; 10,000 / 0 / 12 → 833.33 / **833.37**), the wa.me phone normaliser, the national-ID validator. | `ng test` new specs green; one GET per client against dev, with shapes matching the models (a script prints any extra or missing key). |
| **R2W2** | **Loans setup + loans list + loan page (G5-B) + print.** | FinanceManager: a type 12,000 / 10 % / 12 shows 10,800 / 900 / 900 before save; edit a used type → the Arabic «انسخه» message → copy → a new type. Center → village dependency. Loan list filters + search by national ID; CSV downloads with Arabic headers. A loan page of a fin11 loan: the figures **equal the API's** (and the §3.2 row on 2026-10-04/05), all 5 tabs, print preview A4 with the logo. LoansOfficer without FundAccess → the access message; with access → 200. |
| **R2W3** | **Register wizard (G3-B), opening mode (I-1), payout request, cancel, concurrent approval.** | LoansOfficer registers a new borrower + loan → requests the payout → FinanceManager approves in the register → 12 installments on the page. A second loan for the same borrower → «قرض متزامن» → LoansOfficer can't approve (no button; the API would 403) → FinanceManager approves → payout. Duplicate national ID → the wizard switches to the existing borrower. Opening loan with 3,600 collected → Active, Q = 4, and the account balance is unchanged (API read before/after). |
| **R2W4** | **Collect dialog (G4-B) everywhere + the collections tab (A-3).** | LoansOfficer, from the dashboard worklist: 900 → ✔ سليم → saved → pending. 1,200 → the warn chip + «يغطي القسط 5 كاملًا و 300 من القسط 6» → saved with needsReview. 99,999 → «حفظ» disabled with the remaining in the message. A future date → disabled. The page action with the borrower picker (search by phone). The collections tab shows both rows with the right check, and filter needsReview works. |
| **R2W5** | **Dashboard (G2-B) + «تنتظر اعتمادك» (G9-B) + badges + Home.** | The dashboard KPIs = the API read; the center filter إبشواي (fin11 tag) → 4 borrowers / 16,200; the village list follows the center. `tel:` / `wa.me` hrefs correct; «نتيجة التواصل» → «آخر تواصل» on the row and in the loan's tab. FinanceManager «تنتظر اعتمادك»: approves R2W4's collections and the payout; «تمت المراجعة» clears the warned one; own items show «أنشأته أنت» with RequireDifferentApprover on (set and restore). The `lnAppr` badge goes down after each action. Write-off: LoansOfficer can't request (no button) → FinanceManager requests → Admin approves (A3: never the requester) → status «معفى». |
| **R2W6** | **Entries (G6-A) + open amounts + settlement drawers.** | Accountant: «نعم تحركت فلوس» → «تسجيل حركة». E1 3,250 (every field has its ⓘ hint; the sentence = the API's) → submit → FinanceManager approves in the strip → open 3,250 → «سداد الآن» → the expense drawer in settles mode (no category field, party prefilled) → 2,000 approved → open 1,250 → «سداد الآن» 1,500 → the OverSettled message. E4 → OpeningClosed message. E6 not offered to the Accountant. Reverse E1 with a settlement → the HasSettlements message. |
| **R2W7** | **Assets (G7-B) + categories in Settings + «سجّل الأصل» link.** | Accountant: an approved asset-purchase expense → «سجّل الأصل» → the wizard prefilled → saved. In-kind 4,000 → BelowMinValue message with the minimum. Cards per category with meters; the drawer «نقل عهدة» → history shows it. FinanceManager: run 2026-09 → amounts listed; the current month disabled; «إلغاء آخر تشغيل». Dispose «مُباع» with a sale document → gain/loss shown; delete refused for an asset with depreciation. |
| **R2W8** | **Payroll (G8-B) + position report + loan fund report in the Reports hub.** | FinanceManager: a new sheet for an unused year/month (tagged): the departments + headcount, the prototype amounts → net 8,740 live → step 2 two funds, an account each → step 3 the sentences → «ترحيل» → two pending expenses (links) + open 1,050 / 210. A second post refused. Reverse after approving one expense → the message → reverse that expense → payroll reverse OK. «ما نملكه وما علينا» parts = the API's; «صندوق القرض» = the fund-summary identity. |
| **R2W9** | **Close-out.** <br>• The **d9 sweep extended** to the new pages × tabs × **10 roles** (axe serious 0, 390/768/1440 no horizontal scroll, Latin 0, 403 0, GUID 0). <br>• Re-run **every** old proof (d0–d9, w0–w12, fu1, rv, brand) with 0 failures. <br>• README «Modules and navigation» + CLAUDE.md (the rev. 2 pages, the R3 loan-fund message, the both-repos label rule for the new enums). <br>• `docs/WEB-CHAIN-CONTRACTS.md`: every rev. 2 route "used" or "not for the web" (with reason). <br>• PROGRESS honest status. <br>• Draft PR into `master`, naming the API commit it was built on. | The sweep table per role; the old-proof table; screenshots `e2e/cloud/out/r2w-*-1440.png` next to the chosen variants. |

---

## 4. Rules specific to this session

1. **The sheet's numbers come from the API.** The client never recomputes loan figures. The only client math is the live preview of product terms (same rounding) and the payroll row net. The server value always wins after a save.
2. **One collection component.** Every «تحصيل» button opens `CollectDialog`; there is no second form.
3. **Pages reuse drawers.** The loan page = `detail()` over `LoanDrawer`; the payroll month = `detail()` over `PayrollDrawer` (the design v2 rule).
4. **Phones:** `tel:` uses the number as stored. WhatsApp uses `https://wa.me/2` + the digits with a leading 0 dropped (Egyptian numbers). This is unit-tested. Nothing is sent by the system (C-3).
5. **No new top-level route** outside `ia.ts` + `app.pages.ts`. Old URLs: none exist for these screens, so `legacy-routes.ts` is unchanged.
6. **Every Arabic label of a new enum** is copied from `FinanceEnumLabels.cs`. A difference found is fixed in the web, and the API wording wins.
7. **Proof data:** create tagged KPROOF data through the API in node (UTF-8). Reuse the fin10–fin14 fixtures where they fit. **BR-007: never delete.** Payroll proofs use their own far-future year.
8. **The only stop:** Postgres or the API won't start after 3 retries. Otherwise take the most conservative option and record it under «Decisions taken».

---

## 5. Counts to confirm at R2W9

| Item | Value |
|---|---|
| Permission catalog | 200; FinanceManager 39, Accountant 25, LoansOfficer 3 |
| New nav items | 3 (القرض الحسن, الأصول الثابتة, الرواتب) |
| New tabs | 5 (loans) + 2 (ftx) + 3 (assets) + 1 (payroll) + 1 (Settings) = 12, plus 2 Reports entries |
| New detail routes | 2 |
| Roles in the sweep | 10 |
| Rev. 2 API routes used | all, except those listed "not for the web" in the inventory, with a reason |
