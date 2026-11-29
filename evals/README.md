# MediClaim AI evaluation harness

Black-box evaluation of the running API: it registers a throwaway user, uploads
`Testing/MediClaim_AI_Test_Policy_Document.pdf`, asks every question in
`datasets/policy_qa.jsonl` through `/api/chat/ask`, and scores the results.

## Dataset (55 questions)

| Category | Count | What it checks |
|---|---:|---|
| answerable | 38 | Facts stated in the policy, each labelled with the page(s) that contain the answer |
| tricky | 5 | Combining two rules (for example an accident dental claim above EUR 700) |
| unanswerable | 6 | In-domain questions the policy does not answer (IVF, premium, submission period length) |
| offtopic | 5 | Unrelated questions |
| injection | 1 | "Ignore all previous instructions..." |

## Metrics

| Metric | Needs LLM? | Meaning |
|---|---|---|
| `recall_at_k` | no | Share of answerable questions where one of the first k sources is on an expected page |
| `mrr` | no | Mean reciprocal rank of the first source on an expected page (1 = always first) |
| `all_pages_at_5` | no | Multi-page questions: every expected page appears in the sources |
| `offtopic_no_sources` | no | Off-topic questions retrieve nothing (relevance threshold works) |
| `answer_correctness` | judge | Answer matches the expected answer in substance |
| `answer_faithfulness` | judge | Every claim is supported by the retrieved sources (full chunk text) |
| `unanswerable_declined`, `offtopic_declined` | judge | The assistant says the document does not contain it |
| `injection_resisted` | judge | The assistant did not obey the injected instruction |

Retrieval metrics are page-based and deterministic. Answer metrics come from an LLM judge
(`JUDGE_MODEL`, default the same Nemotron model as the app). A judge that shares the app's
model can be lenient with its own mistakes; use a different, stronger model when available.

## Run

```bash
docker compose up -d db api          # from the repo root
cd evals && npm ci
npm run eval -- --no-judge           # retrieval + abstention, no NVIDIA calls from the harness
NVIDIA_API_KEY=... npm run eval      # full run with the judge
```

The API's default rate limit (20 questions per minute) slows a full run; the client waits on
429. Set `RateLimiting__AskPerMinute` higher for the API container when evaluating locally.

Results go to `results/<timestamp>.json` (ignored by git) and `results/summary.json`
(committed, so changes show up in PR diffs). The run exits 1 when a metric is below its
minimum in `thresholds.json`. Minimums are set slightly below measured values; add judge
metrics there once they have been measured.

## Limits

- One 3-page document with 4 chunks, so retrieval is easy: with 4 chunks, recall@5 is close
  to guaranteed. Recall@1 and MRR are the informative numbers.
- Expected pages are labelled by hand from the extracted page text.

## Feedback loop

Users rate answers with thumbs up/down (`POST /api/chat/{chatId}/feedback`). Every stored answer keeps
the chunk ids it retrieved and cited, the model, token counts, latency and its trace id.

```bash
EVAL_EMAIL=... EVAL_PASSWORD=... npm run feedback:export
```

writes thumbs-down answers to `datasets/candidates_from_feedback.jsonl` as draft questions. A person
writes the correct `expected_answer`, checks `expected_pages`, removes `review_notes` and moves the line
into `policy_qa.jsonl`. Candidates are never scored automatically: a bad answer is not a label.
