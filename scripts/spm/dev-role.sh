#!/usr/bin/env bash
# SPM (S3): creates the dev-only social-worker role (no Members.Health) at runtime on the dev database. See dev-role.mjs.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
: "${AMS_KPROOF_DB:=ams_modular}"; export AMS_KPROOF_DB AMS_KPROOF_CONFIRM="${AMS_KPROOF_CONFIRM:-$AMS_KPROOF_DB}"
node scripts/spm/dev-role.mjs
