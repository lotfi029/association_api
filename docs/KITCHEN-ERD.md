# Kitchen module: ERD (`kit` schema)

## 0. How to read this

**Scope:** the kitchen module as built (K0–K7, KFIX-1, R6 key change), plus the columns the planned sessions add.

**Sources:**
- `KITCHEN-MODULE-PLAN.md` §1
- `KITCHEN-EXECUTION-PLAN-REVISED.md` (R2, R6, R14)
- `KITCHEN-WORKFLOW-PLAN.md` (KW)
- `KITCHEN-SEPARATION-PLAN.md` (KS)

§7 is a prompt that checks this ERD against the EF model snapshot.

| Mark | Meaning |
|---|---|
| no mark | Built (`kit` has **25 tables**, R14) |
| `KW` | Added by session KW-A: plan release → materials → ready → produce |
| `KS` | Added by sessions KS-A1/A2: kitchen store, sponsor, purchase orders |
| `MC` | Added by sessions MC-A1/A2: meal costing and donation quotes (34 tables after MC-A1, 36 after MC-A2) |
| `SE` | Added by sessions SE-A1..A3: seasons (27 tables after SE-A1), split release + history (29 after SE-A2), report snapshots (30 after SE-A3) |
| `ext` | A table in **another module**. The kitchen stores only a **bare Guid**: no foreign key across schemas. |

**Conventions (all `kit` tables):**
- PascalCase names.
- Base `Entity`: `Id uuid`, audit columns (`CreatedAt/By`, `UpdatedAt/By`) and `xmin` concurrency.
- Enums are stored as `byte` (`HasConversion<byte>`).
- Quantities are `numeric(18,3)`. Servings are `int`.
- Document numbers come from sequences:
  - `kmr` → `KMR_000001`, `kdl` → `KDL_`, `kmw` → `KMW_`, `krt` → `KRT_`
  - `kpl` → `KPL_`, `kpo` → `KPO_`, `kmd` → `KMD_`, `kmx` → `KMX_`
  - meals: `MEAL_0001`

---

## 1. Overview (entities only)

```mermaid
erDiagram
    Kitchens ||--o{ KitchenStaff : "has staff"
    Kitchens ||--o{ MaterialRequests : raises
    Kitchens ||--o{ KitchenDeliveries : receives
    Kitchens ||--o{ KitchenStock : holds
    Kitchens ||--o{ KitchenStockTransactions : "ledger"
    Kitchens ||--o{ MaterialWriteOffs : "writes off"
    Kitchens ||--o{ KitchenMaterialReturns : returns
    Kitchens ||--o{ ProductionPlans : plans
    Kitchens ||--o{ ProductionOrders : produces
    Kitchens ||--o{ MealBatches : cooks
    Kitchens ||--o{ MealDistributions : distributes
    Kitchens ||--o{ MealWaste : wastes
    Kitchens ||--o{ Seasons : "SE runs"
    Seasons ||--o{ SeasonSponsors : "SE supporters"

    Meals ||--o{ RecipeIngredients : recipe
    Meals ||--o{ ProductionPlanLines : "planned in"
    Meals ||--o{ ProductionOrders : "made by"
    Meals ||--o{ MealBatches : "batch of"
    Meals ||--o{ MealDistributionLines : "served in"

    MaterialRequests ||--|{ MaterialRequestLines : lines
    MaterialRequests ||--o{ KitchenDeliveries : "fulfilled by"
    KitchenDeliveries ||--|{ KitchenDeliveryLines : lines
    MaterialWriteOffs ||--|{ MaterialWriteOffLines : lines
    KitchenMaterialReturns ||--|{ KitchenMaterialReturnLines : lines

    ProductionPlans ||--|{ ProductionPlanLines : lines
    ProductionPlans |o--o{ MaterialRequests : "shortage request"
    ProductionPlanLines |o--o{ ProductionOrders : "generates"
    ProductionOrders ||--|{ ProductionOrderLines : lines
    ProductionOrders ||--o{ ProductionConsumption : "FEFO consumed"
    ProductionOrders ||--o| MealBatches : "produces one"
    MaterialRequests ||--o{ ProductionOrderRequests : "SE awaited by"
    ProductionOrders ||--o{ ProductionOrderRequests : "SE waits on"
    ProductionOrders ||--o{ ProductionOrderStatusHistory : "SE timeline"

    MealBatches ||--o{ MealTransactions : "ledger"
    MealBatches ||--o{ MealDistributionAllocations : "allocated"
    MealBatches ||--o{ MealWaste : "wasted"
    MealDistributions ||--|{ MealDistributionLines : lines
    MealDistributionLines ||--o{ MealDistributionAllocations : "FEFO split"
```

