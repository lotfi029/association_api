# Kitchen module: table dictionary (`kit` schema)

A companion to `KITCHEN-ERD.md`: one card per table. Each card answers four questions:
- **What** — what one row is.
- **Why** — the problem the table solves: why it exists and isn't a column somewhere else.
- **Purpose** — the job it does in the system.
- **Uses** — who writes it and who reads it: roles, screens, endpoints, jobs.

Marks:
- **KW** = added by the kitchen workflow session (KW-A).
- **KS** = added by the kitchen separation session (KS-A1/A2).
- **SE** = added by the kitchen seasons sessions (SE-A1..A3).
- **MC** = added by the meal costing sessions (MC-A1/A2).
- **FIX** = added by the KITCHEN-API-FIX sessions (FIX-1..3).
- **ext** = the id belongs to another module and is stored as a bare Guid, with no foreign key.

The 37 built tables (after FIX-2) fall into seven groups:

| # | Group | Tables |
|---|---|---|
| A | Setup | Kitchens, KitchenStaff, Meals, RecipeIngredients |
| B | Materials in | MaterialRequests, MaterialRequestLines, KitchenDeliveries, KitchenDeliveryLines |
| C | Kitchen stock | KitchenStock, KitchenStockTransactions, MaterialWriteOffs, MaterialWriteOffLines, KitchenMaterialReturns, KitchenMaterialReturnLines |
| D | Production | ProductionPlans, ProductionPlanLines, ProductionOrders, ProductionOrderLines, ProductionConsumption, MealBatches, ProductionOrderRequests (SE), ProductionOrderStatusHistory (SE), ProductionOrderPurchaseShares (FIX) |
| E | Meals out | MealTransactions, MealDistributions, MealDistributionLines, MealDistributionAllocations, MealWaste |
| S | Seasons (SE) | Seasons, SeasonSponsors, SeasonReportSnapshots |
| M | Costing (MC) | IngredientPrices, MealCostExtras, MealStandardCosts, ProductionOrderExtras, DonationQuotes, DonationQuoteLines |

---

## A. Setup

### A1. `Kitchens` (المطابخ)

**What:** one row per physical kitchen the association runs (المقر الرئيسي, فرع شبرا, a seasonal Ramadan kitchen…).

**Why:** everything in the module (stock, requests, orders, meals, staff) belongs to exactly one kitchen. Without this table there is no way to keep two kitchens' stock and documents apart, or to limit a user to their own kitchen.

**Purpose:**
- The root of the module.
- The unit of **scope**: a user sees and operates only the kitchens they are assigned to, unless they hold `ViewAll`/`OperateAll`.

**Uses:**
- **Written by:** KitchenManager or Admin on «المطابخ والطاقم» (create, rename, activate or deactivate). A kitchen is never deleted (BR-007), only deactivated.
- **Read by:** the kitchen scope selector in the header of every kitchen screen, and `KitchenScopeGuard` on every kitchen command.
- **Other modules:** Inventory reads it through `IKitchenDirectory` to show kitchen names on issues. KS: `Warehouse.KitchenId` points here to mark a kitchen store.
- **Columns:** `NameAr` is required. `NameEn` becomes optional and hidden (KS, Arabic-only). `IsActive` blocks new documents.

### A2. `KitchenStaff` (طاقم المطبخ)

**What:** a link row, "employee X works in kitchen Y, since date Z". The key is (KitchenId, EmployeeId), where EmployeeId is ext `hr.Employees`.

**Why:** an employee can work in more than one kitchen, and a kitchen has many staff: a many-to-many link. Storing it here, not in HR, keeps the kitchen module self-contained, and HR stays unaware of kitchens.

**Purpose:** it defines the **kitchen scope** of Cooks and KitchenManagers. The claims placed in the user's token come from these rows.

**Uses:**
- **Written by:** users with `Kitchen.Kitchens.AssignStaff`, on the kitchen drawer (assign or remove). A scope change reaches the token within about 15 minutes.
- **Read by:**
  - `KitchenScopeGuard`;
  - KS: `IKitchenScopeReader`, so Inventory can let kitchen staff operate their kitchen store;
  - KS: the **staff dashboard**, in HR «موظفو المطبخ» and Kitchen «لوحة طاقم المطبخ»;
  - KS: the «المطابخ» row in the HR employee drawer.
