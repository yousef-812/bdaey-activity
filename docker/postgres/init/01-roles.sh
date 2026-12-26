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
# Table grants are not in this script: they are in the EF migration
# (apps/api/Migrations/*_InitialTenancy.cs), so they also apply to databases this
# script never touched. This file only creates the roles.
# Keep tests/Api.Tests/Tenancy/TenancyFixture.cs in sync with this file.
set -euo pipefail

: "${BDAEY_OWNER_PASSWORD:?BDAEY_OWNER_PASSWORD is required}"
: "${BDAEY_APP_PASSWORD:?BDAEY_APP_PASSWORD is required}"

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<SQL
CREATE ROLE bdaey_owner
  LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS NOREPLICATION
  PASSWORD '${BDAEY_OWNER_PASSWORD}';

CREATE ROLE bdaey_app
  LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS NOREPLICATION
  PASSWORD '${BDAEY_APP_PASSWORD}';

GRANT CREATE, USAGE ON schema public TO bdaey_owner;
SQL
