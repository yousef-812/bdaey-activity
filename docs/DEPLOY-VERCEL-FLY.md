# Deploying the demo: Vercel in front, Fly for the API, Neon for Postgres

The demo host is `demo.store.bdaey.com`. It is three pieces, because the code needs three:

| Piece | Where | What it is |
| --- | --- | --- |
| `apps/web` | Vercel project, root directory `apps/web` | The storefront. Server-renders each shop from the API and proxies every browser `/api/...` call. |
| `apps/api` + the maintenance loop | One Fly Machine in the app `bdaey-api` | The API and the hourly/daily jobs. Not browser-facing. |
| Postgres 17 | Neon, project `bdaey-demo` | The database. |

This file is the runbook. It is written for the shape above; nothing here is created by a
pull request.

## Why the API is not browser-facing, and what that changed in the code

Vercel's servers can only reach a Fly app over the public internet, so "not browser-facing"
cannot mean "unreachable". It means the API answers only the front end:

- `InternalOnlyMiddleware` refuses every request that does not carry `X-Bdaey-Internal`
  equal to `BDAEY_INTERNAL_TOKEN`, compared in constant time, before routing, the rate
  limiter, the host split or any database work. `/health` and `/ready` are the only
  exceptions, because Fly's checks call them. The token is never logged.
- `apps/web` proxies the browser. `apps/web/app/api/[...path]/route.ts` and
  `app/images/[...key]/route.ts` forward to the API with the token and with
  `X-Bdaey-Tenant-Host` set to the host the browser asked for. The two internal headers are
  set after every incoming header is dropped, so a browser that sends its own has them
  ignored. Session cookies, the request body and the status code pass through.
- The tenant comes from `X-Bdaey-Tenant-Host`, which the API honours only alongside the
  token (`InternalTenantHeader`). The Host header is no longer the tenant's identity: behind
  the proxy it is the API's own address.
- `RequestOrigin` no longer compares the browser's Origin against `Host`. It compares it
  against the tenant's own domains, read from the `domains` table by `TenantMiddleware` for
  the tenant the request resolved to, plus the platform host for a platform request. The
  scheme comes from the Origin itself and must be https outside Development, because the API
  sits behind a TLS-terminating proxy and its own scheme is http. A request with no Origin
  header (a server-side render, curl) is allowed, as before, and the CSRF token is what
  protects those.

What this does not do: it does not let a browser pick a tenant. The tenant header is
worthless without the token, the token is not in any browser bundle, and the Origin check
still refuses a cross-site write.

### Rotating the internal token

The token is shared by exactly two deployments: the Fly app and the Vercel project. Rotate it
when it may have leaked, and accept a short window where shops render as unavailable.

1. Generate one: `openssl rand -base64 48`.
2. `fly secrets set BDAEY_INTERNAL_TOKEN='<new>' --app bdaey-api`. This restarts the Machine;
   the API refuses the old value from that moment.
3. In the Vercel project, change `BDAEY_INTERNAL_TOKEN` and redeploy. Until that finishes,
   every browser call is a 401 and every shop renders as unavailable — that is the cost of
   rotating, not a fault.
4. Nothing else holds it. The browser never sees it: it is only in the two server
   environments.

## Neon

The demo database is its own organization on the Free plan, so the account's paid Launch
organization (and its failing card) is not involved.

- Organization `bdaey-demo`, project `bdaey-demo`, region AWS Europe Central 1 (Frankfurt).
- Postgres 17, matching `postgres:17-alpine` in CI and in `docker-compose.prod.yml`.
- Database `neondb`, project owner role `neondb_owner`.

**Roles.** Neon has no superuser and no container init hook, so run
`deploy/neon/bootstrap-roles.sh` once against the project. It runs the same
`docker/postgres/init/01-roles.sh` the compose stack uses, in two passes, because on Postgres
16+ a role created with SQL gives its creator `ADMIN` but not membership, and
`ALTER DEFAULT PRIVILEGES FOR ROLE bdaey_owner` needs membership. `neondb_owner` inherits
`neon_superuser`, which carries `CREATEROLE` and `BYPASSRLS`, so all four roles exist exactly
as they do on the compose database, `bdaey_backup` included. `FORCE ROW LEVEL SECURITY`
behaves the same: `bdaey_owner` owns the tables and still sees no rows without a policy,
which is why the backup role has `BYPASSRLS` and nothing else.

