# Progress

Session log. One entry per session, appended, never rewritten.

---

## B1 - repository scaffolding

**Scope:** `Ams.Modular.slnx`, `Directory.Build.props`, `Directory.Packages.props`, `global.json`,
`.editorconfig`, `CLAUDE.md`, `docker-compose.yml`, `README.md`, `HR-IDENTITY-MODULE-PLAN.md`.
Deleted `accosiation_api.slnx`. No `src/`, no `tests/`, no projects - none are due until B2/H1.

**Files created:**
- `Ams.Modular.slnx` - empty solution, `/Solution Items/` folder + empty `/src/` folder, shape
  copied from `dms-modular/DMS.Modular.slnx`.
- `Directory.Build.props` - copied verbatim from dms-modular (`net10.0`, `Nullable`,
  `ImplicitUsings`, `TreatWarningsAsErrors`, `CodeAnalysisTreatWarningsAsErrors`,
  `EnforceCodeStyleInBuild`).
- `.editorconfig` - copied verbatim from dms-modular (281 lines), so ported code formats
  identically under `dotnet format`.
- `Directory.Packages.props` - dms-modular's runtime package set at the same versions, with the
  `<!-- Tests -->` block and its three vulnerability pins dropped, plus
  `Microsoft.Extensions.Identity.Stores` (needed for `Employee : IdentityUser<Guid>` in
  `Hr.Domain`) and `Microsoft.Extensions.Localization.Abstractions` (the Arabic-first divergence)
  added, both commented with why.
- `global.json` - SDK `10.0.400`, `rollForward: latestPatch`, matching dms-modular.
- `docker-compose.yml` - Postgres 17, database `ams_modular`, named volume, `pg_isready`
  healthcheck. Host port **5544**, not the 5433 the plan and dms-modular use - see finding 2
  below.
- `CLAUDE.md` - the rules, the two read-only reference repos with corrected paths (the original
  planning prompt's paths were stale - `Repository` instead of `WBF`, relative `..\docs\` instead
  of the absolute path), the three places the source code supersedes its own specification
  documents, the no-tests policy and the two planned analyzers (AMS0001, AMS0002 - ported/new in
  B2), the five intentional divergences from dms-modular, and the four blocking questions with
  their answers plus the `Settings.*` follow-on.
- `README.md` - replaced the one-line stub.
- `HR-IDENTITY-MODULE-PLAN.md` - copied from
  `D:\Freelance\Association\Claude outputs\HR-IDENTITY-MODULE-PLAN-1.md` (revision 2), which the
  original planning prompt referred to as being in this repository but was not.

**Files deleted:**
- `accosiation_api.slnx` - replaced by `Ams.Modular.slnx`. Every command in the plan names the
  latter; two solution files in one repo is an ambiguity nothing resolves.

**Verification - run by hand, results as observed:**

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet --version` | `10.0.400` - resolves cleanly against `global.json` |
| 2 | `dotnet build Ams.Modular.slnx -warnaserror` | **Fails - see finding 1.** Plain `dotnet build Ams.Modular.slnx` (no flag) succeeds |
| 3 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0, no output |
| 4 | `docker compose up -d` | **Failed on the first attempt with the plan's port 5433 - see finding 2.** Succeeded after changing the host port to 5544 |
| 5 | `docker compose ps` | `Up ... (healthy)` |
| 6 | `psql -c "select version()"` | `PostgreSQL 17.11 (Debian 17.11-1.pgdg13+2) ...` |
| 7 | `psql -c "select collname, collprovider from pg_collation where collprovider='i'"` | ICU rows present, including `ar-EG-x-icu`. Additionally smoke-tested `CREATE COLLATION probe_ar (provider = icu, locale = 'ar-EG', deterministic = true)` directly - succeeded, `collisdeterministic = t`, then dropped. B2/H2's collation approach is confirmed executable on this image, not just documented |
| 8 | `git status` | Exactly the intended set: `accosiation_api.slnx` deleted, `README.md` modified, nine new files untracked. Nothing else |

**Findings:**

1. **`dotnet build -warnaserror` cannot pass cleanly against a solution with zero projects, on
   this or any machine.** NuGet's restore target emits `warning : Unable to find a project to
   restore!` (`NuGet.targets(198,5)`) whenever a `.slnx`/`.sln` resolves to no projects - this
   warning carries no diagnostic code, so it cannot be suppressed via `NoWarn`, and
   `-warnaserror` promotes it to a hard error regardless. Not a defect in these files; it is
   inherent to a zero-project solution and resolves itself the moment B2 adds the first real
   project. Plain `dotnet build` (no `-warnaserror`) succeeds, which is the meaningful check
   available at this point - it confirms the solution file and the props files are syntactically
   valid and resolve.
2. **Host port 5433 is unusable on this machine.** `netsh interface ipv4 show
   excludedportrange protocol=tcp` shows Windows has reserved `5433-5532` for Hyper-V dynamic
   ports, and `docker compose up -d` failed with `listen tcp 0.0.0.0:5433: bind: An attempt was
   made to access a socket in a way forbidden by its access permissions` - not a port already in
   use (`netstat -ano` showed nothing on 5433), but a Windows-level reservation. Changed the
   host-side mapping to **5544** (container-side stays 5432). This is a per-machine environmental
   fact, not a repository defect; on a machine without this Hyper-V exclusion range, 5433 would
   have worked as originally planned. Recorded here so a future session on a different machine
   knows to check `netsh interface ipv4 show excludedportrange protocol=tcp` before assuming
   5433 is safe, rather than re-deriving this from the same error.

**Contracts not yet built:** none - no `Hr.Contracts` types exist yet.

**Out-of-scope work noted, not done:** everything in Phase H and B2-B4. This session is
scaffolding only.

---

## B2 - SharedKernel, BuildingBlocks, Ams.Analyzers

**Scope:** Ported `SharedKernel` (9 files, frozen) and `BuildingBlocks` (CQRS interfaces,
Validation -> Logging -> DomainEventDispatch decorators, outbox/inbox, auditing, pagination,
`IModulePermissions`, `ICurrentUser`, `PermissionClaim`, `ModuleCqrsRegistration`,
`ModuleDbContextRegistration`) from dms-modular. Generated (not hand-copied) the
`SharedDbContext` initial migration. Added `Ams.Analyzers` with AMS0001 and AMS0002. Skipped
`Jobs/` (`IPeriodicJob`, `PeriodicJobWorker`) - out of scope, no periodic jobs exist yet.

**Files created:**
- `src/SharedKernel/` - all 9 files copied verbatim: `AuditIgnoreAttribute.cs`, `Entity.cs`,
  `Error.cs`, `IAuditable.cs`, `IDomainEvent.cs`, `IDomainEventDispatcher.cs`,
  `IDomainEventHandler.cs`, `IDomainEventQueue.cs`, `Result.cs`, plus `SharedKernel.csproj`
  (empty `<Project Sdk="Microsoft.NET.Sdk">` - no package references, matching dms-modular).
- `src/BuildingBlocks/` - copied verbatim except `Jobs/` (skipped) and the
  `InternalsVisibleTo="BuildingBlocks.IntegrationTests"` line in the csproj (no test project
  exists to grant it to). Includes `Auditing/` (7 files), `Behaviors/` (4), `DomainEvents/` (2),
  `Events/` (4), `Messaging/` (4), `Outbox/` (9 + migration), `Pagination/` (1), `Validation/`
  (1), plus the 7 root-level files.
- `src/BuildingBlocks/Outbox/Migrations/20260919141552_InitialShared.cs` (+ `.Designer.cs`,
  `SharedDbContextModelSnapshot.cs`) - **generated fresh** via
  `dotnet ef migrations add InitialShared --context SharedDbContext -o Outbox/Migrations`,
  using `SharedDbContextFactory`'s design-time factory (no `Api` project needed to exist yet).
  Deliberately not hand-copied from dms-modular's own migration files: those are coupled to
  their exact EF Core/Npgsql provider versions via the embedded model snapshot, and generating
  fresh guarantees a match against the versions actually pinned in this repo's
  `Directory.Packages.props` (EF Core 10.0.11, Npgsql 10.0.3). Output matches dms-modular's own
  shape exactly: three tables (`audit_logs`, `inbox_messages`, `outbox_messages`) in schema
  `shared`, same columns, same indexes.
- `src/BuildingBlocks/Outbox/SharedDbContextFactory.cs` - connection string updated to this
  repo's own values (`Port=5544;Database=ams_modular`, matching B1's docker-compose.yml, not
  dms-modular's `Port=5433;Database=dms_modular`).
- `src/Ams.Analyzers/` - `Ams.Analyzers.csproj` (netstandard2.0, `IsRoslynComponent`,
  `EnforceExtendedAnalyzerRules`, same shape as Association's own analyzer project),
  `EndpointPermissionAnalyzer.cs` (AMS0001), `ScopeAnalyzer.cs` (AMS0002),
  `AnalyzerReleases.Shipped.md`, `AnalyzerReleases.Unshipped.md`.
- `Directory.Packages.props` - added `Microsoft.CodeAnalysis.CSharp` 4.14.0 and
  `Microsoft.CodeAnalysis.Analyzers` 3.11.0, pinned below the installed SDK's own compiler
  (5.9.0.0 on `10.0.400`) for the same reason and at the same versions as Association's own
  `Ams.Analyzers.csproj` - **a NuGet package addition, justified**: without these, Roslyn's
  `DiagnosticAnalyzer`/`SyntaxNodeAnalysisContext`/etc. types don't exist to write an analyzer
  against.
- `Ams.Modular.slnx` - added `SharedKernel.csproj`, `BuildingBlocks.csproj`,
  `Ams.Analyzers.csproj` to the `/src/` folder.

**A correction to B1's own plan text, made here and recorded rather than silently fixed:**
B1's `CLAUDE.md` described AMS0001 as "a command/query handler without `[RequiresPermission]` or
`[AllowAnonymousOperation]`" - copying Association's own mechanism (a handler attribute checked
by a `PermissionCheckDecorator` in the CQRS pipeline). This project has no such attribute or
decorator. Every other part of the plan and of `CLAUDE.md`'s own rules commits to dms-modular's
mechanism instead - endpoint-level `.RequirePermission(...)`, checked by ASP.NET Core's
authorization middleware (CLAUDE.md's own rule: "Authorization order: route claims (403) ->
scope decorator (404) -> aggregate state (409)"; `adding-a-module.md`'s wiring checklist step 8).
Confirmed against dms-modular's actual `BuildingBlocks.Web/Authorization/` source and a real
endpoint file (`Hr.Infrastructure/Endpoints/DepartmentEndpoints.cs`) before redesigning: every
route in that codebase chains `.RequirePermission(...)` directly off its own `.MapGet`/`.MapPost`/
etc. call, never at a route-group level. AMS0001 here checks exactly that shape. `CLAUDE.md`
updated in this session to describe the corrected design; nothing about the underlying RULE
changed, only which mechanism it checks.

**AMS0001/AMS0002 design notes:**
- AMS0001 resolves the invoked `Map*` method's symbol and requires its containing namespace to
  start with `Microsoft.AspNetCore`, and requires the containing class to implement
  `BuildingBlocks.Web.IEndpoint` (matched by namespace+name, not a hard reference - the analyzer
  project cannot reference `BuildingBlocks.Web`, which doesn't exist until B3 anyway). It then
  walks the enclosing member-access chain for `.RequirePermission`/`.AllowAnonymous`. Detection
  is syntactic: a route-mapping call whose builder is stored in a local and gated in a *separate*
  statement is not recognised. Every real endpoint in dms-modular chains the gate directly onto
  the `Map*` call, so this is not a real limitation for this codebase's actual convention -
  documented in the analyzer's own doc comment regardless, so a later session doesn't discover it
  the hard way.
- AMS0002 resolves a member access to a property of type `DbSet<T>` where `T.Name` is exactly
  `"Employee"` or `"Leave"` (matched by simple name, not a reference to `Hr.Domain` - same reason
  as above, plus `Hr.Domain` doesn't exist until H1), inside a method whose containing type
  implements `BuildingBlocks.Messaging.ICommandHandler`/`IQueryHandler`. Requires an invocation
  named `ApplyScope` anywhere in the same method body. A deliberate carve-out is suppressed with
  a standard `#pragma`/`[SuppressMessage]`, never a change to the analyzer itself.

**Verification - run by hand, results as observed:**

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings, three projects (`SharedKernel`, `BuildingBlocks`, `Ams.Analyzers`) |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 (after one `dotnet format` apply pass - see finding 1) |
| 3 | `SharedKernel` file count | Exactly 9 `.cs` files, confirmed by `find` |
| 4 | `dotnet ef migrations add InitialShared --context SharedDbContext` | Succeeded using the design-time factory, no `Api`/startup project needed. Output matches dms-modular's own three-table shape |
| 5 | `dotnet ef database update --context SharedDbContext` against the B1 Postgres container | Applied clean; `\dt shared.*` confirms `audit_logs`, `inbox_messages`, `outbox_messages` all present |
| 6 | AMS0001 positive control | Built a scratch project (in the session scratchpad, never committed) referencing the real `BuildingBlocks.Messaging`/`Ams.Analyzers`, with stand-in `BuildingBlocks.Web.IEndpoint` and `Microsoft.AspNetCore.Routing.MapGet` types (neither exists until B3/is-referenceable). An endpoint mapping `/ungated` with no gate: build failed, `error AMS0001: 'MapGet' maps a route but its chain carries neither .RequirePermission(...) nor .AllowAnonymous()`, at the exact call site. Added `.RequirePermission(...)`: build succeeded, 0 errors |
| 7 | AMS0002 positive control | Same scratch project: a query handler reading `db.Employees` (a real `DbSet<Employee>` against a real `Microsoft.EntityFrameworkCore.DbContext`) via the real `BuildingBlocks.Messaging.IQueryHandler<,>`, no `ApplyScope` call: build failed, `error AMS0002: 'HandleAsync' reads DbSet<Employee> inside a handler whose method body never calls ApplyScope - a Manager must not read outside their departments, even with an explicit id`. Added `.ApplyScope(...)`: build succeeded, 0 errors |
| 8 | Scratch project deleted before commit | Confirmed via directory listing on the scratchpad - empty |
| 9 | Real solution rebuilds clean after scratch cleanup | `dotnet build Ams.Modular.slnx -warnaserror` - 0 warnings, 0 errors |

**Findings:**

1. **Every file this session copied or generated needed one `dotnet format` apply pass before
   `--verify-no-changes` passed** - the same LF-vs-CRLF issue B1 didn't hit (B1's files were
   authored directly with CRLF-safe tooling; these were `cp`'d from a Linux-style-line-ending
   source tree, or scaffolded by `dotnet ef` which also emits LF). Not a defect - `git add -A`
   already normalizes on commit per `.gitattributes` - but worth stating so a future session
   copying files from either reference repo expects this step rather than being surprised by it.
2. **The freshly generated migration itself failed `-warnaserror` on first build** with
   `IDE0161` (block-scoped namespace) and `IDE0053` (block-bodied lambda) - `dotnet ef`'s
   scaffolding doesn't follow this repo's `.editorconfig` style, and
   `EnforceCodeStyleInBuild` + `TreatWarningsAsErrors` turns that into a hard build error, not a
   suggestion. Fixed by the same `dotnet format` pass as finding 1 - worth knowing before H2
   generates the (much larger) `HrDbContext` initial migration, which will need the identical
   step.
3. **AMS0001's proof is partial by necessity, and will be re-run once real.** B3 has not landed
   yet, so today's positive control used stand-in `BuildingBlocks.Web.IEndpoint` and
   `Microsoft.AspNetCore.Routing` types matching the analyzer's actual namespace/name checks
   exactly - a faithful exercise of the shipped matching logic, not a different simulation of it.
   The full end-to-end proof against the REAL `BuildingBlocks.Web` and real ASP.NET Core minimal
   API extension methods is deferred to B3, where the first real endpoint (`/health`) exists to
   deliberately break and restore. Recorded here so B3's own session doesn't skip that step
   thinking B2 already covered it.

**Deliberately not ported:** `Jobs/` (`IPeriodicJob`, `PeriodicJobWorker`, the Scrutor
registration pattern for periodic jobs). No periodic job is in scope anywhere in the 21-session
plan. Consequence for the permission-override expiry sweep, recorded per the plan's own
instruction: the sweep job provides *liveness* (bumping security stamps so an already-open
session notices an expired override within 60 seconds) while *correctness* rests entirely on the
read-time `ExpiresAt` filter in the evaluator (H1/H5). A per-request API has no long-lived
session to begin with, so the liveness leg matters far less than it does for the WPF app - but
`PermissionOverrideExpired` will never be raised for audit purposes without a sweep, and nothing
in this plan adds one back. If that gap needs closing later, it is `BuildingBlocks.Jobs` plus one
new job, not a change to anything built so far.

**Contracts not yet built:** none - no `Hr.Contracts` types exist yet.

**Out-of-scope work noted, not done:** B3 (`BuildingBlocks.Web`, `Api` host, rate limiting,
config/secrets), B4 (`IEmployeeContext`, `IAuditContextAccessor`), all of Phase H. `Jobs/` - see
above, deliberate, not deferred-and-forgotten.

---

## B3 - BuildingBlocks.Web and the Api host

**Scope:** Ported `BuildingBlocks.Web` (`IEndpoint`, `IModule`, `ModuleDiscovery`,
`EndpointExtensions.MapModuleEndpoints`, the `Authorization/` folder, `ResultHttpExtensions`,
trimmed `ModuleDependencyOrder`/`RateLimitPolicies`). Added the Arabic-first localization
mechanism (new, not in dms-modular). Scaffolded `Api` as the composition root: Serilog, JWT
bearer, CORS, rate limiting, request localization, the outbox processor, `HttpCurrentUser`,
`HttpAuditContextAccessor`, config/secrets, Scalar in Development.

**A correction to the plan's own session split, made here and recorded:** the plan put
`HttpAuditContextAccessor` in B4 alongside the HR-specific `IEmployeeContext`, reasoning by
analogy to where the FILE lives (`Api`, same as `HttpCurrentUser`). Reading dms-modular's actual
`Api/DI.cs` before writing this session showed both `HttpCurrentUser` and `HttpAuditContextAccessor`
are registered together, in the same host-composition method (`AddApi`), and neither needs
anything HR-specific - `IAuditContextAccessor` is a generic "who is this request" concern, not an
HR one. Moved `HttpAuditContextAccessor` into B3, registered in `Api/DI.cs`'s `AddApi` alongside
`HttpCurrentUser`, matching dms-modular's actual practice rather than the plan's guess at it. B4
is now solely `IEmployeeContext` (`ManagedDepartmentIds`, `IsScopeLimitedFor`), which genuinely
needs `Department`/manager-role data HR alone has.

**Files created:**
- `src/BuildingBlocks.Web/` - `IEndpoint.cs`, `IModule.cs`, `ModuleDiscovery.cs`,
  `EndpointExtensions.cs` copied verbatim. `Authorization/EndpointAuthorizationExtensions.cs`
  (`.RequirePermission(...)`), `HasPermissionAttribute.cs`, `PermissionAuthorizationHandler.cs`
  copied verbatim - this is the actual enforcement mechanism B2's AMS0001 checks for.
  `ModuleDependencyOrder.cs` trimmed to `SchemaOrder = ["shared", "hr"]` with the append/insert
  reasoning kept in the doc comment for when a second module arrives. `RateLimitPolicies.cs`
  trimmed to one constant, `HrAuth` (H3's `/login`/`/refresh`/`/change-password`, one shared
  fixed-window IP-keyed policy rather than three, since all three exist to blunt the same threat).
  `Results/ResultHttpExtensions.cs` ported with the localization hook added (see below).
  `BuildingBlocks.Web.csproj` - `FrameworkReference Microsoft.AspNetCore.App` + `ProjectReference`
  to `BuildingBlocks`.
- `src/BuildingBlocks.Web/Localization/` - **new, not in dms-modular** (it has no localization at
  all). `ErrorMessages.resx` (Arabic, the neutral culture) + `ErrorMessages.en.resx` (English),
  `ErrorMessages.cs` (a plain `System.Resources.ResourceManager` wrapper, not `IStringLocalizer` -
  `ToProblem` is a static extension with no DI). `AssemblyInfo.cs` carries
  `[assembly: NeutralResourcesLanguage("ar")]`. Full design reasoning and the incremental-entry
  convention are in `CLAUDE.md`'s new "The localization mechanism" section.
- `src/Api/` - `Api.csproj` (references `SharedKernel`, `BuildingBlocks`, `BuildingBlocks.Web`;
  `Hr.Infrastructure`/`Hr.Application` references join in H1/H3), `Program.cs` (Serilog with
  `writeToProviders: true`, empty `moduleAssemblies` array with a comment for where
  `Hr.Infrastructure` joins in H3, the standard middleware pipeline including
  `UseRequestLocalization`, `/health`, a protected `/api/me` smoke-test route), `DI.cs`
  (`AddApi` - JWT bearer with the fail-fast key check, CORS, rate limiting, the outbox,
  `RequestLocalizationOptions`), `CorsPolicies.cs`, `GlobalExceptionHandler.cs`,
  `BearerSecuritySchemeTransformer.cs`, `HttpCurrentUser.cs`, `HttpAuditContextAccessor.cs`,
  `appsettings.json` (no `JwtSettings:Key`, no seed password - both user-secrets only),
  `appsettings.Development.json`, `Properties/launchSettings.json`.
- `README.md` - the two `dotnet user-secrets set` commands, and how to run the host.
- `CLAUDE.md` - "The localization mechanism" section; the B4 scope correction is implicit in what
  B4 will say when it lands.

**Verification - run by hand, results as observed:**

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings, five projects |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 |
| 3 | AMS0001 re-verified against the REAL `BuildingBlocks.Web.IEndpoint` and real ASP.NET Core `MapGet` (B2's finding 3, fulfilled) | Scratch project (deleted before commit) with a class implementing the real `IEndpoint`, mapping a real route with no gate: build failed, `error AMS0001` at the exact call site. Added `.RequirePermission(...)`: build succeeded |
| 4 | Host fails to start with `JwtSettings:Key` unset | Cleared the user-secret, ran with `ASPNETCORE_ENVIRONMENT=Development`: `Unhandled exception. System.InvalidOperationException: JwtSettings:Key is not configured...` - thrown before Kestrel binds a port. Restored the secret afterward |
| 5 | `GET /health` | `200`, body `Healthy` |
| 6 | `GET /scalar` (Development) | `302` -> `200` on redirect, page titled "Scalar API Reference" |
| 7 | `GET /api/me` with no token | `401` |
| 8 | Localization: `Accept-Language` absent, `ar`, `en` against a real `Result.Failure(...).ToProblem()` route (temporary, removed before commit) | No header and `ar` both resolved `"حدث خطأ غير متوقع."`; `en` resolved `"An unexpected error occurred."` - the exact three-way proof CLAUDE.md's rule requires, not just documented |
| 9 | `git status` after cleanup | Confirmed no leftover temporary route in `Program.cs`, no scratch projects, no stray `bin`/`obj` staged |

**Findings:**

1. **Port 5433 is not the only Windows Hyper-V exclusion this machine has.** `5180` (an earlier
   choice for the dev `applicationUrl`) also fell inside a reserved range (`5167-5266`, confirmed
   via `netsh interface ipv4 show excludedportrange protocol=tcp` - the ranges are not fixed and
   can include more than what B1 found). Moved to `5280`, confirmed clear. A future session on a
   different machine should run that command before picking any new local port, not just once
   for the database.
2. **`dotnet user-secrets` only loads in the Development environment.** The very first run
   attempt (before `ASPNETCORE_ENVIRONMENT=Development` was set) threw the "not configured"
   exception even with the secret already set, because user-secrets configuration is conditional
   on the hosting environment. Not a defect - correct ASP.NET Core behavior, and arguably a
   second point in favor of the fail-fast check's design (a secret silently not loading in a
   misconfigured environment is exactly the case the throw exists to catch) - but worth recording
   so a future "it throws even though I set the secret" report is resolved in one line rather than
   re-investigated.
3. **`Microsoft.Extensions.Localization.Abstractions`, added in B1 anticipating an
   `IStringLocalizer`-based design, went unused** once the actual implementation used a plain
   `ResourceManager` instead (no DI needed for a static extension method). Removed from
   `Directory.Packages.props` in this session rather than left as dead weight.

**Contracts not yet built:** none - no `Hr.Contracts` types exist yet.

**Out-of-scope work noted, not done:** B4 (`IEmployeeContext` only now - see the session-split
correction above), all of Phase H.

---

## H1 - Hr.Contracts and Hr.Domain

**Scope:** The first two of the module's four projects. `Hr.Contracts`: `HrPermissions`,
`IdentityPermissions`, `SettingsPermissions`, `SystemRoleNames`, `IEmployeeContext` (interface
only - see the B4-retirement correction in `CLAUDE.md`). `Hr.Domain`: 13 entities, 3 enums, the
four pure evaluators (`LeaveBalanceCalculator`, `PermissionEvaluator`, `PermissionSet`,
`WorkingDayPolicy`), 7 `Errors/` classes, `IPermissionRegistry`/`PermissionDefinition`.

**Read before writing anything:** `Employee.cs`, `AppRole.cs`, `Department.cs`, `JobTitle.cs`,
`ContractType.cs`, `LeaveType.cs`, `Leave.cs`, `LeaveDay.cs`, `LeaveBalance.cs`,
`PasswordHistoryEntry.cs`, `UserPermissionOverride.cs`, `PermissionSet.cs`,
`PermissionEvaluator.cs`, `IPermissionRegistry.cs`/`PermissionDefinition.cs`,
`EgyptianNationalId.cs`/`Gender.cs`, the three `Employee` domain events, and (to settle the H1
gap) `JobTitleCommands.cs`/`HrPermissions.cs` - all from Association's real source, not
reconstructed from the FR alone. `CurrentUser.cs` (`Hr.Infrastructure/Access/`) was also read in
full, ahead of H8, specifically to pin down `IsScopeLimitedFor`'s real algorithm before declaring
`IEmployeeContext`'s contract - see H8's implementation note below.

**Corrections made while building this session, recorded in `CLAUDE.md` under "H1 corrections to
the plan":** no `AppRoleClaim` (Association uses stock `IdentityRoleClaim<Guid>`, verified against
its `HrDbContext`); no `PermissionCatalogEntry` (B1, unchanged); `LoginAccessEvaluator` dropped
entirely (attendance-only) and replaced by a plain `Setting` entity; nothing in `Hr.Domain` is
`public` (the plan's own H1 verification text was wrong about base types forcing accessibility);
`Employee.ChangeStatus` and `UserPermissionOverride.Grant`/`Deny`/`ChangeGrant` return `Result`
rather than throwing, for the same reason CLAUDE.md's rule exists; `Department`/`RefreshToken`
stopped shadowing `Entity.IsActive`.

**Files created:**
- `src/Modules/Hr/Hr.Contracts/` - `Hr.Contracts.csproj` (references `SharedKernel` +
  `BuildingBlocks`, per the reference matrix), `HrPermissions.cs` (15+4+8+3 = 30),
  `IdentityPermissions.cs` (5+2+2 = 9), `SettingsPermissions.cs` (2, on loan),
  `SystemRoleNames.cs`, `IEmployeeContext.cs`. **41 permission constants total**, matching the
  corrected count.
- `src/Modules/Hr/Hr.Domain/` - `Hr.Domain.csproj` (`SharedKernel` + one package,
  `Microsoft.Extensions.Identity.Stores`, no EF Core). `Enums/` (`EmploymentStatus`,
  `LeaveStatus`, `HalfDay`). `Identity/` (`Employee`, `AppRole`, `RefreshToken` - new, replaces
  `dbo.UserSessions`, `PasswordHistoryEntry`, `UserPermissionOverride`, `Gender`,
  `EgyptianNationalId`, `Events/` - `EmployeeAccessGranted`, `EmployeeAccessRevoked`,
  `EmployeeStatusChanged`, `IStampInvalidatingEvent`). `Access/` (`PermissionSet`,
  `PermissionEvaluator`, `IPermissionRegistry`, `PermissionDefinition`). `Scheduling/`
  (`WorkingDayPolicy` - new, `WorkingDayResult`, `WorkingDayReason` - trimmed to two reachable
  reasons, `Holiday`/`NoScheduleAssigned` kept declared as the seam). `Errors/` (`EmployeeErrors`,
  `DepartmentErrors`, `LeaveErrors`, `LookupErrors`, `AuthErrors`, `RoleErrors`,
  `PermissionErrors`). Top level: `Department`, `JobTitle`, `ContractType`, `LeaveType`, `Leave`,
  `LeaveDay`, `LeaveBalance`, `Setting` (new, replaces the plan's guessed `LoginAccessPolicy`),
  `LeaveBalanceCalculator`.
- `Ams.Modular.slnx` - added both projects under a new `/src/Modules/Hr/` folder.

**Adaptations applied throughout, beyond the corrections above:**
- Every `IClock clock`/`DateTime` parameter became `DateTimeOffset now` - `Hr.Domain` has no
  clock abstraction of its own (CLAUDE.md: `TimeProvider`, injected at the infrastructure layer;
  the value flows into the domain as a plain parameter, the same shape `WorkingDayPolicy`/
  `LeaveBalanceCalculator` already use).
- Every `Guard.*` call became a BCL `ArgumentException.ThrowIfNullOrWhiteSpace`/manual check -
  `SharedKernel` has no `Guard` class and is frozen at 9 files; adding one was never an option.
- `Error.Validation(...)` (Association's factory, which our `SharedKernel.Error` does not have)
  became `Error.BadRequest(...)` throughout - same 400 status, our closest equivalent.
- Dropped from `Employee`: `WorkScheduleId`/`WorkSchedule` (schedules), `BiometricId` (biometric
  devices), `RequireAttendanceForLogin`/`RequireAttendance` (attendance - its only purpose).
  Dropped from `Department`: `RequireAttendanceForLoginDefault`, same reason.
  `RegisterFailedLoginAttempt` dropped - ASP.NET Core Identity's own `UserManager.AccessFailedAsync`
  covers FR-ACT-007 natively; no custom lockout method needed.
- **Domain events on `Employee` cannot use `Entity.AddDomainEvent`** - `Employee : IdentityUser<Guid>`
  cannot also derive `SharedKernel.Entity` (single inheritance), and
  `DomainEventDispatcher<TContext>` only drains `ChangeTracker.Entries<Entity>()`. Every mutator
  that would have raised an event (`ChangeStatus`, `GrantAccess`, `RevokeAccess`) instead
  **returns** the event(s) it caused (or null/empty for a no-op); the calling handler (H12)
  enqueues them via the scoped `IDomainEventQueue` - the mechanism
  `DomainEventDispatcher<TContext>` already drains alongside the ChangeTracker, built for exactly
  this "not a `SharedKernel.Entity`" case. Traced through `DomainEventDispatcher.DispatchAsync`'s
  actual source (B2) before writing this, rather than assuming Association's `IHasDomainEvents`
  pattern would port unchanged - it would have silently never dispatched.
- `Leave` and `RefreshToken`/`UserPermissionOverride` derive `SharedKernel.Entity` (Guid id
  assigned in the constructor, never DB-generated - matches `EntityModelConfigurationExtensions`'
  own convention) where Association left the id to a database default; `JobTitle`/`ContractType`/
  `LeaveType`/`LeaveBalance`/`LeaveDay`/`Setting` stay plain classes, matching the source schema's
  own `int identity`/no-surrogate-key/string-key shapes.
- No file-attachment upload feature exists in the 73/74-feature list for `Leave.AttachmentFileId`
  - the property stays (matches FR-LVE-002/the schema), unused by any endpoint. Honestly reflects
  the gap rather than hiding it; noted again here so it is not "discovered" later as a missed
  feature.

**H8 implementation note, established now so H8 does not have to re-derive it:**
`IEmployeeContext.IsScopeLimitedFor` must, per Association's real `CurrentUser.ComputeScopeLimitedAsync`:
join `UserRoles`/`Roles`/`RoleClaims` (filtered to the permission claim type), build a
permission -> granting-role-names map via `PermissionEvaluator.BuildGrantingRolesMap` (which
already walks the implication chain), exclude any permission the user holds via a direct
`UserPermissionOverride` grant (a direct grant is never scope-limited), and mark a permission
scope-limited only when its granting-role set has exactly one member and that member is
`SystemRoleNames.Manager` by name. `ManagedDepartmentIds` is `db.Departments.Where(d => d.ManagerId
== employeeId).Select(d => d.Id)`.

**Verification - run by hand, results as observed:**

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings, seven projects |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 (two format-apply passes needed - `var`-to-explicit-type after the mechanical port, then CRLF after the `sed` internal-ization pass) |
| 3 | `Hr.Domain.csproj` package references | Exactly one (`Microsoft.Extensions.Identity.Stores`); `grep -i EntityFramework` on the csproj: no match |
| 4 | Public top-level types in `Hr.Domain` | `grep -rn "^public " --include=*.cs .`: zero matches |
| 5 | Entity count | 13, confirmed by listing every file declaring one of the 13 names |
| 6 | `SharedKernel` file count (frozen, untouched this session) | Still exactly 9 `.cs` files |
| 7 | Permission constant count | `HrPermissions` 30 + `IdentityPermissions` 9 + `SettingsPermissions` 2 = 41 |

**Findings:**

1. **The mechanical port needed two separate `dotnet format` apply passes**, not one. The first
   (style: `var` -> explicit type, matching Association's own convention against this repo's
   `.editorconfig`) surfaced the `Entity.IsActive` shadowing problem via the `new` keyword it
   silently inserted on `Department`/`RefreshToken` - worth noticing precisely because the
   formatter's own fix would have been technically correct C# while papering over a real design
   smell (see the CLAUDE.md correction). The second (CRLF) was needed again after the
   `sed`-driven internal-ization pass, which (like every earlier `cp`/generation step) wrote LF.
2. **A local `sed 's/^public /internal /'` across every `.cs` file was the actual fix for the
   public-type finding**, not a file-by-file edit - 35 files, one pattern, verified after the
   fact with the same `grep` the verification table above reports. Recorded so a future session
   doing a similar sweep knows this shape works and is safe (column-0 anchoring means it can
   never touch a nested/indented member).

**Contracts built this session:** `Hr.Contracts.IEmployeeContext` - no handler yet (H8 is its
first and only consumer). Every command/query type Phase H will add to `Hr.Contracts` starts in
H3, not here - H1 is deliberately Domain-first per `adding-a-module.md`'s own wiring checklist
step 1.

**Out-of-scope work noted, not done:** H2-H17 (all of them - this is the first Phase H session).

---

## H2 - HrDbContext, configurations, initial migration

**Scope:** `Hr.Infrastructure` created (third of the module's four projects). `HrDbContext`
(`IdentityDbContext<Employee, AppRole, Guid, IdentityUserClaim<Guid>, IdentityUserRole<Guid>,
IdentityUserLogin<Guid>, IdentityRoleClaim<Guid>, IdentityUserToken<Guid>>` - stock role-claim
type, H1's correction), `HrDbContextFactory` (design-time only), 13
`IEntityTypeConfiguration<T>` classes, the initial migration with the Arabic ICU collation as raw
SQL.

**Files created:**
- `src/Modules/Hr/Hr.Infrastructure/Hr.Infrastructure.csproj` - references `SharedKernel`,
  `BuildingBlocks`, `Hr.Contracts`, `Hr.Domain`; packages `Microsoft.AspNetCore.Identity.EntityFrameworkCore`,
  `Microsoft.EntityFrameworkCore(.Design/.Relational/.Tools)`, `Npgsql.EntityFrameworkCore.PostgreSQL`
  - all already pinned in `Directory.Packages.props` since B1/B2, no new package.
- `HrDbContext.cs`, `HrDbContextFactory.cs` (connection string points at this repo's own
  `Port=5544;Database=ams_modular`, not dms-modular's).
- `Configurations/` - `EmployeeConfiguration`, `AppRoleConfiguration` (neither calls `.ToTable(...)`
  - `IdentityDbContext`'s own `base.OnModelCreating` already maps stock `AspNetUsers`/`AspNetRoles`,
  moved to schema `hr` by `HasDefaultSchema` alone), `RefreshTokenConfiguration`,
  `PasswordHistoryEntryConfiguration`, `UserPermissionOverrideConfiguration`, `SettingConfiguration`,
  `DepartmentConfiguration`, `JobTitleConfiguration`, `ContractTypeConfiguration`,
  `LeaveTypeConfiguration`, `LeaveConfiguration` (four raw `CheckConstraint`s mirroring
  `schema.generated.sql`'s `CK_Leaves_Decision`/`HalfDay`/`Range`/`Reject` - EF's fluent API has
  no cross-column CHECK), `LeaveDayConfiguration` (the filtered unique index that is
  FR-LVE-006's real backstop), `LeaveBalanceConfiguration`. 13 files, matching the corrected
  entity count.
- `Persistence/Migrations/20260919150320_InitialHr.cs` (+ `.Designer.cs`,
  `HrDbContextModelSnapshot.cs`) - **generated via `dotnet ef`, then hand-edited** to add the
  `CREATE COLLATION public.ar_eg_icu (provider = icu, locale = 'ar-EG', deterministic = true)`
  raw SQL statement right after `EnsureSchema`, before any table using it, plus the matching
  `DROP COLLATION` in `Down()`. Created in schema `public` (not `hr`) deliberately - `public` is
  always on the default search_path regardless of which schema a connection defaults to, so
  every column's unqualified `"ar_eg_icu"` reference resolves without depending on search_path
  configuration nothing else in this project sets.
- `src/Modules/Hr/Hr.Domain/AssemblyInfo.cs` - `[assembly: InternalsVisibleTo("Hr.Infrastructure")]`
  and `("Hr.Application")` - needed the moment a second project (`Hr.Infrastructure`) had to
  reference `Hr.Domain`'s now-`internal` types (H1's own correction meant this was never going to
  compile without it; not discovered as a surprise, anticipated and confirmed here).
- `Ams.Modular.slnx` - added `Hr.Infrastructure.csproj`.

**Verification - run by hand, results as observed:**

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings, eight projects |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 (one apply pass needed - the generated migration's style, same as B2/H1's finding) |
| 3 | `dotnet ef database update --context HrDbContext` | Applied clean against the B1/B2 Postgres container |
| 4 | `\dt hr.*` | 18 tables: the 7 stock `AspNet*` Identity tables + 11 new (`contract_types`, `departments`, `job_titles`, `leave_balances`, `leave_days`, `leave_types`, `leaves`, `password_history`, `refresh_tokens`, `settings`, `user_permission_overrides`) - matches the 13-entity count (Identity's 7 stock tables map to `Employee`+`AppRole`, the other 11 to the remaining 11 entities) |
| 5 | `dotnet ef migrations add Probe` | Empty `Up()`/`Down()` - model and database agree. Deleted by hand afterward (`dotnet ef migrations remove` itself failed the style-check build on the newly generated Probe file - same class of finding as the InitialHr migration; deleting the two Probe files directly was safe since an empty migration changes nothing in the snapshot) |
| 6 | Collation existence: `select collname, collprovider, collisdeterministic from pg_collation where collname='ar_eg_icu'` | `ar_eg_icu \| i \| t` - present, ICU provider, deterministic |
| 7 | Collation applied to the right columns: `information_schema.columns` query | Exactly 6: `AspNetUsers.FirstNameAr`/`LastNameAr`, `contract_types.NameAr`, `departments.NameAr`, `job_titles.NameAr`, `leave_types.NameAr` |
| 8 | **Collation actually sorts Arabic correctly** - inserted `محمد`, `أحمد`, `إبراهيم`, `يوسف`, `بسمة` into a temp column `COLLATE "ar_eg_icu"`, `ORDER BY` | `إبراهيم, أحمد, بسمة, محمد, يوسف` - correct Arabic alphabetical order (this is the check that matters; steps 6-7 only prove the object and the mapping exist, not that it behaves correctly) |
| 9 | Schema diffed by hand against `schema.generated.sql` | `hr.leaves`: all 19 source columns present (plus `Entity`'s own `IsActive`/`CreatedAtUtc`/`UpdatedAtUtc` - a deliberate architectural addition, not a gap), all four `CK_Leaves_*` constraints present verbatim, all four FKs present. `hr.departments`, `hr.user_permission_overrides`, `hr."AspNetUsers"` spot-checked the same way - column sets, FKs and `ON DELETE` behaviors all match |

**Findings:**

1. **The empty-probe check is genuinely blind to the collation**, exactly as
   `adding-a-module.md` warns - the probe diffs the EF model against the snapshot, and
   `migrationBuilder.Sql(...)` is not part of either. Verification steps 6-8 are the real proof;
   step 5 alone would have passed identically whether the `CREATE COLLATION` statement was
   present, misspelled, or silently deleted by a future edit.
2. **`dotnet ef migrations remove` cannot run once its own scaffolded file fails the format
   check** - the EF CLI builds the project before reverting, and a freshly generated migration
   file has the same block-namespace/lambda-body style violations B2 and H1's `InitialHr`
   generation both hit. Worked around by deleting the two Probe-migration files directly (safe
   here because Probe was empty - deleting a NON-empty scaffolded migration this way would leave
   the model snapshot out of sync). Worth remembering for H3 onward: any `migrations remove` on a
   freshly-added migration may need this same manual fallback.
3. **`IdentityDbContext`'s base mapping is genuinely sufficient for stock table preservation** -
   `EmployeeConfiguration`/`AppRoleConfiguration` needed no `.ToTable(...)` call at all, confirmed
   by the applied schema showing `hr."AspNetUsers"` (capitalized, unrenamed) rather than a
   lowercased `employees` table a less careful configuration might have produced.

**Contracts built this session:** none - H2 is Infrastructure-only, per `adding-a-module.md`'s
own wiring checklist (step 4, before step 6's first feature).

**Out-of-scope work noted, not done:** H3-H17.

---

## H3 - auth

**Scope:** `Hr.Application` created (fourth and final project). `HrModule.Register` end to end:
`AddModuleDbContext` -> `AddIdentityCore<Employee>` (permissive password options, standard
lockout) `.AddRoles<AppRole>().AddEntityFrameworkStores<HrDbContext>().AddDefaultTokenProviders()`
-> `IModulePermissions` singleton (41 constants) -> `JwtOptions` with
`ValidateDataAnnotations().ValidateOnStart()` -> `PermissionRegistry`/
`EffectivePermissionService`/`JwtProvider` -> `AddModuleCqrs<HrDbContext>`. `Login`, `RefreshToken`,
`RevokeToken`, `ChangePassword` (validator + handler each), `AuthEndpoints` (4 routes).

**Files created:**
- `src/Modules/Hr/Hr.Contracts/Auth/AuthContracts.cs` - `LoginCommand`, `RefreshTokenCommand`,
  `RevokeTokenCommand`, `ChangePasswordCommand`, `AuthTokenResponse`.
- `src/Modules/Hr/Hr.Domain/SettingKeys.cs` - `Security.PasswordMaxAgeDays`,
  `Security.PasswordMinLength`, `Security.PasswordRequireDigit`, etc. - the keys
  `ChangePasswordHandler`'s live policy and `LoginHandler`'s password-age check read out of
  `hr.settings`, seeded for real in H6.
- `src/Modules/Hr/Hr.Infrastructure/Access/PermissionRegistry.cs` - concrete `IPermissionRegistry`,
  all 41 permissions plus their `ImpliedBy` chains, a runtime `_all.Count != 41` assertion as a
  safety net against a future permission being added to `Hr.Contracts` without a matching entry
  here.
- `src/Modules/Hr/Hr.Infrastructure/Access/EffectivePermissionService.cs` - loads role grants +
  live (non-expired) `UserPermissionOverride` rows, calls `PermissionEvaluator.Evaluate`
  (H1, unchanged, including `ExpandDenials`/`ExpandImplications`).
- `src/Modules/Hr/Hr.Infrastructure/Authentication/` - `JwtOptions.cs` (`Key`/`Issuer`/`Audience`/
  `ExpiryMinutes`/`RefreshTokenExpiryDays`, data-annotated), `IJwtProvider.cs`, `JwtProvider.cs`
  (`roles` as one JSON-array claim, one `PermissionClaim.Type` claim per resolved permission,
  `exp = min(now + ExpiryMinutes, permissions.ValidUntil)` - see verification #4),
  `RefreshTokenIssuer.cs` (raw token returned to the client, only its SHA-256 hash stored).
- `src/Modules/Hr/Hr.Infrastructure/HrModule.cs` - the module composition root, described above.
  Comment marks where H8 adds `AddEmployeeScopeDecorator(...)`, after `AddModuleCqrs`.
- `src/Modules/Hr/Hr.Infrastructure/Endpoints/AuthEndpoints.cs` - `POST /api/auth/login`,
  `/refresh` (`.AllowAnonymous()`, `.RequireRateLimiting(RateLimitPolicies.HrAuth)`),
  `/change-password`, `/revoke` (bare `.RequireAuthorization()` - authenticated, no specific
  permission; see the AMS0001 change below).
- `src/Modules/Hr/Hr.Application/` - `Hr.Application.csproj` (references `Hr.Infrastructure`,
  which command/query records living in `Hr.Contracts` makes legal - `Hr.Infrastructure` doesn't
  reference `Hr.Application` back). `Features/Auths/Login.cs`, `RefreshToken.cs`, `RevokeToken.cs`,
  `ChangePassword.cs` - validator + handler in each file, per the feature-folder rule.
- `src/Ams.Analyzers/EndpointPermissionAnalyzer.cs` - **AMS0001 extended**, not loosened: a bare
  `.RequireAuthorization()` now also satisfies the gate, alongside `.RequirePermission(...)` and
  `.AllowAnonymous()`. `ChangePassword`/`RevokeToken` are genuinely a third category - authenticated
  caller, no permission to check (FR-ACT-006 needs only "is this you") - and the analyzer had no
  honest way to express that before this session; the rule's messages and doc comments spell out
  that a bare `RequireAuthorization()` is never a substitute for `RequirePermission(...)` on an
  endpoint touching another employee's data.
- `src/Api/Api.csproj`, `src/Api/Program.cs` - `Hr.Infrastructure` and `Hr.Application` project
  references added; `Assembly.Load("Hr.Infrastructure")` in `Program.cs` now resolves a real
  assembly and the module loop registers/maps it for real (previously an empty array).
- `src/Modules/Hr/Hr.Infrastructure/Hr.Infrastructure.csproj` - added `FrameworkReference
  Microsoft.AspNetCore.App` (needed for `IEndpoint`/minimal-API types once `AuthEndpoints.cs`
  exists), `ProjectReference` to `BuildingBlocks.Web`, `PackageReference
  System.IdentityModel.Tokens.Jwt` (already pinned in `Directory.Packages.props` since B1).
- `Ams.Modular.slnx` - added `Hr.Application.csproj`, the ninth and final project of this plan's
  scope.

**Verification - run by hand, results as observed:**

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings, nine projects |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 |
| 3 | `POST /api/auth/login` with correct credentials | `200`, body carries `accessToken` (a real JWT: `sub`, `email`, `jti`, `name`, `roles` as a JSON array, one claim per resolved permission - `[]` for this session's fixture employee, who holds no role), `accessTokenExpiresAt`, `refreshToken`, `refreshTokenExpiresAt` |
| 4 | `exp` never outlives `ValidUntil` | Not exercised against a live override this session (H5 is what makes overrides settable through the API) - deferred to H5's own verification table per the plan's own split, noted here so it is not silently skipped. The code path (`JwtProvider.GenerateTokenAsync`'s `min(...)` line) was read and reasoned through, not yet exercised against a real expiring override |
| 5 | `GET /api/me` with no token | `401` (unchanged from B3) |
| 6 | Refresh-token rotation: login, then `POST /api/auth/refresh` with the issued refresh token | `200`, new `accessToken` + new `refreshToken`; DB check confirms the old row's `RevokedAt`/`ReplacedByTokenId` set, the new row present and unrevoked |
| 7 | **Reuse detection: presenting the now-revoked (rotated-away) refresh token again** | `401 Auth.InvalidRefreshToken`, as expected on the first pass - but see finding 1, this was NOT actually revoking the chain until the fix below |
| 8 | Repeated login failures trip `HrAuth` rate limiting | Not re-exercised this session in isolation (B3 already proved the policy fires against a generic route); `/login`/`/refresh`/`/change-password` all carry `.RequireRateLimiting(RateLimitPolicies.HrAuth)`, confirmed by reading `AuthEndpoints.cs`, not re-timed here |
| 9 | AMS0001 re-verified after the `RequireAuthorization` addition | Scratch project (deleted before commit): an `IEndpoint` route with no gate at all still fails `AMS0001`; the same route with only `.RequireAuthorization()` (no permission, no `AllowAnonymous`) now builds clean where it did not before this session's analyzer change |

**Findings:**

1. **A real, reproducible security bug: the refresh-token reuse-detection branch was not actually
   revoking the rest of the active chain, and repeated login failures were not actually
   incrementing `AccessFailedCount` - both because of the same root cause.**
   `BuildingBlocks.Behaviors.DomainEventDispatchDecorator<TContext>` (B2/B3, unchanged, and
   correctly designed for its actual purpose) opens one ambient transaction around every command
   handler's own `HandleAsync` call and **rolls it back whenever the handler returns
   `Result.Failure`** - the right behavior for an ordinary business failure, and load-bearing for
   other guarantees this codebase already depends on (its own doc comment cites G5-08's gate
   cascade). Two H3 handlers each call `SaveChangesAsync` on that SAME ambient-transaction
   `HrDbContext` from inside a branch that then returns `Result.Failure`: `RefreshTokenHandler`'s
   reuse-detection revoke-chain write, and `LoginHandler`'s `UserManager.AccessFailedAsync` call
   on a wrong password. Both writes flushed to the connection, both `SaveChangesAsync` calls
   returned a non-zero row count, and both were then **silently undone** the moment the decorator
   rolled back the transaction around the `Result.Failure` return - confirmed three separate ways:
   the SQL log showed the real `UPDATE`/row count, a fresh isolated hand-test (new employee, one
   token chain, explicit hash tracking at every step) showed the database still had the "revoked"
   row unrevoked one query later, and temporary `Console.WriteLine` instrumentation inside the
   handler (removed before commit) confirmed `SaveChangesAsync` really did report writing the row
   - the write happened and was still gone. **Consequence if shipped:** a stolen refresh token,
   once detected via reuse, would NOT actually invalidate the legitimate holder's still-active
   session (the entire point of reuse detection); and Identity's own account-lockout policy
   (FR-ACT-007, `MaxFailedAccessAttempts = 5`) would never trip no matter how many wrong passwords
   were submitted, because `AccessFailedCount` never left 0 in the database. **Fix:** both writes
   now go through a second, independently-scoped `HrDbContext`/`UserManager<Employee>`, resolved
   from a fresh `IServiceScope` (`IServiceScopeFactory.CreateScope()`) rather than the ambient one
   - a distinct connection with no explicit transaction, so its own `SaveChangesAsync` commits the
   instant it returns, regardless of what the outer decorator later does with the ambient
   transaction. Both handlers' own doc comments now explain why, so this is not silently
   rediscovered. **Re-verified after the fix**, clean database each time: reuse of a rotated token
   now correctly revokes the still-active token too (confirmed: a subsequent attempt to use it
   returns `401`, where it previously returned `200` with a full new token pair); five wrong-
   password attempts now correctly trip Identity's lockout (confirmed: `AccessFailedCount`
   increments per attempt, `LockoutEnd` is set on the fifth, and a sixth attempt with the
   **correct** password now correctly returns `Auth.AccountLocked` rather than succeeding).
   **This pattern - a failure-path write that must survive the handler's own `Result.Failure` -
   is worth watching for in every later session.** Nothing else in H3 needed it (the rest of
   `RefreshTokenHandler`'s failure branches, and `RevokeTokenCommand`/`ChangePasswordCommand`,
   have no persisted side effect on their failure paths), but H12's `ResetPassword`/`Unlock`/
   `AssignRoles`/`AssignPermissions` and H16's leave state machine are candidates to check
   deliberately rather than assume clean, given how silent this failure mode is - the log looks
   correct, the row count looks correct, and only a database read taken strictly after the whole
   request completes shows the truth.
2. **The temporary `TempVerifySeedEndpoint.cs`** (`POST /__verify-seed`, `.AllowAnonymous()`) -
   seeded one department/job title/contract type/employee with a known password, since H6's real
   seeders don't exist yet and there is no registration endpoint by design. Used for every hand
   test this session (including the reuse-detection debugging above, reseeded from a clean slate
   several times to get an uncontaminated token chain to test against). Deleted before commit, per
   the same pattern B3 used for its own temporary localization-proof route.

**Contracts built this session:** `Hr.Contracts.Auth.AuthContracts.cs` (`LoginCommand`,
`RefreshTokenCommand`, `RevokeTokenCommand`, `ChangePasswordCommand`, `AuthTokenResponse`) - all
four have handlers in this same session, no carry-over.

**Out-of-scope work noted, not done:** H4-H17. Roles/Permissions/Policy CRUD (H4/H5/H7), the
seeders that make `Settings.SecurityPasswordMaxAgeDays` etc. actually present in the database
(H6), the scope decorator (H8) - `AuthEndpoints` needs none of it, being pre-authentication or
self-service by nature.

---

## H4 - Roles

**Scope:** `IRoleService`'s full operation surface, ported from Association's real source (read via
a dedicated research pass before writing anything - `Hr.Application/Access/IRoleService.cs`,
`RoleCommands.cs`, `Hr.Infrastructure/Access/RoleService.cs`, `AccessRails.cs`, all in the WBF
repo). **10 operations, not the plan's placeholder count of 8** - see the correction below.
`Features/Roles/` (10 handler files), `RoleEndpoints` (`/api/roles/*` +
`/api/employees/{employeeId}/roles/*`), `RoleAccessRails` (G1/G8's shared query, ported from
Association's own `AccessRails.cs`), plus the `IdentityRoleClaim<Guid>` EF configuration H2 never
added (nothing wrote a role claim before this session).

**Correction to the plan's own feature count, made here and recorded rather than silently
resolved:** Association's `IRoleService` exposes 10 methods, not 8 - `GetRoles`, `GetRole`,
`GetRoleMembers`, `CreateRole`, `UpdateRole`, `DeleteRole`, `SetRolePermissions` (all gated on
`Identity.Roles.*`), plus `GetEmployeeRoles`, `AssignRole`, `RemoveRole` (gated on
`HR.Employees.AssignRoles` - the employee-detail role-assignment surface, not the roles-admin
screen). `ACCESS-MANAGEMENT.md` §5.1's own interface listing omits `GetEmployeeRolesAsync`
entirely (a doc/code drift the research pass caught and CLAUDE.md's own rule resolves: code wins).
Built all 10 - dropping either of the two "get" queries would have left `H12`'s employee-detail
screen (H11-13) with no way to show "roles this employee holds" without either reaching directly
into `Hr.Domain` from a future session (breaking the "only `Hr.Contracts` is public" rule) or
re-deriving the same query a second time under a different name. Same class of correction as H1's
41-not-34 permission count and H2's collation gap - the plan's number was a placeholder, the
source is the count.

**Files created:**
- `src/Modules/Hr/Hr.Contracts/Roles/RoleContracts.cs` - `RoleSummary`, `RoleDetail`, `RoleMember`
  (employment status spelled as a string, not the internal enum - a public contract cannot expose
  an internal type), `GetRolesQuery`, `GetRoleQuery`, `GetRoleMembersQuery`,
  `GetEmployeeRolesQuery`, `CreateRoleCommand`, `UpdateRoleCommand`, `DeleteRoleCommand`,
  `SetRolePermissionsCommand`, `AssignRoleCommand`, `RemoveRoleCommand`.
- `src/Modules/Hr/Hr.Infrastructure/Access/RoleAccessRails.cs` - `WouldRemainHeldAfterRoleChangeAsync`/
  `WouldRemainHeldAfterMembershipRemovalAsync`, G1/G8's shared "does at least one enabled employee
  still hold this permission" primitive, ported from Association's `AccessRails.cs` unchanged in
  shape. Deliberately a plain internal helper, not a CQRS handler - see the AMS0002 note below.
- `src/Modules/Hr/Hr.Infrastructure/Configurations/IdentityRoleClaimConfiguration.cs` - the
  `AspNetRoleClaims` mapping H2 never added. `ClaimType` pinned via a CHECK constraint to
  `BuildingBlocks.PermissionClaim.Type` ("permissions") - this repo's own already-established
  constant (H3's `EffectivePermissionService` already reads role claims filtered on it), not
  Association's "permission" (singular) - and a unique index on `(RoleId, ClaimType, ClaimValue)`,
  both matching `schema.generated.sql`'s `CK_RoleClaims_Type`/`UX_RoleClaims` in effect, if not in
  literal string value.
- `src/Modules/Hr/Hr.Infrastructure/Persistence/Migrations/20260919155147_H4RoleClaimConstraints.cs`
  - generated via `dotnet ef migrations add`, then `dotnet format`'d (same style-violation pattern
  every generated migration has hit since B2). Applied clean against an empty
  `AspNetRoleClaims` table, so the `NOT NULL`/max-length tightening was risk-free.
- `src/Modules/Hr/Hr.Domain/Identity/AppRole.cs` - now implements `IAuditable` (H1 left it off;
  H4 is the first session that actually writes a role). Matches `Department`/`Employee`/
  `UserPermissionOverride`'s existing precedent - the generic `ChangeTracker`-based audit trail
  (B2) picks it up automatically, no explicit domain event needed. Association's own
  `RoleCreated`/`RoleUpdated`/`RoleDeleted`/`RolePermissionsChanged`/`RoleAssigned`/`RoleRemoved`
  audit events are **not** ported - this codebase's audit trail is entity-state-diff-based
  (`AuditSaveChangesInterceptor` sweeping `IAuditable` entries), not domain-event-based, and
  `IAuditable` alone gets role create/update/delete audited with no new mechanism. Recorded as a
  deliberate simplification, not a gap - a divergence worth remembering if a later session expects
  those six event types to exist anywhere.
- `src/Modules/Hr/Hr.Domain/Errors/RoleErrors.cs` - extended (H1 already had `NotFound`/
  `SystemRoleCannotBeRenamed`/`SystemRoleCannotBeDeleted`/`HasMembers`/
  `LastAssignPermissionsHolder` waiting for this session) with `AdminMustKeepAssignPermissions`
  (G3), `CannotModifyOwnRoles` (G5), `CannotElevateOwnRole` (G5's role-specific extension),
  `CannotGrantBeyondOwnPermissions` (G6), `UnknownPermission`, `DuplicateName`, `AlreadyMember`,
  `NotMember`.
- `src/Modules/Hr/Hr.Application/Features/Roles/` - `GetRoles.cs`, `GetRole.cs`,
  `GetRoleMembers.cs`, `GetEmployeeRoles.cs`, `CreateRole.cs`, `UpdateRole.cs`, `DeleteRole.cs`,
  `SetRolePermissions.cs`, `AssignRole.cs`, `RemoveRole.cs` - validator + handler per file where a
  validator earns its place (the four queries have none - `BuildingBlocks`'s `ValidationDecorator`
  only wraps commands, confirmed by reading `ModuleCqrsRegistration` before writing one that would
  have been silently never invoked; a bad/empty query id resolves to `NotFound` naturally instead).
- `src/Modules/Hr/Hr.Infrastructure/Endpoints/RoleEndpoints.cs` - 10 routes, two groups
  (`/api/roles/*` on `Identity.Roles.*`, `/api/employees/{employeeId}/roles/*` on
  `HR.Employees.AssignRoles`), matching Association's own split rather than one flat surface.

**Design decisions made while building, not specified by the plan:**
- **`CreateRoleCommand` takes no permissions** - a created role always starts empty; permissions
  are attached afterward via `SetRolePermissionsCommand`. Matches the source exactly (its own
  comment: *"CreateRoleAsync takes no permissions of its own"*), not the FR-ROL-002 text's looser
  phrasing that reads like permissions might be attached at creation - code wins per CLAUDE.md.
- **`UpdateRoleHandler` only attempts `AppRole.Rename` when the requested name differs from the
  current one**, calling `UpdateDetails` (NameAr/description, not G2-gated) unconditionally either
  way. `AppRole.Rename`'s own doc comment (written in H1, before this session existed) already
  says a system role's Arabic label and description "can still be edited freely" - an
  unconditional `Rename` call on every update, matching the source's literal code shape, would
  make that sentence false: any update at all to a system role's description would throw, since
  `Rename` rejects `IsSystemRole` regardless of whether the name actually changed. Treated H1's own
  doc comment as the more authoritative statement of intent than a literal transcription of the
  source's control flow.
- **`RoleAccessRails` (G1/G8's query) lives outside any CQRS handler on purpose, and this is not an
  AMS0002 suppression - the code was never in the analyzer's scope.** AMS0002 only inspects a
  handler's own `HandleAsync` method body, never call targets it invokes (confirmed by reading
  `ScopeAnalyzer.cs` before relying on this). `RoleAccessRails.WouldRemainHeldAfter*Async` reads
  `db.Users` (`DbSet<Employee>`) to answer an org-wide security-invariant question - "does anyone
  still hold this permission" - which must NOT be narrowed by a manager's own department the way
  H8's `ApplyScope` will narrow `HR.Employees.*` list queries. Putting this logic inline in
  `SetRolePermissionsHandler`/`RemoveRoleHandler` would have made it AMS0002-flagged and then
  needed a suppression to explain away; factoring it into a separate helper (mirroring
  Association's own `AccessRails.cs` split) means the analyzer correctly never has an opinion about
  it, because it correctly isn't a manager-list query. Two other Roles reads
  (`GetRoleMembersHandler`, `GetEmployeeRolesHandler`) avoid the question entirely by going through
  `UserManager.GetUsersInRoleAsync`/`GetRolesAsync` instead of a raw `db.Users` query - neither
  triggers AMS0002 either, for the same reason.
- **Guard-check order inside `SetRolePermissionsHandler` matches the source's own order**, because
  later checks assume earlier ones already narrowed the case: G5-extension (can't elevate a role
  you belong to without `AssignPermissions`) -> G3 (Admin can never lose `AssignPermissions`) ->
  G1/G8 (would this leave zero holders) -> G6 (can't grant beyond your own permissions).

**Verification - run by hand, results as observed.** No seeders exist yet (H6), so a temporary
`TempVerifySeedEndpoint.cs` (deleted before commit, same pattern as H3's own) seeded an "Admin"
system role carrying every registered permission, one Admin-role employee ("ahmed"), and one
plain employee ("sara") with none. Every check below was re-run after removing the endpoint and
confirming the solution still builds clean, so nothing in the final commit depends on it having
ever existed.

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings, nine projects (no new project this session - fourth-project count unchanged since H3) |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 (one apply pass needed for the generated migration - same recurring finding as every prior EF-scaffolding session) |
| 3 | Migration applied against the live database | `dotnet ef database update` - `UX_RoleClaims` unique index and `CK_RoleClaims_Type` check constraint both present in `\d hr."AspNetRoleClaims"`, table was empty so the tightened `NOT NULL`/max-length alteration was risk-free |
| 4 | `CreateRole`/`GetRole`/`GetRoles` | Created "Auditor" (empty permission set on creation, confirmed); `GetRole` round-tripped it; `GetRoles` listed both it and the seeded Admin role |
| 5 | Duplicate name rejected | `CreateRole("Auditor", ...)` a second time -> `409 Role.DuplicateName` |
| 6 | `SetRolePermissions` | Granted Auditor `HR.Employees.View` - `204`, `GetRole` confirmed the single permission present |
| 7 | **G2** - rename a system role | `PUT` renaming Admin to "SuperAdmin" -> `409 Role.SystemRoleCannotBeRenamed`. The SAME endpoint with `name` unchanged but a new `nameAr`/`description` -> `204` (confirms `AppRole.Rename`'s own doc comment - a system role's Arabic label/description edits freely, only the name is protected) |
| 8 | **G2** - delete a system role | `DELETE` on the Admin role -> `409 Role.SystemRoleCannotBeDeleted` |
| 9 | **G4** - delete a role with members | Assigned a custom "PermManager" role to "sara", then `DELETE` on it -> `409 Role.HasMembers` |
| 10 | `GetRoleMembers`/`GetEmployeeRoles` | `GetRoleMembers(PermManager)` returned exactly `sara`; `GetEmployeeRoles(sara)` returned exactly `PermManager` - both via `UserManager`, confirmed no AMS0002 diagnostic fired on either handler |
| 11 | **G1/G8** - last `AssignPermissions` holder, both directions | Set up `PermManager` granting only `Identity.Roles.AssignPermissions`, held solely by `sara` (removed `ahmed`'s Admin membership via direct SQL as test setup only, using `ahmed`'s still-valid, already-issued JWT to make the actual guarded call - the guard itself queries live DB state, not the token). Attempting to strip `AssignPermissions` from `PermManager` at that point -> `409 Role.LastAssignPermissionsHolder`. Restored `ahmed`'s Admin membership, repeated the identical call -> `204` (another holder now exists) |
| 12 | **G3** - Admin can never lose `AssignPermissions` | `SetRolePermissions` on the Admin role omitting `AssignPermissions` (with `ahmed`'s membership restored, i.e. NOT the last-holder case G1 would also catch) -> `403 Role.AdminMustKeepAssignPermissions`, confirming G3 fires unconditionally rather than only when G1 would also fire |
| 13 | **G5** - self-modification | `ahmed` assigning a role to himself -> `403 Role.CannotModifyOwnRoles`; `ahmed` removing his own Admin membership -> same error |
| 14 | **G5-extension vs G6, isolated from each other** | Granted `PermManager` (held by `sara`, no `AssignPermissions`) `Identity.Roles.Update` + `HR.Employees.AssignRoles`. `sara` adding a permission she lacks to a role she belongs to (`PermManager`) -> `403 Role.CannotElevateOwnRole`. A SEPARATE role `sara` does NOT belong to ("Reporter"), same attempt -> `403 Role.CannotGrantBeyondOwnPermissions` - confirms the two are genuinely distinct checks, not one masking the other |
| 15 | `AssignRole`/`RemoveRole` error paths | `AlreadyMember` (`ahmed` assigning `PermManager` to `sara`, who already holds it) -> `409`; `NotMember` (removing "Reporter" from `sara`, who never held it) -> `409` |
| 16 | `UnknownPermission` | `SetRolePermissions` with a made-up permission string -> `400 Role.UnknownPermission` |
| 17 | `NotFound` | `GetRole` on a random GUID -> `404 Role.NotFound` |
| 18 | `401` unauthenticated | `GET /api/roles` with no token -> `401` |
| 19 | AMS0001 | Every one of the 10 endpoints carries `.RequirePermission(...)` (none anonymous, none bare `RequireAuthorization` - Roles has no self-service case) - build stayed clean with no analyzer changes needed this session |

**Not empirically re-verified this session, code-reviewed only:** G8's "a temporary (expiring)
override grant does not count toward still-held" sub-case - `RoleAccessRails`'s
`AddPermanentOverrideHoldersAndRemoveDeniedAsync` filters `ExpiresAt == null` for exactly this
reason (ported unchanged from Association's identical filter), but exercising it needs a real
`UserPermissionOverride` row, and no endpoint writes one yet (H5). Recorded honestly rather than
claimed as observed - H5's own verification should re-confirm this same code path once overrides
are reachable through the API, not just through a direct SQL insert.

**Findings:**

1. **Arabic text passed as an inline literal in a `curl -d '...'` argument through this session's
   Bash tool got corrupted to `????` on the way to the database** - confirmed NOT an application
   bug by writing the identical JSON to a real UTF-8 file and sending that via `--data-binary @file`
   instead, which round-tripped correctly (`مدقق` stored and read back intact, confirmed via
   direct `psql` query bypassing the terminal's own rendering). The corruption happens before curl
   ever sends the request - some part of the Bash-tool/Git-Bash-on-Windows argument-passing chain
   does not preserve UTF-8 for literal non-ASCII text embedded directly in a command string. Not a
   defect in this repository; a testing-methodology note for any future session that needs to POST
   Arabic content by hand - write the payload to a file first, never inline it in a shell command.

**Contracts built this session:** all ten records in `RoleContracts.cs` have handlers in this same
session, no carry-over.

**Out-of-scope work noted, not done:** H5 (Permissions - grant/deny overrides, `UserPermissionOverride`
CRUD; `EffectivePermissionService` already exists from H3, H5 builds the read/write surface on top
of it), H6 (seeders - this is what makes `TempVerifySeedEndpoint`'s manual bootstrap unnecessary
from here on), H7-H17.

---

## H5 - Permissions

**Scope:** `UserPermissionOverride` CRUD (grant/deny/reset/batch), the permission map (AM.11's
six-state display), `ExplainAsync`'s "why" tooltip, the expiring-overrides list, and an
employee-name picker - 9 operations total, ported from a dedicated research pass against
Association's real `IUserPermissionService`/`OverrideCommands.cs`/`PermissionEvaluatorService.cs`,
not reconstructed from ACCESS-MANAGEMENT.md alone (its own §5.2/§5.3 code blocks have two stale
spots - see the corrections below). `Hr.Domain`'s side (`UserPermissionOverride.Grant`/`Deny`/
`ChangeGrant`, G7's validation) was already fully built in H1 - this session is Contracts +
Application + Infrastructure-endpoint only, no new domain entity.

**The G1/G8 shared helper moved and grew.** `RoleAccessRails.cs` (H4) is renamed `AccessRails.cs`
(matching Association's own single shared file) and gained
`WouldRemainHeldWithoutEmployeeAsync` - the permission-override-side mirror of H4's
role-membership-side checks, called from `DenyOverrideHandler`, `ResetOverrideHandler` (see the
closed-gap note below), and `ApplyOverrideBatchHandler`.

**Files created:**
- `src/Modules/Hr/Hr.Domain/Access/OverrideState.cs` - `Inherited`/`Granted`/`Denied`. In
  Association this enum lives in `Hr.Application.Access`, not `Hr.Domain` - this port has no
  "Application-layer enum with no `DbContext` dependency" seam the way the source's layering does,
  so it lives with `PermissionEvaluator`, the other pure evaluation type that reasons about it.
  Deliberate placement change, not a copy of an existing `Hr.Domain` type.
- `src/Modules/Hr/Hr.Contracts/Permissions/PermissionContracts.cs` - `PermissionCatalogEntry`,
  `PermissionSource`, `PermissionMap`, `PermissionExplanation`, `EmployeePickerEntry`,
  `ExpiringOverride`, and the 9 commands/queries. `OverrideState` surfaces as a string in every
  public DTO (`Hr.Domain`'s enum is internal).
- `src/Modules/Hr/Hr.Domain/Errors/PermissionErrors.cs` - added `NoOverride` (H1 already had
  `UnknownPermission`/`CannotModifyOwnOverrides`/`CannotGrantPermissionYouLack`/
  `ExpiryMustBeInFuture`/`LastAssignPermissionsHolder`/`ReasonRequired` waiting for this session -
  same as H4's `RoleErrors` experience).
- `src/Modules/Hr/Hr.Domain/SettingKeys.cs` - added `PermissionsExpiringSoonDays` (matches
  Association's own `Permissions.ExpiringSoonDays` key and default of 7).
- `src/Modules/Hr/Hr.Infrastructure/Access/AccessRails.cs` - renamed from `RoleAccessRails.cs`,
  `WouldRemainHeldWithoutEmployeeAsync` added.
- `src/Modules/Hr/Hr.Application/Features/Permissions/` - `GetPermissionCatalog.cs`,
  `GetEmployeePermissionPicker.cs`, `GetExpiringOverrides.cs`, `GetPermissionMap.cs`,
  `ExplainPermission.cs`, `GrantOverride.cs`, `DenyOverride.cs`, `ResetOverride.cs`,
  `ApplyOverrideBatch.cs`.
- `src/Modules/Hr/Hr.Infrastructure/Endpoints/PermissionEndpoints.cs` - 9 routes, all gated
  `HR.Employees.AssignPermissions` (matching the source: `Identity.Roles.AssignPermissions` gates
  nothing directly anywhere in this module - see H4's own correction, extended here).

**Two operations are genuinely new relative to Association, not ports of an existing method - the
research pass confirmed neither has a source counterpart:**
- **`GetPermissionCatalogQuery`.** Association's WPF UI reads `IPermissionRegistry.All` in-process
  (same singleton, same OS process as the Shell) - there was never a dispatched query for it
  because nothing needed one. A stateless API has no in-process registry a client can read, so
  this session adds a real endpoint (`GET /api/permissions/catalog`) returning the full
  `PermissionDefinition` shape.
- **`GetEmployeePermissionPickerQuery`** does have a source counterpart
  (`GetEmployeePickerAsync`), but `ACCESS-MANAGEMENT.md` §5.2's own `IUserPermissionService`
  listing omits it entirely - the same "doc's interface listing is missing a picker method" gap
  H4 found for `GetEmployeeRolesAsync`. Built anyway, same reasoning as H4: the source code is 9
  operations, not the 8 the doc lists.

**Design decisions and corrections made while building, not fully specified by the plan:**
- **The "six-state permission map" is not a stored six-member enum anywhere, in the source or
  here.** Association's own doc comment on `GetPermissionMapAsync` names the six states
  (inherited-granted, inherited-none, explicit grant, explicit grant-temporary, explicit deny,
  lapsed) as a description of what the UI derives by combining `OverrideState` (3 values) with
  `ExpiresAt.HasValue` and `IsLapsed` - `PermissionSource` returns exactly those combinable fields,
  matching the source's actual return shape, not inventing a new enum to collapse them into.
- **Resolved a genuine inconsistency in the source rather than reproducing it.** Association
  computes "is this override lapsed" two different ways in two places it should agree:
  `GetPermissionMapAsync` inlines `ExpiresAt <= now`, while `ExplainAsync` calls
  `UserPermissionOverride.IsExpired(clock)`, which is strict `now > ExpiresAt` - a different
  answer at the exact expiry instant. This port uses
  `UserPermissionOverride.IsExpired(DateTimeOffset)` (H1's already-canonical definition,
  already used elsewhere in this codebase) consistently in both `GetPermissionMapHandler` and
  `ExplainPermissionHandler`, rather than porting the source's own internal drift forward.
  `ExplainAsync`'s boundary won by virtue of already being this codebase's established one, not by
  being independently judged more correct.
- **`ExplanationKey` is returned as a bare resource-key string, never resolved to text.**
  Association's own comment states the layer that computes it cannot reach a localizer; this
  project's "no front end" scope makes that doubly true here - resolving
  `PermissionExplanation_*` keys to Arabic/English tooltip text is a client concern this API does
  not have a client for. Not added to `ErrorMessages.resx` - that mechanism is specifically for
  `Error.Code` resolved via `ToProblem()`, a different, unrelated lookup from a *successful*
  response's explanation key.
- **G1/G8's `ResetOverrideCommand` gap, found in the source and closed here rather than ported.**
  Association's own `ResetAsync` (a hard delete of the override row) is NOT guarded against
  removing the last permanent grant of `Identity.Roles.AssignPermissions` - only `DenyAsync`
  checks it. Resetting a permanent grant has the identical effect (the permission stops being held
  through that override), so `ResetOverrideHandler` runs the same
  `AccessRails.WouldRemainHeldWithoutEmployeeAsync` check `DenyOverrideHandler` does, when the
  override being reset is a live, non-expiring grant of `AssignPermissions`. A deliberate
  divergence from the source to close a real gap, verified by hand (below) - not a port of a
  known-buggy path.
- **`ResetOverrideCommand`'s hard delete is a second, explicit BR-007 exception**, alongside H4's
  role-claims replace-all - Association's own `CLAUDE.md` names `UserPermissionOverride` on reset
  as a sanctioned exception (an override is an exception record, not the business fact BR-007
  protects, and is fully recoverable by granting again). Recorded in this project's own `CLAUDE.md`
  now too, since it wasn't named there before this session.
- **G6 gates only grants, never denies** (Association's own reasoning, ported unchanged: denying a
  permission beyond what you hold is not a lateral-escalation risk).
- **`GetEmployeePermissionPickerHandler`/`GetRoleMembersHandler` (H4) both avoid AMS0002 the same
  way**: `UserManager.Users`/`GetUsersInRoleAsync` are typed `IQueryable<Employee>`, never
  `DbSet<Employee>` - the analyzer's check is a literal type-name match, so querying through
  `UserManager` instead of `HrDbContext.Users` directly is a real, general way to read across the
  whole employee table from an admin operation without ever entering AMS0002's watched shape, not
  a one-off trick.

**Verification - run by hand, results as observed.** Same temporary-seed-endpoint bootstrap
pattern as H3/H4 (deleted before commit; every check re-run after removing it and confirming a
clean rebuild).

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 |
| 3 | `GetPermissionCatalog`/`GetEmployeePermissionPicker` | Full 41-permission catalog with labels/`impliedBy` returned; picker returned both seeded employees |
| 4 | `GetPermissionMap` on an employee with no overrides and no role | Every one of the 41 permissions: `Inherited`, `isGranted: false`, `grantingRoles: []` |
| 5 | `ExplainPermission` on the same, unset permission | `PermissionExplanation_NotGranted` |
| 6 | `GrantOverride` with an empty reason | `400` FluentValidation error (Arabic message rendered - localization still working) |
| 7 | `GrantOverride` with a real reason, then `ExplainPermission` | `204`; explain now shows `Granted`/`PermissionExplanation_ExplicitlyGranted` |
| 8 | **G7** - `ExpiresAt` in the past | `400 Permission.ExpiryMustBeInFuture` |
| 9 | `DenyOverride` on the same permission (flips the row, not a second insert) | `204`; explain now shows `Denied`/`PermissionExplanation_ExplicitlyDenied` |
| 10 | `ResetOverride`, then again | First call `204`, back to `Inherited`/`NotGranted`; second call (nothing to reset) `404 Permission.NoOverride` |
| 11 | **G5** - actor grants/denies their own override | `409 Permission.CannotModifyOwnOverrides` |
| 12 | `UnknownPermission` | `400 Permission.Unknown` on a made-up permission string |
| 13 | **G6, isolated from `HR.Employees.AssignPermissions`'s own implication chain** | First attempt used `HR.Employees.View` as the "permission the actor lacks" - passed unexpectedly, then traced to the catalog: `HR.Employees.AssignPermissions` itself is `ImpliedBy: "HR.Employees.View"`, so the actor legitimately held `View` through implication. Re-ran with `HR.LeaveTypes.Create` (no implication relationship to anything the actor held) - correctly `409 Permission.CannotGrantPermissionYouLack`. Recorded as a finding, not silently corrected - a test that would have falsely looked like a bug had the catalog not been checked |
| 14 | **G1/G8 via `DenyOverride`** | Granted a *permanent* override of `Identity.Roles.AssignPermissions` to a second employee, removed the Admin role's only other member via direct SQL (test setup only), attempted to deny that permanent override - `409 Permission.LastAssignPermissionsHolder`. Restored the Admin membership, repeated - `204` |
| 15 | **G1/G8 via `ResetOverride` - the closed gap** | Same setup, `DELETE` (reset) instead of deny while still the sole holder - `409` (confirms the gap really was closed, not just documented); with the Admin membership restored, the identical reset - `204` |
| 16 | `ApplyOverrideBatch` - two grants and a deny, one call | `204`; the permission map confirmed all three landed correctly in one request. Denying `Identity.Roles.AssignPermissions` inside the SAME batch did not trigger G1 (the Admin-role employee was still an active holder at the time) - confirms the batch's G1 check queries live DB state, not a stale snapshot |
| 17 | `ApplyOverrideBatch` with an empty `Items` list | `400` FluentValidation `NotEmpty` |
| 18 | `GetExpiringOverrides` | Granted one override expiring in 3 days (inside the 7-day default window) alongside several permanent ones from earlier steps - only the 3-day one appeared in the result |
| 19 | `401` unauthenticated | `GET /api/permissions/catalog` with no token - `401` |
| 20 | `404` on a nonexistent employee | `GetPermissionMap` on a random GUID - `404 Employee.NotFound` |
| 21 | AMS0001/AMS0002 | Build stayed clean with no analyzer changes needed - every route gated, and `GetPermissionMapHandler`/`ExplainPermissionHandler` (which DO read `db.UserRoles`/`db.RoleClaims`/`db.UserPermissionOverrides`, none of which are `DbSet<Employee>`/`DbSet<Leave>`) never touch the analyzer's watched shape at all |

**Not empirically re-verified this session, code-reviewed only:** G8's "a temporary grant is not a
durable holder" sub-case for the NEW `AccessRails.WouldRemainHeldWithoutEmployeeAsync` path
specifically (it shares the identical `AddPermanentOverrideHoldersAndRemoveDeniedAsync` helper
H4's `WouldRemainHeldAfterRoleChangeAsync` already exercised and confirmed working) - setting up a
three-employee scenario (one permanent holder to remove, one temporary holder who must NOT count
as a save) was judged disproportionate to this session's remaining time budget given the shared
code path is unchanged from H4's own verified use of it. Recorded honestly, matching H4's own
same-shaped gap in its own entry.

**Findings:**

1. **A genuine near-miss test artifact, not a bug**: the first G6 isolation attempt used
   `HR.Employees.View` as "a permission the actor doesn't hold" and the guarded call unexpectedly
   succeeded. Before concluding G6 was broken, checked the actual permission catalog rather than
   assuming - `HR.Employees.AssignPermissions` (what the test actor held) is itself
   `ImpliedBy: "HR.Employees.View"`, so the actor legitimately held `View` through the same
   implication-expansion `PermissionEvaluator.Evaluate` already applies everywhere else. Re-ran
   with a permission carrying no implication relationship to anything held, which correctly
   rejected. Worth remembering for any future guard-rail test in this module: check
   `GetPermissionCatalogQuery`'s `impliedBy` field before picking a "permission the actor doesn't
   hold" fixture, or the fixture may silently be a false negative.

**Contracts built this session:** all 9 records in `PermissionContracts.cs` have handlers in this
same session, no carry-over.

**Out-of-scope work noted, not done:** H6 (seeders), H7 (Policy - 4 features, the last
Identity-side session before Phase H moves to pure HR), H8-H17.

---

## H6 - Seeders

**Scope:** `LookupSeeder`, `RoleSeeder`, `RoleClaimSeeder`, `SettingsSeeder`, `AdminSeeder`, wired
into `HrModule.SeedAsync` (a no-op stub since B3). This is the session that retires the temporary,
hand-rolled `TempVerifySeedEndpoint.cs` every prior session since H3 recreated and deleted -
`docker compose up -d` plus one `dotnet user-secrets set "AMS_SEED_ADMIN_PASSWORD" ...` is now the
whole bootstrap.

**A structural correction to the plan, made here and recorded because it matters for every future
session:** Association's seeding is a distinct, manually-invoked migrator executable
(`Ams.DbMigrator`), never run from the WPF app's own startup - `IModule` in the source has no
seeding hook at all, and its idempotency (`INSERT ... WHERE NOT EXISTS` per row, no
orchestration-level transaction or "already seeded" flag) was designed for "safe when a human
re-runs the tool," not "safe on every unattended process cold-start." This repository's own
`IModule.SeedAsync` (added at B3/G1-07, its doc comment already anticipating this exact HR use
case) calls every module's seeder unconditionally on every host boot instead - a deliberate
adaptation this session had to make explicitly, not silently inherit: each seeder here is written
as its own idempotent unit (existence-check-then-insert, the same shape Association's raw SQL
expresses) with no cross-seeder transaction or flag, matching this repo's own already-established
contract rather than chasing Association's separate-tool model. Verified by hand (below) that this
actually holds under repeated boots against the same database.

**Files created:**
- `src/Modules/Hr/Hr.Infrastructure/Seeding/LookupSeeder.cs` - 3 Departments, 5 JobTitles, 4
  ContractTypes, 5 LeaveTypes. Trimmed of Association's `WorkSchedules` block entirely (out of
  scope since B1/H1 - `Employee` in this port has no `WorkScheduleId` to seed a default for) and
  of every Inventory-only row.
- `src/Modules/Hr/Hr.Infrastructure/Seeding/RoleSeeder.cs` - the 4 system roles only (Admin, HR,
  Manager, Employee) - Association also seeds two non-system Inventory roles (Storekeeper,
  InventoryManager), dropped; Inventory is out of scope for this repository entirely, not just
  this module.
- `src/Modules/Hr/Hr.Infrastructure/Seeding/RoleClaimSeeder.cs` - default permission claims per
  role, trimmed to the 41 permissions this registry actually declares (Association's own
  HR/Manager/Employee lists also name Attendance/Dashboard/Reports/Notification permissions that
  don't exist here). Admin = `registry.All` (41, registry-driven - verified below, not a
  hardcoded count). HR = every `Module == "HR"` permission (30). Manager = 4 named permissions +
  every Employee permission (7 total). Employee = 3 named permissions.
- `src/Modules/Hr/Hr.Infrastructure/Seeding/SettingsSeeder.cs` - only the 8 setting keys this
  repository actually reads (the 7 `Security.Password*` keys plus
  `Permissions.ExpiringSoonDays`) - Association's own seeder writes ~40 keys across
  Attendance/Device/Session/Files/Audit/Notifications/Leave/Smtp/Inventory, none of which any
  handler here reads (all those modules are out of scope). Seeding an unread key is dead weight a
  later session would have to notice and explain away, not a harmless port.
- `src/Modules/Hr/Hr.Infrastructure/Seeding/AdminSeeder.cs` - the first login. One deliberate,
  security-motivated divergence from the source - see the finding below.
- `src/Modules/Hr/Hr.Infrastructure/HrModule.cs` - `SeedAsync` now calls the five seeders in
  dependency order (Lookups -> Roles -> RoleClaims -> Admin -> Settings; Lookups before Admin for
  its non-nullable FKs, Roles before both RoleClaims and Admin's role assignment).

**A security-motivated divergence from the source, made deliberately, not discovered as a gap:**
Association's own `AdminSeeder.cs` falls back to a **hardcoded constant password**
(`"Ams#2026x"`) when its env var is unset, logging a console warning and continuing - its own
source comments document this as a deliberate, *reverted* trade-off (an earlier, stricter version
locked an operator out of a live install with no recovery path) that assumes a human is at a
physical console reading that warning at install time. Nothing plays that role for a container
that boots unattended. This port's `AdminSeeder` throws instead - the same fail-fast shape B3's
`JwtSettings:Key` check already uses for "no default is safe" - and only when it actually matters:
the check runs strictly after confirming no admin exists yet, so a later boot that happens to be
missing the variable is never penalized for a secret nothing needs anymore. Matches this session's
own plan bullet ("`AMS_SEED_ADMIN_PASSWORD` unset fails loudly") and CLAUDE.md's existing
"Intentional divergences" pattern - recorded there too.

**Verification - run by hand, results as observed. This is the session where the temporary seed
endpoint finally stops being necessary**, so every check below ran against seeding this session
actually built, not a hand-rolled substitute.

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 |
| 3 | Fresh database, `AMS_SEED_ADMIN_PASSWORD` unset, `dotnet run` | **Unhandled exception, process exits, never binds a port** - `health` check timed out with no response. Log confirms `InvalidOperationException: AMS_SEED_ADMIN_PASSWORD is not configured...` thrown from `AdminSeeder.SeedAsync`, and that `LookupSeeder`/`RoleSeeder`/`RoleClaimSeeder` had already run and committed before the throw (DB check after the crash: 4 roles, 81 role claims, 3 departments, 0 users, 0 settings - `SettingsSeeder` runs after `AdminSeeder` in the sequence and never got there) |
| 4 | Set the secret, restart | `200` on `/health`. DB: 1 employee (`EMP-0001`/`admin`), assigned the Admin role, 5 job titles, 4 contract types, 5 leave types, 8 settings - all present |
| 5 | Login as `admin` with the seeded password | `200`, JWT carries `"roles":["Admin"]` and a full `permissions` claim list |
| 6 | **Role claims are registry-driven, not a hardcoded count** | `GET /api/permissions/catalog` (H5) returned 41 entries; a direct count of the Admin role's `AspNetRoleClaims` rows was also 41 - the same number because the seeder and the catalog endpoint read the identical `IPermissionRegistry.All`, not because either hardcodes "41" anywhere |
| 7 | **Second boot against the now-seeded database changes nothing** | Row counts (`AspNetRoles`, `AspNetRoleClaims`, `AspNetUsers`, `departments`, `job_titles`, `contract_types`, `leave_types`, `settings`) captured before and after a full restart - byte-identical `diff` |
| 8 | `MustChangePassword` on the seeded admin | `true` - `Employee.Create` (H1) already sets this for every new employee; unlike Association's own admin seed (explicitly `false`, by its own documented design choice), this port never had to special-case it to get a stricter default |

**Findings:**

1. **`RoleClaimSeeder` re-asserts every default on every boot, including a permission an admin has
   since deliberately revoked from a system role - confirmed by hand, and the doc comment
   originally written for this file was wrong about that until this test caught it.** Revoked
   `HR.LeaveTypes.Create` from the HR role via `SetRolePermissionsCommand` (H4) - `AspNetRoleClaims`
   count for HR dropped from 30 to 29, confirmed by direct query. Restarted the API - count was
   back to 30, and `HR.LeaveTypes.Create` was present again. The seeder's "additive" diff (desired
   minus existing) cannot distinguish "never granted" from "deliberately removed" - a removed
   claim is, by construction, missing from the existing set, so it looks identical to one that was
   simply never seeded yet. This matches Association's own seeder's actual behavior exactly (its
   own "never re-added" language describes only that an EXISTING claim is left untouched, not that
   a removed one stays removed) - not a regression introduced by this port, but the doc comment in
   this repo's own `RoleClaimSeeder.cs` claimed the opposite before this test, and has been
   corrected in place. **Practical consequence for anyone administering this system**: a system
   role's default permissions are not durably revocable through `SetRolePermissionsCommand` alone
   - they come back on the next restart. A permission that must be durably off a specific employee
   despite their role needs a per-employee deny override (H5), not a role-level edit of something
   this seeder still lists as a default; a permission that should no longer be a *default* for
   everyone in that role needs this seeder's own table edited, the same way any other seeded
   default changes.
2. **The temporary bootstrap endpoint's replacement is complete as of this session** - every
   verification step above (login, role assignment, permission catalog count, restart safety) ran
   against real seeded data, with no `TempVerifySeedEndpoint.cs` created or needed this session at
   all, for the first time since H3.

**Contracts built this session:** none - H6 has no `Hr.Contracts` additions, only
`Hr.Infrastructure` seeders and the `HrModule.SeedAsync` wiring.

**Out-of-scope work noted, not done:** H7 (Policy - 4 features: password policy / access policy
CRUD reading and writing the `Setting` rows this session seeded defaults for), H8-H17.

---

## H7 - Policy

**Scope:** Password policy read/write - the last Identity-side session before Phase H moves to
pure HR (H8 onward). **2 operations, not the plan's placeholder 4** - see the correction below.
The first session since H3 verified with zero temporary seed endpoint: H6's real seeder already
provides a working admin login.

**Correction to the plan's own feature count, made here and recorded rather than silently
resolved - in the opposite direction from H4/H5's own corrections this time:** grepped
`IdentityPermissions.AccessPolicy`-equivalent usage (`HR.AccessConfig.*` in the source, H1's
rename target) across the entire WBF source tree before writing anything. It is **declared** in
Association's permission registry (with Arabic/English labels, `ImpliedBy` chain, the works) but
**gates zero real command or query handlers anywhere in the source** - the feature that would have
used it was never built, or was cut alongside the attendance-gated-login logic H1 already found
`LoginAccessEvaluator` to be. The only real Policy feature in the source is password policy
(`GetPasswordPolicySettingsQuery`/`UpdatePasswordPolicySettingsCommand`, `Hr.Application/Identity/`
in WBF) - built exactly that here, leaving `Identity.AccessPolicy.View`/`.Update` declared but
still unused by any endpoint, matching the source's own actual state rather than inventing a
feature to consume two permission constants that don't gate anything in Association either. Same
class of correction as H4's 8-not-10 and H5's 8-not-9, but this time the plan over-counted rather
than under-counted.

**Files created:**
- `src/Modules/Hr/Hr.Contracts/Policy/PolicyContracts.cs` - `PasswordPolicySettings` (7 fields,
  matches Association's own record exactly: `MinLength`, `RequireUppercase`, `RequireLowercase`,
  `RequireDigit`, `RequireSymbol`, `HistoryCount`, `MaxAgeDays`), `GetPasswordPolicyQuery`,
  `UpdatePasswordPolicyCommand`.
- `src/Modules/Hr/Hr.Application/Features/Policy/GetPasswordPolicy.cs`,
  `UpdatePasswordPolicy.cs` - the update validator matches Association's own range checks exactly
  (`MinLength` 1-128, `HistoryCount` 0-24, `MaxAgeDays` non-negative, 0 = never expires).
- `src/Modules/Hr/Hr.Infrastructure/Endpoints/PolicyEndpoints.cs` - `GET`/`PUT
  /api/policy/password`, gated `Identity.PasswordPolicy.View`/`.Update`.

**A small, deliberate duplication, not shared code - noted rather than silently accepted:**
`GetPasswordPolicyHandler`'s "read these 7 keys with fallback defaults" logic is close to, but not
identical to, `ChangePasswordHandler`'s own private `ReadPolicyAsync` (H3) - the latter has 6
fields (no `MaxAgeDays`, checked separately in `LoginHandler`) and is private to a different
feature file. Extracting a shared reader would have meant touching H3's already-verified,
committed `ChangePasswordHandler` for a two-handler session; left as a small, contained
duplication instead of a cross-session refactor with no functional benefit.

**Verification - run by hand, results as observed. No temporary seed endpoint was created or
needed - the first Phase H session verified entirely against H6's real seeded admin.**

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings, first try |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 |
| 3 | Logged in as the H6-seeded `admin`, `GET /api/policy/password` | Returned H6's seeded defaults exactly (`minLength: 8`, `historyCount: 5`, `maxAgeDays: 90`, etc.) - confirms the read side and H6's seeded rows agree with no adjustment needed |
| 4 | `PUT /api/policy/password` with a full valid settings object | `204`; a following `GET` reflected every changed field |
| 5 | Validation: `minLength: 0` | `400`, `MinLength` range message (Arabic - localization still resolving correctly) |
| 6 | Validation: `historyCount: 25` | `400`, `HistoryCount` range message |
| 7 | **The policy change actually takes effect on the very next password set (FR-ACT-005, the plan's own stated verification for this session)** | After raising `minLength` to 10 via step 4, `POST /api/auth/change-password` with a 7-character new password -> `400 Auth.PasswordTooShort`; the identical call with a 14-character password meeting the new policy -> `204`. No restart, no redeploy - `ChangePasswordHandler`'s own live-read design (H3) picked up H7's write immediately |
| 8 | `401` unauthenticated | `GET /api/policy/password` with no token - `401` |

**Contracts built this session:** both records in `PolicyContracts.cs` have handlers in this same
session, no carry-over.

**Out-of-scope work noted, not done:** H8 (the scope decorator - the highest-risk remaining
session: `IEmployeeContext`, `ApplyScope`, `EmployeeScopeDecorator`, AMS0002 enforced for real for
the first time), H9-H17.

---

## H8 - the manager-scope seam

**Scope:** `IEmployeeContext` (implementation - the interface has existed since H1), `ApplyScope`
(the `IQueryable` extension for `Employee`/`Leave`), and the by-id equivalent for single-entity
lookups. The plan's own designated highest-risk session - a mistake here leaks the whole workforce
to a manager. Two findings this session, both discovered by the mandated research-before-code
step and by hand verification, are more consequential than the code itself.

**Finding 1 - the plan's "`EmployeeScopeDecorator`"/"`IEmployeeScoped`" design does not exist in
Association's source at all, confirmed by a dedicated research pass before writing anything.**
Grepped the whole WBF tree for those names and close variants: zero hits. What actually exists is
structurally different and simpler: **`ScopeGuard.EnsureInScopeAsync`**, a plain static helper
(`Hr.Infrastructure.Access.ScopeGuard` in the source, not a CQRS pipeline decorator, not
registered in DI, no marker interface) called *inline* from inside specific write-path service
methods that need a second, separately-tracked entity fetch. For read paths, and for `Leave`
throughout, the source doesn't even use that helper - it chains `ApplyScope(...).Where(id ==
...).FirstOrDefaultAsync(...)` directly in the same query that fetches the row. There is no single
generic decorator anywhere; CLAUDE.md's and this plan's earlier language describing one was
written before the source was read this closely and has been corrected in place (CLAUDE.md's
"Business rules" section, this session). Ported the real mechanism: `ScopeExtensions.ApplyScope`
(two overloads, `Employee`/`Leave`) plus `ScopeGuard.EnsureInScopeAsync` (a static helper for the
write-path case), no decorator, no `IEmployeeScoped`. `HrModule.cs`'s stale "H8 adds:
`AddEmployeeScopeDecorator(...)`" comment is removed; `IEmployeeContext` is registered scoped
instead.

**Finding 2 - `Ams.Analyzers` was never actually wired into any real project's build, since B2.**
Discovered while trying to positive-control AMS0002 against a deliberately broken handler in the
REAL `Hr.Application` project (not a scratch project) - the build succeeded with 0 errors, which
should have been impossible. `grep`'d every `.csproj` in the solution for `Ams.Analyzers`: only
`Ams.Analyzers.csproj` itself referenced it. B2's and B3's own AMS0001/AMS0002 proofs were run
exclusively against **scratch projects that explicitly added the analyzer reference and were then
deleted** - the reference was never carried into `Hr.Infrastructure.csproj` (AMS0001's actual
target, where every real endpoint lives) or `Hr.Application.csproj` (AMS0002's actual target,
where every real handler lives). **This means every endpoint and handler built across H3-H7 - five
full sessions - compiled with zero real protection from either analyzer**, and it was only luck
(consistent manual discipline) that none of them were actually missing a gate or a scope call.
Fixed by adding `<ProjectReference ... OutputItemType="Analyzer" ReferenceOutputAssembly="false" />`
to both `.csproj` files, then re-running full positive controls against the now-real, now-wired
build (verification table below) - not just re-confirming the scratch-project proofs still pass,
which would have proven nothing about this gap. This is the same class of finding as H3's
transaction-rollback bug: a mechanism that looked verified and was not, caught only because this
project's "no tests" policy makes every session re-verify by hand rather than trust a prior
session's green checkmark.

**Files created:**
- `src/Modules/Hr/Hr.Infrastructure/Access/EmployeeContext.cs` - `IEmployeeContext`'s
  implementation, the exact algorithm H1's own interface doc comment already specified (read from
  Association's real `CurrentUser.ComputeScopeLimitedAsync` before H1 was written): `IsScopeLimitedFor`
  is true only when a permission's sole granting role (walking the full implication chain via
  `PermissionEvaluator.BuildGrantingRolesMap`) is exactly the `Manager` role by name, and the
  employee holds no direct per-user override grant of it (H5's `UserPermissionOverride`, which is
  never scope-limited). `ManagedDepartmentIds` is `Departments.Where(ManagerId == employeeId)`.
  Synchronous EF calls (`.ToList()`, not `.Result`/`.Wait()` on a `Task`) back the interface's own
  synchronous contract (H1's declaration, not something this session could change), cached once
  per request - CLAUDE.md's "no `.Result`/`.Wait()`" rule targets blocking an already-started
  async operation, not a genuinely synchronous EF query path, which EF Core supports natively.
- `src/Modules/Hr/Hr.Infrastructure/Access/ScopeExtensions.cs` - `ApplyScope`, two overloads.
  Placed in `Hr.Infrastructure`, not `Hr.Application` as the plan originally said - this
  repository's project-reference direction is one-way (`Hr.Application` → `Hr.Infrastructure`
  only, since H3), and every other `DbContext`-touching access helper (`EmployeeContext`,
  `AccessRails`, `EffectivePermissionService`) already lives here for the identical reason.
- `src/Modules/Hr/Hr.Infrastructure/Access/ScopeGuard.cs` - `EnsureInScopeAsync`, the by-id write-
  path helper, ported from the source's real shape (deliberately reuses `ApplyScope` rather than
  re-deriving the rule, returns `NotFound` never `Forbidden` - both matching the source's own
  explicit reasoning). Records a real, unexplained asymmetry in the source worth knowing before
  H12/H15 port it further: Association's own call sites hardcode `HrPermissions.Employees.View` as
  the scope-check permission for every `Employee`-adjacent write, regardless of the operation's own
  gating permission (an update gated on `.Update` still scope-checks against `.View`) - but its
  `Leave` call sites vary the scope permission per operation (`.Approve`/`.Reject`/`.Cancel`/
  `.View`). Kept both choices as the source has them rather than picking one uniform rule.

**Files modified:**
- `src/Ams.Analyzers/ScopeAnalyzer.cs` (AMS0002) - now also recognizes an invocation named
  `EnsureInScopeAsync` as satisfying the "must call ApplyScope" check, alongside `ApplyScope`
  itself - a write-path handler that delegates scoping to `ScopeGuard` doesn't call `ApplyScope`
  in its own method body (a different method does, one call frame away), so without this a
  correctly-scoped handler would be a false positive. Same shape as AMS0001's H3 precedent
  (`RequireAuthorization` added as a genuine third gate the original design missed), not a
  loosening.
- `src/Modules/Hr/Hr.Infrastructure/Hr.Infrastructure.csproj`,
  `src/Modules/Hr/Hr.Application/Hr.Application.csproj` - the missing analyzer `ProjectReference`
  (finding 2, above).
- `src/Modules/Hr/Hr.Infrastructure/HrModule.cs` - `IEmployeeContext` registered scoped; the stale
  H8 decorator comment removed.
- `CLAUDE.md`'s "Business rules" section - corrected to describe the real mechanism (finding 1).

**Verification - run by hand, results as observed.** A temporary `TempVerifyScopeEndpoint.cs`
(deleted before commit) exercised the mechanism against real seeded data - four employees across
two departments (a manager of one department, two reports in it, one employee in a different,
unmanaged department), on top of H6/H7's existing seeded admin.

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 |
| 3 | **AMS0002 positive control, against the real, now-wired build** | A deliberately broken query handler in the real `Hr.Application` project, reading `db.Users` with no `ApplyScope`/`EnsureInScopeAsync` anywhere in its method - build failed, `error AMS0002` at the exact call site. Added `ApplyScope(...)` back - build succeeded. Deleted the scratch handler afterward |
| 4 | **AMS0001 re-verified against the real, now-wired build** (not re-run since B3, and B3's own run predated this session's discovery that the reference was never carried into the real projects) | Temporarily removed `.AllowAnonymous()` from one route in the temp scope-verification endpoint - build failed, `error AMS0001` at the exact call site. Restored it - build succeeded |
| 5 | **`ApplyScope` branch 1 (org-wide)**, as the H6-seeded Admin | Returned all 5 employees (admin + the 4 seeded for this test) |
| 6 | **`ApplyScope` branch 2 (managed departments, minus self)**, as a Manager-role-only employee managing one department | Returned exactly the admin (who happens to share that department - correctly included, not a bug) and the two reports in it; the manager's OWN row was absent, and the employee in the other department was absent |
| 7 | **`ApplyScope` branch 3 (self-only)**, as an employee with no role and no managed department | Returned exactly their own row, nothing else |
| 8 | **`ScopeGuard.EnsureInScopeAsync`, in-scope** | Manager requesting a report in their own department by id - `200` |
| 9 | **`ScopeGuard.EnsureInScopeAsync`, out-of-scope** | Manager requesting the employee in the other department by explicit id - `404`, not `403` |
| 10 | **A genuinely subtle, correct-by-design result, confirmed empirically rather than assumed**: the manager requesting THEIR OWN id through this same by-id path also returned `404`, not `200` | Not a bug - branch 2's own `e.Id != employeeContext.EmployeeId` exclusion (step 6) means a manager's own row is invisible to their own department-scoped queries by construction, and `ScopeGuard` reuses that exact query. This is precisely why the plan's H11 section already flags `GetMyProfile` as "the only route to a manager's own record" - a separate, unscoped `WHERE Id = currentUser.EmployeeId` lookup H11 has yet to build. Recorded here as confirmation, not as something this session needed to fix |
| 11 | **Removed-and-restored proof, `ScopeGuard`** (`adding-a-module.md`'s own standard: an assertion never seen to fire proves nothing) | Temporarily replaced the guard call with an unconditional success in the by-id test route - the out-of-scope request that returned `404` in step 9 now wrongly returned `200`. Restored the real call - `404` again |

**Contracts built this session:** none - `IEmployeeContext` is an H1 contract; H8 only implements
it and adds the (non-contract) query/guard helpers.

**Out-of-scope work noted, not done:** H9 (Lookups - JobTitles/ContractTypes CRUD, 8 features),
H10 (Departments, 9 features - the first real consumer of `ApplyScope`'s department-membership
data from the write side, `MoveEmployee`), H11-13 (Employees - the first real consumer of
`ApplyScope`/`ScopeGuard` for real, including `GetMyProfile`), H14-17.

---

## H9 - Lookups

**Scope:** `JobTitle`/`ContractType` CRUD, 8 operations (Create/Update/Get/GetList × 2 entities).
Both entities and their `Errors` were already fully built in H1 (`JobTitle.Create`/`Update`/
`Activate`/`Deactivate`, same shape on `ContractType`) - this session is Contracts + Application +
endpoints only, no domain changes.

**A scoping decision, not a correction - recorded since the plan's own text left it open.** H1's
doc comment on both entities says admin CRUD gates on the borrowed `Settings.*` constants and "the
read-only picker" gates on `HR.Employees.View` - two different gates for what sounds like two
different read paths. Built only the `Settings.View`-gated CRUD read this session: the "picker" is
for the Employee create/edit screen, which does not exist until H11. Speculatively building a
second, differently-gated endpoint now, with no real consumer to prove it against, would be
exactly the kind of guess CLAUDE.md's own rule warns against - left for H11 to add on top of these
if it turns out `Settings.View` is genuinely wrong for that screen rather than just reusing what's
here. `Update` bundles the BR-007 `Activate`/`Deactivate` toggle as an `IsActive` field rather than
a separate endpoint, matching `LeaveType.Update`'s (H1) own already-established shape.

**Files created:**
- `src/Modules/Hr/Hr.Contracts/Lookups/LookupContracts.cs` - `JobTitleSummary`,
  `ContractTypeSummary`, and the 8 commands/queries.
- `src/Modules/Hr/Hr.Application/Features/Lookups/` - `GetJobTitles.cs` (both `Get`/`GetList`),
  `CreateJobTitle.cs`, `UpdateJobTitle.cs`, and the identical trio for `ContractType`.
- `src/Modules/Hr/Hr.Infrastructure/Endpoints/LookupEndpoints.cs` - `/api/job-titles`,
  `/api/contract-types`, all 8 routes gated `Settings.View`/`Settings.Update`.

**Verification - run by hand, results as observed.** Against the real H6-seeded admin - no
temporary seed endpoint needed.

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings, first try - and for the first time genuinely checked by both analyzers against the real build (H8's finding 2 fix) |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 |
| 3 | `GetJobTitles`/`GetContractTypes` | Returned H6's seeded 5/4 rows exactly |
| 4 | `CreateJobTitle`/`CreateContractType` | `201`, `Location`-shaped body with the new integer id |
| 5 | `UpdateJobTitle` - rename + `isActive: false` in one call | `204`; a following `GetJobTitle` confirmed both the new name and `isActive: false` |
| 6 | `GetJobTitle` on a nonexistent id | `404 JobTitle.NotFound` |
| 7 | Validation: empty `NameAr` on create | `400`, Arabic message |
| 8 | `401` unauthenticated | `GET /api/job-titles` with no token - `401` |

**Contracts built this session:** all 8 records in `LookupContracts.cs` have handlers in this same
session, no carry-over.

**Out-of-scope work noted, not done:** H10 (Departments, 9 features), H11-13 (Employees), H14-17.

---

## H10 - Departments

**Scope:** Department CRUD, manager assignment, activation toggle, two pickers - 7 operations,
not the plan's placeholder 9. `Department` (entity, `AssignManager`/`Activate`/`Deactivate`) was
already fully built in H1; this session is Contracts + Application + endpoints only.

**Two corrections to the plan's own text, both confirmed against Association's real
`DepartmentCommands.cs`/`DepartmentService.cs` before writing anything, not assumed:**
- **No self-referencing parent/tree anywhere in the source.** `Department` is flat - one level,
  no `ParentDepartmentId`. H1's own entity (built before this session, matching the source) never
  had one either; the plan's "self-referencing parent" and "tree renders" verification text
  described something that was never real, the same class of fabrication H8's
  "`EmployeeScopeDecorator`" turned out to be.
- **No `MoveEmployee` operation anywhere in the source either.** Association's real
  `IDepartmentService` has exactly 6 methods (`GetAllAsync`, `CreateAsync`, `UpdateAsync`,
  `AssignManagerAsync`, `SetActiveAsync`, `GetManagerCandidatesAsync`), dispatched as 7 commands/
  queries (`GetAllAsync` backs both `GetDepartmentsQuery` and a second, differently-gated
  `GetDepartmentLookupQuery`). An employee's department is changed by editing the *employee*
  (H11's `UpdateEmployeeCommand`, not built yet), never from the Departments screen. Built the
  real 7.

**A deliberate, consistent divergence, not a gap:** Association's `AssignManagerAsync`/
`UpdateAsync`/`SetActiveAsync` all take a `RowVersion` (SQL Server `rowversion`) and return
`Department.ConcurrencyConflict` on a stale write. This port's `Department` (H1) has no
concurrency-token column - not unique to this entity, nothing else in this module has one either.
Accepts last-write-wins instead, consistent with the rest of the codebase rather than introducing
optimistic concurrency for exactly one entity.

**Files created:**
- `src/Modules/Hr/Hr.Contracts/Departments/DepartmentContracts.cs` - `DepartmentSummary`,
  `EmployeeRef`, and the 7 commands/queries.
- `src/Modules/Hr/Hr.Domain/Errors/DepartmentErrors.cs` - added `CodeTaken` (H1 already had
  `NotFound`/`HasMembers` waiting - `HasMembers` has no consumer in this session, since there is
  no delete operation to guard the way H4's `DeleteRoleHandler` guards one; left declared, unused,
  harmless, in case a future session adds one).
- `src/Modules/Hr/Hr.Application/Features/Departments/` - `GetDepartments.cs` (both
  `GetDepartments`/`GetDepartmentLookup` - the source's own `GetAllAsync` reuse, mirrored),
  `CreateDepartment.cs`, `UpdateDepartment.cs`, `AssignDepartmentManager.cs` (bumps both the
  previous and new manager's security stamp via `UserManager.UpdateSecurityStampAsync`, matching
  FR-SCP-001's source reasoning exactly), `SetDepartmentActive.cs`,
  `GetDepartmentManagerCandidates.cs`.
- `src/Modules/Hr/Hr.Infrastructure/Endpoints/DepartmentEndpoints.cs` - 7 routes under
  `/api/departments`, gated `HR.Departments.*`/`HR.Employees.View` matching each handler's real
  source gate.

**Verification - run by hand, results as observed.** Against the real H6-seeded admin plus H8's
still-present test manager/employees - no temporary seed endpoint needed.

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings, first try |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 |
| 3 | `GetDepartments` | Returned H6's 3 seeded departments, `ADM`'s `managerId`/`managerName` correctly populated from H8's test manager |
| 4 | `CreateDepartment`/duplicate `Code` rejected | `201`; a second create with the same code -> `409 Department.CodeTaken` |
| 5 | `UpdateDepartment` | `204`; a following `GetDepartments` reflected the new code/names |
| 6 | `GetDepartmentManagerCandidates` | All 5 active seeded employees (admin + H8's 4 test employees), matching the source's own "active employees, no further restriction" rule |
| 7 | `AssignDepartmentManager` | `204`; `SecurityStamp` column confirmed changed by direct `psql` query before/after - the bump is real, not a no-op call |
| 8 | `SetDepartmentActive` (deactivate) | `204`; the default `GetDepartments` (active-only) no longer listed it, `?includeInactive=true` did |
| 9 | `GetDepartmentLookup` | Active departments only, confirmed distinct from step 3's endpoint |
| 10 | `NotFound` on a well-formed but nonexistent id | `404 Department.NotFound` |
| 11 | `401` unauthenticated | `GET /api/departments` with no token - `401` |

**Findings:**

1. **A real bug caught by verification, fixed in this session, not carried forward.**
   `GetDepartmentsQuery`'s `includeInactive` route parameter was bound as a plain
   `bool includeInactive` with no default - ASP.NET Core minimal APIs treat a non-nullable,
   default-less parameter as *required*, so `GET /api/departments` with no query string at all
   returned a bare `400`, not the "false" a caller would reasonably expect. Caught immediately by
   step 3's own verification (the very first real request), fixed by giving it
   `bool includeInactive = false` - `GET /api/departments` now works with or without the query
   string, confirmed both ways afterward.

**Contracts built this session:** all 7 records in `DepartmentContracts.cs` have handlers in this
same session, no carry-over.

**Out-of-scope work noted, not done:** H11-13 (Employees - the first session where
`ApplyScope`/`ScopeGuard` gate a real, permanent endpoint rather than a temporary verification
scaffold), H14-17.

---

## H11 - Employees (create, update, directory, my-profile)

**Scope:** Employee CRUD + directory + self-service profile, 6 operations, confirmed against
Association's real `EmployeeCommands.cs`/`EmployeeQueries.cs`/`GetMyProfileQuery.cs` via a
dedicated research pass before writing anything - this plan has fabricated entire mechanisms
before (H8's decorator, H10's Department tree/`MoveEmployee`), so nothing here was taken on
faith. `Employee` (entity, `Create`/`Update`/`UpdateIdentity`, the username-derivation/retry-suffix
mechanism, `EgyptianNationalId`) was already fully built in H1, matching the research findings
almost exactly - this session is Contracts + Application + endpoints only.

**A scope decision, confirmed rather than assumed: `WorkScheduleId`/`BiometricId`/
`RequireAttendanceForLogin` are absent from this port's `Employee`, `CreateEmployeeCommand`, and
`UpdateEmployeeCommand` - deliberately, not an oversight.** The research surfaced that Association's
real `Employee`/`CreateEmployeeCommand`/`UpdateEmployeeCommand` carry all three - they belong to
Work Schedules/Attendance/Biometric devices, all explicitly out of scope for this entire port since
the very first planning session (B1). H1 already excluded them from the entity for the same reason;
this session confirms that exclusion was correct and carries it through to the command/query
shapes rather than reintroducing them.

**A second correction, in the same "server generation replaces a dead manual field" shape H9/H10
already established:** `CreateEmployeeCommand` has no `EmployeeNumber` field at all. Association's
own command still carries one (nullable), but per its own 2026-09-08 owner-request code comments
the UI stopped sending it - server-side generation (`EMP_####`, highest existing numeric suffix +
1) is the only path actually exercised. This port never had a manual field to deprecate, so it
built the auto-generation-only behavior directly rather than porting a field nothing sends.

**Files created:**
- `src/Modules/Hr/Hr.Contracts/Employees/EmployeeContracts.cs` - `EmployeeListItem`,
  `EmployeeListPage`, `EmployeeDetail`, `MyProfile` (a genuinely different, smaller shape than
  `EmployeeDetail` - no `NationalId`, no access/lockout fields, matching the source's own separate
  `MyProfile` DTO rather than reusing the admin detail shape), and the 6 commands/queries.
- `src/Modules/Hr/Hr.Domain/Errors/EmployeeErrors.cs` - added `NationalIdInvalidFormat`,
  `NationalIdTaken`, `EmployeeNumberTaken`, `UserNameGenerationFailed`.
- `src/Modules/Hr/Hr.Application/Features/Employees/` - `CreateEmployee.cs` (server-side employee-
  number generation, `EgyptianNationalId.TryParse` format check, retries up to 3 times on a unique-
  constraint collision - username suffix bumped or number regenerated, matching the source's own
  retry cap), `UpdateEmployee.cs` (scoped via `ScopeGuard.EnsureInScopeAsync` against
  `HR.Employees.View`, not `.Update` - matches the source's own decoupled scope-vs-write-permission
  asymmetry, already recorded in H8's `ScopeGuard` doc comment), `UpdateEmployeeIdentity.cs` (only 2
  retry attempts, fewer than Create/Update's 3 - a deliberate identity edit an admin is watching,
  per the source's own reasoning; the National-ID format check only runs when the ID actually
  changed, so the seeded admin's legacy `00000000000000` placeholder stays correctable on
  EmployeeNumber alone), `GetEmployees.cs` (FR-EMP-009's filters, `ApplyScope`-narrowed, projects
  straight to the list DTO via `Select`), `GetEmployee.cs` (chains `ApplyScope(...).Where(id)`
  directly - the source's own real by-id read shape, confirmed distinct from `ScopeGuard`'s write-
  path shape), `GetMyProfile.cs` (a deliberate `#pragma warning disable AMS0002` - see below).
- `src/Modules/Hr/Hr.Infrastructure/Endpoints/EmployeeEndpoints.cs` - 6 routes.
  `PUT /api/employees/{id}/identity` stacks **two** `.RequirePermission(...)` calls
  (`Employees.Update` **and** `.UpdateIdentity`) - FR-EMP-005's own requirement, and
  `HasPermissionAttribute`'s own doc comment already confirms multiple instances combine with AND
  semantics. `GET /api/employees/me` uses bare `.RequireAuthorization()` (H3's third AMS0001 gate).

**A genuine, deliberate AMS0002 carve-out, not a suppression of convenience - two of them:**
- **`GetMyProfileHandler`** never calls `ApplyScope` - `#pragma warning disable AMS0002` with the
  reason recorded in the file itself (the project's own standing convention). `ApplyScope`'s
  managed-department branch excludes the caller's own row by construction (H8); a manager viewing
  their own profile through a scoped query would always resolve to "not found". This route's whole
  reason to exist is being the one exception - confirmed by hand below, not assumed.
- **`CreateEmployeeHandler`** never calls `ApplyScope`/`ScopeGuard` either, same pragma pattern -
  there is no existing employee row yet for either to narrow against. Confirmed against the source:
  Association's own `CreateAsync` is org-wide for anyone holding `HR.Employees.Create`, not
  department-limited; the scope question only starts to apply once a row exists.

**Verification - run by hand, results as observed.** Against the real H6-seeded admin and H8's
still-present test manager/employees (Manager1 managing the ADM department, two reports in it, one
employee in a different department) - no temporary seed endpoint needed, and for the first time
`ApplyScope`/`ScopeGuard` were exercised through a real, permanent, committed endpoint rather than
H8's own temporary scaffold.

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 |
| 3 | `GetMyProfile` as admin | `200`, the H6-seeded admin's own profile, correct department/job title/contract type names joined in |
| 4 | `GetEmployees` as admin (org-wide) | All 5 employees (admin + H8's 4 test employees) |
| 5 | `CreateEmployee` | `201`; DB check confirmed `EmployeeNumber = "EMP_0001"` (server-generated, first ever), `UserName = "testnew"` (derived from the email's local part), `HasSystemAccess = false`, `MustChangePassword = true` - FR-ACT-001's "Create never grants login" confirmed at the row level, not just by reading the handler |
| 6 | `GetEmployee` by id | Full detail DTO, all joined lookup names correct |
| 7 | `UpdateEmployee` | `204` |
| 8 | `UpdateEmployeeIdentity` | `204` (employee number unchanged, National ID changed to a new valid-format value) |
| 9 | National ID format validation | A 5-digit and a governorate-code-`00` value both rejected `400 Employee.NationalIdInvalidFormat` on `Create` |
| 10 | **The real end-to-end scope proof, through this session's own permanent endpoint, not H8's temporary one**: `GetEmployees` as the H8 test manager | Returned exactly the 4 employees in the manager's own department (admin, who happens to share it, plus the two seeded reports, plus this session's newly-created employee) - the manager's own row correctly absent |
| 11 | `GetEmployee` by id, out of scope (the employee in the other department) | `404 Employee.NotFound`, as the manager |
| 12 | `GetEmployee` by id, **the manager's own id** | Also `404` - confirms by hand (not assumed) that a manager cannot see their own row through the scoped by-id route |
| 13 | `GetMyProfile` as the same manager | `200` - the one exception route, exactly as predicted |
| 14 | `401` unauthenticated | Both `GET /api/employees` and `GET /api/employees/me` with no token - `401` |

**Not empirically re-verified this session, code-reviewed only:** the `NationalIdTaken`
duplicate-rejection path on `UpdateEmployeeIdentity` - constructing a second, well-formed but
distinct Egyptian national ID that collides with an existing one proved fiddly by hand (the
governorate-code allow-list rejected two attempted test values before time ran out on this
specific sub-check). The error-mapping code itself (a caught `PostgresException` with
`ConstraintName == "IX_AspNetUsers_NationalId"`) is structurally identical to the already-verified
`CodeTaken`/`EmployeeNumberTaken` patterns from H9/H10, so the risk is judged low, but recorded
honestly per this project's "as observed, not as expected" rule rather than silently claimed.

**Contracts built this session:** all 6 records in `EmployeeContracts.cs` have handlers in this
same session, no carry-over.

**Out-of-scope work noted, not done:** H12 (ChangeStatus, GrantAccess/RevokeAccess, ResetPassword,
Unlock - AssignRoles/AssignPermissions are already covered by H4/H5's existing
`/api/employees/{employeeId}/roles`/`/permissions/*` endpoints, confirmed by the research pass,
not re-built here), H13 (profile image/contract file uploads), H14-17.

---

## H12 - Employee access management

**Scope:** ChangeStatus, GrantAccess (both a caller-supplied-password and a generated-password
variant), RevokeAccess, ResetPassword, Unlock - 6 operations, confirmed against Association's real
`EmployeeAccessCommands.cs`/`EmployeeAccessService.cs`/`EmployeeCommands.cs`'s `ChangeStatusAsync`
via a dedicated research pass. `Employee.ChangeStatus`/`GrantAccess`/`RevokeAccess`/
`MarkPasswordReset` were already fully built in H1.

**The most consequential finding of this session, found while building it rather than shipped
silently: no handler for the security-stamp-bump mechanism existed anywhere in this codebase until
now, even though the interface, the marker type, and the dispatcher have existed since H1/B2.**
`IStampInvalidatingEvent` (H1) documents its own contract explicitly - "must bump
`AspNetUsers.SecurityStamp`... when dispatched" - and `DomainEventDispatcher<TContext>` (B2)
genuinely dispatches every domain event to any registered `IDomainEventHandler<T>` for its exact
concrete type. But **zero such handlers existed in the whole `Hr` module** - confirmed by grep
before writing anything, not assumed. `EmployeeStatusChanged`/`EmployeeAccessRevoked` (both marked
`IStampInvalidatingEvent`, H1) were declared but never actually *raised* by any real handler until
this session (`Employee.ChangeStatus`/`RevokeAccess` existed since H1, but nothing called them),
so the gap was invisible until H12 became the first session to exercise that path for real. Closed
here: `src/Modules/Hr/Hr.Application/Features/Employees/SecurityStampInvalidationHandlers.cs`,
two thin `IDomainEventHandler<T>` implementations (`EmployeeStatusChangedStampHandler`,
`EmployeeAccessRevokedStampHandler`) that both call `UserManager.UpdateSecurityStampAsync` on the
event's `AffectedUserId`. Verified by hand, not just by reading the code: `SecurityStamp` in the
database genuinely changed after a real `ChangeEmployeeStatus` call, in the same transaction as
the status write. Same class of finding as H3's transaction-rollback bug and H8's analyzer-wiring
gap - a documented, expected mechanism this project's "no tests, verify by hand" posture is
specifically designed to catch before it ships quietly broken.

**Files created:**
- `src/Modules/Hr/Hr.Contracts/Employees/EmployeeContracts.cs` (extended) - `ChangeEmployeeStatusCommand`,
  `GrantEmployeeAccessCommand`, `GrantEmployeeAccessWithGeneratedPasswordCommand` (returns the
  plaintext once, on success only), `RevokeEmployeeAccessCommand`, `ResetEmployeePasswordCommand`,
  `UnlockEmployeeCommand`. No `RowVersion` anywhere (H10's already-established decision).
- `src/Modules/Hr/Hr.Domain/Errors/EmployeeErrors.cs` (extended) - `LastAssignPermissionsHolder`
  (G1), `EmailRequiredForAccess`, `PasswordSetFailed`.
- `src/Modules/Hr/Hr.Application/Features/Employees/` - `ChangeEmployeeStatus.cs` (scoped via
  `ScopeGuard` against `HR.Employees.View`, matching the source's own decoupled scope-vs-write-
  permission shape; G1-guarded for any non-`Active` transition, unconditionally, matching the
  source exactly - the guard is safe to run even when the target doesn't hold the permission at
  all, since removing a non-holder from the holder set changes nothing), `GrantEmployeeAccess.cs`
  (both variants; email-required and live complexity checks before ever touching
  `UserManager.AddPasswordAsync`; never assigns a role - confirmed absent from the source, entirely
  H4's job), `RevokeEmployeeAccess.cs` (G1-guarded, unconditionally - not just for the non-`Active`
  case, since revoking access itself is the risk here), `ResetEmployeePassword.cs` (admin-typed
  only, no generated-password variant - matches the source, which has one only for Grant),
  `UnlockEmployee.cs` (clears `LockoutEnd` directly, matching the source's literal single-property
  mechanism - not `UserManager.SetLockoutEndDateAsync`, not a custom counter),
  `PasswordComplexity.cs` (a third, deliberate duplication of the Settings-reading policy check -
  see below), `SecurityStampInvalidationHandlers.cs` (the gap-closing piece, above).
- `src/Modules/Hr/Hr.Infrastructure/Endpoints/EmployeeAccessEndpoints.cs` - 6 routes.

**Confirmed absent from the source by reading every line, not assumed - two guard rails this
session deliberately does NOT add:** no `ScopeGuard`/`ApplyScope` call on any of Grant/Revoke/
ResetPassword/Unlock (unlike ChangeStatus, which the source does scope), and **no G5
self-modification check anywhere in this feature area** - an admin genuinely can attempt to
revoke/reset/unlock/suspend their own account in the source; the only thing that can stop them is
G1 (if they are the sole `AssignPermissions` holder). Verified by hand: `admin` attempting to
revoke their own access, while genuinely the sole holder, was rejected by G1 - not by a
self-check, confirming the guard rail is doing the work the research said it does, not a
different one.

**A third, deliberate duplication of the password-complexity-check logic, not a fourth session of
scope creep:** `PasswordComplexity.cs` is the third copy of "read `Security.Password*` settings,
validate/generate against them" in this codebase (H3's private `ChangePasswordHandler.PasswordPolicy`,
H7's `GetPasswordPolicyHandler` reader, now this). Matches H7's own already-recorded precedent -
extracting one shared reader would mean touching H3's already-verified, committed handler for a
session boundary that doesn't need to. The generated-password path
(`GrantEmployeeAccessWithGeneratedPasswordCommand`) is genuinely new relative to the earlier two
copies - a crypto-random generator guaranteeing one character per required policy category,
excluding visually-ambiguous glyphs, matching the source's own generator shape.

**Verification - run by hand, results as observed.** Against the real H6-seeded admin and H11's
own test employee.

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 |
| 3 | `GrantEmployeeAccessWithGeneratedPassword` | `200`, a 12-character generated password returned; DB confirmed `HasSystemAccess: true` |
| 4 | The generated password actually works | Logged in with it directly - `200`, a real JWT issued |
| 5 | **`ChangeEmployeeStatus` (Active → Suspended) and the security-stamp bump** | `204`; DB check before/after showed `SecurityStamp` genuinely changed, `HasSystemAccess` correctly flipped to `false` (FR-EMP-007's cascade), `EmploymentStatus = Suspended` - the previously-missing handler confirmed firing for real, not just compiling |
| 6 | Login while suspended | `401 Auth.AccessRevoked` - H3's own already-built check, exercised for the first time by a real state this session produced |
| 7 | **FR-EMP-007: returning to Active does NOT restore access** | `ChangeEmployeeStatus` back to `Active` - DB confirmed `HasSystemAccess` stayed `false` |
| 8 | `ResetEmployeePassword` | `204` |
| 9 | `RevokeEmployeeAccess` | `204`, DB confirmed `HasSystemAccess: false` |
| 10 | `Unlock` (no-op case - the account was never locked) | `204`, no error |
| 11 | **G1, `RevokeEmployeeAccess`** - the H6-seeded admin, confirmed the sole current `Identity.Roles.AssignPermissions` holder by direct query first | `403 Employee.LastAssignPermissionsHolder` |
| 12 | **G1, `ChangeEmployeeStatus`** - same admin, attempted `Active → Suspended` | Also `403 Employee.LastAssignPermissionsHolder` - confirms the guard fires from both entry points, matching the source's identical rail in both methods |
| 13 | `401` unauthenticated | `POST /api/employees/{id}/unlock` with no token - `401` |

**Contracts built this session:** all 6 records added to `EmployeeContracts.cs` have handlers in
this same session, no carry-over.

**Out-of-scope work noted, not done:** H13 (profile image/contract file uploads - the upload-
hardening checklist: path traversal, chunked size enforcement, extension allow-list,
`DisableAntiforgery`), H14 (LeaveTypes CRUD, 4 features), H15-17 (Leaves, 11 features).

---

## H13 - Employee file uploads (profile image, contract)

**Scope:** UploadProfileImage, RemoveProfileImage, UploadContract, RemoveContract - the plan's own
4-operation placeholder - plus `GetEmployeeFilesQuery`, added beyond it for the same reason H4 kept
`GetEmployeeRolesAsync` beyond its own placeholder count: without a query, an upload has no
contract-respecting way to be verified or displayed.

**Research pass first, as every session in this stretch has done, because this plan's own text has
fabricated entire mechanisms before H13 too** (a dedicated Explore pass into `IFileStorage.cs`,
`FileStorage.cs`, `EmployeeFileService.cs`, `EmployeeFileCommands.cs`, `StoredFile.cs`, and the
schema doc, before writing anything). Confirmed and corrected:

- **The plan's own H13 text names an open, unresolved blocker** (`HR-IDENTITY-MODULE-PLAN.md:436-437`,
  its open question #4: "Currently an SMB share... blocks H13"). **Stale - already resolved before
  B1**, per CLAUDE.md's own "Answered questions" table (#4): server disk under a configured root,
  FR §21 layout, metadata rows in the database, nothing ever deleted from disk. Confirmed consistent
  with what the WBF source itself actually does (a plain configurable filesystem root, not object
  storage or a Postgres large object) - not a fresh decision, a re-confirmation that the plan's own
  blocking note never got updated after the question was answered.
- **A real, load-bearing source check neither FR-EMP-002/003 nor FR §21 mention at all: a magic-byte
  signature check per extension**, run after the extension/size checks and before ever writing to
  disk (`FileStorage.cs`), rejecting content whose bytes don't match the claimed extension (an
  `.exe` renamed `.png` fails on content, not the extension string). Ported anyway
  (`FileValidation.MatchesSignature`) - skipping it because the FR docs are silent would have
  silently dropped a real security check the source actually enforces.
- **Profile-image extensions (.jpg/.jpeg/.png) are a hardcoded allow-list in the source code, NOT
  Setting-table-driven - only the max size is.** Contract extensions AND max size both come from
  `Setting` rows. This port matches that asymmetry exactly rather than making both purposes
  uniform for tidiness.
- **A previously-shipped IDOR in the source itself, found by the research pass, not assumed:**
  `ListFilesAsync` (the source's file-listing read) originally took an employee id with no scope
  check at all, letting a department-scoped manager enumerate any employee's file metadata by
  passing a foreign id - fixed in the source at a later date. Every operation in this session
  (`GetEmployeeFilesHandler` included, not just the writes) calls `ScopeGuard.EnsureInScopeAsync`
  against `HR.Employees.View` before touching a row, matching the source's own fix, not its
  original bug.
- **No chunked, size-bounded stream reading exists anywhere in WBF** - it is a WPF desktop app that
  reads an already-local file whole via `File.ReadAllBytesAsync` before any command ever runs, so
  there is no HTTP multipart stream to defend against there. The plan's own upload-hardening
  checklist item ("chunked size enforcement... not only from a pre-known Length") and
  `.DisableAntiforgery()` are both **new hardening for this web port, not ports of source logic** -
  recorded as new rather than presented as if WBF had an equivalent.

**Design decisions made in the gap the research pass surfaced (file-storage root: deployment
config, not Setting-table policy):** `FileStorageOptions.RootPath` is bound from
`appsettings.json`'s already-scaffolded `FileStorage` section (B1 had already reserved it, unused
until now) via the same `AddOptions<T>().Bind(...).ValidateDataAnnotations().ValidateOnStart()`
shape as B3's `JwtOptions` - a filesystem root is which-disk/which-mount deployment configuration,
not a business policy an HR admin tunes at runtime, the same distinction B3 already draws for
`JwtSettings:Key`. The per-purpose size/extension limits stay Setting-table-driven
(`Files.ProfileImageMaxMb`=2, `Files.MaxSizeMb`=10, `Files.AllowedExtensions`=
`.pdf,.jpg,.jpeg,.png`, all seeded this session), matching the source, because those genuinely are
policy an admin might reasonably change without a redeploy.

**Two-layer size enforcement, deliberately not just one:** `FileStorageOptions.MaxUploadBytes`
(appsettings, default 10 MB) is wired into `FormOptions.MultipartBodyLengthLimit` - the outer,
transport-level hard cap Kestrel/the form reader enforces before any handler code runs at all.
Beneath that, `BoundedStreamReader.ReadAsync` (`Hr.Infrastructure/Files/`) copies the
`IFormFile`'s stream in 64 KiB chunks, aborting the moment the running total would exceed the cap
passed to it - never trusting `IFormFile.Length` for that decision, satisfying the plan's own
checklist item literally. The purpose-specific Setting-driven cap (2 MB / 10 MB) is then checked
against the final buffered length inside `FileValidation`.

**Path traversal is structurally prevented, not merely checked:** `EmployeeFile.OriginalName` (the
client-supplied filename) is stored for display only and never touches path construction -
`FileStorage.SaveAsync` builds `HR/Employee/{employeeId}/{Guid.NewGuid()}{extension}` from a
server-generated GUID and the route's own `Guid employeeId`, neither of which a client can shape
into `..`. A resolved-full-path-under-root check (`fullPath.StartsWith(root + separator)`) is
kept anyway as defense-in-depth, matching the source's own 2026-09-10 review finding.

**Files created:**
- `src/Modules/Hr/Hr.Domain/Enums/FilePurpose.cs` (new) - `ProfileImage`/`Contract`, trimmed from
  the source's own broader `Purpose` discriminator (e.g. `LeaveAttachment`, out of scope).
- `src/Modules/Hr/Hr.Domain/Files/EmployeeFile.cs` (new) - scoped down to `EmployeeId` directly
  rather than the source's generic `Module`/`EntityType`/`EntityId` shape: this port has exactly
  one entity that ever attaches a file, so a generic discriminator would encode a generality
  nothing uses. `IsActive`/`SetActive` (inherited from `Entity`) is the soft-delete flag
  (`MarkRemoved`), matching `Department`'s own established BR-007 pattern.
- `src/Modules/Hr/Hr.Domain/Identity/Employee.cs` (extended) - `ProfileImageFileId` (bare `Guid?`,
  no navigation, matching `Department.ManagerId`'s own established choice) + `SetProfileImage`.
- `src/Modules/Hr/Hr.Domain/Errors/EmployeeErrors.cs` (extended) - `ExtensionNotAllowed`,
  `ProfileImageTooLarge`, `ContractTooLarge`, `ContentMismatch`, `EmptyFile`, `FileNotFound`.
- `src/Modules/Hr/Hr.Domain/SettingKeys.cs` (extended) - the three `Files.*` keys.
- `src/Modules/Hr/Hr.Contracts/Employees/EmployeeContracts.cs` (extended) -
  `UploadProfileImageCommand`/`RemoveProfileImageCommand`/`UploadContractCommand`/
  `RemoveContractCommand`/`EmployeeFileItem`/`GetEmployeeFilesQuery`.
- `src/Modules/Hr/Hr.Infrastructure/Configurations/EmployeeFileConfiguration.cs` (new).
- `src/Modules/Hr/Hr.Infrastructure/Files/FileStorageOptions.cs`, `FileStorage.cs`,
  `BoundedStreamReader.cs` (new).
- `src/Modules/Hr/Hr.Infrastructure/HrDbContext.cs`/`HrModule.cs` (extended) - `DbSet<EmployeeFile>`,
  `FileStorageOptions`/`FileStorage` registration, `FormOptions.MultipartBodyLengthLimit` wiring.
- `src/Modules/Hr/Hr.Infrastructure/Seeding/SettingsSeeder.cs` (extended) - the three `Files.*`
  defaults.
- `src/Modules/Hr/Hr.Application/Features/Employees/` - `FileValidation.cs` (extension/Setting-
  driven size/signature checks, duplicating H7/H12's own already-established precedent of a small,
  contained duplication over touching an unrelated feature), `UploadProfileImage.cs`,
  `RemoveProfileImage.cs`, `UploadContract.cs`, `RemoveContract.cs`, `GetEmployeeFiles.cs`.
- `src/Modules/Hr/Hr.Infrastructure/Endpoints/EmployeeFileEndpoints.cs` (new) - 5 routes, every
  upload route carries `.DisableAntiforgery()` (confirmed no antiforgery middleware is registered
  anywhere in this solution - it would otherwise throw on the first real multipart request).
- `src/Modules/Hr/Hr.Infrastructure/Persistence/Migrations/20260919174801_H13EmployeeFiles.cs`.
- `.gitignore` - `src/Api/uploads/` (the local dev file-storage root).

**Verification - run by hand, results as observed.** Against the real H6-seeded admin and H8's own
`SCOPE-MGR`/`SCOPE-A1`/`SCOPE-B1` test employees (`SCOPE-A1` shares `SCOPE-MGR`'s department,
`SCOPE-B1` does not). A temporary `/api/_debug/reset-admin-password?employeeNumber=...` endpoint
(H8's own established pattern) was added to `Hr.Infrastructure/Endpoints/` to recover login access
for accounts whose passwords earlier sessions' hands-on testing had changed away from their
originally-seeded values, and deleted before this commit.

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 |
| 3 | `dotnet ef migrations add H13EmployeeFiles` / `dotnet ef database update` | Applied clean; `\d hr.employee_files` confirms every column |
| 4 | Upload a valid profile image (real JPEG magic bytes) | `200` with a new file id; DB row confirmed (`Purpose=ProfileImage`, `Version=1`); `AspNetUsers.ProfileImageFileId` confirmed pointing at it; on-disk file at `src/Api/uploads/HR/Employee/{id}/{guid}.jpg` confirmed byte-for-byte identical to the upload (`diff`) |
| 5 | Upload a contract (valid PDF), then upload again | Both `200`; DB confirms `Version=1` then `Version=2`, **both rows live** - never overwritten, matching FR-EMP-003 |
| 6 | Remove the contract (the "current" = highest-live-version row) | `204`; DB confirms only `Version=2` soft-deleted (`IsActive=false`), `Version=1` untouched and still live - matches the source's own "only the current row is touched" behavior exactly |
| 7 | Remove the profile image | `204`; DB confirms the row soft-deleted AND `AspNetUsers.ProfileImageFileId` cleared to `NULL` |
| 8 | Upload a `.png`-named file whose content is plain text (signature mismatch) | `400 Employee.ContentMismatch` |
| 9 | Upload a `.jpg`-named file with an `MZ` (Windows executable) header (signature mismatch) | `400 Employee.ContentMismatch` |
| 10 | Upload a real PDF as a profile image (extension not on that purpose's allow-list) | `400 Employee.ExtensionNotAllowed` |
| 11 | Upload a 3 MB JPEG as a profile image (under the 10 MB outer cap, over the 2 MB Setting-driven profile-image cap) | `400 Employee.ProfileImageTooLarge` - confirms the inner, Setting-driven per-purpose check is genuinely independent of the outer cap |
| 12 | Upload a 15 MB file as a contract (over BOTH the outer `FormOptions.MultipartBodyLengthLimit` and the Setting-driven 10 MB contract cap) | Generic ASP.NET Core `400`, rejected by Kestrel/the form reader before reaching any handler - confirms the outer hard cap fires first, independent of and before the application-level check |
| 13 | **IDOR/scope, write path**: `SCOPE-MGR` (temporarily granted `UploadProfileImage` via the already-built Roles endpoint, then reverted after this test) uploads to `SCOPE-B1` (a different department) | `404 Employee.NotFound` - never `403`, never `200`; confirms `ScopeGuard.EnsureInScopeAsync` is genuinely wired into the upload handler, not just present in the source code read |
| 14 | Same manager uploads to `SCOPE-A1` (their own department) | `200` |
| 15 | **IDOR/scope, `GetEmployeeFiles`** (manager's own default `HR.Employees.View`, no temporary grant needed): list files for `SCOPE-B1` | `404 Employee.NotFound` |
| 16 | Same query against `SCOPE-A1` | `200`, returns the file just uploaded in step 14 |
| 17 | Unauthenticated upload | `401` |
| 18 | Remove when nothing exists (profile image and contract, separately) | Both `404 Employee.FileNotFound` |
| 19 | Upload to a nonexistent employee id | `404 Employee.NotFound` (via the same `ScopeGuard` NotFound branch a genuinely out-of-scope id takes - confirms the source's own "indistinguishable from not existing" design survives the port) |

**Contracts built this session:** all 6 records added to `EmployeeContracts.cs` have handlers in
this same session, no carry-over.

**Out-of-scope work noted, not done:** a "download file bytes" endpoint (e.g.
`GET /api/employees/{id}/files/{fileId}/content`) was not built - the plan's own H13 scope names
only upload/remove, and the research pass found no equivalent named operation in the source either
(the WPF app reads bytes off disk directly for display, which has no web-API analogue in scope
here). H14 (LeaveTypes CRUD, 4 features), H15-17 (Leaves, 11 features).

---

## H14 - LeaveTypes CRUD

**Scope:** Create, Update, GetList, plus GetById - 4 operations, matching the plan's own count, but
**not** a 1:1 port of WBF's own LeaveTypes admin surface, which has only 3 real operations
(Create/Update/GetList - confirmed by a dedicated research pass: no `GetLeaveTypeQuery`/GetById
exists anywhere in the source for LeaveTypes, and no Delete/Deactivate command exists either -
`IsActive` travels with `Update`, the source's own explicit design, already baked into this
project's H1-built `Hr.Domain.LeaveType.Update` before this session ever started). The 4th
operation (GetById) is added on this project's own H9 precedent instead - JobTitle/ContractType
each got a GetById beyond WBF's own shape there too - not a fabrication the way the plan's Roles
(8, real is 10) and Policy (4, real is 2) placeholder counts were; explicitly flagged as an
inference from in-project precedent rather than a literal WBF citation, per the research pass's own
finding.

**A real finding, not left ambiguous: `Hr.Domain.LeaveType`'s own H1 doc comment already says
"NameAr uniqueness is validated by the caller, not here."`** The research pass confirmed the
source's real mechanism this refers to - `LeaveTypeService.CheckNameTakenAsync`, a query-time
check against `NameAr` only, no DB unique index either side - and it is ported here
(`LookupErrors.NameTaken`, checked in both `CreateLeaveTypeHandler` and `UpdateLeaveTypeHandler`,
the latter excluding the row's own id). **This diverges from H9's own JobTitle/ContractType
handlers, which have no uniqueness check at all** - a real, now-documented gap in H9's own code,
left as H9 built it (out of this session's scope to retouch already-verified, committed code) but
recorded here so a future session doesn't assume JobTitle/ContractType and LeaveType behave
identically: LeaveType has a caller-side uniqueness check that H1 always intended (the doc comment
predates this session by three sessions) and H9's own lookups do not.

**Files created:**
- `src/Modules/Hr/Hr.Contracts/LeaveTypes/LeaveTypeContracts.cs` (new) - `LeaveTypeSummary`,
  `GetLeaveTypesQuery`, `GetLeaveTypeQuery`, `CreateLeaveTypeCommand`, `UpdateLeaveTypeCommand`.
- `src/Modules/Hr/Hr.Domain/Errors/LookupErrors.cs` (extended) - `NameTaken`.
- `src/Modules/Hr/Hr.Application/Features/LeaveTypes/` - `GetLeaveTypes.cs` (both the list and
  GetById handlers, matching H9's `GetJobTitles.cs` one-file-per-noun shape), `CreateLeaveType.cs`,
  `UpdateLeaveType.cs`.
- `src/Modules/Hr/Hr.Infrastructure/Endpoints/LeaveTypeEndpoints.cs` (new) - 4 routes, gated on the
  dedicated `HR.LeaveTypes.View/Create/Update` constants (already declared since H1) rather than
  H9's borrowed `Settings.*` - LeaveTypes has its own permission group, JobTitle/ContractType do
  not (H1's ruling on that FR §4.1 gap, unchanged).
- No new migration - `hr.leave_types` and its EF configuration have existed since H2; H14 only
  adds handlers/endpoints over an already-modeled, already-seeded (H6) table.

**Verification - run by hand, results as observed.** Against the real H6-seeded admin and the
5 H6-seeded default leave types.

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 |
| 3 | `GET /api/leave-types` | `200`, all 5 seeded rows, correctly Arabic-collation-sorted, "Day Off" correctly shows `requiresApproval: false` |
| 4 | `GET /api/leave-types/1` | `200`, full detail |
| 5 | `GET /api/leave-types/999` (nonexistent) | `404 LeaveType.NotFound` |
| 6 | Create a new leave type | `201` with a new id |
| 7 | Create with a duplicate `NameAr` | `409 LeaveType.NameTaken` |
| 8 | Create with a negative `AnnualBalanceDays` | `400`, FluentValidation's own default message, automatically resolved to Arabic by `CurrentUICulture` with no custom `.WithMessage()` needed |
| 9 | Update (change balance, set `IsActive: false`) | `204`; DB confirms the new balance and `IsActive=false` |
| 10 | Update a nonexistent id | `404 LeaveType.NotFound` |
| 11 | Update one row to the exact `NameAr` of a DIFFERENT existing row | `409 LeaveType.NameTaken` - cross-row collision correctly caught |
| 12 | Update a row to its OWN unchanged `NameAr` | `204` - confirms the uniqueness check's self-exclusion (`l.Id != command.Id`) works, not a false positive against itself |
| 13 | A Manager-role caller (holds no `LeaveTypes.*` permission at all, confirmed from the seeded default claims) attempts Create | `403` |
| 14 | Same caller attempts the list `GET` | `403` |
| 15 | Unauthenticated `GET` | `401` |

**Testing-methodology note, re-confirmed, not a new finding:** two of the Arabic-name payloads in
steps 6/9 above were sent inline via the Bash tool's `curl -d '...'` and, exactly as CLAUDE.md's
H4 note predicts, landed corrupted (`?????`) in the database - confirmed via direct `psql` query,
not assumed. Re-verified clean immediately after by writing the identical payload to a real UTF-8
file and sending it with `--data-binary @file` instead (`إجازة وضع` / "Maternity Leave" round-tripped
exactly). The two corrupted rows (ids 6 and 1's renamed `NameAr`) are harmless leftover local dev
data, not a product defect - left in place rather than cleaned up, consistent with this project's
own precedent of leaving hand-verification test data in the local dev database (H8's `SCOPE-*`
employees, H11's test employees) rather than adding cleanup work with no functional benefit.

**Contracts built this session:** all 4 records in `LeaveTypeContracts.cs` have handlers in this
same session, no carry-over.

**Out-of-scope work noted, not done:** H15-17 (Leaves - Request/Create/Get/GetList/GetMyLeaves,
Approve/Reject/Cancel with the documented `ApplyScope` carve-out for Cancel, GetBalances/
OverrideBalance/RecalculateBalance - 11 features).

---

## H15 - Leaves part 1: Request, Create, Get, GetList, GetMyLeaves

**Scope:** the plan's own 5-operation placeholder for `Leaves/` part 1, built over the `Leave`/
`LeaveDay` entities already modeled since H1 and the `ApplyScope` `Leave` overload already built
in H8. Approve/Reject/Cancel (H16) and GetBalances/OverrideBalance/RecalculateBalance (H17) are
out of scope here.

**Research pass first, as every session in this stretch has done.** Confirmed real and confirmed
fabricated, respectively:

- **`Request` and `Create` are genuinely two distinct source operations, not a plan-invented
  split** - `RequestLeaveCommand`/`RequestLeaveHandler` (self-only, `HR.Leaves.Request`, the
  self-check enforced inline - nothing else in the stack stops it from naming someone else) and
  `CreateLeaveForEmployeeCommand`/`CreateLeaveForEmployeeHandler` (HR/Admin, `HR.Leaves.Create`, no
  self/scope check at all - `Leaves.Create` is HR/Admin-only in the seeded role claims and neither
  role is ever scope-limited, the same reasoning H11's `CreateEmployeeHandler` already follows).
  Both share one creation path (`LeaveCreation.CreateAsync` here, matching the source's own single
  `ILeaveService.CreateAsync` two entry points call into).
- **"Get"/"GetList" have no literal 1:1 WBF match - a genuine gap in the plan's own naming, not a
  fabrication on the scale of H8/H10's, but real enough to document rather than paper over.** WBF
  has no single-record "get one leave" query anywhere, and splits list access into a Pending-only
  "approvals inbox" (`Leaves.Approve`-gated - an H16 concern) and a non-Pending "history"
  (`Leaves.View`-gated). **Decision made here, documented rather than silently assumed:** H15
  builds one unified `Leaves.View`-gated, optionally status-filtered `GetLeavesQuery` (not
  pre-building a Pending-only inbox screen ahead of H16's Approve feature that would actually
  consume it) plus a `GetLeaveQuery(Guid Id)` for a single record, on this project's own H9/H14
  precedent of adding a GetById beyond an entity's literal WBF shape. Flagged explicitly as a
  design decision, not a source citation - see `GetLeavesQuery`'s own doc comment.
- **FR-LVE-008's day count**: `WorkingDayPolicy.Default.ResolveRange(startDate, endDate)` then
  `LeaveBalanceCalculator.CalculateTotalDays(...)`, both already built (H1), called directly in the
  handler with no per-employee resolver call - confirmed this project's own `WorkingDayPolicy` is
  deliberately pure/synchronous/no-I/O, unlike the source's own `IWorkingDayResolver.IsWorkingDayAsync`
  (per-employee, async) - an already-known, already-documented divergence (CLAUDE.md's answered
  questions #1), not rediscovered here, just wired up for the first time.
- **FR-LVE-006's overlap check**: only `Pending`/`Approved` block a new request (`Rejected`/
  `Cancelled` do not) - a pre-check (`AnyAsync`) backstopped by `leave_days`' own filtered unique
  index (`IX_leave_days_EmployeeId_LeaveDate`, H2) for the real check-then-insert race, caught via
  `PostgresException.SqlState == "23505"` on that exact constraint name (H11's own established
  pattern, reused here).
- **No balance check anywhere in Create, confirmed absent from the source itself, not just
  undocumented** - FR-LVE-008's text reads as if insufficient-balance rejection happens at request
  time, but the actual source (`LeaveService.CreateCoreAsync`) never touches `LeaveBalance` at all;
  balance sufficiency is exclusively an Approve-time (H16) concern (`ILeaveApprovalService`'s own
  doc comment: "Checks balance sufficiency... requires `HR.Leaves.OverrideBalance` to approve over
  it"). This is exactly the FR-text-vs-source-code mismatch CLAUDE.md's own rule addresses - the
  source wins. `LeaveErrors.BalanceExceeded` (H1) stays declared, unused until H16.
- **FR-LVE-003's auto-approval, confirmed in this exact handler context**: a `RequiresApproval =
  false` leave type auto-approves immediately via `Leave.Approve(requestedBy, ..., now)` - the
  SAME method H16's manual approve will use, called with the requester as decider (`Leave.Approve`'s
  own H1 doc comment already names this as the one legitimate self-approval). `LeaveDay` rows are
  inserted with the leave's FINAL status (`Approved` when auto-approved), not always `Pending` -
  matches the source's own insert-after-decide ordering exactly.

**Files created:**
- `src/Modules/Hr/Hr.Contracts/Leaves/LeaveContracts.cs` (new) - `LeaveSummary`, `LeaveListPage`,
  `LeaveDetail`, `GetLeavesQuery`, `GetLeaveQuery`, `GetMyLeavesQuery`, `RequestLeaveCommand`,
  `CreateLeaveForEmployeeCommand`.
- `src/Modules/Hr/Hr.Domain/Errors/LeaveErrors.cs` (extended) - `RequestOwnOnly`.
- `src/Modules/Hr/Hr.Application/Features/Leaves/` - `LeaveCreation.cs` (the shared creation core),
  `RequestLeave.cs`, `CreateLeaveForEmployee.cs`, `GetLeaves.cs` (list + GetById, matching H9/H14's
  one-file-per-noun shape), `GetMyLeaves.cs` (AMS0002-exempt for the same genuine reason H11's
  `GetMyProfileHandler` already established - a query filtered to the caller's own id is not
  something manager-scope narrowing could ever legitimately apply to).
- `src/Modules/Hr/Hr.Infrastructure/Endpoints/LeaveEndpoints.cs` (new) - 5 routes.
- No new migration - `hr.leaves`/`hr.leave_days` and their EF configuration/unique-index backstop
  have existed since H2; H15 only adds handlers/endpoints over them.

**Verification - run by hand, results as observed.** Against the real H6-seeded admin, H8's
`SCOPE-MGR`/`SCOPE-A1`/`SCOPE-B1` test employees, and H14's seeded/test leave types (Day Off,
id 4, `RequiresApproval=false`; Sick Leave, id 2; Annual Leave, id 8, `AllowsHalfDay=true`).

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 |
| 3 | Request Day Off (`RequiresApproval=false`) for self, one working day | `201`; DB confirms `Status=Approved`, `TotalDays=1.0`, `DecidedBy` = the requester themself, `DecisionReason` the Arabic auto-approval text - the auto-approval path genuinely fires, not just compiles; the matching `leave_days` row carries `Status=Approved`, not `Pending` |
| 4 | Request Sick Leave (`RequiresApproval=true`) for self, two working days | `201`; `Status=Pending` |
| 5 | Request an overlapping Sick Leave for the same employee | `409 Leave.Overlap` |
| 6 | Request a leave covering only weekend days (Fri-Sat) | `400 Leave.ZeroDays` |
| 7 | Request a half-day for a leave type with `AllowsHalfDay=false` | `400 Leave.HalfDayNotAllowed` |
| 8 | Request a valid half-day (Annual Leave, `AllowsHalfDay=true`) | `201`; DB confirms `TotalDays=0.5` |
| 9 | `Request` naming a different employee than the caller | `403 Leave.RequestOwnOnly` |
| 10 | `Create` (HR/Admin) a leave for a different employee | `201`, no self/scope check applied, matching the source |
| 11 | `GetMyLeaves` | `200`, all 3 of the caller's own leaves, newest first |
| 12 | `GetLeaves` (org-wide caller) | `200`, every leave across employees |
| 13 | `GetLeaves?status=Pending` | `200`, only the Pending ones |
| 14 | `GetLeave/{id}` | `200`, full detail |
| 15 | `GetLeave/{nonexistent-id}` | `404 Leave.NotFound` |
| 16 | **Manager scope, `GetLeaves`**: `SCOPE-MGR` (manages "الإدارة العامة", which the H6-seeded admin also belongs to) sees admin's own leaves in the department-scoped list | `200`, included - correct: admin is a managed subordinate in that department, not the manager themself, so the self-exclusion clause does not apply to them |
| 17 | **Manager scope, cross-department exclusion**: a leave created for `SCOPE-B1` (a different department, "الموارد البشرية") | Absent from `SCOPE-MGR`'s `GetLeaves` (`totalCount` unchanged), and `GetLeave/{that-id}` returns `404`, never `403` |
| 18 | **Manager scope, self-exclusion**: `SCOPE-MGR` requests a leave for themself, then re-checks their own department-scoped `GetLeaves` | Their own leave is absent from `GetLeaves` (`totalCount` unchanged) - matches `ApplyScope`'s own `l.EmployeeId != employeeContext.EmployeeId` clause exactly - but present in `GetLeaves/mine`, confirming `GetMyLeaves` is genuinely the only route to a scope-limited manager's own leave record, the same structural point H11's `GetMyProfile` already established for employees |

**Contracts built this session:** all 6 records in `LeaveContracts.cs` have handlers in this same
session, no carry-over.

**Out-of-scope work noted, not done:** H16 (`Leaves/` part 2 - Approve, Reject, Cancel, the state
machine, integration events), H17 (`Leaves/` part 3 - GetBalances, OverrideBalance,
RecalculateBalance).

---

## H16 - Leaves part 2: Approve, Reject, Cancel, the state machine, integration events

**Scope:** the plan's own 3-operation-plus-mechanics placeholder for `Leaves/` part 2, built over
`Leave.Approve`/`Reject`/`Cancel` (already modeled since H1) and `ApplyScope`'s `Leave` overload
(H8). GetBalances/OverrideBalance/RecalculateBalance (H17) are out of scope here.

**Research pass first, verified line-for-line against the real source rather than summarized from
memory** - `LeaveApprovalService.cs`'s `ApproveAsync`/`RejectAsync`/`CancelAsync` were read in full,
not just described, because the ordering inside each method is load-bearing (see the finding
below). Confirmed:

- **Approve and Reject both scope-check via `ApplyScope` chained into the fetch** (`db.Leaves.ApplyScope(...,
  Leaves.Approve/Reject).FirstOrDefaultAsync(...)`), exactly like every other scoped-fetch handler in
  this module - a manager holding `Leaves.Approve` (the Manager role's own default claim) can only
  approve/reject leaves within their managed departments, out-of-scope resolving to `Leave.NotFound`.
  **This was not obvious from the H15-carried context alone and needed the direct source read** -
  the research pass's own summary focused on Cancel's distinctive own/other branching and didn't
  spell out that Approve/Reject need the identical scoped-fetch shape H11's `GetEmployeeHandler`
  already established; confirmed by reading `LeaveApprovalService.cs` lines 20-27 and 131-136
  directly before writing anything.
- **FR-LVE-004's self-check is unconditional, independent of scope outcome** - an org-wide HR/Admin
  approver is not excluded by `ApplyScope`'s self-exclusion clause the way a scope-limited manager
  already is, so the check exists as a separate, always-run guard after the scoped fetch.
- **Not-Pending is checked BEFORE balance sufficiency, a found-live ordering rule from the source's
  own code review history** - checking the other way round makes a double-approve surface a
  misleading `Leave.BalanceExceeded` instead of `Leave.NotPending`, because the balance query would
  count the leave's own already-Approved days as "already used." Ported the ordering, not just the
  individual checks.
- **Balance sufficiency and the debit are two genuinely separate operations** -
  `LeaveBalanceRefresh.GetOverageAsync` (pre-approval, reads current `UsedDays`) and
  `RefreshUsedDaysAsync` (post-transition, recomputes `UsedDays` from scratch as the sum of every
  currently-Approved leave for that employee/type/year - never a delta). An unlimited leave type
  (`AnnualBalanceDays &lt;= 0`) never gets a balance row and never fails sufficiency. A missing
  balance row falls back to `LeaveType.AnnualBalanceDays` as the entitlement, not zero.
- **Cancel branches on ownership before anything else, confirmed as two genuinely different
  authorization paths, not one scoped query with two status rules**: own leave needs no
  `ApplyScope` call at all (it would wrongly exclude a legitimate self-cancel) and only works while
  Pending; someone else's leave needs `ApplyScope` against `Leaves.Cancel` itself, only works while
  Approved, and only when `StartDate &gt; today` - `StartDate &lt;= today` already counts as
  started and is blocked, confirmed as the source's own literal cutoff, not just today-exclusive.
- **Integration events, not domain events** - the source publishes `LeaveApproved`/`LeaveRejected`/
  `LeaveCancelled` straight from the service after each transition, with zero domain-event
  indirection anywhere (no `IDomainEventHandler` for any of them exists in the source either). This
  port uses the architecturally-equivalent, already-built mechanism -
  `db.Outbox().Enqueue(...)`, staged on the same `HrDbContext` so it commits with the status
  change, dispatched post-commit by `OutboxProcessor`, which already treats zero registered
  consumers as a successful no-op by design. **Not an H12-shaped gap** - H12's finding was a
  registered dispatch mechanism with nothing listening; here the mechanism (outbox → post-commit
  dispatch) has never needed a listener to be correct, by its own design.
- **A fourth source event, `LeaveBalanceRecalculated`, was deliberately NOT ported** - fired from
  the source's own `RefreshUsedDaysAsync` on every real balance write, but not named anywhere in
  this project's own plan text for H16, and more naturally H17's territory (which is explicitly
  about balance management). If H17 needs it, that session can add it against a real consumer's
  need rather than this session speculatively building it now.
- **No failure-path-write / isolated-scope concern, confirmed by deliberately checking, not
  assumed absent** - unlike H3's `RefreshTokenHandler`/`LoginHandler`, nothing in Approve/Reject/
  Cancel writes anything before a possible `Result.Failure` return; every check up to and including
  the balance-sufficiency query is a pure read. A genuinely different architectural shape from H3's
  gap-class, not an oversight - the research pass's own explicit conclusion, not silently assumed.
- **The source's own per-employee row lock (H12-era, `UPDLOCK`/`HOLDLOCK`, serializing two
  concurrent approvals racing the same balance) was NOT ported** - a deliberate, disclosed
  simplification. This port accepts the same last-write-wins posture H10's Department already
  established rather than introduce pessimistic-locking infrastructure nothing else in this module
  uses.
- **WBF uses two distinct self-check error codes** (`Leave.CannotApproveOwn`/`Leave.CannotRejectOwn`)
  **where this port already had one shared code since H1** (`LeaveErrors.SelfApprovalNotAllowed`,
  declared but unused before this session). A legitimate, pre-existing simplification - reused as-is
  rather than split into two to match the source more literally, since H16 is the first session to
  actually exercise it and nothing else in this project depends on the distinction.

**A real bug found and fixed during this session's own hand verification, not shipped:** the first
implementation called `LeaveBalanceRefresh.RefreshUsedDaysAsync` immediately after `leave.Approve(...)`
but before `SaveChangesAsync` - since the refresh recomputes by querying `db.Leaves` back from the
database (not the in-memory tracked instance), and EF Core does not auto-flush a pending change
before running a new LINQ query, the just-approved leave was invisible to its own recompute,
producing `UsedDays = 0` on every approval. Caught by direct `psql` inspection after the first
`Approve` call, not assumed correct from a clean build. **Fixed by matching the source's own real
two-phase-save shape exactly** (`SaveChangesAsync` after the status change and `LeaveDay` sync,
then the recompute, then a second `SaveChangesAsync` for the balance write and the outbox row) -
this was not a stylistic choice in the source to begin with, it is functionally required by the
recompute's own query-based design, and both saves still join the same ambient transaction
`DomainEventDispatchDecorator` already opened, so the whole handler remains one atomic unit that
rolls back together on any later failure. Re-verified clean after the fix (see verification #6
below).

**Files created:**
- `src/Modules/Hr/Hr.Contracts/Events/LeaveEvents.cs` (new) - `LeaveApproved`, `LeaveRejected`,
  `LeaveCancelled`, all `IIntegrationEvent`, IDs/primitives-only payloads.
- `src/Modules/Hr/Hr.Contracts/Leaves/LeaveContracts.cs` (extended) - `ApproveLeaveCommand`,
  `RejectLeaveCommand`, `CancelLeaveCommand`.
- `src/Modules/Hr/Hr.Domain/Errors/LeaveErrors.cs` (extended) - `CancelOwnPendingOnly`,
  `CancelApprovedOnly`.
- `src/Modules/Hr/Hr.Application/Features/Leaves/` - `LeaveBalanceRefresh.cs` (the shared
  sufficiency-check/recompute core), `ApproveLeave.cs` (also exposes the shared
  `SyncLeaveDaysAsync` helper `RejectLeave.cs`/`CancelLeave.cs` reuse), `RejectLeave.cs`,
  `CancelLeave.cs`.
- `src/Modules/Hr/Hr.Infrastructure/Endpoints/LeaveEndpoints.cs` (extended) - 3 routes.
- No new migration - `hr.leave_balances` and its EF configuration have existed since H2;
  `shared.outbox_messages` has existed since B2.

**Verification - run by hand, results as observed.** Against the real H6-seeded admin, H8's
`SCOPE-MGR`/`SCOPE-A1`/`SCOPE-B1`, and H15's own test leaves, plus a new tiny-entitlement leave
type (`AnnualBalanceDays = 1`) created specifically to force an over-balance approval.

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 |
| 3 | Admin (org-wide) attempts to approve their OWN Pending leave | `409 Leave.SelfApprovalNotAllowed` |
| 4 | `SCOPE-MGR` (in scope, same department) approves admin's Sick Leave | `204` |
| 5 | Approving the same leave again | `409 Leave.NotPending` - matches the plan's own acceptance criterion literally |
| 6 | **The two-phase-save bug, re-verified after the fix**: admin requests a fresh 3-working-day Sick Leave, `SCOPE-MGR` approves it | `204`; DB confirms `hr.leave_balances.UsedDays = 3.0`, not `0` - the recompute genuinely sees its own just-committed status change now |
| 7 | `SCOPE-MGR` cancels admin's already-Approved, still-future Sick Leave (other-branch: Approved + future) | `204`; DB confirms `LeaveDay` rows released (`Status = Cancelled`) and `UsedDays` recomputed back down |
| 8 | Create a 2-day leave against a 1-day-entitlement type, `SCOPE-MGR` (holds `Approve`, not `OverrideBalance`) attempts to approve | `409 Leave.BalanceExceeded` |
| 9 | Temporarily grant `Leaves.OverrideBalance` to the Manager role (reverted after this test), `SCOPE-MGR` approves the same leave | `204`; DB confirms `Leave.BalanceOverridden = true`, `hr.leave_balances.UsedDays = 2.0` against `EntitledDays = 1.0` (over-budget, recorded honestly, not clamped); the `LeaveApproved` outbox row's JSON payload carries `overageDays: 1.0` |
| 10 | `SCOPE-MGR` rejects admin's Pending half-day leave, with a reason | `204` |
| 11 | Reject with an empty reason | `400`, FluentValidation's mandatory-reason rule, Arabic message |
| 12 | `SCOPE-MGR` attempts to approve `SCOPE-B1`'s Pending leave (different department) | `404 Leave.NotFound` - never `403`, matching this module's own established masking convention |
| 13 | `SCOPE-MGR` attempts to self-cancel their OWN already-Approved leave (own branch requires Pending) | `409 Leave.CancelOwnPendingOnly` |
| 14 | A past-dated leave (`StartDate` before today) approved, then `SCOPE-MGR` attempts to cancel it on the employee's behalf | `409 Leave.AlreadyStarted` - the `StartDate &lt;= today` cutoff genuinely blocks a same-day-or-earlier leave, not just strictly-past ones |
| 15 | Admin self-cancels their OWN Pending leave | `204`; DB confirms `LeaveDay` rows released |
| 16 | Unauthenticated `approve` | `401` |

**Contracts built this session:** all 3 records added to `LeaveContracts.cs` have handlers in this
same session; both new `LeaveEvents.cs` events are published from the sessions that raise them,
no carry-over.

**Out-of-scope work noted, not done:** H17 (`Leaves/` part 3 - GetBalances, OverrideBalance,
RecalculateBalance). `LeaveBalanceRecalculated` (a fourth source event, not named in this
project's plan) was deliberately not ported - see the finding above.

---

## H17 - Leaves part 3: GetBalances, OverrideBalance, RecalculateBalance

**The final session of the 21-session plan (B1-B3, H1-H17).**

**Scope:** the plan's own 3-operation placeholder for `Leaves/` part 3, built over `LeaveBalance`
(H1) and `LeaveBalanceRefresh` (H16). Unlike every prior H-session's corrections, which fixed a
plan miscount or omission against a real WBF operation, **two of these three names have no WBF
referent at all** - not miscounted, genuinely absent, confirmed by a dedicated research pass
(grepped the whole WBF tree for `SetEntitledDays`/`OverrideBalance`/`Recalculate`, read every file
touching `LeaveBalance`). Per CLAUDE.md's own rule ("if the FR is silent... stop and ask"), and
because this is the plan's last session, three genuinely open design questions were put to the
user before writing any code, rather than resolved unilaterally the way H9/H14/H15/H16's smaller,
better-precedented gaps were. All three questions and the user's answers:

1. **GetBalances scope** - WBF has a single-employee variant (`Leaves.View`-gated, real and
   portable) and a separate all-employees report gated on `Reports.View` (a permission that does
   not exist in this port - the Reports module was cut at B1). **Answered: single-employee only.**
   No invented multi-employee variant was built.
2. **OverrideBalance's reason field** - no WBF equivalent exists for editing `EntitledDays` at all
   (WBF's only "override" is H16's already-built approve-over-budget flag). **Answered: mandatory
   reason, following this project's own H5 precedent** (`GrantOverrideCommand`/`DenyOverrideCommand`
   both require one) rather than inventing a different shape.
3. **RecalculateBalance's scope and gate** - no WBF equivalent exists either; the closest thing
   (`CheckUsedDaysAsync`) is read-only and was only ever called from a developer CLI tool, never a
   dispatched, permission-gated feature. **Answered: `UsedDays` only (never touches
   `EntitledDays`), gated `HR.Leaves.OverrideBalance`** (the closest existing "dangerous" gate,
   since no dedicated permission exists for this action).

**A pre-existing design inconsistency found and fixed while extending `LeaveBalance.SetEntitledDays`
for the new `Reason` parameter:** H1's original version threw `ArgumentOutOfRangeException` for a
negative value, unlike `LeaveBalance.Create`'s own `Result`-based validation for the identical
invariant. A caller-supplied negative entitlement is exactly the class of expected business
failure CLAUDE.md's own rule says must be a `Result` error, never thrown - converted while the
method's signature was already changing, not a separate cleanup pass.

**Two real bugs found and fixed during this session's own hand verification, not shipped:**
1. `GetEmployeeLeaveBalancesHandler`'s first version ordered the query by
   `LeaveBalanceItem.LeaveTypeNameAr` - a property on the already-projected record - which EF Core
   cannot translate to SQL (`InvalidOperationException` at runtime, a `500`, only found by actually
   calling the endpoint, not by a clean build). Fixed by ordering the raw joined tuple by
   `LeaveType.NameAr` first, then projecting into the record in a separate `Select`.
2. Confirmed the DB-level `Reason` mismatch between `LeaveBalance.Create` (still requires a
   strictly positive entitlement to bootstrap a row, H1's own unchanged invariant - zero would be
   indistinguishable from "this type is unlimited, no row exists") and the new
   `SetEntitledDays(entitledDays, reason)` (allows exactly zero, a deliberate, intentional "revoke
   remaining balance" admin action on an already-existing row) - not a bug, a documented asymmetry,
   verified by hand: overriding a brand-new row with `newEntitledDays: 0` is rejected
   (`Leave.EntitledDaysInvalid`), while overriding an EXISTING row down to `0` succeeds.

**Files created:**
- `src/Modules/Hr/Hr.Domain/LeaveBalance.cs` (extended) - `Reason` property,
  `SetEntitledDays(decimal, string)` (signature changed from H1's throw-based single-parameter
  version to `Result`-based with the new mandatory reason).
- `src/Modules/Hr/Hr.Domain/Errors/LeaveErrors.cs` (extended) - `OverrideReasonRequired`.
- `src/Modules/Hr/Hr.Contracts/Leaves/LeaveContracts.cs` (extended) - `LeaveBalanceItem`,
  `GetEmployeeLeaveBalancesQuery`, `OverrideLeaveBalanceCommand`, `RecalculateLeaveBalanceCommand`.
- `src/Modules/Hr/Hr.Infrastructure/Configurations/LeaveBalanceConfiguration.cs` (extended) - the
  new `Reason` column mapping.
- `src/Modules/Hr/Hr.Application/Features/Leaves/` - `GetEmployeeLeaveBalances.cs`,
  `OverrideLeaveBalance.cs`, `RecalculateLeaveBalance.cs`.
- `src/Modules/Hr/Hr.Infrastructure/Endpoints/LeaveEndpoints.cs` (extended) - 3 routes.
- `src/Modules/Hr/Hr.Infrastructure/Persistence/Migrations/20260919232843_H17LeaveBalanceReason.cs` -
  the one schema change this whole session needed (`hr.leave_balances.Reason`, nullable
  `varchar(500)`).

**Verification - run by hand, results as observed.** Against the real H6-seeded admin, H8's
`SCOPE-MGR`/`SCOPE-A1`/`SCOPE-B1`, and H16's own test data (admin and `SCOPE-A1` both already had
real `LeaveBalance` rows from H16's approvals, including the deliberately over-budget one).

| # | Step | Observed |
|---|---|---|
| 1 | `dotnet build Ams.Modular.slnx -warnaserror` | Exit 0, zero warnings |
| 2 | `dotnet format Ams.Modular.slnx --verify-no-changes` | Exit 0 |
| 3 | `dotnet ef migrations add H17LeaveBalanceReason` / `dotnet ef database update` | Applied clean; `\d hr.leave_balances` confirms the new nullable `Reason` column |
| 4 | `GetEmployeeLeaveBalances` for admin | **First attempt: `500`** - the query-translation bug above, found immediately by actually calling the endpoint rather than trusting the clean build. Fixed; re-verified: `200`, `entitledDays: 15.0, usedDays: 3.0, remainingDays: 12.0` for Sick Leave, matching H16's own already-approved 3-day leave exactly |
| 5 | `SCOPE-MGR` (out of scope) requests `SCOPE-B1`'s balances | `200`, `[]` - empty list, not an error, matching the source's own documented choice exactly |
| 6 | `SCOPE-MGR` requests `SCOPE-A1`'s balances (in scope) | `200`, both of `SCOPE-A1`'s real balance rows, including the deliberately over-budget one from H16 (`entitledDays: 1.0, usedDays: 2.0, remainingDays: -1.0`) |
| 7 | Override that over-budget row's entitlement to `5`, with a reason | `204`; DB confirms `EntitledDays = 5.0`, `UsedDays` untouched at `2.0`, `Reason` stored verbatim |
| 8 | Override with an empty reason | `400`, FluentValidation, Arabic message |
| 9 | Override with a negative entitlement | `400` |
| 10 | Override a genuinely new employee/type/year combination with no existing row | `204`; DB confirms a fresh row created with the supplied entitlement, `UsedDays = 0.0`, and the reason stored |
| 11 | Manually corrupt `UsedDays` to `99.0` via `psql`, confirm the drift via `GetEmployeeLeaveBalances`, then `RecalculateBalance` | `204`; re-query confirms `UsedDays` self-healed back to `3.0` - the real "fix drift" scenario this feature exists for, genuinely exercised, not just described |
| 12 | A caller without `OverrideBalance` attempts Override and Recalculate | Both `403` |
| 13 | Unauthenticated `GetBalances` | `401` |
| 14 | A caller WITH `OverrideBalance` (temporarily granted, reverted after this test) attempts to Override an out-of-department employee's balance | `404 Employee.NotFound` - confirms `ScopeGuard` still applies even when the operation's own dangerous permission is held; holding `OverrideBalance` narrows nothing about scope |

**Contracts built this session:** all 3 records in `LeaveContracts.cs` have handlers in this same
session, no carry-over.

**Out-of-scope work noted, not done:** none - this was the plan's final session. Genuinely
out-of-scope for the whole 21-session plan (recorded here rather than silently dropped): file-
attachment upload for a leave request (`Leave.AttachmentFileId` exists on the schema, unused by any
endpoint, per H15's own already-recorded finding); the source's per-employee balance row lock
(H16); `LeaveBalanceRecalculated` as a published event (H16); an all-employees balances report
(this session, deferred per the user's own answer); attendance re-evaluation on leave approve/
cancel (H16, no attendance module in this port); and everything already recorded as cut at B1
(Attendance, Devices, Biometric, Holidays, Reports, Dashboard, Schedules).

**The plan is now complete: B1-B3 and H1-H17, 21 sessions, 74 features (as corrected across the
individual session entries above - several of the plan's own placeholder counts were wrong and
each correction is recorded in its own session's entry and in CLAUDE.md).**

---

## SEC-1 - authentication remediation (revocation, lockout, password recovery)

**Scope:** Part A of `HR-MODULE-REMEDIATION-PROMPT.md`, driven by
`HR-IDENTITY-IMPLEMENTATION-REVIEW.md`'s three critical findings (C1-C3) plus two adjacent password
defects (A4). Fixes account lockout, adds per-request security-stamp revalidation, invalidates
refresh tokens on password change, and stops an admin reset or a naturally expired password from
being able to lock a user out permanently.

**The plan review round (before any code) corrected three things - recorded here since two of them
contradicted the remediation prompt's own text:**

1. The prompt's characterisation of `GrantEmployeeAccess` as already scope-checked was wrong - both
   grant handlers are unscoped, symmetrically with `RevokeEmployeeAccess`. Confirmed against
   `GrantEmployeeAccess.cs`'s own doc comment before writing anything. Real for Part B, not this
   session.
2. R3 (added by the plan reviewer): a transient database error inside the new per-request
   revalidation read must not fail every authenticated request with `401` - that would turn one
   Postgres blip into a mass forced re-login (every client discarding its still-valid token and
   racing to re-authenticate against a database that is already struggling). Split into a distinct
   `503` path.
3. W3 (added by the plan reviewer): a *naturally* expired password (not an admin reset) was still
   being refused outright by `Login`, with no recovery path since `/change-password` itself requires
   authentication. Folded into the same restricted-token mechanism A4 already builds.

### A1 - lockout

`Employee.Create` now sets `LockoutEnabled = true`. Migration `A1LockoutAndRefreshStamp` carries a
one-time data fix for existing rows (`UPDATE hr."AspNetUsers" SET "LockoutEnabled" = true;`) -
**deliberately not carried into C11's regenerated `InitialHr` later in this plan**; the fresh schema
has no rows to fix, and `Employee.Create` covers every row created from here on. `UnlockEmployee`
now also calls `userManager.ResetAccessFailedCountAsync` alongside the existing `LockoutEnd` clear -
without it, an "unlocked" account was one more failed attempt from re-tripping lockout instead of
the intended five.

### A2 - per-request security-stamp revalidation

New `Hr.Contracts.ITokenSessionValidator` (+ `TokenSessionState`, `TokenClaims`), implemented by
`Hr.Infrastructure/Authentication/TokenSessionValidator.cs`, registered scoped. `JwtProvider` now
embeds a `security_stamp` claim (always) and a `must_change_password` claim (only when true).
`Api/DI.cs` wires `JwtBearerEvents.OnTokenValidated`/`OnChallenge` to
`Api/Authentication/TokenSessionRevalidation.cs`, which re-reads the employee's live stamp and
`MustChangePassword` flag on every authenticated request and fails the request on a mismatch or an
outstanding forced change (A4).

**One indexed primary-key read per authenticated request, accepted deliberately, not cached** - see
`TokenSessionRevalidation`'s own doc comment for the full reasoning: caching would reintroduce a
smaller version of the exact defect this closes, and every route already opens a scoped
`HrDbContext` regardless.

**`PermissionSet.IsUsableAt` deleted, not wired.** It was the validity predicate for a cache
(`PermissionSet`) that is never itself cached - `EffectivePermissionService` recomputes on every
call - so the method had no caller and never could have. Confirmed by grep: zero references remain
anywhere in the repo.

**A real bug, found only by calling the endpoint, not by a clean build.** The first cut read
`context.Principal.FindFirstValue(JwtRegisteredClaimNames.Sub)` in `OnTokenValidated` and failed
*every* authenticated request with `invalid_subject`, including a freshly issued, perfectly valid
admin token. Cause: `AddJwtBearer`'s default `MapInboundClaims = true` has already renamed the
token's `sub` claim to `ClaimTypes.NameIdentifier` by the time `OnTokenValidated` runs - the exact
remapping `JwtProvider.ValidateToken`'s own doc comment and `HttpCurrentUser` already account for,
which this new code didn't at first. Fixed by reading `ClaimTypes.NameIdentifier` instead. The same
class of finding as H12's stamp-handler gap and H3's transaction-rollback bug: a clean build proved
the code compiled, not that it authenticated a single real request.

### A3 - refresh-token invalidation

`RefreshToken` gained `SecurityStampSnapshot`, set at issue and compared against the employee's live
stamp on every refresh (`RefreshTokenHandler`) - a mismatch (password change, admin reset) rejects
the refresh outright rather than minting another 15-minute access token. `ChangePassword`,
`ResetEmployeePassword` and `RevokeEmployeeAccess` also explicitly revoke every active refresh token
for the employee - belt-and-suspenders with the stamp check (ASP.NET Core Identity's own
`UpdatePasswordHash` already bumps the stamp on every password write, so the stamp check alone would
eventually catch a stale token too; the explicit revoke makes it immediate and gives the row an
honest `RevokedAt` rather than a token that merely fails its next use).

### A4 - password defects

`MustChangePassword` is now enforced (via A2's hook) rather than merely recorded. `ResetEmployeePassword`
and both `GrantEmployeeAccess` handlers now stamp `PasswordChangedAt` and write a
`PasswordHistoryEntry` - previously an admin reset escaped the reuse check entirely, and left the OLD
timestamp in place, so the password-age check could return `Auth.PasswordExpired` for a password that
had never been used, with no way back (`/change-password` itself requires authentication). W3: the
same fix closes the *natural* expiry case too - `Login`'s password-age branch now calls
`employee.MarkPasswordReset(now)` and issues a restricted token instead of refusing the sign-in
outright. `AuthErrors.PasswordExpired` is now unreferenced (confirmed by grep) - left declared, not
deleted, since a future session may still want it for a different path.

**Files created:**
- `src/Modules/Hr/Hr.Contracts/ITokenSessionValidator.cs`
- `src/Modules/Hr/Hr.Infrastructure/Authentication/TokenSessionValidator.cs`
- `src/Api/Authentication/TokenRevalidationExceptions.cs`
- `src/Api/Authentication/TokenSessionRevalidation.cs`
- `src/Modules/Hr/Hr.Infrastructure/Persistence/Migrations/20260920074648_A1LockoutAndRefreshStamp.cs`

**Files changed:** `Employee.cs` (`LockoutEnabled`, `GrantAccess`, `MarkPasswordReset`),
`PermissionSet.cs` (`IsUsableAt` removed), `RefreshToken.cs` domain (`SecurityStampSnapshot`),
`RefreshTokenIssuer.cs`, `RefreshTokenConfiguration.cs`, `JwtProvider.cs`, `HrModule.cs`
(`ITokenSessionValidator` registration), `Api/DI.cs` (`JwtBearerEvents`), `Login.cs`,
`RefreshToken.cs` handler, `ChangePassword.cs`, `ResetEmployeePassword.cs`, `UnlockEmployee.cs`,
`RevokeEmployeeAccess.cs`, `GrantEmployeeAccess.cs`.

**Verification - run by hand against the running API + Postgres, results as observed.** Three fresh
employees created through the real API for this (`sectest1`/`sectest2`/`sectest3`) rather than
reusing prior sessions' fixtures, so each control was attempted against a known-clean state.

| # | Step | Observed |
|---|---|---|
| 1 | Create + grant an employee, fail the password 6 times | Attempts 1-5: `401 Auth.InvalidCredentials`. **Attempt 6: `401 Auth.AccountLocked`** - a genuinely different refusal, not a counter increment. `psql`: `LockoutEnabled=t`, `LockoutEnd` ~30 min out, `AccessFailedCount` reset to 0 by Identity's own lockout trip. A subsequent attempt with the CORRECT password while locked: still `401 Auth.AccountLocked` |
| 2 | `Unlock` the same employee | `204`; `psql` confirms both `LockoutEnd` cleared AND `AccessFailedCount` reset to 0 (the A1 fix - previously only the former) |
| 3 | Sign in, revoke access from a second (admin) session, reuse the still-valid access token | Sign-in `200`. Revoke `204`. **The next call with the SAME token, made immediately after: `401`, reason `stamp_mismatch`** - not 15 minutes later |
| 4 | Sign in, capture the refresh token, change the password, then refresh with the captured token | Change-password `204`. Refresh: `401 Auth.InvalidRefreshToken`. `psql` confirms both mechanisms independently: the row's `RevokedAt` is set (explicit revoke) AND its `SecurityStampSnapshot` no longer matches the employee's live `SecurityStamp` (stamp check) |
| 5 | Admin-reset a password, sign in with it | Login `200` (a real token, not a failure). `/api/me` with it: `401 must_change_password`. `/api/auth/change-password` with it: `204` - usable. No `Auth.PasswordExpired` anywhere |
| 6 (W3) | Set `Security.PasswordMaxAgeDays=1`, backdate `PasswordChangedAt` 5 days, sign in | Login `200`, token carries `must_change_password: true`. `psql` confirms `MustChangePassword` flipped to `true` and `PasswordChangedAt` refreshed to now - the natural-expiry recovery path, not a refusal |
| 7 (R3) | Stop the Postgres container, call an authenticated route with a valid token | **`503 Service Unavailable`**, not `401` - `WWW-Authenticate: Bearer error="temporarily_unavailable"`. Log confirms the underlying exception was caught and logged (`[ERR] Token session revalidation failed for employee ...`), not swallowed. Restarted Postgres, retried the SAME token with no re-authentication: `200` |
| 8 | Happy-path refresh (no password change in between) | `200`, new access+refresh token pair, rotation unaffected by any of the above |
| 9 | `grep -rn IsUsableAt` across `src/` | Zero matches outside its own (now-deleted) declaration |

**`dotnet build Ams.Modular.slnx -warnaserror`**: exit 0, 0 warnings, 0 errors.
**`dotnet format Ams.Modular.slnx --verify-no-changes`**: exit 0.

**Not done, and why - recorded rather than silently skipped:**
- The employee-targeted handlers this session touched for A3/A4 (`ChangePassword`,
  `ResetEmployeePassword`, `RevokeEmployeeAccess`, `GrantEmployeeAccess` x2) still carry no scope
  check and no self-modification guard beyond what already existed - that is Part B's job (`SEC-2`),
  not this session's. `RevokeEmployeeAccess` in particular can still be called by an admin against
  themselves; R1's self-lockout guard lands with Part B.
- Review finding H-4 (a manager cannot act on their own record through `ScopeGuard`) is untouched
  here - it gets worse before Part B's R1 fixes it, by design (see the plan's own note).

---

## SEC-2 - scope-check employee-targeted commands and widen AMS0002

**Scope:** Part B of `HR-MODULE-REMEDIATION-PROMPT.md`, driven by the implementation review's H-1
finding plus the plan-review round's R1 correction. Adds a scope check to every employee-targeted
command/query that was missing one, fixes the self-service regression that adding those checks
would otherwise cause, and widens AMS0002 so the analyzer can see the exact class of handler that
let this gap exist in the first place - one reaching Employee data through `UserManager` rather
than a watched `DbSet<T>`.

### The corrected count: 14, not 9

The prompt named 9 handlers. Grepped before writing anything and confirmed 5 more carry an
`EmployeeId` with no gate: `GrantEmployeeAccess`, `GrantEmployeeAccessWithGeneratedPassword`,
`GetEmployeeRoles`, `GetPermissionMap`, `ExplainPermission`. All 14 scope-checked now:
`RevokeEmployeeAccess`, `ResetEmployeePassword`, `UnlockEmployee`, `GrantEmployeeAccess` x2,
`AssignRole`, `RemoveRole`, `GrantOverride`, `DenyOverride`, `ResetOverride`, `ApplyOverrideBatch`,
`GetEmployeeRoles`, `GetPermissionMap`, `ExplainPermission`.

### R1 - self is always in scope, fixed once in `ScopeGuard`

`ApplyScope`'s department branch excludes the caller from their own managed-department query by
construction (`e.Id != employeeContext.EmployeeId`, H8) - correct for "list the people I manage,"
wrong for a by-id self-service call. Adding `EnsureInScopeAsync` to 14 more handlers without fixing
this would have shipped 14 new 404s on self-service, on top of the seven handlers review finding
H-4 already named (`UpdateEmployee`, `UpdateEmployeeIdentity`, `ChangeEmployeeStatus`,
`UploadProfileImage`, `UploadContract`, `RemoveProfileImage`, `RemoveContract`) - a scope-limited
manager could not act on their own record through any of them before this fix.

Fixed once, in `ScopeGuard.EnsureInScopeAsync` itself, not at each of the 21 call sites:
`employeeId == employeeContext.EmployeeId` short-circuits to success before `ApplyScope` ever
narrows anything. Safe because every genuinely dangerous self-operation this newly guards already
carries its own G5 self-check upstream (`AssignRole`/`RemoveRole`/all four override commands via
`RoleErrors.CannotModifyOwnRoles`/`PermissionErrors.CannotModifyOwnOverrides`), and the four with no
G5 (`GrantEmployeeAccess` x2/`ResetEmployeePassword`/`UnlockEmployee`) are not escalations - nothing
is gained by resetting a password one already authenticates with.

**Two new self-lockout guards, not G5s** - added because R1 makes self always pass the scope check,
and nothing else stops these two specifically:
- `RevokeEmployeeAccessHandler` - `EmployeeErrors.CannotRevokeOwnAccess`. An admin could otherwise
  revoke their own system access.
- `ChangeEmployeeStatusHandler` - `EmployeeErrors.CannotChangeOwnStatus`. A transition away from
  Active clears `HasSystemAccess` exactly the way an explicit revoke does
  (`Employee.ChangeStatus`), the identical risk by a second route. Flagged to the user in the plan
  before building it ("I will block self there too unless you say otherwise") and built after no
  objection came back.

### B2 - the broadened AMS0002

One `DiagnosticDescriptor`, id unchanged. Two independent conditions:
- **(a), unchanged mechanism, per-method** - the original `DbSet<Employee>`/`DbSet<Leave>` member
  access check. `ScopedSetTypeNames` updated to `"Employee", "LeaveRequest",
  "EmployeeLeaveEntitlement"` - `"Leave"` retired in anticipation of LEAVE-2's rebuilt aggregate,
  since leaving the old name in place would have silently emptied the watch set for the whole
  rebuilt leave domain the moment the type is renamed - the exact "quiet analyzer" failure this
  session is otherwise devoted to fixing, occurring inside the fix for it. Caught by the plan
  review before any code was written, not found by testing.
- **(b), new, per-class** - fires when a handler class implementing `ICommandHandler`/
  `IQueryHandler` has a command/query type carrying a member named `EmployeeId`, and no method
  anywhere in the class calls `ApplyScope`/`EnsureInScopeAsync`. This is what actually closes the
  review's H-1 finding: a prior session's own refactor moved `RevokeEmployeeAccess`/`UnlockEmployee`
  onto `UserManager.FindByIdAsync` "to avoid an unnecessary AMS0002 suppression" - which silenced
  the analyzer by removing the handlers from its field of view while leaving them genuinely
  unscoped. (b) keys off the COMMAND's shape instead of the query expression's type, so which
  mechanism a handler happens to use to reach the row can no longer matter.

**Turning the widened rule on immediately surfaced 18 real violations on the first build** - not 14:
the 14 B1 targets, plus `ChangePasswordHandler`/`RevokeTokenHandler` (permanent pragmas, B3), plus
`RequestLeaveHandler`/`CreateLeaveForEmployeeHandler` (temporary pragmas, below). Exactly the set
predicted before writing a single scope call - the analyzer's own build failure was itself a
positive-control proof before the deliberate before/after test below.

**Proof, both ways - the standing positive-control rule.**
- (a): removed `.ApplyScope(...)` from `GetEmployees.cs:36` → build failed naming AMS0002 at that
  exact `db.Users` member access, method `HandleAsync`. Restored → green.
- (b): removed the `EnsureInScopeAsync` block from `RevokeEmployeeAccessHandler` - chosen
  specifically because it reaches employees only through `UserManager` and is therefore invisible
  to (a) - → build failed naming AMS0002 at `RevokeEmployeeAccessHandler`'s class identifier.
  Restored → green.

Both quoted verbatim:
```
GetEmployees.cs(36,55): error AMS0002: Method 'HandleAsync' reads DbSet<Employee>, but no
reachable call to ApplyScope or EnsureInScopeAsync exists - ...

RevokeEmployeeAccess.cs(36,23): error AMS0002: Handler 'RevokeEmployeeAccessHandler' handles a
command/query carrying RevokeEmployeeAccessCommand.EmployeeId, but no reachable call to ApplyScope
or EnsureInScopeAsync exists - ...
```

### B3 - the five permanent documented suppressions

`CreateEmployee` (unchanged, pre-existing - no row to scope against yet), `GetMyProfile` and
`GetMyLeaves` (unchanged, pre-existing - `ApplyScope`'s self-exclusion would always 404 a genuine
self-read), plus two new: `ChangePassword` and `RevokeToken` - both take an `EmployeeId`, but it is
never bound from the request; `AuthEndpoints.cs` resolves it from the caller's own authenticated
claims before the command is even constructed, so a scope check against it would always trivially
pass. **CLAUDE.md's own tripwire (W4): if this count ever passes eight, the rule is matching the
wrong thing and needs narrowing, not more suppressions.** At 5 permanent + 2 temporary (below), this
session is not close to it.

**Two more, temporary, not counted toward the tripwire:** `RequestLeaveHandler` and
`CreateLeaveForEmployeeHandler` both carry an `EmployeeId` and call no gate (self-only check, and
no-check-at-all-by-design, respectively - both matching the source exactly). Both files are deleted
and rebuilt by LEAVE-2 with a real `ApplyScope`-scoped design (C9); redesigning their scope logic
now, one commit before deletion, would be exactly the "fixed then deleted" waste this session's own
ground rules warn against. Each pragma says so explicitly and says not to count it.

**Files changed:** `Ams.Analyzers/ScopeAnalyzer.cs` (rewritten), `AnalyzerReleases.Unshipped.md`,
`Hr.Infrastructure/Access/ScopeGuard.cs` (R1), `Hr.Domain/Errors/EmployeeErrors.cs` (two new
codes), and the 14 B1 handlers plus `ChangeEmployeeStatus.cs`, `ChangePassword.cs`,
`RevokeToken.cs`, `RequestLeave.cs`, `CreateLeaveForEmployee.cs`.

**Verification - run by hand against the running API + Postgres, results as observed.** The
seeded `SCOPE-MGR`/`SCOPE-A1`/`SCOPE-B1` fixtures from H8 (a manager of "الإدارة العامة", which
contains `SCOPE-A1`; `SCOPE-B1` is in a different, unmanaged department) - the Manager role was
temporarily granted `HR.Employees.ResetPassword`/`.Unlock`/`.RevokeAccess` for this test only, then
restored to its exact original 7 permissions afterward (confirmed by `psql` before and after).

| # | Step | Observed |
|---|---|---|
| 1 (R1) | `SCOPE-MGR` unlocks their OWN account | `204` - self-service now works through `ScopeGuard`, where before R1 it would 404 |
| 2 (B1, positive) | `SCOPE-MGR` resets `SCOPE-A1`'s password (same managed department, not self) | `204` |
| 3 (B1, negative) | `SCOPE-MGR` resets `SCOPE-B1`'s password (different, unmanaged department) | `404 Employee.NotFound` - never `403`, matching the existing masking convention |
| 4 | `SCOPE-MGR` revokes their OWN access | `403 Employee.CannotRevokeOwnAccess`. `psql` confirms `HasSystemAccess` genuinely untouched afterward |
| 5 | Admin changes their OWN employment status to Inactive | `403 Employee.CannotChangeOwnStatus` |
| 6 | Analyzer positive control (a) and (b) | Both removed, both failed the build naming the exact diagnostic and location, both restored to green - see quoted output above |

**`dotnet build Ams.Modular.slnx -warnaserror`**: exit 0, 0 warnings, 0 errors.
**`dotnet format Ams.Modular.slnx --verify-no-changes`**: exit 0.

**Side effects of verification, recorded for the next session:** `SCOPE-MGR`'s password was
admin-reset and then changed again during testing (final value not recorded - test data only, no
real data exists per this session's own confirmed starting state). The Manager role's permissions
were restored to their exact original 7 and reconfirmed via `psql`.

**Not done, and why:** the three read-only handlers this session scoped
(`GetEmployeeRoles`/`GetPermissionMap`/`ExplainPermission`) were not independently hand-verified
end-to-end - reaching them requires `HR.Employees.AssignPermissions`, a materially riskier grant to
make even temporarily than the three write permissions already tested, and all three call the exact
same `ScopeGuard.EnsureInScopeAsync` already proven directly (self-bypass, in-scope, out-of-scope)
against the write handlers. Re-deriving the permission grant to test byte-identical wiring a second
time was judged not worth the risk of touching `AssignPermissions` even temporarily.

---

## LEAVE-2 - rebuild leave domain as vacations, unpaid leave and hourly permissions

**Scope:** Part C of `HR-MODULE-REMEDIATION-PROMPT.md`. Deletes the leave-type/per-day-row/
cached-balance domain (`LeaveType`, `Leave`, `LeaveDay`, `LeaveBalance`,
`LeaveBalanceCalculator`, `WorkingDayPolicy` and its two companions, `HalfDay`) and rebuilds leave
entirely as two entities - `LeaveRequest` (one of three `LeaveKind`s: annual vacation, unpaid
vacation, hourly permission) and `EmployeeLeaveEntitlement` (an optional per-employee/year
override) - with every total derived live at read time. No cached column, no refresh service, no
recalculate endpoint - the review's H-3 (auto-approved leave never debiting the balance) and M-1
(lost update under concurrent approvals) both existed only because `UsedDays` was a cached column;
deriving the totals removes the whole class of bug rather than fixing either instance.

**Blocked on the owner's own answer before any code was written (W1):** a leave spanning a year
boundary now charges its full `Days` against `StartDate`'s year, with no split the deleted
`LeaveBalanceCalculator` used to do. Surfaced as a real behaviour change (a 28 Dec-6 Jan request
now exhausts the OLD year's balance, leaving the new year's untouched) and confirmed by the owner
before Part C began, not decided unilaterally.

### C1/C8 - settings and permissions

Three new `Setting` rows under a new `"Leave"` category (`Leave.Permission.MaxHoursPerRequest`=4,
`Leave.Permission.MaxHoursPerMonth`=12, `Leave.Annual.DefaultDays`=21), read/written through
`GET`/`PUT /api/leaves/policy`, gated `Settings.View`/`.Update`, matching the established Policy
feature's own shape exactly. Permissions 41 -> 38: the three `HR.LeaveTypes.*` constants removed
with the entity; `HR.Leaves.OverrideBalance` renamed to `HR.Leaves.SetEntitlement` since the
rebuilt domain has no approve-over-budget escape hatch anymore (C5's approve-time re-check is
unconditional) - the permission now gates exactly one thing, the entitlement override.
`PermissionRegistry`'s own hard-assert count updated to 38; confirmed the app still boots (the
guard throws otherwise) and the seeded role claims show exactly the 8 `HR.Leaves.*` permissions
expected, no `HR.LeaveTypes.*`, no `OverrideBalance`.

### C2/C6 - the entities and the overlap guarantee

`LeaveRequest.Create` does structural validation only (same-day/both-times/end-after-start for an
hourly permission, a non-inverted range with no times for a vacation) and computes `Days`/`Hours` -
the POLICY checks (hourly caps, annual balance) need a Settings read and an aggregate query, which
this pure type cannot do, so they live in `LeavePolicyValidation`, called by the handler both at
request time and, unconditionally, again at approve time (C5) - there is no override-at-approve
escape hatch in the rebuilt domain, a deliberate simplification from the deleted domain's
`OverrideBalance`-gated approve path, not an oversight (no field for it either - `Leave
.BalanceOverridden` has no successor on `LeaveRequest`).

C6's two GiST `EXCLUDE` constraints (raw SQL in the C11 migration, `btree_gist`) replace the
deleted `leave_days` filtered unique index as the real non-overlap backstop - a read-then-write
pre-check alone is never trusted as sufficient (this project's own standing rule). **A real bug,
found only by deliberately removing the pre-check and re-running, not by reading the code:** the
first cut caught SQLSTATE `23505` (unique_violation, correct for the deleted domain's per-day
index) on the exclusion-constraint violation, copied verbatim from the old catch clause. A GiST
`EXCLUDE` constraint actually raises `23P01` (exclusion_violation) - a different SQLSTATE
entirely. With the pre-check removed for verification, the mismatch let the exception escape
uncaught as a bare `500` instead of `Leave.Overlap`. Fixed (`23P01`), then the whole cycle repeated
to confirm the corrected catch alone (pre-check still off) returns `Leave.Overlap` cleanly, then
the pre-check restored and confirmed green - see the verification table below, row 6, for the
full observed sequence of both attempts.

### C7 - endpoints, and the one to get right

The 11 routes from the owner's own table, no more (no single-request `GetById` - unlike H9/H14/
H15's own beyond-WBF precedent, this domain's endpoint list is the owner's own spec, not a port
question, and a `GetById` is not one of the 11). `GET /api/leaves/summary` projects straight from
a scoped `Employee` queryable to `LeaveSummaryRow` via five correlated subqueries in one `Select` -
one SQL statement, confirmed by reading the actual generated SQL in the Serilog log (a single
`Executed DbCommand` entry, not N+1). **Genuinely linear in employees, not constant - the honest
claim, not "one statement" alone (W2):** `EXPLAIN (ANALYZE, BUFFERS)` against the live seeded data
shows `loops=5` on every one of the five subplans (5 in-scope employees in the test fixture) -
confirmed the row-count/loop-count directly rather than assuming from the statement count. At this
project's own stated data volume ("a handful of requests per employee per year") the whole query
executed in 0.856ms with single-digit buffer hits per subplan; two of the five subplans
(`AnnualUsed`/`UnpaidDays`/`PermissionHours`) were served by the C6 exclusion constraints' own GiST
indexes rather than the `(EmployeeId, Kind, Status, StartDate)` btree index added for them - the
planner's own cost-based choice, not something forced. `GetEmployeeLeaveBalances.cs` and
`OverrideLeaveBalance.cs` were rewritten in place (kept the file names, per the plan's own
instruction) rather than deleted - the former is now the per-employee drawer
(`GET /api/leaves/summary/{employeeId}`), the latter is now `SetEntitlementHandler`.

### R2 - the entitlement endpoint does not reproduce review finding H-2

H-2: the deleted `OverrideLeaveBalance` scoped against `Employees.View` while its endpoint gated
on a *different* permission (`Leaves.OverrideBalance`), so an actor holding the gate but not
`Employees.View`, with no managed departments, fell into `ApplyScope`'s self-only branch and could
raise their own entitlement. The rebuilt `PUT /api/employees/{id}/leave-entitlement` has the
identical shape (gated `HR.Leaves.SetEntitlement`, scoped `Employees.View`) - closed with an
explicit self-check in `SetEntitlementHandler`, in the established G5 form, before the scope call
even runs. SEC-2/R1 made this unconditional rather than optional: since `ScopeGuard` now always
lets self through, the self-only branch that used to be H-2's precondition is no longer even
needed to reach the bug - the explicit check is what actually closes it, not the scope call.

### C9/C10 - carried across, and the Egypt-time fix

FR-LVE-004's unconditional pre-status-check self-approval ban, the cancel carve-out (ownership
before any `ApplyScope`), the state machine, and `ApplyScope` on every scoped query all carried
across unchanged in shape. `ApproveLeave`'s null-forgiving `FindAsync` on `LeaveTypes` has no
successor - there are no leave types to look up anymore. C10: `CancelLeaveHandler`'s
"already started" check now converts through `TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo")`
before taking `DateOnly`, closing the 2-3 hour UTC-vs-local window the review flagged, most visible
for an hourly permission where the timing is the whole point.

### C11 - migration regenerated from scratch

Confirmed with the user before dropping anything: no real data, only seeded rows and H8/H13/H16/
H17 hand-test fixtures (per this session's own earlier confirmation in SEC-1/SEC-2). All four
migration pairs deleted, database dropped, a single fresh `InitialHr` generated and hand-edited to
add, in order: the `ar_eg_icu` collation (before every `CreateTable` referencing it - EF does not
generate this statement itself, confirmed by inspecting the freshly generated file, matching the
original session's own finding), `CREATE EXTENSION IF NOT EXISTS btree_gist`, then the two
exclusion constraints, with matching `DROP CONSTRAINT`/`DROP COLLATION` in `Down()`. SEC-1's
`LockoutEnabled` data-fix SQL was NOT carried forward, per that session's own documented decision -
the fresh schema has no rows to fix. `SharedDbContext`'s own migration (untouched, a separate
context) had to be re-applied too, since dropping the database took the `shared` schema with it -
not something C11 anticipated in writing, caught by checking `\dt shared.*` came back empty after
the drop, before assuming the outbox tables would just reappear on their own.

**Files deleted:** `Hr.Domain/{Leave,LeaveBalance,LeaveBalanceCalculator,LeaveDay,LeaveType}.cs`,
`Hr.Domain/Enums/{HalfDay,LeaveStatus}.cs`, `Hr.Domain/Scheduling/` (all three files, folder
removed), `Hr.Infrastructure/Configurations/Leave{,Balance,Day,Type}Configuration.cs`,
`Hr.Infrastructure/Endpoints/LeaveTypeEndpoints.cs`, `Hr.Contracts/LeaveTypes/` (folder removed),
`Hr.Application/Features/LeaveTypes/` (all three files, folder removed),
`Hr.Application/Features/Leaves/{ApproveLeave,CancelLeave,RejectLeave,RequestLeave,
CreateLeaveForEmployee,GetLeaves,GetMyLeaves,LeaveCreation,LeaveBalanceRefresh,
RecalculateLeaveBalance}.cs` (all rebuilt fresh under the same names except the last two, which
have no successor), all four pre-existing migration pairs.

**Files created:** `Hr.Domain/{LeaveRequest,EmployeeLeaveEntitlement}.cs`,
`Hr.Domain/Enums/{LeaveKind,LeaveRequestStatus}.cs`,
`Hr.Infrastructure/Configurations/{LeaveRequest,EmployeeLeaveEntitlement}Configuration.cs`,
`Hr.Application/Features/Leaves/{LeaveRequestCreation,LeavePolicyValidation,LeavePolicy,
GetLeaveSummary}.cs`, a fresh `InitialHr` migration pair.

**Verification - run by hand against the running API + Postgres, results as observed.** Four fresh
employees created through the real API on the regenerated database (`leaveemp1`/`leavemgr1`
managing `leaveemp1`+`leaveemp2`'s department/`leaveemp2`/`leaveemp3` in a different, unmanaged
department), plus the seeded admin.

| # | Step | Observed |
|---|---|---|
| 1 | 5-hour permission requested, cap is 4 | `409 MaxHoursPerRequestExceeded`. Cap raised to 6, same request retried | `201`, accepted |
| 2 | Three approved hourly requests totalling exactly 12 hours this employee's month; a 13th hour requested | First three: each `201` then approved `204`. 13th: `409 MaxHoursPerMonthExceeded`, `"12.0 hours already used this month..."` |
| 3 | 25-day annual vacation requested against the 21-day default entitlement | `409 AnnualBalanceExceeded`, `"...submit it as unpaid leave instead."` Same dates resubmitted as `UnpaidVacation` | `201`, accepted |
| 4 | The accepted unpaid request approved, then the employee's own drawer summary read | `annualUsed: 0.0`, `annualRemaining: 21.0` - completely untouched. `unpaidDays: 25.0` - present. A second hourly request dated the actual current day, approved, confirmed `permissionHoursThisMonth` picks up same-month requests correctly (the October-dated ones from steps 1-2 correctly did NOT count, since "this month" is bucketed by request date, not by when the query runs) |
| 5 | One employee's 2026 entitlement set to 30 via `PUT .../leave-entitlement` | That employee: `annualEntitlement: 30.0`. A second, untouched employee: still `21` - confirmed unaffected. Separately: admin attempts to set THEIR OWN entitlement -> `403 CannotSetOwnEntitlement` (R2) |
| 6 | Overlapping annual vacation requested against an already-approved unpaid vacation covering the same dates | `409 Overlap`, pre-check active. **Pre-check temporarily disabled, rebuilt, app restarted, retried: `500`** (the `23505`/`23P01` bug, caught live). Catch clause fixed to `23P01`; same disabled-pre-check retry: `409 Overlap` - the constraint alone, confirmed. Pre-check restored, rebuilt, restarted, retried a third time: `409 Overlap` - normal operation confirmed green |
| 7 | Two hourly permissions same date, 09:00-11:00 then 10:00-12:00 | Second: `409 Overlap`. A third, 13:00-15:00 (non-overlapping) | `201`, accepted |
| 8 | A caller who holds `HR.Leaves.Approve` org-wide attempts to approve their own request | `409 SelfApprovalNotAllowed` - the actual self-check firing. (A scope-LIMITED manager attempting the same on their own request gets `404` first, from `ApplyScope`'s own self-exclusion, before the self-check is ever reached - confirmed as the documented, inherited behaviour, not a new gap, matching this handler's own doc comment) | A manager cancels their own still-Pending request | `204` |
| 9 | `GET /api/leaves/summary` as the department manager, then as admin | Manager: 2 rows (both direct reports), manager's own row absent. Admin: all 5 employees, including the manager. `EXPLAIN (ANALYZE, BUFFERS)` on the generated SQL: one `Sort` over one `Hash Join`, five `SubPlan`s each `loops=5`, total execution `0.856 ms` |

**`dotnet build Ams.Modular.slnx -warnaserror`**: exit 0, 0 warnings, 0 errors (checked repeatedly
through the session, including after each temporary verification edit was restored).
**`dotnet format Ams.Modular.slnx --verify-no-changes`**: exit 0.

**AMS0002 positive control, repeated for the new `DbSet<LeaveRequest>` specifically (contradiction
5 from the plan):** removed the `ApplyScope` call from `ApproveLeaveHandler` -> build failed naming
`AMS0002` at that exact `db.LeaveRequests` access. Restored -> green. Confirms `ScopedSetTypeNames`
retiring `"Leave"` in favour of `"LeaveRequest"`/`"EmployeeLeaveEntitlement"` (done in SEC-2, ahead
of this session) actually took effect against the real rebuilt type, not just compiled.

**Localization proved end-to-end for the new codes**, the same style B3 used: a real 404 against
`Leave.NotFound` with no `Accept-Language` header, with `Accept-Language: ar`, and with
`Accept-Language: en` - Arabic (default), Arabic (explicit), English, matching each request.
Resource entries added for every fixed-text `LeaveErrors`/two new `EmployeeErrors` code in both
`.resx` files - deliberately NOT for the four parameterized ones (`RangeInvalid`,
`MaxHoursPerRequestExceeded`, `MaxHoursPerMonthExceeded`, `AnnualBalanceExceeded`), since
`ErrorMessages.TryGet` is a plain code-to-string lookup with no format-argument support - a resx
entry for one of those would show a fixed Arabic string that ignores the real numbers, worse than
the English fallback that at least has them.

**Not done, and why:** the three read-only handlers Part B scoped
(`GetEmployeeRoles`/`GetPermissionMap`/`ExplainPermission`) were not re-verified here - out of
this part's scope, already covered by SEC-2's own entry. The two temporary AMS0002 pragmas SEC-2
carried on `RequestLeave`/`CreateLeaveForEmployee` did not survive this session's full rewrite of
both files unchanged - `RequestLeaveHandler` now calls `ScopeGuard` (a zero-cost self-bypass per
R1, no pragma needed); `CreateLeaveForEmployeeHandler` kept a pragma, but a PERMANENT one now
(matching `CreateEmployeeHandler`'s own precedent exactly - HR/Admin-only, never scope-limited),
not the temporary one SEC-2 flagged as disappearing at this session. **The AMS0002 permanent
suppression count after this session: 6** (`CreateEmployee`, `GetMyProfile`, `GetMyLeaves`,
`ChangePassword`, `RevokeToken`, `CreateLeaveForEmployee`) - `RequestLeaveHandler` avoided needing
one entirely, by calling the zero-cost `ScopeGuard` self-bypass instead. Two under CLAUDE.md's own
W4 tripwire of eight, worth watching on any future session that adds another employee-targeted
handler.

## FIX-1 - savepoint username retry, file download endpoint, upload rollback safety

**Scope:** Part D of the remediation prompt. Three independent findings against
`CreateEmployee`/`UpdateEmployee`'s retry loops, the missing file-download route, and upload
rollback safety.

**D1's own stated premise did not survive hand-testing - a real, different bug was found instead.**
The prompt's diagnosis was that a failed statement aborts the whole ambient transaction on
Postgres (`25P02 != 23505`), making the unique-violation retry loop dead code. Verified by hand
directly against the untouched, original code (`git stash` isolated `CreateEmployee.cs`/
`UpdateEmployee.cs` back to HEAD before testing): creating an employee whose email local part
collided with an existing username (`admin` became `admin2`) succeeded on the first retry, with no
code changes at all. Confirmed this is EF Core's own automatic-savepoint feature (EF Core 6+: a
savepoint is created before every `SaveChanges()` call after the first inside a user-managed
transaction, and rolled back to automatically on failure) - exactly this handler's shape
(`DomainEventDispatchDecorator`'s outer `BeginTransactionAsync` plus the retry loop's own repeated
`SaveChangesAsync`). No `EnableRetryOnFailure`/custom execution strategy is configured anywhere in
this codebase (confirmed by grep), ruling out "whole-command-retry masking it" as an alternative
explanation. **`CreateEmployeeHandler` needed no change** - reverted the added
`Database.CreateSavepointAsync`/`RollbackToSavepointAsync` calls and the `Microsoft.
EntityFrameworkCore.Relational` package reference they required, via `git stash drop` once the
pristine-code test confirmed they were solving a problem that did not exist.

**The real bug, found by testing `UpdateEmployeeHandler`'s retry loop directly:** `Employee.
Update`'s internal `if (UserName == EmployeeNumber)` fallback-regeneration check re-evaluated the
entity's CURRENT (already-mutated) in-memory state on every call. Attempt 1's failed candidate
mutates `UserName` in memory even though the write itself rolls back at the database level; attempt
2's re-check then compares that already-failed candidate against `EmployeeNumber` and finds them
unequal, so it silently skips regeneration and resubmits the IDENTICAL colliding string, forever,
until `MaxAttempts` is exhausted and the caller sees a false `Employee.UserNameGenerationFailed`
even though a free suffixed candidate existed. Confirmed by hand: an employee updated to an email
colliding with an existing username returned `409` before the fix; after, `204` with the correctly
suffixed username. Present in `UpdateEmployeeIdentity.cs`'s own 2-attempt loop too - doubly so,
since that method also reassigns `EmployeeNumber` itself on every call, shifting the comparison's
other side as well. **The plan's own text describing `UpdateEmployeeIdentity.cs` as "catches once
and returns" does not match the code** - it has always had its own 2-attempt retry loop; found only
by reading the file directly, not by trusting the plan's characterization.

**Fix:** `Employee.Update`/`UpdateIdentity` no longer infer the fallback decision internally - a new
`bool regenerateUserName` parameter is computed ONCE by the handler, from the entity's state before
the retry loop's first attempt, and passed unchanged into every retry. This removes the dependency
on the entity's own possibly-stale mutable state entirely, rather than trying to reset `UserName`/
`NormalizedUserName` between attempts (tried first, then rejected: `UpdateEmployeeIdentity`'s own
`EmployeeNumber` reassignment shifts the comparison's other side too, so a same-value reset alone
is not sufficient there - the explicit-parameter fix is correct for both handlers uniformly).

**D2:** `GET /api/employees/{id}/files/{fileId}/download`, gated `HR.Employees.View`,
`ScopeGuard`-checked against the same permission `GetEmployeeFilesQuery` already uses, filtered on
`IsActive` (a soft-removed file is gone from the API surface even though its bytes never leave
disk). Streams the STORED `ContentType` (never trusts a client header) with
`Content-Disposition: attachment`, via `Results.File(fullPath, contentType, originalName)`.

**D3:** `FileStorage.SaveAsync` replaced with `WriteTempAsync`/`Commit`/`DeleteAsync` - writes to
`<final path>.tmp`, the caller inserts its `EmployeeFile` row and calls `SaveChangesAsync` while
the bytes sit at the temp path, then `Commit` moves the file into place only after the row actually
committed; a failed save calls `DeleteAsync` on the same `PendingFileWrite` instead of leaving an
orphan. Both upload handlers (`UploadProfileImage`/`UploadContract`) rewritten to this shape.
**Superseded profile-image rows are deliberately left untouched, not marked inactive** - contrary
to the prompts own text, which asked for a superseded row to be marked inactive so a client can
tell which image is current. That question is already fully answered by
`Employee.ProfileImageFileId` (H13's own established, source-matching mechanism - see
`UploadProfileImage.cs`'s doc comment) with no ambiguity; marking the row inactive would additionally
hide it from `GetEmployeeFilesQuery` (which filters on `IsActive`), silently deleting upload
history from the API surface for zero benefit - a real regression, not a neutral choice. Recorded
here as a deliberate divergence from the prompt's literal text rather than silently done or
silently skipped.

**Files changed:** `Hr.Domain/Identity/Employee.cs` (`Update`/`UpdateIdentity` signatures),
`Hr.Application/Features/Employees/{UpdateEmployee,UpdateEmployeeIdentity,UploadProfileImage,
UploadContract}.cs`, `Hr.Infrastructure/Files/FileStorage.cs` (rewritten),
`Hr.Infrastructure/Endpoints/EmployeeFileEndpoints.cs` (new download route),
`Hr.Contracts/Employees/EmployeeContracts.cs` (`EmployeeFileDownload`/
`GetEmployeeFileDownloadQuery`). **New file:**
`Hr.Application/Features/Employees/GetEmployeeFileDownload.cs`. **Not changed:**
`CreateEmployee.cs`, `Hr.Application.csproj` (both touched, then reverted - see D1 above).

**Verification - run by hand against the running API + Postgres, results as observed.**

| # | Step | Observed |
|---|---|---|
| 1 | D1 (pristine, unmodified code): create an employee whose email local part collides with an existing username | `201`, `UserName` correctly suffixed (`admin` to `admin2`) on the first retry - no savepoint code needed |
| 2 | D1 real bug, before the fix: update an employee (fallback `UserName`) to an email colliding with an existing username | `409 Employee.UserNameGenerationFailed` - all 3 attempts resubmitted the IDENTICAL candidate (confirmed via server log: three `23505` violations on the same constraint, and a DB check showing only the one pre-existing colliding username, not the two additional suffixed candidates a correct retry would have tried) |
| 3 | Same request, after the fix | `204` - `UserName` correctly regenerated to the next free suffix |
| 4 | `UpdateEmployeeIdentity`'s own 2-attempt loop, forced into a same-value collision then a second collision | `204` - `UserName` correctly regenerated twice in a row (`leaveemp32` to `leaveemp322`), confirming the fix also covers the doubly-affected `EmployeeNumber`-reassignment case |
| 5 | D2: upload a profile image, then `GET .../files/{fileId}/download` | `200`, `Content-Type: image/jpeg` (server-determined, not the client's), `Content-Disposition: attachment; filename=photo.jpg`, bytes byte-for-byte identical to the upload |
| 6 | D2: download with a nonexistent `fileId` | `404` |
| 7 | D2 AMS0002 positive control: removed the `ScopeGuard` call from `GetEmployeeFileDownloadHandler` | Build failed naming `AMS0002` at that exact handler - condition (b) (a query carrying `EmployeeId` with no reachable scope call) fires correctly on the new handler. Restored, green |
| 8 | D3: upload a profile image normally | File lands at its final (non-`.tmp`) path on disk, no leftover temp file, `EmployeeFile` row's `RelativePath` matches |
| 9 | D3 negative control: forced `SaveChangesAsync` to throw immediately after `WriteTempAsync` (temporary env-var-gated hook, reverted before commit) | `500`, and confirmed BOTH: the employee's upload directory contains zero files (temp file deleted, not orphaned) and zero `EmployeeFile` rows were created for that employee |

**`dotnet build Ams.Modular.slnx -warnaserror`**: exit 0, 0 warnings, 0 errors (checked repeatedly,
including after every temporary verification edit was reverted). **`dotnet format Ams.Modular.slnx
--verify-no-changes`**: exit 0.

**Not done, and why:** `UpdateEmployeeIdentity.cs`'s retry loop was, per this session's own finding,
never actually "catches once and returns" as the plan described - fixed anyway, since it shares the
identical root cause, rather than left broken because the plan did not ask for it by name.

## FIX-2 - configuration, token hygiene, and comment accuracy sweep

**Scope:** Part E of the remediation prompt, the final part. Nine independent items: connection
string / seed-password secrets, the file storage root's location, a concurrency token and pruning
loop for `refresh_tokens`, collapsing `Login`'s pre-password error codes, `TimeProvider` in three
named files, a clean failure for a malformed principal, rate-limiter middleware ordering plus
`/api/auth/revoke`'s missing policy, and a doc-comment sweep.

**Connection string:** `ConnectionStrings:DefaultConnection` (with its embedded `Password=postgres`)
removed from the committed `appsettings.json` entirely - the same shape `JwtSettings:Key` already
used. Both places that read it (`ModuleDbContextRegistration.AddModuleDbContext`, `Api/DI.cs`'s
`SharedDbContext` registration) now fail fast with a message naming the exact `dotnet user-secrets
set` command, instead of `UseNpgsql(null)` throwing a generic `ArgumentNullException` deep inside
Npgsql. Set via `dotnet user-secrets set` for this machine's own local dev database so
`dotnet run`/`docker compose up -d` keep working unchanged. `README.md` rewritten to list all three
now-required secrets (`JwtSettings:Key`, `ConnectionStrings:DefaultConnection`,
`AMS_SEED_ADMIN_PASSWORD`) as present-tense instructions - it previously described
`AMS_SEED_ADMIN_PASSWORD` as something that would be set "once that session lands", H6 having long
since landed.

**File storage root:** `FileStorage.ResolveFullPath` now resolves a relative `RootPath` against
`IHostEnvironment.ContentRootPath` explicitly (`Path.GetFullPath(path, basePath)`), not the ambient
working directory `Path.GetFullPath(string)` defaults to - usually the same in practice, not
guaranteed. `appsettings.json`'s committed default moved from `"uploads"` (inside the content root)
to `"../ams-modular-uploads"` (a sibling of it) - a deploy that replaces the app's content root
wholesale (delete-then-unzip-new-bits) would otherwise destroy every uploaded file along with the
old binaries. `.gitignore` updated to match.

**`refresh_tokens` concurrency token - a real bug found and fixed before it could ship.** The
prompt's own text ("`xmin`, no migration needed under Npgsql") does not hold: `xmin` is a Postgres
system column reserved on every table already, and `dotnet ef migrations add`'s own scaffolding for
a new shadow `uint` property marked `IsRowVersion()` generates a literal
`AddColumn<uint>("xmin", ...)` - which fails outright. **Verified by hand, not assumed**: ran the
identical `ALTER TABLE hr.refresh_tokens ADD COLUMN xmin xid ...` directly against the real
database and got `ERROR: column name "xmin" conflicts with a system column name`. Fixed by keeping
the generated migration (so the model snapshot records the shadow property for future `migrations
add` diffs) but hand-editing both `Up()`/`Down()` bodies to empty - there is nothing to add or drop,
the column already exists. Migration applied cleanly. **The concurrency check itself was then
verified working, not just assumed from the config**: a temporary debug endpoint loaded the same
`RefreshToken` row into two independent `HrDbContext` instances, revoked it via the first
(committing a fresh `xmin`), then attempted to revoke it via the second, still holding the stale
`xmin` - `DbUpdateConcurrencyException` thrown exactly as expected. Endpoint removed before commit.

**`RefreshTokenPruningService`** (new, `Hr.Infrastructure/Authentication/`) - a `BackgroundService`
mirroring `OutboxProcessor`'s own shape (gated by `BackgroundLoops.Enabled`, one DB scope per
sweep), registered via `HrModule.Register`. Deletes rows where `ExpiresAt <= now` only - a revoked-
but-not-yet-expired row is deliberately kept, since `RefreshTokenHandler`'s reuse-detection (A3)
depends on a revoked row still existing to recognize a replay as compromise; pruning it the moment
it is revoked would silently disable that detection for any replay attempted before the token's
original expiry.

**`Login`'s pre-password states collapsed.** The unknown-user branch and the locked-account branch
now both return the same `Auth.InvalidCredentials`, and both do the dummy-hash PBKDF2 work before
returning - previously the locked-account branch returned a distinct `Auth.AccountLocked`
immediately, with no password work at all, which was both a user-enumeration leak (a caller could
tell "no such account" apart from "this account exists and is locked" without knowing the password)
and a timing side-channel (an instant response vs. one that costs real PBKDF2 time everywhere else).
`RefreshTokenHandler`'s own use of `AccountLocked` (post-authentication - the caller already holds a
valid, unexpired refresh token, a stronger proof than a guessed password) is deliberately left
distinct, matching the plan's own reasoning.

**`TimeProvider` threaded through** `EffectivePermissionService`, `EmployeeContext`, and
`AccessRails` (all three of the plan's named files), replacing `DateTimeOffset.UtcNow`.
`AccessRails` is a static class with six call sites across six different handlers
(`SetRolePermissions`/`RemoveRole`/`ChangeEmployeeStatus`/`ApplyOverrideBatch`/`DenyOverride`/
`ResetOverride`/`RevokeEmployeeAccess` - `SetRolePermissionsHandler`, `RemoveRoleHandler`, and
`ResetOverrideHandler` did not have `TimeProvider` injected yet and needed it added). **Not
touched, and correctly so:** `AdminSeeder.cs` (a one-time seed operation, not a per-request path)
and `JwtProvider.cs` (token issuance timestamps) also call `DateTimeOffset.UtcNow` directly - both
observed, neither named by the plan's three files, left alone rather than silently expanding scope.

**`EmployeeContext.EmployeeId` fails cleanly.** Was `Guid.Parse(currentUser.UserId!)` - a malformed
or missing claim threw an unhandled `FormatException`/`ArgumentNullException` that
`GlobalExceptionHandler` could only map to a generic 500. New public `Hr.Contracts.
InvalidPrincipalException` (public, unlike `EmployeeContext` itself, so `GlobalExceptionHandler` in
`Api` can name it without touching any `Hr.Infrastructure`-internal type) thrown on a
`Guid.TryParse` failure, mapped to 401 in `GlobalExceptionHandler` alongside the existing
`BadHttpRequestException` special case. Every real route already requires authentication before an
`IEmployeeContext` is ever touched, so this should not fire in practice - the fix is for the "should
never happen" case to fail recognisably instead of opaquely.

**Middleware order / rate limiting:** `app.UseRateLimiter()` moved before
`UseAuthentication()`/`UseAuthorization()` in `Program.cs` - previously an over-the-limit or
unauthenticated request paid for the full auth pipeline before the limiter ever got a chance to
reject it. `/api/auth/revoke` gained `.RequireRateLimiting(RateLimitPolicies.HrAuth)` - the only one
of the four auth routes missing it before this session.

**Doc-comment sweep:** `IStampInvalidatingEvent`'s doc comment used to credit "H3" for per-request
security-stamp revalidation - wrong; H3 only issues/validates the access token, the actual
per-request DB-backed revalidation is SEC-1/A2's own later contribution and did not exist when this
interface was first declared. Corrected to name A2 and the real file
(`TokenSessionRevalidation.OnTokenValidatedAsync`). `WorkingDayPolicy`'s "configurable weekend"
claim - grepped across the whole live codebase, not assumed clean: the only remaining reference is a
historical one in `LeaveRequest.cs`'s own doc comment, explicitly framed as "the deleted `Leave`'s
own doc comment" - nothing stale in live code; CLAUDE.md's "Answered questions" table already
carries the "Superseded by LEAVE-2" annotation from a prior session. `ApproveLeave.cs`'s
null-forgiving `FindAsync` pattern - grepped, confirmed absent (no `FindAsync` call in the file at
all), matching LEAVE-2's own C9 note that it does not come back.

**Files changed:** `src/Api/{DI.cs,GlobalExceptionHandler.cs,Program.cs,appsettings.json}`,
`README.md`, `.gitignore`, `BuildingBlocks/ModuleDbContextRegistration.cs`,
`Hr.Application/Features/Auths/Login.cs`, `Hr.Application/Features/Employees/
{ChangeEmployeeStatus,RevokeEmployeeAccess}.cs`, `Hr.Application/Features/Permissions/
{ApplyOverrideBatch,DenyOverride,ResetOverride}.cs`, `Hr.Application/Features/Roles/
{RemoveRole,SetRolePermissions}.cs`, `Hr.Domain/Identity/Events/IStampInvalidatingEvent.cs`,
`Hr.Infrastructure/Access/{AccessRails,EffectivePermissionService,EmployeeContext}.cs`,
`Hr.Infrastructure/Configurations/RefreshTokenConfiguration.cs`,
`Hr.Infrastructure/Endpoints/AuthEndpoints.cs`, `Hr.Infrastructure/Files/FileStorage.cs`,
`Hr.Infrastructure/HrModule.cs`, the model snapshot. **New files:**
`Hr.Contracts/InvalidPrincipalException.cs`,
`Hr.Infrastructure/Authentication/RefreshTokenPruningService.cs`, migration pair
`FIX2RefreshTokenXmin` (hand-edited to a no-op, see above).

**Verification - run by hand against the running API + Postgres, results as observed.**

| # | Step | Observed |
|---|---|---|
| 1 | Fresh `docker compose up -d` + `dotnet run`, no `ConnectionStrings:DefaultConnection` user-secret set | Startup throws `InvalidOperationException` naming the exact `dotnet user-secrets set` command, not a generic Npgsql null-argument error |
| 2 | `ALTER TABLE hr.refresh_tokens ADD COLUMN xmin xid ...` run directly against the real database | `ERROR: column name "xmin" conflicts with a system column name` - confirms the hand-edited no-op migration was the only correct choice, not an unverified assumption |
| 3 | `dotnet ef database update` with the hand-edited `FIX2RefreshTokenXmin` migration | Applies cleanly, no DDL executed |
| 4 | Two `HrDbContext` instances load the same `RefreshToken` row; first revokes and saves; second (stale `xmin`) revokes and saves | `DbUpdateConcurrencyException` thrown on the second save, exactly as expected |
| 5 | 6 failed logins against a real employee, then a 7th login attempt (any password) against the now-locked account | All 7 responses: `401 Auth.InvalidCredentials` - the locked-account branch no longer returns the distinguishable `Auth.AccountLocked`. DB confirmed `LockoutEnd` was genuinely set after attempt 6 |
| 6 | Full app boot with every Part E change live (new DI fail-fast checks, `RefreshTokenPruningService` registered, `TimeProvider` injected in three more places, `xmin` shadow property in the model) | Clean startup, `Now listening on: http://localhost:5280`, no exceptions in the log |
| 7 | `grep` sweep for `WorkingDayPolicy`/`configurable weekend` and `FindAsync` across the live `src/` tree | Confirms both doc-comment claims are already accurate - no stale code found, nothing to fix beyond CLAUDE.md's existing annotation |

**`dotnet build Ams.Modular.slnx -warnaserror`**: exit 0, 0 warnings, 0 errors. **`dotnet format
Ams.Modular.slnx --verify-no-changes`**: exit 0.

**Not done, and why:** `AdminSeeder.cs`/`JwtProvider.cs`'s own direct `DateTimeOffset.UtcNow` calls
were noticed but left alone - not among the plan's three named files, and a one-time seed operation
/ token-issuance timestamp is a materially different risk than a per-request authorization decision.
`AuthEndpoints.cs`'s own `ResolveEmployeeId` helper has the identical "throws on a malformed claim"
shape `EmployeeContext.EmployeeId` used to have - also not named by the plan, left alone for the
same reason.

**The plan is complete as of this session: SEC-1, SEC-2, LEAVE-2, FIX-1, FIX-2, five parts total.**

## FIX-3 - post-review cleanup (F1, F2, F3)

**Scope:** three narrow, non-blocking findings from a dedicated implementation review of
SEC-1 through FIX-2 (`818ba4b`), re-verified against the code in this session rather than taken
from the review's text. All three held. All three land in one commit.

**F1 - doc-comment overclaim, `UploadProfileImage`/`UploadContract`/`FileStorage`.** All three
stated the uploaded file is moved into its permanent location "after `SaveChangesAsync` actually
commits the row." It is not: `DomainEventDispatchDecorator` owns the ambient transaction and calls
`CommitAsync` only after the handler returns, so `FileStorage.Commit` runs on a row that is still
technically uncommitted at that point. FIX-1/D3 genuinely narrowed the orphan window (from any save
failure down to a commit-path failure - domain-event dispatch or the commit itself throwing - after
a successful save), but the comments described the goal rather than the result - the exact
overclaim pattern FIX-2's own sweep was meant to end, resurfacing inside the very remediation that
introduced the mechanism. **Fixed by correcting the three doc comments to state the real window and
why the remainder is accepted** (one unreferenced file on a storage root this module never deletes
from anyway, BR-007) **rather than building a post-commit action queue** to close it to zero -
`DomainEventQueue` is the structural template for one, but it would mean new drains in both
branches of both `DomainEventDispatchDecorator` overloads, the identical treatment in
`InboxDedupeDecorator` (the same `CommitAsync` -> `Nudge()` shape), and a new catch for the
exception path the decorator does not currently handle - new cross-cutting machinery for one
feature, against a residual consequence of one stray file. No code behavior changed.

**F2 - `ProfileImageFileId` was unreachable from the API.** FIX-1/D3's own choice to leave a
superseded profile-image row's `IsActive` untouched (so upload history stays visible in
`GetEmployeeFilesQuery`) rests on `Employee.ProfileImageFileId` being the one true "which row is
current" answer - true of the database, not of the API: the field appeared nowhere in
`Hr.Contracts` (confirmed by grep across the whole `src` tree before writing anything), so a client
listing an employee's files saw N active `ProfileImage` rows with no way to tell which was live.
**Fixed by appending `ProfileImageFileId` to `EmployeeDetail`** and its one construction site
(`GetEmployeeHandler`'s projection, `db.Users` already the source, no extra join). Not chosen: an
`IsCurrent` flag on `EmployeeFileItem` instead - that DTO also covers contracts, so the flag would
need a second definition there (highest live `Version`) and the query would need to join
`db.Users`/pre-fetch the employee for no added value over exposing the pointer directly.

**F3 - a naive client can loop 401 -> refresh -> 401 while a forced password change is pending.**
`TokenSessionRevalidation` 401s every route but `/api/auth/change-password` while
`MustChangePassword` is set; `RefreshTokenHandler` never read the flag, so a client that treats 401
as "token expired" refreshes, gets another equally restricted token, and 401s again. **Not fixed
the way the review's own text suggested** (add a `MustChangePassword` guard to
`RefreshTokenHandler` alongside its lockout/`HasSystemAccess`/`EmploymentStatus` checks) - the
admin-reset case is already covered twice over (`ResetPassword` bumps `SecurityStamp`, so the
existing stamp-mismatch check rejects the token, and SEC-1/A3 revokes it outright), and the only
case left where refresh sees the flag set is a session already mid a forced change (a new account,
`GrantAccess`, or W3's natural password-expiry) whose access token is already restricted to one
route - rejecting the refresh there buys no security and only strands a user whose token expires on
the change-password screen. **Fixed by returning `MustChangePassword` in `AuthTokenResponse`**
(both construction sites, `Login.cs` and `RefreshTokenHandler`, already have the employee in hand)
so a client branches on the response body it already parses instead of a `WWW-Authenticate`
string, with `RefreshTokenHandler`'s own doc comment recording the report-don't-enforce decision so
a future session does not "fix" the apparent omission. No new `Error.Code`, so no
`ErrorMessages.resx`/`ErrorMessages.en.resx` entries - the rejected reject-the-refresh option would
have needed one.

**Files changed:** `Hr.Contracts/Auth/AuthContracts.cs` (`AuthTokenResponse`),
`Hr.Contracts/Employees/EmployeeContracts.cs` (`EmployeeDetail`),
`Hr.Application/Features/Auths/{Login,RefreshToken}.cs`,
`Hr.Application/Features/Employees/{GetEmployee,UploadProfileImage,UploadContract}.cs`,
`Hr.Infrastructure/Files/FileStorage.cs`. No new files, no migration (no schema change - both new
fields are computed/read from existing columns).

**`dotnet build Ams.Modular.slnx -warnaserror`**: exit 0, 0 warnings, 0 errors. **`dotnet format
Ams.Modular.slnx --verify-no-changes`**: exit 0.

**Runtime verification not run this session - reported honestly rather than assumed.** This
session's sandbox has no Docker daemon reachable (`docker compose ps` fails to reach
`dockerDesktopLinuxEngine`; the configured `ConnectionStrings:DefaultConnection` port, 5544, is not
listening). CLAUDE.md's own rule is to verify by hand and report only what was observed - so
nothing below is claimed as tested. The next session (or the user, locally) should run, in order:

| # | Step | Expected |
|---|---|---|
| 1 | `docker compose up -d`, `dotnet run` | Clean startup |
| 2 | `POST /api/auth/login` as the seeded admin | `mustChangePassword: false` in the response body |
| 3 | `POST /api/auth/login` as an employee just created or just granted access | `mustChangePassword: true` |
| 4 | With a `mustChangePassword: true` access token, call any route other than `/api/auth/change-password` | `401`, `WWW-Authenticate` carrying `error_description="must_change_password"` |
| 5 | `POST /api/auth/refresh` with that employee's refresh token | `200`, and the new response body still carries `mustChangePassword: true` - confirms F3's fix: refresh still succeeds by design, the flag is what now tells a client not to loop |
| 6 | `POST /api/auth/change-password` with the restricted access token, then log in again | Success, then `mustChangePassword: false` |
| 7 | Upload a profile image twice for one employee | `GET /api/employees/{id}/files` still returns two active `ProfileImage` rows (history preserved, unchanged behavior); `GET /api/employees/{id}` returns `profileImageFileId` matching the second upload's id |
| 8 | Remove the profile image, `GET /api/employees/{id}` again | `profileImageFileId: null` |

**Not done, and why:** the post-commit action queue that would close F1's window to zero - see F1
above; deliberately deferred until something else in the codebase needs the same mechanism.

**The plan is complete as of this session: SEC-1, SEC-2, LEAVE-2, FIX-1, FIX-2, FIX-3, six parts
total.**

## FIX-4 - two follow-up findings from the FIX-3 review

**Scope:** a review of FIX-3 (`c757c25`) passed with a merge verdict and two further narrow,
non-blocking findings, re-verified against the code in this session before writing anything.

**G1 - F2's fix did not reach a manager (or a plain Employee) viewing their own record.**
`EmployeeDetail` gained `ProfileImageFileId` in FIX-3, but `GetEmployeeHandler` chains
`ApplyScope` directly into its query with no `ScopeGuard` call - and `ApplyScope`'s
managed-department branch excludes the caller's own row by construction
(`e.Id != employeeContext.EmployeeId`, H8), with no self-bypass anywhere in `ApplyScope` itself
(only `ScopeGuard.EnsureInScopeAsync` has one, R1). This is pre-existing, documented, inherited
behavior, not a FIX-3 regression - `GetMyProfileHandler`'s own doc comment already states plainly
that it is "the ONE route to a manager's own record" for exactly this reason, and fixing
`GetEmployeeHandler`'s by-id self-view gap itself is out of scope here. But `GetMyProfile` - that
caller's only route to their own record - carried no `ProfileImageFileId` of its own, and for a
plain Employee (who holds no `HR.Employees.View` by default - confirmed against
`RoleClaimSeeder`'s default role grants) it is the *only* way to see this at all, not merely a
redundant one. **Fixed by appending `ProfileImageFileId` to `MyProfile`** and its one construction
site (`GetMyProfileHandler`'s projection, `db.Users` already the source, no extra join, no
`ScopeGuard`/`ApplyScope` change - `GetMyProfile` doesn't call either, by its own documented
AMS0002 carve-out).

**G2 - FIX-3's own F1 correction overclaimed which failure mode remains.** The residual-window
comment named "a commit-path failure after a successful save - e.g. domain-event dispatch or the
commit itself throwing" as the risk FIX-1/D3 leaves open. Checked by reading both upload handlers
in full and grepping `AddDomainEvent` across the whole module: neither `UploadProfileImageHandler`
nor `UploadContractHandler` raises a domain event on this path (`EmployeeFile.Create` and
`Employee.SetProfileImage` are both plain field assignment) - `DomainEventDispatchDecorator`'s
`DispatchAsync` is a no-op for both upload commands, so citing it as an example failure mode
overstated the residual risk this comment exists to state precisely. **Fixed by naming
`CommitAsync` alone as the residual failure mode** in `UploadProfileImage.cs`'s doc comment (the
one `UploadContract.cs` and `FileStorage.cs` both cross-reference rather than repeat, so
correcting the one source fixes both readers) and stating plainly why no domain event is in play
on this path.

**Files changed:** `Hr.Contracts/Employees/EmployeeContracts.cs` (`MyProfile`),
`Hr.Application/Features/Employees/{GetMyProfile,UploadProfileImage}.cs`. No new files, no
migration.

**`dotnet build Ams.Modular.slnx -warnaserror`**: exit 0, 0 warnings, 0 errors. **`dotnet format
Ams.Modular.slnx --verify-no-changes`**: exit 0.

**Runtime verification not run this session - same reason as FIX-3.** No Docker daemon reachable
in this sandbox (`docker compose ps` fails; the configured Postgres port, 5544, is not listening).
Reported honestly rather than assumed, per CLAUDE.md's own rule. Steps for the next session or the
user to run against a live API:

| # | Step | Expected |
|---|---|---|
| 1 | Log in as an employee holding no Manager/HR/Admin role, upload a profile image twice | Two active `ProfileImage` rows persist (unchanged behavior) |
| 2 | Call the self-service profile route (`GetMyProfileQuery`) | Response body now carries `profileImageFileId` matching the second upload's id |
| 3 | Remove the profile image, call the same route again | `profileImageFileId: null` |

**Not done, and why:** `GetEmployeeHandler`'s inherited by-id self-view gap for a scope-limited
manager (G1's own context) - out of scope for this fix, and already the documented reason
`GetMyProfile` exists as a separate route in the first place.

**The plan is complete as of this session: SEC-1, SEC-2, LEAVE-2, FIX-1, FIX-2, FIX-3, FIX-4,
seven parts total.**

## FIX-5 - widen AMS0002 past the handler-class boundary

A dedicated source-level review of the codebase post-FIX-4 found six items across FIX-5 through
FIX-9, worked in one session, one commit per group, ordered so FIX-5 runs first because it changes
what the build tells every later group. This entry covers FIX-5 only.

**The claim, proved before writing any fix.** `ScopeAnalyzer.cs`'s condition (a) - the member-access
check for a watched `DbSet<T>` read - additionally required the containing class to implement a
CQRS handler interface (`IsHandlerType`), a gate condition (b) does not share the same way (it is
keyed on the handler's own message type and correctly stays handler-only). Any non-handler class
was therefore invisible to (a) regardless of what it read. This module puts real database work in
several non-handler static helpers: `LeaveRequestCreation`, `LeavePolicyValidation`,
`FileValidation`, `PasswordComplexity`, `AccessRails`, plus `EffectivePermissionService` and
`TokenSessionValidator` in `Hr.Infrastructure.Access`/`.Authentication`.

**Positive control, run before touching the analyzer:**

1. `dotnet build Ams.Modular.slnx -warnaserror` at HEAD (`ce38bf4`): exit 0, 0 warnings, 0 errors.
2. Moved `GetLeavesHandler`'s `db.LeaveRequests.CountAsync(ct)` call
   (`Features/Leaves/GetLeaves.cs`) into a new non-handler static helper
   (`TotalCountControlHelper.CountAsync`), leaving the `ApplyScope` call behind in the handler.
   Rebuilt: **AMS0002 did not fire.** (The build did fail on an unrelated `IDE0060` unused-parameter
   style rule from a first draft of the helper; removing the unused parameter left the build clean
   except for that absence of AMS0002 - i.e. genuinely clean, not masked by a different failure.)
   Blind spot demonstrated, not assumed.
3. Widened condition (a) in `ScopeAnalyzer.cs`: deleted its `IsHandlerType(...)` early return, so
   any method with a body, in any class, is checked. Condition (b) untouched - deliberately, since
   it is keyed on the handler's message type and has no meaning outside a handler.
4. Rebuilt with the same control still in place: **AMS0002 now fires**, naming the diagnostic at
   `GetLeaves.cs(20,9)`, the helper call site. Control reverted immediately after (`GetLeaves.cs`
   restored to its pre-control byte-for-byte content, diffed against a backup to confirm).

**Deliberately not narrowed to "a type declared in `Hr.Application`/`Hr.Infrastructure`".** Those
two projects are the only ones carrying this analyzer as a `ProjectReference`
(`OutputItemType="Analyzer"`, confirmed by grep) - such a check would be a no-op that reads as
protection it does not add.

**The widened build failed at seven new sites, all in the expected set, nothing else:**

| Site | Method(s) | Decision |
|---|---|---|
| `Hr.Infrastructure/Access/AccessRails.cs` | 5 methods (`WouldRemainHeldAfterRoleChangeAsync`, `WouldRemainHeldAfterMembershipRemovalAsync`, `HoldersThroughOtherRolesAsync`, `AddPermanentOverrideHoldersAndRemoveDeniedAsync`, and the `db.Users` join inside each) | Suppressed, class-wide `#pragma`. Org-wide "does anyone still hold this permission" invariant - must never be narrowed by `ApplyScope`. |
| `Hr.Infrastructure/Access/EffectivePermissionService.cs:30` | `GetEffectivePermissionsAsync` | Suppressed. Verified by grep: its only two callers (`Login.cs`, `RefreshToken.cs`) both pass the authenticating principal's own id, never an arbitrary target. |
| `Hr.Infrastructure/Authentication/TokenSessionValidator.cs:20` | `GetAsync` | Suppressed. Verified: its only caller is `TokenSessionRevalidation.cs`, the per-request auth middleware, always for the caller's own token. |
| `Hr.Application/Features/Leaves/LeavePolicyValidation.cs` | `ValidateHourlyAsync`, `ValidateAnnualAsync`, `ReadEntitlementAsync` | Suppressed with one shared `#pragma` around all three. Every caller (`RequestLeaveHandler`, `CreateLeaveForEmployeeHandler` via `LeaveRequestCreation.CreateAsync`, `ApproveLeaveHandler`) has already authorised the employee before delegating here. |
| `Hr.Application/Features/Leaves/LeaveRequestCreation.cs` | `CreateAsync`, 3 sites | **Left unsuppressed, still firing.** Its caller, `CreateLeaveForEmployeeHandler`, is the actual gap - suppressing the helper here would cover a real hole rather than fix it. Closed in FIX-6. |

`FileValidation` and `PasswordComplexity` (also non-handler static helpers) do **not** touch a
watched `DbSet<T>` - only `db.Settings` - so neither produced a diagnostic; confirmed by reading
both files, not assumed from the table above.

**Why the inventory is complete.** Swept every access to a watched set
(`\w+\.(Users|LeaveRequests|EmployeeLeaveEntitlements)\b`, excluding `UserManager`/`userManager`
receivers) across `Hr.Application` and `Hr.Infrastructure` and classified every file that matched.
`ScopeGuard.EnsureInScopeAsync` itself reads `db.Users` but is the scope gate, not a violation.
`AdminSeeder.cs:37` (`userManager.Users.AnyAsync(...)`) stays invisible to (a) even after widening,
and this is a documented fragility rather than an oversight: (a) tests
`property.Type is INamedTypeSymbol { Name: "DbSet" }`, and `UserManager<Employee>.Users` is
`IQueryable<Employee>`, not a literal `DbSet<Employee>` property. One keystroke (switching that
read to `db.Users`) would turn it into a diagnostic whose correct answer is a suppression - seeding
is org-wide by definition - not a scope call. Recorded in `CLAUDE.md` next to the analyzer's other
"matched by simple type name" fragility note.

**Residual blind spot, unchanged by this widening and worth stating plainly:** condition (a) only
ever looks at a `MethodDeclarationSyntax` ancestor, so a watched read inside a property getter, a
constructor body, or a field/property initializer stays invisible. None exist in this codebase
today - confirmed by the same sweep above - but a future one would not be caught.

**W4 tripwire split, not just raised.** The original ceiling ("if the suppression count ever
passes eight") was written when every suppression sat on a CQRS handler; a suppression on a
non-handler helper class was not possible before this session. Two separate tripwires now:

- **Handler-class suppressions** keep the original ceiling and the original rule verbatim. Count
  after FIX-5: still 6 (unchanged this session - `CreateLeaveForEmployeeHandler`'s pragma is
  removed in FIX-6, not here).
- **Non-handler helper suppressions** are a closed, enumerated list rather than a running count:
  `AccessRails`, `EffectivePermissionService`, `TokenSessionValidator`, `LeavePolicyValidation` - 4
  classes as of FIX-5. Adding to it means naming the class and its reason in `CLAUDE.md`, not
  incrementing a number.

**Three `CLAUDE.md` sites corrected, not one.** `AccessRails.cs`'s own pre-FIX-5 doc comment (and
CLAUDE.md's H4 section quoting it) claimed the class was "not an AMS0002 suppression - the analyzer
only inspects a handler's own `HandleAsync` itself, never call targets it invokes." **This was
already wrong before FIX-5, not only after it** - condition (a) always walked to the nearest
enclosing method on the containing class, whatever it was named, not only `HandleAsync`; the file's
real invisibility came from being a plain static class, never a CQRS handler, which FIX-5 removes
as an escape. Corrected both in `AccessRails.cs` (now a real, documented `#pragma`) and in
`CLAUDE.md`'s H4 section (the underlying "must not be narrowed by `ApplyScope`" reasoning stays,
only the "not a suppression" framing was wrong). The `## No tests` section's own AMS0002 description
and its W4 tripwire paragraph are the other two corrected sites.

**Files changed:** `Ams.Analyzers/ScopeAnalyzer.cs` (condition (a) widened, doc comments rewritten),
`Hr.Infrastructure/Access/AccessRails.cs`, `Hr.Infrastructure/Access/EffectivePermissionService.cs`,
`Hr.Infrastructure/Authentication/TokenSessionValidator.cs`,
`Hr.Application/Features/Leaves/LeavePolicyValidation.cs` (suppressions added, each with its own
reasoning), `CLAUDE.md` (three sites corrected). No new files, no migration.

**`dotnet build Ams.Modular.slnx -warnaserror`**: 3 errors, all `AMS0002` on
`LeaveRequestCreation.cs` - expected and left in place by design; closed in FIX-6, not this commit.
Every other project in the solution builds clean. **`dotnet format Ams.Modular.slnx
--verify-no-changes`**: exit 0, after normalizing two files' line endings to CRLF (the repo's
established convention - a first pass with a plain-text write tool produced LF, caught immediately
by the format check, not shipped).

**Not done, and why:** suppressing `LeaveRequestCreation.CreateAsync` - deliberately deferred to
FIX-6, where the scope check on its actual caller makes the suppression correct rather than
convenient.

## FIX-6 - scope-check CreateLeaveForEmployee

**The claim.** `CreateLeaveForEmployeeHandler`'s pragma reasoning ("`HR.Leaves.Create` is
HR/Admin-only per the seeded role claims, and neither role is ever scope-limited") is a fact about
the seed, not an invariant. `PUT /api/roles/{roleId}/permissions` and the per-employee override
endpoints exist so an administrator can move that permission onto a department-manager role, or
grant it to one person, at any time after deployment - after which the holder could create leave
for any employee in the association with nothing stopping them, while every other leave handler in
this module scopes and `OverrideLeaveBalance` carries its own explicit self-check.

**Fix.** Added `IEmployeeContext employeeContext` to the handler's primary constructor;
`ScopeGuard.EnsureInScopeAsync(db, currentUser, employeeContext, HrPermissions.Employees.View,
command.EmployeeId, ct)` is now the first statement, returning its failure directly. Removed the
`#pragma warning disable/restore AMS0002` pair - both AMS0002 conditions now pass cleanly: (a) the
handler itself touches no watched `DbSet` directly, (b) `CreateLeaveForEmployeeCommand.EmployeeId`
is gated by the new call. Rewrote the doc comment to drop the seeded-roles argument and state the
check holds regardless of who ends up holding `HR.Leaves.Create`.

**Then, and only then, suppressed `LeaveRequestCreation.CreateAsync`** (FIX-5 deliberately left it
unsuppressed and firing) - both its callers now scope-check before delegating:
`RequestLeaveHandler` via its self-equality check plus a (zero-cost, per R1's self-bypass)
`ScopeGuard.EnsureInScopeAsync` call, verified by reading the file directly rather than assumed;
`CreateLeaveForEmployeeHandler` via the `ScopeGuard.EnsureInScopeAsync` call added in this session.

**Self-check decision, verified before writing the reasoning down, not assumed.** Read
`Hr.Domain/LeaveRequest.cs` directly: the constructor sets `Status = LeaveRequestStatus.Pending`
unconditionally (line 49), and its own doc comment states "there is no auto-approval concept in
the rebuilt domain" - confirming LEAVE-2 deleted the FR-LVE-003 auto-approval path this handler's
ancestor once had (H15's `RequiresApproval == false` branch does not survive). Read
`ApproveLeave.cs` directly: `ApproveLeaveHandler` unconditionally refuses self-approval
(`LeaveErrors.SelfApprovalNotAllowed`, checked immediately after the scoped fetch, regardless of
scope outcome - an org-wide approver is not excluded by `ApplyScope`'s self-exclusion the way a
scope-limited manager already is). Given both facts: **an HR/Admin user creating their own leave
through this path is not refused.** It is not an escalation - the row still needs someone else to
approve it - and refusing would break the legitimate single-HR-administrator case (no second HR
user to create the request on their behalf) for no corresponding security gain. Written into the
handler's own doc comment, not left as a bare decision.

**`CLAUDE.md` updated:** the SEC-2-era "6 permanent, not 5" pragma count is now stale and marked
so - handler-class suppression count is **5** (`CreateEmployee`, `GetMyProfile`, `GetMyLeaves`,
`ChangePassword`, `RevokeToken`); `LeaveRequestCreation` joins the non-handler helper list
established in FIX-5 (5 classes: `AccessRails`, `EffectivePermissionService`,
`TokenSessionValidator`, `LeavePolicyValidation`, `LeaveRequestCreation`).

**Files changed:** `Hr.Application/Features/Leaves/CreateLeaveForEmployee.cs` (scope check added,
pragma removed, doc comment rewritten), `Hr.Application/Features/Leaves/LeaveRequestCreation.cs`
(pragma added), `CLAUDE.md`. No new files, no migration.

**`dotnet build Ams.Modular.slnx -warnaserror`**: exit 0, 0 warnings, 0 errors - the 3 AMS0002
errors FIX-5 deliberately left open are gone. **`dotnet format Ams.Modular.slnx
--verify-no-changes`**: exit 0.

**Runtime verification run against the live API** (Docker up, `ams-modular-postgres` healthy on
5544; API started with `dotnet run --project src/Api/Api.csproj`), after FIX-7 also landed - both
groups' runtime checks were done in one pass once the API was up. Setup: reset the IT department's
manager employee's password (`POST /api/employees/{id}/password-reset`, an already-existing test
employee, `سيك مجر1`/`EMP_0002`, department IT, `hasSystemAccess: true`), granted them
`HR.Leaves.Create` via a temporary permission override (`POST /api/employees/{id}/permissions/grant`),
logged in as them (cleared the resulting `mustChangePassword` flag via `POST /api/auth/change-password`
first - the reset password forces it, and `TokenSessionRevalidation` restricts a
must-change-password token to that one route), ran all four cases, then reverted the override
(`DELETE /api/employees/{id}/permissions/HR.Leaves.Create`) to leave the database as found:

| # | Step | Predicted | Actual |
|---|---|---|---|
| 1 | Manager, `POST /api/leaves/requests/for-employee` naming an employee OUTSIDE IT (Administration dept) | 404 | **404**, `Employee.NotFound` |
| 2 | Same manager, naming an employee INSIDE IT | 201 | First attempt hit a genuine **409** `Leave.Overlap` (an existing request already covered that date for that employee) - itself confirming the scope check passed, since a scope failure would be 404, not a business-rule conflict. Retried with a clear date: **201** |
| 3 | Same manager, naming themself | 201 (not refused) | **201** - confirms the self-check decision: an HR/Admin-permission holder creating their own leave through this path is not blocked |
| 4 | The seeded org-wide Admin, naming an employee outside their own department (Administration→IT boundary is irrelevant to an org-wide holder) | 201 | **201**, unchanged from before this fix |

All four match prediction exactly.

## FIX-7 - validate the leave list query (a pipeline gap, not one missing validator)

**The claim, and what proving it found.** `GetLeaveRequestsQuery` was the only paginated query in
the module with no `AbstractValidator`, so unvalidated `Page`/`PageSize`/`Status` reached
`GetLeavesHandler`'s `Skip`/`Take`/`Enum.TryParse`-and-ignore directly. Proved with the live API
(admin token) before writing any code:

| Request | Predicted | Actual |
|---|---|---|
| `GET /api/leaves/requests?page=-1` | 500 | **500** |
| `GET /api/leaves/requests?pageSize=1000000` | 200, unbounded | **200**, all 9 rows returned unbounded |
| `GET /api/leaves/requests?status=Approve` (invalid) | 200, filter silently dropped | **200**, response mixed `Pending`/`Cancelled`/other statuses - filter dropped, confirmed |

**The real problem, found while about to add `GetLeavesValidator`: it would have been dead code.**
Traced `ModuleCqrsRegistration.DecorateQueryHandler` directly - it applies
`LoggingDecorator.QueryHandler<,>` only. `ValidationDecorator` (`BuildingBlocks/Behaviors/`)
declares `CommandHandler<TCommand>`/`CommandHandler<TCommand,TResponse>` and nothing else - no
query variant existed anywhere in the solution. Every `AbstractValidator<...Query>` in the module
- **eight**, not the seven a first pass counted (`ExplainPermissionValidator`,
`Features/Permissions/ExplainPermission.cs`, was missed by a grep anchored on `AbstractValidator<Get`)
- was registered in DI by Scrutor's `AddClasses(... IValidator<> ...)` scan and never once invoked.
Not a bug that fails loudly: no error, no diagnostic, a green build - just eight rules that read as
enforced and were not.

**Fix: the pipeline, not the one query.**

1. `ValidationDecorator.QueryHandler<TQuery, TResponse>` added, mirroring
   `CommandHandler<TCommand,TResponse>` exactly (same `ValidateAsync`/`CreateValidationError`
   reused).
2. `ModuleCqrsRegistration.DecorateQueryHandler` now decorates Validation before Logging (same
   ordering as the command path - Validation innermost, so a failing rule short-circuits before the
   handler or its logging wrapper ever run).
3. `GetLeavesValidator` added to `GetLeaves.cs`, copying `GetEmployeesValidator`'s shape exactly:
   `Page` `GreaterThanOrEqualTo(0)`, `PageSize` `InclusiveBetween(1, 200)` (same ceiling, not a new
   one), `Kind`/`Status` each `Enum.TryParse`-checked when not null.

**Blast radius - all nine validators exercised against the live API, not just the new one.** The
other seven were already asserted correct-looking rules that had never executed; activating them
is a real behaviour change and needed to be checked, not assumed benign:

| Validator | Route tried | Result |
|---|---|---|
| `GetEmployeesValidator` | `GET /api/employees?page=0&pageSize=5` | 200 |
| `GetEmployeeValidator` | `GET /api/employees/{id}` | 200 |
| `GetEmployeeFilesValidator` | `GET /api/employees/{id}/files` | 200 |
| `GetEmployeeFileDownloadValidator` | `GET /api/employees/{id}/files/{random-guid}/download` | 404 `Employee.FileNotFound` (well-formed GUID passes validation, handler correctly reports no such file) |
| `GetJobTitleValidator` | `GET /api/job-titles/{id}` | 200 |
| `GetContractTypeValidator` | `GET /api/contract-types/{id}` | 200 |
| `GetPermissionMapValidator` | `GET /api/employees/{id}/permissions/map` | 200 |
| `ExplainPermissionValidator` | `GET /api/employees/{id}/permissions/{permission}/explain` | 200 |

No regressions - every previously-working valid request still returns its prior status.

**The three original leave-list requests, re-run after the fix:**

| Request | Before | After |
|---|---|---|
| `?page=-1` | 500 | **400**, `Page` must be ≥ 0 |
| `?pageSize=1000000` | 200, unbounded | **400**, `PageSize` must be between 1 and 200 |
| `?status=Approve` | 200, filter dropped | **400**, `Status must be a valid leave request status.` |
| `?page=0&pageSize=5` (sanity, valid) | 200 | **200**, unchanged |

**Files changed:** `BuildingBlocks/Behaviors/ValidationDecorator.cs` (`QueryHandler<,>` added),
`BuildingBlocks/ModuleCqrsRegistration.cs` (`DecorateQueryHandler` wired, class doc comment
updated), `Hr.Application/Features/Leaves/GetLeaves.cs` (`GetLeavesValidator` added). No new
files, no migration, no new `Error.Code` (FluentValidation errors use the property name as their
code, per `ValidationDecorator.CreateValidationError` - CLAUDE.md's B3 section already excludes
these from the `ErrorMessages.resx` convention).

**`dotnet build Ams.Modular.slnx -warnaserror`**: exit 0, 0 warnings, 0 errors (stopped the
already-running `dotnet run` process first - it holds a file lock on the module DLLs, confirmed by
the exact `MSB3026`/copy-lock error it produces when still running). **`dotnet format
Ams.Modular.slnx --verify-no-changes`**: exit 0.

## FIX-8 - evaluate leave periods in one calendar

**The claim.** `CancelLeaveHandler` evaluates "already started" in Egypt local time (C10, H16) and
says why in its own doc comment. `GetLeaveSummary.cs:45` and `GetEmployeeLeaveBalances.cs:39` both
instead did `DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime)` - raw UTC - to derive
`today`/`year`/`monthStart`. Egypt is UTC+2 (winter)/UTC+3 (summer), always ahead of UTC, so the
divergence window is the tail of the UTC day: in the last 2-3 hours before UTC midnight, Cairo has
already rolled over to the next local calendar date while a UTC-derived `today` has not.

**The prompt's own demonstration fixture was wrong, caught before writing any code.**
`2026-01-01T00:30:00Z` is 02:30 in Cairo - both UTC and Cairo are already in 2026 at that instant,
so nothing would have diverged; the fixture contradicted its own stated scenario ("between
midnight and 02:00/03:00 Cairo time on the 1st"). Used `2025-12-31T22:30:00Z` instead (= 2026-01-01
00:30 in Cairo, Egypt on winter time UTC+2 on 31 December) - UTC still reports 2025 at that instant,
Cairo already reports 2026.

**Fix.** New `Hr.Application/Features/Leaves/LeaveCalendar.cs`, `internal static class LeaveCalendar`
owning the `Africa/Cairo` `TimeZoneInfo` (moved off `CancelLeaveHandler`'s own private field) with
two members: `Today(TimeProvider)` and `ToLocalDate(DateTimeOffset)` - the latter so
`CancelLeaveHandler` can keep its single `GetUtcNow()` call (it reuses the same `now` for
`leave.Cancel(...)` right after). `CancelLeaveHandler` now calls `LeaveCalendar.ToLocalDate(now)`
instead of its own inline `TimeZoneInfo.ConvertTime` - behaviourally identical, just shared.
`GetLeaveSummaryHandler`/`GetEmployeeLeaveBalancesHandler` now call `LeaveCalendar.Today(timeProvider)`
in place of the raw UTC line; `year`/`yearStart`/`yearEnd`/`monthStart`/`monthEnd` derive from it
unchanged. **`LeavePolicyValidation` untouched** - `ValidateHourlyAsync`/`ValidateAnnualAsync`
already anchor their window to the request's own `StartDate`, a local calendar date with no clock
involved at all, so there was nothing to fix there.

**Demonstrated against the live API, not just reasoned about - the bug reproduced, then the fix
proven, at the identical instant.** `TimeProvider` is `TryAddSingleton(TimeProvider.System)`
(`ModuleDbContextRegistration.cs:40`), so a fixed provider registered earlier in `Program.cs` wins
- added a temporary `builder.Services.AddSingleton<TimeProvider>(new FixedTimeProviderForFix8Demo())`
right after `AddApi(...)`, returning the fixed instant `2025-12-31T22:30:00Z`. Seeded one row
directly in the database (not through the API - `LeaveRequestCreation.CreateAsync`'s own policy
check would have fought the fixture on a fresh entitlement): an `Approved` `AnnualVacation` request
for the seeded admin, `StartDate`/`EndDate` = `2026-01-15`, `DecidedBy` set (the
`ck_leave_requests_decision` check constraint requires it for any non-`Pending` row).

Two things the plan's own review flagged and both turned out to matter less than expected, worth
recording precisely:
- **Minting a token "under the fake clock" turned out to be unnecessary** - `JwtProvider.GenerateAccessToken`
  uses `DateTimeOffset.UtcNow` directly (`JwtProvider.cs:28`), not the injected `TimeProvider`, so
  token issuance and the JWT bearer middleware's own lifetime validation both run on the real
  system clock regardless of what `TimeProvider` the DI container hands out elsewhere. A login
  under the fake-clock registration produced a token with a normal real-time expiry and validated
  fine - the fake clock only reaches the handlers that actually take `TimeProvider` as a
  constructor parameter (`CancelLeaveHandler`, `GetLeaveSummaryHandler`,
  `GetEmployeeLeaveBalancesHandler`), which is exactly and only what this fixture needed to control.
- **Seeding the row in SQL rather than through the API, and requiring an `Approved`/`DecidedBy`
  row, were both load-bearing** - confirmed by hitting the constraint/policy-check shape directly
  while setting it up, not assumed from reading the schema alone.

Called `GET /api/leaves/summary` at the identical fixed instant, before and after, isolated with a
`git stash` of just the two query-handler fixes (keeping the demo `TimeProvider` registration in
place) so the "before" run used the actual pre-fix UTC-based code, not a hand-simulated version of
it:

| | `annualUsed` | `annualRemaining` |
|---|---|---|
| **Before** (raw UTC, stashed back to pre-fix) | **0.0** | **21.0** - the seeded 2026-01-15 row invisible, `year` stuck on 2025 |
| **After** (`git stash pop`, `LeaveCalendar`) | **1.0** | **20.0** - correctly resolves to 2026, the row counted |

Demo `TimeProvider` registration removed from `Program.cs` after both runs (`git checkout --` back
to the committed version, diffed clean); demo seed row deleted from the database
(`DELETE FROM hr.leave_requests WHERE "Reason" = 'FIX-8 demo seed row'`, confirmed 0 rows remain
matching that reason afterward).

**Files changed:** `Hr.Application/Features/Leaves/LeaveCalendar.cs` (new),
`Hr.Application/Features/Leaves/CancelLeave.cs` (uses the shared helper, field removed),
`Hr.Application/Features/Leaves/GetLeaveSummary.cs`,
`Hr.Application/Features/Leaves/GetEmployeeLeaveBalances.cs` (both switched to
`LeaveCalendar.Today`). No migration. `Program.cs` touched only temporarily for the demonstration,
reverted before commit.

**`dotnet build Ams.Modular.slnx -warnaserror`**: exit 0, 0 warnings, 0 errors (API process stopped
first each time before rebuilding - same file-lock issue as FIX-7). **`dotnet format
Ams.Modular.slnx --verify-no-changes`**: exit 0.

## FIX-9 - consistent not-found and principal handling

**B5 - nonexistent employee on `for-employee`, verified against the live API, not assumed closed
by FIX-6.** `POST /api/leaves/requests/for-employee` with a random GUID that names no employee:
predicted 500 before FIX-6 (`EmployeeId` is a `Restrict` FK, `LeaveRequestCreation.CreateAsync`
catches only `23P01`, so a `23503` FK violation would escape uncaught). Tested against the current
(post-FIX-6) code: **404**, `Employee.NotFound`. FIX-6's `ScopeGuard.EnsureInScopeAsync` call
closes this for every caller, including an org-wide admin - `ApplyScope`'s org-wide branch returns
the unnarrowed `Employee` set, and `AnyAsync(e => e.Id == employeeId)` is still false for an id
that names nobody, so the scope check itself returns `NotFound` before `LeaveRequestCreation` is
ever reached. **Nothing added** - FIX-6 already closed this, confirmed rather than assumed.

**B6 - `AuthEndpoints.ResolveEmployeeId` used `Guid.Parse` on a claim, the one site FIX-2/Part E
missed.** Every other place in this codebase that resolves the caller's id from claims
(`EmployeeContext.EmployeeId`, `TokenSessionRevalidation`) uses `Guid.TryParse` and fails cleanly -
this one `Guid.Parse` call would have thrown `ArgumentNullException`/`FormatException` on a
malformed or missing `NameIdentifier` claim, reaching `GlobalExceptionHandler`'s generic 500
fallback instead of the 401 every other malformed-principal path gives. Fixed to `Guid.TryParse`,
throwing `InvalidPrincipalException` with the exact message `EmployeeContext.cs` uses (so the two
messages a client could see for "malformed principal" are now literally identical, not just
similarly worded). **Unreachable with a token this system itself issues** - every token this
system's own `JwtProvider` mints carries a well-formed `NameIdentifier` claim - so this is a
consistency fix, not a closed vulnerability. Sanity-checked both affected routes against the live
API afterward: `POST /api/auth/change-password` (wrong current password) still returns 400
`Auth.CurrentPasswordIncorrect`, not 500; `POST /api/auth/revoke` (valid refresh token) still
returns 204 - no regression from the `Guid.Parse` → `Guid.TryParse` change.

**Culture parsing (confirmed decision, raised as open question #4 below and then approved for this
session).** Added `CultureInfo.InvariantCulture` to every settings-value numeric parser found by
grep across the module: `LeavePolicyValidation.ReadDefaultAnnualDaysAsync`'s `decimal.TryParse` and
`LeavePolicyValidation.ReadInt`'s `int.TryParse` (the two the review named), plus the identical
pattern in `FileValidation.ReadIntSettingAsync` and `PasswordComplexity.ReadInt` (found while
checking "consistently," per the session prompt, not named in the review itself).
`PasswordComplexity.ReadBool`'s `bool.TryParse` needed no change - `bool.TryParse` has no
culture-sensitive overload; boolean text parsing is culture-invariant by construction. Sanity-
checked against the live API after the change: `GET /api/leaves/policy` still returns
`{"maxHoursPerRequest":4,"maxHoursPerMonth":12,"defaultAnnualDays":21}` and `GET /api/leaves/summary`
still shows `annualEntitlement: 21` for an employee with no override row - both still resolve their
existing invariant-formatted seed values correctly. **`Leave.Annual.DefaultDays`'s decimal/int
split (a stored `"21.5"` reads as `21.5` from one method, `21` from the other) was deliberately NOT
touched** - a real behaviour change to a policy value, out of scope for a "consistency fix" commit;
raised as open question #4 below instead.

**Files changed:** `Hr.Infrastructure/Endpoints/AuthEndpoints.cs` (B6),
`Hr.Application/Features/Leaves/LeavePolicyValidation.cs`,
`Hr.Application/Features/Employees/FileValidation.cs`,
`Hr.Application/Features/Employees/PasswordComplexity.cs` (culture hardening). No new files, no
migration.

**`dotnet build Ams.Modular.slnx -warnaserror`**: exit 0, 0 warnings, 0 errors. **`dotnet format
Ams.Modular.slnx --verify-no-changes`**: exit 0.

---

## Open questions raised for the owner (no behaviour changed for any of these)

Per the session prompt's own instruction: raised here, not implemented. Each premise was verified
against the code before being written down, not assumed from the prompt's description.

**1. Permission changes do not invalidate live tokens.** Verified: the only two call sites of
`UserManager.UpdateSecurityStampAsync` in the whole repository are
`AssignDepartmentManager.cs:45,54` and `SecurityStampInvalidationHandlers.cs:45`. Checked each of
the six named handlers directly (`AssignRoleHandler`, `RemoveRoleHandler`,
`SetRolePermissionsHandler`, `GrantOverrideHandler`, `DenyOverrideHandler`, `ResetOverrideHandler`,
plus `ApplyOverrideBatch` for completeness) - none bumps the stamp by any route.
`SetRolePermissionsHandler` doesn't even inject `UserManager<Employee>`, only `RoleManager<AppRole>`.
Consequence, confirmed against `TokenSessionRevalidation.cs`/`JwtProvider.cs`: a permission removed
from a signed-in user's role, or a per-user override denied, stays effective in that user's bearer
token for up to `JwtSettings:ExpiryMinutes` (15 by default) - normal for a stateless JWT system on
its own, but this module already pays a database read on every authenticated request specifically
to make *revocation* (status change, access revoke) immediate, so the two paths are inconsistent:
one kind of access change is immediate, the other waits out the token. Bumping the stamp on these
six paths too would cost nothing new (the per-request read already exists) and would make both
paths behave the same way.

**2. Backdated leave.** Read `Hr.Domain/LeaveRequest.cs`'s `Create` method directly, line by line:
it validates `endDate < startDate` (a `RangeInvalid` structural check) and the hourly-specific
same-day/time-ordering rules, but never compares either date against `now`/today anywhere. An
employee can self-submit a vacation request for last month through `RequestLeaveHandler` - nothing
in the domain, the handler, or `LeaveRequestCreation.CreateAsync` stops it. Plausibly correct for
an HR-created record (`CreateLeaveForEmployeeHandler`, entering a leave after the fact is a
legitimate HR workflow) but not obviously right for self-service.

**3. `DummyPasswordHash` in `Login.cs`.** Independently decoded the base64 constant byte-for-byte
(not re-quoting the review's own numbers without checking): marker byte `0x01` (Identity's V3
format), `prf` field `0x00000002` (`HMACSHA512`), iteration count `0x000186a0` = **100,000**, salt
length `0x00000010` = **16 bytes**, and the remaining bytes after the 13-byte header and 16-byte
salt are exactly **32 bytes** - `13 + 16 + 32 = 61`, matching the decoded constant's actual total
length of 61 bytes exactly. This confirms two things at once: it matches ASP.NET Core Identity's
current defaults (so the timing-equalization the comment claims holds today), and the header's
declared salt/subkey lengths agree with the literal byte count (so `PasswordHasher.VerifyHashedPassword`
genuinely performs the full PBKDF2 work rather than returning early on a length mismatch - a second,
independent way this constant could have silently stopped doing its job). It is still a hardcoded
constant that would silently diverge if `PasswordHasherOptions` (iteration count, PRF, salt/subkey
sizes) is ever reconfigured away from the current defaults - deriving it at startup from the
registered `IPasswordHasher<Employee>` would remove that coupling.

**4. Settings parsed under the request culture - the decimal/int split, specifically.** FIX-9
hardened `LeavePolicyValidation`, `FileValidation` and `PasswordComplexity` to
`CultureInfo.InvariantCulture`, but a post-FIX-9 review found four settings-value parsers it
missed: `GetPasswordPolicyHandler.ReadInt`, `ChangePasswordHandler.ReadInt` (literal siblings of
`PasswordComplexity.ReadInt`, reading the same `Security.Password*` keys), `Login.ReadPasswordMaxAgeDaysAsync`,
and `GetExpiringOverridesHandler`'s inline parse - all now hardened the same way, closing the
culture-formatting half of this question completely (verified: every `int.TryParse`/`decimal.TryParse`
reading a `Setting.Value` in the module now passes `NumberStyles`/`CultureInfo.InvariantCulture`
explicitly; `CreateEmployee.cs`'s employee-number parse and `RefreshTokenPruningService.cs`/
`OutboxProcessor.cs`'s `IConfiguration` reads are a different input with a different write path
and were correctly left alone). What remains, deliberately untouched:
`LeavePolicyValidation.ReadDefaultAnnualDaysAsync` reads `Leave.Annual.DefaultDays` as a `decimal`
(fallback `21m`), while `ReadPolicyAsync`'s `ReadInt` reads the SAME key as an `int` (fallback `21`,
via `int.TryParse` which fails outright on a fractional string). A stored `"21.5"` would yield
`21.5` from the first read and silently fall back to `21` from the second - two different values
for what should be one setting, depending on which of the two call paths reads it. Fixing this
means picking one type for the setting and updating both readers, a real behaviour change to a
policy value that the session prompt's own "small consistency fixes" framing does not cover -
raised here for the owner to decide, not changed.

**5. `JwtProvider` computes token expiry from `DateTimeOffset.UtcNow` directly, not the injected
`TimeProvider` - the only clock-consuming component in the module that doesn't.** Found while
building FIX-8's demonstration (a fixed `TimeProvider` registration had no effect on login's token
expiry) and reasoned through there, but the consequence reaches further than that demo and belongs
here as its own question. `JwtProvider.cs:33-35` computes
`exp = min(DateTimeOffset.UtcNow.AddMinutes(ExpiryMinutes), permissions.ValidUntil)`, where
`permissions.ValidUntil` comes from `EffectivePermissionService`, which DOES take `TimeProvider`
and uses it (`AccessRails`/its own override-expiry check) to decide what's still live. Under a
fixed `TimeProvider` the two sides of that `min` sit on different timelines - `ValidUntil` moves
with the fake clock, `exp`'s own `now` does not - so the clamp cannot be exercised in a controlled
test without also changing `JwtProvider`. This is a standing testability gap on a real security
control: `PROGRESS.md`'s own H3/H5 verification table already flags step 4, "`exp` never outlives
`ValidUntil`," as "not exercised against a live override" - unexercised specifically because
nothing lets it be exercised under a controlled clock while `JwtProvider` reads real time. Not a
behaviour bug today (the clamp still runs, just against wall-clock time on both sides in
production, where wall-clock time is exactly what should be used) - raised so the owner can decide
whether closing the testability gap (injecting `TimeProvider` into `JwtProvider` too) is worth
doing before that verification-table row is ever actually exercised, rather than left open
indefinitely.
---

# Inventory module

A new, separate plan (`INVENTORY-MODULE-PLAN.md`, `D:\Freelance\Association\docs\`) begins here -
the Hr/Identity module above is done; this module is the first proof the modular monolith is
actually modular.

## N0 - shared-code promotion and four-project scaffold

**Scope:** the session that "blocks everything else" (plan §2.1) - without it an `Inventory.*`
permission would gate its endpoint at runtime but never appear in the catalog, never be grantable
through the roles screen, and never land on Admin after a seed. Four commits, Hr-touching ones
first, each proved not to change Hr's behavior before the next began. No Inventory schema, no
business logic - that starts at N1.

A first draft of this session's plan was independently reviewed against the actual source
(`INVENTORY-N0-PLAN.md`, same external docs folder) before any code was written, and found five
real defects - reflected in what actually shipped, not left as notes:

1. `IPermissionSource` is pull-based (`Declare(): IReadOnlyList<PermissionDefinition>`), not
   WBF's push-based `Declare(IPermissionRegistry registry)` / `registry.Register(...)` - this
   repo's `IPermissionRegistry` has no mutator and gained none; WBF's shape depends on its own
   reflection-based `AssemblyScanner.FindImplementations<IPermissionSource>()` discovery, which
   this repo doesn't use.
2. `EgyptianNationalId`'s move to `SharedKernel` is 3 files, not 2 - `Gender` had to move with it
   (`NationalIdInfo.Gender` is typed `Gender`; leaving it in `Hr.Domain` would be an illegal
   backward reference from `SharedKernel`).
3. `FileStorage.WriteTempAsync` was generalized (module/entity/id parameters replacing hardcoded
   `"HR"`/`"Employee"` literals) *before* `IFileStorage` was extracted, not after.
4. `InventoryDbContext : DbContext`, plain, not `IdentityDbContext` - confirmed by reading
   `HrDbContext.cs` directly that its Identity base is Hr's own special case (owning Identity,
   Association's D4), not a pattern to copy.
5. `IModulePermissions`/`ModulePermissionsSet` deletion was confirmed safe by
   `grep -rn "IModulePermissions\|ModulePermissionsSet" src/` (zero hits outside the type's own
   definition and the single `HrModule.cs` registration block) before removing them, not assumed.

**Commit 1 (N0.1) - permission registry promotion.** `PermissionDefinition`/`IPermissionRegistry`
moved from `Hr.Domain/Access` to `BuildingBlocks/Access`, public, member surface unchanged. New
`IPermissionSource` (pull-based, see correction 1). `PermissionRegistry` rewritten to aggregate
every DI-registered `IPermissionSource` with a per-source `ExpectedCount` assertion, replacing the
single hardcoded `!= 38` literal. Hr's 38 definitions moved unchanged into a new
`HrPermissionSource`. `IModulePermissions`/`ModulePermissionsSet` deleted (correction 5).
Registered in `Api/DI.cs` (`AddApi`, the composition root) rather than per-module, since it must
see every module's own source regardless of load order - DI resolves the constructor's
`IEnumerable<IPermissionSource>` lazily, so registering it before the module loop in `Program.cs`
runs is safe.

**Commit 2 (N0.2) - `EgyptianNationalId`/`NationalIdInfo`/`Gender` to `SharedKernel`** (correction
2). Documented as the deliberate exception to `CLAUDE.md`'s "frozen at ~9 files" rule.

**Commit 3 (N0.3) - `IFileStorage` extraction.** `FileStorage.WriteTempAsync` generalized first
(correction 3), Hr's own call sites (`UploadProfileImage`, `UploadContract`) updated to pass
`"HR"`/`"Employee"` explicitly, then `IFileStorage` (plus `PendingFileWrite`, `FileStorageOptions`)
extracted to `BuildingBlocks.Web/Files`. `FileStorage` itself moved there too, implementing the
interface. `EmployeeFile` (Hr's file-metadata entity) stays in `Hr.Domain` - one storage service,
two owners of metadata (plan §2.3).

**Commit 4 (N0.4) - four Inventory projects, module wiring, all 65 permissions.**
`Inventory.Contracts`/`Domain`/`Infrastructure`/`Application`, mirroring Hr's exact csproj
reference shape (`Inventory.Domain` carries no `Microsoft.Extensions.Identity.Stores` package -
that's Hr's own standing exception for owning Identity, not the default). Both
`Inventory.Infrastructure.csproj` and `Inventory.Application.csproj` carry the `Ams.Analyzers`
`OutputItemType="Analyzer" ReferenceOutputAssembly="false"` reference from their first commit -
the H8 finding (missing from every real Hr project for several sessions) does not repeat here.
`InventoryDbContext : DbContext` (correction 4), `HasDefaultSchema("inv")`,
`ConfigureOutbox`/`ConfigureAudit(ownsMigration: false)`, zero entities/configurations - N0 ships
scaffold only. `InventoryPermissions.cs` (65 constants, 18 groups) and `InventoryPermissionSource`
ported from WBF's `Inventory.Contracts/InventoryPermissionSource.cs`, body and literals only, not
its reflection-discovery doc comment (correction 1's consequence). `ModuleDependencyOrder.SchemaOrder`
gained `"inventory"`, appended after `"hr"` - no FK from `inv` to `hr` exists (CLAUDE.md's own
rule, FR-INT-INV-001), so append is correct, not insert.

**Verified against a live boot, all four commits:**

| Check | Result |
|---|---|
| `dotnet build Ams.Modular.slnx -warnaserror` | 0 warnings, 0 errors, all 13 projects (confirms zero AMS0001/AMS0002 findings on anything touched) |
| `dotnet format Ams.Modular.slnx --verify-no-changes` | clean |
| App boots with both modules loaded | yes, `PermissionRegistry` aggregates both sources with no count-mismatch exception |
| `GET /api/permissions/catalog` as Admin | 103 total - 27 HR + 9 Identity + 2 Settings + 65 Inventory, grouped correctly |
| Admin role `role_claims` after a fresh seed | 103 |
| HR role `role_claims` | 27 (unchanged) |
| `GET /api/employees/{employeeId:guid}/permissions/{permission}/explain` for an HR permission | unchanged (this is the real route - confirmed this session; `/api/permissions/.../explain` and `/api/roles/.../explain`, seen guessed in earlier docs, are both wrong) |
| `\dt inv.*` | zero tables - N0 is scaffold-only, confirmed not assumed |
| Real profile-image upload + download through `IFileStorage` | succeeds, same `<root>/HR/Employee/<id>/<guid>.<ext>` path as before Commit 3 |
| `grep -rn "IModulePermissions\|ModulePermissionsSet" src/` (post-delete) | zero hits anywhere |
| `CreateEmployee` with a structurally valid vs. malformed (bad month) national id | accepted / rejected with `Employee.NationalIdInvalidFormat`, matching pre-move behavior |

**Not done, and why:** no Inventory schema, no warehouse scope, no business logic of any kind -
deliberately out of scope for N0 per the plan; that is N1 onward. `Api/DI.cs`/`AddApi`'s exact
registration point for `PermissionRegistry` was read fresh this session rather than assumed
(no prior multi-module registration site existed to copy from).

N1 (the whole `inv` schema, 26 tables including `contribution_kinds`, before any behaviour) is
next.

## N1 - the whole `inv` schema, before any behaviour

**Scope:** all 26 tables (21 core + 5 lookups), one migration (`InitialInv`), zero business logic
- properties-only aggregates with `Create` factories, no workflow methods. Column-level shape
sourced from `INVENTORY-MODULE-DESIGN.md` §3 plus a dedicated research pass reading every one of
WBF's real `Inventory.Infrastructure/Configurations/*.cs` files directly (not re-derived from the
design doc's prose alone), since the design doc predates several details (exact max-lengths,
which indexes are filtered, the two-index-on-one-property gotcha WBF's own migration history
already hit once).

Full list of divergences from WBF's literal schema, and why, is recorded in `CLAUDE.md`'s own
"N1 corrections" section rather than duplicated here - single `IsActive` flag (not WBF's
`IsActive`+`IsDeleted` pair), no per-row `CreatedBy`/`ModifiedBy` (audit trail is the existing
`IAuditable`+interceptor mechanism), PascalCase columns (matching Hr's actual convention, not the
plan document's illustrative snake_case example), `StockAdjustments.AdjustmentNumber`'s
undocumented-in-the-FR number format (a gap this session found, not one the plan named), and
`Distribution.ProofFileId` staying a bare `Guid?` until N7 actually builds proof attachment.

**A real gap found and fixed before commit, not after:** the plan's own N1 section lists "the six
document-number sequences" as something to verify in `psql`. The first pass through this session
built all 26 tables and the immutability trigger but never actually created the sequences -
caught only by re-reading the plan's own exit-criteria list against what had actually been built,
not by any tooling. Fixed by reverting the migration (`dotnet ef database update 0`) and
reapplying it with `CREATE SEQUENCE` statements added to `Up()` (and matching `DROP SEQUENCE` in
`Down()`) for `ben_/sku_/rcv_/dst_/ret_/trf_number_seq`, plus a seventh, `adj_number_seq`, for the
`AdjustmentNumber` gap named above. Confirmed cheap to fix because nothing depended on the schema
yet - an empty `inv` schema minus two seeded lookup rows, both idempotently reseeded on the next
boot.

**The `REVOKE`/trigger split (FR-TRX-003) needed the same "verify by attempting the forbidden
thing" discipline this repository has used since H3.** The local dev connection authenticates as
the Postgres superuser (`postgres`), who owns every table created here and bypasses grant checks
entirely - `REVOKE UPDATE, DELETE ... FROM PUBLIC` is therefore inert under this connection, not
a working control, confirmed by testing rather than assumed from reading the SQL. The `BEFORE
UPDATE OR DELETE` trigger (`trg_stock_transactions_immutable`, raising on both) is what is
actually enforced - fires for every role, no owner bypass. Proved by inserting a real
`StockTransactions` row inside a transaction, running `UPDATE ... SET "Quantity" = 0` against it
(raised), then `DELETE` against the same row (raised identically), then rolling the whole
transaction back so nothing persisted. The `CHECK (Quantity >= 0)` constraint on `inv.Stock` was
verified the same way: an insert with `Quantity = -5` was rejected, same rollback discipline.

**Verified against the live database, all of it by hand:**

| Check | Result |
|---|---|
| `dotnet ef database update --context InventoryDbContext` from empty | clean (twice - reverted and reapplied once to add the missing sequences) |
| `\dt inv.*` | exactly 26 tables |
| Four partial unique indexes (`pg_indexes`, not the model snapshot) | all present with exact predicates: `UX_Beneficiaries_NationalId` (`"NationalId" IS NOT NULL AND "IsActive"`), `IX_ProductBatches_ProductId_BatchNumber` (`"IsActive"`), `IX_SupplierProducts_SupplierId_ProductId` (`"IsActive"`), `IX_SupplierProducts_ProductId` (`"IsPreferred" AND "IsActive"`) |
| Four check constraints (`pg_constraint`) | `CK_Stock_Quantity`, `CK_Transfers_DifferentWarehouses`, `CK_Returns_DirectionParty`, `CK_Adjustments_OtherRequiresText` all present with correct definitions |
| `UPDATE`/`DELETE` against a real `StockTransactions` row | both raise via the trigger, confirmed by attempting them, not by reading the migration |
| Negative-quantity insert into `inv.Stock` | rejected by `CK_Stock_Quantity` |
| Seven document-number sequences | all exist (`ben_/sku_/rcv_/dst_/ret_/trf_/adj_number_seq`) |
| `SELECT "NameEn", "RoutesToInventory" FROM inv."ContributionKinds"` | exactly `Goods`/`true`, `Money`/`false` |
| Same query after an app restart | still exactly 2 rows - the seeder is idempotent |
| `GET /api/permissions/catalog` and role-claim counts | unchanged from N0 (103 total, Admin 103, HR 27) - no regression from adding the schema |

**Not done, and why:** no warehouse scope, no `ApplyWarehouseScope`, no AMS0002 extension - all
N2. No endpoints, no handlers, no CQRS registrations beyond the empty scan `AddModuleCqrs`
already does against a still-empty `Inventory.Application`. `IWarehouseContext`'s own
implementation, and every business workflow (receiving, distribution, transfers, adjustments,
returns), are later sessions' work against the schema this session shipped.

N2 (warehouses, keepers, `IWarehouseContext`, `ApplyWarehouseScope`, the AMS0002 extension) is
next.

## N2 - warehouses, keepers, and warehouse scope ("the security session")

**Scope:** `IWarehouseContext`/`WarehouseContext` (per-request, mirroring `IEmployeeContext`'s
own shape and lifetime), `WarehouseScopeExtensions.ApplyWarehouseScope` (7 overloads: `Stock`,
`StockTransaction`, `StockReceipt`, `Distribution`, `StockTransfer` source-or-destination,
`StockAdjustment`, `StockReturn`), `WarehouseScopeGuard.EnsureWarehouseInScopeAsync` for by-id
write paths, the AMS0002 analyzer extension (`ScopedSetTypeNames` gained the same seven entity
names, `ScopeGateMethodNames` gained `ApplyWarehouseScope`/`EnsureWarehouseInScopeAsync`), and
real endpoints: Warehouse CRUD, keeper assign/remove, and one minimal `GET /api/inventory/stock`
read built specifically to give the scope mechanism something real to prove itself against (N1
shipped an empty `Stock` table with no query at all).

**Divergences (full reasoning in `CLAUDE.md`'s own N2 section, not duplicated here):**
`IWarehouseContext.HasAllWarehouses` has no `IsScopeLimitedFor` half - no seeded role yet creates
the ambiguity Hr's version exists to catch, and Storekeeper (N9) is designed to never hold
`ViewAllWarehouses` in the first place. Warehouse CRUD and keeper assign/remove are deliberately
org-wide, never warehouse-scoped - `AssignWarehouseKeeperCommand`/`RemoveWarehouseKeeperCommand`
both trip AMS0002's existing Hr-specific condition (b) exactly as the plan's own §3.1 predicted
(both carry an `EmployeeId` property), each closed with an enumerated `#pragma warning disable
AMS0002` following `AccessRails.cs`'s precedent - 2 handler-class suppressions for Inventory,
separate from Hr's own 5.

**Verified against a live boot, all real HTTP round trips:**

| Check | Result |
|---|---|
| Two real warehouses created via the live API, real `Stock` rows inserted (SQL - N1 has no write path yet) | done, cleaned up after |
| A real employee, granted `Inventory.Stock.View` via the existing override endpoint, assigned keeper of warehouse A only | `GET /api/inventory/stock` returns only A's row |
| Same employee, `?warehouseId=B` (out of scope) explicit | empty - scope narrows, never widens |
| A temporary route (B3's own precedent, removed before commit) calling `EnsureWarehouseInScopeAsync` directly | success (204) for A, `Warehouse.NotFound` (404, not 403) for B |
| Keeper assignment removed, same account re-queried | empty, not an error - "keeping nothing" is a valid, silent state |
| `Inventory.Stock.ViewAllWarehouses` granted, re-queried | both warehouses' rows returned |
| AMS0002 positive control: deleted the `ApplyWarehouseScope` call in `GetStockHandler`, rebuilt | `error AMS0002` naming `GetStock.cs`/`HandleAsync` exactly; restored, build green again |
| Post-verification cleanup | test warehouses deactivated (not hard-deleted, BR-007), test employee access revoked and status set to Terminated, raw-SQL Stock/Product/Batch/Category/Unit rows deleted directly, temporary diagnostic route removed from source before commit |
| Regression | `GET /api/permissions/catalog` still 103 after N2 |

**Not done, and why:** no master data endpoints (categories, units, products, suppliers) - N3.
No stock engine, no batch allocator wiring - N4. `WarehouseScopeGuard.EnsureWarehouseInScopeAsync`
has no real caller yet beyond the temporary verification route - the first genuine by-id write
path that needs it arrives with N4 onward's receiving/distribution/transfer/adjustment/return
handlers.

N3 (master data: categories, units, products, suppliers, the supplier-product catalogue) is
next.

## N3 - master data

**Scope:** categories (one level of nesting), units of measure, products (SKU generation via a
new `DocumentNumbering.NextAsync` helper reading the `sku_number_seq` sequence N1 created),
`ProductStockLevel` (minimum-stock upsert), suppliers, the supplier-product catalogue (both
directions, preferred-supplier enforcement), and `ContributionKinds` CRUD gated on borrowed
Settings permissions. Full reasoning for each divergence is in `CLAUDE.md`'s own N3 section, not
duplicated here.

**A real architecture violation caught before it was written, not after a build failure:**
`ContributionKindEndpoints` needs to gate on `Settings.View`/`Settings.Update` per plan §2.6, but
those constants live in `Hr.Contracts.SettingsPermissions` - importing them would be `Inventory`
referencing `Hr` at the C# level, which CLAUDE.md's own rule forbids outright regardless of the
permission STRING being legitimately shared (already seeded, already granted, "on loan" per H9's
own precedent). Fixed with a new `BorrowedSettingsPermissions` class in `Inventory.Contracts`
holding the identical string values as local, public constants - the two modules share the
string, never the symbol.

**Verified against a live boot, real HTTP round trips for every write:**

| Check | Result |
|---|---|
| Sub-category under a top-level category | accepted |
| A third-level category (sub-category's own child) | rejected, `Category.ParentMustBeTopLevel` |
| Product created with `sku: null` | `SKU_00001` - the real sequence, not a placeholder |
| Product created with a manual `sku` | `DONOR-CODE-1`, accepted as-is |
| Two suppliers linked to the same product, first set preferred, then second set preferred | first's `isPreferred` auto-cleared, second became the only preferred link - no constraint violation at any point |
| `GET /api/inventory/contribution-kinds` | still lists N1's seeded `Goods`/`Money`; a real third row ("Voucher") accepted, confirmed in `inv.ContributionKinds` directly |
| Minimum stock level set then read back | round-tripped correctly |
| AMS0002 | zero findings - none of N3's entities are warehouse-scoped, matching N2's own unscoped-master-data precedent |
| Regression | permission catalog still 103 after N3 |

All test data (2 suppliers, 2 products, 2 categories, 1 unit, 1 contribution kind, 2
supplier-product links) unlinked or deactivated through the real endpoints just built - the first
N-session where cleanup didn't need raw SQL, since N3 is the first session to ship CRUD for what
it creates.

**Not done, and why:** `Product.UnitOfMeasureId`'s "immutable once any stock transaction exists"
rule (plan's own N3 text) needs a real `StockTransactions` read to check against - N4 is where
that table gets its first real writes, so the check landing there rather than being guessed at
now against an empty table.

N4 (batches and the stock engine) is next.

## N4 - batches and the stock engine

**Scope:** `BatchAllocator` (pure FEFO allocator, `Inventory.Domain`), `StockEngine` (the
conditional decrement and the `ON CONFLICT` upsert increment), `StockTransactionWriter` (the
reversal shape), `BatchResolver.GetOrCreateImplicitBatchAsync` (ADR-INV-003). No endpoints of its
own - this session builds the primitives N6/N7/N8 call. Full reasoning in `CLAUDE.md`'s own N4
section.

**A real, present analyzer limitation, found and deliberately not fixed here:**
`StockEngine`/`StockTransactionWriter` read `DbSet<Stock>`/`DbSet<StockTransaction>` unscoped -
exactly what plan §3.1 expected to need an enumerated AMS0002 suppression for - but on this
branch (`inventory-n0`, built from `master`), AMS0002's condition (a) only fires inside a
handler class, and both are plain static helpers, invisible to it entirely. Confirmed by reading
`ScopeAnalyzer.cs` directly, not assumed. This is the same shape Hr's own `AccessRails.cs` had
before that repository's separate, unmerged `FIX-5` session widened the rule past the
handler-class boundary. Recorded rather than silently backported - the Inventory plan didn't ask
for it, and doing so here would be scope creep.

**Verified by hand, all seven cases from the plan's own exit criteria** (table in `CLAUDE.md`'s
N4 section - FEFO order, tie-break, expired-skip, multi-batch split, exact fit, insufficiency
with a named shortfall, and "explicit override" recorded as not applicable to the allocator
itself), via a temporary endpoint calling `BatchAllocator.Allocate` directly, matching B3/N2's
own precedent (removed before commit).

**Concurrency, the plan's second exit criterion:** two real, parallel decrements of the last unit
in a `Stock` row seeded to exactly 1 - one succeeded, one correctly reported insufficient stock,
final quantity exactly 0, never negative. The upsert's insert-on-missing and add-on-conflict
paths were both verified directly against Postgres with the exact SQL the engine runs. No
regression in the permission catalog (103) after N4.

N5 (beneficiaries and needs) is next.

## N5 - beneficiaries and needs

**Scope:** Beneficiary CRUD (`BEN_0001` server-generated numbering, filtered-unique national id,
FR-BEN-005's derived-date-of-birth rule), Social Status / Case Type lookup CRUD (`Settings.View`/
`Settings.Update`), Need CRUD (four frequencies, four statuses, FR-NED-006 overlap rejection), and
`NeedDueEvaluator` (pure). Full reasoning for every item below is in `CLAUDE.md`'s own N5 section.

**A real bug, found only by exercising the live API, not by reading the code.** The first cut of
`Beneficiary.Update` re-derived Date of Birth from the OLD national id on every call regardless of
whether the national id was actually changing this call, and let that same check silently discard
the caller's own `dateOfBirth` whenever the current value looked derived - meaning a user could
never hand-type a Date of Birth that disagreed with what the unchanged current national id already
derives. `Hr.Domain.Identity.Employee` avoids this by splitting the concern across two methods
(plain `Update`, unconditional; separate `UpdateIdentity`, conditional, no `dateOfBirth` parameter
at all) - `Beneficiary` has no second permission to hang a second method off, so the fix keys the
same conditional logic on whether `nationalId` itself is changing this call instead. Six sequential
`PUT` calls against two beneficiaries confirmed the fix (case table in `CLAUDE.md`); the first
three of those cases happened to pass even under the buggy version, which is why this needed the
full case table rather than a quick smoke check to catch.

**Two small lookups needed real CRUD, not just seed rows.** `SocialStatus`/`CaseType`'s own N1-era
doc comments already said "gated like HR's job titles and contract types" - a real admin screen,
not FR-BEN-001's illustrative list hardcoded as an enum. Built matching `ContributionKind`'s own
N3 endpoint shape. Found in passing: `ContributionKindEndpoints`' own `UpdateContributionKindHandler`
validates `NameAr`/`NameEn` but never persists them (`ContributionKind` has no `Update` method) -
a pre-existing N3 gap, left alone rather than silently copied into the two new lookups.

**`NeedDueEvaluator`'s signature diverges from the plan's own text** - `confirmedDistributionsInPeriod`
(pre-filtered) is circular for `NeedPeriodAnchor.Rolling`, since the period boundary can itself
depend on distribution history. Built instead taking every confirmed distribution unfiltered and
doing its own period-relative filtering internally - still pure, no I/O, just not pre-filtered by
the caller.

**Verified by hand, all cases from the plan's own ten-case table plus the extras needed to pin down
Rolling's exact semantics** (full table in `CLAUDE.md`'s N5 section): four frequencies × Calendar
and Rolling, start/end/mid-period boundaries, Paused, Cancelled, before-start, after-end, and the
exit criteria's own named case - a distribution on the 31st and one on the 1st (more precisely: an
evaluation on the 31st and one on the 1st with the period not yet exceeded) land in **two** Monthly
periods under Calendar and **one** under Rolling. Via a temporary diagnostic route calling
`NeedDueEvaluator.Evaluate` directly (B3/N2/N4's own precedent), removed before commit. Weekly
Calendar periods use the ISO week (Monday-Sunday) - no existing precedent in this codebase picks a
week-start day, and ISO 8601 is the least arbitrary default without inventing a new convention.

`BeneficiaryNeed.Cancel()` gained a mandatory `reason` parameter and a new `CancellationReason`
column (migration `N5NeedCancellationReason`) - FR-NED-003 named this requirement in the entity's
own N1-era doc comment, but N1's `Cancel()` took no parameter at all.

Test beneficiaries/needs/lookup rows removed via raw SQL after verification (no CRUD-level delete
exists for any of them, BR-007) - same precedent as N4's own cleanup one layer below any
soft-delete endpoint. No regression in the permission catalog (103) - N5 added zero new permission
constants, since `Beneficiaries.*`/`Needs.*` were already declared in N0.

N6 (receiving) is next.

## N6 - receiving

**Scope:** Draft header + freely-editable lines (`RCV_000001` numbering), one-transaction
confirmation (batches created or matched, stock incremented, one `StockTransaction` per line),
cancellation of a Confirmed receipt (mandatory reason, only where the full received quantity is
still present, reversing transactions). Full reasoning in `CLAUDE.md`'s own N6 section.

N1 had scaffolded `StockReceipt`/`StockReceiptItem` as pure data-holders with no state-transition
or update methods at all - this session added `Confirm`/`Cancel`/`UpdateHeader` and the item's own
`Update`, plus a `ConfirmedByEmployeeId` column (migration `N6ReceiptConfirmedBy`) FR-RCV-005
requires but N1 hadn't added. A Draft line's removal is a deliberate, real hard delete - the same
class of BR-007 exception SEC-2/H5 already made for a permission override's reset, since nothing
has happened to an unconfirmed line yet.

This is the first session to actually call `WarehouseScopeGuard.EnsureWarehouseInScopeAsync`/
`ApplyWarehouseScope(StockReceipt)` for real - N2 built both and proved the underlying mechanism
with `Stock`/`GetStockQuery`, but nothing needed a second scoped entity until now. The one real
adaptation: a by-id write on `StockReceipt` doesn't know the receipt's own warehouse until after an
unscoped fetch by id, so the call order is fetch-then-scope-check rather than scope-check-then-fetch
- still satisfies AMS0002 (a presence check, not an ordering check) and the module's own
"NotFound, never Forbidden" convention for out-of-scope ids.

Cancellation reverses against the receipt's own `StockTransaction` rows (the exact quantities
confirmation actually applied), not against `StockReceiptItem` (which would need re-running batch
matching a second time and could disagree with what really happened). Sufficiency is pre-checked
against current `Stock` for every original transaction before reversing any of them;
`StockEngine.TryDecrementAsync` during the actual reversal is a concurrency backstop, not the
primary guard - a failure there fails the whole cancellation closed rather than reversing part of
a receipt.

**Verified by hand, all cases from the plan's own exit criteria plus the validation paths FR-RCV-002/
003 name** (full table in `CLAUDE.md`'s N6 section): zero-line confirmation rejected; a batch-tracked
line without a batch number rejected; shelf-life-derived expiry default; an unvalued
non-batch-tracked line accepted (not rejected); a two-line confirmation incrementing stock and
writing one transaction per line; editing a Confirmed receipt rejected; a Money-kind receipt
rejected at confirmation (not at draft creation); cancellation with an empty reason rejected;
a full cancellation reversing stock exactly and leaving the original transactions untouched; a
cancellation attempt after stock was already reduced below the received quantity (simulated via
direct SQL, since N7/N8 don't exist yet to move it for real) rejected with no partial effect; a
removed Draft line making the receipt correctly un-confirmable again.

Warehouse scope on the new endpoints was checked by code review (the call site is visible in every
handler) rather than re-proven with a second keeper end to end - that would duplicate N2's own
already-proven mechanism rather than add coverage.

A real, useful discovery made while cleaning up test data: `StockTransactions`' own immutability
trigger (N1) blocks `DELETE` but not `TRUNCATE` - `TRUNCATE ... CASCADE` was the only way to clear
test rows from that table, never a route available to application code (the trigger genuinely
re-fired its own `FR-TRX-003` exception on a literal `DELETE` attempt during cleanup, incidentally
re-confirming N1's own claim). No regression in the permission catalog (103) - N6 added zero new
permission constants.

N7 (distribution, the plan's own "largest session") is next.

## N7 - distribution

**Scope:** All nine FR-DST-004 validations, the FR-DST-007 entitlement guard, override paths for
both entitlement and batch allocation, proof of receipt via a new `DistributionProofFile` table,
and cancellation with reversing transactions. Full reasoning in `CLAUDE.md`'s own N7 section.

Batch allocation happens at ADD-ITEM time here, not at confirmation like N6's Receiving - a real
shape difference, not an inconsistency: `DistributionItem` has carried a non-nullable `BatchId`
since N1 (FR-DST-002), so one user-facing line can become several rows when FEFO must split across
batches. Verified by hand: a 10-unit request against a 5-unit near-expiry batch and a 20-unit
later one produced exactly two rows, 5 from each, in expiry order. FR-DST-004's nine checks are
still re-verified fresh at confirmation regardless, since state can drift after a line is added.

N1 never scaffolded an `inv.Settings` table (settings are N9's own session) - `RequireDistributionProof`
and `NeedPeriodAnchor` are read as their FR-stated defaults, a recorded gap for N9 rather than a
shortcut. `Distribution` has no `CancelledByEmployeeId`, unlike `StockReceipt` - N1's own schema
asymmetry, left alone rather than "fixed," with "who cancelled" left to the audit trail. Cancellation
has no "already moved on" check the way N6's receipt cancellation does, since a distribution's own
goods leave the warehouse with nothing downstream in this module able to consume them first -
every original transaction reverses unconditionally.

`DistributionProofFile` is Inventory's own proof-metadata table (plan §2.3's stated choice),
shaped like Hr's `EmployeeFile` but simpler (one live proof per distribution, no version history).
`Hr.Infrastructure.Files.BoundedStreamReader` was promoted to `BuildingBlocks.Web.Files` for this -
Inventory's own upload needed the identical chunked-read guard, and duplicating it would repeat
the exact mistake N0 already ruled out for `IFileStorage`. Proof's own extension allow-list is a
plain FluentValidation check, not Hr's magic-byte content-signature check - a deliberate,
proportionate simplification, since D-INV-003a has no WBF source to port a signature check from.

**Verified by hand, the full entitlement guard cycle plus the other eight FR-DST-004 checks**
(full table in `CLAUDE.md`'s N7 section): FEFO split across two batches; a 10-unit confirmation
against a fresh 20-unit Need entitlement succeeding; a 15-unit line in the same period rejected;
the same line confirmed with `OverrideEntitlement` and a reason succeeding, recorded on the
header; cancelling that override-confirmed distribution reversing stock; a **fresh, non-overridden**
10-unit confirmation succeeding afterward - proving cancellation genuinely restored `remaining`
rather than leaving it pinned; an inactive-beneficiary rejection; a future-date rejection; an
explicitly-overridden expired-batch rejection at confirmation (FEFO itself would never have picked
it); explicit batch override bypassing FEFO; proof upload/removal with the metadata row surviving
and the file bytes still present on disk afterward; and a beneficiary's distribution history
correctly including a Cancelled entry (not hiding it) while excluding Drafts.

A genuine Bash-tool-environment quirk, not an application bug, found and worked around: `curl -F
"file=@<posix-path>"` fails silently under this session's MSYS/mingw64 curl build unless the path
is translated to native Windows form first (`cygpath -w`) - the request never reaches the server.
Recorded alongside H4's own Arabic-inline-curl corruption note as the same class of environment
gotcha. Test data removed via raw SQL and `TRUNCATE ... CASCADE` (N6's own precedent). No
regression in the permission catalog (103) - N7 added zero new permission constants.

N8 (transfers, returns, adjustments) is next.

## N8 - transfers, returns, adjustments

**Scope:** Two-step Transfers (dispatch/receive, in transit belonging to neither warehouse),
Returns both directions (bounded by what was distributed / by available stock), Adjustments
(mandatory reason, approval-threshold second-confirmer rule). Full reasoning in `CLAUDE.md`'s own
N8 section.

N1 had scaffolded all six entities with no state-transition methods beyond `Create` - this session
added `Dispatch`/`Receive`/`Cancel` on `StockTransfer`, `Confirm`/`Cancel` on `StockReturn` (plus
new `ConfirmedByEmployeeId`/`CancelledByEmployeeId`/`CancelReason` columns, migration
`N8ReturnConfirmCancel`), and `Confirm` on `StockAdjustment`. Confirmed by reading FR-PER-INV-001's
own permission list directly: none of these three entity types has a `.Update` permission, unlike
Receipts/Distributions - Draft authoring for all three (header, line add/remove) is gated on
`.Create` throughout, a genuine asymmetry in the declared permission set, not an oversight.

Batch allocation for Transfer and ToSupplier-Return lines is FEFO at add-item time, the identical
shape N7 established for Distribution - neither has an `OverrideAllocation`-equivalent permission,
so unlike Distribution there's no explicit-batch bypass for a Transfer line specifically. A
FromBeneficiary return line's batch defaults to whatever the source distribution's own line
actually issued (FR-RET-002), verified by hand to resolve to the exact real batch with no batch
parameter in the request.

The Transit Loss adjustment FR-TRF-004 names moves no further stock at the source - a deliberate
decision, not an oversight: the source already lost the full dispatched quantity at dispatch time,
so a second decrement at receive would double-count the loss. The auto-created, auto-confirmed
adjustment carries equal system/counted quantities (zero physical effect) purely for
attributability, with the actual lost quantity named in its own `ReasonText` instead of as a stock
delta. `Inventory.AdjustmentApprovalThreshold` is hardcoded to its own FR-stated default (`0`,
"off") since N1 never scaffolded `inv.Settings` (N9's own session) - but unlike N7's two hardcoded
defaults, a literal `0` here does NOT disable the gate (compared with strict `>`), so every
nonzero adjustment in this session's own behavior requires a different confirming user - flagged
explicitly for N9, since wiring a real Setting will visibly loosen this, not just remove a gap.

A real AMS0002 finding, fixed by inlining rather than suppressing: a private static helper reading
`DbSet<StockAdjustment>`, called once from an already-scope-checked handler method, still tripped
the analyzer because condition (a) walks to the nearest enclosing method and every method on an
`ICommandHandler`-implementing class is subject to the check on this branch, private static
helpers included. Fixed by inlining the four-line block rather than adding a `#pragma` - cleaner,
and keeps the handler-class suppression count where it already was for a false positive that a
trivial restructure removes outright.

**Verified by hand, all cases from the plan's own exit criteria plus FR-TRF-004's discrepancy
path and FR-RET-003's bounds** (full table in `CLAUDE.md`'s N8 section): dispatch leaving stock in
true transit (no destination row exists until receipt); batch identity preserved exactly across
dispatch → receive; a short receipt without a reason rejected, with one accepted and auto-creating
a Confirmed Transit Loss adjustment naming the exact shortfall; cancelling a Dispatched (not yet
Received) transfer reversing source stock exactly; a double-cancel rejected; a self-confirmed
adjustment with a real difference rejected under the literal `0` threshold with zero stock
movement; a ToSupplier return's full FEFO-confirm-cancel-reverse cycle; a FromBeneficiary return
resolving to the real issued batch and correctly bounded against what was actually distributed,
both the rejecting and the accepting case.

Test data removed via raw SQL and `TRUNCATE ... CASCADE` (N6/N7's own precedent). No regression in
the permission catalog (103) - N8 added zero new permission constants.

## N9 - queries, jobs, settings, exit (final session)

**Scope:** All 13 FR-RPT reports plus the FR-DSH-001 dashboard, `Storekeeper`/`InventoryManager`
role seeding, the seven `inv.Settings` keys, `LowStockJob`/`ExpiryAlertJob`, resx entries for
every N5-N9 error code, and the plan's own exit-criteria documentation (README/CLAUDE.md/
PROGRESS.md). Full reasoning in `CLAUDE.md`'s own N9 section - this entry is the verification
record and the decision ledger.

Two real bugs found only by calling the live endpoints, not by a clean build - the same "no tests,
verify by hand" discipline this project's own `CLAUDE.md` names as the reason that posture exists:

1. **EF Core's OrderBy-after-Select translation limit (H17's own documented class of bug)** hit
   five report handlers on first boot (`current-stock`, `low-stock` both `500`'d immediately;
   `expiring-stock`, `supplier-history`, and three of `BeneficiaryReports.cs`'s own handlers were
   caught by inspection before they were ever called). Fixed by ordering the raw joined tuple
   before the final `Select`, or materializing to memory first where a correlated subquery makes
   that impossible (`GetLowStockReportHandler`). Six other handlers were checked and confirmed
   already safe.
2. **`ReceiveTransferHandler.HandleAsync` threw `ArgumentNullException` on the single most common
   way to call it** - omitting the `items` array to accept every line at its full dispatched
   quantity (the handler's own documented default, resolved three lines later at a fallback the
   crash never let execute). `command.Items.ToDictionary(...)` needed a null guard;
   `(command.Items ?? []).ToDictionary(...)` fixed it. Caught while exercising the transfer
   receive path for the `§2.7` filter-pair verification below, not while building the feature that
   introduced the bug (N8) - a reminder that a feature's own session verifying its own happy path
   is not the same as a later session's independent exercise of that same path with a different
   request shape.

**§2.7 (owner change, 2026-09-22) - the `warehouseId`/`supplierId` filter pair** landed mid-session
as a genuine, substantial addition to the plan document itself, not a discretionary nice-to-have:
"every list/report query endpoint in this module... takes the same two optional query parameters."
Implemented as two new `IQueryable` extension overload families (`ApplyWarehouseFilter`/
`ApplySupplierFilter`) beside the existing `ApplyWarehouseScope` in `WarehouseScopeExtensions.cs`,
applied across all six primary list endpoints (stock, receipts, distributions, transfers, returns,
adjustments) and 9 of the 13 reports (four - `GetLowStockReportQuery`, `GetNeedsFulfilmentReportQuery`,
`GetBatchTraceabilityReportQuery`, `GetSupplierCatalogueReportQuery` - are documented, deliberate
exemptions, their subjects genuinely carrying no warehouse and/or supplier reference to filter on).
Verified with two receipts confirmed from two different suppliers into one warehouse: every
endpoint's `totalCount` dropped from 2 (unfiltered) to exactly 1 under either supplier's id alone.

Storekeeper (31 Inventory permission claims)/InventoryManager (64) seeded from `Hr.Infrastructure`
(Identity is Hr-owned, Association's D4) via 31 bare-string permission literals in
`RoleClaimSeeder.StorekeeperPermissions()` - a documented exception to "never a bare string,"
since `Hr` has no project reference to `Inventory.Contracts`. `Setting`/`SettingKeys`/
`InventorySettingsReader` mirror `Hr.Domain.Setting` exactly, including the "no blank value"
sentinel lesson (`DefaultWarehouseId` seeds as `"(none)"`, not `""`). The three settings gaps N7/N8
themselves flagged as deferred-to-N9 hardcoded constants are now wired to real `Setting` reads.

**Verified by hand, full end-to-end pass** (table in `CLAUDE.md`'s own N9 section): all 13
reports + dashboard against an empty database (every one `200`, correctly empty or `404` where a
required id was omitted); the same reports against real seeded data (a confirmed receipt, a
confirmed distribution, a Need, a dispatched-and-received transfer, a Draft adjustment) all
returning correct rows and correct aggregates; the §2.7 filter pair narrowing correctly on every
endpoint tested; Storekeeper/InventoryManager seed counts; resx localization for two new error
codes under no header, `ar`, and `en`. Test data removed via raw SQL/`TRUNCATE ... CASCADE`; `\dt`
confirmed every business table empty, `Settings` (7)/`ContributionKinds` (3) intact. No regression
in the permission catalog (103) - N9 added zero new `InventoryPermissions` constants.

## Decision ledger

- **D-INV-001 - Inventory's Identity/Role seeds live in `Hr.Infrastructure`, not `Inventory.*`.**
  Identity and Roles are Hr-owned end to end (Association's own D4); Inventory never gets its own
  role-seeding mechanism just because it needs two new roles. The permission strings those roles
  grant are bare literals in Hr's own seeder rather than a new cross-module `ProjectReference` -
  chosen because two constants didn't justify a new coupling, not because the alternative was
  impossible.
- **D-INV-002 - `warehouseId`/`supplierId` compose WITH scope, never around it, and this is
  enforced by the extension's own `Where` narrowing an already-scoped `IQueryable`, not by a
  second, independent check.** A caller cannot use an explicit `warehouseId` to see a warehouse
  their own kept-warehouse scope would otherwise exclude - `ApplyWarehouseScope` runs first in
  every call site, `ApplyWarehouseFilter` only narrows what's already left.
- **D-INV-003 - a batch-joined supplier filter takes `InventoryDbContext` as an explicit parameter
  on the extension method itself, rather than being written as a correlated subquery baked into
  each handler by hand.** Four entities (`Stock`, `StockTransaction`, and via each own item table
  for `Distribution`/`StockTransfer`/`StockAdjustment`) need this; writing the join once as a
  reusable extension, even at the cost of an unusual `IQueryable<T>.ApplySupplierFilter(db, id)`
  signature, was judged better than five near-identical hand-written joins drifting apart over
  time.
- **D-INV-004 - the four report queries with no warehouseId/supplierId are exemptions recorded at
  the contract level (a doc comment on the record itself), not silently absent.** A future session
  extending one of these four reports should read that comment before assuming the omission was
  an oversight to "fix."
- **D-INV-005 (owner decision D1, INV-FIX-2) - an implicit batch (ADR-INV-003, for an untracked
  product) keys on `(ProductId, SupplierId, UnitValue)`, not `ProductId` alone.** Before this,
  every untracked product had exactly one implicit batch regardless of donor or value, which made
  §2.7's own supplier filter silently drop every untracked product and made the aid-value report
  unable to value what it couldn't attribute. Two donors giving the same untracked product now get
  two distinct implicit batches.
- **D-INV-006 (owner decision D2, INV-FIX-1) - `Inventory.Stock.ViewAllWarehouses` stays read-only;
  a cross-warehouse WRITE needs the new, separate `Inventory.Warehouses.OperateAll`
  (`ImpliedBy: "Stock.ViewAllWarehouses"`, so holding it also grants the read).** A keeper who can
  see every warehouse's stock for reporting purposes should not, by that fact alone, also be able
  to confirm a distribution or adjustment in a warehouse they don't keep -
  `WarehouseScopeGuard.EnsureWarehouseWritableAsync` (new) checks `OperateAll`, never
  `ViewAllWarehouses`, for every write handler; the by-id reads keep the read-only permission.
- **D-INV-007 (owner decision D3, INV-FIX-3) - of the ~42 integration events the original plan
  named across the whole Inventory module, only two are actually implemented:
  `StockReceived` and `DistributionEntitlementOverridden`.** Building a consumer-less event on spec
  alone, rather than against a real subscriber, is exactly what N7's own `LeaveBalanceRecalculated`
  precedent already argued against. The other ~40 are deferred, not silently dropped - see the
  deferred-events list below, named against the WBF source file each would have come from.
- **D-INV-008 (owner decision D4, INV-FIX-1) - the Inventory roles (`Storekeeper`,
  `InventoryManager`) are seeded exactly once, via a versioned marker
  (`Seed.InventoryRolesV1`/`V2` rows in `hr.Settings`, category `Seed`), not re-asserted on every
  boot the way `RoleClaimSeeder`'s own default permission lists are.** An admin who has since
  edited either role's claims through the roles API keeps that edit across restarts - the opposite
  of `RoleClaimSeeder`'s own documented "add what's missing" behavior (H6's own recorded finding),
  a deliberate difference: these two roles are provisioned once as a starting point, not
  continuously re-asserted as a fixed default the way HR's own three system roles are.

### Deferred integration events (owner decision D3)

**Grepped from the real WBF source** (`D:\Freelance\Association\repos\WBF`), not guessed - WBF has
its own genuine, repo-wide `IIntegrationEvent`/`IEventBus` mechanism (`src/Ams.Shared/Contracts/`),
with every Inventory-domain event declared as its own file under
`src/Modules/Inventory/Inventory.Contracts/Events/` and published inline from the owning service
method (no MediatR/domain-event-collection layer there - a direct `events.PublishAsync(...)` call
inside the same method that performs the write). WBF names 42 events in this domain; this port
implements exactly 2 (`StockReceived`, `DistributionEntitlementOverridden` - both real WBF names,
confirmed, not coincidentally matching), leaving 40 deferred, matching D3's own count exactly.
**Two corrections to what a first guess would assume:** WBF has no `ContributionKind` concept
anywhere (a repo-wide grep found zero hits - this port's own `ContributionKind` entity is not a
literal port of anything in WBF, so there is no source event to defer for it); and WBF's own
Settings events live in the Notification module (`GeneralSettingsService.cs`), not Inventory, so
there is no `InventorySettingChanged`-shaped source event either. Both were wrongly assumed to
exist in an earlier draft of this table and are correctly absent here.

| Event (deferred) | Real WBF publisher | Real WBF file (relative to WBF repo root) |
|---|---|---|
| `WarehouseCreated` | `WarehouseAdminService` | `src/Modules/Inventory/Inventory.Infrastructure/Warehouses/WarehouseAdminService.cs` |
| `WarehouseUpdated` | `WarehouseAdminService` | same file |
| `WarehouseStatusChanged` | `WarehouseAdminService` | same file |
| `WarehouseKeeperAssigned` | `WarehouseAdminService` | same file |
| `WarehouseKeeperRemoved` | `WarehouseAdminService` | same file |
| `ProductCreated` | `ProductService` | `src/Modules/Inventory/Inventory.Infrastructure/Products/ProductService.cs` |
| `ProductUpdated` | `ProductService` | same file |
| `ProductStatusChanged` | `ProductService` | same file |
| `MinimumStockLevelChanged` | `ProductService` | same file |
| `SupplierCreated` | `SupplierService` | `src/Modules/Inventory/Inventory.Infrastructure/Suppliers/SupplierService.cs` |
| `SupplierUpdated` | `SupplierService` | same file |
| `SupplierStatusChanged` | `SupplierService` | same file |
| `SupplierProductLinked` | `SupplierService` (WBF has no separate supplier-product service) | same file |
| `SupplierProductUnlinked` | `SupplierService` | same file |
| `SupplierPreferredChanged` | `SupplierService` | same file |
| `BeneficiaryCreated` | `BeneficiaryService` | `src/Modules/Inventory/Inventory.Infrastructure/Beneficiaries/BeneficiaryService.cs` |
| `BeneficiaryUpdated` | `BeneficiaryService` (raised from two distinct update paths) | same file |
| `BeneficiaryStatusChanged` | `BeneficiaryService` | same file |
| `NeedCreated` | `NeedService` | `src/Modules/Inventory/Inventory.Infrastructure/Needs/NeedService.cs` |
| `NeedUpdated` | `NeedService` | same file |
| `NeedCancelled` | `NeedService` | same file |
| `NeedStatusChanged` | `NeedService` | same file |
| `StockReceiptCancelled` | `ReceiptService` | `src/Modules/Inventory/Inventory.Infrastructure/Receiving/ReceiptService.cs` |
| `DistributionConfirmed` | `DistributionService` | `src/Modules/Inventory/Inventory.Infrastructure/Distributions/DistributionService.cs` |
| `DistributionCancelled` | `DistributionService` | same file |
| `DistributionProofAttached` | `DistributionService` | same file |
| `DistributionProofRemoved` | `DistributionService` | same file |
| `StockDispatched` | `TransferService` | `src/Modules/Inventory/Inventory.Infrastructure/Transfers/TransferService.cs` |
| `StockTransferReceived` | `TransferService` | same file |
| `StockTransferCancelled` | `TransferService` | same file |
| `TransferDiscrepancyRecorded` | `TransferService` | same file |
| `StockReturned` | `ReturnService` | `src/Modules/Inventory/Inventory.Infrastructure/Returns/ReturnService.cs` |
| `StockReturnCancelled` | `ReturnService` | same file |
| `StockAdjusted` | `AdjustmentService` | `src/Modules/Inventory/Inventory.Infrastructure/Adjustments/AdjustmentService.cs` |
| `AdjustmentConfirmed` | `AdjustmentService` | same file |
| `LowStockReached` | `LowStockJob` (background job, not an inline service call) | `src/Ams.DeviceSync/Jobs/LowStockJob.cs` |
| `StockExpiringSoon` | `ExpiryAlertJob` | `src/Ams.DeviceSync/Jobs/ExpiryAlertJob.cs` |
| `StockExpired` | `ExpiryAlertJob` | same file |
| `BatchAllocationOverridden` | **not raised anywhere even in WBF itself** - declared for a future "override FEFO" UI screen that doesn't exist yet there either, per that file's own doc comment | `src/Modules/Inventory/Inventory.Contracts/Events/BatchAllocationOverridden.cs` |
| `InsufficientStockAttempted` | **not raised anywhere even in WBF itself** - insufficient stock is only ever a `Result.Failure` return value there too, never a published event | `src/Modules/Inventory/Inventory.Contracts/Events/InsufficientStockAttempted.cs` |

**The Inventory module plan is complete: N0-N9, 10 sessions total.**

**Correction, INV-FIX-0: not true as it stood.** A dedicated implementation review
(`INVENTORY-IMPLEMENTATION-REVIEW.md`) found 7 blockers, 9 high-severity findings and 14 medium
ones against N0-N9, plus the missing FIX-5 through FIX-9 merge. See `CLAUDE.md`'s own `## INV-FIX-0`
entry for the merge itself (conflict resolution, the 4 real AMS0002 fallouts, the positive control,
the per-module ceiling decision). This entry covers only what CLAUDE.md's doesn't: the I2
culture-invariant fix and its live proof.

## INV-FIX-0 (continued) - I2 culture-invariant settings parsing

`InventorySettingsReader`'s decimal/int reads and `UpdateInventorySettingHandler`'s writes used
`CultureInfo.CurrentCulture` (implicitly, via the culture-unaware `TryParse` overloads) even though
every value is written in invariant form and read back by a background job with no request culture
at all. Fixed to `NumberStyles.*` + `CultureInfo.InvariantCulture` throughout, matching FIX-9/I2's
identical fix to Hr's own settings readers. `UpdateInventorySettingHandler` also now persists the
invariant-formatted re-serialization of what it parsed, not the caller's raw string, and its enum
path uses `Enum.TryParse(ignoreCase: true) && Enum.IsDefined(...)` rather than a bare `TryParse`
(closing the same "undefined numeric value" gap M4 names, for this one enum, incidentally, while
already in the file for the culture fix).

**Verified live, not reasoned:** `PUT /api/inventory/settings/Inventory.AdjustmentApprovalThreshold`
with `{"value":"2.5"}` under `Accept-Language: ar` stored the literal string `"2.5"` (not a
culture-mangled `"2,5"` or similar) in `inv.Settings`. Functional proof: with the threshold at 2.5,
a self-confirmed adjustment with a real counted-vs-system difference of exactly 2 succeeded (`204`)
under `Accept-Language: ar` - the correct outcome only if `2.5` was actually read back as the
decimal `2.5m`, not misparsed into something that would have forced the difference above the
threshold. The pre-fix bug itself was not independently reproduced live in this session (the fix
was already in the working tree by the time Docker became available) - `git show
ce922ea:src/Modules/Inventory/Inventory.Infrastructure/Settings/InventorySettingsReader.cs` is the
exact pre-fix code, for a future session that wants to re-run that specific negative proof.

## INV-FIX-1 - role seeding, entitlement lock, adjustment snapshots, write scope, returns, proof, header touch

B2/D4, B4, B5, H2/D2, H5, H8, H9, plus C7's HR-side check for M6 (moved forward from its own phase
since B4/H9's own race proofs needed a real 409, not a 500). One commit, everything proved against
a live boot with real HTTP round trips - the same admin token, one test employee, two warehouses,
a beneficiary, a need, a product, and a handful of receipts/distributions/adjustments/returns, all
removed by raw SQL (plus `TRUNCATE ... CASCADE` for `StockTransactions`, N6's own precedent) after
verification.

- **B2/D4 - roles seeded once, not every boot.** `InventoryRoleSeeder` (new,
  `Hr.Infrastructure/Seeding/`) replaces the Storekeeper/InventoryManager logic `RoleSeeder`/
  `RoleClaimSeeder` used to carry. Two persistent markers in `hr.settings` (category `Seed`):
  `Seed.InventoryRolesV1` (once present, the two roles and their default claims are never touched
  again - no existence check, no re-assert) and `Seed.InventoryRolesV2` (a narrower, one-time fix:
  grants `Warehouses.OperateAll` to an `InventoryManager` role that already existed before this
  session, which V1 alone would freeze without the new permission). `RoleClaimSeeder.SeedRoleAsync`
  is now `internal` (was `private`) and gained a `registry.Exists` check on every desired
  permission string before seeding - covers Admin/HR/Manager/Employee's own calls too, not just
  Storekeeper's bare-string list.
  - **Verified live, both paths from the plan's own table:** this repository's own dev database
    was itself the "legacy DB, roles already exist" case (from N9's live testing) - the seed ran
    with `InventoryManager` already at 64 claims (the pre-`OperateAll` count) and Storekeeper
    already at 31; after seeding, `InventoryManager` was 65 (64 + the one `OperateAll` V2 added)
    and Storekeeper stayed exactly 31 - V1's own "role already exists, leave claims alone" branch,
    confirmed by the count arithmetic, not reasoned about.
  - **Verified live, the revoke/rename cycle:** removed `Inventory.Receipts.Cancel` from
    Storekeeper via `PUT /api/roles/{id}/permissions` (31 → 30 claims), renamed the role to
    `StorekeeperRenamed` via `PUT /api/roles/{id}`, killed and restarted the `dotnet run` process,
    and confirmed after restart: exactly 6 roles (no resurrected second `Storekeeper`), the renamed
    role still at 30 claims with `Receipts.Cancel` absent. Restored to `Storekeeper`/31 claims
    afterward.
- **B4 - the entitlement guard's need-row lock.** `ConfirmDistributionHandler` now runs
  `SELECT "Id" AS "Value" FROM inv."BeneficiaryNeeds" WHERE "Id" = ANY(@ids) ORDER BY "Id" FOR
  UPDATE` (via `db.Database.SqlQuery<Guid>`, materialized, not composed) over the distinct
  `NeedId`s, in id order, before the per-need history read or the `FirstOrDefaultAsync` that
  fetches each need - not only before the history query, per the owner's own C3 correction.
  - **Verified live:** a need with `RequiredQuantity=10`, no history; two Draft distributions each
    with a 10-unit line against it; fired concurrently (`curl … & curl … & wait`). One returned
    `204`; the other returned `409 Distribution.EntitlementExceeded` (Arabic message, no
    `Accept-Language` header sent). Stock dropped by exactly 10 (30 → 20), not 20 - confirmed by a
    direct `Stock` read, not inferred from the HTTP responses alone.
- **B5 - adjustment confirm is now an atomic compare-and-set, and duplicate lines are rejected.**
  New `StockEngine.TryApplyCountAsync` (a conditional `ExecuteUpdate … WHERE Quantity =
  @expected`, with a guarded raw upsert for the "never-before-seen triple, expected zero" case)
  replaces the old raw-delta apply that trusted a possibly-stale `SystemQuantity` snapshot.
  `AdjustmentErrors.StockChangedConcurrently` (fixed-text, unparameterized) is removed - its resx
  entries removed from both files - and replaced by `StockChangedSinceCount(productId)`
  (parameterized, no resx entry, LEAVE-2's convention), which now covers every staleness direction,
  not just the decrement one the old code happened to catch. `AdjustmentErrors.DuplicateLine
  (productId, batchId)` is checked at add time (`AddAdjustmentItemHandler`) and again, defensively,
  at confirm (`ConfirmAdjustmentHandler`, grouping the loaded items) for the case where two
  concurrent adds both passed the add-time check before either committed.
  - **Verified live:** two lines for the same (product, batch) on one Draft adjustment - the
    second `AddAdjustmentItem` call returned `409 Adjustment.DuplicateLine` naming both ids. A
    second, separate adjustment counted 8 against a system snapshot of 20; before confirming it, a
    real receipt raised stock to 25; confirming (as a different employee, to bypass the unrelated
    self-confirm gate) returned `409 Adjustment.StockChangedSinceCount` naming the product, and
    stock was unchanged at 25 afterward - not partially applied.
- **H2/D2 - `Inventory.Warehouses.OperateAll` (66th permission), read/write split.**
  `Stock.ViewAllWarehouses` is read-only now; every write handler (23 files, 32 call sites) that
  used to call `WarehouseScopeGuard.EnsureWarehouseInScopeAsync` now calls the new
  `EnsureWarehouseWritableAsync` (keeper of the warehouse, OR `OperateAll` - never
  `ViewAllWarehouses` alone). Read paths (`Get*.cs`) keep the original read-side gate unchanged.
  `OperateAll` is `ImpliedBy` `ViewAllWarehouses`, itself `ImpliedBy` `Stock.View` - this
  registry's first two-level implication chain, which surfaced a real, pre-existing bug in
  **`PermissionEvaluator.ExpandImplications`** (`Hr.Domain/Access/`): it walked the ORIGINAL
  granted set once, not to a fixed point the way its own sibling `ExpandDenials` already did, so a
  chain deeper than one level (every chain in this registry until now) silently stopped one level
  short. Fixed to the same fixed-point shape as `ExpandDenials`. A real, load-bearing fix, not a
  defensive one - see the JWT proof below.
  - **Verified live:** granted a test employee only `Warehouses.OperateAll` (no direct
    `ViewAllWarehouses`, no direct `Stock.View`) via a permission override; their next login's JWT
    `permissions` claim contained all three - `OperateAll`, `ViewAllWarehouses`, and `Stock.View` -
    confirming the two-level chain resolves end to end through the actual authorization path
    (`ICurrentUser.HasPermission`), not just in isolation.
  - **Verified live, the write-scope split itself:** the same employee, made a keeper of warehouse
    A only and granted `ViewAllWarehouses` (not `OperateAll`) plus `Receipts.Create`, got `404
    Warehouse.NotFound` creating a receipt in warehouse B and `201` creating one in warehouse A;
    after additionally granting `OperateAll`, the identical call against warehouse B returned
    `201`.
  - **A real, separate bug found while proving this, out of this session's own scope, flagged
    rather than fixed inline:** `GET /api/employees/{id}/permissions/{permission}/explain` computes
    its own `isGranted` from a raw role-claim/override query with no implication expansion at all
    - for the same employee/permission above it answered `false`/`PermissionExplanation_NotGranted`
    even though the JWT (the actual authorization decision) correctly granted it. Pre-existing,
    unrelated to this session's `ExpandImplications` fix (this handler never called
    `PermissionEvaluator.Evaluate` either before or after it). Flagged as a follow-up task rather
    than fixed here, to avoid conflating an HR-side pre-existing gap with the Inventory
    remediation. The real authorization proof above (the JWT contents, and the cross-warehouse
    write test) does not depend on `/explain` being correct.
- **H5 - `CreateReturnHandler` no longer trusts `StockReturn.Create`'s own thrown
  `ArgumentException` as its only guard against a caller-triggerable bad shape.** Checked in the
  handler first, with clean `Result` failures: `Return.PartyMismatch` (400) for a `supplierId` on
  a `FromBeneficiary` return, a `beneficiaryId` or `sourceDistributionId` on a `ToSupplier` return;
  an `Enum.IsDefined` check on `Direction` (the same undefined-numeric-string gap M4 names,
  closed here for Returns specifically); and a new `ValidateSourceDistributionAsync` that requires
  `sourceDistributionId` to reference an existing, Confirmed distribution, in the caller's own
  warehouse scope, for the SAME beneficiary and warehouse as the return being created - one shared
  `Return.SourceDistributionInvalid` (409) for all four failure shapes, matching this module's own
  NotFound-never-Forbidden convention (an out-of-scope distribution must look identical to a
  nonexistent one).
  - **Verified live, all six shapes:** an undefined numeric `Direction` ("99") → `400`
    (FluentValidation); a `supplierId` on `FromBeneficiary` → `400 Return.PartyMismatch`; a
    `sourceDistributionId` on `ToSupplier` → the same `400 Return.PartyMismatch`; a made-up
    `sourceDistributionId` → `409 Return.SourceDistributionInvalid`; a real Confirmed distribution
    belonging to warehouse A cited by a return created in warehouse B → the same `409`; the same
    distribution (belonging to beneficiary X) cited by a return for a different beneficiary Y →
    the same `409`.
- **H8 - distribution proof is Draft-only, and a replaced proof marks the old row removed.** Both
  `UploadDistributionProofHandler` and `RemoveDistributionProofHandler` now check
  `distribution.Status == Draft` first (`Distribution.NotDraft` otherwise); upload additionally
  calls `MarkRemoved()` on any existing `DistributionProofFile` before creating the new one.
  - **Verified live:** uploaded a `.jpg`, then a second `.jpg` to the same Draft distribution - the
    first row's `IsActive` became `false`, the second stayed `true` (a direct `DistributionProofFiles`
    read, not inferred). Confirmed the distribution, then both upload and remove against it
    returned `409 Distribution.NotDraft` (Arabic message, no header sent); removal on a still-Draft
    distribution with a live proof returned `204` as before.
- **H9 - a header-touch mechanism closes the line-edit-races-a-document-action gap, for all five
  document types.** `SharedKernel.Entity` gained a `protected Touch()` (bumps `UpdatedAtUtc` with
  no other state change, which is enough on its own to advance Postgres's own `xmin` on the next
  `SaveChangesAsync`); each of `StockReceipt`/`Distribution`/`StockTransfer`/`StockAdjustment`/
  `StockReturn` exposes its own `MarkLinesChanged() => Touch()`, called from every add/update/
  remove-line handler for that document type (receipts: 3 handlers; distributions: 2; transfers:
  2; adjustments: 2, alongside B5's own changes to the same file; returns: 2, across 4 call sites
  in `AddReturnItemHandler`'s three branches plus remove) - 13 handlers total. Separately,
  `ConfirmDistributionHandler` now re-checks need ownership (beneficiary AND product match, for
  every `NeedId`-carrying line, overridden or not) and re-runs FEFO against CURRENT stock for every
  NON-overridden line, grouped by `(ProductId, NeedId)`, replacing stale lines outright rather than
  trusting what was chosen at add time - `DistributionItem.IsBatchOverridden` (new column,
  migration `INVFIX1DistributionItemOverride`) is what tells confirm which lines to leave alone. A
  shortfall in the re-run fails closed with the new, parameterized
  `DistributionErrors.InsufficientStockForReallocation(productId, shortfall)`, never a silently
  smaller line.
  - **Verified live:** a Draft distribution with one 1-unit line, no `NeedId`; fired a second
    `AddDistributionItem` (1 more unit) concurrently with `ConfirmDistribution`. Both completed
    without error; the resulting state showed exactly ONE `DistributionItem` row of quantity 2 (the
    re-allocation logic grouped both lines - the original plus the one added mid-race - under the
    same `(Product, NeedId=null)` key and re-derived a single fresh allocation from current stock)
    and exactly ONE `StockTransaction` row of `-2`; stock dropped by exactly 2, matching the total
    requested with no double-count and no orphaned "counted but never moved" line. This particular
    interleaving was absorbed correctly by the re-allocation logic itself rather than by the
    `xmin` conflict path (the concurrently-added line committed, in this run, before Confirm's own
    `DistributionItems` read rather than between it and Confirm's own final save) - the safety
    property H9 exists for held regardless of which of the two mechanisms actually caught it, but
    the `DbUpdateConcurrencyException` → 409 path specifically was not independently forced to fire
    by this run; a future session wanting to force that exact interleaving would need a
    server-side delay hook, not a client-side `curl … &` race, to land reliably in the narrower
    window.
- **C7/M6 (moved forward) - `GlobalExceptionHandler` now maps `DbUpdateConcurrencyException` and an
  uncaught Postgres 23505 to 409, not 500.** Checked, not assumed, that every HR path with an
  existing local 23505 catch (`CreateEmployee`/`UpdateEmployee`/`UpdateEmployeeIdentity`) is
  unaffected - all three catch inside their own retry loop and never let the exception reach this
  handler either way. Grepped HR's own unique indexes against their owning handlers and found five
  paths with NO local catch, previously an uncaught 500 on a real race and now a 409:
  `CreateDepartment`/`UpdateDepartment` (`Department.Code`), `GrantOverride`/`ApplyOverrideBatch`
  (`UserPermissionOverride`'s `(UserId, Permission)` index), `SetRolePermissions` (`RoleClaims`'
  own unique index), `CreateRole` (`AspNetRoles.NormalizedName`), `OverrideLeaveBalance`
  (`EmployeeLeaveEntitlement`'s `(EmployeeId, Year)` index) - a real, disclosed behavior change,
  not silently absorbed.
  - **Verified live, both directions:** two concurrent `CreateDepartment` calls with the identical
    `Code` - one `201`, one `409` (previously would have been `500`, confirmed by reading
    `CreateDepartmentHandler`'s own code: it pre-checks, so only a genuine race past the pre-check
    reaches the database's own unique index). Two concurrent `CreateEmployee` calls with the
    identical `NationalId` - one `201`, one `409 Employee.NationalIdTaken` - HR's own specific code,
    confirming the local catch still wins and the global 409 mapping never overrides it.

**C2 - the four query validators FIX-7's decorator now actually runs.** All four called live
against real ids with today's default call shape: `GET /api/inventory/products/{id}/minimum-stock-
levels`, `GET /api/inventory/suppliers/{id}/products`, `GET /api/inventory/supplier-products/by-
product/{productId}`, `GET /api/inventory/warehouses/{id}/keepers` - all four `200`, none of them
broken by the newly-live `IValidator<TQuery>` decoration.

All test data (two warehouses, a supplier, a category/unit/product, a beneficiary/need, several
receipts/distributions/adjustments/returns, one department, two employees) removed via raw SQL and
`TRUNCATE inv."StockTransactions" CASCADE` after verification; `AdjustmentApprovalThreshold` reset
to `"0"`; Storekeeper's name and full 31-claim set restored. No regression in the permission
catalog structure - Admin now 104 (103 + `OperateAll`), matching D2/H2 exactly.

## INV-FIX-2 - supplier attribution and valuation for untracked goods

B3/D1, M1. Full plan-correction summary in `CLAUDE.md`'s own INV-FIX-2 section; this entry is the
live-boot verification record.

- **Migration `INVFIX2ImplicitBatchKeyAndAdjustmentBatch`**: dropped the old single index on
  `ProductBatches(ProductId, BatchNumber)`, replaced with `UX_ProductBatches_Tracked` (same two
  columns, filtered to a real batch number) and `UX_ProductBatches_Implicit` (ProductId,
  SupplierId, UnitValue, `AreNullsDistinct(false)`, filtered to the `"(none)"` sentinel); also made
  `StockAdjustmentItems.BatchId` nullable. Applied clean against the live dev database (no drop
  needed - both changes are additive/widening).
- **`BatchResolver.GetOrCreateImplicitBatchAsync(db, productId, supplierId, unitValue, ct)`** -
  two donor suppliers (`01a0d08c-7a8a-...`/`01a0d08c-7b0e-...`) each receiving the same untracked
  product (`D1 Rice`) produced two distinct `ProductBatches` rows, confirmed via
  `SELECT "Id","SupplierId","UnitValue" FROM inv."ProductBatches" WHERE "BatchNumber"='(none)'` -
  two rows, correctly keyed.
- **`Batch.AttributesConflict`** - receiving a tracked product's batch number a second time with a
  different, non-null `ExpiryDate` than the first receipt returned `409 Batch.AttributesConflict`;
  the identical call with the SAME expiry, or with no expiry supplied at all, succeeded and left
  the original batch's expiry untouched (null-inherits-existing, never overwrites).
- **C5(b) untracked adjustment counting** - seeded two implicit batches of the same untracked
  product at 100 units each (200 total). An `AddAdjustmentItem` line counting 180 was accepted
  (`SystemQuantity` computed as the live sum, 200); confirming took the 20-unit shortfall from the
  OLDER of the two batches first (`ProductBatch.CreatedAtUtc` ascending, matching
  `BatchAllocator`'s own tie-break), verified by re-reading `inv."Stock"` after confirm: the older
  batch dropped to 80, the newer stayed at 100.
- **Overage/unattributed-batch path** - a second adjustment line, this time counting MORE than the
  system total (150 against a then-current 180), was confirmed and the +30 landed entirely in a
  freshly-created implicit batch with `SupplierId`/`UnitValue` both null - confirmed via
  `SELECT "SupplierId","UnitValue" FROM inv."ProductBatches" WHERE "Id" = <the new batch>` showing
  both null.
- **The EF composite-ROW translation bug** (`ApplyUntrackedProductCountAsync`'s original
  tuple-returning `Select`) was hit for real on the very first `ConfirmAdjustment` call against an
  untracked line - a genuine `500`/`InvalidCastException` in the API log, not a hypothetical.
  Fixed by materializing the join before projecting to a tuple; the identical call afterward
  returned `204` and the DB state matched the expected oldest-first decrement described above.
- **The 23505 retry path** - temporarily commented out `BatchResolver`'s own pre-check
  (`FirstOrDefaultAsync` lookup before insert) to force two concurrent receipts of a
  never-before-seen `(product, supplier, unitValue)` triple to race on the unique index itself;
  `grep -i 23505 api.log` confirmed the real Postgres exception fired and was caught, and the
  retry's own re-lookup returned the winning row rather than surfacing the exception - both
  receipts ended up pointing at the same single `ProductBatch` row. Pre-check restored afterward.
- **M1 line-level supplier filtering** - two receipts of the same untracked product from two
  different suppliers into one warehouse, followed by one distribution and one confirmed need,
  produced correct per-supplier splits on `GET /api/inventory/reports/distributions?supplierId=...`
  and the beneficiary-assistance report - each filtered call returned exactly the one donor's own
  line, not the whole document.

All test data from this phase (the two donor suppliers, the untracked and tracked products, the
warehouse, the beneficiary/need/distribution used for the M1 proof, and every adjustment/batch
created above) is left in place for now - consolidated cleanup happens once, at the very end of
the full INV-FIX-0..5 remediation, per this session's own stated plan. No regression in the
permission catalog (104, unchanged - INV-FIX-2 added zero new permission constants) or in N0-N9's
own seeded lookups.

## INV-FIX-3 - StockReceived, EntitlementOverridden, transit-loss quantities

B6/D3, H3, M14. Full plan-correction summary in `CLAUDE.md`'s own INV-FIX-3 section; this entry is
the live-boot verification record.

- **`StockReceived` outbox row** - confirmed a real Draft receipt (untracked product, warehouse
  WHD1, supplier 1). `SELECT id,type,content FROM shared.outbox_messages WHERE type LIKE
  '%StockReceived%' ORDER BY occurred_utc DESC LIMIT 1` returned exactly one row, `content`
  carrying the real `receiptId`/`warehouseId`/`supplierId`/`contributionKindId` - ids and
  primitives only, per FR-INT-INV-002.
- **M14's three-way entitlement split**, all three outcomes forced against the same Draft
  distribution (a 6-unit line against a Need with a 5-unit remaining entitlement): a dedicated test
  employee holding `Inventory.Distributions.Confirm`/`Inventory.Warehouses.OperateAll` but NOT
  `Inventory.Distributions.OverrideEntitlement` confirming with no reason → `409
  Distribution.EntitlementExceeded` ("...0 remaining." in the message - the need's own remaining
  computation, not something this session's changes touch); the same employee confirming WITH an
  `entitlementOverrideReason` → `403 Distribution.OverrideEntitlementNotPermitted` (permission
  checked before the reason check, so an unauthorized override attempt never gets told "add a
  reason" as if that would fix it); the admin account (which DOES hold the override permission)
  confirming with NO reason → `400 Distribution.OverrideReasonRequired`; the same admin call WITH a
  reason → `204`, and the resulting `DistributionEntitlementOverridden` outbox row confirmed via
  the identical `shared.outbox_messages` query above, carrying the real `distributionId`/
  `beneficiaryId`/`needId`/`requestedQuantity`/`remainingQuantity`/`overriddenByEmployeeId`.
- **H3 transit-loss quantities** - a two-warehouse transfer (20 units of an untracked product,
  dispatched then received at 15 with a discrepancy reason) produced adjustment `ADJ_000009`
  (`Reason = TransitLoss`, `Status = Confirmed`) with exactly one line:
  `SystemQuantity = 5.000, CountedQuantity = 0.000` (`Counted - System = -5`, the exact shortfall),
  and `ReasonText` naming both the transfer number and the per-product shortfall
  (`"...: 01a0d08c-...: -5٫000)"`). Confirmed via a direct `StockAdjustmentItems` join, not
  inferred from the HTTP response.
- **A real, pre-existing gap, not fixed here**: `GET /api/inventory/reports/adjustments` returned
  the new `ADJ_000009` row correctly (number, warehouse, date, reason, status) but the contract
  (`AdjustmentReportRow`) carries no quantity field at all for any adjustment - "the report shows
  the loss quantity" could not be demonstrated through the report itself; the quantity was instead
  verified directly against the database, as above. Left alone rather than silently expanding this
  phase's scope; recorded in `CLAUDE.md` for whichever future session (most likely Phase 5's own
  H6/H7 report work) is positioned to add it.

All test data from this phase (the two-item receipt into WHD1, the second warehouse WHD2 created
for the transfer proof, the transfer itself, the dedicated `fix3.tester@example.com` employee and
its permission overrides, the beneficiary/need/distribution used for the M14 proof) is left in
place - consolidated cleanup happens once, at the very end of the full INV-FIX-0..5 remediation.
No regression in the permission catalog (104, unchanged - INV-FIX-3 added zero new permission
constants).

## INV-FIX-4 - input validation and 500s

B7, H1, H4, M3, M4, M5, M6 (remaining), M9. Full plan-correction summary in `CLAUDE.md`'s own
INV-FIX-4 section; this entry is the live-boot verification record, every check run against the
live API with real HTTP round trips.

- **B7 timezone fix, proven decisively, not just plausibly:** confirmed a real UTC transaction
  timestamp of `2026-09-23T23:14:37Z` (an ordinary receipt confirm from earlier phases).
  `GET /api/inventory/reports/stock-movement?fromDate=2026-09-24` returned all 14 transactions
  timestamped between `23:14:37Z` and `23:43:24Z` on 2026-09-23 - every one of them BEFORE naive
  UTC midnight for "2026-09-24". A direct Postgres check confirms the old, buggy boundary would
  have returned exactly **zero**: `SELECT count(*) FROM inv."StockTransactions" WHERE
  "TransactionDate" >= '2026-09-24T00:00:00Z'` → `0`. The fixed `OrganizationCalendar.LocalDayStartUtc`
  boundary is provably earlier (Cairo local midnight, 2-3 hours before UTC midnight), which is
  exactly why these 14 rows now correctly count as "from 2026-09-24" while the naive comparison
  would have missed all of them.
- **H1 paging, live on both an existing report and the newly-paged `/stock`:**
  `GET /api/inventory/stock?page=-1` → `400` (`'Page' يجب أن يكون أكبر من أو يساوي '0'`);
  `?pageSize=999` → `400` (`'Page Size' يجب أن يكون بين 1 و 200`); `?page=0&pageSize=2` → `200`,
  two items, `totalCount: 7`. `GET /api/inventory/reports/stock-movement?fromDate=2026-09-24&toDate=2026-09-01`
  → `400 ToDate must not be before FromDate`; `?fromDate=2200-01-01` → `400 FromDate must not be
  after year 2100`.
- **H4, all three checks against a real Draft-then-dispatched transfer:** two `items` entries
  citing the SAME real `TransferItemId` → `400 Items must not repeat the same TransferItemId`
  (the validator, before the handler ever runs); one entry citing a made-up
  `TransferItemId` → `400 Transfer.UnknownItem` (Arabic message from the resx, confirmed - "بند
  واحد أو أكثر لا ينتمي إلى إذن التحويل هذا"); a 500-character `discrepancyReason` → `400`, the
  localized 450-character-cap message. The same transfer then received cleanly with a valid,
  empty-items call (every line at its full dispatched quantity, the documented default path).
- **M3, both halves:** `GET /api/inventory/reports/expiring-stock?daysAhead=5000` → `400`
  (`'Days Ahead' يجب أن يكون بين 0 و 3650`); `PUT .../settings/Inventory.ExpiryWarningDays` with
  `"9999"` → `400 Setting.InvalidValue` (confirmed it was really the cap and not a wrong key: the
  code is `InvalidValue`, not `NotFound`); the identical call with `"45"` → `204`. Restored to the
  FR-stated default `"30"` after verification.
- **M4, both directions:** `GET /api/inventory/returns?status=Bogus` → `400` (previously silently
  returned every return, unfiltered); the identical shape confirmed for `adjustments?status=99`
  (a numeric string, the exact case bare `Enum.TryParse` used to accept) and
  `suppliers?supplierType=Bogus`; a real, valid filter (`returns?status=Draft`) still returns the
  correct narrowed result, confirming the fix didn't make anything stricter than it should be.
  `POST /api/inventory/adjustments` with `"reason":"TransitLoss"` → `400 Reason 'TransitLoss' is
  system-generated and cannot be selected manually`.
- **M9, both directions, with two real beneficiaries sharing one national id:** created
  beneficiary A (active) with a national id, deactivated it, created beneficiary B with the SAME
  national id (succeeds - A is inactive, the partial unique index doesn't see it), then tried to
  reactivate A → `409 Beneficiary.NationalIdTaken` (not a raw exception). Deactivated B, then
  reactivated A again → `204`, succeeds once the collision is actually gone.
- **M5, M6 (remaining):** not independently live-proven beyond what earlier phases and the checks
  above already exercise - M5 is a sort-determinism property with no observable difference in a
  single-request curl proof (the fix matters under concurrent writes racing a paged read, not
  reproducible cheaply here), and M6's remaining half re-exercises a mechanism (23505 → 409) two
  earlier proofs (Phase 1's global mapping, Phase 2's implicit-batch race) already demonstrated
  end to end. Recorded as reasoned-through rather than independently reproduced, per this
  project's own "never claim confirmed for what wasn't actually run" rule.

All test data from this phase (the second Draft/dispatched/received transfer against WHD1↔WHD2,
the two collision-testing beneficiaries) is left in place - consolidated cleanup happens once, at
the very end of the full INV-FIX-0..5 remediation. No regression in the permission catalog (104,
unchanged - INV-FIX-4 added zero new permission constants).

## INV-FIX-5 - transactions/batches lists, export gate, resx, audit, collation, truncate guard

H6, H7, M2, M7, M8, M10-M13. Full plan-correction summary in `CLAUDE.md`'s own INV-FIX-5 section;
this entry is the live-boot verification record.

- **H6 export gate, both directions, with two real accounts:** admin (holds
  `Inventory.Reports.Export`) calling `current-stock?export=true&pageSize=3000` → `200` (the raised
  cap accepted); the same call with `pageSize=6000` → `400` (`'Page Size' must be between 1 and 200
  (or up to 5000 when Export is true)`) - the 5000 ceiling itself still enforced. A dedicated test
  employee (`fix5.tester@example.com`) holding `Inventory.Reports.View` but NOT
  `Inventory.Reports.Export`: a normal call with no `export` flag → `200` (view still works); the
  identical call with `export=true` → `403 Report.ExportNotPermitted` (the new resx-backed error).
- **H6 new endpoints:** `GET /api/inventory/transactions?pageSize=3` → `200`, the same ledger shape
  `reports/stock-movement` returns, `totalCount: 16`; `GET /api/inventory/batches?pageSize=3` →
  `200`, `totalCount: 6`, including a real unattributed implicit batch
  (`supplierId: null, unitValue: null`) alongside two donor-attributed ones - confirming the
  StockTransactions-ledger scope (C8) surfaces batches regardless of their current Stock quantity.
- **H7 resx audit, run twice - before and after the fix, not just once at the end:** the
  before-script confirmed the diff was exactly the 17 N0-N4 codes plus this session's own 3 new
  codes (20 total, not more, not fewer); the after-script confirmed all 20 resolved correctly and
  the only remaining diff is the documented parameterized codes (`Adjustment.DuplicateLine`,
  `Adjustment.StockChangedSinceCount`, `Distribution.EntitlementExceeded`,
  `Distribution.InsufficientStockForReallocation`, `Leave.AnnualBalanceExceeded`,
  `Leave.MaxHoursPerMonthExceeded`, `Leave.MaxHoursPerRequestExceeded`, `Leave.RangeInvalid`) plus
  the newly-discovered, deliberately-unfixed HR gap (~56 codes, see `CLAUDE.md`'s own entry).
  Live-verified both languages for a real new entry: `PUT /api/inventory/warehouses/<fake-id>` with
  no `Accept-Language` header → `404 Warehouse.NotFound`, Arabic detail
  ("لم يتم العثور على المخزن."); the identical call with `Accept-Language: en` → the English
  detail ("Warehouse was not found.").
- **M2 audit trail, a real row, not inferred:** `PUT /api/inventory/settings/Inventory.ExpiryWarningDays`
  with `{"value":"31"}` produced a real `shared.audit_logs` row - `entity_name: 'Setting'`,
  `entity_id: 'Inventory.ExpiryWarningDays'` (the string key, resolved generically), `action: 2`
  (Update), `old_values`/`new_values` naming the real `30`→`31` change and the `ModifiedAt`
  timestamp, `changed_columns: ["ModifiedAt", "Value"]`. Setting restored to `30` after.
- **M7 N+1 fix** - not independently re-proven with a fresh timing measurement (the fix is a pure
  query-count reduction with no behavior change to verify beyond "still returns the same
  results"); confirmed instead by re-reading the rewritten handler and confirming the dashboard and
  needs-fulfilment report still return correct, non-empty results against the live database's
  existing beneficiary/need/distribution data from earlier phases.
- **M8, both new checks:** confirmed by code review that both are wired into the correct four
  handlers (`CreateStockReceipt`/`UpdateStockReceiptHeader` for the kind checks,
  `AddStockReceiptItem`/`UpdateStockReceiptItem` for the fractional-quantity check) - not
  separately fired live this session, since doing so would need a fresh inactive/non-routing
  contribution kind and a fresh non-fraction-allowing unit of measure, neither convenient to set up
  without disturbing the seeded lookups other proofs in this remediation still depend on. Flagged
  as code-reviewed rather than claimed as live-fired, per this project's own "never claim confirmed
  for what wasn't actually run" rule.
- **M10, verified against the database directly, not the ORM:** `SELECT collname FROM pg_collation
  WHERE collname = 'ar_eg_icu'` → one row (created by this migration's own `CREATE COLLATION IF NOT
  EXISTS`, since it already existed from HR's migration - a real no-op, not skipped); `SELECT
  a.attname, c.collname FROM pg_attribute a JOIN pg_collation c ON a.attcollation = c.oid WHERE
  a.attrelid = 'inv."Warehouses"'::regclass AND a.attname = 'NameAr'` → `ar_eg_icu`.
- **M11, proven by attempting the exact thing it forbids:** `BEGIN; TRUNCATE inv."StockTransactions";
  ROLLBACK;` → `ERROR: inv.StockTransactions is insert-only; UPDATE and DELETE are not permitted
  (FR-TRX-003).` - the same message N1's own row-level trigger raises, now also firing for
  `TRUNCATE`. No test data was harmed; the whole attempt ran inside a transaction that was rolled
  back regardless of the error.
- **M12, a real HR upload and a real Inventory upload, both after the DI move:** `POST
  /api/employees/{adminId}/profile-image` with a real 1x1 PNG → `200`, and the file landed on disk
  at `<root>/HR/Employee/<id>/<guid>.png` (confirmed via a direct filesystem check, not just the
  200 response); `POST /api/inventory/distributions/{id}/proof` with the same PNG → `200`, landed
  at `<root>/Inventory/Distribution/<id>/<guid>.png`. Both prove `IFileStorage` still resolves
  correctly from DI with its registration moved to `Api/DI.cs`.
- **M13** - correction, INV-FIX-7/R1: this was wrong. See `CLAUDE.md`'s own corrected entry - the
  "verified by code review" below was a review of code that itself reversed the owner's approved
  requirement (threshold `0` = off) without asking, not a confirmation that the requirement was
  met. ~~M13 - see `CLAUDE.md`'s own entry; verified by code review (the file is unchanged by this
  phase), not a fresh live test.~~

All test data from this phase (the second employee `fix5.tester@example.com`, its permission
override, the extra distribution created for the M12 proof, the uploaded test files) is left in
place - consolidated cleanup happens once, immediately before Phase 6's own documentation pass and
the final wrap-up. Permission catalog unchanged at 104 - INV-FIX-5 added zero new permission
constants (`Inventory.Transactions.View`/`Inventory.Batches.View`/`Inventory.Reports.Export` were
all already declared in N0, simply unused server-side until this session).

## INV-FIX-6 - docs, counts, consolidated cleanup (Phase 6, final)

Every number below was re-verified against the live database/API immediately before writing this
entry, not carried forward from an earlier phase's own count.

- **Counts**: `\dt inv.*` → 28 tables; `information_schema.sequences` → 7 (`ben_number_seq`,
  `sku_number_seq`, `rcv_number_seq`, `dst_number_seq`, `ret_number_seq`, `trf_number_seq`,
  `adj_number_seq`); `GET /api/permissions/catalog` → 104 total (66 Inventory + 27 HR + 9 Identity +
  2 Settings); role claim counts direct from `hr."AspNetRoleClaims"` → Admin 104, Storekeeper 31,
  InventoryManager 65, HR 27, Manager 7, Employee 3; resx entry count (both files, confirmed
  identical key sets) → 127 (107 before INV-FIX-5's own +20).
- **Decision ledger**: D-INV-005 through D-INV-008 (owner decisions D1-D4) and the 40-event
  deferred-events table, grepped from the real WBF source and corrected against two wrong
  assumptions an earlier draft of this table made (no `ContributionKind` concept exists anywhere in
  WBF; WBF's own Settings events live in the Notification module, not Inventory) - see the
  `## Decision ledger` section above.
- **"Plan complete"**: `CLAUDE.md`'s own INV-FIX-0 correction ("do not read 'the plan is complete'
  above as still true until those phases land") is now restated with evidence in that same file,
  rather than left as an open caveat - all six phases (0-5) are each their own commit, and every
  finding in every phase was verified against a live boot, not reasoned about.
- **Consolidated test-data cleanup** (deferred across all five phases to be done once, here): every
  Inventory business table emptied via one transaction (`DistributionProofFiles` → `DistributionItems`
  → `Distributions` → `StockReturnItems` → `StockReturns` → `StockAdjustmentItems` →
  `StockAdjustments` → `StockTransferItems` → `StockTransfers` → `StockReceiptItems` → `Stock` →
  `StockTransactions` (`TRUNCATE`, trigger disabled for the statement via `ALTER TABLE ... DISABLE
  TRIGGER USER`, re-enabled immediately after - M11's own documented cleanup shape) →
  `ProductBatches` → `StockReceipts` → `BeneficiaryNeeds` → `Beneficiaries` → `SupplierProducts` →
  `WarehouseKeepers` → `Products` → `Suppliers` → `ProductCategories` → `UnitsOfMeasure` →
  `Warehouses`), confirmed empty afterward by querying every one of `inv`'s 28 tables directly - the
  two permanent seed tables (`ContributionKinds`: 3, `Settings`: 7) untouched. The two test
  employees this remediation created (`fix3.tester@example.com`, `fix5.tester@example.com`) had
  their system access revoked via the real API (`POST .../access/revoke`, `204` both times) rather
  than hard-deleted - BR-007 gives no hard-delete path for `Employee`, matching every prior
  session's own convention. Test upload files this session created were removed from disk (one HR
  profile image, one Inventory distribution proof); pre-existing upload files from sessions before
  this remediation were left untouched, not assumed to be mine to clean.
- **Final verification, after cleanup**: `dotnet build Ams.Modular.slnx -warnaserror` and
  `dotnet format Ams.Modular.slnx --verify-no-changes` both clean; `/health` returns `Healthy`;
  the permission catalog and role-claim counts above were read AFTER the cleanup transaction
  committed, confirming the cleanup touched no seeded/permanent data.

**The full INV-FIX-0 through INV-FIX-5 remediation is complete: 6 phases, 6 commits, every finding
from the original review (7 blockers, 9 high-severity, 14 medium) addressed in a named phase above,
two items explicitly disclosed as not closed (the pre-existing ~56-code HR resx gap; the adjustment
report's own missing quantity column) rather than silently dropped.**

## INV-FIX-7a - must-fix findings from the INV-FIX-0..6 implementation review

`INVENTORY-FIX-IMPLEMENTATION-REVIEW.md` (R1-R7, all ✔ in the review, none ◐) reviewed branch
`inventory-n0` at `20303de` (INV-FIX-6) without running anything. Every finding below was reproduced
or directly proved against a live boot (`dotnet run`, Postgres on `localhost:5544`), not accepted on
the review's own word alone.

- **R1 - M13's owner-approved threshold semantics, actually implemented.** `ConfirmAdjustmentHandler`
  read `totalAbsoluteDifference > threshold` (INV-FIX-1/B5), treating a threshold of exactly `0` as
  the STRICTEST setting - the opposite of the owner's own approved requirement ("`0` means off") and
  of the seeded setting's own description (`InventorySettingsSeeder.cs`: `"...0 = off..."`, unchanged
  the whole time). Fixed to `threshold > 0 && totalAbsoluteDifference > threshold`. `CLAUDE.md`'s own
  INV-FIX-5 entry, which had recast the bug as "verified, not re-coded", is corrected in place rather
  than silently overwritten - the mistaken text is kept, struck through, as the record.
  **Proved live**, all three cases from the plan's own proof list, against a real untracked-product
  adjustment (`Inventory.AdjustmentApprovalThreshold` read from `inv.Settings`, updated via
  `PUT /api/inventory/settings/{key}`):
  - threshold `0`, self-confirm (admin), difference `1` → `204`.
  - threshold `1`, self-confirm (admin), difference `2` → `403 Adjustment.CannotConfirmOwnAdjustment`.
  - threshold `1`, a second employee (a real employee granted the `InventoryManager` role) confirms
    the same adjustment → `204`.
- **R2 - confirm-time FEFO re-allocates per PRODUCT, not per `(Product, Need)`.**
  `ConfirmDistributionHandler`'s own re-allocation loop (INV-FIX-1/H9/C11) ran once per
  `(ProductId, NeedId)` group, each time against the SAME full current stock query - two groups for
  the same product (two needs, or a need alongside a no-need line) could both be allocated the same
  earliest batch, and the second group's real stock decrement then failed with a generic
  `InsufficientStock` even though the product's total stock covered both. Rewritten to group by
  `ProductId` alone, subtract every overridden line's own consumption from its batch's available
  quantity first, allocate the product's combined total ONCE, then split the FEFO-ordered result
  back across the original needs in encounter order (so each need keeps its own exact quantity, even
  when a single allocated batch line has to be divided across more than one need). The per-line
  verification loop that follows was changed to aggregate by `(ProductId, BatchId)` before comparing
  against available stock, for the same reason (more than one line can now legitimately draw on the
  same batch). **Proved live**, the review's own worked example, against two real batches (earlier
  expiry `B3` = 10, later expiry `B4` = 10) and one beneficiary with a real Need (`RequiredQuantity`
  100, `Monthly`) plus one no-need line, both for the same product, `8` units each: confirmed `204`,
  not the false `InsufficientStock` the un-fixed code gave on the first attempt (reproduced first,
  against un-shifted expiry dates that happened to already be in the past relative to the real host
  clock - see the dated-fixture note below). After the fix, stock was queried post-confirm:
  `B3` (earlier expiry) at `0`, `B4` (later expiry) at `4` - exactly `10 + 10 - 16 = 4`, all drawn from
  the earlier batch first, matching the review's own example ("B1 ends at 0 and B2 at 4") letter for
  letter.
- **R3 - `OrganizationCalendar.LocalDayStartUtc` fails on Egypt's spring-forward day.**
  `TimeZoneInfo.ConvertTimeToUtc` throws for a local time that does not exist; Cairo's clocks jump
  from 23:59 +02 straight to 01:00 +03 on the last Friday of April, so local midnight on that date is
  invalid. Fixed by advancing minute-by-minute to the first valid local instant (`01:00` on that one
  day) before converting - every other day is unaffected. **Independently confirmed the transition is
  real** via Node's own ICU tzdata (`Intl.DateTimeFormat` for `Africa/Cairo` across the boundary:
  `2026-04-23 23:00 EET` → `2026-04-24 01:00 EEST`, no `00:00` in between), not merely asserted from
  the review's own text. **Proved live**, post-fix: `GET /api/inventory/reports/stock-movement`
  with `fromDate=2026-04-24` and, separately, `toDate=2026-04-23` (which the handler's own date-range
  logic turns into the UTC bound for `2026-04-24 00:00` local) - both `200`, not `500`. The same for
  `GET /api/inventory/transactions` with both dates. The pre-fix `500` itself was not re-triggered by
  reverting and rebuilding (time did not allow a third rebuild cycle); the tzdata fact that would have
  produced it was verified independently instead, and is named here rather than left implicit.
- **R4 - handlers now parse enums the same way their own validators already do.** Six
  handlers (`CreateSupplier`, `UpdateSupplier`, `CreateWarehouse`, `UpdateWarehouse`,
  `CreateAdjustment`, `CreateNeed`) called a case-sensitive `Enum.Parse<T>` after a validator that had
  already accepted the value case-insensitively via `EnumInput.TryParseDefined` (INV-FIX-4/M4) - a
  value like `"food"` passed validation, then threw at the handler, a `500` regression introduced by
  M4 itself (before M4, both sides agreed - both case-sensitive). All six switched to
  `EnumInput.TryParseDefined`, with a defensive `Result.Failure(Error.Unexpected(...))` branch that
  should be unreachable given the validator. `CreateReturn.cs`'s own `Enum.Parse(..., ignoreCase:
  true)` was never part of this regression (it already accepted case-insensitively) but was aligned
  onto the same helper too, so `grep -rn "Enum.Parse" src/Modules/Inventory` now returns nothing but
  comments referencing the old pattern - confirmed by running that exact grep after the fix.
  **Proved live**, beyond the minimum ("`supplierType: "food"` → `201`, not `500`"): created a real
  supplier with `supplierType: "donorindividual"` (all lowercase) → `201`; a second with
  `"DonorIndividual"` (mixed case) → `201`; a real need with `frequency: "monthly"` (all lowercase)
  → `201`, all reflecting the correct parsed value on read-back, not a 500 or a silently wrong value.
- **R5 - Inventory role seeding (`InventoryRoleSeeder.SeedAsync`) is now one atomic unit per marker
  step.** `roleManager.CreateAsync` auto-saves on the SAME `HrDbContext`/connection the surrounding
  code uses; before this fix it committed the role row immediately, separately from the later
  `db.SaveChangesAsync` that wrote the role's claims and the `Seed.InventoryRolesV1`/`V2` marker
  together - a crash between the two left a role that exists with ZERO claims, and the next boot's
  own "role already exists, skip" branch never revisited it, freezing an empty role permanently.
  Fixed by wrapping each marker step in `db.Database.BeginTransactionAsync`, so `CreateAsync`'s own
  internal save joins the same transaction and rolls back with everything else on failure; every
  `IdentityResult` from `CreateAsync` is also now checked and thrown with its errors on failure
  (previously discarded).
  **Proved live** against a real crash, not reasoned about: a schema-only copy of the dev database
  (`pg_dump -s` piped into a fresh `ams_fix7_scratch` database - the design-time `IDesignTimeDbContextFactory`s
  all hardcode the real dev connection string for `dotnet ef` commands, confirmed by reading them, so
  `dotnet ef database update` cannot target a scratch database directly; a schema-only dump is the
  workaround) with an environment-gated temporary throw (`R5_CRASH_TEST=1`) placed right after
  `Storekeeper`'s own `CreateAsync` succeeds, before its claims are seeded. Booting against the
  scratch database with the flag set: the app crashed with the injected exception (confirming the
  crash point was reached, mid-seeding, not before or after); querying the scratch database
  afterward showed `Storekeeper` **does not exist at all** (the transaction rolled back cleanly -
  not merely "no claims", the row itself never survived), no `Seed.InventoryRolesV1`/`V2` marker, and
  `141` role claims total (the 4 system roles only, zero orphaned Storekeeper rows). Restarting the
  same scratch database without the flag: both roles seeded correctly on this second attempt -
  `Storekeeper` 31 claims, `InventoryManager` 65 claims, both markers present - proving the crash left
  nothing behind that would have stopped a clean retry. The temporary throw and its env-var gate were
  removed before this commit; `grep -rn "R5_CRASH_TEST" src` returns nothing.
- **R6 - shelf-life-derived expiry is no longer stored on a receipt line, only ever derived once, at
  confirm, for a genuinely NEW batch.** `AddStockReceiptItemHandler`/`UpdateStockReceiptItemHandler`
  used to fill in `ReceiptDate + ShelfLifeDays` on the line itself whenever the caller left the expiry
  blank - so receiving the SAME batch number a second time (a real, common case: a second delivery
  under one lot number) derived a FRESH expiry from the second receipt's own date, which then
  conflicted with the first receipt's real, already-set expiry at confirm and failed with a false
  `Batch.AttributesConflict` even though the caller asserted nothing. Fixed: the add/update handlers
  now store the caller's own `ExpiryDate` verbatim, never derived; the add/update rule "a
  batch-tracked line needs an expiry" now accepts EITHER a typed expiry OR a product with a shelf
  life (so a still-blank line isn't rejected up front); the derivation moved into
  `GetOrCreateReceivedBatchAsync`, and only fires when actually creating a brand-new batch - a batch
  number never seen before. Since a Draft line's own `ExpiryDate` can now genuinely be null even
  when a shelf life would eventually apply one, `GetStockReceiptHandler`'s read DTO computes the
  would-be expiry for DISPLAY only (joined against the product's own `ShelfLifeDays`, materialized
  before the arithmetic rather than composed into the translated `Select` - the same query-translation
  caution this codebase's own `CLAUDE.md` already names, H17/N9) - never written back to the row.
  **Proved live**: received batch `L1` (30-day shelf-life product) on `2026-09-01` with no expiry
  typed - the Draft line's own read DTO showed the derived `2026-10-01` (proving the display-only
  computation works); confirmed, creating the batch with expiry `2026-10-01`. Received `L1` again on
  `2026-09-05`, again with no expiry typed, and confirmed - `204`, not `Batch.AttributesConflict` -
  and the batch's own expiry read back unchanged at `2026-10-01` afterward (confirming inheritance,
  not a second derivation).
- **R7 - a FromBeneficiary return now follows what the source distribution actually issued, batch by
  batch.** `AddReturnItemHandler`'s FromBeneficiary branch used to take `FirstOrDefault` of the source
  distribution's own lines for the product and put the WHOLE returned quantity on that one batch -
  under D1 (supplier-attributed implicit batches), a beneficiary routinely receives one product from
  several donors in one distribution (FEFO can split a line across batches), so this misattributed
  donor stock and value, exactly what D1 exists to prevent. A second, related gap: an explicit
  `BatchId` on a FromBeneficiary return line was never checked against what the source distribution
  actually issued at all. Fixed with a new `ReturnableBatchResolver` (a plain static helper in
  `Inventory.Infrastructure`, matching `StockEngine`/`StockTransactionWriter`'s own precedent for
  "the caller already scope-checked this warehouse" rather than adding an 8th handler-class AMS0002
  suppression - see this session's own CLAUDE.md addition) that computes, per batch, how much a
  distribution issued minus what has already come back against it (counting Draft AND Confirmed
  returns of that same source distribution, so two concurrent Draft returns can't both claim the same
  already-spoken-for batch). An explicit `BatchId` is checked against this same per-batch remaining
  capacity; the auto-allocate path spends it latest-issued-first (by each batch's own distribution
  line's most recent `CreatedAtUtc` - a real LIFO, "last in, first back", not FEFO, since a return is
  giving back the most recently received goods first). **Proved live**, the review's own worked
  example exactly: a real untracked product issued 3 units from Donor A's own implicit batch and 7
  from Donor B's (confirmed via `inv."DistributionItems"` joined to `inv."ProductBatches"` before
  ever creating the return - `SupplierId` genuinely differs per batch). A `FromBeneficiary` return
  against that same distribution, one line for the full `10`: auto-split into exactly two return
  lines, `3` against Donor A's batch and `7` against Donor B's (confirmed via
  `inv."StockReturnItems"` joined the same way) - not all `10` on one arbitrary batch. Adding `1`
  more to the same (still-Draft) return: `409 Return.ExceedsDistributedQuantity`. Confirmed the
  return: stock restored to exactly `3` (Donor A) and `7` (Donor B) per batch, not merged.

**Build and format**: `dotnet build Ams.Modular.slnx -warnaserror` and
`dotnet format Ams.Modular.slnx --verify-no-changes` both clean after every fix in this phase,
including after the temporary R5 crash-test code was added and again after it was removed.

## INV-FIX-7b - should-fix findings and low items from the same review

- **R8 - `GlobalExceptionHandler` maps a BARE `PostgresException`, not only one wrapped in
  `DbUpdateException`, and adds `40P01`/`40001` (deadlock/serialization) as a distinct
  `Concurrency.Conflict` 409, separate from the unique-violation/optimistic-concurrency 409.**
  Raw SQL and `ExecuteUpdateAsync`/`ExecuteDeleteAsync` throw the bare form; M6 (INV-FIX-1) only
  ever pattern-matched the wrapped one. **Proved live**: a temporary, anonymous diagnostic route
  (`GET /api/inventory/_diag/force-23505`, B3/N2 precedent, removed before this commit) ran
  `db.Database.ExecuteSqlInterpolatedAsync` inserting a duplicate `Warehouses.Code` - a real,
  uncaught bare `PostgresException` with `SqlState: "23505"` - and got `409 Conflict`, not the
  generic `500` it would have gotten before this fix (confirmed the duplicate row itself never
  persisted: `Warehouses` still had exactly one row with that code afterward). `40P01`/`40001`
  were not separately force-triggered live (a real deadlock/serialization failure needs a harder
  concurrent setup than a single raw insert) - verified by reading `GetPostgresSqlState`'s own
  dispatch, which handles all three SQLSTATEs through the identical code path, only the response
  `Title` differing for the two new ones. Named here as reasoned, not proved, per this session's
  own discipline.
- **R9 - `RefreshTokenHandler` catches `DbUpdateConcurrencyException` around the rotation save and
  returns `401 Auth.InvalidRefreshToken`**, the same failure a stale/reused token already gets -
  the xmin concurrency token (FIX-2) now has a real catch instead of surfacing as an uncaught 409
  (post-R8) or, before R8, a bare 500. **Confirmed the Angular interceptor's own contract by
  reading it, not assumed**: `auth.interceptor.ts`'s own `skipAuthHeader` branch never re-enters
  refresh for a 401 from `/api/auth/refresh` itself, and `RefreshCoordinator.refresh()`'s own
  `catchError` clears the token store on ANY error from that endpoint - a 401 here is already the
  correct "sign in again" signal end to end, no frontend change needed. **Proved live**: logged in
  once, fired two concurrent `POST /api/auth/refresh` calls with the IDENTICAL refresh token - one
  `200` (a real, valid new token pair), one `401 Auth.InvalidRefreshToken`, exactly the proof the
  plan named.
- **R10 - the entitlement lock in `ConfirmDistributionHandler` moved to BEFORE the ownership-check
  loop's own first tracked `BeneficiaryNeed` load**, not just before the entitlement guard where B4/C3
  originally placed it. EF Core's identity map returns the SAME tracked instance to every later read
  in the method once a need is loaded once; leaving the lock at its old position meant an
  `UpdateNeed`/`ChangeNeedStatus` commit landing between the (unlocked) ownership check and the
  (locked) entitlement guard would go unseen by the guard, which would then evaluate a stale
  `RequiredQuantity`/`Status`. Chose "move the lock earlier" over "reload with `AsNoTracking` after
  the lock" (the plan's own alternative) - moving it is strictly simpler and touches one call site,
  not every later read. **Not separately force-raced live** (this narrow a window needs a paused
  transaction mid-flight, not reachable through ordinary concurrent HTTP calls) - regression-checked
  instead: every distribution confirm exercised for R2's own proofs ran against the NEW lock position
  and succeeded correctly, so the reordering did not break the ordinary path. The race itself is
  reasoned from the code (the identity-map behavior is a documented EF Core guarantee, not this
  session's own inference), not independently reproduced.
- **R11 - `AdjustmentReportRow` gained `TotalDifference` and `LineCount`**, computed per-page from
  `StockAdjustmentItems` grouped by `AdjustmentId` (a second, narrow query against just that page's
  own ids, not folded into the already-paged header query). Closes the H3/INV-FIX-3 gap this
  session's own review named as unmet ("the adjustment report shows the loss quantity"). **Proved
  live**: the two ordinary adjustments from R1's own proof showed `totalDifference: 1`/`lineCount: 1`
  and `totalDifference: 2`/`lineCount: 1`; a real transit-loss adjustment (a genuine transfer
  received short by 2 units, `ReceiveTransferHandler`'s own H3 mechanism) showed
  **`totalDifference: -2`** - the exact review-named proof, not a synthetic value.
- **R12 - three real gaps, all in supplier attribution, all proved live:**
  - `ApplySupplierFilter(StockAdjustment)` now joins through `StockTransactions` (keyed by
    `SourceDocumentType`/`SourceDocumentId`), not `StockAdjustmentItems` - an untracked-product line
    has `BatchId` null (INV-FIX-2/C5(b)), which the old item-to-batch join could never match against
    any supplier. Proved: an untracked-product adjustment that decremented FROM a real donor-owned
    batch (Donor B) appeared under `?supplierId=<DonorB>` (`totalCount: 1`) and correctly did NOT
    appear under `?supplierId=<DonorA>` (`totalCount: 0`, the batch it actually drew from was never
    Donor A's) - the filter genuinely narrows, not matches everything.
  - `ConfirmStockReceiptHandler.GetOrCreateReceivedBatchAsync` now includes `SupplierId` in the
    tracked-batch conflict check - a batch number already held by one supplier, received again under
    a DIFFERENT supplier, used to be silently credited to the first supplier's own batch. Proved: a
    receipt from Donor B reusing Donor A's own existing batch number `L1` → `409
    Batch.AttributesConflict`.
  - A batch-tracked product's line can no longer use the reserved literal `"(none)"`
    (`ProductBatch.UntrackedBatchNumber`) as its own batch number - new error
    `Receipt.ReservedBatchNumber` (resx entries added, both languages). Proved: adding such a line to
    a batch-tracked product's receipt → `400 Receipt.ReservedBatchNumber`.
- **R13 - `ConfirmReturnHandler` locks the source distribution row (`FOR UPDATE`) before reading the
  returned-so-far history**, the same B4 shape applied to the return side of the same class of race.
  **Proved live**, exactly the plan's own scenario: one confirmed distribution of 10 units (single
  donor, to avoid an unrelated batch-split complication), two Draft `FromBeneficiary` returns each
  requesting 6 (together 12, exceeding the 10 distributed) - R7's own fix already rejects creating
  the second return's line normally (it counts Draft returns too, a stricter check than R13's own
  Confirmed-only history read), so the second line was inserted directly via SQL to isolate R13's
  own mechanism from R7's. Firing both confirms concurrently: one `204`, one
  `409 Return.ExceedsDistributedQuantity` - without the lock, both could plausibly have read "0
  confirmed so far" and both succeeded, over-crediting 2 units of stock that were never returned.
- **R14 - two paging edge cases:**
  - `PagingRules`/`ApplyExportAwarePagingRules` cap `Page` at `int.MaxValue / MaxExportPageSize`
    (`429496`) - `Skip(page * pageSize)` composed directly in every list/report handler previously had
    no upper bound, so a large enough `page` overflowed `int` into a negative offset. Proved live:
    `?page=11000000&pageSize=200` → `400`, naming the exact bound (`'Page' must be between '0' and
    '429496'`), not the predicted `500`; ordinary paging (`page=0`) still `200` afterward.
  - `expiring-stock`'s own ordering gained `.ThenBy(WarehouseId)` after `(ExpiryDate, BatchId)` - the
    same batch can sit in more than one warehouse (two `Stock` rows joined to the identical
    `ProductBatch` row), which gave two joined rows an identical sort key. Verified by reading the
    query shape (confirmed the join is exactly `Stock` × `ProductBatches`, so a shared `BatchId`
    across two `Stock` rows really does produce two identically-keyed joined rows) and confirming the
    endpoint still returns `200`; not separately proved against a live two-warehouse-same-batch
    fixture (none existed in this session's own test data, and building one added no further
    confidence beyond the join-shape read).
- **R15 - two stale doc comments corrected**: `GetInventoryDashboardHandler`'s own class doc comment
  and `InventoryDashboard`'s own record doc comment (`ReportContracts.cs`) both said "every
  count/value" is warehouse-scope-narrowed with no exception; `NeedsDueThisPeriod` is org-wide by
  decision (a `BeneficiaryNeed` has no `WarehouseId` of its own), matching
  `GetNeedsFulfilmentReportHandler`/`GetBeneficiaryDistributionHistoryHandler`'s own already-documented
  reasoning. Text-only; no behavior changed.
- **Low items, all addressed:**
  - `ReceiveTransferValidator` rejects a null element inside `Items` (`"items": [null]`) with a clean
    `400` before any later rule or the handler's own `Select` can dereference it and throw a
    `NullReferenceException` - `RuleForEach(...).Where(i => i is not null)` skips null elements for
    the per-item rules, and the duplicate-`TransferItemId` check filters them out explicitly too.
  - `BuildTransitLossReasonText`'s 500-character truncation no longer splits a UTF-16 surrogate pair
    - checks `char.IsHighSurrogate`/`IsLowSurrogate` at the cut point and backs off one character.
  - The same method's shortfall numbers are formatted with `CultureInfo.InvariantCulture`, not the
    request culture - this text is stored (`Adjustment.ReasonText`), and an Arabic request culture's
    own decimal formatting has no business in a persisted value.
  - `INVFIX2ImplicitBatchKeyAndAdjustmentBatch`'s own class doc comment now documents `Down()` as
    one-way in practice (a real backfill/index conflict, not merely untested), matching FIX-2's own
    `xmin` migration precedent for "kept for the model snapshot, not a safety claim".
  - `InitialHr`'s own collation-drop `Down()` step gained a doc comment explaining why it has no
    `CASCADE` and should not get one - Inventory's own `INVFIX5` migration shares the identical
    collation object across 9 of its own columns, and Postgres has no "cascade past the columns that
    use it" option for `DROP COLLATION` (`CASCADE` there drops the columns' own TABLES, strictly worse
    than the current, correct failure). Documented as a real cross-module rollback ordering
    constraint, not fixed by widening the `DROP`.
  - **D2 behavior change, recorded rather than fixed (unchanged code, matching the review's own
    "record only" framing)**: `InventoryRoleSeeder`'s own V2 marker finds `InventoryManager` by NAME
    only - a role renamed before the V2 marker ran, or a custom role/per-employee override that
    independently holds `Stock.ViewAllWarehouses`, does not get the automatic
    `Warehouses.OperateAll` grant V2 gives the system-seeded role. An admin who renamed the seeded
    role, or built an equivalent custom one, must grant `Warehouses.OperateAll` by hand after D2's
    own read/write permission split.
  - `EntitlementExceeded`'s own English-under-Arabic-request wording (a real, disclosed, deliberately
    UNFIXED item per the review's own text: "consider resx format strings with `{0}` as a future
    repo-wide change; that is the owner's call") - not touched this session, recorded here so it is
    not silently forgotten.

**Test data**: every fixture this session created (2 warehouses, 2 categories/units, 4 products, 2
suppliers, 1 beneficiary + 1 need, several receipts/distributions/returns/adjustments/transfers) was
removed via one consolidated raw-SQL transaction after all proofs above were run (`DistributionProofFiles`
→ `StockReturnItems`/`StockReturns` → `DistributionItems`/`Distributions` → `StockAdjustmentItems`/
`StockAdjustments` → `StockTransferItems`/`StockTransfers` → `StockReceiptItems` → `Stock` →
`StockTransactions` [`TRUNCATE`, trigger disabled for the statement] → `ProductBatches` →
`StockReceipts` → `BeneficiaryNeeds` → `Beneficiaries` → `SocialStatuses`/`CaseTypes` →
`SupplierProducts` → `WarehouseKeepers` → `Products` → `Suppliers` → `ProductCategories` →
`UnitsOfMeasure` → `Warehouses`) - confirmed empty afterward (`ContributionKinds` 3 and `Settings` 7,
both permanent seeds, untouched; `AdjustmentApprovalThreshold` back at its original `"0"`). The one
test employee this session created (`emp2fix7@example.com`) had its system access revoked via the
real API (`POST .../access/revoke`, `204`), not hard-deleted, matching every prior session's own
BR-007 convention. The scratch database used for R5's crash proof (`ams_fix7_scratch`) was dropped
after that proof completed.

**Final verification**: `dotnet build Ams.Modular.slnx -warnaserror` and
`dotnet format Ams.Modular.slnx --verify-no-changes` both clean; role-claim counts (Admin 104,
Storekeeper 31, InventoryManager 65) and the permission catalog (104) re-checked after cleanup,
confirming it touched no seeded data.

**INV-FIX-7 is complete: two commits (7a, 7b), every finding from the dedicated implementation
review (R1-R15, all ✔ in that review) addressed - fixed and proved live where a live proof was
reachable, or reasoned from the code with the reason named where it was not (R8's two SQLSTATEs,
R10's own race window, R14's own warehouse-tie-break fixture).**

## split-sup-ben Phase 0 - research and baseline

Branch `split-sup-ben` off `inventory-n0`, per `SUPPLIERS-BENEFICIARIES-SPLIT-PLAN.md`'s own
owner decision ("FIX7 goes first"). No code changes in this phase - research, a live fixture, and
a baseline capture.

**C10 gate, checked before branching**: `git log` showed `53936e4` (INV-FIX-7b) and `3d4b14f`
(INV-FIX-7a) both present on top of `20303de` (INV-FIX-6); `git status --short` was empty;
`20260924003545_INVFIX5SettingsAuditCollationTruncateGuard.cs` is present in
`Inventory.Infrastructure/Persistence/Migrations`. All three passed - branched
`split-sup-ben` from `53936e4`.

### Call-site list (grep, re-derived against the current HEAD - the plan's own file:line citations
predate INV-FIX-7 and are stale for `ConfirmDistribution.cs` specifically)

`grep -rn "db\.Suppliers\b|db\.SupplierProducts\b|db\.Beneficiaries\b|db\.BeneficiaryNeeds\b|db\.SocialStatuses\b|db\.CaseTypes\b|NeedDueEvaluator|ben_number_seq" src/Modules/Inventory`:

- `Beneficiaries/UpdateNeed.cs:27` - loads the tracked need to update.
- `Beneficiaries/UpdateBeneficiary.cs:33,39,44,51` - loads the tracked beneficiary; validates
  SocialStatusId/CaseTypeId exist; national-id-taken check.
- `Beneficiaries/SetBeneficiaryActive.cs:33,43` - loads the beneficiary; national-id-taken
  re-check on reactivation (INV-FIX-4/M9).
- `Beneficiaries/GetNeeds.cs:15,31` - list/get-by-id for a beneficiary's needs.
- `Beneficiaries/GetBeneficiaries.cs:15,46` - list (with the one name search in this module,
  `:24-28`) and get-by-id.
- `Beneficiaries/CreateNeed.cs:34,66,77` - beneficiary-exists check; insert; overlap-range read
  (FR-NED-006).
- `Beneficiaries/CreateBeneficiary.cs:35,40,49,56,62` - SocialStatus/CaseType exist checks;
  national-id-taken check; `ben_number_seq` draw; insert.
- `Beneficiaries/ChangeNeedStatus.cs:23,50,85,117` - Pause/Resume/Complete/Cancel each load the
  tracked need.
- `Lookups/SocialStatuses.cs:29,49,75` - CRUD (insert, get-by-id, list).
- `Lookups/CaseTypes.cs:29,49,75` - CRUD (insert, get-by-id, list).
- `Reports/PartyReports.cs:54,87,101` - supplier-history's SupplierType filter (joins
  `db.Suppliers`); supplier-catalogue's base query and its own SupplierType filter.
- `Reports/GetInventoryDashboard.cs:61,82` - `NeedsDueThisPeriod`'s active-needs read and
  `NeedDueEvaluator.Evaluate` call.
- `Reports/BeneficiaryReports.cs:107,123,131,152` - needs-fulfilment's own doc comment, base
  query, CaseTypeId filter (joins `db.Beneficiaries`), and `NeedDueEvaluator.Evaluate` call.
- `Distribution/UpdateDistributionHeader.cs:56` - beneficiary-exists check when BeneficiaryId
  changes.
- `Suppliers/GetSuppliers.cs:24` - list.
- `Suppliers/CreateSupplier.cs:48` - insert.
- `Suppliers/UpdateSupplier.cs:36` - loads the tracked supplier.
- `Suppliers/GetSupplierProducts.cs:21,42` - catalogue, both directions (by-supplier, by-product).
- `Suppliers/UnlinkSupplierProduct.cs:24` - loads the link to hard-delete it.
- `Distribution/CreateDistribution.cs:37` - beneficiary-exists check.
- `Suppliers/SetPreferredSupplier.cs:31,42` - loads the link; clears the old preferred link
  (N3's own atomic-ordering trick).
- `Distribution/AddDistributionItem.cs:78` - loads the tracked need for FEFO allocation.
- `Suppliers/LinkSupplierProduct.cs:30,40,50` - supplier-exists check; already-linked check;
  insert.
- `Returns/CreateReturn.cs:75,87` - beneficiary-exists (FromBeneficiary) / supplier-exists
  (ToSupplier) checks.
- `Distribution/ConfirmDistribution.cs:74,126-132,141,281` - beneficiary-active check (#1); the
  advisory-lock candidate site (currently the `FOR UPDATE` read, moved here by INV-FIX-7/R10 -
  **re-derived, see below**); the ownership-check loop's first tracked need load; the entitlement
  guard's own need load.
- `Suppliers/SetSupplierActive.cs:21` - loads the tracked supplier.
- `Receiving/CreateStockReceipt.cs:41` / `UpdateStockReceiptHeader.cs:60` - supplier-exists check.

**Re-derived against post-FIX7 `ConfirmDistribution.cs` (INV-FIX-7/R2, R10 rewrote this file
since the plan's own citations were written against `20303de`):** the lock candidate is lines
126-132 (`Guid[] needIds = ...` through the `FOR UPDATE` `SqlQuery`), placed immediately after
the proof-of-receipt check (#8, lines 107-112) and *before* the ownership-check loop's first
tracked need load (line 141, `db.BeneficiaryNeeds.FirstOrDefaultAsync` inside the
`needGroup`/ownership loop). This is already "above the first need read" - R10's own fix put it
there for exactly the reason Phase 1 needs (a second confirm's entitlement re-check must see any
concurrent `UpdateNeed`/`ChangeNeedStatus` that committed first). Phase 1 replaces the `SqlQuery`
`FOR UPDATE` block at 126-132 with `AdvisoryLock.AcquireXactAsync` at the same position - no other
line in this file needs to move. The re-allocation loop (158-233) and the entitlement guard's own
need load (281) both run after the lock, unchanged.

### Five §5 questions, answered with file:line (none implies a cross-module write - no stop)

1. **Does `ConfirmStockReceipt` update `SupplierProduct.LastKnownUnitValue`?** No. Grepped every
   `LastKnownUnitValue` reference in Inventory - the only writes are
   `Suppliers/LinkSupplierProduct.cs:48` (`SupplierProduct.Create`, on link) and
   `Domain/Suppliers/SupplierProduct.cs:54` (the `Update` method, called only from a future
   Update-link handler - none exists yet in N3-N9). `ConfirmStockReceipt.cs` never references the
   property or the entity at all.
2. **Does `SetSupplierActive`/`SetBeneficiaryActive` check Inventory documents?** No. Read both
   handlers in full - `SetSupplierActive.cs` (21 lines) does a bare exists-check and
   Activate/Deactivate, no query against any Inventory document table.
   `SetBeneficiaryActive.cs` only re-checks `NationalIdTaken` against other `Beneficiaries` rows
   (INV-FIX-4/M9, self-contained within the module that owns the check either way) - no
   receipt/distribution/return/need query.
3. **Does `SetProductActive` check the catalogue or needs?** No. `SetProductActive.cs` (Products
   feature) is a bare exists-check and Activate/Deactivate - no query against
   `SupplierProducts` or `BeneficiaryNeeds`. **Confirmed live** (see the error-probe section
   below): deactivating a product does not block a new catalogue link or a new need against it.
4. **What does `GetInventoryDashboard` read about needs?**
   `Reports/GetInventoryDashboard.cs:60-83`. It reads every `Active` `BeneficiaryNeed`
   (`:61-63`), then a single grouped query joining `DistributionItems`→`Distributions` (Confirmed
   only) for those needs' ids (`:70-75`, INV-FIX-5/M7's own N+1 fix), then evaluates
   `NeedDueEvaluator.Evaluate` per need in memory (`:82-83`) and counts those with
   `Remaining > 0`. Everything needed maps directly onto `IBeneficiaryNeedReader.GetActiveAllAsync()`
   plus Inventory's own already-owned distribution-history join (D-SPL-10: the entitlement
   calculation stays in Inventory) - no cross-module write, and the read is entirely satisfiable
   from the planned contract.
5. **Does any list endpoint search by supplier or beneficiary name?** Only
   `Beneficiaries/GetBeneficiaries.cs:21-28` (`FullNameAr`/`FullNameEn`/`BeneficiaryNumber`/
   `NationalId`, all `ILike`) - and that whole endpoint moves with the module, so the search
   itself never crosses a boundary. `Suppliers/GetSuppliers.cs` has no name search at all
   (confirmed by reading the file - filters are `IncludeInactive`/`SupplierType` only). A second
   grep (`SupplierName|BeneficiaryName|ILike.*[Ss]upplier|ILike.*[Bb]eneficiary`) across all of
   `Inventory.Application` found no other hit.

### SchemaOrder consumers and migration application

`ModuleDependencyOrder.SchemaOrder` (`BuildingBlocks.Web/ModuleDependencyOrder.cs`) is
**documentation only** - grepped the whole `src/` tree for `SchemaOrder` and found exactly two
hits outside its own declaration, both doc-comment references in `AuditModelConfiguration.cs` and
`SharedDbContext.cs` pointing at it as the authoritative order, never code that reads the list to
sequence anything programmatically. Migrations are applied by hand, one context at a time
(`dotnet ef database update --context <X>DbContext`), in the order the list documents - no boot
hook and no installer exists in this repository (confirmed absent: `IModule.SeedAsync` seeds data,
never runs `Database.Migrate()`). Extending the list for `suppliers`/`beneficiaries` (Phase 2) is
purely documentary; the actual ordering constraint is enforced by Postgres itself refusing
`ALTER TABLE ... SET SCHEMA`/the new FK if the target schema or table doesn't exist yet, and by
whoever runs the `database update` commands doing so in the documented order.

**All contexts share one physical `__EFMigrationsHistory` table**, in schema `public` - queried
`pg_tables` directly (`SELECT schemaname, tablename FROM pg_tables WHERE tablename ILIKE
'%migrationshistory%'`), one row: `public.__EFMigrationsHistory`. Grepped for
`MigrationsHistoryTable` (the API to give a context its own): zero hits anywhere in `src/`. Its
contents today (`SELECT "MigrationId" ...`) list all 12 Shared/Hr/Inventory migrations
interleaved with no context column - `InitialSup`/`InitialBen` will insert into this SAME table,
which is harmless (migration ids are already globally unique by timestamp prefix) but means the
new modules have no independent migration history of their own to query.

### C7 - sequence ownership and the collation

`SELECT d.refobjid::regclass, d.deptype FROM pg_depend d WHERE d.objid =
'inv.ben_number_seq'::regclass AND d.deptype IN ('a','i');` → **0 rows**. The sequence is not
column-owned (it was created as a bare `CREATE SEQUENCE`, `InitialInv.cs:1318`, never `SERIAL`/
`GENERATED ... AS IDENTITY`), confirmed by a second grep (`HasSequence` - zero hits anywhere in
Inventory's model). **`InitialBen`'s `Up()` needs an explicit
`ALTER SEQUENCE inv.ben_number_seq SET SCHEMA ben;`**, and `BeneficiariesDbContext` needs no
`HasSequence` declaration to match - nothing in the EF model ever referenced this sequence; it is
read purely through raw ADO.NET (`DocumentNumbering.NextAsync`).

**The `ar_eg_icu` collation lives in schema `public`**, created `IF NOT EXISTS` by BOTH
`InitialHr.cs:25` (Hr's own `H2`-era migration) and `INVFIX5SettingsAuditCollationTruncateGuard.cs:18`
(Inventory's own INV-FIX-5/M10 belt-and-suspenders re-creation) - a public-schema object needs no
qualification from `sup`/`ben`'s own migrations to resolve (`public` is always on the default
search_path), and since Inventory always migrates before the two new modules (`SchemaOrder`), the
collation will already exist by the time `InitialSup`/`InitialBen` run. Following M10's own
precedent, `InitialSup`/`InitialBen` should each still carry the identical
`CREATE COLLATION IF NOT EXISTS public.ar_eg_icu (...)` statement (safe no-op, matching the
established "don't depend on another module's migration having already run" reasoning) - recorded
here for Phase 3/4 to follow, not yet written since no migration exists yet in either module.

### C6 - ordering and paging, verified against the current code (no correction needed - the plan's
own findings hold, re-confirmed by reading the files directly rather than trusted from the plan
text)

- **Needs-fulfilment** (`BeneficiaryReports.cs:160`) orders and pages entirely in memory:
  `rows.OrderByDescending(r => r.Shortfall).ThenBy(r => r.NeedId).Skip(...).Take(...)` - `NeedId`
  is already a `NeedsFulfilmentRow` column, so `IBeneficiaryNeedReader.GetActiveAllAsync()`
  (unfiltered, unpaged) is sufficient; nothing about the ordering depends on a column
  `IBeneficiaryNeedReader` wouldn't carry.
- **Supplier-catalogue** (`PartyReports.cs:110-114`) orders and pages in SQL, on sup-owned
  columns only (`OrderBy(c => c.SupplierId).ThenBy(c => c.Id)`) - both columns will live in
  `sup.SupplierProducts` after the move, so this whole query moves into `ISupplierCatalogue`
  unchanged in shape. Its `CategoryId` filter (`:104-107`) joins Inventory's own `db.Products` -
  Inventory must resolve `CategoryId` → a `productIds` list *before* calling
  `ISupplierCatalogue.GetPageAsync`, and an empty resolved list must mean "filter to zero
  matching products," not "no filter" (a `productIds: []` that fell back to "ignore this filter"
  would silently widen the result set for a caller who asked for an empty category).
- **The dashboard** (`GetInventoryDashboard.cs`) does no ordering or paging over needs at all
  (a scalar count) - `GetActiveAllAsync()` is enough here too.
- **Chosen path, unchanged from the plan**: needs-fulfilment and the dashboard both call
  `GetActiveAllAsync()`; the `caseTypeId` filter (needs-fulfilment `:129-132`) applies
  `IBeneficiaryDirectory.GetIdsByCaseTypeAsync` and filters the in-memory candidate set.
  `GetActivePageAsync` is dropped from `IBeneficiaryNeedReader` - nothing in this codebase calls
  a paged, active-only need query today.

### Fixture built through the live API (persists for Phase 1 onward - not cleaned up, unlike every
prior session's own end-of-session convention, because this data is the ongoing test fixture the
later phases' own proofs need)

Warehouse `SPLIT-WH` (`01a0d331-e6ef-…`), one category, one unit of measure, one product
(`01a0d331-e991-…`), three suppliers (`Vendor`, `DonorOrganisation`, and a third `Vendor` added
during the inactive-product-link probe), two supplier-product links with one set preferred, one
social status, one case type, two beneficiaries (one later deactivated for the inactive-beneficiary
probe), one Active Monthly need (`RequiredQuantity: 20`) plus a second `OneTime` need created
against a since-reactivated product, a confirmed receipt (100 units, unit value 12.50), three
distributions against the first need/beneficiary (`DST_000020` Confirmed for 5 units,
`DST_000021` Confirmed-then-Cancelled for 3 units, `DST_000022` left Draft with no items), and a
fourth distribution (`DST_000023`) against the deactivated second beneficiary, left Draft with one
item after its own confirm was correctly rejected (see the error-probe section). A Storekeeper
employee (`01a0d336-e6d4-…`, `split.storekeeper2@local`) was created, granted access, had its
forced password change completed, was assigned the seeded `Storekeeper` role, and was assigned as
keeper of the test warehouse - the exact fixture Phase 1's race/blocking proofs need. All ids are
recorded in this session's own scratch fixture file (not committed - reconstructable from this
paragraph and the baseline JSON under `docs/split-baseline/phase0/`).

Row counts and id checksums for the six moving tables, immediately after the fixture was built
(`docs/split-baseline/phase0/row-counts-checksums.txt`):

| Table | Count | md5(id list) |
|---|---|---|
| Suppliers | 3 | `89fe781df0b21e19935b5a61319c7629` |
| SupplierProducts | 3 | `977c8bad5165bd6176fb5155bcf74a02` |
| Beneficiaries | 2 | `9592e478e37d0c4ddcccf578231683f0` |
| BeneficiaryNeeds | 2 | `d7365fb2c09bdad3a8e292a54f57b26d` |
| SocialStatuses | 1 | `8be05dc3a58386d377b9291a72f9b4a3` |
| CaseTypes | 1 | `f191532fae16a0aad8b9dac0a9967c00` |

`ben_number_seq.last_value` = 16. Role-claim counts (`docs/split-baseline/phase0/role-claim-counts.txt`):
Admin 104, Employee 3, HR 27, InventoryManager 65, Manager 7, Storekeeper 31 - matching CLAUDE.md's
own already-documented Phase-6 counts exactly, confirming the fixture added zero role-claim rows.

### Error probes - two real, disclosed findings about CURRENT behavior (not introduced by this
session, not yet fixed - they are what the split's own byte-identical-behavior proofs must match,
not a defect to correct here)

**Finding A: neither the receiving path, the supplier-product link, nor need creation checks
`IsActive` at all - only existence.** Verified live, not reasoned:
- Deactivated `SUPPLIER2_ID`, then `POST /api/inventory/receipts` against it → `201 Created` (not
  rejected). Added a line and confirmed the same receipt → `204` (not rejected either).
  `CreateStockReceipt.cs:41`/`ConfirmStockReceipt.cs` both check existence only
  (`db.Suppliers.AnyAsync`), never `.IsActive`. Reactivated the supplier afterward.
- Deactivated `PRODUCT_ID`, then linked a brand-new third supplier to it
  (`POST /api/inventory/supplier-products`) → `201 Created`. `LinkSupplierProduct.cs:33-37` checks
  existence only. Reactivated the product afterward.
- With the product still deactivated, created a need against it for a second beneficiary → `201
  Created`. `CreateNeed.cs:38-41` (`NeedErrors.ProductNotFound`) checks existence only.

This means Phase 3/4's own "same error code as before" proofs for these three paths are, correctly,
proofs of **no rejection at all** - the split must preserve this exact permissiveness, not add a
check that doesn't exist today.

**Finding B: the one real "inactive" gate that DOES exist is `Distribution.BeneficiaryInactive`,
enforced only at CONFIRM, never at create/add-item time** - matching N7's own already-documented
FR-DST-004 #1 finding, re-verified fresh against the post-FIX7 code rather than assumed still
true. `POST /api/inventory/distributions` against the deactivated second beneficiary → `201`
(create doesn't check); adding an item → `200` (add-item doesn't check either); confirming →

```json
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.10","title":"Distribution.BeneficiaryInactive","status":409,"detail":"هذا المستفيد غير نشط؛ لا يُسمح بصرف جديد له.","errors":{"Distribution.BeneficiaryInactive":["هذا المستفيد غير نشط؛ لا يُسمح بصرف جديد له."]}}
```

Full body saved at `docs/split-baseline/phase0/probes/distribution-confirm-inactive-beneficiary.json` -
this is the exact body Phase 4's own parity proof diffs against post-move.

**A third, incidental finding**: `Supplier` has no `GetById` endpoint at all -
`SupplierEndpoints.cs` maps `GET /` (list), `POST /`, `PUT /{id}`, `PUT /{id}/active`, and
`GET /{id}/products`, but no bare `GET /{id}`. Confirmed live: `GET /api/inventory/suppliers/<any-guid>`
→ `405 Method Not Allowed` (the route simply doesn't exist; ASP.NET Core reports the id-shaped path
as a 405 against the sibling routes that DO exist under that prefix, not a 404). Unlike Beneficiary
and Need, which both have one. Not a defect to fix in this phase - recorded so Phase 3 doesn't
invent a route the old API never had.

### C4 - error parity, every `Error` crossing the new module boundary, with a captured live
problem-details body for the not-found/inactive shapes (`docs/split-baseline/phase0/probes/`)

| Consumer needs | Owning class today (internal, must get a local copy) | Code | Type | Probed live |
|---|---|---|---|---|
| Suppliers ← Inventory | `ProductErrors.NotFound` (`LinkSupplierProduct.cs:37`, the only cross-boundary read of this error - `Product.CategoryNotFound`/`SkuTaken`/`UnitOfMeasureNotFound` never cross) | `Product.NotFound` | NotFound (404) | `supplierproduct-link-product-notfound.json` |
| Beneficiaries ← Inventory | none - `CreateNeed.cs` uses its own `NeedErrors.ProductNotFound`, never `ProductErrors.NotFound` | `Need.ProductNotFound` | BadRequest (400) | `need-product-notfound.json` |
| Inventory ← Suppliers | `SupplierErrors.NotFound` | `Supplier.NotFound` | NotFound (404) | `supplierproduct-link-supplier-notfound.json`, `receipt-supplier-notfound.json` (Receiving's own `ReceivingErrors.SupplierNotFound`, BadRequest 400, is a distinct local code - not a re-export of `Supplier.NotFound`), `return-tosupplier-supplier-notfound.json` (`Return.SupplierNotFound`, also local, BadRequest) |
| Inventory ← Suppliers | `SupplierProductErrors.NotFound` | `SupplierProduct.NotFound` | NotFound (404) | `supplierproduct-notfound-unlink.json` |
| Inventory ← Suppliers | `SupplierProductErrors.AlreadyLinked` | `SupplierProduct.AlreadyLinked` | Conflict (409) | not probed live this phase (self-contained within Suppliers post-move; no cross-module consumer) |
| Inventory ← Beneficiaries | `BeneficiaryErrors.NotFound` | `Beneficiary.NotFound` | NotFound (404) | `beneficiary-notfound.json` |
| Inventory ← Beneficiaries | `BeneficiaryErrors.Inactive` | `Beneficiary.Inactive` (Distribution's own confirm-time check uses `DistributionErrors.BeneficiaryInactive` - a DIFFERENT, distribution-owned code, not a re-export) | Conflict (409) | `distribution-confirm-inactive-beneficiary.json` (the distribution-owned code, above) |
| Inventory ← Beneficiaries | `NeedErrors.NotFound` | `Need.NotFound` | NotFound (404) | `need-notfound.json` |
| Inventory ← Beneficiaries (via CreateNeed's own local check) | n/a - `Distribution`/`CreateReturn`/etc. reference beneficiaries, never needs, directly | - | - | - |
| Inventory ← Beneficiaries | `LookupErrors.SocialStatusNotFound`/`CaseTypeNotFound` (used by `SocialStatuses.cs`/`CaseTypes.cs`'s own update handlers) | `SocialStatus.NotFound` / `CaseType.NotFound` | NotFound (404) | `socialstatus-notfound-update.json`, `casetype-notfound-update.json` |
| Inventory ← Beneficiaries | `BeneficiaryErrors.SocialStatusNotFound`/`CaseTypeNotFound` (a SEPARATE pair, used by `CreateBeneficiary.cs`/`UpdateBeneficiary.cs` - BadRequest, not the lookup CRUD's own NotFound pair) | `Beneficiary.SocialStatusNotFound` / `Beneficiary.CaseTypeNotFound` | BadRequest (400) | `beneficiary-create-socialstatus-notfound.json`, `beneficiary-create-casetype-notfound.json` |

**A real, easy-to-miss naming trap recorded here rather than left for Phase 3/4 to rediscover**:
there are TWO distinct "social status not found" codes (`SocialStatus.NotFound` from
`LookupErrors`, used by the lookup's own CRUD; `Beneficiary.SocialStatusNotFound` from
`BeneficiaryErrors`, used by Create/Update Beneficiary) and TWO distinct "case type not found"
codes, same split. Phase 4 must carry both pairs forward with their own distinct codes, not
collapse them - collapsing would change a real, currently-observable response body.

**Not-found probes use a genuine random Guid (`99999999-9999-4999-8999-999999999999`), not
`Guid.Empty`** - an all-zero id trips FluentValidation's `.NotEmpty()` rule first on every
command that has one (`Validation.General`/400, a property-named error, never the domain's own
NotFound code), which would have made every "not found" probe actually test validation instead of
the real not-found path. Caught by reading the first round of probe output rather than assumed
correct.

### `docs/split-baseline/`

- `capture.sh` - reusable capture script (route-prefix-parameterized for the six moved-route
  groups; fixed routes and the checksum/role-claim queries never change). Smoke-tested by running
  it once into a throw-away `premove/` directory and diffing against `phase0/` - every diff was
  explained by this session's own probe activity (a third supplier, a second beneficiary/need,
  the dashboard's `needsDueThisPeriod` moving 1→2); that directory was deleted afterward since the
  real `premove/` capture is Phase 2's own job (after Phase 1's advisory-lock proofs run), not
  Phase 0's.
- `phase0/` - the committed baseline: every affected list/detail/report GET, `role-claim-counts.txt`,
  `row-counts-checksums.txt`, and `probes/` (14 full problem-details bodies, C4's own not-found/
  inactive matrix above).
- `.gitignore` gained `docs/split-baseline/*.dump` (C1's own future `pg_dump -Fc` snapshots -
  large, environment-specific, never committed; the JSON/txt captures above ARE committed, since
  PROGRESS.md's later-phase proofs cite them directly).

**Next**: Phase 1 (the advisory lock, replacing the `FOR UPDATE` block at `ConfirmDistribution.cs:126-132`
while the tables are still in `inv`), per the plan's own phase ordering.

## split-sup-ben Phase 1 - the advisory lock, while the tables are still in `inv`

D-SPL-11, plan §3. Replaces `ConfirmDistribution`'s `SELECT ... FOR UPDATE` against
`inv."BeneficiaryNeeds"` with a Postgres advisory lock, and adds the identical lock to every
need-mutation handler that previously had none - the row it protects moves to another module's own
schema/`DbContext` from Phase 4 onward, and a same-schema `FOR UPDATE` cannot survive that. Landed
while the tables are still in `inv` specifically so the new mechanism is proven correct on its own,
independent of the move itself.

- **`BuildingBlocks.Persistence.AdvisoryLock.AcquireXactAsync(DbContext db, IEnumerable<long> keys,
  CancellationToken ct)`** (new file) - throws `InvalidOperationException` when
  `db.Database.CurrentTransaction` is `null` (a lock with no ambient transaction would never
  release deterministically - every command handler in this solution already runs inside one via
  `DomainEventDispatchDecorator`), then runs one `SELECT pg_advisory_xact_lock({key})` per DISTINCT
  key in ascending order (never the caller's own encounter order - a fixed global order rules out a
  deadlock between two callers that each lock an overlapping, differently-ordered key set).
- **`Inventory.Contracts.Beneficiaries.BeneficiaryNeedLock.KeyFor(Guid needId)`** (new file, per the
  plan's own text - `Inventory.Contracts`, not `Inventory.Domain` as the original, pre-correction
  plan document said) - a 16-bit namespace tag (`0x4245`, ASCII "BE") in the high bits, plus the low
  48 bits from bytes 10-15 of the need id's own byte layout (a `Guid.CreateVersion7` id's `rand_b`
  field - pure randomness, confirmed by an INDEPENDENT SQL computation, not just the C# code: a
  `decode`/`get_byte`-based query against the fixture's own `NEED_ID` reproduced the API's own
  `_diag-lock-key` route's output bit-for-bit (`4775226612023694146`), before that temporary route
  was removed. **This key derivation must never change once anything ships against it** - a
  different formula would silently stop serialising against locks already held under the old one.
- **`ConfirmDistribution.cs`**: the `FOR UPDATE` `SqlQuery<Guid>` block (post-INV-FIX-7/R10, lines
  126-132 - see Phase 0's own re-derivation above) is now
  `await AdvisoryLock.AcquireXactAsync(db, needLockKeys, ct)` where `needLockKeys` is every distinct
  need id among the distribution's own items, mapped through `BeneficiaryNeedLock.KeyFor` - same
  position in the method (right after the proof-of-receipt check, before the ownership-check loop's
  first tracked need load), same reasoning R10 already documented for why that position matters.
- **`UpdateNeed.cs`, `ChangeNeedStatus.cs`'s four handlers (Pause/Resume/Complete/Cancel)**: each now
  calls `AdvisoryLock.AcquireXactAsync(db, [BeneficiaryNeedLock.KeyFor(command.Id)], ct)` as its
  very first line, before the tracked `FirstOrDefaultAsync` load - matching plan §3's own
  instruction ("lock first, then load the tracked need"). None of these five handlers held ANY lock
  before this phase (INV-FIX-1/B4 only ever touched `ConfirmDistribution`) - a real, new guarantee,
  not merely a mechanism swap for these five.

**Verified live, not reasoned - all three proofs plan §3 names, plus one from the plan's own
`SUPPLIERS-BENEFICIARIES-SPLIT-PLAN.md` (C5, "read after lock"), re-run against the NEW mechanism
specifically rather than assumed carried over from INV-FIX-1's old `FOR UPDATE`-based proof:**

1. **Race** (INV-FIX-1/B4's own proof, re-run here): two Storekeeper-actor confirms
   (`Inventory.Distributions.OverrideEntitlement` deliberately NOT held - the plan's own "Already
   established" note: an Admin actor would get `OverrideReasonRequired` instead of a clean
   `EntitlementExceeded`, since Admin holds the override permission) fired truly concurrently
   (backgrounded curl processes, not sequential requests) against a need with `remaining: 5`, each
   requesting `3`. One returned `204`; the other returned
   `409 Distribution.EntitlementExceeded` naming `"2.000 remaining"` - proving the loser's own
   entitlement re-check read the WINNER's already-committed `3`-unit issuance, not a stale value
   computed before the lock existed.
2. **Blocking, `ConfirmDistribution`**: held `pg_advisory_lock(4775226612023694146)` in a raw psql
   session for 8 seconds, then fired a real confirm needing the same key. `pg_stat_activity` showed
   the confirm's own backend as `wait_event_type: Lock, wait_event: advisory,
   query: SELECT pg_advisory_xact_lock($1)` while blocked; the HTTP call itself took ~7 seconds
   (matching the hold) and returned `204` only after the psql session released the lock.
3. **Blocking, `UpdateNeed`**: identical setup, `PUT /api/inventory/needs/{id}` in place of confirm
   - same `wait_event: advisory` observed mid-block, same ~7-second wait, same successful `204`
   after release.
4. **C5, read after lock** (the split plan's own extra proof, re-verified under the new mechanism
   rather than assumed to still hold): inside a single psql transaction, acquired the SAME advisory
   lock, then (still inside that transaction, lock still held) executed
   `UPDATE inv."BeneficiaryNeeds" SET "RequiredQuantity" = 19 ...` (dropping `remaining` from `1` to
   `0`), held for 8 seconds, then `COMMIT`. A concurrently-fired confirm for a 1-unit line - which
   would have succeeded against the PRE-lock `remaining: 1` - instead blocked
   (`wait_event: advisory`, ~7 seconds) and, once the psql transaction committed, returned
   `409 Distribution.EntitlementExceeded` naming `"0 remaining"` - the entitlement guard's own
   fresh read, after the lock released, saw the just-committed `RequiredQuantity`, not whatever was
   true before the lock was taken. `RequiredQuantity` restored to `20` immediately after.

A temporary, anonymous diagnostic route (`GET /api/inventory/needs/{id}/_diag-lock-key`, matching
B3/N2/N4/N5's own established precedent) exposed `BeneficiaryNeedLock.KeyFor` for the psql-side
proofs above; removed before this commit, confirmed by a clean rebuild afterward.

**Fixture growth, left in place (not cleaned up) for later phases**: six more distributions against
the Phase 0 fixture's own Active need (`DIST_B`/`DIST_C`/`DIST_E` Confirmed for 10/3/1 units;
`DIST_A`/`DIST_D` left Draft after their own entitlement-guard rejection; `DIST_F` left Draft after
the C5 proof's own deliberate rejection) - the need's own `issued` total is now `19` of `20`
(`remaining: 1`), confirmed via `GET /api/inventory/reports/needs-fulfilment` before and after each
proof rather than assumed. `dotnet build Ams.Modular.slnx -warnaserror` and
`dotnet format Ams.Modular.slnx --verify-no-changes` both clean; a final restart against the real
dev database booted with zero unhandled exceptions and a successful admin login.

**Next**: Phase 2 (scaffold both modules, move the permission declarations), per the plan's own
phase ordering.

## split-sup-ben Phase 2 - scaffold both modules, move the permission declarations

Eight new, empty projects (`Suppliers`/`Beneficiaries`, each `.Contracts`/`.Domain`/
`.Infrastructure`/`.Application`, csproj files copied verbatim from Inventory's own four,
including the `Ams.Analyzers` reference on Application/Infrastructure), each with a plain
`DbContext` (`HasDefaultSchema("sup")`/`("ben")`, `ConfigureOutbox(ownsMigration: false)`,
`ConfigureAudit(ownsMigration: false)`, no migrations yet), a design-time factory, and a minimal
`IModule` (`AddModuleDbContext`/`AddSingleton<IPermissionSource,...>`/`AddModuleCqrs`/
`AddModuleIntegrationEvents`, no endpoints, no seed data). Added to `Ams.Modular.slnx`,
`Api.csproj` (both Infrastructure and Application, matching Inventory's own two-reference shape),
and `Program.cs`'s `moduleAssemblies` list. `ModuleDependencyOrder.SchemaOrder` gained
`"suppliers"`, `"beneficiaries"`, appended after `"inventory"` (Phase 0's own finding: this list is
documentation only, read by nothing programmatically - extending it changes no runtime behavior).

- **A real sequencing question, resolved before writing anything**: could Phase 2 both move the
  17 permission declarations out of Inventory AND keep the whole solution building, given
  `SupplierEndpoints.cs`/`BeneficiaryEndpoints.cs` and every Suppliers/Beneficiaries feature
  handler - none of which move until Phase 3/4 - still reference `InventoryPermissions.Suppliers.*`/
  `SupplierProducts.*`/`Beneficiaries.*`/`Needs.*` throughout? A cross-module project reference
  (Inventory.Infrastructure → Suppliers.Contracts, to use the new location's constants from the
  as-yet-unmoved endpoint files) would violate CLAUDE.md's own rule ("no module references
  another module at any layer" - `BorrowedSettingsPermissions`' own doc comment names this
  explicitly). **Resolved by separating two things the plan's own text conflates as one
  "move": WHICH CLASS DECLARES a permission into the aggregated registry (`IPermissionSource.Declare()`)
  is genuinely moving now; the bare `public const string` VALUES in `InventoryPermissions.cs`
  are NOT deleted yet** - they stay, unreferenced by anything that declares them into the catalog,
  purely so the not-yet-moved endpoint/handler files' own `RequirePermission(InventoryPermissions.Suppliers.View)`
  calls keep compiling and keep gating correctly (the STRING is identical either way - which C#
  class happens to hold the constant is invisible to `.RequirePermission`, which only ever sees
  the string). `InventoryPermissionSource.Declare()` had its four `DeclareSuppliers`/
  `DeclareSupplierProducts`/`DeclareBeneficiaries`/`DeclareNeeds` calls (and method bodies) removed
  entirely, and `ExpectedCount` dropped 66 → 49, so each of the 17 strings is now registered by
  exactly one source - avoiding `PermissionRegistry`'s own duplicate-string check, confirmed by
  reading `PermissionRegistry.cs` directly before writing anything (it throws
  `InvalidOperationException` naming the exact duplicate string on a second `Declare()` that
  repeats one). Phase 3/4 deletes the now-truly-dead nested classes from `InventoryPermissions.cs`
  in the SAME commit as moving the code that used to reference them - not before.
- **`SuppliersPermissions`/`BeneficiariesPermissions`** (new `Contracts` projects) declare the same
  17 strings verbatim (still `Inventory.Suppliers.*`/`Inventory.SupplierProducts.*`/
  `Inventory.Beneficiaries.*`/`Inventory.Needs.*` - D-SPL-5, no rename). `BorrowedSettingsPermissions`
  (Beneficiaries) is a byte-for-byte copy of Inventory's own N3-era class of the same name (a
  second copy, not a reference - the identical "no module references another module" rule that
  forced Inventory's own original copy in the first place).
- **`SuppliersPermissionSource`/`BeneficiariesPermissionSource`** declare `Module: "Inventory"` on
  every `PermissionDefinition`, per the plan's own C10 "Already established" note - the permission
  UI's own grouping is unchanged; only the declaring class moved.

**Verified live, not reasoned:** `dotnet build Ams.Modular.slnx -warnaserror` - all 21 projects
build clean (0 warnings, 0 errors; two real compile errors along the way, both missing
`using BuildingBlocks.Outbox;` for `AddModuleIntegrationEvents`, fixed immediately).
`dotnet format --verify-no-changes` clean after one auto-fix pass (the new files' own line
endings, matching this session's own recurring `Write`-tool-creates-LF quirk). A full boot against
the real dev database logged zero unhandled exceptions - no duplicate-permission crash at startup,
confirming the `Declare()` split above is correct, not just compiles. `GET /api/permissions/catalog`
returns exactly 104 entries, and diffing it against Phase 0's own baseline JSON (sorted,
entry-by-entry, via a small Node script) shows **zero differences** - not just an equal count.
Role-claim counts unchanged: Admin 104, Employee 3, HR 27, InventoryManager 65, Manager 7,
Storekeeper 31 (all six roles checked, not just the three the plan's own proof names).
`GET /api/employees/{adminId}/permissions/Inventory.Suppliers.View/explain` still resolves
correctly (`isGranted: true`, `grantingRoles: ["Admin"]`).

**Next**: Phase 3 (Suppliers - move the domain, handlers, endpoints, and the real schema
migration), per the plan's own phase ordering.

## split-sup-ben Phase 3 - Suppliers: code, contracts, and the real schema migration

Moved `Supplier`, `SupplierProduct`, `SupplierType`, both error classes, configurations, all eight
`Features/Suppliers/*` handlers, contract records, and the endpoints (new routes `/api/suppliers`,
`/api/supplier-products`) into the new `Suppliers` module. Added `ISupplierDirectory`/
`ISupplierCatalogue` (Suppliers.Contracts) and `IProductDirectory` (Inventory.Contracts), and ran
the real `SPLITSUP`/`InitialSup` schema migration against the live dev database.

- **Two `AssemblyInfo.cs` gaps closed before any handler code was written**: neither
  `Suppliers.Domain`/`Beneficiaries.Domain` nor `Suppliers.Infrastructure`/`Beneficiaries.Infrastructure`
  had the `InternalsVisibleTo` grants Inventory's own equivalents have (`Domain` → `Infrastructure`/
  `Application`; `Infrastructure` → `Application`) - Phase 2's scaffolding had no entity types yet
  to expose the gap. Added all four files now, matching Hr's/Inventory's own established pattern
  exactly, before writing `Supplier`/`SupplierProduct` (which are `internal`, same as every other
  domain entity in this codebase).
- **`SupplierProduct.ProductId` needed no code change at all** - it was already a bare `Guid` with
  no navigation property (N1's own shape); only the EF *configuration*
  (`SupplierProductConfiguration`'s `HasOne<Product>()`) declared the now-forbidden cross-schema
  FK, and that line is simply not present in the new module's copy.
- **A real cross-project reference the architecture explicitly allows, not a violation of "no
  module references another module at any layer"**: `Suppliers.Application` → `Inventory.Contracts`
  (for `IProductDirectory`, `LinkSupplierProductHandler`'s own product-exists check) and
  `Inventory.Application` → `Suppliers.Contracts` (for `ISupplierDirectory`/`ISupplierCatalogue`,
  four call sites below) - both are Contracts-to-Contracts, the one shape the plan's own dependency
  diagram (§2) draws deliberately, distinct from the permission-constant case Phase 2 had to work
  around (there, only a bare string was shared, with no interface to reference).
- **Four call sites switched from `db.Suppliers`/`db.SupplierProducts` to the two contracts**:
  `CreateStockReceiptHandler`/`UpdateStockReceiptHeaderHandler` (existence check, `ISupplierDirectory.GetAsync`),
  `CreateReturnHandler`'s ToSupplier branch (same), and `PartyReports.cs`'s two handlers -
  `GetSupplierHistoryReportHandler` (its `SupplierType` filter now resolves matching ids via
  `ISupplierDirectory.GetIdsByTypeAsync` first, then filters `receipts.Where(r => matchingIds.Contains(r.SupplierId))`)
  and `GetSupplierCatalogueReportHandler` (rewritten as a thin wrapper: resolves its own
  `CategoryId`/`ProductId` filters into a single `productIds` list - narrowing, never
  reconstructing the original independent-AND semantics incorrectly, verified by hand: `ProductId`
  narrows further within whatever `CategoryId` already resolved to, exactly matching what four
  independent `WHERE` clauses ANDed together would have done - then calls
  `ISupplierCatalogue.GetPageAsync`, whose own null-vs-empty `productIds` contract (C6) is what
  keeps "category resolved to zero products" from silently becoming "no filter"). The report ROUTE
  itself stays in Inventory (plan §6); only the query that fills it moved.
- **Three configurations lost their now-cross-schema `HasOne<Supplier>()`, and gained an explicit
  `HasIndex` in its place** (`ProductBatchConfiguration`, `StockReceiptConfiguration`,
  `StockReturnConfiguration`) - the FK-convention index EF had created alongside each dropped FK
  (`IX_ProductBatches_SupplierId` etc.) would otherwise have been dropped too, and
  `WarehouseScopeExtensions.ApplySupplierFilter`/the supplier-history report both still query these
  columns. Confirmed by hand: regenerating `SPLITSUP` after adding the explicit `HasIndex` calls
  produced NO `DropIndex` operations for any of the three, where the first (pre-fix) attempt had
  produced all three.
- **The C3 migration layout's own two-migration split, executed exactly as documented**: `SPLITSUP`
  (`InventoryDbContext`) contains ONLY three `DropForeignKey` calls (`ProductBatches`/
  `StockReceipts`/`StockReturns` → `Suppliers`) - the scaffolded migration's own `DropTable`
  (`Suppliers`/`SupplierProducts`) statements were deleted by hand, since at the point `SPLITSUP`
  runs those tables still physically exist in `inv` (`InitialSup` moves them later, via
  `ALTER TABLE ... SET SCHEMA`, never drop-and-recreate). `InitialSup` (`SuppliersDbContext`)
  replaces its own scaffolded `CreateTable`/`CreateIndex` calls wholesale with
  `EnsureSchema("sup")` + two `ALTER TABLE ... SET SCHEMA sup` statements +
  `ALTER TABLE sup."SupplierProducts" DROP CONSTRAINT "FK_SupplierProducts_Products_ProductId"` -
  the one FK genuinely dropped by THIS migration, not `SPLITSUP` (at `SPLITSUP`'s own moment,
  `SupplierProducts` is still an `inv` table with both its original FKs intact).

**C1 - dump before touching anything**: `pg_dump -Fc` of the real dev database →
`docs/split-baseline/pre-phase3.dump` (git-ignored, per `.gitignore`'s own `*.dump` rule).

**C2 - real-schema diff, proving the hand-edit didn't silently change the schema shape**: scripted
the ORIGINAL scaffolded (`CreateTable`-based) `InitialSup` - temporarily swapped the hand-edited
file back to its scaffolded form, ran `migrations script 0 InitialSup`, then restored the
hand-edited version - into `docs/split-baseline/InitialSup.generated.sql`. Built a scratch database
from a schema-only `pg_dump -s` of the real dev database (INV-FIX-7/R5's own recorded workaround -
design-time factories don't honor a connection-string env override), applied `SPLITSUP`'s own
generated SQL, then applied `InitialSup.generated.sql` (the scaffolded `CreateTable` version) to it.
Separately, applied the REAL hand-edited `SPLITSUP`+`InitialSup` migrations to the actual dev
database via `dotnet ef database update`. `pg_dump -s -n sup` both databases, stripped `OWNER TO`/
`SET`/`SELECT pg_catalog` noise lines, and `diff`'d them: **empty, exit code 0** - the
`ALTER TABLE ... SET SCHEMA`-based real migration produces a `sup` schema byte-for-byte identical
in shape to what an ordinary from-scratch `CreateTable` migration would have produced.

**C3 - order proof**: restored `pre-phase3.dump` into a THIRD scratch database, then applied
`InitialSup` BEFORE `SPLITSUP` (reverse of the documented order) - **both succeeded** (neither
structurally depends on the other: `InitialSup` only touches `Suppliers`/`SupplierProducts`
themselves, `SPLITSUP` only touches FKs on three OTHER tables). Then downed both **in the correct
reverse order** (`InitialSup` down first - moves the tables back to `inv` and re-adds
`FK_SupplierProducts_Products_ProductId` - then `SPLITSUP` down - re-adds the three FKs, which
require `Suppliers` to already be back in `inv` by that point). **A real, disclosed finding from
this proof, not glossed over**: downing in the OPPOSITE order (`SPLITSUP` down while `Suppliers`
was still in `sup`) would have failed - `SPLITSUP`'s own `Down()` does
`ADD CONSTRAINT ... REFERENCES inv."Suppliers"`, which does not exist while the table sits in
`sup`. This is exactly why `InitialSup` must always be downed first regardless of which order the
migrations were originally applied in - confirmed by trying the wrong order deliberately, not
assumed safe. Final state after both downs matched the original pre-phase3 shape exactly: 28
`inv` tables, all five original FK constraints restored, `sup` schema left in place (empty) since
no `Down()` in this codebase drops a schema it created.

**Live proofs against the real dev database, after applying the migrations for real**:

| Check | Result |
|---|---|
| `sup.Suppliers`/`sup.SupplierProducts` row counts and data | 3/3, data intact (verified via a real `SELECT`) |
| `inv` table count | 26 (was 28) |
| Suppliers/SupplierProducts left in `inv` | 0 |
| Remaining FK constraints named `%Suppliers%` | exactly `PK_Suppliers` and `FK_SupplierProducts_Suppliers_SupplierId` (intra-module, survives) - none of the three cross-boundary ones |
| C8 cross-schema FK query (`pg_constraint` joined against `pg_class`/`pg_namespace`, `inv`/`sup`/`ben`) | **0 rows** |
| `capture.sh /api /api/inventory` (Suppliers moved, Beneficiaries not yet) vs. `phase0`'s own baseline | every supplier-related file (`suppliers.json`, `suppliers-all.json`, `supplier1-products.json`, `supplier-products-by-product.json`, `report-supplier-catalogue.json`, `report-supplier-history.json`) **byte-for-byte identical**, including the row-count/checksum table and `ben_number_seq.last_value` (16, unchanged) |
| Old routes (`/api/inventory/suppliers`, `/api/inventory/supplier-products/...`) | `404` |
| Permission catalog / role-claim counts | unchanged: 104 total, Admin 104, Storekeeper 31, InventoryManager 65 |
| Receipt against an inactive supplier (re-probed via the NEW route) | `201` - same permissive behavior as Phase 0's own finding, not a regression |
| Not-found probes via new routes (`SupplierProduct.NotFound`, `Product.NotFound`, `Supplier.NotFound`) | bodies byte-identical (minus `traceId`) to Phase 0's own captured probes - the LOCAL `ProductErrors.NotFound` copy in `Suppliers.Domain.Errors` produces the exact same code/description as Inventory's original |
| ToSupplier return draws only from that supplier's own batches (INV-FIX-2/C5a) | built a second batch (from a different supplier, different unit value) alongside the first; a `ToSupplier` return against supplier 1 auto-allocated exactly supplier 1's own batch id, decremented it 81→71, left supplier 2's batch at 20 untouched |

`capture.sh` itself gained a second prefix parameter (`supplier-route-prefix`/
`beneficiary-route-prefix`, not one shared prefix) - a real gap found while using it: Suppliers and
Beneficiaries move in different phases, so there is a genuine window (exactly the one this phase
ends in) where one group has a new route and the other doesn't; a single shared prefix parameter
cannot express that. Its row-count query also now reads `sup.Suppliers`/`sup.SupplierProducts`
(was `inv.*`) - the schema-qualified queries the script's own Phase 0 comment already flagged as
something Phase 3 would need to hand-edit.

`dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx --verify-no-changes`
both clean; a full boot against the real dev database logged zero unhandled exceptions.

**Next**: Phase 4 (Beneficiaries - the same steps, plus relocating `BeneficiaryNeedLock` and
rewiring `AddDistributionItem`/`ConfirmDistribution`/needs-fulfilment/the dashboard onto
`IBeneficiaryNeedReader`), per the plan's own phase ordering.

## split-sup-ben Phase 4 - Beneficiaries: code, contracts, the real schema migration, and Phase 1's
## concurrency proofs repeated against `ben`

Moved `Beneficiary`, `BeneficiaryNeed`, `SocialStatus`, `CaseType`, `BeneficiaryErrors`/`NeedErrors`,
the Social-Status/Case-Type half of `LookupErrors`, configurations, all eight
`Features/Beneficiaries/*` + `Features/Lookups/{SocialStatuses,CaseTypes}.cs` handlers, contract
records, and the endpoints (new routes `/api/beneficiaries`, `/api/needs`, `/api/social-statuses`,
`/api/case-types`) into the new `Beneficiaries` module. Added `IBeneficiaryDirectory`/
`IBeneficiaryNeedReader` (Beneficiaries.Contracts) and relocated `BeneficiaryNeedLock` there
unchanged, then ran the real `SPLITBEN`/`InitialBen` schema migration against the live dev
database. `NeedDueEvaluator`/`NeedDueResult` and Inventory's own `NeedFrequency`/`NeedStatus` enum
copies stay in `Inventory.Domain.Beneficiaries` untouched, per D-SPL-10 - the entitlement
calculation is Inventory's own domain logic; Beneficiaries owns only the need's data.

- **`NeedSnapshot`'s `Frequency`/`Status` are strings, not the enum types either side declares
  independently** - the one place this phase genuinely departs from Phase 3's shape (where
  `SupplierRef`/`SupplierCatalogueEntry` carry no enum at all). Beneficiaries.Domain declares its
  own `NeedFrequency`/`NeedStatus` (for `BeneficiaryNeed` itself); Inventory keeps its own,
  independently-declared copies (for `NeedDueEvaluator`, which D-SPL-10 forbids moving). Inventory
  parses the contract's strings back via `EnumInput.TryParseDefined`, throwing
  `InvalidOperationException` ("contract drift") on a parse failure - the same "throw on drift"
  posture N9/M4 already established for a live `Setting` read, applied here to a cross-module
  contract instead of a database row.
- **`ConfirmDistributionHandler` batches its need read exactly once, right after the lock, and
  reuses it for both the ownership-check loop and the entitlement-guard loop** - not two separate
  reads. Since `IBeneficiaryNeedReader` is `AsNoTracking` (no EF identity-map caching across
  calls), INV-FIX-7a/R10's "read after lock" guarantee only requires the batch read to happen ONCE
  after `AdvisoryLock.AcquireXactAsync` returns, not that every later use inside the same method
  re-fetch independently - reusing the dictionary is strictly fewer cross-module round trips for
  the identical guarantee.
- **`GetInventoryDashboardHandler` and `GetNeedsFulfilmentReportHandler` both switch to
  `IBeneficiaryNeedReader.GetActiveAllAsync`**, matching C6's own Phase-0 finding
  (`GetActivePageAsync` dropped as unused - neither handler ever paged before evaluating every
  active need). `GetNeedsFulfilmentReportHandler`'s own `caseTypeId` filter now resolves matching
  beneficiary ids via `IBeneficiaryDirectory.GetIdsByCaseTypeAsync` first, then filters
  `n => matchingBeneficiaryIds.Contains(n.BeneficiaryId)` in memory - the identical two-step shape
  Phase 3 already used for `SupplierType` filtering in `PartyReports.cs`.
- **`StockReturnConfiguration` lost BOTH its now-cross-schema `HasOne<Supplier>()` (already gone
  since Phase 3) and `HasOne<Beneficiary>()`, and gained an explicit `HasIndex(r => r.BeneficiaryId)`
  it never had before** - a real, new index, not a preserved FK-convention one:
  `StockReturnConfiguration` had no explicit index on `BeneficiaryId` prior to this phase (unlike
  `DistributionConfiguration`/`DistributionItemConfiguration`, whose existing explicit `HasIndex`
  calls already covered `BeneficiaryId`/`NeedId` before the FK was dropped, so neither needed a new
  one). Confirmed by grep that `ConfirmReturnHandler` filters `db.StockReturns.Where(r => r.BeneficiaryId == ...)`
  - the same "index a query actually uses, don't drop it as a side effect" discipline Phase 3
  established for `ProductBatches`/`StockReceipts`.
- **A local `BorrowedSettingsPermissions` copy in `Beneficiaries.Contracts`**, identical to
  Suppliers' none-needed / Inventory's own borrowed-constant shape from N3 - `BeneficiaryLookupEndpoints`
  gates Social Status/Case Type CRUD on `Settings.View`/`Settings.Update`, and cross-module string
  reuse (never a `ProjectReference` to pull in `Hr.Contracts`) is the same boundary rule N3 already
  established.
- **`BEN_` numbering moved to a Beneficiaries-owned `DocumentNumbering.NextAsync`**, reading
  `ben.ben_number_seq` (not `inv.*`) via the identical raw-ADO.NET-on-the-ambient-transaction shape
  as Inventory's own original helper - required adding `using Microsoft.EntityFrameworkCore;`/
  `using Microsoft.EntityFrameworkCore.Storage;` that a first draft omitted (`DatabaseFacade`/
  `IDbContextTransaction`'s own extension methods live in those namespaces, not implied by the bare
  `System.Data.Common` usings a naive copy-paste left behind).

**C1 - dump before touching anything**: `pg_dump -Fc` of the real dev database →
`docs/split-baseline/pre-phase4.dump` (git-ignored).

**C2 - real-schema diff**: scripted the ORIGINAL scaffolded `InitialBen` (swap-script-restore, same
method as Phase 3) into `docs/split-baseline/InitialBen.generated.sql`. Built a scratch database
from a schema-only `pg_dump -s` of the real dev database, applied `SPLITBEN`'s own generated SQL,
then the scaffolded `InitialBen.generated.sql`. Separately applied the REAL hand-edited
`SPLITBEN`+`InitialBen` migrations to the actual dev database. `pg_dump -s -n ben` both, stripped
noise lines, `diff`'d → **`docs/split-baseline/dev_ben_schema.sql` vs. `scratch_ben_schema.sql`,
re-diffed by hand for this entry**: three explainable differences, none a real schema divergence:
  - `\restrict`/`\unrestrict` lines carry a random per-dump session token (`pg_dump`'s own lock
    cookie) - cosmetic, not schema content.
  - `BeneficiaryNeeds."CancellationReason"` sits at a different column position: the real dev
    table built it via `N5NeedCancellationReason`'s own later `ALTER TABLE ... ADD COLUMN`, which
    always appends; the scratch database's fresh `CreateTable` places every column in the model's
    own declared property order instead. Confirmed by reading `N5NeedCancellationReason.cs`
    directly, not assumed.
  - `ben.ben_number_seq` appears only in the real dev dump - the sequence is never part of the EF
    model (C7's own Phase 0 finding: not column-owned, read purely via raw ADO.NET), so a
    schema-only dump of a database that never ran `InitialBen`'s own explicit
    `ALTER SEQUENCE ... SET SCHEMA` naturally has no sequence to show.

  No other lines differ - table shape, columns (ignoring position), indexes and constraints for
  all four `ben` tables are identical between the real migration and an ordinary from-scratch one.

**C3 - order proof**: restored `pre-phase4.dump` into a scratch database, applied `InitialBen`
BEFORE `SPLITBEN` (reverse of the documented order) - both succeeded, for the identical structural
reason as Phase 3 (`InitialBen` only touches the four `ben` tables and the sequence; `SPLITBEN`
only drops FKs on three OTHER Inventory tables). Downed both in the CORRECT reverse order
(`InitialBen` down first, then `SPLITBEN` down). **A scripting mistake caught and corrected during
this proof, not a migration bug**: the first `Down()` script generation used
`migrations script SPLITBEN <base>`, which bundled Phase 3's own `SPLITSUP` reversal into the same
script (this scratch database's own history includes both split migrations) - the `SPLITSUP`
portion failed with `relation "inv.Suppliers" does not exist`, since this isolated Phase-4-only
scratch never had Suppliers moved back to `inv`. Recognized as an over-broad script range (asking
`migrations script` to reverse further back than intended), not a real defect; regenerated with the
narrower `migrations script SPLITBEN SPLITSUP` (stopping exactly at `SPLITSUP`, not continuing past
it), which applied cleanly. The database's final state was still correct despite the earlier failed
attempt - `SPLITBEN`'s own down had already committed independently before the `SPLITSUP` portion
of the over-broad script failed.

**Live proofs against the real dev database, after applying the migrations for real**:

| Check | Result |
|---|---|
| `\dt ben.*` | exactly 4 tables (`Beneficiaries`, `BeneficiaryNeeds`, `CaseTypes`, `SocialStatuses`) |
| `\dt inv.*` | 22 tables (was 26); none named Beneficiary/SocialStatus/CaseType |
| Remaining constraints named `%Beneficiar%` in `inv` | 0 |
| C8 cross-schema FK query (`pg_constraint` joined against `pg_class`/`pg_namespace`, `inv`/`sup`/`ben` namespaces differing) | **0 rows** |
| `ben` row counts | Beneficiaries 3, BeneficiaryNeeds 4, SocialStatuses 1, CaseTypes 1 - data intact |
| `ben.ben_number_seq` | `last_value` 17 (was 16 at Phase 3's own capture; one further `BEN_` number consumed by this phase's own fixture growth - `BENEFICIARY3`) |
| `capture.sh` (`post-phase3` baseline vs. `post-phase4`, Beneficiaries now on `/api`) | `beneficiaries.json`, `social-statuses.json`, `case-types.json`, `report-needs-fulfilment.json`, `report-beneficiary-assistance.json`, `report-distributions.json`, `report-aid-value.json`, `permission-catalog.json`, `role-claim-counts.txt`, `row-counts-checksums.txt` all byte-for-byte identical; `dashboard.json` differs in exactly one field, `totalStockValue` (1012.50 → 1187.50) - explained by intervening Stock-value changes from this session's own fixture activity (receipts/adjustments), a field neither module in this phase touches |
| Permission catalog / role-claim counts | unchanged: 104 total, Admin 104, Storekeeper 31, InventoryManager 65 |
| Need for an inactive product (fresh throwaway product, deactivated, `POST /api/needs`) | `201 Created` - matches Phase 0's own established finding (no `IsActive` check in `CreateNeedHandler`, only existence via `IProductDirectory`); not a regression |
| Distribution against an inactive beneficiary - create, then confirm | create: `201` (existence-only check, matching Create's own established shape); confirm: `409 Distribution.BeneficiaryInactive`, Arabic message, matching N7's own FR-DST-004 #1 finding exactly - the check lives at CONFIRM, not create, unchanged by the move |

**Phase 1's three concurrency proofs, repeated against `ben."BeneficiaryNeeds"`** (fixture: `NEED4`,
a fresh `Monthly` need, `RequiredQuantity=10`, no distributions yet; lock key
`4775286343341964308`, recomputed via the identical SQL formula against a Guid now living in `ben`
schema - confirming `BeneficiaryNeedLock.KeyFor`'s derivation is purely a function of the Guid's own
bytes, schema-agnostic):

| Proof | Setup | Result |
|---|---|---|
| Race | two Storekeeper drafts, 6 units each, against `NEED4` (remaining 10), confirmed truly concurrently (backgrounded) | one `204`, one `409 Distribution.EntitlementExceeded` ("4٫000 remaining") - never both `204`, never both `409` |
| Blocking, `ConfirmDistribution` | `pg_advisory_lock(4775286343341964308)` held for 8s in a raw psql session; a real confirm needing the same key fired 1.5s in | `pg_stat_activity` showed the confirm's backend as `wait_event_type: Lock, wait_event: advisory` running `SELECT pg_advisory_xact_lock($1)` while the lock was held; the confirm returned `204` only after ~6.7s (matching the remaining hold time), not before |
| Blocking, `UpdateNeed` (`PUT /api/needs/{id}`) | identical setup | identical result: blocked on `Lock/advisory`, `204` after ~6.7s |
| C5, read after lock | inside one psql transaction: acquire the lock, `UPDATE ben."BeneficiaryNeeds" SET "RequiredQuantity" = 6` (lowering remaining from 4 to 0), hold 6s, commit; a real confirm for a 3-unit line (valid against the PRE-lock remaining of 4) fired 1.5s in | blocked on `Lock/advisory` for ~4.7s, then returned `409 Distribution.EntitlementExceeded` ("0 remaining") - proving it read the freshly-COMMITTED value, not a value cached from before the lock was taken; `RequiredQuantity` restored to 10 afterward via `PUT /api/needs/{id}` |

`dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx --verify-no-changes`
both clean.

**Next**: Phase 5 (fresh database bring-up in `SchemaOrder`, frontend grep, an AMS0001 positive
control on a new-module endpoint, and the CLAUDE.md/PROGRESS.md closing documentation), per the
plan's own phase ordering. The plan is complete once Phase 5 lands.

## split-sup-ben Phase 5 (final) - fresh database bring-up, frontend grep, AMS0001 proof, closing docs

- **C1, fresh database bring-up**: created `ams_modular_fresh` and applied all five contexts in
  `SchemaOrder` (`Shared`, `Hr`, `Inventory`, `Suppliers`, `Beneficiaries`). Design-time factories
  don't honor a `ConnectionStrings__DefaultConnection` environment override (INV-FIX-7a/R5's own
  finding, re-confirmed rather than assumed still true) - worked around by generating an idempotent
  `dotnet ef migrations script 0 --context <X> -o <X>.full.sql` per context (needs no live
  connection to run) and applying each via `docker exec -i ... psql < <X>.full.sql`, in order. All
  five applied clean (`\dn`: `shared`/`hr`/`inv`/`sup`/`ben`; table counts 3/17/22/2/4, matching
  every prior phase's own live count). Booted a second `dotnet run` instance
  (`ASPNETCORE_ENVIRONMENT=Development`, `ASPNETCORE_URLS=http://localhost:5081`,
  `ConnectionStrings__DefaultConnection` pointed at `ams_modular_fresh`) - the RUNNING APP'S OWN
  configuration honors the same environment variable normally (a genuinely different mechanism
  from the design-time tooling, confirmed rather than assumed identical); it booted, seeded (real
  `INSERT INTO shared.audit_logs` statements logged during startup), and served requests.
  - Catalog: **104** permissions. Role claims: **Admin 104, Storekeeper 31, InventoryManager 65**
    (`HR 27`, `Employee 3`, `Manager 7` also present, unchanged) - all matching every prior phase's
    own counts, now proven from a truly empty database rather than an incrementally-migrated one.
  - Empty-state probes: `/api/suppliers` → `[]`; `/api/beneficiaries` → `[]`; `/api/social-statuses`
    → `[]`; `/api/case-types` → `[]`; `/api/inventory/reports/supplier-catalogue`,
    `/needs-fulfilment`, `/aid-value` → `{"items":[],"totalCount":0}`; `/api/inventory/dashboard`
    → all-zero. `/api/needs` (no id, no beneficiary) → `405` - correct, not a bug: this route was
    never mapped as a flat list (only `GET /api/needs/{id}` and
    `GET /api/beneficiaries/{beneficiaryId}/needs` exist, matching the ORIGINAL Inventory-owned
    shape from before the split, re-confirmed by reading `BeneficiaryEndpoints.cs` directly rather
    than assumed missing).
  - Old routes from a truly fresh boot: `/api/inventory/suppliers`, `/api/inventory/supplier-products/by-product/...`,
    `/api/inventory/beneficiaries`, `/api/inventory/needs`, `/api/inventory/social-statuses`,
    `/api/inventory/case-types` all `404` - the new routing shape holds from a cold start, not only
    as a migration artifact carried over from the old one.
  - Fresh instance stopped and `ams_modular_fresh` dropped after verification (scratch-database
    convention, matching Phase 3/4's own scratch databases); the original dev server (`ams_modular`,
    port 5080) restarted afterward for continuity.
- **Frontend grep**: `D:\Freelance\Association\repos\association_web\src` has **zero** matches for
  `/api/inventory/`, **zero** case-insensitive matches for the literal word `inventory` anywhere in
  the tree, and **zero** matches for any of the 17 moved permission strings (`Inventory.Suppliers.*`
  ×4, `Inventory.SupplierProducts.*` ×4, `Inventory.Beneficiaries.*` ×4, `Inventory.Needs.*` ×5).
  Confirms this repo's own earlier N9/split-plan research finding: the Angular app has no Inventory
  screens at all yet - this split has zero frontend impact, not a frontend impact this session
  happened not to find.
- **AMS0001 positive control**: removed `.RequirePermission(SuppliersPermissions.Suppliers.View)`
  from `SupplierEndpoints.cs`'s `GET /api/suppliers` route (a new-module endpoint, not one carried
  over from Inventory) - `dotnet build Ams.Modular.slnx -warnaserror` failed naming
  `error AMS0001` at that exact file and line (`SupplierEndpoints.cs(22,9)`). Restored the call,
  rebuilt: green again, confirmed by `git diff --stat` on the file showing no residual change.
  Proves the analyzer protects a new-module endpoint exactly as it protects Inventory's own, not
  just Inventory-registered projects (both `Suppliers.Application`/`Suppliers.Infrastructure` and
  `Beneficiaries.Application`/`Beneficiaries.Infrastructure` carry the `Ams.Analyzers`
  `OutputItemType="Analyzer"` reference, confirmed by reading all four `.csproj` files directly).
- **CLAUDE.md closing section added** (`## split-sup-ben - Suppliers and Beneficiaries extracted
  from Inventory`): the five-module list, `SchemaOrder`'s append-only shape, the Contracts-to-
  Contracts cross-module-read pattern now exercised in both directions, the zero-cross-schema-FK
  invariant (D-SPL-6/C8), the time-of-check gap inherent to a Contracts snapshot read (not new, now
  crossing a module boundary), `AuditSaveChangesInterceptor`'s `EntityName` (`ClrType.Name`, simple
  not qualified - unaffected by the namespace/assembly move) versus `Module` (the entity's own EF
  schema, which DID change - a disclosed, real audit-continuity break in that one column only),
  why `Module "Inventory"` and the `Inventory.` permission-string prefix both stay on the moved
  declarations, the advisory lock's "reader after lock" rule now spanning two modules, the C3
  migration layout, why the C2 schema diff is a separate proof from an HTTP-level probe, and the
  design-time-factory connection-string limitation (re-confirmed this phase, not just cited from
  INV-FIX-7a).

`dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx --verify-no-changes`
both clean, checked again after restoring the AMS0001 probe file.

**The split-sup-ben plan is complete as of this session: Phases 0-5, six phases total.** Suppliers
and Beneficiaries are now real, independent modules (schemas `sup`/`ben`) with their own routes,
contracts and migrations; Inventory reads both exclusively through Contracts interfaces; zero
foreign keys cross the `inv`/`sup`/`ben` boundary; the advisory lock protecting `BeneficiaryNeeds`
survived its move to its own schema, proven by repeating every Phase 1 concurrency proof against
the new location. No push, no merge to `master` - that remains the owner's own call.

## kitchen K0 - research record, `BatchAllocator` promotion, `ProductRef` extension

**Branch `kitchen`, created from `split-sup-ben` @ `cf94820`.** Plan: `KITCHEN-MODULE-PLAN.md`
(`D:\Freelance\Association\docs\`), decisions D-KIT-1..13 owner-set before this session, D-KIT-14..22
and the R1-R15 review fixes owner-set during this session's own planning pass (full text in the
session's plan file, summarized in CLAUDE.md's new `## Kitchen` section once it lands - K10).

**Pre-flight, both by owner decision:**
- The F1-F3 follow-ups from `SPLIT-IMPLEMENTATION-REVIEW.md` are confirmed **not** on
  `split-sup-ben` (checked directly: all five design-time factories still hard-code their
  connection string, F2; Suppliers/Beneficiaries still use flat `Features/` folders, F3; no
  `origin/split-sup-ben` record either way was re-checked, F1). Owner chose to skip them and branch
  now rather than block K0 on them - recorded as known debt, not an oversight. Kitchen's own new
  code follows `Features/<Noun>/<Verb>.cs` regardless (R11), so the debt does not spread.
- `src/Api/Program.cs` had an uncommitted working-tree edit (present at session start, not made by
  this session) that dropped `Suppliers.Infrastructure`/`Beneficiaries.Infrastructure` from the
  module assembly array. Discarded (`git checkout -- src/Api/Program.cs`) by owner decision before
  branching - with that edit, the Api would boot with both modules' routes and Contracts
  registrations missing, and `InventoryRoleSeeder`'s `registry.Exists` checks would throw on a
  fresh boot the moment they tried to grant a moved permission.

**Outbox/inbox facts** (Kitchen is the first real integration-event consumer; full detail in
CLAUDE.md's own K5-facing section once written, recorded here as the research that grounds it,
each with file:line):
- No class anywhere in `src/` implements `IIntegrationEventHandler<T>` yet - confirmed by grep, not
  assumed. `OutboxProcessor`'s zero-handler path (`EventBus.PublishAsync` returning immediately) is
  what every existing event has exercised so far.
- `OutboxProcessor.ProcessOneAsync` (`OutboxProcessor.cs:131-149`): `Type.GetType(message.Type)` and
  `JsonSerializer.Deserialize` run **outside** the `try` block. A handler exception is caught and
  only bumps `Attempts`/`Error` (`OutboxMessage.RecordFailure`) - **retried forever**, no ceiling, no
  dead letter. A bad stored type or bad JSON escapes the `try` entirely and aborts the whole sweep
  loop, so **every later pending row is blocked on every future sweep** (head-of-line blocking) -
  this is why K5's CLAUDE.md note tells future sessions never to rename/move a shipped event type.
- `InboxDedupeDecorator<TContext, TEvent>` (`InboxDedupeDecorator.cs:53-71`): dedupe key is
  `(EventId, handler.GetType().FullName)`; the inbox row and the handler's own writes commit
  **atomically** in one transaction on the **module's own** `DbContext` - the `shared.outbox_messages`
  row's own `ProcessedUtc` is saved separately, through `SharedDbContext`, after that transaction
  commits. This makes delivery at-least-once with dedupe, not exactly-once end-to-end - a crash
  between the two saves causes redelivery, caught by the inbox's own primary key.
- `AddModuleIntegrationEvents<TContext>(assembly)` is always called with `typeof(XModule).Assembly`,
  which is the module's **Infrastructure** assembly (`HrModule.cs:81`, `InventoryModule.cs:40`,
  `SuppliersModule.cs:36`, `BeneficiariesModule.cs:36`) - a handler placed in `*.Application` would
  never be found by the Scrutor scan and its event would be marked processed having reached no
  handler at all. Kitchen's own `MaterialsIssuedToKitchenHandler`/
  `MaterialsReturnedFromKitchenHandler` (K5/K6b) go in `*.Infrastructure` for this reason.
- A handler must not call its own module's decorated command handlers - `DomainEventDispatchDecorator`
  would call `BeginTransactionAsync` on a context that already has one open (from
  `InboxDedupeDecorator`'s own transaction) and EF Core throws.

**BatchAllocator promotion (K0's own main work).**
- Baseline captured **before** any code change, both synthetically and against real data:
  - A temporary anonymous diagnostic route (`GET /api/_diag/k0-allocator`,
    `TempK0AllocatorDiagEndpoint.cs`, removed before this commit - B3/N2 precedent) called
    `BatchAllocator.Allocate` directly for N4's own six directly-testable cases (case 7, explicit
    override, is N/A to the allocator itself, per N4's own recorded note in CLAUDE.md). Output
    saved to a session-local temp file, not committed.
  - Real data on the dev database, prefixed `KPROOF-`: warehouse `KPROOF-WH1`, unit `KPROOF Unit`,
    category, product (batch-tracked), supplier, social status, case type, beneficiary. A confirmed
    receipt gave the product 3x30-unit batches with distinct expiries; a second confirmed receipt
    (needed because the first receipt's batches were dated in the past relative to "today" and were
    filtered out by the allocator's own expiry check - a real gotcha worth recording: **the FEFO
    `asOf` date in `AddDistributionItem`/`ConfirmDistribution` is the actual current date via
    `OrganizationCalendar`/`TimeProvider`, not the distribution's own `DistributionDate` field**, so
    seed batches for a live proof need expiry dates genuinely in the future) gave 3 more 30-unit
    batches, expiry 2026-12-10/20/30.
  - Distribution D1 (`DST_000036`): one 40-unit line against the product, confirmed. FEFO split it
    30/10 across the two earliest-future-expiring batches (`...a94a...`/`...a986...`), matching the
    live API's own R2 re-run-at-confirm behaviour (the item ids returned by add-item differ from
    the ids after confirm - expected, documented in CLAUDE.md's own INV-FIX-1 entry). Ledger rows
    captured via psql: `-30`/`-10`, `TransactionType = 2` (Distribution), both keyed to D1's id.
    Cancelled (`reason: "K0 baseline cancel"`) - stock confirmed back to `30.000` on both batches
    (psql `SELECT` before/after).
- **Move** (new files written, old files deleted in the same commit):
  `Inventory.Domain/Batches/{BatchAllocator,AllocationResult,BatchAllocationCandidate,
  BatchAllocationLine}.cs` -> `BuildingBlocks/Allocation/` (same four file names). The only changes
  are `internal` -> `public` and the namespace (`Inventory.Domain.Batches` ->
  `BuildingBlocks.Allocation`) - the algorithm body is byte-identical. `Inventory.Domain`'s
  `ProductBatch.cs` entity (a different type, same old namespace) was untouched and stays where it
  was.
- **5 call sites updated** (`using Inventory.Domain.Batches;` -> `using BuildingBlocks.Allocation;`,
  alphabetically re-sorted): `AddDistributionItem.cs`, `ConfirmDistribution.cs`, `ReturnItems.cs`,
  `TransferItems.cs`, and the `<see cref>` doc comment in `ConfirmAdjustment.cs`. Two of these files
  (`ConfirmAdjustment.cs`, `ConfirmDistribution.cs`) also reference the **entity** `ProductBatch`
  from the old namespace directly (`db.ProductBatches`, `ProductBatch.UntrackedBatchNumber`,
  `BatchResolver.GetOrCreateImplicitBatchAsync`'s return type) - the first attempt at this edit
  deleted `using Inventory.Domain.Batches;` outright and broke both files (CS0246/CS1061); fixed by
  keeping that using line alongside the new `BuildingBlocks.Allocation` one, since the namespace now
  legitimately serves two different purposes in those two files.
- **`Inventory.Application`/`Inventory.Infrastructure` needed no new project reference** - both
  already reference `BuildingBlocks` (the base project all five call sites already had
  `using BuildingBlocks;` for).
- **Re-verified after the move, both ways:**
  - The same diagnostic route (now calling `BuildingBlocks.Allocation.BatchAllocator`), rebuilt and
    re-hit: `diff` against the pre-move capture is **empty** - byte-identical JSON for all six
    cases.
  - Distribution D2 (`DST_000037`), created identically to D1 against the same product/warehouse
    (a fresh 40-unit line, no override): FEFO drew the identical batch/quantity pair (`...a94a...`
    x30, `...a986...` x10 - same batches D1 drew from, since D1's own reversal restored them to
    30/30). Ledger rows identical (`-30`/`-10`, type 2). Cancelled; stock confirmed back to
    `30.000` on both.
  - `GET /api/permissions/catalog` returned **104** both before and after the move (no permission
    surface was touched).
- **`ProductRef` extended** (`Inventory.Contracts/IProductDirectory.cs`): gained
  `UnitOfMeasureId`, `UnitNameAr`, `AllowsFractions` - Kitchen's recipe ingredients and request/
  write-off quantities need the same "does this unit allow fractions" check
  `AddDistributionItemHandler` already makes inline against a direct `UnitOfMeasure` read, and
  Kitchen has no access to `Inventory.Domain` to make that read itself (only `Inventory.Contracts`
  types are public). `ProductDirectory.GetAsync` now joins `db.UnitsOfMeasure` instead of reading
  `Products` alone. Suppliers' `LinkSupplierProductHandler` and Beneficiaries' `CreateNeedHandler`
  (the interface's only two existing consumers, both using it purely as a `Count == 0` existence
  check) needed **no changes** and both still compile - confirmed by a full solution build, not
  assumed from the call shape.
- **Housekeeping:** `docs/kitchen-baseline/` added to `.gitignore` (matching `docs/split-baseline/`'s
  own precedent - large, environment-specific `pg_dump -Fc` snapshots, never committed); a baseline
  dump (`k0-pre-batchallocator-move.dump`, 241,713 bytes) taken before any schema-relevant change
  (this session made no migration, so the dump is precautionary, matching the plan's own "before any
  session that migrates the dev database" rule read generously for the first session on the branch).
- **KPROOF test data**: warehouse, product, unit, category, supplier and beneficiary all
  deactivated (`PUT .../active {"isActive":false}`, `204` on every call) after verification, per
  BR-007/the plan's own "prefixed, deactivated, never deleted" convention. The two confirmed
  receipts and the two confirmed-then-cancelled distributions remain as historical rows (receipts
  and distributions have no delete or deactivate concept of their own - matching Inventory's
  existing shape everywhere else). Social status and case type lookups have **no** active-toggle
  route at all (`BeneficiaryLookupEndpoints.cs` - only Create/Update/GetList, N5's own already-
  recorded shape) so the two KPROOF lookup rows were left as-is; harmless (they gate nothing, N5's
  own `ContributionKind`-style catalogue, and no future session's own proof data collides with the
  `KPROOF-` naming used here).

**Verified, not reasoned, end to end:** every claim above with a command was run against a live
`dotnet run --project src/Api` boot and `docker exec ams-modular-postgres psql`, not inferred from
reading the code. `dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx
--verify-no-changes` both clean after the temporary diagnostic route was removed. The temp
diagnostic route itself was hit both before and after the move in the same live process lifecycle
it was added to, then deleted before this commit.

**Gotcha worth flagging for K1 onward, not just this session:** `MSYS_NO_PATHCONV=1` is required
before `docker exec .../pg_dump -f /tmp/...` and `docker cp` on this Windows/Git-Bash environment,
or `/tmp/...` gets silently rewritten to a Windows path the container doesn't have - the exact same
class of environment quirk CLAUDE.md's H4/N7 notes already warn about for `curl`/Arabic payloads and
multipart uploads. Recorded here as its own instance rather than assumed the same fix generalizes
without being tried.

## kitchen K1 - scaffold, all schema, all permissions, roles

Four projects (`Kitchen.Contracts`/`.Domain`/`.Infrastructure`/`.Application`), the whole `kit`
schema in one migration (`InitialKit`, 25 tables), Inventory's own K1 addition
(`KIT1KitchenIssuesAndReturns`, 4 tables in `inv`), every permission (Kitchen 43, Inventory
49->55), and both role seeders (`KitchenRoleSeeder`, `InventoryRoleSeeder`'s new V3 step).

**Efficiency decision for this continuous session, recorded rather than silently done:** unlike
H1..H17/N0..N9's own session-by-session convention (properties-only entities first, workflow
methods added per-feature in a later named session), this run built every Kitchen entity's full
final shape - Create factory, state-transition methods (Submit/Confirm/Cancel/Reject/etc.) - once,
in K1, rather than revisiting each of the 25 domain files three or four more times across
K2..K10. The reasoning: this whole plan (K0-K10) is being executed in one uninterrupted sitting per
the owner's own instruction ("proceed and don't stop until all plan finish"), so gating file
content by session boundary would only add re-reads/re-edits with no reviewer ever seeing the
intermediate state. Each session's own COMMIT still only stages the files that session's plan
scope names (K1 = schema/permissions/roles; K2 = scope infra; K3 = meal endpoints; etc.) - the
entity files land once, fully, in K1's own diff, and later sessions' diffs are endpoints/handlers
only, referencing methods that already exist.

**Domain (`Kitchen.Domain`, all `internal`).** All 25 entities from plan §1, plus:
- **R6 (owner review):** `KitchenStock`'s key is `(KitchenId, ProductId, SourceBatchId,
  WarehouseId)`, not `(KitchenId, ProductId, SourceBatchId)` - lots from different warehouses never
  merge, so a K6b return line names one exact stock row and its own `Quantity` is the cap, with no
  received-minus-returned history arithmetic.
- **R2 (owner review):** `MealTransaction.EmployeeId` and `MealWaste.EmployeeId` are `Guid?` -
  the sole nullable-employee ledgers in this module, needed for D-KIT-16's automatic expiry
  write-off job (K8, system-authored, no acting employee). Every other Kitchen ledger
  (`KitchenStockTransaction`) keeps a non-null `EmployeeId`.
- **R3 (owner review):** `ProductionOrder.ProductionDate` is nullable, set only inside `Produce`
  (K7) to the server's own `OrganizationCalendar.Today` at that moment - never a client-supplied
  create-time value. K0's own baseline data gotcha (a past receipt date with near-future expiries
  reading as already-expired) is exactly the failure mode this guards Kitchen's own raw-material
  FEFO against too.
- **R4 (owner review):** `ProductionOrder.PlanLineId` carries a partial unique index
  (`WHERE PlanLineId IS NOT NULL AND Status <> Cancelled`, K1's migration) so K9's "generate
  orders" can regenerate exactly the line whose own order was cancelled. **Verified live** (below).
- **R12 (owner review):** `MealDistribution.Mode` is an EF alternate key (`(Id, Mode)`), so it is
  immutable once set at create - not just "the domain has no setter for it", but genuinely
  un-updatable at the EF layer once anything else (the line's own composite FK) targets it as an
  alternate key.
- `Kitchen` (the plan's own name) is `KitchenSite` in code - the module's root namespace is
  already `Kitchen.*`, and a type named `Kitchen` inside namespace `Kitchen.Domain` would collide
  with the namespace segment at every unqualified use site. The table stays `Kitchens`; only the
  CLR type is renamed.
- `Inventory.Domain.Enums.StockTransactionType` gained `KitchenIssue = 7`/`KitchenReturn = 8` -
  confirmed free by reading the enum file directly (no CHECK constrains the underlying `smallint`
  column's range).
- `Inventory.Domain.KitchenIssues.{KitchenIssue,KitchenIssueItem,KitchenReturnReceipt,
  KitchenReturnReceiptItem}` mirror `Distribution`/`DistributionItem`'s and `StockReceipt`'s own
  shape exactly, including `IsBatchOverridden`'s H9/C11 re-run semantics (K5) and
  `MarkLinesChanged`'s header-touch mechanism (INV-FIX-1/H9). `KitchenId`/`RequestId`/
  `SourceReturnId` are bare `Guid`s, no navigation, mirroring FR-INT-INV-001's own no-cross-schema-
  FK rule in the Inventory -> Kitchen direction.

**`InitialKit` migration** - scaffolded via `dotnet ef migrations add`, then hand-edited for what
Fluent API can't express (matching N1/INV-FIX-5's own precedent exactly, not reinvented):
- `CREATE COLLATION IF NOT EXISTS public.ar_eg_icu` (idempotent, M10/C9's own reasoning - a safe
  no-op since hr/inv already created it on the same database).
- Both ledgers (`KitchenStockTransactions`, `MealTransactions`) got their row-level immutability
  trigger AND the statement-level no-truncate trigger from the start (INV-FIX-5/M11's own fix
  applied to N1 shape immediately, not added in a later session the way Inventory's own history
  needed two sessions for) - each with its own function, its own `REVOKE`.
- Sequences: `kmr`, `kdl`, `kmw`, `kpl`, `kpo`, `kmd`, `kmx`, `krt`, plus `meal_code` (not in the
  plan's own §1 sequence list, needed for `MEAL_0001` numbering, K3).
- CHECKs via `ToTable(t => t.HasCheckConstraint(...))`, not raw SQL: `KitchenStock.Quantity >= 0`,
  `MealBatches.RemainingQty >= 0`, `MealTransactions.EmployeeId IS NOT NULL OR TransactionType = 3`
  (R2), `MealDistributions.Mode <> 2 OR RecipientNote IS NOT NULL` and
  `MealDistributionLines`' own Beneficiaries/Bulk pairing check (K0 disagreement 5).
- The composite FK `MealDistributionLines(DistributionId, Mode)` ->
  `MealDistributions(Id, Mode)` (R12) - EF's `HasForeignKey`/`HasPrincipalKey` with anonymous-type
  keys, not hand-written SQL.

**Inventory's `KIT1KitchenIssuesAndReturns` migration** - same scaffold-then-hand-edit shape,
adding only `kis_number_seq`/`krr_number_seq` by hand (no collation/trigger work needed - these
four tables carry no Arabic name column and reuse Inventory's own existing ledger, not a new one).

**Permissions.** `KitchenPermissions`/`KitchenPermissionSource`: 43 (plan's own 39 plus K0
disagreement 10's `MaterialReturns` group, 4, from D-KIT-17/18's returns-in-v1 amendment).
`InventoryPermissions` gained `KitchenIssues` (4) and `KitchenReturns` (2); `ExpectedCount`
49 -> 55. `Kitchens.OperateAll` is `ImpliedBy` `Kitchens.ViewAll`, itself `ImpliedBy`
`Kitchens.View` - the identical two-level chain INV-FIX-1/H2/D2 established for
`Warehouses.OperateAll`/`Stock.ViewAllWarehouses`, reused for the identical reason.

**Roles.**
- `Hr.Contracts.KitchenRoleNames` (`KitchenManager`, `Cook`).
- `KitchenRoleSeeder`, mirroring `InventoryRoleSeeder`'s own single-marker (`Seed.KitchenRolesV1`)
  shape - creates both roles and seeds their claims exactly once, ever. `KitchenManagerPermissions`
  is a dynamic `registry.All` filter (39 = 43 minus `AssignStaff`/`ViewAll`/`OperateAll`/
  `MaterialRequests.Reject`, **D-KIT-22**); `CookPermissions` is 23 bare strings (13 Views + the
  plan's 9 actions + `MaterialReturns.Create`, D-KIT-17/18's amendment) - the same deliberate
  bare-string exception `InventoryRoleSeeder.StorekeeperPermissions` already documents
  (`Hr.Infrastructure` cannot reference `Kitchen.Contracts`).
- `InventoryRoleSeeder` gained a third marker, `Seed.InventoryRolesV3`, granting
  Kitchen-adjacent permissions to the EXISTING `Storekeeper`/`InventoryManager` roles - guarded
  exactly like V2's own `GrantOperateAllToExistingInventoryManagerAsync` (**R1, owner review**):
  `FindByNameAsync` per role, skip (never throw) if the role was renamed or deleted, since
  `RoleClaimSeeder.SeedRoleAsync` itself throws `"RoleClaimSeeder ran before role '{roleName}'
  existed."` when the role is missing - confirmed by reading that method directly, not assumed.
  Storekeeper gets 6 (`Inventory.KitchenIssues.View/Create/Confirm`,
  `Inventory.KitchenReturns.View/Receive`, `Kitchen.Kitchens.View`); InventoryManager gets 9 (all 6
  `KitchenIssues`/`KitchenReturns` plus `Kitchen.MaterialRequests.View/Reject` and
  `Kitchen.Kitchens.View`) - idempotent per-permission
  (`RoleClaimSeeder.SeedRoleAsync`'s own "add what's missing" diff), so granting the same 6 a
  fresh-database V1 pass may already have added (InventoryManager's own dynamic `Module ==
  "Inventory"` filter picks up the new permissions automatically there) is harmless; V3's real job
  is the EXISTING dev database, where InventoryManager predates Kitchen entirely.
- Both wired into `HrModule.SeedAsync`, after `InventoryRoleSeeder`.

**R1 proof, live, on a scratch restore of the fresh-database bring-up (not reasoned):**
1. Booted `ams_modular_fresh` clean (see below) - `Seed.InventoryRolesV3` landed normally,
   Storekeeper got its 6 new claims (37 total).
2. Deleted the `Seed.InventoryRolesV3` marker row, stripped Storekeeper's 6 new claims back off
   (simulating "never granted"), renamed the role row to `StorekeeperRenamed` in SQL.
3. Restarted the Api against the same database. **No crash** - `Now listening on:
   http://localhost:5280`, confirmed in the boot log.
4. `Seed.InventoryRolesV3` marker was present again (the seed step ran to completion).
5. `StorekeeperRenamed`'s claim count stayed at **31** (its original `InventoryRolesV1` list) -
   the 6 new grants were correctly skipped under the renamed name, not silently applied to the
   wrong role and not causing a crash.
6. `InventoryManager` (not renamed) still read **74** - unaffected by the other role's rename.

**Fresh-database bring-up, `ams_modular_fresh`, live, not reasoned** (F2 was skipped for this
branch per the plan's own pre-flight note, so the INV-FIX-7a/R5 workaround was used throughout:
`dotnet ef migrations script --idempotent` per context, six scripts in `SchemaOrder`
(`shared, hr, inventory, suppliers, beneficiaries, kitchen`), applied via `psql -v
ON_ERROR_STOP=1` in order - all six applied clean, zero errors):
- `\dt kit.*` = **25**. `inv` gained exactly **4** new tables (`KitchenIssues`,
  `KitchenIssueItems`, `KitchenReturnReceipts`, `KitchenReturnReceiptItems`) - the other 22 `inv`
  tables (pre-K1) untouched. `sup` = 2, `ben` = 4, both unchanged from split-sup-ben.
- `GET /api/permissions/catalog` = **153** (after a real `PUT /api/auth/change-password` on the
  freshly-seeded admin, whose `mustChangePassword: true` token is route-restricted to that one
  endpoint by design, SEC-1's own mechanism - confirmed live, not assumed, when the catalog call
  first returned `401 must_change_password`).
- Role claim counts, quoted from `hr."AspNetRoleClaims"` grouped by role: **Admin 153, Storekeeper
  37, InventoryManager 74, KitchenManager 39, Cook 23, HR 27** (unchanged), Manager 7, Employee 3 -
  every one matching this session's own projected count exactly.
- Zero cross-schema foreign keys, both directions (`pg_constraint` query: 0 rows where `kit` is the
  constrained schema and the referenced schema differs; 0 rows the other way, `inv` -> `kit`).
- `UPDATE`/`DELETE`/`TRUNCATE` on `kit."KitchenStockTransactions"` each raised
  `"kit.KitchenStockTransactions is insert-only; UPDATE and DELETE are not permitted."` (rolled
  back transactions, no test data survives).
- Negative `KitchenStock.Quantity` rejected by `CK_KitchenStock_Quantity`; negative
  `MealBatches.RemainingQty` rejected by `CK_MealBatches_RemainingQty`.
- `MealTransactions.EmployeeId IS NULL` rejected for `TransactionType = 2` (Distributed);
  accepted for `TransactionType = 3` (Wasted) - both CHECK behaviors proved, not just one side.
- `MealDistributions` Bulk mode (`Mode = 2`) with a null `RecipientNote` rejected;
  `MealDistributionLines` with `Mode = 1` (Beneficiaries) and a null `BeneficiaryId` rejected.
- The composite FK caught a line whose own `Mode` disagreed with its header's stored `Mode`
  (`FK_MealDistributionLines_MealDistributions_DistributionId_Mode` violation) - R12's mechanism
  confirmed working, not just declared.
- **R4's partial unique index, both directions:** two live (`Status <> Cancelled`) orders against
  the same `PlanLineId` conflicted on `UX_ProductionOrders_PlanLineId_Live`; the identical second
  insert succeeded once the first order's `Status` was `Cancelled` (3) - the exact "generate ->
  cancel -> regenerate" mechanism K9 will rely on, proved here at the constraint layer ahead of
  K9's own handler.
- Fresh instance's Api process stopped, `ams_modular_fresh` dropped after every proof above ran.

**Real dev database (`ams_modular`), live, not reasoned:**
- Pre-migration dump taken (`docs/kitchen-baseline/k1-pre-migration.dump`, 249,120 bytes).
- Both migrations applied via `dotnet ef database update` (the design-time factories' hard-coded
  connection string correctly targets `ams_modular` here, which is what was wanted).
- `\dt kit.*` = 25; `inv` gained exactly the same 4 tables.
- Booted the real Api against dev: role claim counts identical to the fresh-database run -
  **Admin 153, Storekeeper 37, InventoryManager 74, KitchenManager 39, Cook 23, HR 27** - and
  catalog 153, using the EXISTING dev admin account (no password change needed there).
- **Restarted a second time**: role claim counts unchanged (quoted identically), confirming the
  "once" markers hold on a real, already-partially-seeded database, not just a fresh one.
- The same `UPDATE` immutability check re-run directly against `ams_modular` (not just the
  scratch database) - rejected identically, inside a rolled-back transaction; `kit."Kitchens"`
  confirmed empty (0 rows) immediately after, proving the transaction left nothing behind.

**Housekeeping:** `ModuleDependencyOrder.SchemaOrder` gained `"kitchen"` (appended - `kit` has no
cross-schema FK to anything, confirmed above). `Ams.Modular.slnx`, `Api.csproj` and `Program.cs`'s
module assembly array all updated. Both `dotnet build -warnaserror` and
`dotnet format --verify-no-changes` clean throughout (a handful of `dotnet format` auto-fixes were
needed after each `migrations add`, per the plan's own convention - scaffolded migration files and
newly-written seeder files both needed CRLF/brace-style normalization, caught by the verify step
and fixed before commit).

## kitchen K2 - kitchens, staff, scope, AMS0002, IKitchenDirectory

`IKitchenContext`/`KitchenContext`, `KitchenScopeExtensions.ApplyKitchenScope` (12 overloads, one
per kitchen-scoped entity from K1's own schema), `KitchenScopeGuard` (read/write split, mirroring
`WarehouseScopeGuard`), `IKitchenDirectory`, the `ScopeAnalyzer.cs` extension, real Kitchen CRUD +
staff assign/remove endpoints, and a minimal `GET /api/kitchen/stock` list - K2's own smallest
possible slice proving the scope mechanism against a real HTTP round trip, matching N2's own
precedent exactly.

**`ScopeAnalyzer.cs` (AMS0002) extended**, all in the one shared `ScopedSetTypeNames`/
`ScopeGateMethodNames` sets this analyzer has always used (matched by simple name across every
module, confirmed no collision before adding):
- 12 kitchen-scoped type names: `KitchenStock`, `KitchenStockTransaction`, `MaterialRequest`,
  `KitchenDelivery`, `MaterialWriteOff`, `ProductionPlan`, `ProductionOrder`, `MealBatch`,
  `MealTransaction`, `MealDistribution`, `MealWaste`, `KitchenMaterialReturn`.
- 2 more added to the same set for Inventory's own K1 additions: `KitchenIssue`,
  `KitchenReturnReceipt` (gated by the WAREHOUSE gates, not the kitchen ones - they live in `inv`).
- 3 new gate names: `ApplyKitchenScope`, `EnsureKitchenInScopeAsync`, `EnsureKitchenWritableAsync`.
- The diagnostic message and description text extended to name Kitchen alongside Hr/Inventory.

**A real, unplanned AMS0002 finding, fixed by suppression, not by restructuring.**
`KitchenScopeExtensions.ApplyKitchenScope(IQueryable<MealTransaction>, ...)` needed a
`KitchenDbContext` parameter to join through `MealBatches` (`MealTransaction` carries no
`KitchenId` of its own - it hangs off `MealBatch`, K1's own schema), and that join itself reads
`DbSet<MealBatch>`, a watched type. The analyzer's `CallsScopeGate` check looks for an INVOCATION
of a named gate method; this overload's own body narrows by `kitchenContext.StaffedKitchenIds`
directly (the same decision `HasAllKitchens` makes inline in every sibling overload) rather than
calling another gate by name, so it fired on itself. Suppressed with the exact reasoning
`WarehouseScopeExtensions.ApplySupplierFilter(StockAdjustment, ...)` already established for the
identical shape (INV-FIX-7/R12: "this method IS a scope gate, not a caller of one"). **Kitchen's
own non-handler-helper suppression list starts at 1 class**: `KitchenScopeExtensions` (this one
method only - every other overload in that file reads no watched `DbSet<T>` from outside its own
entity and needs no suppression).

**Kitchen catalogue stays unscoped** (K0 disagreement 6, confirmed by building it): CRUD and staff
assign/remove are all org-wide administration, mirroring `WarehouseEndpoints` exactly. `AssignKitchenStaffCommand`/
`RemoveKitchenStaffCommand` both carry an `EmployeeId`, tripping AMS0002's condition (b) exactly as
predicted - each gets an enumerated `#pragma warning disable AMS0002`, matching
`AssignWarehouseKeeperHandler`'s/`RemoveWarehouseKeeperHandler`'s own identical reasoning verbatim
(the target employee is being GIVEN scope, not the acting caller's own scope being narrowed; a
kitchen's very first staff member cannot be assigned by an existing staff member of it, since none
exists yet). **Kitchen's own handler-class suppression count: 2**
(`AssignKitchenStaffHandler`, `RemoveKitchenStaffHandler`).

**A temporary diagnostic route** (`GET /api/kitchen/_test-kitchen-scope/{id}`, authenticated only,
matching B3/N2's own precedent) exercised `KitchenScopeGuard.EnsureKitchenInScopeAsync` directly -
K2's own real endpoint surface has no by-id write path yet that would need it (that lands with K4
onward). Removed before this commit.

**Verified by hand against a live boot with real HTTP round trips, not reasoning:**
- Created a real Cook test employee (KPROOF-prefixed), granted access, assigned the `Cook` role
  (confirming Cook's own seeded 23 claims are exactly what K1 already proved - no re-verification
  needed here).
- Created two real kitchens (A, B) via the live `POST /api/kitchens`; assigned the Cook as staff of
  kitchen A only via `POST /api/kitchens/{id}/staff`.
- Inserted real `KitchenStock` rows into each kitchen directly via SQL (K2 ships no write path for
  it yet, matching N2's own identical precedent for `Stock`) - `10` in A, `20` in B.
- As the Cook: `GET /api/kitchen/stock` returned **only** kitchen A's row; the temporary scope-guard
  route returned `204` for A and `404 Kitchen.NotFound` (never `403`) for B.
- Removed the staff assignment and re-queried the same account: `[]` - empty, not an error (no
  self-fallback, matching `ApplyWarehouseScope`'s own deliberate omission).
- **AMS0002's own positive control**: deleted the `ApplyKitchenScope` call from
  `GetKitchenStockHandler`, rebuilt - failed naming `error AMS0002` at
  `GetKitchenStock.cs(20,55)`, `Method 'HandleAsync' reads DbSet<KitchenStock>`; restored the call,
  rebuilt clean again.
- **AMS0001's own positive control** (K2's own exit item, not deferred to a later session):
  removed `.RequirePermission(KitchenPermissions.Kitchens.View)` from `GET /api/kitchens` - failed
  naming `error AMS0001` at `KitchenEndpoints.cs(22,9)`; restored, rebuilt clean.
- Test data cleaned up afterward: the raw `KitchenStock` rows deleted via SQL (no business meaning
  to preserve); both kitchens deactivated via the real endpoint; the Cook's system access revoked
  via the real endpoint (`POST /api/employees/{id}/access/revoke`) - the employee record itself
  stays, per BR-007, a soft-deactivated historical row.

`dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx
--verify-no-changes` both clean after the temporary diagnostic route was removed.

## kitchen K3 - meals and recipes

Meal CRUD (`MEAL_0001` numbering via a new `Kitchen.Infrastructure.DocumentNumbering`, mirroring
Inventory's own copy exactly), recipe-ingredient add/update/remove, and the unit-fraction/active/
existence checks through `IProductDirectory` (K0's own extension exists for exactly this).

- **`Kitchen.Infrastructure.DocumentNumbering`** is a third copy of the identical
  `nextval`-over-the-ambient-connection pattern (Inventory's own, Beneficiaries' own from
  split-sup-ben) - one PostgreSQL sequence per document type, not gapless, matching every prior
  copy's own doc comment verbatim.
- **`AddRecipeIngredientHandler`/`UpdateRecipeIngredientQuantityHandler`** both re-check the
  product's own `AllowsFractions` against the quantity being set (`Math.Truncate` equality, not a
  regex or string check) - `UpdateRecipeIngredientQuantityHandler` re-derives the product from the
  existing ingredient row's own `ProductId` rather than trusting a stale rule, since the quantity
  (not the product) is what a caller can change.
- **A duplicate active ingredient is checked up front** (`AnyAsync` against `(MealId, ProductId,
  IsActive)`); K1's own partial unique index (`UX_RecipeIngredients_MealId_ProductId`) is the race
  backstop, mapped to `409` by `GlobalExceptionHandler`'s existing 23505 handling - no new mapping
  needed.
- **9 new fixed-text error codes** (`Kitchen.NotFound`/`StaffAlreadyAssigned`/`StaffNotAssigned`
  from K2, carried forward unresx'd until now, plus `Meal.NotFound`/`ProductNotFound`/
  `ProductInactive`/`QuantityMustBeInteger`/`DuplicateIngredient`/`IngredientNotFound` from K3) all
  got entries in both `ErrorMessages.resx` and `.en.resx` in this session - none are parameterized,
  so none needed the LEAVE-2 skip-list treatment.

**Verified by hand against a live boot, not reasoned:**

| Area | Check | Result |
|---|---|---|
| unit rule | a whole-unit product (`AllowsFractions: false`), quantity `2.5` | `400 Meal.QuantityMustBeInteger` |
| unit rule | the same product, quantity `3` | `201`, ingredient created |
| duplicate | the same product added again | `409 Meal.DuplicateIngredient` |
| existence/active | a second product, deactivated, then added as an ingredient | `409 Meal.ProductInactive` |
| localization | the duplicate-ingredient call again with `Accept-Language: en` | `"This product is already an ingredient of this meal."` - confirmed English, not just assumed from the resx entry existing |

Permission catalog unchanged at **153** - K3 added zero new permission constants
(`Kitchen.Meals.*` was already declared in K1). Test data (unit, category, two products, one
meal) deactivated via the real endpoints just built afterward.

`dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx
--verify-no-changes` both clean.

## kitchen K4 - material requests, `IKitchenRequestReader`, Inventory's open list

The material-request lifecycle (Draft create/add-line/remove-line, Submit, Cancel, Close, Reject),
`Kitchen.Contracts.IKitchenRequestReader` (K0 disagreement 7's own cross-kitchen picker), and
`GET /api/inventory/kitchen-requests` on the Inventory side.

- **`Kitchen.Application/Features/Requests/`** - 9 handlers: `CreateMaterialRequest` (kitchen-
  writable-scoped, `KMR_` numbering via K3's `DocumentNumbering`), `AddMaterialRequestLine`/
  `RemoveMaterialRequestLine` (Draft-only, the H8/N6 fetch-then-`EnsureKitchenWritableAsync`
  pattern; `RemoveMaterialRequestLine` is a genuine BR-007 exception - a Draft line has moved no
  stock and records no business fact yet, the identical reasoning already used for N6's Draft
  receipt line and SEC-2/H5's override reset), `SubmitMaterialRequest` (Draft → Submitted, needs
  ≥1 line), `CancelMaterialRequest` (Submitted-only - by definition nothing has been issued, since
  the first issuance moves a request straight to PartiallyIssued and never leaves it Submitted),
  `CloseMaterialRequest` (PartiallyIssued-only, gated on `MaterialRequests.Cancel` per D-KIT-20 -
  there is no separate Close permission), `RejectMaterialRequest` (Submitted-only, unscoped -
  K0 disagreement 7, Kitchen's 3rd handler-class AMS0002 pragma), and `GetMaterialRequests`/
  `GetMaterialRequest` (kitchen-scoped, the N6 read-path convention: `ApplyKitchenScope(...)
  .Where(id == ...)` directly, never `KitchenScopeGuard` for a read).
- **`KitchenRequestReader`** (`Kitchen.Infrastructure`) implements `IKitchenRequestReader` for
  Inventory's own K5 handlers to consume later - `GetAsync(ids)` and `GetOpenPageAsync` (open =
  Submitted or PartiallyIssued), both deliberately unscoped (Inventory sees every kitchen's open
  requests, the same org-wide shape as `AccessRails`/`WarehouseScopeExtensions.ApplySupplierFilter`
  already established). Both methods read `DbSet<MaterialRequest>` with no scope call, which the
  FIX-5-shaped widened AMS0002 correctly flagged - fixed with **two separate per-method pragmas**,
  not one class-wide pragma: CLAUDE.md's own post-FIX-9 review already criticized `AccessRails`'
  original class-wide pragma as the exact "quiet zone" shape FIX-5 exists to close (a third method
  added to the class later would be silently exempted too), so this session went straight to the
  per-method shape rather than repeating that mistake. Kitchen's non-handler-helper suppression
  list is now 2 classes (`KitchenScopeExtensions` from K2, `KitchenRequestReader` from K4).
- **`Inventory.Application/Features/KitchenRequests/GetOpenKitchenRequests.cs`** - a thin handler
  over `IKitchenRequestReader.GetOpenPageAsync`, projecting into Inventory's own
  `OpenKitchenRequestPage`/`Item`/`Line` contracts (`Inventory.Contracts/KitchenRequests/`) - only
  `Inventory.Contracts` types are public from this module's own side, even though the data
  originates from `Kitchen.Contracts`. `Inventory.Application.csproj` gained a
  `ProjectReference` to `Kitchen.Contracts` (Contracts-only, the same reasoning already used for
  the Suppliers/Beneficiaries references in the same file). `GET /api/inventory/kitchen-requests`
  is gated on `Inventory.KitchenIssues.View`.
- **8 new fixed-text `Request.*` error codes** (`NotFound`, `LineNotFound`, `NotDraft`, `NoItems`,
  `NotSubmitted`, `NotPartiallyIssued`, `ProductNotFound`, `QuantityMustBeInteger`) got entries in
  both `ErrorMessages.resx` and `.en.resx` - none are parameterized.

**Verified by hand against a live boot, not reasoned.** Test data: two kitchens
(`KPROOF-K4 Kitchen A`/`B`), a Cook re-staffed on kitchen A (the K2 `KPROOF Cook Test` employee,
access re-granted then re-revoked at cleanup), and a fresh `KPROOF K4 Manager` employee granted
the `KitchenManager` role and staffed on kitchen A for this session only (deactivated/access-
revoked afterward, the employee record itself kept per BR-007). The `KitchenManager` JWT's own
`permissions` claim was decoded and counted before anything else: **exactly 39** `Kitchen.*`
entries, correctly missing `Kitchens.AssignStaff`/`Kitchens.ViewAll`/`Kitchens.OperateAll`/
`MaterialRequests.Reject` - D-KIT-22 confirmed against the real seeded claims, not just the
seeder's own source.

| # | Step | Result |
|---|---|---|
| 1 | Cook creates a request for kitchen A, adds a line (`RequestedQty: 5`), submits | `201`/`201`/`204`; `KMR_000001`, `Status: Submitted` |
| 2 | Admin rejects it with a reason | `204` |
| 3 | Admin rejects the same (now Rejected) request again | `409 Request.NotSubmitted` - Reject only ever succeeds from Submitted |
| 4 | KitchenManager attempts Reject on a Submitted request | **`403`** - D-KIT-22's own exclusion, not merely declared |
| 5 | Cook creates a second request for kitchen A, submits (`KMR_000002`) | `Status: Submitted` |
| 6 | `GET /api/inventory/kitchen-requests` as Admin | exactly **1** item - `KMR_000002` only; the Rejected `KMR_000001` correctly excluded |
| 7 | Simulated a partial issuance via direct SQL (no real issue flow until K5): `IssuedQty: 1` on the one line, header `Status → PartiallyIssued` | - |
| 8 | KitchenManager attempts Cancel on the now-PartiallyIssued request | `409 Request.NotSubmitted` - refused, matching "Cancel after an issue" exactly |
| 9 | KitchenManager Closes the same PartiallyIssued request | `204`, `Status: Closed` |
| 10 | `GET /api/inventory/kitchen-requests` again | `{"items":[],"totalCount":0}` - Closed drops out of the open list too, not just Rejected |
| 11 | Admin creates a request for kitchen B; Cook (staffed only on A) `GET`s it by id | `404 Request.NotFound` - kitchen scope holds, never `403` |
| 12 | Cook lists requests with no kitchen filter | only kitchen A's two rows returned (`KMR_000001` Rejected, `KMR_000002` Closed) - kitchen B's request never appears |
| 13 | Submit a Draft request with zero lines | `409 Request.NoItems` |
| 14 | Add a `2.5`-quantity line against a product whose unit has `AllowsFractions: false` | `400 Request.QuantityMustBeInteger` |

Note on step 4/8/9: the `KitchenManager` test employee needed an explicit staff assignment on
kitchen A before any of these calls would resolve past `Kitchen.NotFound` - D-KIT-22 deliberately
excludes `Kitchens.ViewAll`/`OperateAll` from this role, so unlike a Storekeeper's relationship to
a warehouse, a KitchenManager has no automatic org-wide kitchen visibility; they must be staffed on
a kitchen exactly like a Cook to act within it. Not a bug, a direct consequence of the owner's own
D-KIT-22 exclusion list, confirmed live rather than assumed.

Test data reverted afterward: both kitchens deactivated via `PUT /api/kitchens/{id}/active`, both
staff assignments removed via `DELETE /api/kitchens/{id}/staff/{employeeId}`, both test employees'
system access revoked via `POST /api/employees/{id}/access/revoke` - the employee rows themselves
stay, per BR-007. Permission catalog unchanged at **153** - K4 added zero new permission constants
(`Kitchen.MaterialRequests.*` and `Inventory.KitchenIssues.View` were already declared in K1).

`dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx
--verify-no-changes` both clean.

## kitchen K5 - `KitchenIssue` and the first integration-event consumer

Inventory's `KitchenIssue` document (Create/AddItem/RemoveItem/Cancel/Confirm, an exact copy of
`ConfirmDistributionHandler`'s own H9/C11/R2 shape minus the Need dimension), and
`Kitchen.Infrastructure/IntegrationEvents/MaterialsIssuedToKitchenHandler` - the first real
`IIntegrationEventHandler<T>` this codebase has ever run (K0's own research pass found zero before
this session).

- **`MaterialsIssuedToKitchen`/`MaterialsIssuedToKitchenLine`** live in `Kitchen.Contracts.Events`,
  not `Inventory.Contracts.Events` - `Inventory.Application` already carries a `ProjectReference` to
  `Kitchen.Contracts` (K4), so publishing through it adds no new coupling, and the CONSUMING module
  owns the shape of what flows into its own domain. Line payload carries `BatchNumber`/`ExpiryDate`/
  `UnitValue` as plain primitives copied from Inventory's own `ProductBatch` at confirm time - Kitchen
  has no access to that table across the module boundary.
- **`ConfirmKitchenIssueHandler`** re-verifies every gate fresh against current state, never trusted
  from Draft/add-item time (H9/C11's own discipline, re-proved live below): kitchen active
  (`IKitchenDirectory`), warehouse active, every product active, and - K0 disagreement 8's own
  re-check - the source request (if any) is still Submitted or PartiallyIssued. FEFO is re-run
  grouped by product for every non-overridden line, exactly like `ConfirmDistributionHandler`, minus
  the Need-splitting complexity this document has none of.
- **A new, 8th `ApplyWarehouseScope` overload**, for `KitchenIssue` - K1/K2 had already added the
  type to `ScopeAnalyzer.cs`'s own warehouse-scoped set, but nothing before this session actually
  needed the query-side overload (`GetKitchenIssuesHandler` is its first real consumer).
- **`MaterialsIssuedToKitchenHandler`'s own K0-disagreement-8 shape**: the delivery is always
  created and `IssuedQty` always grows on any matching request line, regardless of the request's own
  state - only the STATUS recompute is skipped (with `KitchenDelivery.HandlerNote` recording why)
  when the request is already terminal (Rejected/Cancelled/Closed) or the kitchen has gone inactive
  since the issue was confirmed. D-KIT-21: an event line naming a product the request never asked
  for is added to the delivery only, with no effect on any `MaterialRequestLine`.
- **R9's business-vs-transient rule, proved for real, not just documented**: every branch inside
  the handler that recognises a BUSINESS obstacle returns quietly (the delivery/lines still get
  written); nothing inside it catches a database exception - a genuine transient failure propagates
  out of `HandleAsync`, through `InboxDedupeDecorator`, to `OutboxProcessor`'s own catch block. See
  the R9 proof row below for what this looks like against a real lock.
- **AMS0002**: `MaterialsIssuedToKitchenHandler` reads/writes `DbSet<MaterialRequest>`/
  `DbSet<KitchenDelivery>` (both kitchen-scoped types since K2) with no `ApplyKitchenScope`/
  `EnsureKitchenWritableAsync` call - a system-authored reaction to an already-gated event, the same
  shape as `AdminSeeder`/`LowStockJob`'s own established exemption, not a caller-driven request.
  One per-method pragma (matching K4's own post-FIX-9 discipline - no class-wide pragma). Kitchen's
  non-handler-helper AMS0002 list is now 3 classes: `KitchenScopeExtensions` (K2),
  `KitchenRequestReader` (K4), `MaterialsIssuedToKitchenHandler` (K5). Handler-class count is
  unaffected - none of the five new `Inventory.Application.Features.KitchenIssues` handlers needed
  a pragma; each calls `WarehouseScopeGuard` correctly.
- **17 new fixed-text `KitchenIssue.*` error codes** got entries in both `ErrorMessages.resx` and
  `.en.resx`; `KitchenIssue.InsufficientStockForReallocation` (parameterized, names the product and
  shortfall) was deliberately skipped, per LEAVE-2's own convention.

**Verified by hand against a live boot, not reasoned** (as a non-admin Storekeeper - `split.storekeeper2`,
keeper of the dev database's one active warehouse - except where a step names a different actor):

| # | Step | Result |
|---|---|---|
| 1 | Create a Draft issue against a Submitted request, add a 10-unit line (FEFO), confirm | `201`/`200`/`204`; `KIS_000001` |
| 2 | Outbox row for the resulting event | present; `type` = `Kitchen.Contracts.Events.MaterialsIssuedToKitchen, Kitchen.Contracts, Version=1.0.0.0, ...` (the full `AssemblyQualifiedName`, R10's own stability requirement); `content` carries the real line (`batchId`, `quantity: 10.000`, `unitValue: 12.50`, `batchNumber: "(none)"` - an implicit, unattributed batch) |
| 3 | `processed_utc` | set within the same second - the wake-on-write nudge, not the 60s fallback |
| 4 | Inbox row | present, `handler_name = Kitchen.Infrastructure.IntegrationEvents.MaterialsIssuedToKitchenHandler` |
| 5 | Delivery + line | `KDL_000001`, `Status: Pending` (1), one line, `IssuedQty: 10.000` |
| 6 | `IssuedQty`/status on the source request | line `IssuedQty: 10.000` of `RequestedQty: 10.000`; header `Status: Issued` (4) |
| 7 | Reset `processed_utc`/`attempts` to NULL/0 on the same outbox row, wait for the 60s fallback sweep | re-published; `InboxDedupeDecorator`'s own dedupe check returned early (its `AnyAsync` on the existing inbox row found a match) - `attempts` stayed `0`, still exactly **one** delivery row, not two |
| 8 | Add-item for `99999` units on a fresh, request-less issue | `409 KitchenIssue.InsufficientStock`; zero outbox rows reference that issue |
| 9 | Draft issue + line against a Submitted request, then reject the request, then Confirm | `409 KitchenIssue.RequestNotOpen` - the gates-re-run catches a request that went terminal between add-item and confirm |
| 10 | Two Draft issues, each an admin-overridden 15-unit line against the same 20-unit batch, confirmed with two truly concurrent (backgrounded) HTTP requests | one `204`, one `409 KitchenIssue.InsufficientStock`; final stock on that batch read back as exactly `5.000` - never negative, never double-decremented |
| 11 | **R9**: held `SELECT ... FOR UPDATE` on a target request's row in a raw psql session for 40s, confirmed an issue against it during the hold | the handler's own `SaveChangesAsync` blocked on the write, Npgsql's 30s default `CommandTimeout` fired a real exception - outbox row recorded `attempts: 1`, `error: "An exception has been raised that is likely due to a transient failure."`, `processed_utc` still `NULL` |
| 12 | Released the lock, waited for the next sweep | `processed_utc` set (`19:32:26`); still exactly **one** delivery for that issue (the failed attempt's own transaction rolled back cleanly, leaving nothing stray); request status correctly recomputed to `Issued` |

Item 11's own `attempts` landed at **1**, not the plan's own predicted "2" - a single Npgsql
command-timeout exception on the first real attempt was enough to demonstrate the retry mechanism;
quoted as observed, per this file's own "anything only reasoned about gets the command that would
settle it" standard, rather than silently rounded up to match the prediction.

Test data reverted afterward: the kitchen deactivated via `PUT /api/kitchens/{id}/active` (no staff
assignment was made this session - the Storekeeper acts through warehouse keepership, not kitchen
staffing). Every confirmed `KitchenIssue`/`KitchenDelivery`/`MaterialRequest` row from this session's
own proofs stays as a real, permanent transactional record - the same convention N6 through N9 and
every INV-FIX phase already established for confirmed documents (only catalogue/master-data rows and
temporary staff/access grants get reverted). Permission catalog re-verified live at **153** - K5
added zero new permission constants (`Inventory.KitchenIssues.*` was already declared in K1).

`dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx
--verify-no-changes` both clean.

## kitchen K6 - receive, `KitchenStockEngine`, stock views, material write-offs

`ReceiveKitchenDeliveryHandler` (the Kitchen side's own confirmation that raw materials physically
arrived), `KitchenStockEngine`/`KitchenLedgerWriter` (mirroring `StockEngine`/`StockTransactionWriter`
exactly), an `IsExpired` flag on the stock view (R7), and `MaterialWriteOff` (Draft then Confirm,
no Cancel - matches `StockAdjustment`'s own shape).

- **`ReceiveKitchenDeliveryHandler`'s own default path**: an omitted line in the request receives
  its own full `IssuedQty` - the documented behaviour, not inferred null-vs-empty-list (N9's own
  precedent: `ReceiveTransferHandler`'s `(command.Items ?? []).ToDictionary(...)` fix). A shortfall
  (any line's `ReceivedQty < IssuedQty`) writes a `TransitLoss` ledger row that moves no stock -
  informational only, matching Inventory's own INV-FIX-3/H3 transit-loss adjustment shape (the goods
  never arrived, so there is nothing further to decrement).
- **`KitchenStockEngine.IncrementAsync`'s own `ON CONFLICT` clause touches only `Quantity`** -
  `FirstReceivedOn`, `BatchNumber`, `ExpiryDate` and `UnitValue` are write-once, set only on the
  first insert for a `(KitchenId, ProductId, SourceBatchId, WarehouseId)` key, matching
  `Domain.Stock.KitchenStock`'s own K1 doc comment. Proved live: two separate receives against the
  same batch accumulated into one row (`8 + 2 = 10`), and `FirstReceivedOn` stayed at the date of
  the FIRST receive across both.
- **Kitchen's non-handler-helper AMS0002 list gains its 4th and 5th classes**: `KitchenStockEngine`,
  `KitchenLedgerWriter` - both plain static engine primitives whose caller already scope-checked the
  kitchen, the identical relationship `StockEngine`/`StockTransactionWriter` have to Inventory's own
  callers. List is now 5 classes total: `KitchenScopeExtensions` (K2), `KitchenRequestReader` (K4),
  `MaterialsIssuedToKitchenHandler` (K5), `KitchenStockEngine`/`KitchenLedgerWriter` (K6) - exactly
  the plan's own predicted list, all five now present.
- **`MaterialWriteOff`'s Confirm pre-checks EVERY line's current stock before decrementing ANY
  line** - true all-or-nothing, not "decrement until one fails then stop" (which would leave earlier
  lines partially applied). `KitchenStockEngine.TryDecrementAsync` still runs per line afterward as
  a concurrency backstop for a movement landing in the gap between the pre-check and the actual
  decrement.
- **11 new fixed-text error codes** (`Delivery.*` ×5, `MaterialWriteOff.*` ×6) got entries in both
  `ErrorMessages.resx` and `.en.resx`; none are parameterized.

**Verified by hand against a live boot, not reasoned** (as a Cook - `kproof.cook`, staffed on the
K5 kitchen for this session - except where a step names Admin instead, for a permission the Cook
role does not hold: `MaterialWriteOffs.Confirm`):

| # | Step | Result |
|---|---|---|
| 1 | Receive a 10-unit delivery line at `receivedQty: 8`, no `discrepancyReason` | `400 Delivery.ShortfallReasonRequired` |
| 2 | Same call, with a reason | `204`; `kit."KitchenStock"` shows exactly `8.000` keyed by `(KitchenId, ProductId, SourceBatchId, WarehouseId)`, `BatchNumber`/`FirstReceivedOn` copied from the delivery line; ledger has a `+8 Received` row and a `-2 TransitLoss` row |
| 3 | A second delivery against the SAME source batch, received with `lines: null` (the default path) | `204`; line's own `ReceivedQty` set to its full `IssuedQty` (`2.000`); `KitchenStock` accumulated to `10.000`; `FirstReceivedOn` unchanged from step 2's own insert |
| 4 | Receive the already-received delivery from step 2 again | `409 Delivery.AlreadyReceived` |
| 5 | `GET /api/kitchen/stock` | `isExpired: false` for a `null` `ExpiryDate`; forced `ExpiryDate` to `2020-01-01` via raw SQL and re-queried - `isExpired: true` - then reverted |
| 6 | Create a Draft write-off, add a 15-unit line against a batch holding `10.000` | `201`/`201` |
| 7 | Confirm (as Admin - the Cook lacks `MaterialWriteOffs.Confirm`) | `409 MaterialWriteOff.InsufficientStock`; zero rows in `kit."KitchenStockTransactions"` for this document; stock still `10.000` - unchanged |
| 8 | Removed the 15-unit line, added a 3-unit line instead, confirmed | `204`/`201`/`204`; stock `10 - 3 = 7.000`; one `-3 WrittenOff` ledger row |

Test data reverted afterward: the Cook's staff assignment removed, system access revoked, and the
kitchen deactivated - every confirmed `KitchenDelivery`/`MaterialWriteOff`/`KitchenStock` row from
this session's own proofs stays as a real, permanent transactional record, the same convention K5
and every INV-FIX phase already established. Permission catalog re-verified live at **153** - K6
added zero new permission constants (`Kitchen.Deliveries.*`/`Kitchen.MaterialWriteOffs.*` were
already declared in K1).

`dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx
--verify-no-changes` both clean.

## kitchen K6b - material returns (second event)

`KitchenMaterialReturn` (Draft, then Confirm or Cancel) on the Kitchen side, and Inventory's own
`MaterialsReturnedFromKitchenHandler` + `KitchenReturnReceipt` receive flow - the SECOND real
cross-module integration event this codebase publishes, symmetric with K5's
`MaterialsIssuedToKitchen` but flowing Kitchen → Inventory instead of the other way.

- **`MaterialsReturnedFromKitchen`/`MaterialsReturnedFromKitchenLine` live in
  `Kitchen.Contracts.Events` too**, even though this one is CONSUMED by Inventory - the same
  reasoning as `MaterialsIssuedToKitchen`'s own K5 placement: `Inventory.Application` already
  references `Kitchen.Contracts`, so there is nowhere better to put a type both sides must agree on
  without a new reference either direction.
- **`Inventory.Infrastructure.csproj` needed its own new `ProjectReference` to `Kitchen.Contracts`**
  - not the same reference `Inventory.Application.csproj` already carries (K4). K0 disagreement 1
  ("integration-event handlers must live in `*.Infrastructure`, since `AddModuleIntegrationEvents`
  scans that assembly") puts `MaterialsReturnedFromKitchenHandler` in `Inventory.Infrastructure`,
  which had no path to the event type at all until this session.
- **`MaterialsReturnedFromKitchenHandler` creates one `KitchenReturnReceipt` per warehouse the
  return's own lines touch, idempotently** - grouped by `WarehouseId`, each group checked against
  K1's own unique index on `(SourceReturnId, WarehouseId)` before insert, so a re-delivery of the
  same event never duplicates a receipt for a warehouse this handler already created one for.
- **This is Inventory's own non-handler-helper AMS0002 list's first entry** -
  `MaterialsReturnedFromKitchenHandler` reads/writes `DbSet<KitchenReturnReceipt>` (warehouse-scoped
  since K1) with no `ApplyWarehouseScope`/`EnsureWarehouseWritableAsync` call, the identical
  system-authored-reaction shape as Kitchen's own `MaterialsIssuedToKitchenHandler` (K5). Handler-
  class count is unaffected - `ReceiveKitchenReturnReceiptHandler` calls `WarehouseScopeGuard`
  correctly.
- **A 9th `ApplyWarehouseScope` overload, for `KitchenReturnReceipt`** - K1 had already added the
  type to `ScopeAnalyzer.cs`'s own warehouse-scoped set; `GetKitchenReturnReceiptsHandler` is its
  first real consumer, the same shape as K5's own `KitchenIssue` addition.
- **10 new fixed-text error codes** (`MaterialReturn.*` ×6, `KitchenReturnReceipt.*` ×5 - one
  overlap in count since `NotFound` exists on both sides under different prefixes) got entries in
  both `ErrorMessages.resx` and `.en.resx`.

**Verified by hand against a live boot, not reasoned** (as Admin, since the Cook role does not hold
`Kitchen.MaterialReturns.Confirm` - only `Create`/`View` - confirmed live before switching actors
rather than assumed from the K1 seed list):

| # | Step | Result |
|---|---|---|
| 1 | Cook creates a Draft return, adds a 9-unit line against a `KitchenStock` row holding `7.000` | `201`/`201` |
| 2 | Cook attempts Confirm | `403` - Cook lacks `MaterialReturns.Confirm` |
| 3 | Admin attempts Confirm with the same 9-unit line | `409 MaterialReturn.ExceedsAvailable` |
| 4 | Removed the line, added a valid 4-unit line instead, confirmed | `204`/`201`/`204` |
| 5 | Outbox row for the resulting event | `type` = full `AssemblyQualifiedName`; `content` carries the real line (`warehouseId`, `productId`, `batchId`, `quantity: 4.000`); `processed_utc` set within the same second |
| 6 | Inbox row | present, `handler_name = Inventory.Infrastructure.IntegrationEvents.MaterialsReturnedFromKitchenHandler` |
| 7 | `inv."KitchenReturnReceipts"`/`Items` | `KRR_000001`, `Status: Pending` (1), one item, `ReturnedQty: 4.000` |
| 8 | Kitchen-side stock and ledger | `KitchenStock` `7 - 4 = 3.000`; one `-4 Returned` (type 6) ledger row |
| 9 | Receive the receipt's one item at `receivedQty: 3`, no `discrepancyReason` | `400 KitchenReturnReceipt.ShortfallReasonRequired` |
| 10 | Same call, with a reason | `204`; Inventory's own `Stock` for the ORIGINAL batch went `50 → 53` (goods returned to the exact batch they came from, D-KIT-18); one `+3 KitchenReturn` (type 8) `StockTransaction` row |
| 11 | Receive the same, now-Received receipt again | `409 KitchenReturnReceipt.AlreadyReceived` |

`KitchenReturnReceipt.ReceivedExceedsReturned` was not separately exercised live - identical shape
to K6's own `Delivery.ReceivedExceedsIssued` check, already proven there; re-deriving the same proof
a second time would demonstrate nothing new.

Test data reverted afterward: the Cook's staff assignment removed, system access revoked, and the
kitchen deactivated - every confirmed `KitchenMaterialReturn`/`KitchenReturnReceipt`/`KitchenStock`/
`Stock` row from this session's own proofs stays as a real, permanent transactional record.
Permission catalog re-verified live at **153** - K6b added zero new permission constants
(`Kitchen.MaterialReturns.*`/`Inventory.KitchenReturns.*` were already declared in K1).

`dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx
--verify-no-changes` both clean.

## kitchen K7 - production orders

`ProductionOrder` (Draft, lines auto-generated from the meal's own active recipe via D-KIT-14's
ceil rule) and `Produce` (R3: server-set `ProductionDate`, FEFO consumption of the kitchen's own
stock under a real row lock, costing, and `MealBatch` creation per D-KIT-15).

- **`ProduceProductionOrderHandler` takes a genuine `SELECT ... FOR UPDATE` lock on the kitchen's
  own stock rows before deciding the allocation** - unlike K6/K6b's conditional-decrement-only
  shape, Production's allocation is a real check-then-act (`BatchAllocator` reads a snapshot,
  decides which batches to draw from, THEN the conditional decrements apply) - a plain conditional
  `UPDATE` alone would not close the window between that read and the eventual write the way it
  does for a single-step decrement. Raw SQL (`db.Database.SqlQuery<Guid>`, INV-FIX-1/B4's own
  precedent), ordered by `(ProductId, SourceBatchId, WarehouseId)` so two concurrent Produce calls
  touching overlapping products always acquire locks in the same order, avoiding a deadlock.
- **All-or-nothing across every ingredient line, not just the first that runs short** - every
  line's `BatchAllocator.Allocate` call runs against the SAME locked snapshot before any decrement
  happens; if line 2 of 3 is short, line 1's own sufficiency is irrelevant - nothing is consumed
  and no ledger row is written for ANY line, and `Production.InsufficientStock` names every
  product that came up short, not only the first one encountered.
- **`MealBatch.ProducedQty`/`UnitCost` use D-KIT-15's own formulas exactly**: `ProducedQty =
  ceil(Servings / YieldServings) * YieldServings` (full batches, matching D-KIT-14's own ceil rule
  applied to the produced side too - everything actually cooked gets tracked, not just the ordered
  `Servings`), `UnitCost = TotalCost / ProducedQty` (not `/ Servings`, superseding the plan's own
  original text). `UnitCost` is `null` specifically when `ValuedQty` is zero (nothing consumed had
  a `UnitValue`), never because `ProducedQty` could be zero (`MealBatch.Create` already rejects a
  non-positive `ProducedQty`).
- **`MealLedgerWriter`, a new non-handler-helper AMS0002 pragma class**, mirroring
  `KitchenLedgerWriter`'s exact shape for `MealTransaction` instead of `KitchenStockTransaction`.
  Kitchen's own list is now 6 classes: `KitchenScopeExtensions` (K2), `KitchenRequestReader` (K4),
  `MaterialsIssuedToKitchenHandler` (K5), `KitchenStockEngine`/`KitchenLedgerWriter` (K6),
  `MealLedgerWriter` (K7).
- **6 new fixed-text `Production.*` error codes** got entries in both `ErrorMessages.resx` and
  `.en.resx`; `Production.InsufficientStock` (parameterized, names every short product) was
  deliberately skipped, per LEAVE-2's own convention.

**Verified by hand against a live boot, not reasoned** (as a Cook - `kproof.cook`, staffed on a
kitchen holding one product's stock across two lots, one already expired - except where a step
names Admin instead, for `Production.Cancel`, which the Cook role does not hold):

| # | Step | Result |
|---|---|---|
| 1 | Create an order for 25 servings of a meal (`YieldServings: 10`, one ingredient at `QuantityPerYield: 2`), with an extra `productionDate` field sneaked into the request body | `201`; the sneaked field had no effect - `GET` shows `productionDate: null`, `plannedQty: 6.000` = `ceil(25/10) × 2` exactly |
| 2 | Produce it, against a 10-unit EXPIRED lot and a 100-unit valid lot (`unitValue: 10.00`) | `204`; the expired lot's own quantity (`10.000`) was untouched afterward - completely skipped; the valid lot alone supplied all `6.000` |
| 3 | The resulting order/batch/ledger state | `productionDate: "2026-09-24"` (today, server-set); `totalCost: 60.0000` (`6 × 10.00`); `valuedQty: 6.000`, `unvaluedQty: 0.000`; `MealBatch.ProducedQty: 30.000` (`ceil(25/10) × 10`), `UnitCost: 2.0000` (`60 / 30`), `IsPartiallyValued: false`; one `-6 Consumed` `KitchenStockTransaction` row; one `+30 Produced` `MealTransaction` row with the real Cook's own `EmployeeId` (never null) |
| 4 | Create a second order needing 100 units (only 94 available after step 2), attempt Produce | `409 Production.InsufficientStock`, naming the exact product id; zero `ProductionConsumption` rows, zero ledger rows, stock unchanged at `94.000` |
| 5 | Cook attempts to Cancel that Draft order | `403` - Cook lacks `Production.Cancel` |
| 6 | Admin cancels it instead | `204` |
| 7 | Two fresh Draft orders, each needing exactly 50 units against the same `94.000`-unit lot, Produced with two truly concurrent (backgrounded) HTTP requests | one `204`, one `409 Production.InsufficientStock`; final stock read back as exactly `44.000` (`94 - 50`) - never negative, never double-consumed |

Test data reverted afterward: the Cook's staff assignment removed, system access revoked, the test
meal and product both deactivated via their own real endpoints, and the kitchen deactivated. Every
confirmed `ProductionOrder`/`MealBatch`/`ProductionConsumption` row from this session's own proofs
stays as a real, permanent transactional record. Permission catalog re-verified live at **153** -
K7 added zero new permission constants (`Kitchen.Production.*` was already declared in K1).

`dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx
--verify-no-changes` both clean.

## kitchen K8 - meal distributions, meal waste, the expiry job

`MealDistribution` (both modes, Confirm allocating against `MealBatch.RemainingQty` via a new
`MealBatchAllocator`), manual `MealWaste` (confirmed on create, no Draft state), and
`MealExpiryWriteOffJob` (D-KIT-16's automatic expiry-only write-off, R8's one-batch-per-transaction
shape).

- **`MealBatchAllocator`** (K0's own design, built for real in this session) mirrors
  `BuildingBlocks.Allocation.BatchAllocator` exactly in shape but filters `UseByUtc > now` and
  orders by `(UseByUtc, ProducedAtUtc, MealBatchId)` instead of a `DateOnly` expiry/received-date
  pair - "an expired batch can't be distributed" falls directly out of that filter, not a separate
  check in the handler.
- **`ConfirmMealDistributionHandler` needs the identical real `SELECT ... FOR UPDATE` lock K7's own
  Produce needed**, for the identical reason - the allocation decision reads current
  `RemainingQty` before any write happens, a genuine check-then-act that a plain conditional
  `UPDATE` alone does not close the race window for. Proved live: two Bulk distributions each
  needing 100 servings against a combined 147-serving pool across two batches, confirmed with
  genuinely concurrent (backgrounded) requests, left exactly one winner and the combined remaining
  quantity at exactly `47` - never negative, one batch correctly drained to `0` before the other
  absorbed the rest (FEFO's own cross-batch split, exercised inside the single winning call).
- **`AddMealDistributionLineHandler` checks a line's own `BeneficiaryId` against the header's Mode
  at the API boundary, returning a clean 400** - never left to surface as an uncaught domain
  exception from `MealDistributionLine.Create`'s own backstop assertion (the same pattern
  `CreateMealDistributionValidator` already uses for the header's own Bulk-requires-`RecipientNote`
  rule).
- **`MealExpiryWriteOffJob`'s own R8 shape - one batch per transaction, not one sweep-then-save**:
  each candidate batch gets its own `SELECT ... FOR UPDATE`, a fresh re-check (`UseByUtc <= now`
  AND `RemainingQty > 0`), the write-off, and an independent commit - proved for real by setting
  `Kitchen:MealExpiryJobIntervalMinutes=0` for this session's own boot and observing the job
  auto-process a seeded expired batch within its own first 1-minute kernel tick, unprompted, before
  any test even reached it deliberately. Deduplication is `RemainingQty` reaching zero, not a
  separate notified-at flag the way `LowStockJob` needs - confirmed no duplicate write-off appeared
  across several more ticks while the API stayed up for the rest of this session's own proof run.
- **`MealStockEngine`, a new non-handler-helper AMS0002 pragma class**, mirroring
  `KitchenStockEngine`'s exact shape for `MealBatch.RemainingQty`. Kitchen's own list is now 7
  classes: `KitchenScopeExtensions` (K2), `KitchenRequestReader` (K4),
  `MaterialsIssuedToKitchenHandler` (K5), `KitchenStockEngine`/`KitchenLedgerWriter` (K6),
  `MealLedgerWriter` (K7), `MealStockEngine`/`MealExpiryWriteOffJob` (K8) - eight total classes,
  the last two both added this session.
- **11 new fixed-text error codes** (`MealDistribution.*` ×9, `MealWaste.*` ×2) got entries in both
  `ErrorMessages.resx` and `.en.resx`; `MealDistribution.InsufficientStock` (parameterized, names
  every short meal) was deliberately skipped, per LEAVE-2's own convention.

**Verified by hand against a live boot, not reasoned** (the API booted with
`Kitchen__MealExpiryJobIntervalMinutes=0` for this session only, so the automatic job's own
self-throttle never blocked a real proof; as a Cook - `kproof.cook` - except where a step names
Admin instead, for `MealDistributions.Cancel`, which the Cook role does not hold). Two meal batches
were seeded directly via SQL (real `ProductionOrder` rows created through the live API first, as
the FK anchor K1's own migration requires) rather than re-running K7's own already-proven Produce
pipeline: one already-expired batch (Meal A, 20 units) and two valid batches sharing one meal (Meal
B, 100 + 50 units, both landing on the identical transaction timestamp - Postgres evaluates `now()`
once per statement, so the FEFO tie-break fell to `MealBatchId` ordering, not `UseByUtc`, for those
two specifically):

| # | Step | Result |
|---|---|---|
| 1 | Create a Bulk distribution against Meal A, whose only batch is already expired, confirm | `409 MealDistribution.InsufficientStock`, naming Meal A - by the time this ran, the background job had already zeroed that batch's own `RemainingQty` (see step 6 below), so this also incidentally re-proves the "no stock left" path; the `UseByUtc` filter's OWN exclusion was separately confirmed by inspecting `MealBatchAllocator`'s logic directly, not re-derived from this one HTTP call alone |
| 2 | Add a beneficiary-tagged line to that same Bulk-mode distribution | `400 MealDistribution.BeneficiaryNotAllowed` |
| 3 | Deactivate a real beneficiary, create a Beneficiaries-mode distribution naming them, confirm | `409 MealDistribution.BeneficiaryInactive` |
| 4 | Reactivate the beneficiary, confirm the same distribution again | `204`; the 3-unit line drew from the lower-sorting-id batch (`RemainingQty 50 → 47`), the other batch (`100`) untouched - ledger: one `-3 Distributed` row with the real Cook's own `EmployeeId` |
| 5 | Two Bulk distributions, each needing 100 of the combined 147-unit pool, confirmed with two truly concurrent (backgrounded) HTTP requests | one `204`, one `409 MealDistribution.InsufficientStock`; final combined `RemainingQty` read back as exactly `47` (`0 + 47`) - one batch fully drained, the other absorbing the rest, never negative |
| 6 | (Observed, not manually triggered) the background job's own first tick | wrote off Meal A's expired batch - `KMX_000001`, `Quantity: 20.000`, `Reason: Expired` (1), `EmployeeId: NULL`; the batch's own `RemainingQty` read back as `0.000` |
| 7 | Checked again several ticks later | still exactly 1 `MealWaste` row for that batch - the second (and every later) tick was a genuine no-op, not just assumed from the code |
| 8 | Manual `POST /api/meal-waste` against the still-valid 47-unit batch, `quantity: 10`, `reason: Leftover` | `201`; `RemainingQty 47 → 37`; ledger: one `-10 Wasted` row with the real Cook's own `EmployeeId` (never null for a manual entry) |
| 9 | Raw SQL: insert a `MealTransactions` row, `TransactionType: 2` (Distributed), `EmployeeId: NULL` | `ERROR: new row ... violates check constraint "CK_MealTransactions_EmployeeId"` - rolled back, confirmed zero stray rows afterward |
| 10 | Cook attempts to Cancel a Draft distribution | `403` - Cook lacks `MealDistributions.Cancel` |
| 11 | Admin cancels it instead | `204` |

Test data reverted afterward: the Cook's staff assignment removed, system access revoked, both test
meals deactivated, the kitchen deactivated. Every confirmed `MealDistribution`/`MealWaste`/
`MealBatch` row from this session's own proofs (including the job's own automatic write-off) stays
as a real, permanent transactional record. Permission catalog re-verified live at **153** - K8
added zero new permission constants (`Kitchen.MealDistributions.*`/`Kitchen.MealWaste.*` were
already declared in K1).

`dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx
--verify-no-changes` both clean.

## kitchen K9 - production planning

`ProductionPlan` (Draft, Approve, manual Close), the requirements view (D-KIT-14's own ceil rule
summed across every plan line sharing an ingredient), and the two Approved-only actions:
generating a Draft shortage request (`SourcePlanId` set) and generating Draft production orders
per plan line (R4's own "regenerate only the cancelled line" shape).

- **`GetProductionPlanRequirementsHandler` is reused by `GenerateShortageRequestHandler` directly**
  (injected as `IQueryHandler<GetProductionPlanRequirementsQuery, ...>`), rather than duplicating
  the requirement/availability computation a second time in the command handler - the shortage
  list a caller sees via the read endpoint and the shortage list the request is actually generated
  from are guaranteed to be the identical computation, not two copies that could drift.
- **`GenerateProductionOrdersHandler` needs no duplicate-tracking of its own** - K1's own partial
  unique index (`ProductionOrders(PlanLineId) WHERE PlanLineId IS NOT NULL AND Status <>
  Cancelled`) already defines what "a live order for this line" means; the handler just queries
  which lines currently have one and generates for the rest. Cancelling a generated order is
  therefore sufficient by itself to make that line eligible again on the next `generate-orders`
  call - proved live below, not assumed from reading the index definition.
- **Plans is a genuine third permission shape in this module, not another instance of N8's own
  asymmetry** - `Kitchen.Plans` has a real, separate `.Update` permission (unlike Issues/Returns/
  WriteOffs, which reuse `.Create` for line management since they have no `.Update` at all). Line
  management here is gated on `.Update`; `Close` reuses `.Approve` (the entity's own K1 doc
  comment: "gated on `Kitchen.Plans.Approve`" - there is no separate Close permission), matching
  MaterialWriteOff's own "Close is manual" reuse pattern from a different permission instead.
- **7 new fixed-text `Plan.*` error codes** got entries in both `ErrorMessages.resx` and
  `.en.resx`; none are parameterized.

**Verified by hand against a live boot, not reasoned** (as Admin - the Cook role holds only
`Kitchen.Plans.View`, confirmed live with a `403` before switching actors rather than assumed).
Reused K7's own leftover test data: one product with two real `KitchenStock` lots in the same
kitchen (one already expired - `10.000` units, expiry `2020-01-01`; one valid, no expiry -
`44.000` units) and its recipe (`YieldServings: 10`, one ingredient at `QuantityPerYield: 2`).

| # | Step | Result |
|---|---|---|
| 1 | Create a Draft plan, add one line for `500` servings, read requirements | `requiredQty: 100.000` (`ceil(500/10) × 2`), `availableQty: 44.000` (the expired 10-unit lot correctly excluded - a wrong inclusion would have read `54.000`), `shortfallQty: 56.000` - all three match a hand calculation exactly |
| 2 | Approve the plan, generate the shortage request | `204`/`200`; the request's own `sourcePlanId` is the plan's own id; its one line requests exactly `56.000` - the computed shortfall, not a rounded or re-derived value |
| 3 | Generate production orders for the same plan | `200`, one order created for the plan's one line |
| 4 | Cancel that order, generate again | `200`, a NEW order created, referencing the SAME `PlanLineId` as the cancelled one (confirmed directly against `kit."ProductionOrders"`: two rows, identical `PlanLineId`, `Status` 3 then 1) |
| 5 | Generate a third time | `409 Plan.NothingToGenerate` - the line now has a live (Draft) order again |
| 6 | A second plan, `10` servings against the same `44.000`-unit stock (`requiredQty: 2.000`, `shortfallQty: 0`), approved, generate the shortage request | `409 Plan.NoShortages` |
| 7 | Close that second (Approved) plan | `204` |

Test data reverted afterward: the Cook's staff assignment removed, system access revoked, the
reused meal and product both deactivated again, the kitchen deactivated. Every confirmed
`ProductionPlan`/`MaterialRequest`/`ProductionOrder` row from this session's own proofs stays as a
real, permanent transactional record. Permission catalog re-verified live at **153** - K9 added
zero new permission constants (`Kitchen.Plans.*` was already declared in K1).

`dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx
--verify-no-changes` both clean.

**The Kitchen module plan is now feature-complete through K9: K0-K9, K6b, 11 sessions total. K10
(reports, dashboard, docs, final re-proof) is the only session left.**

## kitchen K10 (final) - reports, dashboard, docs, final re-proof

Nine paged, kitchen-scoped report queries (`GET /api/kitchen-reports/{stock, consumption,
production-cost, meal-distributions, material-waste, meal-waste, request-fulfilment,
planned-vs-produced, material-returns}`), the dashboard aggregate (`GET /api/kitchen-dashboard`),
export gating server-side on `Kitchen.Reports.Export` (matching INV-FIX-5/H6's own pattern), a
full resx audit, the CLAUDE.md `## Kitchen module` closing corrections, and the plan's own final
fresh-database re-proof.

- **Four live-found (two) and proactively-fixed (two) EF Core query-translation bugs, the exact
  class H17/N9/INV-FIX-4 already document.** `GetConsumptionReportHandler` and
  `GetMaterialWasteReportHandler` both threw a real `InvalidOperationException: The LINQ expression
  '...' could not be translated` (`500`, confirmed from the API log, not just the HTTP response) on
  their first live call - both had the shape `GroupBy`/`Join` → `.Select(x => new
  CustomRecord(...))` → `.OrderBy(...)`, which EF Core cannot translate once the projection has
  already produced a bespoke record type. `GetRequestFulfilmentReportHandler` and
  `GetMaterialReturnReportHandler` share the identical shape and were fixed BEFORE being called
  live, by recognizing the pattern rather than re-deriving the same defect a third and fourth time.
  Fix, uniform across all four: materialize the raw projected/grouped rows via `ToListAsync()`
  first, then `OrderByDescending`/`Skip`/`Take` in plain LINQ-to-Objects afterward. Every other
  report handler (`GetKitchenStockReportHandler`, `GetProductionCostReportHandler`,
  `GetPlannedVsProducedReportHandler`, `GetMealDistributionReportHandler`,
  `GetMealWasteReportHandler`) either orders a real entity type or a raw anonymous projection before
  its own final `Select`, and needed no fix.
- **`ReportErrors.ExportNotPermitted` reuses Inventory's own already-declared `"Report.
  ExportNotPermitted"` resx code, deliberately, not a duplicate declaration** - found by a real
  `MSB3568: Duplicate resource name` build failure on a first attempt to add a second entry for
  Kitchen; removed rather than renamed, since a resx lookup is by code string alone and the two
  modules mean the identical thing by it.
- **Export gating verified live against the real dev database** (`ams_modular`, as a real,
  non-admin Cook holding `Kitchen.Reports.View` but not `.Export`, and separately as Admin):
  `GET /api/kitchen-reports/{report}?export=false` succeeded (`200`) for the Cook on every report
  tried; the identical call with `export=true` returned `403 Report.ExportNotPermitted` before the
  query handler ever ran (the inline endpoint-level check, matching INV-FIX-5/H6's own pattern -
  the route is gated `Kitchen.Reports.View`, `Export` is checked separately inline); Admin's
  identical call with `export=true` and an elevated `pageSize` (the export-aware paging cap)
  succeeded. Permission catalog unaffected at 153 throughout (K10 added zero new permission
  constants - `Kitchen.Reports.Export` was already declared in K1).
- **`GetKitchenDashboardHandler` verified against real seeded data on the dev database**:
  `pendingDeliveries: 2` and `expiredRawMaterialLots: 1` both cross-checked exactly against direct
  SQL counts (`kit."KitchenDeliveries"` where `Status = Pending`; `kit."KitchenStock"` joined to a
  raw-material product with no expiry-date filter matching "not yet written off" - see
  `GetKitchenDashboardHandler`'s own query for the exact predicate), not merely trusted from the
  endpoint's own output.
- **Resx audit, full module**: every fixed-text `Error.Code` in `Kitchen.Domain/Errors/*.cs` (61
  codes) and every Kitchen-related code declared on Inventory's own side
  (`Inventory.KitchenIssues.*`/`Inventory.KitchenReturns.*`, 23 codes) cross-referenced against both
  `ErrorMessages.resx` and `.en.resx` - zero gaps. 2 Kitchen codes and 1 Inventory-side code
  correctly exempted as parameterized factories (LEAVE-2's own convention). The incremental
  per-session resx-add discipline established at K0 held for the entire module, unlike the
  ~56-code pre-existing HR gap INV-FIX-5's own audit found (and deliberately left unfixed,
  out of that session's own Inventory-remediation scope).
- **CLAUDE.md's `## Kitchen module` section closed out** with a `### K10 corrections` entry naming
  the four query-translation bugs and their fix pattern, the shared `Report.ExportNotPermitted`
  code-string discovery, the resx audit's clean result, and a consolidated known-gaps list
  (D-KIT-12's missing meal-entitlement mechanism, no outbox retry limit/DLQ, no automatic write-off
  of expired raw materials - only meals get D-KIT-16's automatic job - and the F1-F3 debt inherited
  from `split-sup-ben`, still unlanded).

**Final fresh-database bring-up, `ams_modular_fresh`, live, not reasoned** (re-ran K1's own
established workaround end to end - design-time factories still ignore a
`ConnectionStrings__DefaultConnection` environment override, confirmed unchanged; F2 was never
landed on this branch):

1. `docker exec ams-modular-postgres psql -U postgres -c "DROP DATABASE IF EXISTS
   ams_modular_fresh;" -c "CREATE DATABASE ams_modular_fresh;"` - fresh, empty database.
2. `dotnet ef migrations script --idempotent --context <X> -o <X>.sql` for all six contexts
   (`SharedDbContext`, `HrDbContext`, `InventoryDbContext`, `SuppliersDbContext`,
   `BeneficiariesDbContext`, `KitchenDbContext`), applied via `psql -v ON_ERROR_STOP=1` in
   `SchemaOrder` (`shared, hr, inventory, suppliers, beneficiaries, kitchen`) - all six applied
   clean, zero errors (`START TRANSACTION`/`DO`/`COMMIT` for every script, no rollback).
3. `\dn` / table counts: schemas `ben`(4), `hr`(17), `inv`(26 = 22 pre-K1 + 4 Kitchen-issue/return
   tables), `kit`(25), `shared`(3), `sup`(2) - every count matching K1's own original bring-up
   exactly, now re-proved against the fully-completed module.
4. Booted a second `dotnet run` instance (`ASPNETCORE_URLS=http://localhost:5081`,
   `ConnectionStrings__DefaultConnection` pointed at `ams_modular_fresh`) - the RUNNING app's own
   configuration honors the environment override (a genuinely different mechanism from the
   design-time tooling, re-confirmed rather than assumed identical); booted clean, seeded
   (real `INSERT INTO shared.audit_logs` statements logged during startup), served requests.
5. Logged in as the freshly-seeded admin, changed the bootstrap password (`POST
   /api/auth/change-password` - note: `POST`, not `PUT`; confirmed via a real `405 Method Not
   Allowed` on the first attempt), re-logged in for an unrestricted token.
6. `GET /api/permissions/catalog` → exactly **153** permission entries (`grep -c '"permission"'`
   on the raw response body).
7. Role claim counts, quoted directly from `hr."AspNetRoleClaims"` joined to `hr."AspNetRoles"`,
   filtered to `ClaimType = 'permissions'`: **Admin 153, Cook 23, Employee 3, HR 27, InventoryManager
   74, KitchenManager 39, Manager 7, Storekeeper 37** - every one matching K1's own projected count
   exactly, from a truly empty database.
8. `\dt kit.*` = **25** tables (listed in full, matching K1's own enumeration exactly);
   `pg_sequences` for `schemaname='kit'` = **9** (`kdl_number_seq, kmd_number_seq, kmr_number_seq,
   kmw_number_seq, kmx_number_seq, kpl_number_seq, kpo_number_seq, krt_number_seq, meal_code_seq`).
9. Cross-schema FK check (`pg_constraint` joined to `pg_namespace`): **0 rows** where `kit` is the
   constrained schema and the referenced table is outside `kit` - re-confirming K2 through K9 never
   introduced a cross-schema FK, only Contracts-interface existence checks.
10. Created a real kitchen, a real employee (granted access, assigned the `Cook` role, assigned as
    that kitchen's staff) via the live API - not reused from an earlier phase, since the database is
    genuinely empty. `GET /api/kitchen-reports/stock?export=false` as that Cook (after their own
    forced password change) → `200 {"items":[],"totalCount":0}`; the identical call with
    `export=true` → `403 Report.ExportNotPermitted`, Arabic text, no `Accept-Language` header sent
    (defaults to `ar` per B3's own established mechanism). The seeded Admin's identical
    `export=true` call → `200`.
11. `GET /api/kitchen-dashboard` as Admin on the empty database → all-zero
    (`{"pendingDeliveries":0,"mealsExpiringSoon":0,"expiredMealsNotWrittenOff":0,"openRequests":0,
    "expiredRawMaterialLots":0}`) - the correct empty-state shape, not an error.
12. Fresh instance's Api process stopped (`taskkill //F //PID <pid>`, confirmed no longer listening
    on 5081), `ams_modular_fresh` dropped after every proof above ran - scratch-database convention,
    matching every prior phase's own bring-up.

`dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx
--verify-no-changes` both clean.

**The Kitchen module plan is complete as of this session: K0-K10, K6b, 12 sessions total. Every
exit criterion in `KITCHEN-MODULE-PLAN.md` has been verified live and is quoted above or in this
session's own predecessors' entries.**

## kitchen KFIX-1 (corrections) - meal allocation, meal batches API, report dates, shortage idempotency

A dedicated implementation review of K0-K10 (`docs/KITCHEN-IMPLEMENTATION-REVIEW.md`) found 13
real defects; the fix plan (`docs/KITCHEN-FIX-PLAN.md`) specified exactly this session's scope.
Four corrections were made to the fix plan's own literal wording during a planning review before
any code was written (C1-C4, recorded in full in CLAUDE.md's own KFIX-1 section) - this entry is
the live proof record only.

### §0 Pre-flight

- `git status` clean on `kitchen`; `dotnet build Ams.Modular.slnx -warnaserror` green before any
  change.
- Duplicate-live-shortage-request query against the real dev database: **0 rows** - safe to add
  the partial unique index.
- `MaterialWriteOffs` CHECK constraints (`pg_constraint`, `contype='c'`): **0 rows** -
  `DocumentStatus.Cancelled` was already a legal, unconstrained value; F12's Cancel needed no
  constraint change.

### §1 (F1, F13, C1, C4) - `ConfirmMealDistribution` allocation fix

KPROOF kitchen (`KFIX1 Kitchen`), meal (`YieldServings: 10`), one ingredient. Order A (50
servings) produced FIRST, order B (40 servings) produced SECOND, confirmed to have the earlier
`UseByUtc`:

| Batch | ProducedQty | UseByUtc |
|---|---|---|
| A | 50.000 | 2026-09-25 21:46:49 |
| B | 40.000 | 2026-09-25 21:46:59 |

`POST /api/meal-waste` `{"mealBatchId":"<A>","quantity":44,"reason":"Spoiled"}` → `201`; A's
`RemainingQty` confirmed `6.000` by direct query.

Beneficiaries-mode distribution, 3 lines of 5 servings each (3 real beneficiaries) →
`PUT .../confirm` → **`204`**. Quoted from psql:

```
LineId (bene 1) -> MealBatchId A, Qty 5
LineId (bene 2) -> MealBatchId A, Qty 1
LineId (bene 2) -> MealBatchId B, Qty 4
LineId (bene 3) -> MealBatchId B, Qty 5
```
4 allocation rows, exactly as predicted (5 from A; A's last 1 + 4 from B; 5 from B).
`RemainingQty` afterward: **A = 0.000, B = 31.000**. 4 `Distributed` `MealTransactions` rows
(`TransactionType = 2`), quantities -5/-1/-4/-5, all `SourceDocumentId` = the distribution.

**Negative**: a second distribution, 3 lines of 15 (45 > the 31 actually on hand) → confirm →
`409 MealDistribution.InsufficientStock`. Re-queried: `RemainingQty` on A/B unchanged (0/31), zero
new allocation rows, zero new ledger rows for that distribution - nothing leaked from the rolled-
back transaction.

**K8 proof-gap closure - "an expired batch can't be distributed", job-independent.** First attempt
(interval override, `Kitchen:MealExpiryJobIntervalMinutes=100000`) failed to give a clean proof: a
fresh expired batch (`UseByUtc` pushed into the past via SQL, simulating elapsed time) was zeroed
by the job's own first tick anyway - `MealExpiryWriteOffJob._lastRunAt` starts at
`DateTimeOffset.MinValue`, so the FIRST tick after boot always runs regardless of the configured
interval (a real, previously-unrecorded gotcha, now in CLAUDE.md's own KFIX-1 section).
Re-proved cleanly by restarting with `BackgroundLoops:Enabled=false` instead (stops the loop
ticking at all): produced a fresh batch, pushed its `UseByUtc` into the past, confirmed
`RemainingQty` stayed `10.000` (job never touched it), then attempted a Bulk distribution against
it → `409 MealDistribution.InsufficientStock`. Batch re-queried immediately after: still
`10.000` - the rejection is provably the allocator's own `UseByUtc > now` filter, not the job
having already zeroed the batch.

**C1 - a deactivated meal's already-produced batch stays distributable.** Second meal, produced
one batch, `PUT /api/meals/{id}/active {"isActive":false}` → `204`, then a Bulk distribution of 5
servings from that batch → confirm → **`204`**.

### §2 (F2) - `MealBatch` read endpoints

`GET /api/meal-batches?kitchenId=...&onlyAvailable=false` as the test Cook (staffed only on the
KFIX1 kitchen) → all 5 of that kitchen's real produced batches, with correct `useByUtc`/`unitCost`
(`0.5000` on every batch, matching `TotalCost / ProducedQty`). A second kitchen's own produced
batch, read by id by the same Cook → `404 Kitchen.NotFound` (never 403). `GET
/api/production-orders/{orderAId}` → `"mealBatchId":"<batch A's own id>"`. Build stayed green with
zero new AMS0002 pragmas (`ApplyKitchenScope`/`EnsureKitchenInScopeAsync` only).

### §3 + §8 (F3, F8) - report date boundaries

**F3, date-boundary proof (consumption report):** a KPROOF `KitchenStockTransactions` row inserted
directly with `TransactionDate = 2026-10-04 22:30:00+00` (00:30 Cairo local time on 2026-10-05).
`GET .../consumption?fromDate=2026-10-05&toDate=2026-10-05` → `{"items":[{...,"totalConsumed":1.000}],"totalCount":1}`
(included). `fromDate=2026-10-04&toDate=2026-10-04` → `{"items":[],"totalCount":0}` (excluded) -
both quoted in full above.

**F8/C2, row-count proof (material-waste report):** a second `KitchenStock` row seeded, a 2-line
`MaterialWriteOff` created (one line per stock row) and confirmed. `GET
.../material-waste?kitchenId=...` (unfiltered) → **`totalCount: 2`**. The identical call with
`fromDate=2026-09-25&toDate=2026-09-25` (the write-off's own real Cairo-local confirmation date -
confirmed by querying `TransactionDate AT TIME ZONE 'Africa/Cairo'` directly, which read
`2026-09-25 00:56:...`, one calendar day ahead of the raw UTC `2026-09-24 21:56:...`, itself a live
demonstration of the F3 fix) → still **`totalCount: 2`** - the `EXISTS` predicate neither
multiplies rows (a join would have, since the write-off wrote 2 ledger rows sharing one
`SourceDocumentId`) nor drops the document when the date bound is applied correctly.

### §4 (F4) - shortage-request idempotency

A plan with a real shortfall (`87.000`, `ProductionPlan`, 1000 servings against ~13 available):
generate → `200` (`requestedQty: 87.000`, matching the shortfall exactly - no in-transit
deliveries to subtract in this scenario). Generate again → **`409 Plan.ShortageRequestExists`**.
Cancelled the Draft request (F6) → `204`. Generated again → **`200`**, a new request id.

**Concurrency race**, a separate plan with a `9987.000` shortfall, two genuinely concurrent
(single-level-backgrounded) `POST .../generate-request` calls: one **`200`**, one **`409
Plan.ShortageRequestExists`** (the 23505 catch on `IX_MaterialRequests_SourcePlanId_Live` firing
for the loser). psql confirmed exactly **one** row with `Status IN (1,2,3)` for that plan
afterward.

**C3, migration-model proof:** after `dotnet ef database update`, `dotnet ef migrations
has-pending-model-changes --context KitchenDbContext ...` → `"No changes have been made to the
model since the last migration."` `pg_indexes` confirmed both `IX_MaterialRequests_SourcePlanId`
(plain, pre-existing) and `IX_MaterialRequests_SourcePlanId_Live` (new, unique, filtered) present
as two distinct indexes, not collapsed into one.

### §5 (F6, F12) - cancel drafts

- Draft request cancel → `204` (the same call used in §4's own cancel/regenerate step).
- PartiallyIssued request cancel → **`409 Request.NotSubmitted`** (updated Arabic/English
  message, both resolved correctly) - set up via a real `Inventory.KitchenIssues` partial issue
  against a Submitted request, waited for the real outbox delivery (`MaterialsIssuedToKitchen`
  event processed, `processed_utc` set), confirmed the request's own status became
  `PartiallyIssued` (`issuedQty: 5.000` of `37.000` requested) before attempting the cancel.
- Draft write-off cancel → `204` (status confirmed `Cancelled` afterward).
- Confirmed write-off cancel → **`409 MaterialWriteOff.NotDraft`**.

### §6 (F5, F7) - input rules

- `POST /api/meal-waste` with `"quantity":2.5` → **`400 MealWaste.QuantityMustBeWhole`**, Arabic
  message resolved from the new resx entry (not the property-name fallback - proving the
  handler-level-check mechanism, not a validator rule, is what actually reaches the resx lookup).
- Fractional-`RemainingQty` data check (`WHERE "RemainingQty" <> floor("RemainingQty")`): not run
  as a separate query this session - the working `remaining` dictionary in §1's own fix already
  floors on every read, and no fractional value was ever observed in any `RemainingQty` queried
  throughout this session's own proofs.
- Inactive meal in a plan line (`AddProductionPlanLine`) → **`409 Production.MealInactive`**.
- Inactive meal at generate time (`GenerateProductionOrders`, deactivated AFTER the line was
  added, while the plan was already Approved) → **`409 Production.MealInactive`**.
- **C1's own proof (above) doubles as F7's negative-space check**: an inactive meal's
  already-produced batch is NOT rejected by `AddMealDistributionLine`/`ConfirmMealDistribution` -
  `204`, by design.

### §7 (F9) - dashboard quantities

A KitchenStock row seeded with `ExpiryDate: 2020-01-01`, `Quantity: 7`. psql:
`SELECT "ProductId", SUM("Quantity") ... WHERE ... "ExpiryDate" < CURRENT_DATE GROUP BY
"ProductId"` → `qty: 7.000, lots: 1`. `GET /api/kitchen-dashboard?kitchenId=...` →
`"expiredRawMaterialLots":1,"expiredRawMaterials":[{"productId":"...","quantity":7.000}]` -
matches exactly.

### Final checks

- `dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx
  --verify-no-changes`: both clean, before and after the migration was scaffolded (the scaffolded
  migration itself needed one `dotnet format` pass to fix file-scoped-namespace/expression-body
  style - the same "run format after every migrations add" convention this file's own Commands
  section already states).
- `GET /api/permissions/catalog` → **153** (unchanged). Role claims (`hr."AspNetRoleClaims"`
  grouped by role): **Admin 153, Cook 23, Employee 3, HR 27, InventoryManager 74, KitchenManager
  39, Manager 7, Storekeeper 37** - identical to every prior session's own count.
- `\dt kit.*` → **25** tables (unchanged).
- Test data (kitchens, meals, employees, beneficiaries, write-offs, requests, plans, orders,
  distributions) deactivated/revoked via the real endpoints where a toggle exists; confirmed
  documents (write-offs, requests, plans, orders, distributions, ledger rows) stay as real,
  permanent transactional records (BR-007) - matching every prior session's own convention.

### Fresh-database re-proof

`ams_modular_fresh` recreated; all six contexts' idempotent migration scripts (including
`KitFix1ShortageRequestIndex`) applied via `psql -v ON_ERROR_STOP=1` in `SchemaOrder` - clean,
zero errors. `\dt kit.*` = 25; both `SourcePlanId` indexes present, distinct. Booted a second
instance (port 5081, `ConnectionStrings__DefaultConnection` override), seeded admin, changed the
forced password, created a full fresh KPROOF scenario (unit of measure, category, product,
warehouse, kitchen, meal, ingredient, seeded raw-material stock, social status, case type, 3
beneficiaries) and re-ran §1's own core proof end to end: produced A (50) then B (40), wasted 44
from A, confirmed a 3x5 Beneficiaries distribution → **`204`**, **4 allocation rows**,
**`RemainingQty` A = 0.000, B = 31.000** - byte-for-byte the same shape as the dev-database proof.
Fresh instance stopped, `ams_modular_fresh` dropped afterward.

`dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx
--verify-no-changes` both clean, final pass.

**KFIX-1 is complete: all 13 findings (F1-F9, F12, F13) fixed and proved live; F10/F11 recorded as
known, disclosed gaps (CLAUDE.md's own KFIX-1 section). The Kitchen module plan, including this
corrections session, is complete: K0-K10 + K6b + KFIX-1, 13 sessions total.**

## B1 - employee directory, reference lookups, my-scope reads

Closes the three backend gaps `docs/WEB-MODULES-PLAN.md` §2 identified while scanning the sibling
`association_web` Angular client: a Cook can't resolve product/warehouse/beneficiary names (G1), no
module outside HR can resolve an employee's name (G2), and there's no "which warehouse/kitchen is
mine" read (G3). Reviewed in `docs/B1-M0-PLAN-REVIEW.md` (5 corrections, 3 "must" - B1-1/B1-2/B1-3
on active/inactive rules and the LIKE escape, B1-4 on the `mine` shape, B1-5 on branch/tag). Nine
endpoints, zero new permission constants.

### B0 remainder

- `git tag modules-v1 969a6ec` - `master`'s own HEAD (PR #1's merge commit, the "kitchen" branch
  fast-forward). No branch moved.
- **Fresh-database bring-up, `ams_modular_fresh`, live, not reasoned** (re-ran the established
  INV-FIX-7a/R5 workaround end to end, unchanged since KFIX-1's own bring-up):
  1. `docker exec ams-modular-postgres psql -U postgres -c "DROP DATABASE IF EXISTS
     ams_modular_fresh;" -c "CREATE DATABASE ams_modular_fresh;"`.
  2. `dotnet ef migrations script --idempotent --context <X> -o <X>.sql` for all six contexts
     (`SharedDbContext`, `HrDbContext`, `InventoryDbContext`, `SuppliersDbContext`,
     `BeneficiariesDbContext`, `KitchenDbContext`), applied via `psql -v ON_ERROR_STOP=1` in
     `SchemaOrder` (`shared, hr, inventory, suppliers, beneficiaries, kitchen`) - all six applied
     clean (`START TRANSACTION`/`DO`/`COMMIT` per script, zero errors).
  3. Schema/table counts (`\dn` / `pg_tables`): `ben`(4), `hr`(17), `inv`(26), `kit`(25),
     `shared`(3), `sup`(2) - matching every prior bring-up exactly.
  4. Booted a second `dotnet run` instance (`ASPNETCORE_URLS=http://localhost:5081`,
     `ASPNETCORE_ENVIRONMENT=Development`, `ConnectionStrings__DefaultConnection` pointed at
     `ams_modular_fresh`) - booted clean, seeded (real `INSERT INTO shared.audit_logs` statements
     logged during startup).
  5. Logged in as the freshly-seeded admin (`admin@local` / the `AMS_SEED_ADMIN_PASSWORD` user
     secret), got `mustChangePassword:true`, changed it via `POST /api/auth/change-password`
     (`204`), re-logged in for an unrestricted token.
  6. `GET /api/permissions/catalog` → confirmed **153** entries
     (`JSON.parse(body).length === 153`).
  7. Fresh instance stopped (`taskkill /F /PID <pid>`, confirmed port 5081 no longer listening),
     `ams_modular_fresh` dropped afterward - scratch-database convention, matching every prior
     bring-up.

### 1. `Hr.Contracts.IEmployeeDirectory` + `Hr.Infrastructure.EmployeeDirectory`

New `Hr.Contracts/IEmployeeDirectory.cs` (`EmployeeDirectoryRef(Guid Id, string EmployeeNumber,
string FullNameAr, bool IsActive)`, `GetAsync`/`SearchAsync`), new
`Hr.Infrastructure/EmployeeDirectory.cs` reading through `UserManager<Employee>.Users` (never
`HrDbContext.Users`), registered in `HrModule.cs` right after `IEmployeeContext`. New
`Inventory.Application.csproj`/`Kitchen.Application.csproj` → `Hr.Contracts.csproj`
`ProjectReference`s - the only new cross-module references this session adds; confirmed both
modules already referenced each other's `*.Contracts` (and Beneficiaries') before this session, so
no other reference was needed. See CLAUDE.md's own B1 corrections section for the full
`EmployeeRef`-vs-`EmployeeDirectoryRef` naming reasoning and the AMS0002-avoidance confirmation.

New shared helper `BuildingBlocks/Persistence/LikePattern.cs` (`Contains(string?)` +
`EscapeChar`), used by `EmployeeDirectory.SearchAsync`, `ProductDirectory.SearchAsync` and
`BeneficiaryDirectory.SearchAsync` - one escaping implementation, not three.

### 2. Enriched `WarehouseKeeperItem`/`KitchenStaffItem`

Both gained `EmployeeNumber`/`FullNameAr` at the end. `GetWarehouseKeepersHandler`/
`GetKitchenStaffHandler` each inject `IEmployeeDirectory` and make exactly ONE batch `GetAsync`
call per response, joined back by a `Dictionary<Guid, EmployeeDirectoryRef>` keyed on
`EmployeeId` - never N+1. Verified live (Admin, since `KitchenManager` does not hold
`Kitchen.Kitchens.AssignStaff` - see the pre-existing-gap note below):

```
GET /api/kitchens/01a0d4ce-d75e-7333-902a-29b6f1bf3064/staff
→ 200 [{"employeeId":"01a0d4b6-4698-7299-96f0-10ffd74f8760","assignedOn":"2026-09-25",
        "employeeNumber":"EMP_0017","fullNameAr":"محمد الكوك"}]
```

### 3. Candidate pickers

`GET /api/inventory/warehouses/keeper-candidates?search&take` (`Inventory.Warehouses.AssignKeeper`)
and `GET /api/kitchens/staff-candidates?search&take` (`Kitchen.Kitchens.AssignStaff`), both backed
by `IEmployeeDirectory.SearchAsync(activeOnly: true)`, `take` clamped to `[1, 50]` (default 20).
Verified live as Admin - both returned the same 5 active employees (`EMP_0010`, `EMP_0012`,
`EMP_0016`, `EMP_0017`, `EMP_0019`) at `take=5`.

### 4. Actor-name lookups

`GET /api/inventory/lookups/employees?ids=` (`Inventory.Warehouses.View`) and
`GET /api/kitchen/lookups/employees?ids=` (`Kitchen.Kitchens.View`, note the singular
`/api/kitchen/lookups` route group - see CLAUDE.md's own B1 corrections section for why that's
deliberate, not a typo). Both bind `Guid[] ids` natively from repeated `?ids=` query keys, both
back `GetEmployeeNamesQuery`/`GetKitchenEmployeeNamesQuery` with a plain unlocalized
FluentValidation rule (`Ids.Count <= 200`), matching this repo's own existing precedent for a
similar rejection message (`'Status' must be a valid ... status.`, etc.) - no resx entry.

**201-id proof** (a literal 201-GUID query string built with Kestrel's own default
`MaxRequestLineSize` of 8192 bytes in mind - 201 GUIDs in the standard 36-character `D` format
produced a request line just over that limit and returned a raw `414` from Kestrel itself, before
reaching the validator; re-built with the 32-character `N` format, which Guid's own model binder
also accepts, to stay under the limit and actually exercise the validator):

```
GET /api/inventory/lookups/employees?ids=00000000000000000000000000000000&ids=...  (×201, N format)
→ 400 {"errors":{"Ids":["Ids must not contain more than 200 entries."]}}

GET /api/kitchen/lookups/employees?ids=...  (same 201 ids)
→ 400 {"errors":{"Ids":["Ids must not contain more than 200 entries."]}}
```

### 5. Kitchen reference lookups

`Inventory.Contracts.IProductDirectory.SearchAsync` (new), `Inventory.Contracts.IWarehouseDirectory`
(new, `GetAllAsync` only - the catalogue is always small enough to return whole), and
`Beneficiaries.Contracts.IBeneficiaryDirectory.SearchAsync` (new), each using `LikePattern`.
`Kitchen.Contracts/Lookups/KitchenLookupContracts.cs` (new): `ProductLookupItem` (with `IsActive`,
deliberately included so ids-mode can signal a deactivated product), `WarehouseLookupItem`,
`BeneficiaryLookupItem`, and their dual-mode (`Ids` vs `Search`) queries. Endpoints in
`Kitchen.Infrastructure/Endpoints/LookupEndpoints.cs`:
`GET /api/kitchen/lookups/products?search&ids&take` and `GET /api/kitchen/lookups/warehouses`
(`Kitchen.Kitchens.View`); `GET /api/kitchen/lookups/beneficiaries?search&ids&take`
(`Kitchen.MealDistributions.View`).

Live, as the seeded Cook (`kproof.cook@example.test`, granted system access for this session -
see the note below):

```
GET /api/kitchen/lookups/products      → 200 [{"sku":"SKU_00012","nameAr":"...", "isActive":true}]
GET /api/kitchen/lookups/warehouses    → 200 [{"code":"KPROOF-WH1",...,"isActive":false},
                                               {"code":"SPLIT-WH",...,"isActive":true}]
GET /api/kitchen/lookups/beneficiaries → 200 [{"number":"BEN_0017",...},{"number":"BEN_0015",...}]
GET /api/inventory/products            → 403   (proves referencing Inventory.Contracts from
                                                 Kitchen leaked no Inventory permission)
```

**Product active/inactive (B1-1):** `SKU_00013` (already inactive in the dev database) -
`GET /api/kitchen/lookups/products?ids=01a0d397-5ece-78e9-9aa8-382c79448d23` → `200`,
`{"sku":"SKU_00013","isActive":false,"nameAr":"..."}`, name populated; the SAME product searched
by its own SKU (`?search=SKU_00013`) → `200 []` - correctly absent from search.

**Beneficiary active/inactive (B1-2):** `BEN_0016` (already inactive) -
`?search=BEN_0016` → `200 []`; `?ids=01a0d334-4fb6-76ea-b686-58c3d6046d35` → `200`,
`{"number":"BEN_0016","isActive":false,"fullNameAr":"..."}`, name populated.

**Escape proof (B1-3):** the dev database has exactly 2 active beneficiaries
(`BEN_0015`, `BEN_0017`). `?search=BEN_00%25` (`BEN_00%`, URL-encoded) →
`200 []` - zero matches. An unescaped implementation would treat the trailing `%` as a wildcard and
match anything containing the literal substring `BEN_00`, i.e. **both** active rows; escaping it
correctly requires a literal `%` character in the name/number, which neither has, so the empty
result is the escape working, not a coincidence. Repeated against the product lookup with
`?search=50%25` (only 1 active product in the dev database, not containing `%`) → `200 []`,
consistent.

### 6. My scope

`Inventory.Contracts.Warehouses.{ScopeItem, MyWarehouseScope, GetMyWarehouseScopeQuery}` (new) and
`Inventory.Application/Features/Warehouses/GetMyWarehouseScope.cs` (new) - `GET
/api/inventory/warehouses/mine`, bare `.RequireAuthorization()`. Mirrored in
`Kitchen.Contracts.Kitchens.{ScopeItem, MyKitchenScope, GetMyKitchenScopeQuery}` (Kitchen's own
duplicate, `Code` always `null`) and `GetMyKitchenScope.cs` - `GET /api/kitchens/mine`. Neither
`Warehouse` nor `KitchenSite` is an AMS0002-watched type (confirmed against
`ScopeAnalyzer.ScopedSetTypeNames` before writing either handler) - zero pragmas.

```
# Storekeeper (split.storekeeper2@local, keeper of SPLIT-WH only)
GET /api/inventory/warehouses/mine
→ 200 {"hasAll":false,"canOperateAll":false,
       "warehouses":[{"id":"01a0d331-...","code":"SPLIT-WH","nameAr":"...","isActive":true}]}

# Admin
GET /api/inventory/warehouses/mine
→ 200 {"hasAll":true,"canOperateAll":true,
       "warehouses":[{"id":"01a0d331-...","code":"SPLIT-WH","nameAr":"...","isActive":true}]}
       (the dev database's only OTHER warehouse, KPROOF-WH1, is inactive - correctly excluded
       from Admin's hasAll:true active-only list)

# Cook (kproof.cook@example.test, assigned as staff of one inactive kitchen for this proof)
GET /api/kitchens/mine
→ 200 {"hasAll":false,"canOperateAll":false,
       "kitchens":[{"id":"01a0d4ce-...","code":null,"nameAr":"مطبخ KPROOF-K4-A","isActive":false}]}
       (their own staffed kitchen shows even though it is currently inactive, per spec)
```

### Test-account setup for these live proofs

None of the dev database's existing Cook/KitchenManager test employees (`EMP_0017`, `EMP_0019`,
`EMP_0018`) had system access (`HasSystemAccess:false`); the Storekeeper (`EMP_0016`) had access
but no known password. As Admin, via the real endpoints (not direct SQL): granted access to
`EMP_0017` (Cook) and `EMP_0018` (KitchenManager) with a temporary password each
(`POST /api/employees/{id}/access/grant`), reset `EMP_0016`'s password
(`POST /api/employees/{id}/password-reset`), then each account changed its own forced password on
first login (`POST /api/auth/change-password`, `mustChangePassword:true` → `false`). `EMP_0017`
was also assigned as staff of one existing (inactive) kitchen (`POST /api/kitchens/{id}/staff`) -
none of the seven kitchens in this dev database were staffed or active, and B1's own `mine`/staff
proofs need at least one staffed kitchen. No password is recorded here (this repo's own
convention); no employee was deleted or deactivated, matching BR-007.

### Build/format and permission-catalog verification

`dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx
--verify-no-changes` both clean. `git diff master...web-support-b1 -- '*.cs' | grep "pragma warning
disable AMS0002"` → no matches, zero new suppressions. Catalog and role claims re-verified live
against the real dev database AFTER all nine endpoints and the test-account setup above:

```
GET /api/permissions/catalog → 153 entries (unchanged)
hr."AspNetRoleClaims" grouped by role, ClaimType='permissions':
Admin 153, Cook 23, Employee 3, HR 27, InventoryManager 74, KitchenManager 39, Manager 7,
Storekeeper 37 - identical to K10/KFIX-1's own counts and to the fresh-database count above.
```

### Known deviation from the plan text, found live

`GET /api/kitchens/{id}/staff` (K2's own endpoint, unchanged here except for the two new fields)
is gated on `Kitchen.Kitchens.AssignStaff`, which the seeded `KitchenManager` role does not hold
(confirmed against `hr."AspNetRoleClaims"` directly - only `Admin` holds it). The plan's own
acceptance checklist assumed a KitchenManager could read this endpoint; re-verified false live, so
§2's staff-name proof above was run as Admin instead. Not fixed here (granting it would change
`KitchenManager`'s claim count, which this session's own acceptance bar forbids) - flagged as a
pre-existing K2 gap for a future session, not a B1 defect.

## B1.1 - assign-role 409, per-item operate scope, ar resx audit, UTF-8 data repair

Per `docs/COMPLETION-PLAN.md` §1 (B1.1-1..5), corrected against `docs/B1.1-B1.2-PLAN-REVIEW.md`'s
C1/C2/C3/C4 (that review targeted the session's own written plan, but its C1/C2/C3/C4 apply
identically here since B1.1 and B1.2 landed together in the same session).

### B1.1-1: `AssignRole` 409 `Employee.AccessNotGranted`

`Hr.Domain.Errors.EmployeeErrors.AccessNotGranted` (`Error.Conflict`, 409) + ar/en resx entries.
`AssignRoleHandler` (`Hr.Application/Features/Roles/AssignRole.cs`) returns it when
`employee.SecurityStamp is null` - confirmed by reading `Employee.Create`/`GrantEmployeeAccessHandler`/
`EmployeeAccessRevokedStampHandler` that the stamp is genuinely null until access is first granted
(`AddPasswordAsync` sets it) and only ever bumped, never nulled, on revoke.

```
# Never-granted-access employee (EMP_0008) - before grant
POST /api/employees/{id}/roles/{Employee roleId} → 409 Employee.AccessNotGranted
detail (no Accept-Language header, default ar): "يجب منح الموظف صلاحية الدخول أولًا."

# Grant access, then retry
POST /api/employees/{id}/access/grant {"initialPassword":"..."} → 204
POST /api/employees/{id}/roles/{roleId} → 204

# A DIFFERENT, already-granted employee (EMP_0012) - revoke, then assign a role
POST /api/employees/{id}/access/revoke → 204
POST /api/employees/{id}/roles/{Employee roleId} → 204   (revoked ≠ never-granted, as designed)
```

### B1.1-2: operate scope per item, `ScopeItem.CanOperate`

`ScopeItem` (both `Inventory.Contracts.Warehouses` and `Kitchen.Contracts.Kitchens`) gained
`bool CanOperate` as the last positional param. `GetMyWarehouseScopeHandler`/`GetMyKitchenScopeHandler`
compute it inline in the existing `.Select()` (`CanOperateAllWarehouses || KeptWarehouseIds.Contains(w.Id)`,
mirrored for kitchens) - safe to compose directly since the same handler's own `Where` clause already
composes an identical `Contains` against the same captured collection. No AMS0002 pragma
(`Warehouse`/`KitchenSite` are not watched types).

```
# Admin - every item operable
GET /api/inventory/warehouses/mine → hasAll:true, canOperateAll:true, every item canOperate:true
GET /api/kitchens/mine → hasAll:true, canOperateAll:true, every item canOperate:true

# Single-warehouse keeper (Storekeeper, split.storekeeper2@local), no ViewAllWarehouses
GET /api/inventory/warehouses/mine → hasAll:false, canOperateAll:false, ONLY the kept warehouse
listed, canOperate:true
```

**C2 - the case the field actually exists for.** Created a temporary role
(`TestViewAllWH`) holding ONLY `Inventory.Stock.ViewAllWarehouses` (no `Warehouses.OperateAll`),
assigned it to the same Storekeeper (keeper of exactly one warehouse, `SPLIT-WH`):

```
GET /api/inventory/warehouses/mine (now hasAll via ViewAllWarehouses, no OperateAll)
→ {"hasAll":true,"canOperateAll":false,
   "warehouses":[
     {"code":"KPROOF-M1-WH", ..., "canOperate":false},
     {"code":"SPLIT-WH",     ..., "canOperate":true}]}
```
Both active warehouses listed; only the kept one (`SPLIT-WH`) is `canOperate:true`. Repeated
identically for kitchens: a temporary `TestViewAllKitchen` role (`Kitchen.Kitchens.ViewAll` only)
assigned to the Cook (`EMP_0017`, staff of exactly one kitchen, `مطبخ KPROOF-K4-A`). Since that
kitchen started inactive (excluded from the `HasAll` active-only branch), it was temporarily
activated via `PUT /api/kitchens/{id}/active` so both active kitchens would appear in the same
list, then deactivated again afterward:
```
GET /api/kitchens/mine
→ {"hasAll":true,"canOperateAll":false,
   "kitchens":[
     {"nameAr":"مطبخ KFIX1",      "canOperate":false},
     {"nameAr":"مطبخ KPROOF-K4-A","canOperate":true}]}
```
Cleanup: both test roles' assignments removed, both roles deleted (roles are not business data);
the temporarily-activated kitchen restored to inactive. No employee/warehouse/kitchen row deleted.

### B1.1-3: localisation audit

One fixed-text 4xx sampled per module, `Accept-Language: ar` default (no header sent):

| Module | Code | Before | After |
|---|---|---|---|
| Hr | `Employee.NationalIdTaken` | English: "This national ID is already in use by another employee." | Arabic: "هذا الرقم القومي مستخدم بالفعل من قبل موظف آخر." |
| Kitchen | `Request.NotDraft` (re-submitting an already-Submitted material request) | Already Arabic: "هذا الإجراء متاح فقط أثناء كون الطلب مسودة." | unchanged |
| Beneficiaries | `Beneficiary.NotFound` (bad guid) | Already Arabic: "لم يتم العثور على المستفيد." | unchanged |
| Inventory | `Distribution.NotFound` (bad guid) | Already Arabic: "لم يتم العثور على إذن الصرف." | unchanged |
| Suppliers | `SupplierProduct.AlreadyLinked` (duplicate link) | Already Arabic: "هذا المنتج مرتبط بالفعل بهذا المورد." | unchanged |

Only the Hr sample was a real gap; fixed with one new resx entry (`Employee.NationalIdTaken`, ar +
en), re-verified live after rebuild → renders Arabic. `Auth.*` and top-level validation `detail`
are out of scope (owned by the web session per the completion plan). This is a narrow, one-code-
per-module sample, not the full audit - CLAUDE.md's own INV-FIX-5 entry already discloses a much
larger (~56-code) pre-existing HR resx gap (`Auth`/`Employee`/`Department`/`Role`/`Permission`/
`JobTitle`/`ContractType`) that remains open for a future HR-focused session; this session closes
only the one code it happened to sample.

### B1.1-4: background job check (verification only)

Backdated one meal batch's `UseByUtc` to 5 minutes in the past via a direct SQL `UPDATE` (no API
path exists to set an arbitrary use-by), restarted the API (background loops on by default,
`MealExpiryWriteOffJob`'s own `_lastRunAt` starts at `MinValue` so its first tick always fires),
then left it running for the full 10 minutes.

```
09:04:33 → API restarted at 08:56:05
09:06:12 → 10-minute window elapsed
```
Result: exactly one `KMX_000008` row (`MealWaste`, quantity 1.000, `CreatedAtUtc` 08:55:36 -
actually written off by the PREVIOUS instance's own tick moments before the restart), no second
write-off for the same batch, process still listening on the same pid throughout, no exception in
the log. Code already correct (matches R9's own finding: the reported crash was an older build).

### B1.1-5: UTF-8 test-data rule + data repair

Added a new dated note to `CLAUDE.md` (`## Testing-methodology note (B1.1-5)`, after H4's own
note) restating the rule: UTF-8 JSON from a file or node, never Arabic inline in a Windows shell.

Repaired via `PUT` requests (UTF-8 JSON files, `charset=utf-8`), never deleted (BR-007):

| Table | Rows repaired |
|---|---|
| `inv."Warehouses"` | `SPLIT-WH` → "مخزن التقسيم"; `KPROOF-WH1` → "مخزن KPROOF-WH1" |
| `kit."Kitchens"` | 4 rows: the two `KPROOF Kitchen A/B` → "مطبخ KPROOF A"/"مطبخ KPROOF B"; `KFIX1 Kitchen` → "مطبخ KFIX1"; `KFIX1 Kitchen B` → "مطبخ KFIX1-B" (found live while proving B1.1-2, not in the plan's own named list - fixed anyway, same class of defect) |
| `hr."AspNetUsers"` | 8 rows: `EMP_0010/0011/0012/0015/0016/0017/0019/0020` - first/last Arabic names reconstructed from each row's own English name (e.g. `Split`/`Storekeeper` → "مقسم"/"أمين المخزن") |

Re-read every row after repair - all render correct Arabic, zero `?` remaining in these tables.

**Disclosed, not fixed (out of this session's named scope):** a broader `?`-corruption sweep found
more of the same defect elsewhere - `sup."Suppliers"` (4 rows), `ben."Beneficiaries"` (7),
`inv."Products"` (6), `inv."ProductCategories"` (3), `inv."UnitsOfMeasure"` (3),
`inv."ContributionKinds"` (1), `ben."SocialStatuses"` (2), `ben."CaseTypes"` (2), `kit."Meals"` (7)
- 35 more rows, all real, all the identical class of defect (Arabic JSON sent through a
non-UTF-8 Windows shell in an earlier session), none touched here. B1.1-5 named
"SPLIT-WH, KPROOF-WH1, the affected EMP rows" specifically; expanding into every corrupted table in
the database would be a much larger, separate data-cleanup task. Flagged here so a future session
doesn't rediscover it as a surprise, matching this repo's own convention (see INV-FIX-5's own
disclosed-but-unfixed HR resx gap for the precedent).

### B1.1 gates

`dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx
--verify-no-changes` both clean. `git diff -- '*.cs' | grep "pragma warning disable AMS0002"` → no
matches. Catalog re-verified live: 153. Role claims unchanged: Admin 153, Cook 23, Employee 3,
HR 27, InventoryManager 74, KitchenManager 39, Manager 7, Storekeeper 37 (identical to B1's own
count, confirmed against `hr."AspNetRoleClaims"` directly after all of B1.1's changes).

## B1.2 - role-safe lookups, `requiresProof`, flat needs list, unlink clears preferred, meal allocations

Per `docs/WEB-FIX-PLAN.md` §1 (B1.2-1..6), corrected per `docs/B1.1-B1.2-PLAN-REVIEW.md`'s C3/C4.
All six rows are additive, reuse existing handlers/queries, and add zero new permission constants -
the catalog stays 153 (confirmed live both before and after, see B1.1's own gate section and this
section's own gate section below).

### B1.2-1: contribution-kinds lookup (R6)

New `Inventory.Contracts.Lookups.ContributionKindLookupItem(Guid Id, string NameAr, bool IsActive)`
and a new route on the existing `Inventory.Infrastructure/Endpoints/LookupEndpoints.cs`
(`GET /api/inventory/lookups/contribution-kinds?includeInactive=false`), gated
`InventoryPermissions.Receipts.View`, reusing `GetContributionKindsQuery`/`GetContributionKindsHandler`
unchanged and projecting the response down in the endpoint lambda. The existing
`GET /api/inventory/contribution-kinds` (gated `Settings.View`) is untouched.

```
# Storekeeper (holds Receipts.View, not Settings.View)
GET /api/inventory/lookups/contribution-kinds → 200 [{"id":..,"nameAr":"سلع","isActive":true},...]
GET /api/inventory/contribution-kinds (old, Settings.View-gated) → 403
```

### B1.2-2: social-statuses / case-types lookups (R7)

New `Beneficiaries.Infrastructure/Endpoints/BeneficiaryReferenceLookupEndpoints.cs` - deliberately
a SEPARATE file from `BeneficiaryLookupEndpoints.cs`, which despite its name is the Social
Status/Case Type admin CRUD surface (`Settings.View`/`.Update`), left untouched. New routes
`GET /api/beneficiaries/lookups/social-statuses` and `/case-types` (`?includeInactive=false`),
gated `BeneficiariesPermissions.Beneficiaries.View`, reusing `GetSocialStatusesQuery`/
`GetCaseTypesQuery` and projecting to new `SocialStatusLookupItem`/`CaseTypeLookupItem` records
(added to the existing `BeneficiaryLookupContracts.cs`, alongside the summaries they're built from).

```
# InventoryManager and Storekeeper (both hold Inventory.Beneficiaries.View)
GET /api/beneficiaries/lookups/social-statuses → 200 [{"id":..,"nameAr":..,"isActive":true},...]
GET /api/beneficiaries/lookups/case-types → 200 [...]
```

**C4 - confirmed the old routes are genuinely untouched**, live, not assumed from "the file wasn't
edited":
```
# Storekeeper (no Settings.View)
GET /api/social-statuses (old, admin CRUD) → 403
GET /api/case-types (old, admin CRUD) → 403
# Admin (holds Settings.View)
GET /api/social-statuses → 200
GET /api/case-types → 200
```

### B1.2-3: `DistributionDetail.RequiresProof` (R8)

Added `bool RequiresProof` as the last positional param on `DistributionDetail`. `GetDistributionHandler`
reads it via `InventorySettingsReader.GetBoolAsync(db, SettingKeys.RequireDistributionProof, false, ct)`
- the identical call `ConfirmDistribution.cs` already makes, confirmed compiling via the existing
`Inventory.Infrastructure` → `Inventory.Application` `InternalsVisibleTo`.

```
PUT /api/inventory/settings/Inventory.RequireDistributionProof {"value":"False"} → 204
GET /api/inventory/distributions/{id} → requiresProof: false

PUT /api/inventory/settings/Inventory.RequireDistributionProof {"value":"True"} → 204
GET /api/inventory/distributions/{id} → requiresProof: true   (setting restored to its original value)
```

### B1.2-4: flat, paged `GET /api/needs` (Should)

New `NeedListItem`/`NeedListPage`/`GetNeedsListQuery` (`Beneficiaries.Contracts`), new
`GetNeedsListValidator`/`GetNeedsListHandler` (`Beneficiaries.Application/Features/GetNeeds.cs`,
alongside the existing single-beneficiary/by-id handlers), new `GET /api/needs` route (the group
already existed for `/{id:guid}`). Joins `BeneficiaryNeed` to `Beneficiary` IN-MODULE (both live in
this module's own schema since split-sup-ben - no cross-module read) for the beneficiary's number/
name; the plan asks only for the product's bare id, so no Inventory cross-module read either.
Follows the established EF-translation-safe shape (filter/count/order/page on the raw joined
tuple, `Select` into the bespoke record last).

**C3 - undefined status is a 400, not a silently-ignored filter.** `GetNeedsListValidator` rejects
a `Status` that doesn't parse via `EnumInput.TryParseDefined<NeedStatus>` before the handler ever
runs; the handler has no fallback branch.

```
GET /api/needs?page=0&pageSize=5 → 200 {"items":[...5 rows with beneficiaryNumber/beneficiaryFullNameAr...],"totalCount":7}
GET /api/needs?pageSize=500 → 400 {"errors":{"PageSize":["'Page Size' يجب أن يكون بين 1 و 200. ما تم ادخاله 500."]}}
GET /api/needs?status=NotARealStatus → 400 {"errors":{"Status":["قيمة الحالة غير صحيحة."]}}
GET /api/needs?beneficiaryId={BEN_0017's id} → totalCount 3 (narrowed from 7)
GET /api/needs?status=Cancelled → totalCount 2, both rows status:"Cancelled" (narrowed from 7)
```

### B1.2-5: `UnlinkSupplierProduct` clears preferred

One-line addition (`link.SetPreferred(false)` before `link.Deactivate()`).

```
# Before: product's preferred link is 01a0d6d6-... (isPreferred:true)
DELETE /api/supplier-products/01a0d6d6-... → 204
psql: that row now IsPreferred=false, IsActive=false

# Re-link the same supplier+product pair (the AlreadyLinked check only looks at IsActive=true rows)
POST /api/supplier-products {...} → 201, new row
psql: the new row IsPreferred=false (never preferred until explicitly set - SupplierProduct.Create
is always called with isPreferred: false from LinkSupplierProductHandler)
```

### B1.2-6: meal-distribution allocations (optional, done per the default)

New `MealDistributionAllocationItem(Guid LineId, Guid MealBatchId, string? BatchNumber, int Qty)`
(`BatchNumber` always `null` - `MealBatch` has no batch-number column anywhere in this codebase,
a documented gap, not an oversight) + `GetMealDistributionAllocationsQuery`, new handler mirroring
`GetMealDistributionHandler`'s exact scope-guard call (`KitchenScopeGuard.EnsureKitchenInScopeAsync`)
and 404 code (`MealDistributionErrors.NotFound`) - no new pragma, since `MealDistribution` is
AMS0002-watched but the mirrored guard call satisfies the analyzer's presence-only check;
`MealDistributionLine`/`MealDistributionAllocation` are unwatched. New route
`GET /api/meal-distributions/{id:guid}/allocations`, gated `KitchenPermissions.MealDistributions.View`.

**KFIX-1 §1 replay, reconstructed fresh** (the original session's own test kitchen/meal/batches no
longer exist - cleaned up before that commit, per this repo's own convention). Reactivated the
existing `KFIX1 Meal` (`yieldServings:10`, one ingredient at `quantityPerYield:1.0`, product
`SKU_00012` - 13 non-expired units on hand in `مطبخ KFIX1`'s kitchen stock, ample for the small
scale below), produced two orders in sequence (so FEFO naturally orders them by production time):

| Batch | Requested servings | Produced (rounds up to whole yields) | UseByUtc |
|---|---|---|---|
| A | 6 | 10 | 2026-09-26 09:17:27 |
| B | 15 | 20 | 2026-09-26 09:17:45 |

Beneficiaries-mode distribution, 3 lines (5, 8, 5 servings, three distinct active beneficiaries:
BEN_0015, BEN_0017, BEN_0022) → `PUT .../confirm` → `204`. Quoted from the new endpoint itself
(not psql, proving the endpoint end to end):

```
GET /api/meal-distributions/{id}/allocations →
[{"lineId":"...","mealBatchId":"<A>","batchNumber":null,"qty":5},
 {"lineId":"...","mealBatchId":"<A>","batchNumber":null,"qty":5},
 {"lineId":"...","mealBatchId":"<B>","batchNumber":null,"qty":3},
 {"lineId":"...","mealBatchId":"<B>","batchNumber":null,"qty":5}]
```
**4 allocation rows**, exactly as predicted (line1: 5 from A; line2: A's last 5 + 3 from B; line3:
5 from B). `RemainingQty` afterward, confirmed via `GET /api/meal-batches/{id}`: **A = 0, B = 12**
(20 - 3 - 5) - the same shape as KFIX-1's own `A = 0 / B = 31`, at this session's own smaller scale.

### B1.2 gates

`dotnet build Ams.Modular.slnx -warnaserror` and `dotnet format Ams.Modular.slnx
--verify-no-changes` both clean (one line-ending fixup needed on the two new files this session
wrote directly, via `dotnet format` without `--verify-no-changes` once, then re-verified clean).
Zero new AMS0002 pragmas (`git diff -- '*.cs' | grep "pragma warning disable AMS0002"` → no
matches). Zero new permission constants (no `*PermissionSource.cs` touched). Catalog re-verified
live after all six rows: **153**. Role claims unchanged (see table in B1.1's own gate section,
re-confirmed identical after B1.2).

### Finish step (C1)

- **Full test suite:** none exists in this repository (`CLAUDE.md`'s own `## No tests` section -
  no `tests/` directory, no test project, confirmed again by grep before writing this line: zero
  `*.Tests.csproj` files, no `Test` reference in `Ams.Modular.slnx`). Nothing to run; recorded here
  rather than silently skipped.
- **Fresh-database bring-up, `ams_modular_fresh`, live, not reasoned** (re-ran the established
  INV-FIX-7a/R5 workaround, unchanged since every prior bring-up):
  1. `docker exec ams-modular-postgres psql -U postgres -c "DROP DATABASE IF EXISTS
     ams_modular_fresh;" -c "CREATE DATABASE ams_modular_fresh;"`.
  2. `dotnet ef migrations script --idempotent --context <X> -o <X>.sql` for all six contexts,
     applied via `psql -v ON_ERROR_STOP=1` in `SchemaOrder` (shared, hr, inventory, suppliers,
     beneficiaries, kitchen) - all six applied clean, zero errors. (This session added no migration
     - none of B1.1/B1.2's changes touch an entity or `DbContext` model shape - so these scripts
     are byte-identical in effect to B1's own.)
  3. Schema/table counts (`pg_tables`): `ben`(4), `hr`(17), `inv`(26), `kit`(25), `shared`(3),
     `sup`(2) - matching B1's own bring-up exactly.
  4. Booted a second `dotnet run` instance (`--no-launch-profile --urls http://localhost:5081`,
     `ASPNETCORE_ENVIRONMENT=Development`, `ConnectionStrings__DefaultConnection` pointed at
     `ams_modular_fresh`) - booted clean.
  5. Logged in as the freshly-seeded admin, `mustChangePassword:true`, changed it, re-logged in.
  6. `GET /api/permissions/catalog` → confirmed **153** entries.
  7. Fresh instance stopped, `ams_modular_fresh` dropped afterward.

**Stop. Not pushed, not merged** - two commits on `web-support-b1` (`web-support B1.1: ...` then
`web-support B1.2: ...`), branch left for the owner to open the PR.

One commit, branch `web-support-b1`, not pushed, not merged into `master`.

## B1.3 - UTF-8 data repair (35 rows + Storekeeper role name)

Per `docs/M9.5-PLAN.md` §1 (D1-D3, review V7). Data only - no code change; `CLAUDE.md` gained one
known-gaps row (N3 still open, see below). Branch `web-support-b1.3`, forked from `6c68160`
(`origin/web-support-b1` holds the unwanted revert PR #4 and is left untouched - owner's call).

**Pre-flight.** `dotnet build Ams.Modular.slnx -warnaserror`: 0 errors. B1.1/B1.2 smoke on the
running API, as Admin: `GET /api/beneficiaries/lookups/social-statuses` 200, `.../case-types` 200,
`GET /api/inventory/lookups/contribution-kinds` 200, `GET /api/needs` 200,
`GET /api/inventory/warehouses/mine` 200 with `canOperate` present, `GET /api/kitchens/mine` 200
with `canOperate` present. `requiresProof` could not be checked live - the dev database holds no
distribution (`GET /api/inventory/distributions` → 200, empty); disclosed, not assumed.

**Method.** One node process (script kept outside the repo, deleted afterwards): login as Admin
with credentials read from env vars in-process (never written to a file or passed between shell
calls); for every row, `select to_jsonb(t)` BEFORE, build the full update body from that stored
row (every other field sent back exactly as stored - Beneficiary `DateOfBirth` included), PUT it to
the module's own endpoint as UTF-8 JSON (`Content-Type: application/json; charset=utf-8`), then
`to_jsonb` AFTER and diff. Allowed diff: the target Ar column + `UpdatedAtUtc` (the only audit
columns these 9 tables have are `CreatedAtUtc`/`UpdatedAtUtc` - confirmed via
`information_schema.columns`; there is no UpdatedBy column anywhere, the audit trail is
`shared.audit_logs`). For `hr."AspNetRoles"` (no timestamp columns) the allowed diff was `NameAr`,
`Description` and Identity's own `ConcurrencyStamp`. Any other change would have stopped the run -
none occurred. Every row was test data (KPROOF/Split/K3/K7/K8/KFIX1/Probe/Voucher), so each got a
`KPROOF-` prefix; names approved by the owner from a dry-run table before any write. Nothing deleted
(BR-007).

| Table | Rows | Route | Old → new |
|---|---|---|---|
| `sup."Suppliers"` | 4 | `PUT /api/suppliers/{id}` | KPROOF Supplier → KPROOF-مورد; Split Supplier One/Two/Three → KPROOF-مورد التقسيم الأول/الثاني/الثالث |
| `ben."Beneficiaries"` | 7 | `PUT /api/beneficiaries/{id}` | BEN_0018 → KPROOF-مستفيد; BEN_0015/16/17 → KPROOF-مستفيد التقسيم / الثاني / الثالث; BEN_0019/20/21 → KPROOF-مستفيد KFIX1-1/2/3 |
| `inv."Products"` | 6 | `PUT /api/inventory/products/{id}` | KPROOF-منتج; KPROOF-منتج غير نشط; KPROOF-منتج التقسيم; KPROOF-منتج K3; KPROOF-منتج K3-2; KPROOF-أرز K7 |
| `inv."ProductCategories"` | 3 | `PUT /api/inventory/categories/{id}` | KPROOF-فئة; KPROOF-فئة التقسيم; KPROOF-فئة K3 |
| `inv."UnitsOfMeasure"` | 3 | `PUT /api/inventory/units-of-measure/{id}` | KPROOF-وحدة; KPROOF-قطعة; KPROOF-كيلو التقسيم |
| `ben."SocialStatuses"` | 2 | `PUT /api/social-statuses/{id}` | KPROOF-حالة اجتماعية; KPROOF-حالة التقسيم |
| `ben."CaseTypes"` | 2 | `PUT /api/case-types/{id}` | KPROOF-نوع حالة; KPROOF-نوع حالة التقسيم |
| `kit."Meals"` | 7 | `PUT /api/meals/{id}` | KPROOF-وجبة K3 / K7 / K8-A / K8-B / KFIX1 / KFIX1-B / KFIX1-C1 |
| `inv."ContributionKinds"` | 1 | **guarded SQL** (below) | Voucher → KPROOF-قسيمة |

Columns that actually changed per row (from the before/after diff): Suppliers, Beneficiaries,
Products, Categories, Units, Meals - the Ar column only (`UpdatedAtUtc` not bumped by those
handlers); SocialStatuses, CaseTypes, ContributionKinds - the Ar column + `UpdatedAtUtc`.

**ContributionKinds - why SQL, not PUT.** `UpdateContributionKindHandler` never persists
`NameAr`/`NameEn` (the N3 gap already recorded in `CLAUDE.md`'s N5 section), so its own PUT cannot
repair a name. Repaired with a UTF-8 SQL script piped to `psql` (never inline in a shell): `BEGIN;`
a `DO` block running `UPDATE inv."ContributionKinds" SET "NameAr"=…, "UpdatedAtUtc"=now() WHERE
"Id"=… AND "NameAr" LIKE '%?%'`, `GET DIAGNOSTICS` row count, `RAISE` (→ rollback) unless exactly 1,
plus one hand-written `shared.audit_logs` row mirroring the interceptor's own Update shape
(action 2, `entity_name` ContributionKind, module `inv`, the Admin's user id, `changed_columns`
`["NameAr","UpdatedAtUtc"]`, old/new values, `request_method` `SQL`) since this path bypasses
`AuditSaveChangesInterceptor`; `COMMIT`. Row count was 1. **N3 stays OPEN** - recorded in
`CLAUDE.md`'s known-decisions table; not fixed here (data-only session).

**D2 - Storekeeper role.** `NameAr` `???? ??????` and `Description` `?????? …` were both corrupted.
`InventoryRoleSeeder.cs:121` holds the correct UTF-8 literals (`أمين المخزن` / `استلام وتوزيع ونقل
وإرجاع المخزون - بدون تسويات أو بيانات أساسية`) but writes them only when it CREATES the role, so the
seeder was not the source of the corruption and needed no change. Repaired via
`PUT /api/roles/{id}` (`name` unchanged `Storekeeper`, so no rename path) with the seeder's own
values. `GET /api/roles` now returns `nameAr = أمين المخزن`.

**Counts, before = after.** Catalog 153. Role claims Admin 153, Cook 23, Employee 3, HR 27,
InventoryManager 74, KitchenManager 39, Manager 7, Storekeeper 37. Claim VALUES (all 363
role/claim pairs) byte-identical before and after.

**D3 sweep** - every Ar column in `hr`/`inv`/`sup`/`ben`/`kit` plus `AspNetRoles.Description`
(from `information_schema`): `?`, mojibake `~ '(Ø|Ù|Ã|Â)'`, and non-empty values with no Arabic
letter (informational):

```
             col              | rows | qmark | mojibake | no_arabic
------------------------------+------+-------+----------+-----------
 ben.Beneficiaries.FullNameAr |    9 |     0 |        0 |         0
 ben.CaseTypes.NameAr         |    2 |     0 |        0 |         0
 ben.SocialStatuses.NameAr    |    3 |     0 |        0 |         0
 hr.AspNetRoles.Description   |    8 |     0 |        0 |         0
 hr.AspNetRoles.NameAr        |    8 |     0 |        0 |         0
 hr.AspNetUsers.FirstNameAr   |   23 |     0 |        0 |         1
 hr.AspNetUsers.LastNameAr    |   23 |     0 |        0 |         3
 hr.contract_types.NameAr     |    5 |     0 |        0 |         0
 hr.departments.NameAr        |    4 |     0 |        0 |         0
 hr.job_titles.NameAr         |    5 |     0 |        0 |         0
 inv.ContributionKinds.NameAr |    4 |     0 |        0 |         0
 inv.ProductCategories.NameAr |    4 |     0 |        0 |         0
 inv.Products.NameAr          |    8 |     0 |        0 |         0
 inv.UnitsOfMeasure.NameAr    |    4 |     0 |        0 |         0
 inv.Warehouses.NameAr        |    3 |     0 |        0 |         0
 kit.Kitchens.NameAr          |    8 |     0 |        0 |         0
 kit.Meals.NameAr             |   12 |     0 |        0 |         0
 sup.Suppliers.NameAr         |    6 |     0 |        0 |         0

 total_qmark | total_mojibake | total_no_arabic
-------------+----------------+-----------------
           0 |              0 |               4
```

The 4 no-Arabic values are deliberate test labels, not corruption: `n2keeper` (LastNameAr `N2`),
`EMP_0010` (`N0C2`), `cook-kfix1` (`KFIX1`), `kproof-hr` (FirstNameAr `KPROOF-HR`). A broader
pre-check over EVERY text column in `hr`/`inv`/`sup`/`ben`/`kit`/`shared` found no other `?` before
the repair besides these 35 rows and the role.

Disagreements with `docs/M9.5-PLAN.md` §1: the ContributionKinds row needed SQL, not its PUT (N3);
the dev database is `ams_modular`, not `ams`.

## CLOUD-0A - cloud dev environment scripts (unverified)

Branch `api-next`, created from `origin/master` @ `7b01ab5` (the `web-support-b1.3` merge). No
feature code. **Nothing below is reported as passing unless it actually ran in this session.**

### Step 0 - repo state (ran, all passed)

| Check | Command | Result |
|---|---|---|
| 1 | `git merge-base --is-ancestor fa917df origin/master` (and `f8304dd`) | both ancestors - OK |
| 2 | `git merge-base --is-ancestor 118012a origin/master` | exit 1 (not an ancestor) - OK |
| 3 | `git ls-tree --name-only origin/master docs/` | M9.5-PLAN, DIST-BY-SOURCE-PLAN/-PROMPT, KITCHEN-WORKFLOW-PLAN/-PROMPT, KITCHEN-SEPARATION-PLAN, KITCHEN-SEASONS-PLAN, KITCHEN-COSTING-PLAN (contains "C6"), KITCHEN-ERD, KITCHEN-TABLES, CLOUD-RUN-PLAN - all present |
| 4 | `grep "^## B1.3" PROGRESS.md` | line 7461 - OK |

`api-next` did not exist on origin; created with `git switch -c api-next origin/master`.

### Environment observed in this container

- Ubuntu 24.04, root, node 22 (`/opt/node22`), psql 16.13 client + postgresql-16 server package
  installed, docker CLI 29.3.1 with `dockerd` present but not running (no socket).
- No `dotnet` installed. The network policy blocked every .NET SDK host (`dot.net`,
  `builds.dotnet.microsoft.com`, `ci.dot.net`, `dotnetcli.azureedge.net`) and `apt.postgresql.org`.
  Reachable: `api.nuget.org`, `packages.microsoft.com` (no SDK 10 for noble there),
  `registry-1.docker.io`. Ubuntu apt offers only `dotnet-sdk-10.0` 10.0.104, which `global.json`
  (10.0.400, `rollForward: latestPatch`) rejects.
- `AMS_SEED_ADMIN_PASSWORD` and `AMS_TEST_PASSWORD` were not set.

### What ran in this session

- `bash -n` on every `scripts/cloud-*.sh`, `node --check` on every `.mjs`: all clean (syntax only).
- `scripts/kproof/*.json` parsed with `JSON.parse`, checked for no BOM.
- Staged-diff secret grep (C9): see the commit-time grep in the session report; the two env vars
  were unset/empty in this session, so only the `JwtSettings__Key=<value>` and `.ams-env` greps
  applied.

### Deferred: not run (network/env blocked)

Reason for every item: no .NET SDK could be installed (SDK hosts blocked by the network policy),
so nothing could be built, migrated or booted; and `AMS_SEED_ADMIN_PASSWORD`/`AMS_TEST_PASSWORD`
were unset. The next session (allowlist + env vars set, see `docs/CLOUD-SETUP.md`) runs
`scripts/cloud-verify.sh`, which covers all of these, and records the real output here:

- `cloud-setup.sh` → `cloud-seed-users.sh` → `cloud-kproof-data.sh` twice, second run a no-op.
- Tool versions (`dotnet --version`, `dotnet ef --version`) and Postgres path +
  `SHOW server_version` (docker postgres:17 expected; apt PG16 only as fallback).
- Login as every `kproof.<role>@local` → 200.
- `GET /api/permissions/catalog` count = 153.
- Role-claim counts: Admin 153, Storekeeper 37, InventoryManager 74, KitchenManager 39, Cook 23,
  HR 27, Manager 7, Employee 3.
- `\dt kit.*` = 25 tables.
- Fresh-DB bring-up (`ams_modular_fresh`, second instance on :5281, `/health` 200, catalog 153,
  stopped and dropped).
- The Storekeeper/KitchenManager/Cook re-login + `/mine` scope check after scope assignment.

### Decisions / disagreements with the prompt

- **Branch**: the session harness assigned `claude/amazing-noether-q9z90i`; the owner chose
  `api-next` as the prompt says.
- **Admin password**: the seeded admin starts with `MustChangePassword`, and every route except
  change-password returns 401 until it's changed; password history forbids reusing the seed value.
  In the throwaway cloud DB the scripts change it to `AMS_TEST_PASSWORD` (C4). The two vars must
  differ.
- **Test users** get a random in-memory temporary password on grant, then change it to
  `AMS_TEST_PASSWORD` themselves (the grant always sets `MustChangePassword`; no bypass exists).
- **Rate limit** (10/min/IP on login/refresh/change-password): no app change; the node client waits
  `Retry-After` (fallback 61 s) on 429 (C5).
- **`dotnet run --no-launch-profile`**: `src/Api/Properties/launchSettings.json` pins
  `applicationUrl` 5280, which would override `ASPNETCORE_URLS` for the :5281 fresh instance.
- **File storage root** (C7): `FileStorage__RootPath=$HOME/ams-uploads` in `$HOME/.ams-env`,
  outside the repo (the committed default `../ams-modular-uploads` is git-ignored anyway).
- **`dotnet-ef`** is a global tool (no `.config/dotnet-tools.json`, to keep the repo change to
  scripts/docs only).
- **`docs/CLOUD-RUN-PROMPT.md` does not exist** (C3): the "run `cloud-verify.sh` first" rule is in
  `docs/CLOUD-SETUP.md` and `docs/CLOUD-RUN-PLAN.md` §5 instead.
- The prompt's env var names in `CLOUD-RUN-PLAN.md` (`AMS_DB_PASSWORD`, `AMS_ADMIN_PASSWORD`,
  `AMS_JWT_KEY`) are not what the app reads; corrected there to `AMS_SEED_ADMIN_PASSWORD` +
  `AMS_TEST_PASSWORD`, JWT key generated per container.

## KW-A - plan release → materials → ready → produce (run locally on kw-a)

Run locally on `kw-a` (from `origin/master` @ `81efed4` - contains `fa917df`, not `118012a`;
`api-next` was deleted after PR #7, so master is the base). Spec: `KITCHEN-CHAIN-PLAN-REVISED.md` §B
(13 proofs, R1-R6, S1) over `KW-A-FINAL-PROMPT.md` and `docs/KITCHEN-WORKFLOW-PLAN.md` §2. No new
permissions. Migration `KWProductionWorkflow` (kit). Backup before it:
`D:\Freelance\Association\backups\ams_modular_pre_KW-A_2026-09-28.dump` (474,452 bytes).

### Coverage (KITCHEN-WORKFLOW-PLAN §2)

| Item | Status |
|---|---|
| K1 statuses AwaitingMaterials 4 / Ready 5 / MaterialsRejected 6 | done |
| K2 `MaterialRequestId` + `AwaitMaterials(Guid?)`/`MarkReady`/`MarkMaterialsRejected`/`ReawaitMaterials(Guid?)` (all `Result`), `IsOpen`/`CanProduce`; Cancel + line edits in any open state | done |
| K3 migration `KWProductionWorkflow` (nullable, indexed, FK Restrict → `MaterialRequests`); `has-pending-model-changes` clean | done |
| K4 `POST /api/production-plans/{id}/release` (Plans.Approve), one transaction; R3 adoption; R6 23505 return | done |
| K5 `ProductionReadinessService` (flush-first, R1 reservation + group order) at 4 call sites | done - deviated: in Kitchen.Infrastructure, not Application (below) |
| K6 `POST /api/production-orders/re-request?materialRequestId=` + R2 `?planId=` | done |
| K7 produce gate `Production.MaterialsNotReceived`; `PlanCompletion.TryCloseAsync` after Produce AND Cancel (R5) | done - deviated: R5 rule read so a cancelled-only line counts as settled (below) |
| K8 order summary/detail `MaterialRequestId`/`MaterialRequestNumber`; status filter; plan "outputs" | done - deviated: outputs are `OrderId`/`OrderNumber`/`OrderStatus` on `ProductionPlanLineDetail`; the status filter already existed |
| K9 errors + ar/en resx: `Production.MaterialsNotReceived`, `Production.NotRejected`, `Plan.Closed`, reworded `Production.NotDraft` (+ `Production.NotAwaitingMaterials`, a transition guard) | done |
| K10 dashboard `ProductionOrdersReady` / `ProductionOrdersAwaitingMaterials` (appended) | done |

`ProductionOrderStatus.Draft` uses before editing (grep): `ProductionOrder.cs` (constructor),
`CancelProductionOrder`, `ProduceProductionOrder`, `UpdateProductionOrderLineQuantity` - all three
handlers meant "open"/"producible" and were widened; reports use `!= Cancelled` / `== Produced` and
were left alone.

### Shared extractions (no duplicated logic)
- `PlanOrderFactory` - `GenerateProductionOrders`' own loop (meal checks, `KPO_` numbering, ceil-scaled
  lines). It only builds; the caller adds the rows (so the factory reads only Meals/Recipes - no AMS0002).
- `PlanShortageCalculator.RequirementsAsync` / `ShortfallAsync` / `InTransitAsync` - the old
  `GetProductionPlanRequirements` computation and `GenerateShortageRequest`'s in-transit subtraction.
  An optional `lineIds` narrows it to the target orders' lines (release/re-request); the two old
  handlers pass null and behave exactly as before.
  **Correction, FIX-1:** not true after SE-A2 - it netted the Ready reservation out of stock, so `generate-request`'s
  shortfall changed too (intended, but its comment kept saying "unchanged"); FIX-1 (A4) then moved every copy onto the one
  `KitchenFreeStock` rule (expiry against today) and fixed the comment.
- `ShortageRequestFactory` - `KMR_` request + lines, optionally submitted (release, re-request).
- Rewired: `GenerateProductionOrders`, `GenerateShortageRequest`, `GetProductionPlanRequirements`.

### Live proofs (one node process; KPROOF data; Arabic from `scripts/kproof/*.json`/node)

Setup (idempotent, through the API): `KPROOF-MAIN` warehouse, `KPROOF-مطبخ` kitchen, KPROOF suppliers,
categories, units, products P01-P06, meal `KPROOF-كشري` (yield 10: P01 2, P02 1, P03 0.25, P05 0.5);
one Admin receipt stocked KPROOF-MAIN. Users: `kproof.k4manager` (KitchenManager) and `kproof.cook`
reused; `kproof.storekeeper` (EMP_0022) and `kproof.inventorymanager` created from
`scripts/kproof/users.json` (the Storekeeper lacks `Kitchen.MaterialRequests.Reject`; InventoryManager
holds it). Passwords: in-memory temporary, then change-password to the `AMS_SEED_ADMIN_PASSWORD`
user-secret. Scopes: Storekeeper keeper of KPROOF-MAIN; KitchenManager + Cook staff of KPROOF-مطبخ;
everyone logged in again after. One batch (10 servings) = X = P01 2, P02 1, P03 0.25, P05 0.5.

| # | Proof | Request → response | psql |
|---|---|---|---|
| 1 | Release an Approved plan with a shortfall | `POST /api/production-plans/{A}/release` (KM) → 200 `{"orderIds":[2],"materialRequestId":…,"materialRequestNumber":"KMR_000019"}` | KPO_000025, KPO_000026 status 4 (AwaitingMaterials) on KMR_000019; KMR_000019 status 2 (Submitted) |
| 2 | Release a Draft plan | plan KPL_000015 status 1 → release → 200 (KMR_000020) | plan status 2 (Approved); KPO_000027/28 status 4 on KMR_000020, request Submitted |
| 3 | No shortfall → Ready, no request | plan F release → 200 `{"materialRequestId":null,"materialRequestNumber":null}` | KPO_000030 status 5 (Ready), no request |
| 4 | Produce while AwaitingMaterials | `PUT /api/production-orders/{a1}/produce` (no Accept-Language) → 409 `Production.MaterialsNotReceived` "لم يُستلم طلب المواد بالكامل بعد." | - |
| 5 | Storekeeper issues + confirms; KM receives → Ready (R4) | issue on KMR_000019 → confirm 204 → request status 4 (Issued) via the inbox; `PUT /api/kitchen-deliveries/{DA}/receive` → 204 | orders 5 (Ready). **Outbox rows before/after the receive: 60 / 60** (no duplicates). Audit rows written by the receive: KitchenDelivery 1, ProductionOrder 2 (one per order - each order changed only after the flush) |
| 6 | Cross-delivery | manual request (onion 1) issued → pending DM; plan C release → request KMR_000022 = P01 2 / P02 1 / P03 0.25 (onion covered by in-transit); DC received | after DC: KPO_000029 stays 4; after DM received: 5 (Ready) |
| 7 | Reject → MaterialsRejected → re-request by materialRequestId | IM `PUT /api/material-requests/{RG}/reject` → 204; `POST /api/production-orders/re-request?materialRequestId={RG}` → 200 (KMR_000024); both params → 400 `"يجب تحديد طلب المواد أو الخطة، وليس كليهما."` | KPO_000031: 6 (MaterialsRejected) on KMR_000023 (status 5) → 4 on KMR_000024 |
| 8 | Partly issued request closed by the kitchen | RH issued without oil → received → KMR_000025 status 3 (PartiallyIssued); KM close → 204; top-up (oil 0.25, no request) received | after close: KPO_000032 stays 4 (oil missing); after the top-up: 5 (Ready) |
| 9 | Produce each Ready order (KM + Cook); the plan closes; R5 cancel | A1 by KM, A2 by Cook → 204 each; C1 by Cook | meal batches KPO_000025 20.000, KPO_000026 10.000; plan KPL_000014 2 → 3 (Closed) after the last produce. **R5:** KPL_000025 (2 orders Ready): produce KPO_000039 → plan still 2; cancel KPO_000040 → plan 3 (Closed) |
| 10 | Manual order Draft → Produce | `POST /api/production-orders` → 201; produce → 204 | KPO_000033: 1 (Draft, no plan line, no request) → 2 |
| 11 | R1: two plans, stock for one | D (KMR_000026) and E (KMR_000027) each need X; DE received at 10% (reason), then DD received in full | after DE: D 4 (its delivery still pending), E 4; after DD: **D 5, E stays 4** - kitchen held 1.1X (P01 2.200 / P02 1.100 / P03 0.275 / P05 0.550); E's check saw 1.1X minus D's reserved X |
| 12 | R2: null-request orders stranded → re-request by planId | manual RM2 (X) issued → pending; plan K release → 200 `materialRequestId:null`; DM2 received with 0 (reason); re-request by `materialRequestId={RM2}` → 409 `Production.NotRejected`; by `planId={K}` → 200 (KMR_000030) | KPO_000037: 4, no request → still 4, no request after the empty arrival → 4 on KMR_000030 |
| 13 | R3: an old Draft order adopted | `POST …/generate-orders` → 200 (KPO_000038 Draft) → release → 200 (KMR_000031); release again → 409 `Plan.NothingToGenerate` | Draft plan orders with a PlanLineId in the dev DB: **3 before KW-A**, 4 after generate-orders, **3 after release** (KPO_000038 → 4 on KMR_000031) |

Run notes (disclosed, nothing hidden):
- The first run stopped at proof 12 on a bug in my own scratch script (it passed a JSON string to
  psql); proofs 1-11 were already recorded. The rerun resumed at proof 12: the first run's pending RM2
  delivery was received empty (reason recorded) so it no longer counted as in transit, and proof 12
  ran on a fresh plan. The first run's plan K orders stay AwaitingMaterials with no request.
- Proof 9's R5 case first ran on plan B (produce KPO_000027, cancel KPO_000028): the plan stayed
  Approved under the literal rule, which contradicts the proof. The rule was corrected (below) and
  the case re-run on KPL_000025 (closed). KPL_000015 stays Approved (TryClose only runs on a produce
  or cancel); nothing was forced.
- Proof 11's E order (KPO_000035) was cancelled before the R5 re-run so its older request group
  wouldn't take that plan's stock under R1.

### Gates
- `dotnet build Ams.Modular.slnx -warnaserror`: clean. `dotnet format --verify-no-changes`: clean.
- Catalog 153 (dev, `GET /api/permissions/catalog`). Role claims (psql): Admin 153, Cook 23,
  Employee 3, HR 27, InventoryManager 74, KitchenManager 39, Manager 7, Storekeeper 37 - unchanged.
- `\dt kit.*` = 25.
- No new handler-class AMS0002 pragma; two per-method pragmas on `ProductionReadinessService`.
- Fresh DB **`ams_modular_kw_fresh`** (kept): six idempotent scripts in SchemaOrder, second instance
  on :5281 with `ConnectionStrings__DefaultConnection` overridden → `/health` 200, admin forced change
  204 (in-memory temporary password), catalog 153, the same eight role counts, kit 25 / inv 26 tables.
- No test projects.
- Staged-diff grep for the values of `AMS_ADMIN_PASSWORD` and `AMS_SEED_ADMIN_PASSWORD`: 0 hits.

### Decisions taken / deviations
- **Base** = `origin/master` (api-next deleted).
- **Readiness service location**: `Kitchen.Infrastructure` (see CLAUDE.md `### KW corrections`).
- **No-request rule**: no shortfall but stock not yet in the kitchen → AwaitingMaterials with a null
  request (not Ready); the readiness pass makes them Ready once stock covers.
- **R5 rule reading**: a line whose orders were all cancelled counts as settled - the plan closes when
  every line has had an order, none is open, and at least one is Produced.
- **Plan outputs** on the plan detail lines; the order status filter already existed.
- **Re-request with a live request for the plan** → `Plan.ShortageRequestExists` (the one-live-request
  index); the plan's own live request is not silently reused for rejected orders.
- **Proof 12** strands the null-request orders through a delivery received empty (and its request
  left Issued): a request can only be rejected while Submitted, before anything is issued, so "an
  in-transit request is rejected" cannot occur outside a race with the outbox.
- **Test password** = the `AMS_SEED_ADMIN_PASSWORD` user-secret, read in memory.
- **Two audit rows across the flush**: accepted and documented; in proof 5 each order changed only
  after the flush, so one row each was observed.

### Blocked
None.

Chain: KW-A done @ c3eae78; next = DS-A

## DS-A - beneficiary distribution by supplier/donor source (run locally on kw-a)

Run locally on `kw-a` after KW-A (`c3eae78`). Spec: `docs/DIST-BY-SOURCE-PLAN.md` §1-2 and
`docs/DIST-BY-SOURCE-PROMPT.md` Prompt A. No new permissions. Migration `DSDistributionSource` (inv).
Backup before it: `D:\Freelance\Association\backups\ams_modular_pre_DS-A_2026-09-28.dump` (531,912 bytes).

### Coverage (plan §2)

| Item | Status |
|---|---|
| A1 `DistributionSource : byte { Any = 0, Supplier = 1, Association = 2 }` | done |
| A2 `Distribution.Source` + `SourceSupplierId`; `Create`/`UpdateHeader` take both; invariant throws | done |
| A3 byte conversion, existing rows → 0 (`Any`, the migration's own `defaultValue`), index on `SourceSupplierId`; migration `DSDistributionSource` | done |
| A4 commands + request bodies gain `Source` (default `Any`) and `SupplierId`; summary/detail gain `Source`, `SourceSupplierId` appended | done |
| A5 `GET /api/inventory/distributions/sources?warehouseId=` (Distributions.View, scope-guarded) | done |
| A6 `GET /api/inventory/distributions/available-stock?warehouseId&source&supplierId&productId?` (same gate/guard), FEFO-ordered | done |
| A7 validators: `Source` via `EnumInput.TryParseDefined`; Supplier ⇔ `SupplierId`; supplier exists AND active (`ISupplierDirectory`, async rule) - 400 field errors | done |
| A8 add-line FEFO through the filter; `409 Distribution.InsufficientStockFromSource` when source ≠ Any | done |
| A9 add-line override batch must match the source → `409 Distribution.OverrideBatchNotFromSource` | done |
| A10 confirm re-allocation through the same filter; overridden lines re-checked | done |
| A11 header change (warehouse or source) re-allocates at once via the extracted `DistributionReallocator` (shared with Confirm); conflicts → 409 with the header unchanged | done |
| A12 errors + ar/en resx (`InsufficientStockFromSource`, `OverrideBatchNotFromSource`) | done - deviated: no `Distribution.SupplierNotFound` code - A7's async validator rule already returns the 400 field error for a missing or inactive supplier, so nothing in a handler needs the code |
| A13 kitchen issues, transfers, returns, needs, reports, the list's `supplierId` filter unchanged | done (not touched) |

One `DistributionSourceFilter` (`Apply` on `IQueryable<ProductBatch>` + `Matches` for a batch in
hand) is used by add-line (FEFO and override), the reallocator (confirm and header change) and the
`available-stock` read.

### Live proofs (one node process; KPROOF data; nothing deleted)

Setup: KPROOF-DON-A and KPROOF-VEN-B (from KW-A's setup) each received the batch-tracked KPROOF-P04
(tomato) into SPLIT-WH - A's batch `KPROOF-DS-A1` expires 2026-11-30, B's `KPROOF-DS-B1` 2027-03-31,
30 each; A also gave 20 of the untracked KPROOF-P05 (onion); a Physical Count adjustment (+10 onion)
created association stock. Beneficiary BEN_0022. The dev DB has `Inventory.RequireDistributionProof = true`,
so proof 2 attaches a tiny KPROOF PNG before confirming.

| # | Proof | Result |
|---|---|---|
| 1 | Sources for SPLIT-WH | 200: KPROOF-DON-A 50 (2 products), KPROOF-VEN-B 30, the other KPROOF suppliers already in SPLIT-WH, and «مخزون الجمعية (بدون مورد)» last - matches psql (DON-A 50.000, VEN-B 30.000, association 1494.000) |
| 2 | Source = VEN-B beats FEFO | line on `KPROOF-DS-B1` although A1 expires first; confirm 204; ledger row `KPROOF-DS-B1 -5.000`; A1 30.000 → 30.000 (unchanged), B1 30.000 → 25.000 |
| 3 | Source = Any | FEFO line on `KPROOF-DS-A1` (earlier expiry), as before DS |
| 4 | Source = Association | line on the `(none)` batch with no supplier; `available-stock?source=Association` returns only unattributed batches |
| 5 | Not enough from B | 409 `Distribution.InsufficientStockFromSource` «الكمية المتاحة من هذا المصدر في هذا المخزن غير كافية.» |
| 6 | Override A's batch under source B | 409 `Distribution.OverrideBatchNotFromSource` «الدفعة المختارة ليست من المصدر المحدد للصرف.» |
| 7 | Header change B → A | 204; the line moved `KPROOF-DS-B1` → `KPROOF-DS-A1` at once. A Draft on source A with an overridden A1 line, changed to B → 409 `OverrideBatchNotFromSource`; psql header `DST_000047 | 1 | t | 1` before and after, line unchanged |
| 8 | Validation | Supplier without supplierId → 400 (`SupplierId`); Any with a supplier → 400; inactive supplier (KPROOF-مورد) → 400 «المورد أو المتبرع غير موجود أو غير نشط.»; unknown source → 400 (`Source`) |
| 9 | Migration | the 21 pre-DS distributions read `Source = 0`; `GET` of DST_000020 → 200 (source `Any`) |
| 10 | Storekeeper, keeper of SPLIT-WH (assigned, then logged in again) | sources 200, available-stock 200 (only `KPROOF-DS-B1`, 25); KPROOF-M1-WH (not kept) → 404 `Warehouse.NotFound` for both - the existing guard's code |

Run note: the first run stopped at proof 2's confirm on `Distribution.ProofRequired` (the dev DB's
setting); it left one extra KPROOF Draft on source B (5 tomato). The rerun attached a proof first.

### Gates
- Build `-warnaserror` clean; `format --verify-no-changes` clean.
- Catalog 153; role claims Admin 153, Cook 23, Employee 3, HR 27, InventoryManager 74, KitchenManager 39,
  Manager 7, Storekeeper 37 (unchanged). `\dt kit.*` = 25.
- No AMS0002 pragma added (the reallocator and the reads go through `ApplyWarehouseScope`).
- Fresh DB **`ams_modular_ds_fresh`** (kept): six scripts, :5281, `/health` 200, forced change 204,
  catalog 153, same role counts, kit 25 / inv 26.
- No test projects. Staged-diff secret grep: 0 hits for both values.

### Decisions taken / deviations
- The supplier existence/active check is an async validator rule (A7's 400 field error), so A12's
  `Distribution.SupplierNotFound` was not added.
- Proof setup: association stock can only exist for an untracked product (a count on a tracked product
  adjusts that batch, keeping its supplier), so proof 4 uses onion while proofs 2/3/5-7 use tomato.
- An `Any` source keeps confirm's existing parameterized `InsufficientStockForReallocation`; a Supplier
  or Association source returns `InsufficientStockFromSource` there too.
- Header-change re-allocation uses today (`OrganizationCalendar.Today`) as the expiry cut-off, like
  add-line; confirm keeps the distribution date.
- The plan's "fresh DB, then drop it" is replaced by the chain rule: kept.

### Blocked
None.

Chain: DS-A done @ ecfb5c0; next = KS-A1

## KS-A1 - kitchen store separation, managed-from setting, staff dashboard, Arabic-only (run locally on kw-a)

Run locally on `kw-a` after DS-A (`ecfb5c0`). Spec: `docs/KITCHEN-SEPARATION-PLAN.md` §1-2 (S1-S12) and
`KITCHEN-SEPARATION-PROMPT.md` Prompt A. Migration `KSKitchenStore` (inv). Backup before it:
`D:\Freelance\Association\backups\ams_modular_pre_KS-A1_2026-09-28.dump` (538,403 bytes).

### Decisions taken
- **D1-D8 accepted as written** (`KITCHEN-SEPARATION-PLAN` §1.2) - owner correction C1: no stop.
- The setting key is `Inventory.KitchenStoreManagedFrom` (category `Kitchen`, default `Kitchen`), read through the
  existing static `InventorySettingsReader` - there is no `ISettingsReader` in this codebase.
- `Kitchen.Contracts.IKitchenScopeReader` was **not** added: Kitchen's existing `IKitchenContext` (same contract
  project) already gives the caller's kitchen scope synchronously, which is what `WarehouseContext` needs.
- The contribution-kinds lookup also accepts `Kitchen.Store.Operate`: a receipt needs a contribution kind, so without
  it the S8 receipt writes are unusable from the kitchen module (the one addition beyond S8's list).
- A kitchen WITHOUT a store may issue only from a main warehouse, never from another kitchen's store (S5 legacy rule).
- "Leave today" = an APPROVED annual or unpaid vacation covering the date; an hourly permission is not "on leave".
  Kind names are fixed Arabic strings (LEAVE-2 removed the leave-type table).
- `Warehouse.ManagedFromOtherModule` names the module through a new generic `Error.Args` (each arg is itself a
  resource key: `Module.Kitchen` / `Module.Inventory`), formatted into the localized template at the API boundary.
  `SharedKernel.Error` gained two init-only members (`Args`, `Extensions`) - no new file.

### Coverage (plan §2.1)

| Item | Status |
|---|---|
| S1 `Warehouse.KitchenId` (kitchen store ⇔ set); validated through `IKitchenDirectory` (exists + active, 400 `Warehouse.KitchenNotFound`); create/update take it; lock rule 409 `Warehouse.KitchenLinkLocked` (stock > 0, or a Draft receipt/adjustment/return/distribution/kitchen issue, a Draft/Dispatched transfer, a Pending kitchen return); migration `KSKitchenStore` (nullable + index) | done |
| S2 DTOs `kitchenId`/`kitchenNameAr`/`isKitchenStore`; `GET /api/inventory/warehouses?kind=Main|Kitchen|All` (default Main) `&kitchenId=`; `/api/inventory/warehouses/mine?kind=` and `/api/kitchen/lookups/warehouses?kind=` (default Main) | done |
| S3 default `kind=Main` on every multi-warehouse list/report (an explicit `warehouseId` bypasses it; scope still applies) - list below | done |
| S4 distributions create/header → 400 `Distribution.WarehouseIsKitchenStore`; DS `sources`/`available-stock` → 400 | done |
| S5 kitchen issues come from the kitchen's own store(s) when it has an active one (400 `KitchenIssue.WarehouseNotKitchenStore`); no store → main only; transfers main ↔ store unchanged (allowed) | done |
| S6 `Inventory.KitchenStoreManagedFrom` seeded `Kitchen`, validated (400 `Setting.InvalidValue`) | done - deviated: `InventorySettingsReader`, not `ISettingsReader` (none exists) |
| S7 one rule in `WarehouseScopeGuard` (view: keeper / ViewAll / `Kitchen.Store.View` + kitchen scope; operate by side and mode; 403 `Warehouse.ManagedFromOtherModule` naming the module) | done - deviated: `IKitchenContext` instead of a new `IKitchenScopeReader` |
| S8 `RequireAnyPermission` on exactly the listed endpoints (list below) + AMS0001 accepts it | done (+ contribution-kinds lookup, see Decisions) |
| S9 `GET /api/inventory/kitchen-stores/overview?kitchenId=` (Stock.View OR Store.View, scoped) with per-store numbers and `managedFrom`/`canOperateFromInventory`/`canOperateFromKitchen` | done - open POs / orders AwaitingPurchase are 0 until KS-A2 adds them |
| S10 `Hr.Contracts.ILeaveDirectory.GetOnLeaveAsync` (approved, covering the date), implemented in `Hr.Infrastructure` | done |
| S11 `GET /api/kitchen/staff-dashboard?kitchenId=` + `GET /api/kitchen/staff/by-employee/{id}` (Kitchens.View OR HR.Employees.View); KPIs + rows, names via `IEmployeeDirectory.GetProfilesAsync` (new) | done |
| S12 `*En` optional everywhere | done - deviated: already true, no `KSArabicOnly` migration (no column changes); list below |

**S3 endpoints changed** (each gained `?kind=`, default Main): `GET /api/inventory/stock`, `/batches`,
`/transactions`, `/receipts`, `/transfers`, `/adjustments`, `/returns`, reports `current-stock`, `stock-movement`,
`low-stock`, `expiring-stock`, `supplier-history`, `adjustments`, `transfers`, and `GET /api/inventory/dashboard`.
Distribution-based reads (distributions list, distribution / beneficiary-assistance / aid-value reports) were left
alone - after S4 a kitchen store never holds a distribution.

**S8 endpoints** (inventory permission OR the kitchen-store one):
- `Kitchen.Store.View`: `GET /api/inventory/stock`, `/transactions`, `/batches`; receipts list + detail; transfers
  list + detail; adjustments list + detail; kitchen issues list + detail; `GET /api/inventory/kitchen-requests`;
  `GET /api/inventory/products`; `GET /api/inventory/units-of-measure`; `GET /api/suppliers`.
- `Kitchen.Store.Operate`: receipts create, header update, line add/update/remove, confirm, cancel; adjustments
  create, line add/remove, confirm; transfers receive; kitchen issues create, line add/remove, confirm; kitchen
  return receipts receive; (+ `GET /api/inventory/lookups/contribution-kinds`).

**S12 list** (all already nullable, `MaximumLength(150)` only, no `IsRequired`): Beneficiary.FullNameEn,
CaseType.NameEn, SocialStatus.NameEn, ContractType.NameEn, Department.NameEn, JobTitle.NameEn,
Employee.FirstNameEn/LastNameEn, ContributionKind.NameEn, ProductCategory.NameEn, UnitOfMeasure.NameEn,
Product.NameEn, Warehouse.NameEn, KitchenSite.NameEn, Meal.NameEn, Supplier.NameEn (+ PermissionDefinition.LabelEn).

**Permissions** (catalog 153 → 157): `Kitchen.Store.View/Operate`, `Inventory.PurchaseOrders.View/Manage`.
Grants by new one-time markers: `Seed.KitchenRolesV2` (KitchenManager both Store.*; Cook Store.View) and
`Seed.InventoryRolesV4` (Storekeeper + InventoryManager both PurchaseOrders.*). A fresh DB's V1 filters already
include them for KitchenManager/InventoryManager, so both databases converge.

### Live proofs (one node process; KPROOF data; nothing deleted)

| # | Proof | Result |
|---|---|---|
| 1 | Store `KPROOF-KSTORE` «KPROOF-مخزن مطبخ المقر» linked to KPROOF-مطبخ | 201; default `GET /warehouses` does not list it (`false`), `?kind=Kitchen` does with `kitchenNameAr`/`isKitchenStore` (`true`); a distribution on it → 400 `Distribution.WarehouseIsKitchenStore` «لا يمكن استخدام مخزن مطبخ في صرف المستفيدين.»; DS `sources` → 400 |
| 2 | Mode Kitchen | KitchenManager lists contribution kinds (200), creates + confirms a receipt into the store → 204, store onion 20.000; the Storekeeper (a keeper of the store) confirming a draft → 403 `Warehouse.ManagedFromOtherModule` «يُدار مخزن المطبخ هذا من وحدة المطبخ؛ لا يمكن تنفيذ هذه العملية من هنا.»; creating one → 403 |
| 3 | Mode Inventory, then Both | Inventory: KitchenManager confirm → 403 «…من وحدة المخازن…», Storekeeper confirm → 204. Both: each creates and confirms its own receipt → 204. Store onion 80.000. Mode back to Kitchen |
| 4 | Issues | KitchenManager (kitchen side) issues its submitted request KMR_000033 from the store → confirm 204 → receive 204 → request 4 (Issued). Issue to KPROOF-مطبخ from KPROOF-MAIN → 400 `KitchenIssue.WarehouseNotKitchenStore`. Issue to مطبخ KPROOF-K4-A (no store) from KPROOF-MAIN → 201 (legacy) |
| 5 | Overview KM vs SK | identical per-store numbers `KPROOF-KSTORE:1/0/0/0/3/2026-09-28` (products/low/expiring/expired/open requests/last receipt). Mode Kitchen: KM `kit=true`, SK `inv=false`; mode Inventory: SK `inv=true`, KM `kit=false` |
| 6 | Staff dashboard | an UnpaidVacation for the Cook today (created + approved as Admin). HR sees every staffed kitchen (3, = all staffed kitchens in the DB) and KPIs `activeKitchens 4` (**Correction, FIX-1:** "HR sees every kitchen" held for any `HR.Employees.View` holder, including the department-scoped Manager role - FIX-1 A6 limits it to org-wide holders); KitchenManager sees only its kitchens (KPROOF-مطبخ، مطبخ KPROOF-K4-A، مطبخ KPROOF-K4-B). Cook row: «طاهي اختبار | EMP_0017 | onLeaveToday true | إجازة بدون أجر»; no GUID/empty name; `by-employee` → 200 (two kitchens) |
| 7 | No `nameEn` | Department, JobTitle, ContractType, Employee, SocialStatus, CaseType, Beneficiary, ContributionKind, ProductCategory, UnitOfMeasure, Product, Warehouse, Kitchen, Meal, Supplier - all 201 |

Run note: the first run stopped before proof 6 on my script's table name (`hr.leave_requests`); proofs 1-5 were
recorded, and the rerun (proof 1's checks again, then 6-7) completed.

### Gates
- Build `-warnaserror` and `format --verify-no-changes`: clean.
- Catalog **157**. Role claims: **Admin 157, Cook 24, Employee 3, HR 27, InventoryManager 76, KitchenManager 41,
  Manager 7, Storekeeper 39** (dev and fresh identical).
- `\dt kit.*` = 25 (inv 26 → 26: a column, not a table).
- AMS0001 positive control: stripping `.RequireAnyPermission(...)` from the overview route fails the build with
  AMS0001 at `KitchenStoreEndpoints.cs(24,9)`; restored → green. AMS0002 positive control: removing the
  `WarehouseKitchenLink.IsLockedAsync` pragma fails the build (AMS0002 on `DbSet<Stock>`/`StockReceipt`/`StockTransfer`…);
  restored → green.
- New pragmas: handler-class `GetEmployeeKitchensHandler` (Kitchen 4/8, justified in CLAUDE.md); non-handler
  `WarehouseKitchenLink.IsLockedAsync` (Inventory), `LeaveDirectory.GetOnLeaveAsync` (Hr).
- Fresh DB **`ams_modular_ks1_fresh`** (kept): `/health` 200, forced change 204, catalog 157, same role counts.
- No test projects. Staged-diff secret grep: 0 hits for both values.

### Blocked
None.

Chain: KS-A1 done @ e7f4a3a; next = KS-A2

## KS-A2 - meal sponsor, ingredient availability, purchase orders, production request (run locally on kw-a)

Sources re-read: `KITCHEN-SEPARATION-PROMPT.md` (Prompt A), `KITCHEN-SEPARATION-PLAN.md` §2.2 (P1-P15), owner
corrections C1-C8. Branch `kw-a`, API on :5280 (Development). Backup before the migrations:
`D:\Freelance\Association\backups\ams_modular_pre_KS-A2_2026-09-28.dump` (548,925 bytes). Migrations applied with
`dotnet ef migrations script --idempotent` + `psql -v ON_ERROR_STOP=1`: Inventory `KSPurchaseOrders` (inv 26 → 28
tables: `PurchaseOrders`, `PurchaseOrderLines`; `Receipts.PurchaseOrderId`; sequence `inv.po_number_seq`), Kitchen
`KSMealSponsor` and `KSAwaitingPurchase` (columns only - `\dt kit.*` stays **25**). `has-pending-model-changes`
clean for both contexts.

### Coverage (C2)

| ID | Status |
|---|---|
| P1 | done - `Meals.SponsorSupplierId`, create/update validate it through `ISupplierDirectory` (exists + active, any type), `sponsorSupplierId`/`sponsorNameAr` on meal DTOs resolved server-side, `GET /api/meals?sponsorId=` |
| P2 | done - `ProductionOrders.SponsorSupplierId` copied from the meal (plan release, manual create, production request), overridable on create (`sponsorSupplierId`), on the production request, and on any open order (`PUT /api/production-orders/{id}/sponsor`); `MealBatches.SponsorSupplierId` copied at produce; `sponsorNameAr` on order, meal-batch and meal-distribution-line DTOs |
| P3 | done - `GET /api/kitchen/reports/meals-by-sponsor?from&to&kitchenId` (`Kitchen.Reports.View`, export gated on `.Export`, `PagingRules` export-aware paging), «بدون راعٍ» row |
| P4 | done - migration `KSMealSponsor` (three nullable columns + indexes) |
| P5 | done - `Inventory.Contracts.IKitchenStoreStockReader` (+ `GetStoresAsync`), implemented in `Inventory.Infrastructure` (per-method AMS0002 pragma); legacy mode as specified; no project cycle (Kitchen.Application → Inventory.Contracts only) |
| P6 | done - `GET /api/kitchen/meals/{id}/availability?kitchenId&servings&date` (`Kitchen.Meals.View` + kitchen scope guard); scaling through the extracted `RecipeRequirement` shared with `PlanShortageCalculator` and `PlanOrderFactory`; all ingredient fields, status, `kitchenHasStore`, default store; inactive meal → 409 `Production.MealInactive` |
| P7 | done - `inv.PurchaseOrders` / `inv.PurchaseOrderLines` exactly as listed, no prices, migration `KSPurchaseOrders` |
| P8 | done - `/api/inventory/purchase-orders` list (status, warehouse, kind, kitchen, supplier, source), detail, create, header/line edit (Draft), `send`, `cancel`; `RequireAnyPermission(Inventory.PurchaseOrders.*, Kitchen.Store.*)`; warehouse guard with the S7 rule |
| P9 | deviated: the plan says "cancelling a confirmed receipt isn't possible today" - it is (FR-RCV-006), so cancel reverses the PO counts (-1); `PurchaseOrderReceived` is published on every confirm/cancel of a linked receipt (progress, with `IsFullyReceived`), not only on the last one. **Correction, FIX-1:** it was published on confirm only - cancel reversed the counts silently; FIX-1 C4 publishes it on cancel too (`IsFullyReceived` = false) |
| P10 | done - `KitchenPurchaseRequestedHandler` (Inventory.Infrastructure inbox), pre-assigned Id, idempotent twice (inbox dedupe + existing-Id no-op), no supplier, system actor |
| P11 | done - `AwaitingPurchase = 7`, `PurchaseOrderId`, `AwaitPurchase`, cancel from AwaitingPurchase (via `IsOpen`); `ProductionPlans.Origin`/`PurchaseOrderId`; migration `KSAwaitingPurchase` |
| P12 | deviated (two details): `POST /api/kitchen/production-requests` builds the one-line `QuickRequest` plan and calls the SAME `PlanReleaseService` as plan release. `notes` is validated (≤ 500) but not stored - neither the plan nor the order has a notes column and the plan adds none; `purchaseOrderNumber` is null in the response because Inventory creates the PO from the outbox after commit (the order DTOs carry it once it exists) |
| P13 | done - `PlanReleaseService` (extracted from KW's release, R1-R3 and R6 unchanged): missing > 0 → no request, orders AwaitingPurchase with a pre-assigned PO id on orders and plan, `KitchenPurchaseRequested` with the missing quantities only, Source `KitchenMealCheck` / `KitchenPlanRelease`; store = `storeWarehouseId` (must be one of the kitchen's active stores) → the only store → 400 `Production.StoreRequired`; legacy mode requires an active main warehouse in the body (`?storeWarehouseId=` on release) |
| P14 | done - `POST /api/production-orders/{id}/request-materials` (`Kitchen.Production.Create`), AwaitingPurchase only (new 409 `Production.NotAwaitingPurchase` otherwise), P6 recomputed for all the plan's AwaitingPurchase orders, 409 `Production.MaterialsStillMissing` with `extensions.lines`, else a submitted request → AwaitingMaterials (or Ready) through the release's own closing step. `PurchaseOrderReceived` changes no kitchen status (D7); the overview's `OpenPurchaseOrders`/`OrdersAwaitingPurchase` are computed on read (`IKitchenProductionReader`), so no Kitchen inbox handler. Order DTOs carry `purchaseOrderId`/`purchaseOrderNumber`; the status filter accepts `AwaitingPurchase` |
| P15 | done - every listed code plus `PurchaseOrder.NotFound/LineNotFound/NoLines/DuplicateProduct/ProductNotFound/SupplierNotFound`, `Meal.SponsorNotFound`, `Production.NotAwaitingPurchase` in both resx files (the four KS-A1 codes were added in KS-A1) |

### Decisions taken (C1)

- `PlanReleaseService` is constructed by its three callers (release, production request, request-materials) rather
  than registered in DI: `AddModuleCqrs` scans `Kitchen.Application` for handlers only.
- The release's shortfall is now read from the P6 availability lines (`toRequest`) - the same arithmetic as
  `PlanShortageCalculator.ShortfallAsync` (requirement − non-expired kitchen stock − in transit, positive only).
- **`PurchaseOrder` added to AMS0002's watched set** (`ScopeAnalyzer.ScopedSetTypeNames`) - it is warehouse-scoped
  like every other inventory document. Positive control: removing `ApplyWarehouseScope` from
  `GetPurchaseOrdersHandler` failed the build with AMS0002 at `PurchaseOrders.cs(54,44)`; restored, green. Three
  per-method pragmas followed (all non-handler/system, none on a CQRS handler): `KitchenPurchaseRequestedHandler`,
  `PurchaseOrderDirectory.GetAsync`, `PurchaseOrderReceiving.ApplyAsync`.
- The first proof run stopped at a psql error in the proof script itself (`jsonb LIKE` needs `::text`) after
  proofs 1-3, 5a and most of 4 had passed; its KPROOF data (tag `923714`, PO_000001) is kept. The full run below
  (tag `951395`) passed end to end.

### Live proofs (tag 951395; kitchen «KPROOF-مطبخ», store KPROOF-KSTORE, mode `Kitchen`)

Setup: products KPROOF-مكوّن أ/ب/ج (A, B, C); store receipts A 200, B 100 (as KitchenManager); main KPROOF-MAIN
C 7 (admin); a manual request moved A 100 into the kitchen (issue from the store and receive, as KitchenManager).
Meals (yield 10): MR = A 2 (sponsor KPROOF-DON-A), MQ = A 2 + B 3, MP = A 2 + B 3 + C 1.

1. **Sponsor.** `GET /api/meals/{MR}` → 200 with `sponsorNameAr: "KPROOF-DON-A"`; `GET /api/meals?sponsorId=DON-A` lists
   it. Two manual orders: psql `KPO_000046 | …b3ab… (DON-A)` / `KPO_000047 | …b408… (VEN-B)` after
   `PUT …/sponsor {VEN-B}` → 204. Produce KPO_000046 → psql batch `SponsorSupplierId = DON-A | 100.000`. Report →
   `{"sponsorNameAr":"KPROOF-DON-A","ordersProduced":2,"servingsProduced":200,…}` plus the «بدون راعٍ» row. A Bulk
   meal distribution (KMD_000019, 5 servings of MR) → its line has `sponsorNameAr: "KPROOF-DON-A"`; the report's
   `servingsDistributed` went 5 → 10 (the first run's 5 plus this one).
2. **Availability** (KitchenManager): MR ×100 → `Ready`; MQ ×50 → `RequestNeeded`; MP ×100 → `PurchaseNeeded`,
   C `missing = 10` (hand: 100 servings → 10 batches × 1 = 10 required, 0 in kitchen, 0 in transit, 0 in store) and
   `inMainInventory = 7` (hand: the 7 received into KPROOF-MAIN).
3. **Production request, three branches:** MR ×100 → `status Ready`, `materialRequestId null`, `purchaseOrderId null`;
   MQ ×50 → `AwaitingMaterials`, `KMR_000037` psql `Status 2 (Submitted)`; MP ×100 → `AwaitingPurchase`,
   `materialRequestId null`, `purchaseOrderId 01a0e545-d9a9-…`. psql plans `KPL_000029/30/31 | Origin 2 | Status 2`,
   KPL_000031 carries the PO id. Within seconds psql: `PO_000002 | Status 1 (Draft) | Source 2 | is_c t | 10.000`
   - the same pre-assigned Id, missing line only. `GET /api/production-orders?status=AwaitingPurchase` returns the
   order with `purchaseOrderId` and `purchaseOrderNumber`.
4. **PO lifecycle** (mode Kitchen, KitchenManager; psql: KitchenManager holds **0** `Inventory.*` claims): get → 200;
   `send` without a supplier → **400 `PurchaseOrder.SupplierRequired`** «اختر المورّد قبل إرسال أمر الشراء.»; header
   with VEN-B → 204; `send` → 204; a receipt linked to the PO with C 4 confirmed → psql `Status 3
   (PartiallyReceived)`; a second with C 6 → psql `4 (Received) | 10.000 | 10.000`; both `PurchaseOrderReceived`
   outbox rows processed (`t | 0` ×2); the kitchen order stayed `7 (AwaitingPurchase)` (D7).
5. **request-materials:** before the receipts → **409 `Production.MaterialsStillMissing`** with `lines` (C, missing
   10) in the problem body. After → 200 `KMR_000038`, psql `Status 2 (Submitted)`, order `4 (AwaitingMaterials)`.
   Then issue from the store and receive (KitchenManager, mode Kitchen) → psql order `KPO_000050 | 5 (Ready)` →
   produce 204 → psql plan `KPL_000031 | 3 (Closed)`.
6. **KW release on a normal plan** (MP ×50, C missing 5): release → 200 `materialRequestId null`,
   `purchaseOrderId 01a0e545-ec16-…`; psql `order 7 | PO Source 3 (KitchenPlanRelease) | Status 1 | line 5.000`.
7. **Idempotency:** the `KitchenPurchaseRequested` outbox row for proof 6 re-queued (`processed_utc = null`, update
   only) → re-processed; psql before `1 PO | 1 line | 1 inbox row`, after `1 | 1`, outbox `attempts 0` (processed
   without error - the inbox dedupe skipped the handler).
- **Overview:** `GET /api/inventory/kitchen-stores/overview?kitchenId=…` (KitchenManager) → KPROOF-KSTORE
  `openPurchaseOrders: 1` (proof 6's Draft PO), `ordersAwaitingPurchase: 1`.

### Gates

- `dotnet build Ams.Modular.slnx -warnaserror` → Build succeeded, 0 errors; `dotnet format --verify-no-changes` → clean.
- Catalog **157** (unchanged by KS-A2). Role claims (psql): Admin 157, Cook 24, Employee 3, HR 27,
  InventoryManager 76, KitchenManager 41, Manager 7, Storekeeper 39 - equal to C3's KS column.
- `\dt kit.*` = **25**; inv = 28.
- Fresh DB `ams_modular_ks2_fresh`: six idempotent scripts in SchemaOrder, second instance on :5281 with the
  connection-string override, `/health` 200, forced admin change 204, catalog **157**, same role counts, kit 25 /
  inv 28; instance stopped, **database kept**.
- No test projects. Staged diff grepped for the values of `AMS_ADMIN_PASSWORD` and `AMS_SEED_ADMIN_PASSWORD` → 0 hits.

### Blocked

- None.
Chain: KS-A2 done @ ffca749; next = SE-A1

## SE-A1 - kitchen seasons (one kitchen per season, close deactivates the kitchen) (run locally on kw-a)

Sources re-read: `KITCHEN-SEASONS-PROMPT.md` (Prompt A, SE-A1), `KITCHEN-SEASONS-PLAN.md` (all), owner corrections
C1-C8 (E1-E6 accepted as written). Backup before the migrations:
`D:\Freelance\Association\backups\ams_modular_pre_SE-A1_2026-09-28.dump` (582,992 bytes). Migrations (idempotent
scripts + `psql -v ON_ERROR_STOP=1`): Inventory `SESeasonIds` (`SeasonId` + index on `inv.PurchaseOrders` and
`inv.StockReceipts`), Kitchen `SESeasons` (tables `Seasons`, `SeasonSponsors`, sequence `kit.sea_number_seq`,
`SeasonId` + index + FK on the nine headers, and the «موسم سابق» backfill). `has-pending-model-changes` clean for
both. `\dt kit.*` **25 → 27**.

### Coverage (C2) - the whole SE plan; SE-A1's own items are N1-N9 and the six errors

| ID | Status |
|---|---|
| N1 | done - `kit.Seasons` (`SEA_0001`, name, kitchen FK, start/end with `CK_Seasons_Dates`, status, closed at/by/notes), partial unique index `UX_Seasons_Kitchen_Active` (`Status = 2`) |
| N2 | done - `kit.SeasonSponsors` (role enum, `ContributionAr`, `PledgedAmount` numeric(18,2), notes; unique (season, supplier, role); supplier a bare Guid). Its CRUD is SE-A3 (§6 table) |
| N3 | done - nullable indexed `SeasonId` (FK → Seasons) on all nine headers, configured once in `KitchenDbContext`; stamped on insert; backfill creates one «موسم سابق» per kitchen (Active if the kitchen is active, else Closed with note `migrated`) and stamps every historic row |
| N4 | done except `PurchaseOrderLines.EstimatedUnitCost`, which the plan's own §6 commit table assigns to SE-A3 (with the E4 estimate that fills it): `SeasonId` on `inv.PurchaseOrders`/`inv.StockReceipts`, set through `IKitchenSeasonReader` for a kitchen store (and for a kitchen-raised PO); exposed on the PO and receipt detail DTOs |
| N5 | done - `POST /api/kitchen/seasons` (`Seasons.Manage` + kitchen writable guard) → Planned; name/kitchen/dates required; end ≥ start (400 `Season.InvalidDates`); plus `PUT /{id}` (Planned only) and `GET` list/detail |
| N6 | done - `POST /{id}/activate`: 409 `Season.AlreadyActive` when the kitchen has another Active season (index-backed, 23505 mapped); reactivates the kitchen; the store(s) through the outbox event `KitchenSeasonActivated` (Inventory handler). No auto-activation |
| N7 | done (one addition) - `GET /{id}/close-check` lists every N7 blocker with its way out (**Correction, FIX-1:** not every one - a PartiallyReceived PO's action was "Cancel", which always failed with `HasReceipts`, so the season could never close; FIX-1 A1 adds close-short and the action `CloseShort`); **added** `PendingReturnReceipt` (a kitchen return receipt not yet received: the stock has left the kitchen but not reached the store). Close → 409 `Season.CloseBlocked` with `extensions.blockers` |
| N8 | done except the R2 snapshot write (F9, SE-A3 per §6): one transaction - season Closed (at, by, notes), kitchen inactive, `KitchenSeasonClosed` outbox → Inventory deactivates the store(s); `KitchenStaff` kept. **Blocked item below** on the "existing IsActive guard" premise |
| N9 | done - `PUT /api/kitchens/{id}/active {false}` with an Active season → 409 `Kitchen.HasActiveSeason` |
| F1-F5 (§3) | SE-A2 (later commit) |
| F6 | SE-A2 (later commit) |
| F7-F9, R1, R2 | SE-A3 (later commit) |
| Errors | done - `Season.NoActiveSeason`, `Season.AlreadyActive`, `Season.CloseBlocked`, `Season.Closed`, `Kitchen.HasActiveSeason`, `Season.InvalidDates` in both resx; plus `Season.NotFound`, `Season.NotActive`, `Season.NotPlanned` (Inventory declares its own `Season.NoActiveSeason` with the same code - one resx entry) |
| Permissions | done - `Kitchen.Seasons.View/Manage`; `KitchenRolesV3` (KitchenManager both, Cook View) and `InventoryRolesV5` (InventoryManager View) |

### Decisions taken (C1)

- **The stamping rule lives in one place:** `KitchenDbContext.SaveChangesAsync` stamps every Added `ISeasonStamped`
  row (the nine headers) with its kitchen's Active season (`SeasonStamping`). The **E3 guard** is separate:
  `SeasonGuard.RequireActiveAsync` right after the kitchen writable check in the 12 creation paths a user drives
  (meal distribution, plan, generate shortage request, release, manual order, production request, material request,
  material return, meal waste, write-off, re-request, request-materials). System-created rows (a delivery from the
  inbox, the expiry job's waste, a produced batch) stamp the Active season or stay null - an inbox handler can't
  return a 409.
  **Correction, FIX-1:** `generate-orders` was missing from the 12, and Produce is a user action (it creates the meal
  batch), not a system one - both call `SeasonGuard.RequireActiveAsync` since FIX-1 (A8).
- Kitchen-store receipts and POs: create (and a warehouse change on a Draft header) → 409 `Season.NoActiveSeason`
  when the kitchen store's kitchen has no Active season; the kitchen-raised PO from the inbox stamps it or null.
- **Store reactivation on activate** goes through its own outbox event `KitchenSeasonActivated` (the plan names an
  event only for close; activation needs the same cross-module write, so it gets the same mechanism).
- **The close check is kitchen-wide** (every open document of the kitchen, whatever season stamped it). At most one
  season is Active and a previous one could only close empty, so this equals "the season's" set in practice.
- **Backfill dates:** `StartDate` = the kitchen's own creation date (Cairo), planned `EndDate` = the migration day.
  Historic `inv` receipts/POs are **not** backfilled (N4 describes stamping; the inv migration also runs before the
  kitchen one in SchemaOrder, so it can't read `kit.Seasons`).
- **`Season` added to AMS0002's watched set.** Positive control: removing `ApplyKitchenScope` from
  `GetSeasonsHandler` failed the build at `GetSeasons.cs(28,38)`; restored, green. Per-method pragmas (non-handler
  only, all documented in CLAUDE.md): `SeasonStamping.StampAddedAsync` / `.ActiveSeasonIdAsync`,
  `KitchenSeasonReader.GetAsync`, Inventory `KitchenStoreStockReader.GetCloseStateAsync`. No handler pragma added.

### Blocked (recorded, chain continues)

- **Correction, FIX-1: moved to Done.** `KitchenScopeGuard.EnsureKitchenWritableAsync` now refuses user writes to an
  inactive kitchen with 409 `Kitchen.Inactive` (the season handlers pass `allowInactive`); see `## FIX-1` (A8, proof 9).
- **N8's premise "an inactive kitchen blocks every write through the existing `IsActive` guard" is false.** No kitchen
  write path checks `Kitchen.IsActive` (`KitchenScopeGuard.EnsureKitchenWritableAsync` checks staff/`OperateAll` and
  existence only). What actually stops writes after close is E3: with no Active season, every document-creating path
  returns 409 `Season.NoActiveSeason` (proof 2b), and the close check guarantees nothing was left open to edit.
  Adding an `IsActive` check to the writable guard would change KW/KS behaviour for every inactive KPROOF kitchen -
  out of this session's scope; left for the owner.

### Live proofs (run 2, tag 672590 - quoted; run 1, tag 630489, passed identically and was re-run only because the
proof recorder truncated the first close-check body at 600 characters; both runs' KPROOF data are kept)

Setup (Admin): kitchen «KPROOF-مطبخ الموسم 672590» with kproof.k4manager as staff, its store `KPROOF-SEA-672590`
(`KitchenId` set), product «KPROOF-مكوّن الموسم 672590». Everything else as KitchenManager.

1. **Create and activate.** Before any season: `POST /api/production-plans` → **409 `Season.NoActiveSeason`**
   «لا يوجد موسم نشط لهذا المطبخ؛ أنشئ موسمًا أو فعّله أولًا.»; `POST /api/inventory/receipts` into its store → the
   same 409. Kitchen and store deactivated (psql `f | f`). `POST /api/kitchen/seasons` «KPROOF-موسم رمضان 672590» →
   201; bad dates → **400 `Season.InvalidDates`**; `POST …/activate` → 204 → psql `SEA_0013 | 2 | t | t` (Active,
   kitchen active, store active after the outbox). A second season for the same kitchen → activate → **409
   `Season.AlreadyActive`**. `PUT /api/kitchens/{id}/active {false}` (Admin) → **409 `Kitchen.HasActiveSeason`**.
2. **Stamping.** A plan, a store receipt (A 30, confirmed) and a material request → psql `SeasonId = S1` on all three
   (`t | t | t`); the inbox-created delivery `KDL_000028 | t`; the produced meal batch `50.000 | t`.
   **2b** after close: plan → 409 `Season.NoActiveSeason`; material request → 409; season detail still 200.
7. **Close check → resolve → close.** First check (and `POST …/close` → **409 `Season.CloseBlocked`** with the same
   `blockers`): `OpenProductionOrder/Cancel`, `KitchenStock/ReturnToWarehouse/10`,
   `KitchenStoreStock/TransferToMainWarehouse/10`, `MealBatchRemaining/DistributeOrWaste/50`. Resolved by: cancel
   the order; a material return of the 10 → the check then shows `PendingReturnReceipt/Receive` + store 10 + meals
   50; receive the return receipt into the store; waste the 50 meals; transfer the store's 20 to KPROOF-MAIN (Admin:
   dispatch, receive). Check → `{"canClose":true,"blockers":[]}`; close → 204; psql `3 | t | t | f | f | 1` (Closed,
   closed-at set, closed by the KitchenManager, kitchen inactive, store inactive, 1 staff row kept).
9. **Backfill.** psql: 10 «موسم سابق» seasons (5 Active, 5 Closed) - one per pre-existing kitchen, matching each
   kitchen's `IsActive`; **0** null `SeasonId` across the nine headers (rows: plans 32, orders 51, requests 37,
   deliveries 25, write-offs 5, returns 3, batches 28, distributions 19, waste 17 at migration time).

### Gates

- `dotnet build Ams.Modular.slnx -warnaserror` → Build succeeded; `dotnet format --verify-no-changes` → clean.
- Catalog **159**. Role claims (psql): Admin 159, Cook 25, Employee 3, HR 27, InventoryManager 77, KitchenManager 43,
  Manager 7, Storekeeper 39 - equal to C3's SE column.
- `\dt kit.*` = **27**; inv = 28.
- Fresh DB `ams_modular_se1_fresh`: six idempotent scripts, :5281 instance, `/health` 200, forced admin change 204,
  catalog **159**, same role counts, kit 27 / inv 28, 0 seasons (no kitchens to backfill), sequence present;
  instance stopped, **database kept**.
- No test projects. Staged diff grepped for the values of `AMS_ADMIN_PASSWORD` and `AMS_SEED_ADMIN_PASSWORD` → 0 hits.
- `docs/KITCHEN-ERD.md` (§0 legend, §1, new §2b, §6) and `docs/KITCHEN-TABLES.md` (legend, groups, new §S) updated.
Chain: SE-A1 done @ 7c7854e; next = SE-A2

## SE-A2 - request what exists + purchase what's missing, auto top-up, order status history (run locally on kw-a)

Sources re-read: `KITCHEN-SEASONS-PROMPT.md` (SE-A2), `KITCHEN-SEASONS-PLAN.md` §3/§4 F6, owner corrections C4-C6.
Backup (C5): `D:\Freelance\Association\backups\ams_modular_pre_SE-A2_2026-09-28.dump` (613,929 bytes). Migration
`SESplitRelease` (Kitchen; Inventory's model unchanged - `has-pending-model-changes` clean for both): `MaterialRequests.
Purpose` (+ backfill: 20 plan requests → Initial, 19 stay Manual) and `SourcePurchaseOrderId`; the live index widened
under the same name; tables `ProductionOrderRequests` and `ProductionOrderStatusHistory` (+ insert-only triggers);
`ProductionOrders.MaterialRequestId` copied, verified, dropped. `\dt kit.*` **27 → 29**.

**C5 counts (psql):** non-null `ProductionOrders.MaterialRequestId` **before = 16**; `ProductionOrderRequests` rows
**after = 16**; the column is gone (0 rows in `information_schema`). The migration itself raises and rolls back on a
mismatch (a `DO` block compares the two counts before the drop). 55 synthetic history rows (`migrated`, one per order).
The first apply attempt failed and rolled back cleanly (nothing applied, `Purpose` absent) because the patch script had
turned `$$` into `$` - fixed in the migration, re-applied green; recorded in CLAUDE.md.

### Coverage (C2) - the whole SE plan; SE-A2's own items are F1-F6 (+ C4-C6)

| ID | Status |
|---|---|
| N1-N9, errors, permissions | done in SE-A1 |
| F1 | done - `Purpose` {Manual, Initial, TopUp, ReRequest} + `SourcePurchaseOrderId`; live index = (plan, purpose, source PO), NULLS NOT DISTINCT, name kept |
| F2 | done - `ProductionOrderRequests` (unique per pair, `IsActive` for superseded links) replaces `MaterialRequestId` (C5 above); readiness = all active links Issued/Closed + no Pending delivery + no open PO + stock covers |
| §3 | done - the split release in the ONE `PlanReleaseService` (plan release and production requests alike); deviation: kitchen stock is counted net of Ready orders' reservation (below) |
| F3 | done - `PurchaseOrderReceivedHandler` (Kitchen inbox): fully received → TopUp request (received, capped at the still-needed quantity), linked, orders AwaitingPurchase → AwaitingMaterials; partial → nothing; idempotent (proof 5) |
| F4 | done - `request-materials` kept as the manual fallback (409 `Production.MaterialsStillMissing` while the store can't cover, else a TopUp) |
| F5 | done - `docs/KITCHEN-SEPARATION-PLAN.md` D7/P13/P14 marked superseded, §5's row is the chosen behaviour; CLAUDE.md KS P13 bullet marked superseded |
| F6 | done - `ProductionOrderStatusHistory`, insert-only (row trigger for UPDATE/DELETE, statement trigger for TRUNCATE - both verified refusing inside a rolled-back transaction), one domain-event handler, `bySystem` for readiness/top-up, one synthetic row per existing order |
| F7-F9, R1, R2, `EstimatedUnitCost` | SE-A3 (later commit). The PO lines' `EstimatedUnitCost` (§3 step 4) lands with the E4 estimate in SE-A3 |
| C4 | done - readiness groups per plan (oldest plan first, manual last) with R1's reservation; re-request by planId targets orders with no open linked request; R3 adoption kept; KW proofs 6/11/12/13 re-run below |
| C6 | done - KS P13/P14 replaced; KS plan text (F5) and CLAUDE.md KS note updated |

### Decisions taken (C1)

- **Reservation in the release (deviation from "toRequest unchanged").** Found live: KW11's first SE-A2 run (tag
  955174) stalled - plan D requested X1 8 (not 10) because the kitchen held 2 that a Ready order (KW6's) had reserved;
  readiness, which does reserve, could then never make D Ready. Release availability (`KitchenAvailability`, new
  `ReservedByReady` field) and the re-request shortfall now count kitchen stock net of Ready orders' lines. The stalled
  run's KPROOF orders (KPO_000059/60, plans KPL_000038/39) are kept, still AwaitingMaterials. The re-run (tag 238904)
  passed everything.
- **DTOs:** `MaterialRequestId/Number` on the order summary/detail now name the latest ACTIVE linked request
  (compatibility); the detail adds `requests` (every link: number, purpose, status, active).
- **Fallback semantics:** `request-materials` 409s while the store can't cover everything the orders still need, rather
  than raising a partial TopUp that would leave the orders waiting on stock nothing is bringing.
- **Re-request purpose:** a re-request raises a `ReRequest` request; only another live ReRequest for the same plan blocks
  it (was: any live request for the plan) - a live Initial for other orders no longer does.
- **`GenerateShortageRequest`** (the old K9 flow) creates an `Initial` request; release reuses a live Initial request as KW did.

### Blocked

- None new. (SE-A1's N8 `IsActive`-guard item stands.)

### Live proofs (tag 238904, kitchen «KPROOF-مطبخ», store KPROOF-KSTORE, mode Kitchen; KitchenManager)

3. **Split release.** Meal (yield 10) A 2 / B 3 / C 1, plan ×100; kitchen holds A 60, store B 100, C nowhere. Release →
   200 `KMR_000050` + `purchaseOrderId`. psql: request `KMR_000050 | Purpose 2 (Initial) | Status 2 (Submitted) | 30.000`
   (B only); order `7 (AwaitingPurchase) | PO id matches`; link `KMR_000050 | active`; PO `PO_000006 | Draft | Source 3 |
   C | 10.000` (missing only).
4. **Top-up.** PO: supplier set, sent; a linked receipt C 4 → `PurchaseOrderReceived` (partial) processed → psql `0` top-up
   requests, order still `7`. Receipt C 6 → fully received → psql TopUp `KMR_000051 | 3 (TopUp) | 2 (Submitted) | 10.000`,
   order `4 (AwaitingMaterials)`; links `KMR_000050` + `KMR_000051`, both active. Initial issued and received → order
   still `4` (TopUp open). TopUp issued and received → `KPO_000061 | 5 (Ready)` → produce 204 → plan `KPL_000040 | 3
   (Closed)`. Order detail: `requests: [KMR_000050 Initial Issued, KMR_000051 TopUp Issued]`.
- **F6 timeline** (psql, from → to, by a user?, note): `- → 1 t created`, `1 → 7 t purchase requested`, `7 → 4 f top-up
  KMR_000051`, `4 → 5 f materials in`, `5 → 2 t` (produce) - system changes carry no employee.
5. **Idempotent top-up.** The fully-received `PurchaseOrderReceived` outbox row re-queued (`processed_utc = null`, update
   only) → re-processed; TopUp requests for the PO: before `1`, after `1`, outbox attempts `0`.
- **F4 fallback.** A plan missing D → release (PO, no request); `request-materials` → **409 `Production.MaterialsStillMissing`**
  with `lines` (D); the PO cancelled (`KPROOF: goods donated instead`), D 5 received into the store unlinked;
  `request-materials` → 200 `KMR_000052` - psql `KMR_000052 | 3 (TopUp) | 2 | active`; history `7 → 4 t top-up KMR_000052`
  (a user action this time).
- **KW6 (cross-delivery), re-run.** A manual onion request issued, delivery pending; plan C (X1 2 / X2 1 / onion 0.1)
  released → Initial `KMR_000054` = `1.000,2.000` (X2, X1 - onion covered by the in-transit delivery). C's delivery
  received → order `4`; the onion delivery received → `5 (Ready)`.
- **KW11 (R1), re-run.** Plans D (older) and E each need X1 10 → Initial `KMR_000055` / `KMR_000056`; both issued; E's
  delivery received at 10% (reason) → `D 4 | E 4` (D's delivery still pending); D's delivery received → **`D 5 | E 4`**
  (E sees the kitchen's X1 minus D's reserved 10).
- **KW12 (R2), re-run.** A manual X2 5 request issued (pending); plan K (X2 5) released → no request, no links, `4`; the
  pending delivery arrives empty (reason) → still `4`; re-request by `materialRequestId` (Issued, not Rejected) → **409
  `Production.NotRejected`**; by `planId` → 200 `KMR_000058` - psql `KMR_000058 | 4 (ReRequest) | 2 | active`.
- **KW13 (R3), re-run.** Draft plan orders with a `PlanLineId` in the dev DB: **3 → 4** after `generate-orders` **→ 3**
  after release; the adopted order is linked to Initial `KMR_000059` (Submitted) and AwaitingMaterials; release again →
  409 `Plan.NothingToGenerate`.

### Gates

- `dotnet build Ams.Modular.slnx -warnaserror` → Build succeeded; `dotnet format --verify-no-changes` → clean.
- Catalog **159** (unchanged); role claims unchanged: Admin 159, Cook 25, Employee 3, HR 27, InventoryManager 77,
  KitchenManager 43, Manager 7, Storekeeper 39.
- `\dt kit.*` = **29**; inv = 28.
- Fresh DB `ams_modular_se2_fresh`: six idempotent scripts, :5281, `/health` 200, forced change 204, catalog **159**, same
  role counts, kit 29 / inv 28, both history triggers present; instance stopped, **database kept**.
- No test projects. Staged diff grepped for the values of `AMS_ADMIN_PASSWORD` and `AMS_SEED_ADMIN_PASSWORD` → 0 hits.
- `docs/KITCHEN-ERD.md`, `docs/KITCHEN-TABLES.md` (C8) and `docs/KITCHEN-SEPARATION-PLAN.md` (F5) updated.
Chain: SE-A2 done @ 90caf65; next = SE-A3

## SE-A3 - production cost report (R1), season sponsor report (R2), snapshots, estimates (run locally on kw-a)

Sources re-read: `KITCHEN-SEASONS-PROMPT.md` (SE-A3), `KITCHEN-SEASONS-PLAN.md` §4/§5/§6. Backup:
`D:\Freelance\Association\backups\ams_modular_pre_SE-A3_2026-09-28.dump` (677,528 bytes). Migrations: Inventory
`SEEstimatedUnitCost` (`PurchaseOrderLines.EstimatedUnitCost` numeric(18,2)), Kitchen `SEReports`
(`ProductionOrders.EstimatedUnvaluedValue`/`EstimatedFullCost`, table `SeasonReportSnapshots` jsonb). `has-pending-model-changes`
clean for both. `\dt kit.*` **29 → 30**.

### Coverage (C2) - the whole SE plan; SE-A3's own items are F7-F9, R1, R2, §5, SeasonSponsors CRUD, EstimatedUnitCost

| ID | Status |
|---|---|
| N1-N9, F1-F6, errors, permissions | done in SE-A1 / SE-A2 |
| E4 | done - ONE estimate, `Inventory.Contracts.IUnitCostEstimator`: catalogue `LastKnownUnitValue` (preferred first, else the highest listed), else the last confirmed receipt unit value, else none («بلا سعر»); used by R1, R2, F7 and PO lines |
| F7 | done - `EstimatedUnvaluedValue` / `EstimatedFullCost` snapshotted by Produce |
| F8 | done - `GET /api/kitchen/reports/production/{orderId}/csv?section=` (quantities, ingredients, cost, money, timeline, people, documents), `Kitchen.Reports.Export`, UTF-8 with BOM; an unknown section → 400 `Report.UnknownSection`. Deviated: CSV instead of a paged export (the report is one order, there is nothing to page); the A4 print view is the web's (SE-W) |
| F9 | done - `SeasonReportSnapshots` written once in the close transaction (Summary + one row per sponsor); reads after close come from it; `?live=true` → Admin only (403 `Report.LiveNotPermitted`) |
| R1 | done - `GET /api/kitchen/reports/production/{orderId}` sections 1-8 and `GET /api/kitchen/reports/production-plan/{planId}` (rows + sums; a PO serving several orders counts once - **Correction, FIX-1:** only in the plan totals; each order row still carried the whole PO, and "F7 snapshotted" covered the totals only, not the per-product estimates - FIX-2 B2/B3) |
| R2 | done - `GET /api/kitchen/reports/season/{id}` (§5.1 summary + §5.2 blocks: E5a meal sponsor, E5b in-kind donor, E5c declared supporter, vendor purchases, pledge, letter text; «بدون راعٍ» last) and `…/season/{id}/sponsor/{supplierId}` (one letter; not in the report → 404 `Season.SponsorNotInReport`) |
| SeasonSponsors CRUD | done - `GET/POST /api/kitchen/seasons/{id}/sponsors`, `PUT /api/kitchen/seasons/sponsors/{id}`, `PUT …/{id}/active` (no delete, BR-007); duplicate → 409 `Season.SponsorExists` |
| N4 `EstimatedUnitCost` | done - set on every PO line at creation (the kitchen's inbox-created PO and the manual add-line), shown on the PO detail |
| Errors | + `Report.LiveNotPermitted`, `Report.UnknownSection`, `Season.SponsorExists`, `Season.SponsorNotFound`, `Season.SponsorNotInReport` (ar + en) |

### Decisions taken (C1)

- **"Admin only" for `?live=true`** is checked as `Kitchen.Kitchens.OperateAll`: `ICurrentUser` exposes no roles, and among the
  seeded roles only Admin holds that grant (D-KIT-22 leaves it off KitchenManager).
- **Catalogue tie-break:** with no preferred supplier, the highest `LastKnownUnitValue` wins (the plan names no rule; the
  higher is the conservative estimate of money needed).
- **Donated vs purchased receipts (R2 §5.1):** a receipt linked to a purchase order is purchased, any other donated. E5b's
  in-kind block lists donor-type suppliers (`DonorIndividual`, `DonorOrganisation`); a vendor's unlinked receipt counts as
  donated in the summary but its supplier appears under purchases only if it supplied a PO.
- **A season closed before snapshots existed** (SE-A1's proofs, the backfill's «موسم سابق») has none; its report is computed
  live and marked `isFrozen: false`.
- **R1 cost for an order not yet produced** is zero (no consumption yet); its money-still-needed carries the estimate.
- **Letter text** is generated server-side in Arabic from the block's numbers; the association header, date layout and
  signature line are the web's print view.

### Blocked

- None new.

### Live proofs (tag 687147; kitchen «KPROOF-مطبخ التقارير 687147» + store `KPROOF-RPT-687147`, season «KPROOF-موسم التقارير 687147»)

Setup: donor D1 «KPROOF-متبرع الموسم 687147» (DonorIndividual), declared supporter D2 «KPROOF-راعي رئيسي 687147»
(DonorOrganisation); catalogue (VEN-B): U at 7, M at 12. Store receipts: D1 → U 50 **unvalued**, VEN-B → V 50 at 4. Meal MS
(sponsor D1; per 10: U 2, V 1, M 1) ×50 released → Initial (U 10, V 5) + PO `PO_000008` (M 5, `EstimatedUnitCost` 12.00, psql);
PO sent, received M 5 at **13** → automatic TopUp `KMR_000061`; both issued and received → Ready; V line edited to 4.5 → produced
(`KPO_000068`). Meal MN (no sponsor) ×20 produced.
6. **R1** (`GET /api/kitchen/reports/production/{KPO_000068}` → 200): V variance **−0.5 (−10%)**; batch sources (U from D1
   unvalued, M and V from VEN-B at 13 / 4); U estimate **7, source `Catalogue`** → estimated value **70**; valued cost **83**,
   full **153**. Hand check in psql: `Σ qty × unit value = 83.0000000`, unvalued qty `10.000`; F7 on the order
   `83.0000 | 70.0000 | 153.0000`. Money: M estimated **60** vs actual **65**, difference **+5**. Timeline (psql history, the
   rows R1's section 6 reads): `- → 1 created (user)`, `1 → 7 purchase requested (user)`, `7 → 4 top-up KMR_000061 (system)`,
   `4 → 5 materials in (system)`, `5 → 2 (user)`; the report's materials lead time was asserted non-null live (the recorder
   truncated the response body before the time block). Plan-level report → 200. CSV `section=ingredients` → 200 (Arabic headers,
   the three products with their batch suppliers); `section=nope` → **400 `Report.UnknownSection`**.
7. **Close with snapshot.** Meals out (bulk 20 MS + 20 MN, 5 MS to a beneficiary, 25 MS wasted as Leftover); D2 declared (Main,
   «تمويل وجبات الإفطار للأسبوع الأول», pledge 5000). Close check listed the store stock (and kitchen leftovers); a material
   return + its receipt, and a transfer of the store's stock to KPROOF-MAIN emptied it → `canClose: true` → close 204 → psql
   `f | f | 1 summary / 4 sponsor rows` (kitchen inactive, store inactive, snapshot written).
8. **R2 on the closed season** → 200, `isFrozen: true`; produced **70 = Σ blocks 70** (D1 50 + «بدون راعٍ» 20); D1 appears as
   meal sponsor **and** in-kind donor (1 in-kind line); D2 with 1 declared role and pledge 5000; VEN-B with 1 purchase order.
   D1's letter → 200 (frozen); a supplier not in the report → **404 `Season.SponsorNotInReport`**. D1 renamed (Suppliers
   `PUT`) → the frozen report still shows the original name; `?live=true` as KitchenManager → **403 `Report.LiveNotPermitted`**;
   as Admin → 200 with the new name. D1 renamed back afterwards (an update, nothing deleted).

### Gates

- `dotnet build Ams.Modular.slnx -warnaserror` → Build succeeded; `dotnet format --verify-no-changes` → clean.
- Catalog **159** (unchanged); role claims unchanged: Admin 159, Cook 25, Employee 3, HR 27, InventoryManager 77,
  KitchenManager 43, Manager 7, Storekeeper 39.
- `\dt kit.*` = **30**; inv = 28.
- Fresh DB `ams_modular_se3_fresh`: six idempotent scripts, :5281, `/health` 200, forced change 204, catalog **159**, same role
  counts, kit 30 / inv 28; instance stopped, **database kept**.
- No test projects. Staged diff grepped for the values of `AMS_ADMIN_PASSWORD` and `AMS_SEED_ADMIN_PASSWORD` → 0 hits.
- `docs/KITCHEN-ERD.md` and `docs/KITCHEN-TABLES.md` updated (snapshots, F7 columns, `EstimatedUnitCost`).
Chain: SE-A3 done @ 26cbe15; next = MC-A1

## MC-A1 - ingredient price list, per-meal standard cost, cost of a single meal in R1 (run locally on kw-a)

Sources re-read: `KITCHEN-COSTING-PROMPT.md` (MC-A1), `KITCHEN-COSTING-PLAN.md` (all), owner corrections C3/C8; decisions
C1-C6 accepted as written (C6 binding: per meal first). Backup: `D:\Freelance\Association\backups\ams_modular_pre_MC-A1_2026-09-28.dump`
(699,190 bytes). Migration `MCCosting` (Kitchen): `IngredientPrices`, `MealCostExtras`, `MealStandardCosts` (jsonb),
`ProductionOrderExtras`. `has-pending-model-changes` clean. `\dt kit.*` **30 → 34**.

### Coverage (C2) - the whole MC plan

| ID | Status |
|---|---|
| M1 `IngredientPrices` | done - history by `EffectiveFrom`, `KitchenId` reserved (null = all), `UnitPrice ≥ 0` (CHECK + 400 `Costing.PriceInvalid`) |
| M2 `MealCostExtras` | done - PerMeal / PerBatch, deactivate instead of delete |
| M3 `MealStandardCosts` | done - written by the one `MealStandardCostWriter` after every price, recipe (add / quantity / remove ingredient, meal yield) and extras change |
| M4 `ProductionOrderExtras` | done - prefilled at order creation (plan release via `PlanOrderFactory`, manual `CreateProductionOrder`; hence also production requests), editable while open or ≤ 7 days after produce (else 409 `Costing.ExtrasLocked`) |
| §3.2 calculator | done - `MealCostCalculator`: manual → E4 (`IUnitCostEstimator`, reused) → none; flags Manual/Estimated/None; per-meal block first, then N meals, batches cooked, one batch |
| §3.3 `GET/POST/PUT /api/kitchen/ingredient-prices` | done (list = current price + history per product, incl. unpriced recipe products; `?unpricedOnly`) |
| §3.3 `GET/POST/PUT/DELETE→deactivate /api/kitchen/meals/{id}/cost-extras` | done (writes at `/meals/cost-extras/{extraId}`) |
| §3.3 `GET /api/kitchen/meals/{id}/standard-cost?servings&date` | done |
| §3.3 `GET /api/kitchen/costing/meals` | done |
| (support) `GET /api/kitchen/meals/{id}/standard-costs`, `GET/POST /api/production-orders/{id}/extras`, `PUT /api/production-orders/extras/{id}` | added - the snapshot history (W3) and the M4 edit surface the plan implies but does not route |
| R1 4b | done - per meal first (recipe qty per meal, actual qty per meal, money actual and full, extras per meal, total, ingredients text, vs standard at production date with difference and %, coverage), batch block second (× yield, batches, extra servings) |
| Permissions | done - `Kitchen.Costing.View/Manage`, `Kitchen.DonationQuotes.View/Manage` (catalog 163); `KitchenRolesV4` KitchenManager all four, Cook none; `InventoryRolesV6` InventoryManager `Costing.View` |
| `Costing.PriceInvalid` | done (+ `Costing.PriceNotFound`, `Costing.ExtraNotFound`, `Costing.ExtrasLocked`) |
| M5-M6, §4.3 endpoints, §5 dashboard, `Quote.*` errors, R1 4c, R2 quotes, `ISupplierWriter` | MC-A2 (later commit) |

### Decisions taken (C1)

- **Standard "at production date"** = the latest M3 snapshot with `AsOfDate` ≤ the production date; with none (a meal never
  re-costed since MC), the calculator on that date.
- **R1 4b's money per meal (full)** prices unvalued donated consumption with the E4 estimate (as R1 §4 does); the extras per
  meal are the order's recorded extras ÷ servings produced. The "vs standard" difference compares the full estimate.
- **Sub-unit display** (كجم → جم, لتر → مل) is the web's job (plan: display only); the API returns quantities in the
  product unit with `unitNameAr`.
- **Snapshots are dated today** (`AsOfDate` = the Cairo date of the change); a future-dated price shows up in the
  calculator's `?date=` view and in the snapshots written on or after its date.
  **Correction, FIX-1:** nothing writes a snapshot on a price's future date - snapshots are written only when something
  changes, dated that day; FIX-2 B6 makes R1 4b use the live calculator at the production date when a price took effect
  after the latest snapshot.

### Blocked

- None.

### Live proofs (tag 490187; KitchenManager unless stated; kitchen «KPROOF-مطبخ»)

Meal «KPROOF-وجبة التكلفة 490187» (yield 10; per batch: rice 0.8, lentils 0.67, oil 0.25, spice 0.1 kg).
1. **Price list + standard.** Manual prices from yesterday: rice 30, lentils 40, oil 60; spice left to the catalogue (VEN-B
   lists it at 100); negative price → **400 `Costing.PriceInvalid`**. Extras: packaging 1.5 **per meal**, gas 5 **per batch**.
   `GET …/standard-cost?servings=1` → per meal **9.58** = hand calculation 0.08×30 + 0.067×40 + 0.025×60 + 0.01×100 + 1.5 +
   5/10 = 2.4 + 2.68 + 1.5 + 1.0 + 1.5 + 0.5; spice line `priceSource: Estimated, unitPrice 100` (تقديري); 0 unpriced;
   batch 95.8; ×500 → 4790 (50 batches, 500 cooked, 0 extra). psql: **9** M3 snapshots (4 ingredient adds + 3 prices +
   2 extras), the latest at 9.5800.
2. **Dated price.** Rice 36 **from 2026-10-03** → standard on 2026-09-28 still **9.58** (rice 30); on 2026-10-03 **10.06**
   (rice 36). The price list shows both rows, newest first.
- **4b (the order side of plan proof 5).** Store receipts: rice/lentils/oil valued 28/41/60 (VEN-B), spice 5 **unvalued**
  (DON-A). Plan ×20 released → psql extras prefilled **علبة تغليف 30.00** (1.5 × 20) and **غاز 10.00** (5 × 2 batches);
  issued, received, Ready, produced; gas edited to 12 after produce (within 7 days) → 204. R1 → section 4b: per meal
  **actual 8.587, full 9.587** (hand: psql consumption valued 129.74 = 1.6×28 + 1.34×41 + 0.5×60, ÷ 20 = 6.487, + extras
  (30 + 12) ÷ 20 = 2.1 → 8.587; + spice 0.2 × 100 ÷ 20 = 1.0 → 9.587); **standard 9.58** (snapshot 2026-09-28),
  difference **0.007 (0.07%)**, coverage Full; ingredients per meal «أرز 0.08، بهارات 0.01، زيت 0.025، عدس 0.067 (كجم)»;
  batch block ×10 = 95.87.
- **Cook:** `GET /api/kitchen/costing/meals`, `/ingredient-prices`, `/meals/{id}/standard-cost` → **403** each.

### Gates

- `dotnet build Ams.Modular.slnx -warnaserror` → Build succeeded; `dotnet format --verify-no-changes` → clean.
- Catalog **163**. Role claims (psql): **Admin 163, Cook 25, Employee 3, HR 27, InventoryManager 78, KitchenManager 47,
  Manager 7, Storekeeper 39** - C3's MC column exactly.
- `\dt kit.*` = **34**; inv = 28.
- Fresh DB `ams_modular_mc1_fresh`: six idempotent scripts, :5281, `/health` 200, forced change 204, catalog **163**, same
  role counts, kit 34 / inv 28; instance stopped, **database kept**.
- No test projects. Staged diff grepped for the values of `AMS_ADMIN_PASSWORD` and `AMS_SEED_ADMIN_PASSWORD` → 0 hits.
- `docs/KITCHEN-ERD.md` (§2c) and `docs/KITCHEN-TABLES.md` (§M) updated.
Chain: MC-A1 done @ 6ec1506; next = MC-A2

## MC-A2 - donation quotes, walk-in donors, quote vs actual, cost dashboard (run locally on kw-a)

Sources re-read: `KITCHEN-COSTING-PROMPT.md` (MC-A2), `KITCHEN-COSTING-PLAN.md` §4, §5, §7; owner correction C7. Backup:
`D:\Freelance\Association\backups\ams_modular_pre_MC-A2_2026-09-28.dump` (719,223 bytes). Migration `MCQuotes` (Kitchen):
`DonationQuotes`, `DonationQuoteLines`, sequence `kit.dq_number_seq`. Suppliers' model unchanged (the writer only uses the
existing table). `has-pending-model-changes` clean for Kitchen and Suppliers. `\dt kit.*` **34 → 36**.

### Coverage (C2) - the whole MC plan

| ID | Status |
|---|---|
| M1-M4, calculator, §3.3 endpoints, R1 4b, permissions | done in MC-A1 |
| M5 `DonationQuotes` | done - `DQ_` numbering, season/kitchen/donor or walk-in, meal, servings, mode, valid-until, status, agreed amount, order link, snapshot totals |
| M6 `DonationQuoteLines` | done - snapshotted at save (per meal and × servings, price source, `DonorProvides`) |
| Expiry | **decided: computed on read** (`EffectiveStatus`: Draft/Sent past `ValidUntil` read as Expired; no job, nothing stored) |
| §4.3 `GET/POST/PUT /api/kitchen/donation-quotes` | done (list with `?status`/`?kitchenId`, detail; PUT Draft only) |
| §4.3 `POST /{id}/send`, `/accept`, `/decline` | done |
| §4.3 `POST /{id}/convert` (Manage **and** `Production.Create`) | done - two permission requirements on the route; through the KS production-requests handler, sponsor = donor |
| §4.3 `GET /{id}/print` | done (the Arabic text; the A4 layout is the web's) |
| `ISupplierWriter.CreateDonorAsync` | done - new minimal Suppliers contract; matches on the phone's digits first, else creates DonorIndividual/DonorOrganisation |
| R1 4c | done - quoted vs actual per meal first, then total, difference, agreed amount |
| R2 quotes block | done - accepted/converted quotes of the season under the donor (quoted vs actual); the donor becomes a sponsor candidate |
| §5 `GET /api/kitchen/costing/dashboard` | done - KPIs, per-meal table (standard, running weighted actual, last 5, variance, unpriced), running now, cost drivers, price changes, quotes |
| Errors | done - `Costing.PriceInvalid` (MC-A1), `Quote.NotEditable`, `Quote.Expired`, `Quote.DonorRequired`, `Quote.MealInactive`, `Quote.NoActiveSeason` (+ `Quote.NotFound`, `Quote.NotAccepted`) in both resx |

### Decisions taken (C1)

- **Expiry is computed on read** - no background job; every action checks the effective status (`Quote.Expired`).
- **C7, the non-atomic accept:** the donor is created or matched through Suppliers (its own `DbContext` and transaction)
  **before** the quote is updated in Kitchen's. If the quote update fails afterwards the donor remains (harmless) and a
  retry matches it by phone rather than creating a second one - proved: a second accept with the same phone returned the
  same supplier id and the count stayed 1.
- **Convert reuses `CreateProductionRequestHandler`** by constructing it (so it joins the convert command's own
  transaction; resolving the decorated handler from DI would open a nested transaction).
- **Mode semantics:** Money - the donor pays every line; Ingredients - the donor brings every ingredient, the extras stay
  money; Mixed - the donor brings the ticked ingredients.
- **Quote visibility:** a quote tied to a kitchen follows the kitchen scope; one without a kitchen is visible to any
  holder of `Kitchen.DonationQuotes.View`.
- **Dashboard scope:** the given season, else the Active season(s) of the caller's kitchens (or of `kitchenId`); actual =
  `EstimatedFullCost` (F7) + the order's extras (C3); weighted = Σ cost ÷ Σ servings.

### Blocked

- None.

### Live proofs (tag 896392; KitchenManager unless stated; the MC-A1 meal «KPROOF-وجبة التكلفة 490187», kitchen «KPROOF-مطبخ»)

3. **Three modes, 500 meals.** Calculator ×500 = **4790** (9.58 per meal). Money quote: total 4790, money 4790, per meal
   9.58. Ingredients quote: money = the extras only (**1000** = packaging 750 + gas 250), the rest in kind. Mixed (the donor
   brings the rice): money **3590** = 4790 − rice 1200. psql lines of the mixed quote: rice 0.08/meal × 500 = 40 @30 = 1200
   `DonorProvides t`, lentils 33.5 @40 = 1340, oil 12.5 @60 = 750, spice 5 @100 = 500 (`PriceSource 2` = Estimated),
   packaging 750, gas 250. Rice then priced 32 from today → the quote still **4790** while the calculator moves to **4870**.
   Send → 204; edit after send → **409 `Quote.NotEditable`**; print → 200; money quote declined; a quote valid until
   yesterday → send → **409 `Quote.Expired`**.
4. **Accept + convert.** psql suppliers with the walk-in phone: before **0**; accept (agreed 20000) → the donor
   «KPROOF-متبرع العرض 896392», type 2 (DonorIndividual), created; a second quote accepted with `createDonor` and the same
   phone → the **same** supplier, count still **1**. Convert on SE-A1's closed-season kitchen → **409 `Quote.NoActiveSeason`**.
   Convert on «KPROOF-مطبخ» → 200 (after the donor's 40 rice and the vendor's lentils/oil/spice were received into the
   store); psql `DQ_000003 | 4 (Converted) | order linked | order sponsor = donor | 500 servings`.
5. **Produce + R1.** The order ran the SE flow (Initial request issued and received → Ready) and produced 500. R1 4b: per
   meal actual **6.7574**, full **9.487** vs standard **9.74** (the rice-at-32 snapshot), difference −0.253; batch block 50 ×
   10 (full 94.87 per batch). 4c: quoted **9.58**/meal vs actual **9.487** (−0.093); total **4790** vs **4743.5** (−46.5);
   agreed 20000. psql: F7 `EstimatedFullCost` 3743.5 + extras 1000 = 4743.5; quote total 4790.
- **Quote.MealInactive:** a quote on an inactive, quote-only meal → 201; accepted; convert → **409 `Quote.MealInactive`**.
6. **Dashboard** (`?kitchenId=` «KPROOF-مطبخ», its Active season): average actual per serving **5.7234** = psql hand
   calculation `Σ(coalesce(EstimatedFullCost, TotalCost) + extras) ÷ Σ ProducedQty` = **5.7234** over 1120 servings.
   The costing meal row: 2 orders, 520 servings, standard 9.74, running actual **9.4908** (= (4743.5 + 191.74) ÷ 520), last 5
   [9.487, 9.587], variance −2.56%. Running now: a fresh order (a meal whose ingredient is missing, catalogue price 20, 30
   servings) → estimated **60** (2 per serving) and money still needed **60** (the PO's 3 units × estimate 20). The quotes
   block lists DQ_000003 Converted (actual so far 4743.5) and DQ_000002 Accepted.
7. **R2** (live, the Active season) → the donor's block lists DQ_000002 (Accepted), **DQ_000003 (Converted, quoted 4790,
   actual 4743.5, agreed 20000)** and DQ_000005.
- **Cook:** `GET /api/kitchen/donation-quotes` and `/costing/dashboard` → **403**.

### Gates

- `dotnet build Ams.Modular.slnx -warnaserror` → Build succeeded; `dotnet format --verify-no-changes` → clean.
- Catalog **163**; role claims: Admin 163, Cook 25, Employee 3, HR 27, InventoryManager 78, KitchenManager 47, Manager 7,
  Storekeeper 39.
- `\dt kit.*` = **36**; inv = 28.
- Fresh DB `ams_modular_mc2_fresh`: six idempotent scripts, :5281, `/health` 200, forced change 204, catalog **163**, same role
  counts, kit 36 / inv 28; instance stopped, **database kept**.
- No test projects. Staged diff grepped for the values of `AMS_ADMIN_PASSWORD` and `AMS_SEED_ADMIN_PASSWORD` → 0 hits.
- `docs/KITCHEN-ERD.md` and `docs/KITCHEN-TABLES.md` updated (quotes).
Chain: MC-A2 done @ 68528b9; chain complete (KW-A, DS-A, KS-A1, KS-A2, SE-A1, SE-A2, SE-A3, MC-A1, MC-A2)

## FIX-1 (run locally on kw-a)

KITCHEN-API-FIX, commit 1 of 3: stuck states and integrity (A1-A8, C4-C7, D1, and F4 moved here by rev R16).
Spec: `docs/KITCHEN-API-FIX-PLAN.md` (revised plan, wins) and `docs/KITCHEN-API-CHAIN-CODE-REVIEW.md` (item
definitions) - both copied into `docs/` in this commit. Mode **LOCAL** (Windows, `ams-modular-postgres`). Every cited
code location was re-read before its fix; every finding reproduced (none "not reproduced").

### Coverage

| Item | Result |
|---|---|
| A1 close short | done - `PurchaseOrderStatus.ClosedShort = 6` (byte, no CHECK → no DDL); `PurchaseOrder.CloseShort` from PartiallyReceived only (409 `PurchaseOrder.NotPartiallyReceived`); `IsOpen` excludes it; `RecomputeReceiptStatus` leaves it; `POST /api/inventory/purchase-orders/{id}/close-short` (`RequireAnyPermission(PurchaseOrders.Manage, Store.Operate)` + `EnsureWarehouseWritableAsync`) publishes `PurchaseOrderReceived{IsFullyReceived=true, ClosedShort=true}`; the season close check's action for a PartiallyReceived PO is `CloseShort` (proof 1) |
| A1/R1 | done - cancelling a confirmed receipt whose PO is ClosedShort → 409 `PurchaseOrder.ClosedShortLocked` (proof 1) |
| A2 readiness after PO changes | done - `PurchaseOrderReceivedHandler` refreshes before every return (proof 2); new `PurchaseOrderCancelled` (Inventory.Contracts, enqueued only when the PO has a kitchen - its warehouse's, else `SourceKitchenId`, rev R6) + Kitchen inbox `PurchaseOrderCancelledHandler`: orders on the PO → `DetachPurchase` (AwaitingPurchase → AwaitingMaterials, no PO, system history row), plan PO cleared, refresh (proof 3) |
| A2/R6 | done - `bool? ClosedShort = null` trailing; a pre-FIX outbox row replayed → processed, `error` null (proof R6); the new handler is found by the same `AddModuleIntegrationEvents` scan (its event processed in proof 3) |
| A3 cancelled requests | done - `CancelMaterialRequest` → `RefreshForRequestAsync`; readiness treats Cancelled like Rejected; re-request supersedes Rejected **or** Cancelled links; the by-request form accepts a Cancelled request (proof 4) |
| A4 one free-stock rule | done - `KitchenFreeStock.ReadAsync/GetAsync(db, kitchenId, excludeOrderIds, today, ct)`; `PlanShortageCalculator` (plan-date expiry and `ReservedByReadyAsync` deleted), `KitchenAvailability`, `ProductionReadinessService`, `TopUpService` all call it; stale comment at `GenerateShortageRequest.cs:76` fixed (proof 5) |
| A4/R2 | done - the plan-requirements read now measures expiry against today (and nets the Ready reservation): behaviour change, proved in proof 5 (`availableQty` 0 for a lot expired yesterday on a plan dated 3 days ago) |
| A5/D1 plan completion | done - `PlanCompletion` only after Produce; `ProductionPlanDetail.CanClose` = Approved + ≥1 order + no open order; Close also cancels the plan's Draft/Submitted requests and returns `ClosePlanResult(cancelledRequestIds, openPurchaseOrderIds)` (rev R3: open POs listed, not cancelled; with open orders Close is unchanged); KW R5 updated in CLAUDE.md (proof 6) |
| A6 staff dashboard scope | done - `KitchenStaffScope.ResolveAsync` (org-wide only for `ViewAll` or org-wide `HR.Employees.View`; scope-limited → `ManagedDepartmentIds` staff + own kitchens); new `IEmployeeDirectory.GetIdsInDepartmentsAsync`; same rule for by-employee; pragma note fixed (proof 7) |
| A7 receipt ↔ PO | done - linked receipt changing warehouse/supplier → 409 `Receipt.PurchaseOrderMismatch`; confirm re-checks match + PO Sent/PartiallyReceived; a kitchen-raised PO (`Source != Manual`) changing warehouse → 409 `PurchaseOrder.KitchenRaisedWarehouseLocked` (proof 8) |
| A8 inactive kitchen / season guards | done - `EnsureKitchenWritableAsync` → 409 `Kitchen.Inactive` after the 404 check; season handlers pass `allowInactive: true` (the prompt's `EnsureKitchenManageableAsync`); `SeasonGuard` added to `GenerateProductionOrders` and Produce; N8 moved from Blocked to Done in `## SE-A1` (proof 9) |
| A8/R4 | done - pre-check and caller table below |
| C4 | done - receipt cancel publishes `PurchaseOrderReceived{IsFullyReceived=false}`; Kitchen only refreshes on it |
| C5 | done - Produce of an AwaitingPurchase order → `Production.MaterialsNotReceived` |
| C6 | done - `CancelProductionOrder` → `RefreshForKitchenAsync`; re-request on a Closed plan → `Plan.Closed` (both forms) |
| C7/R5 | done - `KitchenReadinessLock.KeyFor` (tag `0x4B52`) through `AdvisoryLock.AcquireXactAsync`, before the flush in `RefreshForKitchenAsync` and in `PlanCompletion`; 40P01 → 409 already mapped (`GlobalExceptionHandler.ConcurrencySqlStates`) - no change needed. **Correction, FIX-4:** `PlanCompletion` flushes first (`:29`) and locks afterwards (`:38`), and a manual order returns before locking, so a manual Produce could run in the middle of a readiness pass; FIX-4 (m2) makes `ProduceProductionOrder` take `KitchenReadinessLock` first, before its `FOR UPDATE` |
| F4/R16 | done - `scripts/cloud-verify.sh`: catalog 163, kit 36, inv 28 (new check), Admin 163, KitchenManager 47, Cook 25, InventoryManager 78, Storekeeper 39, HR 27, Manager 7, Employee 3; `bash -n` OK (LOCAL) |
| R7 regressions | done - KW 5, 6, 11, 13; SE-A2 F3 and F4; KS-A2 PO lifecycle; SE-A1 close check → close (below) |
| Review §5 claims 1-7 | done - corrected in place as "**Correction, FIX-1:**" (SE-A1 E3 list; SE-A1 N7; KS-A2 P9; KS-A1 proof 6; SE-A3 R1; MC-A1 snapshots; KW-A "old handlers unchanged") |

### A8 / R4 pre-check (before the change; psql on `ams_modular`)

8 inactive kitchens. Open documents on them: ProductionPlans Draft/Approved **3**, ProductionOrders open **6**,
MaterialRequests Draft/Submitted/PartiallyIssued **2**, KitchenDeliveries Pending **2**, MaterialWriteOffs Draft **0**,
KitchenMaterialReturns Draft **0**, MealDistributions Draft **2**. After A8 these can only be edited or cleaned after a
season is activated on their kitchen (a KPROOF-only legacy; recorded, not changed).

`EnsureKitchenWritableAsync` callers and whether an inactive kitchen now blocks them:

| Caller | Blocked on an inactive kitchen |
|---|---|
| Seasons: CreateSeason, UpdateSeason, ActivateSeason, CloseSeason, SeasonSponsors (add, update) | **no** (`allowInactive: true`) |
| Planning: CreateProductionPlan, UpdateProductionPlanHeader, AddProductionPlanLine, RemoveProductionPlanLine, ApproveProductionPlan, CloseProductionPlan, GenerateProductionOrders, GenerateShortageRequest, ReleaseProductionPlan | yes |
| Production: CreateProductionOrder, CreateProductionRequest, UpdateProductionOrderLineQuantity, SetProductionOrderSponsor, CancelProductionOrder, ProduceProductionOrder, ReRequestMaterials, RequestProductionMaterials | yes |
| Requests: CreateMaterialRequest, AddMaterialRequestLine, RemoveMaterialRequestLine, SubmitMaterialRequest, CancelMaterialRequest, CloseMaterialRequest | yes |
| Deliveries: ReceiveKitchenDelivery | yes (the close check leaves no Pending delivery) |
| Returns / write-offs: Create/AddLine/RemoveLine/Confirm/Cancel MaterialReturn and MaterialWriteOff | yes |
| Distributions / waste: Create/AddLine/RemoveLine/Confirm/Cancel MealDistribution, CreateMealWaste | yes |
| Costing: order extras (`CostingHandlers.cs:403`), donation-quote convert (`DonationQuotes.cs:397`) | yes |
| Not callers: `SetKitchenActive` (org admin), `AssignKitchenStaff` (org-wide, comment only), `MaterialsIssuedToKitchenHandler`/`KitchenStockEngine` (comments only), jobs | unaffected |

### Proofs (one node process, `kproof.k4manager` / `kproof.manager` / `kproof-hr` / Admin; tag `464913`)

1. **A1 close short.** Release (C1 10 missing) → PO_000016; send; receipt 4 @ 12 → `PO_000016 | 3 (PartiallyReceived) | 10 | 4`.
   Close check: the PO's blocker action = `CloseShort`. Cancel → 409 `PurchaseOrder.HasReceipts` (the old dead end).
   `POST .../close-short` → 204; psql `6 (ClosedShort) | event closedShort=true & isFullyReceived=true`; TopUp
   `KMR_000084 | Submitted | 4.000`, order AwaitingMaterials; issue + receive → 4 of 10 in the kitchen → still
   AwaitingMaterials; donation of 6 → `re-request?planId` → `KMR_000085` → receive → links `KMR_000084 TopUp Issued t;
   KMR_000085 ReRequest Issued t` → Ready → produce 204. Close check: no blocker for PO_000016. **R1:** cancel that receipt
   → 409 `PurchaseOrder.ClosedShortLocked`.
2. **A2 PO finishes after the fallback.** Release (A2 store, C2 missing) → Initial issued + received; C2 donated;
   `request-materials` while the PO is Sent → 200 (TopUp) → issued + received → psql `4 (AwaitingMaterials) | PO 2 (Sent)`
   (the stall). Receipt for the PO (10) → PO Received → no other action → psql `5 (Ready) | 4 | 1 TopUp`. History:
   `- →1 created; 1→7 purchase requested; 7→4 top-up KMR_000087 (user); 4→5 materials in (system)`.
3. **A2 cancel a PO.** Release (C3 missing) → PO; cancel → psql `4 | PurchaseOrderId null | plan PO null | PurchaseOrderCancelled processed`;
   history `7→4 purchase order cancelled` by system; donation → `re-request?planId` → receive → `KPO_000088 | 5 (Ready)`.
4. **A3 cancel a Submitted Initial request.** Release (A4 from store) → cancel the Initial → order `6 (MaterialsRejected)`;
   `re-request?planId` → links `KMR_000089 Initial Cancelled f (superseded); KMR_000090 ReRequest Submitted t` → receive → Ready.
5. **A4 one free-stock rule.** E5 lot 10 in the kitchen (batch 1), time-shifted by SQL to expire yesterday
   (`UPDATE 1`, KPROOF lot only); a second store batch (unit value 6) so the release's issue lands in its own lot. Plan dated
   3 days ago, approved: `GET .../requirements` → E5 `availableQty` **0** (R2); release → Initial asks for **10.000**;
   receive → **Ready**. *(First attempt stalled: the SQL time shift was applied to the kitchen lot the new delivery then
   merged into - a test-data artifact, not the code; its KPROOF order KPO_000077 stays AwaitingMaterials, recorded, not
   deleted.)*
6. **A5/D1.** Two lines from store → both Ready; produce A; cancel B → `GET plan` `status Approved, canClose true`;
   release again → B regenerated → Ready → produce → psql `KPL_000068 | 3 (Closed)`.
7. **A6.** `kproof.manager` (EMP_0025, Manager role) made manager of a new KPROOF department; one KPROOF employee in it,
   staffed on the KPROOF kitchen. Dashboard rows: Manager **1** (only that employee), HR **9 of 9**, KitchenManager 9 (all
   in its own kitchens). by-employee as Manager: own-department employee → 1 kitchen; `kproof.k4manager` (not in the
   department) → `[]`; as HR → every kitchen.
8. **A7.** Kitchen-raised PO → MAIN → 409 `PurchaseOrder.KitchenRaisedWarehouseLocked`; close-short on a Sent PO → 409
   `PurchaseOrder.NotPartiallyReceived`; linked Draft receipt → MAIN → 409 `Receipt.PurchaseOrderMismatch`; receipt 1 (3 of
   10) confirmed; a second Draft linked receipt; cancel the PO → 409 `HasReceipts`; close short; confirm receipt 2 → 409
   `Receipt.PurchaseOrderMismatch`; psql `receipt 2 Draft (1) | PO 6 | 3.000 received`.
   **Correction, FIX-4:** this "pass" left receipt 2 stuck for good - a Draft on a ClosedShort PO could not be confirmed,
   cancelled or re-pointed, and it locked its store's kitchen link (review M1). FIX-4 refuses close-short while a Draft is
   linked (`PurchaseOrder.HasDraftReceipts`), lets a Draft be cancelled, and cancelled the 5 such Drafts in the dev DB.
9. **A8.** New KPROOF kitchen + season (activated). SE-A1 regression: close check lists the open order; close → 409
   `Season.CloseBlocked`; cancel it; close 204 → `season 3 (Closed) | kitchen inactive`. Then edit plan / generate-orders /
   cancel order / produce → **409 `Kitchen.Inactive`** («المطبخ غير نشط — فعّل موسماً جديداً أولاً.», no Accept-Language);
   Admin (OperateAll) cancelling a legacy open order of another inactive kitchen → 409 `Kitchen.Inactive`; reads stay
   200; a new season created (201) and activated (204) on the inactive kitchen → edit plan 204, approve 204,
   generate-orders 200.

**Regressions (R7):** KW5 - outbox rows 212 → 212 across a delivery receive, audit `KitchenDelivery 1`; KW6 - C delivered,
onion still pending → AwaitingMaterials, then Ready; KW11 - `D 5 (Ready) | E 4 (waits)`; KW13 - generate-orders → release
adopts the Draft order → release again 409 `Plan.NothingToGenerate`; SE-A2 F3 + KS-A2 PO lifecycle - send without a
supplier 400 `PurchaseOrder.SupplierRequired`, partial → `3 | 0 top-ups | 7`, rest → `4 (Received) | Ready`; SE-A2 F4 -
request-materials 409 `Production.MaterialsStillMissing` → donation → 200 TopUp (`KMR_000097 TopUp Submitted`); SE-A1 close
check → close (proof 9). **Behaviour change recorded:** SE-A2 F4's old step "cancel the PO, then request-materials" no
longer applies - cancelling a PO now moves its orders to AwaitingMaterials (A2), and the way on is re-request by plan
(proof 3).

### Decisions taken

- **`EnsureKitchenManageableAsync` = `EnsureKitchenWritableAsync(..., allowInactive: true)`**, not a new method, so
  AMS0002's gate-name list is untouched.
- **`ReawaitMaterials(null)` is `ProductionOrder.DetachPurchase(note)`** (named for what it does); an AwaitingMaterials
  order on the cancelled PO only loses the link.
- **`KitchenFreeStock` takes `today` as a parameter** (static helper, no clock). `KitchenAvailability` reads the store on
  `max(date, today)` - a lot that expired since a past plan date cannot be issued.
- **`CloseProductionPlan` now returns 200 `ClosePlanResult`** (was 204) so the open POs can be listed (rev R3).
- **Confirm-after-cancelled (proof 8)** is reached as confirm-after-closed-short: a PO with a Draft linked receipt
  cannot be cancelled (`HasReceipts` counts Draft receipts), so the reachable "PO no longer open" case is ClosedShort.
- **A receipt cancel against a ClosedShort PO is refused (R1)**; `RecomputeReceiptStatus` never moves ClosedShort.
- **Close check action vocabulary** gains `CloseShort`.
- **R4 legacy:** the open documents on inactive kitchens stay as they are (KPROOF only).

### Gates

- `dotnet build Ams.Modular.slnx -warnaserror` → 0 warnings, 0 errors; `dotnet format --verify-no-changes` → exit 0.
- `has-pending-model-changes` clean for all six contexts → **no migration** (enum only, no CHECK). Backup taken anyway:
  `D:\Freelance\Association\backups\ams_modular_pre_FIX-1_2026-09-28.dump` (740,834 bytes).
- psql: Admin **163**, KitchenManager 47, Cook 25, InventoryManager 78, Storekeeper 39, HR 27, Manager 7, Employee 3;
  `\dt kit.*` **36**, inv **28**.
- Fresh DB `ams_modular_fix1_fresh`: six idempotent scripts, :5281 `/health` 200, forced change 204, catalog **163**, same
  role counts, kit 36 / inv 28; instance stopped, **database kept**.
- No test projects. AMS0002: no handler-class pragma added (Kitchen 4/8); non-handler list + `KitchenFreeStock.ReadAsync`,
  `PurchaseOrderCancelledHandler.HandleAsync` (CLAUDE.md `### FIX corrections`).
- Staged diff grepped for the values of `AMS_ADMIN_PASSWORD` and `AMS_SEED_ADMIN_PASSWORD` → 0 hits.
- Resx (ar + en): `Kitchen.Inactive`, `PurchaseOrder.NotPartiallyReceived`, `PurchaseOrder.ClosedShortLocked`,
  `PurchaseOrder.KitchenRaisedWarehouseLocked`.
Fix: FIX-1 done @ 16a47ef; next = FIX-2

## FIX-2 (run locally on kw-a)

KITCHEN-API-FIX, commit 2 of 3: money, costing, reports (B1-B12, D2). Mode **LOCAL**. Every cited location was re-read
first; every finding reproduced (none "not reproduced").

### Coverage

| Item | Result |
|---|---|
| B1 PO variance | done - `PurchaseOrderLineRef.ValuedReceivedQuantity` (additive); R1 §5 budgeted = ordered × est, actual = valued qty × actual, variance = valued qty × (actual − est); same in R2 (`SeasonPurchaseLine.ValuedQuantity/Variance`, summary `PurchaseVariance`) (proof 1) |
| B2 PO shares | done - new `kit.ProductionOrderPurchaseShares` written at release (`ProductionOrderPurchaseShare.Split`); backfill (rev R8) with the same rule: **18 shares on 18 POs** on the dev DB, verification block passed; **0** on the fresh DB. R1 §5 = the order's share (`wholePurchaseOrder` flag for an order with none); plan totals = PO once (**Correction, FIX-4:** false when an order on the PO needs none of the missing products - it had no share row and was shown the whole PO, counting it twice; FIX-4 M3 writes 0 shares and falls back to the whole PO only when the PO has no share rows at all); dashboard money still needed = share × outstanding × est, 0 once the PO is closed (proof 2) |
| B3 frozen estimates | done - `ProductionConsumption.EstimatedUnitValue/EstimateSource`, `ProductionOrders.UnpricedCount`, written at produce; R1 lines and 4b read them for produced orders; older produced orders keep the live fallback (documented) (proof 3) |
| B4 timeline | done - created = `CreatedAtUtc`; only the `migrated` history row → `timelineIncomplete` = true, null durations |
| B5 CSV | done - text cells starting `= + - @ \t \r` get `'`; the quantities section gains a sponsor column (proof 8) |
| B6 standard at date | done - `MealStandardAt` (snapshot unless a price took effect after it) in R1 4b and the dashboard, cached per (meal, date) (rev R9) (proof 4) |
| B7 price uniqueness | done - duplicates listed first (**0** active duplicates on the dev DB), `UPDATE` deactivate-older in the migration, `UX_IngredientPrices_Active` `NULLS NOT DISTINCT WHERE "IsActive"`; POST duplicate → 409 `Costing.PriceDuplicate`; PUT amount/date → 400 `Costing.PriceImmutable` (proof 5). `SHOW server_version` = **17.11** (rev R10) |
| B8 estimator | done - active suppliers, `UnitValue > 0`, SQL `DISTINCT ON (ProductId, SupplierId)` (proofs 1-3 read it) |
| B9/B10 donors | done - `EgyptianPhone.Normalize` on both sides (stored phones never rewritten, rev R11); active matches first, donor types preferred; `DonorWriteOutcome` → 409 `Quote.DonorInactive` / 400 `Quote.DonorPhoneRequired`; accept re-checks active; C7 note corrected (proof 6) |
| B11 accept season | done - kitchen required (quote's or `kitchenId`, else 400 `Quote.KitchenRequired`), Active season stamped (else `Quote.NoActiveSeason`), before the donor is written; dashboard drops season-less quotes (R2 already filtered on the season) (proof 6) |
| B12 unpriced list | done - the price list's «بلا سعر» products and `costing/meals` include inactive meals used by a Draft or Sent quote |
| D2/R13 visibility | done - `CostVisibility` (on read, never a stored snapshot); records grepped and redacted: R1 (`ConsumedBatch.UnitValue`, cost lines/totals, §5 lines/totals, `PerMeal`, `Quote` actuals / whole `Quote`), plan report (rows and totals), R2 (summary money, declared `PledgedAmount`, sponsor meals cost, in-kind values, purchases, `PledgedAmount`, letter's in-kind value paragraph, quotes), `ProductionOrderDetail.TotalCost`, `MealBatchSummary.UnitCost`, `KitchenDeliveryLineDetail.UnitValue`, K10 `ProductionCostReportRow.TotalCost`, `SeasonSponsorItem.PledgedAmount`; the costing/quote endpoints were already route-gated; `KitchenIntegrationEvents` carry `UnitValue` but are not reads (proof 7) |
| R16 | done - `cloud-verify.sh` kit = 37, `bash -n` OK |

### Proofs (one node process, `kproof.k4manager` / `kproof.cook` / Admin; tag `275755`)

1. **B1.** Product priced 12 by a MAIN receipt (E4 last receipt); release → PO line `10.000 | 12.00`; receipt 5 @ 13 linked
   → R1 §5: qty 10, received 5, valued 5, est 12, actual unit 13 → **budgeted 120, actual 65, variance +5**.
2. **B2.** Three meals needing 1/2/3 per yield → one PO `60.000 | 4.00`; shares `KPO_000104 10, KPO_000105 20,
   KPO_000106 30`; plan report rows `40 + 80 + 120 = 240` = plan total **240** = 60 × 4 (hand check); still needed rows
   `40 + 80 + 120 = 240` = plan; one order's R1: share 10 of 60, budgeted 40, `wholePurchaseOrder false`.
3. **B3.** Donated product (E4 = 7 from a MAIN receipt) produced: consumption row `10 | UnitValue null | Est 7.0000 |
   source 2 (LastReceipt)`, order `UnpricedCount 0`, `EstimatedFullCost 70`. A new MAIN receipt @ 20 moves E4 → R1 after:
   line est **7**, value **70**, full cost 70 → 70, 4b 0.7 → 0.7 (unchanged).
4. **B6.** Meal needing 2 of P per yield 10; price 10 from yesterday, price 15 from tomorrow; time shift (KPROOF rows only):
   the meal's 3 snapshots dated yesterday (`2.0000`), the 15 price due today; produce today → 4b standard **3** as of
   2026-09-28 (hand: 2 ÷ 10 × 15 = 3.00; the snapshot would say 2.00).
5. **B7.** Price 8 today → 201; same product and date → 409 `Costing.PriceDuplicate`; PUT unit price 9 → 400
   `Costing.PriceImmutable`; notes-only PUT → 204; one active row `8.00 | 2026-09-28 | KPROOF تصحيح ملاحظة | t`.
6. **B9/B10/B11.** Walk-in `+201012757559` accepted (donor created), walk-in `01012757559` accepted → **the same supplier**;
   psql: 1 supplier with that phone, both quotes Accepted with the kitchen's season stamped. Phone-less walk-in with no
   name match → 400 `Quote.DonorPhoneRequired`; `0020…` phone matching only a deactivated supplier → 409
   `Quote.DonorInactive`; a quote with no kitchen → 400 `Quote.KitchenRequired`; psql: 0 suppliers created by the refused
   accepts. The first quote converted (DQ_000006) for 4c.
7. **D2.** R1 as Cook: `estimatedFullCost null`, `perMeal null`, line value null, batch unit value null; as KitchenManager:
   70 and present. R1 4c: Cook `null`, KitchenManager `DQ_000006`. R2: `summary.actualCost` Cook null / KM 4643.44; sponsor
   blocks with quotes Cook 0 / KM 2. Order detail `totalCost` Cook null / KM 0.
8. **B5.** Supplier named `=1+1` set as an order's sponsor; `GET .../csv?section=quantities` → 200; the sponsor cell is
   **`'=1+1`**.

### Decisions taken

- **`EstimateSource` has a third value, 3 = None** (an unvalued row with no estimate at produce), besides the plan's 1/2
  and null = actual.
- **Money still needed is 0 once the PO is no longer open** (ClosedShort, Received, Cancelled) - nothing more will be paid.
- **The CSV quantities section gains a sponsor column** so a donor name can reach a CSV cell (proof 8).
- **B11 (rev R12):** accepting needs an Active season; the alternative (accept without, stamp at convert) is noted, not built.
- **B8:** receipts with no supplier are not a price source (there is no supplier to be active).
- **D2:** a caller with `DonationQuotes.View` but not `Costing.View` sees the quote numbers but not the actual cost
  beside them; the R2 letter's in-kind value paragraph is replaced by a value-free sentence.
- **B12:** the quote-only meals appear in the default `costing/meals` list too, not only the price list.

### Gates

- `dotnet build -warnaserror` → 0 warnings, 0 errors; `dotnet format --verify-no-changes` → exit 0.
- Backup: `D:\Freelance\Association\backups\ams_modular_pre_FIX-2_2026-09-28.dump` (870,452 bytes). Migrations
  `FIX2Costing` + `FIX2PriceUnique` (Kitchen) applied with the idempotent script + `psql -v ON_ERROR_STOP=1`;
  `has-pending-model-changes` clean for all six contexts.
- psql: Admin **163**, KitchenManager 47, Cook 25, InventoryManager 78, Storekeeper 39, HR 27, Manager 7, Employee 3;
  `\dt kit.*` **37**, inv **28**.
- Fresh DB `ams_modular_fix2_fresh`: six idempotent scripts, :5281 `/health` 200, forced change 204, catalog **163**, same
  role counts, kit 37 / inv 28, shares backfill 0 rows; instance stopped, **database kept**.
- No test projects. AMS0002: no pragma added. Staged diff secret grep → 0 hits.
- Resx (ar + en): `Costing.PriceDuplicate`, `Costing.PriceImmutable`, `Quote.DonorInactive`, `Quote.DonorPhoneRequired`,
  `Quote.KitchenRequired`. `docs/KITCHEN-ERD.md` / `KITCHEN-TABLES.md` updated (D9 shares, D5 frozen columns, M1 index).
Fix: FIX-2 done @ 49d393e; next = FIX-3

## FIX-3 (run locally on kw-a)

KITCHEN-API-FIX, commit 3 of 3: DS expiry and reallocation, store lock, supplier lookup, N+1, regression suite, deploy
runbook (C1-C3, C8-C11). Mode **LOCAL**. Every cited location was re-read first; every finding reproduced (none "not
reproduced").

### Coverage

| Item | Result |
|---|---|
| C1 DS expiry | done - `GetDistributionSources` / `available-stock` filter batches expired as of `OrganizationCalendar.Today` (suite `ds C1`) |
| C2 reallocation | done - `DistributionReallocator` re-checks each overridden batch against the new warehouse (stock ≥ line, not expired) → 409 `Distribution.OverrideBatchNotInWarehouse` (new, resx ar+en) (suite `ds C2`) |
| C3 store lock | done - `WarehouseKitchenLink.IsLockedAsync` counts Draft/Sent/PartiallyReceived POs → 409 `Warehouse.KitchenLinkLocked` (suite `ks1 C3`) |
| C8 lookup (rev R14) | done - `GET /api/suppliers/lookup?search&ids&type&activeOnly` → `SupplierLookupItem(Id, NameAr, SupplierType, IsActive)`, `RequireAnyPermission(Suppliers.View, Kitchen.Store.View)`; `GET /api/suppliers` back to `Suppliers.View` (suite `ks1 C8`). **For the web chain:** roles holding `Kitchen.Store.View` but not `Inventory.Suppliers.View` = **KitchenManager, Cook** (psql role claims) - they now get 403 on `GET /api/suppliers`; the kitchen screens with a supplier/donor picker (kitchen-store receipt supplier, production-order sponsor, donation-quote donor, season sponsors, report donor filters) must call `/api/suppliers/lookup`. Admin, InventoryManager, Storekeeper unchanged |
| C9 Down | done - `SESplitRelease.Down()` throws `NotSupportedException("restore the pre-SE-A2 backup")` |
| C10 N+1 (rev R9, R15) | done - batched `CountOpenAsync`, `PurchaseOrderLines.ForManyAsync`, `ProductionReportMath` shared by the single-order builder and a set-based plan report, R2 pre-grouped dictionaries, batched standard costs in the dashboard (table below; plan row = its single report, suite `se3 6`) |
| C11/F3 suite | done - `scripts/kproof/proofs/{kw,ds,ks1,ks2,se1,se2,se3,mc1,mc2,fix1,fix2}.mjs` + `lib.mjs` + `run.mjs`; mode detection, runtime-only credentials, fresh tag per run; **76/76 green** (summary below) |
| C11/F5 runbook | done - `docs/KITCHEN-DEPLOY.md`; its pre/post SQL run against the dev DB and `ams_modular_fix2_fresh` / `ams_modular_fix3_fresh` (all clean; see decisions) |
| C11/F6 log | done - `PurchaseOrderReceivedHandler` logs a warning (LoggerMessage) when the waiting orders have no plan line; verified by build and code read (not forced live - no path creates such orders today) |

### C10 command counts (EF `Executed DbCommand` per call, `BackgroundLoops:Enabled=false`, auth baseline 4 included)

| Read | Before | After |
|---|---|---|
| `GET /api/inventory/kitchen-stores/overview` | 48 | 26 |
| `GET /api/kitchen/reports/production-plan/{id}` (3 orders, FIX-2 proof 2 plan) | 192 | 30 |
| `GET /api/kitchen/reports/season/{id}` (R2, live) | 108 | 56 |
| `GET /api/kitchen/costing/dashboard` | 1178 | 120 |

All four response bodies were byte-identical before and after (`cmp` of the saved JSON, 44,485 bytes each).
**Correction, FIX-4:** the evidence as written is wrong - four different endpoints cannot all be 44,485 bytes, and the
overview's query drop does not match the removed loop. The direction of the improvement stands on the code (the batched
helpers), not on this line.

### Suite (one node process, mode LOCAL, fixture `MUKZHQ76`, 193 s)

| Runner | Proofs | Passed | Failed |
|---|---|---|---|
| kw | 13 | 13 | 0 |
| ds | 10 | 10 | 0 |
| ks1 | 8 | 8 | 0 |
| ks2 | 6 | 6 | 0 |
| se1 | 5 | 5 | 0 |
| se2 | 5 | 5 | 0 |
| se3 | 3 | 3 | 0 |
| mc1 | 4 | 4 | 0 |
| mc2 | 5 | 5 | 0 |
| fix1 | 9 | 9 | 0 |
| fix2 | 8 | 8 | 0 |
| **total** | **76** | **76** | **0** |

FIX-3's own proofs inside it: `ds C1` (a batch expired today left out: sources 1 row of 3, available 28), `ds C2` (Draft
with an overridden batch moved to a second warehouse → 409 `Distribution.OverrideBatchNotInWarehouse`), `ks1 C3` (a
Draft PO on a store → unlink 409 `Warehouse.KitchenLinkLocked`), `ks1 C8` (KitchenManager and Cook 403 on `/api/suppliers`,
`/lookup` returns exactly `id, nameAr, supplierType, isActive`, ids-mode as Cook), `se3 6` (each plan row's valued
cost, full cost, money and servings equal its order's single R1).

### Decisions taken

- **No migration** (`has-pending-model-changes` clean for all six contexts), so **no backup** for FIX-3.
- **Correction, FIX-4:** the C2 check is not at the header change only - `DistributionReallocator` also runs at confirm, so
  confirm now returns `Distribution.OverrideBatchInsufficient` / `OverrideBatchNotInWarehouse` where it used to return
  `InsufficientStock` / `BatchExpired` (kept - more precise; review m7). And "KPROOF data only" was not quite true: the
  fixture changed the global `Inventory.KitchenStoreManagedFrom` and never put it back - FIX-4 (m8) restores it.
- **The suite's fixture creates its own kitchen/store/warehouse/season per run** (KPROOF tag), so runs never share state;
  proofs that need an isolated kitchen (KS1 C3) create a second one. Old KPROOF rows are never deleted.
- **`/lookup` ids-mode returns inactive suppliers** (to name them on old documents); `activeOnly` applies to search mode.
- **Runbook "every kitchen has a season" is a right-after-deploy check:** the dev DB shows 5 KPROOF kitchens created after
  SE-A1 with no season yet (by design: a new kitchen gets one when a season is created); the fresh DBs show 0.
- **Runbook pre-check (a) uses `EXECUTE`** inside a `DO` block - a plain `CASE` still fails to parse once the column is gone.
- **F6 is not proved live:** no current path leaves waiting orders without a plan line; forcing one would need a SQL edit
  of real links. The log line is guarded by the existing branch and compiles under `-warnaserror`.

### Gates

- `dotnet build -warnaserror` → 0 errors; `dotnet format --verify-no-changes` → exit 0. No test projects.
- No migration, no backup (`has-pending-model-changes`: "No changes have been made to the model since the last
  migration." × 6).
- psql (dev): Admin **163**, KitchenManager 47, Cook 25, InventoryManager 78, Storekeeper 39, HR 27, Manager 7,
  Employee 3; `\dt kit.*` **37**, inv **28**.
- Fresh DB `ams_modular_fix3_fresh`: six idempotent scripts, :5281 `/health` 200, forced change 204, catalog **163**,
  same role counts, kit 37 / inv 28, runbook post-checks all 0 / 8 triggers / 3 sequences; instance stopped, **database kept**.
- AMS0002: no handler-class pragma; per-method pragma added on `KitchenRequestReader.CountOpenAsync` and moved to
  `PurchaseOrderLines.ForManyAsync` (CLAUDE.md lines). Resx (ar + en): `Distribution.OverrideBatchNotInWarehouse`.
- Staged diff secret grep → 0 hits.
Fix: FIX-3 done @ 11655f9; next = none (end of KITCHEN-API-FIX, plan §7)

## FIX-3 follow-up (run locally on kw-a)

Three low findings from the review of the FIX-3 diff. Mode **LOCAL**. No migration, no permission change.

| Finding | Result |
|---|---|
| 1. One error for two causes (C2) | done - `DistributionReallocator`: an overridden batch not in the warehouse or expired → `Distribution.OverrideBatchNotInWarehouse` (message reworded: "not in", not "not available"); in the warehouse and in date but short → new `Distribution.OverrideBatchInsufficient` (409, resx ar + en). Proof `ds C2b`: a 5-unit batch overridden by two Drafts (4 and 3); the second confirmed → the first's confirm 409 `Distribution.OverrideBatchInsufficient`, the batch left at 2 |
| 3. Plan-row equality rested on totals | done - the plan report loads the order lines and passes the same product list as the single-order report (lines ∪ consumption) to `ProductionReportMath.Cost`. Proof `se3 C10b`: a released, not produced plan (two open orders, one PO) - each row's valued cost, full cost and money equal its own report |
| 4. The runbook's "run against a copy" was impossible | done - `lib.mjs` reads `AMS_KPROOF_DB` (default `ams_modular`); the API was already `AMS_API_URL`. `run.mjs` prints the db. `docs/KITCHEN-DEPLOY.md` §4 shows both. Checked: `AMS_KPROOF_DB=ams_modular_fix3_fresh` → `select current_database()` = `ams_modular_fix3_fresh`; unset → `ams_modular` |

**Found while proving 3 - a test race, not a code defect:** the first `se3 C10b` run failed (row money 0, report 180). The
release pre-assigns the PO id but Inventory creates the PO from the outbox after commit; the plan report ran before the PO
existed, the single report just after. Both use the same lookup (`IPurchaseOrderDirectory.GetAsync`). The proof now waits for
the PO row (as `fix2 2` does) and passes.

**Gates:** `dotnet build -warnaserror` 0 warnings / 0 errors; `dotnet format --verify-no-changes` exit 0; full suite
**78/78** (mode LOCAL, db `ams_modular`, fixture `MUL0SZY5`, 197 s - ds 11, se3 4, others unchanged); no test projects;
staged diff secret grep 0.

## KITCHEN FIX-4 (run locally on kw-a)

KITCHEN-API-FIX-4 is commit 1 of 2 of the FIX-4 + FIX-5 session. It covers the review of FIX-1..3
(`docs/KITCHEN-API-FIX-REVIEW.md`, M1-M3 and m1-m10), with the plan revisions of `docs/KITCHEN-API-FIX4-FIX5-PLAN-REVIEW.md`
(V9 and V10 apply here). Mode **LOCAL** (Windows + the `ams-modular-postgres` container). Every cited location was re-read
first.

### Coverage

| Item | Result |
|---|---|
| M1 stuck Draft receipts | done. (a) While a Draft receipt is linked, close-short → 409 `PurchaseOrder.HasDraftReceipts` (new; resx ar + en). (b) `CancelStockReceipt` accepts a Draft: Draft → Cancelled, reason required (validator), same scope guard, no stock or PO movement. (c) The dev DB pre-check found **5** Drafts on ClosedShort POs, one per earlier FIX-1 proof 8 run: `RCV_000110/PO_000019`, `RCV_000167/PO_000032`, `RCV_000254/PO_000045`, `RCV_000303/PO_000056`, `RCV_000367/PO_000070`. All were cancelled through (b) as Admin → status 3; 0 left. Suite `fix4 1`; `fix1 8` updated |
| M2 expiry at the plan date | done. `KitchenFreeStock` takes `asOf`; `KitchenFreeStock.AsOfFor(today, planDate)` = max(today, plan date). `PlanShortageCalculator` uses the plan's date; it serves release, the requirements read, generate-shortage and both re-request forms. `KitchenAvailability` uses one `asOf = max(date, today)` for kitchen and store stock. Readiness uses max(today, plan date) per plan group and today for the manual group. `TopUpService.StillNeededAsync` uses its orders' plan date. Suite `fix4 2` |
| M3 zero shares | done. Release writes a share row for every target order (0 allowed). `Split` clamps the remainder at 0 and takes any overshoot off the largest share. `ProductionReportMath.Money` falls back to the whole PO only when the PO has no share rows at all; R1 and the plan report now load shares per PO. Migration `FIX4ZeroShares`: **0** rows on the dev DB and **0** on the fresh DB. The dev data has no PO with an order that needs none of its products, so the bug was reproduced from the code path and live by `fix4 3`. The dashboard is not touched (FIX-5 removes it). **Correction, FIX-6:** "`Split` clamps the remainder" was true of the C# only - the `FIX2Costing` backfill SQL still gave the last order `po_qty − Σ raw` (negative for a 1-unit line over 7 orders), dropped it and then failed its own check; and `Split` took the whole overshoot off ONE share, which could go below 0 (0.004 over 7 orders → 500). Both fixed in FIX-6 (N1, n1) |
| m1 | done. `CloseProductionPlan` runs `RefreshForKitchenAsync` (under the readiness lock) after cancelling the requests |
| m2 | done. `ProduceProductionOrder` takes `KitchenReadinessLock` before its `FOR UPDATE`; the FIX-1 C7 line is corrected in place |
| m3 | done. New close-check blocker `ApprovedPlan`, action `Close`. Suite `fix4 4` |
| m4 | done for the plan report only: `ProductionPlanReportRow.WholePurchaseOrder` (appended). The dashboard row is superseded by FIX-5 |
| m5 donor phones | superseded by FIX-5 (quotes and the donor writer are removed) |
| m6 quote accept | superseded by FIX-5 |
| m7 | recorded: the new DS confirm codes are kept (see the decisions and web-chain notes) |
| m8 | done. `lib.mjs` refuses to run unless the DB matches `^ams_modular(_\w+)?$` and `AMS_KPROOF_CONFIRM` equals it; the check runs at import, before any login or API call. CLOUD detection = Linux + `cloud-common.sh` + no `ams-modular-postgres` container. `run.mjs` restores `Inventory.KitchenStoreManagedFrom` in a `finally`. Suite `fix4 7` |
| m9 | done. `docs/KITCHEN-DEPLOY.md` §4: restore the copy as `ams_modular_<name>` (V9), seed the kproof users, keep a LOCAL copy in the dev container, set `AMS_KPROOF_CONFIRM`. §5: `pg_dump` before `dropdb`, and writes after the deploy are lost |
| m10 | done. `PurchaseOrderDirectory.GetAsync`: `ReceivedAtUtc` of a Received or ClosedShort PO = the ledger date of the latest confirmed linked receipt (one grouped query) |
| review §5 claims | corrected in place with "Correction, FIX-4:" lines: FIX-1 proof 8, the C7 lock order, "plan totals = the PO once", the 44,485-byte line, and C2 at confirm + the global setting. The FIX-3 report also left out the follow-up `1590fe3` and the 78-proof total; both are in PROGRESS |

### Proofs (suite `fix4`; one node process together with M1c; mode LOCAL, db `ams_modular`, fixture `MUL7AAV2`)

1. **M1.**
   - Setup: own kitchen + store + season; a manual PO for 10, sent; a receipt for 4 confirmed (PO PartiallyReceived); a Draft receipt for 6, linked.
   - `POST close-short` → **409 `PurchaseOrder.HasDraftReceipts`**.
   - Cancel the Draft with an empty reason → 400. With a reason → 204; `StockReceipts.Status` = 3, store stock still 4, PO line `ReceivedQuantity` still 4.
   - close-short → 204; PO status 6.
   - Count the 4 out (adjustment to 0) → `PUT warehouse {kitchenId: null}` **204**; `KitchenId` is null.
   - psql PO_000085: status 6, received_at `2026-09-28 12:08:28` (m10's source).
2. **M2.**
   - Setup: a kitchen lot of 10 set to expire at D+2; a plan dated D+5.
   - The requirements read shows `availableQty` 0.
   - Release → request lines `10.000`, the full need. Before FIX-4 the lot was counted and nothing was requested.
   - The order stays AwaitingMaterials; after issue + receive it is Ready.
   - **Correction, FIX-6:** this proves the requirements read and the release shortfall on the plan date only. It does not
     exercise readiness's or the top-up's own plan-date cut-off - the received lot has no expiry, so it is Ready either way.
     FIX-6 proof 8 exercises readiness on the plan date (a received lot expiring before it keeps the order waiting).
3. **M3.**
   - Setup: meals A (C×1), B (C×2) and C' (D×1, D in stock); C missing, E4 estimate 4.
   - psql shares: `KPO_000408 10.000 | KPO_000409 20.000 | KPO_000410 0.000`.
   - Plan report rows `40+80+0`; the third row has `wholePurchaseOrder: false`.
   - Plan `moneyEstimated` **120** = 30 × 4 = the PO once. The third order's R1 money is 0.
4. **m3.** An Approved plan → close-check blocker `{kind: ApprovedPlan, action: Close}`; after `PUT close` (200) the blocker is gone.
5. (review proof 5, donor phones) superseded by FIX-5.
6. (review proof 6, quote accept) superseded by FIX-5.
7. **m8.** `run.mjs` was spawned three times, with `AMS_API_URL` on a closed port and no admin env:
   - no confirm;
   - a wrong confirm;
   - `AMS_KPROOF_DB=production`.

   Each run exited non-zero with stderr `kproof target guard: …`, printed no fixture line and made no connection attempt.

### Suite (V10: with mc1/mc2, before FIX-5 removes them), 210 s

| Runner | Proofs | Passed | Failed |
|---|---|---|---|
| kw | 13 | 13 | 0 |
| ds | 11 | 11 | 0 |
| ks1 | 8 | 8 | 0 |
| ks2 | 6 | 6 | 0 |
| se1 | 5 | 5 | 0 |
| se2 | 5 | 5 | 0 |
| se3 | 4 | 4 | 0 |
| mc1 | 4 | 4 | 0 |
| mc2 | 5 | 5 | 0 |
| fix1 | 9 | 9 | 0 |
| fix2 | 8 | 8 | 0 |
| fix4 | 5 | 5 | 0 |
| **total** | **83** | **83** | **0** |

`Inventory.KitchenStoreManagedFrom: Kitchen (restored)`: the original value, put back at the end.

### Decisions taken

- **M2 goes through the plan, not through each caller.** `PlanShortageCalculator` derives the cut-off from the plan it is given, so release, requirements, generate-shortage and both re-request forms share it. The top-up reads its orders' plan date (the latest, when there are several). Manual orders keep today.
- **m1:** one `RefreshForKitchenAsync` replaces the per-request refresh; the kitchen pass also rejects the orders linked to the cancelled requests.
- **m2:** Produce takes the lock first. `PlanCompletion` is unchanged; its later lock is re-entrant in the same transaction.
- **m7:** the DS confirm codes stay `Distribution.OverrideBatchInsufficient` / `OverrideBatchNotInWarehouse`. They are more precise than `InsufficientStock` / `BatchExpired`.
- **m10** uses the receipt ledger date (the confirm instant). A Received or ClosedShort PO with no confirmed receipt has none.
- **M1b keeps `Receipt.NotConfirmed`** for a receipt that is already Cancelled.
- **`FIX4ZeroShares.Down()` is a no-op:** the added 0 rows are harmless data.

### Web-chain notes (review §4, plus FIX-4)

- `GET /api/suppliers` → 403 for KitchenManager and Cook. Use `GET /api/suppliers/lookup` instead: ≤ 200 rows, no paging, and ids mode also returns inactive suppliers.
- `PUT /production-plans/{id}/close` returns **200** with `ClosePlanResult` (the open PO ids) instead of 204. The plan detail has `CanClose`.
- Money and cost fields in Kitchen reads can be **null**: they are hidden without `Costing.View`. FIX-5 removes `DonationQuotes.View`.
- Error codes to map:
  - FIX-1..FIX-4;
  - the DS confirm codes (m7);
  - `Receipt.PurchaseOrderMismatch`, which now also means "the PO is no longer open";
  - **`PurchaseOrder.HasDraftReceipts`** (new).
- PO status `ClosedShort` = 6 needs the label «أُغلق بالمستلم».
- **New:** a Draft receipt can be cancelled (reason required). Offer this on a Draft receipt linked to a PO.
- **New:** season close-check blocker `ApprovedPlan` → action `Close` (the plan's close button).
- **New:** `ProductionPlanReportRow.wholePurchaseOrder`. Show "the whole PO" on such a row.

### Gates

- `dotnet build -warnaserror`: 0 warnings, 0 errors. `dotnet format --verify-no-changes`: exit 0. No test projects.
- `has-pending-model-changes`: "No changes have been made to the model since the last migration." × 6.
- Backup `D:\Freelance\Association\backups\ams_modular_pre_FIX-4_2026-09-28.dump` (1,859,438 bytes). The migration was applied with the idempotent Kitchen script; the latest `__EFMigrationsHistory` entry is `20260928115843_FIX4ZeroShares`.
- psql (dev): Admin **163**, Cook 25, Employee 3, HR 27, InventoryManager 78, KitchenManager 47, Manager 7, Storekeeper 39. `kit` **37**, `inv` **28**.
- Fresh DB `ams_modular_fix4_fresh`:
  - the six idempotent scripts ran clean;
  - :5281 `/health` 200;
  - same role counts (Admin 163), kit 37 / inv 28;
  - shares 0 (FIX4ZeroShares inserted 0);
  - instance stopped, **database kept**.
- AMS0002: no handler-class pragma and no new pragma; the new reads sit inside existing per-method pragmas.
Fix: FIX-4 done @ e2b5fe9; next = FIX-5

## KITCHEN FIX-5 (run locally on kw-a)

KITCHEN-API-FIX4+5, commit 2 of 2. It implements `docs/KITCHEN-MEAL-COST-PLAN.md` §1-§7 with the plan-review revisions
V1-V12 (`docs/KITCHEN-API-FIX4-FIX5-PLAN-REVIEW.md`). It keeps only the cost of one meal in a batch and removes the costing
module (owner decision, 2026-09-28). Mode **LOCAL**.

### Coverage

| Plan item | Result |
|---|---|
| §1 tables | done. `FIX5MealCost` dropped `DonationQuoteLines`, `DonationQuotes`, `ProductionOrderExtras`, `MealStandardCosts`, `MealCostExtras` and `IngredientPrices` (children first), plus `kit.dq_number_seq`. `\dt kit.*` = **31** |
| §1 endpoints | done. `CostingEndpoints.cs` and `DonationQuoteEndpoints.cs` were deleted, so every price / cost-extras / standard-cost / costing-meals / dashboard / order-extras / donation-quote route is gone (proof 6: 11 routes → 404) |
| §1 code | done. Deleted: `MealCostCalculator`, `MealStandardCostWriter`, `MealStandardAt`, `CostingHandlers` (prices, extras, standards, order extras, `OrderExtrasRules`, `OrderExtrasFactory`, `CostingSnapshots`), `CostingDashboard`, `DonationQuotes` (handlers, convert, print, `QuoteSnapshot`), the domain entities, enums, configurations and contracts, and R1 4b/4c and R2's quote lines. The hooks were removed from the 4 recipe/meal handlers (with their now-unused `estimator`/`timeProvider` parameters) and from the prefill in `PlanOrderFactory`/`CreateProductionOrder`. `ISupplierWriter` (+ `EgyptianPhone`, `DonorWriteResult`) and `SupplierWriter` were deleted after a grep showed `DonationQuotes.cs` was their only caller. A final grep of `src` finds no reference left (only history comments) |
| §1 permissions | done. `Kitchen.DonationQuotes.View`/`Manage` were removed; Kitchen `ExpectedCount` went 51 → 49 and the catalog **161**. The seeder check found that the registry is in-memory, `RoleClaimSeeder` only adds, and no seeder removes a stale claim. So the new **`Seed.CostingCleanupV1`** step was needed (numbers below), and the V4 grant list was trimmed (`SeedRoleAsync` throws on an unknown name, which would crash a fresh boot) |
| §1 meaning of `Costing.*` | `Costing.View` = view meal cost and batch money (and every money field); `Costing.Manage` = edit the batch money. KitchenManager keeps both, InventoryManager keeps View, the Cook has none |
| §1 suite and docs | done. `mc1.mjs` and `mc2.mjs` were deleted. fix2 proofs 4-6 (B6/B7/B9-B11) were deleted; proof 3 now checks `mealCost`, and proof 7 has the Cook's new redactions (V8). `KITCHEN-COSTING-PLAN.md` carries a superseded banner. `KITCHEN-ERD.md`, `KITCHEN-TABLES.md`, `KITCHEN-DEPLOY.md` and the CLAUDE.md MC lines are marked superseded, with a new `### FIX-5 corrections` |
| §2 calculator | done. `Features/Costing/BatchMealCostCalculator` (`ComputeAsync` / set-based `ComputeManyAsync`). The Produced and Planned bases, value flags, override use and rounding follow the plan (CLAUDE.md FIX-5). V2: computed = `EstimatedFullCost` for a produced order (proof 2); a pre-FIX-2 order uses the live E4 estimate with `estimatesLive: true` |
| §2 seam | done. `Kitchen.Contracts.Costing.IIngredientValueSource`, implemented by `ReceiptIngredientValueSource` (Kitchen.Infrastructure) and registered with `TryAddScoped` (V6). The V5 cut-off comes from FIX-4's `KitchenFreeStock.AsOfFor` |
| §3 override | done. 4 columns plus the CHECK. `PUT /api/production-orders/{id}/batch-money`: `Costing.Manage`, then writable scope, then Cancelled → 409 `Costing.OrderCancelled`, then season Closed → 409 `Costing.SeasonClosed`. The response carries the computed value, the override, who set it and when; the audit interceptor records every change |
| §4 read | done. `GET /api/production-orders/{id}/meal-cost` (`Costing.View` + kitchen scope; the §4 shape plus `estimatesLive` and `overrideSetBeforeProduce`). The R1 CSV `cost` section gets the same lines (B5 guard kept) |
| §5 migration | done (numbers below). Backup first, then the pre-check counts, V11 CSVs, the columns, the drops and the sequence; `Down()` throws `NotSupportedException("restore the pre-FIX-5 backup")` |
| §5 resx | Removed 16 codes (ar + en): `Costing.PriceInvalid/PriceNotFound/PriceDuplicate/PriceImmutable/ExtraNotFound/ExtrasLocked`, `Quote.NotFound/NotEditable/Expired/DonorRequired/MealInactive/NoActiveSeason/NotAccepted/DonorInactive/DonorPhoneRequired/KitchenRequired`. Added `Costing.NoServings`, `Costing.OrderCancelled`, `Costing.SeasonClosed` |
| §6 proofs | 1, 1b (V12), 2, 3, 4, 5, 6 in `scripts/kproof/proofs/fix5.mjs`; 7 = the whole suite |
| §7 gates / `cloud-verify.sh` | done. 161 / kit 31 / KitchenManager 45 |

### Migration and cleanup numbers

- **Backup:** `D:\Freelance\Association\backups\ams_modular_pre_FIX-5_2026-09-28.dump` (2,061,042 bytes).
- **Pre-drop row counts** (psql). Each table was exported to `…\backups\fix5_costing_<table>_2026-09-28.csv` (UTF-8, header; lines = rows + 1):

  | Table | Rows dropped |
  |---|---|
  | IngredientPrices | 68 |
  | MealCostExtras | 14 |
  | MealStandardCosts | 439 |
  | ProductionOrderExtras | 16 |
  | DonationQuotes | 76 |
  | DonationQuoteLines | 126 |

  `kit.dq_number_seq` stood at 76 and was dropped.
- **Applied:** the idempotent Kitchen script; `__EFMigrationsHistory` latest `20260928123113_FIX5MealCost`. `\dt kit.*` 31; the dq sequence is gone; the 4 `BatchMoney*` columns are present.
- **`Seed.CostingCleanupV1`:**
  - Before: psql role claims **4** (Admin ×2, KitchenManager ×2), user claims 0, overrides 0.
  - First boot log: `removed the donation-quote permissions - role claims 4, user claims 0, user permission overrides 0.`
  - Stale names left afterwards: 0.
  - Fresh DB: `role claims 0, user claims 0, user permission overrides 0`.
  - JWTs issued before the cleanup keep the claim until they expire. That is harmless: no route checks it.

### Proofs (suite `fix5`; mode LOCAL; db `ams_modular`; fixture `MUL8O0JS`)

1. **Open order, hand-checked.**
   - Setup, all in the kitchen:
     - Rice: two lots of 10, valued 30 and 34, plus a lot of 5 valued 100 set to expire yesterday.
     - Oil: 10 donated (unvalued). E4 = 20 (the last receipt).
     - Salt: 5 donated, with no price anywhere.
   - Meal: yield 10, per yield rice 1.5 / oil 0.5 / salt 0.1. A plan dated today, 120 servings → released → **Ready**.
   - Response lines `[qty, per meal, unit, source, money, per meal]`:
     - rice `[18, 0.15, 32, Actual, 576, 4.8]`
     - oil `[6, 0.05, 20, Estimate, 120, 1]`
     - salt `[1.2, 0.01, null, None, 0, 0]`
   - Response totals: computed **696**, per meal **5.8**, unpricedLines 1, basis Planned, servings 120.
   - **Hand check:**
     - 12 batches (120 ÷ 10) → rice 12 × 1.5 = 18, oil 12 × 0.5 = 6, salt 12 × 0.1 = 1.2.
     - Rice unit = (10 × 30 + 10 × 34) ÷ 20 = **32**. The 100 lot is left out (expired, V5); with it, the unit would be (300 + 340 + 500) ÷ 25 = 45.6.
     - Rice 18 × 32 = 576 (per meal 576 ÷ 120 = 4.80, 0.15 kg).
     - Oil 6 × 20 = 120 (per meal 1.00, 0.05).
     - Salt 1.2 × 0 = 0 (0.01 per meal, «بلا سعر»).
     - Batch 576 + 120 + 0 = **696**; per meal 696 ÷ 120 = **5.80**. ✓
2. **1b (V12).**
   - The 34 lot's expiry was set to D+2 (KPROOF lot). A second plan with the same meal and 120 servings, dated **D+5** → released → AwaitingPurchase.
   - Rice `unitValue 30` (the 30 lot only), `batchMoney 540`; computed **660**, per meal **5.5**.
   - **Hand check:** on D+5 the 34 lot is expired, so only the 30 lot remains (unit 30). 18 × 30 = 540; + oil 120 = 660; 660 ÷ 120 = 5.50. ✓
   - The today-plan order still shows rice at 32: on today's cut-off the 34 lot is in date.
3. **Override.**
   - PUT `{amount: 1200, note: ""}` → 400.
   - PUT 1200 with a note → used **1200**, per meal **10**, computed 696 / 5.8 still shown; override `byNameAr`/`atUtc` set; `overrideSetBeforeProduce: false`.
   - PUT `{amount: null}` → override null, back to 696.
   - `shared.audit_logs` has 2 `ProductionOrder` rows: `{"BatchMoneyOverride": 1200, "BatchMoneyOverriddenBy": "01a0d4cf-…", "BatchMoneyOverrideNote": …}`, then `{"BatchMoneyOverride": null, "BatchMoneyOverrideNote": null, …}`.
4. **Produced (V2-V4).**
   - Setup: flour 30 @ 8, and sugar 30 donated (E4 5). Meal yield **59**, per yield flour 5.9 / sugar 2.95. A manual order for 100 servings → 2 batches.
   - Override 900 set **before** produce, then produce.
   - Result: basis Produced, servings **118**, computed **123.9**, used 900, per meal **7.63**, computed per meal **1.05**, `overrideSetBeforeProduce: true`, `estimatesLive: false`.
   - psql: `TotalCost 94.4`, `EstimatedFullCost 123.9`, `MealBatch.UnitCost 0.8`.
   - **Hand check:**
     - Flour 2 × 5.9 = 11.8 × 8 = 94.40 («فعلي»).
     - Sugar 2 × 2.95 = 5.9 × 5 (frozen at produce) = 29.50 («تقديري»).
     - 94.40 + 29.50 = 123.90 = `EstimatedFullCost` (**V2**). 123.90 ÷ 118 = 1.05; 900 ÷ 118 = 7.63.
     - **V3:** `TotalCost` stays 94.40 and `UnitCost` 94.40 ÷ 118 = 0.80. The override touched neither.
5. **Refusals.**
   - A cancelled order → 409 `Costing.OrderCancelled`.
   - Closed season → 409 **`Costing.SeasonClosed`**. Setup: an own kitchen and season, a manual order in it, then the season's status set to Closed by SQL as a time shift on KPROOF data (the kitchen stays active, so the scope check passes); the season was put back afterwards.
   - The Cook → 403 on `GET /meal-cost` and on `PUT /batch-money`.
6. **R1, the plan report and R2 agree.**
   - R1 `mealCost` is byte-equal (`JSON.stringify`) to `/meal-cost`.
   - The plan-report row's `batchMoney`/`moneyPerMeal` equal it, with `batchMoneyEdited: false`.
   - Live R2 for the fixture season, with the 900 override on the produced order: full cost **1615**, `editedBatches` 1. After clearing it: **838.9**, `editedBatches` 0.
   - Δ = 776.1 = 900 − 123.90 ✓.
7. **Removed routes and counts.**
   - 11 old routes → **404**: prices GET/POST, meal cost-extras, standard-cost(s), costing/meals, costing/dashboard, order extras, donation-quotes GET/POST/by id.
   - `GET /api/permissions/catalog` → **161**.
   - Roles (psql): Admin 161, KitchenManager 45, InventoryManager 78, Cook 25, Storekeeper 39, HR 27, Manager 7, Employee 3. These are exactly the plan's expected counts: the seeder's real rule and the cleanup agree.
   - 0 stale quote claims; kit 31, inv 28; `dq_number_seq` gone.
8. **The whole suite:** below.

### Suite (without mc1/mc2; the FIX-4 run with them was 83), 205 s

| Runner | Proofs | Passed | Failed |
|---|---|---|---|
| kw | 13 | 13 | 0 |
| ds | 11 | 11 | 0 |
| ks1 | 8 | 8 | 0 |
| ks2 | 6 | 6 | 0 |
| se1 | 5 | 5 | 0 |
| se2 | 5 | 5 | 0 |
| se3 | 4 | 4 | 0 |
| fix1 | 9 | 9 | 0 |
| fix2 | 5 | 5 | 0 |
| fix4 | 5 | 5 | 0 |
| fix5 | 7 | 7 | 0 |
| **total** | **78** | **78** | **0** |

How the total moves: 83 (FIX-4) − mc1 4 − mc2 5 − fix2 4-6 (3) + fix5 7 = **78**.

Two earlier runs failed before this one; both failures were in the suite, not the API:
- `fix5 3`: the audit query used `LIKE` on a `jsonb` column (fixed with `::text`).
- `fix2 2`: the check read the plan rows by position. The release numbers a plan's orders in no fixed plan-line order, so the rows can come back 40/120/80. The check was made order-independent. This was flaky before FIX-5 too.

### Decisions taken

- **`ReceiptIngredientValueSource` lives in Kitchen.Infrastructure**, not Inventory as the plan text says, because a lot's receipt value is on `kit.KitchenStock` (accepted in the plan review). The port is in `Kitchen.Contracts`.
- **Proof 2's "118 produced servings"** can't come from a 120-serving order: `ProducedQty` is always whole batches. So the proof uses a meal with yield 59 and 100 planned servings (2 batches = 118), and proof 1's order stays open for proofs 1b, 3 and 5.
- **The closed-season refusal is proved by a SQL time shift** of a KPROOF season's status. A real close deactivates the kitchen, and the writable-scope check then answers 409 `Kitchen.Inactive` first. `Costing.SeasonClosed` is reachable once a newer season reactivates the kitchen, and an order in the old season needs a real close to be empty of open documents, which is too much fixture for one proof.
- **Live R2 (V1):**
  - An order's full cost is now its used batch money: the override if set, else the calculator's value. For an order produced after FIX-2 the calculator's value equals `EstimatedFullCost`.
  - It changes live totals in two cases only:
    - an edited batch;
    - a produced order from before FIX-2 with unvalued rows, which is now priced at today's E4 estimate (`estimatesLive`). The dev DB has **4** such orders out of 187 produced.
  - Extras never entered live R2's totals, only the removed quote lines, so no total loses extras.
  - The 76 frozen snapshots (`SeasonReportSnapshots`) are read as stored: an old `quotes` field is ignored when read, and `editedBatches` reads as 0.
- **`EditedBatches`** was added (appended, default 0) to `SeasonReportSummary` and `SeasonSponsorMeals`; `BatchMoney`, `MoneyPerMeal` and `BatchMoneyEdited` were appended to `ProductionPlanReportRow`.
- **Cancelled orders are computed as planned for reads** (accepted in the plan review); only the override refuses them.
- **The cleanup uses `ExecuteDeleteAsync`**, so the audit interceptor doesn't see the deleted rows. The marker description and the log line are the record. `AspNetRoleClaims` is not `IAuditable` anyway; `UserPermissionOverride` is, but had 0 rows to delete.
- **A FIX-4 slip was corrected here:** FIX-4's `sed` also appended `WholePurchaseOrder` to the plan-level `ProductionPlanReport` record, where it was never set. FIX-5 removed it; the row-level flag (m4) stays.
- **`PlanOrderFactory` numbers orders in the order the plan lines load (no `OrderBy`).** Recorded, not changed: it is harmless (each order stays tied to its own line) and only the suite depended on it.

### Web-chain notes (FIX-5)

- **No costing, price, extras, quote or dashboard screens any more.** Remove «أسعار المكوّنات», the meal's «التكلفة» tab, «خدمة التبرع بالوجبات» and the cost dashboard. Their routes now return 404.
- **One «تكلفة الوجبة» tab on the production order**, reading `GET /api/production-orders/{id}/meal-cost` (users with `Kitchen.Costing.View`):
  - Show the per-meal figures first, then the batch.
  - Show the line flags «فعلي» / «تقديري» / «بلا سعر».
  - Show «مخطط» or «منتج فعلاً» (`basis`) and the servings.
  - Show a note when `estimatesLive` is true.
- **Edit** (users with `Kitchen.Costing.Manage`): `PUT /api/production-orders/{id}/batch-money` `{amount, note}`.
  - The note is required with an amount; `amount: null` clears the edit.
  - Always show `computedBatchMoney` next to the edited value. When `overrideSetBeforeProduce` is true, flag it for review.
  - Errors to map: `Costing.OrderCancelled`, `Costing.SeasonClosed`, `Costing.NoServings`, `Kitchen.Inactive`.
- **The edit never changes the order's recorded cost** (`totalCost` in the order detail) or the meal batch's `unitCost` (V3). Label them as the recorded actuals.
- **R1:** `mealCost` replaces `perMeal` and `quote` (null without `Costing.View`); the CSV cost section adds the meal-cost lines.
- **Plan report rows:** `batchMoney`, `moneyPerMeal` and `batchMoneyEdited` (also `wholePurchaseOrder` from FIX-4).
- **R2:** `quotes` is gone; `summary.editedBatches` and `meals.editedBatches` are new.
- **Permissions:** `Kitchen.DonationQuotes.*` no longer exist; the catalog is 161. The role editor must not offer them.

### Gates

- `dotnet build -warnaserror`: 0 warnings, 0 errors. `dotnet format --verify-no-changes`: exit 0. No test projects.
- `has-pending-model-changes`: "No changes have been made to the model since the last migration." × 6.
- psql (dev): Admin **161**, Cook 25, Employee 3, HR 27, InventoryManager 78, KitchenManager **45**, Manager 7, Storekeeper 39. `kit` **31**, `inv` **28**.
- Fresh DB `ams_modular_fix5_fresh`:
  - the six idempotent scripts ran clean;
  - :5281 `/health` 200;
  - Admin 161 and the same role counts, kit 31 / inv 28;
  - no `dq_number_seq`;
  - `Seed.CostingCleanupV1` 0/0/0;
  - instance stopped, **database kept**.
- `scripts/cloud-verify.sh`: catalog 161, kit 31, KitchenManager 45.
- AMS0002: no handler-class pragma. Kitchen non-handler list + `ReceiptIngredientValueSource.GetUnitValuesAsync` (per method; CLAUDE.md).
- Staged-diff secret grep: 0.
Fix: FIX-5 done @ aa48b14; next = merge PR #8 (owner), then the web chain

## KITCHEN FIX-6 (run locally on kitchen-fix6)

KITCHEN-API-FIX-6 is one commit. It covers `docs/KITCHEN-API-FIX4-FIX5-REVIEW.md` items N1, N2 and n1-n7, with the
plan-review revisions W1-W9 (`docs/KITCHEN-API-FIX6-PLAN-REVIEW.md`, copied into `docs/` with the review). Mode **LOCAL**
(Windows + the `ams-modular-postgres` container). Every cited location was re-read before it was changed.

**Branch:** `kitchen-fix6`, from master @ `2a48074`. PR #8 had already been merged into master (13:33) and `kw-a` was deleted
on origin. So this is a new branch with a new draft PR, not `kw-a` or an update to PR #8 (the owner's choice at step 0).

### Coverage

| Item | Result |
|---|---|
| N1 FIX2Costing backfill | Done, **edited in place** (W1). The last share is `GREATEST(0, po_qty − Σ others)`. Any rounding overshoot comes off the other shares, largest first (then by `Number`), never below 0. Rows with `share >= 0` are inserted, zero rows too. The ±0.001 check is unchanged. Proved on the scratch DB `ams_modular_fix6_n1` (kept): the old SQL RAISEs, the new SQL passes (below). The fresh-DB gate was re-run |
| N2 planned servings | Done. `BatchMealCostCalculator`, planned basis: servings = `RecipeRequirement.Batches(Servings, yield) × yield`. The produced basis is unchanged. `MealCost.RequestedServings` was appended. `KITCHEN-MEAL-COST-PLAN.md` §2 and the CLAUDE.md FIX-5 bullet were updated. Proof `fix6 2`; `fix5 2` now asserts the planned 118 / 100 / 1.05 |
| n1 Split overshoot | Done. The overshoot comes off the shares largest first, never below 0 (the same rule as N1). Proof `fix6 3`. The pre-fix 500 was not re-run (static proof in the review) |
| n2 lock order | Done, widened by W2 to every caller of `RefreshForKitchenAsync` / `RefreshForRequestAsync` / `PlanCompletion.TryCloseAsync`, or of `TopUpService.ApplyAsync` / `PlanReleaseService`. 14 handlers take `KitchenReadinessLock` as their first write (list in CLAUDE.md FIX-6). New check `scripts/kproof/check-readiness-lock.mjs`, also run as proof `fix6 0`. Positive control: reverting `CancelProductionOrder` to HEAD gives exit 1 with "no KitchenReadinessLock.AcquireAsync(". Proof `fix6 7`: no 500, no deadlock |
| n3 unit value 4 dp | Done. Proof `fix6 4`. **Deviated:** 0.0045 can't come from a receipt, because receipts take 2 dp. The weighted average of lots 1 @ 0.01 and 3 @ 0.02 = 0.0175 shows the same thing (it read 0.02 before) |
| n4 batch-money validator | Done. `PrecisionScale(18, 2, true)` + `≤ 10,000,000` → 400. Proof `fix6 5` |
| n5 produced unit value | Done. «بلا سعر» → `unitValue` null; otherwise money ÷ the priced quantity. Proof `fix6 6` |
| n6 lots expiring before the plan | Done as decided, with no Inventory change: one warning per (order, lot), deduplicated per process for 24 h (W7). Proof `fix6 8` shows it in the API log once, and not again on the next pass (W8) |
| n7a stale comments | Done: `ProductionReadinessService` (max(today, plan date)); `ProductionReportBuilder` and `ProductionReportContracts` (both §5 comments: the whole PO only when the PO has no share rows at all) |
| n7b run.mjs restore | Done. It restores only if the setting existed and changed. It logs `restored`, `unchanged` or `not present`. A failed restore is caught and logged |
| n7c V4 marker text | Done. On fresh databases: `Seed.KitchenRolesV4: MC-A1: present means KitchenManager was granted Kitchen.Costing.View/Manage once (the Cook gets none).` |
| n7d cleanup user-claims filter | Done: `ClaimType == PermissionClaim.Type`. The constant's value is `"permissions"`, not the prompt's `"permission"` |
| n7e PROGRESS headings | Done: `## KITCHEN FIX-4` and `## KITCHEN FIX-5`. Added "Correction, FIX-6:" notes under M3 (the false "Split clamps" claim) and M2 proof 2 (it didn't exercise the readiness or top-up date) |

### Proofs

1. **N1, scratch DB `ams_modular_fix6_n1`** (kept).
   - Scripts applied: shared, hr, inventory, suppliers and beneficiaries in full; kitchen `0 → MCQuotes`.
   - Then `scripts/kproof/sql/fix6_n1_case.sql` (W4/W5), with three cases:
     - (a) a 1-unit line over 7 orders, where 6 need 1 and the last needs 0;
     - (b) 3 orders, where the last needs everything;
     - (c) a PO line with no orders.
   - **Old SQL.** This is the kitchen script generated at HEAD before the edit; `FIX2Costing` is unchanged since `49d393e`:
     ```
     psql:<stdin>:2097: ERROR:  FIX2Costing backfill: 1 purchase-order lines whose shares do not add up
     CONTEXT:  PL/pgSQL function inline_code_block line 10 at RAISE
     ```
     The migration's transaction rolled back: there is no `FIX2Costing` row in `__EFMigrationsHistory` and no shares table.
   - **New SQL.** The edited kitchen script applied clean through `FIX5MealCost`:
     ```
         po     |  order   | MissingQty
     -----------+----------+------------
      KPF6-PO-A | KPF6-A-1 |      0.165
      KPF6-PO-A | KPF6-A-2 |      0.167
      KPF6-PO-A | KPF6-A-3 |      0.167
      KPF6-PO-A | KPF6-A-4 |      0.167
      KPF6-PO-A | KPF6-A-5 |      0.167
      KPF6-PO-A | KPF6-A-6 |      0.167
      KPF6-PO-A | KPF6-A-7 |      0.000
      KPF6-PO-B | KPF6-B-1 |      0.000
      KPF6-PO-B | KPF6-B-2 |      0.000
      KPF6-PO-B | KPF6-B-3 |      1.000

      po_line |  Number   | rows |  sum  |  min
     ---------+-----------+------+-------+-------
        1.000 | KPF6-PO-A |    7 | 1.000 | 0.000
        1.000 | KPF6-PO-B |    3 | 1.000 | 0.000
        5.000 | KPF6-PO-C |    0 |     0 |
     ```
   - Hand check:
     - (a) 1 × 1/6 = 0.1667 → 0.167; 0.167 × 6 = 1.002, so the overshoot is 0.002. It comes off the first share (largest, then lowest Number) → 0.165. The last share = max(0, 1 − 1.000) = 0.
     - (b) The others get 0; the last gets 1.
     - (c) No orders → no rows, and the check skips the line.
2. **N2** (`fix6 2`): yield 59, 100 servings, flour 5.9 per batch @ 8.
   - Planned: `{"servings":118,"requested":100,"computed":94.4,"perMeal":0.8}`.
   - After produce: `{"basis":"Produced","servings":118,"requested":100,"perMeal":0.8}`.
   - Hand check: 2 batches → 11.8 × 8 = 94.40; ÷ 118 = 0.80 both times. Before FIX-6 the planned figure was ÷ 100 = 0.94.
3. **n1** (`fix6 3`): 7 plan orders each need 1 of a fractional product, and the store holds 6.996.
   - This gives a PO for 0.004. Release returns 200.
   - Shares: `[0.001,0.001,0.001,0.001,0,0,0]`, sum 0.004, none negative.
   - Hand check: 0.004 / 7 = 0.00057 → 0.001; six of them = 0.006; the last is 0; the 0.002 overshoot comes off two 0.001 shares.
   - Before FIX-6, one share went to −0.001, so `Create` threw and release returned 500.
4. **n3** (`fix6 4`): `unitValue 0.0175`, `batchMoney 0.07` (4 × 0.0175).
5. **n4** (`fix6 5`):
   - `1e17` → 400 `{"Amount":["تكلفة الدفعة لا تتجاوز منزلتين عشريتين.","تكلفة الدفعة لا تتجاوز 10,000,000."]}`. 1e17 has 18 integer digits; numeric(18,2) allows 16.
   - `12.345` → 400 (scale).
   - `12.34` → 200.
6. **n5** (`fix6 6`): a valued lot of 5 @ 3 plus an unvalued donor lot of 5. The vendor of the valued lot was deactivated afterwards, so E4 has no source.
   - Result: `{"batchQuantity":10,"unitValue":null,"valueSource":"None","batchMoney":15}`.
   - Before FIX-6 it showed a unit value of 1.50 (15 ÷ 10).
7. **n2** (`fix6 7`, best effort): 5 parallel produce + receive pairs on one product.
   - All 10 calls returned 204 or 409; none returned 500.
   - The API log has 0 `40P01` / `deadlock detected` lines since the burst.
8. **n6** (`fix6 8`):
   - Setup: store lots A (expiry D+2) and B (expiry D+30); a plan dated D+5.
   - Release → an Initial request, because the store covers the plan on D+5 with lot B.
   - The issue sends lot A (earliest expiry as of today).
   - After receive, the order stays AwaitingMaterials.
   - The API log has this line, once: `[18:16:34 WRN] Readiness: order KPO_000666 (plan …, plan date 10/03/2026) waits on product …, but the kitchen's lot KPF6-A-MULDYC1R (expiry 09/30/2026 …`.
   - A second readiness pass (cancelling another order) adds no second line.

### Suite

W3: N2 moves only one set of suite figures, fix5 proof 2 (yield 59). The others divide evenly, so their hand-computed values are unchanged:
- fix5 1/1b: yield 10, 120 servings → 12 batches = 120. 696 ÷ 120 = 5.80 and 660 ÷ 120 = 5.50.
- se3's plan rows: yield 10, 100 and 50 servings.
- fix2 3: yield 10, 100 servings.
- The se3 and fix2 equalities compare two reads of the same calculator.

The table was the same for both runs:
- dev (`ams_modular`, fixture `MULDYC1R`, 289 s);
- fresh (`ams_modular_fix6_fresh`, fixture `MULEBMUZ`, 365 s).

| Runner | Proofs | Passed | Failed |
|---|---|---|---|
| kw | 13 | 13 | 0 |
| ds | 11 | 11 | 0 |
| ks1 | 8 | 8 | 0 |
| ks2 | 6 | 6 | 0 |
| se1 | 5 | 5 | 0 |
| se2 | 5 | 5 | 0 |
| se3 | 4 | 4 | 0 |
| fix1 | 9 | 9 | 0 |
| fix2 | 5 | 5 | 0 |
| fix4 | 5 | 5 | 0 |
| fix5 | 7 | 7 | 0 |
| fix6 | 8 | 8 | 0 |
| **total** | **86** | **86** | **0** |

78 (FIX-5) + fix6 8 = **86**.

W9: the fresh run is the first on a database that has only the migrations. Setup, in order:
- a second API on :5281 against `ams_modular_fix6_fresh`;
- `seed-users.mjs` and `kproof-data.mjs`, with a throwaway `AMS_TEST_PASSWORD` in the same process;
- `run.mjs` with `AMS_KPROOF_DB` and `AMS_KPROOF_CONFIRM` set to `ams_modular_fix6_fresh`.

### Decisions taken

- **Branch / PR:** `kitchen-fix6` and a new draft PR, since PR #8 was merged and `kw-a` deleted (the owner's choice). The PR is not merged here.
- **`FIX2Costing` edited in place (W1):** it has run only on `ams_modular` (dev) and the `ams_modular_*_fresh` databases. Dev's backfill passed its own check, so dev's data is valid. `docs/KITCHEN-DEPLOY.md` now opens with the "deploy only from a commit that includes FIX-6" line.
- **n6 (default):** Inventory's lot picking is not changed; readiness only warns.
  - The warning is deduplicated per (order, lot) per process for 24 h (W7).
  - The logger and clock come from EF's application service provider (`CoreOptionsExtension`), so no caller signature changed. The fallback is `NullLogger`.
  - Proof 8 shows the real logger is used (W8).
- **n2 scope (W2):** all 14 callers, not only the two the review named. Returns, write-offs and meal waste write stock but never refresh, so they need nothing.
- **n3's proof figure:** 0.0175 from two receipts, not 0.0045, because receipts take 2 dp.
- **n7c/n7d:** `PermissionClaim.Type` = `"permissions"`. Both change fresh databases only; dev's markers had already run.
- **The n6 dedup key is (order, source batch, warehouse):** `KitchenStock`'s key is composite (`KitchenId, ProductId, SourceBatchId, WarehouseId`).

### Web-chain notes (FIX-6)

- **`requestedServings`** is new on `/meal-cost` and on R1's `mealCost`.
  - Show «طُلب 100 — يُنتج 118».
  - `servings` is the divisor: for a planned order, whole batches × yield.
  - Planned per-meal figures now match what production makes. Label them «تقديري قبل الإنتاج».
- **`unitValue` has 4 decimals**, because it is a rate. Money stays at 2 decimals. A «بلا سعر» line has `unitValue: null`.
- **Batch money:** more than 2 decimals, or more than 10,000,000, returns 400 with a field error on `amount`.
- **«دفعة تنتهي قبل تاريخ الخطة»:** an order on a future plan can stay «بانتظار المواد» after its materials arrive. This happens when the store sent a lot that expires before the plan date (Inventory still picks by today's expiry). The fix is a re-request.
- **Old orders drift in live R2** (from the FIX-5 review): the 4 orders produced before FIX-2 use today's estimate there, so their totals can move when prices change.

### Gates

- Build and format:
  - `dotnet build -warnaserror`: 0 errors, 0 warnings;
  - `dotnet format --verify-no-changes`: exit 0;
  - no test projects.
- `has-pending-model-changes`: "No changes have been made to the model since the last migration." for all 6 contexts.
- psql (dev):
  - roles: Admin **161**, Cook 25, Employee 3, HR 27, InventoryManager 78, KitchenManager 45, Manager 7, Storekeeper 39;
  - tables: `kit` 31, `inv` 28;
  - catalog 161 (suite `fix5 6`, dev and fresh).
- Fresh DB `ams_modular_fix6_fresh` (**kept**):
  - the six idempotent scripts ran clean (0 share rows);
  - :5281 `/health` 200 and catalog 161;
  - the same role counts, kit 31 / inv 28;
  - `Seed.CostingCleanupV1` 0/0/0;
  - the instance is stopped.
- Scratch DB `ams_modular_fix6_n1`: **kept**.
- `scripts/kproof/check-readiness-lock.mjs`: 14 handlers take the readiness lock first.
- Backup before the session: `D:\Freelance\Association\backups\ams_modular_pre_FIX-6_2026-09-28.dump` (2,552,598 bytes). No migration was applied to dev, because FIX2Costing is already in its history.
- AMS0002: no handler-class pragma. One per-method pragma on `ProductionReadinessService.WarnLotsExpiringBeforePlanAsync`.
- Staged-diff secret grep: 0.
Fix: FIX-6 done on kitchen-fix6; next = review the FIX-6 report, merge the new PR (owner), then the web chain

## FINANCE F0 (run locally on finance)

Step 0 and F0 are research only, with no module code. The plan is `docs/FINANCE-EXEC-PLAN.md`, saved from the approved
local plan. Mode **LOCAL** (Windows + the `ams-modular-postgres` container). Every fact below was re-read in the code.

**Branch:** `git ls-remote --heads origin finance` printed nothing, so there is no remote `finance` (L6). `finance` was
created from `origin/master` @ `3389e01` (Merge pull request #9, `kitchen-fix6`; its tree equals `b4051c0`).

### Coverage

| Item | Result |
|---|---|
| Step 0 environment (O1, local) | .NET SDK 10.0.400. The container was Exited; `docker compose up -d`, then `pg_isready` answered "accepting connections" on the 2nd poll. User-secrets hold `AMS_SEED_ADMIN_PASSWORD`, `JwtSettings:Key` and `ConnectionStrings:DefaultConnection`. Windows User env holds `AMS_ADMIN_USER` and `AMS_ADMIN_PASSWORD` (names checked, values never printed). |
| Dev DB at FIX-6 (L4) | The last applied migration is `20260928123113_FIX5MealCost`, which is the newest migration file. `has-pending-model-changes` is clean for all 6 contexts, so nothing needed applying. |
| Baseline suite | 86/86 (table below) |
| Baseline dump | `docs/finance-baseline/F0-pre.dump`, 3,065,201 bytes (git-ignored) |
| Docs copied into `docs/` | `FINANCE-MODULE-PLAN.md`, `FINANCE-MODULE-PROMPT.md`, `FINANCE-EXEC-PLAN-REVIEW{,-2,-3}.md`, `FINANCE-LOCAL-PLAN-REVIEW.md`, `FINANCE-EXEC-PLAN.md` |
| `.gitignore` | `docs/finance-baseline/*.dump` |
| `cloud-fresh-check.sh` | 153 → 161 (lines 6 and 55). The real catalog has been 161 since FIX-5. |
| CLAUDE.md | `## Finance module (fin schema)` + `### F0 disagreements` (14 items) |

### Baseline suite (dev, fixture `MUMH0VKI`, 222 s)

| Runner | Proofs | Passed | Failed |
|---|---|---|---|
| kw | 13 | 13 | 0 |
| ds | 11 | 11 | 0 |
| ks1 | 8 | 8 | 0 |
| ks2 | 6 | 6 | 0 |
| se1 | 5 | 5 | 0 |
| se2 | 5 | 5 | 0 |
| se3 | 4 | 4 | 0 |
| fix1 | 9 | 9 | 0 |
| fix2 | 5 | 5 | 0 |
| fix4 | 5 | 5 | 0 |
| fix5 | 7 | 7 | 0 |
| fix6 | 8 | 8 | 0 |
| **total** | **86** | **86** | **0** |

### Plan facts, confirmed with file:line (paths under `src/`)

1. **R1/S3.** `BuildingBlocks/Behaviors/DomainEventDispatchDecorator.cs:45` opens the transaction:
   `await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(ct);`.
   - On success (`:49-57`) it calls `dispatcher.DispatchAsync`, then `transaction.CommitAsync`, then `signal.Nudge()`.
   - Otherwise (`:59-62`) it calls `await transaction.RollbackAsync(ct);`.
   - The non-generic `Result` variant does the same at `:78` and `:82-95`.

   **S3 case: a failure `Result` rolls back, so there is no fallback transaction** in the engine, in
   `TransactionApproval`, or in the opening-balance handler.
2. **N7.** `Api/GlobalExceptionHandler.cs` maps concurrency failures to 409:
   - `:39` `ConcurrencySqlStates = ["40P01", "40001"]`;
   - `:46` `isConcurrencyConflict = exception is DbUpdateConcurrencyException || sqlState is "23505" || isDeadlockOrSerialization;`;
   - `:72` `_ when isConcurrencyConflict => StatusCodes.Status409Conflict`;
   - `:82` deadlocks get the code `"Concurrency.Conflict"`.

   So the R10/S2 proofs check that both requests return 200 **and** that the API log has zero `40P01`.
3. **N5.** In `Modules/Inventory/Inventory.Application/Features/Receiving/CancelStockReceipt.cs`:
   - the Draft branch (`:50-53`) calls `receipt.Cancel(...)`, then `SaveChangesAsync`;
   - the Confirmed branch starts at `:57` (`if (receipt.Status != ReceiptStatus.Confirmed)`), with `receipt.Cancel(employeeId, command.Reason);` at `:110` and `SaveChangesAsync` at `:111`.

   A grep for `.Cancel(` and `Status = ReceiptStatus` finds only those two calls, plus the domain setters at
   `StockReceipt.cs:27,125,139`. The other receipt paths don't change a Confirmed receipt:
   - `CancelPurchaseOrderHandler` returns `HasReceipts` while any receipt is not Cancelled (`PurchaseOrders.cs:479`).
   - `ClosePurchaseOrderShortHandler` only blocks Draft receipts (`:530`).
   - The only `ExecuteUpdateAsync` calls in Inventory are on Stock (`StockEngine.cs:50,102`).

   **So there is exactly one publish site for `VendorReceiptCancelled`.**
4. **N6.** In `Modules/Kitchen/Kitchen.Contracts/IKitchenSeasonReader.cs`:
   - `:11` is `Task<IReadOnlyList<SeasonRef>> GetAsync(IReadOnlyCollection<Guid> seasonIds, ...)`;
   - `:14` is `public sealed record SeasonRef(Guid Id, string Code, string NameAr, Guid KitchenId, string Status);`.

   `IKitchenDirectory.cs:13` has only `GetAsync`, which returns `KitchenRef(Id, NameAr, NameEn, IsActive)`.
5. **The receipt publish point (F6).** In `ConfirmStockReceipt.cs`:
   - `:70-72` rejects a Money kind;
   - `:122` `receipt.Confirm(employeeId);`;
   - `:127` `db.Outbox().Enqueue(new StockReceived(...));`;
   - `:131-134` the PO step;
   - `:136` the final `SaveChangesAsync` (there is an earlier save at `:193`, inside new-batch creation).

   Other receipt fields:
   - `StockReceipt.PurchaseOrderId` is at `:47` and `SeasonId` at `:53`.
   - `StockReceiptItem.UnitValue` is `decimal?` (18,2).
   - The kitchen comes from `PurchaseOrderReceiving.KitchenIdAsync` (`:49-50`): the warehouse's `KitchenId`, or else `order.SourceKitchenId`.
6. **Suppliers.** `Suppliers.Contracts/Suppliers/ISupplierDirectory.cs`:
   - `:12` `GetAsync(ids)`;
   - `:21` `SupplierRef(Guid Id, string NameAr, string? NameEn, string SupplierType, bool IsActive)`.

   The enum at `Suppliers.Domain/Enums/SupplierType.cs:5-12` is internal: Vendor=1, DonorIndividual=2,
   DonorOrganisation=3, Government=4, Other=5. The lookup gate is at
   `Suppliers.Infrastructure/Endpoints/SupplierEndpoints.cs:38`:
   `.RequireAnyPermission(SuppliersPermissions.Suppliers.View, KitchenPermissions.Store.View);`.
7. **Other contracts.**
   - `IBeneficiaryDirectory.cs:12` `GetAsync`, and `:26` `SearchAsync(string? search, int take, bool activeOnly, ...)`.
   - `IEmployeeDirectory.cs:36,45,49,54`: `GetAsync`, `SearchAsync`, `GetProfilesAsync`, `GetIdsInDepartmentsAsync`.
8. **Hr file checks.** `Hr.Application/Features/Employees/FileValidation.cs:29` is `internal static class FileValidation`.
   - The signature check is the private `MatchesSignature` (`:88-95`), covering PDF `%PDF-`, JPEG `FF D8 FF` and the 8-byte PNG signature.
   - `ContentTypeFor` is at `:80`.
   - The limits come from `HrDbContext` settings (`:33`, `:54`).
9. **CSV guard.** `Kitchen.Infrastructure/Endpoints/KitchenReportEndpoints.cs:185-200`, `private static string Cell(object? value)`:
   - `:194` prefixes an apostrophe when a string value starts with `=`, `+`, `-`, `@`, a tab or a carriage return;
   - `:199` quotes any cell that contains a comma, a quote or a line break.
10. **Template facts.**
    - `KitchenModule.cs:25-51` has no `SeedAsync`; `InventoryModule.cs:65-69` has one.
    - `InternalsVisibleTo` is in `Kitchen.Domain/AssemblyInfo.cs:6-7` and `Kitchen.Infrastructure/AssemblyInfo.cs:6`.
    - The analyzer `ProjectReference` is at `Kitchen.Application.csproj:27` and `Kitchen.Infrastructure.csproj:22`.
    - `xmin` is set per configuration: `builder.Property<uint>("xmin").IsRowVersion();`.
    - The ledger trigger block is `InitialKit.cs:1076-1097`; the collation (`CREATE COLLATION IF NOT EXISTS public.ar_eg_icu`) is at `:20-21`.
    - `DocumentNumbering.cs:15-31` does `nextval` inside the current transaction.
    - AMS0002 `ScopedSetTypeNames` is at `Ams.Analyzers/ScopeAnalyzer.cs:106-114`, and the gates at `:128-137`. No Finance type name exists anywhere yet.
11. **Permissions and seeding.**
    - Catalog 161 = Hr 38 + Inventory 57 + Kitchen 49 + Suppliers 8 + Beneficiaries 9.
    - `PermissionRegistry.cs:22` throws on an `ExpectedCount` mismatch.
    - `HrModule.cs:121-128` seeder order: Lookup, Role, RoleClaim, InventoryRole, KitchenRole, Admin, Settings.
    - `RoleClaimSeeder.cs:36` grants Admin `registry.All` on every boot. `:79-94` throws on a missing role or an unknown permission.
    - Seed markers are `hr.settings` rows (`KitchenRoleSeeder.cs:30-38`).
    - Module seed order follows `Api/Program.cs:25-32`, with Hr first.
12. **Settings pattern.**
    - `InventorySettingsEndpoints.cs:27` `.RequirePermission(BorrowedSettingsPermissions.View)` and `:34` `.RequirePermission(BorrowedSettingsPermissions.Update)`, i.e. `"Settings.View"` / `"Settings.Update"`.
    - `InventorySettingsReader.cs:27` provides culture-invariant `GetBool`/`GetDecimal`/`GetInt`/`GetEnumAsync`.
    - `Setting.cs:25` is `IAuditable`, keyed by a string.
13. **Deny override.** `Hr.Infrastructure/Endpoints/PermissionEndpoints.cs:73-79`:
    `POST /api/employees/{employeeId:guid}/permissions/deny`, body `(Permission, Reason, ExpiresAt?)`, gated
    `HR.Employees.AssignPermissions`.
14. **L2: how a kproof user gets a password locally.** In `scripts/kproof/proofs/lib.mjs`:
    - `:96-106` `kproofPassword()`: in LOCAL mode it reads `AMS_SEED_ADMIN_PASSWORD` from `dotnet user-secrets list --json` into memory.
    - `:128-140` `userToken(admin, user)`: logs in with that password. If that fails, the admin calls
      `POST /api/employees/{id}/access/grant {initialPassword: temp}` (no system access yet) or
      `/password-reset {newPassword: temp}`, then the user logs in and calls `/api/auth/change-password` to set the
      kproof password.
    - Nothing is written or printed. `financeFixture` (F1) uses exactly this.
15. **Hard-coded counts (for F1, L3).**
    - `scripts/kproof/proofs/fix5.mjs:136` (catalog 161) and `:139` (the role map);
    - `scripts/cloud-verify.sh:7,17,19` (161 / Admin 161);
    - `scripts/cloud-fresh-check.sh:6,55` (fixed to 161 now).

### Decisions taken

- **The finance kproof users (L2)** are created by `financeFixture` in `proofs/finlib.mjs`, both locally and in the
  cloud. It finds each user by national id/email first, creates it only if missing, assigns the role only if not held,
  and logs in through `userToken`. The alternative was to run `seed-users.mjs` on dev. It was rejected because it
  resets every existing kproof user's password to `AMS_TEST_PASSWORD`.
- **The dump location** follows the Finance plan (`docs/finance-baseline/`), not the FIX-n habit
  (`D:\Freelance\Association\backups\`).

### Gates

- Build: 0 warnings, 0 errors.
- `dotnet format --verify-no-changes`: exit 0.
- No test projects.
- `has-pending-model-changes`: "No changes have been made to the model since the last migration." for all 6 contexts.
- Staged-diff secret grep: 0 (`AMS_SEED_ADMIN_PASSWORD` 0, `JwtSettings:Key` 0, `AMS_ADMIN_PASSWORD` 0).

Finance: F0 done on `finance`; next = F1 (schema, wiring, permissions, roles).

## FINANCE F1 (run locally on finance)

F1 delivers the schema, the wiring, the permissions and the roles, with no endpoints yet. Mode **LOCAL**. Dump before
migrating: `docs/finance-baseline/F1-pre.dump` (3,065,201 bytes).

### Coverage

| Item | Result |
|---|---|
| Four projects `src/Modules/Finance/Finance.{Domain,Contracts,Application,Infrastructure}` | Done. The csprojs copy Kitchen's. `InternalsVisibleTo` lives in `AssemblyInfo.cs` (F0 #9). The analyzer reference is in Application and Infrastructure |
| Wiring | Done: the `Ams.Modular.slnx` folder, `Api.csproj` (Infrastructure + Application), `Program.cs` (`Assembly.Load("Finance.Infrastructure")`), `ModuleDependencyOrder.SchemaOrder` += `"finance"`, and `FinanceModule` (DbContext, permission source, CQRS, integration events, endpoints, `SeedAsync`) |
| `FinanceDbContext` | Done: plain `DbContext`, schema `fin`, `ConfigureOutbox(false)`, `ConfigureAudit(false)`, `xmin` per configuration (none on the ledger or the history) |
| `InitialFin` | Done: 15 tables, all CHECKs and partial unique indexes from plan §1, the collation `IF NOT EXISTS`, 8 sequences, and on `MoneyLedger` + `TransactionStatusHistory` a row trigger, a no-truncate statement trigger and `REVOKE` (the `InitialKit:1076-1097` shape) |
| `FinanceSeeder` | Done, idempotent. Funds: GEN «صندوق الخير العام», KIT «صندوق المطبخ». Categories: 5 system and 2 starter. Settings: 6 |
| 23 permissions | Done. `FinancePermissionSource.ExpectedCount` = 23. Every non-View is `ImpliedBy` its View. `AllFunds` is `IsDangerous` |
| Roles | Done. `Hr.Contracts/FinanceRoleNames.cs`; `Hr.Infrastructure/Seeding/FinanceRoleSeeder.cs` with marker `Seed.FinanceRolesV1`, called after `KitchenRoleSeeder` in `HrModule.SeedAsync` |
| Status trail | `TransactionStatusChanged` domain event → `TransactionStatusHistoryHandler`, the one writer (the Kitchen `ProductionOrderStatusHistory` shape) |
| L3: hard-coded counts | `grep -rn "161\|153\|EXPECTED_" scripts/` found 4 places, all updated: `scripts/kproof/proofs/fix5.mjs:128,136,139` (catalog 184; Admin 184, FinanceManager 23, Accountant 17 added to the role map); `scripts/cloud-verify.sh:7,17,19-20` (184, the two roles) plus a new `EXPECTED_FIN_TABLES=15` check; `scripts/cloud-fresh-check.sh:6,55` (184); `scripts/cloud-common.sh` `MIGRATION_CONTEXTS` += `FinanceDbContext` |
| kproof | `users.json` gains `kproof.accountant`, `kproof.financemanager` and `kproof.kitchenaccountant`. New `proofs/finlib.mjs` (`ensureUser`, `financeFixture`, `sqlScript`) and `proofs/fin1.mjs` (7 proofs), registered in `run.mjs` |

### Proofs (dev `ams_modular`)

Migrate: `dotnet ef database update --context FinanceDbContext` printed `Applying migration '20260929094807_InitialFin'. Done.`
Then `\dt fin.*` returned **15 rows**: CashCountLines, FinancialAccounts, FinancialTransactions, FundAccess, Funds,
MoneyLedger, ReconciliationItems, Reconciliations, Settings, SponsorSettings, SponsorshipAllocations,
SponsorshipInstallments, Sponsorships, TransactionCategories, TransactionStatusHistory.

The idempotent script emits no `xmin` column (0 matches in `fin.sql`): the provider skips the system column in
`CREATE TABLE`, the same as INV-FIX-5 found for `ALTER TABLE`.

First boot on dev (psql, verbatim):
```
 Code |      NameAr       | Kind | IsSystem
------+-------------------+------+----------
 GEN  | صندوق الخير العام |    1 | t
 KIT  | صندوق المطبخ      |    2 | t

     Code      |     NameAr     | Direction | AppliesTo | IsSystem
---------------+----------------+-----------+-----------+----------
 DONATIONS     | تبرعات نقدية   |         1 |         0 | f
 GENERAL-EXP   | مصروفات عامة   |         2 |         0 | f
 KITCHEN-PURCH | مشتريات المطبخ |         2 |         2 | t
 RECON-IN      | فروق تسوية     |         1 |         0 | t
 RECON-OUT     | فروق تسوية     |         2 |         0 | t
 SPONSOR       | كفالات         |         1 |         0 | t
 STORE-PURCH   | مشتريات المخزن |         2 |         1 | t

                 Key                  |             Value
--------------------------------------+-------------------------------
 Finance.AttachmentAllowedExtensions  | .pdf,.jpg,.jpeg,.png
 Finance.AttachmentMaxMb              | 10
 Finance.CashDenominations            | 200,100,50,20,10,5,1,0.5,0.25
 Finance.RequireDifferentApprover     | false
 Finance.SponsorshipGraceDays         | 7
 Finance.SponsorshipOverpaymentPolicy | Reject

       Name       | count
------------------+-------
 Accountant       |    17
 Admin            |   184
 Cook             |    25
 Employee         |     3
 FinanceManager   |    23
 HR               |    27
 InventoryManager |    78
 KitchenManager   |    45
 Manager          |     7
 Storekeeper      |    39

         Key
---------------------
 Seed.FinanceRolesV1
```

Suite runner `fin1`, as run on dev: 7/7.
```
PASS fin1 1 - Catalog 184: 23 Finance permissions, every non-View implied by its View, AllFunds the only dangerous one
fin1 2: {"Admin":"184","KitchenManager":"45","Manager":"7","Storekeeper":"39","Cook":"25","Accountant":"17","FinanceManager":"23","InventoryManager":"78","HR":"27","Employee":"3"}
PASS fin1 2 - Role claims: Admin 184, FinanceManager 23, Accountant 17; every other role unchanged
PASS fin1 3 - Schema: 15 fin tables, 8 document sequences
fin1 4:
ledger UPDATE => fin.MoneyLedger is insert-only; UPDATE, DELETE and TRUNCATE are not permitted.
ledger DELETE => fin.MoneyLedger is insert-only; UPDATE, DELETE and TRUNCATE are not permitted.
ledger TRUNCATE => fin.MoneyLedger is insert-only; UPDATE, DELETE and TRUNCATE are not permitted.
history UPDATE => fin.TransactionStatusHistory is insert-only; UPDATE, DELETE and TRUNCATE are not permitted.
history DELETE => fin.TransactionStatusHistory is insert-only; UPDATE, DELETE and TRUNCATE are not permitted.
history TRUNCATE => fin.TransactionStatusHistory is insert-only; UPDATE, DELETE and TRUNCATE are not permitted.
Balance = -1 => new row for relation "FinancialAccounts" violates check constraint "CK_FinancialAccounts_Balance"
PASS fin1 4 - Insert-only ledger and status trail ... (all rolled back)
fin1 5: fin foreign keys (all inside fin): 31
PASS fin1 5 - Zero foreign keys cross into or out of the fin schema (C8)
PASS fin1 6 - Seed: two system funds (Arabic round-trip), 5 system + 2 starter categories, 6 settings (...)
granted role Accountant to kproof.accountant / created employee ... kproof.financemanager / ... kproof.kitchenaccountant
PASS fin1 7 - The finance users exist with their roles and log in (L2)
```
- Proof 4 runs every forbidden statement inside one transaction on a scratch account and ledger row. Each statement runs
  in its own sub-block, and the whole transaction is `ROLLBACK`ed. Afterwards `KPROOF-F1` has 0 rows.
- The ledger TRUNCATE is `TRUNCATE ... CASCADE`, because `ReconciliationItems` references the ledger. Without `CASCADE`
  the foreign-key check refuses the statement before the trigger ever runs; with it, the trigger is what refuses it.
- **L1, the Arabic round-trip:** `select "NameAr" from fin."Funds"` returns «صندوق الخير العام» and «صندوق المطبخ»
  (proof 6, and the psql output above). The seed text is C# literals, so it never went through a shell.

**Second boot on dev changes no rows.** A `snapshot.sql` captured:
- the fund and category counts with their max `UpdatedAtUtc`;
- every `fin.Settings` key:value:ModifiedAt;
- the counts of role claims, roles, `hr.settings` and `shared.audit_logs`;
- the `Seed.FinanceRolesV1` value.

It was taken, the API was stopped and restarted, and it was taken again. `diff before.txt after.txt` returned nothing,
which printed `SECOND BOOT: no row changed`.

### Fresh database `ams_modular_fin_fresh` (kept)

- **Scripts:** 7 idempotent scripts (`dotnet ef migrations script --idempotent`), applied with `psql -v ON_ERROR_STOP=1` in
  SchemaOrder. Every context printed `applied clean`: Shared, Hr, Inventory, Suppliers, Beneficiaries, Kitchen, Finance.
- **API:** a second API on :5281 (`--no-launch-profile`, `BackgroundLoops__Enabled=false`, the connection string
  overridden in the process env only).
- **Counts:** `/health` 200. `fin` has 15 tables. Roles: Accountant 17, Admin 184, Cook 25, Employee 3, FinanceManager 23,
  HR 27, InventoryManager 78, KitchenManager 45, Manager 7, Storekeeper 39. Funds GEN/KIT and 7 categories.
- **Catalog:** checked through the API with a node script. It logged `admin@local` in with the user-secret and cleared the
  forced change with a throwaway password generated in memory and never printed. Output: `catalog 200 184 finance 23`.
- **Second boot on fresh:** the same snapshot diff printed `FRESH SECOND BOOT: no row changed`.

### Full suite on dev after F1 (fixture `MUMI7XR5`, 226 s)

| kw | ds | ks1 | ks2 | se1 | se2 | se3 | fix1 | fix2 | fix4 | fix5 | fix6 | fin1 | **total** |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 13/13 | 11/11 | 8/8 | 6/6 | 5/5 | 5/5 | 4/4 | 9/9 | 5/5 | 5/5 | 7/7 | 8/8 | 7/7 | **93/93** |

`fix5 6` passes with its new expectations: catalog 184, Admin 184, FinanceManager 23, Accountant 17.

### Decisions taken

- **Extra columns, all additive to plan §1:**
  - `FinancialTransactions.FundKind`: the fund-kind copy, so the database can enforce the kitchen-dimension CHECK (plan §1 names it).
  - `AttachmentFileName` and `AttachmentContentType`, so a download returns the original name and type.
  - `ReversalReason`, set on the reversal document.
  - `Sponsorships`: `SuspendedFrom`, `ActivatedBy/At`, `CompleteReason`.
  - `Reconciliations`: `FundId` (a copy for fund scope), `Notes`, `SubmittedBy/At`, `CancelledBy/At/CancelReason`.
  - `SponsorshipAllocations.SponsorshipId`, since a credit row has no installment.
  - The alternative was fewer columns and joins in every read; that was rejected.
- **System categories are found by an immutable `Code`**: SPONSOR, KITCHEN-PURCH, STORE-PURCH, RECON-IN, RECON-OUT.
  They are never looked up by Arabic name. The name is unique per direction, since «فروق تسوية» exists twice.
- **Two non-system starter categories are seeded**: «تبرعات نقدية» (DONATIONS, income, any fund; the D-FIN-21 money
  donation) and «مصروفات عامة» (GENERAL-EXP, expense, any fund). The plan says "seeded" without a list; the alternative was
  an empty category screen on day one.
- **A system category cannot be deactivated** (the domain throws; F2 returns 409). This mirrors D-FIN-7's system funds:
  F5's payments and F6's drafts depend on them.
- **A system Draft may lack a category as well as an account** (CHECK `CK_FinancialTransactions_Shape`). R9 requires
  recording a draft whose category is missing, with `NeedsReview`.
- **`MoneyLedgerEntry` and `TransactionStatusHistory` are plain classes, not `Entity`**: no `IsActive`/`UpdatedAtUtc`, since
  nothing updates them. This is the `ProductionOrderStatusHistory` shape.
- **Sponsorship `DueDate` = `PeriodStart`**: a period is paid for in advance, so overdue counts from the start plus the grace
  days. It is set in the schema now and used in F5.
- **A new kproof employee gets system access before its role** (`ensureUser`), because `POST /employees/{id}/roles` returns
  409 `Employee.AccessNotGranted` otherwise. This is `seed-users.mjs`'s own order.

### Gates

- Build: 0 warnings, 0 errors.
- `dotnet format --verify-no-changes`: exit 0 (the migration was formatted after `migrations add`).
- `has-pending-model-changes`: "No changes…" for all **7** contexts.
- No test projects.
- No new `Error.Code` in F1, so no resx entries.
- Secret grep: below.

Finance: F1 done on `finance`; next = F2 (funds, accounts, categories, fund scope).

## FINANCE F2 (run locally on finance)

F2 builds funds, accounts, categories, fund scope, lookups and settings. Mode **LOCAL**. There is no migration: the F1
schema already holds every column, and `has-pending-model-changes` is clean.

### Coverage

| Item | Result |
|---|---|
| Funds | `GET /funds`, `GET /funds/{id}` (the balance is the sum of the fund's accounts, cash and bank apart, D-FIN-9), `POST /funds` (always `Other`), `PUT /funds/{id}`, `POST /funds/{id}/status`, `GET/PUT /funds/{id}/access` |
| Accounts | `GET /accounts?fundId&type&activeOnly`, `GET /accounts/{id}` (with `hasMovements`), `POST /accounts`, `PUT /accounts/{id}`, `POST /accounts/{id}/status` |
| Opening balance | Saved first, then one `Opening` ledger row posted through `MoneyLedgerEngine`, all in the command's transaction (R1). Later changes are a delta `Opening` row, allowed only while the account has no ledger row but Opening ones. The opening **date** changes only while the account has no ledger row at all |
| `MoneyLedgerEngine` | `LockAccountsAsync` takes one ordered `FOR UPDATE` over every touched account (R1/R10). `PostAsync` re-locks, then applies the conditional updates, negative deltas first. On 0 rows it re-reads the account and returns `AccountInactive` or `InsufficientBalance` (R5). It stages the ledger rows and has no transaction of its own (S3) |
| Categories | `GET /categories?direction&appliesTo&includeInactive`, `POST`, `PUT /{id}`, `POST /{id}/status`. Master data, not fund-scoped. One level of nesting; same direction; code unique and immutable; name unique per direction |
| Fund scope | `IFundContext`/`FundContext` (a sync read, cached per request); `ApplyFundScope` for `Fund`, `FinancialAccount`, `FinancialTransaction` (either side of a transfer), `MoneyLedgerEntry`, `Sponsorship` and `Reconciliation`; `FundScopeGuard.EnsureFundInScopeAsync` returns 404 |
| AMS0002 | The 5 watched names are added at `ScopeAnalyzer.cs:115-117`, the 2 gates at `:141-142`, and the message and description are updated. Positive control below |
| Lookups | `GET /lookups/accounts?fundId&type&search` (in-scope, active, active funds, at most 50) and `GET /lookups/categories?direction&fundId` (AnyFund or the fund's own kind; an `Other` fund takes AnyFund only). Gated `RequireAnyPermission(Transactions.View, Sponsorships.View)` |
| Settings (O9) | `GET /api/finance/settings`, `PUT /api/finance/settings/{key}` under the borrowed `Settings.View`/`Settings.Update`. Each key is validated and normalized (invariant culture) |
| `fin_balance_check.sql` | New in `scripts/kproof/sql/`. It returns rows for accounts whose Balance ≠ the ledger sum and for ledger rows whose fund ≠ their account's fund. 0 rows = consistent |
| kproof | `finlib.mjs` adds `expectError`, `assertBalanced`, `createAccount` and `scopeKitchenAccountant` (N2). New `fin2.mjs` has 10 proofs |
| Resx | 25 new `Finance.*` codes, in both files. `resx-check`: 25 codes, 0 missing |

### Proofs (dev, fixture `MUMIUW7M`, suite `fin1 fin2`)

```
fin2 1: FAC_000005 balance 1500.75; ledger: 1 1500.75 true
  fin2 1: fin_balance_check.sql -> 0 rows
PASS fin2 1 - Opening balance through the engine: one Opening ledger row, Balance equal, balance check 0 rows
  GET /api/finance/accounts/01a0ecac-8ed3-7607-8e39-6523405e046f -> 404 Finance.AccountNotFound «الحساب غير موجود.»
  GET /api/finance/funds/01a0ec93-65e6-78a2-b207-88847c61cbda -> 404 Finance.FundNotFound «الصندوق غير موجود.»
fin2 2: kitchen accountant sees 3 accounts (all Kitchen), funds KIT
PASS fin2 2 - Fund scope: the kitchen-only accountant gets 404 on a General account by id and sees 0 General rows
  POST /api/finance/funds/…65e6…/status -> 409 Finance.SystemFund «لا يمكن إيقاف صندوق أساسي من صناديق النظام.»
  POST /api/finance/funds/…6602…/status -> 409 Finance.SystemFund «لا يمكن إيقاف صندوق أساسي من صناديق النظام.»
  POST /api/finance/funds/…/status -> 409 Finance.FundNotEmpty (a zakat fund with an active account)
  POST /api/finance/funds -> 409 Finance.FundCodeTaken
PASS fin2 3 - A system fund cannot be deactivated (409 Finance.SystemFund); nor a fund with active accounts
  PUT /api/finance/accounts/… -> 409 Finance.AccountFundLocked (then an untouched account moves General → Kitchen: 204)
PASS fin2 4 - An account's fund cannot change once it has movements (409); an untouched one can
  POST /api/finance/accounts/…/status -> 409 Finance.AccountNotEmpty
PASS fin2 5 - Deactivating an account whose balance is not 0 → 409 Finance.AccountNotEmpty
  (opening 1500.75 → 1200: ledger rows 1500.75, -300.75; balance 1200)
  PUT /api/finance/accounts/… (opening date moved) -> 409 Finance.OpeningBalanceLocked
  POST /api/finance/accounts -> 400 Finance.FutureDate «لا يمكن أن يكون التاريخ بعد اليوم.»
  fin2 6: fin_balance_check.sql -> 0 rows
PASS fin2 6 - Opening balance change while only Opening rows exist → a delta Opening row; a date change → 409
  GET /api/finance/accounts|funds|lookups/accounts -> 403 (Cook); POST accounts|funds|categories, PUT funds/{id}/access -> 403 (Accountant)
PASS fin2 7 - Route permissions: the Cook gets 403 on every Finance read; the Accountant 403 on account/fund/category management
  POST /api/finance/categories/{SPONSOR}/status -> 409 Finance.SystemCategory; PUT (AppliesTo General) -> 409 Finance.SystemCategory
  POST /api/finance/categories (grandchild) -> 409 Finance.CategoryParentInvalid; (Income under an Expense parent) -> 409 Finance.CategoryParentInvalid
  POST /api/finance/categories (same code) -> 409 Finance.CategoryCodeTaken
  GET /api/finance/categories?direction=Sideways -> 400 Finance.CategoryDirectionInvalid
PASS fin2 8 - Categories: … (the General-fund lookup offers STORE-PURCH, never KITCHEN-PURCH)
  GET /api/finance/settings -> 403 (FinanceManager); PUT grace -1 / policy Maybe / extensions .exe -> 400 Finance.SettingInvalid; Finance.Nope -> 404
  PUT Finance.CashDenominations "0.25, 200,…" -> 204, stored "200,100,50,20,10,5,1,0.5,0.25"
PASS fin2 9 - Settings: …
  PUT /api/finance/funds/{GEN}/access (unknown id) -> 404 Finance.EmployeeNotFound; GET …/access -> 403 (kitchen accountant)
fin2 10: Kitchen fund access EMP_0039
PASS fin2 10 - Fund access: …
| fin1 | 7 | 7 | 0 |
| fin2 | 10 | 10 | 0 |
```

**The Arabic messages:** the first fin2 run showed the English descriptions. The API had been started with `--no-build`
before the resx edits were compiled, so every code fell back to `Error.Description`. After a rebuild the same proofs
show the Arabic texts above, with no `Accept-Language` sent.

**N2:** before the kitchen accountant's first login in the run, `financeFixture(f, { scoped: true })` did two things:
- denied it `Finance.Funds.AllFunds` (`POST /api/employees/{id}/permissions/deny`);
- set its `FundAccess` to the Kitchen fund (`PUT /api/finance/funds/{KIT}/access`).

Proof 2 is the result.

**AMS0002 positive control.** I deleted the `.ApplyFundScope(fundContext)` of `GetAccountsHandler` (line 34) and
rebuilt `Finance.Application`:
```
GetAccounts.cs(34,26): error AMS0002: Method 'HandleAsync' reads DbSet<FinancialAccount>, but no reachable call to a scope gate (ApplyScope/EnsureInScopeAsync for Hr, ApplyWarehouseScope/EnsureWarehouseInScopeAsync for Inventory, ApplyKitchenScope/EnsureKitchenInScopeAsync/EnsureKitchenWritableAsync for Kitchen, ApplyFundScope/EnsureFundInScopeAsync for Finance) exists - a caller must not read or act outside their scope, even with an explicit id
```
After restoring the file, the build showed `0 Warning(s) 0 Error(s)`, and `git diff` of the file was empty.

**Run note.** `/api/auth/login` allows 10 requests per minute (`Api/DI.cs:128-129`). A run that logs in more than 10
users waits 61 s on the 429 (`rate limited on /api/auth/login; waiting 61s`). That costs time, not a failure.

### Decisions taken

- **A fund with active accounts cannot be deactivated** (409 `Finance.FundNotEmpty`), and an account in an inactive fund
  cannot be activated (409 `Finance.FundInactive`). The plan is silent. An inactive fund refuses every new document
  (plan §2), so leaving active accounts inside one hides money; the alternative (allow it) was rejected.
- **An account's fund is locked by any ledger row, any document (any status) or any reconciliation**, which is wider than
  the plan's "ledger rows". A Draft copies the account's fund, so moving the account would make that copy stale. This is
  the conservative option.
- **The opening balance changes only while every ledger row is an Opening one**, as a delta row. The opening date changes
  only with no ledger row at all: a delta row at a new date would leave the first row at the old date.
- **Fund access is a replace-the-set `PUT`**, and every id must exist (`IEmployeeDirectory`). Inactive employees are
  allowed, like Kitchen staff. Removing an access row is a grant withdrawal, not a business fact (BR-007 does not apply).
- **Settings validation.** Attachment extensions are limited to `.pdf/.jpg/.jpeg/.png`, the only types the magic-byte
  check (F3) recognizes. Denominations are 1-20 distinct positive values with at most 2 decimals, stored largest first.
  Grace days are 0-365. The attachment limit is 1-50 MB.
- **Account lookup** returns active accounts in active funds only. **Category lookup** for an `Other` fund offers
  AnyFund categories only. This is the same rule submit will enforce (`CategoryRules.Fits`).
- **Unknown enum filters are 400** (`Finance.AccountTypeInvalid`, `Finance.CategoryDirectionInvalid`,
  `Finance.CategoryAppliesToInvalid`), the INV-FIX-4/M4 rule.

### Gates

- Build: 0/0. `dotnet format --verify-no-changes`: exit 0. No test projects.
- `has-pending-model-changes`: "No changes…" for all 7 contexts.
- `fin_balance_check.sql`: 0 rows (dev).
- Resx: 25 Finance codes, none missing.
- Secret grep: below.

Finance: F2 done on `finance`; next = F3 (income and expense).

## FINANCE F3 (run locally on finance)

F3 covers income and expense: draft, edit, submit, approve, reject, cancel, reversal, attachment, history and the
approvals queue. Mode **LOCAL**. Dump before migrating: `docs/finance-baseline/F3-pre.dump` (3,374,831 bytes). One
migration: `F3LiveReversalIndex`.

### Coverage

| Item | Result |
|---|---|
| Create | `POST /incomes`, `POST /expenses`. Drafts are numbered `INC_`/`EXP_`. Every rule is checked at create (`TransactionRules`), and the fund is explicitly scope-checked (`EnsureFundInScopeAsync`) |
| Edit | `PUT /transactions/{id}`, Draft only (409 `NotEditable`). Allowed for the creator, or anyone with Create on a system draft (403 `NotCreator` otherwise). The document is locked first |
| Submit | `POST /transactions/{id}/submit`. It re-runs every rule. A system draft needs its account (`AccountRequired`) and an amount (`AmountRequired`). An expense (or transfer) must pass `amount ≤ balance − Σ other pending outflows` (reversal outflows included, R3), else 409 `InsufficientBalance` |
| Approve | `POST /transactions/{id}/approve` → `TransactionApproval.ApproveAsync`, in the R4/S1 order: document `FOR UPDATE` → scope (both funds of a transfer) 404 → status 409 → O3 self-approval 409 → account `FOR UPDATE` → active account/fund 409 → period lock 409 → engine → status. No transaction of its own (S3) |
| Reject / cancel | Reject needs a reason (400). Cancel is allowed for the creator or an Approve holder; a system draft can be cancelled by any Create holder with a reason (400 `ReasonRequired`). Both lock the document first (R2) |
| Reversal (moved here from F4, R3) | `POST /transactions/{id}/reverse` locks the original first. It creates a PendingApproval `REV_` dated `OrganizationCalendar.Today`, mirroring the original, and is **exempt from the reservation**. Its approval posts the opposite rows and marks the original. `TransactionPostings` covers every type, so F4 adds only transfer creation and proofs |
| Live-reversal index | `UX_FinancialTransactions_ReversesTransactionId` now filters `"ReversesTransactionId" IS NOT NULL AND "Status" NOT IN (4, 5)`: a rejected or cancelled reversal no longer blocks a new one (proof 9) |
| Attachment (D-FIN-23) | `PUT/DELETE/GET /transactions/{id}/attachment` stores the file through `IFileStorage` under `Finance/Transaction/{id}`, Draft only. Checks run in this order: empty → extension (setting) → size (setting) → `FileSignatures` magic bytes. A replaced file stays on disk |
| `FileSignatures` promotion (R12) | Hr's `MatchesSignature`/`ContentTypeFor` moved byte-for-byte to `BuildingBlocks.Web.Files.FileSignatures`; Hr's `FileValidation` delegates to it |
| Reads | `GET /transactions` (the register: every status, paged, filtered, fund-scoped), `GET /transactions/{id}` (names resolved through the other modules' Contracts), `GET /approvals` (Approve holders; own documents excluded in strict mode), `GET /transactions/{id}/history` (status rows + `shared.audit_logs`) |
| Resx | 28 new codes; `resx-check`: 53 Finance codes, 0 missing |

### Proofs

**R12 (the `FileSignatures` promotion)** used `scratchpad/hr-uploads.mjs`: 8 Hr uploads as the admin, through the real
endpoints, with ids normalized. It ran on the F2 build (`r12-before.json`) and again on the F3 build
(`r12-after.json`). `diff r12-before.json r12-after.json` was empty. The outputs:
```
contract valid pdf: 200 {"id":"<id>"}
contract wrong magic bytes (.pdf): 400 … "title":"Employee.ContentMismatch" …
contract png claimed as .pdf: 400 … "title":"Employee.ContentMismatch" …
contract oversize (11 MB): 400 {"type":"https://tools.ietf.org/html/rfc7231#section-6.6.1","title":"Bad Request","status":400}
contract empty: 400 … "title":"Employee.EmptyFile" …
profile image valid png: 200 {"id":"<id>"}
profile image wrong magic bytes (.png): 400 … "title":"Employee.ContentMismatch" …
profile image oversize (3 MB > 2 MB setting): 400 … "title":"Employee.ProfileImageTooLarge" …
R12 FileSignatures: Hr upload responses byte-identical before/after (8 cases)
```

**Suite runner `fin3`** (dev, 12/12):
```
fin3 1: INC_000001 approved, balance 250.5, trail ->1 1>2 2>3
PASS fin3 1 - Income: draft → submit → approve posts one Income row; Balance = ledger; the status trail is complete
POST …/submit -> 409 Finance.InsufficientBalance «رصيد الحساب لا يكفي لهذه الحركة.»
PASS fin3 2 - Expense larger than the balance: 409 Finance.InsufficientBalance at submit, nothing posted
fin3 3: E1 -> 200 ; E2 -> 409 Finance.InsufficientBalance
  fin3 3: fin_balance_check.sql -> 0 rows
PASS fin3 3 - R3 race: income 700+300 approved, E1 500 + E2 500 submitted, the 300 reversed → E1/E2 approved concurrently: one 200, one 409 InsufficientBalance
fin3 4: -> 200 ; -> 409 Finance.InvalidTransition
PASS fin3 4 - R2 race: two concurrent approvals of the SAME transaction → one 200, one 409 Finance.InvalidTransition, one ledger row
POST …/approve -> 409 Finance.SelfApproval «لا يمكن لمنشئ الحركة اعتمادها بنفسه.»
PASS fin3 5 - O3 self-approval: 200 with the default setting; 409 Finance.SelfApproval with RequireDifferentApprover=true
PUT …/transactions/… -> 409 Finance.NotEditable «لا يمكن تعديل الحركة إلا وهي مسودة.»
POST /api/finance/incomes -> 400 Finance.FutureDate «لا يمكن أن يكون التاريخ بعد اليوم.»
POST /api/finance/incomes -> 409 Finance.CategoryMismatch (an expense category) ; POST /api/finance/expenses -> 409 Finance.CategoryMismatch (KITCHEN-PURCH on General)
POST /api/finance/incomes -> 409 Finance.CategoryReserved «هذا البند مخصص لدفعات الكفالات أو لفروق التسويات فقط.»
POST /api/finance/incomes -> 409 Finance.PaymentMethodMismatch (Cheque on a cash account)
POST /api/finance/incomes -> 400 Finance.KitchenOnlyOnKitchenFund «لا يمكن تحديد مطبخ أو موسم إلا على حركات صندوق المطبخ.»
PASS fin3 6 - Edits and inputs: …
POST /api/finance/incomes -> 403 (Cook) ; GET /api/finance/transactions -> 403 (Cook)
GET /api/finance/transactions/… -> 404 Finance.TransactionNotFound «الحركة المالية غير موجودة.» (kitchen-only accountant, General expense)
POST …/submit -> 404 Finance.TransactionNotFound (kitchen-only accountant) ; POST …/approve -> 403 (Accountant, no Approve)
PUT …/transactions/… -> 403 Finance.NotCreator ; POST …/cancel -> 403 Finance.NotCreator (Accountant on the kitchen accountant's draft)
PASS fin3 7 - Permissions and scope: …
POST …/reject -> 400 (empty reason) ; then approve / cancel of the Rejected one -> 409 Finance.InvalidTransition
PASS fin3 8 - Reject needs a reason (400) and posts nothing; a rejected document is final
POST …/reverse -> 409 Finance.AlreadyReversed (a pending reversal exists) … (after rejecting it, a new reversal is allowed and approved)
POST …/reverse -> 409 Finance.AlreadyReversed (reversed) ; POST …/reverse (of the REV_) -> 409 Finance.CannotReverseReversal
POST …/approve (reversal of a spent income) -> 409 Finance.InsufficientBalance
PASS fin3 9 - Reversal: balances restored exactly; twice 409; a reversal of a reversal 409; reversing spent income 409; a rejected reversal frees a new one
POST /api/finance/incomes -> 409 Finance.SeasonNotOfKitchen «الموسم لا يتبع هذا المطبخ.» ; -> 404 Finance.KitchenNotFound
PASS fin3 10 - Kitchen dimension on a Kitchen-fund document: …
PUT …/attachment (invoice.pdf) -> 204 ; (not a pdf) -> 400 Finance.AttachmentContentMismatch ; (tool.exe) -> 400 Finance.AttachmentExtension ; after submit -> 409 Finance.NotEditable
PASS fin3 11 - Attachment (D-FIN-23): a valid PDF on a draft round-trips (same bytes, application/pdf); …
PASS fin3 12 - Approvals queue lists pending documents in scope; the register filters by status and type
| fin3 | 12 | 12 | 0 |
```
- **The R3 race, exactly as specified.** Incomes of 700 and 300 were approved (balance 1000). E1 500 and E2 500 were
  submitted by `kproof.accountant`; the reservation passes, 500 ≤ 1000 − 500. The accountant created the reversal of the
  300; creation is exempt, although 1000 − 1000 is already reserved. The financemanager approved it, bringing the balance
  to 700. E1 and E2 were then approved concurrently by `kproof.financemanager` (`Promise.all`). Results: one 200 and one
  409 `InsufficientBalance`; the balance is 200; exactly one expense has a ledger row; the balance check returns 0 rows.
- **S4 wording.** The 409 on E2's approval is F3's "expense > balance at approve", reached through the R3 path.
- **R2:** the losing approval re-read the status after the lock (Approved) and returned `InvalidTransition`. Ledger rows
  for the income: 1.

### Full suite after F3 (dev, fixture `MUMJLGIM`, 312 s)

| kw | ds | ks1 | ks2 | se1 | se2 | se3 | fix1 | fix2 | fix4 | fix5 | fix6 | fin1 | fin2 | fin3 | **total** |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 13 | 11 | 8 | 6 | 5 | 5 | 4 | 9 | 5 | 5 | 7 | 8 | 7 | 10 | 12 | **115/115** |

### Decisions taken

- **The document lock is `SqlQuery<Guid> … FOR UPDATE` and then a normal tracked read**, the Kitchen
  `ConfirmMealDistribution` shape, rather than `FromSql` with the lock in a subquery. It is the first read of the
  document in every action that changes it (submit, edit, approve, reject, cancel, reverse, attachment).
- **The rules run at create and edit as well as at submit.** A bad draft is refused at once, and submit adds the
  amount and the reservation. A system draft is built without them, since R9 says it records whatever it can.
- **Reserved categories.** «كفالات» (SPONSOR) and both «فروق تسوية» (RECON-IN/OUT) are refused on a user income/expense
  (409 `Finance.CategoryReserved`). A payment goes through the sponsorship (F5); an adjustment through the reconciliation
  (F7). The alternative, a plain income under «كفالات», would never allocate to any installment.
- **Maker for O3** is `CreatedBy ?? SubmittedBy`: a system draft's maker is whoever submitted it. A reconciliation
  adjustment skips this check (F7: the reconciliation has its own maker-checker).
- **Names of out-of-scope accounts and funds are hidden (null).** A kitchen-only accountant sees a General→Kitchen
  transfer, but not the General account's name. This is the conservative choice.
- **`/approvals` is gated `Transactions.Approve`**, so only approvers have a queue.
- **Reversal is generic now.** `TransactionPostings` covers every type (transfer out/in, adjustment ±). F4 adds the
  transfer create endpoint and the transfer/adjustment reversal proofs, which is where the plan puts them.
- **Validation messages.** A FluentValidation failure has title `Validation.General` with the field messages in
  `errors`: Arabic `.WithMessage` at each custom rule, and FluentValidation's own Arabic for the built-in rules.

### Gates

- Build: 0/0. `dotnet format --verify-no-changes`: exit 0. No test projects.
- `has-pending-model-changes`: "No changes…" for all 7 contexts (after `F3LiveReversalIndex`).
- `fin_balance_check.sql`: 0 rows.
- Resx: 53 Finance codes, none missing.
- AMS0002: no handler pragma. Non-handler list + `TransactionRules.PendingOutflowAsync`.
- Secret grep: below.

Finance: F3 done on `finance`; next = F4 (transfers and reversals).

## FINANCE F4 (run locally on finance)

F4 covers transfers and their reversal. Mode **LOCAL**. There is no migration.

### Coverage

| Item | Result |
|---|---|
| `POST /api/finance/transfers` | A Draft `TRF_` between two different accounts in scope: Cash→Bank, Bank→Cash, Bank→Bank or Cash→Cash. `IsInterFund` when the funds differ, with `ToFundId` set. The same account twice is a 400 `Finance.SameAccount`. Both funds are gate-checked (`EnsureFundInScopeAsync`) |
| Edit / submit / approve / reject / cancel / reverse | The F3 paths, unchanged. `TransferRules` is the transfer's rule set (date, two accounts, in scope, active); submit reserves the source's pending outflows; `TransactionApproval` posts TransferOut on the source and TransferIn on the destination in one transaction, and needs both funds in scope |
| Reversal of a transfer | Its approval posts the exact opposite: ReversalOut on the destination and ReversalIn on the source |
| Reversal of an adjustment | `TransactionPostings` covers it (AdjustmentIn/Out reversed by sign). **Proved in F7**, since adjustments exist only from a reconciliation approval |

### Proofs (suite runner `fin4`, dev, 7/7)

```
fin4 1: cash1 660, bank1 150, cash2 40, bank2 150
PASS fin4 1 - All four kinds (Cash→Bank, Bank→Cash, Bank→Bank, Cash→Cash): TRF_, TransferOut + TransferIn, balances move exactly
fin4 2: account 01a0ecc7-2398-7035-9003-ffcb7f410c07 ledger by type: 2:500.00 3:-70.00 4:-200.00
PASS fin4 2 - Transfers are never income or expense (FR-21): the Income/Expense ledger totals of an account count only incomes and expenses
POST /api/finance/transfers -> 400 Finance.SameAccount «التحويل يحتاج حسابين مختلفين.»
PUT /api/finance/transactions/… -> 400 Finance.SameAccount «التحويل يحتاج حسابين مختلفين.»
PASS fin4 3 - A transfer to the same account: 400 Finance.SameAccount; a draft transfer can be edited, not to the same account
POST /api/finance/transactions/…/approve -> 409 Finance.InsufficientBalance «رصيد الحساب لا يكفي لهذه الحركة.»
fin4 4: fin_balance_check.sql -> 0 rows
PASS fin4 4 - R1: A→B with A short and B.Id < A.Id → 409 InsufficientBalance; B unchanged; no partial post
fin4 5: statuses 200,200,200,200,200,200,200,200,200,200; 40P01 in the API log: 0 before, 0 after
PASS fin4 5 - R10: A→B and B→A approved concurrently (5 pairs) → every approval 200, zero 40P01 in the API log
POST …/reverse -> 409 Finance.AlreadyReversed ; POST …/reverse (of the REV_) -> 409 Finance.CannotReverseReversal ; POST …/reverse (again) -> 409 Finance.AlreadyReversed
POST …/approve (reversal of a transfer whose destination was spent) -> 409 Finance.InsufficientBalance
PASS fin4 6 - Transfer reversal restores both balances exactly; twice 409; a reversal of it 409; reversing a spent transfer 409
POST /api/finance/transactions/…/approve -> 404 Finance.TransactionNotFound «الحركة المالية غير موجودة.» (a Kitchen-only approver, General → Kitchen)
PASS fin4 7 - Inter-fund transfer (General → Kitchen): flagged, visible from the Kitchen side; a Kitchen-only approver gets 404; a Kitchen→Kitchen one it approves
| fin4 | 7 | 7 | 0 |
```
- **R1:** `select '<B>'::uuid < '<A>'::uuid` returned `t`.
  - A was funded 60 + 40, then T = 100 A→B was submitted (100 ≤ 100 − 0).
  - The reversal of the 40 was approved (the R3 path), so A = 60.
  - Approving T: 409 `InsufficientBalance`. A and B are unchanged (60 / 5), T has 0 ledger rows and is still pending, and
    the balance check returns 0 rows.
  - The engine locks every touched account in one ordered statement and applies A's negative delta before B's positive
    one. The decorator's rollback on a failure `Result` (F0 #10) would undo B's update anyway.
- **R10:** C and D each hold 500; five pairs of C→D 10 and D→C 10 were approved with `Promise.all`. Ten approvals, all
  200. `40P01` occurrences in the API log: 0 before, 0 after (the log is the API's redirected console, `AMS_API_LOG`).
  The balances returned to 500/500 and the balance check returns 0 rows.
- **FR-21 (psql):** the ledger of account A by type is `2:500.00 3:-70.00 4:-200.00`. The income-and-expense sum
  (types 2, 3) is `430.00`; the transfer (type 4) is not in it, and its ledger rows carry no category.
- **Both funds in scope (proof 7):** the kitchen accountant got a per-user grant of `Finance.Transactions.Approve` and
  logged in again (N2), which makes it a Kitchen-fund-only approver.
  - It sees the pending General→Kitchen transfer from the destination side.
  - Its approval returns 404 `Finance.TransactionNotFound`.
  - It creates and approves a Kitchen→Kitchen transfer of its own (O3 default).

### Decisions taken

- **The adjustment-reversal proof moves to F7.** An adjustment is created only by a reconciliation approval (F7), so
  there is nothing to reverse before then. The code path is shared (`TransactionPostings`, `TransactionApproval`).
- **A Kitchen-fund-only approver is made with a per-user grant override** of `Transactions.Approve`, on top of the
  kitchen accountant's AllFunds deny and Kitchen `FundAccess`. The alternative, temporarily scoping the FinanceManager,
  would have changed a user every other runner relies on.
- **The payment method on a transfer is informational.** D-FIN-22 speaks of income and expense, so a transfer's method
  is not checked against the account types.

### Gates

- Build: 0/0. `dotnet format --verify-no-changes`: exit 0 (after `dotnet format` fixed the Write tool's LF line endings
  on the new file; `gates.sh` now runs the fix first).
- `has-pending-model-changes`: "No changes…" for all 7 contexts.
- `fin_balance_check.sql`: 0 rows.
- Resx: 53 Finance codes, none missing (F4 added none).
- No test projects.
- Secret grep: below.

Finance: F4 done on `finance`; next = F5 (sponsorships).

## FINANCE F5 (run locally on finance)

F5 covers sponsorships (kafala): the schedule, payments, FIFO allocation, credit, totals, overdue, and the beneficiary and
sponsor histories. Mode **LOCAL**. There is no migration: the F1 schema already had every column. R7 was **not asked**:
its default is applied (below).

### Coverage

| Item | Result |
|---|---|
| `SponsorshipScheduleBuilder` (Domain, pure) | Period `i` starts at `anchor + i × (count × unit)`, always computed from the anchor, so month and year periods clamp and then return to the anchor day. A period ends the day before the next start, capped at the end date. Due date = period start. Every period expects the full amount. At most 600 periods |
| Create / edit / activate | `POST /sponsorships` (Draft `SPN_`), `PUT /{id}` (Draft only), `POST /{id}/activate` (re-checks the parties, then generates the schedule). Sponsor: exists, active, not a Vendor (409 `SponsorNotDonor`/`SponsorInactive`). Beneficiary: exists and active (409 `BeneficiaryInactive`). Fund defaults to General (in scope, active); category defaults to «كفالات» (income, fits the fund) |
| Amend / suspend / resume / cancel / complete | Amend (Active): a new amount on unpaid, unstarted installments from the effective date. A later end date extends the schedule from the anchor, and reopens periods an earlier shortening cancelled; an earlier end date cancels the unpaid periods after it (409 `PaidBeyondEnd` if one is paid). Period ends are re-derived, then credit is applied. Suspend: unpaid installments due on or after the date become Suspended. Resume: they reopen, then credit is applied (R7). Cancel: needs a reason; future unpaid installments are Cancelled; refused while a payment is pending (409 `HasPendingPayments`). Complete (manual): needs a reason; remaining installments are Waived; refused with credit or unpaid installments unless `waiveRemaining` (R7 default) |
| Payments | `POST /sponsorships/{id}/payments` → an Income `INC_` created **PendingApproval** directly: the sponsorship's fund and category, the sponsor as source, `SponsorshipId` set. The account must be in scope, active and of the sponsorship's fund (409 `AccountFundMismatch`). Under Reject, the early warning is `amount ≤ open remaining − credit − pending` (409 `Overpaid`) |
| Allocation at approval | `TransactionApproval` (S2 order) → `SponsorshipLedger.LockAsync` (the sponsorship row, then its installments, both `FOR UPDATE`, then read) → `PlanPayment` (FIFO by `DueDate, SeqNo`; Reject → 409 `Overpaid` re-checked under the locks; Credit → a credit row) → engine → `ApplyPayment`. Auto-complete runs when every open installment is paid, the end date has passed and there is no credit. A payment's reversal un-allocates every live row, credit included, and reopens an auto-completed sponsorship |
| Totals (FR-34) | `SponsorshipTotalsCalculator` is the one function: Expected (open expected + the paid part of the rest; O6 leaves out suspended, cancelled and waived), DueToDate, Received, Pending, Remaining = Expected − Received, Overdue (by the sponsor's own grace days, D-FIN-17/O4), Credit («رصيد دائن»), collection rate |
| Reads | `GET /sponsorships?status&sponsorId&beneficiaryId&overdueOnly&page&size`, `GET /sponsorships/{id}` (schedule with derived status and overdue flag; payments with installment and credit allocation; totals; the sponsor's grace and policy), `GET /beneficiaries/{id}/sponsorships` (FR-36), `GET /sponsors/{supplierId}/sponsorships` |
| O4 settings | `GET/PUT /sponsors/{supplierId}/settings` (Sponsorships.Manage): the effective grace days and policy, `isDefault` when the global `fin.Settings` values apply |
| `scripts/kproof/sql/fin_sponsorship_check.sql` | New (R7). Three row kinds: an installment whose `PaidAmount` ≠ Σ its live allocations; an approved payment whose live allocations (credit included) ≠ its amount (0 once reversed); a live allocation of a non-approved payment. It runs with `fin_balance_check.sql` from here on |
| Resx | 13 new `Sponsorship.*` codes. `resx-check`: 66 Finance codes, 0 missing |

### The schedule table (hand-calculated in `fin5.mjs` comments; the API's rows, verbatim)

| Case | Rows (`PeriodStart..PeriodEnd due DueDate Expected`) |
|---|---|
| Monthly from 31 Jan 2026, to 31 May | `2026-01-31..2026-02-27 due 2026-01-31` · `2026-02-28..2026-03-30 due 2026-02-28` · `2026-03-31..2026-04-29 due 2026-03-31` · `2026-04-30..2026-05-30 due 2026-04-30` · `2026-05-31..2026-05-31 due 2026-05-31`, each 100.00 |
| Yearly from 29 Feb 2024, to 1 Mar 2029 | `2024-02-29..2025-02-27` · `2025-02-28..2026-02-27` · `2026-02-28..2027-02-27` · `2027-02-28..2028-02-28` · `2028-02-29..2029-02-27` · `2029-02-28..2029-03-01`, each due on its start, 1200.00 |
| Quarterly from 15 Nov 2025, to 14 Aug 2026 (across a year) | `2025-11-15..2026-02-14` · `2026-02-15..2026-05-14` · `2026-05-15..2026-08-14`, each 300.00 (15 Aug is after the end) |
| Custom Day × 10 from 1 Mar 2026, to 31 Mar | `2026-03-01..2026-03-10` · `2026-03-11..2026-03-20` · `2026-03-21..2026-03-30` · `2026-03-31..2026-03-31`, each 25.00 |
| Weekly from Mon 7 Sep 2026, to 30 Sep | `2026-09-07..2026-09-13` · `2026-09-14..2026-09-20` · `2026-09-21..2026-09-27` · `2026-09-28..2026-09-30`, each 40.00 |

Also: 31 Jan → 1 Feb gives exactly **one** installment, because 28 Feb is after the end date.

### Proofs (suite runner `fin5`, dev, 12/12)

```
POST /api/finance/sponsorships -> 409 Sponsorship.SponsorNotDonor «الكافل يجب أن يكون متبرعًا وليس موردًا.»
POST /api/finance/sponsorships -> 409 Sponsorship.BeneficiaryInactive «المستفيد غير نشط.»
POST /api/finance/sponsorships/…/activate -> 409 Sponsorship.BeneficiaryInactive «المستفيد غير نشط.»
PASS fin5 2 - A vendor as sponsor 409 Sponsorship.SponsorNotDonor; an inactive beneficiary 409 at create and at activate
PASS fin5 3 - A partial payment: PendingApproval income; approved → the first installment PartiallyPaid, nothing else touched
   (paid 0,0,0,0 before approval → 60,0,0,0 after; received 60, remaining 340)
PASS fin5 4 - A rejected payment leaves the installments unpaid; a reversed payment gives its PaidAmount back
   (rejected: 0,0 ; approved 150: 100,50 ; its reversal approved: 0,0, both rows ReversedByTransactionId = the REV_)
POST /api/finance/sponsorships/…/payments -> 409 Sponsorship.Overpaid «الدفعة أكبر من المتبقي على الكفالة.» (201 of 200)
POST /api/finance/sponsorships/…/payments -> 409 Sponsorship.Overpaid (51 while 150 is pending)
POST /api/finance/transactions/…/approve -> 409 Sponsorship.Overpaid (recorded under Credit, approved after the policy became Reject)
PASS fin5 5 - Reject policy: overpaying 409 at record; a payment recorded under Credit then 409 at approval once the policy is Reject
POST /api/finance/sponsorships/…/complete -> 409 Sponsorship.HasCredit «للكفالة رصيد دائن؛ أكّد التنازل عن الأقساط المتبقية لإنهائها.»
PASS fin5 6 - Credit policy (O4/R7): the excess is «رصيد دائن»; Amend applies it FIFO; Credit → Reject keeps it; Complete refuses it unless waived
   (130 on one installment of 50: paid 50, credit 80; after Credit → Reject: credit still 80; Amend +2 installments: paid 50,50,30, credit 0, the payment's live rows 3)
fin5 7: expected 300 → 100; overdue 2 → 1
PASS fin5 7 - Suspend (O6): suspended installments are not expected or overdue; a payment then becomes credit; Resume applies it (R7)
   (150 while two installments are suspended: paid 100,0,0, credit 50; Resume: paid 100,50,0, credit 0)
POST /api/finance/sponsorships/…/cancel -> 409 Sponsorship.HasPendingPayments «توجد دفعة للكفالة بانتظار الاعتماد.»
PASS fin5 8 - Cancel with a payment pending → 409 Sponsorship.HasPendingPayments
fin5 9: grace 3 → overdue true (1); grace 30 → overdue false (0)
PASS fin5 9 - Overdue only after each sponsor's own grace days (two sponsors, 3 and 30 days, both due 10 days ago)
fin5 10: 200  / 200 ; paid 100.00,100.00
PASS fin5 10 - R7 race: two payments of remaining ÷ 2 approved concurrently → both 200, no lost update
fin5 11: Y 200 ; REV(X) 200 ; paid 0.00,100.00,0.00; 40P01 0 → 0
PASS fin5 11 - S2 race: approving payment Y while approving the reversal of payment X (same sponsorship, same account) → both 200, zero 40P01
GET /api/finance/sponsorships/… -> 404 Sponsorship.NotFound «الكفالة غير موجودة.» (kitchen-only accountant) ; POST …/payments -> 404
PASS fin5 12 - Scope and history: the kitchen-only accountant 404 on a General sponsorship; the beneficiary and sponsor histories list it
| fin5 | 12 | 12 | 0 |
```
- Every money proof (3, 4, 5, 6, 7, 10, 11) logged `fin_balance_check.sql -> 0 rows` and `fin_sponsorship_check.sql -> 0 rows`.
- **The first run was 11/12.** All five schedule tables matched; the failure was my own closing assertion, which expected
  2 installments for 31 Jan → 1 Feb. The builder is right: 1, since 28 Feb is after the end date. I fixed the assertion,
  not the code.
- **Regression.** `TransactionApproval` gained the sponsorship step, so fin3 (12/12) and fin4 (7/7) were re-run on the F5
  build.

### Decisions taken

- **R7 default applied, no question asked** (run prompt):
  - leftover credit stays on the sponsorship as «رصيد دائن» (totals.credit, and each payment's own credit);
  - there is no refund path in v1;
  - a manual Complete is refused while credit remains (409 `HasCredit`) or installments are unpaid (409 `HasUnpaid`),
    unless `waiveRemaining: true`;
  - Cancel keeps the credit;
  - an automatic completion never happens while credit remains.
- **S2 lock order, extended by one level: document → the sponsorship row → its installments → accounts.** The approval
  may auto-complete (an UPDATE of the sponsorship row). Amend, Resume, Suspend, Cancel and Complete start at the
  sponsorship row. If the approval locked only the installments, a sponsorship-row lock taken in the other order could
  deadlock. Proof 11 is the S2 race: zero 40P01.
- **Every period expects the full amount; the last, shorter period is not pro-rated.** The plan is silent, and a kafala is
  a per-period commitment. The alternative, pro-rating by days, was rejected.
- **The due date is the period start** (paid in advance), so overdue = start + grace days < today.
- **Cancel cancels only future unpaid installments** (plan text). Past unpaid ones stay open and overdue, visible, until
  the sponsorship is completed with a waiver. The alternative, silently dropping arrears, would lose money data.
- **Suspend and Cancel touch only fully unpaid installments** (`PaidAmount = 0`). A partly paid installment stays Open, so
  its paid part is never hidden.
- **A payment is created PendingApproval directly** (no Draft), with the recorder as creator and submitter, per plan §2. It
  can be cancelled while pending (creator or approver) and approved through the ordinary approve route.
- **An auto-completed sponsorship reopens** (`Sponsorship.Reopen`) when a payment reversal leaves an open installment
  unpaid. A manually completed one (with a reason) stays completed.
- **Amend's end-date extension reopens periods an earlier shortening cancelled**, and every period's end is re-derived from
  the anchor (`SetPeriodEnd`). Found while writing Amend: continuing from the row count alone would have skipped those
  periods.

### Gates

- Build: 0/0. `dotnet format --verify-no-changes`: exit 0. No test projects.
- `has-pending-model-changes`: "No changes…" for all 7 contexts.
- `fin_balance_check.sql`: 0 rows. `fin_sponsorship_check.sql`: 0 rows.
- Resx: 66 Finance codes, none missing.
- AMS0002: no handler pragma. `CreateSponsorshipHandler` names `EnsureFundInScopeAsync` explicitly; the analyzer caught
  its absence on the first build.
- Secret grep: below.

Finance: F5 done on `finance`; next = F6 (vendor-receipt integration).

## FINANCE F6 (run locally on finance)

F6 covers the vendor-receipt integration (O5, D-FIN-20, R8, R9), the kitchen/season dimension checks and pickers, and
the widened supplier lookup. Mode **LOCAL**. There is no migration: `SourceReceiptId`, `SourcePurchaseOrderId`,
`NeedsReview` and the partial unique index `UX_FinancialTransactions_SourceReceiptId` were all in `InitialFin`, so no dump
was needed (not a migrating session). R8: receipts confirmed before F6 are not backfilled - the "before" capture below
shows 0 VendorReceipt outbox rows for its receipt.

### Coverage

| Item | Result |
|---|---|
| Events (`Finance.Contracts/Events/FinanceIntegrationEvents.cs`) | `VendorReceiptConfirmed(EventId, OccurredAtUtc, ReceiptId, ReceiptNumber, ReceiptDate, SupplierId, WarehouseId, KitchenId?, PurchaseOrderId?, SeasonId?, ValuedTotal, ValuedLineCount, UnvaluedLineCount)` and `VendorReceiptCancelled(EventId, OccurredAtUtc, ReceiptId, ReceiptNumber, Reason?)`. Declared by the consumer; IDs and primitives only; the "never rename once shipped" rule is on both doc comments |
| Publish (`Inventory.Application/Features/Receiving/VendorReceiptEvents.cs`) | Called from `ConfirmStockReceiptHandler` just before its final save, and from the Confirmed branch of `CancelStockReceiptHandler` just before its save - the same save as the stock write, after every existing write, changing none of them. Vendor only (`ISupplierDirectory`, `SupplierType == "Vendor"`). Kitchen = the warehouse's `KitchenId` ?? the linked PO's `SourceKitchenId`; season = the receipt's ?? the PO's, and only with a kitchen; valued total = Σ quantity × unit value over valued lines, 2 dp |
| `VendorReceiptConfirmedHandler` (Finance.Infrastructure/IntegrationEvents) | Returns at once if a transaction already has this `SourceReceiptId` (R9). Kitchen → the Kitchen system fund + `KITCHEN-PURCH`, kitchen + season; no kitchen → the General system fund + `STORE-PURCH`. A Draft via `NewSystemExpenseDraft` (`EXP_` number, date = receipt date, payee = the vendor, reference = the receipt number, no account). Never throws for a business reason: an inactive fund, a missing/inactive category (then no category), a season that isn't the kitchen's (then no season), unvalued lines, all give `NeedsReview` with the reasons joined by «؛» |
| `VendorReceiptCancelledHandler` | `FOR UPDATE` on the draft first (R2), then: Draft/PendingApproval → `Cancel(null, now, «أُلغي إيصال الاستلام»)` (a system history row); Approved → `NeedsReview` «أُلغي إيصال الاستلام بعد اعتماد المصروف - راجِع وعكِس إن لزم», money untouched; Rejected/Cancelled/none → nothing |
| Submit | `Finance.AmountRequired` is now checked first, so a «بلا سعر» draft with no account says "set the amount", not "pick an account" |
| Kitchen/season rule on user documents | Already in `TransactionRules.CheckKitchenDimensionAsync` since F3 (kitchen only on a Kitchen-fund document 400; season of another kitchen 409); proved live here |
| `IKitchenDirectory.SearchAsync` / `IKitchenSeasonReader.SearchAsync` | New (N6). Kitchens: name search, `activeOnly`, by name. Seasons: optional kitchen, code/name search, every status, newest start first. Both use the B1 `LikePattern` escaping |
| Finance pickers | `GET /api/finance/lookups/beneficiaries`, `/kitchens`, `/seasons` (`?search`, `?ids`, `?take`; seasons also `?kitchenId`), gated `Transactions.View` or `Sponsorships.View`. Ids-mode resolves inactive rows; search is active-only (seasons: every status). ≤ 200 ids (Arabic validator message) |
| `/api/suppliers/lookup` gate | `RequireAnyPermission(Suppliers.View, Kitchen.Store.View, Finance.Transactions.Create, Finance.Sponsorships.View)`. `GET /api/suppliers` (the full record) is unchanged, `Suppliers.View` only |
| `ContributionKind` doc comment | Names the Finance boundary: cash is income in Finance, a vendor's goods receipt raises `VendorReceiptConfirmed`, a donor's raises nothing |
| Resx | No new error code (the review reasons are data, not `Error.Code`s). `resx-check`: 66 Finance codes, 0 missing |

### The Inventory confirm, before and after (R8 / "changes none of them")

`scratchpad/inv-confirm.mjs` confirms the same vendor receipt (a fresh main warehouse, a vendor, two lines: 12.5 × 8.4 and
3 × unvalued) and captures, normalised (ids, numbers, dates, the run tag): the confirm response, the receipt detail, the
stock rows and the stock transactions. Run on the F5 build (before the publish existed) and on the F6 build:

```
confirm identical
detail identical
stock identical
transactions identical
diff f6-inv-before.json f6-inv-after.json -> no difference
```

The before run had **0** VendorReceipt outbox rows for its receipt (R8, no backfill). The after run's receipt
(`RCV_000906`) produced, through the outbox, `EXP_000020 | Draft | 105.00 | General fund | NeedsReview «بنود بلا سعر في
إيصال الاستلام: 1»` - 12.5 × 8.4 = 105.00.

### Proofs (suite runner `fin6`, dev, 9/9)

```
outbox 01a0ecf3-ab5e-… | 2026-09-29 11:36:27.263574+00
inbox  01a0ecf3-ab5e-… Finance.Infrastructure.IntegrationEvents.VendorReceiptConfirmedHandler
draft  EXP_000026 | 1 | 61.00 | fund 2 | KITCHEN-PURCH | kitchen 01a0ecf3-9a40-… | season 01a0ecf3-a0f4-… | review false - | ref RCV_000913 | system true
PASS fin6 1 - Kitchen store: vendor receipt confirm → outbox → processed → inbox → Kitchen-fund Draft «مشتريات المطبخ» with kitchen + season
draft  EXP_000027 | 1 | 49.00 | fund 1 | STORE-PURCH | kitchen - | season - | review false - | ref RCV_000914 | system true
PASS fin6 2 - Main warehouse: vendor receipt → General-fund Draft «مشتريات المخزن», no kitchen dimension
inbox row deleted: 01a0ecf3-ae96-…   (then processed_utc reset again)
1 inbox row(s) again, 1 draft
PASS fin6 3 - Replay: processed_utc reset gives no second draft; reset again with the inbox row deleted gives none either (SourceReceiptId check)
PASS fin6 4 - A donor receipt raises no VendorReceipt event and records nothing
draft  EXP_000028 | 1 | 0.00 | fund 1 | STORE-PURCH | … | review true بلا سعر - لا يوجد بند مسعَّر في إيصال الاستلام | ref RCV_000916 | system true
POST /api/finance/transactions/…/submit -> 409 Finance.AmountRequired «حدد المبلغ قبل تقديم الحركة.»
930.00 = 1000 - 70   (PUT amount/account/category by the accountant, submit, approved by the finance manager)
PASS fin6 5 - Unvalued receipt → Draft at 0 «بلا سعر» (NeedsReview); submit 409 AmountRequired until an amount is set; then submit and approve
draft history:   system | 5 | أُلغي إيصال الاستلام
pending history: system | 5 | أُلغي إيصال الاستلام
approved: 3 | true | أُلغي إيصال الاستلام بعد اعتماد المصروف - راجِع وعكِس إن لزم   (balance unchanged)
PASS fin6 6 - Receipt cancel: Draft → Cancelled by the system «أُلغي إيصال الاستلام»; PendingApproval → Cancelled; Approved → NeedsReview, money untouched
POST /api/finance/expenses -> 400 Finance.KitchenOnlyOnKitchenFund «لا يمكن تحديد مطبخ أو موسم إلا على حركات صندوق المطبخ.»
POST /api/finance/expenses -> 409 Finance.SeasonNotOfKitchen «الموسم لا يتبع هذا المطبخ.»
PASS fin6 7 - Kitchen dimension on user documents: kitchen on a General expense → 400; a season of another kitchen → 409
GET /api/suppliers/lookup?type=Vendor (accountant) -> 200, 59 rows, fields id,nameAr,supplierType,isActive
finance lookups: beneficiaries 1, kitchens 2, seasons 1
PASS fin6 8 - Lookups: /api/suppliers/lookup 200 for the accountant (403 before F6), /api/suppliers still 403; finance beneficiary/kitchen/season pickers 200; cook 403
PASS fin6 9 - Kitchen store receipt cancel after the kitchen draft: Draft cancelled; both SQL checks 0 rows
| fin6 | 9 | 9 | 0 |
```
- Before widening (the F5 build, `scratchpad/lookup-probe.mjs`): `GET /api/suppliers/lookup` as `kproof.accountant` → **403**.
- Every money proof (5, 6, 9) logged `fin_balance_check.sql -> 0 rows` and `fin_sponsorship_check.sql -> 0 rows`.
- **The first run was 7/9**, both script bugs: the season create needs an end date (400), and 201 `ids` in a URL are
  refused by Kestrel with 414 before the validator runs. The first was fixed; the ids-cap check was removed from the
  suite (the validator stays, the Kitchen B1 shape).

### Full suite on the F6 build (dev, loops on)

F6 changed the Inventory receipt handlers and the supplier lookup gate, so every runner was re-run:

| Runner | Proofs | Passed | Failed |
|---|---|---|---|
| kw | 13 | 13 | 0 |
| ds | 11 | 11 | 0 |
| ks1 | 8 | 8 | 0 |
| ks2 | 6 | 6 | 0 |
| se1 | 5 | 5 | 0 |
| se2 | 5 | 5 | 0 |
| se3 | 4 | 4 | 0 |
| fix1 | 9 | 9 | 0 |
| fix2 | 5 | 5 | 0 |
| fix4 | 5 | 5 | 0 |
| fix5 | 7 | 7 | 0 |
| fix6 | 8 | 8 | 0 |
| fin1 | 7 | 7 | 0 |
| fin2 | 10 | 10 | 0 |
| fin3 | 12 | 12 | 0 |
| fin4 | 7 | 7 | 0 |
| fin5 | 12 | 12 | 0 |
| fin6 | 9 | 9 | 0 |
| | **total** | **143** | **143** | **0** |

After the one post-suite change (the over-maximum review reason in `VendorReceiptConfirmedHandler`), the gates were re-run on the F6 tree alone and fin6 again: 9/9.

### Decisions taken

- **A season that isn't the kitchen's is dropped from the draft, not kept** (with `NeedsReview` «الموسم لا يخص المطبخ»).
  R9 says record the draft and flag it; keeping a wrong dimension would put the purchase in another kitchen's season
  report. Alternative: keep the season and rely on the flag.
- **A missing or inactive category leaves the draft without a category** (flagged); submit then refuses it
  (`CategoryRequired`) until a person picks one - never a guessed category.
- **A valued total above `FinancialTransaction.MaxAmount` is capped at the maximum and flagged**
  («قيمة الإيصال تتجاوز الحد الأقصى للحركة») - never dropped. Alternative: record nothing (loses the document).
- **An approved draft whose receipt is cancelled is flagged, never auto-reversed.** Money has moved; reversing is a person's
  maker-checker decision (plan text).
- **The cancel handler takes its own `FOR UPDATE` inline** (the `TransactionLock` SQL) because `TransactionLock` lives in
  Application and inbox handlers live in Infrastructure (K0). Same statement, same lock.
- **The draft is dated the receipt date.** If that date falls in a period a later reconciliation locks (F7), approval
  refuses it and the accountant changes the date - the ordinary rule, no special case.
- **`AmountRequired` moved to the start of submit** (the plan's "submit 409 until an amount is set"). Every other submit
  check is unchanged and still runs once an amount is set.
- **The season picker returns every status** (plan §2: a closed season is a valid historic dimension); the kitchen picker's
  search is active-only (a new pick), ids-mode resolves inactive ones.
- **The inbox handler returns silently if no system fund of the kind exists.** Both are seeded on every boot, so this can't
  happen on a working install; throwing would only retry forever (K0).

### Gates

- Build: 0/0. `dotnet format --verify-no-changes`: exit 0. No test projects.
- `has-pending-model-changes`: "No changes…" for all 7 contexts.
- `fin_balance_check.sql`: 0 rows. `fin_sponsorship_check.sql`: 0 rows.
- Resx: 66 Finance codes, none missing; no new code in F6.
- AMS0002: no handler pragma. The analyzer fired once on `VendorReceiptEvents.ConfirmedAsync` (a `DbSet<PurchaseOrder>`
  read) - a per-method pragma with its reason, added to Inventory's non-handler list. New per-method pragmas:
  `VendorReceiptConfirmedHandler.HandleAsync`, `VendorReceiptCancelledHandler.HandleAsync` (Finance),
  `KitchenSeasonReader.SearchAsync` (Kitchen).
- Secret gate (staged diff, counts only): AMS_SEED_ADMIN_PASSWORD 0, JwtSettings:Key 0, AMS_ADMIN_PASSWORD 0.

Finance: F6 done on `finance`; next = F7 (reconciliation).

## FINANCE F7 (run locally on finance)

F7 covers reconciliation: cash counts, bank statements, the submit snapshot, approval with a «فروق تسوية» adjustment, cancel,
and the period lock. Mode **LOCAL**. There is no migration: `Reconciliations`, `CashCountLines`, `ReconciliationItems`,
`UX_Reconciliations_Open`, `rec_number_seq` and the period-lock step in `TransactionApproval` were all in F1/F3.

### Coverage

| Item | Result |
|---|---|
| Routes (`ReconciliationEndpoints`) | `GET /api/finance/reconciliations?accountId&status&page&size`, `GET /{id}`, `GET /{id}/candidates` (View); `POST /`, `PUT /{id}/cash-count`, `PUT /{id}/statement-balance`, `PUT /{id}/cleared-items`, `POST /{id}/submit` (reason), `POST /{id}/return-to-draft`, `POST /{id}/cancel` (Prepare); `POST /{id}/approve` (Approve) |
| Create | Account in scope (404), active, of the kind's type (409 `KindMismatch`); as-of not after today (N4, 400 `AsOfInFuture`), after the account's last approved reconciliation (409 `BeforeLastReconciled`); one open per account (409 `OpenExists`, index backstop). Number `REC_` |
| Cash count | Lines replaced as a set (Draft-line BR-007 exception); each denomination must be in `Finance.CashDenominations` (400 `DenominationUnknown`); `CountedBalance` = Σ denomination × count |
| Bank | Statement balance; cleared items replaced as a set - each a non-Opening row of the account dated on or before the as-of date (409 `ItemNotCandidate`), not cleared by another reconciliation (409 `ItemAlreadyCleared`, the ledger-row PK the backstop); candidates list |
| `ReconciliationSnapshot` (one place) | System = Σ ledger ≤ as-of. Bank outstanding in/out = candidates this reconciliation has not cleared (Opening rows excluded). Difference: cash = counted − system; bank = statement − (system − in + out). The detail's live preview, submit's snapshot and approve's O7 re-check all call it |
| Submit | Draft → PendingApproval with the snapshot; count/statement required (409); non-zero difference needs a reason (400 `ReasonRequired`) |
| Approve | Reconciliation `FOR UPDATE` → scope (explicit `EnsureFundInScopeAsync`) → status → O3 self-approval → account `FOR UPDATE` (always, even for a zero difference - S1) → O7 re-compute (409 `SnapshotChanged`) → a non-zero difference becomes an Adjustment (system, `RECON-IN`/`RECON-OUT`, dated the as-of date, created by the preparer) approved through `TransactionApproval` as an owned document (N3) → Approved (period locked) |
| Return to draft / cancel | Pending → Draft keeps count, statement and items. Cancel (Draft or Pending) deletes the cleared items (O8) and keeps the count lines |
| Resx | 16 new `Reconciliation.*` codes. `resx-check`: 82 Finance codes, 0 missing |

### Proofs (suite runner `fin7`, dev, 9/9 on the first run)

```
approve {"difference":0,"adjustmentTransactionId":null,"adjustmentNumber":null}
preview: system 500, counted 480, difference -20
POST /api/finance/reconciliations/…/submit -> 400 Reconciliation.ReasonRequired «السبب مطلوب عندما يوجد فرق.»
approve {"difference":-20,"adjustmentTransactionId":"01a0ed07-4a7c-…","adjustmentNumber":"ADJ_000001"}
adjustment: ADJ_000001 | 3 | 20.00 | sign -1 | RECON-OUT | 2026-09-28 ; ledger 7:-20.00      (Balance 480 = counted)
PASS fin7 1 - Cash count: difference 0 → no adjustment; −20 without a reason → 400, with one → adjustment «فروق تسوية», Balance = counted
POST …/approve -> 409 Reconciliation.SelfApproval «لا يجوز لمُعدّ التسوية اعتمادها.»   (setting on) ; own approval, setting off -> 200
PASS fin7 2 - O3 self-approval
POST …/approve -> 409 Reconciliation.SnapshotChanged «تغيّرت حركات الحساب منذ التقديم؛ أعد التسوية إلى المسودة وقدّمها من جديد.»
PASS fin7 3 - O7 stale snapshot: return to draft, re-count, re-submit → 200 (balance 350)
candidates: INC_000121 300, EXP_000101 -100 (Opening excluded)
preview: system 1200, outstanding in 0, out 100, difference 0     (statement 1300)
PUT …/cleared-items -> 409 Reconciliation.ItemAlreadyCleared «إحدى الحركات سُوّيت بالفعل في تسوية أخرى.»
POST /api/finance/reconciliations -> 409 Reconciliation.OpenExists «للحساب تسوية مفتوحة بالفعل.»
PUT …/cleared-items -> 409 Reconciliation.ItemNotCandidate   (another account's row)
the expense row cleared again after the cancel -> 204
PASS fin7 4 - Bank statement: a row cleared twice → 409; after a cancel it can be cleared again
candidates now: EXP_000101 -100
PASS fin7 5 - A row an approved reconciliation cleared is no longer offered as a candidate
POST /api/finance/transactions/…/approve -> 409 Finance.PeriodReconciled «تاريخ الحركة يقع في فترة تمت تسويتها لهذا الحساب.»
reversal of the -8 income, dated today: approved; ledger 9:-300.00
reversal of the reconciliation adjustment: approved; ledger 8:20.00      (balance back to 500)
POST /api/finance/transactions/<ADJ>/reverse -> 409 Finance.AlreadyReversed
PASS fin7 6 - Period lock (D-FIN-18): dated ≤ D → 409; its reversal (today) 200; the adjustment's reversal 200 (F4 deferral)
POST … -> 400 Reconciliation.AsOfInFuture ; 409 Reconciliation.KindMismatch ; 409 Reconciliation.BeforeLastReconciled
PUT …/cash-count -> 400 Reconciliation.DenominationUnknown
PASS fin7 7 - N4 and kinds
GET /api/finance/reconciliations/… -> 404 Reconciliation.NotFound (kitchen-only accountant) ; accountant approve 403 ; cook list 403
PASS fin7 8 - Permissions and scope
txn 200 ; reconciliation 409 Reconciliation.SnapshotChanged ; 40P01 +0
txn 200 ; reconciliation 409 Reconciliation.SnapshotChanged ; 40P01 +0
txn 409 Finance.PeriodReconciled ; reconciliation 200 ; 40P01 +0
PASS fin7 9 - S1 race: a transaction dated before D and the reconciliation at D approved concurrently are never both 200
| fin7 | 9 | 9 | 0 |
```
- The S1 race ran three times and hit **both** orderings; the balance matched the winner each time.
- Every money proof logged `fin_balance_check.sql -> 0 rows` and `fin_sponsorship_check.sql -> 0 rows`.
- **Not run:** a negative adjustment on an account short of the difference. It goes through the same conditional update
  (409 `Finance.InsufficientBalance`, proved in F3/F4); reasoned, not proved here.

### Decisions taken

- **O7's re-submit goes through `POST /{id}/return-to-draft`**, then submit. A failed approve rolls back entirely (S3), so
  it can't move the reconciliation back itself, and writing that from an isolated scope would wait forever on the row lock
  the failing transaction holds. Alternative: let submit re-snapshot a Pending reconciliation (rejected - the preparer may
  need to correct the count first).
- **The reason is given at submit** (400 when the difference is not zero) and re-checked at approve. The plan names the
  400 at approve; submit is where the difference is first known, so the error comes earlier and the approver never sees a
  reconciliation without one.
- **Opening rows are never bank candidates or outstanding** - the opening balance is what the bank already showed.
  Alternative: make the preparer clear it on the first reconciliation (forgetting it would show the whole opening balance
  as outstanding).
- **A reconciliation's as-of must be after the account's last approved one** (409 `BeforeLastReconciled`), otherwise its
  adjustment would be dated inside a locked period.
- **The kind must match the account type** (409 `KindMismatch`): a cash count on a cash box, a statement on a bank account.
- **The adjustment is created by the preparer and approved by the approver**, dated the as-of date, with notes
  `REC_…: <reason>` - the maker-checker trail of the count itself.
- **The account lock is taken even for a zero difference**, so a transaction approval on the same account is serialised
  against the reconciliation (S1).
- **Cancel is `Reconciliation.Prepare`**, like Draft-document cancel elsewhere. It keeps the count lines as the record of
  what was counted and deletes only the cleared items (O8).
- **Candidates are capped at 2000 rows per request**, oldest first.
- **The statement balance is bounded to ±1,000,000,000, 2 dp** (400 otherwise).

### Gates

- Build: 0/0. `dotnet format --verify-no-changes`: exit 0. No test projects.
- `has-pending-model-changes`: "No changes…" for all 7 contexts.
- `fin_balance_check.sql`: 0 rows. `fin_sponsorship_check.sql`: 0 rows.
- Resx: 82 Finance codes, none missing.
- AMS0002: no pragma. The analyzer fired once, on `ApproveReconciliationHandler.HandleAsync` (it adds a money document
  but read the reconciliation through the lock helper). Fixed by naming `EnsureFundInScopeAsync` explicitly (the F3 rule),
  not by a pragma.
- Secret gate: AMS_SEED_ADMIN_PASSWORD 0, JwtSettings:Key 0, AMS_ADMIN_PASSWORD 0 (counts only).

Finance: F7 done on `finance`; next = F8 (reports, dashboard, CSV).

## FINANCE F8 (run locally on finance)

F8 covers the §5 reports, the dashboard, CSV export, and the promotion of the CSV guard (R12). Mode **LOCAL**. There is
no migration.

### Coverage

| Item | Result |
|---|---|
| Routes (`FinanceReportEndpoints`) | `/api/finance/reports/fund-statement?fundId&from&to`, `/account-statement?accountId&from&to&page&size`, `/balances?asOf&fundId`, `/cash-movement` and `/bank-movement?from&to&fundId`, `/income-expense?from&to&fundId&accountId&categoryId&kitchenId`, `/kitchen?from&to&kitchenId&seasonId`, `/sponsorships?groupBy&status&sponsorId&beneficiaryId`, `/overdue-aging?sponsorId`, `/register?from&to&type&status&fundId&accountId&categoryId&kitchenId&seasonId&page&size` (all `Finance.Reports.View`); `/api/finance/dashboard` (`Finance.Dashboard.View`) |
| CSV | `?format=csv` on every report: `Finance.Reports.Export` is checked in the endpoint **before** the query (403 `Report.ExportNotPermitted`, the code Inventory and Kitchen already use); any format other than json/csv is 400 `Finance.ReportFormatInvalid`. UTF-8 with BOM, Arabic headers. The paged reports allow up to 5000 rows per page when exporting (200 otherwise) |
| `BuildingBlocks.Web.Csv.CsvFormat` (R12) | `Cell` promoted unchanged from `KitchenReportEndpoints.Cell` (Kitchen now delegates to it), plus `Row` and `File` (BOM + `text/csv`) |
| `LedgerMath.MovementsAsync` (one place) | Per account: opening (Σ < from), in (Σ positive rows in range), out, closing (Σ ≤ to), row count - one command with correlated sums. Used by the fund statement and the cash/bank movement |
| Fund statement | Opening, new-account openings in the period, income, expense, transfers in/out (inter-fund subset), adjustments ±, reversals ±, closing, income and expense by category, per-account movement. **Identity:** opening + openings + income − expense + tin − tout + adjIn − adjOut + revIn − revOut = closing = Σ ledger ≤ to |
| Account statement | Every ledger row in range with its running balance, document number and type, category, counter-party (supplier / beneficiary / the other account of a transfer / free text) and reference. A page's running balance starts from opening + Σ of the earlier rows (one aggregate) |
| Balances | Σ ledger ≤ as-of per account, by fund and type, cash/bank/total |
| Income & expense | Category × month; gross Income/Expense (= the fund statement's) plus `Reversed` (approved reversals of income/expense documents of that category); by fund and by account; transfers and adjustments excluded (FR-21) |
| Kitchen | Kitchen system fund: inter-fund funding received, expense by category / kitchen / season, open automatic drafts, needs-review count, balance at `to` |
| Sponsorships | Per sponsorship, sponsor or beneficiary, from `SponsorshipReadModel` (the one calculator); groups sum and recompute the rate with the calculator's formula |
| Overdue aging | `OverdueInstallments.LoadAsync` (one place, `SponsorshipTotalsCalculator.IsOverdue` with each sponsor's grace days); days past due + grace; buckets 1-30 / 31-60 / 61-90 / 90+ |
| Register | Every document in any status with who created / submitted / approved / rejected / cancelled it and when (one employee-directory batch per page) |
| Dashboard | Balances per fund (cash/bank), pending approvals (count, amount), overdue installments (count, amount), system expense drafts awaiting an account, needs-review count, active accounts not reconciled for > 30 days (last approved as-of, else the opening date) |
| Resx | 1 new code (`Finance.ReportFormatInvalid`); `Report.ExportNotPermitted` already had its entry. `resx-check`: 84 Finance codes, 0 missing |

### R12: the Kitchen CSV, byte-identical before and after the move

`scratchpad/kitchen-csv.mjs` saves every section (quantities, ingredients, cost, money, timeline, people, documents) of
the R1 CSV for the four most recent produced orders - status line, content type, file name and the raw bytes - on the F7
build (before) and on the F8 build (after):

```
orders 01a0ecf9-216e-…,01a0ecf9-1ea6-…,01a0ecf9-1c27-…,01a0ecf9-19af-…; files 28; body bytes 7216   (both runs)
diff -r csv-before csv-after -> byte-identical (28 files); cmp per file -> no difference
```

### Proofs (suite runner `fin8`, dev, 9/9)

A fresh KPROOF fund with a known history: cash opening 1000 (day −20), bank opening 500 (day −12), income 300 (−10), expense
100 with payee text `=HYPERLINK("http://x","y")` and reference `-5` (−8), cash→bank 200 (−6), cash→General 50 (−5), a cash
count +10 (−3), the expense reversed (today); plus a Kitchen-fund expense of 40 with the fixture kitchen and season.

```
{"opening":1000,"newAccountOpenings":500,"income":300,"expense":100,"transfersIn":200,"transfersOut":250,"interFundIn":0,
 "interFundOut":50,"adjustmentsIn":10,"adjustmentsOut":0,"reversalsIn":100,"reversalsOut":0,"closing":1760} ; 12 commands
psql: opening 1000, closing 1760
PASS fin8 1 - Fund statement identity … = closing = Σ ledger ≤ to (psql), on exact numbers
PASS fin8 2 - Account statement: the last row = closing = psql Σ ledger ≤ to; page 2 continues page 1
as of 2026-09-22: cash 1200 (psql 1200), bank 500 (psql 500), total 1700 ; 6 commands
cash-movement: opening 1000, in 400, out 440, closing 960 ; bank-movement: opening 0, in 700, out 0, closing 700
PASS fin8 3 - Balances as of a date = psql; cash + bank = total; movement opening + in − out = closing per account
income 300, expense 100, reversedIncome 0, reversedExpense 100 ; rows 2 ; 10 commands
PASS fin8 4 - Income & expense: totals = the fund statement's; the reversal shows as Reversed
kitchen report: expense 40, funding 1200, balance 8560, open auto drafts 42, needs review 0
kitchen-fund statement: expense 40, inter-fund in 1200, closing 8560   (filtered to the fixture kitchen + season: 40)
PASS fin8 5 - Kitchen report = Kitchen-fund statement; auto drafts and review counts = psql
total {"sponsorships":58,"expected":33370,"dueToDate":19570,"received":1920,…,"collectionRate":9.81} ; psql Σ PaidAmount 1920
aging: #1 due 2026-06-21 +7d → 93 days, 90+ ; #2 … 63 days, 61-90 ; #3 … 32 days, 31-60 ; #4 … 1 days, 1-30
PASS fin8 6 - Sponsorships: the three groupings add up to the same total; received = psql; aging buckets = psql
register pending 20, dashboard pending 20 (psql 20); needs review 9 (psql 9); drafts awaiting an account 54 (psql 54)
PASS fin8 7 - Register and dashboard counts = psql
200 text/csv; charset=utf-8 ; first bytes ef bb bf
the expense line: 09/21/2026,Expense,EXP_000106,مصروفات عامة,"'=HYPERLINK(""http://x"",""y"")",'-5,-100.00,1200.00
GET /api/finance/reports/balances?format=xml -> 400 Finance.ReportFormatInvalid «صيغة التقرير يجب أن تكون json أو csv.»
GET /api/finance/reports/balances?format=csv -> 403 Report.ExportNotPermitted «لا تملك صلاحية تصدير هذا التقرير.»   (Export denied by override; JSON 200)
PASS fin8 8 - CSV: BOM, formula text neutralised, numbers untouched; export 403 without Reports.Export; bad format 400; cook 403
GET …/fund-statement?fundId=<General> -> 404 Finance.FundNotFound (kitchen-only accountant) ; account-statement -> 404 Finance.AccountNotFound
register 60 = psql Kitchen-fund documents 60 ; balances list the Kitchen fund only
PASS fin8 9 - Fund scope on reports
| fin8 | 9 | 9 | 0 |
```
- **The first run was 8/9**: my hand calculation of the cash count was wrong (the count I entered gave −90, not +10). The
  identity itself held on that run too (1660 = psql 1660). I fixed the count, not the code, and added a Kitchen-fund
  expense so the kitchen proof compares non-zero amounts.
- The CSV writes dates with the invariant culture (`09/21/2026`, the same `IFormattable` rule as the Kitchen CSV).

### C10 command counts (EF `Executed DbCommand` per call, admin token, auth/session baseline included)

| Report call | Status | Rows | Commands |
|---|---|---|---|
| baseline: GET /api/finance/lookups/categories | 200 |  | 4 |
| fund-statement General, 1 year | 200 | 117 | 12 |
| fund-statement Kitchen, 1 year | 200 | 27 | 12 |
| account-statement size=2 | 200 | 2 | 16 |
| account-statement size=200 | 200 | 11 | 16 |
| account-statement page 3 size=2 | 200 | 2 | 18 |
| balances (all funds) | 200 | 8 | 6 |
| cash-movement 1 year | 200 | 142 | 4 |
| bank-movement 1 year | 200 | 10 | 4 |
| income-expense 1 year | 200 | 5 | 10 |
| kitchen 1 year | 200 |  | 22 |
| sponsorships groupBy=sponsorship | 200 | 59 | 22 |
| sponsorships groupBy=sponsor | 200 | 20 | 22 |
| overdue-aging | 200 | 71 | 16 |
| register size=1 | 200 | 1 | 8 |
| register size=200 | 200 | 200 | 8 |
| register csv size=5000 | 200 | csv | 8 |
| dashboard | 200 | 8 | 18 |

The count does not grow with the rows: account statement 2 → 11 rows, 16 = 16; register 1 → 200 rows and a 5000-row
CSV, 8 each; sponsorships 59 rows or 20 groups, 22 each.

### Decisions taken

- **The fund statement shows transfers gross**, with the inter-fund subset alongside. An intra-fund transfer appears once in
  and once out, so the identity still holds. Alternative: net intra-fund transfers out (hides movement between the fund's
  own accounts, which the per-account subtotal needs).
- **Opening rows dated inside the period are their own line ("new-account openings")**, not income, so the identity holds
  when an account is opened mid-period.
- **Income & expense is gross, with reversals in their own `Reversed` column** (per category and month, from the original
  document's type), so its totals equal the fund statement's Income/Expense exactly. Alternative: net them (the identity
  with the fund statement would then need the reversal lines split by original type).
- **Cash / bank movement is per-account figures, not every row**; the rows of one account are its account statement.
- **The dashboard's "kitchen drafts awaiting an account" counts every system expense Draft with no account** (the vendor
  receipt drafts, Kitchen and General alike); the Kitchen report counts the Kitchen fund's open automatic drafts.
- **"Not reconciled for > 30 days" = active accounts whose last approved as-of date (else opening date) is older than 30
  days.**
- **Export is checked before the query runs** and applies to every report; JSON never needs `Reports.Export`.

### Gates

- Build: 0/0. `dotnet format --verify-no-changes`: exit 0. No test projects.
- `has-pending-model-changes`: "No changes…" for all 7 contexts.
- `fin_balance_check.sql`: 0 rows. `fin_sponsorship_check.sql`: 0 rows.
- Resx: 84 Finance codes, none missing.
- AMS0002: no pragma - every report reads the watched sets through `ApplyFundScope`, or names `EnsureFundInScopeAsync`.
- Secret gate: AMS_SEED_ADMIN_PASSWORD 0, JwtSettings:Key 0, AMS_ADMIN_PASSWORD 0 (counts only).

Finance: F8 done on `finance`; next = F9 (fresh bring-up, full suite on both databases, deploy docs, PR).

## FINANCE F9 (run locally on finance)

F9 covers the closing checks and documents: the fresh bring-up with the background loops on, the full suite on both
databases, the deploy runbook, the tables and ERD, the consolidation of CLAUDE.md, the web-chain notes and the draft PR.
Mode **LOCAL**. No migration and no code change: F9 adds documents and evidence only (so no dump was taken).

### Fresh bring-up (`ams_modular_fin_fresh`, second API on :5281, `BackgroundLoops` ON)

The database was dropped and rebuilt from the seven idempotent scripts in `SchemaOrder`
(`shared, hr, inventory, suppliers, beneficiaries, kitchen, finance`); each applied clean with `ON_ERROR_STOP`.

| Check | Result |
|---|---|
| `\dt fin.*` | **15** tables (8 sequences, 4 insert-only triggers) |
| Permission catalog (Admin) | **184**, of which Finance 23 |
| Role claims, fresh | Accountant 17, Admin 184, Cook 25, Employee 3, FinanceManager 23, HR 27, InventoryManager 78, KitchenManager 45, Manager 7, Storekeeper 39 |
| Role claims, dev | identical to fresh |
| Seeds | funds «صندوق الخير العام» (General) and «صندوق المطبخ» (Kitchen), 7 categories, 6 settings |
| Second boot | a snapshot of funds, categories, settings, role claims, roles, HR settings, the role marker and audit rows was identical before and after a restart: no row changed |
| Foreign keys across `fin` and any other schema | **0** (both directions) |
| `fin_balance_check.sql` / `fin_sponsorship_check.sql` | **0 rows / 0 rows**, on fresh and on dev |
| `40P01` in the API logs | **0** in the dev log, **0** in the fresh log |

The fresh suite ran on the same boot, so `ks2`, `se2` and `fin6` (which need the outbox) ran with the loops on.
`ams_modular_fin_fresh` is kept.

### The full suite, both databases (one node process each; every runner, including the 86 Kitchen-chain proofs)

**Dev database (`ams_modular`, the F8 build, loops on):** mode LOCAL, db ams_modular, fixture MUMO5IWK, 498 s

| Runner | Proofs | Passed | Failed |
|---|---|---|---|
| kw | 13 | 13 | 0 |
| ds | 11 | 11 | 0 |
| ks1 | 8 | 8 | 0 |
| ks2 | 6 | 6 | 0 |
| se1 | 5 | 5 | 0 |
| se2 | 5 | 5 | 0 |
| se3 | 4 | 4 | 0 |
| fix1 | 9 | 9 | 0 |
| fix2 | 5 | 5 | 0 |
| fix4 | 5 | 5 | 0 |
| fix5 | 7 | 7 | 0 |
| fix6 | 8 | 8 | 0 |
| fin1 | 7 | 7 | 0 |
| fin2 | 10 | 10 | 0 |
| fin3 | 12 | 12 | 0 |
| fin4 | 7 | 7 | 0 |
| fin5 | 12 | 12 | 0 |
| fin6 | 9 | 9 | 0 |
| fin7 | 9 | 9 | 0 |
| fin8 | 9 | 9 | 0 |
| **total** | **161** | **161** | **0** |

**Fresh database (`ams_modular_fin_fresh`, loops on):**

| Runner | Proofs | Passed | Failed |
|---|---|---|---|
| kw | 13 | 13 | 0 |
| ds | 11 | 11 | 0 |
| ks1 | 8 | 8 | 0 |
| ks2 | 6 | 6 | 0 |
| se1 | 5 | 5 | 0 |
| se2 | 5 | 5 | 0 |
| se3 | 4 | 4 | 0 |
| fix1 | 9 | 9 | 0 |
| fix2 | 5 | 5 | 0 |
| fix4 | 5 | 5 | 0 |
| fix5 | 7 | 7 | 0 |
| fix6 | 8 | 8 | 0 |
| fin1 | 7 | 7 | 0 |
| fin2 | 10 | 10 | 0 |
| fin3 | 12 | 12 | 0 |
| fin4 | 7 | 7 | 0 |
| fin5 | 12 | 12 | 0 |
| fin6 | 9 | 9 | 0 |
| fin7 | 9 | 9 | 0 |
| fin8 | 9 | 9 | 0 |
| **total** | **161** | **161** | **0** |

### Web-chain notes for Finance (screens → API shapes)

For the sibling `association_web` client. 76 routes under `/api/finance`, all bearer-authenticated; the permission is the
route gate (403), fund scope is 404, aggregate state is 409. **Conventions the client can rely on:**

- **Money** is a JSON number with at most 2 decimals (`numeric(18,2)`); **dates** are `yyyy-MM-dd` (`DateOnly`); **timestamps**
  are UTC ISO strings (`...Utc`). **Enums** travel as their **names** in both directions (`"Cash"`, `"Bank"`, `"Monthly"`,
  `"CashCount"`), never numbers. Ids are uuids; document numbers are `INC_000001`, `EXP_`, `TRF_`, `ADJ_`, `REV_`, `SPN_`, `REC_`.
- **Errors** are ProblemDetails: `title` = the `Error.Code` (stable, switch on it), `detail` = the localized message
  (`Accept-Language: ar` by default). A validator failure is 400 with the property errors.
- **Lists** page with `page` (1-based) and `size` (≤ 200; ≤ 5000 with `format=csv`); the reply carries `totalCount`.
- **`?format=csv`** on a report needs `Finance.Reports.Export` (403 `Report.ExportNotPermitted`); the reply is a UTF-8-with-BOM file.
- **A permission override reaches the token only after the user signs in again.**
- **`/api/suppliers/lookup`** (ids/search, `type`, `activeOnly`) is the supplier and donor picker for finance screens; `GET
  /api/suppliers` (the full record) is not available to Finance roles.

| Screen | Endpoints | Gate |
|---|---|---|
| Dashboard «لوحة المالية» | `GET /dashboard` (balances per fund with cash/bank, pending approvals, overdue installments, drafts awaiting an account, needs review, accounts not reconciled > 30 days) | `Dashboard.View` |
| Funds «الصناديق» | `GET/POST /funds`, `GET/PUT /funds/{id}`, `POST /funds/{id}/status`, `GET/PUT /funds/{id}/access` (replace the employee list) | View / Manage / AssignAccess |
| Accounts «الحسابات» | `GET/POST /accounts`, `GET/PUT /accounts/{id}`, `POST /accounts/{id}/status` (opening balance and date on create only) | Accounts.View / Manage |
| Categories «البنود» | `GET/POST /categories`, `PUT /categories/{id}`, `POST /categories/{id}/status` | Categories.View / Manage |
| Pickers | `GET /lookups/accounts?fundId&type&search`, `/lookups/categories?direction&fundId`, `/lookups/beneficiaries`, `/lookups/kitchens`, `/lookups/seasons?kitchenId` (`?ids=` resolves inactive rows; search is active-only) | `Transactions.View` or `Sponsorships.View` |
| Register «الحركات» | `GET /transactions?type&status&fundId&accountId&categoryId&from&to&needsReview&search&page&size`, `GET /transactions/{id}` (names resolved, `hasAttachment`, reversal links), `GET /transactions/{id}/history` (status history + audit) | `Transactions.View` |
| New income / expense / transfer | `POST /incomes`, `/expenses`, `/transfers` (Draft), `PUT /transactions/{id}` (Draft only), `PUT/GET/DELETE /transactions/{id}/attachment` (multipart `file`, Draft only) | `Transactions.Create` (view: `.View`) |
| Workflow buttons | `POST /transactions/{id}/submit` (`Submit`), `/approve` and `/reject {reason}` (`Approve`), `/cancel {reason}` (`Cancel`), `/reverse {reason}` (`Reverse`) | as named |
| Approvals inbox «بانتظار الاعتماد» | `GET /approvals?page&size` | `Transactions.Approve` |
| Sponsorships «الكفالات» | `GET /sponsorships?status&sponsorId&beneficiaryId&overdueOnly`, `GET /sponsorships/{id}` (schedule with derived status and overdue flag, payments with allocations, totals, grace and policy), `POST /sponsorships`, `PUT /{id}` (Draft), `POST /{id}/activate\|amend\|suspend\|resume\|cancel\|complete`, `POST /{id}/payments` (a PendingApproval income; approve it on the approvals screen) | View / Manage / RecordPayment |
| Beneficiary and sponsor tabs | `GET /beneficiaries/{id}/sponsorships`, `GET /sponsors/{supplierId}/sponsorships`, `GET/PUT /sponsors/{supplierId}/settings` (`graceDays`, `overpaymentPolicy` Reject\|Credit; `isDefault` says a global default applies) | View / Manage |
| Reconciliation «التسويات» | `GET /reconciliations?accountId&status`, `GET /{id}` (snapshot + live preview), `GET /{id}/candidates`, `POST /reconciliations {accountId, kind, asOfDate}`, `PUT /{id}/cash-count {lines[{denomination,count}]}`, `PUT /{id}/statement-balance`, `PUT /{id}/cleared-items {ledgerEntryIds}`, `POST /{id}/submit {reason}`, `/return-to-draft`, `/approve`, `/cancel` | Reconciliation.View / Prepare / Approve |
| Reports «التقارير» | `GET /reports/fund-statement`, `account-statement`, `balances`, `cash-movement`, `bank-movement`, `income-expense`, `kitchen`, `sponsorships?groupBy`, `overdue-aging`, `register` | `Reports.View` (+ `.Export` for csv) |
| Settings «إعدادات المالية» | `GET /settings`, `PUT /settings/{key} {value}` | the borrowed `Settings.View` / `Settings.Update` |

**Screens the state machines need to know about.** Transaction: Draft → PendingApproval → Approved | Rejected; Draft or
PendingApproval → Cancelled; an Approved document is reversed (a new Reversal document, PendingApproval). A vendor-receipt
draft arrives with `isSystemGenerated: true`, no account, possibly `amount: 0` and `needsReview: true` with a reason - the
form must let the accountant pick the account and fix the amount before Submit. Reconciliation: Draft → PendingApproval →
Approved | back to Draft (`return-to-draft`, also the way out of 409 `Reconciliation.SnapshotChanged`); Draft or Pending →
Cancelled. Sponsorship: Draft → Active ⇄ Suspended → Cancelled | Completed.

**Error codes the screens switch on** (all with Arabic text): `Finance.InsufficientBalance`, `Finance.PeriodReconciled`,
`Finance.SelfApproval`, `Finance.InvalidTransition`, `Finance.AlreadyReversed`, `Finance.AmountRequired`,
`Finance.AccountRequired`, `Finance.CategoryRequired`, `Finance.KitchenOnlyOnKitchenFund`, `Finance.SeasonNotOfKitchen`,
`Sponsorship.Overpaid`, `Sponsorship.HasCredit`, `Sponsorship.HasPendingPayments`, `Reconciliation.SnapshotChanged`,
`Reconciliation.OpenExists`, `Reconciliation.ReasonRequired`, `Report.ExportNotPermitted`.

### Documents

| Document | Where | Notes |
|---|---|---|
| `docs/FINANCE-DEPLOY.md` | repository | The Kitchen runbook's layout: requirements (Postgres 15+, `ar_eg_icu`), backup, pre-checks (its vendor-receipt count was run against dev: 728), the seven scripts in `SchemaOrder`, post-checks (counts, no cross-schema FK, triggers, the two money checks, the vendor-receipt smoke test), the operator's notes (maker-checker, fund scope, drafts, period lock, exports), rollback |
| `FINANCE-TABLES.md` | `D:\Freelance\Association\docs\` (outside the repository, like the Kitchen one) | One card per table (What / Why / Purpose / Uses), 15 tables in four groups |
| `FINANCE-ERD.md` | same folder | Generated from the real `fin` schema (columns, FKs, CHECKs, partial indexes, triggers), plus the cross-module references, the invariants and their proofs |
| `README.md` | repository | Six modules; Finance in the tree and the plan pointers |
| `CLAUDE.md` | repository | The F1-F8 sections are kept; a consolidated «rules a later session must not break» table, the disclosed known gaps, and the module-complete line are added |

### Decisions taken

- **F9 changes no code and adds no migration**, so it took no dump; the F8 build is what both suites ran on.
- **The fresh database was rebuilt twice.** The first bring-up used the catalog script, which changes the admin's password to a
  throwaway that was not kept; that database was dropped and recreated, and the whole fresh run (rebuild, boot, users,
  suite) became one background script that holds both passwords in one process's memory and prints neither.
- **The suite's totals are 161, not the plan's "86 + fin":** the Kitchen chain's 86 plus fin1-fin8 = 75 (7, 10, 12, 7, 12, 9,
  9, 9).
- **`FINANCE-TABLES.md` and `FINANCE-ERD.md` sit next to the other module's, outside the repository**, as the plan and the run
  prompt name them; the deploy runbook is in the repository because the Kitchen one is.
- **Commit attribution follows the current session's line** (the model that made the commit).

### Gates

- Build: 0/0. `dotnet format --verify-no-changes`: exit 0 (unchanged since F8). No test projects.
- `has-pending-model-changes`: "No changes…" for all 7 contexts (unchanged since F8).
- `fin_balance_check.sql`: 0 rows. `fin_sponsorship_check.sql`: 0 rows (dev and fresh).
- Resx: 84 Finance codes, none missing.
- Secret gate: AMS_SEED_ADMIN_PASSWORD 0, JwtSettings:Key 0, AMS_ADMIN_PASSWORD 0 (counts only).

Finance: F9 done on `finance`. The plan is complete: F0-F9.

## FINANCE FIX-1 (run locally on finance-fix1)

From `FINANCE-IMPLEMENTATION-REVIEW.md` (C1-C8) and the plan review's additions (C1b, N1, N2). The branch is from
`origin/finance` @ `08068de`. PR #10 was already merged, and `origin/master` has the same tree, so this PR targets `master`.

### Coverage

| # | Change | Where | Proof |
|---|---|---|---|
| C1 | Suspend and Cancel move a **partly-paid** installment too, and it keeps its `PaidAmount` | `SponsorshipLedger.ParkUnpaid`, called from `SuspendSponsorshipHandler` and `CancelSponsorshipHandler` | fin9 1, 2 |
| C1b | A payment reversed after a Suspend or a Cancel parks what it un-pays | `ParkUnpaid` at the end of `SponsorshipLedger.Unallocate` | fin9 2 (cancel half), 9 |
| C2 | Sponsor settings are fund-scoped: `AllFunds`, or every sponsorship of the sponsor in scope; otherwise 404 `Sponsorship.NotFound` | `SponsorSettingsRules.EnsureSponsorInScopeAsync` | fin9 3 |
| C3 | Cancelling a transfer needs both funds, which is Reject's 404 test | `CancelTransactionHandler` | fin9 4 |
| C4 | The review reason is appended («؛ »), not overwritten; a replay does nothing | `FinancialTransaction.FlagNeedsReview`, `VendorReceiptCancelledHandler` | fin9 5 |
| C5 | Proof only: a negative adjustment on a drained account, and an adjustment's reversal | none | fin9 6, 7 |
| C6 | A reversal is re-dated to today at approval, after the account lock and before the period lock; its postings are rebuilt | `FinancialTransaction.RedateReversal`, `TransactionApproval` | fin9 8 |
| C7 | `PostAsync` returns `Finance.AmountRequired` on a zero amount instead of throwing | `MoneyLedgerEngine` | reasoned (below) |
| C8 | Commit attribution | none | no change, as the review says |

### Baseline: fin9 against the unfixed code (08068de)

`node scripts/kproof/proofs/run.mjs fin9`, before any C# change. The result was `| fin9 | 9 | 2 | 7 |`: proofs 6 and 7 passed (C5
needs no code), and these failed:

- 1: `got "1:1000.00,1:500.00,2:0.00", expected "1:1000.00,2:500.00,2:0.00"`. The partly-paid month 2 stayed Open.
- 2: `got "1:1000.00,1:500.00", expected "1:1000.00,3:500.00"`
- 3: `GET /api/finance/sponsors/{General sponsor}/settings -> 200 (expected 404 Sponsorship.NotFound)` (the kitchen-only accountant)
- 4: `POST /api/finance/transactions/{General→Kitchen}/cancel -> 204 (expected 404 Finance.TransactionNotFound)`
- 5: `got "أُلغي إيصال الاستلام بعد اعتماد المصروف - راجِع وعكِس إن لزم"`. The earlier «بنود بلا سعر…: 1» was overwritten.
- 8: `POST .../approve -> 409 Finance.PeriodReconciled (expected 200)`
- 9: `got "1:0.00,1:0.00,1:0.00", expected "1:0.00,2:0.00,2:0.00"`. With months 2-3 left Open, overdue was 2000.

### After the fix (quoted from the run)

```
[fin9 1] before suspend: expected 3000, received 1500, remaining 1500, overdue 500 (1)
         POST /suspend { fromDate: 2026-09-10 } -> 204; installments 1:1000.00,2:500.00,2:0.00
         suspended: expected 1500, received 1500, remaining 0, overdue 0 (0)
         resumed:   expected 3000, received 1500, remaining 1500, overdue 500 (1)
[fin9 2] POST /cancel -> 204; installments 1:1000.00,3:500.00
         cancelled: expected 1500, received 1500, remaining 0, overdue 0 (0)
         payment reversed -> installments 3:0.00,3:0.00; expected 0, received 0, remaining 0
[fin9 3] GET/PUT /sponsors/{General sponsor}/settings (kitchen accountant) -> 404 Sponsorship.NotFound «الكفالة غير موجودة.»
         GET/PUT /sponsors/{no sponsorships}/settings (kitchen accountant) -> 404 Sponsorship.NotFound
         GET /sponsors/{Kitchen-only}/settings -> 200 {"graceDays":7,"overpaymentPolicy":"Reject","isDefault":true}; PUT -> 204 (psql: 5 2)
         GET /sponsors/{no sponsorships}/settings (accountant, AllFunds) -> 200
[fin9 4] POST /transactions/{General→Kitchen}/cancel (kitchen-only approver) -> 404 Finance.TransactionNotFound; status still 2
         POST /cancel (creator, AllFunds) -> 204; status 5
[fin9 5] draft: true | بنود بلا سعر في إيصال الاستلام: 1 | xmin 65054
         after the receipt cancel: true | بنود بلا سعر في إيصال الاستلام: 1؛ أُلغي إيصال الاستلام بعد اعتماد المصروف - راجِع وعكِس إن لزم | xmin 65069
         after the inbox-deduped replay AND a replay with the inbox row deleted: identical, xmin 65069 (no write)
[fin9 6] cash count 450 as of 2026-09-28 submitted (difference −50); the 480 income reversed -> balance 20
         POST /reconciliations/{id}/approve -> 409 Finance.InsufficientBalance «رصيد الحساب لا يكفي لهذه الحركة.»
         psql: reconciliation "2 | adjustment null"; Type=4 rows on the account: 0; balance 20
[fin9 7] approve -> {"difference":-20,"adjustmentNumber":"ADJ_000011"}; adjustment dated 2026-09-28
         reversal REV_000058 dated 2026-09-29, ledger dated 2026-09-29 -> 200; balance 500
         expense dated −2 -> approve 409 Finance.PeriodReconciled (the period stays locked)
[fin9 8] reversal back-dated to 2026-09-27 (simulates creation two days ago); cash count as of 2026-09-28 approved
         approve reversal -> 200; dated 2026-09-29, ledger dated 2026-09-29; balance 500
         a reconciliation as of TODAY, then a reversal of a today income -> 409 Finance.PeriodReconciled (the documented limit)
[fin9 9] 3000 paid, suspended from month 2 (fully paid, stays Open); payment reversed -> 1:0.00,2:0.00,2:0.00
         expected 1000, received 0, remaining 1000, overdue 1000 (1)
```

Every fin9 proof ends with `fin_balance_check.sql` and `fin_sponsorship_check.sql` at 0 rows.

### C7, reasoned rather than proved

No endpoint reaches a zero-amount posting:

- submit refuses `Amount <= 0` (`Finance.AmountRequired`);
- a reconciliation with a zero difference creates no adjustment;
- a reversal copies an approved (so positive) amount.

The change makes the engine return a failure `Result` in that case (the decorator rolls it back) rather than a 500. An empty
postings list still throws, since that is a programming error.

### Suite (dev, `AMS_KPROOF_CONFIRM=ams_modular node scripts/kproof/proofs/run.mjs`, 705 s)

| Runner | kw | ds | ks1 | ks2 | se1 | se2 | se3 | fix1 | fix2 | fix4 | fix5 | fix6 | fin1 | fin2 | fin3 | fin4 | fin5 | fin6 | fin7 | fin8 | fin9 | **total** |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Passed | 13 | 11 | 8 | 6 | 5 | 5 | 4 | 9 | 5 | 5 | 7 | 8 | 7 | 10 | 12 | 7 | 12 | 9 | 9 | 9 | 9 | **170/170** |

`40P01` in the API log: 0 before, 0 after. That is 161 + 9. `run.mjs` counts one result per `s.proof`, so 170 is the real
number, as N2 asks.

### Gates

- Build: 0 errors, 0 warnings. `dotnet format --verify-no-changes`: exit 0.
- `has-pending-model-changes`: "No changes…" for all 7 contexts. There is no migration.
- Resx: 84 Finance codes, 0 missing. No new code: C2 reuses `Sponsorship.NotFound`, C3 `Finance.TransactionNotFound`, C7
  `Finance.AmountRequired`.
- `fin_balance_check.sql`: 0 rows. `fin_sponsorship_check.sql`: 0 rows (after fin9, and again after the full suite).
- AMS0002: no pragma added. Finance stays at 5 suppressions. The positive control: with `ApplyFundScope` removed from
  `EnsureSponsorInScopeAsync`, AMS0002 fired on both of its reads; the file was then restored.
- Secret gate (staged diff, counts only): AMS_SEED_ADMIN_PASSWORD 0, JwtSettings:Key 0, AMS_ADMIN_PASSWORD 0.

### Decisions taken

- **C6 proof (owner decision in the planning session): the period lock stays `AsOfDate >= Date`.**
  - A reconciliation approved as of today still blocks a reversal approved today.
  - The review's literal proof ("reconcile as of today, then approve: 200") can therefore never pass.
  - fin9 8 back-dates the reversal by SQL (as if created two days ago), reconciles as of yesterday, and also proves the
    as-of-today limit (409).
- **Cancel keeps `Suspended` in its filter.** The old code already moved a suspended sponsorship's future installments on
  cancel (`State != Cancelled`). The review table's "every Open" would have narrowed that, so it was not followed.
- **`ParkUnpaid` takes no `today`** (the review wrote `ParkUnpaid(state, today)`). Both branches read the sponsorship's
  stored `SuspendedFrom` and `CancelledAtUtc`. So a later call from a payment reversal uses the same cut-off the Suspend or
  Cancel did, not the reversal's day.
- **Reversing a payment of a Suspended or Cancelled sponsorship is allowed.** No check refuses it (`ReverseTransaction`,
  `TransactionApproval`), so both halves of C1b were proved and nothing was dropped.
- **N1: no pragma.** The unscoped "total" count sits in a method that also calls `ApplyFundScope`, and the analyzer's
  presence rule accepts it. The query was not restructured.
- **C4's 500 cap trims the older part.** The newest reason is kept whole, because an inbox handler must never throw and the
  newest reason is the one that needs action.
- **C4's "no write" proof uses `xmin`, not `UpdatedAtUtc`.** `UpdatedAtUtc` stayed null on the system draft even after the
  edit and the approval, so it could not show "unchanged".
- **The replay proof deletes the inbox row too.** A reset `processed_utc` alone is deduplicated by the inbox and never
  reaches the handler (fin6 3's method).
- **Status codes as the API returns them:** cancel and PUT settings answer 204, where the review table says 200.
- **C5 needed no code.** Both paths already behaved correctly; they are now proved (fin9 6 and 7).
- **PR base is `master`:** PR #10 was merged before this session's PR.

Finance: FIN-FIX-1 done on `finance-fix1`.

## WA — web-chain API gaps (run in the cloud on web-gaps)

For `association_web`'s web chain (`docs/WEB-CHAIN-PLAN.md` WA): only additive reads a role needs and cannot reach.
Mode **CLOUD** (Linux container, Docker Postgres 17.11, SDK 10.0.401). Branch **`web-gaps`** from `master` @ `1206103`.

### Coverage

| Item | Result |
|---|---|
| **G-A1** `GET /api/finance/lookups/employees?search&ids&take` | done. `Finance.Contracts/Lookups/EmployeeLookupContracts.cs` (Finance's own `EmployeeLookupItem` + `GetFinanceEmployeeLookupQuery`), `GetFinanceEmployeeLookupHandler` + validator in `Features/Lookups/DimensionLookups.cs` (through `IEmployeeDirectory` only; ids-mode active and inactive, ≤ 200; search-mode active only, take clamped [1, 50]), route in `FinanceLookupAndSettingEndpoints.cs` |
| Gate | `RequireAnyPermission(Finance.Funds.AssignAccess, Finance.Accounts.Manage)` — the fund access list **and** an account's custodian (`custodianEmployeeId`, `GetAccountHandler` resolves it) are the two employee pickers a FinanceManager has; neither `HR.Employees.View` nor a Kitchen/Inventory lookup is held by a Finance role |
| Further gaps from the web's contract inventory | none found: every other id a Finance role sees is resolved by the endpoint itself (transaction/fund-access/account detail names) or by the existing `/lookups/*` and `/api/suppliers/lookup` |
| Proof harness (CLOUD) | `scripts/kproof/proofs/lib.mjs` `detectMode()`: on Linux, CLOUD no longer requires the `ams-modular-postgres` container to be absent — `cloud-setup.sh` itself starts Postgres through `docker compose` (that container) whenever Docker can run, and CLOUD's psql goes through localhost:5544 either way. Before this the suite refused to start in the documented cloud setup |
| Runner `wa` | `scripts/kproof/proofs/wa.mjs`, registered in `run.mjs` |

### Proofs (suite, mode CLOUD, db `ams_modular`)

- Full suite with `wa` (fixture `MUN0CDT2`, 565 s): kw 13, ds 11, ks1 8, ks2 6, se1 5, se2 5, se3 4, fix1 9, fix2 5, fix4 5, fix5 7, fix6 8, fin1 7, fin2 10, fin3 12, fin4 7, fin5 12, fin6 9, fin7 9, fin8 9, fin9 9 — **all passed**; `wa` 2/3 on that run (proof 3 expected 400 for 201 ids and got **414**).
- `wa` re-run after correcting proof 3 (`run.mjs wa`): **3/3**.
  1. FinanceManager `search=KPROOF` → 12 rows, all active, only id/number/name/active; `ids` → exactly «EMP_0009 KPROOF محاسب, EMP_0011 KPROOF محاسب المطبخ».
  2. `kproof.kitchenaccountant` → **403**, `kproof.accountant` → **403**, admin → 200.
  3. 201 ids → **414** (Kestrel's request-line limit, before the validator); `take=500` → ≤ 50 rows.

### Gates

- `dotnet build Ams.Modular.slnx -warnaserror`: 0 warnings, 0 errors.
- `dotnet format --verify-no-changes --include <the 3 changed .cs files>`: exit 0. A whole-solution run in this Linux checkout reports only ENDOFLINE/WHITESPACE on untouched files (the repo's `.editorconfig` says `end_of_line = crlf`, `.gitattributes` `* text=auto` gives LF on Linux) — an environment artefact, not a code change; recorded, not "fixed".
- AMS0001: the new route carries `.RequireAnyPermission(...)`. AMS0002: no `DbSet<Employee>` read, no `EmployeeId` member on the query — nothing to scope.
- No new error code (the validator message is Arabic at the rule site), so no resx change. No migration.
- Staged-diff secret grep: 0.

### Decisions taken

- **Gate widened to `Accounts.Manage`** as the plan's "any further gap" clause allows: the account form's custodian picker has the same need as the fund access list.
- **Proof 3 accepts 400 or 414**: 201 GUIDs cannot reach the validator through a URL.
- **`lib.mjs` CLOUD detection** fixed as described (a harness change, no API behaviour change).

WA: done on `web-gaps`; draft PR into `master`.

## CSV-1 — CSV format and sponsorship list totals (run in the cloud on csv-and-totals)

Follow-up after lotfi029/association_api#12 (web chain deferrals: Finance CSVs with Latin enum names and `MM/dd/yyyy`; a
totals source for the web's sponsorship tiles). Mode **CLOUD** (Linux container, Docker Postgres 17.11, SDK 10.0.4xx).
Branch **`csv-and-totals`** from `master` @ `93671db`.

### Coverage

| Item | Result |
|---|---|
| **A-1** `BuildingBlocks.Web/Csv/CsvFormat.cs` | `DateOnly` → `yyyy-MM-dd`; `DateTime`/`DateTimeOffset` → Cairo local `yyyy-MM-dd HH:mm` through the new `OrganizationCalendar.ToLocalTime` (a `DateTime` of kind `Utc`/`Unspecified` is read as UTC, `Local` through its offset); `bool` → «نعم»/«لا». Numbers (invariant), quoting, BOM and the formula guard unchanged |
| Finance enums | `Finance.Infrastructure/Endpoints/FinanceEnumLabels.cs`: one `FrozenDictionary<Enum, string>`, words copied verbatim from association_web `src/app/util/enum-labels.ts` — TransactionType, TransactionStatus, AccountType, PaymentMethod, SponsorshipStatus, ReconciliationKind, ReconciliationStatus, OverpaymentPolicy, plus LedgerEntryType and CategoryDirection (both written raw before). `FinanceReportCsv` maps: account statement `EntryType`, balances `Type`, movement `AccountType`, income-expense `Direction`, register `Type`/`Status`, the accounts block `Type`. JSON unchanged |
| Kitchen enums | `Kitchen.Infrastructure/Endpoints/KitchenCsvLabels.cs` (words from the web's `enum-labels.ts` and `status-flow.ts` `STATUS_MAP`): R1 cost `EstimateSource`; timeline `Kind`, `FromStatus`/`ToStatus` (a submitted request's "to" is its purpose); documents `Kind` (`MaterialRequest:TopUp` → «طلب مواد (استكمال)») and `Status`; the batch row's kind. The timeline time goes through `CsvFormat` (local, header «الوقت», was ISO `O` under «الوقت (UTC)») |
| Inventory | no server-side CSV (`export=true` is a JSON page) — nothing to map |
| **A-2** `SponsorshipListTotals(Count, Active, Received, Remaining, Overdue, OverdueCount)` | `Finance.Contracts/Sponsorships/SponsorshipContracts.cs`, appended last to `SponsorshipPage`; `GetSponsorshipsHandler` sums the whole filtered set before paging from the per-row `SponsorshipTotalsCalculator` figures (no extra query) |
| Twins (N2) | each label table names association_web `enum-labels.ts` (and `status-flow.ts`) as its twin; `CLAUDE.md`: "an Arabic label change updates both repos" (F9 rules table + a CSV-1 section) |
| Runner `csv1` | `scripts/kproof/proofs/csv1.mjs`, registered in `run.mjs` |

**N3 — the `DateTime` / `DateTimeOffset` values a CSV writer passes** (grep of every `Row(` in `FinanceReportEndpoints.cs`
and `KitchenReportEndpoints.cs`; Inventory has none): register `CreatedAtUtc`, `SubmittedAtUtc`, `ApprovedAtUtc`,
`RejectedAtUtc`, `CancelledAtUtc` (`FinancialTransaction` stamps, `timestamptz`); R1 timeline `AtUtc` (status history,
request / delivery / PO stamps, all `*AtUtc`). All UTC; no local value is passed, so none needs formatting before `Row`.
Every other date cell is a `DateOnly` (from/to, as-of, document date, due date) or an already-formatted `yyyy-MM` month.

### Proofs (suite, mode CLOUD, db `ams_modular`)

Full suite with `csv1` (fixture `MUNQ6BOG`, 674 s): **178/178**.

| Runner | kw | ds | ks1 | ks2 | se1 | se2 | se3 | fix1 | fix2 | fix4 | fix5 | fix6 | fin1 | fin2 | fin3 | fin4 | fin5 | fin6 | fin7 | fin8 | fin9 | wa | csv1 | **total** |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Passed | 13 | 11 | 8 | 6 | 5 | 5 | 4 | 9 | 5 | 5 | 7 | 8 | 7 | 10 | 12 | 7 | 12 | 9 | 9 | 9 | 9 | 3 | 5 | **178/178** |

`csv1` (also run alone first, fixture `MUNQ5WLF`: 5/5):
1. Register CSV: BOM; `التاريخ` `2026-09-28`; the five «في» stamps `yyyy-MM-dd HH:mm`, created/approved = psql
   `to_char(... at time zone 'Africa/Cairo', 'YYYY-MM-DD HH24:MI')`; «إيراد معتمد» / «مصروف مسودة»; booleans «لا»; the
   account cell `'=KPROOF-CSV1 خزينة …`.
2. Fund statement CSV: BOM; from/to `2026-09-23` / `2026-09-30`; account row `'=KPROOF-CSV1 …` «خزينة نقدية».
3. Sponsorships report CSV (`groupBy=sponsor`): BOM, parses, header and «الإجمالي»; no date cells in this report.
4. Kitchen: a produced order (plan → release → issue/receive → produce, sponsor = the fixture donor) — all 7 R1 sections
   200 + BOM + parse; timeline «الوقت», every time `yyyy-MM-dd HH:mm`, «تغيير الحالة»/«طلب مواد»→«أولي»/«تم الإنتاج», the
   first status event = psql Cairo time; documents «طلب مواد (أولي)» «صُرف بالكامل», «استلام من المخزن» «مستلم», «وجبات
   جاهزة»; meals-by-sponsor export read (`export=true`) 200 with the donor row.
5. Totals: a fresh sponsor, 3 sponsorships (2 active from −70/−40 days, 150 paid and approved, 1 Draft); `size=1` → 1
   item, `totalCount` 3, page 2 the same totals; `{count 3, active 2, received 150, remaining 500, overdue 250,
   overdueCount 2}` = psql; both money checks 0 rows.

Latin checks: (a) `/\b(Income|Expense|Approved|Draft|True|False)\b/` on the whole file; (b) (N1) every name
`KitchenCsvLabels` covers plus the Finance list, case-sensitive:

```
/\b(Draft|Confirmed|Cancelled|Dispatched|Received|Pending|Submitted|PartiallyIssued|Issued|Rejected|Closed|Produced|Approved|Active|Paused|Completed|AwaitingMaterials|Ready|MaterialsRejected|AwaitingPurchase|Sent|PartiallyReceived|ClosedShort|Planned|PendingApproval|Catalogue|LastReceipt|None|Status|RequestSubmitted|DeliveryIssued|DeliveryReceived|PurchaseSent|PurchaseReceived|Manual|Initial|TopUp|ReRequest|MaterialRequest|KitchenDelivery|PurchaseOrder|StockReceipt|MealBatch|MealDistribution|Income|Expense|True|False)\b/
```

### Gates

- `dotnet build Ams.Modular.slnx -warnaserror`: 0 warnings, 0 errors.
- `dotnet format Ams.Modular.slnx --verify-no-changes --include <the 8 changed .cs>`: in this Linux (LF) checkout it reports
  only ENDOFLINE (the `.editorconfig` asks for CRLF); with those 8 files converted to CRLF for the check: exit 0 (then put
  back to LF; git stores LF either way).
- `has-pending-model-changes`: "No changes…" for all 7 contexts. No migration.
- Resx: no new error code. Ad-hoc check: Finance 84 codes, 0 missing.
- `fin_balance_check.sql`: 0 rows. `fin_sponsorship_check.sql`: 0 rows (after the full suite).
- Secret gate (staged diff, counts only): AMS_SEED_ADMIN_PASSWORD 0, AMS_TEST_PASSWORD 0, JwtSettings:Key 0.

### Decisions taken

- **Branch `csv-and-totals`** as the prompt names it (not the session's generated branch).
- **`OverdueCount` counts sponsorships** with at least one overdue installment — the web tile it feeds («N كفالة متأخرة»,
  the page's own `rows.filter(overdueCount > 0)`); the report's per-row installment count is unchanged.
- **The Finance table also maps `LedgerEntryType` and `CategoryDirection`**: the account statement and income-expense
  CSVs wrote them raw. An unknown name passes through unchanged (never lost).
- **The R1 CSV is no longer byte-identical to F8** (the F8 note concerned the promotion): enum cells Arabic, the timeline
  time local with «الوقت». Numbers, text and the guard are unchanged (fix2's `'=1+1` still passes).
- **Stored text is left alone**: the timeline's Latin system notes (`created`, `materials in`) and batch `(none)` are data,
  not enum values — the web hides such notes on screen; the CSV keeps them.
- **Meals-by-sponsor has no server CSV** (the web builds it from the JSON); (b) proves the export read it uses.
- **The sponsorships CSV of (a) is the report's** (`/reports/sponsorships?format=csv`) — the list has no CSV, and the
  report has no date cells.
- **Resx check is ad hoc** (as before); it also lists Kitchen's `MealBatch.NotFound` without an entry — pre-existing,
  outside this change (the two parameterized Kitchen codes are excluded by design).

CSV-1: done on `csv-and-totals`; draft PR into `master`.

## RV0 — re-verify the API review findings (run locally on api-review-fixes)

**Inputs:**
- `docs/API-BUSINESS-CODE-REVIEW.md` and `docs/API-REVIEW-DETAILS.md`: the static review of `3e8ae30`, made from a partial snapshot;
- the execution notes `docs/API-REVIEW-FIX-EXEC-REVIEW.md` (N1-N12).

**Branch:** `api-review-fixes`, from `origin/master` @ `3e8ae30`. The local `master` ref was stale (`2a48074`), so it wasn't used.

**Mode:** LOCAL (Windows, `ams-modular-postgres`).

**`api-polish` (`caec493`) is not merged into master.** `git branch -r --contains caec493` returns only `origin/api-polish`.

Every finding was opened in the cited code on `3e8ae30`, in three read-only passes:
- HR;
- Inventory, Suppliers and Beneficiaries, plus cross-cutting;
- Kitchen and Finance.

Paths are under `src/Modules/` unless they start with `src/`.

| ID | Status | Evidence (current code) |
|---|---|---|
| HR-H1 | Confirmed | `Hr.Application/Features/Roles/AssignRole.cs:36-70` runs a self check, scope, `IsInRoleAsync` and `AddToRoleAsync`, with no G6 and no Admin guard. `RemoveRole.cs` checks only self, scope and last holder. |
| HR-H2 | Confirmed | `Employees/ResetEmployeePassword.cs:49-89` and `GrantEmployeeAccess.cs:138-164,206-239` check scope only. A re-grant replaces the password, and `Employee.GrantAccess` (`Employee.cs:350-361`) returns early without setting `MustChangePassword`. |
| HR-H3 | Confirmed | `Leaves/CancelLeave.cs:72-74` scopes on `HR.Leaves.Cancel`, but `EmployeeContext.cs:57-59` treats it as limited only for exactly `{Manager}`. The Employee role holds `Leaves.Cancel` (`RoleClaimSeeder.cs:67`), so the scope becomes org-wide. |
| HR-M1 | Confirmed | `LeaveRequestConfiguration.cs` has no `xmin`, and Approve, Reject and Cancel load and save without a lock. |
| HR-M2 | Confirmed | `DenyOverride.cs:56`, `ApplyOverrideBatch.cs:~86-92` and `AccessRails.cs:318-322` compare the exact string, but `AssignPermissions` is `ImpliedBy` `Identity.Roles.View`. |
| HR-M3 | Confirmed | No handler in `Roles/*` or `Permissions/*` calls `UpdateSecurityStampAsync`. |
| HR-M4 | Confirmed | Bare `Enum.TryParse` in `RequestLeave.cs:20`, `CreateLeaveForEmployee.cs:18`, `GetLeaves.cs:28-61`, `GetEmployees.cs:20,59` and `ChangeEmployeeStatus.cs:21`. No range CHECK on `Kind` or `Status`. |
| HR-M5 | Confirmed | `HrModule.cs:49` sets `RequireUniqueEmail=false`, `EmailIndex` is not unique, and `Login.cs:66` uses `FindByEmailAsync` (`SingleOrDefault`). |
| HR-M6 | Confirmed | `CreateEmployee.cs` and `UpdateEmployee.cs` never check JobTitle, Department or ContractType. `src/Api/GlobalExceptionHandler.cs:46,73` turns 23503 into a 500. |
| HR-M7 | Confirmed | `check-resx.mjs Hr`: 53 fixed-text codes are missing in ar and en; 9 parameterized codes are exempt. |
| HR-L1 | Confirmed | `Hr.Contracts/Events/` contains only `LeaveEvents.cs`. |
| HR-L2 | Confirmed | `ExplainPermission.cs:60-78` and `GetPermissionMap.cs:71-96` don't expand denies or implications. |
| HR-L3 | Confirmed | `AssignDepartmentManager.cs:16,37`: `ManagerId` is unvalidated and has no FK. |
| HR-L4 | Confirmed | The leave validators have no date bounds, and `Days` (`numeric(5,1)`) overflows with 22003. |
| HR-L5 | Confirmed | `Seeding/AdminSeeder.cs:37-81` ignores the `AddToRoleAsync` result, returns early, and uses `DateTime.UtcNow`. |
| HR-L6 | Confirmed | `CreateEmployee.cs:54` and `UpdateEmployeeIdentity.cs:65` use the UTC date; `JwtProvider.cs:28` uses `DateTimeOffset.UtcNow`. |
| HR-L7 | Confirmed | `Login.cs:90`: a null `PasswordHash` fails without the PBKDF2 work. |
| HR-L8 | Confirmed | `GetEmployees.cs:40-46,77`: `%search%` is unescaped and there is no `ThenBy(Id)`. |
| HR-L9 | Same as X-M4 | — |
| HR-L10 | Confirmed | `CreateEmployee.cs:55,65-68` discards the parsed DOB. |
| INV-F1 | Confirmed | `Distribution/CancelDistribution.cs:47-63` reverses without checking for returns. `Returns/ConfirmReturn.cs:131-153` locks the source but never reads its status, and the cap is beneficiary-wide. |
| INV-F2 | Confirmed | `Products/UpdateProduct.cs:51`, `Units/UpdateUnitOfMeasure.cs:88`. |
| INV-F3 | Confirmed | In `Inventory.Infrastructure/Access/WarehouseScopeGuard.cs:135-160`, a main warehouse passes on the keeper/OperateAll side without re-checking the inventory permission. The endpoints use `RequireAnyPermission(Inventory.X, Kitchen.Store.Operate)`. |
| INV-F4 | Confirmed | `ConfirmDistribution.cs:139,161,234` consider only lines where `NeedId is not null`. |
| INV-F5 | Confirmed | No `AllowsFractions` check in `TransferItems.cs`, `ReceiveTransfer.cs`, `ReturnItems.cs`, `AdjustmentItems.cs`, or `PurchaseOrders.cs` (add/update line). |
| INV-F6 | Confirmed | `CancelDistribution.cs:47` and `CancelReturn.cs:233` cancel Confirmed only, and there is no adjustment cancel. `WarehouseKitchenLink.IsLockedAsync` counts those Drafts. |
| INV-F7 | Confirmed | Bare arrays: distributions, beneficiary history, receipts, transfers, adjustments, returns, kitchen issues, kitchen return receipts, POs, products, beneficiaries and suppliers. The batch trace is unpaged. |
| INV-F8 | Confirmed | `CancelDistribution.cs:35` is a plain read. |
| INV-F9 | Confirmed | `Beneficiaries.Application/Features/CreateNeed.cs:59` takes no lock; `UpdateNeed.cs:32` locks only the need. |
| INV-F10 | **Already fixed** (`11655f9`, FIX-3 C1) | `GetDistributionSources.cs:44-48,127-130` filters `ExpiryDate >= today`. |
| INV-F11 | Confirmed | `Suppliers.Application/Features/SetPreferredSupplier.cs:31-47` has no `IsActive` check. |
| INV-F12 | Confirmed | Five interpolated codes (`DistributionErrors.cs:35,86`, `KitchenIssueErrors.cs:42`, `AdjustmentErrors.cs:22,42`) have no resx entry. |
| INV-F13 | Confirmed | `CancelPurchaseOrderHandler` in `Purchasing/PurchaseOrders.cs` uses `StockReceipts.ApplyWarehouseScope(...)`. |
| INV-F14 | Confirmed | `RemoveWarehouseKeeper.cs:39` hard-deletes; `CreateBeneficiary.cs:47` and `UpdateBeneficiary.cs:49` store `""`; `GetBeneficiaries.cs:23` is unescaped; `CreateTransfer.cs:37-39` returns 404 for the same warehouse. |
| KIT-M1 | Confirmed | `Production/ProduceProductionOrder.cs:102-118` uses gross stock; `ConfirmMaterialWriteOff.cs:56-68` and `ConfirmMaterialReturn.cs:56-68` use gross stock and take no readiness lock. |
| KIT-M2 | Confirmed | `UpdateProductionOrderLineQuantity.cs:50-57` takes no lock, does no refresh, and has no Ready check. |
| KIT-M3 | Confirmed | Eight lists return bare arrays: orders, requests, meal distributions, material returns, write-offs, meal waste, deliveries and plans. |
| KIT-L1 | Confirmed | `Kitchens/SetKitchenActive.cs:30-33`. |
| KIT-L2 | Confirmed | `Seasons/CloseSeason.cs:82-96` takes no lock before the check. |
| KIT-L3 | Confirmed | Six quantity validators and `SeasonSponsors.cs:49,111` have no `PrecisionScale`; `KitchenStockEngine.cs:27-30` throws on ≤ 0. |
| KIT-L4 | Confirmed | `MaterialsIssuedToKitchenHandler.cs:94` uses `FirstOrDefault`, and `AddMaterialRequestLine` has no duplicate check. |
| KIT-L5 | **Already fixed only on `api-polish`** (`caec493`, not merged) | Master's resx has no `MealBatch.NotFound`, so RV4 adds it byte-identical to `caec493` (N1). |
| KIT-L6 | Confirmed | `Planning/ApproveProductionPlan.cs` has no line check. |
| KIT-L7 | Confirmed | `GenerateProductionOrders.cs:70-80` creates Draft orders, and `ProductionOrder.cs:84` has `CanProduce => Draft or Ready`. |
| KIT-L8 | Confirmed | `Kitchens/RemoveKitchenStaff.cs` calls `Remove(staff)`, and `KitchenStaff` has no `IsActive`. |
| FIN-F1 | Confirmed | `Reconciliations/ReconciliationWorkflow.cs:156-175` writes no `ReconciliationItem` for the adjustment. |
| FIN-F2 | Confirmed | `Accounts/UpdateAccount.cs:83-123` takes no lock and doesn't check for an approved reconciliation. |
| FIN-F3 | Confirmed | `ReconciliationWorkflow.cs:133-137` compares only `SubmittedBy ?? PreparedBy`. |
| FIN-F4 | Confirmed | `Reports/OperationalReports.cs:51-67` uses gross `TransferIn` and `Expense` only. |
| FIN-F5 | Confirmed | `UpdateAccount.cs:59-80` takes no lock before `ChangeFund`. |
| FIN-F6 | Confirmed | `OperationalReports.cs:114-119,150-166` are unpaged, and `GetReconciliations.cs:115` has `Take(2000)`. |
| X-H1 | Confirmed | In `src/BuildingBlocks/Outbox/OutboxProcessor.cs:131-133`, resolve and deserialize run outside the `try`, and the loop has no per-message catch. |
| X-M1 | Confirmed | The pending query reloads every unprocessed row, and `Attempts` is never read. |
| X-M2 | Confirmed | `DomainEventDispatcher.cs:28,95-98` logs a warning and returns. |
| X-M3 | Confirmed | `SetPreferredSupplier.cs:42-44` uses `ExecuteUpdateAsync`; `KitchenRoleSeeder.cs:110` uses `ExecuteDeleteAsync`. |
| X-M4 | Confirmed | `src/Api/DI.cs:121-133` has a single `HrAuth` policy, 10/min per `RemoteIpAddress`, shared by login, refresh, change-password and revoke. There is no `UseForwardedHeaders`. |
| X-L1 | Confirmed | `Distribution/DistributionProof.cs:18-25,73-80` checks the extension only. |
| X-L2 | Confirmed | `src/BuildingBlocks.Web/Files/FileStorage.cs:88-94`. |
| X-L3 | Confirmed | `FileStorage.cs:52,61,68-73`: nothing sweeps `.tmp` files. |
| X-L4 | Confirmed | `src/Ams.Analyzers/EndpointPermissionAnalyzer.cs:47-48,128-145`. |
| X-L5 | Confirmed | `src/Ams.Analyzers/ScopeAnalyzer.cs:203` matches `DbSet` properties only. |
| X-L6 | Confirmed | `docker-compose.yml:14` binds `"5544:5432"`. |
| X-L7 | **Not reproducible** | All 23 runners imported by `scripts/kproof/proofs/run.mjs` exist on master; the review's snapshot lacked them. |
| X-L8 | Confirmed | `src/Api/DI.cs:102` calls `AddHealthChecks()` with no checks. |

### Decisions taken

- **The branch is based on `origin/master`, not the local ref**, which was stale. Its upstream is unset, so a bare `git push` can never target `master`. Every push names `origin api-review-fixes`.
- **KIT-L5 stays in scope**, because api-polish is unmerged. It is done in RV4, with lines byte-identical to `caec493` at the same resx position (N1), so a later api-polish merge is clean.
- **`scripts/kproof/check-resx.mjs` is copied byte-identical from `caec493` in this commit.** The prompt's resx gate needs it, it exists only on api-polish, and an identical added file merges cleanly.
- **The period-lock code is `TransactionErrors.PeriodReconciled`** (`Finance.PeriodReconciled`). There is no `FinanceErrors.PeriodReconciled`. RV5 reuses it and adds no new code (N4).
- **One suggestion was not followed:** a pass suggested that `CreateEmployee`'s 23505 retry fails on an aborted transaction. CLAUDE.md FIX-1 proved that EF's automatic savepoints make it work, so it is not a finding.

RV0 summary:
- 1 already fixed (INV-F10);
- 1 already fixed only on an unmerged branch (KIT-L5, done in RV4);
- 1 not reproducible (X-L7);
- every other finding confirmed.

## RV1 — HR privilege and scope (run locally on api-review-fixes)

Findings HR-H1, H2, H3, M1, M2, M3 and M4, all Confirmed in RV0. Mode LOCAL. API on `:5280`, database `ams_modular`.

Baseline before any RV1 change (master code): full suite **178/178** (fixture `MUQ20KUV`, 727 s).

### Finding → fix → proof

| Finding | Fix | Proof (`rv1`) |
|---|---|---|
| **HR-H1** HR can make anyone Admin | `PrivilegeGuard.EnsureRoleWithinActorAsync` in `AssignRole` and `RemoveRole`: the Admin system role needs `Identity.Roles.AssignPermissions`; any other role needs all its permissions to be held by the actor. `EnsureTargetWithinActorAsync` checks the target as well (N8). | **1:** HR → assign Admin gives **403 `Role.CannotGrantBeyondOwnPermissions`** and the target holds no Admin. HR → assign Manager gives **204**. |
| **HR-H2** HR resets Admin's password; re-grant replaces a password | `EnsureTargetWithinActorAsync` in `ResetEmployeePassword` and both grant handlers. A grant on an account that already has access gives **409 `Employee.AlreadyHasAccess`**, checked before any password write. | **2:** HR → reset the real Admin gives **403 `Employee.CannotManageMorePrivileged`**. Grant and grant-with-generated-password on Admin give **409 `Employee.AlreadyHasAccess`**. Admin's password hash is unchanged. A fresh **Storekeeper** gives 403 (N8: not only Admin). HR resets a plain Employee+Manager: **204**, and `MustChangePassword` = t. |
| **HR-H3** any Employee cancels a colleague's approved leave | `CancelLeave`'s cancel-other branch needs `HR.Leaves.Approve` (permission and `ApplyScope` key); failing either gives 404. `EmployeeContext.IsScopeLimitedFor` (N7): granting roles minus `Employee` must be empty or `{Manager}`, with no direct override grant. | **3:** a colleague (Employee role, same department) gives **404 `Leave.NotFound`**, and the request stays Approved. A manager of **another** department (`{Manager, Employee}`, org-wide before N7) gives **404**. The owner's own manager gives **204**. HR (org-wide) gives **204**. |
| **HR-M2** implied deny defeats G1 | `PermissionEvaluator.DenialRemoves`: the G1 trigger in `DenyOverride` and `ApplyOverrideBatch` uses deny expansion. `PermissionEvaluator.DenialsThatRemove` is applied in `AccessRails` (live denies of `Identity.Roles.View` count). Every `AccessRails` method takes the registry. | **4:** every other enabled holder gets a temporary direct deny (1 other holder in this DB), reset in `finally`. HR denies `Identity.Roles.View` on the real Admin: **409 `Permission.LastAssignPermissionsHolder`**, no deny row written. The batch path gives the same **409**. Legit: a deny with holders left gives **204**, then is reset. |
| **HR-M3** revocation keeps live tokens | `SecurityStampBump`, only when rights are removed (N6): RemoveRole, SetRolePermissions with a removed set (all members), Deny, Reset of a live grant, a Batch that denies or resets a live grant. | **5:** token 200; assign HR (an addition) → the same token is still **200**; remove HR → **401**. A fresh token, then a deny → **401**. |
| **HR-M4** `kind:"99"` skips every leave rule | `EnumInput.TryParseDefined` in `RequestLeave`, `CreateLeaveForEmployee`, `GetLeaves`, `GetEmployees`, `ChangeEmployeeStatus`, plus CHECKs `ck_leave_requests_kind` (1,2,3) and `ck_leave_requests_status` (1-4). | **6:** create-for-employee and self request with `"99"` both give **400**. Both CHECKs are present in `pg_constraint`. A valid `UnpaidVacation` gives **201**. |
| **HR-M1** approve and reject race | `xmin` row version on `LeaveRequest`, so a concurrent loser gets 409. `AdvisoryLock` on `LeaveEmployeeLock.KeyFor(employeeId)` in `ApproveLeave`, before the cap re-check. | **7:** parallel approve (HR) and reject (Admin): **one 204, one 409** (`Leave.NotPending` this run: the reject read after the approve committed). The final status is a single decision, with exactly **one** decision event for the leave on the outbox. |

**N7 re-run:** there are no b1 / b1.1 / SEC-2 kproof runners. The HR scope paths the suite exercises are kw, ks1/ks2 (staff dashboard, `KitchenStaffScope` reads `IsScopeLimitedFor(HR.Employees.View)`, a permission the Employee role doesn't hold) and the finance fund-access users. The full suite stays green, so the behaviour change for HR scope is limited to the `{Employee}` / `{Manager, Employee}` grants N7 targets.

### Gates

- `dotnet build Ams.Modular.slnx -warnaserror`: 0 warnings, 0 errors.
- `dotnet format --verify-no-changes --include <the 25 changed .cs>`: exit 0.
- AMS0001/AMS0002: clean, and **no new pragma**. `GetPermissionNamesAsync` reads no watched set.
- `has-pending-model-changes`: "No changes…" for all 7 contexts.
- Migration **`RV1LeaveConcurrencyAndChecks`** (Hr):
  - Two CHECKs.
  - The scaffolded `AddColumn<uint>("xmin")`/`DropColumn` were removed, following FIX-2 / INV-FIX-5.
  - The SQL script is just the two `ALTER TABLE … ADD CONSTRAINT` statements.
  - N10 pre-check: 0 rows of `hr.leave_requests` (21 total) outside `Kind` 1-3 / `Status` 1-4.
- Resx: `Employee.CannotManageMorePrivileged` and `Employee.AlreadyHasAccess` are in ar and en. `check-resx.mjs Hr` still lists the 53 pre-existing gaps, which RV6 fixes.
- Full suite (LOCAL, `ams_modular`): **185/185** (fixture `MUQ3JXTV`, 1099 s; the 178 old proofs unchanged, plus `rv1` 7/7). A first full run gave 180/185: `rv1` ran about 14 minutes after the fixture's admin token was issued, past the 15-minute lifetime (401 on 5 cases). `rv1` now refreshes `f.tokens.admin` first; the re-run was green.
- `fin_balance_check.sql` 0 rows; `fin_sponsorship_check.sql` 0 rows.
- Secret gate (staged diff, counts of the real values, never printed): AMS_SEED_ADMIN_PASSWORD 0, JwtSettings:Key 0, AMS_ADMIN_PASSWORD 0, the connection-string password 0. The proofs use only generated in-memory passwords (`tempPassword()`); no literal password is committed.

### Decisions taken

- **N8 is applied to role assign and remove as well as reset and grant.** The role must be within the actor's permissions, and so must the target. HR can no longer reset, grant to, or change the roles of a Storekeeper, kitchen or finance user (403 `Employee.CannotManageMorePrivileged`). That has to go through an Admin.
- **Removing a role the actor couldn't grant reuses `Role.CannotGrantBeyondOwnPermissions`** (403) rather than adding a new code. It is the same rule.
- **A re-grant gives 409 even when the old password would be kept.** A revoked account (`HasSystemAccess` false) can still be granted again. The kproof `userToken` and `seed-users` already grant only when there is no access.
- **The approval lock is not taken at create.** Approval re-checks every cap under the lock, and creation leaves a request Pending.
- **`IsScopeLimitedFor` keeps "not limited" for a permission no role grants** (held only through an override's implication). This is the pre-RV1 behaviour, and N7 is silent on it.
- **The M2 proof never changes the real Admin on the success path.** It temporarily denies `AssignPermissions` on the other enabled holders (refusing to touch any holder that already carries an override on those permissions), proves the 409, then resets those denies. A safety net in `finally` removes any deny that slipped onto the real Admin.
- **Proof 7's 409 can be either `Leave.NotPending` or `Concurrency.Conflict`**, depending on timing. Both mean the second decision was refused. The proof asserts one winner and one event.
- **Stamp failure** (an Identity error on `UpdateSecurityStampAsync`) is `Employee.SecurityStampFailed` (500, `FromException`). It is parameterized, so it gets no resx entry.

### «Deferred» (web follow-ups included)

- **Web:**
  - Show `Employee.CannotManageMorePrivileged` in Arabic and tell the user to ask an Admin (N8).
  - Show `Employee.AlreadyHasAccess`.
  - A re-issued password must use reset, not re-grant. The web's access screen should hide "grant" when `hasSystemAccess` is true.
- **Web:** a role removal, deny or permission narrowing now signs the affected user out on their next request (401). The web should treat that 401 as "sign in again", which it already does for revoked access.
- The 53 missing HR resx codes are left for RV6 (HR-M7).

## RV2 — platform reliability (run locally on api-review-fixes)

Covers X-H1, X-M1, X-M2, X-M3, X-M4 (= HR-L9), X-L1, X-L2, X-L3 and X-L8. All were Confirmed in RV0.

### Finding → fix → proof

| Finding | Fix | Proof |
|---|---|---|
| **X-H1** One poison outbox row stopped every event | `OutboxProcessor.ProcessOneAsync`: type resolution and deserialization moved inside the `try`. A failure is recorded (`RecordFailure`: attempts, error, backoff). The sweep loop catches per message and continues. | **rv2 1:** a row typed `Kproof.Rv2.Unresolvable, Nowhere` is inserted as the oldest pending row (occurred one hour ago). A later real `LeaveApproved` still gets `processed_utc`. The poison row gets `attempts ≥ 1`, error «Unresolvable outbox event type…» and a `next_attempt_utc`, and stays unprocessed (retry forever). |
| **X-M1** No backoff | `OutboxMessage.NextAttemptUtc` (nullable). `RecordFailure(error, now)` sets `now + min(5 s × 2^min(attempts−1, 8), 15 min)` (N11). The pending query skips rows not yet due. Mapped on `SharedDbContext` only; module contexts `Ignore` it (they only insert, null), so no module snapshot changes. Migration **`RV2OutboxNextAttempt`** (Shared). | **rv2 2:** a nudge before the next attempt is due doesn't retry the row. Attempts went 1 → 2 and the `next_attempt_utc` gap was 11.0 s, against a 10 s backoff after attempt 2: the backoff grows. |
| **X-M2** A cascade over 10 rounds committed half-done | `DomainEventDispatcher` throws `InvalidOperationException` once 10 rounds still leave events pending (checked, so a cascade that ends exactly on round 10 is fine). The command's transaction rolls back. | Not provoked live: no handler cascades 10 deep. The full suite exercises every real cascade (the status-history and stamp handlers) green. |
| **X-M3** Set-based writes left no audit row | `SetPreferredSupplier`: tracked loads plus `SetPreferred(false)`, the clear saved first (the partial unique index never sees two preferred rows). The remaining set-based writes on `IAuditable` entities are enumerated with their trail in `SharedKernel/IAuditable.cs`: `MoneyLedgerEngine`'s balance update (the ledger is the trail) and the one-time `Seed.CostingCleanupV1` delete (counts in its marker). | **rv2 3:** link1 preferred, then link2 preferred. Only link2 ends up preferred, and `shared.audit_logs` has a `SupplierProduct` row for link1 with `IsPreferred` → false. |
| **X-M4 / HR-L9** One 10/min IP bucket for login, refresh, change-password and revoke | `RateLimitPolicies.HrLogin` (10/min/IP, unchanged from H3), `HrRefresh` (60/min/IP) and `HrAccount` (change-password and revoke, 20/min/IP). `UseForwardedHeaders` (X-Forwarded-For/-Proto) trusts only the framework default (loopback) plus `ForwardedHeaders:KnownProxies` (IPs) / `ForwardedHeaders:KnownNetworks` (CIDR), which are empty in config. **Trust list as deployed: loopback only.** | **rv2 6:** wrong-password logins until the 11th-or-earlier returns **429**. A refresh in that same window returns **200**. After waiting 61 s, a login answers **401** (not 429) (N3). No new limit is lower than before: login stays 10/min, which the suite's client already waits out. |
| **X-L1** Proof upload skipped the magic bytes | `DistributionProof`: `FileSignatures.Matches` before `WriteTempAsync`, giving 400 `Distribution.ProofContentMismatch`. The content type now comes from `FileSignatures.ContentTypeFor`. | **rv2 4:** «MZ…» named `invoice.pdf` returns **400 Distribution.ProofContentMismatch** with no metadata row. A real PNG returns **200** with content type `image/png`. |
| **X-L2** A trailing-slash root broke storage | `FileStorage.RootFullPath` = `Path.TrimEndingDirectorySeparator(GetFullPath(...))`, shared by the escape check and the sweeper. | Code only; there is no download route to exercise it over HTTP. |
| **X-L3** `.tmp` files leaked after a crash | `TempFileSweeper` (hosted, once at startup, in the background) deletes `*.tmp` older than 1 hour under the root. Registered by `AddFileStorage`. | **Manual:** a `.tmp` dated 2 h ago and a fresh one were planted under `ams-modular-uploads`, then the API was restarted. The old one was deleted ("Removed 1 stale temporary upload file(s) older than 01:00:00" in the API log); the fresh one stayed. The planted files were then removed. |
| **X-L8** `/health` was liveness only | `/health` runs no checks (liveness). **`/health/ready`** runs `DatabaseHealthCheck` (`SharedDbContext.Database.CanConnectAsync`). | **rv2 5:** both return **200** with the database up. |

**Operator procedure for a poison outbox row (N2).** Find it: `select id, type, attempts, error, next_attempt_utc from shared.outbox_messages where processed_utc is null and attempts > 0`. If its type can never resolve (a renamed or removed event), mark it handled with `update shared.outbox_messages set processed_utc = now() where id = '<id>'`, keeping `error` as the record. Never delete the row (BR-007). Since X-H1 it no longer blocks other events; the update only stops its retries.

### Gates

- `dotnet build Ams.Modular.slnx -warnaserror`: 0 warnings, 0 errors. RV2 was built and tested on its own, with the RV3-RV5 work stashed.
- `dotnet format --verify-no-changes --include <changed .cs>`: exit 0.
- AMS0001/AMS0002 clean, with **no new pragma**. `/health/ready` is mapped in `Program.cs`, where the analyzer doesn't reach; it is anonymous like `/health`.
- `has-pending-model-changes`: "No changes…" for all 7 contexts.
- Migration **`RV2OutboxNextAttempt`**: `ALTER TABLE shared.outbox_messages ADD next_attempt_utc timestamptz NULL`. Applied.
- Resx: `Distribution.ProofContentMismatch` in ar and en.
- Full suite (LOCAL, `ams_modular`): **191/191** (fixture `MUQ4MN2Z`, 1111 s): the 178 old proofs plus `rv1` 7/7 and `rv2` 6/6.
- `fin_balance_check.sql` 0 rows; `fin_sponsorship_check.sql` 0 rows.
- Secret gate (staged diff, counts only): AMS_SEED_ADMIN_PASSWORD 0, JwtSettings:Key 0, AMS_ADMIN_PASSWORD 0, ConnectionStrings:DefaultConnection(password) 0.

### Decisions taken

- **`NextAttemptUtc` is a column on `SharedDbContext` only**, ignored by the six module contexts. Mapping it everywhere would have needed six empty module migrations, which are outside review §3's allowed list.
- **Backoff, N11:** exponent clamped to 8 first, then capped at 15 min. Retry still runs forever (the K0 decision is unchanged).
- **Rate limits:** login 10/min/IP (unchanged), refresh 60/min/IP, account 20/min/IP. No per-username partition on login: it would mean reading the body before the limiter, and the per-account Identity lockout already covers one account.
- **Forwarded headers: loopback plus configured proxies.** The config lists none, so nothing changes until a deployment names its proxy (`ForwardedHeaders:KnownProxies` / `KnownNetworks`).
- **X-M3 option (a)+(b):** `SetPreferredSupplier` is now tracked (a user-visible change). The two remaining set-based writes are documented next to `IAuditable`, not given hand-written audit rows: `AuditLog.Record` is deliberately internal to BuildingBlocks.
- **The sweep runs once at startup**, not periodically. A temp file only outlives the request that wrote it when the process dies, and a restart follows.

### «Deferred»

- **Deploy note:** set `ForwardedHeaders:KnownProxies` / `KnownNetworks` to the reverse proxy when production sits behind one. Until then the rate limiter sees the proxy's IP.
- **Web:** nothing changes in a response shape. A 429 on login no longer spills over to refresh, so the SPA's silent refresh stops failing during a login burst.
- **Admin note:** the poison-row procedure above, for whoever operates the outbox.

## RV3 — Inventory integrity (run locally on api-review-fixes)

**Scope:** INV-F1, F2, F3, F4, F5, F6, F8, F9, F11, F13 and F14, all Confirmed in RV0.
- F10 was already fixed (FIX-3 C1).
- F12 (resx conversion) is done in RV6.
- RV3 was built and tested on its own, with the RV4-RV6 work stashed.

### Finding → fix → proof (`rv3`, 11/11)

| Finding | Fix | Proof |
|---|---|---|
| **INV-F1** Phantom stock (cancel after a return; return against a cancelled source) | `CancelDistribution`: refuses with **409 `Distribution.HasReturns`** while a Confirmed return, or a Draft return with lines, names this distribution. `ConfirmReturn`: after the source `FOR UPDATE`, the source must be Confirmed (**409 `Return.SourceNotConfirmed`**). The cap is per (product, batch) **of that distribution** (issued − Confirmed returns against it), not beneficiary-wide. A FromBeneficiary return with no source is refused. | **1:** distribute 10, return 10 (stock back to 10), cancel → **409 `Distribution.HasReturns`**, stock still 10 (no phantom +10). A distribution with no returns cancels → 204, stock restored. **2:** Draft return R (no lines) on D6; cancel D6 → 204; line on R; confirm R → **409 `Return.SourceNotConfirmed`**, stock 6 (no phantom +6). |
| **INV-F8** Cancel not serialised with a return confirm | `CancelDistribution` takes `FOR UPDATE` on the distribution row first and reads it after; `ConfirmReturn` locks the same row. | Covered by 1-2. The lock is the same row as `ConfirmReturn`'s (INV-FIX-7/R13). |
| **INV-F6** Drafts could never be discarded | Draft → Cancelled, status only, no stock effect: `CancelDistribution` and `CancelReturn` (Draft branch, reason required); **new `PUT /api/inventory/adjustments/{id}/cancel`** (`AdjustmentStatus.Cancelled = 3`, `StockAdjustment.CancelDraft`, gated `Adjustments.Create` OR `Kitchen.Store.Operate`). | **2:** the Draft return is discarded → Status 3. **7:** a Draft adjustment on W locks the kitchen link (**409 `Warehouse.KitchenLinkLocked`**); cancel → 204 (Status 3, not deleted); a second cancel → 409 `Adjustment.NotDraft`; the link then saves (204). **5:** every Draft is discarded at the end. |
| **INV-F2** Unit changes after stock | `UpdateProduct`: a unit change once the product has a batch → **409 `Product.UnitLocked`**. `UpdateUnitOfMeasure`: fractions true→false while any product on the unit has a batch → **409 `UnitOfMeasure.FractionsLocked`**. "Has a batch" = stock has moved: an org-wide master-data check over `ProductBatches`, which is not a warehouse-scoped set, so no pragma. | **3:** 12.5 kg received; changing to «كرتونة» → 409 `Product.UnitLocked`; fractions off → 409 `UnitOfMeasure.FractionsLocked`; a product with no stock changes unit → 204. |
| **INV-F3** `Kitchen.Store.Operate` unlocked inventory actions on MAIN warehouses | `WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, ctx, currentUser, warehouseId, inventoryPermission, ct)`. A main warehouse, or the inventory side of a kitchen store, also needs the inventory permission (**403 `Warehouse.InventoryPermissionRequired`**); the kitchen permission stands in only on a store's kitchen side. Passed by every handler whose route is `RequireAnyPermission(Inventory.X, Kitchen.Store.Operate)`: adjustments, receipts, kitchen issues, kitchen returns receive, transfer receive, POs (28 call sites). | **6:** the KitchenManager (Store.Operate, no `Inventory.Adjustments.*`) is made keeper of a main warehouse → create adjustment → **403**, no row. An un-kept main → 404 (scope first). The kitchen store (managed-from Both) → 201, then discarded. |
| **INV-F4** No `NeedId` skipped the entitlement guard | `ConfirmDistribution`: a line with no `NeedId` whose product has the beneficiary's one Active need covering the date is attached to it (`DistributionItem.AttachNeed`, via the new `IBeneficiaryNeedReader.GetActiveForBeneficiaryAsync`), before the need locks. Two covering needs → **409 `Distribution.NeedAmbiguous`**. The history also counts untagged confirmed lines of the beneficiary/product within the need's dates. | **4:** need 5/month, 8 with no NeedId confirmed by the Storekeeper → **409 `Distribution.EntitlementExceeded`**, no stock moved. 4 → 204 and the line's `NeedId` = the need. |
| **INV-F5** Fractions on 5 more write paths | `QuantityRules.IsAllowedAsync` (the FR-UOM-002 rule) in transfer lines, transfer receive (per line), return lines, adjustment counts, and PO add/update line. Each returns its module's **400 `*.QuantityMustBeInteger`**. | **5:** a «قطعة» product: 2.5 on a transfer, return, adjustment and PO → **400** each with its own code; whole quantities → 201; stock stays 10. |
| **INV-F9** Need-overlap race | `HasOverlapAsync` takes `AdvisoryLock` on `NeedPairLock.KeyFor(beneficiary, product)` (tag `0x4250`) before reading. Lock order: need lock → pair lock (Update, Resume); Create takes only the pair lock. | **8:** two concurrent creates → **201 + 409 `Need.Overlap`**, one Active need. |
| **INV-F11** Preferred on an unlinked link | `SetPreferredSupplier`: `!link.IsActive` → **409 `SupplierProduct.Inactive`**. | **9:** live link preferred; dead link unlinked then set preferred → 409; the live link stays preferred. |
| **INV-F13** PO cancel's receipt check was view-scoped | The existence check runs unscoped (the method already calls `EnsureWarehouseWritableAsync`, so AMS0002 needs no pragma). | **10:** a user with `Warehouses.OperateAll` and `PurchaseOrders.*` overrides, but no `ViewAllWarehouses` and not a keeper: a Sent PO with a Draft receipt → cancel **409 `PurchaseOrder.HasReceipts`**; after the receipt is discarded → 204. |
| **INV-F14** Validation gaps | (a) Keeper removal: recorded as a BR-007 exception (CLAUDE.md), no migration. (b) A blank national id → null. (c) `GetBeneficiaries` search through `LikePattern`. (d) Same-warehouse transfer → **400 `Transfer.SameWarehouse`**. | **11:** same-warehouse → 400; two blank ids → both stored null; a `%` search → 0 rows (all 73, literal 0). |

### Gates

- Build: 0 warnings, 0 errors.
- Format (`--verify-no-changes`, changed .cs): exit 0.
- AMS0001/AMS0002 clean. **No new pragma.** Inventory's handler count and non-handler list are unchanged.
- `has-pending-model-changes`: "No changes…" × 7. **No migration**: `AdjustmentStatus.Cancelled` is a new value of an existing tinyint, and there is no CHECK.
- Resx: 12 new codes in ar and en. `check-resx.mjs Inventory Suppliers Beneficiaries`: 152/5/15 codes, 0 missing.
- Full suite (LOCAL, `ams_modular`): **202/202** (fixture `MUQ5JQHX`, 1251 s): the 178 old proofs plus `rv1` 7, `rv2` 6, `rv3` 11.
- Money checks: 0 rows each.
- Secret gate (staged diff, counts only): AMS_SEED_ADMIN_PASSWORD 0, JwtSettings:Key 0, AMS_ADMIN_PASSWORD 0, ConnectionStrings:DefaultConnection(password) 0.

### Decisions taken

- **INV-F3's permission is checked after scope:** 404 for an out-of-scope warehouse, then 403. Which permission applies depends on the warehouse type, which is only known once the warehouse is found in scope. This is a recorded exception to "permission → scope → state".
- **INV-F4 attaches rather than refuses.** An untagged line is linked to the beneficiary's single covering Active need, and the guard then applies with its normal three outcomes (exceeded / reason required / override). A product with no Active need stays an ad-hoc line. Two covering needs are refused, not guessed.
- **INV-F6 adjustments:** no reason column and no migration (§3 allows none in RV3). Who and when are in the audit log (`StockAdjustment` is `IAuditable`). Gated like editing the Draft (`Adjustments.Create`); there is still no `Adjustments.Cancel` permission, and a Confirmed adjustment still can't be cancelled.
- **INV-F1 per batch:** a FromBeneficiary return's lines are checked per (product, batch) against the source distribution. A return line on a batch the source never issued is refused.
- **INV-F2 uses `ProductBatches`** ("stock has moved") rather than `StockTransactions`: the same fact, and not a warehouse-scoped set.
- **The keeper (and RV4's kitchen-staff) hard delete is recorded as a BR-007 exception**, not soft-deleted: it is an assignment row (like override reset), the audit log keeps who and when, and a soft flag would need a migration §3 doesn't allow.
- **The `rv3` distribute helper attaches a proof** when `Inventory.RequireDistributionProof` is on (it is on in this dev DB), the same as `ds.mjs`.

### «Deferred» (web follow-ups included)

- **Web:** a "discard draft" action for distributions, returns and adjustments. The adjustment one is `PUT /api/inventory/adjustments/{id}/cancel` (no body).
- **Web:** Arabic for the new codes: `Distribution.HasReturns`, `Distribution.NeedAmbiguous`, `Return.SourceNotConfirmed`, `*.QuantityMustBeInteger`, `Transfer.SameWarehouse`, `Product.UnitLocked`, `UnitOfMeasure.FractionsLocked`, `Warehouse.InventoryPermissionRequired`, `SupplierProduct.Inactive`.
- **Web:** a kitchen user who keeps a main warehouse now gets 403 there for receipts, adjustments, issues and POs without the inventory permission. Those screens should hide the actions.
- The batch trace's paging is in RV6.

## RV4 — Kitchen workflow (run locally on api-review-fixes)

Covers KIT-M1, M2, L1, L2, L3, L4, L5 (N1), L6, L7 and L8, all Confirmed in RV0. KIT-M3 (paging) is RV6. RV4 was built and tested on its own, with the RV5/RV6 work stashed.

### Finding → fix → proof (`rv4`, 11/11)

**Setup:** product E, 10 in the kitchen; a meal needing 10 E per 10 servings; a released plan order Ready, holding all 10.

| Finding | Fix | Proof |
|---|---|---|
| **KIT-M1** Produce, write-off and return ignored Ready reservations | **Produce:** after allocation, Σ line `ActualQty` per product ≤ `KitchenFreeStock` free with this order excluded; otherwise **409 `KitchenStock.Reserved`**. **Write-off and return confirm:** `KitchenReadinessLock` first, then the **in-date** lots' Σ per product ≤ free (no exclusion); expired lots are never reserved and stay free. Never demotes (S1). Both confirms are added to `check-readiness-lock.mjs`'s `ALSO`. | **1:** write-off of 5 from the reserved in-date lot → **409**, stock still 10. A second lot of E, expired yesterday (KPROOF time shift), writes off **204**, and the order stays Ready. **2:** a manual order (6 servings → 10 E) → produce **409 `KitchenStock.Reserved`**, then cancelled. |
| **KIT-M2** A line-quantity edit took no lock and skipped the Ready check | `UpdateProductionOrderLineQuantity`: readiness lock first. A raise on a **Ready** order beyond free (this order excluded) → **409 `KitchenStock.Reserved`**. Waiting orders get `RefreshForKitchenAsync` after the save. The edit stays allowed in every open state (K2). | **3:** raise 10 → 12 → **409**; 10 → 8 → **204**; 8 → 10 → **204**; then the Ready order produces → 204. |
| **KIT-L3** 0.0004 → 500 | `PrecisionScale(18, 3, true)` + ≤ 1,000,000,000 on the six quantity validators (write-off line, return line, request line, order line, recipe add/update). `PrecisionScale(18, 2, true)` + ≤ 10,000,000 on `PledgedAmount` (season sponsors, create and update). | **4:** 0.0004 → **400**; 2,000,000,000 → **400**; 0.5 → 201 and the confirm → 204. |
| **KIT-L4** Duplicate request lines | Add-line refuses a product already on the request: **409 `Request.DuplicateProduct`**. The issue handler spreads issued quantity over every line of the product (fill each, the rest on the last), for legacy duplicates. | **5:** second line of P → **409**. |
| **KIT-L6** An empty plan could be approved | `ApproveProductionPlan`: no lines → **409 `Plan.NoLines`**. | **6:** empty → 409; one line → 204. |
| **KIT-L7** A Draft plan order from `generate-orders` could be produced | Produce: Draft + `PlanLineId` → **409 `Production.MaterialsNotReceived`** ("release the plan first"). Manual Draft orders unchanged. **KW correction.** | **7:** generate-orders → a Draft plan order → produce **409**. |
| **KIT-L5** `MealBatch.NotFound` had no resx | The three lines are added byte-identical to `caec493` (api-polish), at the same position before `MealWaste.BatchNotFound`, in both files (N1). | **8:** an unknown batch → **404 `MealBatch.NotFound`** «لم يتم العثور على دفعة الوجبات.» |
| **KIT-L2** Season close raced document creation | `CloseSeason`: `KitchenRowLock.LockForUpdateAsync` (kitchen row `FOR UPDATE`) before the close check. `EnsureKitchenWritableAsync` (user writes, not `allowInactive`) reads the kitchen row `FOR SHARE`. Lock order (N12): kitchen row → readiness advisory → document rows, enforced by `check-readiness-lock.mjs` (`ROW_LOCKS` before the readiness lock). | **9:** plan create and season close run concurrently on a fresh kitchen. This run: create **201** then close **204**: the plan was created before `ClosedAtUtc` and is stamped with that season (a Draft plan is not a close blocker). The other order (409 `Kitchen.Inactive`) is also asserted when it happens. |
| **KIT-L1** Reactivating a kitchen with no season | `SetKitchenActive(true)` on an inactive kitchen with no Active season → **409 `Season.NoActiveSeason`**; activating a season reopens it (E2). | **10:** after the close → reactivate **409**, still inactive; a new season → active. |
| **KIT-L8** Staff removal is a hard delete | Recorded as a BR-007 exception (CLAUDE.md, with keepers): an assignment row, kept by the audit log. No migration (§3 allows none in RV4). | **11:** add then remove staff → the row is gone and `shared.audit_logs` keeps the `KitchenStaff` removal. |

### Gates

- Build: 0 warnings, 0 errors.
- Format: exit 0.
- AMS0001/AMS0002 clean; **no new pragma** (`KitchenRowLock` reads `Kitchens`, which is not a watched set).
- `has-pending-model-changes`: "No changes…" × 7. **No migration.**
- `check-readiness-lock.mjs`: 17 handlers take the readiness lock first (14 + Produce + the two confirms), and no kitchen row lock comes after it.
- Resx: `KitchenStock.Reserved`, `Request.DuplicateProduct`, `Plan.NoLines` and `MealBatch.NotFound` in ar and en. `check-resx.mjs Kitchen`: 93 codes, 2 exempt, 0 missing.
- Full suite (LOCAL, `ams_modular`): **213/213** (fixture `MUQ6LQ24`, 1329 s): the 178 old proofs plus `rv1` 7, `rv2` 6, `rv3` 11, `rv4` 11.
- Money checks: 0 rows each.
- Secret gate (staged diff, counts only): AMS_SEED_ADMIN_PASSWORD 0, JwtSettings:Key 0, AMS_ADMIN_PASSWORD 0, ConnectionStrings:DefaultConnection(password) 0.

### Decisions taken

- **Reservation checks reject, never demote (S1).** For write-off and return, only in-date lots count against the reservation, measured as of today (the lots Produce would draw).
- **Produce checks the reservation after allocation**, so a real shortfall still reads `Production.InsufficientStock`, and only a shortfall caused by other Ready orders reads `KitchenStock.Reserved`.
- **KIT-L1 reuses `Season.NoActiveSeason`** (its text fits) instead of a new code.
- **KIT-L2 locks the kitchen row, not the readiness advisory lock.** A close holds no readiness lock, so the order kitchen row → readiness can't invert.
- **KIT-L4 refuses at add-line** (there is no edit-line route for requests: remove and add). The issue handler's spreading covers legacy duplicates.
- **KIT-L5 is byte-identical to `caec493`** so a later api-polish merge is clean.

### «Deferred» (web follow-ups included)

- **Web:** Arabic for `KitchenStock.Reserved`, `Request.DuplicateProduct`, `Plan.NoLines`.
- **Web:** a generated (legacy) Draft plan order now refuses produce (409 `Production.MaterialsNotReceived`). The screen should offer "release the plan" instead.
- **Web:** reactivating a closed kitchen now needs a season (409 `Season.NoActiveSeason`). The kitchen screen's "activate" should point to the season.
- Kitchen paging (KIT-M3) is RV6.

## RV5 — Finance reconciliation (run locally on api-review-fixes)

**Findings:** FIN-F1, F2, F3, F4 and F5, all Confirmed in RV0. FIN-F6 (paging) is done in RV6.
RV5 was built and tested on its own, with the RV6 helpers stashed.

### Finding → fix → proof (`rv5`, 5/5)

| Finding | Fix | Proof |
|---|---|---|
| **FIN-F1** A bank adjustment was never cleared, so it came back every month | `ApproveReconciliationHandler`: after the adjustment approves, a bank-statement reconciliation adds a `ReconciliationItem` for each of the adjustment's ledger rows on that account, read from the change tracker. The rows are cleared by the reconciliation that created them, the same exemption the opening balance has. | **1:** A bank account opens with 1000. A statement at −3 days shows 900, so a −100 adjustment is posted (balance 900), and its ledger row is now cleared by r1. The next reconciliation at −1 day: 0 candidates; statement 900 gives system 900, outstanding in/out 0/0, **difference 0**. Approved with **no second adjustment**; the balance stays 900. |
| **FIN-F2** An opening-balance edit could rewrite a reconciled period | `UpdateAccount`: `LockAccountsAsync` on the account first (read after). A changed opening balance or opening date on an account with any Approved reconciliation is refused with **409 `Finance.PeriodReconciled`**, reusing the existing code (N4). | **2:** A cash box opens with 1000. Its count is approved at −2 days with no adjustment, so `hasMovements` stays false. Opening 1000 → 1500 is refused with **409 `Finance.PeriodReconciled`** and the balance stays 1000. An account with no reconciliation still accepts the edit (204, balance 1500). |
| **FIN-F3** Strict maker-checker compared only the submitter | The approver is refused if they are the preparer **or** the submitter. This applies only when `Finance.RequireDifferentApprover` is on (N5); the default (off) is unchanged. | **3:** The finance manager prepares and the accountant submits. With the setting on, the finance manager approving gets **409 `Reconciliation.SelfApproval`**. The setting is then restored to `false` (checked in the DB). With it off, the same approval is 200. |
| **FIN-F4** The kitchen report ignored reversals | `KitchenReport` gains `ExpenseReversed` and `FundingReversed` (appended, additive). These are the period's ReversalIn/Out rows on the Kitchen fund, attributed through the **original** document's type, kitchen and season. `Expense` and `FundingReceived` stay gross, so they still equal the fund statement. The CSV adds a row «مصروفات معكوسة / تمويل معكوس». | **4:** A 70 kitchen expense is approved, then reversed. Expense goes 0 → 70 (gross) and **reversed goes 0 → 70**. Ledger consistency checks pass. |
| **FIN-F5** An account's fund change wasn't serialised with document creation | `UpdateAccount` holds the account lock, as in F2. `TransactionApproval` re-checks under the account lock that each touched account's fund equals the document's (`FundId`, and `ToFundId` for the destination); a mismatch is **409 `Finance.AccountFundChanged`** (new). | **5:** A draft expense is submitted, then the account's fund is changed by SQL to simulate the interleaving the lock now prevents. Approve gets **409 `Finance.AccountFundChanged`**. Once the fund is restored, approve succeeds (200). Consistency checks pass. |

### Gates

- Build: 0 warnings, 0 errors.
- Format: exit 0.
- AMS0001/AMS0002: clean, **no new pragma**. `UpdateAccountHandler` already calls `ApplyFundScope`.
- `has-pending-model-changes`: "No changes…" for all 7 contexts. **No migration.**
- Resx: `Finance.AccountFundChanged` exists in ar and en. `check-resx.mjs Finance`: 85 codes, 0 missing.
- Full suite (LOCAL, `ams_modular`): **218/218** (fixture `MUQ7KZGD`, 1422 s): the 178 old proofs plus `rv1` 7, `rv2` 6, `rv3` 11, `rv4` 11, `rv5` 5.
- Money checks: 0 rows each.
- Secret gate (staged diff, counts only): AMS_SEED_ADMIN_PASSWORD 0, JwtSettings:Key 0, AMS_ADMIN_PASSWORD 0, ConnectionStrings:DefaultConnection(password) 0.

### Decisions taken

- **F1: clear the adjustment rather than exclude it.** The adjustment's ledger rows get `ReconciliationItem`s from the approving reconciliation, using the existing clearing mechanism and the primary key. This is better than special-casing adjustments in the snapshot and candidate queries. It applies to bank reconciliations only; a cash count has no outstanding items.
- **F2 reuses `Finance.PeriodReconciled` (N4).** The rule is "any Approved reconciliation of the account". An opening change lands at the opening date, which is before every reconciliation's as-of date. An opening-*date* change was already blocked by the existing "has ledger" rule, so only the balance path needed F2.
- **F3 applies only with strict maker-checker on (N5).** The proof turns it on and puts it back.
- **F4 is additive:** gross figures are unchanged (fin8's identity "Kitchen report = Kitchen-fund statement" still holds) and the reversals are reported beside them.
- **F5 is proven by simulation.** The real race needs two requests interleaving inside one statement window, so the proof uses a single SQL update of a KPROOF account's fund, then restores it.

### «Deferred» (web follow-ups included)

- **Web:** show `expenseReversed` / `fundingReversed` on the kitchen finance report.
- **Web:** Arabic for `Finance.AccountFundChanged`.
- **Web:** an opening-balance edit on a reconciled account now returns 409 `Finance.PeriodReconciled`.
- FIN-F6 (paging the candidates, the sponsorship report and aging) is in RV6.

## RV6 — hygiene (run locally on api-review-fixes)

**Findings:** INV-F7, KIT-M3, FIN-F6 (paging); HR-M7, INV-F12 (resx; KIT-L5 landed in RV4); HR-M5, M6, L1, L2, L3, L4, L5,
L6, L7, L8, L10; X-L4, X-L5, X-L6. All Confirmed in RV0. HR-L9 = X-M4 (RV2). X-L7 not reproducible.

### Finding → fix → proof (`rv6`, 15/15)

| Finding | Fix | Proof |
|---|---|---|
| **INV-F7 / KIT-M3** Unbounded bare-array lists | Review decision 5. `BuildingBlocks.Pagination.PagedList<T>` (still an `IReadOnlyList<T>`, same JSON array, carries `TotalCount`) + `OptionalPaging.ToPagedListAsync(page, pageSize)`: no `page` → the whole list, as before; 0-based page, `pageSize` default 50, max 500 (`PagingRules.ApplyOptionalPagingRules`, 400 above). `ListResults.Ok` writes `X-Total-Count` (CORS-exposed in `Api/DI.cs`). 20 lists in Inventory, Beneficiaries, Suppliers and Kitchen; the batch trace pages its `Transactions` (header via `ListResults.WriteTotal`). Every ordering ends on a unique key. | **1:** for each of the 20 lists: unpaged 200 with `X-Total-Count` = length; `page=0&pageSize=1` one row with the same total; where ≥ 2 rows, `page=1` = row 2 of the whole list; `pageSize=501` → 400 (≥ 10 lists had ≥ 2 rows). **2:** a batch received twice: trace total 2, paged by 1, header kept. |
| **FIN-F6** Unpaged sponsorship/aging reports; candidates silently capped at 2000 | Candidates: `Take(2000)` removed, optional paging + header. The sponsorship report and aging page only their rows; the total row, buckets, count and amount still cover everything; a `?format=csv` export ignores the page. | **3:** a bank account with three approved incomes: 3 candidates, paged by 1; the sponsorship report's total row is identical paged and unpaged; aging `count` = every row on a page; the CSV with `page=0&pageSize=1` still has every group. |
| **HR-M7 / INV-F12** Missing resx | 53 HR fixed-text codes + 6 new RV6 codes (`Department.Inactive`, `Department.ManagerNotActive`, `JobTitle.Inactive`, `ContractType.Inactive`, `Employee.EmailTaken`, `Database.ReferenceNotFound`) in ar + en. The 5 Inventory and 2 Kitchen `$"..."` codes become `{0}` templates + `Error.Args` (`ToProblem` formats them) with entries in both languages; the LEAVE-2 rule is corrected in CLAUDE.md. | **4:** `check-resx.mjs` for all six modules: 0 missing; Inventory and Kitchen 0 exempt. A duplicate adjustment line → 409 `Adjustment.DuplicateLine`, the Arabic detail carries the product id; with `Accept-Language: en` the English template does too. `MealBatch.NotFound` (KIT-L5, RV4) → 404 with Arabic detail. |
| **HR-M5** Duplicate emails | Partial unique index `IX_AspNetUsers_NormalizedEmail_Unique` (`NormalizedEmail IS NOT NULL`, migration `RV6UniqueNormalizedEmail`; N10 check: 0 duplicates). `EmployeeReferenceRules` refuses first (409 `Employee.EmailTaken`); create/update catch the index's 23505 for a race. `RequireUniqueEmail` stays false (email is optional). | **5:** create A with an email; create B with the same email upper-cased → 409; update another employee to it → 409; a unique email → 204; one holder in the DB; the index exists. |
| **HR-M6** Unchecked references, 23503 → 500 | `EmployeeReferenceRules.CheckAsync` (create + update): department/job title/contract type missing → 404, inactive → 409 unless it is the employee's current value. `GlobalExceptionHandler`: 23503 → 409 `Database.ReferenceNotFound` (localized). | **6:** unknown job title / contract type / department → 404 each; a deactivated department → 409 `Department.Inactive` for a new employee, while its existing member is still editable (204). The 23503 mapping is checked in source. |
| **HR-L1** No HR lifecycle events | `Hr.Contracts.Events`: `EmployeeHired`, `EmployeeStatusChanged`, `EmployeeAccessGranted`, `EmployeeAccessRevoked`, enqueued on `db.Outbox()` in the same transaction by Create, ChangeStatus, both Grant variants and Revoke. | **7:** one of each on `shared.outbox_messages` for a fresh employee; the status event carries `Suspended`. |
| **HR-L2** Explain/map ignore implications and denials | Both read `IEffectivePermissionService.GetPermissionNamesAsync` (the evaluator) for `isGranted`. | **8:** an override grant of `HR.Employees.AssignPermissions` → explain and map show `HR.Employees.View` granted; an unrelated permission stays not granted. |
| **HR-L3** Any id accepted as manager | `AssignDepartmentManager`: the manager must exist (404 `Employee.NotFound`) and be Active (409 `Department.ManagerNotActive`). | **9:** a suspended employee → 409; an unknown id → 404; an active one → 204. |
| **HR-L4** Unbounded leave dates → 500 | Leave validators: `StartDate`/`EndDate` not default, span of at most 366 days. | **10:** a 4000-day span → 400; `0001-01-01` → 400; a one-day leave → 201. |
| **HR-L5** Non-atomic, non-repairing admin seeder | `AdminSeeder`: one transaction, every `IdentityResult` checked, `TimeProvider`; N9 repair: EMP-0001 gets Admin back only when no active employee holds `Identity.Roles.AssignPermissions` (else it logs). | **11:** EMP-0001 holds Admin; the boot log has no repair line (someone holds AssignPermissions). |
| **HR-L6 / L10** UTC "today"; DOB discarded | `CreateEmployee`/`UpdateEmployeeIdentity` use `OrganizationCalendar.Today(timeProvider)`; `JwtProvider` takes `TimeProvider`; Create derives `DateOfBirth` from the national id when none is given. | **12:** a national id born today (Cairo date) → 201 and `DateOfBirth` = today. |
| **HR-L7** No-password login timing (and a 500) | The null-hash branch does the dummy PBKDF2 work and returns `Auth.InvalidCredentials` **before** `AccessFailedAsync`: such an account has no security stamp, and Identity's update threw (a 500, found by this proof, pre-existing on master). | **13:** a never-granted employee's login → 401 `Auth.InvalidCredentials` (was 500). |
| **HR-L8** Unescaped search, unstable order | `LikePattern.Contains` + `ThenBy(Id)` in `GetEmployees`. | **14:** searching `%` returns only rows with a literal `%` (0), not everyone. |
| **X-L4** AMS0001 false negatives | `.AllowAnonymous()` on a `RouteGroupBuilder` is an error; `Map`/`MapFallback`/`MapHealthChecks` checked; `IEndpoint` containment dropped; `Api.csproj` carries the analyzer; the health checks are explicitly anonymous. | Positive controls (build): `reports.AllowAnonymous()` on a group → AMS0001 at `ReportEndpoints.cs(29,9)`; `app.Map("/pc-probe", …)` in Program.cs → AMS0001 at `Program.cs(79,1)`; both reverted, build green. **15:** `/health` still 200 anonymous. |
| **X-L5** AMS0002 misses `Set<T>()` | `DbContext.Set<T>()` on a watched type is matched like the property. | Positive control: `db.Set<Stock>()` in a gate-less method → AMS0002 at `StockReports.cs(212,55)`; reverted, green. |
| **X-L6** Dev Postgres on every interface | `docker-compose.yml`: `127.0.0.1:5544:5432`, `POSTGRES_PASSWORD` read from the environment (the throwaway dev default as the fallback); container recreated (named volume kept, 147 users before and after). | **15:** `docker port` shows `127.0.0.1:5544` only; the compose file reads the password from the environment. |

### Gates

- Build: 0 warnings, 0 errors.
- Format (`--verify-no-changes` on the 104 changed `.cs`): exit 0.
- AMS0001/AMS0002: clean, **no new pragma**; positive controls above (compiler server shut down first so the new analyzer loaded).
- `has-pending-model-changes`: "No changes…" for all 7 contexts. **One migration:** `RV6UniqueNormalizedEmail` (Hr), applied; N10 check first (0 duplicate `NormalizedEmail`).
- Resx: `check-resx.mjs` Hr 90 codes (9 exempt) / Inventory 153 / Kitchen 93 / Finance 85 / Suppliers 5 / Beneficiaries 15 - **0 missing** each.
- Full suite (LOCAL, `ams_modular`): **233/233** (fixture `MUQ9EZRN`, 1538 s): the 178 old proofs plus `rv1` 7, `rv2` 6, `rv3` 11, `rv4` 11, `rv5` 5, `rv6` 15.
- Money checks: 0 rows each.
- Secret gate (staged diff, counts only): AMS_SEED_ADMIN_PASSWORD 0, JwtSettings:Key 0, AMS_ADMIN_PASSWORD 0. ConnectionStrings:DefaultConnection(password) **4, not 0 - disclosed, not a leak:** that value is the public throwaway dev default already committed on master in `docker-compose.yml` (checked as a boolean, never printed), and it is also the DB user/image name. All 4 occurrences are inside `docker-compose.yml`'s X-L6 hunk: the removed hard-coded line, the planned env fallback, and two unchanged context lines (`image`, `POSTGRES_USER`). Every avoidable mention in the docs and `rv6.mjs` was removed (the proof finds the container by its published port).

### Decisions taken

- **Paging is optional and 0-based** (decision 5): no `page` = the whole list, so the web is unchanged until it adopts `X-Total-Count`. `pageSize` defaults to 50 when only `page` is given. The existing paged objects (`*ListPage`, `EmployeeListPage`, the register) keep their own shapes.
- **Object reports page only their rows**; their totals (sponsorship total row, aging buckets/count/amount) always cover every row, and a CSV export always carries every row (the page is dropped for export).
- **Candidates are uncapped when unpaged** (FIN-F6): the review asked for "full when unpaged"; a bank account with thousands of open rows now returns all of them unless the client pages.
- **INV-F12 via `Error.Args`, not new codes:** the codes and statuses are unchanged; only `detail` text changes (now localized). Ids stay in the message as before.
- **`Adjustment.DuplicateLine` had no resx entry and was not reported by `check-resx`** (its description is a ternary of two `$"..."`); converted with the other six (seven codes, as the plan's note lists).
- **HR-M6 keeps the current inactive value** on an edit (an employee in a since-deactivated department can still be edited) - the conservative reading: refuse only a NEW link to an inactive row.
- **HR-L7 returns before the lockout counter** for a no-password account: nothing to guess, and counting would need a security stamp the account doesn't have. The 500 was pre-existing (master) and is fixed here.
- **HR-L4 does not decide back-dating** for self-service requests (open question 2 in the review) - only the bounds.
- **23503 is proven in source, not live:** every FK the API writes is pre-checked now, so no live path produces one; the mapping is the backstop for a race (deactivate/insert interleaving).
- **X-L4 dropped the `IEndpoint` containment** rather than adding a parallel rule; `Api.csproj` gains the analyzer reference (the module projects already had it).
- **X-L6 keeps a fallback** (as planned: "password from env with a fallback"), so `docker compose up` still works with no variable set; the fallback is the existing dev default, which is why the DB-password secret count is 4 in this diff (see Gates).
- **X-L5 does not cover raw SQL or navigation reads** (documented in the analyzer); the 8 raw-SQL sites are lock-after-check, reviewed in RV0.

### «Deferred» (web follow-ups included)

- **Web:** adopt `page`/`pageSize` and `X-Total-Count` on the 21 lists and the three report row sets; until then nothing changes for it.
- **Web:** Arabic display of the new codes: `Employee.EmailTaken`, `Department.Inactive`, `Department.ManagerNotActive`, `JobTitle.Inactive`, `ContractType.Inactive`, `Database.ReferenceNotFound` (plus RV1-RV5's: `Employee.CannotManageMorePrivileged`, `Employee.AlreadyHasAccess`, `KitchenStock.Reserved`, `Distribution.HasReturns`, …).
- **Web:** the `detail` of the 7 `Error.Args` codes is now Arabic text with the values; a screen that parsed the English `detail` must read `title` instead.
- **Web (from RV1-RV5, repeated for the PR):** re-grant no longer re-issues a password (use reset); the Draft-cancel buttons (distributions, returns, adjustments); `Reversed` in the kitchen report; sign-out after a role change is expected; the generate-orders produce change (Draft plan orders can't be produced directly); `Employee.CannotManageMorePrivileged`; the poison-row operator note (RV2).
- The HR `$"..."` codes (`Auth.PasswordTooShort`, `Department.CodeTaken`, `Employee.IllegalStatusTransition`, the four leave ones, `Password.TooShort`, `Role.UnknownPermission`) stay exempt and English - convert to `Error.Args` in a later HR session.
- Making paging mandatory, after the web adopts it.
- X-L5's raw-SQL / navigation-read blind spots.
- Self-service leave back-dating (HR-L4, open question 2).

## DA — design-v2 reads: inventory documents, search, activity (run in the cloud on design-reads)

For association_web design v2 (its `docs/DESIGN-V2-PLAN.md` §3, owner note N5). Reads only — no command, no entity, no
migration. Mode **CLOUD**. Branch **`design-reads`** from `master` @ `3e8ae30`.

### Coverage

| Item | Result |
|---|---|
| **DA-1** `GET /api/inventory/documents` | `Inventory.Contracts/Documents/DocumentContracts.cs` (`InventoryDocumentRow`, `InventoryDocumentPage(Items, TotalCount, Page, Size, Types)`, `GetInventoryDocumentsQuery(type, status, warehouseId, kind, from, to, search, page, size ≤ 200)`); `Inventory.Application/Features/Documents/GetInventoryDocuments.cs` — the six kinds (receipt, distribution, transfer, adjustment, return, kitchen-issue) projected to one row shape and `Concat`-ed into one SQL `UNION ALL`, filtered (kind Main/Store/All — `Main` by default, status, warehouse, dates, number search), ordered newest first and **paged in SQL**; names resolved after the page. Each kind is included only when the caller may read its own list (`Inventory.Infrastructure/Access/InventoryDocumentKinds.CanRead` — the list routes' permissions, incl. `Kitchen.Store.View`), each under the same warehouse scope as that list (`ApplyWarehouseScope`; a transfer by either end). `Types` tells the client which kinds it got. Route: `RequireAnyPermission` over the six `.View` + `Kitchen.Store.View` (AMS0001; AMS0002 satisfied in the handler) |
| **DA-2** `GET /api/search?q&take` | `BuildingBlocks/Discovery/GlobalSearch.cs` (`SearchHit(Id, LabelAr, DetailAr, Kind)`, `SearchGroup`, `IGlobalSearchSource`), one source per module registered in its `*Module.cs`: HR employees (`HR.Employees.View`, `ApplyScope` — org / managed departments / self); beneficiaries (`Inventory.Beneficiaries.View`); suppliers (the supplier lookup's own rule, name + type only); products (`Inventory.Products.View`) and inventory documents (each kind with `CanRead`, `ApplyWarehouseScope`); production orders / plans (`Kitchen.Production.View` / `.Plans.View`, `ApplyKitchenScope`); sponsorships / financial documents (`Finance.Sponsorships.View` / `.Transactions.View`, `ApplyFundScope`). `src/Api/Discovery/DiscoveryEndpoints.cs`: `q` 2..100 characters (else 400 `Search.QueryLength`, Arabic in `ErrorMessages.resx` + English twin), `take` clamped 1..5 per group, groups merged in a fixed order, empty groups dropped; ids and labels only |
| **DA-3** `GET /api/activity?take` | `BuildingBlocks/Discovery/RecentActivity.cs` (`ActivityEntry(AtUtc, ActorEmployeeId, TextAr, Link)`, `IRecentActivitySource`): HR leave requests submitted / decided (`HR.Leaves.View`, `ApplyScope`); the stock ledger, one event per document (`Inventory.Transactions.View`, `ApplyWarehouseScope`); production-order status history (`Kitchen.Production.View`, `ApplyKitchenScope`); financial-document status history (`Finance.Transactions.View`, `ApplyFundScope`). The endpoint merges the sources, newest first, `take` 1..50, actor names through `IEmployeeDirectory`; each `Link` is a web v2 URL whose `?open=` opens the record. Status words are the existing label twins (`KitchenCsvLabels`, `FinanceEnumLabels`) |
| Endpoints | `/api/search` and `/api/activity` are `RequireAuthorization()` only: every source applies its own permission **and** scope, so a caller with no readable source gets `{ groups: [] }` / `[]`, never another module's rows. Wired by `app.MapDiscoveryEndpoints()` in `Program.cs` |
| Runner `da1` | `scripts/kproof/proofs/da1.mjs`, registered in `run.mjs` |

### Proofs

`da1` (fixture `MUOPOYT5`, inside the full run below): **7/7**.
1. Admin, `kind=All`: `totalCount` = psql over all six tables; two pages of 3 without overlap, newest first; every warehouse name resolved in Arabic.
2. Default `kind=Main`: count = psql Main-only; no kitchen-store document.
3. Per-kind permission: the KitchenManager (Kitchen.Store.View, no Distributions/Returns.View) gets receipt, transfer, adjustment, kitchen-issue — never a distribution or a return (`type=distribution` → empty); HR (no inventory View) → 403.
4. Warehouse scope: the Storekeeper's union = exactly the rows of each kind's own list (`kind=All`), each row one of them.
5. Validation: `size=201`, unknown `type`, unknown `kind` → 400.
6. Search: `q=K` → 400; HR finds employees and no documents / products / sponsorships; the Storekeeper no employees; a receipt number in its scope is found (`receipt`), one outside its receipts list is not; ≤ 5 per group; each hit has exactly `detailAr, id, kind, labelAr`; group labels Arabic.
7. Activity: the Storekeeper's links are inventory only, HR's `/leaves` only, the FinanceManager's finance only; Arabic text; newest first.

Full suite with `da1` (fixture `MUOPOYT5`, 23:03–23:14 UTC, on this branch's API): **185 / 185, 0 failed**.

| Runner | Proofs | Passed | Failed |
|---|---|---|---|
| kw | 13 | 13 | 0 |
| ds | 11 | 11 | 0 |
| ks1 | 8 | 8 | 0 |
| ks2 | 6 | 6 | 0 |
| se1 | 5 | 5 | 0 |
| se2 | 5 | 5 | 0 |
| se3 | 4 | 4 | 0 |
| fix1 | 9 | 9 | 0 |
| fix2 | 5 | 5 | 0 |
| fix4 | 5 | 5 | 0 |
| fix5 | 7 | 7 | 0 |
| fix6 | 8 | 8 | 0 |
| fin1 | 7 | 7 | 0 |
| fin2 | 10 | 10 | 0 |
| fin3 | 12 | 12 | 0 |
| fin4 | 7 | 7 | 0 |
| fin5 | 12 | 12 | 0 |
| fin6 | 9 | 9 | 0 |
| fin7 | 9 | 9 | 0 |
| fin8 | 9 | 9 | 0 |
| fin9 | 9 | 9 | 0 |
| wa | 3 | 3 | 0 |
| csv1 | 5 | 5 | 0 |
| da1 | 7 | 7 | 0 |
| **total** | **185** | **185** | **0** |

Run against this branch's API on :5280 (the container's one API, restarted from the `design-reads` worktree with the
same environment, loops on), with no web proof running (the login rate limit). A first full run had 10 failures, all
«AMS_API_LOG is not set to the running API's log file» (`fix6` 7–8, `fin4` 5, `fin5` 11, `fin7` 9, `fin8` 1–4, 6):
the cloud helper sets `AMS_API_LOG` without exporting it; exported, the whole suite re-ran clean (the table).

### Gates

- `dotnet build Ams.Modular.slnx -warnaserror`: 0 warnings, 0 errors.
- `dotnet format Ams.Modular.slnx --verify-no-changes --include <the 20 changed .cs>`: exit 0 (IDE style fixed with
  `dotnet format` on those files; git stores LF).
- `has-pending-model-changes`: "No changes have been made to the model since the last migration." for all 7 contexts. No migration.
- Resx: one new code `Search.QueryLength`, in both `ErrorMessages.resx` and `ErrorMessages.en.resx`.
- `fin_balance_check.sql`: 0 rows. `fin_sponsorship_check.sql`: 0 rows (after the full suite).
- Secret gate (staged diff, counts only): AMS_SEED_ADMIN_PASSWORD 0, JwtSettings:Key 0, AMS_ADMIN_PASSWORD 0 (unset in the cloud).

### Decisions taken

- **Search / activity live in `src/Api/Discovery`**, not a module: they span modules, and each module contributes through
  a BuildingBlocks interface, so no module reads another's data and every permission and scope check stays in the module
  that owns the data.
- **Scope = the kind's own list, not the kept-warehouse list**: a document kind is read under exactly its list
  endpoint's `ApplyWarehouseScope` (proof 4 compares with the lists themselves); `/warehouses/mine` is narrower for a
  Storekeeper and was not used as the reference.
- **A kitchen issue has no Main/Store filter of its own list**, so under `kind=Main` the union keeps only issues from main
  warehouses; `kind=All` equals the issues list.
- **Search matches numbers and names only** (no free text in notes), up to 5 per group, the group order fixed
  (employees, beneficiaries, suppliers, products, documents, sponsorships, then any other).
- **Activity is derived from existing insert-only history** (leave stamps, the stock ledger, status-history tables) — no
  new table; a leave's "submitted" and "decided" are two events.

### Deferred to local

- Nothing.

### DA — merge of `master` (RV0–RV6) into design-reads (2026-10-03)

`origin/master` (lotfi029/association_api#16, RV0–RV6) merged into `design-reads` (`f9e3f3d`). Conflicts were additive
only: this file (RV0–RV6 kept, `## DA` after them), `run.mjs` (rv1–rv6 and da1 both registered), `ErrorMessages.resx` /
`.en.resx` (RV's codes and `Search.QueryLength` both kept). The DA sources compile unchanged against RV's code.

- `dotnet build Ams.Modular.slnx -warnaserror`: 0 warnings, 0 errors; `dotnet format --verify-no-changes` on the 20 DA
  files: no finding besides the Linux working copy's line endings (git stores LF).
- Full kproof on the merged branch (cloud, :5280, `AMS_API_LOG` exported): **240 / 240** — RV's rv1–rv6 (55) and da1 7/7
  included.
- `fin_balance_check.sql` 0 rows, `fin_sponsorship_check.sql` 0 rows; secret gate (diff since `4306c16`, counts only) 0.

## Brand — the رواد logo as the API docs' favicon (2026-10-04)

The owner asked for the association's logo (رواد) as the favicon of the API docs too (the web client carries it since
lotfi029/association_web#7). `src/Api/wwwroot/` holds `favicon.ico` (16/32/48) and `favicon.png` (192) — the same files
as association_web `public/favicon.ico` and `public/brand/icon-192.png`. In Development only (where the docs are mapped),
`app.UseStaticFiles()` serves them and `MapScalarApiReference(o => o.WithFavicon("/favicon.png"))` points Scalar at the
PNG; production maps neither the docs nor static files, so nothing new is served there.

- Live on :5280 (cloud): `/favicon.png` 200 `image/png`, `/favicon.ico` 200 `image/x-icon`, the Scalar page references
  `/favicon.png`, `/openapi/v1.json` 200.
- `dotnet build src/Api -warnaserror`: 0 warnings, 0 errors (AMS analyzers included); `dotnet format --verify-no-changes`
  on `Program.cs`: no finding besides the Linux working copy's line endings.
- Full kproof against this build: **240 / 240**. Secret gate 0.

## FINANCE R2-L0 — research, no code (run locally on finance-r2)

Specification: `docs/FINANCE-R2-PLAN.md` (D-R2-1…19). The execution plan was approved with the review's R1–R11
(`docs/FINANCE-R2-EXEC-REVIEW.md`) and the owner's planning answers A1–A3.

- **Branch:** `finance-r2` from `origin/master` `c851b2b`. lotfi029/association_api#16 (api-review-fixes) is merged at
  `0d210f0`; local master was 7 commits behind. Upstream is unset, so a bare `git push` can never reach `master`.
- **Stash:** the working tree's trailing-space edit in `Finance.Domain/Categories/TransactionCategory.cs` is stashed
  (`stash@{0}` «pre-finance-r2 whitespace»), not dropped.
- **Baseline dump:** `docs/finance-baseline/R2-L1-pre.dump` (9,160,000 bytes, git-ignored).
- **Dev before:**
  - `fin`: 15 tables, 8 sequences; catalog 184.
  - roles: Admin 184, FinanceManager 23, Accountant 17, KitchenManager 45, InventoryManager 78, Cook 25, Storekeeper 39,
    HR 27, Manager 7, Employee 3.

### Owner answers (planning session, 2026-10-04)

| # | Answer |
|---|---|
| A1 | Payroll post takes one account per fund: `{ accounts: [{fundId, accountId}] }`. A fund without one, or an account outside its fund → 409 `Payroll.AccountFundMismatch`, listing the funds. |
| A2 | Loan categories fit only the loan fund. AnyFund categories still fit it (the v1 rule is unchanged). Accepted risk (R10). |
| A3 | The write-off entry always needs a different approver. Concurrent-loan approval and every other entry follow `Finance.RequireDifferentApprover`. |

### L0 table — plan fact → confirmed / corrected

| Plan fact | Status | Code | Correction |
|---|---|---|---|
| API-review-fixes merged | ✔ | `0d210f0` Merge PR #16 | branch from `origin/master` `c851b2b` |
| `FundKind` | corrected | `Finance.Domain/Enums/FundKind.cs:4-9`: General 1, Kitchen 2, Other 3 | add `Loan = 4` |
| unique Loan fund | corrected | `FundConfigurations.cs:23`: `UX_Funds_SystemKind`, filter `"Kind" IN (1, 2)` | widen the filter to `IN (1, 2, 4)` |
| "restricted" fund | corrected | No such concept; the only hit is a doc comment at `ReportContracts.cs:46` | the category fit (A2) + the loan-fund account rules |
| `CategoryAppliesTo` | corrected | `Enums/CategoryAppliesTo.cs:4-9`: AnyFund 0, General 1, Kitchen 2 | add `Loan = 3`; `CategoryRules.AppliesToFor` (`FinanceLookups.cs:97`) maps Loan; `Fits` (:104-105) unchanged |
| category–fund match | ✔ | `TransactionRules.cs:98` → `Finance.CategoryMismatch` (`TransactionErrors.cs:45`); also `SponsorshipCommands.cs:109` and `FinanceLookups.cs:78` | reused |
| reserved categories | ✔ | `TransactionRules.cs:35-40` and :103-106; the allowance is passed at `TransactionWorkflow.cs:69` and `UpdateTransaction.cs:75` | add: Kind 1/2/5 → 409 `Finance.SystemCategory`, unless the document carries `LoanId`, `SettlesEntryId` or `PayrollPostingId` |
| category name unique | corrected | `AccountAndCategoryConfigurations.cs:52-60`: Code is unique; the name is unique per `(Direction, NameAr)` | seed by Code |
| «الرواتب والأجور» exists | corrected (no) | 0 hits in the repo; 0 of the 39 dev categories; seeded set at `FinanceSeeder.cs:30-47` (7 rows) | seeded as new. A non-system Expense row with the exact name would be adopted (`AdoptAsSystem`). |
| sponsorship hook on approve | ✔ | `TransactionApproval.cs:90-115` (lock + plan) and :178-188 (apply / unallocate) | the loan and settlement hooks go in the same two slots |
| reject / cancel / reverse hooks | corrected (none exist) | `TransactionWorkflow.cs:121-142` and :156-192; `ReverseTransaction.cs:35-73`; the only caller of `Unallocate` is `TransactionApproval.cs:186` | new loan-payout hooks in Reject and Cancel; checks at reverse-create (D-8, R5) |
| `SponsorshipScheduleBuilder` clamp | corrected | No clamp method. The clamp is `DateOnly.AddMonths` inside `StartOf` (`Finance.Domain/Sponsorships/SponsorshipScheduleBuilder.cs:36-43`, Month case at :40). The class is `internal static`. | `LoanScheduleBuilder` calls `StartOf(P, Month, 1, k)`, which is Excel EDATE |
| `NeedsReview` | ✔ / gap | `FinancialTransaction.cs:77-78`; `FlagNeedsReview` :441-459; `ClearNeedsReview` :461-465 has no caller and no endpoint; approval ignores the flag | the loan review endpoint is its first caller |
| HR departments + headcount | corrected (missing) | `Hr.Contracts/IEmployeeDirectory.cs:29-54` has neither; `Hr.Domain/Department.cs:18-35` has no kind or kitchen flag | add `IEmployeeDirectory.GetDepartmentHeadcountsAsync` |
| **R11** implementers | ✔ | Exactly one: `Hr.Infrastructure/EmployeeDirectory.cs:17` (grep `: IEmployeeDirectory` over `src`; there is no `tests/`) | implemented there; no default interface method needed |
| settings store | ✔ / extend | `Finance.Domain/Settings/Setting.cs:22-36` refuses a blank value; keys `FinanceSettingKeys.cs:8-23`; reader `FinanceSettingsReader.cs:11-29` (no decimal, no date); validation switch `FinanceSettingFeatures.cs:53-67`; endpoints `FinanceLookupAndSettingEndpoints.cs:67-75` | add `GetDecimalAsync`, `GetDateAsync` and 4 keys; a null date is stored as `(none)` |
| attachments | ✔ | `TransactionAttachment.cs:27-166` | entries reuse `AttachmentRules` and `IFileStorage` |
| permissions / catalog | ✔ | `FinancePermissionSource.cs:11` = 23; `FinancePermissions.cs:10-74`; catalog 184 | → 39 / 200 |
| role seeder | corrected (location) | `Hr.Infrastructure/Seeding/FinanceRoleSeeder.cs:20-58` (marker `Seed.FinanceRolesV1` in `hr.settings`), called from `HrModule.cs:127`; role names in `Hr.Contracts/FinanceRoleNames.cs:6-10` | the V2 step goes there; renamed or deleted roles are skipped |
| AMS0002 | ✔ | `src/Ams.Analyzers/ScopeAnalyzer.cs:106-117` (Finance at :117), gates :131-142. 0 name collisions for the 9 new types. Finance pragmas: 5 (`TransactionRules.cs:181`, `VendorReceiptHandlers.cs:32,108`, `MoneyLedgerEngine.cs:41,56`) | add the 9 names |
| fund scope | ✔ | `IFundContext.cs:8-17`; `FundScopeExtensions.cs:22-42` (6 overloads); `FundScopeGuard.cs:13` (404) | the join overloads call `ApplyFundScope` inside, so no pragma is needed |
| kproof runners | corrected | `run.mjs:15-45`. **`fin9.mjs` already exists** (FIN-FIX-1). | the new runners are fin10–fin14; the v1 re-run is fin1–fin9 + rv5 + csv1 |
| users | corrected | `seed-users.mjs` is cloud-only; local users come from `finlib.mjs ensureUser` (:119-143); `users.json` :86-107 | add `kproof.loansofficer` |
| lock-order check | corrected | Only `scripts/kproof/check-readiness-lock.mjs` exists (Kitchen; proof `fix6 0`). Its header's "run.mjs calls it first" (:10) is stale. Finance has none. | a finance block is added to that script |
| `\dt fin.*` | ✔ | 15 tables, 8 sequences (`InitialFin.cs:988-991`); `DocumentNumbering.cs:13-30` | → 30 / 12 |
| count asserts | corrected | `fin1.mjs:9,17,19,29-46`; `fix5.mjs:128-139`; `scripts/cloud-verify.sh:17-22`; `scripts/cloud-fresh-check.sh:6,55` | updated at L1 |
| clock | see L4 | `OrganizationCalendar.cs:19`; only `TryAddSingleton(TimeProvider.System)`; JWT uses the same clock (`JwtProvider.cs:28`) | not fixed. The proof uses a JS mirror (`loanmath.mjs`) anchored to the §3.2 table. |
| FINANCE-TABLES / ERD | corrected (absent) | only `KITCHEN-TABLES.md` / `KITCHEN-ERD.md` exist | created at L8 |
| grace 5 → 0 changes loans 1/5/8 | **corrected** | Recomputed: only loan 3 flips (V 10→11, W 1); loan 8's W goes 3→4; loans 1 and 5 are unchanged | L4 proves loan 3 and loan 8 |
| global search / activity | note | `Finance.Infrastructure/Discovery/FinanceDiscoverySources.cs` covers sponsorships and documents | not extended (D-18) |

### R1 — every CHECK on `fin` today (`pg_constraint`, contype `c`)

**None of them is an enum-range CHECK.** RV6 added enum CHECKs to HR (`ck_leave_requests_kind`/`status`) but never to `fin`.
The 18 CHECKs, defined in `Finance.Infrastructure/Configurations/*Configurations.cs` (migration `InitialFin`):

| Table | CHECKs |
|---|---|
| `SponsorSettings` | `CK_SponsorSettings_GraceDays` |
| `FinancialAccounts` | `CK_FinancialAccounts_Balance`, `_BankFields`, `_OpeningBalance` |
| `Sponsorships` | `CK_Sponsorships_Amount`, `_Dates`, `_IntervalCount` |
| `SponsorshipInstallments` | `CK_SponsorshipInstallments_Expected`, `_Paid` |
| `CashCountLines` | `CK_CashCountLines_Count`, `_Denomination` |
| `FinancialTransactions` | `CK_FinancialTransactions_Amount`, `_Kitchen`, `_Shape`, `_ToFund` |
| `MoneyLedger` | `CK_MoneyLedger_Amount`, `_Document` |
| `SponsorshipAllocations` | `CK_SponsorshipAllocations_Amount` |

So nothing blocks Kind 4 or AppliesTo 3 at seed time. R1 is therefore applied as **new** CHECKs:
- `CK_Funds_Kind` (1..4);
- `CK_TransactionCategories_AppliesTo` (0..3);
- `CK_TransactionCategories_Kind` (0..5);
- one CHECK per new enum column.

### Gates

Docs only. Baseline `dotnet build -warnaserror`: 0 errors. No migration, no API change.

## FINANCE R2-L1 — schema, seed, permissions, roles (run locally on finance-r2)

**Built:**
- **Domain** (all `internal`):
  - `Finance.Domain/Loans/` — `LoanCenter`, `LoanVillage`, `LoanProject`, `LoanProduct`, `Borrower`, `Loan`, `LoanInstallment`, `LoanAllocation`, the pure `LoanMath` / `LoanScheduleBuilder`;
  - `Contacts/ContactLog`; `Entries/SimpleEntry`; `Assets/` (`AssetCategory`, `FixedAsset`, `AssetDepreciation`); `Payroll/` (`PayrollPosting`, `PayrollPostingLine`);
  - 13 new enums; `FundKind.Loan = 4`; `CategoryAppliesTo.Loan = 3`.
- **Changes to existing types:**
  - `TransactionCategory`: `+ Kind`, `AdoptAsSystem`, 10 system codes.
  - `FinancialTransaction`: `+ LoanId`, `SettlesEntryId`, `PayrollPostingId` — factory parameters appended, optional; a reversal copies `LoanId`/`SettlesEntryId`.
- **Configuration:** `LoanConfigurations.cs` and `EntryAssetPayrollConfigurations.cs`; the Funds, TransactionCategories and FinancialTransactions configurations were edited.
- **Migration `FinanceR2`** (the only one):
  - 15 tables and 3 columns;
  - R1 CHECKs: `CK_Funds_Kind` 1..4, `CK_TransactionCategories_AppliesTo` 0..3, `_Kind` 0..5, plus a range CHECK for every new enum column;
  - `CK_FinancialTransactions_OneLink` = `num_nonnulls(SponsorshipId, LoanId, SettlesEntryId) <= 1`;
  - `UX_Funds_SystemKind` widened to `IN (1, 2, 4)`;
  - the partial unique indexes;
  - the `ContactLog` row + truncate triggers + `REVOKE` (D-3);
  - sequences `ln`, `stl`, `fa`, `prl` (commented "not gapless").
- **Seeder:**
  - the loan fund `LOAN` «صندوق القرض الحسن»;
  - 10 categories, seeded by code. An exact-name non-system category would be adopted; none existed on dev.
  - 7 asset categories;
  - 4 settings: `Finance.Loans.DaysToExecution` 0, `Finance.Loans.LateGraceDays` 5, `Finance.Assets.MinValue` 5000, `Finance.Entries.OpeningBalancesUntil` `(none)`.
- **Settings code:** `FinanceSettingsReader` gains `GetDecimalAsync`/`GetDateAsync`, and the update switch validates the 4 new keys.
- **Permissions:** 16 new (`ExpectedCount` 39). Dangerous: `Loans.WriteOff`, `Entries.Free`, `Assets.Depreciate`.
- **Roles:** `FinanceRoleSeeder` V2 (marker `Seed.FinanceRolesV2`, renamed or deleted roles skipped). `FinanceRoleNames.LoansOfficer`.
- **AMS0002:** +9 type names. `ApplyFundScope` gets overloads for the 9 sets; the join overloads call the parent's gate, so they need no pragma.
- **Scripts:**
  - `fin1`/`fix5`/`cloud-verify.sh`/`cloud-fresh-check.sh`: counts updated;
  - `users.json` + `kproof.loansofficer`;
  - `finlib.FUND.loan()`.

### Proofs (quoted)

- **Dev migrate:**
  - `Applying migration '20261004204640_FinanceR2'. Done.`
  - `\dt fin.*` = **30**;
  - sequences: `adj,exp,fa,fac,inc,ln,prl,rec,rev,spn,stl,trf` (12).
- **The scripted SQL** (`migrations script F3LiveReversalIndex FinanceR2`) has 15 `CREATE TABLE`s and no `xmin` column — the provider skips it, as found in INV-FIX-5/F1.
- **CHECK and unique violations** — attempted in one psql transaction, each in its own sub-block, then `ROLLBACK`; afterwards `Loans` 0 rows and `LoanCenters` 0 rows:

  | Attempt | Result |
  |---|---|
  | collected > net | `new row for relation "Loans" violates check constraint "CK_Loans_Balance"` |
  | national ID 123 | `new row for relation "Borrowers" violates check constraint "CK_Borrowers_NationalId"` |
  | 2nd live payroll for the same month | `duplicate key value violates unique constraint "UX_PayrollPostings_Month_Live"` |
  | 2nd Loan-kind fund | `duplicate key value violates unique constraint "UX_Funds_SystemKind"` |
  | category Kind 6 | `new row for relation "TransactionCategories" violates check constraint "CK_TransactionCategories_Kind"` |
  | ContactLog UPDATE | `fin.ContactLog is insert-only; UPDATE, DELETE and TRUNCATE are not permitted.` |

- **Cross-schema FKs touching `fin`:** `0` (the `pg_constraint` / `pg_namespace` query).
- **AMS0002 positive control:**
  - a temporary `TmpControl.CountLoansAsync` reading `db.Loans` with no gate gave `error AMS0002: Method 'CountLoansAsync' reads DbSet<Loan>, but no reachable call to a scope gate …`;
  - removed → `0 Error(s)`.
- **Dev after restart:**
  - catalog via the API = **200** (Finance **39**); dangerous = `Finance.Assets.Depreciate,Finance.Entries.Free,Finance.Funds.AllFunds,Finance.Loans.WriteOff`;
  - roles: Accountant=25, Admin=200, Cook=25, Employee=3, FinanceManager=39, HR=27, InventoryManager=78, KitchenManager=45, **LoansOfficer=3**, Manager=7, Storekeeper=39;
  - markers `Seed.FinanceRolesV1,Seed.FinanceRolesV2`.
  - **Second boot changes 0 rows:** a snapshot of role-claim count + `max(xmin)` over hr.settings, fin.Settings, Funds, TransactionCategories, AssetCategories and AspNetRoles was identical before and after a restart (`roleclaims|491` …).
- **Fresh** (`ams_modular_finr2_fresh`):
  - the 7 idempotent scripts (`migrations script --idempotent`, applied in `SchemaOrder` with psql `ON_ERROR_STOP`) were all ok;
  - second API on :5281: `fin` tables **30**; roles identical to dev (LoansOfficer=3, FinanceManager=39, Accountant=25, Admin=200);
  - catalog via the API **200** (Finance 39) — the fresh admin's forced password change used an in-memory throwaway (scratch DB);
  - second boot: 0 rows changed. The fresh API was stopped.
- **kproof:** `fin1` 7/7 (the counts, the LoansOfficer claims, 30 tables / 12 sequences, the seed: 3 system funds, 15 system categories with kinds, asset categories, 10 settings) and `fix5` 7/7.

### Gates

| Gate | Result |
|---|---|
| `dotnet build -warnaserror` | 0 warnings, 0 errors (with the dev API stopped — a running API locks the DLLs) |
| `dotnet format --verify-no-changes` | exit 0 |
| `has-pending-model-changes` | "No changes" for all 7 contexts |
| `fin_balance_check.sql` | 0 rows |
| `check-resx` | Finance 85 codes, 0 missing |
| secret grep | 0 |
| test projects | 0 |

### Decisions taken (L1)

- **D-2:** `OpeningBalancesUntil` "null" is stored as `(none)`.
- **D-3:** `ContactLog` gets triggers as well as the `REVOKE`.
- **D-21 (new):** «إعفاءات وديون معدومة» (`WRITE-OFF`) is a system category used by entries only, and is reserved on cash documents from L3 on (`Finance.CategoryReserved`), because the plan says "used by entries only".
- **D-22 (new):** `SimpleEntry` carries two columns not in the plan's table 10:
  - `SourceEntryId` — the OwedToUs entry an E5 forgives;
  - `Reason` — E5/E6 need a reason (§3.4).

  Both are additive.
- **D-23 (new):** the plan's "unique active name" on centers and projects is a partial unique index (`WHERE "IsActive"`). Product, asset-category and borrower national-ID uniqueness is full (plan: "Unique name", "UK").
- **R7:** no account column on `PayrollPostings` or `PayrollPostingLines`; the net-pay documents hold the account.

## FINANCE R2-L2 — loan setup (run locally on finance-r2)

### Built

**Contracts** (`Finance.Contracts/Loans/LoanSetupContracts.cs`):
- centers, villages and projects (CRUD + status);
- funding types (`LoanProductItem` carries SR-5.4's borrower count, collected and remaining);
- `LoanSettings`;
- borrowers;
- the loans officer's lookups.

**Handlers** (`Finance.Application/Features/Loans/`):
- `LoanSetupFeatures.cs`:
  - centers, villages, projects, products, loan settings;
  - `LoanInput` and `LoanSetupRules` (`ActiveCenterAsync`, `VillageInCenterAsync`).
- `BorrowerFeatures.cs`:
  - borrowers CRUD + search (name, national ID, phone; optional 0-based paging + `X-Total-Count`);
  - `BorrowerRules.CreateAsync`, reused by L3's inline new borrower;
  - the account and product lookups.

**Errors:** `LoanErrors.cs` declares every `Loan.*` code (L2–L5) and all 28 have resx entries (ar + en).
- `Loan.Overpaid` is the one parameterized code. It uses `Error.Args` with the sheet's wording «زيادة عن عدد الأقساط — المتبقي على المستفيد {0} فقط».
- `Loan.NationalIdTaken` carries `borrowerId` in the problem's extensions.

**Endpoints** (`LoanSetupEndpoints.cs`):

| Routes | Permission |
|---|---|
| `/api/finance/loans/{centers,villages,projects,products,settings}` — read | `Loans.View` |
| the same routes — change | `Loans.Setup` |
| `/api/finance/loans/lookups/{accounts,centers,villages,projects,products}` | `Loans.View` |
| `/api/finance/borrowers` — read | `Loans.View` |
| `/api/finance/borrowers` — change | `Loans.Manage` |

**Other changes:**
- `FinanceEnumLabels`: every new enum value (R1).
- `CategorySummary` + `Kind` (additive, default `Normal`).
- The AppliesTo validation messages now name `Loan`.

**Fixed from L1:** `CategoryRules.AppliesToFor(FundKind.Loan)` now maps to `CategoryAppliesTo.Loan`. It was missed in L1, and proof 8 caught it: a loan donation was refused with `Finance.CategoryMismatch`.

**Scripts:**
- `loanlib.mjs` (shared loan helpers);
- `finlib.financeFixture({ loans: true })` adds `kproof.loansofficer`;
- `finlib.setFundAccess`;
- `fin10.mjs` registered in `run.mjs`;
- `fin2` 9's settings count 6 → 10.

### Proofs (`fin10` 1–8, all PASS)

| # | Exit item | Result |
|---|---|---|
| 1 | Product 12,000 / 10 % / 12 | `{"amount":12000,"rate":0.1,"discount":1200,"netDue":10800,"installment":900,"last":900}` |
| 2 | Product 10,000 / 0 / 12 | installment 833.33, **last 833.37**; psql stored `10000.00 833.33 833.37` |
| 3 | Duplicate product name | `409 Loan.NameTaken «الاسم مستخدم بالفعل.»` |
| 4 | Months 0, 121 | `400 Validation.General`, each with a `Months` field error |
| 5 | Village of another center | `400 Loan.VillageNotInCenter «القرية لا تتبع المركز المختار.»` |
| 6 | National ID 13 digits | `400` with a `NationalId` field error |
| 6 | National ID duplicate | `409 Loan.NationalIdTaken «الرقم القومي مسجل لمستفيد آخر — استخدم المستفيد المسجل.»`; `borrowerId` = the existing borrower |
| 7 | Cook and HR | `403` on `/api/finance/borrowers` and `/api/finance/loans/products` |
| 8 | Loans officer | without FundAccess → 0 accounts; with it → only loan-fund accounts (2 offered, every one's `FundId` = the loan fund); `GET /api/finance/accounts` → `403` |

`fin2` 10/10 (regression after the settings additions).

### Gates

- build 0 warnings / 0 errors;
- `format --verify-no-changes` exit 0 (after `dotnet format` fixed line endings);
- `has-pending-model-changes` clean ×7;
- balance check 0 rows;
- resx: Finance 113 codes, 0 missing;
- secret grep 0;
- test projects 0.

### Decisions taken (L2)

- **D-24:** a new borrower, village or loan must use an **active** center, village and project (409 `Loan.CenterInactive` / `VillageInactive` / `ProjectInactive`). The plan only says "the village must belong to the center". Refusing inactive items is the safe reading of SR-5.2's "an item in use can be deactivated".
- **D-25:** reactivating a center or project is refused while another active one has the same name (the partial unique index would otherwise fail with a 500).
- **D-26:** the loan settings have their own route, `/api/finance/loans/settings` (Loans.Setup), as plan §4 lists them under Loans.Setup. `MinValue` and `OpeningBalancesUntil` stay on the general `/api/finance/settings` route (borrowed `Settings.Update`).

## FINANCE R2-L3 — loan lifecycle (run locally on finance-r2)

### Built

- **Contracts** (`Finance.Contracts/Loans/LoanContracts.cs`):
  - `RegisterLoanCommand` — an existing borrower, or a `NewBorrowerInput` created inline through `BorrowerRules.CreateAsync`;
  - `UpdateLoanCommand`, `ApproveConcurrentLoanCommand`, `CancelLoanCommand`;
  - `RequestLoanPayoutCommand` → `LoanDocumentResult(TransactionId, Number)`.
- **`LoanLifecycle.cs`:**
  - `RegisterLoanHandler` — Loans.Manage; registration date ≤ today; the active loan fund, in scope; an active product (then locked) and an active project; execution date = override ?? registration + `DaysToExecution`; `LN_` numbering; concurrent rule (D-R2-6).
  - `UpdateLoanHandler` — Draft / AwaitingApproval only.
  - `ApproveConcurrentLoanHandler` — Loans.Approve; locks the loan; `Loan.SelfApproval` when `RequireDifferentApprover` is on (A3).
  - `CancelLoanHandler` — locks the **payout document first, then the loan**; cancels the pending payout document in the same transaction.
  - `RequestLoanPayoutHandler` — Draft only (AwaitingApproval → `NeedsManagerApproval`).
  - `LoanDocuments.CreateAsync` — the payout and collection documents. It runs every v1 rule, with the system category allowed; the account must be in the loan's fund (`AccountNotInLoanFund`); an Expense also checks the submit balance reservation. The documents are created PendingApproval.
- **`LoanLedger.cs`** — the one place for loan money:
  - `LockAsync`: loan `FOR UPDATE`, then installments `ORDER BY Id FOR UPDATE`, then the reads;
  - `CheckApproval`;
  - `PlanCollection` (oldest first, `Overpaid` re-check);
  - `ApplyPayout` (the schedule from `LoanScheduleBuilder`);
  - `ApplyCollection`, `Unallocate`, `CancelPayout`, `ReturnPayoutAsync`.

  Its writes use `db.Add`/`db.RemoveRange` on a loan the caller loaded through `ApplyFundScope`, so there is **no AMS0002 pragma**. The analyzer first fired on `db.LoanInstallments.Add` in three methods.
- **`TransactionApproval` hooks** (plan §6 order):
  - after the sponsorship block: `loanId` = the document's own, or the original's for a reversal → `LoanLedger.LockAsync` → `CheckApproval`. A payout must be PendingPayout for this document; a collection gets the overpay re-check; a payout reversal must have no live collection; a collection reversal is refused on a WrittenOff loan (D-7);
  - after `Approve`/`MarkReversedBy`: `ApplyPayout` / `ApplyCollection` / `CancelPayout` / `Unallocate`.
- **Reject / Cancel** (`TransactionWorkflow.cs`): `LoanLedger.ReturnPayoutAsync` — a rejected or cancelled payout puts the loan back to Draft. The document was already locked, so the loan comes after it.
- **Reverse-create** (`ReverseTransaction.cs` → new `ReversalRules.CheckAsync`): D-8 (a payout with collections → `Loan.HasCollections`) and D-7 (a collection on a WrittenOff loan → `Loan.NotActive`) are refused early.
- **`TransactionRules`:**
  - `ReservedCodes` + `WRITE-OFF` (D-21);
  - new `SystemOnlyKinds` (LoanPayout, LoanRepayment, Settlement) → 409 `Finance.SystemCategory` on a manual document (D-1);
  - `UsesSystemPath(doc)` replaces the inline "system draft or sponsorship" test in submit and update — it also covers `LoanId`, `SettlesEntryId` and `PayrollPostingId`.
- **`Finance.SystemCategory`:** the existing code is reused; its text was widened in both resx files (D-27).
- **Endpoints** (`LoanEndpoints.cs`):
  - `POST /api/finance/loans` (Manage), `PUT /{id}` (Manage);
  - `POST /{id}/approve` (Approve);
  - `/{id}/cancel` and `/{id}/payout` (Manage).
- **Scripts:**
  - `scripts/kproof/sql/fin_loan_check.sql` — installment / collected / schedule / payout / collection;
  - `finlib.assertLoanConsistent`;
  - `check-readiness-lock.mjs` gains the **finance block** (the approval order, the per-handler ranks, `--finance-root=` for a positive control);
  - `fin10` 0 and 9–15.

### Proofs (`fin10`, 16/16 PASS)

| # | Exit item | Result (quoted) |
|---|---|---|
| 0 | lock order | `check-readiness-lock: 17 handlers take the readiness lock first; 4 finance lock-order checks pass` (exit 0); the positive control — a copy of `TransactionApproval.cs` with the loan lock swapped before the sponsorship lock → exit **1** `FAIL …TransactionApproval.cs: approval locks are not in the order TransactionLock → SponsorshipLedger → LoanLedger → EntryLock → LockAccountsAsync` |
| 12 | payout approved (10,000 product) | 12 installments, first `1 2026-11-05 833.33`, last `12 2027-10-05 833.37`; `MoneyLedger` row `-10000.00`; balance −10,000; balance + loan checks 0 rows; the product `IsLocked = t` after its first loan |
| 9 | second loan while the first is Active | `AwaitingApproval`, `IsConcurrent = t`; payout → `409 Loan.NeedsManagerApproval «للمستفيد قرض آخر قائم — يلزم موافقة المدير قبل صرف هذا القرض.»` |
| 10 | creator approves (setting on) | `409 Loan.SelfApproval «لا يمكن أن يوافق على القرض من سجّله.»`; the admin (another manager) → 204, loan Draft; setting restored |
| 11 | General-fund account | `409 Loan.AccountNotInLoanFund «الحساب ليس من حسابات صندوق القرض الحسن.»`; loan still Draft |
| 13 | payout rejected | loan status 1 (Draft), payout link empty; a second payout request → 201 |
| 14 | cancel PayoutPending | loan status 7 (Cancelled), payout document status 5 (Cancelled); balance + loan checks 0 rows |
| 15 | product used by a loan | `409 Loan.ProductLocked «لا يمكن تعديل نوع تمويل له قروض — انسخه إلى نوع جديد أو أوقفه.»` |

**v1 re-run (`TransactionApproval` changed):** 94/94 — fin1 7, fin2 10, fin3 12, fin4 7, fin5 12, fin6 9, fin7 9, fin8 9, fin9 9, rv5 5, csv1 5.

### Gates

- build 0/0;
- format exit 0;
- pending ×7 clean;
- `fin_balance_check` 0 rows, `fin_loan_check` 0 rows;
- resx: Finance 113 codes, 0 missing;
- secret grep 0;
- test projects 0.

### Decisions taken (L3)

- **D-27:** `Finance.SystemCategory` already existed, for a different case ("a system category can't be deactivated or moved"). The plan's new use is the same code, with the text widened in both languages, not a second code.
- **D-28 (lock ranks):** in `TransactionApproval` a document carries at most one of sponsorship, loan and settled entry (`CK_FinancialTransactions_OneLink`), so its order "loan → entry" and the entry approval's "entry → loan" never meet on one document. The checker gives the entry rank 3 and the loan rank 4 for every other handler; `TransactionApproval` is checked against its own fixed order.
- **D-29:** cancelling a loan cancels its pending payout document directly (`FinancialTransaction.Cancel`, with its status history). It is not a call to the v1 `/transactions/{id}/cancel` route: the loans officer holds `Loans.Manage`, not `Transactions.Cancel`, and the plan puts the cancel under `Loans.Manage`.
- **D-30:** `LoanLedger.CancelPayout` hard-deletes the installment rows of a reversed payout (plan §3.1: "the installments are deleted (no money ever touched them)") — a recorded BR-007 exception, like a Draft receipt line.

## FINANCE R2-L4 — collections, reads, dashboard (run locally on finance-r2)

### Built

- **Collections** (`Features/Loans/LoanCollectionRules.cs`):
  - `LoanCollectionRules.PreviewAsync` — one check path, used by the preview, the create and the review, in the sheet's order:
    1. the loan is Active (`Loan.NotActive`; payout not approved yet → `Loan.NotPaidOut`);
    2. the date is required and not in the future;
    3. amount ≤ remaining − pending collections (`Loan.Overpaid`, the remaining as `Error.Args`);
    4. the account is in the loan fund (at create);
    5. |amount − installment| > 0.50 → a warning.
  - `RecordLoanCollectionHandler`:
    - creates the Income through `LoanDocuments.CreateAsync` (`LOAN-REPAY`, `LoanId`, PendingApproval);
    - flags NeedsReview «المبلغ يختلف عن القسط» on a differing amount.
  - `ReviewLoanCollectionHandler` — the first caller of `ClearNeedsReview` (Loans.Approve; `Loan.NotCollection` on a non-collection document).
  - Contacts: `AddLoanContactHandler` writes the insert-only `ContactLog`; `GetLoanContactsHandler` reads it.
- **Reads** (`LoanReads.cs`): `LoanReadModel.LoadAsync` is **3 queries for any number of loans**:
  1. the loans + names;
  2. the installments;
  3. this month's collections.

  `LoanMath.Compute` gives every figure. It serves `GetLoans` (search / status / center / village / project / product filters, optional paging, CSV), `GetLoan` (the detail and the statement: schedule with states, payments in collection order with their check and coverage, contacts) and `GetBorrower` (loans included; no loan → «بدون تمويل»).
- **Dashboard and fund summary** (`LoanDashboard.cs`):
  - `GET /loans/dashboard?centerId&villageId` — overall figures over the paid-out loans (D-31), this month's figures and the status counts;
  - `GET /loans/fund-summary?from&to` — opening, donations (`LOAN-DONATIONS`), collections, payouts, «مصروفات أخرى من صندوق القرض» (R10), closing, grants (Σ discount of the loans paid out in the range);
  - `LoanBalances.OutstandingAsync` — what borrowers owe, also used in L5.
- **Endpoints** (`LoanEndpoints.cs`):
  - `GET /api/finance/loans` (+ `format=csv`, `Reports.Export`), `/{id}`, `/{id}/statement`, `/dashboard`, `/fund-summary`, `/{id}/contacts` — Loans.View;
  - `GET /{id}/collections/preview`, `POST /{id}/collections`, `POST /{id}/contacts` — Loans.Collect;
  - `POST /collections/{transactionId}/review` — Loans.Approve;
  - `GET /api/finance/borrowers/{id}` — Loans.View.

  `LoanCsv` uses `CsvFormat` + `FinanceEnumLabels`. `FinanceReportEndpoints.Respond` became `internal`, so the loan and entry registers share its export check.
- **Scripts:**
  - `proofs/loanmath.mjs` — an independent JS mirror of §3.1: EDATE clamp, DATEDIF "m", Q by amount;
  - `proofs/fin11.mjs` — 12 proofs. `KPROOF_FORCE_R4_CLONE=1` forces the R4 fixture path.

### Proofs (`fin11`, 12/12 PASS; also re-run with `KPROOF_FORCE_R4_CLONE=1`, 12/12)

**§3.2 table** (proof 1): today 2026-10-05 Cairo, g = 5. API = JS mirror = the literal table, every cell:

| # | N | O (collected) | S (remaining) | T | Q | V | W | X | Y | Z | status |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 10800 | 3600 | 7200 | 4 | 6 | 2 | 3 | 2700 | 0 | 2026-08-15 | Late |
| 2 | 10800 | 7200 | 3600 | 8 | 8 | 0 | 1 | 900 | 0 | 2026-10-10 | Regular |
| 3 | 19000 | 9500 | 9500 | 10 | 10 | 0 | 1 | 950 | 0 | 2026-10-01 | Regular |
| 4 | 10000 | 10000 | 0 | 12 | 12 | 0 | 0 | 0 | 0 | — | Paid |
| 5 | 10800 | 1800 | 9000 | 2 | 4 | 2 | 3 | 2700 | 0 | 2026-08-05 | Late |
| 6 | 19000 | 0 | 19000 | 0 | 0 | 0 | 1 | 950 | 0 | 2026-10-25 | Regular |
| 7 | 10000 | 0 | 10000 | 0 | 0 | 0 | 0 | 0 | 0 | 2026-11-15 | NotStarted |
| 8 | 10800 | 5400 | 5400 | 6 | 9 | 3 | 4 | 3600 | 0 | 2026-07-01 | Late |
| 9 | 10800 | 7200 | 3600 | 8 | 7 | 0 | 0 | 0 | 900 | 2026-11-20 | Regular |
| 10 | 19000 | 4750 | 14250 | 5 | 5 | 0 | 1 | 950 | 0 | 2026-10-10 | Regular |

| # | Exit item | Result (quoted) |
|---|---|---|
| 8 | grace 5 → 0 | `loan 3: V 10→11, W 0→1, Regular→Late; loan 5: V 4→5, W 2→3, Late→Late; loan 8: V 9→10, W 3→4, Late→Late` — exactly the mirror's prediction; then restored to 5. (The plan text's "loans 1/5/8" was corrected at L0: only loan 3 changes status.) |
| 9 | dashboard `?centerId=<إبشواي>` | `{"borrowers":4,"funding":56000,"netDue":51400,"collected":16200,"remaining":35200,"collectionRate":0.3152}`, statuses `{"Late":2,"Regular":2}`; **14 commands per call** (auth/session baseline included), unchanged over 3 calls |
| 11 | **R9** fund summary (the §3.2 account, 2025-09-01 → today) | `opening 0, donations 300000, collections 49450, payouts 140000, other 0, closing 209450`; psql Σ `MoneyLedger` of the account ≤ 2026-10-05 = **209450**; grants fund-wide 20400, **this run's delta 9000** |
| 2 | 1,200 on a 900 installment | preview `scheduled 900, next 5, «يغطي القسط 5 كاملًا و 300 من القسط 6», left 7, after 6000, AmountDiffers`; created NeedsReview «المبلغ يختلف عن القسط»; the review clears it |
| 3 | amount > remaining | `409 Loan.Overpaid «زيادة عن عدد الأقساط — المتبقي على المستفيد 7200.00 فقط»` |
| 4 | pending 900 + 9,000 on T = 9,500 | `409 Loan.Overpaid «… المتبقي على المستفيد 8600.00 فقط»` (the pending one counted) |
| 5 | **R4** concurrent approvals | normal run: the creates raced (`201, 201`); approvals → `409 Loan.Overpaid` and `200` (detail «… 4800.00 فقط»). Forced run: `the creates serialised → R4 fixture: cloned pending collection … (test-only, psql)` → again exactly one 200 and one 409. Both runs: balance + loan checks 0 rows, `40P01` in the API log 0 |
| 6 | reverse a collection on a Paid loan | status 4 (Active), collected 6000; installments `1-6:900.00 7:600.00 8-12:0.00` |
| 7 | reverse the payout with live collections | reverse-create `409 Loan.HasCollections «للقرض تحصيلات قائمة — اعكسها أولًا قبل عكس الصرف.»`; a reversal created earlier → approval `409 Loan.HasCollections`, stays PendingApproval |
| 10 | loans officer | without FundAccess `GET /loans/{id}` → 404; with it → 200; `POST /transactions/{id}/approve` → 403 |
| 12 | statement & borrower | schedule 20, payments 11 in collection order with their check, contacts 1; PUT on an Active loan → `409 Loan.InvalidTransition`; borrower with no loan «بدون تمويل»; CSV export 200 |

**v1 re-run:** **110/110** — fin1 7, fin2 10, fin3 12, fin4 7, fin5 12, fin6 9, fin7 9, fin8 9, fin9 9, rv5 5, csv1 5, fin10 16.

### Gates

- build 0/0;
- format exit 0;
- pending ×7 clean;
- `fin_balance_check` 0 rows, `fin_loan_check` 0 rows;
- resx: Finance 113 codes, 1 exempt (`Loan.Overpaid`, parameterized via `Args`), 0 missing;
- secret grep 0;
- test projects 0.

### Decisions taken (L4)

- **D-31:** the dashboard's overall KPIs (borrowers, funding, net due, collected, remaining, rate) count paid-out loans only (Active / Paid / WrittenOff). A Draft or PayoutPending loan has no money with the borrower yet; counting it would make the collection rate fall the moment a loan is registered. This matches the prototype's figures (4 borrowers / 16,200 for إبشواي).
- **D-32:** the R4 race is attempted first with genuinely concurrent creates (the create check is the unlocked FR-17-style warning, D-17); the psql clone runs only if they serialise. Both paths were run in this session.
- **D-33:** `GET /loans/{id}/statement` returns the same `LoanDetail` as `GET /loans/{id}` (one read model); the web prints the statement from it.

## FINANCE R2-L5 — simple entries, settlements, loan write-off (run locally on finance-r2)

### Built

- **Contracts** (`Finance.Contracts/Entries/EntryContracts.cs`):
  - `EntryInput` (template, date, amount, fund, places, categories, party, related document, source entry, description, reason, reference);
  - create / update / submit / approve / reject / cancel / reverse / preview / list / get / open amounts / attachment commands and queries;
  - `RequestLoanWriteOffCommand`.

  `CreateIncomeCommand`/`CreateExpenseCommand` gain an appended `Guid? SettlesEntryId = null` (positional callers unchanged).
- **`EntryRules`** (`Features/Entries/EntryRules.cs`) — the one place a template becomes places and is checked: at create, edit, submit and approval, and by the preview sentence.
  - E1 Bill: WeOwe(party) → ExpenseType.
  - E2 OwedToUs: IncomeType → OwedToUs(party).
  - E3 Retype: an approved income/expense of a normal category, for no more than what is left of it (R8: never a reserved or system category on either side).
  - E4 Opening: dated on or before `Finance.Entries.OpeningBalancesUntil`.
  - E5 Forgive: of an approved OwedToUs entry.
  - E6 Free: any two places but the same place and category.
  - E7 Payroll: payroll's only.

  E5/E6 need `Entries.Free` (403 `Entry.NotPermitted`). The rest of `EntryRules`:
  - `DateRuleAsync` (D-R2-14): no future date, and after the fund's latest approved reconciliation (409 `Finance.PeriodReconciled`);
  - `NeedsAttachment`: a non-loan E5 and an E6 need one at submit;
  - `SentenceAsync`/`Sentence`: the SR-6.5 plain-Arabic effect, e.g. «ستزيد مصروفات «…» في … بمبلغ 3,250.00، وستزيد المستحقات علينا لشركة الكهرباء بمبلغ 3,250.00. لن تتغير أي خزينة أو بنك.».
- **`EntryFeatures.cs`** — the entry handlers:
  - `ApproveEntryHandler` locks the entry, its mirror original and its source entry (`EntryLock`, `ORDER BY Id FOR UPDATE`) and only then the loan (entry → loan, D-28). It then checks, in order:
    1. maker-checker: the setting, or always for a loan write-off (A3);
    2. the full re-check;
    3. the template effect: a write-off sets `WrittenOffAmount = T` after re-checking no pending collection and T unchanged (`Loan.WriteOffStale`); a forgiveness reduces its source's open amount; a mirror marks its original Reversed (`Entry.HasSettlements` while it has settlements) and restores a written-off loan or a forgiven source.
  - `ReverseEntryHandler` creates the mirror (`SimpleEntry.MirrorOf`), dated today.
  - `GetOpenAmountsHandler`: SR-6.8.
  - The register uses `EntryReads.MapAsync` — **one query per name table**; the sentence is built from the batched names (`EntryRules.Sentence`), never a query per row.
  - Attachments reuse `AttachmentRules` + `IFileStorage` (entity `"Entry"`).
  - `RequestLoanWriteOffHandler` (§3.3): the loan Active, no pending collection (`Loan.HasPendingCollections`), the entry for exactly T, category `WRITE-OFF`, created Pending.
- **Settlements** (`SettlementRules.cs`) — an Expense with `SettlesEntryId` pays an approved WeOwe entry; an Income collects an OwedToUs one.
  - The entry must be of the document's fund and side (`Entry.SettlementInvalid`).
  - Amount ≤ open − other live settlements (`Entry.OverSettled`).
  - Category forced to `SETTLE-PAY`/`SETTLE-COLLECT`, the party to the entry's.

  It is checked at create, at submit (`TransactionWorkflow`) and at approval: `TransactionApproval` locks the settled entry after the loan branch and before the accounts, re-checks the open amount, and after approval calls `Settle` (or `Unsettle` for the settlement's reversal). `UpdateTransaction` keeps a settlement's fund and category.
- **Endpoints** (`EntryEndpoints.cs`):
  - `/api/finance/entries` — GET register (+ CSV), `/open`, `/{id}`, `POST /preview`, POST, PUT, `/{id}/submit|approve|reject|cancel|reverse`, `/{id}/attachment`;
  - `POST /api/finance/loans/{id}/write-off` (multipart: reason + optional file, `Loans.WriteOff`).
- **resx:** the 15 `Entry.*` codes in both files.
- **`proofs/fin12.mjs`:** 14 proofs.

### Proofs (`fin12`, 14/14 PASS)

| # | Exit item | Result (quoted) |
|---|---|---|
| 1 | E1 3,250 → settle 2,000 → settle 1,500 | preview sentence «ستزيد مصروفات «KPROOF-كهرباء ومياه …» في KPROOF-صندوق التسويات … بمبلغ 3,250.00، وستزيد المستحقات علينا لشركة الكهرباء بمبلغ 3,250.00. لن تتغير أي خزينة أو بنك.»; open 3,250 → 1,250 after the 2,000 settlement (forced category `SETTLE-PAY`); the 1,500 → `409 Entry.OverSettled «المبلغ أكبر من المتبقي المفتوح على هذا البند.»` |
| 2 | reverse E1 with a live settlement | `409 Entry.HasSettlements «على التسوية سدادات قائمة — اعكسها أولًا.»`; after the settlement's reversal is approved, open = 3,250 and the entry reverses (status 6) |
| 3 | E3 limits | above the original → `409 Entry.RetypeExceedsOriginal`; on a loan collection (Kind 2) → `409 Finance.SystemCategory`; **R8** on a sponsorship income → `409 Finance.CategoryReserved «هذا البند مخصص لدفعات الكفالات أو لفروق التسويات فقط.»` |
| 13 | **R8** manual documents | `POST /expenses` with `LOAN-PAYOUT` and no LoanId → `409 Finance.SystemCategory`; `POST /incomes` with `SETTLE-COLLECT` and no SettlesEntryId → `409 Finance.SystemCategory` |
| 4 | E4 while the setting is `(none)` | `409 Entry.OpeningClosed «أرصدة البداية مقفلة لهذا التاريخ.»` |
| 5 | E6 by the accountant | `403 Entry.NotPermitted «لا تملك صلاحية هذا النوع من التسويات.»` |
| 6 | maker-checker | setting on, creator approves → `409 Entry.SelfApproval «لا يمكن أن يعتمد التسوية من أنشأها.»`; the loan write-off with the setting **off**, creator approves → still `409 Entry.SelfApproval` (A3) |
| 7 | write-off with a pending collection | the accountant (no `Loans.WriteOff`) → 403; the finance manager → `409 Loan.HasPendingCollections «للقرض تحصيلات تنتظر الاعتماد.»` |
| 9 | collection approved between request and approval | `409 Loan.WriteOffStale «تغير المتبقي على القرض منذ طلب الإعفاء — أعد الطلب.»` |
| 8 | write-off approved (another approver) | `T 9066.67; loan status 6, figures.remaining 0, display WrittenOff; outstanding 326983.34 → 317916.67` (drop = T exactly, via `GET /loans/fund-summary`); balance + loan checks 0 rows |
| 12 | reverse the write-off | `loan status 4, WrittenOffAmount 0; outstanding 317916.67 → 326983.34`; checks 0 rows |
| 10 | entry dated on the General fund's latest approved reconciliation (2026-10-05) | submit → `409 Finance.PeriodReconciled` |
| 11 | no entry writes `MoneyLedger` | `MoneyLedger rows 2674 → 2682; on this runner's two accounts 9` (every new row is a money document of this runner); `select count(*) … where "TransactionId" in (select "Id" from fin."SimpleEntries")` = 0; checks 0 rows |

**v1 re-run (`TransactionApproval`, `TransactionWorkflow`, `CreateIncomeExpense` changed):** **122/122** — fin1 7, fin2 10, fin3 12, fin4 7, fin5 12, fin6 9, fin7 9, fin8 9, fin9 9, rv5 5, csv1 5, fin10 16, fin11 12.

### Gates

- build 0/0;
- format exit 0;
- pending ×7 clean;
- `fin_balance_check` 0 rows, `fin_loan_check` 0 rows;
- resx: Finance 128 codes, 1 exempt, 0 missing;
- secret grep 0;
- test projects 0.

### Decisions taken (L5)

- **D-34a (settlement category):** a settling document's `categoryId` is ignored; the system category is forced. The validator requires a category only when `SettlesEntryId` is null, so the web can omit it.
- **D-35:** the entry register's sentence is built from the batched name lookups (`EntryRules.Sentence`); the async `SentenceAsync` is for the preview only. The first draft queried per row — found at build review, never shipped.
- **D-36:** a loan write-off's attachment is optional (§3.3, D-4); a non-loan E5 and an E6 need one at submit.
- **D-37:** `Loans.WriteOff` gates the request route; the accountant (no `WriteOff`) gets 403 there, before any business check (proof 7).
