# Fix plan: B1.2 (API) + M9 (web hardening and per-role proof)

**Input:** `WEB-M1-M8-IMPLEMENTATION-REVIEW.md` (R1–R15 and the Should list).

**Order:**
1. **API:** B1.1 (`COMPLETION-PROMPT.md` Prompt A, still pending), then **B1.2**, in the same API session. The owner merges `web-support-b1`.
2. **Web:** **M9**, one session, 4 phases, one commit per phase.

**Rule for the whole of M9:** a fix only counts once it is proved **as the role it affects**, not as Admin. The universal acceptance check for every role:

> Open every page the role can see and do its normal work. The browser network log shows **zero 403 responses and zero raw GUIDs on screen**.

---

## 1. B1.2: API (`accosiation_api`, branch `web-support-b1`, one commit after B1.1)

No new permissions: the catalog stays at 153 and every role count is unchanged. These are read-only lookups under the permissions the screens already require.

| # | Change | Proof |
|---|---|---|
| **B1.2-1** (R6) | `GET /api/inventory/lookups/contribution-kinds?includeInactive=false` → `[{id, nameAr, isActive}]`, gated `Inventory.Receipts.View`. | Storekeeper → 200. Old `/contribution-kinds` still requires `Settings.View`. |
| **B1.2-2** (R7) | `GET /api/beneficiaries/lookups/social-statuses` and `/case-types` (`?includeInactive=false`) → `[{id, nameAr, isActive}]`, gated `Inventory.Beneficiaries.View`. | InventoryManager and Storekeeper → 200. |
| **B1.2-3** (R8) | `DistributionDetail` gains `bool RequiresProof` (the live `Inventory.RequireDistributionProof` value, parsed case-insensitively). Read it in the detail handler with one query; Inventory owns its settings table, so this is not a cross-module read. | Detail shows `requiresProof: true` right after the setting is saved as "True". |
| **B1.2-4** (Should) | `GET /api/needs?status&beneficiaryId&productId&page&pageSize` → a paged `NeedSummary` with beneficiary number/name and product id, gated `Inventory.Needs.View`. Server paging, `pageSize` ≤ 200. | 1 request instead of N. The filters work. |
| **B1.2-5** | `UnlinkSupplierProduct` also clears `IsPreferred`. | Unlink the preferred link → the product shows no preferred supplier. A re-link isn't preferred until set. |
| **B1.2-6** (optional; owner decides, **default: do it**) | `GET /api/meal-distributions/{id}/allocations` → `[{lineId, mealBatchId, batchNumber?, qty}]`, gated `Kitchen.MealDistributions.View`. Read-only over `MealDistributionAllocation`. | The KFIX-1 §1 replay (A = 0 / B = 31) returns 4 allocation rows. |

**Gates:**
- build `-warnaserror` and `format --verify-no-changes` clean;
- no new AMS0002 pragma unless it's justified in CLAUDE.md;
- catalog 153 and role counts unchanged;
- ar/en resx for any new error code.

Commit `web-support B1.2: role-safe lookups, requiresProof, flat needs list, unlink clears preferred, meal allocations`. Don't push; the owner merges.

---

## 2. M9: web (`association_web`, `master`)

Four phases, one commit each: `M9.1` … `M9.4`. Run lint, the production build and the HR regression check after each phase. Proofs are live, **as the role named in the row**.

### M9.1: role and scope correctness (Must)