**Connection strings.** Use the direct host, not the `-pooler` one: the API holds one
transaction per request and the maintenance loop runs multi-statement commands, and
transaction-mode pooling in front of that buys nothing. Every connection string needs
`SSL Mode=Require`; Neon refuses plaintext.

```
ConnectionStrings__App=Host=<host>;Port=5432;Database=neondb;Username=bdaey_app;Password=...;SSL Mode=Require
ConnectionStrings__Platform=Host=<host>;Port=5432;Database=neondb;Username=bdaey_platform;Password=...;SSL Mode=Require
ConnectionStrings__Migrations=Host=<host>;Port=5432;Database=neondb;Username=bdaey_owner;Password=...;SSL Mode=Require
```

**Backups** are Neon's (point-in-time restore and branching), so the `backup` container in
`docker-compose.prod.yml` is not part of this deployment. The `bdaey_backup` role is still
created so the schema is identical to the compose one and `pg_dump` keeps working if anyone
wants a dump.

**Scale to zero, and whether the first request looks broken.** On the Free plan Neon
suspends the compute after 5 minutes idle and reactivates it "within a few hundred
milliseconds" when queried (Neon, *Scale to Zero*, updated 1 Jan 2027). In practice the first
page after a quiet spell is a few hundred milliseconds slower than the rest, not broken: the
API's `/ready` check already tolerates a cold database, and Fly's own health check runs every
60 seconds against `/ready`, which touches the database and keeps the compute awake. If that
ever stops being enough, the cheapest keep-warm is the maintenance loop that is already
running: add a `select 1` before the hourly work instead of waking the database from
somewhere else.

## Fly

One app, one Machine: the API is the only listener and the maintenance loop is a background
child of the same shell, started by the `[processes]` command in `fly.toml`. That keeps it on
the Free plan: $5 of usage a month is covered, and one always-on `shared-cpu-1x` with 512MB is
$3.69/month (Fly pricing page), plus a 1GB volume at $0.15 if R2 is not configured.

Secrets to set (`fly secrets set --app bdaey-api`):

| Name | What it is |
| --- | --- |
| `POSTGRES_USER`, `POSTGRES_DB` | Not secrets, but the maintenance commands read them the same way the compose stack does. |
| `BDAEY_OWNER_PASSWORD` | The schema owner. Migrations and the maintenance loop only; the API never holds it. |
| `BDAEY_APP_PASSWORD` | The role the API serves requests as. |
| `BDAEY_PLATFORM_PASSWORD` | Required: the migrations grant to `bdaey_platform`, so a database without it cannot migrate. |
| `BDAEY_BACKUP_PASSWORD` | Only for creating the role; Neon does the backups. |
| `BDAEY_CSRF_KEY`, `BDAEY_SECRETS_KEY` | 32+ bytes each. The API refuses to start without them outside Development. |
| `BDAEY_INTERNAL_TOKEN` | Shared with the Vercel project. 32+ bytes. |
| `BDAEY_PLATFORM_HOST` | The host the platform administration answers on, e.g. `admin.bdaey.com`. Required at startup. |
| `ConnectionStrings__App`, `ConnectionStrings__Platform`, `ConnectionStrings__Migrations` | As above, with `SSL Mode=Require`. |
| `STORAGE__R2__ENDPOINT`, `STORAGE__R2__BUCKET`, `STORAGE__R2__ACCESSKEYID`, `STORAGE__R2__SECRETACCESSKEY` | Optional. Without them product images live on the volume and a redeploy without the volume loses them. |

`BDAEY_KNOWN_PROXIES` is deliberately not set here: the API trusts forwarded headers only from
a named proxy, and Fly's proxy has no fixed address to name. The consequence is that every
request looks like it comes from the proxy, so the login rate limiter has one bucket per host
rather than one per client. Worth fixing before a real launch, not for a demo.

### The gate has two doors, and that is deliberate

`InternalOnlyMiddleware` lets a request through in exactly two cases:

1. It carries `X-Bdaey-Internal` equal to `BDAEY_INTERNAL_TOKEN`. This is how Fly works, and
   how Vercel reaches the API.
2. It arrives from an address listed in `BDAEY_KNOWN_PROXIES`. This is how the compose stack
   works: nginx on its fixed address serves the browser directly, strips the internal headers
   on the way in, and forwards the browser's `Host`.

