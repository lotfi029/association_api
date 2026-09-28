# KITCHEN-API-FIX plan (revised): FIX-1 → FIX-2 → FIX-3 on `kw-a`, runs locally or in the cloud

**Source:** `docs/KITCHEN-API-CHAIN-CODE-REVIEW.md`, the review at `2caaf0f`.

This is Claude Code's fix plan with my review folded in. Wherever it says **(rev Rn)**, that part was changed or added by the review in §0.

The plan works in two places. **§1 Run mode** covers what differs between a local run (Windows) and a cloud run (Claude Code on the web). Everything else is the same in both.

---

## 0. Review of Claude Code's plan

**Verdict: approved with 17 revisions.**

What it gets right:
- it maps every review item (A1–A8, B1–B12, C1–C11, D1–D2);
- it found real code facts the review didn't have:
  - `ReceivingErrors.PurchaseOrderMismatch` already exists;
  - `PurchaseOrder.Source` marks POs raised by the kitchen;
  - `PurchaseOrderStatus` is a `byte`, so FIX-1 needs no migration;
  - the event contract can only grow by adding nullable fields.

The revisions below fix gaps, risks and two ordering problems.

| # | Where | Problem | Revision |
|---|---|---|---|
| R1 | A1 | After a PO is closed short, a receipt can still be cancelled. The counts go down, but the top-up was already raised on stock that is now leaving. | Refuse to cancel a confirmed receipt whose PO is ClosedShort: 409 `PurchaseOrder.ClosedShortLocked` (ar+en). |
| R2 | A4 | `RequirementsAsync` also feeds the plan-requirements **read**. Moving expiry to "today" changes what that screen shows. | This is intended. Record it as a behaviour change in "Decisions taken", and prove it once (proof 5). |
| R3 | A5 | `CanClose` and Close don't say what happens when orders are still open. Closing also leaves a plan's Draft PO behind. | `CanClose` = Approved, at least one order, and **no open order**. Close with open orders keeps today's behaviour (unchanged, recorded). The Close response lists the plan's open POs, which aren't cancelled across modules; the season close check still catches them. |
| R4 | A8 | Kitchens that were inactive at the SE-A1 backfill still hold open documents. After A8, the only way to clean them is to activate a season. | Before the change, a psql **pre-check** lists open documents on inactive kitchens (record the counts). PROGRESS gets a table of every handler that calls `EnsureKitchenWritableAsync` and whether it is now blocked on an inactive kitchen. |
| R5 | C7 | `hashtext()` is 32-bit and sits in the same Postgres-wide key space as `BeneficiaryNeedLock`. A new raw-SQL helper duplicates `AdvisoryLock`. | Reuse `BuildingBlocks.Persistence.AdvisoryLock.AcquireXactAsync`. Add `KitchenReadinessLock.KeyFor(kitchenId)` with a namespace tag `0x4B52` ("KR"), built like `BeneficiaryNeedLock`. Take the lock **before** the flush in `RefreshForKitchenAsync`; `PlanCompletion` takes the same key (re-entrant in one transaction). Check that `40P01` (deadlock) maps to a 409, not a 500. |
| R6 | A1/A2 | New and changed events need their registrations checked. | `PurchaseOrderCancelled` is enqueued only when the PO has a kitchen (from its warehouse, else `SourceKitchenId`). Its inbox handler is registered the same way `PurchaseOrderReceivedHandler` is. The trailing `bool? ClosedShort = null` must deserialize from old outbox rows; prove it with one replay. |
| R7 | FIX-1 proofs | PO status and receipt rules changed, but the KS-A2 PO lifecycle and the SE-A1 close proof aren't re-run. | Add both to the FIX-1 regression list. |
| R8 | B2 backfill | The pro-rata rule must be the same as the runtime rule, rounding included. | Split by each order's requirement of that product (`ProductionOrderLines.ActualQty` for that product), with the remainder on the last order, exactly like release. Record the number of shares written; in a fresh database it is 0. |
| R9 | B6 | The dashboard calls `MealStandardAt` once per produced order, which is a new N+1. | Cache per (meal, productionDate) within the request. Include the dashboard in the C10 before/after query counts. |
| R10 | B7 | `AreNullsDistinct(false)` needs PostgreSQL 15 or later. | Dev is `postgres:17` and the cloud fallback is 16, both fine. Log `SHOW server_version` in PROGRESS. |
| R11 | B10 | Stored supplier phones aren't normalised. | Normalise **both sides** in memory when comparing. Never rewrite stored phones. |
| R12 | B11 | Requiring an active season to accept a quote blocks agreements made before the season opens. | Keep it as the default, recorded under Decisions. The alternative, noted but not built: accept with no season, then stamp the season at convert. |
| R13 | D2 | Other contracts may expose cost too, not only R1 and R2 (order detail `EstimatedFullCost`, batch cost, and others). | Grep every `Kitchen.Contracts` record with a money or cost field. Apply the same redaction to each, and list them all in PROGRESS. Redact **on read** only; never change a stored snapshot. |
| R14 | C8 | S8 opened `GET /api/suppliers` to `Kitchen.Store.View` for kitchen screens such as the sponsor and supplier pickers. Taking that away can break the KitchenManager's pickers. | Make `/lookup` cover every kitchen use: a type filter (donor/vendor), search, ids, and active-only. Record which roles lose `/api/suppliers` and which web screens must switch to `/lookup`, as a note for the web chain. |
| R15 | C10 | A separate plan-level builder would be a second copy of the R1 math. | Extract the row math into shared functions that both the single-order and plan builders call, and load data set-based. Proof: each plan row equals that order's single report. |
| R16 | F4 ordering | `cloud-verify.sh` still expects 153/25, so in cloud mode the **first** gate fails. | Move F4 (the `cloud-verify.sh` numbers) from FIX-3 to **FIX-1**, and update it again in FIX-2 when kit reaches 37. |
| R17 | Stop rule | The plan doesn't say what happens when a fix can't be proven. | This is the chain's F2 rule: commit only green work, push, stop, and report. A finding that doesn't reproduce is **not** a failure: record "not reproduced: <evidence>" and continue. |

