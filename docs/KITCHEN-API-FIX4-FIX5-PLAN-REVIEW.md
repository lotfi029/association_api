# Review: Claude Code's FIX-4 + FIX-5 plan

**Verdict: approved, with 12 revisions (V1–V12).**
- The plan maps every FIX-4 item (M1–M3, m1–m10) and the whole of `KITCHEN-MEAL-COST-PLAN.md`.
- Its code facts check out against `kw-a` @ `1590fe3`:
  - `KitchenStock.UnitValue` exists;
  - `kit.dq_number_seq` is the real sequence name;
  - the V4 seeder list hard-codes the 4 quote/costing names;
  - `RoleClaimSeeder` only ever adds claims, so a cleanup step is needed.
- Two plan choices are better than my plan text, and I accept them:
  - `ReceiptIngredientValueSource` lives in Kitchen.Infrastructure, because the kitchen's stock rows are in `kit`;
  - the port lives in `Kitchen.Contracts`.

The revisions fix gaps the plan doesn't mention, most of them in the code FIX-5 removes.

---

## Revisions

| # | Where | Problem | Revision |
|---|---|---|---|
| **V1** | FIX-5 removal | **R1 and R2 still read `ProductionOrderExtras`.** `ProductionReportBuilder.cs:240` (4c actual total) and `:263-265` (4b extras per meal), and `SeasonReportBuilder.cs:100` (`Cost + Extras` per order). The plan only removes the extras *prefill*, so the build breaks, or R2 keeps adding extras that no longer exist. | Remove all three reads. Live R2's money per order = the calculator's **used** batch money (override, else computed). List the change in PROGRESS: live R2 totals from before FIX-5 that included extras will differ from new live R2; frozen snapshots are unchanged. |
| **V2** | FIX-5 calculator | For a Produced order there are now two numbers for the same thing: `order.EstimatedFullCost` (F7/B3, frozen at produce) and the calculator's computed batch money. | For Produced orders after B3, the computed batch money must **equal** `EstimatedFullCost` (the same consumption and the same frozen estimates). Add it to proof 2 as an assertion. For older Produced orders (no frozen values), the calculator uses the live estimate. Flag them as `basis = "Produced", estimatesLive = true`. |
| **V3** | FIX-5 override | It's undefined whether the override changes the recorded batch cost (`ProductionOrder.TotalCost`, `MealBatch.UnitCost`). | It **doesn't**. Those are the recorded actuals at produce. The override only affects the meal-cost read, R1's cost section, the plan-report rows and live R2. Write this in CLAUDE.md and in the web-chain notes. |
| **V4** | FIX-5 override | An override set on an **open** order stays after Produce, even though the ingredients actually used may differ. | Keep it (the owner edits "this number"). The response always shows `computedBatchMoney` next to the override. When the override was set **before** produce, add `overrideSetBeforeProduce: true` so the manager can review it. |
| **V5** | FIX-5 calculator + M2 | "Valued, non-expired kitchen lots" doesn't say which date "non-expired" is checked against. | Use the M2 rule: `asOf = max(today, plan date)` for a plan order, today for a manual order. The port receives `asOf`. Proof 1 includes one expired lot, which must be excluded from the weighted average. |
| **V6** | FIX-5 port | "The accounting module replaces the registration later" works only if Kitchen's registration can be overridden. | Register with `services.TryAddScoped<IIngredientValueSource, ReceiptIngredientValueSource>()`, so a later module that registers first wins. Say so in the CLAUDE.md seam note. |
| **V7** | FIX-5 permission cleanup | The plan deletes the two claim values from `AspNetRoleClaims` and `UserPermissionOverrides`, but not from the **permission catalog table** (if there is one), and not from the grants of **custom roles**. | Before writing `CostingCleanupV1`, grep where the catalog is persisted. Delete the two names from every table that stores them (role claims for **all** roles, user overrides, any catalog rows). Log the counts per table. The fresh DB also runs it (counts 0). JWTs already issued keep the claim until they expire; that's harmless (no route uses it), and it's noted. |
| **V8** | FIX-5 D2 redaction | `CostVisibility` loses its quotes flag. But the new `MealCost` block, the plan-report `BatchMoney`/`MoneyPerMeal`, and live R2's used money must also be redacted without `Costing.View`. `MealCost` also exposes the override's author name. | Redact all new money fields on read without `Costing.View`, and set `mealCost = null` for the Cook. Extend FIX-2's proof 7 (the Cook) to assert these fields are null. |
| **V9** | m8 and the runbook | The guard's regex `^ams_modular(_\w+)?$` refuses a UAT or production copy that isn't named that way, while runbook §4 says "run the suite on a copy". | Runbook §4: restore the copy as `ams_modular_<name>` (for example `ams_modular_uatcopy`), and set `AMS_KPROOF_CONFIRM` to that name. |
| **V10** | FIX-4 order and the suite | FIX-4 runs the whole suite while `mc1`/`mc2` and FIX-2 proofs 4–6 (prices, donors) still exist. That's fine, but FIX-5 then deletes them. | FIX-4: the whole suite must pass **including** `mc1`/`mc2`. FIX-5: the whole suite without them. Report both totals (FIX-4 ≈ 82, FIX-5 lower), so the drop is explained. |
| **V11** | FIX-5 migration | Dropping the 6 tables is final. The plan backs up `ams_modular`, but not the tables' **data** in a form you can read without restoring the whole dump. | Before the drop, psql `\copy` each of the 6 tables to CSV in the same backup folder (`…\backups\fix5_costing_<table>_2026-09-28.csv`, UTF-8). Record the row counts. Cloud: `$HOME/backups`, not persisted. |
| **V12** | Proofs | FIX-5 proof 4 closes a season in-proof, but no proof covers **M2 together with the calculator** (a future plan dated after a lot expires). | FIX-5 proof 1b: the same order, but its plan is dated after one lot's expiry. The weighted average and the flags change as expected. Hand-check it in PROGRESS. |

