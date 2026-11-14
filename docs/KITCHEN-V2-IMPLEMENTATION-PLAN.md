# Kitchen V2 + Inventory V3 review: the final implementation plan (API)

**Date:** 2026-11-14 · **Version:** final, rev 2 (single-session review applied: Part G lists what changed)
**Repo:** `lotfi029/association_api` · **Base branch:** `inv-v3` (**not** `master`) · **Work branch:** `kitchen-v2`
**Specification:** `KITCHEN-BRD-FULL.md` v1.4 (D1–D8, P1–P9, R1–R10) · behaviour reference `KITCHEN-PROTOTYPE.html`
**Code reviewed:** the local clone after `git pull origin inv-v3` (Inventory V3 P0–P7 + INV3-W AF-1…AF-10) and the Kitchen module on the same tree. Findings: §A (Inventory V3) and `KITCHEN-CODE-REVIEW.md` (Kitchen, F1–F15).
**Scope:** API only. The kitchen web screens get their own plan after this.

---

## Part A. Inventory V3 code review

### A.0 Verdict

Inventory V3 is **sound and complete for its own scope**:
- one writer (`StockPoster`), with lock ordering, all-or-nothing checks, and reversal at the original rates;
- the insert-only ledger is enforced in the database;
- P3 acceptance numbers match the workflows document (100 @ 20 → 150 / 3,100 → … → cancel 127 / 2,624.67);
- a fresh install works, the probe migrations are empty, and the dead-code grep is clean.

The findings below are about **release safety** and the **seams the kitchen needs**, not about engine correctness.

### A.1 Findings

| # | Sev | Finding | Evidence | Fix (phase) |
|---|---|---|---|---|
| **V1** | **Critical** | **Your local `master` now contains `inv-v3`.** Production deploys itself from `master`, and `INV3_P1_Reset` truncates **every `inv` table** on any database it runs on. Pushing `master` today wipes production inventory and leaves kitchen orders stuck (gate C3). | PROGRESS `## INV3` "Release gates"; CLAUDE.md `## INV3` "never merged, no PR" | **Before anything else:** move your local work to a branch and reset `master` (§A.2). K0 adds a hard guard in `deploy/migrate/run.sh`. |
| V2 | High | **No way to put a kitchen reference on a document.** `StockDocument` has `KitchenId`, `KitchenRequestId`, `SeasonId`, `ExternalRefType/Id/Number`, but `Header` and `SetHeader` never set them, and `IssueTo.Kitchen` always returns 400. | `StockDocument.cs` L60-68, L228 | K3: a `SetKitchenRef(...)` domain method and an `IssueTo.Kitchen` path that is **only** reachable through the kitchen contract. |
| V3 | High | **Kitchen inbox handlers were removed from Inventory**, but Kitchen still raises `KitchenPurchaseRequested`. Nothing consumes it now, so a kitchen purchase silently never becomes a PO. | PROGRESS `## INV3-P7` follow-ups 2–3 | K6: re-add a PO-creating handler (V3 shape, `ExternalRefType = "KitchenLine"`). |
| V4 | Medium | **`KitchenSeasonClosed/ActivatedHandler` are still live** (Scrutor scans the assembly). The INV3 plan said "remove the kitchen handlers"; these two were kept on purpose (they deactivate/reactivate the kitchen store). This is correct, but it isn't recorded. | `IntegrationEvents/KitchenSeasonHandlers.cs` | K1: record in CLAUDE.md that they are kept and why. |
| V5 | Medium | **Transit shortfall has no value trail.** A two-step ST leaves `Sent − Received` on the line and no loss document, so the loss value only exists as a computation. Kitchen receives will produce these often (BRD SU-2). | `DocumentPosting.ReceiveAsync` ("no second document") | K10: the transfer report and the line card show shortfall qty × dispatch rate as «فاقد نقل». No engine change. |
| V6 | Medium | **`DocumentServices` assumes an HTTP caller** (`User.HasPermission(...)`, `EmployeeId`). The kitchen contract runs inside a kitchen handler. | `DocumentPosting.SubmitAsync` (OverReceive check) | K3: build `DocumentServices` from the kitchen caller; kitchen documents never need OverReceive. |
| V7 | Low | `IBatchDirectory`, the batch methods of `IKitchenCostingReaders`, and `BuildingBlocks/Allocation/BatchAllocator` (raw-material use) are dead once the kitchen stops calling them. | P6 dead-code table | K11: delete them (keep `BatchAllocator` only if the meal FEFO still uses it). |
| V8 | Low | `StockDocumentSubmitted` is published for every submit. The kitchen will post many small SI/SA documents (one per run). | `DocumentPosting.Submitted` | No change. Note it for consumers: filter by `DocType`. |
| V9 | Info | The seven INV3 follow-ups in PROGRESS `## INV3-P7` are the kitchen's to close. | PROGRESS | Mapped in §C.7. Every `INV3-KITCHEN-DEFERRED` marker must be gone or explained at KZ. |

