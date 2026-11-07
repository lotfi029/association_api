# Inventory module: the database after simplification (target design)

**Date:** 2026-11-07
**Based on:** `INVENTORY-SIMPLIFY-RECOMMENDATION.md` (D1–D7) plus bulk distribution, as shown in `INVENTORY-SIMPLE-PROTOTYPE.html`.
**Schema:** `inv`. Every `Entity` still carries `Id`, `IsActive`, `IsDeleted`, the audit columns and `xmin` (not repeated below). Links to other modules remain **bare Guids with no foreign key**.

---

## 1. Summary: 38 tables → 31

| Group | Before | After | Change |
|---|---|---|---|
| Master data and lookups | 8 | 8 | Small column changes (§4) |
| Stock and ledger | 3 | 3 | **Unchanged** |
| Movement documents | 17 | **4** | `StockEntries`, `StockEntryItems`, `StockCounts`, `StockCountItems` |
| Packages and bulk distribution | 0 | **3** | `Packages`, `PackageItems`, `BulkDistributions` |
| Attachments | 1 (`DistributionProofFiles`) | **1** | Generic `Attachments` |
| Purchasing | 2 | 2 | Unchanged |
| Lending | 10 | 10 | Unchanged |
| **Total** | **38** | **31** | |

---

## 2. ERD: the new core

```mermaid
erDiagram
    WAREHOUSE ||--o{ STOCK_ENTRY : "source"
    WAREHOUSE ||--o{ STOCK_ENTRY : "target"
    STOCK_ENTRY ||--|{ STOCK_ENTRY_ITEM : lines
    PRODUCT ||--o{ STOCK_ENTRY_ITEM : ""
    PRODUCT_BATCH |o--o{ STOCK_ENTRY_ITEM : "batch (set on submit)"
    STOCK_ENTRY |o--o{ STOCK_ENTRY : "source entry (return / transit loss)"
    STOCK_ENTRY |o--o| STOCK_ENTRY : "amended from"
    PURCHASE_ORDER |o--o{ STOCK_ENTRY : "receipt from PO"
    BULK_DISTRIBUTION ||--|{ STOCK_ENTRY : "one Issue per family"
    PACKAGE |o--o{ BULK_DISTRIBUTION : "template"
    PACKAGE ||--|{ PACKAGE_ITEM : contents
    PRODUCT ||--o{ PACKAGE_ITEM : ""
    WAREHOUSE ||--o{ BULK_DISTRIBUTION : from
    WAREHOUSE ||--o{ STOCK_COUNT : in
    STOCK_COUNT ||--|{ STOCK_COUNT_ITEM : lines
    PRODUCT ||--o{ STOCK_COUNT_ITEM : ""
    PRODUCT_BATCH |o--o{ STOCK_COUNT_ITEM : ""
    STOCK_ENTRY ||--o{ ATTACHMENT : "proof (polymorphic)"
    STOCK_ENTRY ||..o{ STOCK_TRANSACTION : "posts"
    STOCK_COUNT ||..o{ STOCK_TRANSACTION : "posts differences"
    EXT_SUPPLIER ||..o{ STOCK_ENTRY : ""
    EXT_FAMILY ||..o{ STOCK_ENTRY : ""
    EXT_KITCHEN ||..o{ STOCK_ENTRY : ""

    STOCK_ENTRY {
        uuid Id PK
        string Number UK "IN-/OUT-/TRF-"
        enum EntryType "Receipt|Issue|Transfer"
        enum Purpose "see 3.1"
        enum Status "Draft|Submitted|InTransit|Cancelled"
        date PostingDate
        uuid SourceWarehouseId FK "Issue, Transfer"
        uuid TargetWarehouseId FK "Receipt, Transfer"
        uuid SupplierId "ext, optional"
        uuid FamilyId "ext"
        uuid BeneficiaryId "ext, optional member"
        uuid KitchenId "ext"
        uuid KitchenRequestId "ext"
        uuid PurchaseOrderId FK
        uuid SourceEntryId FK "return of / transit loss of"
        uuid AmendedFromId FK
        uuid BulkDistributionId FK
        int PackageCount "bulk only"
        string Reason "required for Loss / InternalUse / cancel"
        string Notes
        uuid SeasonId "ext"
        uuid SubmittedBy "ext"
        datetime SubmittedAtUtc
        date ReceivedOn "two-step transfer"
        uuid ReceivedBy "ext"
        uuid CancelledBy "ext"
        string CancelReason
    }
    STOCK_ENTRY_ITEM {
        uuid Id PK
        uuid EntryId FK
        int LineNo
        uuid ProductId FK
        decimal Quantity "CHECK > 0"
        uuid BatchId FK "null in Draft = automatic (FEFO)"
        bool IsBatchOverridden
        string BatchNumber "Receipt input, optional"
        date ExpiryDate "Receipt input"
        decimal UnitValue
        decimal ReceivedQuantity "two-step transfer"
        json SerialNumbers "lendable receipts"
    }
    STOCK_COUNT {
        uuid Id PK
        string Number UK "CNT-"
        uuid WarehouseId FK
        date CountDate
        bool IsOpening
        enum Reason "Periodic|Damaged|Lost|Expired|DataEntry|Opening"
        enum Status "Draft|Submitted|Cancelled"
        uuid SubmittedBy "ext"
        string Notes
    }
    STOCK_COUNT_ITEM {
        uuid Id PK
        uuid CountId FK
        uuid ProductId FK
        uuid BatchId FK "null = whole untracked product / new batch"
        decimal SystemQuantity "snapshot when loaded"
        decimal CountedQuantity
        decimal UnitValue "opening only"
        uuid SupplierId "ext, opening only"
        string BatchNumber "opening only"
        date ExpiryDate "opening only"
    }
    PACKAGE {
        uuid Id PK
        string NameAr UK
        string Description
    }
    PACKAGE_ITEM {
        uuid PackageId PK
        uuid ProductId PK
        decimal Quantity
    }
    BULK_DISTRIBUTION {
        uuid Id PK
        string Number UK "BULK-"
        string Name
        uuid WarehouseId FK
        uuid PackageId FK "null = custom contents"
        json ItemsSnapshot "contents used, per family"
        date DistributionDate
        int FamilyCount
        int PackageTotal
        uuid CreatedBy "ext"
    }
    ATTACHMENT {
        uuid Id PK
        enum OwnerType "StockEntry|BulkDistribution|StockCount"
        uuid OwnerId
        enum Kind "Proof|Signature|DeliveryList|Other"
        string OriginalName
        string RelativePath
        string ContentType
        long SizeBytes
        uuid UploadedBy "ext"
    }
    STOCK_TRANSACTION { uuid Id PK  string SourceDocumentType "StockEntry|StockCount|Lending..."  uuid SourceDocumentId }
    PRODUCT { uuid Id PK }
    PRODUCT_BATCH { uuid Id PK }
    WAREHOUSE { uuid Id PK }
    PURCHASE_ORDER { uuid Id PK }
    EXT_SUPPLIER { uuid Id "sup" }
    EXT_FAMILY { uuid Id "ben" }
    EXT_KITCHEN { uuid Id "kit" }
```

