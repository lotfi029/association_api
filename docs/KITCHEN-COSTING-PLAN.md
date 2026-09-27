# Plan: meal costing, the donation-quote service and the actual-cost dashboard (MC)

This is an addendum to **`KITCHEN-SEASONS-PLAN.md` (SE)**. It runs after SE-A3 / SE-W and reuses SE's cost sources (E4), R1 and the status history.

## 1. The request (owner, 2026-09-27)

1. **One recipe batch cost.** At the end of any production request, show the cost of **one recipe batch** (one "Yield serving" meal, the `YieldServings` servings one recipe makes), in **ingredients** and in **money** where a price is known.
2. **A donation service in the kitchen.** A donor who wants to fund **a specific number of meals** asks what it costs, in **money or ingredients**.
   - The costing is **manual, like a dashboard**: define a meal, its ingredients and each ingredient's cost, and the meal's cost follows.
3. **For the admin:** the **actual** cost of the meals really being produced (running), next to the planned figure.

### Working decisions

These were made without asking. Confirm before MC-A.

| # | Decision | Chosen |
|---|---|---|
| **C1** | "Define a meal and its ingredients" | **Use the real `Meals` + `RecipeIngredients`** so quotes and production never disagree. A meal that's only for quoting is created **inactive**, so it can't be planned or produced by mistake. |
| **C2** | "The cost of this meal" (manual) | A **kitchen price list**, `IngredientPrices`, entered by hand per product with an effective date. The **standard meal cost** = recipe × price list + fixed **extras** per batch (gas, packaging, bread, transport…). Where there's no manual price, it falls back to the E4 estimate (catalogue, then last receipt) and is shown as «سعر تقديري». |
| **C3** | "Actual cost" | Computed from what really happened, per produced order:<br>• consumption at batch unit values, plus the **estimated value of unvalued donations** (so donated food still shows its worth);<br>• plus the extras recorded on the order.<br>The **running actual** per meal is the average over the season's produced orders, **weighted by servings**, plus the last 5 orders for trend. |
| **C4** | Quote → reality | A donation quote can be **accepted** and **converted** into a production request (KS P12), with the donor as **sponsor**. The donor becomes (or is linked to) a Suppliers-module record of type donor. |
| **C5** | Accounting | Still deferred. Quotes and costs are **informational**: no payments, invoices or journal entries. A quote records "المبلغ المتفق عليه" only as a number. |

---

## 2. Cost per recipe batch in R1 (item 1)

R1 (`/reports/production/{orderId}`) gets a new **section 4b «تكلفة الدفعة الواحدة»**:

| Column | Meaning |
|---|---|
| batches | `ceil(servings ÷ YieldServings)` |
| Per ingredient: recipe qty per batch | `QuantityPerYield` |
| Per ingredient: **actual qty per batch** | actual used ÷ batches |
| Per ingredient: actual value per batch | the ingredient's actual valued cost ÷ batches (only where a price is known) |
| Per ingredient: estimated value per batch | including the estimates for unvalued items (C3) |
| Extras per batch | from the order's extras (§3, M4) |
| **Batch total** | money: actual valued, and full estimate (with estimates); ingredients: the per-batch quantity list |
| **Per serving** | batch total ÷ `YieldServings` |
| **vs standard** | the meal's standard batch cost at production date (§3), with the difference and % |

If some ingredient has no price at all, the money total shows «جزئي — n مكوّن بلا سعر», and the ingredient list is still complete.

---

## 3. Meal costing: the price list and standard cost (the "manual dashboard")

### 3.1 Model (`kit`)

