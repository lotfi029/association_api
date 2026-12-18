#!/usr/bin/env bash
# DEPLOY-API: the CI auto-deploy entry point, on the VPS, from /opt/ams. Never run by hand - use deploy.sh.
# It is the forced command of the CI key in /home/deploy/.ssh/authorized_keys (association_docs operations/deploy-hostinger.md §9),
# so that key can run this script and nothing else. The command the workflow sends arrives in SSH_ORIGINAL_COMMAND:
#   api <sha>    ./deploy.sh <sha>                      (web keeps its current tag)
#   web <sha>    ./deploy.sh <current IMAGE_TAG> <sha>  (api keeps its current tag)
# Both repos deploy through here, so a lock makes them wait for each other instead of racing on the same stack.
set -euo pipefail
# shellcheck source=deploy/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

read -r -a args <<< "${SSH_ORIGINAL_COMMAND:-}"
[ "${#args[@]}" -eq 2 ] || die "usage: ci-deploy.sh api|web <40-char sha>"
target="${args[0]}"; sha="${args[1]}"
[[ "$sha" =~ ^[0-9a-f]{40}$ ]] || die "bad sha '$sha' - the full 40-char commit sha"

require_env_file
cd "$DEPLOY_DIR"

exec 9> "$DEPLOY_DIR/.deploy.lock"
log "waiting for the deploy lock"
flock -w 1800 9 || die "another deploy has held the lock for 30 minutes - nothing was deployed"

case "$target" in
  api) "$DEPLOY_DIR/deploy.sh" "$sha" ;;
  web)
    api_tag="$(env_value IMAGE_TAG)"
    [ -n "$api_tag" ] || die "IMAGE_TAG is empty in .env - deploy the api first"
    "$DEPLOY_DIR/deploy.sh" "$api_tag" "$sha"
    ;;
  *) die "unknown target '$target' - api or web" ;;
esac