---

## 2. Setup: kitchens, staff, meals and recipes

```mermaid
erDiagram
    Kitchens {
        uuid Id PK
        string NameAr "ar_eg_icu collation, required"
        string NameEn "KS: optional, not shown (Arabic-only)"
        string Location
        bool IsActive
    }
    KitchenStaff {
        uuid KitchenId PK,FK
        uuid EmployeeId PK "ext hr.Employees"
        date AssignedFrom
    }
    Meals {
        uuid Id PK
        string Code UK "MEAL_0001"
        string NameAr
        string NameEn "KS: optional, not shown"
        int YieldServings "> 0, servings per recipe batch"
        int ShelfLifeHours "> 0"
        uuid SponsorSupplierId "KS ext sup.Suppliers, nullable"
        bool IsActive
    }
    RecipeIngredients {
        uuid Id PK
        uuid MealId FK
        uuid ProductId "ext inv.Products"
        decimal QuantityPerYield "18,3; whole if unit has no fractions"
        bool IsActive "UK (MealId, ProductId) while active"
    }
    Kitchens ||--o{ KitchenStaff : "staff"
    Meals ||--o{ RecipeIngredients : "recipe"
```

**Required quantity** for N servings = `ceil(N ÷ YieldServings) × QuantityPerYield`. This one rule is shared by plan requirements, KS availability and order lines.

---

## 2b. Seasons (SE-A1)

```mermaid
erDiagram
    Seasons {
        uuid Id PK
        string Code "SEA_0001 (sequence sea)"
        string NameAr "ar_eg_icu; «موسم سابق» for the backfill"
        uuid KitchenId FK "one kitchen per season (E1)"
        date StartDate
        date EndDate "planned end; CK EndDate >= StartDate"
        byte Status "Planned 1, Active 2, Closed 3; UX one Active per kitchen"
        timestamptz ClosedAtUtc
        uuid ClosedByEmployeeId "ext hr, nullable"
        string CloseNotes
    }
    SeasonSponsors {
        uuid Id PK
        uuid SeasonId FK
        uuid SupplierId "ext sup; UX (SeasonId, SupplierId, Role)"
        byte Role "Main 1, Meals 2, InKind 3, Cash 4, Other 5"
        string ContributionAr "ar_eg_icu"
        decimal PledgedAmount "numeric(18,2), informational"
        string Notes
    }
    SeasonReportSnapshots {
        uuid Id PK
        uuid SeasonId FK
        string Section "Summary | Sponsor"
        uuid SupplierId "ext sup; the sponsor (null = the summary or «بدون راعٍ»)"
        jsonb PayloadJson "the R2 report frozen at close (F9)"
        timestamptz CreatedAtUtc
    }
    Kitchens ||--o{ Seasons : ""
    Seasons ||--o{ SeasonSponsors : ""
    Seasons ||--o{ SeasonReportSnapshots : "SE-A3 frozen R2"
```

- **SE `SeasonId` (nullable, indexed, FK → `Seasons`)** on the nine document headers: `ProductionPlans`,
  `ProductionOrders`, `MaterialRequests`, `KitchenDeliveries`, `MaterialWriteOffs`, `KitchenMaterialReturns`,
  `MealBatches`, `MealDistributions`, `MealWaste`. Stamped on insert with the kitchen's Active season
  (`KitchenDbContext.SaveChangesAsync`); the backfill put every historic row in its kitchen's «موسم سابق».
