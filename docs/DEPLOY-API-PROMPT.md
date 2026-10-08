# Claude Code prompt: DEPLOY-API (association_api, one session)

Paste everything below the line into a cloud session on **association_api**. Start in **plan mode**.

---

You are making the API deployable to a Hostinger VPS with Docker, for **real production**. The spec is `docs/DEPLOY-HOSTINGER-PLAN.md`; read §1–§7. Also read `docs/FINANCE-DEPLOY.md`, `docs/KITCHEN-DEPLOY.md`, `scripts/cloud-common.sh` (`MIGRATION_CONTEXTS` order), `src/Api/Program.cs`, `src/Api/DI.cs` and CLAUDE.md.

**Branch:** `deploy-docker` from `origin/master`.

**No application behaviour changes.** Only containers, scripts, CI and docs. If something in the app blocks a container (a path, a missing config read), stop and list it under «Decisions taken» with the smallest possible change.

## Build (per the plan §2–§4)

1. **`src/Api/Dockerfile`** (multi-stage, non-root, `:8080`, HEALTHCHECK `/health`, ICU on) and **`.dockerignore`**.
2. **`deploy/migrate/`**:
   - `Dockerfile` based on `postgres:17-alpine`;
   - `run.sh`;
   - `00-bootstrap.sql`: idempotent. It creates the non-superuser `ams_app` role from `DB_APP_PASSWORD` and grants it ownership or usage of every module schema plus default privileges. Check what the migrations create (schemas, `ar_eg_icu` collation, triggers, sequences), so that `ams_app` can run the app but not DDL. If a migration needs the app role to own objects, record the exact grants.
   - `run.sh` applies `00-bootstrap.sql`, then `NN-<Context>.sql` in `MIGRATION_CONTEXTS` order, each with `psql -v ON_ERROR_STOP=1 --single-transaction`, and exits non-zero on the first failure.
3. **`deploy/compose.prod.yml`**:
   - the services `db`, `migrate`, `api`, `web`, `backup`;
   - the fixed network `172.30.0.0/24`, the `depends_on` chain and the volumes;
   - log rotation and `mem_limit`;
   - **only `web` publishes 80/443**.
   - The `web` image is `ghcr.io/lotfi029/ams-web:${IMAGE_TAG}`, built by the web session.
4. **`deploy/.env.example`** (placeholders only), **`deploy/deploy.sh`**, **`deploy/rollback.sh`**, **`deploy/checks.sh`** and **`deploy/backup/backup.sh`**:
   - `set -euo pipefail` in all of them;
   - `deploy.sh` always takes a `pg_dump` before migrating;
   - `rollback.sh` asks for confirmation before `pg_restore`;
   - backups keep 14 days.
5. **`.github/workflows/release.yml`**:
   - on push to `master` + `workflow_dispatch`;
   - gates: build `-warnaserror` and format (a CRLF copy, like `scripts/format-check.sh`);
   - generate the 7 idempotent scripts with the repo's `dotnet-ef` tool manifest;
   - build and push `ghcr.io/lotfi029/ams-api` and `ams-migrate` with tags `<sha>` + `latest`;
   - `permissions: packages: write`; buildx cache `type=gha`.
6. **Production config:**
   - `appsettings.Production.json` only if it's needed for non-secret values, such as the Serilog console format (JSON).
   - Check Data Protection usage and persist the keys if it's used.
   - Confirm that OpenAPI/Scalar are Development-only.
7. **`docs/DEPLOY-HOSTINGER.md`**: the runbook (plan §5–§7) written against the real file names. Add a pointer in README.

## Proof (in this container; Docker is available or installable here; record if it isn't)

1. `docker build` both images. Quote the image sizes, and that the runtime user isn't root (`docker run --rm … id`).
2. **Fresh stack:**
   - start `deploy/compose.prod.yml` with a test `.env` (random values generated in-session, never printed);
   - use a stub `web` (`caddy:2-alpine` with only the reverse proxy, on HTTP :80, `DOMAIN=:80`) if the web image isn't in GHCR yet;
   - expected: migrate exits 0 (quote the 7 scripts applied), the API is healthy, and `curl localhost/api/...` through the proxy works.
3. **Login:**
   - the admin logs in with the seed password;
   - `/api/auth/change-password` succeeds;
   - the catalog is 200.
4. `deploy/checks.sh`: `fin` 30 tables / 12 sequences; the three money checks, 0 rows each.
5. **The app runs as `ams_app`.** `SELECT current_user` in the API's connection (or the `pg_stat_activity` usename) shows `ams_app`, and `CREATE TABLE` as `ams_app` is refused.
6. **Exposure:** `docker compose ps` shows only `web` publishing ports. `curl /openapi/v1.json` → 404.
7. **Idempotence:**
   - `deploy.sh` run again: migrate is a no-op, and a `pre-…dump` is created;
   - `backup.sh` produces a dump + a tar;
   - `pg_restore` into a scratch DB + `checks.sh` there pass.
8. **CI:** `actionlint` on the workflow (install it). Push the branch and quote the workflow run if it triggers on a non-master push (otherwise use `workflow_dispatch`, and record it).
9. **Never** run `cloud-kproof-data.sh`, `cloud-seed-users.sh` or `kproof` against this stack: it simulates production.

## Rules

- **Secrets:** generated in-session, never printed, never committed. The secret grep over the staged diff = 0. `.env.example` has placeholders only.
- **Gates:** build `-warnaserror` and `scripts/format-check.sh`, with exits quoted; no app code changes beyond the minimal ones listed.
- **Git:** one commit per part (`DEPLOY-API-n: …`), pushed; a **draft PR into `master`**. Never push or merge `master`.

## Final summary

- the commits and the PR;
- the file list;
- the image names and sizes;
- the proof table, with each exit quoted;
- «Decisions taken» (`ams_app` grants, Data Protection, any app change);
- «Known gaps»;
- **the exact VPS commands** for plan §5–§6 with these files (copy-paste ready, with placeholders for the secrets).
