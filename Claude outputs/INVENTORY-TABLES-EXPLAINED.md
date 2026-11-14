# Inventory module — every table in plain words

Source: `InventoryDbContextModelSnapshot.cs` (last migration `RVFCountEnteredBy`, 2026-11-12). Schema `inv`, **27 tables**.
The three `shared.*` tables in the snapshot (`audit_logs`, `outbox_messages`, `inbox_messages`) belong to BuildingBlocks and are not counted.

> **The whole module in one sentence:** every movement of goods is a **Stock Entry** (in, out or between warehouses); confirming it writes rows into the **ledger** (`StockTransactions`) and updates the **balance** (`Stock`), always per **batch**. Physical checks are **Stock Counts**. Durable items that are lent and come back (wheelchairs, beds) are tracked one by one as **Lendable Units**.

---

## 1. Map

| Group | Tables | Count |
|---|---|---|
| A. Setup / lookups | `ProductCategories`, `UnitsOfMeasure`, `ContributionKinds`, `Settings` | 4 |
| B. Products & warehouses | `Products`, `ProductStockLevels`, `Warehouses`, `WarehouseKeepers` | 4 |
| C. Stock engine | `ProductBatches`, `Stock`, `StockTransactions` | 3 |
| D. Documents | `StockEntries`, `StockEntryItems`, `StockCounts`, `StockCountItems`, `Attachments` | 5 |
| E. Purchasing | `PurchaseOrders`, `PurchaseOrderLines` | 2 |
| F. Lending (عهد / إعارة) | `LendableUnits`, `LendableUnitEvents`, `Lendings`, `LendingItems`, `LendingPeriodChanges`, `LendingReturns`, `LendingReturnItems`, `LendingAttachments` | 8 |
| G. Retirement (إهلاك) | `RetirementRequests`, `RetirementRequestItems` | 2 |

```
Category ─┐            Supplier(sup)  Family(ben)  Kitchen(kit)      ← other modules, bare Guids
Unit ─────┼─► Product ─► ProductBatch ─┐
          │             │              ├─► Stock (balance)  ◄── StockTransactions (ledger, insert-only)
Warehouse ┴─────────────┴──────────────┘            ▲
   │                                                 │ confirm writes
   ├─ WarehouseKeepers                 StockEntry ── StockEntryItems     StockCount ── StockCountItems
   └─ ProductStockLevels (min qty)        ▲                                   (difference → Issue/Receipt)
                                     PurchaseOrder ── PurchaseOrderLines
LendableUnit (one row per physical item) ◄── LendingItems ◄── Lending ── LendingReturn ── LendingReturnItems
        └─ LendableUnitEvents (its life story)                     RetirementRequest ── RetirementRequestItems
```

---

## 2. Tables, one by one

### A. Setup / lookups

| Table | What it is | What it does |
|---|---|---|
| **ProductCategories** — تصنيفات الأصناف | A tree of categories (one level of parent). | Groups products for filters and reports. `ParentCategoryId` makes the tree. |
| **UnitsOfMeasure** — وحدات القياس | kg, box, piece… | `AllowsFractions` decides whether 1.5 is a legal quantity. Since `UOM1UnitPerLine`, the unit lives on **each batch/line**, not only on the product. |
| **ContributionKinds** — أنواع التبرع | Seeded: Goods, Money. | Labels a receipt. `RoutesToInventory=false` means "this contribution doesn't create stock". |
| **Settings** — إعدادات المخزون | Key/value pairs (7 keys from `SettingKeys.cs`). | Module switches: expiry warning days, adjustment threshold, proof required, need-period anchor, kitchen-store mode… |

### B. Products & warehouses

| Table | What it is | What it does |
|---|---|---|
| **Products** — الأصناف | The catalogue item ("Rice 5 kg"). | Holds SKU, category, default unit. Three behaviour flags: `IsBatchTracked` (has batch number + expiry), `IsLendable` (tracked as individual units, see F), `ShelfLifeDays` / `DefaultLoanDays` (defaults). |
| **ProductStockLevels** — حد الطلب | One row per (product, warehouse). | Minimum quantity. The low-stock job warns when the balance drops below it; `LowStockNotifiedAt` stops repeat alerts. |
| **Warehouses** — المخازن | A physical store. | `WarehouseType` = main or kitchen store (`KitchenId` set). `RequireReceiving` = transfers into it need a receive step (In Transit). |
| **WarehouseKeepers** — أمناء المخازن | Employee ↔ warehouse. | **Security.** A user sees and acts only on the warehouses they keep (unless they hold the all-warehouses permissions). |

### C. Stock engine (the core)

