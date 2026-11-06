# ERD: Borrowing & Product Retirement «الإعارة والتكهين»

> Companion to `LENDING-RETIREMENT-PLAN.md`. Solid lines = real FKs inside schema `inv`. Dashed lines = **logical references** (bare `Guid`, no FK) to other modules: `ben`, `sup`, `hr`.
> **New:** `lendable_unit_events` — an append-only history of everything that ever happens to a unit (§3).

## 1. Diagram

```mermaid
erDiagram
    %% ---------- existing inventory (changed) ----------
    PRODUCTS {
        uuid id PK
        text name_ar
        bool is_lendable "NEW"
        int default_loan_days "NEW, null = setting"
    }
    PRODUCT_BATCHES {
        uuid id PK
        uuid product_id FK
        uuid supplier_id "donor (sup)"
        numeric unit_value
    }
    WAREHOUSES {
        uuid id PK
        text name_ar
        uuid kitchen_id "null = main"
    }
    STOCK_RECEIPTS {
        uuid id PK
        text number "RCV_"
        uuid supplier_id "donor (sup)"
    }
    STOCK_RECEIPT_ITEMS {
        uuid id PK
        uuid receipt_id FK
        uuid product_id FK
        int quantity
        text_arr serial_numbers "NEW"
    }
    STOCK_TRANSACTIONS {
        uuid id PK
        uuid product_id FK
        uuid warehouse_id FK
        uuid batch_id FK
        int type "NEW: LendingOut, LendingReturn, Retirement"
        numeric quantity
        text source_document_type
        uuid source_document_id
    }

    %% ---------- new: units ----------
    LENDABLE_UNITS {
        uuid id PK
        text unit_number "AST_000001"
        uuid product_id FK
        uuid batch_id FK
        uuid supplier_id "donor, denormalised"
        uuid warehouse_id FK "null when OnLoan/Retired"
        uuid source_receipt_id FK "null = registered from stock"
        text serial_number
        int status "Available, OnLoan, UnderMaintenance, PendingRetirement, Retired, Voided (R4)"
        int condition "New, Good, Fair, Poor, Damaged"
        date acquired_on
        numeric unit_value
        int times_lent
    }
    LENDABLE_UNIT_EVENTS {
        uuid id PK
        uuid unit_id FK
        timestamptz occurred_at
        int event_type
        int status_before
        int status_after
        uuid warehouse_id_before "R5"
        int condition_before
        int condition_after
        uuid warehouse_id
        uuid family_id "when on loan"
        uuid beneficiary_id
        text document_type "Receipt, Lending, Return, PeriodChange, Retirement, Maintenance"
        uuid document_id
        text document_number
        text note
        uuid by_employee_id "hr"
    }

    %% ---------- new: lending ----------
    LENDINGS {
        uuid id PK
        text number "LND_000001"
        uuid family_id "ben household"
        uuid beneficiary_id "ben member, optional"
        uuid need_line_id "ben need line, optional"
        uuid warehouse_id FK
        text purpose
        date lent_on
        int period_type "Fixed, Open"
        date expected_return_date "null when Open"
        date actual_end_date "set when last unit returned"
        int status "Draft, Active, PartiallyReturned, Returned, Cancelled"
        text receiver_name
        text receiver_national_id
        text receiver_phone
        uuid pledge_attachment_id
        uuid handed_over_by_employee_id "hr"
        timestamptz handed_over_at
        bool is_historical "R2"
        uuid merged_from_family_id "R6"
    }
    LENDING_ITEMS {
        uuid id PK
        uuid lending_id FK
        uuid unit_id FK "UX open unit"
        int condition_out
        text notes_out
        date returned_on "actual end per unit"
        timestamptz closed_at
        int outcome "Returned, Lost, Retired, Cancelled (D-L9)"
        uuid return_id FK
        timestamptz handed_over_at_utc "D-L9: set at handover"
    }
    LENDING_PERIOD_CHANGES {
        uuid id PK
        uuid lending_id FK
        int change_type "Extend, ToOpen, SetEndDate"
        int old_period_type
        date old_date
        int new_period_type
        date new_date
        text reason
        uuid by_employee_id "hr"
    }
    LENDING_RETURNS {
        uuid id PK
        text number "LRT_000001"
        uuid lending_id FK
        uuid warehouse_id FK
        date returned_on
        text returned_by_name
        uuid received_by_employee_id "hr"
    }
    LENDING_RETURN_ITEMS {
        uuid id PK
        uuid return_id FK
        uuid lending_item_id FK
        int condition_in
        int outcome "ToStock, ToMaintenance, ToRetirement, Lost"
        text notes_in
    }

    %% ---------- new: retirement ----------
    RETIREMENT_REQUESTS {
        uuid id PK
        text number "RTR_000001"
        uuid warehouse_id FK
        int reason "Damaged, Obsolete, Unusable, Lost, Expired, Other"
        text details
        int disposal_method
        int status "Pending, Approved, Rejected, Cancelled"
        uuid source_return_id FK
        uuid requested_by "hr"
        uuid decided_by "hr"
        text decision_note
    }
    RETIREMENT_REQUEST_ITEMS {
        uuid id PK
        uuid request_id FK
        uuid unit_id FK "xor product line"
        uuid product_id FK
        uuid batch_id FK
        int quantity
        int previous_unit_status
        numeric unit_value_snapshot
    }
    LENDING_ATTACHMENTS {
        uuid id PK
        text owner_type "Lending, LendingReturn, RetirementRequest"
        uuid owner_id
        text kind "Pledge, Photo, Minutes"
    }

    %% ---------- other modules (logical) ----------
    BEN_FAMILIES {
        uuid id PK
        text number "BEN_"
    }
    BEN_BENEFICIARIES {
        uuid id PK
        uuid family_id
    }
    BEN_NEED_LINES {
        uuid id PK
        uuid need_id
    }
    BEN_FAMILY_EVENTS {
        uuid id PK
        uuid family_id
        text category "الإعارة"
        text text_ar
        uuid source_event_id "inbox idempotency"
        text source_number "LND_ / LRT_"
    }
    SUP_SUPPLIERS {
        uuid id PK
        int supplier_type "donor / vendor"
    }

    %% real FKs
    PRODUCTS ||--o{ PRODUCT_BATCHES : has
    PRODUCTS ||--o{ LENDABLE_UNITS : "is lent as"
    PRODUCT_BATCHES ||--o{ LENDABLE_UNITS : "came in"
    STOCK_RECEIPTS ||--o{ STOCK_RECEIPT_ITEMS : contains
    STOCK_RECEIPTS ||--o{ LENDABLE_UNITS : creates
    WAREHOUSES ||--o{ LENDABLE_UNITS : "currently holds"
    LENDABLE_UNITS ||--o{ LENDABLE_UNIT_EVENTS : "history"
    WAREHOUSES ||--o{ LENDINGS : "issued from"
    LENDINGS ||--|{ LENDING_ITEMS : contains
    LENDABLE_UNITS ||--o{ LENDING_ITEMS : "lent in"
    LENDINGS ||--o{ LENDING_PERIOD_CHANGES : "period changed"
    LENDINGS ||--o{ LENDING_RETURNS : "returned by"
    LENDING_RETURNS ||--|{ LENDING_RETURN_ITEMS : contains
    LENDING_ITEMS ||--o| LENDING_RETURN_ITEMS : "closed by"
    LENDING_RETURNS ||--o| RETIREMENT_REQUESTS : "auto-creates"
    RETIREMENT_REQUESTS ||--|{ RETIREMENT_REQUEST_ITEMS : contains
    LENDABLE_UNITS ||--o{ RETIREMENT_REQUEST_ITEMS : "retired by"
    PRODUCT_BATCHES ||--o{ RETIREMENT_REQUEST_ITEMS : "qty line"
    LENDINGS ||--o{ STOCK_TRANSACTIONS : "LendingOut"
    LENDING_RETURNS ||--o{ STOCK_TRANSACTIONS : "LendingReturn"
    RETIREMENT_REQUESTS ||--o{ STOCK_TRANSACTIONS : "Retirement"
    LENDINGS ||--o{ LENDING_ATTACHMENTS : "pledge"
    RETIREMENT_REQUESTS ||--o{ LENDING_ATTACHMENTS : "photos"

    %% logical references (no FK)
    BEN_FAMILIES ||..o{ LENDINGS : "borrows"
    BEN_BENEFICIARIES |o..o{ LENDINGS : "used by"
    BEN_NEED_LINES |o..o{ LENDINGS : "fulfils"
    SUP_SUPPLIERS ||..o{ LENDABLE_UNITS : "donated"
    BEN_FAMILIES |o..o{ LENDABLE_UNIT_EVENTS : "holder"
    BEN_FAMILIES ||..o{ BEN_FAMILY_EVENTS : timeline
    LENDINGS ||..o{ BEN_FAMILY_EVENTS : "events -> handler"
```

