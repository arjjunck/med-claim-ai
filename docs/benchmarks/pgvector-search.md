# Benchmark: vector search in C# vs pgvector

## Setup

- Local Docker Compose, `pgvector/pgvector:pg17` (pgvector 0.8.7).
- Every `/api/chat/ask` request logs an `Ask timing:` line with four phases: **load** (find the document), **embed** (NVIDIA query embedding), **search** (retrieve the top 5 chunks), **generate** (NVIDIA LLM answer).
- Two documents owned by one local benchmark user:
  - **small**: `Testing/MediClaim_AI_Test_Policy_Document.pdf`, uploaded through the API (4 chunks, real Nemotron embeddings).
  - **large**: a synthetic document with 2,000 chunks and random 2,048-dimension embeddings, inserted with SQL. Stored size per chunk matches real chunks (about 25 kB of embedding text before the change).
- 5 questions x 3 runs per document, after one warm-up request. Medians.
- Before = commit `9eefe66` (embeddings as text, cosine similarity in C#). After = this branch (pgvector `halfvec(2048)`, ranking in Postgres).

## Finding: embeddings are 2,048 dimensions, not 1,024

The project assumed 1,024 dimensions (README, roadmap, the empty `ResizeEmbeddingTo1024` migration). The first attempt at a `vector(1024)` migration failed with `expected 1024 dimensions, not 2048`: every stored Nemotron embedding has 2,048 values. pgvector's HNSW index supports at most 2,000 dimensions on `vector`, so the column uses **`halfvec(2048)`** (16-bit floats, HNSW limit 4,000). This keeps the model's full output, needs no re-embedding, and halves storage.

## Results: app-side time per question (median ms)

| Phase | small before | small after | large before | large after |
|---|---:|---:|---:|---:|
| load | 5.2 | 3.7 | **259.4** | **2.8** |
| search | 2.4 | 3.0 | **109.9** | **12.1** |
| **load + search** | 7.6 | 6.7 | **369.3** | **14.9** |
| embed (NVIDIA) | 196.6 | 197.1 | 180.4 | 156.5 |
| generate (NVIDIA) | 6,488.7 | 6,357.3 | 3,340.2 | 3,486.7 |

On the 2,000-chunk document, the app's own work per question drops from **369 ms to 15 ms (about 25x)**. The small document is unchanged within noise, as expected.

## Database side (2,000-chunk document, `EXPLAIN (ANALYZE, BUFFERS, SERIALIZE)`)

| | Before | After |
|---|---|---|
| Query | `SELECT` all chunks with embeddings | `ORDER BY "Embedding" <=> @q LIMIT 5` |
| Rows sent to the API | 2,000 | 5 |
| Data sent to the API | **54 MB** | **9 kB** |
| Database time | 68.8 ms (mostly serialisation) | 3.7 ms |

The old code also loaded every chunk a second time through `.Include(document => document.Chunks)` in `ChatController.Ask`, only to check whether any embedding existed. That is now an `AnyAsync` query, which is where the `load` improvement comes from.

## HNSW: used or not?

- **Per-document search (what the app does):** the planner chooses a sequential scan with a top-N heapsort, not the HNSW index. With a `DocumentId` filter and about 2,000 rows, scanning is cheaper. Most of the gain above comes from ranking in the database and not sending embeddings back, not from the index.
- **Search across all documents (2,014 rows, index forced on):** 1.7 ms per query with HNSW vs 3.9 ms exact, with **recall@5 of 94.8%** against exact search over 50 random queries. Random vectors are a hard case for approximate search, so real embeddings are expected to do at least as well.
- The index matters once search spans many documents (for example per tenant) or a document gets very large. pgvector 0.8 `hnsw.iterative_scan` handles filtered HNSW queries returning too few rows.

## Not measured

- Retrieval quality changes (needs the evaluation harness).
- Azure Database for PostgreSQL: the `vector` extension must be allow-listed (`azure.extensions`) before this migration runs there.