---

## 3. Rules the schema enforces

### 3.1 `EntryType` + `Purpose` decide which columns are required (CHECK constraints)

| EntryType | Purpose | Source WH | Target WH | Party column required | Replaces |
|---|---|---|---|---|---|
| Receipt | `Donation` | — | ✔ | `SupplierId` **optional** (anonymous) | Receipt (donor) |
| Receipt | `Purchase` | — | ✔ | `SupplierId` (`PurchaseOrderId` optional) | Receipt (vendor) |
| Receipt | `FamilyReturn` | — | ✔ | `FamilyId` (`SourceEntryId` optional, D3) | Return from beneficiary |
| Receipt | `KitchenReturn` | — | ✔ | `KitchenId` | Kitchen return receipt |
| Issue | `Family` | ✔ | — | `FamilyId` (+ `BeneficiaryId` optional) | Distribution |
| Issue | `Kitchen` | ✔ | — | `KitchenId` (`KitchenRequestId` optional) | Kitchen issue |
| Issue | `SupplierReturn` | ✔ | — | `SupplierId` | Return to supplier |
| Issue | `InternalUse` | ✔ | — | `Reason` | — (new) |
| Issue | `Loss` | ✔ | — | `Reason` | Adjustment (damaged/lost/expired), transit loss |
| Transfer | `Transfer` | ✔ | ✔ (≠ source) | — | Transfer |

### 3.2 Status flow

