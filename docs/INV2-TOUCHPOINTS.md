# INV2 touchpoints (S0)

Every file that reads or writes the old Inventory document model, and the INV2 session that changes it. S4 ticks the
consumer rows, S5 removes the old Inventory code (owner amendment A3), S6 removes the old permissions/codes, S7/S8 the
web. Detailed per-file evidence (API sweep, file:line) follows the table; the web inventory is at the end.

## Session map (one row per area; detail below)

| Area / file(s) | Reads / writes | Session | Done |
|---|---|---|---|
| `InventoryDbContext` DbSets (15 old sets) | old tables | S1 adds new sets; S5 removes old ones (tables → `inv_legacy`) | |
| Old features: `Features/{Receiving,Distribution,Returns,Transfers,Adjustments,KitchenIssues,KitchenReturns,Documents}` | old tables (all writes) | S2/S3 port; S5 deletes | |
| Old endpoints: `Receiving/Distribution/Return/Transfer/Adjustment/KitchenIssue/KitchenReturnReceipt/InventoryDocumentsEndpoints.cs` | routes | S5 deletes (old routes 404) | |
| Old contracts: `Inventory.Contracts/{Receiving,Distribution,Returns,Transfers,Adjustments,KitchenIssues,KitchenReturns,Documents}` | DTOs/commands | S5 deletes (P1: Contracts read by other modules keep their shapes) | |
| Old domain: `Inventory.Domain/{Receiving,Distribution,Returns,Transfers,Adjustments,KitchenIssues}` + status enums | entities | S5 deletes | |
| `InventoryPermissions` Receipts/Distributions/Returns/Transfers/Adjustments/KitchenIssues/KitchenReturns | permission strings | S2 adds new + `Seed.InventorySimplifyGrantsV1`; S6 removes old | |
| Hr seeders granting the old permissions (`RoleClaimSeeder`, `InventoryRoleSeeder`, `KitchenRoleSeeder`, `FinanceRoleSeeder`) | role claims | S2 (grants), S6 (removal step) | |
| `Infrastructure/IntegrationEvents/MaterialsReturnedFromKitchenHandler` | writes KitchenReturnReceipts | S4 → Draft Receipt/KitchenReturn entry | |
| `KitchenPurchaseRequestedHandler`, `PurchaseOrderReceiving`, PO features | receipts linked to PO | S4 | |
| `KitchenStoreStockReader`, `KitchenCostingReaders`, `WarehouseKitchenLink`, `Features/KitchenStores/*` | receipts, kitchen issues | S4 | |
| `Infrastructure/Beneficiaries/*` probes (usage, restructure blocker), `FamilyMergedLendingHandler` | distributions, returns | S4 | |
| `Infrastructure/Discovery/InventoryDiscoverySources` | document numbers | S4 | |
| `Features/Reports/*` (13 reports) + `GetInventoryDashboard` | documents + ledger | S4 | |
| `ReturnableBatchResolver` | distribution items | S4 | |
| `Access/WarehouseScopeExtensions` (per-document overloads) | scope | S2 adds new overloads; S5 removes old | |
| Lending: `LendableUnit.SourceReceiptId`, `ConfirmStockReceipt` unit creation, `LendableStockGap.OpenDocumentsAsync` | receipts, all doc types | S2 (`SourceEntryId`), S4, S5 backfill | |
| Finance `FinancialTransaction.SourceReceiptId` + `VendorReceiptConfirmed/Cancelled` (payload `ReceiptId`) | receipt id | P1: payload unchanged, filled with the entry id (S2) | |
| Kitchen `KitchenDelivery.SourceIssueId/Number`, `MaterialsIssuedToKitchen` (payload issue id/number) | kitchen issue id | P1: unchanged, filled with the entry id/number (S2) | |
| Kitchen `DocumentRef`/`PurchaseOrderReceiptRef`/`SeasonReceiptRef`, `ProductionReportBuilder` ("StockReceipt" literal), `KitchenCsvLabels` | receipt id/number, literal | S4 | |
| `ScopeAnalyzer` watched type names | analyzer | S1 adds `StockEntry`/`StockCount`; S5 removes old | |
| Proof runners using old routes (see §10) | old routes | S5 (re-pointed or recorded) | |
| Web (`association_web`) — see the last section | old routes, permissions | S7, S8 | |

All paths are relative to `/home/user/association_api/`. I did not read anything under `*/Migrations/*`; those files are only counted (last section).

## 0. What the DbContext actually contains

From `src/Modules/Inventory/Inventory.Infrastructure/InventoryDbContext.cs`. The DbSet names match your list exactly.

