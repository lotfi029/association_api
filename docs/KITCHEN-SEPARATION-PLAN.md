# Plan: kitchen as a separate module: kitchen store, staff dashboard, Arabic-only, meal sponsor, availability → purchase order / material request (KS)

## 1. The change

### 1.1 Owner request (2026-09-26)

1. **Separation.**
   - The kitchen module is separate from the inventory, HR and accounting services.
   - **HR:** employees who work in the kitchen get their own dashboard. It appears in the HR module **and** the same dashboard appears in the kitchen module.
   - **Accounting:** the accounting part of the kitchen waits until the kitchen module is finished.
   - **Inventory:** the kitchen's inventory is separated from the main inventory and managed from the kitchen module. The management dashboard appears in **both** the inventory module and the kitchen module, and **the client chooses where it is managed from**.
2. **Arabic only.** No English columns or fields. The whole application is in Arabic.
3. **Meals.**
   - Add a **sponsor** to the meal.
   - When I pick a meal (with its ingredients) to produce N servings, check automatically whether the ingredients are in stock:
     - **Something missing** → a report of the missing ingredients, as a **purchase order** for those products.
     - **Everything available** → send a **request to the inventory** when I want to produce the meal.

### 1.2 Working decisions

These are assumptions made without asking. The owner confirms or overrides them before KS-A starts; §5 lists how to switch each one.

