# Inventory V3: the complete ERD

> **Scope:** schema `inv` after the V3 rebuild (`INVENTORY-V3-PLAN.md`). It covers masters with variants and UoM conversion, the 5 stock documents, the ledger and balances, purchasing, lending and retirement.
> **Companions:**
> - `INVENTORY-V3-PLAN.md`: decisions D1–D11 and phases;
> - `INVENTORY-V3-WORKFLOWS.md` and `INVENTORY-V3-WORKFLOWS-VISUAL.html`: the behaviour;
> - `INVENTORY-V3-PROTOTYPE.html`: the UI.
>
> **Legend in the diagrams:**
> - a **solid line** is a real foreign key inside `inv`;
> - a **dotted line** is a bare `Guid` into another module (no FK, rule D-SPL-6 / FR-INT-INV-001), or a polymorphic reference.

---

## 1. Table list (29 tables)

| Area | Tables | # |
|---|---|---|
| Masters | `ItemGroups`, `UnitsOfMeasure`, `UomConversions`, `ItemAttributes`, `ItemAttributeValues`, `Items`, `ItemTemplateAttributes`, `ItemVariantAttributes`, `ItemUoms`, `ItemReorderLevels` | 10 |
| Warehouses & config | `Warehouses`, `WarehouseKeepers`, `Settings` | 3 |
| Documents | `StockDocuments`, `StockDocumentItems`, `Attachments` | 3 |
| Engine | `StockLedgerEntries`, `StockBalances` | 2 |
| Purchasing | `PurchaseOrders`, `PurchaseOrderLines` | 2 |
| Lending | `LendableUnits`, `LendableUnitEvents`, `Lendings`, `LendingItems`, `LendingPeriodChanges`, `LendingReturns`, `LendingReturnItems` | 7 |
| Retirement | `RetirementRequests`, `RetirementRequestItems` | 2 |

**Dropped from today's 27:**
- `ProductBatches`, `Stock`, `StockTransactions`;
- `StockEntries`, `StockEntryItems`, `StockCounts`, `StockCountItems`;
- `ContributionKinds`, `LendingAttachments`;
- `Products`, `ProductCategories`, `ProductStockLevels`. These become `Items`, `ItemGroups` and `ItemReorderLevels`.

There are more tables than today, but each one is narrower. The 38-column `StockEntries` with seven CHECKs is replaced by one document table with five types. The new tables are all small masters for variants and conversion.

---

## 2. Overview (relationships only)

```mermaid
erDiagram
    ItemGroups ||--o{ ItemGroups : "parent"
    ItemGroups ||--o{ Items : groups
    UnitsOfMeasure ||--o{ Items : "stock unit"
    Items |o--o{ Items : "VariantOfId (template to variants)"
    Items ||--o{ ItemTemplateAttributes : "template uses"
    ItemAttributes ||--o{ ItemTemplateAttributes : ""
    Items ||--o{ ItemVariantAttributes : "variant has"
    ItemAttributes ||--o{ ItemVariantAttributes : ""
    ItemAttributeValues ||--o{ ItemVariantAttributes : value
    ItemAttributes ||--|{ ItemAttributeValues : values
    Items ||--o{ ItemUoms : "item conversions"
    UnitsOfMeasure ||--o{ ItemUoms : ""
    UnitsOfMeasure ||--o{ UomConversions : "from / to"
    Items ||--o{ ItemReorderLevels : "min qty"
    Warehouses ||--o{ ItemReorderLevels : ""
    Warehouses ||--o{ WarehouseKeepers : keepers

    Warehouses ||--o{ StockDocuments : "source / target"
    StockDocuments ||--|{ StockDocumentItems : lines
    StockDocuments |o--o{ StockDocuments : "ReturnAgainstId / AmendedFromId"
    StockDocumentItems |o--o{ StockDocumentItems : "ReturnAgainstLineId"
    Items ||--o{ StockDocumentItems : item
    UnitsOfMeasure ||--o{ StockDocumentItems : "line unit"
    PurchaseOrders |o--o{ StockDocuments : "received by"
    PurchaseOrderLines |o--o{ StockDocumentItems : "received on"
    StockDocuments ||..o{ Attachments : "OwnerType=1"

    Items ||--o{ StockLedgerEntries : ""
    Warehouses ||--o{ StockLedgerEntries : ""
    StockLedgerEntries |o--o| StockLedgerEntries : "ReversalOfId"
    StockDocuments ||..o{ StockLedgerEntries : "VoucherType 1-5 + VoucherId"
    Lendings ||..o{ StockLedgerEntries : "VoucherType 6-9"
    Items ||--o{ StockBalances : ""
    Warehouses ||--o{ StockBalances : ""

    Warehouses ||--o{ PurchaseOrders : "deliver to"
    PurchaseOrders ||--|{ PurchaseOrderLines : lines
    Items ||--o{ PurchaseOrderLines : ""

    Items ||--o{ LendableUnits : "one row per piece"
    StockDocumentItems |o--o{ LendableUnits : "received on PR line"
    Warehouses |o--o{ LendableUnits : "where (null on loan)"
    LendableUnits ||--o{ LendableUnitEvents : history
    Warehouses ||--o{ Lendings : "from"
    Lendings ||--|{ LendingItems : units
    LendableUnits ||--o{ LendingItems : ""
    Lendings ||--o{ LendingPeriodChanges : ""
    Lendings ||--o{ LendingReturns : ""
    LendingReturns ||--|{ LendingReturnItems : ""
    LendingItems ||--o| LendingReturnItems : "returned as"
    Warehouses ||--o{ RetirementRequests : ""
    LendingReturns |o--o{ RetirementRequests : "from return"
    RetirementRequests ||--|{ RetirementRequestItems : ""
    LendableUnits |o--o{ RetirementRequestItems : "a unit, or"
    Items |o--o{ RetirementRequestItems : "item + qty"
    Lendings ||..o{ Attachments : "OwnerType=2..4"
```

