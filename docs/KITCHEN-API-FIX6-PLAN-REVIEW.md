# Review: Claude Code's FIX-6 plan

**Verdict: approved, with 9 revisions (W1–W9).**

What the plan gets right:
- It covers N1, N2 and n1–n7, and the code facts it cites match the repo:
  - `RecipeRequirement.Batches` is `ceil(servings / yield)`;
  - `PermissionClaim.Type` is `"permissions"`;
  - `BatchMealCostCalculator.cs:126` is the planned divisor.
- **The N1 SQL rule is correct.** For the review's case (6 × 0.167 = 1.002 against a line of 1), it gives shares 0.165, 0.167 ×5 and 0, which add up to exactly 1.000. It is the same rule as the C# `Split`.
- **The branch change is right.** PR #8 is already merged and `kw-a` is deleted, so a new `kitchen-fix6` branch from master and a new draft PR is the correct move.

The revisions cover what the merge changes, the lock rule, and a few proof gaps.

---

## Revisions

| # | Where | Problem | Revision |
|---|---|---|---|
| **W1** | Branch / deploy | **Master now contains the broken `FIX2Costing` backfill.** Anyone who deploys master before FIX-6 merges hits N1 on real data. Editing a migration that is already on master is safe **only** if no database outside dev and the fresh DBs has run it. | (a) Put "Decisions taken: `FIX2Costing` edited in place; it has run only on `ams_modular` (dev) and `ams_modular_*_fresh`; dev's backfill passed its own check, so dev's data is valid" in PROGRESS and CLAUDE.md. (b) `docs/KITCHEN-DEPLOY.md` gets a first line: **"Deploy only from a commit that includes FIX-6 (`kitchen-fix6` merged). Master between `2a48074` and that merge must not be deployed."** (c) Say the same in the PR body. |
| **W2** | n2, the lock rule | The plan adds the lock only to `ReceiveKitchenDelivery` and `MaterialsIssuedToKitchenHandler`. But every path that writes rows and **then** refreshes readiness or runs `PlanCompletion` can reverse the lock order against Produce (which now takes the lock first). Example: `CancelProductionOrder` updates order X, then refreshes (lock), while Produce of order X holds the lock and updates X. | **One rule:** every handler that calls `RefreshForKitchenAsync`, `RefreshForRequestAsync` or `PlanCompletion.TryCloseAsync` takes `KitchenReadinessLock` **as its first write**. From grep at `e997789` that means `ReceiveKitchenDelivery`, `CloseProductionPlan`, `PlanReleaseService` (release and production requests), `CancelProductionOrder`, `ReRequestMaterials`, `PurchaseOrderCancelledHandler`, `PurchaseOrderReceivedHandler`, the `TopUpService` callers, `MaterialsIssuedToKitchenHandler`, and the three request handlers (Cancel, Reject, Close). Re-grep to confirm and list the result in CLAUDE.md. Paths that write stock but never refresh (returns, write-offs, waste) need nothing. **Add a check:** a grep in the suite or the gate list that fails if a caller of these three methods doesn't acquire the lock earlier in the same handler. It can be a simple script check. |
| **W3** | N2 and the other readers | The divisor change moves every **planned** figure: R1's cost section, the plan-report rows, live R2 for open orders, and the fix5/se3 asserts. The plan only says "re-check". | The suite must still pass with **updated expected values, each one hand-recomputed and written in PROGRESS**: fix5 proof 1 (120 servings with the proof's yield), fix5 proof 2, se3 plan rows, and fix2 proof 3. If fix5 proof 1's yield doesn't divide 120, redo its hand check (the old 5.80 changes). Line-quantity edits (`UpdateProductionOrderLineQuantity`) change `ActualQty` but not servings. That's acceptable; record it. |
| **W4** | N1 proof, the data | The synthetic insert must satisfy what the backfill actually joins on: PO lines, orders with `PurchaseOrderId`, and order lines with the product's `ActualQty` (the "need"). `session_replication_role = replica` needs a superuser (in the container, `postgres` is one). | Write the synthetic data as a committed, reusable script `scripts/kproof/sql/fix6_n1_case.sql` (plain INSERTs, fixed GUIDs, and a comment saying it's for scratch DBs only). Use it for both the old-SQL failure and the new-SQL pass. Quote the old RAISE, then the new rows and their sum. |
| **W5** | N1 proof, the gap | The scratch DB only proves the 7-order case. There are two more edges: the last order needs **everything** (the other orders need 0), and a PO line with **no orders**. | Add two cases to the same script: (b) the others need 0 and the last needs 1 → last share = 1, others 0; (c) a PO line whose PO has no orders → no rows, and the check skips it. All three pass with the new SQL. |
| **W6** | n1 proof | "Store 6.996, missing 0.004" needs a product that **allows fractions**, and a store receipt at 3 decimal places. The "confirm the 500 on unfixed code" step means stashing and rebuilding. | Use (or create) a KPROOF product with fractions allowed, unit كجم. The pre-fix 500 is optional; if it's skipped, write "pre-fix 500 not re-run (static proof in the review)". |
| **W7** | n6, log volume | The warning is logged on **every** readiness pass while the group stays uncovered, and passes run on many events. That's log spam, plus one extra query per uncovered future plan group. | Log it once per (order, lot) per **API process**: a small static `ConcurrentDictionary` with a 24-hour TTL. The query runs only when the group isn't covered and `planDate > today`, as planned. Record this. |
| **W8** | n6, where the logger comes from | `db.GetService<ILoggerFactory>()` returns the factory EF was configured with. In this app that's normally the host's, but that isn't guaranteed. | Keep the fallback. In the proof (7 or a dedicated one), show that the warning line really appears in the API log once, so we know the logger is wired and not silently `NullLogger`. |
| **W9** | Report and suite | The regression suite runs as `AMS_KPROOF_CONFIRM=ams_modular`, but the fresh-DB gate doesn't run the suite. | Also run `run.mjs` once against `ams_modular_fix6_fresh`, with kproof users seeded (runbook §4), and report both totals. This is the first time the suite runs on a database that has only the migrations and no dev history. If that's out of scope, record "fresh-DB suite deferred" as a known gap. |

