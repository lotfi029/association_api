# Review: M9 implementation (M9.1 → M9.4, web `master` @ `bfff09b`, unpushed)

**How it was checked:**
- Rebuilt the 112 changed or new files from the repo's git pack and loose objects, and diffed them against the M8 state (≈1,800 changed lines).
- Read PROGRESS `## M9.1` … `## M9.4` and the API PROGRESS `## B1.1` / `## B1.2`.

## Verdict

⚠️ **M9.1, M9.2 and M9.4 are done and well proved. M9.3 is about half done.** The final chat message ("the full M9 fix plan is now committed") and the PROGRESS line "Complete: M0.1–M9.4 … every M9.1–M9.4 fix-plan row proven live" **overstate** it. The same PROGRESS entry lists 9 rows as not done.

Two things are also recorded wrongly:
- **F25 (FEFO table):** said to be exercised, with "the server returned no allocation detail". In fact the client **never calls** `/api/meal-distributions/{id}/allocations`; the API returns 4 rows for the KFIX-1 replay (API PROGRESS B1.2-6). The message the Cook saw is M7's static "not available" text.
- **Badges:** the new pull-based service keeps counts across sign-out, so the next user sees the previous user's counts.

The user-visible Must items from the first review (R1–R15) are fixed and proved as the right roles. That was the main goal, and it's met.

---

## 1. Verified done (code read + PROGRESS proofs)

| Row | Evidence |
|---|---|
| **F1** kitchen product picker + names | Entity picker over `/api/kitchen/lookups/products`. A new `useResolvedNames(ids, kind)` helper is wired into the kitchen lists and drawers, including the stock pickers of return and write-off, a bug caught live. Cook KMR_000017 has names, not GUIDs. |
| **F2** scope | `canOperate`: `item ? item.canOperate : canOperateAll` ✅ (R3 fixed). 35 list call sites send the header selection. Create forms use operable scope items (e.g. `receipts-list.ts:94`). 27 feature files gate write buttons with `canOperate*`. |
| **F3** session reset | `ScopeStore.reset()` + `ReferenceStore.invalidateAll()` on shell sign-out, on login and on change-password re-login. |
| **F4** date of birth | Create and edit forms send `dateOfBirth`/`notes`. BEN_0023 proof. |
| **F5** role-safe lookups | Contribution kinds, social statuses, case types via B1.2. `requiresProof` badge. Bool settings "نعم/لا". |
| **F6–F9** | Transfer cancel un-nested. Issue from a request locks the kitchen, shows "مرتبط بالطلب" and clears `fromRequestId`. Permission-gated secondary loads. Failed re-login goes to `/login`. |
| **F10–F13** | Error branches on reports and dashboards. Export loops 5,000-row pages with progress and a formula-injection escape. Badge sources via `NAV_BADGE_SOURCES` (Inventory/Kitchen/leave). Transfers report filters. |
| **F16, F17** | `todayCairo()` in all 8 files. Invalidation after writes. Scope invalidated after keeper/staff changes. `WholeListCache` no longer caches a failure. |
| **F26** | Six-role walkthrough with the C3 data chain KMR_000017 → KIS_000012 → KDL_000009 → KRT_000003 → KRR_000003, typed-URL forbidden checks, the threshold second-confirmer and the export. |
| **F27** | API-down retry proved live. `reference-store.spec.ts` (vitest): 450 ids → 200/200/50 ✅. |
| **F28** | `*amsHasPermission` and `by-product` claims corrected. Release order written. |
| **C1** | API PROGRESS has the fresh-database bring-up (the API has no test suite), a 403 on the old route plus 200 on the new ones, and 4 allocation rows. |

## 2. Findings

