# Completion plan: close B1 and M0, merge, then finish the web (M1–M8)

**Input:** `B1-M0-IMPLEMENTATION-REVIEW.md` (R1–R10).

**Order:** B1.1 (API) → the owner merges the API → **one web session: M0.1 → M1 → … → M8** (§4–§6).

Each session is one commit. Nothing is pushed until the owner says so at step 3.

---

## 1. B1.1, API (`accosiation_api`, branch `web-support-b1`, second commit)

| # | Change | Proof |
|---|---|---|
| **B1.1-1** (R6) | **Assign role before access is granted.** In `AssignRoleHandler`, after the employee is loaded: if `employee.SecurityStamp is null` (access was never granted), return `Result.Failure(EmployeeErrors.AccessNotGranted)`, a **409** `Employee.AccessNotGranted` ("يجب منح الموظف صلاحية الدخول أولًا."). Add the ar and en resx entries. An employee whose access was *revoked* (stamp not null) still accepts roles, as today. | A new employee: assign role → 409 with Arabic `detail`. Grant access, then assign → 204. A revoked employee: assign → 204. |
| **B1.1-2** (R3) | **Operate scope per item.** `ScopeItem(Guid Id, string? Code, string NameAr, bool IsActive, bool CanOperate)`. `CanOperate` = `CanOperateAll`, or the caller keeps this warehouse / is staffed on this kitchen. One extra read of keeper/staff rows (not watched types, so no pragma). | Admin: every item has `canOperate: true`. Storekeeper: their one warehouse, `canOperate: true`. A test role with `Inventory.Stock.ViewAllWarehouses` but not `OperateAll`, holding one keeper row: all active warehouses listed, only the kept one with `canOperate: true`. Delete that test role afterwards if you created it (roles, not business data). |
| **B1.1-3** (R7) | **Module error localisation audit.** With `Accept-Language: ar`, trigger one fixed-text 4xx per module. Suggested codes: `Inventory.InsufficientStock`, `Kitchen.MaterialRequests.*` 409, `Beneficiaries.BeneficiaryInactive`, `Suppliers.*` duplicate, `Employee.*`. Any code whose `detail` is English gets its missing ar resx entry. | A table in PROGRESS.md: code, detail before, detail after. `Auth.*` codes and the framework's top-level validation `detail` are out of scope (the web covers them). |
| **B1.1-4** (R9) | **Background job check** (verification only). Start the API with background loops on and one meal batch past its use-by time; keep it running for 10 minutes. | Exactly one KMX `Expired` row, no second write-off, no process exit. If it does crash, stop and report the stack trace. |
| **B1.1-5** (R8) | **UTF-8 test-data rule.** Add to CLAUDE.md: live test writes send UTF-8 JSON from a file or from node, never Arabic inline in a Windows shell. Repair the `????` names (SPLIT-WH, KPROOF-WH1, the affected EMP rows) with `PUT` requests. Never delete. | Re-reading those rows shows Arabic. |

**Gates:**
- `dotnet build -warnaserror` and `dotnet format --verify-no-changes` are clean.
- Catalog is 153 and role counts are unchanged.
- No new pragma.

Commit: `web-support B1.1: assign-role 409, per-item operate scope, ar resx audit`. Add a `## B1.1` entry to PROGRESS.md.

## 2. Merge the API

- Run the full test suite on `web-support-b1`.
- Bring up a fresh database (`ams_modular_fresh`): all migrations, catalog 153; then drop it.
- **Stop and hand over to the owner.** The owner pushes `web-support-b1` and merges PR #2 into `master`, as with PR #1 (kitchen).
- After the merge, tag the result `web-support-v1`.

## 3. M0.1, web (`association_web`, `master`, one commit)

