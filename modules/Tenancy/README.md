# Tenancy

Phase 0 placeholder. No code yet.

## Tenant status

`tenants.status` is `active` or `suspended` today. An unknown host is a 404;
a known host whose tenant is not `active` is a 403 with no body, refused in
`TenantMiddleware` before the request transaction opens. `read_only` arrives
with subscriptions: it means the tenant is served read-only, not blocked.

Rules from CLAUDE.md:
- A module never writes to another module's tables; it calls that module's public interface.
- Every tenant table needs `TenantId`, `ENABLE` and `FORCE ROW LEVEL SECURITY` plus a policy.
- Money is `decimal` / `numeric(12,2)`. Stock moves only through `stock_movements`.