| # | Table | Columns | Why |
|---|---|---|---|
| **M1** | `IngredientPrices` | `Id`, `ProductId` (ext), `UnitPrice` (numeric 18,2, per product unit), `EffectiveFrom` (date), `Notes`, `IsActive`, audit | The manual price list. There is history by date: the price used = latest `EffectiveFrom ≤ date`. It's global to the association for now (a `KitchenId?` column is reserved and null means all kitchens). |
| **M2** | `MealCostExtras` | `Id`, `MealId` (FK), `NameAr` (for example «غاز», «علب تغليف», «خبز»), `AmountPerBatch` (money), `IsActive` | Non-ingredient costs per recipe batch that donors expect in the price. |
| **M3** | `MealStandardCosts` | `Id`, `MealId`, `AsOfDate`, `BatchCost`, `PerServing`, `UnpricedCount`, `LinesJson` (jsonb), `CreatedAtUtc` | A **snapshot** each time someone saves a price, recipe or extras change, so reports compare against the standard that was valid then. It's written by one `MealStandardCostCalculator`. |
| **M4** | `ProductionOrderExtras` | `Id`, `OrderId` (FK), `NameAr`, `Amount` | The **actual** extras spent on an order. It's prefilled from `MealCostExtras × batches`; the manager can edit it while the order is open or up to 7 days after produce. |

### 3.2 The calculator (one place, used everywhere)

`MealCostCalculator.Standard(mealId, servings, date)`:
- `batches = ceil(servings ÷ YieldServings)`.
- Per ingredient: `qty = batches × QuantityPerYield`; `unit price` from `IngredientPrices`, else E4 (catalogue, then last receipt), else none. The source is flagged: يدوي / تقديري / بلا سعر.
- `extras = batches × Σ MealCostExtras`.
- **Returns:** ingredient lines (qty, unit, price, value, source), extras lines, totals (money priced, unpriced count), per batch and per serving.

It is used by:
- the costing dashboard;
- donation quotes;
- R1 section 4b "vs standard";
- the admin actual-cost dashboard.

### 3.3 Endpoints

| Endpoint | Permission |
|---|---|
| `GET/POST/PUT /api/kitchen/ingredient-prices` (list with the current price and history per product) | `Kitchen.Costing.View / Manage` |
| `GET/POST/PUT/DELETE→deactivate /api/kitchen/meals/{id}/cost-extras` | `Kitchen.Costing.Manage` |
| `GET /api/kitchen/meals/{id}/standard-cost?servings&date` (the calculator) | `Kitchen.Costing.View` |
| `GET /api/kitchen/costing/meals` (every meal: standard per batch and per serving, unpriced count, last update) | `Kitchen.Costing.View` |

---

## 4. The donation-quote service «خدمة التبرع بالوجبات» (item 2)

### 4.1 Model

| # | Table | Columns |
|---|---|---|
| **M5** | `DonationQuotes` | `Id`, `Number` (`DQ_000001`, sequence `dq`), `SeasonId?`, `KitchenId?`, `DonorSupplierId?` (ext `sup`) **or** `DonorNameAr` + `DonorPhone` (a walk-in, not registered yet), `MealId`, `Servings`, `Mode : byte { Money=1, Ingredients=2, Mixed=3 }`, `ValidUntil` (date), `Status : byte { Draft=1, Sent=2, Accepted=3, Converted=4, Declined=5, Expired=6 }`, `AgreedAmount?` (C5), `ProductionOrderId?` (after convert), `Notes` |
| **M6** | `DonationQuoteLines` | `Id`, `QuoteId`, `Kind : byte { Ingredient=1, Extra=2 }`, `ProductId?`, `NameAr`, `Quantity`, `UnitAr`, `UnitPrice?`, `Value?`, `PriceSource : byte { Manual, Estimated, None }`, `DonorProvides : bool` (Mixed mode: which lines the donor brings in kind) |

The lines are a **snapshot** of the calculator at quote time, so a printed quote never changes afterwards.

### 4.2 Flow

