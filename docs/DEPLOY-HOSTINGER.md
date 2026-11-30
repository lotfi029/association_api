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
/opt/ams/backup/backup.sh   /opt/ams/.env (chmod 600)
/opt/ams/backups/           (dumps + upload archives; owned by deploy)
```

`deploy/migrate/` is not needed on the VPS (it is baked into the migrate image). That includes, since DEPLOY-FIX-1, the
post-deploy check inputs: `checks.sh` reads the expected counts (`/migrate/expect.env`) and the three money checks
(`/migrate/checks/fin_*_check.sql`) from the migrate image of the sha it checks. An older `/opt/ams/checks/` folder is
only a fallback for a rollback to an image built before DEPLOY-FIX-1.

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
| `AMS_SEED_ADMIN_PASSWORD` | 16+ characters, mixed case, a digit and a symbol; **single-quote it** in `.env`. One-time: the admin changes it at first login. **Needed for the first boot only - delete the line from `.env` once the admin exists** (the API logs a warning while it is still set) |
| `DOMAIN`, `ACME_EMAIL` | your subdomain and email; until a domain exists, `DOMAIN` is the server IP (§8) |
| `TLS_MODE` | unset (= `default`); `ip-acme` only with an IP `DOMAIN` (§8) |
| `IMAGE_TAG`, `WEB_IMAGE_TAG` | **explicit git SHAs** of the two repos (never `latest`); `deploy.sh` writes them |
| `BACKUP_UID`, `BACKUP_GID` | `id -u deploy`, `id -g deploy` |
| `BACKUP_HOUR` | 0-23, Africa/Cairo local time (default 3) |

Every script refuses to start while a value still holds a `.env.example` placeholder (`<...>`); only `IMAGE_TAG` and
`WEB_IMAGE_TAG` may (`deploy.sh` writes them). A placeholder that reached `db` would set the superuser password to
`<generate>` inside the new `pgdata` volume - if that ever happens on a database with no data yet, `dc down -v`, fill in
`.env`, and deploy again.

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
nano .env                           # fill every <…>; AMS_SEED_ADMIN_PASSWORD='…' (remove it after the first boot, SEC-3)
stat -c '%a' .env                   # must print 600
```

3.8 Off-box backups. A backup on the same disk is not a backup. There are two parts, and both are needed.

**Hostinger's own backups** (in hPanel):
- Turn on the **weekly backup** in hPanel → VPS → Backups & Monitoring. The Hostinger API can only list backups
  (`vps_backups_list`); it can't turn the schedule on.
- A **snapshot** is not a lasting backup:
  - Hostinger keeps **one** snapshot per VPS, and a new one overwrites the old.
  - A snapshot taken through the API **expires 24 h after it was taken** (seen 2026-10-11).
  - Use one as a short-term "undo" before risky work - for example right after the first browser setup in §4, or
    before a domain switch - and take it again if the work slips past a day.

**A daily copy of `/opt/ams/backups`**, with rclone, as **deploy**:

- **Install rclone for deploy only**, in `~/bin` (no root). Check the download against rclone's own sums:
  ```bash
  V=$(curl -fsS https://downloads.rclone.org/version.txt | awk '{print $2}'); Z="rclone-$V-linux-amd64.zip"
  curl -fsSO "https://downloads.rclone.org/$V/$Z"; curl -fsSO "https://downloads.rclone.org/$V/SHA256SUMS"
  grep " $Z\$" SHA256SUMS | sha256sum -c -          # must print OK
  python3 -c "import zipfile,sys; zipfile.ZipFile(sys.argv[1]).extractall('.')" "$Z"   # no unzip on the image
  install -D -m 755 "rclone-$V-linux-amd64/rclone" ~/bin/rclone
  ```
- **Google Drive: authorise once from a PC with a browser** (the VPS has none). Run
  `rclone authorize "drive" "eyJzY29wZSI6ImRyaXZlLmZpbGUifQ"` - the argument is base64 for `{"scope":"drive.file"}`,
  so rclone can see only the files it creates. Then:
  - give the resulting token to `rclone config create gdrive drive scope=drive.file token='…'` on the VPS;
  - use the **association's** Google account, not a personal one;
  - never paste the token into a chat or a ticket.
- **Encrypt before upload.** The dumps hold national ids, salaries and loans. Put a `crypt` remote over Drive, e.g.
  `amscrypt` → `gdrive:ams-backups`.
  - Generate its password on the VPS with `openssl rand -hex 32`.
  - **Store a copy off the server** (a password manager). Without it the Drive copies can't be read.
