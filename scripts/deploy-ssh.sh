#!/usr/bin/env bash
# Asks the VPS for a deploy over ssh, and asks again by itself when nothing was started there. The `deploy` job of release.yml runs it:
#   VPS_HOST=<host> scripts/deploy-ssh.sh web <sha>      (or: api <sha>)
# It needs ~/.ssh/deploy_key and ~/.ssh/known_hosts. The server's output passes through as it comes, and a copy is judged when ssh fails.
# At most 3 tries, with pauses of 30 s and 60 s (DEPLOY_SSH_PAUSE_1, DEPLOY_SSH_PAUSE_2). It tries again only when:
#   - ssh could not connect: exit code 255 and not a word from the server; or
#   - the server itself failed in its step "1/6 pull", before any later step.
# Anything else ends at once with the same exit code. The steps are the log lines of deploy.sh on the server (deploy/ in association_api).
# This file is the same in association_api and association_web: change both together.
set -euo pipefail

: "${VPS_HOST:?is not set}"
pauses=("${DEPLOY_SSH_PAUSE_1:-30}" "${DEPLOY_SSH_PAUSE_2:-60}")
tries=$((${#pauses[@]} + 1))

copy="$(mktemp)"
trap 'rm -f "$copy"' EXIT

# What this script says itself. Never put VPS_HOST in it: it is a secret.
say() { printf 'deploy-ssh: %s\n' "$*"; }

# Judges the last try by its exit code and the copy of its output. Sets `why`; true means nothing was started.
nothing_started() {
  local first=""
  if [ "$status" -eq 255 ]; then
    # When ssh could not connect, its own message is the first line; the server can say nothing in that case.
    IFS= read -r first < "$copy" || true
    case "$first" in
      "" | "ssh: connect to host "* | "ssh: Could not resolve hostname "* | "kex_exchange_identification: "* | \
        "Connection timed out during banner exchange"*)
        why="the connection to the server was never made"
        return 0
        ;;
    esac
    why="ssh reached the server and then failed, so the server may still be working"
    return 1
  fi
  # 128 and more: a signal stopped ssh here (a cancelled job), which says nothing about the server.
  if [ "$status" -ge 128 ]; then
    why="ssh was stopped here, so the server may still be working"
    return 1
  fi
  # Any sign of a later step counts, wherever it stands in a line: a doubt must never start a second deploy.
  if grep -qaE '[2-6]/6 ' "$copy"; then
    why="the server was past the pull, so the deploy had started"
    return 1
  fi
  if grep -qaE '^\[[0-9:]+\] 1/6 pull' "$copy"; then
    why="the server failed while pulling the images"
    return 0
  fi
  why="the server refused before the pull, and another try would not change that"
  return 1
}

try=1
while true; do
  status=0
  ssh -i ~/.ssh/deploy_key -o IdentitiesOnly=yes -o StrictHostKeyChecking=yes -o ServerAliveInterval=30 \
    "deploy@$VPS_HOST" "$*" 2>&1 | tee "$copy" || status="${PIPESTATUS[0]}"
  [ "$status" -ne 0 ] || exit 0
  if ! nothing_started; then
    say "not trying again: $why (exit code $status)"
    exit "$status"
  fi
  if [ "$try" -eq "$tries" ]; then
    say "$why, so nothing was started; not trying again, because this was the last of $tries tries (exit code $status)"
    exit "$status"
  fi
  pause="${pauses[$((try - 1))]}"
  say "$why, so nothing was started; trying again in $pause s (try $((try + 1)) of $tries)"
  sleep "$pause"
  try=$((try + 1))
done
