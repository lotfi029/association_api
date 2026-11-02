#!/usr/bin/env bash
# FC-FIX-2 (Part A): a module's *.Domain project never throws - every failure, argument guards included, is a
# SharedKernel Result. Fails on `throw`, `Throw*(` guard helpers (ArgumentException.ThrowIfNullOrWhiteSpace, ...) in
# src/Modules/<Module>/<Module>.Domain/**. The default module list is every module converted so far (FC-FIX-2c
# Beneficiaries; DR the rest). Run by scripts/format-check.sh, so CI and the local format gate both enforce it.
#
#   DOMAIN_THROWS_BREAK=1  plants one throw in a temporary file under the first listed domain (removed on exit) - the
#                          guard's positive control.
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$REPO_ROOT"

modules=("$@")
if [ ${#modules[@]} -eq 0 ]; then
  modules=(Beneficiaries Suppliers Hr Inventory Kitchen Finance)
fi

planted=""
if [ "${DOMAIN_THROWS_BREAK:-}" = "1" ]; then
  planted="src/Modules/${modules[0]}/${modules[0]}.Domain/__throw_positive_control.cs"
  printf 'internal static class ThrowPositiveControl { public static void X() => throw new System.InvalidOperationException(); }\n' > "$planted"
  trap 'rm -f "$planted"' EXIT
fi

status=0
for m in "${modules[@]}"; do
  dir="src/Modules/$m/$m.Domain"
  hits="$(grep -rnE '\bthrow\b|\.Throw[A-Za-z]*\(' "$dir" --include='*.cs' | grep -v '/bin/' | grep -v '/obj/' \
    | grep -vE '^[^:]+:[0-9]+:\s*///?' || true)"
  if [ -n "$hits" ]; then
    echo "$hits"
    echo "[domain-throws] $m.Domain throws - return a Result instead (FC-FIX-2). FAIL"
    status=1
  else
    echo "[domain-throws] $m.Domain has no throw - ok"
  fi
done
exit $status