- **Names:** employee names come from `IEmployeeDirectory`, never stored here.

### A3. `Meals` (الوجبات)

**What:** one row per dish the kitchen can cook (كشري, شوربة عدس…). It is also the header of the recipe.

**Why:** plans, orders, cooked batches and distributions all refer to "which dish". The dish also carries two production rules that must be in one place:
- **YieldServings:** how many servings one recipe batch makes.
- **ShelfLifeHours:** how long cooked food stays safe.

**Purpose:** the menu catalogue. It gives the scaling basis for ingredient quantities and the use-by time of every cooked batch.

**Uses:**
- **Written by:** KitchenManager on «الوجبات والوصفات» (create, edit yield/shelf life, activate or deactivate). An inactive meal can't be planned or produced, but what was already cooked can still be distributed.
- **Read by:** plans, orders, meal batches, distributions, kitchen reports.
- **KS:** `SponsorSupplierId` (the donor or supplier who sponsors this dish) is the default sponsor copied to every production order. `Code` (`MEAL_0001`) is generated automatically.

### A4. `RecipeIngredients` (مكوّنات الوصفة)

**What:** one row per ingredient of a meal: "product P, Q units per one recipe batch". It is unique per (meal, product) while active.

**Why:** a meal has many ingredients, and ingredients are inventory products (ext `inv.Products`). Quantities are defined **per batch**, not per serving, so they stay exact. Units that don't allow fractions (كيس, علبة) must be whole.

**Purpose:** the recipe. Every quantity the kitchen needs is computed from it:

```
required(product) = ceil(servings ÷ YieldServings) × QuantityPerYield
```

**Uses:**
- **Written by:** KitchenManager in the meal drawer (add or remove an ingredient, change its quantity).
- **Read by:**
  - plan requirements (`/production-plans/{id}/requirements`) and the shortage request;
  - production order lines, created from it;
  - KS: the **meal availability check** (`/meals/{id}/availability`), which decides "request" or "purchase order".

---

## B. Materials in (kitchen ← warehouse)

### B1. `MaterialRequests` (طلبات المواد)

**What:** one document where the kitchen asks the warehouse for materials, numbered `KMR_000015`.

**Status:** Draft → Submitted → PartiallyIssued → Issued. It can also be Rejected, Cancelled, or Closed with what was issued.

**Why:** the kitchen doesn't take stock from the warehouse directly. It **asks**, and the storekeeper (or KS: the kitchen-store operator) **issues**. The request is the formal ask, and it tracks how much of it has been met.

