#!/usr/bin/env bash
# Creates the four bdaey roles on a Neon database.
#
# docker/postgres/init/01-roles.sh is written for the postgres container's first-start hook.
# Neon has no such hook, and it has no superuser: you connect as the project's owner role,
# which is a member of neon_superuser (CREATEROLE + BYPASSRLS on projects created after
# August 2023, Postgres 16 and later). The script below runs that same file twice, with the
# one step Neon needs in between.
#
# Why twice: on Postgres 16 and later, a role created with SQL gives its creator the ADMIN
# option but not membership, and `ALTER DEFAULT PRIVILEGES FOR ROLE bdaey_owner` needs
# membership. The first pass creates bdaey_owner, bdaey_app and bdaey_platform; then the
# admin role is made a member of bdaey_owner; then the second pass adds bdaey_backup and its
# default privileges. Both passes are idempotent, so re-running this is safe.
#
# Usage, with the values from the Neon console (Project > Connect) and from wherever the
# deployment keeps its passwords:
#
#   NEON_HOST=ep-xxxx.eu-central-1.aws.neon.tech \
#   NEON_ADMIN_PASSWORD=... \
#   BDAEY_OWNER_PASSWORD=... BDAEY_APP_PASSWORD=... \
#   BDAEY_PLATFORM_PASSWORD=... BDAEY_BACKUP_PASSWORD=... \
#   bash deploy/neon/bootstrap-roles.sh
set -euo pipefail

: "${NEON_HOST:?NEON_HOST is the host from the Neon console, without the postgresql:// prefix}"
: "${NEON_ADMIN_PASSWORD:?NEON_ADMIN_PASSWORD is the password of the Neon project owner role}"
: "${BDAEY_OWNER_PASSWORD:?BDAEY_OWNER_PASSWORD is required}"
: "${BDAEY_APP_PASSWORD:?BDAEY_APP_PASSWORD is required}"
: "${BDAEY_PLATFORM_PASSWORD:?BDAEY_PLATFORM_PASSWORD is required}"
: "${BDAEY_BACKUP_PASSWORD:?BDAEY_BACKUP_PASSWORD is required}"

NEON_DB="${NEON_DB:-neondb}"
NEON_ADMIN="${NEON_ADMIN:-neondb_owner}"

export PGHOST="$NEON_HOST"
export PGPORT="${PGPORT:-5432}"
export PGSSLMODE="${PGSSLMODE:-require}"
export PGPASSWORD="$NEON_ADMIN_PASSWORD"
export POSTGRES_USER="$NEON_ADMIN"
export POSTGRES_DB="$NEON_DB"

echo "Creating bdaey_owner, bdaey_app and bdaey_platform on $NEON_DB at $NEON_HOST"
BDAEY_BACKUP_PASSWORD= bash docker/postgres/init/01-roles.sh

echo "Granting bdaey_owner to $NEON_ADMIN so default privileges can be set for it"
psql -v ON_ERROR_STOP=1 --username "$NEON_ADMIN" --dbname "$NEON_DB" \
  -c "GRANT bdaey_owner TO CURRENT_USER"

echo "Creating bdaey_backup (BYPASSRLS) and its default privileges"
bash docker/postgres/init/01-roles.sh

echo "Roles are in place. Next: the release command runs the migrations."
