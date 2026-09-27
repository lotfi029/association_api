# Prompts for Claude Code: B1.2 (API) and M9 (web)

The plan is **`docs/WEB-FIX-PLAN.md`** and the findings are in **`docs/WEB-M1-M8-IMPLEMENTATION-REVIEW.md`**. Both are already saved in both repos' `docs/` folders. If a prompt and the plan file disagree, the plan file wins.

**Order:**
1. **Prompt A** (API): B1.1 from `docs/COMPLETION-PROMPT.md` Prompt A, then B1.2 below, in the same session.
2. The owner merges `web-support-b1`.
3. **Prompt B** (web): M9.

---

## Prompt A: API repo (`accosiation_api`), B1.1 + B1.2

You are on branch `web-support-b1`.

**First:** if B1.1 isn't committed yet, do `docs/COMPLETION-PROMPT.md` Prompt A (B1.1) exactly as written, and commit it.

**Then B1.2:** follow `docs/WEB-FIX-PLAN.md` §1, rows B1.2-1 … B1.2-6. B1.2-6 (meal allocations endpoint) is included by default.
- **No new permissions.** The catalog stays 153 and every role count is unchanged.
- New endpoints are read-only lookups under the permissions named in each row.
- Follow the module conventions: `Features/<Noun>/<Verb>.cs`, `*Endpoints.cs`, resx ar/en for any new error code, no AMS0002 pragma unless it's justified in CLAUDE.md.

**Proofs** (live request, response and psql, quoted in PROGRESS.md), **as the role in each row**:
- B1.2-1: Storekeeper gets 200 on the contribution-kinds lookup.
- B1.2-2: InventoryManager gets 200 on the social-statuses and case-types lookups.
- B1.2-3: distribution detail shows `requiresProof: true` after the setting is saved as "True".
- B1.2-4: the flat needs list is paged and filterable.
- B1.2-5: unlinking a preferred link clears the preferred flag.
- B1.2-6: the KFIX-1 §1 replay returns 4 allocation rows.
- Build with `-warnaserror` and `format --verify-no-changes` clean; catalog 153; role counts unchanged.

**Finish:**
- Commit `web-support B1.2: role-safe lookups, requiresProof, flat needs list, unlink clears preferred, meal allocations`.
- Add `## B1.2` to PROGRESS.md.
- **Don't push or merge.** Report the proofs and anything that disagreed with the plan.

---

## Prompt B: web repo (`association_web`), M9

You are on `master` at the M8 commit, unpushed. The API is the merged `web-support-b1` (B1 + B1.1 + B1.2) running on `:5280`.

**Read before any code:**
- `docs/WEB-FIX-PLAN.md` §2: the plan, rows F1–F28 in four phases.
- `docs/WEB-M1-M8-IMPLEMENTATION-REVIEW.md`: the findings, R1–R15 and the Should list.
- The API source for every endpoint you touch: `*Contracts.cs`, `*Permissions.cs`, `Infrastructure/Endpoints/*.cs`, and the role seeders (`Hr.Infrastructure/Seeding/*RoleSeeder.cs`), so you know exactly which permissions each role holds.

**The core rule for M9:** every M1–M8 proof ran as Admin, which is why these bugs were missed. In M9, **every row is proved live as the role it affects.** Use the KPROOF logins:
- Storekeeper `EMP_0016` (SPLIT-WH);
- InventoryManager `EMP_0015`;
- KitchenManager `EMP_0018`;
- Cook `EMP_0017`;
- HR `EMP_0020`.

Log in only through the real `/login` screen. Passwords come from reset + change-password and are never written to a file.

The universal check for every role: across every page it opens, the network log shows **zero 403s**, and the screen shows **zero raw GUIDs**.

**Phases**, one commit each: `M9.1` role and scope, `M9.2` reports/export/badges, `M9.3` forms/lists/robustness, `M9.4` per-role walkthrough plus honest status. Implement every row of the phase exactly as written. Key points:
- **F1:** the Cook can pick products (entity picker over the kitchen lookups), and every Kitchen screen resolves product, warehouse and beneficiary names through `ReferenceStore.resolve*`.
- **F2:** `canOperate` returns `canOperateAll` for a missing item. Lists send the header `warehouseId`/`kitchenId`. Create forms offer only operable scopes. Drawer write buttons check `canOperate*`.
- **F3:** reset `ScopeStore` and `ReferenceStore` on sign-out and on login.
- **F4:** the beneficiary update keeps `dateOfBirth`.
- **F5:** use the B1.2 lookups and `requiresProof`; bool settings are case-insensitive, with `True`/`False` options.
- **F12:** badges come from `NavBadgeSource` providers and refresh on navigation and after writes; pages stop setting counts.
- **F26:** the per-role walkthrough table, one row per role, with its tasks and the typed-URL not-authorized check.

**Gate after each phase:**
- `ng lint` and `ng build --configuration production` clean;
- responsive sweep at 1440/1100/768/390 px on the touched pages;
- `/employees`, `/leaves` and `/roles` still work;
- a PROGRESS `## M9.x` entry with the proofs (naming the role), route coverage changes and Blocked items.

After each phase commit, report what changed, the proofs by role, and anything blocked, then continue to the next phase without waiting.

**Stop rules:**
- If the API disagrees with its source or the plan, or a needed endpoint is missing, record it under **Blocked**, skip only that item, and continue.
- Never persist credentials.
- Never delete data (BR-007).
- Arabic test data is UTF-8 from a file or node, with the `KPROOF-` prefix.

**At the end of M9.4:**
- Retitle PROGRESS "Project status" with an honest "complete except …" list.
- Correct the two wrong claims: the `*amsHasPermission` directive usage, and the `by-product` coverage row.
- Check the "Web done when" line in `WEB-FIX-PLAN.md` §2 and list anything not met.