- **Lifecycle:** Planned → Active (reactivates the kitchen and its store) → Closed (only with an empty close check;
  deactivates the kitchen and, through `KitchenSeasonClosed`, its store).

## 2c. Meal costing (MC-A1)

```mermaid
erDiagram
    IngredientPrices {
        uuid Id PK
        uuid ProductId "ext inv.Products"
        uuid KitchenId "reserved; null = every kitchen"
        decimal UnitPrice "numeric(18,2) per product unit; CHECK >= 0"
        date EffectiveFrom "price on a date = latest EffectiveFrom <= date"
        string Notes "FIX-2: UX (ProductId, KitchenId, EffectiveFrom) WHERE IsActive, NULLS NOT DISTINCT"
    }
    MealCostExtras {
        uuid Id PK
        uuid MealId FK
        string NameAr "ar_eg_icu"
        byte Basis "PerMeal 1, PerBatch 2"
        decimal Amount "CHECK >= 0"
    }
    MealStandardCosts {
        uuid Id PK
        uuid MealId FK
        date AsOfDate
        decimal PerMealCost "C6: the headline"
        decimal BatchCost
        int UnpricedCount
        jsonb LinesJson "the calculator's per-meal block"
    }
    ProductionOrderExtras {
        uuid Id PK
        uuid OrderId FK
        string NameAr
        decimal Amount "prefilled at order creation; editable open or <= 7 days after produce"
    }
    Meals ||--o{ MealCostExtras : "extras"
    Meals ||--o{ MealStandardCosts : "standard snapshots"
    ProductionOrders ||--o{ ProductionOrderExtras : "actual extras"
    DonationQuotes {
        uuid Id PK
        string Number UK "DQ_000001 (sequence dq)"
        uuid SeasonId FK "nullable"
        uuid KitchenId FK "nullable until convert"
        uuid DonorSupplierId "ext sup; or DonorNameAr + DonorPhone (walk-in)"
        uuid MealId FK
        int Servings "> 0"
        byte Mode "Money 1, Ingredients 2, Mixed 3"
        date ValidUntil "past it, Draft/Sent read as Expired (computed on read)"
        byte Status "Draft 1, Sent 2, Accepted 3, Converted 4, Declined 5 (Expired 6 is never stored)"
        decimal AgreedAmount "informational (C5)"
        uuid ProductionOrderId FK "after convert"
        decimal PerMealTotal "snapshot; also Total, MoneyTotal, InKindTotal, UnpricedCount"
    }
    DonationQuoteLines {
        uuid Id PK
        uuid QuoteId FK
        byte Kind "Ingredient 1, Extra 2"
        uuid ProductId "ext, nullable (extras)"
        decimal QtyPerMeal
        decimal Quantity "x servings"
        decimal UnitPrice
        decimal ValuePerMeal
        decimal Value
        byte PriceSource "Manual 1, Estimated 2, None 3"
        bool DonorProvides "in kind (Mixed ticks)"
    }
    Meals ||--o{ DonationQuotes : "quoted"
    DonationQuotes ||--|{ DonationQuoteLines : "snapshot lines"
    DonationQuotes |o--o| ProductionOrders : "converted into"
```

- **One calculator** (`MealCostCalculator`): price = the manual list (يدوي) → the E4 estimate (تقديري) → none (بلا سعر);
  per meal = Σ (QuantityPerYield ÷ YieldServings × price) + per-meal extras + per-batch extras ÷ YieldServings.

## 3. Materials: request → delivery → kitchen stock (and back out)

