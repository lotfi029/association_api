# HR + Identity module: full review and fix plan (2026-10-31)

**Snapshot:** `accosiation_api`, local `master` as pulled on 2026-10-17 (`FETCH_HEAD c84de2b`). That covers 179 C# files in `src/Modules/Hr/**` (migrations not read), plus the resx files, `BuildingBlocks.Web/Authorization` and `CLAUDE.md`/`PROGRESS.md`.
**Method:** a static review in three passes (auth and access, employees and organisation, leaves). The top findings were re-checked by hand. Nothing was built or run.
**Earlier reviews folded in:**
- `API-REVIEW-DETAILS.md` (HR-H1…L10), fixed in RV1/RV2/RV6;
- `CODE-REVIEW-2026-10.md` (AUTH-1…6, HR-1, HR-2), **never fixed** because CR-API did not touch HR;
- `KITCHEN-MODULE-REVIEW-2026-10.md` (M9, M10, L7: the HR side);
- the RV6 «Deferred» list.

Paths below are relative to `src/Modules/Hr/`.

---

## 0. Verdict

The fixes from the first review (RV1/RV6) are all still in place and correct:
- privilege guard on role assign, reset and grant;
- cancel-other scope;
- implied-deny G1;
- stamp bumps;
- `xmin` and the approval lock on leaves;
- unique email;
- reference checks;
- lifecycle events;
- resx for every fixed-text code.

**There is no Critical finding.** What's left falls into four groups:

1. **The privilege guard covers only half the dangerous actions.** HR still can't reset an Admin's password, but it can **terminate, revoke, deny, reset overrides on, or unlock an Admin** (HR-2 + A-1).
2. **Session and lockout edge cases from the 2026-10-07 review are still open:**
   - the two-tab global logout on the API side (AUTH-3);
   - lost lockout increments (AUTH-1);
   - no lock on "last AssignPermissions holder" (HR-1).
3. **Organisation data:**
   - the lookup seeder can stop the API from booting after a department is renamed (E-1);
   - HR users can't load the job-title and contract-type pickers (E-2);
   - departments with active members can be deactivated (E-4).
4. **Leaves:**
   - back-dating is still undecided (Q2);
   - an hourly permission can be booked inside an approved vacation (L-1);
   - several inputs still reach the database unchecked and fail with a 500.

**Totals (open):** 0 Critical · 3 High · 14 Medium · 20 Low.

---

## 1. Status of earlier findings

| ID | Source | Status | Evidence |
|---|---|---|---|
| HR-H1, H2, H3, M1–M7, L1–L10 | API review | **Fixed** (RV1/RV2/RV6), still in place | `PrivilegeGuard.cs`, `CancelLeave.cs:76-83`, `ApproveLeave.cs:67`, `EmployeeReferenceRules.cs`, `EmployeeEvents.cs` |
| AUTH-1 | CR 10-07 | **Open** | `Auths/Login.cs:109,115`: the `AccessFailedAsync` / `ResetAccessFailedCountAsync` results are ignored. Same pattern in `UnlockEmployee.cs:52`, `ResetEmployeePassword.cs:78` and `GrantEmployeeAccess.cs:106`. |
| AUTH-2 | CR 10-07 | **Open** | `Seeding/RoleClaimSeeder.cs:36-39,102-106`: every boot puts back the defaults on Admin, HR, Manager and Employee, with no log and no audit row. |
| AUTH-3 | CR 10-07 | **Open** | `Auths/RefreshToken.cs:88`: any revoked token, including logout and password-change revokes, triggers revoke-all. There is no grace window and no stamp bump. |
| AUTH-4 | CR 10-07 | **Open** | `Auths/ChangePassword.cs:51`: a wrong current password doesn't count toward lockout. |
| AUTH-5 | CR 10-07 | **Open** | `Authentication/JwtProvider.cs:48`: one claim per permission. |
| AUTH-6 | CR 10-07 | Not verifiable here | `src/Api/TokenSessionRevalidation.cs` wasn't read. HRX-0 checks it. |
| HR-1 | CR 10-07 | **Open, and wider** | No lock before the last-holder check in Revoke, ChangeStatus, Deny, Reset and Batch, **plus `RemoveRole.cs:86` and `SetRolePermissions.cs:56`**. |
| HR-2 | CR 10-07 | **Open, and wider** (A-1) | No target guard in `RevokeEmployeeAccess.cs:51-69`, `ChangeEmployeeStatus.cs:66-89`, `DenyOverride.cs:48-70`, `ResetOverride.cs:55-73`, `ApplyOverrideBatch.cs:58-104` or `UnlockEmployee.cs:38-52`. |
| KIT-M9 (HR side) | Kitchen review | **Partial** | `EmployeeStatusChanged` is published with the id and the new status, but no consumer exists. Its doc lists `OnLeave`, which isn't a status, and leaves out `Inactive` (`EmployeeEvents.cs:20`). It is also sent when nothing changed (E-7). |
| KIT-M10 / KIT-8 | Kitchen review | **Fixed in HR** | `EmployeeDirectoryRef.IsActive` exists. The Kitchen side still has to call it. |
| KIT-L7 | Kitchen review | **Intended, documented** | `IEmployeeDirectory` is org-wide by contract, and callers narrow the results themselves. No change in HR. |
| RV6 deferred: `$"..."` codes | RV6 | **Open** | `Auth.PasswordTooShort`, `Password.TooShort`, `Role.UnknownPermission`, `Employee.IllegalStatusTransition`, `Department.CodeTaken`, `Leave.RangeInvalid`, `Leave.MaxHoursPerRequestExceeded`, `Leave.MaxHoursPerMonthExceeded`, `Leave.AnnualBalanceExceeded`. Also missing: the Identity pass-through codes `Auth.PasswordRejected`, `Role.*Failed`, `Employee.PasswordSetFailed`, `Employee.SecurityStampFailed`. |
| Q2 (owner): back-dated self-service leave | RV6 | **Open** | `LeaveRequest.cs:75-115`, `RequestLeave.cs:27-28`: nothing compares against today. Once approved, a back-dated leave can never be cancelled (`CancelLeave.cs:66,90`). |
| Web: leave list pager | CR 10-07 WEBF-5 | **API OK** | `GET /api/leaves/requests` is paged (`GetLeaves.cs:26-27,76-88`). The gap is on the web side only, plus L-4. |