---

## 3. Masters: items, variants, units

```mermaid
erDiagram
    ItemGroups {
        uuid Id PK
        varchar Name
        uuid ParentId FK "one level only"
        bool IsActive
        xid xmin
    }
    UnitsOfMeasure {
        uuid Id PK
        varchar Name UK
        varchar Symbol
        bool AllowsFractions
        bool IsActive
        xid xmin
    }
    UomConversions {
        uuid Id PK
        uuid FromUomId FK
        uuid ToUomId FK
        numeric Factor "gt 0; 1 From = Factor To"
        xid xmin
    }
    ItemAttributes {
        uuid Id PK
        varchar Name UK "Brand, Pack"
        bool IsActive
        xid xmin
    }
    ItemAttributeValues {
        uuid Id PK
        uuid AttributeId FK
        varchar Value "5 kg"
        varchar Code "5K, used in variant code"
        int SortOrder
        bool IsActive
        xid xmin
    }
    Items {
        uuid Id PK
        varchar Code UK "RICE-DOH-5K"
        varchar Name
        uuid ItemGroupId FK
        uuid StockUomId FK "locked after first ledger row"
        bool IsTemplate "never on a document"
        uuid VariantOfId FK "template id; null for template/plain"
        varchar VariantKey "sorted value ids; unique per template"
        bool IsLendable "lending item; stocked as units; locked after first movement"
        int DefaultLoanDays "1..3650, lending items only"
        text Description
        bool IsActive
        xid xmin
    }
    ItemTemplateAttributes {
        uuid TemplateId PK, FK
        uuid AttributeId PK, FK
        int SortOrder
    }
    ItemVariantAttributes {
        uuid ItemId PK, FK "the variant"
        uuid AttributeId PK, FK
        uuid ValueId FK
    }
    ItemUoms {
        uuid ItemId PK, FK
        uuid UomId PK, FK "not the stock unit"
        numeric Factor "gt 0; 1 Uom = Factor stock units"
    }
    ItemReorderLevels {
        uuid ItemId PK, FK
        uuid WarehouseId PK, FK
        numeric MinQty "stock unit; gte 0"
        timestamptz LowStockNotifiedAt "alert dedup"
        xid xmin
    }
    ItemGroups ||--o{ ItemGroups : parent
    ItemGroups ||--o{ Items : ""
    UnitsOfMeasure ||--o{ Items : "stock unit"
    Items |o--o{ Items : "VariantOfId"
    ItemAttributes ||--|{ ItemAttributeValues : ""
    Items ||--o{ ItemTemplateAttributes : ""
    ItemAttributes ||--o{ ItemTemplateAttributes : ""
    Items ||--o{ ItemVariantAttributes : ""
    ItemAttributes ||--o{ ItemVariantAttributes : ""
    ItemAttributeValues ||--o{ ItemVariantAttributes : ""
    Items ||--o{ ItemUoms : ""
    UnitsOfMeasure ||--o{ ItemUoms : ""
    UnitsOfMeasure ||--o{ UomConversions : "from"
    UnitsOfMeasure ||--o{ UomConversions : "to"
    Items ||--o{ ItemReorderLevels : ""
```

