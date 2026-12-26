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
