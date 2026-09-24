# Kitchen Module — Implementation Review (K0–K10 + K6b)

**Branch:** `kitchen` @ `19fdc57` (12 commits on top of `split-sup-ben` @ `cf94820`)
**Checked against:** `KITCHEN-MODULE-PLAN.md`, `KITCHEN-EXECUTION-PLAN-REVISED.md` (R1–R15), D-KIT-14…22
**Date:** 2026-09-25

**Verdict:** The module is **well built and faithful to the revised plan**, but it is **not finished**.
- The foundation is solid: the schema, R1–R15, scope, the two integration events, transactions, the ledgers and the permission counts.
- Work is needed before the web UI is built on it:
  - **one real allocation bug**;
  - **one missing read endpoint** that blocks two features;
  - **one reintroduced date-boundary bug** in 5 reports;
  - a few smaller gaps.

All of them are fixed by a single corrections session, **KFIX-1** (see `KITCHEN-FIX-PLAN.md` / `KITCHEN-FIX-PROMPT.md`).

---

## 1. Review of Claude Code's output (process)

| Aspect | Assessment |
|---|---|
| Session discipline | ✅ One commit per session, with `build -warnaserror` and `format --verify-no-changes` before each commit, and PROGRESS.md and CLAUDE.md updated every time. |
| Live proofs | ✅ Strong overall:<br>• the R1 renamed-role boot;<br>• the AMS0001 and AMS0002 negative controls;<br>• the outbox and inbox rows quoted;<br>• the R9 lock-retry test;<br>• concurrent Produce and concurrent Confirm;<br>• the CHECK constraints rejected in rolled-back transactions;<br>• a fresh-database bring-up at the end (catalog 153, `kit` = 25 tables, 9 sequences, zero cross-schema FKs). |
| Honesty labelling | ✅ K8 step 1 openly says "expired batch can't be distributed" was confirmed by **reading** the allocator. The HTTP call only proved the "no stock" path, because the job had already zeroed that batch. |
| Gaps in the proofs | ⚠️ In K8, meal batches were **seeded by SQL**, not created by K7's Produce, so the Produce → MealBatch → Distribute path was never exercised end to end.<br>⚠️ Beneficiaries mode was tested with **one line only**. The multi-line case, which is the normal case, would have exposed F1.<br>⚠️ Generating a shortage request **twice** was never tested (F4). |
| Push | ℹ️ The revised plan said "no push, no merge". `origin/kitchen` is now at `19fdc57`. That's fine if you pushed it yourself; otherwise note that the branch is public. |
| Closing claim | ⚠️ "The Kitchen module plan is now complete" is true per session checklist. It is not true per usable feature: manual meal waste and "meals on hand" can't be used by any client (F2). |

---

## 2. Findings

### High — fix before building the Kitchen UI

| # | Finding | Evidence | Impact |
|---|---|---|---|
| **F1** | **Meal-distribution Confirm allocates each line against the same unmodified snapshot.** Two lines for the same meal both take from the first batch, then the second conditional decrement fails. | `ConfirmMealDistribution.cs:106`: `batchRows.Where(b => b.MealId == line.MealId)` is re-used for every line, and `RemainingQty` is never reduced in memory. | **False `409 InsufficientStock`** whenever several lines share a meal and together exceed the first batch, even though total stock is enough. Example: batches of 6 and 10; lines of 5 + 5 → 409. Beneficiaries mode is *one line per beneficiary*, so this is the normal case, not an edge case. No data corruption: the transaction rolls back. |
| **F2** | **No endpoint exposes `MealBatch`.** There is no `/api/meal-batches` route, `ProductionOrderDetail` has no `MealBatchId`, and no report lists meal batches. | `grep` of all `Map*` routes; `ProductionOrderContracts.cs` | ① **Manual meal waste is unusable:** `POST /api/meal-waste` requires a `MealBatchId` that no API returns.<br>② The kitchen can't see **prepared meals on hand**: quantity, use-by, unit cost.<br>③ The web UI has nothing to show between "produced" and "distributed". |
| **F3** | **5 report date filters use UTC midnight instead of Cairo local midnight.** This reintroduces the INV-FIX-4/B7 bug class that `OrganizationCalendar.LocalDayStartUtc` was created to fix. | `fromDate.ToDateTime(TimeOnly.MinValue)` in:<br>• `StockReports.cs:86,91` (consumption);<br>• `RequestReports.cs:39,44`;<br>• `ReturnReports.cs:39,44`;<br>• `WasteReports.cs:39,44,89,94`. | Rows created between 00:00 and 02:00/03:00 Cairo time land on the **previous day** in the consumption, request-fulfilment, material-return, material-waste and meal-waste reports. |

### Medium

