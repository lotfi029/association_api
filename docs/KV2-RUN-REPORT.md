# Kitchen V2 — run report

Branch `kitchen-v2` (never `master`, no PR). Plan `docs/KITCHEN-V2-IMPLEMENTATION-PLAN.md` rev 2 + owner revisions E1–E9; BRD
`docs/KITCHEN-BRD-FULL.md` v1.4. State and decisions: `docs/KV2-RUN-STATE.md`; per-phase proofs: `PROGRESS.md` `## KV2-K0` … `## KV2-KZ`.
Release: `docs/KV2-RELEASE-RUNBOOK.md`, `deploy/KV2-MIGRATION.md`.

## Phases

| Phase | Commit | What |
|---|---|---|
| K0 | `d8abb80` | release guard (V1), shared-transaction proof (ADR-KV2-1), touchpoints, retired runners |
| K1 | `fea6cdc` | CLAUDE.md `## KV2`: ADR-KV2-1/2/3, V4/V8, F14, scope, locks, permissions, error codes |
| K2 | `cfdd633` | `KV2Reset` + `KV2Schema`, old kitchen removed, 410 map, gates |
| K3 | `a2ac1a8` | `IKitchenStockPosting`, kitchen document reference + `KitchenLineId`, kitchen store rules |
| K4 | `7173863` | masters: meal categories, meals, recipe versions, destinations, store link, season cancel |
| K5 | `f0a896d` | planning: meal plans, operational plans, the §8 calculator, the D7 plan-end job |
| K6 | `018951c` | production requests and lines, supply plan, kitchen POs (V3), transfers, extras on lines |
| K7 | `28c593b` | production runs, line materials (returns, write-offs, close-out), close-short, the line card |
| K8 | `4ace9f0` | meal batches, distributions (3 modes, FEFO, cancel after dispatch), meal waste, expiry job |
| K9 | `b0bc169` | the delete engine (preview, cascade, V3 cancels, snapshot, recalculation, deletion log) + D8 permissions |
| K10 | `e15e540` | reports RP-3…RP-14, V5 transfers, dashboard; the season report frozen at close; close with carry-over |
| K11 | `c8a853e` | dead kitchen code removed |
| KZ | (this commit) | the two reviews' fixes, `kv2 kz`, fresh-database acceptance, this report, runbook, migration doc |

`origin/inv-v3` was already an ancestor of `kitchen-v2` at KZ (no merge needed); `origin/inv-v3` is **not** in `origin/master`.

## Decisions and deviations

D-1 … D-22 in `docs/KV2-RUN-STATE.md` (push target and fallback, environment notes, ADR-KV2-1 first choice works, the contract in
`Inventory.Application`, the kitchen caller's warehouse rights (V6), the 410 map, the dev production stand-in, the 10 % variance
threshold, the four delete deviations D-15…D-18, no CSV for the new reports, overhead extras as RP-5's "additional costs", the optional
delete token, and the review follow-ups left open).

## V1–V9 (INV3 review) and F1–F15 (kitchen review) — closure

