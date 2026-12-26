# apps/agent

Phase 0 placeholder. No code yet.

The agent runs on the client machine and talks to the platform.

Rules from `CLAUDE.md`:

- Only predefined commands. Never run free-form shell or compose text sent from the server.
- Destructive commands need confirmation with 2FA and a backup first.
- Commands are scoped by tenant like every other background job.
