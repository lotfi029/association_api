# Shared by api.sh, prove.sh and walk.sh: the settings, the folders, and Node's form of a path.
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(cd "$HERE/../../.." && pwd)"
: "${AMS_PROOF_ENV:?set AMS_PROOF_ENV to your filled-in copy of env.example.sh}"
. "$AMS_PROOF_ENV"
case "$AMS_API_URL" in http://localhost:*|http://127.0.0.1:*) ;; *) echo "AMS_API_URL must be on this machine" >&2; exit 1 ;; esac
mkdir -p "$AMS_PROOF_OUT"
node_path() { if command -v cygpath >/dev/null; then cygpath -m "$1"; else printf '%s' "$1"; fi; }
SHIM="$(node_path "$HERE/shim.mjs")"
case "$SHIM" in /*) SHIM="file://$SHIM" ;; *) SHIM="file:///$SHIM" ;; esac
