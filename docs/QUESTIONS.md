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

- **One failure budget and one lock cover both sign-in steps.** A wrong password and a
  wrong code count toward the same five failures, and the lock is checked before either
  step reads its input, so alternating between them cannot buy extra attempts. The step is
  consumed by a conditional UPDATE on the admin row, so two requests that arrive together
  queue on that row and recheck the lock and the count instead of both proceeding.
- **A fifth failure on the password step still grants a session and sets the lock**, so
  the code step is then refused until the lock expires. This fails closed and is
  deliberate: the alternative is to refuse a correct password because of earlier wrong
  codes, which locks out the person being attacked. A password-only session reaches
  nothing beyond the second-factor endpoints, so the cost of that edge is a wait.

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

## CATALOG part 1

### Decisions taken where the spec left a choice

- **`catalog:manage` is the owner's alone.** The spec names the permission and the roles
  for `catalog:read` (all) and `catalog:cost` (owner), and leaves manage open. A price is
  the shop's money, so manage sits with the owner, and a cashier reads the catalog and
  changes nothing. The role matrix in the tests pins this down.
- **A category is deactivated, never deleted.** The DELETE grant list is options, links
  and images, so `categories` has no DELETE. A category that is no longer offered sets
  `is_active = false`, which is also what a product pointing at it needs in order to keep
  a readable name. The same reasoning covers products (archived) and variants and costs
  (updated in place).
- **A variant's cost lives in `variant_costs` and is read only when the caller holds
  `catalog:cost`.** No read that builds a product list touches the table at all, and the
  serializer omits nulls, so a cashier's product has no `cost` key rather than a null one.
  A caller without the permission who sends a cost is refused, not silently ignored.
- **Options and variants are replaced as a whole when a PATCH sends them.** A PATCH that
  sends only a name leaves them alone; a PATCH that sends `options` or `variants` replaces
  both, because a variant's meaning is its combination of values and half a replacement is
  not a state the shop can sell from. The product's `version` guards either shape.
- **The version also moves when an image is added or removed, and when a variant changes.**
  Two people editing different parts of one product still collide, which is what a version
  on the product is for.
- **The import is an upsert.** A product is found by its slug and a variant by its SKU, so
  importing the same file twice updates instead of duplicating. A SKU that already belongs
  to another product is a row error, not a move.
- **The import's `cost` column needs `catalog:cost`.** A file that carries costs imported
  by someone without it is refused whole rather than imported with the costs dropped: a
  silently missing cost is worse than a refused file.
- **Image dimensions come from the file headers** (PNG IHDR, JPEG SOF, WebP VP8/VP8L/VP8X)
  rather than from decoding the image. That keeps the build free of an image library, which
  is what "no new dependencies" requires, and the numbers are what the storefront needs for
  a layout. The bytes are still validated as a real image before anything is stored.
- **An unreadable cursor starts from the top.** `GET /api/products?cursor=` with a value
  this build did not issue is treated as no cursor. The alternative - a 400 - is stricter,
  and is the change to make if a client ever pages with a cursor from another version.
- **Images are served by key, without a session or a tenant.** `GET /images/{key}` is the
  one path outside the tenant pipeline: the key is the address, it is server generated, and
  it is validated against the exact shape the catalog writes before it becomes a path. The
  development implementation is local disk; production binds an object store to the same
  `IObjectStorage` interface. If a shop ever needs private images, this is the endpoint to
  put behind a session and a tenant check.

### One known gap

- **An image object can be orphaned, a row cannot dangle.** The row is inserted first and
  the bytes written after it, both inside the request's transaction. If the write throws,
  the transaction rolls back and neither exists; if the commit fails after a successful
  write, the object stays on disk with no row. That is the harmless direction - a stray
  object costs storage and is never served, because nothing points at it - and it is
  written here rather than hidden. A periodic sweep of the storage root against
  `product_images` is the fix when billing starts to care.

## CATALOG part 2 (branches and inventory)

### Decisions taken where the spec left a choice

- **`inventory:manage` and `inventory:adjust` are the owner's alone.** The spec names
  `inventory.read` for all roles and leaves the other two open. Branches, receipts,
  transfers, counts and reservations are manage; writing stock off by hand is adjust,
  separate from manage for the same reason cost is separate from the catalog: it changes
  the books without a document behind it. The role matrix in the tests pins this down.
