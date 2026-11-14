# Inventory V3 — simple stock module with item variants and UoM conversion

**Repo:** `D:\Freelance\Association\repos\accosiation_api` (`Ams.Modular`, .NET 10, PostgreSQL)
**Basis:** a scan of `src/Modules/Inventory` (domain, EF snapshot after `RVFCountEnteredBy`, 15 feature folders, 26 contracts files).
**Scope:** backend. The Angular screens get their own plan after this one lands.
**Data:** the owner confirmed (2026-11-13) that the current `inv` data doesn't matter. The schema is rebuilt, not migrated.

---

## 0. What the owner asked for

1. **Contribution kind is not an Inventory concept.** Money donations go to Finance, and goods donations go to Inventory. The only reason to keep the idea is to answer **"what did sponsor X give, in money and in goods?"** across the system.
2. **No expiry and no batch tracking.** Neither is used, and neither fits the business.
3. **Variants and attributes.** The same product can come in different brands or pack sizes.
4. **UoM conversion.** For example, Box = 12 Piece and kg = 1000 g.
5. **Simple stock transactions:** Items, Warehouses, Opening Balance, Purchase Receipt, Stock Issue, Stock Transfer, Stock Adjustment, Stock Ledger, Stock Balance.

---

## 1. Feature-by-feature comparison

Legend: **Keep** = unchanged in meaning · **Simplify** = same job with less machinery · **Merge** = folded into another feature · **Remove** · **New**.

### 1.1 Master data

| Current feature (folder / table) | What it does today | V3 | Action |
|---|---|---|---|
| `Products` / `Products` | Catalogue item with SKU, category, default unit, `IsBatchTracked`, `ShelfLifeDays`, `IsLendable`, `DefaultLoanDays` | **Items.** A plain item, a **template** (e.g. "Rice") or a **variant** (e.g. "Rice – Brand A – 5 kg"). Has a stock UoM. `IsLendable` and `DefaultLoanDays` stay. | Simplify + **New** variants |
| — | Brand and pack size don't exist. The UOM1 migration put the unit **on each batch**, so "same product, different unit" became separate batches | **ItemAttributes**, **ItemAttributeValues**, **ItemVariantAttributes** | **New** |
| `Categories` / `ProductCategories` | One-level category tree | **ItemGroups**: same tree, renamed for clarity | Keep (rename optional, see D8) |
| `Units` / `UnitsOfMeasure` | Unit with `AllowsFractions` | **UnitsOfMeasure**, unchanged | Keep |
| — | No conversion. Quantities in different units can't be added together | **UomConversions** (global, e.g. kg→g ×1000) and **ItemUoms** (per item, e.g. Box = 12 Piece for item X) | **New** |
| `Products/GetMinimumStockLevels`, `SetMinimumStockLevel` / `ProductStockLevels` | Minimum quantity per item and warehouse, used by the low-stock job | **ItemReorderLevels**: same | Keep |
| `ContributionKinds` (3 features, table, lookup contract) | Goods/Money label on a receipt | **Removed from Inventory.** A Purchase Receipt has `ReceiptKind = Purchase / Donation`. The sponsor view across modules is a read contract (§2.6). | **Remove** |
| `Warehouses` (9 features) / `Warehouses`, `WarehouseKeepers` | Warehouses, kitchen stores, keepers, warehouse scope | Same | Keep |
| `Settings` / `Settings` | 7 inventory keys plus kitchen and lending keys | Drop `ExpiryWarningDays`. Keep the rest. | Simplify |

### 1.2 Stock engine

| Current | What it does today | V3 | Action |
|---|---|---|---|
| `ProductBatches` + `BatchResolver` + `StockEntryAllocation` (FEFO) | Every quantity lives in a batch. Untracked items get an implicit `(none)` batch per (supplier, value, unit). FEFO picks batches on issue. | **Gone.** Stock is per **(item, warehouse)**. | **Remove** |
| `Stock` | Balance per (product, warehouse, batch) | **StockBalances** ("Bin"): per (item, warehouse), with `ActualQty`, `ValuationRate` and `StockValue` | Simplify |
| `StockTransactions` + `StockTransactionWriter` + `StockEngine` + `StockEntryLedger` | Ledger with no updates allowed, per batch. Its types (Distribution, Adjustment, KitchenIssue…) are the names from before INV2. | **StockLedgerEntries**: one row per item and warehouse movement, with `VoucherType` = the document type, `Qty` in stock UoM, `IncomingRate`, `ValuationRate`, `StockValueDifference`. One poster service writes it. | Simplify |
| `Batch.UnitValue` (aid value per donor batch) | Value of donated goods | **Moving-average valuation** per item and warehouse (D2). The receipt line carries the rate. | Simplify |
| `DistributionSource` (Any / Supplier / Association) | Issue only from one donor's batches | Not possible without batches | **Remove** (D1) |
| `ExpiryAlertJob` | Expiry warnings | — | **Remove** |
| `LowStockJob` | Low-stock warnings | Same, against `StockBalances` | Keep |

