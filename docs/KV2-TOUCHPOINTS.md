# KV2 touchpoints: every Kitchen ↔ Inventory / Finance / Beneficiaries / Suppliers / Hr seam (K0)

Taken at `kitchen-v2` = `db7d6cc` (inv-v3 + the KV2 docs). `K/` = `src/Modules/Kitchen/`, `KA/` = `K/Kitchen.Application/Features/`,
`KI/` = `K/Kitchen.Infrastructure/`, `INV/` = `src/Modules/Inventory/`, `FIN/` = `src/Modules/Finance/`.

## 1. Kitchen → Inventory (Inventory.Contracts used by Kitchen)

No Kitchen project references Inventory.Application/Domain/Infrastructure.

| Contract | Implementation | Kitchen consumers (main) | KV2 fate |
|---|---|---|---|
| `IProductDirectory` (`INV/Inventory.Contracts/IProductDirectory.cs:10`) | `INV/Inventory.Infrastructure/ProductDirectory.cs:8` | 26 files: production, reports, costing, extras, meals/recipes, planning, lookups, seasons, requests | kept (names, units) |
| `IWarehouseDirectory` (`IWarehouseDirectory.cs:13`) | `WarehouseDirectory.cs:11` | `CreateProductionRequest.cs:45`, extras, `PlanReleaseService.cs:58`, `GetWarehouseLookup.cs:11` | kept (supply split sources) |
| `IKitchenStoreStockReader` (`IKitchenStoreStockReader.cs:7`) | `KitchenStoreStockReader.cs:22` | availability, release, extras, season close | replaced by `IKitchenStockPosting.GetStoreBalances` (K3) |
| `IPurchaseOrderDirectory` (`IKitchenStoreStockReader.cs:42`) | `KitchenStoreStockReader.cs:104` | production, reports, extras, planning, requests, deliveries, inbox handlers, readiness | kept (PO status/lines per line) |
| `IUnitCostEstimator` (`IKitchenCostingReaders.cs:10`) | `Costing/KitchenCostingReaders.cs:23` | produce, cost reports, costing, season close | replaced by V3 `ValuationRate` (`GetRates`, K3) |
| `IBatchDirectory` (`IKitchenCostingReaders.cs:28`) | `KitchenCostingReaders.cs:89` — **always empty** (INV3-KITCHEN-DEFERRED `:91`) | cost reports, season close | **deleted in K11** (V7) |
| `ISeasonInventoryReader` (`IKitchenCostingReaders.cs:37`) | `KitchenCostingReaders.cs:98` (deferred `:103`) | R2 season report, season close | kept; reads kitchen-stamped V3 docs (K3 stamps them) |
| `IKitchenExtraSettingsReader` (`IKitchenExtraSettingsReader.cs:6`) | `Settings/KitchenExtraSettingsReader.cs:8` | extras preview/approve/calculator/create | kept (Extras, K6) |

Events consumed by Kitchen: `PurchaseOrderReceived` (`INV/.../StockAlertEvents.cs:34`, published `PurchaseOrderReceiving.cs:61`) →
`KI/IntegrationEvents/PurchaseOrderReceivedHandler.cs:37`; `PurchaseOrderCancelled` (`:41`, published `PurchaseOrders.cs:574`) →
`KI/IntegrationEvents/PurchaseOrderCancelledHandler.cs:29`. Both re-pointed to lines in K6.

## 2. Inventory → Kitchen (Kitchen.Contracts used by Inventory)

| Kitchen contract | Implementation | Inventory consumers |
|---|---|---|
| `IKitchenContext` (`K/Kitchen.Contracts/IKitchenContext.cs:12`) | `KI/Access/KitchenContext.cs:9` | `INV/.../Access/WarehouseContext.cs:12` (kitchen-store scope) |
| `IKitchenDirectory` | `KI/KitchenDirectory.cs:7` | `CreateWarehouse.cs:31`, `UpdateWarehouse.cs:31`, `GetWarehouses.cs:21`, `WarehouseKitchenLink.cs:23` |
| `IKitchenRequestReader` | `KI/KitchenRequestReader.cs:18` | `KitchenStoreStockReader.cs:55` |
| `IKitchenSeasonReader` | `KI/Seasons/KitchenSeasonReader.cs:11` | `DocumentRules.cs:22`, every `DocumentCommands` handler, `PurchaseOrders.cs:171,230`, `Lendings/Units.cs:221`, `KitchenStoreSeason.cs:16` |
| `IKitchenProductionReader` | `KI/KitchenProductionReader.cs:11` | **no consumer** (registered `KitchenModule.cs:41`) |
| `KitchenPermissions.Store.*` | — | `WarehouseContext.cs:31,48`, `SupplierSearchSource.cs:30`, `SupplierEndpoints.cs:40` |