- **Reservations have their own endpoints** (`POST /api/stock/reservations`, and consume
  and release under it) although the spec's endpoint list did not name them. The outbound
  rules it does state - a conditional take, and reserved never passing what was available -
  need a surface to be enforced and tested on, and the POS station will call the same
  service methods. They sit behind `inventory:manage` until then.
- **`InventoryService` is the only writer of `stock`,** and every change writes the balance
  and its movement in one transaction. `stock_movements` has SELECT and INSERT for the app
  role and nothing else, so the ledger cannot be edited to agree with a wrong balance.
- **`on_hand` may go negative; `reserved` may not.** A count can find fewer units than the
  system believed, and an offline sale can take the shelf below zero before anyone records
  it. `reserved` is what must never be double-sold, so the column carries a check and the
  updates are conditional.
- **A count applies by the difference, not by the number.** Each scan records `counted` and
  `on_hand_at_scan`; applying adjusts by `counted - on_hand_at_scan`. A sale between the
  scan and the apply therefore stays a sale instead of being quietly undone.
- **Only a draft transfer can be cancelled.** Once it is sent the goods have physically
  left one branch; cancelling would be a claim about a shelf nobody has counted.
- **Running out of stock is a 409, not a 400.** The request was well formed and the answer
  is that the shop does not have it; a client should not retry a 400, and it should not
  retry a 409 without new information either.
- **A branch is deactivated, never deleted** - there is no DELETE grant - and a receipt, a
  transfer line or a count line is immutable once written. Only the document's status and a
  count line's scan move.
- **The platform role gets SELECT and INSERT on `branches`.** Tenant provisioning creates
  the shop's first branch ("Main", the online one) in the same transaction as the tenant,
  and nothing else on that table. The migration backfills the same row for tenants that
  already existed when it ran.

### Known gaps

- **A repeated receipt POST is a new receipt.** There is no idempotency key on receipts
  yet, so a client that retries a receive after a timeout records the goods twice. The
  count apply and the transfer transitions are safe from that, because each moves a status
  conditionally; a receipt is a create. An `Idempotency-Key` header stored per tenant is the
  fix when the receiving UI ships.
- **Expired reservations are not swept.** `expires_at` is recorded and honoured by nothing
  yet: a hold that expires stays counted as reserved until it is released or consumed. The
  expiry job belongs with the POS station, where the timeout has a meaning.
### Billing: prices, versions and notices

- **A price is a row per service per month, not a column.** `services` no longer carries a
  price at all; `service_prices` holds the monthly and yearly figure, the month it takes
  effect, who set it and when. The price in force on a date is the newest version whose month
  has started, so an invoice can be priced from the version that was in force when its period
  started and never changes afterwards.
- **An effective month in the past is refused**, and so is a second version for the same
  service and month. Both are 400/409 rather than an update: a price change that reached
  backwards would rewrite what a shop was already told, and a silent replace would let two
  administrators overwrite each other.
- **The notice is part of the change.** Creating a future version writes one notice per active
  tenant in the same transaction, and the reminder job writes one more exactly a month before
  the effective month. The unique index on (tenant, kind, version) is what makes a second run
  a no-op, so the reminder cannot go out twice.
- **Notices are rows, not a broadcast.** Each one belongs to a tenant and carries a channel
  column that is `in_app` today; an email channel is another value and another sender, not a
  change to the rule. The tenant reads them at `/api/account/notifications` and the platform
  sees the delivery state at `/api/platform/notifications`.
- **Only a platform administrator can set a price.** The platform has one role today - the
  administrator created by `platform create-admin` - so "the owner" and "a platform
  administrator" are the same set for now; when platform roles arrive, this is the endpoint
  that needs the narrower check.

