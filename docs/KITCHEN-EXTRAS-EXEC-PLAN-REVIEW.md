# Review: KX-A0…A6 execution plan (FR-017 extra materials)

**Reviewed:** Claude Code's execution plan dated 2026-10-14 (the KX-A0 answers to C2/C9/C10/C11, and sessions KX-A1…A6).
**Against:** `KITCHEN-EXTRAS-PLAN-REVIEW.md` (C1–C12, X-D16…23), the Q1–Q4 answers (X-D12…15), and `KITCHEN-EXTRAS-PLAN.md`.

## Verdict

**Approve. Run it after the 9 revisions below, folded into the sessions they name.**

All twelve corrections C1–C12 are carried into the plan. The answers to C2, C9, C10 and C11 are cited to file and line, and each one strengthens the plan:
- **C2:** the seeder order trap is real and confirmed (`HrModule.cs:130` runs before `:132`).
- **C9:** a line with a quantity of 0 is impossible, so a line that would reach 0 is deleted instead.
- **C10:** the new tables need no grants work.
- **C11:** the settings reader has no cache.

The remaining issues are new. They come from details the corrections did not spell out: a lock-order inversion on approve, what happens to the Extra request when an extra is reduced or cancelled, and a few gaps in the domain rules.

---

## Revisions

### R1 — Approve and reject take their locks in the wrong order (deadlock risk). Must fix in KX-A3.

- **The problem:**
  - The plan says approve and reject lock "extra row → kitchen `FOR SHARE` → readiness lock".
  - Every other kitchen write (create, cancel, reduce, Produce, Release) takes **kitchen `FOR SHARE` → `KitchenReadinessLock` → then the entity rows**.
  - So an approve that holds the extra row while waiting for the readiness lock can deadlock against a cancel or reduce of the same extra that holds the readiness lock while waiting for the extra row. Postgres would kill one of them with 40P01.
- **The fix:**
  1. Load the extra with no lock, to find its kitchen.
  2. Run `KitchenApprovalScope`, which takes the kitchen row `FOR SHARE`.
  3. Take `KitchenReadinessLock`.
  4. Lock the extra row with `SELECT … FOR UPDATE` and **re-read its status** (the 409 `Extra.NotPending` check).
  5. Recompute the split and apply it.
- Use the same order for cancel, reduce, and the system paths in the PO inbox handlers.
- Add approve to the paths `check-readiness-lock.mjs` checks, if that script lists handlers.
- **The proof:** two parallel calls, approve and cancel, on the same extra. One succeeds and the other gets 409, with no 40P01 in the API log.

### R2 — Reduce, cancel and closed-short must also adjust the Extra request. Must fix in KX-A3/A4.

- **The problem:** the plan lowers or deletes the **order line**, but says nothing about the extra's **Submitted Extra request**. It keeps asking the store for the old quantity. Inventory can still issue it, the store reader keeps reserving it, and readiness keeps waiting on a request nobody needs.
- **The fix:**

  | Event | What happens to the Extra request |
  |---|---|
  | **Cancel** | Nothing issued yet → cancel the request (system). Partly issued → cancel is refused with `Extra.AlreadyInUse` (C9). |
  | **Reduce** to a new quantity | Lower the request line's `RequestedQty` to `max(IssuedQty, the new store part)`. If that makes `RequestedQty == IssuedQty`, move the request to Issued/Closed (use the existing `Close` path). |
  | **Closed short** | The store request is untouched (only the purchase part was short). The order line and **`ProductionExtra.Quantity`** both drop by the missing quantity. |

- **Domain rule for reduce:** the new quantity must be **≥ the quantity already issued plus the kitchen-stock part already allocated**. Otherwise return 409 `Extra.ReduceInvalid`, with the minimum in Args.
- **The proof (KX-A3):** reduce an extra whose request is still Submitted. The request's `RequestedQty` falls, and the store reader's reservation falls with it.

### R3 — Closed short must change both line quantities, and the extra's quantity. KX-A3.

- **The problem:** the plan says "lower the line by the missing quantity". But a line has `PlannedQty` and `ActualQty`, and the user may already have edited `ActualQty`.
- **The rule:**
  - `PlannedQty -= missing`;
  - `ActualQty = min(ActualQty, PlannedQty)`;
  - `ProductionExtra.Quantity -= missing`;
  - `ToPurchaseQty = received`.
  - Write a history row with the old values and the new ones.
- Deleting the line (C9) applies only when `PlannedQty` reaches 0.

### R4 — Older orders have no value in the new cost fields. KX-A4.

