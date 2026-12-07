#!/usr/bin/env bash
# SchoolOS nightly backup: compressed pg_dump plus the upload volume, 14-day retention.
#
# Usage:
#   BACKUP_DIR=/var/backups/schoolos ./deploy/backup.sh
#
# Environment (defaults match docker-compose.prod.yml):
#   COMPOSE_FILE   compose file to use           (default: docker-compose.prod.yml)
#   POSTGRES_USER  database user                 (default: schoolos)
#   POSTGRES_DB    database name                 (default: schoolos)
#   BACKUP_DIR     where archives are written    (default: ./backups)
#   RETENTION_DAYS how many daily copies to keep (default: 14)
#
# The dump is written with --clean so a restore replaces objects, and it includes the audit
# schema, so restoring also restores the tamper-evident trail.

set -euo pipefail

COMPOSE_FILE="${COMPOSE_FILE:-docker-compose.prod.yml}"
POSTGRES_USER="${POSTGRES_USER:-schoolos}"
POSTGRES_DB="${POSTGRES_DB:-schoolos}"
BACKUP_DIR="${BACKUP_DIR:-./backups}"
RETENTION_DAYS="${RETENTION_DAYS:-14}"

STAMP="$(date -u +%Y-%m-%d)"
DUMP_FILE="${BACKUP_DIR}/schoolos-${STAMP}.sql.gz"
STORAGE_FILE="${BACKUP_DIR}/storage-${STAMP}.tar.gz"

mkdir -p "$BACKUP_DIR"

# Docker bind mounts need a path the *daemon* understands. On Linux an absolute host path
# is fine; on Windows (Git Bash) the shell reports /d/... which Docker rejects, while
# `pwd -W` prints D:/... . Only the mount argument is converted; the files stay local.
docker_path() {
  (cd "$1" && pwd -W 2>/dev/null) || printf '%s' "$1"
}

compose() {
  docker compose -f "$COMPOSE_FILE" "$@"
}

echo "[$(date -u +%FT%TZ)] dumping database ${POSTGRES_DB}"
compose exec -T db pg_dump \
  --username "$POSTGRES_USER" \
  --dbname "$POSTGRES_DB" \
  --clean --if-exists --no-owner --no-privileges \
  | gzip -9 > "$DUMP_FILE"

# A dump that is missing the audit table is not a usable backup.
#
# grep -c rather than grep -q: -q exits at the first match, gunzip then dies with SIGPIPE,
# and `set -o pipefail` turns that into a failed pipeline — making the check fail at random
# on dumps that are perfectly fine. -c reads the stream to the end, so the result is stable.
AUDIT_HITS="$(gunzip -c "$DUMP_FILE" | grep -c "audit\.audit_logs" || true)"
if [ "${AUDIT_HITS:-0}" -eq 0 ]; then
  echo "ERROR: dump does not contain audit.audit_logs — refusing to continue" >&2
  exit 1
fi

echo "[$(date -u +%FT%TZ)] archiving uploaded documents"
compose run --rm --no-deps -T \
  -v "$(docker_path "$BACKUP_DIR"):/backup" \
  --entrypoint sh api -c "tar czf /backup/$(basename "$STORAGE_FILE") -C /app/storage ." \
  || echo "WARN: storage archive failed (empty volume?) — continuing"

echo "[$(date -u +%FT%TZ)] pruning archives older than ${RETENTION_DAYS} days"
find "$BACKUP_DIR" -maxdepth 1 -name 'schoolos-*.sql.gz' -mtime "+${RETENTION_DAYS}" -delete
find "$BACKUP_DIR" -maxdepth 1 -name 'storage-*.tar.gz' -mtime "+${RETENTION_DAYS}" -delete

echo "[$(date -u +%FT%TZ)] done:"
ls -lh "$BACKUP_DIR" | tail -n +2
