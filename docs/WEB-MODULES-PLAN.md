# Web migration plan — part 2: Inventory, Suppliers, Beneficiaries, Kitchen

**Web repo:** `association_web` (Angular 22, Arabic RTL, standalone, signals). HR/Identity is done: 68 of 70 routes wired.
**API repo:** `accosiation_api`, branch `kitchen` @ `35dc4de`. It is linear on top of `master` (+49 commits: `inventory-n0` → `split-sup-ben` → `kitchen` → KFIX-1).
**Design source:** `design/association-prototype.html`, the corrected prototype already mapped to the real API. The HR screens stay as they were built from `hr-module-prototype.html`.
**Date:** 2026-09-25

---

## 1. Scan findings (current state of the web app)

| Area | State | Consequence for this plan |
|---|---|---|
| Structure | `core` / `ui` / `util` / `layout` / `features/*`, enforced by `eslint-plugin-boundaries`. A feature can't import another feature. | Inventory and Kitchen screens both need the same reference data (products, warehouses, beneficiaries). That requires a new **`data`** layer that features are allowed to import (§3.1). |
| Routes | `app.routes.ts`: one Shell-wrapped parent with 7 lazy HR features. | Add 4 lazy module parents: `/inventory`, `/suppliers`, `/beneficiaries`, `/kitchen`. |
| Navigation | `Shell.navSections()`: one flat list filtered by permission, HR only. | Add a **module switcher**, as in the prototype, with each module's sections filtered by permission (§3.3). |
| Permissions | `core/permissions/permissions.ts` mirrors the **38** HR, Identity and Settings strings. | The backend catalog is now **153**. Mirror the Inventory, Suppliers, Beneficiaries and Kitchen permission classes verbatim, and prove the count against `GET /api/permissions/catalog`. |
| Errors | `ErrorDisplayService` looks each error code up in `ar.json` first (75 codes), then falls back to `detail` and logs a `console.warn`. | The API now localises **every** fixed-text code through resx, with `DefaultRequestCulture = ar`. For the new modules, show the server's `detail`; keep `ar.json` only for codes that need parameters or special handling (§3.4). |
| UI kit | `ams-table` (client-side), `ams-field` (text/number/date/select…), `ams-drawer` (tabs), pill, metric, meter, card, toast, `permission-matrix`. | Missing pieces: **server-paged table**, **async entity picker**, **document-lines editor**, **reason dialog**, **status flow**, **file upload**, quantity input that respects `AllowsFractions`, and CSV export (§3.5). |
| Dates | `core/date` already works in Cairo time (`todayCairo`, `formatInstantCairo`…). | Reuse it everywhere. `DateOnly` fields are sent as `yyyy-MM-dd`; UTC instants are shown in Cairo time. |
| Dev | `proxy.conf.json` sends `/api` to `:5280`. The README records the CORS/production notes. | No change. Run the API from `kitchen` (or `master` after §2 B0). |
| Prototype | `design/association-prototype.html` exists, but it marks K8–K10 as "not implemented yet". | Use it for Inventory, Suppliers and Beneficiaries. For K8–K10 plus KFIX-1, follow §4's screen spec until the prototype is updated. |

## 2. Backend gaps that block the web (found while scanning)

These have to land in the API **before** the screens that need them.

| # | Gap | Evidence | Blocks |
|---|---|---|---|
| G1 | **The Cook can't read any reference names.** The Cook's 23 permissions are all `Kitchen.*`. Every Kitchen DTO returns only `ProductId`, `WarehouseId` and `BeneficiaryId`. Product, warehouse and beneficiary lists need `Inventory.*.View`. | `KitchenRoleSeeder.CookPermissions()`; `IProductDirectory` / `IBeneficiaryDirectory` have only `GetAsync(ids)`. | Every Kitchen screen used by a Cook: recipe ingredients, requests, stock, the beneficiary picker for meal distribution. |
| G2 | **Employee names can't be resolved outside HR.** `WarehouseKeeperItem` and `KitchenStaffItem` carry only `EmployeeId`. Document actors (`ReceivedByEmployeeId`, `IssuedByEmployeeId`, …) are ids too. The only employee list is `GET /api/employees`, which requires `HR.Employees.View`. There is no `IEmployeeDirectory` in `Hr.Contracts`. | `WarehouseEndpoints`, `KitchenEndpoints`, `Hr.Contracts`. | The keeper and staff screens, and "who did it" columns everywhere. |
| G3 | **There is no "my scope" read.** `GET /api/inventory/warehouses` and `GET /api/kitchens` return **all** rows, whatever the caller's scope. The UI can't pre-select a keeper's warehouse or a cook's kitchen. | `GetWarehouses` and `GetKitchens` apply no scope. | The header scope selectors. |

