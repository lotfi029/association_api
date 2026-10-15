# Code review: FR-017 extra materials (`kitchen-extras`, PR #28)

**Reviewed:** `1a642bd..7fe352e`, 8 commits, KX-A0 to KX-A6. That is about 3,000 lines of source (excluding migration designers) across 88 files, plus scripts and documentation.
**Read from:** the local fetch of `origin/kitchen-extras`, reconstructed from the pack files.
**Checked against:**
- `KITCHEN-EXTRAS-PLAN.md`;
- `KITCHEN-EXTRAS-PLAN-REVIEW.md` (C1–C12);
- `KITCHEN-EXTRAS-EXEC-PLAN-REVIEW.md` (R1–R9, with R9 corrected: batch money never changes `TotalCost`);
- `KITCHEN-EXTRAS-EXEC-REVIEW.md` (checks V1–V12).

**Method:** the code was read only, not built or run. Every finding names a file and line, and the three High findings were re-checked by hand. Paths are relative to `src/Modules/Kitchen/` unless stated otherwise.

## Verdict

**Do not merge yet: 3 High, 5 Medium and 9 Low findings. One fix session (KXF) covers all of them.**

Most of the work is solid:
- the lock order (R1) is right in every handler;
- the per-lot handling in Produce (V4) is correct;
- the cost split and redaction (C4) are correct;
- the seeding (C2/V11), the approver scope (C1/V10), the settings (C11), the migrations, and the resx files (18 codes in both languages) are all correct.

The real problems are in **how an extra's store requests are tracked after the first one**: the received-goods request, re-requests, and rejected requests. In those cases an order can get stuck, or the store can be asked for the wrong quantity. The proofs only exercised the straight paths.

---

## High

### H1 — `MaterialRequestId` drifts to the received-goods request, and Reduce then cancels or mis-sizes it

- **Where:**
  - `Kitchen.Infrastructure/Extras/ExtraPurchaseInbox.cs:89-92`: `if (extra.MaterialRequestId is null) extra.AttachRequest(request.Id);`
  - `Kitchen.Infrastructure/Extras/ExtraDocuments.cs:52-77`: `LowerStoreRequestAsync`.
  - `Kitchen.Application/Features/Extras/ReduceProductionExtra.cs:201-219`.
- **What goes wrong:** this is the V1 risk, confirmed. For an extra with no store part, the inbox makes the **received-goods request** (the one with `SourcePurchaseOrderId` set) the extra's `MaterialRequestId`. Reduce then treats it as the store request and passes the new store part, which is 0, so it cancels it. The reduce minimum (issued + kitchen part) also ignores goods that were received but not yet issued.
- **Failure:**
  1. An extra of 10 is split as kitchen 0, store 0, purchase 10.
  2. The PO is received, and request R is created for 10.
  3. Reduce to 4 is accepted, and R is **cancelled**.
  4. The 10 units sit in the store and nothing requests the 4 still needed. The order waits forever.
- **The second form:** when the extra has a store part, the received-goods request is **never lowered**. With store 4 and purchase 6, reducing to 5 still issues 4 + 6 for a line of 5.
- **Fix:** see KXF-1. Stop using `MaterialRequestId` as the pointer; derive everything from `SourceExtraId` and `SourcePurchaseOrderId`.

### H2 — Cancelling an extra after its store request was rejected leaves the order stuck in MaterialsRejected for good

- **Where:**
  - `ExtraDocuments.cs:36-38`: `CancelOpenRequestsAsync` touches only Draft and Submitted requests.
  - `Kitchen.Infrastructure/ProductionReadinessService.cs:154-158`: any **active** link to a Rejected or Cancelled request means MaterialsRejected.
  - `Features/Production/ReRequestMaterials.cs:197`: plan-level re-request skips Extra requests.
- **Failure:**
  1. The store rejects the extra's request, so the order becomes MaterialsRejected.
  2. The kitchen cancels the extra. That is allowed, since nothing was issued.
  3. The link to the rejected request stays active, so readiness keeps setting MaterialsRejected.
  4. The extra's own re-request now refuses with `NotApproved`.
  5. The only way out is cancelling the whole order.
- **The same happens** when Reduce runs while the request is Rejected.
- **Fix:** see KXF-2.

### H3 — The approver sees no money on the extras they approve

- **Where:**
  - `Features/Extras/GetProductionExtras.cs:109,119` (list) and `:173` (detail): values are shown only with `Kitchen.Costing.View`.
  - `Hr.Infrastructure/Seeding/FinanceRoleSeeder.cs:52`: `Seed.FinanceRolesV3` grants only `Extras.View` and `Approve`.