### Kitchen integration events

| Event (`K/Kitchen.Contracts/Events/KitchenIntegrationEvents.cs`) | Publisher | Handler | KV2 |
|---|---|---|---|
| `MaterialsIssuedToKitchen` (`:25`) | **none** (V3 refuses kitchen issues) | `KI/IntegrationEvents/MaterialsIssuedToKitchenHandler.cs:42` (orphaned) | type kept `[Obsolete]`, handler removed, pending rows marked processed (K2, F14) |
| `MaterialsReturnedFromKitchen` (`:41`) | `KA/Returns/ConfirmMaterialReturn.cs:117` | **none** | type kept `[Obsolete]`, publisher removed (K2) |
| `KitchenPurchaseRequested` (`:52`) | `ExtraApplication.cs:95`, `PlanReleaseService.cs:283` | **none** (V3) | + nullable `ProductionLineId`; new Inventory PO handler (K6, V3) |
| `KitchenSeasonClosed` / `Activated` (`:60`/`:64`) | `CloseSeason.cs:103` / `ActivateSeason.cs:68` | `INV/.../IntegrationEvents/KitchenSeasonHandlers.cs:11,24` | **kept** (V4: they deactivate / reactivate the kitchen store) |

### INV3-KITCHEN-DEFERRED markers (all closed or explained at KZ)

| File:line | Defers | Closed in |
|---|---|---|
| `INV/Inventory.Application/Features/Documents/DocumentCommands.cs:682` | no season is not an error | K3 (season stamping) |
| `INV/Inventory.Application/Features/Purchasing/PurchaseOrders.cs:155` | plan/meal/servings null on PO detail | K6 |
| `INV/Inventory.Domain/Documents/StockDocument.cs:229` | `IssueTo.Kitchen` → `Issue.KitchenNotAvailable` | K3 (contract-only path, V2) |
| `INV/Inventory.Domain/Purchasing/PurchaseOrder.cs:45` | only Manual POs | K6 |
| `INV/Inventory.Infrastructure/Costing/KitchenCostingReaders.cs:91` | `BatchDirectory` empty | K11 (deleted) |
| `INV/Inventory.Infrastructure/Costing/KitchenCostingReaders.cs:103` | season reader reads PRs only | K3 |
| `INV/Inventory.Infrastructure/KitchenStoreStockReader.cs:36,88` | balances without expiry; no pending returns | K3/K7 |
| `scripts/kproof/proofs/lib.mjs:308-309,331-332` | `kitchenIssue` / `issue` helpers always fail | retired with their runners (K0) |

## 3. Kitchen ↔ Finance

Kitchen → Finance: none (no `Finance.Contracts` reference). Finance → `Kitchen.Contracts`:
- `IKitchenDirectory` + `IKitchenSeasonReader`: `OperationalReports.cs:42`, `PayrollFeatures.cs:303`, `LoanCollectionRules.cs:109`,
  `LoanLifecycle.cs:564`, `TransactionWorkflow.cs:29`, `GetTransactions.cs:97`, `TransactionRules.cs:21,190` (season must belong to
  the kitchen), `CreateIncomeExpense.cs:60,144`, `UpdateTransaction.cs:41`, `DimensionLookups.cs:73,114`,
  `FIN/Finance.Infrastructure/IntegrationEvents/VendorReceiptHandlers.cs:31`.
- `IKitchenSponsorReader` (`KI/Seasons/KitchenSponsorReader.cs:7`): `SponsorsList.cs:47,188,210`, `SponsorMonthQueries.cs:226`.
- Vendor receipt events (`FIN/Finance.Contracts/Events/FinanceIntegrationEvents.cs:20,28`, KitchenId/SeasonId) are published by
  Inventory (`VendorReceiptEvents.cs:46,57`); a kitchen-store receipt goes to the Kitchen fund (`VendorReceiptHandlers.cs:41,90`).
  **The D8 delete relies on this**: cancelling a receipt publishes `VendorReceiptCancelled` (Draft/Pending → cancelled, Approved →
  NeedsReview) — a preview warning, no new contract.
- `FinancialTransaction.ProductionOrderId` (`FinancialTransaction.cs:84`) is stored, never validated — left as is (old ids
  dangle after the reset; Finance never reads them).

## 4. Kitchen ↔ Beneficiaries / Suppliers / Hr

