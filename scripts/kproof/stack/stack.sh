#!/usr/bin/env bash
# A throwaway test stack: database, migrations, API and (optional) web, built from checkouts, beside the dev database and beside
# other stacks (association_docs#117; how to use it: association_docs operations/development.md). Linux and Windows (Git Bash).
#
#   stack.sh up    [--name n] [--port p] [--subnet s] [--api <checkout>] [--web <checkout>]   build and start; again = rebuild
#   stack.sh seed                               the kproof users and the KPROOF base data
#   stack.sh prove <runner...>                  API proofs: sec3, frd, … (proofs/), kro, krp, … (kv2/), docs, … (inv3/)
#   stack.sh walk  <web checkout> <proof...>    browser proofs of e2e/cloud, one after another; "phone --only /finance" = with arguments
#   stack.sh checks                             the four money checks, and the fin table and sequence counts of deploy/migrate/expect.env
#                                               and, for information, the web pushes of the last day
#   stack.sh year  [fill|measure]               a year of work in the database, then the times of the notification check and of the calls a
#                                               page makes (scripts/kproof/ntf-year); both without a word. Then take the stack down
#   stack.sh bell  <all|admins>                 starts the API again with the notification center open for all, as after up, or for
#                                               «مدير النظام» alone
#   stack.sh push  <on|off>                     starts the API again with a key for web push, as after up, or with none
#   stack.sh hours <morning> <evening>          starts the API again with these hours in Cairo: morning notifications and pushes start at the first
#                                               (0-23), pushes stop at the second (0-24). After up they are 0 and 24: always day
#   stack.sh logs  [service]                    prints one service's log; without a name, saves all of them
#   stack.sh down                               removes this stack: containers, volumes, network, images, secrets, output
#
#   --name    default "proof"; every command takes it, and finds the rest by it
#   --port    default 4390: the API on 127.0.0.1:<port>, the web on 127.0.0.1:<port + 1>
#   --subnet  default 172.31.90.0/24; a second stack needs its own name, port and subnet
#   --api     default this checkout; --web: without it there is no web, and API proofs do not need one
#
# Secrets are random for each stack, in ~/.ams-stacks/<name>/stack.env (mode 600), and are never printed. Logs and proof output are
# in ~/.ams-stacks/<name>/out. AMS_EXTRA_CA=<pem> builds behind a proxy that opens TLS.
# AMS_MORNING_HOUR=<0-23> for `up` is the hour of the morning notifications; 0 without it, so that a proof has them at any time.
# Everything stays on this machine: Docker elsewhere is refused, and there is no address to give. Never for production.

set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
STATE_ROOT="$HOME/.ams-stacks"
DB_NAME=ams_modular
CHECKS=(fin_balance_check fin_loan_check fin_sponsorship_check)

# Git Bash turns arguments that start with "/" into Windows paths; every path below goes through node_path instead.
export MSYS_NO_PATHCONV=1 MSYS2_ARG_CONV_EXCL='*'

log() { printf '[stack %s] %s\n' "$(date +%H:%M:%S)" "$*"; }
die() { printf '[stack] ERROR: %s\n' "$*" >&2; exit 1; }
usage() { sed -n '2,/^$/s/^# \{0,1\}//p' "${BASH_SOURCE[0]}"; }

# ---------------- arguments ----------------
command="${1:-help}"
[ $# -eq 0 ] || shift
opt_name=proof opt_port='' opt_subnet='' opt_api='' opt_web=''
args=()
while [ $# -gt 0 ]; do
  case "$1" in
    --name|--port|--subnet|--api|--web)
      [ $# -ge 2 ] && [ -n "$2" ] || die "$1 needs a value"
      printf -v "opt_${1#--}" '%s' "$2"; shift 2 ;;
    --*) die "unknown option $1" ;;
    *) args+=("$1"); shift ;;
  esac
done
NAME="$opt_name"
[[ "$NAME" =~ ^[a-z0-9][a-z0-9-]{0,30}$ ]] || die "--name: small letters, digits and '-' only"

DIR="$STATE_ROOT/$NAME"
ENV_FILE="$DIR/stack.env"
OUT="$DIR/out"
LABEL="ams.stack=$NAME"

