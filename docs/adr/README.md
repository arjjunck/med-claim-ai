# Architecture decision records

Short records of decisions that shaped the system: the context, the decision, and what it costs.

| # | Decision | Status |
|---|---|---|
| [0001](0001-pgvector-halfvec-over-a-vector-database.md) | pgvector (`halfvec(2048)` + HNSW) instead of a dedicated vector database | Accepted |
| [0002](0002-hybrid-search-rrf-and-reranking.md) | Hybrid search with Reciprocal Rank Fusion, then a cross-encoder reranker | Accepted |
| [0003](0003-nestjs-agent-service-alongside-dotnet.md) | Compliance agent as a NestJS service next to the .NET API | Accepted |
| [0004](0004-postgres-row-level-security-for-tenancy.md) | Tenant isolation with Postgres row-level security | Accepted |
| [0005](0005-agent-flags-never-approves.md) | The agent can flag or report no issues, never approve | Accepted |
| [0006](0006-postgres-job-queue.md) | Postgres-backed job queue for ingestion (SQS later) | Accepted |