| Table | What it is | What it does |
|---|---|---|
| **ProductBatches** — التشغيلات | A "lot" of one product: batch number, expiry, supplier/donor, unit value, unit. | Every stock row points to a batch. Products that aren't batch-tracked get an **implicit `(none)` batch** per (product, supplier, unit value, unit), so donor and value are never lost. FEFO picks batches by expiry. |
| **Stock** — الرصيد | Current quantity per (product, warehouse, batch). | The fast "how much do I have" answer. `CHECK Quantity >= 0`: stock can never go negative. Only the ledger writer changes it. |
| **StockTransactions** — حركة المخزون | The ledger: one row per batch movement (+/−). | **Insert-only** (trigger + REVOKE). Points back to the document that caused it (`SourceDocumentType/Id`, deliberately no FK). A mistake is fixed by a **reversal** row (`ReversalOfTransactionId`), never by editing. Every report of "what happened" reads this. |

### D. Documents

| Table | What it is | What it does |
|---|---|---|
| **StockEntries** — مستندات المخزون | **One table for every stock document** (INV2 merged receipts, distributions, transfers, returns, kitchen issues into it). | `EntryType` × `Purpose` says what it is:<br>• **Receipt (1)** → Donation, Purchase, FamilyReturn, KitchenReturn<br>• **Issue (2)** → Family, Kitchen, SupplierReturn, InternalUse, Loss<br>• **Transfer (3)** → Transfer<br>Status: Draft → Submitted (or InTransit for transfers) / Cancelled. Check constraints force the right party (supplier / family / kitchen) and warehouses for each purpose. `AmendedFromId` = corrected copy of a submitted entry; `SourceEntryId` = the transfer a TransitLoss came from, or the issue a family return came from. |
| **StockEntryItems** — بنود المستند | The lines. | Product, unit, quantity; for receipts the batch number / expiry / unit value typed in; for issues the batch chosen by FEFO (`IsBatchOverridden` when the user picked another). `ReceivedQuantity` = what actually arrived on a transfer. |
| **StockCounts** — الجرد | A counting session on one warehouse. | Reason: Periodic, Damaged, Lost, Expired, DataEntry, TransitLoss, Other, **Opening** (the starting balance of a new warehouse). Submitting turns differences into stock movements. |
| **StockCountItems** — بنود الجرد | One counted line. | `SystemQuantity` (snapshot at the time) vs `CountedQuantity`. Carries batch/expiry/supplier/value so an **opening** count can create batches. `EnteredByEmployeeId` = who typed the count. |
| **Attachments** — المرفقات | Files on stock documents. | Proof photos and signatures for a StockEntry or StockCount (`OwnerType` 1–2, `Kind` Proof/Signature/Other). File is on disk; row holds path + SHA-256. |

### E. Purchasing

| Table | What it is | What it does |
|---|---|---|
| **PurchaseOrders** — أوامر الشراء | A request to buy, to one supplier, into one warehouse. | Can be raised by hand or generated from the kitchen (`Source*` columns: kitchen, meal, plan, production order, servings). Receipts of purpose Purchase/Donation link back via `StockEntries.PurchaseOrderId`. `SeasonId` ties kitchen-store orders to the kitchen's active season. |
| **PurchaseOrderLines** — بنود أمر الشراء | One product per order. | Ordered `Quantity`, `ReceivedQuantity` (filled by receipts), optional `EstimatedUnitCost`. |

### F. Lending — durable items lent to families (عهد)

