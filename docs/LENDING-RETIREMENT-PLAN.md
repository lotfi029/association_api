# Plan: Borrowing & Product Retirement «الإعارة والتكهين»

> **Goal:** lend special items (wheelchairs, crutches, medical beds, walkers…) donated by sponsors to beneficiaries for a stated reason and period, track every unit from receipt → loan → return → retirement, and retire damaged/obsolete/unusable products through an approval.
>
> **Modules:** Inventory (owner, schema `inv`) · Beneficiaries (target, need status, **full lending view and history on every beneficiary page**) · Suppliers/Sponsors (donor of each unit).
>
> **ERD:** `LENDING-RETIREMENT-ERD.md`.
>
> **Prompt for Claude Code:** `LENDING-RETIREMENT-PROMPT.md`.

---

## 1. Owner decisions (2026-11-06)

| # | Decision | Choice |
|---|---|---|
| D1 | Tracking | **Per unit.** Every lendable item is an individual unit with its own tag, condition, status and history. |
| D2 | Borrower | **Household + optional member + optional need line** (`BeneficiaryTarget`, same as BEN integration). |
| D3 | Approvals | **Retirement only.** Storekeeper records lending, extension and return directly. Retirement needs approval; the requester can't approve their own request. |
| D4 | Guarantee | **Signed pledge only** «إقرار استلام عهدة»: printed, signed, uploaded as an attachment. No money deposit. |
| D4b | Period | A lending is either **Fixed** «لمدة محددة» (has an expected return date) or **Open** «مفتوحة حتى الإرجاع» (no end date). The **actual end date** is recorded when the beneficiary returns the item: per unit on its return, and on the lending when the last unit comes back. |

## 2. Defaults (used unless the owner overrides)

| # | Default |
|---|---|
| D5 | A product is lendable by a flag `Product.IsLendable`. Lendable products are always unit-tracked; they **can't be distributed** (given away) — only lent. |
| D6 | Units stay in the stock ledger: on-hand stock of a lendable product = units physically in the warehouse. Handover = `LendingOut` transaction (−1), return to stock = `LendingReturn` (+1), retirement of an in-warehouse unit = `Retirement` (−1). Stock reports stay true without a second engine. |
| D7 | Invariant (checked in Z): for every `(product, warehouse, batch)` of a lendable product, `inv.stock.quantity = count(units in that warehouse/batch with status Available, UnderMaintenance or PendingRetirement)`. |
| D8 | Lending period (D4b): `PeriodType` Fixed/Open. Fixed → `ExpectedReturnDate` required, prefilled from `Lending.DefaultPeriodDays` = 90 (product override); Open → `ExpectedReturnDate` null. «قرب الموعد» window `Lending.DueSoonDays` = 7. **Overdue applies to Fixed only** and is computed (`Fixed && open && ExpectedReturnDate < today`), never stored. Open loans have no overdue; instead a follow-up list «مفتوحة منذ مدة طويلة» shows open loans older than `Lending.OpenFollowUpDays` = 180 so staff check the item is still needed. |
| D9 | Period changes, no approval (D3), kept as history (old type/date → new type/date, reason, user): **extend** a Fixed date, **convert Fixed → Open**, or **set an end date on an Open loan** (Open → Fixed, date ≥ today). |
| D10 | No notification service (standing rule): overdue loans appear on the lending dashboard and the beneficiary profile with the household phone so staff call them. |
| D11 | Lending only from **main** warehouses (not kitchen stores), under the caller's warehouse write scope. |
| D12 | v1 blocks lendable products in: distributions, transfers, supplier returns and stock counts (clear 400 errors). Moving a unit between warehouses = open item O1. |
| D13 | Retirement covers **both** lendable units (by unit) and ordinary products (by product + batch + quantity) — one request document, approval decrements stock. |
| D14 | A loss is reported on the return: the unit's line is closed as `Lost` and a retirement request (reason «مفقود») is created automatically, pending approval. |
| D15 | Health (BEN D6): a need line under a sensitive root is pickable only with `Members.Health`. Lending reasons are free text but the household's need-line category is never copied into events. |

## 3. Lifecycle

```
            receipt confirm / register existing stock
                          │
                          ▼
   ┌──────────────► Available ◄──────────────┐
   │                 │      │                 │
   │       handover  │      │ send to maint.  │ back from maint.
   │                 ▼      ▼                 │
   │              OnLoan   UnderMaintenance ──┘
   │      return ok  │  │ return damaged / lost
   └─────────────────┘  ▼
               PendingRetirement ──reject──► previous status (Available / UnderMaintenance)
                        │ approve
                        ▼
                     Retired  (terminal)
```

Lending document: `Draft → Active (handed over) → PartiallyReturned → Returned` · `Draft → Cancelled`. A lending is `Returned` when every line is closed (returned, lost or retired).

Retirement request: `Pending → Approved | Rejected` · `Pending → Cancelled` (by requester).

