# Kitchen module: code review against BRD v1.4

**Date:** 2026-11-14
**Code reviewed:** `accosiation_api`, branch `master`, local clone at `D:\Freelance\Association\repos\accosiation_api` (last `git pull` 13 Nov 2026, 10:10).
**Why not GitHub directly:** this session has no access to `lotfi029/association_api` on GitHub. The local clone was read instead. Anything pushed after 13 Nov 10:10 (for example the Inventory V3 branches) is **not** in this review. The implementation plan's phase K0 re-checks this against GitHub.
**Read:** all of `Kitchen.Domain`, `Kitchen.Contracts`, every endpoint file, the infrastructure services, the model snapshot (33 tables), and the Kitchen sections of `CLAUDE.md` and `PROGRESS.md`.

---

## 1. What exists today

| Area | In code | Size |
|---|---|---|
| Tables (`kit`) | 33 | Kitchens, Staff, Meals, RecipeIngredients, Seasons (+Sponsors, Snapshots), ProductionPlans (+Lines), ProductionOrders (+Lines, Consumption, StatusHistory, Requests, PurchaseShares), ProductionExtras (+History), MaterialRequests (+Lines), KitchenDeliveries (+Lines), **KitchenStock (+Transactions)**, MaterialWriteOffs (+Lines), KitchenMaterialReturns (+Lines), MealBatches, MealTransactions, MealWaste, MealDistributions (+Lines, Allocations) |
| Routes | ~130 | 23 endpoint files |
| Permissions | 53 | `KitchenPermissions` (13 groups) |
| Integration events | 5 kitchen-owned + 2 consumed | `MaterialsIssuedToKitchen`, `MaterialsReturnedFromKitchen`, `KitchenPurchaseRequested`, `KitchenSeasonClosed/Activated`; consumes `PurchaseOrderReceived/Cancelled` |
| Jobs | 1 | `MealExpiryWriteOffJob` |
| Inventory dependency | **INV2** (stock entries, batches, FEFO) | Inventory V3 is **not** in this clone |

---

## 2. Findings that decide the plan

