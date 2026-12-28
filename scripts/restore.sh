#!/usr/bin/env bash
# Restores a backup into a database that must be empty.
#
#   PGHOST=... PGUSER=bdaey_owner PGPASSWORD=... PGDATABASE=bdaey_restored \
#     scripts/restore.sh /var/backups/bdaey/bdaey-20260101T000000Z-ab12.dump
#
#   ... scripts/restore.sh --images /var/backups/bdaey/bdaey-images-20260101T000000Z-ab12.tar.gz <dump>
#
# It refuses a target that already has tables: a restore on top of live data would either
# fail halfway or merge two databases, and neither is recoverable. Create the database
# first (createdb), then restore into it.
#
# The order matters, and this is the whole of it:
#
#   1. create the roles and give them their passwords: run docker/postgres/init/01-roles.sh
#      with BDAEY_OWNER_PASSWORD, BDAEY_APP_PASSWORD, BDAEY_PLATFORM_PASSWORD and
#      BDAEY_BACKUP_PASSWORD from the deployment secrets
#   2. restore the database with this script
#   3. restore the images with --images and STORAGE_DIR
#   4. start the stack and let the api answer /ready
#
# Step 1 is not optional and the roles artefact cannot replace it: it is written with
# --no-role-passwords, so a cluster restored from that file alone has every role and no
# password on any of them, and nothing can log in.
#
# The images are files in a volume, not rows in the dump, so they are restored only when
# their archive is named with --images and STORAGE_DIR points at the mount. Without that,
# the run says so at the end: a restore that quietly leaves the images behind is a shop
# whose products have no pictures.
set -euo pipefail

: "${PGHOST:?PGHOST is required}"
: "${PGUSER:?PGUSER is required}"
: "${PGDATABASE:?PGDATABASE is required}"

images_archive=""
if [ "${1:-}" = "--images" ]; then
  images_archive="${2:?usage: restore.sh [--images <archive>] <dump file>}"
  shift 2
fi

dump="${1:?usage: restore.sh [--images <archive>] <dump file>}"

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

# Every role the dump names must exist before it is restored, or pg_restore fails partway
# through with an owner that does not exist and leaves a half-restored database behind. The
# check names what is missing and the step that creates it, rather than letting an operator
# discover it in the middle of a restore.
# The names come from the roles artefact that sits beside the dump when it is there, so a
# role added to 01-roles.sh later is checked without this script being edited. Without it,
# the four roles 01-roles.sh creates are the list.
roles_file="$(dirname "$dump")/$(basename "$dump" | sed -e 's/^bdaey-/bdaey-roles-/' -e 's/\.dump$/.sql/')"
if [ -f "$roles_file" ]; then
  role_names="$(sed -n 's/^CREATE ROLE \([A-Za-z_][A-Za-z0-9_]*\).*/\1/p' "$roles_file" | sort -u)"
fi
if [ -z "${role_names:-}" ]; then
  role_names="$(printf '%s\n' bdaey_owner bdaey_app bdaey_platform bdaey_backup)"
fi

missing_roles=""
for role_name in $role_names; do
  if [ -z "$(psql --no-psqlrc --tuples-only --no-align --command \
    "select 1 from pg_roles where rolname = '$role_name'")" ]; then
    missing_roles="$missing_roles $role_name"
  fi
done
missing_roles="${missing_roles# }"

if [ -n "$missing_roles" ]; then
  echo "Refusing to restore: these roles do not exist: $missing_roles" >&2
  echo "Create them first, with their passwords from the deployment secrets:" >&2
  echo "  BDAEY_OWNER_PASSWORD=... BDAEY_APP_PASSWORD=... BDAEY_PLATFORM_PASSWORD=... BDAEY_BACKUP_PASSWORD=... bash docker/postgres/init/01-roles.sh" >&2
  echo "The roles artefact in the backup is written without passwords, so it cannot stand in for that step." >&2
  exit 7
fi

# Ownership and privileges are both restored: a table whose owner is wrong cannot be
# altered by the role that owns it, and the grants are what puts row level security back.
# That needs a superuser, and the roles from 01-roles.sh must already exist.
pg_restore --exit-on-error --dbname "$PGDATABASE" "$dump"

# The images, when the operator named their archive and the mount is there. The archive is
# extracted in place, so a wrong STORAGE_DIR writes into the wrong directory: it is checked
# before anything is unpacked.
images_restored="no"
if [ -n "$images_archive" ]; then
  if [ ! -f "$images_archive" ]; then
    echo "No such image archive: $images_archive" >&2
    exit 5
  fi

  storage_dir="${STORAGE_DIR:-}"
  if [ -z "$storage_dir" ] || [ ! -d "$storage_dir" ]; then
    echo "STORAGE_DIR is not set or does not exist: the images in $images_archive were NOT restored." >&2
    exit 6
  fi

  tar -xzf "$images_archive" -C "$storage_dir"
  images_restored="yes"
fi

echo "Restored $dump into $PGDATABASE."
if [ "$images_restored" = "yes" ]; then
  echo "Restored the product images from $images_archive into $STORAGE_DIR."
else
  echo "The product images were NOT restored: the dump carries the database only." >&2
  echo "Run again with --images <archive> and STORAGE_DIR set to the volume the api mounts." >&2
fi
