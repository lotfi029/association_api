# Kitchen Management Module: Business Requirements Document (consolidated)

**Version:** 1.4, 2026-11-14. v1.2 added the owner changes D1–D6 and the review findings R1–R10. v1.3 added D7 (an operational plan ends as **Completed** or **Closed** at its end date). v1.4 adds **D8: everything in the kitchen can be deleted** (§19, change log in §22).
**Code review:** `KITCHEN-CODE-REVIEW.md` · **Implementation:** `KITCHEN-V2-IMPLEMENTATION-PLAN.md` + `KITCHEN-V2-IMPLEMENTATION-PROMPT.md`
**Prototype:** `KITCHEN-PROTOTYPE.html` (kitchen + Inventory V3 together)
**Organisation:** رواد للأعمال الخيرية
**Status:** draft for owner approval. Decisions K1–K6 (§20) are still open, and every requirement that depends on one is marked.
**Visual workflows:** `KITCHEN-WORKFLOWS-VISUAL.html`

**What this document merges:**
1. **The current kitchen module** as built (`kit` schema). Nothing that works today is lost.
2. **The new Kitchen BRD:** meals, recipes, seasons, production, procurement, returns, batches, distribution and reports.
3. **The Seasonal and Operational Planning BRD**, with the owner's decisions P1–P9 and D1–D6 (2026-11-14).
4. **Inventory V3** (`INVENTORY-V3-*`), which the kitchen is rebuilt on.

**Requirement tags:**

