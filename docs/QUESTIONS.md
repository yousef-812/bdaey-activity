# Open decisions and assumptions

Where the spec was silent, the most restrictive option was taken and recorded here.
Anything that needs the owner's word is listed as an open question.

## Authorisation

- The owner lifted the per-station approval for the night of 26-27 December 2026, so
  stations 3.2b and 3.3 were implemented unattended under that authorisation. A station
  still merges only through a pull request with green CI: a clean review does not replace
  the tests.

## 3.3 platform admin (station `platform-admin`)

- **`bdaey_platform` is optional in `docker/postgres/init/01-roles.sh`.** The script is
  run by the compose init *and* by the test fixture, and the fixture only passes the owner
  and app passwords. The role is created only when `BDAEY_PLATFORM_PASSWORD` is set, and
  every `CREATE ROLE` becomes idempotent (`DO $$ ... IF NOT EXISTS`), so the script can be
  re-run on an existing volume.
- **`BDAEY_PLATFORM_HOST` is required outside Development**, and startup fails without it.
  In Development it defaults to `admin.localhost`, the same way the tenant seed defaults
  on there. No platform host means no platform: a fallback would be a way in.
- **`BDAEY_SECRETS_KEY` is required outside Development** (32+ bytes) and startup fails
  without it: without the key the TOTP secrets cannot be encrypted, and storing them in
  plaintext is worse than not starting.
- **Platform routes are only routed on the platform host** and tenant routes only on
  tenant hosts; the wrong host is 404, never 403, so a host name cannot be probed for
  existence.
- **The platform session is 8 hours absolute with no sliding renewal.** A shorter life
  would log the owner out mid-provisioning; a longer one would outlive the working day.
- **`mfa_passed` is required by the platform default and fallback policies**, and only the
  TOTP endpoints and logout opt out. A password-only session therefore cannot reach
  anything else, including endpoints added later.
- **The TOTP step is consumed with a single conditional UPDATE** (`last_totp_step IS NULL
  OR last_totp_step < @step`), so the same code cannot be used twice even when two
  requests arrive together, and a TOTP failure counts toward the same lockout as a wrong
  password.
- **Recovery codes are single use and hashed** with the same password hasher; ten of them,
  shown once. A used code is marked with a conditional UPDATE, so two parallel uses cannot
  both succeed.
- **No tenant deletion and no way for a platform admin to open a tenant session** in this
  station. The admin acts on the platform database only; impersonation is not part of the
  product as specified, and adding it silently would be the largest possible escalation.