**Everything else is as written**, including:
- the n3 4 dp rounding;
- the n4 validator (400, no resx);
- the n5 priced quantity;
- n7 (a)–(e), including the PROGRESS renames and corrections;
- the gates, with catalog 161, KitchenManager 45, kit 31, inv 28;
- the draft PR, not merged.

---

## Prompt to paste into the session that wrote the plan

```
Your FIX-6 plan is APPROVED with revisions W1–W9 from
D:\Freelance\Association\docs\KITCHEN-API-FIX6-PLAN-REVIEW.md (read it now; it wins over your plan
where they differ). Copy it into docs/ in the FIX-6 commit.

In short:
W1 Record that FIX2Costing was edited in place (it ran only on dev and the fresh DBs; dev's data is
   valid). KITCHEN-DEPLOY.md opens with "deploy only from a commit that includes FIX-6; master
   between 2a48074 and that merge must not be deployed". Same line in the PR body.
W2 One lock rule: every handler that calls RefreshForKitchenAsync, RefreshForRequestAsync or
   PlanCompletion.TryCloseAsync takes KitchenReadinessLock as its FIRST write. Re-grep the callers,
   list them in CLAUDE.md, and add a simple script check that fails when a caller doesn't acquire
   the lock earlier in the same handler.
W3 N2 moves every planned figure. Update the fix5 (1, 2), se3 plan-row and fix2 (3) asserts, each
   hand-recomputed in PROGRESS; redo fix5 proof 1's hand check if its yield doesn't divide 120.
W4 The synthetic N1 data is a committed script scripts/kproof/sql/fix6_n1_case.sql (fixed GUIDs,
   marked scratch-only), used for both the old-SQL RAISE and the new-SQL pass.
W5 Add cases (b) the last order needs everything and (c) a PO line with no orders; all pass.
W6 n1 uses a product with fractions allowed; the pre-fix 500 check is optional (record if skipped).
W7 n6 warning deduplicated per (order, lot) per process, 24 h TTL.
W8 Show the n6 warning actually appears in the API log (the logger isn't NullLogger).
W9 Also run run.mjs once against ams_modular_fix6_fresh with kproof users seeded; report both
   totals, or record "fresh-DB suite deferred".

Everything else is as in your plan. Mode LOCAL, branch kitchen-fix6, new draft PR. Don't ask
questions. Start now.
```