```mermaid
erDiagram
    MaterialRequests {
        uuid Id PK
        string Number UK "KMR_"
        uuid KitchenId FK
        date NeededBy
        byte Status "Draft 1, Submitted 2, PartiallyIssued 3, Issued 4, Rejected 5, Cancelled 6, Closed 7"
        string RejectReason
        uuid SourcePlanId FK "nullable"
        byte Purpose "SE Manual 1, Initial 2, TopUp 3, ReRequest 4"
        uuid SourcePurchaseOrderId "SE ext inv.PurchaseOrders (TopUp); UK live (SourcePlanId, Purpose, SourcePurchaseOrderId)"
    }
    MaterialRequestLines {
        uuid Id PK
        uuid RequestId FK
        uuid ProductId "ext inv.Products"
        decimal RequestedQty
        decimal IssuedQty "set only by the MaterialsIssuedToKitchen inbox handler"
    }
    KitchenDeliveries {
        uuid Id PK
        string Number UK "KDL_"
        uuid KitchenId FK
        uuid SourceIssueId UK "ext inv.KitchenIssues (idempotency)"
        string SourceIssueNumber "KIS_"
        uuid WarehouseId "ext inv.Warehouses (KS: may be a kitchen store)"
        uuid RequestId FK "nullable"
        byte Status "Pending 1, Received 2"
        string DiscrepancyReason "required when short"
    }
    KitchenDeliveryLines {
        uuid Id PK
        uuid DeliveryId FK
        uuid ProductId "ext"
        uuid SourceBatchId "ext inv.ProductBatches"
        string BatchNumber
        date ExpiryDate "nullable"
        decimal UnitValue "nullable"
        decimal IssuedQty
        decimal ReceivedQty "nullable until received"
    }
    KitchenStock {
        uuid KitchenId PK,FK
        uuid ProductId PK "ext"
        uuid SourceBatchId PK "ext inv.ProductBatches"
        uuid WarehouseId PK "ext; R6 so stock from two warehouses never merges"
        string BatchNumber
        date ExpiryDate "nullable; expired = not usable"
        decimal UnitValue "nullable"
        decimal Quantity "CHECK >= 0; written only by KitchenStockEngine"
    }
    KitchenStockTransactions {
        uuid Id PK
        uuid KitchenId FK
        uuid ProductId "ext"
        uuid SourceBatchId "ext"
        uuid WarehouseId "ext"
        decimal Quantity "signed"
        byte Type "Received, TransitLoss, Consumed, WrittenOff, Returned, Reversal"
        date Date
        string SourceDocType
        uuid SourceDocId
        uuid EmployeeId "ext hr, not null"
    }
    MaterialWriteOffs {
        uuid Id PK
        string Number UK "KMW_"
        uuid KitchenId FK
        byte Reason "Expired, Spoiled, Damaged, Other"
        byte Status "Draft, Confirmed, Cancelled"
        uuid ConfirmedByEmployeeId "ext hr"
    }
    MaterialWriteOffLines {
        uuid Id PK
        uuid WriteOffId FK
        uuid ProductId "ext"
        uuid SourceBatchId "ext"
        uuid WarehouseId "ext"
        decimal Quantity
    }
    KitchenMaterialReturns {
        uuid Id PK
        string Number UK "KRT_"
        uuid KitchenId FK
        byte Status "Draft, Confirmed, Cancelled"
    }
    KitchenMaterialReturnLines {
        uuid Id PK
        uuid ReturnId FK
        uuid ProductId "ext"
        uuid SourceBatchId "ext"
        uuid WarehouseId "ext; back to the source warehouse"
        decimal Quantity "cap = that KitchenStock row"
    }
    MaterialRequests ||--|{ MaterialRequestLines : lines
    MaterialRequests |o--o{ KitchenDeliveries : "fulfilled by"
    KitchenDeliveries ||--|{ KitchenDeliveryLines : lines
    KitchenDeliveryLines }o..|| KitchenStock : "receive adds to"
    KitchenStock ||--o{ KitchenStockTransactions : "every change logged"
    MaterialWriteOffs ||--|{ MaterialWriteOffLines : lines
    MaterialWriteOffLines }o..|| KitchenStock : "deducts"
    KitchenMaterialReturns ||--|{ KitchenMaterialReturnLines : lines
    KitchenMaterialReturnLines }o..|| KitchenStock : "deducts"
```

- `KitchenStockTransactions` is **insert-only**: `REVOKE UPDATE, DELETE` plus a `BEFORE UPDATE OR DELETE` trigger, the same as `inv`.
- Dotted lines (`..`) are logical links through the composite stock key, not foreign keys.

---

## 4. Production: plan → orders → consumption → meal batch

