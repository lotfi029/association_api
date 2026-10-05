#!/usr/bin/env bash
# ams-cloud-init.sh - the "Setup script" of the Claude Code cloud environments for the Association repos.
#
# Paste the whole file into the environment's Setup script field (environment menu -> Edit). It provisions TOOLS
# only and is idempotent; it never starts Postgres or the API (a setup-phase process does not survive into the
# session). The session starts everything with `ams-up` (installed below), which wraps the API repo's own
# scripts/cloud-setup.sh -> cloud-seed-users.sh -> cloud-kproof-data.sh.
#
# Works for both sessions:
#   * API session  (repo association_api / accosiation_api, branch finance-r2-fix1 created from AMS_API_BRANCH)
#   * Web session  (repo association_web; the API is cloned next to it at AMS_API_BRANCH)
#
# Secrets (AMS_SEED_ADMIN_PASSWORD, AMS_TEST_PASSWORD) are read from the environment and NEVER written to disk,
# printed, or traced. No JWT key or connection string is created here: cloud-setup.sh writes those to
# $HOME/.ams-env (chmod 600, outside the repo) when the session runs ams-up.
set -euo pipefail
{ set +x; } 2>/dev/null

log()  { printf '[ams-init %s] %s\n' "$(date +%H:%M:%S)" "$*"; }
warn() { printf '[ams-init %s] WARN: %s\n' "$(date +%H:%M:%S)" "$*" >&2; }

SUDO=""; [ "$(id -u)" -eq 0 ] || SUDO="sudo"
export DEBIAN_FRONTEND=noninteractive
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1

# ---------------------------------------------------------------- 0. which repo is this?
ROOT="${CLAUDE_PROJECT_DIR:-$(git rev-parse --show-toplevel 2>/dev/null || pwd)}"
cd "$ROOT"
if [ -f Ams.Modular.slnx ]; then
  KIND=api; API_DIR="$ROOT"; WEB_DIR=""
elif [ -f angular.json ]; then
  KIND=web; WEB_DIR="$ROOT"
  # e2e/cloud/api.mjs resolves the API at <web>/../accosiation_api unless AMS_API_DIR is set.
  API_DIR="${AMS_API_DIR:-$(dirname "$ROOT")/accosiation_api}"
else
  warn "neither Ams.Modular.slnx nor angular.json under $ROOT - nothing to provision"; exit 0
fi
log "repo kind: $KIND (root $ROOT)"

# ---------------------------------------------------------------- 1. secrets present? (names only)
for v in AMS_SEED_ADMIN_PASSWORD AMS_TEST_PASSWORD; do
  if [ -z "${!v:-}" ]; then warn "$v is not set in the environment settings (ams-up will refuse to run)"; fi
done
if [ -n "${AMS_SEED_ADMIN_PASSWORD:-}" ] && [ "${AMS_SEED_ADMIN_PASSWORD:-}" = "${AMS_TEST_PASSWORD:-}" ]; then
  warn "AMS_SEED_ADMIN_PASSWORD and AMS_TEST_PASSWORD are equal - they must differ"
fi

# ---------------------------------------------------------------- 2. OS packages
need_pkgs=()
for p in curl ca-certificates git jq openssl unzip libicu-dev postgresql-client postgresql-common; do
  dpkg -s "$p" >/dev/null 2>&1 || need_pkgs+=("$p")
done
if [ "${#need_pkgs[@]}" -gt 0 ]; then
  log "apt: ${need_pkgs[*]}"
  $SUDO apt-get update -qq || warn "apt-get update failed (allowlist archive.ubuntu.com / security.ubuntu.com?)"
  $SUDO apt-get install -y -qq "${need_pkgs[@]}" >/dev/null || warn "apt install failed for: ${need_pkgs[*]}"
fi