- **`notifications` is platform-owned and the application role has no privilege on it.**
  This corrects an earlier decision on this branch, which granted `bdaey_app` `SELECT` and a
  column-level `UPDATE (read_at)`. With that grant the application role could read every
  shop's notices, and the filter in the account endpoint was the only thing between one shop
  and another. The grant is gone. The platform connection, which only the platform host and
  the maintenance commands hold, reads and writes the table, and the account store filters on
  the tenant in the session - never on a request parameter or a body - before anything is
  returned. Two tests carry it: `One_Shops_Notice_List_Is_Not_Another_Shops`, including a
  shop whose only notice in the table belongs to somebody else and which gets an empty list,
  and `The_Application_Role_Has_No_Privilege_On_Notices_At_All`, which expects `42501` on
  both a select and an update. Real row level security here would need a second platform
  connection that sets a context a policy can read, which is a bigger change than this
  station.
- **A price can start in the current month only when it is the service's first.** The month
  we are in has already been invoiced at whatever price was in force when it started, so a
  change takes effect next month or later, and the current month is refused with `past_month`
  once any version is in force at or before it.
- **A cycle nobody sells is refused rather than billed monthly**, and a priced invoice of zero
  or less is refused: a zero invoice would close a period for free.
- **The profit split floors at zero.** One third to charity and two thirds to the owner and
  development, the owner's share rounded down and charity taking the remainder so the two add
  back to the whole. A month that made nothing splits into nothing, because a share of a loss
  would be a claim on money that was never made. Recorded rather than hidden: a year is the
  sum of its months only to the cent, and a loss month contributes zero rather than a debt
  against the next one.
- **An invoice is paid when the payments against it add up to its total**, not when the last
  payment does, so a shop can settle in two transfers. **Paying it reopens the shop only when
  nothing else of its is overdue**, with the same grace arithmetic the overdue job demotes
  with, so settling one invoice cannot reopen a shop another unpaid one has closed.
- **The overdue job and the price-notice job are maintenance commands**, `overdue` and
  `price-notices`, run daily by the production compose beside the purge, and tested under
  Production the way the purge is.

## Backups

- **A backup must run as `bdaey_backup`, not as the schema owner.** FORCE row level security
  applies to the owner too, so `pg_dump` as `bdaey_owner` fails outright on the first tenant
  table ("query would be affected by row-level security policy"), and a role that could read
  the tables but not bypass the policy would produce a dump with no tenant rows in it.
  `bdaey_backup` is the only role with `BYPASSRLS`, it has `SELECT` on tables and sequences and
  nothing else, and `scripts/backup.sh` refuses to run as anything that cannot bypass the
  policy. Proven live on the dev stack: the owner dump errors, the `bdaey_backup` dump
  restores into a scratch database with the same row counts (3 tenants, 2 tenant_settings).
- **Open question for the owner: where do the dumps go off this server?** The `backup` service
  in `docker-compose.prod.yml` takes a daily dump and keeps `BACKUP_KEEP_DAYS` of them (14 by
  default) on a volume on the same machine. That survives a bad migration and a fat-fingered
  delete, and it does not survive losing the server, which is what "off-server" means. The
  options are Cloudflare R2 (named in CLAUDE.md, but it needs an account and credentials we do
  not have), a bucket elsewhere, or Google Drive under his account. Until he chooses, nothing
  leaves the machine, and no upload code has been written against a destination nobody picked.
  Whatever the destination, the dumps should be encrypted before they leave: they carry every
  shop's rows and the roles' grants, so an unencrypted copy in a bucket is a copy that
  anyone who can read that bucket can restore.

## Session bookkeeping and the connection pool

- **The session touch runs in a transaction of its own** (`TenantDb.InTenantWriteOfItsOwnAsync`),
  so a touch that loses a race or times out cannot leave the request's transaction aborted,
  which is what used to turn the business write behind it into a 500.
- **`TenantMiddleware` runs before authentication and has already opened the request's
  connection and begun its transaction**, so anything in the authentication path that needs a
  transaction of its own would need a second connection. The session touch therefore runs in a
  savepoint on the request's transaction: a failed touch rolls back to the savepoint, the
  request's transaction stays usable, and no second connection is taken. This was a real
  defect before the savepoint, and a silent one - with the application pool held to one
  connection the touch waited the full pool timeout and was swallowed by its own catch, so
  `last_seen_at` simply stopped moving while every request still answered normally. The
  pool-of-one test in `SessionTouchTests` is what exposed it. The own-transaction path is kept
  only for a caller with no request transaction.