- **The problem:** orders produced before KX have `ExtrasChargedCost` and `OverheadCost` set to NULL.
- **The fix:** every reader treats NULL as 0: the meal-cost endpoint, R1, R2, the season report, and the extras report. Do not backfill.
- **The proof:** the R1 report for one order produced before KX matches its output before the change, byte for byte.

### R5 — AMS0002 lists belong in KX-A2, not KX-A6. KX-A2.

- **The problem:**
  - KX-A2 adds the first queries on the new kitchen-scoped set `ProductionExtra`, and the new gate `KitchenApprovalScope`.
  - If `ProductionExtra` is not added to `ScopedSetTypeNames`, the analyzer cannot see unscoped queries.
  - If the gate is not added to the gate method names, every approver handler needs a suppression, against the module's limit of 8.
- **The fix:**
  - Update both AMS0002 lists in KX-A2.
  - Run the analyzer's **positive control**: a deliberately unscoped query must fail the build, and the commit must not include it.
  - Quote the module's suppression count before and after.
- KX-A6 keeps only the CLAUDE.md write-up.

### R6 — Define `Extra.MealNotInProduction`, or drop it. KX-A2.

- **The problem:** create takes `productionOrderId`, so the meal is implied and this code can never fire.
- **The fix:** create also accepts an optional `planId`, which the web app sends when the request comes from the plan page. If `planId` is given and the order does not belong to it, or the order is cancelled, return `Extra.MealNotInProduction`.
- The `production-meals` lookup returns only open orders, so the web app never offers such a meal. The check stops stale or crafted requests.

### R7 — Extra purchases must reach Finance as Kitchen-fund expenses. Proof in KX-A3.

- **The problem:** a purchase made for an extra raises `VendorReceiptConfirmed`. Finance creates the draft Kitchen-fund expense only if the PO carries the kitchen, through `SourceKitchenId` or the store's `KitchenId`.
- **What to verify:** that `KitchenPurchaseRequestedHandler` sets `SourceKitchenId` (and `SeasonId`) for `Source = KitchenExtra` as it does for the plan sources. Quote the line.
- **The proof:** receive the ghee PO with a value. A Draft expense appears in the Kitchen fund, with `KitchenId` and `SeasonId` set.

### R8 — Define when the fresh-database proofs run. KX-A2.

- **The problem:** C12 needs both databases, but the plan only says how to build `ams_kx_upgrade`.
- **The fix:**
  - At the start of KX-A2, create `ams_kx_fresh` from the `kitchen-extras` migrations and boot once, so V1–V5 and FinanceRoles V1–V3 run in one boot.
  - Run `kx.mjs` with a `--db` switch against **both** databases, in KX-A2, A3 and A4. Quote both role-claim lists.

### R9 — Overhead extras and batch money. KX-A4.

- **The problem:** the plan says "overhead lines are excluded from batch money and per meal". Batch money is a manager's override of the money part only, and does not relate to lines.
- **The rule:**
  - `BatchMoneyOverride` is unchanged;
  - `UnitCost = (RecipeMaterialsCost + ExtrasChargedCost + BatchMoney) / ProducedQty`;
  - `OverheadCost` is reported only.
- The CLAUDE.md line should read: "TotalCost = recipe + charged extras; overhead is outside it; BatchMoney is unchanged."

---

## Smaller notes

- **Errors:** add `Extra.ReduceInvalid` to the minimum-quantity case in R2. All codes keep Arabic and English resx entries.
- **Dashboard:** extras with `SourceStatus = PurchaseCancelled` should feed the "needs action" list in KX-A5, alongside the pending-approval count.
- **The web prompt (KX-W) is now out of date.** Before KX-W1, update it with:
  - the approver inbox for approvers who are not kitchen staff (C1);
  - the reduce action, with the minimum quantity from R2;
  - the `SourceStatus` pills;
  - the settings section under Inventory → Kitchen (C11);
  - the R4 rule that a NULL cost shows as 0, not as «—».
- **KRF rebase:** keep "rebase before KX-A3". If KRF merges after KX-A3, rebase before KX-A4: KRF touches `CancelProductionOrder` and `SeasonCloseCheckBuilder`, which KX-A4 also edits.

## Revisions by session

| Session | Add |
|---|---|
| KX-A2 | R5 AMS0002 lists and the positive control · R6 `planId` check · R8 fresh database and both-database proofs |
| KX-A3 | R1 lock order and the race proof · R2 request adjustment on reduce and cancel · R3 closed-short arithmetic · R7 Finance draft-expense proof |
| KX-A4 | R2 cancel cascade for requests · R4 NULL = 0 and the pre-KX R1 comparison · R9 cost formula |
| KX-A5 | the PurchaseCancelled extras in the "needs action" list |
| KX-A6 | CLAUDE.md wording from R9 · the note that the web prompt needs updating |