## 4. Data model (schema `inv`, all `xmin` concurrency, `Guid.CreateVersion7()`)

### 4.1 Changes to existing tables
| Table | Change |
|---|---|
| `products` | `is_lendable bool not null default false`, `default_loan_days int null` (overrides the setting). Turning the flag **on** requires zero stock or registered units = stock; turning it **off** requires zero units not Retired. |
| `stock_receipt_items` | `serial_numbers text[] null` (optional, one per unit; length must equal quantity if given). |
| `stock_transactions` | new transaction types `LendingOut`, `LendingReturn`, `Retirement` (enum values appended, never renumbered). |

### 4.2 New tables
**`lendable_units`** «الوحدات القابلة للإعارة»
| Column | Notes |
|---|---|
| `id`, `unit_number` | `AST_000001` (new sequence) |
| `product_id`, `batch_id` | batch → donor (`ProductBatch.SupplierId`) = the sponsor |
| `supplier_id` | denormalised from the batch for sponsor queries (nullable: unattributed) |
| `warehouse_id` | current warehouse; **null while OnLoan or Retired** |
| `serial_number` | manufacturer serial, optional, unique per product where not null |
| `status` | Available, OnLoan, UnderMaintenance, PendingRetirement, Retired |
| `condition` | New, Good, Fair, Poor, Damaged (enum, Arabic labels: جديد، جيد، مقبول، ضعيف، تالف) |
| `acquired_on`, `unit_value` | from receipt / registration |
| `source_receipt_id` | null for units registered from existing stock |
| `times_lent` | counter (for utilisation) |
| `notes`, `is_deleted` | |

Index: `(product_id, status)`, `(warehouse_id, status)`, `(supplier_id)`.

**`lendable_unit_events`** «سجل الجهاز» — **append-only full history** (see `LENDING-RETIREMENT-ERD.md` §3)
`unit_id`, `occurred_at`, `event_type` (Received, Registered, HandedOver, PeriodChanged, Returned, ReturnedToMaintenance, ReportedLost, MaintenanceIn, MaintenanceOut, ConditionChanged, RetirementRequested, RetirementRejected, Retired, Moved), `status_before/after`, `condition_before/after`, `warehouse_id`, `family_id?`, `beneficiary_id?`, `document_type`, `document_id`, `document_number`, `note`, `by_employee_id`.
Written in the **same transaction** as every unit state change; immutability trigger + `REVOKE UPDATE, DELETE` (same as `stock_transactions`). Indexes `(unit_id, occurred_at)`, `(family_id)`.

