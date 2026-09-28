# Review: FIX-4 + FIX-5 output + implementation (`kw-a` @ `e997789`)

**Verdict: well delivered, but not merge-ready yet.** Before PR #8 is merged, run one small session: **FIX-6**, one commit, local or cloud.

**What was delivered well:**
- Both commits are done and pushed, plus the `e997789` docs line.
- Every review item and every V1–V12 revision is implemented.
- The removal is clean: no reference to prices, quotes, extras or the dashboard is left in the code.
- The suite passes (83 → 78, and the drop is explained). Counts: catalog 161, KitchenManager 45, kit 31.

**Why FIX-6 is still needed:** two MAJOR problems.
- One would **stop the deploy on real data**.
- One makes the **planned cost per meal wrong**. It comes from my own plan text.

**How I checked:** a static review of `e2b5fe9`, `aa48b14` and `e997789` (102 files) against:
- `KITCHEN-API-FIX-REVIEW.md` (M1–M3, m1–m10);
- `KITCHEN-MEAL-COST-PLAN.md`;
- `KITCHEN-API-FIX4-FIX5-PLAN-REVIEW.md` (V1–V12).

I checked both MAJOR problems in the code myself. I couldn't build it or reach a database.

---

## 1. The report against the plan

| Check | Result |
|---|---|
| Commits pushed, PR #8 still a draft, mode LOCAL | ✅ `e2b5fe9`, `aa48b14`, `e997789` |
| FIX-4: M1–M3, m1–m4, m7–m10; m5/m6 superseded | ✅, except M3's migration SQL (**N1**) |
| FIX-5: plan §1–§7 | ✅ |
| FIX-5: V1–V12 | ✅ all present: extras reads removed, V2 equality asserted, `TryAddScoped`, cleanup across 3 tables, redaction including the author name, CSV exports, proof 1b |
| Removal completeness (grep) | ✅ only history comments and the cleanup's name list are left |
| Resx | ✅ FIX-4 codes added; 16 removed and 3 added in FIX-5, ar and en |
| Counts | ✅ catalog 161, Admin 161, KitchenManager 45, InventoryManager 78, Cook 25, kit 31, inv 28 (from the seeders, snapshot and `cloud-verify.sh`) |
| The 5 "Correction, FIX-4:" lines | ✅ accurate |
| Hand check of proof 1 (576 + 120 + 0 = 696, ÷ 120 = 5.80) | ✅ the arithmetic is right. **But see N2:** the planned divisor is the wrong one in general. |
| Report claims | ⚠️ 1 false: "M3 … Split clamps the remainder" is true for C# only. 1 overstated: M2 proof 2 doesn't exercise the readiness or top-up date. None of the others are false. |

**Accepted deviations:**
- The value source lives in Kitchen.Infrastructure.
- Proof 2 uses 118 servings.
- The closed-season refusal was proved by switching the season's status in SQL (in real use a closed season returns `Kitchen.Inactive` first, which is expected).
- The FIX-4 `e997789` pattern (a separate docs commit for the chain line).
- The m8 guard checks the name only, not that the API uses the same database. The review allowed this.

---

## 2. MAJOR: fix before merge

