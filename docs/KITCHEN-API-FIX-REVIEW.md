# Review: KITCHEN-API-FIX output + implementation (`kw-a` @ `1590fe3`)

**Verdict: the fix session was delivered well. One small follow-up session, FIX-4, is needed before PR #8 is merged.**

What was delivered well:
- The 3 commits are pushed, plus a follow-up (`1590fe3`) that the report didn't mention.
- The run was local. There is no migration in FIX-1 or FIX-3.
- The regression suite now passes **78/78**.
- The query counts dropped a lot.
- Almost every review item checks out in the code.

Why FIX-4 is needed:
- **3 MAJOR bugs remain.** Two were introduced by the fixes themselves; one of those came from my own plan's wording (M2).
- About 10 minor items.

**How I checked it:** a static review of all 5 commits (`16a47ef`, `49d393e`, `11655f9`, `eca4878`, `1590fe3`, 156 files):
- item by item against `KITCHEN-API-CHAIN-CODE-REVIEW.md` and `KITCHEN-API-FIX-PLAN.md` (revisions R1–R17);
- re-running each original failing scenario in the code.

I verified the three MAJOR findings myself in the code. The build and the live proofs could not be re-run here: there is no .NET SDK or database in my workspace.

---

## 1. The output against the plan

| Check | Result |
|---|---|
| Commits pushed; PR #8 still a draft | ✅ `16a47ef`, `49d393e`, `11655f9`, `eca4878`, **`1590fe3`** (a follow-up the report left out: it splits the C2 error into two, and it makes the plan-report rows use the same inputs as the single-order report) |
| Mode recorded (LOCAL) | ✅ |
| Every original A/B/C/D finding reproduced before it was fixed | ✅ claimed; the code agrees |
| Catalog 163, role counts unchanged, kit 37, inv 28 | ✅ in the seeders and in `cloud-verify.sh` |
| New error codes have ar + en resx entries | ✅ all of them (FIX-1: 4, FIX-2: 5, FIX-3: 2, plus the follow-up's) |
| Revisions R1–R17 | ✅ R1, R3, R5 (with a small gap, m2), R6, R8 (with a gap, M3), R9, R10, R11, R13, R14, R15, R16. R2 was followed as written, and that is what caused M2 (my plan's fault) |
| Suite: no secrets on disk or in output | ✅ credentials are read at run time only; child processes run without a shell |
| Deploy runbook | ⚠️ correct, apart from 2 gaps (m9) |
| The report's own claims | ⚠️ 5 are inaccurate (§5) |

### Original findings, scenario by scenario

| Items | Status now |
|---|---|
| **A1, A2, A3, A5, A6, A7, A8** | ✅ closed |
| **A4** | ✅ closed for past-dated plans; ❌ **future-dated plans regress** (M2) |
| **B1, B3–B12, D2** | ✅ closed. Every money field in Kitchen.Contracts is redacted when read or protected by the route's permission. Frozen snapshots are redacted when read and never written back. |
| **B2** | ⚠️ closed, except when an order doesn't need any of the missing products (M3) |
| **C1–C11** | ✅ closed. C2 also changed the error codes confirm returns (m7). The suite has no guard against pointing it at the wrong database (m8). |

---

## 2. MAJOR: fix before merge

| # | Commit | Finding | Scenario | Fix |
|---|---|---|---|---|
| **M1** | FIX-1 (A1/A7) | **A Draft receipt linked to a PO can get stuck for good**, and it then locks its store's kitchen link permanently. `ConfirmStockReceipt.cs:77-86` refuses it once the PO is ClosedShort or Received. `CancelStockReceipt.cs:49` only accepts Confirmed receipts, and there is no delete. | A PO for 10 has 4 received and a Draft receipt for 6. The user closes the PO short; the Draft now can't be confirmed, cancelled or re-pointed. `WarehouseKitchenLink.IsLockedAsync` counts Draft receipts, so the store's kitchen link can never change. The same happens when another receipt fills the PO first. **FIX-1 proof 8 left exactly this state in the dev DB and recorded it as a pass.** | (a) `CloseShort` → 409 `PurchaseOrder.HasDraftReceipts` while a linked Draft receipt exists. (b) Let a **Draft** receipt be cancelled (Draft → Cancelled, no stock movement, cancel reason required). (c) Pre-check: list the stuck Drafts in the dev DB and cancel them through (b). |
| **M2** | FIX-1 (A4, **from my plan's R2**) | **A future-dated plan requests too little, and an order becomes Ready that can't be produced.** `KitchenFreeStock` checks expiry against **today** only (`KitchenFreeStock.cs:35`). | A plan dated D+5 and a lot of 10 that expires at D+2. Released on day D, the lot is counted, nothing is requested, and the order becomes Ready. On D+5, Produce checks expiry against the production date and returns `InsufficientStock`. The order stays Ready (readiness never demotes, S1), and re-request doesn't pick it up. | The expiry cut-off for free stock = **max(today, plan date)**, in release, shortfall, availability, re-request, and in readiness for a plan's group of orders. Manual orders keep today. `KitchenAvailability` then uses the same date for kitchen stock and store stock. |
| **M3** | FIX-2 (B2) | **An order that gets no share rows is shown the whole PO**, so the plan counts the PO twice. Shares are only written `if (share > 0)` (`PlanReleaseService.cs:243`; the backfill has `WHERE s.share > 0`). The readers treat "no rows" as a pre-FIX-2 order (`ProductionReportMath.cs:75`: `wholePo = shares.Count == 0`). | Orders A, B and C share one PO. Only A and C need the missing product. B's R1 shows the whole PO, the dashboard's "money still needed" for B is the whole PO, and the plan total is **2× the PO**. Proof 2 missed it, because all three orders needed the product. | Write **zero shares** for every order on the PO (the CHECK already allows ≥ 0). A data migration `FIX4ZeroShares` adds the missing zero rows, idempotently. Fall back to the whole PO only when the PO has **no share rows at all**. Fix the rounding too: clamp the last order's remainder at 0 and take any overshoot off the largest share. With 6 of 7 equal shares on a quantity of 1, the shares currently add up to 1.002, which fails the migration's ±0.001 check on real data. |

---

## 3. MINOR: fix in the same session

| # | Finding | Fix |
|---|---|---|
| m1 | `CloseProductionPlan` never calls `RefreshForKitchenAsync`, as the plan said; the deviation isn't recorded | Call it after the cancelled requests |
| m2 | The C7 lock doesn't cover Produce. `PlanCompletion` flushes before it locks, and for a manual order it returns early without locking, so a manual Produce can run in the middle of a readiness pass | `ProduceProductionOrder` takes `KitchenReadinessLock` first, before its `FOR UPDATE`. Correct the PROGRESS line about "lock before flush in PlanCompletion" |
| m3 | Since D1, an Approved plan can outlive a closed season, and closing it then returns 409 `Kitchen.Inactive` | Add a season close-check blocker `ApprovedPlan` with the action `Close` |
| m4 | The B2 whole-PO flag exists on R1 only | Add `WholePurchaseOrder` to `ProductionPlanReportRow` and to the dashboard's `RunningOrderRow` |
| m5 | Donor phone normalisation misses Arabic-Indic digits (٠١٠…) and 10-digit numbers starting with 1, so a new duplicate donor is created | Map Arabic-Indic and Persian digits to ASCII first, and add a leading `0` to a 10-digit number that starts with `1` |
| m6 | Accept overwrites a season or kitchen the quote already had, and silently ignores a `kitchenId` that doesn't match the quote's | Keep an existing season if it belongs to that kitchen; a mismatched `kitchenId` → 400 `Quote.KitchenMismatch` |
| m7 | The C2 check also runs at confirm, so confirm now returns `OverrideBatchInsufficient` / `OverrideBatchNotInWarehouse` instead of `InsufficientStock` / `BatchExpired`. It isn't recorded | Keep the new codes (they are more precise); record the change under "Decisions taken" and add it to the web-chain notes (§4) |
| m8 | The suite has no target guard: nothing stops it running against a non-dev DB, or an API and DB that don't match. The CLOUD detection skips the plan's container check. The fixture changes the global setting `KitchenStoreManagedFrom` and never puts it back | Refuse to run unless the DB name matches `^ams_modular(_\w+)?$` **and** the API's DB is the same one (compare `current_database()` with an Admin diagnostic, or require `AMS_KPROOF_CONFIRM=<db name>`). Use the full CLOUD detection from plan §1. Restore the original setting at the end of `run.mjs` |
| m9 | Runbook: the "run the suite on a copy" step needs kproof users that a UAT or production copy doesn't have, and the rollback deletes everything written after the deploy without warning | §4: seed the kproof users first (`cloud-seed-users.sh` or `seed-users.mjs`); in LOCAL mode the copy must live in the dev container. §5: take a `pg_dump` of the current DB before `dropdb`, and state that writes after the deploy are lost |
| m10 | `ReceivedAtUtc` is null for a ClosedShort PO, so the PO timeline has no received time | Use the latest confirmed receipt date for Received and ClosedShort POs |

## 4. Notes for the web chain (no API change)

- `GET /api/suppliers` → 403 for KitchenManager and Cook. Use `GET /api/suppliers/lookup` (at most 200 rows, no paging; ids mode also returns inactive suppliers).
- `POST /production-plans/{id}/close` now returns **200** with `ClosePlanResult` (the open PO ids) instead of 204, and the plan detail has `CanClose`.
- Money and cost fields in Kitchen reads can be **null**: they are hidden without `Costing.View` / `DonationQuotes.View`. R2 `quotes` can be null in old frozen snapshots.
- There are new error codes to map in the UI: FIX-1 to FIX-4, the DS confirm codes (m7), and `Receipt.PurchaseOrderMismatch` also covering "the PO is no longer open".
- The PO status `ClosedShort` = 6 needs a label: «أُغلق بالمستلم».

## 5. Report claims that are inaccurate

1. **FIX-1 proof 8 "pass"**: it leaves behind a Draft receipt that can never be confirmed, cancelled or deleted (M1).
2. **"Lock before the flush … and in PlanCompletion"**: `PlanCompletion` flushes first (`:29`) and locks afterwards (`:38`).
3. **"Plan totals = the PO once"**: false when an order on the PO needs none of the missing products (M3).
4. **"All four response bodies were byte-identical … 44,485 bytes each"**: four different endpoints can't all be that size. The overview's query drop also doesn't match the removed loop. The direction of the improvement is plausible from the code, but the evidence as written is wrong.
5. **FIX-3 C2 "the check is at the header change only"**: it also runs at confirm (m7). And **"KPROOF data only"** in the suite: the fixture changes a global setting (m8).

Also left out of the final report: the follow-up commit `1590fe3`, and the suite count of 78 (the report said 76).

## 6. Accepted as-is

- The C8 decision that looking suppliers up by id also returns inactive ones.
- B3 `EstimateSource = 3` (None).
- A8 `allowInactive` as a flag: only the season handlers pass it, and no user path that should be blocked does.
- The KW R5 reading.
- `CloseShort` storing its reason in `CancelReason`.
- The Cook still sees PO quantities, but never money.
- Down() of `FIX2PriceUnique` does not reactivate the rows it deactivated.
- The dashboard's cost drivers use the live estimate.
- A cancelled order keeps its share.

---

## 7. Next steps

1. Run `KITCHEN-API-FIX4-PROMPT.md`: one commit, local or cloud.
2. Review its report here.
3. Merge PR #8, then (local) delete the User-scope `AMS_ADMIN_*` variables.
4. Then the web chain. §4 above is its API change list.