| # | Change | Proof (role) |
|---|---|---|
| **F1** (R1) | **Kitchen-only name resolution and pickers.**<br>① Replace every product `<select>` in Kitchen (request lines, meal ingredients) with `ams-entity-picker`. It searches `/api/kitchen/lookups/products?search` for users without `Inventory.Products.View`, and the whole list for users with it (`ReferenceStore` decides).<br>② Every Kitchen list and drawer calls `referenceStore.resolveProducts/resolveWarehouses/resolveBeneficiaries(ids on screen)` from an `effect`.<br>③ Add one helper `useResolvedNames(idsSignal, kind)` in `data/reference` so pages don't repeat this. | **Cook:** create a material request (pick a product by search), submit it, and open deliveries, stock, write-offs and returns with no GUIDs. **KitchenManager:** add a meal ingredient. |
| **F2** (R2, R3) | **Wire scope everywhere.**<br>① Fix `canOperate`: `if (!item) return scope.canOperateAll;` then the W1 expression.<br>② Every list sends `warehouseId` / `kitchenId` from the header selection (null = all). Pages with their own filter (stock, batches, transactions, kitchen stock, meal batches, reports) **start from** the header value and follow its changes.<br>③ Create forms get warehouse/kitchen options from `scopeStore.*Scope().items.filter(canOperate*)`. When there are none, hide "create". A transfer's destination stays unscoped.<br>④ Drawer write buttons also check `canOperate*(doc.warehouseId \| kitchenId)`. For a transfer: Dispatch, Cancel and line edits check the source; Receive checks the destination.<br>⑤ Hide the header selector on pages whose endpoint takes no scope (the inventory dashboard). | **Storekeeper (SPLIT-WH):** lists show only SPLIT-WH docs. Create offers only SPLIT-WH. On an Admin-made doc in another warehouse (reached by deep link), write buttons are hidden. **Cook:** the same for their kitchen. |
| **F3** (R4) | **Reset the stores on session change.** Add `ScopeStore.reset()` (scope, selection and error) and `ReferenceStore.invalidateAll()`, called from `discardSession()` and after every successful `login()`. | In one tab: Admin → sign out → Cook. The Cook sees only their kitchen and names resolve, with no leftover Admin data. Then Cook → Storekeeper. |
| **F4** (R5) | **Beneficiary date of birth.** Update sends `dateOfBirth: d.dateOfBirth`. Add a `dateOfBirth` field (DateOnly) and `notes` to the create and edit forms. | Edit a beneficiary's phone: the date of birth is unchanged (read before and after). |
| **F5** (R6, R7, R8) | **Role-safe lookups** (after B1.2):<br>• contribution kinds come from `/api/inventory/lookups/contribution-kinds`;<br>• social statuses and case types come from `/api/beneficiaries/lookups/*`;<br>• the proof warning uses `detail.requiresProof`.<br>The settings page compares bools case-insensitively and offers `True`/`False`. | **Storekeeper:** creates a receipt. **InventoryManager:** registers a beneficiary. Save proof = True, then **Storekeeper** sees the warning on a Draft distribution. |
| **F6** (R9) | **Transfer Draft Cancel** is gated on `Transfers.Cancel` on its own. | A test role with Cancel but not Dispatch cancels a Draft. Or show it in code if you create no custom role (label it "code-verified"). |
| **F7** (R10) | **Issue from a kitchen request.** Navigate with `fromRequestId`, `kitchenId` and the request number. The issue form opens pre-filled, the kitchen is locked, and it shows "مرتبط بالطلب KMR_…". Clear `fromRequestId` from the URL once it's read. | **Storekeeper:** issue from an open request for a kitchen that isn't first in the list → 201. A second "صرف جديد" isn't linked. |
| **F8** (R13) | **Only load what the permission allows.**<br>• Keepers column and tab only with `AssignKeeper`.<br>• Staff tab only with `AssignStaff`.<br>• Units card only with `Units.View`.<br>• Supplier product counts only with `SupplierProducts.View`.<br>• `/needs` uses the new flat endpoint (B1.2-4), so it no longer calls `/beneficiaries`.<br>• The catalogue route requires both permissions, or it degrades gracefully.<br>• Plan outputs only load what the user may view.<br>• The kitchen dashboard's meals-on-hand only with `Kitchen.Stock.View`. | Each affected role: zero 403s in the network log on those pages. |
| **F9** (R14) | **Failed silent re-login** after change-password: `discardSession()` + sign-out notice + `/login`. | Force the failure (wrong stored name in dev), then land on `/login` with the notice. |

### M9.2: reports, export, dashboards, badges

| # | Change | Proof |
|---|---|---|
| **F10** (R11) | Reports and both dashboards read `.value()` only when `hasValue()`, and add an error branch using `errorDisplay.messageFor()`. | An unknown batch in traceability shows the server's Arabic 404 message; the page stays usable. |
| **F11** (R12) | **Full export.** Loop `page = 0..` with `pageSize: 5000` until `rows ≥ totalCount`, showing a progress line "جارٍ التصدير… x / y". Escape cells that start with `= + - @` by prefixing `'`. Export quantity and value columns as raw numbers. `revokeObjectURL` in a `setTimeout`. | Build a report with more than 5,000 rows, or temporarily set a page size of 20 in dev to show 3 pages merged. The row count equals `totalCount`, and it opens in Excel with Arabic. |
| **F12** | **Badges as described in the plan.**<br>• `core/nav`: an `InjectionToken<NavBadgeSource[]>` with `{key, permission, load(): Observable<number>}`.<br>• Each `data/<module>` registers its sources, using list endpoints with a status filter and `pageSize=1` → `totalCount`.<br>• `NavBadgeService` refreshes the visible keys on `NavigationEnd` (debounced, at most once every 30 s) and on `invalidate(key)` called after writes.<br>• Leave uses `/api/leaves/requests?status=Pending&pageSize=1`.<br>• `expMeals` counts for the selected kitchen, or all of the user's kitchens.<br>• Pages stop setting counts. | **Storekeeper:** fresh login shows `dRcv`/`openReq` without visiting the pages. Confirming an issue updates `pendDel` for the Cook on their next navigation. |
| **F13** | **Transfers report filters:** add the two missing ones (`warehouseId`, `supplierId`). `daysAhead = 0` is sent. | Filter works. |

### M9.3: forms, lists and robustness (Should)

