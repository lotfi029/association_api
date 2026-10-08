# Production runbook: Hostinger VPS + Docker

What runs where, how to set the VPS up once, how to deploy, check, back up and roll back. Written by DEPLOY-API against
the real files in `deploy/`; the design is `docs/DEPLOY-HOSTINGER-PLAN.md`.

**Production starts from the migrations + the seeders only.** Never run `scripts/cloud-*.sh`, `scripts/kproof/*`, or any
KPROOF user or data against it, and never promote the dev database.

## 1. The stack

| Service | Image | Notes |
|---|---|---|
| `db` | `postgres:17` | volume `pgdata`; no published port |
| `migrate` | `ghcr.io/lotfi029/ams-migrate:<sha>` | one-shot: `00-bootstrap.sql` → the 7 idempotent EF scripts → `99-grants.sql`, each `psql -v ON_ERROR_STOP=1 --single-transaction`; exits non-zero on the first failure |
| `api` | `ghcr.io/lotfi029/ams-api:<sha>` | :8080, non-root uid 1654; connects as **`ams_app`**; volume `uploads` at `/data/uploads`; healthcheck `/health` |
| `web` | `ghcr.io/lotfi029/ams-web:<web-sha>` | Caddy: TLS, the Angular files, `/api/*` + `/health*` → `api:8080`; **the only service with published ports (80, 443, 443/udp)** |
| `backup` | `postgres:17` | runs as the deploy user (`BACKUP_UID:BACKUP_GID`); a daily `pg_dump -Fc` + uploads tar into `/opt/ams/backups` at `BACKUP_HOUR` **Cairo time**; keeps 14 days |

Network `ams_net`, fixed subnet `172.30.0.0/24` - the API trusts `X-Forwarded-For` only from that network
(`ForwardedHeaders__KnownNetworks__0`). Logs: json-file, 10 MB × 5 per container; the API writes one JSON line per event.

**Files on the VPS (`/opt/ams`)** - a copy of the repo's `deploy/` folder plus `.env`:

```
/opt/ams/compose.prod.yml   deploy.sh  rollback.sh  checks.sh  lib.sh  secret-scan.sh
/opt/ams/backup/backup.sh   /opt/ams/checks/fin_*_check.sql   /opt/ams/.env (chmod 600)
/opt/ams/backups/           (dumps + upload archives; owned by deploy)
```

`deploy/migrate/` is not needed on the VPS (it is baked into the migrate image).

### Database roles

| Role | Used by | Can |
|---|---|---|
| `postgres` (superuser, `POSTGRES_PASSWORD`) | `db`, `migrate`, `backup`, `checks.sh` | everything; owns every object the migrations create |
| `ams_app` (`DB_APP_PASSWORD`) | `api` only | see the grant table below; **no DDL** (owns nothing, no `CREATE` on any schema, no temp tables), no superuser/createdb/createrole/replication/bypassrls |

`ams_app` grants (`deploy/migrate/00-bootstrap.sql`, `99-grants.sql`, re-applied on every deploy):

| Object | Privilege |
|---|---|
| database `ams_modular` | `CONNECT` (`TEMPORARY` revoked from `PUBLIC`) |
| schemas `shared hr inv sup ben kit fin` (every non-system schema except `public`) | `USAGE` (no `CREATE`) |
| every table in those schemas | `SELECT, INSERT, UPDATE, DELETE` (no `TRUNCATE/REFERENCES/TRIGGER`) |
| **the 6 insert-only ledgers** `fin."ContactLog"`, `fin."MoneyLedger"`, `fin."TransactionStatusHistory"`, `inv."StockTransactions"`, `kit."KitchenStockTransactions"`, `kit."MealTransactions"` | **`SELECT, INSERT` only** (`UPDATE, DELETE` revoked) - the same tables the migrations `REVOKE … FROM PUBLIC`; CI (`check-ledgers.sh`) fails if the lists differ. The triggers stay the guard for the owner. No runtime path locks a ledger `FOR UPDATE`. |
| every sequence | `USAGE, SELECT, UPDATE` (document numbers) |
| every function | `EXECUTE` |
| future objects created by the migrator | the same, via `ALTER DEFAULT PRIVILEGES FOR ROLE postgres` |

`public` holds only `__EFMigrationsHistory` (the app never reads it) and the `ar_eg_icu` collation (needs no grant).

**Data Protection:** not used. Identity's token providers are registered, but no code generates or validates a token
(password reset is an admin action, not an emailed token) and there are no cookies or antiforgery tokens, so nothing
needs persisted keys.

## 2. Secrets (`/opt/ams/.env`, chmod 600, owner `deploy`)

Copy `deploy/.env.example`. `deploy.sh`, `rollback.sh` and `checks.sh` **refuse** a `.env` that is not mode 600, and they
run `docker compose` with a clean environment, so `.env` is the only source (a variable exported in your shell never
overrides it).