### 1.3 Documents (the transactions you listed)

Today, one `StockEntries` table holds a matrix of **3 types × 10 purposes**, enforced by seven CHECK constraints. Separately, `StockCounts` handles opening balances and adjustments. V3 keeps **one header table**, but the type is one of **your five documents**, and each has one obvious job.

| Your document | Today's equivalent | V3 behaviour |
|---|---|---|
| **Opening Balance** (`OB-`) | `StockCount` with Reason = Opening (8) | One warehouse, lines of item, qty, UoM and rate. Only allowed while the item has no ledger rows in that warehouse. |
| **Purchase Receipt** (`PR-`) | `StockEntry` Receipt / Donation or Purchase, plus `ContributionKindId`, plus PO receiving, plus lendable serials | One warehouse and a supplier or donor (`sup` id). `ReceiptKind` = Purchase or Donation. Lines have item, qty, UoM and rate. Can link to a PO. Serial numbers for lendable items. **Return:** `IsReturn` against the original PR replaces SupplierReturn. |
| **Stock Issue** (`SI-`) | `StockEntry` Issue / Family, Kitchen, InternalUse (plus FEFO and DistributionSource) | One warehouse. `IssueTo` = Family, Kitchen or Internal, plus the party id. Lines have item, qty and UoM; the rate comes from valuation. **Return:** `IsReturn` against the original SI replaces FamilyReturn and KitchenReturn, including the Kitchen inbox handler. |
| **Stock Transfer** (`ST-`) | `StockEntry` Transfer, InTransit, `ReceivedQuantity`, auto TransitLoss entry | Source and target warehouses. One step by default. If the target has `RequireReceiving`, it becomes two steps (D3): a shortfall is posted on the same document as a loss line, so no second document is needed. |
| **Stock Adjustment** (`SA-`) | `StockCount` (Periodic, Damaged, Lost…) plus Issue / Loss | One warehouse. Each line has the system qty (a snapshot), the counted qty and the difference. A reason is required. The approval threshold setting is kept. |
| **Stock Ledger** (report) | `MovementReports` / stock-movement | Filter by item (template rolls up its variants), warehouse, date and document type. Shows running balance and value. |
| **Stock Balance** (report) | `GetStock`, `StockReports` | Qty and value per item and warehouse, as of a date. Can roll up by template or item group. |

Lifecycle for every document: **Draft → Submitted → Cancelled**. Cancelling posts reversal rows, and "Amend" copies the document into a new draft. Proof and signature files stay as **Attachments**.

### 1.4 Integrations that must keep working

| Current | Used by | V3 |
|---|---|---|
| `IProductDirectory` | Kitchen, Beneficiaries (need lines), Suppliers (catalogue) | Same contract. "Product" now means an Item. Templates are flagged so a **need** can point to a template ("any rice") while issues point to variants. |
| `IKitchenStoreStockReader`, `KitchenStores`, `WarehouseKitchenLink`, `KitchenStoreSeason` | Kitchen | Same contracts, reading `StockBalances` |
| `IKitchenCostingReaders` | Kitchen meal cost | Same contract, using `ValuationRate` instead of the batch's `UnitValue` |
| `KitchenRequests`, `MaterialsReturnedFromKitchenHandler`, `KitchenPurchaseRequestedHandler` | Kitchen | Kitchen request → SI with `IssueTo = Kitchen`. Material return → SI return. Purchase request → PO. |
| `Purchasing` / `PurchaseOrders` | Kitchen and manual buying | Keep. A PR receives against a PO. Kitchen-only columns move to `ExternalRef*` (R3 of the earlier review). |
| `Lendings` (8 features, 8 tables) + `Retirement` | Families (عهد) | Keep the behaviour. **Rewire:** `LendableUnits.BatchId` is dropped (a unit points to item + PR line). Retirement items become item + qty instead of batch + qty. `LendingAttachments` merges into `Attachments`. |
| `Beneficiaries/*Probe` (usage and restructure blockers) | Beneficiaries | Same probes, querying the new tables |
| `Reports` (Beneficiary, Party, Movement, Stock, Dashboard) | Web | Stock Ledger, Stock Balance, Issues by family, Receipts by supplier/donor, Low stock, Dashboard. Expiry reports are removed. |
| Permissions (`InventoryPermissions.cs`) | Roles | **Strings are never renamed** (repo rule). Batch, contribution-kind and expiry permissions are marked obsolete. New `Inventory.Items.Attributes.*` covers attributes and variants. Document permissions map one to one onto the 5 document types. |

