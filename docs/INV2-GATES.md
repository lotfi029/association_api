<!-- INV2-S0: extracted by a read-only Explore agent from the old handlers (master @ 4975cf1). The S2/S3 port checklist; S2/S3 tick each gate in INV2-CONTEXT §5. -->

# Port checklist: old inventory document handlers

Paths below are short forms:
- `F/` = `/home/user/association_api/src/Modules/Inventory/Inventory.Application/Features/`
- `I/` = `/home/user/association_api/src/Modules/Inventory/Inventory.Infrastructure/`

Error codes come from `Inventory.Domain/Errors/*.cs`. The HTTP status is from the factory: NotFound=404, Conflict=409, BadRequest=400, Forbidden=403.

**Two forms of the scope guard.** Every handler checks warehouse scope through one of these:
- **G4** = `WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, ctx, warehouseId, ct)`. It has no permission argument, so the inventory permission is assumed held. These routes are gated by `RequirePermission(Inventory.X)` only.
- **G5(P)** = the RV3 overload with `currentUser` and inventory permission P. These routes are gated by `RequireAnyPermission(Inventory.X, Kitchen.Store.Operate)`. The kitchen permission only counts on the kitchen side of a kitchen store.

Both forms can fail with:
- `Warehouse.NotFound` (404)
- `Warehouse.InventoryPermissionRequired` (403)
- `Warehouse.ManagedFromOtherModule` (403). This one reads the `KitchenStoreManagedFrom` setting, default `Kitchen`.

**Line-edit concurrency.** Every Draft header (receipt, distribution, return, transfer, adjustment, kitchen issue) has an `xmin` row version. Every line add, update or remove calls `header.MarkLinesChanged()` (INV-FIX-1/H9) to bump it. A Confirm, Cancel, Dispatch or Receive that races a line edit then gets a concurrency conflict.

---

## 1. Receiving (`F/Receiving/`)

### CreateStockReceipt (CreateStockReceipt.cs)
- Validator L22-26: SupplierId, WarehouseId and ContributionKindId are required. Ref ≤100, Notes ≤500.
- L40: G5(`Receipts.Create`) on command.WarehouseId.
- L47: SE-A1 (E3/N4) `KitchenStoreSeason.ResolveAsync(..., required:true)`. A kitchen store with no Active season → `Season.NoActiveSeason` (409). A main warehouse → null.
- L55: supplier existence via `ISupplierDirectory.GetAsync` → `Receipt.SupplierNotFound` (400). Only existence is checked, not active.
- L60: ContributionKind exists → `Receipt.ContributionKindNotFound` (400).
- L68: INV-FIX-5/M8 `kind.IsActive` → `Receipt.ContributionKindInactive` (400).
- L73: `kind.RoutesToInventory` → `Receipt.KindDoesNotRouteToInventory` (409).
- L80-88: KS-A2 (P9). If a PurchaseOrderId is given, the PO must have the same warehouse and supplier and be Sent or PartiallyReceived → `Receipt.PurchaseOrderMismatch` (409).
- L91: `DocumentNumbering.NextAsync("rcv_number_seq","RCV",6)` → `RCV_000001`.
- L92: ReceivedByEmployeeId = the current user.
- L104-105: `LinkPurchaseOrder(poId)` and `StampSeason(season)`. Then the receipt is added and saved.

### UpdateStockReceiptHeader (UpdateStockReceiptHeader.cs)
- L37: load → `Receipt.NotFound` (404).
- L43: G5(`Receipts.Update`) on the OLD warehouse.
- L49: Status must be Draft → `Receipt.NotDraft` (409).
- L55: FIX-1 (A7). A receipt linked to a PO cannot change warehouse or supplier → `Receipt.PurchaseOrderMismatch` (409).
- L62: if the warehouse changes, G5(`Receipts.Update`) on the NEW warehouse too.
- L73: supplier exists → `Receipt.SupplierNotFound`.
- L78/87/92: the kind is checked again: NotFound, then Inactive (INV-FIX-5/M8), then not routing to inventory. Same codes as Create.
- L99-107: SE-A1 (N4). If the warehouse changed, the season is resolved again (required) → `Season.NoActiveSeason`, then `StampSeason`.
- L110: `UpdateHeader(...)`, then save.