| # | Closed by |
|---|---|
| V1 | `deploy/migrate/run.sh` refuses `INV3_P1_Reset` / `KV2Reset` without `AMS_ALLOW_DATA_RESET=1` (K0, proved refuse + allow); master untouched |
| V2 | `StockDocument.CreateForKitchen` + `KitchenLineId` (`INV3_K1_KitchenRef`); `IssueTo = Kitchen` contract-only (K3) |
| V3 | `KitchenPurchaseRequestedHandler` back in Inventory, Draft PO with the pre-assigned id; receipts reach the line (K6) |
| V4 | `KitchenSeasonClosed/ActivatedHandler` kept on purpose (store lifecycle), documented (K1); carry-over skips the event (K10) |
| V5 | transit loss = shortfall × dispatch rate on the line card (K7), the transfers report and the season report (K10) |
| V6 | `DocumentServices` built from the kitchen caller (`KitchenCallerWarehouses`, `KitchenCaller`) (K3); KZ: returns limited to active main warehouses |
| V7 | `IBatchDirectory`, batch / season readers, `BuildingBlocks.Allocation` deleted (K11) |
| V8 | `StockDocumentSubmitted` for every submit, documented for consumers (K1) |
| V9 | every `INV3-KITCHEN-DEFERRED` marker gone (K11) |
| F1 | raw materials only in the V3 ledger; the kitchen store is a V3 warehouse (K2/K3) |
| F2 | no raw-material batches or expiry; meal batches keep use-by (K2/K8) |
| F3 | production runs (`KRN_`), partial, reversible by delete (K7/K9) |
| F4 | seasonal meal plans + operational plans, D7 end rules (K5) |
| F5 | sponsor on the request / line, not the meal (K4/K6) |
| F6 | `KitchenId` + non-null `SeasonId` on every header, `SeasonGuard.ResolveAsync` (K2) |
| F7 | D8: delete for every kitchen record through one engine (K9) |
| F8 | ADR-KV2-1: one synchronous contract in the kitchen transaction (K3) |
| F9 | recipe versions, per meal / per batch, frozen once used (K4) |
| F10 | extras re-pointed to lines (K6) |
| F11 | close check, line card (R1), season report (R2) rebuilt on the new tables (K7/K10) |
| F12 | meal side kept + one batch per run, Destination mode, lifecycle (K8) |
| F13 | `KV2Reset` (K2) |
| F14 | old event types kept as types; only nullable properties added (K1/K6/K11) |
| F15 | readiness lock first on every materials / produced handler (`check-readiness-lock.mjs`: 18 handlers) |

## Regression

- **kv2** (dev database, after the KZ fixes): k3 8/8, k4 10/10, k5 10/10, k6 10/10, k7 9/9, k8 6/6, k9 7/7, k10 10/10, kz 5/5.
- **INV3** `node scripts/kproof/inv3/run.mjs`: masters 7/7, engine 9/9, docs 6/6, lending 14/14, reports 7/7, webaf 15/15.
- **Fresh database** (`scripts/inv3/fresh-acceptance.sh`, extended at KZ to run kv2 too): every context's idempotent script applied clean
  to an empty database; `kit` 37 tables, KV2 history `KV2Reset, KV2Schema, KV2K6Supply`; INV3 all green; kv2 k3–k10 all green; role claims
  Admin 213, KitchenManager 63, Cook 27, InventoryManager 68, Storekeeper 23, HR 27, FinanceManager 41, Accountant 25.
- **Pending model changes:** none in Kitchen, Inventory, Hr, Finance, Suppliers, Beneficiaries.
- **Full suite** `node scripts/kproof/proofs/run.mjs` against `docs/kv2-baseline/suite-k0.txt`, the same 412 proofs (the 13 retired
  kitchen runners — 68 proofs at K0 — are excluded on both sides): **K0 352/412, KZ 352/412**. Per runner unchanged except fin1 5 → 4
  (a dev-only role `SPM-DEV-SocialWorker`, created by the `spm` proof scripts, now holds two Finance claims; no KV2 code touches Finance
  permissions) and rd2 7 → 8. The 60 failures are pre-existing in kind (old inventory routes removed by INV3, INV2-era schema checks,
  data-dependent proofs; the per-runner counts match K0 apart from fin1 / rd2 above - the individual failing proof ids were not diffed).
- **Gates** (every phase and at KZ): build `-warnaserror` 0 errors; `format-check` 0; `check-resx` 0 missing; `check-domain-throws` ok;
  `check-ledgers` OK; `check-readiness-lock` 18 handlers; AMS0001 / AMS0002 green.

## Performance and security review (KZ)

Two independent reviews: one briefed on the plan and CLAUDE.md, one given only the code. Both found the same top issues. Fixed and
proved (`kv2 kz`):

