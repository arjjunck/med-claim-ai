# 0001: pgvector (`halfvec(2048)` + HNSW) instead of a dedicated vector database

**Status:** Accepted, November 2026

## Context

Embeddings were stored as comma-separated text and every question loaded all chunks of a document
(twice) and ranked them in C#. On a 2,000-chunk document that cost 369 ms of app time and moved 54 MB
from Postgres per question (`docs/benchmarks/pgvector-search.md`).

Options: a dedicated vector database (Pinecone, Qdrant, Weaviate) or pgvector in the existing Postgres.

## Decision

pgvector in the same database. Ranking runs in SQL (`ORDER BY embedding <=> query LIMIT k`) with an
HNSW index (`halfvec_cosine_ops`).

The column is `halfvec(2048)`, not `vector(1024)`: the first migration attempt failed with
`expected 1024 dimensions, not 2048`. The Nemotron model returns 2,048 dimensions (the project had
assumed 1,024), and HNSW on `vector` supports at most 2,000. `halfvec` (16-bit) supports 4,000, keeps the
model's full output, halves storage and needed no re-embedding.

## Consequences

- One database: chunks, tenancy (row-level security, ADR 0004), full-text search (ADR 0002) and
  transactions all apply to vectors too. Nothing to sync, no second service to secure or pay for.
- App time per question on the 2,000-chunk benchmark: 369 ms -> 15 ms; data moved: 54 MB -> 9 kB.
- Per-document queries use a sequential scan, not HNSW (the planner's choice at this size); the index
  pays off for cross-document search. Measured HNSW recall@5 vs exact: 94.8% on random vectors.
- `DocumentChunk.Embedding` is a `Pgvector.HalfVector`, so the Domain project depends on the Pgvector
  package. Accepted to keep EF translation of `CosineDistance` simple; a value converter would hide it.
- A dedicated vector database would be reconsidered at tens of millions of vectors or for features
  pgvector lacks.