Beneficiary side: no new `ben` tables. Inventory publishes `LendingHandedOver`, `LendingPeriodChanged`, `LendingItemsReturned`, `LentUnitRetired` through the outbox; Beneficiaries handlers write one `family_events` row each (category «الإعارة») and update need status. All other beneficiary-page data is read live through `ILendingDirectory` (`Inventory.Contracts`).

## 2. Tables at a glance

| Table | Arabic | Role | Key constraints |
|---|---|---|---|
| `lendable_units` | الأجهزة / الوحدات | One row per physical item | `unit_number` unique; `(product_id, serial_number)` unique where not null; `warehouse_id` null ⇔ status OnLoan/Retired (or Lost-pending) |
| `lendable_unit_events` | سجل الجهاز | **Append-only** full history | No update/delete (trigger + `REVOKE`, like `stock_transactions`); index `(unit_id, occurred_at)`, `(family_id)` |
| `lendings` | الإعارات | Loan to a household, Fixed or Open | Fixed ⇒ `expected_return_date ≥ lent_on`; Open ⇒ `expected_return_date IS NULL`; `actual_end_date` set when the last unit is returned; `family_id` required |
| `lending_items` | أجهزة الإعارة | Unit on a loan + condition out | `UX_lending_items_open_unit (unit_id) WHERE closed_at IS NULL` |
| `lending_period_changes` | تعديلات المدة | Extend / make open / set end date | Extend ⇒ `new_date > old_date`; SetEndDate ⇒ `new_date ≥ change date` |
| `lending_returns` | مرتجعات الإعارة | Partial/full return | return warehouse = main, in scope |
| `lending_return_items` | — | Condition in + outcome per unit | `lending_item_id` unique (closed once) |
| `retirement_requests` | طلبات التكهين | Approval document | `decided_by ≠ requested_by` |
| `retirement_request_items` | — | Unit **or** qty line | `CHECK ((unit_id IS NOT NULL) <> (product_id IS NOT NULL))` |

