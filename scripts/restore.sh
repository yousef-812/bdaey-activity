#!/usr/bin/env bash
# Restores a backup into a database that must be empty.
#
#   PGHOST=... PGUSER=bdaey_owner PGPASSWORD=... PGDATABASE=bdaey_restored \
#     scripts/restore.sh /var/backups/bdaey/bdaey-20260101T000000Z.dump
#
# It refuses a target that already has tables: a restore on top of live data would either
# fail halfway or merge two databases, and neither is recoverable. Create the database
# first (createdb), then restore into it.
set -euo pipefail

: "${PGHOST:?PGHOST is required}"
: "${PGUSER:?PGUSER is required}"
: "${PGDATABASE:?PGDATABASE is required}"

dump="${1:?usage: restore.sh <dump file>}"

if [ ! -f "$dump" ]; then
  echo "No such dump: $dump" >&2
  exit 2
fi

existing="$(psql --no-psqlrc --tuples-only --no-align --command \
  "select count(*) from information_schema.tables where table_schema not in ('pg_catalog', 'information_schema')")"

if [ "$existing" != "0" ]; then
  echo "Refusing to restore: $PGDATABASE already has $existing table(s)." >&2
  echo "Create an empty database and restore into that." >&2
  exit 3
fi

# Ownership is dropped because the roles may differ; privileges are restored,
# which is what puts row level security and the grants back.
pg_restore --no-owner --exit-on-error --dbname "$PGDATABASE" "$dump"
echo "Restored $dump into $PGDATABASE."
