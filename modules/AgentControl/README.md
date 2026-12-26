# AgentControl

Phase 0 placeholder. No code yet.

Rules from CLAUDE.md:
- A module never writes to another module's tables; it calls that module's public interface.
- Every tenant table needs `TenantId`, `ENABLE` and `FORCE ROW LEVEL SECURITY` plus a policy.
- Money is `decimal` / `numeric(12,2)`. Stock moves only through `stock_movements`.