---

## 2. New findings

### High

| ID | Where | Defect and scenario | Fix |
|---|---|---|---|
| **HR-2 / A-1** | `RevokeEmployeeAccess`, `ChangeEmployeeStatus`, `DenyOverride`, `ResetOverride`, `ApplyOverrideBatch`, `UnlockEmployee` | The HR role holds every `HR.*` permission at org-wide scope. An HR user can terminate an Admin, revoke their access, deny their permissions, delete their permanent grants, or unlock an Admin locked out by brute force. G1 only protects the **last** holder. | After the scope check, call `PrivilegeGuard.EnsureTargetWithinActorAsync` in all six handlers → 403 `Employee.CannotManageMorePrivileged`. |
| **E-1** | `Seeding/LookupSeeder.cs:44-46,64,83` (runs on every boot) | Defaults are matched on `NameAr`. Rename department «الإدارة العامة» (code `ADM`), and the next boot inserts `ADM` again: 23505 inside `SeedAsync`, **and the API doesn't start**. A renamed job title or contract type comes back as an extra active row on every boot. | Match departments on `Code`. Seed the lookups once, behind a `Seed.HrLookupsV1` marker, like the role seeders. |
| **AUTH-3** | `Auths/RefreshToken.cs:88` | The API half of the two-tab logout: a refresh token that was rotated a second ago is treated as theft, and every session is revoked. A replay after logout or password change does the same. | Revoke the family only when `ReplacedByTokenId` is set **and** the rotation is older than 10 s. Inside 10 s, return 401 `Auth.TokenRotated` without revoking, so the tab re-reads its storage. Any other revoked token → plain 401 with no family revoke. On real reuse, also bump the stamp. |

### Medium