| # | Finding | Evidence | Effect on the plan |
|---|---|---|---|
| F1 | **Two stocks for one kitchen.** The kitchen store is an Inventory warehouse (`Warehouses.KitchenId`, KS-A1), and the kitchen *also* keeps its own batch-level stock in `kit.KitchenStock` + `KitchenStockTransactions`, filled by `KitchenDeliveries` from Inventory issues. | `KitchenStock.cs` (`SourceBatchId`, `ExpiryDate`, `UnitValue`), `KitchenAvailability` ("in kitchen = KitchenStock; in store = IKitchenStoreStockReader") | K1 (raw materials only in the V3 ledger) **removes** `KitchenStock`, `KitchenStockTransactions`, `KitchenDeliveries`. The kitchen store warehouse becomes the only kitchen stock. |
| F2 | **Raw stock is batch + expiry based** (FEFO on `SourceBatchId`, expiry checks in readiness). Inventory V3 removed batches and expiry. | `ProductionConsumption.SourceBatchId`, `KitchenFreeStock` ("not expired as of max(today, plan date)") | Consumption is valued at the V3 **moving-average rate**. Every batch/expiry rule on raw materials goes. Meal batches (cooked food) keep their expiry. |
| F3 | **Production is one step.** An order is produced once, all or nothing, and can never be reversed (D-KIT-19). | `ProductionOrder.Produce(...)`, `ProductionOrderStatus` has no partial state | New: **production runs** (`KRN_`), partial production, line card, reversal of a run. |
| F4 | **Planning is a daily plan**, not seasonal. `ProductionPlan` has `PlanDate` + lines (meal × servings); the "production request" is a one-line plan (`PlanOrigin.QuickRequest`). | `ProductionPlan.cs`, `PlanOrigin.cs`, `PlanReleaseService` (16 KB) | Replaced by **Meal plans + Operational plans** (seasonal) and a real **Production request** with lines. `PlanReleaseService`, `PlanShortageCalculator`, `ReadinessService` are rewritten, not patched. |
| F5 | **The sponsor is on the meal** and copied to orders and batches. | `Meal.SponsorSupplierId` (KS-A2 P1/D5) | D2: remove it from the meal; the sponsor is on the request and its lines. |
| F6 | **The season is stamped automatically** from the kitchen's Active season at save time. | `KitchenDbContext.SaveChangesAsync` → `SeasonStamping`, `ISeasonStamped.SeasonId` nullable | BRD: kitchen and season are **mandatory and chosen** on the request. Keep the stamping as the default, but make `SeasonId` **non-null** on new tables and validate it. |
| F7 | **No delete anywhere**, except draft lines and staff links (BR-007, "no hard deletes"). | `CLAUDE.md` rules, `MapDelete` only on `/lines/{id}`, `/staff/{id}`, `/ingredients/{id}` | D8: delete for every kitchen record. Needs a **written exception to BR-007** for the Kitchen module, and a delete engine (§4). |
| F8 | **Cross-module writes are events only** ("never a direct call"). Kitchen gets stock by Inventory issuing it (event), and returns it by event. | `CLAUDE.md` Rules, `MaterialsIssuedToKitchenHandler` | A production run must deduct stock **all or nothing, in the same transaction**. With K1 that is a write into `inv`. This needs a **narrow, written exception** (one Inventory contract, shared transaction). See plan §3 ADR-KV2-1. |
| F9 | Recipes are **per batch** (`Meal.YieldServings`, `RecipeRequirement` = ceil(servings ÷ yield)). | `RecipeRequirement.cs` | Keep both modes: per meal (yield = 1) and per batch. Add **recipe versions** (frozen once used). |
| F10 | Extras (FR-017) are complete and heavy (~25 files): preview, approval limit, purchase inbox, reduce, badge. | `Features/Extras`, `Infrastructure/Extras` | **Keep the rules**, re-point them from "order" to "line" and from kitchen stock to the V3 kitchen store. |
| F11 | Season close check, R1 (per order) and R2 (season sponsors, frozen snapshot) reports exist and work. | `SeasonCloseCheckBuilder`, `ProductionReportBuilder`, `SeasonReportBuilder` | Keep, re-source from the new tables. R1 becomes the **line card**. |
| F12 | Meal side is solid: batches, FEFO allocator, expiry job, waste, distributions (Beneficiaries / Bulk). | `MealBatchAllocator`, `MealExpiryWriteOffJob` | Keep. Add: one batch per **run**, batch number, **Destination** mode (K6), cancel-after-dispatch reversal (R10). |
| F13 | Kitchen data holds **old product ids** (recipes, requests, consumption). Inventory V3 resets items, so those ids dangle (INV3 plan §2). | INV3 plan §2, last row | The kitchen data needs a reset too (plan §5). |
| F14 | The outbox has **no retry ceiling**, and event types are resolved by assembly-qualified name. | `CLAUDE.md` K0 corrections | Old kitchen event types are **kept as types** (even unused) so old outbox rows never block the sweep. Never rename or move them. |
| F15 | `xmin` concurrency, `KitchenReadinessLock`, row locks and the AMS0002 scope analyzer are used consistently. | `Access/KitchenRowLock.cs`, `check-readiness-lock.mjs` | Keep the pattern: every handler that changes a line's stock takes the kitchen lock first. |

## 3. What is kept, changed, replaced

| Keep as is | Change | Replace | Remove |
|---|---|---|---|
| Kitchens, KitchenStaff, scope guard, permissions pattern | Meals (− sponsor, + category, + recipe versions) | ProductionPlans → **SeasonMealPlans + OperationalPlans** | `KitchenStock`, `KitchenStockTransactions` |
| Seasons, SeasonSponsors, SeasonReportSnapshots | ProductionOrders → **ProductionLines** (+ request, plan, runs, frozen estimates) | Produce → **ProductionRuns** | `KitchenDeliveries` (+Lines) |
| MealTransactions, MealBatchAllocator, expiry job | MaterialRequests (→ creates a V3 transfer request) | KitchenMaterialReturns → **V3 transfer** with line ref | `ProductionOrderPurchaseShares` (PO links move to the line) |
| Extras rules (FR-017) | MealBatches (+ run, number) | MaterialWriteOffs → kitchen doc that posts a **V3 SA** | `ProductionOrderRequests` (replaced by line ↔ request link) |
| Reports R1/R2 builders (re-sourced) | MealDistributions (+ Destination mode, reversal) | | `PlanOrigin`, `ConsumptionEstimateSource` batch logic |

## 4. Risks

| Risk | Mitigation |
|---|---|
| Inventory V3 not merged when the kitchen work starts | K0 stops if `master` on GitHub has no V3 (`StockDocuments` table, `INV3-KITCHEN-DEFERRED` markers). |
| The shared-transaction exception (F8) is new to the codebase | One contract, one implementation, proved in K0 with a throw-away route before any feature uses it. |
| Delete-everything breaks history and Finance links | Inventory ledger rows are never deleted: kitchen delete **cancels** the V3 documents (exact reversal). Every delete is logged with a full snapshot. Finance links are checked by a blocker probe. |
| ~130 routes change shape; the web app breaks | API first; web in a second plan. Old routes return `410 Gone` with the new route in the body until the web catches up. |
