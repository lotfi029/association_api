# Plan: kitchen seasons, production cost report, season sponsor report (SE)

This plan **amends `KITCHEN-SEPARATION-PLAN.md` (KS)** and runs right after it. Where they differ, this plan wins.

## 1. The request (owner, 2026-09-27)

### Functional requirements

| FR | Owner's words (short) | Status |
|---|---|---|
| **FR1** | Create a meal with yield servings and its ingredients as today, **plus a sponsor**, who is managed in the Suppliers module. | Covered by KS **P1–P4**. No change. |
| **FR2** | The kitchen manager manages **the kitchen's own inventory**. | Covered by KS **S1–S9**: the kitchen store, with `KitchenStoreManagedFrom = Kitchen` as the default. No change. |
| **FR3** | Moving a plan to production:<br>• ingredients that **exist** → a request to inventory straight away;<br>• ingredients that **don't** → a purchase order for the missing ones. | **Changes KS D7/P13.** The request is now raised **for what exists** at once, alongside the PO. See §3. |
| **FR4** | A kitchen runs for **one season**; at the end of the season the kitchen is **deactivated**. | **New.** See §2. |

### Target reports

| Report | Owner's words | Status |
|---|---|---|
| **R1** | At the end of any production request: this meal's cost, the money needed, the time, the ingredients, and so on. | **New.** See §4. |
| **R2** | At the end of any season: a report to the sponsors who supported the season. | **New.** See §5. |
| — | Every season belongs to one kitchen (for now). | Modelled so it can become many-to-many later. |

### Working decisions

These were made without asking. Confirm or override before SE-A starts.

| # | Decision | Chosen |
|---|---|---|
| **E1** | Season ↔ kitchen | `Season.KitchenId`, required: **one kitchen per season**. **At most one Active season per kitchen.** A kitchen can have seasons one after another over the years (for example Ramadan 2026 and Ramadan 2027), each closed in turn. |
| **E2** | What "deactivated at the end of the season" means | **Closing the season deactivates the kitchen and its kitchen store.** Reopening means a new season, which reactivates both. No data is deleted (BR-007). |
| **E3** | Documents outside a season | Every new kitchen document is stamped with the kitchen's **Active season**: plans, orders, requests, write-offs, returns, distributions, waste, POs, and kitchen-store receipts. **No Active season means no new documents** (409 `Season.NoActiveSeason`). Reads and history stay open. |
| **E4** | Cost and "money needed" (accounting is still deferred) | **No journal entries and no mandatory prices.** Costs are computed from values that already exist:<br>• **Actual cost:** the batch unit values consumed (`ProductionConsumption`), as today.<br>• **Estimated value of unvalued donations**, and **money needed** for missing items: the supplier catalogue's `LastKnownUnitValue` (preferred supplier first), else the product's last receipt unit value, else "بلا سعر".<br>PO lines gain a read-only **EstimatedUnitCost**. |
| **E5** | Who counts as a season sponsor (R2) | Three sources, shown separately:<br>(a) the **meal/order sponsor** (KS `SponsorSupplierId`);<br>(b) **in-kind donors**: donor-type suppliers whose receipts went into this kitchen's store during the season;<br>(c) **declared season supporters**: a new `SeasonSponsors` row for anyone who backs the whole season (a title sponsor, cash pledge, volunteers…), with a free-text contribution. |
| **E6** | The request/PO split (FR3) | Raise a request for what the store has **now** and a PO for what's missing. Once the PO is fully received, the kitchen **automatically** raises a top-up request for the purchased quantities. The order is Ready when **every** request for it is received. See §3. |

---

## 2. Seasons (FR4)

### 2.1 Model (`kit`)

