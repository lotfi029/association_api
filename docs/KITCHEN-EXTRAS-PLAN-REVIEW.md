# Review: KX-A0 findings and the revised KX-A1…A6 plan (FR-017 extra materials)

**Reviewed:** the KX-A0 findings table (17 rows), the answers Q1–Q4, and the session plan for KX-A1…A6.
**Against:** `KITCHEN-EXTRAS-PLAN.md` (X-D1…X-D11), `KITCHEN-FRS-FR017-EXTRA-MATERIALS.md`, and the kitchen code as reviewed on 2026-10-14.
**Date:** 2026-10-14

## Verdict

**Approve, with 12 corrections. Six of them must be fixed before KX-A1 starts.**

The KX-A0 research is good:
- It cites file and line for each answer and reads the code rather than the plan.
- It correctly found the four real conflicts: the private `ChangeStatus` method, the V1 "grant everything" trap, the missing kitchen settings store, and the risk of requesting extra lines twice.
- The answers to Q1–Q4 are sound.

The problems are in what those answers **leave open**. The serious ones are:
- the approver cannot reach the extra, because of kitchen scope (C1);
- a seeding-order trap that silently loses the FinanceManager grant on a fresh database (C2);
- an idempotency index placed on a column that does not exist (C3);
- `TotalCost` being left including overhead (C4);
- three dead ends in the purchase and rejection paths (C5–C7).

---

## What is accepted as written

| Item | Why it is fine |
|---|---|
| Findings 1–2: append `Purpose = 5` and `PurchaseOrderSource = 4`, byte storage, and `Enum.TryParse` mapping the source string | Append-only. The event shape is unchanged. |
| Finding 3: add `AND "Purpose" <> 5` to the index filter and keep its name | The four places that catch the index by name keep working. Keep the proof with two extras on one plan. |
| Finding 4: readiness already counts any linked request | Adding the link is enough. |
| Finding 5: deleting an unconsumed extra line on cancel, as a BR-007 exception | Acceptable, because the extra itself and its history keep the quantities. See C9 for the condition. |
| Finding 9: `"FinanceManager"` | Matches `FinanceRoleNames`. |
| Finding 10: totals 53 / 204, and fixing the stale "43" comments | Correct. |
| Finding 11: copy the history trigger exactly, with **no REVOKE** | Correct ("copy exactly" wins). See C10 for production grants. |
| Finding 13: the extra branch runs first in both PO handlers | Correct shape. See C3, C5 and C6 for what it must also do. |
| Finding 14: leave open POs alone on cancel | Acceptable for v1 (Kitchen has no cancel-PO event). See C8. |
| Q1: `ReopenForExtra`; the order never takes the extra's PO; readiness waits on the extras' open POs | Correct. The single `PurchaseOrderId` on the order stays for the plan PO. |
| Q2: V5 grants, plus a one-time cleanup that removes `Extras.Approve` from KitchenManager | Correct. See C2 for the FinanceManager half. |
| Q3: the settings go in `inv.Settings` under `Settings.Update`, read through `IKitchenExtraSettingsReader` | Correct. Same precedent as `KitchenStoreManagedFrom`. See C11. |
| Q4: `IsExtra` lines are left out of the shortage, TopUp and plan re-request calculations, and kept in readiness, Produce and costing | Correct. See C6 for the re-request gap it opens. |
| Lock order: permission → `EnsureKitchenWritableAsync` → `KitchenReadinessLock` → 409 checks | Correct for kitchen users. See C1 for approvers. |

---

## Corrections

### Must fix before KX-A1

**C1 — The approver cannot reach the extra (scope). Severity: High.**
- **The problem:**
  - `Kitchen.Extras.Approve` goes to FinanceManager, who is **not kitchen staff** and holds neither `Kitchens.ViewAll` nor `OperateAll`.
  - With the stated lock order, `EnsureKitchenWritableAsync` returns **404 on every approve and reject**.
  - The list `GET /api/kitchen/extras` goes through `ApplyKitchenScope`, so the approver's inbox is **empty**.