**Purpose:** the demand side of the kitchen supply chain. `SourcePlanId` links it to the plan that produced it. **SE-A2:** `Purpose` says why it exists (Manual, Initial = the release's "from the store now" part, TopUp = the purchased quantities, ReRequest); `SourcePurchaseOrderId` names the PO a TopUp delivers; at most one live request per (plan, purpose, source PO).

**Uses:**
- **Written by:**
  - Cook or KitchenManager by hand;
  - automatically by «توليد طلب مواد للعجز» on a plan;
  - automatically by KW **plan release**, which creates and submits it in one step;
  - automatically by KS «إرسال طلب للمخزن».
  - Inventory can **reject** it, with a reason.
- **Read by:**
  - Inventory «طلبات المطابخ» (through `IKitchenRequestReader`);
  - KS «مخزن المطبخ» → open requests;
  - Readiness: production orders wait on it through `ProductionOrderRequests` (SE-A2; KW's single `ProductionOrders.MaterialRequestId` was moved there).

### B2. `MaterialRequestLines`

**What:** one product line of a request: RequestedQty and IssuedQty.

**Why:** a request lists several products, and each is fulfilled separately, possibly across several issues and warehouses.

**Purpose:** it tracks progress per product. `IssuedQty` is changed **only** by the `MaterialsIssuedToKitchen` inbox handler, so the kitchen can't fake fulfilment.

**Uses:**
- The request drawer (مطلوب / مصروف).
- The request status calculation: all issued → Issued; some → PartiallyIssued.
- KS `reservedReq`: the unissued remainder is reserved in the kitchen store, so the meal check doesn't count it twice.

### B3. `KitchenDeliveries` (الاستلام من المخزن)

**What:** one incoming shipment to the kitchen, created **automatically** when Inventory confirms a kitchen issue (`KIS_`). It is numbered `KDL_` and has status Pending → Received.

**Why:** issuing (warehouse side) and receiving (kitchen side) are two different events done by two different people. Goods can be short or damaged in transit. The kitchen must **confirm what actually arrived**; that is an owner decision, kept in KW.

**Purpose:** the handover point. Stock enters `KitchenStock` only when the delivery is received. A shortfall becomes a TransitLoss ledger row and needs a reason. `SourceIssueId` is unique, so a replayed event can't create two deliveries (idempotency).

**Uses:**
- **Written by:** the inbox handler creates it; Cook or KitchenManager receive it on «الاستلام من المخزن».
- **Read by:**
  - the nav badge `pendDel`;
  - KW readiness: an order becomes Ready only when no delivery for its request is still Pending;
  - "in transit" in shortage calculations (pending deliveries are subtracted, so nothing is ordered twice).

### B4. `KitchenDeliveryLines`

**What:** one batch line of a delivery: product, source batch, batch number, expiry, unit value, issued quantity, received quantity.

**Why:** the warehouse issues **specific batches** (FEFO). The kitchen needs to know each batch's expiry and value to cook safely and cost correctly.

**Purpose:** it carries batch identity from `inv` into `kit`, so traceability isn't broken.

**Uses:**
- The receive form (المصروف / المستلم per line).
- Receiving adds each line into `KitchenStock` under the same batch and warehouse.

---

## C. Kitchen stock

### C1. `KitchenStock` (مواد في المطبخ)

**What:** the current quantity of one product, from one source batch, from one source warehouse, in one kitchen. The key is (KitchenId, ProductId, SourceBatchId, WarehouseId); there is `CHECK (Quantity >= 0)`.

**Why:** received materials physically leave the warehouse and sit in the kitchen. They must be counted separately, per batch, because:
- expiry decides whether an item can be cooked;
- value decides cost;
- a return must go back to the same warehouse.

`WarehouseId` is part of the key (R6), so stock from two warehouses never merges.

**Purpose:** the kitchen's on-hand balance. It is written **only** by `KitchenStockEngine`, which uses conditional decrements, so the balance can't go negative under concurrency.

**Uses:**
- **Increased by:** delivery receive.
- **Decreased by:** produce (FEFO consumption), material write-off, material return.
- **Read by:**
  - «مواد في المطبخ»;
  - plan requirements (المتاح);
  - KW readiness (`kpoCovered`);
  - KS meal check (في المطبخ);
  - kitchen dashboard ("expired raw lots").

### C2. `KitchenStockTransactions` (سجل حركات المطبخ)

**What:** an **insert-only** ledger. One signed row per stock change: Received, TransitLoss, Consumed, WrittenOff, Returned, Reversal. Each row records the source document and the employee.

**Why:** a balance alone can't explain itself. Auditors, and the association itself, need to see **why** stock changed and who did it. Updates and deletes are blocked by `REVOKE` plus a trigger, the same as the inventory ledger.

**Purpose:** audit trail and history. Balances can be rebuilt from it.

**Uses:**
- Kitchen reports: consumption by period, material waste, returns.
- Investigating differences.
- The future accounting module (deferred) will read valuations from here.

### C3. `MaterialWriteOffs` (إتلاف المواد)

**What:** a document that removes spoiled, expired or damaged raw materials from kitchen stock. It is numbered `KMW_`, with status Draft → Confirmed (or Cancelled) and reason Expired / Spoiled / Damaged / Other.

**Why:** expired stock can't be cooked, but it still shows in the balance until it is written off. Removal must be a documented, confirmed act, never a silent edit.

**Purpose:** it keeps kitchen stock truthful and records loss reasons.

**Uses:**
- The Cook creates the draft.
- The KitchenManager confirms it (`Kitchen.MaterialWriteOffs.Confirm`).
- The dashboard card «مواد خام منتهية» links straight to it.
- The "material waste" report.

### C4. `MaterialWriteOffLines`

**What:** one kitchen-stock row (product + batch + warehouse) and the quantity to write off.

**Why:** a write-off can cover several batches, and each must point at an exact stock row.

**Purpose:** it tells the stock engine exactly what to decrement.

**Uses:** the write-off drawer's line form (picked from kitchen stock). Confirming decrements each row and writes WrittenOff ledger rows.

### C5. `KitchenMaterialReturns` (مرتجعات للمخزن)

**What:** a document returning unused raw materials from the kitchen to the warehouse. It is numbered `KRT_`, with status Draft → Confirmed (or Cancelled).

**Why:** kitchens receive more than they use (a cancelled plan, over-issue). Surplus should go back to stock for beneficiaries, not rot in the kitchen.

**Purpose:** the reverse flow of B3.

**Uses:**
- Confirming it deducts kitchen stock and publishes `MaterialsReturnedFromKitchen`.
- Inventory then gets a **return receipt** («مرتجعات المطبخ») that the storekeeper receives, with actual quantities.

### C6. `KitchenMaterialReturnLines`

**What:** product + batch + source warehouse + quantity to return.

**Why:** the goods must go back to the **same warehouse and batch** they came from. The key of the source stock row makes that automatic.

**Purpose:** the cap on a return is simply that stock row's quantity, so no history arithmetic is needed.

**Uses:** the return drawer's line form, then the return receipt on the inventory side.

---

## D. Production

**SE-A2 additions (cards below D6):** `ProductionOrderRequests` and `ProductionOrderStatusHistory`.


### D1. `ProductionPlans` (خطط الإنتاج)

**What:** a plan for one kitchen and date: "on the 25th cook 120 كشري and 180 شوربة عدس". It is numbered `KPL_`, with status Draft → Approved → Closed.

**Why:** cooking for hundreds of people is planned ahead. The plan is where the manager decides **what and how much**, and it is the basis for calculating material needs **before** cooking.

**Purpose:**
- Planning, and the source of requirements.
- **KW:** the plan is **released** in one step into production orders plus a submitted shortfall request.
- The plan **closes automatically** when all its orders are produced or cancelled.

**Uses:**
- «خطط الإنتاج»: create, add meals, approve, date edit while Draft.
- «من خطة إنتاج» on the production orders screen.
- The "planned vs produced" report.
- **KS:** `Origin = QuickRequest` for the one-line plans created by «إنتاج هذه الوجبة», shown as «طلب سريع». `PurchaseOrderId` is set when the release had to buy missing items.

### D2. `ProductionPlanLines`

**What:** one meal and its planned servings inside a plan.

**Why:** a plan cooks several dishes, and each becomes its own production order.

**Purpose:** it links the plan to its orders (`ProductionOrders.PlanLineId`), with one live order per line.

**Uses:**
- Plan drawer tabs: الخطة / الاحتياج / المخرجات.
- Release creates an order for each line that has no live order.

### D3. `ProductionOrders` (أوامر الإنتاج)

**What:** an instruction to cook one meal for N servings in one kitchen, numbered `KPO_`.

**Statuses:**

| Status | Value | Added by |
|---|---|---|
| Draft | 1 | built |
| Produced | 2 | built |
| Cancelled | 3 | built |
| AwaitingMaterials | 4 | KW |
| Ready | 5 | KW |
| MaterialsRejected | 6 | KW |
| AwaitingPurchase | 7 | KS |

**Why:** the plan says *what we intend*; the order is *what the cook executes*, with actual quantities, the actual date, cost, and the resulting meals. It also carries the **workflow state**: waiting for materials, ready, or waiting for a purchase.

**Purpose:** the execution unit of the kitchen.
- **«إنتاج»** consumes kitchen stock (FEFO, all or nothing) and creates a meal batch.
- It records `TotalCost`, `ValuedQty` and `UnvaluedQty`. Donated items without value are counted separately, and accounting is deferred.

**Uses:**
- «أوامر الإنتاج»: list, metrics, `readyPo` and KS `awaitPurchase` badges.
- The order drawer: flow, availability, produce, cancel, re-request, KS «إرسال طلب للمخزن».
- `MaterialRequestId` (KW) linked the order to the request it waited for - **moved to `ProductionOrderRequests` in SE-A2**.
- `EstimatedUnvaluedValue` / `EstimatedFullCost` (SE-A3, F7): the E4 estimate of the donated (unvalued) consumption and the full cost, taken at produce so R1 stays stable.
- `PurchaseOrderId` (KS) links it to the PO for missing items.
- `SponsorSupplierId` (KS) records who sponsors this cooking: copied from the meal, overridable.
- Reports: production cost, planned vs produced, KS meals by sponsor.

### D4. `ProductionOrderLines`

**What:** one ingredient of an order: PlannedQty (from the recipe) and ActualQty (what the cook will really use).

**Why:** the real kitchen differs from the recipe (a bit more oil, less onion). The cook adjusts before producing, and the plan-vs-actual difference is kept.

**Purpose:** it defines exactly what **produce** will consume.

**Uses:** the order drawer table (المخطط / الفعلي / المتاح), editable while the order is open. Produce checks availability against ActualQty.

### D5. `ProductionConsumption`

**What:** the FEFO result written at produce time: which kitchen-stock batches were consumed, how much from each, at what unit value.

**Why:** one ingredient line can be taken from several batches (oldest expiry first). Cost must be computed from the **actual batches** used, and valued and unvalued donations must be kept apart.

**Purpose:** traceability from a cooked batch back to raw batches (and back to the supplier or donor), plus the basis of the order's cost.

**Uses:**
- The produce handler writes it.
- Cost fields on the order.
- The consumption report.
- Future accounting.

**FIX-2 (B3):** an unvalued row also freezes, at produce, the E4 unit estimate it was priced at (`EstimatedUnitValue`) and
where it came from (`EstimateSource`: 1 catalogue, 2 last receipt, 3 none; null on a valued row), and the order keeps
its no-price count (`ProductionOrders.UnpricedCount`) - so R1's lines and MC 4b still add up to the frozen totals after a
price changes. Orders produced before FIX-2 have nulls and R1 falls back to the live estimate.

### D6. `MealBatches` (الوجبات الجاهزة)

**What:** the cooked food produced by one order: produced servings, **remaining** servings, produced-at and **use-by** time, unit cost. There is one batch per order (unique `ProductionOrderId`).

**Why:** cooked meals are a second kind of stock. They expire in hours, not months, and must be distributed or wasted. They need their own balance (`RemainingQty ≥ 0`) and a use-by countdown.

**Purpose:** the stock of ready meals, the thing that feeds beneficiaries. KS: `SponsorSupplierId` is copied from the order, so every distributed serving can be credited to its sponsor.

**Uses:**
- «الوجبات الجاهزة»: countdown, remaining, «صرف هذه الوجبات», «هدر».
- Kitchen dashboard: ready servings, expiring within 2 hours.
- Meal distribution FEFO allocation.
- The expiry job wastes whatever is left after use-by.
- KS "meals by sponsor" report.

---

### D7. `ProductionOrderRequests` (طلبات المواد المرتبطة بأمر الإنتاج) - SE

**What:** one link between a production order and a material request it waits on.

**Why:** an order can now wait on several requests - the release's Initial request (what the store had) and, once the
purchase order is received, a TopUp request (what was bought). KW's single `ProductionOrders.MaterialRequestId` could
hold only one; its values were copied here (and verified) before the column was dropped.

**Purpose:** readiness: an order is Ready only when **all** its active links point at Issued/Closed requests with no
pending delivery, its purchase order is no longer open, and kitchen stock covers its plan's group. A re-request
supersedes (deactivates) the link to the rejected request; nothing is deleted.

**Uses:** written by the release, the top-up (inbox), the fallback and re-request; read by readiness, the order
detail (`requests`), and R1 (SE-A3).

### D8. `ProductionOrderStatusHistory` (سجل حالات أمر الإنتاج) - SE

**What:** one row per status change of a production order: from, to, when, who (null = the system), note.

**Why:** "how long did it wait for materials? for the purchase?" - the order row keeps only the current status.

**Purpose:** the timeline of R1 (SE-A3). **Insert-only** (a trigger refuses UPDATE, DELETE and TRUNCATE). Written by
one domain-event handler for every change; the migration wrote one synthetic row per existing order (`migrated`).

**Uses:** R1's time section; audits of who released, produced or cancelled. FIX-2 (B4): an order whose only row is the
migrated one shows `timelineIncomplete` and no durations.

### D9. `ProductionOrderPurchaseShares` (حصة أمر الإنتاج من أمر الشراء) - FIX

**What:** one production order's share of one product of a purchase order (`MissingQty`, 18,3), unique per (order,
PO, product). `PurchaseOrderId` is ext (`inv.PurchaseOrders`).

**Why:** one release raises ONE purchase order for every order it targets. Showing the whole PO on each order's report and
dashboard row counted it N times.

**Purpose:** R1 §5 and the costing dashboard's money still needed show each order its own share (share ÷ PO line
quantity), so a plan's orders add up to the PO once. Written at release, pro-rata by each order's own requirement of the
product, the rounding remainder on the last order; the FIX2Costing migration backfilled older PO-linked orders with the
same rule (and checks the shares add up to each line). **FIX-4 (M3):** every target order gets a row, 0 included (an
order that needs none of a missing product gets a 0 share, so it shows none of the PO); the remainder is clamped at 0 and
any rounding overshoot comes off the largest share. Only a PO with **no share rows at all** (pre-FIX-2 data) falls back to
the whole PO, flagged `WholePurchaseOrder` (R1 and the plan report rows). The `FIX4ZeroShares` migration added the
missing 0 rows.