---

## 2. V3 design

### 2.1 Tables (schema `inv`)

| Group | Table | Key columns |
|---|---|---|
| Masters | `ItemGroups` | Name, ParentId |
| | `UnitsOfMeasure` | Name, Symbol, AllowsFractions |
| | `UomConversions` | FromUomId, ToUomId, Factor (>0). Unique on (from, to). |
| | `ItemAttributes` | Name (Brand, Size, Pack). Unique. |
| | `ItemAttributeValues` | AttributeId, Value, SortOrder. Unique on (attr, value). |
| | `Items` | Code, Name, ItemGroupId, StockUomId, `IsTemplate`, `VariantOfId` (FK to Items), `IsStockItem`, `IsLendable`, DefaultLoanDays, IsActive |
| | `ItemVariantAttributes` | ItemId (variant), AttributeId, ValueId. Unique on (item, attr). |
| | `ItemTemplateAttributes` | TemplateId, AttributeId: which attributes the variants of this template must set |
| | `ItemUoms` | ItemId, UomId, Factor to stock UoM. Unique on (item, uom). |
| | `ItemReorderLevels` | (ItemId, WarehouseId) PK, MinQty, LowStockNotifiedAt |
| | `Warehouses`, `WarehouseKeepers`, `Settings` | unchanged |
| Documents | `StockDocuments` | Number, `DocType` (Opening 1, PurchaseReceipt 2, StockIssue 3, StockTransfer 4, StockAdjustment 5), Status, PostingDate, SourceWarehouseId, TargetWarehouseId, `ReceiptKind`, SupplierId, `IssueTo`, FamilyId, BeneficiaryId, KitchenId, KitchenRequestId, PurchaseOrderId, `IsReturn`, ReturnAgainstId, AmendedFromId, ExternalRefType/Id/Number, Reason, Notes, SeasonId, audit columns |
| | `StockDocumentItems` | DocumentId, LineNo, ItemId, Qty, UomId, ConversionFactor, `StockQty` (= Qty × factor), Rate, Amount, SystemQty and CountedQty (adjustment only), ReceivedQty (transfer only), SerialNumbers (lendable PR) |
| | `Attachments` | OwnerType (StockDocument, Lending, LendingReturn, Retirement), OwnerId, Kind (Proof, Signature, Pledge, Photo, Other) |
| Engine | `StockLedgerEntries` | ItemId, WarehouseId, PostingDate, CreatedAtUtc, VoucherType, VoucherId, VoucherNo, VoucherLineId, ActualQty (±, stock UoM), QtyAfter, IncomingRate, ValuationRate, StockValueDifference, IsReversal, ReversalOfId, EmployeeId. **Updates and deletes are blocked.** |
| | `StockBalances` | (ItemId, WarehouseId) PK, ActualQty ≥ 0, ValuationRate, StockValue, xmin |
| Purchasing | `PurchaseOrders`, `PurchaseOrderLines` | Unchanged, except the kitchen columns become `ExternalRef*` and the line gets `UomId` and `ConversionFactor` |
| Lending | 8 lending tables, 2 retirement tables | `BatchId` and `SourceReceiptId` dropped. `LendingAttachments` dropped (merged into `Attachments`). |

**Dropped:** `ProductBatches`, `Stock`, `StockTransactions`, `StockEntries`, `StockEntryItems`, `StockCounts`, `StockCountItems`, `ContributionKinds`, `LendingAttachments`, `Products`, `ProductCategories`, `ProductStockLevels` (the last three only if renamed, see D8).

### 2.2 Variants and attributes: the rule

