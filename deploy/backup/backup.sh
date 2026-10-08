#!/usr/bin/env bash
# DEPLOY-API: database dump + uploads archive. Runs inside the `backup` service (postgres:17: pg_dump 17, tar, GNU date).
#   backup.sh [label]   one backup now:  <label>-<YYYYmmdd-HHMMSS>.dump  (pg_dump -Fc)
#                                        <label>-<YYYYmmdd-HHMMSS>-uploads.tar.gz
#                       then prunes files older than BACKUP_RETENTION_DAYS (14). label defaults to "manual".
#   backup.sh --loop    the service's command: a "daily" backup every day at BACKUP_HOUR, local time (TZ=Africa/Cairo).
# Needs PGHOST PGUSER PGPASSWORD PGDATABASE, BACKUP_DIR, UPLOADS_DIR. Exits non-zero (and logs it) on any failure;
# in --loop mode a failed run is logged as BACKUP FAILED and the loop waits for the next day.
set -euo pipefail

: "${PGHOST:?}" "${PGUSER:?}" "${PGPASSWORD:?}" "${PGDATABASE:?}"
BACKUP_DIR="${BACKUP_DIR:-/backups}"
UPLOADS_DIR="${UPLOADS_DIR:-/data/uploads}"
RETENTION_DAYS="${BACKUP_RETENTION_DAYS:-14}"
BACKUP_HOUR="${BACKUP_HOUR:-3}"

log() { printf '[backup %s] %s\n' "$(date '+%Y-%m-%d %H:%M:%S %Z')" "$*"; }

backup_once() {
  local label="$1" stamp dump tarball
  [[ "$label" =~ ^[A-Za-z0-9._-]+$ ]] || { log "ERROR: bad label '$label'"; return 1; }
  [ -d "$BACKUP_DIR" ] && [ -w "$BACKUP_DIR" ] || { log "ERROR: $BACKUP_DIR is missing or not writable by uid $(id -u)"; return 1; }
  stamp="$(date '+%Y%m%d-%H%M%S')"
  dump="$BACKUP_DIR/$label-$stamp.dump"
  tarball="$BACKUP_DIR/$label-$stamp-uploads.tar.gz"

  pg_dump -Fc --no-password -f "$dump.part" "$PGDATABASE" || { rm -f "$dump.part"; log "ERROR: pg_dump failed"; return 1; }
  pg_restore --list "$dump.part" >/dev/null || { rm -f "$dump.part"; log "ERROR: the dump does not read back"; return 1; }
  mv "$dump.part" "$dump"

  tar -czf "$tarball.part" -C "$UPLOADS_DIR" . || { rm -f "$tarball.part"; log "ERROR: uploads tar failed"; return 1; }
  mv "$tarball.part" "$tarball"

  [ -s "$dump" ] && [ -s "$tarball" ] || { log "ERROR: empty backup file"; return 1; }
  log "OK $(basename "$dump") ($(stat -c %s "$dump") bytes), $(basename "$tarball") ($(stat -c %s "$tarball") bytes)"

  local pruned
  pruned="$(find "$BACKUP_DIR" -maxdepth 1 -type f \( -name '*.dump' -o -name '*-uploads.tar.gz' \) -mtime +"$((RETENTION_DAYS - 1))" -print -delete | wc -l)"
  [ "$pruned" -eq 0 ] || log "pruned $pruned file(s) older than $RETENTION_DAYS days"
  printf '%s\n' "$dump" > "$BACKUP_DIR/.last-success"
}

seconds_until_next_run() {
  local now next
  now="$(date +%s)"
  next="$(date -d "today $(printf '%02d' "$BACKUP_HOUR"):00" +%s)"
  [ "$next" -gt "$now" ] || next="$(date -d "tomorrow $(printf '%02d' "$BACKUP_HOUR"):00" +%s)"
  echo $((next - now))
}

if [ "${1:-}" = "--loop" ]; then
  trap 'log "stopping"; exit 0' TERM INT
  [[ "$BACKUP_HOUR" =~ ^([0-9]|1[0-9]|2[0-3])$ ]] || { log "ERROR: BACKUP_HOUR must be 0-23"; exit 1; }
  log "daily backups at $(printf '%02d' "$BACKUP_HOUR"):00 $(date +%Z), keeping $RETENTION_DAYS days, into $BACKUP_DIR"
  while true; do
    wait_s="$(seconds_until_next_run)"
    log "next backup in ${wait_s}s"
    sleep "$wait_s" & wait $!
    backup_once daily || log "BACKUP FAILED - see the error above; next attempt tomorrow"
  done
else
  backup_once "${1:-manual}"
fi