1. **High — a master delete cascaded into kitchens the caller doesn't manage** (meal / recipe version have no kitchen, so the 404 check was
   skipped). Now every kitchen the plan touches must be writable (preview: visible) → 403 `Delete.OutsideScope`. KZ.1, KZ.5.
2. **High — the closed-season check was scoped**, so a closed season in another kitchen could hide. Now unscoped.
3. **Medium — 409 before 403 in the delete handler.** Permission refusals now come first.
4. **Medium — money returned without `Kitchen.Costing.View`** on the line card, runs, meal batches, store, movements, supply plan, line
   estimates and the deletion-log snapshot. One `CostVisibility` helper, on read. KZ.2, KZ.4.
5. **Medium — a kitchen return could target any warehouse** (another kitchen's store). Now an active main warehouse only. KZ.3.
6. **Medium — the deletion log showed master entries (rows of every kitchen) to every reader.** Org-wide readers only. KZ.4.
7. **Bug found by the KZ proof — every meal delete that reached a meal plan with lines was a 500** (`plan.Has` inside EF). Fixed.
8. **Performance:** typed meal-ledger reads (index-served), one query for a distribution's waste ledger rows, one query for all
   recalculated lines' runs, dispatch reloads only previously tracked batches, report money by lookup.

Checked fine by both: no SQL injection in the delete engine (table names from a fixed allow-list, ids as parameters); `kit.purge_rows`
is SECURITY DEFINER with a pinned `search_path` and an allow-list; Development-only routes absent in Production (`prod-probe.sh` 404);
every route carries a permission.

**Open (recorded, not fixed):** `GetDocumentsAsync` reads each document's ledger separately; a master delete and the plan-end job hold
every affected kitchen's readiness lock for one transaction; `kit.insert_only_guard` trusts `kit.purge`, settable by a table owner (the
production `ams_app` role has no UPDATE / DELETE there); the delete token is optional (D-21).

## Dead-code grep (K11)

| Word | Files in `src/Modules/{Kitchen,Inventory}` | Remaining |
|---|---|---|
| `INV3-KITCHEN-DEFERRED` | 0 | - |
| `ProductionOrder` | 0 | - |
| `ProductionPlan` | 0 | - |
| `Batch` | 4 | recipe "per batch", the delete planner's `MealBatch` key, the meal-batches delete route |
| `Expiry` | 1 | meal batch use-by comment |
| `KitchenStock` | 8 | `KitchenStock.*` error-code strings, the contract's namespace, comments |

## Kitchen routes answering 410 (`KitchenGoneEndpoints.Gone`) — input for the kitchen web plan

