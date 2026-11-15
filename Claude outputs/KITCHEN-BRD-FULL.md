# Kitchen Management Module: Business Requirements Document (consolidated)

**Version:** 1.1, 2026-11-14. Planning is optional; the production request is the core document (owner decisions P6–P9). The change log is in §21.
**Organisation:** رواد للأعمال الخيرية
**Status:** Draft for owner approval. Decisions K1–K6 (§19) are still open; each requirement that depends on one is marked.

**What this document merges:**
1. **The current kitchen module, as built** (`kit` schema), so nothing that works today is lost.
2. **The new Kitchen BRD** (meals, recipes, seasons, production, procurement, returns, batches, distribution, reports).
3. **The Seasonal and Operational Planning BRD**, with the owner's decisions P1–P9 (2026-11-14).
4. **Inventory V3** (`INVENTORY-V3-*`), which the kitchen is rebuilt on.

**Sources:**
- `KITCHEN-BRD-VS-CURRENT.md`, `KITCHEN-PLANNING-BRD-VS-CURRENT.md`
- `KITCHEN-TABLES.md`, `KITCHEN-ERD.md`, `KITCHEN-SEASONS-PLAN.md`, `KITCHEN-EXTRAS-PLAN.md`
- `INVENTORY-V3-IMPLEMENTATION-PLAN.md`

**Requirement tags:**