---

## 1. Run mode: local or cloud (decide once, at step 0)

**Detect the mode, print it, and record it in every PROGRESS heading** as "(run locally on kw-a)" or "(run in cloud on kw-a)".
- **LOCAL:** Windows (PowerShell), and the Docker container `ams-modular-postgres` exists.
- **CLOUD:** Linux, `scripts/cloud-common.sh` exists, and there is no `ams-modular-postgres` container. This is Claude Code on the web.

**Never run two sessions on `kw-a` at the same time.** Always start with `git pull --ff-only`. One commit can be local and the next cloud, as long as each has been pushed first.

| Topic | LOCAL | CLOUD |
|---|---|---|
| Plan files | `D:\Freelance\Association\docs\KITCHEN-API-FIX-PLAN.md` and `KITCHEN-API-CHAIN-CODE-REVIEW.md`; copy them into the repo's `docs/` in FIX-1 | Must already be **committed on `kw-a`** (cloud sees only pushed files); if missing → stop and report |
| Environment setup | `docker start ams-modular-postgres`; the dev DB `ams_modular` on port 5544 with its KPROOF history | Run `scripts/cloud-setup.sh`, then `cloud-seed-users.sh`, then `cloud-kproof-data.sh`, then `scripts/cloud-verify.sh`. If the SDK, NuGet or Postgres can't come up → **stop, commit nothing** (no build gate means no green work), and report what's missing |
| Prerequisites | none new | Allowed domains: dot.net, builds.dotnet.microsoft.com, dotnetcli.azureedge.net, dotnetcli.blob.core.windows.net, ci.dot.net, **api.nuget.org**. Env vars: `AMS_SEED_ADMIN_PASSWORD` and `AMS_TEST_PASSWORD`, which must differ |
| Admin login | `AMS_ADMIN_USER` / `AMS_ADMIN_PASSWORD`, copied from Windows User scope into the one PowerShell → node child process | `admin@local` with `AMS_TEST_PASSWORD` (the CLOUD-0A rule) |
| Test users `kproof.<role>` | Password = the `AMS_SEED_ADMIN_PASSWORD` user-secret, read in memory with `dotnet user-secrets list --json --project src/Api` | `kproof.<role>@local` with `AMS_TEST_PASSWORD` (from `cloud-seed-users.sh`) |
| Backup before a migration | `pg_dump -Fc` in the container, then `docker cp` to `D:\Freelance\Association\backups\ams_modular_pre_FIX-<n>_<date>.dump` (size > 0) | `pg_dump -Fc` to `$HOME/backups/…` (a disposable DB; used only to roll back within the session). Record it as "cloud backup, not persisted" |
| Applying a migration | `dotnet ef migrations script --idempotent --context X`, then `psql -v ON_ERROR_STOP=1` | the same |
| Data needed by a migration | the dev DB already has PO-linked orders | Before FIX-2's migration, the DB must contain PO-linked orders (**R8**). If the container is new, first re-run FIX-1 proofs 1–3 to create them, so the backfill is exercised; record the share count |
| API | `dotnet run --project src/Api` on :5280 (Development); stop it before each build | the same, with `--no-launch-profile` and `ASPNETCORE_ENVIRONMENT=Development` from `$HOME/.ams-env` |
| Fresh DB gate | `ams_modular_fix<n>_fresh`: the six idempotent scripts, then :5281 `/health` 200 + catalog; **keep** the DB | `scripts/cloud-fresh-check.sh` (plus the catalog check) |
| Environment gate | the psql catalog, role counts and `\dt` | `scripts/cloud-verify.sh` green (its numbers are updated in FIX-1 and FIX-2, **R16**) |
| Push | `git push origin kw-a` after every commit | the same (unpushed work is lost when the container ends) |
| PR #8 update | `gh pr edit 8` | `gh`, or the GitHub integration if present; otherwise paste the new PR body into the report |
| Proofs | the local KPROOF history (old Draft orders exist) | the data from `cloud-kproof-data.sh`; any data a proof needs is created by the proof itself (a fresh tag) |
| After finishing | the owner deletes the User-scope `AMS_ADMIN_*` variables after the merge | nothing to delete |

