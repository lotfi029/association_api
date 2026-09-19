# Association — HR & Identity module plan

**Revision 2.** Changes from revision 1: HR and Identity are **one module**, not two. **No test projects.**

Target architecture: **`D:\Elzanfaly\Repositories\dms-modular`** (.NET 10 modular monolith, PostgreSQL,
four projects per module, no repository pattern, outbox for cross-module writes).

Source material: **`D:\Freelance\Association\Repository`** (read-only reference — nothing in it is
modified) and its `../docs/` functional requirements.

---

## 1. Decisions taken

| Decision | Choice |
|---|---|
| Module boundary | **One module, `Hr`**, owning HR and Identity — as Association does today (its decision D4). |
| Database | **PostgreSQL**, matching dms-modular. Npgsql, one schema per module. |
| Location | **A new repository**, ported out of Association. The WPF app keeps working, untouched. |
| Scope | HR + Identity only. Attendance, schedules, holidays, biometric devices and all background jobs are out. |
| Tests | **None.** No test projects, no test packages, no architecture tests. |
| Solution | `Ams.Modular.slnx` |

### What is explicitly out of scope

No placeholder projects and no stub references for any of these:

- `Ams.DeviceSync` and all nine jobs (`OutboxDispatchService` and `EmailDispatchService` are replaced by
  BuildingBlocks' own `OutboxProcessor`; the other seven are HR features deferred).
- Biometric devices — `hr.BiometricDevices`, `hr.BiometricRawEvents`, the polling adapter, and the
  `HR.Devices.*` / `HR.Biometric.*` permissions (7 constants).
- Attendance — `hr.Attendances`, `hr.AttendanceCorrections`, `AttendanceEvaluator`, and the
  `HR.Attendance.*` permissions (5 constants).
- Work schedules and holidays — `hr.WorkSchedules`, `hr.EmployeeSchedules`, `hr.Holidays`,
  `WorkingDayEvaluator`, and the `HR.Schedules.*` / `HR.Holidays.*` permissions (8 constants).
- Inventory and Notification modules.
- Reporting (QuestPDF/ClosedXML), the Arabic PDF engine, and `HR.Reports.*` / `HR.Dashboard.*`.
- Any front end. This plan delivers the API only.
- **All automated tests.**

---

## 2. What merging HR and Identity buys you

Revision 1 split `Employee : IdentityUser<Guid>` into a separate `ApplicationUser` and `Employee` linked
by `AppUserId`, because dms-modular has Identity and Hr as separate modules and cross-module reads must
go through `*.Contracts`. **With one module that constraint does not apply, so the split is unnecessary.**

`Employee : IdentityUser<Guid>` stays exactly as Association has it. Four consequences, all good:

- **No entity split**, which was the largest single piece of work in revision 1.
- **No cross-schema foreign key.** Revision 1 needed a hand-written `migrationBuilder.Sql(...)` FK from
  `hr.employees."AppUserId"` to `identity."AspNetUsers"` with quoted PascalCase columns. Gone — one
  schema, one model, EF emits every FK itself.
- **No cross-module seam.** `IUserProvisioning`, `IUserAdministration`, `IUserDirectory` and
  `IUserLifecycleMaintenance` are not needed. `GrantAccess` and `ResetPassword` become ordinary handlers
  that touch `UserManager<Employee>` and `HrDbContext` in the same transaction.
- **The data migration is a straight table copy.** No row-by-row split, no nullable-FK backfill.

```mermaid
flowchart TD
  API["Api<br/>composition root"] --> HRI["Hr.Infrastructure<br/>HrDbContext, endpoints,<br/>HrModule, seeders"]
  HRA["Hr.Application<br/>73 features"] --> HRI
  HRA --> HRD["Hr.Domain<br/>entities, evaluators"]
  HRA --> HRC["Hr.Contracts<br/>public surface"]
  HRI --> BBW["BuildingBlocks.Web"]
  HRI --> BB["BuildingBlocks"]
  HRD --> SK["SharedKernel"]
  HRI --> DB[("Postgres<br/>schema hr")]
```

### What it costs

One module means one `DbContext` covering both Identity and HR concerns, and a `Contracts` surface that
mixes `Identity.Roles.*` with `HR.Employees.*`. Association already lives this way and it has not been a
problem there — `IdentityPermissions.cs` sits beside `HrPermissions.cs` in `Hr.Contracts` today.

If Identity is ever needed by a second module, that is the moment to split it — and the split is far
easier from a working system than done speculatively now.

### What it does *not* change

The module boundary discipline still matters, because Inventory and Notification come later. `Hr` is
module one of eventually three. Everything in dms-modular about `IModule`, `IEndpoint`, the outbox and
`*.Contracts` being the only public surface stays in force.

---

## 3. No tests — what you are giving up

You asked for no tests, so there are none in this plan. Being explicit about what that removes, so it is
a decision rather than a surprise:

- **dms-modular's ten architecture rules become conventions, not constraints.** They are enforced by
  `tests/Architecture.Tests` with NetArchTest. Without it, nothing stops `Hr.Domain` from referencing EF
  Core, or a non-`Contracts` type from being made public. The rules still belong in `CLAUDE.md`; they
  are just unenforced.
- Association had the same posture (ADR-012: no tests) and compensated with `Ams.Analyzers`/`AMS0001`,
  a Roslyn analyzer that failed the build on a handler missing its permission attribute. **That analyzer
  is not in this plan either.** If you want one guardrail back, it is the cheapest one — a single
  netstandard2.0 project, no test runner.
- The leave-balance calculation and the permission evaluator are the two pieces of pure logic where a
  bug is silent and expensive. Both are pure functions today. Worth remembering when this decision is
  revisited.

Keep `TreatWarningsAsErrors`, `EnforceCodeStyleInBuild` and `dotnet format --verify-no-changes` — they
cost nothing and catch a different class of problem.

---

## 4. Solution layout

```
Ams.Modular.slnx
├── docker-compose.yml              Postgres 17
├── Directory.Build.props           net10.0, nullable, warnings-as-errors
├── Directory.Packages.props        central versions
├── global.json                     SDK 10.0.400
├── CLAUDE.md                       the rules
└── src/
    ├── SharedKernel/               Entity, Result, Error, IAuditable, domain-event abstractions.
    │                               Frozen at ~9 files. Copied from dms-modular as-is.
    ├── BuildingBlocks/             CQRS interfaces, Validation → Logging → DomainEventDispatch
    │                               decorators, outbox/inbox, pagination, IModulePermissions,
    │                               PermissionClaim. No ASP.NET reference.
    ├── BuildingBlocks.Web/         IModule, IEndpoint, ModuleDiscovery, RequirePermission,
    │                               Result → IResult mapping, ModuleDependencyOrder.
    ├── Api/                        Composition root. JWT, migrations ordering, outbox processor.
    └── Modules/
        └── Hr/
            ├── Hr.Contracts/        public — the only public surface
            ├── Hr.Domain/           internal
            ├── Hr.Application/      internal
            └── Hr.Infrastructure/   internal
```

No `tests/` directory.

`ModuleDependencyOrder.SchemaOrder = ["shared", "hr"]`.

`Api/Program.cs` loads `Assembly.Load("Hr.Infrastructure")`. `Api.csproj` references **both**
`Hr.Infrastructure` and `Hr.Application` — the latter only so `Assembly.Load("Hr.Application")` inside
`Register` resolves.

### Conventions inherited verbatim from dms-modular

- Assembly name = project name = root namespace. No `Ams.` prefix on module projects.
- Only `Hr.Contracts` types are public. Everything else `internal`, with `InternalsVisibleTo` to that
  module's own projects only.
- `Hr.Application` references `Hr.Infrastructure` — handlers take `HrDbContext` directly.
  **No repository pattern.**
- Command and query records live in `Hr.Contracts`, not `Hr.Application`, because `Hr.Infrastructure`
  endpoints must name them.
- Feature folder = `Features/<Noun>/<Verb>/`, validator and handler in one file.
- Handlers return `Result` / `Result<T>`. Expected business failures are `Result` errors, never thrown.
- Every contract that returns one thing also returns many (`GetManyAsync` beside `GetAsync`).
- Integration event payloads: IDs and primitives only.
- Decorator chain: commands get `Validation` → `Logging` → `DomainEventDispatch`; queries get `Logging`
  only. Scope decorators registered **after** `AddModuleCqrs` so they wrap outermost.

### Deliberate divergences from dms-modular — do not "fix" them

| Divergence | Why |
|---|---|
| One module owns HR **and** Identity | Association's D4. Avoids splitting `Employee : IdentityUser<Guid>` for no benefit while there is only one module. |
| Identity keys are **`Guid`**, not `string` | Association is `IdentityUser<Guid>` throughout and every FK is a uuid. This is a type parameter on `IdentityDbContext<,,,…>`; it breaks no rule. |
| Permission strings keep the `HR.` / `Identity.` prefix | Association's 56 + 7 constants are already `Module.Entity.Action`, already seeded, already referenced in role claims. Renaming them to dms-modular's `employees.read` style would invalidate existing role assignments for no gain. |
| Neutral culture is `ar`; error descriptions are localized | Association rule 6: Arabic first, no hardcoded strings. `Error.Code` becomes a resource key resolved at the API boundary against `Accept-Language`, defaulting to `ar`. dms-modular has no equivalent. |
| No tests, no architecture tests | Your call. §3 says what it removes. |

---

## 5. The module

Schema `hr`. One `HrDbContext`. Stock `AspNet*` table names preserved — they move from SQL Server `dbo`
to Postgres `hr`, keeping their names so Identity's own conventions still hold.

### Entities (`Hr.Domain`, all internal)

**Identity side**

| Entity | From | Notes |
|---|---|---|
| `Employee : IdentityUser<Guid>` | `Hr.Domain.Identity.Employee` | **Unchanged from Association.** Both the HR record and the login. |
| `AppRole : IdentityRole<Guid>` | `Hr.Domain.Identity.AppRole` | `IsSystemRole` flag preserved |
| `AppRoleClaim` | `dbo.AspNetRoleClaims` | Permission claims |
| `RefreshToken` | *new* | Replaces `dbo.UserSessions` for the stateless API |
| `UserPermissionOverride` | `dbo.UserPermissionOverrides` | Grant/deny with expiry |
| `PasswordHistoryEntry` | `dbo.PasswordHistory` | Password-reuse policy |
| `PermissionCatalogEntry` | `dbo.PermissionCatalog` | Derived from `IPermissionCatalog`, seeded not authored |
| `LoginAccessPolicy` | `LoginAccessEvaluator` + `shared.Settings` | Was `AccessConfig` |

**HR side**

| Entity | From | Notes |
|---|---|---|
| `Department` | `hr.Departments` | Self-referencing parent, `ManagerId` → `Employee` |
| `JobTitle` | `hr.JobTitles` | Lookup |
| `ContractType` | `hr.ContractTypes` | Lookup |
| `LeaveType` | `hr.LeaveTypes` | Accrual rules, whether it consumes balance |
| `Leave` | `hr.Leaves` | Request, approval state machine |
| `LeaveDay` | `hr.LeaveDays` | One row per day, half-day flag |
| `LeaveBalance` | `hr.LeaveBalances` | Per employee, per leave type, per year |

Pure domain logic carried over unchanged, because it already has no EF and no I/O: `LeaveBalanceCalculator`,
`PermissionEvaluator`, `LoginAccessEvaluator`, `PermissionSet`.

Errors in `Hr.Domain/Errors/`: `EmployeeErrors`, `DepartmentErrors`, `LeaveErrors`, `LookupErrors`,
`AuthErrors`, `RoleErrors`, `PermissionErrors`.

### Public surface (`Hr.Contracts`)

```
HrPermissions.cs              HR.Employees.*, HR.Departments.*, HR.Leaves.*, HR.LeaveTypes.*, HR.Lookups.*
IdentityPermissions.cs        Identity.Roles.*, Identity.PasswordPolicy.*, Identity.AccessPolicy.*
SystemRoleNames.cs            system role names
IEmployeeDirectory.cs         the seam Inventory will read employees through — Association already
                              depends on exactly this shape. Every get has a GetManyAsync sibling.
IPermissionCatalog.cs         aggregates every module's IModulePermissions
Auth/AuthContracts.cs         Login, Refresh, Revoke, ChangePassword commands + responses
Roles/RolesContracts.cs
Permissions/PermissionsContracts.cs
Policy/PolicyContracts.cs
Employees/EmployeeContracts.cs
Departments/DepartmentContracts.cs
Leaves/LeaveContracts.cs
Lookups/LookupContracts.cs
IntegrationEvents.cs          EmployeeHired, EmployeeStatusChanged, EmployeeAccessGranted,
                              EmployeeAccessRevoked, LeaveApproved, LeaveRejected, LeaveCancelled
```

The integration events have no consumer yet — Inventory and Notification are the eventual subscribers.
Publish them anyway via `db.Outbox().Enqueue(...)` in the same `SaveChangesAsync` as the business write.
`OutboxProcessor` treats zero handlers as a successful no-op, and retrofitting event publication later is
far more painful than emitting them from the start.

### Features (`Hr.Application/Features/`) — 73 total

| Folder | Features | Count |
|---|---|---|
| `Auths/` | `Login`, `RefreshToken`, `RevokeToken`, `ChangePassword` | 4 |
| `Roles/` | `CreateRole`, `UpdateRole`, `DeleteRole`, `GetRole`, `GetAllRoles`, `AssignRoleToUser`, `RemoveRoleFromUser`, `GetUserRoles` | 8 |
| `Permissions/` | `GetAllPermissions`, `GetRolePermissions`, `AssignPermissionToRole`, `RemovePermissionFromRole`, `GetUserPermissions`, `GetUserEffectivePermissions`, `GrantPermissionOverride`, `DenyPermissionOverride`, `RevokePermissionOverride` | 9 |
| `Policy/` | `GetPasswordPolicy`, `UpdatePasswordPolicy`, `GetLoginAccessPolicy`, `UpdateLoginAccessPolicy` | 4 |
| `Employees/` | `Create`, `Update`, `UpdateIdentity`, `Get`, `GetList`, `ChangeStatus`, `GrantAccess`, `RevokeAccess`, `ResetPassword`, `Unlock`, `AssignRoles`, `AssignPermissions`, `UploadProfileImage`, `RemoveProfileImage`, `UploadContract`, `RemoveContract` | 16 |
| `Departments/` | `Create`, `Update`, `Delete`, `Get`, `GetList`, `AssignManager`, `UnassignManager`, `MoveEmployee`, `RemoveEmployee` | 9 |
| `Leaves/` | `Request`, `Create`, `Approve`, `Reject`, `Cancel`, `Get`, `GetList`, `GetMyLeaves`, `GetBalances`, `OverrideBalance`, `RecalculateBalance` | 11 |
| `LeaveTypes/` | `Create`, `Update`, `Get`, `GetList` | 4 |
| `Lookups/` | `JobTitles` and `ContractTypes`: `Create`, `Update`, `Get`, `GetList` each | 8 |

The six access features (`GrantAccess`, `RevokeAccess`, `ResetPassword`, `Unlock`, `AssignRoles`,
`AssignPermissions`) are the ones the merge simplifies most. In revision 1 each crossed a module
boundary through `IUserProvisioning` / `IUserAdministration`. Here each is an ordinary handler taking
`UserManager<Employee>` and `HrDbContext`, committing in one transaction.

### Infrastructure (`Hr.Infrastructure`)

```
HrModule.cs
Authentication/           IJwtProvider, JwtOptions, JwtProvider
Decorators/               IEmployeeAccessGuard, EmployeeScopeDecorator, EmployeeScopeRegistration
Endpoints/                AuthEndpoints, RoleEndpoints, PermissionEndpoints, PolicyEndpoints,
                          EmployeeEndpoints, DepartmentEndpoints, LeaveEndpoints,
                          LeaveTypeEndpoints, LookupEndpoints
Persistence/              HrDbContext.cs, HrDbContextFactory.cs
Persistence/Configurations/   one IEntityTypeConfiguration per entity (15)
Persistence/Migrations/
Persistence/Seeders/      DefaultRoles, RoleSeeder, RoleClaimSeeder, AdminUserSeeder, LookupSeeder,
                          SettingsSeeder
Services/                 EffectivePermissionService, PermissionService, RoleService,
                          PermissionCatalog, EmployeeDirectory, FileStorage
```

`HrDbContext` derives from
`IdentityDbContext<Employee, AppRole, Guid, IdentityUserClaim<Guid>, IdentityUserRole<Guid>, IdentityUserLogin<Guid>, AppRoleClaim, IdentityUserToken<Guid>>`,
calls `base.OnModelCreating`, then `HasDefaultSchema("hr")`, `ApplyConfigurationsFromAssembly`,
`ConfigureOutbox(ownsMigration: false)`, `ConfigureAudit(ownsMigration: false)`.

`HrModule.Register`, in order:

1. `services.AddModuleDbContext<HrDbContext>(cfg)`
2. `services.AddIdentityCore<Employee>().AddRoles<AppRole>().AddEntityFrameworkStores<HrDbContext>().AddDefaultTokenProviders()`
3. `services.AddSingleton<IModulePermissions>(new ModulePermissionsSet("Hr", [ ...34 constants... ]))`
4. `services.Configure<JwtOptions>(...).ValidateDataAnnotations().ValidateOnStart()`
5. module services (`IEmployeeDirectory`, `IPermissionCatalog`, `IEffectivePermissionService`, …)
6. `services.AddModuleCqrs<HrDbContext>(Assembly.Load("Hr.Application"))`
7. `services.AddEmployeeScopeDecorator(typeof(HrPermissions).Assembly)` — **after** step 6
8. `services.AddModuleIntegrationEvents<HrDbContext>(typeof(HrModule).Assembly)`

`SeedAsync` is overridden and idempotent: roles → role claims (diffed against `IPermissionCatalog`,
never a hard-coded list) → lookups → settings → admin user.

**No registration endpoint.** Logins are created only through the `GrantAccess` feature.

### What replaces `UserSessions` / `SessionHeartbeat` / `ActivityTracker`

The WPF app polled `dbo.UserSessions` from a long-lived process to enforce idle timeout and forced
logout. The API replaces all three with: a short-lived access token (15 min), `RefreshToken` rows with
rotation and revocation, and security-stamp validation on refresh so a password change or a permission
revocation invalidates outstanding tokens. `dbo.UserSessions` is **not** migrated.

---

## 6. Permission inventory

Of Association's 63 constants, **34 are in scope**, all declared by the one module.

| Group | Count | Status |
|---|---|---|
| `HR.Employees.*` | 15 | In scope |
| `HR.Departments.*` | 4 | In scope |
| `HR.Leaves.*` | 8 | In scope |
| `HR.LeaveTypes.*` | 3 | In scope |
| `Identity.Roles.*` | 5 | In scope |
| `Identity.PasswordPolicy.*` | 2 | In scope |
| `HR.AccessConfig.*` | 2 | Renamed `Identity.AccessPolicy.View` / `.Update` — login access policy is not an HR concept, and the rename costs nothing while the catalog is being reseeded anyway |
| `HR.Reports.*`, `HR.Dashboard.*` | 4 | Deferred with reporting |
| `HR.Schedules.*`, `HR.Holidays.*` | 8 | Out of scope |
| `HR.Attendance.*` | 5 | Out of scope |
| `HR.Devices.*`, `HR.Biometric.*` | 7 | Out of scope |

**Gap to close in session H1:** Association declares no permission constants for job titles or contract
types, yet `JobTitleCommands.cs` and `ContractTypeCommands.cs` exist. Read FR §4.1 and either find the
constants they reuse or add `HR.Lookups.View` / `.Create` / `.Update`. Do not guess.

Authorization order stays dms-modular's: **route claims (403) → scope decorator (404) → aggregate
state (409)**.

### Manager scoping

Association enforces *"a Manager must not read outside their departments even with an explicit Id"* via
`ApplyScope` on every employee-scoped query — rule 4 of its contract. Here it is a scope decorator:
`IEmployeeScoped { Guid EmployeeId; string UserId; }` in `Hr.Contracts`, `EmployeeScopeDecorator` +
`IEmployeeAccessGuard` in `Hr.Infrastructure/Decorators/`, registered **after** `AddModuleCqrs` so it
wraps outermost, scanning **`Hr.Contracts`** — where the command records live. Scanning the wrong
assembly silently decorates nothing, and with no tests nothing will tell you. On failure it collapses to
`EmployeeErrors.NotFound` — 404, never 403.

This must be in place before the first employee query endpoint ships.

---

## 7. Data migration

The existing SQL Server database has real data. The move to Postgres is a one-way copy, run once at
cutover, not a dual-write. **With one module this is a straight table copy** — no entity split, no
nullable-FK backfill.

| Step | Detail |
|---|---|
| 1 | Generate the Postgres schema from the new migration, empty. |
| 2 | Copy `dbo.AspNet*` → `hr."AspNet*"`, keys unchanged (uuid → uuid). Password hashes carry over — ASP.NET Identity's hasher is provider-independent. |
| 3 | Copy the employee rows, `dbo.PasswordHistory`, `dbo.UserPermissionOverrides`. Do **not** copy `dbo.UserSessions`. |
| 4 | Copy departments, job titles, contract types, leave types, leaves, leave days, leave balances. |
| 5 | Reseed `PermissionCatalog` and role claims from `IPermissionCatalog` — do not copy them. The in-scope set is smaller, and stale claims for out-of-scope permissions must not survive. |
| 6 | Verify: row counts per table, and one reconciliation query per FK. |

**Arabic collation.** Association enforces an Arabic collation via
`Ams.DbMigrator/Provisioning/DatabaseCollation.cs`. Postgres needs the equivalent — `CREATE COLLATION`
with an ICU `ar-EG` locale, applied to name columns. Without it, sorting Arabic employee names is wrong.
Settle this in session B2, before the first migration.

**`shared.Settings`.** Association's settings accessor (`ISettingsAccessor.cs`, 12 KB) holds password
policy, login access policy and attendance settings in one table. Keep the first two; attendance
settings are dropped with attendance.

---

## 8. Session plan

Each session ends with: `dotnet build Ams.Modular.slnx -warnaserror` clean with zero warnings,
`dotnet format --verify-no-changes` clean, the session's stated manual verification steps run by hand
and reported, `PROGRESS.md` updated, one commit.

Manual verification matters more than usual here, because it is the only verification there is.

### Phase B — foundation

| # | Session | Manual verification |
|---|---|---|
| B1 | Repo, `Ams.Modular.slnx`, `Directory.Build.props`, `Directory.Packages.props`, `global.json`, `.editorconfig`, `CLAUDE.md`, docker-compose for Postgres 17 | `dotnet build` on an empty solution; `docker compose up -d` gives a reachable database |
| B2 | Port `SharedKernel` (9 files) and `BuildingBlocks` (CQRS, decorators, outbox/inbox, pagination, `IModulePermissions`) from dms-modular. Decide the Arabic ICU collation. | Builds clean; the decorator registration compiles against a throwaway handler |
| B3 | Port `BuildingBlocks.Web` (`IModule`, `IEndpoint`, `ModuleDiscovery`, `RequirePermission`, `ResultHttpExtensions`, `ModuleDependencyOrder`) and scaffold `Api` | `/health` returns 200; `/scalar` renders in Development |

### Phase H — the module

| # | Session | Manual verification |
|---|---|---|
| H1 | Four projects, added to `slnx`. `Hr.Domain` entities, enums, errors, and the four pure evaluators. **Resolve the lookup-permission gap.** | Builds clean; `Hr.Domain` has no EF Core reference |
| H2 | `HrDbContext` (Identity-derived), 15 configurations, `HrDbContextFactory`, initial migration, `SchemaOrder` | `dotnet ef database update` applies clean; schema inspected by hand against `schema.generated.sql` |
| H3 | `HrModule.Register` end to end, `JwtProvider`, `JwtOptions`, `Auths/` 4 features, `AuthEndpoints` | Login returns a token carrying `roles` and `permissions` claims; a protected endpoint rejects a missing token |
| H4 | `Roles/` 8 features + `RoleEndpoints` | Create, assign, list a role through the API |
| H5 | `Permissions/` 9 features + `PermissionEndpoints`. Port `PermissionEvaluator` into `EffectivePermissionService`. | Effective permissions checked by hand for: role claim only, grant override, deny override, expired override |
| H6 | Seeders (`DefaultRoles`, `RoleSeeder`, `RoleClaimSeeder`, `LookupSeeder`, `SettingsSeeder`, `AdminUserSeeder`) + `SeedAsync` | Start the API twice against the same database — the second start changes no rows |
| H7 | `Policy/` 4 features + `PolicyEndpoints` | Password policy change takes effect on the next password set |
| H8 | `IEmployeeScoped`, `EmployeeScopeDecorator`, `IEmployeeAccessGuard`, registered after `AddModuleCqrs`, scanning `Hr.Contracts` | **Critical.** Sign in as a manager, request an employee id outside their departments, confirm 404 — not 403, not 200 |
| H9 | `Lookups/` 8 features + `LookupEndpoints` | CRUD both lookups through the API |
| H10 | `Departments/` 9 features + `DepartmentEndpoints` | Tree, manager assignment, employee move |
| H11 | `Employees/` part 1: `Create`, `Update`, `UpdateIdentity`, `Get`, `GetList` + `EmployeeDirectory` | Every list projects straight to the DTO via `Select` — never load-then-map. Check the generated SQL. |
| H12 | `Employees/` part 2: `ChangeStatus`, `GrantAccess`, `RevokeAccess`, `ResetPassword`, `Unlock`, `AssignRoles`, `AssignPermissions` | Grant access to an employee with none, sign in as them, revoke, confirm the next refresh fails |
| H13 | `Employees/` part 3: profile image and contract upload/remove | Size and content-type rejection verified by hand |
| H14 | `LeaveTypes/` 4 features + `LeaveTypeEndpoints` | — |
| H15 | `Leaves/` part 1: `Request`, `Create`, `Get`, `GetList`, `GetMyLeaves` | Day count matches the working-day policy decided in Q1 |
| H16 | `Leaves/` part 2: `Approve`, `Reject`, `Cancel`, the state machine, integration events | Approving twice returns 409; the outbox row is written in the same transaction |
| H17 | `Leaves/` part 3: `GetBalances`, `OverrideBalance`, `RecalculateBalance` | Balance after approve/cancel matches `LeaveBalanceCalculator` by hand |

### Phase C — cutover

| # | Session | Manual verification |
|---|---|---|
| C1 | Data migration script, SQL Server → Postgres | Row counts and FK reconciliation on a copy of production; sign in with a real pre-existing password |
| C2 | Deployment, CI, `CLAUDE.md` finalised, deployment runbook | Clean deploy to a fresh machine |

**22 sessions, 73 features.** Roughly 6–9 weeks for one developer, assuming BuildingBlocks ports cleanly
from dms-modular rather than being rewritten.

Revision 1 was 53 sessions. Merging the modules removed the entity split, the cross-schema FK, the four
cross-module contract interfaces and the two-module data migration; dropping tests removed the whole
test phase and the per-session test work.

---

## 9. Open questions

Four block early sessions.

1. **Leave-day counting without holidays or schedules.** `LeaveBalanceCalculator` currently counts
   working days using `WorkingDayEvaluator` + `hr.Holidays` + `hr.WorkSchedules`, all three now out of
   scope. Proposed default: a `WorkingDayPolicy` value object in `Hr.Domain` with a configurable weekend
   (Friday + Saturday for Egypt) and no holiday calendar, leaving a seam for both when attendance is
   built. **Confirm before H1** — it changes what a leave request deducts.
2. **One department per employee, or many?** Association has no `EmployeeDepartments` table today. If
   single, `DepartmentId` goes on `Employee`; if many, add the join row. **Blocks H1.**
3. **Arabic collation in Postgres.** `CREATE COLLATION` with an ICU `ar-EG` locale on the name columns,
   or Arabic sorting is wrong. **Blocks B2 and the first migration.**
4. **File storage** for profile images and employee contracts — object storage, a Postgres large object,
   or server disk? Currently an SMB share provisioned by `Ams.DbMigrator`. **Blocks H13.**

Two more, less urgent:

5. **Are the four HR report/dashboard permissions deferred or deleted?** They are out of scope for the
   build; the question is whether `RoleClaimSeeder` should still emit them so existing roles keep them.
6. **Does the WPF app keep running against SQL Server after cutover?** If yes, this is two databases and
   the migration is not one-way, which needs a decision on which side owns writes. If no, C1 is a hard
   cutover and the API is the only way into HR data from that moment. Any client for it is a separate
   plan, not this one.
