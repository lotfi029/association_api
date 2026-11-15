# Seasonal & operational planning: BRD vs. the current kitchen module

**Inputs:**
- **The planning BRD:** *Seasonal and Operational Production Planning* (§2–§8).
- **The current module**, as read on 2026-11-14:
  - `Planning/*`: `ProductionPlan`, `ProductionPlanLine`, release, requirements, shortage;
  - `Seasons/*`;
  - `Production/*`;
  - the reports.
- **The general kitchen comparison**, `KITCHEN-BRD-VS-CURRENT.md`, which this report details for planning.

**Status key:**
- ✅ built
- 🟡 partly built, or built differently
- ❌ not built
- ⚠️ the model itself differs

---

## 0. Summary

| BRD area | Coverage | One line |
|---|---|---|
| §2 Seasonal plan and meal targets | ❌ 10% | The season exists. **No meal targets, no progress, no change history.** |
| §3 Operational plans | 🟡 35% ⚠️ | Plans exist, but each is **one day × many meals**. The BRD's is **one meal × a period × a quantity**, linked to a seasonal target. |
| §4 Relationship rules | ❌ | Plans aren't linked to any target |
| §5.1 Target validation | ❌ | Nothing to validate against |
| §5.2 Operational validation (no over-planning, authorized exceed with reason) | ❌ | |
| §5.3 Production tracking (confirmed records, partial, over-target authorization) | 🟡 | Produced = whole orders (all-or-nothing). **No partial production, no production records.** |
| §6 Monitoring and reports | 🟡 15% | A "planned vs produced" report per plan, and R2 season servings. No target overview, no meal progress, no plan monitoring by meal and period. |

**Overall: about 20% built.** What exists is the **execution half**: requirements, release into orders, material requests and POs, then produce. The **target half** (seasonal targets, validation, progress, history) doesn't exist. The current plan also has a **different shape**: a daily, multi-meal schedule instead of a per-meal, per-period plan.

The good news: nothing built is wasted. The requirements, the release split (kitchen → store → purchase) and the production orders can all hang under the BRD's operational plan.

---

## 1. What exists today (planning)

| Element | Today |
|---|---|
| **Season** | `Seasons` (`SEA_`): one kitchen, Planned → Active → Closed, at most one Active per kitchen. Every kitchen document is stamped with the Active season. |
| **Production plan** | `ProductionPlans` (`KPL_`): **one kitchen + one date**, status Draft → Approved → Closed. Closes **automatically** when all its orders are produced or cancelled. `Origin = Manual | QuickRequest`. |
| **Plan lines** | `ProductionPlanLines`: **meal × servings**, many per plan. Each line becomes **one** production order on release (one live order per line). |
| **Requirements** | `GET /production-plans/{id}/requirements`: recipe × servings vs kitchen stock, in transit and store; shortage. |
| **Release** | One step: orders + a submitted material request for what the store has + a Draft PO for the rest. |
| **Production order** | `ProductionOrders` (`KPO_`): one meal, N servings. **Produce is all-or-nothing**, giving **one** meal batch. |
| **Reports** | "Planned vs produced" per plan, R1 per order, R2 per season (servings, sponsors, frozen at close). |

---

## 2. Seasonal production plan

| BRD | Status | Today | Note |
|---|---|---|---|
| One seasonal plan per season | 🟡 | the season itself | **Model it as the season + its meal targets.** A separate header table isn't needed: "one per season" is then automatic. |
| Plan info: name, start, end, status, description | 🟡 | name, start, planned end, status (Planned/Active/Closed) | **Missing:** `Description`, and a **Cancelled** season status |
| Meal targets: many meals, each with its own target | ❌ | — | New `SeasonMealTargets` |
| Per meal: target, operationally planned, produced, remaining, achievement % | ❌ | — | Computed (formulas in §6). Only the target is stored. |
| Add or remove meals, **subject to commitments and permissions** | ❌ | — | Removal is allowed only with **no non-cancelled operational plan and no production** for that meal. Otherwise 409. |
| Edit targets throughout the season | ❌ | — | |
| Changes reflected in remaining and progress | ❌ | — | Automatic, because everything except the target is computed |
| Validate target changes against plans and production | ❌ | — | Rules in §5.1 |
| Overall and per-meal progress | ❌ | — | |
| **Change history**: previous value, new value, date, user | ❌ | — | New `SeasonMealTargetHistory`, insert-only like the ledgers (§7) |

---

## 3. Operational production plan

