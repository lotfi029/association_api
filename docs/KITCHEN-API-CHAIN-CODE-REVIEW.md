# Code review: Kitchen API chain (`kw-a`, draft PR #8, 9 commits)

**Verdict: the work was delivered as planned. The code needs one fix session before PR #8 is merged.**

**What was delivered correctly:**
- All 9 sessions were committed in order and pushed. Each has a PROGRESS entry with a coverage table and a CLAUDE.md corrections section.
- The draft PR is open and not merged.
- Nothing required by the plans is missing.

**Why it can't merge yet:**
- **Three workflow paths can get stuck.** An order can end up in a state no action moves it out of, and one of these also stops the season from closing.
- **Two authorization / data-integrity holes.**
- **Money figures in R1 and on the dashboard are wrong** whenever a purchase order is partly received or shared between orders.

The live proofs didn't catch these because each one only walked the happy path.

**This review replaces `KITCHEN-API-CHAIN-IMPLEMENTATION-REVIEW.md`.** That earlier review only saw part of the code. This time I read the whole branch: 302 files, +41k lines, `master..kw-a`, all 9 diffs, the PROGRESS/CLAUDE.md claims, and each session checked against its plan. Its follow-up items F1–F6 are included in the fix session below.

**Limits:** this was a static review. The .NET SDK, NuGet and Docker weren't reachable from my workspace, so I couldn't build it or run the proofs. Every finding below was checked in the code at `2caaf0f`.

---

## 1. Delivery against the chain plan