| # | Decision | Chosen | Why |
|---|---|---|---|
| **D1** | What the "kitchen inventory" is | A **kitchen store** (مخزن المطبخ): an inventory warehouse linked to a kitchen (`Warehouse.KitchenId`).<br>• It uses the same stock engine: receipts, batches, FEFO, adjustments, transfers and the ledger.<br>• It is **excluded from the main inventory** everywhere (lists, dashboards, distributions, reports' default filter).<br>• It is managed from the kitchen module. | Receiving, batches, expiry and adjustments already exist and are proven. A second stock engine would duplicate all of them. "Separated" means separate books and screens, not a second engine. |
| **D2** | Where it is managed from | The system setting **`KitchenStoreManagedFrom`**: `Kitchen` (default) \| `Inventory` \| `Both`. The **server** enforces it; the web only hides buttons. | "The client chooses" becomes one Settings value, changeable at any time. |
| **D3** | The kitchen staff dashboard | Built from `KitchenStaff` (the existing assignment) plus HR data (employee, job title, leave today). One endpoint, shown in **HR** (`HR.Employees.View`) and in **Kitchen** (`Kitchen.Kitchens.View`). Staff assignment stays in Kitchen; HR is read-only with a link. | One source of truth for who works in which kitchen. |
| **D4** | Accounting | **Deferred.** No new prices, costs or journal entries. Purchase orders carry quantities only. The existing meal cost fields are unchanged. | Owner: "keep it until finish this module". |
| **D5** | Meal sponsor | `Meal.SponsorSupplierId` (optional): a **supplier or donor record** (Suppliers module, any type, active).<br>• The production order copies it and can override it per order.<br>• The meal batch copies it at produce.<br>• Report: meals by sponsor. | The association already records donors as suppliers (DS uses the same record), so a sponsor is a donor and needs no new entity. |
| **D6** | What "exists in the inventory" means for a meal check | **Kitchen stock + the kitchen's own stores.** Main-inventory stock is shown **for information only** ("متوفر في المخزن الرئيسي — يحتاج تحويل"). | That is the separation in item 1. The info column tells the user a transfer could avoid a purchase. |
| **D7** | Missing vs available | Something missing → a **Draft purchase order** in the kitchen store for **the missing quantities only**, plus a production order in the new state **AwaitingPurchase** (بانتظار الشراء). **No material request yet.**<br>Everything available → the KW flow: the material request is created and submitted, the order goes to AwaitingMaterials, or to Ready if the kitchen already holds everything. | Owner: "if exist send a request … once I want to produce". The request goes out only when it can be fully met. <br>**Superseded by `KITCHEN-SEASONS-PLAN.md` §3 (SE-A2, F5):** the release now requests what the store has at once (an Initial request) **and** raises the PO for what is missing; the order waits in AwaitingPurchase and a TopUp request follows automatically once the PO is fully received. |
| **D8** | Arabic only | The web shows no English field, column, label, role name or enum value. In the API, every `NameEn`/`*En` becomes **optional** (nullable, never required, never shown). **Existing data is kept** (BR-007). The web always sends `Accept-Language: ar`. | No data loss. The English columns simply stop mattering. |

### 1.3 Resulting workflow (`design/association-prototype.html` v3.4)

```
Meal (recipe + sponsor)
  └─ «إنتاج هذه الوجبة»: servings N, kitchen, date → «فحص توفر المكوّنات»
        GET /api/kitchen/meals/{id}/availability
        per ingredient: required · in kitchen · in kitchen store · (main inventory, info) · missing
  ├─ everything in kitchen            → order Ready (جاهز للإنتاج)                        → «إنتاج»
  ├─ kitchen + store cover it         → «إرسال طلب للمخزن»: material request submitted,
  │                                     order AwaitingMaterials → store issues → kitchen receives → Ready → «إنتاج»
  └─ something missing                → «إنشاء أمر شراء بالنواقص»: PO Draft (printable report),
                                        order AwaitingPurchase (بانتظار الشراء)
        PO → «إرسال للمورد» (Sent) → receipt into the kitchen store linked to the PO → PO Received
        → the order's availability turns green → «إرسال طلب للمخزن» → AwaitingMaterials → … → «إنتاج»

Who issues from the kitchen store (KitchenStoreManagedFrom):
  Kitchen   → kitchen staff with Kitchen.Store.Operate, from the kitchen module
  Inventory → the store's keepers (Storekeeper), from the inventory module
  Both      → either
```

---

## 2. API: session KS-A (`accosiation_api`, branch `web-support-b1`, after KW-A)

It runs as **two commits in one session**:
- **KS-A1:** separation, kitchen store, staff dashboard, Arabic-only.
- **KS-A2:** sponsor, availability, purchase orders, production request.

**Permission catalog 153 → 157.**

| New permission | Admin | InventoryManager | Storekeeper | KitchenManager | Cook | HR / Employee / Manager |
|---|---|---|---|---|---|---|
| `Kitchen.Store.View` | ✓ | – | – | ✓ | ✓ | – |
| `Kitchen.Store.Operate` | ✓ | – | – | ✓ | – | – |
| `Inventory.PurchaseOrders.View` | ✓ | ✓ | ✓ | – | – | – |
| `Inventory.PurchaseOrders.Manage` | ✓ | ✓ | ✓ | – | – | – |

**Expected role counts** (confirm against how `RoleClaimSeeder` assigns: by prefix or by list):
- Admin 157;
- InventoryManager 76, if it gets `Inventory.*`;
- Storekeeper 39;
- KitchenManager 41, if it gets `Kitchen.*` minus its exclusions;
- Cook 24;
- HR 27, Employee 3, Manager 7.

If the seeder's rule gives a different number, **the rule wins**. Record the actual numbers.

**Kitchen users on purchase orders:** they never need the `Inventory.PurchaseOrders.*` claims. Every purchase-order endpoint also accepts `Kitchen.Store.View` (reads) or `Kitchen.Store.Operate` (writes), for purchase orders whose warehouse is a kitchen store in their scope.

### 2.1 KS-A1: separation

#### Kitchen store (Inventory)

| # | Change |
|---|---|
| **S1** | `Warehouse` gains `Guid? KitchenId`: a **kitchen store** ⇔ `KitchenId != null`.<br>• Validate `KitchenId` through `IKitchenDirectory` (it must exist and be active).<br>• Create and update take it.<br>• It can change only while the warehouse has **zero stock and no open documents**; otherwise 409 `Warehouse.KitchenLinkLocked`.<br>• Migration `KSKitchenStore`: nullable column plus an index. Existing warehouses stay main (null). |
| **S2** | Warehouse DTOs gain `kitchenId`, `kitchenNameAr` and `isKitchenStore`. `GET /api/inventory/warehouses` gains `?kind=Main\|Kitchen\|All`, default **Main**, plus `?kitchenId=`. The existing `lookup`/scope endpoints take the same `kind` filter, default Main. |
| **S3** | **Main inventory excludes kitchen stores by default.** Every list or report that takes an optional warehouse filter and returns data across several warehouses (stock, batches, transactions, receipts, transfers, adjustments, returns, dashboard, reports) defaults to `kind=Main`. Passing `kind=Kitchen`/`All` or an explicit kitchen-store `warehouseId` returns it, if the caller's scope allows. List the endpoints you changed in PROGRESS. |
| **S4** | **Distributions to beneficiaries can't use a kitchen store:** create and header-update return 400 `Distribution.WarehouseIsKitchenStore`. The DS `sources` and `available-stock` reads return 400 for a kitchen store too. |
| **S5** | **Kitchen issues come from the kitchen's own stores.** A `KitchenIssue` for kitchen K must use a store with `KitchenId == K`, **when K has at least one active store**; otherwise 400 `KitchenIssue.WarehouseNotKitchenStore`.<br>A kitchen **without** a store keeps today's behaviour (any main warehouse), so existing data and flows don't break. Record this transition rule in CLAUDE.md.<br>Transfers main ↔ kitchen store are allowed: that is how donated goods move into the kitchen. |
| **S6** | **The setting.** Seed `KitchenStoreManagedFrom` = `Kitchen` (category Kitchen), with allowed values `Kitchen\|Inventory\|Both`. Enforce the values in the settings validator (400 otherwise). Read it through `ISettingsReader`, the existing mechanism; don't read the table directly. |
| **S7** | **Access to a kitchen store**, one rule in `WarehouseScopeGuard` (all inventory handlers already call it).<br>**View:** the caller is in scope if any of these holds:<br>• they are a keeper of the store;<br>• they have the existing "view all warehouses" right;<br>• they have `Kitchen.Store.View` **and** the store's kitchen is in their kitchen scope (`Kitchen.Contracts.IKitchenScopeReader.GetKitchenIdsAsync(userId)`, new; `Kitchen.Kitchens.ViewAll` means every kitchen).<br>**Operate:**<br>• the **inventory side** may operate (keeper, or the "operate all warehouses" right) only when the mode is `Inventory` or `Both`;<br>• the **kitchen side** may operate (`Kitchen.Store.Operate` plus kitchen scope, or `Kitchen.Kitchens.OperateAll`) only when the mode is `Kitchen` or `Both`.<br>Main warehouses are unchanged.<br>A blocked write returns **403 `Warehouse.ManagedFromOtherModule`**, with an Arabic message naming the module that manages it. |
| **S8** | **Endpoint policies.** The kitchen side must reach the store operations without holding inventory claims. For each endpoint the kitchen module needs, the policy becomes **"the inventory permission OR the kitchen-store permission"**, through one helper (`RequireAnyPermission(...)`), and the scope guard (S7) does the real restriction.<br>**Reads** (`Kitchen.Store.View`): stock, batches, transactions, receipts (list, detail), transfers (list, detail), adjustments (list, detail), kitchen issues (list, detail), material requests queue, products lookup, units lookup, suppliers lookup.<br>**Writes** (`Kitchen.Store.Operate`): receipts create, update, confirm, cancel; adjustments create, confirm; transfers receive (into the store); kitchen issues create, confirm; kitchen returns receive.<br>List every endpoint changed in PROGRESS. Nothing else gains an alternative permission. |
| **S9** | **The kitchen-store overview** (the dashboard shown in both modules): `GET /api/inventory/kitchen-stores/overview?kitchenId=`, gated `Inventory.Stock.View` OR `Kitchen.Store.View`, scope-filtered.<br>• **Per store:** kitchen name, products in stock, low-stock count (existing minimum levels), expiring within `ExpiryWarningDays`, expired, open material requests from that kitchen (Submitted/PartiallyIssued), open purchase orders, orders AwaitingPurchase, last receipt date.<br>• **Top level:** `managedFrom`, `canOperateFromInventory` and `canOperateFromKitchen` (booleans for **this caller**, evaluated with the S7 rule). |

#### Kitchen staff dashboard (Kitchen + HR contracts)

| # | Change |
|---|---|
| **S10** | New `Hr.Contracts.ILeaveDirectory.GetOnLeaveAsync(IReadOnlyCollection<Guid> employeeIds, DateOnly date)` → `(EmployeeId, LeaveTypeNameAr, From, To)` for **approved** leaves covering the date. Implement it in `Hr.Infrastructure`. It exposes no other leave data. |
| **S11** | `GET /api/kitchen/staff-dashboard?kitchenId=`, gated `Kitchen.Kitchens.View` OR `HR.Employees.View`.<br>• **Scope:** HR and `ViewAll` see every kitchen; other callers see their kitchen scope.<br>• **Response:** KPIs (active kitchens, total staff, on leave today, kitchens with no staff, employees in more than one kitchen), plus rows `{employeeId, employeeNumber, fullNameAr, jobTitleAr, departmentAr, kitchenId, kitchenNameAr, assignedFrom, isActive, onLeaveToday, leaveTypeNameAr?}`.<br>• Names come from `IEmployeeDirectory` (B1), so there are **no GUIDs** in the output.<br>`GET /api/kitchen/staff/by-employee/{employeeId}`, same gate: the kitchens that employee works in, for the HR employee drawer. |
| **S12** | **Arabic only (API side).**<br>• List every `*En` property: `grep -rn "NameEn\|FullNameEn\|TitleEn\|DescriptionEn"` across all modules.<br>• For each one that is required, make it **optional**: validators drop the rule, the column becomes nullable. Migrations are **per module**, named `KSArabicOnly`, and only where a column changes.<br>• DTO fields stay (nullable), for compatibility. Existing values are kept.<br>• Arabic names stay required.<br>Record the list in PROGRESS. |

**KS-A1 proofs** (live; KPROOF UTF-8 data; never delete):
1. Create **KPROOF-مخزن مطبخ المقر**, linked to the kitchen. Main lists no longer show it; `kind=Kitchen` does. A distribution on it → 400.
2. **Mode Kitchen.** The KitchenManager creates and confirms a receipt into the store → 200, and the stock appears. The Storekeeper (a keeper of the store) confirming a receipt → 403 `ManagedFromOtherModule`, with the Arabic message.
3. **Mode Inventory:** the reverse of proof 2. **Mode Both:** both succeed.
4. The kitchen's material request is issued from the store. An issue to that kitchen from a main warehouse → 400. A kitchen without a store still issues from main, as before.
5. The overview endpoint as KitchenManager and as Storekeeper: same numbers, and the `canOperate…` flags follow the mode.
6. The staff dashboard as **HR** (all kitchens) and as **KitchenManager** (own kitchen only), with the leave-today flag proven by an approved KPROOF leave. There are no GUIDs.
7. A create with **no** `nameEn` on every entity that had one → 201.
8. **Gates:**
   - build `-warnaserror` and `format --verify-no-changes`;
   - catalog 157 and role counts as recorded;
   - no new AMS0002 pragma without a CLAUDE.md justification;
   - fresh-database bring-up on `ams_modular_fresh`, then drop it.

Commit `KS-A1: kitchen store separation, managed-from setting, staff dashboard, Arabic-only`.

### 2.2 KS-A2: sponsor, availability, purchase orders

#### Sponsor (Kitchen)

| # | Change |
|---|---|
| **P1** | `Meal.SponsorSupplierId Guid?`. Create and update take it; validate it through `ISupplierDirectory` (exists and active; any type). Meal DTOs add `sponsorSupplierId` and `sponsorNameAr`, **resolved server-side**, because kitchen roles don't hold `Suppliers.View`. The meal list takes a `?sponsorId=` filter. |
| **P2** | `ProductionOrder.SponsorSupplierId Guid?`: copied from the meal when the order is created (plan release, manual, production request), and overridable on create and in Draft/open states. `MealBatch.SponsorSupplierId` is copied at produce. DTOs (orders, meal batches, meal distribution lines) add `sponsorNameAr`. |
| **P3** | Report `GET /api/kitchen/reports/meals-by-sponsor?from&to&kitchenId`, gated `Kitchen.Reports.View`: per sponsor (plus "بدون راعٍ"), the orders produced, servings produced, servings distributed and servings wasted. Paging and export follow `PagingRules`. |
| **P4** | Migration `KSMealSponsor`: three nullable columns plus indexes. |

#### Availability (Kitchen reads Inventory through a contract)

| # | Change |
|---|---|
| **P5** | New `Inventory.Contracts.IKitchenStoreStockReader.GetAsync(Guid kitchenId, IReadOnlyCollection<Guid> productIds, DateOnly asOf)` → per product: `InKitchenStores` (non-expired, in active stores of that kitchen, **minus the unissued remainder of that kitchen's open material requests**) and `InMainInventory` (non-expired, main warehouses, information only).<br>A kitchen with no store is in legacy mode: `InKitchenStores` = main-inventory stock, and `InMainInventory` = 0.<br>Check that the project references create no cycle; contracts reference no module. |
| **P6** | `GET /api/kitchen/meals/{id}/availability?kitchenId&servings&date`, gated `Kitchen.Meals.View` plus the kitchen scope guard.<br>**Required quantities:** use the **same scaling rule** as `PlanShortageCalculator`. Extract a shared `RecipeRequirement` if it isn't already one function.<br>**Per ingredient:** `productId, productNameAr, unitSymbolAr, required, inKitchen` (non-expired `KitchenStock`, same as the calculator), `inTransit, toRequest = max(0, required − inKitchen − inTransit), inKitchenStore, missing = max(0, toRequest − inKitchenStore), inMainInventory`.<br>**Result:** `status` = `Ready` (toRequest = 0 for all) \| `RequestNeeded` (missing = 0 for all) \| `PurchaseNeeded`.<br>Also returns `kitchenHasStore` and the default store (`storeWarehouseId`, `storeNameAr`). An inactive meal returns 409 `Production.MealInactive`. |

#### Purchase orders (Inventory)

| # | Change |
|---|---|
| **P7** | **The entity.** `inv.PurchaseOrders`: `Id`, `Number` (`PO_000001`, existing numbering service), `WarehouseId`, `Guid? SupplierId`, `Status : byte { Draft=1, Sent=2, PartiallyReceived=3, Received=4, Cancelled=5 }`, `Source : byte { Manual=1, KitchenMealCheck=2, KitchenPlanRelease=3 }`, `Guid? SourceKitchenId`, `Guid? SourceProductionOrderId`, `Guid? SourcePlanId`, `Guid? SourceMealId`, `int? Servings`, `Notes`, `CancelReason`, created/sent audit.<br>`inv.PurchaseOrderLines`: `Id`, `ProductId`, `Quantity` (18,3) > 0, `ReceivedQuantity` (18,3) ≥ 0, `Notes`, with a unique index on (PurchaseOrderId, ProductId).<br>**No prices** (D4). Migration `KSPurchaseOrders`. |
| **P8** | **Endpoints** (`/api/inventory/purchase-orders`):<br>• list, with filters status, warehouse, kind, kitchen, supplier and source;<br>• detail;<br>• create (manual);<br>• update header and lines (Draft only);<br>• `send` (Draft → Sent; a supplier is required at send, 400 otherwise);<br>• `cancel` (Draft/Sent with a reason; a PO with receipts can't be cancelled → 409).<br>Gated `Inventory.PurchaseOrders.View/Manage` OR `Kitchen.Store.View/Operate` (kitchen stores only). The scope guard runs on the warehouse, with the S7 rule. |
| **P9** | **Receiving against a PO.** `Receipt` gains `Guid? PurchaseOrderId`; create takes it, and it must be Sent or PartiallyReceived, with the same warehouse and supplier.<br>On **receipt confirm**, in the same transaction, each receipt line adds to the PO line with the same product, and the PO status becomes PartiallyReceived or Received (Received when every line has received ≥ its quantity). Over-receipt is allowed and recorded.<br>Cancelling a confirmed receipt isn't possible today; if it becomes possible, reverse the counts. Then publish the integration event `PurchaseOrderReceived { PurchaseOrderId, WarehouseId, KitchenId?, SourceProductionOrderId?, IsFullyReceived }` through the outbox. |
| **P10** | **The inbox handler that creates POs from the kitchen**, `KitchenPurchaseRequested { PurchaseOrderId (pre-assigned by Kitchen), KitchenId, StoreWarehouseId, Source, ProductionOrderId?, PlanId?, MealId?, Servings?, Lines[{ProductId, Quantity}] }`.<br>• It creates the Draft PO with **that Id** and is idempotent (an existing Id → no-op).<br>• Preferred supplier: none. The user picks one before Send, and the web suggests them from the supplier catalogue (`preferred` flag).<br>• Actor: system. |

#### The production request (Kitchen)

| # | Change |
|---|---|
| **P11** | `ProductionOrderStatus` gains **`AwaitingPurchase = 7`**. `ProductionOrder` gains `Guid? PurchaseOrderId`, a domain method `AwaitPurchase(Guid poId)`, and `Cancel` allowed from AwaitingPurchase. Migration `KSAwaitingPurchase`. |
| **P12** | `POST /api/kitchen/production-requests { kitchenId, mealId, servings, productionDate, sponsorSupplierId?, storeWarehouseId?, notes }`, gated `Kitchen.Production.Create` plus the scope guard. It runs in **one kit transaction**:<br>1. Create a **one-line production plan** (`Origin = QuickRequest`, a new byte enum `PlanOrigin { Manual=1, QuickRequest=2 }` on `ProductionPlan`, default Manual). Plans list shows it with the label «طلب سريع».<br>2. Run the **KW release pipeline** (`PlanOrderFactory` + `PlanShortageCalculator`), extended by P13. **Don't write a second one.**<br>3. **Response:** `{ planId, planNumber, productionOrderId, productionOrderNumber, status, materialRequestId?, materialRequestNumber?, purchaseOrderId?, purchaseOrderNumber?, lines }`, where `lines` is the P6 availability snapshot used. |
| **P13** | **Extend the release** (applies to KW `release` and P12 alike). After computing the shortfall (`toRequest`), check the kitchen store through P5.<br>• **Any line `missing > 0`:**<br>&nbsp;&nbsp;– don't create a material request;<br>&nbsp;&nbsp;– the new orders become **AwaitingPurchase**;<br>&nbsp;&nbsp;– emit `KitchenPurchaseRequested`, with a pre-assigned PO Id stored on the orders and the plan, the missing quantities only, and Source `KitchenMealCheck` (P12) or `KitchenPlanRelease` (release);<br>&nbsp;&nbsp;– the store is `storeWarehouseId`, else the kitchen's only active store, else 400 `Production.StoreRequired` when it has several;<br>&nbsp;&nbsp;– in legacy mode (no store) the PO warehouse is required in the body (400 otherwise).<br>• **Otherwise:** the KW behaviour, unchanged (a submitted request → AwaitingMaterials, or Ready). <br>**Superseded by SE-A2 (`KITCHEN-SEASONS-PLAN.md` §3, F5):** `fromStore = min(toRequest, store)` → an Initial request (Submitted); `missing = toRequest − fromStore` → `KitchenPurchaseRequested`; status AwaitingPurchase if anything is missing, else AwaitingMaterials (or Ready). Built as KS-A2 described, then replaced in SE-A2. |
| **P14** | **Request the materials after purchase:** `POST /api/production-orders/{id}/request-materials`, gated `Kitchen.Production.Create`, AwaitingPurchase only.<br>• Recompute P6 for all of the plan's AwaitingPurchase orders together.<br>• Still missing → 409 `Production.MaterialsStillMissing`, with the lines in `extensions`.<br>• Otherwise create and submit the shortfall request (reuse the release step), and the orders become AwaitingMaterials (or Ready).<br>`PurchaseOrderReceived` (inbox) doesn't change status. It only refreshes the kitchen's `awaitingPurchase` badge data; the user presses the button (D7).<br>Order DTOs add `purchaseOrderId` and `purchaseOrderNumber`; the status filter accepts AwaitingPurchase. <br>**SE-A2 (F3/F4):** a fully received PO now raises the TopUp request automatically (`PurchaseOrderReceived` inbox, idempotent); `request-materials` stays as the manual fallback (409 while anything is still missing, else a TopUp). |
| **P15** | **Errors + resx** (ar, plus en kept for completeness):<br>• `Warehouse.KitchenLinkLocked`<br>• `Warehouse.ManagedFromOtherModule`<br>• `Distribution.WarehouseIsKitchenStore`<br>• `KitchenIssue.WarehouseNotKitchenStore`<br>• `Production.StoreRequired`<br>• `Production.MaterialsStillMissing`<br>• `PurchaseOrder.NotEditable`<br>• `PurchaseOrder.SupplierRequired`<br>• `PurchaseOrder.HasReceipts`<br>• `Receipt.PurchaseOrderMismatch`<br>Arabic text is written by you, in the tone of the existing messages. |

**KS-A2 proofs** (live, as the named role; KPROOF UTF-8; never delete):
1. **Sponsor.** A meal with sponsor KPROOF-DON-A → its detail shows `sponsorNameAr`. An order created from it copies the sponsor; override it on one order. Produce → the meal batch carries the sponsor. `meals-by-sponsor` counts it.
2. **Availability, three states** (KitchenManager):
   - kitchen stock covers everything → `Ready`;
   - the store covers the rest → `RequestNeeded`;
   - one ingredient short → `PurchaseNeeded`, with `missing` equal to the hand-computed number and `inMainInventory` shown.
3. **The production request, all three branches:**
   - Ready → the order is Ready, with no request and no PO;
   - RequestNeeded → the request is **Submitted** and the order AwaitingMaterials;
   - PurchaseNeeded → the order is AwaitingPurchase, **no request**, and within seconds the PO exists as Draft with **the same pre-assigned Id** and only the missing lines (psql).
4. **PO lifecycle** (mode Kitchen, as KitchenManager, **no inventory claims**):
   - send without a supplier → 400;
   - pick a supplier → Sent;
   - a partial receipt linked to the PO → PartiallyReceived;
   - the rest → Received, and `PurchaseOrderReceived` is processed.
5. `request-materials`: before the receipt → 409, with the lines; after → the request is Submitted and the order AwaitingMaterials. Then the KW path to the end: issue from the store (mode Kitchen, as KitchenManager) → receive → Ready → produce → the plan is Closed.
6. **KW release on a normal plan** with one missing ingredient → AwaitingPurchase plus a PO (Source KitchenPlanRelease).
7. **Idempotency:** replay the `KitchenPurchaseRequested` inbox message → still one PO.
8. **Gates** as in KS-A1; catalog 157.

Commit `KS-A2: meal sponsor, ingredient availability, purchase orders, production request`. Don't push. Add PROGRESS `## KS-A1` and `## KS-A2`, and a CLAUDE.md `### KS corrections` note (S5 transition rule, S7 access rule, P13 branch rule).

---

## 3. Web: session KS-W (`association_web`, after KW-W)

It runs as two commits: **KS-W1** (separation, dashboards, Arabic-only) and **KS-W2** (sponsor, availability, POs).

### 3.1 KS-W1

| # | Change |
|---|---|
| **W1** | **Arabic-only sweep.**<br>• Remove every English field, column and label (`nameEn`, "الاسم الإنجليزي", "بالإنجليزية", …) from lists, forms, drawers and exports. Forms stop sending `nameEn`.<br>• Role names are shown through an Arabic map (`Admin` → مدير النظام, `HR` → الموارد البشرية, `InventoryManager` → مدير المخازن, `Storekeeper` → أمين المخزن, `KitchenManager` → مدير المطبخ, `Cook` → طاهٍ, `Manager` → مدير, `Employee` → موظف); custom roles show their stored name.<br>• Every enum value goes through an Arabic label map, including setting values.<br>• The HTTP interceptor always sends `Accept-Language: ar`.<br>• **Gate:** a Playwright **Latin-letter sweep** over every routed page and drawer, as each of the six roles. It fails on `/[A-Za-z]{2,}/` in visible text outside codes (`^[A-Z]{2,5}[_-]\d+$`, SKU, batch numbers), emails, phones and `dir="ltr"` values. |
| **W2** | **Kitchen store in the inventory module.**<br>• The warehouse scope selector and every main list pass `kind=Main` (or rely on the default) and never show kitchen stores.<br>• Warehouses page: a "المطبخ المرتبط" column and field (create/edit), plus a filter رئيسي / مخازن المطابخ.<br>• New nav section **«مخازن المطابخ»** with «لوحة مخازن المطابخ» (S9) and «أوامر الشراء» (W8), plus the kitchen-store stock and documents lists with `kind=Kitchen`.<br>• Write buttons show only when `canOperateFromInventory`. |
| **W3** | **Kitchen store in the kitchen module.** Nav section **«مخزن المطبخ»**:<br>• لوحة مخزن المطبخ (S9, same component);<br>• أرصدة المخزن;<br>• استلام (receipts into the store);<br>• صرف طلبات المواد (issue from the kitchen's requests, from the store);<br>• تسوية;<br>• أوامر الشراء.<br>Write buttons show only when `canOperateFromKitchen`. When the mode is Inventory, a banner says «يُدار مخزن المطبخ من وحدة المخازن — العرض فقط».<br>**Build it once:** a lazy `features/kitchen-store` feature, mounted under both the inventory and the kitchen routes with route `data: { context: 'inventory' \| 'kitchen' }`. Reuse the existing inventory page components through that feature, within the ESLint boundaries. If a boundary forbids an import, lift the shared piece into `ui/` or `data/`; don't disable the rule. |
| **W4** | **Settings:** `KitchenStoreManagedFrom` as a radio group with three options (المطبخ / المخازن / كلاهما) and a one-line explanation, under Settings → المطبخ. |
| **W5** | **Kitchen staff dashboard** (S11): one component (`features/kitchen-staff-dashboard`), mounted at **HR → «موظفو المطبخ»** (`HR.Employees.View`) and **Kitchen → «طاقم المطبخ»** (`Kitchen.Kitchens.View`).<br>• KPIs; a table with kitchen, employee number, name, job title, assigned-since and today's status (حاضر / في إجازة: النوع); a kitchen filter.<br>• In HR, a link «إدارة الإسناد من وحدة المطبخ», shown only if the user has the kitchen permission.<br>• The HR employee drawer gains «المطابخ» from `staff/by-employee`. |

### 3.2 KS-W2

| # | Change |
|---|---|
| **W6** | **Meal sponsor:**<br>• a «الراعي» select on meal create and edit (active suppliers and donors, labelled "الاسم — النوع");<br>• a «الراعي» column and filter on the meals list;<br>• sponsor shown in the meal drawer, production orders, meal batches and meal distributions;<br>• the report «الوجبات حسب الراعي» in kitchen reports. |
| **W7** | **«إنتاج هذه الوجبة»** in the meal drawer (and a "طلب إنتاج وجبة" button on the production orders page):<br>• inputs: servings (whole number), kitchen (operable scope), date, and the sponsor (defaults to the meal's);<br>• «فحص توفر المكوّنات» → the P6 table (المكوّن، المطلوب، في المطبخ، في الطريق، في مخزن المطبخ، العجز، في المخزن الرئيسي «للعلم») with a status banner (green / amber / red);<br>• then **one** primary button by status: «إنتاج مباشرة» (Ready) / «إرسال طلب للمخزن» (RequestNeeded) / «إنشاء أمر شراء بالنواقص» (PurchaseNeeded).<br>All three call P12, then open the created order's drawer (`?open=`). |
| **W8** | **Purchase orders:**<br>• **List:** number, store, kitchen, supplier, source (يدوي / فحص وجبة / خطة إنتاج), status, and lines received / ordered.<br>• **Drawer:** lines with ordered and received quantities; a supplier select that puts the catalogue's preferred suppliers for these products first; «إرسال للمورد»; «استلام» (opens the receipt form prefilled with the PO, the remaining quantities, the store and the supplier); «إلغاء» with a reason.<br>• **«طباعة التقرير»:** a print stylesheet giving an Arabic A4 page with the association header, the PO number and date, the kitchen and meal/servings (when from a check), and the lines table.<br>• Reached from both modules (W2/W3). |
| **W9** | **Production orders:**<br>• the new status «بانتظار الشراء» in `docStatusPill`, and a PO column/link;<br>• the drawer for AwaitingPurchase shows the **live availability** (P6) and «إرسال طلب للمخزن» (P14), enabled when nothing is missing, with the 409 lines shown otherwise;<br>• an `awaitPurchase` nav badge;<br>• plans list: a «طلب سريع» tag for `QuickRequest`. |
| **W10** | **Prototype:** `design/association-prototype.html` **v3.4** is the UI target for W1–W9. Build from its sections and Arabic copy. |

**Proofs** (live, **as KitchenManager, Storekeeper, Cook and HR**, through the real `/login`; zero 403s and zero GUIDs; KPROOF UTF-8; never delete):
- the Latin sweep passes for all six roles;
- the kitchen store is visible in both modules with the same numbers; write buttons follow the mode, checked by switching it three times as Admin;
- the staff dashboard is identical in HR and Kitchen (own kitchen only for KitchenManager);
- meal with sponsor → check → each of the three branches → PO print → receive against the PO → request-materials → issue → receive → Ready → produce → the meal batch shows the sponsor;
- lint and production build clean, responsive sweep (390/768/1440) of the touched pages, and `/employees`, `/leaves` and `/roles` still work.

Commits `KS-W1: kitchen store in both modules, staff dashboard, Arabic-only` and `KS-W2: meal sponsor, availability check, purchase orders`. Add PROGRESS `## KS-W1` and `## KS-W2`. Don't push.

---

## 4. Order and release

```
API  web-support-b1: B1 → B1.1 → B1.2 → B1.3 → DS-A → KW-A → KS-A1 → KS-A2   (merge first)
Web  master:         M0.1 … M9.4 → M9.5 → DS-W → KW-W → KS-W1 → KS-W2        (push after the API merge)
```

**Accounting (deferred, D4):** once the kitchen is closed out, a separate plan adds prices to purchase orders, cost of meals by sponsor, and entries.

## 5. Switching a decision later

| If the owner says | Change |
|---|---|
| "Kitchen inventory must be a separate stock, not a warehouse" | Replace S1–S9 with a Kitchen-side store engine. This is the expensive route: it duplicates receipts, batches and counts. **Not recommended.** |
| "Main inventory stock counts in the meal check" | P5: add `InMainInventory` into the covered quantity, and P13 then creates a **transfer request** instead of a PO for that part. |
| "Send the request for the available part and buy the rest" | P13: create the request for `toRequest − missing` **and** the PO. The order stays AwaitingPurchase until both are complete. **Now the chosen behaviour (SE-A2, F5).** |
| "The sponsor is free text" | P1: `SponsorName nvarchar(200)` instead of the supplier id. The report groups by text. |