## 3. Full history of a lent product — how it's guaranteed

Every state change of a unit writes **one `lendable_unit_events` row in the same transaction** (one domain method → one event; no change path skips it). Rows are never updated or deleted.

| `event_type` | Written by | Captures |
|---|---|---|
| `Received` | receipt confirm | receipt RCV_, donor, warehouse, condition New |
| `Registered` | register from existing stock | batch, warehouse, initial condition |
| `HandedOver` | lending handover | LND_, household, member, receiver, condition out, period (Fixed date or Open) |
| `PeriodChanged` | period change | old → new (date or «مفتوحة»), reason |
| `Returned` | return (ToStock) | LRT_, **actual end date**, condition in, return warehouse, days on loan |
| `ReturnedToMaintenance` | return (ToMaintenance) | condition in, note |
| `ReportedLost` | return (Lost) | LRT_, household, note |
| `MaintenanceIn` / `MaintenanceOut` | maintenance toggle | note, condition after |
| `ConditionChanged` | edit condition | before → after, note |
| `RetirementRequested` | request submit | RTR_, reason |
| `RetirementRejected` | reject | decision note, status restored |
| `Retired` | approve | RTR_, disposal method, value |
| `Moved` | (later, O1 transfers) | from → to warehouse |
| `OpeningLoan` (17) | «قرض قائم» (LR-FIX-1) | LND_, household; the unit is created on loan - no stock row, no ledger row |
| `Found` (18) | «عُثر عليه» (LR-FIX-1) | RTR_ of the lost retirement, warehouse it returns to, condition; stock +1 |

