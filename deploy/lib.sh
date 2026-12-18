# shellcheck shell=bash
# DEPLOY-API: shared helpers for deploy.sh, rollback.sh and checks.sh. Sourced, never executed.
# Every script runs from the folder that holds compose.prod.yml and .env (/opt/ams on the VPS).

DEPLOY_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ENV_FILE="${AMS_ENV_FILE:-$DEPLOY_DIR/.env}"
COMPOSE_FILE="$DEPLOY_DIR/compose.prod.yml"

log() { printf '[%s] %s\n' "$(date '+%H:%M:%S')" "$*"; }
die() { printf '[%s] ERROR: %s\n' "$(date '+%H:%M:%S')" "$*" >&2; exit 1; }

# The .env holds every secret: it must exist and be readable by its owner only.
require_env_file() {
  [ -f "$ENV_FILE" ] || die "$ENV_FILE is missing - cp .env.example .env, fill it in, chmod 600 .env"
  local mode; mode="$(stat -c '%a' "$ENV_FILE")"
  [ "$mode" = "600" ] || die "$ENV_FILE has mode $mode - run: chmod 600 $ENV_FILE (refusing to continue)"
  # A value still holding a .env.example placeholder (<...>) would go live as-is: a superuser password "<generate>"
  # baked into a new pgdata volume, an admin seed the API refuses at startup. Only the two image tags may keep one -
  # deploy.sh writes them. Prints key names only, never values.
  local left
  left="$(grep -E '^[A-Za-z_][A-Za-z0-9_]*=.*<[^>]*>' "$ENV_FILE" | cut -d= -f1 | grep -vxE 'IMAGE_TAG|WEB_IMAGE_TAG' | paste -sd' ' || true)"
  [ -z "$left" ] || die "$ENV_FILE still has template placeholders in: $left - fill them in (association_docs operations/deploy-hostinger.md §2)"
}

# Reads one key from .env without sourcing it (values may hold $ and quotes).
env_value() {
  local v
  v="$(grep -E "^$1=" "$ENV_FILE" | tail -n 1 | cut -d= -f2-)"
  v="${v%\'}"; v="${v#\'}"; v="${v%\"}"; v="${v#\"}"
  printf '%s' "$v"
}

# Sets one key in .env in place (keeps the file's mode and owner).
set_env_value() {
  local key="$1" value="$2"
  [[ "$value" =~ ^[A-Za-z0-9._-]+$ ]] || die "refusing to write '$value' for $key"
  if grep -qE "^$key=" "$ENV_FILE"; then
    sed -i -E "s|^$key=.*|$key=$value|" "$ENV_FILE"
  else
    printf '%s=%s\n' "$key" "$value" >> "$ENV_FILE"
  fi
}

# docker compose with a CLEAN environment: compose lets a shell variable override .env, so a stray exported
# AMS_SEED_ADMIN_PASSWORD (or any other key) in the operator's shell would silently win over the file. Only what the
# docker CLI itself needs passes through, plus the two image tags deploy.sh/rollback.sh set for one run.
dc() {
  env -i PATH="$PATH" HOME="$HOME" \
    ${DOCKER_HOST:+DOCKER_HOST="$DOCKER_HOST"} ${DOCKER_CONFIG:+DOCKER_CONFIG="$DOCKER_CONFIG"} \
    ${DOCKER_CONTEXT:+DOCKER_CONTEXT="$DOCKER_CONTEXT"} \
    ${IMAGE_TAG:+IMAGE_TAG="$IMAGE_TAG"} ${WEB_IMAGE_TAG:+WEB_IMAGE_TAG="$WEB_IMAGE_TAG"} \
    docker compose -f "$COMPOSE_FILE" --env-file "$ENV_FILE" "$@"
}

pg_user() { local u; u="$(env_value POSTGRES_USER)"; printf '%s' "${u:-postgres}"; }
pg_db() { local d; d="$(env_value POSTGRES_DB)"; printf '%s' "${d:-ams_modular}"; }

# psql in the db container, as the superuser, on <database>.
db_psql() {
  local database="$1"; shift
  dc exec -T db psql -X -U "$(pg_user)" -d "$database" -v ON_ERROR_STOP=1 "$@"
}

wait_db_healthy() {
  local i=0 status
  while [ "$i" -lt 90 ]; do
    status="$(docker inspect -f '{{.State.Health.Status}}' "$(dc ps -q db)" 2>/dev/null || true)"
    [ "$status" = "healthy" ] && return 0
    sleep 2; i=$((i + 1))
  done
  die "db is not healthy after 180 s"
}

wait_api_ready() {
  local i=0
  while [ "$i" -lt 90 ]; do
    if dc exec -T api curl -fsS -o /dev/null http://localhost:8080/health/ready 2>/dev/null; then return 0; fi
    sleep 2; i=$((i + 1))
  done
  die "api /health/ready did not answer 200 within 180 s - see: docker compose -f compose.prod.yml logs api"
}

backup_now() { # backup_now <label>: one dump + uploads tar through the backup service
  dc run --rm --no-deps -T backup "$1"
}
