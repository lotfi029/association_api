#!/usr/bin/env bash
# Linux cloud container only. Not for local Windows.
#
# CLOUD-0A: brings up the API dev environment in an empty cloud container. Idempotent - every step
# checks before acting, so a second run is a no-op.
#   a) .NET SDK 11.0.1xx (global.json) + dotnet-ef (version from Directory.Packages.props)
#   b) PostgreSQL on localhost:5544 (docker compose postgres:17 first; apt cluster as fallback)
#   c) build once, then the six migration sets in SchemaOrder via idempotent scripts + psql
#   d) runtime config in $HOME/.ams-env (outside the repo, chmod 600)
#   e) the API on http://localhost:5280, background, waits for /health = 200
set -euo pipefail

# shellcheck source=scripts/cloud-common.sh
source "$(dirname "${BASH_SOURCE[0]}")/cloud-common.sh"
cd "$REPO_ROOT"

# --- a) .NET --------------------------------------------------------------------------------
use_dotnet_path
sdk_ok() { dotnet --version 2>/dev/null | grep -Eq '^11\.0\.1[0-9]{2}'; }

if sdk_ok; then
  log ".NET SDK $(dotnet --version) already present"
else
  log "installing .NET SDK 11.0.1xx into $HOME/.dotnet"
  installer="$(mktemp)"
  curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$installer" \
    || die "cannot download dotnet-install.sh - allowlist dot.net, builds.dotnet.microsoft.com, dotnetcli.azureedge.net, dotnetcli.blob.core.windows.net and ci.dot.net in the environment's network settings (see association_docs operations/cloud-setup.md)."
  bash "$installer" --channel 11.0 --install-dir "$HOME/.dotnet" \
    || die "dotnet-install.sh --channel 11.0 failed (network allowlist? see association_docs operations/cloud-setup.md)."
  use_dotnet_path
  if ! sdk_ok; then
    log "channel 11.0 gave $(dotnet --version 2>/dev/null || echo none); installing the global.json version instead"
    bash "$installer" --jsonfile "$REPO_ROOT/global.json" --install-dir "$HOME/.dotnet" \
      || die "dotnet-install.sh --jsonfile global.json failed."
  fi
  rm -f "$installer"
  sdk_ok || die "no 11.0.1xx SDK after install (got $(dotnet --version 2>/dev/null || echo none))."
  log ".NET SDK $(dotnet --version) installed"
fi