| # | Severity | Problem | Fix |
|---|---|---|---|
| **V1** | **Must** | **F25 is not done, and PROGRESS explains it wrongly.** The web has no call to `/allocations` (grep of `data/kitchen` and `features/kitchen` returns nothing). The API works (4 rows in the B1.2-6 proof). The "graceful fallback" is M7's static text. | Add `allocations(id)` to `MealDistributionsApiService`. After confirm, the kitchen distribution drawer shows a table of line → meal → batch (the batch's produced date/use-by resolved from `/api/meal-batches/{id}`, since `batchNumber` is null) → quantity. Prove it on KMD_000015 as the Cook. Correct the M9.4 text. |
| **V2** | **Must** | **Badge counts leak across users.** `NavBadgeService.counts` and `lastRefreshedAt` are never cleared. After Admin → sign out → Storekeeper, Admin's counts show for up to 30 s, and keys the new user can't see keep their old values, because `count()` doesn't check permission. `invalidate(key)` also has **zero callers**, so "refresh after writes" (F12) isn't wired. | Add `NavBadgeService.reset()` (clears both) and call it with the other stores on sign-out and login. `count(key)` returns null when the source's permission isn't held. Call `invalidate(key)` after the matching writes: receipt/distribution/transfer/adjustment create, confirm and cancel; kitchen-issue confirm (`openReq`, and `pendDel` for the kitchen side); return receive (`pendKrr`); delivery receive (`pendDel`); meal distribution confirm/cancel (`draftKmd`). |
| **V3** | **Must** (for "done") | **M9.3 rows not done:** F15 (select placeholders), F18 (kitchen-request paging, batch-number resolver, stock `rowId`, batch pickers over 200), F19 (issue override options from stock), F20 rest (lazy/cancellable outputs, inactive-meal flag, plan-date edit), F21 (waste on expired batches, ingredient quantity edit, drawer "not found"), F22 catalogue (product picker, by-product view, link), F23 (spinner). **F14** is on 1 of about 16 quantity fields. | Finish them in **M9.5**; see `M9.5-PLAN.md`. |
| **V4** | Should | **The headline status contradicts its own list.** "Complete: … every M9.1–M9.4 fix-plan row proven live" sits above a list of 9 open rows. | Retitle to "M9.1/M9.2/M9.4 complete; M9.3 partial — see open list". After M9.5, update it once. |
| **V5** | Should | **Header edit forms are still unscoped.** The receipt drawer (`receipt-drawer.ts:90`) and distribution drawer (`distribution-drawer.ts:78`) offer `referenceStore.activeWarehouses()`, so a Storekeeper can move a Draft to a warehouse they can't operate and get 403. | Use operable scope items, as the create forms do. |
| **V6** | Should | **F7 lookup is fragile.** The source request is found by fetching `kitchen-requests?pageSize=200` and searching client-side. A request past 200 isn't locked, and the form is usable before the lock arrives. | Carry `kitchenId` and `number` in the navigation (`queryParams`) from the requests page, and read them synchronously. Keep the fetch only as a fallback, and disable Save until it resolves. |
| **V7** | Should | **Data corruption is still open and blocks clean screenshots.** Web PROGRESS: the Storekeeper **role name** shows `??????` on `/roles`. API B1.1-5 repaired warehouses, kitchens and 8 EMP rows, but **disclosed 35 more corrupted rows** (Suppliers 4, Beneficiaries 7, Products 6, Categories 3, Units 3, ContributionKinds 1, SocialStatuses 2, CaseTypes 2, Meals 7) plus the role name. The web session's classifier blocked the bulk script; the API session's UTF-8 PUT method worked. | Do it in the **API repo** (B1.3 data task): same method (UTF-8 files → PUT; role via the roles API), never delete, then re-read with psql. |
| **V8** | Should | **Proof upload not proved end to end.** The browser pane has no upload action. | Prove it with a Playwright script run locally (`setInputFiles` with a small KPROOF PDF, not committed) as the Storekeeper: upload → confirm → 204 → status Confirmed. Or record it as an owner manual check with steps. |
| **V9** | Nit | **`expMeals` counts the wrong thing.** It uses `dashboard.mealsExpiringSoon` under `Dashboard.View`, but the nav item is ready meals (`Stock.View`), and the plan meant batches past use-by with a remaining quantity. | Confirm the dashboard field's meaning. If it is "expiring soon", either rename the badge tooltip or count expired-with-remaining from `/api/meal-batches` under `Stock.View`. |
| **V10** | Nit | **Badge sources fetch whole lists to count them** (every 30 s at most, per navigation). | Fine at this scale. Note it in PROGRESS as a known cost; switch to `pageSize=1`/`totalCount` if those lists ever become paged. |

## 3. API state (for the release)

- `web-support-b1` = B1 + B1.1 (`a1dd873`) + B1.2 (`5c6d220`), unpushed.
- The B1.1/B1.2 review corrections are recorded:
  - the fresh-database bring-up (the API has no test suite, per CLAUDE.md "No tests");
  - the old routes unchanged (403) and the new ones returning 200;
  - the 4 allocation rows.
- The data repair is **partial** (V7).