**B0 — merge.** Optionally do KFIX-1b first (see `KFIX1-IMPLEMENTATION-REVIEW.md`). Then fast-forward `master` to `kitchen`; it is linear, so there are no conflicts. Tag it `modules-v1`.

**B1 — reference reads for the web.** One session, **no new permissions**, so the catalog stays at 153:
1. **`Hr.Contracts`: `IEmployeeDirectory`**, implemented in `Hr.Infrastructure`:
   - `GetAsync(ids) → EmployeeRef(Id, EmployeeNumber, FullNameAr, IsActive)`;
   - `SearchAsync(search, take, activeOnly)`.
2. **Enrich these DTOs**, adding fields at the end:
   - `WarehouseKeeperItem` and `KitchenStaffItem` gain `EmployeeNumber` and `FullNameAr`.
3. **Candidate pickers:**
   - `GET /api/inventory/warehouses/keeper-candidates?search`, gated by `Inventory.Warehouses.AssignKeeper`;
   - `GET /api/kitchens/staff-candidates?search`, gated by `Kitchen.Kitchens.AssignStaff`.
4. **Name resolution for document actors:** `GET /api/inventory/lookups/employees?ids=` (`Inventory.Warehouses.View`) and `GET /api/kitchen/lookups/employees?ids=` (`Kitchen.Kitchens.View`). Both return `EmployeeRef[]` and are capped at 200 ids.
5. **Kitchen reference lookups** (G1). All are gated by `Kitchen.Kitchens.View`, which every kitchen role holds, except beneficiaries:
   - `GET /api/kitchen/lookups/products?search&ids&take` → active products with `Sku`, `NameAr`, `UnitNameAr`, `AllowsFractions`. Needs a new `IProductDirectory.SearchAsync`.
   - `GET /api/kitchen/lookups/warehouses` → `{Id, Code, NameAr, IsActive}`. Needs a new `IWarehouseDirectory` in `Inventory.Contracts`.
   - `GET /api/kitchen/lookups/beneficiaries?search&ids&take` → `{Id, Number, FullNameAr, IsActive}`, gated by `Kitchen.MealDistributions.View`. Needs a new `IBeneficiaryDirectory.SearchAsync`.
6. **My scope** (G3):
   - `GET /api/inventory/warehouses/mine` → `{ hasAll, warehouseIds[] }`, from `IWarehouseContext`, authenticated;
   - `GET /api/kitchens/mine` → `{ hasAll, canOperateAll, kitchenIds[] }`, from `IKitchenContext`, authenticated.
7. **Rules:**
   - every new handler goes through the existing scope helpers or is org-wide by design (lookups);
   - no new AMS0002 pragma unless it is justified in CLAUDE.md;
   - the analyzer dependency rules must still pass, so check the direction of every new contract reference.
   - **Proofs:**
     - a Cook resolves product names, warehouse names and beneficiary search;
     - a KitchenManager sees staff names;
     - a Storekeeper's `warehouses/mine` returns only the warehouses assigned to them;
     - the catalog is still 153 and role counts are unchanged.

## 3. Web architecture for the new modules (M0)

### 3.1 New `data` layer
- `src/app/data/<module>/`, where the module is `inventory`, `suppliers`, `beneficiaries`, `kitchen` or `reference`. It holds typed **API clients plus models**, one file per backend endpoint group, read verbatim from each module's `*Contracts.cs` and `*Endpoints.cs`.
- ESLint: add the element type `data` (`src/app/data/*/**`).
  - `feature` → `data` is allowed.
  - `data` → `core` / `util` only.
  - `data` → `data` is allowed **only** into `data/reference`.
  - The path alias is `@data/*`.
- `data/reference/reference-store.ts`: signal caches for products, units, categories, warehouses, kitchens, meals, suppliers, beneficiaries and employee names.
  - Each cache picks **its source by permission**. For example, a user with `Inventory.Products.View` gets products from `/api/inventory/products`; a user with only Kitchen permissions gets them from `/api/kitchen/lookups/products`.
  - Caches invalidate after any master-data write.
  - A `resolve*(ids)` batch loader merges ids, with a 50 ms debounce.
- HR features stay where they are; no churn. The new modules are **one feature folder each**, `features/inventory/**`, `features/suppliers/**`, `features/beneficiaries/**` and `features/kitchen/**`, with sub-folders per screen, so screens inside a module can share code.