- **Failure:** an extra worth 1,200 EGP goes to the FinanceManager because it is over the limit, but `estimatedValue` and `estimatedUnitValue` are null in the inbox. **The approver decides without seeing the value that caused the approval.** The kx proofs passed because they ran approvals as Admin, who holds every permission.
- **Fix:** see KXF-3. Treat an approver of extras as a money viewer **for extras only**. Do not grant `Costing.View`, which would expose all kitchen costing.

## Medium

| # | Finding | Where | Failure | Fix |
|---|---|---|---|---|
| M1 | **Create decides on order state read before the lock.** | `Features/Extras/CreateProductionExtra.cs:60` loads the order tracked, before the gate and the readiness lock (`:72`). The `IsOpen` and R6 checks (`:78-86`) use that stale copy. | A create on the approval path races with Produce or Cancel. The pending path never writes the order, so `xmin` never fires. **A PendingApproval extra ends up on a Produced or Cancelled order**: approve then fails with `OrderNotOpen`, and the extra stays in the inbox and the badge. | Re-read the order after `KitchenReadinessLock` (no tracking), or lock its row `FOR SHARE`. |
| M2 | **Draft manual orders don't wait for the extra's request or PO.** | `Features/Extras/ExtraApplication.cs:80-87` only reopens a **Ready** order. A manual Draft order can be produced. | An extra with a store or purchase part is approved on a Draft order. Produce succeeds from stock the kitchen happens to hold. The Extra request stays Submitted on a Produced order, so the store can still issue it as surplus, and the PO comes back as received after close. | Produce refuses (409 `Production.ExtrasOutstanding`) while an Approved extra of the order has an open request or an open PO. Don't change the Draft status. |
| M3 | **Re-requesting an Extra request ignores the extra's current quantities.** | `Kitchen.Infrastructure/Extras/ExtraDocuments.cs:141-158` uses the old request's `RequestedQty - IssuedQty`. | The store request for 5 is rejected and the extra is reduced to 2: re-request asks for 5. When Reduce cancelled a request for a 0 store part, it skipped `LowerRequested`, so re-request revives the whole old quantity. | Size the new request from the extra's **current outstanding** quantity (KXF-1). |
| M4 | **Reduce can *raise* a request after a re-request** (to verify). | `ExtraDocuments.cs:66-69`. `MaterialRequestLine.LowerRequested` has no "not above the current quantity" check. | Store part 10. Request A had 4 issued and was then closed or rejected. Re-request B is for 6. Reduce to 8 sets B to max(0, 8) = 8, so 4 + 8 = 12 are issued for a line of 8. | KXF-1 sizing, plus a guard in the domain: `LowerRequested` throws if `qty > RequestedQty`. |
| M5 | **A long approve note causes a 500.** | `Features/Extras/ApproveProductionExtra.cs` has no validator, while the note columns are max 500. | A 600-character note hits Postgres 22001, which the global handler doesn't map, so the caller gets a 500. | Add `ApproveProductionExtraValidator` with `MaximumLength(500)`, matching Reject. |

## Low