| BRD | Status | Today | Note |
|---|---|---|---|
| Created for **one meal** selected from the seasonal plan | ❌ ⚠️ | a plan holds **many meals** for **one date** | **The shape differs.** See decision P1. |
| Select season + meal, then see target / planned / produced / remaining | ❌ | — | A "meal card" on the create window |
| Fields: name or number, planned qty, **start and end dates**, description, status | 🟡 | number, date (a single day), servings per line, status | **Missing:** a period (start–end), description, name |
| Many operational plans per meal in a season | 🟡 | many daily plans can repeat a meal | They aren't linked to a target |
| Exactly one meal per plan | ❌ ⚠️ | many | P1 |
| Planned qty validated against the remaining target | ❌ | — | §5.2 |
| Track total operationally planned per meal | ❌ | — | Computed (§6) |
| Edit by permission and status | 🟡 | header and lines editable while Draft | |
| **Cancel**: the unexecuted quantity no longer counts | 🟡 | orders can be cancelled; a plan auto-closes | An explicit plan **cancel** (with a reason) and the counting rule from §6 |
| Stays linked to its season and meal | 🟡 | it is stamped with the season | add `MealId` / `SeasonMealTargetId` |
| **Production orders created from the plan** | ✅ | release → orders | Keep the release machinery. An operational plan produces **many** orders over its period (§4). |
| Actual from **confirmed production records**, not plans | 🟡 | from produced orders (whole) | **Needs partial production** (production records), which is gap §6.3 in the general report |

---

## 4. Relationship rules (§4)

| # | Rule | Status |
|---|---|---|
| 1 | One seasonal plan per season | 🟡 (by design, once targets exist) |
| 2 | It holds many meal targets | ❌ |
| 3 | Each target is that meal's total for the season | ❌ |
| 4 | Each target has many operational plans | ❌ |
| 5 | Each operational plan is one meal + one season | ❌ ⚠️ (one season ✅, one meal ❌) |
| 6 | Operational plans implement targets; they don't define them | ❌ |
| 7 | Targets can change during the season | ❌ |
| 8 | Changes flow into remaining and availability | ❌ |

---

## 5. Business rules and validations

### 5.1 Target validation

| BRD rule | Status | Proposed implementation |
|---|---|---|
| The target is the meal's total required production | ❌ | `SeasonMealTargets.TargetQty` (whole servings, > 0) |
| It can be increased or decreased | ❌ | `PUT /seasons/{id}/targets/{mealId} {targetQty, reason}` |
| **It can't go below the produced quantity** | ❌ | 409 `Target.BelowProduced` |
| **Below the operationally planned quantity → warning only (owner P3)** | ❌ | Save the change and return 200 with `warnings[]`, listing the meal's active plans. **Nothing is blocked**, and existing plans stay as they are. Every figure shows the **actual** numbers: «مخطط تشغيليًا» shows the real planned total even when it's above the target, and «تجاوز التخطيط» = Planned − Target is shown when it's > 0. The target card shows a warning badge «المخطط أكبر من المستهدف». A **new** plan for that meal still follows §5.2: it's over the target, so it needs `Kitchen.Plans.ExceedTarget` plus a reason. |
| Every change recorded in history | ❌ | `SeasonMealTargetHistory` |

### 5.2 Operational plan validation

| BRD rule | Status | Proposed implementation |
|---|---|---|
| A plan must reference an existing target | ❌ | `SeasonMealTargetId` required, and the target must belong to the season |
| The active planned total shouldn't exceed the target | ❌ | Checked on create, on a quantity increase, and on approve |
| **Over-planning is prevented by default** | ❌ | 409 `Plan.ExceedsTarget` with the remaining unplanned quantity |
| **An authorized exceed needs confirmation, a reason and the user** | ❌ | Permission `Kitchen.Plans.ExceedTarget`. The request carries `exceedReason`, stored on the plan (`ExceedReason`, `ExceedApprovedBy`, `ExceedAtUtc`) and in the history. |
| Cancelled plans don't count | 🟡 | The counting rule in §6 |
| Completed plans stay in history | ✅ | Nothing is deleted (BR-007) |

### 5.3 Production tracking

| BRD rule | Status | Note |
|---|---|---|
| Produced = confirmed production records only | 🟡 | Today: whole produced orders. With production records: Σ confirmed records. |
| Partial production supported | ❌ | `ProductionRecords` (general report §6.3) |
| Planned, produced and remaining kept apart | ❌ | §6 formulas |
| **Production beyond the target needs authorization and is recorded** | ❌ | When a production record pushes the meal's produced total above `TargetQty`, it needs `Kitchen.Production.ExceedTarget` plus a reason, stored on the record |

---

## 6. Proposed quantities (one definition, used by every screen and report)

For a meal *m* in a season *s*:

| Quantity | Definition |
|---|---|
| **Target** | `SeasonMealTargets.TargetQty` |
| **Produced** | Σ **confirmed** production records of orders linked to *m*'s operational plans in *s* |
| **Operationally planned** | Σ over *m*'s plans in *s* of: <br>• the **planned qty**, if the plan is Draft, Approved or InProgress; <br>• the **produced qty** only, if it is **Completed** (a short close releases the rest); <br>• the **produced qty** only, if it is **Cancelled** (the unexecuted part no longer counts) |
| **Remaining seasonal target** | `max(0, Target − Produced)` |
| **Remaining unplanned** | `max(0, Target − Operationally planned)` |
| **Over-planned** (shown only when > 0) | `Operationally planned − Target` |
| **Achievement %** | `Produced ÷ Target × 100`. It can go above 100% only through an authorized exceed. |