**Constraints**

| Table | Rule | Enforced by |
|---|---|---|
| `Items` | `CK_Items_Kind`: `NOT (IsTemplate AND VariantOfId IS NOT NULL)` | CHECK |
| `Items` | a variant's template must be `IsTemplate` (no variants of variants) | app rule + test |
| `Items` | unique `(VariantOfId, VariantKey)` where `VariantOfId IS NOT NULL`, which stops duplicate combinations | partial unique index |
| `Items` | `Code` unique | unique index |
| `ItemVariantAttributes` | the variant sets exactly the template's attributes; the value belongs to that attribute | app rule (`Variant.MissingAttribute`) |
| `ItemAttributeValues` | unique `(AttributeId, Value)` and `(AttributeId, Code)` | unique indexes |
| `UomConversions` | `FromUomId <> ToUomId`, `Factor > 0`; one row per pair **in either direction**: unique on `(LEAST(From,To), GREATEST(From,To))` | CHECK + expression index |
| `ItemUoms` | `Factor > 0`; `UomId` ≠ the item's stock unit | CHECK + app rule |
| `ItemReorderLevels` | `MinQty >= 0` | CHECK |

**Conversion lookup** for a line in unit U, item I, stock unit S:
1. `ItemUoms(I, U)`
2. `UomConversions(U→S)`
3. `UomConversions(S→U)` as 1/Factor
4. Otherwise `Uom.NoConversion`.

The factor used is copied onto the line, so history never changes.

---

## 4. Warehouses and settings

```mermaid
erDiagram
    Warehouses {
        uuid Id PK
        varchar Code UK
        varchar Name
        smallint WarehouseType "1 Main, 2 KitchenStore"
        uuid KitchenId "bare Guid to kit.Kitchens"
        bool RequireReceiving "transfers in are two-step"
        varchar Address
        text Notes
        bool IsActive
        xid xmin
    }
    WarehouseKeepers {
        uuid WarehouseId PK, FK
        uuid EmployeeId PK "bare Guid to hr.Employees"
        date AssignedOn
        xid xmin
    }
    Settings {
        varchar Key PK
        text Value
        varchar Category
        text Description
        timestamptz ModifiedAt
        uuid ModifiedBy
        xid xmin
    }
    EXT_hr_Employees {
        uuid Id PK
    }
    EXT_kit_Kitchens {
        uuid Id PK
    }
    Warehouses ||--o{ WarehouseKeepers : ""
    EXT_hr_Employees ||..o{ WarehouseKeepers : "bare Guid"
    EXT_kit_Kitchens ||..o| Warehouses : "kitchen store"
```

**Settings keys after V3:**
- **Kept:** `RequireDistributionProof`, `AdjustmentApprovalThreshold`, `LowStockCheckIntervalMinutes`, `DefaultWarehouseId`, `TransactionRetentionYears`, `KitchenStoreManagedFrom`, `Kitchen.ExtraApprovalLimit`, `Kitchen.ExtraApprovalPercent`, `Lending.DefaultPeriodDays`, `Lending.DueSoonDays`, `Lending.OpenFollowUpDays`, `Lending.PledgeRequired`.
- **Removed:** `ExpiryWarningDays`.

---

## 5. Documents, ledger and balances

