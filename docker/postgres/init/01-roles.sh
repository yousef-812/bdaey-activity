#!/usr/bin/env bash
# Creates the database roles. Run on first initialization of the data volume, and safe
# to run again on an existing volume: every CREATE is guarded, so re-running it adds
# what is missing and changes nothing else.
#
#   bdaey_owner     owns the tables; only used to run migrations
#                   (ConnectionStrings:Migrations).
#   bdaey_app       the application user: not a superuser, no BYPASSRLS, no
#                   CREATEDB/CREATEROLE, owns nothing (ConnectionStrings:App). Row
#                   level security is what isolates tenants, and it only holds
#                   because this user cannot bypass it.
#   bdaey_platform  the platform administration's user: no superuser, no BYPASSRLS,
#                   no grant on any tenant table except the two it needs, and no
#                   privilege at all on audit_logs' sibling tables it does not own.
#                   Mandatory: the migrations grant to this role and refuse to run
#                   without it, so a database initialised without it cannot be
#                   migrated at all. The development compose file supplies a
#                   documented default (bdaey_platform_dev) for exactly that reason.
#
# Table grants are not in this script: they are in the EF migrations, so they also
# apply to databases this script never touched. This file only creates the roles.
#
# On an existing volume, run it with the same variables the deployment uses:
#   BDAEY_OWNER_PASSWORD=... BDAEY_APP_PASSWORD=... BDAEY_PLATFORM_PASSWORD=... \
#     POSTGRES_USER=... POSTGRES_DB=... bash docker/postgres/init/01-roles.sh
set -euo pipefail

: "${BDAEY_OWNER_PASSWORD:?BDAEY_OWNER_PASSWORD is required}"
: "${BDAEY_APP_PASSWORD:?BDAEY_APP_PASSWORD is required}"

# Required, not optional. Treating it as optional is what produced a dev database that
# could not be migrated: the role is missing, and every migration that grants to it fails.
: "${BDAEY_PLATFORM_PASSWORD:?BDAEY_PLATFORM_PASSWORD is required}"
PLATFORM_PASSWORD="$BDAEY_PLATFORM_PASSWORD"

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<SQL
DO \$\$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_owner') THEN
    CREATE ROLE bdaey_owner
      LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS NOREPLICATION
      PASSWORD '${BDAEY_OWNER_PASSWORD}';
  ELSE
    ALTER ROLE bdaey_owner PASSWORD '${BDAEY_OWNER_PASSWORD}';
  END IF;

  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_app') THEN
    CREATE ROLE bdaey_app
      LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS NOREPLICATION
      PASSWORD '${BDAEY_APP_PASSWORD}';
  ELSE
    ALTER ROLE bdaey_app PASSWORD '${BDAEY_APP_PASSWORD}';
  END IF;
END
\$\$;

GRANT CREATE, USAGE ON schema public TO bdaey_owner;
SQL

if [ -n "$PLATFORM_PASSWORD" ]; then
  psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<SQL
DO \$\$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_platform') THEN
    CREATE ROLE bdaey_platform
      LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS NOREPLICATION
      PASSWORD '${PLATFORM_PASSWORD}';
  ELSE
    ALTER ROLE bdaey_platform PASSWORD '${PLATFORM_PASSWORD}';
  END IF;
END
\$\$;

GRANT USAGE ON schema public TO bdaey_platform;
SQL
fi

if [ -n "${BDAEY_BACKUP_PASSWORD:-}" ]; then
  psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<SQL
DO \$\$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_backup') THEN
    CREATE ROLE bdaey_backup
      LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE BYPASSRLS NOREPLICATION
      PASSWORD '${BDAEY_BACKUP_PASSWORD}';
  ELSE
    ALTER ROLE bdaey_backup PASSWORD '${BDAEY_BACKUP_PASSWORD}';
  END IF;
END
\$\$;

-- FORCE row level security applies to the table owner as well, so the backup role needs to
-- see rows it does not own: BYPASSRLS is the whole reason this role exists, and it is the
-- only role that has it. It gets SELECT and nothing else.
GRANT USAGE ON schema public TO bdaey_backup;
GRANT SELECT ON ALL TABLES IN SCHEMA public TO bdaey_backup;
GRANT SELECT ON ALL SEQUENCES IN SCHEMA public TO bdaey_backup;
ALTER DEFAULT PRIVILEGES FOR ROLE bdaey_owner IN SCHEMA public
  GRANT SELECT ON TABLES TO bdaey_backup;
ALTER DEFAULT PRIVILEGES FOR ROLE bdaey_owner IN SCHEMA public
  GRANT SELECT ON SEQUENCES TO bdaey_backup;
SQL
fi
