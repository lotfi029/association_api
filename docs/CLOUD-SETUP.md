# Cloud dev environment (CLOUD-0A)

Scripts to bring up the API in an empty **Linux cloud container** (Claude Code on the web). They
are not for local Windows. **Branch: `api-next`.** It was created from `master` after the
`web-support-b1.3` merge. Never use `origin/web-support-b1`.

> **Status: unverified.** CLOUD-0A wrote these scripts in a session whose network policy blocked
> the .NET SDK hosts, and where the env vars below were not set. See PROGRESS.md `## CLOUD-0A`:
> nothing there is reported as passing. The first session with network access and the env vars
> set runs `scripts/cloud-verify.sh`, and fixes whatever it finds before any feature code.

## Rule for every cloud API session

**Run `scripts/cloud-verify.sh` first. If it fails, fix the environment before any feature code.**

`docs/CLOUD-RUN-PROMPT.md` doesn't exist in this repo, so the rule is recorded here and in
`docs/CLOUD-RUN-PLAN.md` §5 instead.

## Before the first run: environment settings

Set these in the cloud environment settings (the environment menu in the session title bar, then
**Edit**). **Names only; the values never go into the repo, a file, a log or the chat.**

| Env var | Used for |
|---|---|
| `AMS_SEED_ADMIN_PASSWORD` | The seeded `admin@local` password (`AdminSeeder` reads exactly this name). The API refuses to boot on an empty database without it. |
| `AMS_TEST_PASSWORD` | The password of every `kproof.<role>@local` login. It also becomes `admin@local`'s password after the forced change (see below). **Must differ from `AMS_SEED_ADMIN_PASSWORD`.** It must satisfy the password policy: at least 8 characters, with an uppercase letter, a lowercase letter and a digit. |

The scripts fail with a clear message if either var is unset, empty, or equal to the other.

### Network allowlist

Add these hosts to the environment's allowed domains (or use a broader access level):

| Host | Why |
|---|---|
| `dot.net`, `builds.dotnet.microsoft.com`, `dotnetcli.azureedge.net`, `dotnetcli.blob.core.windows.net`, `ci.dot.net` | `dotnet-install.sh` and the SDK 10.0.4xx download |
| `api.nuget.org` | NuGet restore and the `dotnet-ef` tool |
| `packages.microsoft.com` (optional) | Microsoft apt feed |
| `apt.postgresql.org` (optional) | PGDG apt, for postgresql-17 without Docker |
| Docker Hub: `registry-1.docker.io`, `auth.docker.io`, `production.cloudflare.docker.com` | The `postgres:17` image |

In the CLOUD-0A session, `api.nuget.org`, `packages.microsoft.com` and `registry-1.docker.io` were
reachable. Every .NET SDK host and `apt.postgresql.org` were blocked. Ubuntu's own apt only offers
SDK 10.0.104, which `global.json` (10.0.400, `latestPatch`) rejects, so the allowlist is required.

## Scripts (run from the repo root, in this order)