| Tag | Meaning |
|---|---|
| **[B]** | Built today and kept |
| **[C]** | Built today and **changed** by this BRD |
| **[N]** | **New** |
| **[K#]** | Depends on open decision K# (§20). The text follows the recommended option. |
| **[P#] / [D#]** | Owner decisions (decided) |
| **[R#]** | Added from the review (§22). The owner may reject any of them. |

---

## 1. Purpose and scope

The module manages the whole life of cooked food in the association's kitchens:
- kitchens and staff;
- meals and recipes;
- seasons with **optional** planning (meal plans and operational plans);
- **production requests** with one line per meal;
- ingredient supply from Inventory and purchasing;
- production runs;
- kitchen materials: consumption, returns and waste;
- ready-meal batches and expiry;
- distribution;
- cost, time and progress reporting.

**Questions it answers:**
- What was planned, actually produced, still open, and missed? Per line, plan, meal and season.
- What did each line need, receive, consume, waste and return?
- What is the **cost and actual recipe of one serving**?
- Where did every serving go: to whom, from which batch and sponsor, and when does it expire?

**Out of scope:** accounting entries (Finance), notifications (dashboards and badges only), and a procurement approval workflow beyond §10.4.

---

## 2. Users and roles

| Role | Main use |
|---|---|
| **KitchenManager** | Meals, recipes, seasons, plans, production requests, approvals inside the kitchen, extras, write-offs, deletes (with permission) |
| **Cook** | Production runs, kitchen receiving, material requests, returns, distributions, meal waste |
| **Storekeeper / InventoryManager** (Inventory) | Fulfilling transfer requests to the kitchen, receiving returns, purchase receipts |
| **FinanceManager** | Approving extras above the limit (FR-017) |
| **Admin** | Everything |

**Scope rule [B]:** a user works only on the kitchens they are assigned to, unless they hold `ViewAll` / `OperateAll`. Out-of-scope access returns *not found*.

---

## 3. General principles

| ID | Requirement | Tag |
|---|---|---|
| G-1 | Interface and data in **Arabic only** | [B] |
| G-2 | **[D8] Everything can be deleted (§19).** A record with no effects is removed at once. A record with effects is removed **together with its effects**: its dependent records are deleted with it, its Inventory documents are cancelled (exact reversal), and every figure that used it is recalculated. A delete always shows a **preview** first, needs the delete permission, a confirmation and a **reason**, and writes a **DeletionLog** row with a full snapshot. | [N] (D1 → D8) |
| G-3 | Inventory ledger rows (`inv`) are **never** physically deleted: a kitchen delete cancels the Inventory document, which writes exact reversing rows. Kitchen-owned rows (meal ledger, status history) are deleted together with the record they belong to, and kept in the DeletionLog snapshot. | [C] (D8) |
| G-4 | **Document numbers:** <br>• `KPQ_` request; <br>• `KPO_` line; <br>• `KRN_` run; <br>• `KOP_` operational plan; <br>• `KMR_` material request; <br>• `KMW_` write-off; <br>• `KMX_` meal waste; <br>• `KMD_` distribution; <br>• `KXR_` extra; <br>• `SEA_` season; <br>• `MEAL_` meal; <br>• `RCP_` recipe. <br>A deleted draft's number is **not reused**. | [B] + [N] |
| G-5 | **[P7]** Every production request and kitchen document has a **kitchen and a season, both mandatory**. With no Active season, new documents can't be created. | [B] |
| G-6 | Every status change of a plan, request, line, run or distribution is kept in a **status history** | [B] lines · [N] others |
| G-7 | IDs from other modules are stored as references without database links, and checked through the owning module | [B] |
| G-8 | **Concurrency:** no over-consumption, no over-distribution and no double posting under simultaneous use | [B] |
| G-9 | Quantities follow the unit's fraction rule. **Servings are always whole numbers.** | [B] |

---

## 4. Kitchen configuration

### 4.1 Kitchens and staff [B]

| ID | Requirement |
|---|---|
| KC-1 | A **kitchen** is a physical site, with an Arabic name and an active flag |
| KC-2 | **Staff** link employees to kitchens (many-to-many). This defines a user's kitchen scope. |
| KC-3 | A kitchen with an Active season can't be deactivated |
| KC-4 | **Staff dashboard:** who works where, and who is on leave today (from HR) |
| KC-5 | **[C][K1]** Each kitchen has **one kitchen store**: an Inventory V3 warehouse with `KitchenId` and *requires receiving*. Raw materials live there. **[R1]** One store per kitchen; a second store needs an explicit owner decision. |

### 4.2 Meals

| ID | Requirement | Tag |
|---|---|---|
| ME-1 | Meal fields: **code** (`MEAL_0001`, automatic), **name**, **category**, **unit** (serving, box…; whole numbers only), **shelf life + its unit** (hours or days), **description**, status | [B] code, name, status, shelf life · [N] the rest |
| ME-2 | **Meal categories:** a lookup | [N] |
| ME-3 | **[D2] A meal has no sponsor or donor.** Sponsorship is set on the **production request and its lines** (§9). | [C] (today a meal has a default sponsor) |
| ME-4 | An inactive meal can't be planned or requested. Its existing batches can still be distributed or wasted. | [B] |
| ME-5 | Expiry is stored only on batches, never on the meal | [B] |

### 4.3 Recipes

| ID | Requirement | Tag |
|---|---|---|
| RC-1 | A **recipe** is its own record: `RCP_`, name, meal, **type** (*Per Meal* / *Per Batch*), **batch size** (servings, Per Batch only), status. A meal can have many recipes, with **one active**. | [C] |
| RC-2 | **Ingredients:** an item or an item **template** ("any rice"), a quantity, a **unit** (any unit that converts to the item's stock unit through V3), and a status | [C] |
| RC-3 | **Requirements:** <br>• Per Meal: `qty × servings`; <br>• Per Batch: `qty × ceil(servings ÷ batch size)`. <br>Both are converted to the stock unit. The **per-serving** quantity is always shown too. | [C] |
| RC-4 | **Versions:** a recipe used by any production line is frozen. Editing it creates **version n+1**. Lines keep the version they used. | [N] |
| RC-5 | Recipe changes never alter confirmed production | [B] |

---

## 5. Seasons

| ID | Requirement | Tag |
|---|---|---|
| SE-1 | Fields: `SEA_` code, name, **kitchen** [K5], start, estimated end, actual end, **description**, status | [B] + [N] description |
| SE-2 | **Statuses:** Planned → Active → Closed, or **Cancelled** | [B] + [N] Cancelled |
| SE-3 | **At most one Active season per kitchen.** Activating a season activates the kitchen and its store. | [B] |
| SE-4 | **Close check:** the blockers below, each with a one-click way out. <br>• open production lines; <br>• open material requests and transfers; <br>• draft documents; <br>• open POs; <br>• batches with remaining servings; <br>• the kitchen store's balance, **[R2]** which can be either returned or **carried over** to the kitchen's next season without any movement. | [B] + [C] carry-over |
| SE-5 | **Close:** <br>• open operational plans are **completed automatically** (§7, OP-7); <br>• the season goes to Closed; <br>• the kitchen and its store are deactivated, unless carry-over was chosen; <br>• staff links are kept; <br>• the season report and the planning reconciliation are **frozen**. | [B] + [N] |
| SE-6 | **Cancel:** only if nothing was produced. It cancels the season's open plans and requests. | [N] |
| SE-7 | **Season sponsors:** role, contribution and pledge. Shown in the season report and the thank-you letters. | [B] |

---

## 6. Season planning: the meal plan (optional) [P6]

**Hierarchy [D4]:**

```
Season
 └─ Meal plan («الخطة الرئيسية للوجبة»)   one per meal per season; target optional
     └─ Operational plans                 zero or more, each for that meal
         └─ Production lines              link optional
```

The **meal plan** is the main plan of a meal in the season. Every operational plan of that meal **derives from it**, so its row always shows the **total numbers** of all its children.

| ID | Requirement | Tag |
|---|---|---|
| MP-1 | **Meal plan:** season + meal (unique), **target quantity (optional)**, notes | [N] |
| MP-2 | **Created automatically** the first time an operational plan or a production line is created for a meal that has no meal plan in the season. It starts with no target. It can also be created by hand, with a target. | [N] (D4) |
| MP-3 | **Target changes:** any time, with a reason. **[D3] The target may be set below the actual produced quantity, or below the committed quantity.** The result is shown as «زيادة عن المستهدف», with a warning only. | [N] |
| MP-4 | **History:** every add, change or remove, with the old value, new value, reason, user and time (insert-only) | [N] |
| MP-5 | **Delete** at any time (§19). Its operational plans are deleted with it; its lines stay and become unplanned. | [N] (D8) |
| MP-6 | **Season view:** totals across meals, plus one row per meal plan. Each row expands to its operational plans, and each plan expands to its lines. The figures are defined in §8. | [N] |

---

## 7. Operational plans (optional) [P1, P6]

| ID | Requirement | Tag |
|---|---|---|
| OP-1 | One **meal** in one **season**, always under that meal's **meal plan** (MP-2). Fields: `KOP_`, name, planned quantity, **start and end dates**, description. | [N] |
| OP-2 | **Meal card on create:** the meal plan's target, planned total, actual, open, missed and remaining | [N] |
| OP-3 | **Statuses:** Draft → Approved → InProgress → **Completed** (achieved) or **Closed** (not achieved), or Cancelled | [N] |
| OP-4 | **Many operational plans per meal**, all rolled up into the meal plan (D4) | [N] |
| OP-5 | **[P8] Exceeding is normal.** It is shown as an information note and in the reports. No permission is needed. | [N] |
| OP-6 | Editing: while Draft or Approved, the quantity and dates; while InProgress, the dates only | [N] |
| OP-7 | **[D5 + D7] Automatic end at the end date.** The plan stays InProgress until its **end date** (reaching the quantity early does not end it; over plan is normal). On the day after the end date (daily job), or when the season closes: <br>• **actual ≥ planned → Completed** («مكتمل»); <br>• **actual < planned → Closed** («مغلق»), and **missed = planned − actual** is frozen with the system reason «انتهت المدة دون تحقيق المخطط». A user **may** later add a reason category and text (optional, P5). <br>**Late production:** a confirmed run of a linked line dated after the end date still counts in the plan's actual. If it brings a Closed plan to its planned quantity, the plan moves to **Completed** and missed becomes 0. At **season close** every status is final. | [C] |
| OP-8 | **Cancel** by hand, with a reason. What was produced stays; the rest becomes missed. | [N] |
| OP-9 | **Delete** at any time (§19). Its linked lines stay and become unplanned; the meal plan totals are recalculated. | [N] (D8) |
| OP-10 | **Schedule view** («جدول الإنتاج»): production lines by date, across meals | [N] |

---

## 8. Planning quantities (one definition everywhere)

### 8.1 Operational plan (counts only the lines linked to it)

| Quantity | Definition |
|---|---|
| Planned | the plan's quantity, never reduced |
| Actual | Σ servings produced by the confirmed runs of the linked lines |
| Open | max(0, Planned − Actual) while the plan is Approved or InProgress |
| Missed | max(0, Planned − Actual), set when the plan is **Closed** or Cancelled (always 0 when Completed) |
| Over plan | Actual − Planned, when > 0 (normal) |
| Execution % | Actual ÷ Planned |

### 8.2 Meal plan (the main plan): the total of its children **plus** unlinked production

| Quantity | Definition |
|---|---|
| Target | optional («—» when there is none) |
| Planned total | Σ Planned of all its operational plans |
| **Actual** | Σ confirmed production of **every** line of that meal in the season, linked to a plan or not |
| of which **unplanned** | actual from lines that aren't linked to any operational plan |
| Open / Missed | Σ over its plans. Missed is also broken down by reason. |
| Committed | Actual + Open |
| Remaining target / unplanned | max(0, Target − Actual) / max(0, Target − Committed), when a target exists |
| Over target | Actual − Target, when > 0 (normal; D3) |
| Achievement % | Actual ÷ Target |

The **season totals** are the sums of the meal plans.

### 8.3 Missed reasons (optional annotation, D5)

The default is the system reason «انتهت المدة دون تحقيق المخطط». It can be edited to one of:
- نقص خامات (materials not available)
- تأخر الشراء (purchase delay)
- نقص عمالة (staff shortage)
- عطل بالمطبخ (equipment or kitchen problem)
- عدد مستفيدين أقل (fewer beneficiaries)
- تغيير من الراعي/التمويل (sponsor or funding change)
- انتهاء الموسم (season ended)
- أخرى (other)

Free text can be added.

### 8.4 Example (one meal: chicken and rice)

| Step | Event | Target | Planned | Actual | unplanned | Open | Missed |
|---|---|---:|---:|---:|---:|---:|---:|
| 1 | Plan A 3,000 (1–10 Dec). A line linked to A produces 2,000. | 10,000 | 3,000 | 2,000 | 0 | 1,000 | 0 |
| 2 | Plan B 2,000 (11–20 Dec) | 10,000 | 5,000 | 2,000 | 0 | 3,000 | 0 |
| 3 | A line with **no plan** produces 500 | 10,000 | 5,000 | 2,500 | 500 | 3,000 | 0 |
| 4 | 11 Dec: A's end date has passed with 2,000 of 3,000, so A becomes **Closed** (D7) | 10,000 | 5,000 | 2,500 | 500 | 2,000 | 1,000 «انتهت المدة» |
| 5 | A line linked to B produces 2,600 (over plan by 600). 21 Dec: B's end date passes with 2,600 ≥ 2,000, so B becomes **Completed** | 10,000 | 5,000 | 5,100 | 500 | 0 | 1,000 |
| 6 | Target lowered to 4,000 (D3: allowed, with a warning) | 4,000 | 5,000 | 5,100 | 500 | 0 | 1,000 · over target 1,100 |

---

## 9. Production requests and lines [P7, D2]

| ID | Requirement | Tag |
|---|---|---|
| PQ-1 | **Request header:** `KPQ_`, **kitchen***, **season***, requested date, production date or period, **sponsor** (supplier or donor; optional, and the default for its lines), description, responsible employee | [C] |
| PQ-2 | **Lines** (`KPO_`): meal, servings, planned production date, **sponsor** (from the request by default, editable per line), recipe + version | [C] |
| PQ-3 | **Planning link per line (optional):** <br>• the meal plan is linked automatically, and created if it's missing (MP-2); <br>• the user **may** pick one of that meal's open operational plans; the plan whose period covers the line's date is suggested; <br>• the link can be changed until the line's first confirmed run. | [N] |
| PQ-4 | Going over a plan or target only shows an information note (P8) | [N] |
| PQ-5 | **Request status** is derived from its lines: Draft → Approved → InProgress → Completed / PartiallyCompleted / Cancelled | [C] |
| PQ-6 | **Line status:** Draft, AwaitingMaterials, AwaitingPurchase, MaterialsRejected, Ready, PartiallyProduced, Produced, ClosedShort (with a reason), Cancelled | [B] + [N] |
| PQ-7 | **Approve:** <br>• the requirements are calculated per line; <br>• the supply split runs (§10); <br>• each line's **estimated cost and estimated dates are frozen**. | [C] |
| PQ-8 | **Quick request:** one meal + a quantity, in one step. No planning is needed. | [C] |
| PQ-9 | A line's quantity is locked after its first confirmed run. To change it, close the line short or add a new line. | [N] |
| PQ-10 | **Line ingredients** are copied from the recipe version, as the planned total and **per serving**. The actual quantity can be adjusted; above the variance threshold, a reason is required. Approved extras are added as extra lines. | [C] |
| PQ-11 | **Delete** a request or a single line at any time (§19). Everything under it goes with it: runs, batches, distributions of those batches, material requests, transfers (cancelled in Inventory), POs (cancelled), extras and write-offs that reference it. | [N] (D8) |
| PQ-12 | **Sponsor flow [D2]:** line sponsor → its runs → its batches → its distributions. Sponsor reports group at line level. | [C] |

### 9.1 The production line card («ملف بند الإنتاج») [P9]

One page per line. It is **live while the line is open and frozen when it closes**.

| Section | Content |
|---|---|
| Header | Request, line, kitchen, season, meal, recipe + version, **sponsor**, status, and the meal plan and operational plan (if any) with this line's share |
| Quantities | Planned, produced, open, missed (with reason), over plan, number of runs |
| Dates | Requested; planned; **estimated ready** (the latest expected arrival among its transfers and POs); **actual start and end**; delay in days; production hours |
| **Materials balance** (§12.3) | Per ingredient: **received for the line − returned from the line − consumed − wasted = retained**, with the **per serving** figure next to the recipe's |
| Cost | **Estimated** (frozen at approval), total and per serving; **actual**, total and **per single serving**; waste cost; extras (production or overhead); unvalued donated items; variance |
| **One serving** | The **actual recipe of one serving** and its **actual cost**: the line's final result |
| Supply | Material requests, transfers (sent, received, shortfall), POs (requested vs received date), returns, extras |
| Runs | For each run: date, start–end, planned, produced, waste, employee, cost |
| Batches and outflow | Batches, each with distributed / wasted / remaining, expiry and receivers |
| Timeline | Every status change, with durations |

**Closing a line:**
- **Produced:** automatic once produced ≥ planned, after the materials disposition (KM-5);
- **ClosedShort:** by hand, with a reason.

The card is then frozen.

---

## 10. Material supply

| ID | Requirement | Tag |
|---|---|---|
| SU-1 | Availability is checked per line, in this order: the **kitchen store**, then other internal warehouses, then purchase. No zero-quantity lines are created, and nothing is duplicated against what is already open. | [B] logic · [C] sources |
| SU-2 | **[K1]** Internal supply is a **V3 two-step transfer** into the kitchen store, carrying **the request and line reference**. <br>• Inventory dispatches, and the goods are in transit. <br>• The kitchen confirms receipt; a shortfall needs a reason. <br>• Goods are usable only after receipt. | [C] |
| SU-3 | **Material request** (`KMR_`): the kitchen's ask. Submitting it creates the transfer request. Statuses: Draft → Submitted → PartiallyFulfilled → Fulfilled, or Rejected (with a reason), Cancelled, Closed. A Draft can be deleted (§19). | [C] |
| SU-4 | **[K4] Purchase:** a Draft PO linked to the request and line, with the missing quantities, estimated cost and a **requested delivery date**. Sending it is the approval. A purchase receipt brings the goods into the kitchen store. | [B] + [N] date |
| SU-5 | When a linked PO is received, the line's readiness is recalculated automatically | [B] |
| SU-6 | **[R3] Attribution:** whatever a transfer or receipt brings in is attributed to the **line** it references. Unreferenced stock in the kitchen store is **shared**. A line consumes its attributed stock first, then shared stock. | [N] |

### 10.4 Extra materials (FR-017) [B]

| ID | Requirement |
|---|---|
| EX-1 | An extra is outside the recipe or a recipe increase. It has `KXR_`, the line, the quantity, a **reason category + text**, and a charge (production or overhead). |
| EX-2 | It is split as in SU-1, with a preview of its value and its effect on the cost per serving |
| EX-3 | **Approval:** <br>• automatic within the limit (300 EGP, or 10% of the planned material cost); <br>• above the limit, `Kitchen.Extras.Approve`; <br>• the approver can't be the requester; <br>• an unknown value always needs approval. |
| EX-4 | Approved extras become *Extra* ingredient lines |
| EX-5 | A line can't be produced while one of its extras is pending |
| EX-6 | The same meal and item with 3 or more extras in 30 days is flagged «اقتراح تحديث الوصفة» |

---

## 11. Production runs (partial production)

| ID | Requirement | Tag |
|---|---|---|
| PR-1 | **Runs** (`KRN_`), many per line. Each has a date, **start and end time**, planned servings, **actual servings**, actual ingredients, **wasted ingredients**, employee and notes. | [N] |
| PR-2 | The system shows the **maximum producible servings** from what is available. Any quantity up to that can be produced; the rest stays open. | [N] |
| PR-3 | **Confirming a run** (all or nothing): <br>• consumption and waste are deducted from the kitchen store [K1]; <br>• a **meal batch** is created (§13); <br>• cost and duration are recorded. | [C] |
| PR-4 | **Template ingredients:** the variant with the largest balance is used first, unless the cook picks one | [N] |
| PR-5 | **Variance:** planned vs actual per ingredient and per serving. Above the threshold, a reason is required. | [B] + [N] |
| PR-6 | Going over the plan or target is normal (P8) | [N] |
| PR-7 | **Cost** = Σ consumed × V3 moving-average rate, plus extras charged to production. Unvalued donated items are counted separately. Cost per serving = cost ÷ servings. | [C] |
| PR-8 | A run can be **deleted** at any time (§19): its Inventory issue and waste documents are cancelled (the materials return to the kitchen store and to the line), its batch is deleted, and any distribution or meal waste of that batch is deleted first, as part of the same delete. | [N] (D8) |

---

## 12. Kitchen materials: retain, return, waste

| ID | Requirement | Tag |
|---|---|---|
| KM-1 | **Retain:** leftovers stay in the kitchen store, with no movement | [B] |
| KM-2 | **[D6] Returns** go back to a main warehouse by **V3 transfer**, in two kinds: <br>• **(a) return from a production request or line:** it carries the request and line reference, and the quantity is **subtracted from that line's materials balance and its issued total**; <br>• **(b) general kitchen return:** no reference; it reduces only the kitchen store's shared stock. | [C] |
| KM-3 | A line return can't be more than that line's **received − consumed − wasted − already returned** | [N] |
| KM-4 | **Write-off** (`KMW_`): Expired / Spoiled / Damaged / Other. Draft → Confirmed by the KitchenManager. It posts to the central ledger. It may reference a line, and then it counts as that line's waste. | [B] + [C] |
| KM-5 | **Line close-out:** when a line ends, each remaining ingredient gets a disposition in one step: retain, return (creates a KM-2a transfer) or waste (creates a write-off) | [N] |
| KM-6 | Unused and wasted quantities are always kept apart | [B] |

### 12.3 The line materials balance [D6]

For each ingredient of a line:

```
Received for the line       (transfers and purchase receipts that reference it)
 − Returned from the line   (KM-2a)
 − Consumed                 (confirmed runs)
 − Wasted                   (waste in runs + write-offs that reference the line)
 = Retained                 (still in the kitchen store, attributed to the line)
```

- **Net issued** = received − returned. This is what the line really took from Inventory, and the base of the "issued vs consumed" reports.
- **Cost** uses consumption only, so a return never inflates a meal's cost.

---

## 13. Ready meals and expiry

| ID | Requirement | Tag |
|---|---|---|
| MB-1 | **[K2]** Meal batches stay in the kitchen module, with **one batch per confirmed run** | [C] |
| MB-2 | Batch fields: **number**, meal, line, request, season, **sponsor (from the line)**, produced, remaining, production time, **expiry**, unit cost, status (Available / Expired / Depleted) | [B] + [N] |
| MB-3 | Expiry = production time + the meal's shelf life | [B] |
| MB-4 | A countdown on screen. The dashboard shows batches expiring within N hours. | [B] |
| MB-5 | **FEFO** for distribution; a user with permission can override the batch | [B] + [N] |
| MB-6 | **[K3]** Expired batches are not distributed. The expiry job wastes them automatically. | [B] |
| MB-7 | **Meal waste** (`KMX_`): Expired / Spoiled / Leftover / Other | [B] |
| MB-8 | Made = distributed + wasted + remaining | [B] |

---

## 14. Meal distribution

| ID | Requirement | Tag |
|---|---|---|
| MD-1 | **[K6] Destinations:** type (branch, school, hospital, centre, external point), name, address, contact, active. A destination can be deleted (§19); its distributions keep a text copy of its name. | [N] |
| MD-2 | **Modes:** **Beneficiaries** (named, active family members); **Destination**; **Bulk** (free text) | [B] + [N] |
| MD-3 | **Methods:** **Direct**, or **Transfer** to another kitchen or point and distributed from there. Batch traceability is kept either way. | [B] + [N] |
| MD-4 | Header: `KMD_`, season, mode, destination, method, planned and actual dates, employee | [C] |
| MD-5 | **Statuses:** Draft → Approved → Dispatched → Delivered, or Cancelled | [C] |
| MD-6 | **Lines:** meal, with requested, dispatched and delivered quantities. Batches are allocated at dispatch (FEFO). A shortfall at delivery needs a reason. | [C] |
| MD-7 | Dispatch deducts the batches, all or nothing | [B] |
| MD-8 | **Delivery confirmation:** the receiver's name and an optional proof attachment | [N] |
| MD-9 | **Cancel after dispatch:** a reversal returns the servings to their batches if those haven't expired; otherwise the servings become waste | [N] |
| MD-10 | A distribution can be deleted at any time (§19): its servings go back to their batches (or to waste if the batch has expired since). | [N] (D8) |

---

## 15. Reports and dashboards

**Kept [B]:**
- the kitchen dashboard;
- production cost;
- production (planned vs produced);
- R1 per line (with its timeline);
- R2 season sponsors (frozen, with letters);
- sponsors;
- distributions;
- meal waste;
- material write-offs;
- returns;
- requests;
- kitchen stock;
- extras;
- cost visibility.

**New or changed:**

| ID | Report | Content |
|---|---|---|
| RP-1 | **Season planning overview** | Season → meal plans → operational plans → lines, expandable at each level. The §8 figures, with a stacked bar of actual / open / missed against the target. |
| RP-2 | **Operational plans** | By season, meal, dates and status: planned, actual, open, missed (with reason), over plan, execution % |
| RP-3 | **Missed by reason** | By meal and plan, including «انتهت المدة دون تحقيق المخطط» and the reasons added by users |
| RP-4 | **Planning history** | Changes to targets and plans |
| RP-5 | **Production cost** | Estimated vs actual, waste cost, **cost per serving**, comparison between lines, optional additional costs (labour, utilities) |
| RP-6 | **Materials reconciliation** | Per line, meal and season: received, returned, net issued, consumed, wasted, retained |
| RP-7 | **Production time** | Planned vs actual dates, run durations, **servings per hour**, delays |
| RP-8 | **Distribution** | Produced / distributed / wasted / remaining, by destination, family, meal, season and sponsor |
| RP-9 | **Expiry** | Batches approaching expiry, expired batches, and losses |
| RP-10 | **R2** | Adds the targets, achievement and missed figures |
| RP-11 | **Schedule** | Lines by date |
| RP-12 | **Production line card** | §9.1, printable |
| RP-13 | **Production requests** | Each request with its lines: planned vs actual, dates, cost per serving, waste, over or under plan |
| RP-14 | **Cost per serving by meal** | Minimum / average / maximum across closed lines, compared with the recipe |
| RP-15 | **Season close reconciliation** | Frozen at close |
| RP-16 | **Deletions log** | Every delete (G-2): who, when, what and why |

---

## 16. Business rules

| # | Rule |
|---|---|
| BR-1 | Kitchen and season are mandatory on every production request and kitchen document (P7) |
| BR-2 | Meal plans and operational plans are optional (P6) |
| BR-3 | Every operational plan sits under its meal's **meal plan**. The meal plan shows the total of all its plans, plus unlinked production. (D4) |
| BR-4 | A line links to its meal plan automatically, and to an operational plan optionally (P8) |
| BR-5 | Exceeding a plan or target is normal, and is shown as information (P8) |
| BR-6 | A target can be set to any value, including below actual. This gives a warning only. (D3) |
| BR-7 | Operational plans **end automatically at their end date** (or at season close): **Completed** if actual ≥ planned, otherwise **Closed** with missed = planned − actual. Late production from linked lines can turn Closed into Completed until the season closes. The missed reason is optional. (D5, D7) |
| BR-8 | A meal has no sponsor; sponsorship is set on the request and its lines (D2) |
| BR-9 | Recipes support Per Meal and Per Batch. A version that has been used is frozen. |
| BR-10 | Supply is checked in this order: kitchen store, then other warehouses, then purchase. Transfers and POs reference the line. |
| BR-11 | Partial production is supported. Actual = confirmed runs. |
| BR-12 | Nothing is consumed beyond what is available |
| BR-13 | **A return that references a request or line is subtracted from that line's materials and its issued total** (D6) |
| BR-14 | Waste is recorded apart from unused materials |
| BR-15 | Every confirmed run creates a batch with an expiry. FEFO applies, and expired batches are not distributed (K3). |
| BR-16 | Every distribution is recorded against a family, destination or bulk note, and against specific batches |
| BR-17 | Raw materials are in the central ledger (K1); meals are in the meal ledger (K2) |
| BR-18 | **Everything can be deleted (§19)**, with a preview, a reason and a DeletionLog snapshot. Inventory documents are cancelled, never physically deleted. (D8) |
| BR-19 | Every closed line has a frozen card (P9) |
| BR-20 | Extras follow FR-017 |

---

## 17. Data entities

| Entity | Tag | Notes |
|---|---|---|
| Kitchens, KitchenStaff | [B] | |
| Meals | [C] | + category, unit, shelf-life unit, description. **The sponsor is removed** (D2). |
| MealCategories | [N] | |
| Recipes, RecipeVersions, RecipeIngredients | [N] / [C] | |
| Seasons | [C] | + description, Cancelled, carry-over flag |
| SeasonSponsors, SeasonReportSnapshots | [B] | |
| **SeasonMealPlans**, **SeasonMealPlanHistory** | [N] | the main plan per meal; the target can be empty (D3, D4) |
| **OperationalPlans**, **OperationalPlanHistory** | [N] | under a meal plan; ends automatically as Completed or Closed (D5, D7) |
| **ProductionRequests** | [C] | today's ProductionPlans reshaped, + sponsor |
| ProductionOrders (lines), ProductionOrderLines (ingredients), ProductionOrderStatusHistory | [C] | + request, meal plan, optional operational plan, sponsor, recipe version, frozen estimates |
| **ProductionRuns**, **ProductionRunLines** | [N] | |
| **ProductionLineSnapshots** | [N] | the frozen line card |
| ProductionConsumption | [C] | per run |
| ProductionExtras, ProductionOrderPurchaseShare, ProductionOrderRequests | [B] | |
| MaterialRequests + lines | [C] | |
| KitchenDeliveries, KitchenStock (+ transactions), KitchenMaterialReturns | [C][K1] | replaced by V3 transfers, balances and the ledger |
| **LineMaterialAttribution** (view or table) | [N] | the §12.3 balance per line and ingredient (R3) |
| MaterialWriteOffs + lines | [C] | + an optional line reference |
| MealBatches | [C] | one per run; + number; + sponsor from the line |
| MealTransactions, MealWaste | [B] | |
| DistributionDestinations | [N] | |
| MealDistributions, lines, allocations | [C] | |
| **DeletionLog** | [N] | the G-2 audit rows (R4) |

---

## 18. Statuses

| Object | Statuses |
|---|---|
| Season | Planned · Active · Closed · Cancelled |
| Operational plan | Draft · Approved · InProgress · Completed (automatic, achieved) · Closed (automatic, not achieved) · Cancelled |
| Production request | Draft · Approved · InProgress · Completed · PartiallyCompleted · Cancelled (derived from its lines) |
| Production line | Draft · AwaitingMaterials · AwaitingPurchase · MaterialsRejected · Ready · PartiallyProduced · Produced · ClosedShort · Cancelled |
| Production run | Draft · Confirmed · Reversed |
| Material request | Draft · Submitted · PartiallyFulfilled · Fulfilled · Rejected · Cancelled · Closed |
| Extra | PendingApproval · Approved · Rejected · Cancelled |
| Write-off | Draft · Confirmed · Cancelled |
| Meal batch | Available · Expired · Depleted |
| Distribution | Draft · Approved · Dispatched · Delivered · Cancelled |

---

## 19. Deletion rules [D8]

**Rule:** every kitchen record can be deleted. "Delete" means: **remove the record and undo everything it caused**, in one transaction.

### 19.1 How a delete runs

1. **Preview** (`GET …/{id}/delete-preview`): the system lists
   - the record and **every dependent record** that will be deleted with it (the cascade);
   - the **Inventory documents** that will be cancelled, with their quantities and value;
   - the **figures** that change (plan actual, line materials, season totals);
   - **blockers**, if any (19.3).
2. **Confirm** with a **reason** (required). If the cascade holds more than the record itself, the user ticks «حذف المرتبطات أيضًا».
3. **Execute**, all or nothing, from the leaves up:
   - kitchen rows are deleted;
   - Inventory documents are **cancelled** (V3 cancel = exact reversing ledger rows, same rate);
   - meal servings go back to their batches, or the batch is deleted;
   - plan figures, line balances and readiness are recalculated.
4. **DeletionLog** row: entity, number, reason, user, time, and a **JSON snapshot of every deleted row** (the record and its cascade), plus the numbers of the cancelled Inventory documents.

A deleted number is never reused.

### 19.2 What each delete takes with it

| Delete | Also deleted (cascade) | Cancelled in Inventory | Recalculated |
|---|---|---|---|
| Kitchen | its staff links, seasons and everything in them | all its kitchen-store documents | — |
| Season | its meal plans, operational plans, requests, lines, runs, batches, distributions, material requests, write-offs, extras, sponsors, snapshots | every document stamped with it | — |
| Meal | its recipe versions, meal plans, operational plans, lines (and their cascade) | as the lines | season totals |
| Recipe version | the lines that used it (and their cascade) | as the lines | — |
| Meal plan | its operational plans | — | lines become unplanned |
| Operational plan | — | — | its lines become unplanned; meal plan totals |
| Production request | its lines (and their cascade) | — | — |
| Production line | runs, batches, distributions/waste of those batches, material requests, extras, write-offs that reference it, its frozen card | its transfers (not yet received: cancelled; received: reversed out of the kitchen store), its purchase receipts, run issues and waste | plan actual, season totals |
| Production run | its batch, and the distributions/waste of that batch | its SI (consumption) and SA (waste) | line produced, materials balance, plan actual (a Completed plan can go back to InProgress or Closed) |
| Material request | — | its transfer | line readiness |
| Purchase order (kitchen) | — | its receipt, if received | line readiness |
| Return from a line | — | its transfer | line materials balance |
| Write-off | — | its SA | line waste |
| Extra | its extra ingredient lines | its transfer / PO | line cost |
| Meal batch | its distributions and waste | — | run produced (the run stays) |
| Distribution | — | — | servings back to the batches |
| Meal waste | — | — | servings back to the batch |
| Destination, category, season sponsor, staff link | — | — | the distributions keep a text copy of the destination name |

### 19.3 Blockers (the only reasons a delete is refused)

| Blocker | Message | What the user does |
|---|---|---|
| Reversing would make kitchen-store stock negative: the materials were already consumed by **another** line | «المواد استُهلكت في البند KPO-…» | Delete or reverse that line's run first (the preview links to it) |
| A purchase receipt is already linked to a Finance payment or expense | «مرتبط بقيد مالي FIN-…» | Delete the Finance entry first |
| The season is Closed | «الموسم مغلق» | A user with `Kitchen.Delete.ClosedSeason` can still delete; the season's frozen snapshot is marked **stale** and rebuilt |

### 19.4 Permissions

- `Kitchen.<Group>.Delete` for each group (requests, lines, runs, plans, meals, materials, distributions, masters).
- `Kitchen.Delete.WithEffects` (**dangerous**): needed for any delete whose preview cancels an Inventory document or deletes a posted record.
- `Kitchen.Delete.ClosedSeason` and `Kitchen.Delete.Season` / `Kitchen.Delete.Kitchen`: Admin only.

**Never deleted:** Inventory ledger rows (they are reversed), the DeletionLog itself, and audit rows.

---

## 20. Open decisions

| # | Decision | Recommendation (used in this BRD) |
|---|---|---|
| **K1** | Raw materials in the central inventory ledger | **Yes.** The kitchen store is a V3 warehouse, and supply and returns are V3 transfers. |
| **K2** | Meals in Inventory | **No.** They stay as kitchen batches (expiry by the hour, FEFO). |
| **K3** | Distributing expired meals | **Blocked**, and the expiry job wastes them automatically |
| **K4** | Purchase request | A Draft PO is the request; Send is the approval |
| **K5** | Season scope | One kitchen per season |
| **K6** | Destinations | Add a destinations master, **and keep** the beneficiaries and bulk modes |

**Decided:**
- **P1:** one meal per operational plan.
- **P3:** target changes give a warning only.
- **P4:** the quick request is kept.
- **P5:** planned and actual are kept apart.
- **P6:** planning is optional.
- **P7:** a request covers many meals; kitchen and season are mandatory.
- **P8:** exceeding a plan or target is normal.
- **P9:** every line has a card, with automatic reconciliation.
- **D1 → D8:** everything can be deleted, with a preview, a reason and a snapshot (§19).
- **D2:** the sponsor is set on the request and lines.
- **D3:** a target can go below actual.
- **D4:** the meal plan is the main plan, and operational plans derive from it.
- **D5:** operational plans complete automatically from the data.
- **D6:** returns that reference a request or line are subtracted from it.

*Superseded:* P2.

---

## 21. Traceability to the source BRDs

| Source | Covered by |
|---|---|
| Kitchen BRD §3.1 Meals | ME-1…5 |
| §3.2 Recipes | RC-1…5 |
| §4 Seasons | SE-1…7 |
| §5 Planning | MP-1…6, OP-1…10, §8 |
| §6 Orders, partial production | PQ-1…12, §9.1, PR-1…2 |
| §7 Procurement | SU-1…6 |
| §8 Execution | PR-1…8 |
| §9 Returns and waste | KM-1…6, §12.3 |
| §10 Batches | MB-1…8 |
| §11 Distribution | MD-1…10 |
| §12 Reports | §15 |
| §13 Business rules | BR-1…20 |
| Planning BRD §2–§4 | MP, OP, BR-2…7 |
| Planning BRD §5 | MP-3, OP-5…8, BR-5…7 |
| Planning BRD §6 | RP-1…4 |
| Current features that are kept | KC, SE-3…7, EX, MB-6…8, MD-2, the kept reports in §15 |

---

## 22. Change log and review

### v1.2: owner changes D1–D6

| # | Change | Where | My view |
|---|---|---|---|
| D1 | Delete under hard rules (**superseded by D8**) | G-2, §19, BR-18 | **Good.** It lets users clean up mistakes. The safety comes from three things: only never-used drafts and masters can be deleted, ledgers can never be deleted, and every delete is logged with a snapshot. |
| D2 | Sponsor on the request and lines, not on the meal | ME-3, PQ-1/2/12, MB-2 | **Good.** The same meal is sponsored by different people over a season. The chain line → run → batch → distribution keeps sponsor reporting exact. |
| D3 | A target can go below actual | MP-3, BR-6 | **Acceptable.** Management may cut a target after over-producing. It's shown as «زيادة عن المستهدف», so the numbers stay honest. |
| D4 | The meal plan is the main plan, with operational plans under it | §6, BR-3 | **Good.** It gives the roll-up you asked for. Because the meal plan is created automatically, nobody has to set it up first. |
| D5 | Operational plans complete automatically from the data | OP-7, BR-7 | **Good.** There's no manual closing. Missed is still calculated, so that information isn't lost; only its reason becomes optional. |
| D6 | Returns that reference a request or line are subtracted from it | KM-2/3, §12.3, BR-13 | **Good.** It needed one more rule to be correct: R3, attribution of incoming stock to lines. |

### v1.3: owner change D7

| # | Change | Where | My view |
|---|---|---|---|
| D7 | At the end date: achieved → **Completed**, not achieved → **Closed** | OP-3, OP-7, §8.1, §8.4, BR-7, §18 | **Good.** The status itself now tells the result, so the lists and the reports can filter on it. Two rules were added so it stays correct: (1) the plan doesn't end early when it reaches its quantity, because over plan is normal; (2) late production from a linked line still counts, and can turn Closed into Completed until the season closes. |

### v1.4: owner change D8

| # | Change | Where | My view |
|---|---|---|---|
| D8 | Everything in the kitchen can be deleted | G-2, G-3, MP-5, OP-9, PQ-11, PR-8, MD-1, MD-10, BR-18, §19 | **Workable, with one firm line:** Inventory ledger rows are never physically deleted. A kitchen delete **cancels** the Inventory documents, which reverses them exactly, so stock and value stay right and Finance never points at a missing document. Everything kitchen-owned is really deleted, and the DeletionLog keeps a full snapshot. The preview step is what makes this safe: the user sees the whole cascade before confirming. |

### Review findings added (R1–R10)

| # | Finding | Fix in this BRD |
|---|---|---|
| R1 | "Kitchen store" was undefined when a kitchen could have several stores | One store per kitchen (KC-5) |
| R2 | Season close forced every leftover back to the warehouse, even when the next season starts the following day | A carry-over option (SE-4/5) |
| R3 | Per-line materials (D6) only work if incoming stock knows which line it is for | Attribution by reference, with shared stock as the fallback (SU-6, §12.3) |
| R4 | Without an audit trail, deletes leave holes in the history | DeletionLog + a report (G-2, RP-16) |
| R5 | "Estimated" figures would drift every time prices move | Estimates are frozen at approval (PQ-7) |
| R6 | A return could inflate a meal's cost if cost were based on issued quantities | Cost is based on consumption only (§12.3) |
| R7 | Template ingredients had no consumption rule | Largest balance first, or the cook picks (PR-4) |
| R8 | Changing a line's quantity after production would make the line card meaningless | The quantity is locked after the first run (PQ-9) |
| R9 | Write-offs weren't tied to the production they belong to | An optional line reference on write-offs (KM-4) |
| R10 | Cancelling a distribution after dispatch had no defined effect | A reversal back to the batches, or waste if they have expired (MD-9) |
