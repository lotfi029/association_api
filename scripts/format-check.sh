#!/usr/bin/env bash
# Linux cloud container only. Not for local Windows (there, run `dotnet format Ams.Modular.slnx --verify-no-changes`).
#
# R2-FIX-2 (E-4): the format gate on a CRLF copy of the tree. `.editorconfig` asks for CRLF in C#, and a Linux checkout
# can hold LF files (a clone made before .gitattributes, or files a tool just wrote), so `dotnet format` on the checkout
# itself reports every such file. This copies the tracked AND the untracked, not-ignored files (R1: new code is checked
# before it is staged) to a temporary directory, turns *.cs/*.csproj/*.slnx/*.props/*.resx into CRLF there (what a
# Windows checkout sees), and runs `dotnet format --verify-no-changes` on the copy. The checkout is never touched.
#
#   FORMAT_CHECK_BREAK=1  breaks one file's indentation in the COPY only - the gate's positive control (must exit != 0).
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
if [ -d "$HOME/.dotnet" ]; then export DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$HOME/.dotnet/tools:$PATH"; fi

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

cd "$REPO_ROOT"
# BS-A1b: the Arabic-only guard runs with the format gate (CI calls this script).
bash "$REPO_ROOT/scripts/check-nameen.sh"
bash "$REPO_ROOT/scripts/check-domain-throws.sh" Beneficiaries

git ls-files -z --cached --others --exclude-standard \
  | while IFS= read -r -d '' f; do [ -f "$f" ] && printf '%s\0' "$f"; done \
  | tar --null -T - -cf - | tar -xf - -C "$work"

cd "$work"
find . -type f \( -name '*.cs' -o -name '*.csproj' -o -name '*.slnx' -o -name '*.props' -o -name '*.resx' \) -print0 \
  | xargs -0 sed -i 's/\r$//; s/$/\r/'

if [ "${FORMAT_CHECK_BREAK:-}" = "1" ]; then
  sed -i '1s/^/   /' src/SharedKernel/Error.cs
  echo "[format-check] FORMAT_CHECK_BREAK=1: src/SharedKernel/Error.cs indented in the copy"
fi

set +e
dotnet format Ams.Modular.slnx --verify-no-changes -v quiet
code=$?
set -e
echo "[format-check] dotnet format --verify-no-changes on a CRLF copy -> exit $code"
exit "$code"