| Script | What it does |
|---|---|
| `scripts/cloud-setup.sh` | Idempotent setup, in five steps. **a)** Installs .NET SDK 10.0.4xx into `$HOME/.dotnet` with `dotnet-install.sh --channel 10.0`, falling back to `--jsonfile global.json`, then installs `dotnet-ef` as a global tool at the EF version in `Directory.Packages.props`. **b)** Starts Postgres on `localhost:5544`, mirroring `docker-compose.yml` (database `ams_modular`, user/password `postgres`/`postgres`, a throwaway dev value already committed there). It tries `docker compose up -d` (postgres:17) first, starting `dockerd` if needed. Only if that fails does it create an apt cluster `ams` on 5544 with the newest installed Postgres. It then logs `SHOW server_version`. **c)** Runs `dotnet build Ams.Modular.slnx -warnaserror`, then, for each context in SchemaOrder, generates `dotnet ef migrations script --idempotent` and applies it with `psql -v ON_ERROR_STOP=1`. The contexts are `SharedDbContext`, `HrDbContext`, `InventoryDbContext`, `SuppliersDbContext`, `BeneficiariesDbContext` and `KitchenDbContext`. This is the repo's own K1/K10 method, since the design-time factories ignore connection-string overrides (INV-FIX-7a/R5). **d)** Writes `$HOME/.ams-env` once per container: outside the repo, `chmod 600`, with a JWT key from `openssl rand -base64 48` that is never echoed. **e)** Creates the file-storage root `$HOME/ams-uploads` (outside the repo), starts the API in the background with `dotnet run --no-launch-profile` (log in `$HOME/ams-api.log`, pid in `$HOME/ams-api.pid`), and waits up to 120 s for `/health` = 200. |
| `scripts/cloud-seed-users.sh` | Creates one KPROOF employee and login per role, only if missing: Admin, HR, InventoryManager, Storekeeper, KitchenManager, Cook, Manager, Employee. Usernames are `kproof.<role>`, emails `kproof.<role>@local`, and the password is `AMS_TEST_PASSWORD`. It gives each login its role. Employees are keyed by a synthetic national id that passes the app's validator (`29001010199NN1`) **and** by username (the login by username must succeed). Everything runs in one node process (`scripts/kproof/seed-users.mjs`), which prints usernames only. |
| `scripts/cloud-kproof-data.sh` | Creates master data through the API (never SQL), each item only if missing, from `scripts/kproof/*.json` (UTF-8, no BOM, Arabic names). The data: warehouse `KPROOF-MAIN` (`KPROOF-مخزن رئيسي`); kitchen `KPROOF-مطبخ`; suppliers `KPROOF-DON-A` (DonorOrganisation) and `KPROOF-VEN-B` (Vendor); 2 categories; 3 units (kg and litre allow fractions, piece doesn't); 6 products `KPROOF-P01..P06` (4 batch-tracked with shelf life); and meal `KPROOF-كشري` with a 4-ingredient recipe. It then assigns the scopes: Storekeeper as keeper of `KPROOF-MAIN`, KitchenManager and Cook as staff of `KPROOF-مطبخ`. Those three log in **again** afterwards, and each checks its own `/mine` scope. |
| `scripts/cloud-verify.sh` | Runs the exit checks and stops at the first failure. It runs setup → seed-users → kproof-data **twice**, then checks: every `kproof.<role>@local` login returns 200; the catalog count is 153; role-claim counts are Admin 153, Storekeeper 37, InventoryManager 74, KitchenManager 39, Cook 23, HR 27, Manager 7, Employee 3; `\dt kit.*` shows 25 tables. Finally it runs `cloud-fresh-check.sh`. |
| `scripts/cloud-fresh-check.sh` | Fresh-database bring-up. It creates `ams_modular_fresh`, applies the six idempotent scripts, and boots a second instance on `:5281` with the connection-string env override and background loops off. It checks `/health` = 200 and catalog = 153, then stops the instance and drops `ams_modular_fresh`. It never touches `ams_modular`. |
| `scripts/cloud-stop.sh` | Stops the API. `--db` also stops Postgres (`docker compose stop` or `pg_ctlcluster stop`). No data is deleted. |

Shared pieces: `scripts/cloud-common.sh` (bash helpers, sourced) and `scripts/lib/ams-client.mjs`
(the node fetch client).

**Re-run:** every script is idempotent, so just run it again. `cloud-setup.sh` skips the SDK,
Postgres, the database, `$HOME/.ams-env` and the API when each is already in place. Migrations are
idempotent scripts. **Stop:** `scripts/cloud-stop.sh`, or `scripts/cloud-stop.sh --db`.

To use the API from your own shell, run `source $HOME/.ams-env`. The admin login is `admin@local`,
and the test logins are `kproof.<role>@local`.

## The admin password in the cloud database

Every account with a login starts with **MustChangePassword**, and until it's changed every route
except `POST /api/auth/change-password` returns 401. The seeded admin is no exception. In the
cloud database, which is a throwaway, the scripts handle this as follows:

- The admin login tries `AMS_SEED_ADMIN_PASSWORD` first. If the forced change is pending, it
  changes the password to **`AMS_TEST_PASSWORD`**.
- On later runs the seed password no longer works, so the login falls back to
  `AMS_TEST_PASSWORD`. That costs one failed attempt per run, which a successful login resets.
- Test users are granted access with a random temporary password that exists only in memory. They
  log in with it and change it to `AMS_TEST_PASSWORD`. If a later login with `AMS_TEST_PASSWORD`
  fails, the admin resets the password to a new temporary one and the change is repeated.

## Known limits

- **Rate limit.** `/api/auth/login`, `/refresh` and `/change-password` share 10 requests per
  minute per IP. The app and its config are unchanged. On a 429 the node client waits for
  `Retry-After`, or 61 s if the header is missing. The first `cloud-seed-users.sh` run needs
  about 27 auth calls, so it takes 2 to 3 minutes. Tokens are reused within one process.
- **Recovery reset.** If a test user already had `AMS_TEST_PASSWORD` and it then stops working
  (e.g. the variable changed), the reset-then-change path can hit password history
  (`PasswordReused`, the last 5 passwords). In that case, change `AMS_TEST_PASSWORD` or use a
  fresh database.
- **Postgres version.** Postgres 16 is used only when Docker can't run. It is logged, and
  docker-compose still pins 17.
- **JWT key.** The key is per container, so tokens don't survive a new container. Nothing else
  depends on it.
- **Inactive rows.** A KPROOF row that someone deactivated is found by name and left as it is.
  The scripts never reactivate, edit or delete anything.
- **Scope.** The scripts only create what they need. They don't do stock receipts or
  distributions; feature sessions build those on top.
