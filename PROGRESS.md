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
