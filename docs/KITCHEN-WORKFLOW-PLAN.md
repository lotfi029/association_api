# Plan: automated kitchen workflow, plan → production orders → materials → produce → ready meals (KW)

## 1. The change

**Owner request:** "When I plan to produce specific meals, the plan is available on the production orders screen. I select it and move it to production orders ('أوامر الإنتاج'). That also sends a request to inventory for the needed materials. When the materials are approved, the order moves on, and when I press 'انتاج' the planned meals move to ready meals ('الوجبات الجاهزة')."

**Decisions (owner, 2026-09-25):**

| Decision | Answer |
|---|---|
| Receiving | **The kitchen still confirms receipt** of the delivery, so shortages can still be recorded. |
| Request quantity | **Shortfall only**: the plan's requirement minus kitchen stock minus what's already in transit (today's logic). |
| Produce gate | **Only after the request is fully received.** |

**The workflow (`design/association-prototype.html` v3.2, view `kpo` and drawers `rel` / `kpo`):**

```
Plan (Draft/Approved)
  └─ «من خطة إنتاج» → «تحويل إلى أوامر إنتاج»  (POST /api/production-plans/{id}/release)
       ├─ one production order per plan line  → status AwaitingMaterials (بانتظار المواد)
       └─ material request for the shortfall   → Submitted to inventory automatically
            (no shortfall → no request, orders go straight to Ready)
Inventory: issue from the request → confirm   (existing, unchanged)
Kitchen:   receive the delivery (short with a reason if needed)   (existing, unchanged)
  └─ request Issued (or Closed with what was issued), no Pending delivery for it,
     and kitchen stock covers all of that request's open orders together
       → orders move to Ready (جاهز للإنتاج) automatically
Inventory rejects the request → orders become MaterialsRejected (المواد مرفوضة)
       → «إعادة طلب المواد» sends a new shortfall request, and the orders go back to AwaitingMaterials
Kitchen presses «إنتاج» (Ready only) → consumes stock (existing FEFO, all-or-nothing)
       → a MealBatch appears in «الوجبات الجاهزة» (existing)
When every live order of the plan is Produced → the plan is Closed automatically
```

Manual production orders (no plan) keep today's behaviour: **Draft → Produce**.

**What already exists in the API** (checked at `13cbf1a`):
- `GenerateProductionOrders`: one Draft order per plan line with no live order.
- `GenerateShortageRequest`: shortfall minus in-transit, one live request per plan (with a unique index).
- `MaterialRequest.SourcePlanId`.
- `KitchenDelivery.RequestId`.
- `ReceiveKitchenDelivery`.
- `RejectMaterialRequest`.
- `ProduceProductionOrder`, which creates the `MealBatch`.

KW **orchestrates** these; it doesn't rewrite them.

---

## 2. API: session KW-A (`accosiation_api`, branch `web-support-b1`, after DS-A)

No new permissions: the catalog stays 153 and every role count is unchanged.

### 2.1 Domain and persistence

| # | Change |
|---|---|
| **K1** | Add to `ProductionOrderStatus`: `AwaitingMaterials = 4`, `Ready = 5`, `MaterialsRejected = 6`. Existing `Draft = 1` stays for manual orders. |
| **K2** | `ProductionOrder` gains `Guid? MaterialRequestId`, with domain methods:<br>• `AwaitMaterials(Guid requestId)`<br>• `MarkReady()`, allowed from AwaitingMaterials only<br>• `MarkMaterialsRejected()`<br>• `Produce(...)`, now allowed from **Draft or Ready**<br>• `Cancel()`, allowed from Draft, AwaitingMaterials, Ready or MaterialsRejected<br>• line quantity edits allowed in the same four open states. |
| **K3** | Migration `KWProductionWorkflow`: the `MaterialRequestId` column (nullable, indexed). The existing live-order partial index already excludes only Cancelled, so it still holds. |

### 2.2 The release command

**K4.** `POST /api/production-plans/{id}/release` (`Kitchen.Plans.Approve`), handler `ReleaseProductionPlan`, in **one transaction** through `DomainEventDispatchDecorator`:
1. Load the plan and run the scope guard (`KitchenScopeGuard.EnsureKitchenWritableAsync`).
2. **Status:** a Draft plan is approved first, with the same checks as `ApproveProductionPlan` (at least one line). Closed → 409 `Plan.Closed`.
3. **Meals:** any inactive meal on a line without an order → 409 `Production.MealInactive`, the existing code.
4. **Orders:** the lines without a live order get orders, **reusing** `GenerateProductionOrders`' creation logic. Extract it into a shared `PlanOrderFactory`; don't duplicate it. None left → 409 `Plan.NothingToGenerate`.
5. **Request:**
   - If a live request (Draft, Submitted or PartiallyIssued) with `SourcePlanId` already exists, reuse it and submit it if it's still Draft.
   - Otherwise, compute the shortfall with the **same** code as `GenerateShortageRequest`. Extract `PlanShortageCalculator`, used by both.
   - If there is a shortfall, create the request (`SourcePlanId` = the plan) and **submit it in the same transaction**, using the same domain transition as `SubmitMaterialRequest`.
6. **Order status:** with a request, the new orders become `AwaitingMaterials` with `MaterialRequestId` set; without one they become `Ready`.
7. **Response:** `ReleasePlanResult(IReadOnlyList<Guid> OrderIds, Guid? MaterialRequestId, string? MaterialRequestNumber)`.

`generate-request` and `generate-orders` stay as they are for compatibility.

### 2.3 Readiness (one service, called from each place that can change it)

**K5.** `ProductionReadinessService.RefreshForRequestAsync(db, requestId, ct)` (Kitchen.Application, internal). For the request's open orders (`AwaitingMaterials` / `MaterialsRejected`):

| Situation | Result |
|---|---|
| Request `Rejected` | Every order becomes `MaterialsRejected`. |
| Request `Issued` or `Closed`, **and** no `Pending` delivery with that `RequestId`, **and** kitchen stock (non-expired, the same definition `Produce` uses) covers the **summed** lines of all that request's AwaitingMaterials/Ready orders | Every order becomes `Ready`. |
| Otherwise | No change. |

Call it inside the existing transactions of:

| Where | Why |
|---|---|
| `ReceiveKitchenDelivery` (when `delivery.RequestId` is set) | The normal path. |
| `CloseMaterialRequest` | The kitchen accepts what was issued. |
| `RejectMaterialRequest` | Orders become MaterialsRejected. |
| The inbox handler that updates the request's issued quantities from Inventory's issue-confirmed event | Only for the rejection case. Ready still waits for receipt, but it's cheap to call. |

It is **also re-run for every AwaitingMaterials order in the same kitchen whenever *any* delivery is received**. Stock can arrive through another request's delivery (the in-transit subtraction in the shortfall), so the plan's orders can become coverable that way too. The prototype shows exactly this: onions came in KDL_000022 for KMR_000013.

### 2.4 Other endpoints

| # | Change |
|---|---|
| **K6** | `POST /api/production-orders/re-request?materialRequestId=` (`Kitchen.Plans.Approve`), for orders in `MaterialsRejected` from a rejected request. Recompute the plan's shortfall. If there is one, create and submit a new request and move those orders back to `AwaitingMaterials` with the new id. Otherwise mark them `Ready`. |
| **K7** | `ProduceProductionOrder`:<br>• in `AwaitingMaterials` or `MaterialsRejected` → 409 **`Production.MaterialsNotReceived`** ("لم يُستلم طلب المواد بالكامل بعد.");<br>• `Draft` (manual) and `Ready` → today's logic;<br>• after a successful produce, if every non-cancelled order of the plan is Produced, **close the plan** (`ProductionPlan.Close()`, same transaction). |
| **K8** | `ProductionOrderSummary`/`Detail` gain `Guid? MaterialRequestId` and `string? MaterialRequestNumber` (appended). The status string now includes the new values. The list gains a `status` filter. The plan's `outputs` read shows the order statuses. |
| **K9** | Errors + resx (ar/en): `Production.MaterialsNotReceived`, `Plan.Closed` (if missing), `Production.NotRejected` (for re-request on the wrong state). |
| **K10** | Dashboard (optional, cheap): `ProductionOrdersReady` and `ProductionOrdersAwaitingMaterials` counts in `KitchenDashboard` (appended). |

### 2.5 Proofs (live, quoted in PROGRESS `## KW-A`, as the named roles)

1. **KitchenManager:** release an Approved plan whose shortfall is positive → N orders `AwaitingMaterials`, request `Submitted` with `SourcePlanId`, one transaction (psql).
2. **KitchenManager:** release a Draft plan → it is approved, then released.
3. A plan with **no shortfall** → orders `Ready`, no request.
4. **Produce** while `AwaitingMaterials` → 409 with the Arabic message.
5. **Storekeeper:** issue from the request → confirm. **KitchenManager:** receive the delivery → orders `Ready` (psql before and after).
6. The **cross-delivery** case: the plan's request is fully received, but one ingredient is still in another pending delivery. Orders stay `AwaitingMaterials`, then become `Ready` when that other delivery is received.
7. **Reject:** Storekeeper/InventoryManager rejects → orders `MaterialsRejected`. Re-request → new request `Submitted`, orders back to `AwaitingMaterials`.
8. **Close:** a partially issued request closed by the kitchen → `Ready` if the stock covers the orders, otherwise they stay.
9. **Produce each Ready order** → a MealBatch each. The last one **auto-closes the plan**.
10. A manual order (no plan) still goes Draft → Produce.
11. **Gates:** build `-warnaserror` and `format --verify-no-changes` clean; catalog 153; role counts unchanged; no new AMS0002 pragma; fresh-database bring-up with the migration, then drop it.

Commit `KW-A: plan release → materials → ready → produce workflow`. Don't push.

---

## 3. Web: session KW-W (`association_web`, after DS-W)

Build from **prototype v3.2** (`design/association-prototype.html`): the `kpo` view, the `rel` drawer, the `kpo` drawer and the `kpl` outputs tab.

| # | Change |
|---|---|
| **W1** | **Models and client:** `ProductionOrder*` gains `materialRequestId`/`materialRequestNumber` and the new statuses. `docStatusPill` covers `AwaitingMaterials` "بانتظار المواد" (warning), `Ready` "جاهز للإنتاج" (info) and `MaterialsRejected` "المواد مرفوضة" (danger). `ProductionPlansApiService.release(id)`. `ProductionOrdersApiService.reRequest(materialRequestId)`. |
| **W2** | **Production orders page:**<br>• header buttons "من خطة إنتاج" (`Kitchen.Plans.Approve`, primary) and "أمر يدوي" (`Production.Create`);<br>• three metrics (بانتظار المواد / جاهز للإنتاج / المواد مرفوضة);<br>• table columns: number, meal, servings, **plan**, **material request + its status**, production date, cost, status;<br>• a status filter;<br>• kitchen from the header scope. |
| **W3** | **"من خطة إنتاج" drawer:**<br>• lists the kitchen's plans (Approved, or Draft with lines) that still have lines without a live order;<br>• for each: its meals and the **shortfall that will be requested** (from `GET /{id}/requirements` minus in-transit, or show the requirements response), or "لا عجز — ستكون الأوامر «جاهز للإنتاج» مباشرة";<br>• a button "تحويل إلى أوامر إنتاج", or "اعتماد وتحويل…" for a Draft plan;<br>• after success: a toast with the order count and request number, then refresh the list. |
| **W4** | **Order drawer:**<br>• flow AwaitingMaterials → Ready → Produced for plan orders, Draft → Produced for manual ones;<br>• plan / request / delivery rows;<br>• the "بانتظار المواد" note;<br>• for MaterialsRejected, the rejection reason plus "إعادة طلب المواد";<br>• "إنتاج" enabled only for Draft or Ready (disabled with a tooltip otherwise);<br>• line edits in the open states;<br>• after produce, the link to the meal batch and a toast "انتقلت إلى الوجبات الجاهزة". |
| **W5** | **Plan drawer, outputs tab:** replace "توليد أوامر الإنتاج" with "تحويل إلى أوامر إنتاج" (same release call). Plan list description as in the prototype. |
| **W6** | **Badges:** a new `readyPo` source (Ready orders in scope) on the "أوامر الإنتاج" nav item. Invalidate it after a delivery receive, request close/reject, produce and release. Also invalidate `openReq` after release. |
| **W7** | **Refresh:** after receiving a delivery, invalidate the production orders so the Ready transition shows. The toast "أصبحت … جاهز للإنتاج" is shown when the refreshed list has new Ready orders. |

**Proofs:**
- **KitchenManager:** release → orders AwaitingMaterials, request submitted, produce disabled.
- **Storekeeper:** issue and confirm.
- **KitchenManager:** receive → orders Ready (badge updates) → produce → ready meals show the batch → the plan is closed automatically.
- Reject → MaterialsRejected → re-request.
- **Cook:** can produce Ready orders, but has no "من خطة إنتاج" button (no `Plans.Approve`).
- Zero 403s and zero GUIDs. Lint and production build clean, responsive sweep of the touched pages, HR regression check.

Commit `KW-W: plan release workflow (production orders)`. Add a `## KW-W` entry to PROGRESS. Don't push.

**Release order:** `web-support-b1` (… + DS-A + KW-A) is merged first, then web `master` (… + DS-W + KW-W).