**`lendings`** «الإعارات» — `LND_000001`
| Column | Notes |
|---|---|
| `family_id`, `beneficiary_id?`, `need_line_id?` | `BeneficiaryTarget`; bare Guids, no FK to `ben` |
| `warehouse_id` | issuing warehouse (scope) |
| `purpose` | required, ≤ 500 «سبب الإعارة» |
| `period_type` | Fixed, Open (D4b) |
| `lent_on`, `expected_return_date?` | `CHECK ((period_type = Fixed AND expected_return_date IS NOT NULL AND expected_return_date >= lent_on) OR (period_type = Open AND expected_return_date IS NULL))` |
| `actual_end_date?` | set by the return that closes the last open line (= that return's `returned_on`); cleared never. Null while any unit is still out. |
| `status` | Draft, Active, PartiallyReturned, Returned, Cancelled |
| `receiver_name`, `receiver_national_id?`, `receiver_phone?` | who physically took it (may differ from the head) |
| `pledge_attachment_id?` | the signed «إقرار»; **required to hand over** unless setting `Lending.PledgeRequired = false` |
| `handed_over_by_employee_id`, `handed_over_at`, `cancel_reason?` | |

**`lending_items`** — one row per unit
`lending_id`, `unit_id`, `condition_out`, `notes_out`, `returned_on?` (the item's actual end date = its return's `returned_on`), `closed_at?`, `outcome?` (Returned, Lost, Retired), `return_id?`.
Partial unique index `UX_lending_items_open_unit (unit_id) WHERE closed_at IS NULL` (a unit can't be on two open loans).

**`lending_period_changes`** «تعديلات المدة» — `lending_id`, `change_type` (Extend, ToOpen, SetEndDate), `old_period_type`, `old_date?`, `new_period_type`, `new_date?`, `reason`, `by_employee_id`, `at`.

**`lending_returns`** «استلام مرتجع إعارة» — `LRT_000001`
`lending_id`, `returned_on`, `received_by_employee_id`, `returned_by_name`, `warehouse_id` (may differ from issuing warehouse, must be in scope), `notes`, attachments (photos).

**`lending_return_items`** — `return_id`, `lending_item_id`, `condition_in`, `outcome` (ToStock, ToMaintenance, ToRetirement, Lost), `notes_in`.

**`retirement_requests`** «طلبات التكهين» — `RTR_000001`
`warehouse_id`, `reason` (enum: Damaged تالف، Obsolete متقادم، Unusable غير صالح للاستخدام، Lost مفقود، Expired منتهي الصلاحية، Other أخرى), `details` (required when Other or Lost), `disposal_method?` (Scrap إتلاف، DonateOut تبرع لجهة أخرى، Sell بيع، ReturnToDonor إرجاع للمتبرع، Other), `status`, `requested_by`, `requested_at`, `decided_by?`, `decided_at?`, `decision_note?` (required on reject), `source_return_id?`, attachments (photos, committee minutes).

**`retirement_request_items`** — `request_id`, `unit_id?` **xor** (`product_id`, `batch_id`, `quantity`), `previous_unit_status?`, `unit_value_snapshot`.

Sequences: `ast_seq`, `lnd_seq`, `lrt_seq`, `rtr_seq` (same pattern as §2.5 of the inventory plan; gaps allowed, say so in a comment).

## 5. Rules (each one a domain method or validator, with an error code)

| Area | Rule | Error |
|---|---|---|
| Units | Unit status changes only through domain methods; every change uses compare-and-set on the old status (`ExecuteUpdate … WHERE status = @old`). 0 rows → 409. | `LendableUnit.StatusChanged` |
| History | Every unit status, condition or warehouse change appends one `lendable_unit_events` row in the same transaction. No code path changes a unit without it. Rows are never updated/deleted. | — |
| Product | Lendable product in a distribution / transfer / supplier return / count line → 400. | `Product.IsLendable` |
| Product | Flag on with stock ≠ registered units → 409 with the gap. | `Product.LendableUnitsMismatch` |
| Register | Register-from-existing-stock count ≤ on-hand − units already registered for that warehouse/batch. | `LendableUnit.ExceedsUnregisteredStock` |
| Lending | Target checked by `BeneficiaryTargetGuard` (inactive / suspended household, member not in household, need line closed / forbidden). | existing BEN codes |
| Lending | Every unit Available, same product family allowed, in the lending's warehouse, Condition ≠ Damaged. | `Lending.UnitNotAvailable`, `Lending.UnitDamaged` |
| Lending | Handover requires ≥ 1 line, pledge attachment (D4 setting), receiver name. Handover is one transaction: units → OnLoan (CAS), `LendingOut` ledger rows, `times_lent+1`, outbox `BenefitRecorded` + `LendingHandedOver`. | `Lending.PledgeRequired`, `Lending.Empty` |
| Lending | Lines editable only in Draft. Cancel only in Draft. | `Lending.NotDraft` |
| Period | Fixed needs a date ≥ lent_on; Open must have none. Change only while Active/PartiallyReturned, reason required: Extend → new date > current; ToOpen → only from Fixed; SetEndDate → only from Open, date ≥ today. | `Lending.InvalidPeriod`, `Lending.InvalidPeriodChange` |
| End date | Returns record `returned_on` (≥ lent_on, ≤ today). Each returned line gets `returned_on`; when no line stays open the lending becomes Returned and `actual_end_date` = that return's date. Duration shown = `actual_end_date` (or today) − `lent_on`. | `LendingReturn.InvalidDate` |
| Return | Lines must be open lines of this lending; each line at most once; return warehouse in caller write scope and main. ToStock/ToMaintenance → `LendingReturn` +1 to the return warehouse; unit `warehouse_id` set. ToRetirement → +1 to stock and unit PendingRetirement (it is physically back). Lost → no stock change, unit PendingRetirement with `warehouse_id` null. ToRetirement/Lost lines create **one** retirement request per return (D14). | `LendingReturn.LineNotOpen`, `LendingReturn.DuplicateLine` |
| Maintenance | Available ⇄ UnderMaintenance by `Lending.Manage`; note required. | — |
| Retirement | Unit lines: unit not OnLoan, not Retired, not already pending → unit PendingRetirement on submit (remember previous status). Quantity lines: qty ≤ available stock of that batch in the warehouse; the stock is **not reserved** — re-checked at approval. | `Retirement.UnitNotEligible`, `Retirement.InsufficientStock` |
| Retirement | Approve: approver ≠ requester; in-warehouse units and quantity lines → `Retirement` ledger rows (−); units → Retired; lost units → Retired without stock change. Reject: units back to previous status, note required. | `Retirement.SelfApproval`, `Retirement.NotPending` |
| Beneficiaries | Moving a member with an open loan line naming that member → blocked by restructure probe. Merge: loans follow the surviving household (`ResolveSurvivingFamilyAsync`). Deactivating/suspending a household with open loans → **warning** in the response, not a block. | `Family.HasOpenLendings` (move only) |

## 6. Permissions (new group, shipped strings never renamed)

| Permission | Storekeeper | InventoryManager | Admin |
|---|---|---|---|
| `Inventory.Lending.View` | ✓ | ✓ | ✓ |
| `Inventory.Lending.Manage` (units register/maintenance, lending create/handover/period change/cancel, returns) | ✓ | ✓ | ✓ |
| `Inventory.Retirement.Request` | ✓ | ✓ | ✓ |
| `Inventory.Retirement.Approve` | — | ✓ | ✓ |

Warehouse scope: add `ApplyWarehouseScope` overloads for `LendableUnit` (current warehouse; OnLoan units by their open lending's warehouse), `Lending`, `LendingReturn`, `RetirementRequest`. Writes use the write-scope guard (`OperateAll`, D2 of the inventory fix). Beneficiaries users with `Beneficiaries.View` see loans on the profile (read through the ledger source, no inventory permission needed for rows; unit value shown only per BEN D3).

## 7. Beneficiaries integration and beneficiary pages

**Owner requirement (2026-11-06):** everything about lending that touches a beneficiary must also be visible **on the beneficiary pages** (household profile, member, need line, list, timeline), as current state and as full history. Inventory owns the data; Beneficiaries reads it through `Inventory.Contracts` and records its own timeline entries from integration events. No data is copied except the short timeline text.

### 7.1 Plumbing

| Piece | What |
|---|---|
| Target | `BeneficiaryTarget(FamilyId, MemberId?, NeedLineId?)` + `BeneficiaryTargetGuard` on lending create and header update. **Fallback** if BEN integration I1 isn't on the branch: an Inventory-local `LendingTargetGuard` that composes `FamilyLinkGuard` + `BeneficiaryLinkGuard` + a need-line existence/open check via `INeedDirectory` (or a minimal one added to `Beneficiaries.Contracts`). Record which was used. |
| Picker | `ams-beneficiary-picker` (household › member › need line). **Fallback:** build it (it is needed here and is the BEN I1 component; build it to that spec so BEN reuses it). |
| Integration events (`Inventory.Contracts/Events`, ids + primitives only, never purpose text or need category) | `LendingHandedOver(LendingId, Number, FamilyId, MemberId?, NeedLineId?, Units[{UnitId, UnitNumber, ProductNameAr}], LentOn, PeriodType, ExpectedReturnDate?)` · `LendingPeriodChanged(LendingId, Number, FamilyId, ChangeType, OldDate?, NewDate?, NewPeriodType)` · `LendingItemsReturned(LendingId, ReturnId, ReturnNumber, FamilyId, ReturnedOn, Lines[{UnitNumber, ProductNameAr, ConditionIn, Outcome}], LendingClosed, ActualEndDate?)` · `LendingCancelled` (Draft only → no timeline row) · `LentUnitRetired(UnitId, UnitNumber, FamilyId?, Reason)` (only when the unit was lost/damaged on a loan of that family). Plus `BenefitRecorded` (BEN) on handover for need status. |
| Beneficiaries handlers | Idempotent on `EventId` (inbox). Each writes one **`FamilyEvent`** timeline row (category «الإعارة») and, for handover with a need line, applies BEN D2 need status. **Fallback** if `BenefitRecorded`/its handler don't exist: handle `LendingHandedOver` directly for the need status (link → «قيد التنفيذ», one-time line → «تم») and record it. |
| Read contract `ILendingDirectory` (`Inventory.Contracts`, implemented in Inventory, set-based) | `GetFamilySummaryAsync(familyId)` · `GetFamilyItemsAsync(familyId, memberId?, state: Open/Closed/All, from, to, page, size)` · `GetFamilyEventsAsync(familyId, page, size)` (from `lendable_unit_events` + `lending_period_changes`) · `GetFamilyAttachmentsAsync(familyId)` (pledges) · `OpenCountsAsync(familyIds)` · `GetMemberOpenCountsAsync(memberIds)` · `GetNeedLineLinksAsync(needLineIds)` · `GetCurrentHolderAsync(unitId)` · `BySupplierAsync(supplierId)`. |
| Probes | `IFamilyUsageProbe` / `IBeneficiaryUsageProbe` / restructure blockers extended to `lendings` (§5 Beneficiaries rule). |
| Ledger | If `IBenefitSource` exists: Inventory source adds lending rows (KindAr «إعارة», QtyText «كرسي متحرك · AST_000004», status «لدى المستفيد / مُعاد / متأخر / مفقود», period «حتى 01/02/2027» / «مفتوحة», returned «من … إلى …»). If not: skip and record — the «العهد المعارة» tab below covers lending on its own. |

### 7.2 Beneficiaries API (Beneficiaries module, gated `Beneficiaries.View` + the module's existing family scope)

| Endpoint | Returns |
|---|---|
| `GET /api/families/{id}/lendings/summary` | `{ openUnits, overdueUnits, openEndedUnits, dueSoonUnits, totalUnitsEverLent, returnedOnTime, returnedLate, lost, returnedDamaged, lastLentOn, lastReturnedOn }` |
| `GET /api/families/{id}/lendings?state=open\|closed\|all&memberId&from&to&page&pageSize` | item rows: lending number, unit number, product, serial, member name, purpose, lent on, period type, expected date, **actual end date**, days with the family, condition out → in, outcome, return number, overdue flag, `canManage` (caller has `Inventory.Lending.Manage` in that warehouse's scope) — bare array + `X-Total-Count` |
| `GET /api/families/{id}/lendings/events?page&pageSize` | lending timeline of the household (handover, period change, partial/full return, lost, retired) newest first |
| `GET /api/families/{id}/lendings/statement` | print model (or PDF) for «كشف عهد المستفيد» |
| `GET /api/beneficiaries/{memberId}/lendings?state=` | same item rows filtered to the member |
| `GET /api/families/{id}/lendings/attachments` | signed pledges per lending (download through the existing attachment endpoint) |
| List: `GET /api/families?...&lending=has\|overdue\|open-ended\|none` | facet, set-based via `OpenCountsAsync`; list row gains `openLendingUnits`, `overdueLendingUnits` |
| Need lines read | each line gains `lendingLinks[{number, lentOn, status}]` via `GetNeedLineLinksAsync` |

Unit values are never returned here (BEN D3 rule: only with a Finance view or `Inventory.Reports.View`). Purpose text is shown on beneficiary pages (the user already sees the household) but never written into `FamilyEvent` text or events.

### 7.3 Beneficiary pages (web)

| Where | What the user sees |
|---|---|
| **Profile header** | Chips «عهدة: 2» · «متأخرة 1» (red) · «مفتوحة 1» when > 0; click → the new tab. |
| **Profile tab «العهد المعارة»** (new tab, visible with `Beneficiaries.View`) | **KPI row:** لديه الآن · متأخرة · إجمالي ما استعاره · أُعيد في موعده · أُعيد متأخرًا · مفقود/تالف. **«لديه الآن»:** one card per unit out — product, AST + serial, member using it, purpose, lent on, period («حتى …» / «مفتوحة»), days with the family, condition out, badge (في الموعد · قرب الموعد · متأخرة · مفتوحة منذ مدة طويلة); actions (only if `canManage`) استلام مرتجع · تعديل المدة · طباعة الإقرار · فتح الإعارة. **«السجل»:** table of every item ever lent — LND, product, AST, member, من, إلى (actual end date), المدة بالأيام, الحالة عند التسليم → عند الإرجاع, النتيجة (أُعيد / أُعيد متأخرًا / مفقود / تالف), LRT; filters member, state, date range; CSV. **«الأحداث»:** timeline (handover, period change, returns, loss, retirement). **«الإقرارات»:** signed pledges, download. Button **«طباعة كشف العهد»**. Empty state: «لم يستعر هذا المستفيد أي أجهزة» + «إعارة» if allowed. |
| **Profile tab «سجل المستفيد»** (existing `FamilyEvent` timeline) | New category «الإعارة» with filter chip; rows written by the 7.1 handlers, e.g. «استلم كرسي متحرك AST_000004 (LND_000012) — مفتوحة حتى الإرجاع» · «تم تمديد LND_000012 حتى 01/03/2027» · «أعاد كرسي متحرك AST_000004 بحالة جيد (LRT_000007) — المدة 74 يومًا» · «أُبلغ عن فقد عكاز AST_000009». Each row links to the lending. |
| **«ما استلمه المستفيد»** (BEN ledger, if present) | Lending rows with the «إعارة» chip. |
| **Members table / member page** | Badge «عهدة» on members using a unit; member page/section «العهد المعارة للفرد» (open + history for that member, same columns). |
| **Need lines** | Each line shows «إعارة LND_000012 · منذ 01/11/2026 · لدى المستفيد» or «أُعيد في 15/01/2027»; «تلبية › إعارة» preset. |
| **Actions** | Profile «⋯» and need line «تلبية» gain **«إعارة»** → `inventory/lendings/new?familyId&memberId&needLineId` (wizard opens preset). |
| **Lending wizard step 1** | After picking the household, a **«سجل الالتزام»** strip from the summary: «لديه عهدة متأخرة» / «سبق فقد جهاز» / «أعاد 3 من 3 في موعدها». Warning only, never a block. |
| **Beneficiaries list** | Facet «عهد معارة» (لديه عهدة · متأخرة · مفتوحة · لا يوجد) in the left facet panel (≥1200; filter sheet on tablet/phone) + desktop column «عهدة» (count, red when overdue). |
| **Status dialogs** | Deactivate / suspend: warning box listing open units («لدى المستفيد 2 أجهزة معارة») — confirm still allowed. Move member: blocked with «للفرد عهدة معارة نشطة: AST_…». Merge: info «ستنتقل العهد إلى المستفيد الباقي». |
| **Unit page (Inventory)** | «لدى: BEN_000123 — اسم العائل» link back to the profile while OnLoan. |
| **Print «كشف عهد المستفيد»** (A4, Arabic) | Household header, current items (signature column), history table, totals, print date. |

Permissions on these pages: rows and history need only `Beneficiaries.View`; actions need `Inventory.Lending.Manage` + warehouse scope (`canManage`); a Storekeeper without `Beneficiaries.View` keeps using the Inventory screens.

## 8. Sponsors integration

- Each unit carries its donor (batch → supplier). Sponsor page «التبرعات العينية» gains a section **«أجهزة معارة»**: units donated (by product), currently on loan, total loans, households served (count only without `Beneficiaries.View`), retired.
- Receipt confirm for a lendable product from a donor creates units attributed to that donor; register-from-existing-stock keeps the batch's donor.
- Read through `Inventory.Contracts` (`ILendingDirectory.BySupplierAsync`), no cross-schema SQL.

## 9. Reports & dashboard (Inventory › الإعارة)

| # | Report / view | Filters (standard `warehouseId` + `supplierId`, §2.7) |
|---|---|---|
| RP1 | **لوحة الإعارة**: KPIs (وحدات متاحة · معارة · منها مفتوحة · متأخرة · قرب الموعد · في الصيانة · طلبات تكهين معلقة) + «متأخرة» list with household phone + «قرب الموعد» + «مفتوحة منذ مدة طويلة». | warehouse, product |
| RP2 | سجل الإعارات (all loans: lent on, period type, expected date, actual end date, days, CSV) | status, period type, overdue, date range, product, household |
| RP3 | سجل الوحدة (unit history: receipt, each loan with conditions out/in, maintenance, retirement) | unit |
| RP4 | استخدام الأجهزة (per product: units, % on loan, avg loan days, times lent) | product, date range |
| RP5 | التكهين (approved retirements, value, reason, disposal) | reason, date range |
| RP6 | الأجهزة حسب المتبرع | supplier |
| RP7 | **سجل إعارات الصنف** (every loan of every unit of a product: unit, household, from–to, days, condition out/in, outcome) | product, date range |
| RP8 | **سجل الإعارات للمستفيد** (every unit a household ever borrowed, open and closed) — on the profile | household, member |

History endpoints: `GET /api/inventory/lendable-units/{id}/history`, `/products/{id}/lending-history`, `/lendings/{id}/timeline`, `GET /api/families/{id}/lendings?includeClosed=true`, `/suppliers/{id}/lendable-units` — paged, `X-Total-Count`, CSV.

All paged (page size 20, cap 200), dates as `DateOnly` converted with Kind=Utc (avoid inventory review B7).

## 10. Printing

- **«إقرار استلام عهدة»** (A4, Arabic): association header/logo, LND number, household number + name, receiver name/NID/phone, units table (tag, product, serial, condition out), purpose, period («حتى تاريخ …» or «مفتوحة حتى الإرجاع أو طلب الجمعية»), pledge text (يقر المستلم بأن الأجهزة المذكورة عهدة مُعارة من الجمعية وليست تمليكًا، ويتعهد بالمحافظة عليها وإعادتها في الموعد المحدد أو عند طلب الجمعية، وبإبلاغ الجمعية فور حدوث أي تلف أو فقد), signatures (receiver, storekeeper), date. Printed from the Draft; the signed scan is uploaded before handover.
- **«إيصال استلام مرتجع»** for each return: units, condition in, outcome.
- Reuse the PDF library already added for Finance vouchers (S2). If none is in the API, render print-ready HTML from the web (`@media print`) and record it.

## 11. Screens (web, redesign v2 system)

Nav: Inventory › new section **«الإعارة»**: لوحة الإعارة · الإعارات · الأجهزة (الوحدات) · طلبات التكهين · تقارير الإعارة.

| Screen | Form type |
|---|---|
| Units list + facets (product, status, condition, warehouse, donor) and unit page with timeline | list + page |
| «تسجيل وحدات من الرصيد الحالي» | M1 dialog |
| New lending: **M6 wizard** — ١ المستفيد (picker) › ٢ الأجهزة (available units of the warehouse, condition out) › ٣ الغرض والمدة (purpose, period: «لمدة محددة» with date / «مفتوحة حتى الإرجاع», receiver) › ٤ الإقرار (print, upload signed) › مراجعة وتسليم | M6 |
| Lending page: header, units with status, extensions, returns, attachments; actions تعديل المدة · استلام مرتجع · طباعة الإقرار; shows lent on, expected date or «مفتوحة», actual end date when returned, days | page |
| Return: M1 dialog, one row per open unit — returned? condition in, outcome, note | M1 |
| Change period: M1 (extend / make open / set end date, reason) | M1 |
| Retirement request: M1 (units or product+batch+qty lines, reason, disposal, photos); approve/reject M1 with note | M1 |
| Product form: «قابل للإعارة» toggle + default loan days | existing |
| Receipt line for a lendable product: optional serials (chips input, count = qty) | existing |
| Beneficiary pages: everything in §7.3 (header chips, «العهد المعارة» tab, timeline category, member badge/section, need-line links, list facet/column, wizard warning, status-dialog warnings, «كشف عهد المستفيد») | existing pages |
| Sponsor page: «أجهزة معارة» section | existing |

Responsive 390/768/1100/1440; facets left ≥ 1200 only; dates dd/mm/yyyy; codes LTR; terms «المستفيد» / «الفرد» / «العائل».

## 12. Phases

| Phase | Content | Gate (prove by doing what is forbidden) |
|---|---|---|
| **L0** | Recon: branch base, which BEN integration phases exist (`BeneficiaryTarget`, `IBenefitSource`, picker), PDF library, attachment mechanism, permission seeder rule, sequences. Write run-state. | Run-state lists findings with file:line. |
| **L1** | Schema: 4.1 + 4.2, sequences, enums, permissions + role seeding, `ApplyWarehouseScope` overloads, settings seed (`Lending.DefaultPeriodDays`, `DueSoonDays`, `OpenFollowUpDays`, `PledgeRequired`). | `\dt inv.*` shows the 9 new tables; `UPDATE inv.lendable_unit_events` raises; open-unit partial index present; migration from current dev DB clean. |
| **L2** | Units: product flag rules, receipt confirm → units (+serials), register from existing stock, maintenance toggle, units list/detail/history, block lendable in distribution/transfer/supplier return/count. | Receipt of 3 wheelchairs → 3 AST units + stock 3; distribution line of a wheelchair → 400; register 5 when only 3 unregistered → 409; flag off with units → 409. |
| **L3** | Lending: create/edit/cancel Draft, handover (CAS + ledger + events), period changes, pledge print + upload, `GetLendings` with computed overdue. | Two concurrent handovers of the same unit → one 200, one 409; Open with a date → 400; Fixed without a date → 400; Open loan never appears as overdue; SetEndDate on a Fixed loan → 409; handover without pledge → 400; suspended household → BEN error; stock drops by units lent; invariant D7 holds. |
| **L4** | Returns: partial and full, outcomes, auto retirement request on ToRetirement/Lost, return to a different warehouse, receipt print. | Lend 2, return 1 → PartiallyReturned, `actual_end_date` null; return the 2nd → `actual_end_date` = its return date; return the 2nd as Lost → Returned + RTR Pending + unit PendingRetirement, stock unchanged; same line twice → 409. |
| **L5** | Retirement: request (unit + quantity lines), approve/reject/cancel, self-approval block, ledger rows, report RP5. | Requester approves → 409; reject → unit back to previous status; approve qty line after stock was distributed below qty → 409; approve → stock −, unit Retired, can't be lent. |
| **L6** | Beneficiaries plumbing (§7.1): guard (or fallback), probes, integration events + Beneficiaries handlers (FamilyEvent rows, need status), `ILendingDirectory` complete, `IBenefitSource` rows if present. | Lend to a one-time need line → line «تم»; replayed event → no second FamilyEvent; move a member with an open loan → blocked; merge → lendings and unit events show the surviving household; deactivate → 200 with warning. |
| **B1** | Beneficiaries API (§7.2): summary, items (household + member), events, attachments, statement, list facet + columns, need-line links. | Summary = SQL for a household with open, overdue, open-ended, returned-late, lost items; member filter returns only that member; a user with `Beneficiaries.View` only gets rows without values and `canManage=false`; facet counts = SQL on the 2,000-household seed with p95 ≤ 300 ms. |
| **L7** | Sponsors section + reports RP1–RP6 + dashboard + CSV. | Totals = SQL; donor filter shows only that donor's units; overdue list = SQL. |
| **W1** | Web: nav, units list/page, register dialog, product toggle, receipt serials. | Shots 390/1440, 0 overflow. |
| **W2** | Web: lending wizard M6, lending page, extend, return dialog, print views, retirement request/approve. | e2e: Storekeeper lends 2 units, returns 1 good + 1 damaged; Manager approves the retirement. |
| **W3** | Web: sponsor section, lending dashboard + reports. | Dashboard numbers = API; shots 390/1440. |
| **W4** | Web beneficiary pages (§7.3): header chips, «العهد المعارة» tab (KPIs, لديه الآن, السجل, الأحداث, الإقرارات, print), «سجل المستفيد» category, member badge + section, need-line links, «إعارة» actions, wizard «سجل الالتزام», list facet + column, status-dialog warnings, unit → holder link. | e2e: from the profile «إعارة» → handover in ≤ 4 clicks + wizard → chip, tab card, timeline row and need line update without reload issues; return → history row with actual end date and days; Beneficiaries-only user sees everything read-only. Shots 390/768/1100/1440, 0 overflow. |
| **Z** | Builds, lint, arch tests (Beneficiaries references only `Inventory.Contracts`), invariant D7 SQL across all lendable products, **history replay check** (replaying each unit's events gives its current status/condition/warehouse: 0 mismatches), all proofs re-run, role walkthrough (Storekeeper, InventoryManager, Admin, Beneficiaries-only user), report. | 0 failures; acceptance §14 quoted per role. |

## 13. Out of scope (v1) / open items

- **O1** Moving lendable units between warehouses (transfers) — v1 blocks; add unit-picking transfers later if needed.
- **O2** Unit audit/count (verify each tag on the shelf) — later.
- **O3** Deposits/insurance money (owner chose pledge only).
- **O4** Depreciation of lendable units as fixed assets in Finance — they are donated stock, not association assets; revisit if the accountant asks.
- **O5** Lending requests from beneficiaries / waiting list for a device type — the need line already models «يحتاج كرسي متحرك»; a «قائمة انتظار» view by need category is a cheap later add.
- **O6** SMS/WhatsApp reminders — no notification service.

## 14. Acceptance (owner walk)

1. Receive 3 wheelchairs from donor «مؤسسة الخير» → 3 units AST_ with that donor; stock 3.
2. From a household profile «إعارة» on the open «كرسي متحرك» need line → wizard → print the pledge → upload signed → handover: unit «لدى المستفيد», stock 2, need line «تم», ledger row «إعارة».
3. Set the expected date in the past → dashboard and profile show «متأخرة» with the household phone.
4. Extend 30 days with a reason → history shows old/new dates. Lend a medical bed as «مفتوحة حتى الإرجاع» → no due date, never overdue; months later the family returns it → the loan shows «من … إلى …» with the actual end date and number of days.
5. Lend 2 crutches, return 1 in good condition → PartiallyReturned, stock +1; return the other as damaged → Returned, RTR_ pending, unit can't be lent.
6. Storekeeper can't approve; InventoryManager approves → unit «مُكهَّن», stock −1, appears in the retirement report with value and reason.
7. Retire 5 expired blankets (quantity line) → approved → stock −5.
8. Sponsor page of «مؤسسة الخير» → «أجهزة معارة»: 3 units, 1 on loan, households served 1.
9. Open the wheelchair unit page → «سجل الجهاز» shows: received from the donor → handed over to the household → extended → returned (condition) → … in order, each with the document, date and employee. Product page «سجل إعارات الصنف» lists every past loan.
10. On the household profile: header chips, «العهد المعارة» tab shows the wheelchair under «لديه الآن» and the returned crutches under «السجل» with من/إلى and days; «الأحداث» and «سجل المستفيد» show handover → extension → return; the member using the wheelchair has the «عهدة» badge; «طباعة كشف العهد» prints current + history.
11. Beneficiaries list facet «متأخرة» → only households with overdue fixed loans; the lending wizard warns «لديه عهدة متأخرة» for one of them.
12. Beneficiaries-only user sees all of the above read-only, without values and without action buttons; no inventory menus.

## 15. One-session run protocol

The whole plan runs in **one Claude Code session, L0 → Z, without stopping for questions**.

1. **Order:** L0 → L1 → L2 → L3 → L4 → L5 → L6 → B1 → L7 → W1 → W2 → W3 → W4 → Z. API phases first so every web phase codes against real endpoints.
2. **Per phase:** implement → build (analyzers on) → run the gate proofs against the dev DB → commit `LR-<phase>: <summary>` → update `docs/LENDING-RETIREMENT-RUN-STATE.md` (STATUS, PHASES DONE with proof quotes, DECISIONS, DEVIATIONS, BLOCKERS, OPEN QUESTIONS) → next phase immediately.
3. **Context:** at the start of each phase re-read only the run-state and this plan's section for that phase. Don't re-read finished code. If the context is compacted, the run-state is the source of truth.
4. **Failing gate:** up to 2 fix attempts. Still failing → record a BLOCKER (what, proof, suspected cause) and continue with everything that doesn't depend on it. Re-try all BLOCKERs once in Z.
5. **Missing prerequisite** (BEN pieces, PDF library, FamilyEvent shape): use the fallback written in this plan, record a DEVIATION, never stop.
6. **Ambiguity:** pick the default in this plan, or the simplest option consistent with existing code; record it under DECISIONS / OPEN QUESTIONS. Never ask.
7. **Proof data:** create it in the dev DB through the API (a proof runner script under `tools/proofs/lending/`, committed; the data itself is not committed). Use two donors, two warehouses, three households (one with two members), lendable products «كرسي متحرك», «عكاز», «سرير طبي» and one ordinary product «بطانية».
8. **End:** Z report `docs/LENDING-RETIREMENT-RUN-REPORT.md` (phases, proofs, deviations, blockers, open questions, role walkthrough, screenshots list), both draft PRs updated. Then stop.
