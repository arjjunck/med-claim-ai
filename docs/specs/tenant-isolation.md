# Spec: tenant isolation with row-level security

## Problem
Isolation depends on every query remembering `WHERE UserId = ...`. Hybrid search is raw SQL.

## Scope
- Organisation tenant; `OrganisationId` on every tenant-owned table, backfilled for existing data.
- Postgres RLS policies; the tenant comes from the JWT; no tenant means no rows.
- Works for EF queries, raw SQL and the Node service.

## Acceptance criteria
- [x] Integration tests on a real Postgres (Testcontainers): tenant B cannot read, search or insert
      into tenant A's data; without a tenant nothing is visible.
- [x] The tests fail when isolation is broken (checked by removing the role switch: 5 of 8 fail).
- [x] Existing users keep their data after the migration.
- [x] Full evaluation passes with RLS on.
