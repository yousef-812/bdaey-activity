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

# FORCE row level security applies to the table owner too, so a dump taken as bdaey_owner
# succeeds and silently carries no tenant rows: the backup looks fine and the restore is
# empty. The dumping role must bypass row level security, which is what bdaey_backup is for
# (01-roles.sh creates it, with SELECT and nothing else).
if [ "$(psql --no-psqlrc --tuples-only --no-align --command \
  'select rolsuper or rolbypassrls from pg_roles where rolname = current_user')" != "t" ]; then
  echo "Refusing to back up as $PGUSER: this role cannot see rows under row level security." >&2
  echo "Connect as bdaey_backup, which 01-roles.sh creates." >&2
  exit 4
fi

directory="${1:-.}"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
mkdir -p "$directory"

database="$directory/bdaey-$stamp.dump"
roles="$directory/bdaey-roles-$stamp.sql"
images="$directory/bdaey-images-$stamp.tar.gz"
storage_volume="${STORAGE_VOLUME:-}"

# Custom format: compressed, and restorable table by table. Privileges are kept: the
# grants are half of what protects the data, and a dump without them restores a database
# where every role can read everything. Ownership is kept too: a table restored under the
# wrong owner cannot be altered by the role that owns it, so the restore runs as a
# superuser after 01-roles.sh has created the roles.
# Every artefact is written under a .part name and renamed only when it is complete, so a
# run that dies half way leaves nothing that looks like a backup.
pg_dump --format=custom --file "$database.part"

# Roles carry the grants' meaning: a restore into a fresh cluster needs them.
pg_dumpall --roles-only --no-role-passwords --file "$roles.part"

# The product images are files in a named volume, and pg_dump knows nothing about them. A
# restore that brings the database back without them leaves rows pointing at files nobody
# has, so the volume is archived beside the dump when its name is given:
#
#   STORAGE_DIR=/storage scripts/backup.sh /var/backups/bdaey
#   STORAGE_VOLUME=bdaey_storage scripts/backup.sh /var/backups/bdaey   (needs docker)
storage_dir="${STORAGE_DIR:-}"
if [ -n "$storage_dir" ]; then
  tar -czf "$images.part" -C "$storage_dir" .
  mv "$images.part" "$images"
  printf '%s\n' "$images"
elif [ -n "$storage_volume" ] && command -v docker >/dev/null 2>&1; then
  docker run --rm \
    --volume "$storage_volume:/data:ro" \
    --volume "$directory:/backup" \
    alpine:3 tar -czf "/backup/$(basename "$images.part")" -C /data .
  mv "$images.part" "$images"
  printf '%s\n' "$images"
else
  printf '%s\n' "Neither STORAGE_DIR nor a usable STORAGE_VOLUME is set: product images are NOT in this backup." >&2
fi

# The database and the roles are complete now, so they take their real names.
mv "$database.part" "$database"
mv "$roles.part" "$roles"

printf '%s\n' "$database"
printf '%s\n' "$roles"