```
«خدمة التبرع بالوجبات» → choose the meal + number of meals (+ kitchen / season, donor)
   → the calculator shows three views side by side:
        money:        total and per meal (extras included)
        ingredients:  the shopping list the donor could bring instead (qty + unit)
        mixed:        tick the lines the donor brings in kind; the rest is money
   → «حفظ عرض» (Draft) → «طباعة / إرسال» (Sent; A4 Arabic quote, valid until …)
   → Accepted (agreed amount recorded, donor linked to or created as a Suppliers donor)
   → «تحويل إلى طلب إنتاج» → KS production-requests with sponsor = donor, servings = quote servings
        → the normal flow (store request + PO for missing, per SE §3) → Converted, linked to the order
   → at the end, R1 for that order shows quote vs actual (section 4c)
```

**Rules:**
- Expired quotes (`ValidUntil` passed and still Draft or Sent) are shown as Expired by a daily job, or computed on read. Pick one and record it.
- Converting needs an **active season** on the chosen kitchen (SE E3).
- **R1 section 4c «مقارنة بعرض التبرع»** is shown when the order came from a quote: quoted vs actual per batch and total, with the difference.
- **R2 (season sponsors):** quotes accepted or converted in the season are listed under the donor, with quoted and actual values.

### 4.3 Endpoints

| Endpoint | Permission |
|---|---|
| `GET/POST/PUT /api/kitchen/donation-quotes` | `Kitchen.DonationQuotes.View / Manage` |
| `POST /{id}/send` | `Kitchen.DonationQuotes.Manage` |
| `POST /{id}/accept` `{ agreedAmount?, donorSupplierId? or createDonor }` | `Kitchen.DonationQuotes.Manage` |
| `POST /{id}/decline` | `Kitchen.DonationQuotes.Manage` |
| `POST /{id}/convert` `{ kitchenId, productionDate }` | `Kitchen.DonationQuotes.Manage` **and** `Kitchen.Production.Create` |
| `GET /{id}/print` | `Kitchen.DonationQuotes.View` |

`createDonor` creates the donor through `Suppliers.Contracts.ISupplierWriter.CreateDonorAsync` (new, minimal: name, phone, type DonorIndividual or DonorOrganisation), or links an existing one found by phone.

---

## 5. Admin dashboard «لوحة تكلفة الوجبات» (item 3)

**Endpoint:** `GET /api/kitchen/costing/dashboard?kitchenId&seasonId`, gated `Kitchen.Costing.View`. Admin sees every kitchen. The default scope is the active season(s).

| Block | Content |
|---|---|
| KPIs | Servings produced in the season, **average actual cost per serving**, the standard per serving, the variance %, the count of meals with unpriced ingredients, and the donated value share (the % of cost covered by donated goods) |
| **Per meal table** | Meal, sponsor(s), orders produced, servings, **standard per serving**, **actual per serving (running, weighted)**, the last 5 orders sparkline, variance %, unpriced count. Clicking a row opens a meal cost drawer with the batch view (same as R1 4b) for the latest order and the standard breakdown. |
| **Running now** | Open orders (AwaitingPurchase, AwaitingMaterials, Ready): the **live estimated cost** from the calculator on current stock values, the money still needed (missing × price), and the expected cost per serving |
| Top cost drivers | The ingredients with the largest share of season cost, and price changes (`IngredientPrices` history) that moved the standard the most |
| Quotes | Open, accepted and converted quotes, with quoted value vs actual so far |

---

## 6. Permissions

- New: `Kitchen.Costing.View`, `Kitchen.Costing.Manage`, `Kitchen.DonationQuotes.View`, `Kitchen.DonationQuotes.Manage`. The catalog goes from **159 to 163**.
- Grants:
  - Admin: all.
  - KitchenManager: all, by the `Kitchen.*` rule. Exclude nothing.
  - Cook: none. Cost data is management-only.
  - InventoryManager: `Kitchen.Costing.View`, to see prices next to purchasing.
- Record the seeder's actual counts; the seeder's rule wins.

---

## 7. API session MC-A (after SE-A3), two commits

| Commit | Content |
|---|---|
| **MC-A1** | M1–M4, `MealCostCalculator` (and the standard snapshot writer), the price, extras and standard-cost endpoints, R1 section 4b, order extras prefilled at order creation, permissions |
| **MC-A2** | M5–M6, the quote lifecycle and conversion (KS P12, sponsor = donor), `ISupplierWriter.CreateDonorAsync`, R1 section 4c, R2 quotes block, the costing dashboard endpoint |