| # | Change | Proof |
|---|---|---|
| **M0.1-1** (R1) | **Change-password sign-in flow.** `AuthService.login()` remembers `userNameOrEmail` **in memory only** (a private field; never storage) when the response has `mustChangePassword`. After a successful change-password: if that name is present, call `login(name, newPassword)` → `TokenStore.set` → `navigateByUrl('/')`. Otherwise call `tokenStore.clear()` and go to `/login`, showing the notice "تم تغيير كلمة المرور — سجّل الدخول مجددًا". Clear the remembered name on success and on sign-out. | Storekeeper with a forced change: lands on `/inventory/receipts`; the network log shows **no 401**; the scope selector is filled on the first render. Reload `/change-password`, then change → `/login` with the notice. |
| **M0.1-2** (R1) | **Remove the `ScopeStore` retry.** Delete `loadWithRetry`. On error, leave the scope `null` (unloaded), set a `scopeError` signal, and show "تعذّر تحميل النطاق — إعادة المحاولة" as a link in the selector that calls `ensure*Loaded()` again. | Stop the API, open `/kitchen`: the retry link appears. Start the API, click it: the selector fills. |
| **M0.1-3** (R1) | **Explain the stamp_mismatch that didn't sign out.** M0 said the interceptor's `stamp_mismatch` branch "did not trigger". Reproduce the old flow once, on a throwaway branch or with the fix reverted, and record what really happened: which request, which `detail`, and whether `/login` was reached. If the interceptor really missed it, fix the interceptor. | A PROGRESS note with the network trace. |
| **M0.1-4** (R2) | **Whole-list caches include inactive rows.** Call every whole-list cache with `includeInactive: true` and keep `isActive` in the normalised shape. Add `activeProducts()`, `activeWarehouses()` and so on as computed filters for pickers. | Deactivate a test product (KPROOF), open the design-system demo or a PROGRESS script: `resolveProducts([id])` returns the name with `isActive: false`. Reactivate it afterwards. |
| **M0.1-5** (R4) | **Chunk batch lookups.** `BatchIdCache.flush()` splits the pending ids into chunks of ≤ 200 and runs them in parallel with `forkJoin`. `idsParams` no longer calls `slice` (it throws in dev when given more than 200). | A unit-level check: 450 ids → 3 requests (200 + 200 + 50), every id resolved. |
| **M0.1-6** (R3) | **View-only warehouses and kitchens.** Update the model: `ScopeItem.canOperate`. Add `ScopeStore.canOperateWarehouse(id)` / `canOperateKitchen(id)`, where "all" is true only when `canOperateAll` is true. The selector adds "(عرض فقط)" to view-only items. | The view-all test role from B1.1-2 sees "(عرض فقط)" on the warehouses it does not keep. |
| **M0.1-7** (R5) | **Drop the HR `dash` item.** Remove `dash` from `NAV_MODULES`; say in the comment that it comes back with an HR dashboard. | HR and Admin: only one active item on `/employees`. |
| **M0.1-8** (R7) | **Quieter error fallback.** `ErrorDisplay.messageFor`: `console.warn` for a missing `ar.json` entry **only** for `Hr.`, `Identity.`, `Auth.`, `Leave.` and `Role.` codes. Module codes use the server `detail` without a warning. | One module 409 is shown in Arabic, with no warning in the console. |
| **M0.1-9** (R10) | **No signal writes inside `computed`.** Check that `ensureLoaded()` makes no synchronous signal write inside a `computed`. If it does, move loading to an explicit `load()` or `effect`. | Dev build, `/kitchen/*` as Cook: no NG0600 in the console. |
| **M0.1-10** | **Prototype v3.1.** Copy `design/association-prototype.html` v3.1 (the HR persona is now `HR.*` only, matching the seed). Re-run the HR persona comparison. | A screenshot pair for HR. |

**Gates:**
- `ng lint` and a production build are clean.
- 390 px sweep: one placeholder leaf per module has no overflow.
- `/employees`, `/leaves` and `/roles` still work.

Add a `## M0.1` entry to PROGRESS.md. The commit stays unpushed until the API merge in step 2 has landed; then the owner pushes the web.

## 4. How the web is finished in one Claude Code session

After the API merge, the web is finished in **one continuous Claude Code session**: M0.1, then M1 through M8, in order.

**Checkpoint rules** (they keep one long session safe):
1. **One sub-session = one commit.** `M0.1: …`, `M1: …`, …, `M8: …`. Don't push.
2. **Gate before the next sub-session:**
   - `ng lint` and `ng build --configuration production` are clean;
   - the sub-session's exit proofs (§5.2) are done live;
   - the PROGRESS.md entry is written.
   If a gate fails, fix it before moving on. Never carry a red gate forward.
3. **PROGRESS.md is the memory.**
   - Each `## Mx` entry has: what was built; a route coverage table (called / not called and why); the live proofs; the prototype screenshot pairs; open items.
   - When the context gets long, `/compact` after a commit, then re-read `docs/COMPLETION-PLAN.md` §4–§6 and the last PROGRESS entry before continuing.
   - If the session dies, a new session resumes from the last `## Mx` entry.