**Check against the BRD example:** target 10,000, planned 3,000, produced 2,000 → remaining **8,000**, unplanned **7,000**. A new plan for 2,000 is allowed (2,000 ≤ 7,000). Planned is then 5,000 and unplanned 5,000. Raising the target to 12,000 gives remaining **10,000** (12,000 − 2,000) and unplanned **7,000** (12,000 − 5,000), so more plans can be created.

---

## 7. Proposed model

| Table | Key columns | Notes |
|---|---|---|
| `Seasons` (existing) | + `Description`, + status **Cancelled** | Cancel is allowed only with no production. It cancels the season's Draft or Approved plans. |
| **`SeasonMealTargets`** (new) | `Id`, `SeasonId` FK, `MealId` FK, `TargetQty`, `IsActive`, `xmin` | Unique `(SeasonId, MealId)` where active |
| **`SeasonMealTargetHistory`** (new, insert-only) | `Id`, `TargetId`, `Action` (Added, Changed, Removed), `OldQty`, `NewQty`, `Reason`, `EmployeeId`, `AtUtc` | Trigger + REVOKE, like the ledgers |
| **`OperationalPlans`** (new, or `ProductionPlans` reshaped, see P1) | `Id`, `Number` `KOP_`, `Name`, `SeasonId`, `SeasonMealTargetId`, `MealId`, `KitchenId`, `PlannedQty`, `StartDate`, `EndDate`, `Description`, `Status` (Draft, Approved, InProgress, Completed, Cancelled), `ExceedReason`, `ExceedApprovedBy`, `CancelReason`, `xmin` | One meal, one season. `InProgress` is set by its first production order; `Completed` is set when produced ≥ planned **or** on a short close with a reason. |
| **`OperationalPlanHistory`** (new, insert-only) | the same shape as the target history | Quantity, date and status changes |
| `ProductionOrders` (existing) | + `OperationalPlanId` | One plan gives **many** orders (one per production day or batch) |
| **`ProductionRecords`** (new, from the general report) | the order, the produced qty, start/end, actual consumption, waste, the batch, `ExceedReason` | The source of "Produced" |

---

## 8. Owner decisions (2026-11-14)

| # | Question | Decision |
|---|---|---|
| **P1** | Today's daily, multi-meal plan | **Replaced by the BRD's one-meal operational plan** (one meal, one season, a start–end period, a quantity). The "day" becomes a **schedule view** of production orders by date. The release mechanics (requirements, store split, PO) move to "create production orders from an operational plan for a date range". |
| **P2** | Exceeding authority | **Two dangerous permissions, each needing a reason:** `Kitchen.Plans.ExceedTarget` (planning above the remaining target) and `Kitchen.Production.ExceedTarget` (producing above the target). |
| **P3** | Target lowered below the planned total | **Warn only, never block.** The change is saved and existing plans are untouched. All figures show the actual numbers: planned can be above the target, and «تجاوز التخطيط» shows the difference. New plans for that meal still need the P2 planning permission, because they exceed the target. |
| **P4** | Quick production request | **Kept** as a one-day operational plan. The meal must have a target in the Active season. |

## 9. Monitoring and reports (§6)

| BRD view | Status | Proposed |
|---|---|---|
| **Seasonal overview**: total target, planned, produced, remaining, % (overall + per meal) | ❌ | `GET /seasons/{id}/planning-overview`: a header of totals plus one row per meal. Shown on the season page as KPI tiles plus a meal table with progress bars. |
| **Meal progress**: target, planned, produced, remaining target, remaining unplanned, % | ❌ | The rows of the overview, plus the **meal card** on the operational plan create window (BRD §3.1) |
| **Operational plan monitoring**: by season, meal, dates, status; planned vs actual per plan | 🟡 | today: "planned vs produced" per daily plan. Proposed: `GET /operational-plans?seasonId&mealId&from&to&status` with planned, produced, remaining and % per plan, plus CSV. |
| History views | ❌ | A "سجل التغييرات" tab on the target and on the plan |
| R2 season report | ✅ | Add the target and achievement columns |

---

## 10. Dependencies

1. **Partial production / production records:** required for §5.3 and for "Produced" (§6). Without it, "Produced" is limited to whole orders.
2. **The Inventory V3 rebase** of the kitchen (general report §16). Planning itself doesn't touch inventory, but the release (requirements → request → PO) does, and it moves to V3 transfers and POs.
3. **Season Cancelled status:** needed for the plan cancellation cascade.

**Suggested order inside the kitchen plan:**
1. V3 rebase.
2. Production records and partial production.
3. Season targets with history.
4. Operational plans (P1), with validation, exceed authority (P2), the warn-only target rule (P3), quick requests (P4), and orders from a plan.
5. Monitoring endpoints and screens.
6. The R2 additions.
