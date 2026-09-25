# Review — Claude Code's plan "B0 remainder + B1 (API) then M0 (Web foundation)"

**Checked against:** `WEB-MODULES-PLAN.md` v2 (§2 B0/B1, §3, §7) and the API source at `kitchen` @ `35dc4de`, which is merged into `master` @ `969a6ec`.
**Verdict:** ✅ **Approve, with 11 corrections.**
- **B0 and B1:** 5 corrections (B1-1 … B1-5). Three are "must": B1-1, B1-2 and B1-3. The architecture is right, and I confirmed its facts in the code.
- **M0:** 6 corrections (M0-1 … M0-6). It misses 5 required parts of plan v2 §7, and one ESLint rule as written would stop the shell from calling the `mine` endpoints at all.

---

## 1. Facts verified in the source

| Claim in the plan | Result |
|---|---|
| No `*.Contracts` project references another module's Contracts project | ✅ All 5 reference only `SharedKernel` and `BuildingBlocks`. |
| `Kitchen.Application` already references `Inventory.Contracts` and `Beneficiaries.Contracts` | ✅ It does. `Inventory.Application` also references `Kitchen.Contracts`, `Suppliers.Contracts` and `Beneficiaries.Contracts`. Only the `Hr.Contracts` references are new, as the plan says. |
| `Hr.Contracts.Departments.EmployeeRef` already exists with another shape | ✅ `EmployeeRef(Guid Id, string Name, string EmployeeNumber)`, so naming the new type `EmployeeDirectoryRef` is correct. |
| `Employee` is watched by AMS0002, while Warehouse, Product, Beneficiary, WarehouseKeeper and KitchenStaff are not | ✅ `ScopeAnalyzer.ScopedSetTypeNames` confirms this. |
| Reading employees through `UserManager<Employee>.Users` avoids AMS0002 | ✅ This is the existing idiom (`GetDepartmentManagerCandidatesHandler`). |
| `Employee.EmployeeNumber` exists | ✅ |
| `IWarehouseContext` / `IKitchenContext` members | ✅ These are synchronous properties, so a handler with no database query is fine. But see B1-4: `CanOperateAllWarehouses` exists too, and the plan drops it. |
| Catalog breakdown 38 + 55 + 43 + 9 + 8 = 153 | ✅ Consistent with K1 and the split. |
| Route `mine` vs `{id:guid}` | ✅ There is no route clash, because of the `:guid` constraint. The same holds for `keeper-candidates` and `staff-candidates`. |

---

## 2. B0 / B1 corrections

