# Plan: FIX-5, replace the costing module with "cost of one meal in a batch"

**Owner decisions (2026-09-28):**
1. **Remove** the cost dashboard, the ingredient price list, meal extras, standard costs, order extras and the whole donation-quote service.
2. **Keep only:** the cost of **one serving** (one yield meal) of a batch. It is computed from that batch's ingredients (quantities and money), then divided by the number of servings, so the numbers can be analysed.
3. **Where the money comes from:** receipt values now. It will come from the **accounting module** later, so it goes behind a replaceable interface.
4. **Editable:** the batch money is calculated from the ingredients, but a manager can edit (override) that number. The per-meal figures then use the edited value.
5. **Old data:** drop the costing tables, after a backup.

**How it runs:** after FIX-4, as a **second commit (FIX-5)** in the same session, on `kw-a`, local or cloud (mode rules as in `KITCHEN-API-FIX-PLAN.md` §1).

---

## 1. What is removed

| Area | Removed |
|---|---|
| **Tables** (kit 37 → **31**) | `IngredientPrices`, `MealCostExtras`, `MealStandardCosts`, `ProductionOrderExtras`, `DonationQuotes`, `DonationQuoteLines`, and the `dq` number sequence |
| **Endpoints** | `/api/kitchen/ingredient-prices*`, `/meals/{id}/cost-extras`, `/meals/cost-extras/*`, `/meals/{id}/standard-cost(s)`, `/costing/meals`, `/costing/dashboard`, `/api/production-orders/{id}/extras`, `/production-orders/extras/*`, `/api/kitchen/donation-quotes*` |
| **Code** | `MealCostCalculator` (old), `MealStandardAt`, the standard-snapshot writer and its hooks in the recipe, meal and price handlers, `OrderExtrasFactory` (and its prefill at order creation), `CostingDashboard`, the quote handlers, convert and print, `QuoteSnapshot`, `ISupplierWriter.CreateDonorAsync` + `SupplierWriter` (quotes are their only caller; grep to confirm), R1 §4b (old) and §4c, R2's `Quotes` block |
| **Permissions** (catalog 163 → **161**) | `Kitchen.DonationQuotes.View` and `Kitchen.DonationQuotes.Manage` |
| **Kept, with a new meaning** | `Kitchen.Costing.View` = view meal cost and batch money. `Kitchen.Costing.Manage` = edit batch money. KitchenManager keeps both, InventoryManager keeps View, the Cook gets none |
| **Kept** | Everything in SE: the E4 estimator, R1 (with a new cost section), R2, the F7/B3 frozen values at produce, PO shares, and redaction (D2, now only on `Costing.View`) |
| **Suite** | Delete `mc1.mjs` and `mc2.mjs`, plus the price and donor proofs in `fix2.mjs` (FIX-2 proofs 4–6). The new `fix5.mjs` replaces them |
| **Docs** | Mark `KITCHEN-COSTING-PLAN.md` "superseded by FIX-5" at the top; don't delete it. Update `KITCHEN-ERD.md`, `KITCHEN-TABLES.md`, `KITCHEN-DEPLOY.md` and CLAUDE.md MC notes (mark them superseded) |

**Expected role counts:** Admin 161; KitchenManager 45 (47 − the 2 quote permissions); InventoryManager 78; Cook 25; Storekeeper 39; HR 27; Manager 7; Employee 3. The seeder's real rule wins.

**Permission cleanup:**
- **Check first** how the catalog seeder handles a permission that no longer exists in code.
- If the catalog rows and role claims stay behind, add a versioned seeder step, `CostingCleanupV1`, that removes the two permission names from the catalog and from every role's claims.
- The owner chose to drop, so this is allowed, and the deleted rows are recorded.

**FIX-4 items that go away:**
- **m5** (donor phones) and **m6** (quote accept) → "superseded by FIX-5".
- **m4:** the flag on the dashboard row is no longer needed; the plan-report flag stays.

---

## 2. The meal cost: definitions