**Uses:** `PlanReleaseService` writes it; R1 (`ProductionReportBuilder`), the plan report and the costing dashboard
read it.

## E. Meals out

### E1. `MealTransactions` (سجل حركات الوجبات)

**What:** an **insert-only** ledger of meal-batch changes: Produced (+), Distributed (−), Wasted (−), each with its source document and employee. The employee may be null **only** for Wasted rows written by the system job (R2 CHECK).

**Why:** the same reason as the stock ledger. Every serving must be accounted for: made, given, or thrown away.

**Purpose:** audit of cooked food, and the source for meal reports.

**Uses:** reports (meal distributions, meal waste), reconciliation of `MealBatches.RemainingQty`.

### E2. `MealDistributions` (صرف الوجبات)

**What:** one handout of cooked meals, numbered `KMD_`, with status Draft → Confirmed (or Cancelled). There are two modes:
- **Beneficiaries:** each line names a registered beneficiary.
- **Bulk:** a group handout (for example "مائدة دار الرعاية"), described by `RecipientNote`.

**Why:** the association must prove **who received food**. Named beneficiaries give per-family history. Bulk covers events where names aren't taken. The mode rules are enforced by CHECK constraints.

**Purpose:** the outflow document for meals. Confirming it is all or nothing: every line is allocated, or nothing is deducted.