**Also accepted as written:**
- FIX-4 M1–M3 and m1–m10;
- m5, m6 and the m4 dashboard part marked superseded;
- the FIX4ZeroShares migration;
- the removal list;
- the override endpoint and its refusals;
- the target counts: catalog 161, Admin 161, KitchenManager 45, InventoryManager 78, Cook 25, kit 31 (the seeder's real rule wins);
- Cancelled orders are computed as planned for reads.

---

## Prompt to paste into the session that wrote the plan

```
Your FIX-4 + FIX-5 plan is APPROVED with revisions V1–V12 from
D:\Freelance\Association\docs\KITCHEN-API-FIX4-FIX5-PLAN-REVIEW.md (read it now; it wins over your
plan where they differ). Copy it into docs/ with the other two specs in FIX-4.

In short:
V1  Remove the ProductionOrderExtras reads in ProductionReportBuilder (:240, :263-265) and in
    SeasonReportBuilder (:100). Live R2's money per order = the calculator's used batch money.
    Record the change to live R2 totals.
V2  For Produced orders after B3, the computed batch money must equal EstimatedFullCost (assert it
    in proof 2). Older Produced orders use the live estimate, flagged estimatesLive=true.
V3  The override never changes ProductionOrder.TotalCost or MealBatch.UnitCost (write it in
    CLAUDE.md and the web notes).
V4  An override set before produce stays; the response adds overrideSetBeforeProduce, and
    computedBatchMoney is always shown.
V5  The port's expiry cut-off = the M2 rule (max(today, plan date); manual orders use today).
    Proof 1 has an expired lot that is excluded.
V6  Register the port with TryAddScoped, so the accounting module can replace it.
V7  CostingCleanupV1 removes the two names from EVERY table that stores them (all roles' claims,
    user overrides, any persisted catalog); log the counts per table.
V8  Redact MealCost, the plan-report BatchMoney/MoneyPerMeal and live R2's used money without
    Costing.View; extend FIX-2 proof 7 (Cook: all null).
V9  Runbook §4: restore the copy as ams_modular_<name> and set AMS_KPROOF_CONFIRM to that name.
V10 The FIX-4 suite passes WITH mc1/mc2; the FIX-5 suite passes without them; report both totals.
V11 Before dropping the 6 tables, \copy each one to CSV in the backups folder; record the row counts.
V12 Add FIX-5 proof 1b (a future-dated plan past one lot's expiry), hand-checked.

Everything else is as in your plan. Mode LOCAL. Don't ask questions. Start FIX-4 now.
```