```mermaid
erDiagram
    StockDocuments {
        uuid Id PK
        varchar Number UK "OB-/PR-/SI-/ST-/SA- yyyy-nnnn"
        smallint DocType "1 OB, 2 PR, 3 SI, 4 ST, 5 SA"
        smallint Status "1 Draft, 2 Submitted, 3 InTransit, 4 Cancelled"
        date PostingDate
        uuid SourceWarehouseId FK "SI, ST, PR-return"
        uuid TargetWarehouseId FK "OB, PR, ST, SI-return, SA"
        smallint ReceiptKind "PR: 1 Purchase, 2 Donation"
        uuid SupplierId "bare Guid to sup.Suppliers"
        smallint IssueTo "SI: 1 Family, 2 Kitchen, 3 Internal"
        uuid FamilyId "bare Guid to ben.Families"
        uuid BeneficiaryId "bare Guid, member, optional"
        uuid KitchenId "bare Guid to kit.Kitchens"
        uuid KitchenRequestId "bare Guid to kit request"
        uuid PurchaseOrderId FK
        bool IsReturn "PR or SI only"
        uuid ReturnAgainstId FK "the original document"
        uuid AmendedFromId FK "cancelled original"
        varchar ExternalRefType "e.g. KitchenMaterialReturn"
        uuid ExternalRefId
        varchar ExternalRefNumber
        varchar Reason "SA reason, SI internal, cancel"
        varchar ShortfallReason "ST two-step"
        varchar ReferenceNumber "supplier invoice / letter"
        text Notes
        uuid SeasonId "bare Guid to kit.Seasons"
        uuid CreatedByEmployeeId
        uuid SubmittedByEmployeeId
        timestamptz SubmittedAtUtc
        uuid ReceivedByEmployeeId
        timestamptz ReceivedAtUtc
        uuid CancelledByEmployeeId
        timestamptz CancelledAtUtc
        bool IsActive "soft delete, drafts only"
        xid xmin
    }
    StockDocumentItems {
        uuid Id PK
        uuid DocumentId FK
        int LineNo
        uuid ItemId FK "plain item or variant"
        uuid UomId FK "line unit"
        numeric Qty "in line unit; gt 0 except SA"
        numeric ConversionFactor "frozen at save"
        numeric StockQty "Qty x Factor"
        numeric Rate "per line unit; OB/PR input"
        numeric ValuationRate "per stock unit used at posting"
        numeric Amount
        numeric SystemQty "SA snapshot"
        numeric CountedQty "SA"
        numeric ReceivedQty "ST two-step, line unit"
        uuid ReturnAgainstLineId FK
        uuid PurchaseOrderLineId FK
        jsonb SerialNumbers "lending PR/OB lines"
        jsonb UnitIds "lending ST lines: picked units"
        varchar Notes
        xid xmin
    }
    StockLedgerEntries {
        uuid Id PK
        uuid ItemId FK
        uuid WarehouseId FK
        date PostingDate
        timestamptz CreatedAtUtc "ordering within a day"
        smallint VoucherType "1-5 documents, 6 LendingOut, 7 LendingReturn, 8 Retirement, 9 Found"
        uuid VoucherId "polymorphic, no FK"
        varchar VoucherNo
        uuid VoucherLineId
        numeric ActualQty "signed, stock unit"
        numeric QtyAfter
        numeric IncomingRate "0 for outgoing"
        numeric ValuationRate "moving average after"
        numeric StockValueDifference
        numeric StockValueAfter
        bool IsReversal
        uuid ReversalOfId FK
        uuid EmployeeId "bare Guid to hr"
    }
    StockBalances {
        uuid ItemId PK, FK
        uuid WarehouseId PK, FK
        numeric ActualQty "gte 0"
        numeric ValuationRate
        numeric StockValue
        timestamptz UpdatedAtUtc
        xid xmin
    }
    Attachments {
        uuid Id PK
        smallint OwnerType "1 StockDocument, 2 Lending, 3 LendingReturn, 4 RetirementRequest"
        uuid OwnerId "polymorphic"
        smallint Kind "1 Proof, 2 Signature, 3 Pledge, 4 Photo, 5 Other"
        varchar OriginalName
        varchar ContentType
        varchar RelativePath
        char Sha256
        bigint SizeBytes
        uuid UploadedByEmployeeId
        bool IsActive
        xid xmin
    }
    StockDocuments ||--|{ StockDocumentItems : lines
    StockDocuments |o--o{ StockDocuments : "return / amend"
    StockDocumentItems |o--o{ StockDocumentItems : "return line"
    StockDocuments ||..o{ StockLedgerEntries : "VoucherId"
    StockLedgerEntries |o--o| StockLedgerEntries : reversal
    StockDocuments ||..o{ Attachments : "OwnerId"
```

