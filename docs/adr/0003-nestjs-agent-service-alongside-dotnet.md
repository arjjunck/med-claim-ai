# 0003: Compliance agent as a NestJS service next to the .NET API

**Status:** Accepted, November 2026

## Context

The claim-review agent needed tool calling, schema validation, an MCP server and an OpenAPI contract.
The existing backend is ASP.NET Core and works. Rewriting it was not an option.

## Decision

A separate NestJS + TypeScript service (`services/compliance-agent`) in the same repository and Docker
Compose, sharing the Postgres database:

- It reads claims directly (as the tenant, under row-level security) and searches the policy by calling
  the .NET API's retrieval endpoint (`POST /api/search`) with the user's JWT, so there is one RAG
  implementation.
- It verifies the same JWT (shared HS256 key, issuer, audience).
- The database schema, including the agent's tables, stays in the EF Core migration history: one owner
  of the schema, one migration order.
- Zod schemas define tool inputs and outputs and generate the LLM tool definitions; the official MCP
  TypeScript SDK exposes the same tools.

## Consequences

- Two runtimes to build, test and deploy (CI covers both; Docker images for both).
- A schema change the agent depends on must be made in .NET first.
- The agent service has no ORM: hand-written SQL in a few tools. Acceptable at this size.