**Uses:**
- «صرف الوجبات» (the Cook creates and confirms).
- `draftKmd` badge.
- The "meal distributions" report.
- There is no reversal of a confirmed distribution (known gap F11).

### E3. `MealDistributionLines`

**What:** meal + whole servings (+ `BeneficiaryId`, ext `ben.Beneficiaries`, in Beneficiaries mode).

**Why:** one handout can serve many families and several dishes.

**Purpose:** it states the demand to be allocated from batches, and records who got what.

**Uses:**
- The drawer line form (beneficiary picked through the kitchen lookup, so the Cook needs no inventory permissions).
- The beneficiary must be active at confirm.

### E4. `MealDistributionAllocations`

**What:** "line L took Q servings from batch B". The key is (LineId, MealBatchId).

**Why:** one line can be served from several batches: the one expiring soonest first, skipping expired ones. The link must be kept to know exactly which batch fed whom.

**Purpose:** it records FEFO by `UseByUtc` at confirm time, and gives full traceability (beneficiary → cooked batch → raw batches → donor).

**Uses:**
- Written on confirm.
- Shown in the drawer section «التخصيص».
- Used by the batch drawer to compute "صُرف".

### E5. `MealWaste` (هدر الوجبات)

**What:** servings thrown away from a batch, numbered `KMX_`, with reason Expired / Spoiled / Leftover / Other. It is confirmed as soon as it is created.

