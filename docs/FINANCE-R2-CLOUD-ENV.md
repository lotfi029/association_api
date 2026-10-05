# Cloud environments for the two rev. 2 sessions (R2-FIX-1 API, then the R2 web)

Both sessions run in **Claude Code on the web**. A cloud container starts empty and sees **only what is pushed to GitHub**, so:
1. the plan documents go into the repos;
2. each environment gets its variables and the setup script `ams-cloud-init.sh`;
3. each prompt starts with the cloud preamble in §5.

The API repo already has proven cloud scripts (`scripts/cloud-setup.sh`, `cloud-seed-users.sh`, `cloud-kproof-data.sh`, `cloud-verify.sh`, `cloud-fresh-check.sh`, `cloud-stop.sh`). On `finance-r2` they already expect rev. 2's counts:
- catalog 200;
- FinanceManager 39, Accountant 25, LoansOfficer 3;
- `fin` 30 tables.

The setup script only installs the tools, and these scripts do the rest when the session runs `ams-up` / `ams-verify`.

---

## 1. Before you start (local, once)

**API repo** `D:\Freelance\Association\repos\accosiation_api`, branch `finance-r2`. I copied the rev. 2 docs into `docs/`:
- `FINANCE-R2-ANALYSIS.md`, `FINANCE-R2-PLAN.md`, `FINANCE-R2-EXEC-REVIEW.md`;
- `FINANCE-R2-IMPLEMENTATION-REVIEW.md`, `FINANCE-R2-FIX1-PROMPT.md`;
- `FINANCE-R2-WEB-PLAN.md`, `FINANCE-R2-CLOUD-ENV.md`;
- `ams-cloud-init.sh`.

```powershell
cd D:\Freelance\Association\repos\accosiation_api
git switch finance-r2
git add docs/FINANCE-R2-*.md docs/ams-cloud-init.sh
git commit -m "docs: rev. 2 plans, review and cloud environment for R2-FIX-1"
git push origin finance-r2
```

**Web repo** `D:\Freelance\Association\repos\association_web`, branch `master`. I copied:
- `docs/FINANCE-R2-WEB-PLAN.md`, `docs/FINANCE-R2-WEB-PROMPT.md`, `docs/FINANCE-R2-CLOUD-ENV.md`;
- `design/finance-r2-variations.html`, `design/finance-v2-prototype.html`.

```powershell
cd D:\Freelance\Association\repos\association_web
git switch master
git add docs/FINANCE-R2-*.md design/finance-r2-variations.html design/finance-v2-prototype.html
git commit -m "docs: Finance rev. 2 web plan, chosen variants and prototype"
git push origin master
```

**GitHub access:** the Claude GitHub app needs **write** on both repos. The web session also clones the API, so the web environment needs read on `association_api`. Attach it as a second repo if the UI offers that.

---

## 2. Two environments

You create them once (environment menu in the session title bar → **Add / Edit**). They are identical except for two variables.

| | `ams-api-r2` (session R2-FIX-1) | `ams-web-r2` (session R2W) |
|---|---|---|
| Repo / branch to open | `association_api` / **`finance-r2`** (the session creates `finance-r2-fix1`) | `association_web` / **`master`** (the session creates `finance-r2-web`) |
| `AMS_API_BRANCH` | `finance-r2` (informational) | **`finance-r2-fix1`**, which must be pushed by the API session first |
| Setup script | `ams-cloud-init.sh` (the whole file) | the same file |
| First command in the session | `ams-verify` (the full gate), then `ams-up` whenever `/health` stops answering | `ams-web-up` (API + data + `ng serve`) |

### 2.1 Network access

Pick **Full** if you can. Otherwise pick **Custom** with these hosts:

