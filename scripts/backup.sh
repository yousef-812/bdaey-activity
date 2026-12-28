#!/usr/bin/env bash
# A database backup an operator can restore from: the database itself in the custom
# format, the roles, which the dump does not carry, and the product images.
#
#   PGHOST=... PGUSER=bdaey_backup PGPASSWORD=... PGDATABASE=bdaey \
#     scripts/backup.sh /var/backups/bdaey
#
# The connection comes from the standard libpq variables, so this works against a compose
# service, a managed database, or a local one without changing the script.
#
# Every run writes .backup-status beside the artefacts: when a backup last completed, how
# many runs have failed since, and what the last run carried (complete=full, or
# complete=database-only when the images could not be archived). That file is what tells an
# operator, or a container healthcheck, that backups have stopped working, or have quietly
# stopped carrying everything; a container that fails every night looks exactly like a
# healthy one otherwise.
set -euo pipefail

: "${PGHOST:?PGHOST is required}"
: "${PGUSER:?PGUSER is required}"
: "${PGDATABASE:?PGDATABASE is required}"

directory="${1:-.}"
mkdir -p "$directory"
status_file="$directory/.backup-status"

# How many runs in a row have failed, carried over from the last run.
failures=0
last_success="never"
last_success_epoch=0
if [ -f "$status_file" ]; then
  failures="$(sed -n 's/^consecutive_failures=//p' "$status_file" 2>/dev/null || true)"
  last_success="$(sed -n 's/^last_success=//p' "$status_file" 2>/dev/null || true)"
  last_success_epoch="$(sed -n 's/^last_success_epoch=//p' "$status_file" 2>/dev/null || true)"
  failures="${failures:-0}"
  last_success="${last_success:-never}"
  last_success_epoch="${last_success_epoch:-0}"
fi

write_status() {
  printf 'last_success=%s\nlast_success_epoch=%s\nconsecutive_failures=%s\ncomplete=%s\n' \
    "$1" "$2" "$3" "$4" > "$status_file.part"
  mv "$status_file.part" "$status_file"
}

# A run that fails leaves nothing behind. Every artefact is written under a .part name, and
# retention only runs after a successful backup, so an unfixed stack retrying every few
# minutes would fill the backup volume with full dumps nothing can use. The stamp is this
# run's own, so this can never touch an earlier backup.
discard_parts() {
  # ${name:-}: a refusal can happen before the artefact names are assigned, and set -u
  # would turn that into an unbound-variable exit that hides the real reason.
  rm -f "${database:-}.part" "${roles:-}.part" "${images:-}.part" 2>/dev/null || true
}

# Any exit that is not the successful one at the bottom counts as a failure, so the count
# moves whether the dump was refused, interrupted, or died half way.
on_error() {
  local code=$?
  discard_parts
  write_status "$last_success" "$last_success_epoch" "$((failures + 1))" incomplete || true
  exit "$code"
}
trap on_error ERR

# A refusal is a failure too, and it has its own exit code so an operator can tell a wrong
# role from a full disk. `exit` on its own would skip the trap, so every deliberate stop
# goes through here.
fail_with() {
  local code=$1
  shift
  echo "$*" >&2
  discard_parts
  write_status "$last_success" "$last_success_epoch" "$((failures + 1))" incomplete || true
  exit "$code"
}

# A wrong password, a host that is down and a missing database all fail here first. They used
# to fall through to the bypass check below and come back as "this role cannot see rows",
# which sends an operator to the wrong fix on the night it matters.
if ! probe="$(psql --no-psqlrc --tuples-only --no-align --command 'select 1' 2>&1)"; then
  fail_with 3 "Cannot reach database $PGDATABASE on ${PGHOST:-localhost} as $PGUSER: $probe"
fi

# FORCE row level security applies to the table owner too, so a dump taken as bdaey_owner
# succeeds and silently carries no tenant rows: the backup looks fine and the restore is
# empty. The dumping role must bypass row level security, which is what bdaey_backup is for
# (01-roles.sh creates it, with SELECT and nothing else).
if [ "$(psql --no-psqlrc --tuples-only --no-align --command \
  'select rolsuper or rolbypassrls from pg_roles where rolname = current_user')" != "t" ]; then
  fail_with 4 "Refusing to back up as $PGUSER: this role connected, but cannot see rows under row level security. Connect as bdaey_backup, which 01-roles.sh creates."
fi

# A stamp to the second collided when two runs started in the same second, and the second
# run overwrote the first one's artefacts. A short random suffix keeps them apart.
stamp="$(date -u +%Y%m%dT%H%M%SZ)-$(od -An -N2 -tx1 /dev/urandom | tr -d ' \n')"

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

# The file being the right size proves nothing; being readable proves it is a dump. This is
# the check that fails on the day the volume fills up, rather than on the day the backup is
# needed.
if ! pg_restore --list "$database.part" > /dev/null; then
  fail_with 5 "The dump at $database.part cannot be read back; refusing to call it a backup."
fi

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
  # A wrong mount is a backup that silently leaves every product image behind, so it fails
  # here instead. Two shapes of wrong: the directory is not there at all, or it is there and
  # empty without being a mount. An empty directory that IS the mount is a fresh deployment
  # with no images yet, which is a real state and not a failure; the run says so and carries
  # on, so the first backup of a new shop is not the one that breaks the container.
  if [ ! -d "$storage_dir" ]; then
    fail_with 6 "STORAGE_DIR=$storage_dir does not exist: the volume is not mounted, so this backup would carry no product images."
  fi

  if [ -z "$(ls -A "$storage_dir")" ]; then
    if ! mountpoint -q "$storage_dir" 2>/dev/null; then
      fail_with 6 "STORAGE_DIR=$storage_dir is empty and is not a mount: refusing to write a backup without the product images."
    fi

    echo "STORAGE_DIR=$storage_dir is mounted and empty: this backup carries no product images yet." >&2
  fi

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
  # A dump without the images is not a backup an operator can restore from, so it must not
  # look like one. The failure count stays where it was (this is a misconfiguration, not a
  # run that failed on its own), the status file says what this run actually carries, and
  # the run fails so the container retries and never prunes on a database-only run.
  echo "Neither STORAGE_DIR nor a usable STORAGE_VOLUME is set: this run carries the database only, NOT the product images. Refusing to record it as a complete backup." >&2
  # The database and the roles are finished, so they take their real names and are printed:
  # an operator gets a usable dump, and the status file is telling the truth when it says
  # database-only.
  mv "$database.part" "$database"
  mv "$roles.part" "$roles"
  write_status "$last_success" "$last_success_epoch" "$failures" database-only
  printf '%s\n' "$database"
  printf '%s\n' "$roles"
  exit 7
fi

# The database and the roles are complete now, so they take their real names.
mv "$database.part" "$database"
mv "$roles.part" "$roles"

# Only now is this a backup: the status file says so, and the failure count goes back to
# zero. A reader that finds this file stale knows the last good backup is older than it.
write_status "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$(date -u +%s)" 0 full
trap - ERR

printf '%s\n' "$database"
printf '%s\n' "$roles"