| # | Finding | Evidence | Impact |
|---|---|---|---|
| **F4** | **"Generate shortage request" is not idempotent.** Every call creates a new Draft KMR for the full shortfall. It ignores requests already generated for the plan and not yet delivered. | `GenerateShortageRequest.cs:54–66` | Repeated clicks, or a retry after a slow response, send **duplicate requests to Inventory** for the same shortage. |
| **F5** | **Meal-waste quantity is `decimal`, while meal distribution is `int`.** Manual waste can leave a fractional `RemainingQty` (for example 0.5). The allocator's `(int)allocatedLine.Qty` cast then truncates, which can create a 0-qty allocation or throw `ArgumentOutOfRange` in `TryDecrementAsync` (500). | `CreateMealWaste.cs:21` (`GreaterThan(0)` only); `ConfirmMealDistribution.cs:119` | Portions are whole units, so a single fractional waste entry can break distribution for that batch. |
| **F6** | **A Draft material request can't be cancelled or deleted** (carried over from B1). Cancel is gated to `Submitted`. K9 now **auto-creates** Draft requests, so abandoned drafts pile up with no way to remove them. | `CancelMaterialRequest.cs:41` | Clutter, and misleading "open request" lists on the kitchen side. |
| **F7** | **Inactive meals are accepted** in plan lines, distribution lines and generated orders. Only existence is checked. | `AddProductionPlanLine.cs:53`, `AddMealDistributionLine.cs:62`, `GenerateProductionOrders.cs` | Deactivated recipes still get planned and produced. |

### Low / record only

| # | Finding |
|---|---|
| F8 | Material-waste and material-return reports filter on `CreatedAtUtc` (when the draft was created), not on when the document was confirmed. A draft created on the 30th and confirmed on the 2nd appears in the wrong month. |
| F9 | R7 asked for "expired raw materials on hand (**qty per product**)". The dashboard returns a **lot count** (`ExpiredRawMaterialLots`), with no quantities. |
| F10 | Reports that group or join now load **all** matching rows and page in memory (the K10 EF-translation fix). This is correct but O(n) per page. Acceptable at the association's scale; record it as known debt. |
| F11 | A confirmed meal distribution can't be reversed; cancel is Draft-only. There is no plan decision recorded for this either way. Record it as a known gap, or add a reversal later. |
| F12 | Material write-offs still have no `cancel` for a Draft (carried over from B5). |
| F13 | The comment in `ConfirmMealDistribution` says the `FOR UPDATE` lock is "released at the end of the locking query". That's wrong: `DomainEventDispatchDecorator` wraps every command in a transaction, so the lock is held until commit. Behaviour is correct; the comment is misleading. |

---

## 3. Confirmed correct (spot-checked in code)

- **R1:** V3 and KitchenRolesV1 skip a missing role and don't crash. Proved live.
- **R2:** `CK_MealTransactions_EmployeeId` requires `EmployeeId IS NOT NULL OR TransactionType = 3`. The expiry job writes a null `EmployeeId`; manual waste writes a real one.
- **R3:** `ProductionDate` is set by the server at Produce time. A client-sent date is ignored. Proved live.
- **R4:** there is a partial unique index on `PlanLineId WHERE PlanLineId IS NOT NULL AND Status <> 3`. Generate works per plan line. Generate → cancel → regenerate → 409 was proved live.
- **R5 / D-KIT-22:** KitchenManager has 39 permissions, and Reject by a KitchenManager returns 403.
- **R6:** the `KitchenStock` key includes `WarehouseId`. A return line names one stock row.
- **R8:** the expiry job handles one batch per transaction, with a `FOR UPDATE` lock and a re-check after locking. Deduplication works through `RemainingQty` reaching 0.
- **R9 / R10:** the rule on business vs transient failures, and the rule on event-contract stability, are both documented; the retry proof passed.
- **R12:** `Mode` is part of the composite key, and CHECKs enforce Bulk ⇒ RecipientNote and each line's Mode.
- **Transactions:** every command runs inside `DomainEventDispatchDecorator`'s transaction and rolls back on failure, so a partial decrement followed by a 409 never persists.
- **Integration events:** the `MaterialsIssuedToKitchen` handler records the issued quantity even when the request is closed or rejected, and leaves a `HandlerNote` (business condition → no throw).
- **Reports:** all 9 are kitchen-scoped, export is gated on the server by `Kitchen.Reports.Export`, and paging reuses `ApplyExportAwarePagingRules`.

---

## 4. Revision to the plan

The revised execution plan itself was sound; nothing in R1–R15 needs to change. **Add one corrections session, KFIX-1**, covering F1–F9 and F12–F13, and record F10 and F11 as known gaps. Full detail is in `KITCHEN-FIX-PLAN.md`.
