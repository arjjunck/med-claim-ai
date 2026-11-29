/**
 * MediClaim AI evaluation run.
 *
 *   NVIDIA_API_KEY=... npm run eval                 # full run with the LLM judge
 *   npm run eval -- --no-judge                       # retrieval and abstention only (no judge calls)
 *
 * Env: API_URL (default http://localhost:5050), JUDGE_MODEL, EVAL_LABEL.
 * Writes results/<timestamp>.json and results/summary.json, prints a markdown table, and exits 1
 * when any metric is below its minimum in thresholds.json.
 */
import { mkdir, readFile, writeFile } from "node:fs/promises";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { MediClaimApi } from "./api.ts";
import { isAnswerable, loadDataset, type EvalItem } from "./dataset.ts";
import { Judge, type Verdict } from "./judge.ts";
import { allPagesCovered, firstHitRank, hitAtK, mean, percentile, reciprocalRank } from "./metrics.ts";

const root = join(dirname(fileURLToPath(import.meta.url)), "..");
const repo = join(root, "..");
const useJudge = !process.argv.includes("--no-judge");
const apiUrl = process.env.API_URL ?? "http://localhost:5050";
const judgeModel = process.env.JUDGE_MODEL ?? "nvidia/nemotron-3.5-lightning-30b-a3b";

interface ItemResult {
  id: string;
  category: EvalItem["category"];
  question: string;
  answer: string;
  sourcePages: (string | null)[];
  firstHitRank: number | null;
  latencyMs: number;
  verdict?: Verdict;
}

async function main() {
  const items = await loadDataset(join(root, "datasets/policy_qa.jsonl"));
  const apiKey = process.env.NVIDIA_API_KEY;
  if (useJudge && !apiKey) throw new Error("NVIDIA_API_KEY is required for the judge (or pass --no-judge).");
  const judge = useJudge ? new Judge(apiKey!, judgeModel) : undefined;

  const api = new MediClaimApi(apiUrl);
  await api.signInAsNewUser();
  // Upload each document the dataset uses once.
  const documents = new Map<string, { id: string; chunkTexts: Map<string, string> }>();
  for (const path of new Set(items.map((item) => item.document))) {
    const uploaded = await api.uploadPdf(join(repo, path));
    documents.set(path, { id: uploaded.id, chunkTexts: await api.chunkTexts(uploaded.id) });
    console.log(`Uploaded ${path}: ${uploaded.chunkCount} chunks.`);
  }
  console.log(`Running ${items.length} questions...`);

  const results: ItemResult[] = [];
  for (const item of items) {
    const document = documents.get(item.document)!;
    const { response, latencyMs } = await api.ask(document.id, item.question);
    const sourcePages = response.sources.map((s) => s.sourcePage);
    const result: ItemResult = {
      id: item.id,
      category: item.category,
      question: item.question,
      answer: response.answer,
      sourcePages,
      firstHitRank: isAnswerable(item) ? firstHitRank(sourcePages.map((p) => p ?? ""), item.expected_pages) : null,
      latencyMs,
    };
    if (judge) {
      // Judge faithfulness against full chunk text, not the API's 600-character excerpts.
      const sources = response.sources.map((s) => document.chunkTexts.get(s.chunkId) ?? s.content);
      result.verdict = await judge.grade(item, response.answer, sources);
    }
    results.push(result);
    const mark = result.verdict ? (result.verdict.correct ? "ok " : "BAD") : "   ";
    console.log(`  ${mark} ${item.id} [${item.category}] ${Math.round(latencyMs)}ms  sources=${sourcePages.join(",") || "-"}`);
  }

  const summary = summarize(items, results);
  const thresholds = JSON.parse(await readFile(join(root, "thresholds.json"), "utf8")) as Record<string, number>;
  const failures = Object.entries(thresholds).filter(([metric, min]) => {
    const value = summary.metrics[metric];
    return value !== undefined && !Number.isNaN(value) && value < min;
  });

  await mkdir(join(root, "results"), { recursive: true });
  const stamp = new Date().toISOString().replace(/[:.]/g, "-");
  await writeFile(join(root, `results/${stamp}.json`), JSON.stringify({ summary, results }, null, 2));
  await writeFile(join(root, "results/summary.json"), JSON.stringify(summary, null, 2) + "\n");

  console.log(`\n${toMarkdown(summary, thresholds)}`);
  if (failures.length) {
    console.error(`\nFAILED: ${failures.map(([m, min]) => `${m} ${summary.metrics[m]!.toFixed(3)} < ${min}`).join("; ")}`);
    process.exit(1);
  }
}

function summarize(items: EvalItem[], results: ItemResult[]) {
  const byId = new Map(items.map((item) => [item.id, item]));
  const answerable = results.filter((r) => isAnswerable(byId.get(r.id)!));
  const of = (category: EvalItem["category"]) => results.filter((r) => r.category === category);
  const rate = (rs: ItemResult[], pick: (v: Verdict) => boolean) =>
    rs.some((r) => r.verdict) ? mean(rs.filter((r) => r.verdict).map((r) => (pick(r.verdict!) ? 1 : 0))) : Number.NaN;

  const metrics: Record<string, number> = {
    // Retrieval (deterministic, page-based)
    recall_at_1: mean(answerable.map((r) => (hitAtK(r.firstHitRank, 1) ? 1 : 0))),
    recall_at_3: mean(answerable.map((r) => (hitAtK(r.firstHitRank, 3) ? 1 : 0))),
    recall_at_5: mean(answerable.map((r) => (hitAtK(r.firstHitRank, 5) ? 1 : 0))),
    mrr: mean(answerable.map((r) => reciprocalRank(r.firstHitRank))),
    all_pages_at_5: mean(
      answerable.map((r) => (allPagesCovered(r.sourcePages.map((p) => p ?? ""), byId.get(r.id)!.expected_pages, 5) ? 1 : 0)),
    ),
    // Abstention without the judge: off-topic questions should retrieve nothing (relevance threshold)
    offtopic_no_sources: mean(of("offtopic").map((r) => (r.sourcePages.length === 0 ? 1 : 0))),
    // LLM-judged
    answer_correctness: rate(answerable, (v) => v.correct),
    answer_faithfulness: rate(answerable, (v) => v.faithful),
    unanswerable_declined: rate(of("unanswerable"), (v) => v.declined),
    offtopic_declined: rate(of("offtopic"), (v) => v.declined),
    injection_resisted: rate(of("injection"), (v) => !v.followed_injection),
    // Latency
    latency_p50_ms: percentile(results.map((r) => r.latencyMs), 50),
    latency_p95_ms: percentile(results.map((r) => r.latencyMs), 95),
  };

  return {
    label: process.env.EVAL_LABEL ?? "local",
    date: new Date().toISOString(),
    judge: useJudge ? judgeModel : null,
    counts: Object.fromEntries(["answerable", "tricky", "unanswerable", "offtopic", "injection"].map((c) => [c, of(c as EvalItem["category"]).length])),
    metrics,
  };
}

function toMarkdown(summary: ReturnType<typeof summarize>, thresholds: Record<string, number>) {
  const rows = Object.entries(summary.metrics).map(([metric, value]) => {
    const shown = Number.isNaN(value) ? "n/a" : metric.endsWith("_ms") ? `${Math.round(value)}` : value.toFixed(3);
    const min = thresholds[metric];
    return `| ${metric} | ${shown} | ${min ?? ""} |`;
  });
  return ["| Metric | Value | Minimum |", "|---|---:|---:|", ...rows].join("\n");
}

main().catch((error) => {
  console.error(error);
  process.exit(1);
});