- **Template** (`IsTemplate = true`, e.g. "Rice") is never stocked, and documents reject it. It lists the attributes its variants must set, such as Brand and Pack.
- **Variant** (`VariantOfId = template`) is a normal stock item: "Rice – Brand A – 5 kg". It must set exactly the template's attributes, and no two variants of one template can have the same combination. The code is generated as `<template code>-<value codes>`.
- **Plain item:** neither a template nor a variant.
- **Brand is an attribute**, not its own table (D6).

**When to use a variant and when to use a UoM:**

| Situation | Use |
|---|---|
| A 1 kg bag and a 5 kg bag are stored and counted separately | **Variant** (attribute Pack) |
| Brand A and Brand B | **Variant** (attribute Brand) |
| Same physical stock, counted in pieces or boxes of 12 | **UoM conversion** (`ItemUoms`: Box = 12) |
| kg and g | **Global conversion** (`UomConversions`) |

### 2.3 UoM conversion

- Every item has one **stock UoM**. The ledger and balances are always in the stock UoM.
- A document line can be in any UoM that resolves to the stock UoM. The factor lookup order is: `ItemUoms(item, uom)` first, then `UomConversions(uom → stockUom)`, then the reverse pair (1/factor), and otherwise reject with `Uom.NoConversion`.
- The line stores the `ConversionFactor` used, so changing a conversion later never rewrites history.
- The fractions rule is checked on the line's UoM and on the resulting stock qty.
- The stock UoM is fixed once the item has ledger rows (this rule exists today).

### 2.4 Posting (one service: `StockPoster`)

- `Post(document)`: for each line, convert to stock qty, take the balance row with `SELECT … FOR UPDATE` (fixed order: item id, then warehouse id), apply the qty, recompute the moving average, insert a ledger row, and update the balance.
- **Moving average:** an incoming row sets `newRate = (oldValue + qty × rate) / (oldQty + qty)`. An outgoing row leaves the rate unchanged and sets `value −= qty × rate`.
- Negative stock is rejected (`Stock.Insufficient`, naming the item, warehouse, available qty and requested qty). The CHECK on `StockBalances` is the backstop.
- `Cancel(document)`: posts reversal rows with the original rates. It is rejected if reversing would make stock negative.
- One transaction per submit, with outbox events in the same save.

### 2.5 Document rules

| Doc | Required | Ledger effect |
|---|---|---|
| OB | target warehouse; lines with rate | +qty at rate. Rejected if the item already has ledger rows in that warehouse. |
| PR | target warehouse, supplier, ReceiptKind; lines with rate (Donation: estimated value, may be 0) | +qty at rate. A return is −qty, can't exceed (received − already returned) on the original, and uses the original rate. |
| SI | source warehouse, IssueTo plus party (Family → FamilyId; Kitchen → KitchenId; Internal → Reason) | −qty at the current rate. A return is +qty, against the original SI, up to the qty issued, at the original rate. |
| ST | source ≠ target | −source and +target at the source rate. In two-step mode, out at dispatch, then in at receive for ReceivedQty, with the shortfall shown as a loss on the same doc. |
| SA | warehouse, reason; lines with CountedQty | ±(Counted − System) at the current rate. Above `AdjustmentApprovalThreshold`, the submitter needs `Adjustments.Approve`. |

### 2.6 Sponsor contributions (replaces Contribution Kind)

- Inventory exposes `IGoodsContributionReader.GetBySupplierAsync(supplierIds, from, to)`. It returns submitted Donation PRs net of returns: date, number, item, qty and value.
- Finance already owns money receipts. The **Suppliers/Sponsorship** side builds the "contributions of sponsor X" view from both readers, tagging each row `Money` or `Goods`. The "kind" is the source module, not a lookup table.
- Out of scope here apart from the Inventory reader. That view goes in the Sponsorship plan.

---

## 3. Decisions (defaults applied unless the owner changes them)