- **The fix:**
  1. **Approve, reject, and the approver's reads** use a dedicated guard, `KitchenApprovalScope`, defined as follows:
     - a caller who holds `Kitchen.Extras.Approve` acts **organisation-wide on extras only**;
     - the guard checks that the kitchen exists, takes the kitchen row `FOR SHARE` and `KitchenReadinessLock` (the same order as before), but **does not require staff membership**;
     - any other caller goes through the normal guard.
  2. In the list and detail queries:
     - when the caller holds `Extras.Approve` → every kitchen (and the `PendingApproval` tab);
     - otherwise → `ApplyKitchenScope`.
  3. Register the guard in AMS0002's scope-gate names, and record it in CLAUDE.md as an intentional organisation-wide permission, like `MaterialRequests.Reject`.
- **The proof (KX-A3):** FinanceManager, with no `KitchenStaff` row, lists and approves an extra in kitchen B. A Cook calling approve gets 403.

**C2 — V5 can silently lose the FinanceManager grant on a fresh database. Severity: High.**
- **The problem:**
  - `GrantOnceAsync` **skips a role that doesn't exist and still writes the marker**.
  - If `KitchenRoleSeeder` runs before `FinanceRoleSeeder` at boot, FinanceManager is missing when V5 runs. V5 then grants nothing and never runs again.
  - The existing dev database hides this, because the role already exists there.
- **The fix:**
  - Check the boot order of the seeders, and quote the file and line.
  - Put the FinanceManager grant (`Extras.View` + `Extras.Approve`) in a **new marker step in `FinanceRoleSeeder`** (for example `Seed.FinanceRolesV<n>`).
  - Keep only the KitchenManager and Cook grants, and the KitchenManager cleanup, in `KitchenRoleSeeder` V5.
  - Each seeder then grants only roles it is sure exist.
- **The proof:**
  - On a **fresh** database: FinanceManager has `Extras.Approve`, and KitchenManager does not.
  - On the **pre-seeded** database (C12): the same result.

**C3 — The idempotency index is on a column that does not exist. Severity: High.**
- **The problem:** the KX-A0 plan says "unique partial index on (ExtraId, SourcePurchaseOrderId)" for the Extra request created when an extra's PO is received. But §2.2 puts `ExtraId` on **`MaterialRequestLines`**, not on `MaterialRequests`, so a request-level unique index cannot be built.
- **The fix:**
  - Add **`MaterialRequests.SourceExtraId uuid NULL`**, and keep `ExtraId` on the line as well, for reporting.
  - Add a unique index on (`SourceExtraId`, `SourcePurchaseOrderId`) with NULLS NOT DISTINCT, filtered `"SourceExtraId" IS NOT NULL AND "Status" IN (1,2,3)`. It covers both the approval-time request (PO null) and the request created when the PO is received.
  - The handler still checks for an existing row first (review lesson M5), then relies on the index.
- **The proof (KX-A3):** reset `processed_utc` on the outbox row and replay. No second request is created and no 23505 error appears in the log.

**C4 — Make the `TotalCost` meaning explicit. Severity: High.**
- **The problem:**
  - KX-A4 says "new nullable fields only".
  - But `ProductionOrder.TotalCost` is what freezes `MealBatch.UnitCost` (TotalCost ÷ ProducedQty), and the R1, R2 and season reports read it.
  - If overhead extras stay inside `TotalCost`, the cost per meal is wrong everywhere, whatever the new fields say.
- **The fix:**
  - **`TotalCost` and `ValuedQty`/`UnvaluedQty` cover only the lines that count toward the meal**: recipe lines plus extras charged to the production.
  - Add new nullable fields on `ProductionOrder`: `ExtrasChargedCost` and `OverheadCost`.
  - Overhead consumption is still written with `ChargeToOverhead = true`, and it is reported only through `OverheadCost`.
  - Add a CLAUDE.md line saying that `TotalCost` excludes overhead from KX on.
- **The proof (KX-A4):** one order with one charged and one overhead extra.
  - `MealBatch.UnitCost = (recipe + charged + batch money) / produced`.
  - R1, the meal-cost endpoint and the season report all agree.

**C5 — A cancelled or closed-short extra PO leaves the order stuck. Severity: Medium.**
- **The problem:**
  - After PO cancel, the plan only clears the extra's PO and writes a note. The order line still carries the purchase quantity, so readiness never reaches Ready (coverage fails) and nothing tells anyone why.
  - `PurchaseOrderReceived` with `ClosedShort` creates an Extra request for the received quantity only. Again the line keeps the full quantity, and Produce fails FEFO.
