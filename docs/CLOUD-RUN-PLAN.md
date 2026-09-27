# Plan: run the remaining sessions in Claude Code on the web (cloud)

## 1. Goal

Run the planned sessions in cloud sessions against the GitHub repos, instead of on the local machine, without losing work, secrets or proof quality:
- **API:** DS → KW → KS → SE → MC
- **Web:** M9.5 → DS → KW → KS → SE → MC

Each session gets its instructions from the plan files in `docs/` and the prompt you paste. See `CLOUD-SESSION-CHECKLIST.md` for the file list.

**Costing reminder:** the costing sessions (MC) show the cost of **one single meal (one serving)** as the headline, both ingredients and money, with the recipe-batch figures second. This is decision C6 in `KITCHEN-COSTING-PLAN.md`, which was amended today.

---

## 2. What changes when a session runs in the cloud

| Local run (today) | Cloud run | Rule for the cloud |
|---|---|---|
| Your dev PostgreSQL `ams_modular` with real history and KPROOF data | An empty container: no database, no .NET SDK, no seeded users | **Session 0** builds a committed, repeatable setup script. Every session starts by running it. |
| Both repos side by side (`../accosiation_api`) | One repo per session, by default | Web sessions clone the API repo into `../accosiation_api` when the session has GitHub access to it; otherwise they use the plan text and say so. |
| "Never push" | Unpushed work is lost when the container ends | **Commit, then push the working branch at the end of every commit.** Never merge; never push to `main`. |
| Credentials typed into your local session | — | Passwords and connection strings come **only from environment variables** set in the cloud environment settings. Nothing sensitive in files, commits or logs. |
| Windows curl mangled Arabic (the B1.1 `?` rows) | Linux, UTF-8 by default | Still send Arabic from UTF-8 files or node (existing rule). |

---

## 3. Branches

| Repo | Work branch | Base | Merge at the end (by you) |
|---|---|---|---|
| API `accosiation_api` | **`api-next`** (created by CLOUD-0A from `master` after the `web-support-b1.3` merge, `7b01ab5`) | `master` (B1, B1.1, B1.2, B1.3 and the docs commits, all merged) | Merge into the API default branch **first** |
| Web `association_web` | **`web-next`** (new; your local `master` pushed as `web-next`, so the remote `master` is not touched) | `master` (M0.1…M9.4, plus docs and prototype v3.4) | Merge `web-next` into `master` **after** the API merge |