4. **Stop and report (don't work around it)** when:
   - the API disagrees with its source or with this plan;
   - an endpoint the UI needs doesn't exist;
   - a proof fails because of the API.
   Record it under "Blocked", skip only the affected screen, and continue with the rest of the sub-session.
5. **Once per sub-session:**
   - a responsive sweep at 1440, 1100, 768 and 390 px of every page built (`scrollWidth ≤ clientWidth`);
   - an HR regression check of `/employees`, `/leaves` and `/roles`.

## 5. Remaining web modules: M1 → M8

### 5.1 Rules for every page (from plan v2 §3 and this review)

1. **Build each page from its prototype v3.1 view.** Use the same sections, columns, drawer tabs, button placement and Arabic copy. Don't render the endpoint or permission chips. Show the server's Arabic `detail` instead of the prototype's toast codes.
2. **Read every endpoint, DTO and permission string from the API source** (`*Contracts.cs`, `*Permissions.cs`, `Infrastructure/Endpoints/*.cs`). Never guess. Check the live response casing once per client.
3. **Clients** go in `data/<module>/`, one file per endpoint group, written only in the session that builds the screen. **Names** come from `ReferenceStore` only. Call `invalidate*()` after any master-data write.
4. **Guard every action twice.**
   - Every route: `canMatch: permissionGuard(...)`.
   - Every action button: `*amsHasPermission`.
   - Plus `ScopeStore.canOperate*` wherever the endpoint is warehouse- or kitchen-scoped.
5. **Scope comes from the header selectors**, sent as `warehouseId` / `kitchenId`. When "all" is selected and the endpoint needs a single scope, ask the user to pick one; never send an empty id.
6. **Quantities:** the input step follows `AllowsFractions`; meals are whole servings.
7. **Dates:** `DateOnly` goes out as `yyyy-MM-dd`. Instants are shown in Cairo time (`core/date`). Expiry uses `ams-expiry` with `[today]="todayCairo()"`.
8. **Drawers open from `?open=<id>`**, so reload and deep links work.
9. **Badges:** each session fills in its own `NavBadgeService.count(key)` from list endpoints. Refresh them on navigation and after writes; never poll.
   - If an endpoint has no cheap count, derive the count from the list the page already loads.
   - Don't add API endpoints.
10. **Scope changes are cached in the token.** On the keeper and staff screens, show the 15-minute staleness notice: "قد يستغرق ظهور التعيين حتى 15 دقيقة (عند تجديد الجلسة)".
11. **Test data:** UTF-8 from a file or node, with the `KPROOF-` prefix. Never delete anything (BR-007). The Storekeeper, Cook, KitchenManager, InventoryManager and HR logins from M0 are the test roles.

### 5.2 Sessions, scope and exit proofs

| # | Scope | Pages (§5.3–5.5) | Badges | Exit proofs (live, recorded in PROGRESS) |
|---|---|---|---|---|
| **M1** | Inventory master data | `products` (+ minimum stock per warehouse), `catsunits`, `warehouses` (+ keepers with names, `keeper-candidates` picker), `contribution-kinds`, `settings` (7 keys, typed editors: bool / enum / warehouse / number) | — | • create and edit a product<br>• set a minimum-stock level<br>• assign, then remove, a keeper (names shown) and check the staleness notice<br>• change `RequireDistributionProof`<br>• a deactivated product still resolves by name |
| **M2** | Suppliers + Beneficiaries | `suppliers/list` (drawer info tab + catalogue tab with unlink), `suppliers/catalogue` (by product, link, set preferred), `beneficiaries/list` (search, include inactive; drawer: info / needs / distributions), `beneficiaries/needs` (pause / resume / complete / cancel with a reason), `beneficiaries/lookups` (social statuses, case types) | — | • link a product and set it preferred<br>• register a beneficiary<br>• pause, resume, then cancel a need with a reason |
| **M3** | Receipts + distributions | `receipts` (header, lines editor needing batch number and expiry per product, confirm, cancel with reason), `distributions` (lines with `NeedId` and an optional batch override, proof upload/remove, entitlement override reason, cancel reason, history per beneficiary) | `dRcv`, `dDst` | • confirming a receipt creates batches (seen in M5)<br>• confirming a distribution is blocked without proof and succeeds after upload<br>• going over the entitlement needs a reason |
| **M4** | Transfers, adjustments, returns | `transfers` (dispatch; receive with a quantity per line and a discrepancy reason), `adjustments` (counted vs system quantity, threshold message), `returns` (both directions) | `dTrf`, `dAdj` | • a transfer received short needs a reason<br>• an adjustment over the threshold can't be confirmed by its creator (shown with the server's Arabic message) |
| **M5** | Stock + kitchen-facing inventory + dashboard | `stock`, `batches`, `transactions` (server paged); `kitchen-requests` (create an issue from a request, reject with a reason); `kitchen-issues` (FEFO lines, override, confirm, cancel); `kitchen-returns` (receive); `inventory/dashboard` | `openReq`, `pendKrr` | • **issue from a request → confirm → the delivery appears in Kitchen** (checked in M6)<br>• the dashboard matches psql |
| **M6** | Kitchen setup + materials | `kitchens` (+ staff with names, `staff-candidates` picker), `meals` (recipe per yield), `requests` (lines from kitchen lookups; Draft/Submitted cancel; close; rejected reason shown), `deliveries` (receive with a shortfall reason), `stock` (`IsExpired` pill), `write-offs` (confirm / cancel), `returns` | `pendDel` | • **receive M5's delivery short, with a reason**<br>• cancel a write-off<br>• a return confirmed here appears in Inventory as a return receipt<br>• the Cook sees only their own kitchen and can resolve product names (B1 lookups) |
| **M7** | Kitchen production + meals | `production` (planned vs actual, produce, cost panel, link to its meal batch), `meal-batches` (on hand with `ams-use-by`, toggle to include expired/used, paged; `mb` drawer with a whole-servings waste form), `distributions` (Bulk with a recipient note, or Beneficiaries with the picker; FEFO allocation table after confirm), `waste` (a null employee shows as "آلي (النظام)"), `plans` (3-tab drawer: plan / requirements / outputs; generate shortage request, generate orders, approve / close) | `expMeals`, `draftKmd` | • **replay KFIX-1 §1 from the UI:** 3 lines × 5 servings of one meal across two batches → 4 allocations, A = 0 / B = 31<br>• plan → shortage request, then a second click is refused with the server's Arabic message<br>• adding an inactive meal to a plan → 409 shown |
| **M8** | Reports, dashboards, close-out | `inventory/reports/:key` (13 reports), `kitchen/reports/:key` (9 reports): filters, server paging, CSV export gated by `…Export`; `kitchen/dashboard` (6 metrics, meals on hand with the use-by countdown, expired raw materials per product); `leave` badge; README "Modules" section and run steps | `leave` | • a CSV opens correctly in Excel with Arabic<br>• a walkthrough per role (Storekeeper, InventoryManager, KitchenManager, Cook, HR, Admin) recorded against the prototype persona matrix<br>• a route coverage summary for all modules: every endpoint either wired or given a written reason<br>• a final responsive sweep of every route |

