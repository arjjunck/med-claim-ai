/**
 * Compliance-agent evaluation: labelled claims (30, plus 28 held out), each reviewed RUNS times (default 5), because the
 * agent is an LLM and the same input can produce different verdicts.
 *
 *   npm run eval:agent                       # needs the API (5050) and agent (3001) running
 *   RUNS=3 CONCURRENCY=2 npm run eval:agent
 *   DATASET=agent_claims_holdout npm run eval:agent   # held-out set: measure prompt changes here
 *
 * Metrics: accuracy over all runs, majority-vote accuracy per claim, consistency (share of claims
 * whose runs all agree), fail-safe rate (step limit hit), mean steps, latency. Writes
 * results/agent-summary.json (or agent-summary-<set>.json) and exits 1 when a metric is below
 * thresholds-agent.json.
 */
import { readFile, writeFile, mkdir } from "node:fs/promises";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { z } from "zod";
import { MediClaimApi } from "./api.ts";
import { mean, percentile } from "./metrics.ts";

const root = join(dirname(fileURLToPath(import.meta.url)), "..");
const apiUrl = process.env.API_URL ?? "http://localhost:5050";
const agentUrl = process.env.AGENT_URL ?? "http://localhost:3001";
const runs = Number(process.env.RUNS ?? 5);
const concurrency = Number(process.env.CONCURRENCY ?? 3);
const dataset = process.env.DATASET ?? "agent_claims";
if (!/^[a-z0-9_]+$/.test(dataset)) throw new Error(`DATASET must be a file name in datasets/ without .jsonl, got "${dataset}"`);
const summaryFile = dataset === "agent_claims" ? "agent-summary.json" : `agent-summary-${dataset.replace(/^agent_claims_/, "")}.json`;
// A 503 means the agent's LLM provider was still rate limiting after the agent's own retries. That says
// nothing about the agent's judgement, so wait and review the claim again (counted in the summary).
const maxRateLimitRetries = Number(process.env.RATE_LIMIT_RETRIES ?? 4);
const sleep = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms));

const AgentClaim = z.object({
  id: z.string(),
  expected: z.enum(["flagged", "no_issues"]),
  rule: z.string(),
  claim_number: z.string(),
  patient: z.string(),
  procedure: z.string(),
  amount: z.number(),
  date: z.string(),
  provider: z.string(),
  description: z.string(),
});
type AgentClaim = z.infer<typeof AgentClaim>;

const Review = z.object({ verdict: z.enum(["flagged", "no_issues"]), steps: z.number(), failSafe: z.boolean(), reasons: z.array(z.object({ code: z.string() })) });