**Never use `origin/web-support-b1`** (it holds the unwanted revert PR #4). `web-support-b1.3` is merged into `master`; every cloud API session works on **`api-next`** (CLOUD-0A onward).

The web keeps a separate branch, so `master` only moves when you decide. That keeps your existing release order: the API first, then the web.

---

## 4. Session order

| # | Repo | Session | Where | Notes |
|---|---|---|---|---|
| 0a | API | **CLOUD-0A bootstrap** | cloud | Setup script, dev database, seed, test users. No feature code. |
| — | API | **B1.3 data repair** | **local only** | It repairs 35 corrupted rows in **your local** database. A fresh cloud database doesn't have them, so running it in the cloud proves nothing. The Storekeeper role-name fix, if it lives in the seeder, can be a cloud commit. |
| 1 | API | DS-A | cloud | `DIST-BY-SOURCE-PROMPT.md` A |
| 2 | API | KW-A | cloud | `KITCHEN-WORKFLOW-PROMPT.md` A |
| 3 | API | KS-A1 + KS-A2 | cloud | `KITCHEN-SEPARATION-PROMPT.md` A |
| 4 | API | SE-A1..A3 | cloud | `KITCHEN-SEASONS-PROMPT.md` A |
| 5 | API | MC-A1 + MC-A2 | cloud | `KITCHEN-COSTING-PROMPT.md` A (per-meal costing, C6) |
| 0b | Web | **CLOUD-0B bootstrap** | cloud | Node, Angular, API clone and run, Playwright login helper |
| 6 | Web | M9.5 | cloud | `M9.5-PROMPT.md` B |
| 7 | Web | DS-W | cloud | `DIST-BY-SOURCE-PROMPT.md` B |
| 8 | Web | KW-W | cloud | `KITCHEN-WORKFLOW-PROMPT.md` B |
| 9 | Web | KS-W1 + W2 | cloud | `KITCHEN-SEPARATION-PROMPT.md` B |
| 10 | Web | SE-W | cloud | `KITCHEN-SEASONS-PROMPT.md` B |
| 11 | Web | MC-W | cloud | `KITCHEN-COSTING-PROMPT.md` B |

**B1.3 timing:** the DS-A prompt says "after the B1.3 commit". Run B1.3 **locally before you push**, so its PROGRESS commit is on the branch. If you'd rather not wait, DS-A doesn't depend on B1.3's data, and the preamble tells the session to ignore that line.

Web session N needs API session N, so the web can start once the API has DS-A. You can interleave them (1 → 7 → 2 → 8 …) or do all the API first.

**Review:** after each session, paste its report here for review before starting the next. That's the same loop as before.

---

## 5. Session 0A: API bootstrap (reusable environment)

The session works out the details from the code; nothing is guessed. It then commits:

| Artifact | Content |
|---|---|
| `scripts/cloud-setup.sh` | Idempotent, safe to run many times:<br>• install the .NET SDK version in `global.json` (dotnet-install.sh), PostgreSQL (apt) and `jq`;<br>• start PostgreSQL, create role and database `ams_modular`;<br>• export the connection-string env var **name the app actually reads** (from `appsettings*.json` and `Program.cs`), built from `$AMS_DB_PASSWORD`;<br>• apply migrations the way the repo does it (startup migrate or `dotnet ef database update` per module, whichever CLAUDE.md says);<br>• start the API on `:5280` in the background and wait for `/health` (or the first 200). |
| `scripts/cloud-seed-users.sh` | As the seeded Admin (whose password comes from the env var the seeder reads, or `$AMS_ADMIN_PASSWORD`), create one KPROOF test employee plus a user per role: Admin, HR, InventoryManager, Storekeeper, KitchenManager, Cook, Manager, Employee.<br>• Passwords: `$AMS_TEST_PASSWORD`.<br>• Assign scopes: the Storekeeper to a KPROOF warehouse, the KitchenManager and Cook to a KPROOF kitchen.<br>• Usernames are printed to the log only; they are **not** written to files. |
| `scripts/cloud-kproof-data.sh` | The minimum KPROOF master data each later session expects: one warehouse, one kitchen, suppliers (one donor, one vendor), products with batch tracking, units. Arabic is sent from UTF-8 JSON files under `scripts/kproof/*.json`. |
| `docs/CLOUD-SETUP.md` | What the scripts do, the env vars needed (names only), how to re-run, known limits. |

**Environment variables to set in the cloud environment** (values never in the repo):
- `AMS_DB_PASSWORD`
- `AMS_ADMIN_PASSWORD` (or whatever variable the seeder reads, and the session tells you which)
- `AMS_TEST_PASSWORD`
- `AMS_JWT_KEY`, if the app needs one outside Development.

**Exit:**
- `scripts/cloud-setup.sh` then `cloud-seed-users.sh` then `cloud-kproof-data.sh` run clean **twice** in a row (idempotent);
- log in as each role → 200;
- catalog 153, with the role counts matching `RoleClaimSeeder`;
- a fresh-database bring-up works.

Commit `CLOUD-0A: reproducible cloud dev environment` and push.

**As built (CLOUD-0A):** see `docs/CLOUD-SETUP.md`. The cloud Postgres mirrors `docker-compose.yml`
exactly (port **5544**, database **`ams_modular`**, user/password `postgres`/`postgres`, a throwaway
dev value already committed there), so the hard-coded design-time connection strings keep working.
The env vars are **`AMS_SEED_ADMIN_PASSWORD`** (what `AdminSeeder` actually reads) and
**`AMS_TEST_PASSWORD`**; `AMS_DB_PASSWORD`/`AMS_ADMIN_PASSWORD`/`AMS_JWT_KEY` are not used (the JWT
key is generated per container into `$HOME/.ams-env`). Every API session starts with
`scripts/cloud-verify.sh`; if it fails, fix the environment before any feature code.

## 6. Session 0B: web bootstrap

| Artifact | Content |
|---|---|
| `scripts/cloud-setup-web.sh` | • Install the Node LTS version pinned in `.nvmrc` or `package.json` engines, and run `npm ci`.<br>• Clone the API repo into `../accosiation_api` at branch `web-support-b1.3`, if GitHub access allows, and run its `scripts/cloud-setup.sh`, seed users and KPROOF data.<br>• Start `ng serve` with the proxy to `:5280`. |
| `e2e/cloud/login.ts` (not a test suite; a helper) | Playwright login through the real `/login` page for a role. It reads the username from `AMS_USER_<ROLE>` and the password from `AMS_TEST_PASSWORD`. **It never writes credentials or storage state to disk.** |
| `e2e/cloud/latin-sweep.ts` | The Arabic-only sweep from KS W1, ready for KS-W1 to use. |
| `docs/CLOUD-SETUP-WEB.md` | How to run everything, the env var names, and the fallback when the API can't be cloned. |

**Exit:**
- the API is up from the clone;
- `ng build --configuration production` and `ng lint` clean;
- the login helper works for all six roles;
- `/employees` loads as Admin.

Commit `CLOUD-0B: web cloud environment` on `web-next` and push.

---

## 7. Proof modes

Every feature prompt ends with live proofs. In the cloud, the preamble (see the prompt file) makes the mode explicit:

| Mode | When | Rule |
|---|---|---|
| **cloud** (default) | Session 0 succeeded | All proofs run in the container against the local API and database from the setup scripts. Paste request, response and psql output into PROGRESS as before. |
| **deferred** | The environment can't run something (for example, no GitHub access to the API repo from the web session) | Implement, and prove everything that *can* run (build, lint, unit tests). List every live proof not run under **"Deferred to local"** in PROGRESS. **Never report a proof that didn't run.** |

---

## 8. Risks

| Risk | Mitigation |
|---|---|
| The setup script drifts as migrations are added | Each feature session re-runs `cloud-setup.sh` from scratch at the start and after its migration, and fixes the script in the same commit if it breaks. |
| A long session hits the container time limit mid-commit | Push after **every** commit (SE-A and MC-A have several). Each commit leaves the build green. |
| Secrets leak into logs | Scripts use `set +x` around secret use. PROGRESS never contains passwords or tokens. The session greps its own diff for the env var values before committing. |
| The web runs against a stale API | The web preamble pulls the latest `web-support-b1.3` in `../accosiation_api` and re-runs the setup before the proofs. |
| Local and cloud history diverge | After cloud work starts, stop committing to these branches locally. Pull before any local work, such as B1.3. |