Do not "simplify" this into the token alone. The compose stack would then need the token in
its nginx config, which means a secret baked into an image or templated into a config file,
and the fixed proxy address is already a credential of the same strength: only the edge has
it, and it is the same setting that decides whose forwarded headers the API believes. One
door would be tidier and weaker.

Do not "simplify" it the other way either, into the proxy address alone: on Fly there is no
fixed address to name, and with `BDAEY_KNOWN_PROXIES` empty nothing is exempt, so the token is
the only way in. If someone ever sets `BDAEY_KNOWN_PROXIES` on the Fly app to a CIDR, they
have opened the API to every Machine in the organization and should not.

`fly.toml` runs `dotnet Bdaey.Api.dll migrate` as the release command, so the schema moves
before the new release starts. `apps/api/Dockerfile` uses `CMD` rather than `ENTRYPOINT` for
exactly that reason: Fly replaces `CMD` and leaves `ENTRYPOINT` in place.

Deployment is `.github/workflows/deploy-api.yml`: set the repository variable `FLY_APP` (and
`FLY_ORG` if the app is not in the personal organization) and the secret `FLY_API_TOKEN`, and
every push to `main` that touches the API builds on Fly's builder and deploys. Until `FLY_APP`
is set the job is skipped rather than failing.

## Vercel

Project settings:

- Root Directory: `apps/web`. Framework: Next.js (detected). The root `package-lock.json`
  describes the npm workspace, so Vercel installs from the repository root and the shared
  `packages/store-ui` resolves.
- Environment variables, Production and Preview:
  - `API_BASE_URL` = `https://<app>.fly.dev`
  - `BDAEY_INTERNAL_TOKEN` = the same value as the Fly app
- Domains: `demo.store.bdaey.com`.

The storefront's server-side reads go straight to `API_BASE_URL` with the tenant header and
the token (`apps/web/lib/api.ts`); the browser's calls go to `/api/...` and `/images/...` on
the same host and are proxied by the route handlers.

### DNS records this needs

`bdaey.com` is on Vercel's nameservers, so all of these are added in Vercel → Domains →
`bdaey.com` → DNS Records. None of them is added by this pull request.

| Name | Type | Value | Why |
| --- | --- | --- | --- |
| `demo.store` | CNAME | `cname.vercel-dns.com` | Points the demo host at the Vercel project. Replace the existing record, which points at the dead `bdaey-store-api.fly.dev`. |
| `_acme-challenge.demo.store` | CNAME | the value Vercel shows after the domain is added | Certificate for the demo host, only if the domain is verified by DNS challenge. |
| `api.demo.store` | CNAME | `<app>.fly.dev` | Optional. Only if the API should answer on a bdaey host instead of its `.fly.dev` name; the API needs no DNS to work. |

### What in the zone would collide

The zone already holds a pile of earlier attempts at this same shape. None of them uses
`demo.store.*`, so adding the records above does not touch any of them, but these are the
names that point at things that no longer answer, and they will keep looking broken until
someone decides about them:

- `demo.store`, `api.demo.store` and `test.store` all point at `bdaey-store-api.fly.dev`,
  which is not in the Fly organization this repository's token can see and does not answer.
  Repointing `demo.store` fixes the demo host only; `api.demo.store` and `test.store` stay
  dead.
- `api.bdaey.com` points at `bdaey-saas-api.fly.dev`, also outside our Fly organization.
- `demo1`, `demo11`, `demo22` and `demoerp` each have a `<name>` CNAME to
  `cname.vercel-dns.com` and an `api.<name>` CNAME to `bdaey-<name>-erp.fly.dev`, with
  `_acme-challenge` records for both.
- `sahmi-kasban` points at the Fly app `sahmi-kasban`, which is in our organization and is a
  different project.

One trap: a wildcard `*.store.bdaey.com` for future shops does not replace these records.
Explicit records win over a wildcard, so `demo.store`, `test.store` and `api.demo.store` would
keep their own targets until each is changed by hand.

## What this deployment does not include

- The shop admin (`apps/dashboard`) and the platform administration (`apps/platform`) are
  static builds that call `/api/...` on their own host. They are not part of the Vercel
  project, and the API now refuses calls that do not carry the token, so deploying them needs
  the same proxy route handlers `apps/web` has. Until then the platform API is reachable only
  by a caller that holds the token, which is how a tenant gets provisioned.
- The marketing site at the apex (`apps/marketing`) stays where it is.
- `BDAEY_KNOWN_PROXIES` is unset, as described above.