| # | Change |
|---|---|
| **N1** | New table `Seasons`:<br>• `Id`;<br>• `Code` (`SEA_0001`, new sequence `sea`);<br>• `NameAr` (for example «موسم رمضان ١٤٤٨»);<br>• `KitchenId` (FK);<br>• `StartDate`, `EndDate` (planned end);<br>• `Status : byte { Planned=1, Active=2, Closed=3 }`;<br>• `ClosedAtUtc`, `ClosedByEmployeeId`, `CloseNotes`.<br>A partial unique index enforces one Active season per kitchen. |
| **N2** | New table `SeasonSponsors` (E5c):<br>• `Id`, `SeasonId` (FK), `SupplierId` (ext `sup`);<br>• `Role : byte { Main=1, Meals=2, InKind=3, Cash=4, Other=5 }`;<br>• `ContributionAr` (free text, for example «تمويل وجبات الإفطار للأسبوع الأول»);<br>• `PledgedAmount` (numeric, nullable, informational only);<br>• `Notes`.<br>Unique on (SeasonId, SupplierId, Role). |
| **N3** | A nullable, indexed `SeasonId` on every `kit` document header:<br>`ProductionPlans`, `ProductionOrders`, `MaterialRequests`, `KitchenDeliveries`, `MaterialWriteOffs`, `KitchenMaterialReturns`, `MealBatches`, `MealDistributions`, `MealWaste`.<br>Handlers set it on create from the kitchen's Active season (E3). The column stays nullable so historic rows keep NULL; a migration backfills existing rows into a generated season per kitchen, «موسم سابق», which is Closed if the kitchen is inactive and Active otherwise. |
| **N4** | `inv.PurchaseOrders` and `inv.Receipts` gain `Guid? SeasonId` (bare Guid). It is set from Kitchen through `IKitchenSeasonReader.GetActiveSeasonIdAsync(kitchenId)` when the warehouse is a kitchen store. `PurchaseOrderLines` gains `EstimatedUnitCost` (numeric, nullable, E4). |

### 2.2 Lifecycle and rules

| # | Rule |
|---|---|
| **N5** | **Create:** `POST /api/kitchen/seasons` (`Kitchen.Seasons.Manage`) → Planned. Name, kitchen and dates are required, and `EndDate ≥ StartDate`. |
| **N6** | **Activate:** `POST /seasons/{id}/activate`.<br>• Allowed only if the kitchen has no other Active season.<br>• It **activates the kitchen** and its kitchen store(s) if they are inactive.<br>• A planned season whose start date arrives stays Planned until activated. There's no auto-activation, so nothing starts by surprise. |
| **N7** | **Close:** `POST /seasons/{id}/close { notes }`. First a **close check** (`GET /seasons/{id}/close-check`) lists the blockers:<br>• open production orders (not Produced or Cancelled);<br>• open material requests (Draft, Submitted, PartiallyIssued);<br>• Pending deliveries;<br>• draft write-offs, returns and distributions;<br>• open POs (Draft, Sent, PartiallyReceived);<br>• **remaining kitchen stock** (`KitchenStock` > 0);<br>• **remaining kitchen-store stock**;<br>• **meal batches with remaining servings**.<br>Each blocker has a one-click way out:<br>• cancel;<br>• close the request with what was issued;<br>• return kitchen stock to its warehouse (existing `KitchenMaterialReturns`);<br>• transfer the store's stock to a main warehouse (existing transfers);<br>• distribute or waste the meals.<br>Close is allowed only with **zero blockers** (409 `Season.CloseBlocked`, with the list). |
| **N8** | **On close, in one transaction:**<br>• Season → Closed.<br>• **The kitchen → inactive.**<br>• Its kitchen store(s) → inactive, through the outbox event `KitchenSeasonClosed { KitchenId, SeasonId }`, handled by Inventory.<br>• `KitchenStaff` rows are **kept**, so the season's history keeps its people. An inactive kitchen blocks every write through the existing `IsActive` guard.<br>The R2 report is then **frozen**: snapshot rows are written to `SeasonReportSnapshots` (§5.3), so later edits to sponsors or prices don't change a report already sent. |
| **N9** | The existing kitchen activate/deactivate endpoints stay, but **deactivating a kitchen that has an Active season** → 409 `Kitchen.HasActiveSeason` (close the season instead). |

### 2.3 Permissions

- New: `Kitchen.Seasons.View` and `Kitchen.Seasons.Manage`. The catalog goes from **157 to 159** (after KS).
- Grants:
  - Admin: both.
  - KitchenManager: both (by the `Kitchen.*` rule).
  - Cook: View.
  - InventoryManager: View, to see season context on POs and receipts.
- Record the seeder's actual numbers; the seeder's rule wins.

---

## 3. Plan → production with the split request (FR3; replaces KS D7 and P13)

**New release rule.** It applies to KW `release` and to KS `production-requests` alike, in one transaction:

1. Compute `toRequest` per ingredient: required − kitchen stock − in transit. This is unchanged (`PlanShortageCalculator`).
2. For each ingredient:
   - `fromStore = min(toRequest, available in the kitchen store)`, with KS P5 reservations respected;
   - `missing = toRequest − fromStore`.
3. If any `fromStore > 0`: create and **submit** a material request for those quantities (`Purpose = Initial`).
4. If any `missing > 0`: emit `KitchenPurchaseRequested` for the missing quantities (KS P10). The PO lines carry `EstimatedUnitCost` (E4).
5. **Order status:**
   - missing > 0 → **AwaitingPurchase**;
   - otherwise a request was made → **AwaitingMaterials**;
   - otherwise → **Ready**.

**Supporting changes:**

| # | Change |
|---|---|
| **F1** | `MaterialRequests` gains `Purpose : byte { Manual=1, Initial=2, TopUp=3, ReRequest=4 }` and `Guid? SourcePurchaseOrderId`. The "one live request per plan" unique index becomes **one live request per (plan, purpose, source PO)**. |
| **F2** | New link table `ProductionOrderRequests (ProductionOrderId, MaterialRequestId)`, which **replaces** the single `ProductionOrders.MaterialRequestId` from KW. Migrate the existing values. Readiness (KW K5) becomes: **all linked requests** are Issued or Closed, with no Pending delivery, **and no open PO** for the order, and kitchen stock covers the group. |
| **F3** | **Top-up on PO receipt.** The inbox `PurchaseOrderReceived` with `IsFullyReceived = true` makes Kitchen create and submit a `TopUp` request for that PO's received quantities (capped at what the orders still need), link it to the waiting orders, and move them AwaitingPurchase → AwaitingMaterials. It is idempotent: at most one TopUp per PO, by the unique index.<br>A **partial** receipt changes nothing; the order waits. |
| **F4** | KS P14 `request-materials` stays as a **manual fallback** (for example, the PO was cancelled and the goods came some other way). It recomputes and raises a `TopUp` for whatever the store now holds. |
| **F5** | KS §5, row "send the request for the available part and buy the rest", is now the chosen behaviour. Update the KS plan text accordingly. |

---

## 4. R1: production cost report (at the end of any production request)

**Endpoint:** `GET /api/kitchen/reports/production/{orderId}` (`Kitchen.Reports.View`; export with `Kitchen.Reports.Export`). It is available for **any** order; a **final** banner shows once the order is Produced or Cancelled. For a plan with several orders, `GET /reports/production-plan/{planId}` gives the same sections summed, plus one row per order.

**Sections:**

| # | Section | Content | Source |
|---|---|---|---|
| **1** | Header | Order and plan numbers, meal, kitchen, **season**, **sponsor**, planned date vs production date, status | orders, plans, seasons |
| **2** | Quantities | Servings requested → batches (`ceil`) → servings produced; distributed / wasted / remaining (by the time of the report) | `MealBatches`, `MealDistributionAllocations`, `MealWaste` |
| **3** | Ingredients | Per product: recipe quantity, planned, **actual used**, variance (actual − planned, %), the batches consumed (batch number, supplier or donor, expiry) | `ProductionOrderLines`, `ProductionConsumption`, `inv.ProductBatches` |
| **4** | Cost | Per product and total:<br>• **actual valued cost** (Σ qty × batch unit value);<br>• **unvalued quantity** plus its **estimated value** (E4);<br>• **full estimated cost** = valued + estimated;<br>• **cost per serving** (actual and full).<br>A "بلا سعر" count is shown when no estimate exists. | consumption, catalogue, receipts |
| **5** | Money needed | What had to be bought: PO lines × `EstimatedUnitCost` and, after receipt, × the **actual receipt unit value**, with the difference.<br>A plan not yet produced shows the **money still needed** (missing × estimate). | `PurchaseOrders`, receipts |
| **6** | Time | A timeline from `ProductionOrderStatusHistory` (new, F6):<br>created → released → request submitted → issued → delivered → received → (PO sent → PO received → top-up) → Ready → Produced.<br>Durations: **materials lead time** (release → Ready), **purchase lead time** (PO sent → received), **wait to cook** (Ready → Produced), **total** (created → Produced), and the **meal's shelf-life window** (produced → use-by). | history, POs, deliveries |
| **7** | People | Who released, issued, received, produced; the kitchen staff on the season | history, `IEmployeeDirectory` |
| **8** | Documents | Links to the request(s), issue(s), delivery(ies), PO(s), receipt(s), meal batch, distributions | all |