**Why:** leftovers and spoiled food are normal, and must be recorded, not hidden. Expired batches are wasted **automatically** by `MealExpiryWriteOffJob`, with a null employee meaning "the system".

**Purpose:** it closes the loop on cooked food (made = distributed + wasted + remaining), and measures kitchen efficiency.

**Uses:**
- «هدر الوجبات» and the batch drawer «تسجيل هدر» (whole servings only).
- The expiry job, one batch per transaction (R8).
- The "meal waste" report and dashboard "expired, not yet wasted".

---

## S. Seasons (SE)

### S1. `Seasons` (المواسم)

**What:** one working period of one kitchen, numbered `SEA_0001` (for example «موسم رمضان ١٤٤٨»): name, planned start
and end, status Planned → Active → Closed, and who closed it, when, and why.

**Why:** a kitchen runs for a season and then stops (FR4). Without a season row there is no way to say which plans,
orders, requests and meals belong to Ramadan 2026 rather than Ramadan 2027, to stop new documents once the season
is over, or to report to the season's sponsors.

**Purpose:**
- **At most one Active season per kitchen** (a partial unique index).
- **E3:** every new kitchen document is stamped with the kitchen's Active season; with none, creating one is
  409 `Season.NoActiveSeason`. Reads and history stay open.
- **Activate** reactivates the kitchen and its store. **Close** is allowed only when the close check is empty (open
  orders, requests, pending deliveries and return receipts, draft write-offs/returns/distributions, open POs, stock
  left in the kitchen or its store, meals left) and deactivates the kitchen and its store. Staff rows are kept.

