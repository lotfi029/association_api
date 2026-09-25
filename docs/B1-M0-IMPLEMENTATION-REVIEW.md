# Review: B0 + B1 (API) and M0 (web) implementation

**Checked against:** `B1-M0-PLAN-REVIEW.md` (11 corrections plus the §4 checklist) and plan v2 §3 and §7.

**Sources read:**
- **API:** `web-support-b1` @ `13cbf1a`, parent `969a6ec`. Reconstructed from `.git`, with the full diff read.
- **Web:** `master` @ `bee3c13` + `51c0b00`. Read the shell, nav config, permissions, the `data/reference/*` files, the auth flow, the routes, the new UI components, ESLint, and PROGRESS §M0 and the M0 follow-up.

## Verdict

- **B1:** ✅ Accept. All 5 corrections are in. One *should* is left: operate scope per item (R3).
- **M0:** ✅ Accept with a fix-up session (M0.1). The architecture and fidelity are right. There are 4 real defects, and one of them (R1) is a real root cause that M0 hid with a retry instead of fixing.

---

## 1. B1 (API): what's verified

| Correction | Result |
|---|---|
| B1-1: ids mode includes inactive; `IEmployeeDirectory.GetAsync` doesn't filter | ✅ Ids mode uses `GetAsync`; search passes `activeOnly: true`. |
| B1-2: beneficiary search active only, ids returns both | ✅ |
| B1-3: LIKE escaping | ✅ `LikePattern.Contains` trims, escapes `\ % _`, and returns null when empty; `ILike(x, p, "\\")` is used on all three searches. |
| B1-4: `mine` returns names and `CanOperateAll` | ✅ `MyWarehouseScope`/`MyKitchenScope(HasAll, CanOperateAll, ScopeItem[])`; HasAll → all active rows. |
| B1-5: branch and tag | ✅ One commit on `web-support-b1`; `modules-v1` points to `969a6ec`. |
| No new AMS0002 pragma; catalog 153; role counts unchanged | ✅ Build and format are clean (re-checked by M0's follow-up). |
| 201 ids → 400; take clamped to [1, 50] | ✅ |

## 2. M0 (web): what's verified

| Item | Result |
|---|---|
| M0-1: ESLint `layout → data/reference` only | ✅ Proved with planted legal and illegal imports; `data → data` only into `reference`. |
| M0-2: only reference clients in `data` | ✅ The 4 module folders hold only a README. |
| M0-3: `nav.config` = prototype `MODS` | ✅ **Checked here programmatically:** 5 modules, 19 sections and 49 items; every id, label, icon, badge and permission is identical. The one documented deviation: HR `dash` → `/employees` (see R4). |
| M0-3: `/` → first visible item; switcher; selectors only inside their own module; `NavBadgeService` seam | ✅ Login and change-password now go to `/`, and the redirect is proved per role. |
| M0-4: 9 components + a 16-status `docStatusPill` on the design-system page | ✅ `ams-use-by` (≤ 2 h warning, expired danger, 30 s tick) and `ams-expiry` (DateOnly diff, `today` passed in); both are correct. |
| M0-5: placeholder leaves; `Accept-Language: ar` | ✅ The header was already sent (G3 interceptor); leaves are labelled with their session. |
| M0-6: six real role logins, nav compared with the persona select | ✅ Done in the follow-up, with no password committed. **But** "matches exactly" was not true for HR (see §4). |
| Permission mirror 153 = live catalog 1:1 | ✅ |
| HR `/employees`, `/leaves`, `/roles` unchanged | ✅ Observed with an authenticated session. |
| Shell overflow at 390 px (`minmax(0,1fr)`) | ✅ A good catch; measured at 4 widths. |

---

## 3. Problems found

| # | Severity | Where | Problem | Fix |
|---|---|---|---|---|
| **R1** | **Must** | `change-password.ts` + `scope.store.ts` | **Root cause of the "stamp_mismatch race":** it isn't a race. `ChangePasswordHandler` bumps the `SecurityStamp` (`ChangePasswordAsync`) **and revokes every refresh token**. The page ignores this: it keeps the old tokens and goes to `/`. So the first API call is **guaranteed** to 401 `stamp_mismatch`, and the refresh then fails because the token was revoked. The 400 ms retry in `ScopeStore` hides this, and the "retry twice" failure is the same bug. | After a successful change, sign in again silently with the **new** password. The login page keeps `userNameOrEmail` in memory only (in `AuthService`). If it's missing (page reloaded), clear the tokens and go to `/login` with the notice "تم تغيير كلمة المرور — سجّل الدخول مجددًا". **Remove the retry** from `ScopeStore`. On error, keep the scope unloaded (so the next navigation retries) instead of caching it as empty. |
| **R2** | **Must** | `reference-store.ts` whole-list caches | Every `WholeListCache` calls `masterData.X()` with the default `includeInactive=false`. It exists to **resolve names of existing rows** (the client-side twin of B1-1), so a deactivated product, warehouse, supplier or beneficiary shows as a raw id on old documents for every user with the full `*.View` permission. | Whole-list caches load with `includeInactive: true` and keep `isActive`. Pickers filter active on the client, or use the search endpoints. |
| **R3** | Should | B1 `ScopeItem` + `ScopeStore` | When `HasAll` is true and `CanOperateAll` is false (view-all without operate-all), the client can't tell which of the listed warehouses or kitchens it may write to. M3–M7 write buttons need that per item. | API: `ScopeItem` gains `bool CanOperate` (true when `CanOperateAll`, or the caller keeps or staffs it). That needs one extra read of keeper/staff rows, and no pragma. Web: `ScopeStore.canOperate(id)`, and the selector marks view-only items "(عرض فقط)". |
| **R4** | Should | `BatchIdCache` / `idsParams` | `idsParams` **silently truncates** at 200 ids, so ids past 200 never resolve. | `flush()` splits the pending ids into chunks of ≤ 200 and runs the requests in parallel. Delete the silent `slice`. |
| **R5** | Should | `nav.config.ts` HR `dash` | `dash` and `emps` both point to `/employees`, so two nav items light up at once, and the "dashboard" is only a list. | Remove `dash` from `NAV_MODULES` until an HR dashboard exists, and write down why. `firstView` for HR then resolves to `emps`, which is the same route. |
| **R6** | Should | API `AssignRole` | Assigning a role before access is granted → 500 (`User security stamp cannot be null`). M0 treated this as "a missing prerequisite", but it is an unhandled server exception. | Guard it in `AssignRoleHandler`: if the employee has no system access, return 409 `Employee.AccessNotGranted` with an ar resx entry. |
| **R7** | Should | Localisation | M0 §6 found an English `detail` for `Auth.InvalidCredentials` (covered by `ar.json`) and an English top-level validation `detail`. Nobody has checked **module** codes. | API: sample one fixed-text 4xx per module with `Accept-Language: ar`, and add any missing resx `ar` entries. Web: `ErrorDisplay` keeps its order (`ar.json` → `detail`) but only `console.warn`s for `Hr./Identity./Auth.` codes, so module codes use the server `detail` by design (plan §3.4). |
| **R8** | Nit | Dev data | `????` in names (SPLIT-WH, KPROOF-WH1, several EMP rows) comes from Arabic JSON sent through a non-UTF-8 Windows shell. | Rule in both CLAUDE.md files: test writes send UTF-8 JSON from a file (`--data-binary @x.json`, `charset=utf-8`) or from node. Fix the corrupted names with `PUT` requests (never delete, BR-007). |
| **R9** | Nit | `MealExpiryWriteOffJob` "crash" | The code at `13cbf1a` already wraps each cycle in `try/catch` and logs, so the reported crash came from a process that was already running an older build. It is not reproduced. | Verify only: run the API for 10 minutes with background loops on and one expired meal batch; there should be a single write-off and no crash. |
| **R10** | Nit | `ReferenceStore` `computed(() => { cache.ensureLoaded(); … })` | A side effect inside `computed`. It is safe only while `ensureLoaded()` writes signals asynchronously. | Confirm that `ensureLoaded()` makes no synchronous signal write (otherwise NG0600). If it does, move it to an explicit `load()` called from the page. |

## 4. My mistake in prototype v3 (now fixed, v3.1)

The prototype's **HR persona** granted `HR.*` **and** `Identity.*`. `RoleClaimSeeder` seeds HR with `Module == "HR"` only (27 permissions, no `Identity.*`, no `Settings.View`). So Claude Code's live HR nav ("نظرة عامة" and "الأفراد" only) was correct. Its "matches exactly" statement was not, because it was compared against the seed rather than the prototype.

**Fixed in prototype v3.1:** the HR persona is now `HR.*` only, and a Playwright check shows the same two sections as the live app. *Owner decision (default: no change):* should HR also get `Identity.Roles.View`? If yes, that is a seed change in the API, not a client change.

## 5. State of the branches

- **API:** `master` = `969a6ec` (tag `modules-v1`). `web-support-b1` = `13cbf1a`, unmerged and unpushed.
- **Web:** `master` = `51c0b00`, unpushed, and it **depends on B1 endpoints**.
- **Merge order:** API `web-support-b1` (+ B1.1) → API `master` (PR), then push web `master`.
