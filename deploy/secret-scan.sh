#!/usr/bin/env bash
# DEPLOY-API: fails when a credential-looking string is committed. Scans every tracked file (or, with --staged, only
# the lines a commit would add), and checks that deploy/.env.example holds placeholders only.
# Known, documented dev-only values are allowed: the throwaway local Postgres password `postgres` (docker-compose.yml,
# the design-time factories, scripts/cloud-common.sh).
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

patterns=(
  '-----BEGIN [A-Z ]*PRIVATE KEY-----'
  'gh[pousr]_[A-Za-z0-9]{36}'
  'github_pat_[A-Za-z0-9_]{40,}'
  'AKIA[0-9A-Z]{16}'
  'xox[baprs]-[A-Za-z0-9-]{10,}'
  '(Password|PGPASSWORD|POSTGRES_PASSWORD|DB_APP_PASSWORD|JWT_KEY|JwtSettings__Key|AMS_SEED_ADMIN_PASSWORD)[=:] *["'"'"']?[A-Za-z0-9+/=_#!@%^&*.-]{12,}(["'"'"'; ,]|$)'
  '[0-9a-f]{64,}'
)
regex="$(IFS='|'; echo "${patterns[*]}")"

scan_rc=0
if [ "${1:-}" = "--staged" ]; then
  hits="$(git diff --cached -U0 --no-color | grep -E '^\+[^+]' | grep -nE -e "$regex")" || scan_rc=$?
elif [ "${1:-}" = "--range" ]; then
  hits="$(git diff "$2" -U0 --no-color | grep -E '^\+[^+]' | grep -nE -e "$regex")" || scan_rc=$?
else
  hits="$(git ls-files -z -- ':!PROGRESS.md' ':!docs/**' ':!**/Migrations/**' | xargs -0 grep -InE -e "$regex" --)" || scan_rc=$?
fi
# grep: 0 = matches, 1 = none (xargs reports 123 when a grep run found none), anything else = the scan itself failed
case "$scan_rc" in 0|1|123) ;; *) echo "[secret-scan] ERROR: the scan failed (exit $scan_rc)"; exit 2 ;; esac
fail=0
if [ -n "$hits" ]; then echo "[secret-scan] credential-looking strings:"; printf '%s\n' "$hits" | cut -c1-160; fail=1; fi

# .env.example: every value is a <placeholder>, empty, or a known non-secret default. FC A5: the four optional
# ORGANIZATION_* keys (printed on the family export, not secrets) ship empty. So does the key of web push, which push-key.sh makes.
bad="$(grep -vE '^\s*(#|$)' deploy/.env.example \
  | grep -vE "^(IMAGE_TAG|WEB_IMAGE_TAG|DOMAIN|ACME_EMAIL|POSTGRES_PASSWORD|DB_APP_PASSWORD|JWT_KEY|AMS_SEED_ADMIN_PASSWORD|BACKUP_UID|BACKUP_GID)='?<[^>]*>'?$" \
  | grep -vE '^(POSTGRES_USER=postgres|POSTGRES_DB=ams_modular|BACKUP_DIR=/opt/ams/backups|BACKUP_HOUR=[0-9]+|BACKUP_RETENTION_DAYS=[0-9]+)$' \
  | grep -vE '^(ORGANIZATION_(NAME|ADDRESS|PHONE|REGISTRATION_NO)|PUSH_(PUBLIC|PRIVATE)_KEY)=$' || true)"
if [ -n "$bad" ]; then echo "[secret-scan] deploy/.env.example holds a non-placeholder value:"; printf '%s\n' "$bad" | cut -d= -f1; fail=1; fi

[ "$fail" -eq 0 ] && echo "[secret-scan] 0 findings${1:+ ($1)}"
exit "$fail"
