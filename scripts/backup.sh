#!/usr/bin/env bash
# A database backup an operator can restore from: the database itself in the custom
# format, and the roles, which the dump does not carry.
#
#   PGHOST=... PGUSER=bdaey_owner PGPASSWORD=... PGDATABASE=bdaey \
#     scripts/backup.sh /var/backups/bdaey
#
# The connection comes from the standard libpq variables, so this works against a compose
# service, a managed database, or a local one without changing the script.
set -euo pipefail

: "${PGHOST:?PGHOST is required}"
: "${PGUSER:?PGUSER is required}"
: "${PGDATABASE:?PGDATABASE is required}"

directory="${1:-.}"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
mkdir -p "$directory"

database="$directory/bdaey-$stamp.dump"
roles="$directory/bdaey-roles-$stamp.sql"

# Custom format: compressed, and restorable table by table. Privileges are kept: the
# grants are half of what protects the data, and a dump without them restores a database
# where every role can read everything. Ownership is kept too: a table restored under the
# wrong owner cannot be altered by the role that owns it, so the restore runs as a
# superuser after 01-roles.sh has created the roles.
pg_dump --format=custom --file "$database"

# Roles carry the grants' meaning: a restore into a fresh cluster needs them.
pg_dumpall --roles-only --no-role-passwords --file "$roles"

printf '%s\n' "$database"
printf '%s\n' "$roles"