| # | Decision | Default |
|---|---|---|
| **D1** | Issuing only from a specific donor's goods (`DistributionSource`) | **Dropped.** Stock is pooled per warehouse. Donor attribution remains on PRs and in reports. |
| **D2** | Valuation method | **Moving average** per item and warehouse |
| **D3** | Two-step transfers | **Kept only when the target warehouse has `RequireReceiving`.** Otherwise one step. |
| **D4** | Can a template be stocked? | **No.** Only plain items and variants. |
| **D5** | Negative stock | **Never** |
| **D6** | Brand | **An attribute**, not a table |
| **D7** | How to rebuild | **A forward migration** that drops the old tables and creates the new ones. Do **not** squash the old Inventory migrations: `InitialSup` and `InitialBen` move tables out of `inv`, so a fresh install still needs the old history. |
| **D8** | Rename Products → Items and Categories → ItemGroups | **Yes in tables, domain and routes** (`/api/inventory/items`). Permission strings `Inventory.Products.*` and `Inventory.Categories.*` stay as they are (repo rule). |
| **D9** | Lending and retirement | **Kept**, rewired off batches. No behaviour change. |
| **D10** | Purchase orders | **Kept**, with a UoM per line and kitchen columns moved to `ExternalRef*` |
| **D11** | Client databases that are already installed | The rebuild drops `inv` data on **every** database it runs on. The owner confirms no client has live inventory data before release. |

---

## 4. Phases (one commit each, branch `inv-v3`, no push)

| Phase | Content | Exit proof |
|---|---|---|
| **P0 Research** | Grep every consumer of Inventory contracts and of `ProductId`, `BatchId`, `ContributionKind`, `StockEntry`, `StockCount` and `UnitValue` across **all** modules (Kitchen, Beneficiaries, Suppliers, Sponsorship, Finance, Web API host). Save the list to `PROGRESS.md`. Snapshot the JSON of every Inventory contract method that other modules call. | A list of call sites with file:line. Stop and ask if any module **writes** Inventory data. |
| **P1 Masters** | ItemGroups, UoM, UomConversions, ItemUoms, Attributes and values, Items (template, variant, plain), TemplateAttributes, VariantAttributes, ReorderLevels. CRUD endpoints plus a "generate variants" endpoint (the cartesian product of chosen values). | Template rice with Brand {A, B} × Pack {1 kg, 5 kg} gives 4 variants with unique codes. A duplicate combination gets 409. A document with a template line gets 400. Conversion resolves Box→Piece, kg→g and g→kg. |
| **P2 Engine** | `StockBalances`, `StockLedgerEntries` (trigger + REVOKE), `StockPoster`, moving average, reversal | Concurrency: two issues of the last unit at the same time, one succeeds. `UPDATE` on the ledger raises an error. The moving-average numbers match a worked example in PROGRESS.md. |
| **P3 Documents** | `StockDocuments` + items, 5 types, returns, amend, attachments, numbering `OB/PR/SI/ST/SA` | For each type: draft, submit, ledger rows, balance, cancel, balance restored. Returns are capped at the original qty. |
| **P4 Integrations** | Kitchen (requests, issues, material return handler, PO handler, store reader, costing), Purchasing (UoM per line, ExternalRef), Lending and retirement rewire, attachments merge, Beneficiaries probes, `IGoodsContributionReader` | Every contract snapshot from P0 returns the same shape. Kitchen and Lending flows run end to end. |
| **P5 Reports, jobs, settings, permissions** | Stock Ledger, Stock Balance (with template and group roll-up), issues by family, receipts by supplier, low stock, dashboard. Remove ExpiryAlertJob and the expiry setting. Mark obsolete permissions. Add attribute permissions. | Reports paged and scoped by warehouse. The permission catalog count is updated in `CLAUDE.md`. |
| **P6 Drop and verify** | The forward migration drops the old tables. Fresh database from empty with all contexts in `SchemaOrder`. `dotnet build`, tests, `dotnet format --verify-no-changes`. Update `CLAUDE.md`. | `\dt inv.*` lists exactly the V3 tables. A fresh install is clean. No reference to `Batch`, `Expiry`, `ContributionKind` or `StockEntry` remains (grep is empty, apart from obsolete permission constants). |

---

## 5. Risks

| Risk | Mitigation |
|---|---|
| Other modules hold `ProductId` values of the old products | Data is disposable, so test data in kitchen recipes, need lines and the supplier catalogue is re-seeded. P0 lists them all. |
| Kitchen meal costing changes numbers (batch value → moving average) | Expected. Recorded in `CLAUDE.md`. |
| Dropping donor-restricted issuing (D1) is wanted after all by Sponsorship | It can return later as a `SponsorId` dimension on `StockBalances`, without bringing batches back. |
| A fresh install breaks because of migration order | D7: forward migration only, plus the fresh-database run in P6 |