| # | Change |
|---|---|
| **F14** | `ams-field` gains `step`, `min` and `max` inputs.<br>• Quantities: `step = allowsFractions ? 0.001 : 1`, plus a client check with the Arabic message "الكمية يجب أن تكون عددًا صحيحًا" (whole number).<br>• `int` fields (servings, planned servings, meal qty, yield, shelf life) use `Number.isInteger`.<br>• Clearing an input blocks submit (no `NaN` / `"null"` sent). |
| **F15** | Every select bound to `''` gets a placeholder option ("— اختر —"): adjustment batch, return beneficiary/source distribution (plus a "بدون" option for the optional one), production meal, and any others (grep `value=""`). Submit falls back to the only option when there is exactly one. |
| **F16** | Replace every `todayIso()` / `toISOString().slice(0,10)` with `core/date` `todayCairo()` (grep for it). |
| **F17** | **Cache invalidation:**<br>• `referenceStore.invalidateAll()` after every product, warehouse, supplier, beneficiary, meal, kitchen, category and unit write;<br>• `scopeStore.invalidate*Scope()` after keeper/staff changes;<br>• `WholeListCache` leaves `null` on failure, so it retries. |
| **F18** | **Paging and keys:**<br>• kitchen requests are paged;<br>• stock batch numbers come from a batch-id resolver (not the first 200);<br>• stock `rowId` includes `warehouseId`;<br>• the adjustment batch and distribution batch pickers page through results or filter by product/warehouse. |
| **F19** | **Kitchen-issue override options** come from `/api/inventory/stock?warehouseId&productId` (qty > 0), labelled with the batch number, quantity and expiry. |
| **F20** | **Plan drawer:**<br>• outputs load lazily when the tab opens; the effect is cancellable (plan-id token) and has a `catch` with an inline error;<br>• inactive-meal lines are flagged, with a warning before "generate orders";<br>• Draft plan-date edit (`Plans.Update`). |
| **F21** | Allow waste on expired batches, with the reason defaulting to Expired. Ingredient quantity edit (`updateIngredient`). Kitchen drawer: show "not found" instead of loading forever for a bad `?open`. |
| **F22** | **Needs:** use the flat list (B1.2-4), reload one row per action, and offer Complete on Paused needs too. **Catalogue:** a product picker plus `by-product` plus a link action (the plan's M2 scope). Unlink asks for confirmation and emits `saved`. **Supplier and beneficiary drawers:** invalidate caches. |
| **F23** | Drawers show the spinner only on `isLoading() && !hasValue()`. |
| **F24** | **ESLint:** make the `feature → data` rule and its comment agree. Allow the legitimate cross-module pairs explicitly (inventory → beneficiaries, beneficiaries → inventory, kitchen → beneficiaries lookups), or keep the rule unrestricted and fix the comment. Don't leave them contradicting each other. |
| **F25** | **FEFO table** (only if B1.2-6 was done): the meal-distribution drawer shows allocations after confirm. |

### M9.4: the missing exit proofs + honest status

**F26: per-role live walkthrough** (M8's exit proof). Log in through the real `/login` for each role; passwords come from reset + change-password and are never written down. For each role record:
- the visible modules and nav compared with the prototype v3.1 persona;
- the network log: **zero 403s** across every page opened;
- **zero GUIDs** on screen;
- the scripted tasks below, all succeeding;
- one forbidden action attempted by typed URL → `/not-authorized`.

| Role | Tasks |
|---|---|
| **Storekeeper** (`EMP_0016`, SPLIT-WH) | receipt → confirm; distribution with proof; transfer dispatch; issue from a kitchen request; receive a kitchen return; reports not in the nav; `/inventory/reports/current-stock` → not-authorized |
| **InventoryManager** (`EMP_0015`) | register a beneficiary + a need; adjustment over the threshold (second confirmer = Admin); run and export a report |
| **KitchenManager** (`EMP_0018`) | meal + ingredient; request → submit; receive a delivery short with a reason; plan → approve → generate orders; produce |
| **Cook** (`EMP_0017`) | request with a product picked by search; meal distribution (Beneficiaries mode) with the picker; waste; plan approve **not** offered |
| **HR** (`EMP_0020`) | HR only; `/kitchen/requests` → not-authorized |
| **Admin** | spot check: all modules, the scope "all" option, badges filled on a fresh login |

**F27:** run the two proofs left code-only in M0.1. For M0.1-2: stop the API, open `/kitchen`, see the retry link, start the API, click retry, and the selector fills. For M0.1-5: a dev-only harness logging 450 ids → 3 requests. Record both.

**F28:** PROGRESS:
- retitle "Project status" to "complete except: …";
- list the real open items (B1.1 per-item operate, the W7 names repair);
- correct the `*amsHasPermission` claim (the code uses `@if (permissions.has())`);
- correct the `by-product` route-coverage row;
- add the M9 entries.

**Web done when:** M9.1–M9.4 are committed, every row's proof is recorded **as its role**, all 6 roles pass the zero-403 / zero-GUID check, and PROGRESS reflects it.
