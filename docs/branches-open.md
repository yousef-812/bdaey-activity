# Open branches, and what each one is waiting for

Written 27 December 2026, after the defect queue. Every branch below is based on `main` at
`be545c7` (storefront merged), so each one rebases cleanly as long as main has not moved again.

| PR | branch | head | what it fixes | what its tests do not cover |
| -- | ------ | ---- | ------------- | --------------------------- |
| #14 | platform-lock | ca8fc8e | one lock for both steps of the platform sign-in | not recorded here; it predates this note |
| #15 | billing | d83dd0c | price versions, the notices a price change sends, and the two tables that were granted but never created | the reminder job's own schedule; the account page's price display; nothing reads `service_prices` as `bdaey_app`, so the platform-only half is unproven |
| #16 | backup-role | 9a1085b | a backup role with BYPASSRLS, a refusal in `backup.sh` when the role cannot see rows, a CI job that compares row counts, and a daily dump service | where the dumps go off the server (owner's decision, in QUESTIONS.md); the compose `backup` service has never been run |
| #17 | session-touch | 3bffd79 | the `last_seen_at` touch runs in its own transaction, so a failed touch cannot abort the request | a failure before the UPDATE is planned (a connection dying mid-transaction) |
| #18 | reset-link | 504a05a | one live reset link per user, by a row lock and a partial unique index, plus the reset limit as a setting | genuinely concurrent inserts (the two consumes are sequential); a void and reissue inside one millisecond |
| #19 | platform-policy | a7523c5 | the platform CLI uses `PasswordPolicy`, keeping its own higher floor | what the CLI prints on a database failure |
| #20 | dev-seed-egp | 52d7a70 | the development seed writes EGP only, with a guard that keeps it that way | the guard is asserted directly, not by seeding a database and reading the row |
| #21 | platform-role | 9f5b77c | `BDAEY_PLATFORM_PASSWORD` is required, because the migrations grant to that role | the refusal path has no test: there is no shell-level harness, and the live check against the dev container was inconclusive |

## Merge order, and where the conflicts are

- **#15 and #18 both rewrite `AppDbContextModelSnapshot.cs`.** Whichever lands second needs a
  rebase of that file; the migration classes themselves do not collide.
- **#16 and #21 both edit `docker/postgres/init/01-roles.sh`.** #16 appends the backup role at the
  end, #21 edits the header and the platform-password line, so the conflict is small but real.
- **#15, #16, #19 and #20 all append to `docs/QUESTIONS.md`.** Textual, trivial, but it will need
  a look because the sections must not interleave.

A sequence that avoids all of that: #14 first (no overlap with anything), then #15, then #18 with
a snapshot rebase, then #16, then #21 with a roles rebase, then #17, #19 and #20 in any order.
