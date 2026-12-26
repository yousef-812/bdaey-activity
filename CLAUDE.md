# CLAUDE.md — bdaey platform and Bdaey Store

## How to work with me
- Reply in Egyptian Arabic, short and practical. Code, names and commits in English.
- Before writing code: show a short plan and the acceptance test, then wait for my approval.
- One small task per branch. Never push to `main` directly.
- After coding: run the tests and say clearly what was NOT tested.
- Ask before adding a dependency, changing the schema of another module, or deleting anything.

## Product
bdaey builds systems and sells them as subscriptions. First product: Bdaey Store for small clothing shops
(online store, POS and inventory with offline mode, shipping, marketing). Each service is sold separately.

Hosts:
- `bdaey.com` public articles and pricing; client account section
- `admin.bdaey.com` platform admin (owner only for now)
- `store.bdaey.com` product page; `demo.store.bdaey.com` demo, reset daily
- `{client}.store.bdaey.com` or the client's own domain
- Reserved names: `www`, `admin`, `api`, `demo`, `store`, `app`, `mail`, `support`

No self-signup. The owner provisions each client. The platform admin does not log in to client accounts.

## Stack
- Backend: .NET 10, modular monolith
- Database: one shared PostgreSQL, `TenantId` + Row Level Security
- Frontend: Next.js (public sites, storefronts), React + Vite (dashboards, POS), shadcn/ui
- Arabic (RTL) and English; currency EGP only
- Docker on a VPS, Cloudflare R2 + CDN, GitHub Actions with staging

## Layout
```
/apps/api            .NET host
/apps/web            Next.js
/apps/dashboard      Vite (shop admin, POS)
/apps/platform       Vite (bdaey admin)
/apps/agent          server agent
/modules/{Identity,Tenancy,Billing,Usage,Support,Catalog,Inventory,Orders,Pos,Sync,Shipping,Marketing,AgentControl}
/tests
/docs
```
A module never writes to another module's tables. It calls that module's public interface.

## Tenant isolation (never break)
1. Resolve the tenant from the host name and require it to match the token's tenant.
2. If resolution fails for any reason, reject the request. No default tenant, no fallback database.
3. Never trust a tenant id from a request body, query string or client header.
4. Every tenant table has `TenantId`, `ENABLE` and `FORCE ROW LEVEL SECURITY`, and a policy.
5. The app's database user is not the table owner, not a superuser and has no `BYPASSRLS`.
6. Set the tenant per transaction: `select set_config('app.tenant_id', @id, true)`.
7. Cache keys, file paths and background jobs are all scoped by tenant.
8. Every new endpoint gets a test where tenant A tries to read and change tenant B's data and fails.

## Security
- Authorization on every endpoint; anonymous endpoints are listed explicitly and reviewed.
- Platform admin requires 2FA. Passwords are hashed with the ASP.NET Core Identity hasher.
- No secrets in the repo. Keep `.env.example` with empty values only.
- Rate limit login, order creation and public endpoints.
- Business writes run in the request's own transaction, committed before the response is
  sent. TenantDb.InTenantWriteAsync is bookkeeping only (session last_seen_at): it is
  reachable from a GET, where CSRF does not apply, so it never changes what a user owns.
- Reads resolve the tenant and hold nothing: each query runs in its own short READ ONLY
  transaction. List endpoints are paged, with a default and a maximum.
- Audit log for money, stock, permissions, subscriptions and agent commands.

## Money and stock
- Money is `decimal` / `numeric(12,2)`, never float. Prices are calculated on the server.
- Stock changes only through `stock_movements`; balance must equal the sum of movements.
- Selling the last piece must be safe under concurrency (atomic update inside a transaction).
- Online available = stock − reserved − safety reserve (default 1).
- Unconfirmed transfer payments expire after 24 hours and release stock.

## Offline POS
- Local store in IndexedDB; each operation has a client-generated unique id; sync is idempotent.
- Maximum 3 days offline. While a shop is offline, new online orders wait for shop confirmation.
- On conflict the in-shop sale wins; the order is flagged and the shop notifies the buyer.

## Billing
- Monthly or yearly, setup fee, manual InstaPay/wallet confirmation.
- Included quota plus metered overage (orders, storage).
- Overdue: reminder, 7 days grace, then read-only.
- Leaving or 60 days inactive: stop, 30-day recovery, export data by email, delete only after owner approval.

## Agent
- Only predefined commands. Never run free-form shell or compose text sent from the server.
- Destructive commands need confirmation with 2FA and a backup first.

## Done means
Tests pass (isolation, money, stock are mandatory), checked on a phone screen, migrations reviewed,
and I understand what changed.

## Current phase
Phase 1: Tenancy foundation - multi-tenant PostgreSQL with EF Core + Npgsql, row level security, two database users (owner for migrations, app user for requests), tenants/domains/tenant_settings tables, host-based tenant resolution, and per-request tenant context scoping.