### 3.2 Routes
```
/inventory/{dashboard,receipts,distributions,transfers,adjustments,returns,kitchen-requests,kitchen-issues,
            kitchen-returns,stock,batches,transactions,reports/:key,products,categories-units,warehouses,
            contribution-kinds,settings}
/suppliers/{list,catalogue}
/beneficiaries/{list,needs,lookups}
/kitchen/{dashboard,requests,deliveries,stock,write-offs,returns,meals,production,meal-batches,
          distributions,waste,plans,reports/:key,kitchens}
```
- Each leaf gets `canMatch: [permissionGuard(<the view permission>)]`.
- Document detail opens in a **drawer**, with the query parameter `?open=<id>` so it can be deep-linked, as the HR employee drawer does.

### 3.3 Navigation and scope
- **Module switcher** at the top of the sidebar, matching the prototype's `MODS`. A module appears only if at least one of its nav items passes its permission check. `/` goes to the first module the user can see, not always `/employees`.
- **Scope selectors** in the header:
  - Inventory: a warehouse select, filled from `warehouses/mine` (plus "all" when `hasAll`);
  - Kitchen: a kitchen select, filled from `kitchens/mine`.
  - The selection is stored in `localStorage` per user, and passed as `warehouseId` / `kitchenId` query parameters.

### 3.4 Errors and i18n
- The interceptor sends `Accept-Language: ar`.
- `ErrorDisplayService.messageFor`: if the code is in `ar.json`'s `overrides` (parameterised or special codes, including the existing Leave.* ones), use it; **otherwise use the server's `detail`**, which the API has already translated. `console.warn` only when `detail` is missing.
- Keep the existing 75 HR entries under `errors` so HR behaviour doesn't change.
- Parameterised codes to handle on the client:
  - `KitchenIssue.InsufficientStock`, `MealDistribution.InsufficientStock` and `Production.InsufficientStock`: these name products and meals, so render the ids through the reference store;
  - `Distribution` entitlement shortfalls.

### 3.5 New UI components, in `ui/`, with no data access
| Component | Purpose |
|---|---|
| `ams-paged-table` | Server paging (`page`, `pageSize`, `totalCount`) and page-size choice. It wraps `ams-table`. |
| `ams-entity-picker` | Async search-select with debounced `search`, a keyboard-accessible RTL listbox, and a displayed label for the chosen id. |
| `ams-lines-editor` | Document lines: columns, an add row, remove, per-row quantity input with the step taken from `AllowsFractions`, and read-only mode once a document is not Draft. |
| `ams-reason-dialog` | Asks for a required reason (cancel / reject / discrepancy / override). It returns the text or null. |
| `ams-status-flow` | The status stepper (Draft ← Confirmed …), plus `docStatusPill(status)` mapping for every backend status enum. |
| `ams-file-drop` | Proof-of-receipt upload (image/PDF). Uses the same size/type rules as the HR contract upload. |
| `util/csv.ts` | Report export: UTF-8 BOM so Arabic opens correctly in Excel. It pulls rows with `export=true&pageSize=5000`, and the button only shows with the `*.Reports.Export` permission. |
| `core/format` | `qty(value, unit)`, `money(value)` (EGP, 2 decimals, `—` for null), `number` formatting, `code()` for document numbers. |

### 3.6 Conventions carried from sessions G and H
- Signals and standalone components; strict typing; **every** endpoint read verbatim from the API source, never guessed.
- Every write verified **live** against the running API in a browser, with request, response and screen state noted in PROGRESS.md.
- Route coverage is counted per module, like HR's 68/70. An endpoint that is deliberately never called gets a written reason.
- A responsive sweep at 1440, 1100, 768 and 390 px with no page-level horizontal overflow (compare `scrollWidth` against `clientWidth`).
- `ng lint` and `ng build --configuration production` pass cleanly after every session.

## 4. Sessions

