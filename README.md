# bdaey-activity

Monorepo for the bdaey platform. Phase 0: skeleton, local Docker setup, CI. No features yet.

Rules, product and phases live in [`CLAUDE.md`](./CLAUDE.md).

## Layout

```
/apps/api          .NET 10 host
/apps/web          Next.js (public sites, storefronts)
/apps/dashboard    Vite (shop admin, POS)
/apps/platform     Vite (bdaey admin)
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