**Uses:**
- **Written by:** KitchenManager or Admin (`Kitchen.Seasons.Manage`) at `/api/kitchen/seasons`: create, edit
  (Planned), activate, close-check, close.
- **Read by:** Cook, KitchenManager, InventoryManager (`Kitchen.Seasons.View`); Inventory through
  `IKitchenSeasonReader` to stamp kitchen-store receipts and POs.
- **Backfill (SE-A1):** one «موسم سابق» per kitchen that existed before seasons - Active for an active kitchen,
  Closed ('migrated') otherwise - and every historic document header points at it.
- **Columns:** `SeasonId` (SE) on `ProductionPlans`, `ProductionOrders`, `MaterialRequests`, `KitchenDeliveries`,
  `MaterialWriteOffs`, `KitchenMaterialReturns`, `MealBatches`, `MealDistributions`, `MealWaste`, and (bare) on
  `inv.PurchaseOrders` / `inv.StockReceipts`.

### S2. `SeasonSponsors` (داعمو الموسم)

**What:** a declared supporter of a whole season (E5c): a supplier or donor, a role (Main, Meals, InKind, Cash,
Other), a free-text contribution («تمويل وجبات الإفطار للأسبوع الأول»), an optional pledged amount, notes.

**Why:** some support isn't tied to one meal or one receipt - a title sponsor, a cash pledge, volunteers. R2 (the
season sponsor report) must thank them too, and meal sponsors (KS) and in-kind donors can't express that.

**Purpose:** the third sponsor source of R2, alongside the meal/order sponsor and the in-kind donors. Unique per
(season, supplier, role). `PledgedAmount` is informational only (accounting is deferred).

