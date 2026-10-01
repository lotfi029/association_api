# API review — per-module details (appendix to API-BUSINESS-CODE-REVIEW.md)

Static review of `association_api` master `3e8ae30` (partial snapshot — see the main review's "Snapshot limits"). Finding IDs here are per module; the main review prefixes them HR-, INV-, KIT-, FIN-, X-.


## Revision 2: fact-check corrections (2026-10-02)

Every claim below was re-checked against the code a second time. Line numbers in the HR section were corrected in place; the first pass had cited offsets into a concatenated dump. Where the text further down still differs from this list, **this list wins**:

- **Conformance counts:**
  - HR: 38 = 23 implemented / 11 partial / 1 missing / 2 diverge / 1 N/A.
  - Inventory: 32 = 23 implemented (one with an undocumented BR-007 exception) / 7 partial / 1 missing / 1 diverges (owner-documented, CLAUDE.md:1882-1891).
  - Kitchen: 39 = 32 implemented / 3 partial (#6, #33, #34) / 1 diverges (#19) / 1 removed by the owner (#24) / 2 unverifiable (#25, #36). §4 lists 7 unverifiable sub-rules.
  - Finance: 23 = 12 implemented / 7 partial (#11 plus six where the handler is unverifiable) / 1 missing / 1 diverges / 2 unverifiable.
- **HR-H3:** applies to holders of the Employee role, or of a Cancel override, not to an employee with no role. The rule is at `EmployeeContext.cs:57-59`.
- **HR-M2:** Admin loses `Identity.Roles.View/Update/Delete/AssignPermissions`, but not `Roles.Create`. Another HR user can reset the deny.
- **HR-M5:** don't set `RequireUniqueEmail=true` (corrected inline).
- **HR-L2:** only Explain's missing implication expansion is disclosed (CLAUDE.md:1776-1784). The missing deny expansion in both endpoints is not.
- **HR-L7:** the `EMP_####` username applies only to employees without an email; otherwise the username is the email's local part.
- **G6 (B2):** documented only for role-permission edits and override grants (CLAUDE.md H4/H5). H1/H2 extend it; they don't restore a broken rule.
- **INV-F1 fix:** block the cancel on a Confirmed return **or a Draft return with lines**, and ship it with F6 (a Draft return can't be cancelled today, `CancelReturn.cs:47`).
- **INV-F8:** defence in depth only; the F1 checks close the interleave.
- **INV-F12:** a convention change, not a defect. Parameterized codes have no resx by the LEAVE-2 rule (CLAUDE.md:730-738, :1896). Convert them to `Error.Args` templates, and Kitchen's two with them.
- **KIT-M1/M2:** reject with 409, never demote (S1). Expired lots stay freely writable-off (corrected inline).
- **KIT-L7:** the KW plan kept `generate-orders` for compatibility, so record the fix as a KW correction.
- **New KIT-L8:** `RemoveKitchenStaff.cs:37` hard-deletes and isn't a recorded BR-007 exception (conformance #39); same gap as INV-F14's warehouse keepers.
- **X-M3:** `Stock` isn't auditable by design, so `StockEngine` is removed from the finding (corrected inline).
- **FIN-F1:** the adjustment can be cleared by ticking it by hand; the bug is that it's never cleared automatically.
- **FIN-F6:** LOW, as here, not MEDIUM.
- **B7:** deferred from N3 to N4.
- **B11 source:** the SE-A2 R1 / FIX-1 A4 free-stock rule.
- **MapDelete:** 20 routes verifiable; the Finance attachment delete isn't in the snapshot.
- **Duplicate:** HR-L9 and X-M4 are the same issue, counted once in distinct totals.

---

## HR module review (Hr + Identity)

Static review only, no build or run. Snapshot: `/home/claude/apisrc` (master 3e8ae30). No `src/Modules/Hr/**` file is in
`STALE-FILES.txt`. The BuildingBlocks / BuildingBlocks.Web files this review touches *are* listed there (resx,
`PermissionAuthorizationHandler`, `FileSignatures`, `AuditRedaction`). Findings that rest on those files are tagged
**(stale snapshot — confirm)**.

Sources used: `HR-IDENTITY-MODULE-PLAN.md` (all of it), the HR sections of `CLAUDE.md` (H1-H17, SEC-1/2, LEAVE-2,
FIX-1..9, B1, B1.1), and `PROGRESS.md` (LEAVE-2, "Open questions raised for the owner", B1.1-3). All paths below are
relative to `src/Modules/Hr/` unless they start with `src/`.

Totals: **3 HIGH, 7 MEDIUM, 10 LOW**, no CRITICAL.

---

### 1. Business-rule conformance

| # | Rule (plan section) | Status | Evidence | Notes |
|---|---|---|---|---|
| 1 | One module owns HR + Identity; `Employee : IdentityUser<Guid>` (§2, §5) | Implemented | `Hr.Infrastructure/HrDbContext.cs:27-50`, `Hr.Domain/Identity/Employee.cs:31` | — |
| 2 | No registration endpoint; logins are created only through GrantAccess (§5) | Implemented | `Hr.Infrastructure/Endpoints/AuthEndpoints.cs:19-58` | The anonymous routes are only `/login` and `/refresh`. |
| 3 | Login order: lookup → lockout → password → access → status → password age (H3, FR-LOG) | Implemented | `Hr.Application/Features/Auths/Login.cs:61-148` | A locked account returns the same `InvalidCredentials` as an unknown user, and both do the dummy-hash work. I decoded the hash: 61 bytes, V3, HMACSHA512, 100k iterations. See L7 and M5. |
| 4 | Short access token (15 min) carrying `roles` + `permissions`; `exp = min(now+15, ValidUntil)` (§5, H3) | Implemented | `Hr.Infrastructure/Authentication/JwtProvider.cs:23-70`, `JwtOptions.cs:19` | Reads `DateTimeOffset.UtcNow`, not `TimeProvider` (open question 5; see L6). |
| 5 | Refresh tokens: rotation, revocation, stored as a hash only, reuse detection, xmin race (§5, SEC-1, FIX-2) | Implemented | `Hr.Application/Features/Auths/RefreshToken.cs:68-162`, `Hr.Infrastructure/Authentication/RefreshTokenIssuer.cs:21-31`, `Configurations/RefreshTokenConfiguration.cs:34` | The reuse revoke-chain is written through an isolated scope (`:85-95`). Pruning keeps revoked tokens that have not yet expired. |
| 6 | Security-stamp check on refresh **and** on every request (§5, SEC-1/A2/A3) | Implemented | `RefreshToken.cs:119-122`, `src/Api/Authentication/TokenSessionRevalidation.cs:62-115` | A database failure returns 503, not 401. |
| 7 | "A permission revocation invalidates outstanding tokens" (§5) | **Diverges** | No `UpdateSecurityStampAsync` in the Roles/Permissions handlers (the only callers are `AssignDepartmentManager.cs:45,54` and `SecurityStampInvalidationHandlers.cs:45`) | Disclosed as open question 1 (`PROGRESS.md:3393`) and still open. See M3. |
| 8 | Lockout 5 attempts / 30 min; Unlock resets it (FR-ACT-007, SEC-1/A1) | Implemented | `Hr.Infrastructure/HrModule.cs:41-42`, `Employee.cs:95`, `Login.cs:93-99`, `UnlockEmployee.cs:51-52` | — |
| 9 | Password policy read live from settings; history on self-change (FR-ACT-005, H7) | Implemented | `Auths/ChangePassword.cs:56-74`, `Employees/PasswordComplexity.cs:19-57`, `Policy/UpdatePasswordPolicy.cs` | Admin-set passwords get the complexity check only, as in the source. |
| 10 | MustChangePassword limits the token to `/change-password` (SEC-1/A4, W3) | Implemented | `TokenSessionRevalidation.cs:111-114`, `Login.cs:126-130` | Uses the live flag, not the claim. |
| 11 | Roles: 10 operations, G2 (system role), G4 (has members), G5 (no change to own roles) (H4) | Partial | `Roles/DeleteRole.cs:26-57`, `Roles/UpdateRole.cs:28-65`, `Roles/AssignRole.cs:36-39` | G5 is in place. **`AssignRole` has no G6 (cannot assign beyond own permissions) and no system-role guard.** See H1. |
| 12 | Role permission edits: G5-extension → G3 → G1/G8 → G6 (H4) | Implemented | `Roles/SetRolePermissions.cs:39-128` | — |
| 13 | Overrides: grant / deny / reset / batch with G5, G6 (grant only), G7, and G1 on deny/reset (H5) | Partial | `Permissions/GrantOverride.cs`, `DenyOverride.cs`, `ResetOverride.cs`, `ApplyOverrideBatch.cs` | The G1 check looks only at a direct deny of `Identity.Roles.AssignPermissions`; an implied deny gets past it. See M2. |
| 14 | Effective permissions: roles ∪ grants − denies, implications and denials expanded to a fixed point (§6, H5, INV-FIX-1/C4) | Implemented | `Hr.Domain/Access/PermissionEvaluator.cs:19-128`, `Access/EffectivePermissionService.cs:34-58` | — |
| 15 | Explain and permission map ("why can/can't X") | Partial | `Permissions/ExplainPermission.cs:60-78`, `Permissions/GetPermissionMap.cs:96` | Neither applies `ExpandDenials`; Explain also ignores implications. Disclosed in INV-FIX-1 and still open. See L2. |
| 16 | Manager scope: `ApplyScope` 3 branches; `ScopeGuard` returns 404, never 403; self always in scope (§6, H8, SEC-2/R1) | Partial | `Access/ScopeExtensions.cs:35-66`, `Access/ScopeGuard.cs:61-76`, `Access/EmployeeContext.cs:45-60` | Correct for `Employees.View`. It **collapses to org-wide when the scope permission is held through a non-Manager role** (for example `HR.Leaves.Cancel` through the Employee role). See H3. |
| 17 | Authorization order: route claim (403) → scope (404) → state (409) | Implemented | Every route carries `RequirePermission`, `RequireAuthorization` or `AllowAnonymous` (checked all 10 endpoint files). Handlers check scope before state. | — |
| 18 | Employee create: server-made `EMP_####`, collision retry, national-ID check, no password or access (FR-EMP-001, H11, FIX-1) | Partial | `Employees/CreateEmployee.cs:52-113` | Lookup FKs are not validated (M6). Date of birth is not derived from the national ID at create (L10). |
| 19 | Update vs UpdateIdentity (needs Update **and** UpdateIdentity) (FR-EMP-005) | Implemented | `Endpoints/EmployeeEndpoints.cs:70-76`, `UpdateEmployeeIdentity.cs:47-99` | — |
| 20 | Status transitions; leaving Active clears access; stamp bump; G1; no change to own status (FR-EMP-006/007, H12, SEC-2) | Implemented | `Employee.cs:291-340`, `ChangeEmployeeStatus.cs:55-101`, `SecurityStampInvalidationHandlers.cs:26-46` | — |
| 21 | Grant / Revoke / Reset / Unlock, scoped; G1 on revoke; no revoking own access; tokens revoked (H12, SEC-1/2) | Partial | `GrantEmployeeAccess.cs`, `RevokeEmployeeAccess.cs:41-85`, `ResetEmployeePassword.cs:47-93`, `UnlockEmployee.cs` | Nothing stops a reset or re-grant on a **more-privileged** account. See H2. |
| 22 | One department per employee; manager assignment bumps both stamps; deactivation is a flag (H10, Q2) | Partial | `Departments/AssignDepartmentManager.cs:28-58`, `SetDepartmentActive.cs` | `ManagerId` is not validated: no FK and no existence check (L3). |
| 23 | Job titles / contract types gated on borrowed `Settings.*` (H1 gap, H9) | Implemented | `Endpoints/LookupEndpoints.cs:30-88` | `NameAr` uniqueness is not checked (gap disclosed at H14). |
| 24 | Leave request is self-only; create-for-employee is scoped; always created Pending (LEAVE-2, FIX-6) | Implemented | `Leaves/RequestLeave.cs:44-63`, `CreateLeaveForEmployee.cs:53-67`, `LeaveRequest.cs:49` | Self-requests can be back-dated (open question 2). |
| 25 | **SelfApproval rule**: no approving or rejecting one's own request (FR-LVE-004) | Implemented | `Leaves/ApproveLeave.cs:51-55`, `RejectLeave.cs:41-45` | Checked whether or not the scope check passes. A request HR *created* for someone can still be approved by the same HR user, which is allowed by design. |
| 26 | Approve-time policy re-check; approving twice → 409 NotPending (C5, H16) | Partial | `ApproveLeave.cs:57-71` | Not protected against concurrent decisions (M1). |
| 27 | Cancel: own Pending only; someone else's Approved and not yet started, in scope, judged on the Cairo date (C9/C10, FIX-8) | Partial | `Leaves/CancelLeave.cs:51-101` | The scope part is broken (H3). |
| 28 | No overlaps: pre-check plus GiST EXCLUDE, catching 23P01 (C6) | Partial | `LeaveRequestCreation.cs:68-87`, `Persistence/Migrations/20260920083318_InitialHr.cs:648-665` | Bypassed with an undefined `Kind` (M4). |
| 29 | Hourly caps per request and per month; annual entitlement; unpaid has no cap (C5) | Partial | `LeavePolicyValidation.cs:39-85` | Concurrent approvals can overshoot the caps (M1). |
| 30 | Entitlement override: reason required, not on oneself, scoped (C7, R2) | Implemented | `Leaves/OverrideLeaveBalance.cs:47-92` | — |
| 31 | Balances derived live, one SQL statement, no cached column (LEAVE-2/C7) | Implemented | `Leaves/GetLeaveSummary.cs:51-106`, `GetEmployeeLeaveBalances.cs:35-86` | Not paged; acceptable at this scale. |
| 32 | Leave integration events through the outbox in the same transaction (§5, H16) | Implemented | `ApproveLeave.cs:80`, `RejectLeave.cs:54`, `CancelLeave.cs:97` | — |
| 33 | Integration events `EmployeeHired`, `EmployeeStatusChanged`, `EmployeeAccessGranted`, `EmployeeAccessRevoked` (§5: "publish them anyway") | **Missing** | `Hr.Contracts/Events/` contains only `LeaveEvents.cs` | No recorded decision in PROGRESS or CLAUDE.md (L1). |
| 34 | Files: server-disk storage, bounded read, magic bytes, scoped list and download, soft remove, attachment disposition (H13, FIX-1/3) | Implemented | `Employees/FileValidation.cs:30-79`, `UploadProfileImage.cs:67-122`, `GetEmployeeFileDownload.cs:37-55`, `Endpoints/EmployeeFileEndpoints.cs:35-108` | `FileSignatures` is in a stale snapshot file (stale snapshot — confirm). |
| 35 | National-ID parsing: 14 ASCII digits, century 2/3, valid date not in the future, known governorate, no checksum (FR-EMP-001, N0.2) | Implemented | `src/SharedKernel/EgyptianNationalId.cs:43-102` | Callers pass a UTC date, not the Cairo date (L6). |
| 36 | Arabic first: every `Error.Code` resolved through resx (§4, B3) | **Diverges** | `src/BuildingBlocks.Web/Localization/ErrorMessages.resx` | About 55 fixed-text HR codes are missing (M7) (stale snapshot — confirm). |
| 37 | BR-007: no hard deletes on business entities | Implemented | See the "Verified OK" list. | Only the documented exceptions exist. |
| 38 | Attendance, schedules, holidays, devices | N/A | Plan §1: out of scope | Correctly absent. |

---

### 2. Findings (most severe first)

| ID | Sev | Location | Defect and failure scenario | Suggested fix |
|---|---|---|---|---|
| H1 | HIGH | `Hr.Application/Features/Roles/AssignRole.cs:34-78`; `Hr.Infrastructure/Seeding/RoleClaimSeeder.cs:37`; `Endpoints/RoleEndpoints.cs:85-90` | **Anyone holding `HR.Employees.AssignRoles` can make a user Admin.** The handler checks only G5 (not on oneself) and the scope. There is no G6 ("cannot hand out more than you hold"), even though role-permission edits and overrides do enforce G6, and nothing protects the system roles. The seeded **HR** role holds every `Module=="HR"` permission, which includes `AssignRoles` and `GrantAccess`. **Scenario:** an HR user picks any employee with an email, grants that account access with a password they choose (`/access/grant`), assigns it the **Admin** role, and signs in as it. One person goes from HR to full Admin, including `Identity.Roles.AssignPermissions`. | Unless the actor holds `Identity.Roles.AssignPermissions`, reject an assignment (and a removal) of any role whose permission set is not a subset of the actor's own (`CannotGrantBeyondOwnPermissions`). Also consider requiring `AssignPermissions` for any `IsSystemRole` Admin assignment. |
| H2 | HIGH | `Employees/ResetEmployeePassword.cs:47-93`; `Employees/GrantEmployeeAccess.cs:44-95` (`SetInitialPasswordAsync` `:72-95`; the generated-password variant `:112-145` also returns the new password to the actor); `Hr.Domain/Identity/Employee.cs:350-361` | **Credential takeover of more-privileged accounts.** Reset and grant check only `HR.Employees.View` scope. They never compare the target's effective permissions with the actor's. Admin is in HR's org-wide scope, so an HR user can reset **Admin's** password to a known value and sign in as Admin. The forced change is no barrier, because they know the current password. There is a second path: calling `access/grant` on an employee who **already** has access removes and replaces the password, but `Employee.GrantAccess` returns early (`:352-355`). `MustChangePassword` is therefore not set and the actor-chosen password stays usable as is. This is a reset that skips both the `ResetPassword` permission and the forced change. | Refuse reset or grant when the target holds any effective permission the actor lacks, unless the actor holds `Identity.Roles.AssignPermissions` (the same G6 rule as overrides). Make grant return 409 `Employee.AlreadyHasAccess` when `HasSystemAccess` is already true, or route it through reset (set `MustChangePassword`, revoke refresh tokens). |
| H3 | HIGH | `Leaves/CancelLeave.cs:72-74`; `Access/ScopeExtensions.cs:54-57`; `Access/EmployeeContext.cs:57-59`; `Seeding/RoleClaimSeeder.cs:63-68` | **Cancelling someone else's leave is org-wide for every employee.** For another person's request, the handler scopes with `ApplyScope(..., HR.Leaves.Cancel)`. The Employee role holds `HR.Leaves.Cancel` so staff can cancel their own requests. `IsScopeLimitedFor` returns true only when the permission's **only** granting role is `Manager`. For a plain employee (granted by `{Employee}`), and for a manager who also has the Employee role (`{Manager, Employee}`), it returns false. `ApplyScope` then returns the **unfiltered** set. **Scenario:** any signed-in employee posts `/api/leaves/requests/{id}/cancel` with another employee's id for an approved request that has not started. It is cancelled and `LeaveCancelled` is published. This breaks FR-SCP-003 ("never act outside scope even if a direct ID is supplied"). Practical exploitation needs the leave id (UUIDv7, not guessable); department managers already see ids within their scope and can use them outside it too. | Do not scope cancel-other with a permission every employee holds. Gate the "someone else's request" branch on `HR.Leaves.Approve` (or a new `CancelOthers`), both the permission and the `ApplyScope` key. Separately, consider making `IsScopeLimitedFor` treat `{Manager, Employee}` as limited (ignore granting roles that are not elevated). |
| M1 | MEDIUM | `Configurations/LeaveRequestConfiguration.cs:15-46` (no concurrency token); `ApproveLeave.cs:43-86`, `RejectLeave.cs:33-59`, `CancelLeave.cs:53-100`; `LeavePolicyValidation.cs:51-58, 72-77` | **Leave decisions race.** `LeaveRequest` has no `xmin` or lock. (a) Approve and Reject (or Reject and an employee's own Cancel) arriving together both read `Pending`, and both save. The last write wins, the final status contradicts the first, and **both** `LeaveApproved` and `LeaveRejected` go to the outbox. (b) Approving two different requests for the same employee at the same time: each re-check sums only *Approved* rows, so both pass and the annual entitlement or monthly hours cap is exceeded. LEAVE-2's claim that deriving the totals "removes the whole class of bug" does not cover this write skew. | Add `builder.Property<uint>("xmin").IsRowVersion()` to `LeaveRequest` and map `DbUpdateConcurrencyException` to `Leave.NotPending` (409). In Approve (and Create), take `AdvisoryLock.AcquireXactAsync` keyed on `EmployeeId` before the policy re-check. |
| M2 | MEDIUM | `Permissions/DenyOverride.cs:56-64`; `ApplyOverrideBatch.cs:86-101`; `Access/AccessRails.cs:99-114,155-159`; `Hr.Domain/Access/PermissionEvaluator.cs:34` | **The G1 "last holder of AssignPermissions" rail can be bypassed.** G1 runs only when the denied permission is exactly `Identity.Roles.AssignPermissions`, and `AccessRails` subtracts only *direct* denies. `ExpandDenials` makes a deny of `Identity.Roles.View` also deny `AssignPermissions`, which implies it (`HrPermissionSource.cs:66`). **Scenario:** an HR user (who holds `HR.Employees.AssignPermissions`; G6 does not apply to denies) denies `Identity.Roles.View` on the only Admin. Admin silently loses `AssignPermissions` and all `Identity.Roles.*`, and G5 stops Admin from undoing it. | In the deny and batch paths, compute the denial expansion of the requested denies (the same `ExpandDenials`) and run G1 if it contains `AssignPermissions`. Make `AccessRails` subtract holders whose live denies expand to the permission. |
| M3 | MEDIUM | `Roles/AssignRole.cs`, `RemoveRole.cs`, `SetRolePermissions.cs`, `Permissions/*Override*.cs` (no stamp bump); `JwtOptions.cs:19` | **A permission or role revocation does not invalidate live tokens**, contrary to plan §5. A denied override, a removed role, or a narrowed role stays in effect in issued access tokens for up to `ExpiryMinutes` (15). Access revoke and status change are immediate, so the two paths are inconsistent. This is open question 1 (`PROGRESS.md:3393`), still unresolved. | Bump `SecurityStamp` for the affected users (for a role edit, its members) in these handlers. The per-request revalidation already exists, so this adds no new mechanism. |
| M4 | MEDIUM | `Leaves/RequestLeave.cs:20,59`; `CreateLeaveForEmployee.cs:18,63`; `LeaveRequestCreation.cs:68-87`; `InitialHr.cs:654,664` | **An undefined `LeaveKind` is accepted.** `Enum.TryParse<LeaveKind>("99")` succeeds and `Enum.Parse` stores 99, and there is no CHECK on `Kind`. That row skips the policy switch (`_ => Success`), the overlap pre-check (which only considers kinds 1/2/3), and **both** EXCLUDE constraints (`Kind IN (1,2)` / `= 3`), and it is invisible in the summary. **Scenario:** an employee requests `{"kind":"99", ...}` for any date range: no balance check, no overlap check, shown to the approver as "99". The same pattern (`Enum.TryParse` without an `IsDefined` check) is in `GetLeavesValidator:28-31`, `GetEmployees.cs:20`, and `ChangeEmployeeStatusValidator:21`; the last is harmless because the domain rejects the transition. | Use `BuildingBlocks.EnumInput.TryParseDefined<T>` (INV-FIX-4/M4) in every HR validator and handler. Add `CHECK ("Kind" IN (1,2,3))` and `CHECK ("Status" IN (1,2,3,4))`. |
| M5 | MEDIUM | `Hr.Infrastructure/HrModule.cs:49`; `InitialHr.cs:506-510` (non-unique `EmailIndex`); `CreateEmployee.cs:27`, `UpdateEmployee.cs:30`; `Auths/Login.cs:66` | **A duplicate email makes login return 500.** `RequireUniqueEmail=false`, the email index is not unique, and create/update never check for duplicates. Identity's EF `UserStore.FindByEmailAsync` uses `SingleOrDefaultAsync`, which throws when two rows share a `NormalizedEmail`. **Scenario:** two employees are saved with `x@org.eg`. Signing in with that email (not the username) throws `InvalidOperationException` and returns a 500, and neither can sign in by email. | Add a filtered unique index on `NormalizedEmail WHERE NormalizedEmail IS NOT NULL`, return 409 `Employee.EmailTaken` on create and update. Do **not** set `RequireUniqueEmail=true`: Identity would then require an email on every user update, and stamp bumps for employees without one would fail silently. |
| M6 | MEDIUM | `Employees/CreateEmployee.cs:22-24,77`; `UpdateEmployee.cs:25-27,86,95-96`; `src/Api/GlobalExceptionHandler.cs:46,73` | **Lookup FKs are not validated on create or update.** A non-existent `DepartmentId`, `JobTitleId` or `ContractTypeId` raises 23503. The handlers catch only 23505, and `GlobalExceptionHandler` maps 23503 to **500**. Inactive departments, job titles and contract types are accepted silently. | Before saving, check that each referenced row exists **and** is active, and return 404/409 lookup errors. Optionally map 23503 to 409 in `GlobalExceptionHandler`. |
| M7 | MEDIUM | `src/BuildingBlocks.Web/Localization/ErrorMessages.resx` and `.en.resx` **(stale snapshot — confirm)** | **About 55 fixed-text HR error codes have no resx entry**, so users see English `Description`s, which breaks the Arabic-first rule. Examples: `Auth.InvalidCredentials`, `Auth.AccessRevoked`, `Auth.InvalidRefreshToken`, `Employee.NotFound`, `Employee.LastAssignPermissionsHolder`, `Employee.ExtensionNotAllowed`, every `Role.*` (`NotFound`, `CannotModifyOwnRoles`, `CannotGrantBeyondOwnPermissions`, `AdminMustKeepAssignPermissions`, …), every `Permission.*`, `Department.NotFound`, `JobTitle.NotFound`, `ContractType.NotFound`, `Password.Requires*`. Disclosed at INV-FIX-5 and B1.1-3 and still open. | Add ar + en entries for every fixed-text code. Leave the parameterized ones (`PasswordTooShort`, `IllegalStatusTransition`, `*Failed`, `CodeTaken`) out, per the LEAVE-2 convention. |
| L1 | LOW | `Hr.Contracts/Events/` (only `LeaveEvents.cs`) | Plan §5's `EmployeeHired`, `EmployeeStatusChanged`, `EmployeeAccessGranted` and `EmployeeAccessRevoked` integration events are never published, and no decision is recorded. The plan says to emit them now because retrofitting later is "far more painful". | Enqueue them through `db.Outbox()` in Create, ChangeStatus, Grant and Revoke, or record the decision. |
| L2 | LOW | `Permissions/ExplainPermission.cs:60-78`; `GetPermissionMap.cs:96` | Explain and the map disagree with `PermissionEvaluator`. Neither expands denials (a denied `View` still shows `Update` as granted), and Explain ignores implications. Disclosed at INV-FIX-1 and still open. | Compute `isGranted` from `PermissionEvaluator.Evaluate`'s set, and keep the role/override provenance only for the explanation key. |
| L3 | LOW | `Departments/AssignDepartmentManager.cs:36-37`; `Configurations/DepartmentConfiguration.cs:26-27` | `ManagerId` is a bare Guid with no FK and no existence or active check. A wrong id or a terminated employee is stored, and the stamp bump is skipped silently. | Check that the employee exists and is Active (409 otherwise), or add an FK. |
| L4 | LOW | `Hr.Domain/LeaveRequest.cs:108-114`; `Configurations/LeaveRequestConfiguration.cs:31`; leave validators | Dates are not bounded. An unpaid request longer than 9,999 days overflows `numeric(5,1)` (22003), which returns **500**. `default(DateOnly)` is accepted. Self-service requests can be back-dated (open question 2). | Validate `StartDate`/`EndDate` as not empty, cap the span (for example 366 days), and decide the back-dating rule for `RequestLeave`. |
| L5 | LOW | `Seeding/AdminSeeder.cs:37-81` | The seeder is not atomic and never repairs. `CreateAsync`, then `GrantAccess` plus save, then `AddToRoleAsync` (its result is ignored). If the last step fails, the next boot sees `EMP-0001` and returns: an Admin with no role, and possibly no `AssignPermissions` holder anywhere. It also uses `DateTime.UtcNow` / `DateTimeOffset.UtcNow` (`:66,78`). | Check every `IdentityResult`. On each boot, make sure EMP-0001 is in the Admin role. Use `TimeProvider`. |
| L6 | LOW | `CreateEmployee.cs:54`; `UpdateEmployeeIdentity.cs:65`; `Authentication/JwtProvider.cs:28` | Clock rule. The national-ID "today" is a UTC date, not `OrganizationCalendar.Today`, so a Cairo-born-today ID is rejected for 2-3 hours each night. `JwtProvider` reads `DateTimeOffset.UtcNow` (open question 5), so the `ValidUntil` clamp cannot be tested with a fake clock. | Use `OrganizationCalendar.Today(timeProvider)` and inject `TimeProvider` into `JwtProvider`. |
| L7 | LOW | `Auths/Login.cs:90`; `Employee.cs:223-228` | Timing oracle. For an employee with no password hash (never granted access), `CheckPasswordAsync` returns without any PBKDF2 work. Those accounts' usernames are the sequential `EMP_####`, so response time reveals which employee numbers exist. | When `PasswordHash` is null, run the dummy-hash verification before failing. |
| L8 | LOW | `Employees/GetEmployees.cs:42-46,77` | The search is not escaped for LIKE (`%`/`_` match everything; B1's `LikePattern` exists). Ordering by `FirstNameAr, LastNameAr` has no unique tie-breaker, so paging is unstable (the M5 lesson). | Use `LikePattern.Contains` with `EscapeChar`, and add `.ThenBy(e => e.Id)`. |
| L9 | LOW | `src/Api/DI.cs:123-131`; `Program.cs:63` | The `HrAuth` limiter is partitioned on `RemoteIpAddress`, and there is no `UseForwardedHeaders`. Behind a reverse proxy, every user shares one 10-per-minute bucket, so a handful of failed logins blocks everyone's login and refresh. | Configure `ForwardedHeadersOptions` with known proxies, or partition on the forwarded client IP. |
| L10 | LOW | `Employees/CreateEmployee.cs:55,65-68` vs `Employee.cs:247-249` | Date of birth is documented as "auto-filled from NationalId", but create discards the parsed value and stores `command.DateOfBirth` (often null). Only `UpdateIdentity` derives it. | Use the parsed `info.DateOfBirth` when the command's `DateOfBirth` is null. |

---

### 3. Verified OK (short list)

- **Endpoint gates:** every HR route (10 endpoint files) has `RequirePermission`, `RequireAuthorization` or `AllowAnonymous`. Only `/login` and `/refresh` are anonymous. `UpdateIdentity` stacks two permissions, and stacked `RequirePermission` means both are required (stale snapshot — confirm `PermissionAuthorizationHandler`).
- **Scope checks:** every employee-targeted command and query calls `ScopeGuard.EnsureInScopeAsync` or `ApplyScope` (35 handler files). An out-of-scope id returns 404, never 403. The self short-circuit sits only in `ScopeGuard`, and self-only operations carry explicit G5 / self-lockout checks (`AssignRole`, `RemoveRole`, overrides, entitlement, revoke, status).
- **Refresh tokens:** stored as SHA-256 hashes only. Rotation is protected by `xmin` (the loser gets 401). Reuse detection revokes every active token through an isolated scope. Password change, reset and revoke revoke active tokens explicitly.
- **Per-request revalidation:** the stamp is checked on every request, with 503 (not 401) on a database failure. Status change and access revoke bump the stamp through domain-event handlers in the same transaction.
- **Lockout:** lockout is enabled for factory-created employees. The failed-attempt counter is saved through an isolated scope, so the decorator's rollback does not undo it. A locked account is indistinguishable from an unknown user.
- **Access rails:** G3 (Admin keeps `AssignPermissions`) and G1 on role-membership removal, role-permission change, revoke and status change are in place. They are defeated only by M2's implied deny.
- **BR-007:** the only hard deletes are the documented exceptions: `DeleteRole` (AspNetRoles), replacing role claims, override reset and batch reset, refresh-token pruning (expired rows only), temp-file cleanup, and the one-time costing cleanup seeder.
- **Leave overlap:** GiST EXCLUDE constraints back the pre-check, and `23P01` is caught by constraint name.
- **Summary queries:** the leave summary is one statement with correlated subqueries (no N+1). The department list batch-loads manager names.
- **Uploads:** the body is read through `BoundedStreamReader` before the handler. The magic-byte check is server-side, and the content type is set by the server. Removal is soft. Download is scoped and served as an attachment (stale snapshot — confirm `FileSignatures`).
- **AMS0002 suppressions:** 5 handler-class (`CreateEmployee`, `GetMyProfile`, `GetMyLeaves`, `ChangePassword`, `RevokeToken`) and 6 non-handler (`AccessRails` ×5 per method, `EffectivePermissionService`, `TokenSessionValidator`, `LeavePolicyValidation`, `LeaveRequestCreation`, `LeaveDirectory`). Every one has a written justification and is per-method or per-class, as CLAUDE.md lists them.
- **Audit:** `Employee` is `IAuditable`, and `PasswordHash`, `SecurityStamp` and `*Token*` are redacted (stale snapshot — confirm `AuditRedaction`).
- **National-ID parser:** accepts ASCII digits only (Arabic-Indic digits are rejected), checks the century digit, the date validity and that it is not in the future, and the governorate whitelist. It deliberately does not enforce a checksum.
- **Settings parsing:** policy settings are parsed with the invariant culture everywhere (FIX-9 and its follow-up).

---

## Inventory / Suppliers / Beneficiaries: static review

**Scope:** `src/Modules/Inventory/**`, `src/Modules/Suppliers/**`, `src/Modules/Beneficiaries/**`. Shared helpers they call (`BuildingBlocks/Allocation/BatchAllocator.cs`, `DomainEventDispatchDecorator`, the resx) were read where a rule depends on them.

**Method:** a read-only static review. Nothing was built or run. Every finding below was checked against the code at the cited line.

**Snapshot caveat:** per `STALE-FILES.txt`, these files come from an older commit (16a47ef / 1206103):
- all of `Inventory.Infrastructure/**`, which covers StockEngine, StockTransactionWriter, BatchResolver, ReturnableBatchResolver, the Access/* scope code, Endpoints/*, migrations and DocumentNumbering;
- all of `Suppliers.Application/**` and `Suppliers.Contracts/**`;
- `Inventory.Application/Features/Distribution/GetDistributionSources.cs` and `Inventory.Application/Features/Purchasing/PurchaseOrders.cs`;
- `BuildingBlocks/Allocation/BatchAllocator.cs` and `BuildingBlocks.Web/Localization/ErrorMessages*.resx`.

Findings whose primary evidence is in one of these files are tagged **(stale snapshot — confirm)**.

**Rules sources:** `docs/INVENTORY-MODULE-PLAN.md`, `docs/DIST-BY-SOURCE-PLAN.md`, `docs/KITCHEN-SEPARATION-PLAN.md`, `docs/COMPLETION-PLAN.md`, the CLAUDE.md N/INV-FIX/KS sections, and the PROGRESS N7 entry.

---

### 1. Business-logic conformance

| # | Rule | Status | Evidence | Notes |
|---|---|---|---|---|
| 1 | Stock ledger immutable (REVOKE + BEFORE UPDATE/DELETE trigger; TRUNCATE guard) | Implemented | `Inventory.Infrastructure/Persistence/Migrations/20260922100016_InitialInv.cs:1280-1305`; `20260924003545_INVFIX5…cs:141-156`; reversals only via `StockTransactionWriter.Reverse` (`StockTransactionWriter.cs:43-52`) | (stale snapshot — confirm). The code never updates or deletes a `StockTransaction`. |
| 2 | Conditional decrement `WHERE qty >= q` + `CHECK (qty >= 0)` + validating read (3 backstops) | Implemented | `StockEngine.cs:39-53` (ExecuteUpdate with `s.Quantity >= quantity`); `InitialInv.cs:714` `CK_Stock_Quantity`; validating reads e.g. `ConfirmDistribution.cs:194-218` | (stale snapshot — confirm). Every decrement path checks the bool and returns a failure, and the decorator rolls back (`DomainEventDispatchDecorator` rollback on `!IsSuccess`). |
| 3 | Increment as atomic upsert (`INSERT … ON CONFLICT`) | Implemented | `StockEngine.cs:62-78` | (stale snapshot — confirm) |
| 4 | FEFO BatchAllocator: pure; expired skipped; earliest-receipt tie-break; split; shortfall named | Implemented | `BuildingBlocks/Allocation/BatchAllocator.cs:41-72` | (stale snapshot — confirm). The tie-break uses `ProductBatch.CreatedAtUtc` as "received on" at every call site (e.g. `AddDistributionItem.cs:135`); this is fine because the batch is created at first receipt. |
| 5 | Implicit "(none)" batch for untracked products, per (product, supplier, unit value) | Implemented | `BatchResolver.cs:25-84` (savepoint + 23505 retry) | (stale snapshot — confirm) |
| 6 | Warehouse scope: no self fallback; out-of-scope → NotFound, never Forbidden | Implemented | `WarehouseContext.cs:19-25,62-73`; `WarehouseScopeGuard.cs:32-41,49-61`; `WarehouseScopeExtensions.cs` (all overloads) | (stale snapshot — confirm). `HasAllWarehouses` has no `IsScopeLimitedFor` half, which is documented in CLAUDE.md:994-1003. The S7 "403 ManagedFromOtherModule" is an intended, documented exception for kitchen stores. |
| 7 | Transfer visible if source OR destination is in scope | Implemented | `WarehouseScopeExtensions.cs:48-53`; `GetTransfers.cs:59-63` | Writes are split correctly: source for create/dispatch/cancel, destination for receive. |
| 8 | Optional `warehouseId`/`supplierId` on every list/report, narrowing within scope | Partial | `WarehouseScopeExtensions.cs` filters; used in `GetStock`, `GetBatches`, receipts, transfers, adjustments, returns and most reports | There is no `supplierId` on `GetKitchenIssues`, `GetKitchenReturnReceipts`, the low-stock report, needs-fulfilment or batch-trace. `GetBeneficiaryAssistanceReport` and `GetBatchTraceability` are deliberately org-wide (justified AMS0002 pragmas), so their `warehouseId` filter is not intersected with scope. That is documented, but it departs from "never around" scope. |
| 9 | Contribution kinds: data-driven routing; receipt requires a kind; a non-routing kind is rejected | Implemented | `CreateStockReceipt.cs:57-73`, `UpdateStockReceiptHeader.cs:73-90`, `ConfirmStockReceipt.cs:65-74` | |
| 10 | Receipt confirm in one tx: batches + stock + 1 txn per line/batch + `StockReceived` on the outbox in the same tx | Implemented | `ConfirmStockReceipt.cs:92-141` | The outbox is enqueued before the single `SaveChangesAsync`, inside the decorator tx. |
| 11 | Receipt cancel: permission, mandatory reason, full qty still present, reversing txns | Implemented | `CancelStockReceipt.cs:20-24` (reason), `:270-301` (presence check + conditional decrement + `Reverse`) | Endpoint gate `Receipts.Cancel` OR `Kitchen.Store.Operate` (`ReceivingEndpoints.cs:86`, stale) — see F3. |
| 12 | Distribution: 9 FR-DST-004 validations, each with its own code | Implemented | `ConfirmDistribution.cs:81-297` (beneficiary active, product active, warehouse active, stock, expiry, date, proof, entitlement, need ownership) | |
| 13 | Entitlement = cumulative quantity per period; override needs permission + reason + `DistributionEntitlementOverridden` in the same tx | Partial | `ConfirmDistribution.cs:234-297, 315-323` | Correct for lines carrying a `NeedId`. A line with no `NeedId` bypasses the guard entirely — see F4. |
| 14 | `Batches.OverrideAllocation` "likewise" (reason + event) | Diverges (documented) | `AddDistributionItem.cs:103-128`; PROGRESS.md:4133 (`BatchAllocationOverridden` deferred, D3) | The permission is checked. There is no reason and no event, and the owner deferred both (D3). |
| 15 | Inactive beneficiary blocks new distributions | Partial | Blocked at confirm (`ConfirmDistribution.cs:88-91`); create/update-header check existence only (`CreateDistribution.cs:61-64`) | The PROGRESS DS proof table records this as intended ("check lives at CONFIRM"). |
| 16 | Need overlap rejection (same beneficiary + product, Active, overlapping dates) | Implemented (racy) | `CreateNeed.cs:59-63, 83-95`; `UpdateNeed.cs:44-49` | A check-then-insert with no lock or exclusion constraint — see F9. |
| 17 | NeedDueEvaluator: Calendar vs Rolling; counts Confirmed only; no carry-over | Implemented | `Inventory.Domain/Beneficiaries/NeedDueEvaluator.cs:29-105`; history filtered to Confirmed at `ConfirmDistribution.cs:256-260` | |
| 18 | NID structural check is a WARNING; DOB derived; re-derived only if derived or absent; parse failure changes nothing | Partial | `Beneficiary.cs:59-125` | The derivation rules are correct. The "warning" is never returned to the client: `POST /api/beneficiaries` returns only `{id}` (`BeneficiaryEndpoints.cs:38-43`), so the user is never told the id is malformed. |
| 19 | Two-step transfer; batch identity kept; discrepancy needs a reason; Transit Loss against SOURCE | Implemented | `DispatchTransfer.cs:58-71`; `ReceiveTransfer.cs:112-176` (`transitLoss` on `transfer.SourceWarehouseId`, `:162`) | |
| 20 | Returns: from beneficiary ≤ distributed; to supplier ≤ available (same-supplier batches) | Partial | `ReturnItems.cs:64-121, 123-165`; `ConfirmReturn.cs:57-91` | The bounds hold, but they ignore the source distribution's status and the beneficiary-wide cap is looser than the per-distribution one — see F1. |
| 21 | Adjustments: fixed reason set; `Other` needs text; threshold second confirmer; no self-confirm above threshold | Implemented | `CreateAdjustment.cs:19-27, 51-54`; `ConfirmAdjustment.cs:79-85` | TransitLoss cannot be picked by hand. Threshold 0 = off, a documented decision. |
| 22 | One preferred supplier per product; setting a second clears the first in the same tx | Implemented | `SetPreferredSupplier.cs:42-47` (stale); partial unique index `SupplierProductConfiguration.cs:33` | (stale snapshot — confirm) — see F11 for the inactive-link edge case. |
| 23 | UoM `allows_fractions`: non-integer quantity rejected for a non-fraction unit | Partial | Enforced only in receipts (`StockReceiptItems.cs:70-75,159-164`), distributions (`AddDistributionItem.cs:68-76`) and kitchen issues (`AddKitchenIssueItem.cs:64-69`) | Missing for transfers, transfer receive, returns, adjustments and PO lines — see F5. |
| 24 | Product unit immutable once any stock transaction exists | Missing | `UpdateProduct.cs:51`, `Product.cs:46-55`; deferral recorded at CLAUDE.md:1087 and PROGRESS.md:3714 ("N4 is where…") but never done | See F2. |
| 25 | Document numbers: one PG sequence per type, `nextval` in the same tx, gaps OK | Implemented | `DocumentNumbering.cs:24-43` (stale); sequences `InitialInv.cs:1318-1324`, `KIT1…cs:247`, `KSPurchaseOrders.cs:15`; BEN moved to `ben` (`InitialBen.cs:32`, `Beneficiaries.Infrastructure/DocumentNumbering.cs:34`) | |
| 26 | Proof required when `Inventory.RequireDistributionProof` = true; proof frozen after confirm | Implemented | `ConfirmDistribution.cs:116-120`; `DistributionProof.cs` Draft-only upload and remove (`:58, :138`) | Extension-only validation with no magic-byte check, a documented choice (PROGRESS N7). |
| 27 | BR-007: no hard deletes on business entities | Implemented with exceptions | Draft-line deletes (documented exceptions); proof metadata soft-removed; supplier unlink soft | `RemoveWarehouseKeeper.cs:39` hard-deletes the keeper assignment and is not in CLAUDE.md's exception list — see F14. |
| 28 | DS-A distribution by source (Any / Supplier / Association), validators, 409 codes, header change re-allocates | Implemented | `DistributionSourceFilter.cs`, `DistributionSourceRules.cs`, `CreateDistribution.cs:26-34`, `AddDistributionItem.cs:103-148`, `DistributionReallocator.cs:41-107`, `UpdateDistributionHeader.cs:94-113` | The `sources` and `available-stock` reads include expired batches — see F10. |
| 29 | KS: kitchen stores excluded from main lists by default; distributions refuse a kitchen store; S7 managed-from rule | Implemented | `WarehouseScopeExtensions.cs` kind overloads; `CreateDistribution.cs:54-57`; `UpdateDistributionHeader.cs:80-82`; `WarehouseScopeGuard.cs:43-68` | (stale snapshot — confirm). The S8 "OR kitchen permission" gate is not bound to kitchen stores — see F3. |
| 30 | Outbox enqueued in the same tx as the state change | Implemented | Receipt confirm/cancel, distribution override, kitchen issue, PO receive/cancel all enqueue before the one `SaveChangesAsync` under `DomainEventDispatchDecorator` | |
| 31 | Every error code has ar/en resx | Partial | 5 parameterized codes have no resx key: `Distribution.EntitlementExceeded`, `Distribution.InsufficientStockForReallocation`, `KitchenIssue.InsufficientStockForReallocation`, `Adjustment.DuplicateLine`, `Adjustment.StockChangedSinceCount` | See F12. (stale snapshot — confirm; the resx is from 1206103) |
| 32 | 13 reports paged / AsNoTracking / scoped; export gated | Implemented | `PagingRules` validators across `Reports/*.cs`; `ReportEndpoints.cs` export check (stale) | The non-report lists are unpaged — see F7. |

---

### 2. Findings (most severe first)

### F1 — HIGH — A distribution can be cancelled after goods were returned against it (or a return confirmed against a cancelled distribution), creating phantom stock

- **Where:**
  - `Inventory.Application/Features/Distribution/CancelDistribution.cs:47-65`: re-increments every original Distribution transaction unconditionally and never looks at returns.
  - `Inventory.Application/Features/Returns/ConfirmReturn.cs:57-91, 96`: locks the source distribution row (`:65`) but never reads its `Status`. The cap at `:71-82` is beneficiary-wide (all Confirmed distributions and returns of that product), not per source distribution.
  - `ReturnableBatchResolver.cs:22-26` (stale): counts the source distribution's items whatever its status.
  - The N7 rationale in PROGRESS.md ("a distribution's own goods leave the warehouse with nothing downstream in this module able to consume them") stopped being true once N8 added FromBeneficiary returns.
- **Failure scenario A** (one Storekeeper; the role holds `Returns.*` and `Distributions.Cancel`):
  1. Confirm DST-1: 10 units of P from batch B (stock 10 → 0).
  2. Create RET-1 FromBeneficiary with source DST-1, add 10, and confirm (B: 0 → 10).
  3. Cancel DST-1: `CancelDistribution` increments B by another 10 (10 → 20).

  The physical stock is 10 but the system shows 20, and both ledger rows look legitimate.
- **Failure scenario B:**
  1. Create a draft RET-1 against DST-1.
  2. Cancel DST-1 (stock is restored).
  3. Confirm RET-1. If the beneficiary has any other Confirmed distribution of P with at least 10 units, the beneficiary-wide cap passes and B gets +10 phantom units.
- **Fix:**
  - In `CancelDistributionHandler`, take the same `FOR UPDATE` lock on the distribution row, then reject with a new 409 `Distribution.HasReturns` when any FromBeneficiary return whose `SourceDistributionId` is this distribution is Draft or Confirmed. Alternatively, reverse only `issued − confirmed-returned` per batch.
  - In `ConfirmReturnHandler`, after the lock, require the source distribution's `Status == Confirmed`. Then re-check per batch against `ReturnableBatchResolver`, restricted to Confirmed returns plus this return's own lines, instead of the beneficiary-wide sum.
  - Add resx entries for any new codes.

### F2 — MEDIUM — Product unit of measure (and a unit's `AllowsFractions`) can be changed after stock exists

- **Where:**
  - `Inventory.Application/Features/Products/UpdateProduct.cs:51` → `Product.Update` (`Inventory.Domain/Products/Product.cs:46-55`) assigns `UnitOfMeasureId` unconditionally.
  - `Units/UpdateUnitOfMeasure.cs:33` flips `AllowsFractions` with no check.
  - The plan's N3 rule was explicitly deferred to N4 (CLAUDE.md:1087, PROGRESS.md:3714) and never implemented.
- **Failure scenario:**
  - Rice is stocked as 500 "kg" across ledger rows, distributions and needs. A manager edits the product to unit "carton". Every historical quantity, open need entitlement and report is silently re-denominated (500 kg becomes 500 cartons), with no warning and no way back.
  - Similarly, setting `AllowsFractions=false` on "kg" while 12.5 kg is on hand leaves stock that can never be distributed whole: FR-UOM-002 rejects 12.5, and 12 leaves 0.5 stuck.
- **Fix:**
  - In `UpdateProductHandler`, when `UnitOfMeasureId` changes and `db.StockTransactions.AnyAsync(t => t.ProductId == id)` is true, return 409 `Product.UnitLocked` (with resx).
  - In `UpdateUnitOfMeasureHandler`, reject `AllowsFractions` true→false while any `Stock` row of a product using that unit has a non-integer quantity, or while any product using it has transactions.

### F3 — MEDIUM — The S8 "inventory permission OR kitchen-store permission" gate is not bound to kitchen stores: `Kitchen.Store.Operate` unlocks inventory-only actions on MAIN warehouses (stale snapshot — confirm)

- **Where:**
  - `Inventory.Infrastructure/Endpoints/AdjustmentEndpoints.cs:43,50,57,64` (create, items, confirm), `ReceivingEndpoints.cs:41-86` (incl. confirm `:79`, cancel `:86`), `KitchenIssueEndpoints.cs:44-66`, `TransferEndpoints.cs:71`, `PurchaseOrderEndpoints.cs:45-95`: all use `RequireAnyPermission(Inventory.X, Kitchen.Store.Operate)`.
  - The handler-side guard `WarehouseScopeGuard.EnsureWarehouseWritableAsync` (`WarehouseScopeGuard.cs:52-55`) returns Success for any **main** warehouse the caller keeps (or `Warehouses.OperateAll`) without re-checking the inventory permission.
  - CLAUDE.md:3082 assumes "the warehouse guard still does the real restriction"; for main warehouses it does not.
- **Failure scenario:**
  - The Storekeeper role is designed with "no adjustments" (FR-PER-INV-003, `InventoryRoleSeeder.cs:296-336`).
  - A storekeeper of main warehouse W who is also granted `Kitchen.Store.Operate`, for example because they run the kitchen store in mode Kitchen, can still `POST /api/inventory/adjustments` on W and `PUT …/confirm` it. The endpoint passes via the kitchen permission, and the guard passes because they keep W. That creates or destroys stock with no `Adjustments.*` grant.
  - The same applies to a KitchenManager who is assigned as keeper of any main warehouse: they get receipt confirm/cancel, adjustment confirm and kitchen-issue confirm there.
- **Fix:**
  - Pass the required inventory permission into the guard, e.g. `EnsureWarehouseWritableAsync(db, ctx, id, InventoryPermissions.Adjustments.Confirm, ct)`.
  - When the warehouse is **main** (or the caller is on the inventory side of a kitchen store), require `currentUser.HasPermission(thatPermission)`, and return 403/404 per convention otherwise.
  - Accept `Kitchen.Store.Operate` alone only on the kitchen side of a kitchen store.

### F4 — MEDIUM — Entitlement guard (and the OverrideEntitlement permission) is bypassed by omitting `NeedId`

- **Where:**
  - `AddDistributionItem.cs:78` (`NeedId` optional).
  - `ConfirmDistribution.cs:139, 161, 234`: every need/entitlement step filters `items.Where(i => i.NeedId is not null)`.
  - The history query `:256-260` also counts only need-tagged lines, so un-tagged distributions never consume entitlement.
- **Failure scenario:**
  - Beneficiary X has an Active Monthly need of 10 units of P, and 10 were already issued this month.
  - A Storekeeper (no `OverrideEntitlement`) adds 50 units of P with no `NeedId` and confirms. The result is 200, with no reason, no `DistributionEntitlementOverridden` event and no `EntitlementOverrideReason`.
  - The plan's guard ("bounds cumulative quantity per period", override needs permission + reason) is therefore advisory.
- **Fix:**
  - At confirm, for every line without a `NeedId`, look up the beneficiary's Active need(s) for that product covering `DistributionDate` (`IBeneficiaryNeedReader`). Either attach the line to that need, or fold its quantity into that need's group before the guard runs.
  - Count un-tagged confirmed lines of that (beneficiary, product) in the history too. If ad-hoc distributions outside needs are intended, still apply the guard whenever an Active need for the product exists.

### F5 — MEDIUM — FR-UOM-002 (no fractional quantity for non-fraction units) is enforced only on 3 of 8 write paths

- **Where:**
  - Missing the `AllowsFractions` check:
    - `Transfers/TransferItems.cs:23` (add line);
    - `Transfers/ReceiveTransfer.cs:35, 112` (received quantity);
    - `Returns/ReturnItems.cs:24` (both directions);
    - `Adjustments/AdjustmentItems.cs:24` (`CountedQuantity`);
    - `Purchasing/PurchaseOrders.cs:280,333` (stale).
  - It is present only in `StockReceiptItems.cs:70-75`, `AddDistributionItem.cs:68-76` and `AddKitchenIssueItem.cs:64-69`.
- **Failure scenario:**
  - Transfer 2.5 "piece" of a non-fraction product, receive 4.5 of 5 dispatched cartons, or count 9.7 cartons in an adjustment. Each produces fractional stock in an integer unit.
  - Afterwards a distribution of the whole remainder is impossible: `QuantityMustBeInteger` rejects 0.7, and 0.3 or similar is stranded forever.
- **Fix:** extract the existing check into one helper, e.g. `QuantityRules.EnsureAllowedAsync(db, productId, qty)`, and call it in all five handlers (`ReceiveTransfer` per resolved line).

### F6 — MEDIUM — Draft distributions, adjustments and returns can never be discarded; a stray draft permanently locks the warehouse's kitchen link

- **Where:**
  - `CancelDistribution.cs:47` (Confirmed only), `CancelReturn.cs:47` (Confirmed only); no cancel endpoint for adjustments at all (`AdjustmentEndpoints.cs`, stale).
  - `WarehouseKitchenLink.IsLockedAsync` (`WarehouseKitchenLink.cs:28-38`, stale) blocks relinking while any Draft distribution, adjustment or return exists.
- **Failure scenario:** a user creates a Draft adjustment on W and abandons it. From then on, `PUT /warehouses/{W}` with a new `kitchenId` returns 409 `Warehouse.KitchenLinkLocked` forever. The only way out is to confirm a bogus document, which moves stock or writes ledger rows. Abandoned drafts also clutter every list (see F7).
- **Fix:** allow Draft → Cancelled (with a reason) for distributions, returns and adjustments. These are status changes only, with no stock effect, as `CancelTransfer` and `CancelStockReceipt` already do for drafts. Keep `IsLockedAsync` as is.

### F7 — MEDIUM — Unbounded list endpoints (no paging)

- **Where:**
  - `GetDistributions.cs:49`, `GetStockReceipts.cs:43`, `GetTransfers.cs:43`, `GetAdjustments.cs:43`, `GetReturns.cs:45`;
  - `GetKitchenIssues`, `GetKitchenReturnReceipts`;
  - `GetPurchaseOrdersHandler` (`PurchaseOrders.cs:58-117`, stale; it also runs 4 correlated subqueries per row);
  - `GetBeneficiaryDistributionHistoryHandler` (`GetDistributions.cs:94-105`);
  - `GetBatchTraceabilityReportHandler` (`StockReports.cs:177-196`): an implicit "(none)" batch carries a product's entire history;
  - `GetBeneficiariesHandler` (`Beneficiaries.Application/Features/GetBeneficiaries.cs:36`);
  - `GetSuppliers`, `GetProducts`.
- **Failure scenario:** after a year of daily operation (thousands of receipts, distributions and transfers), every list page load serializes the full table. An InventoryManager (ViewAllWarehouses) gets every row in every warehouse in one response, and the batch trace of a high-volume untracked product returns tens of thousands of rows. Memory and latency grow with no bound.
- **Fix:** apply the existing `PagingRules` / `*ListPage` shape, already used by `GetStock`, `GetBatches` and `GetNeedsList`, to these handlers. Use additive contract changes, with defaults `page=0`, `pageSize=50`.

### F8 — LOW — Return/distribution concurrency is not protected even in the "correct" order

- **Where:** `CancelDistribution.cs:35-66` loads the distribution with no lock; `ConfirmReturn.cs:65` takes `FOR UPDATE`.
- **Failure scenario:** a `FOR UPDATE` row lock does not change `xmin`. A concurrent cancel waits for the return's commit, then updates successfully with its original `xmin`, so even after F1's status check is added the two can interleave.
- **Fix:** take the same `SELECT … FOR UPDATE` on the distribution row at the top of `CancelDistributionHandler` before the F1 check. (Fold into the F1 fix.)

### F9 — LOW — Need-overlap rule is check-then-insert with no serialization

- **Where:** `Beneficiaries.Application/Features/CreateNeed.cs:59-63, 83-95`; `UpdateNeed.cs:44-49`; `ResumeNeed` uses the same helper.
- **Failure scenario:** a double-submitted create (two concurrent POSTs) for the same beneficiary and product both see no overlap. Two Active, overlapping needs are inserted, which doubles the beneficiary's per-period entitlement (each need has its own `remaining`).
- **Fix:** take an advisory xact lock keyed on (beneficiaryId, productId) before `HasOverlapAsync` (the module already uses `AdvisoryLock.AcquireXactAsync`). Alternatively, add a Postgres `EXCLUDE USING gist (BeneficiaryId WITH =, ProductId WITH =, daterange(StartDate, EndDate, '[]') WITH &&) WHERE (Status = Active)`.

### F10 — LOW — DS `sources` / `available-stock` count expired batches as available

- **Where:** `GetDistributionSources.cs:42-45, 115-125` (stale) filters `Quantity > 0` only.
- **Failure scenario:**
  - Donor A's only batch of P (20 units) expired yesterday. `sources` shows "A — available 20" and the line picker offers 20.
  - Adding the line returns 409 `InsufficientStockFromSource`, because FEFO (`BatchAllocator.cs:44`) skips expired batches.
  - The override-batch options also list the expired batch, which confirm later rejects.
- **Fix:** filter `b.ExpiryDate == null || b.ExpiryDate >= OrganizationCalendar.Today(timeProvider)` in both reads, or return an `isExpired` flag and exclude those rows from the totals.

### F11 — LOW — `SetPreferredSupplier` accepts an unlinked (inactive) link (stale snapshot — confirm)

- **Where:** `Suppliers.Application/Features/SetPreferredSupplier.cs:32-47`: no `link.IsActive` check. The unique index filter is `IsPreferred AND IsActive` (`SupplierProductConfiguration.cs:33`).
- **Failure scenario:** calling set-preferred on a previously unlinked link clears the real preferred supplier (`ExecuteUpdate`, `:44`) and marks the hidden inactive link preferred. The product now has no visible preferred supplier, and the PO supplier suggestion (KS P10) silently disappears.
- **Fix:** if `!link.IsActive`, return 409 `SupplierProduct.Inactive` (or NotFound).

### F12 — LOW — Five parameterized error codes have no resx entry; the Arabic-only UI shows English (stale snapshot — confirm)

- **Where:**
  - `DistributionErrors.cs:35-36` (`EntitlementExceeded`), `:86-88` (`InsufficientStockForReallocation`);
  - `KitchenIssueErrors` (`InsufficientStockForReallocation`);
  - `AdjustmentErrors` (`DuplicateLine`, `StockChangedSinceCount`).
  - None of them is in `ErrorMessages.resx` or `ErrorMessages.en.resx`.
- **Failure scenario:** `EntitlementExceeded` is the most common 409 a storekeeper sees. It renders "This line exceeds the need's remaining entitlement…" in English, which contradicts KS D8 (Arabic-only). The LEAVE-2 "no resx for factory messages" convention predates the KS-A1 `Error.Args` mechanism, which now supports templated localization.
- **Fix:** convert the five to `Error.Args`-based templates and add ar/en resx keys.

### F13 — LOW — `CancelPurchaseOrder`'s "has receipts" business check is filtered by the caller's view scope (stale snapshot — confirm)

- **Where:** `Purchasing/PurchaseOrders.cs:479` (`db.StockReceipts.ApplyWarehouseScope(warehouseContext).AnyAsync(...)`).
- **Failure scenario:** a caller who can operate the PO's warehouse but cannot view it gets past the check:
  - `Inventory.Warehouses.OperateAll` without `Stock.ViewAllWarehouses` and not a keeper; or
  - `Kitchen.Kitchens.OperateAll` without `Kitchen.Store.View`.

  In both cases `ScopedWarehouseIds` excludes the warehouse, the linked Draft receipt is invisible, `HasReceipts` is skipped, and a Sent PO with a pending receipt is cancelled. Receipt confirm later fails with `PurchaseOrderMismatch`, so the impact is limited.
- **Fix:** run the existence check unscoped. It is an integrity check on one already-authorized PO, so justify a per-method AMS0002 pragma like `WarehouseKitchenLink.IsLockedAsync`.

### F14 — LOW — Minor validation and consistency gaps

- **Undocumented BR-007 exception:** `RemoveWarehouseKeeper.cs:39` hard-deletes the keeper assignment row. It is not in CLAUDE.md's BR-007 exception list, and the history of who kept which warehouse survives only in the audit log. Either add an `IsActive`/`RemovedAt` soft flag or record the exception in CLAUDE.md.
- **Empty national id:**
  - `CreateBeneficiary.cs:47-54` and `UpdateBeneficiary.cs:49-56` skip the uniqueness pre-check for whitespace but store `""`.
  - The filtered unique index (`BeneficiaryConfiguration.cs:39-41`, `NationalId IS NOT NULL`) then rejects the second `""` with the generic 409 `Database.UniqueViolation`.
  - Fix: normalize whitespace to `null` before saving.
- **Unescaped search pattern:** `GetBeneficiaries.cs:23` builds `%{SearchText}%` without `LikePattern` escaping (unlike `BeneficiaryDirectory.cs:33`), so `_`/`%` in a search act as wildcards. This is not an injection risk.
- **Misleading 404:** `CreateTransfer.cs:37-40` returns 404 `Warehouse.NotFound` when source equals destination; a 400 with its own code would be clearer. The `CK_Transfers_DifferentWarehouses` constraint backs it up anyway.

---

### 3. Verified OK (no finding)

- Every stock-moving handler (receipt, distribution, transfer, adjustment, return, kitchen issue/return) uses `StockEngine` conditional decrement or upsert and checks the bool. On failure it returns a `Result.Failure`, which the decorator rolls back (`DomainEventDispatchDecorator` lines 47-61/80-94). There are no direct `Stock` writes elsewhere.
- Header `xmin` bumped on every Draft-line add/remove (`MarkLinesChanged`), so confirm/dispatch racing a line edit fails on concurrency. Double confirm of the same document is caught the same way.
- Confirm-time FEFO re-run against current stock (`DistributionReallocator.cs:75-137`, `ConfirmKitchenIssue.cs:120-155`), aggregated per (product, batch), subtracts overridden consumption first. Override batches are re-checked for warehouse, expiry, quantity and DS source.
- Entitlement concurrency is covered: the advisory lock on need keys is taken before the need read (`ConfirmDistribution.cs:139-154`), and Beneficiaries' need mutations take the same lock (`UpdateNeed.cs:32`).
- Adjustments: the count is applied by compare-and-set (`StockEngine.TryApplyCountAsync`), untracked products by `FOR UPDATE` and re-sum (`ConfirmAdjustment.cs:166-205`); duplicate lines are re-checked at confirm.
- Receipt cancel re-checks presence and uses a conditional-decrement backstop. PO receive counts are reversed on cancel, and a ClosedShort PO locks its receipts.
- The PO `HasReceipts` check includes Draft receipts, which closes the confirm-vs-cancel race on a linked PO (aside from F13's scope filter).
- Distribution proof is Draft-only for upload and removal (`DistributionProof.cs`). Metadata is soft-removed and the file is kept on disk, written temp-then-commit after save.
- The S4 kitchen-store refusal is applied on create, header update, `sources` and `available-stock`.
- The transit-loss adjustment is attributed to the SOURCE warehouse, auto-confirmed and moves no stock. The reason text is length-safe.
- `UpdateInventorySetting`: per-key, culture-invariant validation and normalization; `ManagedFrom` is parsed through `EnumInput`.
- All `#pragma warning disable` in scope are AMS0002 only, each with an inline justification matching the CLAUDE.md lists. No other analyzer suppressions.
- The beneficiary reactivation NID collision is handled (check plus a 23505 backstop) in `SetBeneficiaryActive.cs`.
- The Suppliers/Beneficiaries split reads across modules only through contracts (`ISupplierDirectory`, `IBeneficiaryDirectory`, `IBeneficiaryNeedReader`, `IProductDirectory`); no cross-schema queries were found.

---

## Kitchen module review (static, `src/Modules/Kitchen/**`)

Snapshot: `/home/claude/apisrc` (not a git repo, no build). Many Kitchen files come from FIX-1 (`16a47ef`) or `1206103`. Findings
in those files are tagged **(stale snapshot — confirm)**. Before reporting anything, I checked PROGRESS `## FIX-1..3`,
`## KITCHEN FIX-4/5/6`, `## CSV-1`, CLAUDE.md `### FIX / FIX-5 / FIX-6 corrections` and the earlier reviews
(`KITCHEN-IMPLEMENTATION-REVIEW`, `KITCHEN-API-CHAIN-CODE-REVIEW`, `KITCHEN-API-FIX-REVIEW`, `KITCHEN-API-FIX4-FIX5-REVIEW`).
Items those sessions list as fixed are not repeated here.

**Counts:** HIGH 0 · MEDIUM 3 · LOW 7.

---

### 1. Business-logic conformance

| # | Rule (source) | Status | Evidence |
|---|---|---|---|
| 1 | **Release** a plan: Draft is auto-approved, Closed → `Plan.Closed`, one order per line with no live order, R3 adoption, `NothingToGenerate` (KW K4) | Implemented | `PlanReleaseService.cs:59-88`; `ReleaseProductionPlan.cs:43-58` (scope → season → readiness lock) |
| 2 | Inactive meal on release → `Production.MealInactive`, all-or-nothing | Implemented | `PlanOrderFactory.cs:33-43` |
| 3 | Release split: request what the store has (Initial, Submitted) + PO for what is missing; status AwaitingPurchase / AwaitingMaterials; readiness when nothing to wait on (SE-A2 §3) | Implemented | `PlanReleaseService.cs:113-175`, `RaisePurchase` `:250-261` |
| 4 | R6: 23505 on the live-request index → `Plan.ShortageRequestExists`, with no further command | Implemented | `PlanReleaseService.cs:201-210` |
| 5 | **State machine**: Draft→AwaitingMaterials/AwaitingPurchase; AwaitingPurchase→AwaitingMaterials; AwaitingMaterials→Ready/MaterialsRejected; MaterialsRejected→AwaitingMaterials; Draft/Ready→Produced; any open state→Cancelled; Produced is final | Implemented in the domain, **with a gap** (see M1/M2) | `ProductionOrder.cs:67-201` (stale snapshot — confirm). `Cancel()`/`Produce()` carry no guard of their own; the handlers check `IsOpen`/`CanProduce` (`CancelProductionOrder.cs:46`, `ProduceProductionOrder.cs:59-67`) |
| 6 | Produce gate "only after the request is fully received" (KW decision); manual orders keep Draft → Produce | **Partial** | `CanProduce` allows **any** Draft order, including plan orders made by the legacy `generate-orders` (`ProductionOrder.cs:84`, `GenerateProductionOrders.cs:51-71`). See L7 |
| 7 | Who may act: release/re-request/generate/close plan = `Plans.Approve`; produce = `Production.Produce`; cancel = `Production.Cancel`; request reject = `MaterialRequests.Reject` (InventoryManager only, unscoped by design) | Implemented | `ProductionPlanEndpoints.cs:80-110`, `ProductionOrderEndpoints.cs:44-90`, `MaterialRequestEndpoints.cs:41-84`; `RejectMaterialRequest.cs:31-57`; seeding `InventoryRoleSeeder.cs:283-293`, `KitchenRoleSeeder.cs:207` |
| 8 | Readiness: all active links Issued/Closed, no Pending delivery, no open PO, plan groups oldest-first, manual last, R1 reservation, expiry cut-off max(today, plan date) (KW K5, SE-A2 F2, FIX-4 M2) | Implemented | `ProductionReadinessService.cs:108-219`, `KitchenFreeStock.cs:30-60` |
| 9 | Reject/Cancel of a request → linked AwaitingMaterials orders → MaterialsRejected; re-request supersedes the link (FIX-1 A3) | Implemented | `ProductionReadinessService.cs:83-97,148-152`; `CancelMaterialRequest.cs`, `RejectMaterialRequest.cs` |
| 10 | Plan auto-close only after Produce; manual Close cancels Draft/Submitted requests and returns the open POs (FIX-1 A5/D1, FIX-4 m1) | Implemented | `PlanCompletion.cs:21-50`; `CloseProductionPlan.cs:55-89` |
| 11 | **Auto top-up**: PO fully received (or closed short) → TopUp request capped at what is still needed; idempotent; readiness refreshed on every path (SE-A2 F3, FIX-1 A1/A2) | Implemented | `PurchaseOrderReceivedHandler.cs:30-92` (stale snapshot — FIX-6 adds the lock-first rule), `TopUpService.cs:28-112` |
| 12 | PO cancelled → orders detach (AwaitingPurchase → AwaitingMaterials), plan link cleared, refresh | Implemented | `PurchaseOrderCancelledHandler.cs:30-55` (stale snapshot) |
| 13 | **Order status history**: every change goes through `ChangeStatus` and raises an event; one writer; system changes carry no employee | Implemented | `ProductionOrder.cs:219-224`; `ProductionOrderStatusHistoryHandler.cs` |
| 14 | Readiness lock is the first write in all 14 handlers that refresh (FIX-6 n2) | Implemented in the current files; the stale files (Produce, Receive, inbox handlers, ReRequest, RequestMaterials) predate it — **fixed per PROGRESS KITCHEN FIX-6** | e.g. `ReleaseProductionPlan.cs:56`, `CancelProductionOrder.cs:52`, `CloseProductionPlan.cs:55`, `CreateProductionRequest.cs:78` |
| 15 | **Kitchen store separation and the managed-from setting** (KS-A1 S1-S9) | Implemented on the Inventory side, outside Kitchen scope | `WarehouseScopeGuard.ManagedFromAsync`, `GetKitchenStoreOverview.cs:33,106` |
| 16 | Kitchen-store stock in release (`IKitchenStoreStockReader`), store resolution, `StoreRequired` | Implemented | `PlanReleaseService.cs:266-292` |
| 17 | **Seasons**: one kitchen per season, at most one Active per kitchen (unique partial index + 23505 mapping) | Implemented | `SeasonConfiguration.cs` (`UX_Seasons_Kitchen_Active`), `ActivateSeason.cs:44-78` |
| 18 | Close: zero blockers, season Closed, **kitchen deactivated**, `KitchenSeasonClosed` on the outbox, R2 frozen, all in the same transaction | Implemented (race: L2) | `CloseSeason.cs:81-106` (stale snapshot); `SeasonCloseCheckBuilder.cs:25-94` |
| 19 | Activate reactivates the kitchen and its stores; "reopening means a new season" (E2/N6) | **Diverges** | `SetKitchenActive.cs:30-32` reactivates the kitchen with no season and no store event. See L1 |
| 20 | N9: deactivating a kitchen with an Active season → `Kitchen.HasActiveSeason` | Implemented | `SetKitchenActive.cs:34-41` |
| 21 | E3: every new document is stamped with the season; user creation paths 409 `Season.NoActiveSeason` | Implemented | `KitchenDbContext.SaveChangesAsync` → `SeasonStamping.cs`; `SeasonGuard` is called in all 12 creating handlers (grep) |
| 22 | Inactive kitchen refuses user writes (FIX-1 A8) | Implemented | `KitchenScopeGuard.cs:38-51` |
| 23 | **Meal sponsors** (order/meal sponsor copied to the batch), season sponsors (N2/E5c) | Implemented | `PlanOrderFactory.cs:47`, `CreateProductionOrder.cs:66-71`, `ProduceProductionOrder.cs:179` (stale), `SeasonSponsors.cs` |
| 24 | **Donation quotes, walk-in donors, ingredient price list, standard cost** (MC-A1/A2) | **Removed by owner decision (FIX-5)**. The domain files are still in the snapshot (`Kitchen.Domain/Costing/*`, stale), but `KitchenDbContext` (current) has no costing DbSets | `KitchenDbContext.cs` DbSet list; PROGRESS `## KITCHEN FIX-5` §1 |
| 25 | Meal cost of a batch + batch-money override (`/meal-cost`, `/batch-money`) | **Unverifiable (missing files)**. Routes present and gated | `MealCostEndpoints.cs:23-34` (`Costing.View` / `Costing.Manage`) |
| 26 | **Meal batches**: whole batches (ceil), use-by = produced + shelf life, unique per order | Implemented | `ProduceProductionOrder.cs:171-182` (stale); `GetProductionOrder` "at most one" |
| 27 | **Meal distributions / allocations**: FEFO by use-by, expired excluded, FOR UPDATE, one working-remaining dictionary (KFIX-1 F1), beneficiaries re-checked | Implemented | `ConfirmMealDistribution.cs:57-176` |
| 28 | **Meal waste**: whole servings, conditional decrement, ledger row | Implemented | `CreateMealWaste.cs:40-83` |
| 29 | **Expiry job**: one batch per transaction, FOR UPDATE + re-check, KMX waste + ledger | Implemented | `MealExpiryWriteOffJob.cs:96-150` |
| 30 | **Material returns**: per-lot re-check, conditional decrement, `MaterialsReturnedFromKitchen` in the same save | Implemented (ignores Ready reservations — M1) | `ConfirmMaterialReturn.cs:56-96` |
| 31 | Material write-offs | Implemented (same M1 note) | `ConfirmMaterialWriteOff.cs:56-89` |
| 32 | Production orders (manual) and quick production request (one-line plan through the same release) | Implemented | `CreateProductionOrder.cs`, `CreateProductionRequest.cs:39-86` |
| 33 | Planning: approve needs at least one line (KW K4.2 "same checks as Approve") | **Partial** | `ApproveProductionPlan.cs:36-42` approves an empty plan. See L6 |
| 34 | **R1 production cost report**, plan report, CSV | Partial / **Unverifiable**: `ProductionReportMath` and `KitchenCsvLabels` are missing | `ProductionCostReports.cs:22-150` (current, calls `CostVisibility`) |
| 35 | **R2 season sponsor report**, frozen snapshots, `?live=true` admin only | Implemented | `SeasonReports.cs:100-123`; `SeasonReportFreezer` |
| 36 | **Cost visibility** (`Costing.View` redaction on every money read, FIX-2 D2 / FIX-5 V8) | **Unverifiable**: `CostVisibility.cs` is missing. It is called from the current `ProductionCostReports.cs:33,146`. Stale readers (`GetProductionOrders.cs`, `SeasonReports.cs`, `ReportContracts.cs`) predate it — fixed per PROGRESS FIX-2 | — |
| 37 | **Integration with Inventory only through Contracts and events** (issue in, return/purchase/season out; IDs and primitives) | Implemented | csproj refs: only `*.Contracts`; no raw SQL outside `kit`; `KitchenIntegrationEvents.cs` |
| 38 | Inbox idempotency | Implemented | `InboxDedupeDecorator.cs` (dedupe row and work in one transaction); handlers are also business-idempotent (`PurchaseOrderReceivedHandler.cs:58`) |
| 39 | **BR-007** no hard deletes | Implemented with the recorded exceptions only: Draft lines (`RemoveProductionPlanLine.cs:49`, `RemoveMaterialRequestLine.cs:51`, write-off/return/distribution lines) and `KitchenStaff` (`RemoveKitchenStaff.cs:37`, mirrors warehouse keepers); recipe ingredients are soft (`ingredient.Remove()`) | CLAUDE.md K2/K4 notes |

---

### 2. Findings

### MEDIUM

**M1 — Ready reservations are ignored by Produce, write-off confirm and return confirm, so a Ready order can become unproducible and stay Ready for good.**
- `ProduceProductionOrder.cs:97-118` (stale snapshot — confirm) allocates from **all** kitchen stock.
- `ConfirmMaterialWriteOff.cs:56-68` and `ConfirmMaterialReturn.cs:56-68` (current) check only the lot's gross `Quantity`.
- Readiness (`KitchenFreeStock.cs:44-57`) reserves Ready orders' lines, but nothing else respects that reservation. Readiness never demotes (S1). `ReawaitMaterials` does not accept Ready (`ProductionOrder.cs:167-176`).

*Scenario:*
1. A plan order is Ready, holding 10 kg rice (the kitchen has 10).
2. The cook produces a manual Draft order that needs 6 kg, or confirms a return/write-off of 6 kg from that lot.
3. All of these succeed.
4. Producing the Ready order now gives 409 `Production.InsufficientStock`. It stays «جاهز للإنتاج» and no re-request path accepts it. The only way out is to cancel it and release the plan again.

The PROGRESS S1 decision covers the symptom ("stays Ready"), not this cause.

*Fix:* in Produce for a non-Ready order, and in write-off/return confirm, compare against `KitchenFreeStock` with `excludeOrderIds = [this order]`, and answer 409 (new code, resx ar+en) when the move would eat into a Ready reservation. Don't demote: S1 says readiness never demotes. Exempt expired lots, which are never reserved. Add the handlers to `check-readiness-lock.mjs`.

**M2 — Editing a released order's line quantity changes nothing in readiness and takes no lock.** `UpdateProductionOrderLineQuantity.cs:50-55` allows the edit in every open state (Ready, AwaitingMaterials, AwaitingPurchase).
- *Raising a Ready order's `ActualQty`:* the order stays Ready, unchecked. Its reservation grows silently (`KitchenFreeStock` sums Ready `ActualQty`), which starves other groups, and Produce may then 409.
- *Lowering a waiting order's quantity:* this can make it covered, but no refresh runs, so it waits for an unrelated event.
- *No `KitchenReadinessLock`:* the edit can interleave with a readiness pass (FIX-6 n2 rule).
- The PO shares (`PlanReleaseService.AddPurchaseSharesAsync`) are also never recomputed.

*Fix:* keep K2's "editable in every open state" (KITCHEN-WORKFLOW-PLAN K2). For a released order:
- take the readiness lock first;
- for a Ready order, reject (409) a raise that free stock (excluding this order) can't cover, with no demotion (S1);
- for waiting orders, call `RefreshForKitchenAsync` after the edit.

Add the handler to the 14-handler list in `check-readiness-lock.mjs`.

**M3 — The document lists are unpaged and unbounded.** These queries take only `KitchenId`/`Status` and `ToListAsync` the whole history:
- `GetProductionOrdersQuery` (stale), `GetMaterialRequestsQuery`, `GetMealDistributionsQuery`, `GetMaterialReturnsQuery`, `GetMaterialWriteOffsQuery`, `GetMealWasteQuery`, `GetKitchenDeliveriesQuery`, `GetProductionPlansQuery`.
- Examples: `GetMaterialRequests.cs:27-29`, `GetMealDistributions.cs:41-43`.
- `GetProductionOrders` then pushes every id into one `IN` list and into `IPurchaseOrderDirectory`/`ISupplierDirectory`.

Seasons add documents every year with no archive, so responses and queries grow without limit. Inventory's `GET /stock` went through the same fix (CLAUDE.md "gained real paging").

*Fix:* `Page`/`PageSize` with `ApplyPagingRules` (≤ 200), plus an optional `seasonId` defaulting to the kitchen's Active season.

### LOW

**L1 — `SetKitchenActive(true)` reopens a kitchen without a season** (`SetKitchenActive.cs:30-32`).
- It sets `IsActive = true` with no Active season, and publishes no `KitchenSeasonActivated`, so the store stays inactive.
- This bypasses E2 ("reopening means a new season") and the FIX-1 A8 gate. Users can again receive deliveries, cancel or edit old-season documents, and close plans on a kitchen whose season is Closed. Creation is still blocked by `SeasonGuard`.
- *Fix:* refuse activation when the kitchen has no Active season (409, resx), or point the caller to `seasons/{id}/activate`.

**L2 — Season close vs. concurrent document creation.**
- `CloseSeason.cs:81-96` runs the close check and deactivates without locking anything the creators read.
- `EnsureKitchenWritableAsync` and `SeasonGuard` read committed state (`KitchenScopeGuard.cs:41-44`, `SeasonGuard`).
- *Scenario:* a plan or order created in a transaction that started before the close commits afterwards. You get an open document on an inactive kitchen, stamped with the closed season and missing from the frozen R2 (the FIX-1 "legacy open documents on inactive kitchens" state, reachable again). Rare: it needs a real race.
- *Fix:* in `CloseSeason`, `SELECT … FOR UPDATE` the `Kitchens` row (or take `KitchenReadinessLock`) before the check. Have `EnsureKitchenWritableAsync` read the kitchen row `FOR SHARE` in write paths.

**L3 — Quantity and money inputs have no scale or range checks** (the FIX-6 n4 class, not applied elsewhere).
- *Affected validators:* `AddMaterialWriteOffLine.cs:23`, `AddMaterialReturnLine.cs:23`, `AddMaterialRequestLine.cs:22`, `UpdateProductionOrderLineQuantity.cs:19`, `AddRecipeIngredient.cs:19`, `UpdateRecipeIngredientQuantity.cs:18`. All are `GreaterThan(0)` only, against `numeric(18,3)` columns.
- *Write-off/return line of `0.0004`:* passes validation and the domain `> 0` guard, but is stored as `0.000`. At confirm, `KitchenStockEngine.TryDecrementAsync` throws `ArgumentOutOfRangeException` (`KitchenStockEngine.cs:27-30`) → **500**.
- *Values ≥ 1e15:* numeric overflow → 500. 4-decimal inputs are silently rounded.
- *`SeasonSponsors.cs:49,111`:* `PledgedAmount` against `numeric(18,2)` has the same gap.
- *Fix:* `.PrecisionScale(18, 3, true)` on quantities and `.PrecisionScale(18, 2, true)` on money, plus a maximum.

**L4 — Duplicate product lines on a request: issued quantity goes to the first line only** (stale snapshot — confirm).
- `MaterialsIssuedToKitchenHandler.cs:91-92` credits each issued product to `lines.FirstOrDefault(l => l.ProductId == …)`. `AddMaterialRequestLine.cs` allows the same product twice.
- The second line never fills, so the request can never reach `Issued` and stays PartiallyIssued until someone closes it.
- Plan-generated requests are per product and unaffected; manual requests are.
- *Fix:* refuse a duplicate product on add-line (409), or spread the issued quantity across the matching lines.

**L5 — Missing resx entry `MealBatch.NotFound`** (`MealBatchErrors.cs:9`; absent from both `ErrorMessages*.resx`). CSV-1 recorded it as pre-existing and it is still open. (The `Production/MealDistribution.InsufficientStock` codes are parameterized and excluded by design. The `Costing.*`/`Quote.*` gaps are stale FIX-1 error files for code that FIX-5 removed.)

**L6 — An empty plan can be approved** (`ApproveProductionPlan.cs:36-42`).
- KW K4.2 says release approves "with the same checks as `ApproveProductionPlan` (at least one line)", but Approve checks nothing, and release only checks lines for itself.
- An empty Approved plan is a season close-check blocker (`ApprovedPlan`) until someone closes it by hand.
- *Fix:* `Plan.NoLines` 409 when there are 0 lines (inactive meals are already caught at release).

**L7 — Plan orders from the legacy `generate-orders` can be produced without the materials gate** (stale snapshot — confirm).
- `GenerateProductionOrders.cs:51-71` creates Draft orders with a `PlanLineId`, and `CanProduce` accepts any Draft (`ProductionOrder.cs:84`, `ProduceProductionOrder.cs:59-67`).
- KW's produce gate ("only after the request is fully received") is bypassed for them until a release adopts them (R3). Combined with M1, this is also a path that consumes Ready reservations.
- *Fix:* Produce of a Draft order with `PlanLineId != null` → 409 `Production.MaterialsNotReceived` ("release the plan first").

---

### 3. Verified OK (spot-checked in code)

- **Double produce / confirm / receive / release:** `xmin` row versions on every header (`ProductionOrderConfiguration.cs:57`, deliveries, distributions, plans, requests…), mapped to 409 by `GlobalExceptionHandler.cs:46`. Release is also serialised by `KitchenReadinessLock` + `UX_ProductionOrders_PlanLineId_Live` + `IX_MaterialRequests_SourcePlanId_Live`.
- **Failure rolls everything back:** `DomainEventDispatchDecorator` calls `RollbackAsync` on a failure `Result`, so the raw `ExecuteUpdate` decrements made before a mid-loop failure (Produce, write-off, return, distribution) are undone.
- **Outbox atomicity:** every `Outbox().Enqueue` is staged on `KitchenDbContext` in the same transaction (`PlanReleaseService.cs:256`, `CloseSeason.cs:96`, `ActivateSeason.cs:68`, `ConfirmMaterialReturn.cs:92`). Inbox dedupe and the handler's work commit together (`InboxDedupeDecorator.cs`).
- **Module boundaries:** Kitchen references only `Inventory/Hr/Suppliers/Beneficiaries.Contracts`, and no SQL leaves the `kit` schema. Event payloads are IDs and primitives.
- **Route gates:** every route carries a permission. Writes go through `EnsureKitchenWritableAsync` (404 before 409 `Kitchen.Inactive`), reads through `ApplyKitchenScope` / `EnsureKitchenInScopeAsync`. Reject is unscoped by design and granted only to InventoryManager.
- **Seasons:** one Active per kitchen (index + 23505 → `Season.AlreadyActive`); central stamping; all creating handlers call `SeasonGuard`; the close-check builder covers the N7 list plus `ApprovedPlan` and `PendingReturnReceipt`.
- **Meal flows:** the expiry job (per-batch transaction, FOR UPDATE, re-check), distribution confirm (FOR UPDATE held for the transaction, a single working-remaining dictionary) and waste (whole servings, conditional decrement) are all correct.
- **Paging:** reports are paged with `ApplyExportAwarePagingRules`, export needs `Reports.Export`, and meal batches are paged.
- **Decimal precision:** quantities `(18,3)`, unit values and costs `(18,4)`, override `(18,2)` with a CHECK.

---

### 4. Rules unverifiable because of the snapshot

| Rule | Why |
|---|---|
| Meal cost of a batch (planned/produced basis, servings = batches × yield, flags, 4-dp unit values) and the batch-money override (validator n4, cancelled/closed-season refusals, `overrideSetBeforeProduce`) | `BatchMealCostCalculator.cs`, `GetMealCost.cs`, `SetBatchMoney.cs` are missing |
| Cost visibility on every money field (R1, plan report, R2, order detail `TotalCost`, batch `UnitCost`, delivery `UnitValue`, K10 cost report) | `CostVisibility.cs` is missing; the readers present are the pre-FIX-2 versions |
| R1/plan-report money: PO shares, `poHasShares` fallback, budgeted/actual/variance on the valued quantity | `ProductionReportMath.cs` is missing |
| CSV Arabic enum labels and Cairo-local times (CSV-1) | `KitchenCsvLabels.cs` is missing; `KitchenReportEndpoints.cs` is at `1206103` |
| FIX-2 share backfill (edited in FIX-6), FIX-5 table drops, `BatchMoney*` columns | the FIX2/FIX5 migrations are missing |
| Lock-first order in Produce, Receive, ReRequest, RequestMaterials and the three inbox handlers (FIX-4 m2 / FIX-6 n2) | those files are at FIX-1; PROGRESS says this is fixed |
| Produce's frozen per-product estimates (FIX-2 B3) | `ProduceProductionOrder.cs` and `ProductionConsumption.cs` are at FIX-1 |

---

## Finance module review (static, `src/Modules/Finance/**`)

**Scope:** the three Finance projects in the snapshot (Application, Contracts and Infrastructure). Business rules come from:
- `docs/FINANCE-MODULE-PLAN.md` and `docs/FINANCE-EXEC-PLAN.md`;
- `docs/FINANCE-EXEC-PLAN-REVIEW{,-2,-3}.md`;
- PROGRESS `## FINANCE F0..F9` and `## FINANCE FIX-1`;
- the earlier `FINANCE-IMPLEMENTATION-REVIEW.md` (project doc), whose C1–C8 FIX-1 is checked here.

This was a static read only: nothing was built or run.

### 0. Snapshot caveat (read first)

1. **Every Finance file in the snapshot is stale.** `STALE-FILES.txt` lists all 61 Finance files, taken from `1206103` (the FIN-FIX-1 merge, 2026-09-29), not from master `3e8ae30`.
   - Changes made after that commit are absent:
     - WA added `EmployeeLookupContracts.cs` and the `/lookups/employees` route;
     - CSV-1 added `FinanceEnumLabels.cs` and `SponsorshipListTotals`;
     - API-POLISH and anything later.
   - **Every finding below is tagged "(stale snapshot — confirm)".**
2. **No Domain project: this is a snapshot gap, not a plan divergence.**
   - `Ams.Modular.slnx:46` lists `Finance.Domain`.
   - Both `Finance.Application.csproj` and `Finance.Infrastructure.csproj` have `<ProjectReference Include="..\Finance.Domain\...">`.
   - The plan (§5 "Projects") asks for 4 projects, so the real repo has 4. The fourth just wasn't copied.
3. **Large parts of the money path are missing from the snapshot**, so they could not be reviewed here:
   - all of `Finance.Domain`: the entities, `FinanceErrors`, `SponsorshipScheduleBuilder` and the state machines;
   - `Finance.Application/Features/Transactions/*`: `TransactionApproval`, `TransactionWorkflow`, `ReverseTransaction`, `TransactionRules`, and the attachment and history handlers;
   - `Features/Sponsorships/*`: `SponsorshipLedger`, `SponsorshipTotalsCalculator`, `SponsorSettingsRules` and the read model;
   - `Infrastructure/Ledger/MoneyLedgerEngine.cs`;
   - `Infrastructure/IntegrationEvents/*`: both `VendorReceipt*Handler`s.

   Rows in the table that depend on these files are marked **Unverified**, with the PROGRESS proof given as secondary evidence. The earlier implementation review read those files at `08068de` and found them correct, apart from C1–C7.

### 1. Business-logic conformance

Status values: Implemented / Partial / Missing / Diverges / Unverified (the code is not in the snapshot).

| # | Rule (source) | Status | Evidence |
|---|---|---|---|
| 1 | **Fund ledger is insert-only** (D-FIN-1, plan §1 #7) | Implemented | `InitialFin.cs:942-962` adds a row trigger for UPDATE/DELETE, a statement trigger for TRUNCATE, and `REVOKE`. `TransactionStatusHistory` gets the same at `:964-984`. Neither config has `xmin`: `TransactionConfigurations.cs:98-139` |
| 2 | **Corrections are reversals, not edits** (D-FIN-13, FR-49/50) | Implemented (postings) / Unverified (handler) | `TransactionPostings.For` builds the exact mirror (`TransactionPostings.cs:17-27`). There is a live-reversal unique index (`TransactionConfigurations.cs:86-87`, `F3LiveReversalIndex.cs:18-24`). The "can't reverse a reversal" rule and the edit-only-Draft rule live in the absent `ReverseTransaction`/Domain; PROGRESS fin4 proves both 409s |
| 3 | Fund types and system funds (D-FIN-7) | Implemented | `UX_Funds_SystemKind` (`FundConfigurations.cs:23`). The seeder adds General and Kitchen (`FinanceSeeder.cs:20-28`). A system fund can't be deactivated (`UpdateFund.cs` `SetFundActiveHandler`, `SystemFund` 409). A new fund is always `Other` (`CreateFund.cs:35`) |
| 4 | "Restricted" funds / category-to-fund fit | Implemented (lookup) / Unverified (submit) | `CategoryRules.Fits` / `AppliesToFor` (`FinanceLookups.cs`, end of file). The plan has no "restricted fund" concept beyond `AppliesTo` and the kitchen dimension. The kitchen dimension has a DB CHECK (`TransactionConfigurations.cs:38-40`) |
| 5 | **Balance never negative** (D-FIN-10) | Implemented (backstop) / Unverified (engine) | `CK_FinancialAccounts_Balance` is `Balance >= 0` (`AccountAndCategoryConfigurations.cs:18`). `Balance` has `SetAfterSaveBehavior(Ignore)` (`:37`). The conditional `UPDATE … WHERE Balance+d>=0` is in the absent `MoneyLedgerEngine`; PROGRESS fin3 3 (R3 race) and fin4 R1 prove it |
| 6 | **Fund scope / per-user scope** (D-FIN-19) | Implemented | `FundContext.cs:9-27` caches access rows per request. `FundScopeExtensions.cs:24-43` has 6 overloads; a transfer is visible from either side. `FundScopeGuard.cs:15-19` returns NotFound (404), never 403. Every present by-id read and write scopes before acting: `GetAccounts.cs` (Account), `UpdateAccount.cs:46`, `GetFunds.cs`, `UpdateFund.cs`, `GetReconciliations.cs:56,89`, `PrepareReconciliation.cs` `LockAndReadAsync`, and the report handlers |
| 7 | Donations: cash vs in-kind (D-FIN-20/21) | Implemented (contract) / Unverified (handler) | The `VendorReceiptConfirmed` doc fixes "vendor only; a donor's receipt raises nothing" (`FinanceIntegrationEvents.cs:5-23`). Money donations are Income: seeded `DONATIONS` «تبرعات نقدية» (`FinanceSeeder.cs:37`) |
| 8 | Link to Kitchen/Inventory receipts through Contracts/events | Implemented (contract) / Unverified (handlers) | Events are declared by the consumer in `Finance.Contracts.Events`, and the names follow O5. `UX_FinancialTransactions_SourceReceiptId` is the backstop (`TransactionConfigurations.cs:80-81`). `AddModuleIntegrationEvents<FinanceDbContext>` (`FinanceModule.cs:33`). PROGRESS fin6 3 (replay with the inbox row deleted, still 1 draft) proves it |
| 9 | Expenses: approval and the SelfApproval rule (D-FIN-12 → O3) | Unverified (transactions) / Implemented (reconciliation) | `ApproveReconciliationHandler` (`ReconciliationWorkflow.cs:133-137`): refused only when `RequireDifferentApprover` is true. The default `false` is seeded (`FinanceSeeder.cs:51`). See **F3** for the actor it compares. Transactions: absent; PROGRESS fin3 5 |
| 10 | Approval thresholds (amount tiers) | Missing (not in the plan) | The plan has none. The only amount limits are `Amount <= 100000000` (`TransactionConfigurations.cs:21-23`) and `AccountRules.MaxAmount` (`CreateAccount.cs:93`) |
| 11 | Periods and closing: no posting into a reconciled period (D-FIN-18) | Partial | Reconciliation side: `BeforeLastReconciled` (`PrepareReconciliation.cs:89-95`), no future as-of (N4, `:84-87`), and recompute under the account lock (S1/O7, `ReconciliationWorkflow.cs:139-146`). The transaction-side `PeriodLock` is absent (fin7 6 and fin9 8 prove it). **Gap: the opening-balance edit posts with no period check (F2).** There is no fiscal-year close (out of scope, plan §9) |
| 12 | Document numbering | Implemented | 8 sequences (`InitialFin.cs:985-991`). `DocumentNumbering.cs:13-30` reads `nextval` on the caller's connection and transaction, prefix `XXX_000001`, not gapless. Unique `Number` indexes on accounts, transactions and reconciliations |
| 13 | Reports (§5) | Implemented / Diverges (route) | Fund statement (`LedgerReports.cs:67-108`; identity: opening + Opening rows + in − out … = closing), account statement (running balance, `:131-198`), balances, cash and bank movement, income-expense (`:287-345`), kitchen, sponsorships, overdue aging, register, dashboard (`OperationalReports.cs`). Route `/reports/overdue-aging` replaces the plan's `/reports/sponsorships/overdue`. Kitchen report: see **F4** |
| 14 | CSV export | Implemented | `?format=csv` needs `Reports.Export`, checked before the query runs (`FinanceReportEndpoints.cs:109-129`). Any other format → 400. Cells go through `CsvFormat` (stale BuildingBlocks.Web; CSV-1 later changed dates and enums, not present) |
| 15 | Money precision | Implemented | `numeric(18,2)` on every money column (configurations). Denominations are `numeric(10,2)`. `PrecisionScale(18,2)` on opening and statement balances (`CreateAccount.cs:107`, `PrepareReconciliation.cs` `SetStatementBalanceValidator`). Denomination settings allow at most 2 dp (`FinanceSettingFeatures.cs` `Denominations`). Σ(denomination × count) stays exact at 2 dp |
| 16 | "Both money checks: 0 rows" | Implemented (scripts) | `scripts/kproof/sql/fin_balance_check.sql`: Balance ≠ Σ ledger, and ledger fund ≠ account fund. `fin_sponsorship_check.sql`: installment `PaidAmount` = Σ live allocations, payment = Σ allocations, no orphans. PROGRESS FIX-1 and CSV-1 report 0 rows after each suite |
| 17 | Integration events and idempotent inbox | Unverified | Handlers are absent. PROGRESS F6 `:10021` says there is an existence check on `SourceReceiptId` before the insert, and that the handler never throws. Proof at `:10055-10060` |
| 18 | Permissions, AMS0001 | Implemented | `FinancePermissionSource.cs`: 23 permissions, `ExpectedCount 23`, `AllFunds` `IsDangerous`, every non-View action `ImpliedBy` its View. All 76 mapped routes carry `.RequirePermission` or `RequireAnyPermission` (grep of `Endpoints/*.cs`). No `AllowAnonymous` |
| 19 | AMS0002 | Implemented (as far as visible) | Every present handler that reads a watched set calls `ApplyFundScope` or `EnsureFundInScopeAsync`. PROGRESS F2 `:9656-9659` quotes the positive control |
| 20 | BR-007 (no hard deletes) | Implemented with documented exceptions | Deletes found, all documented exceptions: `FundAccess.RemoveRange` (`FundAccessFeatures.cs:73`, a grant, the KitchenStaff precedent); Draft cash-count lines (`PrepareReconciliation.cs:148`); Draft and Cancel cleared items (`:223`, `ReconciliationWorkflow.cs:205`, O8). Ledger and history are trigger-protected |
| 21 | Error codes in both resx | Implemented | `ErrorMessages{,.en}.resx`: 86 Finance/Reconciliation/Sponsorship/Report codes in each, identical sets. Every code the present handlers reference is there |
| 22 | Timezone ("today") | Implemented | Every "today" in the present code is `OrganizationCalendar.Today(timeProvider)`: account opening (`CreateAccount.cs:54`), reconciliation as-of, balances default, overdue, dashboard. Ledger and document dates are `DateOnly`, so there's no UTC boundary in comparisons |
| 23 | FIX-1 C1–C7 really fixed | Unverified (files absent) | C1/C1b (`SponsorshipLedger.ParkUnpaid`), C2 (`SponsorSettingsRules`), C3 (`CancelTransactionHandler`), C4 (`FlagNeedsReview`), C6 (`RedateReversal` / `TransactionApproval`) and C7 (`MoneyLedgerEngine`) are all in files not in the snapshot. PROGRESS FIX-1 `:10536-10620` quotes a baseline fin9 of 2/9, then 9/9 after the fix, and 170/170 on the suite. The C5 proof needed no code. I can confirm from code only that nothing in the present files regressed them |

### 2. Findings

### MEDIUM

#### F1 — A bank-reconciliation adjustment is never cleared, so it shows up as "outstanding" in every later reconciliation (stale snapshot — confirm)

**Evidence:**
- `ReconciliationWorkflow.cs:156-175`: the adjustment is posted and the reconciliation approved, but no `ReconciliationItem` is written for the adjustment's ledger row.
- `ReconciliationSnapshot.cs:46`: outstanding = every non-Opening row ≤ as-of that no reconciliation has cleared.
- `GetReconciliations.cs:103`: the candidates list uses the same filter.

**Failure scenario (bank account):**
1. Statement 900, system 1000, every row cleared. Difference −100, so `ADJ` −100 (AdjustmentOut) is approved and the balance becomes 900.
2. The next month has no activity. Statement 900, system 900.
3. The ADJ row (dated the earlier as-of) is ≤ the new as-of and uncleared, so OutstandingOut = 100.
4. Difference = 900 − (900 − 0 + 100) = **−100 again**.

The ADJ row matches no line on the bank statement, so a preparer ticking statement lines will not clear it. If the approver accepts the new "difference", a **second −100 adjustment** posts and the books drift 100 below the bank. This repeats every month.

The opening balance gets this exact exemption for this exact reason (PROGRESS F7 decision: "Opening rows are never bank candidates"), but the adjustment does not.

No proof covers a bank adjustment followed by a later bank reconciliation: fin7 only proves cash counts and a cleared expense.

**Fix:** in `ApproveReconciliationHandler`, after `TransactionApproval.ApproveAsync` succeeds, read the adjustment's ledger row ids and add `ReconciliationItem.Create(ledgerId, r.Id)`. This is the same transaction, and the PK makes it permanent.

Alternative: exclude ledger rows whose transaction has `ReconciliationId != null` in `ReconciliationSnapshot` and in the candidates query.

Add a fin7 proof: two bank reconciliations in a row, the first with a non-zero difference; the second must show difference 0.

#### F2 — An opening-balance edit can rewrite a reconciled (locked) period (stale snapshot — confirm)

**Evidence:** `UpdateAccount.cs:56-57,97,109-119`.
- A non-zero `delta` is refused only if the account has non-Opening ledger rows (`hasMovements`).
- The delta is then posted as an `Opening` row dated `OpeningDate` through `MoneyLedgerEngine.PostAsync`.
- There is no period-lock check, and no check for an approved reconciliation.

**Failure scenario:**
1. A cash box is opened with 1000 on 1 Sep.
2. A cash count as of 15 Sep is counted at 1000. Difference 0, so it is approved with **no** adjustment, and `hasMovements` stays false.
3. An `Accounts.Manage` user changes the opening balance to 1500.
4. A +500 Opening row is posted dated 1 Sep (≤ 15 Sep).

Result: the approved reconciliation's `SystemBalance` (1000) no longer equals Σ ledger ≤ 15 Sep (1500). D-FIN-18 ("approved reconciliations stay true") is broken. A negative delta does the same in the other direction.

**Fix:** in `UpdateAccountHandler`, when `delta != 0` or the opening date changes, refuse with 409 `Finance.PeriodReconciled` if any `Approved` reconciliation exists on the account (equivalently, if `PeriodLock` covers `OpeningDate`). Also take `MoneyLedgerEngine.LockAccountsAsync` before the `hasMovements` read, so the check and the post are serialised with approvals.

### LOW

#### F3 — Strict maker-checker on reconciliation compares only the submitter (stale snapshot — confirm)

**Evidence:** `ReconciliationWorkflow.cs:133`, `(r.SubmittedBy ?? r.PreparedBy) == approver`.

**Failure scenario:** with `RequireDifferentApprover = true`:
1. A creates the reconciliation and enters the cash-count lines (`PreparedBy` = A).
2. B, who also holds `Prepare`, submits it.
3. A, who holds `Reconciliation.Approve`, approves their own count: 200.

The maker of the figures is the preparer.

**Fix:** refuse when `approver == r.PreparedBy || approver == r.SubmittedBy`. Low impact, because the default setting is `false` (O3).

#### F4 — The kitchen report is gross only: reversed kitchen expenses and reversed funding are never netted (stale snapshot — confirm)

**Evidence:** `OperationalReports.cs:53` reads funding from `TransferIn` rows only, and `:61` reads expenses from `Expense` rows only. `ReversalIn`, `ReversalOut` and `AdjustmentOut` on the Kitchen fund are ignored, and no reversal line is returned.

**Failure scenario:**
1. A 5,000 kitchen expense for kitchen K, season S, is approved.
2. It was a mistake, so it is reversed.
3. The kitchen report still shows 5,000 spent by K/S, and nothing on the report shows it was undone.

The plan identity ("Kitchen totals = Kitchen-fund statement") holds only for the gross figure. The fund statement does report reversals separately (`LedgerReports.cs:106`).

**Fix:** add `Reversed` per category, kitchen and season, as `GetIncomeExpenseHandler` already does by joining `ReversesTransactionId` (`LedgerReports.cs:298-303`). The same applies to reversed inter-fund funding.

#### F5 — Changing an account's fund is not serialised against creating its first document (stale snapshot — confirm)

**Evidence:** `UpdateAccount.cs:61-80` reads "is it referenced?" (ledger, transactions, reconciliations) with no lock, then calls `ChangeFund`. The save's `xmin` check does not help, because creating a draft does not touch the account row.

**Failure scenario:**
1. An admin moves a brand-new account from General to Kitchen.
2. At the same moment an accountant creates its first income, which copies `FundId = General`.
3. Both commit.
4. The draft's `FundId`/`FundKind` disagree with its account's fund. Depending on the engine's source for the ledger `FundId`, either `fin_balance_check` flags 'fund', or the document's fund differs from the ledger's.

**Fix:** `SELECT … FOR UPDATE` on the account at the start of `UpdateAccountHandler` (and in the document create/submit paths, the account read). Alternatively, re-check `t.FundId == account.FundId` at submit and approve.

#### F6 — Unbounded and silently capped reads (stale snapshot — confirm)

**Evidence:**
- `GetSponsorshipReportHandler` (`OperationalReports.cs:114-119`), `OverdueInstallments.LoadAsync` (`:153-159`, used by the aging report and the dashboard) and `LedgerMath.CategoryNamesAsync` load whole sets. The plan says reports are "paged where they list rows".
- `GetReconciliationCandidatesHandler` silently `Take(2000)` (`GetReconciliations.cs:115`), while the snapshot computes outstanding over **all** candidates (`ReconciliationSnapshot.cs:46`).

**Failure scenario:** a bank account with more than 2000 uncleared rows ≤ as-of. Rows beyond 2000 can never be seen to be cleared, so outstanding stays wrong. Uncleared rows accumulate over years, and F1 makes that worse.

**Fix:**
- Page the candidates (`page`/`size`, with total), or return `truncated: true`.
- Page the aging report's rows; the totals can come from a grouped query.

### 3. Verified OK (in the present files)

- **Scope order is route 403 → scope 404 → state 409** everywhere visible. `ApproveReconciliationHandler` locks first (R2, `ReconciliationWorkflow.cs:120`), then scopes (404), then checks status (409).
- **Reconciliation approval race (S1, O7):** the reconciliation row is locked FOR UPDATE, then the account is locked (always, even at difference 0), then the figures are recomputed. A posting can't slip between the recompute and the adjustment (`:120-146`).
- **Reconciliation integrity:**
  - one open per account (`UX_Reconciliations_Open`, plus the 409 check);
  - a row cleared once, ever (PK `LedgerEntryId`);
  - clear only candidates of this account and date (`PrepareReconciliation.cs:210-216`);
  - as-of not in the future, and after the last approved one.
- **The adjustment** goes through `TransactionApproval` as an owned document (N3). The sign comes from the difference, and it is dated as-of (`ReconciliationWorkflow.cs:156-172`).
- **Opening balance (R1/R6)** is posted through the engine inside the decorator transaction. The account is saved before the engine runs and never modified after it (`CreateAccount.cs:70-84`, `UpdateAccount.cs:109-119`).
- **Account deactivation** needs balance 0 and no open documents or reconciliations. A concurrent post bumps `xmin` → 409 (N7) (`UpdateAccount.cs` `SetAccountActiveHandler`).
- **DB CHECKs:** per-type shape, the amount range (0 only on a system Draft or Cancelled), kitchen only on the Kitchen fund, `ToFundId` only on transfers and reversals (`TransactionConfigurations.cs:21-45`). Installment `0 ≤ Paid ≤ Expected`, sponsorship dates and intervals, and allocation `Amount > 0`.
- **Ledger signs:** `TransactionPostings` is the only place that turns a document into signed movements. Transfers post −From and +To. A reversal is the exact negation, dated as the reversal itself, so FIX-1 C6's re-dating flows through.
- **Reports:**
  - set-based, using correlated sums (`LedgerMath.MovementsAsync`) rather than per-row queries;
  - fund-scoped, with the ledger read through `ApplyFundScope`;
  - Approved-only by construction (ledger), with the register as the exception;
  - account statement running balance correct across pages (`before` = Σ of skipped rows, `LedgerReports.cs:150`);
  - income-expense excludes transfers and adjustments, and reports reversals separately.
- **CSV:** the export permission is checked before any query runs, and an unknown `format` → 400.
- **Settings:** each key validated and stored in invariant form. Extensions limited to the magic-byte-checked set. Seeder idempotent (adds missing rows only).
- **Lookups:** account picker capped at 50, escaped `ILike`, active accounts of active funds in scope. Dimension lookups capped (ids ≤ 200, take ≤ 50).
- **Fund-access** replace requires the fund in scope and every id to be a known employee (`FundAccessFeatures.cs:59-70`). It is read per request, so no token refresh is needed.
- **No `DateTime.Now`, `DateTime.Today` or UTC-date "today"** anywhere in the present Finance code.

---

## Cross-cutting review: BuildingBlocks, BuildingBlocks.Web, SharedKernel, Api, Analyzers, scripts

Static review of the snapshot at `/home/claude/apisrc` (no build was run). The scope is listed at the end.
Nearly every `BuildingBlocks/**` and `BuildingBlocks.Web/**` file comes from the older commit 1206103 (FIN-FIX-1 merge), so
findings in those files are tagged **(stale snapshot - confirm)**. Files in `src/Api/**`, `src/Ams.Analyzers/**` and
`scripts/**` are from master.

Known decisions in CLAUDE.md were respected. I did not report the following as defects:
- No outbox retry ceiling and no dead-letter queue (K0, K10).
- The BR-007 exceptions for Draft-line hard deletes and `ResetOverride`.
- The accepted orphan window between `FileStorage.Commit` and the ambient commit (FIX-3).
- The `AdminSeeder` and `UserManager.Users` blind spot in AMS0002.

### Counts

| Severity | Count |
|---|---|
| CRITICAL | 0 |
| HIGH | 1 |
| MEDIUM | 4 |
| LOW | 8 |

---

### HIGH

### H1. One poison outbox row stops every integration event in every module (stale snapshot - confirm)
**File:** `src/BuildingBlocks/Outbox/OutboxProcessor.cs:131-133` (and the loop at `:109-112`)

**What happens:**
- `Type.GetType(message.Type) ?? throw` and `JsonSerializer.Deserialize(...)` run before the per-message `try` that starts at `:137`.
- If either one throws, the exception leaves `ProcessOneAsync` and then the `foreach` in `ProcessPendingAsync`.
- The whole sweep aborts. `ExecuteAsync:82` only logs it.
- The next sweep orders by `OccurredUtc` again, reaches the same row first, and aborts again.
- `Attempts` and `Error` are never recorded, so the row stays invisible in the table.

**Failure scenario:** any of these triggers it:
- An event type is renamed or moved.
- A code rollback without a DB restore. `docs/FINANCE-DEPLOY.md:172-178` already tells operators to hand-delete `Finance.Contracts.Events.%` rows for exactly this reason.
- A JSON shape that no longer binds, such as a removed constructor parameter or a property that became non-nullable.
- An `AssemblyQualifiedName` whose assembly version no longer resolves.

From then on, every later event stops being delivered: Kitchen↔Inventory↔Finance, PO received/cancelled, vendor receipts, season events. There is no error state on any row and no failed request. The only sign is one `LogError` per minute.

**Status:** CLAUDE.md K0 records this as a known risk ("head-of-line blocking"). It was never fixed, and it is **not** part of the "do not add a retry limit / DLQ" decision. Fixing it changes no retry semantics.

**Fix:**
- Move type resolution and deserialization inside the `try`, and record a failure (`RecordFailure("unresolvable type/content: ...")`) so the sweep continues to the next row.
- Also wrap each `ProcessOneAsync` call in the `foreach` with its own `try/catch` that logs the error and continues, so an unexpected throw (a DB error on `SaveChangesAsync`, for example) can never starve later rows.

---

### MEDIUM

### M1. The outbox retries a failing message with no backoff, on every command nudge (stale snapshot - confirm)
**File:** `src/BuildingBlocks/Outbox/OutboxProcessor.cs:102-112`; nudges at `src/BuildingBlocks/Behaviors/DomainEventDispatchDecorator.cs` (after each successful command commit) and `InboxDedupeDecorator.cs` (after each handler commit).

**What happens:**
- Every sweep reloads all unprocessed ids, including messages that have already failed N times, and calls their handlers again.
- A sweep runs on the 60 s fallback and after every successful command in any module.
- `Attempts` is incremented but never read.

**Failure scenario:**
- A transient-but-long failure (a held row lock or a pool timeout under Npgsql's 30 s default; CLAUDE.md notes no `CommandTimeout` is configured) or a handler bug that throws.
- On a busy API, each user write triggers another full retry of every failing message.
- Under the single-flight `_sweepGate`, every sweep waits for each failing handler (up to 30 s each), so delivery of healthy new events lags behind the poison set.
- The log fills with one warning per message per command.

**Fix:**
- Keep "retry forever", which is the recorded decision, but add backoff.
- Store `NextAttemptUtc` (or compute `OccurredUtc + f(Attempts)`) and filter `pendingIds` with `NextAttemptUtc <= now`, using exponential backoff capped at, say, 15 min.
- This changes when a retry happens, not whether it happens.

### M2. A domain-event cascade that exceeds 10 iterations is committed half-done (stale snapshot - confirm)
**File:** `src/BuildingBlocks/DomainEvents/DomainEventDispatcher.cs:28,96`

**What happens:**
- When the drain loop hits `MaxIterations`, it logs a warning and returns normally.
- Both callers (`DomainEventDispatchDecorator`, `InboxDedupeDecorator`) then call `transaction.CommitAsync`.
- Events raised in the 10th iteration are still on the entities or in the queue and are never dispatched. A later command in the same scope would dispatch them out of context.

**Failure scenario:**
- A cascade cycle, or a legitimately deep cascade such as a gate cascade across many lines.
- The direct write commits while part of its in-transaction consequences are missing.
- This is the exact partial-cascade state the decorators' own doc comments say they prevent.

**Fix:** throw an `InvalidOperationException` instead of logging. The caller's transaction then rolls back, the API returns 500, and an integration event is retried. Fail closed, as `AuditSaveChangesInterceptor` already does at `:77-87`.

### M3. Writes that bypass the change tracker are not audited (stale snapshot - confirm for the interceptor; the call sites are on master)
**File:** `src/BuildingBlocks/Auditing/AuditSaveChangesInterceptor.cs:98` (reads only `ChangeTracker.Entries<IAuditable>()`)

**Unaudited writes to `IAuditable` entities, verified:**
- `src/Modules/Suppliers/Suppliers.Application/Features/SetPreferredSupplier.cs:44`: `ExecuteUpdateAsync` clears `IsPreferred` on other `SupplierProduct` rows (`SupplierProduct : IAuditable`).
- ~~`StockEngine.cs`~~: removed in revision 2. `Stock` is deliberately not `IAuditable` (`Stock.cs:3-11`), and the `StockTransaction` ledger is its audit trail.
- `src/Modules/Hr/Hr.Infrastructure/Seeding/KitchenRoleSeeder.cs:110`: `ExecuteDeleteAsync` on `UserPermissionOverrides` (`UserPermissionOverride : IAuditable`).

**Failure scenario:**
- "Who made supplier X non-preferred" has no audit row.
- The interceptor's own doc comment ("so no write path is silently unaudited") overstates what it covers.

**Fix:** either
- (a) document set-based writes as an explicit, enumerated exception list next to `IAuditable`, or
- (b) give the set-based helpers an explicit `AuditLog.Record(...)` add for the affected ids, at least for `SetPreferredSupplier`, which is a user-visible business change and not a ledger-backed one.

### M4. The auth rate limit is keyed on `RemoteIpAddress`, with no forwarded-headers handling, and is shared by login, refresh, change-password and revoke
**Files:**
- `src/Api/DI.cs:121-131`: policy `hr-auth`, 10 requests per minute per partition, `QueueLimit` 0.
- `src/Api/Program.cs:49-66`: no `UseForwardedHeaders`. `grep ForwardedHeaders` finds nothing in `src`.

**Failure scenario:**
- (a) Behind a reverse proxy (nginx, Caddy, or IIS out-of-process without integration), every client has the proxy's IP. The whole organisation shares 10 auth calls per minute. At the start of the day, logins and SPA refreshes get 429.
- (b) Without a proxy, an office NAT behaves the same way. Every user behind it shares one budget for login and for the silent `/refresh` the SPA makes about every 15 minutes, so a refresh can get 429 and the user loses the session.
- `docs/CLOUD-SETUP.md` "Known limits" already shows 27 seeding calls taking 2-3 minutes because of this.

**Fix:**
- Split the policies. Keep a strict per-IP limit, plus a per-username partition, on `/login`. Put `/refresh` on its own looser limit, or partition it by the refresh-token hash prefix.
- When deploying behind a proxy, add `UseForwardedHeaders` with `KnownProxies`/`KnownNetworks` set. Never trust `X-Forwarded-For` blindly.
- Decide this before the production topology is fixed.

---

### LOW

### L1. Inventory distribution-proof upload skips the shared magic-byte check
**File:** `src/Modules/Inventory/Inventory.Application/Features/Distribution/DistributionProof.cs:25,73-82`
- Only the client file-name extension is validated. `FileSignatures.Matches` is never called. Hr (`FileValidation.cs:83`) does call it.
- Scenario: an `.exe` renamed to `.pdf` is stored as `<guid>.pdf` with `application/pdf` metadata.
- There is no download route for proofs today, so the exposure is limited to disk.
- **Fix:** `if (!FileSignatures.Matches(extension, command.Content)) return Failure(...)` before `WriteTempAsync`. This matches the F3/R12 "one magic-byte test for every upload" intent.

### L2. `FileStorage.ResolveFullPath` rejects every path if `RootPath` ends with a separator (stale snapshot - confirm)
**File:** `src/BuildingBlocks.Web/Files/FileStorage.cs:94` (relative to the file; the `StartsWith(root + Path.DirectorySeparatorChar)` check)
- `Path.GetFullPath("/data/uploads/")` keeps the trailing slash, so `root + '/'` becomes `/data/uploads//`.
- Every upload and download then throws "escapes the configured storage root", which is a 500.
- **Fix:** `root = Path.TrimEndingDirectorySeparator(root)` before the check.

### L3. Pending `.tmp` writes leak on a crash
**File:** `src/BuildingBlocks.Web/Files/FileStorage.cs` (WriteTemp, Commit, Delete) (stale snapshot - confirm)
- If the process dies between `WriteTempAsync` and `Commit`/`DeleteAsync`, the `.tmp` file stays forever. Nothing sweeps it.
- This adds to the accepted FIX-3 window, but it is a separate case.
- **Fix:** a startup or periodic sweep that deletes `*.tmp` files older than one hour under the root. This is consistent with BR-007, since a temp file was never a record.

### L4. AMS0001 false negatives (endpoint permission analyzer)
**File:** `src/Ams.Analyzers/EndpointPermissionAnalyzer.cs:60,113,128-148`
- (a) A group-level `.AllowAnonymous()` on `MapGroup(...)` overrides every child's `RequirePermission`. In ASP.NET Core, `IAllowAnonymous` wins regardless of order. The analyzer never inspects groups, so this compiles clean and opens every route in the group.
- (b) `Map*` calls outside an `IEndpoint` class are not checked: `IModule.MapEndpoints`, `Program.cs`, and the `Api` project, which has no analyzer reference.
- (c) `app.Map(...)` and `MapFallback` are not in `MapMethodNames`.
- No current instance of any of these exists. All 469 call sites (405 verb mappings plus 64 `MapGroup`) were enumerated; every verb mapping carries a gate: a permission, or sign-in only for 6 self-service routes.
- **Fix:**
  - Flag `AllowAnonymous` on any `MapGroup` chain.
  - Add `Map` and `MapFallback` to the method list.
  - Drop the `IEndpoint` containment requirement, or add the analyzer to `Api.csproj`.

### L5. AMS0002 false negatives (scope analyzer)
**File:** `src/Ams.Analyzers/ScopeAnalyzer.cs:203,214`
- Only `DbSet<T>` property access is matched. All of these are invisible:
  - `db.Set<Stock>()`
  - navigation reads from an unscoped root (`db.Warehouses.SelectMany(w => w.Stock)`, `Include`)
  - raw `SqlQuery`/`FromSql` on scoped tables (8 call sites exist; they look like lock-after-check, but the analyzer cannot tell)
- Today grep finds no `Set<ScopedType>()` use.
- **Fix:** also match `DbContext.Set<T>()` invocations, and consider flagging `SqlQuery`/`ExecuteSql` that name a watched table without a gate in the method.

### L6. Dev Postgres with the committed password is published on all interfaces
**Files:**
- `docker-compose.yml:14` (`"5544:5432"`; the `POSTGRES_PASSWORD` value is committed)
- `scripts/cloud-common.sh:19`
- `scripts/cloud-setup.sh` (connection string in `.ams-env`)
- `scripts/cloud-fresh-check.sh:77` (connection string)
- seven `*DbContextFactory.cs` files (hard-coded design-time connection strings)

Notes:
- This is documented as a throwaway dev credential, and presence is reported only.
- `docs/FINANCE-DEPLOY.md` §rollback rehearsal restores production copies into the same local Postgres, so on a LAN-reachable dev machine real HR and finance data sits behind a known password.
- **Fix:** bind to `"127.0.0.1:5544:5432"`, and read the dev password from an env var with the current value as the fallback.
- No JWT key, admin password or API secret is committed anywhere. Grep found no value in `appsettings*.json`, `*.sh`, `*.mjs` or `*.md`. `.ams-env` is written with umask 077 and `chmod 600`, and the key is never echoed.

### L7. The kproof runner imports modules that are not in the snapshot
**File:** `scripts/kproof/proofs/run.mjs:17,21,26` (+ `fin9`)
- `ks1.mjs`, `se3.mjs`, `fix6.mjs` and `fin9.mjs` are imported but absent from `scripts/kproof/proofs/`. ESM fails at import, so the whole regression runner would not start.
- This may be a snapshot gap, since STALE-FILES does not list them. Confirm on master.

### L8. `/health` is liveness only
**File:** `src/Api/DI.cs` (`AddHealthChecks()` with no checks); `Program.cs:68`
- It returns 200 with the database down.
- `cloud-setup.sh`/`cloud-fresh-check.sh` treat 200 as "API ready". That holds today only because seeding (which needs the DB) runs before `app.Run`.
- **Fix:** add `/health/ready` with an Npgsql check, or `AddDbContextCheck<SharedDbContext>()`.

---

### Checked and found correct (not findings)

**Outbox and inbox**
- The outbox row is staged on the module's own `DbContext` and commits atomically with the business write (`DbContextOutboxExtensions`).
- The inbox row commits in the same explicit transaction as the handler and its domain-event cascade (`InboxDedupeDecorator`).
- A crash after the handler commits but before `MarkProcessed` is safe: the retry is skipped by `(EventId, HandlerName)`.
- Concurrent delivery is stopped by the inbox PK.

**Domain events**
- Dispatch runs inside the command's explicit transaction (`DomainEventDispatchDecorator`). A failure `Result` rolls back.
- EF auto-savepoints keep the handlers that catch 23505 and retry inside the ambient transaction valid.

**Audit**
- The interceptor stages and never saves, so it is atomic with the write.
- Redaction covers `PasswordHash`, `SecurityStamp`, `ConcurrencyStamp`, and `*Token*`/`*Password*`/`*Secret*` (so `TokenHash`, `RefreshToken.*` and `SecurityStampSnapshot` are covered), plus `[AuditIgnore]`.
- Keys are client-generated GUIDs, so there is no temporary-key problem. There are no owned types.

**JWT**
- Issuer, audience, lifetime and signing key are validated, with `ClockSkew` set to 0.
- The key is at least 32 characters (`JwtOptions [MinLength(32)]`), and the app fails fast when it is missing.
- HS256.
- The security stamp and `MustChangePassword` are rechecked on every request, with 503 when the DB is unavailable.

**Refresh tokens**
- Stored as a hash and rotated on use, with `xmin` concurrency.
- Reuse of a revoked token revokes the whole family in an isolated scope, so the revocation survives the failure rollback.
- A stamp mismatch rejects the refresh.
- Revoke is limited to the caller's own tokens.

**Login**
- A dummy hash keeps timing equal for unknown and locked-out users. The dummy hash decodes to a valid v3 PBKDF2 header with a 32-byte subkey.
- The lockout counter is incremented in an isolated scope.

**CORS and ProblemDetails**
- CORS uses an explicit origin list, no credentials, and is empty by default.
- `GlobalExceptionHandler` returns no exception text, constraint name or stack trace. 23505, 40P01 and 40001 map to 409, and everything else to a bare 500.
- `ToProblem` returns only `Error.Code` and the localized or developer description. No handler puts `ex.Message` into an `Error` (grepped).

**CSV**
- `CsvFormat.Cell` guards `= + - @ \t \r` on string cells, quotes `, " \n \r`, and writes UTF-8 with a BOM.
- The only server CSVs (Kitchen R1, Finance reports) go through it. (stale snapshot - CSV-1 later changed the date formats; confirm.)

**Files**
- Path segments are server literals plus GUIDs. The extension comes from an allow-listed `Path.GetExtension` result, and the root-escape check is present.
- The size limit is enforced twice: `FormOptions.MultipartBodyLengthLimit` and `BoundedStreamReader`.

**Scripts**
- Every `cloud-*.sh` that executes has `set -euo pipefail`. `cloud-common.sh` is sourced by them.
- `set +x` runs before secrets are loaded. The node clients never print passwords or tokens: `describe()` prints only status, code and detail.
- The kproof target guard (`AMS_KPROOF_CONFIRM`) is present.

**Endpoints**
- Every `MapGet/Post/Put/Delete/Patch` carries `RequirePermission`/`RequireAnyPermission`.
- 6 are self-service `RequireAuthorization()`: `/api/me`, `/employees/me`, `/kitchens/mine`, `/warehouses/mine`, `/auth/change-password` and `/auth/revoke`.
- 2 are `AllowAnonymous`: `/auth/login` and `/auth/refresh`, both rate-limited and justified in `AuthEndpoints.cs:20-22`.

---

### Architecture rule conformance

| Rule | Status | Evidence |
|---|---|---|
| Cross-module coupling only via `*.Contracts` | **Conformant** | Every cross-module `ProjectReference` in `src/Modules/*/*/*.csproj` targets `<Other>.Contracts`. No module references another module's Domain, Application or Infrastructure. Every `InternalsVisibleTo` grants only to the same module. `Contracts` and `Domain` reference only SharedKernel/BuildingBlocks. (Intra-module, Application references Infrastructure; that is a module-internal choice and not a violation.) |
| One schema per module | **Conformant** | `HasDefaultSchema` is `hr`/`inv`/`sup`/`ben`/`kit`/`fin`. No `ToTable` targets another module's schema. Raw SQL touches only the module's own schema. Outbox, inbox and audit tables sit in `shared` with `ExcludeFromMigrations` outside `SharedDbContext`. |
| Permission per endpoint | **Conformant** | 469 call sites (405 verb mappings plus 64 `MapGroup`) enumerated. Every verb mapping is gated (see above). AMS0001 is wired into all 12 Application and Infrastructure projects. Analyzer gaps are in L4. |
| BR-007 never delete data | **Conformant with sanctioned exceptions** | All 21 `MapDelete` routes either soft-remove or hard-delete a **Draft line** or an assignment/override row (Kitchen/Inventory Draft lines, `ResetOverride`, `RemoveWarehouseKeeper`, `RemoveKitchenStaff`, `FundAccess`), which are the documented exceptions. No `MapDelete` hard-deletes a business document or master record. `PrepareReconciliation`/`ReconciliationWorkflow` `ExecuteDelete` on reconciliation items is left to the Finance review. |
| Outbox for cross-module writes | **Partially conformant** | Atomic enqueue, idempotent inbox, and post-commit nudge are correct. Delivery robustness is weak: H1 (head-of-line block) and M1 (no backoff). The outbox table is never pruned, so it grows without bound (minor). |
| Analyzers enforced per project | **Conformant (with gaps)** | `Ams.Analyzers` is referenced as `OutputItemType="Analyzer"` by all 12 module Application and Infrastructure projects, under `TreatWarningsAsErrors`. It is not referenced by `Api`, `BuildingBlocks` or `BuildingBlocks.Web`. False negatives are in L4 and L5. |

---

### Scope covered

- `src/BuildingBlocks/**`: Outbox, Inbox, EventBus, DomainEvents, Behaviors, Auditing, Access, Persistence
- `src/BuildingBlocks.Web/**`: Authorization, Files, Csv, Results, RateLimitPolicies, module discovery
- `src/SharedKernel/**` (listed)
- `src/Api/**`: Program, DI, JWT, CORS, rate limiting, exception handler, token revalidation, audit context
- `src/Ams.Analyzers/**`: AMS0001, AMS0002
- `scripts/**`: cloud-*.sh, kproof runner and lib, ams-client
- `docker-compose.yml`, `Directory.Build.props`
- Hr auth handlers (Login, RefreshToken, RevokeToken, JwtProvider, JwtOptions), for token rotation, reuse and lockout
- Every module csproj, for architecture coupling

Finance transaction-attachment handlers and the Finance integration-event handlers are **absent from the snapshot**, so they were not verified.