```
Draft ──submit──▶ Submitted ──cancel(reason)──▶ Cancelled ──amend──▶ new Draft (AmendedFromId)
                     ▲
Transfer to a warehouse with RequireReceiving:
Draft ──submit──▶ InTransit ──receive──▶ Submitted
                       └──cancel──▶ Cancelled (goods back to source)
```

### 3.3 What gets written where

| Action | `StockEntryItems` | `Stock` | `StockTransactions` |
|---|---|---|---|
| Save draft | lines, `BatchId` null unless overridden | — | — |
| Submit | each line **split into one row per batch** chosen by FEFO; `BatchId` set | ± | one row per item row |
| Cancel | unchanged | reversed | reversing rows (`ReversalOfTransactionId`) |
| Receive a short transfer | `ReceivedQuantity` set | + at target | + one auto `Issue/Loss` entry (`SourceEntryId` = the transfer) |

A bulk distribution writes **one `BulkDistributions` row plus N `StockEntries` (Issue/Family)**, all in one transaction. Cancelling one family's entry leaves the others untouched.

---

## 4. Tables that stay, with small changes

| Table | Change |
|---|---|
| `Products` | `IsBatchTracked` default **false** |
| `Warehouses` | **+ `RequireReceiving bool`** (D2: two-step transfer per warehouse) |
| `ProductBatches` | `BatchNumber` auto-generated when empty (`B-…`). `SourceReceiptId` is renamed `SourceEntryId` |
| `Settings` | Trimmed to ~5 keys (expiry warning, proof required, default warehouse, adjustment approval limit, kitchen-extra limits). Transfer receiving moves to `Warehouses` |
| `ContributionKinds` | Kept **only if Finance still reads it**. Otherwise it can be dropped, because `Purpose` now carries Donation/Purchase |
| `ProductCategories`, `UnitsOfMeasure`, `WarehouseKeepers`, `ProductStockLevels` | Unchanged |
| `Stock`, `StockTransactions` | Unchanged. `SourceDocumentType` becomes `"StockEntry"` / `"StockCount"`; `TransactionType` keeps its values (Receipt, Distribution → Issue …) |
| `PurchaseOrders`, `PurchaseOrderLines` | Unchanged; their receipts now point here from `StockEntries.PurchaseOrderId` |
| Lending (10 tables) | Unchanged. `LendableUnits.SourceReceiptId` → `SourceEntryId`. `LendingAttachments` can later fold into `Attachments` (optional) |

---

## 5. Dropped tables and where their data goes (D5 migration)

| Dropped | Migrated to |
|---|---|
| `StockReceipts` + `StockReceiptItems` | `StockEntries` (Receipt, Donation/Purchase) + items |
| `Distributions` + `DistributionItems` | `StockEntries` (Issue, Family) + items |
| `DistributionProofFiles` | `Attachments` (OwnerType = StockEntry, Kind = Proof) |
| `StockReturns` + `StockReturnItems` | `StockEntries` (Receipt/FamilyReturn **or** Issue/SupplierReturn) |
| `StockTransfers` + `StockTransferItems` | `StockEntries` (Transfer); `Dispatched` → `InTransit` |
| `StockAdjustments` + `StockAdjustmentItems` | Count/difference → `StockCounts` + items. Damaged/Lost/Expired → `StockEntries` (Issue, Loss) |
| `KitchenIssues` + `KitchenIssueItems` | `StockEntries` (Issue, Kitchen) |
| `KitchenReturnReceipts` + items | `StockEntries` (Receipt, KitchenReturn); `Pending` → `Draft` |

The migration **keeps the old document numbers** and remaps `StockTransactions.SourceDocumentType/Id` to the new rows. The quantities in the ledger are not touched, so stock balances stay identical before and after.

---

## 6. Final table list (31)

**Master (8):** ProductCategories · UnitsOfMeasure · ContributionKinds* · Products · ProductStockLevels · Warehouses · WarehouseKeepers · Settings
**Stock (3):** ProductBatches · Stock · StockTransactions
**Movements (4):** StockEntries · StockEntryItems · StockCounts · StockCountItems
**Bulk (3):** Packages · PackageItems · BulkDistributions
**Shared (1):** Attachments
**Purchasing (2):** PurchaseOrders · PurchaseOrderLines
**Lending (10):** LendableUnits · LendableUnitEvents · Lendings · LendingItems · LendingPeriodChanges · LendingReturns · LendingReturnItems · RetirementRequests · RetirementRequestItems · LendingAttachments

\* removable if Finance doesn't depend on it, which would make 30.