**Uses:** CRUD at `/api/kitchen/seasons/{id}/sponsors` (add, edit, deactivate - never deleted); read by R2 (declared
roles and pledges in each sponsor's block and letter).

### S3. `SeasonReportSnapshots` (تقارير المواسم المُجمَّدة)

**What:** the R2 season sponsor report as it stood when the season closed: one `Summary` row (the whole report, JSON)
and one `Sponsor` row per sponsor block.

**Why:** a thank-you letter already sent must not change when a sponsor is renamed or a catalogue price moves later.

**Purpose:** written once, in the close transaction (F9). After close the report endpoint reads only this; `?live=true`
(Admin) recomputes for comparison.

**Uses:** `GET /api/kitchen/reports/season/{id}` and `…/sponsor/{supplierId}` (the letter).

---
## M. Meal costing (MC)

### M1. `IngredientPrices` (أسعار المكوّنات)

**What:** a manual price per product unit from an effective date. **Why:** donors ask what a meal costs; receipts often
carry no value (donations), so the kitchen keeps its own list. **Purpose:** the first price source of the one calculator;
the price on a date is the latest active row on or before it (history kept, nothing deleted). **Uses:** «أسعار المكوّنات»
(`Kitchen.Costing.Manage`); read by the calculator, R1 4b, quotes and the dashboard.

**FIX-2 (B7):** one **active** row per (product, kitchen, effective date) - unique filtered index
`UX_IngredientPrices_Active` (`WHERE "IsActive"`, NULLS NOT DISTINCT, PostgreSQL 15+). A price row's amount and date
never change: a correction is a new row and the old one is deactivated (`PUT` changes notes and the active flag only).
The migration deactivates older duplicates first (none on the dev database).

### M2. `MealCostExtras` (مصروفات الوجبة)

**What:** a non-ingredient cost of a meal - per meal (packaging, bread) or per batch (gas). **Purpose:** part of the
standard cost and prefilled into every new order's extras. **Uses:** the meal drawer's «التكلفة» tab.

### M3. `MealStandardCosts` (سجل التكلفة المعيارية)

**What:** the meal's standard cost (per meal first, per batch) written each time a price, the recipe or the extras
change. **Why:** reports compare a produced order against the standard that was valid then, not today's. **Uses:** R1 4b
"vs standard", the meal's snapshot history.

### M4. `ProductionOrderExtras` (مصروفات أمر الإنتاج)

**What:** the extras actually spent on one order, prefilled at creation (per-meal × the servings the batches make,
per-batch × batches). **Purpose:** part of the actual cost per meal (R1 4b); editable while the order is open or up to
7 days after produce. **Uses:** the order drawer; R1; the dashboard (MC-A2).

### M5. `DonationQuotes` (عروض التبرع بالوجبات)

**What:** what N meals of a meal cost a donor, in money, ingredients or a mix; `DQ_000001`. **Why:** donors fund a
number of meals and want a price first (C4). **Purpose:** Draft → Sent → Accepted (agreed amount, donor linked or created
in Suppliers, matched on phone) → Converted into a KS production request with the donor as sponsor; or Declined;
Expired is computed on read. Informational only (C5). **Uses:** «خدمة التبرع بالوجبات»; R1 4c; the R2 donor block; the
costing dashboard.

### M6. `DonationQuoteLines`

**What:** the calculator's lines at quote time - per meal and × servings, price source, and whether the donor brings the
line in kind. **Why:** a printed quote must never change when prices move later. **Purpose:** the quote's snapshot (a
Draft's lines are replaced when it is edited; once Sent they never change).

---
## F. Related tables outside `kit` that the kitchen depends on

| Table | Module | What / why | Kitchen use |
|---|---|---|---|
| `KitchenIssues` + `KitchenIssueItems` | inv | The warehouse document that issues batches to a kitchen, against a request. | Confirming it creates the `KitchenDelivery`. **KS:** it must come from the kitchen's own store when the kitchen has one. |
| `Warehouses.KitchenId` | inv, **KS** | Marks a warehouse as the **kitchen store** (مخزن المطبخ), separate from the main inventory. | The kitchen store dashboard, in both modules. Managed from kitchen, inventory or both (`KitchenStoreManagedFrom`). |
| `PurchaseOrders` + `PurchaseOrderLines` | inv, **KS** (SE-A3: `PurchaseOrderLines.EstimatedUnitCost`, the E4 estimate at creation) | Missing ingredients to buy, quantities only (no prices until accounting). `PO_000001` numbering; status Draft 1 / Sent 2 / PartiallyReceived 3 / Received 4 / Cancelled 5; one line per product; `ReceivedQuantity` counts linked receipts. | Created from the meal check or plan release (Inventory's inbox handler, with the Id the kitchen pre-assigned). A receipt linked by `Receipts.PurchaseOrderId` counts towards it; receiving it fills the kitchen store; then «إرسال طلب للمخزن» (`request-materials`). |
| `hr.Employees`, `hr` leaves | hr | People and approved leave. | Staff names and "on leave today" on the staff dashboard. |
| `sup.Suppliers` | sup | Vendors and donors. | KS meal and order sponsor; PO supplier. |
| `ben.Beneficiaries` | ben | Registered families. | Meal distribution lines. |

---

## G. Life of one serving (how the tables work together)

1. `Meals` + `RecipeIngredients` define the dish.
2. A `ProductionPlans` line asks for 600 servings, and the needs are computed from the recipe.
3. The needs are compared with `KitchenStock`, minus what's in transit (pending `KitchenDeliveries`).
4. KS: the remaining need is checked against the kitchen store.
   - If something is missing, an inventory `PurchaseOrders` is created and the `ProductionOrders` goes to AwaitingPurchase.
   - If everything is there, a `MaterialRequests` is submitted.
5. The warehouse or kitchen store issues it (`KitchenIssues`), which creates `KitchenDeliveries` → received → `KitchenStock` (+), logged in `KitchenStockTransactions`.
6. The order becomes Ready. **«إنتاج»** consumes `KitchenStock` through `ProductionConsumption` and creates a `MealBatches` row (+ `MealTransactions` Produced), carrying the sponsor.
7. `MealDistributions` → lines → `MealDistributionAllocations` take servings from the batch (Distributed).
8. Whatever is left after use-by becomes `MealWaste` (Wasted), and the plan closes.
