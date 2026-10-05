# Review: API review fixes, execution plan (RV0 → RV6)

**Verdict: accepted, with the 12 notes below.** The plan covers every confirmed finding, follows the review's default decisions, and keeps the house rules: BR-007, 404 for scope, migrations only where allowed, the proofs in the `fin9` shape, and the 7× pending-model check.

The RV0 work is good:
- **Branch base:** `origin/master` rather than the stale local ref.
- **KIT-L5:** added byte-identical to `caec493`, so api-polish still merges cleanly.
- **Period-lock error code:** corrected to `TransactionErrors.PeriodReconciled`.
- **CreateEmployee retry:** correctly not followed. The FIX-1 savepoint proof stands.

## Notes

| # | Sev | Where | Problem | Change |
|---|---|---|---|---|
| **N1** | HIGH | RV0 → sessions | **KIT-L5 has no session.** RV0 keeps it in scope, but RV4 and RV6 never list it. | Do it in **RV4**: the byte-identical `MealBatch.NotFound` lines in both resx files, plus the 404 proof case. |
| **N2** | HIGH | RV2 X-H1 proof | **The bogus outbox row would stay pending forever.** With retry-forever and a 15-minute backoff it never clears. Every later run sees a permanent unprocessed row, and any proof or check that waits for or counts pending rows (`fin6.mjs` `waitFor … processed`, `outboxCount`) can drift. | The proof gives its row a unique type such as `Kproof.Rv2.Unresolvable, Nowhere`. After its assertions (`Attempts ≥ 1`, `Error` set, a later real event processed), it marks that row handled the way an operator would: `ProcessedUtc = now`, with the error text kept. It never deletes the row (BR-007). Record this in PROGRESS as the operator procedure for a poison row. |
| **N3** | HIGH | RV2 X-M4 proof | **Exhausting the login bucket breaks every suite that runs after it.** `run.mjs` runs all suites in one process from the same IP, and "run it last" isn't guaranteed once rv3–rv6 are registered after rv2. | After the 11th login gets 429 and the refresh succeeds, the case **waits for the window to reset** (61 s) and proves one login succeeds before it returns. Also check that the new per-policy limits are never lower than what the current suite needs (count the logins per minute today). |
| **N4** | MEDIUM | RV5 F2 | **The error code contradicts RV0.** F2 says `409 Finance.PeriodReconciled`, but RV0 found that the existing error is `TransactionErrors.PeriodReconciled`. | Reuse `TransactionErrors.PeriodReconciled` (its existing code string and resx). Don't add a new code. |
| **N5** | MEDIUM | RV5 F3 | **The maker-checker condition got dropped.** "Refuse when the approver is `PreparedBy` or `SubmittedBy`" must apply **only when strict maker-checker is on**, which is off by default. Otherwise it changes today's default behaviour. | Keep the existing setting guard. The proof turns the setting on, proves the preparer is blocked, then restores the setting. |
| **N6** | MEDIUM | RV1 M3 | **Bumping on every role edit logs everyone out.** Editing the Employee role's permissions would sign out the whole organisation. | Bump only when rights are **removed**: RemoveRole; SetRolePermissions when its removed set is non-empty (then all members); Deny; Reset or Batch when an active grant is removed. AssignRole, Grant and pure additions take effect at the next refresh (≤ 15 min), as today. If the actor is a member of the role being edited, their own session ends too. Record that as expected. |
| **N7** | MEDIUM | RV1 H3 | **The new `IsScopeLimitedFor` rule needs an exact definition.** It is used for every scoped permission, not just Cancel. | Treat a permission as limited when its granting roles, **minus `Employee`**, are empty or exactly `{Manager}`, and no direct override grant exists (that case stays not limited). An Employee-only grant is self-scoped, as `ApplyScope` already does for a user who manages no department. Re-run every HR scope proof (b1, b1.1, the SEC-2 suites) and the KS staff-dashboard proofs, and list any behaviour change. |
| **N8** | MEDIUM | RV1 H1/H2 | **The privilege rule is broader than "Admin".** With G6, an HR user also can't reset passwords for, or assign or remove roles of, Storekeeper, kitchen or Finance staff, because those roles hold permissions HR lacks. That's the intended rule (review decision 1), but it changes daily operations. | Keep it. Record it under Decisions taken. List it as a web follow-up: the screen shows `Employee.CannotManageMorePrivileged` in Arabic and tells the user to ask an Admin. Use 403, matching `RoleErrors.CannotGrantBeyondOwnPermissions` (`Error.Forbidden`). |
| **N9** | MEDIUM | RV6 L5 | **"Admin-role repair" on every boot can undo a deliberate owner change**, for example someone taken out of Admin on purpose. | Repair only when **no active employee holds `Identity.Roles.AssignPermissions`** (the G1 condition). Then add EMP-0001 to Admin, and log it. Otherwise just log. |
| **N10** | MEDIUM | RV6 M5 | **The plan doesn't say what to do if duplicate emails exist.** BR-007 forbids fixing the data silently. | If the dev DB has duplicates, **don't create the index**. Keep the app-level 409 on create and update, list the duplicates (ids only) in PROGRESS «Deferred» for the owner, and skip the migration. The same rule applies to M4's CHECKs: run the `SELECT` for violating `Kind`/`Status` rows first, and if any exist, keep the app-level validation and defer the CHECK. |
| **N11** | LOW | RV2 X-M1 / X-M4 | **Two edge cases in the RV2 changes:** `2^Attempts` overflows at high attempt counts, and forwarded headers have a trusted default. | Clamp the exponent first (`min(Attempts, 8)`), then cap at 15 minutes. For forwarded headers, start from the framework default (loopback only) and **add** the configured proxies. Don't clear and leave it empty by accident; record the final trust list. |
| **N12** | LOW | RV4 L2, RV3 F9 | **New locks without a written order.** `FOR SHARE` on the kitchen row in every kitchen write, `FOR UPDATE` in CloseSeason, and the new (beneficiary, product) advisory lock all join existing locks: readiness, the need lock, the distribution `FOR UPDATE`. | Write the lock order in CLAUDE.md (`### RV corrections`): kitchen row → readiness advisory → document rows, and need lock → (beneficiary, product) lock. Extend `check-readiness-lock.mjs`, or add a small grep check, so the new handlers follow it. Include one `concurrently()` close-vs-create case in rv4. |

## Smaller points (no plan change needed, record them)

- **INV-F3:** the 403 now comes *after* the scope check, because the permission depends on the warehouse type. That's a justified exception to "permission → scope → state"; record it.
- **KIT-L7:** `kw.mjs` case 13 releases, rather than produces, a generated Draft order, so the new 409 doesn't touch old proofs. Still record it as a KW correction and a web follow-up.
- **HR-M6:** mapping 23503 → 409 is global. Give it its own code (`Database.ReferenceNotFound`) so it isn't confused with `Concurrency.Conflict`.
- **INV-F12:** switching to `Error.Args` changes the ProblemDetails `detail` for those 7 codes. Note it for the web.

## Web follow-ups to add to the plan's list

- `Employee.CannotManageMorePrivileged` (N8);
- the operator procedure for a poison outbox row (N2), as an admin note;
- the `generate-orders` → produce change (KIT-L7).
