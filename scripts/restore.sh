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

if [ "$(psql --no-psqlrc --tuples-only --no-align --command 'select rolsuper from pg_roles where rolname = current_user')" != "t" ]; then
  echo "Refusing to restore: ownership is restored too, so this must run as a superuser." >&2
  echo "Connect as postgres (or another superuser) after 01-roles.sh has created the roles." >&2
  exit 4
fi

# Ownership and privileges are both restored: a table whose owner is wrong cannot be
# altered by the role that owns it, and the grants are what puts row level security back.
# That needs a superuser, and the roles from 01-roles.sh must already exist.
pg_restore --exit-on-error --dbname "$PGDATABASE" "$dump"

# The images are not in the dump: they are files in a volume, and backup.sh archives that
# volume beside it. Restore the archive into the same volume the api mounts:
#
#   docker run --rm -v <storage volume>:/data -v <backup dir>:/backup alpine:3 \
#     sh -c 'tar -xzf /backup/bdaey-images-<stamp>.tar.gz -C /data'
echo "Restored $dump into $PGDATABASE."
