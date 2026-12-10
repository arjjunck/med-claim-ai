# Engineering log: what went wrong while building with an AI coding agent

This project was extended with Claude Code. The list below is what the agent got wrong or nearly got
wrong, and the check that caught it. The pattern: plausible code that compiles and often "works", with
the error only visible to a measurement, a real-data migration, or a test designed to fail.

| # | What happened | How it was caught | Fix |
|---|---|---|---|
| 1 | Questions were embedded with `input_type = "passage"` instead of `"query"` (asymmetric model). No error, just worse retrieval. | Code review against the embedding model's documented behaviour | `EmbeddingInputType` enum, required parameter (`f49e5c9`) |
| 2 | The project assumed 1,024-dimension embeddings; the model returns 2,048. An earlier "resize" migration was empty because EF saw the column as a string. | Running the new migration on real data: `expected 1024 dimensions, not 2048`; the migration rolled back | `halfvec(2048)` (HNSW on `vector` stops at 2,000) |
| 3 | EF generated `ALTER COLUMN ... TYPE vector` for a text column holding data, which Postgres rejects. | Reading the generated migration before running it | Hand-written `USING` conversion; Down path tested in a rolled-back transaction |
| 4 | End-to-end latency was proposed as the before/after metric; it varied 3.9 s to 26 s because of the LLM. | Running it | Per-phase timing in the API log |
| 5 | EF's "Executed DbCommand (5 ms)" looked fast for a 2,000-chunk query; it stops timing at the first row. | `EXPLAIN (ANALYZE, SERIALIZE)`: 54 MB serialised per question | Benchmarked with SERIALIZE |
| 6 | Not in the original review: `ChatController` loaded every chunk via `.Include` just to check one exists. | Per-phase timing showed `load` costing more than `search` | `AnyAsync` instead of loading |
| 7 | An HNSW recall check reported 100%: both "approximate" and "exact" runs had used a sequential scan. | Reading the query plans | Forced the index for the approximate side: 94.8% |
| 8 | Hybrid search (RRF) made recall@1 worse (0.884 -> 0.837). | The evaluation gate failed the run | Kept hybrid as candidate generation; added reranking (1.000); did not tune RRF to the test set |
| 9 | The documented reranker endpoint had been retired (HTTP 410). | Checking the provider's current docs before writing the client | Configurable model/URL; failure keeps the RRF order |
| 10 | A prompt-injection escape (`</document_chunk>`) was "neutralised" to `< /document_chunk>`, still readable as a tag; the unit test was also wrong. | A failing test, then questioning what the model would actually see | Escape as `&lt;`; test checks no tag-like text remains |
| 11 | RLS policies alone do nothing for the Docker Postgres user (superuser). | Mutation test: removing `SET ROLE` must break the isolation tests (5 of 8 failed) | `SET ROLE mediclaim_tenant` on every connection |
| 12 | A phone-number regex missed numbers at the end of a sentence. | Unit test with a sentence-final number | Lookahead allows a trailing full stop |
| 13 | A generated migration added NOT NULL `uuid[]` columns with no default; it would fail on existing rows. | Reading the migration | `DEFAULT '{}'` |
| 14 | `EF Relational` reached dependent projects as 9.0.1 while Infrastructure was compiled against 9.0.4 (only a warning until a new project referenced it). | New integration test project failed to compile (CS1705) | Direct package reference |
| 15 | An e2e test treated the selected-file preview as "upload finished". | Test failure screenshot: chat had no document | Wait for the server's confirmation message |
| 16 | Rebuilding one container with Compose restarted its dependencies mid-evaluation, contaminating the run. | Error count in the eval log | `--no-deps`; reran the evaluation from scratch |
| 17 | When NVIDIA kept rate limiting past the agent's six retries, the agent answered a generic 500 (and reported it to Sentry as a bug); 11% of an eval run errored and the run was invalid. | The eval's invalid-run guard (more than 5% errors), then the agent log: every error was `LLM HTTP 429 after 6 attempts` | `LlmRateLimitError` -> 503 + Retry-After, not sent to Sentry; the eval waits and retries on 503 and counts the retries (`f2816e4`) |
| 18 | The agent over-flags clean claims: only 22 of 39 clean-claim runs reported no issues, although no bad claim was missed. | Agent eval, then the audit trail of the flagged runs: "provider registration could not be verified" (the claim data has no such field) and EUR 700 flagged under an "above EUR 700" rule | A 28-claim held-out set, committed before the prompt changed (`6f00645`); then a prompt that flags only concrete issues tied to a fact, with inclusive limits. Held-out no_issues_recall 0.583 -> 1.000 and the original 30 0.564 -> 0.974, flag_recall 1.000 on both |

## Takeaways

- Read every generated migration before it touches data, and test the Down path.
- Measure the part you changed; distrust numbers that look too good (items 5, 7).
- A security test is only useful if breaking the protection makes it fail (item 11).
- Gate retrieval changes on an evaluation set; intuition said hybrid search would help (item 8).
