# Production deploy plan: Hostinger VPS + Docker

**Target:**
- one Hostinger VPS (Ubuntu, Docker already installed);
- one domain or subdomain (written below as `ams.example.com`);
- **real production**: a clean database from migrations + the seeder, real users only, daily backups, never reset.

**Images:** built by **GitHub Actions** and pushed to **GHCR**. The VPS only pulls the images and restarts.

## 1. Architecture

```
Internet ──443/80──▶ [web]  Caddy 2: TLS (Let's Encrypt), Angular files, reverse proxy
                        │  /api/*, /health*  ──▶ [api]  ASP.NET Core 10, :8080 (not published)
                        │                              │
                        │                              ├─▶ [db] postgres:17 (not published; volume pgdata)
                        │                              └─▶ volume uploads (/data/uploads)
                     [migrate] one-shot: psql applies the 7 idempotent EF scripts, then exits
                     [backup]  daily pg_dump + uploads tar → /opt/ams/backups (14 days)
```

**Why this shape:**
- **Same origin.** The web calls the relative `/api` already, so there's no CORS: `Cors:AllowedOrigins` stays empty. The access token never crosses origins.
- **Caddy is the only container with published ports.** That matters because Docker bypasses `ufw` for published ports, so the API and Postgres are reachable from the internal network only.
- **Migrations use the same documented path** as `docs/FINANCE-DEPLOY.md`: one idempotent script per context, in the `MIGRATION_CONTEXTS` order. The scripts are generated in CI and applied with `psql -v ON_ERROR_STOP=1 --single-transaction`. There's no EF at runtime, and nothing migrates on API startup.
- **The seeder runs on API start**, as it does today. The first boot needs `AMS_SEED_ADMIN_PASSWORD`, and the admin must change it at first login.
- **Never in production:**
  - `cloud-*.sh`;
  - `scripts/kproof/*`;
  - KPROOF users or data;
  - the dev database (it's never promoted).

## 2. What gets built

### API repo (`association_api`)

| File | Content |
|---|---|
| `src/Api/Dockerfile` | A multi-stage build: `mcr.microsoft.com/dotnet/sdk:10.0` → `publish -c Release` → `mcr.microsoft.com/dotnet/aspnet:10.0`. <br>• Runs as a non-root user (`$APP_UID`). <br>• `ASPNETCORE_URLS=http://+:8080` and `ASPNETCORE_ENVIRONMENT=Production`. <br>• `HEALTHCHECK` on `/health`. <br>• `ICU` (no invariant mode, because Arabic collation and sorting are needed). |
| `deploy/migrate/Dockerfile` + `deploy/migrate/run.sh` | Based on `postgres:17-alpine`. It holds the 7 scripts `NN-<Context>.sql` that CI generates with `dotnet ef migrations script --idempotent`. `run.sh` waits for the DB, then applies each script in order with `ON_ERROR_STOP=1 --single-transaction`, and exits non-zero on the first failure. |
| `.dockerignore` | `bin/`, `obj/`, `.git`, `docs`, `scripts/kproof`, `*.dump`, uploads. |
| `deploy/compose.prod.yml` | The services `db`, `migrate`, `api`, `web` and `backup`. <br>• **Fixed network** `ams_net` with subnet `172.30.0.0/24`, so `ForwardedHeaders:KnownNetworks` can trust Caddy. <br>• **`depends_on`:** db healthy → migrate `service_completed_successfully` → api healthy → web. <br>• **Volumes:** `pgdata`, `uploads`, `caddy_data`, `caddy_config`, plus the bind mount `/opt/ams/backups`. <br>• `restart: unless-stopped`; json-file logs `max-size 10m`, `max-file 5`; `mem_limit` per service. |
| `deploy/.env.example` | Every variable, with **placeholders only** (see §4). |
| `deploy/backup/backup.sh` | `pg_dump -Fc` + a `tar` of the uploads, dated. Keeps 14 days (the VPS has a cron job, or a `backup` container with a loop and `sleep`). Exits non-zero, and logs it, on failure. |
| `deploy/deploy.sh` | Run on the VPS: `./deploy.sh <tag>`. In order: <br>1. pull the images; <br>2. **`pg_dump` before migrating** (`pre-<tag>-<date>.dump`); <br>3. `migrate`; <br>4. start `api` and `web`; <br>5. wait for `/health/ready`; <br>6. print the money checks. <br>It refuses to continue if any step fails. |
| `deploy/rollback.sh` | `./rollback.sh <previous-tag> [dump]`: either the previous images only (when no migration ran), or `pg_restore` of the pre-deploy dump + the previous images. It asks for confirmation. |
| `deploy/checks.sh` | The readiness counts (catalog 200, `fin` 30 tables / 12 sequences) and `fin_balance_check.sql`, `fin_sponsorship_check.sql`, `fin_loan_check.sql` (0 rows), run in the `db` container. |
| `.github/workflows/release.yml` | On push to `master` (and manual dispatch): <br>• the gates (build `-warnaserror`, format); <br>• generate the 7 idempotent scripts; <br>• build and push `ghcr.io/lotfi029/ams-api:<sha>` + `:latest` and `ams-migrate:<sha>` + `:latest`; <br>• cache with `type=gha`. |
| `docs/DEPLOY-HOSTINGER.md` | The runbook: §5 and §6 of this plan, written against the files above. |

### Web repo (`association_web`)

| File | Content |
|---|---|
| `Dockerfile` | `node:22-alpine` → `npm ci` → `ng build --configuration production` → `caddy:2-alpine`, with `dist/<app>/browser` at `/srv` and the `Caddyfile`. |
| `Caddyfile` | `{$DOMAIN}` with the ACME email `{$ACME_EMAIL}`. <br>• `encode zstd gzip`. <br>• `handle /api/* /health*` → `reverse_proxy api:8080`, with `request_body max_size 12MB` (the API allows 10 MB uploads). <br>• `handle` → `root /srv`, `try_files {path} /index.html`, `file_server`. <br>• **Cache:** hashed `*.js|*.css|*.woff2` get `Cache-Control: public, max-age=31536000, immutable`; `index.html` gets `no-cache`. <br>• **Headers:** HSTS (1 year), `X-Content-Type-Options nosniff`, `Referrer-Policy strict-origin-when-cross-origin`, `X-Frame-Options DENY`, `Permissions-Policy` (camera, microphone and geolocation off), and a CSP that allows `self`, the inline styles Angular needs and `fonts.googleapis.com` / `fonts.gstatic.com` if used. <br>• `-Server` removes the Server header. |
| `.dockerignore` | `node_modules`, `dist`, `e2e`, `.angular`, `.git`, `docs`, `design`. |
| `.github/workflows/release.yml` | On push to `master`: lint, test, the prod build, the hex gate, the secret grep; then build and push `ghcr.io/lotfi029/ams-web:<sha>` + `:latest`. |

## 3. API configuration in production

These are environment variables in `/opt/ams/.env`, read by the compose file.

| Variable | Value |
|---|---|
| `ConnectionStrings__DefaultConnection` | `Host=db;Port=5432;Database=ams_modular;Username=ams_app;Password=${DB_APP_PASSWORD}`. **A non-superuser app role** that owns the schemas, created by the migrate step's bootstrap (`deploy/migrate/00-bootstrap.sql`, idempotent). The superuser password is used only by migrate and backup. |
| `JwtSettings__Key` | 64+ random characters (`openssl rand -base64 64`). |
| `AMS_SEED_ADMIN_PASSWORD` | A strong one-time value. Change it at first login. |
| `FileStorage__RootPath` | `/data/uploads` (the volume). |
| `ForwardedHeaders__KnownNetworks__0` | `172.30.0.0/24`. |
| `Cors__AllowedOrigins` | (empty: same origin). |
| `ASPNETCORE_ENVIRONMENT` | `Production` (no OpenAPI/Scalar, because they're mapped only in Development). |

**Check during the build session:** whether the API needs persistent Data Protection keys. If it uses Data Protection anywhere, persist the keys to a volume (`/data/keys`); otherwise record "not used".

## 4. Secrets

- **Where they live:** only in `/opt/ams/.env` on the VPS (`chmod 600`, owner `deploy`) and in the GitHub repo secrets (none needed for the build, since GHCR uses `GITHUB_TOKEN`).
- **Never** in git, an image layer, a log or a chat. The CI secret grep and `.dockerignore` enforce it.

| Name | Generate with |
|---|---|
| `POSTGRES_PASSWORD` | `openssl rand -base64 32` |
| `DB_APP_PASSWORD` | `openssl rand -base64 32` |
| `JWT_KEY` | `openssl rand -base64 64` |
| `AMS_SEED_ADMIN_PASSWORD` | 16+ characters, mixed, with a digit and a symbol |
| `DOMAIN`, `ACME_EMAIL` | your subdomain and email |
| `IMAGE_TAG` | the git sha being deployed (default `latest`) |

## 5. VPS one-time setup (manual, about 30 min)

1. **DNS:** an `A` record from `ams.example.com` to the VPS IP (plus `AAAA` if the VPS has IPv6). Wait until `dig +short ams.example.com` shows the IP.
2. **SSH hardening:**
   - create a `deploy` user in the `docker` group;
   - SSH key login only (`PasswordAuthentication no`, `PermitRootLogin no`);
   - `apt install fail2ban unattended-upgrades`.
3. **Firewall:** `ufw default deny incoming; ufw allow 22,80,443/tcp; ufw enable`. Also enable the Hostinger panel firewall with the same three ports.
4. **Docker:** check `docker compose version` (v2). Set the daemon's log rotation in `/etc/docker/daemon.json`.
5. **GHCR access:** a fine-grained PAT with `read:packages` → `docker login ghcr.io -u lotfi029`. Alternatively, make the packages public, but private is recommended.
6. **Files:** `mkdir -p /opt/ams/backups` → copy `deploy/` from the API repo → `cp .env.example .env` → fill in §4 → `chmod 600 .env`.
7. **Backups off the server:** enable Hostinger's weekly VPS snapshot, and copy `/opt/ams/backups` daily off the box. `rclone` to Google Drive or S3 is optional but recommended, because a backup on the same disk isn't a backup.

## 6. First deploy and verify

1. `./deploy.sh <sha>`. Watch for: db healthy → migrate exit 0 (7 scripts) → api healthy → Caddy gets its certificate.
2. `./checks.sh`: catalog 200; `fin` 30 / 12; the three money checks, 0 rows each.
3. Browser:
   - `https://ams.example.com` shows the padlock;
   - log in as admin with the seed password → forced change → new password;
   - create the real users and roles from HR;
   - set the Finance opening date and opening balances, and enter existing loans as **opening loans** (`FINANCE-DEPLOY.md`).
4. `curl -I https://ams.example.com` shows the security headers. `curl https://ams.example.com/openapi/v1.json` returns 404. A port scan from outside shows only 22, 80 and 443.
5. Run `backup.sh` once by hand, then restore it into a scratch DB to check the round trip: `pg_restore --list` + `checks.sh` against it.

## 7. Updates and rollback

- **Update:**
  - merge to master;
  - CI pushes `:<sha>`;
  - on the VPS run `./deploy.sh <sha>`. It always takes the pre-migration dump.
  - An optional later step: a `deploy` workflow over SSH (`workflow_dispatch`, with an SSH key secret). It isn't in v1, so prod changes are only made by hand.
- **Rollback:** `./rollback.sh <prev-sha>`. Restoring the DB is needed only if the failed release ran a migration, and it loses data written since the dump. That's why deploys should happen out of hours.

## 8. Before or soon after go-live (from `CODE-REVIEW-2026-10.md`)

Deploying before the fixes is acceptable, but schedule CR-API and CR-WEB right after. With this pipeline, they're one `deploy.sh` each.

The three that touch **real data** in production:
- **INV-1:** expired batches through a back-dated distribution.
- **FIN-1:** a sponsorship payment approved onto a completed or cancelled sponsorship.
- **WEBF-1:** a duplicate loan if the read after saving fails.

Until they're fixed, tell users not to back-date distributions, and to refresh the loan list before saving a loan again. **WEB-1** (two tabs log the user out) is an annoyance, not a data risk: tell users to work in one tab.

## 9. Sessions

| # | Session | Repo | Prompt |
|---|---|---|---|
| 1 | **DEPLOY-API**: Dockerfile, migrate image, `deploy/` folder, CI | api | `DEPLOY-API-PROMPT.md` |
| 2 | **DEPLOY-WEB**: Dockerfile, Caddyfile, CI | web | `DEPLOY-WEB-PROMPT.md` |
| 3 | **You**: §5 + §6 on the VPS | — | this plan |

Sessions 1 and 2 are independent; run them in parallel. Both end with the images in GHCR. A full local `docker compose` run of the stack is part of session 1's proof: it pulls the web image if session 2 has pushed it; otherwise it uses a stub `web` service and records that.
