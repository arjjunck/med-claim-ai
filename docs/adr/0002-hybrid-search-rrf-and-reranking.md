# 0002: Hybrid search with Reciprocal Rank Fusion, then a cross-encoder reranker

**Status:** Accepted, November 2026

## Context

Embeddings match meaning but are weak on exact terms (claim numbers, procedure codes, amounts). The
previous keyword fallback counted substrings with no ranking quality.

## Decision

1. Retrieve candidates two ways in one SQL query: vector (cosine) and Postgres full-text search
   (generated `tsvector`, GIN index, OR-ed terms ranked by `ts_rank_cd`).
2. Fuse the two rankings with Reciprocal Rank Fusion: `score = sum 1 / (60 + rank)`. RRF needs no
   score normalisation between cosine distances and text ranks.
3. Drop candidates beyond the relevance threshold, then rerank the rest with a cross-encoder
   (`nvidia/nemotron-3.5-rerank-8b`) and keep the top 5.

## Consequences

Measured with the evaluation harness (`docs/benchmarks/retrieval-quality.md`):

| | recall@1 | MRR |
|---|---:|---:|
| Vector only | 0.884 | 0.942 |
| Hybrid (RRF) only | 0.837 | 0.919 |
| Hybrid + rerank | 1.000 | 1.000 |

- Hybrid alone was worse on this small document (keyword-dense chunks were promoted); the eval gate
  rejected it. RRF weights were not tuned to the 43-question test set to avoid overfitting. Hybrid stays
  as a candidate generator for exact-term matches, which this dataset barely tests.
- The reranker adds about 0.7 s per question and an external dependency. If it fails, the pipeline
  logs a warning and keeps the RRF order. The previously documented reranker endpoint was retired
  (HTTP 410), which is why model and URL are configuration.
