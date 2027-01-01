# bdaey-activity

Monorepo for the bdaey platform. Phase 0: skeleton, local Docker setup, CI. No features yet.

Rules, product and phases live in [`CLAUDE.md`](./CLAUDE.md).

## Layout

```
/apps/api          .NET 10 host
/apps/web          Next.js (public sites, storefronts)
/apps/dashboard    Vite (shop admin, POS)
/apps/platform     Vite (bdaey admin)
/apps/marketing    Next.js (the apex: what bdaey sells, and the signup form)
/apps/agent        server agent
/modules/{...}     one folder per module, no cross-module table writes
/tests             test projects
/docs              design notes
```

## Prerequisites

- .NET SDK 10
- Node.js 26+
- Docker Desktop with Compose

## Local run

```bash
docker compose up --build
```

| Service | URL |
| --- | --- |
| postgres | localhost:15432 |
| api | http://localhost:18080/health |
| web | http://localhost:18000 |
| dashboard | http://localhost:18001 |
| platform | http://localhost:18002 |
| marketing | http://bdaey.localhost |

Recreating one container - rebuilding `web`, say - leaves the edge holding that container's old
address: every request through the edge then comes back empty while the service still answers on
its own port, so it reads as a broken app rather than a stale upstream. After recreating anything
behind the proxy, restart it: `docker compose restart proxy`.

Host ports default to values **above 15000** on purpose: Windows reserves port
blocks inside its dynamic range (1024-15000), and binding to one fails with
`EACCES`. Override any of them in `.env` (`WEB_PORT`, `API_PORT`, ...).

Every published port is bound to **127.0.0.1 only** — nothing is reachable from
the LAN while developing.

Copy `.env.example` to `.env` and fill it in. Never commit `.env`.

## Authentication (phase 1, Identity module)

`POST /api/auth/login` with `{"email": "...", "password": "..."}` sets the
`__Host-bdaey_session` cookie and returns the user plus a `csrfToken`. Send that
token back in `X-CSRF-Token` on every `POST`, `PUT`, `PATCH` and `DELETE`.
`GET /api/auth/me` returns the same user and the same token; `POST /api/auth/logout`
ends the session.

- Every endpoint needs a session except `/`, `/health`, `/api/tenancy/me` and the
  login endpoint itself.
- The cookie is `Secure`, so **Development runs over HTTPS** as well: use the
  `https` launch profile (`dotnet dev-certs https --trust` once), or put the API
  behind a TLS proxy. Secure is never relaxed, not even locally.
- A session lasts 14 days, absolutely. Five consecutive failed logins lock the
  account for 15 minutes, and login is rate limited to 20 requests per 5 minutes
  per host and client IP.
- The development seed creates one owner per tenant (`owner@acme.localhost`,
  `owner@globex.localhost`, `owner@suspended.localhost`) with the password from
  `BDAEY_SEED_DEV_PASSWORD` (compose default `bdaey_dev_password`). No password and
  no hash is ever committed.

## Production

The production compose file needs these in its env file, and refuses to start without them:

- `POSTGRES_USER`, `POSTGRES_PASSWORD`, `POSTGRES_DB` - the database itself.
- `BDAEY_OWNER_PASSWORD` - the schema owner, used by the migrate, purge and backup-adjacent
  maintenance containers only.
- `BDAEY_APP_PASSWORD` - the role the API runs as.
- `BDAEY_PLATFORM_PASSWORD` - **required**: the migrations grant to `bdaey_platform`, so a
  deployment without it cannot migrate. The platform administration, the billing maintenance
  commands and the price notices all connect as this role.
- `BDAEY_BACKUP_PASSWORD` - the role the daily backup runs as. It is the only role with
  `BYPASSRLS`, because `pg_dump` as the owner sees no tenant rows under FORCE row level
  security.
- `BDAEY_CSRF_KEY` and `BDAEY_SECRETS_KEY` - 32 bytes or more each; the API refuses to start
  without them outside Development.
- `BDAEY_PLATFORM_HOST` - the host the platform administration answers on.
- `BDAEY_KNOWN_PROXIES` - the proxy addresses whose forwarded headers are trusted.

### Backups

The `backup` container dumps the database, the roles and the image volume once a day into
the `backups` volume, then prunes what is older than `BACKUP_KEEP_DAYS`. It prunes **only
after a backup that succeeded**: a failing run keeps every file it already has and retries
every five minutes, because a broken backup that keeps pruning is how a deployment ends up
with no backups at all while the container still looks healthy.

