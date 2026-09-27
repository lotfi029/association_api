#!/usr/bin/env bash
# Linux cloud container only. Not for local Windows.
#
# CLOUD-0A: minimum KPROOF master data (scripts/kproof/*.json, UTF-8, Arabic names) through the API,
# each item only if missing, then the Storekeeper/KitchenManager/Cook scopes. Run after
# scripts/cloud-seed-users.sh.
set -euo pipefail

# shellcheck source=scripts/cloud-common.sh
source "$(dirname "${BASH_SOURCE[0]}")/cloud-common.sh"
require_secret_vars
wait_http "$AMS_API_URL/health" 5 || die "API not healthy on $AMS_API_URL - run scripts/cloud-setup.sh first."
node "$REPO_ROOT/scripts/kproof/kproof-data.mjs"