# The settings and secrets kept in stack.env; never taken from the caller's environment.
SETTINGS=(STACK_NAME STACK_PORT STACK_WEB_PORT STACK_SUBNET STACK_API STACK_WEB)
SECRETS=(POSTGRES_PASSWORD DB_APP_PASSWORD JWT_KEY AMS_SEED_ADMIN_PASSWORD AMS_TEST_PASSWORD PUSH_PUBLIC_KEY PUSH_PRIVATE_KEY)
for v in "${SETTINGS[@]}" "${SECRETS[@]}"; do unset "$v"; printf -v "$v" '%s' ''; done

# ---------------- helpers ----------------
node_path() { if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi; }

need() { local c; for c in "$@"; do command -v "$c" >/dev/null 2>&1 || die "$c is not installed"; done; }

# Docker on another machine would put the stack, and its open ports, there.
local_docker() {
  need docker
  local context endpoint
  context="$(docker context inspect --format '{{.Endpoints.docker.Host}}')" || die "docker does not answer"
  for endpoint in "$context" "${DOCKER_HOST:-$context}"; do
    case "$endpoint" in
      unix://*|npipe://*|tcp://localhost:*|tcp://127.0.0.1:*) ;;
      *) die "Docker is not on this machine ($endpoint)" ;;
    esac
  done
}

random() { node -e 'process.stdout.write(require("node:crypto").randomBytes(24).toString("hex"))'; }

# A key pair for web push, as the browsers and the API write one: "<public> <private>".
push_keys() {
  node -e '
    const { d, x, y } = require("node:crypto").generateKeyPairSync("ec", { namedCurve: "P-256" }).privateKey.export({ format: "jwk" });
    const point = Buffer.concat([Buffer.from([4]), Buffer.from(x, "base64url"), Buffer.from(y, "base64url")]);
    console.log(`${point.toString("base64url")} ${d}`);'
}

save_env() {
  local v
  (umask 077; for v in "${SETTINGS[@]}" "${SECRETS[@]}"; do printf '%s=%q\n' "$v" "${!v}"; done > "$ENV_FILE.new")
  chmod 600 "$ENV_FILE.new"
  mv -f "$ENV_FILE.new" "$ENV_FILE"
}

load() {
  [ -f "$ENV_FILE" ] || die "there is no stack called $NAME (stack.sh up --name $NAME)"
  # shellcheck disable=SC1090
  . "$ENV_FILE"
  API_URL="http://127.0.0.1:$STACK_PORT"
  WEB_URL="http://localhost:$STACK_WEB_PORT"
}

# The secrets reach docker compose through its environment only, never its arguments.
compose() {
  local profile=()
  [ -z "$STACK_WEB" ] || profile=(--profile web)
  (
    set -a
    # shellcheck disable=SC1090
    . "$ENV_FILE"
    STACK_CA="$(node_path "${AMS_EXTRA_CA:-$DIR/no-ca}")"
    # The builds read files outside the current folder (the web checkout, no-ca); some buildx versions stop to ask about that.
    export BUILDX_BAKE_ENTITLEMENTS_FS=0
    set +a
    docker compose -p "ams-stack-$NAME" -f "$(node_path "$HERE/compose.yml")" "${profile[@]}" "$@"
  )
}

# container <service>: the id of this stack's running container.
container() {
  local id
  id="$(docker ps -q --filter "label=$LABEL" --filter "label=com.docker.compose.service=$1")"
  [ -n "$id" ] || die "the stack $NAME has no running $1"
  printf '%s' "$id"
}

wait_http() { # wait_http <url> <seconds>
  local i
  for ((i = 0; i < $2; i++)); do
    [ "$(curl -s --noproxy '*' -o /dev/null -w '%{http_code}' "$1" || true)" != 200 ] || return 0
    sleep 1
  done
  return 1
}

# logged <file> <command...>: runs it with its output in out/<file>; a failure prints the end of it.
logged() {
  local file="$OUT/$1"; shift
  "$@" > "$file" 2>&1 || { tail -n 60 "$file" >&2; die "it failed; all of it is in $file"; }
}

