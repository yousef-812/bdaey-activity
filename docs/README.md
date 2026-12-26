# docs

Design notes and decisions for the bdaey platform.

| Doc | Status |
| --- | --- |
| `../CLAUDE.md` | Source of truth for rules and phases |

Phase 0 adds no feature documentation. Product, tenant-isolation, money/stock,
offline POS, billing and agent rules live in `CLAUDE.md`.

## Request pipeline and media

Reads (`GET`, `HEAD`, `OPTIONS`) resolve the tenant from the host and then run each
query in its own short **READ ONLY** transaction (`TenantDb.InTenantAsync`), committed
before the response is written. A read request therefore holds no transaction and no
pooled connection while its body is produced, and a write attempted on that path fails
with `25006` instead of succeeding quietly.

Writes keep exactly what station 3.1 established: one transaction per request, the
response buffered until that transaction commits, so a `2xx` never describes work that
was not stored.

`TenantDb.InTenantWriteAsync` is bookkeeping only (the session's `last_seen_at`), never a
business write. It is reachable from a `GET`, where no CSRF token applies and nothing
commits as a unit with anything else, so a business write has to go through a request
that is authenticated, CSRF checked and committed as one transaction: the write path.

List endpoints are paged, with a default and a maximum, so a tenant's growing data never
decides the size of a response.

Media (product images, uploads, exports) will be served from object storage
(Cloudflare R2 + CDN), not through this pipeline: no image or file bytes travel through
the tenant transaction, and nothing here buffers a body for that purpose.