| ID | Where | Defect and scenario | Fix |
|---|---|---|---|
| **HR-1** | 7 handlers (see §1) + `Access/AccessRails.cs:102-117` | Two admins revoking each other at the same time both pass the last-holder check, and nobody can grant permissions any more. | Take `AdvisoryLock.AcquireXactAsync(db, [AccessRails.LastHolderLockKey], ct)` (one fixed key) before every last-holder check. |
| **AUTH-1** | `Login.cs:109,115` | Ten parallel wrong passwords count as about one, so the lockout can be beaten. | Increment atomically: `UPDATE … SET "AccessFailedCount" = "AccessFailedCount" + 1 … RETURNING`, set `LockoutEnd` once the threshold is reached, and check every `IdentityResult`. |
| **A-2** | `Permissions/ApplyOverrideBatch.cs:24-33,123-152` | The same permission twice in one batch: two adds → unique index → 500. `[Reset X, Denied X]` silently drops the deny and returns 204. | Validator: the permissions in a batch must be distinct (400). |
| **E-2** | `Endpoints/LookupEndpoints.cs:35,66` | Job titles and contract types need `Settings.View`, which the HR role doesn't have. HR can create employees but can't load those two pickers. | Add `GET /api/job-titles/lookup` and `/api/contract-types/lookup` (active rows, `{id, nameAr}`), gated on `HR.Employees.View`, like `/departments/lookup`. |
| **E-3** | `JobTitleConfiguration.cs:15`, `ContractTypeConfiguration.cs:15` | Duplicate lookup names (the gap disclosed at H14). | Unique index on `NameAr`, a pre-check, and 409 `JobTitle.NameTaken` / `ContractType.NameTaken` (ar + en). Migration with an N10 duplicate check first. |
| **E-4** | `Departments/SetDepartmentActive.cs:34`, `Access/EmployeeContext.cs:43` | A department with active members can be deactivated. Its manager keeps scope over it, and the employee form can't show the current department. `Department.HasMembers` exists but is never used. | Refuse with 409 `Department.HasMembers` while active employees remain. `ManagedDepartmentIds` filters `IsActive`. |
| **E-5** | `UploadProfileImage.cs:23`, `UploadContract.cs:22`, `EmployeeFileConfiguration.cs:16` | A file name longer than 255 characters → 22001 → 500. | `MaximumLength(255)`, or trim to 255 and keep the extension. |
| **L-1** | `Leaves/LeaveRequestCreation.cs:79-87` | The overlap check runs per kind group. An hourly permission on a day inside an approved vacation is accepted and counted against the monthly cap; the reverse case is accepted too. | Check across kinds at create **and** at approve → 409 `Leave.OverlapsOtherKind` (ar + en). |
| **Q2** | `LeaveRequest.cs`, `RequestLeave.cs` | Owner decision (below). | Self-service: `StartDate ≥ today − Leave.MaxBackdateDays` (a new setting, default 7), otherwise 409 `Leave.BackdateNotAllowed`. Create-for-employee: unrestricted inside ±1 year. |
| **AUTH-2** | `RoleClaimSeeder.cs:36-39` | An admin removes a permission from the Manager role, and it comes back on the next restart. | Seed once behind `Seed.SystemRoleClaimsV1`. Later additions go in their own versioned markers (the Kitchen seeder pattern). Admin keeps the "all permissions" re-assert, logged. |
| **AUTH-4** | `ChangePassword.cs:51` | A stolen access token gives unlimited guesses at the current password (only the rate limit stops them). | On a wrong current password, use the same atomic increment as AUTH-1 (the lockout then applies to login too). |
| **A-5** | `Permissions/GetEmployeePermissionPicker.cs:22`, `GetExpiringOverrides.cs:35` | Org-wide and unscoped, so a department-limited `AssignPermissions` holder sees every employee and everyone's overrides. | `ApplyScope(…, HR.Employees.View)`. |
| **L-6** | `RequestLeave.cs`, `CreateLeaveForEmployee.cs`, `ApproveLeave.cs` | Leave for a Terminated employee, or for dates outside `[HireDate, TerminationDate]`, is accepted. | 409 `Leave.EmployeeNotActive` / `Leave.OutsideEmployment`. |
| **AUTH-5** | `JwtProvider.cs:48` | About 220 permission claims make the token about 9 KB, over nginx's default 8 KB header limit (the production proxy is Caddy, which is fine today). | Measure the Admin token in HRX-0. Change it only if it is over 6 KB (decision below). |

### Low

