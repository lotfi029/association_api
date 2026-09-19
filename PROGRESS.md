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