const csvField = (value: string) => (/[",\n]/.test(value) ? `"${value.replace(/"/g, '""')}"` : value);

async function main() {
  const lines = (await readFile(join(root, `datasets/${dataset}.jsonl`), "utf8")).split("\n").filter(Boolean);
  const claims = lines.map((line) => AgentClaim.parse(JSON.parse(line)));

  const api = new MediClaimApi(apiUrl);
  await api.signInAsNewUser();
  const policy = await api.uploadPdf(join(root, "../Testing/MediClaim_AI_Test_Policy_Document.pdf"));
  const csv = ["ClaimNumber,PatientReference,ProcedureCode,Amount,ClaimDate,ProviderName,Description",
    ...claims.map((c) => [c.claim_number, c.patient, c.procedure, c.amount.toFixed(2), c.date, c.provider, c.description].map(csvField).join(","))].join("\n");
  const claimIds = await api.uploadClaimsCsv(csv);
  console.log(`Uploaded policy and ${claimIds.length} claims. Reviewing each ${runs} times (concurrency ${concurrency})...`);

  const jobs = claims.flatMap((claim, index) => Array.from({ length: runs }, (_, run) => ({ claim, claimId: claimIds[index]!, run })));
  const results: { claim: AgentClaim; run: number; verdict?: string; steps?: number; failSafe?: boolean; reasons?: string[]; error?: string; latencyMs: number }[] = [];

  let rateLimitRetries = 0;
  const postReview = async (claimId: string, policyId: string) => {
    for (let retry = 0; ; retry++) {
      const response = await fetch(`${agentUrl}/agent/claims/${claimId}/review`, {
        method: "POST",
        headers: { Authorization: `Bearer ${api.bearerToken}`, "Content-Type": "application/json" },
        body: JSON.stringify({ policyDocumentId: policyId }),
      });
      if (response.status !== 503 || retry >= maxRateLimitRetries) return response;
      const waitSeconds = Math.max(30, Number(response.headers.get("retry-after")) || 60);
      rateLimitRetries++;
      console.log(`  ... rate limited, waiting ${waitSeconds} s before retrying (${retry + 1}/${maxRateLimitRetries})`);
      await sleep(waitSeconds * 1000);
    }
  };

  let next = 0;
  await Promise.all(Array.from({ length: concurrency }, async () => {
    while (next < jobs.length) {
      const job = jobs[next++]!;
      const started = performance.now();
      try {
        const response = await postReview(job.claimId, policy.id);
        if (!response.ok) throw new Error(`HTTP ${response.status}: ${(await response.text()).slice(0, 200)}`);
        const review = Review.parse(await response.json());
        results.push({ claim: job.claim, run: job.run, verdict: review.verdict, steps: review.steps, failSafe: review.failSafe, reasons: review.reasons.map((r) => r.code), latencyMs: performance.now() - started });
        const ok = review.verdict === job.claim.expected ? "ok " : "BAD";
        console.log(`  ${ok} ${job.claim.id} run ${job.run + 1}: ${review.verdict} (${review.steps} steps${review.failSafe ? ", FAIL-SAFE" : ""}) ${job.claim.rule}`);
      } catch (error) {
        results.push({ claim: job.claim, run: job.run, error: String(error), latencyMs: performance.now() - started });
        console.log(`  ERR ${job.claim.id} run ${job.run + 1}: ${String(error)}`);
      }
    }
  }));

  const completed = results.filter((r) => r.verdict);
  const perClaim = claims.map((claim) => {
    const verdicts = completed.filter((r) => r.claim.id === claim.id).map((r) => r.verdict!);
    const flagged = verdicts.filter((v) => v === "flagged").length;
    const majority = flagged * 2 >= verdicts.length ? "flagged" : "no_issues"; // ties flag (fail closed)
    return { id: claim.id, expected: claim.expected, rule: claim.rule, verdicts, majority, consistent: new Set(verdicts).size <= 1 };
  });

  const metrics = {
    accuracy: mean(completed.map((r) => (r.verdict === r.claim.expected ? 1 : 0))),
    majority_accuracy: mean(perClaim.map((c) => (c.majority === c.expected ? 1 : 0))),
    consistency: mean(perClaim.map((c) => (c.consistent ? 1 : 0))),
    // Of claims that should be flagged, the share of runs that flagged them (missed flags are the costly error).
    flag_recall: mean(completed.filter((r) => r.claim.expected === "flagged").map((r) => (r.verdict === "flagged" ? 1 : 0))),
    // Of clean claims, the share of runs that reported no issues (false flags cost reviewer time).
    no_issues_recall: mean(completed.filter((r) => r.claim.expected === "no_issues").map((r) => (r.verdict === "no_issues" ? 1 : 0))),
    no_issues_precision: mean(completed.filter((r) => r.verdict === "no_issues").map((r) => (r.claim.expected === "no_issues" ? 1 : 0))),
    fail_safe_rate: mean(completed.map((r) => (r.failSafe ? 1 : 0))),
    error_rate: results.length ? (results.length - completed.length) / results.length : Number.NaN,
    mean_steps: mean(completed.map((r) => r.steps!)),
    latency_p50_ms: percentile(results.map((r) => r.latencyMs), 50),
    latency_p95_ms: percentile(results.map((r) => r.latencyMs), 95),
  };

  const summary = { date: new Date().toISOString(), dataset, runs_per_claim: runs, claims: claims.length, rate_limit_retries: rateLimitRetries, metrics, per_claim: perClaim };
  await mkdir(join(root, "results"), { recursive: true });
  await writeFile(join(root, "results", summaryFile), JSON.stringify(summary, null, 2) + "\n");

  console.log("\n| Metric | Value |\n|---|---:|");
  for (const [k, v] of Object.entries(metrics)) console.log(`| ${k} | ${k.endsWith("_ms") ? Math.round(v) : v.toFixed(3)} |`);
  if (rateLimitRetries) console.log(`\nRate-limit retries: ${rateLimitRetries} (latency includes the waits)`);
  const wrong = perClaim.filter((c) => c.majority !== c.expected || !c.consistent);
  if (wrong.length) console.log(`\nWrong or inconsistent:\n${wrong.map((c) => `  ${c.id} expected ${c.expected}, got [${c.verdicts.join(", ")}]  (${c.rule})`).join("\n")}`);

  // A run where reviews errored (rate limits, outages) measures the infrastructure, not the agent.
  if (metrics.error_rate > 0.05) {
    console.error(`\nINVALID RUN: ${(metrics.error_rate * 100).toFixed(0)}% of reviews errored; the metrics above are not representative.`);
    process.exit(1);
  }

  const thresholds = JSON.parse(await readFile(join(root, "thresholds-agent.json"), "utf8")) as Record<string, number>;
  const failures = Object.entries(thresholds).filter(([m, min]) => (metrics as Record<string, number>)[m]! < min);
  if (failures.length) {
    console.error(`\nFAILED: ${failures.map(([m, min]) => `${m} ${(metrics as Record<string, number>)[m]!.toFixed(3)} < ${min}`).join("; ")}`);
    process.exit(1);
  }
}

main().catch((error) => {
  console.error(error);
  process.exit(1);
});