| ID | Where | Defect → fix |
|---|---|---|
| A-3 | `GrantOverride.cs:86`, `ApplyOverrideBatch.cs:152` | Re-granting the last **permanent** `AssignPermissions` with an expiry skips G1/G8 → run `WouldRemainHeldWithoutEmployeeAsync`. |
| A-4 | `SecurityStampInvalidationHandlers.cs:45` | Gives a never-granted employee a stamp, so `AssignRole`'s "no access" check stops working; the result is ignored → use `SecurityStampBump.BumpAsync`. |
| A-6 | `Roles/AssignRole.cs:79-84` | A concurrent double assign → PK 23505 → 500 → map to `Role.AlreadyMember`. |
| A-7 | `PermissionErrors.cs:12,15` vs `RoleErrors.cs:28,34` | G5/G6 return 409 for overrides but 403 for roles → make both permission errors `Forbidden` (**the web must accept 403**). |
| A-8 | `AuthErrors.cs:21`, `JwtProvider.ValidateToken`, `UserPermissionOverride.IsLive/MarkSwept` | Dead code → remove, after a grep of `src/Api`. |
| E-6 | `LookupEndpoints.cs:91,93` | A rename-only PUT binds `IsActive=false` and deactivates the lookup → `bool?`. |
| E-7 | `ChangeEmployeeStatus.cs:104` | Event sent when the status is unchanged → enqueue only when there are domain events. Fix the doc in `EmployeeEvents.cs:20`. |
| E-8 | `UpdateEmployee.cs:85` | Update wipes the DOB when it is omitted → derive it from the national ID, as Create does. |
| E-9 / L-4 | `GetEmployees.cs:19-20,79`, `GetLeaves.cs:26,79-80` | `Page*PageSize` overflow → 500; leaves have no `ThenBy(Id)` → cap `Page`; add the tie-break. |
| E-10 | `EmployeeDirectory.cs:80` | `SearchAsync` `take` is unbounded or negative → clamp to 1..50. |
| E-11 | `CreateEmployee.cs:28`, `UpdateEmployee.cs:28` | A whitespace email is stored, and the next blank one gets 409 → trim; blank → null. |
| E-12 | `CreateEmployee.cs:135,139`, `UpdateEmployeeIdentity.cs:129` | `EMP_2147483647` wraps the sequence → `EMP_\d{4,9}` only, `long` arithmetic, the right error when retries run out. |
| E-13 | `ChangeEmployeeStatus.cs:25`, `GetEmployees.cs:22` | Hard-coded English `.WithMessage` → resx keys. |
| E-14 | `Employee.cs:281-330` | A terminated or suspended manager stays `Department.ManagerId` → clear it on leaving Active (stamp bump as in AssignDepartmentManager). |
| L-2 | `RejectLeave.cs:22`, `CancelLeave.cs:19-21`, `OverrideLeaveBalance.cs:19-21` | Reason > 1000/500 characters, `Days ≥ 10000`, any `Year` → 500 → add lengths, `Days` 0..366 in 0.5 steps, `Year` = current ± 1. |
| L-3 | `LeavePolicyValidation.cs:50` | A date in December 9999 → `AddMonths` throws → dates within today ± 2 years. |
| L-5 | `LeaveRequest.cs:98` | Hours with seconds are rounded on save, so the caps under-count → whole minutes only; round once and reuse the value. |
| L-7 | `GetMyLeaves.cs`, `GetEmployeeLeaveBalances.cs` (history) | Unpaged → optional `page`/`pageSize` + `X-Total-Count` (RV6 pattern; no `page` = everything). |
| RES-1 | 9 `$"..."` codes + 7 Identity pass-through codes (§1) | English in an Arabic UI → `{0}` templates + `Error.Args` (ar + en). The `*Failed` codes get a fixed Arabic message, with the Identity detail kept only in the log. Merge `Auth.PasswordTooShort` and `Password.TooShort` into one rule. Remove the out-of-date comment at `ErrorMessages.resx:45-48`. |
| AUTH-6 | `src/Api/TokenSessionRevalidation.cs` | If a must-change-password user can't log out, allow `/auth/revoke`. |

---

## 3. Owner decisions (defaults used unless you change them)

| # | Question | Default (recommended) |
|---|---|---|
| D1 | HR-2: can an HR user without `AssignPermissions` terminate, revoke, deny or unlock a more-privileged employee? | **No.** The same guard as reset password; an Admin does it. |
| D2 | Q2: how far back can an employee date their own leave? | **7 days** (setting `Leave.MaxBackdateDays`, 0–31). HR's create-for-employee: any date inside ±1 year. |
| D3 | AUTH-3: grace window after a rotation | **10 s**, 401 `Auth.TokenRotated` with no revoke. The web re-reads storage and retries once. |
| D4 | L-1: an hourly permission on a vacation day | **Refused** (409). |
| D5 | E-4: deactivating a department with active employees | **Refused** (409 `Department.HasMembers`). |
| D6 | AUTH-2: should restarts put back removed role permissions? | **No.** Seed once; Admin is still re-asserted, with a log line. |
| D7 | AUTH-5: token size | **Measure only.** Change the claims to a `perm_v` version plus a server lookup only if the Admin token is over 6 KB. |
| D8 | E-14: a manager who is terminated or suspended | **Clear `ManagerId`** automatically, with an audit row. |

---

## 4. Fix plan: sessions

Branch `hr-review-fixes` from `origin/master`. One commit per session, `HRX-<n>: …`, pushed after each. Proofs go in `scripts/kproof/proofs/hrx<n>.mjs`, registered in `run.mjs`.