### A.2 What you do now, by hand (before Claude Code)

```powershell
cd D:\Freelance\Association\repos\accosiation_api
git branch kitchen-v2              # keeps everything you have now (inv-v3 merged + your "local" commit)
git checkout master
git reset --hard origin/master     # master back to what production runs
git checkout kitchen-v2
git push -u origin kitchen-v2      # safe: production deploys only from master
```

`kitchen-v2` = `inv-v3` + your local docs commit. That is the base for this plan. **`master` is touched again only at release (§D).**

---

## Part B. Decisions this plan builds on

| # | Decision | Source |
|---|---|---|
| K1 | Raw materials live **only** in the Inventory V3 ledger. The kitchen store is a V3 warehouse (`KitchenId` set, `RequireReceiving = true`, one per kitchen). `kit.KitchenStock` goes. | BRD §20, review F1 |
| K2 | Cooked meals stay in Kitchen (meal batches + meal ledger). | BRD §20 |
| K3 | Expired meal batches are never distributed; the expiry job wastes them. | BRD §20 |
| K4 | A kitchen purchase is a Draft PO; sending it is the approval. | BRD §20 |
| K5 | One kitchen per season (already true: `Season.KitchenId`). | code |
| K6 | Distribution modes: Beneficiaries, **Destination** (new master), Bulk. | BRD §20 |
| D2 | The sponsor is on the request and its lines, never on the meal. | BRD v1.2 |
| D5/D7 | Plans end at the end date: Completed or Closed; late production can turn Closed into Completed until the season closes. | BRD v1.3 |
| D6 | A return that references a line is subtracted from that line. | BRD v1.2 |
| **D8** | **Everything can be deleted**: preview, reason, cascade, DeletionLog. Inventory documents are **cancelled**, never physically deleted. | BRD v1.4 §19 |
| DATA | Kitchen transactional data is removed (its product and batch ids dangle after `INV3_P1_Reset`, INV3 follow-up 7). Kitchens, staff, seasons, season sponsors and meal headers are kept. | §C.5 |
| REL | `inv-v3` + `kitchen-v2` + both web plans ship **together**, in one release (INV3 gates C3, C7). | INV3 |

These are settled. The session doesn't revisit them.

---

## Part C. Kitchen V2

### C.1 Architecture exceptions (written into `CLAUDE.md` in K1)

**ADR-KV2-1: one synchronous Inventory contract for kitchen stock.**
- **Why:** a production run must deduct ingredients and create the meal batch **in one transaction** (BRD PR-3). An outbox event is post-commit, so it can't do that. The rule "cross-module writes are events only" gets one narrow, written exception.
- **Shape:**
  - one interface, `Inventory.Contracts.Kitchen.IKitchenStockPosting`, implemented in `Inventory.Infrastructure`;
  - it builds its `InventoryDbContext` on the kitchen context's **same open `DbConnection`**, then calls `Database.UseTransaction(kitchenTx)`: one commit, one rollback;
  - it calls **only** `DocumentPosting.SubmitAsync / ReceiveAsync / CancelAsync` and `StockPoster.ReadAsync`, so validation, `MovingAverage`, the ledger trigger and the outbox are all Inventory's own;
  - Kitchen never touches `inv` tables.