```mermaid
erDiagram
    ProductionPlans {
        uuid Id PK
        string Number UK "KPL_"
        uuid KitchenId FK
        date PlanDate
        byte Status "Draft 1, Approved 2, Closed 3 (auto-closed when all orders produced/cancelled)"
        byte Origin "KS PlanOrigin: Manual 1, QuickRequest 2 (meal production request)"
        uuid PurchaseOrderId "KS ext inv.PurchaseOrders, nullable"
    }
    ProductionPlanLines {
        uuid Id PK
        uuid PlanId FK
        uuid MealId FK
        int PlannedServings "> 0"
    }
    ProductionOrders {
        uuid Id PK
        string Number UK "KPO_"
        uuid KitchenId FK
        uuid MealId FK
        uuid PlanLineId FK "nullable (manual order); one live order per line"
        int Servings
        date ProductionDate "set at produce"
        byte Status "Draft 1, Produced 2, Cancelled 3, KW AwaitingMaterials 4, KW Ready 5, KW MaterialsRejected 6, KS AwaitingPurchase 7"
        uuid PurchaseOrderId "KS ext inv.PurchaseOrders, nullable"
        uuid SponsorSupplierId "KS ext sup.Suppliers; copied from meal, overridable"
        decimal TotalCost "valued lots only (accounting deferred)"
        decimal ValuedQty
        decimal UnvaluedQty
        decimal EstimatedUnvaluedValue "SE F7: E4 estimate of the unvalued consumption, taken at produce"
        decimal EstimatedFullCost "SE F7: TotalCost + EstimatedUnvaluedValue, taken at produce"
    }
    ProductionOrderLines {
        uuid Id PK
        uuid OrderId FK
        uuid ProductId "ext"
        decimal PlannedQty "from recipe"
        decimal ActualQty "editable while open"
    }
    ProductionConsumption {
        uuid Id PK
        uuid OrderId FK
        uuid ProductId "ext"
        uuid SourceBatchId "ext"
        uuid WarehouseId "ext"
        decimal Quantity "FEFO over non-expired KitchenStock"
        decimal UnitValue "nullable = unvalued donation"
        decimal EstimatedUnitValue "FIX-2: E4 estimate frozen at produce (unvalued rows)"
        byte EstimateSource "FIX-2: 1 catalogue, 2 last receipt, 3 none; null = valued"
    }
    MealBatches {
        uuid Id PK
        uuid KitchenId FK
        uuid MealId FK
        uuid ProductionOrderId FK,UK "one batch per order"
        timestamptz ProducedAtUtc
        timestamptz UseByUtc "ProducedAt + ShelfLifeHours"
        int ProducedQty
        int RemainingQty "CHECK >= 0"
        decimal UnitCost "nullable"
        bool IsPartiallyValued
        uuid SponsorSupplierId "KS ext; copied from the order"
    }
    ProductionPlans ||--|{ ProductionPlanLines : lines
    ProductionPlanLines |o--o{ ProductionOrders : "generates / release"
    ProductionPlans |o--o{ MaterialRequests : "SourcePlanId"
    MaterialRequests ||--o{ ProductionOrderRequests : "SE links (replaces KW MaterialRequestId)"
    ProductionOrders ||--o{ ProductionOrderRequests : ""
    ProductionOrders ||--o{ ProductionOrderStatusHistory : ""
    ProductionOrders ||--o{ ProductionOrderPurchaseShares : "FIX-2 share of the PO"
    ProductionOrderPurchaseShares {
        uuid Id PK
        uuid ProductionOrderId FK "UK (order, PO, product)"
        uuid PurchaseOrderId "ext inv.PurchaseOrders"
        uuid ProductId "ext"
        decimal MissingQty "numeric(18,3) >= 0; pro-rata, remainder on the last order; a row per order, 0 included (FIX-4)"
    }
    ProductionOrderRequests {
        uuid Id PK
        uuid ProductionOrderId FK "UK (ProductionOrderId, MaterialRequestId)"
        uuid MaterialRequestId FK
        bool IsActive "false = superseded by a re-request"
    }
    ProductionOrderStatusHistory {
        uuid Id PK
        uuid OrderId FK
        byte FromStatus "null = created / migrated"
        byte ToStatus
        timestamptz AtUtc
        uuid EmployeeId "ext hr; null = system (readiness, top-up)"
        string Note "insert-only (trigger)"
    }
    ProductionOrders ||--|{ ProductionOrderLines : lines
    ProductionOrders ||--o{ ProductionConsumption : "produce"
    ProductionOrders ||--o| MealBatches : "produce creates"
    MaterialRequests {
        uuid Id PK
        string Number "KMR_"
    }
```