- **Copy, never sync.** `rclone sync` mirrors deletions, so a wiped or encrypted `/opt/ams/backups` would empty the Drive
  copy on the next run.
- **Schedule it in UTC.** The VPS clock is UTC, and its cron (Debian `cron 3.0pl1`) ignores `CRON_TZ`, so the time is
  written in UTC. 02:30 UTC is 05:30 Cairo in summer and 04:30 in winter - always after the 03:00 Cairo backup. In
  deploy's crontab:
  ```cron
  30 2 * * * $HOME/bin/rclone copy /opt/ams/backups amscrypt: --log-file $HOME/rclone.log && $HOME/bin/rclone delete amscrypt: --min-age 90d --log-file $HOME/rclone.log
  ```
- **Prove it once:** copy one dump back from `amscrypt:` and compare its `sha256sum` with the local file.

**Status (2026-10-11):**
- rclone v1.75.2 is installed in `/home/deploy/bin`.
- The Google remote, the crypt remote and the cron line are **not set up yet**. They wait for the association's Google
  account.
- Hostinger shows **no automatic backup yet**; the weekly backup still has to be turned on in hPanel.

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
# every table in the 7 schemas has the same row count in the live database and the restore
Q="select n.nspname||'.'||c.relname from pg_class c join pg_namespace n on n.oid=c.relnamespace
   where c.relkind='r' and n.nspname in ('shared','hr','inv','sup','ben','kit','fin') order by 1"
for t in $(db_psql ams_modular -Atc "$Q"); do s=${t%%.*}; r=${t#*.}
  a=$(db_psql ams_modular -Atc "select count(*) from \"$s\".\"$r\"")
  b=$(db_psql ams_restore_check -Atc "select count(*) from \"$s\".\"$r\"")
  [ "$a" = "$b" ] || echo "DIFF $t live=$a restore=$b"; done
db_psql postgres -c 'DROP DATABASE ams_restore_check'
tar -tzf "${D%.dump}-uploads.tar.gz" | head
```

Run this as a script file (§7). The two databases must not change between the dump and the comparison, so run it while
nobody is using the system.

**Done on 2026-10-11** (API `a3e83c0`, web `f521341`), with the database holding only migrations and seed data:
- `manual-20261011-103934.dump`: 493 KB, 1,295 TOC entries.
- `checks.sh` passed on the restore.
- All 115 tables matched the live database, with no `DIFF`.
- Both databases had 43 migrations.
- The uploads archive was empty (nothing uploaded yet).

Repeat it once there is real data, and after any change to `backup/backup.sh`.

## 5. Updates

**Automatic (default):** a merge to `master` in either repo deploys itself. The `release` workflow pushes the images,
then its `deploy` job runs `deploy.sh` on the VPS for that sha (§9). So merge out of hours. Step 3 below still applies:
CI deploys images, not the `deploy/` folder.

**Manual** (a re-run, a specific sha, or CI is down):

1. Merge to `master`. The `release` workflow pushes `ams-api:<sha>` and `ams-migrate:<sha>`; its summary prints the deploy
   command.
2. On the VPS, deploy out of hours:

   ```bash
   cd /opt/ams && ./deploy.sh <new-api-sha> [<new-web-sha>]
   ```

   It always takes the pre-migration dump first. If only the web changed, pass the current API sha, shown by
   `grep IMAGE_TAG .env`.
3. If `deploy/` itself changed in the release (compose file, scripts), copy the new `deploy/` files from that SHA into
   `/opt/ams` first. Keep `.env`, `backups/` and `.deploy-history`. A change to the expected counts or the money checks
   does NOT need a copy: they live in `deploy/migrate/` and ship in the migrate image (DEPLOY-FIX-1).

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
- **SSH from the Windows laptop: use Windows `ssh.exe`/`scp.exe` (PowerShell), not Git Bash.**
  - The `ams-deploy`/`ams-root` key (`~/.ssh/ams_vps`) has a passphrase and is loaded in the Windows OpenSSH agent.
  - Git Bash's ssh can't reach that agent. It fails with `Permission denied (publickey,password)`, even though
    `ssh -v` shows `Server accepts key`.
  - That message does not mean the key is missing from `authorized_keys`: check `ssh-add -l` in PowerShell first.
- **Run a multi-line script on the VPS as a file, not through stdin.** `scp` it to `/tmp`, then run
  `ssh ams-deploy "bash /tmp/x.sh < /dev/null"`.
  - Piping it in fails two ways. PowerShell prepends a byte-order mark, so the first line breaks. And `psql` or
    `docker exec` inside the script read the remaining lines as their own input, so the script stops silently halfway.
- **A tiny `pre-…dump` is not always a broken backup.** A pre-deploy dump of a few hundred bytes (4 TOC entries) is
  correct when the database was empty - for example a deploy right after `dc down -v`.
  - To tell the two apart, compare the volumes' age: `docker volume inspect ams_pgdata --format '{{.CreatedAt}}'`.
  - Read what a dump really contains with `dc exec -T db pg_restore -l < backups/<file>.dump | head`: a full database
    shows about 1,300 TOC entries and every schema.

## 8. IP-only phase and switching to a domain

Until the association has a domain, the stack runs on the server IP: `DOMAIN=187.7.69.243` in `.env`. Nothing else
changes. The web calls the same-origin `/api`, so neither the API nor the image needs a rebuild to switch later.

**How TLS works on an IP.**
- Browsers send **no SNI** to an IP address. The web image's Caddyfile sets `default_sni {$DOMAIN}`, which lets Caddy
  pick the IP's certificate anyway. Without it the TLS handshake fails.
- **Check:** `curl -vk https://187.7.69.243/` must show `SSL connection using TLSv1.3` and `HTTP/2 200`. `curl` sends no
  SNI to an IP either, so this is a real test of the browser path.
- HSTS is ignored by browsers for IP hosts (RFC 6797 §8.1.1), so it leaves no trap for the later switch.

**Option A, tried first: a Let's Encrypt IP certificate (`TLS_MODE=ip-acme`).**
- Let's Encrypt issues publicly trusted certificates for IP addresses on its `shortlived` profile (about 6 days, renewed
  by Caddy automatically). Caddy 2.11 in the web image supports it.
