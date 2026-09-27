# Plan: beneficiary distribution by warehouse + supplier/donor (DS)

## 1. The change

**Owner request:** "When I distribute to beneficiaries, I need to distribute by the vendor or donor that supplied the goods: by warehouse **and** supplier."

**Decisions (owner, 2026-09-25):**

| Decision | Answer |
|---|---|
| Is choosing a source mandatory? | **Optional.** Empty keeps today's behaviour: oldest-expiry-first (FEFO) across every source in the warehouse. |
| Stock with no supplier (positive adjustments or stock counts put it into the unattributed batch, `SupplierId = null`) | Offer it as a special source: **"مخزون الجمعية (بدون مورد)"** ("the association's stock, no supplier"). |
| Scope | **Beneficiary distributions only.** Kitchen issues, transfers, returns and reports are unchanged. |

**Why it fits the existing model** (checked in the API source):
- Every stock row points to a `ProductBatch`, and **`ProductBatch.SupplierId` already records who supplied it**. Tracked batches take it from their first receipt (INV-FIX-7/R12).
- Untracked products get one implicit batch **per (product, supplier, unit value)** (`BatchResolver.FindImplicitBatchAsync`).
- Transfers move batches, so the supplier travels with the goods to other warehouses.
- Positive adjustments go into the unattributed batch (`supplierId: null`).

So "distribute from supplier X in warehouse W" is exactly **FEFO restricted to batches where `SupplierId == X`**. No stock remodelling is needed. The same filter is already used for supplier returns (`ReturnItems.cs:129,151`).

---

## 2. API: session DS-A (`accosiation_api`, branch `web-support-b1`, after B1.3)

No new permissions: the catalog stays 153 and every role count is unchanged.

### 2.1 Domain and persistence

| # | Change |
|---|---|
| **A1** | New enum `DistributionSource : byte { Any = 0, Supplier = 1, Association = 2 }` in `Inventory.Domain/Enums`. |
| **A2** | `Distribution` gains `DistributionSource Source` and `Guid? SourceSupplierId`. `Create(...)` and `UpdateHeader(...)` take both. **Invariant:** `Source == Supplier` ⇔ `SourceSupplierId != null`; otherwise it is null (the domain throws, like the existing guards). |
| **A3** | EF configuration: `Source` uses `HasConversion<byte>()` (same as `Status`) with default `0`; add an index on `SourceSupplierId`. Migration `DSDistributionSource`: existing rows become `Source = Any`, so their behaviour doesn't change. |

### 2.2 Contracts (additive)

| # | Change |
|---|---|
| **A4** | `CreateDistributionCommand` and `UpdateDistributionHeaderCommand` (and their request bodies) gain `string? Source` (default `"Any"`) and `Guid? SupplierId`. `DistributionSummary` and `DistributionDetail` gain `string Source` and `Guid? SourceSupplierId`, **appended last**. |
| **A5** | New read: `GET /api/inventory/distributions/sources?warehouseId=`, gated `Inventory.Distributions.View`.<br>• Returns `[{ source: "Supplier" \| "Association", supplierId?, nameAr, supplierType?, availableQuantity, productCount }]`: only sources with stock > 0 in that warehouse, suppliers first by name, Association last.<br>• Names come from `ISupplierDirectory.GetAsync` (Suppliers.Contracts, already referenced).<br>• Runs `WarehouseScopeGuard.EnsureWarehouseInScopeAsync` first. |
| **A6** | New read: `GET /api/inventory/distributions/available-stock?warehouseId&source&supplierId&productId?`, gated `Inventory.Distributions.View`.<br>• Returns batch-level rows `[{ productId, batchId, batchNumber, expiryDate, quantity }]` for stock > 0 in that warehouse, filtered by the source rule (§2.3), ordered by FEFO.<br>• The client sums them per product for the line picker, and uses the rows as the override-batch options.<br>• Same scope guard. |

### 2.3 The source rule, applied everywhere a batch is chosen

One helper, `DistributionSourceFilter.Apply(IQueryable<(Stock s, ProductBatch b)>, Distribution d)`:
- `Any` → no filter;
- `Supplier` → `b.SupplierId == d.SourceSupplierId`;
- `Association` → `b.SupplierId == null`.