| # | Finding | Where | Fix |
|---|---|---|---|
| L1 | Plan close checks for pending extras **before** the readiness lock, so a create in flight can slip in. | `Features/Planning/CloseProductionPlan.cs:56` (the lock is at `:63`) | Move the check below `AcquireAsync`. |
| L2 | The order-cancel cascade filters extras by the caller's kitchen scope. A caller with `OperateAll` but not `ViewAll` leaves the extras open on a cancelled order. | `Features/Production/CancelProductionOrder.cs:61` | Drop `ApplyKitchenScope` there. The order already passed the gate. |
| L3 | The shortage error arguments are now strings like `"{guid} (KXR_…)"` (the GUID reaches the user). A `<summary>` was inserted inside another unclosed one. The line named as short is arbitrary when a recipe line and an extra line share a product. | `Kitchen.Domain/Errors/ProductionErrors.cs:44-49`; `ProduceProductionOrder` has no line `OrderBy` | Send the Arabic product name plus the KXR number, fix the doc comment, and order the lines with recipe lines first. |
| L4 | `check-readiness-lock.mjs` doesn't check the order of `ExtraLock.LockAsync`. It skips files without `HandleAsync` (`ExtraDocuments`, `ExtraPurchaseInbox`) and handlers that don't refresh readiness (Reject). | `scripts/kproof/check-readiness-lock.mjs` | Add the rule "readiness lock comes before `ExtraLock.LockAsync(`" for every `.cs` file. |
| L5 | After a PO cancel (C5), Reduce keeps a `ToPurchaseQty` with no PO behind it. Cancel skips its "received" check once `PurchaseOrderId` is cleared. | `ReduceProductionExtra.cs:215-217`, `ExtraPurchaseInbox.cs:45-51` | After a PO cancel, Reduce sets `ToPurchaseQty = 0` and the new quantity must be ≤ kitchen + store. Cancel checks received by `SourcePurchaseOrderId` history, not by the current pointer. |
| L6 | The approver badge counts extras the approver requested themselves, which self-approval blocks. | `Features/Extras/GetExtrasBadge.cs:21-23` | Add `&& e.RequestedByEmployeeId != me`, the same as `CanDecide`. |
| L7 | The CLAUDE.md cost wording says charged extras are "inside `TotalCost`". In fact they are inside `EstimatedFullCost`, and inside `TotalCost` only where valued. | `CLAUDE.md` `### KX corrections` | Reword. |
| L8 | The extras CSV silently stops at 5,000 groups, while the total line covers every row. | `Kitchen.Infrastructure/Endpoints/ReportEndpoints.cs:165` | Add a «تم اقتطاع النتائج» row, or page the export. |
| L9 | Migration `KXExtras.Down` recreates the strict plan index without `Purpose <> 5`, so a rollback fails once two live Extra requests share a plan. `ProductionExtras.KitchenId` has no FK to `kit.Kitchens`, unlike every other kitchen document. | `Migrations/…KXExtras.cs:409-416` | Fix `Down` in the follow-up migration, and add the FK there. |

**Owner decision (not a defect):** the season report and R2 use `TotalCost`/`EstimatedFullCost`, so **overhead extras appear nowhere at season level**. This matches "overhead is reported only", in R1 and the meal-cost endpoint. Decide whether R2 should show a season «مصروف عام للمطبخ» line. The default is to leave it as it is.

**Accepted as is:**
- The production report (R1) shows the cost split only after Produce. Before Produce, the split shows on the meal-cost endpoint.
- The shortage error uses GUIDs, as the existing `InsufficientStock` already did. L3 improves it.

---

## Verified OK (V1–V12)

| # | Check | Result |
|---|---|---|
| V1 | `MaterialRequestId` after the follow-up migration | **Defect: H1.** `KXExtraRequestPointer` only drops the FK; the column and its index remain and are still written by the approval, the inbox and re-request. |
| V2 | Lock order (R1) | ✓ Approve, reject, cancel and reduce each go: unlocked no-tracking read → kitchen `FOR SHARE` → readiness lock → `ExtraLock` (`FOR UPDATE`, then a tracked re-read) → status check. Both inbox handlers and the extra re-request use the same order, and the cascade locks extras in id order. `xmin` is a backstop. No path can produce 40P01. |
| V3 | Cost rule | ✓ `TotalCost`, `ValuedQty`, `UnvaluedQty` and the estimates use non-overhead rows. `MealBatch.UnitCost = TotalCost / ProducedQty`. The new fields use `WhenWritingNull`, and `CostVisibility` redacts them. Wording: L7. |
| V4 | Per-lot handling across lines in Produce | ✓ The remainder is keyed on (product, batch, warehouse), FEFO across lines equals FEFO on the total, and Produce is all-or-nothing. The `Production.ExtrasPending` guard runs after the lock. |
| V5 | Plan close lists the extras' open POs | ✓ The extras' POs are added to `openPurchaseOrderIds`, and season close has a `PendingExtra` blocker. Lock position: L1. |
| V6 | The 9 AMS0002 pragmas | ✓ All are write or lock helpers called after a gate, or system inbox reactions, or number lookups. None hides an unscoped read, and all are listed in CLAUDE.md. |
| V7 | Reduce lowers the store request | ✓ On the straight path (max(issued, new store part), close when fully issued, cancel at 0). **Defects on the received-goods and re-request paths: H1, M3, M4.** |
| V8 | Closed-short arithmetic | ✓ `PlannedQty -= missing`, `ActualQty = min`, `Quantity -= missing`, `ToPurchaseQty = received`, with a history row. The line is deleted only at 0, and CHECK constraints back this up. |
| V9 | Finance link (R7) | ✓ `KitchenPurchaseRequestedHandler` sets `SourceKitchenId` and stamps the season. Finance falls back to the PO's kitchen and season. |
| V10 | Where `KitchenApprovalScope` is used | ✓ Approve, reject, the reads, the badge and discovery. Create, cancel and reduce use the normal gates. Create and preview also run the calculator's warning queries under it, but those are filtered by an already-gated order, so nothing leaks. |
| V11 | Seeding | ✓ V5 and FinanceRolesV3 are marker-guarded, run in one transaction, and skip a missing role. The cleanup is an `ExecuteDelete` limited to KitchenManager's Approve claim. Admin gets everything through the registry, the count is 53, and only Approve is flagged dangerous. |
| V12 | Extras report | ✓ Only Approved extras count. The repeat rule is 3 or more in 30 days. Every enum in the CSV has an Arabic label. The format is json or csv, export needs the Export permission, and the report is kitchen-scoped. |