| # | Commit | Finding | Scenario | Fix |
|---|---|---|---|---|
| **N1** | FIX-2, not fixed by FIX-4 | **The backfill SQL in `FIX2Costing` still has the rounding bug.** M3 fixed only the C# `Split`. The SQL in `20260928072234_FIX2Costing.cs:102-131` still gives the last order `po_qty − Σ raw` (which can go negative), drops it with `WHERE s.share > 0`, and then its own check `RAISE`s. | On UAT or production data: a PO line of 1 unit is shared by 7 orders, and the last one needs none of the product. Six shares of 0.167 add up to 1.002, the last share is −0.002 and gets dropped, and the check fails. **The deploy stops at `FIX2Costing`.** Dev passed only because it has no such line. | `FIX2Costing` hasn't run anywhere except dev and the fresh DBs (the branch isn't merged), so **edit its SQL**: the last share = `GREATEST(0, …)`, and any overshoot comes off the other shares, largest first, never below 0. Keep `share >= 0` rows (zero rows are allowed since M3). Dev won't re-run it (it's already in the migrations history), so prove it on a **scratch DB** with the 7-order case (N1 proof). |
| **N2** | FIX-5 (**my plan's §2**) | **The planned cost per meal is too high whenever the servings aren't a whole number of batches.** The order's lines are always sized for whole batches (`ceil(Servings ÷ yield)`), but the planned basis divides by the raw `order.Servings` (`BatchMealCostCalculator.cs:126`). | Proof 2 shows it: yield 59, 100 servings. Planned 123.90 ÷ 100 = **1.24**; after produce 123.90 ÷ 118 = **1.05**. The same ingredients give an 18% different cost per meal. With 60 servings and yield 59, the gap is nearly 2×. | Planned divisor = **`batches × yield`**, the servings the order will actually make (`RecipeRequirement.Batches(Servings, yield) × yield`). Return `requestedServings` next to `servings`, so the screen can show "طُلب 100 — يُنتج 118". Update plan §2 and CLAUDE.md. |

## 3. MINOR: same session

| # | Finding | Fix |
|---|---|---|
| n1 | `Split`'s overshoot comes off one share. With tiny quantities (for example 0.004 over 7 orders), the largest share goes to −0.001, `Create` throws, and release returns a **500** | Take the overshoot off shares largest first, never below 0 (the same rule as N1) |
| n2 | **Lock order is reversed.** Produce now takes the readiness lock, then the stock rows. `ReceiveKitchenDelivery` writes the stock rows first, then takes the lock inside `RefreshForKitchenAsync`. A produce and a receive for the same product at the same moment can deadlock (Postgres aborts one → 409) | Every path that writes kitchen stock and then refreshes readiness takes `KitchenReadinessLock` **before its first stock write**: `ReceiveKitchenDelivery`, `MaterialsIssuedToKitchenHandler`, the return/waste handlers (grep for callers of `RefreshForKitchenAsync`). List them in CLAUDE.md |
| n3 | The meal-cost `unitValue` is rounded to 2 dp, while lot values are stored at 4 dp. A per-gram price (0.0045) shows 0.00 but non-zero money | Round unit values to **4 dp** (they are rates); money stays at 2 dp |
| n4 | The batch-money validator only checks ≥ 0. A huge value overflows `numeric(18,2)` → 500, and 3 or more decimal places are silently rounded | `.PrecisionScale(18, 2, true)` and a maximum (for example 10,000,000) → 400 |
| n5 | A produced line with both priced and unpriced rows is flagged «بلا سعر» but still shows a unit value averaged over all its quantity (understated) | When the source is None, `unitValue = null`; otherwise divide by the **priced** quantity only |
| n6 | M2 isn't applied where the store picks which lots to send. `ConfirmKitchenIssue` picks earliest-expiry-first as of today, so for a future plan it can send a lot that expires before the plan date. The order then stays AwaitingMaterials until someone re-requests (better than before, but silent) | **Decision (default):** don't change Inventory's lot picking now. Record the limitation in CLAUDE.md and the web notes («دفعة تنتهي قبل تاريخ الخطة»), and have readiness log a warning when a received lot expires before the plan date. Change the picking later, if needed |
| n7 | Housekeeping | (a) Stale comments: `ProductionReadinessService.cs:35-36` ("as of today"), `ProductionReportBuilder.cs:33` and `ProductionReportContracts.cs:55` ("an order with no share rows" should be per PO). (b) `run.mjs`: restore the setting only if it existed; don't print "(restored)" when nothing was restored; a failed restore mustn't hide the original error (catch and log). (c) The V4 seeder marker description still names the quote permissions. (d) `CostingCleanupV1`'s user-claims delete should also filter on `ClaimType == "permission"`. (e) Rename this kitchen PROGRESS entry to "## KITCHEN FIX-5", so it doesn't clash with the older HR "FIX-5" heading (PROGRESS line 3002). |

## 4. Notes (no change)

- **Old orders drift in live R2:** orders produced before FIX-2 (4 of 187 on dev) use the live estimate there, so their totals can move when prices change (V2, as approved). Add one line to the web notes.
- **Planned unit value vs. what gets used:** the planned unit value averages only lots that have a value. Donated (unvalued) stock used at produce is valued at the estimate, so the planned and produced money can differ. This follows the spec; the web tab should label planned figures «تقديري قبل الإنتاج».
- **Rounding:** per-line money is rounded line by line, so the lines can differ from the total by a cent. The total itself divides the unrounded values, as specified.
- **`Costing.SeasonClosed`:** reachable only after a newer season has reactivated the kitchen. That's expected.

---

## 5. Next steps

1. Run `KITCHEN-API-FIX6-PROMPT.md` (one commit).
2. Review its report here.
3. **Merge PR #8**, then (local) delete the User-scope `AMS_ADMIN_*` variables.
4. Start the web chain. Its API change list is FIX-review §4 + the FIX-4/FIX-5 web notes + N2's `requestedServings`.