| # | Repo | Scope | Endpoints | Exit proof (live) |
|---|---|---|---|---|
| **B0** | API | KFIX-1b (optional), fast-forward `master` to `kitchen`, tag `modules-v1` | — | `git log master` = `kitchen`; fresh-database bring-up is green |
| **B1** | API | §2 reference reads: `IEmployeeDirectory`, enriched keeper/staff DTOs, candidate pickers, name lookups, kitchen lookups, `mine` endpoints | ~11 new | Cook, KitchenManager and Storekeeper proofs; catalog 153 |
| **M0** | Web | §3 foundation: `data` layer and ESLint element, permissions ×153 (proved against the catalog), module switcher, scope selectors, reference store, error-display change, the 7 new UI components, `core/format`, CSV util | — | Log in as each of the 6 seeded roles. Each sees only its own modules and sections, and the scope selectors fill from `mine`. Lint is clean. |
| **M1** | Web | Inventory master data: products (+ minimum stock per warehouse), categories, units, warehouses (+ keepers with names and candidate picker), contribution kinds, settings (7 keys, typed editors) | ~30 | Create or edit a product; set a minimum-stock level; assign and remove a keeper; change `RequireDistributionProof` |
| **M2** | Web | Suppliers (list; drawer with details from the list row; catalogue link/unlink/preferred; catalogue by product) and Beneficiaries (search, include inactive, drawer tabs for info, needs and distributions; needs lifecycle with a cancel reason; social statuses and case types) | 28 | Link a product and set it as preferred; register a beneficiary; pause, resume, then cancel a need with a reason |
| **M3** | Web | Receipts (header, lines editor, confirm, cancel with reason) and distributions (lines with `NeedId` and optional batch override; proof upload/remove; entitlement override reason; cancel reason; history per beneficiary) | ~20 | Receipt → confirm creates batches (visible in M5). Distribution confirm is blocked without proof and succeeds after upload; exceeding the entitlement needs a reason |
| **M4** | Web | Transfers (dispatch; receive with quantity per line and a discrepancy reason), adjustments (counted vs system quantity, the threshold message), returns (both directions) | ~17 | A transfer received short needs a reason. An adjustment over the threshold can't be confirmed by its creator |
| **M5** | Web | Stock, batches, transactions (server paged); open kitchen requests → create an issue from a request; kitchen issues (FEFO lines, override, confirm, cancel); kitchen return receipts (receive); Inventory dashboard | ~15 | Issue from a request → confirm → the delivery appears in Kitchen (checked in M6). The dashboard matches psql |
| **M6** | Web | Kitchen setup and materials: kitchens and staff; meals and recipes; material requests (Draft/Submitted cancel, close, rejected reason visible); deliveries (receive with shortfall reason); kitchen stock (IsExpired); write-offs (confirm/cancel); material returns | ~40 | Receive M5's delivery short with a reason; cancel a write-off; a return confirmed here appears in Inventory as a return receipt |
| **M7** | Web | Kitchen production and meals: production orders (planned vs actual quantities, produce, cost panel); **meal batches** (on hand, use-by countdown); meal distributions (Bulk with recipient note / Beneficiaries with the beneficiary picker); meal waste (whole servings); production plans (requirements, generate shortage request (409 shown when one exists), generate orders, approve/close) | ~30 | Replay KFIX-1's §1 scenario **from the UI**: 3 lines × 5 servings → 4 allocations. Plan → shortage request → a second click is refused with a clear message |
| **M8** | Web | Reports: 13 Inventory and 9 Kitchen, each with filters, server paging and export gated by permission; Kitchen dashboard (including expired raw materials per product); a walkthrough per role; responsive sweep; README and PROGRESS | 22 reports + 2 dashboards | The CSV opens correctly in Excel with Arabic. Walkthroughs recorded for Storekeeper, InventoryManager, KitchenManager and Cook. Route coverage table per module |

The endpoint counts come from the API: Inventory 95, Suppliers 9, Beneficiaries 19, Kitchen 80, plus about 11 from B1. **Target: every endpoint with a real UI purpose is wired**, and each one that isn't has a written reason.

## 5. Owner decisions needed before M0 (defaults in bold)

1. **Module switcher vs one long sidebar.** Default: **a switcher**, as in the prototype.
2. **Where `/` lands.** Default: **the first module the user can see** (HR for HR staff, Kitchen for a Cook).
3. **Export format.** Default: **CSV (UTF-8 BOM) built on the client**. XLSX would need a library; SheetJS is about 400 KB.
4. **B1 route for Cook name resolution: lookups (above) or granting the Cook `Inventory.Products.View` and similar.** Default: **lookups**. Granting would widen what the Cook can see and change the role counts.

## 6. Risks

- **The 15-minute permission staleness** from the HR sessions now applies to scope too: a newly assigned keeper won't see a warehouse until their token refreshes. Show the same notice on the keeper and staff screens.
- **Large tables.** The meal-batch history (N1 in the KFIX-1 review) is unpaged; use `onlyAvailable=true` by default until KFIX-1b lands.
- **Shared dev database** full of KPROOF data: the UI will show it. Use it, and don't delete it (BR-007). Filter by `KPROOF` only when needed for screenshots.