**Order status paths:**
- **Manual order:** Draft → Produced.
- **KW, from a plan:** AwaitingMaterials → Ready → Produced. A rejected request takes the order to MaterialsRejected; re-request returns it to AwaitingMaterials.
- **KS, something missing:** AwaitingPurchase → (PO received, then «إرسال طلب للمخزن») AwaitingMaterials → Ready → Produced.
- **Cancel** is allowed from any open state.

---

## 5. Meals out: distribution, allocation, waste, ledger

```mermaid
erDiagram
    MealDistributions {
        uuid Id PK
        string Number UK "KMD_"
        uuid KitchenId FK
        date Date
        byte Mode "Beneficiaries 1, Bulk 2"
        string RecipientNote "required for Bulk (CHECK)"
        byte Status "Draft, Confirmed, Cancelled"
    }
    MealDistributionLines {
        uuid Id PK
        uuid DistributionId FK
        uuid MealId FK
        int Quantity "whole servings"
        uuid BeneficiaryId "ext ben.Beneficiaries; required iff Mode=Beneficiaries (CHECK)"
    }
    MealDistributionAllocations {
        uuid LineId PK,FK
        uuid MealBatchId PK,FK
        int Quantity "FEFO by UseByUtc, expired excluded"
    }
    MealWaste {
        uuid Id PK
        string Number UK "KMX_"
        uuid KitchenId FK
        uuid MealBatchId FK
        int Quantity "whole servings"
        byte Reason "Expired, Spoiled, Leftover, Other"
        string Notes
        uuid EmployeeId "ext hr; NULL = expiry job (R2)"
    }
    MealTransactions {
        uuid Id PK
        uuid MealBatchId FK
        int Quantity "signed"
        byte Type "Produced, Distributed, Wasted"
        timestamptz OccurredAtUtc
        string SourceDocType
        uuid SourceDocId
        uuid EmployeeId "nullable only when Type=Wasted (CHECK, R2)"
    }
    MealBatches {
        uuid Id PK
        int RemainingQty
        timestamptz UseByUtc
    }
    MealDistributions ||--|{ MealDistributionLines : lines
    MealDistributionLines ||--o{ MealDistributionAllocations : "split over batches"
    MealBatches ||--o{ MealDistributionAllocations : "drawn from"
    MealBatches ||--o{ MealWaste : "wasted"
    MealBatches ||--o{ MealTransactions : "every change logged"
```

- `MealTransactions` is insert-only, like the stock ledger.
- The expiry job (`MealExpiryWriteOffJob`) writes `MealWaste` with reason Expired and a null employee, one batch per transaction (R8).

---

## 6. Cross-module references (bare Guids, no foreign keys)