Also verified:
- **Settings (C11):** seeded only if missing, validated with invariant culture, and the reader falls back to 300 and 10.
- **Migrations:** safe on existing data. New NOT NULL columns have defaults, the relaxed index filter only loosens it, and the trigger is copied exactly.
- **resx:** all 18 codes are in both files, with matching placeholders.

## Fix sessions (KXF)

| # | Content | Proof |
|---|---|---|
| **KXF-1** | **One source of truth for an extra's requests (H1, M3, M4, L5).**<br>• Stop writing or reading `ProductionExtra.MaterialRequestId` for logic. Keep the column only as "the approval request", or drop it in a migration.<br>• Add `ExtraRequests.OutstandingAsync(extra)`, which returns:<br>&nbsp;&nbsp;– the store part, from requests with `SourceExtraId` and `SourcePurchaseOrderId IS NULL`;<br>&nbsp;&nbsp;– the purchase part, from requests with `SourcePurchaseOrderId = extra's PO`;<br>&nbsp;&nbsp;– for each: requested, issued, and received but not issued.<br>• **Reduce:**<br>&nbsp;&nbsp;– new minimum = issued + kitchen part + received but unissued;<br>&nbsp;&nbsp;– lower the purchase-side request too;<br>&nbsp;&nbsp;– after a PO cancel, `ToPurchaseQty = 0`.<br>• **Re-request:** size the new request from the current outstanding quantity.<br>• **Domain:** `LowerRequested` throws when asked to raise.<br>• Cancel's "received" check uses request history, not the current pointer. | • An extra fully to purchase, received, reduced to 4 → its request lowered to 4, not cancelled.<br>• Store 4 + purchase 6, reduced to 5 → total requested 5.<br>• Rejected, reduced, re-requested → the new request equals the new outstanding quantity.<br>• Re-request then reduce → never raised. |
| **KXF-2** | **Stuck states and stale reads (H2, M1, M2, L1, L2).**<br>• Cancel and Reduce supersede the active order links of **every** request with that `SourceExtraId`, Rejected and Cancelled included.<br>• Create re-reads the order after the readiness lock.<br>• Produce returns 409 `Production.ExtrasOutstanding` while an Approved extra has an open request or PO (new code in both resx files).<br>• Plan close checks pending extras after the lock.<br>• The order-cancel cascade is not scoped. | • Rejected → cancel extra → plan re-request → the order reaches Ready.<br>• A create in parallel with Produce: never a pending extra on a Produced order.<br>• A manual Draft order with an open extra request → Produce 409. |
| **KXF-3** | **Approver view and hygiene (H3, M5, L3, L4, L6–L9, and the date-bound Finance proof).**<br>• Value visible to `Costing.View` **or** `Extras.Approve` (extras endpoints only).<br>• Approve validator.<br>• Shortage error: Arabic name plus KXR, the doc comment fixed, lines ordered with recipe lines first.<br>• The lock checker rule for `ExtraLock`.<br>• The badge excludes the caller's own requests.<br>• The CLAUDE.md wording.<br>• The CSV truncation row.<br>• A follow-up migration: `Down` with the right filter, plus the FK `ProductionExtras.KitchenId` → `Kitchens`.<br>• Make `fin11 8` independent of the date. | • A FinanceManager without `Costing.View` sees `estimatedValue`; a Cook still doesn't.<br>• A 600-character note → 400.<br>• The FK migration applies on fresh, upgrade and dev.<br>• The full suite is **378/378**. |

**Merge gate:** KXF-1 to KXF-3 are green on both proof databases and on dev, the R4 R1 comparison is still byte-identical, and CI is green.

The Claude Code prompt that runs these sessions is in `KITCHEN-EXTRAS-FIX-PROMPT.md`.