`/backups/.backup-status` is the record of that: when a backup last completed, and how many
runs have failed since. It is what the container's healthcheck reads, so `docker compose ps`
shows a backup that has stopped working instead of an unchanged "running". Read it first
when something looks wrong:

    docker compose -f docker-compose.prod.yml exec backup cat /backups/.backup-status

A restore brings the database back; the images are separate files, so name their archive and
the mount they belong in, or the restore says plainly that they were not restored:

    scripts/restore.sh --images /var/backups/bdaey/bdaey-images-<stamp>.tar.gz /var/backups/bdaey/bdaey-<stamp>.dump

### Scheduled maintenance

The `purge` container runs the maintenance commands on one loop: `expire-orders` every hour,
and `invoice-run`, `purge`, `overdue` and `price-notices` once a day. They are ordinary
commands, so any of them can be run by hand in the same container:

    docker compose -f docker-compose.prod.yml run --rm --entrypoint dotnet purge Bdaey.Api.dll invoice-run

`invoice-run` bills the month before the one it is standing in, and the database holds one
invoice per shop and month. It runs every day rather than only on the first: a first of the
month the container was down for is billed on its next pass, and a second run of a month
issues nothing. `--month 2026-11` bills a named month, which is what an operator needs after
a failure. In development the same loop is available as `docker compose --profile jobs up`.

### Object storage

Product images go to Cloudflare R2 when `STORAGE__R2__ENDPOINT`, `STORAGE__R2__BUCKET`,
`STORAGE__R2__ACCESSKEYID` and `STORAGE__R2__SECRETACCESSKEY` are all set. Without them the
API keeps images on local disk, which is what a development stack uses. The bucket is
`bdaey-images`; the endpoint is the account's `https://<account>.r2.cloudflarestorage.com`.

`STORAGE__R2__PUBLICBASEURL` is deliberately left empty, and empty is the production setting
until a custom domain is attached to the bucket:

- With it empty, `GET /images/{key}` streams the object from R2 through the API. The
  storefront is public and the API is public, so a visitor sees the image, and the bucket
  needs no anonymous read at all.
- With it set, the endpoint answers with a redirect to that base URL instead of streaming.
  That branch stays dormant while the setting is empty.
- Turning on the bucket's Public Development URL (`r2.dev`) is not the answer: Cloudflare
  documents it as a development endpoint, rate limited, and not for production traffic. When
  a domain exists, attach a custom domain to the bucket and put that in
  `STORAGE__R2__PUBLICBASEURL`; until then leave it empty.

The intended host shape, once a domain fronts the bucket:

- the storefront's images: `https://images.store.bdaey.com`
- the Bdaey platform's own images: `https://images.bdaey.com`
- any future activity: `https://images.<activity code>.bdaey.com`

The host names the activity and object keys stay tenant scoped under `t/{tenantId}/...`, so a
single bucket serves several hosts without two tenants or two activities colliding on a key.
`STORAGE__R2__PUBLICBASEURL` stays empty until a host is actually attached to the bucket;
nothing is attached today.

A custom domain on the bucket is not only a bucket setting: `bdaey.com` has to be a zone in the
same Cloudflare account, and its DNS is on Vercel today. Attaching
`images.store.bdaey.com` therefore means moving the zone to Cloudflare at production time. The
two are not in conflict: Vercel keeps serving per-store subdomains from a Cloudflare zone
through a wildcard CNAME, with `_acme-challenge` delegated to `ns1.vercel-dns.com` and
`ns2.vercel-dns.com`.


`docker/postgres/init/01-roles.sh` is an init script, so it runs only against an empty
database volume. An existing volume needs it run by hand, with the same passwords set:

    bash docker/postgres/init/01-roles.sh

That is also how `bdaey_platform` and `bdaey_backup` come to exist on a database that was
created before them.

## Tests

```bash
dotnet test Bdaey.slnx          # API tests
npm --prefix apps/web test      # per app: web, dashboard, platform
```

## CI

`.github/workflows/ci.yml` runs on every push to `main` and on every pull request:

- .NET restore, build, test
- per frontend: `npm ci`, typecheck, test, build
- `docker compose config` and `docker compose build`

Work happens on a branch and lands through a pull request. Never push to `main` directly.
