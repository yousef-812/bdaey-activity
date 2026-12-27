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

### More 3.3 decisions, made while building it

- **The platform grants are guarded on the role existing.** The migration grants to
  `bdaey_platform` only if the role is there, so a database whose operator never set a
  platform password can still migrate. A deployment that does have a platform host fails
  loudly at runtime (permission denied) rather than at migration time; the alternative
  would break every local environment that has no platform role.
- **`POST /api/platform/auth/totp/confirm` completes the session.** The confirming code
  proves possession, so the session is rotated to `mfa_passed = true` there rather than
  making the administrator wait for the next 30-second step. The code is consumed, so it
  cannot then be used to sign in.
- **The recovery codes are generated at confirmation**, shown once in that response. There
  is no "regenerate" endpoint in this station; a lost set is a new enrollment.
- **The lockout is checked before the TOTP code is read**, and a wrong code counts toward
  the same five failures as a wrong password. Without that, the second factor would be the
  cheapest thing to brute-force.
- **A client host must have at least two labels, DNS-legal labels, and may not start with
  a reserved label** (`www`, `admin`, `api`, `demo`, `store`, `app`, `mail`, `support`) or
  equal the platform host. The rules are strict because a host is the tenant's identity.
- **A provisioned owner's temporary password comes from the same generator the tenant
  admin endpoints use** (20 characters, no lookalikes), and `must_change_password` is set,
  so the platform never knows a working password for a tenant account.
- **No tenant deletion, and no way for a platform administrator to open a tenant session**:
  suspension is the offline switch, and impersonation is not in the product.

## 3.4 recovery and session control (station `recovery`)

- **The purge runs with the migrations connection, not the app connection.** The spec
  gives `bdaey_app` no `DELETE` on `password_reset_tokens` (it may only stamp `used_at`),
  so expired tokens cannot be removed by the request role. The daily purge therefore runs
  as the schema owner, the same role that already migrates at startup, and it logs an
  error instead of skipping silently when that connection is not configured. Station 3.6
  moves the owner credential out of the web process, so the purge has to move into the
  one-shot migrate container then; this is written down here so it is not forgotten.
- **A reset link carries its token in the URL fragment.** The fragment never reaches a
  server, so the token is not in the access log, the referrer, or the proxy's records.
  The API returns the link once, to the person who asked for it, and never stores it.
- **One error for every bad token.** Unknown, expired, already used, superseded and
  another tenant's token all answer the same 400 with the same body, so the endpoint
  cannot be used to learn whether a token ever existed.
- **The password rules moved into one place** (`PasswordPolicy`): 10 to 128 characters,
  and never the account's own email address. Every path that sets a password uses it.

### 3.4 grants: one narrow deviation

- **`bdaey_platform` also gets `UPDATE (used_at)` on `password_reset_tokens`.** The spec
  gives the platform `INSERT` only, but "a new token voids older ones" cannot be done by
  insert alone: issuing a link has to stamp the older ones, and `used_at` is the stamp.
  The grant stays on that single column, so the platform still cannot rewrite a token's
  hash, owner or expiry, and it still cannot delete a row.
- **The platform also gets `SELECT` on `password_reset_tokens`**, which the spec did not
  list. It is not optional: the voiding UPDATE has a WHERE clause, and PostgreSQL requires
  SELECT on the columns it reads, so without it the stamp fails with "permission denied
  for table". What the platform can read is a SHA-256 hash it cannot invert, and only for
  a tenant whose context it has already set.