- **The fix:**
  1. **PO cancelled:**
     - set the extra's `SourceStatus = PurchaseCancelled` (a new byte enum field, null otherwise);
     - write the history note;
     - show it in the dashboard "needs action" list.
     The kitchen then chooses one of:
     - **(a)** cancel the extra, which is allowed because nothing was received;
     - **(b)** `PUT /api/kitchen/extras/{id}/reduce {quantity, note}`: a new action that lowers the extra and its order line to the quantity already covered from the kitchen and the store.
  2. **Closed short:** the handler lowers the order line `ActualQty` by the missing quantity, sets `SourceStatus = ClosedShort`, and writes the history note. No user step is needed.
- **The proof (KX-A3):** both cases, ending with the order able to reach Ready.

**C6 — A rejected Extra request has no re-request path. Severity: Medium.**
- **The problem:**
  - Q4 leaves extra lines out of plan re-requests (correct).
  - But when Inventory **rejects** an Extra request, the order goes to `MaterialsRejected`, and plan-level `ReRequestMaterials` will not include the extra.
  - The only exit is to cancel the extra, which the user may not want.
- **The fix:** `ReRequestMaterials` with `materialRequestId` = an **Extra** request creates a new Extra request with the same `SourceExtraId`, for the extra's remaining store quantity, and supersedes the old link. Plan-level re-request stays as Q4 says.
- **The proof (KX-A3):** reject the Extra request → re-request it → a new request is linked and the order returns to AwaitingMaterials.

### Fix in the session where it lands

**C7 — An extra PO received after the order was produced or cancelled (KX-A3). Severity: Medium.**
- **The problem:** if the order is already Produced (the kitchen had enough of the product from elsewhere) or Cancelled, creating an Extra request moves stock to the kitchen for nothing.
- **The fix:**
  - When the order is not open, the PO-received handler **does not** create a request. It sets `SourceStatus = ReceivedAfterClose` and writes a note.
  - The goods stay in the store and are reported in the extras report as «مستلم بعد الإغلاق».
  - **Produce does not get a new guard for open extra POs.** FEFO already prevents producing short, and this rule covers the other case.

**C8 — Plan Close and season close must also list the extras' open POs (KX-A4). Severity: Low.**
- `CloseProductionPlan` returns `openPurchaseOrderIds` for the plan's own PO. Add the open POs of the plan's extras to that list.
- `SeasonCloseCheckBuilder` should list them under the existing "open POs" blocker.
- This works with or without the season-close fix from the module review (H1).

**C9 — The conditions for cancelling an extra and deleting its line (KX-A2/A4). Severity: Low.**
- **What to check first:** verify that `ProduceProductionOrder` and `UpdateProductionOrderLineQuantity` accept or reject a line with ActualQty 0, and quote the code.
- **Conditions:** the line is deleted only if **all** of the following hold:
  - the order is not Produced;
  - nothing is issued on the extra's request line;
  - nothing is received on its PO;
  - no consumption row exists.
- **Otherwise:** return 409 `Extra.AlreadyInUse`.
- **Before deleting:** write the extra's history row with the line's last quantities, so the deleted line is still traceable.

**C10 — Production database grants for the new tables (KX-A1). Severity: Medium.**
- The API was deployed to the Hostinger VPS using `deploy/migrate/99-grants.sql`.
- Check whether the production app role relies on default privileges or on explicit grants.
- If it relies on explicit grants, add `ProductionExtras`, `ProductionExtraStatusHistory` and the `kxr` sequence (USAGE/SELECT/UPDATE on the sequence; SELECT/INSERT on the history, with no UPDATE or DELETE).
- **The proof:** connect as the app role in the local Docker setup, insert an extra, and confirm that an UPDATE on the history table is refused.

**C11 — Settings validation and caching (KX-A2). Severity: Low.**
- Add both keys to the per-key validation switch in `UpdateInventorySetting`:
  - limit: a decimal ≥ 0;
  - percent: 0–100.
- If `InventorySettingsReader` caches values, `IKitchenExtraSettingsReader` must read through the same cache with the same invalidation. Quote what you find.
- The web plan's KX-W4 "settings section" moves to the existing **Inventory → Kitchen** settings group, under `Settings.Update`.

