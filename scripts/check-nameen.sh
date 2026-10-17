#!/usr/bin/env bash
# BS-A1b (REMOVE-NAMEEN-PLAN §4, NE-A3): Arabic-only data. Fails when an English-name member - NameEn, FullNameEn,
# FirstNameEn, LastNameEn or the permission LabelEn - appears in src/** outside Migrations/ (migration history keeps the
# dropped columns on purpose). Run by scripts/format-check.sh, so CI and the local format gate both enforce it.
#
#   NAMEEN_CHECK_BREAK=1  plants one hit in a temporary file under src/ (removed on exit) - the guard's positive control.
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$REPO_ROOT"

planted=""
if [ "${NAMEEN_CHECK_BREAK:-}" = "1" ]; then
  planted="src/SharedKernel/__nameen_positive_control.cs"
  printf 'internal sealed class NameEnPositiveControl { public string? NameEn { get; set; } }\n' > "$planted"
  trap 'rm -f "$planted"' EXIT
fi

hits="$(grep -rnE '(Name|FullName|FirstName|LastName|Label)En\b|\b(name|fullName|firstName|lastName|label)En\b' src \
  --include='*.cs' --include='*.csproj' --include='*.json' \
  | grep -v '/Migrations/' | grep -v '/bin/' | grep -v '/obj/' || true)"

if [ -n "$hits" ]; then
  echo "$hits"
  echo "[nameen-check] English-name members found outside Migrations/ - Arabic-only data (BS-A1b). FAIL"
  exit 1
fi
echo "[nameen-check] no English-name member in src/** outside Migrations/ - ok"