**Errors (ar + en):**
- `Costing.PriceInvalid`
- `Quote.NotEditable`
- `Quote.Expired`
- `Quote.DonorRequired` (on accept)
- `Quote.MealInactive` (only on **convert**: an inactive meal can be quoted but not produced)
- `Quote.NoActiveSeason`

**Proofs** (live, KPROOF, as KitchenManager; the Cook gets 403 on costing):

1. **Price list.** Enter prices for 3 of the 4 ingredients of a KPROOF meal and add two extras per batch. The standard cost:
   - equals the hand calculation;
   - flags the 4th ingredient «تقديري» (a catalogue value) or «بلا سعر»;
   - writes an `M3` snapshot.
2. **Price change.** Add a newer price with a later `EffectiveFrom` → the standard for a date before it still uses the old price.
3. **Quote, three modes.** A quote for 500 meals in money, ingredients and mixed modes:
   - the totals equal the calculator;
   - the lines are snapshotted: change a price afterwards and the quote doesn't move.
4. **Accept with a new walk-in donor** → a Suppliers donor record is created. **Convert** → the production request has sponsor = that donor and the order is linked; the quote is Converted.
5. Run the order to produce (SE flow). **R1 4b** shows per-batch actual vs standard. **R1 4c** shows quote vs actual.
6. **Dashboard.** Actual per serving = the servings-weighted average of the produced orders, checked by hand. The running-now block shows the open order's live estimate and money still needed.
7. **R2** lists the quote under the donor.
8. **Gates:**
   - build `-warnaserror` and `format --verify-no-changes`;
   - catalog 163, role counts recorded;
   - fresh database bring-up;
   - `docs/KITCHEN-ERD.md` and `docs/KITCHEN-TABLES.md` updated.

---

## 8. Web session MC-W (after SE-W)

| # | Change |
|---|---|
| **W1** | **Prototype v3.6 first:**<br>• the `kcost` view «تكلفة الوجبات»: price list and per-meal standard;<br>• the `dq` view «خدمة التبرع بالوجبات»: calculator, three modes, quote drawer and print;<br>• the admin `kcostdash` view;<br>• R1 sections 4b and 4c.<br>Commit it as `MC-W0`. |
| **W2** | «أسعار المكوّنات»: an editable grid per product (current price, effective date, history popover), with a filter for «بلا سعر». |
| **W3** | Meal drawer: a new tab «التكلفة» with the standard breakdown (ingredients with price source badges, extras editable, per batch and per serving) and the snapshot history. |
| **W4** | «خدمة التبرع بالوجبات»:<br>• the calculator page (meal, servings, kitchen or season, donor search-or-new);<br>• three tabs: مبلغ / مكوّنات / مختلط, with per-line «يوفّره المتبرع» ticks in mixed mode;<br>• a big total, and per meal;<br>• save, print (Arabic A4 quote with validity), send, accept (agreed amount; link or create donor), convert (opens the created order).<br>A list of quotes with status. |
| **W5** | «لوحة تكلفة الوجبات» (`Kitchen.Costing.View`): KPIs, the per-meal table with sparkline and variance, running-now, cost drivers and quotes. Charts follow the existing chart style, in Arabic and RTL. |
| **W6** | R1 page: sections 4b and 4c added to the screen and the A4 print. |

**Proofs** (live, as **KitchenManager**; also as **Cook**, who must not see the costing, quotes or dashboard nav, with zero 403s):
- quote → accept → convert → produce → R1 4b/4c;
- the dashboard numbers match the API;
- the Latin sweep passes;
- lint and production build clean, responsive sweep, HR regression check.

## 9. Order

```
API … SE-A1 → SE-A2 → SE-A3 → MC-A1 → MC-A2
Web … SE-W → MC-W
```