```mermaid
erDiagram
    HR_Employees {
        uuid Id PK "ext hr"
    }
    INV_Products {
        uuid Id PK "ext inv"
    }
    INV_ProductBatches {
        uuid Id PK "ext inv; SupplierId"
    }
    INV_Warehouses {
        uuid Id PK "ext inv"
        uuid KitchenId "KS: non-null = kitchen store"
    }
    INV_StockReceipts {
        uuid SeasonId "SE ext kit.Seasons, bare; set for a kitchen-store receipt"
    }
    INV_KitchenIssues {
        uuid Id PK "ext inv; KitchenId, RequestId (bare)"
    }
    INV_PurchaseOrders {
        uuid Id PK "KS ext inv; pre-assigned by the kitchen (P13); PO_ number; WarehouseId = the store"
        uuid SourceKitchenId "KS, nullable; also SourcePlanId, SourceProductionOrderId, SourceMealId, Servings"
        byte Source "KS Manual 1, KitchenMealCheck 2, KitchenPlanRelease 3"
        uuid SeasonId "SE bare kit.Seasons; kitchen store or kitchen-raised"
        decimal EstimatedUnitCost "SE-A3 on each PurchaseOrderLine: the E4 estimate at line creation (read-only)"
    }
    INV_Receipts {
        uuid PurchaseOrderId "KS ext, nullable; counts towards the PO lines at confirm"
    }
    SUP_Suppliers {
        uuid Id PK "ext sup (vendors and donors)"
    }
    BEN_Beneficiaries {
        uuid Id PK "ext ben"
    }
    Kitchens ||--o{ KitchenStaff : ""
    KitchenStaff }o..|| HR_Employees : EmployeeId
    RecipeIngredients }o..|| INV_Products : ProductId
    KitchenStock }o..|| INV_ProductBatches : SourceBatchId
    KitchenStock }o..|| INV_Warehouses : WarehouseId
    KitchenDeliveries |o..|| INV_KitchenIssues : SourceIssueId
    INV_KitchenIssues }o..o| MaterialRequests : RequestId
    INV_Warehouses }o..o| Kitchens : "KS KitchenId"
    Meals }o..o| SUP_Suppliers : "KS SponsorSupplierId"
    ProductionOrders }o..o| INV_PurchaseOrders : "KS PurchaseOrderId"
    ProductionPlans }o..o| INV_PurchaseOrders : "KS PurchaseOrderId"
    INV_Receipts }o..o| INV_PurchaseOrders : "KS PurchaseOrderId"
    MealDistributionLines }o..o| BEN_Beneficiaries : BeneficiaryId
```

**How the modules talk:**

| Direction | Mechanism | Payload / purpose |
|---|---|---|
| Inventory → Kitchen | outbox `MaterialsIssuedToKitchen` | creates `KitchenDeliveries` and adds `IssuedQty` |
| Kitchen → Inventory | outbox `MaterialsReturnedFromKitchen` | creates the inventory return receipt |
| Kitchen → Inventory | KS outbox `KitchenPurchaseRequested` | Draft PO with the pre-assigned Id |
| Kitchen → Inventory | SE outbox `KitchenSeasonClosed` / `KitchenSeasonActivated` | deactivates / reactivates the kitchen's store(s) |
| Inventory → Kitchen | KS outbox `PurchaseOrderReceived` | published per confirmed (or cancelled) receipt linked to a PO, with its status. Changes no kitchen status (D7); the overview counts are computed on read, so KS-A2 has no Kitchen handler for it |
| Synchronous reads | contracts `IKitchenDirectory`, `IKitchenRequestReader`, `IEmployeeDirectory`, `ISupplierDirectory` | names, open requests, staff and sponsor lookups |
| Synchronous reads, KS | `IKitchenStoreStockReader` (+ `GetStoresAsync`), `IPurchaseOrderDirectory`, `IKitchenProductionReader`, `IKitchenContext`, `ILeaveDirectory` | store stock for the meal check, PO numbers on order DTOs, orders awaiting purchase on the store overview, kitchen scope (KS-A1 reused `IKitchenContext`; no separate `IKitchenScopeReader`), leave for the staff dashboard |

---

## 7. Verify against the code (prompt for Claude Code)

```
In accosiation_api (branch web-support-b1), read docs/KITCHEN-ERD.md, then compare it with the
Kitchen EF model: KitchenDbContextModelSnapshot.cs and the IEntityTypeConfiguration classes in
Kitchen.Infrastructure. Do not change code.

Report, table by table:
- missing tables and missing or renamed columns;
- wrong types, nullability, keys, unique indexes and CHECK constraints;
- enum values that differ, with their byte numbers.

Also confirm `\dt kit.*` = 25 on the dev database. Mark rows tagged KW/KS as "planned" if their
session isn't committed yet.

Then update docs/KITCHEN-ERD.md so it matches the code exactly, keeping the KW/KS marks for
anything still planned, and commit it as "docs: kitchen ERD verified against model". Don't push.
```