save_logs() {
  local id service
  mkdir -p "$OUT"
  for id in $(docker ps -aq --filter "label=$LABEL"); do
    service="$(docker inspect --format '{{index .Config.Labels "com.docker.compose.service"}}' "$id")"
    docker logs "$id" > "$OUT/$service.log" 2>&1 || true
    log "$OUT/$service.log"
  done
}

# What every proof reads. A Windows user's own dev settings (AMS_ADMIN_*, AMS_CR_DB) must not reach it.
proof_env() {
  need node
  [ -f "$DIR/seeded" ] || [ "$command" = seed ] || die "the stack $NAME is not seeded (stack.sh seed --name $NAME)"
  unset AMS_ADMIN_USER AMS_ADMIN_PASSWORD AMS_CR_DB
  AMS_PG_CONTAINER="$(container db)"
  AMS_PG_PORT="$(docker port "$AMS_PG_CONTAINER" 5432/tcp | head -n 1)"
  AMS_PG_PORT="${AMS_PG_PORT##*:}"
  AMS_PUSH_URL="http://$(docker port "$(container push)" 8080/tcp | head -n 1)"
  AMS_API_LOG="$(node_path "$OUT/api.log")"
  export AMS_PG_CONTAINER AMS_PG_PORT AMS_PUSH_URL AMS_API_LOG AMS_SEED_ADMIN_PASSWORD AMS_TEST_PASSWORD
  export PGPASSWORD="$POSTGRES_PASSWORD" AMS_API_URL="$API_URL" AMS_WEB_URL="$WEB_URL" AMS_API_DIR="$STACK_API"
  export AMS_KPROOF_DB="$DB_NAME" AMS_KPROOF_CONFIRM="$DB_NAME"
}

# Keeps out/api.log up to date while proofs run: some count its lines. Returns once the file has caught up.
follow_api_log() {
  local id size=-1 now i
  id="$(container backend)"
  docker logs -f "$id" > "$OUT/api.log" 2>&1 &
  log_pid=$!
  trap 'kill "$log_pid" 2>/dev/null || true' EXIT
  for ((i = 0; i < 30; i++)); do
    sleep 1
    now="$(wc -c < "$OUT/api.log")"
    [ "$now" != "$size" ] || return 0
    size="$now"
  done
}

# checkout <option> <folder> <file it must have>: the folder in the form Node and Docker read.
checkout() {
  [ -f "$2/$3" ] || die "$1 $2: no $3 there"
  node_path "$(cd "$2" && pwd)"
}

# ---------------- commands ----------------
# The steps are chained: `set -e` does not work inside a command that `logged` runs.
migration_scripts() (
  unset MSYS_NO_PATHCONV MSYS2_ARG_CONV_EXCL # dotnet-ef gets a /tmp path from build-scripts.sh
  cd "$STACK_API" &&
    dotnet tool restore &&
    dotnet build Ams.Modular.slnx &&
    bash deploy/migrate/build-scripts.sh
)