- Beneficiaries: `IFamilyDirectory` (`GetBeneficiaryLookup.cs:24`, `AddMealDistributionLine.cs:44`, `ConfirmMealDistribution.cs:47`).
  Kitchen implements `IFamilyUsageProbe` (`KI/Beneficiaries/KitchenBeneficiaryUsageProbe.cs:9`) and
  `IFamilyRestructureBlockerProbe` (`KitchenFamilyRestructureBlockerProbe.cs:9`) — both re-pointed to the new distributions (K8).
- Suppliers: `ISupplierDirectory` (sponsor names: production, reports, meals, seasons, distributions). The meal sponsor goes (D2);
  the sponsor moves to requests/lines (K6).
- Hr: `IEmployeeDirectory` (reports, extras, lookups, staff), `ILeaveDirectory` (`GetKitchenStaffDashboard.cs:66`). Role seeds in
  `Hr.Infrastructure/Seeding/KitchenRoleSeeder.cs` (called `HrModule.cs:131`) and `InventoryRoleSeeder.cs:567-601`.

## 5. Kitchen's own integration-event handlers (`KI/IntegrationEvents/`)

| Handler | Consumes | KV2 |
|---|---|---|
| `MaterialsIssuedToKitchenHandler.cs:41` | `MaterialsIssuedToKitchen` | removed (K2) |
| `PurchaseOrderReceivedHandler.cs:36` | `PurchaseOrderReceived` | rewritten: receipt into the store → `LineMaterialMovements` (K6) |
| `PurchaseOrderCancelledHandler.cs:28` | `PurchaseOrderCancelled` | rewritten for lines (K6) |

Job: `KI/Jobs/MealExpiryWriteOffJob.cs` (kept, re-pointed in K8).

## 6. Kitchen database

33 tables at K0 (`KitchenDbContext.cs:25-57`): Kitchens, KitchenStaff, Meals, RecipeIngredients, MaterialRequests(+Lines),
KitchenDeliveries(+Lines), KitchenStock, KitchenStockTransactions (insert-only), MaterialWriteOffs(+Lines), ProductionPlans(+Lines),
ProductionOrders(+Lines, Consumption, Requests, PurchaseShares, StatusHistory), ProductionExtras(+StatusHistory), MealBatches,
MealTransactions (insert-only), MealDistributions(+Lines, Allocations), MealWaste, KitchenMaterialReturns(+Lines), Seasons,
SeasonSponsors, SeasonReportSnapshots. 20 migrations in `KI/Persistence/Migrations/` (InitialKit … FamilyRenameV1). The KV2 model is
plan §C.2.

## 7. Kitchen endpoints at K0 (126 routes, 21 files in `KI/Endpoints/`)