# PGDG apt source (once) - the postgres 17 server below and the 17 client tools (E-3).
pgdg_reachable() { curl -fsS --max-time 10 -o /dev/null https://apt.postgresql.org/pub/repos/apt/ 2>/dev/null; }
add_pgdg_source() {
  [ -f /etc/apt/sources.list.d/pgdg.list ] && return 0
  $SUDO install -d /usr/share/postgresql-common/pgdg
  $SUDO curl -fsSL -o /usr/share/postgresql-common/pgdg/apt.postgresql.org.asc https://www.postgresql.org/media/keys/ACCC4CF8.asc || true
  . /etc/os-release
  echo "deb [signed-by=/usr/share/postgresql-common/pgdg/apt.postgresql.org.asc] https://apt.postgresql.org/pub/repos/apt ${VERSION_CODENAME}-pgdg main" \
    | $SUDO tee /etc/apt/sources.list.d/pgdg.list >/dev/null
  $SUDO apt-get update -qq || true
}

# Postgres SERVER binaries, so cloud-setup.sh's apt-cluster fallback (port 5544) is instant when Docker is absent.
if ! ls /usr/lib/postgresql/*/bin/postgres >/dev/null 2>&1; then
  if pgdg_reachable; then
    log "postgres 17 from PGDG (docker-compose pins postgres:17)"
    add_pgdg_source
    $SUDO apt-get install -y -qq postgresql-17 >/dev/null || $SUDO apt-get install -y -qq postgresql >/dev/null || warn "postgres server install failed"
  else
    log "PGDG not reachable - distro postgres (cloud-setup.sh logs the version it ends up on)"
    $SUDO apt-get install -y -qq postgresql >/dev/null || warn "postgres server install failed"
  fi
  # The distro package may auto-create and start a 'main' cluster on 5432; cloud-setup.sh uses its own 'ams' on 5544.
  $SUDO systemctl disable --now postgresql >/dev/null 2>&1 || true
fi

# R2-FIX-2 (E-3): the 17 client tools - pg_dump 16 (the distro's) refuses the postgres:17 server. pg_wrapper
# (/usr/bin/pg_dump) follows the local distro cluster (16 main) when one exists, so the 17 dump/restore tools are also
# linked into /usr/local/bin, which comes before /usr/bin in every shell's PATH.
if [ ! -x /usr/lib/postgresql/17/bin/pg_dump ]; then
  if pgdg_reachable; then
    log "apt: postgresql-client-17 (PGDG)"
    add_pgdg_source
    $SUDO apt-get install -y -qq postgresql-client-17 >/dev/null || warn "postgresql-client-17 install failed"
  else
    warn "PGDG not reachable - pg_dump stays at the distro version (dump inside the container instead)"
  fi
fi
if [ -x /usr/lib/postgresql/17/bin/pg_dump ]; then
  for tool in pg_dump pg_dumpall pg_restore; do $SUDO ln -sf "/usr/lib/postgresql/17/bin/$tool" "/usr/local/bin/$tool"; done
fi

# ---------------------------------------------------------------- 3. Node (seed scripts, kproof, Angular)
node_major() { node -v 2>/dev/null | sed -E 's/^v([0-9]+).*/\1/'; }
if [ -z "$(node_major)" ] || [ "$(node_major)" -lt 20 ]; then
  log "installing Node 22 (NodeSource)"
  curl -fsSL https://deb.nodesource.com/setup_22.x | $SUDO -E bash - >/dev/null \
    && $SUDO apt-get install -y -qq nodejs >/dev/null \
    || warn "Node install failed (allowlist deb.nodesource.com) - the seed scripts and the web need Node >= 20"
fi
log "node $(node -v 2>/dev/null || echo missing), npm $(npm -v 2>/dev/null || echo missing)"

# ---------------------------------------------------------------- 4. API repo (web session: clone next to the web)
if [ "$KIND" = web ]; then
  : "${AMS_API_REPO:?AMS_API_REPO must be set for the web environment (e.g. https://github.com/lotfi029/association_api.git)}"
  : "${AMS_API_BRANCH:?AMS_API_BRANCH must be set for the web environment (e.g. finance-r2-fix1)}"
  if [ -d "$API_DIR/.git" ]; then
    log "API repo present at $API_DIR - fetching $AMS_API_BRANCH"
    git -C "$API_DIR" fetch --quiet origin "$AMS_API_BRANCH" \
      && git -C "$API_DIR" checkout --quiet -B "$AMS_API_BRANCH" "origin/$AMS_API_BRANCH" \
      || warn "could not update $API_DIR to $AMS_API_BRANCH"
  else
    log "cloning $AMS_API_REPO ($AMS_API_BRANCH) -> $API_DIR"
    git clone --quiet --branch "$AMS_API_BRANCH" "$AMS_API_REPO" "$API_DIR" \
      || warn "clone failed - attach the API repo to the environment (GitHub app access) or check AMS_API_REPO/AMS_API_BRANCH"
  fi
fi

# ---------------------------------------------------------------- 5. .NET SDK (global.json) + dotnet-ef
if [ -f "$API_DIR/global.json" ]; then
  export DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$HOME/.dotnet/tools:$PATH"
  want="$(jq -r '.sdk.version' "$API_DIR/global.json")"   # 10.0.400, rollForward latestPatch -> any 10.0.4xx
  band="^${want%??}[0-9]{2}$"                               # ^10.0.4[0-9]{2}$
  sdk_ok() { dotnet --list-sdks 2>/dev/null | awk '{print $1}' | grep -Eq "$band"; }
  if sdk_ok; then
    log ".NET SDK band ${want%??}xx present"
  else
    log "installing .NET SDK per global.json ($want, latestPatch) into \$HOME/.dotnet"
    inst="$(mktemp)"
    if curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$inst"; then
      bash "$inst" --channel 10.0 --install-dir "$HOME/.dotnet" >/dev/null 2>&1 || true
      sdk_ok || bash "$inst" --jsonfile "$API_DIR/global.json" --install-dir "$HOME/.dotnet" >/dev/null 2>&1 || true
      sdk_ok || warn "no 10.0.4xx SDK after install"
    else
      warn ".NET install failed (allowlist dot.net, builds.dotnet.microsoft.com, dotnetcli.azureedge.net, dotnetcli.blob.core.windows.net, ci.dot.net)"
    fi
    rm -f "$inst"
  fi
  ef="$(grep -oP 'Include="Microsoft.EntityFrameworkCore.Design" Version="\K[^"]+' "$API_DIR/Directory.Packages.props" || true)"
  if [ -n "$ef" ] && ! dotnet ef --version 2>/dev/null | grep -qF "$ef"; then
    log "dotnet-ef $ef"
    dotnet tool update --global dotnet-ef --version "$ef" >/dev/null 2>&1 \
      || dotnet tool install --global dotnet-ef --version "$ef" >/dev/null 2>&1 \
      || warn "dotnet-ef install failed (allowlist api.nuget.org)"
  fi
  # Warm NuGet + build caches so the session's first build is fast (no secrets needed to build).
  log "dotnet restore + build (warm-up)"
  (cd "$API_DIR" && dotnet restore Ams.Modular.slnx -v quiet >/dev/null && dotnet build Ams.Modular.slnx -warnaserror -nologo -v quiet >/dev/null) \
    || warn "warm-up build failed - the session will see the errors on its first build"
  # Make the SDK visible to every later shell of the session.
  grep -q 'ams-cloud-init: dotnet' "$HOME/.bashrc" 2>/dev/null || cat >>"$HOME/.bashrc" <<'EOF'
# ams-cloud-init: dotnet
export DOTNET_ROOT="$HOME/.dotnet"; export PATH="$HOME/.dotnet:$HOME/.dotnet/tools:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
EOF
else
  warn "no global.json at $API_DIR - .NET not installed"
fi

# ---------------------------------------------------------------- 6. Web: npm + Playwright Chromium
if [ "$KIND" = web ]; then
  log "npm ci (app)"
  (cd "$WEB_DIR" && npm ci --no-audit --no-fund --loglevel=error) || warn "npm ci failed (allowlist registry.npmjs.org)"
  if [ -f "$WEB_DIR/e2e/cloud/package.json" ]; then
    log "npm ci (e2e/cloud: playwright + axe)"
    (cd "$WEB_DIR/e2e/cloud" && { npm ci --no-audit --no-fund --loglevel=error 2>/dev/null || npm install --no-audit --no-fund --loglevel=error; }) \
      || warn "e2e/cloud npm install failed"
    if [ -d /opt/pw-browsers ]; then
      log "using the preinstalled browsers in /opt/pw-browsers"
    elif ! (cd "$WEB_DIR/e2e/cloud" && node -e "const p=require('playwright');process.exit(require('fs').existsSync(p.chromium.executablePath())?0:1)" 2>/dev/null); then
      log "installing Playwright Chromium (+ OS deps)"
      (cd "$WEB_DIR/e2e/cloud" && npx --yes playwright install --with-deps chromium >/dev/null) \
        || warn "Playwright Chromium install failed (allowlist playwright.azureedge.net, cdn.playwright.dev, playwright.download.prss.microsoft.com)"
    fi
  fi
  # Node's Angular CLI analytics prompt would block a non-interactive ng.
  (cd "$WEB_DIR" && npx --no-install ng analytics disable --global >/dev/null 2>&1) || true
fi

# ---------------------------------------------------------------- 7. session helpers (no secrets inside)
$SUDO tee /usr/local/bin/ams-up >/dev/null <<EOF
#!/usr/bin/env bash
# Starts (or confirms) Postgres :5544 + the API :5280 and the KPROOF users/data - idempotent. Re-run it any time
# /health stops answering (a container idle/background limit can stop the API).
set -euo pipefail
API_DIR="\${AMS_API_DIR:-$API_DIR}"
export DOTNET_ROOT="\$HOME/.dotnet" PATH="\$HOME/.dotnet:\$HOME/.dotnet/tools:\$PATH"
cd "\$API_DIR"
bash scripts/cloud-setup.sh
bash scripts/cloud-seed-users.sh
bash scripts/cloud-kproof-data.sh
echo "[ams-up] API: \$(curl -s -o /dev/null -w '%{http_code}' http://localhost:5280/health) on http://localhost:5280  (branch \$(git -C "\$API_DIR" branch --show-current))"
EOF
$SUDO tee /usr/local/bin/ams-verify >/dev/null <<EOF
#!/usr/bin/env bash
# The API repo's full environment gate (twice-idempotent setup, logins, catalog 200, role claims, fin 30, fresh DB).
set -euo pipefail
export DOTNET_ROOT="\$HOME/.dotnet" PATH="\$HOME/.dotnet:\$HOME/.dotnet/tools:\$PATH"
cd "\${AMS_API_DIR:-$API_DIR}" && bash scripts/cloud-verify.sh
EOF
if [ "$KIND" = web ]; then
  $SUDO tee /usr/local/bin/ams-web-up >/dev/null <<EOF
#!/usr/bin/env bash
# ams-up, then ng serve on :4200 with the /api proxy to :5280 (detached; log \$HOME/ng-serve.log).
set -euo pipefail
ams-up
cd "$WEB_DIR"
if [ "\$(curl -s -o /dev/null -w '%{http_code}' http://localhost:4200/ || true)" != "200" ]; then
  setsid nohup npx ng serve --proxy-config proxy.conf.json --port 4200 >"\$HOME/ng-serve.log" 2>&1 < /dev/null &
  for i in \$(seq 1 180); do
    [ "\$(curl -s -o /dev/null -w '%{http_code}' http://localhost:4200/ || true)" = "200" ] && break; sleep 1
  done
fi
echo "[ams-web-up] web: \$(curl -s -o /dev/null -w '%{http_code}' http://localhost:4200/) on http://localhost:4200"
EOF
fi
$SUDO chmod +x /usr/local/bin/ams-up /usr/local/bin/ams-verify /usr/local/bin/ams-web-up 2>/dev/null || true

log "done. In the session run: $( [ "$KIND" = web ] && echo 'ams-web-up' || echo 'ams-verify (first time) or ams-up' )"