- Set `TLS_MODE=ip-acme` in `.env` (uncomment the line), then:

```bash
cd /opt/ams && source ./lib.sh && dc up -d --no-deps web
dc logs web | grep -iE 'certificate obtained|error'         # want: certificate obtained successfully
curl -sv https://187.7.69.243/ -o /dev/null 2>&1 | grep -E 'issuer|SSL certificate verify'   # issuer: Let's Encrypt; no -k needed
```

- If it isn't obtained (a rate limit, or the profile unavailable), comment the line out again, run `up -d --no-deps web`
  again, and use option B.

**In use since 2026-10-11 - option A worked first time, so option B was never needed.**
- Caddy registered an ACME account for `ACME_EMAIL` and solved `tls-alpn-01`, then logged
  `certificate obtained successfully`.
- The certificate is from issuer `C=US; O=Let's Encrypt; CN=YE1`, SAN `187.7.69.243`, valid for about 6 days and renewed
  by Caddy.
- Checked from the server **and from outside**:
  - TLSv1.3 with HTTP/2 200;
  - Windows (`Invoke-WebRequest`, full verification) gets 200 with no certificate warning;
  - `http://` redirects with a `308` to `https://`;
  - the security headers are all present: HSTS, CSP, `X-Frame-Options: DENY`, `nosniff`, `Referrer-Policy`;
  - `/health/ready` → 200, `/api/me` → 401.
- **Watch the renewal.** Each certificate lasts days, not months, so a failing renewal shows up within a week. If browsers
  ever warn, look first at `dc logs web | grep -iE 'renew|error'`.

**Option B: Caddy's internal CA (`TLS_MODE=default`).**
- Caddy issues leaf certificates of about **12 h** from its own root, so a browser "proceed anyway" does not last:
  Firefox re-warns after each renewal, and Chrome after a restart.
- Instead, install Caddy's **root** certificate (valid 10 years) once on every PC and phone that uses the system:

```bash
cd /opt/ams && source ./lib.sh
dc cp web:/data/caddy/pki/authorities/local/root.crt ./ams-root.crt
```

- Copy `ams-root.crt` to your laptop (`scp ams-deploy:/opt/ams/ams-root.crt .`), then install it:
  - **Windows** (Chrome and Edge): double-click it → Install Certificate → Local Machine → «Trusted Root Certification
    Authorities».
  - **Firefox:** Settings → Certificates → Import, or set `security.enterprise_roots.enabled=true`.
  - **Android / iOS:** install it as a CA certificate, then enable full trust on iOS.