up() {
  [ ${#args[@]} -eq 0 ] || die "up takes options only"
  need node dotnet curl
  local v
  if [ -f "$ENV_FILE" ]; then
    # shellcheck disable=SC1090
    . "$ENV_FILE"
  elif [ -n "$(docker ps -aq --filter "label=$LABEL")$(docker volume ls -q --filter "label=$LABEL")" ]; then
    die "parts of a stack $NAME are left without its secrets (stack.sh down --name $NAME)"
  fi
  STACK_NAME="$NAME"
  STACK_PORT="${opt_port:-${STACK_PORT:-4390}}"
  STACK_SUBNET="${opt_subnet:-${STACK_SUBNET:-172.31.90.0/24}}"
  opt_api="${opt_api:-${STACK_API:-$HERE/../../..}}"
  opt_web="${opt_web:-$STACK_WEB}"
  [[ "$STACK_PORT" =~ ^[1-9][0-9]{3,4}$ ]] && [ "$STACK_PORT" -ge 1024 ] && [ "$STACK_PORT" -lt 65535 ] || die "--port: a number from 1024 to 65534"
  STACK_WEB_PORT=$((STACK_PORT + 1))
  # Private addresses only: the API believes the forwarded address of whoever is in this subnet. 10.9.* is what front.mjs gives out.
  [[ "$STACK_SUBNET" =~ ^(10|172\.(1[6-9]|2[0-9]|3[01])|192\.168)(\.[0-9]{1,3}){2,3}/(1[6-9]|2[0-8])$ ]] && [[ "$STACK_SUBNET" != 10.9.* ]] \
    || die "--subnet: a private one such as 172.31.91.0/24, not 10.9.*"
  # A checkout from before scripts/lib/psql.mjs has runners that go to the dev database whatever the stack says.
  STACK_API="$(checkout --api "$opt_api" scripts/lib/psql.mjs)"
  [ -z "$opt_web" ] || STACK_WEB="$(checkout --web "$opt_web" Caddyfile)"

  mkdir -p "$OUT"
  chmod 700 "$STATE_ROOT" "$DIR"
  : > "$DIR/no-ca"
  [ -n "$PUSH_PRIVATE_KEY" ] || read -r PUSH_PUBLIC_KEY PUSH_PRIVATE_KEY < <(push_keys)
  for v in "${SECRETS[@]}"; do
    [ -n "${!v}" ] || printf -v "$v" '%s' "Ks$(random)A7q" # capital, small, digit: the seeded password rules
  done
  save_env
  load

  log "$NAME: migration scripts from $STACK_API"
  logged build.log migration_scripts
  log "$NAME: images${STACK_WEB:+, the web from $STACK_WEB}"
  logged images.log compose build
  log "$NAME: starting"
  if ! compose up -d > "$OUT/up.log" 2>&1; then
    tail -n 30 "$OUT/up.log" >&2
    save_logs
    die "it did not start; the logs are above (stack.sh down --name $NAME removes it)"
  fi
  wait_http "$API_URL/health" 60 || { save_logs; die "the API does not answer on $API_URL"; }
  [ -z "$STACK_WEB" ] || wait_http "http://127.0.0.1:$STACK_WEB_PORT/" 60 || { save_logs; die "the web does not answer on $WEB_URL"; }
  log "$NAME is up after ${SECONDS}s: API $API_URL${STACK_WEB:+, web $WEB_URL}; secrets in $ENV_FILE"
}

seed_all() (
  cd "$STACK_API" &&
    node scripts/kproof/seed-users.mjs &&
    node scripts/kproof/kproof-data.mjs
)

seed() {
  load; proof_env
  logged seed.txt seed_all
  touch "$DIR/seeded"
  log "$NAME is seeded after ${SECONDS}s"
}

prove() {
  [ ${#args[@]} -gt 0 ] || die "prove: which runners?"
  load; proof_env
  local a suite runner failed=0 file
  local -A chosen=()
  for a in "${args[@]}"; do
    runner="${a#*:}"
    [[ "$runner" =~ ^[a-z0-9]+$ ]] || die "not a runner: $a"
    for suite in proofs kv2 inv3 ''; do
      if [ "$a" != "$runner" ] && [ "$suite" != "${a%%:*}" ]; then continue; fi # kv2:rv names its suite
      if [ -f "$STACK_API/scripts/kproof/$suite/$runner.mjs" ]; then break; fi
    done
    [ -n "$suite" ] || die "no runner $a in scripts/kproof/proofs, kv2 or inv3"
    chosen[$suite]+=" $runner"
  done
  rm -f "$OUT/api-earlier.log"
  follow_api_log
  for suite in "${!chosen[@]}"; do
    file="$OUT/prove-$suite${chosen[$suite]// /-}.txt"
    # shellcheck disable=SC2086
    (cd "$STACK_API" && node "scripts/kproof/$suite/run.mjs" ${chosen[$suite]}) 2>&1 | tee "$file" || failed=1
    log "all of it is in $file"
  done
  [ "$failed" = 0 ] || die "a runner failed"
}

# A proof that names the dev database's port or container itself would read that database, not this one.
reads_dev_database() { # reads_dev_database <folder> <proof>
  local files=("$1/$2.mjs") other
  while IFS= read -r other; do
    [ ! -f "$1/$other.mjs" ] || files+=("$1/$other.mjs")
  done < <(grep -oE "from '\./[A-Za-z0-9-]+\.mjs'" "$1/$2.mjs" | sed "s|from '\./||; s|\.mjs'||")
  grep -hE "'5544'|'ams-modular-postgres'" "${files[@]}" | grep -v AMS_PG_PORT > /dev/null
}

walk() {
  [ ${#args[@]} -gt 1 ] || die "walk: <web checkout> <proof...>"
  load; proof_env
  container web > /dev/null
  local web e2e a proof failed=0 parts extra started
  web="$(checkout walk "${args[0]}" e2e/cloud/login.mjs)"
  e2e="$web/e2e/cloud"
  [ -d "$e2e/node_modules/playwright" ] || die "in $e2e run: npm ci && npx playwright install chromium"
  for a in "${args[@]:1}"; do
    proof="${a%% *}"; proof="${proof%.mjs}"
    [[ "$proof" =~ ^[A-Za-z0-9-]+$ ]] && [ -f "$e2e/$proof.mjs" ] || die "no proof $proof in $e2e"
    ! reads_dev_database "$e2e" "$proof" || die "$proof goes to the dev database by its port or container; it cannot run on a stack until it reads AMS_PG_PORT"
  done
  mkdir -p "$OUT/shots"
  follow_api_log
  for a in "${args[@]:1}"; do
    read -ra parts <<< "$a"
    proof="${parts[0]%.mjs}"
    extra=("${parts[@]:1}")
    [ ${#extra[@]} -gt 0 ] || extra=("$(node_path "$OUT/shots")") # most proofs take a folder for their pictures
    started=$SECONDS
    if (cd "$web" && timeout 900 node "e2e/cloud/$proof.mjs" "${extra[@]}") 2>&1 | tee "$OUT/walk-$proof.txt"; then
      log "$proof passed, $((SECONDS - started))s"
    else
      failed=1
      log "$proof FAILED, $((SECONDS - started))s; all of it is in $OUT/walk-$proof.txt"
    fi
  done
  [ "$failed" = 0 ] || die "a browser proof failed"
}

checks() {
  load
  local db c rows view want got failed=0
  db="$(container db)"
  for c in "${CHECKS[@]}"; do
    if ! rows="$(docker exec -i "$db" psql -X -U postgres -d "$DB_NAME" -At -v ON_ERROR_STOP=1 < "$STACK_API/scripts/kproof/sql/$c.sql")"; then
      failed=1; log "FAIL $c: the check did not run"
    elif [ -n "$rows" ]; then
      failed=1; log "FAIL $c:"; printf '%s\n' "$rows"
    else
      log "ok   $c: 0 rows"
    fi
  done
  # The server compares these after every deploy (deploy/checks.sh): a migration that adds one must change expect.env too.
  for c in TABLES:pg_tables SEQUENCES:pg_sequences; do
    view="${c#*:}" c="EXPECT_FIN_${c%%:*}"
    want="$(sed -n "s/^$c=\([0-9]*\).*/\1/p" "$STACK_API/deploy/migrate/expect.env")"
    got="$(docker exec "$db" psql -X -U postgres -d "$DB_NAME" -Atc "SELECT count(*) FROM $view WHERE schemaname = 'fin'")"
    if [ -n "$want" ] && [ "$got" = "$want" ]; then log "ok   $c: $got"; else failed=1; log "FAIL $c: the database has $got, expect.env says ${want:-nothing}"; fi
  done
  # For information, as deploy/checks.sh prints it.
  log "$(docker exec -i "$db" psql -X -U postgres -d "$DB_NAME" -At -v ON_ERROR_STOP=1 < "$STACK_API/deploy/migrate/checks/ntf_push_day.sql" || true)"
  [ "$failed" = 0 ] || die "a check failed"
}

# The rows of `year` do not add up across the modules: no other proof and no check runs on this stack after it.
year() {
  local step
  load; proof_env
  for step in "${args[@]:-fill measure}"; do
    for step in $step; do
      [[ "$step" =~ ^(fill|measure)$ ]] || die "year: fill or measure"
      AMS_STACK_API="$(container backend)" node "$(node_path "$STACK_API/scripts/kproof/ntf-year/$step.mjs")" 2>&1 | tee "$OUT/year-$step.txt"
    done
  done
}

# again <log> <NAME=value...>: starts the API again with these settings of compose.yml, and the others of that kind as they are now. Its
# container is made anew from its image: code that was only copied into the old one is gone, and a proof that counts lines of its log
# cannot run after this in the same prove.
again() {
  local id file="$1"; shift
  id="$(container backend)"
  AMS_MORNING_HOUR="$(docker exec "$id" printenv Notifications__MorningHour)"
  AMS_EVENING_HOUR="$(docker exec "$id" printenv Notifications__EveningHour)"
  AMS_OPEN_FOR_ALL="$(docker exec "$id" printenv Notifications__OpenForAll)"
  AMS_PUSH_PUBLIC_KEY="$(docker exec "$id" printenv Notifications__Push__PublicKey)"
  AMS_PUSH_PRIVATE_KEY="$(docker exec "$id" printenv Notifications__Push__PrivateKey)"
  export AMS_MORNING_HOUR AMS_EVENING_HOUR AMS_OPEN_FOR_ALL AMS_PUSH_PUBLIC_KEY AMS_PUSH_PRIVATE_KEY "$@"
  mkdir -p "$OUT"
  # The log goes with a container that is replaced, and a proof may read all of it (apiLog in proofs/ntflib.mjs).
  logged "$file" compose stop backend
  docker logs "$id" > "$OUT/api-stopped.log" 2>&1
  logged "$file" compose up -d --no-deps --no-build backend
  [ "$(container backend)" = "$id" ] || cat "$OUT/api-stopped.log" >> "$OUT/api-earlier.log"
  rm -f "$OUT/api-stopped.log"
  wait_http "$API_URL/health" 120 || { save_logs; die "the API does not answer on $API_URL"; }
}

bell() {
  local open
  case "${args[*]}" in
    all) open=true ;;
    admins) open=false ;;
    *) die "bell: all or admins" ;;
  esac
  load
  again bell.log AMS_OPEN_FOR_ALL="$open"
  log "$NAME: the notification center is open for ${args[0]}, after ${SECONDS}s"
}

push() {
  load
  case "${args[*]}" in
    on) again push.log AMS_PUSH_PUBLIC_KEY="$PUSH_PUBLIC_KEY" AMS_PUSH_PRIVATE_KEY="$PUSH_PRIVATE_KEY" ;;
    off) again push.log AMS_PUSH_PUBLIC_KEY= AMS_PUSH_PRIVATE_KEY= ;;
    *) die "push: on or off" ;;
  esac
  log "$NAME: web push is ${args[0]}, after ${SECONDS}s"
}

hours() {
  [[ "${args[*]}" =~ ^(1?[0-9]|2[0-3])\ (1?[0-9]|2[0-4])$ ]] || die "hours: two hours, 0-23 and 0-24"
  load
  again hours.log AMS_MORNING_HOUR="${args[0]}" AMS_EVENING_HOUR="${args[1]}"
  log "$NAME: morning is at ${args[0]} and evening at ${args[1]}, after ${SECONDS}s"
}

logs() {
  if [ ${#args[@]} -eq 0 ]; then save_logs; return; fi
  local id
  id="$(docker ps -aq --filter "label=$LABEL" --filter "label=com.docker.compose.service=${args[0]}")"
  [ -n "$id" ] || die "the stack $NAME has no ${args[0]} (db, migrate, backend, front, push, web)"
  docker logs "$id"
}

down() {
  local ids
  ids="$(docker ps -aq --filter "label=$LABEL")"
  # shellcheck disable=SC2086
  [ -z "$ids" ] || docker rm -fv $ids > /dev/null
  ids="$(docker volume ls -q --filter "label=$LABEL")"
  # shellcheck disable=SC2086
  [ -z "$ids" ] || docker volume rm $ids > /dev/null
  ids="$(docker network ls -q --filter "label=$LABEL")"
  # shellcheck disable=SC2086
  [ -z "$ids" ] || docker network rm $ids > /dev/null
  ids="$(docker image ls -q --filter "label=$LABEL" | sort -u)"
  # shellcheck disable=SC2086
  [ -z "$ids" ] || docker image rm -f $ids > /dev/null
  rm -rf -- "${STATE_ROOT:?}/${NAME:?}"
  log "$NAME is removed"
}

case "$command" in
  up|seed|prove|walk|checks|year|bell|push|hours|logs|down) local_docker; "$command" ;;
  help|-h|--help) usage ;;
  *) usage >&2; die "unknown command $command" ;;
esac
