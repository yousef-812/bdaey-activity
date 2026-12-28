# Restoring from a backup

A backup is three files with the same stamp: the database dump, the roles, and the images.
They are only a restore when all three are in place, in this order.

## 1. Create the roles, with their passwords

    BDAEY_OWNER_PASSWORD=... BDAEY_APP_PASSWORD=... \
    BDAEY_PLATFORM_PASSWORD=... BDAEY_BACKUP_PASSWORD=... \
      bash docker/postgres/init/01-roles.sh

The four passwords are the deployment's secrets: the same values the production compose file
is started with. The roles artefact cannot replace this step. It is written with
`--no-role-passwords`, so a cluster restored from that file alone has every role and no
password on any of them, and nothing can log in.

## 2. Restore the database

    createdb bdaey
    PGHOST=... PGUSER=bdaey_owner PGPASSWORD=... PGDATABASE=bdaey \
      scripts/restore.sh /backups/bdaey-<stamp>.dump

Run it as a superuser, into a database with no tables in it. The script refuses anything
else, and it refuses to start if one of the four roles is missing, because `pg_restore`
would otherwise fail partway through and leave a half-restored database behind.

## 3. Restore the images

    STORAGE_DIR=/var/lib/docker/volumes/bdaey_storage/_data \
      scripts/restore.sh --images /backups/bdaey-images-<stamp>.tar.gz /backups/bdaey-<stamp>.dump

Point `STORAGE_DIR` at the volume the api mounts. Without this the products come back with
no pictures, and the script says so at the end rather than leaving it to be noticed later.

## 4. Start and check

Start the stack and wait for `/ready`. It answers only when the application role can reach
the database and the schema is at the latest migration.

## What the status file tells you

`backup.sh` writes `.backup-status` beside the artefacts on every run:

    last_success=2026-12-28T19:00:00Z
    last_success_epoch=1798484400
    consecutive_failures=0
    complete=full

`complete=database-only` means that run carried no images: the dump and the roles are real
and were handed over with their names, and the product pictures are not in it. A run that
failed outright keeps nothing: its `.part` files are deleted and the count goes up. `consecutive_failures` above zero means that many runs in a row have
failed since the last complete one, and the compose healthcheck marks the container
unhealthy for both of those.
