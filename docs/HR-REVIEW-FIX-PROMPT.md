# Claude Code prompt: HR review fixes (HRX-0 → HRX-4)

Paste everything below the line into a session on **association_api**: locally (`D:\Freelance\Association\repos\accosiation_api`), or in the cloud API environment (run `ams-verify` first, then `ams-up` whenever `/health` isn't 200). Start in **plan mode**.

Before you start: commit `HR-MODULE-REVIEW-2026-10.md` to `docs/` on `master`, or paste it into the session.

---

You are fixing every open finding in `docs/HR-MODULE-REVIEW-2026-10.md` for the HR + Identity module (`src/Modules/Hr/**`).

**Read first:**
- `docs/HR-MODULE-REVIEW-2026-10.md`, all of it: §1 status, §2 findings, §3 decisions D1–D8, §4 sessions, proofs and gates;
- `CLAUDE.md`: `## Rules`, H1–H17, SEC-1/SEC-2, LEAVE-2, and `## API review fixes (RV0-RV6)`;
- `PROGRESS.md`: `## RV0`, `## RV1`, `## RV6`;
- `docs/CODE-REVIEW-2026-10.md` (AUTH-1…6, HR-1, HR-2).

**Branch:** `hr-review-fixes` from `origin/master` (fetch first; don't trust the local `master` ref). Push after every commit with `git push origin hr-review-fixes`. Never push to or merge into `master`.

## HRX-0: re-verify, then STOP

The review ran on a local snapshot from 2026-10-17, so code merged since then may already have fixed some items. For **every** ID in §1 and §2:
1. Open the cited code on `origin/master`.
2. Mark it **Confirmed**, **Already fixed** (name the commit) or **Not reproducible** (give the reason).

Also:
- **AUTH-6:** read `src/Api/Authentication/TokenSessionRevalidation.cs` and say whether a must-change-password user can call `/auth/revoke`.
- **AUTH-5:** log in as Admin and quote the access-token length in bytes. Never print the token itself.
- **KIT-M9:** grep `src/Modules` for consumers of `EmployeeStatusChanged` and quote what you find.
- **E-3:** run the N10 pre-check: duplicate `NameAr` counts in `hr.job_titles` and `hr.contract_types`.
- Grep the web repo (`../association_web`, if present) for callers whose behaviour changes: the A-7 status 409 → 403, the `/job-titles` and `/contract-types` pickers, and refresh handling.

Write the table and these results to PROGRESS `## HRX-0`. Commit `HRX-0: re-verify HR review` (docs and PROGRESS only), push, and **stop**. Wait for "go" and for any change to D1–D8. Without a change, the defaults in §3 apply.

## HRX-1 → HRX-4: after "go", in order, without stopping

Fix only the Confirmed items in each session's scope (§4), exactly as §2 says, using decisions D1–D8.

Rules for specific items:
- **HR-2/A-1:** one helper call, `PrivilegeGuard.EnsureTargetWithinActorAsync`, after the scope check and before any state check, in all six handlers. In the batch, check it once before any write.
- **HR-1:** one fixed advisory-lock key, defined once (for example `AccessRails.LastHolderLockKey`) and taken before **every** last-holder check: the seven handlers plus any you find. Document the key in CLAUDE.md.
- **AUTH-1/AUTH-4:**
  - an atomic SQL increment on `hr."AspNetUsers"`, with lockout set at the threshold read live from settings;
  - the counter written through the existing isolated scope, so a rollback doesn't undo it;
  - every `IdentityResult` checked in `Login`, `UnlockEmployee`, `ResetEmployeePassword` and `GrantEmployeeAccess`.
- **AUTH-3 (D3):**
  - **revoke-all** only for a token whose `ReplacedByTokenId` is set and whose rotation is ≥ 10 s old. It also bumps the stamp.
  - **inside 10 s:** 401 `Auth.TokenRotated` (ar + en), with nothing revoked.
  - **any other revoked token** (logout, password change, access revoke): 401 `Auth.InvalidRefreshToken` with no family revoke.
  - **the grace window** uses `TimeProvider`.
- **AUTH-2 (D6):**
  - Seed the Manager, Employee and HR claims once, behind a `Seed.SystemRoleClaimsV1` marker. Follow the KitchenRoleSeeder pattern: a role that already exists keeps its claims.
  - Admin is still re-asserted, with a log line for each permission it adds back.
  - Future default changes get a new versioned marker.
- **E-1:**
  - departments are matched on `Code`;
  - all three lookups are seeded once, behind `Seed.HrLookupsV1`;
  - on an existing DB, a row that matches on code or name counts as present (no duplicates).
- **E-3:**
  - Migration `HRX2LookupNameUnique`, created with `migrations add`, then `dotnet format`.
  - Only if the N10 check found 0 duplicates. If it found any, stop that item and list them.
- **Q2 (D2):**
  - a new setting `Leave.MaxBackdateDays` (int 0–31, default 7), seeded the way the other leave settings are, validated in the policy endpoint and shown by the policy read;
  - self-service violation → 409 `Leave.BackdateNotAllowed`;
  - create-for-employee: dates inside today ± 1 year (Cairo calendar).
- **L-1 (D4):** a cross-kind check at create **and** at approve (under the existing employee lock). Code: 409 `Leave.OverlapsOtherKind`.
- **E-14 (D8):** clear the `ManagerId` of departments managed by an employee who leaves Active. Do it in the same transaction, via the status-changed domain event, and bump the stamp.
- **RES-1:**
  - every `$"..."` HR code becomes a fixed `{0}` template plus `Error.Args`, with ar + en entries;
  - every Identity pass-through code gets a fixed Arabic message; the Identity detail goes to the log only;
  - `Auth.PasswordTooShort` and `Password.TooShort` become one rule. Keep the code the web already shows; grep it;
  - `check-resx.mjs Hr` must end with **0 missing, 0 exempt**.
- **AUTH-5 (D7):** change nothing unless HRX-0 measured more than 6 KB. Record the number.
- **A-7:** `Permission.CannotModifyOwnOverrides` and `Permission.CannotGrantPermissionYouLack` become 403. List this under «Deferred» for the web.

## Per session

1. **Proofs:** `scripts/kproof/proofs/hrx<n>.mjs`, with one case per finding as listed in §4 "Required proofs".
   - Each case attempts the forbidden thing (expected status + code + psql showing nothing changed) and shows the legitimate path still works.
   - Register it in `run.mjs` (the import and `RUNNERS`).
   - A proof that changes Admin must restore it in `finally` (the RV1 M2 pattern).
   - Refresh the fixture's admin token before long proofs.
2. **Gates** (§4): build `-warnaserror`, format on the changed `.cs` files, AMS0001/AMS0002 clean, `has-pending-model-changes` × 7, resx, the full kproof suite green with the old proofs unchanged, both money checks 0 rows, the secret gate 0 (counts only, never print a value).
3. **PROGRESS `## HRX-<n>`:**
   - each finding → fix → proof;
   - the gates;
   - «Decisions taken»;
   - «Deferred», which must include every web follow-up: the new codes, 409 → 403, `Auth.TokenRotated` handling, the new `/lookup` routes, paging.
4. **CLAUDE.md:** add a `## HR review fixes (HRX)` section with the corrections each session made.
5. **One commit** `HRX-<n>: …`, then push.

After HRX-4, open a **draft PR** into `master`. The body lists, per finding: the status, the fix and the proof.

## Non-negotiables

- **BR-007:** never delete data. Soft or status changes only; the recorded exceptions stay as they are.
- **Order of checks:** permission (route) → scope (404, never 403) → privilege guard (403) → state (409).
- **Contracts-only coupling.** Don't change other modules, except to compile against an HR contract change; list any such change.
- **Every new code** gets Arabic and English resx entries.
- **"Today" and month or year windows** come from `OrganizationCalendar.Today(timeProvider)`.
- **Passwords** live only in environment variables or memory: never printed, written or committed.
- **No unit tests:** kproof proofs only.

**Anything not covered:** use, in order:
1. the review's fix;
2. CLAUDE.md;
3. the closest repo precedent (RV1/RV6);
4. the most conservative option.

Record each such choice under «Decisions taken» and continue.

**The only allowed stops:**
- after HRX-0;
- Postgres or the API won't start after 3 retries;
- E-3 finds duplicates.

## Final summary

- the commit for each session and the PR link;
- the HRX-0 table;
- the proof table for each finding;
- the gates;
- the migration;
- every «Decisions taken» and everything «Deferred», including the web follow-ups.

Start with HRX-0.