| File | Prefix | Routes |
|---|---|---|
| KitchenEndpoints | `/api/kitchens` | GET `/`, `/mine`, `/staff-candidates`; POST `/`; PUT `/{id}`, `/{id}/active`; GET/POST `/{id}/staff`; DELETE `/{id}/staff/{employeeId}` |
| KitchenStaffDashboardEndpoints | — | GET `/api/kitchen/staff-dashboard`, `/api/kitchen/staff/by-employee/{employeeId}` |
| KitchenStockEndpoints | — | GET `/api/kitchen/stock` |
| KitchenSponsorEndpoints | `/api/kitchen/sponsors` | GET `/{supplierId}/summary` |
| SeasonEndpoints | `/api/kitchen/seasons` | GET `/`, `/{id}`; POST `/`; PUT `/{id}`; POST `/{id}/activate`; GET `/{id}/close-check`; POST `/{id}/close`; GET/POST `/{id}/sponsors`; PUT `/sponsors/{sponsorId}`, `/sponsors/{sponsorId}/active` |
| LookupEndpoints | `/api/kitchen/lookups` | GET `/employees`, `/products`, `/warehouses`, `/beneficiaries` |
| ProductionExtraEndpoints | `/api/kitchen/extras` | POST `/preview`, `/`; GET `/`, `/badge`, `/{id}`; PUT `/{id}/approve`, `/reject`, `/cancel`, `/reduce`; GET `/api/kitchen/lookups/production-meals` |
| ProductionRequestEndpoints | `/api/kitchen` | GET `/meals/{id}/availability`; POST `/production-requests`; GET `/reports/meals-by-sponsor` |
| KitchenReportEndpoints | `/api/kitchen/reports` | GET `/production/{orderId}`, `/production/{orderId}/csv`, `/production-plan/{planId}`, `/season/{seasonId}`, `/season/{seasonId}/sponsor/{supplierId}` |
| ReportEndpoints | `/api/kitchen-reports` | GET `/stock`, `/consumption`, `/production-cost`, `/meal-distributions`, `/material-waste`, `/meal-waste`, `/request-fulfilment`, `/planned-vs-produced`, `/material-returns`, `/extras`; GET `/api/kitchen-dashboard` |
| KitchenDeliveryEndpoints | `/api/kitchen-deliveries` | GET `/`, `/{id}`; PUT `/{id}/receive` |
| MaterialRequestEndpoints | `/api/material-requests` | GET `/`, `/{id}`; POST `/`, `/{id}/lines`; DELETE `/lines/{lineId}`; PUT `/{id}/submit`, `/cancel`, `/close`, `/reject` |
| KitchenMaterialReturnEndpoints | `/api/material-returns` | GET `/`, `/{id}`; POST `/`, `/{id}/lines`; DELETE `/lines/{lineId}`; PUT `/{id}/confirm`, `/cancel` |
| MaterialWriteOffEndpoints | `/api/material-write-offs` | GET `/`, `/{id}`; POST `/`, `/{id}/lines`; DELETE `/lines/{lineId}`; PUT `/{id}/confirm`, `/cancel` |
| MealEndpoints | `/api/meals` | GET `/`, `/{id}`; POST `/`; PUT `/{id}`, `/{id}/active`; POST `/{id}/ingredients`; PUT/DELETE `/ingredients/{ingredientId}` |
| MealBatchEndpoints | `/api/meal-batches` | GET `/`, `/{id}` |
| MealDistributionEndpoints | `/api/meal-distributions` | GET `/`, `/{id}`, `/{id}/allocations`; POST `/`, `/{id}/lines`; DELETE `/lines/{lineId}`; PUT `/{id}/confirm`, `/cancel` |
| MealWasteEndpoints | `/api/meal-waste` | GET `/`; POST `/` |
| ProductionPlanEndpoints | `/api/production-plans` | GET `/`, `/{id}`, `/{id}/requirements`; POST `/`; PUT `/{id}`; POST `/{id}/lines`; DELETE `/lines/{lineId}`; PUT `/{id}/approve`, `/close`; POST `/{id}/generate-request`, `/generate-orders`, `/release` |
| ProductionOrderEndpoints | `/api/production-orders` | GET `/`, `/{id}`; POST `/`; PUT `/lines/{lineId}`, `/{id}/produce`, `/{id}/cancel`, `/{id}/sponsor`; POST `/re-request`, `/{id}/request-materials` |
| MealCostEndpoints | `/api/production-orders` | GET `/{id}/meal-cost`; PUT `/{id}/batch-money` |

The KV2 410 map and its `replacedBy` targets are in `KitchenGoneEndpoints` (K2) and the run report (KZ).

## 8. Proof runners (`scripts/kproof/proofs/run.mjs`)

The shared fixture (`lib.mjs:190`) creates a kitchen, staff, an active season and the kitchen store — routes KV2 keeps. Since
INV3 the helpers `issue` / `kitchenIssue` / `issueAndReceive` / `toKitchen` always fail (INV3-KITCHEN-DEFERRED), so every runner
that calls them already failed on the base. Retired in K0 (E5: only runners whose **purpose** is a removed kitchen feature):
kw, ks1, ks2, se1, se2, se3, fix1, fix2, fix4, fix5, fix6, kx, kxf6 — see `RETIRED` in `run.mjs`. Non-kitchen runners that touch
kitchen routes for setup (fin3, fin6, rv3: `POST /api/kitchens`; fam: meal distributions; fc1: beneficiary lookup) keep running;
their setups are fixed in the phase that changes the route (E5). Mixed-purpose runners (bs, csv1, inv2, rv4, rv6, uom, rd2) keep
running; a proof inside them that tests a removed kitchen route is recorded as a known failure, not retired wholesale.

## 9. Gates

- `scripts/kproof/check-readiness-lock.mjs`: Kitchen rule = readiness lock before the first write in any handler that refreshes
  readiness / produces / confirms a write-off or return; row lock before the readiness lock; extra lock after. Updated in K2 for
  the new lock sites.
- `deploy/migrate/check-ledgers.sh`: kit insert-only tables are `KitchenStockTransactions` (dropped in K2 →
  `// check-ledgers: dropped` marker) and `MealTransactions`.
- `src/Ams.Analyzers/ScopeAnalyzer.cs` `ScopedSetTypeNames` (kitchen): KitchenStock, KitchenStockTransaction, MaterialRequest,
  KitchenDelivery, MaterialWriteOff, ProductionPlan, ProductionOrder, MealBatch, MealTransaction, MealDistribution, MealWaste,
  KitchenMaterialReturn, Season, ProductionExtra. K2: ProductionOrder → ProductionLine, + ProductionRun, ProductionRequest,
  OperationalPlan, KitchenReturn; the dropped names go.
