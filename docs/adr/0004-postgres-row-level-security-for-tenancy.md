# 0004: Tenant isolation with Postgres row-level security

**Status:** Accepted, November 2026

## Context

Data was filtered by `UserId` in each controller. One forgotten filter, or one raw SQL query (hybrid
search is raw SQL), would leak another customer's medical documents.

## Decision

An `Organisation` tenant; `OrganisationId` on documents, chunks, claims, chats, ingestion jobs and agent
runs. RLS policies (`ENABLE` + `FORCE`) allow only rows where `OrganisationId` equals the session
setting `app.current_tenant`.

Every connection runs `SET ROLE mediclaim_tenant` before setting the tenant. Postgres superusers always
bypass RLS (the Docker image's user is a superuser), and owners bypass it without `FORCE`; the role
switch is what makes the policies apply. With no tenant set, nothing is visible (default deny).

- .NET: an EF Core connection interceptor (session-level setting; Npgsql resets session state when a
  connection returns to the pool).
- Node: `SET LOCAL` inside a transaction, reset at commit.
- Migrations and the job-queue claim run on a separate owner connection without the interceptor.

## Consequences

- Integration tests (Testcontainers, real Postgres) prove tenant B cannot read, search (including raw
  SQL) or insert into tenant A's data. Removing the role switch makes 5 of the 8 tests fail.
- Tokens must carry `org_id`; tokens issued before this change require signing in again.
- Users and Organisations are not tenant-filtered: sign-in must find the user before a tenant is known.
- Each registration creates its own organisation; inviting users into an organisation is not built.