| Table | What it is | What it does |
|---|---|---|
| **LendableUnits** — الوحدات | **One row per physical item** (wheelchair #WC-0012). | Status: Available, OnLoan, UnderMaintenance, PendingRetirement, Retired, Voided; Condition: New…Damaged. Where it is (`WarehouseId`, null while on loan — enforced by CHECK), serial number, which batch/receipt it came from, `TimesLent`. |
| **LendableUnitEvents** — سجل الوحدة | The unit's life story. | Append-only: received, handed over, returned, sent to maintenance, moved, retired… with before/after status and condition. |
| **Lendings** — الإعارات | A loan to a family. | Who received it (name, national id, phone), period (Fixed with a return date / Open), status Draft → Active → PartiallyReturned → Returned / Cancelled. `IsOpening` / `IsHistorical` = loans that existed before the system. `NeedLineId` links it to the family's need. |
| **LendingItems** — بنود الإعارة | Which units are in a loan. | One row per unit; unique index stops a unit being in two open loans. `Outcome` when closed: Returned, Lost, Retired, Cancelled. |
| **LendingPeriodChanges** — تعديلات المدة | History of period edits. | Extend / make open / set end date, with old and new values and the reason. |
| **LendingReturns** — استلام المرتجع | A return visit (may be partial). | Who brought it back, which warehouse received it. |
| **LendingReturnItems** — بنود المرتجع | Per unit returned. | Condition on return and where it goes: ToStock, ToMaintenance, ToRetirement, Lost. |
| **LendingAttachments** — مرفقات الإعارة | Files on lending documents. | Pledge (إقرار) and photos for a Lending, Return or Retirement request. |

### G. Retirement — writing items off

| Table | What it is | What it does |
|---|---|---|
| **RetirementRequests** — طلبات الإهلاك | A request to remove items from the books. | Reason (Damaged, Obsolete, Lost, Expired…), disposal method (Scrap, DonateOut, Sell, ReturnToDonor). **Four-eyes:** the decider can't be the requester (CHECK). Can come from a lending return. |
| **RetirementRequestItems** — بنود الإهلاك | What is retired. | **Either** one lendable unit **or** product + batch + quantity (CHECK enforces exactly one shape). Keeps the previous status/warehouse so a rejection can restore it. |

---

## 3. Review — what can be simpler

Ordered by value. None is a bug today; each removes a table, a column or a confusion.

| # | Finding | Evidence | Suggestion |
|---|---|---|---|
| **R1** | **Two attachment tables with the same shape.** `Attachments` (StockEntry/StockCount) and `LendingAttachments` (Lending/Return/Retirement) have identical columns. `LendingAttachments` also lacks the `xmin` token and the `Kind`/`OwnerType` CHECKs that `Attachments` has. | snapshot lines 244 / 668 | Merge into `Attachments` with `OwnerType` 1–5 and `Kind` Proof/Signature/Pledge/Photo/Other. −1 table, one file service. |
| **R2** | **Dead `SourceReceiptId` columns.** `ProductBatches.SourceReceiptId` and `LendableUnits.SourceReceiptId` point to the old `StockReceipts` table, which INV2_S5 removed. No FK, still indexed. `SourceEntryId` replaced them. | indexes `IX_*_SourceReceiptId`, no `HasForeignKey("SourceReceiptId")` | Verify every row has `SourceEntryId` filled (`WHERE SourceReceiptId IS NOT NULL AND SourceEntryId IS NULL` = 0), then drop both columns. |
| **R3** | **Kitchen-specific columns on `PurchaseOrders`.** `SourceKitchenId`, `SourceMealId`, `SourcePlanId`, `SourceProductionOrderId`, `Servings` — five columns only the kitchen flow uses. `StockEntries` already solved the same problem with a generic `ExternalRefType / ExternalRefId / ExternalRefNumber`. | PurchaseOrders props | Use the same `ExternalRef*` trio (+ keep `SourceKitchenId` if needed for scope). Inventory stops knowing about meals and plans. |
| **R4** | **The ledger carries `IsActive` and `UpdatedAtUtc`.** `StockTransactions` is insert-only, so both columns are always `true` / `null` — they come from the `Entity` base class. | StockTransactions props | Map it from a slimmer base (or `Ignore()` the two). Removes the false hint that ledger rows can be soft-deleted. |
| **R5** | **Ledger types don't match document purposes.** `StockTransactionType` still has the pre-INV2 list (Distribution, Adjustment, Return, KitchenIssue, KitchenReturn…), while documents now speak in `EntryType × Purpose`. Reports must translate between the two vocabularies. | `StockTransactionType.cs` | Decide one: either store `EntryType`+`Purpose` on the transaction, or document the mapping table in `CLAUDE.md`. Don't renumber existing values. |
| **R6** | **`StockEntries` is 38 columns wide.** It works (seven CHECKs keep it honest), but every new purpose adds a column. | StockEntries props | Not a change now — a rule: new purposes reuse `ExternalRef*` / party columns; no new nullable FK columns without an ADR. |
| **R7** | **`Lendings` has both `FamilyId` and `BeneficiaryId`.** After the family rename the family is the party; `BeneficiaryId` is the member. Easy to misread. | Lendings props | Rename in code/comments to `FamilyMemberId` (or document it). No migration needed for a comment. |
| **R8** | **`ContributionKinds` = 2 fixed rows.** With the Finance module now owning money, Money-kind receipts may never happen in Inventory. | seed: Goods/true, Money/false | Confirm whether any receipt uses Money. If none, keep the table but hide the Money row from the receipt form. |

Kept as is, deliberately: `Stock` + `StockTransactions` (balance + ledger is correct), implicit `(none)` batches, the per-unit lending model, `LendableUnitEvents` without `xmin` (append-only), and no FK to `sup` / `ben` / `hr` / `kit` (module boundary).

**Net effect if R1–R4 are done:** 27 → 26 tables, −9 columns, one attachment service, no kitchen vocabulary inside purchasing.
