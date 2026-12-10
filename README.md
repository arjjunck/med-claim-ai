# MediClaim AI

A medical insurance policy assistant and claim compliance reviewer. Upload a policy PDF and ask questions
with page-cited answers; upload claims and have a tool-calling agent check each one against the policy,
flagging it for a human reviewer with reasons and the policy passages it relied on. The agent never
approves a claim.

Built as a production-style RAG system: hybrid retrieval with reranking in Postgres, an evaluation
harness that gates changes, tenant isolation with row-level security, prompt-injection and PII defences,
background ingestion, tracing, and a NestJS agent service with an MCP server.

> **Live demo (v1.1.0):** https://mediclaim-web.thankfulflower-e7d8ef35.switzerlandnorth.azurecontainerapps.io
> The demo still runs the earlier version; everything below runs locally with Docker Compose. Use sample
> documents only (`Testing/`) and never upload real medical or personal data.

---

## Architecture

```mermaid
flowchart LR
  B[Browser] --> W[Next.js web<br/>App Router]
  W -- /api --> A[ASP.NET Core API<br/>.NET 10]
  W -- /agent --> G[Compliance agent<br/>NestJS + TypeScript]
  G -- POST /api/search --> A
  A --> P[(PostgreSQL 17<br/>pgvector halfvec + HNSW<br/>full-text, RLS)]
  G --> P
  A --> N[NVIDIA NIM<br/>embeddings, rerank, LLM]
  G --> N
  M[MCP client<br/>e.g. Claude Desktop] -- stdio --> G2[MCP server<br/>same tools] --> P
```

**Question answering:** redact PII -> embed the question (query side) -> hybrid search in one SQL query
(vector + full-text, Reciprocal Rank Fusion) -> drop chunks beyond the relevance threshold (abstain if
none remain) -> cross-encoder rerank -> top 5 chunks, tagged as untrusted data -> answer with `[C1]`
citations -> citations validated against the retrieved set -> stored with chunk ids, model, tokens and
trace id. Also available as a server-sent-events stream.

**Ingestion:** content hash (dedupe, versioning) -> extract -> redact PII -> chunk by policy section ->
embed in batches of 32 -> store. Synchronous, or queued in a Postgres-backed job queue for large files.

**Claim review:** the agent calls `get_claim`, `find_related_claims` and `search_policy`, then ends with
`flag_for_review` or `report_no_issues`; Zod validates every call; every call is audited; a human accepts
or overrides.

---

## Results (measured)

Only numbers that were measured are listed; how each was measured is in the linked file.

**Search performance** (2,000-chunk document, app time per question, [details](docs/benchmarks/pgvector-search.md))

