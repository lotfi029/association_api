# Association HR + Identity API

Modular monolith. .NET 10, PostgreSQL. Port of HR and Identity logic out of the Association WPF app
into a `dms-modular`-shaped architecture. Plan: `HR-IDENTITY-MODULE-PLAN.md` (the scope, the 74
features, the permission inventory, the session list). Progress: `PROGRESS.md`.

One module in this repository: `Hr`, schema `hr`, owning both HR and Identity (Association's own
decision D4). Postgres. API only. No front end. No tests of any kind.

## Reference repositories — read-only, never modified

- **`D:\Elzanfaly\Repositories\dms-modular`** — the architecture being copied. Read
  `docs/adding-a-module.md` before touching any module-shaped code; its wiring checklist, arch rules,
  and per-phase lessons are the contract. Its test guidance is ignored (`tests/Architecture.Tests`,
  Testcontainers, xunit) — this project has no tests.
- **`D:\Freelance\Association\repos\WBF`** — the source of the logic (the WPF app), read-only. Its
  `CLAUDE.md`, `D:\Freelance\Association\docs\HR-Functional-Requirements-v2.md`,
  `D:\Freelance\Association\docs\ACCESS-MANAGEMENT.md`, and
  `D:\Freelance\Association\docs\schema.generated.sql` are the specification. Never re-derive a
  requirement from its WPF views or guess one — if the FR is silent or two documents disagree, stop
  and ask.

Both of these paths were wrong in the original planning prompt (`Repository` instead of `WBF`, and
`..\docs\` instead of the absolute path). Corrected here so no session re-discovers it.

## Where the source code supersedes the source documents

The WPF app's code and its own specification documents disagree in three known places. The code is
newer in every case; follow it, and record the divergence again if a later session touches the area:

- **ACCESS-MANAGEMENT.md §5.3 omits `ICurrentUser.IsScopeLimitedFor`.** The code
  (`Ams.Shared/Contracts/ICurrentUser.cs`) has it, and `ApplyScope` depends on it. Read the code, not
  §5.3.
- **ACCESS-MANAGEMENT.md §6.3 and its verification matrix's T10 describe pre-`ExpandDenials`
  behaviour.** A 2026-09-10 code review made permission denial transitive upward
  (`PermissionEvaluator.ExpandDenials`); T10's documented expectation ("`Update` survives" a deny of
  the `View` it implies) is stale. The evaluator code is the spec.
- **ACCESS-MANAGEMENT.md §5.3's `PermissionExplanation` lists 5 members; the actual record has 6**
  (`IsLapsed`, and a localization key rather than a localized string).

## Rules

Architectural, from `dms-modular`:

- No repository pattern. Handlers use `HrDbContext` directly.
- One `DbContext` per module, one schema per module, one database.
- Cross-module reads: `Hr.Contracts`/`Inventory.Contracts` interfaces only. (Inventory arrived at
  N0 as a scaffold - no business logic, no schema, and no cross-module reads exist yet to enforce
  this against. Employee references from Inventory are bare `Guid` columns with no navigation
  property, FR-INT-INV-001 - the rule this bullet describes applies starting N1.)
- Cross-module writes: integration events on the outbox. Never a direct call.
- Domain events are in-transaction and intra-module; integration events are post-commit.
- Integration event payloads: IDs and primitives only.
- Every contract that returns one thing also returns many. No exceptions.
- Only `Hr.Contracts` types are public.
- Four projects per module. Never three.
- `SharedKernel` is frozen at ~9 files. **Exception (N0.2):** `EgyptianNationalId`/
  `NationalIdInfo`/`Gender` (3 files) moved here from `Hr.Domain` - Inventory's beneficiary
  date-of-birth derivation (FR-BEN-005) needs the identical parser Hr already uses, not a second
  implementation. One parser, not two copies of the same century/checksum arithmetic drifting
  apart.
- Authorization order: route claims (403) -> scope decorator (404) -> aggregate state (409).
- Command and query records live in `Hr.Contracts`, not `Hr.Application` - endpoints must name them.
- Feature folder = `Features/<Noun>/<Verb>/`, validator and handler in one file.
- Handlers return `Result` / `Result<T>`. Expected business failures are `Result` errors, never
  thrown.

Business rules, carried over from Association because they are product rules rather than
architecture:

- No hard deletes on business entities. Status flags and soft delete only (BR-007).
- A manager must not read outside their departments, even with an explicit id. Enforced two ways -
  see H8 in the plan and PROGRESS.md's H8 entry for the correction against real source:
  `ApplyScope` narrows every list-returning query (an `IQueryable` extension in `Hr.Application`,
  three branches: org-wide / managed-departments-minus-self / self-only), and a by-id lookup either
  chains `ApplyScope(...).Where(id == ...)` directly (query handlers) or calls the static
  `ScopeGuard.EnsureInScopeAsync(...)` helper before a second, unscoped fetch (write handlers that
  need a tracked entity) - both return `NotFound` (404, never 403), and both are Association's own
  actual mechanism, ported faithfully. **There is no generic pipeline decorator** - the plan's
  original "`EmployeeScopeDecorator`"/"`IEmployeeScoped`" language described something that does
  not exist in the source (confirmed by an H8 research pass that found no such type anywhere in
  WBF); do not resurrect it. `ApplyScope` alone is not enough for a by-id call - it narrows a list,
  a by-id caller needs the explicit membership check on top.
- Arabic first. Neutral culture `ar`. No hardcoded user-facing strings - `Error.Code` is a resource
  key resolved at the API boundary against `Accept-Language`, defaulting to `ar`.
- Server time through an injected `TimeProvider`, never `DateTime.Now`.
- No `async void`, no `.Result`, no `.Wait()`. `CancellationToken` passed through everywhere.

### The localization mechanism (B3)

`BuildingBlocks.Web.Localization.ErrorMessages` (a plain `System.Resources.ResourceManager`, not
`IStringLocalizer` - `ResultHttpExtensions.ToProblem` is a static extension method with no DI to
pull one from, and `Error.Code` is already exactly the lookup key a `ResourceManager` wants) reads
`ErrorMessages.resx` (Arabic, the neutral culture - `[assembly: NeutralResourcesLanguage("ar")]`
in that project) and `ErrorMessages.en.resx` (English). `Api/Program.cs` negotiates the request's
culture from `Accept-Language` via `UseRequestLocalization`, defaulting to `ar`; that culture is
what `CultureInfo.CurrentUICulture` carries into `ToProblem`'s lookup. A code with no resource
entry falls back to `Error.Description` untranslated - not an error, and not a blocking
prerequisite for shipping a handler. **Every `Error.Code` a Phase H session introduces should get
an entry in both `.resx` files as that session lands** (a one-line addition each), per the
convention comment in `ErrorMessages.resx` itself. Proved end-to-end in B3 with a temporary route
(removed before commit): no `Accept-Language` header and `Accept-Language: ar` both resolved the
Arabic string; `Accept-Language: en` resolved the English one.

FluentValidation's own per-rule messages are NOT routed through this lookup - a validation
error's `Error.Code` is the property name (`ValidationDecorator.CreateValidationError`), which is
not a stable cross-command key the way a domain error code is, so validators write their Arabic
`.WithMessage(...)` text directly at the rule site instead.

## No tests

No `tests/` directory. No test project, no test package, no `xunit`, no `Microsoft.NET.Test.Sdk`, no
`NetArchTest.Rules`, no `Testcontainers`, no `NSubstitute`, no `Respawn`, no `coverlet.collector`. Not
even a temporary `[Fact]` to check your own work.

`dms-modular`'s ten architecture rules are enforced there by `tests/Architecture.Tests`. Here they are
conventions, not constraints - nothing stops a mistake from compiling. Two analyzers close part of
that gap, in `src/Ams.Analyzers` (B2):

- **AMS0001** - a route mapped from an `IEndpoint` (`.MapGet`/`.MapPost`/`.MapPut`/`.MapDelete`/
  `.MapPatch`) whose fluent chain carries neither `.RequirePermission(...)` nor ASP.NET Core's own
  `.AllowAnonymous()` fails the build. **Corrected from B1's plan text**, which described this the
  way Association enforces it there - a `[RequiresPermission]`/`[AllowAnonymousOperation]` attribute
  on the HANDLER, checked by a `PermissionCheckDecorator` in the CQRS pipeline. This project has no
  such attribute or decorator: the authorization boundary here is the ENDPOINT (the rule above,
  "route claims (403)"; `adding-a-module.md`'s wiring checklist step 8, ".RequirePermission(...)" on
  the route). AMS0001 checks the mechanism this project actually uses. Same diagnostic id as
  Association's rule because it is the same rule - "every publicly reachable operation must declare
  who may call it" - applied at the boundary that enforces it here.
- **AMS0002** - fires on either of two conditions (widened at SEC-2, after a review found the
  original rule invisible to a handler that reaches Employee data through `UserManager` rather
  than a `DbSet<T>` property, and again at FIX-5, after a review found it invisible to any
  non-handler class regardless of what it read): (a) any method with a body - **not only a handler's, since FIX-5**
  (see below) - reads `DbSet<Employee>`, `DbSet<LeaveRequest>` or `DbSet<EmployeeLeaveEntitlement>`
  with no reachable `ApplyScope`/`EnsureInScopeAsync` call in that same method; (b) a handler's
  command/query type carries an `EmployeeId` member and no method in the class calls either gate.
  `ApplyScope` is call-by-convention in the source WPF app too, but a missed call there leaks to
  one desktop user, while behind an HTTP endpoint it leaks the whole workforce. A deliberate
  carve-out (e.g. `CancelLeave`'s own-request branch, which must not call `ApplyScope` - see
  H16/LEAVE-2) is suppressed with a standard Roslyn `#pragma warning disable AMS0002`, reason
  recorded in `PROGRESS.md`; see this file's own W4 tripwire (now split - handler suppressions vs.
  non-handler helper suppressions, FIX-5) if either count ever passes its own ceiling.
- **FIX-5 widened (a) past the handler-class boundary.** Before FIX-5, (a) additionally required
  the containing class to implement a CQRS handler interface, which made every non-handler class
  in the module - a plain static helper like `LeavePolicyValidation` or `AccessRails` - invisible
  to the rule regardless of what it read. Proved with a positive control before widening: moving a
  handler's own `DbSet<LeaveRequest>` read into a new non-handler static helper, leaving
  `ApplyScope` behind in the handler, built clean at HEAD; the same control fired the diagnostic
  once (a) no longer required a handler class. Five non-handler suppressions followed from the
  widening: `AccessRails` (org-wide "does anyone still hold this permission" query, must not be
  narrowed by `ApplyScope`), `EffectivePermissionService`/`TokenSessionValidator` (authentication
  infrastructure - the id is always the already-authenticated caller's own, never an arbitrary
  target), and `LeavePolicyValidation`'s three methods (every caller has already authorised the
  employee before delegating there). **`LeaveRequestCreation.CreateAsync` was deliberately left
  unsuppressed and firing through the rest of FIX-5** - its caller (`CreateLeaveForEmployeeHandler`)
  was the actual gap; suppressing the helper first would have covered a real hole rather than
  fixing it. Closed in FIX-6, once the caller was scope-checked. **A residual blind spot remains
  even after widening**: (a) only ever looks at a `MethodDeclarationSyntax` ancestor, so a watched
  read inside a property getter, a constructor body, or a field/property initializer stays
  invisible - none exist in this codebase today. **Deliberately not narrowed to "a type declared
  in `Hr.Application`/`Hr.Infrastructure`"** - those two projects are the only ones carrying this
  analyzer as a `ProjectReference` (`OutputItemType="Analyzer"`), so such a check would be a no-op
  that reads as protection it does not add.
- **`AccessRails.cs`'s own pre-FIX-5 doc comment claimed it was "not an AMS0002 suppression - the
  analyzer only inspects a handler's own `HandleAsync` itself, never call targets it invokes" -
  already wrong before FIX-5, not only after it.** Condition (a) walked to the nearest enclosing
  `MethodDeclarationSyntax` (any method on the containing class, not only `HandleAsync`), and
  condition (b) ran `CallsScopeGate` over the whole class declaration; the file's actual invisibility
  came from being a plain static class, never a handler, not from any per-method scoping the old
  comment implied. Corrected in FIX-5 to a real, documented `#pragma` suppression. Its underlying
  reasoning stays true and load-bearing: an org-wide "does anyone still hold this permission" query
  must never be narrowed by `ApplyScope` the way an `HR.Employees.*` list query is.
- **`AdminSeeder`'s `userManager.Users.AnyAsync(...)` stays invisible to (a) even after the FIX-5
  widening, and this is fragile, not robust.** (a) tests `property.Type is INamedTypeSymbol { Name:
  "DbSet" }`; `UserManager<Employee>.Users` is `IQueryable<Employee>`, not a literal
  `DbSet<Employee>` property, so it never matches. One keystroke - switching that read to
  `db.Users` - would turn it into a diagnostic whose correct answer is a suppression (seeding is
  org-wide by definition), not a scope call. The same class of fragility as the `Leave` →
  `LeaveRequest` rename noted below (`ScopedSetTypeNames` matched by simple type name, not a real
  type reference) - recorded here so it is not rediscovered as a surprise by a future session.

Both are verified positive-control style (`adding-a-module.md`'s standard): inject the violation,
confirm the build fails naming the exact diagnostic at the exact location, fix it, confirm green.
An analyzer never seen to fire is not one anyone has shown to work.

Everything else is verified by hand, every session, and reported as observed - not as expected.

## Session-plan correction: B4 retired, folded into H1/H8

The plan's B4 ("the request identity seam") specified `Hr.Contracts.IEmployeeContext`, implemented
in `Hr.Infrastructure` by querying `Department.ManagerId`. That cannot execute as its own
pre-Phase-H session: `Hr.Contracts` and `Hr.Domain.Department` do not exist until H1, and querying
`Department` needs `HrDbContext` (H2). Found when H1 was about to start and B4 turned out to have
no project to put anything in.

**Fix:** `IEmployeeContext`'s interface is declared in `Hr.Contracts` as part of **H1** (it costs
nothing extra there - one more interface alongside the entities). Its implementation
(`EmployeeContext : IEmployeeContext` in `Hr.Infrastructure`) lands in **H8**, registered
alongside `ApplyScope` and the scope decorator - H8 is the first and only real consumer, so this
is where it was always going to be exercised for the first time regardless of which session
"owned" writing it. No functionality is lost; only the session boundary moves. 20 sessions total
now (B1-B3, H1-H17), not 21.

## Intentional divergences from dms-modular - do not "fix" them

| Divergence | Why |
|---|---|
| One module owns HR **and** Identity | Association's D4. `Employee : IdentityUser<Guid>` stays one entity - both the HR record and the login. No `ApplicationUser`, no `AppUserId`, no cross-schema FK, no `IUserProvisioning`/`IUserAdministration`/`IUserDirectory`. |
| Identity keys are `Guid`, not `string` | Association is `IdentityUser<Guid>` throughout; every FK is a uuid. A type parameter on `IdentityDbContext<...>`, breaks no rule. |
| Permission strings keep their `HR.`/`Identity.` prefixes | Association's constants are already `Module.Entity.Action`, seeded, referenced by existing role claims. Renaming them buys nothing. |
| Error descriptions are localized | Arabic-first rule above; dms-modular has no equivalent. |
| No tests, no architecture tests | See above. |

## Answered questions

Four blocked the early sessions; answered before B1 (full reasoning in the plan document used to
build this repository):

| # | Question | Answer |
|---|---|---|
| 1 | Leave-day counting without holidays/schedules | **Superseded by LEAVE-2** (post-plan remediation): the whole leave domain this answer describes - `WorkingDayPolicy`, `LeaveBalanceCalculator`, per-day rows, working-day exclusion - was deleted and rebuilt from scratch as vacations/unpaid leave/hourly permissions with no working-day concept at all. Kept here as a historical record of the original H1-H17 plan's answer, not as current fact - see PROGRESS.md's LEAVE-2 entry for what replaced it. |
| 2 | One department per employee, or many | One. `Employee.DepartmentId` is a non-nullable `Guid` in the source; FR-EMP-001 requires it; no join table exists anywhere in the source. |
| 3 | Arabic collation in Postgres | Deterministic ICU `ar-EG` on AR/EN name columns (`CREATE COLLATION ... provider = icu, locale = 'ar-EG', deterministic = true`). Deterministic, not non-deterministic - a non-deterministic collation would give literal case-insensitive comparison, but Postgres then refuses `LIKE`/pattern-op indexes on those columns, and FR-EMP-009 requires Arabic name search. Case-insensitivity is done explicitly with `ILIKE` or a `lower()` functional index. |
| 4 | File storage for profile images and contracts | Server disk under a configured root, FR §21 layout (`<root>/<module>/<entity>/<entityId>/<guid>.<ext>`), metadata rows in the database, nothing ever deleted from disk (BR-007). |
| H1 gap | Job title / contract type permissions | FR §4.1 declares none. The source code's own ruling: gate admin CRUD on `Settings.View`/`Settings.Update` (borrowed - see below), and the read-only picker on `HR.Employees.View`. No invented constants. |
| Follow-on | `Settings.*` ownership | Declared by `Hr.Contracts` on loan (they belong to Notification/Settings in the source, which is out of scope here). When a Settings module is eventually built, `PermissionCatalog` de-duplicates by string rather than HR losing the constants outright. |

## H1 corrections to the plan, made while building it

- **13 entities, not 14/15.** No `AppRoleClaim` - Association's own `HrDbContext` uses stock
  `IdentityRoleClaim<Guid>` directly (verified against its source; the original plan assumed a
  custom type without checking). No `PermissionCatalogEntry` (B1's decision, unchanged). No
  `LoginAccessPolicy` - `Hr.Domain.Access.LoginAccessEvaluator` turned out to be entirely
  attendance-gated-login logic (holidays, work schedules, check-in state via
  `WorkingDayEvaluator`/`AttendanceEvaluator`), which does not survive the attendance scope trim.
  What survives is a plain key-value `Setting` entity (password policy, access policy - H7's
  `Policy` feature), matching Association's own `shared.Settings` shape.
- **Nothing in `Hr.Domain` is `public`.** The plan's H1 verification text said "the only public
  types are those their Identity base types force public" - wrong: C# derived-type accessibility
  is independent of the base type's, so deriving `IdentityUser<Guid>`/`IdentityRole<Guid>` forces
  nothing. Every type in `Hr.Domain` is `internal`.
- **`Employee.ChangeStatus` and `UserPermissionOverride.Grant`/`Deny`/`ChangeGrant` return
  `Result`, not exceptions**, for FR-EMP-006's illegal-transition case and G7's already-lapsed
  case - both are expected business failures a real caller can trigger (not input-shape problems
  a validator should have already caught), so CLAUDE.md's own rule applies: `Result`, never
  thrown. A blank-string/empty-Guid check stays a thrown `ArgumentException` throughout - that is
  a contract violation by the caller (the command's own FluentValidation should never let a blank
  name reach the domain), not a business-state fact. **Superseded by DR (see `## DR` below): no
  domain throws any more, guards included - kept here as history.**
- **`Entity.IsActive`/`SetActive` is used, not shadowed.** `Department`'s own `IsActive` and a
  first draft of `RefreshToken.IsActive` both hid the base member under a `new` the formatter
  added silently - `Department` now calls the inherited `SetActive(bool)`; `RefreshToken` renamed
  its check to `IsRevoked` (different meaning entirely - revoked vs soft-deleted - and hiding the
  base member under the same name would have made that invisible in code).

## H3 corrections to the plan, made while building it

- **AMS0001 gained a third gate.** `.RequireAuthorization()` (bare, no policy) now satisfies it
  alongside `.RequirePermission(...)` and `.AllowAnonymous()`. `ChangePassword`/`RevokeToken` are
  a genuine third category - authenticated caller, no permission to check - that the analyzer had
  no honest way to express before H3. Not a loosening: a bare `RequireAuthorization()` is never a
  substitute for `RequirePermission(...)` on an endpoint touching another employee's data, and the
  analyzer's own message says so.
- **A failure-path write that must survive `Result.Failure` needs an isolated `IServiceScope`, not
  the ambient `HrDbContext`.** `BuildingBlocks.Behaviors.DomainEventDispatchDecorator<TContext>`
  wraps every command handler in one transaction and rolls it back on `Result.Failure` - correct
  for ordinary business failures, but silently fatal for a handler whose failure branch has an
  intentional persisted side effect. Found in H3 two ways at once: `RefreshTokenHandler`'s reuse-
  detection revoke-chain, and `LoginHandler`'s `AccessFailedAsync` lockout counter - both called
  `SaveChangesAsync` inside a branch that returns `Result.Failure`, both writes were silently
  undone by the outer rollback (confirmed: SQL log showed the real `UPDATE` and a non-zero row
  count, then a query one line later showed the database unchanged). **Fix, and the pattern for
  any future handler in the same shape:** resolve a second `HrDbContext` (or
  `UserManager<Employee>`, etc.) from a fresh `IServiceScopeFactory.CreateScope()` and write
  through that instead - a distinct connection with no ambient transaction, so its own
  `SaveChangesAsync` commits immediately regardless of what the outer decorator later does. Full
  writeup, including the re-verification, in `PROGRESS.md`'s H3 entry, finding 1. **Check this
  deliberately in every later session with a failure-path write** - H12's `ResetPassword`/
  `Unlock`/`AssignRoles`/`AssignPermissions`, H16's leave state machine - rather than assuming a
  clean pattern, since the SQL log and the row count both look correct and only a read taken
  strictly after the request completes shows the truth.

## H4 corrections to the plan, made while building it

- **Roles is 10 operations, not the plan's placeholder 8.** Association's `IRoleService` exposes
  `GetRoles`/`GetRole`/`GetRoleMembers`/`CreateRole`/`UpdateRole`/`DeleteRole`/`SetRolePermissions`
  (gated `Identity.Roles.*`) plus `GetEmployeeRoles`/`AssignRole`/`RemoveRole` (gated
  `HR.Employees.AssignRoles`). `ACCESS-MANAGEMENT.md` §5.1 itself omits `GetEmployeeRolesAsync` -
  code wins per this file's own rule above. Built all 10; dropping either "get" query would have
  left H11-13's employee-detail screen with no contract-respecting way to read an employee's
  roles. Same class of correction as H1's 41-not-34 permission count.
- **`Identity.Roles.AssignPermissions` gates nothing directly.** It is never a
  `.RequirePermission(...)` argument anywhere - `SetRolePermissionsCommand` is gated on
  `Identity.Roles.Update`. `AssignPermissions` is purely an internal capability check: what G1/G3/G8
  protect the last holder of, and the escape hatch G5-extension/G6 test for (`currentUser.HasPermission(AssignPermissions)`
  bypasses the "can't elevate a role you belong to" and "can't grant beyond your own permissions"
  restrictions). Do not add a route gated on it - there isn't supposed to be one.
- **`AppRole` now implements `IAuditable`; Association's six explicit role audit events
  (`RoleCreated`/`RoleUpdated`/`RoleDeleted`/`RolePermissionsChanged`/`RoleAssigned`/`RoleRemoved`)
  are not ported.** This codebase's audit trail is `ChangeTracker`-diff-based
  (`AuditSaveChangesInterceptor` sweeping `IAuditable` entries, B2), not domain-event-based -
  `IAuditable` alone gets role changes into `shared.audit_logs` with no new mechanism needed. A
  deliberate divergence, not a gap: don't go looking for those six event types anywhere.
- **`AspNetRoleClaims` needed its own `IEntityTypeConfiguration` in H4, not H2** - nothing wrote a
  role claim before this session, so the gap against `schema.generated.sql`'s
  `CK_RoleClaims_Type`/`UX_RoleClaims` went unnoticed until now. `ClaimType` is pinned to
  `BuildingBlocks.PermissionClaim.Type` ("permissions") - this repo's own established constant,
  already read by H3's `EffectivePermissionService` - not Association's "permission" (singular).
  New migration `H4RoleClaimConstraints`.
- **A guard-rail check that reads `DbSet<Employee>` to answer an org-wide security-invariant
  question (`RoleAccessRails`, G1/G8) belongs in a plain internal helper, never inline in a CQRS
  handler.** This is correct on the merits: "does anyone org-wide still hold this permission" must
  not be narrowed by H8's future `ApplyScope` the way an `HR.Employees.*` list query will be.
  **Correction, FIX-5: the claim that this made the check "not an AMS0002 suppression" was wrong
  even at the time it was written, not only after FIX-5 widened the analyzer.** The analyzer never
  inspected only a handler's `HandleAsync` body specifically - condition (a) always walked to the
  nearest enclosing method on the containing class, whatever it was named, and condition (b) always
  ran over the whole class. `AccessRails` was invisible only because it was a plain static class,
  never a CQRS handler - a fact FIX-5 removes as an escape. It is now a real, documented
  `#pragma warning disable AMS0002` on the class, for the reasoning in this bullet's first sentence.

## Testing-methodology note (H4)

Arabic text passed as an inline literal inside a `curl -d '...'` argument, through this session's
Bash tool, arrives corrupted (`????`) at the database - confirmed not an application bug by
writing the identical JSON to a real UTF-8 file and sending it via `--data-binary @file` instead,
which round-trips correctly. Any future session that needs to POST Arabic content by hand: write
the payload to a file first, never inline it in a shell command.

## Testing-methodology note (B1.1-5)

Restating and extending H4's own note above, as a durable rule rather than a one-off finding:
live test writes must send UTF-8 JSON from a file (`--data-binary @x.json`, with
`Content-Type: application/json; charset=utf-8`) or generate the request body from node - never
Arabic inline in a Windows shell `curl -d '...'` argument. Several rows already in this dev
database (`SPLIT-WH`, `KPROOF-WH1`, and a handful of `EMP_*` names) were corrupted to `????` by
exactly this mistake in earlier sessions, repaired via `PUT` requests using the file-based method
(never deleted, BR-007) - see PROGRESS.md's `## B1.1` entry for the repair record.

## H5 corrections to the plan, made while building it

- **`AccessRails.cs`, not `RoleAccessRails.cs`.** H4 named the G1/G8 shared helper after its first
  consumer; H5 added a permission-override-side check to the same file and renamed it to match
  Association's own single shared `AccessRails.cs` - several call sites across both Roles and
  Permissions need the identical "does anyone else still hold this permission" logic.
- **A second, explicit BR-007 exception: `ResetOverrideCommand` hard-deletes the override row.**
  Association's own `CLAUDE.md` names this exception explicitly (an override is a recoverable
  exception record, not the business fact BR-007 protects) - recorded here too, alongside H4's
  role-claims replace-all.
- **G1/G8 gap closed, not ported: `ResetOverrideCommand` is now guarded the same way
  `DenyOverrideCommand` is.** The source only checks "would this leave zero holders of
  `Identity.Roles.AssignPermissions`" on the deny path, not on reset (a hard delete of a permanent
  grant has the identical effect). This port checks both. Verified by hand - see PROGRESS.md's H5
  entry, verification #15.
- **G6 only gates grants, never denies** - denying a permission beyond what the actor holds is not
  a lateral-escalation risk (Association's own stated reasoning, carried over unchanged).
- **Watch for a permission's own `ImpliedBy` chain when picking guard-rail test fixtures.**
  `HR.Employees.AssignPermissions` is itself `ImpliedBy: "HR.Employees.View"` - an actor holding
  `AssignPermissions` also effectively holds `View` through implication, which made an early G6
  test fixture pass when it looked like it should have failed. Not a bug; check
  `GetPermissionCatalogQuery`'s `impliedBy` field before choosing "a permission the actor doesn't
  hold" for any future test in this area.
- **`UserManager.Users`/`GetUsersInRoleAsync` (typed `IQueryable<Employee>`) vs.
  `HrDbContext.Users` (typed `DbSet<Employee>`) is a real, general way to read across the whole
  employee table from an admin operation without entering AMS0002's watched shape** - the
  analyzer's check is a literal type-name match on `DbSet`, not a broader "touches Employee data"
  check. Used for H4's `GetRoleMembersHandler` and H5's `GetEmployeePermissionPickerHandler`; keep
  reaching for `UserManager`'s own query surface over a raw `HrDbContext.Users` access whenever an
  operation is legitimately org-wide (not something H8's `ApplyScope` should narrow) rather than
  suppressing the analyzer.

## H6 corrections to the plan, made while building it

- **Seeding runs on every host boot here, unlike Association.** Association's seeding is a
  separate, manually-invoked migrator executable (`Ams.DbMigrator`) - `IModule` in the source has
  no seeding hook, and its idempotency (`INSERT ... WHERE NOT EXISTS` per row) was designed for "a
  human re-runs the tool," not "runs unattended on every cold start." This repository's own
  `IModule.SeedAsync` (B3) already committed to the latter; H6's five seeders are each
  independently idempotent existence-check-then-insert units with no cross-seeder transaction or
  "already seeded" flag - verified safe under a real repeated-boot test (PROGRESS.md's H6 entry).
- **No committed fallback admin password.** Association's `AdminSeeder` falls back to a hardcoded
  constant when `AMS_ADMIN_PASSWORD` is unset (a deliberate, documented trade-off for a
  human-attended installer, explicitly not applicable to an unattended container). This port's
  `AdminSeeder` throws instead, the same fail-fast shape as B3's `JwtSettings:Key` check, only
  when an admin genuinely doesn't exist yet - `AMS_SEED_ADMIN_PASSWORD`, already reserved for this
  since B3.
- **`RoleClaimSeeder` re-asserts every default permission on every boot, including one an admin
  has since deliberately revoked from a system role.** Confirmed by hand: revoking
  `HR.LeaveTypes.Create` from the HR role, then restarting, restored it. The seeder's "add what's
  missing" diff cannot distinguish "never granted" from "removed" - this matches Association's own
  seeder's actual behavior, not a regression. A durable per-employee denial needs H5's override
  mechanism, not a role-level edit of something this seeder still lists as a default.
- **Seeded-data trims, all for the same reason (the underlying feature/module is out of scope):**
  `LookupSeeder` drops Association's `WorkSchedules` block entirely; `RoleSeeder` drops the two
  non-system Inventory roles; `RoleClaimSeeder`'s HR/Manager/Employee default lists drop every
  Attendance/Dashboard/Reports/Notification permission Association's originals name (they don't
  exist in this registry); `SettingsSeeder` seeds only the 8 keys this repository actually reads,
  not Association's ~40.

## H7 corrections to the plan, made while building it

- **Policy is 2 operations, not the plan's placeholder 4 - the plan over-counted this time,
  opposite direction from H4/H5.** `Identity.AccessPolicy.View`/`.Update` (`HR.AccessConfig.*` in
  the source) is declared in Association's permission registry but gates zero real handlers
  anywhere in the source - confirmed by grep across the whole WBF tree before writing anything.
  The only real Policy feature is password policy (`GetPasswordPolicyQuery`/
  `UpdatePasswordPolicyCommand`). The two `AccessPolicy` permission constants stay declared but
  unused, matching Association's own actual (not aspirational) state - do not invent an
  "AccessPolicy" endpoint to use them up.

## H8 corrections to the plan, made while building it

- **No `EmployeeScopeDecorator`/`IEmployeeScoped` - confirmed absent from Association's source by
  a dedicated grep pass, not assumed.** The real mechanism is `ScopeExtensions.ApplyScope` (a plain
  `IQueryable` extension, ported as planned) plus `ScopeGuard.EnsureInScopeAsync` (a static helper
  called inline from write-path handlers that need a second, tracked fetch) - never a CQRS pipeline
  decorator. Read paths chain `ApplyScope(...).Where(id == ...)` directly instead of calling
  `ScopeGuard` at all. See PROGRESS.md's H8 entry, finding 1.
- **`Ams.Analyzers` was never referenced by any real project - AMS0001/AMS0002 provided zero
  protection to the actual codebase from B2 through H7.** B2/B3's own positive-control proofs ran
  against scratch projects that added the analyzer reference and were then deleted; the reference
  never made it into `Hr.Infrastructure.csproj`/`Hr.Application.csproj`. Fixed at H8 - both now
  carry `<ProjectReference ... OutputItemType="Analyzer" ReferenceOutputAssembly="false" />` to
  `Ams.Analyzers.csproj`. If a future module or project is ever added, **check that it gets this
  reference too** - nothing else will catch its absence, by construction.
- **AMS0002 also accepts `EnsureInScopeAsync`** as a valid scope-call, alongside `ApplyScope` -
  `ScopeGuard`'s own callers don't call `ApplyScope` directly (a different method does).
- `IEmployeeContext` (H1's interface) is implemented as `EmployeeContext`, registered scoped in
  `HrModule.Register`. Its `IsScopeLimitedFor`/`ManagedDepartmentIds` are synchronous by the
  interface's own H1 contract but need DB reads - backed by genuinely synchronous EF Core calls
  (not `.Result`/`.Wait()` on a `Task`), cached once per request.

## H9 note for H11

`JobTitle`/`ContractType` reads (`GetJobTitlesQuery` etc.) are gated `Settings.View` only - H1's
doc comment on both entities also mentions a lower-privilege "picker" gate
(`HR.Employees.View`) for the Employee create/edit screen, but H9 didn't build a second endpoint
for it since that screen doesn't exist yet. When H11 needs a job-title/contract-type picker,
decide then whether `Settings.View` is actually wrong for that screen (most likely: yes, a
Manager filling in a new hire's job title shouldn't need Settings access) and add the
`HR.Employees.View`-gated read at that point - don't assume H9 already covered it.

## H12 corrections to the plan, made while building it

- **No `IDomainEventHandler` for `IStampInvalidatingEvent` existed anywhere in this codebase
  before H12 - the security-stamp-bump mechanism FR-ROL-005 depends on had never actually run.**
  `IStampInvalidatingEvent` (H1) and `DomainEventDispatcher<TContext>` (B2) both existed and both
  worked correctly; what was missing was any concrete `IDomainEventHandler<EmployeeStatusChanged>`/
  `IDomainEventHandler<EmployeeAccessRevoked>` registration to dispatch *to*. Invisible until now
  because nothing before H12 actually raised those events for real (`Employee.ChangeStatus`/
  `RevokeAccess` existed since H1, but no handler called them). Closed in
  `Hr.Application/Features/Employees/SecurityStampInvalidationHandlers.cs` - two thin handlers
  calling `UserManager.UpdateSecurityStampAsync`, running inside the same ambient transaction as
  the command that raised the event. Verified by hand: `SecurityStamp` genuinely changed in the
  database across a real `ChangeEmployeeStatus` call. Same class of finding, and same "verify by
  hand, every session" discipline that caught it, as H3's transaction-rollback bug and H8's
  analyzer-wiring gap - see PROGRESS.md's H12 entry for the full writeup. **Check for this same
  shape of gap whenever a later session is the first to actually raise an event type that an
  earlier session only declared** - a marker interface and a dispatcher both compiling and working
  is not evidence that anything is listening.
- **No `ScopeGuard`/`ApplyScope` call and no G5 self-modification check on Grant/Revoke/
  ResetPassword/Unlock - confirmed absent from Association's source, not omitted by oversight.**
  Only `ChangeEmployeeStatus` is scoped (via `ScopeGuard.EnsureInScopeAsync` against
  `HR.Employees.View`), matching the source exactly. G5 (self-modification) is scoped exclusively
  to Roles/Permissions in the source (H4/H5) and does not extend to Employee access management -
  an admin can revoke/reset/unlock/suspend their own account; only G1 (last
  `Identity.Roles.AssignPermissions` holder) can stop them, and does, verified by hand against the
  H6-seeded admin.

## H13 corrections to the plan, made while building it

- **The plan's own text names an unresolved blocker for H13** (`HR-IDENTITY-MODULE-PLAN.md`'s open
  question #4: "file storage backend... blocks H13"). **Stale, not a real blocker** - already
  answered before B1, in this file's own "Answered questions" table (#4): server disk under a
  configured root, FR §21 layout, metadata rows in the database, nothing ever deleted from disk.
  Confirmed by H13's research pass to match what the WBF source itself actually does. A later
  session should trust this file's answered-questions table over the plan document's own
  occasionally-stale blocking notes, not re-open a question this file already settled.
- **The file-storage root (`FileStorageOptions.RootPath`) is bound from `appsettings.json`
  configuration, not a live-editable `Setting` row the way the source's own `Files.RootPath` is.**
  A filesystem root is deployment configuration (which disk, which mount) - the same category as
  `JwtSettings:Key` - not a business policy an HR admin tunes at runtime. The per-purpose size and
  extension limits (`Files.ProfileImageMaxMb`/`Files.MaxSizeMb`/`Files.AllowedExtensions`) DO stay
  `Setting`-table-driven, matching the source, because those genuinely are policy.
- **A magic-byte content-signature check, ported even though neither FR-EMP-002/003 nor FR §21
  mention it anywhere.** Real, load-bearing source code (`FileStorage.cs`) rejects a file whose
  bytes don't match its claimed extension (an `.exe` renamed `.png` fails on content, not the
  extension string) for BOTH profile images and contracts. Confirmed by H13's research pass, not
  assumed from the docs - the FR documents being silent about a check does not mean the check
  should be dropped when the source code itself demonstrably enforces it.
- **A previously-shipped IDOR in the source itself, closed here from the start rather than shipped
  and fixed later.** The source's own file-listing read (`ListFilesAsync`) originally took an
  employee id with no scope check at all - fixed in the source at a later date, found by H13's
  research pass, not assumed. Every H13 operation, including the read-only
  `GetEmployeeFilesQuery`, calls `ScopeGuard.EnsureInScopeAsync` before touching a row.
- **Chunked, size-bounded stream reading (`Hr.Infrastructure/Files/BoundedStreamReader.cs`) and
  `.DisableAntiforgery()` on every upload route are NEW hardening for this web port, not ports of
  source logic.** WBF is a WPF desktop app that reads an already-local file whole via
  `File.ReadAllBytesAsync` before any command runs - there is no HTTP multipart stream to defend
  against there, and no antiforgery concept either. Recorded here so a later session doesn't go
  looking for a WBF equivalent that was never going to exist.

## H14 corrections to the plan, made while building it

- **WBF's own LeaveTypes admin surface has 3 real operations (Create/Update/GetList), not the
  plan's 4** - no `GetLeaveTypeQuery`/GetById and no Delete/Deactivate command exist anywhere in
  the source (`IsActive` travels with `Update` - no separate soft-delete column, no second
  permission). The 4th operation this session built (GetById) rests on a DIFFERENT, weaker
  foundation than a WBF citation: this project's own H9 precedent (JobTitle/ContractType each got
  a GetById beyond WBF's own shape there too). Not the same class of error as Roles (8→10) or
  Policy (4→2) - those were outright miscounts with no supporting precedent anywhere in this
  codebase; this one is a deliberate, precedent-based extension, recorded as such rather than
  presented as a literal source citation.
- **`LeaveType.NameAr` uniqueness is a real, caller-side check** (`LookupErrors.NameTaken`,
  H14) - `Hr.Domain.LeaveType`'s own H1 doc comment already said "uniqueness is validated by the
  caller, not here," three sessions before anything actually checked it. **H9's JobTitle/
  ContractType handlers have no equivalent check at all** - a real, now-documented gap in already-
  committed H9 code, left alone (out of H14's scope to retouch it) rather than silently assumed to
  behave the same way LeaveType now does.

## H15 corrections to the plan, made while building it

- **"Request" and "Create" are genuinely two distinct source operations sharing one creation
  path** - `HR.Leaves.Request` (self-only, the check lives entirely in the handler - nothing else
  in the stack stops it from naming someone else) and `HR.Leaves.Create` (HR/Admin, no self/scope
  check at all, same reasoning as H11's Employee Create). Not a plan-invented split.
- **"Get"/"GetList" have no literal 1:1 WBF match - the one real gap in H15's own plan naming.**
  WBF has no single-record "get one leave" query anywhere, and splits list access into a
  Pending-only "approvals inbox" (`Leaves.Approve`-gated, H16 territory) and a non-Pending
  "history" (`Leaves.View`-gated). **H15 instead builds one unified `Leaves.View`-gated,
  optionally status-filtered list plus a GetById** (the latter on this project's own H9/H14
  precedent, not a WBF citation) - a documented design decision, not a literal port. See
  PROGRESS.md's H15 entry for the full reasoning. A future H16 session building the Pending-only
  approvals inbox should treat that as its own new query, not assume H15 already built it.
- **No balance check anywhere in Leave creation, confirmed absent from the source itself.**
  FR-LVE-008's text reads as if insufficient-balance rejection happens at request time; the actual
  source only checks balance sufficiency at Approve (H16). The source wins per this file's own
  rule above - `LeaveErrors.BalanceExceeded` (declared since H1) stays unused until H16.
- **FR-LVE-003's auto-approval (`RequiresApproval = false`) calls the SAME `Leave.Approve` method
  H16's manual approve will use**, with the requester as decider - `Leave.Approve`'s own H1 doc
  comment already named this as the one legitimate self-approval, confirmed exercised for real
  here (not just read in source): the auto-approved leave's `LeaveDay` rows carry `Approved`, not
  `Pending`, matching the source's own insert-after-decide ordering.

## H16 corrections to the plan, made while building it

- **A real bug, found by hand-verification and fixed before commit: the balance recompute
  (`RefreshUsedDaysAsync`) must run AFTER `SaveChangesAsync` has persisted the leave's own status
  change, not before.** It recomputes by querying `db.Leaves` back from the database, and EF Core
  does not auto-flush a pending change before a new LINQ query - the first implementation called it
  immediately after `leave.Approve(...)` with nothing saved yet, so every approval's own leave was
  invisible to its own recompute and `UsedDays` stayed `0`. Fixed by matching the source's own real
  two-phase-save shape (save the status change first, then recompute, then save the balance write
  and the outbox row) - this was never a stylistic choice in the source, it is functionally
  required by the recompute's query-based design. Both saves still join the same ambient
  transaction, so the handler remains one atomic unit. **Any future handler that recomputes a
  derived value by querying the same table it just wrote to must save first** - the same class of
  ordering trap, worth checking deliberately the way H3's isolated-scope check already is.
- **Approve and Reject scope-check via `ApplyScope` chained into the fetch, exactly like a manager
  holding `HR.Leaves.Approve` (their own default role claim) is confined to their managed
  departments** - this needed a direct read of `LeaveApprovalService.cs`'s `ApproveAsync`/
  `RejectAsync` bodies to confirm; a first pass summarizing the research focused on Cancel's
  distinctive own/other branching and did not make this explicit for Approve/Reject.
- **Integration events (`LeaveApproved`/`LeaveRejected`/`LeaveCancelled`) are published via
  `db.Outbox().Enqueue(...)`, not domain events off `Leave.AddDomainEvent`** - the source itself
  has zero domain-event indirection here, publishing straight from its service after each
  transition. Not an H12-shaped gap: `OutboxProcessor` already treats zero registered consumers as
  a successful no-op by design, so publishing with nothing listening yet is correct, not dormant.
- **A fourth source event, `LeaveBalanceRecalculated`, was deliberately not ported** - not named in
  this project's own plan text, and more naturally H17's territory. If a future session needs it,
  build it against a real consumer, not speculatively now.
- **The source's own per-employee balance row lock (H12-era in WBF, `UPDLOCK`/`HOLDLOCK`
  serializing two concurrent approvals) was not ported** - a disclosed simplification, matching
  this project's already-established last-write-wins posture (H10's Department) rather than
  introducing pessimistic-locking infrastructure nothing else in this module uses.

## H17 corrections to the plan, made while building it (final session)

- **`OverrideBalance` (editing `LeaveBalance.EntitledDays`) and `RecalculateBalance` have no WBF
  source at all** - not miscounted or misnamed the way earlier sessions' plan corrections were,
  genuinely absent (confirmed by grepping the whole WBF tree). Only `GetBalances`
  (single-employee flavor) is a real port; the other two are new work, built only after asking the
  user to resolve three genuinely open design questions (GetBalances' scope given the Reports
  module is cut; whether OverrideBalance needs a mandatory reason; what RecalculateBalance actually
  does and what gates it) rather than inventing answers - see PROGRESS.md's H17 entry for the
  questions and answers in full.
- **`LeaveBalance.SetEntitledDays` changed shape**: now `Result SetEntitledDays(decimal, string
  reason)` - mandatory reason (this project's own H5 precedent, not a WBF citation), and converted
  from throwing `ArgumentOutOfRangeException` to returning `Result` for a negative value, matching
  `LeaveBalance.Create`'s own existing `Result`-based validation for the identical invariant. A
  brand-new row still requires a strictly positive entitlement (`LeaveBalance.Create`'s own
  unchanged H1 invariant); an EXISTING row can be overridden down to exactly zero via
  `SetEntitledDays` - a deliberate, documented asymmetry, not a bug.
- **A real bug found only by calling the endpoint, not by a clean build**: `GetEmployeeLeaveBalances`'s
  first version ordered a LINQ query by a property on an already-projected record
  (`LeaveBalanceItem.LeaveTypeNameAr`), which EF Core cannot translate to SQL - a `500` at runtime.
  Fixed by ordering the raw joined tuple before the final `Select`. A reminder that this project's
  "no tests, verify by hand every session" posture exists specifically because a clean
  `dotnet build` proves the code compiles, not that a query executes.

**The plan is complete as of this session: B1-B3, H1-H17, 21 sessions total.**

## Post-plan remediation

A dedicated implementation review (`HR-IDENTITY-IMPLEMENTATION-REVIEW.md`, kept outside this
repository at `D:\Freelance\Association\Claude outputs\`) found the authentication layer defective
in ways that made revocation largely ineffective, plus a scope-coverage gap the AMS0002 analyzer
cannot see structurally. Remediation runs in five parts (A/B/C/D/E), each its own commit, worked
strictly in order so nothing fixed in an early part is deleted by a later one (Part C rebuilds the
leave domain from scratch; do not add scope checks to `OverrideLeaveBalance`/
`RecalculateLeaveBalance` in Parts A/B - they don't survive Part C).

## SEC-1 corrections to the plan, made while building it

- **The review's own H-1 finding mischaracterised `GrantEmployeeAccess` as already scope-checked.**
  It is not - both `GrantEmployeeAccessHandler` and its generated-password twin are unscoped,
  symmetrically with `RevokeEmployeeAccess`; the handler's own doc comment says so explicitly. The
  review has been corrected. Scoping all of them is Part B's job (14 handlers, not the review's
  original 9 - see PROGRESS.md's SEC-2 entry when it lands).
- **`AddJwtBearer`'s default `MapInboundClaims = true` renames the token's `sub` claim to
  `ClaimTypes.NameIdentifier` before any `OnTokenValidated` handler runs.** A new per-request
  revalidation hook that reads `JwtRegisteredClaimNames.Sub` off `context.Principal` finds nothing
  and fails every request - caught only by calling a real endpoint with a real token, not by a
  clean build. `JwtProvider.ValidateToken`'s own doc comment and `HttpCurrentUser` already knew
  this; the new code (SEC-1/A2) didn't at first. Read `ClaimTypes.NameIdentifier` instead, same as
  every other place in this codebase that resolves the caller's id from claims.
- **A transient database error inside a per-request revalidation check must fail closed with `503`,
  never `401`.** `401` tells every well-behaved client its token is invalid and to re-authenticate -
  during a real outage that turns one Postgres blip into a synchronized mass re-login storm against
  a database that is already down. Kept as a distinct exception type
  (`TokenSessionUnavailableException`, `Api/Authentication/`) mapped to `503` in `OnChallenge`,
  never folded into the generic `401` path.
- **`Employee.Create`'s `LockoutEnabled = true` fix and its companion one-time data migration
  (`A1LockoutAndRefreshStamp`'s `UPDATE ... SET "LockoutEnabled" = true`) are two different things
  with two different lifetimes.** The domain fix survives Part C11's migration regeneration; the
  data-fix SQL does not need to and is not carried forward - the regenerated schema starts with no
  rows to fix.

## SEC-2 corrections to the plan, made while building it

- **The prompt's Part B list of 9 employee-targeted commands was incomplete - it is 14.** Also
  unscoped, confirmed by grep before writing anything: `GrantEmployeeAccess` and its
  generated-password twin, `GetEmployeeRoles`, `GetPermissionMap`, `ExplainPermission`. All 14 now
  scope-checked; see PROGRESS.md's SEC-2 entry.
- **`ApplyScope`'s department branch excludes the caller from their own managed-department query by
  construction - fixed once, in `ScopeGuard.EnsureInScopeAsync` itself (R1), not at each of the 21
  handlers that now call it.** `employeeId == employeeContext.EmployeeId` short-circuits to success
  before `ApplyScope` ever narrows anything. Without this, adding a scope check to a handler a
  manager legitimately needs to call on their own record (reset their own password, read their own
  roles) turns "scope-check this" into "break this for the person scope-checking themselves." Two
  handlers needed an explicit self-LOCKOUT guard on top, not a G5 - `RevokeEmployeeAccess`
  (`EmployeeErrors.CannotRevokeOwnAccess`) and `ChangeEmployeeStatus`
  (`EmployeeErrors.CannotChangeOwnStatus`, a second route to the identical
  `HasSystemAccess`-clearing risk) - because R1 makes self always pass the scope check and nothing
  else stops these two specifically.
- **AMS0002's `ScopedSetTypeNames` set is matched by simple type name, not a real type reference -
  `"Leave"` was retired to `"LeaveRequest"`/`"EmployeeLeaveEntitlement"` in SEC-2, ahead of LEAVE-2
  actually renaming the aggregate.** Left as `"Leave"`, the analyzer would have gone silently blind
  across the entire rebuilt leave domain the moment the type was renamed - the same "quiet analyzer"
  failure CLAUDE.md's own `## No tests` section warns about, occurring inside the very session meant
  to fix it. Caught by the plan-review round before any code was written; check this same class of
  gap in any future analyzer-adjacent rename.
- **AMS0002's suppression count is a tripwire, not just a running total: if it ever passes eight,
  the rule is matching the wrong thing and needs narrowing, not more `#pragma`s.** SEC-2 landed at
  5 permanent (`CreateEmployee`, `GetMyProfile`, `GetMyLeaves`, and two new - `ChangePassword`/
  `RevokeToken`, whose `EmployeeId` is never bound from the request, only from the caller's own
  claims) plus 2 explicitly temporary ones in the leave folder that LEAVE-2 was expected to delete
  outright (`RequestLeave`, `CreateLeaveForEmployee`). **Correction, LEAVE-2:** the temporary two
  did not simply vanish when the files were rebuilt - `RequestLeaveHandler`'s rebuild avoided
  needing one at all (it now calls `ScopeGuard.EnsureInScopeAsync` after its self-check, a
  zero-cost call since R1's self-bypass short-circuits before any query), but
  `CreateLeaveForEmployeeHandler` kept one, now PERMANENT rather than temporary - it is genuinely
  org-wide by design (`HR.Leaves.Create` is HR/Admin-only, never scope-limited), the exact same
  shape as `CreateEmployeeHandler`'s own permanent pragma. Count after LEAVE-2: 6 permanent, not
  5 - still comfortably under eight, but the earlier "the temporary two disappear cleanly" framing
  was itself imprecise, corrected here rather than left to mislead the next session that goes
  looking for exactly two pragmas to vanish.
- **Correction, FIX-5: the ceiling is now two separate tripwires, not one running total.** FIX-5
  widened AMS0002's condition (a) past the handler-class boundary (see above, and `ScopeAnalyzer.cs`'s
  own doc comment), which made a `#pragma` on a non-handler helper class possible for the first
  time. Splitting rather than inflating one number:
  - **Suppressions on a CQRS handler** keep the original ceiling and the original rule verbatim: if
    that count ever passes eight, AMS0002 is matching the wrong thing and needs narrowing, never
    more `#pragma`s. Still 6 as of FIX-5 (unchanged by this session; FIX-6 brings it to 5 by
    removing `CreateLeaveForEmployeeHandler`'s pragma - see that session's own entry).
    **Correction, INV-FIX-0: this ceiling is per module, not solution-wide** - Hr's own count
    (this bullet) and Inventory's (`## INV-FIX-0` below) are each checked against their own
    ceiling of eight, an owner decision made when merging FIX-5 into Inventory's branch would
    otherwise have put a single combined count (11) over it.
  - **Suppressions on a non-handler helper class** are a new, closed, enumerated list rather than a
    count: `AccessRails` (five individual per-method pragmas, one per method - see the post-review
    correction below), `EffectivePermissionService`, `TokenSessionValidator`, and
    `LeavePolicyValidation`'s three scope-reading methods (`ValidateHourlyAsync`,
    `ValidateAnnualAsync`, `ReadEntitlementAsync`, one shared `#pragma` around all three) - 4
    classes as of FIX-5. Adding to this list means naming the class and its reason here, in
    `CLAUDE.md`, not just incrementing a count. `LeaveRequestCreation.CreateAsync` was deliberately
    left OFF this list by FIX-5, still firing at three sites - its caller
    (`CreateLeaveForEmployeeHandler`) was the actual gap FIX-6 closes; suppressing the helper
    first would have papered over a real hole instead of fixing it.
  - **Correction, post-FIX-9 review: `AccessRails`' pragma was originally class-wide** (wrapping
    the class declaration itself), which silently exempted every future method added to the type
    too - the exact "quiet zone" shape FIX-5 exists to close, recreated one level down. Narrowed to
    five separate per-method pragma pairs, matching every other suppression on this list; a sixth
    method added to `AccessRails` later starts unsuppressed like anywhere else in the module.
- **FIX-6 closed the gap: `CreateLeaveForEmployeeHandler` now calls
  `ScopeGuard.EnsureInScopeAsync`, its own `#pragma` is removed, and
  `LeaveRequestCreation.CreateAsync` is added to the non-handler helper list above (5 classes) -
  both callers scope-check before delegating to it.** Handler-class suppression count: **5, not
  6** (`CreateEmployee`, `GetMyProfile`, `GetMyLeaves`, `ChangePassword`, `RevokeToken`). The prior
  "6 permanent, not 5" framing above was correct as of LEAVE-2 but is now stale - `CreateLeaveForEmployee`
  was never an invariant fact, only a fact about who the seed happened to grant `HR.Leaves.Create`
  to: `PUT /api/roles/{roleId}/permissions` and the per-employee override endpoints let an
  administrator move that permission onto a scope-limited role at any time.

## LEAVE-2 corrections to the plan, made while building it

- **A GiST `EXCLUDE` constraint violation raises PostgreSQL SQLSTATE `23P01`
  ("exclusion_violation"), not `23505` ("unique_violation").** The first cut of the overlap catch
  clause in `LeaveRequestCreation.CreateAsync` copied `23505` verbatim from the deleted domain's
  per-day unique-index catch, which was correct for THAT constraint type but not this one. Found
  only by actually performing C6's own required verification step - temporarily disabling the
  read-then-write pre-check and re-running - which turned what would have been a silent,
  undetected gap (the pre-check alone was carrying the whole guarantee) into an immediate `500`.
  Fixed to `23P01`, then the same disable/rebuild/restart/retry cycle repeated to confirm the
  corrected catch alone returns `Leave.Overlap` cleanly, before restoring the pre-check. The
  general lesson, not specific to this constraint: **a caught SQLSTATE code copied from a similar
  but not identical constraint type is worth verifying against the actual exception, not assumed
  transferable** - `23505` and `23P01` are both "something collided" from a caller's perspective,
  but they are different codes, and only one of them was being caught.
- **`ErrorMessages.resx`'s "every `Error.Code` gets an entry" convention does not extend to a
  parameterized `Error` factory method.** `ErrorMessages.TryGet` is a plain code-to-string lookup
  with no format-argument support, so a resx entry for e.g. `Leave.MaxHoursPerRequestExceeded`
  (built from a `decimal hours, decimal max` pair) would show a fixed Arabic string that ignores
  the real numbers - strictly worse than the English `Error.Description` fallback, which at least
  has them. This session added entries for every fixed-text `LeaveErrors`/new `EmployeeErrors`
  code and deliberately left the four parameterized ones (`RangeInvalid`,
  `MaxHoursPerRequestExceeded`, `MaxHoursPerMonthExceeded`, `AnnualBalanceExceeded`) alone - a
  future session adding a parameterized error should do the same, not add a resx entry that reads
  as translated but silently drops the actual values.
  **Correction, RV6 (INV-F12): stale since KS-A added `Error.Args`.** `ToProblem` now formats each
  argument into the localized template, so a parameterized error is written as a fixed `{0}`
  template plus `Args` (the `Warehouse.ManagedFromOtherModule` shape) WITH a resx entry in both
  languages. Seven codes were converted in RV6 (`Adjustment.DuplicateLine`/`StockChangedSinceCount`,
  `Distribution.EntitlementExceeded`/`InsufficientStockForReallocation`,
  `KitchenIssue.InsufficientStockForReallocation`, `MealDistribution.InsufficientStock`,
  `Production.InsufficientStock`). A new parameterized error uses `Args`, never `$"..."`. The HR
  `$"..."` codes (the four leave ones above, `Auth.PasswordTooShort`, `Department.CodeTaken`, …) are
  still exempt and still English-only - a recorded follow-up, not a rule.
- **Dropping the database for a migration regeneration (C11) also drops `shared.*` -
  `SharedDbContext`'s own tables are a separate migration set, on the same database, and do not
  come back on their own.** After `dotnet ef database drop`, both `HrDbContext`'s regenerated
  `InitialHr` AND `SharedDbContext`'s existing, untouched migration needed a fresh
  `dotnet ef database update` - caught by checking `\dt shared.*` came back empty immediately
  after the drop, not assumed. Any future full migration regeneration needs both `dotnet ef
  database update` calls, not just the one for the context being changed.

## FIX-1 corrections to the plan, made while building it

- **D1's own stated premise ("the retry loop is dead code because Postgres aborts the whole
  transaction on `25P02`") does not hold, confirmed by testing the untouched original code
  directly, not assumed.** EF Core 6+ automatically creates a savepoint before every
  `SaveChanges()` call after the first inside a user-managed transaction and rolls back to it
  automatically on failure - exactly the shape `DomainEventDispatchDecorator`'s outer
  `BeginTransactionAsync` plus a handler's own retry-loop `SaveChangesAsync` calls already produce.
  `CreateEmployeeHandler`'s retry already worked correctly with zero code changes (`git stash`
  isolated it back to HEAD and re-tested a real username collision through the live API before
  writing anything). No `EnableRetryOnFailure`/execution strategy is configured anywhere in this
  codebase (confirmed by grep), which rules out "the whole command silently retries" as a
  competing explanation. Do not add explicit `Database.CreateSavepointAsync`/
  `RollbackToSavepointAsync` calls to `CreateEmployeeHandler` in a future session - this was tried,
  proven unnecessary, and reverted (along with the `Microsoft.EntityFrameworkCore.Relational`
  package reference it required in `Hr.Application.csproj`, since the base `Microsoft.
  EntityFrameworkCore` package that flows in transitively does not carry the Relational-specific
  `IDbContextTransaction.CreateSavepointAsync`/`RollbackToSavepointAsync` extension methods).
- **The real bug behind D1's symptom: `Employee.Update`/`UpdateIdentity` used to re-derive
  `UserName == EmployeeNumber`("was this still a fallback") from the entity's OWN current state on
  every call, inside a loop that calls the same method more than once on the same tracked entity.**
  Attempt 1's failed candidate stays in the in-memory `UserName` property even though the database
  write itself rolled back, so attempt 2's re-check compares that already-failed value against
  `EmployeeNumber`, finds them unequal, and silently skips regeneration - resubmitting the
  IDENTICAL colliding string until the retry budget is exhausted. Fixed by computing the
  regeneration decision ONCE, before the loop's first attempt, and passing it in as an explicit
  `bool regenerateUserName` parameter instead of letting either method infer it internally. A
  reset-based fix (restore `UserName`/`NormalizedUserName` to their pre-loop values before each
  retry) was tried first and rejected: `UpdateIdentity` also reassigns `EmployeeNumber` itself on
  every call, which shifts the comparison's OTHER side too, so resetting only `UserName` is not
  sufficient there - the explicit-parameter fix is the only one correct for both call sites.
- **`UpdateEmployeeIdentity.cs` has always had its own 2-attempt retry loop - the plan's own text
  describing it as "catches once and returns" does not match the code.** Found only by reading the
  file directly while fixing D1's real bug, not by trusting the plan's characterization; it carries
  the identical fallback-regeneration defect as `UpdateEmployeeHandler`, doubly so given the
  `EmployeeNumber` reassignment noted above. Fixed in the same pass, since leaving a shared root
  cause broken in one of its two occurrences because the plan text described that occurrence
  incorrectly would defeat the point of finding the real bug at all.
- **D3's "mark a superseded profile-image row inactive on replace" was not implemented - a
  deliberate divergence from the prompt's literal text, not an oversight.** `Employee.
  ProfileImageFileId` already unambiguously identifies the current image (H13's own established,
  source-matching mechanism); marking a superseded row inactive would additionally hide it from
  `GetEmployeeFilesQuery` (which filters on `IsActive`), silently dropping real upload history from
  the API surface for no corresponding benefit. See PROGRESS.md's FIX-1 entry for the full
  reasoning. **Correction, FIX-3:** this reasoning was sound about the database but rested on a
  pointer no contract exposed - `ProfileImageFileId` appeared nowhere in `Hr.Contracts`, so a
  client had no way to actually read "which row is current." FIX-3 added it to `EmployeeDetail`,
  closing that gap without touching the divergence itself.

## FIX-2 corrections to the plan, made while building it (final session)

- **`RefreshToken`'s `xmin` concurrency token is "no migration needed under Npgsql" only in the
  sense that no DDL runs - a real migration file is still required, and the plan's own text is
  wrong about there being nothing to generate.** `dotnet ef migrations add` scaffolds a literal
  `AddColumn<uint>("xmin", ...)` for a new shadow property marked `IsRowVersion()`, and running that
  against the real database fails outright (`ERROR: column name "xmin" conflicts with a system
  column name` - Postgres reserves the name on every table already, confirmed by running the exact
  `ALTER TABLE` by hand before writing anything). The migration (`FIX2RefreshTokenXmin`) is kept,
  with both `Up()`/`Down()` hand-edited to empty bodies - it exists only so the EF model snapshot
  records the shadow property, not because any SQL needs to run. Any future session adding another
  Postgres system-column-backed shadow property (`xmin`, `ctid`, `cmin`/`cmax`, `tableoid`) should
  expect the identical scaffolding mismatch and the identical fix.
- **`Login`'s locked-account branch used to skip the dummy-hash PBKDF2 work entirely and return a
  status-distinguishable `Auth.AccountLocked`** - both a user-enumeration leak (a locked account
  was distinguishable from "no such user" without knowing the password) and a timing side-channel
  (an instant response versus one that costs real PBKDF2 time on every other path). Both branches
  now return `Auth.InvalidCredentials` and both do the dummy-hash work.
  `RefreshTokenHandler`'s own `AccountLocked` stays distinct deliberately - a caller presenting a
  valid refresh token has already proven possession of a secret stronger than a guessed password.
- **`ConnectionStrings:DefaultConnection` (with its committed `Password=postgres`) is no longer in
  `appsettings.json`** - removed to user-secrets, matching `JwtSettings:Key`'s existing shape.
  Both places that read it now fail fast with a message naming the exact `dotnet user-secrets set`
  command; a fresh clone needs all three secrets from `README.md` before `dotnet run` will start.
- **`FileStorage:RootPath`'s committed default moved from `"uploads"` to `"../ams-modular-uploads"`**
  - outside the Api project's own content root, so a deploy that replaces the content root wholesale
  does not destroy uploaded files. Resolved against `IHostEnvironment.ContentRootPath` explicitly
  now, not the ambient working directory.

**The plan is complete as of this session: B1-B3, H1-H17, SEC-1, SEC-2, LEAVE-2, FIX-1, FIX-2 -
26 sessions total.**

## FIX-3 corrections to the plan, made while building it

A dedicated implementation review of SEC-1 through FIX-2 (`818ba4b`) passed with a ship verdict and
three narrow findings, re-verified against the code before writing anything. Full writeup in
PROGRESS.md's FIX-3 entry.

- **The upload doc comments' "after `SaveChangesAsync` actually commits the row" claim was false -
  the exact overclaim pattern this codebase's own doc-comment sweeps exist to catch, found inside
  the remediation that introduced the mechanism.** `DomainEventDispatchDecorator` commits its
  ambient transaction only after the handler returns, so `FileStorage.Commit` (called once
  `SaveChangesAsync` merely *returns*, not once the transaction *commits*) can still run against a
  row a later step rolls back. FIX-1/D3's narrowing of the orphan window (any save failure down to
  a commit-path failure after a successful save) was real; only the comment overclaimed it.
  Corrected in `UploadProfileImage.cs`/`UploadContract.cs`/`FileStorage.cs` rather than building a
  post-commit action queue to close the window to zero - deferred until something else needs the
  same mechanism, not before.
- **`RefreshTokenHandler` does not, and should not, reject a refresh because
  `MustChangePassword` is set** - the one place this session's own review disagreed with the
  review's suggested fix, and correctly. The admin-reset case is already covered twice over
  (`ResetPassword` bumps `SecurityStamp`, rejected by the existing stamp-mismatch check; SEC-1/A3
  revokes the token outright); the only case left where refresh would see the flag set is a session
  already mid a forced change, whose access token is already restricted to one route by
  `TokenSessionRevalidation` - rejecting the refresh there strands the user instead of protecting
  anything. `AuthTokenResponse.MustChangePassword` reports the flag instead, so a client stops
  treating that route's 401 as an expired-token signal without a spurious full re-login being
  forced on it.

## FIX-4 corrections to the plan, made while building it

A review of FIX-3 (`c757c25`) passed with a merge verdict and two further narrow findings, one of
which is worth recording here. Full writeup in PROGRESS.md's FIX-4 entry.

- **F2's `ProfileImageFileId` fix (FIX-3) did not reach a manager or plain Employee viewing their
  own record - only `MyProfile` does, and it did not carry the field.** `GetEmployeeHandler`
  chains `ApplyScope` directly, whose managed-department branch excludes the caller's own row by
  construction (H8) with no self-bypass of its own (only `ScopeGuard.EnsureInScopeAsync`, R1, has
  one) - pre-existing, documented behavior, not a regression, and `GetMyProfile` is already the
  established route around it. A plain Employee holds no `HR.Employees.View` by default
  (`RoleClaimSeeder`), so for them `GetMyProfile` is not merely the *preferred* route to this data,
  it is the *only* one. Fixed by adding `ProfileImageFileId` to `MyProfile` too, alongside
  `EmployeeDetail`'s own copy from FIX-3.

## N0 corrections to the plan, made while building it

The Inventory module's session plan (`INVENTORY-MODULE-PLAN.md`,
`D:\Freelance\Association\docs\`) exists outside this repository. N0 (shared-code promotion +
four-project scaffold, zero Inventory schema or business logic) landed as four commits. A
pre-implementation review of the original N0 draft, checked line-by-line against this repo's and
WBF's actual source, found five real defects before any code was written
(`INVENTORY-N0-PLAN.md`, same external docs folder) - all five are reflected in what actually
shipped, not just noted:

- **`IPermissionSource` is pull-based (`IReadOnlyList<PermissionDefinition> Declare()`), not
  WBF's push-based `Declare(IPermissionRegistry registry)` calling `registry.Register(...)`.**
  This repo's `IPermissionRegistry` has no mutator and gained none - WBF's shape depends on its
  own reflection-based `AssemblyScanner.FindImplementations<IPermissionSource>()` discovery
  model, which this repo does not use (DI already knows every registered source by the time the
  aggregating `PermissionRegistry` is constructed).
- **`EgyptianNationalId`'s promotion to `SharedKernel` is a 3-file move, not 2** - `Gender` had to
  move with it (`NationalIdInfo.Gender` is typed `Gender`; leaving it behind would have been an
  illegal backward reference from `SharedKernel` to `Hr.Domain`).
- **`FileStorage.WriteTempAsync` was generalized (module/entity/id parameters replacing hardcoded
  `"HR"`/`"Employee"` literals) before `IFileStorage` was extracted**, not after - extracting the
  interface around the HR-only method first would have shipped every future module HR's own
  paths.
- **`InventoryDbContext : DbContext`, plain, not `IdentityDbContext`** - `HrDbContext`'s Identity
  base type is Hr's own special case for owning Identity (Association's D4), confirmed by direct
  reading of `HrDbContext.cs`, not a pattern for a second module to copy.
- **`IModulePermissions`/`ModulePermissionsSet` were confirmed unreferenced (`grep -rn
  "IModulePermissions\|ModulePermissionsSet" src/`) before deletion**, not assumed - the only
  hits were the type's own definition and the single `HrModule.cs` registration block being
  removed in the same commit.

**Verified, not reasoned, end to end**: after all four commits, `GET /api/permissions/catalog` as
Admin returns 103 permissions (27 HR + 9 Identity + 2 Settings + 65 Inventory); a fresh seed gives
Admin 103 `role_claims` and HR exactly 27 (unchanged); the permission-override explain route
(`GET /api/employees/{employeeId:guid}/permissions/{permission}/explain` - confirmed this session
as the real route, not `/api/permissions/.../explain` or `/api/roles/.../explain`, both wrong
guesses in earlier docs) still resolves correctly for an HR permission; `\dt inv.*` shows zero
tables, confirming N0 shipped scaffold only; a real profile-image upload/download round-trip
through `IFileStorage` still lands at the same `<root>/HR/Employee/<id>/<guid>.<ext>` path. N1
(the whole `inv` schema) is next.

## N1 corrections to the plan, made while building it

All 26 `inv` tables (21 core + 5 lookups, `contribution_kinds` included), one migration
(`InitialInv`), zero business logic - properties-only aggregates, `Create` factories, no
workflow methods (those land per-feature in N3 onward).

- **A single `IsActive` flag, not WBF's separate `IsActive` + `IsDeleted` pair.** WBF's own
  schema carries both on several tables (`Beneficiaries`, `SupplierProducts`) - a real business
  status alongside a distinct soft-delete marker. This repo's `SharedKernel.Entity` gives exactly
  one flag, matching every Hr entity's own BR-007 shape (CLAUDE.md's "status flags and soft
  delete only", already a single-flag design throughout Hr). Every Inventory entity that only had
  `IsDeleted` in WBF (most document tables: receipts, distributions, transfers, adjustments,
  returns) maps it straight to `IsActive`; every partial-unique-index filter that WBF wrote as
  `WHERE IsDeleted = 0` is `WHERE "IsActive"` here instead. Deliberate, not an oversight - the
  alternative was inventing a second flag nothing else in this codebase has.
- **No per-row `CreatedBy`/`ModifiedBy` columns.** WBF's own audit shape carries both on every
  table; this repo's audit trail is the established `IAuditable`-marker +
  `AuditSaveChangesInterceptor` mechanism (H4's own precedent, `shared.audit_logs`), not a column
  on the row itself. Every Inventory entity that derives `SharedKernel.Entity` picked up
  `IAuditable` instead.
- **Columns are PascalCase, not snake_case**, matching the actual convention already in
  `Hr.Infrastructure`'s own configurations (confirmed by reading `RefreshTokenConfiguration.cs`'s
  real migration output: `TokenHash`, not `token_hash`) - not the illustrative snake_case example
  in this module's own plan document (`"national_id" IS NOT NULL AND NOT "is_deleted"`), which
  reads as generic dms-modular convention text rather than this specific repo's real practice.
  Partial-index predicate text follows suit: e.g. `UX_Beneficiaries_NationalId`'s filter is
  `"NationalId" IS NOT NULL AND "IsActive"`.
- **`StockTransaction` inherits `IsActive`/`CreatedAtUtc`/`UpdatedAtUtc` from `Entity` despite
  WBF's own equivalent table carrying none of these** (WBF: `Entity`/audit columns entirely
  absent, truly bare). This repo has no lighter-weight base below `Entity` that still gives the
  `Guid.CreateVersion7()` id; introducing one for a single insert-only-ledger entity was judged
  not worth it. The three columns are harmless dead weight - nothing ever calls `SetActive` on a
  transaction row, and nothing reads `IsActive` off one either.
- **Two `HasIndex` calls on the identical single property collapse into one index unless each is
  given a name in the `HasIndex` call itself** - `Beneficiaries.NationalId` needs both a filtered
  unique constraint and a plain search index; WBF's own migration history hit exactly this bug on
  its first attempt and needed a follow-up migration to split them. Avoided here from the start
  by passing the index name directly into `HasIndex(expr, name)`, not only via a trailing
  `.HasDatabaseName(...)`.
- **`StockAdjustments.AdjustmentNumber` has no FR-specified format** - confirmed by grepping the
  whole FR document: `BEN_/SKU_/RCV_/DST_/RET_/TRF_` each have one, `ADJ_` has none, a real gap
  the plan's own §2.5 (which names exactly six sequences) didn't catch. Given the same treatment
  as the documented six for consistency - `inv.adj_number_seq`, formatted `ADJ_000001` - since an
  adjustment still needs a number regardless of whether the FR happened to specify one.
- **`Distribution.ProofFileId` stays a bare, unconstrained `Guid?`** - the plan's own §2.3
  ("Inventory keeps its own proof-file metadata row in `inv` rather than sharing HR's table") is
  N7's decision to implement once proof-of-receipt attachment is actually built. Adding a 27th
  table now, for a feature with no handler yet, would contradict N1's own "properties-only,
  before any behaviour" scope.
- **The `REVOKE UPDATE, DELETE ON inv.StockTransactions FROM PUBLIC` statement is symbolic under
  the current local dev connection, not the control that actually works.** The connection string
  in this environment authenticates as `postgres` - a superuser who owns every table created and
  therefore bypasses grant checks entirely, confirmed by testing: the same `REVOKE` in WBF's own
  SQL Server least-privilege script targets a distinct, non-owner application role that does not
  exist yet in this repo's Postgres setup. **The `BEFORE UPDATE OR DELETE` trigger is what is
  actually load-bearing** - triggers fire for every role including the table owner, with no
  bypass. Verified by attempting the thing it forbids, not by reading the migration: inserted a
  real `StockTransactions` row inside a transaction, ran `UPDATE ... SET "Quantity" = 0` against
  it (raised `inv.StockTransactions is insert-only...`), then `DELETE` against the same row
  (raised identically), then rolled the whole transaction back. A negative-quantity insert into
  `inv.Stock` was tested the same way and rejected by `CK_Stock_Quantity`. No test data survives
  in the database - every verification ran inside a transaction that was rolled back at the end.

**Verified, not reasoned:** `dotnet ef database update --context InventoryDbContext` clean from
empty (twice - the migration was reverted and reapplied once to add the sequences found missing
on first review, see above); `\dt inv.*` shows exactly 26 tables; all four partial unique indexes
present with their exact predicates (`pg_indexes` query, not the model snapshot); all four check
constraints present (`pg_constraint` query); the trigger and its function both exist and both
fire correctly against a real row; `SELECT "NameEn", "RoutesToInventory" FROM inv."ContributionKinds"`
returns exactly `Goods`/`true` and `Money`/`false`, confirmed idempotent across an app restart;
all seven document-number sequences exist; no regression in N0's own catalog (103) or role-claim
counts (Admin 103, HR 27) after N1's migration.

## N2 corrections to the plan, made while building it

Warehouses, keepers, `IWarehouseContext`/`WarehouseContext`, `ApplyWarehouseScope` (7 overloads),
`WarehouseScopeGuard.EnsureWarehouseInScopeAsync`, the AMS0002 extension, and real Warehouse
CRUD + keeper assign/remove endpoints. One additional minimal read (`GetStockQuery`/
`GET /api/inventory/stock`) was built specifically because N2's own exit criteria ("a keeper of
warehouse A lists stock and sees only A") names a list-stock behavior N1 shipped no query for -
this is the smallest possible slice that proves the scope mechanism against a real HTTP round
trip; the full stock query surface (filters, paging) is still N9's job.

- **`IWarehouseContext.HasAllWarehouses` does not have an `IsScopeLimitedFor` half**, unlike
  `IEmployeeContext`'s literal formula in the plan (`HasPermission(...) && !IsScopeLimitedFor(...)`).
  Hr's `IsScopeLimitedFor` exists to catch "this grant comes only from the built-in Manager role,
  which must stay department-limited even when it holds the org-wide permission" - there is no
  seeded role yet that could create the equivalent ambiguity for
  `Inventory.Stock.ViewAllWarehouses` (Storekeeper doesn't exist until N9, and by design should
  never hold this permission - it is specifically the keeper's opt-out). Implementing a
  scope-limiting check with no role to check against would be speculative machinery for a case
  that cannot occur yet. Revisit if N9's Storekeeper role is ever seeded with
  `ViewAllWarehouses` - that would itself be a modeling mistake worth catching, not a case this
  simplification should silently paper over.
- **`ApplyWarehouseScope` has no self-fallback, confirmed by the plan and matching design doc §6**
  - a keeper-of-nothing with no all-scope permission sees zero rows, verified against a real
    second state of the same test account (keeper removed, re-queried, empty result), not
    reasoned about.
- **Warehouse CRUD and keeper assign/remove are deliberately never warehouse-scoped** - both are
  org-wide administration (`Inventory.Warehouses.AssignKeeper` is `IsDangerous: true` for exactly
  this reason: it grants warehouse visibility). `AssignWarehouseKeeperCommand`/
  `RemoveWarehouseKeeperCommand` both carry an `EmployeeId` property, which trips AMS0002's
  existing, Hr-specific condition (b) exactly as plan §3.1 predicted ("`AssignWarehouseKeeperCommand`
  does not [dodge it by accident]") - each gets an enumerated `#pragma warning disable AMS0002`
  with the reasoning above, following `AccessRails.cs`'s precedent. Non-handler-class suppression
  count is unaffected (these are handler-class suppressions, a new, separate list from Hr's own
  five); handler-class suppression count is now 2 for Inventory, both recorded here.
- **A temporary route (`GET /api/inventory/_test-warehouse-scope/{id}`), matching B3's own
  precedent**, was added to exercise `WarehouseScopeGuard.EnsureWarehouseInScopeAsync` directly
  against real data and removed before commit - N2's own real endpoint surface has no by-id write
  path that needs it yet (that lands with N4 onward's actual stock/receipt/distribution
  handlers), so there was nothing else to call it from.
- **The AMS0002 diagnostic message and description were generalized**, since the rule now serves
  two modules with different gate-method names and different scope concepts (department vs.
  warehouse) - the title/message no longer say "Employee/Leave" or "Manager"/"departments"
  specifically; the description gained a note pointing at N2's own extension for the historical
  record, alongside the existing SEC-2/B2 note.

**Verified against a live boot with real HTTP round trips, not reasoning:** created two real
warehouses via the live API; inserted real `Stock` rows into each (N1 shipped no write path, so
this was direct SQL, cleaned up after); created a real employee, granted them
`Inventory.Stock.View` via the existing permission-override endpoint, and assigned them as keeper
of warehouse A only. As that employee: `GET /api/inventory/stock` returned only warehouse A's
row; passing warehouse B's id explicitly returned empty, never B's row (scope narrows, never
widens); the temporary scope-guard route returned success for A and `Warehouse.NotFound` (404,
not 403) for B. Removed the keeper assignment and re-queried the same account: empty, not an
error. Granted `Inventory.Stock.ViewAllWarehouses` and re-queried: both warehouses' rows
returned. **AMS0002's own positive control**: deleted the `ApplyWarehouseScope` call from
`GetStockHandler`, rebuilt, confirmed `error AMS0002` naming `GetStock.cs` and `HandleAsync`
exactly, restored the call, confirmed the build was green again. All test data (warehouses,
employee, product/batch/stock rows) reverted or deactivated afterward - `\dt`/API state confirmed
clean before commit. No regression in N0/N1's own catalog count (103) after N2.

## N3 corrections to the plan, made while building it

Master data: categories (one level of nesting), units of measure, products (SKU generation),
`ProductStockLevel` (minimum-stock upsert), suppliers, the supplier-product catalogue (both
directions, preferred-supplier enforcement), and `ContributionKinds` CRUD.

- **`BorrowedSettingsPermissions` (`Inventory.Contracts`), not a reference to
  `Hr.Contracts.SettingsPermissions`.** `ContributionKindEndpoints` needs to gate on
  `Settings.View`/`Settings.Update` per plan §2.6, but CLAUDE.md's own rule ("no module
  references another module at any layer") makes importing `Hr.Contracts` from `Inventory`
  impossible even for a single borrowed constant - there is no project reference, and adding one
  would be a real architecture violation, not a shortcut. A local, **public** class in
  `Inventory.Contracts` (public, not internal - `Inventory.Infrastructure` needs it, and only
  `Inventory.Contracts` types may be public) holds the identical string values, with a doc
  comment naming the reason - "referenced by symbol, never a bare string" stays true on
  Inventory's own side of the boundary, while the two modules share only the permission STRING
  itself, already seeded via Hr's own registry. Caught before writing the endpoint file, not
  after a build failure.
- **`DocumentNumbering.NextAsync`** (`Inventory.Infrastructure`) reads a document-number sequence
  via raw ADO.NET against `db.Database.GetDbConnection()`, explicitly reusing whatever ambient
  transaction the caller's own `SaveChangesAsync` will commit under - not EF Core's
  `SqlQueryRaw<T>`, whose scalar-result column-naming convention isn't guaranteed stable across
  versions. First real use: `Product.Sku`, generated as `SKU_00001` when the caller passes no SKU
  (FR §4's "server-generated, or entered by hand where the donor's code is meaningful" - both
  paths built, both verified against the live API). The same helper is what N5/N6/N7/N8's own
  `BEN_`/`RCV_`/`DST_`/`RET_`/`TRF_`/`ADJ_` numbers will call.
- **The preferred-supplier switch (`SetPreferredSupplierHandler`) does not open its own
  transaction** - every command handler already runs inside one owned by
  `DomainEventDispatchDecorator` (H3's own finding, still true here), so a second
  `BeginTransactionAsync` would throw. Ordering alone gives the same guarantee plan §3 asks for
  ("clear the first in the same transaction"): `ExecuteUpdateAsync` clearing the old preferred row
  executes immediately, strictly before the later `SaveChangesAsync` that sets the new one, so the
  partial unique index on `SupplierProducts.ProductId` is never violated at any single-statement
  check. Verified against real data, not reasoned: set supplier 1 preferred, confirmed only it was
  preferred; set supplier 2 preferred on the same product, confirmed supplier 1 was cleared and
  supplier 2 was the only one preferred afterward - no constraint error at any point.
- **`ContributionKind.RoutesToInventory` has no setter, and `UpdateContributionKindCommand`
  cannot change it** - only `NameAr`/`NameEn`/`IsActive` are editable after creation. Changing the
  Money/Goods routing flag for a kind that existing receipts may already reference under its
  original semantics would retroactively reinterpret history; a genuinely new routing behavior is
  a new seeded row (proved live: created a third kind, "Voucher", `routesToInventory: false`,
  confirmed all three rows correct in `inv.ContributionKinds` afterward - the data-driven
  extension point plan §2.6 promises).
- **`Product.IsBatchTracked`/`UnitOfMeasureId` immutability-once-a-stock-transaction-exists is
  not enforced in N3** - the check needs a real `StockTransactions` read, and N4 is where the
  stock engine (and the first real writes to that table) actually exists. Recorded here rather
  than guessed at with no data to check against; `UpdateProductHandler`'s own doc comment names
  this explicitly so N4 doesn't have to rediscover the gap.

**Verified against a live boot, real HTTP round trips throughout:** created a unit of measure, a
top-level category, and a sub-category; a third-level category was rejected with
`Category.ParentMustBeTopLevel`. Created one product with an auto-generated SKU (`SKU_00001`,
matching the sequence created in N1) and one with a manual SKU (`DONOR-CODE-1`), both accepted.
Created two suppliers, linked both to the same product, and proved the preferred-supplier
auto-clear end to end (above). Confirmed `ContributionKinds` still lists N1's seeded `Goods`/
`Money` rows and accepted a real third row. Set and read back a real minimum stock level. No
AMS0002 findings anywhere in N3 - none of its master-data entities are in `ScopedSetTypeNames`,
by design (master-data catalogues are unscoped, matching N2's own Warehouse-catalogue precedent).
All test data unlinked/deactivated via the real endpoints just built (no raw SQL cleanup needed
this time, unlike N1/N2). No regression in the permission catalog (103) after N3.

## N4 corrections to the plan, made while building it

`BatchAllocator` (pure, `Inventory.Domain`), `StockEngine` (the conditional decrement and the
upsert increment, `Inventory.Infrastructure`), `StockTransactionWriter` (the reversal shape), and
`BatchResolver.GetOrCreateImplicitBatchAsync` (ADR-INV-003's one implicit batch per untracked
product). No business-feature endpoints - N4 builds the primitives N6/N7/N8 call, and has nothing
of its own to expose; verification used temporary routes (B3/N2's precedent), removed before
commit.

- **`StockEngine`/`StockTransactionWriter` need no AMS0002 suppression, and this is not an
  oversight.** Both read `DbSet<Stock>`/`DbSet<StockTransaction>` unscoped, which is exactly the
  shape plan §3.1 expected to need "an enumerated `#pragma warning disable AMS0002`" - but on
  this branch, condition (a) only ever fires inside a class implementing
  `ICommandHandler`/`IQueryHandler` (confirmed by reading `ScopeAnalyzer.cs` directly before
  writing either class), and both are plain static classes, never handlers. The same shape
  `AccessRails.cs` had in Hr before that repository's own later `FIX-5` session widened the
  analyzer past the handler-class boundary - a change this repository's `inventory-n0` branch
  (built from `master`, not from the unmerged `fix-5-through-9-post-fix4-review` branch) does not
  carry. Recorded as a real, present limitation - not backported here, since the Inventory plan
  never asked for it and doing so silently would be scope creep on a session about the stock
  engine, not the analyzer. Worth revisiting if/when `fix-5-through-9` (or its equivalent) merges
  into this line of work.
- **`StockTransactionWriter` does not call `SaveChangesAsync`** - it only stages an `Add` on the
  change tracker. `StockEngine`'s own decrement/increment calls execute immediately (a real
  conditional check, or a real upsert, both needed *now*), but a transaction-ledger insert has no
  such urgency; batching it into the caller's own final `SaveChangesAsync` (alongside the parent
  document's own state change) means one commit instead of several, still inside the same ambient
  transaction `DomainEventDispatchDecorator` already owns.
- **The seven-case allocator table's "explicit override" case is not something `BatchAllocator`
  itself exercises** - `Inventory.Batches.OverrideAllocation` (N7) is a caller-level bypass: a
  handler that skips calling `Allocate` entirely and applies a caller-chosen batch directly. There
  is no "ignore FEFO" parameter to test, by design (this class's own doc comment says so) - noted
  here so a future session doesn't go looking for a seventh allocator-level test case that was
  never going to exist.

**Verified by hand, not reasoned - all seven cases from the plan's own exit criteria, via a
temporary endpoint calling `BatchAllocator.Allocate` directly:**

| Case | Setup | Result |
|---|---|---|
| FEFO order | 3 batches, distinct expiries, request less than the earliest holds | drawn entirely from the earliest-expiry batch |
| Tie-break | 2 batches, identical expiry, distinct receipt dates | drawn from the earlier-received batch |
| Expired skip | 1 expired batch (before `asOfDate`), 1 valid | expired batch never appears in the result at all |
| Multi-batch split | batch 1 holds less than requested | batch 1 drained, remainder drawn from batch 2 |
| Exact fit | request equals the sum of both batches | both batches drained, zero shortfall |
| Insufficiency | request exceeds total available | `IsSufficient: false`, `ShortfallQuantity` names exactly what's missing, partial lines still returned |
| Explicit override | N/A to the allocator itself - see above | not applicable, recorded as such |

**Concurrency, via a temporary endpoint calling `StockEngine.TryDecrementAsync` directly against a
real `Stock` row seeded to exactly 1 unit:** two decrements of 1 unit each, fired in parallel
(backgrounded shell processes, not sequential requests). One returned `succeeded: true`, the other
`succeeded: false` - the single conditional `UPDATE ... WHERE "Quantity" >= @quantity` serialized
them correctly with no race. Final quantity: exactly `0`, never negative. The upsert's own two
paths (genuine insert for a never-before-seen triple; add-on-conflict for an existing one) were
verified directly against Postgres with the exact SQL `StockEngine.IncrementAsync` runs. All test
data removed after (raw SQL, since N4 exists one layer below any CRUD endpoint). No regression in
the permission catalog (103) after N4.

## N5 corrections to the plan, made while building it

Beneficiary CRUD (`BEN_0001` numbering), Social Status / Case Type lookups (gated
`Settings.View`/`Settings.Update`, matching `ContributionKind`'s own precedent), Need CRUD (four
frequencies, four statuses, FR-NED-006 overlap rejection against other Active needs for the same
beneficiary+product), and `NeedDueEvaluator` - pure, no `DbContext`, no clock.

- **A real bug in `Beneficiary.Update`, found only by exercising it through the live API, not by
  reading the code.** The first cut computed `wasDerivedOrAbsent` from the OLD `NationalId` on
  every call regardless of whether `nationalId` was actually changing, then applied that same
  check to decide whether to honor the caller's `dateOfBirth` at all - meaning a caller trying to
  hand-type a new Date of Birth while leaving National ID untouched had that value silently
  discarded and re-derived instead, with no way to ever set a hand-typed value that disagreed with
  the current (unchanged) national id's own derivation. `Hr.Domain.Identity.Employee` never hits
  this because it splits the concern into two methods - a plain `Update` that takes
  `dateOfBirth` and assigns it unconditionally, and a separate `UpdateIdentity` (gated on its own
  `HR.Employees.UpdateIdentity` permission) that re-derives and has no `dateOfBirth` parameter at
  all. `Beneficiary` has no such split and no reason to invent one (it is not `IdentityUser<Guid>`,
  there is no second permission to gate a second method behind), so the fix instead keys the
  re-derivation check on whether `nationalId` **itself** is changing this call: unchanged -
  `DateOfBirth` is set directly from the caller's value (this is also how a hand-typed override
  gets set in the first place); changing - re-derive only when the OLD value was itself derived or
  absent, exactly as before. Verified by hand through six sequential `PUT` calls against one
  beneficiary and a second against another (case table below) - the first three cases passed even
  under the buggy version by coincidence (they never exercised "hand-type a DOB that disagrees
  with the unchanged current id's derivation"), so this was not caught by the first three checks
  alone.
- **Social Status and Case Type needed their own CRUD, not just seed rows** - both entities'
  own N1-era doc comments already said "gated behind `Settings.View`/`Settings.Update` like HR's
  job titles and contract types," which is a real admin-CRUD screen, not FR-BEN-001's fixed
  illustrative list (Widowed/Divorced/.../Food Aid/Medical/...) hardcoded as an enum. Built as two
  small lookups matching `ContributionKind`'s own endpoint shape from N3.
- **`ContributionKindEndpoints`' own `UpdateContributionKindHandler` (N3) has a pre-existing gap,
  left alone rather than silently copied**: it validates `NameAr`/`NameEn` on the command but never
  calls any entity method to persist them - `ContributionKind` has no `Update(nameAr, nameEn)`
  method at all, only `Activate`/`Deactivate`, so an update through that endpoint silently drops
  the name change. Found while writing `SocialStatus`/`CaseType`'s own update handlers (which do
  have, and do call, a real `Update` method) side by side with N3's code. Out of N5's own scope to
  fix retroactively; flagged rather than replicated.
- **`NeedDueEvaluator`'s signature is not literally the plan's own `(need,
  confirmedDistributionsInPeriod, anchorMode, evaluatedAt)`.** "Already filtered to the period" is
  circular for `NeedPeriodAnchor.Rolling` - the period boundary can itself depend on which
  distribution most recently closed a period, so a caller cannot filter "in period" before asking
  the evaluator what the period is. Built instead as `(frequency, needStartDate, needEndDate,
  requiredQuantity, status, anchor, evaluatedAt, confirmedDistributions)` taking every confirmed
  distribution of the need's product to its beneficiary, unfiltered - still pure, still no I/O,
  just not pre-filtered by the caller. Recorded as a signature correction, not a scope change.
- **Rolling-mode periods are fixed-length windows anchored on the Need's own start date, not
  calendar-snapped, and only re-anchor to "the day after the last confirmed distribution" at the
  moment a window is actually exceeded by elapsed time** - not on every distribution (that would
  break FR-DST-007's "several distributions per period," since every one would instantly roll the
  window). This is what makes the exit table's own worked example literal: evaluating a Monthly
  Rolling need (start not on the 1st) on the 31st and again on the 1st of the next month lands in
  the *same* window both times (nothing has exceeded the window yet), while the equivalent Calendar
  evaluation crosses a real calendar-month boundary between those two dates and gives two different
  periods. Confirmed by hand (case table below), not assumed from the doc comment alone - an
  earlier reading (period re-anchors on *every* distribution, not just a window-exceeding one) was
  tried first, produced two periods instead of one for the 31st/1st example, and was discarded
  before writing the shipped version.
- **Weekly Calendar periods use the ISO week (Monday-Sunday)** - no FR text or existing precedent
  in this codebase picks a week-start day (the Hr leave domain was rebuilt with no working-day/
  calendar concept at all, LEAVE-2), and ISO 8601 is the least arbitrary default available without
  inventing an Arabic-calendar-specific convention nothing else in this module needs yet.
- **`BeneficiaryNeed.Cancel()` needed a `reason` parameter and a new `CancellationReason` column** -
  FR-NED-003 ("Cancelled - terminal; requires a reason") was already named in the N1-era entity's
  own doc comment but the N1 `Cancel()` method took none. Added as its own migration
  (`N5NeedCancellationReason`), gated on `Inventory.Needs.Cancel` (already a distinct permission
  from `Inventory.Needs.ChangeStatus`, which covers Pause/Resume/Complete only).

**Verified by hand against a live boot, not reasoned:**

| Area | Check | Result |
|---|---|---|
| FR-BEN-002 | structurally invalid national id | `201 Created`, not rejected (warning, not rejection) |
| FR-BEN-002 | duplicate national id, both active | `409 Beneficiary.NationalIdTaken` |
| FR-BEN-005 | unrelated edit, national id unchanged | derived DOB survives unchanged |
| FR-BEN-005 | hand-type a different DOB, national id unchanged | DOB takes the new hand-typed value |
| FR-BEN-005 | further unrelated edit after hand-typing | hand-typed DOB survives |
| FR-BEN-005 | national id changes, DOB was hand-typed (disagreed with old id) | DOB NOT overwritten |
| FR-BEN-005 | national id changes to a new valid one, DOB was derived-or-absent | DOB re-derives to the new id's value |
| FR-BEN-005 | national id changes to an unparseable one, DOB was derived-or-absent | parse failure - DOB unchanged |
| FR-NED-006 | second Active need, same beneficiary+product, overlapping dates | `409 Need.Overlap` |
| FR-NED-006 | same overlap, but the existing need is Paused, not Active | succeeds - only Active needs block |
| FR-NED-003 | Cancel with an empty reason | `400`, localized FluentValidation message (Arabic, no `Accept-Language` sent) |
| FR-NED-004 | Monthly/Calendar, need starts 2026-03-14, evaluate 2026-03-14 and 2026-03-31 | same period `[2026-03-14, 2026-03-31]` (clamped to need start) |
| FR-NED-004 | Monthly/Calendar, evaluate 2026-04-15 | new period `[2026-04-01, 2026-04-30]` |
| FR-NED-004 | Monthly/Rolling, same need, evaluate 2026-03-31 then 2026-04-01, no distributions | **same** period `[2026-03-14, 2026-04-13]` - the exit table's own named case |
| FR-NED-004 | Monthly/Rolling, evaluate 2026-04-14 (window exceeded) | new period `[2026-04-14, 2026-05-13]` |
| FR-NED-004 | Monthly/Rolling, a confirmed distribution on day 20 inside an exceeded window | next period anchors to day 21 (the day after) |
| FR-NED-004 | Weekly/Calendar, need starts Tue 2026-03-10, evaluate same ISO week vs. next | `[2026-03-10, 2026-03-15]` then `[2026-03-16, 2026-03-22]` |
| FR-NED-004 | Quarterly/Calendar, need starts 2026-02-01, evaluate Feb vs. April | `[2026-02-01, 2026-03-31]` then `[2026-04-01, 2026-06-30]` |
| FR-NED-004 | OneTime, two distributions across an arbitrarily long span | one ever-open period, `issued` sums both regardless of date |
| FR-NED-003/FR-NED-004 | Paused, Cancelled, `evaluatedAt` before start, `evaluatedAt` after end | all four return "not due" (`null`), distinguished from "due, zero remaining" |

Test data (beneficiaries, needs, the two lookup rows) removed via raw SQL after verification - no
CRUD-level delete exists for any of them by design (BR-007), matching N4's own precedent for
data created one layer below where a soft-delete/deactivate endpoint would apply. Temporary
diagnostic route (`GET /api/inventory/_diag/need-due`, anonymous, calling `NeedDueEvaluator`
directly) removed before commit, same as B3/N2/N4. Permission catalog unchanged at 103 (N5 added
zero new permission constants - `Beneficiaries.*`/`Needs.*` were already declared in N0).

## N6 corrections to the plan, made while building it

Receiving: Draft header + freely-editable lines, one-transaction confirmation (batches created or
matched, stock incremented, one `StockTransaction` per line, header moved to Confirmed), and
cancellation of a Confirmed receipt (mandatory reason, only where the full received quantity of
every line is still present, reversing transactions, never edits or deletes the originals).

- **N1 left `StockReceipt`/`StockReceiptItem` as pure data-holders - no `Confirm`, `Cancel`,
  `UpdateHeader`, or item `Update` method existed anywhere before this session.** Added all four,
  plus a `ConfirmedByEmployeeId` column (migration `N6ReceiptConfirmedBy`) that N1 also hadn't
  anticipated - FR-RCV-005 explicitly says "the confirming employee is recorded," and
  `ReceivedByEmployeeId`/`CancelledByEmployeeId` were already domain-surfaced columns on the same
  entity, not something left to the audit log alone (unlike H4's role-audit-events decision, which
  *was* left to the audit log - the two cases differ because those columns already exist here,
  H4's didn't).
- **A Draft receipt line is a genuine, deliberate BR-007 exception - a real hard delete, not a
  soft one.** Nothing has happened to it yet (no stock movement, no confirmed fact); the same class
  of exception SEC-2/H5 already made for `ResetOverrideCommand`'s override row, recorded here
  rather than silently treated as "just another delete."
- **This session is the first real consumer of `WarehouseScopeGuard.EnsureWarehouseInScopeAsync`
  and `ApplyWarehouseScope(this IQueryable<StockReceipt> ...)` since N2 built them** (N2's own exit
  criteria proved the mechanism itself via `Stock`/`GetStockQuery`; nothing before N6 had a second
  entity to scope). The shape needed one adaptation N2's own doc comment didn't spell out: a
  by-id write on `StockReceipt` doesn't know the receipt's `WarehouseId` until AFTER an unscoped
  fetch by the receipt's own id - so the call order here is fetch-by-id, then
  `EnsureWarehouseInScopeAsync(db, warehouseContext, receipt.WarehouseId, ct)`, THEN proceed -
  satisfying AMS0002 (a reachable scope call exists in the method, order-independent per
  `ScopeAnalyzer.cs`'s own presence-only check) and FR-INT-INV's own "NotFound, never Forbidden"
  convention for an out-of-scope id. `CreateStockReceiptHandler` differs since it has no existing
  entity to fetch - it scope-checks `command.WarehouseId` directly, before creating anything, so a
  keeper cannot receive stock into a warehouse they don't keep. `UpdateStockReceiptHeaderHandler`
  scope-checks twice when the warehouse itself is changing - the old warehouse (already checked to
  reach the entity) and the new one, since moving a Draft to an out-of-scope warehouse is itself a
  scope-sensitive act.
- **Cancellation reverses against `StockTransaction`, not `StockReceiptItem`.** The transaction
  rows this receipt's own confirmation wrote are the exact `(ProductId, WarehouseId, BatchId,
  Quantity)` truth of what was applied - re-deriving that from the receipt's lines would need to
  re-run the same batch-matching logic a second time and could disagree with what actually
  happened if a batch was matched rather than created. Sufficiency is pre-checked against current
  `Stock` for every original transaction before reversing any of them; `StockEngine.TryDecrementAsync`
  during the actual reversal is a backstop for a concurrent movement landing in the gap between the
  pre-check and the reversal, not the primary guard - if it ever fires, the handler fails closed
  (`AlreadyMovedOn`) rather than reversing only part of the receipt.
- **The `StockReceived` integration event is not enqueued yet - a real, recorded gap, not a
  silent drop.** No consumer for it exists anywhere in this module (`OutboxProcessor` treats zero
  registered consumers as a successful no-op by design, H16's own precedent), and this session has
  no event contract to define one against. Left for whichever future session (N9, most likely)
  first needs a real subscriber.
- **`TRUNCATE ... CASCADE` bypasses `StockTransactions`' own immutability trigger; `DELETE` does
  not, by design.** Confirmed while cleaning up this session's own test data (the trigger raised its
  own `FR-TRX-003` exception on a literal `DELETE`, re-proving N1's own claim without intending to)
  - `TRUNCATE` fires no `BEFORE UPDATE OR DELETE` trigger at all, so it is the only way to clear
  test rows from this table in a dev database, never a route available (or meant to be available)
  to any application code path.

**Verified by hand against a live boot, not reasoned:**

| Area | Check | Result |
|---|---|---|
| FR-RCV-004 | confirm a receipt with zero lines | `409 Receipt.NoItems` |
| FR-RCV-002 | add a batch-tracked product's line with no batch number | `400 Receipt.BatchNumberRequired` |
| FR-RCV-002 | add a batch-tracked line with a batch number, no expiry, product has a 30-day shelf life | expiry defaults to receipt date + 30 days |
| FR-RCV-003 | a non-batch-tracked line with no unit value | accepted, `unitValue: null` (unvalued, not rejected) |
| FR-RCV-005 | confirm a two-line receipt (one batch-tracked, one not) | stock incremented for both, one `StockTransaction` each, `RCV_000001` numbering, `Status: Confirmed`, `ConfirmedByEmployeeId` set |
| FR-RCV-004 | edit the header or a line of a Confirmed receipt | `409 Receipt.NotDraft` |
| §2.6 | confirm a receipt whose contribution kind has `RoutesToInventory: false` | `409 Receipt.KindDoesNotRouteToInventory` - rejected at confirmation, not at draft creation |
| FR-RCV-006 | cancel with an empty reason | `400`, localized FluentValidation message |
| FR-RCV-006 | cancel a Confirmed receipt with the full received quantity still present | `204`, stock reversed to exactly what it was before confirmation, two reversing `StockTransaction` rows (`TransactionType: Reversal`, `ReversalOfTransactionId` set), originals untouched |
| FR-RCV-006 | cancel after stock was reduced below the received quantity (simulated via direct SQL, since N7/N8 don't exist yet to move it for real) | `409 Receipt.AlreadyMovedOn`, stock left exactly as it was - no partial reversal |
| FR-RCV-004 | remove a Draft line, then confirm | `204` on the delete (hard, not soft), then `409 Receipt.NoItems` on confirm |

Warehouse scope on the new endpoints was not re-proven with a second keeper/employee end to end -
every handler calls the same `EnsureWarehouseInScopeAsync`/`ApplyWarehouseScope` N2 already proved
correct with a real second-employee HTTP round trip, and the call site is visible directly in each
handler's own source. Re-deriving that same round trip for each new consumer would duplicate N2's
own proof rather than add coverage; call-site presence was checked by hand instead.

Test data (warehouse, supplier, category, unit, two products, several receipts) removed via raw
SQL after verification; `StockTransactions` rows required `TRUNCATE ... CASCADE` specifically
(see above) since the table's own immutability trigger blocks `DELETE`. No regression in the
permission catalog (103) - N6 added zero new permission constants (`Receipts.*` was already
declared in N0).

## N7 corrections to the plan, made while building it

Distribution - the plan's own "largest session." All nine FR-DST-004 validations, the FR-DST-007
entitlement guard (cumulative quantity, not distribution count), `Distributions.OverrideEntitlement`/
`Batches.OverrideAllocation` bypass paths, proof of receipt via a new `DistributionProofFile`
metadata table, and cancellation with reversing transactions.

- **Batch allocation happens at ADD-ITEM time, not at confirmation - a genuine shape difference
  from N6's Receiving, not an inconsistency.** `DistributionItem` has carried a non-nullable
  `BatchId` since N1 (FR-DST-002: "allocated Batches"), unlike `StockReceiptItem` (which has none
  until confirm-time batch creation/matching). One user-facing "add a line" call runs
  `BatchAllocator.Allocate` (N4) against currently available stock and can create **several**
  `DistributionItem` rows when FEFO must split across batches - verified by hand: a 10-unit
  request against a 5-unit near-expiry batch and a 20-unit later batch produced exactly two rows,
  5 from each, in expiry order. FR-DST-004's own nine checks are still framed as "before
  confirmation," so they are re-verified fresh in `ConfirmDistributionHandler` against current
  state regardless of what was true when a line was added - state can drift (another distribution,
  a header edit, simple elapsed time past the distribution date) between the two.
- **N1 never scaffolded an `inv.Settings` table - `RequireDistributionProof` and
  `NeedPeriodAnchor` are read as their own FR-stated defaults (`false`, `Calendar`), a real
  recorded gap for N9 rather than a silent shortcut.** Settings are explicitly N9's own session
  ("queries, jobs, settings, exit"); building settings infrastructure here to unblock two boolean/
  enum reads would be scope creep into a session three names later on the same plan. Both defaults
  are `private const` in `ConfirmDistributionHandler`, named exactly after the setting keys they
  stand in for, so wiring them to a live `Setting` row later is a one-line change per constant, not
  a redesign.
- **`Distribution` has no `CancelledByEmployeeId` column, unlike `StockReceipt`'s
  (N6) - left that way deliberately, matching N1's own schema rather than "fixing" an asymmetry
  that was never a gap.** N1 gave `StockReceipt` an explicit cancelling-employee column but not
  `Distribution`; the "who cancelled" fact for a Distribution is left to the audit trail
  (`AuditSaveChangesInterceptor`'s own ChangeTracker-diff sweep, H4's precedent), not a second
  domain column duplicating it.
- **Cancellation of a Confirmed distribution has no FR-RCV-006-shaped "already moved on" check -
  a distribution's own goods leave the warehouse into a beneficiary's hands, with nothing further
  downstream inside this module that could consume them the way a receipt's stock can be
  re-distributed before its own cancellation.** Every original `StockTransaction` this
  distribution's confirmation wrote is reversed unconditionally (`StockEngine.IncrementAsync` +
  `StockTransactionWriter.Reverse`), restoring both the physical stock and, because FR-DST-007's
  `issued` is computed by summing Confirmed distributions only, that period's Need entitlement -
  verified by hand: cancelling a 15-unit override-confirmed distribution, then confirming a fresh
  10-unit one against the same Need with **no** override, succeeded cleanly, proving `remaining`
  genuinely went back to 10 rather than staying pinned at whatever the override had bypassed.
- **`DistributionProofFile` (`Inventory.Domain.Distribution`) is Inventory's own proof-metadata
  table, matching plan §2.3's stated choice ("Inventory keeps its own... rather than sharing HR's
  table") - exercised for the first time here.** Shaped like Hr's `EmployeeFile` (client filename
  kept for display only, on-disk name always a fresh `Guid`) but simpler: exactly one live proof
  per distribution (`Distribution.ProofFileId` is a single pointer, no version history the way a
  Contract has one), and BR-007's soft-remove leaves the row and the on-disk file both intact -
  confirmed by hand, including a real filesystem check that the bytes were still present after a
  `RemoveDistributionProofCommand` call.
- **`Hr.Infrastructure.Files.BoundedStreamReader` (H13/H11) is promoted to
  `BuildingBlocks.Web.Files.BoundedStreamReader` here** - Inventory's own proof-of-receipt upload
  needs the identical chunked-read size guard Hr already built; duplicating a second copy would be
  the same class of mistake N0 already ruled out for `IFileStorage` itself. Hr's own upload
  endpoints now reference the promoted type; behavior is byte-for-byte identical, confirmed by a
  full solution rebuild with zero other changes to Hr's own upload paths.
- **Proof-of-receipt's own extension allow-list (`.jpg`/`.jpeg`/`.png`/`.pdf`) is a hardcoded
  FluentValidation check, not a magic-byte content-signature check like Hr's H13 upload
  hardening.** A deliberate, proportionate simplification for this session, not an oversight -
  Hr's magic-byte check exists because `FileStorage.cs` in the real WBF source demonstrably
  enforces one; no equivalent source exists for Inventory's own proof-of-receipt feature (it has
  no WBF precedent at all - D-INV-003a is new to this module), so there is nothing to port and
  building fresh content-signature validation for a photo/PDF attachment was judged out of
  proportion to this already-large session. Worth revisiting if a future session hardens uploads
  module-wide.
- **A genuine multipart-upload verification gap in the Bash tool environment, not an application
  bug**: `curl -F "file=@/tmp/path"` fails with `curl: (26) Failed to open/read local data` under
  this session's MSYS/mingw64 curl build unless the path is translated to its native Windows form
  first (`cygpath -w`) - the POSIX-style temp path is never reached, so the request never even
  hits the server (confirmed: zero log lines for the failed attempt). Fixed by uploading with the
  Windows-style path instead; same class of environment quirk as H4's own Arabic-inline-curl
  corruption note - recorded here so a future session doesn't mistake it for a real upload bug.

**Verified by hand against a live boot, not reasoned** (the nine FR-DST-004 checks, the entitlement
guard's accept/reject/override/restore-on-cancel cycle, FEFO batch splitting, explicit batch
override, and proof of receipt end to end - each exercised at least once through the live API):

| Area | Check | Result |
|---|---|---|
| FR-BAT-003 | add a 10-unit line against a 5-unit near-expiry batch + a 20-unit later batch | FEFO split into two `DistributionItem` rows, 5 + 5, in expiry order |
| FR-DST-007 | confirm a 10-unit line against a fresh 20-unit Monthly Need | succeeds, stock decremented, one line, `remaining` becomes 10 |
| FR-DST-007 | confirm a 15-unit line against the same Need in the same period (remaining 10) | `409 Distribution.EntitlementExceeded` |
| FR-DST-007 | same line, confirmed again with `Inventory.Distributions.OverrideEntitlement` + a reason | succeeds, `EntitlementOverrideReason` recorded on the header |
| FR-DST-010 | cancel that 15-unit override-confirmed distribution | `204`, stock reversed exactly, `issued` reduced |
| FR-DST-007 | a fresh 10-unit line against the same Need, confirmed with **no** override after the cancellation | succeeds - proves cancellation genuinely restored `remaining` to 10, not left it pinned |
| FR-DST-004 #1 | confirm against a since-deactivated Beneficiary | `409 Distribution.BeneficiaryInactive` |
| FR-DST-004 #7 | confirm with a distribution date far in the future | `400 Distribution.DateInFuture` |
| FR-DST-004 #5 | confirm a line whose batch (via explicit override) is already expired | `409 Distribution.BatchExpired` - FEFO itself would never have picked it |
| FR-BAT-003/override | add a line with an explicit `OverrideBatchId` (`Inventory.Batches.OverrideAllocation`) | bypasses FEFO, draws from exactly that batch |
| FR-DST-005 | upload a `.jpg` as proof, then remove it | `proofFileId` set then cleared; metadata row survives `IsActive: false`; file bytes still present on disk |
| FR-DST-011 | a beneficiary's distribution history after 1 Confirmed, 1 Cancelled, 1 Confirmed, 2 Draft | exactly the 3 non-Draft ones returned, Cancelled included (not hidden) |

Items #2 (inactive product), #3 (inactive warehouse) and #6 (integer-quantity unit) were not
separately exercised live - each is a straightforward field-equality check following the identical
code shape as #1/#7, which were. Test data (warehouse, unit, category, supplier, product, two
receipts, a beneficiary, a need, seven distributions, a proof file) removed via raw SQL and
`TRUNCATE ... CASCADE` (N6's own precedent, `StockTransactions` again) after verification. No
regression in the permission catalog (103) - N7 added zero new permission constants
(`Distributions.*`/`Batches.OverrideAllocation` were already declared in N0).

## N8 corrections to the plan, made while building it

Transfers (two-step, ADR-INV-004), Returns (both directions, bounded), Adjustments (mandatory
reason, approval-threshold second-confirmer rule). N1 had scaffolded all six entities with no
state-transition methods beyond `Create` (`StockTransferItem.RecordReceivedQuantity` was the one
exception) - this session added `Dispatch`/`Receive`/`Cancel` on `StockTransfer`,
`Confirm`/`Cancel` on `StockReturn` (plus its own `ConfirmedByEmployeeId`/`CancelledByEmployeeId`/
`CancelReason` columns, migration `N8ReturnConfirmCancel`), and `Confirm` on `StockAdjustment`.

- **No `.Update` permission exists for Returns, Transfers, or Adjustments (FR-PER-INV-001's own
  permission list) - confirmed by reading the list directly, not assumed from the other four
  entity types' own shape.** Every other confirmable document in this module (Receipts, N6;
  Distributions, N7) has a dedicated `.Update` gating Draft header/line edits separately from
  `.Create`. These three don't: Draft authoring (header creation, line add/remove) for all three is
  gated on `.Create` throughout, a genuine three-way asymmetry in the permission set rather than an
  oversight to "fix" toward consistency.
- **Batch allocation for Transfer and (ToSupplier) Return lines happens at add-item time via FEFO,
  the identical shape N7 established for Distribution** - one user-facing line can become several
  rows when FEFO splits across batches. Neither Transfer nor Return has an
  `OverrideAllocation`-equivalent permission declared, so unlike Distribution there is no explicit-
  batch bypass path for a Transfer line; a Return line CAN take an explicit `BatchId` (no permission
  gate - Returns simply has no override concept to gate), used for a ToSupplier return that needs a
  specific batch, or overridden entirely for a FromBeneficiary return that already has one from
  FR-RET-002's own default.
- **A FromBeneficiary return line's batch defaults to whatever the source distribution's own
  `DistributionItem` actually issued (FR-RET-002), found by joining on `SourceDistributionId` +
  `ProductId` - not user-suppliable in that path unless `BatchId` is explicitly given instead.**
  Verified by hand: a return created against a real prior distribution resolved to the exact same
  `BatchId` the distribution had drawn from, with no batch parameter in the request at all.
- **The Transit Loss adjustment FR-TRF-004 names moves no further stock at the source - a
  deliberate design decision, not an oversight, recorded in `ReceiveTransferHandler`'s own doc
  comment.** The source warehouse already lost the FULL dispatched quantity at
  `DispatchTransferHandler`'s own decrement; goods that never arrive are already reflected as gone
  from both warehouses' available stock. Applying a SECOND decrement at receive time for the
  shortfall would double-count the loss. The auto-created, auto-confirmed `StockAdjustment`
  (reason `TransitLoss`) instead carries equal system/counted quantities on its own line (a
  genuine, zero-physical-effect record) purely so the loss is attributable through the normal
  adjustment history, per FR-TRF-004's own word "attributable" - the actual lost quantity is named
  in the adjustment's own `ReasonText` (`"Transit loss on TRF_NNNNNN: <reason>"`) instead of as a
  stock delta, since there is no further delta to apply. Verified by hand: a transfer received 18
  of 20 dispatched units, and the resulting adjustment was `Confirmed` immediately with no second-
  confirmer gate (a system-generated record, not a human Draft) and its `ReasonText` named the
  exact shortfall and source transfer.
- **`Inventory.AdjustmentApprovalThreshold` is hardcoded to its own FR-stated default (`0`, "off"
  per the design doc's settings table) - the same recorded N9 gap as N7's `RequireDistributionProof`/
  `NeedPeriodAnchor`, since N1 never scaffolded an `inv.Settings` table.** Unlike those two,
  though, a threshold of exactly `0` does NOT disable the gate in this port's own implementation -
  "0 = off" is honored literally by comparing with strict `>`, so a threshold of `0` means ANY
  nonzero adjustment difference requires a different confirming user. Verified by hand: an
  adjustment with a real counted-vs-system difference, confirmed by its own creating user, was
  rejected (`Adjustment.CannotConfirmOwnAdjustment`) with zero stock movement - the correct
  behavior under the literal default, even though it is stricter than what a live `0`-meaning-
  "off" Setting would eventually produce once N9 wires one in. This is worth flagging explicitly
  for N9: replacing the hardcoded constant with a real Setting read will visibly change behavior
  (self-confirmation becomes possible again once the Setting is genuinely `0`), not just remove a
  gap.
- **A real AMS0002 finding, fixed by inlining rather than suppressing**: a private, `static`
  helper method (`CreateTransitLossAdjustmentAsync`, called once from
  `ReceiveTransferHandler.HandleAsync`) reading `DbSet<StockAdjustment>` triggered the analyzer
  even though its only caller had already scope-checked the transfer - condition (a) walks to the
  nearest enclosing method, and since `ReceiveTransferHandler` implements `ICommandHandler`,
  EVERY method on that class (not just `HandleAsync`) is subject to the per-method presence check
  on this branch, private static helpers included. Fixed by inlining the four-line adjustment-
  creation block directly into `HandleAsync` rather than adding a `#pragma` - the cleaner fix here,
  and one that keeps the handler-class suppression count at its existing total rather than growing
  it for a false positive that a trivial restructure removes outright.

**Verified by hand against a live boot, not reasoned:**

| Area | Check | Result |
|---|---|---|
| ADR-INV-004 | dispatch a transfer, check stock system-wide | source decremented, **no** destination row exists yet - in transit belongs to neither |
| FR-TRF-003 | batch identity across dispatch → receive | the exact same `BatchId` appears at both source (decremented) and destination (incremented) |
| FR-TRF-004 | receive short (18 of 20) with no discrepancy reason | `400 Transfer.DiscrepancyReasonRequired` |
| FR-TRF-004 | receive short (18 of 20) with a reason | `204`; destination gets exactly 18 (not 20); a `Confirmed` `TransitLoss` adjustment against the source auto-created, `ReasonText` naming the transfer and shortfall |
| FR-TRF-003 | cancel a Dispatched (not yet Received) transfer | `204`, source stock reversed exactly to its pre-dispatch value |
| FR-TRF-003 | cancel an already-Cancelled transfer | `409 Transfer.AlreadyReceivedOrCancelled` |
| FR-ADJ-003 | confirm one's own adjustment with a real counted-vs-system difference (threshold literally `0`) | `403 Adjustment.CannotConfirmOwnAdjustment`, zero stock movement |
| FR-RET-003 | ToSupplier return, FEFO-allocated, confirm | stock decremented; cancel with a reason reverses it exactly |
| FR-RET-002 | FromBeneficiary return against a real prior distribution, no explicit batch | resolves to the exact batch that distribution issued |
| FR-RET-003 | FromBeneficiary return exceeding what was actually distributed | `409 Return.ExceedsDistributedQuantity` |
| FR-RET-003 | the same beneficiary/product, a smaller return within the distributed total | `204`, stock incremented correctly |

Test data (two warehouses, unit, category, supplier, product, a receipt, two transfers, an
adjustment, two returns, a beneficiary, a distribution) removed via raw SQL and
`TRUNCATE ... CASCADE` (N6/N7's own precedent) after verification. No regression in the permission
catalog (103) - N8 added zero new permission constants (`Returns.*`/`Transfers.*`/`Adjustments.*`
were already declared in N0).

## N9 corrections to the plan, made while building it (final session)

Thirteen report query endpoints (FR-RPT-001..013), the dashboard aggregate (FR-DSH-001), the
`Storekeeper`/`InventoryManager` roles, the seven `inv.Settings` keys (FR §20) and the two
`LowStockJob`/`ExpiryAlertJob` background services, resx entries for every N5-N9 error code, and
the plan's own README/CLAUDE.md/PROGRESS.md exit-criteria documentation.

- **A real EF Core query-translation bug, the exact class H17's own CLAUDE.md entry already
  documents, rediscovered live rather than assumed avoided**: `GET /api/inventory/reports/current-stock`
  and `/low-stock` both returned `500` on first boot - `OrderBy`/`Where` applied to an
  `IQueryable<TCustomRecord>` that already came from a `.Select(x => new TCustomRecord(...))`
  projection fails to translate. Found and fixed in five report handlers
  (`GetCurrentStockReportHandler`, `GetLowStockReportHandler`, `GetExpiringStockReportHandler`,
  `GetSupplierHistoryReportHandler`, all four in `StockReports.cs`/`PartyReports.cs`, plus three
  more in `BeneficiaryReports.cs` - `GetDistributionReportHandler`, `GetBeneficiaryAssistanceReportHandler`,
  `GetAidValueReportHandler`) by restructuring to filter/order on the RAW joined tuple before the
  final `Select`, or - for `GetLowStockReportHandler`'s own correlated-subquery case, where that
  isn't possible - materializing to memory right after the `Select` and paging in C#.
  `GetBatchTraceabilityReportHandler`, `GetStockMovementReportHandler`, `GetAdjustmentReportHandler`,
  `GetTransferReportHandler`, `GetNeedsFulfilmentReportHandler` (a pure in-memory evaluator loop,
  never EF-translated), `GetSupplierCatalogueReportHandler` and `GetInventoryDashboardHandler`
  were checked by hand and confirmed already safe - none needed a fix. **Check this deliberately in
  any future report/list handler that orders after a `Select` into a bespoke record** - a clean
  `dotnet build` proves nothing about whether the query actually executes, the same lesson H17
  already learned once.
- **A second real bug, found only by exercising the live endpoint with the default request shape,
  not by reading the code**: `ReceiveTransferHandler.HandleAsync` (`ReceiveTransfer.cs:71`) called
  `command.Items.ToDictionary(...)` directly - `command.Items` is `null`, not an empty list, when a
  caller omits the `items` array entirely, which is the DOCUMENTED default path (every line
  received at its full dispatched quantity, resolved at line 77's own fallback) - so the single
  most common way to call this endpoint threw `ArgumentNullException` before ever reaching that
  fallback. Fixed with `(command.Items ?? []).ToDictionary(...)`. A reminder that "the happy path
  with no optional fields filled in" is worth calling for real, not inferred safe from the presence
  of a fallback branch three lines later that the crash never let execute.
- **§2.7's `warehouseId`/`supplierId` filter pair (added to the plan document by the owner,
  2026-09-22, mid-session) is a real, substantial addition this session absorbed rather than
  deferred** - every list/report endpoint the decision names (`stock`, `stock transactions`
  [FR-RPT-002], `batches` [FR-RPT-001/004], `receipts`, `distributions`, `transfers`, `returns`,
  `adjustments`, and all 13 §4 N9 reports) now takes both as optional query parameters, composing
  WITH `ApplyWarehouseScope`/the caller's own kept warehouses (scope narrows first, an explicit id
  narrows further within it, never around it) rather than replacing it. Two new `IQueryable`
  extension overload families, `ApplyWarehouseFilter`/`ApplySupplierFilter`, added beside
  `ApplyWarehouseScope` in `WarehouseScopeExtensions.cs` (matching that file's own seven-overloads-
  not-a-generic-method shape, since each entity reaches its warehouse/supplier reference
  differently) - `ApplySupplierFilter` takes `InventoryDbContext` explicitly for the four entities
  that only carry a supplier reference through a batch join (`Stock`, `StockTransaction`, and via
  each own item table for `Distribution`/`StockTransfer`/`StockAdjustment`), matching this module's
  own established inline-join style; `StockReceipt`/`StockReturn` filter directly against their own
  `SupplierId` column. **Four documented, deliberate exemptions from the pair, not gaps**:
  `GetLowStockReportQuery` has no `SupplierId` (`ProductStockLevel` carries no batch, hence no
  supplier reference at all); `GetNeedsFulfilmentReportQuery` has neither (`BeneficiaryNeed` has no
  `WarehouseId` column, N1's own shape); `GetBatchTraceabilityReportQuery` has neither (deliberately
  org-wide by design, already documented at N7; the batch itself already pins the supplier in the
  response, so a second filter on the same axis would be redundant); `GetSupplierCatalogueReportQuery`
  has no `WarehouseId` (master-data catalogue links have no warehouse of their own, N3's own
  precedent). `GetTransferReportQuery` keeps its existing, more precise `SourceWarehouseId`/
  `DestinationWarehouseId` pair alongside the new unified `WarehouseId` (matches either side, same
  rule as `ApplyWarehouseScope(StockTransfer)`) rather than replacing it - a caller distinguishing
  source from destination is a real use case the plan text never asked to remove. Verified by hand,
  not reasoned: two receipts confirmed against the same product from two different suppliers into
  one warehouse produced `totalCount: 2` unfiltered on `current-stock`/`stock-movement`/
  `supplier-history`/`GET /api/inventory/stock`/`GET /api/inventory/receipts`, and exactly `1` when
  filtered to either supplier alone - proving the filter genuinely narrows rather than being a
  silently-ignored parameter.
- **`Storekeeper`/`InventoryManager` are seeded from `Hr.Infrastructure`, not `Inventory.*`** -
  Identity/Roles are Hr-owned (Association's D4), so `Hr.Infrastructure/Seeding/RoleSeeder.cs`/
  `RoleClaimSeeder.cs` are the only correct place, even though every permission string they grant
  is Inventory's own. `Hr.Contracts/InventoryRoleNames.cs` (two constants) is the only new public
  surface; `RoleClaimSeeder`'s own `StorekeeperPermissions()` is 31 bare-string permission
  literals - a documented, deliberate exception to "never a bare string," forced by `Hr` having no
  project reference to `Inventory.Contracts` (the reverse direction has no precedent before N9;
  confirmed no rule anywhere forbids it, since cross-module reads were always specified as
  `Hr.Contracts`/`Inventory.Contracts` interfaces, not a one-way street, but a literal
  `ProjectReference` from `Hr` to `Inventory.Contracts` would still be a real new coupling this
  session chose not to introduce for two constants). `InventoryManager` is seeded via
  `registry.All.Where(p => p.Module == "Inventory" && p.Permission != "Inventory.Warehouses.AssignKeeper")` -
  every Inventory permission except the one that grants warehouse visibility itself. Verified by
  hand: `Admin` = 65, `Storekeeper` = 31, `InventoryManager` = 64 Inventory permission claims after
  a fresh seed.
- **`Setting`/`SettingKeys`/`InventorySettingsReader` mirror `Hr.Domain.Setting`'s own shape
  exactly**, including the sentinel-value lesson: `Setting.Seed`/`Create` throw
  `ArgumentException.ThrowIfNullOrWhiteSpace` on the value, so `DefaultWarehouseId`'s "no default"
  state is seeded as the literal string `"(none)"`, never an empty string - `UpdateInventorySettingHandler`'s
  own validation switch accepts `"(none)"` or a valid `Guid` for that one key.
- **The three settings gaps N7/N8 themselves recorded as deliberate, deferred-to-N9 hardcoded
  constants are now wired to real reads** - `ConfirmDistribution.cs`'s `RequireDistributionProof`/
  `NeedPeriodAnchor` and `ConfirmAdjustment.cs`'s `AdjustmentApprovalThreshold` all now call
  `InventorySettingsReader.GetBoolAsync`/`GetEnumAsync`/`GetDecimalAsync` against the live
  `Setting` table instead of a `private const`. N8's own prediction proved correct: replacing the
  hardcoded `AdjustmentApprovalThreshold` default (also `0`, seeded identically) changed nothing
  observable, since the literal value carried forward unchanged - the wiring is what changed, not
  the number.
- **`LowStockJob`/`ExpiryAlertJob` use a short, fixed 1-minute kernel `PeriodicTimer` tick that
  self-throttles against a LIVE setting value re-read every tick**, not a single long interval
  captured once at construction - a `BackgroundService` constructor cannot do an async DB read, and
  the interval itself (`LowStockCheckIntervalMinutes`) is meant to be admin-editable at runtime
  without a restart. Dedup against re-alerting on every tick uses the same
  notified-timestamp-cleared-on-recovery shape `ProductStockLevel.LowStockNotifiedAt` already
  established; `ProductBatch` gained the identical `ExpiryNotifiedAt`/`MarkExpiryNotified`/
  `ClearExpiryNotification` shape (migration `N9SettingsAndExpiryAlert`, same migration as the new
  `Settings` table).
- **Resx entries added for every fixed-text `Error.Code` introduced N5 through N9** (82 codes,
  both `ErrorMessages.resx` and `.en.resx` - `BeneficiaryErrors`, `NeedErrors`, `LookupErrors`,
  `ReceivingErrors`, `DistributionErrors`, `TransferErrors`, `ReturnErrors`, `AdjustmentErrors`,
  `SettingErrors`, `BatchErrors`), following LEAVE-2's own convention exactly - no parameterized
  `Error` factory exists among any of these ten files, so none needed skipping. Verified end to
  end, B3's own proof shape: `Batch.NotFound` and `Distribution.NotFound` both resolved to their
  Arabic string with no `Accept-Language` header, and to the correct English string with
  `Accept-Language: en`. **A pre-existing gap this session did NOT close, flagged rather than
  silently expanded into**: N1-N4's own error files (`WarehouseErrors`, `ProductErrors`,
  `SupplierErrors`, `ProductCategoryErrors`, `UnitOfMeasureErrors`, `SupplierProductErrors`,
  `ContributionKindErrors`) have zero resx entries of their own - out of this session's named
  scope (N5-N9's own codes only), a real gap for whichever future session next touches that area.
- **Correction, INV-FIX-0: the claim below was wrong - N9 added 3 handler-class suppressions, not
  0.** `AssignWarehouseKeeperHandler`/`RemoveWarehouseKeeperHandler` (N2) and
  `GetNeedsFulfilmentReportHandler` (N7, `BeneficiaryReports.cs`) predate N9; N9 itself added
  `GetDistributions.cs` (the beneficiary-distribution-history query, moved into this file at N9),
  `GetBeneficiaryAssistanceReportHandler` and `GetBatchTraceabilityReportHandler` -
  `BeneficiaryReports.cs`/`StockReports.cs` did not exist before N9. Left here, struck through in
  spirit rather than deleted, so a future session sees the correction rather than a silently fixed
  number:
- ~~AMS0002 handler-class suppression count is unchanged by N9's own new code - 6 total across the~~
  ~~module~~, all pre-existing from N2/N7 (`AssignWarehouseKeeperHandler`, `RemoveWarehouseKeeperHandler`,
  `GetBeneficiaryDistributionHistoryHandler`, `GetNeedsFulfilmentReportHandler`,
  `GetBeneficiaryAssistanceReportHandler`, `GetBatchTraceabilityReportHandler`) - comfortably under
  the eight-suppression tripwire Hr's own `CLAUDE.md` section established. Zero non-handler-helper
  suppressions exist in Inventory (that FIX-5-shaped widening was never backported to this branch,
  N4's own documented note). **The count itself (6 total) was right; only "unchanged by N9" was
  wrong.** See INV-FIX-0's own CLAUDE.md entry for the current, correct picture (per-module
  ceiling, and Inventory's first 4 non-handler-helper suppressions, added by the FIX-5 merge).

**Verified by hand against a live boot, not reasoned** (full end-to-end pass, real HTTP round trips
throughout, admin token):

| Area | Check | Result |
|---|---|---|
| all 13 reports + dashboard | called against an empty database first | every one returned `200`/`{"items":[],"totalCount":0}` (batch-traceability with no id params returned `404 Batch.NotFound`, correctly) |
| current-stock, expiring-stock, low-stock | called against real seeded data (warehouse, product, confirmed receipt with a batch) | correct real rows, correct `totalCount`, correct dashboard aggregate (`210.00` stock value = `20 × 10.50`) |
| distributions, aid-value, beneficiary-assistance, needs-fulfilment | called against a real confirmed distribution and a real Need | correct rows; aid-value `52.50 = 5 × 10.50`; dashboard `distributionsThisMonth`/`beneficiariesServedThisMonth` both `1`; needs-fulfilment shortfall `10` (the 5-unit distribution wasn't linked to the Need, correctly not counted as issued) |
| transfers, adjustments | a real dispatched+received transfer, a real Draft adjustment | transfers report shows both `Received` and `Dispatched` status rows correctly; adjustment self-confirm correctly rejected (`403`) under the live `0` threshold |
| §2.7 filter pair | two receipts confirmed from two different suppliers into one warehouse | `supplierId` genuinely narrows `totalCount` from 2 to 1 on every endpoint tested (see above); `warehouseId` still composes with scope, a wrong id returns `0`, not an error |
| Storekeeper/InventoryManager seeding | fresh seed, `role_claims` count per role | `Admin` 65, `Storekeeper` 31, `InventoryManager` 64 |
| resx localization | `Batch.NotFound`/`Distribution.NotFound` under no header, `Accept-Language: ar`, `Accept-Language: en` | Arabic string, Arabic string, English string - all three correct |

All test data (two warehouses, category, unit, product, two suppliers, two confirmed receipts,
plus an earlier round's beneficiary/need/distribution/transfer/adjustment) removed via raw SQL and
`TRUNCATE ... CASCADE` (N6-N8's own precedent for `StockTransactions`) after verification; `\dt`
confirmed every business table empty, `Settings` (7) and `ContributionKinds` (3) confirmed intact.
API server process stopped. No regression in the permission catalog (103, unchanged - N9 added
zero new `InventoryPermissions` constants; `Storekeeper`/`InventoryManager` are role seeds, not
new permission strings).

**The Inventory module plan is complete as of this session: N0-N9, 10 sessions total.**

**Correction, INV-FIX-0: not true as it stood.** A dedicated implementation review
(`INVENTORY-IMPLEMENTATION-REVIEW.md`, kept outside this repository) found 7 blockers, 9 high-
severity findings and 14 medium ones against N0-N9, plus the missing FIX-5 through FIX-9 merge
below. Remediation runs as INV-FIX-0 through INV-FIX-5, worked in order; see PROGRESS.md's own
INV-FIX entries for what has actually been proved, phase by phase. Do not read "the plan is
complete" above as still true until those phases land.

**Correction, Phase 6 (final): all six phases have now landed, with evidence, not asserted.**
INV-FIX-0 through INV-FIX-5 are each committed separately (one commit per phase, per the
remediation's own ground rules), and every finding in every phase was verified against a live
boot - `\dt inv.*` (28 tables), the sequence catalog (7), and `GET /api/permissions/catalog` (66
Inventory + 27 HR + 9 Identity + 2 Settings = 104 total; Admin 104 role claims, Storekeeper 31,
InventoryManager 65) all confirmed directly against the running database and API immediately
before this correction was written, not carried forward from an earlier session's own count. The
review's own 7 blockers, 9 high-severity findings and 14 medium ones are each addressed in a named
phase above (B1-B7 in Phase 1, H1-H9 across Phases 1-5, M1-M14 across Phases 2-5) - see this
file's own INV-FIX-1 through INV-FIX-5 sections for which phase closed which finding, and
PROGRESS.md's matching entries for the live proof of each. Two items were explicitly NOT closed,
disclosed rather than silently dropped: the pre-existing ~56-code HR resx gap INV-FIX-5's own audit
surfaced (out of this remediation's own Inventory scope) and the adjustment report's own missing
quantity column (INV-FIX-3's own finding, still true - "the adjustment report shows the loss
quantity" is verifiable only against the database directly, not through that report's own JSON
shape).

## INV-FIX-0 - merge FIX-5 through FIX-9, and the AMS0002 ceiling

`inventory-n0` branched from `master` before `fix-5-through-9-post-fix4-review` was merged there,
so N0-N9 never built against FIX-5's widened AMS0002 or FIX-9's culture-invariant parsing.
INV-FIX-0 merges that branch into `inventory-n0` (not into `master` - the owner merges both lines
to `master` later, in that order).

- **The merge itself must build - no commit on this branch may fail to build.** `git merge-tree`
  predicted conflicts in `ScopeAnalyzer.cs` and `PROGRESS.md` only; both were resolved by hand
  before the merge commit (FIX-5's widened `AnalyzeMemberAccess`, Inventory's own
  `ScopedSetTypeNames`/`ScopeGateMethodNames`, both kept; PROGRESS.md's two sections kept in full,
  FIX-5 through FIX-9 ordered before the Inventory module section since it continues directly from
  FIX-4).
- **FIX-5's widening surfaced exactly 4 real AMS0002 errors in Inventory, not the wider list the
  external review guessed at** (`BatchResolver`, `WarehouseScopeGuard` and `InventorySettingsReader`
  read no watched `DbSet<T>` and stayed clean): `StockEngine.TryDecrementAsync`,
  `StockTransactionWriter.Record`/`Reverse`, `LowStockJob.CheckAsync`, `ExpiryAlertJob.CheckAsync`.
  `StockEngine.IncrementAsync` also stayed clean - it writes through raw
  `ExecuteSqlInterpolatedAsync`, never a `DbSet<Stock>` property access, so condition (a) never
  sees it.
- **All 4 are legitimately unscoped, not real gaps - each got a per-method pragma, matching
  `AccessRails.cs`'s own per-method shape, not a class-wide one.** `StockEngine` and
  `StockTransactionWriter` are engine primitives: by the time either runs, the caller has already
  scope-checked the warehouse the `(productId, warehouseId, batchId)` triple belongs to, one call
  frame up - the identical relationship HR's `ScopeGuard` has to a handler's own second, unscoped
  tracked fetch. `LowStockJob`/`ExpiryAlertJob` are system-wide background work with no caller to
  scope by at all - a low-stock or expiry check is inherently org-wide (it sums a product's stock
  across every warehouse against its own minimum), the same shape jobs/seeders already had in Hr.
- **Positive control, both directions, per this repository's own standard:** deleting
  `ApplyWarehouseScope` from `GetCurrentStockReportHandler` (`StockReports.cs`) failed the build
  naming `AMS0002` at that exact line; restored, green again. Deleting the pragma from
  `StockEngine.TryDecrementAsync` failed the build naming `AMS0002` at that exact line; restored,
  green again.
- **Owner decision, 2026-09-23: the eight-suppression ceiling is per module, not solution-wide.**
  Before this decision, a single repository-wide count would have put Hr's 5 handler pragmas plus
  Inventory's 6 at 11, over the ceiling FIX-5 wrote assuming one module. Each module now keeps its
  own count against its own ceiling of eight: **Hr 5, Inventory 6**, as of this session - see
  `ScopeAnalyzer.cs`'s own doc comment, updated to match.
- **Inventory's own closed, enumerated non-handler-helper list (FIX-5's pattern, kept separate
  from Hr's four-class list above) starts at 4 classes: `StockEngine`, `StockTransactionWriter`,
  `LowStockJob`, `ExpiryAlertJob`.** Adding to this list means naming the class and its reason
  here, the same rule as Hr's own list.

## INV-FIX-1 corrections to the plan, made while building it

B2/D4, B4, B5, H2/D2, H5, H8, H9, and C7's HR-side check for M6 (moved forward from its own later
phase, since B4/H9's own concurrency proofs need a real `409`, not the `500` every uncaught
exception got before this session). Full verification detail, including every live-boot proof, is
in `PROGRESS.md`'s own INV-FIX-1 entry - this section is the plan corrections only.

- **A real, pre-existing bug in `Hr.Domain.Access.PermissionEvaluator.ExpandImplications`, found
  by D2's own new permission, not looked for.** `Warehouses.OperateAll` (new, 66th permission,
  `ImpliedBy` `Stock.ViewAllWarehouses`, itself `ImpliedBy` `Stock.View`) is this registry's first
  chain deeper than one level - every existing chain (an action `ImpliedBy` its own entity's
  `View`) is exactly one level, so `ExpandImplications`'s single pass over the ORIGINAL granted set
  (not a fixed point, unlike its own sibling `ExpandDenials`, which already walks to a fixed point)
  happened to be enough every time until now. A user granted only `OperateAll` would have gained
  `ViewAllWarehouses` on that one pass but never `Stock.View` - fixed to the same fixed-point shape
  as `ExpandDenials`. This is a shared, cross-module fix (the evaluator has no module of its own;
  it computes the JWT's `permissions` claim for every employee, HR or Inventory permissions alike),
  not something scoped to Inventory - recorded here because D2's own new permission is what
  surfaced it, not because the bug was Inventory's to begin with.
- **A second, unrelated bug found while proving the fix above, deliberately NOT fixed in this
  session:** `GET /api/employees/{id}/permissions/{permission}/explain` never expanded
  implications at all, before or after the `ExpandImplications` fix - it computes its own
  `isGranted` from a raw role-claim/override query keyed on the exact permission string, a
  completely separate code path from `PermissionEvaluator.Evaluate`. A permission held only by
  implication (exactly the `OperateAll` case above) shows `PermissionExplanation_NotGranted` even
  though the JWT correctly grants it. Flagged as a follow-up task, not fixed here - conflating an
  HR-side, pre-existing display bug with an Inventory security-remediation session would make the
  actual fix (the evaluator itself) harder to review on its own.
- **C3's own SQL correction, applied as specified:** the B4 lock query aliases its own column
  `AS "Value"` (`SqlQuery<Guid>`'s own scalar-mapping convention for a non-composed query) and is
  materialized with `.ToListAsync(ct)` before any per-need read, not composed into a later query.
- **C11's re-run replaces whole (Product, Need) groups, not individual lines one-for-one.**
  FEFO re-run at confirm can change how many `DistributionItem` rows a group needs (a single
  10-unit line at add time might need to split across two batches by the time confirm re-derives
  it, or vice versa) - `ConfirmDistributionHandler` removes every non-overridden line in a group
  and inserts a fresh set from the new `BatchAllocator.Allocate` result, rather than trying to
  map old lines to new ones 1:1. `DistributionItem.IsBatchOverridden` (new column, migration
  `INVFIX1DistributionItemOverride`) is what keeps an explicitly-overridden line out of this
  re-run entirely.
- **H9's header-touch mechanism covers all five confirmable document types, not just
  Distribution** (Receipts, Distributions, Transfers, Adjustments, Returns) - 13 line-management
  handlers across 5 files, all calling a new `MarkLinesChanged()` on their own header entity
  (`SharedKernel.Entity.Touch()`, protected, bumps `UpdatedAtUtc` with no other state change,
  itself enough to advance Postgres's own `xmin` on save).
- **The live concurrent-race proof for H9 landed on the re-allocation path, not the
  `DbUpdateConcurrencyException` path** - both are real guarantees this session provides, but the
  specific interleaving that would force the `xmin` conflict (a line committed strictly between
  Confirm's own read and its own final save) is narrower than what a client-side `curl … &` race
  reliably hits. The run that DID happen (the concurrent line committed before Confirm's own
  read) is still a genuine, useful proof: it confirms Confirm's own FEFO re-run picks up
  whatever lines exist at read time with no double-count and no orphaned line, which is the
  actual property H9 exists to guarantee, whichever of the two mechanisms ends up catching a
  given race in production.
- **The 66th permission moves the counts:** `InventoryPermissionSource.ExpectedCount` is 66; Admin
  is 104 (103 + `OperateAll`); a legacy `InventoryManager` role (this repo's own dev database)
  went from 64 to 65 Inventory claims across the `Seed.InventoryRolesV2` migration step, live-
  verified, not assumed.

## INV-FIX-2 corrections to the plan, made while building it

B3/D1 and M1 - implicit batches now key on `(ProductId, SupplierId, UnitValue)`, not product alone,
so an untracked donation is attributable back to who gave it and at what value. Full verification
detail is in `PROGRESS.md`'s own INV-FIX-2 entry.

- **Two partial unique indexes, not the plan's original single widened one** - `C5`'s own answered
  question. `UX_ProductBatches_Tracked` (ProductId, BatchNumber, filtered on a real batch number)
  keeps a tracked product's existing uniqueness untouched; `UX_ProductBatches_Implicit`
  (ProductId, SupplierId, UnitValue, `.AreNullsDistinct(false)`, filtered on the sentinel
  `"(none)"` batch number) is the new one - `AreNullsDistinct(false)` is load-bearing, since the
  "unattributed" implicit batch (both `SupplierId` and `UnitValue` null) must still collide with
  itself rather than silently duplicating on every adjustment overage.
- **`BatchResolver.GetOrCreateImplicitBatchAsync` gained a third and fourth parameter
  (`supplierId`, `unitValue`) and a real 23505-retry**: a race between two concurrent receipts for
  the same never-before-seen `(product, supplier, unitValue)` triple is caught via an EF
  savepoint (`CreateSavepointAsync`/`RollbackToSavepointAsync`), then re-looked-up once rather
  than surfaced as a 500.
- **C5(e): a tracked-batch match now checks attribute agreement instead of blindly trusting the
  existing row.** A caller's own `ExpiryDate`/`UnitValue` on a matched batch number is compared
  against the existing batch's; a null on either side inherits the existing value (a caller who
  didn't retype it isn't asserting a different one), but a genuinely different non-null value on
  either field is rejected with the new `Batch.AttributesConflict` rather than the previous,
  undocumented "silently keep whatever was there first" behavior.
- **C5(b): an untracked product's adjustment line counts the PRODUCT, not one batch.**
  `StockAdjustmentItem.BatchId` is now nullable (migration
  `INVFIX2ImplicitBatchKeyAndAdjustmentBatch`, alongside the two-index change above);
  `AddAdjustmentItemHandler` branches on `Product.IsBatchTracked` - an untracked line's own
  `SystemQuantity` sums every implicit batch the product currently has in this warehouse, and a
  caller-supplied `BatchId` on an untracked product's line is rejected with the new
  `Adjustment.BatchNotAllowedForUntrackedProduct`. `ConfirmAdjustmentHandler`'s own untracked-line
  branch (`ApplyUntrackedProductCountAsync`) locks every one of those Stock rows `FOR UPDATE`,
  re-sums, and on a genuine count increase (more found than the system expected) routes the
  difference into the ONE unattributed implicit batch (`SupplierId`/`UnitValue` both null,
  obtained through the same `BatchResolver` the receiving path uses) - a physical overage has no
  donor or value to attribute it to. A decrease is taken oldest-batch-first, matching
  `BatchAllocator`'s own FEFO tie-break for a batch type with no expiry to sort by.
- **A real EF Core query-translation bug, the exact class this repository's own CLAUDE.md
  (H17/N9) already warns about, found only by calling the endpoint**: the untracked-count
  compare-and-set first tried `.Select(s => (s.BatchId, s.Quantity, b.CreatedAtUtc))` directly
  inside the EF query - Npgsql cannot deserialize the resulting Postgres composite ROW type back
  into a .NET tuple without `EnableRecordsAsTuples`. Fixed by materializing the joined,
  anonymous-typed shape first (`.ToListAsync`), then projecting to a tuple in memory afterward.
- **M1: the beneficiary distribution and beneficiary-assistance reports now filter by supplier at
  the LINE level** (joined through the line's own `ProductBatch.SupplierId`), not by whole
  document - a document mixing two donors' batches on different lines would otherwise show or hide
  the whole document based on one line's supplier.
- **`AddAdjustmentItemHandler`'s own pre-existing duplicate-line check (B5, INV-FIX-1) needed a
  nullable-`BatchId`-aware key** - `(ProductId, BatchId)` with `BatchId` possibly null now
  correctly treats "the same untracked product added twice" as a duplicate, not as two distinct
  null-keyed rows.

**Verified live, not reasoned** (a full account, including the exact request/response bodies, is
in `PROGRESS.md`): two donors each supplying the same untracked product at different unit values
produced two distinct implicit batches, correctly split on `current-stock`'s new `supplierId`
filter and on the beneficiary/aid-value reports' own per-line filter; a tracked-batch receipt with
a conflicting expiry on a second line under the same batch number was rejected with
`Batch.AttributesConflict`, and the identical call with a matching expiry (or none at all)
succeeded; an untracked-product adjustment counting 180 against a system total of 200 (100 + 100
from two donor batches) correctly decremented the older batch first; the 23505 retry path was
forced by temporarily disabling the resolver's own pre-check and confirmed the exception is
`23505` (unique_violation on the new partial index), not `23P01` (LEAVE-2's own reminder that the
two codes are not interchangeable, re-checked rather than assumed here since this is the same
class of "which SQLSTATE does this constraint actually raise" question).

## INV-FIX-3 corrections to the plan, made while building it

B6/D3, H3, M14. Full live-boot verification record is in `PROGRESS.md`'s own INV-FIX-3 entry.

- **Only the two events D3 named are implemented, exactly as decided** - `StockReceived`
  (`ConfirmStockReceiptHandler`, once per confirmed receipt, not once per line - N6's own recorded
  gap) and `DistributionEntitlementOverridden` (`ConfirmDistributionHandler`, once per (Product,
  Need) group whose guard was actually bypassed at this confirmation, never once per distribution -
  a multi-need distribution can override some groups and not others). Both go through
  `db.Outbox().Enqueue` inside the same transaction that confirms the document; neither has a
  consumer yet (`OutboxProcessor` treats zero consumers as a no-op by design, H16's own
  precedent) - the row in `shared.outbox_messages` is real either way.
- **M14's three-way split needed a permission check ordered BEFORE the reason check, not after** -
  a caller who supplied a reason but lacks `Inventory.Distributions.OverrideEntitlement` must see
  `OverrideEntitlementNotPermitted`, not `OverrideReasonRequired` (telling an unauthorized caller
  "just add a reason" would be actively misleading). The three outcomes: no reason and no override
  attempted → parameterized `EntitlementExceeded(remaining)` (no resx entry, per LEAVE-2's own
  convention for a factory message with real numbers in it); a reason given without the permission
  → `OverrideEntitlementNotPermitted` (already declared since H1-era work but never actually wired
  to fire until this session); the permission held but no reason given → the new
  `OverrideReasonRequired`.
- **H3: the Transit Loss adjustment line's shape changed from equal system/counted quantities (a
  deliberately zero-difference record) to `SystemQuantity = shortfall, CountedQuantity = 0`** - the
  adjustment report reads `Counted - System` as the loss, so the old shape always showed zero no
  matter how much was actually lost in transit. The new shape names the loss directly. Still moves
  no stock (nothing calls `StockEngine` for this line, and the `transitLoss.Confirm(...)` call
  right after is a plain domain state change, not `ConfirmAdjustmentHandler`'s own stock-applying
  code path) - the source warehouse already lost the full dispatched quantity at dispatch time, and
  applying a second decrement here would double-count it.
- **A real, pre-existing gap surfaced while proving H3, not fixed in this session:**
  `AdjustmentReportRow` (`GetAdjustmentReportQuery`'s own contract) carries no quantity/difference
  field at all - header-only (number, warehouse, date, reason, status), for every adjustment reason,
  not just Transit Loss. "The adjustment report shows the loss quantity" from the plan's own H3
  proof step could not be verified through that report as written; the loss quantity was instead
  verified directly against `inv."StockAdjustmentItems"` (`CountedQuantity - SystemQuantity` equals
  the exact shortfall). Flagged here rather than silently expanding INV-FIX-3's own scope to add a
  field to a contract Phase 5's own H6/H7 work is closer to already touching.

## INV-FIX-4 corrections to the plan, made while building it

B7, H1, H4, M3, M4, M5, M6 (remaining), M9. Full live-boot verification record is in
`PROGRESS.md`'s own INV-FIX-4 entry.

- **B7: `OrganizationCalendar` (`BuildingBlocks`) is FIX-8's `Hr.Application.Features.Leaves.LeaveCalendar`
  promoted, not a second implementation.** HR's own `LeaveCalendar` is now a thin delegating alias
  (`Today`/`ToLocalDate` both forward), so every existing HR call site is unchanged. A third method,
  `LocalDayStartUtc(DateOnly)`, is new - needed because `MovementReports.cs`'s own date-bound
  builder was comparing a UTC-stamped `TransactionDate` column against a NAIVE
  `fromDate.ToDateTime(TimeOnly.MinValue)` (midnight **UTC** on that calendar date), not midnight
  in Egypt local time - the same 2-3-hour nightly gap FIX-8 already fixed for HR, just never
  ported to Inventory's own report queries. All 13 Inventory "today" call sites (confirmed by
  grep, not assumed - 17 raw `DateOnly.FromDateTime` hits total, 4 of which are a different
  pattern entirely: converting a batch's own `CreatedAtUtc` to a `DateOnly` for FEFO tie-break
  sorting inside an EF LINQ query, which cannot call a C# static method and stays untouched)
  now route through `OrganizationCalendar.Today`/`ToLocalDate`.
- **H1: a shared `PagingRules`/`DateRangeRules` pair (`BuildingBlocks.Validation`)**, applied to
  every Inventory report query - NONE of them had a validator before this session (`GetAdjustments`/
  `GetReturns`/etc.'s own siblings existed, but not one report handler across `StockReports.cs`,
  `MovementReports.cs`, `PartyReports.cs`, `BeneficiaryReports.cs`). `DateRangeRules` rejects
  `toDate < fromDate` and any date past year 2100, cross-checked via a `RuleFor(x => x)` pattern
  since FluentValidation has no built-in two-property comparison for optional fields.
  `GET /api/inventory/stock` (N2's own minimal, unpaged slice) gained real paging
  (`GetStockQuery.Page`/`PageSize`, a new `StockListPage` contract) rather than waiting for a
  session that was never going to come back to it - an unpaged, warehouse-wide stock listing has
  no natural upper bound the way a date-ranged report does.
- **H4: `ReceiveTransferHandler` used to silently accept a duplicate or unknown `TransferItemId`** -
  a duplicate would let the second entry's `ReceivedQuantity` silently overwrite the first's in the
  handler's own `ToDictionary` call (rejected at the validator); an id naming a line that doesn't
  belong to this transfer was silently ignored by the same dictionary lookup (rejected in the
  handler with the new `Transfer.UnknownItem`, since the check needs the transfer's own real item
  ids, not just the request shape). `DiscrepancyReason` capped at 450.
- **M3: `ExpiryWarningDays` (the setting) and `daysAhead` (the expiring-stock report's own filter)
  share the same 3650-day (10-year) cap** - unbounded, either one could turn "batches expiring
  soon" into "every batch in the system".
- **M4: one shared `EnumInput.TryParseDefined<T>` (`BuildingBlocks`)**, replacing every bare
  `Enum.TryParse` in Inventory (21 call sites found by grep, not assumed) - a query filter's own
  undefined enum string used to be silently treated as "no filter" (the handler's own `if
  (Enum.TryParse(...))` guard just skipped applying the `Where`), returning every row instead of a
  400; a command validator's own bare `Enum.TryParse<T>(s, out _)` accepted an in-range-but-undefined
  NUMERIC string (e.g. `"99"` for a byte-backed enum) since `TryParse` alone never checks
  `IsDefined`. `InventorySettingsReader.GetEnumAsync<TEnum>`'s own inline copy of the identical
  parse-plus-`IsDefined` logic was refactored onto the same helper, so there is exactly one
  implementation, not two that could drift. `CreateAdjustmentValidator` additionally rejects
  `AdjustmentReason.TransitLoss` outright - a system-generated reason (H3's own
  `ReceiveTransferHandler` shortfall record) that must never be hand-selectable, or a caller could
  create a zero-authorization-trail "loss" adjustment indistinguishable from a real one.
- **M5: every report/list `OrderBy` that lacked a genuinely unique sort key gained a
  `.ThenBy(x => x.Id)` (or the nearest equivalent - a line item's own id, a keeper's `EmployeeId`,
  a batch id inside a trace)** - found by grep across the whole module (16 call sites), not
  guessed at. A handful were already unique by construction (a document number sequence, a
  `Setting.Key` primary key, an `AidValue` report's own `GroupBy` key) and were left alone rather
  than padded with a redundant tie-breaker.
- **M6 (remaining): a duplicate TRACKED batch number racing two concurrent receipts is not
  independently re-proven in this session** - it is the identical mechanism Phase 1's
  `GlobalExceptionHandler` (23505 → 409) and Phase 2's own implicit-batch race proof already
  verified end to end (a real 23505 caught and mapped, confirmed via the API log), just against
  `UX_ProductBatches_Implicit` rather than `UX_ProductBatches_Tracked` - both are ordinary Postgres
  unique-index violations the same handler catches identically, and forcing this exact second race
  would only re-demonstrate a mechanism already shown to work, not reveal anything new.
- **M9: `SetBeneficiaryActiveHandler`'s reactivation path re-enters
  `UX_Beneficiaries_NationalId`'s own filtered scope (`WHERE "IsActive"`)** - a national id free
  while a beneficiary was inactive can by now belong to a different active beneficiary. Checked up
  front (`BeneficiaryErrors.NationalIdTaken`, a real 409 business failure, not a database
  anomaly), with a caught 23505 as a race backstop for two concurrent reactivations landing on the
  same collision.

## INV-FIX-5 corrections to the plan, made while building it

H6, H7, M2, M7, M8, M10-M13. Full live-boot verification record is in `PROGRESS.md`'s own
INV-FIX-5 entry.

- **H6 reverses N9's own "`Inventory.Reports.Export` is a frontend-only gate... never referenced
  server-side" decision.** Every paged report query gained an `Export` flag (default `false`,
  appended last so no existing positional call site broke); the endpoint checks
  `Inventory.Reports.Export` before the query even reaches its handler when `export=true` is
  passed, and `BuildingBlocks.Validation.PagingRules.ApplyExportAwarePagingRules` raises the
  `PageSize` cap from 200 to 5000 only for that same flag. `GET /api/inventory/transactions`
  (`Inventory.Transactions.View`) reuses `GetStockMovementReportQuery`/`Handler` under a narrower
  permission rather than duplicating the ledger read; `GET /api/inventory/batches`
  (`Inventory.Batches.View`) is new, scoped through `db.StockTransactions.ApplyWarehouseScope(...)`
  (C8) rather than current `Stock` rows - a batch fully depleted in a warehouse still belongs to
  that warehouse's own traceability surface, which a Stock-row-based scope would silently drop.
- **H7's audit found the real gap was 17 codes, not fewer or more** - a script diffing every
  `Error.*("Code"` string under `src/Modules/**/Errors` against both resx files' keys, confirmed
  by hand to be exactly `CategoryErrors`/`ContributionKindErrors`/`ProductErrors`/`SupplierErrors`/
  `SupplierProductErrors`/`UnitOfMeasureErrors`/`WarehouseErrors` (N9's own flagged gap) plus this
  session's own 3 new fixed-text codes (`Receipt.ContributionKindInactive`,
  `Receipt.QuantityMustBeInteger`, `Report.ExportNotPermitted`) - all 20 now have entries in both
  files. **A second, much larger, previously-unknown gap surfaced by the same script, deliberately
  NOT fixed in this session**: roughly 56 fixed-text HR codes across `AuthErrors`/`EmployeeErrors`/
  `DepartmentErrors`/`RoleErrors`/`PermissionErrors`/`JobTitleErrors`/`ContractTypeErrors` have
  never had a resx entry, predating B3's own convention entirely - confirmed real (each one a
  plain `Error.X("Code", "fixed text")`, not a parameterized factory the LEAVE-2 convention would
  exempt). Out of this session's own Inventory-remediation scope; flagged here rather than
  silently expanded into or silently ignored. A future HR-focused session should treat this as its
  own real, disclosed finding, not rediscover it as a surprise.
- **M2: `Setting` implements `IAuditable` - a deliberate asymmetry with HR's own `Setting`, which
  does not, and stays that way.** `AuditSaveChangesInterceptor` resolves a row's primary key
  generically (`EntityEntry.Metadata.FindPrimaryKey()`), so a string key needs no special handling.
  The paired `xmin` concurrency token surfaced a real, verified correction to FIX-2's own
  documented finding: FIX-2 (HR's `RefreshToken`) found the scaffolded
  `AddColumn<uint>("xmin", ...)` fails outright against a real database (`ERROR: column name
  "xmin" conflicts with a system column name`) and hand-emptied both migration bodies. Re-checked
  here on the current tool/provider versions before writing anything: `dotnet ef migrations
  script` for the identical scaffolded call emits NO `ALTER TABLE` for `"xmin"` at all - the
  provider now recognizes and skips a rowversion-mapped `"xmin"` shadow property. A real behavior
  difference, not assumed unchanged; the `AddColumn`/`DropColumn` calls were removed anyway,
  matching FIX-2's own defensive shape rather than depending on an undocumented, version-specific
  provider special case.
- **M7: `GetInventoryDashboardHandler`'s `needsDueThisPeriod` and `GetNeedsFulfilmentReportHandler`
  both had a real N+1** - one confirmed-distribution-history query PER active/candidate need
  inside the loop, not just in theory. Both replaced with one grouped query
  (`DistributionItems` joined to confirmed `Distributions`, materialized once, turned into an
  `ILookup<Guid, ConfirmedDistributionRecord>` keyed by `NeedId`) evaluated in memory afterward.
  Stays org-wide in both places, matching N7/N9's own needs-fulfilment exemption (a Need carries no
  `WarehouseId` of its own).
- **M8: `CreateStockReceiptHandler`/`UpdateStockReceiptHeaderHandler` only ever checked a
  contribution kind EXISTED, never that it was active or routed to inventory** - both checks
  already existed at CONFIRM time (`ConfirmStockReceiptHandler`, H13-era), so a Draft could be
  built and fully lined out against an inactive or non-routing kind before failing, only at the
  very end. Checked at create and header-update time too now (`Receipt.ContributionKindInactive`,
  new). `AddStockReceiptItemHandler`/`UpdateStockReceiptItemHandler` gained the same
  `UnitOfMeasure.AllowsFractions` check `AddDistributionItemHandler` already had
  (`Receipt.QuantityMustBeInteger`, new, matching `Distribution.QuantityMustBeInteger`'s own
  shape).
- **M10/C9: the collation migration creates `ar_eg_icu` itself** (`CREATE COLLATION IF NOT EXISTS
  public.ar_eg_icu (...)`, identical DDL to HR's own `InitialHr` migration) rather than depending
  on HR's migration having already run - a safe no-op in the normal case (both modules sharing one
  database), load-bearing only for a hypothetical deploy of the Inventory migrations alone. All 9
  Inventory Arabic name columns (`Warehouses`/`UnitsOfMeasure`/`Suppliers`/`SocialStatuses`/
  `Products`/`ProductCategories`/`ContributionKinds`/`CaseTypes`/`Beneficiaries.FullNameAr`) now
  carry it, matching HR's own `EmployeeConfiguration`/`DepartmentConfiguration` precedent exactly.
- **M11: a second, statement-level trigger closes the one gap N1's own row-level immutability
  trigger has** - `BEFORE UPDATE OR DELETE ... FOR EACH ROW` never fires for `TRUNCATE` (a
  statement-level operation with no per-row semantics at all). The new
  `trg_stock_transactions_no_truncate` trigger reuses N1's own `inv.stock_transactions_immutable()`
  function unchanged (it references neither `NEW` nor `OLD`, so the identical function is valid at
  both row and statement level) - not a second copy of the same unconditional `RAISE EXCEPTION`.
- **M12: `IFileStorage`/`FileStorageOptions` registration moved out of `HrModule.Register` into a
  new `BuildingBlocks.Web.Files.FileStorageServiceCollectionExtensions.AddFileStorage`, called
  once from `Api/DI.cs`'s own `AddApi`** - a shared, cross-cutting service (both HR's own
  contract/profile-image uploads and Inventory's own distribution-proof uploads write through it)
  has no business being registered as a side effect of one specific module's own composition root;
  a future deploy that reorders or drops modules must not silently lose it.
- **M13 - correction, INV-FIX-7/R1: the bullet below was wrong, and the reversal it describes was
  never approved.** The owner's own M13 requirement was "threshold `0` means the gate is off"
  (`needsSecondConfirmer = threshold > 0 && totalAbsoluteDifference > threshold`). INV-FIX-1/B5
  shipped the bare comparison instead (`totalAbsoluteDifference > threshold`, treating `0` as the
  STRICTEST setting), and every session from INV-FIX-1 through INV-FIX-5 re-confirmed that
  reversed behavior as correct without re-reading the owner's own requirement against it - this
  is a real defect, not a decision. `InventorySettingsSeeder.cs`'s own seeded description already
  said "0 = off" the whole time, contradicting the code. Fixed in INV-FIX-7/R1: see that entry.
  The bullet immediately below is preserved, struck through in spirit, as the record of the
  mistake rather than deleted:
  ~~**M13: verified, not re-coded** - `ConfirmAdjustmentHandler`'s own `needsSecondConfirmer =
  totalAbsoluteDifference > threshold` (INV-FIX-1/B5, unchanged by this phase) already treats a
  threshold of exactly `0` as the STRICTEST setting (any nonzero difference needs a second
  confirmer), not as "off" - matching N9/INV-FIX-1's own already-documented finding. This phase
  made no code change here; confirmed correct by reading the unmodified file, not by a fresh live
  test (the identical behavior was already live-proven in INV-FIX-1 and again in Phase 4's own M9
  proof pass).~~

## Known decisions from the INV-FIX-0..5 remediation - do not "fix" them

A consolidated pointer list (Phase 6) - each was already recorded in full where it was decided;
this only gathers the pointers so a future session doesn't rediscover any of them as a surprise.

| Decision | Where it was actually decided |
|---|---|
| `inv` schema tables are PascalCase, not snake_case (unlike the plan document's own illustrative snake_case example) | N1's own corrections section, this file |
| The AMS0002 handler-class suppression ceiling (8) is enforced PER MODULE, not solution-wide - Hr 5, Inventory 6 as of INV-FIX-0 | INV-FIX-0/C10, this file |
| Non-handler-helper AMS0002 suppressions are a closed, named list per module (Hr: 4 classes; Inventory: 4 classes), not a count | FIX-5's own section (Hr) and INV-FIX-0 (Inventory), this file |
| `Inventory.Stock.ViewAllWarehouses` (read) and `Inventory.Warehouses.OperateAll` (write) are deliberately two separate permissions, not one | D-INV-006, `PROGRESS.md` |
| An implicit batch keys on `(ProductId, SupplierId, UnitValue)`, not `ProductId` alone | D-INV-005, `PROGRESS.md` |
| Only 2 of WBF's 42 real Inventory integration events are implemented; the other 40 are deferred, not forgotten | D-INV-007, `PROGRESS.md`'s own deferred-events table |
| The Inventory roles are seeded once (a versioned marker), never re-asserted like HR's system roles | D-INV-008, `PROGRESS.md` |
| `Setting` is `IAuditable` in Inventory but NOT in Hr - a deliberate asymmetry, not an inconsistency to reconcile | INV-FIX-5/M2, this file |
| `Inventory.Reports.Export` is enforced server-side (INV-FIX-5/H6) - the opposite of N9's own original "frontend-only gate" framing, which is now stale and should not be treated as still true | INV-FIX-5, this file |
| A ~56-code HR resx gap (`Auth`/`Employee`/`Department`/`Role`/`Permission`/`JobTitle`/`ContractType`) is a real, disclosed, DELIBERATELY UNFIXED finding from INV-FIX-5's own resx audit - not missed, not silently ignored | INV-FIX-5, this file |
| The adjustment report (`GetAdjustmentReportQuery`) still has no quantity/difference column - a real, disclosed gap from INV-FIX-3, not closed by any later phase | INV-FIX-3, this file |
| ~~**Still OPEN (N3):**~~ **Closed by RVF** (`ContributionKind.Rename`, 409 `ContributionKind.LastRouting`): `UpdateContributionKindHandler` validates `NameAr`/`NameEn` but never persists them (`ContributionKind` has no `Update(nameAr, nameEn)`); `PUT /api/inventory/contribution-kinds/{id}` silently drops a name change. B1.3 had to repair its one corrupted row by a guarded SQL `UPDATE` (plus a hand-written `shared.audit_logs` row) for exactly this reason - a real gap, not fixed there (data-only session) | N5 corrections section and B1.3, `PROGRESS.md` |

## INV-FIX-7a - must-fix findings from a dedicated implementation review of INV-FIX-0..6

A review of `inventory-n0` at `20303de` (read, not run) found one owner-approved requirement
reversed without asking (R1), three regressions the fixes themselves introduced (R2/R3/R4), and two
gaps in earlier fixes (R6/R7), plus a role-seeding atomicity gap (R5). Full proofs are in
`PROGRESS.md`'s own INV-FIX-7a entry; this section is the corrections and decisions.

- **R1 corrects, not merely updates, this file's own prior text.** The INV-FIX-5 bullet above titled
  "M13: verified, not re-coded" was itself the mistake - it re-confirmed a reversed requirement
  (`totalAbsoluteDifference > threshold`, no `threshold > 0` guard) as correct without re-checking it
  against the owner's own approved M13 text. Kept in place, struck through, as the record rather than
  deleted - a future session should not "helpfully" restore the old reading from that history.
- **R2's fix changes WHERE the FEFO re-run groups, not what it re-derives.** Grouping by
  `(ProductId, NeedId)` (INV-FIX-1/H9/C11's own original shape) let two groups for the same product
  draw against the identical, not-yet-decremented stock query and both be handed the same batch -
  the SECOND group's real decrement then failed, not the allocation step itself (which has no
  cross-group awareness of what another group already "took" on paper). Grouping by product alone and
  splitting the result back across needs is the only shape where two needs sharing a product don't
  silently compete for the same batch twice.
- **R5's scratch-database attempt re-confirmed a fact worth recording generally, not just for this
  fix**: none of this repo's `IDesignTimeDbContextFactory` implementations
  (`SharedDbContextFactory`/`HrDbContextFactory`/`InventoryDbContextFactory`) read
  `ConnectionStrings__DefaultConnection` from the environment - each hard-codes the real dev
  connection string, by design (their own doc comments: "design-time only ... never used at
  runtime"). `dotnet ef database update`/`migrations add` therefore ALWAYS target the real dev
  database regardless of environment overrides, and cannot be pointed at a scratch database this
  way. A schema-only `pg_dump -s` piped into a fresh database is the workaround this session used.
  **This directly affects the still-pending Suppliers/Beneficiaries split plan's own Phase 2/C2
  migration-diff proofs**, which assumed an environment override would work - re-check this before
  that work resumes, and use the dump-based workaround (or add throwaway design-time factories) there
  instead of assuming the override functions.
- **R7's new helper (`ReturnableBatchResolver`, `Inventory.Infrastructure`) is added to Inventory's
  own non-handler-helper AMS0002 suppression list** (a closed, enumerated list per module, not a
  count - see FIX-5's and INV-FIX-0's own sections above). Inventory's list is now 5 classes:
  `StockEngine`, `StockTransactionWriter`, `LowStockJob`, `ExpiryAlertJob`, `ReturnableBatchResolver`.
  Reasoning: its only caller (`AddReturnItemHandler`) already scope-checks the return's own warehouse
  via `WarehouseScopeGuard` before ever calling it, the same relationship `StockEngine`'s own
  primitives have to their callers - not a suppression added to dodge a real gap. Handler-class
  suppression count is unaffected by this fix (still whatever it was before - this session added no
  new pragma to a CQRS handler).
- **R6's fix means a Draft receipt line's own `ExpiryDate` can legitimately be `null` even for a
  batch-tracked product with a shelf life** (the derivation no longer happens at add/update time,
  only at confirm, and only for a brand-new batch). `GetStockReceiptQuery`'s own read DTO now computes
  a display-only "would-be expiry" for exactly this case, joined against the product's own
  `ShelfLifeDays` and materialized before the arithmetic (never composed into the translated EF
  query itself - the same H17/N9 query-translation caution this file already names elsewhere).

## INV-FIX-7b - should-fix findings and low items from the same review

Full proofs are in `PROGRESS.md`'s own INV-FIX-7b entry; this section is the corrections and
decisions.

- **A second addition to Inventory's own non-handler-helper AMS0002 suppression list (R12)**:
  `WarehouseScopeExtensions.ApplySupplierFilter(StockAdjustment, ...)` now joins `StockTransactions`
  (a scoped type) to close the untracked-line gap that overload had - the join is a per-row
  correlated check against an `AdjustmentId` the CALLER's own outer query already narrowed with
  `ApplyWarehouseScope`, the same "caller already scope-checked this" shape as every other entry on
  this list. Inventory's own non-handler-helper list is now 6 classes: `StockEngine`,
  `StockTransactionWriter`, `LowStockJob`, `ExpiryAlertJob`, `ReturnableBatchResolver` (R7),
  `WarehouseScopeExtensions` (this method only - every other method in that file reads no scoped
  type and needs no suppression). Handler-class suppression count is unaffected (still whatever it
  was before this phase).
- **R9's fix was verified against the ACTUAL Angular frontend code, not assumed** -
  `association_web/src/app/core/http/auth.interceptor.ts`'s own `skipAuthHeader` branch and
  `association_web/src/app/core/auth/refresh-coordinator.ts`'s own `catchError` were both read
  directly before writing the fix: a `401` from `/api/auth/refresh` itself is already the frontend's
  own "sign in again" signal, end to end - no frontend change was needed alongside this backend fix.
- **R10 chose "move the lock earlier" over the plan's own alternative ("reload with
  `AsNoTracking` after the lock")** - simpler, one call site moved rather than every later read in
  the method rewritten to re-fetch. Not independently force-raced live (the window is narrower than
  what a client-side concurrent-request race reliably hits); the underlying mechanism (EF Core's
  identity map returning the same tracked instance to every later read once a need is loaded once)
  is a documented EF Core guarantee, not this session's own inference - see PROGRESS.md's own R10
  entry for what WAS proved (every distribution confirm exercised elsewhere in this session's own
  testing ran against the new lock position and succeeded correctly).
- **R11's `AdjustmentReportRow` gained two new fields (`TotalDifference`, `LineCount`)** - a
  breaking change to that contract's own shape for any consumer already reading it positionally
  (none exist yet; the Angular app has no Inventory screens per this repo's own N9/split-plan
  research). Computed per-page from a second, narrow query against just that page's own adjustment
  ids - not folded into the already-paged header query itself.
- **R12's three fixes are independent of each other and were each proved live separately** - the
  supplier-filter fix, the tracked-batch supplier-conflict check, and the reserved-batch-number
  rejection touch three different call sites (a report filter, a confirm-time batch match, an
  add-item validation) with no shared code path between them.
- **The D2 behavior change R14's own review named (renamed/custom roles don't get the automatic
  `Warehouses.OperateAll` grant) is recorded, not fixed** - matching the review's own "record only"
  framing for that specific item. An admin who renames the seeded `InventoryManager` role, or builds
  a custom role/override that independently holds `Stock.ViewAllWarehouses`, must grant
  `Warehouses.OperateAll` by hand; `InventoryRoleSeeder`'s own V2 marker only ever looks up
  `InventoryManager` by name, once, and never again.
- **`EntitlementExceeded`'s own English-under-Arabic-request wording stays unfixed, deliberately** -
  the review's own text names this as the owner's call ("consider resx format strings with `{0}` as
  a future repo-wide change"), not a defect this phase should silently absorb into a broader
  parameterized-error-localization redesign.

## split-sup-ben - Suppliers and Beneficiaries extracted from Inventory

`SUPPLIERS-BENEFICIARIES-SPLIT-PLAN.md` (`D:\Freelance\Association\docs\`, decisions D-SPL-1..11)
extracted two new modules from Inventory across six phases (0-5), branch `split-sup-ben`, one
commit per phase. Pure extraction: error codes, response bodies, permission strings and business
rules stayed byte-identical; only routes and schema location changed. Full phase-by-phase proof is
in `PROGRESS.md`'s own Phase 0-5 entries; this section is what a later session needs without
re-reading all of them.

- **Five modules now, not four**: `Hr` (schema `hr`), `Inventory` (schema `inv`), `Suppliers`
  (schema `sup`: `Suppliers`, `SupplierProducts`), `Beneficiaries` (schema `ben`: `Beneficiaries`,
  `BeneficiaryNeeds`, `SocialStatuses`, `CaseTypes`, sequence `ben_number_seq`). Each of the two new
  modules is four projects, same shape as every other module - `Suppliers.Domain`/`.Contracts`/
  `.Application`/`.Infrastructure`, `Beneficiaries.*` the same.
- **`ModuleDependencyOrder.SchemaOrder`** (`BuildingBlocks.Web`) is
  `[shared, hr, inventory, suppliers, beneficiaries]` - `suppliers`/`beneficiaries` are APPENDED,
  not inserted, because both are extracted FROM `inventory` (their own migrations move tables OUT
  of `inv`), so `inventory` must always migrate first. This list is documentation only - nothing
  reads it programmatically to sequence anything (confirmed by grep, Phase 0) - but it is still the
  one order that will not fail loudly, since a `SET SCHEMA` targeting a not-yet-existing
  schema/table fails outright.
- **Cross-module reads for these two modules are Contracts-to-Contracts interfaces, implemented
  `internal` in the owning module's own `.Infrastructure` and registered `Scoped`** -
  `ISupplierDirectory`/`ISupplierCatalogue` (Suppliers.Contracts), `IProductDirectory`
  (Inventory.Contracts), `IBeneficiaryDirectory`/`IBeneficiaryNeedReader` (Beneficiaries.Contracts).
  A consumer references only the OWNING module's `.Contracts` project - never its
  `.Infrastructure`/`.Application` - the same shape this file's own "Cross-module reads" rule
  already required; this split is simply the first place two modules besides Hr/Inventory exercise
  it in both directions (`Suppliers.Application` → `Inventory.Contracts` and
  `Inventory.Application` → `Suppliers.Contracts`/`Beneficiaries.Contracts`, all Contracts-only).
- **No foreign key crosses `inv`/`sup`/`ben` schema boundaries, by design (D-SPL-6)** - every
  dropped cross-schema FK is replaced by an existence check through the contract interface above
  (`GetAsync(ids)` returning what actually exists), never a database-enforced constraint. Verified
  after every phase with a `pg_constraint`/`pg_namespace`/`pg_class` query (C8) confirming 0 rows
  where the two sides' schemas differ and both are in `(inv, sup, ben)`.
- **A Contracts existence/active check is a snapshot read through a DIFFERENT module's own
  `DbContext` (a separate connection), not a query joined into the caller's own transaction** - the
  same time-of-check gap any check-then-act pattern has, just now crossing a module boundary
  instead of staying inside one `DbContext`. Nothing in this split makes it worse (the original,
  single-module code had an equivalent gap between its own existence check and the eventual write),
  but a future reviewer should not assume a Contracts read is transactionally consistent with the
  writer's own in-flight transaction - it never is. Matches Phase 0's own established finding for
  what these checks actually enforce: existence only, never `IsActive` (a receipt against an
  inactive supplier, or a need against an inactive product, both still succeed - the corresponding
  `IsActive` rejection, where one exists at all, fires at CONFIRM time, not at create).
- **`AuditSaveChangesInterceptor`'s `EntityName` is `entry.Metadata.ClrType.Name` - the simple CLR
  type name, never the namespace-qualified one** - moving `Supplier`/`Beneficiary`/etc. into a new
  namespace and assembly changed neither the class name nor its audit trail's `EntityName`; old and
  new audit rows for the same entity type read identically on that column. `Module` (the entity's
  EF schema) DID change for these entities' own rows going forward - a pre-split `Supplier` audit
  row reads `Module: "inv"`, a post-split one reads `Module: "sup"` - a real, disclosed continuity
  break in that one column, not a bug; nothing queries `AuditLog.Module` expecting it to be stable
  across a schema move.
- **`Module "Inventory"` stays on every moved permission declaration** (`SuppliersPermissions.cs`,
  `BeneficiariesPermissions.cs`) - the permission catalog groups by this field, and Association's
  own seeded role claims/existing tooling reference these strings already; changing the module tag
  would be a breaking rename for zero benefit. The permission STRING itself keeps its `Inventory.`
  prefix for the identical reason (this file's own "intentional divergences" table already
  established this for the original Hr/Identity split).
- **The advisory lock (`AdvisoryLock.AcquireXactAsync`, `BuildingBlocks.Persistence`) and
  `BeneficiaryNeedLock.KeyFor` are genuinely cross-module now** - `Inventory.Application`'s
  `ConfirmDistributionHandler` and `Beneficiaries.Application`'s `UpdateNeed`/`Pause`/`Resume`/
  `Complete`/`Cancel` handlers all take the same `pg_advisory_xact_lock` key, computed identically
  in both modules (the key is a pure function of the need's own Guid bytes - schema-agnostic,
  re-verified by hand after the table moved to `ben`). **The "reader after lock" rule**: whatever
  reads the locked row must run AFTER `AcquireXactAsync` returns, never before - proved for
  `ConfirmDistributionHandler` specifically (C5, Phase 1 and re-proved in Phase 4 against `ben`) by
  holding the lock in a raw session, mutating the row while it's held, and confirming a concurrent
  caller blocks and then reads the POST-mutation value, not a value cached from before the lock was
  taken. Reading through a Contracts interface that is `AsNoTracking` (as `IBeneficiaryNeedReader`
  is) does not weaken this - `AsNoTracking` only means no second call reuses a stale identity-map
  entry, it does not change when the one read after the lock happens.
- **The C3 migration layout, used for both `SPLITSUP`/`InitialSup` and `SPLITBEN`/`InitialBen`**:
  the OLD module's migration (`SPLITSUP`/`SPLITBEN`) contains ONLY `DropForeignKey` calls for
  cross-boundary constraints on tables that stay behind - never a `DropTable`, since the tables
  physically still exist in the old schema at the moment that migration runs. The NEW module's
  migration (`InitialSup`/`InitialBen`) replaces its own scaffolded `CreateTable`/`CreateIndex`
  calls wholesale with `EnsureSchema(...)` + `ALTER TABLE ... SET SCHEMA ...` per table (plus an
  explicit `ALTER SEQUENCE ... SET SCHEMA` for a sequence that isn't column-owned, C7) + one final
  `DROP CONSTRAINT` for the FK that pointed at a table outside the new schema (`Products`) - moving
  data, never copying or dropping it. `Down()` always re-adds that one FK BEFORE moving tables back
  - proved by deliberately downing in the wrong order once (Phase 3) and watching it fail exactly
  where expected.
- **Why the HTTP-level probe (`capture.sh`) alone is not enough, and C2 exists as a separate
  proof**: a byte-identical JSON response only proves the API's OBSERVABLE BEHAVIOR is unchanged -
  it says nothing about whether the hand-edited `SET SCHEMA`-based migration produced a schema
  shape byte-for-byte identical to what an ordinary from-scratch `CreateTable` migration would have
  produced (column order, index names, constraint definitions). C2 closes that gap directly: script
  the ORIGINAL scaffolded migration, apply it to a scratch database seeded from a real schema-only
  dump, apply the REAL hand-edited migration to the actual dev database, `pg_dump -s` both and
  `diff` them. Every difference found this way (Phase 4: a column-order difference from a later
  `ALTER TABLE ADD COLUMN` migration; a sequence present only where it was actually moved) was
  read against the actual migration history and explained, never assumed harmless.
- **Design-time factories don't honor a `ConnectionStrings__DefaultConnection` environment
  override** (INV-FIX-7a/R5's own finding, re-confirmed in Phase 5) - every
  `IDesignTimeDbContextFactory` in this repo hard-codes the real dev connection string by design
  (their own doc comments: design-time only, never used at runtime). A scratch-database migration
  needs either a schema-only `pg_dump -s` + hand-applied SQL (Phase 3/4's own C2 method) or an
  idempotent `dotnet ef migrations script 0 --context <X> -o out.sql` per context, applied via
  `psql` directly - never `dotnet ef database update` pointed at a scratch database through an
  environment override, which silently targets the real dev database instead. The running Api's
  OWN runtime configuration (not the design-time tooling) DOES honor the same environment variable
  normally - Phase 5's fresh-database bring-up (`ams_modular_fresh`) booted a second `dotnet run`
  instance with `ConnectionStrings__DefaultConnection` and `ASPNETCORE_ENVIRONMENT=Development` set
  in the environment and it connected correctly; the two mechanisms (design-time tooling vs. the
  running app) are genuinely different and were not assumed to behave the same way twice.

## Kitchen module (`kit` schema) - new module, no WPF source

`KITCHEN-MODULE-PLAN.md` (`D:\Freelance\Association\docs\`) is the specification - there is no WBF
source for this module, so where the plan is silent the answer is asked of the owner, never
guessed. Branch `kitchen`, from `split-sup-ben` @ `cf94820`. Decisions D-KIT-1..13 are the plan's
own; D-KIT-14..22 and review fixes R1-R15 were set in the planning session that preceded K0 (full
text in that session's plan file; summarized here as each affected session lands). One correction
section per session below, the same convention as H1..H17/N0..N9/INV-FIX-0..5.

**Known debt, carried in from `split-sup-ben`, not fixed here:** the F1-F3 follow-ups
(`SPLIT-IMPLEMENTATION-REVIEW.md`) were never landed on `split-sup-ben` - confirmed directly at K0
(all five design-time factories still hard-code their connection string; Suppliers/Beneficiaries
still use flat `Features/` folders). Owner chose to branch `kitchen` without them rather than block
on them. Kitchen's own code still follows `Features/<Noun>/<Verb>.cs` (this file's own convention),
so the debt does not spread to the new module.

### K0 corrections to the plan, made while building it

- **The outbox has no attempt ceiling and no dead-letter path - a handler exception is retried
  forever.** `OutboxProcessor.ProcessOneAsync` catches a handler exception and only bumps
  `OutboxMessage.Attempts`/`Error` (`RecordFailure`) before the next sweep tries again, with no
  maximum. This is deliberate for Kitchen's own event handlers (plan's own risk table): a handler
  must never throw for a *business* reason (an inactive kitchen, a cancelled request) - it records
  what it can and returns normally. A *transient* failure (a lock timeout, an xmin conflict) should
  still throw, so the retry-forever loop is the thing that actually retries it. Do not add a retry
  limit or dead-letter queue to `BuildingBlocks` to "fix" this - it is out of scope for the module
  session and changes shared infrastructure every other module's events would also start depending
  on.
- **Type resolution and deserialization run outside the outbox's own `try` block** -
  `Type.GetType(message.Type)` and `JsonSerializer.Deserialize` can throw before the per-message
  catch is even reached, which aborts the whole sweep and leaves every later pending message
  unreached on every future sweep too (head-of-line blocking, `OutboxProcessor.cs`). The type is
  stored as its **AssemblyQualifiedName**. Once `MaterialsIssuedToKitchen`/
  `MaterialsReturnedFromKitchen` (K5/K6b) have shipped, **never rename them, move them to a
  different namespace or assembly, or remove a property** - only adding a nullable property is
  safe. This is the same class of "quiet failure" this file's own `## No tests` section already
  warns about for the analyzer suppressions, just for a runtime path instead of a build-time one.
- **A module's own integration-event handler must live in its `*.Infrastructure` project, never
  `*.Application`.** `AddModuleIntegrationEvents<TContext>` is always called with
  `typeof(XModule).Assembly`, which resolves to Infrastructure in every existing module
  (`HrModule.cs`, `InventoryModule.cs`, `SuppliersModule.cs`, `BeneficiariesModule.cs`) - a handler
  placed in Application would never be found by the Scrutor scan, and its event would be marked
  processed having reached no handler at all, with nothing in the logs to say why.
- **`BatchAllocator` (and its three records) promoted from `internal Inventory.Domain.Batches` to
  `public BuildingBlocks.Allocation`, unchanged in every line of logic** - only the accessibility
  modifier and the namespace changed, matching the precedent this file's own SharedKernel section
  already set for `EgyptianNationalId`. Verified, not assumed: N4's own six directly-testable
  allocator-table cases (case 7, explicit override, is N/A to the allocator itself) gave
  byte-identical JSON before and after the move, via a temporary diagnostic route removed before
  commit; a real distribution confirm against the dev database drew the identical batch/quantity
  split before and after (same two batches, same 30/10 quantities, same ledger rows). The permission
  catalog was unaffected (104 before and after - this move touches no permission).
- **`BatchAllocator`'s own `asOf` parameter is the real current date (`OrganizationCalendar`/
  `TimeProvider`), never the caller's own document date** - `AddDistributionItem`/
  `ConfirmDistribution` both pass today's date, not `DistributionDate`, when filtering out expired
  batches. Seed/proof data for FEFO needs an expiry genuinely in the future relative to whenever
  the session actually runs, not relative to the document's own business date - a receipt dated in
  the past with batches expiring shortly after that past date will read as **already expired** and
  give `InsufficientStock`, which is exactly what happened on this session's first attempt at K0's
  own baseline data (fixed by re-seeding with expiry dates months ahead). The same caution applies
  to Kitchen's own `MealBatchAllocator` (meal use-by, a `DateTime` compared against real "now") and
  to raw-material FEFO inside Kitchen's own Produce step (K7).
- **Meals cannot reuse `BuildingBlocks.Allocation.BatchAllocator` directly** - its candidate shape
  is `DateOnly` expiry compared against a `DateOnly asOfDate`, while a meal batch's `UseByUtc` is a
  `DateTime` compared against the current instant. Kitchen gets its own small, pure
  `MealBatchAllocator` in `Kitchen.Domain` (filter `UseByUtc > now`, then order by `UseByUtc`,
  `ProducedAtUtc`, `Id`) rather than forcing one allocator to serve two different time
  representations.
- **`ProductRef` (`Inventory.Contracts/IProductDirectory.cs`) gained `UnitOfMeasureId`,
  `UnitNameAr` and `AllowsFractions`** - Kitchen's recipe ingredients and request/write-off
  quantities need the same unit-fraction check `AddDistributionItemHandler` already makes inline
  against a direct `Inventory.Domain.Lookups.UnitOfMeasure` read, a read Kitchen cannot make itself
  (only `Inventory.Contracts` types are public across a module boundary). `ProductDirectory`'s
  implementation now joins `UnitsOfMeasure`; Suppliers' and Beneficiaries' own existing
  existence-check consumers needed no change and still compile.

### K1 corrections to the plan, made while building it

- **`Kitchen` (the plan's own type name) is `KitchenSite` in code.** The module's root namespace is
  already `Kitchen.*`; a type literally named `Kitchen` inside namespace `Kitchen.Domain.Kitchens`
  collides with the namespace segment at every unqualified use site. The table stays `Kitchens` -
  only the CLR type changed.
- **This session built every Kitchen domain entity's full final shape in one pass (Create factory
  plus every state-transition method), diverging from H1..H17/N0..N9's own "properties-only first,
  workflow methods land per-feature later" convention.** Deliberate, not an oversight: this whole
  K0-K10 plan is being executed in one continuous sitting, so gating file content by session
  boundary would only add re-reads/re-edits with no reviewer ever seeing an intermediate state.
  Each session's own commit still stages only the files that session's own plan scope names.
- **R1 (owner review): `RoleClaimSeeder.SeedRoleAsync` throws when its target role doesn't exist -
  a step that GRANTS to an ALREADY-EXISTING role needs its own guard, a step that CREATES a role
  does not.** `InventoryRoleSeeder`'s new V3 step (granting Kitchen-adjacent permissions to the
  existing Storekeeper/InventoryManager roles) is guarded exactly like V2's own
  `GrantOperateAllToExistingInventoryManagerAsync` - `FindByNameAsync` per role, skip silently if
  renamed or deleted, never call `SeedRoleAsync` blindly. `KitchenRoleSeeder`'s own V1 step needs
  no such guard, since it only ever CREATES KitchenManager/Cook (impossible to already-exist-under-
  a-different-name on a database where Kitchen never existed before). Verified live: renamed
  Storekeeper mid-database, stripped its own new claims, deleted the V3 marker, rebooted - no
  crash, the renamed role's claim count stayed at its pre-K1 value (the grant was correctly
  skipped), InventoryManager was unaffected. Full command/response record in PROGRESS.md's K1
  entry.
- **R2 (owner review): `MealTransaction`/`MealWaste` are the only Kitchen ledgers with a nullable
  `EmployeeId`.** D-KIT-16's automatic expiry write-off job (K8) is system-authored with no acting
  employee; every other Kitchen ledger (`KitchenStockTransaction`) keeps its `EmployeeId` non-null,
  matching Inventory's own `StockTransaction` shape. A database CHECK
  (`EmployeeId IS NOT NULL OR TransactionType = 3`) backs the C# guard in `MealTransaction.Record`.
- **R3 (owner review): `ProductionOrder.ProductionDate` is nullable, set only inside `Produce`
  (K7), never accepted from the create command.** The server stamps
  `OrganizationCalendar.Today` at the moment production actually runs - a client-supplied
  create-time date could let a backdated order consume lots that read as already-expired "today"
  while still stamping a fresh use-by on the resulting meal batch. This is the same class of
  gotcha K0's own baseline-data attempt hit for real (a past receipt date with near-future
  expiries reading as already-expired against the FEFO allocator's own `asOf` check).
- **R4 (owner review): `ProductionOrder.PlanLineId` carries a partial unique index
  (`WHERE PlanLineId IS NOT NULL AND Status <> Cancelled`) so K9's "generate orders" can regenerate
  exactly the line whose own order was cancelled, rather than treating "a live order already
  exists for this line" and "a cancelled one used to" as the same fact.** Verified live at the
  constraint layer, ahead of K9's own handler: two live orders against the same `PlanLineId`
  conflict; the identical second insert succeeds once the first is `Cancelled`.
- **R12 (owner review): `MealDistribution.Mode` is an EF alternate key, not merely "no setter in
  the domain".** `MealDistributionLine` carries a composite FK to `MealDistributions(Id, Mode)`,
  which is what actually enforces "every line's Mode matches its header's" at the database layer -
  verified live: a line whose own `Mode` disagreed with its header's stored `Mode` was rejected by
  the FK itself, not merely by a CHECK. EF Core does not allow updating a property that
  participates in an alternate key at all, which is a stronger guarantee than "the domain happens
  not to expose a setter."
- **Fresh-database bring-up used the INV-FIX-7a/R5 workaround throughout, not
  `dotnet ef database update` against a scratch database** - F2 (the design-time-factory
  environment-variable fix) was skipped for this branch by owner decision at K0's own pre-flight.
  `dotnet ef migrations script --idempotent` per context, six scripts in `SchemaOrder`'s own order,
  applied via `psql -v ON_ERROR_STOP=1`. All six applied clean on the first attempt.
- **Counts, confirmed live on both a fresh database and the real dev database, not just reasoned
  from the permission source files:** catalog 153; Admin 153, Storekeeper 37, InventoryManager 74,
  KitchenManager 39, Cook 23, HR 27 (unchanged); `\dt kit.*` = 25; `inv` gained exactly 4 tables.
  A second restart against the real dev database left every count unchanged, confirming the
  `Seed.*` markers hold on an already-partially-seeded database, not only a fresh one.

### K2 corrections to the plan, made while building it

- **A real, unplanned AMS0002 finding: `KitchenScopeExtensions.ApplyKitchenScope(IQueryable<MealTransaction>, ...)`
  fires on itself.** `MealTransaction` carries no `KitchenId` of its own - it hangs off
  `MealBatch` (K1's own schema) - so this one overload takes a `KitchenDbContext` and joins through
  `MealBatches` to reach it, and that join itself reads a watched `DbSet<MealBatch>`. The
  analyzer's `CallsScopeGate` check looks for an INVOCATION of a named gate method; this overload's
  own body narrows by `kitchenContext.StaffedKitchenIds` directly - the same decision
  `HasAllKitchens` makes inline in every sibling overload - rather than calling another gate by
  name. Suppressed with the exact reasoning INV-FIX-7/R12 already established for the identical
  shape in `WarehouseScopeExtensions.ApplySupplierFilter(StockAdjustment, ...)`: the method IS a
  scope gate, not a caller of one. **Kitchen's own non-handler-helper suppression list: 1 class**
  (`KitchenScopeExtensions`, this one method only).
- **Kitchen's own handler-class suppression count: 2** (`AssignKitchenStaffHandler`,
  `RemoveKitchenStaffHandler`) - both org-wide by design, mirroring
  `AssignWarehouseKeeperHandler`/`RemoveWarehouseKeeperHandler`'s own identical reasoning: the
  target employee is being GIVEN kitchen scope, not the acting caller's own scope being narrowed,
  and a kitchen's very first staff member cannot be assigned by an existing staff member of it.
- **Both AMS0001 and AMS0002 positive controls run in K2 itself**, not deferred - `GetKitchenStock.cs`'s
  own `ApplyKitchenScope` call and `KitchenEndpoints.cs`'s own `.RequirePermission(...)` were each
  removed in turn, the build failed naming the exact diagnostic at the exact line, and each was
  restored to a clean build - the same standard every prior module-scope session (N2, split-sup-ben)
  already held itself to.

### K3 corrections to the plan, made while building it

- **`Kitchen.Infrastructure.DocumentNumbering` is a third copy of the same `nextval`-over-the-
  ambient-connection pattern** (Inventory's own, Beneficiaries' own) - deliberately not promoted to
  a shared helper, matching this codebase's own established tolerance for a few identical small
  copies over a premature cross-module abstraction (the same reasoning `IProductDirectory`/
  `IBeneficiaryDirectory` exist as interfaces for real cross-module DATA reads, not for a
  same-shape-different-schema utility like this one).
- **The K2 catch-up: `Kitchen.NotFound`/`StaffAlreadyAssigned`/`StaffNotAssigned` had no resx
  entries until this session** - K2 introduced them but K3 is where the module's first resx sweep
  happened; recorded here rather than silently treated as if K2 had already done it.

### K4 corrections to the plan, made while building it

- **`KitchenRequestReader`'s two AMS0002 suppressions are per-method, not class-wide, and this was
  a deliberate choice, not the default shape.** A first draft wrote one pragma wrapping the whole
  class; self-corrected before commit, because this file's own post-FIX-9 review already named a
  class-wide pragma as "the exact 'quiet zone' shape FIX-5 exists to close" (a future third method
  on the class would be silently exempted too) when it found `AccessRails`' original pragma written
  that way. `KitchenRequestReader` goes straight to two separate `#pragma warning disable/restore
  AMS0002` blocks, one per method, matching every suppression added since FIX-5. Kitchen's
  non-handler-helper list is now 2 classes: `KitchenScopeExtensions` (K2, the `MealTransaction`
  overload only) and `KitchenRequestReader` (K4, both methods).
- **A KitchenManager has no automatic org-wide kitchen visibility, confirmed live rather than
  assumed from D-KIT-22's own text.** D-KIT-22 deliberately excludes `Kitchens.ViewAll`/
  `Kitchens.OperateAll` from the role (39 claims, not 41) - the direct consequence, proved in this
  session, is that `KitchenScopeGuard.EnsureKitchenWritableAsync` returns `Kitchen.NotFound` for a
  KitchenManager who is not individually staffed on the target kitchen, exactly as it would for a
  Cook. Unlike a Storekeeper (who can hold `Inventory.Stock.ViewAllWarehouses` and see every
  warehouse without a keeper assignment), there is no equivalent all-kitchens grant on this role by
  design - a KitchenManager must be staffed on a kitchen like anyone else to act inside it. Not a
  bug found and left alone; a design property this session verified rather than took on faith.
- **`RemoveMaterialRequestLine` hard-deletes the line row - a genuine BR-007 exception, the same
  class as N6's Draft receipt line and SEC-2/H5's override reset.** A Draft request line has moved
  no stock and records no business fact yet; nothing is lost by removing it outright rather than
  soft-deleting a row a caller would never want to see again.
- **`CloseMaterialRequest` reuses `Kitchen.MaterialRequests.Cancel` rather than declaring a new
  permission** - D-KIT-20's own text ("gated on `MaterialRequests.Cancel`") is followed literally;
  there is no separate `MaterialRequests.Close` constant anywhere in the K1 catalog, confirmed
  before writing the handler rather than assumed from the plan's own phrasing.

### K5 corrections to the plan, made while building it

- **`MaterialsIssuedToKitchen`/`MaterialsIssuedToKitchenLine` live in `Kitchen.Contracts.Events`,
  not `Inventory.Contracts.Events`.** The plan's own text does not say which module's Contracts
  project should host the first real cross-module event; `Inventory.Application` already carries a
  `ProjectReference` to `Kitchen.Contracts` (K4, for `IKitchenDirectory`/`IKitchenRequestReader`),
  so publishing through it is zero new coupling, and the CONSUMING module owning the shape of what
  flows into its own domain is the more coherent choice - the same relationship
  `IKitchenRequestReader` already has in the other direction. `OutboxProcessor`'s own
  `Type.GetType(...)` resolution (K0's own research finding) works identically regardless of which
  assembly a type lives in, since `Api` references every module - this was a pure ownership
  decision, not a technical constraint.
- **A new, 8th `WarehouseScopeExtensions.ApplyWarehouseScope` overload, for `KitchenIssue`.** K1/K2
  had already added the type to `ScopeAnalyzer.cs`'s own warehouse-scoped set (K1's own corrections
  section), but no overload existed until this session's `GetKitchenIssuesHandler` became its first
  real consumer - the by-id write handlers (Create/AddItem/RemoveItem/Cancel/Confirm) all use
  `WarehouseScopeGuard.EnsureWarehouseWritableAsync`/`EnsureWarehouseInScopeAsync` instead, matching
  every other document type's own by-id vs. list split.
- **K0 disagreement 8's "kitchen is inactive" branch is a real, separate condition from "request is
  terminal", not a restatement of it** - `MaterialsIssuedToKitchenHandler` checks
  `kit."Kitchens".IsActive` independently of the request's own status, because a kitchen can be
  deactivated (K2's own `Kitchens.ChangeStatus`) without any of its open requests changing state at
  all. Both conditions block only the request's own STATUS recompute; `IssuedQty` still grows and
  the delivery is still created either way, exactly as the plan's own text specifies.
- **The R9 proof needed a genuine single-level background job, not a `&`-suffixed command inside an
  already-backgrounded shell call - the first attempt at this proof silently did nothing** (the
  outer shell returned before the 35-second `pg_sleep` even started blocking, the local `psql`
  client's connection dropped when its parent process exited, and Postgres rolled back the still-open
  transaction immediately, releasing the lock before the handler ever tried to write). Fixed by
  passing the raw `docker exec ... psql ...` command directly as one backgrounded tool call, with no
  extra `&`. Worth a general note for any future session forcing a similar lock-based race: verify
  the lock is still actually held (query `pg_locks`, or just check that the dependent operation is
  genuinely still blocked) before trusting that a "background job" is doing what it looks like it's
  doing.
- **No `Outbox:LockTimeoutSeconds`/Npgsql `CommandTimeout` is configured anywhere in this codebase
  (confirmed by grep before relying on it)** - the R9 proof depends on Npgsql's own unconfigured
  30-second default, which is what actually fired the transient exception. A future session that
  needs a faster or more deterministic transient-failure proof should consider setting Postgres's
  own `lock_timeout` for the test connection specifically, rather than depending on this default
  staying 30 seconds.

### K6 corrections to the plan, made while building it

- **A `TransitLoss` ledger row writes no stock movement at all - the same shape as
  INV-FIX-3/H3's own Inventory-side transit-loss adjustment, ported deliberately, not
  independently invented.** The plan's own text ("a shortfall needs a reason and writes a
  `TransitLoss` ledger row") does not say whether the row itself should carry a real stock effect;
  since `KitchenStock` is only ever incremented by the actual `ReceivedQty` (never by `IssuedQty`),
  a shortfall has already been excluded from stock by construction - a second decrement for the
  missing quantity would double-count a loss that was never added in the first place. The
  `TransitLoss` row exists purely so the loss is attributable through the ledger, matching
  Inventory's own established reasoning for the identical shape.
- **`MaterialWriteOffLine` add-time checks that the named `KitchenStock` row EXISTS, but not that
  it holds enough quantity** - sufficiency is deliberately Confirm's own job (a fresh, all-lines-
  before-any-decrement pre-check), since state can drift between adding a line and confirming the
  same way it can for every other Draft-then-Confirm document in this codebase.
- **Kitchen's non-handler-helper AMS0002 list reaches 5 classes with this session**
  (`KitchenScopeExtensions`, `KitchenRequestReader`, `MaterialsIssuedToKitchenHandler`,
  `KitchenStockEngine`, `KitchenLedgerWriter`) - exactly the plan's own predicted list from K0/K5's
  corrections, with no surprises. Handler-class count is unaffected - none of this session's new
  `Kitchen.Application` handlers needed a pragma; each calls `KitchenScopeGuard` correctly.
- **`GetKitchenStockHandler`'s own `IsExpired` computation materializes the raw stock rows first,
  then projects to the final DTO in memory** - the same H17/N9/INV-FIX query-translation caution
  this file already names elsewhere, applied preemptively here rather than found as a bug: the
  `ExpiryDate is { } expiry && expiry < asOf` pattern-match expression is exactly the shape that has
  failed to translate before when composed directly into an EF LINQ `Select`.

### K6b corrections to the plan, made while building it

- **`Inventory.Infrastructure.csproj` needed a NEW `ProjectReference` to `Kitchen.Contracts` -
  `Inventory.Application.csproj`'s own K4 reference does not cover it.** K0 disagreement 1
  ("integration-event handlers must live in `*.Infrastructure`, since `AddModuleIntegrationEvents`
  scans that assembly") puts `MaterialsReturnedFromKitchenHandler` in `Inventory.Infrastructure`,
  a project that had never needed to know about `Kitchen.Contracts` before this session - K5's own
  reference addition only ever touched the Application project, since K5's own event was published
  FROM Application (`ConfirmKitchenIssueHandler`), never consumed there.
- **`MaterialsReturnedFromKitchen`/`MaterialsReturnedFromKitchenLine` also live in
  `Kitchen.Contracts.Events`, matching K5's own placement rationale even though the flow direction
  is reversed** - Inventory is the CONSUMER this time, but `Inventory.Application` (and now
  `Inventory.Infrastructure`) already references `Kitchen.Contracts`, so putting the type there
  still adds zero new coupling versus the alternative (a new reference from `Kitchen.Infrastructure`
  to `Inventory.Contracts`, which does not otherwise exist and would be a real new coupling in the
  opposite direction).
- **This is the first Inventory-side class to receive a pragma explicitly recorded on THIS list** -
  `MaterialsReturnedFromKitchenHandler`, for the identical "system-authored reaction to an
  already-gated event" reasoning as Kitchen's own `MaterialsIssuedToKitchenHandler` (K5). Inventory
  already had `StockEngine`/`StockTransactionWriter` pragma'd since INV-FIX-0 (see that section
  above), but this codebase never named a standing "Inventory non-handler-helper list" the way
  Hr's and Kitchen's own equivalent lists are named here - recorded explicitly now, as the pattern
  those two prior pragmas already followed.

### K7 corrections to the plan, made while building it

- **Production's own allocation needs a real `SELECT ... FOR UPDATE` lock, not just the
  conditional-decrement-only shape every other document type in this module uses** - K6/K6b's
  `KitchenStockEngine.TryDecrementAsync` is a single atomic conditional `UPDATE`, safe with no
  separate lock because the decrement decision (how much to take) is already fixed by the caller
  before it runs. Production's own decision (WHICH batches FEFO draws from, and how much from
  each) is only made by reading current stock first - a genuine check-then-act, so a plain
  conditional `UPDATE` at the end does not by itself close the race window between that read and
  the eventual write the way it does for a single-step decrement elsewhere in this module. Proved
  live: two orders each needing 50 of a 94-unit lot, Produced with genuinely concurrent
  (backgrounded) HTTP requests, left exactly one winner and stock at exactly `44` - never negative,
  never double-consumed.
- **`MealBatch.UnitCost` is `null` specifically when `ValuedQty` is zero, never because
  `ProducedQty` happened to be zero** - `MealBatch.Create` already rejects a non-positive
  `ProducedQty` (K1's own domain invariant), so the only way `UnitCost` can legitimately be unset
  is "nothing consumed had a `UnitValue` to cost against," matching D-KIT-15's own "null if nothing
  is valued" text literally rather than guessing at a division-by-zero interpretation that cannot
  actually occur.
- **`MealLedgerWriter` is a near-exact copy of `KitchenLedgerWriter`, not a generalized shared
  helper** - deliberately, matching this module's own established tolerance for a few identical
  small copies over a premature abstraction (the same reasoning `Kitchen.Infrastructure.DocumentNumbering`'s
  own K3 doc comment already gave for not sharing a helper with Inventory's copy). `MealTransaction`
  and `KitchenStockTransaction` are shaped alike but are genuinely different aggregates with
  different nullable-`EmployeeId` rules (K0 disagreement 13/R2) - collapsing them into one generic
  writer would need a type parameter carrying that difference through anyway.

### K8 corrections to the plan, made while building it

- **`MealBatchAllocator` was designed in K0 but not actually built until this session** - K0's own
  corrections section only recorded the DECISION (meals need their own allocator, `DateTime` use-by
  instead of `DateOnly` expiry); no file existed for it before K8. Built in `Kitchen.Domain/Meals/`,
  mirroring `BuildingBlocks.Allocation.BatchAllocator`'s exact guarantees (deterministic, total,
  never partially applied) with the substituted eligibility test and tie-break K0 already specified.
- **`ConfirmMealDistributionHandler` needs a real `SELECT ... FOR UPDATE` lock, the identical
  reasoning as K7's own Produce** - MealBatchAllocator's own allocation decision reads current
  `RemainingQty` before any write happens (a genuine check-then-act), unlike K6/K6b's plain
  conditional-decrement-only shape. Proved live with the identical style of concurrent-request race
  K7 already used.
- **Two seeded `MealBatch` rows created inside the same raw SQL `INSERT` statement land on the
  IDENTICAL `UseByUtc`/`ProducedAtUtc` timestamp** - Postgres evaluates `now()` once per statement,
  not once per row, so `MealBatchAllocator`'s own FEFO tie-break fell all the way to `MealBatchId`
  ordering for those two rows rather than `UseByUtc`. Not a bug in the allocator (a real Produce
  call, K7, always assigns each batch its own actual wall-clock timestamp one call at a time, so
  this exact tie never occurs from real production) - recorded here so a future session seeding
  multiple `MealBatch` test rows via one SQL statement doesn't mistake the resulting tie-break
  order for a bug and go looking for one.
- **`Kitchen:MealExpiryJobIntervalMinutes=0` (an environment-variable override at boot) is the
  right way to prove `MealExpiryWriteOffJob` live, not a temporary diagnostic route** - unlike
  K2/K4's own temporary-route precedent (a route calling internal logic directly, removed before
  commit), this job already exposes a public `CheckAsync` entry point (matching `LowStockJob`'s own
  established shape) and runs on a real, if slow by default, background schedule - lowering the
  configured interval to zero and simply waiting out one real kernel tick (~1 minute) proves the
  ACTUAL production code path end to end, including the real `BackgroundService`/DI wiring, rather
  than a hand-invoked shortcut that could silently drift from what actually runs in production.
- **The K8 exit criterion "an expired batch can't be distributed" ended up partially proved by
  circumstance, not by design, and this is recorded rather than silently smoothed over**: by the
  time the live proof reached that specific check, the background job (already running with its
  interval set to zero) had beaten the test to it and zeroed the expired batch's own `RemainingQty`
  first, so the distribution's own `InsufficientStock` result is consistent with EITHER the
  allocator's `UseByUtc` filter OR a batch that already reads as empty. The allocator's own filter
  was separately confirmed correct by reading `MealBatchAllocator.Allocate`'s source directly, not
  re-derived from this one HTTP call alone - a future session wanting a clean, job-independent proof
  of the `UseByUtc` filter specifically should disable `BackgroundLoops` for that one boot
  (`ASPNETCORE_ENVIRONMENT`/the same config key `LowStockJob`'s own gate reads) rather than relying
  on timing.

### K9 corrections to the plan, made while building it

- **`Kitchen.Plans` is a genuine third permission shape, not another instance of the N8 asymmetry
  every other document type in this module follows** - Issues/Returns/WriteOffs have no `.Update`
  permission at all and gate their own line management on `.Create` instead; Plans has a real,
  separate `.Update`, so this session gates `AddProductionPlanLineHandler`/
  `RemoveProductionPlanLineHandler`/`UpdateProductionPlanHeaderHandler` on `.Update` specifically,
  not `.Create`. `CloseProductionPlanHandler` reuses `.Approve` instead (the entity's own K1 doc
  comment names this explicitly), matching `MaterialWriteOff`'s own "Close reuses a sibling
  permission" shape from K6, just a different sibling.
- **`GetProductionPlanRequirementsHandler` is injected directly into
  `GenerateShortageRequestHandler`, not re-implemented** - the same computation (D-KIT-14's ceil
  rule summed across every plan line sharing an ingredient, minus stock already expired as of the
  plan's own `PlanDate`) backs both the read-only requirements view AND the actual shortage
  request's own line quantities, so there is exactly one implementation a future session could get
  wrong, not two that could silently drift apart.
- **`GenerateProductionOrdersHandler` needed no purpose-built "already generated" tracking of its
  own** - K1's own partial unique index on `ProductionOrders(PlanLineId) WHERE PlanLineId IS NOT
  NULL AND Status <> Cancelled` (R4, named in the plan from the start) already IS that tracking; the
  handler only needs to query which lines currently have a live order and generate for the rest.
  Cancelling a generated order was proved live to be sufficient, on its own, to make that line
  eligible for regeneration on the very next call - no extra state to reset anywhere.

### K10 corrections to the plan, made while building it (final session)

- **A fifth and sixth live re-discovery of the H17/N9/INV-FIX-4 EF Core query-translation class of
  bug, in the same session that fixed the first two** - `GetConsumptionReportHandler` and
  `GetMaterialWasteReportHandler` both returned a real `500` (`InvalidOperationException: The LINQ
  expression '...' could not be translated`, the exact stack trace captured from the API log) on
  first call, from the identical `GroupBy`/`Join` → `.Select(x => new CustomRecord(...))` →
  `.OrderBy(...)` shape this repository's own CLAUDE.md already names as a recurring trap.
  `GetRequestFulfilmentReportHandler` and `GetMaterialReturnReportHandler` share the exact same
  shape and were fixed proactively, by pattern recognition, before being called live at all - not
  because the bug was assumed absent, but because re-deriving an already-identified defect a third
  and fourth time would prove nothing new. Fix, uniform across all four: materialize the raw
  projected/grouped rows via `ToListAsync()` first, then `OrderBy`/`Skip`/`Take` in plain
  LINQ-to-Objects afterward. **Check this deliberately in any future report/list handler that
  orders after a `Select`/`GroupBy` into a bespoke record** - a clean `dotnet build` proves nothing
  about whether the query actually executes, the same lesson H17/N9/INV-FIX-4 already state and
  this session re-learned live rather than assumed avoided.
- **`Kitchen.Domain.Errors.ReportErrors.ExportNotPermitted` deliberately reuses the identical code
  string `"Report.ExportNotPermitted"` Inventory's own `INV-FIX-5/H6` already declared, rather than
  a second, module-prefixed code.** A resx lookup is by code string alone, not module-scoped
  (`ErrorMessages.resx`'s own `ResourceManager` has no concept of a module), so the two modules
  share one resx entry for the identical user-facing meaning ("you don't hold permission to export
  this report") rather than each declaring its own. Discovered by a real `MSB3568: Duplicate
  resource name "Report.ExportNotPermitted" is not allowed` build failure on a first attempt to add
  a second entry - the duplicate was removed, not renamed, since duplicating a resx key with
  identical text would have been pure churn.
- **The resx audit run at the end of this session covered every fixed-text code from K0 through
  K10** (`Kitchen.Domain/Errors/*.cs`, cross-referenced against both resx files): 61 Kitchen codes,
  2 correctly exempted as parameterized (matching the LEAVE-2 convention - no resx entry for an
  `Error` factory with real values in it), plus 23 Kitchen-related codes already declared on
  Inventory's own side (`Inventory.KitchenIssues.*`/`Inventory.KitchenReturns.*`), 1 correctly
  exempted. Zero gaps found - the incremental per-session resx-add discipline established at K0
  held for the whole module, unlike the ~56-code pre-existing HR gap INV-FIX-5's own audit found
  and deliberately left unfixed.
- **The final fresh-database bring-up (`ams_modular_fresh`) re-ran K1's own established workaround
  end to end, not a new mechanism** - `dotnet ef migrations script --idempotent` per context, six
  scripts in `SchemaOrder` (`shared, hr, inventory, suppliers, beneficiaries, kitchen`), applied via
  `psql -v ON_ERROR_STOP=1`, all six clean. Re-verified everything K1's own bring-up first proved,
  now against the fully-completed module (K1 through K10, no schema change since K1 - K2 through
  K10 added no migrations): `\dt kit.*` = 25 tables, 9 Kitchen sequences, zero cross-schema FKs in
  either direction, catalog = **153**, role claims **Admin 153, Storekeeper 37, InventoryManager
  74, KitchenManager 39, Cook 23, HR 27** (Manager 7, Employee 3 unchanged) - all matching K1's own
  projected counts exactly, now proven a second time from a truly empty database after the whole
  plan's worth of application code (not just K1's own migrations) had landed. Export gating
  re-confirmed live on the fresh instance specifically (not carried over from the dev-database
  proof earlier in this session): a fresh Cook, freshly assigned to a fresh kitchen, got `200` on
  `GET /api/kitchen-reports/stock?export=false` and `403 Report.ExportNotPermitted` (localized
  Arabic, no `Accept-Language` header) on the identical call with `export=true`; the seeded Admin
  got `200` on the same call with `export=true`. Fresh instance stopped and `ams_modular_fresh`
  dropped after verification, matching every prior phase's own scratch-database convention.
- **Known gaps, consolidated for the whole module** (each already recorded where it was decided;
  gathered here per this session's own plan text):
  - **D-KIT-12: no meal entitlement mechanism** - a beneficiary can receive any number of meal
    distributions with no per-period cap, unlike Inventory's own Need/entitlement system for raw
    materials. Deliberately out of scope for this plan; would need its own design session.
  - **No retry limit or dead-letter queue on the outbox** - a handler exception (for a genuinely
    transient failure, by the business-vs-transient rule this file's own K5 section already states)
    is retried forever by `OutboxProcessor`, with no ceiling and no DLQ. Shared infrastructure, not
    changed for Kitchen specifically - see K5's own section for the full reasoning against changing
    `BuildingBlocks` for one module's convenience.
  - **No automatic write-off of expired raw materials** - `MealExpiryWriteOffJob` (K8, D-KIT-16)
    only ever writes off expired MEAL batches. An expired raw-material lot sitting in
    `KitchenStock` is surfaced by the dashboard's own `expiredRawMaterialLots` count and by the
    kitchen-stock report's `isExpired` flag, but nothing removes it automatically - a manual
    `MaterialWriteOff` (K6) is the only path, matching the plan's own scope (D-KIT-16 names meals
    specifically, not raw materials).
  - **The F1-F3 debt inherited from `split-sup-ben`** - all five design-time `IDesignTimeDbContextFactory`
    implementations still hard-code their connection string (confirmed unchanged at K0), and
    Suppliers/Beneficiaries still use a flat `Features/` layout rather than `Features/<Noun>/<Verb>/`
    (R11's own convention, which Kitchen's own code follows throughout). The owner chose to branch
    `kitchen` without landing these follow-ups; they remain open for whichever future session picks
    them up.
  - **KFIX-1/F10: reports that group or join load all matching rows and page in memory** (the K10
    EF-translation fix, materialize-then-order) - correct, but O(n) per page. Acceptable at the
    association's scale; recorded as known debt, not fixed.
  - **KFIX-1/F11: a confirmed meal distribution cannot be reversed** - `CancelMealDistribution` is
    Draft-only, matching every other confirmable document's own "nothing to reverse once confirmed"
    shape in this module. No plan decision exists either way; recorded as a real, disclosed gap.
  - **KFIX-1b: the dev database's own ledger no longer reconciles with stock for KPROOF rows.**
    KFIX-1's own F1/C4 proof wrote `MealBatch`/stock rows directly by SQL for repeatable test data;
    those rows have no matching `KitchenStockTransaction`/`MealTransaction` ledger entries, so a
    report or reconciliation query against the dev database will not tie out for them. Never
    promote the dev database - build UAT and production from migrations only.

**The Kitchen module plan is complete as of this session: K0-K10 (12 sessions counting K6b), every
exit criterion verified live and quoted in `PROGRESS.md`.**

## KFIX-1 corrections to the plan, made while building it

A dedicated implementation review of K0-K10 (`KITCHEN-IMPLEMENTATION-REVIEW.md`, kept in
`docs/`) found 13 real defects - the most serious a real allocation bug in
`ConfirmMealDistribution` producing false `409 InsufficientStock` whenever several lines of a
distribution share a meal (the normal case for Beneficiaries mode, not an edge case), and a
missing read endpoint that blocked manual meal waste outright. All 13 are fixed in this one
corrections session (`KITCHEN-FIX-PLAN.md`, same folder), against the same catalog (153) and the
same role counts - no new permissions.

- **F1/F13 - `ConfirmMealDistribution.cs`'s allocation snapshot never decremented between
  lines.** `batchRows` (the one-time query) was re-filtered per line with no in-memory update, so
  two lines sharing a meal could both be allocated against the same units - the real conditional
  decrement then caught the resulting over-commitment as a false `InsufficientStock`, even when
  total stock across the meal's batches was enough. Fixed with a mutable `remaining` dictionary
  (floored, F5's own defence), decremented after each line allocates and before the next line
  runs; `MealBatchAllocator` itself stays untouched and pure. The class-level and inline
  "concurrency backstop" comments were also wrong about WHEN the `FOR UPDATE` lock releases
  (`DomainEventDispatchDecorator` holds it for the whole transaction, never mid-handler) -
  corrected, and reworded to stop short of implying over-commitment could go "uncaught": the
  conditional decrement always catches it and fails the whole command closed; it is a backstop
  for a genuine remaining edge case, not a description of a real hole.
- **F2 - `MealBatch` had no read endpoint at all before this session**, which meant manual meal
  waste (`POST /api/meal-waste`, needs a `MealBatchId` nothing returned) was unusable, and the
  kitchen had no way to see "meals on hand". `GET /api/meal-batches`/`GET /api/meal-batches/{id}`
  added, gated on the existing `Kitchen.Stock.View` (no new permission), scoped through the
  `ApplyKitchenScope`/`EnsureKitchenInScopeAsync` overloads that already existed for `MealBatch` -
  zero new AMS0002 pragmas. `ProductionOrderDetail` gained an additive `MealBatchId` (null until
  Produced; `MealBatches.ProductionOrderId` is unique, K1).
- **F3 - five report date filters used naive UTC midnight instead of Cairo local midnight**,
  reintroducing the INV-FIX-4/B7 bug class: `GetConsumptionReportHandler`, `RequestReports.cs`,
  `ReturnReports.cs`, and both handlers in `WasteReports.cs`. All five now route through
  `OrganizationCalendar.LocalDayStartUtc`. **Every Kitchen report date-range filter on a UTC
  column goes through `OrganizationCalendar.LocalDayStartUtc` - no exceptions.**
- **F8 - material write-off/return reports filtered on the header's `CreatedAtUtc` (when the
  Draft was authored) instead of the confirmation instant.** Corrected to a per-document `EXISTS`
  against `KitchenStockTransactions` (`SourceDocumentType`/`SourceDocumentId` matching, `TransactionDate`
  bounded) - **deliberately an `EXISTS`, never a join**, since a document's own confirmation
  writes one ledger row per LINE, not one per document; a join would have multiplied report rows
  (verified live: a confirmed 2-line write-off produced exactly 2 report rows, both with and
  without a date filter applied). `GetMealWasteReportHandler` is NOT touched by F8 - meal waste
  confirms the instant it's created, so `CreatedAtUtc` was already the right column there; it
  only got F3's `LocalDayStartUtc` swap.
- **F4 - "generate shortage request" had no idempotency guard**, so a retried or double-clicked
  call created a duplicate Draft `MaterialRequest` for the same plan. Fixed three ways: an
  application-level check (`409 Plan.ShortageRequestExists` when a Draft/Submitted/PartiallyIssued
  request already points at the plan); a shortfall adjustment subtracting quantities already in
  transit (Pending `KitchenDelivery` lines for the kitchen, the same "in transit" definition
  `GetKitchenDashboard.cs` already uses); and **the actual guarantee, a partial unique index
  declared in the EF model** (`MaterialRequestConfiguration.cs`'s `IX_MaterialRequests_SourcePlanId_Live`,
  `HasFilter` on `"SourcePlanId" IS NOT NULL AND "Status" IN (1,2,3)`), alongside the table's own
  existing plain, unnamed `SourcePlanId` index - each index kept its own explicit name, the N1
  `Beneficiaries.NationalId` lesson for not letting EF collapse two indexes on the same column
  into one. Migration `KitFix1ShortageRequestIndex`, scaffolded FROM the model change (`dotnet ef
  migrations has-pending-model-changes` confirmed clean afterward, not just "the SQL ran"). A
  23505 on that index is caught explicitly and mapped to the same `Plan.ShortageRequestExists` -
  Postgres aborts the whole transaction on the violation, the handler returns the failure
  `Result` with no second `SaveChangesAsync`, and `DomainEventDispatchDecorator` rolls the ambient
  transaction back on that `Result.Failure` - no partial write survives either path. Verified
  live: two genuinely concurrent `generate-request` calls against the same shortfall produced one
  `200` and one `409`, exactly one live request in psql afterward.
- **F6 - a Draft material request could not be cancelled or removed**, only Submitted - K9's own
  auto-generated shortage requests could pile up with no way to discard an abandoned one.
  `CancelMaterialRequestHandler`'s guard widened to accept Draft or Submitted; PartiallyIssued
  still only goes through `Close`. **Kept the `Request.NotSubmitted` code** rather than adding a
  new one (the underlying fact - an early-stage request can be discarded - is the same, just
  widened), with an updated message in both resx files.
- **F12 - `MaterialWriteOff` had no Cancel at all**, only Draft-then-Confirm. Added
  `PUT /api/material-write-offs/{id}/cancel`, Draft-only, gated on the existing
  `Kitchen.MaterialWriteOffs.Create` (discarding a draft counts as editing it - N8's own
  no-dedicated-`.Update`-permission asymmetry, same reasoning as every other document type in this
  module). `DocumentStatus.Cancelled` (byte 3) was already a legal, unconstrained value for this
  table before this session - confirmed by reading the migration and configuration directly, not
  assumed; no CHECK constraint needed changing.
- **F5 - meal-waste quantity was unbounded `decimal`, matching meal distribution's own `int`
  allocation rows.** A fractional waste (e.g. `2.5`) could leave a batch's `RemainingQty`
  fractional, which the `(int)` cast in `ConfirmMealDistribution` would then silently truncate or
  throw on. **Implemented as a handler-level `Result` check
  (`MealWasteErrors.QuantityMustBeWhole`), deliberately not a literal `FluentValidation` rule the
  way the fix plan's own prose first suggested** - `ValidationDecorator.CreateValidationError`
  always uses the failing property's name as `Error.Code`, never a custom code, so a resx entry
  keyed to a custom validator code would be silently unreachable. Every other "quantity must be
  whole/integer" check in this module (`MealErrors.QuantityMustBeInteger`,
  `RequestErrors.QuantityMustBeInteger`) is already a handler-level check for exactly this reason;
  this fix matches that established, working pattern instead of introducing a second, broken one.
- **F7 - inactive meals were accepted in every line-adding/order-generating path, with one
  correction to the fix plan's own original scope.** `ProductionErrors.MealInactive` (already
  declared, already in both resx files - no new error) is now checked in `AddProductionPlanLine`
  and, per-line, in `GenerateProductionOrders` (`CreateProductionOrder` already had this check,
  confirmed by reading the file - no change needed there). **`AddMealDistributionLine`
  deliberately gets NO equivalent check, correcting the fix plan's own literal wording**: a meal
  already cooked into a real `MealBatch` must stay distributable even after its recipe is
  deactivated, or real physical food is stranded until it expires into waste - worse than the gap
  F7 originally flagged. The inactive-meal rejection belongs upstream, at the point a FUTURE cook
  is planned, never at the point an already-produced batch is handed out. Verified live: produced
  a batch, deactivated its meal, distributed from that batch anyway - `204`.
- **F9 - the dashboard's `ExpiredRawMaterialLots` was a lot count where R7 originally asked for
  quantities per product.** Added `IReadOnlyList<ExpiredMaterialQty> ExpiredRawMaterials`
  (additive, appended last on `KitchenDashboard`) - the same expired-stock predicate, grouped by
  product and summed instead of counted. `ExpiredRawMaterialLots`'s own meaning is unchanged.

**Verified by hand against a live boot, not reasoned** - every finding above was proved live
(request/response/psql quoted in `PROGRESS.md`'s own KFIX-1 entry), including a from-scratch
re-proof of F1/C4 on a fresh `ams_modular_fresh` bring-up. Catalog stayed at 153, every role's
claim count unchanged, `\dt kit.*` stayed at 25 tables, and the migration count for this session
is exactly one (`KitFix1ShortageRequestIndex`).

**A real gotcha found while re-proving K8's own "expired batch can't be distributed" claim,
worth recording generally:** `MealExpiryWriteOffJob._lastRunAt` starts at `DateTimeOffset.MinValue`,
so the job's FIRST tick after boot always runs regardless of the configured
`Kitchen:MealExpiryJobIntervalMinutes` value - only a SECOND run within the interval is actually
throttled. Overriding the interval to a large value (this file's own K8-era proof note suggested
this as one of two options) does NOT prevent the job's first sweep from zeroing a freshly-expired
test batch moments after boot, re-creating exactly the ambiguity K8's own proof already flagged
("the job had already zeroed that batch"). The reliable way to get a job-independent proof is the
OTHER option, `BackgroundLoops:Enabled=false` (`BuildingBlocks.BackgroundLoops`), which stops the
loop from ever ticking at all - used for this session's own clean re-proof. Note this also stops
`OutboxProcessor` in the same boot, so a proof needing both a job-independent window AND real
outbox delivery in the same session needs two separate boots, not one.

**The Kitchen module plan, including this corrections session, is complete: K0-K10 + K6b + KFIX-1,
13 sessions total.**

### B1 corrections to the plan, made while building it

B1 closes three backend gaps the sibling `association_web` Angular client needs before its own
module sessions can start (`docs/WEB-MODULES-PLAN.md` §2, reviewed in
`docs/B1-M0-PLAN-REVIEW.md`): a Cook can't resolve product/warehouse/beneficiary names, no module
outside HR can resolve an employee's name, and there's no "which warehouse/kitchen is mine" read.
Branch `web-support-b1`, from `master` @ `969a6ec` (tagged `modules-v1`, B0's own tag - see
PROGRESS.md's B1 entry for the fresh-database proof against that commit). Nine endpoints, zero new
permission constants - the catalog stays at 153 and every role's claim count is unchanged.

- **`Hr.Contracts.IEmployeeDirectory`/`EmployeeDirectoryRef`, deliberately NOT named
  `EmployeeRef`.** `Hr.Contracts.Departments.EmployeeRef(Guid Id, string Name, string
  EmployeeNumber)` already exists with a different shape (no `IsActive`, `Name` is a single
  already-joined string) for the department-manager picker. Reusing that name for a differently-
  shaped type would recreate the exact same-name/different-shape confusion this codebase avoids
  everywhere else. Each consumer (Inventory, Kitchen) re-declares its OWN
  `EmployeeLookupItem(Guid Id, string EmployeeNumber, string FullNameAr, bool IsActive)` -
  identical shape, deliberately duplicated rather than shared, matching `WarehouseKeeperItem`/
  `KitchenStaffItem`'s own never-shared-DTO precedent and this codebase's standing invariant that
  no `*.Contracts` project references another module's `*.Contracts` project.
  `Inventory.Application.csproj`/`Kitchen.Application.csproj` each gained exactly one new
  `ProjectReference` to `Hr.Contracts.csproj` - never from either module's own `*.Contracts`
  project. Confirmed before writing anything: all five `*.Contracts.csproj` files still reference
  only `SharedKernel`/`BuildingBlocks`, unchanged.
- **`EmployeeDirectory` (`Hr.Infrastructure`) reads through `UserManager<Employee>.Users`
  (`IQueryable<Employee>`), never `HrDbContext.Users` (a literal `DbSet<Employee>`)** - `Employee`
  is one of `ScopeAnalyzer.ScopedSetTypeNames`'s own watched types, and this directory is
  deliberately org-wide, never scoped (it resolves a former employee's name on an old document just
  as readily as a current one's). Copied the exact idiom `GetDepartmentManagerCandidatesHandler`/
  `GetEmployeePermissionPickerHandler` already established, rather than reinventing it. Confirmed
  by direct `git diff` grep at the end of this session: **zero new `#pragma warning disable
  AMS0002` anywhere** - `GetMyWarehouseScopeHandler`/`GetMyKitchenScopeHandler` also needed none
  (`Warehouse`/`KitchenSite` are not watched types either, confirmed against
  `ScopedSetTypeNames` before writing either handler, not assumed).
- **The LIKE-escaping helper, `BuildingBlocks.Persistence.LikePattern.Contains(string?)`.** Every
  search this session adds (`EmployeeDirectory.SearchAsync`, `ProductDirectory.SearchAsync`,
  `BeneficiaryDirectory.SearchAsync`) calls it once rather than duplicating the escape logic three
  times inline. It trims the input (empty after trim → `null`, meaning "no filter - skip straight to
  `OrderBy(...).Take(...)`"), otherwise escapes `\`, `%`, `_` (backslash first, so the backslashes
  just inserted for `%`/`_` are never themselves re-escaped) and wraps the result `%...%`; every
  caller passes `LikePattern.EscapeChar` (`"\\"`) as `EF.Functions.ILike`'s third argument.
  Verified live: searching `50%` against the product lookup, and `BEN_00%` against the beneficiary
  lookup (2 active beneficiaries, both numbered `BEN_00xx`), both returned zero matches - an
  unescaped implementation would have matched everything containing `BEN_00`, i.e. both rows.
- **`/api/kitchen/lookups` (singular "kitchen") is deliberately distinct from
  `KitchenEndpoints.cs`'s own `/api/kitchens` (plural).** Not a typo: the plural group is Kitchen's
  own aggregate endpoints (kitchens, staff); the singular group is cross-module REFERENCE reads
  (Inventory's products/warehouses re-exposed through Kitchen's own DTOs, plus Beneficiaries'
  beneficiaries) - kept visually distinct in the route table and in generated client code on
  purpose. A code comment on `Kitchen.Infrastructure/Endpoints/LookupEndpoints.cs` records this.
- **Active/inactive rule for both the product lookup and the beneficiary lookup is the SAME rule,
  not a mirrored-opposite one** - re-read closely, because an earlier draft of this plan had it
  backwards for beneficiaries only. Both: **ids-mode resolves active AND inactive** (an existing
  recipe/request/stock row, or an existing distribution row, must still show a deactivated
  product's or an inactive beneficiary's name); **search-mode returns active only** (a picker must
  never offer something that would just fail later - a deactivated product shouldn't be offered as
  a new pick, and an inactive beneficiary is refused at meal-distribution confirm with a `409`).
  Verified live: an inactive product resolved by `?ids=` with `isActive:false` but did not appear
  under `?search=` by its own SKU; an inactive beneficiary resolved by `?ids=` but did not appear
  under `?search=` by its own number.
- **The `mine` endpoints' final shape carries names AND both scope booleans, not a bare
  `{ids[]}`.** `MyWarehouseScope(bool HasAll, bool CanOperateAll, IReadOnlyList<ScopeItem>
  Warehouses)` / `MyKitchenScope(bool HasAll, bool CanOperateAll, IReadOnlyList<ScopeItem>
  Kitchens)`, `ScopeItem(Guid Id, string? Code, string NameAr, bool IsActive)` - `CanOperateAll` is
  distinct from `HasAll` (an InventoryManager can view every warehouse via
  `Inventory.Stock.ViewAllWarehouses` without holding the separate `Inventory.Warehouses.OperateAll`
  write grant), and returning names inline avoids forcing the client into a second call some roles
  can't make. One database read each (`Warehouse`/`KitchenSite` are not AMS0002-watched, so no
  pragma): `HasAll` true → every ACTIVE row; otherwise only the kept/staffed rows, active OR
  inactive (a keeper/staff member of a now-deactivated warehouse/kitchen still sees it in their own
  scope). `ScopeItem.Code` is always `null` for kitchens (`KitchenSummary` has no code field) -
  `Kitchen.Contracts` re-declares its own `ScopeItem`, deliberately duplicated for the same
  no-Contracts-references-Contracts reason as `EmployeeLookupItem`. Both routes are bare
  `.RequireAuthorization()` - any authenticated caller, no specific permission, matching HR's own
  `GetMyProfile`/`employees/me` precedent for a self-service read. Verified live: a Storekeeper's
  `warehouses/mine` returned `hasAll:false` and only their own kept (active) warehouse; Admin's
  returned `hasAll:true, canOperateAll:true` and every active warehouse; a Cook's `kitchens/mine`
  returned `hasAll:false` and only their staffed kitchen, WITH its name, even though that kitchen
  is currently inactive (`code:null`).
- **Pre-existing permission-scheme gap found while proving this session's own work, not introduced
  by it:** `GET /api/kitchens/{id}/staff` (K2, unchanged by B1 except for the new
  `employeeNumber`/`fullNameAr` fields) is gated on `Kitchen.Kitchens.AssignStaff`, which the
  seeded `KitchenManager` role does NOT hold (only `View`/`Create`/`Update`/`ChangeStatus`; only
  `Admin` holds `AssignStaff` today). B1's own plan text assumed a KitchenManager could read this
  endpoint - re-verified against the live role-claims table and confirmed false. Left unchanged
  here (granting it would change `KitchenManager`'s claim count, which this session's own acceptance
  bar forbids); the name-resolution proof was instead run as Admin. Flagged for a future session -
  not a B1 defect, a pre-existing K2 permission-matrix gap this session's own live proof surfaced.
- **The `dotnet ef migrations script --idempotent` scratch-database workaround (INV-FIX-7a/R5,
  re-used at every fresh-database bring-up since) was re-run once more for B0**, confirming yet
  again that none of the five `IDesignTimeDbContextFactory` implementations honor a
  `ConnectionStrings__DefaultConnection` environment override, while the running app's own
  configuration does. No schema change landed in B1 itself (every new type is a read-only
  interface/handler/endpoint, no new migration).

### KW corrections (plan release → materials → ready → produce), made while building it

Run locally on `kw-a`, based on `origin/master` @ `81efed4` (`api-next` was deleted after PR #7).
Full proofs in PROGRESS `## KW-A`.

- **`ProductionReadinessService` lives in `Kitchen.Infrastructure`, not Application.**
  `Kitchen.Application.csproj` has `<ProjectReference Include="..\Kitchen.Infrastructure\Kitchen.Infrastructure.csproj" />`,
  and `Kitchen.Infrastructure.csproj` references only SharedKernel, BuildingBlocks,
  BuildingBlocks.Web, Kitchen.Contracts, Kitchen.Domain, Inventory.Contracts and
  Beneficiaries.Contracts - never Application. `MaterialsIssuedToKitchenHandler` (an integration
  handler, which must live in Infrastructure - K0) is one of its callers, so the service sits beside
  `KitchenStockEngine`.
- **Flush-first is safe here (R4), with one visible difference.** Both refresh methods call
  `SaveChangesAsync` before reading, inside the caller's decorator transaction.
  `DomainEventDispatchDecorator` dispatches domain events once, after the handler returns;
  `Outbox().Enqueue` stages one row that the first save inserts; the audit interceptor writes one row
  per save per changed `IAuditable` entity. So outbox rows never duplicate (proved: 60/60 around a
  receive), but an entity changed both before and after the flush gets two audit rows - accepted.
- **"Stock covers" (R1), one definition.** Available = kitchen stock with `Quantity > 0` and expiry
  null or on/after `OrganizationCalendar.Today` (Produce's definition), minus the summed lines of
  Ready orders outside the group, compared per product with the group's summed `ActualQty`
  (AwaitingMaterials + Ready orders). Groups = orders sharing a `MaterialRequestId`, oldest request
  first (`CreatedAtUtc`, then id), the no-request group last; a group made Ready earlier in the same
  pass is reserved for later groups.
- **No-request rule.** A release with no shortfall still puts its orders in AwaitingMaterials with a
  null request, then runs the readiness pass - Ready only if the kitchen already holds everything.
  "No shortfall" can mean "covered by in-transit", and Ready would make produce fail.
- **R2**: re-request takes `?planId=` as well as `?materialRequestId=` (exactly one, validator 400).
  The planId form targets the plan's MaterialsRejected orders plus its AwaitingMaterials orders with a
  null request - otherwise nothing ever re-requests for orders waiting on another delivery that
  arrives short.
- **R3**: release adopts the plan's existing Draft orders with a `PlanLineId` (left by the old
  generate-orders): they get the same status and request as the new orders, and their lines are in
  the shortfall. `Plan.NothingToGenerate` only when there are no new lines and no such Draft orders.
- **KS-A P13 extends release and must keep R1, R2 and R3.**
- **R5 (plan auto-close), as read here** (**changed by FIX-1 A5/D1: after Produce only** - after a Cancel the plan
  stays Approved, its detail shows `CanClose`, and the manual Close closes it): `PlanCompletion.TryCloseAsync` runs after Produce and after
  Cancel. The plan closes when it is Approved, every line has had an order, no order is open, and at
  least one is Produced. A line whose orders were all cancelled counts as settled - R5's literal "every
  line has a non-cancelled order" makes its own proof ("cancel the last open order → the plan closes")
  impossible.
- **R6**: after a 23505 on `IX_MaterialRequests_SourcePlanId_Live`, release and re-request return
  `Plan.ShortageRequestExists` immediately - no further DB command on the aborted transaction.
- **S1**: no automatic demotion. A Ready order whose produce fails on stock gets the existing
  `Production.InsufficientStock` 409 and stays Ready.
- **Plan outputs** are `OrderId`/`OrderNumber`/`OrderStatus` appended to `ProductionPlanLineDetail`
  (the live order per line); the order list's status filter already existed.
- **Extractions, no duplicated logic**: `PlanOrderFactory` and `ShortageRequestFactory` only BUILD
  rows (the caller adds them under its own scope check, so neither needs an AMS0002 gate);
  `PlanShortageCalculator` reads through `ApplyKitchenScope`.
- **AMS0002 pragma list**: no handler-class pragma. Kitchen's non-handler-helper list gains
  `ProductionReadinessService` (two per-method pragmas) - every caller has already passed its kitchen
  scope check, or is the system-authored inbox handler / Inventory's org-wide reject.

### DS corrections (distribution by supplier/donor source), made while building it

Run locally on `kw-a`. Full proofs in PROGRESS `## DS-A`.

- **One source rule, one place**: `DistributionSourceFilter` (Inventory.Application) filters
  `ProductBatch` by `SupplierId` (`Supplier` → that id, `Association` → null, `Any` → no filter); the
  caller joins it to `Stock`. Add-line FEFO and override, confirm's re-allocation, the header-change
  re-allocation and the `available-stock` read all use it.
- **`DistributionReallocator`** is confirm's INV-FIX-7/R2 block extracted unchanged (group by product,
  split back across needs in encounter order, overridden lines left alone but subtracted). Confirm and
  `UpdateDistributionHeader` both call it; a failure returns before any save, so the header stays as it
  was (the decorator rolls back). It reads `Stock` through `ApplyWarehouseScope`, so it needs no AMS0002
  pragma.
- **Association stock exists only for untracked products** - a count on a tracked product adjusts a
  specific batch (keeping its supplier); only an untracked product's count surplus goes to the one
  unattributed implicit batch (INV-FIX-2).
- **Supplier checks are validator rules** (400 field errors on `SupplierId`, an async rule through
  `ISupplierDirectory` for existence + active), not a handler error code.

### KS corrections (kitchen store, managed-from, staff dashboard, sponsor, availability, POs), made while building it

Run locally on `kw-a`. Full proofs in PROGRESS `## KS-A1` / `## KS-A2`. D1-D8 accepted as written.

- **A kitchen store is a warehouse with `KitchenId`** (D1): same stock engine, excluded from the main inventory by
  default. Every multi-warehouse list/report/dashboard takes `?kind=Main|Kitchen|All` (default Main) through the
  kind-aware `ApplyWarehouseFilter(warehouseId, db.Warehouses, kind)` overloads - an explicit `warehouseId` bypasses
  `kind`, never the scope. The `kind` rule lives in separate small validators (`WarehouseKindValidators.cs`);
  `ValidationDecorator` runs every `IValidator<T>` registered for a query.
- **S5 transition rule**: a kitchen with at least one ACTIVE store issues only from its own store(s); a kitchen with
  none keeps the old behaviour - a main warehouse only, never another kitchen's store.
- **S7 access rule, one place (`WarehouseScopeGuard`)**. View: `ViewAllWarehouses`, or `ScopedWarehouseIds` = kept ∪
  kitchen stores seen from the kitchen side (`Kitchen.Store.View` + the store's kitchen in the caller's kitchen scope,
  `Kitchen.Kitchens.ViewAll` = every kitchen). Operate: main warehouses unchanged; a kitchen store has an INVENTORY
  side (kept / `OperateAll`) allowed in modes `Inventory`/`Both`, and a KITCHEN side (`Kitchen.Store.Operate` + scope,
  or `Kitchen.Kitchens.OperateAll`) allowed in `Kitchen`/`Both`. A caller on a blocked side → 403
  `Warehouse.ManagedFromOtherModule` (names the managing module); on neither side → 404. The kitchen scope comes from
  Kitchen's own `IKitchenContext` (sync, per request) - no new `IKitchenScopeReader`.
- **`RequireAnyPermission(...)`** (BuildingBlocks.Web) is the S8 gate: "the inventory permission OR the kitchen-store
  one"; AMS0001 accepts it (positive control run). The warehouse guard still does the real restriction.
- **`SharedKernel.Error` gained `Args` and `Extensions`** (init-only, no new file). `ToProblem` localizes each arg as
  its own resource key and formats it into the template, and merges `Extensions` into the ProblemDetails.
- **Role grants for new permissions go through a new one-time marker step**, never a V1 list edit: V1 lists stay
  frozen, and a fresh DB's dynamic V1 filters (KitchenManager: all Kitchen; InventoryManager: all Inventory) already
  include them, so dev and fresh converge. `KitchenRoleSeeder.GrantOnceAsync` is the reusable step.
- **AMS0002 lists**: Kitchen handler-class pragmas **4/8** (+ `GetEmployeeKitchensHandler` - the query names an
  `EmployeeId`, but the scope is `KitchenStaffScope`: HR sees every kitchen, others their own (**FIX-1 A6:** "HR" means org-wide `HR.Employees.View`; a department-scoped Manager sees their departments' staff plus their own kitchens); only kitchen
  assignments are returned, never the HR record). Inventory non-handler list + `WarehouseKitchenLink.IsLockedAsync`
  (org-wide admin check on one named warehouse, from the unscoped Warehouses.Create/Update handlers). Hr non-handler
  list + `LeaveDirectory.GetOnLeaveAsync` (org-wide directory for another module, like `EmployeeDirectory`).

- **KS-A2 - P13 branch rule, one place (`PlanReleaseService`)**: plan release and the quick production request run
  the SAME step (the service was extracted from KW's release; R1-R3 and R6 kept verbatim). Where KW created the
  shortfall request, the shortfall is first checked against the kitchen's store (`KitchenAvailability`, P5/P6): any
  line with `missing > 0` → no request, the orders go AwaitingPurchase with a PO id pre-assigned by Kitchen (stored on
  the orders and the plan), and `KitchenPurchaseRequested` (missing quantities only) goes on the outbox - Inventory's
  inbox handler creates the Draft PO with that id. Otherwise KW's behaviour. `request-materials` (P14) re-checks all
  the plan's AwaitingPurchase orders together and uses the release's own closing step. **Superseded by SE-A2
  (C6/F5): see `### SE corrections`** - the release now raises an Initial request for what the store has AND the PO
  for what is missing; `request-materials` is only the manual fallback to the automatic top-up.
- **`PlanReleaseService` is `new`-ed by its callers**, not registered: `AddModuleCqrs` registers handlers only.
- **`KitchenAvailability` is the one availability computation** (endpoint, production request, release, P14):
  in kitchen = non-expired `KitchenStock` on the date; in transit = Pending deliveries; in store / main inventory =
  `IKitchenStoreStockReader` (which subtracts the kitchen's open requests' unissued remainder). `RecipeRequirement`
  is the one scaling rule (ceil(servings ÷ yield) batches).
- **A PO created from the kitchen appears asynchronously** (outbox → inbox after commit): the production request's
  `purchaseOrderNumber` is null in its own response; `PurchaseOrderReceived` is published per linked receipt and moves
  no kitchen status (D7).
- **`PurchaseOrder` is on AMS0002's watched set** (positive control run). Inventory non-handler list +
  `KitchenStoreStockReader.GetAsync` (availability totals for a kitchen-scoped caller), `PurchaseOrderDirectory.GetAsync`
  (ids from kitchen-scoped orders), `PurchaseOrderReceiving.ApplyAsync` (callers passed the receipt warehouse guard;
  the PO shares that warehouse), `KitchenPurchaseRequestedHandler` (system-authored inbox reaction). Kitchen
  non-handler list + `KitchenProductionReader.CountAwaitingPurchaseAsync` (counts by PO ids the Inventory caller
  already scoped). Handler-class counts unchanged (Kitchen 4/8, Inventory unchanged).

### SE corrections (kitchen seasons, split release, reports), made while building it

Run locally on `kw-a`. Full proofs in PROGRESS `## SE-A1` (then SE-A2, SE-A3). E1-E6 accepted as written.

- **The stamping rule (E3), one place:** `KitchenDbContext.SaveChangesAsync` stamps every Added `ISeasonStamped` header
  (plans, orders, requests, deliveries, write-offs, returns, meal batches, distributions, waste) with its kitchen's
  Active season (`Kitchen.Infrastructure.Seasons.SeasonStamping`). The 409 is separate: a user-driven creation path
  calls `SeasonGuard.RequireActiveAsync` right after its kitchen writable check (`Season.NoActiveSeason`). A new
  creation path must add that call; a system path (inbox, job) never fails - it stamps or leaves null. Inventory
  kitchen-store receipts/POs resolve theirs through `KitchenStoreSeason.ResolveAsync` + `IKitchenSeasonReader`.
- **The close rule:** close only with an empty `SeasonCloseCheckBuilder` result (the same builder serves the
  close-check endpoint - they can't disagree); close deactivates the kitchen and, via `KitchenSeasonClosed`, its
  store(s); activate reactivates both (`KitchenSeasonActivated`). `KitchenStaff` is kept. **N8's "existing IsActive
  guard" does not exist** - nothing checks `Kitchen.IsActive` on write; E3 is what blocks new documents after close.
  (**FIX-1 A8:** it exists now - `EnsureKitchenWritableAsync` → 409 `Kitchen.Inactive`.)
- **`Season` is on AMS0002's watched set** (positive control run). Kitchen non-handler list + `SeasonStamping`
  (both methods: stamping rows the caller already scoped / the caller's own kitchen's season id),
  `KitchenSeasonReader.GetAsync` (season names by ids for Inventory). Inventory non-handler list +
  `KitchenStoreStockReader.GetCloseStateAsync` (close check for a kitchen-scoped caller). Handler counts unchanged.

- **SE-A2 - the release rule (§3), one place (`PlanReleaseService`):** `toRequest` = required − (kitchen stock net
  of Ready orders' reservation) − in transit; `fromStore` = min(toRequest, what the kitchen's store holds net of open
  requests); `missing` = toRequest − fromStore. fromStore > 0 → an **Initial** request, Submitted; missing > 0 →
  `KitchenPurchaseRequested` (missing only); status AwaitingPurchase if anything is missing, else AwaitingMaterials
  (Ready via readiness when nothing is to wait for). Every target is linked to the Initial request. KW's R3 adoption,
  the live-Initial reuse and R6 are unchanged. **The reservation deviation:** KW/KS counted kitchen stock gross, so a
  plan released while another order was Ready (holding the same product) asked for too little and could never go
  Ready - found live (KW11 re-run). Release availability and the re-request shortfall now net the reservation out.
- **Orders wait on links, not a column:** `ProductionOrderRequests` replaced `ProductionOrders.MaterialRequestId`
  (values copied and verified in the migration before the drop). Readiness: all ACTIVE links Issued/Closed, no Pending
  delivery, no open PO (`IPurchaseOrderDirectory`), stock covers the plan group (oldest plan first, manual last, R1
  reservation kept). An active link to a Rejected request → MaterialsRejected; a re-request supersedes that link.
  `IX_MaterialRequests_SourcePlanId_Live` kept its name (every 23505 catch still matches) but is now (plan, purpose,
  source PO), NULLS NOT DISTINCT.
- **Top-up idempotency:** `PurchaseOrderReceivedHandler` (Kitchen inbox) acts only on `IsFullyReceived`; an existing
  TopUp for the PO (any status) makes a replay a no-op; the live index allows one live TopUp per PO (a concurrent
  duplicate → 23505 → outbox retry → no-op). Quantities = received, capped at what the waiting orders still need
  (`TopUpService.StillNeededAsync`, shared with the `request-materials` fallback, which 409s while anything is missing).
- **Status history (F6):** every `ProductionOrder` status change goes through its private `ChangeStatus`, which raises
  `ProductionOrderStatusChanged`; `ProductionOrderStatusHistoryHandler` is the one writer (dispatched in commands and
  inbox handlers alike). Readiness and top-up changes are `bySystem` (no employee). The table is insert-only (trigger).
- **The `$` pitfall in migration patch scripts:** JavaScript `String.replace(a, "string")` turns `$$` into `$` -
  a plpgsql `DO $$ … $$` block patched that way arrives broken (seen in SE-A2, caught by the idempotent script
  failing and rolling back). Patch with a replacer function (`replace(a, () => b)`).
- **AMS0002 lists (SE-A2):** Kitchen non-handler list + `TopUpService` (both methods: system top-up / already-scoped
  fallback, reads only the orders' own kitchen) and `PurchaseOrderReceivedHandler` (system inbox reaction).
  `ProductionReadinessService`'s existing pragmas cover its rewrite. Handler counts unchanged.

- **SE-A3 - one estimate (E4):** `Inventory.Contracts.IUnitCostEstimator` is the only place a missing price is guessed
  (catalogue preferred → highest listed → last confirmed receipt → none). R1, R2, Produce's F7 snapshot and PO lines all call it;
  never compute a price elsewhere. Estimates are information - no journal, no required price.
- **One builder per report:** `ProductionReportBuilder` (R1 order; the plan report and the CSV reuse it) and
  `SeasonReportBuilder` (R2; the letter and the F9 snapshot reuse it). Both read kitchen data only through `ApplyKitchenScope`
  and are `new`-ed by their handlers (Application scans handlers only).
- **Freeze rule (F9):** the close handler writes `SeasonReportSnapshots` in the close transaction; a Closed season's report
  and letters come from the snapshot; `?live=true` needs `Kitchen.Kitchens.OperateAll` (Admin - `ICurrentUser` has no roles).
- **AMS0002 (SE-A3):** Inventory non-handler list + `UnitCostEstimator.EstimateAsync` (per-product price reference),
  `SeasonInventoryReader` (both methods: a season's receipts/POs for a kitchen-scoped caller), `PurchaseOrderLines.ForAsync`
  and `PurchaseOrderDirectory.GetReceiptsAsync` (one PO's receipts, the caller already holds the PO). No Kitchen or handler
  pragma added.

### MC corrections (meal costing, donation quotes, cost dashboard), made while building it

> **Superseded by FIX-5 (2026-09-28)** - the price list, extras, standard costs, order extras, the dashboard and the whole
> donation-quote service were removed (tables dropped, routes gone, `ISupplierWriter` deleted). Kept as the historical
> record; see `### FIX-5 corrections` for what replaced them. Do not rebuild any of it from these bullets.

Run locally on `kw-a`. Full proofs in PROGRESS `## MC-A1` / `## MC-A2`. C1-C6 accepted as written; **C6 is binding:
every cost is shown per single meal first, per batch second.**

- **The price source order, one place (`MealCostCalculator`):** the manual price list (`IngredientPrices`, the active row with
  the latest `EffectiveFrom` ≤ the date) → the E4 estimate (`IUnitCostEstimator`, SE-A3 - reused, never copied) → none.
  Flags Manual / Estimated / None (يدوي / تقديري / بلا سعر). Per meal = Σ QuantityPerYield ÷ YieldServings × price +
  per-meal extras + per-batch extras ÷ YieldServings; N meals = N × per meal; the kitchen cooks ceil(N ÷ yield) batches.
- **Snapshot rules:** `MealStandardCostWriter` is the one writer of `MealStandardCosts`; every price, recipe (add, quantity,
  remove, meal yield) and extras handler calls `CostingSnapshots` after its own save. R1 4b compares against the latest
  snapshot on or before the production date. A new creation path for any of those must call it too.
- **Order extras (M4)** are prefilled in `PlanOrderFactory` and `CreateProductionOrder` (so every order path gets them) and are
  editable while the order is open or ≤ 7 days after produce (`OrderExtrasRules`).

- **MC-A2 - quote snapshot rule:** a quote's lines and totals are written from `MealCostCalculator` at save
  (`QuoteSnapshot`); a Draft is re-snapshotted on edit (its lines replaced as a set), a Sent/Accepted/Converted quote never
  changes. Expiry is computed on read (`EffectiveStatus`), never by a job.
- **Accept is non-atomic across modules (C7), by design:** `ISupplierWriter.CreateDonorAsync` (Suppliers' own transaction,
  matched on the phone's digits first - **corrected by FIX-2 B9/B10:** the normalised Egyptian phone, active suppliers only,
  donor types first; "never a duplicate" holds only for the same normalised phone, and a phone-less walk-in with no exact
  active name match is refused, not created) runs before the quote update; a failed quote update leaves a harmless donor that a
  retry matches. Never try to wrap both in one transaction - they are two `DbContext`s.
- **Convert constructs `CreateProductionRequestHandler`** directly so it joins the convert command's transaction (a DI-resolved
  handler carries its own `DomainEventDispatchDecorator` transaction and would nest). The route needs BOTH
  `Kitchen.DonationQuotes.Manage` and `Kitchen.Production.Create` (two `RequirePermission` calls = AND).
- **The weighting (dashboard, C3):** actual per order = `EstimatedFullCost` (F7) + the order's extras; the running actual per
  serving is Σ cost ÷ Σ servings produced (servings-weighted), never an average of per-order averages; the last 5 are shown
  for the trend.
- **Suppliers contract growth:** `ISupplierWriter` is the one write another module may make into Suppliers.

### FIX corrections (KITCHEN-API-FIX: stuck states, money, hygiene), made while building it

Run locally on `kw-a` from `docs/KITCHEN-API-FIX-PLAN.md` (the revised plan, R1-R17) and
`docs/KITCHEN-API-CHAIN-CODE-REVIEW.md` (item definitions). Full proofs in PROGRESS `## FIX-1` (then FIX-2, FIX-3).

- **One free-stock rule (A4): `Kitchen.Infrastructure.Production.KitchenFreeStock`.** Kitchen stock with `Quantity > 0`
  and expiry null or on/after **`asOf`**, minus the lines of Ready orders outside `excludeOrderIds`, floored at 0.
  **FIX-4 (M2) replaces the "always today" of FIX-1/R2:** `asOf = KitchenFreeStock.AsOfFor(today, planDate)` =
  **max(today, plan date)** for a plan's orders (a lot that expires before a future plan's date can't be produced on it),
  today for manual orders. `PlanShortageCalculator` takes it from the plan (release, requirements read, generate-shortage,
  both re-request forms); readiness per plan group (manual group: today); the top-up from its orders' plan;
  `KitchenAvailability` uses ONE `asOf = max(date, today)` for kitchen and store stock. Never recompute kitchen stock
  anywhere else.
- **A Cancelled request is a Rejected one (A3)** everywhere readiness looks: its AwaitingMaterials orders become
  MaterialsRejected (`CancelMaterialRequest` refreshes), and re-request supersedes links to Rejected or Cancelled
  requests (the by-request form accepts either).
- **Purchase orders (A1/A2/A7/C4):** `ClosedShort = 6` (not open, final; a receipt cancel against it → 409
  `PurchaseOrder.ClosedShortLocked`, R1). Every PO progress change publishes `PurchaseOrderReceived`
  (`PurchaseOrderReceiving.PublishReceivedAsync` - confirm, receipt cancel with `IsFullyReceived=false`, close-short with
  `ClosedShort=true`); a cancelled kitchen PO publishes `PurchaseOrderCancelled`. Kitchen's `PurchaseOrderReceivedHandler`
  refreshes readiness before **every** return. A linked receipt keeps its PO's warehouse and supplier (header 409, and
  confirm re-checks the PO is Sent/PartiallyReceived); a kitchen-raised PO (`Source != Manual`) keeps its warehouse.
- **Plan completion (A5/D1):** auto-close only after Produce; after a Cancel the plan detail's `CanClose` + the manual
  Close (which also cancels the plan's Draft/Submitted requests and returns its open PO ids - not cancelled across
  modules; the season close check still lists them, rev R3). With open orders Close behaves as before.
- **Inactive kitchen (A8, N8):** `EnsureKitchenWritableAsync` → 409 `Kitchen.Inactive` after the 404 scope check.
  The prompt's `EnsureKitchenManageableAsync` is `EnsureKitchenWritableAsync(..., allowInactive: true)` - kept on the
  same gate name so AMS0002's gate list is unchanged; only the season handlers (create/update, activate, close,
  sponsors) pass it. Inbox handlers, jobs and `SetKitchenActive` never call the guard. `GenerateProductionOrders` and
  Produce now call `SeasonGuard`.
- **Readiness lock (C7, rev R5):** `KitchenReadinessLock.KeyFor(kitchenId)` (tag `0x4B52` "KR", the kitchen id's random
  tail - built like `BeneficiaryNeedLock`) through `AdvisoryLock.AcquireXactAsync`, first thing in
  `RefreshForKitchenAsync` (before its flush) and in `PlanCompletion`; re-entrant in one transaction. 40P01 was already
  mapped to 409 by `GlobalExceptionHandler` (INV-FIX-7/R8).
- **Staff scope (A6):** `KitchenStaffScope.ResolveAsync` - org-wide only for `Kitchens.ViewAll` or org-wide
  `HR.Employees.View` (`!IEmployeeContext.IsScopeLimitedFor`); a department-scoped holder sees the staff rows of employees
  in `ManagedDepartmentIds` (+ self) plus the rows of their own staffed kitchens (`IEmployeeDirectory.GetIdsInDepartmentsAsync`,
  new, reads `UserManager.Users`). Same rule for by-employee.
- **AMS0002 (FIX-1):** no handler-class pragma added (Kitchen stays 4/8; the `GetEmployeeKitchensHandler` note updated).
  Kitchen non-handler list + `KitchenFreeStock.ReadAsync` (one free-stock rule; every caller already scope-checked the
  kitchen or is the system readiness/inbox pass) and `PurchaseOrderCancelledHandler.HandleAsync` (system-authored inbox
  reaction). Inventory's `PurchaseOrderReceiving` pragma now closes after `ApplyAsync` (the new helpers read no watched set).
- **PO money is per order and per valued quantity (FIX-2 B1/B2):** R1 §5, the plan report and the costing dashboard read the
  order's share of its purchase order from `ProductionOrderPurchaseShares` (written at release by
  `ProductionOrderPurchaseShare.Split`: pro-rata by the order's requirement, remainder on the last order; the FIX2Costing
  migration backfilled with the same rule). Budgeted = ordered × estimate; actual = **valued** received qty × actual unit
  value (`PurchaseOrderLineRef.ValuedReceivedQuantity`); variance = valued received qty × (actual − estimate) - never
  ordered × estimate against received × actual. A closed or cancelled PO needs no more money.
- **Frozen per-product estimates (B3):** Produce writes `EstimatedUnitValue`/`EstimateSource` on every unvalued
  consumption row and `UnpricedCount` on the order; R1 lines and 4b read them for produced orders (live E4 only for open
  orders and pre-FIX-2 produced orders, where `UnpricedCount` is null).
- **(Superseded by FIX-5 - removed.) Standard at the production date (B6):** `Features/Costing/MealStandardAt` - the snapshot, unless an active price took
  effect after it and on/before the date (then the live calculator at the date). R1 4b and the dashboard use it; the
  dashboard caches per (meal, date).
- **(Superseded by FIX-5 - removed.) Prices (B7):** one active row per (product, kitchen, date) - `UX_IngredientPrices_Active`, NULLS NOT DISTINCT
  (PostgreSQL 15+); a correction is a new row, `PUT` changes notes and the active flag only.
- **E4 (B8):** active suppliers only, unit value > 0, receipts by SQL `DISTINCT ON (product, supplier)` - receipts with no
  supplier are not a price source.
- **(Superseded by FIX-5 - removed.) Quote accept (B11):** needs a kitchen (the quote's or `kitchenId`) and stamps its Active season, checked before the
  donor is written; R2 and the dashboard ignore quotes with no season.
- **Cost visibility (D2, rev R13):** `Features/Reports/CostVisibility` redacts on read (never a stored snapshot): money,
  cost and R1 4b need `Kitchen.Costing.View`; R1 4c and R2 quotes need `Kitchen.DonationQuotes.View` (FIX-5: only
  `Kitchen.Costing.View` is left - it also hides the new `MealCost`, the plan rows' batch money and live R2's used money). Applied to R1
  (order, plan, CSV), R2 (season, sponsor, letters), order detail `TotalCost`, meal batches `UnitCost`, delivery lines
  `UnitValue`, the K10 cost report `TotalCost`, season sponsors `PledgedAmount`. A new read with a money field must call it.
- **CSV (B5):** a text cell starting with `= + - @` tab or CR gets a leading apostrophe; numbers are left alone.
- **AMS0002 (FIX-2):** no new pragma; `UnitCostEstimator.EstimateAsync`'s existing per-method pragma covers its new SQL.
- **DS stock is today's stock (FIX-3 C1/C2):** the distribution sources and `available-stock` reads leave out batches
  expired as of `OrganizationCalendar.Today`; a header warehouse change re-checks every overridden line's batch against
  the new warehouse: not there or expired → 409 `Distribution.OverrideBatchNotInWarehouse`; there and in date but short
  (another document drew it down) → 409 `Distribution.OverrideBatchInsufficient` (FIX-3 follow-up - two causes, two codes).
- **Store link lock (C3):** `WarehouseKitchenLink.IsLockedAsync` also counts Draft/Sent/PartiallyReceived purchase orders.
- **Supplier lookup (C8, rev R14):** `GET /api/suppliers/lookup?search&ids&type&activeOnly` →
  `SupplierLookupItem(Id, NameAr, SupplierType, IsActive)`, gated `RequireAnyPermission(Suppliers.View, Kitchen.Store.View)`.
  `GET /api/suppliers` is `Suppliers.View` only again - KitchenManager and Cook lose it; every kitchen supplier/donor
  picker must use `/lookup`. Ids-mode resolves inactive rows; search-mode honours `activeOnly` (default true).
- **`SESplitRelease.Down()` throws** `NotSupportedException` - roll back by restoring the pre-SE-A2 backup
  (`docs/KITCHEN-DEPLOY.md`).
- **No N+1 in the four reads (C10, rev R15):** the plan report computes each row with `ProductionReportMath` (the same
  `Cost`/`Money` functions the single-order R1 builder uses) over set-based loads - a plan row always equals its
  order's single report (suite `se3`, produced and open orders). Both pass the same product list (order lines ∪
  consumption) - keep it that way, the equality rests on identical inputs, not on totals happening to match. Batched helpers: `IKitchenRequestReader.CountOpenAsync`,
  `PurchaseOrderLines.ForManyAsync`/`IPurchaseOrderDirectory.GetLinesManyAsync`, `MealCostCalculator.StandardManyAsync`
  (`StandardAsync` wraps it), `MealStandardCostWriter.MealCountByProductAsync`, `MealStandardAt.PrefetchAsync`. Add to
  these, never a per-row call in a loop. Commands measured before → after: overview 48 → 26, plan report (3 orders)
  192 → 30, R2 108 → 56, dashboard 1178 → 120 (responses byte-identical).
- **Regression suite (C11/F3):** `node scripts/kproof/proofs/run.mjs [runner...]` - detects LOCAL/CLOUD, reads
  credentials at runtime only, a fresh KPROOF fixture tag per run, pass/fail per proof. `AMS_API_URL` and `AMS_KPROOF_DB`
  point it at a copy (defaults: `:5280`, `ams_modular`). A proof that reads a kitchen-raised PO must first wait for it -
  Inventory creates it from the outbox after the release commits. Run it before a kitchen merge;
  add a proof to the matching runner when a fix lands. Deploy steps and checks: `docs/KITCHEN-DEPLOY.md` (F5).
- **AMS0002 (FIX-3):** no handler-class pragma. Kitchen non-handler list + `KitchenRequestReader.CountOpenAsync`
  (org-wide open-request counts for Inventory's kitchen-store overview, whose caller scoped the stores). Inventory's
  `PurchaseOrderLines` pragma moved from `ForAsync` to `ForManyAsync` (`ForAsync` wraps it; same reasoning).
- **A Draft receipt linked to a PO can always be got rid of (FIX-4 M1):** close-short → 409
  `PurchaseOrder.HasDraftReceipts` while one is linked, and `CancelStockReceipt` accepts a Draft (Draft → Cancelled,
  reason required, no stock or PO movement). Never leave a Draft that can't be confirmed, cancelled or re-pointed - it
  locks its store's kitchen link (`WarehouseKitchenLink.IsLockedAsync`) for good.
- **Every order on a PO has a share row (FIX-4 M3):** release writes one per target order and missing product, 0
  included; `Split` clamps the remainder at 0 and takes any overshoot off the largest share. "No rows" means "the PO has
  no shares at all" (pre-FIX-2 data, whole PO) - never "this order needs none of it". Readers load shares per PO and pass
  `poHasShares` to `ProductionReportMath.Money`. `FIX4ZeroShares` backfilled the 0 rows (idempotent).
- **Produce takes `KitchenReadinessLock` first (FIX-4 m2)**, before its `FOR UPDATE`; `CloseProductionPlan` refreshes
  readiness for the kitchen after cancelling its requests (m1); an Approved plan is a season close-check blocker
  (`ApprovedPlan` → `Close`, m3). A PO's `ReceivedAtUtc` (Received / ClosedShort) = the latest confirmed linked
  receipt's ledger date (m10).
- **The suite has a target guard (FIX-4 m8):** `lib.mjs` refuses to start unless `AMS_KPROOF_DB` matches
  `^ams_modular(_\w+)?$` AND `AMS_KPROOF_CONFIRM` equals it - always pass `AMS_KPROOF_CONFIRM=ams_modular` for the dev
  DB. A UAT/production copy is restored as `ams_modular_<name>`. `run.mjs` puts `Inventory.KitchenStoreManagedFrom`
  back at the end (also on failure).
- **Superseded by FIX-5:** review m5 (donor phone digits) and m6 (quote accept) - FIX-5 removes quotes and the donor
  writer.

### FIX-5 corrections (meal cost of a batch; the costing module removed), made while building it

Run locally on `kw-a` from `docs/KITCHEN-MEAL-COST-PLAN.md` with the plan-review revisions V1-V12
(`docs/KITCHEN-API-FIX4-FIX5-PLAN-REVIEW.md`). Full proofs in PROGRESS `## KITCHEN FIX-5`.

- **Removed (owner decision):** MC-A1/A2's six tables (`IngredientPrices`, `MealCostExtras`, `MealStandardCosts`,
  `ProductionOrderExtras`, `DonationQuotes`, `DonationQuoteLines`) and `kit.dq_number_seq` (`FIX5MealCost`, `Down()`
  throws - restore the pre-FIX-5 dump); every price/extras/standard/costing-dashboard/donation-quote route; the old
  `MealCostCalculator`, `MealStandardAt`, `MealStandardCostWriter`/`CostingSnapshots` hooks, `OrderExtrasFactory`, quote
  handlers, `QuoteSnapshot`, `ISupplierWriter`/`SupplierWriter`; R1 4b/4c and R2's quote lines; the permissions
  `Kitchen.DonationQuotes.View`/`Manage` (catalog 161, Kitchen `ExpectedCount` 49). kit = **31** tables.
- **`Seed.CostingCleanupV1` (KitchenRoleSeeder):** the registry is in-memory and `RoleClaimSeeder` only adds, so a removed
  permission name stays in the database. The one-time step deletes the two names from EVERY table that stores a
  permission name - `hr.AspNetRoleClaims` (every role), `hr.AspNetUserClaims`, `hr.user_permission_overrides` (there is
  no catalog table) - and logs the count per table (also in the marker's description). The V4 grant list no longer names
  them (`SeedRoleAsync` throws on an unknown name). **Removing any other permission later needs the same kind of step.**
- **One calculator: `Features/Costing/BatchMealCostCalculator`** (`new`-ed; `ComputeManyAsync` is set-based - never call
  it per row in a loop). Produced (a meal batch exists): servings = `ProducedQty`, lines = the actual consumption (valued
  rows × receipt value + unvalued rows × the estimate frozen at produce), so computed = `EstimatedFullCost` (V2); a
  pre-FIX-2 produced order has no frozen estimates → today's E4, `EstimatesLive = true`. Every other status (Cancelled
  too): servings = **batches × yield** (`RecipeRequirement.Batches(Servings, yield) × yield` - **FIX-6 N2**, was the raw
  `Servings`; `RequestedServings` carries the request) and the lines' `ActualQty` valued through the port on the FIX-4
  cut-off (max(today, plan date); today for manual orders - V5). Flags «فعلي» Actual / «تقديري» Estimate / «بلا سعر» None (a
  mixed produced line takes the weakest; FIX-6 n5: a «بلا سعر» line has no unit value, otherwise money ÷ the priced
  quantity). Per meal divides the unrounded values; the DTO rounds 4 dp quantities and unit values (FIX-6 n3) / 2 dp money.
  `GET /api/production-orders/{id}/meal-cost` (`Kitchen.Costing.View`), R1's `MealCost` (CSV cost section too), the
  plan report rows (`BatchMoney`, `MoneyPerMeal`, `BatchMoneyEdited`) and live R2 (an order's full cost = its used batch
  money; `EditedBatches`) all use it. Frozen R2 snapshots are read as stored.
- **The accounting seam: `Kitchen.Contracts.Costing.IIngredientValueSource`.** Today `ReceiptIngredientValueSource`
  (Kitchen.Infrastructure - not Inventory as the plan text said: the lot values live on `kit.KitchenStock`): the weighted
  average `UnitValue` of the kitchen's valued, in-date lots, else `IUnitCostEstimator`, else none. Registered with
  `TryAddScoped` (V6): the accounting module registers its own implementation first and nothing else changes.
- **The override (`PUT /api/production-orders/{id}/batch-money`, `Kitchen.Costing.Manage`):** 4 columns on
  `ProductionOrders` (`BatchMoneyOverride` numeric(18,2) CHECK ≥ 0, note ≤ 500 - required with an amount, by, at);
  `amount: null` clears it. Kitchen writable scope first (404 / 409 `Kitchen.Inactive`), then 409
  `Costing.OrderCancelled`, then 409 `Costing.SeasonClosed` (the order's season). **It never changes
  `ProductionOrder.TotalCost` or `MealBatch.UnitCost`** (V3 - those are the recorded actuals). One set before produce
  stays after it; the response then says `overrideSetBeforeProduce` and always shows `computedBatchMoney` (V4). The audit
  interceptor records every change (`ProductionOrder` is `IAuditable`).
- **Redaction (V8):** `CostVisibility` is `Kitchen.Costing.View` only now; it nulls `MealCost` (and so the override's
  author), the plan rows' `BatchMoney`/`MoneyPerMeal` and live R2's full cost. The Cook gets 403 on both meal-cost routes.
- **AMS0002 (FIX-5):** no handler-class pragma. Kitchen non-handler list + `ReceiptIngredientValueSource.GetUnitValuesAsync`
  (per-method: its only caller, the calculator, read the order through `ApplyKitchenScope` before asking for that order's
  kitchen; one kitchen's lots only).
- **Removed error codes** (resx ar + en deleted): `Costing.PriceInvalid/PriceNotFound/PriceDuplicate/PriceImmutable/
  ExtraNotFound/ExtrasLocked`, `Quote.*` (10). **New:** `Costing.NoServings`, `Costing.OrderCancelled`,
  `Costing.SeasonClosed`.

### FIX-6 corrections (backfill rounding, planned servings, share split, lock order), made while building it

Run locally on `kitchen-fix6` (from master @ `2a48074` - PR #8 was already merged and `kw-a` deleted) from
`docs/KITCHEN-API-FIX4-FIX5-REVIEW.md` (N1, N2, n1-n7) with the plan-review revisions W1-W9
(`docs/KITCHEN-API-FIX6-PLAN-REVIEW.md`). Full proofs in PROGRESS `## KITCHEN FIX-6`.

- **`FIX2Costing` was edited in place (W1)** - it had run only on the dev database and the `ams_modular_*_fresh` databases,
  and dev's backfill passed its own check, so dev's data is valid. `docs/KITCHEN-DEPLOY.md` opens with: deploy only from a
  commit that includes FIX-6; master between `2a48074` and that merge must not be deployed.
- **One split rule, in two places (N1, n1):** `ProductionOrderPurchaseShare.Split` and the `FIX2Costing` backfill SQL both
  give each order its rounded (3 dp) pro-rata share, the last order the remainder **clamped at 0**, and take any rounding
  overshoot off the other shares **largest first, never below 0** (SQL: then by `Number`); zero shares are written. The
  shares always add up to the line and never go negative. Change one → change the other. Scratch proof data:
  `scripts/kproof/sql/fix6_n1_case.sql` (scratch databases only - it refuses any other name).
- **Planned servings = batches × yield (N2)** - see the FIX-5 calculator bullet. `MealCost.RequestedServings` (appended) is
  the order's own `Servings`; a line-quantity edit (`UpdateProductionOrderLineQuantity`) changes `ActualQty`, not servings.
- **The readiness-lock rule (n2, W2):** every handler that calls `RefreshForKitchenAsync`, `RefreshForRequestAsync`,
  `PlanCompletion.TryCloseAsync` or a helper that does (`TopUpService.ApplyAsync`, `new PlanReleaseService`) takes
  `KitchenReadinessLock.AcquireAsync` as its **first write** - before any `SaveChangesAsync`, raw SQL, `FOR UPDATE`, sequence
  number or kitchen-stock write - and so does Produce. So every path takes the advisory lock before any row lock and none
  can wait on another in reverse order (Produce vs. receive could deadlock before). The 14 handlers: `ReceiveKitchenDelivery`,
  `CloseProductionPlan`, `ReleaseProductionPlan`, `CreateProductionRequest`, `CancelProductionOrder`, `ReRequestMaterials`,
  `RequestProductionMaterials`, `ProduceProductionOrder`, `CancelMaterialRequest`, `CloseMaterialRequest`,
  `RejectMaterialRequest`, `MaterialsIssuedToKitchenHandler`, `PurchaseOrderCancelledHandler`, `PurchaseOrderReceivedHandler`.
  The helpers keep their own (re-entrant) acquisition. Returns, write-offs and meal waste write stock but never refresh, so
  they need nothing. **`scripts/kproof/check-readiness-lock.mjs` enforces it** (source check, exit 1 on a violation; also
  suite proof `fix6 0`) - a new caller of those methods must take the lock first or the check fails.
- **Batch money (n4):** `PrecisionScale(18, 2, true)` and ≤ 10,000,000 → 400 (validation, no resx).
- **Known limitation, not changed (n6):** Inventory's `ConfirmKitchenIssue` picks lots earliest-expiry-first as of **today**,
  so a future plan can be sent a lot that expires before its date («دفعة تنتهي قبل تاريخ الخطة»); readiness doesn't count it
  (FIX-4 M2) and the order stays AwaitingMaterials until someone re-requests. Readiness now logs a warning per (order, lot)
  when a plan group isn't covered and the kitchen holds such a lot - deduplicated per process for 24 h (a static
  `ConcurrentDictionary`); the logger and clock come from EF's application service provider
  (`CoreOptionsExtension.ApplicationServiceProvider`), falling back to `NullLogger`/`TimeProvider.System`. Change the lot
  picking later, if needed.
- **`Seed.CostingCleanupV1`'s user-claims delete filters `ClaimType == PermissionClaim.Type`** (`"permissions"`) like the
  role-claims one; the V4 marker text names only `Kitchen.Costing.*`. Both affect fresh databases only (dev's markers ran).
- **`run.mjs`** restores `Inventory.KitchenStoreManagedFrom` only if it existed and changed, logs what really happened, and
  a failed restore is logged, never thrown over the original error.
- **Suite on a fresh database (W9):** runs locally too - second API on :5281 against `ams_modular_<x>_fresh`
  (`ConnectionStrings__DefaultConnection` overridden in memory), `scripts/kproof/seed-users.mjs` + `kproof-data.mjs` with
  `AMS_API_URL`, `AMS_SEED_ADMIN_PASSWORD` (user-secret) and a throwaway `AMS_TEST_PASSWORD` in the same process, then
  `run.mjs` with `AMS_KPROOF_DB`/`AMS_KPROOF_CONFIRM` = the fresh name and `AMS_ADMIN_USER=admin@local`. Proofs `fix6 7/8`
  read `AMS_API_LOG` (the API's redirected console log).
- **AMS0002 (FIX-6):** no handler-class pragma. `ProductionReadinessService` gains a per-method pragma on
  `WarnLotsExpiringBeforePlanAsync` (called only from `RefreshForKitchenAsync`, for the one kitchen its caller scope-checked).

## Finance module (`fin` schema)

The specification is `docs/FINANCE-MODULE-PLAN.md` (D-FIN-1..24). It is executed by `docs/FINANCE-EXEC-PLAN.md`:
owner decisions O1-O9, review corrections R1-R12, S1-S4, N1-N7 and the local notes L1-L6. There is no WPF source.
Where the plan is silent, the rule is: the plan's default → the closest Kitchen/Inventory precedent → the most
conservative option (reject rather than allow; never lose money data). Each such choice is recorded in PROGRESS under
"Decisions taken".

- Branch `finance` from master @ `3389e01` (PR #9 merged). One commit per session, pushed after each.
- Run locally (Windows + `ams-modular-postgres`). The kproof suite's LOCAL mode is described in the plan's §1.
- One correction section per session below, the same convention as K0..K10/FIX-1..6.

### F0 disagreements (plan vs. code, confirmed at F0)

1. **Season and kitchen readers.** `IKitchenSeasonReader.GetAsync(ids)` already exists, and `SeasonRef` already carries
   `KitchenId` (`Kitchen.Contracts/IKitchenSeasonReader.cs:11,14`, N6). Nothing lists or searches seasons, and
   `IKitchenDirectory` has only `GetAsync`. F6 adds a `SearchAsync` to each.
2. **The receipt cancel event.** `CancelStockReceipt` has a Draft branch (`:50-55`) and a Confirmed branch (`:57-112`);
   the cancel event goes in the Confirmed branch only. No other handler changes a Confirmed receipt's status (N5):
   - `CancelPurchaseOrder` refuses while any receipt is live (`PurchaseOrders.cs:479`);
   - close-short never touches receipts;
   - there is no raw SQL on `StockReceipts`.
   `StockReceived` (0 consumers) is left alone.
3. **15 `fin` tables**, not 13 (O4 `SponsorSettings`, O9 `Settings`). `MoneyLedger.TransactionId` is nullable (the Opening
   row has no document).
4. **The magic-byte check.** Hr's `FileValidation` is `internal` to `Hr.Application` and reads `HrDbContext` settings. Only
   its pure part is promoted, to `BuildingBlocks.Web.Files` (F3): the signature check and `ContentTypeFor`. Size and
   extension limits stay settings-driven per module.
5. **The CSV guard** is a private `Cell()` in `KitchenReportEndpoints.cs:185-200`. It is promoted in F8, and a Kitchen CSV
   must stay byte-identical.
6. **PartiallyPaid is derived**, not a stored installment `State`.
7. **The supplier lookup gate** is at `SupplierEndpoints.cs:38`. `Suppliers.Infrastructure` gets a `Finance.Contracts`
   reference, like the existing `Kitchen.Contracts` one. `SupplierType` crosses the boundary as a **string**
   (`SupplierRef`), so "a vendor" means `SupplierType == "Vendor"`.
8. **Deliberate changes to the plan.** The events are `VendorReceiptConfirmed`/`VendorReceiptCancelled` (O5, not
   `KitchenPurchaseReceipt*`). D-FIN-12 defaults to `Finance.RequireDifferentApprover = false` (O3).
9. **No `docs/adding-a-module.md`** in this repo. Kitchen is the template, with three differences:
   - `KitchenModule` has no `SeedAsync`, so `FinanceModule.SeedAsync` copies `InventoryModule.SeedAsync` and
     `InventorySettingsSeeder`;
   - `InternalsVisibleTo` lives in `AssemblyInfo.cs`, not the csproj;
   - Kitchen has no settings table, so `fin.Settings` copies Inventory's `Setting`/`InventorySettingsReader`.
10. **S3 case: no fallback transaction anywhere.** `DomainEventDispatchDecorator` opens the transaction around every
    command (`:45`, `:78`) and calls `RollbackAsync` on a failure `Result` (`:59-62`, `:92-95`). The engine's raw
    updates, earlier saves and staged ledger rows therefore all undo together when a handler returns a failure.
11. **N7: a deadlock is a 409, not a 500.** `GlobalExceptionHandler.cs:39,46,72` maps `DbUpdateConcurrencyException`,
    23505, 40P01 and 40001 to 409; 40P01/40001 carry the code `Concurrency.Conflict`. So "no deadlock" proofs require
    **both** the expected statuses **and** zero `40P01` in the API log.
12. **Stale counts in scripts.**
    - `scripts/cloud-fresh-check.sh` expected catalog 153; the real value is 161. Fixed in F0.
    - `scripts/kproof/proofs/fix5.mjs:136,139` (catalog 161 and the role map) must move in F1, or the baseline suite
      fails.
    - The Kitchen permission comments still say 43 where `ExpectedCount` is 49. Left alone: stale comments, not
      Finance's to fix.
13. **The kproof seed scripts are cloud-only.** `seed-users.mjs` and `kproof-data.mjs` say "Linux cloud container
    only"; on the dev database they would reset every kproof password. The finance users (L2) are therefore created by
    `proofs/finlib.mjs`'s idempotent `financeFixture`, which logs them in through `lib.mjs` `userToken` (`:128-140`):
    - it logs in with `kproofPassword()`, which is the `AMS_SEED_ADMIN_PASSWORD` user-secret in LOCAL mode (`:96-106`);
    - otherwise the admin grants access (or resets) with an in-memory temporary password, and the user changes it.
    `users.json` still lists the finance users, so a cloud seed creates them.
14. **`KitchenStockEngine` uses `ExecuteUpdateAsync`** for its conditional decrement, not raw SQL. It has no
    `FOR UPDATE`; that precedent is `ConfirmMealDistribution.cs:104`.

### F1 corrections to the plan, made while building it

- **15 `fin` tables.** They are the plan's 13, plus `Settings` (O9) and `SponsorSettings` (O4). One migration,
  `InitialFin`, creates them, along with:
  - 8 sequences: `fac`, `inc`, `exp`, `trf`, `adj`, `rev`, `spn`, `rec`;
  - the insert-only trigger set on `MoneyLedger` and `TransactionStatusHistory`: row trigger + no-truncate statement
    trigger + `REVOKE`.
- **The provider skips `xmin` in `CREATE TABLE`**, the same as INV-FIX-5 found for `ALTER TABLE`, so a new table's `xmin`
  needs no hand edit.
- **Columns added to plan §1 (additive):**
  - `FinancialTransactions`: `FundKind` (so the kitchen CHECK is a database rule), `AttachmentFileName`,
    `AttachmentContentType`, `ReversalReason`.
  - `Sponsorships`: `SuspendedFrom`, `ActivatedBy`/`ActivatedAtUtc`, `CompleteReason`.
  - `Reconciliations`: `FundId` (a copy of the account's fund, for fund scope), plus the submit/cancel audit columns.
  - `SponsorshipAllocations`: `SponsorshipId` (a credit row has no installment).
- **The system categories are keyed by an immutable `Code`**, never by Arabic name. The codes are `SPONSOR`,
  `KITCHEN-PURCH`, `STORE-PURCH`, `RECON-IN` and `RECON-OUT` (`TransactionCategory.SystemCodes`).
  - A system category cannot be deactivated, like a system fund.
  - The name is unique per direction, because «فروق تسوية» exists twice.
- **A system Draft may lack its category as well as its account** (`CK_FinancialTransactions_Shape`): R9 records the
  vendor-receipt draft even when the category is missing.
- **`MoneyLedgerEntry`/`TransactionStatusHistory` are plain classes, not `Entity`**: nothing updates them, and neither has
  an `IsActive`.
- **The status trail is one domain event, `TransactionStatusChanged`, with one writer (`TransactionStatusHistoryHandler`)**.
  This is the Kitchen `ProductionOrderStatusHistory` shape. Every status change goes through a `FinancialTransaction`
  method, never a property set, so it works the same from a command and from an inbox handler.
- **Proving the ledger's TRUNCATE trigger needs `TRUNCATE … CASCADE`.** `ReconciliationItems` references `MoneyLedger`, so
  a plain TRUNCATE is refused by the foreign-key check before the trigger runs; it is refused either way.
- **A kproof employee gets system access before its role.** `POST /employees/{id}/roles` returns 409
  `Employee.AccessNotGranted` otherwise. `finlib.mjs ensureUser` follows `seed-users.mjs`'s order.

### F2 corrections to the plan, made while building it

- **The money rules (standing, every later session):**
  - **One writer.** `MoneyLedgerEngine` (`Finance.Infrastructure/Ledger`) is the only writer of
    `FinancialAccounts.Balance` and of `MoneyLedger` rows. `LockAccountsAsync` takes one ordered `FOR UPDATE` over every
    touched account. `PostAsync` re-locks, then applies the conditional updates, negative deltas first. On 0 rows it
    returns `Finance.AccountInactive` or `Finance.InsufficientBalance` (R5), then stages the ledger rows. It has no
    transaction of its own (S3: the command decorator's transaction rolls back on a failure `Result`).
  - **R6: never modify a tracked `FinancialAccount` after calling the engine in the same handler.** The raw update moves
    the row's `xmin`, so any account edit is saved before the post.
  - **S2: one global lock order, everywhere: document row → sponsorship installments → accounts.** The engine is always
    last.
  - **R11: every "today" is `OrganizationCalendar.Today(timeProvider)`**, never the UTC date. This covers the
    future-date check, overdue, the reversal date and due-to-date.
- **Fund scope, one place.** `IFundContext` (`AccessibleFundIds`, `HasAllFunds`, `CanAccess`), `ApplyFundScope` (one
  overload per set; a transfer is visible from either side), and `FundScopeGuard.EnsureFundInScopeAsync` (404). AMS0002
  watches `FinancialAccount`, `FinancialTransaction`, `MoneyLedgerEntry`, `Sponsorship` and `Reconciliation`. Its gates
  are `ApplyFundScope`/`EnsureFundInScopeAsync`, with a positive control run.
- **Finance's AMS0002 lists.**
  - Handler-class pragmas: **0/8**.
  - Non-handler-helper list (closed, named): `MoneyLedgerEngine`, two per-method pragmas (`LockAccountsAsync`,
    `PostAsync`). Every caller has already checked the fund scope of the document or account it posts.
  - R2-FIX-1: + `LoanRepackSeeder.SeedAsync` (one per-method pragma; system-authored startup repair of pre-fix re-pack
    holes, no caller to scope - the `FinanceSeeder` shape).
  - LOAN-DELIVERY: + `LoanFundAccountSeeder.SeedAsync` (one per-method pragma; the D-LD-1 startup seed, same shape).
- **Wider than the plan, deliberately:**
  - A fund with active accounts cannot be deactivated (`Finance.FundNotEmpty`).
  - An account's fund is locked by any ledger row, document or reconciliation (`Finance.AccountFundLocked`).
  - The opening date changes only with no ledger row; the opening balance only while every ledger row is an Opening one
    (a delta row).
- **Settings (O9) under `/api/finance/settings`, borrowed `Settings.View`/`Update`.** Values are validated per key and
  stored invariant. Attachment extensions are limited to the four types the magic-byte check knows.
- **A resx gate for every session:** every `Error.X("Finance…"` literal code must be in both resx files. `resx-add`
  inserts entries from a UTF-8 JSON file, never from a shell argument (the H4 Arabic rule).
- **Restart the API after a resx change.** An API started with `--no-build` before the edit returns the English
  `Error.Description` for a new code; that is the fallback, not a missing translation.
- **`/api/auth/login` allows 10 requests a minute** (`Api/DI.cs:128`). A kproof run that logs in more users waits 61 s,
  which is expected and not a failure.

### F3 corrections to the plan, made while building it

- **One approval path, `TransactionApproval.ApproveAsync`**, for every document type. The order is: document
  `FOR UPDATE` → scope (both funds of a transfer) 404 → status 409 → O3 self-approval 409 → account `FOR UPDATE` →
  active account/fund 409 → period lock 409 → engine → status. A new document the caller already owns skips the first
  lock (N3). F5 inserts the installment lock between self-approval and the account lock (S2).
- **The document lock (R2) is `TransactionLock.LockAsync`**: `SqlQuery<Guid> … FOR UPDATE`, then a normal tracked read.
  It must be the first read of the document in any action that changes it. Reading the entity earlier would hand back a
  stale tracked instance (the Kitchen R10 lesson).
- **One place turns a document into ledger movements: `TransactionPostings`.** It covers every type, including a reversal
  as the exact opposite of its original. The approval, the submit reservation (`OutflowFrom`) and the reports use it.
- **The reservation (`TransactionRules.PendingOutflowAsync`) is org-wide on one account.** A pending reversal from another
  fund still counts. That is the reason for a per-method AMS0002 pragma; the non-handler list grows by this method.
  **R3: creating a reversal never checks it.**
- **Rules at create/edit as well as submit.** `TransactionRules.CheckIncomeOrExpenseAsync` is the one rule set: date →
  account → category (direction, fund fit, reserved) → payment method (D-FIN-22) → kitchen/season (the season must belong
  to the kitchen, F6's check enforced from F3) → source/payee existence.
- **Reserved categories:** SPONSOR and RECON-IN/OUT are refused on a user income/expense (409 `Finance.CategoryReserved`).
- **The reversal unique index counts live reversals only** (`Status NOT IN (4, 5)`, migration `F3LiveReversalIndex`), so a
  rejected or cancelled reversal request does not block a new one.
- **Money writes name their fund gate.** A create handler calls `FundScopeGuard.EnsureFundInScopeAsync` on the new
  document's fund explicitly, even after `TransactionRules` resolved the account through `ApplyFundScope`. AMS0002
  checks per method, and the explicit gate is the honest way to satisfy it.
- **`FileSignatures` (`BuildingBlocks.Web.Files`) is the one magic-byte check** (R12). Hr's `FileValidation` delegates to
  it; Finance's attachment uses it. The 8 Hr upload cases were proved byte-identical before and after the move.
- **Finance non-handler AMS0002 list:** `MoneyLedgerEngine` (2 per-method) and `TransactionRules.PendingOutflowAsync` (1).

### F4 corrections to the plan, made while building it

- **A transfer is one document, two ledger rows** (TransferOut on the source, TransferIn on the destination), posted in
  one transaction. Its reversal posts the exact opposite. Rules: `TransferRules`, used by create, edit and submit.
  Creating or approving a transfer needs both funds in scope; the register shows it from either side.
- **R1/R10 proved on the real engine.**
  - A short source whose destination's id sorts first gives 409 with no partial post.
  - Ten concurrent opposite-direction approvals gave all 200 and zero `40P01`.
  - Any future change to `MoneyLedgerEngine` must keep both properties: one ordered `FOR UPDATE` over every touched
    account before any update, and negative deltas first.
- **Adjustment reversal is proved in F7**, where adjustments first exist.
- **A kproof Kitchen-fund-only approver** is the kitchen accountant plus a per-user `Transactions.Approve` grant
  (`finlib.grantPermission`), logged in again afterwards.
- **Run `dotnet format` (the fix) before `--verify-no-changes`.** The Write tool writes LF, and the repo's `.editorconfig`
  wants CRLF in C#, so a new file otherwise fails the verify.

### F5 corrections to the plan, made while building it

- **S2 is one level longer: document row → the sponsorship row → its installments → accounts.**
  - A payment approval can auto-complete, which updates the sponsorship row.
  - Amend, Resume, Suspend, Cancel and Complete all start at the sponsorship row, through `SponsorshipLedger.LockAsync`:
    sponsorship `FOR UPDATE`, then installments `FOR UPDATE` by id, then the reads.
  - Every path takes the same order; proof `fin5 11` is the S2 race.
- **One place for the sponsorship money: `SponsorshipLedger`.** It covers `PlanPayment` (FIFO, Overpaid under Reject,
  credit under Credit), `ApplyPayment`, `Unallocate` (the payment's reversal) and `ApplyCredit` (Amend and Resume). A
  consumed credit row is reversed with a null `ReversedByTransactionId`, and its parts are re-inserted under the same
  payment id. That keeps "each payment's live rows = its amount" true, and `fin_sponsorship_check.sql` proves it.
- **One place for the totals: `SponsorshipTotalsCalculator`** (Domain; named apart from the contract record
  `SponsorshipTotals`). Expected counts open installments, plus the paid part of the others (O6), so
  `Remaining = Expected − Received` never goes negative.
- **R7 default in force:**
  - credit stays («رصيد دائن»); no refund;
  - Complete is refused with credit or unpaid installments unless `waiveRemaining`;
  - no auto-complete while credit remains;
  - Credit → Reject keeps existing credit.
- **The schedule is always computed from the anchor** (`SponsorshipScheduleBuilder.StartOf`). An Amend that moves the end
  date re-derives every period end and reopens periods an earlier shortening cancelled.
- **Wider than the plan:** every period expects the full amount (no pro-rating); due date = period start; Suspend and
  Cancel touch only fully unpaid installments.

### F6 corrections to the plan, made while building it

- **The vendor-receipt events are `VendorReceiptConfirmed` / `VendorReceiptCancelled` in `Finance.Contracts.Events`**
  (declared by the consumer). **Never rename them, move their namespace or assembly, or remove a property** - the outbox
  stores the assembly-qualified name (K0). Only adding a nullable property is safe.
- **One publisher: `Inventory.Application/Features/Receiving/VendorReceiptEvents`**, called just before the final save of
  `ConfirmStockReceiptHandler` and of the Confirmed branch of `CancelStockReceiptHandler` (the only path that changes a
  confirmed receipt, N5). Vendor suppliers only. Kitchen = warehouse `KitchenId` ?? PO `SourceKitchenId`; season = receipt ??
  PO, only with a kitchen. It adds an outbox row and changes nothing else - the confirm response and stock rows were
  proved identical before and after (normalised diff). A new path that confirms or un-confirms a receipt must call it too.
- **The Finance handlers (`Finance.Infrastructure/IntegrationEvents/VendorReceiptHandlers.cs`) never throw for a business
  reason** and are idempotent twice over: the inbox dedupes the event id, and an existing `SourceReceiptId` makes a replay a
  no-op (proved: reset `processed_utc`, then also delete the inbox row - still one draft). Anything wrong (inactive fund,
  missing category, foreign season, unvalued lines, total above the maximum) records the draft with `NeedsReview`.
  A foreign season is dropped from the draft, a missing category left empty, never guessed.
- **A cancelled receipt never reverses money**: Draft/PendingApproval → Cancelled by the system (history «أُلغي إيصال
  الاستلام», null employee); Approved → `NeedsReview` only. The cancel handler's `FOR UPDATE` is inline (the
  `TransactionLock` statement) because inbox handlers can't reach Application.
- **Submit checks `AmountRequired` first**, so a «بلا سعر» draft says "set the amount" before "pick an account".
- **Contracts growth:** `IKitchenDirectory.SearchAsync(search, take, activeOnly)` and
  `IKitchenSeasonReader.SearchAsync(kitchenId?, search, take)` (every status). Finance pickers
  `/api/finance/lookups/{beneficiaries,kitchens,seasons}` (ids-mode resolves inactive rows). `/api/suppliers/lookup` also
  admits `Finance.Transactions.Create` and `Finance.Sponsorships.View`; `/api/suppliers` stays `Suppliers.View` only.
- **Project references added:** `Inventory.Application` → `Finance.Contracts`; `Finance.Infrastructure` →
  `Kitchen.Contracts`; `Suppliers.Infrastructure` → `Finance.Contracts`. All Contracts-only.
- **AMS0002 (F6):** no handler-class pragma. Finance non-handler list + `VendorReceiptConfirmedHandler.HandleAsync`,
  `VendorReceiptCancelledHandler.HandleAsync` (system inbox reactions). Inventory non-handler list +
  `VendorReceiptEvents.ConfirmedAsync` (its callers passed the receipt's warehouse guard; the only watched read is that
  receipt's own PO). Kitchen non-handler list + `KitchenSeasonReader.SearchAsync` (Finance's season picker; Finance holds
  no kitchen scope, only ids and names leave).
- **A 201-id query string is refused by Kestrel with 414 before any validator runs** - an ids-cap validator can't be proved
  over HTTP GET; it stays as defence.

### F7 corrections to the plan, made while building it

- **One place computes a reconciliation's figures: `ReconciliationSnapshot.ComputeAsync`** (the detail preview, submit's
  snapshot and approve's O7 re-check). System = Σ ledger ≤ as-of; bank outstanding = the non-Opening rows ≤ as-of that no
  reconciliation has cleared; cash difference = counted − system; bank = statement − (system − in + out).
- **Approve order (S1/N3):** reconciliation `FOR UPDATE` → `EnsureFundInScopeAsync` → status → O3 → account `FOR UPDATE`
  (always, even for a zero difference) → O7 re-compute (409 `SnapshotChanged`) → the adjustment through
  `TransactionApproval` as an owned document → Approved. Proved both ways in the S1 race: never both 200.
- **O7 recovery is `POST /{id}/return-to-draft`, then submit.** A failed approve rolls back (S3); never try to write the
  status change from an isolated scope - it would wait on the row lock the failing transaction holds.
- **The reason is checked at submit** (400 `ReasonRequired`) as well as approve.
- **Rules added:** the kind matches the account type (409 `KindMismatch`); a new reconciliation's as-of is after the
  account's last approved one (409 `BeforeLastReconciled`), so its adjustment never lands in a locked period; Opening
  rows are never bank candidates.
- **The adjustment is created by the preparer, approved by the approver**, dated the as-of date, `RECON-IN`/`RECON-OUT`.
  Its reversal is dated today, so the period lock never blocks it (proved; this also closes F4's adjustment-reversal
  deferral).
- **AMS0002 (F7):** no pragma. A handler that adds a money document names `EnsureFundInScopeAsync` itself even when a
  helper did the scoped read (the analyzer caught `ApproveReconciliationHandler`).

### F8 corrections to the plan, made while building it

- **One CSV cell rule: `BuildingBlocks.Web.Csv.CsvFormat`** (promoted from Kitchen's `Cell`; Kitchen delegates to it; its
  R1 CSV was proved byte-identical, 28 files). A new CSV anywhere uses `CsvFormat.Cell`/`Row`/`File` - never its own
  quoting or formula guard.
- **Finance report export:** `?format=csv`, `Finance.Reports.Export` checked in the endpoint before the query (403
  `Report.ExportNotPermitted`, the code shared with Inventory/Kitchen); other formats 400.
- **One place for per-account movement: `LedgerMath.MovementsAsync`** (opening, in, out, closing, rows - one command). One
  place for overdue installments: `OverdueInstallments.LoadAsync` (report and dashboard). Sponsorship figures only through
  `SponsorshipReadModel`.
- **The identities, proved against psql:** fund statement opening + new-account openings + income − expense + tin − tout
  + adj ± + rev ± = closing = Σ ledger ≤ to; the account statement's last running balance = closing; income & expense
  totals = the fund statement's; the Kitchen report = the Kitchen-fund statement. Keep them true when changing a report.
- **Set-based:** every report is a fixed number of commands whatever the row count (measured: 4-22 per call including the
  auth baseline). Never add a per-row query to a report.

### Finance: the rules a later session must not break (F9 consolidation)

The F1-F8 sections above give the reasoning; this is the short list, one line each, with the proof that guards it.

| Rule | Where it lives | Guarded by |
|---|---|---|
| `Balance` changes only in `MoneyLedgerEngine.PostAsync` (conditional `UPDATE`, negative deltas first, accounts locked in Id order) | `Finance.Infrastructure/Ledger` | `fin_balance_check.sql` (0 rows), fin3 R3, fin4 R1/R10 |
| Never modify a tracked `FinancialAccount` after the engine ran in the same handler (R6) | every handler | code review; the engine's `xmin` |
| **Global lock order: document → sponsorship row → installments → accounts** (S2); a reconciliation takes reconciliation row → account | `TransactionApproval`, `SponsorshipLedger`, `ApproveReconciliationHandler` | fin4 R10, fin5 S2, fin7 S1 (zero `40P01`) |
| A document becomes ledger rows in one place, `TransactionPostings.For`; one approval path, `TransactionApproval.ApproveAsync` | `Finance.Application/Features/Transactions` | fin3, fin4, fin7 |
| A failed approve rolls back everything (S3: no fallback transaction); a failure-path write needs its own command (return-to-draft), never an isolated scope | `DomainEventDispatchDecorator` | fin7 O7 |
| Reversal is the only undo of approved money, once per document, dated **today** (R11) - **re-dated at approval** (FIN-FIX-1 C6), so a reconciliation approved while it waited never blocks it; only one as of today does | `ReverseTransactionHandler`, `TransactionApproval` | fin3, fin7, fin9 8 |
| **Suspend/Cancel park every not-fully-paid installment in range (partly paid included), keeping its `PaidAmount`; a later payment reversal parks what it un-pays** - one rule, `SponsorshipLedger.ParkUnpaid`, called from Suspend, Cancel and `Unallocate` (FIN-FIX-1 C1/C1b) | `SponsorshipLedger` | fin9 1, 2, 9 |
| Every "today" is `OrganizationCalendar.Today(timeProvider)` (R11) | all Finance handlers | code review |
| Sponsorship figures come only from `SponsorshipTotalsCalculator` / `SponsorshipReadModel`; installment/allocation writes only through `SponsorshipLedger` | `Finance.Application/Features/Sponsorships` | `fin_sponsorship_check.sql`, fin5 |
| Reconciliation figures come only from `ReconciliationSnapshot.ComputeAsync` | `Finance.Application/Features/Reconciliations` | fin7 |
| Fund scope: `ApplyFundScope` on every read of a watched set, `EnsureFundInScopeAsync` named in every money-writing handler; out of scope is 404 | `Finance.Infrastructure/Access` | AMS0002 (positive control run at F2), fin2, fin5, fin7, fin8 |
| A handler for an inbox event never throws for a business reason (the outbox retries a thrown handler forever); it flags `NeedsReview` | `Finance.Infrastructure/IntegrationEvents` | fin6 |
| `VendorReceiptConfirmed`/`VendorReceiptCancelled` are never renamed, moved or shrunk once shipped | `Finance.Contracts/Events` | outbox `Type.GetType` (K0) |
| Every CSV cell goes through `CsvFormat.Cell` (formula guard; CSV-1: ISO dates, stamps as Cairo local `yyyy-MM-dd HH:mm`, «نعم»/«لا»); every enum value through the module's Arabic label table (`FinanceEnumLabels`, `KitchenCsvLabels`); every export is checked against `Finance.Reports.Export` before the query | `BuildingBlocks.Web.Csv`, `FinanceReportEndpoints` | fin8, csv1 |
| **An Arabic label change updates both repos:** `FinanceEnumLabels` / `KitchenCsvLabels` are twins of association_web `util/enum-labels.ts` and `ui/status-flow/status-flow.ts` | `Finance.Infrastructure/Endpoints`, `Kitchen.Infrastructure/Endpoints` | csv1 (no Latin enum word in a CSV) |
| Every new fixed-text `Error.Code` gets an entry in both resx files; validator messages are Arabic | `ErrorMessages{,.en}.resx` | `resx-check` (84 codes, 0 missing) |

**Known gaps, disclosed rather than closed** (each also in PROGRESS under its session):
- **No backfill** of vendor receipts confirmed before F6 (R8); the deploy runbook records the count.
- **No refund of sponsorship credit** in v1 (R7 default): a credit is applied by Amend or Resume, or waived at Complete.
- **A back-dated expense can make an old "as of" balance negative** - the enforced check is the current balance (accepted
  limitation, plan §6); the reconciliation period lock stops back-dating into reconciled periods.
- ~~A negative reconciliation adjustment on a short account was reasoned, not re-proved, in F7.~~ **Proved in FIN-FIX-1
  (fin9 6):** 409 `Finance.InsufficientBalance`, the reconciliation still PendingApproval, no `ADJ_` row saved.
- **The audit `Module` column is `fin`** for every Finance row; nothing queries it across modules.
- **`ProductionOrderId` on an expense is stored, not consumed:** no Kitchen event creates a Finance draft for a production
  order yet (the plan's scope was vendor receipts only).

**The Finance module plan is complete as of F9: F0-F9, 10 sessions, one commit each on branch `finance`.**

### FIN-FIX-1 corrections

Driven by `FINANCE-IMPLEMENTATION-REVIEW.md` (`D:\Freelance\Association\docs\`, C1-C8) and its plan review (C1b, N1, N2).
Run on branch `finance-fix1`, one commit. Full proofs are in PROGRESS `## FINANCE FIX-1`.

- **C1/C1b - one park rule: `SponsorshipLedger.ParkUnpaid(state)`.**
  - Suspended: every `Open` installment not fully paid (partly paid included) and due on or after `SuspendedFrom` →
    `Suspended`.
  - Cancelled: every `Open` or `Suspended` one not fully paid and due after the local date of `CancelledAtUtc` →
    `Cancelled`.
  - `PaidAmount` is kept, so the paid part stays "expected and met" and only the unpaid rest drops out. A fully paid
    installment stays `Open`.
  - Suspend and Cancel call it, and so does `Unallocate` - so a payment reversed after a Suspend or a Cancel parks what it
    un-pays, and never leaves an `Open` unpaid installment behind.
  - It reads the sponsorship's STORED cut-offs, so it takes no "today".
  - Never filter installments for suspend/cancel anywhere else.
- **C2 - sponsor settings are fund-scoped.** GET and PUT `/sponsors/{id}/settings` pass
  `SponsorSettingsRules.EnsureSponsorInScopeAsync`:
  - `AllFunds` passes;
  - so does a caller who has EVERY sponsorship of that sponsor in scope;
  - a sponsor with no sponsorships needs `AllFunds`;
  - everyone else gets 404 `Sponsorship.NotFound`.
  - The unscoped "total" count sits beside the scoped one, and AMS0002 accepts it with no pragma (the method names
    `ApplyFundScope`). The positive control was run: removing the gate fires AMS0002 on both reads. Finance's suppressions
    stay at 5.
- **C3 - cancelling a transfer needs both funds**, the same 404 test as Approve and Reject. Seeing a document from one side
  of a transfer never lets you act on it.
- **C4 - `FinancialTransaction.FlagNeedsReview` appends** («؛ » between reasons) and never overwrites.
  - A reason already contained is a no-op; the cancel handler's replay test is "already contains".
  - It is capped at `MaxNeedsReviewReasonLength` (500) by trimming the OLDER part - the newest reason is kept whole, and an
    inbox handler never throws.
- **C6 - a Reversal is re-dated to today at approval** (`FinancialTransaction.RedateReversal`, PendingApproval only).
  - Inside `TransactionApproval`, after the account lock and the active checks, and before the period lock. Its postings
    are then rebuilt (same accounts, the new date).
  - A reconciliation approved while the reversal waited can no longer block it.
  - **One approved as of today still does** - the lock is `AsOfDate >= Date`, kept on purpose (owner decision). The review
    prompt's own proof ("reconcile as of today, then approve: 200") can never pass under that rule.
  - fin9 8 proves it instead with the reversal back-dated two days by SQL (simulated creation) and a reconciliation as of
    yesterday, and proves the as-of-today limit.
- **The submit reservation is an unlocked early warning (FR-17); approval is the definitive check** (R1/R3). Two concurrent
  submits can both pass it - by design, not a finding.
- **C7 - `MoneyLedgerEngine.PostAsync` never throws on a zero amount.** It returns `Finance.AmountRequired`. An empty
  postings list is still a programming error (throws).
- **Proofs:** `scripts/kproof/proofs/fin9.mjs` (9 proofs; the suite is 170).
  - It was run against the unfixed API first: 1, 2, 3, 4, 5, 8 and 9 failed, and 6 and 7 passed (C5 is proof-only).
  - An integration-handler "no write" check uses the row's `xmin`, not `UpdatedAtUtc` - `UpdatedAtUtc` was observed to stay null on a
    system draft even after an edit and an approval.

### CSV-1 (CSV format, sponsorship list totals)

- **The CSV format is `CsvFormat.Cell`'s, by type:** `DateOnly` → `yyyy-MM-dd`; `DateTime` / `DateTimeOffset` → the
  organisation's local time `yyyy-MM-dd HH:mm` through `OrganizationCalendar.ToLocalTime` (a `DateTime` is an instant:
  `Utc` or `Unspecified` is read as UTC); `bool` → «نعم» / «لا»; numbers invariant; the formula guard unchanged. A writer
  passes only UTC stamps as `DateTime` (today: the register's five `*AtUtc`, the R1 timeline's `AtUtc`); a local
  wall-clock value is formatted explicitly before `Row`.
- **Enums are the writer's job** (BuildingBlocks.Web cannot see a module's enums): Finance maps every value through
  `FinanceEnumLabels.Ar<TEnum>(name)`, Kitchen through `KitchenCsvLabels` (statuses, estimate source, timeline kind,
  purpose, document kind). The words are copied from the web's registry - **an Arabic label change updates both repos**.
  JSON is unchanged: contracts keep the enum names.
- **The R1 CSV is no longer byte-identical to F8's** (the F8 note above): its enum cells are Arabic and its timeline time
  is local («الوقت», was «الوقت (UTC)» with ISO `O`). Numbers, text and the guard are unchanged.
- **`SponsorshipPage.Totals` (`SponsorshipListTotals`)** is computed over the whole filter before paging, from the same
  per-row `SponsorshipTotalsCalculator` figures (no extra query). `OverdueCount` counts sponsorships with an overdue
  installment (the web tile), not installments.

### API-POLISH (R1 system notes, MealBatch.NotFound, CRLF attributes)

- **System-written text is stored as a key and mapped on read.** The production order status notes (`created`,
  `materials in`, `released`, `purchase requested`, `request rejected`, `re-requested`, `purchase order cancelled`,
  `purchase received - nothing to request`, `top-up {number}`, and the SE-A2 migration's `migrated`) and the untracked
  batch `(none)` reach the R1 JSON and CSV in Arabic through ONE table, `Kitchen.Infrastructure/Endpoints/KitchenSystemNotes`,
  applied by `ProductionReportBuilder`. Stored rows are never updated (BR-007, and the history table is insert-only), and
  new writes keep the literals: `migrated` and `(none)` are compared in their stored form (the builder's
  incomplete-timeline test; Inventory's index filters, `BatchResolver`, the web). **A new system note written anywhere in
  Kitchen gets a row there**, or `csv1` proof 7 (every stored note kind, psql) fails. Twin: the web's
  `reports-production/report-format.ts` (`arabicNote`, `batchLabel`). Out of R1 and still English:
  `MaterialsIssuedToKitchenHandler`'s delivery notes and `Seasons.CloseNotes = 'migrated'`.
- **The resx rule has a committed check:** `node scripts/kproof/check-resx.mjs [Module...]` (default Finance, Kitchen;
  a `$"..."` description is exempt, the LEAVE-2 convention; exit 1 on a missing code). At API-POLISH: Finance 84 codes,
  Kitchen 90 (2 exempt), 0 missing.
- **`.gitattributes` checks out `*.cs`, `*.csproj`, `*.slnx`, `*.props`, `*.resx` with CRLF on every platform** (the index
  still stores LF), so a Linux checkout passes `dotnet format --verify-no-changes` with no conversion step. A file a tool
  writes with LF (the Write tool) is still LF in the working tree until git writes it: `git add` it, delete it, then
  `git checkout -- <file>` - or run `dotnet format` before the verify, as before.

## API review fixes (RV0-RV6)

**Inputs:**
- `docs/API-BUSINESS-CODE-REVIEW.md` and `docs/API-REVIEW-DETAILS.md`: the findings;
- `docs/API-REVIEW-FIX-EXEC-REVIEW.md`: the owner's execution notes N1-N12.

**Where it ran:** branch `api-review-fixes`, from `origin/master` @ `3e8ae30`, one commit per session. Full proofs are in PROGRESS `## RV0` … `## RV6`. Shared proof helpers are in `scripts/kproof/proofs/rvlib.mjs`.

### RV1 corrections (HR privilege and scope)

- **G6 now covers role membership and credentials, not only role-permission edits and override grants** (`Hr.Application/Features/Employees/PrivilegeGuard.cs`).
  - Assigning or removing a role needs its whole permission set to be within the actor's. The Admin system role needs `Identity.Roles.AssignPermissions` outright.
  - Resetting a password, granting access, or assigning or removing a role needs the TARGET's effective permissions to be within the actor's.
  - **N8: this applies to any more-privileged target, not only Admin.** HR can no longer reset a Storekeeper's or a kitchen user's password. The result is 403 `Employee.CannotManageMorePrivileged`.
  - An actor holding `AssignPermissions` passes every check.
  - These checks run after the route permission and the scope check (404).
- **Grant on an account that already has access returns 409 `Employee.AlreadyHasAccess`.** It used to replace the password silently without setting `MustChangePassword`. A new password goes through reset. `GrantAccess`'s documented idempotence (`Employee.cs`) no longer applies at the API.
- **`IEffectivePermissionService.GetPermissionNamesAsync(employeeId)`** gives another employee's effective set for that check.
  - The caller must have scope-checked the employee first.
  - It reads no watched set, so it needs no pragma.
  - The existing `GetEffectivePermissionsAsync` (own token) is unchanged.
- **`IsScopeLimitedFor` (N7):** a permission is scope-limited when its granting roles minus `Employee` are empty or exactly `{Manager}`, and the caller has no direct override grant.
  - The Employee role is not an elevated grant. `{Employee}` and `{Manager, Employee}` used to be org-wide; they are now limited.
  - A permission no role grants (held only by implication from an override) stays not limited, as before.
- **Cancelling someone else's leave needs `HR.Leaves.Approve`**, both the permission and the `ApplyScope` key. `HR.Leaves.Cancel` (held by every employee for their own Pending requests) no longer widens it. No Approve gives the same 404 as out of scope.
- **G1 runs on deny expansion, not an exact string.**
  - `PermissionEvaluator.DenialRemoves(denies, permission, registry)` decides whether a deny (single or batch) removes `AssignPermissions`.
  - `AccessRails` subtracts a holder whose live deny on any permission in `PermissionEvaluator.DenialsThatRemove(permission)` removes it. So a deny of `Identity.Roles.View` counts.
  - Every `AccessRails` method now takes the `IPermissionRegistry`.
- **N6: the security stamp is bumped only when rights are REMOVED** (`Features/Employees/SecurityStampBump.cs`). That covers:
  - RemoveRole;
  - SetRolePermissions with a non-empty removed set (every member);
  - Deny;
  - Reset of a live grant;
  - a Batch that denies, or resets a live grant.

  Additions never bump; they take effect at the next refresh (≤ 15 min). If the actor is a member of an edited role, their own session ends too, which is expected. An employee with a null stamp (never granted access) is skipped, so the B1.1-1 "access not granted" check stays true.
- **Leave decisions are serialised.**
  - `LeaveRequest` has an `xmin` row version, so a concurrent loser gets 409.
  - `ApproveLeave` takes `AdvisoryLock` on `LeaveEmployeeLock.KeyFor(employeeId)` (tag `0x4C56`) after reading the request and before the cap re-check.
  - Create does not take it: approval re-checks every cap.
- **Leave `Kind` and `Status` are range-checked** by `EnumInput.TryParseDefined` in every HR validator/handler, and by CHECKs `ck_leave_requests_kind` / `ck_leave_requests_status` (migration `RV1LeaveConcurrencyAndChecks`).

### RV2 corrections (platform reliability)

- **The outbox records a poison row instead of stopping on it (X-H1).**
  - Type resolution and deserialization run inside `ProcessOneAsync`'s `try`.
  - The sweep catches per message.
  - **This changes K0's "never rename an event" from "it stalls everything" to "it fails that one row forever":** the rule still stands, the blast radius is smaller.
  - Operator procedure for such a row: PROGRESS RV2.
- **Backoff (X-M1):** `OutboxMessage.NextAttemptUtc`, 5 s × 2^min(attempts−1, 8), capped at 15 min. Still retries forever.
  - The column is mapped on `SharedDbContext` only. The module contexts `Ignore` it, because they only insert, where it is null.
  - **Keep it that way:** a new outbox column that the modules never write goes on the owner only, or every module needs a migration.
- **A domain-event cascade still pending after 10 rounds throws (X-M2)**, so the command rolls back. It no longer commits half-done.
- **Set-based writes on `IAuditable` entities are an enumerated list in `SharedKernel/IAuditable.cs` (X-M3).** A new one goes on that list with its trail, or is rewritten as tracked updates.
- **Rate limits (X-M4):**
  - `hr-login` 10/min/IP;
  - `hr-refresh` 60/min/IP;
  - `hr-account` (change-password, revoke) 20/min/IP.
  - `UseForwardedHeaders` trusts loopback plus `ForwardedHeaders:KnownProxies` / `KnownNetworks`, which are empty by default.
- **Uploads (X-L1/L2/L3):**
  - every upload goes through `FileSignatures.Matches` (the distribution proof did not);
  - the storage root has its trailing separator trimmed;
  - `TempFileSweeper` deletes `*.tmp` files older than 1 h once at startup.
- **`/health` is liveness, `/health/ready` checks the database (X-L8).** Point a load balancer or deploy check at `/health/ready`.
- **Proof-runner rule (RV1/RV2):** the fixture's tokens are minted once and expire after 15 minutes. A runner registered late in `run.mjs` calls `rvlib.refreshTokens(f)` first.

### RV3 corrections (Inventory integrity)

- **A kitchen-store permission stands in for an inventory one only on the KITCHEN side of a kitchen store (INV-F3).**
  - A handler whose route is `RequireAnyPermission(Inventory.X, Kitchen.Store.Operate)` calls `WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, ctx, currentUser, warehouseId, Inventory.X, ct)`. A main warehouse or the inventory side then needs `Inventory.X` itself (403 `Warehouse.InventoryPermissionRequired`).
  - **Recorded order exception:** scope (404) before this permission (403), because the permission depends on the warehouse type.
  - **A new route gated that way must pass its inventory permission.**
- **A distribution with returns against it is never cancelled (INV-F1).**
  - A return is confirmed only against a Confirmed source.
  - The cap is per (product, batch) of that source.
  - Cancel and return-confirm both lock the distribution row first (INV-F8).
- **Drafts are discarded by status (INV-F6, BR-007):**
  - Distribution and return cancel accept a Draft.
  - Adjustments have `PUT …/cancel` (`AdjustmentStatus.Cancelled`, gated like editing).
- **FR-UOM-002 has one rule, `Products/QuantityRules.IsAllowedAsync`, on every write path:**
  - receipt, distribution and kitchen issue (inline, older);
  - transfer line and receive, return, adjustment, PO line (RV3).
- **A product's unit is fixed once it has a batch;** a unit's fractions can't be turned off while one of its products has one (INV-F2).
- **An untagged distribution line is attached to the beneficiary's Active need at confirm (INV-F4).** `IBeneficiaryNeedReader.GetActiveForBeneficiaryAsync` is new Contracts growth.
- **Need lock order (N12): need lock (`BeneficiaryNeedLock`) → (beneficiary, product) lock (`NeedPairLock`, taken inside `HasOverlapAsync`).** Nothing takes them the other way round.
- **BR-007 exceptions, recorded:**
  - `RemoveWarehouseKeeper` hard-deletes the assignment row (INV-F14);
  - `RemoveKitchenStaff` does the same (KIT-L8, RV4).

  Both are assignment rows, like override reset; the audit log keeps who and when.

### RV4 corrections (Kitchen workflow)

- **Ready reservations are respected by every stock-taking path (KIT-M1/M2).** A move that would eat another Ready order's reservation → **409 `KitchenStock.Reserved`**, never a demotion (S1). This covers:
  - Produce (free stock with this order excluded);
  - the material write-off and return confirms (in-date lots only; expired ones are never reserved);
  - a line-quantity raise on a Ready order.

  The two confirms and the line edit take the readiness lock first (they are in `check-readiness-lock.mjs`).
- **Kitchen lock order (N12): kitchen row → readiness advisory → document rows.**
  - User writes take the kitchen row `FOR SHARE` in `EnsureKitchenWritableAsync`; the season close takes it `FOR UPDATE` (`KitchenRowLock`) before its close check.
  - `check-readiness-lock.mjs` fails a handler whose kitchen row lock comes after the readiness lock.
- **A plan order produces only after release (KIT-L7, a KW correction):** a Draft order with a `PlanLineId` → 409 `Production.MaterialsNotReceived`.
- **One line per product on a material request (KIT-L4).**
- **A plan needs a line to be approved (KIT-L6).**
- **A kitchen reopens only through a season (KIT-L1).**
- **Kitchen quantities are `PrecisionScale(18, 3)`, ≤ 1e9; pledges are `(18, 2)`, ≤ 1e7 (KIT-L3).**
- **`RemoveKitchenStaff` is a recorded BR-007 exception (KIT-L8)**, like warehouse keepers.

### RV5 corrections (Finance reconciliation)

- **A bank reconciliation's adjustment is cleared by the reconciliation that made it (FIN-F1).** Its ledger rows get `ReconciliationItem`s in the approve transaction, so they are never outstanding again.
- **An approved reconciliation locks the account's opening balance and date (FIN-F2).**
  - `UpdateAccount` locks the account first.
  - It refuses with 409 `Finance.PeriodReconciled` once any reconciliation of the account is Approved.
- **Strict maker-checker blocks the preparer as well as the submitter (FIN-F3).** This applies only with `Finance.RequireDifferentApprover` on.
- **The kitchen report reports reversals (FIN-F4):**
  - `ExpenseReversed` and `FundingReversed` are attributed through the original document.
  - `Expense` and `FundingReceived` stay gross, which keeps the fund-statement identity.
- **Approval re-checks each account's fund against the document's (FIN-F5),** under the account lock: 409 `Finance.AccountFundChanged`.
- **Global lock order addition:** `UpdateAccount` takes the account row lock (`MoneyLedgerEngine.LockAccountsAsync`). It holds no other money lock, so it can't invert the document → sponsorship → installments → accounts order.

### RV6 corrections (hygiene)

- **Optional paging for bare-array lists (review decision 5; INV-F7, KIT-M3, FIN-F6).**
  - `BuildingBlocks.Pagination.PagedList<T>` is still an `IReadOnlyList<T>` (it serialises as the same JSON array) and carries `TotalCount`.
  - `OptionalPaging.ToPagedListAsync(page, pageSize)`: no `page` → the whole list, as before; a page is 0-based, `pageSize` defaults to 50, maximum 500 (`PagingRules.ApplyOptionalPagingRules`, 400 above).
  - The endpoint answers through `ListResults.Ok(list, http)`, which writes `X-Total-Count` (CORS-exposed). An object report pages only its rows and calls `ListResults.WriteTotal(rows, http)`; its totals stay whole, and a CSV export ignores the page.
  - 21 lists + the batch trace, the sponsorship report and aging. The reconciliation candidates lost their silent 2000 cap. **A new bare-array list follows the same shape**, and its ordering must end on a unique key.
- **Every error code has an entry (HR-M7, INV-F12, KIT-L5).** `check-resx.mjs` for all six modules: 0 missing; Inventory and Kitchen have no exempt codes left. See the LEAVE-2 correction for `Error.Args`.
- **Email is unique** (`IX_AspNetUsers_NormalizedEmail_Unique`, partial, migration `RV6UniqueNormalizedEmail`); `EmployeeReferenceRules` refuses it first with 409 `Employee.EmailTaken`, the 23505 catch covers a race. `RequireUniqueEmail` stays false (email is optional).
- **Employee references are checked (HR-M6):** missing → 404, inactive → 409 (the employee's current inactive value is kept on an edit). A remaining FK race (23503) maps to 409 `Database.ReferenceNotFound` in `GlobalExceptionHandler`.
- **The four HR lifecycle integration events** (`Hr.Contracts.Events`: `EmployeeHired`, `EmployeeStatusChanged`, `EmployeeAccessGranted`, `EmployeeAccessRevoked`) go through `db.Outbox()` in the same transaction. Never rename, move or shrink them (K0). The in-module domain events with the same names are a different namespace.
- **Explain and the permission map read `GetPermissionNamesAsync`** (the evaluator, implications and denial expansion included), so they agree with the JWT.
- **Login for an account with no password (never granted access) returns `Auth.InvalidCredentials` before `AccessFailedAsync`** - such an account has no security stamp and Identity's update threw (a 500 found by proof rv6 13, pre-existing on master).
- **AMS0001 (X-L4):** `.AllowAnonymous()` on a `RouteGroupBuilder` is an error; `Map`, `MapFallback` and `MapHealthChecks` are checked; the `IEndpoint` containment is gone and `Api.csproj` carries the analyzer (the two health checks are explicitly `.AllowAnonymous()`). **AMS0002 (X-L5):** `DbContext.Set<T>()` on a watched type is matched like the `DbSet<T>` property. Still invisible: navigation reads from an unscoped root and raw SQL. Positive controls run for all three.
- **The dev Postgres is bound to 127.0.0.1:5544** and reads `POSTGRES_PASSWORD` from the environment (the throwaway dev default as the fallback).

## Finance rev. 2 (loans, simple entries, fixed assets, payroll)

**Sources:**
- specification: `docs/FINANCE-R2-PLAN.md` (D-R2-1…19), with its analysis `docs/FINANCE-R2-ANALYSIS.md` (the sheet formulas and the §3.2 table);
- execution: the approved plan with the review revisions R1–R11 (`docs/FINANCE-R2-EXEC-REVIEW.md`), the owner answers A1–A3, and decisions D-1…D-20 (PROGRESS `## FINANCE R2-L0` onward).

**Where it runs:** branch `finance-r2` from `origin/master` `c851b2b`, locally, one commit per step L0–L8, then a draft PR. The v1 rules D-FIN-1…24 and every Finance section above still apply.

### L0 disagreements (plan vs. code, confirmed at L0)

1. **No enum-range CHECK exists on any `fin` column** (R1): RV6 added them to HR only. L1 adds `CK_Funds_Kind` (1..4), `CK_TransactionCategories_AppliesTo` (0..3), `CK_TransactionCategories_Kind` (0..5), and one CHECK per new enum column.
2. **`UX_Funds_SystemKind` filters `"Kind" IN (1, 2)`** (`FundConfigurations.cs:23`). The loan fund (Kind 4) widens it to `IN (1, 2, 4)`. A system fund can't be deactivated, so this is the "one active loan fund" rule.
3. **"Restricted" is not a concept in code.** The loan fund is restricted by A2: Loan categories fit only the loan fund, and AnyFund categories still fit it. **Accepted risk (R10):** AnyFund expenses can be paid from the loan fund; the fund summary shows them on their own line, «مصروفات أخرى من صندوق القرض».
4. **Category names are unique per `(Direction, NameAr)`**, not globally, so seeding goes by `Code`. «الرواتب والأجور» did not exist (repo and dev), so it is seeded new.
5. **Reject, Cancel and reverse-create have no sponsorship hooks.** The only hooks are inside `TransactionApproval.ApproveAsync`, in two slots: before the account lock, and after `Approve`. The loan and settlement hooks use the same two slots. The loan-payout reject/cancel hooks are new.
6. **`SponsorshipScheduleBuilder` has no clamp method.** The month-end clamp is `DateOnly.AddMonths` inside `StartOf` (= Excel EDATE), and `LoanScheduleBuilder` calls `StartOf`.
7. **`ClearNeedsReview` had no caller and no endpoint.** The loan review endpoint is its first. Approval never looks at `NeedsReview`.
8. **HR exposes no department list and no headcount, and a department has no kind or kitchen flag.** `IEmployeeDirectory` gains `GetDepartmentHeadcountsAsync`, implemented by its one implementer, `EmployeeDirectory` (R11). The kitchen fund is the payroll prefill default when the department name contains «مطبخ» (D-11).
9. **The settings reader has no decimal or date accessor, and `Setting` refuses a blank value.** A null `OpeningBalancesUntil` is stored as `(none)` (D-2).
10. **The Finance role seeder lives in `Hr.Infrastructure`** (`FinanceRoleSeeder.cs`), and the V2 step goes there.
11. **`fin9.mjs` already exists** (FIN-FIX-1). The new runners are fin10–fin14, and the v1 re-run is fin1–fin9 + rv5 + csv1.
12. **Finance had no lock-order check.** The finance rule block is added to `scripts/kproof/check-readiness-lock.mjs`.
13. **The plan's "grace 5 → 0 changes loans 1/5/8" is wrong.** At 2026-10-04 only loan 3 flips to متأخر, and loan 8's late count goes 3→4.
14. **The clock can't be fixed for the LoanMath proof.** JWT issuing uses the same `TimeProvider`. The proof uses an independent JS mirror (`scripts/kproof/proofs/loanmath.mjs`), checked against the literal §3.2 table.

### Finance rev. 2 lock order (plan §6; enforced by `scripts/kproof/check-readiness-lock.mjs`, finance block)

| Path | Lock order |
|---|---|
| Transaction approval (`TransactionApproval.ApproveAsync`) | **document → sponsorship row → sponsorship installments (by Id) → loan row → loan installments (by Id) → settled entry → accounts (by Id)**. A document carries at most one of sponsorship, loan or settled entry (`CK_FinancialTransactions_OneLink`), so in practice it is one branch. |
| Reject / cancel of a payout | document → loan (`LoanLedger.ReturnPayoutAsync`). |
| Loan cancel (PayoutPending) | the payout document first (`TransactionLock`), then the loan — never the loan before a document. |
| Concurrent approval, payout request | loan only. |
| Entry approval (L5) | entry → loan (an E5 write-off) → nothing else. |
| Asset writes (L6) | the asset advisory key (`AssetLock`, tag 0x4144 "AD") first, taken by the depreciation run, its undo, a core edit, dispose, restore and remove → then the asset row. No money lock is ever taken on this path, so it can't meet the document → accounts chain. |
| Payroll post / reverse (L7) | posting row → its documents (by Id) → its E7 entries. |

The checker ranks payroll 0, document 1, sponsorship 2, entry 3, loan 4 and accounts 5. Every Finance handler must take its locks in rising rank. `TransactionApproval.cs` must keep exactly the text order document → sponsorship → loan → entry → accounts. `--finance-root=<dir>` runs it on a copy (the positive control in `fin10` 0).

**`LoanLedger` is the one place for loan money:** `LockAsync`, `CheckApproval`, `PlanCollection`, `ApplyPayout`, `ApplyCollection`, `UnallocateAsync` (+ the re-pack), `CancelPayout`, `ReturnPayoutAsync`, and since R2-FIX-1 `LayOpening`, `OpeningLockedAsync`, `ClearOpeningAsync`. Never change `PaidAmount`, `CollectedAmount` or `LoanAllocations` anywhere else (the one other writer is `LoanRepackSeeder`, through the same `LoanRepack` rule). `fin_loan_check.sql` (0 rows) guards it.

### Finance rev. 2 corrections (L1-L8)

- **One writer per rev. 2 money state:**
  - `LoanLedger` writes `CollectedAmount`, `PaidAmount`, `LoanAllocations` and the schedule;
  - `SettlementRules` + `TransactionApproval` (under `EntryLock`) write an entry's `OpenAmount`;
  - `AssetDepreciationCalculator` + `RunDepreciationHandler` write `AssetDepreciation`;
  - `PostPayrollHandler`/`ReversePayrollHandler` write a sheet's documents and owed entries.

  Never change these anywhere else. **No rev. 2 path writes `MoneyLedger` except through ordinary documents** (payout, collection, settlement, net pay) and `TransactionApproval`.
- **Manual documents can't use system categories** (D-1, R8). A category of Kind 1/2/5 (loan payout, loan repayment, settlement) on an income/expense with no `LoanId`/`SettlesEntryId`/`PayrollPostingId` → 409 `Finance.SystemCategory`. E3 Retype refuses a reserved or system category on either side. `TransactionRules.UsesSystemPath(doc)` is the one test.
- **LoanMath is the sheet**, and the JS mirror (`scripts/kproof/proofs/loanmath.mjs`) is its independent check:
  - EDATE clamp through `SponsorshipScheduleBuilder.StartOf`;
  - DATEDIF "m";
  - Q by amount.

  A change to either must keep fin11 1 (API = mirror = the literal §3.2 table at 2026-10-04/05) green. The display status is computed, never stored.
- **A loan write-off always needs a different approver** (A3). Its approval re-checks "no pending collection" and "T unchanged" (`Loan.WriteOffStale`). Reversing it (a mirror entry) puts the loan back to Active.
- **Depreciation only for completed months** (R6, `Asset.MonthNotClosed`). The run, its undo and every single-asset write take `AssetLock` first. Restore is refused once a later month has been run (D-34).
- **R5:** an expense an active asset is built on can't be reversed (`Asset.PurchaseLinked`); remove the asset first (`DELETE /assets/{id}`, only with no depreciation). `Finance.Assets.MinValue` applies to all three sources.
- **Payroll** (A1, R2, R3):
  - `{accounts:[{fundId, accountId}]}`, exactly one active account per paying fund;
  - documents and owed entries dated on the posting day;
  - a reconciled fund or an account that can't pay → 409 `Finance.PeriodReconciled` / `Finance.InsufficientBalance`, with `Extensions.fundId`/`fundNameAr` (D-44), and nothing created;
  - reverse refused only for an Approved net-pay document with no approved reversal, or a settled owed entry.

  `IEmployeeDirectory.GetDepartmentHeadcountsAsync` is the only HR read, and it returns counts only (SR-8.5).
- **Position report** (`GET /api/finance/reports/position?asOf`, D-15): cash, loans, asset book value, owed to us and we owe, all as of the date, each counted until its own reversal's date. Today's figures equal the live columns (`Balance`, `NetDue − Collected − WrittenOff`, book value, `OpenAmount`) — fin14 10 proves it against psql.
- **Accepted risk (R10):** AnyFund expense categories still fit the loan fund (A2), so an ordinary expense can be paid from it. The loan fund summary shows such expenses on their own line, «مصروفات أخرى من صندوق القرض». Not prevented; recorded.
- **L0 correction:** the L0 table said `docs/FINANCE-TABLES.md` and `docs/FINANCE-ERD.md` were absent. They existed (v1, F9). L8 appended the rev. 2 cards (sections E-I) and ERD §7 (generated from `pg_catalog`) instead of creating new files.
- **Proof runners:** fin10 (setup + lifecycle), fin11 (collections, the §3.2 table, R4, R9), fin12 (entries, write-off), fin13 (assets), fin14 (payroll + position), fin15 (R2-FIX-1). Each tags its data. Payroll takes a free (year, month) slot in 2090-2099. The v1 re-run is fin1-fin9 + rv5 + csv1.

### Finance R2-FIX-1 (opening loans, re-pack, entry places, web reads)

Branch `finance-r2-fix1` (from `finance-r2`), one commit, migration `FinanceR2b` (3 columns + `OpeningAsOfDate` + 2 CHECKs, no table). Owner choices: I-1 = A (opening loans), G4 = the quick dialog (no batch endpoint).

- **Opening loans «قرض قائم» (I-1, `POST /api/finance/loans/opening`, `PUT /loans/{id}/opening`, Loans.Setup).** A loan that existed before go-live is entered once with `collectedToDate` (0 ≤ x < NetDue, 400 `Loan.OpeningAmountInvalid`) and `asOfDate` (≤ today, ≥ the execution date, 400 `Loan.OpeningDateInvalid`):
  - `IsOpeningBalance`, `OpeningAsOfDate` (CHECK: set together); created **Active**, no payout document, no `MoneyLedger` row;
  - the schedule from the execution date, the collected-so-far laid oldest first as **opening allocations** (`TransactionId` null, `IsOpening`; CHECK `"IsOpening" = ("TransactionId" IS NULL)`);
  - concurrent (D-R2-6) → AwaitingApproval with the schedule already laid; `POST /loans/{id}/approve` moves it **straight to Active**; `POST /loans/{id}/cancel` is its rejection (B1);
  - edit and cancel only while no document touches it - any non-opening allocation row, a not rejected/cancelled Income, or an E5 Draft/Pending/Approved → 409 `Loan.OpeningLocked` (read after the loan lock, B5);
  - from then on its collections, write-off and reversals are ordinary documents.
- **BR-007 exception, recorded:** `LoanLedger.ClearOpeningAsync` hard-deletes an opening loan's installments and opening allocations on its cancel / before an edit's re-lay (nothing but the opening figures ever touched them; the loan row, its cancel reason and the audit log keep the history) - the `CancelPayout` shape.
- **Re-pack (I-2):** after a collection reversal's un-allocation, `LoanRepack` re-lays the live allocations oldest first - opening first, then each collection by `ApprovedAtUtc`, `Number`. **Re-pack = reverse + re-insert, marked with the reversal that caused it** (`ReversedByTransactionId` = that collection reversal, opening rows included); an unchanged layout (the newest collection reversed) writes nothing. Installments are always a filled prefix (`fin_loan_check.sql` «prefix»). `LoanRepackSeeder` repairs a pre-fix hole once at startup with the same rule, marked with the loan's latest approved collection reversal (a correction, not a deletion).
- **Every `LoanAllocations` reader uses live rows** (`NOT IsReversed`) - the statement's `installmentNo`, A-3, `LoanBalances.OpeningAsync`, `LockAsync`, the loan check; the two exceptions read all rows on purpose (`OpeningLockedAsync`: any document row ever; `ClearOpeningAsync`: the rows it removes).
- **Outstanding (B2/B3):** `LoanBalances.OutstandingAsync` = payouts at NetDue + the opening loans from their `OpeningAsOfDate` (NetDue − their opening allocations) − collections − write-offs, as of the date. The part from opening loans is shown on its own: `PositionFundRow.OpeningLoans` / `LoanFundSummary.OpeningLoans` «قروض قائمة عند البدء».
- **Entry places (I-3):** E4/E6 refuse a user-chosen `Assets` or `Loans` place - 400 `Entry.SystemPlaceNotAllowed` «… استخدم «أصل — رصيد افتتاحي» أو «قرض قائم»» (the error carries one message per code, so a per-call key on `Entry.InvalidPlaces` was not possible). `Loans` stays only the system from-place of the loan write-off.
- **A payout reversal waits for pending collections (I-4):** 409 `Loan.HasPendingCollections` at reverse-create (`ReversalRules`) and at its approval (`CheckApproval`, count read after the loan lock).
- **Coverage wording (I-5):** `CoverageLine.PaidBefore`; a line completing an installment already partly paid reads «باقي القسط 5 (600)», a partial one «600 من القسط 5», a full fresh one «القسط 5 كاملًا».
- **Web reads:** A-1 loan/settlement/payroll links on `TransactionSummary`/`TransactionDetail` (one set query, none when the page has no loan); A-2 `GET /loans/pending` (+ `/count`), sections by permission, own items shown with `canApprove` false; A-3 `GET /loans/collections`; A-4 `GET /assets/purchase-candidates`; A-5 `GET /payroll/{id}/accounts` (available = balance − `PendingOutflowAsync`).
- **AMS0002 pragma, listed:** `LoanRepackSeeder.SeedAsync` (system-authored startup repair across every fund, the `FinanceSeeder` shape).

### Finance R2-FIX-2 (collection date, write-off reversal order, seeder log, labels, cloud scripts)

Branch `finance-r2-fix2` from master `75175f1`, one commit, no migration. Full proofs in PROGRESS `## FINANCE R2-FIX-2`.

- **A collection of an opening loan is never dated before its `OpeningAsOfDate` (F-2):** 400 `Loan.CollectionBeforeOpening`
  (Args = the as-of date). One rule, `LoanCollectionRules.BeforeOpening(loan, date)`, used by the preview (`check`), the
  record and the approval re-check (`LoanLedger.CheckApproval`, Income).
- **Reversing a collection of a WrittenOff loan → 409 `Loan.ReverseWriteOffFirst`** (F-3), at create (`ReversalRules`) and at
  approval (`CheckApproval`); every other non-Active/Paid status keeps `Loan.NotActive`.
- **`LoanRepackSeeder` logs (F-4):** a Warning per repair (loan number, rows, cause reversal number) and per skipped hole, and
  one Information summary per boot. The first boot on an existing rev. 2 DB follows `docs/FINANCE-DEPLOY.md` (dump, check,
  boot, read the log, check).
- **One collection check code set (F-5):** the A-3 register's `check` is the preview's `Ok` / `AmountDiffers`.
- **String-code labels (F-6):** `FinanceEnumLabels.Code(group, code)` (groups in `FinanceEnumLabels.Groups`) holds the web's
  words for the installment state, the payment check, `NoFunding` and the payroll document kind - twins of web
  `enum-labels.ts`. No route or CSV writes these codes yet; a future output maps them there.
- **`/api/finance/lookups/employees` also admits `Finance.Assets.Manage`** (F-1; the asset custodian picker).
- **Cloud scripts:** `cloud-setup.sh` restarts an API older than the build (E-2; the pidfile, else the :5280 listener); cloud
  init links the 17 `pg_dump`/`pg_restore` into `/usr/local/bin` (E-3); `scripts/format-check.sh` is the format gate on a CRLF
  copy of the tracked AND untracked files, run by `ams-verify` (E-4); `cloud-common.sh` and the kproof `lib.mjs` default
  `PGPASSWORD` and `AMS_API_LOG` when unset (E-5).

### Loan delivery (LOAN-DELIVERY-API)

Review `docs/LOAN-DELIVERY-REVIEW.md` rev. 2.1 (W-1/W-2/W-3/W-5) with plan-review corrections C-1…C-7. Proofs in PROGRESS
`## LOAN-DELIVERY-API`; web contract `docs/LOAN-READINESS-CONTRACT.md`; owner guide `docs/LOANS-START-AR.md`.

- **`GET /api/finance/loans/readiness` (`Finance.Loans.View`, read-only) is the one place the web learns why the loan
  screens are empty.** `loanFundId` is null when the fund is missing or inactive (then `inScope` is false - the web must say
  «صندوق القرض الحسن غير مفعّل», not "no access"); `inScope` is `FundScopeGuard`'s rule; `activeAccounts`,
  `availableBalance` (Σ) and `largestAccountAvailable` (max) are over the loan fund's active accounts, each balance −
  `TransactionRules.PendingOutflowAsync` - 0 / null / null when not in scope; the three setup counts are not fund-scoped.
  Never infer "no access" from an empty `/loans/lookups/accounts` again.
- **D-LD-1: `LoanFundAccountSeeder` seeds «خزينة القرض الحسن» (Cash, opening 0, `fac` number, no ledger row) only when the
  LOAN fund has no account at all, active or inactive.** No marker: accounts are never deleted (BR-007), so any account
  means the fund was set up and the seed never comes back. Runs after `FinanceSeeder`, own transaction, one log line.
- **AMS0002:** Finance non-handler list + `LoanFundAccountSeeder.SeedAsync` (one per-method pragma; system-authored startup
  seed, the `LoanRepackSeeder` shape). Positive control run.
- **`ld1.mjs`** asserts absolute values on a database named `*_fresh`, deltas elsewhere; `AMS_LD1_RESTART` (e.g.
  `bash scripts/kproof/restart-api.sh <url> <db> <log> <pidfile>`) lets proof 5 restart the API under test.
- **Cloud tooling:** `apply_migrations` strips a UTF-8 BOM (newer dotnet-ef); `cloud-setup.sh` creates the database as
  UTF8 from `template0` (the apt fallback cluster defaults to SQL_ASCII, which the ICU collation refuses).

## Production deploy (DEPLOY-API)

Runbook `docs/DEPLOY-HOSTINGER.md`; plan `docs/DEPLOY-HOSTINGER-PLAN.md`; full proofs in PROGRESS `## DEPLOY-API`.

- **Images:** `src/Api/Dockerfile` (repo-root context; non-root uid 1654, :8080, ICU + tzdata) and `deploy/migrate/`
  (psql only). CI `.github/workflows/release.yml` pushes `ghcr.io/lotfi029/ams-api` / `ams-migrate` `:<sha>` + `latest` on
  master/dispatch; a pull request builds both with `push: false`.
- **Migrations in production = `deploy/migrate/build-scripts.sh`** (the 7 idempotent scripts, `MIGRATION_CONTEXTS` order,
  via the root `dotnet-tools.json`, dotnet-ef = the EF Design version - CI checks they match). It removes only the exact
  `START TRANSACTION;`/`COMMIT;` lines (fails unless 2 × migrations), so each context is ONE transaction under
  `psql --single-transaction`. **A migration that must run outside a transaction (`CREATE INDEX CONCURRENTLY`,
  `ALTER TYPE … ADD VALUE`) breaks this** - none exists; one would need its own script.
- **The API connects as `ams_app`, never the superuser.** It owns nothing: no DDL, no TEMP. Grants live in
  `00-bootstrap.sql` (role, default privileges) and `99-grants.sql` (re-applied on every deploy). **The insert-only ledgers
  are SELECT/INSERT only for `ams_app`:** a new insert-only table (a migration with `REVOKE UPDATE, DELETE … FROM PUBLIC`)
  must be added to `99-grants.sql`, or CI (`check-ledgers.sh`) fails. Never lock a ledger `FOR UPDATE` (needs UPDATE). Any
  runtime DDL, `TRUNCATE`, `COPY`, `LISTEN/NOTIFY`, `setval` or `SET ROLE` would fail in production - grep found none.
- **Data Protection: not used** (no token generation, cookies or antiforgery). If that changes, persist keys to a volume.
- `appsettings.Production.json` holds non-secret values only. Secrets are env vars from `/opt/ams/.env`; the deploy
  scripts run compose with a clean environment, so `.env` is the only source.
- `deploy/migrate/checks/fin_*_check.sql` are copies of `scripts/kproof/sql/` (CI diffs them) - change the original, then copy.
- **The post-deploy counts live in `deploy/migrate/expect.env` (DEPLOY-FIX-1)**, shipped in the migrate image with the
  three money checks; `checks.sh` reads both from the image of the sha it checks, so a count change never needs a copy
  into `/opt/ams` (the cause of the #31/#32 and #34 deploy failures). A change to the catalog or the `fin` table count
  edits `expect.env` AND `scripts/cloud-verify.sh` - CI fails when they differ. Order per count: an `EXPECT_*`
  environment variable, then the image, then `checks.sh`'s defaults (an image built before DEPLOY-FIX-1).
- Building the API image behind a TLS-inspecting proxy (this cloud sandbox): `docker build --network host
  --build-arg HTTPS_PROXY="$HTTPS_PROXY" --secret id=extra_ca,src=<ca bundle> -f src/Api/Dockerfile .` - the CA is a
  BuildKit secret, never in a layer.

## Commands

- Build: `dotnet build Ams.Modular.slnx -warnaserror`
- Format check: `dotnet format Ams.Modular.slnx --verify-no-changes` (Linux cloud: `bash scripts/format-check.sh`, on a CRLF copy)
- Resx coverage: `node scripts/kproof/check-resx.mjs`
- Database: `docker compose up -d`

### KX corrections (FR-017 extra materials), made while building it

Run on `kitchen-extras` from master @ `1a642bd`. The specification is `docs/KITCHEN-EXTRAS-PLAN.md`; the corrections that take precedence are `docs/KITCHEN-EXTRAS-PLAN-REVIEW.md` (C1–C12) and `docs/KITCHEN-EXTRAS-EXEC-PLAN-REVIEW.md` (R1–R9). Full proofs are in PROGRESS `## KX-A0` … `## KX-A6`.

- **Charged extras are inside `EstimatedFullCost`, and inside `TotalCost` only where valued; overhead is outside both; batch
  money affects only the meal-cost endpoint** (R9 as decided at KX-A4; C4/X-D19; wording corrected at KXF-3/L7).
  - Produce writes `ProductionOrder.TotalCost` (the VALUED consumption only - receipt unit values), `ValuedQty`,
    `UnvaluedQty`, `EstimatedUnvaluedValue` and `EstimatedFullCost` (valued + the frozen estimate for the rest) from the
    non-overhead consumption only, so `MealBatch.UnitCost = TotalCost ÷ ProducedQty`.
  - `ExtrasChargedCost` and `OverheadCost` are frozen at produce, valued like `EstimatedFullCost` (actual, else the frozen
    estimate): the charged part is inside `EstimatedFullCost` (and inside `TotalCost` only for its valued rows); overhead is
    outside both and reported only.
  - Both are null on an order with no extra line (R4: read as 0, never backfilled).
  - `BatchMoneyOverride` keeps its FIX-5 meaning: it never changes `TotalCost` or `UnitCost` - batch money is read only by the
    meal-cost endpoint (and the reports that reuse its calculator).
- **The meal-cost split fields are omitted when null.** `MealCost.RecipeMaterialsCost/ExtrasChargedCost/ExtrasOverheadCost` and `ProductionReportCost`'s three are `[JsonIgnore(WhenWritingNull)]`, and null on an order with no extras, so R1 for an older order stays byte-identical (proved with `scripts/kproof/kx-r1-capture.mjs --compare`).
  - **A new money field on these contracts follows the same rule, or older reports change.**
- **An extra is a line on ONE open production order** (`ProductionExtra`, `KXR_`, `kit.kxr_number_seq`). Its meal is that
  order's meal, and its plan is the order's plan (R6: a `planId` that isn't → 409 `Extra.MealNotInProduction`). Once
  approved, it becomes an `IsExtra` `ProductionOrderLine` (`ExtraId`, `ChargeToOverhead`). Produce, FEFO, consumption and
  costing then treat it with no second engine.
- **Approval is org-wide (C1).** `Kitchen.Extras.Approve` (dangerous; FinanceManager + Admin, never KitchenManager) skips the
  staff check:
  - **writes:** `KitchenApprovalScope.EnsureKitchenApprovalScopeAsync` - the kitchen must exist; its row is taken `FOR SHARE`;
    an inactive kitchen → 409;
  - **reads:** `ApplyKitchenApprovalScope` covers every kitchen for an approver and is `ApplyKitchenScope` otherwise.

  Both are AMS0002 gates, and `ProductionExtra` is on the watched set (positive control run). Self-approval → 409
  `Extra.SelfApproval` (the extra's requester), whatever the role.
- **The seeder split (C2): extras grants come from two one-time marker steps, never a V1-V4 edit.**
  - `KitchenRoleSeeder` `Seed.KitchenRolesV5` grants KitchenManager View/Create/Cancel and Cook View, and deletes
    `Kitchen.Extras.Approve` from KitchenManager (its dynamic V1 "all Kitchen" filter grants it on a fresh DB).
  - `FinanceRoleSeeder` `Seed.FinanceRolesV3` grants FinanceManager View + Approve. It runs in the Finance seeder because
    `KitchenRoleSeeder` boots BEFORE `FinanceRoleSeeder` (`HrModule.cs`), so the role may not exist yet.

  Catalog 204; Kitchen `ExpectedCount` 53.
- **The approval limits are inventory settings (C11):** `Kitchen.ExtraApprovalLimit` (300) and `Kitchen.ExtraApprovalPercent`
  (10) in `inv.Settings`, category Kitchen, `Settings.Update`. Kitchen reads them through
  `Inventory.Contracts.IKitchenExtraSettingsReader` (no cache). An extra needs approval above the limit, above the percent
  of the order's planned material cost, or when its value is unknown (X-D2/X-D3).
- **Extra requests are their own purpose (`MaterialRequestPurpose.Extra = 5`), pointed at the extra by
  `MaterialRequest.SourceExtraId` (C3).**
  - `IX_MaterialRequests_SourcePlanId_Live` excludes purpose 5 (so one plan can carry many extras).
  - `UX_MaterialRequests_SourceExtra_Live` (SourceExtraId, SourcePurchaseOrderId, NULLS NOT DISTINCT, live statuses) is
    the inbox's idempotency backstop.
  - The extra → request pointer has no FK (the circular FK was a 500; `KXExtraRequestPointer`).
  - Shortage, TopUp, the release share split and plan-level re-request skip `IsExtra` lines and Extra requests (Q4/X-D15).
    Re-request by an Extra request's id makes a new Extra request (C6).
- **An extra's purchase is its OWN PO** (`KitchenPurchaseRequested`, `Source = "KitchenExtra"`, `PurchaseOrderSource.KitchenExtra = 4`;
  the event shape is unchanged). The order never takes that PO (X-D12). Readiness also waits while any approved extra on the
  order has an open PO.
  - **The PO inbox handlers run the extra branch FIRST** (`ExtraPurchaseInbox`):
    - received → an Extra request, idempotent per (extra, PO);
    - closed short → R3: the extra, its line and its purchase part come down by the missing quantity;
    - order not open → `SourceStatus = ReceivedAfterClose` and no request (C7);
    - cancelled → `SourceStatus = PurchaseCancelled`; the extra stays Approved and is listed in the dashboard's "needs
      action" for the kitchen to cancel or `reduce` (C5).
  - **KRF (and any later rework of `PurchaseOrderReceivedHandler` / `PurchaseOrderCancelledHandler`, readiness, TopUp or
    release) must keep these extra branches and exclusions.**
- **Ready → AwaitingMaterials (X-D12):** `ProductionOrder.ReopenForExtra` through `ChangeStatus`, bySystem, with the note
  «مادة إضافية KXR_…» (`KitchenSystemNotes` maps the `extra ` prefix). A pending extra blocks Produce (409
  `Production.ExtrasPending`, Args = the numbers); a plan with one can't be closed (`Extra.PendingOnPlan`); a season close
  lists it (`PendingExtra`).
- **Lock order (R1), every extra write: load the extra unlocked → kitchen scope gate (kitchen row `FOR SHARE`) →
  `KitchenReadinessLock` → the extra row `FOR UPDATE` (`ExtraLock`) + re-read its status → apply.** The PO inbox branches
  take the readiness lock in their handler first, then `ExtraLock`. Approve ∥ reject and approve ∥ approve: exactly one
  wins (409 `Extra.NotPending`), and the API log shows no 40P01 (kx 16).
- **BR-007 exception, recorded (C9):** an extra's order line is DELETED, never left at 0 (a 0 line fails Produce), when:
  - a cancel finds nothing issued, received or consumed and the order not Produced (otherwise 409 `Extra.AlreadyInUse`);
  - or closed short / reduce takes it to 0.

  The extra's history row records the line's last planned/actual quantities first. `reduce` (R2) needs
  `issued + kitchen part ≤ quantity < current` (409 `Extra.ReduceInvalid`, Args = the minimum). It lowers the store
  request to max(issued, new store part); a fully issued request is Closed, an empty one Cancelled (its order links
  superseded first).
- **`ProductionExtraStatusHistory` is insert-only** (copy of the order history trigger, row + truncate, no REVOKE); one writer,
  `ProductionExtraStatusHistoryHandler`, from the `ProductionExtraStatusChanged` domain event.
- **Reports (KX-A5):**
  - **one repeat rule**, `ExtraRepeats` (3+ approved extras of a material on a meal in 30 days), used by the extras report
    and `GET /api/meals/{id}` `frequentExtras`;
  - **R1** gets an `extras` section (`WhenWritingNull`), plus a CSV section;
  - **labels:** the Arabic words for extra kind, reason, charge and source status live in `KitchenCsvLabels` and were set
    there first - the web registry copies them;
  - **badge:** `GET /api/kitchen/extras/badge` is approver-scoped for pending, kitchen-scoped for needs action.
- **AMS0002 (KX):**
  - handler-class pragmas unchanged (Kitchen 4/8);
  - Kitchen non-handler list + `ExtraApplication.ApplyAsync`, `ProductionOrderNumbers.GetAsync`, `ExtraLock.LockAsync`,
    `ExtraDocuments` (four per-method: `CancelOpenRequestsAsync`, `LowerSideAsync` (KXF-1, replaced
    `LowerStoreRequestAsync`), `RemoveOrShrinkLineAsync`, `ReRequestAsync`), `ExtraPurchaseInbox` (`ReceivedAsync`,
    `CancelledAsync`), and (KXF-1) `ExtraRequests.OutstandingAsync` (one per-method pragma: reads one extra's own requests
    for reduce, cancel, re-request, the extra detail and the PO inbox - each already past the extra's kitchen scope or
    approval gate, or system-authored).

  Each runs only after its caller's kitchen scope gate (or approval gate), or is a system-authored inbox reaction.

### KXF corrections (the FR-017 implementation review), made while fixing it

Run on `kitchen-extras` from `docs/KITCHEN-EXTRAS-IMPLEMENTATION-REVIEW.md` with the fix-plan revisions F1-F10
(`docs/KITCHEN-EXTRAS-FIX-PLAN-REVIEW.md`). Owner decision: the reduce minimum = issued + kitchen part. Full proofs in
PROGRESS `## KXF-1` … `## KXF-3`.

- **An extra's requests are read from the requests, one place: `ExtraRequests.OutstandingAsync` (KXF-1, H1).** Store side
  = `SourceExtraId` = the extra and `SourcePurchaseOrderId IS NULL`; purchase side = `SourcePurchaseOrderId` set. Issued
  counts every request, any status (F3); the open remainder counts live (Draft/Submitted/PartiallyIssued) only.
  **`ProductionExtra.MaterialRequestId` is "the request raised at approval" - written once, shown on the detail, never read
  for logic**; neither the PO inbox nor a re-request moves it. Kept rather than dropped: the contract and the web read it.
- **Reduce:** minimum = issued + kitchen; maximum = below the current quantity and, after a cancelled PO, kitchen + store
  part + what the purchase side holds (F6; `Extra.ReduceInvalid` Args = minimum, maximum). Received goods are kept first,
  then the store part, then the purchase still to arrive. Both sides' live requests are lowered (`LowerSideAsync`) - never
  raised (`MaterialRequestLine.LowerRequested` throws), never below issued.
- **Re-request and the PO receipt are sized from outstanding** (M3/M4, F1): never the old request's remainder, never
  `ToPurchaseQty` without subtracting what the purchase side already holds. What the PO received beyond that is
  `ReceivedSurplusQty` on the detail (F10) - it stays in the store's stock.
- **Cancel's "already received"** is the purchase-side request history (L5), so a cleared PO pointer can't hide it.
- **An extra that goes away releases its order (KXF-2, H2):** cancel and the order-cancel cascade supersede the active links
  of EVERY request with the extra's `SourceExtraId`, Rejected and Cancelled included; a reduce does the same for a side that
  needs nothing more. A rejection nobody will re-request must never hold an order in MaterialsRejected.
- **Read the order again after the readiness lock (M1):** extra create reloads the tracked order after
  `KitchenReadinessLock` and decides `IsOpen` and the R6 plan check on it. Plan close checks pending extras after the lock
  (L1).
- **Produce waits for approved extras too (M2, F5; KXF-4 N1):** 409 `Production.ExtrasOutstanding` (the numbers in Args)
  while an Approved extra has a live request with `RequestedQty > IssuedQty`, or its PO is still open
  (`PurchaseOrderStatuses.IsOpen`, through `IPurchaseOrderDirectory`). A PurchaseCancelled extra skips only the PO condition -
  its open store request still blocks (kx 47). Checked after the readiness lock, beside `ExtrasPending`; the
  order status is not changed (a manual Draft order stays Draft).
- **The order-cancel cascade reads the order's extras unscoped (L2)** - the handler already passed
  `EnsureKitchenWritableAsync` on the order's kitchen.
- **An approver sees the extra's money on the extras endpoints (KXF-3, H3):** list, the approver inbox (list
  `?status=PendingApproval`) and detail show `estimatedValue`/`estimatedUnitValue` to `Kitchen.Costing.View` OR
  `Kitchen.Extras.Approve` (`ExtraMoney.Visible`, local to the extras reads). `CostVisibility` is unchanged, and the
  FinanceManager is NOT granted `Costing.View`. The badge leaves out the caller's own requests (L6, SoD). Approve's note is
  ≤ 500 (M5).
- **A shortage names products by Arabic name, an extra line by its `KXR_` number, recipe lines first (L3)** - Produce orders
  its lines `IsExtra` last.
- **`check-readiness-lock.mjs` also checks every Kitchen `.cs` file (L4):** a call to `ExtraLock.LockAsync(` - or to
  `ExtraDocuments.ReRequestAsync(` / `ExtraPurchaseInbox.*` - needs `KitchenReadinessLock.AcquireAsync(` earlier in the same
  member. A new extra write path that skips it fails the check.
- **One open-PO status list (KXF-4 N3):** `Inventory.Contracts.PurchaseOrderStatuses.Open` / `IsOpen` (Draft, Sent,
  PartiallyReceived). Produce, readiness, plan close, `ExtraCalculator` and the R1 money all use it - never a local copy.
- **A material request read says when it is an extra's (KXF-4 N2):** `Purpose` (`"Extra"`) and `Extra { Number, MealNameAr,
  ReasonCategory, ReasonText }` on `MaterialRequestSummary` / `MaterialRequestDetail` (Kitchen) and `OpenKitchenRequestItem`
  (`/api/inventory/kitchen-requests`), `WhenWritingNull` and set ONLY for purpose Extra - any other request's JSON has no new
  key (kx 48). One lookup, `Kitchen.Infrastructure/Extras/ExtraRequestLabels`; Inventory gets it through
  `IKitchenRequestReader`'s `MaterialRequestSnapshot` (never Kitchen's tables). `ReasonCategory` is the enum name; the web maps
  it to Arabic. AMS0002: Kitchen non-handler list + `ExtraRequestLabels.GetAsync` (one per-method pragma - the extra ids come
  from requests the caller already read in scope, or org-wide for Inventory; labels only, no money or quantities).
- **`KitchenCsvLabels` words unchanged (KXF-4 N5).**
- **Named exception to "never edit a shipped migration" (KXF-3/F2): `KXExtras.Down` only.** Its `Down` recreates
  `IX_MaterialRequests_SourcePlanId_Live` WITH `"Purpose" <> 5` - Extra requests outlive the Down and a plan may hold several
  live ones, so the pre-KX strict filter cannot be built on them (proved on a copy of `ams_kx_upgrade`: 21 such plans; the
  strict index fails «duplicated», the new Down → Up both succeed). Its `Up` is byte-identical. `KXExtraRequestPointer` is
  untouched. **`KXFExtrasFollowUp`** adds `FK_ProductionExtras_Kitchens_KitchenId` (Restrict, with an orphan guard); its
  `Down` drops only that FK.
- **"Needs action" has one definition, and a reduce resolves it (KXF-5, web exec review W1/W2).**
  `Kitchen.Infrastructure/Extras/ExtraNeedsAction` = Approved && `SourceStatus = PurchaseCancelled` &&
  `SourceResolvedAtUtc IS NULL`, narrowed by the staff kitchen scope (`ApplyKitchenScope`).
  - Its callers: `badge.needsAction`, the dashboard's `extrasPurchaseCancelled` / `extrasNeedingAction`, and the list's
    `status=needsAction`.
  - The list's approval scope is org-wide for an approver, but this filter still narrows to the staff kitchens. So its
    total equals the badge for every caller, and the FinanceManager gets 0 on both: acting on it is the kitchen's job.
  - Never re-spell the predicate elsewhere.
  - `ProductionExtra.Reduce` sets `SourceResolvedAtUtc` while `SourceStatus = PurchaseCancelled`, which is safe because
    nothing more can arrive (F6), and writes the history row «عولج إلغاء الشراء بالتخفيض». A new purchase cancellation
    clears it.
  - `SourceStatus` keeps saying `PurchaseCancelled` (history).
  - The extras report's `PurchaseCancelled` column is history too ("whatever their own status") and is unchanged.
  - Migration `KXF5ExtraSourceResolved` (a nullable column, no backfill).
- **`ProductionExtraSummary` appends `RequestedByNameAr` and `SourceResolvedAtUtc` (KXF-5, W9).** The requester name
  comes from one `IEmployeeDirectory` read per page in `ExtraSummaries.BuildAsync`, a fixed command count whatever the
  page size (kx 51). The extras roles hold no employee lookup of their own.

### KXF-6 corrections (the KXW final review's API follow-ups P4-P7), made while building it

Run on `kxf6-followups`, stacked on `kitchen-extras` (`f646be4`, KXF-5), from the review's P4-P7 with the plan-review
revisions F1-F9 (`KXF6-PLAN-REVIEW.md`). Full proofs are in PROGRESS `## KXF-6`.

- **P4 - the seeded loan-fund account's note is Arabic** (`LoanFundAccountSeeder.SeededNoteAr`; the D-LD-1 id is a code
  comment only). The seeder's idempotency never reads the note (`LoanFundAccountSeeder.cs:35`: skip once the loan fund has
  any account). The data-only migration `KXF6LoanAccountNoteAr` corrects stored rows with an UPDATE matched on the exact
  old English text (never a delete, BR-007; its SQL literals are copied, not referenced, so it never changes). Like every
  migration UPDATE it writes no `shared.audit_logs` row - a disclosed gap.
- **P5 - the extras history stores Arabic.** `ProductionExtra.CreatedNote` «أُنشئ الطلب» replaces the key `"created"`;
  older rows are mapped on read by `KitchenSystemNotes.ExtraNote` (owner decision). It is deliberately separate from
  `KitchenSystemNotes.Note`, where an order's `"created"` stays «أُنشئ» (R1, csv1 7 and the R4 baseline): one key can't
  carry two words. A new extras history note is written in Arabic; a new history read of extras uses `ExtraNote`.
- **P6 - ProblemDetails carries `"args"`** (`ResultHttpExtensions.ToProblem`): the raw `Error.Args`, appended after
  `errors`/`Extensions`, only when there are any; `detail` is unchanged. **`args` is machine data: the web never renders
  it, it only reads values it knows** (a reduce range). Some args are ids (PROGRESS KXF-6 lists them).
  `scripts/kproof/kxf6-problem-capture.mjs` is the byte-for-byte check of error payloads between builds.
- **P7 - `GET /api/inventory/kitchen-requests/{id}`**: the list's gate (`Inventory.KitchenIssues.View` or
  `Kitchen.Store.View`) and scope (org-wide, K0 disagreement 7), the list's shape through one mapping helper,
  `KitchenRequestItems.From`; any status except Draft (Draft and unknown → 404 `KitchenRequest.NotFound`).
- **Proof runner `kxf6`** (`scripts/kproof/proofs/kxf6.mjs`, 4 proofs, registered in `run.mjs`).

## BS (beneficiary and sponsorship changes)

Run on `ben-sponsor-changes` from master @ `eb767d1`. The sources:
- the specification, `BEN-SPONSOR-CHANGES-PLAN.md` (owner changes 1–10, defaults A1–A8), and `REMOVE-NAMEEN-PLAN.md`;
- the revisions that take precedence, `BS-API-PLAN-REVIEW.md` (R1–R12), `BS-A0-DECISIONS.md` and `BS-API-PLAN-V2-REVIEW.md`.

One commit per session (BS-A0…A7, A1b). Full proofs in PROGRESS `## BS-A0` … `## BS-A7`; runner `bs`.

- **Needs are removed (change #1).**
  - Gone: `ben.BeneficiaryNeeds`, `inv.DistributionItems.NeedId`, `inv.Distributions.EntitlementOverrideReason`, the
    `Inventory.NeedPeriodAnchor` setting, the routes `/api/needs*` and `/api/beneficiaries/{id}/needs`, the needs-fulfilment
    report and the entitlement guard.
  - Permissions removed: `Inventory.Needs.*` (5) and `Inventory.Distributions.OverrideEntitlement`. The one-time step
    `Seed.NeedsCleanupV1` deleted them from role claims, user claims and overrides (the FIX-5 rule for a removed permission).
  - `DistributionEntitlementOverridden` stays compiled, `[Obsolete]`, never enqueued and never renamed (K0).
  - The CLAUDE.md text above that still describes needs, entitlement, `BeneficiaryNeedLock`, `NeedPairLock` or
    `IBeneficiaryNeedReader` is history.
- **Data is Arabic-only (change #10).**
  - No table has an English name column: the 18 were dropped in A1b.
  - `PermissionDefinition.LabelEn` and `PermissionCatalogEntry.LabelEn` are gone.
  - **A new table never gets one.** `scripts/check-nameen.sh` (run by `format-check.sh`, so by CI) fails on
    `(Name|FullName|FirstName|LastName|Label)En` in `src/**` outside `Migrations/`.
  - The English `Error.Description` and the `.en.resx` file are UI language, not data, and stay.
- **R12: BR-007 has exactly two BS exceptions**:
  1. the guarded delete of an inactive, unlinked beneficiary, together with its attachments and case-type links (A4,
     `DELETE /api/beneficiaries/{id}`, `Inventory.Beneficiaries.Delete`, Admin only);
  2. removing a beneficiary attachment (A3, `Inventory.Beneficiaries.Attachments.Manage`).

  Dropping Needs and the English columns were owner-approved **schema** changes, not a licence to delete business rows.
- **A delete keeps the audit history.** Earlier `shared.audit_logs` rows about the beneficiary stay. The Delete row carries
  `old_values.deleteSnapshot` (`AuditSnapshots.AttachToDelete`, R9): the case-type and priority names, each attachment's
  title, name and size, and the probe counts (all 0). `AuditLog.Record` stays internal.
- **The probe rule:** a module that stores a beneficiary id registers a scoped `IBeneficiaryUsageProbe`
  (`Beneficiaries.Contracts`) that counts every status. Delete refuses with 409 `Beneficiary.InUse` while any probe counts
  above 0. Today there are six: sponsorships, expense payees, borrowers, distributions, returns and meal lines.
  **A new beneficiary link column without a probe makes delete unsafe.**
- **The link-guard rule:** every path that WRITES a new beneficiary link calls `BeneficiaryLinkGuard.CheckAsync`, which
  takes the shared advisory lock `BeneficiaryLinkLock`, then reads → Ok / NotFound / Inactive. Delete takes the same key
  exclusively. An unchanged link on an edit is not re-checked. The key is taken after any row lock the path already holds;
  nothing waits on the key while holding a lock the delete needs.
- **Case types and priority (A2):**
  - `ben.BeneficiaryCaseTypes` (1..10 per beneficiary) replaced `CaseTypeId`;
  - `BeneficiarySummary` carries `caseTypes[]` and `priority`;
  - `ben.BeneficiaryPriorities` is managed like case types (`Settings.View`/`Update`), deactivated and never deleted;
  - existing beneficiaries have no priority (null, never guessed).
- **The sponsorship allocation rule (BS-A9 owner decision D1, replacing BS-A5's "started periods only"):** a payment pays
  the oldest unpaid installments first (FIFO by `DueDate`, then `SeqNo`) over EVERY Open installment: the started months
  first, then the coming months (an advance payment). Only what is beyond the whole generated schedule stays plain income
  (no credit row, no flag). One place: `SponsorshipAllocator.Allocate` through `SponsorshipLedger.PlanPayment`, at approval.
  - **Allocation is bookkeeping only (D7):** the money always stays in the account; nothing is ever paid to a beneficiary
    automatically.
  - **D1b:** an **Active** open-ended sponsorship grows its schedule to absorb a leftover
    (`SponsorshipScheduleExtender.ExtendToAbsorb`). It adds up to 60 periods that haven't started and no more than the
    600-row cap, inside the approval, under the sponsorship → installments locks it already holds (no new lock), then
    plans again.
  - **P2:** a Suspended (or closed-ended) sponsorship never grows: its leftover is income, and Resume never re-applies it.
  - A payment dated after today is 400 `Finance.FutureDate`.
  - Old credit rows are history: `Unallocate` still reverses them, and no new code creates one.
  - **Amend keeps the old price on a month already paid in advance:** it re-prices only rows with `PaidAmount == 0`.
  - **A pending payment does not clear a late month:** allocation happens at approval (D-FIN-16).
- **The late rule (D1), one copy:** `SponsorshipTotalsCalculator.IsOverdue` = Open, `PeriodStart ≤ today`,
  `DueDate + grace ≤ today` and `Paid < Expected`.
  - A future month is never late, and neither is one paid in advance.
  - **Grace (D1a):** the global default is **0** (late from the first day). Migration `BSA9SponsorGraceZero` changed it from
    7 only where it was still 7. A sponsor's own `SponsorSettings` row can still give that sponsor grace.
  - **No second copy of the rule:** `OverdueInstallments.LoadAsync` prefilters on `DueDate ≤ today` and then calls
    `IsOverdue`.
- **Totals (`SponsorshipTotalsCalculator.Compute`, P1):**
  - Expected counts every row of a closed-ended sponsorship, and only the started rows of an open-ended one.
  - **Remaining** = Σ (Expected − Paid) over those same rows.
  - **Received** counts every `PaidAmount`, advance included.
  - **Advance** («مدفوع مقدمًا») = paid on this sponsorship's own rows that haven't started.
  - **CollectionRate** = `PaidToDate` (paid on rows due by today) ÷ `DueToDate`, never above 100 %.
- **Open-ended sponsorships (change #4):**
  - `EndDate` null, with `IsOpenEnded` a stored generated column.
  - `SponsorshipScheduleExtender` is the **one place** that grows a schedule:
    - to `PeriodStart ≤ today + 12 months`, called by Activate, Resume, Amend and `SponsorshipScheduleJob`;
    - plus `ExtendToAbsorb` (above).
  - The job's lock order is the payment approval's: sponsorship row → installments by Id, with no document or account lock.
  - An open-ended sponsorship never auto-completes; Amend can make one open-ended (R4), never the reverse.
  - Its totals count started periods only.
  - **M5:** the job tries each sponsorship on its own. A failure is logged with the id and counted in `LogRun`, and the run
    goes on. After any failure the next run is due within `Finance:SponsorshipScheduleJobRetryMinutes` (default 5), not the
    24 h interval.
- **The sponsorship dashboard and reports, one definition each (BS-A9 §1; plan `SPONSOR-DASHBOARD-LATE-PLAN.md`).**
  - **The status predicate (P3), `SponsorshipOwed`:**
    - required, collected and late count Open installments of **Active, Suspended and Cancelled** sponsorships, in fund
      scope. Suspended is included: its pre-suspension rows stay Open and owed (a recorded deviation from P3's "Active +
      Cancelled");
    - advance counts paid on not-started Open rows of **Active** sponsorships only.
  - **Due in a month:** Open installments with `DueDate` in that calendar month. Required = Σ Expected; collected = Σ Paid
    (advance included); remaining = the difference.
  - **Late:** `IsOverdue` over the same set. "Earlier months" means `DueDate` before the month's start.
  - **Paid out:** approved expenses whose payee beneficiary has ≥ 1 non-Draft sponsorship (any fund, any category), minus
    their approved reversals.
  - **Collected (range):** approved incomes carrying a sponsorship, minus their approved reversals.
  - Both are by document date; each reversal counts on its own date (`SponsorshipMoney`).
  - **One builder:** `SponsorDueBuilder` builds the sponsor rows. The dashboard shows the first 20 owing ones, and report R-S2
    pages them all, so the two can't disagree. Names and phones come from one `ISupplierDirectory.GetContactsAsync` call.
  - **Range:** defaults to 1 January → today; at most 120 months on both the dashboard and R-S1 (`SponsorshipRanges`, P4).
  - **The reports** live under `/api/finance/reports`:
    - `sponsorships/monthly` (R-S1; as of today, not a historical snapshot - its `note`);
    - `sponsorships/sponsors-due` (R-S2; `month` is `yyyy-MM`, from the earliest sponsorship start to the current month +
      12);
    - `sponsorships/paid-out` (R-S3);
    - `overdue-aging` (R-S4).
  - There is no API reports catalog; the web's reports hub lists them.
- **M3, the delete message:** a probe's `BeneficiaryUsage.Cancelled` is the cancelled (or rejected) share. The refusal reads
  «كفالات: 2 (منها 1 ملغاة)». A cancelled row still blocks the delete.
- **L-A, attachment upload against delete:** the upload takes the beneficiary's link key SHARED before `AttachmentLock` and
  checks the beneficiary after it, so a delete that went first gives 404. The file is moved into place by the endpoint
  after the transaction commits (`AttachmentUploadState`), never inside the handler. If the row is gone by then, the file
  is removed (P6).
- **Dates in server text are `dd/MM/yyyy`; instants are `dd/MM/yyyy HH:mm`, Cairo local time (change #9, R11).**
  - This covers CSV cells (`CsvFormat`), server-built text lines and an ISO-date argument in a ProblemDetails `detail`.
  - `args`, every JSON field, export file names (`yyyyMMdd`), markers and stored settings stay ISO.
  - A new server-built date string uses `CsvFormat.Date`.
  - The CSV-1 / API-POLISH notes above that say `yyyy-MM-dd` are history.
- **R1, release coupling:**
  - This API release removes routes and fields the current web reads.
  - It merges and deploys together with web BS-W1…W5, and BS-W0b merges no later than it.
  - Take a production `pg_dump` before deploying: it drops Needs, the English columns, `CaseTypeId` (copied first) and
    `OverpaymentPolicy`.
  - The web hand-off (catalog, full contract diff) is in PROGRESS `## BS-A7`.
- **Counts:** catalog **201**; Beneficiaries 7, Inventory 56; Admin 201, InventoryManager 74, Storekeeper 39 (`lib.mjs`
  `EXPECTED_CATALOG`/`EXPECTED_ROLE_CLAIMS`, `cloud-verify.sh`, `cloud-fresh-check.sh`).
- **`bs_snap` is dev only:** the copy of the three `ben` tables taken before the first BS migration. It is never in a
  migration and never on fresh or production; drop it on dev after the PR merges (`DROP SCHEMA bs_snap CASCADE`).

## FAM (beneficiaries become families, FAM-A0 … FAM-A4)

Run on `claude/relaxed-gates-rnwsiy` (cloud) from `docs/FAMILIES-PLAN.md` (option C) with the revisions
`docs/FAM-A0-PLAN-REVIEW.md` (R1-R8) and `docs/FAM-A0-PLAN-REVIEW-2.md` (M1-M6). One commit per session, each pushed to
the session branch only (M1). Full proofs in PROGRESS `## FAM-A0` … `## FAM-A4`; runner `fam`.

- **A family is the same row and Id as the old beneficiary** (`ben.Beneficiaries`): Inventory, Kitchen, loans and payee
  links are unchanged. Its people are `ben.FamilyMembers` (`BEN_FAM_` + 6 digits, `ben.ben_fam_number_seq`): exactly one
  active head (`UX_FamilyMembers_ActiveHead`), statuses Active / Deceased / Left (a member is never deleted for leaving).
  The beneficiary's own `NationalId` / `DateOfBirth` columns are gone - they are the head's (`FamiliesV1`).
- **One national-id rule:** `EgyptianNationalId.Normalize` (trim, Arabic-Indic and Persian digits → 0-9, strip the rest,
  empty → null) on every write; unique across ALL members of all families, whatever their status
  (`UX_FamilyMembers_NationalId`). A clash is 409 `FamilyMember.NationalIdTaken` naming the other member, relation,
  family and head; a malformed value is still only a warning. The `FamiliesV1` SQL applies the identical rule and kept
  the duplicate rule's losers' raw values in the member notes (no character lost).
- **Health fields need `Inventory.Beneficiaries.Members.Health`:** null and omitted on read, kept on write, the
  `hasDisabledMember` filter 403 without it.
- **Restructure (`Inventory.Beneficiaries.Restructure`, `Features/Restructure.cs`): head change, move/split, merge.** One
  transaction, a reason (kind + 3..500), every affected member's relation re-set relative to the new head, a
  `ben.FamilyEvents` row on every family involved. A family's old head steps down in a first save and the new one takes
  over in a second - one save would make the database see two active heads.
- **Lock order (restructure):** the families' rows `FOR UPDATE` in id order → the EXCLUSIVE `BeneficiaryLinkLock` of a
  family that becomes inactive (a merge's source) → the EXCLUSIVE `FamilyMemberLinkLock` (tag `0x464D`) of every moved
  member. Every sponsorship member check takes that member key SHARED (`FamilyMemberLinkGuard`). National-id writes take
  `NationalIdLock` (tag `0x464E`).
- **A merge never deletes the source:** inactive, `MergedIntoId` set, its history stays on it; it can't be reactivated
  (409 `Family.MergedCannotActivate`), restructured again (`Family.AlreadyMerged`) or deleted (`Beneficiary.InUse` «دمج
  أسر», either side). **Blockers** (`IFamilyRestructureBlockerProbe`, one per module, scoped): Finance `openLoan` (loan
  status Draft through Active, by the borrower's `BeneficiaryId`) → 409 `Family.MergeOpenLoan` (and a head can't move
  out: `Family.MemberHasOpenLoan`) and `pendingPayee` (Draft / PendingApproval expenses); Inventory `draftDistribution`,
  `draftReturn`; Kitchen `draftMealLine` → 409 `Family.MergePendingDocuments` with `blockers[]`. **A new module that
  stores a beneficiary id on a document that can sit in a draft adds a blocker probe**, or a merge strands it.
- **Sponsorships follow members** (`fin.Sponsorships.MemberId`, optional, no FK; set only on a Draft - the source rule).
  The events `FamilyMembersMoved` / `FamilyMerged` (`Finance.Contracts/Events`, declared by the consumer; never renamed,
  moved or shrunk - K0) are enqueued in the restructure's transaction. **One retarget rule,
  `FamilySponsorshipRetarget`** (Finance.Infrastructure): candidates locked `FOR UPDATE` in id order (the sponsorship row
  only - the global document → sponsorship → installments → accounts order holds); Applied only for Draft / Active /
  Suspended AND still on the event's source family (R3), else a Skipped row; an applied move lands on the target's
  surviving family (`IBeneficiaryDirectory.ResolveSurvivingFamilyAsync`), so an out-of-order move never ends on a merged
  family (owner-confirmed). Idempotent: the inbox, plus the unique `(SponsorshipId, SourceEventId)` history row.
- **`fin.SponsorshipEvents` is insert-only** (row + no-truncate triggers, `REVOKE` in the migration and in
  `99-grants.sql`); `SponsorshipDetail.history[]` reads it. Its Down refuses while it holds rows.
- **`ben.FamilyEvents` is insert-only too, with one exception:** its trigger lets a DELETE through only for the family
  named by the transaction-local setting `ben.family_delete`, which only `DeleteBeneficiaryHandler` sets. Only
  `REVOKE UPDATE` (not DELETE) - so it is not on `check-ledgers`' insert-only list but on its "UPDATE only" list (FAM-A5/F4).
- **BR-007 exceptions added (recorded):** (1) member DELETE (`Inventory.Beneficiaries.Delete`, Admin only - the family
  delete's gate since FAM-A5/F3; add, edit and status stay `Update`) - a non-head member that no `IFamilyMemberUsageProbe`
  counts, for a data-entry mistake only, with an audit snapshot; (2) the family delete
  (BS-A4's exception) now also removes its members and events, the snapshot listing them.
- **A member named by a live document can't die or leave (FAM-A5/F1):** `IFamilyMemberUsageProbe.LiveAsync` (Finance:
  Draft / Active / Suspended sponsorships with their numbers) through ONE check, `FamilyMemberWriter.CheckNoLiveUsageAsync`
  (member link key EXCLUSIVE first, then the probes), called by the member status change (Deceased / Left) and by the head
  change for the old head (`oldHeadStatus` Deceased / Left) → 409 `FamilyMember.HasLiveSponsorship` («كفالات نشطة: 1
  (SPN_…)», `liveUsages[]`). **A new module storing member ids implements `LiveAsync` too**, or a death leaves its document
  running.
- **A merged family is history (FAM-A5/F2):** no member is added to it and none of its remaining members returns to Active
  (409 `Family.AlreadyMerged`); their details stay editable (data correction).
- **Family create takes every national-id lock at once (FAM-A5/F5):** normalise all ids, one sorted
  `AdvisoryLock.AcquireXactAsync`, then the per-member checks - never one lock per member in request order.
- **`FamilyMember.Status` is the member's state (FAM-A5/F6);** the convention `IsActive` column is always true and never
  read (fam A1.1 asserts it).
- **`ben."FamilyEvents"` loses UPDATE (not DELETE) for `ams_app`** in `99-grants.sql`; `check-ledgers.sh` keeps a second,
  "UPDATE only" list (migrations' `REVOKE UPDATE ON … FROM PUBLIC` = the grants file's `REVOKE UPDATE ON … FROM ams_app`).
- **Finance reads a family's members only through `GET /api/finance/lookups/beneficiaries/{familyId}/members` (FAM-A6)**,
  gated `Finance.Sponsorships.Manage` alone (the sponsorship form's gate; never `Transactions.View`/`Sponsorships.View`,
  and `/api/beneficiaries/*` stays unwidened): active members only, `{id, number, fullNameAr, relationAr, isOrphan}`, no
  identity or health data, via `IBeneficiaryDirectory.GetFamilyMembersAsync` (one projection shared with
  `GetMembersAsync`). `SponsorshipSummary`/`SponsorshipDetail` append `BeneficiaryNumber`. The catalog's family labels say
  «الأسرة/الأسر»; the API sends no entity heading - the web's `enum-labels.ts` owns those.
- **Counts:** catalog **203** (Beneficiaries 9: + `Members.Health`, `Restructure`, granted once by `Seed.FamiliesV1` to
  every role holding `Inventory.Beneficiaries.Update`); Admin 203, InventoryManager 76.
- **AMS0002 (FAM):** no handler-class pragma. Non-handler lists + Finance `FinanceFamilyMemberUsageProbe.CountAsync`,
  `FinanceFamilyRestructureBlockerProbe.CountAsync`, `FamilySponsorshipRetarget.ApplyAsync` (system inbox reaction);
  Inventory `InventoryFamilyRestructureBlockerProbe.CountAsync`; Kitchen `KitchenFamilyRestructureBlockerProbe.CountAsync`
  (org-wide counts, the BS-A4 probe shape).

## FC (families: rename, case study, needs, export — FC A0 … A5, Z)

Run on `claude/zen-tesla-fhzde4` (cloud) from `docs/FAMILY-MODULE-PLAN.md`, `docs/FAMILY-FINAL-ERD.md` v4 and
`CASE-STUDY-DB-SCHEMA.md` v5, executed by `docs/FAMILY-MODULE-ONE-SESSION-PLAN.md` with the owner's review F1–F12. Full
proofs in PROGRESS `## A0` … `## A5`, `## Z`; state, decisions and deviations in `docs/RUN-STATE.md`; the release in
`docs/FAMILY-RELEASE-RUNBOOK.md` (two releases: RELEASE 1 = the rename, RELEASE 2 = the rest). Runners `fc1`, `fc2`,
`fc3`, `ex1`, `ex2`.

- **The rename (A1, `FamilyRenameV1` ×4):** the family table is `ben."Families"` (`Family`, `FamilyNumber`, `NameAr`) and
  the person table `ben."Beneficiaries"` (`Beneficiary`, `BeneficiaryNumber`). Cross-module columns renamed in place:
  `FamilyId` = the family, `BeneficiaryId` = the person, `PayeeFamilyId` on Finance documents. **The CLAUDE.md text above
  that says "beneficiary" for the family (BS, FAM) is history** — read it with this mapping. Not renamed: the events
  `FamilyMembersMoved`/`FamilyMerged` (K0 — new fields beside the old ones), the advisory tags (0x424C = family key
  `FamilyLinkLock`, 0x464D = person key), `ben."FamilyEvents"`, the sequences, stored `StoragePath`s, permission codes.
- **Routes (F3):** `/api/families/*` is canonical; people are `/api/families/{familyId}/beneficiaries[/{id}[/status|/waiting]]`.
  `/api/beneficiaries/*` and `/members` are family-only aliases for ONE release — remove them in the release after RELEASE 2.
- **Audit names (F2):** `AuditEntityNames` maps stored names on read (`Beneficiary` written before the release = the
  family when its id is the family's, `FamilyMember` = a person). Never rewrite stored audit rows.
- **One family-totals writer (F8):** `FamilyTotalsService.RecomputeAsync` — under the family key (0x424C, exclusive),
  flush first, then a fresh SUM in the caller's transaction. Every handler that changes money lines, needs, need lines,
  a person's status or membership calls it. **ERD rule 6 (Z fix):** Deceased and Left people's own lines and needs are
  kept but never counted (`fc2 2.8`).
- **Lock order:** the family key (0x424C) before any person key (0x464D) — status, delete, move, merge, head change.
  **FC-FIX-1 (H1): a restructure takes every involved family's key BEFORE the family rows `FOR UPDATE`**
  (`RestructureRules.LockFamiliesAsync`): every need/money/member writer takes the key and then updates the family row
  (the stored totals), so the reverse order deadlocked (40P01). Order: family keys (ascending) → family rows → person keys.
- **Health on every path (F4, rule 13):** a need under a sensitive root (and its lines, documents, linked money lines)
  needs `Inventory.Beneficiaries.Members.Health` — lists drop it, by-id is 404, the attachment list and download hide its
  documents, the history shows only «بيانات صحية مخفية» (`AuditEntityNames.HealthRedacted`), search / CSV / notifications
  never carry its text, the export leaves out section 5. Aggregate counts and costs stay in the family totals (D-9).
- **Needs v2 (A3):** `NeedCategories` is a tree ≤ 3 levels; the rules (target, sensitive, min age, social statuses) live on
  the root only. A line joins the open need of (family, person, root) or opens a `NED_` one, under the family key. The
  need status is derived from its lines. These are NOT the BS-era Needs (removed in BS-A1); `bsw0`/`bsw1` record that.
- **`BuildingBlocks.Documents` (A4/A5):** ONE format-neutral `DocumentModel`, two renderers (`PdfDocumentRenderer` —
  QuestPDF Community licence, `DocxDocumentRenderer` — OpenXml, Arial). Fonts (Tajawal + Inter TTF, OFL) and the Rowad logo
  are embedded resources (logo SHA-256 in PROGRESS `## A4`). QuestPDF refuses a missing glyph — use only characters the
  embedded subsets have (D-12: «[×]»/«[  ]», «•»). OpenXml elements must follow schema order (`tblPr`, `pPr`, `rPr` …);
  validate with `tools/DocxValidate`. Money text carries LRM marks (`ArabicFormat`), instants an LTR isolate.
- **Export (A4):** `GET /api/families/{id}/export?format=pdf|docx&template=dossier|form&sections=1,…,10`
  (`Inventory.Beneficiaries.Export`, the only new permission — catalog 204) and `/api/families/export/blank-form`
  (`View`); rate limit `family-export` (20/min/IP); `no-store`; RFC 5987 file name; `X-Export-Number` `EXP-yyyy-nnnnnn`;
  each export is a `ben."FamilyExports"` row (`IAuditable`, D-10). The organisation block comes from `Organization__*`.
- **Settings for the case study:** `Settings.View`/`Update` (borrowed) gate the six case lookups and the needs tree.
- **AMS0002 (FC):** no new pragma in any module.

### FC-FIX-1 corrections (the families-run review)

Run on `claude/zen-tesla-fhzde4` after Z, from the review in the plan file (H1–H4, M1–M6, lows). Proofs: runner `fcfix1`
(8 proofs, each first run against the unfixed API — all 8 failed, PROGRESS `## FC-FIX-1`).
- **A medical line's reason never leaves the line (H2, owner decision):** marking a sensitive line Waiting with
  `markBeneficiaryWaiting` / `markFamilyWaiting` writes the fixed text «انتظار بند احتياج» as the person's / family's
  reason (`ChangeNeedLineStatusHandler.SensitiveWaitingReason`); an ordinary line still copies its note. Those reasons are
  read with View alone (waiting list, person read, family list, export, history). `tools/proofs/fcfix1-h2-existing.sql`
  counts rows copied before the fix.
- **The history redacts a sensitive need's document attachment row too (H3)**, not only the need, its lines, documents and
  linked money lines.
- **The PDF never draws a glyph the embedded fonts lack (H4):** `BuildingBlocks.Documents.PdfText.Clean` drops characters
  outside Latin / Latin-1 / Latin Extended-A/B / Arabic (+ supplement, presentation forms) / General Punctuation from the
  whole model before drawing (emoji, CJK, …); `ThrowOnMissingTextGlyphs = false` is only the backstop. The DOCX keeps the
  original text. A new PDF text source goes through the model, never straight to QuestPDF.
- **A need line is added Open or Waiting (M2, amended by FC-FIX-2 R-M1 — the prototype):** Waiting gets the reason
  «غير متاح حاليًا» and the prompt's `markBeneficiaryWaiting` / `markFamilyWaiting` in the same request (one helper,
  `NeedWaiting.MarkAsync`, also used by the status change, so H2 holds); Cancelled / Fulfilled on add → 400
  `NeedLine.MustStartOpen`.
- **Accepted, not fixed (M3, owner decision — D-9 kept):** the stored totals and the `hasOpenNeeds` / `hasWaitingLines`
  filters count sensitive needs, so a non-Health reader can infer that a hidden medical need exists. Counts and costs
  include them; their text never reaches that reader.
- **A moved person's money line drops a link to a need line that stays behind (M4)** — a closed need is history on the
  old family (`FamilyMoneyLine.MoveToFamily(familyId, needLineMoves)`).
- **Declared household size 1..50 is validated (M1)** on create, edit and the restructure's new family; `FamilyCaseDataV1`
  pre-checks existing rows and stops with a named message — `tools/proofs/pre-release-2-checks.sql` before release 2.
- **`ben."FamilyExports"` is insert-only for `ams_app`** (`REVOKE UPDATE, DELETE`, on `check-ledgers`' list); its
  `Sections` records what was printed (no 5 without Health).
- **Smaller rules:** a line cancelled because its person died or left is not reopened (409 `NeedLine.BeneficiaryNotActive`);
  a sensitive need / category filter without Health answers an empty list (never 403 — the answer must not say which
  category is medical; `hasDisabledMember` keeps its FAM 403); need notes over 1000 → 400 `Need.NotesTooLong`; a line or
  need read moved between the unlocked read and the key re-takes the new family's key; the form's year is the
  organisation's local year.
- **Named exception: `FamilyCaseDataV1` and `ExportNumberSeqV1` were edited in place** (M1's pre-check, the REVOKE) —
  allowed only because release 2 had not been deployed anywhere; after a deploy a change is a new migration.
- **Recorded, not changed:** need-document metadata (title, file name, size) is visible with View on the needs tab and with
  Export in the export's attachments section — the existing attachments rule.

### FC-FIX-2 corrections (the final requirements review, domain Result, performance, quality)

Run on `claude/zen-tesla-fhzde4` after FC-FIX-1. Proofs: runner `fcfix2`; PROGRESS `## FC-FIX-2a` … `## FC-FIX-2e`;
decisions D-19 … D-21 in `docs/RUN-STATE.md`.
- **A family delete removes its case data first** (needs, lines, need documents with their attachments, income and expense
  lines, housing, research - tracked, so audited, and listed in `deleteSnapshot`): the FKs are RESTRICT (D-20), so the
  order is the rule. A person with their own needs, money lines or attachments can't be deleted (409 `FamilyMember.InUse`).
- **Reopening a closed need line moves it into the person's open need of the same root** when one exists (D-19); the old
  need keeps its other lines, or goes (with its documents) when it had only this one.
- **A need line is added Open or Waiting** (the prototype flow, reversing FC-FIX-1 M2), the waiting prompt's marks in the
  same request; the H2 fixed reason is applied in one place, `NeedWaiting.MarkAsync`.
- **`MonthlyIncome` follows the income lines** (D4): a typed value is stored only while the family has none.
- **`Beneficiaries.RegisteredOn`** (migration `FCFix2PersonRegisteredOn`, RELEASE 2): set on create, unchanged by a move.
- **Overrides H1 for this module: `Beneficiaries.Domain` never throws.** Every factory returns `Result<T>`, every mutator
  that can fail returns `Result` - argument guards included (`Errors/DomainErrors.cs`: `Domain.NameRequired`,
  `Domain.IdRequired`, `Domain.NumberRequired`, five range codes, the attachment / event / priority field codes); the five
  state checks reuse the existing codes (`NotActiveForWaiting`, `HeadMustBeReplaced`, `NewHeadInvalid`, `CategoryTooDeep`,
  `SameFamily`). A caller checks the result and returns its `Error`; `DomainResults.AddTo` stages an accepted row. The
  validators still run first, so the API's answers are unchanged. **`scripts/check-domain-throws.sh Beneficiaries`** (run
  by `format-check.sh`, so CI) fails on a `throw` or a `Throw*(` guard in the domain; `DOMAIN_THROWS_BREAK=1` is its positive
  control. ~~The other modules keep H1 until a session converts them and adds them to the script's list.~~ **DR converted
  all five others; the gate now covers all six domains (see `## DR`).**
- **Performance rules (FC-FIX-2d):** the families list reads the active head with ONE left join and the stored
  `Families.MembersCount` (kept equal to the live count by `FamilyTotalsService`); the waiting list searches, orders and
  pages in SQL; case lookups filter by parent in SQL; `RecomputeAsync` is one aggregate query (an empty SUM is normalised to
  `0`, so the totals JSON keeps its shape). `scripts/kproof/fc2-capture.mjs --compare` is the byte-for-byte check of the
  families reads between two builds (its output holds real data - write it outside the repo). `pg_trgm` and a new audit
  index were measured and not added (RUN-STATE D-22, D-23).
- **Quality rules (FC-FIX-2e):** the open test is `NeedStatuses.Open` / `IsOpen`; the health test is `currentUser.HasHealth()`;
  the seeded roots are `NeedRoots`; numbers come from `Family.Number*` / `Beneficiary.NumberSequence`; a reason minimum is
  `ReasonRules.TooShort`; a blocker code another module sets is a `FamilyRestructureBlockerCodes` constant. The error codes
  keep their pre-rename strings (`Beneficiary.*` = family, `FamilyMember.*` = person) - never rename a code.

## DR (every domain returns Result)

Run on `claude/domain-result` (stacked on `claude/zen-tesla-fhzde4`), one commit per module: DR-1 Suppliers (+ the shared
helper), DR-2 Hr, DR-3 Inventory, DR-4 Kitchen, DR-5 Finance. Full proofs in PROGRESS `## DR`. Overrides H1 everywhere.

- **No `*.Domain` throws.** Every factory returns `Result<T>`, every mutator that can fail returns `Result`, argument guards
  and state invariants included; unreachable enum arms return a domain error. **`scripts/check-domain-throws.sh`** (no
  argument = all six domains; run by `format-check.sh`, so CI) fails on a `throw` or a `Throw*(` guard; `DOMAIN_THROWS_BREAK=1`
  is its positive control.
- **Codes:** each module's `Errors/DomainErrors.cs` shares the code strings `Domain.NameRequired`, `Domain.IdRequired`,
  `Domain.NumberRequired`, `Domain.ValueRequired`, `Domain.ValueOutOfRange`, `Domain.ValueInvalid` (one resx entry each);
  a state check reuses the module's existing code (`*.InvalidTransition`, `*.NotDraft`, `Role.SystemRoleCannot*`, ...).
  `DomainErrors.Blank` is `[NotNullWhen(false)]`.
- **Callers:** a CQRS handler checks the result and returns its `Error`. A caller with no request to answer - seeders, inbox
  handlers, jobs, auth infrastructure, and Infrastructure/Application helpers whose signature has no `Result` (the ledger
  engines, `LoanLedger`, `SponsorshipLedger`, `StockTransactionWriter`, ...) - uses `ValueOrThrow()` / `ThrowIfFailed()`
  (`BuildingBlocks.Persistence.DomainResults`), which keeps the old behaviour exactly: an exception, an outbox retry or a
  failed boot. `AddTo(DbSet<T>)` stages an accepted row; `Collect()` turns many results into the first failure or every value.
- **Never pass a factory result to the untyped `DbContext.Add` / `AddRange` / `Attach`** - they are generic, so
  `db.Add(X.Create(...))` compiles with `T = Result<X>` and fails only at run time (found in DR-5). Use the typed
  `DbSet<T>.Add` / `AddTo`, or unwrap first.
- **A discarded `Result` compiles silently.** After changing a domain method to `Result`, find its statement-level callers
  (and `=>` bodies of `void` methods) - nothing else will.
- The answers did not change: families reads (95), error payloads (8) and 29 other module reads were byte-identical against
  the pre-DR build (`e1dba56`); every module's proof runners pass (see PROGRESS).

## RD2 (beneficiaries + sponsors redesign v2 - the API side, RD2-R1)

Run on `claude/ecstatic-darwin-eei3h0` from the web repo's `docs/BEN-SPONSOR-REDESIGN-V2-PLAN.md` (rev. 3) with the owner's
revisions M1-M8 / S1-S6 (web `docs/REDESIGN-V2-RUN-STATE.md`). Full proofs in PROGRESS `## RD2-R1`; runner `rd2`.

- **Facets are sibling routes, never a list shape change (P2):** `GET /api/families/facets` and
  `GET /api/finance/sponsors/facets` take EXACTLY their list's query string and answer `{ total, facets: { group: { value:
  count } } }`. The lists stay a bare JSON array + `X-Total-Count` (RV6).
- **One binder, one filter (M3):** the families list and its facets read the URL through `FamilyQueryBinder.TryBind` and
  build their WHERE through `FamilyFilters.Apply` (`except` leaves out one group's own filter); the sponsors list and its
  facets through `SponsorQuery.TryBind` + `SponsorsList.Matches`. A new families filter goes into BOTH (the binder and
  `Apply`), never into a handler. Groups are comma lists (`status=Active,Waiting`, `priorityId=a,b`, `sponsored=yes`,
  `needs=open,waiting`, `income=negativeNet,noIncome`); the old single values still work; a malformed value is 400
  `Families.FilterInvalid` / `Sponsors.FilterInvalid`.
- **Health (M4):** without `Members.Health` the needs (`needs`, `hasOpenNeeds`, `hasWaitingLines`) and income
  (`income`) filters and facets leave out sensitive-root needs and lines and the money lines tied to them - computed
  from the rows as uncorrelated semi-joins (`FamilyFilters.NeedsPredicate`, `ApplyIncome`); with Health the stored
  totals answer. Keep them set-based: the S6b budget is p95 ≤ 300 ms with 3 filters over 2,000+ families (measured
  76 ms without Health, 32 ms with).
- **`IFamilySponsorshipReader`** (Beneficiaries.Contracts, implemented by Finance): org-wide ACTIVE-sponsorship COUNTS
  per family only (S2) - the list's `activeSponsorships` and the `sponsored` facet/filter. Never amounts, numbers or funds.
- **`GET /api/finance/sponsors`** (M2): every non-Vendor supplier through `ISupplierDirectory.ListDonorsAsync`, gated
  `RequireAnyPermission(Suppliers.View, Finance.Sponsorships.View)`. Money fields are null without
  `Finance.Sponsorships.View` (decided on the server; the `money` facet group is absent), fund-scoped otherwise, zeros for
  a sponsor with no in-scope sponsorship. `SponsorDueResult.LateSponsors` is THE late rule's sponsor set.
- `GET /api/finance/sponsors/{id}/dues` (one sponsor's open installments to the end of next month) and
  `GET /api/kitchen/sponsors/{id}/summary` (meals / last 20 orders / seasons, each part behind its own Kitchen view,
  orders and seasons through `ApplyKitchenScope`) are the sponsor profile's reads.
- **`SponsorshipSummary.ThisMonthStatus`** (None/Due/Partial/Paid/Late): one rule,
  `SponsorshipTotalsCalculator.ThisMonthStatus`, over the installments the read already loads (no extra query).
- **Default page size is 20** (`OptionalPaging.DefaultPageSize` and every endpoint default that was 50). No caller sent
  `page` without a size (M6 inventory, PROGRESS `## RD2-R1`); "no page" still returns the whole list.
- **Terms (A5):** the API's user-facing text says «المستفيد» (the household), «الفرد» (a person), «العائل» (the head):
  `ErrorMessages.resx` (ar), the relation and status labels (`FamilyLabels`), the export (`ملف المستفيد`, file
  `ملف-مستفيد-BEN_…`), the Finance CSV headers, the permission labels. Codes and data are unchanged; `.en.resx` unchanged.
- **AMS0002 (RD2):** no handler-class pragma. Finance non-handler list + `FinanceFamilySponsorshipReader` (both methods,
  org-wide counts only); Kitchen non-handler list + `KitchenSponsorReader.SponsoredSupplierIdsAsync` (org-wide supplier
  ids only).
- **Known environment gaps on a fresh cloud database (not caused by RD2):** `bs A6.1` needs an existing AwaitingMaterials
  production order (run `kw` first); `fc1 1.5`/`1.9` need rows created before the FamilyRenameV1 migration.

## SPM (sponsorships by month - the monthly model)

Run on `claude/sponsorship-monthly` from web `docs/SPONSORSHIP-MONTHLY-PLAN.md` (rev. 2) with the owner's revisions M1-M6 /
S1-S8 (web `docs/SPONSORSHIP-MONTHLY-RUN-STATE.md`). Runner `spm` (16 proofs), `scripts/spm/` (dry-run, convert-proof, dev-role).
**The CLAUDE.md text above about installments, FIFO allocation, advance credit, the late rule D1, ThisMonthStatus and the
BS-A9 dashboard is now the LEGACY (Model 1) model** - kept, read-only for converted rows.

- **Two models, one table:** `fin.Sponsorships.Model` 1 = installments (legacy), 2 = monthly. A Model-2 row fills the legacy
  NOT NULL columns (Amount = monthly, Month × 1, StartDate/EndDate from the months) so old readers never crash. Every
  legacy installment path skips or refuses Model 2 (M4): the approval hook (`sponsorship = null` for a Monthly row), the
  schedule job (Model = 1 only), the legacy payment route (409 `Sponsorship.ModelMonthly`), the draft edit; amend /
  suspend / resume / cancel / complete branch to `MonthlyLifecycle` (month-based; `?month=` / `?lastMonth=`; `/end` = complete).
- **One rules class: `Finance.Domain/Sponsorships/SponsorMonthRules`** (pure): shown month (plan §2, switch day =
  `Finance.Sponsorships.MonthSwitchDay`, 1-28, default 20), `IsActiveIn` (months + pauses), `AmountIn` (the amount history
  `fin.SponsorshipAmounts`, DV-1), remaining, `Available` = required − counted − pending (M3), `PaidCapped` (M5), the status
  pill. Never re-spell a month rule elsewhere.
- **One loader: `SponsorMonthData.LoadAsync`** (Finance.Application/Features/SponsorMonth) - a fixed number of queries
  (S7, proved by `spm 15`); every month read computes in memory from it. Never a per-sponsor query.
- **Money:** a sponsor payment is an Income with `IsSponsorPayment`, source = the sponsor, no SponsorshipId (D-2), submitted
  PendingApproval; `UsesSystemPath` includes it (the «كفالات» category) and the generic editor refuses it (409
  `Finance.SponsorPaymentLocked`, S5). A month credit (`fin.SponsorMonthCredits`, insert-only except the cancel flag - trigger
  + `REVOKE DELETE`, the "DELETE only" list of `check-ledgers.sh`) counts only while its payment is Approved with no approved
  reversal (D-3, computed on read - no approval hook); Pending while the payment waits; Void once rejected/cancelled/
  reversed. Balance = Σ counted payments − Σ counted credits; never spent automatically.
- **Need lines:** a root flagged `IsSponsorable` (root only, `CK_NeedCategories_Sponsorable`) makes its lines «بنود كفالة»
  (`ISponsorshipNeedDirectory`, Health rule on every list/count/check - M6/S8). «مكفول» = `NeedLineStatus.InProgress` (M1);
  `CheckAsync` accepts Open/Waiting/InProgress. The ONLY automatic status change is `markNeedSponsored` → the
  `SponsorshipNeedSponsored` event (Beneficiaries.Contracts.Events - never rename/move/shrink, K0) → its handler
  (Beneficiaries.Application, scanned by a second `AddModuleIntegrationEvents` call, D-25) moves Open/Waiting → InProgress
  with the note «كُفل البند عبر SPN_…» (DV-2: the trail is the line note + audit row, FamilyEvents are restructure-only).
- **Conversion `SPMMonthlyConvert` checks itself (M2)** and caps each sponsor-month at its required (M5); run
  `DB=<prod copy> scripts/spm/dry-run.sh` before deploying (validated on seed data only). Both SPM migrations' `Down()`
  refuse while Monthly rows exist - restore the pre-SPM dump.
- **Dev-only clock:** the month reads accept `?today=` (a date) / `?now=` (an instant → org-local date) in Development only (D-11).
- **AMS0002:** no handler-class pragma. Finance non-handler list: `FinanceFamilySponsorshipReader` (whole class pragma kept
  from RD2, now also `CoverageAsync` / `ActiveForFamiliesAsync` - org-wide coverage and family ids, amounts redacted by the
  Beneficiaries caller without Finance view).
- **Readers (S0 inventory):** reports R-S1..R-S4, overdue-aging, the finance dashboard overdue tile and the `fOver` badge are
  legacy-only (Model 1); `/api/finance/sponsors` adds the monthly figures for the current month; `SponsorshipSummary` appends
  `Model`, `MonthlyAmount`, `StartMonth`, `EndMonth`, `NeedLineId`, `NeedCategoryNameAr`, `ThisMonthAr` (Model 2 «هذا الشهر» =
  the sponsor's status in his own shown month).

## LR (lending & retirement «الإعارة والتكهين», L0 … Z)

Run on `claude/lending-retirement-inventory-crd699` from `docs/LENDING-RETIREMENT-PLAN.md` + `docs/LENDING-RETIREMENT-ERD.md`
with the owner's review R1-R12 (`docs/LENDING-RETIREMENT-EXEC-PLAN-REVIEW.md`, a transcription). State, decisions and proofs:
`docs/LENDING-RETIREMENT-RUN-STATE.md`; proof runner `tools/proofs/lending/run.mjs` (reuses `scripts/kproof/proofs/lib.mjs`).

- **One unit write path: `Inventory.Infrastructure/Lendings/LendableUnitWriter`.** `CreateAsync` (insert + Received /
  Registered event) and `ChangeAsync` (`FOR UPDATE` read → compare-and-set `ExecuteUpdate … WHERE Status = @old` → one
  `LendableUnitEvents` row with status / condition / warehouse before and after, R5). 0 rows → 409
  `LendableUnit.StatusChanged`. Never write `inv."LendableUnits"` anywhere else. The lock query must select `*, xmin`
  (`SELECT *` omits the system column EF maps).
- **Insert-only:** `LendableUnitEvents`, `LendingPeriodChanges` (row + TRUNCATE triggers, `inv.lending_history_immutable()`,
  REVOKE; both on `99-grants.sql`'s insert-only list).
- **D7 invariant:** a lendable product's stock row = its units in that warehouse/batch with status Available,
  UnderMaintenance or PendingRetirement (`UnitReads.CountedInStock`). Handover −1 (`LendingOut`), return +1
  (`LendingReturn`), retirement of an in-warehouse unit −1 (`Retirement`); a Lost unit leaves every warehouse with no stock
  change. Receipt cancel → units **Voided** (R4), never Retired. `tools/proofs/lending/lrlib.mjs` `invariantD7()` /
  `replayMismatches()` are the SQL checks (0 rows).
- **Due predicates, one place: `LendingDue`** (Infrastructure/Lendings). Every caller passes `OrganizationCalendar.Today`
  (R7); overdue is Fixed only; an Open loan is listed for follow-up after `Lending.OpenFollowUpDays`.
- **Lendable products are only lent (D12 + D-L13):** distribution, transfer, return, adjustment and kitchen-issue lines →
  400 `Product.IsLendable`. A lendable line on a receipt is a whole number; serials one per unit.
- **Suspended household = warning only (R3, LR-DEV-3)**, the distributions rule (`FamilyLinkGuard` refuses only Inactive).
- **BR-007 exception, recorded:** removing a Draft lending line hard-deletes it (the Draft receipt line precedent).
- **AMS0002:** watched set + `LendableUnit`, `Lending`, `LendingReturn`, `RetirementRequest` (positive control run). No
  handler-class pragma added. Inventory non-handler list + `LendableUnitWriter` (both methods), `LendableStockGap` (three
  methods, one pragma each: org-wide master-data check of one product, Products.Update), `LendingWrites.CheckUnitAsync`,
  `LendingLines.ReadAsync`, `ReturnLines.ReadAsync` - each runs only after its caller scope-checked the lending, return or
  warehouse.
- **Analyzer gotcha (recorded):** a watched-set edit that misses its anchor fails silently - after editing `ScopeAnalyzer.cs`
  always run the positive control (L1 shipped without the four names because the anchor was misspelt; fixed in L2-L5).
- **LR-FIX-1 (the two implementation reviews; `docs/LENDING-RETIREMENT-RUN-STATE.md` «LR-FIX-1»):**
  - **The lendable flag and open documents:** `SetProductLendable` locks the product row `FOR UPDATE` and refuses turning on
    while any Draft receipt / distribution / return / adjustment / kitchen issue or a Draft / Dispatched transfer holds the
    product (409 `Product.LendableOpenDocuments`, Args = the numbers). Every confirm path (distribution, transfer dispatch,
    adjustment, return, kitchen issue, receipt) takes the product rows `FOR SHARE` through `LendableStockGap.AnyLendableAsync`
    and re-checks; receipt confirm re-runs `LendableReceiptLines.Check`; receipt cancel keeps stock ≥ counted units. **A new
    document type that moves stock must join `OpenDocumentsAsync` and call `AnyLendableAsync` at confirm.**
  - **A lost line is final** (`LostUnits.ForRequestsAsync`: the return's line outcome was Lost): reject and cancel → 409
    `Retirement.LostLineFinal`; a return's request is never cancelled (`Retirement.FromReturn`). A lost, retired device comes
    back only through `POST /lendable-units/{id}/found` (Retirement.Approve; `UnitChange.Found` is the one Retired → Available /
    UnderMaintenance transition; stock +1 `LendingReturn`; event `Found` = 18; `LentUnitFound` → `FamilyEvents` kind 14).
  - **«قرض قائم»** `POST /lendings/opening` (Lending.Manage + Retirement.Approve): units created through the writer and handed
    over at once (`OpeningLoan` = 17 then `HandedOver`), `Lendings.IsOpening`, **no stock row, no ledger row**. The writer's
    compare-and-set reads the row back `FOR UPDATE`, so a new unit is saved before `ChangeAsync`.
  - **Dates:** `RegisterLendableUnits.AcquiredOn` (≤ today); a handover before today only for a historical lending.
  - **Purpose:** every read of `Lending.Purpose` goes through `LendingPurpose.Show` (hidden for a sensitive need line without
    Members.Health). A new read of the purpose must too.
  - **One warning helper:** `Beneficiaries.Application` `LendingWarnings.ForMemberAsync` (person status and head change;
    head change answers 200 `{warnings}`).
  - **Scope:** `ApplyWarehouseScope(LendableUnit, db, ctx)` - current warehouse, else the OPEN lending's, else the latest
    retirement request's (the method is a gate - per-method pragma).
  - **AMS0002 (LR-FIX-1):** no handler-class pragma. Inventory non-handler list + `LostUnits` (both methods: the caller
    passed the request's scope, or is the found handler after the warehouse write gate), `LendingDirectory` (now 11
    per-method pragmas instead of one class-wide block), `WarehouseScopeExtensions.ApplyWarehouseScope(LendableUnit)`.
  - Proof runner `tools/proofs/lending/fix1.mjs` (F1-F12; 0/12 on the unfixed API, 12/12 on the fix).
- **LR-FIX-2 (the second review; run state «LR-FIX-2»):**
  - **Every path that puts stock back checks the flag:** distribution cancel, ToSupplier return cancel and kitchen return
    receive call `AnyLendableAsync` (FOR SHARE) → 400 `Product.IsLendable`; a Pending kitchen return receipt is an open
    document for the toggle. **A new reversal or receive path must do the same.**
  - Receipt cancel: stock rows `FOR UPDATE`, one check per (product, warehouse, batch) over the summed lines.
  - «عُثر عليه»: unit through `ApplyWarehouseScope(db, ctx)` (404), product lendable (409 `LendableUnit.ProductNotLendable`).
  - **The pledge follows the purpose:** a lending on a sensitive need line has its signed pledge hidden without
    Members.Health (household list and file, lending detail, inventory file). A new read of lending attachments must too.
    A purpose equal to `LendingPurpose.Hidden` is refused by the validators.
  - AMS0002: `LendableStockGap`'s three methods carry one pragma each (was one block).
  - Proof runner `tools/proofs/lending/fix2.mjs` (G1-G7).
- **LR-FIX-3 (the final review; run state «LR-FIX-3»):** a Pending retirement request with a quantity line is an open
  document for the toggle and approval re-checks `AnyLendableAsync`; return cancel checks every moved product (both
  directions); `LendingPurpose.HiddenLinesAsync` **fails closed** - a need line the directory no longer returns is hidden.
  Proof runner `tools/proofs/lending/fix3.mjs` (H1-H4). Follow-ups F-1..F-8 in the run state.
- **Reports and proofs (Z):** RP4 `/api/inventory/lendings/reports/utilisation` and RP6 `/reports/by-donor` join RP1/2/3/5/7
  (all `Inventory.Lending.View`, warehouse-scoped, Voided left out). Proof runners: `tools/proofs/lending/run.mjs` (l2 l3 l4l5
  l6b1 l7 fix1 fix2 fix3); the Beneficiaries-only dev user `kproof.benviewer` (no role, one override) comes from
  `tools/proofs/lending/benviewer.mjs`. Run report: `docs/LENDING-RETIREMENT-RUN-REPORT.md`.

## INV2 (inventory simplification: StockEntry + StockCount)

Run on `claude/festive-mayer-tn3amq` (both repos) from `docs/INVENTORY-SIMPLIFY-PLAN.md` (D1–D10, §2 target model)
and `docs/INV2-RUN-PLAN.md` (owner amendments A1–A7, S1–S7). Run state `docs/INV2-RUN-STATE.md`, memory
`docs/INV2-CONTEXT.md`, touchpoints `docs/INV2-TOUCHPOINTS.md`, fixture `docs/INV2-FIXTURE.md`. Proofs in PROGRESS
`## INV2-*`; runner `inv2`. **Release API and web together; never merge one alone.**

- **One movement document, `StockEntry`** (Receipt / Issue / Transfer + a Purpose, plan §2.2), and **one `StockCount`**
  (counts and opening balances). The nine old documents (receipts, distributions + proof files, returns, transfers,
  adjustments, kitchen issues, kitchen return receipts) are history after S6: their tables live in `inv_legacy`
  until the owner signs off (D9); the drop is a later release step, never part of this run.
- D1 `POST stock-entries` with `submit: true` is Save & Submit in one request. D2 a transfer is one step unless the
  target warehouse has `RequireReceiving` (then InTransit → Receive). D3 a family return may link its issue; linked =
  capped per (product, batch). D4 POs and Lending keep their own screens. D5 migrated documents keep their Id and
  number. D6 bulk distribution is postponed (no Packages/BulkDistributions). D7 no approval step except the count's
  `AdjustmentApprovalThreshold` second confirmer (0 = off). D8 Donation/Purchase receipts stamp the seeded Goods
  ContributionKind. D9 old tables → `inv_legacy`, dropped only after sign-off. D10 `StockTransactions.TransactionType`
  keeps its values; the Purpose picks one (plan §2.4).
- **Never** change a quantity/product/warehouse/batch in `inv."Stock"` or `inv."StockTransactions"` to migrate; the S5
  migration's only ledger UPDATE is `SourceDocumentType`, inside one disabled-trigger window that is re-enabled in the
  same transaction.
- Permissions: S2 adds `Inventory.StockEntries.*` / `Inventory.StockCounts.*` and `Seed.InventorySimplifyGrantsV1`
  (add-only); S6's `Seed.InventorySimplifyV1` removes the old ones (the FIX-5 rule for a removed permission).
- Integration events keep their names and payloads (`StockReceived`, `MaterialsIssuedToKitchen`,
  `VendorReceiptConfirmed/Cancelled`, `PurchaseOrderReceived/Cancelled`, lending events); a property that names an
  old document id is filled with the entry id (P1).
- Corrections made while building are appended below as `### INV2-<phase> corrections`.

### INV2-S1 corrections

- **New document numbers use a dash** (`IN-000001`, `OUT-`, `TRF-`, `CNT-`; `DocumentNumbering.NextAsync(..., separator, ...)`),
  old ones an underscore, so a new number never equals an old one. An amendment is `<old>-<n>`, where n counts EVERY earlier
  amendment of the original, active or not (the unique `Number` index counts soft-deleted drafts too).
- **`StockEntries.CreatedByEmployeeId` is nullable** - a system-created kitchen return (`StockEntry.CreateBySystem`) and a
  migrated old document with no recorded creator store null; never invent an employee id.
- **The §2.2 matrix lives in two places and they must agree:** `StockEntry.ValidateHeader` and the `CK_StockEntries_*`
  CHECKs (TypePurpose, Warehouses, Party, StockSource, Links, KitchenReturnRef). A CHECK violation is a raw 23514 (500), so
  every rule must also be a domain `Result`. A PO may link Purchase or Donation (P4).
- **Idempotency backstops kept from the old tables:** `UX_StockEntries_ExternalRef_Live` (external type + id + target
  warehouse, live and not cancelled - the old `KitchenReturnReceipts (SourceReturnId, WarehouseId)` index) and
  `UX_StockEntries_TransitLoss_Live` (one live automatic Loss per transfer).
- **A kitchen return entry is received, never submitted or deleted** (`StockEntry.ReceiveOnly`).

### INV2-S2a corrections

- **A stock entry submit takes the product rows FOR SHARE and reloads every tracked `Product` before any line rule**
  (review P-2/D-1). A product checked earlier in the same request (create with `submit: true`) is otherwise a stale
  identity-map instance, and a lendable toggle in between would add stock with no units (D7).
- **Loss and InternalUse also need `StockCounts.Create`/`Submit`** (`StockEntryAccess.WriteOffPermission`, S2a-4), because
  they replace a stock decrement that needed `Adjustments.*`. The storekeeper can't write stock off.
- **Non-kitchen purposes check scope (404) before the inventory permission (403)** (review D-5), so a 403 never says that
  an out-of-scope entry exists.
- **Every open-document check that listed the old documents also lists live Draft/InTransit stock entries:**
  `OpenDocumentsAsync` (the lendable toggle), `WarehouseKitchenLink.IsLockedAsync`, PO cancel (`HasReceipts`) and PO
  close-short (`HasDraftReceipts`). A new check of that kind adds `StockEntries` too until S5 removes the old tables.
- **FluentValidation needs real member expressions.** `RuleForEach` over a `Func<T, …>` delegate compiles but throws
  "Could not infer property name" on every request (a 500). `StockEntryInput.Rules` takes `Expression<Func<…>>` and nested
  header/line validators.

### INV2-S2b corrections

- **Every state change of a stock entry locks its row first** (`StockEntryMovements.LockAsync`, `FOR UPDATE`), then reads
  it. A family return also locks its linked issue before reading the cap, which is the issue cancel's lock, so the two
  serialise.
- **A cancel reverses the entry's own non-reversal ledger rows**: a positive row is decremented (refused with
  `AlreadyMovedOn` once the goods moved on), a negative row is incremented.
- **The transit Loss is system-authored and moves nothing.** It is the one AMS0002 pragma S2b adds, on
  `StockEntryMovements.TransitLossAsync` (Inventory's non-handler list). Its caller has already passed the G5 receive gate
  on the transfer's target.


### INV2-S3 corrections

- **A count row with no counted quantity is left out at submit** (not counted ≠ counted zero); TransitLoss is never a
  hand-picked count reason (the automatic transit Loss is a stock entry, P9).
- **An opening row's supplier is checked through `ISupplierDirectory`** (`StockCount.SupplierNotFound`) before it is
  stamped onto a new batch; lendable products are never in a count's snapshot (D7: they move only through lending).
- **Draft StockCounts are open documents** for the lendable toggle (`OpenDocumentsAsync`) and the kitchen-link lock.
- A count's `AllowedActions` uses the kitchen side only when the count's warehouse is a kitchen store (zero 403).

### INV2-S4 corrections

- **Consumers read the new tables only.** Kitchen-store readers, costing (last receipt, season inventory, PO lines),
  the Beneficiaries probes, discovery, the dashboard and the 13 reports read `StockEntries`/`StockCounts`; old
  documents reach them only after S5 migrates them. Ledger rows written by entries carry
  `StockEntryLedger.SourceDocumentType` ("StockEntry"), counts "StockCount".
- **Old status words survive in contracts (P1)** through `StockEntryLedger`: Submitted → "Confirmed", InTransit →
  "Dispatched", a received transfer → "Received". A report filter accepts the old words (names or numbers, any case)
  before the entry's own; the adjustment report accepts `PhysicalCountDifference`/`DataEntryError` as aliases.
- **A transfer report date filter matches submitted transfers only** (a Draft has no dispatch date).
- **A kitchen material return** (K6b) is one system Draft Receipt/KitchenReturn entry per warehouse
  (`ExternalRefType = StockEntry.KitchenMaterialReturnRef`), idempotent on (ref, id, target warehouse); it is received
  through `stock-entries/{id}/receive`.
- **A person on a family entry must belong to the family** (`StockEntry.BeneficiaryNotInFamily`); the person usage
  probe counts entries by `BeneficiaryId` («حركات مخزون»).
- Recent activity keeps ledger rows from other sources (lending, retirement) as «مستند مخزون».

### INV2-S5 corrections

- **The old documents are history in `inv_legacy`** (15 tables, D9): receipts, distributions + proof files, returns,
  transfers, adjustments, kitchen issues, kitchen return receipts. Nothing maps them any more; never read them from new
  code. Their ids and numbers live on as `StockEntries` / `StockCounts` (same id), their proofs as `Attachments`.
  `ProductBatches`/`LendableUnits.SourceReceiptId` keep the old receipt id with no FK; `SourceEntryId` is the live pointer.
- **The migration body is two files, embedded verbatim:** `scripts/inv2/s5-up.sql` and `s5-down.sql` ↔
  `INV2_S5_MigrateDocuments`. Never edit one without the other. In production it runs inside the idempotent script's
  `DO $EF$` block (proved). `scripts/inv2/rowhash.sql` is the exact-reverse check (row hashes incl. SourceDocumentType).
- **The Down refuses once a migrated document changed** through the new API; after that, roll back by restoring the
  pre-INV2 dump (`deploy/INV2-MIGRATION.md`).
- **The Family issue's source picker reads `/stock-entries/sources` and `/available-stock`** (StockEntries.View), the old
  distribution reads ported unchanged.
- **A stock entry's creator can be null** (system entries, migrated kitchen returns and Draft transfers): the contracts
  carry `Guid?`; the web shows «—».
- **AMS0002's watched set lost the nine old type names**; `StockEntry`/`StockCount` stay.
- **Review fixes (S5):** a Cancelled old document with no ledger row was a discarded Draft - it is an inactive Draft now,
  never Cancelled; local dates are `(instant AT TIME ZONE 'Africa/Cairo')::date` (never `AT TIME ZONE 'UTC' AT TIME ZONE
  ...` on a timestamptz); `inv_legacy` is read-only for `ams_app` (`99-grants.sql`); a family's org-wide issue history is
  `GET /stock-entries/by-family/{familyId}`; returns need a reason (old rule, P4).
- **AMS0002 after S5 (Inventory):** handler-class pragmas **5** (AssignWarehouseKeeper, RemoveWarehouseKeeper,
  GetBeneficiaryAssistanceReport, GetBatchTraceabilityReport, GetFamilyIssueHistory - the last replaces
  GetBeneficiaryDistributionHistory). The non-handler list loses `ReturnableBatchResolver` and
  `WarehouseScopeExtensions.ApplySupplierFilter(StockAdjustment)` (both deleted); it gains
  `StockEntryMovements.TransitLossAsync` (S2b) and keeps `VendorReceiptEvents.ConfirmedAsync`, `PurchaseOrderReceiving`.

### INV2-S6 corrections

- **The 29 old document permissions are gone** (catalog **188**, Inventory 40). `Seed.InventorySimplifyV1` removed them from
  every table that stores a permission name, after `Seed.InventorySimplifyGrantsV1` copied each holder to the new names.
  The seeder's `InventorySimplifyMap` keeps the old strings (it is the only place they may appear).
- **Frozen role lists can change only for fresh databases:** V1/V3 now name `StockEntries.*`; a new permission or a
  removed one on an existing database always goes through a one-time marker step. Prove dev = fresh role sets.
- **A code a client already sees keeps its string** even when its class goes: `LendingLegacyCodes`
  (`Distribution.ProofContentMismatch`, `Receipt.SupplierNotFound`, `Return.QuantityMustBeInteger`) and
  `KitchenRequestErrors.NotFound` (`KitchenRequest.NotFound`).
- Counts live in `lib.mjs`, `cloud-verify.sh`, `cloud-fresh-check.sh` and `deploy/migrate/expect.env` - change all four.

### INV2-S8 / Z corrections

- **`WarehouseSummary.RequireReceiving`** is on the warehouse list (S8). The web warehouse drawer shows and toggles it (D2).
- **Create-time checks vs submit-time checks.** Submit re-checks every gate fresh, **except** the create-time checks the
  old confirms never re-ran (`CheckHeaderAsync(…, atSubmit: true)`, P4):
  - a family return's family being active;
  - a Supplier stock source's supplier being active — at submit it must only exist.

  Donation / Purchase still re-read the supplier type at submit, because the purpose decides
  `VendorReceiptConfirmed` and the Finance draft.
- **A family return never targets a kitchen store** (400 `StockEntry.FamilyReturnToKitchenStore`). A Family issue never
  leaves one either: kitchen roles read kitchen-store entries.
- **Amend** keeps a batch override only when the amending caller holds `Batches.OverrideAllocation`; otherwise the line
  goes back to FEFO.
- **Entry detail:** the kitchen side (`Store.Operate`) offers actions only when the moved warehouse is a kitchen store.
  The managed-from mode is still decided at the call.
- **The list search (`q`)** matches the number, families, donors, vendors and kitchens.
- **`Seed.InventorySimplifyV1`: a carried deny wins** over a grant (or a lapsed row) on the new name. That includes the
  grant the copy step just made from a sibling old name (P-1, the narrower reading).
- **S5 receipt-line pairing:** within (receipt, product, quantity), rows are ordered by batch number, then unit value,
  then time, on both sides. `s5-up.sql` changed after dev had migrated: dev keeps its history row (the idempotent
  script skips it); production and fresh databases get the new body. Proved on scratch copies: identical on the fixture,
  right on a synthetic tie, and Up → Down row hashes identical.
- **Rollback = the pre-INV2 dump.** The S5 Down restores inventory data only. It does not bring back the old permissions
  (the first boot removed them) or `ams_app`'s write grants on the moved-back tables.
- **Scratch copies of the dev database:** use `pg_dump | pg_restore`, never `createdb -T ams_modular` while the API is
  connected — that crashed a backend once in Z (Postgres recovered on its own).

## CAT (category tree)

Owner decisions (2026-11-11): up to 5 levels, a product on any level, a sub-category switch on every category filter.
Proofs in PROGRESS `## CAT`; runner `cat`. Release with the web CAT change.

- **The N3 "one level of nesting" rule is history.** `ProductCategory.MaxDepth = 5`; `ParentCategoryId` is the same self FK
  (no migration).
- **One place for tree arithmetic: `Inventory.Application/Features/Categories/CategoryTree`** (reads the whole table once:
  `LevelOf`, `HeightOf`, `SubtreeIds`, `PathOf`, `FilterIdsAsync`). Never walk the tree with a query per level.
- **Every tree edit takes `CategoryTree.LockKey`** (`AdvisoryLock.AcquireXactAsync`) before it reads the tree: create with a
  parent, update, activate / deactivate. A new write that changes a parent or the active flag must too.
- **Rules:** a parent must exist and be active; a move may not go into the category's own subtree (`Category.Cycle`); level
  of the parent + height of the moved subtree ≤ 5 (`Category.TooDeep`); an active category never sits under an inactive
  one (`Category.ParentInactive`, `Category.HasActiveChildren`). The parent rules run only when the parent changes, so a
  rename never fails on them.
- **A category filter takes the sub-categories with it by default:** `includeSubcategories` (default true) on the products
  list and the current-stock, low-stock, aid-value and supplier-catalogue reports, resolved once through
  `CategoryTree.FilterIdsAsync`. A new query with a `CategoryId` filter follows the same shape.
- ~~The unit of measure belongs to the product only~~ - history since UOM: a category has no unit; the product keeps an
  optional DEFAULT unit and each movement line chooses its own (see `## UOM`).

## UOM (the unit on each movement line)

Owner decisions (2026-11-11):
- the unit is chosen on each line of «حركات المخزون», not on the item form;
- a separate balance per item AND unit, with no conversion;
- existing data keeps the item's unit as its default;
- the Kitchen is unchanged: one unit per item, the default.

Proofs in PROGRESS `## UOM`; runner `uom`. Release with the web UOM change.

- **The unit lives on the batch** (`ProductBatches.UnitOfMeasureId`, NOT NULL). `Stock` and the ledger are keyed
  (product, warehouse, batch), so every balance is per (product, unit) with no change to `Stock`, `StockTransactions`,
  `StockEngine` or `BatchAllocator`. The implicit batch key is (product, supplier, value, **unit**).
- **`Products.UnitOfMeasureId` is the optional default unit** (nullable). Create may omit it; the first receipt line sets
  it (`SetDefaultUnitIfMissing`); it is fixed once the item has a batch (`Product.UnitLocked`, unchanged).
- **One place resolves a line's unit: `StockEntryRules.CheckLinesAsync`.** In order:
  1. the caller's unit (it must exist and be active);
  2. else the named batch's unit;
  3. else the item's default unit;
  4. else 400 `StockEntry.UnitRequired`.

  A named batch in another unit → 409 `StockEntry.BatchUnitMismatch`. Whole numbers follow the LINE's unit
  (`QuantityRules.IsAllowedForUnitAsync`).
- **Default-unit-only paths** (one unit per item):
  - a line on a PO-linked entry, and a Kitchen / KitchenReturn line → 400 `StockEntry.UnitMustBeDefault` in another unit;
  - a PO line on an item with no default → 409 `Product.DefaultUnitMissing`;
  - an opening loan;
  - the Kitchen's five writes: recipe add/update, request line, extras preview/create → the same code.

  Sums that compare with a minimum, or feed the Kitchen, use `StockUnits.InDefaultUnit`: `KitchenStoreStockReader`,
  `LowStockJob`, the low-stock report, the dashboard, and the kitchen-store overview's low-stock count. **A new such sum
  uses it too.**
- **FEFO is per (product, unit):**
  - `StockEntryAllocation.AllocateAsync` groups by (product, unit), and the preview takes a `unitOfMeasureId` filter;
  - a family return draws only the linked issue's batches of the line's unit;
  - a received tracked batch number in another unit → `Batch.AttributesConflict`.
- **Counts:**
  - rows are (product, batch, unit); an untracked product has one row per unit;
  - `SystemQuantityAsync` and the untracked submit lock and sum only that unit's implicit batches;
  - `StockCount.DuplicateLine` / `StockChangedSinceCount` add the unit id as their last `Args`;
  - an opening count lists only items that have a default unit.
- **Reads carry the unit id:** entry item, count item, available stock, preview, stock list, batches, current stock,
  movement, expiring, supplier history, distribution / assistance rows, batch trace. The web resolves the name.
  `GET /api/inventory/units-of-measure` also admits `StockEntries.View` and `StockCounts.View` (no new route).
- **Migration `UOM1UnitPerLine`** backfills from the product's unit and checks itself. Its `Down` refuses once an item has
  batches in another unit than its default (restore the pre-UOM dump instead). Catalog unchanged (188).

## RVF (fixes from the Beneficiaries / Sponsorships / Inventory review)

Run on `claude/festive-mayer-tn3amq` (stacked on PR #44, deviation D-1) from the review «مراجعة: المستفيدون والكفالات
والمخزون» and the RVF plan. Verdicts and deviations: `docs/RVF-RUN-STATE.md`; proofs PROGRESS `## RVF`; runner `rvf`
(28 proofs, 27 fail on the unfixed API). Two migrations: `RVFCreditCancelReason` (Finance), `RVFCountEnteredBy` (Inventory).

- **Legacy installment readers read Model 1 only.** `SponsorsList`'s active commitments and `SponsorshipOwed.Query` (R-S1..4,
  dues, the late facet, overdue-aging) filter `Model == Legacy`; a Model-2 row with an Open installment is never late or
  owed. A new installment reader filters the same way.
- **The sponsor key (`SponsorLock`, tag `0x5350`)** is taken before any read of a sponsor's balance or a month's available
  amount: record payment, «خصم من الرصيد», cancel credit, the approval of a sponsor-payment reversal, and
  `SponsorCreditTrim`. Lock order: document → sponsorship row → **sponsor key** → accounts (`check-readiness-lock.mjs`
  ranks it with the sponsorship).
- **A sponsor-payment reversal cancels the newest Balance credits** it would leave unfunded (latest month first), note
  «أُلغي بعكس الدفعة …» (`SponsorPaymentReversal`); preview `GET /api/finance/transactions/{id}/sponsor-reversal-impact`
  (Transactions.Reverse). The balance used by a write is org-wide (`OrgWideBalanceAsync`), never the caller's funds.
- **Amend down / pause / end / cancel trims over-held months** (`SponsorCreditTrim`, newest credit first) - a credit never
  stays counted against a month that no longer needs it.
- **Arrears** = Σ remaining of earlier active months (`SponsorMonthRules.Arrears`); on the month row, the dashboard
  (`Arrears`, `SponsorsWithArrears`) and the sponsors list (`LateEarlierMonths`, `TotalDue`, `IsLate`). `Status` keeps its
  current-month meaning (D-3).
- **A supplier with a live sponsorship can't become a Vendor** (`ISupplierUsageProbe`, 409 `Supplier.HasSponsorships`).
- **`/api/finance/sponsorships` takes `fundId`** (narrows within the caller's funds).
- **Need lines and other modules (`INeedLineUsageProbe`, Finance + Inventory):** a linked line can't be deleted (409
  `NeedLine.Linked`) or closed while a sponsorship / lending is live (409 `NeedLine.HasLiveUsage`). A line that becomes
  «مكفول» takes back the waiting mark it set. A reopened line's documents move with it. `/lendings/need-links` hides medical
  lines without Members.Health (one predicate, `SensitiveNeeds`). **A new module linking need lines implements the probe.**
- **Family key first:** UpdateFamily, SetFamilyActive, ChangeFamilyStatus, AddBeneficiary, UpdateBeneficiary and the housing
  / research upserts take `FamilyLinkLock` before their first write. A merge moves the source's open needs
  (`CaseDataLifecycle.MergeFamilyNeedsAsync`).
- **BR-007 hard deletes in Beneficiaries, recorded:** a need line (unlinked), a need with its last line, a need document,
  the money-list replace - plus BS-A4's two and FAM's member delete. Files are deleted after commit.
- **Inactive warehouses (`WarehouseActiveRule.EnsureActiveAsync`, 409 `Warehouse.Inactive`)** are refused as a source or
  target at stock entry submit / receive, count submit, every lending write, retirement create and PO create / header
  change - never in `WarehouseScopeGuard` (reads still work). Deactivation is refused while anything is open
  (`WarehouseKitchenLink.HasOpenItemsAsync`, 409 `Warehouse.HasOpenItems`).
- **FEFO is as of today** for every issue and transfer (`StockEntryAllocation.AsOf`), so preview and submit agree.
- **Counts:** whoever entered quantities (`StockCountItems.EnteredByEmployeeId`) can't submit over the threshold, which is
  compared per line, never one sum across units.
- **Stock entries:** a party the purpose doesn't use → 400 `StockEntry.PartyNotAllowed`; update / delete / submit lock the
  entry row first; a product not on the linked PO → 400 `StockEntry.ProductNotOnPurchaseOrder`; an unlinked family return
  is capped per (family, product, unit) by what was issued; a kitchen-return shortfall writes a Loss; a transfer into a
  kitchen store is stamped with its season.
- **AMS0002 (RVF):** no handler-class pragma. Finance non-handler list + `SponsorPaymentReversal` (both methods, one
  block), `SponsorCreditTrim.TrimAsync`, `FinanceSupplierUsageProbe`, `FinanceNeedLineUsageProbe`; Inventory non-handler
  list + `InventoryNeedLineUsageProbe`, `StockEntryRules` (the PO-lines read in the line check). Each is org-wide by design or
  runs after its caller's scope check.
- **RVF-LOW (the lows RVF left open; table in `docs/RVF-RUN-STATE.md`):**
  - **A body that doesn't match its contract is a 400** (`GlobalExceptionHandler`: `JsonException` → `Request.InvalidBody`);
    an endpoint that reads a raw `JsonElement` never turns a bad value into a 500.
  - **Scope before the sponsor key:** a sponsor-money write checks the fund scope first and only then takes `SponsorLock`,
    so a caller outside the fund never holds (or waits on) another fund's key. The monthly dashboard 404s an out-of-scope
    `fundId`.
  - **A split family gets an address** (the given one, else the source's, checked like create); a source with none and no
    address given still splits without one (D-6).
  - **`Inventory.DefaultWarehouseId` / `TransactionRetentionYears` are retired** (`SettingKeys.Unused`): not listed, update
    404, not seeded; their rows stay (BR-007).
  - **Batch trace by number is exact:** `(none)` → 400 `Batch.UntrackedNumber`, a number naming two batches → 409
    `Batch.AmbiguousNumber`.
  - **BR-007 exception, recorded:** `graceDays: null` removes a sponsor's own `SponsorSettings` row (the default applies
    again), the shape of an override reset.

## INV3 (Inventory V3: items, one stock engine, five documents)

Run on branch `inv-v3` (never merged, no PR) from `docs/INVENTORY-V3-IMPLEMENTATION-PLAN.md` (precedence: plan > `-ERD.md` >
`-WORKFLOWS.md`) with the owner's review C1–C9 and the six P0 answers. Proofs in PROGRESS `## INV3` … `## INV3-P7`; runner
`node scripts/kproof/inv3/run.mjs [masters engine docs lending reports]`; the empty-database run is
`bash scripts/inv3/fresh-acceptance.sh`. **Release gates: API V3 and web V3 ship together (C7), and API V3 is not deployed
before the kitchen plan lands (C3). `INV3_P1_Reset` deletes all `inv` data and drops `inv_legacy` on every database (D11,
C8) - take the `pg_dump` first.** The INV2, CAT and UOM sections above describe the replaced model: read them as history.

- **Decisions D1–D14 (plan §1):** stock is pooled per (item, warehouse) (D1); moving-average valuation (D2); a transfer is
  two-step only into a `RequireReceiving` warehouse, a shortfall stays on the same document (D3); a template is never stocked
  (D4); stock never goes negative - the app checks first, `CK_StockBalances_ActualQty` is the backstop (D5); brand is an
  attribute (D6); forward migrations only (D7); tables are Items / ItemGroups, permission strings stay (D8); lending and
  retirement are kept (D9); purchase orders are manual, the kitchen columns are `ExternalRef*` (D10); old data deleted (D11);
  **no expiry and no batches anywhere** (D12); a donation line needs `Rate > 0` (D13); Kitchen deferred (D14).
- **UOM reversal (C6):** the 2026-11-11 "unit on each movement line, separate balance per (item, unit)" decision is
  superseded. An item has ONE stock unit (`Items.StockUomId`, locked once a ledger row exists, `Item.UomLocked`); a line may be
  in another unit only through a conversion (`UomResolver`: stock → item `ItemUoms` → global `UomConversions` → reverse →
  `Uom.NoConversion`); the factor is frozen on the line (`ConversionFactor`, scale 10) and balances are always in the stock
  unit. A whole-number check applies to the line unit AND the stock quantity (`Uom.FractionNotAllowed`).
- **The 29 `inv` tables (ERD §1):** masters `Items` (plain / template / variant, `CK_Items_Kind`, `UX_Items_VariantKey`),
  `ItemGroups` (the CAT tree, ≤ 5 levels), `ItemAttributes`, `ItemAttributeValues`, `ItemTemplateAttributes`,
  `ItemVariantAttributes`, `UnitsOfMeasure`, `UomConversions` (`UX_UomConversions_Pair` on LEAST/GREATEST), `ItemUoms`,
  `ItemReorderLevels`; engine `StockBalances`, `StockLedgerEntries`; documents `StockDocuments`, `StockDocumentItems`,
  `Attachments` (OwnerType 1–4, Kind 1–5 - lending attachments merged in); lending `LendableUnits`, `LendableUnitEvents`,
  `Lendings`, `LendingItems`, `LendingPeriodChanges`, `LendingReturns`, `LendingReturnItems`, `RetirementRequests`,
  `RetirementRequestItems`; `PurchaseOrders`, `PurchaseOrderLines` (+ `UomId`, `ConversionFactor`); `Warehouses`,
  `WarehouseKeepers`, `Settings`. Sequences `doc_{ob,pr,si,st,sa}_seq` (`OB-2026-0001`, …), `po_number_seq`, `lnd_seq`,
  `lrt_seq`, `rtr_seq`, `ast_seq`, `sku_number_seq` (`ITM-…`).
- **One writer: `Inventory.Infrastructure/Stock/StockPoster`.** It inserts missing balance rows, locks every touched (item,
  warehouse) `FOR UPDATE` in key order, checks every out-move first (all or nothing, `Stock.Insufficient` names item,
  warehouse, available and requested), applies `MovingAverage` (qty scale 3, rate 6, value 2; in: value += round(q×r, 2);
  out: value −= round(q×rate, 2), rate unchanged; at zero value = 0, the rate kept) and stages one ledger row per move.
  `ReverseAsync` reverses a voucher at its original rates. **A balance row with a pending change in the same transaction is
  never reloaded** (P4 bug: one lending hand-over per unit lost all but one decrement). Never write `StockBalances` or
  `StockLedgerEntries` anywhere else.
- **`inv."StockLedgerEntries"` is insert-only** (row trigger + TRUNCATE trigger + `REVOKE … FROM PUBLIC`, on `99-grants.sql`'s
  list). `check-ledgers.sh` drops a ledger a later migration names with `// check-ledgers: dropped <schema>."<Table>"`.
- **The five documents** (`Features/Documents`, one pure planner `StockDocumentPlanner`): routes
  `/api/inventory/{opening-balances|purchase-receipts|stock-issues|stock-transfers|stock-adjustments}` - list, get, preview,
  create, header, replace lines (draft), delete (draft, soft), submit, cancel (reason; reversal rows), amend (`<number>-n`),
  attachments; `/return` (PR, SI), `/dispatch` + `/receive` (ST two-step), `/load-lines` (SA), plus `/api/inventory/documents`
  and `PUT /warehouses/{id}/require-receiving`. Gates: OB `OpeningBalances.*`; PR / SI / ST `StockEntries.*`; SA
  `StockCounts.*` + `Adjustments.Approve` above `Inventory.AdjustmentApprovalThreshold`; over-receiving a PO needs
  `Receipts.OverReceive`. Document load = row `FOR UPDATE` → warehouse write gate (404) → status (409). SI to a kitchen →
  400 `Issue.KitchenNotAvailable` (§2).
- **Events (C2/C3, P5):** Purchase PR submit/cancel → `VendorReceiptConfirmed` / `VendorReceiptCancelled` (ReceiptId = the
  document id, same shape - Finance's draft follows); a PR against a PO → `PurchaseOrderReceived` (and PO cancel →
  `PurchaseOrderCancelled`); every submit → `StockDocumentSubmitted`; a Donation PR → `GoodsDonationReceived`; the low-stock job
  → `StockBelowMinimum`. `MaterialsIssuedToKitchen` is never published. `StockExpiringSoon` and `StockReceived` are deleted.
- **Lending items (D15–D19):** an `Items` row with `IsLendable` (flag locked once ledger rows or units exist,
  `Item.LendableLocked`; a template copies it to its variants; the stock unit takes no fractions). Units come in by PR / OB
  with serials or auto-number, move by ST with picked units (one-step only, `Transfer.LendingOneStepOnly`), out by hand-over
  (VoucherType 6), back by return (7), out by retirement of an in-warehouse unit (8), in by «عُثر عليه» (9) - each one
  `LendingStock.MoveAsync`. SI / SA / PR-return refuse them. An opening loan writes no ledger row. **D18: a lending item's
  balance per warehouse = its units there with status Available, UnderMaintenance or PendingRetirement** -
  `LendingStockCheck` (pure) and `GET /api/inventory/lending/reconcile` (Stock.ViewAllWarehouses; empty when it holds).
  `/lendable-units/register` is a thin call that creates and submits an OB. **The lending item page:**
  `GET /api/inventory/items/{id}/lending/{overview|units|lendings|events|history}` (Lending.View; 404 for a non-lending item);
  `/lendings/products/{id}/history` is an alias answering the overview (one release). `ILendingDirectory` and
  `Beneficiaries.Contracts` are unchanged (shape diff 0 removed, P4).
- **Reports (P5):** `/api/inventory/reports/{stock-ledger|stock-balance|low-stock|issues-by-family|receipts-by-supplier}`
  (Reports.View; `?format=csv` needs Reports.Export, checked before the query) and `/api/inventory/dashboard`
  (Dashboard.View). `IGoodsContributionReader.GetBySupplierAsync` (Inventory.Contracts, no consumer yet).
- **Removed routes:** `/api/inventory/products` (→ `/items`), `/categories` (→ `/item-groups`), `/units-of-measure`
  (→ `/uoms`), `/stock-entries/*`, `/stock-counts/*`, `/stock`, `/batches`, `/transactions` (→ `/reports/stock-ledger`),
  `/contribution-kinds`, `/kitchen-requests`, `/kitchen-stores`.
- **Costing change:** stock is valued at the item's moving-average `ValuationRate` (reports, dashboard, lending value).
  `IUnitCostEstimator` (E4, Kitchen's estimate) keeps its order - catalogue preferred → highest listed → last receipt - and its
  last-receipt step now reads the submitted PR lines' `ValuationRate`; the kitchen-store readers read `StockBalances`.
  `IBatchDirectory` answers empty.
- **Permissions:** catalog **195**; Inventory 47 (+ `ItemAttributes.*`, `OpeningBalances.*`, `Adjustments.Approve`,
  `Receipts.OverReceive`; `Batches.*` `[Obsolete]`, hidden, removed by `Seed.Inv3BatchesCleanupV1`). Admin 195,
  InventoryManager 68, Storekeeper 23. Grants: `Seed.Inv3ItemAttributes{Manage,View}V1`, `Seed.Inv3OpeningBalancesV1`,
  `Seed.Inv3OpeningBalancesViewV1`, `Seed.Inv3ManagerDocumentsV1`. No Inventory route accepts a `Kitchen.Store.*` alternative.
- **Settings:** `Inventory.ExpiryWarningDays` retired (`SettingKeys.Unused`); numeric settings bounded (threshold and limit
  ≤ 1e9, interval 0..10080 minutes).
- **AMS0002:** watched set `StockBalance`, `StockLedgerEntry`, `StockDocument` (replacing `Stock`, `StockTransaction`,
  `StockEntry`, `StockCount`). Handler-class pragmas unchanged (Inventory 5). A document handler names its write gate itself
  even after `DocumentLoad` (the F3 rule). Inventory non-handler list + `StockPoster` (class block: Post, Reverse, Read),
  `DocumentPosting.{PlanAsync, CancelAsync, ReturnSourcesAsync, LendingOnSubmitAsync, LendingOnCancelAsync}`,
  `ItemUsage.{HasMovementsAsync, UomHasMovementsAsync}`, `GoodsContributionReader.GetBySupplierAsync`,
  `WarehouseScopeExtensions.ApplyWarehouseScope(LendableUnit)` (kept).
- **Named in-place migration edits (fresh installs only - each was already applied on every existing database):**
  `INV3_P2_Masters` drops `FK_SupplierProducts_Products_ProductId` / `FK_BeneficiaryNeeds_Products_ProductId` IF EXISTS on
  the `inv` tables (on an empty database those tables only leave `inv` in `InitialSup` / `InitialBen`, which now drop the FK
  IF EXISTS); `FIX2Costing` (Kitchen) runs its backfill and check only while `inv."PurchaseOrderLines"` still has `ProductId`.
- **Kitchen deferral (plan §2):** every site is marked `// INV3-KITCHEN-DEFERRED` - `StockDocument` (SI to a kitchen),
  `DocumentCommands` (season stamping without a season is not an error), `PurchaseOrder` / `PurchaseOrders` (kitchen
  external refs unpopulated; plan / meal / servings sent as null), `KitchenCostingReaders` (`IBatchDirectory` empty, season
  inventory from PRs), `KitchenStoreStockReader` (balances; no pending kitchen returns). The follow-up list is in PROGRESS
  `## INV3-P7`.
- **Proof fixtures on an empty database:** `inv3lib.supplier()` / `families()` create a KPROOF donor, vendor and families when
  none exist (families through the legacy `/api/beneficiaries` alias - `/api/families` needs a governorate).
- **INV3-W (the web V3 plan's API follow-ups, `scripts/kproof/inv3/webaf.mjs`):**
  - **AF-2:** `GET /items?ids=` (≤ 200) resolves names and ignores every other filter (inactive items and templates
    included); `kind=Stock` = Plain + Variant, what a document line can hold.
  - **AF-7:** `Inventory.Stock.View` also reads `/reports/stock-balance` and `/reports/low-stock`, and
    `Inventory.Transactions.View` reads `/reports/stock-ledger`. They replaced `/stock` and `/transactions`, so the
    Storekeeper keeps INV2's reads. CSV still needs `Reports.Export`.
  - **AF-1:** `GET /api/inventory/documents/{id}` reads any type by id (search and activity links carry no type). The gate
    is any of the three document View permissions; a type the caller can't view answers 404 `Doc.NotFound`, never 403.
    `GetDocumentQuery.DocType` is nullable for it.
  - **AF-5:** the document lists also take `purchaseOrderId` and `receiptKind` (Purchase|Donation). `DocumentSummary`
    gains `reason`, appended last. `/documents` already listed only the types the caller may view.
  - **AF-8, stale-edit detection:** `DocumentDetail.version` (appended last) is the document row's `xmin`, sent as a
    string. Every non-GET document route takes `If-Match: "<version>"`: `DocumentVersionFilter` (an endpoint filter on the
    document groups) carries it to `DocumentLoad.ForWriteAsync`, which compares it after its `FOR UPDATE` read - a
    mismatch is 409 `Doc.Stale`, a malformed value 400 `Doc.VersionInvalid`. **No header, no check** (internal callers,
    the lending register, the API proofs). Each write answers the new version as `ETag`; a line write touches the
    document (`MarkLinesChanged`), so lines move the version too. A new document write route goes through
    `DocumentLoad.ForWriteAsync` and inherits the check; the code is `Doc.Stale`, not the plan's `Document.Stale`, to
    match `Doc.NotFound`.
  - **AF-10:** `/reports/stock-balance` takes `itemIds` (≤ 200; a template's id takes in its variants), same gate. The
    item list's balance column and the item page's per-warehouse balances (`groupBy=warehouse`) read it.
  - **AF-4:** `GET /api/inventory/families/{familyId}/issues` (`StockEntries.View`, INV2's by-family gate): a family's
    submitted and cancelled issues and their returns, **org-wide** (no warehouse scope - a family's history spans every
    warehouse; handler-class AMS0002 pragma, the INV2 `GetFamilyIssueHistoryHandler` exemption ported), drafts left out,
    quantity and value from the document's own ledger rows. Optional paging: send `page` with `pageSize`.
  - **AF-9:** `POST /purchase-orders/{id}/lines` passes `uomId` (the line unit; null = the stock unit); the endpoint's request
    record dropped it before.
  - **AF-6:** the lending register works again for an item that already has units or stock history in the warehouse. It
    stays an OB, but the OB history rule (`OpeningBalance.ItemHasHistory`) is skipped for register only:
    `SubmitDocumentHandler.AllowOpeningOverHistory` is an `init` property set by `RegisterLendableUnitsHandler` alone, so
    the route (DI) always keeps the rule. Chosen over a VoucherType 10: no new posting, reversal, label or migration.
  - **W6 - the preview's problems are sentences:** `DocumentPreview.Problems` is each problem's localized sentence (the
    endpoint maps `ProblemErrors`, a `[JsonIgnore]` list of `Error`s, through `Error.LocalizedMessage()` - exactly
    ProblemDetails.detail, args included). The handler fills both; never return a bare code to a reader again. Proof W6.1.
  - **Role proofs use `inv3lib.roleOnlyUser`** (`kproof.inv3w.<key>@local`, one role, no override). The dev role users
    collect per-user overrides from earlier proofs; the Storekeeper holds `Reports.View` and `StockCounts.*` that way.

## KV2 (Kitchen V2 on Inventory V3)

Run on branch `kitchen-v2` (never `master`) from `docs/KITCHEN-V2-IMPLEMENTATION-PLAN.md` rev 2 + owner revisions E1–E9;
specification `docs/KITCHEN-BRD-FULL.md` v1.4 (BRD > plan > `docs/KITCHEN-PROTOTYPE.html` > old code). Run state
`docs/KV2-RUN-STATE.md`; touchpoints `docs/KV2-TOUCHPOINTS.md`; proofs PROGRESS `## KV2-K<n>`; runner `scripts/kproof/kv2/run.mjs`.
The kitchen sections above describe the pre-KV2 module (production plans / orders, kitchen stock, deliveries) and are history
from K2 on.

- **The data-reset guard (K0, V1):** `deploy/migrate/run.sh` refuses to apply `INV3_P1_Reset` or `KV2Reset` while either is
  pending, unless `AMS_ALLOW_DATA_RESET=1` is set for that one deploy (a brand-new database counts as pending). Never move the
  guard into shared migration code - `cloud-setup.sh` and `fresh-acceptance.sh` must keep applying migrations unattended.
- **The shared kitchen ↔ inventory transaction (ADR-KV2-1, proved K0):** `KitchenInventoryScope.Open(services, kitchenDb)` builds an
  `InventoryDbContext` from the module's registered options, `SetDbConnection`s the kitchen's open connection and
  `UseTransaction`s the kitchen command's transaction. Only the kitchen contract implementation may call it.
- **Retired proof runners (K0):** `run.mjs` `RETIRED` lists the runners whose purpose was a removed kitchen feature; never run or
  re-add them - the kv2 runner proves the replacements.

### KV2 architecture exceptions and rules (K1)

- **ADR-KV2-1 - one synchronous Inventory contract for kitchen stock.** A run must deduct ingredients and create its meal batch in
  one transaction (BRD PR-3), which an outbox event (post-commit) cannot do. So "cross-module writes are integration events" has
  exactly ONE written exception: `Inventory.Contracts.Kitchen.IKitchenStockPosting`, implemented in `Inventory.Application`
  (beside `DocumentPosting`, registered by type name from `InventoryModule`, D-8). Its implementation calls ONLY
  `DocumentPosting.SubmitAsync` / `ReceiveAsync` / `CancelAsync` and `StockPoster.ReadAsync` on an `InventoryDbContext` opened by
  `KitchenInventoryScope` on the kitchen's connection and transaction - so Inventory's own validation, moving average, ledger
  trigger and outbox rows run unchanged, and one commit or one rollback covers both schemas. Kitchen never reads or writes an
  `inv` table; Inventory never writes `kit`. No `TransactionScope`, no two-phase commit. A second synchronous cross-module write
  needs its own written ADR - never widen this one.
- **ADR-KV2-2 - BR-007 exception for Kitchen (D8: everything can be deleted).** Kitchen rows are hard-deleted by ONE engine,
  `KitchenDeleteEngine` (preview → reason → cascade → snapshot → cancel the V3 documents → purge → recalculate → `DeletionLog`,
  one transaction). The insert-only `kit` tables keep their triggers; the engine deletes through `kit.purge_rows(table, ids[])`
  (SECURITY DEFINER), which sets the transaction-local `kit.purge = on` that the triggers allow. `inv` ledger rows are NEVER
  deleted - the engine cancels the V3 document through `IKitchenStockPosting.Cancel` (exact reversal at the original rates).
  Every delete writes `kit.DeletionLog` with a JSON snapshot of every deleted row. No other kitchen code path deletes a
  business row (draft-line removal included goes through the engine or is a recorded exception in this section).
- **ADR-KV2-3 - the kitchen data reset.** `KV2Reset` deletes every transactional `kit` row (their product/batch ids dangle after
  `INV3_P1_Reset`); kitchens, staff, seasons, season sponsors and meal headers are kept. Forward-only; the K0 dump is the
  rollback; guarded in production by `AMS_ALLOW_DATA_RESET=1` (run.sh, above).
- **V4 - `KitchenSeasonClosedHandler` / `KitchenSeasonActivatedHandler` (Inventory) are kept on purpose:** they deactivate /
  reactivate the kitchen store warehouse when a season closes / activates. INV3 removed every other kitchen handler; these two
  are the store lifecycle, not kitchen stock.
- **V8 - `StockDocumentSubmitted` is published for every submit**, kitchen documents included (one SI per run). A consumer
  filters by `DocType`.
- **Event types are never deleted (F14):** `MaterialsIssuedToKitchen` / `MaterialsReturnedFromKitchen` stay compiled as
  `[Obsolete]` types with no handler; `KitchenPurchaseRequested` only gains nullable properties.
- **The kitchen store:** one V3 warehouse per kitchen (`Warehouses.KitchenId`, `RequireReceiving = true`), recorded on
  `kit.Kitchens.StoreWarehouseId`. Raw materials exist only in the V3 ledger; cooked meals only in `kit.MealBatches` + the meal
  ledger.
- **Scope:** every new kitchen header carries `KitchenId` (and `SeasonId`, non-null) so one `ApplyKitchenScope` overload per
  type narrows it. AMS0002 watched set (kitchen) from K2: `MaterialRequest`, `MaterialWriteOff`, `MealBatch`, `MealTransaction`,
  `MealDistribution`, `MealWaste`, `Season`, `ProductionExtra`, + `ProductionRequest`, `ProductionLine`, `ProductionRun`,
  `SeasonMealPlan`, `OperationalPlan`, `KitchenReturn`, `DeletionLog`; the dropped `KitchenStock`, `KitchenStockTransaction`,
  `KitchenDelivery`, `ProductionPlan`, `ProductionOrder`, `KitchenMaterialReturn` go. A positive control is run when the set
  changes (the LR "misspelt anchor" lesson).
- **Locks (F15):** every handler that changes a line's materials or produced quantity takes `KitchenReadinessLock` (the kitchen
  advisory key) before its first write; the kitchen row lock (`EnsureKitchenWritableAsync`) before that; `check-readiness-lock.mjs`
  enforces it on the new handlers (K2).
- **Permissions (strings never renamed):** existing groups are reused - `Kitchen.Production.*` (requests, lines, runs; Produce =
  confirm a run), `Kitchen.Plans.*` (meal plans + operational plans), `Kitchen.Deliveries.Receive` (receive a transfer into the
  store), `Kitchen.Stock.View` (`/api/kitchen/store`), `Kitchen.MaterialReturns.*` (line and general returns),
  `Kitchen.MealDistributions.Confirm` (approve, dispatch, deliver). New: `Kitchen.Destinations.View` / `.Manage` (K4),
  `Kitchen.MealDistributions.OverrideBatch` (K8), and the D8 set (K9): `Kitchen.{Requests, Production, Plans, Meals,
  MaterialRequests, MaterialWriteOffs, MaterialReturns, MealDistributions, MealWaste, Extras, Masters}.Delete`,
  `Kitchen.Delete.WithEffects` (dangerous), and Admin-only `Kitchen.Delete.ClosedSeason`, `Kitchen.Delete.Season`,
  `Kitchen.Delete.Kitchen`. Grants only through `KitchenRoleSeeder.GrantOnceAsync` marker steps (V1 lists stay frozen):
  KitchenManager gets the group deletes + WithEffects + Destinations + OverrideBatch; Cook gets Destinations.View; Admin gets all
  (the dynamic Admin seed). Every phase that adds permissions updates `lib.mjs`, `cloud-verify.sh`, `cloud-fresh-check.sh` and
  `deploy/migrate/expect.env` (E6).
- **Error codes (KV2):** fixed-text codes get ar + en resx entries as they land (`check-resx.mjs`); parameterized ones use
  `Args`. The families: `Line.*` (status, locked quantity, materials), `Run.*` (exceeds max producible, variance reason),
  `Plan.*` (operational plan status/dates, `Plan.MissedReasonInvalid`), `MealPlan.*`, `Recipe.*` (frozen version, mode/yield),
  `Request.*` (season required, inactive season), `Supply.*`, `Return.ExceedsLineBalance`, `Destination.*`,
  `MealDistribution.*` (lifecycle), `Delete.PlanChanged`, `Delete.CascadeRequired`, `Delete.StockUsedElsewhere`,
  `Delete.SeasonClosed`, `KitchenStock.*` (the contract's own: `KitchenStock.StoreMissing`, `KitchenStock.Insufficient`).

### KV2-K2 corrections (schema + reset)

- **The kitchen is now `IKitchenScoped` headers, not save-time stamping.** `SeasonStamping` / `ISeasonStamped` are gone; every new
  header carries KitchenId + a non-null SeasonId chosen through `SeasonGuard.ResolveAsync` (explicit id must be Active and this
  kitchen's; none = the kitchen's Active season; no Active season → 409 `ProductionRequest.SeasonRequired`). One generic
  `ApplyKitchenScope<T>` covers them; Season, ProductionExtra and MealTransaction keep their own overloads.
- **AMS0002 is per-method presence:** a positive control must remove the ONLY gate call of a method - removing one of two in
  the same method proves nothing (seen in K2).
- **Insert-only kitchen tables leave only through `kit.purge_rows`** (SECURITY DEFINER; sets the transaction-local
  `kit.purge`); `kit.DeletionLog` never leaves. A new insert-only kitchen table gets the `kit.insert_only_guard()` triggers, a
  `REVOKE … FROM PUBLIC` in its migration, the matching line in `99-grants.sql` and, if the delete engine must remove it, a place
  in `purge_rows`' allow-list.
- **Extras are parked** (`<Compile Remove>` in Kitchen.Application / Infrastructure / Contracts) until K6; their routes are in the
  410 map. Do not edit parked files except to bring them back.
- **`KitchenGoneEndpoints.Gone` is the single 410 table** (the KZ report's input for the kitchen web plan). A route rebuilt at
  the same path is removed from it in that phase (production-requests and extras K6, the season report K10).
- **`KitchenLabels`** holds the Arabic status words server-built text uses (activity feed) - twin of the coming web registry.

### KV2-K3 corrections (the Inventory contract)

- **`IKitchenStockPosting` is the only way a kitchen document reaches `inv`.** It builds `DocumentServices` from the kitchen
  caller (`KitchenCallerWarehouses`: both sides of the kitchen store; `KitchenCaller`: the caller + `Adjustments.Approve`, never
  `OverReceive`) - so a kitchen waste is never held for an inventory approver and the store's managed-from mode never blocks the
  kitchen's own documents. A new method calls only `DocumentPosting` / `StockPoster`.
- **`IssueTo = Kitchen` exists only through `StockDocument.CreateForKitchen`;** every user route keeps 400
  `Issue.KitchenNotAvailable`. Kitchen documents use distinct `ExternalRefType`s per purpose (`UX_Doc_ExternalRef_Live` is unique
  per type + id among live documents) - a run's SI and SA must not share a type.
- **A kitchen store:** one active per kitchen, `RequireReceiving` always on (Inventory enforces both).
- **Development-only routes** live under `/api/kitchen/dev` (`KitchenDevEndpoints`, not mapped outside Development, Admin only);
  the kv2 proofs drive the contract through them.

### KV2-K4 corrections (masters)

- **Recipe versions are the recipe.** A version holds its ingredient quantities in any V3 unit with the conversion factor frozen
  on the row (requirement = qty × factor stock units); Per Meal = per serving, Per Batch = per batch of `YieldServings`. One current
  version per meal (partial unique index - switch with two saves). A version used by a production line (K6) or frozen by hand
  never changes; the way to change it is a copy (`copyFromVersionId`). Removing an ingredient of a not-frozen version is a
  recorded draft-configuration exception to BR-007.
- **Masters are org-wide:** meal categories and meals on `Kitchen.Meals.*`, destinations on `Kitchen.Destinations.*` (new, 197 in the
  catalog). An inactive category already on a meal stays on it; a new pick must be active.
- **A season's own state is checked before its neighbours** (activate refuses a Closed / Cancelled season with `Season.Closed`).

### KV2-K5 corrections (planning)

- **One calculator, one evaluator.** Every planning figure (§8) comes from `Kitchen.Infrastructure/Planning/PlanFigures`
  (`ForPlan`, `ForMealPlan`) - reports, the close check and the dashboard included; never re-spell Open / Missed / Committed.
  Every status change of an operational plan from production or dates goes through `PlanEvaluator` (`EndDueAsync` = D7 end,
  `ReevaluateAsync` = late production / run delete). A run confirm or delete (K7, K9) calls `ReevaluateAsync` for the line's plan
  AFTER saving the line, under the readiness lock (the checker lists it as a trigger).
- **D7 is driven by `PlanEndJob`** (once per Cairo day from 00:30, catch-up, one transaction) and, in Development only, by
  `POST /api/kitchen/dev/jobs/plan-end?asOf=` (Admin). A Production host answers 404 (`scripts/kproof/kv2/prod-probe.sh`).
  Season close runs `EndDueAsync(force)` for the season first; after that the plans are final.
- **The meal plan is auto-created** through `MealPlans.EnsureAsync` only (MP-2); history actions `Added`/`AutoAdded`/`TargetChanged`.
- **`DocumentNumbering.NextAsync` adds the `_` itself** - pass `"KOP"`, never `"KOP_"`.
- **D-13 (dev production stand-in):** `POST /api/kitchen/dev/production` adds produced servings without runs or stock, for the K5
  proofs only; real production is K7's runs.
- **AMS0002 (K5):** no handler-class pragma. Kitchen non-handler list + `PlanEvaluator` (one block: `EndDueAsync`, `ReevaluateAsync`,
  `ActualAsync` - the system job / season close, or plan ids a scoped caller named), `MealPlans.New` and `MealPlans.EnsureAsync`
  (the caller passed the season's kitchen gate).

### KV2-K6 corrections (requests, lines, supply)

- **One balance, one allocation, one split.** A line's §12.3 balance, the store's attributed / shared stock and what is on its way come
  only from `Kitchen.Infrastructure/Lines/LineMaterials`; who gets shared stock (FIFO by approval) and the line statuses from
  `LineReadiness` (`AllocateAsync` / `RefreshAsync`); the supply split from `SupplyPlanner`; a material request from
  `MaterialRequester`. Never recompute retained / shared / pending elsewhere.
- **Every handler that changes a line's materials takes the readiness lock first** (approve, request materials, receive, cancel a line
  or a request, every extra write, the PO inbox handlers). The checker only reads the FIRST `HandleAsync` of a file - keep each such
  handler in its own file.
- **The contract's reads join the kitchen transaction after a write** (`KitchenStockPosting.ReadDb`): a read on Inventory's own
  connection would miss what the same kitchen transaction wrote. A new contract read must go through `ReadDb`.
- **The kitchen PO is Inventory's again (V3):** `KitchenPurchaseRequested` (Source `KitchenLine`) → `KitchenPurchaseRequestedHandler`
  → a Draft PO with the pre-assigned id, `ExternalRefType = KitchenLine`. A PO's receipts reach the line through
  `PurchaseOrderReceived` (+ `KitchenLineId`) and `GetPurchaseReceiptsAsync`, reconciled per document (idempotent).
- **Extras are rows of their line** (EX-4); there is no extra request or extra PO any more. The KX extras code (ExtraDocuments,
  ExtraPurchaseInbox, the reduce flow) is gone; the KX/KXF corrections above are history.
- **AMS0002 (K6):** no handler-class pragma. Kitchen non-handler list + `LineMaterials` (one block), `LineReadiness` (one block),
  `SupplyPlanner.WaitingToDispatchAsync`, `MaterialRequester.RequestAsync`, `ProductionRules.NewLineAsync`,
  `PurchaseOrderReceivedHandler.HandleAsync`, and one statement in `ApproveProductionExtraHandler` (the extra's own line for an org-wide
  approver, C1). Inventory non-handler list + `KitchenPurchaseRequestedHandler.HandleAsync` (system inbox reaction).

### KV2-K7 corrections (runs and materials)

- **Stock leaves the kitchen store one way: `LineStock.TakeAsync`** (retained first, then shared; SI for consumption, SA for waste
  through the contract; movements at the posted V3 values). A return goes through `LineClosing.ReturnAsync`, a write-off through
  `LineClosing.WriteOffAsync`. Never post kitchen stock out any other way.
- **A line's cost is consumption only** (R6): returns and released stock change net issued, never the cost per serving.
- **The card is one builder (`LineCardBuilder`)**; a closed line (Produced / ClosedShort) answers its frozen `LineSnapshots` JSON.
  A run delete (K9) that reopens a line must delete its snapshot.
- **D-14:** the variance threshold is `RunRules.VariancePercent` (10 %).
- **The SI and SA of one run carry different `ExternalRefType`s** (`KitchenRun` / `KitchenRunWaste`): Inventory's live external-ref
  index is unique per type + id.
- **AMS0002 (K7):** no handler-class pragma. Kitchen non-handler list + `LineClosing.DisposeAsync` / `ReturnAsync` (one block; the
  caller loaded the line through its kitchen gate).

### KV2-K8 corrections (meals out)

- **One meal-waste writer (`MealWasteWriter`)** for manual waste, the expiry job, a delivery shortfall and a cancelled dispatch of an
  expired batch. MB-8 (produced = distributed + wasted + remaining) holds by construction: "distributed" is never stored, it is
  produced − remaining − wasted.
- **Dispatch locks its batches in one statement** (`= ANY(@ids) ORDER BY "Id" FOR UPDATE`) before reading them and allocates all lines
  from one snapshot - never a lock per row, never two lines counting the same servings.
- **No id in an error message:** `MealDistributionErrors.InsufficientStock` takes meal names.
- **Counts (K8):** catalog 198; Admin 198, KitchenManager 51 (`Seed.KitchenRolesV7`: `Kitchen.MealDistributions.OverrideBatch`).
- **AMS0002 (K8):** no handler-class pragma. Kitchen non-handler list + `MealWasteWriter.WasteAsync`, `MealExpiryJob.RunAsync` (system job).

### KV2-K9 corrections (the delete engine)

- **Every kitchen delete goes through `KitchenDeletePlanner` + `KitchenDeleteEngine`** (`Kitchen.Infrastructure/Deletion`). A new
  kitchen table must join `DeletePlan.Order` (leaves first, the kit FK graph) and the planner of every entity that owns its rows, or a
  delete leaves orphans / fails on an FK. An insert-only table also needs a place in `kit.purge_rows`' allow-list and in
  `DeletePlan.Purged`.
- **Only `DeletePlan.Order` names ever reach SQL text** (`KitchenDeleteEngine.Table` refuses anything else); ids are parameters.
- **The contract's `PreviewCancelAsync` nets every document of one delete together** per item and warehouse.
- **Deviations D-15..D-18** (servings back to an expired batch, PO receipts kept, a meal plan with lines reset not deleted, the kitchen
  store not deleted) - see the run state.
- **Counts (K9):** catalog 213; Admin 213, KitchenManager 63 (`Seed.KitchenRolesV8`), Cook 27.
- **AMS0002 (K9):** no handler-class pragma. Kitchen non-handler list + `KitchenDeletePlanner` (one block) and `KitchenDeleteEngine` (one
  block): the root was loaded through the caller's kitchen gate (or is an org-wide master); new scope overload
  `ApplyKitchenScope(DeletionLog)` (an org-wide master delete, `KitchenId = Guid.Empty`, is visible to every reader of the log).

### KV2-K10 corrections (reports and season close)

- **Kitchen reports live under `/api/kitchen/reports`** (`Kitchen.Application/Features/Reports`). Money comes only through
  `LineMoneyReader` (the card's sums: Σ run costs, wasted / consumed movement values, extra and overhead items) and is redacted on read
  with `ReportFilters.Money(currentUser.HasPermission(Kitchen.Costing.View), …)`. A new report reads set-based (no per-row query) and
  narrows with `ApplyKitchenScope` before its own filters.
- **One season report builder, `SeasonReportBuilder`** - the live read, the close freeze and the stale rebuild. Its snapshot stores every
  figure; `Redact` hides money on read (never store a redacted copy). A new season figure goes into the builder, never into the handler.
- **Carry-over (SE-4/5):** close `{carryOverToSeasonId}` (another Planned season of the same kitchen) - no stock moves, the kitchen and its
  store stay active, no `KitchenSeasonClosed`. Without it the store balance stays a blocker.
- **The close check lists every Draft / InTransit V3 document of the kitchen's stores** (`OpenStoreDocument`), from Inventory's
  `GetCloseStateAsync`.
- **AMS0002 (K10):** no handler-class pragma. Kitchen non-handler list + `LineMoneyReader.ReadAsync` (runs, movements and ingredients of
  lines the caller already read through `ApplyKitchenScope`).

### KV2-K11 corrections (dead code)

- **Deleted (V7, V9):** `IBatchDirectory` / `BatchRef` (+ `BatchDirectory`), `ISeasonInventoryReader` and its records (+ impl),
  `IKitchenStoreStockReader.GetAsync` / `GetStoresAsync` and their records, `IPurchaseOrderDirectory.GetLinesAsync` /
  `GetLinesManyAsync` / `GetReceiptsAsync` (+ `PurchaseOrderLines`, `PurchaseOrderLineRef`, `PurchaseOrderReceiptRef`),
  `Kitchen.Contracts.IKitchenRequestReader` (+ `KitchenRequestReader`), `BuildingBlocks.Allocation` (`BatchAllocator` - V3 has no
  raw-material batches; meals use their own `MealBatchAllocator`), `PurchaseOrder.SourceProductionOrderId`, and 26 kitchen error
  declarations nothing raised any more. No `INV3-KITCHEN-DEFERRED` marker is left.
- **Kept on purpose, documented as always null:** `PurchaseOrderReceived.SourceProductionOrderId` (an event property is never removed -
  K0) and `PurchaseOrderDetail.SourceProductionOrderId` / `SourcePlanId` / `SourceMealId` / `Servings` (contract shape); the kitchen
  line is `KitchenLineId`. Resx entries for the removed error codes are left in place (harmless, `check-resx` reads code → entry only).
- **AMS0002:** Inventory's non-handler list loses `KitchenStoreStockReader.GetAsync`, `PurchaseOrderLines.ForManyAsync`,
  `SeasonInventoryReader` and `PurchaseOrderDirectory.GetReceiptsAsync` (deleted); Kitchen's loses `KitchenRequestReader`
  (`CountOpenAsync` and the two K4 methods, deleted).

### KV2-KZ corrections (the two final reviews)

Two independent reviews (one briefed on the plan, one context-free) of `d8abb80^..HEAD`, performance and security. Fixed:

- **A delete reaches only kitchens the caller manages.** A master record (meal, recipe version, category, destination) has no kitchen,
  so its own 404 check was skipped and its cascade reached every kitchen. `DeleteRules.EnsureCascadeInScopeAsync` now reads every
  kitchen the planned rows belong to (`TouchedKitchensAsync`, one query per kitchen-bearing table) and requires each to be writable
  (execute) or visible (preview) - otherwise 403 `Delete.OutsideScope`. **A new kitchen-bearing table in `DeletePlan.Order` joins
  `TouchedKitchensAsync`.**
- **Delete order is 403 → 409:** cascade scope, `Delete.WithEffects`, `Delete.ClosedSeason` before `Delete.PlanChanged` /
  `Delete.CascadeRequired`. The closed-season check reads `Seasons` unscoped (the ids come from the plan).
- **The deletion log:** a master entry (`KitchenId = Guid.Empty`) is listed only to an org-wide reader; `SnapshotJson` (raw rows,
  costs included) is null without `Kitchen.Costing.View`.
- **Money on every KV2 read goes through `Features/Shared/CostVisibility`** (null without `Kitchen.Costing.View`, on read; stored
  snapshots keep the figures): line summaries' estimates, the line card (cost block, material values, run costs, transit loss), run
  summaries (`Cost`, `CostPerServing`, `WasteCost`, line `Rate`), meal batches' `UnitCost`, the store's `Rate` / `Value`, line movements'
  `Value`, the supply plan's `Rate`. The contract fields became nullable.
- **A kitchen return goes only to an active main warehouse** (`KitchenStockPosting.PostReturnAsync` → 409 `KitchenStock.ReturnTargetInvalid`):
  the kitchen caller is granted both sides of the warehouses it names, so this check is the only gate.
- **A planner query called `plan.Has(...)` inside EF** (meal-plan path of a meal delete) - a 500 on any meal delete that reached a meal
  plan with lines; found by the KZ proof, fixed by reading the ids first.
- **Performance:** the planner names the meal ledger's `SourceDocumentType` (its index is (type, id)); a distribution's waste rows read
  their ledger rows in one query; delete recalculation reads all lines' runs in one query; dispatch reloads only batches tracked before the
  lock; `LineMoneyReader` uses lookups by line.

Recorded, not changed: the delete `token` stays optional (BRD §19.1 does not require one; `cascade: true` is still required);
`IKitchenStockPosting.GetDocumentsAsync` reads each document's ledger separately (a few documents per line); a master delete holds every
affected kitchen's readiness lock for its one transaction; the plan-end job does the same across kitchens; `kit.insert_only_guard`
trusts `kit.purge`, which a table owner could set by hand (`ams_app` has no UPDATE / DELETE on those tables in production). Proof runner
`kv2 kz` (5 proofs).

### KV2-RV corrections (a second full review of Inventory and Kitchen)

Three read-only sweeps (Inventory engine and documents; Kitchen production and meals out; the contract, seasons, deletion and reports),
every claim checked against the code before it was fixed. Proof runners `inv3 rv` (7) and `kv2 rv` (9), each first run against the
unfixed API (Inventory 0/7, Kitchen 2/9 - the two that passed there are kept as regression checks). Full proofs in PROGRESS `## KV2-RV`.

- **A return locks its original.** Submit takes the original row `FOR UPDATE` (the original's cancel holds the same row through
  `DocumentLoad`) and refuses unless it is still Submitted (409 `Doc.ReturnOriginalNotSubmitted`); a return keeps the original's
  warehouse (409 `Doc.ReturnWarehouseMismatch`) - its header can no longer move it.
- **A receipt of a closed-short PO is never cancelled** (409 `PurchaseOrder.ClosedShortLocked`, FIX-1 R1 - the code had been declared
  but never raised in V3).
- **Submit locks before it reads.** The item rows `FOR SHARE` (`LendingStock.AnyLendableAsync`, every submit - the lendable flag can't
  change between plan and post); a PR's purchase order `FOR UPDATE` before its remaining quantity is read; an opening balance's
  (item, warehouse) balance rows before its history check. A receipt line naming another order's line, or another item, is 400
  `Receipt.LineNotOnOrder`, whatever the caller's `OverReceive` permission.
- **The stock unit stays while open work names the item:** the item rows are locked `FOR UPDATE`, and a live Draft / InTransit document
  line or an open PO line refuses the change (409 `Item.UomOpenWork`, `ItemUsage.HasOpenWorkAsync`).
- **A two-step transfer's receive leg is dated today** (the dispatch keeps the document date).
- **A one-step transfer's in-leg carries the value that left** (`StockPoster`: rate = out value difference ÷ qty, as the two-step receive
  already did) - the last unit of a balance takes the whole remaining value, so 0.01 was lost before.
- **Load-lines refuses more than 2,000 items** (409 `Adjustment.TooManyItems`) instead of cutting silently.
- **Season close holds the kitchen row `FOR UPDATE`** (only the GET close-check did); activate does too. Both take it BEFORE the guard,
  never upgrading its share lock. The guard's `allowInactive` path now reads the row `FOR SHARE` like the normal path.
- **Delete cancel order:** every `KitchenReturn` transfer (a line's close-out return included) is undone before the transfer that brought
  the stock in. A delete locks every touched kitchen's readiness key up front, sorted, before re-planning.
- **A line closed or cancelled while its supply is on the way doesn't keep it:** the transfer receive and the PO inbox stage a `Released`
  movement with the `Received` one. Cancelling a line (and cancelling a season) goes through ONE routine, `LineCancel.CancelAsync`:
  release what it retains and cancel its requests that can still be stopped (`MaterialRequestCancel.CancelAsync` - the one place a
  request is cancelled: transfer still Draft, PO absent / Draft / Cancelled, else 409 `Request.PurchaseLive`).
- **On its way = Draft or InTransit:** a transfer received short (or cancelled) no longer counts as pending, so the lost quantity can be
  asked for again; a cancelled PO updates its request's fulfilment.
- **Attribution floors each (line, item) at zero** before summing, so a short line never lends its deficit to another line.
- **Money on the remaining reads:** returns, write-offs, transfer lines (`ReceivedTransferItem.Rate` / `TransitLossValue` now nullable),
  the extra preview and the extras list (`CostVisibility.ExtraMoneyVisible` = `Costing.View` OR `Extras.Approve`, KXF-3 kept).
- **The meal ledger reclassifies, never double-counts:** waste of servings that already left a batch (`takeFromBatch: false` - a delivery
  shortfall, an expired cancel) records +qty `Distributed` before −qty `Wasted`. Σ ledger = remaining.
- **Runs:** servings ≤ max producible always (given quantities no longer skip it); run / return / write-off quantities have 3 decimals;
  `LineStock.TakeAsync` rounds to 3 dp and drops a zero line.
- **An extra approved after runs** is spread over the servings still open (`ProductionLineIngredient.PlannedPerServing` of the extra row;
  `RunRules.NeedsAsync` adds it to the recipe's per-serving need).
- **A delivery names each line once** (400). Operational plan cancel takes the readiness lock before reading the produced quantity.
  A recipe version is locked `FOR UPDATE` while edited and while an approve copies and freezes it.
- **The contract checks its own warehouses:** the store is the referenced kitchen's (409 `KitchenStock.StoreMismatch`); a transfer into it
  comes from an active main warehouse (409 `KitchenStock.TransferSourceInvalid`).
- **The store follows its kitchen:** deactivating a kitchen and deleting one enqueue `KitchenSeasonClosed` (SeasonId `Guid.Empty`; the
  Inventory handler uses only the kitchen id).
- **Performance:** `GetDocumentsAsync` reads every document's lines and dispatch rows in two queries; the meal-expiry job locks its
  batches `FOR UPDATE SKIP LOCKED` (a dispatch holding one is left to the next run - it could double-count before). Distribution reads
  list allocations in FEFO order (they had no `ORDER BY`; K8.2 failed once on it during this run).
- **AMS0002 (KV2-RV):** no handler-class pragma. Kitchen non-handler list + `LineCancel.CancelAsync` (the line's own requests; callers
  loaded the line through its kitchen gate) and `PurchaseOrderCancelledHandler.HandleAsync` (system inbox reaction). Inventory: the new
  `ItemUsage.HasOpenWorkAsync` sits in `ItemUsage`'s existing org-wide master-data block.

Recorded, not changed: lending / retirement handlers fetch through the view scope before the write gate - the write set is inside the
view set (`Warehouses.OperateAll` implies `Stock.ViewAllWarehouses`; keepers hold both), so no caller is 404'd wrongly; reorder levels
are item master data under the item permission; a lending return is valued at the return warehouse's current rate (LR design);
per-unit posting in lending hand-over / return; unpaged document and PO lists (RV6); the delete planner reads per entity;
`IKitchenStockPosting.ReceiveTransferAsync` / `CancelAsync` take no kitchen id (every caller reaches the document through its own
kitchen-scoped request or line); the meals-out cancel and approve loops still read per allocation / per plan; the production-cost and
production-time reports still page after `LineMoneyReader`.

### KW2 API follow-ups (for the kitchen web plan)

From web `docs/KITCHEN-V2-WEB-PLAN.md` §9. Proof runner `kv2 kw` (6 proofs, each failing on the API before its change).

- **AF-K1:** `GET /api/kitchen/reports/sponsors/{supplierId}` (`Production.View` OR `Seasons.View`) is the sponsor profile's
  kitchen part: sponsored lines (latest 20, kitchen scope) and totals, null without `Production.View`; season sponsorships (scoped
  seasons), null without `Seasons.View`; `pledgedAmount` null without `Costing.View`. The 410 table now points the two old sponsor
  routes at it.
- **AF-K2 (MD-8):** `PUT|GET /api/kitchen/meal-distributions/{id}/proof` (Confirm / View) - one file, Dispatched or Delivered only
  (409 `MealDistribution.ProofNotAllowed`), .jpg/.jpeg/.png/.pdf ≤ 10 MB through `FileSignatures` (400 `ProofInvalid`). Stored at
  `Kitchen/MealDistribution/{id}/{ProofFileId}{ext}` (the existing `ProofFileId`/`ProofFileName` columns, no migration); a replacement
  keeps the old file (BR-007). `MealDistributionSummary.ProofFileName` appended.
- **AF-K3 (decision, no change):** `Costing.Manage`, `MaterialRequests.Create/Reject`, `MaterialReturns.Create/Cancel` and
  `Reports.Export` gate no route; they stay declared (a removal needs a FIX-5-style cleanup step and the grants are harmless). The web
  gates nothing on them. `Store.Operate` is used (Inventory's warehouse context).
- **AF-K4:** `GET /api/kitchen/extras/badge` (`Extras.View`) → `{ pendingApproval, pendingMine }`: pending extras the caller may
  approve (approval scope, never their own) and the caller's own pending ones.
- **The lines list:** `GET /api/kitchen/production-lines?kitchenId&seasonId&mealId&operationalPlanId&status&from&to`
  (`Production.View`), newest planned date first, at most 500, estimates redacted without `Costing.View` - the «بنود الإنتاج» page
  had no list route (only by id and inside a request).
- **Recipe units (KW.5):** `GET /api/inventory/items/{id}/uoms` and `GET /api/inventory/uoms` also admit `Kitchen.Meals.View`
  (read-only master data a recipe ingredient needs). A recorded exception to INV3's "no Inventory route accepts a
  `Kitchen.Store.*` alternative" - different permission, reads only. `ProductLookupItem` appends `StockUomId`, `IsTemplate`.
- **Plan history text (KW.6):** server-written notes are Arabic with `CsvFormat.Date` dates; the missed reason through
  `KitchenLabels.Missed` (twin of web `kitchenMissedReason`). Older rows keep their text (the web maps them on read).
- **AMS0002:** no pragma; the new reads go through `ApplyKitchenScope` / `ApplyKitchenApprovalScope` and the proof upload names
  `EnsureKitchenWritableAsync`.
- **KW2-RV / KW2-FU:** the sponsor summary's `servingsDistributed` is produced − remaining − wasted (RP-8's MB-8 rule); an unknown
  supplier is 404 `Supplier.NotFound`; a proof whose file is gone from disk is 404; `ProductionExtraSummary.Cancellable` is
  CancelProductionExtra's own rule (the web gates «إلغاء» on it); the lines list writes `X-Total-Count`. Proofs `kv2 kw` KW.7-KW.9
  (KW.9: a Cook of another kitchen sees none of it).

### K-R0 corrections (kitchen redesign, the API side)

Owner picks 2026-12-01 (navigation B, dashboard B, lists A, …). Branch `claude/project-thread-howtkm` in both repos; release API
and web together. Proofs PROGRESS `## K-R0`; runner `kv2 kr` (5).

- **The lines list pages and searches:** `page` (0-based), `pageSize` (default 20, max 500, 400 above), `search` (the line number
  or the meal name, `LikePattern` - "%" is a literal). No `page` = the newest 500, as before; `X-Total-Count` always. `status`
  takes a comma list (an unknown value 400).
- **One filter for the list and its counts:** `LineFilters.Apply` (scope, filters, search). `GET /api/kitchen/production-lines/facets`
  takes the list's query string and answers `{ total, facets: { status: {…} } }` with the status filter itself left out (the RD2
  facet shape). A new lines filter goes into `LineFilters`, never into one handler.
- **The production board `GET /api/kitchen/board?kitchenId&date`** (`Production.View`, `GetKitchenBoardHandler`): open lines planned
  on or before the day plus the lines closed that day (`ClosedAtUtc ?? LastRunAtUtc` inside the Cairo day), at most 500; lanes
  Waiting / Ready / InProduction (PartiallyProduced, ToClose) / Done. **Coverage reads the one allocation
  (`LineReadiness.AllocateAsync`, retained + shared given)**, so a Ready card is always 100 % - never recompute it from retained
  stock alone. Money redacted through `CostVisibility`; expiring meal batches (≤ 24 h) through `ApplyKitchenScope`.
- **K-R3, one item's movements in the kitchen store `GET /api/kitchen/store/items/{itemId}?kitchenId`** (`Kitchen.Stock.View`,
  `GetKitchenStoreItemHandler`): the kitchen's scope check first (404), then the item's `LineMaterialMovements` newest first (ties
  by id), at most 200, line numbers through `ApplyKitchenScope`, `Value` null without `Kitchen.Costing.View`. Proof `kv2 kr` KR.5.
- No new permission (catalog 213), no migration, no AMS0002 pragma.

## J (design J: auto codes, unique order, lendable reads)

Run on `design-j` from `INVENTORY-KITCHEN-J-PLAN.md` (web `design/j/`) with the owner's R1–R12. Proofs PROGRESS `## J`; runner
`node scripts/kproof/j/japi.mjs [s1 s2 s3 s4]`; web contract `docs/J-WEB-CONTRACT.md`.

- **Setup codes are server-generated, one place: `Inventory.Infrastructure/LookupCodes`** (`WH-`, `UOM-`, `GRP-`, `ATT-` + 4
  digits, one sequence each, read in the create transaction). Never taken from the client (a sent code is ignored), never
  changed by an update. Existing generators (items, meals, seasons, recipe versions, documents) are untouched; attribute-value
  codes stay typed (they build variant codes). A new setup lookup with a code joins `LookupCodes`.
- **Display order, one rule: `Inventory.Application/Features/Ordering/LookupOrder`.** Advisory key per lookup (groups reuse
  `CategoryTree.LockKey`), default max + 1, a taken order → 409 `Lookup.SortOrderTaken` (Args order, holder). The unique
  constraints `UX_SortOrder_<Table>` are raw SQL, `DEFERRABLE INITIALLY DEFERRED` (EF can't model them - the model keeps plain
  indexes, so `has-pending-model-changes` stays clean); a violation at COMMIT is mapped by constraint name in
  `GlobalExceptionHandler`. Reorder = `PUT …/reorder` per lookup in one transaction. **A new constraint named `UX_SortOrder_*`
  gets the same mapping automatically; a new ordered lookup takes its key and uses `LookupOrder`.**
- **Unit names are unique after trim / space fold / lower** (`UnitNames`, backstop index `UX_UnitsOfMeasure_NameNormalized`,
  also mapped by name).
- **Migrations `JAutoCodes`, `JUniqueOrder`, `JUnitNameUnique` are one-way for data (R12):** `Down()` drops only the new
  constraints, indexes, sequences and columns; renumbered orders, filled codes and suffixed names stay.
- **A setval inside a migration goes in a `DO $seq$ … PERFORM setval(…) … $seq$` block** - the idempotent production script runs
  it inside PL/pgSQL (the FamiliesV1 lesson, hit again in J-S1).
- Item reads `/items/{id}/stock-levels` (R2) and `/items/{id}/connections` (R4) are warehouse-scoped on every watched set.
- No new permission (catalog 213).

## INV3-UA (unit attribute on variants, lendable on create)

Spec `docs/INV3-UNIT-ATTRIBUTE-LENDABLE-PLAN.md` (U1–U12, L1–L6) with the owner's execution-plan review N1–N6. Proofs PROGRESS
`## INV3-UA`; runner `node scripts/kproof/inv3/run.mjs ua`. Release with web `inv3-unit-attr`.

- **A unit attribute (`ItemAttributes.IsUnit`) gives each variant its own stock unit.** Its values each name a unit
  (`ItemAttributeValues.UomId`, FK Restrict, `UX_ItemAttributeValues_AttributeId_UomId` filtered on not null); any other
  attribute's value names none. One rule, `UnitValueRules.CheckAsync` (Features/Items/AttributeFeatures.cs):
  400 `AttributeValue.UomRequired` / `UomNotAllowed`, 409 `UomDuplicate`, an inactive or unknown unit `Item.UomNotFound`.
  The kind changes only while the attribute has no values (409 `ItemAttribute.KindLocked`); a value's unit (like its code)
  is fixed once a variant uses it (409 `AttributeValue.UomLocked`).
- **A template names at most one unit attribute** (400 `Item.UnitAttributeDuplicate`). A variant's stock unit = its unit
  value's unit, else the template's: `VariantPlanner.StockUomOf`; `Item.CreateVariant` takes the unit as a parameter (the
  domain never looks at attributes). The preview carries each row's `stockUomId` / `stockUomNameAr`.
- **A unit-attribute template's own `StockUomId` is only its default** (still NOT NULL - every stock query reads it): changing
  it touches the template row only - no variant lock, open-work check or cascade (`ItemRules.HasUnitAttributeAsync`). The
  lending whole-unit rule still applies to it.
- **Lendable on create:** `CreateItemCommand.IsLendable` / `DefaultLoanDays` (validator = SetItemLendable's; days null when not
  lendable), plain item or template; set in the create transaction. Whole units are checked at create (the stock unit), at
  variant creation (each combination's unit - a lendable template refuses the whole batch), and when lending is turned on
  for a template (every variant's unit).
- **Never sum quantities across units (U11).** `StockBalanceRow` carries `stockUomId` / `stockUomNameAr`; a template row
  (`groupBy=template`) and any row of named items (`itemIds`) is one per unit. `ItemStockLevel` is one row per (warehouse,
  unit). A template's stock-ledger opening quantity is null when its variants have more than one unit (value kept). A
  warehouse/group total with no item filter keeps one row per key - its quantity already mixed different items (recorded).
  **A new read that groups a template's variants groups by stock unit too.**
- **Locks (N5):** `UpdateAttributeValue` takes the value row `FOR UPDATE` when its code or unit changes; `CreateVariants` reads
  the picked value rows `FOR SHARE` (sorted), after the template row `FOR UPDATE`.
- **Not done (U12):** conversions between variants («كرتونة الضحى = 10 كيس الضحى»), copying `ItemUoms` to variants, editing a
  template's attribute list after creation.
- AMS0002: no pragma added. Catalog unchanged (213).

## ITEM-ATTR (attributes on any item, lendable on create, optional attachments)

Owner decisions (2026-11-18, project thread «Rework item creation and lendable items»). Release with the web change.

- **An item with attributes is an ordinary stocked item.** INV3's D4 ("a template is never stocked") is retired: documents,
  purchase orders, retirement quantity lines, reorder levels, adjustment load-lines and kitchen extras accept it; the
  `kind=Stock` filter returns every item. `IsTemplate` now only means "has attributes" (the web says «صنف بمتغيرات»);
  `ItemErrors.IsTemplate` is no longer raised. Variants stay optional separate items with their own balances.
- **Create has no template choice:** `CreateItemCommand` lost `IsTemplate`; an item is a template iff `attributeIds` is not empty.
- **Attributes are added or removed at any time** - `POST /api/inventory/items/{id}/attributes {attributeId}` and
  `DELETE /api/inventory/items/{id}/attributes/{attributeId}` (`Products.Update`), stock on hand included, with no change to
  the item's stock, documents or history. Item rows `FOR UPDATE` first; a variant takes none (`Item.VariantNoAttributes`);
  at most 5, one unit attribute; removal refused while a variant uses it (`Item.AttributeInUse`; `ItemAttributeRef.InUse` on
  the item read); the last one leaving an item with no variants makes it plain again. Removing the link row is a recorded
  BR-007 configuration exception.
- **The stock-ledger report's `templateId`** takes in the item's own rows as well as its variants'.
- **Attachments are optional:** `Lending.PledgeRequired` defaults to false (seeder and readers); migration
  `ItemAttrOptionalPledge` turned it, and `Inventory.RequireDistributionProof`, off on existing databases. Both stay
  switchable in the settings page.

## HR-REDESIGN (HR keeps employees, departments, roles and permissions)

Owner decisions (2026-11-19, project thread «Redesign HR and Identity»): D1 delete the listed features, D2 their data stays
in the database, hidden from the app (BR-007), D3 the password-policy values are still enforced, D4/D5 are web-only. Branch
`claude/project-thread-mnadrz` in both repos; release API and web together. Proofs in PROGRESS `## HR-REDESIGN`.

- **Removed from the app:** leaves (all routes, handlers, the plan-end of LEAVE-2), job titles, contract types, the
  password-policy routes (`/api/policy/password`), employee files (profile image and contracts), the `Identity.AccessPolicy.*`
  constants. The LEAVE-2 / H9 / H13 / H14-H17 / FIX-1 D3 / FIX-3 F2 / FIX-4 text above is history.
- **Unmap, never drop.** The entities are gone from the EF model; the three migrations (`HrRemoveLeaves`,
  `HrRemoveJobTitlesContractTypes`, `HrRemoveEmployeeFilesAndPolicy`) have empty bodies except that `JobTitleId` and
  `ContractTypeId` became nullable (new employees no longer fill them). Tables, rows, the files on disk and
  `AspNetUsers.ProfileImageFileId` all stay.
- **Password policy:** the `Security.Password*` settings rows are still seeded and still read by change/reset/grant; only the
  page and its routes are gone. A value is changed in the database until a settings screen returns.
- **Permissions:** catalog **197** (`HrPermissionSource.ExpectedCount` 22, 16 fewer than before). `Seed.HrRedesignCleanupV1`
  (`HrRedesignCleanupSeeder`, after `RoleClaimSeeder`) deleted the 16 removed names (8 leave, 4 file, 2 password policy,
  2 access policy) from role claims, user claims and overrides, once, logging the count per table - the FIX-5 rule for a
  removed permission. Role claims: Admin 197, HR 15, Manager 1, Employee 0. Counts live in `lib.mjs`, `cloud-verify.sh`,
  `cloud-fresh-check.sh`, `deploy/migrate/expect.env`.
- **Event types stay** (K0): the leave integration events are `[Obsolete]`, never deleted. Their resx entries stay too.
- **Proofs that used removed routes** (rv1 3/6/7, rv6 10, the job-title / contract-type refs in the fixtures) were removed or
  moved to employee routes; `da1` 7 now expects no HR leave activity.

## LH (the official letterhead on every export, edited in settings)

Owner request (2026-11-25): every PDF, Word and Excel export carries the official letterhead, and its values are edited in
the app. Branch `claude/project-thread-5wpgn9` in both repos; release API and web together. Proofs in PROGRESS `## LH`.

- **One record, one source:** `BuildingBlocks.Documents.OrganizationBranding` (Arabic lines right, the logo centre, the
  `*Latin` lines left; «المشهرة برقم … لسنة …» in Arabic-Indic digits - the only Arabic-Indic digits in the app) read through
  `IOrganizationBrandingSource` (Hr's `OrganizationBrandingSource`: the saved row, cached 5 minutes in a singleton and
  dropped on every save; the defaults from `OrganizationBranding.From(configuration)` while nothing is saved). **Every
  export calls `GetAsync` per request** - never `OrganizationBranding.From` at a call site, or a saved change is ignored.
- **Storage:** `hr.organization_profile` (one row, fixed id) and `hr.organization_logos` (bytes ≤ 1 MB, PNG/JPEG checked by
  `FileSignatures` + `ImageInfo`); a new logo is a new row, the old one stays (BR-007); reset = `LogoId` null (the default
  navy Rowad letterhead logo, `DocumentAssets.RowadLetterhead`). Migration `OrganizationLetterhead`.
- **Routes `/api/organization/letterhead`:** GET (any signed-in caller - the web print header reads it), PUT
  (`Settings.Update`), `GET|PUT|DELETE /logo` (GET signed-in, the writes `Settings.Update`). Code `Organization.LogoInvalid`.
- **Designs:** PDF and Word = design A (the letterhead, a contact line, the name as a diagonal watermark); Excel = design B
  (the navy band: Arabic name right, English left, the ministry and registration lines under them, each half widened to fit
  its text; the printed page header is the letterhead). The faded Rowad mark is the sheet background only with the default
  logo - an uploaded logo gets no background.
- **WM (2026-12-17) - the watermark is the logo itself, faded; the name watermark and the Rowad-only sheet mark are gone.**
  One routine, `BuildingBlocks.Documents.LogoWatermark` (any logo - default or uploaded, PNG or JPEG): an SVG filter turns
  the logo into navy at 7 % opacity, rasterised once by QuestPDF and cached by the logo's SHA-256. `Png` = transparent
  (PDF: `page.Foreground()`, centred; Word: a VML picture in each header, behind the text), `SheetPng` = the faded logo
  centred on a 2400×1600 white canvas (Excel: the sheet background - Excel tiles it, and never prints it; the printed
  header already carries the logo). Never draw a second watermark elsewhere.

## FIX (the owner's fix plan: S1, I1–I5, K1–K5, S2 / V1 / B1)

Branch `claude/project-thread-2ig5xr` in both repos; release API and web together. Proofs in PROGRESS `## FIX`; runners
`proofs/run.mjs fixs1 fixid`, `kv2/run.mjs kfix`.

- **S1 — one late rule for Monthly sponsorships: `SponsorMonthData.LateMonths`** (a past month with a remaining, or the current
  month past the sponsor's grace day; `Days` from month start + grace). R-S1, R-S2, R-S4, the finance dashboard tile and the
  `fOver` badge (`GET /api/finance/sponsorships/overdue-count`, `SponsorshipOverdue.CountAsync`) read it beside the legacy
  installments (`OverdueInstallments`, unchanged). The SPM note "R-S1..R-S4, the tile and the badge are legacy-only" is history.
  A sponsor payment (`IsSponsorPayment`) is collected cash in `SponsorshipMoney`. Shapes only gain appended fields (`Model`,
  `Month`, `Sponsorships`, `Monthly*`, `OverdueSponsorMonths*`).
- **I2 — `OverrideExpiryJob`** sweeps lapsed overrides every minute (`ExpirySwept` + security stamp). Correctness still never
  depends on it (`IsExpired` on read).
- **I3 — the audit log `GET /api/audit` (`Identity.Audit.View`, Admin only, not dangerous).** A module shows its own rows
  through `BuildingBlocks.Auditing.IAuditRedactor` (renames + sensitive rows); Beneficiaries' `FamilyAuditRedactor` uses
  `AuditEntityNames` and the family history's Health rules - a new sensitive entity joins it, never the log handler. The filter
  is the actor (`ActorId`), so no scope gate. **Catalog 198** (`HrPermissionSource.ExpectedCount` 23; Admin 198).
- **I4 — `GET|PUT /api/settings/password-policy`** edits the seven `Security.Password*` rows (Settings.View / Update);
  `/api/policy/password` and `Identity.PasswordPolicy.*` stay removed. `Setting` is `IAuditable`.
- **K1 — the sponsor letter is built only from `GetSeasonReportHandler`'s answer** (frozen / live / redacted) - a new figure goes
  into the season report first. Kitchen.Application references `BuildingBlocks.Documents`.
- **K3/K4 — every kitchen row report** reads set-based through `ApplyKitchenScope`, pages optionally, redacts money without
  Costing.View, and answers `?format=csv` through `ReportEndpoints.Rows` (`Kitchen.Reports.Export` checked before the query;
  `KitchenReportCsv` columns = the web registry's labels; its Arabic tables are twins of web `util/enum-labels.ts`).
- **K5 — the delete token is required** (409 `Delete.TokenRequired` with the preview); proofs that execute a delete send
  `previewToken(...)` (kv2lib).
- **B1 — `/api/beneficiaries/*` answers 410** (`BeneficiariesGoneEndpoints`, `replacedBy: /api/families`); never map a route
  under it again. Scripts create / read families through `familyBody` / `familyUpdateBody` / `legacyFamily` (proofs/lib.mjs).
- **AMS0002:** no pragma added (the job reads overrides through their own set and employees through `UserManager`).

## SE (sponsorship engine: programs, commitments, enrollments - phase 1)

Branch `claude/project-thread-gwv6a0` in both repos; plan «خطة محرك الكفالات» (owner answers + the 16 approved
recommendations). Release API and web together. Proofs PROGRESS `## SE-1`; runner `prg1`.

- **A program (`fin.Programs`, `PRG_`) belongs to one fund** and goes Draft → Planned → Active → Closed (a reason). Its
  fund is locked once it has commitments or enrollments. Items (`fin.ProgramItems`) name a V3 item + warehouse; a goods
  program needs one to activate. Every write takes the program row `FOR UPDATE` first (`ProgramRules.LockAsync`, before any
  tracked read), so target, close and enrollment checks serialise. History: `fin.ProgramEvents` (one writer,
  `ProgramRules.Record`).
- **Commitments (`fin.ProgramSponsors`):** Fixed = the monthly amount; PerBeneficiary = amount × Σ its live shares ÷ 100.
  One live commitment per (program, sponsor); a sponsor must be a donor, active. What a commitment owes in a month comes
  only from `ProgramRules.Required` (Active and inside its months, else 0).
- **Enrollments (`fin.ProgramEnrollments`) + shares (`fin.EnrollmentShares`):** live shares ≤ 100 % (400
  `Program.SharesOverHundred`); the rest is the program's pool. At the target, a new enrollment waits and a waiting one is
  not activated (409 `Program.TargetReached`). Exit needs a reason and a settlement: `ToPool` or `ReduceSponsor` (each
  unlinked Fixed sponsor's amount drops by its part). Exit, a commitment's end, and a linked sponsorship's end retire the
  live shares.
- **Monthly sponsorships live in their fund's default program** (`IsDefault`, one per fund, created on first need under the
  advisory key tag `0x5047` "PG"). One routine, `ProgramLinks.SyncAsync`, runs after every Model-2 write (create, activate,
  amend, suspend, resume, cancel, complete): a PerBeneficiary earmarked commitment + an enrollment + a 100 % share,
  following the sponsorship's status (Suspended → Paused, Completed/Cancelled → Ended/Exited). A linked commitment or
  enrollment is changed only through its sponsorship (409 `Program.CommitmentLinked` / `Program.EnrollmentLinked`). The
  `SEPrograms` migration links existing Model-2 rows with the same mapping. **A new Model-2 write path calls `SyncAsync`.**
- **Families:** a restructure moves live enrollments with the family (`FamilySponsorshipRetarget.MoveEnrollmentsAsync`);
  the usage probes count unlinked enrollments («تسجيلات في برامج»), a person's live ones block death / leaving, and a need
  line named by a live enrollment can't be closed.
- **Permissions:** `Finance.Programs.View`, `.Manage`, `.Enroll`, `.Orders`, `.Approve` (the last two gate phase 3); catalog 203. Grants by
  marker step in `FinanceRoleSeeder`.
- **AMS0002:** no handler-class pragma. Finance non-handler list + `ProgramCommands.NameFreeAsync` (org-wide name check,
  bool only), `ProgramLinks.SyncAsync` (the caller loaded the sponsorship through its fund scope), and the enrollment move
  inside `FamilySponsorshipRetarget`'s existing system-inbox block.

### SE-2 (support entries and the due list)

Proofs PROGRESS `## SE-2`; runner `prg2` (8 proofs). Migration `SESupportEntries` (Finance).

- **A support entry (`fin.SupportEntries`) is what one enrollment receives:** Cash = an amount; Goods = a quantity of one of the
  program's active items (whole numbers when the item's unit takes no fractions). Optionally one open need line of the enrolled
  family (`INeedLineDirectory.CheckAsync`, Health applied). Frequency OneTime / Daily / Weekly / Monthly / Yearly from a start
  date, an optional end date (none on a OneTime). Active ↔ Paused → Ended; never deleted - `end` sets the end date. Entries go
  only on unlinked enrollments (a monthly sponsorship's is changed through the sponsorship); exiting an enrollment ends them.
- **One occurrence rule, `SupportSchedule.Occurrences`** (Finance.Domain, pure): occurrence k is always counted from the start
  (Monthly = `start.AddMonths(k)`, so the 31st stays the month's last day). Nothing is stored per cycle - the due list is
  computed over any range ≤ 366 days (`GET /api/finance/programs/{id}/due?from&to&listedOnly`, ≤ 10,000 rows).
- **Due-list order:** family priority rank (none last), then urgent need lines, then the due date, family number, entry id.
  Availability runs down that order: cash against the fund's active accounts (balance − `PendingOutflowAsync`), goods per
  (item, warehouse) against `ActualQty − Draft SI quantity`. A goods row's value = the program price, else the item's
  moving-average rate. `listedOnly` = rows whose listing day (due − the program's lead time) has come.
- **Inventory contract growth:** `IStockAvailabilityReader` (balances + Draft issue lines, two queries). Beneficiaries:
  `IFamilyDirectory.GetPrioritiesAsync`, `NeedLineRef.IsUrgent`. `FinanceNeedLineUsageProbe` counts support entries, so a line
  with a running entry can't be closed or deleted.
- **AMS0002:** no handler-class pragma. Inventory non-handler list + `StockAvailabilityReader.GetAsync` (org-wide by design:
  Finance names only its programs' own (item, warehouse) pairs; quantities and rates only).

### SE-3 (orders, money in, the late-sponsor rule, delivery)

Proofs PROGRESS `## SE-3`; runner `prg3` (9 proofs). Migration `SEProgramOrders` (Finance): `fin.ProgramOrders` (`PGO_`,
`fin.pgo_number_seq`), `fin.ProgramOrderLines`, `fin.ProgramOrderCharges`; `FinancialTransactions` gains `ProgramId` and
`ProgramOrderLineId`.

- **Money is counted in one place, `ProgramFunding`** (computed on read, never stored): money in = the program's approved,
  unreversed contributions (Income with `ProgramId`, recorded through `POST /{id}/contributions`, PendingApproval); money out =
  cash lines still counting (active, payout not rejected / cancelled / reversed); a sponsor's balance = contributed − charged;
  pool = in − out − earmarked sponsors' positive balances. The due list, order creation and `GET /{id}/funding` all use it.
- **The late-sponsor rule (owner decision):** an earmarked, unlinked commitment's live share is charged its part; what his
  balance can't cover is a debt the pool advances - only when the pool holds the whole advance plus the unshared rest, otherwise
  the row is Held (409 `Program.OrderRowHeld`). Funding words: Sponsor / Pool / PoolAdvance / Stock / Held. Goods: the item's
  warehouse stock (actual − Draft issues − goods on Prepared orders).
- **Orders:** picked due rows of one kind (≤ 500; a row on a live order → 409 `OrderRowTaken`), or an emergency order (one
  enrollment, a reason). Prepared → Approved (a different person, `Finance.Programs.Approve`, 409 `OrderSelfApproval`) →
  Completed; Cancel only while Prepared (rows freed). Cash approval writes one PendingApproval expense per line (account +
  category required); goods approval may edit each line's unit value and enqueues `ProgramGoodsIssueRequested` (Inventory
  contracts; never rename, move or shrink - K0), whose inbox handler makes one Draft family SI per (family, person,
  warehouse) group, `ExternalRefType = "ProgramOrder"`, idempotent on the group id. `IProgramIssueReader` reads those issues back.
- **A program document is changed only from the program:** `UsesSystemPath` includes `ProgramId`, the generic editor
  refuses it (409 `Program.DocumentLocked`); reject / reverse still work and a rejected payout stops counting.
- **Delivery:** Delivered needs a proof file (`FileSignatures`) and the line paid (expense Approved and not reversed, or the SI
  Submitted - else 409 `NotPaidYet`); NotReceived needs a note; once only. The order completes when every line is confirmed.
- **A program can't close with a Prepared or Approved order** (409 `Program.HasOpenOrders`).
- **AMS0002:** watched set + `ProgramOrder` (positive control run). No handler-class pragma. Finance non-handler list +
  `ProgramFunding.LoadAsync` (the caller loaded the program through its fund scope). Inventory non-handler list + `ProgramIssueReader` (org-wide by design: Finance names only its own groups;
  number and status only), `ProgramGoodsIssueRequestedHandler.HandleAsync` (system inbox reaction).

### SE-4 (in-kind supply, statement, reminders, forecast, dashboard, timeline)

Proofs PROGRESS `## SE-4`; runner `prg4` (7 proofs). Migration `SEProgramInsight` (Finance): `fin.ProgramGoodsContributions`.

- **In-kind supply (`POST /{id}/goods-contributions`, Programs.Manage):** a sponsor with a commitment on the program brings a
  quantity of one of the program's active items. Unit value = the given one, else the program price, else the item's stock
  rate (none → 400 `Program.UnitValueRequired`). The program row is locked first. `ProgramGoodsDonated` (Inventory.Contracts;
  never rename, move or shrink - K0) makes a Draft Donation PR in the item's warehouse (`ExternalRefType` = the donation ref,
  idempotent on the contribution id).
- **Goods are counted in one place, `ProgramGoodsCounting`** (computed on read): Counted once the receipt is Submitted, Void
  once cancelled, Pending otherwise. Only Counted goods count toward a sponsor (statement, reminders, dashboard).
- **Statement / reminders / forecast / dashboard** read `ProgramRules.Required`, `ProgramCash` (approved, unreversed
  contributions) and `ProgramGoodsCounting` - never a second copy. Statement range ≤ 24 months (default the last 6);
  `hideNames` shows «أسرة n» and no ids. Reminders run from the commitment's start (≤ 24 months back); the web builds the
  WhatsApp link. Forecast 1..6 months. The timeline is fund-scoped through the enrollments.
- **AMS0002:** no handler-class pragma. Inventory non-handler list + `ProgramGoodsDonatedHandler.HandleAsync` (deleted in REVIEW-2026-12 phase 2; system inbox
  reaction); `ProgramIssueReader.GetDonationsAsync` sits in its existing block.


## SEC-3 (tokens, cookies, sessions)

Owner decisions (2026-11-30): the refresh token goes in an HttpOnly cookie and the access token stays in memory; a session
lasts one work day. Plan: the Claude Doc «Security review» (section «Implementation plan»). Branch
`claude/project-thread-2pbuhv` in both repos; **release API and web together** (the web reads the new contract). Proofs:
runner `sec3` (9).

- **The refresh token never appears in a response body or a request body.** It is the cookie `ams_rt`
  (`Hr.Infrastructure/Authentication/AuthCookie`): HttpOnly, SameSite=Strict, Path `/api/auth`, Secure outside Development
  (and on any HTTPS request), expiring with the token. Login and refresh answer `AuthSessionResponse` (access token, its
  expiry, `sessionExpiresAt`, `mustChangePassword`); a failed refresh deletes the cookie. `/api/auth/revoke` is gone:
  `POST /api/auth/logout` (anonymous - it works after the access token expired) deletes the cookie and revokes every token
  of that session.
- **Origin rule:** login, refresh and logout refuse a request whose `Origin` is neither the API's own origin nor one of
  `Cors:AllowedOrigins` (403 `Auth.OriginNotAllowed`). No Origin = a script, allowed (it has no browser cookie). CORS now
  `AllowCredentials`; Development allows `http://localhost:4200`.
- **Sessions:** every refresh token row carries `SessionId` and `SessionStartedAt` (migration `HrSecuritySessions`; the
  backfill revoked every active token, so everyone signs in again once). A token expires at the earlier of now + `Auth:IdleMinutes`
  (30) and start + `Auth:SessionMaxHours` (10); rotation keeps the session; an expired token is 401 `Auth.SessionExpired`.
  `JwtSettings:RefreshTokenExpiryDays` is gone. The start is stored to whole seconds (PostgreSQL keeps microseconds).
- **Login throttle per address** (`LoginThrottle`, raw table `hr.login_throttles`, not an EF entity): `Auth:IpFailureLimit`
  (30) failures in `Auth:IpFailureWindowMinutes` (15) block that address for the window, with the same
  `Auth.InvalidCredentials` answer even for the right password. Failures are written through an isolated scope (the
  decorator rolls back a failure - the H3 rule). Identity lockout still covers each account. The address is
  `Connection.RemoteIpAddress` after `UseForwardedHeaders` (production trusts the docker network). Pruning drops rows older
  than a day. A proof uses its own `X-Forwarded-For` (loopback is a trusted proxy) so the suite's logins are never blocked.
- **No API answer is cached:** every `/api` response gets `Cache-Control: no-store` unless its route set its own header
  (the letterhead logo keeps `no-cache`). Caddy answers 404 to `/health/ready` from outside (the deploy calls it inside the
  container).
- **The seed password is first-boot only:** `AMS_SEED_ADMIN_PASSWORD` is optional in `compose.prod.yml`; the API logs a
  warning while it is set and the admin exists. Delete it from `.env` after the first boot (`docs/DEPLOY-HOSTINGER.md`).
- **AMS0002:** Hr handler-class pragmas are now **3** (CreateEmployee, GetMyProfile, ChangePassword); the
  `RevokeToken` pragma is gone (the logout command carries only the cookie's token, no `EmployeeId`).
- `rv2` proof 6 reads the cookie. `rv2` proof 4 still posts to the INV2 `stock-entries` route INV3 removed (404) - a
  pre-existing failure, not SEC-3's.

## SPN (the sponsorship engine rebuilt in Beneficiaries; the old Finance sponsorships and SE programs removed)

Plan «خطة إعادة بناء محرك الكفالات» (owner decisions 1-15; memory: no notifications, no lead time, no fund reservation).
Branch `claude/project-thread-0w1ff4` in both repos; release API and web together. Proofs PROGRESS `## SPN`; runners `spn1`
… `spn5`. **The SPM, SE and FIX-S1 sections above, and every Finance text about `Sponsorship`, installments, sponsor
months, programs, `SponsorshipLedger`, `ProgramLinks` or the late rule, are history.**

- **Where it lives:** the Beneficiaries module, schema `spn` (12 tables: Needs, NeedCosts, DurationTypes, Sponsorships,
  SponsorshipMembers, MemberAmounts, Assignments, Payments, Orders, OrderLines, Events, Settings), routes `/api/spn/*`
  (`Beneficiaries.Infrastructure/Endpoints/SpnEndpoints.cs`), handlers `Beneficiaries.Application/Features/Spn`. It never
  writes a Finance or Inventory table: goods leave through the existing `ProgramGoodsIssueRequested` event (Inventory inbox → a Draft family SI, `ExternalRefType` = the sponsor-order ref; the event keeps its SE name, K0),
  and Finance is untouched (owner decision 15 - linking money to accounts is a later Finance step).
- **One sponsorship record, two kinds:** Direct (one sponsor carries the actual cost of one or more beneficiaries) and Batch
  (several members, each Fixed - an amount into the pool - or Responsible for named beneficiaries at their actual cost). A need
  (one-off or recurring every configurable duration from its due date) is approved, then assigned. A cost or amount change
  applies to future dues only, and only once approved (`NeedCosts` / `MemberAmounts` rows with an effective date).
- **Dues are computed on read, never stored: `SpnDues.LoadAsync`** (the one place); coverage FIFO by `SpnCover.Apply`
  (late = uncovered and its day + grace before today; advance = paid beyond required). Never re-spell either.
- **Fund money: `SpnFunds.FiguresAsync`** = approved payments in − executed / completed CASH orders out (goods come from stock).
  No reservation: executing a cash order checks the fund's balance under the advisory key `SpnFunds.KeyFor(fundId)` (tag
  `0x5346` "SF") and refuses when short. Every sponsorship has a fund (chosen, or created for it by default).
- **Locks:** row locks through `SpnRules.LockAsync(db, "<Table>", ids)` (`FOR UPDATE`, id order) before any tracked read of
  that row; the fund key before money is checked. An approval is maker-checker (a different person).
- **History:** `spn."Events"` is insert-only for `ams_app` (`REVOKE UPDATE, DELETE` in the migration and `99-grants.sql`); one
  writer, `SpnRules.Record`.
- **Family links:** `SpnFamilyProbes.cs` registers the usage probes (family / person delete, death or leaving, move or merge,
  need-line close) and `IFamilySponsorshipReader` (the families list's «مكفولة» counts); a supplier with a live sponsorship
  can't become a Vendor. An inactive family ends its live needs.
- **Scope:** org-wide by owner decision - the engine adds no AMS0002 watched set (the SE program names were removed from
  `ScopeAnalyzer`). Two per-method pragmas in `SpnFamilyProbes.cs` (org-wide counts, one supplier's numbers).
- **Permissions** (Beneficiaries): `Sponsorships.View/Manage/Export/Settings`, `SponsorNeeds.Approve`,
  `SponsorPayments.Record/Approve`, `SponsorOrders.Prepare/Approve`; granted once by `Seed.FinanceRolesV5` and the inventory
  seeder's SPN step.
- **The removal (SPN-REMOVE, owner: "start clean, keep suppliers and sponsors"):** Finance migration
  `SpnRemoveOldSponsorships` drops the 19 sponsorship / program tables, 4 columns, 3 sequences and 3 functions (its `Down`
  throws - restore the pre-removal dump). `Seed.SponsorEngineCleanupV1` (`SponsorEngineCleanupSeeder`) deleted the 8
  `Finance.Sponsorships.*` / `Finance.Programs.*` names from role claims, user claims and overrides (the FIX-5 rule). Kept, on
  purpose: suppliers and sponsors, the old sponsor-payment and program income / expense documents and their ledger rows (now
  plain documents), the `SPONSOR` category, `NeedCategory.IsSponsorable`. Event types stay compiled (K0).
- **Retired checks:** `fin_sponsorship_check.sql` (both copies, kept identical) is a no-op so an older `checks.sh` still runs;
  `run.mjs` `RETIRED` lists fin5, fixs1, spm and prg1-prg4; a single proof of a mixed runner that used a removed route is
  listed in `lib.mjs` `RETIRED_PROOFS` (`{ runner: { id: reason } }`) - the suite logs it as RETIRED and skips it.
- **Counts:** catalog **204**; Admin 204, FinanceManager 42, Accountant 24; `fin` 26 tables, 11 sequences (`lib.mjs`,
  `cloud-verify.sh`, `cloud-fresh-check.sh`, `deploy/migrate/expect.env`).

- **SPN review fixes (`## SPN-RV` in PROGRESS; runner `spn6`):**
  - **Pauses are spans:** a suspension removes the dues from its day until the resume (`SpnDues.PausesAsync` / `Paused`,
    read from the sponsorship's events); resume the same day brings them back. Never stored per due.
  - **What has passed stays as it was:** close, end assignment, end need, end member and a member amount's start date are
    refused before today (400 `Spn.DateInPast`). The domain no longer clamps a date silently.
  - **Ending a member keeps his assignments naming him** (`SpnLifecycle.EndMember`, synchronous): his dues up to his end stay
    his, the dues after it go to the pool through the dues rule (a responsible sponsor not active that day).
  - **Reassigning an assignment that already ran splits it:** the old row ends yesterday on the old member, a new row starts
    today on the new one (an assignment that starts today or later is changed in place).
  - **A medical need's title is hidden on every read** without `Members.Health` («احتياج مخفي», `SpnReads.HiddenNeedIdsAsync`,
    fail-closed): the needs list, the member statement, the due list, order lines, reports; the needs search does not match
    its title. A new read that shows a need title goes through it.
  - **Sponsors:** `GET /api/spn/sponsors`, `/sponsors/facets`, `/sponsors/{id}` (`Beneficiaries.Sponsorships.View`) - the
    sponsors list the web reads (replacing the removed Finance sponsor reads).
  - **The person probe** also lists open orders (Prepared / Approved / Executed) with a Pending line for the person, so a
    person waiting for a delivery can't die or leave silently.
  - **Money:** a need's direct amount is rounded to 2 dp; a total above 10,000,000 or a quantity above 1e9 → `Spn.AmountInvalid`.
    A cash line confirmed «لم يُستلم» stays spent in the fund figures (documented, not subtracted).
  - **Deviation, recorded:** a member amount change has no maker-checker step; it applies from its date (today or later).

## KD (the kitchen as an independent department)

Owner decisions 2026-12-01 (plan doc «Kitchen as an independent department — detailed plan»). Branch
`claude/project-thread-howtkm` in both repos; release API and web together. Proofs PROGRESS `## KD-*`; runner `kv2 kd`.

- **KD-1 - materials before approval, one place: `Features/Production/RequestMaterials.cs`.** `RequestMaterialsPlanner.BuildAsync`
  is the request's supply split: `LineReadiness.AllocateAsync` (a Draft line's requirement from its recipe version is passed
  as an extra - `AllocateAsync`'s `extras` parameter), then each line's need over the main warehouses, largest available first
  (balance − what waits to be dispatched), the rest to buy. `PricesAsync` is the one price rule: a request override →
  the V3 moving-average rate → the E4 estimate → none (`PriceSources`). `GET /production-requests/{id}/materials`
  (`Production.View`, any status) reads it; money redacted through `CostVisibility`. Approval's automatic supply (KD-2) uses
  the same planner - never a second split.
- **New tables:** `kit.ProductionRequestPriceOverrides` (one per request + item, price > 0) and `kit.ProductionRequestCostSheets`
  (one per request, jsonb) - both in `DeletePlan.Order` and pulled in by the request's planner.
- **AMS0002 (KD):** no handler-class pragma. Kitchen non-handler list + `RequestMaterialsPlanner.BuildAsync` (the caller loaded
  the request through `ApplyKitchenScope`).
- **KD-2 - approval asks for the supply, one place: `Features/Production/RequestSupply.CreateAsync`** (called by
  `ApproveProductionRequest` after the first readiness refresh; `?supply=false` skips it - the older proofs use it before asking
  by hand). It runs `RequestMaterialsPlanner.BuildAsync` and makes:
  - one material request (`KMR_`, Submitted) per (line, source warehouse); a line's purchase part goes on its FIRST request
    (merged into that item's row, `MaterialRequestLine.AddPurchase`), or on a purchase-only request whose source is the store;
  - **one transfer Draft per source warehouse, shared by its requests** (`ExternalRefType` KitchenMaterialRequest, the first
    request's id); posted lines are linked back to their rows by position;
  - **one PO per production request**: `KitchenPurchaseRequested` with `ProductionRequestId` / `ProductionRequestNumber`
    (nullable, appended - K0), Source `KitchenRequest`; Inventory creates the Draft PO (`PurchaseOrderSource.KitchenRequest = 6`,
    `ExternalRefType` KitchenRequest) delivered to the kitchen store, one line per item summed, priced through `PricesAsync`.
  The manual buttons (request a line / a request) still work.
- **A transfer can be shared by several requests.** Every reader of a request's transfer filters to the request's own rows
  (`TransferLines.OwnLinesAsync`; the card, the reports); receiving one transfer serves every request on it (a row of a closed
  line or a Cancelled request becomes a `Released` movement - shared stock); cancelling one request cancels the Draft transfer
  only when no live sibling shares it; deleting one plans its siblings with it; the PO inbox handlers serve every request on the PO.
- **AMS0002 (KD-2):** no handler-class pragma. Kitchen non-handler list + `RequestSupply.CreateAsync` (the caller loaded the request
  through its kitchen gate) and `MaterialRequestCancel.CancelAsync` (reads sibling requests sharing the transfer; the caller loaded
  the request through its kitchen gate).
- **KD-3 - a kitchen-raised PO takes two approvals.** Draft → `POST /api/inventory/purchase-orders/{id}/kitchen-approve`
  (`Kitchen.Purchases.Approve`, warehouse view scope; an active Vendor on the order or in the body, per-line estimates
  optional) → `KitchenApproved = 7` (open) → the send, which for a kitchen-raised PO (`Source != Manual`) is the finance
  approval: `Inventory.PurchaseOrders.FinanceApprove` (dangerous; FinanceManager + Admin, never InventoryManager), org-wide,
  409 `KitchenApprovalRequired` from Draft, 409 `SameApprover` for the kitchen approver, 403 `FinanceApprovalRequired` to a
  holder of Manage alone. A manual PO keeps one step on Manage. FinanceApprove also reads every kitchen-raised PO. Every
  open-PO status list includes 7 (`PurchaseOrderStatuses.Open`). Catalog 207. **Owner (2026-12-02): an Admin (`Identity.Roles.AssignPermissions`) may give both approvals; everyone else still needs two people.** Migration `KD3KitchenApprovedPurchaseOrder`.
  Proofs send kitchen POs through `kv2lib.kitchenApproveAndSend`.
- **KD-4 - the kitchen receives its own PO: `POST /api/kitchen/purchase-orders/{id}/receive`** (`Kitchen.Purchases.Receive`,
  JSON or multipart `payload` + optional `file`). One PR with the real price per line and the invoice as a Proof attachment,
  through `IKitchenStockPosting.ReceivePurchaseAsync` (PO row `FOR UPDATE`; the PO must be the kitchen store's and Sent /
  PartiallyReceived; `DocumentPosting` runs every Inventory receipt rule). The kitchen is read from the PO's warehouse
  (`WarehouseRef.KitchenId`) - never from `KitchenSite.StoreWarehouseId`, which is only a cache and may be null. Line
  attribution and readiness stay with the `PurchaseOrderReceived` inbox handler.

- **KD-5 - request prices and the cost sheet, one place: `Features/Production/RequestCostSheet.cs`.** An override
  (`PUT|DELETE /production-requests/{id}/prices/{itemId}`, `Kitchen.Costing.Manage`) is costing only - the materials read and the
  cost sheet, never a V3 rate, stock value or PO estimate; refused once the request is closed (409 `ProductionRequest.Closed`).
  The sheet's price order is Override → Invoice (net PO receipt value ÷ qty) → Stock (consumed value ÷ qty) → None; it is built
  live by `RequestCostSheets.BuildAsync` and frozen once by `TryFreezeAsync` when every line is Produced / ClosedShort /
  Cancelled (called from `LineClosing.FreezeAsync` and the line cancel - a new path that closes a line calls it too). Money is
  redacted on read without `Costing.View`. AMS0002: Kitchen non-handler list + `RequestCostSheets.BuildAsync` (the caller loaded
  the request through `ApplyKitchenScope`, or is a line close that passed its kitchen gate).
- **KD-7 - a request counts stock only in its kitchen's own store (owner, 2026-12-02).** `RequestMaterialsPlanner.BuildAsync`
  takes each line's need from the kitchen store (`LineReadiness.AllocateAsync`) and buys the rest; the main warehouses are never
  part of the plan, so the materials read shows no «من المخازن» and approval raises no transfer - one purchase-only material
  request per line (source = the store) and one PO for the request. The KD-2 transfer bullets above apply only to the manual
  «طلب مواد» of a line (`SupplyPlanner` / `MaterialRequester`) - history since KD-8.
- **KD-6 - the kitchen reads its fund only through `Finance.Contracts.Funds.IKitchenFundReader`** (Finance implements it; the
  Kitchen fund's balance, the kitchen's waiting expenses, a season's spend net of reversals, and the expenses of given purchase
  receipts). `GET /api/kitchen/fund` (Costing.View, kitchen scope) and `GET /production-requests/{id}/timeline` (Production.View,
  money redacted) use it; a new kitchen money read from Finance grows that contract, never a direct `fin` query. AMS0002: Finance
  non-handler list + `KitchenFundReader` (one block, org-wide by design).
- **KD-8 - price and manual supply also come only from the kitchen store (owner, 2026-12-02).**
  `IKitchenStockPosting.GetRatesAsync` = the kitchen store's own V3 rate (> 0, its last one while the balance is 0); never another
  warehouse's - an item the store never held has none. The price order everywhere (`RequestMaterialsPlanner.PricesAsync`, the
  extras preview, run and line costing) is override → store rate → E4 → none. The manual «طلب مواد» (`SupplyPlanner` /
  `MaterialRequester`) offers no main warehouse: `FromMain` 0, the store's shortfall is bought (purchase-only material request,
  source = the store, `KitchenPurchaseRequested`); `sourceWarehouseId` is ignored. The main → store transfer path stays for
  proofs only through `POST /api/kitchen/dev/line-transfer` (Development, `Kitchens.OperateAll`).

## KD-N (names instead of codes on production requests and lines)

Owner request (2026-12-02). Branch `claude/project-thread-lzq6zx` in both repos; release API and web together. Runner `kv2 kn`.

- **A production request has a required Arabic name** (`ProductionRequests.NameAr`, ≤ 120). Create without one names it
  after its kitchen and period («<المطبخ> — dd/MM/yyyy» or «… — dd/MM إلى dd/MM»); the update keeps the name when none is
  sent and refuses a blank one. Migration `KDNames` backfills existing requests with the same rule.
- **A production line may have its own name** (`ProductionLines.NameAr`, optional, `PUT /production-lines/{id}/name`,
  `Production.Create`, any status). Reads carry `NameAr`, `RequestNameAr` and `DisplayNameAr` (the line's name, else its
  meal's). `GET /production-lines/names?ids=` (≤ 200, kitchen scope) resolves names for the web; the request timeline
  answers the request name and each line event's name.
- The request list takes `search` (number or name, `LikePattern`).

## KOC (other costs on a production request)

Owner request (2026-12-02): «تكاليف أخرى» (labour, gas, …) on a production request, paid from the Kitchen fund. Branch
`claude/project-thread-k8u0qf` in both repos; release API and web together. Proofs PROGRESS `## KOC`; runner `kv2 koc`.

- **A cost** (`kit.ProductionRequestOtherCosts`): a name, unit amount × quantity, on one line or the whole request, a note.
  Routes `/api/kitchen/production-requests/{id}/other-costs` (GET `Production.View`, money null without `Costing.View`;
  POST / PUT / DELETE `Costing.Manage`) and `/api/kitchen/other-cost-names?kitchenId&search` (names used before).
- **The cost sheet adds them on read** (`RequestCostSheet`): total = materials + other costs; a line cost goes to its meal,
  a request-wide one is split by produced servings, else planned. The frozen sheet stores materials only - other costs are
  overlaid live, so a cost added after production (labour is often known later) still counts. Only a cancelled request
  refuses them (409).
- **Payment = a system Draft expense on the Kitchen fund**, category `KITCHEN-OTHER` «تكاليف تشغيل المطبخ», through the
  outbox events `KitchenOtherCostRecorded` / `Changed` / `Removed` (`Finance.Contracts.Events`, declared by the consumer;
  never rename, move or shrink - K0). The expense id is chosen by Kitchen (a replay is a no-op); `SourceKitchenCostId`
  links it back. Finance picks the account and submits; the generic editor may not change its amount, kitchen, season or
  fund (409 `Finance.KitchenCostLocked`). The kitchen edits a cost only while the expense is a Draft (409 while pending or
  approved); after a reject, cancel or reversal the next edit sends a fresh Draft. The web's payment status comes from
  `IKitchenFundReader`.
- **Remove is soft** (BR-007: `IsActive` false, reason); it cancels a Draft / Pending expense and flags an approved one
  `NeedsReview` (never reversed automatically). A request delete (the engine) removes its costs and enqueues `Removed`.
- **AMS0002:** no handler-class pragma. Kitchen non-handler list + `OtherCostRules.IsCancelledAsync` and `CheckLineAsync`
  (per-method; the request id comes from a request the caller loaded through `ApplyKitchenScope`). Finance non-handler list
  + `KitchenOtherCostRecordedHandler`, `KitchenOtherCostChangedHandler`, `KitchenOtherCostRemovedHandler` (`HandleAsync`,
  system inbox reactions).

## KPW (kitchen production without planning)

Owner decisions (2026-12-02, plan «إنتاج المطبخ بدون تخطيط»): planning is removed; a production request's lines are started,
finished and returned by hand; the kitchen buys what a line lacks through purchase orders it chooses; finance approves every PO.
Branch `claude/project-thread-lzq6zx` in both repos; release API and web together. Commits KPW-1 … KPW-11; runner `kv2 kpw`
(with `kv2 koc`). **The KV2 / KD planning, run, kitchen-approval and automatic-supply text above is history where it conflicts.**

- **Planning is gone (KPW-1):** meal plans, operational plans, the plan-end job and their routes answer 410
  (`KitchenGoneEndpoints.Gone`); `Seed.KitchenPlansCleanupV1` removed `Kitchen.Plans.*` from every permission table (the FIX-5
  rule). A line's status is computed on read from its stock and dates. Migration `KPWRequestsWithoutPlan` (data kept, BR-007).
- **Materials read (KPW-2):** four figures per line (needed, in the store for it, on its way, to buy) and totals - one place,
  `RequestMaterialsPlanner`.
- **Start, finish and a manual return (KPW-3):** confirm-run, close-out and close-short answer 410. «إرجاع للمخزن» is manual
  (owner decision 1): nothing is returned automatically when a line finishes.
- **Approval only gives store shares (KPW-4):** no material request and no PO are raised at approval. Buying is a separate act.
- **POs per line, full flexibility (KPW-5/6, owner decision 3):** `POST /production-requests/{id}/purchase-order` makes one
  purchase-only material request (`KMR_`, source = the store) per chosen line and either a new Draft PO
  (`KitchenPurchaseRequested`, id pre-assigned) or lines appended to an existing Draft PO of the store (`AppendToExisting`).
  Many requests per PO and many POs per request. Supplier: the chosen one, else the request's default, else the seeded
  «الجمعية» (`SystemSuppliers.Association`, migration `KPWSystemSupplier`). Prices are optional on the PO.
- **Finance approves every PO (KPW-7, owner decision 4):** the send (`Inventory.PurchaseOrders.FinanceApprove`) takes Draft
  (and older KitchenApproved) orders; the PO's creator can't send it (409 `PurchaseOrder.SameApprover`, an admin
  (`Identity.Roles.AssignPermissions`) exempt). `POST /kitchen-approve` answers 410; `Kitchen.Purchases.Approve` removed.
  `KitchenPurchaseRequested` carries `RequestedByEmployeeId` (nullable, appended - K0).
- **Price required at receipt (KPW-8):** a receipt line needs rate > 0 at submit (`Receipt.RateRequired`); a line's
  `UpdatePrice` («تحديث سعر الصنف؟», owner decision 2) publishes `SupplierPricesReceived` and Suppliers sets that supplier's
  `LastKnownUnitValue` (per stock unit, 2 dp). Migration `KPWReceiptUpdatePrice`.
- **Every warehouse has a fund (KPW-9):** `Warehouses.FundId` - default the system Kitchen fund for a kitchen store, General
  otherwise; a given fund must exist and be active (400); a null on update keeps the current one. The vendor-receipt event
  carries it and Finance drafts the expense on that fund. The column is nullable in the database and filled at boot.
- **Other costs belong to a line (KPW-10):** `/production-lines/{id}/other-costs` (GET Production.View, writes Costing.Manage)
  reuse the request handlers with the line fixed; a new request-level cost needs a line (400). `LineOtherCosts` is the one
  calculation (a line's own costs + its share of older request-wide ones, split by servings); meal cost per serving =
  (materials + other) ÷ produced, else (estimate + other) ÷ planned, marked estimated; null while the materials have no price.
  The line card, the production-cost, requests, cost-per-serving and season reports and the CSV use it.
- **Recorded deviations:** no `kit.LinePurchases` table (the purchase-only material requests per line are the link); a manual
  PO links to a request only through AppendToExisting; `KitchenApprovalRequired` is declared but unused; the material requester
  doesn't pass `RequestedByEmployeeId`; a cost on a cancelled line is shared across the live lines; the reports' «actual cost»
  includes other costs while the variance still compares against the materials-only estimate; the line card's total before
  production = materials actual + other (not the estimate).
- **Counts:** catalog **201**; Admin 201, KitchenManager 59, Cook 27.
- **Retired proofs:** `RETIRED_PROOFS` lists the KD / KR proofs that drove the removed automatic supply, kitchen approval and
  production-run routes; `kv2 kpw` and `kv2 koc` prove the replacements.

### KPC (kitchen permissions that gated nothing, removed)

Owner request (2026-12-02). Reverses the KW2 AF-K3 "kept declared" decision for four of them.

- **Removed:** `Kitchen.MaterialRequests.Create`, `Kitchen.MaterialRequests.Reject`, `Kitchen.MaterialReturns.Create`,
  `Kitchen.MaterialReturns.Cancel` - no route checked any of them. `Seed.KitchenUnusedPermissionsCleanupV1`
  (`KitchenRoleSeeder`, the FIX-5 rule) deleted them from role claims, user claims and overrides; the frozen V1 lists and
  InventoryManager's V3 list no longer name them, so a fresh database seeds the same role sets (proved: 461 role claims on
  dev and fresh, identical).
- **Labels follow the KPW flow** (codes unchanged): e.g. `Production.Produce` «بدء الإنتاج وإنهاؤه وإرجاع المتبقي»,
  `MaterialRequests.Submit` «طلب مواد وإنشاء أمر شراء», `Costing.Manage` «تعديل أسعار الطلب والتكاليف الأخرى».
  `Costing.Manage` and `Reports.Export` do gate routes now.
- **Counts:** catalog **197** (Kitchen 63); Admin 197, KitchenManager 56, Cook 25, InventoryManager 74. Proof `kv2 kpw` KPC.1.

### KPW-FIX (the start 500)

- **`InProduction = 11` shipped without widening `CK_ProductionLines_Status` (1..10)**, so «إنتاج» (line and request) failed
  on save with 23514 → 500. Migration `KPWLineStatusInProduction` makes it 1..11; proof `kv2 kpw` KPW.4 starts and finishes
  a line. **A new enum value on a column with a range CHECK widens that CHECK in the same change** (grep `HasCheckConstraint`
  for the column), and a proof exercises the new value end to end.

### KST (kitchen staff removed)

Owner request (2026-12-03): every holder of a kitchen permission works in every kitchen. Branch
`claude/project-thread-lzq6zx` in both repos; release API and web together. **The staff text above (K2's staff handlers,
`KitchenStaffScope`, the KS staff dashboard, "a Cook sees only the kitchens they staff", the `Kitchens.ViewAll` /
`OperateAll` gates) is history.**

- **Routes 410** (`KitchenGoneEndpoints.Gone`, `replacedBy: /api/kitchens/mine`): `/api/kitchens/{id}/staff[/{employeeId}]`,
  `/api/kitchens/staff-candidates`, `/api/kitchen/staff-dashboard`, `/api/kitchen/staff/by-employee/{employeeId}`.
- **Scope by permission only:** `IKitchenContext` answers every kitchen to a holder of any kitchen permission;
  `ApplyKitchenScope` / `EnsureKitchenWritableAsync` keep their names (AMS0002 gates) and still check existence, the
  inactive kitchen (409) and the kitchen row lock order. A kitchen store's kitchen side is `Kitchen.Store.View` / `Operate`
  alone. `/api/kitchens/mine` answers every active kitchen with `hasAll` and `canOperateAll` true.
- **Removed permissions:** `Kitchen.Kitchens.AssignStaff`, `ViewAll`, `OperateAll`, deleted from role claims, user claims and
  overrides by `Seed.KitchenStaffCleanupV1` (`KitchenRoleSeeder`, the FIX-5 rule). Catalog **194** (Kitchen 60); Admin 194,
  KitchenManager 56, Cook 25 (counts in `lib.mjs`, `cloud-verify.sh`, `cloud-fresh-check.sh`, `expect.env`).
- **`kit.KitchenStaff` stays, unmapped** (BR-007): migration `KSTUnmapKitchenStaff` has empty bodies; the delete engine's raw
  SQL still removes a deleted kitchen's rows. `IEmployeeDirectory.GetProfilesAsync` / `GetIdsInDepartmentsAsync` (staff
  dashboard only) are gone.
- **AMS0002:** Kitchen handler-class pragmas drop the staff handlers (Assign/Remove/GetEmployeeKitchens).
- **Retired proofs** (`RETIRED_PROOFS`, `R_KST`): ks1 6, fix1 7, rv4 11, kx 42/49, japi 4.3, kv2-kw KW.9, kv2-kr KR.5; other
  proofs lost their staff setup lines and "another kitchen 404" checks.

### KMC (the meal cost includes other costs everywhere)

Owner request (2026-12-03): one «تكلفة الوجبة» card, and every meal cost includes the line's other costs. Proof `kv2 koc` KOC.7.

- **The line card:** `LineCardCost` appends `EstTotalCost` (estimate + other), `EstTotalPerServing` (÷ planned) and
  `ActualTotalPerServing` ((materials + other) ÷ produced); `Variance` = actual total per serving − estimated total per
  serving. `ActualCost` / `EstCost` / `*PerServing` stay materials only.
- **A meal batch's cost per serving is computed on read:** stored `MealBatch.UnitCost` (materials, recorded at finish) +
  the line's other costs ÷ the line's produced servings (`LineOtherCosts.PerProducedServingAsync` / `BatchUnitCost`), so a
  cost added later (labour) still counts. `MealBatchSummary` appends `MaterialsUnitCost`, `OtherUnitCost`. The expiry and
  meal-waste reports value batches the same way. **A new read that values a meal batch uses `BatchUnitCost`.**
- **AMS0002:** Kitchen non-handler list + one statement in `LineOtherCosts.PerProducedServingAsync` (produced servings of
  line ids the caller read through `ApplyKitchenScope`).

## KH (the kitchen home, option ز - the API side)

Owner pick (2026-12-03, plan https://claude.ai/artifact/59DJLqZqvurBzWLSgWCviX, Part B, decisions B1-B9 at their defaults). Branch
`claude/project-thread-y8knh7` in both repos; release API and web together. Proofs PROGRESS `## KH`; runner `kv2 kh` (5).

- **`GET /api/kitchen/home?kitchenId&date`** (`Dashboard.View` OR `Production.View`): the dashboard figures for the date (one
  builder, `KitchenDashboardBuilder`), KPIs with comparisons (same weekday last week / 7 days ago), the 7-day chart, the
  kitchen's Active season, 8 weeks of cost per serving, the fund and at most 3 insights. No kitchen = every kitchen (no fund,
  no season); a future date is today; an unknown kitchen is 404. Money (cost per serving, meal cost, fund, pledges) is null
  without `Kitchen.Costing.View`.
- **`GET /api/kitchen/decisions?kitchenId`**: what needs the caller's decision - at most 20 rows, most severe first, then
  oldest; `Total` counts every row. Each kind only to who can act on it (expiring meals: MealDistributions.Confirm or
  MealWaste.Create; a line missing materials: MaterialRequests.Submit; POs waiting for finance: Production.View; POs to
  receive: Purchases.Receive; transfers: Deliveries.Receive; extras: Extras.Approve through `ApplyKitchenApprovalScope`, never
  the caller's own; the fund: Costing.View with a named kitchen; a line in production over 2 hours: Production.Produce). `Key`
  changes when the facts change (the web hides a dismissed key until then). Text is Arabic (`KitchenLabels`), no ids.
- **"Produced" = run servings by `EndAtUtc`** (KPW's finish still writes one run per line) - recorded deviation from the plan.
- **The fund (B9):** the kitchen store's `FundId`, else the Kitchen fund, read only through `IKitchenFundReader`
  (`GetFundAsync`, `GetSpendAsync`). Days of cover = balance ÷ the average daily spend of the last 14 days; low = balance ≤ 0
  or cover < `Kitchen.FundWarnDays`. Spend split Materials / Labour / Gas / Other from the season's start (else 30 days back).
- **Settings:** `Kitchen.MealCostTarget` ((none) or > 0) and `Kitchen.FundWarnDays` (1..365, default 10) in `inv.Settings`,
  read through `IKitchenExtraSettingsReader.GetHomeAsync`.
- **Kitchen POs come from `IPurchaseOrderDirectory.ListOpenForKitchensAsync(kitchenIds)`** (null = every kitchen): every open
  PO into one of the kitchens' stores or raised by the kitchen (`SourceKitchenId`), however it was made - one query, never
  through material requests (a PO made by hand would be missed). Proof KH.6.
- **Speed (plan: p95 < 300 ms):** at 50 lines in one kitchen, home p95 43 ms, decisions 26 ms (`scripts/kproof/kv2/kh-perf.mjs`).
- No new table, migration or permission (catalog 194). AMS0002: no Kitchen pragma (every read goes through `ApplyKitchenScope` /
  `ApplyKitchenApprovalScope` / `EnsureKitchenInScopeAsync`); Inventory's non-handler list + `PurchaseOrderDirectory.ListOpenForKitchensAsync`
  (inside the class's existing block: open POs of the kitchens the Kitchen caller passed; number, status and dates only).

## SPN-R (a sponsor as a recipient)

Owner decisions A1-A6 (2026-12-03, project thread «sponsor as recipient»). Proofs: runner `spn7` (7). Release with the web change.

- **A need is for a family OR a sponsor:** `spn.Needs.FamilyId` is nullable, `RecipientSupplierId` the other side (a CHECK
  requires exactly one; the same pair on `Assignments` and `OrderLines`). `POST /api/spn/sponsors/{supplierId}/needs`
  creates one; it has no person and no need line (400 `Spn.SponsorRecipientNoPerson`). Every read carries `Recipient`
  (`SpnRecipient`: Kind `Family` / `Sponsor`, id, number, name), resolved in one place, `SpnRecipientNames`.
- **The recipient is a donor (A4):** a vendor → 409 `Spn.RecipientSupplierVendor`; unknown → `Spn.RecipientSupplierNotFound`;
  inactive → 409 `Spn.RecipientSupplierInactive` for a NEW need only (A3: his running needs keep running).
  One check, `SpnSponsors.CheckRecipientAsync`. A sponsor with a live need of his own can't become a Vendor (the supplier
  usage probe lists his `SNE_` numbers).
- **No self-sponsorship (A2):** assign, add member and reassign refuse when a member's supplier is the need's recipient
  (409 `Spn.SelfSponsorship`). A sponsor recipient counts as one against `TargetFamilies`.
- **Goods to a sponsor (A6):** `ProgramGoodsIssueRequested.SupplierId` (nullable, appended - K0) makes the inbox handler call
  `StockDocument.CreateForSponsor`: an SI with `IssueTo = Sponsor (4)` and `SupplierId`, no family (`CK_Doc_Issue`). No user
  route can create one (`Issue.SponsorNotAvailable`). Its proof follows the family rule. Family issue reads (by family,
  issues-by-family) leave it out because they filter on `FamilyId`.
- **Reads:** `GET /api/spn/needs?supplierId`, `GET /api/spn/sponsorships?recipientSupplierId`, the sponsors list's
  `LiveNeedsForSponsor`; the reports' «المستفيد» column says «كفيل: …» for a sponsor.
- **Migrations:** `SpnSponsorRecipient` (Beneficiaries), `SpnRSponsorIssue` (Inventory); each `Down` refuses while a sponsor
  row exists.

## MSP (meals to sponsors; «الطريقة» and planning removed)

Owner plan rev. 7 (2026-12-03). Branch `claude/project-thread-hzo43x` in both repos; release API and web together. Runner `kv2 msp`.

- **Sponsor mode (`MealDistributionMode.Sponsor = 4`):** every line names a donor (`MealDistributionLines.SupplierId`); a
  line outside Sponsor mode names none. A vendor never receives meals (409 `MealDistribution.SponsorIsVendor`); a new line
  needs an active donor. `KitchenSupplierUsageProbe` (an `ISupplierUsageProbe`) keeps a donor with a live distribution from
  becoming a Vendor. The sponsor summary's `received` is the meals delivered to that donor.
- **`MealDistributionMethod` («الطريقة») is gone** - never bring it back.
- **Planning is gone:** OperationalPlan, SeasonMealPlan, their tables, routes and reports (410 in `KitchenGoneEndpoints.Gone`).
  The KV2-K5 planning text above is history. Migration `MSPSponsorsNoPlanning` drops data; its `Down` throws.
- **Home:** an Active season past its `EndDate` is a `SeasonEnded` decision («فتح الموسم»); the fund text covers "nothing spent".

## PNK (production without kitchens)

Owner plan «Production without kitchens — final plan» (2026-12-04, https://claude.ai/artifact/QCU2ENU6xatfgaxKcPJc1S,
decisions D1-D15). Branch `claude/project-thread-d6vuyn` in both repos; **release API and web together, after a `pg_dump`**
(the migrations delete data). **Every kitchen, season and production-request text above (K2 … MSP) is history where it
conflicts.**

- **D1 - gone:** kitchens, seasons and production requests (entities, routes, reports, the season close, the sponsor letter by
  season). Their routes answer 410 in `KitchenGoneEndpoints.Gone` (`/api/kitchens`, `/api/kitchen/seasons`,
  `/production-requests`, …). Never map a route under them again.
- **D2 - masters start empty:** meals, recipes, meal categories and destinations were emptied by
  `PNKProductionWithoutKitchens` (Kitchen); their screens and routes stay.
- **D3 - the production line is the document:** meal, recipe version, servings, planned date, **warehouse, fund**, optional
  sponsor and name. **D4:** `GET|PUT /api/kitchen/settings` (`Kitchen.Settings.View` / `Update`) hold the default production
  fund and warehouse.
- **D5/D6 - approval per line** (`Kitchen.Production.Create`; the creator may approve; fund and warehouse required). Stock is
  taken at approval: the kitchen store record first, then the line's warehouse; first approved, first served.
- **D7 - the kitchen store is a record, not a warehouse:** the surplus of POs delivered to the kitchen; any approved line may
  draw on it; it stays until returned by hand.
- **D8 - POs from a line:** destination = a warehouse or the kitchen; the fund follows it and can be edited; finance approves
  every PO (KPW-7 unchanged).
- **D9 - meal cost** = (materials + extras + other costs) ÷ servings produced (`LineOtherCosts`, `BatchUnitCost`).
- **D10 - ready meals stay in the kitchen;** leftovers move by hand to a warehouse as a stock item and back
  (`POST /api/kitchen/production-lines/{id}/meals/to-warehouse|from-warehouse`, migration `PNKMealsToWarehouse`).
- **D11 - no cascade delete:** a delete is refused while anything depends on the row; the message names each blocker by type
  and number and the order to delete them. «حذف مع آثار» and `Kitchen.Delete.WithEffects` are gone.
- **D12 - warehouse categories** (`/api/inventory/warehouse-categories`, `WC-` codes through `LookupCodes`) replace the linked
  kitchen; a category flag keeps its warehouses out of the main lists.
- **D13 - supplier types are a table** (`/api/suppliers/types`, reorder) and `/api/suppliers/type-rules/{feature}` sets which
  types each feature accepts (several allowed). Migration `PNKSupplierTypes`.
- **D14 - Finance and Inventory lost the kitchen and season fields** (`PNKFinanceNoKitchenDimension`,
  `PNKProductionWithoutKitchens` in Inventory); the Kitchen fund is an ordinary fund.
- **D15 - reports by date range, fund and warehouse** replace the season report; the sponsor letter takes a date range.
- **Permissions:** removed `Kitchen.Kitchens.*`, `Kitchen.Seasons.*`, `Kitchen.Requests.Delete`, `Kitchen.Delete.WithEffects`,
  `ClosedSeason`, `Season`, `Kitchen` - `Seed.KitchensRemovedCleanupV1` deleted them from role claims, user claims and
  overrides (the FIX-5 rule); `Kitchen.Settings.View` / `Update` added (`Seed.KitchenRolesV10`). Catalog **185**.
- **Migrations delete data** and their `Down` cannot bring it back - restore the pre-PNK dump.

## KL (the combined kitchen plan; kitchen warehouses, no warehouse keepers)

Owner plan 2026-12-05 (https://claude.ai/artifact/UJwQvV53txMHnHrZKAWETQ, Q1-Q12). Branch `claude/project-thread-pbd2iv` in
both repos; release API and web together, after a `pg_dump`. Proofs PROGRESS `## KL`; runners `kv2 kl`, `kv2 kla6`, `kv2 pnk`.
**The KX/KXF approval text, the warehouse-keeper text (N2, `IWarehouseContext.HasAllWarehouses`, `AssignWarehouseKeeper`,
`Warehouses.OperateAll`, `Stock.ViewAllWarehouses`) and PNK's "kitchen store record" are history where they conflict.**

- **Extras need no approval (A1):** an extra goes straight onto its line; editable and removable until the line is Produced.
  `Kitchen.Extras.Approve` is gone; `KLExtrasNoApproval` deleted pending / rejected extras (owner-directed BR-007 exception).
- **Kitchen warehouses (A6):** `kit.KitchenWarehouses` lists the warehouses production may use, one default
  (`KitchenWarehouseList`). A line picks only a listed warehouse and draws on that warehouse's shared stock (balance − what
  lines retain there; no reservation, no move at approval). A line PO is delivered to the line's warehouse. A kitchen document
  with no line uses the default.
- **No warehouse keepers:** any holder of an inventory permission works in every warehouse (like KST for kitchens). The three
  removed permission names were deleted by `Seed.WarehouseKeepersCleanupV1` (the FIX-5 rule); the keeper routes answer 410;
  `inv.WarehouseKeepers` stays, unmapped. `ApplyWarehouseScope` / `EnsureWarehouse*Async` keep their names (AMS0002 gates) and
  still check existence and the inactive warehouse.
- **The hidden kitchen store is retired once at boot** (`KitchenStoreRetirement.RunAsync`, its own scope): stock to the default
  kitchen warehouse through `IKitchenStockPosting.RetireStoreAsync`, open POs repointed (`PurchaseOrder.MoveToWarehouse`), store
  inactive. Idempotent (nothing left to move on the next boot).
- **Counts:** catalog **181**; Admin 181, KitchenManager 50, InventoryManager 70, Cook 24, Storekeeper 22 (`lib.mjs`,
  `cloud-verify.sh`, `cloud-fresh-check.sh`, `deploy/migrate/expect.env`).
- **AMS0002:** no handler-class pragma. Kitchen non-handler list + `KitchenStoreRetirement.RunAsync` (system boot step);
  Inventory non-handler list + `KitchenStockPosting.RetireStoreAsync` (system boot step on the one hidden store).

## MCS (recipe cost per meal; lines scale by meals)

Owner decision (2026-12-09): a recipe's quantities and cost are per one meal; a production line takes them × its meals,
never in whole batches. Runner `kv2 mcs` (4).

- **One scaling rule: `Kitchen.Application/Features/Production/RecipeScaling`** - qty ÷ the recipe's batch size × meals
  (`RecipeVersion.Requirement`), summed per item, rounded to 3 dp; an item whose stock unit takes no fractions rounds UP to
  the next whole unit (32.5 eggs → 33); a positive need never rounds to 0 (0.001). Line preview, the Draft materials read
  and approval all call it - never scale a recipe anywhere else. `RecipeVersion.Batches` (the ceiling) is gone.
- **Approved lines keep their stored quantities;** Draft lines recompute live. No migration.
- **The recipe version read** carries, per ingredient, `UnitPrice`, `PriceSource`, `CostPerServing`, and totals
  `CostPerServing` (one meal), `CostPerBatch` (× batch size), `UnpricedCount` - priced through
  `LineMaterialsPlanner.PricesAsync` at the default kitchen warehouse (its rate, else the estimate); money null without
  `Kitchen.Costing.View`.

## KLF (fixes from the review of KL PRs #72/#63; «جهات الصرف» removed)

Owner-approved fix plan 2026-12-09 (https://claude.ai/artifact/KH45uFQbD7v2mPXRP52YFS). Branch `claude/project-thread-exlbve`
in both repos; release API and web together. Runner `kv2 klf` (6). The shipped migrations `KLA6KitchenWarehouses` and
`KLExtrasNoApproval` are never edited - every change is a new migration.

- **Materials left on a closed line stay with it (H3)** until someone returns them with «إرجاع للمخزن» - no automatic release.
  `LineLeftovers` is the one read (Produced / ClosedShort lines that still retain stock); the «مخازن المطبخ» tab and the line
  card list them.
- **A kitchen PO sent for approval is locked (M4):** its line edits and deletes → 409 `PurchaseOrder.SentForApproval`; every
  PO line write takes the PO row first (`PurchaseOrderLock`).
- **A line PO item (M3):** a whole number in a stock unit without fractions (400 `Supply.PurchaseItemNotWhole`); one item
  has one price (400 `Supply.PurchaseItemPriceConflict`).
- **The default kitchen warehouse can't be deactivated (M6):** 409 `Warehouse.KitchenDefault`, checked before the open-items
  check. Inventory asks Kitchen through `Kitchen.Contracts.IKitchenWarehouseReader`.
- **`KitchenWarehouseList.ResolveAsync` takes its advisory lock only inside a transaction** (a GET read has none).
- **The store retirement can be run by hand:** `GET|POST /api/kitchen/warehouses/store-retirement[/run]`.
- **The retirement's last attempt is stored on the `kit.ProductionSettings` row** (migration `KLF2StoreRetirementStatus`:
  time, failure code, description, args), written in its own scope after the run with `TimeProvider`; only a real attempt
  (the store was active) is recorded, and a success clears the failure. So the status survives a restart (proof KLF.7).
- **Proofs KLF.7-9:** a failed retirement is stored and survives a restart (`AMS_KLF_RESTART` restarts the API under test,
  the `AMS_LD1_RESTART` shape); concurrent «اجعله الافتراضي» leave exactly one default; the home keeps `day` for 1096 days
  with p95 ≤ 300 ms.
- **«جهات الصرف» are gone:** `MealDistributionMode.Destination`, `kit.DistributionDestinations`, its columns and
  `Kitchen.Destinations.*` (removed by `Seed.KitchenDestinationsCleanupV1`, the FIX-5 rule). Routes answer 410. A meal
  distribution goes to families, sponsors or general (`Bulk`, now «عام» in every label - the enum value stays). Migration
  `KLFRemoveDestinations` refuses if any Destination row exists. Catalog **178**; Admin 178, KitchenManager 47, Cook 23.
- **The home keeps the chosen grouping for any period (M1);** long charts scroll sideways on the web.

## NOAPP (no approval engine anywhere)

Owner decision 2026-12-10 (plan rev. 2, https://claude.ai/artifact/Q8crH25ZpEraUjDhritkMD). Branch `claude/project-thread-smpxen`
in both repos; **release API and web together**. Probe: `node scripts/kproof/noapp/probe.mjs` (catalog, the 410 routes, a
one-step Finance post). **Every approve / reject / maker-checker text above (D-FIN-12, O3, KD-3, KPW-7, KX/KXF approval,
SPN needs / costs / payments / orders, retirement approval, the adjustment threshold) is history.**

- **Every record still starts as Draft; whoever may do a thing finishes it in one action.** No second approver, no reject, no
  "different person" rule anywhere. Statuses are unchanged (no rename, no migration of data): a record already waiting in an
  approval status keeps it and gets the finishing action. Nothing moves automatically.
- **Business rules stay:** a production line starts only with its ingredients; balance, period-lock and stock checks; the
  two-step transfer receive; the SPN fund check at execute; cancel and reverse; BR-007.
- **The finishing actions:** Finance transactions, entries and reconciliations - `submit` posts; payroll posts in one step;
  a loan is created Draft and `POST /loans/{id}/activate` runs it (an opening loan too). Purchase orders - `send` is one step
  (Manage). Retirement - `approve` needs only `Retirement.Request`. Adjustments - no threshold (`AdjustmentApprovalThreshold`
  retired in `SettingKeys.Unused`). SPN - need `submit` = «تفعيل» (also applies proposed costs), cost `/apply` and
  `/withdraw`, payment `/confirm`, order `execute` from Prepared (or an old Approved). Kitchen - `POST
  /production-lines/{id}/activate`; a meal distribution is dispatched straight from Draft.
- **Removed routes answer 410 `Approval.RouteGone` with `replacedBy`** (`BuildingBlocks.Web.Results.ApprovalGone`); never map
  an approve / reject / pending route again.
- **Permissions:** the 10 Approve names (Finance Transactions / Entries / Reconciliation / Loans, Inventory
  PurchaseOrders.FinanceApprove / Adjustments.Approve / Retirement.Approve, Beneficiaries SponsorNeeds / SponsorPayments /
  SponsorOrders.Approve) were deleted from role claims, user claims and overrides by `Seed.ApprovalsCleanupV1`
  (`ApprovalsCleanupSeeder`, the FIX-5 rule). Catalog **168**; Admin 168, FinanceManager 35, InventoryManager 67 (counts in
  `lib.mjs`, `cloud-verify.sh`, `cloud-fresh-check.sh`, `deploy/migrate/expect.env`).
- **Migration `NOAPPRetirementDecider`** drops `CK_RetirementRequests_Decider` (the requester may decide his own request).
- **Error codes kept declared but no longer raised** (`PurchaseOrder.SameApprover`, the self-approval codes): their resx
  entries stay.
- **Follow-up, recorded:** the older proof runners (≈ 55 files: fin3, fin7, rv5, spn2, spn3, kx, l4l5, …) still call the removed
  approve / reject routes and now get 410; they must be ported to the one-step actions or listed in `RETIRED_PROOFS`.

## INT (modules talk to each other: sponsorship money reaches Finance; a line's fund change moves its costs)

Owner request (2026-12-10): review how Kitchen, Inventory, Finance and Beneficiaries integrate and fix what is missing. Plan
https://claude.ai/artifact/UKV2RQdP27T2HNS3gFvKWg. Branch `claude/project-thread-ggpjuq` in both repos; release API and web
together. Runner `kv2 int` (3).

- **SPN money reaches Finance as system Draft documents** (decision 15 of SPN is now implemented one way: SPN never writes
  `fin`). A confirmed sponsor payment enqueues `SponsorPaymentConfirmed`; an executed CASH order enqueues
  `SponsorOrderExecuted` (both in `Finance.Contracts.Events`, declared by the consumer; never rename, move or shrink - K0).
  `SponsorshipMoney.RecordAsync` (Finance.Infrastructure) makes one Draft income (category `SPONSOR`) or expense (new system
  category `SPONSOR-OUT` «صرف كفالات», payee = the order's one family or sponsor recipient) on the sponsorship's fund (the
  General fund if it is gone), with no account - Finance picks the account and submits. Idempotent on
  `FinancialTransactions.SourceSponsorshipDocumentId` (unique filtered index, migration `INTSponsorshipDocuments`). Goods
  orders are not money (stock leaves through the existing goods-issue event).
- **A sponsorship document's amount and fund are locked in Finance** (409 `Finance.SponsorshipDocumentLocked`; `TransactionDetail.LockedBy` = `Sponsorship`, or `KitchenCost` for a kitchen other cost); the account,
  date, notes and the rest stay editable. `SPONSOR-OUT` is reserved (never on a user document).
- **A production line moved to another fund takes its other costs with it:** `UpdateProductionLine` enqueues
  `KitchenOtherCostChanged` (with the appended nullable `FundId`) for each live cost; Finance moves a Draft expense to the new
  fund (account cleared) and flags a sent one `NeedsReview` once. Wording: «بند الإنتاج», never «طلب الإنتاج».
- **AMS0002:** no handler-class pragma. Finance non-handler list + `SponsorshipMoney.RecordAsync` (system inbox reaction).
- **Proofs:** the live kitchen runners (pnk, kl, kla6, klf, mcs) were ported to the one-step NOAPP actions (`activate`,
  `send`); `kitchenApproveAndSend` is now one `send`. Still open: `scripts/kproof/proofs/run.mjs`'s shared fixture creates a
  kitchen (`POST /api/kitchens`, 410 since PNK), so its runners (spn1-spn7 included) can't start.

## PO-6S (purchase orders: six statuses, kitchen management, Finance links)

Owner request 2026-12-11 (plan https://claude.ai/artifact/VPtzx8gfizENW9ZPpg8xW7, approved). Branch `claude/project-thread-f0t3u1`
in both repos; release API and web together.

- **Six statuses only (BRD):** Draft, InProgress (value 2, was Sent), PartiallyReceived, Received, Cancelled, ClosedShort.
  KitchenApproved (7) is gone; migration `PO6SStatuses` moves any 7 to Draft and adds `CK_PurchaseOrders_Status` (1..6).
  `PUT /send` is «بدء التنفيذ» (Draft → InProgress, one step). The "Sent" text above is history.
- **The kitchen manages its POs:** `Kitchen.Purchases.Manage` (granted to KitchenManager by `Seed.KitchenRolesV11`) creates,
  edits, starts, cancels and closes short a PO whose warehouse is a kitchen warehouse («مخازن المطبخ»,
  `IKitchenWarehouseReader.IsKitchenWarehouseAsync`) - one rule, `KitchenPurchaseOrderAccess.WritePermissionAsync`; any other
  warehouse → 403 `PurchaseOrder.KitchenWarehouseOnly`. `GET /purchase-orders?kitchen=true` lists the kitchen's orders;
  `GET /api/kitchen/warehouses` also admits it. Catalog **169**; KitchenManager 48.
- **G1 - a purchase return becomes a Draft Finance income** (category `PURCH-RETURN` «مرتجع مشتريات», fund = the PO's):
  events `VendorReturnConfirmed` / `VendorReturnCancelled` (`Finance.Contracts.Events`; never rename, move or shrink - K0),
  published by `VendorReceiptEvents.ReturnConfirmedAsync` / `ReturnCancelledAsync` from `DocumentPosting.AfterReceiptAsync`.
  Same never-throw, idempotent shape as the vendor-receipt handlers.
- **G2/G3 - `GET /purchase-orders/{id}/money`** (`Finance.Transactions.View`): estimated and remaining-estimated value,
  unpriced lines, received / returned value, the Finance documents made from the PO, the paying fund's balance and waiting
  expenses, and `ExceedsBalance` (a warning before «بدء التنفيذ», never a block). Finance answers through
  `IPurchaseOrderMoneyReader`.
- **AMS0002 (PO-6S):** no handler-class pragma. Finance non-handler list + `VendorReturnConfirmedHandler.HandleAsync`,
  `VendorReturnCancelledHandler.HandleAsync` (system inbox reactions), `PurchaseOrderMoneyReader` (one block, org-wide by
  design); Inventory non-handler list + `VendorReceiptEvents.ReturnConfirmedAsync`, and the read block in
  `GetPurchaseOrderMoneyHandler` (the caller passed the PO's warehouse scope).

## KRP (kitchen reports page; the review's 7 dashboard fixes)

Owner request 2026-12-11 (canvas https://claude.ai/artifact/1HNSe5eFHL6RwRFjMcNxzM, board «تقارير المطبخ»; no charts). Branch
`claude/project-thread-d2ybp8` in both repos; release API and web together. Runner `kv2 krp` (5).

- **`GET /api/kitchen/reports/overview?from&to&groupBy`** (`Dashboard.View` OR `Production.View`, the home's validator) is the
  reports page: it calls the home handler for the shared figures (`home`) and adds periods, production, cost, materials,
  purchases, meals and up to 5 notes. Never compute a figure the home already has a second way.
- **One cost per meal (fix 3):** `BatchUnitCost`, by production date - the tile, the period table and the cost section.
- **Periods carry `Partial` (fix 5):** a week (Sat..Fri), month or year cut by the period's ends; a day never is.
- **A partly produced line is `Partial` in the home cost table (fix 4)** - done but not Produced / ClosedShort.
- **Notes, most severe first, at most 5:** late lines, expired meals not written off (fix 6), Draft POs waiting, cost above the
  target / up on the previous period, meals expiring, lines over their estimate. Texts in `KitchenLabels`.
- **A kitchen Draft PO is decision `PoAwaitingSend` «بانتظار الإرسال» (fix 2)** - Warning after 3 days, action `openPurchaseOrder`;
  `KitchenLabels.PurchaseStatus` is the one status word table for the page.
- **Money** (cost section, values, PO remaining value, period cost) is null without `Kitchen.Costing.View`.
- No new permission, table or migration (catalog 169). No AMS0002 pragma (reads go through the home handler and `ApplyKitchenScope`).
- `kv2 klf` KLF.6 reads `EXPECTED_CATALOG` (it still said 168 after PO-6S).

## REVIEW-2026-12 (phase 1 of the full module review)

Owner-approved fix plan 2026-12-16 (review doc https://claude.ai/artifact/MwwtrgR22KcBdYh7oiMAG8, phase 1). Branch
`claude/project-thread-5bw8ay` in both repos; release API and web together. Runner `kv2 rvw`.

- **H2 - a kitchen purchase line Inventory leaves out goes back to the kitchen.** `KitchenPurchaseRequestedHandler` drops a
  line when its item is gone or inactive, or all lines when an appended-to PO is no longer a Draft of that warehouse; it now
  enqueues `KitchenPurchaseLinesNotOrdered` (`Kitchen.Contracts.Events`, reasons `ItemInactive` / `OrderNotDraft`; never
  rename, move or shrink - K0). `KitchenPurchaseLinesNotOrderedHandler` (Kitchen.Infrastructure, readiness lock first) marks
  the request rows newest request first (`MaterialRequestLine.PurchaseNotOrderedQty` / `PurchaseNotOrderedReason`, migration
  `ReviewKitchenPurchaseNotOrdered`), rejects a Submitted request that has nothing on its way with
  `KitchenLabels.NotOrdered(reason)` (twin of web `kitchenNotOrderedReason`), else settles its fulfilment, then refreshes
  readiness. "On its way" (`LineMaterials.PendingAsync`, the line card's supply) subtracts what was not ordered, so the line
  can be bought for again.
- **AMS0002:** no handler-class pragma. Kitchen non-handler list + `KitchenPurchaseLinesNotOrderedHandler.HandleAsync` (system
  inbox reaction; the PO names its own requests).
- **M7 - the shared proof fixture** (`scripts/kproof/proofs/lib.mjs`) no longer creates a kitchen or a season (410 since PNK):
  `kitchen` and `season` are null and `store` is a second plain Main warehouse.
- **M7 - old proofs:** `finlib.approve` / `rvf`'s `approve` submit a Draft (one step); `lib.receipt` reads the supplier type
  from `sup.SupplierTypes`; the SPN runners confirm payments and execute orders directly. Proofs that test a rule a later
  release removed (NOAPP, PNK, INV3, SPN-REMOVE, KST) or that only pass on a fresh database are in `RETIRED_PROOFS_M7`
  (`lib.mjs`), one reason each. Rewriting the finance runners (fin1-fin15) on the one-step model is a follow-up.

### REVIEW-2026-12 phase 2 (dead events, an unused route, leftover fields)

Owner approved 2026-12-16. Same branch and release as phase 1.

- **M1 - dead events:** `FamilyMembersMoved` is no longer enqueued by a restructure (no reader since SPN-REMOVE); `FamilyMerged`
  still is. `ProgramGoodsDonated` has no sender (SE programs removed) and its Inventory handler is deleted. Both types stay
  compiled, `[Obsolete]` (K0). Also `[Obsolete]`: `MaterialsIssuedToKitchen`, `MaterialsReturnedFromKitchen` (no sender or
  handler since INV3/KV2), `KitchenSeasonClosed`, `KitchenSeasonActivated` (no sender since PNK; their Inventory handlers stay
  until a later cleanup).
- **M2:** `/api/kitchen/reports/dashboard` is gone (410, `replacedBy` `/api/kitchen/reports/overview`); its handler and contract
  are deleted. The kitchen dashboard figures live only in the home and the overview.
- **M3 + L1 - leftover fields:** `KitchenPurchaseRequested.KitchenId`, `ProductionOrderId`, `PlanId`, `MealId`, `Servings`,
  `SeasonId` and `KitchenOtherCostRecorded.KitchenId` / `SeasonId` are documented as unread (an event property is never removed).
  Unmapped, not dropped (BR-007, empty migrations): `inv.PurchaseOrders.KitchenApprovedByEmployeeId`, `KitchenApprovedAtUtc`,
  `SentForApprovalAtUtc`, `SentForApprovalByEmployeeId` (`ReviewUnmapPurchaseOrderApproval`) and
  `fin.FinancialTransactions.ProductionOrderId` (`ReviewUnmapProductionOrderId`). Gone from the contracts: the PO list's
  `awaitsFinance` filter and `sentForApproval*` fields, `TransactionDetail.ProductionOrderId` and the expense command's
  `productionOrderId` (a body that still sends it is ignored).

### REVIEW-2026-12 phase 3 (kitchen scope gates, leftover kitchen types)

Owner approved 2026-12-16. Same branch and release as phases 1-2.

- **M4 - the kitchen scope gates are gone.** `IKitchenContext`, `KitchenContext`, `KitchenScopeExtensions`
  (`ApplyKitchenScope`, `EnsureKitchenInScopeAsync`, `EnsureKitchenWritableAsync`) were deleted: since KST every kitchen
  permission covers everything and since PNK there is no kitchen to scope to, so they filtered nothing. AMS0002's gate list
  lost the three names; no kitchen type was in the watched set, so every Kitchen `#pragma warning disable AMS0002` was dead
  and was removed. **The K2 … KPW text above about `ApplyKitchenScope`, kitchen gates and Kitchen AMS0002 pragma lists is
  history.** Kitchen reads are gated by route permission only; a new kitchen read needs no scope call.
- **L5:** `ProductionRequestStatus` and `ProductionRequestErrors` (no reader since PNK) were deleted; their resx entries stay
  (harmless). **Kept on purpose:** the hidden-store retirement (`KitchenStoreRetirement` boot step and
  `/api/kitchen/warehouses/store-retirement[/run]`, which the web's kitchen-warehouses tab reads) - a database that has not
  yet run KL still needs it, and the status card shows a failure. Remove both once production reports «Done».
- `kla6` KLA6.2 reads `EXPECTED_CATALOG` (it still said 168 after PO-6S).
- **L3:** the SPN contracts' `CanApprove` is renamed to what it now means: `SpnNeedDetail.CanActivate` (a need waiting from
  before is finished with «تفعيل») and `SpnOrderSummary.CanExecute` (a Prepared order, «تنفيذ»). Release with the web.