| # | Supporting change |
|---|---|
| **F6** | New table `ProductionOrderStatusHistory (Id, OrderId, FromStatus, ToStatus, AtUtc, EmployeeId?, Note)`. It is **insert-only** (trigger, like the ledgers). Every status change on an order writes a row in the same transaction, from one place (`ProductionOrder` raises a domain event, and one handler writes it). A null employee means the system (readiness, top-up). A migration writes one synthetic row per existing order from its current state (`Note = 'migrated'`). |
| **F7** | `ProductionOrders` gains `EstimatedFullCost` and `EstimatedUnvaluedValue`, computed at produce so the report is stable if catalogue prices change later. It **snapshots** the estimate used. |
| **F8** | Print view: an Arabic A4 layout with the association header and sections 1–7. There is also a CSV export per section (`PagingRules` export 5000). |

---

## 5. R2: season sponsor report (at the end of any season)

**Endpoint:** `GET /api/kitchen/reports/season/{seasonId}` (`Kitchen.Reports.View`), plus `…/season/{seasonId}/sponsor/{supplierId}` for **one sponsor's letter**. It is live while the season is Active, and **frozen** after close (N8).

### 5.1 Season summary (page 1)

- Season name, kitchen, start → end (days active), status, and the staff count.
- **Output:**
  - servings produced, distributed (to beneficiaries / bulk), wasted (by reason) and remaining;
  - **unique beneficiaries** served;
  - bulk events;
  - meals cooked (per meal: servings and orders).
- **Inputs:**
  - kitchen-store receipts (count, quantity, value, donated vs purchased);
  - POs (count, estimated vs actual value);
  - total actual cost and total full estimated cost;
  - cost per serving.
- **Timeline chart:** servings produced and distributed per day.

### 5.2 Sponsors (one section per sponsor, then one printable letter each)

For every supplier or donor who appears in **any** of the E5 sources during the season:

| Block | Content |
|---|---|
| Identity | Name, type (donor / vendor / government), declared roles and contribution text (`SeasonSponsors`) |
| Meals sponsored (E5a) | Orders and servings produced under their sponsorship, per meal; servings distributed and beneficiaries reached; cost of those meals (actual + estimated) |
| In-kind donations (E5b) | Receipts into the kitchen store from them: products, quantities, value (or estimated value); how much was consumed in production vs left over |
| Purchases (vendor) | POs supplied by them: lines, quantities, estimated vs actual value |
| Pledge | `PledgedAmount` and notes (informational; accounting is deferred) |
| Thank-you letter | An Arabic A4 page: «شكرًا لدعمكم موسم …» with their numbers above, the association header, date, and a signature line |

A final row, **«بدون راعٍ»**, covers meals with no sponsor, so the totals add up to the season summary.

### 5.3 Freezing

| # | Change |
|---|---|
| **F9** | New table `SeasonReportSnapshots (SeasonId, Section, SupplierId?, PayloadJson jsonb, CreatedAtUtc)`, written once at close. After close, the report endpoint reads **only** the snapshot. `?live=true` (Admin only) recomputes for comparison. |

---

## 6. API session SE-A (`accosiation_api`, branch `web-support-b1`, after KS-A2)

Run it as **three commits**:

| Commit | Content |
|---|---|
| **SE-A1** | Seasons (N1–N9), `SeasonId` stamping and backfill, `IKitchenSeasonReader`, `KitchenSeasonClosed` handler in Inventory, permissions 157 → 159 |
| **SE-A2** | The split release (§3, F1–F5), `ProductionOrderRequests`, top-up on PO receipt, `ProductionOrderStatusHistory` (F6) |
| **SE-A3** | R1 (F7, F8, both endpoints), R2 (§5, `SeasonSponsors` CRUD `/seasons/{id}/sponsors`, F9), `EstimatedUnitCost` on POs |

**Errors (ar + en resx):**
- `Season.NoActiveSeason`
- `Season.AlreadyActive`
- `Season.CloseBlocked`
- `Season.Closed`
- `Kitchen.HasActiveSeason`
- `Season.InvalidDates`

**Proofs** (live, KPROOF UTF-8, never delete; as KitchenManager unless stated):