| line | DbSet | table | domain type |
|---|---|---|---|
| 56 | `StockReceipts` | `inv."StockReceipts"` | `Inventory.Domain.Receiving.StockReceipt` |
| 57 | `StockReceiptItems` | `inv."StockReceiptItems"` | `StockReceiptItem` (FK `ReceiptId`) |
| 59 | `Distributions` | `inv."Distributions"` | `Inventory.Domain.Distribution.Distribution` |
| 60 | `DistributionItems` | `inv."DistributionItems"` | `DistributionItem` (FK `DistributionId`) |
| 61 | `DistributionProofFiles` | `inv."DistributionProofFiles"` | `DistributionProofFile` (FK `DistributionId`) |
| 63 | `StockTransfers` | | `Inventory.Domain.Transfers.StockTransfer` |
| 64 | `StockTransferItems` | | `StockTransferItem` (FK `TransferId`) |
| 66 | `StockAdjustments` | | `Inventory.Domain.Adjustments.StockAdjustment` |
| 67 | `StockAdjustmentItems` | | `StockAdjustmentItem` (FK `AdjustmentId`) |
| 69 | `StockReturns` | | `Inventory.Domain.Returns.StockReturn` (`SourceDistributionId` FK goes to Distributions) |
| 70 | `StockReturnItems` | | `StockReturnItem` (FK `ReturnId`) |
| 74 | `KitchenIssues` | | `Inventory.Domain.KitchenIssues.KitchenIssue` |
| 75 | `KitchenIssueItems` | | `KitchenIssueItem` (FK `IssueId`) |
| 76 | `KitchenReturnReceipts` | | `KitchenReturnReceipt` (`SourceReturnId`/`SourceReturnNumber` hold Kitchen's KitchenMaterialReturn) |
| 77 | `KitchenReturnReceiptItems` | | `KitchenReturnReceiptItem` (FK `ReceiptId`, `SourceBatchId`) |

Enums in `Inventory.Domain/Enums/`:
- `ReceiptStatus`, `DistributionStatus`, `ReturnStatus`, `AdjustmentStatus`, `KitchenIssueStatus`: Draft=1, Confirmed=2, Cancelled=3.
- `TransferStatus`: Draft=1, Dispatched=2, Received=3, Cancelled=4.
- `KitchenReturnReceiptStatus`: Pending=1, Received=2.
- `ReturnDirection`: FromBeneficiary=1, ToSupplier=2.
- `DistributionSource`: Any=0, Supplier=1, Association=2.
- `AdjustmentReason`: Damaged=1, Lost=2, Expired=3, PhysicalCountDifference=4, DataEntryError=5, TransitLoss=6, Other=7.
- `StockTransactionType`: Receipt=1, Distribution=2, Transfer=3, Adjustment=4, Return=5, Reversal=6, KitchenIssue=7, KitchenReturn=8, LendingOut=9, LendingReturn=10, Retirement=11.

`InventoryDocumentKinds.StatusName` (Infrastructure/Access/InventoryDocumentKinds.cs:32-37) relies on Receipt, Distribution, Return and KitchenIssue sharing the byte codes 1/2/3.

Old number formats (`DocumentNumbering.NextAsync`, sequence `inv.<seq>`, output `PREFIX_000001`):

| sequence | prefix | written at |
|---|---|---|
| `rcv_number_seq` | `RCV` | Receiving/CreateStockReceipt.cs:91 |
| `dst_number_seq` | `DST` | Distribution/CreateDistribution.cs:70 |
| `ret_number_seq` | `RET` | Returns/CreateReturn.cs:119 |
| `trf_number_seq` | `TRF` | Transfers/CreateTransfer.cs:48 |
| `adj_number_seq` | `ADJ` | Adjustments/CreateAdjustment.cs:57 and Transfers/ReceiveTransfer.cs:173 (transit-loss adjustment) |
| `kis_number_seq` | `KIS` | KitchenIssues/CreateKitchenIssue.cs:89 |
| `krr_number_seq` | `KRR` | Infrastructure/IntegrationEvents/MaterialsReturnedFromKitchenHandler.cs:41 |

---

## 1. Inventory module

### 1a. Inventory.Domain
| file | reads/writes | module |
|---|---|---|
| Inventory.Domain/Receiving/StockReceipt.cs | type definition. Fields: ReceiptNumber, SupplierId, WarehouseId, ContributionKindId (:36, set :25/:114), PurchaseOrderId (:48), SeasonId (:54) | Inventory |
| Inventory.Domain/Receiving/StockReceiptItem.cs | type definition, `ReceiptId` :26 | Inventory |
| Inventory.Domain/Distribution/Distribution.cs | type definition. Fields: DistributionNumber, FamilyId (:35, set :26/:106), WarehouseId, ProofFileId, SourceSupplierId, Source (enum `DistributionSource`) | Inventory |
| Inventory.Domain/Distribution/DistributionItem.cs | type definition, `DistributionId` :22 | Inventory |
| Inventory.Domain/Distribution/DistributionProofFile.cs | type definition, `DistributionId` :30 | Inventory |
| Inventory.Domain/Returns/StockReturn.cs | type definition. Fields: FamilyId :24, SourceDistributionId :44, Direction | Inventory |
| Inventory.Domain/Returns/StockReturnItem.cs | type definition | Inventory |
| Inventory.Domain/Transfers/StockTransfer.cs, StockTransferItem.cs | type definitions | Inventory |
| Inventory.Domain/Adjustments/StockAdjustment.cs, StockAdjustmentItem.cs | type definitions | Inventory |
| Inventory.Domain/KitchenIssues/KitchenIssue.cs | type definition. Fields: Number, WarehouseId, KitchenId, RequestId (Kitchen MaterialRequest id) | Inventory |
| Inventory.Domain/KitchenIssues/KitchenIssueItem.cs | type definition, `IssueId` | Inventory |
| Inventory.Domain/KitchenIssues/KitchenReturnReceipt.cs | type definition. Fields: SourceReturnId :31, SourceReturnNumber :32 | Inventory |
| Inventory.Domain/KitchenIssues/KitchenReturnReceiptItem.cs | type definition, `ReceiptId` :23, `SourceBatchId` | Inventory |
| Inventory.Domain/Enums/{ReceiptStatus,DistributionStatus,DistributionSource,ReturnStatus,ReturnDirection,TransferStatus,AdjustmentStatus,AdjustmentReason,KitchenIssueStatus,KitchenReturnReceiptStatus,StockTransactionType}.cs | enums (values above) | Inventory |
| Inventory.Domain/Errors/{ReceivingErrors,DistributionErrors,ReturnErrors,TransferErrors,AdjustmentErrors,KitchenIssueErrors,KitchenReturnReceiptErrors}.cs | error codes `Receipt.*`, `Distribution.*`, `Return.*`, `Transfer.*`, `Adjustment.*`, `KitchenIssue.*`, `KitchenReturnReceipt.*` (ReceivingErrors :20/:46 are the ContributionKind errors) | Inventory |
| Inventory.Domain/Batches/ProductBatch.cs | `SourceReceiptId` :34 (set :25), points at StockReceipt | Inventory |
| Inventory.Domain/Lending/LendableUnit.cs | `SourceReceiptId` :35 (set :76), points at StockReceipt | Inventory |
| Inventory.Domain/Lending/LendingReturn.cs | name match only (comment/naming), no old-document reference found | Inventory |
| Inventory.Domain/Stock/StockTransaction.cs | `SourceDocumentType` (string, :53) and `SourceDocumentId`, a polymorphic pointer to the old documents | Inventory |
| Inventory.Domain/SettingKeys.cs | setting keys (section 9) | Inventory |
| Inventory.Domain/Lookups/ContributionKind.cs | `RoutesToInventory` :35 (section 8) | Inventory |

### 1b. Inventory.Contracts
| file | contents | module |
|---|---|---|
| Inventory.Contracts/Receiving/ReceivingContracts.cs | StockReceiptItemDetail (has `ReceiptId` :31), StockReceiptSummary, StockReceiptDetail (ContributionKindId :10/:14), GetStockReceipts(Query), GetStockReceiptQuery, CreateStockReceiptCommand (:24 ContributionKindId), UpdateStockReceiptHeaderCommand (:28), Add/Update/RemoveStockReceiptItemCommand, Confirm/CancelStockReceiptCommand | Inventory |
| Inventory.Contracts/Distribution/DistributionContracts.cs | DistributionItemDetail, DistributionSummary, DistributionDetail, GetDistributions(Query), GetDistributionQuery, GetBeneficiaryDistributionHistoryQuery, Create/UpdateDistributionHeaderCommand, DistributionSourceItem, GetDistributionSourcesQuery, AvailableStockRow, GetDistributionAvailableStockQuery, AddDistributionItemCommand (:57 DistributionId), RemoveDistributionItemCommand, Confirm/CancelDistributionCommand, Upload/RemoveDistributionProofCommand (:66/:68) | Inventory |
| Inventory.Contracts/Returns/ReturnContracts.cs | ReturnItemDetail, ReturnSummary, ReturnDetail (`SourceDistributionId` :13), GetReturns(Query), GetReturnQuery, CreateReturnCommand (:23 SourceDistributionId), Add/RemoveReturnItemCommand, Confirm/CancelReturnCommand | Inventory |
| Inventory.Contracts/Transfers/TransferContracts.cs | TransferItemDetail, TransferSummary, TransferDetail, GetTransfers(Query), GetTransferQuery, CreateTransferCommand, Add/RemoveTransferItemCommand, DispatchTransferCommand, ReceiveTransferItem (:32 **TransferItemId**), ReceiveTransferCommand, CancelTransferCommand | Inventory |
| Inventory.Contracts/Adjustments/AdjustmentContracts.cs | AdjustmentItemDetail, AdjustmentSummary, AdjustmentDetail, GetAdjustments(Query), GetAdjustmentQuery, CreateAdjustmentCommand, Add/RemoveAdjustmentItemCommand, Confirm/CancelAdjustmentCommand | Inventory |
| Inventory.Contracts/KitchenIssues/KitchenIssueContracts.cs | KitchenIssueItemDetail, KitchenIssueSummary, KitchenIssueDetail, GetKitchenIssues(Query), GetKitchenIssueQuery, CreateKitchenIssueCommand, Add/RemoveKitchenIssueItemCommand, Confirm/CancelKitchenIssueCommand | Inventory |
| Inventory.Contracts/KitchenReturns/KitchenReturnReceiptContracts.cs | KitchenReturnReceiptItemDetail, KitchenReturnReceiptSummary, KitchenReturnReceiptDetail, GetKitchenReturnReceipts(Query), GetKitchenReturnReceiptQuery, ReceiveKitchenReturnReceiptCommand (:22 ReceiptId), ReceiveKitchenReturnReceiptItemInput | Inventory |
| Inventory.Contracts/Documents/DocumentContracts.cs | InventoryDocumentRow, InventoryDocumentPage, GetInventoryDocumentsQuery | Inventory |
| Inventory.Contracts/Reports/ReportContracts.cs | StockMovementRow :22 (SourceDocumentType), SupplierHistoryRow :38 (ReceiptId, ReceiptNumber), DistributionReportRow :42 (DistributionId, DistributionNumber), BeneficiaryAssistanceRow :46, BatchTraceRow :77 (SourceDocumentType) | Inventory |
| Inventory.Contracts/Events/StockAlertEvents.cs | `StockReceived` :20 (ReceiptId, ContributionKindId; enqueued, no consumer found); `DistributionEntitlementOverridden` :26 (Obsolete, never enqueued, must stay deserializable); `PurchaseOrderReceived` :36 (published from receipt confirm/cancel) | Inventory |
| Inventory.Contracts/Lending/LendingContracts.cs | `LendableUnitDetail` :17 has `Guid? SourceReceiptId` | Inventory |
| Inventory.Contracts/IKitchenStoreStockReader.cs | `KitchenStorePendingReturn` / `KitchenStoreCloseState.PendingReturns` (from KitchenReturnReceipts); `IPurchaseOrderDirectory.GetReceiptsAsync` and `PurchaseOrderReceiptRef` (StockReceipts); `PurchaseOrderLineRef.ActualUnitValue` / `ValuedReceivedQuantity` (from StockReceiptItems) | Inventory |
| Inventory.Contracts/IKitchenCostingReaders.cs | `ISeasonInventoryReader.GetReceiptsAsync`, `SeasonReceiptRef`/`SeasonReceiptLine` (StockReceipts/Items); `UnitCostSources.LastReceipt` | Inventory |
| Inventory.Contracts/InventoryPermissions.cs | permission constants (section 5) | Inventory |
| Inventory.Contracts/ContributionKinds/ContributionKindContracts.cs, Lookups/ContributionKindLookupContracts.cs, BorrowedSettingsPermissions.cs | ContributionKind (section 8) | Inventory |

### 1c. Inventory.Application, per-document feature folders
Every file here is rewritten or removed. DbSet reads/writes are listed by line.

| file | reads/writes | module |
|---|---|---|
| Features/Receiving/CreateStockReceipt.cs | ContributionKinds read :60 (RoutesToInventory :73); `rcv_number_seq` :91; **write** `StockReceipts.Add` :106; permission Receipts.Create scope guard :40 | Inventory |
| Features/Receiving/UpdateStockReceiptHeader.cs | StockReceipts read/update :37; ContributionKinds :78/:92; scope guard :43/:64 | Inventory |
| Features/Receiving/StockReceiptItems.cs | StockReceipts :45/:152/:244; **write** StockReceiptItems :120/:146/:238/:261; scope guard :51/:158/:250 | Inventory |
| Features/Receiving/ConfirmStockReceipt.cs | StockReceipts :42; StockReceiptItems :59; ContributionKinds :65/:71; **writes** StockTransaction (`nameof(StockReceipt)`, Receipt) :129-130; ProductBatch.Create (SourceReceiptId) :255; LendableUnit.Create (SourceReceiptId, UnitEvent DocumentType "Receipt") :183-194; enqueues StockReceived :154; PurchaseOrderReceiving.ApplyAsync :158/:160; VendorReceiptEvents.ConfirmedAsync :164 | Inventory |
| Features/Receiving/CancelStockReceipt.cs | StockReceipts :38; reads StockTransactions with `SourceDocumentType == nameof(StockReceipt)` :76; voids LendableUnits by SourceReceiptId :99/:132-136 (DocumentType "Receipt"); StockReceiptItems :159; PurchaseOrderReceiving :160/:163; VendorReceiptEvents.CancelledAsync :174 | Inventory |
| Features/Receiving/GetStockReceipts.cs | read StockReceipts :31/:56, StockReceiptItems :75 | Inventory |
| Features/Receiving/VendorReceiptEvents.cs | enqueues Finance `VendorReceiptConfirmed` :43 and `VendorReceiptCancelled` :53 (ReceiptId, ReceiptNumber). Confirmed | Inventory, then Finance |
| Features/Distribution/CreateDistribution.cs | Distributions :39; `dst_number_seq` :70; DistributionSource :72-76; **write** :76 | Inventory |
| Features/Distribution/UpdateDistributionHeader.cs | Distributions :40/:53; DistributionItems :113; DistributionReallocator :116 | Inventory |
| Features/Distribution/AddDistributionItem.cs | Distributions :29/:44; **write** DistributionItems :108/:141 | Inventory |
| Features/Distribution/RemoveDistributionItem.cs | Distributions :19/:31; DistributionItems :25/:48 | Inventory |
| Features/Distribution/ConfirmDistribution.cs | Distributions :27/:45; DistributionItems :62; RequireDistributionProof setting :112; DistributionReallocator :121; **writes** StockTransaction `nameof(Distribution)` :170-171 | Inventory |
| Features/Distribution/CancelDistribution.cs | raw SQL `FOR UPDATE` on `inv."Distributions"` :38; Distributions :26/:40; reads StockReturns/StockReturnItems by SourceDistributionId :75-78; StockTransactions `nameof(Distribution)` :86 | Inventory |
| Features/Distribution/DistributionProof.cs | Distributions :30/:41/:125/:131; **write** DistributionProofFiles :69/:95/:156; file storage folder "Inventory/Distribution" :84 | Inventory |
| Features/Distribution/DistributionReallocator.cs | DistributionItems :114-115; DistributionSource :43/:101 | Inventory |
| Features/Distribution/DistributionSourceFilter.cs, DistributionSourceRules.cs | DistributionSource enum | Inventory |
| Features/Distribution/GetDistributionSources.cs | Distributions :20/:96; DistributionSource :70/:76/:117 | Inventory |
| Features/Distribution/GetDistributions.cs | Distributions :32/:62/:101; DistributionItems :74; RequireDistributionProof :81 | Inventory |
| Features/Returns/CreateReturn.cs | `ret_number_seq` :119; **write** StockReturns :132; Distributions validation :142 (SourceDistributionId :110) | Inventory |
| Features/Returns/ReturnItems.cs | StockReturns :39/:224; StockReturnItems :96/:142/:162/:199/:218/:241; ReturnableBatchResolver :86 | Inventory |
| Features/Returns/ConfirmReturn.cs | StockReturns :31/:100; StockReturnItems :48/:99; raw SQL lock on `inv."Distributions"` :77; DistributionItems :94; StockTransaction `nameof(StockReturn)` :137-138 | Inventory |
| Features/Returns/CancelReturn.cs | StockReturns :36; StockTransactions `nameof(StockReturn)` :68 | Inventory |
| Features/Returns/GetReturns.cs | StockReturns :33/:57; StockReturnItems :69 | Inventory |
| Features/Transfers/CreateTransfer.cs | `trf_number_seq` :48; **write** StockTransfers :57 | Inventory |
| Features/Transfers/TransferItems.cs | StockTransfers :38/:117; StockTransferItems :92/:111/:134 | Inventory |
| Features/Transfers/DispatchTransfer.cs | StockTransfers :31; StockTransferItems :48; StockTransaction `nameof(StockTransfer)` :74-75 | Inventory |
| Features/Transfers/ReceiveTransfer.cs | StockTransfers :77; StockTransferItems :94; StockTransaction :156-157; **creates a StockAdjustment (TransitLoss)** with `adj_number_seq` :173, StockAdjustments :175, StockAdjustmentItems :185; Transfers.Receive scope :83 | Inventory |
| Features/Transfers/CancelTransfer.cs | StockTransfers :30; StockTransactions `nameof(StockTransfer)` :50 | Inventory |
| Features/Transfers/GetTransfers.cs | StockTransfers :31/:55; StockTransferItems :71 | Inventory |
| Features/Adjustments/CreateAdjustment.cs | `adj_number_seq` :57; **write** StockAdjustments :61 | Inventory |
| Features/Adjustments/AdjustmentItems.cs | StockAdjustments :47/:161; StockAdjustmentItems :123-130/:155/:178 | Inventory |
| Features/Adjustments/ConfirmAdjustment.cs | StockAdjustments :45; StockAdjustmentItems :62; AdjustmentApprovalThreshold :86; StockTransaction `nameof(StockAdjustment)` :126-127/:250-251/:261-262 | Inventory |
| Features/Adjustments/CancelAdjustment.cs | StockAdjustments :34; scope check with Adjustments.Create :41 | Inventory |
| Features/Adjustments/GetAdjustments.cs | StockAdjustments :31/:55; StockAdjustmentItems :67 | Inventory |
| Features/KitchenIssues/CreateKitchenIssue.cs | `kis_number_seq` :89; **write** KitchenIssues :92/:98; IKitchenDirectory / IKitchenRequestReader :32 | Inventory |
| Features/KitchenIssues/AddKitchenIssueItem.cs | KitchenIssues :29/:40; KitchenIssueItems :95/:124 | Inventory |
| Features/KitchenIssues/RemoveKitchenIssueItem.cs | KitchenIssues :34; KitchenIssueItems :28/:51 | Inventory |
| Features/KitchenIssues/ConfirmKitchenIssue.cs | KitchenIssues :43; KitchenIssueItems :60/:163-164; StockTransaction `nameof(KitchenIssue)` :210-211; **enqueues `MaterialsIssuedToKitchen`** :219 (IssueId, IssueNumber, RequestId) | Inventory, then Kitchen |
| Features/KitchenIssues/CancelKitchenIssue.cs | KitchenIssues :24/:31 | Inventory |
| Features/KitchenIssues/GetKitchenIssues.cs | KitchenIssues :61; KitchenIssueItems :73 | Inventory |
| Features/KitchenReturns/ReceiveKitchenReturnReceipt.cs | KitchenReturnReceipts :40; KitchenReturnReceiptItems :57; StockTransaction `nameof(KitchenReturnReceipt)` :106-107 | Inventory |
| Features/KitchenReturns/GetKitchenReturnReceipts.cs | KitchenReturnReceipts :30/:61; KitchenReturnReceiptItems :73 | Inventory |

### 1d. Inventory.Application, cross-cutting readers (outside the document folders)
| file | reads/writes | module |
|---|---|---|
| Features/Documents/GetInventoryDocuments.cs | Unified list over 6 kinds; **KitchenReturnReceipts is not included**. StockReceipts :99, StockReceiptItems :135-136, Distributions :143, DistributionItems :184-185, StockTransfers :192, StockTransferItems :228-229, StockAdjustments :236, StockAdjustmentItems :272-273, StockReturns :280, StockReturnItems :316-317, KitchenIssues :324, KitchenIssueItems :373-374. Status enums parsed through EnumInput. IKitchenDirectory :50 | Inventory |
| Features/Reports/GetInventoryDashboard.cs | reads Distributions (Confirmed, this month) :55/:58 for distributionsThisMonth and beneficiariesServedThisMonth; ExpiryWarningDays :47 | Inventory |
| Features/Reports/BeneficiaryReports.cs | Distributions :58/:108/:148; DistributionItems :81/:125/:166 (distribution, beneficiary-assistance and aid-value reports) | Inventory |
| Features/Reports/MovementReports.cs | StockTransactions SourceDocumentType :93 (stock-movement); StockAdjustments :106; StockAdjustmentItems :137 (adjustments report); StockTransfers :161 (transfers report) | Inventory |
| Features/Reports/PartyReports.cs | StockReceipts :55; StockReceiptItems :76 (supplier-history report) | Inventory |
| Features/Reports/StockReports.cs | BatchTraceRow emits `t.SourceDocumentType` :196 (batch traceability) | Inventory |
| Features/KitchenStores/GetKitchenStoreOverview.cs | StockReceipts (last confirmed receipt date per store) :66; ExpiryWarningDays :53 | Inventory |
| Features/Purchasing/PurchaseOrderReceiving.cs | Confirmed. `ApplyAsync(db, StockReceipt, IEnumerable<StockReceiptItem>, sign)` :23 writes PurchaseOrderLines.ReceivedQuantity and recomputes PO status :42; `PublishReceivedAsync` enqueues PurchaseOrderReceived :59. Called by Confirm/CancelStockReceipt and PurchaseOrders.cs :532/:583 | Inventory |
| Features/Purchasing/PurchaseOrders.cs | StockReceipts :516 (cancel PO blocked by non-cancelled receipts, `HasReceipts`) and :572 (close-short blocked by Draft receipts, `HasDraftReceipts`) | Inventory |
| Features/Lendings/Units.cs | reads LendableUnit.SourceReceiptId :143/:150; calls LendableStockGap.OpenDocumentsAsync :427 (old docs, see LendingReads) | Inventory |
| Features/Warehouses/UpdateWarehouse.cs | `WarehouseKitchenLink.IsLockedAsync` :61 (old docs, indirect) | Inventory |
| Features/Settings/UpdateInventorySetting.cs | setting key validation :51-90 (RequireDistributionProof, AdjustmentApprovalThreshold, etc.) | Inventory |
| Features/KitchenRequests/GetKitchenRequest.cs, GetOpenKitchenRequests.cs | only a doc-comment mention of KitchenIssues.View :15. The routes are gated by the KitchenIssues.View permission (section 4) | Inventory |
| Features/ContributionKinds/{Create,Get,Update}ContributionKind.cs | ContributionKind CRUD (section 8) | Inventory |

### 1e. Inventory.Infrastructure
| file | reads/writes | module |
|---|---|---|
| InventoryDbContext.cs | DbSets :56-77 | Inventory |
| Configurations/{StockReceipt,StockReceiptItem,Distribution,DistributionItem,DistributionProofFile,StockReturn,StockReturnItem,StockTransfer,StockTransferItem,StockAdjustment,StockAdjustmentItem,KitchenIssue,KitchenIssueItem,KitchenReturnReceipt,KitchenReturnReceiptItem}Configuration.cs | ToTable plus FKs. StockReceiptConfiguration :26 has the FK to ContributionKind; StockReturnConfiguration :38 has the FK SourceDistributionId to Distribution | Inventory |
| Configurations/ProductBatchConfiguration.cs | `HasOne<StockReceipt>().HasForeignKey(b => b.SourceReceiptId)` :21. **FK into the old table** | Inventory |
| Configurations/LendingConfigurations.cs | `HasOne<StockReceipt>().HasForeignKey(u => u.SourceReceiptId)` :43. **FK into the old table** | Inventory |
| Configurations/StockTransactionConfiguration.cs | SourceDocumentType max length 50 :29; index (SourceDocumentType, SourceDocumentId) :43 | Inventory |
| KitchenStoreStockReader.cs | Confirmed. `GetCloseStateAsync` reads KitchenReturnReceipts Pending :87-90 (becomes `PendingReturns`). `PurchaseOrderDirectory.GetAsync` reads StockReceipts joined to StockTransactions with `SourceDocumentType == nameof(StockReceipt)` and type Receipt :123-127 (ReceivedAtUtc). `GetReceiptsAsync` reads StockReceipts :148-152 | Inventory, read by Kitchen |
| Costing/KitchenCostingReaders.cs | Confirmed. `UnitCostEstimator`: raw SQL on `inv."StockReceiptItems"` JOIN `inv."StockReceipts"` :50-53 (LastReceipt). `SeasonInventoryReader.GetReceiptsAsync` reads StockReceipts :104 and StockReceiptItems :110-115. `PurchaseOrderLines.ForManyAsync` reads StockReceiptItems/StockReceipts :156-159 (ActualUnitValue) | Inventory, read by Kitchen |
| Beneficiaries/InventoryBeneficiaryUsageProbe.cs | Confirmed. Class `InventoryFamilyUsageProbe`: counts Distributions :14-15 and StockReturns :16-17 by FamilyId and Cancelled (DistributionStatus/ReturnStatus). Also holds InventoryPersonUsageProbe (lendings) | Inventory, implements Beneficiaries contract |
| Beneficiaries/InventoryFamilyRestructureBlockerProbe.cs | Confirmed. Blocker codes "draftDistribution" (Distributions Draft) :14-15 and "draftReturn" (StockReturns Draft) :16-17 | Inventory, implements Beneficiaries contract |
| IntegrationEvents/FamilyMergedLendingHandler.cs | Confirmed, but **it does not touch old documents**: it only moves open Lendings :22-29. Confirmed Distributions/StockReturns are never re-pointed on a merge | Inventory |
| IntegrationEvents/MaterialsReturnedFromKitchenHandler.cs | Confirmed. **Write**: dedupe read KitchenReturnReceipts by SourceReturnId :34; `krr_number_seq` :41; `KitchenReturnReceipts.Add` :43; `KitchenReturnReceiptItems.Add` :47 | Inventory (consumes a Kitchen event) |
| IntegrationEvents/KitchenPurchaseRequestedHandler.cs | Confirmed. No direct old-document access. It uses IUnitCostEstimator :20, which reads StockReceipts via raw SQL (indirect) | Inventory |
| IntegrationEvents/KitchenSeasonHandlers.cs | no old-document access | — |
| WarehouseKitchenLink.cs | Confirmed. `IsLockedAsync` :29-41 reads Draft StockReceipts, Draft/Dispatched StockTransfers, Draft StockAdjustments, Draft StockReturns, Draft Distributions, Draft KitchenIssues and Pending KitchenReturnReceipts | Inventory |
| ReturnableBatchResolver.cs | Confirmed. DistributionItems :22-23; StockReturnItems join StockReturns (SourceDistributionId, FromBeneficiary, Draft/Confirmed) :33-38 | Inventory |
| Access/WarehouseScopeExtensions.cs | Confirmed. ApplyWarehouseScope overloads for StockReceipt :37, Distribution :42, StockTransfer :49, StockAdjustment :56, StockReturn :61, KitchenIssue :68, KitchenReturnReceipt :75. ApplyWarehouseFilter :135-176. ApplySupplierFilter :205-239, which reads DistributionItems :211, StockTransferItems :216 and StockTransactions `nameof(StockAdjustment)` :235 | Inventory |
| Access/InventoryDocumentKinds.cs | Confirmed. Kinds "receipt", "distribution", "transfer", "adjustment", "return", "kitchen-issue" :12-19; permission gates :23-31; status enums :32-37 | Inventory |
| Access/InventoryPermissionSource.cs | permission registry Defs: Receipts :100-104, Distributions :109-114, Returns :119-122, Transfers :127-131, Adjustments :136-138, KitchenIssues :160-163, KitchenReturns :174-175 | Inventory |
| Access/WarehouseScopeGuard.cs | reads KitchenStoreManagedFrom :107. Used by every document write handler | Inventory |
| Discovery/InventoryDiscoverySources.cs | Confirmed. `InventoryDocumentText` labels and front-end deep links `/inventory/documents?tab=receipts&open=`, `tab=distributions` etc. :17-29. `InventorySearchSource` reads StockReceipts :82, Distributions :85, StockTransfers :88, StockAdjustments :91, StockReturns :94, KitchenIssues :97. `InventoryActivitySource` has the SourceDocumentType map :113-118, groups StockTransactions :133-150, and reads the headers :160-171 | Inventory |
| Lendings/LendingReads.cs | `OpenDocumentsAsync` :165-187 reads all 7 headers and their item tables (Draft or Pending) and returns old **document numbers** (ReceiptNumber, DistributionNumber, ReturnNumber, AdjustmentNumber, Number, TransferNumber). Lending settings :24-25 | Inventory |
| StockTransactionWriter.cs | reversals copy `original.SourceDocumentType` :49 | Inventory |
| DocumentNumbering.cs | old prefixes in the doc comment :10-11 | Inventory |
| InventoryModule.cs | DI for the readers and probes above :33-56 | Inventory |
| Seeding/InventoryLookupSeeder.cs | ContributionKinds seed :17-21 | Inventory |
| Seeding/InventorySettingsSeeder.cs | setting seeds (section 9) | Inventory |
| Jobs/ExpiryAlertJob.cs, Jobs/LowStockJob.cs, Settings/KitchenExtraSettingsReader.cs | settings only (section 9) | Inventory |
| Endpoints/ReceivingEndpoints.cs, DistributionEndpoints.cs, ReturnEndpoints.cs, TransferEndpoints.cs, AdjustmentEndpoints.cs, KitchenIssueEndpoints.cs, KitchenReturnReceiptEndpoints.cs, InventoryDocumentsEndpoints.cs, KitchenRequestEndpoints.cs, LookupEndpoints.cs, ContributionKindEndpoints.cs, ReportEndpoints.cs | routes (section 4) | Inventory |

---

## 2. Kitchen module

| file | reads/writes | module |
|---|---|---|
| src/Modules/Kitchen/Kitchen.Contracts/Events/KitchenIntegrationEvents.cs | `MaterialsIssuedToKitchen` :25-27 (IssueId = KitchenIssue.Id, IssueNumber = KIS_ number, RequestId) plus `MaterialsIssuedToKitchenLine` (batch primitives). `MaterialsReturnedFromKitchen` :41 (Inventory consumes it into a KitchenReturnReceipt). Never-rename outbox types | Kitchen |
| Kitchen.Infrastructure/IntegrationEvents/MaterialsIssuedToKitchenHandler.cs | consumes MaterialsIssuedToKitchen; writes `KitchenDelivery.Create(..., @event.IssueId, @event.IssueNumber, ...)` :78 | Kitchen |
| Kitchen.Domain/Deliveries/KitchenDelivery.cs | **`SourceIssueId` :41 (unique), `SourceIssueNumber` :42 (old KIS_ number)** | Kitchen |
| Kitchen.Infrastructure/Configurations/KitchenDeliveryConfiguration.cs | SourceIssueNumber max length 20 :20; unique index SourceIssueId :24 | Kitchen |
| Kitchen.Application/Features/Deliveries/GetKitchenDeliveries.cs | exposes SourceIssueNumber :44/:78 | Kitchen |
| Kitchen.Contracts/Deliveries/KitchenDeliveryContracts.cs | `SourceIssueNumber` in Summary/Detail :9/:12 | Kitchen |
| Kitchen.Application/Features/Returns/ConfirmMaterialReturn.cs | enqueues MaterialsReturnedFromKitchen :117 (becomes a KitchenReturnReceipt) | Kitchen |
| Kitchen.Application/Features/Seasons/SeasonCloseCheckBuilder.cs | `stores.GetCloseStateAsync` :73; `PendingReturns` becomes the blocker "PendingReturnReceipt" :77 (KitchenReturnReceipts) | Kitchen |
| Kitchen.Contracts/Seasons/SeasonContracts.cs | blocker code list includes `PendingReturnReceipt` :34 | Kitchen |
| Kitchen.Application/Features/Seasons/CloseSeason.cs | ISeasonInventoryReader / IUnitCostEstimator :64-65 | Kitchen |
| Kitchen.Application/Features/Reports/ProductionReportBuilder.cs | `purchaseOrders.GetReceiptsAsync` :81 (StockReceipts); emits **literal `"StockReceipt"`** DocumentRef type :235; GetLinesAsync :80 | Kitchen |
| Kitchen.Infrastructure/Endpoints/KitchenCsvLabels.cs | **literal `["StockReceipt"] = "استلام في المخزن"`** :81 | Kitchen |
| Kitchen.Contracts/Reports/ProductionReportContracts.cs | `DocumentRef Receipts` :96 | Kitchen |
| Kitchen.Infrastructure/Endpoints/KitchenReportEndpoints.cs | CSV iterates `d.Receipts` :164 | Kitchen |
| Kitchen.Application/Features/Reports/SeasonReportBuilder.cs | `seasonInventory.GetReceiptsAsync` :89 and donor receipts :169 (StockReceipts/Items) | Kitchen |
| Kitchen.Application/Features/Reports/SeasonReports.cs | injects ISeasonInventoryReader :59/:76/:101 | Kitchen |
| Kitchen.Application/Features/Reports/ProductionCostReports.cs | IPurchaseOrderDirectory GetAsync / GetLinesManyAsync :101-102 (ActualUnitValue from StockReceiptItems); IUnitCostEstimator | Kitchen |
| Kitchen.Application/Features/Reports/ProductionReportMath.cs | `UnitCostSources.LastReceipt` :45 | Kitchen |
| Kitchen.Infrastructure/IntegrationEvents/PurchaseOrderReceivedHandler.cs | consumes PurchaseOrderReceived (published by receipt confirm/cancel); GetLinesAsync :109 | Kitchen |
| Kitchen.Infrastructure/Extras/ExtraPurchaseInbox.cs :44, Extras/ExtraDocuments.cs :203, Application/Features/Extras/GetProductionExtras.cs :182-183, CancelProductionExtra.cs :119, ExtraCalculator.cs :127/:133 | `PurchaseOrderLineRef.ReceivedQuantity` (stored on PO lines, written by PurchaseOrderReceiving from receipts). Indirect | Kitchen |
| Kitchen.Application/Features/Production/{ProduceProductionOrder :132, GetProductionOrders :59/:110}, Planning/CloseProductionPlan.cs :99, Infrastructure/ProductionReadinessService.cs :150, Production/TopUpService.cs | IPurchaseOrderDirectory.GetAsync (`ReceivedAtUtc` comes from StockReceipts plus StockTransactions). Indirect | Kitchen |
| Kitchen.Application/Features/Costing/{BatchMealCostCalculator,GetMealCost,SetBatchMoney}.cs, Infrastructure/Costing/ReceiptIngredientValueSource.cs | IUnitCostEstimator (LastReceipt from raw SQL on StockReceipts). Indirect | Kitchen |
| Kitchen.Domain/Requests/MaterialRequestLine.cs :84, Kitchen.Contracts/IKitchenDirectory.cs :8, Kitchen.Infrastructure/KitchenRequestReader.cs :10, Kitchen.Domain/Enums/DocumentStatus.cs :5, Kitchen.Domain/WriteOffs/MaterialWriteOff.cs :9, Kitchen.Infrastructure/Access/KitchenScopeExtensions.cs :83, Kitchen.Domain/Distributions/MealDistributionAllocation.cs :6 | doc comments only (KitchenIssue, StockReturn, StockAdjustment, DistributionItem) | Kitchen |
| Kitchen `*/Distributions/*`, MealDistribution*, DistributionReports, `l.DistributionId` in ProductionCostReports/SeasonReportBuilder/ProductionReportBuilder/Kitchen probes | **False positive**: Kitchen's own `MealDistribution`/`MealDistributionLine.DistributionId`. Not Inventory | Kitchen (ignore) |

## 3. Finance module

| file | reads/writes | module |
|---|---|---|
| src/Modules/Finance/Finance.Contracts/Events/FinanceIntegrationEvents.cs | `VendorReceiptConfirmed` :20-23 (ReceiptId, **ReceiptNumber** RCV_, ReceiptDate, SupplierId, WarehouseId, KitchenId, PurchaseOrderId, SeasonId, ValuedTotal, line counts). `VendorReceiptCancelled` :28-29 (ReceiptId, ReceiptNumber). Never-rename outbox types | Finance |
| Finance.Infrastructure/IntegrationEvents/VendorReceiptHandlers.cs | dedupe `FinancialTransactions.Any(t.SourceReceiptId == @event.ReceiptId)` :36; writes SourceReceiptId and description `"إيصال استلام {ReceiptNumber}"` :90-91; cancel handler with raw SQL `WHERE "SourceReceiptId" = …` :113 and :115 | Finance |
| Finance.Domain/Transactions/FinancialTransaction.cs | **`Guid? SourceReceiptId` :82 (set :197)**, holds the StockReceipt id | Finance |
| Finance.Infrastructure/Configurations/TransactionConfigurations.cs | unique filtered index `UX_FinancialTransactions_SourceReceiptId` :92-93 | Finance |
| Finance.Contracts/Transactions/TransactionContracts.cs | `SourceReceiptId` in the DTO :32 | Finance |
| Finance.Application/Features/Transactions/GetTransactions.cs | projects SourceReceiptId :134 | Finance |
| Finance.Domain/Categories/TransactionCategory.cs | `KitchenPurchases = "KITCHEN-PURCH"` :135 (category used for kitchen vendor receipts) | Finance |

## 4. Beneficiaries, Suppliers and Hr (non-seeder)

| file | reads/writes | module |
|---|---|---|
| Beneficiaries.Contracts/Beneficiaries/FamilyRestructureContracts.cs | blocker codes `draftDistribution`, `draftReturn` documented :64/:84 (produced by InventoryFamilyRestructureBlockerProbe) | Beneficiaries |
| Beneficiaries.Contracts/Beneficiaries/IFamilyDirectory.cs :8, FamilyLinks.cs :37, FamilyContracts.cs :117, Beneficiaries.Application/Features/Restructure.cs :558 | doc comments only (distributions/returns) | Beneficiaries |
| Beneficiaries.Infrastructure/Endpoints/FamilyLendingEndpoints.cs, Beneficiaries.Application/Features/LendingTimeline.cs | Inventory.Contracts.Lending/Events. No old-document types; LendableUnitDetail.SourceReceiptId is not used here | Beneficiaries |
| Beneficiaries.Infrastructure/Endpoints/BeneficiaryLookupEndpoints.cs :15 | comment mentions ContributionKindEndpoints only | Beneficiaries |
| Suppliers.Contracts/Suppliers/ISupplierDirectory.cs :8 | comment only ("used by Inventory's Receipts, Returns, supplier-history") | Suppliers |
| Hr.Contracts/IEmployeeDirectory.cs :32 | comment only | Hr |

## 5. Shared, Api and analyzers

| file | reads/writes | module |
|---|---|---|
| src/Ams.Analyzers/ScopeAnalyzer.cs | AMS0002 watched type names :108-109: "StockReceipt", "Distribution", "StockTransfer", "StockAdjustment", "StockReturn", "KitchenIssue", "KitchenReturnReceipt" (string literals). **Must be updated for the new types** | Analyzers |
| src/BuildingBlocks.Web/ModuleDependencyOrder.cs :40 | comment only | Shared |
| src/BuildingBlocks.Web/Localization/ErrorMessages.en.resx, ErrorMessages.resx | error message keys. en counts: Receipt.* 16, Distribution.* 27, Return.* 16, Transfer.* 13, Adjustment.* 12, KitchenIssue.* 19, KitchenReturnReceipt.* 5 | Shared |
| src/Api/DI.cs :91, BuildingBlocks/Persistence/AdvisoryLock.cs :12, BuildingBlocks/Allocation/BatchAllocator.cs :24 | comments only | Shared |

---

## 4. Routes (all in Inventory.Infrastructure/Endpoints)
`IP` = InventoryPermissions, `KP` = KitchenPermissions. "Any(...)" means any one of the listed permissions is enough.

**ReceivingEndpoints.cs**, group `/api/inventory/receipts` :19
- GET `/`: Any(IP.Receipts.View, KP.Store.View) :27
- GET `/{id}`: same :34
- POST `/`: Any(Receipts.Create, Store.Operate) :41
- PUT `/{id}`: Any(Receipts.Update, Store.Operate) :49
- POST `/{id}/items`: Any(Receipts.Update, Store.Operate) :57
- PUT `/items/{itemId}`: same :65
- DELETE `/items/{itemId}`: same :72
- PUT `/{id}/confirm`: Any(Receipts.Confirm, Store.Operate) :79
- PUT `/{id}/cancel`: Any(Receipts.Cancel, Store.Operate) :86

**DistributionEndpoints.cs**, group `/api/inventory/distributions` :20
- GET `/` :28, `/sources` :36, `/available-stock` :45, `/{id}` :52: Distributions.View
- GET `/by-family/{familyId}` and alias `/by-beneficiary/{familyId}` :55-62: Distributions.View
- POST `/`: Distributions.Create :70
- PUT `/{id}` :78, POST `/{id}/items` :86, DELETE `/items/{itemId}` :93: Distributions.Update
- PUT `/{id}/confirm`: Distributions.Confirm :100
- PUT `/{id}/cancel`: Distributions.Cancel :107
- POST `/{id}/proof` (antiforgery disabled) :121 and DELETE `/{id}/proof` :128: Distributions.AttachProof

**ReturnEndpoints.cs**, group `/api/inventory/returns` :20
- GET `/` :28 and `/{id}` :35: Returns.View
- POST `/` :42, POST `/{id}/items` :49, DELETE `/items/{itemId}` :56: Returns.Create
- PUT `/{id}/confirm`: Returns.Confirm :63
- PUT `/{id}/cancel`: Returns.Cancel :70

**TransferEndpoints.cs**, group `/api/inventory/transfers` :21
- GET `/` :29 and `/{id}` :36: Any(Transfers.View, Store.View)
- POST `/` :43, POST `/{id}/items` :50, DELETE `/items/{itemId}` :57: Transfers.Create
- PUT `/{id}/dispatch`: Transfers.Dispatch :64
- PUT `/{id}/receive`: Any(Transfers.Receive, Store.Operate) :71
- PUT `/{id}/cancel`: Transfers.Cancel :78

**AdjustmentEndpoints.cs**, group `/api/inventory/adjustments` :21
- GET `/` :29 and `/{id}` :36: Any(Adjustments.View, Store.View)
- POST `/` :43, POST `/{id}/items` :50, DELETE `/items/{itemId}` :57: Any(Adjustments.Create, Store.Operate)
- PUT `/{id}/confirm`: Any(Adjustments.Confirm, Store.Operate) :64
- PUT `/{id}/cancel`: Any(Adjustments.Create, Store.Operate) :73

**KitchenIssueEndpoints.cs**, group `/api/inventory/kitchen-issues` :22
- GET `/` :30 and `/{id}` :37: Any(KitchenIssues.View, Store.View)
- POST `/` :44, POST `/{id}/items` :52, DELETE `/items/{itemId}` :59: Any(KitchenIssues.Create, Store.Operate)
- PUT `/{id}/confirm`: Any(KitchenIssues.Confirm, Store.Operate) :66
- PUT `/{id}/cancel`: KitchenIssues.Cancel :73

**KitchenReturnReceiptEndpoints.cs**, group `/api/inventory/kitchen-return-receipts` :22. There is no `/kitchen-returns` route.
- GET `/` :30 and `/{id}` :37: KitchenReturns.View
- PUT `/{id}/receive`: Any(KitchenReturns.Receive, Store.Operate) :44

**InventoryDocumentsEndpoints.cs**
- GET `/api/inventory/documents` :21: Any(Receipts.View, Distributions.View, Transfers.View, Adjustments.View, Returns.View, KitchenIssues.View, KP.Store.View) :31-38

**Related routes gated by old permissions**
- KitchenRequestEndpoints.cs: GET `/api/inventory/kitchen-requests` :21 and `/{id}` :30: Any(KitchenIssues.View, Store.View) :27/:35
- LookupEndpoints.cs: GET `/api/inventory/lookups/contribution-kinds` :34: Any(Receipts.View, Store.Operate) :43

**Report routes that read old documents** (ReportEndpoints.cs, gated by Reports.View, plus Reports.Export for export)
- `/stock-movement` :43 (SourceDocumentType)
- `/supplier-history` :82
- `/distributions` :95
- `/beneficiary-assistance` :108
- `/aid-value` :121
- `/adjustments` :134
- `/transfers` :147
- `/batch-traceability` :162 (SourceDocumentType)
- `/api/inventory/dashboard` :187 (Dashboard.View)

## 5. Permissions (Inventory.Contracts/InventoryPermissions.cs)
| group | lines | permissions |
|---|---|---|
| Receipts | :68-75 | `Inventory.Receipts.{View,Create,Update,Confirm,Cancel}` |
| Distributions | :77-85 | `Inventory.Distributions.{View,Create,Update,Confirm,Cancel,AttachProof}` |
| Returns | :87-93 | `Inventory.Returns.{View,Create,Confirm,Cancel}` |
| Transfers | :95-102 | `Inventory.Transfers.{View,Create,Dispatch,Receive,Cancel}` |
| Adjustments | :104-109 | `Inventory.Adjustments.{View,Create,Confirm}` (there is no Cancel; cancel uses Create) |
| KitchenIssues | :156-162 | `Inventory.KitchenIssues.{View,Create,Confirm,Cancel}` |
| KitchenReturns | :165-169 | `Inventory.KitchenReturns.{View,Receive}` |

Registered in Inventory.Infrastructure/Access/InventoryPermissionSource.cs :100-175 (Arabic labels, impliedBy, isDangerous).

Used outside the endpoints:
- `WarehouseScopeGuard.EnsureWarehouseWritableAsync(..., IP.X.Y)` in Receiving/{Create :40, UpdateHeader :43/:64, StockReceiptItems :51/:158/:250, Confirm :48, Cancel :44}, Adjustments/{Create :39, Confirm :51, Cancel :41, AdjustmentItems :53/:167}, KitchenIssues/{Create :37, Confirm :49, AddItem :46, RemoveItem :40}, KitchenReturns/Receive :46, Transfers/ReceiveTransfer :83.
- InventoryDocumentKinds.cs :25-30.

Grants:
- **Hr.Infrastructure/Seeding/InventoryRoleSeeder.cs**
  - `StorekeeperPermissions()` :602-633 (V1 at :257) grants bare strings Receipts.* (5) :611-615, Distributions.* (6) :616-621, Transfers.* (5) :622-626 and Returns.* (4) :627-630. **No Adjustments.***.
  - `InventoryManagerPermissions(registry)` :640-643 (:266) grants all Inventory module permissions except Warehouses.AssignKeeper, so every old permission.
  - V3 `StorekeeperKitchenPermissions()` :333-340 (:319) grants KitchenIssues.View/Create/Confirm and KitchenReturns.View/Receive.
  - `InventoryManagerKitchenPermissions()` :347-355 (:324) grants KitchenIssues.* (4) and KitchenReturns.* (2).
  - `RemovedNeedsPermissions` :65-68 contains the removed `"Inventory.Distributions.OverrideEntitlement"` (cleanup list, NeedsCleanupV1 :361-386).
- **Hr.Infrastructure/Seeding/RoleClaimSeeder.cs** :36: Admin gets `registry.All`, so every old permission. Manager/Employee/HR get none of them.
- **KitchenRoleSeeder.cs**: no Inventory.* old permissions. It grants `Kitchen.Store.View/Operate` :59-60 (KitchenManager both, Cook View), which opens the receipt/transfer/adjustment/kitchen-issue/kitchen-return/documents routes through RequireAnyPermission.
- **FinanceRoleSeeder.cs**: none. Its registry.All is filtered to Module == "Finance" :158.
- Scripts referencing permission strings: scripts/kproof/proofs/bs.mjs :39 (`Inventory.Distributions.OverrideEntitlement`); lib.mjs :308 (permission count comment, total 204→198→200); kxf6.mjs :122 and rv3.mjs :112 (comments asserting KitchenIssues.View / Adjustments.*).

## 6. SourceDocumentType values (StockTransaction.SourceDocumentType)
**Written** (always via `nameof`; the string values are the type names):
| value | written at |
|---|---|
| "StockReceipt" | ConfirmStockReceipt.cs:130 |
| "Distribution" | ConfirmDistribution.cs:171 |
| "StockReturn" | ConfirmReturn.cs:138 |
| "StockTransfer" | DispatchTransfer.cs:75, ReceiveTransfer.cs:157 |
| "StockAdjustment" | ConfirmAdjustment.cs:127/:251/:262 |
| "KitchenIssue" | ConfirmKitchenIssue.cs:211 |
| "KitchenReturnReceipt" | ReceiveKitchenReturnReceipt.cs:107 |
| reversals copy the original | StockTransactionWriter.cs:49 |

Other values in the same column, which stay: "Lending" (LendingCommands.cs:470), "LendingReturn" (Lendings/Returns.cs:136), "LendableUnitFound" (Found.cs:103), "RetirementRequest" (Retirement.cs:252/:286/:344).

**Read/compared**:
- `nameof(...)`: CancelStockReceipt.cs:76, CancelDistribution.cs:86, CancelReturn.cs:68, CancelTransfer.cs:50, WarehouseScopeExtensions.cs:235, KitchenStoreStockReader.cs:126.
- Literal strings: InventoryDiscoverySources.cs :113-118 (map "StockReceipt", "Distribution", "StockTransfer", "StockAdjustment", "StockReturn", "KitchenIssue"; **no "KitchenReturnReceipt"**) and :160-170 (`Ids("…")`).
- Pass-through to the API: MovementReports.cs:93 (StockMovementRow) and StockReports.cs:196 (BatchTraceRow).

**Other literal "StockReceipt" strings outside the column**: Kitchen ProductionReportBuilder.cs:235, KitchenCsvLabels.cs:81, scripts/kproof/proofs/csv1.mjs:32. ScopeAnalyzer.cs:108-109 holds type-name strings.

**UnitEvent DocumentType** (lending audit): `"Receipt"` at ConfirmStockReceipt.cs:194 and CancelStockReceipt.cs:136.

Kitchen's own `KitchenStockTransaction`/`MealTransaction.SourceDocumentType` use Kitchen type names only and do not reference Inventory documents.

## 7. Old *item* ids referenced from outside Inventory: **NO**
- No Kitchen, Finance, Beneficiaries, Suppliers or Hr file, and no script under scripts/ or tools/, references DistributionItemId, StockReceiptItemId, KitchenIssueItemId, ReturnItemId, TransferItemId, AdjustmentItemId or ReceiptItemId.
- Header ids do cross the boundary:
  - Finance `FinancialTransaction.SourceReceiptId` (StockReceipt id) plus the event `ReceiptId`.
  - Kitchen `KitchenDelivery.SourceIssueId` (KitchenIssue id) plus `SourceIssueNumber`.
  - Kitchen DocumentRef / PurchaseOrderReceiptRef / SeasonReceiptRef carry receipt ids and numbers via contracts.
- Inside Inventory, item-id surfaces are TransferContracts.cs:32 `ReceiveTransferItem.TransferItemId` (API body) and the `/items/{itemId}` routes.
- Kitchen batch ids (`MaterialsIssuedToKitchenLine.BatchId`, `MaterialsReturnedFromKitchenLine.BatchId`) are ProductBatch ids, not item ids.

## 8. ContributionKinds / ContributionKindId consumers (Inventory only; no other module reads it)
- DbSet InventoryDbContext.cs:43. Table configured in ContributionKindConfiguration.cs:12. FK from StockReceipt in StockReceiptConfiguration.cs:26.
- Domain: Lookups/ContributionKind.cs (`RoutesToInventory` :35); StockReceipt.ContributionKindId :36.
- **Receipt validation**: CreateStockReceipt.cs:60-73 and UpdateStockReceiptHeader.cs:78-92 (exists, active, RoutesToInventory); ConfirmStockReceipt.cs:65-71 (re-check at confirm).
- **Outputs**: GetStockReceipts.cs:43/:97 (DTO); `StockReceived` event ContributionKindId (ConfirmStockReceipt.cs:154, StockAlertEvents.cs:20, no consumer); ReceivingEndpoints.cs:47/:90 (request body).
- CRUD: Features/ContributionKinds/{Create,Get,Update}ContributionKind.cs; ContributionKindEndpoints.cs `/api/inventory/contribution-kinds` (BorrowedSettingsPermissions.View/Update :28/:35/:42); LookupEndpoints.cs `/api/inventory/lookups/contribution-kinds` :34-43.
- Seed: InventoryLookupSeeder.cs:17-21 ("سلع" routes to inventory = true, "نقدي" = false).
- Errors: ContributionKindErrors.cs; ReceivingErrors.cs:20/:46.
- Finance does **not** read ContributionKind. Vendor/donor routing uses Supplier type in VendorReceiptEvents.
- Beneficiaries only mentions it in a comment (BeneficiaryLookupEndpoints.cs:15).

## 9. Inventory setting keys (Inventory.Domain/SettingKeys.cs) and their readers
Every key is also validated in UpdateInventorySetting.cs (:51-90) and seeded in InventorySettingsSeeder.cs.

| key | value | runtime readers |
|---|---|---|
| ExpiryWarningDays | "Inventory.ExpiryWarningDays" | GetInventoryDashboard.cs:47; GetKitchenStoreOverview.cs:53; Jobs/ExpiryAlertJob.cs:78 |
| RequireDistributionProof | "Inventory.RequireDistributionProof" | ConfirmDistribution.cs:112; GetDistributions.cs:81 (**old-document only**) |
| AdjustmentApprovalThreshold | "Inventory.AdjustmentApprovalThreshold" | ConfirmAdjustment.cs:86 (**old-document only**) |
| LowStockCheckIntervalMinutes | "Inventory.LowStockCheckIntervalMinutes" | ExpiryAlertJob.cs:70; LowStockJob.cs:77 |
| DefaultWarehouseId | "Inventory.DefaultWarehouseId" | no runtime reader (seed :21 and update :90 only) |
| TransactionRetentionYears | "Inventory.TransactionRetentionYears" | no runtime reader (seed :22 and update :64 only) |
| KitchenStoreManagedFrom | "Inventory.KitchenStoreManagedFrom" | Access/WarehouseScopeGuard.cs:107 (gates every warehouse write, including old documents); seed :34-37 |
| KitchenExtraApprovalLimit | "Kitchen.ExtraApprovalLimit" | Settings/KitchenExtraSettingsReader.cs:15 (Kitchen reads it via IKitchenExtraSettingsReader) |
| KitchenExtraApprovalPercent | "Kitchen.ExtraApprovalPercent" | KitchenExtraSettingsReader.cs:16 |
| LendingDefaultPeriodDays | "Lending.DefaultPeriodDays" | Lendings/LendingQueries.cs:271 |
| LendingDueSoonDays | "Lending.DueSoonDays" | LendingQueries.cs:274; Infrastructure/Lendings/LendingReads.cs:24 |
| LendingOpenFollowUpDays | "Lending.OpenFollowUpDays" | LendingReads.cs:25 |
| LendingPledgeRequired | "Lending.PledgeRequired" | LendingQueries.cs:275; LendingCommands.cs:407 |

## 10. Scripts, tools and deploy that call old routes or tables
- **scripts/*.sh**: none. `deploy/*.sh`, `deploy/migrate/**` and `docker-compose.yml`: none.
- **deploy/BS-RELEASE-CHECKLIST.md** :7-8 references `inv.Distributions.EntitlementOverrideReason` and `inv.DistributionItems.NeedId` (dropped columns).

scripts/kproof:
| file | routes | tables / other |
|---|---|---|
| kxf6-problem-capture.mjs | adjustments (POST, /{id}/items), receipts/{id} | |
| proofs/bs.mjs | distributions (POST, /{id}, /items, /confirm), returns | information_schema query on `inv.DistributionItems` / `Distributions` :128-130 |
| proofs/da1.mjs | documents, receipts | SQL on StockReceipts, Distributions, StockTransfers, StockAdjustments, StockReturns, KitchenIssues |
| proofs/ds.mjs | distributions (/, /sources, /available-stock, /{id}, /items, /confirm), adjustments (/, /items, /confirm) | SQL on Distributions, DistributionItems |
| proofs/fam.mjs | distributions (/, /cancel), returns (/, /cancel) | SQL on Distributions |
| proofs/fc1.mjs | | table list `['inv','Distributions'/'StockReturns','FamilyId']` :52 |
| proofs/fin6.mjs, proofs/fin9.mjs | receipts/{id}/cancel (vendor receipt to Finance chain) | |
| proofs/fix1.mjs | receipts/{id}, receipts/{id}/cancel | |
| proofs/fix4.mjs | adjustments (/, /items, /confirm), receipts/{id}/cancel | SQL on StockReceipts |
| proofs/ks1.mjs | receipts (/, /items, /confirm), distributions (/, /sources), kitchen-issues | |
| proofs/kw.mjs, proofs/kx.mjs, proofs/se3.mjs | kitchen-issues (/, /items, /confirm); kx adds receipts/{id}/cancel; se3 adds receipts (/, /items, /confirm) | |
| proofs/kxf6.mjs | adjustments (/, /items, /cancel) | |
| proofs/lib.mjs (shared helpers) | receipts (/, /items, /confirm), kitchen-issues (/, /items, /confirm), distributions/{id}/proof | |
| proofs/rv2.mjs | distributions, distributions/{id}/proof | SQL on DistributionProofFiles |
| proofs/rv3.mjs | adjustments, distributions, receipts/cancel, returns (/, /items, /confirm, /cancel), transfers (/, /items, /cancel) | SQL on StockAdjustments, StockReturns |
| proofs/rv6.mjs | GETs on adjustments, distributions, distributions/by-beneficiary/{id}, kitchen-issues, kitchen-return-receipts, receipts, returns, transfers (scope matrix) | |
| proofs/se1.mjs | receipts | SQL on StockReceipts |
| proofs/csv1.mjs | | label literal 'StockReceipt' :32 |

False positives (not old Inventory documents): fin4/fin8 (`/api/finance/transfers`), fin7/fin11/fin15 (Finance adjustments), ks2 (`/api/meal-distributions`), fix6 (comment), tools/proofs/lending/l7 (`/lendings/{id}/returns`).

scripts/fc and tools (outside scripts/kproof, included for completeness):
| file | routes | tables |
|---|---|---|
| scripts/fc/seed-edge-pre-a1.mjs | | SQL on Distributions, StockReturns |
| tools/proofs/A1-capture.sql, A1-compare.sql, A1-snapshot.sql, A2-snapshot.sql, pre-release-1-checks.sql | | SQL on `inv."Distributions"` and `StockReturns` |
| tools/proofs/lending/fix1.mjs | receipts/{id}/cancel, transfers (/, /items, /dispatch, /cancel) | SQL on StockReceipts |
| tools/proofs/lending/fix2.mjs, fix3.mjs | distributions (/, /items, /confirm, /cancel), returns (/, /items, /confirm, /cancel), receipts/{id}/cancel | |
| tools/proofs/lending/l2.mjs | distributions, receipts/cancel, transfers | |
| tools/proofs/lending/l4l5.mjs | distributions | |
| tools/proofs/lending/lrlib.mjs | receipts (/, /items, /confirm) | |

Docs referencing the routes (not code): CLAUDE.md, PROGRESS.md, docs/COMPLETION-PLAN.md, docs/DIST-BY-SOURCE-*.md, docs/API-REVIEW-DETAILS.md.

## Migrations (counted only)
- Inventory: `src/Modules/Inventory/Inventory.Infrastructure/Persistence/Migrations`. 37 files mention old tables or types; 25 mention SourceReceiptId.
- Kitchen: 22 files mention SourceIssueId or SourceReceiptId.
- Finance: 15 files mention SourceReceiptId.

## Your expected key-file list
All confirmed. Two of them behave differently than the list implies:
- **FamilyMergedLendingHandler** touches only Lendings. Old Distributions and StockReturns are not moved on a family merge.
- **KitchenPurchaseRequestedHandler** reaches StockReceipts only indirectly, through IUnitCostEstimator.
- **"Lending (SourceReceiptId)"** is LendableUnit.SourceReceiptId, with an FK to StockReceipts.

Files found that were not on your list:
- LendingReads.OpenDocumentsAsync
- PurchaseOrders.cs (cancel and close-short guards)
- GetKitchenStoreOverview
- PartyReports, MovementReports, BeneficiaryReports, StockReports
- ProductBatch.SourceReceiptId and its FK
- StockTransactionWriter
- InventoryPermissionSource
- InventoryRoleSeeder (Storekeeper/InventoryManager grants)
- ScopeAnalyzer type-name strings
- ErrorMessages resx keys
- Kitchen: KitchenDelivery.SourceIssueId/SourceIssueNumber, ProductionReportBuilder and KitchenCsvLabels ("StockReceipt"), SeasonCloseCheckBuilder (PendingReturnReceipt), SeasonReportBuilder
- Finance: FinancialTransaction.SourceReceiptId and VendorReceiptHandlers
- InventoryDiscoverySources front-end deep links (`/inventory/documents?tab=…`)

## Web (`association_web/src/app`) — S7 builds the new screens, S8 removes the old ones

| File(s) | What it touches | Session |
|---|---|---|
| `data/inventory/{receipts,distributions,returns,transfers,adjustments,kitchen-issues,kitchen-return-receipts}-api.service.ts` + `models/{receipt,distribution,return,transfer,adjustment,kitchen-issue,kitchen-return-receipt}.model.ts` | old routes/DTOs | S8 delete (S7 adds `stock-entries-api.service.ts`) |
| `data/inventory/kitchen-requests-api.service.ts`, `models/kitchen-request.model.ts` | open kitchen requests (KitchenIssues.View) | S8 re-gate (StockEntries.View) |
| `data/inventory/inventory-badge-sources.ts` (dRcv, dDst, dTrf, dAdj, pendKrr) | Draft counts per doc | S8 (draft/in-transit badges from stock entries) |
| `data/inventory/models/{transaction,report,dashboard}.model.ts`, `reports-api.service.ts` | ledger types, report rows | S8 (labels for StockEntry/StockCount) |
| `features/inventory/{receipts,distributions,transfers,adjustments,returns,kitchen-issues,kitchen-returns,documents}/**` | old screens | S8 delete |
| `app.pages.ts` L33–47 (invdocs/kreqs loaders), L299–315 (`NEW_DOC_TAB`, `DOC_VIEW`), L405–419 (doc routes) | routing | S7 (new routes) / S8 (remove) |
| `core/nav/ia.ts` L194–241 (`invdocs`, `kreqs`), `ia.spec.ts` L91/100, `quick-actions.ts` L20, `badge-invalidation.interceptor.ts` L13–20/50 | nav, actions, badges | S7/S8 |
| `core/router/legacy-map.ts` L32–40 (+ fixture/spec) | redirects | S8 (point to `/inventory/stock-entries`) |
| `core/permissions/permissions.ts` L133–191 | permission mirror | S7 add new (A7), S8 remove old |
| `util/enum-labels.ts` L32–56, 116, 128, 133, 169, 242 | labels (twins in API CSV tables) | S8 |
| `features/home/home-page.ts` L39–42, 390–454 | draft tiles | S8 |
| `data/reference/discovery-api.service.ts` L65–71 | search kinds → doc pages | S8 |
| `features/inventory/dashboard/inventory-dashboard-page.*` | draft cards, create actions | S8 |
| `features/inventory/reports/{report-registry,reports-page}.ts`, `transactions/transactions-list.ts` | report rows, movement labels (imports `adjustmentReasonLabel`) | S8 |
| `features/inventory/settings/inventory-settings-page.ts` L21/45 | AdjustmentApprovalThreshold | S8 (stays: counts) |
| `features/inventory/kitchen-requests/kitchen-requests-list.{ts,html}` L91–96 / L37 | «إنشاء إذن صرف» | S8 → new form `purpose=Kitchen&requestId` |
| `features/kitchen-store/drawers/{purchase-order,store-receipt,store-issue,store-adjustment}-drawer.ts`, `store-section.ts`, `kitchen-store-page.ts` | receipts, issues, adjustments in the kitchen store | S8 |
| `features/beneficiaries/profile/distributions-tab.ts` (+ host) | family distributions | S8 (entries `familyId`, «صرف» button) |
| `features/suppliers/drawer/supplier-drawer.{ts,html}` | supplier receipts | S8 |
| `features/kitchen/seasons/season-drawer.ts` L39/41 | close-check links | S8 |
| `features/beneficiaries/restructure/blocker-routes.ts` L8–9 | draftDistribution/draftReturn links | S8 |
| `features/inventory/warehouses/drawer/warehouse-drawer.*`, `data/inventory/models/inventory.model.ts` L73–93 | warehouse edit | S8 (`requireReceiving` toggle) |
| `features/inventory/products/list/products-list.*` | batch-tracking default | S8 (already default false) |
| `e2e/cloud/{d4,w2,rv,w6,w1,d8,bsw1,w4,uiap,fu1,d5,...}.mjs` | old screens | recorded; new proofs `e2e/cloud/inv2*.mjs` |