| | Before (C# cosine over text) | After (pgvector in SQL) |
|---|---:|---:|
| Load + search | 369 ms | 15 ms |
| Data sent from Postgres | 54 MB | 9 kB |

**Retrieval quality** (evaluation harness, 43 answerable questions, [details](docs/benchmarks/retrieval-quality.md))

| Configuration | recall@1 | recall@3 | MRR |
|---|---:|---:|---:|
| Vector only (v1.1.0 + query fix) | 0.884 | 1.000 | 0.942 |
| Hybrid search (RRF) | 0.837 | 1.000 | 0.919 |
| Section chunking + hybrid | 0.860 | 1.000 | 0.926 |
| Section chunking + hybrid + rerank | 1.000 | 1.000 | 1.000 |

Off-topic questions retrieve no sources in every configuration (relevance threshold,
[calibration](docs/benchmarks/relevance-threshold.md)). The test document is small (3 pages), so 1.000 is
a ceiling, not proof of perfection. LLM-judged answer correctness and faithfulness have not been
published yet: see [evals](evals/README.md) to run them.

**Compliance agent** (each claim reviewed 3 times, 0 errors; results: [30 claims](evals/results/agent-summary.json),
[28 held-out claims](evals/results/agent-summary-holdout.json))

| Metric | 30 claims | 28 held-out | Meaning |
|---|---:|---:|---|
| flag_recall | 1.000 | 1.000 | every run flagged every claim that breaks a policy rule (51/51, 48/48) |
| no_issues_precision | 1.000 | 1.000 | every "no issues" verdict was correct |
| no_issues_recall | 0.974 | 1.000 | clean claims reported as clean (38/39, 36/36 runs) |
| majority_accuracy | 1.000 | 1.000 | per-claim majority vote correct (30/30, 28/28) |
| consistency | 0.967 | 1.000 | claims where all 3 runs agreed (29/30, 28/28) |

The first version over-flagged clean claims (no_issues_recall 0.564 on the 30 claims, 0.583 on the
held-out set): it treated facts the claim data cannot show, such as provider registration, as
violations, and read "above EUR 700" as "EUR 700 or more". The prompt now flags only a concrete issue
tied to a fact in the claim. The held-out set was written and committed before the prompt changed, so
the fix is measured on claims it was not tuned to ([baseline](evals/results/agent-summary-holdout-baseline.json),
[engineering log](docs/engineering-log.md) #17-18). The one remaining miss is a claim at exactly
EUR 700, flagged in 1 of 3 runs.

**Tenant isolation:** integration tests on a real Postgres prove tenant B cannot read, search or write
tenant A's data; removing the protection makes them fail.

---

## Engineering decisions

| ADR | Decision |
|---|---|
| [0001](docs/adr/0001-pgvector-halfvec-over-a-vector-database.md) | pgvector `halfvec(2048)` + HNSW instead of a vector database |
| [0002](docs/adr/0002-hybrid-search-rrf-and-reranking.md) | Hybrid search with RRF, then cross-encoder reranking |
| [0003](docs/adr/0003-nestjs-agent-service-alongside-dotnet.md) | NestJS agent service next to the .NET API |
| [0004](docs/adr/0004-postgres-row-level-security-for-tenancy.md) | Tenant isolation with Postgres row-level security |
| [0005](docs/adr/0005-agent-flags-never-approves.md) | The agent flags or reports no issues; it never approves |
| [0006](docs/adr/0006-postgres-job-queue.md) | Postgres-backed ingestion queue (SQS later) |

Built with Claude Code from [specs](docs/specs/); what went wrong and how it was caught is in the
[engineering log](docs/engineering-log.md).

---

## Production concerns

| Concern | How it is handled |
|---|---|
| Access control | JWT auth; Postgres row-level security per organisation (`SET ROLE` + `app.current_tenant`) |
| Prompt injection | Retrieved text wrapped in tagged blocks, tag look-alikes escaped, system prompt marks it untrusted; the agent has no write tool; injection test PDF in the eval set |
| Sensitive data | Emails, phones, IBANs, cards, PPS numbers and dates of birth redacted before embedding, storage, logging and the LLM; monitoring sends no request bodies |
| Freshness | Content hash dedupe, document versions, delete endpoint that removes chunks and chat history |
| Latency | Ranking in SQL, HNSW, per-phase timing, streaming answers (SSE) |
| Cost | Relevance threshold abstains without calling the LLM; dedupe skips re-embedding; tokens stored per answer; rate limits |
| Observability | OpenTelemetry traces (`rag.retrieve`, `rag.generate` with GenAI conventions, HTTP, SQL), OTLP export (Langfuse, Jaeger...), Sentry |
| Feedback | Thumbs up/down per answer; thumbs-down answers export as draft eval questions |
| Model updates | Embedding model stored per chunk; evaluation gates before switching |
| Ingestion at scale | Job queue with `SKIP LOCKED`, retries with backoff and jitter, batches of 32 |
| Resilience | `IHttpClientFactory` + standard resilience handler (retries, timeouts, circuit breaker) |

---

## Repository

| Path | |
|---|---|
| `backend/` | ASP.NET Core API (.NET 10, EF Core 9, Npgsql, pgvector); `MediClaim.Tests` (unit), `MediClaim.IntegrationTests` (Testcontainers) |
| `services/compliance-agent/` | NestJS agent, OpenAPI at `/agent/docs`, MCP server ([README](services/compliance-agent/README.md)) |
| `frontend/` | Next.js App Router web app, including the claim review screen ([README](frontend/README.md)) |
| `evals/` | RAG and agent evaluation harness ([README](evals/README.md)) |
| `e2e/` | Playwright end-to-end tests |
| `infra/terraform/` | AWS: ECS Fargate, RDS PostgreSQL, S3, SQS, CloudWatch ([README](infra/terraform/README.md)) |
| `docs/` | ADRs, specs, benchmarks, engineering log |

---

## Running with Docker

Requires Docker and an NVIDIA API key from [build.nvidia.com](https://build.nvidia.com).

```bash
cp .env.example .env   # fill in NVIDIA_API_KEY, JWT_KEY and POSTGRES_PASSWORD
docker compose up --build
```

- App: http://localhost:8080
- API: http://localhost:5050 (Swagger in Development)
- Compliance agent: http://localhost:3001/agent/docs

Migrations run when the API starts. Optional settings in `.env` (all off when empty): `SENTRY_DSN`,
`NEXT_PUBLIC_SENTRY_DSN`, `NEXT_PUBLIC_POSTHOG_KEY`, `OTEL_EXPORTER_OTLP_ENDPOINT` and
`OTEL_EXPORTER_OTLP_HEADERS` (for Langfuse: `https://cloud.langfuse.com/api/public/otel` with
`Authorization=Basic <base64 public:secret>`; Langfuse accepts HTTP/protobuf only).

## Tests and evaluations

```bash
cd backend && dotnet test                       # unit + integration (needs Docker for Testcontainers)
cd services/compliance-agent && npm ci && npm test
cd evals && npm ci && npm run eval -- --no-judge   # retrieval; NVIDIA_API_KEY=... npm run eval for the judge
cd evals && npm run eval:agent                     # agent: 30 claims x RUNS
cd e2e && npm ci && npx playwright install chromium && npx playwright test
```

CI (GitHub Actions) runs builds, tests, lint, audits, Docker builds and Terraform validation on every
push; with the `NVIDIA_API_KEY` secret it also runs both evaluations with quality gates and Playwright.

---

## Deployment

- **Oracle Cloud (Always Free):** the whole stack on one Ampere A1 VM with Docker Compose and Caddy
  (automatic HTTPS); `infra/oracle/setup.sh` sets up a fresh Ubuntu VM ([steps](infra/oracle/README.md)).
- **Azure:** v1.1.0 ran on Azure Container Apps and PostgreSQL Flexible Server (Azure for Students);
  `infra/azure/deploy.sh` upgrades such a deployment in place ([steps](infra/azure/README.md)).
- **AWS:** Terraform in `infra/terraform` (validated, not applied); see its README for cost and the
  deploy, record, destroy steps.

---

## Screenshots (v1.1.0)

* Login Page
  <img width="1912" height="944" alt="image" src="https://github.com/user-attachments/assets/6b380068-e96b-43d7-821d-168485c2283e" />

* Dashboard
  <img width="1920" height="946" alt="image" src="https://github.com/user-attachments/assets/512c0c54-3b56-42b0-94e5-67daaff608d1" />

* Document Upload
  <img width="1917" height="948" alt="image" src="https://github.com/user-attachments/assets/41bffc68-7861-46a4-8392-616ba4e8438e" />

* Claim Analysis
  <img width="1917" height="952" alt="image" src="https://github.com/user-attachments/assets/cc1ecd8b-1059-4b99-b942-25d8e9a7f7cc" />

* Chat Interface
  <img width="1918" height="954" alt="image" src="https://github.com/user-attachments/assets/58179908-9225-432b-ab21-f3c1e9da4294" />

---

## Disclaimer

This project is intended for educational, research, and portfolio purposes. It does not replace
professional medical, legal, insurance, or claims review processes. AI-generated answers and agent
findings can be wrong; always check them against the source document. Do not upload real medical,
insurance or personal data to the live demo.

## Author

**Arjun Krishna Krishnakumar** · GitHub: [@arjjunck](https://github.com/arjjunck)

MediClaim AI © 2026
