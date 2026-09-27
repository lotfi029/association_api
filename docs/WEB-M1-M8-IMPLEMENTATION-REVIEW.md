# Review: web implementation M0.1 → M8 (`association_web` master, `M0.1` … `M8`, unpushed)

**How it was checked:**
- Read the source of all 203 new or changed `.ts`/`.html` files. The deep drawer/list files were recovered from `.git` objects via the index.
- Compared it with the API at `web-support-b1` @ `13cbf1a`: endpoints, request/response records, `RequirePermission`, handler status guards and role seeders.
- Checked it against `COMPLETION-PLAN.md` §3/§5 and `WEB-FINISH-PLAN-REVIEW.md` W1–W9.
- Read PROGRESS.md M0.1–M8.
- Four parallel read-only reviewers (Inventory docs, Kitchen, M5/M8, M0.1/M2/cross-cutting) did the work. I re-checked the key "Must" items against the source myself.

## Verdict

⚠️ **Accept as "feature-complete for Admin", not "done".**

The wire contracts are excellent:
- Every route, verb, body and DTO matches the API.
- Every route has `canMatch`.
- Every write button sits inside a permission check matching `RequirePermission`.
- Lifecycle buttons match the handler guards.

But **every live proof ran as Admin**, and the problems cluster exactly where Admin can't see them:
- **Non-Admin roles:** secondary data loads return 403, pickers are empty, and names show as raw GUIDs. The **Cook and KitchenManager can't pick a product**, so they can't create a material request.
- **Scope:** the header warehouse/kitchen selector filters nothing, and `canOperate*` has **zero callers**.
- **Sign-out:** the stores are not reset, so the next user in the same tab inherits the previous user's scope and caches.
- **Data-loss bug:** editing a beneficiary erases the date of birth.

The plan's M8 exit proof ("a walkthrough per role") was not done. PROGRESS says so in its Blocked list, but the headline still says "complete".

**Totals:** 15 Must, about 40 Should/Nit. A fix session (**M9**) and a small API session (**B1.2**) are needed; see `WEB-FIX-PLAN.md`.

---

## 1. Verified correct

- **Contracts:** all `data/*` clients match the endpoints: verbs, routes, camelCase bodies, `DateOnly` strings, enums as strings (the API contracts use `string` plus `EnumInput.TryParseDefined`). Multipart proof upload, `{itemIds}`, receive bodies and `{isActive}` toggles are also right.
- **Guards:** 37/37 module routes have `canMatch: permissionGuard(...)`. Every write `(click)` sits inside a `permissions.has(...)` block, and the permission strings are the API constants. Examples: write-off confirm `.Confirm` / cancel `.Create`, meal distribution cancel `.Cancel`, plan generate `Plans.Approve`, KitchenIssue cancel Draft-only.
- **Lifecycle:** confirm and line edits are Draft-only. Cancel is Confirmed-only for receipts, distributions and returns, and Draft/Dispatched for transfers. Receive is Dispatched-only.
- **KFIX-1:** generate-request 409 has a client pre-check plus server message. The produce → meal batch link works. The distribution meal picker is built from available batches, so an inactive meal that still has stock stays distributable. Waste is whole servings. The FEFO allocation table is correctly not built, because no read endpoint exists.
- **M0.1:**
  - username for silent re-login kept in memory only;
  - scope retry removed and `scopeError` added;
  - `includeInactive: true` caches plus `active*` filters;
  - batch lookups chunked at ≤ 200 with `forkJoin`, and `idsParams` throws instead of slicing;
  - W1 expression is exact;
  - `dash` removed;
  - ErrorDisplay warning prefixes are exact;
  - no signal writes in `computed`.
- **W items:** W2 (no module keys in `ar.json`), W6 (`drawerParam` in `core/router`, 22 users, HR untouched), CLAUDE.md rules.
- **Reports:** all 13 + 9 report keys are present, and the filters, paging and row shapes match. Export is gated by the exact `…Reports.Export` strings. The CSV has a real UTF-8 BOM.
- **Bugs caught live along the way** (good work): M1 drawer staleness and NG0600, the Draft-cancel buttons in M3, the transfer same-warehouse race in M4, three formatting bugs in M5, the meal-picker scope in M7, and the missing badges in M8.

## 2. Must