**Same in both modes:**
- nothing secret is printed or written anywhere;
- all proofs that need a token run in ONE node process per commit, and scratch scripts are deleted at the end;
- KPROOF data only; Arabic only from UTF-8 files or node;
- never delete data;
- never push master, never merge PR #8;
- no questions: take the defaults and record them under "Decisions taken".

---

## 2. Facts from exploration (Claude Code, verified by the review)

**Enums and events:**
- `PurchaseOrderStatus` is a `byte` with no CHECK constraint, so `ClosedShort = 6` needs no DDL. FIX-1 has **no migration**; confirm with `has-pending-model-changes` for all contexts, and take the pre_FIX-1 backup anyway.
- `PurchaseOrderReceived` (`Inventory.Contracts/Events/StockAlertEvents.cs:34`) is published only by `ConfirmStockReceipt.cs:118-124`. It can only gain a trailing nullable parameter (the outbox stores the type's full name): `bool? ClosedShort = null`.

**Markers and existing codes:**
- A PO raised by the kitchen has `PurchaseOrder.Source != Manual`, plus `SourceKitchenId`.
- These errors already exist: `ReceivingErrors.PurchaseOrderMismatch`, `ProductionErrors.MaterialsNotReceived`, `PlanErrors.Closed` and `QuoteErrors.NoActiveSeason`. `Kitchen.Inactive` does not exist yet.

**Helpers:**
- `AdvisoryLock.AcquireXactAsync(db, long[])` needs an ambient transaction, and every caller of the readiness service has one.
- `IEmployeeContext` (Hr.Contracts) can be used from Kitchen.Application. `IEmployeeDirectory` has no department id, so it needs a new member.

**N+1 sites:**
- the overview (`GetKitchenStoreOverview.cs:85-88`);
- `SeasonInventoryReader` (`KitchenCostingReaders.cs:95-110`);
- the plan report (`ProductionCostReports.cs:58-65`);
- R2's in-kind section (`SeasonReportBuilder.cs:154-183`);
- **and the dashboard after B6 (R9).**

**Other:**
- **Query counting:** count the `Executed DbCommand` lines in the API's output (Serilog `Microsoft: Information`).
- `cloud-verify.sh` expects 153/25 (`:7-8, :17-22`). `docs/KITCHEN-DEPLOY.md` doesn't exist yet. `scripts/lib/ams-client.mjs` and `scripts/kproof/*.json` exist and can be reused.

---

## 3. COMMIT 1: FIX-1 (A1–A8, C4–C7, D1, F4)

### A1: close short, with R1
- **Domain.**
  - `PurchaseOrderStatus.ClosedShort = 6`.
  - `PurchaseOrder.CloseShort(reason)` works from PartiallyReceived only; otherwise it fails with 409 `PurchaseOrder.NotPartiallyReceived`.
  - `IsOpen` excludes ClosedShort, and `RecomputeReceiptStatus` leaves a ClosedShort PO unchanged.
- **R1:** `CancelStockReceipt` on a receipt whose PO is ClosedShort → 409 `PurchaseOrder.ClosedShortLocked`.
- **Handler:** `ClosePurchaseOrderShortHandler`, which calls `EnsureWarehouseWritableAsync` and publishes `PurchaseOrderReceived(IsFullyReceived: true, ClosedShort: true)`. The kitchen id comes from the warehouse, falling back to `SourceKitchenId`.
- **Endpoint:** `POST /api/inventory/purchase-orders/{id}/close-short`, gated by `RequireAnyPermission(PurchaseOrders.Manage, Store.Operate)`.
- **Season close check:** `SeasonCloseCheckBuilder.cs:60` shows action `CloseShort` for a PartiallyReceived PO and `Cancel` otherwise; update the documentation in `SeasonContracts.cs`.
- **Unchanged:** the open-PO lists in readiness and `KitchenStoreStockReader` (ClosedShort isn't open).

### A2: readiness after PO changes, with R6
- **`PurchaseOrderReceivedHandler`:** add a local `RefreshAsync`, called before **every** early return. The kitchen comes from the event, or else from the waiting orders.
- **New event:** `PurchaseOrderCancelled(EventId, OccurredAtUtc, PurchaseOrderId, WarehouseId, Guid? KitchenId)`, enqueued by `CancelPurchaseOrderHandler` only for kitchen POs.
- **New Kitchen inbox handler** `PurchaseOrderCancelledHandler`, with a per-method AMS0002 pragma and a CLAUDE.md line. For the orders on that PO:
  - AwaitingPurchase → `ProductionOrder.DetachPurchase()`: AwaitingMaterials with no PO, through `ChangeStatus` so history is written. This is the prompt's "ReawaitMaterials(null)"; record the naming.
  - AwaitingMaterials with that PO → clear `PurchaseOrderId`.
  - The plan's `PurchaseOrderId` → cleared.
  - Then `RefreshForKitchenAsync`.
- **Old outbox rows:** prove one old `PurchaseOrderReceived` outbox row still deserializes, by replaying it or with a unit-sized check in the proof script.

### A3: cancelled requests
- `CancelMaterialRequest` → `RefreshForRequestAsync`.
- Readiness treats `Rejected or Cancelled` the same way (`:63`, `:125-141`).
- `ReRequestMaterials` supersedes links to Rejected **or** Cancelled requests, and the by-request form accepts a Cancelled request.

### A4: one free-stock function, with R2
- **New** `KitchenFreeStock.GetAsync(db, kitchenId, excludeOrderIds, today, ct)`:
  - `KitchenStock` with `Quantity > 0` and not expired as of `today`;
  - minus the lines of Ready orders not in `excludeOrderIds`, floored at 0.
- `today` = `OrganizationCalendar.Today` from the caller, passed as an explicit parameter.
- A per-method pragma, plus a CLAUDE.md line.
- **Callers,** each with its old copy deleted:
  - `PlanShortageCalculator` (drop the plan-date expiry and `ReservedByReadyAsync`);
  - `KitchenAvailability`;
  - `ProductionReadinessService` (keep the in-pass reservation);
  - `TopUpService.StillNeededAsync`.
- Fix the stale comment at `GenerateShortageRequest.cs:76`.
- **R2:** the plan-requirements read now measures expiry against today (behaviour change, recorded).

### A5 / D1: plan completion, with R3
- `PlanCompletion.TryCloseAsync` is called from **Produce only**; remove the call at `CancelProductionOrder.cs:47` and fix the comment at `:15`.
- The plan detail gets `bool CanClose` = Approved, at least one order, and no open order.
- **`CloseProductionPlanHandler`:**
  - keeps its gate (Approved; with open orders it behaves as today, recorded);
  - cancels the plan's Draft/Submitted material requests;
  - calls `RefreshForKitchenAsync`;
  - returns the plan's open PO ids (they aren't cancelled across modules).
- Update KW R5 in CLAUDE.md.

### A6: staff dashboard scope
- **`KitchenStaffScope`:**
  - org-wide when `HasAllKitchens`, or when the caller has `HR.Employees.View` and `!IsScopeLimitedFor(HR.Employees.View)`;
  - scope-limited `HR.Employees.View` → staff in `ManagedDepartmentIds` plus the caller's own staffed kitchens;
  - otherwise → the caller's own staffed kitchens.
- **New** `IEmployeeDirectory.GetIdsInDepartmentsAsync(departmentIds, ct)`.
- The same rule applies in `GetEmployeeKitchensHandler`; correct its pragma note (`:94-98`).

### A7: PO-linked receipts
- **Header update:** a linked receipt changing warehouse or supplier → 409 `Receipt.PurchaseOrderMismatch`.
- **Confirm:** re-check the warehouse/supplier match and that the PO is Sent or PartiallyReceived, using the same comparison as `CreateStockReceipt.cs:78-89`.
- **`UpdatePurchaseOrderHeader`:** a PO with `Source != Manual` changing warehouse → 409 `PurchaseOrder.KitchenRaisedWarehouseLocked`.

### A8: inactive kitchen and missing season guards, with R4
- **Pre-check (R4):** psql lists the open documents on inactive kitchens, per table, and PROGRESS records them.
- **`EnsureKitchenWritableAsync`:** after the 404 scope check, an inactive kitchen → 409 `Kitchen.Inactive`.
  - ar: «المطبخ غير نشط — فعّل موسماً جديداً أولاً.»
  - en: "The kitchen is inactive — activate a new season first."
- **New `EnsureKitchenManageableAsync`** (scope only), used by the season handlers: create/update, activate, close and season sponsors.
- `SetKitchenActive`, inbox handlers and jobs don't use the guard; verify with grep.
- **Season guard:** add `SeasonGuard.RequireActiveAsync` to `GenerateProductionOrders` and `ProduceProductionOrder`.
- **PROGRESS:**
  - a table of every `EnsureKitchenWritableAsync` caller → blocked on an inactive kitchen yes/no;
  - N8 moves from Blocked to Done.

### C4–C7 and F4
- **C4:** cancelling a linked confirmed receipt publishes `PurchaseOrderReceived(IsFullyReceived: false)`.
- **C5:** producing an AwaitingPurchase order → `MaterialsNotReceived`.
- **C6:** cancelling an order → `RefreshForKitchenAsync`. Re-request on a Closed plan → `Plan.Closed`, in both forms.
- **C7 (R5):** `AdvisoryLock.AcquireXactAsync(db, [KitchenReadinessLock.KeyFor(kitchenId)])`.
  - Taken at the start of `RefreshForKitchenAsync`, before its flush, and in `PlanCompletion`.
  - Map `40P01` to a 409 if it isn't already.
- **F4 (R16):** `scripts/cloud-verify.sh` expects catalog 163, kit 36, inv 28, and Admin 163, KitchenManager 47, Cook 25, InventoryManager 78, Storekeeper 39, HR 27, Manager 7, Employee 3.
  - LOCAL: check with `bash -n`.
  - CLOUD: it must pass.

### FIX-1 proofs
1. PO for 10 → receive 4 → close short → top-up for 4 → issue and receive → Ready → produce. The season close check shows no PO blocker. Cancelling that receipt → 409 `ClosedShortLocked` (R1).
2. `request-materials` while the PO is Sent → the PO is fully received → the orders become Ready with no other event.
3. Cancel a PO → its orders become AwaitingMaterials with no PO → re-request by planId → Ready after receive.
4. Cancel a Submitted Initial request → the orders become MaterialsRejected → re-request → Ready after receive.
5. A plan dated in the past, with a lot that expired since → release requests the right quantity → Ready after receive. The requirements read shows the lot as not available (R2).
6. Line A Produced, cancel line B → the plan stays Approved with `CanClose=true` → release regenerates B → produce → the plan closes.
7. `kproof.manager` (a department-scoped Manager) sees only their scope. HR sees all; KitchenManager sees its own kitchen.
8. A linked receipt changing warehouse → 409. Confirming after the PO was cancelled → 409.
9. On a closed-season kitchen, edit plan / cancel order / produce / generate-orders → 409 `Kitchen.Inactive` or `Season.NoActiveSeason`. After activating a season → 200.

**Regression re-runs (R7):** KW proofs 5, 6, 11 and 13; SE-A2 F3 and F4; the KS-A2 PO lifecycle; the SE-A1 close check → close.

**Resx (ar+en):** `Kitchen.Inactive`, `PurchaseOrder.NotPartiallyReceived`, `PurchaseOrder.KitchenRaisedWarehouseLocked`, `PurchaseOrder.ClosedShortLocked`.

**Docs:**
- correct the 7 false claims from review §5 in place, as "Correction, FIX-1:" lines;
- PROGRESS `## FIX-1 (run <mode> on kw-a)` with a coverage table;
- CLAUDE.md `### FIX corrections`.

---

## 4. COMMIT 2: FIX-2 (B1–B12, D2)

### Migrations (backup first; `\dt kit.*` goes to 37; log `SHOW server_version`, R10)
**Kitchen `FIX2Costing`:**
- a new `ProductionOrderPurchaseShares` table (unique on order, PO and product);
- `ProductionConsumption.EstimatedUnitValue` (18,4) and `EstimateSource` (smallint: 1 = catalogue, 2 = last receipt, null = actual);
- `ProductionOrders.UnpricedCount`.
- **Backfill (R8):** split with the runtime rule, remainder on the last order. It reads `inv."PurchaseOrderLines"` (data, not an FK). A verification block checks the shares add up to each line within ±0.001. Record the share count.

**Kitchen `FIX2PriceUnique`:**
- first a psql listing of duplicates, recorded;
- then an `UPDATE` that deactivates the older duplicates (never delete);
- then a unique index `(ProductId, KitchenId, EffectiveFrom) WHERE IsActive`, NULLS NOT DISTINCT, declared in the EF model.

### B1: PO variance
- Add `ValuedReceivedQuantity` to the line ref.
- Budgeted = Ordered × Est.
- Actual = ValuedQty × Actual.
- Variance = ValuedQty × (Actual − Est).
- Apply the same in R2. `EstimatedValue` stays as an alias for Budgeted.

### B2: PO shares
- `PlanReleaseService` writes the shares at release (a quick production request gets the whole quantity).
- R1 §5 uses the share ÷ the PO line quantity. The per-order rows add up to the plan's PO-once total.
- The dashboard's money still needed = the order's share × outstanding × estimate.
- An order with no shares falls back to the whole PO, with a flag.

### B3: frozen estimates
- **At produce:** each unvalued consumption row gets `EstimatedUnitValue` and `EstimateSource`; the order gets `UnpricedCount`.
- **R1 and 4b:** for a Produced order with `UnpricedCount != null`, read the frozen values. Otherwise use the live estimate (documented fallback).

### B4: timeline
- "created" = `CreatedAtUtc`.
- An order whose only history is the synthetic migrated row → `TimelineIncomplete=true` and null durations.

### B5: CSV
- A text cell starting with `= + - @ \t \r` gets a leading `'`. Numbers are left alone.

### B6: standard at the production date, with R9
- **`MealStandardAt.GetAsync`:**
  - the latest snapshot on or before the date;
  - if a price changed after that snapshot and on or before the date → the live calculator at the production date;
  - if there is no snapshot → the live calculator.
- Used by R1 4b and by the dashboard (servings-weighted over produced orders), **cached per (meal, date)**.

### B7: price uniqueness
- POST: a duplicate → 409 `Costing.PriceDuplicate` (pre-check, and catch 23505).
- PUT: changing `UnitPrice` or `EffectiveFrom` → 400 `Costing.PriceImmutable`; notes and IsActive can change; reactivating into a duplicate → 409.

### B8: the estimator
- Catalogue: active suppliers with a value > 0.
- Receipts: `DISTINCT ON (ProductId, SupplierId)` over confirmed receipts with `UnitValue > 0` and a supplier, active suppliers only, then the latest per product. Receipts with no supplier are excluded (recorded).

### B9 / B10: donor matching, with R11
- **Normalise Egyptian phones**, on both sides, in memory: `0020…`, `+20…` or `20…` (12 digits) → `0…`.
- **Matching:**
  - active suppliers first, donor types preferred;
  - only an inactive match → `InactiveMatch`;
  - no phone → an exact active `NameAr` match, or else `PhoneRequired`.
- **Results for accept:** `DonorWriteOutcome` → `Quote.DonorInactive` (409) or `Quote.DonorPhoneRequired` (400). Accept also re-checks that the sponsor is active.
- Correct the C7 note.

### B11: accept stamps the season, with R12
- Accept takes a `KitchenId` when the quote has none; missing both → 400 `Quote.KitchenRequired`.
- Check the kitchen scope, then `SeasonId` = that kitchen's Active season; none → `Quote.NoActiveSeason`. This is a behaviour change, recorded with the alternative (stamp at convert).
- The dashboard drops quotes with `SeasonId == null`.

### B12: the unpriced list
- The «بلا سعر» list and the `costing/meals` default include meals used by a Draft or Sent quote.

### D2: cost visibility, with R13
- Grep every `Kitchen.Contracts` record that has a money or cost field, and list them in PROGRESS.
- A `Redact` step in every read that returns them (R1 single order and plan, R2 season, sponsor and letters, frozen snapshots **on read**, order and batch details):
  - without `Kitchen.Costing.View`: money, cost, `PerMeal` and §5 are null;
  - without `Kitchen.DonationQuotes.View`: `Quote` and `Quotes` are null.
- The CSV applies the same rule: money cells are empty, and the per-meal and quote sections are refused.

### FIX-2 proofs
1. PO for 10 at 12, receive 5 at 13 → variance +5.
2. A plan with 3 orders on one PO → the per-order rows add up to the PO; plan total = PO. Hand-checked.
3. Change a catalogue price after produce → the R1 lines and totals don't change.
4. A future-dated price, produce after its date → the 4b standard uses the new price. Hand-checked.
5. A duplicate price POST → 409; a PUT changing `UnitPrice` → 400.
6. Donor `+201012345678`, then `01012345678` → the same supplier. A walk-in with no phone → 400. An inactive match → 409.
7. The Cook gets no money, 4b, 4c or quotes in R1, R2 or order details; the KitchenManager sees them all.
8. CSV with a donor named `=1+1` → the cell starts with `'`.

**Resx:** `Costing.PriceDuplicate`, `Costing.PriceImmutable`, `Quote.DonorInactive`, `Quote.DonorPhoneRequired`, `Quote.KitchenRequired`.

**Other updates:**
- update `KITCHEN-ERD.md` and `KITCHEN-TABLES.md`;
- set `cloud-verify.sh` kit to 37 (R16);
- PROGRESS and CLAUDE.md.

---

## 5. COMMIT 3: FIX-3 (C1–C3, C8–C11)

### C1–C3: DS and the store lock
- **C1:** the DS sources and available-stock reads show only batches not expired as of today.
- **C2:** the reallocator re-checks each overridden batch against the new warehouse (stock ≥ the line quantity, and not expired). Otherwise 409 `Distribution.OverrideBatchNotInWarehouse`.
- **C3:** `IsLockedAsync` also counts POs in Draft, Sent or PartiallyReceived.

### C8: supplier lookup, with R14
- **New endpoint:** `GET /api/suppliers/lookup?search=&ids=&type=&activeOnly=` → `SupplierLookupItem(Id, NameAr, SupplierType, IsActive)`, gated by `RequireAnyPermission(Suppliers.View, Kitchen.Store.View)`.
- **`GET /api/suppliers`** goes back to `Suppliers.View`.
- **Record for the web chain:** which roles lose `/api/suppliers`, and which screens must use `/lookup`.

### C9: `SESplitRelease.Down()`
- It throws `NotSupportedException("restore the pre-SE-A2 backup")`.

### C10: N+1, with R9 and R15
- **Measure before** editing: count the commands for the overview, the plan report (3 orders), R2 and the dashboard.
- **Changes:**
  - a batched `CountOpenAsync`;
  - `PurchaseOrderLines.ForManyAsync`;
  - plan-report row math shared with the single-order builder, loaded set-based (R15);
  - R2 pre-grouped dictionaries.
- **Record the after counts.** Proof: each plan row equals its order's single report.

### C11: suite, runbook, log line
- **F3 regression suite:** `scripts/kproof/proofs/{kw,ds,ks1,ks2,se1,se2,se3,mc1,mc2,fix1,fix2}.mjs` plus `run.mjs`.
  - Each runner **detects the mode (§1)** and reads credentials the matching way, at runtime only.
  - A fresh tag per run; pass/fail per proof.
  - Run once, all green, and paste the summary into PROGRESS.
- **F5:** `docs/KITCHEN-DEPLOY.md`:
  - the backup;
  - the per-context idempotent scripts in SchemaOrder;
  - pre-checks: the non-null `MaterialRequestId` count, `IngredientPrices` duplicates, and open documents on inactive kitchens;
  - post-checks: catalog, roles, `\dt`, one season per kitchen, 0 unstamped headers, the triggers, the sea/dq/po sequences, the share count;
  - the minimum Postgres version (15);
  - rollback = restore the backup.
- **F6:** `PurchaseOrderReceivedHandler` logs a warning when the waiting orders have no plan line.

**Migration:** none expected; confirm with `has-pending-model-changes`. If there is none, record "no migration, no backup".

---

## 6. Gates (every commit, in either mode)
- **Build:** `dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format … --verify-no-changes` both clean.
- **Counts:** catalog 163; Admin 163, KitchenManager 47, Cook 25, InventoryManager 78, Storekeeper 39, HR 27, Manager 7, Employee 3.
  - `\dt kit.*`: 36 after FIX-1, 37 after FIX-2 and FIX-3; inv 28.
  - CLOUD: `cloud-verify.sh` green.
- **Fresh DB:** as in §1.
- **Secret grep:** node greps `git diff --cached` for the secret values of that mode → 0 hits.
- **"No test projects".**
- **AMS0002:** no new handler-class pragma; every new per-method pragma is listed in CLAUDE.md.
- **Docs:** PROGRESS `## FIX-<n> (run <mode> on kw-a)` with:
  - a coverage table (done / not reproduced / deviated);
  - the proofs (request, response and psql);
  - "Decisions taken".
  Plus CLAUDE.md `### FIX corrections`.
- **Commit** with the `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` trailer, then `git push origin kw-a`, then append `Fix: FIX-<n> done @ <hash>; next = FIX-<n+1>`.
- **Stop rule (R17):** a gate or proof that can't pass within scope → commit only green work, push, stop and report. A finding that doesn't reproduce is recorded and skipped.

## 7. End
- Update the PR #8 body (see §1 for how) with the three commits and their PROGRESS headings, plus the 🤖 footer. Don't merge.
- **Report:**
  - each item: done / not reproduced / deviated;
  - the proofs;
  - the suite summary;
  - the backups and fresh DBs;
  - the final catalog, roles and `\dt`;
  - the mode of each commit;
  - LOCAL only: the reminder to delete the User-scope `AMS_ADMIN_USER` / `AMS_ADMIN_PASSWORD` after merging.
