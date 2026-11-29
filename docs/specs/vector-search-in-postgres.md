# Spec: vector search in Postgres

## Problem
Each question loads every chunk of the document (embeddings as text), parses them and ranks in C#.
Cost grows with document size.

## Scope
- Store embeddings in a pgvector column with an HNSW cosine index; rank in SQL and return the distance.
- Convert existing embeddings in place (no re-embedding); the migration must be reversible.
- Do not load chunks to check whether a document has embeddings.

## Out of scope
Hybrid search, reranking, chunking changes (separate specs).

## Acceptance criteria
- [x] Measure before and after with the same data and per-phase timing (not end-to-end latency).
- [x] Same top chunks as before for the test policy; all unit tests pass.
- [x] `EXPLAIN (ANALYZE, BUFFERS, SERIALIZE)` before/after in `docs/benchmarks/pgvector-search.md`.
- [x] HNSW recall against exact search measured, not assumed.
- [x] Down migration tested.