- **How to share the transaction (decided, no stop):**
  1. **First choice:** build the `InventoryDbContext` with `UseNpgsql(kitchenDb.Database.GetDbConnection())`, then call `inventoryDb.Database.UseTransaction(kitchenDb.Database.CurrentTransaction!.GetDbTransaction())`.
  2. **If that fails** (interceptors or the outbox are bound to the module's own connection): register one scoped `NpgsqlConnection` per request, used by both module contexts through their `AddDbContext` options (the change stays inside the two module registrations).
  3. Never use `TransactionScope` or two-phase commit.
  K0 proves whichever choice works and records it.

| Method | V3 effect | Used by |
|---|---|---|
| `CreateTransferRequest(from, store, lines, ref)` | ST **Draft** with the kitchen ref. A storekeeper dispatches it in Inventory (`/stock-transfers/{id}/dispatch`). | material request (SU-2) |
| `ReceiveTransfer(docId, received[], shortfallReason, ref)` | `ReceiveAsync` into the kitchen store | kitchen receive |
| `PostConsumption(store, lines, ref)` → per-line `ValuationRate` | SI Submitted, `IssueTo = Kitchen`, Reason «استهلاك إنتاج» | run confirm |
| `PostWaste(store, lines, reason, ref)` | SA Submitted (counted = system − qty), reason given | run waste, write-off, close-out |
| `PostReturn(store, to, lines, ref)` | ST dispatched (InTransit); the main warehouse receives it in Inventory | KM-2 |
| `PreviewCancel(docIds)` → blockers | dry run of `ReverseAsync` availability | delete preview |
| `Cancel(docId, reason)` | `CancelAsync` (reversal at the original rates; a Draft ST is soft-deleted instead) | delete, cancel |
| `GetStoreBalances(store, itemIds)`, `GetRates(itemIds)` | reads | availability, estimates, max producible |

`KitchenRef(KitchenId, SeasonId, RequestId?, LineId?, RunId?, ExternalRefType, ExternalRefNumber)` → `StockDocument.SetKitchenRef(...)` (V2) + a **new nullable, indexed `KitchenLineId`** column (Inventory migration in K3).

**ADR-KV2-2: BR-007 exception for Kitchen (D8).**
- Kitchen rows are hard-deleted by **one** engine, `KitchenDeleteEngine`.
- The `kit` insert-only tables keep their trigger. The engine deletes through one `SECURITY DEFINER` function, `kit.purge_rows(table, ids[])`, that the trigger allows.
- `inv` ledger rows are never deleted. The engine calls `IKitchenStockPosting.Cancel` instead.
- Every delete writes `kit.DeletionLog` with a JSON snapshot of every deleted row.

**ADR-KV2-3: the kitchen data reset.** See §C.5.

### C.2 Target model (`kit`)

**Kept (changed where noted):**

| Table | Change |
|---|---|
| `Kitchens`, `KitchenStaff` | + `StoreWarehouseId` (bare Guid, the one V3 kitchen store) |
| `Seasons` | + status `Cancelled`, + `CarryOverToSeasonId` (R2), + `Description` |
| `SeasonSponsors`, `SeasonReportSnapshots` | + `IsStale` on snapshots (a D8 delete in a closed season) |
| `Meals` | − `SponsorSupplierId` (D2); + `CategoryId`, `UnitLabel`, `Description` |
| `MealBatches` | + `Number` (`KMB_`), `ProductionRunId`, `ProductionLineId`, `RequestId`; one batch per run |
| `MealTransactions`, `MealWaste` | + `ProductionLineId` |
| `MealDistributions` (+Lines, Allocations) | + mode `Destination (3)`, `DestinationId`, `DestinationNameCopy`; status Draft → Approved → Dispatched → Delivered / Cancelled; receiver name; proof attachment |
| `ProductionExtras` (+History) | `ProductionOrderId` → `ProductionLineId` |

**New:**

| Table | Key columns |
|---|---|
| `MealCategories` | Name, IsActive |
| `RecipeVersions` | MealId, Version, Mode (PerMeal / PerBatch), YieldServings, IsFrozen |
| `RecipeVersionIngredients` | VersionId, ItemId (a V3 item or a template), QtyPerServing or QtyPerBatch |
| `SeasonMealPlans` (+History) | SeasonId, MealId, Target?, IsAuto; unique (Season, Meal) |
| `OperationalPlans` (+History) | `KOP_`, MealPlanId, Name, PlannedQty, From, To, Status (Draft, Approved, InProgress, Completed, Closed, Cancelled), EndedOn, MissedQty, MissedReason, MissedReasonText |
| `ProductionRequests` | `KPQ_`, KitchenId, SeasonId (both non-null), SponsorSupplierId?, RequestedOn, PeriodFrom/To, ResponsibleEmployeeId, Notes |
| `ProductionLines` (+StatusHistory) | `KPO_`, RequestId, MealId, MealPlanId, OperationalPlanId?, SponsorSupplierId?, RecipeVersionId, PlannedServings (locked after the first run), PlannedDate, Status, ClosedReason, frozen EstCost / EstPerServing / EstReadyDate, ApprovedAt |
| `ProductionLineIngredients` | LineId, ItemId, PlannedPerServing, PlannedTotal, IsExtra, ExtraId, ChargeToOverhead |
| `ProductionRuns` (+Lines) | `KRN_`, LineId, RunDate, Start, End, Servings, Cost, WasteCost, EmployeeId, Status, SiDocumentId, SaDocumentId, BatchId · lines: ItemId, Planned, Consumed, Wasted, Rate, VarianceReason |
| `LineMaterialMovements` | LineId, ItemId, Kind (Received, FromShared, Returned, Consumed, Wasted, Released), Qty, Value, InvDocumentId, InvDocumentNumber, At: the §12.3 balance |
| `LineSnapshots` | LineId, Json, FrozenAt |
| `MaterialRequests` (+Lines), reshaped | `KMR_`, LineId?, TransferDocumentId, PurchaseOrderId, Status |
| `MaterialWriteOffs` (+Lines), reshaped | + LineId?, SaDocumentId |
| `KitchenReturns` (+Lines) | `KRT_`, LineId? (KM-2a) or null (KM-2b), TransferDocumentId |
| `DistributionDestinations` | Type, Name, Address, Contact, IsActive |
| `DeletionLog` | Entity, EntityId, Number, Reason, SnapshotJson, CancelledInvDocs, UserId, AtUtc |

**Dropped:** `KitchenStock`, `KitchenStockTransactions`, `KitchenDeliveries` (+Lines), `ProductionPlans` (+Lines), `ProductionOrders` (+Lines, Consumption, Requests, PurchaseShares, StatusHistory), `RecipeIngredients`, `KitchenMaterialReturns` (+Lines).

**Event types are never deleted (F14):**
- `MaterialsIssuedToKitchen` and `MaterialsReturnedFromKitchen` stay as `[Obsolete]` types, and their handlers are removed.
- K2 marks any pending outbox rows of those types as processed.
- `KitchenPurchaseRequested` gains a nullable `ProductionLineId`.

### C.3 Rules the code must implement

| Area | Rule (BRD) |
|---|---|
| Line materials | balance = Received + FromShared − Returned − Consumed − Wasted − Released (§12.3). Shared = store balance − Σ open lines' retained (SU-6). A run takes the line's attributed stock first, then shared stock, writing `FromShared`. |
| Supply plan | SU-1: free shared stock (minus other open lines' remaining claims) → main warehouse (minus Draft transfer requests) → purchase. No zero lines. |
| Max producible | min over ingredients of floor(available ÷ per serving), where available = retained + shared (PR-2). |
| Run confirm | One transaction: kitchen lock → validate → `PostConsumption` + `PostWaste` → movements → batch (expiry = end time + shelf life) → cost (consumed × V3 rate) → line status → plan late-check (D7) → auto-close if produced ≥ planned and nothing is retained. |
| Line status | Draft, AwaitingMaterials, AwaitingPurchase, Ready, PartiallyProduced, ToClose, Produced, ClosedShort, Cancelled (stored, with history). |
| Close-out (KM-5) | Each retained item → Retain (`Released`, becomes shared), Return (`PostReturn`) or Waste (`PostWaste`). |
| Plan end job (D7) | Daily at 00:30 Africa/Cairo, idempotent. Approved or InProgress with `To < today` → Completed, or Closed with missed and the default reason «انتهت المدة دون تحقيق المخطط». Season close runs the same evaluation, and the result is final. |
| Late production | After every run confirm or run delete, re-evaluate the line's plan while the season is open. |
| Estimates | Frozen at line approval from V3 rates (R5). |
| Season | `SeasonId` is required on requests: chosen by the user, defaulting to the kitchen's Active season. Non-null on the new tables. |
| Transit loss | Shortfall qty × dispatch rate, shown on the line card and in the transfer report (V5). |

### C.4 The delete engine (D8)

- **Routes:** `GET …/{id}/delete-preview` and `DELETE …/{id}` with body `{ reason, cascade }`, on every resource in BRD §19.2. Plus `GET /api/kitchen/deletion-log`.
- **Planners:**
  - `IDeletePlanner<T>` per entity returns a `DeletePlan`: kitchen rows (leaves first), V3 documents to cancel, recalculations and blockers.
  - Planners compose: a line asks its runs, a run asks its batch, a batch asks its distributions.
- **`KitchenDeleteEngine.ExecuteAsync`:**
  1. Take the kitchen lock.
  2. Re-plan. If the plan changed since the preview: 409 `Delete.PlanChanged`, with the new preview.
  3. `PreviewCancel` → blockers.
  4. Snapshot every row to JSON.
  5. Cancel the V3 documents.
  6. `kit.purge_rows` the kitchen rows.
  7. Recalculate: line balances, plan figures, D7, readiness, season snapshot `IsStale`.
  8. Write `DeletionLog`.
  9. One commit.
- **Cascade off:** with `cascade = false` and a plan larger than the root → 409 `Delete.CascadeRequired`, with the preview.
- **Blockers (only two):**
  - `Delete.StockUsedElsewhere`: a reversal would go negative; the error names the other line.
  - A closed season without `Kitchen.Delete.ClosedSeason`.
- **Finance is a warning, not a blocker.** Cancelling a purchase receipt already publishes `VendorReceiptCancelled`, and Finance handles it safely: a Draft or PendingApproval expense is cancelled; an Approved one becomes `NeedsReview` and never reverses money (CLAUDE.md F6). The preview says so ("المصروف المرتبط سيُحوَّل للمراجعة"). No new Finance contract.
- **New permissions** (existing strings are never renamed):
  - group deletes: `Kitchen.{Requests, Production, Plans, Meals, MaterialRequests, MaterialWriteOffs, MaterialReturns, MealDistributions, MealWaste, Extras, Masters}.Delete`;
  - `Kitchen.Delete.WithEffects` (dangerous);
  - Admin only: `Kitchen.Delete.ClosedSeason`, `Kitchen.Delete.Season`, `Kitchen.Delete.Kitchen`.
  - Grants via `KitchenRoleSeeder.GrantOnceAsync`: KitchenManager gets the group deletes + WithEffects; Admin gets all.

### C.5 Data reset (ADR-KV2-3)

1. **K0:**
   - count every `kit` table on dev into `docs/kv2-baseline/counts.txt`;
   - `pg_dump -n kit` into `docs/kv2-baseline/` (git-ignored);
   - production is not reachable from the session: the reset is guarded by `AMS_ALLOW_DATA_RESET=1`, and the release runbook makes the owner count production `kit` rows first (Part E).
2. **K2 migration `KV2Reset`** (one transaction):
   - delete all transactional `kit` rows;
   - keep `Kitchens`, `KitchenStaff`, `Seasons`, `SeasonSponsors` and `Meals`;
   - recipes: map an old ingredient to the V3 item with the same **code** only if `docs/inv3-baseline/` holds the old product list with codes; otherwise create no version, and list the meals in `docs/kv2-baseline/meals-without-recipe.md`;
   - mark pending outbox rows of the obsolete event types as processed;
   - the new number prefixes start at 1.
3. Forward-only (like INV3). The K0 dump is the rollback.

### C.6 Routes

| Area | Routes |
|---|---|
| Masters | `/api/kitchen/meal-categories`, `/meals` (+ `/{id}/recipe-versions`, `/recipe-versions/{id}/freeze`), `/destinations` |
| Planning | `/api/kitchen/seasons/{id}/planning`, `/meal-plans/{id}`, `/operational-plans` (CRUD, approve, cancel, `missed-reason`, `history`), `/schedule` |
| Requests and lines | `/api/kitchen/production-requests` (CRUD, approve, `request-materials`), `/production-lines/{id}` (+ `card`, `supply-plan`, `request-materials`, `return`, `close-out`, `close-short`, `sponsor`) |
| Runs | `/api/kitchen/production-runs` (preview, confirm, list) |
| Materials | `/api/kitchen/material-requests`, `/transfers/{docId}/receive`, `/returns`, `/write-offs`, `/store` (balance per item: attributed / shared / in transit) |
| Meals out | `/api/kitchen/meal-batches`, `/meal-distributions` (+ approve, dispatch, deliver, cancel), `/meal-waste` |
| Delete | `GET …/{id}/delete-preview`, `DELETE …/{id}`, `/api/kitchen/deletion-log` |
| Reports | RP-1…RP-16 under `/api/kitchen/reports/…`; the line card is `/production-lines/{id}/card` |

Removed kitchen routes answer **410 Gone** with `{ "replacedBy": … }` until the kitchen web plan lands.

### C.7 INV3 follow-ups → where they close

| INV3-P7 follow-up | Closed in |
|---|---|
| 1. Issue to a kitchen | K3 (`PostConsumption`, `IssueTo.Kitchen` through the contract only) |
| 2. Kitchen material returns | K7 (`PostReturn` = ST back to main) |
| 3. Kitchen-raised POs | K6 (new handler in Inventory, `ExternalRef*` = line) |
| 4. Batch-based costing | K7 (V3 `ValuationRate`); K11 deletes `IBatchDirectory` |
| 5. Kitchen-store routes | K6/K7 (`/api/kitchen/store`, transfers); no Inventory route gets `Kitchen.Store.*` back |
| 6. Season inventory | K3 (every kitchen document stamped with `SeasonId`) |
| 7. Dangling ids | K2 (reset) |

---

## Part D. Phases

Each phase ends with:
- the gates: build `-warnaserror` green, `format-check`, `check-resx`, `check-domain-throws`, `check-ledgers`, `check-readiness-lock`;
- the phase's kproof runner (`scripts/kproof/kv2/run.mjs <phase>`);
- the INV3 runner still green (`node scripts/kproof/inv3/run.mjs`);
- a PROGRESS entry with quoted output, and a commit.

**No tests** (CLAUDE.md).

| Phase | Work | Done when |
|---|---|---|
| **K0 Gate** | `docs/KV2-RUN-STATE.md` created (§G.2). Environment up (`scripts/cloud-setup.sh` in the cloud, or the local docker DB); fix any setup failure and record it. If the branch isn't `kitchen-v2` based on `origin/inv-v3`, create it from `origin/inv-v3` and continue. **Release guard (V1):** `deploy/migrate/run.sh` refuses to apply `INV3_P1_Reset` / `KV2Reset` unless `AMS_ALLOW_DATA_RESET=1` is set. `docs/KV2-TOUCHPOINTS.md` (every kitchen ↔ inventory / finance / beneficiaries touchpoint, file:line). Baseline counts + `kit` dump. **Prove ADR-KV2-1** with a throw-away route: one kitchen transaction writes a `kit` row and submits a V3 SI, then fails → both rolled back; then succeeds → both present, one ledger row. Remove the route. **Retire the old kitchen proof runners** (the K/KW/KS/SE/FIX/KX runners that call removed routes): list them in `scripts/kproof/proofs/run.mjs` as retired, with the reason, so the regression stays meaningful. | Proof, guard output and retired-runner list quoted |
| **K1 Rules** | CLAUDE.md `## KV2`: ADR-KV2-1/2/3, V4 (season handlers kept), the AMS0002 additions, the error code list, the §C.4 permissions and grants. | Docs committed |
| **K2 Schema + reset** | Migrations `KV2Schema` and `KV2Reset` (§C.2, §C.5), `kit.purge_rows` + the trigger exception, domain classes for every new table (Result-returning, no throws). **The build must stay green, so in the same phase:** <br>• delete the old features that use the dropped tables (old produce, plans, plan release, readiness, top-up, deliveries, kitchen stock, old returns and write-offs, old reports, the `MaterialsIssuedToKitchen` handler), keeping them reachable through `git show` for reference; <br>• map every removed route to **410 Gone** (`KitchenGoneEndpoints`, with `replacedBy`); <br>• keep the **Extras** feature files but exclude them from compilation (`<Compile Remove="Features/Extras/**;Extras/**" />` + their endpoints → 410); K6 brings them back, re-pointed to lines; <br>• update `check-readiness-lock.mjs` (new lock sites), `check-ledgers.sh` (`// check-ledgers: dropped kit."KitchenStockTransactions"`), the AMS0002 watched set (ProductionOrder → ProductionLine, + ProductionRun), and the permission-count files (`lib.mjs`, `cloud-verify.sh`, `cloud-fresh-check.sh`, `deploy/migrate/expect.env`). | Applied on a scratch copy of dev and on a fresh DB (`fresh-acceptance.sh` extended); counts match §C.5 |
| **K3 Inventory contract** | `IKitchenStockPosting` + implementation (V2, V6); `StockDocument.SetKitchenRef` + `KitchenLineId` (Inventory migration `INV3_K1_KitchenRef`); `IssueTo.Kitchen` only through the contract; the kitchen-store warehouse link (one per kitchen, `RequireReceiving = true`); season stamping on every kitchen document. | `kv2 k3`: ST draft → dispatch (Inventory route) → receive (contract, short 5 with a reason) → SI → SA → cancel each → balances and values back to the start; `/stock-issues` route with `IssueTo = Kitchen` → still 400 |
| **K4 Masters** | Categories, meals (− sponsor), recipe versions (per meal / per batch, freeze), destinations, kitchen ↔ store link, season changes. | `kv2 k4` |
| **K5 Planning** | Meal plans (auto-create), operational plans, the §8 figures (one calculator class used by every read), `PlanEndJob` (D7), the late-production hook, planning overview + schedule. | `kv2 k5`: BRD §8.4 steps 1–6 exactly; the day after the end date → Closed with missed; a late run → Completed. **Dates:** the fixture uses dates relative to today (e.g. plan A = today−20 … today−11); the job is driven by `POST /api/kitchen/dev/jobs/plan-end?asOf=<date>`, an Admin route mapped **only in Development** (removed from Production by the environment check, proved with a 404 under `ASPNETCORE_ENVIRONMENT=Production`). |
| **K6 Requests, lines, supply** | Requests and lines (season required, sponsor default, plan suggestion by date), approve (freeze estimates, plan → InProgress), supply plan, material request → `CreateTransferRequest`, purchase → `KitchenPurchaseRequested` + **the new Inventory handler (V3)**, `PurchaseOrderReceived` → `LineMaterialMovements`, receive transfer → movements, readiness; extras re-pointed to lines. | `kv2 k6`: the prototype's KPQ-0002 story (transfer 300 kg chicken, receive 295 with a reason, PO 75 kg created and received). The PO appears through the outbox: the runner polls up to 30 s. Also: a purchase receipt into the kitchen store gives a Finance draft in the kitchen fund (existing F6 behaviour, re-checked). |
| **K7 Runs and materials** | Run preview and confirm (§C.3), variance reasons, line and general returns, write-offs with a line ref, close-out, close-short, line card + `LineSnapshots`, transit loss on the card (V5). | `kv2 k7`: runs 600 + 250 → 36.35 per serving; return 10 kg → net issued −10, cost per serving unchanged (R6) |
| **K8 Meals out** | One batch per run, numbering, the FEFO allocator kept, Destination mode, the distribution lifecycle + cancel-after-dispatch (R10), meal waste, the expiry job re-pointed (driven in proofs by `POST /api/kitchen/dev/jobs/meal-expiry?asOf=`, Development only). | `kv2 k8`: FEFO across two batches; expired batch refused for distribution and wasted by the job; cancel after dispatch returns servings |
| **K9 Delete engine** | §C.4 for every entity in BRD §19.2, permissions + grants, the 410 map. | `kv2 k9`: delete a run (stock back, plan Completed → Closed); delete a received transfer whose stock another line used → `Delete.StockUsedElsewhere`; a request with cascade (the log snapshot holds every row); a distribution (servings back) |
| **K10 Reports** | RP-1…RP-16, R1 → line card, R2 with targets and missed, the season close check (open lines, Draft transfers, retained stock, carry-over; runs D7 as final), dashboard, transit loss in the transfer report (V5). | `kv2 k10`: report totals equal the K5–K8 fixture |
| **K11 Cleanup** | Delete `IBatchDirectory`, the batch members of `IKitchenCostingReaders`, `KitchenDeliveries` code, the old produce / plan / readiness services, and the dead `INV3-KITCHEN-DEFERRED` code (V7, V9). Dead-code grep: `Batch\|Expiry\|KitchenStock\|ProductionOrder\|ProductionPlan\|INV3-KITCHEN-DEFERRED` in `src/Modules/{Kitchen,Inventory}` → only recorded exceptions. | grep table in PROGRESS |
| **KZ Final** | Full regression (`node scripts/kproof/proofs/run.mjs` + inv3 + kv2); fresh-database acceptance; probe migrations empty; a fresh-lens review (migrations, ledger, delete engine, scope / AMS0002, permissions, the shared transaction); fixes; `docs/KV2-RUN-REPORT.md`, `docs/KV2-RELEASE-RUNBOOK.md` (with INV3: one release, `pg_dump` first, `AMS_ALLOW_DATA_RESET=1` set by hand), `deploy/KV2-MIGRATION.md`. | Report written. **No PR to master.** |

### Release (later, by the owner)

1. `inv-v3`, `kitchen-v2` and the web branches are all ready.
2. `pg_dump` of production.
3. Merge to `master` together.
4. Set `AMS_ALLOW_DATA_RESET=1` for that one deploy.
5. Deploy.
6. Unset it.

---

## Part E. No stops: the default for every hard case

The session never waits for the owner. Each case that used to be a "stop and ask" has a default; Claude Code takes it, records it in `docs/KV2-RUN-STATE.md` → *Decisions*, and continues.

| Case | Default action |
|---|---|
| The branch isn't based on `inv-v3` | Create `kitchen-v2` from `origin/inv-v3` (cherry-pick the docs commit if it exists) and continue. |
| `origin/master` already contains `inv-v3` | Continue. This plan never touches `master`; write a **red warning** at the top of the run report. |
| The shared transaction fails | Use fallback 2 of ADR-KV2-1 (one scoped connection). If both fail, put the kitchen's writes for a run in the **Inventory** transaction instead: the contract method receives the kitchen changes as a delegate and runs them on the same connection. Record which one was used. |
| Production may hold kitchen data | It can't be checked from the session. The reset is guarded by `AMS_ALLOW_DATA_RESET=1`, and the runbook makes the owner count `kit` rows before the release. |
| A change would rename a permission or event | Never rename. Add a new constant or a nullable property, and mark the old one `[Obsolete]`. |
| A Finance link on a deleted receipt | A warning in the preview (§C.4); Finance's existing handler takes care of it. |
| The BRD and the code disagree | **BRD v1.4 wins**, then this plan, then the prototype. Record the quote of both. |
| The BRD is silent | Do what the prototype does. If it's silent too, take the simplest rule that keeps stock and money correct. |
| An environment or tool failure (docker, dotnet-ef, port, password policy) | Fix it the way PROGRESS already shows (INV2-S0, INV3-P7). Record it, then continue. |
| A proof still fails after the fix | Find the cause and fix the code. **Never** weaken a proof, skip a stock / ledger / money check, or mark a failure as passed. A proof that fails because of a shared fixture (as in INV3 P5.4) is rewritten to measure from its own starting point. |
| The context is getting full | Follow §G.2: write the run state, commit, and continue from the run state after compaction. |

---

## Part F. Not in this plan

The kitchen web screens (next plan), labour and utility costs in RP-5 (optional fields only), the season carry-over UI, and multi-kitchen seasons.

---

## Part G. Single-session execution

### G.1 Review of this plan (what rev 2 changed so it can run end to end)

| # | Problem in rev 1 | Fix |
|---|---|---|
| S1 | Six "stop and ask" conditions | All replaced by defaults (Part E). |
| S2 | K2 dropped tables that the old kitchen code still used: the build would stay red until K11 | K2 deletes the old features with their tables, puts the routes on 410 at once, and parks Extras with `<Compile Remove>` until K6. |
| S3 | The old kitchen proof runners would fail the "full regression" gate every phase | Retired in K0, with the list in `run.mjs`. |
| S4 | The D7 and expiry proofs need a different "today" | Fixture dates relative to today, plus Development-only job routes with `asOf`. |
| S5 | The Finance blocker needed a contract that doesn't exist | Removed: Finance already handles a cancelled receipt safely. A warning remains. |
| S6 | The shared transaction had no fallback | Two fallbacks, decided in advance. |
| S7 | Async PO creation made the K6 proof flaky | The runner polls the outbox result for up to 30 s. |
| S8 | Gate scripts and count files would break silently | Updated in K2 (readiness lock, ledgers, AMS0002 set, permission counts). |
| S9 | A long session loses context | A run-state file, plus a rule for what to do after compaction (G.2). |

### G.2 Run state and context

- **`docs/KV2-RUN-STATE.md`**, created in K0 and updated at the end of every phase:
  - current phase and step;
  - the last commit;
  - decisions (D-n);
  - deviations;
  - open items;
  - the exact next action.
- **After a context compaction or a restart:** read `KV2-RUN-STATE.md`, `git log -5` and `git status`, then the plan row of the current phase, and continue. Never redo a committed phase.
- **Keep context small:**
  - use the Explore subagent for wide searches;
  - read files in ranges;
  - keep PROGRESS entries to what changed, the decisions, and the quoted proof lines (no full logs).
- **Commit and push `kitchen-v2` after every phase**, so nothing is lost.

### G.3 Order is fixed

K0 → K1 → K2 → K3 → K4 → K5 → K6 → K7 → K8 → K9 → K10 → K11 → KZ. Each phase depends only on the phases before it:
- K3 needs K2's schema;
- K6 needs K3 (contract), K4 (recipes) and K5 (plans);
- K9 needs every entity it deletes;
- K10 reads them all.

The session ends only when KZ's run report is written and pushed.
