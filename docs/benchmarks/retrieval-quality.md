# Retrieval quality: hybrid search and reranking

Measured with the evaluation harness (`evals/`, retrieval metrics only, `--no-judge`): 43 answerable
questions on `Testing/MediClaim_AI_Test_Policy_Document.pdf` (4 chunks), scored against labelled pages.

| Configuration | recall@1 | recall@3 | MRR | p50 latency |
|---|---:|---:|---:|---:|
| Vector only (before) | 0.884 | 1.000 | 0.942 | 3.7 s |
| Hybrid (vector + full-text, RRF) | 0.837 | 1.000 | 0.919 | 4.5 s |
| Hybrid + rerank | 1.000 | 1.000 | 1.000 | 4.7 s |

Off-topic questions retrieved no sources in all three runs (`offtopic_no_sources` = 1.000).

## What happened

- **Hybrid search alone was worse** (recall@1 0.884 -> 0.837). Full-text search ranks the most keyword-dense
  chunk (pages 1-2, sections 3-6) first even for questions answered on page 3 (q31, q33, q34). With 4 chunks,
  every chunk appears in both candidate lists, and equal-weight RRF lets the weaker ranker overrule the
  stronger one. The evaluation gate failed the run, as intended.
- Recall@3 stayed at 1.000: hybrid search is a candidate generator, good at recall, not a final ordering.
- **A cross-encoder reranker on the candidates fixed the order** (recall@1 1.000, MRR 1.000), at a cost of
  roughly 0.7 s per question for the extra API call.
- RRF weights were not tuned to make hybrid-only look better: with 43 questions that would fit the test set.

## Why keep hybrid search

It costs about 1 ms here and adds exact-term matching (claim numbers, procedure codes, amounts such as
"EUR 700") that embeddings handle poorly. This dataset barely tests that; a larger, code-heavy dataset should.

## Caveats

- 1.000 is a ceiling on an easy dataset (4 chunks), not evidence that reranking is perfect.
- Reranker: `nvidia/nemotron-3.5-rerank-8b`. The previously documented `llama-3.2-nv-rerankqa-1b-v2` /
  `llama-nemotron-rerank-1b-v2` hosted endpoint returns HTTP 410 since August 2026. If reranking fails,
  the pipeline logs a warning and keeps the hybrid order.

## Structure-aware chunking

Upload now splits on numbered section headings (`Chunking:Strategy = sections`) instead of fixed
220-word windows. The test policy becomes 7 chunks instead of 4.

| Configuration (reranking off) | recall@1 | MRR |
|---|---:|---:|
| Fixed windows, hybrid | 0.837 | 0.919 |
| Sections, hybrid | 0.860 | 0.926 |
| Sections, hybrid + rerank | 1.000 | 1.000 |

One more question out of 43 ranks the right page first. A small gain on a 3-page document; the
benefit should grow on long policies where fixed windows cut across many sections. Tables are still
flattened by PDF text extraction, so a table row and its header can only stay together if they are in
the same section.

After the chunking change the largest best-distance for any question rose to 0.87, close to the 0.90
relevance threshold; re-check `docs/benchmarks/relevance-threshold.md` with the full judged eval.