| Tag | Meaning |
|---|---|
| **[B]** | Built today, kept as is |
| **[C]** | Built today, **changed** by this BRD |
| **[N]** | **New** |
| **[K#]** | Depends on open decision K# (§19). The text follows the recommended option. |
| **[P#]** | Owner planning decision P1–P9 (decided) |

---

## 1. Purpose and scope

The module manages the whole life of cooked food for the association's kitchens:
- kitchens and staff;
- meals and recipes;
- seasons and their meal targets;
- operational plans;
- production orders and production records;
- ingredient supply from Inventory and purchasing;
- kitchen materials, meaning consumption, returns and waste;
- ready-meal batches and expiry;
- distribution to beneficiaries and destinations;
- cost, time and progress reporting.

It answers:
- what is planned for the season, and how far along it is (planned, actual, open, missed);
- what ingredients are needed, where they come from, and what was really consumed, returned or wasted;
- what each production cost and how long it took;
- where every serving went, from which batch and sponsor, and when it expires.

**Out of scope:**
- accounting entries (Finance owns money, D-FIN-1);
- notifications (owner decision: dashboards and badges only);
- the procurement approval workflow beyond what §9.3 defines.

---

## 2. Users and roles

| Role | Main use |
|---|---|
| **KitchenManager** | Meals, recipes, seasons, targets, operational plans, approvals inside the kitchen, extras, write-offs, closing plans |
| **Cook** | Production records, kitchen receiving, material requests, distributions, meal waste |
| **Storekeeper / InventoryManager** (Inventory) | Fulfil kitchen transfer requests, receive returns, purchase receipts |
| **FinanceManager** | Approve extras above the limit (FR-017) |
| **Admin** | Everything |

**Scope rules [B]:**
- A user works only on the kitchens they are assigned to (`KitchenStaff`), unless they hold `ViewAll` / `OperateAll`.
- Inventory warehouse scope applies on the Inventory side.
- Out-of-scope access returns *not found*, never *forbidden*.

---

## 3. General principles

| ID | Requirement | Tag |
|---|---|---|
| G-1 | The interface and data are in **Arabic only** | [B] |
| G-2 | Nothing is deleted (BR-007). Records are cancelled, deactivated or reversed. | [B] |
| G-3 | Every stock or meal movement is written to an **insert-only ledger** (trigger + REVOKE). A correction is a reversing row. | [B] |
| G-4 | **Document numbers** come from sequences: `KPQ_` (production request), `KPO_` (production line), `KRN_` (production record), `KOP_` (operational plan), `KMR_`, `KMW_`, `KMX_`, `KMD_`, `KXR_`, `SEA_`, `MEAL_`, `RCP_` (recipe) | [B] + [N] for KPQ / KRN / KOP / RCP |
| G-5 | Every kitchen document carries its **kitchen** and its **season**, and **both are mandatory** [P7]. With no Active season, new documents can't be created; reads stay open. | [B] |
| G-6 | Every status change of a plan, order, record or distribution is kept in a **status history** (who, when, from, to, note) | [B] orders, [N] others |
| G-7 | IDs from other modules (families, suppliers, employees, items, warehouses) are stored as **references without database links**, and checked through the owning module | [B] |
| G-8 | **Concurrency:** two users can't over-consume, over-distribute or over-produce the same stock or batch at the same time | [B] |
| G-9 | All quantities are validated against the **unit's fraction rule**. Servings are always whole numbers. | [B] |

---

## 4. Kitchen configuration

### 4.1 Kitchens and staff [B]

| ID | Requirement |
|---|---|
| KC-1 | A **kitchen** is a physical site, with an Arabic name and active status. Deactivated, never deleted. |
| KC-2 | **Staff** link employees (HR) to kitchens, many-to-many, with a since date. They define the user's kitchen scope. |
| KC-3 | A kitchen with an Active season can't be deactivated: close the season first. |
| KC-4 | A **staff dashboard** shows who works where, and who is on approved leave today (HR). |
| KC-5 | **[C][K1]** Each kitchen has an **inventory warehouse** for its raw materials (the "kitchen store", an Inventory V3 warehouse with `KitchenId` and *requires receiving*). It replaces the kitchen-owned raw balance. |

### 4.2 Meals

| ID | Requirement | Tag |
|---|---|---|
| ME-1 | Meal fields: **code** (`MEAL_0001`, automatic, unique), **name**, **category**, **unit** (serving, box, meal pack…), **shelf life** + **shelf-life unit** (hours or days), **description**, **status** | [B] code, name, status, shelf life · [N] category, unit, shelf-life unit, description |
| ME-2 | **Meal categories** are a lookup (name, active) | [N] |
| ME-3 | The meal unit is a V3 unit that doesn't allow fractions | [N] |
| ME-4 | A meal may have a **default sponsor** (supplier or donor), copied to production orders and overridable | [B] |
| ME-5 | An inactive meal can't be targeted, planned or produced. Its existing batches can still be distributed or wasted. | [B] |
| ME-6 | The expiry date is **never stored on the meal**, only on each batch (§11) | [B] |

### 4.3 Recipes

| ID | Requirement | Tag |
|---|---|---|
| RC-1 | A **recipe** is its own record: number `RCP_`, name, meal, **type** (*Per Meal* or *Per Batch*), **batch size** (servings, Per Batch only), status | [C] (today the recipe is the meal itself) |
| RC-2 | A meal can have several recipes, with **one active** at a time | [N] |
| RC-3 | Recipe **ingredients**: item, quantity, **unit** (any unit that converts to the item's stock unit, using V3 conversion), status. An ingredient may name an item **template** ("any rice"). Consumption then picks a variant (§10). | [C] (today: the product's own unit only) |
| RC-4 | **Requirement calculation:** <br>• Per Meal: `qty × servings`; <br>• Per Batch: `qty × ceil(servings ÷ batch size)`. <br>Both convert to the stock unit. | [C] (today: per-batch "yield" only) |
| RC-5 | **Versions:** a recipe that has been used by a production order is **frozen**. Editing it creates **version n+1**. Each order stores the recipe version it used, and its planned lines are copied at creation, so history never changes. | [N] (today only the quantities are copied) |
| RC-6 | Changing a recipe never alters a confirmed production record (BR-22) | [B] |

---

## 5. Seasons

| ID | Requirement | Tag |
|---|---|---|
| SE-1 | Season fields: code `SEA_`, name, **kitchen** [K5], start date, estimated end date, actual end date, **description**, status | [B] + [N] description |
| SE-2 | **Statuses:** Planned → Active → Closed, and **Cancelled** | [B] + [N] Cancelled |
| SE-3 | **At most one Active season per kitchen.** Activating a season activates its kitchen and kitchen store. | [B] |
| SE-4 | **Close check:** a season can be closed only when nothing is left open. The check lists, with a one-click way out for each: <br>• open production lines (each must be produced, closed short with a reason, or cancelled); <br>• open orders, requests and receivings; <br>• draft documents; <br>• open purchase orders; <br>• remaining kitchen-store stock; <br>• meal batches with remaining servings. | [B] + [N] the plan item |
| SE-5 | **Close:** <br>• **open operational plans are closed automatically** [P9]: their open quantity becomes missed with the system reason «انتهاء الموسم», and there is nothing to do by hand; <br>• the season goes to Closed; <br>• the kitchen and its store become inactive; <br>• staff links are kept; <br>• the season report is **frozen** (snapshot). | [B] |
| SE-6 | **Cancel:** allowed only if nothing was produced. It cancels the season's Draft and Approved plans and orders. | [N] |
| SE-7 | **Season sponsors:** supporters with a role, a contribution text and an optional pledge. They are shown in the season report and in sponsor thank-you letters. | [B] |
| SE-8 | Only authorized users activate, close or cancel a season | [B] |

---

## 6. Seasonal production plan (targets): optional [P6]

**Model:** the season **is** the seasonal plan header, so there is one plan per season by design. Its lines are the **meal targets**. **Targets are optional:** a season may have none, some, or all of its meals targeted. Production never requires a target.

| ID | Requirement | Tag |
|---|---|---|
| ST-1 | Add one or more meals to the season, each with a **target quantity** (whole servings, > 0). One target per meal per season. | [N] |
| ST-2 | **Remove** a meal target only if no production line and no non-cancelled operational plan is linked to it. Otherwise it is refused. | [N] |
| ST-3 | **Edit** a target at any time during the season, with a **reason** | [N] |
| ST-4 | A target **can't be reduced below the actual produced quantity** of that meal in the season | [N] |
| ST-5 | **[P3]** Going below the committed quantity **warns only**. The real numbers are always shown. | [N] |
| ST-6 | **History:** every add, change or remove of a target records the previous value, new value, reason, user and time (insert-only) | [N] |
| ST-7 | The season view shows totals and a row per meal (§8.2). **Untargeted meals that were produced also appear**, with the target shown as «—». | [N] |

---

## 7. Operational production plans: optional [P6]

| ID | Requirement | Tag |
|---|---|---|
| OP-1 | **[P1]** An operational plan is for **one meal** of **one season** (number `KOP_`, name, planned quantity, start and end dates, description). If the season has a target for that meal, the plan is linked to it automatically. **Plans are optional.** | [N] |
| OP-2 | **The meal card:** when the meal is chosen, the system shows its target (if any), planned total, actual, open, missed, committed, remaining target and remaining unplanned | [N] |
| OP-3 | **Statuses:** Draft → Approved → InProgress → Completed / CompletedShort, or Cancelled. InProgress is set by the first linked production line. Completed is set when the linked actual ≥ planned. | [N] |
| OP-4 | **Many plans per meal** in a season are allowed | [N] |
| OP-5 | **[P8] Exceeding is normal.** <br>• A plan above the remaining target, or production above the plan or target, is **allowed with no permission**. <br>• The screen shows an **information note** (e.g. «سيتجاوز المخطط المستهدف بـ 500»). <br>• Reports show it as «زيادة عن الخطة» / «زيادة عن المستهدف». | [N] (replaces the P2 exceed permissions) |
| OP-6 | Edit by status: quantity and dates while Draft or Approved; dates while InProgress | [N] |
| OP-7 | **[P5] Close short / cancel:** the unproduced part becomes **missed**, with a **reason category + text**. The planned quantity is never reduced. | [N] |
| OP-8 | **[P9] Automatic reconciliation:** <br>• when every line linked to a plan is closed and the plan's linked actual ≥ planned, the plan becomes **Completed** automatically; <br>• at **season close**, every still-open plan is closed automatically, and its open quantity becomes missed with the reason «انتهاء الموسم». | [N] |
| OP-9 | A plan stays linked to its season, target and meal forever. Status and quantity history are kept (insert-only). | [N] |
| OP-10 | **The schedule view** («جدول الإنتاج»): production lines by date across meals | [N] |

---

## 8. Planning quantities (one definition for every screen and report)

### 8.1 Per operational plan (only lines linked to the plan count)

| Quantity | Definition |
|---|---|
| Planned | the plan's planned quantity, never reduced |
| Actual | Σ the confirmed production records of the **lines linked to the plan** |
| Open | max(0, Planned − Actual) while the plan is open; otherwise 0 |
| Missed | Planned − Actual, frozen when it closes short or is cancelled (including the automatic season-close close); otherwise 0 |
| Over plan | Actual − Planned, when > 0. **Normal, not an error** [P8]. |
| Execution % | Actual ÷ Planned (can be > 100%) |

### 8.2 Per meal in a season, and season totals

| Quantity | Definition |
|---|---|
| Target | the meal's target, or «—» when there is none |
| Planned total | Σ Planned of **all** the meal's operational plans |
| **Actual** | Σ the confirmed production of **every** line of that meal in the season, **linked to a plan or not** |
| of which **unplanned production** | the actual of lines **not linked** to any plan |
| Open / Missed | Σ over the meal's plans. Missed is also broken down by reason. |
| Committed | Actual + Open |
| Remaining target | max(0, Target − Actual), when a target exists |
| Remaining unplanned | max(0, Target − Committed), when a target exists |
| Over target | Actual − Target, when > 0 (normal [P8]) |
| Over-planned | Committed − Target, when > 0 |
| Achievement % | Actual ÷ Target (can be > 100%) |
| Plan execution % | linked actual ÷ (linked actual + Missed) |

### 8.3 Missed reasons [N]

A fixed list with no default, plus required text:
- نقص خامات (materials not available)
- تأخر الشراء (purchase delay)
- نقص عمالة (staff shortage)
- عطل/مشكلة بالمطبخ (equipment or kitchen problem)
- عدد مستفيدين أقل (fewer beneficiaries than planned)
- تغيير من الراعي/التمويل (sponsor or funding change)
- انتهاء الموسم (season ended; also set automatically at season close, OP-8)
- أخرى (other)

### 8.4 Reference example

| Step | Event | Target | Planned | Actual | of which unplanned | Open | Missed | Remaining | Unplanned |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 1 | Plan A 3,000; line linked to A produces 2,000 | 10,000 | 3,000 | 2,000 | 0 | 1,000 | 0 | 8,000 | 7,000 |
| 2 | Plan B 2,000 | 10,000 | 5,000 | 2,000 | 0 | 3,000 | 0 | 8,000 | 5,000 |
| 3 | A line with **no plan** produces 500 | 10,000 | 5,000 | 2,500 | 500 | 3,000 | 0 | 7,500 | 4,500 |
| 4 | A closed short, «نقص خامات» | 10,000 | 5,000 | 2,500 | 500 | 2,000 | 1,000 | 7,500 | 5,500 |
| 5 | A line linked to B produces 2,600 (B over plan by 600, allowed) | 10,000 | 5,000 | 5,100 | 500 | 0 | 1,000 | 4,900 | 4,900 |
| 6 | Season closes: B completed automatically; nothing is open | 10,000 | 5,000 | 5,100 | 500 | 0 | 1,000 | 4,900 | 4,900 |

---

## 9. Production requests, production lines and material supply

### 9.1 Production requests and production lines [P7]

**Model:**
- A **production request** («طلب إنتاج», `KPQ_`) is the document the kitchen works with. It covers **many meals**, each with its own quantity.
- Each meal is a **production line** («بند إنتاج», `KPO_`, today's production order).
- Production records (§10) belong to a line.

| ID | Requirement | Tag |
|---|---|---|
| PQ-1 | Request header: number, **kitchen (mandatory)**, **season (mandatory, the kitchen's Active season)**, requested date, planned production date or period, sponsor (optional default for its lines), description, responsible employee | [C] (today's daily plan, reshaped) |
| PQ-2 | **Lines:** meal, quantity (servings), planned production date, sponsor (from the meal or the request), recipe + version. Several lines can name the same meal (e.g. two days). | [C] |
| PQ-3 | **[P8] Optional planning link per line:** <br>• the **season target** of that meal is linked **automatically** when it exists; <br>• the user **may** pick one of that meal's open **operational plans** in the season. The list shows each plan's open quantity, and the system suggests the plan whose period covers the line date. <br>Neither is required. The link can be changed while the line has no confirmed production. | [N] |
| PQ-4 | **Information, not blocking:** when the line's quantity is above the plan's open quantity or the target's remaining, the line shows «زيادة عن الخطة/المستهدف بـ X». It is saved normally. | [N] |
| PQ-5 | **Request statuses:** Draft → Approved → InProgress → Completed / PartiallyCompleted / Cancelled, **derived from its lines** | [C] |
| PQ-6 | **Line statuses:** Draft, AwaitingMaterials, AwaitingPurchase, MaterialsRejected, Ready, **PartiallyProduced**, Produced, **ClosedShort** (missed qty + reason), Cancelled | [B] + [N] |
| PQ-7 | **Approve / release** a request: per line, the requirements are calculated and the supply split runs (§9.2). One material request and one PO at most per request, with lines per meal. | [C] (today's release) |
| PQ-8 | **Quick production request** [P4]: one meal + quantity, in one step. **No target or plan is needed.** | [C] |
| PQ-9 | **Line quantity can't be changed** after the first confirmed record. The rest is closed short, or a new line is added. | [N] |
| PQ-10 | **Line ingredients** are copied from the recipe version as planned quantities (per line and **per single serving**). The cook may adjust the actual quantity; a variance over the threshold needs a reason. Approved extras become extra lines. | [C] |

### 9.1a The production line card («ملف بند الإنتاج»): everything about one line [N]

One page per line, live while it is open and **frozen when it closes** (Produced, ClosedShort, Cancelled).

| Section | Content |
|---|---|
| **Header** | Request and line numbers, kitchen, season, meal, recipe + version, sponsor, status, the linked **target** and **operational plan** (if any) with their figures (§8) and this line's share of them |
| **Quantities: estimated vs actual** | Planned servings; produced (Σ records); **open**; **missed** (+ reason); **over plan**; number of production runs |
| **Dates: estimated vs actual** | Requested date; **planned** production date; **estimated ready date** (computed: the latest expected arrival among its transfers and POs, or today when Ready); **actual start** (first record) and **actual end** (last record); delays in days (actual vs planned); total production hours (Σ record end − start) |
| **Ingredients** | Per ingredient: planned total and **planned per serving**; received (transfers and purchases); **actual consumed** and **actual per serving**; **wasted in production**; returned; written off; still retained; variance (qty and %) with its reason |
| **Cost** | **Estimated cost** (planned quantities × moving-average rate, **frozen when the line is approved**), total and **per serving**; **actual cost** (records), total and **per single serving**; waste cost; extras (production vs overhead); unvalued donated quantity; variance |
| **The single serving («الوجبة الواحدة»)** | The **actual recipe of one serving**: each ingredient's actual quantity per serving, next to the recipe's quantity, plus the **actual cost of one serving**. This is the line's final result. |
| **Supply** | Material requests, transfers (dispatched, received, shortfall), POs (requested date vs received date), extras with their approval |
| **Runs** | Each production record: date, start–end, planned, produced, waste, employee, cost |
| **Batches and outflow** | Batches produced; for each one, distributed, wasted and remaining servings, with expiry; who received them (families and destinations) |
| **Timeline** | Every status change, with durations: material lead time, purchase lead time, wait to cook, production time, total |

**Closing a line [N]:**
- **Produced:** happens automatically when produced ≥ planned. The cook may also close at that point with a final disposition of the remaining materials: retain, return or waste (KM-5).
- **ClosedShort:** the remainder is missed and needs a reason (§8.3).
- On close, the card is **frozen** (snapshot): estimated vs actual quantities, dates, per-serving recipe and cost, and waste.

### 9.2 Ingredient supply (availability order: kitchen store → other warehouses → purchase)

| ID | Requirement | Tag |
|---|---|---|
| SU-1 | For each order, or for a plan's set of orders, the system checks availability in order: <br>1. the **kitchen store**; <br>2. **other internal warehouses**; <br>3. **purchase**. <br>The shortage is split accordingly. No zero-quantity request line is created, and nothing is duplicated against open requests or POs. | [B] logic · [C] sources |
| SU-2 | **[K1] Internal supply = an Inventory V3 two-step transfer** from the source warehouse to the kitchen store. It carries the production order reference. <br>• Inventory dispatches; the goods are **in transit**. <br>• The **kitchen confirms receipt** with the received quantity. A shortfall needs a reason. <br>• Goods are usable only after receipt. | [C] (replaces material request → kitchen issue → kitchen delivery) |
| SU-3 | The kitchen's **material request** stays as the kitchen-side ask. Submitting it creates the transfer request on the Inventory side. Status: Draft → Submitted → PartiallyFulfilled → Fulfilled / Rejected (with a reason) / Cancelled / Closed. | [C] |
| SU-4 | **[K4] Purchase for the shortage:** a **Draft purchase order** linked to the production order and season, with: <br>• the missing quantities; <br>• the estimated unit cost; <br>• a **requested delivery date**. <br>Sending it is the purchasing approval. It is received by a purchase receipt into the kitchen store. | [B] + [N] the delivery date |
| SU-5 | **Top-up:** when a linked PO is received, the order's readiness is recalculated automatically | [B] |
| SU-6 | Production never consumes more than is available in the kitchen store (BR-9) | [B] |

### 9.3 Extra materials (FR-017) [B]

| ID | Requirement |
|---|---|
| EX-1 | Extra material on a production order: either **outside the recipe** or a **recipe increase**. Number `KXR_`, one meal, quantity, **reason category + text** (required), and a charge to **production** (in the meal cost) or **kitchen overhead** (outside it). |
| EX-2 | It is split into from kitchen store / from other warehouses / to purchase, as SU-1, with a preview of the value and its effect on cost per meal |
| EX-3 | **Approval:** <br>• auto-approved within the kitchen manager's limit (default 300 EGP, or 10% of the order's planned material cost); <br>• above the limit, approved by `Kitchen.Extras.Approve`; <br>• **the approver can't be the requester**; <br>• an unknown value always needs approval. |
| EX-4 | Approved extras become order lines marked *Extra*, and follow consumption, variance and return like recipe lines |
| EX-5 | An order can't be produced while an extra is pending approval |
| EX-6 | The same meal and item with 3 or more extras in 30 days is flagged «اقتراح تحديث الوصفة» |

---

## 10. Production execution

| ID | Requirement | Tag |
|---|---|---|
| PR-1 | **Production records** (`KRN_`): an order can have **many**. Each one records: <br>• production date; <br>• **start time** and **end time**; <br>• planned servings for this run; <br>• **actual produced servings**; <br>• **actual ingredients used** per line; <br>• **wasted ingredients** per line; <br>• responsible employee; <br>• notes. | [N] (today the order itself is the single record) |
| PR-2 | **Partial production:** the system computes the **maximum producible servings** from the kitchen store. The user may produce any quantity up to it. The remainder stays open on the order. | [N] |
| PR-3 | **On confirming a record:** <br>• the actual ingredients **and** the wasted ingredients are deducted from the kitchen store, in the central ledger [K1], voucher *Production Consumption* / *Production Waste*; <br>• the produced servings create a **meal batch** (§11); <br>• the run's cost and duration are stored. <br>All or nothing per record. | [C] |
| PR-4 | **Template ingredients:** when a line names an item template, consumption takes variants of that template from the kitchen store. **Rule:** the variant with the **largest balance** first, unless the cook picks variants on the record. | [N] |
| PR-5 | **Variance:** planned vs actual per ingredient, per record and per order. A variance over the threshold needs a reason. | [B] + [N] the reason |
| PR-6 | **[P8] Over plan or over target is normal:** a record may push the line, plan or meal above its plan or target. It is shown as information («زيادة»), with no permission and no reason required. | [N] |
| PR-7 | **Cost:** each record's cost = Σ consumed quantity × V3 moving-average rate, plus approved production-charged extras. Unvalued donated items are counted separately. Cost per serving = record cost ÷ produced servings. | [C] (V3 rates instead of batch values) |
| PR-8 | A confirmed record **can't be edited**. A reversal record (permission + reason) undoes it if its batch is untouched. | [N] |

---

## 11. Kitchen materials: retain, return, write-off

| ID | Requirement | Tag |
|---|---|---|
| KM-1 | **Retain:** unused materials simply stay in the kitchen store for later production, with no movement | [B] |
| KM-2 | **[K1] Return:** unused materials go back to a main warehouse with a **V3 transfer** (kitchen store → warehouse), linked to the order or plan when relevant | [C] (replaces the kitchen return document and the return receipt) |
| KM-3 | **Write-off** (`KMW_`): spoiled, expired or damaged raw materials. Draft → Confirmed by the KitchenManager. Reason: Expired / Spoiled / Damaged / Other. It posts to the central ledger. | [B] + [C] the ledger |
| KM-4 | **Unused vs wasted** are always kept apart (BR-12) | [B] |
| KM-5 | **Order close-out (optional):** when an order is Produced or ClosedShort, the cook may record the disposition of each remaining line in one step: retain / return / waste. The return and waste documents are then created from it. | [N] |
| KM-6 | **Reconciliation per order and per season:** issued (received), consumed, wasted in production, written off, returned, retained | [N] |

---

## 12. Finished meals and expiry

| ID | Requirement | Tag |
|---|---|---|
| MB-1 | **[K2] Meal batches stay in the kitchen module** (they are not Inventory items): one batch per **confirmed production record** | [C] (today one per order) |
| MB-2 | Batch fields: **batch number**, meal, order, plan, season, sponsor, produced, remaining, production date and time, **expiry date and time**, unit cost, status **Available / Expired / Depleted** (computed) | [B] + [N] number and status |
| MB-3 | Expiry = production time + the meal's shelf life (in hours or days) | [B] |
| MB-4 | Every batch shows its expiry countdown. The dashboard shows batches expiring within N hours (setting). | [B] |
| MB-5 | **FEFO:** distribution allocates the batch that expires first. A user with permission may pick a specific batch. | [B] + [N] the override |
| MB-6 | **[K3] Expired batches are not distributed.** The automatic expiry job wastes the remaining servings of each expired batch (system user). <br>*Alternative if the owner chooses the BRD rule:* distribution of an expired batch only with a dangerous permission + reason, with the auto-waste suspended for that batch. | [B] |
| MB-7 | **Meal waste** (`KMX_`): servings from a batch with reason Expired / Spoiled / Leftover / Other, confirmed on creation | [B] |
| MB-8 | Made = distributed + wasted + remaining, for every batch (meal ledger) | [B] |

---

## 13. Meal distribution

| ID | Requirement | Tag |
|---|---|---|
| MD-1 | **[K6] Destinations master:** type (branch, school, hospital, beneficiary centre, external point), name, address, contact, active | [N] |
| MD-2 | Distribution **modes** <br>• **Beneficiaries**: each line names a registered family member, who must be active. <br>• **Destination**: a destination from MD-1. <br>• **Bulk**: free text. | [B] Beneficiaries and Bulk · [N] Destination |
| MD-3 | **Methods:** <br>• **Direct** from the kitchen; <br>• **Transfer** to another kitchen or destination point first, then distributed there. Both keep batch traceability. | [B] Direct · [N] Transfer |
| MD-4 | Header: number `KMD_`, season, mode, destination, method, planned date, actual date, responsible employee | [C] |
| MD-5 | **Statuses:** Draft → Approved → Dispatched → Delivered, or Cancelled | [C] (today Draft → Confirmed / Cancelled) |
| MD-6 | **Lines:** meal, **requested**, **dispatched** and **delivered** quantities. Batch allocations are made at dispatch (FEFO, MB-5). A shortfall at delivery needs a reason. | [C] |
| MD-7 | **Dispatch** deducts servings from the batches, all or nothing. Distribution beyond the available servings is impossible. | [B] |
| MD-8 | **Delivery confirmation:** the receiver's name and an optional proof attachment | [N] |
| MD-9 | **Cancel after dispatch** = a reversal that returns the servings to their batches if they haven't expired; otherwise they are recorded as waste. This closes gap F11. | [N] |
| MD-10 | **History:** destination or family, meals, quantities, batches, dates, employees and delivery confirmation, all kept and searchable | [B] + [N] |

---

## 14. Reports and dashboards

### 14.1 Kept [B]

- Kitchen dashboard
- Production cost
- Production (planned vs produced)
- **R1** production order report: header, ingredients, variance, batch sources, money, timeline with durations
- **R2** season sponsor report: live while Active, frozen at close, with sponsor letters
- Sponsors (meals by sponsor)
- Distributions
- Meal waste
- Material waste / write-offs
- Returns
- Requests
- Kitchen stock
- Extras (by meal and reason, repeat flags)
- Cost visibility

### 14.2 New or changed [N] / [C]

| ID | Report | Content |
|---|---|---|
| RP-1 | **Season planning overview** | Totals plus a row per meal with the §8.2 quantities. A stacked bar of actual / open / missed against the target. |
| RP-2 | **Operational plan monitoring** | By season, meal, dates and status: planned, actual, open, missed (+ reason), over plan and execution % per plan, with its linked lines. CSV. |
| RP-3 | **Missed by reason** | Missed quantity per reason, meal and plan, with the reason text, who closed it and when |
| RP-4 | **Target and plan change history** | From the history tables |
| RP-5 | **Production cost** [C] | Planned vs actual ingredient cost, extras (production vs overhead), **waste cost**, cost per serving, **comparison between orders**, optional **additional costs** (labour, utilities) entered per order or season |
| RP-6 | **Ingredient reconciliation** | KM-6 per order, meal and season, with variance |
| RP-7 | **Production time** | Planned vs actual duration per record, **output per hour**, delays (planned date vs actual), efficiency per meal |
| RP-8 | **Distribution** [C] | Produced vs distributed vs wasted vs remaining, **by destination**, family, meal, season and date |
| RP-9 | **Expiry** | Batches approaching expiry, expired, expired quantities, and losses (value) |
| RP-10 | **R2** [C] | Adds the target, achievement and missed columns |
| RP-11 | **Schedule** | Production lines by date across meals (OP-10) |
| RP-12 | **Production line card** | §9.1a, printable (A4) and CSV per section |
| RP-13 | **Production requests** | Each request with its lines: planned vs actual quantity, dates, cost per serving, waste, over/under plan |
| RP-14 | **Per-serving cost by meal** | Actual cost of one serving and the actual per-serving recipe, by meal, across closed lines (min / average / max), compared with the recipe |
| RP-15 | **Season close reconciliation** | At close: per meal, target, planned, actual (planned and unplanned), over target, missed by reason (including the automatic «انتهاء الموسم»). Frozen with the season snapshot. |

Every report is filtered by kitchen scope and exportable (CSV) with `Kitchen.Reports.Export`.

---

## 15. Business rules (consolidated)

| # | Rule |
|---|---|
| BR-1 | Every production request, line and kitchen document has a **kitchen and a season, both mandatory**. The season is the kitchen's Active season. [P7] |
| BR-2 | **Seasonal targets and operational plans are optional.** Production never requires them. [P6] |
| BR-3 | A line is linked to its meal's season target automatically, and **optionally** to one operational plan of that meal and season [P8] |
| BR-4 | **Exceeding a plan or target is normal.** It is shown as information, and needs no permission or reason. [P8] |
| BR-5 | Lowering a target warns only, and never goes below actual (P3) |
| BR-6 | Planned quantities are never reduced. Unproduced quantity on close-short or cancel is missed, with a reason. Open plans close automatically at season close with «انتهاء الموسم». [P5, P9] |
| BR-7 | A production request has many meal lines. Each line references a meal and a **recipe version**. |
| BR-8 | Recipes support Per Meal and Per Batch. Used versions are frozen. |
| BR-9 | Requirements are calculated automatically and converted to the stock unit, both per line and per single serving |
| BR-10 | Availability is checked in this order: kitchen store, then other warehouses, then purchase |
| BR-11 | Internal shortages become transfer requests; external shortages become purchase orders |
| BR-12 | **Partial production** is supported, and actual = confirmed production records only |
| BR-13 | Production never consumes more than is available |
| BR-14 | Actual consumption and in-production waste are recorded per record |
| BR-15 | Every closed line has a frozen card: estimated vs actual quantity, dates, the per-serving recipe, cost per serving and waste [P9] |
| BR-16 | Unused materials are retained or returned by transfer. Waste is recorded apart from unused. |
| BR-17 | Every confirmed production record creates a meal batch with a production date and expiry |
| BR-18 | FEFO for distribution. Expired batches are not distributed (K3). |
| BR-19 | Distribution is recorded against a family, destination or bulk note, and against specific batches |
| BR-20 | Direct and transfer distribution are both supported |
| BR-21 | All raw material movements are in the central inventory ledger (K1). Meal movements are in the meal ledger (K2). |
| BR-22 | Recipe changes never alter confirmed production |
| BR-23 | Nothing is deleted; history is kept for audit (BR-007) |
| BR-24 | Extras follow FR-017 (reason, limit, separation of duties) |

---

## 16. Data entities

| Entity | Tag | Notes |
|---|---|---|
| Kitchens, KitchenStaff | [B] | |
| Meals | [C] | + category, unit, shelf-life unit, description |
| **MealCategories** | [N] | |
| **Recipes**, **RecipeVersions** | [N] | |
| RecipeIngredients | [C] | belong to a recipe version; + unit; template allowed |
| Seasons | [C] | + description, Cancelled |
| SeasonSponsors, SeasonReportSnapshots | [B] | |
| **SeasonMealTargets**, **SeasonMealTargetHistory** | [N] | |
| **ProductionRequests** | [C] | today's ProductionPlans, reshaped: a multi-meal request, kitchen and season mandatory (P7) |
| **OperationalPlans**, **OperationalPlanHistory** | [N] | optional one-meal plans (P1, P6) |
| ProductionOrders (= production lines), ProductionOrderLines (ingredients), ProductionOrderStatusHistory | [C] | + request, optional `SeasonMealTargetId` / `OperationalPlanId`, recipe version, frozen estimated cost and dates, new statuses |
| **ProductionLineSnapshots** | [N] | the frozen line card at close (§9.1a) |
| **ProductionRecords**, **ProductionRecordLines** | [N] | actual and waste per ingredient |
| ProductionConsumption | [C] | per record; V3 items, no batches |
| ProductionExtras, ProductionOrderPurchaseShare, ProductionOrderRequests | [B] | |
| MaterialRequests, MaterialRequestLines | [C] | fulfilled by V3 transfers |
| KitchenDeliveries, KitchenDeliveryLines | [C][K1] | replaced by the V3 transfer receive |
| KitchenStock, KitchenStockTransactions | [C][K1] | replaced by V3 balances and the ledger of the kitchen store |
| KitchenMaterialReturns + lines | [C][K1] | replaced by V3 transfers |
| MaterialWriteOffs + lines | [C] | post to the V3 ledger |
| MealBatches | [C] | per record; + number |
| MealTransactions, MealWaste | [B] | |
| **DistributionDestinations** | [N] | |
| MealDistributions, MealDistributionLines, MealDistributionAllocations | [C] | statuses, quantities, method, destination |

**Reused from Inventory V3:** Items (templates, variants, conversion), Warehouses (kitchen stores), Stock Transfers, Purchase Orders, Purchase Receipts, Stock Ledger, Stock Balances.

---

## 17. Status reference

| Object | Statuses |
|---|---|
| Season | Planned · Active · Closed · Cancelled |
| Operational plan | Draft · Approved · InProgress · Completed · CompletedShort · Cancelled |
| Production request | Draft · Approved · InProgress · Completed · PartiallyCompleted · Cancelled (derived from its lines) |
| Production line | Draft · AwaitingMaterials · AwaitingPurchase · MaterialsRejected · Ready · PartiallyProduced · Produced · ClosedShort · Cancelled |
| Production record | Draft · Confirmed · Reversed |
| Material request | Draft · Submitted · PartiallyFulfilled · Fulfilled · Rejected · Cancelled · Closed |
| Extra | PendingApproval · Approved · Rejected · Cancelled |
| Write-off | Draft · Confirmed · Cancelled |
| Meal batch | Available · Expired · Depleted (computed) |
| Distribution | Draft · Approved · Dispatched · Delivered · Cancelled |

---

## 18. Permissions (new or changed)

**New:**
- `Kitchen.MealCategories.*`
- `Kitchen.Recipes.View/Manage`
- `Kitchen.Seasons.Cancel`
- `Kitchen.Targets.View/Manage`
- `Kitchen.Plans.View/Create/Approve/Close/Cancel`
- `Kitchen.ProductionRequests.View/Create/Approve/Cancel`
- `Kitchen.Production.Record`, `Kitchen.Production.CloseShort`, `Kitchen.Production.Reverse`
- `Kitchen.Destinations.*`
- `Kitchen.Distributions.Approve/Dispatch/Deliver/Cancel`
- `Kitchen.Distributions.PickBatch`

**Unchanged:** the existing `Kitchen.*` strings are reused where the meaning holds. They are never renamed; obsolete ones are retired.

**Removed from Inventory:** the `Kitchen.Store.Operate` alternatives on Inventory endpoints (INV3 C3). Kitchen-store operations go through V3 transfers under Inventory permissions, plus kitchen scope.

---

## 19. Open decisions

| # | Decision | Recommendation (used in this BRD) |
|---|---|---|
| **K1** | Raw materials in the central inventory ledger | **Yes.** The kitchen store is a V3 warehouse. Supply and returns are V3 transfers. Consumption, waste and write-offs post V3 vouchers. KitchenStock and KitchenDeliveries are retired. |
| **K2** | Finished meals in Inventory | **No.** Meals stay as kitchen batches (expiry by the hour, FEFO), because V3 removed batches on purpose. |
| **K3** | Distributing expired meals | **Blocked**, with the expiry job auto-wasting them (food safety) |
| **K4** | Purchase request | A Draft PO is the request; Send is the approval. Add a requested delivery date. |
| **K5** | Season scope | **One kitchen per season** (as today) |
| **K6** | Destinations | Add the destinations master **and keep** the beneficiaries and bulk modes |

**Decided (2026-11-14):**
- **P1:** an operational plan is for one meal.
- ~~P2: exceed permissions~~ **superseded by P8.**
- **P3:** lowering a target warns only.
- **P4:** the quick request is kept. It needs no target (P6).
- **P5:** planned and actual are kept apart; missed quantity carries a reason.
- **P6:** seasonal targets and operational plans are **optional**.
- **P7:** the **production request** (many meals, a quantity each) is the core document. **Kitchen and season are mandatory.**
- **P8:** each line links to its target automatically, and optionally to an operational plan. **Exceeding is normal**: information only, no permission.
- **P9:** each line has a full card. At the end of a line or of the season, the figures **reconcile automatically**: the frozen line card, and open plans closed at season close with «انتهاء الموسم».

---

## 20. Traceability to the source BRDs

| Source | Covered by |
|---|---|
| Kitchen BRD §3.1 Meals | ME-1…6 |
| §3.2 Recipes | RC-1…6 |
| §4 Seasons | SE-1…8 |
| §5 Seasonal planning | ST-1…7, OP-1…15, §8 |
| §6 Production orders, partial production | PQ-1…10, §9.1a, PR-1…2 |
| §7 Procurement and inventory | SU-1…6 |
| §8 Execution | PR-1…8 |
| §9 Returns and waste | KM-1…6 |
| §10 Batches and expiry | MB-1…8 |
| §11 Distribution | MD-1…10 |
| §12 Reports | RP-1…11, §14.1 |
| §13 Business rules 1–22 | BR-1…24 |
| Planning BRD §2 Seasonal plan | ST-1…7 |
| Planning BRD §3 Operational plan | OP-1…10, PQ-3…4 |
| Planning BRD §4 Relationship | BR-2, BR-3 |
| Planning BRD §5 Validations | ST-4…5, OP-5…8, PR-6, BR-4…6 (over-planning and over-production are allowed by P8) |
| Planning BRD §6 Monitoring | RP-1…4, RP-12…15 |
| Planning BRD §7 Example | §8.4 |
| Current features not in either BRD (kept) | KC-1…4, ME-4, SE-3…7, EX-1…6, MB-6…8, MD-2 (beneficiaries), §14.1 |

---

## 21. Change log and review notes

### v1.1 (2026-11-14): owner decisions P6–P9

| Change | Why it's sound | Watch-outs (handled above) |
|---|---|---|
| Planning is **optional** (P6) | Most real kitchen days are ad-hoc. Forcing a plan first would make users create fake plans. | A meal's "actual" must still count **all** production, so achievement isn't understated. That is why §8.2 counts unlinked lines and shows them as «إنتاج غير مخطط». |
| **Production request with many meals** is the core document; kitchen + season mandatory (P7) | It matches how the kitchen works (one day's cooking = several dishes) and keeps today's release flow. Mandatory season keeps every serving inside the season numbers, even without targets. | **Production line** = today's production order, renamed. Request statuses are **derived** from the lines, so there is no second source of truth. |
| Optional link from a line to the target and plan; **exceeding is normal** (P8) | Over-producing for more beneficiaries is good news, not an error. A permission would only slow the cook down. | Exceeding is still **visible**: «زيادة» on the line, the plan, the meal and the season reports, so management sees it. The target link is automatic, so nobody has to remember it. The plan link is suggested by date. |
| **Line card** with estimated vs actual, per-serving recipe and cost, waste; **automatic reconciliation** at the end of a line or season (P9) | Gives the "cost and recipe of one meal" the owner asked for, and removes manual tidying at season end | The estimated cost and dates are **frozen at approval**, so "estimated vs actual" compares against what was known then. Lines must still be closed before the season closes (they hold stock); only **plans** close automatically. |

**Superseded:** P2 (the two exceed permissions) and the earlier rule that a quick request needs a target.
