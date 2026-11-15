#!/usr/bin/env bash
# INV3 P1 (plan §3): deletes Inventory's attachment folder - proof, signature, pledge and photo files of the documents
# INV3_P1_Reset removed. Pass the configured FileStorage:RootPath (never hard-coded); archive it first.
#   bash scripts/inv3/purge-files.sh "$FileStorage__RootPath"
set -euo pipefail
root="${1:?usage: purge-files.sh <FileStorage:RootPath>}"
[ -d "$root" ] || { echo "no such folder: $root" >&2; exit 1; }
target="$root/Inventory"
if [ -d "$target" ]; then
  n=$(find "$target" -type f | wc -l)
  rm -rf -- "$target"
  echo "deleted $target ($n files)"
else
  echo "nothing to delete: $target does not exist"
fi