- **Risk:** whoever holds that CA key (the `caddy_data` volume on the VPS) could impersonate *any* site to those devices.
  - Keep the VPS hardened.
  - Remove the root from every device right after the domain switch.
  - Delete `ams-root.crt` from `/opt/ams` once it has been copied.

**Client IPs.**
- IPv4 clients reach Caddy with their real address; Docker DNATs published ports.
- IPv6 clients go through Docker's userland proxy and arrive as the bridge gateway (`172.30.0.1`), so the rate limiter
  and the lockout would lump them together.
- In the IP phase everyone uses the IPv4 address, so this does no harm. **When the domain arrives, add only an `A`
  record (no `AAAA`)** until Docker IPv6 is enabled on `ams_net`, or Caddy is shown to see real v6 client IPs.

**Interim rules for users** (the first web image predates CR-WEB):
- work in **one tab**;
- refresh the loan list before saving a loan again;
- don't back-date distributions.

**Switching to a domain** (out of hours):

1. Take a Hostinger snapshot (it lasts 24 h and replaces the previous one - §3.8) and run
   `dc run --rm --no-deps -T backup manual`.
2. DNS: an `A` record `<domain>` → `187.7.69.243` (no `AAAA`, see above). Wait until `dig +short <domain>` shows the IP
   from outside.
3. `.env`: set `DOMAIN=<domain>` and comment out `TLS_MODE`, then `dc up -d --no-deps web`. Watch `dc logs web` for
   `certificate obtained successfully` (Let's Encrypt).
4. Check: `curl -sI https://<domain>` shows the headers with no `-k`, and `checks.sh` passes.
5. Tell users to use the new address and **sign in again**: sessions and preferences live in the browser per origin.
6. Remove `ams-root.crt` from every device (option B only).


## 9. Auto-deploy from CI

Each repo's `release` workflow has a `deploy` job. It runs after the images are pushed from `master`, never on a pull
request. It SSHes to the VPS as `deploy` and sends one line: `api <sha>` or `web <sha>`.

- **The CI key can run one thing.** In `/home/deploy/.ssh/authorized_keys` it carries a forced command,
  `/opt/ams/ci-deploy.sh`, plus `restrict`. No shell, no port forwarding, no other script.
- **`ci-deploy.sh` checks the line and calls `deploy.sh`.** It accepts only `api|web` followed by a 40-char sha.
  - `api <sha>` runs `./deploy.sh <sha>`. The web keeps its tag.
  - `web <sha>` runs `./deploy.sh <current IMAGE_TAG> <sha>`. The api keeps its tag.
  - A web-only release therefore still takes the pre-migration dump and re-runs the idempotent migrate.
- **Two merges never race.** `flock` on `/opt/ams/.deploy.lock` makes the second deploy wait, for up to 30 minutes.
  The jobs also share the `deploy-production` concurrency group.
- **A failed deploy fails the job.** Read the job log, then fix and re-run the job, or `./rollback.sh` on the VPS (§6).

### One-time setup

1. **On the laptop**, make the CI key. It has no passphrase, because GitHub has to use it unattended.

   ```powershell
   ssh-keygen -t ed25519 -N '""' -C ams-ci-deploy -f $HOME\.ssh\ams_ci
   ```

2. **On the VPS**, as `deploy`, copy in `ci-deploy.sh` from the repo and authorize the key for that one command:

   ```bash
   install -m 755 ci-deploy.sh /opt/ams/ci-deploy.sh      # from deploy/ at the sha you run
   echo "command=\"/opt/ams/ci-deploy.sh\",restrict $(cat ams_ci.pub)" >> ~/.ssh/authorized_keys
   ```

3. **In GitHub**, in each repo (`association_api` and `association_web`), go to Settings → Environments, create
   `production`, and add 3 secrets:

   | Secret | Value |
   |---|---|
   | `VPS_HOST` | the server IP (`187.7.69.243`) |
   | `VPS_SSH_KEY` | the whole private key file, `~/.ssh/ams_ci` |
   | `VPS_KNOWN_HOSTS` | the output of `ssh-keyscan -t ed25519 <vps-ip>` (check it against the key you already trust) |

   To approve each deploy by hand, add yourself as a required reviewer on the environment.

**To turn auto-deploy off**, delete the key's line from `authorized_keys`. Deploys then fail at SSH, and `deploy.sh`
still works by hand.