| Check | Result |
|---|---|
| 9 commits, in order, each pushed | ✅ `c3eae78` → `68528b9`, plus `2caaf0f` chain status |
| Chain rules: backups, idempotent scripts, fresh DBs kept, secret grep, no questions (C1) | ✅ as reported (can't be re-checked statically) |
| C2 coverage table per session | ✅ present; **4 claims are false** (§5) |
| C3 role grants | ✅ Seeders match exactly: KitchenRolesV2–V4 and InventoryRolesV4–V6. Final Admin 163, KitchenManager 47, Cook 25, InventoryManager 78, Storekeeper 39 |
| C4 KW rules ported to the link table | ✅ plan groups oldest first, manual last; reservation; re-request targets; adoption |
| C5 column drop | ✅ copy → verification block (raises on mismatch) → drop |
| C6 KS P13/P14 superseded; docs updated | ✅ |
| C7 donor created first | ⚠️ done, but "never a duplicate" doesn't hold (B10) |
| C8 ERD/TABLES | ✅ |
| Earlier review F2 checks | (a) ❌ three different "free stock" calculations (A4). (b) ✅ no reference cycle. (c) ✅ `Error.Extensions` reach ProblemDetails. (d) ✅ convert = Manage **AND** Production.Create, and the Cook gets 403 on the costing routes, **but** reaches cost figures through R1/R2 (D2). |
| Plan items | none missing. Partial: KS S11 and P9, SE N3/F3/F7, MC M1/M3/C7/§5 (see findings) |

---

## 2. Must fix before merge (A = stuck states and integrity)

| # | Commit | Finding | Scenario | Fix |
|---|---|---|---|---|
| **A1** | SE-A2 (+KS-A2) | **A partly received PO has no way out.** Cancelling it is refused (`HasReceipts`), and it can never become Received. `PurchaseOrders.cs:470-478` | The supplier delivers 4 of 10. The orders stay AwaitingPurchase forever. The `request-materials` fallback moves them on, but readiness still sees the PO as open, so they never become Ready. The season close check lists the PO, and its "Cancel" action fails, **so the season can never close.** | Add a **close short** action for PartiallyReceived POs (`POST /purchase-orders/{id}/close-short`, status `ClosedShort`, lines frozen at the received quantity). It publishes `PurchaseOrderReceived{IsFullyReceived=true, ClosedShort=true}` so Kitchen raises the top-up for what arrived. Point the close-check action at it. |
| **A2** | SE-A2 | **Readiness isn't re-run when a PO finishes or is cancelled.** `PurchaseOrderReceivedHandler` returns early when a top-up already exists, and Kitchen has no handler for a cancelled PO. `request-materials` is allowed while the PO is still open. | `request-materials` runs while the PO is Sent. The top-up is issued and received, but the orders are excluded because the PO is open. The PO is then fully received, and the handler returns early. The orders stay AwaitingMaterials. | Call `RefreshForKitchenAsync` **before** every early return. Publish `PurchaseOrderCancelled` from Inventory and handle it in Kitchen: orders waiting on it go back to AwaitingMaterials with no link, then refresh. |
| **A3** | KW-A/SE-A2 | **A link to a cancelled material request is never cleared.** `ReRequestMaterials.cs:161` only supersedes links to **Rejected** requests. `CancelMaterialRequest` doesn't refresh readiness. | The kitchen cancels a Submitted Initial request. Re-request by `planId` creates a new one, but the old Cancelled link stays active, and readiness needs **all** active links to be Issued or Closed. The order is stuck until it is cancelled. | Treat Cancelled like Rejected everywhere: its orders become MaterialsRejected (refresh from `CancelMaterialRequest`), and re-request supersedes links to Rejected **or** Cancelled requests. |
| **A4** | SE-A2 | **Three separate "free stock" calculations with different expiry dates.** `PlanShortageCalculator` (release, availability, re-request) uses **plan date** expiry. `ProductionReadinessService` and `TopUpService` use **today** and their own reservation code. | A plan dated Monday is released on Wednesday, and a lot expired on Tuesday. Release counts the lot, so it requests too little. Readiness excludes it, so the order is never Ready. Re-request sees no shortfall. This is the same stall as the KW11 bug. | Use **one** `KitchenFreeStock.GetAsync(db, kitchenId, excludeOrderIds, ct)`: expiry measured against today, minus Ready reservations. Call it from all five places. |
| **A5** | KW-A (R5) | **Cancelling an order can close the plan for good.** `PlanCompletion.cs:43-46`. Closed is final. | Line A is Produced. The user cancels line B's order in order to regenerate it. The plan closes, so the next release returns `409 Plan.Closed` and line B can never be made. Any live request stays open. | **Default (owner can change, §4):** auto-close only from **Produce**. After a Cancel, set `CanClose=true` on the plan detail and let the user close it with the existing Close action. Closing a plan also cancels its still-open Draft or Submitted requests. |
| **A6** | KS-A1 | **Department Managers see the staff of every kitchen.** `GetKitchenStaffDashboard.cs:18-21` treats any `HR.Employees.View` holder as org-wide, but the Manager role has it scoped to its own departments. | A Manager calls `/api/kitchen/staff-dashboard` and gets every kitchen's staff and today's leave. `by-employee/{id}` answers for anyone. | Treat the caller as org-wide only when `!employeeContext.IsScopeLimitedFor(HR.Employees.View)`. Otherwise show only staff in the caller's departments, plus their own staffed kitchens. Fix the AMS0002 pragma note. |
| **A7** | KS-A2 | **A PO-linked receipt can change warehouse or supplier and still count against the PO.** `UpdateStockReceiptHeader.cs:55-103`. Confirm doesn't re-check. | A receipt for a kitchen PO is edited to KPROOF-MAIN, then confirmed. The stock lands in the main warehouse, but the PO becomes Received and the kitchen tops up from goods it doesn't have. | Changing warehouse or supplier on a linked receipt → 409 `Receipt.PurchaseOrderMismatch`. At confirm, re-check the warehouse/supplier match and that the PO is Sent or PartiallyReceived. Also block changing a PO's warehouse once the PO was raised by the kitchen (created by the `KitchenPurchaseRequested` handler). |
| **A8** | SE-A1 | **N8: an inactive kitchen still accepts writes** (confirmed). `KitchenScopeGuard` never reads `IsActive`. `generate-orders` and produce also have **no season guard**, so they can create documents with no season. | Edits, cancels, produce, staff changes and document confirm all work on a closed-season kitchen. | `EnsureKitchenWritableAsync` → 409 `Kitchen.Inactive` for **user** writes; system/inbox paths are exempt. Add `SeasonGuard` to `GenerateProductionOrders` and `ProduceProductionOrder`. Move N8 from Blocked to Done. |

## 3. Should fix in the same session (B = money, costing, reports)

| # | Commit | Finding | Fix |
|---|---|---|---|
| **B1** | SE-A3 | **The PO estimate-vs-actual difference compares ordered × estimate with received × actual** (`ProductionReportBuilder.cs:180-189`, same in R2). Order 10 @ 12, receive 5 @ 13 → it shows −55; the real figure is +5. | Difference = `Received × (actual − est)`. Keep `Ordered × est` as a separate "budgeted" column. The actual unit value is averaged over **valued** receipts only; multiply it by the valued quantity only. |
| **B2** | SE-A3 / MC-A2 | **One PO is shared by every order of a release.** Each order's R1 §5 and each dashboard "money still needed" row carries the **whole** PO, so plan rows add up to N × the PO. | Allocate each PO line to the orders by each order's share of that product's missing quantity (store it on the link at release). If that's too big, show §5 once, as "shared purchase order (plan level)", with no money on the per-order rows. |
| **B3** | SE-A3 | **F7 freezes the totals but not the per-product estimate.** Cost lines, the no-price count and MC 4b are recomputed live, so after a price change the lines no longer add up to the frozen total. | At produce, store `EstimatedUnitValue` + `EstimateSource` on each `ProductionConsumption` row (new columns), plus `UnpricedCount` on the order. R1 and 4b read them. |
| **B4** | SE-A3 | **Orders migrated with a synthetic history row report durations of 0 h.** | "Created" comes from `order.CreatedAtUtc`. If the only history row is the migrated one, return `TimelineIncomplete=true` and null durations. |
| **B5** | SE-A3 | **CSV formula injection** (`KitchenReportEndpoints.cs:243-253`). | For text cells, prefix `'` when the value starts with `= + - @ \t \r`. Leave numbers alone. |
| **B6** | MC-A1 | **The R1 4b standard is stale after a future-dated price or an E4 move.** The snapshot is only written "today". | R1 uses the live calculator at the production date whenever any `IngredientPrices` row for the meal's products has `EffectiveFrom` in `(snapshot.AsOfDate, productionDate]`. Otherwise it uses the snapshot. The dashboard uses the same rule (it removes MC #6, where the dashboard and R1 disagree). |
| **B7** | MC-A1 | **`IngredientPrices` has no uniqueness rule, and `PUT` rewrites history.** | Add a unique filtered index on (ProductId, KitchenId, EffectiveFrom) WHERE IsActive (NULLS NOT DISTINCT). `PUT` may only deactivate or change notes; a price correction is a new row. |
| **B8** | SE-A3 | **The E4 estimator accepts inactive suppliers and a 0 unit value, and loads every receipt ever.** | Active suppliers only; `UnitValue > 0`; latest value per product with `DISTINCT ON` in SQL. |
| **B9** | MC-A2 | **A phone match can return an inactive supplier, or a Vendor**, and the quote is then stuck in Accepted. | Match **active** suppliers, preferring donor types. If only an inactive one matches → 409 `Quote.DonorInactive`. Accept also checks `IsActive` on the result. |
| **B10** | MC-A2 | **Phone formats aren't normalised, and an empty phone always creates a new donor.** | Normalise Egyptian numbers (`+20` / `0020` / `20` → a leading `0`, 11 digits). With no phone, require an explicit `donorSupplierId` or an exact name match. Correct the C7 claim. |
| **B11** | MC-A2 | **A quote accepted with no kitchen never appears in R2.** Quotes with no season appear in every season. | Set `SeasonId` at accept from the kitchen's active season (require a kitchen at accept). Filter out quotes with no season. |
| **B12** | MC-A1 | **Quote-only meals (inactive by design, C1) never show up in the «بلا سعر» list.** | Include inactive meals that are used by a Draft/Sent quote. |

## 4. Smaller fixes and owner decisions (C / D)

| # | Item | Default in the prompt |
|---|---|---|
| C1 | DS: the sources and available-stock reads count **expired** batches, so the picker shows stock that add-line then refuses | Filter to not expired as of today |
| C2 | DS: changing a Draft's warehouse leaves overridden lines on batches in the old warehouse | The reallocator re-checks overridden batches against the new warehouse |
| C3 | KS: the kitchen-store link lock ignores open POs | Add POs in Draft, Sent or PartiallyReceived to `IsLockedAsync` |
| C4 | KS: cancelling a confirmed receipt reverses the PO counts but publishes nothing (the PROGRESS claim is false) | Publish `PurchaseOrderReceived{IsFullyReceived=false}` on cancel; Kitchen only refreshes |
| C5 | KW: producing an AwaitingPurchase order returns `NotDraft` | Return `MaterialsNotReceived` |
| C6 | KW: cancelling an order doesn't refresh readiness; re-request on a Closed plan still creates a request | Refresh after cancel; re-request → `Plan.Closed` |
| C7 | KW: concurrent readiness passes can over-reserve stock | `pg_advisory_xact_lock(hashtext(kitchenId))` at the start of `RefreshForKitchenAsync` and in `PlanCompletion` |
| C8 | KS: `GET /api/suppliers` is opened to the Cook in full (phones, tax numbers) | A slim lookup (id, nameAr, type, isActive) for the kitchen-store gate |
| C9 | SE-A2 `Down()` recreates a single-column unique index that fails on today's data | Make `Down()` throw `NotSupportedException` ("restore the backup"), as the runbook says |
| C10 | N+1 queries: the store overview, the PO reader, the plan report (≈20 queries × orders), R2 in-kind | Batch by id sets |
| C11 | Earlier review F3–F6: regression suite, `cloud-verify.sh` numbers, deploy runbook, top-up log line | Keep as written there |
| **D1** | **R5 on Cancel** (A5) | Close only from Produce; after Cancel, `CanClose` + a manual close |
| **D2** | **The Cook sees cost and donor money in R1 (4b, 4c) and R2** (MC plan §6: "cost data is management-only") | Null out `PerMeal`, `Quote` and `Quotes`, and all money fields, unless the caller has `Costing.View` / `DonationQuotes.View` |
| D3 | Readiness is all-or-nothing per plan | Keep (it matches the spec) |

## 5. PROGRESS / CLAUDE.md claims that are false

1. SE-A1: "E3 guard on the 12 creation paths". `generate-orders` is missing, and produce is a user action, not a system one.
2. SE-A1 N7: "each blocker has a way out". A PartiallyReceived PO has none (A1).
3. KS-A2: "PurchaseOrderReceived published on every confirm/cancel". It is published on confirm only.
4. KS-A1: "HR sees every kitchen" is safe. In fact any `HR.Employees.View` holder does, including Managers (A6).
5. SE-A3: "a PO serving several orders counts once". That's true only for the plan totals (B2). "F7 snapshotted" covers only the totals (B3).
6. MC-A1: "a future price shows up in snapshots written on or after its date". Nothing writes that snapshot (B6).
7. KW-A: "old handlers unchanged". SE-A2 changed the shortfall calculation that `generate-request` uses (intended, but the comment at `GenerateShortageRequest.cs:75` is stale).

## 6. What was verified clean

- **Outbox:** the flush-inside-decorator design doesn't duplicate outbox rows or events.
- **R6:** every 23505 catch still maps to the kept index name.
- **Status checks:** no Draft-only checks where "open" was meant.
- **S7 warehouse access rule:** every Inventory write through S8 calls the write guard, and the rule is the same from both sides.
- **Contracts:** no project-reference cycles.
- **Extractions:** `RecipeRequirement` is one extraction.
- **Top-up:** idempotent (inbox + existence check + index).
- **Status history:** one writer through `ChangeStatus`, plus insert-only triggers.
- **Seasons:** stamped in one place, never re-stamped on update.
- **F9:** the snapshot is written in the close transaction.
- **Scope:** reports and the dashboard apply kitchen scope.
- **Permissions:** convert needs both permissions (AND).
- **Quote money math:** correct (4790 − 1200 = 3590).
- **Order extras:** the 7-day window uses Cairo dates.
- **Errors:** every new error code has both an ar and an en resx entry.

---

## 7. Next steps

1. Run the prompt below (`KITCHEN-API-FIX-PROMPT.md`): one session, 3 commits on `kw-a`.
2. Review its report here.
3. Merge PR #8, then delete the User-scope `AMS_ADMIN_*` variables.
4. Then start the web chain.
