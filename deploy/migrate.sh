#!/usr/bin/env bash
# Apply database migrations in production using the self-contained bundle.
#
# Usage:
#   ./deploy/migrate.sh                 # apply pending migrations
#   ./deploy/migrate.sh --dry-run       # list what would run
#
# The runtime API image has no .NET SDK, so migrations are never applied with
# `dotnet ef` inside the container. Build the bundle once per release on a machine with
# the SDK (docs/deployment.md §5) and leave it at artifacts/efbundle-linux-x64; this
# script copies it into the API container and runs it there, where the network reaches
# the `db` service.
#
# Environment:
#   COMPOSE_FILE   compose file to use (default: docker-compose.prod.yml)
#   BUNDLE         host path to the bundle (default: artifacts/efbundle-linux-x64)

set -euo pipefail

# Git Bash on Windows rewrites bare absolute paths in command arguments (it would turn
# /app/efbundle into C:/Program Files/Git/app/efbundle). The variable is ignored elsewhere.
export MSYS_NO_PATHCONV=1

COMPOSE_FILE="${COMPOSE_FILE:-docker-compose.prod.yml}"
BUNDLE="${BUNDLE:-artifacts/efbundle-linux-x64}"

compose() {
  docker compose -f "$COMPOSE_FILE" "$@"
}

if [ ! -f "$BUNDLE" ]; then
  echo "ERROR: migration bundle not found at $BUNDLE" >&2
  echo "Build it with: dotnet ef migrations bundle --project src/SchoolOS.Infrastructure \\" >&2
  echo "  --startup-project src/SchoolOS.Api -c Release --self-contained -r linux-x64 --output $BUNDLE" >&2
  exit 1
fi

echo "copying bundle into the api container"
compose cp "$BUNDLE" api:/app/efbundle

# `docker cp` keeps the source file mode; a bundle built on Windows (or checked out from an
# archive) arrives without the execute bit, and the API container runs as a non-root user,
# so the bit is restored as root first. The bundle itself still runs as `app`.
compose exec -T -u root api chmod +x /app/efbundle

# The connection string comes from the container's own environment, so the password is
# never repeated on the command line or in shell history. `dotnet ef migrations bundle`
# embeds the design-time connection string (a development one), which is why the bundle
# must always be told the production connection explicitly.
echo "applying migrations"
compose exec -T api sh -c 'exec /app/efbundle --connection "$ConnectionStrings__Default" "${@:-}"' sh "$@"