| Hosts | Why |
|---|---|
| `dot.net`, `builds.dotnet.microsoft.com`, `dotnetcli.azureedge.net`, `dotnetcli.blob.core.windows.net`, `ci.dot.net` | .NET SDK 10.0.4xx (`global.json`; Ubuntu's 10.0.1xx is rejected) |
| `api.nuget.org` | restore + `dotnet-ef` (easy to forget) |
| `archive.ubuntu.com`, `security.ubuntu.com`, `apt.postgresql.org`, `www.postgresql.org` | apt: Postgres 17 (PGDG key), libicu, psql |
| `registry-1.docker.io`, `auth.docker.io`, `production.cloudflare.docker.com` | `postgres:17` image, if Docker exists (the scripts fall back to apt) |
| `deb.nodesource.com` | Node 22, only if the image has no Node ≥ 20 |
| `registry.npmjs.org` | `npm ci` (web + e2e/cloud) |
| `playwright.azureedge.net`, `cdn.playwright.dev`, `playwright.download.prss.microsoft.com` | Chromium for the web proofs, if not preinstalled |
| `github.com`, `codeload.github.com` | cloning the API next to the web |

### 2.2 Environment variables

**Secrets:** type them only into the environment settings. They never go into a file, a commit, a prompt or the chat.

| Name | Env | Value rule | Read by |
|---|---|---|---|
| `AMS_SEED_ADMIN_PASSWORD` | both | Any strong value. | `AdminSeeder` on the empty DB (the API won't boot without it); the first admin login |
| `AMS_TEST_PASSWORD` | both | **Different** from the one above. At least 10 characters, with upper, lower, digit and symbol. | Every `kproof.<role>@local` login, including `kproof.loansofficer`, and the admin after the forced change |

**Non-secret** (plain values):

| Name | `ams-api-r2` | `ams-web-r2` | Read by |
|---|---|---|---|
| `AMS_API_REPO` | `https://github.com/lotfi029/association_api.git` | same | the setup script (clone, web only) |
| `AMS_API_BRANCH` | `finance-r2` | `finance-r2-fix1` | the setup script (web clone/checkout) |
| `AMS_KPROOF_CONFIRM` | `ams_modular` | `ams_modular` | the kproof DB guard (`proofs/lib.mjs`). A fresh-DB run overrides it per command: `AMS_KPROOF_DB=ams_modular_finr2_fresh AMS_KPROOF_CONFIRM=ams_modular_finr2_fresh AMS_API_URL=http://localhost:5281 …` |
| `AMS_API_URL` | `http://localhost:5280` | `http://localhost:5280` | kproof proofs, the web e2e helpers |
| `AMS_WEB_URL` | — | `http://localhost:4200` | `e2e/cloud/login.mjs` |
| `DOTNET_CLI_TELEMETRY_OPTOUT` | `1` | `1` | dotnet |
| `DOTNET_NOLOGO` | `1` | `1` | dotnet |
| `NG_CLI_ANALYTICS` | — | `false` | Angular CLI (no interactive prompt) |

**Do not set** these. The scripts generate or use them per container:
- `JwtSettings__Key` and `ConnectionStrings__DefaultConnection` (written by `cloud-setup.sh` to `$HOME/.ams-env`, chmod 600);
- `ASPNETCORE_ENVIRONMENT` (written by `cloud-setup.sh` to `$HOME/.ams-env`);
- `AMS_ADMIN_USER` / `AMS_ADMIN_PASSWORD` (LOCAL mode only);
- `POSTGRES_PASSWORD` (the cloud DB uses the compose default, which the design-time factories expect);
- `AMS_API_DIR` (the default `<web>/../accosiation_api` is where the setup script clones).

---

## 3. The setup script

The script is `ams-cloud-init.sh` (in `docs/` of the API repo, next to this file). Paste the **whole file** into each environment's **Setup script** field.

**What it does (idempotent, tools only):**
1. Detects the repo: `Ams.Modular.slnx` means API, `angular.json` means web. Warns, by name only, if a secret is missing or the two are equal.
2. apt: `curl git jq openssl unzip libicu-dev postgresql-client postgresql-common`. Then the Postgres 17 server from PGDG (the distro Postgres if PGDG is blocked), with the default `main` cluster disabled. `cloud-setup.sh` creates its own cluster `ams` on **5544** when Docker is absent.
3. Node ≥ 20 (Node 22 from NodeSource if missing).
4. **Web only:** clones `AMS_API_REPO` at `AMS_API_BRANCH` into `../accosiation_api`, or fetches and checks it out if it is already there.
5. The .NET SDK 10.0.4xx via `dotnet-install.sh` (channel 10.0, then `--jsonfile global.json`), plus `dotnet-ef` at the EF version in `Directory.Packages.props`. Then `dotnet restore` + `dotnet build -warnaserror` to warm the caches, with the PATH added to `~/.bashrc`.
6. **Web only:** `npm ci` (the app and `e2e/cloud`), plus Playwright Chromium unless `/opt/pw-browsers` exists.
7. Installs three helpers in `/usr/local/bin`. None of them contains a secret.
   - **`ams-up`:** `cloud-setup.sh` → `cloud-seed-users.sh` → `cloud-kproof-data.sh`. That means Postgres :5544, migrations for the 7 contexts, `$HOME/.ams-env`, the API on :5280 (`/health`), the 12 `kproof.*` users, and the KPROOF master data. Re-runnable at any time.
   - **`ams-verify`:** `cloud-verify.sh`, which runs the whole gate twice, plus logins, catalog 200, role claims, `fin` = 30 and the fresh-DB bring-up.
   - **`ams-web-up`** (web): `ams-up` + `ng serve` on :4200 with the `/api` proxy, detached with `setsid nohup`.

**It never starts Postgres or the API**, because a setup-phase process doesn't survive into the session. The session does that with the helpers.

---

## 4. Order

1. Push the docs (§1). Create both environments (§2) with the setup script (§3).
2. **Session 1:** environment `ams-api-r2`, repo `association_api`, branch `finance-r2`.
   - Paste the API preamble (§5.1), then `docs/FINANCE-R2-FIX1-PROMPT.md` (from its "---" line).
   - Plan mode → review → run.
   - It pushes `finance-r2-fix1`.
3. **Session 2:** environment `ams-web-r2` (with `AMS_API_BRANCH=finance-r2-fix1`), repo `association_web`, branch `master`.
   - Paste the web preamble (§5.2), then `docs/FINANCE-R2-WEB-PROMPT.md`.
   - Plan mode → review → run.

---

## 5. Cloud preambles (paste **before** each prompt)

### 5.1 API session (R2-FIX-1)

```
You are a Claude Code CLOUD session (Linux container) on association_api. These cloud rules override any local
instruction in the prompt below:

1. Paths: every "D:\Freelance\Association\docs\<file>" in the prompt means "docs/<file>" in this repo (they are
   committed on finance-r2). There is no Windows box, no Docker container "ams-modular-postgres", no user-secrets.
2. Environment gate, before any code: run `ams-verify` (= scripts/cloud-verify.sh). If it fails, fix only scripts/ or
   docs/ until it passes, and record that in PROGRESS «Cloud environment». Afterwards use `ams-up` whenever
   GET http://localhost:5280/health is not 200 (re-run it; it is idempotent). Never start the API from a background
   tool call that may be killed - only through ams-up.
3. Database: the cloud dev DB is ams_modular on localhost:5544, freshly created by the scripts (no history, no dev data
   from earlier sessions). Proofs create their own KPROOF data; the kproof guard is AMS_KPROOF_CONFIRM=ams_modular.
   The "pg_dump of dev before the migration" still applies (dump to $HOME, never into the repo). The fresh DB is
   ams_modular_finr2_fresh via scripts/cloud-fresh-check.sh's method, with a second API on :5281.
4. Branch: create finance-r2-fix1 from origin/finance-r2. Commit, then PUSH after every commit (the container can end
   at any time). Never push or merge master.
5. Secrets: AMS_SEED_ADMIN_PASSWORD and AMS_TEST_PASSWORD are in the environment. Never print, echo, trace or write
   them; grep the staged diff for both values before every commit (0 hits).
6. Anything that cannot run in the cloud goes to PROGRESS «Deferred to local» with the reason - never report a proof
   that did not run. The only stop: Postgres or the API won't start after 3 retries of ams-up.
```

### 5.2 Web session (R2W)

```
You are a Claude Code CLOUD session (Linux container) on association_web. These cloud rules override any local
instruction in the prompt below:

1. Paths: "D:\Freelance\Association\docs\FINANCE-R2-WEB-PLAN.md" etc. = docs/<file> in this repo;
   finance-r2-variations.html and finance-v2-prototype.html = design/<file>. The API repo is checked out at
   ../accosiation_api on branch $AMS_API_BRANCH (finance-r2-fix1); read its contracts, endpoints, FinanceEnumLabels.cs
   and PROGRESS there. If ../accosiation_api is missing, stop and report (the setup script's clone failed).
2. Environment, before any code: run `ams-web-up` (API on :5280 with the 12 kproof users + KPROOF data, then ng serve on
   :4200 through proxy.conf.json). Then `cd ../accosiation_api && node scripts/kproof/proofs/run.mjs fin10 fin11` once,
   so the loan data the web proofs reuse exists (AMS_KPROOF_CONFIRM=ams_modular is set). Re-run ams-web-up whenever
   :5280/health or :4200 stop answering. Never start them from a background tool call that may be killed.
3. Proofs: e2e/cloud/*.mjs with Playwright headless Chromium, logging in as kproof.<role>@local with AMS_TEST_PASSWORD
   (kproof.loansofficer exists; the Kitchen-only accountant is scoped through e2e/cloud/scope-kitchen-accountant.mjs).
   Nothing writes credentials or storage state to disk.
4. Branch: create finance-r2-web from origin/master. Commit, then PUSH after every commit. Never push or merge master.
   The API repo is read-only for this session (no commits there).
5. Secrets: never print, echo or write AMS_SEED_ADMIN_PASSWORD / AMS_TEST_PASSWORD; grep the staged diff before every
   commit (0 hits).
6. Anything that cannot run in the cloud goes to PROGRESS «Deferred to local» with the reason - never report a proof
   that did not run. The only stop: Postgres or the API won't start after 3 retries of ams-web-up.
```

---

## 6. Checks the first minutes should show

| Session | Must show |
|---|---|
| API | `ams-verify` ends with «ALL CLOUD-0A CHECKS PASSED»: <br>• two idempotent passes; <br>• 12 logins 200; <br>• catalog 200; <br>• Admin 200 / FinanceManager 39 / Accountant 25 / LoansOfficer 3 / others unchanged; <br>• `kit` 31, `inv` 28, `fin` 30; <br>• the fresh DB OK. <br>`dotnet --version` 10.0.4xx; `dotnet ef --version` = the EF version in `Directory.Packages.props`. |
| Web | `ams-web-up` prints API 200 and web 200. `../accosiation_api` is at `finance-r2-fix1` (with `git log -1`). `ng lint` and `ng build --configuration production` are clean. The Playwright login works for FinanceManager, Accountant, LoansOfficer and KitchenAccountant. |

**If a check fails:**
- The usual causes are a missing allowlist host (§2.1) or an unset or equal secret (§2.2).
- Fix the environment settings, then start a **new** session: a changed variable or setup script reaches only new sessions.
