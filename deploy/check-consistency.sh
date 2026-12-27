#!/usr/bin/env bash
# The values that stand in two places are equal in both, so a deploy checks what the proofs proved. Run by scripts/check.mjs
# (CI and the local command). Makes every comparison, whatever fails, and exits 1 if any did.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

fail=0
same() { # $1 = what, $2 = here, $3 = its value, $4 = there, $5 = its value
  if [ -n "$3" ] && [ "$3" = "$5" ]; then echo "[check-consistency] $1: $3 - ok"; return; fi
  echo "[check-consistency] $1: $2=${3:-missing} != $4=${5:-missing}. FAIL"
  fail=1
}
value() { grep -oP "$1" "$2" || true; } # $1 = pattern, $2 = file

# D1: 99-grants.sql's insert-only ledgers = the migrations' REVOKE ... FROM PUBLIC tables
bash deploy/migrate/check-ledgers.sh || fail=1

# the migrate image ships copies of the money checks; the kproof originals are the source of truth
for f in fin_balance_check fin_sponsorship_check fin_loan_check fin_party_check; do
  if diff -u "scripts/kproof/sql/$f.sql" "deploy/migrate/checks/$f.sql"; then echo "[check-consistency] $f.sql: the same - ok"
  else echo "[check-consistency] $f.sql: the image's copy differs. FAIL"; fail=1; fi
done

# DEPLOY-FIX-1: the counts checks.sh reads from the image = the counts cloud-verify.sh proves
catalog="$(value '^EXPECT_CATALOG=\K[0-9]+$' deploy/migrate/expect.env)"
fin_tables="$(value '^EXPECT_FIN_TABLES=\K[0-9]+$' deploy/migrate/expect.env)"
same "permission catalog" expect.env "$catalog" cloud-verify.sh "$(value '^EXPECTED_CATALOG=\K[0-9]+' scripts/cloud-verify.sh)"
same "fin tables" expect.env "$fin_tables" cloud-verify.sh "$(value '^EXPECTED_FIN_TABLES=\K[0-9]+' scripts/cloud-verify.sh)"
# the proofs' own copy of the catalog count (cloud-fresh-check.sh reads expect.env itself)
same "permission catalog" expect.env "$catalog" proofs/lib.mjs \
  "$(value '^export const EXPECTED_CATALOG = \K[0-9]+' scripts/kproof/proofs/lib.mjs)"

# the dotnet-ef tool manifest pins the EF Core version the app builds against (node, not jq: Windows has no jq)
same "EF Core" Directory.Packages.props \
  "$(value 'Include="Microsoft.EntityFrameworkCore.Design" Version="\K[^"]+' Directory.Packages.props)" dotnet-tools.json \
  "$(node -p "require('./dotnet-tools.json').tools['dotnet-ef'].version")"

exit "$fail"