- **The batch** is one production order.
- **Servings:**
  - open or cancelled order (Draft, AwaitingMaterials, AwaitingPurchase, Ready, MaterialsRejected, Cancelled) → the
    **planned servings = batches × yield** (`ceil(order.Servings ÷ YieldServings) × YieldServings`): the servings the whole
    batches the lines are sized for will make. **Corrected by FIX-6 (N2)** - this read "`order.Servings`", which overstated
    the cost per meal whenever the servings weren't a whole number of batches (yield 59, 100 servings: 123.90 ÷ 100 = 1.24
    instead of ÷ 118 = 1.05). The result also carries `requestedServings` (= `order.Servings`), «طُلب 100 — يُنتج 118»;
  - **Produced** → the **produced servings** (the batch's `ProducedQty`).
- **Ingredient lines, per product:**
  - **Produced** → the **actual consumption** (`ProductionConsumption`):
    - money = Σ(quantity × receipt unit value) for valued rows;
    - plus Σ(quantity × the frozen `EstimatedUnitValue`) for unvalued rows (B3).
  - **Open** → the order's lines (`ActualQty`), valued with the unit value below.
- **Unit value for an open order, per product,** in this order:
  1. **Receipt value:** the weighted average `UnitValue` of the kitchen's valued, non-expired stock batches of that product.
  2. **Estimate:** the E4 estimator (catalogue, then last receipt).
  3. **None:** «بلا سعر», which counts as 0 and is flagged.
- **Line flags:** «فعلي» (actual receipt value), «تقديري» (estimate), «بلا سعر» (no price).
- **Batch money, computed** = Σ line money.
- **Batch money, used** = the **override** if one is set, otherwise the computed value.
- **One meal:**
  - per line: quantity ÷ servings and money ÷ servings;
  - total: used money ÷ servings.
  - Always divide the unrounded values, and round only for display: 4 dp for quantities, 2 dp for money.
- **Servings = 0:** return 409 `Costing.NoServings`. This can't happen through normal flows (Produce requires `ProducedQty > 0`).

### The accounting seam
- **Port** `IIngredientValueSource` (in Kitchen.Application, or a Contracts project with no module reference cycle):
  - `GetUnitValuesAsync(kitchenId, productIds, asOf, ct)` returns `(productId → unitValue, source)`.
- **The only implementation today:** `ReceiptIngredientValueSource`, in Inventory.Infrastructure. It covers rules 1–2 above.
- **When the accounting module exists,** it registers its own implementation, and nothing else changes.
- Document this in CLAUDE.md and `KITCHEN-ERD.md`.

### One calculator
- **`BatchMealCostCalculator.ComputeAsync(orderId)`** is the only place the math lives. It is used by:
  - the new endpoint;
  - R1's cost section, which replaces the old §4b;
  - the plan report rows;
  - R2 live batch money.
- **R2:** frozen snapshots are unchanged. Live R2 uses the batch money **used** (with the override), and flags edited batches.

---

## 3. Editing the batch money

- **New columns on `ProductionOrders`:**
  - `BatchMoneyOverride` decimal(18,2) null, CHECK ≥ 0;
  - `BatchMoneyOverrideNote` nvarchar(500) null;
  - `BatchMoneyOverriddenBy` (employee id) null;
  - `BatchMoneyOverriddenAtUtc` null.
- **Endpoint:** `PUT /api/production-orders/{id}/batch-money`, body `{ amount: decimal | null, note: string }`.
  - Permission `Kitchen.Costing.Manage`, plus kitchen writable scope (the FIX-1 inactive-kitchen rule applies).
  - `amount: null` clears the override.
  - The note is required when an amount is set.
  - Refused on a **Cancelled** order → 409 `Costing.OrderCancelled`.
  - Refused when the order's season is **Closed** → 409 `Costing.SeasonClosed`, so the frozen R2 stays consistent.
- **History:** the audit interceptor records every change. The endpoint response shows the computed value, the override, who set it and when.

---

## 4. The read endpoint

**`GET /api/production-orders/{id}/meal-cost`:**
- Permission `Kitchen.Costing.View`, plus kitchen scope.
- Also embedded as R1's cost section.

Response (Arabic labels on the web side):

```json
{
  "orderId": "…", "orderNumber": "KPO-…", "mealNameAr": "…", "status": "Ready",
  "basis": "Planned" | "Produced",
  "servings": 120,
  "lines": [
    { "productId": "…", "productNameAr": "أرز", "unitNameAr": "كجم",
      "batchQuantity": 18.0, "quantityPerMeal": 0.15,
      "unitValue": 32.00, "valueSource": "Actual" | "Estimate" | "None",
      "batchMoney": 576.00, "moneyPerMeal": 4.80 }
  ],
  "computedBatchMoney": 1149.60,
  "override": { "amount": 1200.00, "note": "…", "byNameAr": "…", "atUtc": "…" } | null,
  "batchMoney": 1200.00,
  "moneyPerMeal": 10.00,
  "computedMoneyPerMeal": 9.58,
  "unpricedLines": 0
}
```

**CSV:** R1's CSV cost section uses the same lines (it keeps the existing B5 injection guard).

---

## 5. Migration `FIX5MealCost` (Kitchen)

1. **Backup first** (mode §1).
2. **Pre-check with psql:** row counts of the 6 tables, recorded in PROGRESS.
3. **Add** the 4 override columns and their CHECK.
4. **Drop** the 6 tables (child tables first) and the `dq` sequence.
5. **Verify:**
   - `has-pending-model-changes` is clean for all contexts;
   - `\dt kit.*` = **31**;
   - `\ds` has no `dq`.
6. **`Down()`** throws `NotSupportedException("restore the pre-FIX-5 backup")`.

Add the ar and en resx entries: `Costing.NoServings`, `Costing.OrderCancelled`, `Costing.SeasonClosed`. Remove the resx keys that were only used by deleted code (list them).

---

## 6. Proofs (`scripts/kproof/proofs/fix5.mjs`, run from `run.mjs`)

1. **Open order, hand-checked.** Ready order, 120 servings, rice 18 kg with stock valued 30 and 34 (weighted 32), oil with no receipt value but an E4 estimate, salt with no price at all.
   - The lines show «فعلي», «تقديري» and «بلا سعر».
   - Batch money and money per meal match the hand calculation.
2. **Produced order.** Produce it, with 118 servings actually produced → basis "Produced". Quantities and money come from the consumption and frozen estimates, and money per meal = batch money ÷ 118.
3. **Override.**
   - PUT an amount of 1200 with a note → batch money 1200, money per meal 1200 ÷ servings; the computed value is still shown.
   - PUT null → back to the computed value.
   - The audit table shows both changes.
4. **Refusals.** A cancelled order → 409 `OrderCancelled`. A closed-season order → 409 `SeasonClosed`. The Cook gets 403 on both endpoints.
5. **R1 agrees.** R1's cost section is identical to `/meal-cost`. R2 live shows the edited batch with its flag.
6. **Removed routes.** Every removed route → 404. Catalog 161, and the role counts as expected. `\dt kit.*` = 31.
7. **Whole suite.** `node scripts/kproof/proofs/run.mjs`: all green, with `mc1` and `mc2` gone.

---

## 7. Gates and docs

- **Gates (every commit):** build `-warnaserror`; format; has-pending-model-changes; catalog 161 and role counts; `\dt kit.*` 31, inv 28; fresh DB (mode §1); secret grep 0; "no test projects".
- **`scripts/cloud-verify.sh`:** catalog 161, kit 31, KitchenManager 45.
- **PROGRESS** `## FIX-5 (run <mode> on kw-a)`, with:
  - a coverage table of §1–§6;
  - the table row counts before the drop;
  - the permission cleanup result;
  - "Decisions taken".
- **CLAUDE.md** `### FIX-5 corrections`: the meal-cost rules, the accounting seam, the override rule, and "MC superseded".
- **Web-chain notes** to add to PROGRESS:
  - no costing, price, quote or dashboard screens;
  - one «تكلفة الوجبة» tab on the production order, reading `/meal-cost`, with an edit for users who have `Costing.Manage`.