| Key | Generate with |
|---|---|
| `POSTGRES_PASSWORD`, `DB_APP_PASSWORD` | `openssl rand -hex 32` (hex: nothing to escape in a connection string) |
| `JWT_KEY` | `openssl rand -hex 64` (one line - `-base64 64` wraps and breaks `.env`) |
| `AMS_SEED_ADMIN_PASSWORD` | 16+ characters, mixed case, a digit and a symbol; **single-quote it** in `.env`. One-time: the admin changes it at first login |
| `DOMAIN`, `ACME_EMAIL` | your subdomain and email |
| `IMAGE_TAG`, `WEB_IMAGE_TAG` | **explicit git SHAs** of the two repos (never `latest`); `deploy.sh` writes them |
| `BACKUP_UID`, `BACKUP_GID` | `id -u deploy`, `id -g deploy` |
| `BACKUP_HOUR` | 0-23, Africa/Cairo local time (default 3) |

Never in git, an image layer, a log or a chat. Images need no secrets to build (GHCR uses the workflow's `GITHUB_TOKEN`).

## 3. VPS one-time setup (about 30 min)

Run as root (or with sudo) unless marked **deploy**. Replace `<…>`.

```bash
# 3.1 DNS: an A record ams.example.com -> the VPS IP (+ AAAA if it has IPv6). Wait until it resolves:
dig +short <ams.example.com>

# 3.2 the deploy user, SSH keys only
adduser --disabled-password --gecos "" deploy
usermod -aG docker deploy
install -d -m 700 -o deploy -g deploy /home/deploy/.ssh
install -m 600 -o deploy -g deploy /root/.ssh/authorized_keys /home/deploy/.ssh/authorized_keys   # or paste your public key
sed -i -E 's/^#?PasswordAuthentication .*/PasswordAuthentication no/; s/^#?PermitRootLogin .*/PermitRootLogin no/' /etc/ssh/sshd_config
systemctl restart ssh            # keep this session open; test `ssh deploy@<vps-ip>` from a second terminal first
apt-get update && apt-get install -y fail2ban unattended-upgrades
dpkg-reconfigure -f noninteractive unattended-upgrades

# 3.3 firewall (and the same 3 ports in the Hostinger panel firewall)
ufw default deny incoming && ufw default allow outgoing
ufw allow 22/tcp && ufw allow 80/tcp && ufw allow 443/tcp && ufw allow 443/udp
ufw enable

# 3.4 Docker: compose v2 + daemon log rotation
docker compose version
cat > /etc/docker/daemon.json <<'EOF'
{ "log-driver": "json-file", "log-opts": { "max-size": "10m", "max-file": "5" } }
EOF
systemctl restart docker

# 3.5 the folders
install -d -m 750 -o deploy -g deploy /opt/ams /opt/ams/backups
```

As **deploy**:

```bash
# 3.6 GHCR (a fine-grained or classic PAT with read:packages only)
echo '<PAT>' | docker login ghcr.io -u lotfi029 --password-stdin

# 3.7 the deploy files: deploy/ from the API repo at the SHA you deploy
cd /tmp && git clone --depth 1 https://github.com/lotfi029/association_api.git ams-src
cp -r ams-src/deploy/. /opt/ams/ && rm -rf /opt/ams/migrate ams-src
cd /opt/ams && cp .env.example .env && chmod 600 .env
id -u deploy; id -g deploy          # -> BACKUP_UID / BACKUP_GID
openssl rand -hex 32                # -> POSTGRES_PASSWORD   (run once per secret; paste into .env, never echo it elsewhere)
openssl rand -hex 32                # -> DB_APP_PASSWORD
openssl rand -hex 64                # -> JWT_KEY
nano .env                           # fill every <…>; AMS_SEED_ADMIN_PASSWORD='…'
stat -c '%a' .env                   # must print 600
```

3.8 Off-box backups: enable Hostinger's weekly VPS snapshot, and copy `/opt/ams/backups` off the server daily
(`rclone sync /opt/ams/backups remote:ams-backups` in deploy's crontab, after `BACKUP_HOUR`). A backup on the same disk is
not a backup.

## 4. First deploy and verification

```bash
cd /opt/ams
./deploy.sh <api-sha> <web-sha>
```

`deploy.sh`, stopping at the first failure:

1. pull the five images;
2. `db` up and healthy, then **always** a `pg_dump` (`backups/pre-<api-sha>-<stamp>.dump` + uploads tar);
3. `migrate` (first deploy: `migrations applied 0 -> 43`; later: `N -> N` = nothing to do);
4. `api`, then wait for `/health/ready`;
5. `web` and `backup`;
6. `checks.sh`.

The tags are written to `.env` after migrate succeeds, and every deploy is appended to `.deploy-history`.

Expected `checks.sh` output:

```
OK   catalog (Admin role claims) = 200
OK   fin tables = 30
OK   fin sequences = 12
OK   fin_balance_check: 0 rows
OK   fin_sponsorship_check: 0 rows
OK   fin_loan_check: 0 rows
all checks passed on ams_modular
```

Then:

```bash
# Caddy got its certificate; security headers come from the web image's Caddyfile
curl -sI https://<ams.example.com> | grep -iE 'strict-transport|x-content-type|referrer-policy|x-frame'
curl -s -o /dev/null -w '%{http_code}\n' https://<ams.example.com>/health/ready          # 200
curl -s -o /dev/null -w '%{http_code}\n' https://<ams.example.com>/api/me               # 401
docker compose -f compose.prod.yml exec -T api curl -s -o /dev/null -w '%{http_code}\n' http://localhost:8080/openapi/v1.json   # 404
docker compose -f compose.prod.yml ps        # only web shows 0.0.0.0:80/443
# from another machine: nmap -Pn <vps-ip>  -> only 22, 80, 443 open
```

In the browser:

1. Open `https://<ams.example.com>` and check the padlock.
2. Log in as `admin@local` with the seed password; you are forced to change it.
3. Create the real users and roles from HR.
4. Set up Finance per `docs/FINANCE-DEPLOY.md`:
   - set the opening date and the account opening balances;
   - enter existing loans as **opening loans**, not back-dated payouts.

Backup round trip once by hand:

```bash
cd /opt/ams && source ./lib.sh
dc run --rm --no-deps -T backup manual                      # backups/manual-<stamp>.dump + -uploads.tar.gz
D=$(ls -t backups/manual-*.dump | head -1)
db_psql postgres -c 'CREATE DATABASE ams_restore_check'
dc exec -T db pg_restore -U postgres -d ams_restore_check --no-owner --exit-on-error < "$D"
./checks.sh ams_restore_check
db_psql postgres -c 'DROP DATABASE ams_restore_check'
tar -tzf "${D%.dump}-uploads.tar.gz" | head
```

## 5. Updates

1. Merge to `master`. The `release` workflow pushes `ams-api:<sha>` and `ams-migrate:<sha>`; its summary prints the deploy
   command.
2. On the VPS, deploy out of hours:

   ```bash
   cd /opt/ams && ./deploy.sh <new-api-sha> [<new-web-sha>]
   ```

   It always takes the pre-migration dump first. If only the web changed, pass the current API sha, shown by
   `grep IMAGE_TAG .env`.
3. If `deploy/` itself changed in the release (compose file, scripts), copy the new `deploy/` files from that SHA into
   `/opt/ams` first. Keep `.env`, `backups/` and `.deploy-history`.

A migrate failure leaves the database as it was before the failing context: each context is one transaction, and the
earlier contexts that succeeded are idempotent. The API is not restarted. Fix the cause and re-run `deploy.sh`, or roll
back.

## 6. Rollback

```bash
cd /opt/ams && tail -3 .deploy-history          # find the previous SHAs
./rollback.sh <prev-api-sha>                    # images only: the failed release ran no migration
./rollback.sh <prev-api-sha> pre-<failed-api-sha>-<stamp>.dump [<prev-web-sha>]   # images + database
```

It prints the plan and asks you to type `yes`. With a dump:

1. stop `api` and `web`;
2. take a safety dump, `backups/pre-rollback-<stamp>.dump`;
3. restore into a NEW database `ams_modular_restore_<stamp>` and run `checks.sh` on it - it stops here if they fail, with
   the live database untouched;
4. rename: the live database becomes `ams_modular_old_<stamp>` and the restore becomes `ams_modular`;
5. `migrate` of the previous tag re-applies the grants;
6. start the previous images and run `checks.sh`.

**Everything written after the dump is lost from the live database**, but it stays readable in `ams_modular_old_<stamp>`.
The script never drops it; drop it by hand once you're sure:

```bash
source ./lib.sh && db_psql postgres -c 'DROP DATABASE "ams_modular_old_<stamp>"'
```

## 7. Operating notes

- **Logs:** `docker compose -f compose.prod.yml logs -f api` (JSON lines). The backup service logs
  `[backup …] OK …` or `BACKUP FAILED`. `checks.sh` prints the last successful backup.
- **Client IP:** Caddy sets `X-Forwarded-For` from the real peer. A header a client sends is dropped as long as the web
  Caddyfile does not configure `trusted_proxies`; keep it that way unless a CDN sits in front. The API trusts the header
  only from `172.30.0.0/24`, so the audit log and the rate limits see the real client.
- **Rotating `DB_APP_PASSWORD`:** edit `.env`, then run `./deploy.sh <current-sha>` (migrate re-sets the password, then the
  API restarts with it). For `JWT_KEY` the same, which signs everyone out.
- **The superuser** is used only by `migrate`, `backup` and the scripts; the API never sees `POSTGRES_PASSWORD`.