| # | Severity | Where | Problem | Fix |
|---|---|---|---|---|
| **B1-1** | Must | §5 product lookup ("always active only") | In ids mode, the lookup exists to **resolve names of existing lines**: recipe ingredients, old requests, stock rows, write-offs. If a product is deactivated later, filtering to active products blanks those names. | **Search mode** returns active products only. **Ids mode** returns active and inactive, with `IsActive` in the DTO, so the client can grey them out. Apply the same rule to beneficiaries (see B1-2) and employees: the actor lookups already use `GetAsync`, which must **not** filter on `IsActive`. |
| **B1-2** | Must | §5 beneficiary lookup ("returns both active and inactive") | That's the reverse of what's needed. The **search** feeds the meal-distribution picker, where an inactive beneficiary is refused at confirm (409 `BeneficiaryInactive`), so offering them just produces errors later. | **Search mode** returns active only; **ids mode** returns both. `IsActive` stays in the DTO. |
| **B1-3** | Must | §3 / §5 search (`EF.Functions.ILike`) | User text goes straight into a LIKE pattern, so `%`, `_` and `\` behave as wildcards: searching "50%" matches everything. | Escape the three characters before building `%term%` (one shared helper, for example `BuildingBlocks.Persistence.LikePattern.Contains(term)`), and use `ILike(x, pattern, "\\")`. Trim the input; an empty search means "first N ordered by name". |
| **B1-4** | Should | §6 `mine` shape | ① `MyWarehouseScope` drops `CanOperateAllWarehouses`, although the context has it: an InventoryManager can **view** all warehouses without being a keeper, and writes are gated on operate scope. ② The header selectors need **names**. With ids only, the client needs a second call to endpoints that some roles can't read. | `MyWarehouseScope(bool HasAll, bool CanOperateAll, IReadOnlyList<ScopeItem> Warehouses)` and `MyKitchenScope(bool HasAll, bool CanOperateAll, IReadOnlyList<ScopeItem> Kitchens)`, where `ScopeItem(Guid Id, string Code, string NameAr, bool IsActive)`. When `HasAll` is true, return **all active** warehouses/kitchens; otherwise return only the kept/staffed ones. This means one database read (warehouses are not a watched type, so no pragma). `Code` is `null` for kitchens. Update B1 proofs 5 and 6 to match. |
| **B1-5** | Nit | Commit target | B1 goes straight onto `master`, but `kitchen` reached `master` through PR #1. | Use branch `web-support-b1`, one commit, and open the PR later yourself. Keep the tag `modules-v1` on `969a6ec` (the pre-B1 baseline). Say which commit the tag points to in PROGRESS.md. |

Also noted, no change needed:
- The unlocalised message for "more than 200 ids" is fine, matching the FluentValidation precedent. The client will show it as it comes.
- Clamping `take` to [1, 50] instead of rejecting is fine.

---

## 3. M0 corrections

| # | Severity | Where | Problem | Fix |
|---|---|---|---|---|
| **M0-1** | Must | §1 ESLint | The plan allows `feature` → `data` only. The **shell (`layout`)** owns the module switcher and scope selectors, so it needs the `mine` clients and the reference store. `core` can't import `data`. As written, the shell can't call B1's `mine` endpoints. | Add `layout` → `data` (only into `data/reference`). Put the scope clients in `data/reference/scope.store.ts`. Also allow `app-root` → `data` only if a root redirect needs it; otherwise keep the redirect in `layout`. |
| **M0-2** | Must | §1 "one typed API client file per endpoint group" | Writing clients for about 200 endpoints in M0 means shipping code with no screen to verify it. That breaks the "every endpoint read from source **and verified live**" rule. | M0 creates **only** `data/reference/*` (reference caches, `mine`, lookups) plus empty module folders, each with a README. Each module's clients are written in the session that builds its screens (M1–M7). |
| **M0-3** | Must | Missing plan v2 **§7.1** | §7.1 (shell behaviour) isn't carried over. | Add:<br>• `layout/nav.config.ts`: the prototype's `MODS` ids, labels, icons and permissions, word for word; the shell filters it;<br>• `/` → the **first visible item** of the first visible module, not the module root;<br>• the switcher shows a module only if one of its items is visible;<br>• **nav badges:** a `NavBadgeService` interface only, with no counts yet; each module session adds its counts;<br>• scope selectors appear only inside their own module. |
| **M0-4** | Must | Missing plan v2 **§7.5** components | Only 7 components are listed. `ams-use-by` (a meal countdown: ≤ 2 h shows as warning, expired as danger) and `ams-expiry` (warning within `ExpiryWarningDays`) are missing. So is the complete `docStatusPill` map. | Add both components. `docStatusPill` must cover **every** backend status enum: Draft, Confirmed, Cancelled, Dispatched, Received, Pending, Submitted, PartiallyIssued, Issued, Rejected, Closed, Approved, Produced, Active, Paused, Completed. Colours and Arabic labels come from the prototype's `ST` map. Add a design-system page section showing every component. |
| **M0-5** | Should | §3 placeholder leaves, and plan v2 §3.4 | ① The empty route leaves need a real placeholder. ② The interceptor never sends `Accept-Language: ar`; the server defaults to Arabic, but that shouldn't be relied on. | ① Reuse the existing `ui/route-shell-page` as each leaf's placeholder ("قيد التنفيذ في M…"). ② The interceptor adds `Accept-Language: ar`, and a check confirms a 4xx `detail` comes back in Arabic. |
| **M0-6** | Must | Verify step 3, "log in as each of the 6 seeded roles" | Roles are seeded, but **no user accounts** exist for most of them. The Storekeeper needs a keeper assignment and the Cook needs staffing; otherwise `mine` returns nothing, and the checks prove nothing. | Before the checks, as Admin through the API: create or reuse one test employee per role (prefix `KPROOF-`; reuse `EMP_0009` where possible; don't delete anything, per BR-007). Grant access, assign the role, assign the Storekeeper as keeper of **one** warehouse and the Cook as staff of **one** kitchen. **Don't write passwords into any committed file.** Record the logins in PROGRESS.md without passwords. Compare each role's switcher and nav with the prototype's persona select, with screenshots of the shell side by side with the prototype (plan v2 §7.6). |

Also noted, no change needed:
- The HR regression guard, permission-mirror proof, responsive sweep and ErrorDisplay approach are right as written.
- M1–M8 being out of scope is right.

---

## 4. Revised acceptance checklist

**B1**
- [ ] Build and format are clean; there are **no new AMS0002 pragmas**.
- [ ] The catalog is 153, and every role count is unchanged (Admin 153, Cook 23, Employee 3, HR 27, InventoryManager 74, KitchenManager 39, Manager 7, Storekeeper 37).
- [ ] As a Cook:
  - the product, warehouse and beneficiary lookups return 200;
  - `GET /api/inventory/products` returns 403;
  - an **inactive** product resolves by id (B1-1);
  - an inactive beneficiary is **not** returned by search, but **is** returned by id (B1-2).
- [ ] Searching `50%` doesn't match everything (B1-3).
- [ ] `warehouses/mine` and `kitchens/mine` return names and `CanOperateAll`. Storekeeper and Cook see only their own; Admin sees all active (B1-4).
- [ ] 201 ids → 400 on both employee-name endpoints.
- [ ] The tag `modules-v1` is on `969a6ec`, the fresh database reports 153, and B1 is on branch `web-support-b1`.

**M0**
- [ ] `layout` → `data/reference` is allowed, and lint is clean (M0-1).
- [ ] Only the reference and scope clients exist (M0-2).
- [ ] `nav.config.ts` equals the prototype's `MODS`. `/` goes to the first visible item. The selectors show only inside their own module (M0-3).
- [ ] 9 components plus a complete `docStatusPill`, all shown on the design-system page (M0-4).
- [ ] Placeholder leaves are in place, and `Accept-Language: ar` is sent (M0-5).
- [ ] 6 real role logins with scope assigned. Nav equals the prototype's persona view for each role, with screenshots (M0-6).
- [ ] The permission mirror has 153 entries and matches the live catalog. `/employees`, `/leaves` and `/roles` are unchanged.