**Constraints on `StockDocuments`** (they replace today's seven `CK_StockEntries_*`):

| Name | Rule |
|---|---|
| `CK_Doc_Type` / `CK_Doc_Status` | `DocType BETWEEN 1 AND 5`, `Status BETWEEN 1 AND 4` |
| `CK_Doc_Warehouses` | OB, PR and SA: target only. SI: source only. ST: both, and they differ. The return direction is flipped: a PR-return uses the source, an SI-return uses the target. |
| `CK_Doc_InTransit` | `Status = 3` only when `DocType = 4` |
| `CK_Doc_Return` | `IsReturn` only for `DocType IN (2,3)`, and `IsReturn = (ReturnAgainstId IS NOT NULL)` |
| `CK_Doc_Receipt` | `DocType = 2 AND NOT IsReturn` requires `SupplierId` and `ReceiptKind`. `ReceiptKind` is null otherwise. |
| `CK_Doc_Issue` | `DocType = 3 AND NOT IsReturn`: `IssueTo=1` requires `FamilyId`, `IssueTo=2` requires `KitchenId`, and `IssueTo=3` requires `Reason` |
| `CK_Doc_Adjustment` | `DocType = 5` requires `Reason` |
| `UX_Doc_ExternalRef_Live` | unique `(ExternalRefType, ExternalRefId)` where not cancelled. This stops the kitchen-return handler from running twice. |
| `UX_Doc_Amend` | unique `AmendedFromId` where active: one amendment per cancelled document |

**Constraints on lines:**
- `Qty > 0` when the parent is not SA.
- `ConversionFactor > 0`.
- `0 <= ReceivedQty <= Qty`.
- `SystemQty >= 0` and `CountedQty >= 0`.
- Unique `(DocumentId, LineNo)`.

**Engine rules:**
- `StockLedgerEntries` is **insert-only**. An immutability trigger plus `REVOKE UPDATE, DELETE` enforce it. It has no `IsActive` and no `xmin`.
- `StockBalances.ActualQty >= 0` is the last guard against negative stock. Rows are locked `FOR UPDATE` in `(ItemId, WarehouseId)` order.
- **Indexes:**
  - `(ItemId, WarehouseId, PostingDate, CreatedAtUtc)` for the ledger report and as-of balances;
  - `(VoucherType, VoucherId)` for a document's effect;
  - `(PostingDate)`.

---

## 6. Purchasing

```mermaid
erDiagram
    PurchaseOrders {
        uuid Id PK
        varchar Number UK
        smallint Status "Draft, Sent, PartiallyReceived, Received, Cancelled"
        smallint Source "1 Manual, 2 Kitchen"
        uuid WarehouseId FK
        uuid SupplierId "bare Guid to sup"
        varchar ExternalRefType "replaces SourceMeal/Plan/ProductionOrder"
        uuid ExternalRefId
        varchar ExternalRefNumber
        uuid KitchenId "bare Guid, scope only"
        uuid SeasonId "bare Guid"
        varchar CancelReason
        text Notes
        uuid CreatedByEmployeeId
        uuid SentByEmployeeId
        timestamptz SentAtUtc
        xid xmin
    }
    PurchaseOrderLines {
        uuid Id PK
        uuid PurchaseOrderId FK
        uuid ItemId FK
        uuid UomId FK
        numeric ConversionFactor
        numeric Qty "gt 0, line unit"
        numeric ReceivedQty "gte 0, from PR lines"
        numeric EstimatedUnitCost
        varchar Notes
        xid xmin
    }
    PurchaseOrders ||--|{ PurchaseOrderLines : lines
    PurchaseOrders |o--o{ StockDocuments : "PR against PO"
    PurchaseOrderLines |o--o{ StockDocumentItems : "PR line"
```

Unique `(PurchaseOrderId, ItemId, UomId)`. A PO never writes to the ledger. Only a submitted PR updates `ReceivedQty`, and cancelling the PR rolls it back.

---

## 7. Lending and retirement (kept; batches removed)

```mermaid
erDiagram
    LendableUnits {
        uuid Id PK
        varchar UnitNumber UK
        uuid ItemId FK "IsLendable item"
        varchar SerialNumber "unique per item when set"
        uuid SourceDocumentItemId FK "PR line; replaces BatchId/SourceReceiptId"
        uuid SupplierId "bare Guid"
        numeric UnitValue
        uuid WarehouseId FK "null while OnLoan"
        smallint Status "Available, OnLoan, UnderMaintenance, PendingRetirement, Retired, Voided"
        smallint Condition "New..Damaged"
        int TimesLent
        date AcquiredOn
        text Notes
        xid xmin
    }
    LendableUnitEvents {
        uuid Id PK
        uuid UnitId FK
        smallint EventType
        smallint StatusBefore
        smallint StatusAfter
        smallint ConditionBefore
        smallint ConditionAfter
        uuid WarehouseIdBefore
        uuid WarehouseId
        varchar DocumentType
        uuid DocumentId
        varchar DocumentNumber
        uuid FamilyId "bare Guid"
        uuid BeneficiaryId "bare Guid"
        uuid ByEmployeeId
        timestamptz OccurredAtUtc
        text Note
    }
    Lendings {
        uuid Id PK
        varchar Number UK
        uuid WarehouseId FK
        uuid FamilyId "bare Guid to ben"
        uuid BeneficiaryId "member, bare Guid"
        uuid NeedLineId "bare Guid to ben.NeedLines"
        varchar ReceiverName
        varchar ReceiverNationalId
        varchar ReceiverPhone
        date LentOn
        smallint PeriodType "Fixed, Open"
        date ExpectedReturnDate
        date ActualEndDate
        smallint Status "Draft, Active, PartiallyReturned, Returned, Cancelled"
        bool IsOpening
        bool IsHistorical
        uuid MergedFromFamilyId
        varchar Purpose
        varchar CancelReason
        uuid CreatedByEmployeeId
        uuid HandedOverByEmployeeId
        timestamptz HandedOverAtUtc
        xid xmin
    }
    LendingItems {
        uuid Id PK
        uuid LendingId FK
        uuid UnitId FK "one open loan per unit"
        smallint ConditionOut
        smallint Outcome "Returned, Lost, Retired, Cancelled"
        uuid ReturnId FK
        date ReturnedOn
        timestamptz HandedOverAtUtc
        timestamptz ClosedAtUtc
        xid xmin
    }
    LendingPeriodChanges {
        uuid Id PK
        uuid LendingId FK
        smallint ChangeType "Extend, ToOpen, SetEndDate"
        smallint OldPeriodType
        smallint NewPeriodType
        date OldDate
        date NewDate
        varchar Reason
        uuid ByEmployeeId
        timestamptz AtUtc
    }
    LendingReturns {
        uuid Id PK
        varchar Number UK
        uuid LendingId FK
        uuid WarehouseId FK
        date ReturnedOn
        varchar ReturnedByName
        uuid ReceivedByEmployeeId
        text Notes
        xid xmin
    }
    LendingReturnItems {
        uuid Id PK
        uuid ReturnId FK
        uuid LendingItemId FK, UK
        smallint ConditionIn
        smallint Outcome "ToStock, ToMaintenance, ToRetirement, Lost"
        varchar NotesIn
    }
    RetirementRequests {
        uuid Id PK
        varchar Number UK
        uuid WarehouseId FK
        uuid SourceReturnId FK
        smallint Reason "Damaged, Obsolete, Unusable, Lost, Expired, Other"
        smallint DisposalMethod
        smallint Status "Pending, Approved, Rejected, Cancelled"
        uuid RequestedByEmployeeId
        uuid DecidedByEmployeeId "must differ from requester"
        timestamptz DecidedAtUtc
        text Details
        text DecisionNote
        xid xmin
    }
    RetirementRequestItems {
        uuid Id PK
        uuid RequestId FK
        uuid UnitId FK "either a unit"
        uuid ItemId FK "or item + qty"
        numeric Quantity
        numeric ValuationRateSnapshot
        smallint PreviousUnitStatus
        uuid PreviousWarehouseId
    }
    LendableUnits ||--o{ LendableUnitEvents : history
    Lendings ||--|{ LendingItems : ""
    LendableUnits ||--o{ LendingItems : ""
    Lendings ||--o{ LendingPeriodChanges : ""
    Lendings ||--o{ LendingReturns : ""
    LendingReturns ||--|{ LendingReturnItems : ""
    LendingItems ||--o| LendingReturnItems : ""
    LendingReturns |o--o{ RetirementRequests : ""
    RetirementRequests ||--|{ RetirementRequestItems : ""
    LendableUnits |o--o{ RetirementRequestItems : ""
```

**Changes from today:**
- `LendableUnits.BatchId` and `SourceReceiptId` are replaced by `SourceDocumentItemId`.
- `RetirementRequestItems.BatchId` is gone, and `ProductId` becomes `ItemId`. The CHECK becomes: `(UnitId IS NOT NULL AND ItemId IS NULL AND Quantity IS NULL) OR (UnitId IS NULL AND ItemId IS NOT NULL AND Quantity > 0)`.
- `UnitValueSnapshot` becomes `ValuationRateSnapshot`.
- `LendingAttachments` is merged into `Attachments` (`OwnerType` 2–4, `Kind` Pledge/Photo).

**Kept CHECKs:**
- `CK_LendableUnits_Warehouse`: on loan means no warehouse; Available or UnderMaintenance means it has one.
- `CK_Lendings_Period`.
- `CK_Lendings_ActualEnd`.
- `CK_RetirementRequests_Decider`.
- `UX_LendingItems_OpenUnit`.
- `UX_LendableUnits_ProductSerial`, renamed to `UX_LendableUnits_ItemSerial`.

**Lending items (`Items.IsLendable = true`):**
- They live in the same `Items` table, with the same columns and no separate table.
- They are stocked as `LendableUnits`, one row per piece.
- **Invariant:** `StockBalances.ActualQty` for (item, warehouse) = the count of units in that warehouse with status Available, UnderMaintenance or PendingRetirement.
- SI, SA and PR-return reject lending items.
- ST moves picked units (`StockDocumentItems.UnitIds`).
- A PR or OB with serials creates the units.

**Ledger link:**
- Handing over a loan writes `VoucherType 6` (−1 per unit).
- A return to stock or maintenance writes `7` (+1).
- An approved retirement of in-stock goods writes `8` (−qty).
- "Found" writes `9` (+1).
- An opening loan (a unit already with a family at go-live) writes no row.

They all post through the same `StockPoster`.

---

## 8. References into other modules (bare Guids, no FK)

```mermaid
erDiagram
    EXT_sup_Suppliers ||..o{ StockDocuments : "SupplierId (PR)"
    EXT_sup_Suppliers ||..o{ PurchaseOrders : "SupplierId"
    EXT_ben_Families ||..o{ StockDocuments : "FamilyId (SI)"
    EXT_ben_Families ||..o{ Lendings : "FamilyId"
    EXT_ben_NeedLines ||..o{ Lendings : "NeedLineId"
    EXT_kit_Kitchens ||..o{ StockDocuments : "KitchenId (SI)"
    EXT_kit_Kitchens ||..o| Warehouses : "kitchen store"
    EXT_kit_MaterialRequests ||..o{ StockDocuments : "KitchenRequestId"
    EXT_kit_Seasons ||..o{ StockDocuments : "SeasonId"
    EXT_hr_Employees ||..o{ WarehouseKeepers : "EmployeeId"
    EXT_hr_Employees ||..o{ StockLedgerEntries : "EmployeeId"
```

**Contracts other modules read** (shapes kept, plan §1.4):

| Contract | Change |
|---|---|
| `IProductDirectory` | It now reads `Items`, flags templates, and resolves a template to its variants. |
| `IKitchenStoreStockReader` | It reads `StockBalances`. |
| `IKitchenCostingReaders` | It uses `ValuationRate` instead of the batch's `UnitValue`. |
| `ILendingDirectory`, `IWarehouseDirectory`, `IWarehouseContext` | No change. |
| `IGoodsContributionReader` (**new**) | Returns submitted Donation PRs net of returns, per supplier. The Sponsorship screen merges this with Finance's money receipts. |

---

## 9. Old → new mapping

| Today | V3 |
|---|---|
| `Products` | `Items` (plain, template or variant) |
| `ProductCategories` | `ItemGroups` |
| `ProductStockLevels` | `ItemReorderLevels` |
| `UnitsOfMeasure` | same, plus `UomConversions` and `ItemUoms` |
| `ProductBatches` | **removed**: stock is per item and warehouse |
| `Stock` | `StockBalances` (+ `ValuationRate`, `StockValue`) |
| `StockTransactions` | `StockLedgerEntries` (+ value columns, no `IsActive`) |
| `StockEntries` (3 types × 10 purposes) | `StockDocuments` (5 types: OB, PR, SI, ST, SA) |
| `StockEntryItems` | `StockDocumentItems` (+ unit, factor, stock qty, valuation) |
| `StockCounts` + items | merged into SA, plus OB for opening counts |
| `ContributionKinds` | **removed**: `ReceiptKind` on PR, and money stays in Finance |
| `Attachments` + `LendingAttachments` | one `Attachments` table |
| `PurchaseOrders` kitchen columns | `ExternalRef*` |
| Lending and retirement tables | kept; batch columns removed |