| # | Area | Problem (verified) | Evidence |
|---|---|---|---|
| **R1** | Kitchen, all screens | **Kitchen-only users (Cook, KitchenManager) get empty product pickers and GUIDs for names.** `ReferenceStore.products()` for users without `Inventory.Products.View` is an id cache that nothing ever fills: `features/**` has **no** `resolveProducts`/`resolveWarehouses` calls. So the request add-line and meal-ingredient selects are empty (**a Cook can't create a material request**), and product/warehouse columns show GUIDs. | Cook/KitchenManager seeds hold no Inventory permissions. `GET /api/kitchen/lookups/products?search&ids` (B1) exists for exactly this and is unused for search. |
| **R2** | Scope, all modules | **The header selector filters nothing.** No list sends `warehouseId`/`kitchenId`, even though every list endpoint accepts it. Create forms offer `referenceStore.activeWarehouses()/activeKitchens()`, which is the **unscoped** list, so a Storekeeper can pick a warehouse they don't keep and gets 403 / `NotFound` on submit. `canOperateWarehouse/Kitchen` has **0 callers**, which breaks plan rule 4 and the W1 correction. | `WarehouseScopeGuard.EnsureWarehouseWritableAsync` / `KitchenScopeGuard` sit in every write handler. |
| **R3** | `scope.store.ts:116` | `canOperate(id)` for an id **not in the list** evaluates to `canOperateAll \|\| !hasAll`, which is `true` for a Storekeeper or Cook, so it would allow any foreign warehouse once wired. | It should return `canOperateAll` when the item is missing. |
| **R4** | Sign-out | `revoke()`/`discardSession()` clear only the tokens. `ScopeStore` (scope + selection) and `ReferenceStore` (caches whose **source was chosen by the previous user's permissions**) survive, so the next login in the same tab sees the wrong scope and wrong or empty caches. | `shell.ts:251`, `auth.service.ts:55`. |
| **R5** | Beneficiary edit | **Data loss:** the `PUT /api/beneficiaries/{id}` body has no `dateOfBirth`. When the national ID is unchanged, `Beneficiary.Update` sets `DateOfBirth = dateOfBirth`, i.e. **null**. Every info edit wipes the date of birth. Create also omits `dateOfBirth` and `notes`. | `Beneficiary.cs:90-113`. |
| **R6** | Receipts (Storekeeper, InventoryManager) | Contribution kinds come from `/api/inventory/contribution-kinds`, which requires **`Settings.View`**. Neither role has it, so the dropdown is empty and **these roles can't create a receipt**. | `ContributionKindEndpoints.cs:28`; `InventoryRoleSeeder`. The API needs a lookup (B1.2-1). |
| **R7** | Beneficiary register (InventoryManager) | `/api/social-statuses` and `/api/case-types` require `Settings.View`, so the lookups are empty and create fails with "required". Storekeeper sees "—". | API lookup needed (B1.2-2). |
| **R8** | Distribution proof flag + settings page | The server stores bools as `"True"`/`"False"` (`flag.ToString(InvariantCulture)`, `UpdateInventorySetting.cs:55`). The client compares with `=== 'true'` and offers `'true'/'false'` options, so the **proof-required warning never shows after any save** and the settings select shows the wrong value. The settings read also 403s for non-Settings roles. | Fix the casing now; expose `requiresProof` to Distributions users (B1.2-3). |
| **R9** | Transfer drawer | The Draft Cancel button is nested inside `Transfers.Dispatch`, but the API requires only `Transfers.Cancel` (Draft or Dispatched). | `CancelTransfer.cs:42`; `transfer-drawer.html:111`. |
| **R10** | Issue from kitchen request | ① The kitchen defaults to the header scope or the first kitchen, not the **request's** kitchen, so the server returns `RequestKitchenMismatch`. ② `fromRequestId` stays in the URL (`merge`), so every later "صرف جديد" links to the same request. | `CreateKitchenIssue.cs`; `kitchen-issues-list.ts:96-129`. |
| **R11** | Reports and dashboards | No error state. `result.value()` is read while the resource is in error, which throws in Angular ≥ 20 and breaks the template; 400/404 would otherwise show "no data". The kitchen dashboard's meals-on-hand calls `/api/meal-batches` (`Stock.View`) behind a `Dashboard.View` route. | `reports-page.ts:178`; `kitchen-dashboard-page.ts:52`. |
| **R12** | CSV export | One request with `pageSize: 5000`: rows past 5,000 are **silently dropped**. No formula-injection escaping. Numbers are exported as formatted strings. | The `ReportEndpoints` summary caps export pages at 5000. |
| **R13** | Staff and keeper tabs, units card, supplier counts | Secondary loads call endpoints the page permission doesn't cover, giving 403s rendered as "empty": the warehouse keepers column/tab (`AssignKeeper`), the kitchen staff tab (`AssignStaff`), the units card (`Units.View`), per-supplier product counts (`SupplierProducts.View`), `/needs` (also calls `/beneficiaries`) and the catalogue (also calls `/suppliers`). | `KitchenEndpoints.cs:78`, `WarehouseEndpoints`. |
| **R14** | Change-password | If the silent re-login fails, the user stays on `/change-password` with revoked tokens. | `change-password.ts:60-76`. |
| **R15** | PROGRESS "Project status: complete" | The M8 exit proof (walkthrough per role) is not done. The M0.1-2 (stop API → retry) and M0.1-5 (450 ids → 3 requests) proofs were only code-read. "No 403 for any role" was never observed, because every proof ran as Admin. | PROGRESS:2855-2907. |

## 3. Should (summary; full list in `WEB-FIX-PLAN.md` §3)

- **Input validation:**
  - quantity inputs ignore `AllowsFractions` (`ams-field` has no `step`/`min`);
  - `int` fields (servings, planned servings, meal quantity, yield, shelf life) accept decimals;
  - clearing a number input sends `NaN`/`"null"`.
- **Select race:** `''` values with no placeholder in the adjustment batch, return beneficiary and source-distribution, and production meal selects. The display shows an option but the model is empty. In production this **blocks create when only one meal exists**.
- **Dates:** `todayIso()` uses `toISOString()`, a UTC date, so between local midnight and about 03:00 it defaults to *yesterday* (7 places). Use `todayCairo()`.
- **Cache freshness:**
  - no `invalidateAll()` after product/warehouse create, supplier/beneficiary writes, or meal writes;
  - no `invalidate*Scope()` after keeper/staff changes;
  - `WholeListCache` caches a failure as `[]` forever.
- **Badges:** filled only after visiting the matching page (the plan says refresh on navigation and after writes). The leave badge sums a heavy summary. `expMeals` never shows for a single-kitchen Cook.
- **Paging, truncation, keys:**
  - kitchen-requests fixed at 50 with no paging;
  - stock batch numbers only from the first 200 batches;
  - stock `rowId` has no warehouse (duplicate keys under "all");
  - adjustment and distribution batch lists capped at 200.
- **Needs and catalogue:**
  - N+1 requests (one per beneficiary or supplier) with unbounded `Promise.all`, and the whole table reloads after each action;
  - the catalogue has no by-product view or link, yet the route-coverage table claims `by-product` ✅.
- **Kitchen issue override options:** taken from the ledger batch list (depleted and expired included, no quantities).
- **Plan drawer:** the outputs tab fetches every request and order plus their details, with no cancellation and no `catch`. Inactive-meal lines aren't flagged before "generate orders". No plan-date edit.
- **Waste on expired batches** is blocked in the UI, but the API allows it, so the Expired reason is unusable.
- **Drawer spinner** replaces the drawer content on every reload (`isLoading()` without `hasValue()`).
- **ESLint:** `feature → data` is unrestricted, and the comment says otherwise. Cross-module imports exist and are legitimate; make the rule and comment agree.
- **Guards:** 0 uses of `*amsHasPermission`; 121 `@if (permissions.has())`. They behave the same, but PROGRESS claims the directive. Accept `@if` and fix the claim.

## 4. API gaps found (they need B1.2; the client can't fix them)

1. **Contribution kinds:** read access for receipt users.
2. **Social statuses and case types:** read access for beneficiary users.
3. **`RequireDistributionProof`:** visible to distribution users.
4. **Needs:** a flat paged list (removes the N+1).
5. **`UnlinkSupplierProduct`:** leaves `IsPreferred = true`.
6. *(Optional)* **Meal distributions:** an allocations read endpoint for the FEFO table.
7. **Still pending:** B1.1, including per-item `CanOperate`.