| # | Where | Behaviour |
|---|---|---|
| **A7** | `CreateDistribution` / `UpdateDistributionHeader` validators | `Source` must parse with `EnumInput.TryParseDefined<DistributionSource>`. `Supplier` requires `SupplierId`, which must exist in `ISupplierDirectory` and be **active**. `Any`/`Association` require `SupplierId == null`. All return 400 field errors. |
| **A8** | `AddDistributionItem` FEFO path (`AddDistributionItem.cs:122`) | Candidates pass through the source filter. If there isn't enough: when `Source != Any`, return the new **409 `Distribution.InsufficientStockFromSource`**; otherwise keep the existing `InsufficientStock`. |
| **A9** | `AddDistributionItem` override path (`:103-118`) | The override batch must match the source, otherwise **409 `Distribution.OverrideBatchNotFromSource`**. |
| **A10** | `ConfirmDistribution` re-allocation (INV-FIX-7/R2 block, `:179-210`) | Candidates pass through the same filter. Overridden lines are re-checked against the source and return the same 409. |
| **A11** | **Header change re-allocates.** When a Draft's **warehouse or source** changes and it already has lines, re-run the allocation of non-overridden lines immediately, so the drawer never shows batches from the old source. Extract the confirm-time grouping logic (per product and need, split back across lines) into `DistributionReallocator.ReallocateAsync(db, distribution, asOf, ct)`, used by both Confirm and UpdateHeader, so it isn't duplicated. If an overridden line conflicts with the new source → 409 `OverrideBatchNotFromSource`, and the header is unchanged (one transaction). If there isn't enough stock from the new source → 409 `InsufficientStockFromSource`, unchanged. |
| **A12** | Errors + resx (ar/en) | `Distribution.InsufficientStockFromSource`: "الكمية المتاحة من هذا المصدر في هذا المخزن غير كافية." `Distribution.OverrideBatchNotFromSource`: "الدفعة المختارة ليست من المصدر المحدد للصرف." `Distribution.SupplierNotFound`: reuse the Receiving code if one exists; otherwise add it. |
| **A13** | Unchanged | Kitchen issues, transfers, returns (a FromBeneficiary return still uses the original distribution line's batch), needs/entitlement and reports. The list's existing `supplierId` filter (line-batch based) stays as it is. |

### 2.4 Proofs (live, quoted in PROGRESS `## DS-A`)

**Setup** (KPROOF, UTF-8 files, never delete):
- Two suppliers, **KPROOF-DON-A** (donor) and **KPROOF-VEN-B** (vendor), both receive the same batch-tracked product P into SPLIT-WH. A's batch expires **earlier**.
- A positive adjustment of P creates association stock.

**Checks:**
1. **Sources:** `sources?warehouseId=SPLIT-WH` → A, B, Association, with quantities.
2. **Source = VEN-B:** add a line → only B's batch is used, **even though A's expires first**. Confirm → the ledger rows point to B's batch; A's stock is unchanged.
3. **Source = Any:** FEFO takes A's batch first, as today.
4. **Source = Association:** only the unattributed batch is used.
5. **Not enough from B** → 409 with the Arabic message.
6. **Override batch** from A under source B → 409.
7. **Header change** B → A on a Draft with lines → the lines' batches switch to A right away. A change that conflicts with an override → 409, and the header is unchanged.
8. **Validation:** `Source = Supplier` without `supplierId` → 400. `Source = Any` with a supplier → 400. An inactive supplier → 400.
9. **Migration:** existing distributions read back `source: "Any"`.
10. **Storekeeper** (SPLIT-WH): the sources and available-stock endpoints return 200. For a warehouse outside their scope → 404/403, matching the existing scope guard's code.
11. **Gates:** build `-warnaserror` and `format --verify-no-changes` clean; catalog 153; role counts unchanged; no new AMS0002 pragma; fresh-database bring-up on `ams_modular_fresh` with the new migration, then drop it.

Commit `DS-A: beneficiary distribution by supplier/donor source`. Don't push.

---

## 3. Web: session DS-W (`association_web`, after M9.5)

| # | Change |
|---|---|
| **W1** | **Models and client:** `data/inventory/models/distribution.model.ts` gets `source`/`sourceSupplierId` in summary and detail, plus `source`/`supplierId` on create and update. `DistributionsApiService` gains `sources(warehouseId)` and `availableStock({warehouseId, source, supplierId, productId?})`. |
| **W2** | **Create form** (`distributions-list`): Beneficiary → Warehouse (operable scope, as today) → **Source**, a radio group:<br>• "أي مصدر (الأقدم انتهاءً أولاً)" (any source, oldest expiry first), the default;<br>• "مورد / متبرع" (supplier / donor);<br>• "مخزون الجمعية (بدون مورد)" (association stock), shown only when the sources response has it.<br>Picking "مورد / متبرع" shows a supplier select from `sources(warehouseId)`, labelled "الاسم — النوع (المتاح: N)". Reload the sources when the warehouse changes, and clear an invalid choice. |
| **W3** | **Drawer header:** show "المصدر: …" (supplier name via `ReferenceStore.suppliers`, or the Arabic label). In Draft, the header edit allows changing warehouse or source, with the note "سيُعاد توزيع البنود على دفعات المصدر الجديد" (lines will be re-allocated to the new source's batches), then reload the detail. Show a server 409 through `ErrorDisplay`. |
| **W4** | **Add-line:** product options come from `availableStock(...)` summed per product, labelled "المنتج (المتاح من المصدر: N)" and respecting `allowsFractions` (G5). Override-batch options are the batch rows from the same call (batch number, expiry, quantity); without `Batches.OverrideAllocation` they are hidden, as today. |
| **W5** | **Lists and history:** add a "المصدر" (source) column to the distributions list and to the beneficiary drawer's distributions tab. |
| **W6** | **Prototype:** already updated to **v3.2** (`design/association-prototype.html`: the `dsts` list has a المصدر column, and the `dst` drawer has a source picker with available quantities, add-line from the source, and re-allocation on source change). Build the pages from it, same sections and Arabic copy. |

**Proofs** (live, **as the Storekeeper**, zero 403s and zero GUIDs, on the DS-A setup):
- create with source VEN-B → the line picker shows only B's available quantity → confirm → the stock page shows B's batch reduced;
- source "Any" behaves as before;
- the Association option appears only when unattributed stock exists;
- insufficient stock and a mismatched override show the Arabic 409;
- the header source change re-allocates visibly;
- lint and production build clean, responsive sweep of the touched pages, HR regression check.

Commit `DS-W: distribute by supplier/donor source`. Add a `## DS-W` entry to PROGRESS. Don't push.

**Release order:** `web-support-b1` (B1…B1.3 + DS-A) is merged first, then web `master` (M0.1…M9.5 + DS-W).