### StockReceiptItems.cs: Add / Update / Remove
**Add (L43-125)**
- Validator L23-30: Qty > 0, BatchNumber ≤50. UnitValue has at most 2 decimals (INV-FIX-2/C5(d)).
- L45 → `Receipt.NotFound`. L51 G5(`Receipts.Update`). L57 → `Receipt.NotDraft`.
- L62: product exists → `Receipt.ProductNotFound` (400). Product IsActive is **not** checked.
- L69-77: INV-FIX-5/M8. If the UoM does not allow fractions, the quantity must be whole → `Receipt.QuantityMustBeInteger` (400). This is inline, not QuantityRules.
- L86-100: for a batch-tracked product (INV-FIX-7/R6):
  - A BatchNumber is required, plus an expiry path (ExpiryDate, or the product's ShelfLifeDays) → `Receipt.BatchNumberRequired` (400).
  - INV-FIX-7/R12: BatchNumber `"(none)"` (`ProductBatch.UntrackedBatchNumber`) → `Receipt.ReservedBatchNumber` (400).
  - The expiry is never derived and stored on the line.
- L104: LR `LendableReceiptLines.Check`.
- L118: `SetSerialNumbers` only if the product is lendable.
- L122: `MarkLinesChanged` (INV-FIX-1/H9).

**Update (L144-222)**
- Same checks as Add: ItemNotFound (`Receipt.ItemNotFound` 404), NotFound, G5(`Receipts.Update`), NotDraft, fractions (L173), batch rules (L186-198), lendable (L203).
- Difference: if the product is null, these checks are skipped silently.
- L210: `item.Update`. L216: serials. L219: MarkLinesChanged.

**Remove (L236-266)**
- ItemNotFound → NotFound → G5(`Receipts.Update`) → NotDraft.
- Hard delete. L263: MarkLinesChanged.

**`LendableReceiptLines.Check` (L271-296)**, applies only when the product is lendable:
- Quantity must be whole and ≤ `MaxUnitsPerLine` = 500 → `Receipt.QuantityMustBeInteger`.
- If serials are given: count == qty, each non-blank and ≤100 chars after trimming, distinct ignoring case → `Receipt.SerialCountMismatch` (400).

### ConfirmStockReceipt (ConfirmStockReceipt.cs)
- L42 → `Receipt.NotFound`. L48 G5(`Receipts.Confirm`). L54 → `Receipt.NotDraft`.
- L59: no items → `Receipt.NoItems` (409).
- L65: kind exists → `Receipt.ContributionKindNotFound`. L71: RoutesToInventory → `Receipt.KindDoesNotRouteToInventory`.
  - kind.IsActive is NOT re-checked at confirm.
- L78-87: FIX-1 (A7). The linked PO is re-checked: same warehouse and supplier, status Sent or PartiallyReceived → `Receipt.PurchaseOrderMismatch`.
- **Not re-checked at confirm:** supplier exists or active, warehouse active, product active, season.
- L94: LR-FIX-1 (D7) `LendableStockGap.AnyLendableAsync(productIds)`. This takes **FOR SHARE on the product rows**, sorted by id. The return value is ignored here; the call is only for the lock.
- Per item (L96-142):
  - L98: product → `Receipt.ProductNotFound`.
  - L104: `LendableReceiptLines.Check` again (a product may have become lendable since the line was added).
  - L111-124: batch.
    - Tracked → `GetOrCreateReceivedBatchAsync` (L226).
    - Untracked → `BatchResolver.GetOrCreateImplicitBatchAsync(product, receipt.SupplierId, item.UnitValue)`.
  - L126: `StockEngine.IncrementAsync(+qty)` at receipt.WarehouseId and the batch.
  - L128: `StockTransactionWriter.Record(+qty, Receipt, "StockReceipt", receipt.Id)`.
  - L134-141: if the product is lendable → `CreateUnitsAsync` (L170):
    - L173: a kitchen-store warehouse → `Lending.NotMainWarehouse` (409).
    - Then one unit per quantity: `LendableUnitWriter.NextUnitNumberAsync` (seq `ast_seq`, prefix `AST`, width 6).
    - `LendableUnit.Create(number, product, batch, batch.SupplierId, warehouse, serial[i], Condition New, receipt.ReceiptDate, item.UnitValue ?? batch.UnitValue, sourceReceiptId)`.
    - `LendableUnitWriter.CreateAsync` with a Received event (DocumentType "Receipt", DocumentId, DocumentNumber). A duplicate serial → `LendableUnit.SerialTaken` (409).
- L144: `receipt.Confirm(employeeId)`.
- L154: INV-FIX-3/B6/D3 Outbox **`StockReceived`**(Guid v7, now, ReceiptId, WarehouseId, SupplierId, ContributionKindId). One event per receipt.
- L158-161: KS-A2 `PurchaseOrderReceiving.ApplyAsync(+1)`. If a PO comes back → `PublishReceivedAsync` (see helpers).
- L164: Finance F6 (O5) `VendorReceiptEvents.ConfirmedAsync`.
- L166: save.

**`GetOrCreateReceivedBatchAsync` (L226-267)**
- Match on (ProductId, BatchNumber, IsActive).
- If an existing batch is found (INV-FIX-2/C5(e), INV-FIX-7/R12), `Batch.AttributesConflict` (409) when any of these holds:
  - Expiry conflict: both values non-null and different.
  - UnitValue conflict: both values non-null and different.
  - Supplier differs (`existing.SupplierId != receipt.SupplierId`). This is always checked.
- A null on either side inherits the other value; nothing is overwritten.
- If no batch exists:
  - Expiry = item.ExpiryDate, else ReceiptDate + ShelfLifeDays (INV-FIX-7/R6, new batches only).
  - `ProductBatch.Create(product, batchNo, expiry, null, receipt.SupplierId, receipt.Id, item.UnitValue)`.
  - Then an immediate `SaveChangesAsync`. Unlike BatchResolver, there is **no savepoint and no 23505 retry**.

### CancelStockReceipt (CancelStockReceipt.cs)
- Validator L22: Reason is required, ≤500.
- L38 → `Receipt.NotFound`. L44 G5(`Receipts.Cancel`).
- **Draft branch** L51-61 (FIX-4/M1): `receipt.Cancel(user, reason)` and save. No stock or PO effect, no events.
- L63: status must be Confirmed → `Receipt.NotConfirmed` (409).
- L69: FIX-1 (R1). A linked PO that is ClosedShort → `PurchaseOrder.ClosedShortLocked` (409).
- L75: original transactions = SourceDocumentType "StockReceipt", SourceDocumentId = receipt.Id, Type Receipt.
- L79-90: "**already moved on**" pre-check per transaction: Stock(product, warehouse, batch) < txn.Quantity → `Receipt.AlreadyMovedOn` (409).
- L98-103: LR (R4) units with SourceReceiptId = receipt and not Voided. Any unit that is not Available, or has TimesLent > 0, or is in a different warehouse → `LendableUnit.ReceiptUnitsInUse` (409).
- L109-110: LR-FIX-1/2 `AnyLendableAsync` (FOR SHARE on the products).
- L112-128: per lendable group (product, warehouse, batch):
  - Raw `SELECT Quantity FROM inv.Stock ... FOR UPDATE`.
  - counted = `UnitReads.CountedInStock(...)`.
  - If `stock - sum(group) < counted - voidedHere` → `LendableUnit.ReceiptUnitsInUse`.
- L130-143: each unit → `LendableUnitWriter.ChangeAsync(expected Available → Voided, SetWarehouse null)`. Voided event, note "إلغاء إيصال الاستلام", DocumentType "Receipt". This writer does FOR UPDATE plus a status compare-and-set.
- L145-156: per transaction, `StockEngine.TryDecrementAsync(qty)`. A failure (backstop) → `Receipt.AlreadyMovedOn`. Then `StockTransactionWriter.Reverse` (Type Reversal, -qty, ReversesId).
- L159-164: KS-A2 `PurchaseOrderReceiving.ApplyAsync(-1)` → `PublishReceivedAsync` (FIX-1 C4).
- L166: `receipt.Cancel(employeeId, reason)`. A blank reason → `Domain.ValueRequired`.
- L174: `VendorReceiptEvents.CancelledAsync`. Save.

### VendorReceiptEvents.cs
- `ConfirmedAsync` L23-46:
  - Only when the supplier's `SupplierType == "Vendor"` (L57).
  - kitchenId = warehouse.KitchenId ?? PO.SourceKitchenId.
  - seasonId = receipt.SeasonId ?? PO.SeasonId.
  - total = round2(Σ qty×UnitValue over lines that have a UnitValue), midpoint AwayFromZero.
  - Outbox **`VendorReceiptConfirmed`**(id, now, ReceiptId, ReceiptNumber, ReceiptDate, SupplierId, WarehouseId, kitchenId, PurchaseOrderId, seasonId (null when kitchenId is null), total, valuedCount, unvaluedCount).
- `CancelledAsync` L49-55: Vendor only. Outbox **`VendorReceiptCancelled`**(id, now, ReceiptId, ReceiptNumber, reason).

---

## 2. Distribution (`F/Distribution/`)

All of these use **G4**. The routes use `RequirePermission(Distributions.Create/Update/Confirm/Cancel/AttachProof)`.

### CreateDistribution (CreateDistribution.cs)
- Validator L22-35 (DS-A A7), all 400 field errors:
  - Source must be Any, Supplier or Association (blank means Any).
  - SupplierId is required iff Source = Supplier, and must be null otherwise.
  - SupplierId must be active via `DistributionSourceRules.IsActiveSupplierAsync`.
- L48: G4 on command.WarehouseId.
- L55: KS-A1 (S4). A kitchen-store warehouse → `Distribution.WarehouseIsKitchenStore` (400).
- L62: BS-A4 `FamilyLinkGuard.CheckAsync`. This takes a **shared advisory xact lock** on the family, then reads it → `Distribution.BeneficiaryNotFound` (400) or `Distribution.BeneficiaryInactive` (409).
- L70: numbering `dst_number_seq`, prefix `DST`, width 6. IssuedBy = the current user.
- L72-76: `Distribution.Create(..., source, supplierId only if Supplier)`. Save.

### UpdateDistributionHeader (UpdateDistributionHeader.cs)
- Validator: same as Create.
- L53 → `Distribution.NotFound` (404). L59 G4 on the old warehouse. L65 → `Distribution.NotDraft` (409).
- L70: if the warehouse changes, G4 on the new one.
- L80: the new warehouse is a kitchen store → `Distribution.WarehouseIsKitchenStore`.
- L87-96: if the family changed, `FamilyLinkGuard` → BeneficiaryNotFound or BeneficiaryInactive.
- L100: reallocate = warehouse, source or source supplier changed.
- L104: `UpdateHeader`.
- L111-124 (DS-A A11): if reallocating and there are lines → `DistributionReallocator.ReallocateAsync(asOf = Today)`. A failure returns it, and the decorator rolls back. Then `MarkLinesChanged`. Save.

### AddDistributionItem (AddDistributionItem.cs)
- Validator: Qty > 0.
- L44 NotFound. L50 G4. L56 NotDraft.
- L61: product → `Distribution.ProductNotFound` (400). IsActive is deferred to Confirm.
- L68: LR (D12) lendable → `Product.IsLendable` (400).
- L73-81: fractions → `Distribution.QuantityMustBeInteger` (400).
- L83: asOf = `OrganizationCalendar.Today`.
- **Override path** L86-116:
  - Needs the `Batches.OverrideAllocation` permission → `Distribution.OverrideAllocationNotPermitted` (403).
  - The batch must exist for this product → `Distribution.BatchNotFound` (400).
  - DS-A (A9) `DistributionSourceFilter.Matches` → `Distribution.OverrideBatchNotFromSource` (409).
  - Creates one line with `isBatchOverridden:true`. Stock and expiry are **not** checked here.
- **FEFO path** L117-142 (DS-A A8):
  - Candidates are Stock rows with qty > 0 in the warehouse, joined to `DistributionSourceFilter.Apply(batches)`.
  - `BatchAllocator.Allocate`. Insufficient → `Distribution.InsufficientStock` when Source = Any, else `Distribution.InsufficientStockFromSource` (409).
  - Creates N lines.
- L145: MarkLinesChanged.

### RemoveDistributionItem (RemoveDistributionItem.cs)
- L25 → `Distribution.ItemNotFound` (404). L31 NotFound. L37 G4. L43 NotDraft.
- Hard delete. L50 MarkLinesChanged.

### ConfirmDistribution (ConfirmDistribution.cs)
- L45 NotFound. L51 G4. L57 NotDraft. L63 → `Distribution.NoItems` (409).
- L69: LR-FIX-1 (D12) `AnyLendableAsync` (FOR SHARE) is true → `Product.IsLendable`.
- L77-87, gate #1: beneficiary through `IFamilyDirectory` (no advisory lock here) → BeneficiaryNotFound or `Distribution.BeneficiaryInactive`.
- L90-95, gate #2: every product active → `Distribution.ProductInactive` (409).
- L98-102, gate #3: warehouse exists and IsActive → `Distribution.WarehouseInactive` (409).
  - The kitchen-store rule (S4) is **not** re-checked here.
- L105-109, gate #7: DistributionDate > Today → `Distribution.DateInFuture` (400).
- L112-116, gate #8: setting `RequireDistributionProof` (default false) is on and ProofFileId is null → `Distribution.ProofRequired` (409).
- L121: INV-FIX-7/R2 `DistributionReallocator.ReallocateAsync(asOf = DistributionDate)`.
- L132-156, gates #4/#5 per (product, batch) group:
  - Batch exists → `Distribution.BatchNotFound`.
  - Expiry < DistributionDate → `Distribution.BatchExpired` (409).
  - Σ requested > Stock → `Distribution.InsufficientStock`.
- L161-172: per item `TryDecrementAsync(qty)`. A failure → `Distribution.InsufficientStock`. Then `Record(-qty, Distribution, "Distribution", id)`.
- L174: `distribution.Confirm()`. No outbox event. Save.

### DistributionReallocator (DistributionReallocator.cs, ReallocateAsync L38)
- L42-53: if any line is overridden and Source ≠ Any, every overridden batch's SupplierId must match the source → `Distribution.OverrideBatchNotFromSource`.
- L55-74 (FIX-3 C2): overridden batches are read from Stock (`ApplyWarehouseScope`) in the distribution's warehouse.
  - Not present, or expiry < asOf → `Distribution.OverrideBatchNotInWarehouse` (409).
  - Σ held < Σ overridden quantity → `Distribution.OverrideBatchInsufficient` (409).
- L76-119: for each product among the non-overridden lines:
  - Candidates are scoped Stock rows with qty > 0, joined to SourceFilter batches.
  - Each overridden line's consumption is subtracted from its own batch first.
  - `BatchAllocator.Allocate(total, asOf)`. Insufficient → `Distribution.InsufficientStockForReallocation(productId, shortfall)` (409) when Source = Any, else `InsufficientStockFromSource`.
  - RemoveRange the old lines, AddRange the new ones, and update the `items` list in place.

### DistributionSourceFilter (L14-30)
- `Apply`: Supplier → `b.SupplierId == supplierId`. Association → `SupplierId == null`. Any → no filter.
- `Matches(batchSupplierId, source, supplierId)`: the same rule for a single batch.

### DistributionSourceRules (L11-22)
- `IsValid`: blank, or a defined enum value (case-insensitive via EnumInput).
- `Parse`: defaults to Any.
- `IsSupplier`.
- `IsActiveSupplierAsync`: `ISupplierDirectory`, the supplier exists and IsActive.

### DistributionProof (DistributionProof.cs)
**Upload (L39-117)**
- Validator: extension must be .jpg, .jpeg, .png or .pdf.
- L41 NotFound. L47 G4.
- L58: INV-FIX-1/H8 Draft only → NotDraft.
- L67-71: H8, the previous proof file → `MarkRemoved()`.
- L77: RV2 (X-L1) `FileSignatures.Matches` (magic bytes) → `Distribution.ProofContentMismatch` (400).
- L84: `IFileStorage.WriteTempAsync("Inventory","Distribution",id,ext)`.
- `DistributionProofFile.Create(..., sha256, uploader)`, then `AttachProof`.
- Save; on success → `fileStorage.Commit`, otherwise → `DeleteAsync(pending)`.

**Remove (L129-162)**
- NotFound, G4, H8 NotDraft.
- No proof → `Distribution.NoProof` (409).
- File `MarkRemoved` (metadata only), then `RemoveProof()`.

### CancelDistribution (CancelDistribution.cs)
- Validator: Reason is required, ≤500.
- L37: RV3 (INV-F8) raw `SELECT Id FROM inv.Distributions WHERE Id=... FOR UPDATE` **before** reading. ConfirmReturn takes the same lock.
- L40 NotFound. L46 G4.
- **Draft branch** L54-64 (RV3 INV-F6): `Cancel(reason)` and save. No stock effect.
- L66: status must be Confirmed → `Distribution.NotConfirmed` (409).
- L75-83: RV3 (INV-F1). Any return with SourceDistributionId = this one that is Confirmed, or Draft with lines → `Distribution.HasReturns` (409).
- L85: originals = "Distribution" transactions of Type Distribution.
- L91: LR-FIX-2 (D7) `AnyLendableAsync` over the non-zero transactions → `Product.IsLendable`.
- L99-103: `IncrementAsync(-txn.Quantity)`, a positive amount back to the original batch. Then `Reverse`.
  - There is no "already moved on" check (this is an increment).
- L105: `Cancel(reason)` → `Domain.ValueRequired` if the reason is blank. Save.

---

## 3. Returns (`F/Returns/`, all G4; routes use Returns.Create/Confirm/Cancel)

### CreateReturn (CreateReturn.cs)
- Validator L27-32: Direction is a defined `ReturnDirection` (INV-FIX-1/H5, INV-FIX-4/M4 EnumInput). Reason is required, ≤500.
- L58: G4 on command.WarehouseId.
- L68: parse the direction → `Error.Unexpected` (defensive).
- **FromBeneficiary** L73-94:
  - SupplierId given → `Return.PartyMismatch` (400).
  - FamilyId null → `Return.BeneficiaryNotFound` (400).
  - `FamilyLinkGuard.CheckAsync` (advisory shared lock) → BeneficiaryNotFound or `Return.BeneficiaryInactive` (409).
- **ToSupplier** L95-108:
  - FamilyId or SourceDistributionId given → `Return.PartyMismatch`.
  - Supplier missing or not found in the directory → `Return.SupplierNotFound` (400). Active is not checked.
- L110-117 → `ValidateSourceDistributionAsync` (L140), all failures → `Return.SourceDistributionInvalid` (409):
  - The distribution exists.
  - `EnsureWarehouseInScopeAsync` (view scope) on the distribution's warehouse.
  - Status is Confirmed, same FamilyId, same WarehouseId.
- L119: numbering `ret_number_seq`, prefix `RET`, width 6. PerformedBy = the current user. Save.

### ReturnItems.cs: Add (L37-204) / Remove (L216-246)
**Add**
- L39 → `Return.NotFound`. L45 G4. L51 → `Return.NotDraft`.
- L56: product → `Return.ProductNotFound` (400).
- L63: LR (D12) lendable → `Product.IsLendable`. Applies in both directions.
- L69: RV3 (INV-F5) `QuantityRules.IsAllowedAsync` → `Return.QuantityMustBeInteger` (400).
- **FromBeneficiary** L79-147 (INV-FIX-7/R7):
  - No SourceDistributionId → `Return.BatchNotFound`.
  - `ReturnableBatchResolver.GetReturnableBatchesAsync`.
  - Explicit BatchId: must be in the returnable set with Remaining ≥ qty → `Return.ExceedsDistributedQuantity` (409).
  - Otherwise auto-split from the most recently issued batch first (`LastIssuedAtUtc` desc). Any remainder → ExceedsDistributedQuantity.
- **ToSupplier, explicit batch** L149-173 (INV-FIX-2/C5(a)): the batch must belong to this product AND `SupplierId == return.SupplierId` → `Return.BatchNotFound`. Stock is not checked here.
- **ToSupplier, FEFO** L178-190: Stock rows with qty > 0 whose batch.SupplierId == return.SupplierId → `BatchAllocator` → `Return.InsufficientStock` (409).
- Every path calls MarkLinesChanged (L104/144/170/201).

**Remove**
- `Return.ItemNotFound` → NotFound → G4 → NotDraft. Hard delete. MarkLinesChanged.

### ConfirmReturn (ConfirmReturn.cs)
- L31 NotFound. L37 G4. L43 NotDraft. L49 → `Return.NoItems`.
- L55: LR-FIX-1 `AnyLendableAsync` → `Product.IsLendable`.
- FromBeneficiary L60-115:
  - L71: no source → `Return.SourceNotConfirmed` (409, RV3 INV-F1).
  - L76: INV-FIX-7/R13 **`SELECT ... FROM inv.Distributions WHERE Id=src FOR UPDATE`**, lock first, then read.
  - L82-89: source status must be Confirmed → `Return.SourceNotConfirmed`.
  - L94-114: RV3 (INV-F1) cap per (product, batch) of the source: issued − already Confirmed returns. If returned + this return > issued → `Return.ExceedsDistributedQuantity`.
  - Beneficiary active, product active and warehouse active are **not** re-checked.
- L120-139, per item:
  - FromBeneficiary → `IncrementAsync(+qty)`.
  - ToSupplier → `TryDecrementAsync(qty)`, failure → `Return.InsufficientStock`. There is no pre-check or batch-supplier re-check.
  - `Record(±qty, Return, "StockReturn", id)`: + for FromBeneficiary, − for ToSupplier.
- L141: `Confirm(employeeId)`. Save. No events.

### CancelReturn (CancelReturn.cs)
- Validator: Reason is required.
- L36 NotFound. L42 G4.
- **Draft branch** L50-60 (RV3 INV-F6): `Cancel(user, reason)`. This is what unblocks a later distribution cancel.
- L62 → `Return.NotConfirmed` (409).
- L67: originals = "StockReturn" transactions of Type Return.
- L72: LR-FIX-2 `AnyLendableAsync` → `Product.IsLendable`.
- L77-89: "already moved on" pre-check, positive transactions only (FromBeneficiary): Stock < qty → `Return.InsufficientStock` (not an AlreadyMovedOn code).
- L94-110:
  - Positive txn → `TryDecrementAsync`, failure → `Return.InsufficientStock`.
  - Negative txn → `IncrementAsync(-qty)`.
  - Then `Reverse`.
- L112: `Cancel(employeeId, reason)`. Save.

### ReturnableBatchResolver (I/ReturnableBatchResolver.cs L19-45)
- Issued per batch from DistributionItems of the source for this product (Sum, Max CreatedAtUtc).
- Minus the quantities of FromBeneficiary returns against that source whose status is **Draft OR Confirmed**.
- Note that ConfirmReturn's cap counts Confirmed returns only.
- Record `ReturnableBatch(BatchId, Issued, LastIssuedAtUtc, Remaining)`.

---

## 4. Transfers (`F/Transfers/`)
Create, Items, Dispatch and Cancel use G4 on the **source** warehouse. Receive uses G5(`Transfers.Receive`) on the **destination**.

### CreateTransfer (CreateTransfer.cs)
- L31: G4 on the source.
- L38: RV3 (INV-F14) source == destination → `Transfer.SameWarehouse` (400).
- L43: the destination exists → `Warehouse.NotFound` (404).
  - Destination scope and destination active are not checked. Source active is not checked either.
- L48: numbering `trf_number_seq`, prefix `TRF`, width 6. Save.

### TransferItems.cs: Add (L36-97) / Remove (L109-139)
**Add**
- L38 → `Transfer.NotFound`. L44 G4(source). L50 → `Transfer.NotDraft`.
- L55: product → `Transfer.ProductNotFound` (400).
- L62: LR (D12/O1) lendable → `Product.IsLendable`.
- L68: RV3 (INV-F5) QuantityRules → `Transfer.QuantityMustBeInteger` (400).
- L73-83: FEFO over source Stock with qty > 0. There is no source filter and no override → `Transfer.InsufficientStock` (409).
- L94: MarkLinesChanged.

**Remove**
- `Transfer.ItemNotFound` → NotFound → G4 → NotDraft. Hard delete. MarkLinesChanged.

### DispatchTransfer (DispatchTransfer.cs)
- L31 NotFound. L37 G4(source). L43 NotDraft. L49 → `Transfer.NoItems`.
- L55: LR-FIX-1 `AnyLendableAsync` → `Product.IsLendable`.
- FEFO is **not** re-run and expiry is **not** re-checked at dispatch. The add-time batches are used as-is.
- L65-76: per item `TryDecrementAsync(DispatchedQuantity)` at the source → `Transfer.InsufficientStock`. Then `Record(-qty, Transfer, "StockTransfer", id)` at the source.
- L78: `Dispatch(today = OrganizationCalendar.ToLocalDate(now), employee)`. Save.

### ReceiveTransfer (ReceiveTransfer.cs)
- Validator L30-47 (INV-FIX-7/low, INV-FIX-4/H4): no null items, TransferItemId required, ReceivedQuantity ≥ 0, no duplicate TransferItemId, DiscrepancyReason ≤450.
- L77 NotFound. L83 G5(`Transfers.Receive`) on the **destination**.
- L89: status must be Dispatched → `Transfer.NotDispatched` (409).
- L104: INV-FIX-4/H4, an id not on this transfer → `Transfer.UnknownItem` (400).
- L111-131, per item. Received defaults to Dispatched when omitted.
  - received > dispatched → `Transfer.ReceivedQuantityExceedsDispatched` (400).
  - L120: RV3 (INV-F5) QuantityRules on the received qty → `Transfer.QuantityMustBeInteger`.
- L133: any shortfall with a blank reason → `Transfer.DiscrepancyReasonRequired` (400).
- **Not checked here:** lendable, destination active, product active.
- L143-159: `item.RecordReceivedQuantity`. If received > 0, `IncrementAsync(+received)` at the destination on the **same batch**, then `Record(+received, Transfer, "StockTransfer", id)` at the destination.
- **TransitLoss adjustment**, L166-200 (INV-FIX-3/H3):
  - Created only when there are shortfalls.
  - L173: numbering `adj_number_seq`, prefix `ADJ`.
  - `StockAdjustment.Create(number, **SourceWarehouseId**, today, AdjustmentReason.TransitLoss, reasonText, employee)`.
  - Reason text (L217-240): `"Transit loss on {TRF#}: {reason} ({productId: -shortfall; ...})"`, invariant culture, cut at 500 chars without splitting a surrogate pair.
  - One `StockAdjustmentItem(product, batch, SystemQuantity = shortfall, CountedQuantity = 0)` per short line.
  - L195: `transitLoss.Confirm(employee)`. This is a domain status change only: **no StockEngine call and no StockTransaction**, because the source already lost the stock at dispatch.
- L202: `transfer.Receive(today, employee, reason)`. Save.

### CancelTransfer (CancelTransfer.cs)
- No reason field (`StockTransfer.Cancel()` takes none).
- L30 NotFound. L36 G4(source).
- L42: status must be Draft or Dispatched, otherwise `Transfer.AlreadyReceivedOrCancelled` (409).
- L47-61, Dispatched only: originals = "StockTransfer" transactions of Type Transfer (only the dispatch rows exist at this point) → `IncrementAsync(-qty)` back to the source batch, then `Reverse`.
  - There is **no `AnyLendableAsync` check here**, unlike Distribution/Return cancel.
- L63: `transfer.Cancel()`. Save.

---

## 5. Adjustments (`F/Adjustments/`, all G5)

### CreateAdjustment (CreateAdjustment.cs)
- Validator L20-29:
  - Reason is a defined `AdjustmentReason`.
  - INV-FIX-4/M4: `TransitLoss` cannot be chosen by hand (400 field error).
  - ReasonText ≤500.
- L39: G5(`Adjustments.Create`).
- L47: parse (INV-FIX-7/R4) → `Error.Unexpected`.
- L52: Reason Other with blank text → `Adjustment.ReasonTextRequired` (400).
- L57: numbering `adj_number_seq`, prefix `ADJ`, width 6. CreatedBy = the current user.

### AdjustmentItems.cs: Add (L45-141) / Remove (L153-183)
**Add**
- L47 → `Adjustment.NotFound`. L53 G5(`Adjustments.Create`). L59 → `Adjustment.NotDraft`.
- L64: product → `Adjustment.ProductNotFound` (400).
- L71: LR (D12) lendable → `Product.IsLendable`.
- L77: RV3 (INV-F5) QuantityRules on CountedQuantity → `Adjustment.QuantityMustBeInteger` (400).
- Tracked product, L85-101:
  - BatchId required and must belong to the product → `Adjustment.BatchNotFound` (400).
  - SystemQuantity = that Stock row (0 if missing).
- Untracked product, L103-116 (INV-FIX-2/C5(b)):
  - BatchId must be null → `Adjustment.BatchNotAllowedForUntrackedProduct` (400).
  - SystemQuantity = Σ Stock over that product's `"(none)"` batches in the warehouse.
- L122-128: INV-FIX-1/B5 duplicate (adjustment, product, batch, or batch null) → `Adjustment.DuplicateLine(productId, batchId)` (409).
- L138: MarkLinesChanged.

**Remove**
- `Adjustment.ItemNotFound` → NotFound → G5(`Adjustments.Create`) → NotDraft. Hard delete. MarkLinesChanged.

### ConfirmAdjustment (ConfirmAdjustment.cs)
- L45 NotFound. L51 G5(`Adjustments.Confirm`). L57 NotDraft. L63 → `Adjustment.NoItems`.
- L69: LR-FIX-1 `AnyLendableAsync` → `Product.IsLendable`.
- L77-83: INV-FIX-1/B5 duplicate re-check → `Adjustment.DuplicateLine`.
- **Threshold**, L86-92 (INV-FIX-7/R1):
  - Setting `AdjustmentApprovalThreshold`, default 0.
  - needsSecond = threshold > 0 AND Σ|Counted − System| > threshold.
  - When needsSecond and creator == confirmer → `Adjustment.CannotConfirmOwnAdjustment` (403).
- **Not checked:** warehouse active, product active.
- **Tracked line**, L110-128 (INV-FIX-1/B5 compare-and-set):
  - `StockEngine.TryApplyCountAsync(expected = SystemQuantity, counted)`. False → `Adjustment.StockChangedSinceCount(productId)` (409).
  - The CAS runs even when the difference is 0.
  - If the difference ≠ 0 → `Record(diff, Adjustment, "StockAdjustment", id)`.
- **Untracked line** → `ApplyUntrackedProductCountAsync` (L177-266):
  - L180: raw `SELECT s.BatchId ... JOIN ProductBatches ... BatchNumber='(none)' ORDER BY BatchId FOR UPDATE OF s`.
  - Re-read quantities, ordered by batch CreatedAtUtc.
  - Σ ≠ SystemQuantity → `StockChangedSinceCount`.
  - diff == 0 → done.
  - diff < 0: decrement oldest-first, `TryDecrementAsync` per batch (failure → StockChangedSinceCount), then `Record(-take)` per batch.
  - diff > 0: `BatchResolver.GetOrCreateImplicitBatchAsync(product, supplier null, unitValue null)` (the unattributed batch), then `IncrementAsync(+diff)` and `Record(+diff)`.
- L139: `Confirm(employee)`. Save.

### CancelAdjustment (CancelAdjustment.cs)
- RV3 (INV-F6). Draft only; adjustments have no Confirmed cancel path at all.
- L34 NotFound. L40 G5(`Adjustments.Create`) (there is no Cancel permission). L47 NotDraft.
- L52: `CancelDraft()` (domain re-checks NotDraft). No reason column. Save.

---

## 6. KitchenIssues (`F/KitchenIssues/`)

### CreateKitchenIssue (CreateKitchenIssue.cs)
- L37: G5(`KitchenIssues.Create`).
- L43-53: `IKitchenDirectory` → `KitchenIssue.KitchenNotFound` (400) or `KitchenIssue.KitchenInactive` (409).
- L58-67: KS-A1 (S5).
  - If the kitchen has ≥1 active own store, the warehouse must be one of them.
  - Otherwise the warehouse must be a main warehouse (KitchenId null).
  - Failure → `KitchenIssue.WarehouseNotKitchenStore` (400).
- L69-87: if a RequestId is given (`IKitchenRequestReader`):
  - Missing → `KitchenIssue.RequestNotFound` (400).
  - Different kitchen → `KitchenIssue.RequestKitchenMismatch` (400).
  - Status not "Submitted" or "PartiallyIssued" → `KitchenIssue.RequestNotOpen` (409).
- L89: numbering `kis_number_seq`, prefix `KIS`, width 6. IssuedBy = the current user.

### AddKitchenIssueItem (AddKitchenIssueItem.cs)
- L40 → `KitchenIssue.NotFound`. L46 G5(`KitchenIssues.Create`). L52 → `KitchenIssue.NotDraft`.
- L57: product → `KitchenIssue.ProductNotFound` (400).
- L64: LR (D12, D-L13) lendable → `Product.IsLendable`.
- L69-77: fractions inline → `KitchenIssue.QuantityMustBeInteger` (400).
- Override path L82-103:
  - `Batches.OverrideAllocation` permission → `KitchenIssue.OverrideAllocationNotPermitted` (403).
  - The batch must belong to the product → `KitchenIssue.BatchNotFound` (400).
  - There is no source filter and no stock check here.
- FEFO path L104-125: Stock qty > 0 in the warehouse, `BatchAllocator(Today)` → `KitchenIssue.InsufficientStock` (409).
- L128: MarkLinesChanged.

### RemoveKitchenIssueItem (RemoveKitchenIssueItem.cs)
- L28 → `KitchenIssue.ItemNotFound`. L34 NotFound. L40 G5(`KitchenIssues.Create`). L46 NotDraft.
- Hard delete. L53 MarkLinesChanged.

### ConfirmKitchenIssue (ConfirmKitchenIssue.cs)
- L43 NotFound. L49 G5(`KitchenIssues.Confirm`). L55 NotDraft. L61 → `KitchenIssue.NoItems`.
- L67: LR-FIX-1 `AnyLendableAsync` → `Product.IsLendable`.
- L73-83, #1: kitchen → KitchenNotFound or `KitchenIssue.KitchenInactive`.
- L86-90, #2: warehouse active → `KitchenIssue.WarehouseInactive` (409). The S5 own-store rule is **not** re-checked.
- L93-98, #3: products active → `KitchenIssue.ProductInactive` (409).
- L103-121, #4 (K0 disagreement 8/H9): the request is checked again → RequestNotFound, RequestKitchenMismatch or RequestNotOpen.
- L128-168: INV-FIX-7/R2 inline reallocation. This is not DistributionReallocator.
  - asOf = Today. It is not a document date, because a kitchen issue has none.
  - Non-overridden lines are grouped per product, minus the overridden consumption, then `BatchAllocator`.
  - Insufficient → `KitchenIssue.InsufficientStockForReallocation(productId, shortfall)` (409).
  - Overridden batches get **no** warehouse, expiry or source re-check here (unlike the DS FIX-3 path); only the step below applies.
- L172-195, #5/#6 per (product, batch):
  - Batch exists → `KitchenIssue.BatchNotFound`.
  - Expiry < Today → `KitchenIssue.BatchExpired` (409).
  - Stock < Σ → `KitchenIssue.InsufficientStock`.
- L201-215: `TryDecrementAsync` → InsufficientStock. Then `Record(-qty, KitchenIssue, "KitchenIssue", id)`. An event line is built per item.
- L217: `issue.Confirm()`.
- L219: Outbox **`MaterialsIssuedToKitchen`**(id, now, IssueId, Number, KitchenId, WarehouseId, RequestId, Lines[ProductId, BatchId, BatchNumber, ExpiryDate, UnitValue, Quantity]). Save.

### CancelKitchenIssue (CancelKitchenIssue.cs)
- Validator: Reason is required, ≤500.
- L31 NotFound.
- L37: **G4**. The route is `RequirePermission(KitchenIssues.Cancel)` only.
- L43: Draft only → NotDraft. There is no Confirmed cancel and no reversal.
- L48: `Cancel(reason)`. Save.

---

## 7. KitchenReturns

### ReceiveKitchenReturnReceipt (`F/KitchenReturns/ReceiveKitchenReturnReceipt.cs`)
- Validator: ReceiptId required, DiscrepancyReason ≤500, ItemId required, ReceivedQty ≥ 0. There is no duplicate-ItemId rule; the last one wins (L67).
- L40 → `KitchenReturnReceipt.NotFound` (404).
- L46: G5(`KitchenReturns.Receive`).
- L52: status must be Pending → `KitchenReturnReceipt.AlreadyReceived` (409).
- L62: an ItemId not on this receipt → `KitchenReturnReceipt.LineNotFound` (404).
- L73-80: received defaults to ReturnedQty. received > returned → `KitchenReturnReceipt.ReceivedExceedsReturned` (400).
- L82: shortfall with a blank reason → `KitchenReturnReceipt.ShortfallReasonRequired` (400).
- L88: LR-FIX-2 `AnyLendableAsync` → `Product.IsLendable`.
- **Not checked:** QuantityRules, product active, warehouse active.
- L96-109: `item.Receive(qty)`. If qty > 0, `IncrementAsync(+qty)` into the **SourceBatchId** (D-KIT-18), then `Record(+qty, KitchenReturn, "KitchenReturnReceipt", id)`.
- L111: `receipt.Receive(reason)`. Save. No outbox event.

### MaterialsReturnedFromKitchenHandler (`I/IntegrationEvents/MaterialsReturnedFromKitchenHandler.cs`)
- `IIntegrationEventHandler<MaterialsReturnedFromKitchen>`. No scope guard, under an AMS0002 pragma (L27).
- L30: groups the event lines by WarehouseId.
- L34-39: idempotency. If a receipt already exists for (SourceReturnId, WarehouseId), skip it. A unique index backs this.
- L41: numbering `krr_number_seq`, prefix `KRR`, width 6.
- L42: `KitchenReturnReceipt.Create(number, warehouse, event.KitchenId, event.ReturnId, event.ReturnNumber)`, status Pending.
- L47: one `KitchenReturnReceiptItem(receipt, ProductId, BatchId, Quantity)` per line (ReturnedQty).
- The handler never calls `SaveChangesAsync`; the integration-event pipeline must save.

---

## Gaps and asymmetries to decide on when porting
1. ConfirmStockReceipt does not re-check:
   - kind IsActive (only RoutesToInventory)
   - supplier exists or active
   - product or warehouse active
   - the season
2. `GetOrCreateReceivedBatchAsync` has no savepoint and no 23505 retry, unlike `BatchResolver`.
3. These move stock without `AnyLendableAsync`:
   - CancelTransfer (Dispatched)
   - ReceiveTransfer
4. Distribution confirm does not re-check `WarehouseIsKitchenStore`. KitchenIssue confirm does not re-check the S5 own-store rule.
5. KitchenIssue confirm reallocation: overridden batches get no expiry or warehouse check before the aggregate gate.
6. KitchenIssue expiry uses Today; Distribution uses DistributionDate.
7. ReturnableBatchResolver subtracts Draft and Confirmed returns; ConfirmReturn's cap subtracts Confirmed only.
8. The "already moved on" code differs by document:
   - Receipt → `Receipt.AlreadyMovedOn`
   - Return → `Return.InsufficientStock`
   - Distribution and Transfer reversals only increment, so they need no check.
9. Cancel reasons:
   - A reason is required for Receipt, Distribution, Return and KitchenIssue.
   - None is accepted for Transfer or Adjustment.
10. Scope-guard form per document:
    - **G5:** Receipts, Adjustments, KitchenIssues (except Cancel), Transfer Receive, KitchenReturn Receive.
    - **G4:** Distributions, Returns, Transfers (Create/Items/Dispatch/Cancel), KitchenIssue Cancel.

---

## Shared helpers
- `WarehouseScopeGuard` (`I/Access/WarehouseScopeGuard.cs`)
  - L33 `EnsureWarehouseInScopeAsync`: view scope → `Warehouse.NotFound`.
  - L45 G4. L60 G5.
  - L65-103 core logic: warehouse missing → 404; main warehouse not kept and not OperateAll → 404; missing permission → 403 `InventoryPermissionRequired`; a kitchen store also needs the `KitchenStoreManagedFrom` mode to allow the caller's side → 403 `ManagedFromOtherModule`.
  - L106: setting read.
- `KitchenStoreSeason.ResolveAsync` (`I/Seasons/KitchenStoreSeason.cs` L15): warehouse.KitchenId ?? sourceKitchen → active season, or `Season.NoActiveSeason` (409) when required.
- `DocumentNumbering.NextAsync` (`I/DocumentNumbering.cs` L298): `nextval('inv.<seq>')` on the ambient transaction → `PREFIX_000123`.
  - Sequences: rcv, dst, ret, trf, adj, kis, krr (`_number_seq`), and `ast_seq`.
- `StockEngine` (`I/StockEngine.cs`)
  - L126 `TryDecrementAsync`: conditional UPDATE with `Quantity >= q`, returns a bool; throws if q ≤ 0.
  - L148 `IncrementAsync`: INSERT ... ON CONFLICT DO UPDATE; throws if q ≤ 0.
  - L178 `TryApplyCountAsync`: compare-and-set on `Quantity == expected`. When expected = 0 it does INSERT ... ON CONFLICT DO NOTHING.
- `StockTransactionWriter` (`I/StockTransactionWriter.cs`)
  - L245 `Record`: stages a signed row (type, sourceDocType = `nameof(entity)`, docId, employee).
  - L262 `Reverse`: −qty, Type Reversal, same source doc, references the original Id.
- `BatchResolver.GetOrCreateImplicitBatchAsync` (`I/BatchResolver.cs` L28): implicit `"(none)"` batch keyed by (product, supplier, unitValue) (INV-FIX-2/D1). Insert uses a savepoint with a 23505 retry.
- `ReturnableBatchResolver.GetReturnableBatchesAsync` (`I/ReturnableBatchResolver.cs` L19): see §3.
- `LendableStockGap` (`I/Lendings/LendingReads.cs`)
  - L194 `AnyLendableAsync`: FOR SHARE on product rows sorted by id; returns whether any product IsLendable.
  - L165 `OpenDocumentsAsync`: the documents that block the toggle.
  - L205 `LockProductAsync`.
- `UnitReads.CountedInStock` (`I/Lendings/LendingReads.cs` L118): units with a warehouse and status Available, UnderMaintenance or PendingRetirement.
- `LendableUnitWriter` (`I/Lendings/LendableUnitWriter.cs`)
  - L39 `CreateAsync`: serial unique per product among non-Voided units → `LendableUnit.SerialTaken`; adds an event.
  - L62 `ChangeAsync`: FOR UPDATE + xmin read, expected status (else `LendableUnit.StatusChanged`), transition table (else `LendableUnit.InvalidTransition`), status compare-and-set update, adds an event.
  - L129 `NextUnitNumberAsync` (AST).
- `QuantityRules.IsAllowedAsync` (`F/Products/QuantityRules.cs` L16): whole numbers always pass, otherwise the UoM's AllowsFractions decides (RV3 INV-F5).
- `LendableReceiptLines.Check` (`F/Receiving/StockReceiptItems.cs` L275): see §1.
- `PurchaseOrderReceiving` (`F/Purchasing/PurchaseOrderReceiving.cs`)
  - L22 `ApplyAsync(sign)`: each PO line with the same product gets `AddReceived(sign × Σqty)`; products not on the PO are ignored. Then `RecomputeReceiptStatus` and `MarkLinesChanged`.
  - L55 `PublishReceivedAsync`: Outbox **`PurchaseOrderReceived`**(id, now, PO.Id, WarehouseId, kitchenId = warehouse.KitchenId ?? SourceKitchenId, SourceProductionOrderId, fullyReceived = Received||ClosedShort, closedShort ? true : null).
- `VendorReceiptEvents` (`F/Receiving/VendorReceiptEvents.cs` L23/L49): see §1.
- `DistributionReallocator`, `DistributionSourceFilter`, `DistributionSourceRules`: see §2.
- `BatchAllocator.Allocate` (`src/BuildingBlocks/Allocation/BatchAllocator.cs` L31): FEFO. Skips batches with expiry < asOf; orders by Expiry (null last), then ReceivedOn, then BatchId; returns Sufficient or Insufficient with the shortfall.
- `FamilyLinkGuard.CheckAsync` (`src/Modules/Beneficiaries/Beneficiaries.Contracts/Beneficiaries/FamilyLinks.cs` L74): shared advisory transaction lock on the family, then a directory read → Ok, NotFound or Inactive.
- `InventorySettingsReader` (`I/Settings/InventorySettingsReader.cs` L29 GetBool, L37 GetDecimal, L53 GetEnum). Keys used: `RequireDistributionProof`, `AdjustmentApprovalThreshold`, `KitchenStoreManagedFrom`.
- `WarehouseKitchenLink.IsLockedAsync` (`I/WarehouseKitchenLink.cs` L86): open Drafts, Dispatched transfers, Pending KRRs and open POs lock a warehouse's kitchen link. This is why the Draft-cancel paths (RV3 INV-F6) exist.