| Session | Scope | Migration |
|---|---|---|
| **HRX-0** | Re-verify every ID above on `origin/master` (Confirmed / Already fixed / Not reproducible). Read `src/Api/TokenSessionRevalidation.cs` (AUTH-6). Measure the Admin token (AUTH-5). Grep for consumers of `EmployeeStatusChanged`. Write the table to PROGRESS `## HRX-0`. **Stop for "go" and D1–D8.** | none |
| **HRX-1: privilege and sessions** | HR-2/A-1, HR-1, AUTH-1, AUTH-3, AUTH-4, AUTH-2, AUTH-6, A-2, A-3, A-4, A-5, A-6, A-7 | none (an advisory lock and SQL increments only) |
| **HRX-2: employees and organisation** | E-1, E-2, E-3, E-4, E-5, E-6, E-7, E-8, E-9, E-10, E-11, E-12, E-13, E-14 | `HRX2LookupNameUnique` (two unique indexes, with an N10 duplicate check first) |
| **HRX-3: leaves** | Q2/D2 (new setting), L-1, L-2, L-3, L-4, L-5, L-6, L-7 | none expected (the setting is seeded) |
| **HRX-4: localization and cleanup** | RES-1, A-8, AUTH-5 (only under D7), the CLAUDE.md `## HR review fixes (HRX)` section, draft PR | none |

### Required proofs (attempt the forbidden thing)

- **HRX-1:**
  - HR terminates, revokes, denies, resets, batches or unlocks Admin → 403, with no change in psql. HR does the same to a plain Employee → 204.
  - Two parallel revokes of the last two holders → exactly one 409.
  - 10 parallel wrong logins → `AccessFailedCount` = 10 and a lockout.
  - A refresh with a just-rotated token inside 10 s → 401 `Auth.TokenRotated`, and the other tab's session is still alive.
  - The same refresh after 10 s → every session revoked and the stamp bumped.
  - A replay after logout → 401 with no family revoke.
  - A wrong current password ×5 → locked.
  - A Manager permission removed and the API restarted → it stays removed.
  - A batch with a duplicate permission → 400.
  - A scoped `AssignPermissions` holder sees only in-scope employees in the picker.
  - A parallel double assign → one 204, one 409.
- **HRX-2:**
  - Rename `ADM` and restart → the API boots, with no extra row.
  - HR loads `/job-titles/lookup` → 200.
  - A duplicate job-title name → 409.
  - Deactivate a department with members → 409.
  - A 300-character file name → 400.
  - A rename-only PUT keeps the lookup active.
  - The same status twice → one event.
  - An update without a DOB keeps it.
  - `page=10737419` → 400.
  - A whitespace email → stored as null.
  - `EMP_2147483647` → 400.
  - Terminate a manager → the department's manager is cleared.
- **HRX-3:**
  - A self request 30 days back → 409; 3 days back → 201.
  - HR creates one 30 days back → 201.
  - An hourly permission inside an approved vacation → 409, and the reverse too.
  - A reason of 1001 characters → 400.
  - `Days=10000` → 400.
  - 9999-12-15 → 400.
  - 09:00–09:02:30 → 400.
  - Leave for a Terminated employee → 409.
  - My leaves: paged with `X-Total-Count`, and unpaged = everything.
- **HRX-4:**
  - `check-resx.mjs Hr` → 0 missing and **0 exempt**.
  - `Leave.AnnualBalanceExceeded` shows Arabic text with the numbers; with `Accept-Language: en`, the English text.

### Gates (every session)

`dotnet build -warnaserror` · `dotnet format --verify-no-changes --include <changed .cs>` · AMS0001/AMS0002 clean, no new pragma unless justified · `has-pending-model-changes` × 7 · resx check · full kproof suite green with old proofs unchanged · both money checks 0 rows · secret gate 0.

### Web follow-ups (for a later HRX-W session)

- Arabic messages for the new codes: `Auth.TokenRotated`, `Department.HasMembers`, `JobTitle.NameTaken`, `ContractType.NameTaken`, `Leave.OverlapsOtherKind`, `Leave.EmployeeNotActive`, `Leave.OutsideEmployment`, `Leave.BackdateNotAllowed`, and `Employee.CannotManageMorePrivileged` on the six new routes.
- `Auth.TokenRotated` → re-read stored tokens and retry once (pairs with WEB-1).
- A-7: the override screens must handle 403 where they handled 409.
- The job-title and contract-type pickers switch to the new `/lookup` routes.
- Leave list pager (WEBF-5) and my-leaves paging.
- Show the new `Leave.MaxBackdateDays` setting in the leave policy screen.