| Old route | Replaced by |
|---|---|
| `/api/meals` | /api/kitchen/meals |
| `/api/meals/{**rest}` | /api/kitchen/meals (recipes: /api/kitchen/meals/{id}/recipe-versions) |
| `/api/meal-batches` | /api/kitchen/meal-batches |
| `/api/meal-batches/{**rest}` | /api/kitchen/meal-batches |
| `/api/meal-distributions` | /api/kitchen/meal-distributions |
| `/api/meal-distributions/{**rest}` | /api/kitchen/meal-distributions |
| `/api/meal-waste` | /api/kitchen/meal-waste |
| `/api/meal-waste/{**rest}` | /api/kitchen/meal-waste |
| `/api/material-requests` | /api/kitchen/material-requests |
| `/api/material-requests/{**rest}` | /api/kitchen/material-requests |
| `/api/material-returns` | /api/kitchen/returns |
| `/api/material-returns/{**rest}` | /api/kitchen/returns |
| `/api/material-write-offs` | /api/kitchen/write-offs |
| `/api/material-write-offs/{**rest}` | /api/kitchen/write-offs |
| `/api/kitchen-deliveries` | /api/kitchen/transfers/{docId}/receive |
| `/api/kitchen-deliveries/{**rest}` | /api/kitchen/transfers/{docId}/receive |
| `/api/production-plans` | /api/kitchen/operational-plans |
| `/api/production-plans/{**rest}` | /api/kitchen/operational-plans (season view: /api/kitchen/seasons/{id}/planning) |
| `/api/production-orders` | /api/kitchen/production-lines |
| `/api/production-orders/{**rest}` | /api/kitchen/production-lines (runs: /api/kitchen/production-runs; card: /api/kitchen/production-lines/{id}/card) |
| `/api/kitchen-reports/{**rest}` | /api/kitchen/reports |
| `/api/kitchen-dashboard` | /api/kitchen/reports/dashboard |
| `/api/kitchen/stock` | /api/kitchen/store |
| `/api/kitchen/sponsors/{supplierId}/summary` | /api/kitchen/reports/sponsors/{supplierId} (KW2 AF-K1) |
| `/api/kitchen/meals/{id}/availability` | /api/kitchen/production-lines/{id}/supply-plan |
| `/api/kitchen/reports/meals-by-sponsor` | /api/kitchen/reports/sponsors/{supplierId} (KW2 AF-K1) |
| `/api/kitchen/reports/production/{orderId}` | /api/kitchen/production-lines/{id}/card |
| `/api/kitchen/reports/production/{orderId}/csv` | /api/kitchen/production-lines/{id}/card |
| `/api/kitchen/reports/production-plan/{planId}` | /api/kitchen/seasons/{id}/planning |
| `/api/kitchen/reports/season/{seasonId}/sponsor/{supplierId}` | /api/kitchen/reports/season/{seasonId} (sponsors are a section of the season report) |
| `/api/kitchen/lookups/production-meals` | /api/kitchen/production-lines |

## KV2-RV contract changes — input for the kitchen web plan

The second review (`bf8c620`, `df22458`) changed these kitchen shapes and rules; the kitchen web screens are written against them:

- **Money is null without `Kitchen.Costing.View`** on: transfer lines (`ReceivedTransferItem.rate`, `transitLossValue` - now nullable;
  `GET /api/kitchen/transfers`, the receive answer), return and write-off lines (`lines[].value`), the extra preview (`unitValue`,
  `value`, `estCost`, `estPerServing`, `newPerServing`) and extras (`estimatedValue`; an approver with `Kitchen.Extras.Approve` still
  sees it). Show «—», never 0.
- **`Request.PurchaseLive` (409):** a material request whose PO was sent can't be cancelled - offer «إلغاء» only while the transfer is
  a Draft and the PO absent / Draft / Cancelled.
- **Cancelling a line** also cancels its requests that can still be stopped; what arrives later for it goes to shared stock (the line
  card shows it received and released).
- **Runs:** `servings ≤ maxProducible` always, also when actual quantities are entered (`Run.ExceedsMaxProducible`); quantities take 3
  decimals.
- **Delivery:** each line once in `lines` (400 otherwise). Allocations come in FEFO order.
- **Errors with an Arabic sentence:** `Request.PurchaseLive`, `KitchenStock.StoreMismatch`, `KitchenStock.TransferSourceInvalid`.
- Inventory side (already on web `inv-v3`): `Item.UomOpenWork`, `Adjustment.TooManyItems`, `Doc.ReturnOriginalNotSubmitted`,
  `Doc.ReturnWarehouseMismatch`, `Receipt.LineNotOnOrder`, `PurchaseOrder.ClosedShortLocked`.

## Red warnings

- **Both API branches delete data.** `INV3_P1_Reset` (all `inv` rows) and `KV2Reset` (transactional `kit` rows). Production needs the
  `pg_dump` first and `AMS_ALLOW_DATA_RESET=1` for that one deploy only — `docs/KV2-RELEASE-RUNBOOK.md`.
- **Ship together:** `inv-v3`, `kitchen-v2` and both web branches merge to master in one release. Every old kitchen route answers 410, so
  the current web's kitchen screens stop working the moment this API ships alone.
- **Master untouched** in this run; nothing was pushed anywhere except `kitchen-v2`.