**The web is done when:**
- all 8 gates are green;
- every endpoint has a UI or a written reason (the API has Inventory 95, Suppliers 9, Beneficiaries 19, Kitchen 80, plus B1);
- every prototype view has a matching page, with its screenshot pair;
- PROGRESS.md has the M8 summary.

### 5.3–5.7 Prototype → implementation map (from WEB-MODULES-PLAN v2 §7)

#### 5.3 Inventory module (`/inventory`)

| Prototype view → route | Endpoints | Page permission | Drawer / key components | Session |
|---|---|---|---|---|
| `invdash` → `dashboard` | `GET /api/inventory/dashboard` | `Inventory.Dashboard.View` | metric ×6, draft-documents card | M5 |
| `rcv` → `receipts` | `/api/inventory/receipts` + `items`, `confirm`, `cancel` | `Inventory.Receipts.View` | `rcv` drawer: status-flow, lines-editor (batch number and expiry required per product), reason-dialog | M3 |
| `dsts` → `distributions` | `/api/inventory/distributions` + `items`, `proof`, `confirm`, `cancel`, `by-beneficiary` | `Inventory.Distributions.View` | `dst` drawer: remaining entitlement per line, file-drop (proof), override reason, reason-dialog | M3 |
| `trfs` → `transfers` | `/api/inventory/transfers` + `dispatch`, `receive`, `cancel` | `Inventory.Transfers.View` | `trf` drawer: received quantity per line, discrepancy reason | M4 |
| `adjs` → `adjustments` | `/api/inventory/adjustments` + `items`, `confirm` | `Inventory.Adjustments.View` | `adj` drawer: counted vs system quantity, threshold note | M4 |
| `rets` → `returns` | `/api/inventory/returns` | `Inventory.Returns.View` | `ret` drawer | M4 |
| `kreqs` → `kitchen-requests` | `GET /api/inventory/kitchen-requests`; `PUT /api/material-requests/{id}/reject` | `Inventory.KitchenIssues.View` | `oreq` drawer: create an issue from the request, reject with a reason (`Kitchen.MaterialRequests.Reject`) | M5 |
| `kissues` → `kitchen-issues` | `/api/inventory/kitchen-issues` + `items`, `confirm`, `cancel` | `Inventory.KitchenIssues.View` | `kis` drawer: FEFO lines, override pill | M5 |
| `krr` → `kitchen-returns` | `/api/inventory/kitchen-return-receipts` + `receive` | `Inventory.KitchenReturns.View` | `krr` drawer: received quantity, reason | M5 |
| `stock` / `batches` / `tx` | `/api/inventory/stock`, `/batches`, `/transactions` | `Stock.View` / `Batches.View` / `Transactions.View` | paged-table | M5 |
| `reports` → `reports/:key` | `/api/inventory/reports/{13 keys}` | `Inventory.Reports.View` (+ `Export`) | report list + paged-table + CSV | M8 |
| `products` | `/api/inventory/products` + `minimum-stock-levels` | `Inventory.Products.View` | `prod` drawer: minimum stock per warehouse | M1 |
| `catsunits` | `/categories`, `/units-of-measure` | `Inventory.Categories.View` | two half cards | M1 |
| `whs` → `warehouses` | `/warehouses` + `keepers`, `keeper-candidates` (B1) | `Inventory.Warehouses.View` | `wh` drawer: keepers with names, entity-picker | M1 |
| `cks` / `invset` | `/contribution-kinds`, `/settings` | `Settings.View` | typed setting editors (bool / enum / warehouse / number) | M1 |