**C12 — Proving the V5 upgrade path in the cloud (KX-A0/A2). Severity: Medium.**
- **The problem:** the cloud container starts with an **empty** database. A fresh database shows only the fresh-database path. Plan §4 and Q2 depend on *both* paths reaching the same state: a fresh database, and one where V1–V4 ran before the new permissions existed.
- **The fix:** before KX-A1, build an "upgrade" baseline:
  1. start the API on `origin/master` against a new database `ams_kx_upgrade`, so V1–V4 seed under the old 49-permission registry;
  2. take a `pg_dump -Fc` into `docs/kx-baseline/`;
  3. switch to `kitchen-extras` and boot.
  Run the proofs on `ams_kx_upgrade` and on a fresh `ams_kx_fresh`. Record both role-claim lists for KitchenManager, Cook and FinanceManager in PROGRESS.
- Add KitchenManager `Extras.Approve` = **absent on both databases** to the KX-A2 proof.

---

## Other notes (no change to the plan)

- **Clash with the module-review fixes:** `KITCHEN-REVIEW-FIX-PROMPT.md` (the KRF sessions) also edits `ConfirmKitchenIssue`, `CancelProductionOrder`, `SeasonCloseCheckBuilder` and the PO handlers.
  - If KRF lands first, rebase `kitchen-extras` onto it.
  - If not, record in CLAUDE.md that KRF must keep the extra branches.
  - Either way, **do not run the two branches in parallel.**
- **Auto-approval:** record it in the history as a system row with the note «ضمن صلاحية مدير المطبخ (≤ الحد)», not as an approval by the requester. Then the SoD rule ("approver ≠ requester") stays true for every human approval.
- **Preview** is a POST with no write. Mark it read-only in the CQRS pipeline so the transaction decorator does not open a write transaction or take locks.
- **The FEFO error message at Produce** should name the extra lines with their `KXR_` number, so cooks can tell which shortage comes from an extra.

## Revised decisions to add to PROGRESS `## KX-A0`

| # | Decision |
|---|---|
| X-D16 | The approver scope guard `KitchenApprovalScope` is organisation-wide for holders of `Extras.Approve`, and is used by approve, reject and the approver's reads (C1). |
| X-D17 | The FinanceManager grant goes in a new `FinanceRoleSeeder` step. `KitchenRoleSeeder` V5 = KitchenManager and Cook grants plus the KitchenManager cleanup (C2). |
| X-D18 | New column `MaterialRequests.SourceExtraId`, and the unique index on (SourceExtraId, SourcePurchaseOrderId) (C3). |
| X-D19 | `TotalCost` excludes overhead. New fields `ExtrasChargedCost` and `OverheadCost` (C4). |
| X-D20 | New field `ProductionExtra.SourceStatus` (PurchaseCancelled, ClosedShort, ReceivedAfterClose), and the new action `reduce` (C5, C7). |
| X-D21 | Re-requesting an Extra request is allowed per request (C6). |
| X-D22 | Production grants are checked and extended for the new tables (C10). |
| X-D23 | Upgrade and fresh database proofs for every seeding change (C12). |

## Revised session content (only the changes)

| Session | Add |
|---|---|
| KX-A0 | Quote the seeder boot order (C2), the zero-quantity handling (C9) and the grants model (C10). Build the `ams_kx_upgrade` baseline (C12). |
| KX-A1 | `MaterialRequests.SourceExtraId` and its index (C3). `ProductionExtra.SourceStatus` (C5). `ProductionOrder.ExtrasChargedCost`/`OverheadCost` (C4). Grants (C10). |
| KX-A2 | `KitchenApprovalScope` and the approver read scope (C1). The `FinanceRoleSeeder` step (C2). Settings validation and caching (C11). Proofs on both databases (C12). |
| KX-A3 | The approver proof (C1). Idempotency through `SourceExtraId` (C3). PO cancel, closed short and received-after-close (C5, C7). The `reduce` action. Extra re-request (C6). |
| KX-A4 | `TotalCost` excludes overhead, with the three-way agreement proof (C4). Cancel conditions (C9). The open extra POs in plan and season close (C8). |
| KX-A5 | Extras report columns: `SourceStatus`, «مستلم بعد الإغلاق». |
| KX-W1/W3/W4 (web) | The approver inbox works for non-staff approvers. The `reduce` action and `SourceStatus` pills. Settings under Inventory → Kitchen. |

The prompt that applies these corrections is in `KITCHEN-EXTRAS-CORRECTIONS-PROMPT.md`.
