#!/usr/bin/env bash
# Linux cloud container only. Not for local Windows.
#
# CLOUD-0A: creates, if missing, one KPROOF employee + login per role (kproof.<role>@local,
# password AMS_TEST_PASSWORD) through the API, in one node process. Prints usernames only; no
# password or token is ever written to a file. Needs scripts/cloud-setup.sh to have run.
set -euo pipefail

# shellcheck source=scripts/cloud-common.sh
source "$(dirname "${BASH_SOURCE[0]}")/cloud-common.sh"
require_secret_vars
wait_http "$AMS_API_URL/health" 5 || die "API not healthy on $AMS_API_URL - run scripts/cloud-setup.sh first."
node "$REPO_ROOT/scripts/kproof/seed-users.mjs"