EF_VERSION="$(grep -oP 'Include="Microsoft.EntityFrameworkCore.Design" Version="\K[^"]+' Directory.Packages.props)"
[ -n "$EF_VERSION" ] || die "cannot read the EF Core version from Directory.Packages.props"
if dotnet ef --version 2>/dev/null | grep -qF "$EF_VERSION"; then
  log "dotnet-ef $EF_VERSION already present"
elif dotnet tool list --global | grep -q '^dotnet-ef '; then
  log "updating dotnet-ef to $EF_VERSION"
  dotnet tool update --global dotnet-ef --version "$EF_VERSION" >/dev/null
else
  log "installing dotnet-ef $EF_VERSION"
  dotnet tool install --global dotnet-ef --version "$EF_VERSION" >/dev/null
fi

# --- b) PostgreSQL ----------------------------------------------------------------------------
pg_ready() { pg_isready -h "$PG_HOST" -p "$PG_PORT" -q 2>/dev/null; }

start_postgres_docker() {
  command -v docker >/dev/null || return 1
  if ! docker info >/dev/null 2>&1; then
    command -v dockerd >/dev/null || return 1
    log "starting dockerd (log: $HOME/dockerd.log)"
    nohup $SUDO dockerd >"$HOME/dockerd.log" 2>&1 &
    local i=0
    until docker info >/dev/null 2>&1; do
      i=$((i + 1)); [ "$i" -le 30 ] || { log "dockerd did not come up"; return 1; }
      sleep 1
    done
  fi
  log "postgres via docker compose (postgres:17)"
  docker compose -f "$REPO_ROOT/docker-compose.yml" up -d || return 1
  local i=0
  until pg_ready; do i=$((i + 1)); [ "$i" -le 60 ] || return 1; sleep 1; done
  echo docker >"$HOME/.ams-pg-mode"
}

start_postgres_apt() {
  command -v pg_lsclusters >/dev/null || $SUDO apt-get install -y postgresql-common >/dev/null
  local ver
  ver="$(ls /usr/lib/postgresql 2>/dev/null | sort -n | tail -1 || true)"
  if [ -z "$ver" ]; then
    $SUDO apt-get install -y postgresql-17 >/dev/null 2>&1 || $SUDO apt-get install -y postgresql >/dev/null
    ver="$(ls /usr/lib/postgresql | sort -n | tail -1)"
  fi
  log "postgres via apt cluster: version $ver on port $PG_PORT (fallback - docker-compose pins 17)"
  if ! pg_lsclusters -h | awk '{print $1, $2}' | grep -qx "$ver ams"; then
    $SUDO pg_createcluster "$ver" ams -p "$PG_PORT" >/dev/null
  fi
  $SUDO pg_ctlcluster "$ver" ams start 2>/dev/null || true
  local i=0
  until pg_ready; do i=$((i + 1)); [ "$i" -le 30 ] || die "apt postgres cluster did not become ready"; sleep 1; done
  $SUDO runuser -u postgres -- psql -p "$PG_PORT" -q -c "ALTER USER postgres PASSWORD 'postgres'" >/dev/null
  echo "apt-$ver" >"$HOME/.ams-pg-mode"
}

if pg_ready; then
  log "postgres already accepting connections on $PG_PORT ($(cat "$HOME/.ams-pg-mode" 2>/dev/null || echo unknown))"
else
  start_postgres_docker || start_postgres_apt
fi

if ! psql_db postgres -tAc "SELECT 1 FROM pg_database WHERE datname = '$PG_DB'" | grep -q 1; then
  log "creating database $PG_DB"
  psql_db postgres -q -c "CREATE DATABASE $PG_DB ENCODING 'UTF8' TEMPLATE template0"   # an apt cluster may default to SQL_ASCII; the ICU collation needs UTF8
fi
log "postgres server_version: $(psql_db "$PG_DB" -tAc 'SHOW server_version')"

# --- c) build + migrations -------------------------------------------------------------------
log "dotnet build Ams.Modular.slnx -warnaserror"
dotnet build Ams.Modular.slnx -warnaserror -nologo -v quiet >/dev/null \
  || die "build failed - run 'dotnet build Ams.Modular.slnx -warnaserror' to see the errors."
apply_migrations "$PG_DB"

# --- d) runtime config -------------------------------------------------------------------------
{ set +x; } 2>/dev/null
if [ ! -f "$AMS_ENV_FILE" ]; then
  log "writing $AMS_ENV_FILE (new JWT key for this container)"
  umask 077
  jwt_key="$(openssl rand -base64 48 | tr -d '\n')"
  cat >"$AMS_ENV_FILE" <<EOF
export ASPNETCORE_ENVIRONMENT=Development
export ASPNETCORE_URLS=$AMS_API_URL
export ConnectionStrings__DefaultConnection="Host=$PG_HOST;Port=$PG_PORT;Database=$PG_DB;Username=$PG_USER;Password=postgres"
export FileStorage__RootPath="$HOME/ams-uploads"
export JwtSettings__Key="$jwt_key"
EOF
  unset jwt_key
  chmod 600 "$AMS_ENV_FILE"
else
  log "$AMS_ENV_FILE already present (JWT key kept)"
fi
load_ams_env
[ -n "${AMS_SEED_ADMIN_PASSWORD:-}" ] || die "AMS_SEED_ADMIN_PASSWORD is not set - the admin seeder needs it on first boot. Add it as an environment variable in the cloud environment settings."
mkdir -p "$FileStorage__RootPath"

# --- e) API ------------------------------------------------------------------------------------
# R2-FIX-2 (E-2): an API started before the build above would keep serving the old binaries - stop it first.
api_pid="$(api_running_pid)"
if [ -n "$api_pid" ] && api_older_than_build "$api_pid"; then
  log "API (pid $api_pid) started before the last build - restarting it"
  stop_api_pid "$api_pid"
fi
if [ "$(curl -s -o /dev/null -w '%{http_code}' "$AMS_API_URL/health" || true)" = "200" ]; then
  log "API already healthy on $AMS_API_URL"
else
  log "starting API (log: $AMS_API_LOG)"
  nohup dotnet run --project src/Api --no-build --no-launch-profile >"$AMS_API_LOG" 2>&1 &
  echo $! >"$AMS_API_PID"
  wait_http "$AMS_API_URL/health" 120 || die "API not healthy after 120 s - see $AMS_API_LOG"
  log "API healthy on $AMS_API_URL"
fi
