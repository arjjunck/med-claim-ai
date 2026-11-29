# Compliance agent (NestJS + TypeScript)

A second service next to the .NET API. It reviews one claim at a time against the uploaded policy with
a tool-calling LLM and ends with exactly one of two verdicts: **flagged** for a human reviewer, or
**no_issues**. It cannot approve a claim.

```
client ──JWT──> compliance-agent (NestJS, :3001)
                  ├─ get_claim / find_related_claims ──> Postgres (same DB, row-level security as the tenant)
                  ├─ search_policy ──JWT──> .NET API POST /api/search (hybrid search + rerank)
                  └─ LLM (NVIDIA, OpenAI-compatible tool calling)
```

## Tools

| Tool | Does | Terminal |
|---|---|---|
| `get_claim` | Claim number, patient reference, procedure, amount, date, provider, description | |
| `find_related_claims` | Same claim number (duplicates), same patient + procedure (repeated claims) | |
| `search_policy` | Policy passages from the .NET RAG pipeline, labelled P1, P2... for citation | |
| `flag_for_review` | Ends the review: reason codes + explanations + citations | flagged |
| `report_no_issues` | Ends the review: summary + citations (not an approval) | no_issues |

## Guardrails

- **Fixed allow-list.** Only the five tools above exist; an invented tool name is rejected, audited and
  reported back to the model. None of them can approve or pay.
- **Zod on every input and output.** Model arguments are untrusted; invalid ones never reach the tool.
  The LLM's tool definitions are generated from the same schemas (`z.toJSONSchema`).
- **Grounded citations.** A terminal tool may only cite passages `search_policy` returned in this run.
- **Step limit** (`AGENT_MAX_STEPS`, default 8). **Fails closed**: if the model never decides, the claim
  is flagged for a human (`failSafe: true`), never passed.
- **Fixed scope.** The policy document is set per review; the model cannot search another one. Every
  query runs as the tenant (`SET LOCAL ROLE mediclaim_tenant` + `app.current_tenant`), so RLS applies.
- **Database constraint.** `AgentRuns.Verdict` is limited to `flagged | no_issues` by a check
  constraint, so "approved" cannot be stored even by a buggy or compromised service.
- **Audit trail.** Every tool call (input, output or error, duration) goes to `AgentToolCalls`; every
  review to `AgentRuns`, including the human reviewer's `accepted | overridden` decision.

Unit tests (`npm test`) drive the loop with a scripted fake LLM: an invented tool, invalid arguments,
unknown citations and a model that never decides.

## HTTP API (OpenAPI at `/agent/docs`, JSON at `/agent/openapi.json`)

| Method | Path | |
|---|---|---|
| POST | `/agent/claims/{claimId}/review` | body `{ "policyDocumentId": "..." }` |
| GET | `/agent/runs?claimId=` | runs, newest first |
| GET | `/agent/runs/{runId}` | one run with its tool-call audit trail |
| POST | `/agent/runs/{runId}/decision` | `{ "decision": "accepted" \| "overridden", "note": "..." }` |

Authenticate with the JWT from the .NET API (`POST /api/auth/login`).

## MCP server

The same tools over the Model Context Protocol (official TypeScript SDK, stdio), plus `review_claim`
which runs the whole agent. Example Claude Desktop configuration (`claude_desktop_config.json`):

```json
{
  "mcpServers": {
    "mediclaim-compliance": {
      "command": "node",
      "args": ["/path/to/med-claim-ai/services/compliance-agent/dist/mcp/server.js"],
      "env": {
        "DATABASE_URL": "postgres://mediclaim:<password>@localhost:5432/mediclaim_ai",
        "MEDICLAIM_API_URL": "http://localhost:5050",
        "JWT_KEY": "<same key as the API>",
        "NVIDIA_API_KEY": "<key>",
        "MEDICLAIM_TOKEN": "<JWT from POST /api/auth/login>"
      }
    }
  }
}
```

The Docker Compose database is not published on the host; for a local MCP client add
`ports: ["5432:5432"]` to the `db` service. The server acts as the user in `MEDICLAIM_TOKEN`.

## Configuration

| Variable | Default | |
|---|---|---|
| `DATABASE_URL` | (PG* variables) | Postgres connection |
| `JWT_KEY`, `JWT_ISSUER`, `JWT_AUDIENCE` | -, MediClaimAI, MediClaimAIUsers | Must match the API |
| `MEDICLAIM_API_URL` | http://localhost:5050 | For `search_policy` |
| `NVIDIA_API_KEY` | - | |
| `AGENT_MODEL` | nvidia/nemotron-3.5-lightning-30b-a3b | Must support tool calling |
| `AGENT_MAX_STEPS` | 8 | |

## Run

```bash
docker compose up -d --build db api agent    # from the repo root
npm ci && npm test                           # unit tests
cd ../../evals && npm run eval:agent         # 30 labelled claims x 5 runs
```
