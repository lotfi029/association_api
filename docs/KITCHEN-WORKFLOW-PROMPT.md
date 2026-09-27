# Prompts for Claude Code: kitchen workflow (KW)

The plan is **`docs/KITCHEN-WORKFLOW-PLAN.md`**, saved in both repos' `docs/` folders. The UI target is **`design/association-prototype.html` v3.2** (web repo): the `kpo` view, the `rel` drawer, the `kpo` drawer and the `kpl` outputs tab. If a prompt and the plan file disagree, the plan file wins.

Run them in order:
1. **Prompt A** in the API repo, after DS-A.
2. **Prompt B** in the web repo, after DS-W.
3. The owner merges the API, then pushes the web.

---

## Prompt A: API repo (`accosiation_api`), session KW-A

You are on `web-support-b1`, after the DS-A commit.

**Read before any code:**
- `docs/KITCHEN-WORKFLOW-PLAN.md` §1–2;
- `CLAUDE.md` (Kitchen sections, the KFIX-1 notes);
- `GenerateProductionOrders.cs`, `GenerateShortageRequest.cs`, `ApproveProductionPlan.cs`, `ProduceProductionOrder.cs`, `ReceiveKitchenDelivery.cs`, `RejectMaterialRequest.cs`, the close and submit material-request handlers, the Inventory → Kitchen inbox handler for issue confirmation, `ProductionOrder.cs` and `KitchenScopeGuard.cs`.

**Owner decisions** (don't re-ask):
- the kitchen still confirms receipt;
- the request asks for the **shortfall only**;
- produce is allowed **only after the request is fully received** (and kitchen stock covers the orders).

**Implement K1–K10 exactly:**
- the new order statuses and `MaterialRequestId`, plus the migration;
- `POST /api/production-plans/{id}/release`, in one transaction (approve a Draft, create orders, create and **submit** the shortfall request, set the statuses), reusing extracted `PlanOrderFactory` and `PlanShortageCalculator` so there's no duplicated logic;
- `ProductionReadinessService`, called from delivery receive (and re-run for all the kitchen's AwaitingMaterials orders on any receive), request close and reject, and the issue inbox handler;
- re-request;
- the produce gate (409 `Production.MaterialsNotReceived`) and auto-closing the plan;
- the DTO fields, status filter and resx.

**Constraints:**
- no new permissions, catalog 153, role counts unchanged;
- no AMS0002 pragma unless it's justified in CLAUDE.md;
- the existing `generate-request`/`generate-orders` endpoints keep working;
- manual orders are unchanged;
- KPROOF UTF-8 test data only; never delete.

**Proofs:** all 11 in plan §2.5, live (request, response and psql), as the named roles. That includes the cross-delivery case (a request fully received, but an ingredient still in another pending delivery, so the orders stay AwaitingMaterials until that one is received) and the plan auto-closing after the last produce. Add a `## KW-A` PROGRESS entry and a `### KW corrections` note in CLAUDE.md.

Commit `KW-A: plan release → materials → ready → produce workflow`. Don't push or merge. Report the proofs and anything that disagreed with the plan.

---

## Prompt B: web repo (`association_web`), session KW-W

You are on `master` after DS-W. The API is `web-support-b1` including KW-A, on `:5280`.

**Read before any code:**
- `docs/KITCHEN-WORKFLOW-PLAN.md` §1 and §3;
- the KW-A contracts and endpoints in `../accosiation_api` (from source, never guessed);
- prototype v3.2 (`kpo`, `rel`, the `kpo` drawer, the `kpl` outputs tab): open it and run the flow;
- `features/kitchen/production/**`, `features/kitchen/plans/**`, `data/kitchen/production-*.ts`, `ui/status-flow`.

**Implement W1–W7:**
- the new statuses in `docStatusPill`;
- `release` and `reRequest` clients;
- the production orders page with "من خطة إنتاج", metrics, and the plan/request columns;
- the release drawer with the shortfall preview;
- the order drawer flow, notes, re-request, and "إنتاج" enabled only for Draft or Ready;
- the plan outputs tab button replaced;
- the `readyPo` badge and invalidations;
- refresh after receive.

**Rules:**
- the M9 rules still apply: operable kitchen scope, `canOperateKitchen` on write buttons, names from `ReferenceStore`, `todayCairo()`, whole servings, and `?open=` drawers;
- prove everything **live as KitchenManager, Storekeeper and Cook** through the real `/login`, with zero 403s and zero GUIDs;
- credentials never saved to a file;
- KPROOF UTF-8 data only; never delete.

**Proofs:** the plan §3 list, including release → issue → receive → Ready → produce → the batch in "الوجبات الجاهزة" → the plan closed, plus reject → re-request. **Gate:**
- `ng lint` and `ng build --configuration production` clean;
- responsive sweep of the touched pages;
- `/employees`, `/leaves` and `/roles` still work.

Add a `## KW-W` PROGRESS entry and commit `KW-W: plan release workflow (production orders)`. Don't push. Report what changed, the proofs and anything blocked.