#### 5.4 Suppliers (`/suppliers`) and Beneficiaries (`/beneficiaries`)

| Prototype view → route | Endpoints | Page permission | Drawer / components | Session |
|---|---|---|---|---|
| `sups` → `list` | `/api/suppliers`, `/{id}/products`, `/active` | `Inventory.Suppliers.View` | `sup` drawer: info tab from the list row, catalogue tab with unlink | M2 |
| `catalog` → `catalogue` | `/api/supplier-products/by-product/{id}`, `POST`, `DELETE`, `/{id}/preferred` | `Inventory.SupplierProducts.View` | a card per product, set-preferred | M2 |
| `bens` → `list` | `/api/beneficiaries?includeInactive&searchText` | `Inventory.Beneficiaries.View` | `ben` drawer: info / needs / distributions | M2 |
| `needs` | `/api/needs` + `pause`, `resume`, `complete`, `cancel` | `Inventory.Needs.View` | meter for issued in period; `need` drawer: cancel reason | M2 |
| `blookups` → `lookups` | `/api/social-statuses`, `/api/case-types` | `Settings.View` | two half cards | M2 |

#### 5.5 Kitchen module (`/kitchen`)

| Prototype view → route | Endpoints | Page permission | Drawer / components | Session |
|---|---|---|---|---|
| `kdash` → `dashboard` | `GET /api/kitchen-dashboard?kitchenId` | `Kitchen.Dashboard.View` | metric ×6, meals-on-hand list with **use-by countdown**, expired raw materials per product | M8 |
| `kmr` → `requests` | `/api/material-requests` + `lines`, `submit`, `cancel` (Draft or Submitted), `close` | `Kitchen.MaterialRequests.View` | `kmr` drawer: status-flow, lines-editor (products from kitchen lookups, B1), SourcePlanId link, rejected reason | M6 |
| `kdl` → `deliveries` | `/api/kitchen-deliveries` + `receive` | `Kitchen.Deliveries.View` | `kdl` drawer: received quantity, shortfall reason | M6 |
| `kstock` → `stock` | `GET /api/kitchen/stock?kitchenId` | `Kitchen.Stock.View` | table with an `IsExpired` pill (no value column) | M6 |
| `kmw` → `write-offs` | `/api/material-write-offs` + `lines`, `confirm`, `cancel` | `Kitchen.MaterialWriteOffs.View` | `kmw` drawer: Confirm needs `…Confirm`, Cancel needs `…Create` | M6 |
| `krt` → `returns` | `/api/material-returns` + `lines`, `confirm`, `cancel` | `Kitchen.MaterialReturns.View` | `krt` drawer | M6 |
| `meals` | `/api/meals` + `ingredients`, `/active` | `Kitchen.Meals.View` | `meal` drawer: recipe per yield | M6 |
| `kitchens` | `/api/kitchens` + `staff`, `staff-candidates` (B1) | `Kitchen.Kitchens.View` | `kit` drawer: staff with names, entity-picker (`AssignStaff`) | M6 |
| `kplan` → `plans` | `/api/production-plans` + `lines`, `approve`, `close`, `requirements`, `generate-request`, `generate-orders` | `Kitchen.Plans.View` | `kpl` drawer with 3 tabs:<br>• **the plan:** flow, lines (inactive meal → 409), approve/close;<br>• **requirements:** required / available / shortfall, and a *live-request* note in place of the button when one exists;<br>• **outputs:** generated requests and orders, generate orders | M7 |
| `kpo` → `production` | `/api/production-orders` + `lines/{id}`, `produce`, `cancel` | `Kitchen.Production.View` | `kpo` drawer: planned vs actual, cost panel, **link to its meal batch** (`mealBatchId`) | M7 |
| `kmb` → `meal-batches` | `GET /api/meal-batches?kitchenId&mealId&onlyAvailable`, `/{id}` | `Kitchen.Stock.View` | table with use-by countdown and an "include expired/used" toggle; `mb` drawer: remaining / distributed / wasted, **waste form** (whole servings) | M7 |
| `kmd` → `distributions` | `/api/meal-distributions` + `lines`, `confirm`, `cancel` | `Kitchen.MealDistributions.View` | `kmd` drawer: Bulk (recipient note) or Beneficiaries (beneficiary picker via kitchen lookups), FEFO allocation table after confirm, Cancel hidden without `…Cancel`, the F11 note | M7 |
| `kmx` → `waste` | `GET /api/meal-waste?kitchenId` | `Kitchen.MealWaste.View` | table; a null `EmployeeId` shows as "آلي (النظام)" | M7 |
| `krep` → `reports/:key` | `/api/kitchen-reports/{9 keys}` | `Kitchen.Reports.View` (+ `Export`) | report list + paged-table + CSV | M8 |

