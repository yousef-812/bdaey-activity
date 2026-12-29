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

- **A receipt is idempotent when the caller says so.** `POST /api/receipts` honours an
  `Idempotency-Key` header: the same key with the same body answers with the receipt it
  already created, marked `replayed` and with 200 rather than 201, and the same key with a
  different body is refused with 409 rather than answered with the first receipt, because
  that would hide a second delivery. A request with no header behaves exactly as it did
  before. The check and the insert are one statement under a unique index, so two retries
  arriving together create one receipt rather than two.
- **The race is settled in the database, not in a test harness.** The unique index is what makes
  two retries create one receipt, including two API replicas racing on the same key. The test
  runs both requests in one process; a two-process race would need a harness of its own, and the
  index does not care which process sends the second one.
- **Keys are honoured indefinitely** (not the owner's decision yet, and deliberately the safe
  side of it). Nothing expires a key. Expiring one means a retry older than the window posts
  the goods twice, so if the receipts table ever grows enough to matter, the window is his to
  choose and the code keeps doing the safe thing until he does.
- **Expired reservations are swept by a command, not by the request path.** `expire-reservations`
  releases every hold whose `expires_at` has passed and whose status is still `held`, and lowers
  the reserved count by that hold's quantity. It runs hourly in the production compose beside
  `expire-orders`. A reservation that was consumed or released is left alone, and the release is
  the same conditional one the API's own release endpoint makes, so two sweeps cannot take the
  same hold off twice.
- **A branch is billed for the months it exists in, whole.** The extra-branch line counts the
  shop's active offline branches beyond the two included, times the price in force, so a shop that
  opens its third branch on the 28th pays the same 100 for that month as one that opened it on the
  1st. That is the simple rule and it is what the invoice says; charging part-months is a decision
  the owner has not been asked for, and if he wants it the line needs a start date to count from.
- **The boundary is `expires_at <= now`**: the moment a hold expires it is over. The order expiry
  job uses `< now` for the same idea, so the two differ by one instant. That is a difference worth
  noticing rather than copying: if the order job is ever touched, the two should agree.
- **Reserved is not on-hand, so a sweep writes no movement.** The movement ledger explains what is
  on the shelf; a hold never put anything on it, and releasing one does not take anything off.


## Readiness probe covers the application database only (not done, by decision)

- **`/ready` does not check the platform database, and that is deliberate.** The probe
  (`apps/api/ReadinessEndpoint.cs`) opens the `App` connection, runs `select 1` and reads
  the latest applied migration as the application role. `/ready` is one of
  `PlatformHost.HostNeutralPaths`, so on the admin host `PlatformMiddleware` passes it
  through without resolving a platform connection: an admin host whose `Platform` connection
  is broken still answers 200. What `/ready` was asked to report is the application database
  and the applied migration, as the role the requests use. A platform-connection probe was
  never part of it, and widening this one would test a connection nothing on that path
  touches.
- **The platform probe is added when the platform screens arrive, or when the admin host is
  monitored**, as a readiness endpoint of its own on the platform host, beside the platform
  UI shell. Until one of those exists there is nothing on the admin host whose health that
  probe would tell an operator about.


## A shop stops module by module, and read_only is set by hand (by decision)

- **Nothing automatic puts a tenant into read_only any more.** The overdue job writes one
  reminder per invoice past its due date and stops there. A shop loses a service on the date
  that service's own grace runs out: the grace is frozen onto the entitlement when the period
  is billed (ten days for the online shop, twenty for the branches, none for the Facebook
  module) and the service gate refuses the service whose date has passed, module by module.
- **read_only is still a real status, and the platform panel still sets it**, to suspend a shop
  by hand. Paying an invoice does not clear it either: money arriving must not quietly undo an
  operator's suspension. What a payment buys is the period, per service.
- **If the owner wants the automatic whole-shop lockout back, it is one job.** The earlier
  version demoted every tenant with an open invoice seven days past its due date; the seven was
  ours, not his, and it stopped a whole shop on a date he never set.
