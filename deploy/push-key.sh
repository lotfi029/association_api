#!/usr/bin/env bash
# Makes the key of web push, once, on the VPS, and writes it to .env (association_docs operations/deploy-hostinger.md, "The key of web push").
#   ./push-key.sh              refuses when .env holds a key already
#   ./push-key.sh --replace    a new key in its place: each device renews itself when its person next opens the system
# The API reads the key when it starts. The private key is never printed.
set -euo pipefail
# shellcheck source=deploy/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

REPLACE=0
case "$#:${1:-}" in
  0:) ;;
  1:--replace) REPLACE=1 ;;
  *) die "usage: ./push-key.sh [--replace]" ;;
esac

require_env_file
[ -O "$ENV_FILE" ] || die "$ENV_FILE belongs to another user - run this as its owner"

# The push servers are told https://<DOMAIN>, and the API does not start when that is no address.
domain="$(env_value DOMAIN || true)"
[[ "$domain" =~ ^([a-z0-9]([a-z0-9-]*[a-z0-9])?\.)+[a-z][a-z0-9-]*[a-z0-9]$ ]] \
  || die "DOMAIN in $ENV_FILE is not one host name: web push needs the domain"

if [ "$REPLACE" = 0 ] && grep -qE '^PUSH_(PUBLIC|PRIVATE)_KEY=.' "$ENV_FILE"; then
  die "$ENV_FILE holds a key already. --replace makes a new one, and then no device gets a push until its person opens the system again"
fi

base64url() { # base64url <hex>
  # shellcheck disable=SC2059
  printf "$(sed 's/../\\x&/g' <<< "$1")" | base64 | tr -d '=\n' | tr '+/' '-_'
}

# The DER form of a P-256 key has one fixed shape: the number (32 bytes), the name of the curve, the public point (04 and 64 bytes).
pair="$(openssl ecparam -name prime256v1 -genkey -noout -outform DER | od -An -v -tx1 | tr -d ' \n')"
[[ "$pair" =~ ^30770201010420([0-9a-f]{64})a00a06082a8648ce3d030107a144034200(04[0-9a-f]{128})$ ]] || die "openssl made a key of another form"
private_key="$(base64url "${BASH_REMATCH[1]}")"
public_key="$(base64url "${BASH_REMATCH[2]}")"

# Both lines at once: with half a key the API does not start.
new="$(mktemp "$ENV_FILE.XXXXXX")"   # mode 600
trap 'rm -f "$new"' EXIT
{
  sed -E '/^PUSH_(PUBLIC|PRIVATE)_KEY=/d' "$ENV_FILE" | sed -e '$a\'
  printf 'PUSH_PUBLIC_KEY=%s\nPUSH_PRIVATE_KEY=%s\n' "$public_key" "$private_key"
} > "$new"
chmod 600 "$new"
mv -f "$new" "$ENV_FILE"

log "the key of web push is in $ENV_FILE, public part $public_key"
log "now: copy the two PUSH_ lines to the password manager, then restart the API: source ./lib.sh && dc up -d --no-deps api"