#### 5.6 Prototype pattern → Angular component

| Prototype helper | Component / util |
|---|---|
| `tbl()` + `row(…,'kind:id')` | `ams-table` / `ams-paged-table` with `(rowClicked)` → `?open=<id>` |
| `dRender()` drawer + `D.tabs` | `ams-drawer` with tabs, one drawer component per kind |
| `flow()` + `stP()` | `ams-status-flow` + `docStatusPill` |
| `mini()` lines + `formrow` add-row | `ams-lines-editor` |
| `reasonBox()` | `ams-reason-dialog` |
| `btnP(perm,…)` / `newBtn(…,perm)` | `*amsHasPermission="perm"` on each button |
| `useBy()` countdown | `ams-use-by` (a small `ui` pipe/component; ≤ 2 h → warning, past → danger) |
| `expCell()` | `ams-expiry` (warning within `ExpiryWarningDays`, read once from settings) |
| `api()` / `.perm` chips | not rendered |
| Toast codes | `ErrorDisplayService` → the server's `detail` |

#### 5.7 Visual fidelity rules

- **Reuse the prototype's CSS tokens.** They match `_tokens.scss`; add only the new classes: `.flow`, `.metrics.six`, `.repgrid` / `.replist`, `.formrow`, `.countdown`, `.note.warn`.
- **Keep the prototype's Arabic copy word for word** for labels, hints and empty states.
- **Test against the prototype:** at 1440 and 390 px, compare each built page side by side with the prototype view (screenshots in PROGRESS.md). Any difference is either fixed or written down with a reason.

## 6. Known risks during M1–M8

- **Token staleness:** covered by rule 10 in §5.1.
- **Shared dev database:** it is full of KPROOF data and old `????` rows (repaired in B1.1). Filter by `KPROOF` only when you need clean screenshots.
- **Report and dashboard numbers:** check each one against psql. Don't trust them by eye.
- **Long session:** see the checkpoint rules in §4. The PROGRESS entry and the commit come **before** `/compact`, never after.