1. **Create and activate.** Create **KPROOF-موسم رمضان** on a KPROOF kitchen and activate it → the kitchen and its store are active. A second activation for the same kitchen → 409.
2. **Stamping.** Create a plan → `SeasonId` is set. Close a KPROOF season, then create a document on that kitchen → 409 `NoActiveSeason`.
3. **Split release.** A plan where one ingredient is in the store and one is missing produces:
   - a **Submitted** Initial request for the available one;
   - a PO for the missing one, with `EstimatedUnitCost`;
   - the order **AwaitingPurchase**.
4. **Top-up.** Receive the PO fully → a **TopUp** request appears automatically, linked; the order is AwaitingMaterials. Issue and receive both requests → Ready → produce.
5. **Idempotent top-up.** Replay `PurchaseOrderReceived` → still one TopUp.
6. **R1** for that order:
   - the ingredient variance and batch sources are correct;
   - the cost equals Σ consumption, checked by hand in psql;
   - the estimated value of an unvalued donated item comes from the catalogue;
   - the timeline shows every step with durations;
   - the PO estimated vs actual difference is shown.
7. **Close check.** It lists the leftover kitchen stock, store stock and meals. Resolve them with a return, a transfer and waste → the check is empty → close → the kitchen is **inactive**, the store is inactive, and the snapshot is written.
8. **R2** on the closed season:
   - the meal sponsor, the in-kind donor (a receipt from a donor into the store) and a declared `SeasonSponsors` supporter all appear;
   - the «بدون راعٍ» row makes the totals match the summary;
   - editing a sponsor's name afterwards doesn't change the frozen report.
9. **Backfill.** Existing kitchens each have a «موسم سابق» season, and every historic row has a `SeasonId`.
10. **Gates:**
    - build `-warnaserror` and `format --verify-no-changes` clean;
    - catalog 159, with role counts recorded;
    - no new AMS0002 pragma without a CLAUDE.md justification;
    - fresh-database bring-up on `ams_modular_fresh`, then drop it;
    - `docs/KITCHEN-ERD.md` and `docs/KITCHEN-TABLES.md` updated with the new tables and columns.

## 7. Web session SE-W (`association_web`, after KS-W2)

| # | Change |
|---|---|
| **W1** | Kitchen nav **«المواسم»**:<br>• list: name, kitchen, dates, status, servings to date;<br>• create / activate / close drawer;<br>• the **close check**, with one action per blocker (links to return, transfer, cancel, distribute or waste).<br>The kitchen header shows the **active season** next to the kitchen selector. With no active season, a banner says «لا يوجد موسم نشط — أنشئ موسمًا أو فعّله» and create buttons are hidden. |
| **W2** | **Season sponsors** tab in the season drawer: add a supporter (supplier picker, role, contribution text, optional pledge). |
| **W3** | **Release preview and result** show the split: «يُطلب من مخزن المطبخ الآن» and «يُشترى (أمر شراء)», each with estimated money for the purchase. The order drawer lists **all** linked requests (Initial / TopUp) and the PO. |
| **W4** | **R1 page:** «تقرير الإنتاج», reached from the order drawer (and from the plan for the plan-level version). Sections 1–8 as cards; a timeline with durations; ingredient variance table; cost and money-needed tables; print (A4) and CSV. |
| **W5** | **R2 page:** «تقرير الموسم للرعاة». The summary with a daily servings chart; one section per sponsor; «طباعة خطاب الشكر» per sponsor (A4, one page each) and «طباعة الكل». A "مجمَّد" badge after close. |
| **W6** | **Prototype:** add the `seasons` view, the season drawer (close check, sponsors), the R1 and R2 pages, and the split release to `design/association-prototype.html` (v3.5) first, then build from it. |

**Proofs** (live, as KitchenManager and Cook, through the real `/login`; zero 403s and zero GUIDs):
- the full season life: create → activate → plan → split release → PO → receive → top-up → produce → R1 → close check → resolve → close → R2 letters printed;
- the Latin-letter sweep (KS W1) still passes;
- lint and production build clean, responsive sweep, and `/employees`, `/leaves` and `/roles` still work.

## 8. Order

```
API  … KW-A → KS-A1 → KS-A2 → SE-A1 → SE-A2 → SE-A3        (merge first)
Web  … KW-W → KS-W1 → KS-W2 → SE-W                          (push after the API merge)
```
