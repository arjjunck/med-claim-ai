# Benchmark: vector search in C# vs pgvector

## Setup

- Local Docker Compose (`pgvector/pgvector:pg17`, pgvector 0.8.7 available), API built from `main` at `4e217ea` plus per-phase timing logs (`Ask timing:` log line in `ChatController`).
- Two documents owned by one local benchmark user:
  - **small**: `Testing/MediClaim_AI_Test_Policy_Document.pdf`, uploaded through the API (4 chunks, real Nemotron embeddings).
  - **large**: a synthetic document with 2,000 chunks and random 1024-dimension embeddings, inserted with SQL. Random floats print shorter than real ones (about 13 kB of text per chunk vs about 25 kB for real Nemotron embeddings), so this *underestimates* the cost for a real document of that size.
- 5 questions x 3 runs per document, after one warm-up request. Medians below.

## Before: similarity computed in C# over embeddings stored as text

| Phase (median ms) | small (4 chunks) | large (2,000 chunks) |
|---|---:|---:|
| load: document + all chunks (`.Include`) | 5.6 | 153.6 |
| embed: NVIDIA query embedding | 178.1 | 175.5 |
| search: load all chunks again, parse, cosine in C# | 1.9 | 63.9 |
| generate: NVIDIA LLM answer | 4,430.6 | 3,164.3 |

Database side of the search query, 2,000-chunk document (`EXPLAIN (ANALYZE, BUFFERS, SERIALIZE)`):

- Seq Scan, 2,000 rows returned, scan time 0.7 ms
- Serialization 35.9 ms, **28.5 MB** sent to the API per question
- `DocumentChunks` table: 20 MB on disk

### What this shows

- The work MediClaim's own code does per question (load + search) grows from about **7 ms** to about **217 ms** as the document grows from 4 to 2,000 chunks. The LLM call dominates total latency and varies from 2.6 s to 22 s, so end-to-end request time cannot show search changes; per-phase timing is needed.
- Every question reads all chunks **twice**: once through `.Include(document => document.Chunks)` in `ChatController.Ask` and again in `VectorSearchService.SearchAsync`. The `.Include` is the larger of the two costs.
- Finding rows is cheap (0.7 ms). The cost is moving and parsing the text embeddings.

## After

To be filled in after the pgvector change, measured the same way.
