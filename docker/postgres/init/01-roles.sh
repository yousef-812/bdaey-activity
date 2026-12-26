#!/usr/bin/env bash
# Creates the two database roles on first initialization of the data volume.
#
#   bdaey_owner  owns the tables; only used to run migrations
#                (ConnectionStrings:Migrations).
#   bdaey_app    the application user: not a superuser, no BYPASSRLS, no
#                CREATEDB/CREATEROLE, owns nothing
#                (ConnectionStrings:App). Row level security is what isolates
#                tenants, and it only holds because this user cannot bypass it.
#
# Table grants are NOT here: they are part of the EF migration, so they also
# exist on databases that were not created by this script.
# Keep tests/Api.Tests/Tenancy/TenancyFixture.cs in sync with this file.
set -euo pipefail

: "${BADEY_OWNER_PASSWORD:?BADEY_OWNER_PASSWORD is required}"
: "${BADEY_APP_PASSWORD:?BADEY_APP_PASSWORD is required}"

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<SQL
CREATE ROLE bdaey_owner
  LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS NOREPLICATION
  PASSWORD '${BADEY_OWNER_PASSWORD}';

CREATE ROLE bdaey_app
  LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS NOREPLICATION
  PASSWORD '${BADEY_APP_PASSWORD}';

GRANT CREATE, USAGE ON SCHEMA public TO bdaey_owner;
SQL
