# Inventory simplification (INV2): plan

**Repositories:** `D:\Freelance\Association\repos\accosiation_api` (`Ams.Modular`) and `D:\Freelance\Association\repos\association_web`
**Date:** 2026-11-07
**Branches:** `inventory-simplify` in each repo, cut from `master`. One commit per session. No push, no merge; the owner merges.
**Inputs, in order of precedence:**
1. This plan.
2. `INVENTORY-SIMPLIFY-RECOMMENDATION.md` (decisions D1–D7).
3. `INVENTORY-ERD-AFTER.md` (the target schema).
4. `INVENTORY-SIMPLE-PROTOTYPE.html` (the target UI).
5. `INVENTORY-WORKFLOW-REVIEW.md` (the current behaviour).

All five files are in `repos\Claude outputs\`.

---

## 0. Goal and scope

Replace the nine per-action inventory documents with **one ERPNext-style document, `StockEntry`**: Receipt, Issue or Transfer, with a Purpose. Add **one `StockCount`** document for counts and opening balances. The stock engine, ledger, FEFO, warehouse scope and cross-module events keep their current behaviour.

| In scope | Out of scope |
|---|---|
| `StockEntries`, `StockEntryItems`, `StockCounts`, `StockCountItems`, `Attachments` | **Bulk distribution, packages and kits** (postponed by the owner; the schema stays additive-ready) |
| Single-request create, Save & Submit, Cancel = reversal, Amend | Purchase Orders (only re-pointed), Lending (only re-pointed) |
| Migrating every existing document, keeping its id and number | Approval workflows (D7: none) |
| Re-wiring Kitchen, Finance, Beneficiaries, Lending, reports, dashboard, search | New reports |
| The new permission set, the role migration, dropping the old code | Notifications |
| Web: one list, one form, one view, the count page; the old pages removed | Changes to the Kitchen or Finance modules beyond their reads of Inventory |

### Decisions locked for this plan

| # | Decision |
|---|---|
| D1 | Draft is optional. `POST` accepts `submit: true`, so Save & Submit is a single request. |
| D2 | Transfers take **one step**, unless the target warehouse has `RequireReceiving = true`; then the entry goes `InTransit` and needs **Receive**. |
| D3 | A family return may link to the original issue (`SourceEntryId`) but doesn't have to. When it is linked, the cap is enforced per (product, batch) of that issue, as today. |
| D4 | Purchase Orders and Lending keep their own screens and tables. |
| D5 | Old documents are migrated into the new tables **with the same `Id` and number**, so ledger rows keep their `SourceDocumentId`. |
| D6 | Bulk distribution is **postponed**. Do not create `Packages`, `PackageItems`, `BulkDistributions` or `StockEntries.BulkDistributionId`. |
| D7 | No approval step. Exception: **counts** keep the existing `AdjustmentApprovalThreshold` second-confirmer rule (0 = off). |
| D8 | `ContributionKinds` stays untouched. A Donation or Purchase receipt stamps the seeded **Goods** id, because `StockReceived.ContributionKindId` still carries it. |
| D9 | The old tables are **renamed into schema `inv_legacy`** by the migration session and dropped only in the final session, after the owner has checked the numbers. |
| D10 | `StockTransactions.TransactionType` keeps its existing values. The Purpose decides which one is written (§2.4), so ledger-based reports keep working unchanged. |

### Repository rules that apply (from CLAUDE.md; do not re-litigate)

- **No tests, of any kind.** Proof happens through the existing node proof runner (`scripts/kproof/run.mjs` plus `proofs/*.mjs`). Add a runner `inv2` with proofs per session.
- Handlers use `InventoryDbContext` directly; there is no repository pattern.
- Cross-module **reads** go through `*.Contracts`, cross-module **writes** go through outbox integration events, and payloads carry ids and primitives only.
- Authorization order: route permission (403) → warehouse scope (404) → aggregate state (409).
- `Result` errors, never exceptions, for business failures. Every new `Error.Code` gets entries in `ErrorMessages.resx` (Arabic) and `ErrorMessages.en.resx`.
- No hard deletes on business entities. A cancelled entry stays; only a **Draft** may be soft-deleted.
- Arabic only. No `*En` name columns (`scripts/check-nameen.sh`).
- `TimeProvider`, never `DateTime.Now`. `CancellationToken` passed everywhere.
- **AMS0001** (every route needs `.RequirePermission`) and **AMS0002** (scope) must stay green. Do not raise the AMS0002 suppression ceiling without recording why.
- A shipped permission string is never renamed. A removed one is deleted from role claims, user claims and overrides by a one-time seed step (the `Seed.NeedsCleanupV1` precedent).
- Each session appends `## INV2-Sx` to **PROGRESS.md** (what was done and proved) and to **CLAUDE.md** (corrections made while building).

---

## 1. Session map

| Session | Repo | Title | Depends on |
|---|---|---|---|
| **S0** | api | Survey, baseline and lock-in | — |
| **S1** | api | Schema and domain (additive only) | S0 |
| **S2** | api | Stock Entry commands and queries (Receipt / Issue / Transfer) | S1 |
| **S3** | api | Stock Count (count and opening balance) | S1 |
| **S4** | api | Re-wire consumers (Kitchen, Finance, Beneficiaries, Lending, reports, search) | S2, S3 |
| **S5** | api | Data migration: old documents → new tables, old tables → `inv_legacy` | S4 |
| **S6** | api | Permissions, settings, and removal of the old code | S5 |
| **S7** | web | Stock entries: list, form and view | S2 (S6 for the final permissions) |
| **S8** | web | Count page, cross-links, nav, removal of the old pages, reports | S7, S3, S4 |
| **S9** | api + web | Final review, drop `inv_legacy`, docs | Owner OK after S5–S8 |

A session ends at its **Exit** list. If the code disagrees with this plan, **stop and ask**. Never guess.

---

## 2. Target model (the specification)

### 2.1 Tables (`inv`)

**`StockEntries`** (`Entity`, `IAuditable`, `xmin`)

| Column | Type | Notes |
|---|---|---|
| `Number` | text, UK | Sequences: `IN-` receipt, `OUT-` issue, `TRF-` transfer. Migrated rows keep their old numbers (`RCV_…`, `DST_…`) |
| `EntryType` | smallint | 1 Receipt · 2 Issue · 3 Transfer |
| `Purpose` | smallint | See §2.2 |
| `Status` | smallint | 1 Draft · 2 Submitted · 3 InTransit · 4 Cancelled |
| `PostingDate` | date | Not in the future (organization calendar) |
| `SourceWarehouseId` | uuid FK null | Required for Issue and Transfer |
| `TargetWarehouseId` | uuid FK null | Required for Receipt and Transfer; ≠ source |
| `SupplierId` | uuid null | ext `sup` |
| `FamilyId`, `BeneficiaryId` | uuid null | ext `ben` |
| `KitchenId`, `KitchenRequestId` | uuid null | ext `kit` |
| `PurchaseOrderId` | uuid FK null | `inv.PurchaseOrders` |
| `ContributionKindId` | uuid FK null | Set to Goods for Donation and Purchase (D8) |
| `SourceEntryId` | uuid FK null | Return-of issue (FamilyReturn), transfer-of (auto Loss), source kitchen return id is **not** here (see `ExternalRef*`) |
| `ExternalRefType`, `ExternalRefId`, `ExternalRefNumber` | text / uuid / text, null | E.g. `KitchenReturn` + the Kitchen return's id and number |
| `AmendedFromId` | uuid FK null | |
| `Reason` | text(500) null | Required for `InternalUse`, `Loss`, and a transfer shortfall |
| `Notes` | text null | |
| `SeasonId` | uuid null | Stamped exactly as receipts and POs are today |
| `CreatedByEmployeeId`, `SubmittedByEmployeeId`, `SubmittedAtUtc` | | |
| `ReceivedOn`, `ReceivedByEmployeeId` | | Two-step transfer and kitchen return |
| `CancelledByEmployeeId`, `CancelledAtUtc`, `CancelReason` | | |

CHECK constraints come from the §2.2 matrix (type ↔ purpose, warehouses, required party). Indexes: `(Status)`, `(EntryType, PostingDate)`, `(SourceWarehouseId)`, `(TargetWarehouseId)`, `(FamilyId)` where not null, `(SupplierId)` where not null, `(KitchenId)` where not null, `(SourceEntryId)` where not null.

**`StockEntryItems`** (`Entity`)

| Column | Notes |
|---|---|
| `EntryId` FK, `LineNo` int | `LineNo` is the user's line. Split rows share it |
| `ProductId` FK, `Quantity` > 0 | Fractions only if the unit `AllowsFractions` |
| `BatchId` FK null | null in a Draft means "automatic (FEFO)". **Always set after submit** |
| `IsBatchOverridden` bool | Needs `Inventory.Batches.OverrideAllocation` |
| `BatchNumber`, `ExpiryDate`, `UnitValue` | Receipt inputs. `BatchNumber` is optional and auto-generated (§2.5) |
| `ReceivedQuantity` null | InTransit receive and kitchen return |
| `SerialNumbers` jsonb null | Lendable receipts only |

**`StockCounts`**: `Number` (`CNT-`), `WarehouseId`, `CountDate`, `IsOpening`, `Reason` (Periodic, Damaged, Lost, Expired, DataEntry, TransitLoss, Opening, Other), `ReasonText`, `Status` (Draft · Submitted · Cancelled), `CreatedBy`, `SubmittedBy`, `SubmittedAtUtc`, `Notes`.

**`StockCountItems`**: `CountId`, `ProductId`, `BatchId` null, `SystemQuantity`, `CountedQuantity`, plus the opening-only fields `UnitValue`, `SupplierId`, `BatchNumber`, `ExpiryDate`.

**`Attachments`**: `OwnerType` (StockEntry, StockCount), `OwnerId`, `Kind` (Proof, Signature, Other), `OriginalName`, `RelativePath`, `ContentType`, `SizeBytes`, `UploadedByEmployeeId`. It reuses the existing file storage used by `DistributionProofFiles` (the generalised `WriteTempAsync`).

**Changes to existing tables**
- `Warehouses`: + `RequireReceiving bool not null default false`.
- `Products.IsBatchTracked`: default becomes `false`, for new rows only. Existing rows are not changed.
- `ProductBatches`: + `SourceEntryId uuid null`. `SourceReceiptId` is kept until S5, then backfilled and dropped in S9.
- `LendableUnits`: + `SourceEntryId`, same treatment.

New sequences: `inv.stock_entry_in_seq`, `inv.stock_entry_out_seq`, `inv.stock_entry_trf_seq` and `inv.stock_count_seq`. Numbers are generated through the existing `DocumentNumbering`.

### 2.2 Type × Purpose matrix

| Type | Purpose (value) | Source WH | Target WH | Required party | Optional | Old document |
|---|---|---|---|---|---|---|
| Receipt | Donation (1) | — | ✔ (not a kitchen store unless the kitchen-store rules allow it, as today) | — | Supplier (donor), PO ✗ | Receipt (donor) |
| Receipt | Purchase (2) | — | ✔ | Supplier (Vendor type) | PO (must match: same warehouse, supplier, status Sent or PartiallyReceived) | Receipt (vendor) |
| Receipt | FamilyReturn (3) | — | ✔ | Family | Beneficiary, `SourceEntryId` (Issue/Family, Submitted, same family and warehouse) | StockReturn FromBeneficiary |
| Receipt | KitchenReturn (4) | — | ✔ (system-created) | Kitchen + ExternalRef | — | KitchenReturnReceipt |
| Issue | Family (10) | ✔, **never a kitchen store** | — | Family (active) | Beneficiary, proof | Distribution |
| Issue | Kitchen (11) | ✔, the kitchen's own store if it has one, else a main warehouse (KS-A1 S5 rule) | — | Kitchen (active) | KitchenRequest (open, same kitchen) | KitchenIssue |
| Issue | SupplierReturn (12) | ✔ | — | Supplier | — | StockReturn ToSupplier |
| Issue | InternalUse (13) | ✔ | — | Reason | — | (new) |
| Issue | Loss (14) | ✔ | — | Reason | `SourceEntryId` (auto transit loss) | Adjustment (Damaged/Lost/Expired) |
| Transfer | Transfer (20) | ✔ | ✔ ≠ source | — | — | StockTransfer |

The old Distribution `Source` filter (Any / Supplier / Association, DS-A) stays on **Issue/Family** as `StockSource` + `StockSourceSupplierId`. These are two more nullable columns. FEFO runs only among the batches that source allows, exactly as `DistributionSourceFilter` does today.

### 2.3 Lifecycle

```
Draft ─submit→ Submitted ─cancel(reason)→ Cancelled ─amend→ new Draft (AmendedFromId, number "<old>-1")
Draft ─delete→ soft-deleted (Draft only)
Transfer, target.RequireReceiving: Draft ─submit→ InTransit ─receive(items?, reason?)→ Submitted
                                                    └─cancel(reason)→ Cancelled (goods back to source)
Receipt/KitchenReturn: created as Draft by the integration handler; ─receive(items?, reason?)→ Submitted
```

### 2.4 What submit does, for each type (one transaction)

All confirm-time gates are **re-checked fresh**, never trusted from the draft (the H9/C11 rule). Lendable products are refused on every Issue and Transfer (D12). Every movement goes through `StockEngine` (increment / conditional decrement) and `StockTransactionWriter` with `SourceDocumentType = "StockEntry"`.

| Type/Purpose | Stock | Ledger `TransactionType` | Extra effects (same save) |
|---|---|---|---|
| Receipt/Donation, Purchase | + target, batch matched or created (§2.5) | Receipt | Lendable lines create `LendableUnits` (main warehouse only). `StockReceived` enqueued. PO progress applied and published (`PurchaseOrderReceiving`). **Purchase:** `VendorReceiptConfirmed` (Finance draft expense). Season stamped |
| Receipt/FamilyReturn | + target into the **same batch** the issue used when linked. Unlinked: the line's chosen batch, or the product's implicit batch | Return | Cap per (product, batch) of the linked issue, with the source row locked `FOR UPDATE` (R13) |
| Receipt/KitchenReturn | + target, the **same Inventory batch** (`SourceBatchId` → item `BatchId`) at `ReceivedQuantity` | KitchenReturn | A shortfall needs a reason |
| Issue/Family | − source, FEFO by source filter, rows split per batch | Distribution | Family active; products and warehouse active; proof required if the `RequireDistributionProof` setting is on |
| Issue/Kitchen | − source, FEFO | KitchenIssue | `MaterialsIssuedToKitchen` (unchanged payload). Request open, re-checked |
| Issue/SupplierReturn | − source; the batch must belong to that supplier where the line names a batch | Return | — |
| Issue/InternalUse, Loss | − source | Adjustment | — |
| Transfer, one step | − source, + target, same batches | Transfer (out and in) | — |
| Transfer, two step | − source, status InTransit | Transfer (out) | Receive: + target at `ReceivedQuantity`. A shortfall needs `Reason` and auto-creates a **Submitted Issue/Loss** with `SourceEntryId` = the transfer and **no further stock movement** (the same loss-attribution shape as today's TransitLoss, which is a ledger no-op) |

**Cancel** writes reversals for exactly the ledger rows the entry wrote, after the same "already moved on" checks that exist today:
- A receipt's quantities must still be in the same batch and warehouse.
- Lendable units must be untouched (they are Voided on cancel).
- A PO that was closed short locks its receipts.
- An issue with a linked return can't be cancelled.
- Cancelling a receipt also raises `VendorReceiptCancelled` for Purpose = Purchase, re-applies PO progress with −1, and re-publishes it.

Cancelling a **Draft** is just a soft delete.

### 2.5 Batches

- **Tracked product with no batch number** on a receipt line → auto-generated as `B-<yyMMdd>-<seq>`. When a number is given, the current match-or-create rule holds: a different supplier, expiry or value is a `Batch.AttributesConflict`. Expiry comes from shelf life only when a new batch is created (INV-FIX-7/R6).
- **Untracked product** → the implicit batch keyed on (product, supplier, unit value), as today (decision D1 of INV-FIX).
- **Issue lines** keep `BatchId` null unless overridden. Submit runs `BatchAllocator.Allocate`, which skips expired batches and breaks ties by earliest receipt, then **replaces each line with one row per batch**, all with the same `LineNo`.

### 2.6 Stock count

- **Create** (`warehouseId`, `isOpening`): loads every (product, batch) row with a non-zero balance in the warehouse into `SystemQuantity`. Tracked products are loaded per batch; untracked products as one row summed across their implicit batches. Opening counts also list every active product.
- **Update:** `CountedQuantity` per row. Opening rows may add a value, a supplier, a batch number and an expiry.
- **Submit:** the existing compare-and-set logic from `ConfirmAdjustmentHandler` is ported as is:
  - stale snapshot → `StockCount.StockChangedSinceCount`;
  - an untracked decrease is taken oldest batch first;
  - an untracked increase goes into the unattributed implicit batch, except in an opening count, where the given supplier and value are used;
  - the `AdjustmentApprovalThreshold` second-confirmer rule applies;
  - ledger type `Adjustment`, `SourceDocumentType = "StockCount"`.
- **Cancel** a submitted count: reversals, only if those quantities are still in place.

### 2.7 API (all under `/api/inventory`)

| Route | Permission | Notes |
|---|---|---|
| `GET stock-entries` | `StockEntries.View` | Filters: `type`, `purpose`, `status`, `warehouseId` (source **or** target), `supplierId`, `familyId`, `kitchenId`, `fromDate`, `toDate`, `q` (number/party), `page`, `pageSize` (default 20). Warehouse-scoped. Each row includes line count, total quantity and party name |
| `GET stock-entries/{id}` | View | Header, user lines, **actual batch rows**, ledger rows, attachments, allowed actions |
| `POST stock-entries` | `StockEntries.Create` (+ `Submit` when `submit: true`) | Header and all lines in one body. Returns `{ id, number, status }` |
| `PUT stock-entries/{id}` | Create | Draft only; replaces header and lines |
| `DELETE stock-entries/{id}` | Create | Draft only (soft) |
| `POST stock-entries/{id}/submit` | `StockEntries.Submit` | |
| `POST stock-entries/{id}/receive` | `StockEntries.Receive` | `{ items?: [{itemId, receivedQuantity}], reason? }` (InTransit, KitchenReturn Draft) |
| `POST stock-entries/{id}/cancel` | `StockEntries.Cancel` | `{ reason }` |
| `POST stock-entries/{id}/amend` | Create | Cancelled only → new Draft id |
| `POST/DELETE stock-entries/{id}/attachments[/{attId}]` | `StockEntries.Attach` | |
| `GET stock-entries/allocation-preview` | View | `?warehouseId&productId&quantity&source…` → FEFO rows (the "available / batch" column in the form) |
| `GET/POST/PUT stock-counts[...]`, `/{id}/submit`, `/{id}/cancel` | `StockCounts.View/Create/Submit` | |

Scope:
- Every list uses new `ApplyWarehouseScope(IQueryable<StockEntry>)` (source **or** target) and `ApplyWarehouseScope(IQueryable<StockCount>)`.
- Writes use `EnsureWarehouseWritableAsync` on the warehouse being moved: source for Issue and Transfer submit, target for Receipt and Receive.
- A one-step Transfer needs the **source writable and the target at least visible**; `OperateAll` allows anything.
- Record any AMS0002 pragma the session adds.

---

## 3. Sessions in detail

### S0: survey, baseline and lock-in (no production code changes)

1. Branch `inventory-simplify` from `master` in both repos.
2. **Touchpoint inventory.** Grep the whole solution and the web app for every use of these:
   - DbSets: `StockReceipts`, `StockReceiptItems`, `Distributions`, `DistributionItems`, `DistributionProofFiles`, `StockReturns`, `StockReturnItems`, `StockTransfers`, `StockTransferItems`, `StockAdjustments`, `StockAdjustmentItems`, `KitchenIssues`, `KitchenIssueItems`, `KitchenReturnReceipts`, `KitchenReturnReceiptItems`;
   - the domain types and contract types;
   - the routes;
   - the permission constants;
   - `SourceDocumentType` string literals.

   Record one table in PROGRESS `## INV2-S0`: **file → what it reads/writes → the session that changes it**. Expect at least `KitchenStoreStockReader`, `KitchenCostingReaders`, `InventoryBeneficiaryUsageProbe`, `InventoryFamilyRestructureBlockerProbe`, `FamilyMergedLendingHandler`, `MaterialsReturnedFromKitchenHandler`, `KitchenPurchaseRequestedHandler`, `InventoryDiscoverySources`, `GetInventoryDocuments`, the four report files, `GetInventoryDashboard`, `WarehouseKitchenLink`, `ReturnableBatchResolver`, `WarehouseScopeExtensions`, `InventoryDocumentKinds`, `PurchaseOrderReceiving`, `VendorReceiptEvents`, Lending (`SourceReceiptId`), plus **other modules** (Kitchen, Finance, Beneficiaries) and the web `data/inventory/*` services. Anything not on that list is a finding; add it.
3. **ContributionKinds consumers.** Confirm D8 holds; if Finance or anything else reads the kind beyond `StockReceived`, record it.
4. **Settings in use.** List which of the 13 keys are read anywhere. Do **not** remove any key in this plan unless it becomes unread after S6.
5. **Baseline snapshot** for S5, written to `scripts/inv2/baseline/`, using SQL scripts kept in the repo:
   - `stock.csv` = `SELECT "ProductId","WarehouseId","BatchId","Quantity" FROM inv."Stock" ORDER BY 1,2,3`;
   - row counts per old table and per status;
   - `SUM(Quantity)` of the ledger per (product, warehouse);
   - count of ledger rows per `SourceDocumentType`.

   Run it against the dev database and also produce the script to run against production before deploying.
6. Write `## INV2` in CLAUDE.md: decisions D1–D10 and "the old document code is history after S6".

**Exit:** the touchpoint table is complete; the baseline scripts exist and have run on dev; there are no code changes outside `scripts/`, PROGRESS.md and CLAUDE.md; commit `INV2-S0`.

### S1: schema and domain (additive)

1. **Domain** (`Inventory.Domain/StockEntries/`):
   - `StockEntry` aggregate with `Create(type, purpose, …)` validating the §2.2 matrix (`Result` errors), plus `ReplaceHeader`, `Submit(employeeId, nowUtc)`, `MarkInTransit`, `Receive`, `Cancel(employeeId, reason, nowUtc)`, `Delete` (Draft only) and `CreateAmendment()`;
   - `StockEntryItem` with `SplitInto(batchId, qty)` support;
   - enums `StockEntryType`, `StockEntryPurpose`, `StockEntryStatus`, `StockSource` (reuse the DistributionSource values);
   - errors in `StockEntryErrors`.
2. `StockCount`, `StockCountItem`, `CountReason`, `StockCountErrors`. `Attachment`.
3. Configurations, plus the CHECK constraints from §2.2 written as raw SQL in the configuration (`HasCheckConstraint`), and the indexes. `xmin` on the mutable tables.
4. `Warehouse.RequireReceiving` with `SetRequireReceiving`; `Product` default; `ProductBatch.SourceEntryId`; `LendableUnit.SourceEntryId`.
5. Sequences, and `DocumentNumbering` keys `IN`, `OUT`, `TRF`, `CNT`.
6. One migration, `INV2_S1_StockEntries`. Use the repo's real migration procedure as CLAUDE.md records it (dev database, never a scratch database through the factory).
7. Error codes get both `.resx` files.

**Exit:**
- the build is green with 0 analyzer warnings;
- `\dt inv.*` shows the new tables, and `\d` shows each CHECK constraint;
- an INSERT breaking each CHECK constraint is rejected (prove three of them in psql: an Issue without a source warehouse, a Transfer with the same source and target, a Loss without a reason);
- the old endpoints behave as before (one smoke proof per old document type through the runner);
- commit `INV2-S1`.

### S2: Stock Entry commands and queries

1. Feature folders `Features/StockEntries/{Create,Update,Delete,Submit,Receive,Cancel,Amend,GetList,GetById,AllocationPreview,Attachments}/`. Command and query records go in `Inventory.Contracts/StockEntries/`.
2. `StockEntrySubmitter` (Application, internal) implements §2.4 by **porting** the gate and effect logic from:
   - `ConfirmStockReceipt` and `GetOrCreateReceivedBatchAsync`;
   - `ConfirmDistribution` and `DistributionReallocator`;
   - `ConfirmKitchenIssue`, `ConfirmReturn`, `DispatchTransfer`, `ReceiveTransfer`, `ReceiveKitchenReturnReceipt`.

   Copy behaviour, not the file shapes. Keep every numbered fix comment that still applies (INV-FIX-*, RV3, LR-FIX-*, KS-*), with the original id, so its history can be traced.
3. `StockEntryCanceller` ports `CancelStockReceipt`, `CancelDistribution`, `CancelReturn` and `CancelTransfer`. This includes the lendable-unit voiding and the closed-short PO lock.
4. Ledger: extend `StockTransactionWriter` call sites with `"StockEntry"`. Reversals use the existing `Reverse`.
5. Scope: two new `ApplyWarehouseScope` overloads and the guard calls.
6. Endpoints (`StockEntryEndpoints.cs`) with the **new permission constants added now** (S6 removes the old ones). Permissions: `Inventory.StockEntries.{View,Create,Submit,Receive,Cancel,Attach}` and `Inventory.StockCounts.{View,Create,Submit}`. Register them in `InventoryPermissionSource` and update the asserted Inventory count. **Grant them in the existing role seeds** to the roles that hold the matching old permissions (mapping in §4).
7. The old endpoints **stay and keep working** in S2; both models run side by side until S5.

**Proofs (runner `inv2`, at least these):**
- one Save & Submit request for each of the 10 purposes;
- a FEFO split across two batches → two item rows sharing a `LineNo`;
- an expired batch is skipped;
- an override without permission → 403 or 409, with the existing code;
- insufficient stock → 409, and **no partial movement**;
- a family issue from a kitchen store → refused;
- a kitchen issue whose request was closed after the draft → refused at submit;
- a receipt with a PO mismatch → refused;
- Purchase submit → a `VendorReceiptConfirmed` outbox row; cancel → `VendorReceiptCancelled`;
- a lendable receipt creates N units; cancel voids them; cancel is refused after a unit was lent;
- a family return linked above the cap → refused; unlinked → accepted;
- a one-step transfer changes both warehouses; a two-step transfer goes InTransit, then a short receive → Submitted plus an auto Loss entry;
- cancel a receipt after part of it was issued → `AlreadyMovedOn`;
- amend → a new draft numbered `-1`;
- out-of-scope warehouse id → 404 on every route;
- a stock checksum before and after each cancel equals the original.

**Exit:** all proofs pass; AMS0001 and AMS0002 are green; commit `INV2-S2`.

### S3: Stock Count

The §2.6 behaviour, with endpoints and the `inv2` proofs:
- an opening count creates batches carrying value and supplier;
- a periodic count posts only the differences;
- a stale snapshot is refused;
- the threshold second confirmer works (0 = off);
- the untracked oldest-first decrease works;
- cancel reverses.

**Exit:** proofs pass; commit `INV2-S3`.

### S4: re-wire the consumers

Point every touchpoint from the S0 table at `StockEntries` and `StockCounts`. **Keep public contract shapes** (Kitchen, Finance, Beneficiaries) unless S0 found that a contract exposes old document ids by name; in that case, keep the property and fill it with the entry id.

| Consumer | Change |
|---|---|
| `MaterialsReturnedFromKitchenHandler` | Creates a **Draft Receipt/KitchenReturn** entry (ExternalRef = the kitchen return) instead of a `KitchenReturnReceipt` |
| Kitchen-requests screen and API ("create issue from request") | Creates a Draft Issue/Kitchen with `KitchenRequestId`. Request progress keeps working off the same event |
| `KitchenStoreStockReader`, `KitchenCostingReaders`, `WarehouseKitchenLink` (draft lock) | Read entries with purpose Kitchen / KitchenReturn / Purchase |
| `InventoryBeneficiaryUsageProbe`, `InventoryFamilyRestructureBlockerProbe`, `FamilyMergedLendingHandler` (and any family-merge re-pointing of distributions) | Read and update `StockEntries.FamilyId` / `BeneficiaryId` |
| `InventoryDiscoverySources` (global search) | Search entry numbers and parties |
| `GetInventoryDocuments` + `InventoryDocumentKinds` | Becomes a thin alias over `GET stock-entries` (kept until S8 removes the web caller), or is removed if S0 shows the web as its only caller |
| Reports (13) + dashboard | Port each query. Ledger-based reports should not change. Per-document reports (distributions by beneficiary, supplier/donor history, kitchen issues…) read `StockEntries` + items. Record any report whose output changes and why |
| Jobs (low stock, expiry) | Verify unchanged |
| `PurchaseOrderReceiving`, `KitchenPurchaseRequestedHandler` | Receipts are `StockEntries` (Purpose Purchase or Donation with `PurchaseOrderId`) |
| Lending | `LendableUnits.SourceEntryId` written by receipt submit and read by its readers |
| `ReturnableBatchResolver` | Resolves batches from a linked Issue/Family |

**Exit:**
- every touchpoint in the S0 table is ticked;
- the Kitchen flow proof runs end to end on the new model: request → issue → kitchen receives → kitchen returns → inventory receives;
- the Finance flow proof: purchase receipt → draft expense → cancel;
- every report returns 200 with and without the date and warehouse filters (the old B7 lesson);
- commit `INV2-S4`.

### S5: data migration

One EF migration, `INV2_S5_MigrateDocuments`, written as SQL (`migrationBuilder.Sql`) inside **one transaction**:

1. Insert into `StockEntries` / `StockEntryItems` with the **same `Id`s and numbers**:

| Old | New | Mapping |
|---|---|---|
| `StockReceipts` (+items) | Receipt / Donation or Purchase (Purchase when the supplier type is Vendor) | target = WarehouseId; Draft → Draft, Confirmed → Submitted, Cancelled → Cancelled. Item `BatchId` comes from the ledger rows of that receipt (one item row per ledger row; draft lines keep `BatchNumber` and `BatchId` null) |
| `Distributions` (+items) | Issue / Family | source = WarehouseId; `Source` → `StockSource`; items already carry `BatchId` |
| `DistributionProofFiles` | `Attachments` (Proof) | Same file paths |
| `StockReturns` FromBeneficiary / ToSupplier | Receipt / FamilyReturn (`SourceEntryId` = `SourceDistributionId`) or Issue / SupplierReturn | |
| `StockTransfers` (+items) | Transfer | Dispatched → InTransit; Received → Submitted, with `ReceivedQuantity` and `Reason` = DiscrepancyReason |
| `KitchenIssues` (+items) | Issue / Kitchen | `KitchenRequestId` = RequestId |
| `KitchenReturnReceipts` (+items) | Receipt / KitchenReturn | Pending → Draft; Received → Submitted; ExternalRef = source return |
| `StockAdjustments` (+items) | **`StockCounts`** with the same Id and number, `Reason` mapped one to one | Draft → Draft |

2. `UPDATE inv."StockTransactions" SET "SourceDocumentType" = 'StockEntry' | 'StockCount'` for the mapped types. Ids are unchanged. **The immutability trigger blocks UPDATE**, so the migration must disable that one trigger for this statement and re-enable it in the same transaction. Record this as the **single sanctioned exception**, and prove the trigger is active again afterwards.
3. Backfill `ProductBatches.SourceEntryId` and `LendableUnits.SourceEntryId` from `SourceReceiptId`.
4. Move the 15 old tables into schema **`inv_legacy`** (`ALTER TABLE … SET SCHEMA`); don't drop them (D9). Remove their DbSets and configurations from `InventoryDbContext`.
5. Post-checks inside the migration; any failure raises and the whole migration rolls back:
   - every `StockTransactions` row with type StockEntry or StockCount resolves to an existing row;
   - the count of new rows per status equals the old count per status, for each mapping;
   - `inv."Stock"` is untouched (the migration doesn't write to it).

**Exit:**
- `scripts/inv2/verify.sql` diffs against the S0 baseline: stock balance and ledger sums are identical, and row counts map one to one;
- the S2 and S3 proofs pass again on the migrated data, and so do the S4 flows;
- the old routes are gone or return 404;
- a rehearsal on a **copy of production** (a restored backup) passes;
- the steps are written down in `deploy/INV2-MIGRATION.md`: backup → baseline script → migrate → verify script → rollback (restore the backup);
- commit `INV2-S5`.

### S6: permissions, settings and cleanup

1. One-time seed step **`Seed.InventorySimplifyV1`**, idempotent and with a persistent marker:
   - for every role, user claim and override holding an old permission, grant the mapped new one (§4);
   - then delete the old claims (the FIX-5 rule).

   Remove the old constants from `InventoryPermissions`, update the asserted count, and print the before and after permission count per role in PROGRESS.
2. Delete the old Application features, endpoints, contracts, domain classes, errors (and their `.resx` entries), `InventoryDocumentKinds`, the per-document scope overloads and the dead handlers. Integration events that are still published stay. `DistributionEntitlementOverridden` stays `[Obsolete]` (K0).
3. Settings: remove only the keys S0 found unread after this change, with a seed step that deletes their rows. `RequireDistributionProof` now gates Issue/Family.
4. `scripts/check-*` and `format-check.sh` pass. The AMS0002 suppression count is reported (expected to fall).

**Exit:**
- the build is green;
- `grep` finds no reference to the old types outside `Migrations/` and `inv_legacy`;
- a role-by-role permission table appears in PROGRESS;
- a login as each seeded role proves its menu permissions;
- commit `INV2-S6`.

### S7: web, stock entries

Match `INVENTORY-SIMPLE-PROTOTYPE.html` (same tokens; Arabic RTL; responsive on phone, tablet and desktop) and the UI-A decisions already in the app (sidebar, numbered pagination, default page size 20).

1. `data/inventory/stock-entries-api.service.ts` plus models, read verbatim from the S2 contracts.
2. `features/inventory/stock-entries/`:
   - **List:** type segment (All / Receipt / Issue / Transfer with counts), status, warehouse (the header scope selector), party, date range and search; the metric row; numbered pagination; the "+ حركة جديدة" menu with three types and shortcuts (issue to family, issue to kitchen).
   - **Form (full page, not a drawer):**
     - type cards, then purpose chips, then header fields that change with the purpose (§2.2);
     - an editable line grid: product, unit, quantity, available stock and batch for Issue and Transfer (filled from `allocation-preview`), batch number, expiry and value for Receipt;
     - totals;
     - **Save & Submit** as the primary button (`submit: true`), with Save draft and Delete draft.
   - **View:** header, actual batch rows, ledger rows, attachments; actions Receive, Cancel (a dialog with a required reason), Amend and Print.
3. Routes `/inventory/stock-entries`, `/inventory/stock-entries/new?type=&purpose=&familyId=&kitchenId=&requestId=` and `/inventory/stock-entries/:id`, each with `permissionGuard`.
4. Errors are shown through the existing problem-details mapping (server text is Arabic).

**Exit:**
- `ng build` and lint are green;
- a manual walkthrough of every purpose against the S5 dev database, recorded in PROGRESS with screenshots at 1440, 768 and 390 px;
- no horizontal scroll at 390 px except inside the line grid;
- commit `INV2-S7` (web repo).

### S8: web, count, cross-links and cleanup

1. The `stock-counts` list and page (load → counted → differences → submit; the opening-balance variant).
2. Cross-links:
   - the family profile's distributions tab reads entries with `familyId`, and its "صرف" button opens the form with the family filled in;
   - the kitchen requests list's "إنشاء إذن صرف" opens the form with `purpose=Kitchen&requestId`;
   - the kitchen returns waiting list = Draft KitchenReturn entries, with a **Receive** dialog;
   - the purchase order's "استلام" opens a Purchase receipt with the PO lines;
   - the warehouse drawer gets a `RequireReceiving` toggle;
   - the product drawer reflects the new batch-tracking default;
   - the inventory dashboard's drafts and in-transit cards link to filtered lists.
3. Nav, matching the prototype: Stock entries · Stock count · Purchase orders · Lending · Stock balance · Batches · Ledger · Reports · Setup.
4. **Delete** the old feature folders (receipts, distributions, transfers, adjustments, returns, kitchen-issues, kitchen-returns, documents) and their `data/inventory/*` services; update `app.pages.ts`, `report-registry.ts` and the badge sources.

**Exit:**
- `ng build` and lint are green;
- no import of a deleted service remains;
- every nav item opens for a role that holds its permission and is hidden otherwise;
- commit `INV2-S8`.

### S9: final review and drop of `inv_legacy`

Runs only after the owner has checked S5–S8 on dev **and** on the production rehearsal.

- A migration drops schema `inv_legacy` and the columns `ProductBatches.SourceReceiptId` and `LendableUnits.SourceReceiptId`.
- A whole-branch self-review against this plan, written up as `INV2-IMPLEMENTATION-NOTES.md`: every decision honoured, the deviations, and the follow-ups. This is the ground for the bulk-distribution phase, which only **adds** `BulkDistributionId` + `PackageCount` to `StockEntries` plus three new tables.
- Update README and docs. Final PROGRESS and CLAUDE.md entries, recording that the old document model is history.

**Exit:** build green in both repos; the full `inv2` runner passes; commit `INV2-S9`.

---

## 4. Permission mapping (S2 grants, S6 removes)

| Old permission(s) | New |
|---|---|
| `Receipts.View`, `Distributions.View`, `Returns.View`, `Transfers.View`, `Adjustments.View`, `KitchenIssues.View`, `KitchenReturns.View` | `StockEntries.View` (and `StockCounts.View` from `Adjustments.View`) |
| `Receipts.Create/Update`, `Distributions.Create/Update`, `Returns.Create`, `Transfers.Create`, `KitchenIssues.Create` | `StockEntries.Create` |
| `Receipts.Confirm`, `Distributions.Confirm`, `Returns.Confirm`, `Transfers.Dispatch`, `KitchenIssues.Confirm` | `StockEntries.Submit` |
| `Transfers.Receive`, `KitchenReturns.Receive` | `StockEntries.Receive` |
| `Receipts.Cancel`, `Distributions.Cancel`, `Returns.Cancel`, `Transfers.Cancel`, `KitchenIssues.Cancel` | `StockEntries.Cancel` |
| `Distributions.AttachProof` | `StockEntries.Attach` |
| `Adjustments.Create` / `Adjustments.Confirm` | `StockCounts.Create` / `StockCounts.Submit` |
| Unchanged | `Products.*`, `Categories.*`, `Units.*`, `Warehouses.*`, `Stock.*`, `Batches.*`, `Transactions.View`, `Lending.*`, `Retirement.*`, `PurchaseOrders.*`, `Reports.*`, `Dashboard.View`, Settings |

A role that held a View-only permission on one old document type gets `StockEntries.View` for every type. **This widens visibility, and the owner accepts it:** warehouse scope still limits rows. If the owner later wants restriction by purpose, that is a follow-up (`StockEntries.View.<Purpose>`), not part of this plan.

## 5. Risks

| Risk | Mitigation |
|---|---|
| The migration corrupts the ledger link | Same ids; one transaction; post-checks inside the migration; baseline diff; rehearsal on a production copy; old tables kept in `inv_legacy` until S9 |
| A ported gate is silently dropped | S2 ports from the named handlers and keeps their fix ids; the proofs list mirrors the old ones |
| Kitchen or Finance break | Contracts and event payloads are kept; end-to-end flow proofs in S4 |
| Reports drift | Every report proved with filters; output differences recorded |
| Permission regression | A seed step with a persistent marker; a before and after table per role |
| Users lose their bearings in the UI | The prototype is the specification; the shortcuts keep the old entry points (issue to family, kitchen request → issue) |