**History views (all from this table + joins, paged, CSV):**

| View | Where | Shows |
|---|---|---|
| **سجل الجهاز** (unit timeline) | Unit page | Every event from receipt to retirement: date, event, household/member, condition before→after, document link, employee |
| **سجل إعارات الصنف** (product history) | Product page › tab «الإعارة» | All loans of all units of the product: unit, household, from–to, days, condition out/in, outcome |
| **سجل الإعارات للمستفيد** | Beneficiary profile › «العهد المعارة» › «السجل» | Every unit the household ever borrowed, current and past, with dates and return condition |
| **سجل الإعارة** | Lending page | Handover, period changes, each return with its actual end date, linked retirement |
| **أجهزة المتبرع** | Sponsor page | Each donated unit, times lent, households served, current status |

Endpoints: `GET /api/inventory/lendable-units/{id}/history`, `GET /api/inventory/products/{id}/lending-history`, `GET /api/families/{id}/lendings?includeClosed=true`, `GET /api/inventory/lendings/{id}/timeline`, `GET /api/inventory/suppliers/{id}/lendable-units` — all with `from`, `to`, `page`, `pageSize` (cap 200), `X-Total-Count`.

**Gate (add to Z):** for every unit, replaying its events from the first gives its current `status`, `condition` and `warehouse_id` (SQL check returns 0 mismatches).

## 4. Changes made while building it (owner review R12, run state DECISIONS)

| Change | Why |
|---|---|
| Tables are PascalCase: `inv."LendableUnits"`, `"LendableUnitEvents"`, `"Lendings"`, `"LendingItems"`, `"LendingPeriodChanges"`, `"LendingReturns"`, `"LendingReturnItems"`, `"RetirementRequests"`, `"RetirementRequestItems"`, `"LendingAttachments"`. Sequences keep snake_case (`inv.ast_seq` …). | The `inv` convention (N1); D-L6. |
| `LendingAttachments` is a 10th table (owner type, owner id, kind Pledge / Photo / Minutes, file metadata). | No generic attachment table exists in `inv`; D-L7. |
| `LendingItems.HandedOverAtUtc`; `UX_LendingItems_OpenUnit (UnitId) WHERE ClosedAtUtc IS NULL AND HandedOverAtUtc IS NOT NULL`; outcome `Cancelled`. | Drafts may share a unit; the handover compare-and-set decides; a cancelled draft closes its lines (D-L9). |
| Unit status `Voided` (6) + event `Voided`; `IsActive = false`. | Receipt cancel never retires a unit (R4). |
| `LendableUnitEvents.WarehouseIdBefore` beside `WarehouseId` (after); `StatusBefore/After`, `ConditionBefore/After`. | Replay checks status, condition and warehouse (R5). |
| `Lendings.MergedFromFamilyId`. | Open lendings follow the surviving household of a merge (R6). |
| `Lendings.IsHistorical`. | A manager records a loan from before the system: past dates, optional pledge (R2). |
| `Lendings.IsOpening` (LR-FIX-1, migration `LRFix1Opening`). | «قرض قائم»: a device already with a household when the system started - created on loan, never warehouse stock. |
| `LendableUnits.AcquiredOn` set on register (LR-FIX-1). | A historical lending may be dated back to when the association got the device. |
| `ben."FamilyEvents"` kind 14 `LentUnitFound` (LR-FIX-1, migration `LRFix1FoundKind`; CHECK 1..14). | The household timeline row «عُثر على …». |
| `CK_LendableUnits_Warehouse`: OnLoan ⇒ `WarehouseId` NULL; Available / UnderMaintenance ⇒ NOT NULL; others free. | R8. |
| `RetirementRequestItems.PreviousWarehouseId`. | A rejected request restores the unit's warehouse as well as its status. |
| `LendableUnitEvents` and `LendingPeriodChanges`: row trigger + TRUNCATE trigger (`inv.lending_history_immutable()`) + `REVOKE UPDATE, DELETE` (also in `deploy/migrate/99-grants.sql`). | ERD §3 (the `StockTransactions` shape). |
