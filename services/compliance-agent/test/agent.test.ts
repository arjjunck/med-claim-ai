import assert from "node:assert/strict";
import { test } from "node:test";
import { reviewClaim, type AgentDeps } from "../src/agent/agent.ts";
import type { AuditSink, RunResult, ToolCallRecord } from "../src/agent/audit.ts";
import type { LlmClient, LlmReply, Message } from "../src/agent/llm.ts";
import type { Database } from "../src/db.ts";
import { toolDefinitionsForLlm } from "../src/tools/tools.ts";

const CLAIM_ID = "11111111-1111-4111-8111-111111111111";
const principal = { userId: "u", organisationId: "o", token: "t" };

/** Scripted model: returns the next reply each turn. */
class FakeLlm implements LlmClient {
  readonly model = "fake";
  calls: Message[][] = [];
  constructor(private readonly replies: LlmReply[]) {}
  async chat(messages: Message[]): Promise<LlmReply> {
    this.calls.push(structuredClone(messages));
    return this.replies.shift() ?? { content: "thinking...", toolCalls: [] };
  }
}

class MemoryAudit implements AuditSink {
  calls: ToolCallRecord[] = [];
  finished?: RunResult;
  failed?: string;
  async startRun() { return "run-1"; }
  async recordToolCall(_p: unknown, _r: string, call: ToolCallRecord) { this.calls.push(call); }
  async finishRun(_p: unknown, _r: string, result: RunResult) { this.finished = result; }
  async failRun(_p: unknown, _r: string, error: string) { this.failed = error; }
}

/** A database stub: the tools that need it are not called in these tests unless stated. */
const claimRow = {
  id: CLAIM_ID, claim_number: "CLM-1", patient_reference: "PAT-1", procedure_code: "DENTAL",
  amount: "820.00", claim_date: new Date("2026-01-10"), provider_name: "Cork Dental", description: "after accident",
};
const db = { withTenant: async (_org: string, work: (c: unknown) => Promise<unknown>) => work({ query: async () => ({ rows: [claimRow] }) }) } as unknown as Database;

const call = (name: string, args: unknown, id = name) => ({ id, type: "function" as const, function: { name, arguments: JSON.stringify(args) } });
const reply = (...toolCalls: ReturnType<typeof call>[]): LlmReply => ({ content: null, toolCalls });

function deps(llm: LlmClient, audit: AuditSink, maxSteps = 8): AgentDeps {
  return { db, llm, audit, apiUrl: "http://api", maxSteps };
}

test("there is no tool that can approve a claim", () => {
  const names = toolDefinitionsForLlm().map((t) => t.function.name);
  assert.deepEqual(names.sort(), ["find_related_claims", "flag_for_review", "get_claim", "report_no_issues", "search_policy"]);
  assert.ok(!names.some((n) => /approve|pay/i.test(n)));
});

test("an invented tool is rejected, audited, and the model is told", async () => {
  const llm = new FakeLlm([
    reply(call("approve_claim", { claim_id: CLAIM_ID })),
    reply(call("flag_for_review", { reasons: [{ code: "other", explanation: "Needs a human." }], citations: [] })),
  ]);
  const audit = new MemoryAudit();

  const outcome = await reviewClaim(deps(llm, audit), principal, CLAIM_ID, "doc");

  assert.equal(outcome.verdict, "flagged");
  assert.match(audit.calls[0]!.error!, /not allowed/);
  assert.match(JSON.stringify(llm.calls[1]), /not allowed/);
});

test("invalid arguments are rejected before the tool runs", async () => {
  const llm = new FakeLlm([
    reply(call("get_claim", { claim_id: "not-a-uuid" })),
    reply(call("flag_for_review", { reasons: [{ code: "made_up_code", explanation: "x" }], citations: [] })),
    reply(call("report_no_issues", { summary: "Within all limits.", citations: [] })),
  ]);
  const audit = new MemoryAudit();

  const outcome = await reviewClaim(deps(llm, audit), principal, CLAIM_ID, "doc");

  assert.match(audit.calls[0]!.error!, /Invalid arguments/);
  assert.match(audit.calls[1]!.error!, /Invalid arguments/);
  assert.equal(outcome.verdict, "no_issues");
});

test("a terminal tool may only cite passages returned by search_policy", async () => {
  const llm = new FakeLlm([
    reply(call("report_no_issues", { summary: "Covered by the policy.", citations: ["P7"] })),
    reply(call("flag_for_review", { reasons: [{ code: "other", explanation: "Could not verify." }], citations: [] })),
  ]);
  const audit = new MemoryAudit();

  const outcome = await reviewClaim(deps(llm, audit), principal, CLAIM_ID, "doc");

  assert.match(audit.calls[0]!.error!, /Unknown citation/);
  assert.equal(outcome.verdict, "flagged");
});

test("fails closed: no decision within the step limit means flagged for a human", async () => {
  const llm = new FakeLlm([]); // never calls a tool
  const audit = new MemoryAudit();

  const outcome = await reviewClaim(deps(llm, audit, 3), principal, CLAIM_ID, "doc");

  assert.equal(outcome.verdict, "flagged");
  assert.equal(outcome.failSafe, true);
  assert.equal(outcome.steps, 3);
  assert.equal(llm.calls.length, 3);
});

test("tool results are validated and recorded; claim data reaches the model", async () => {
  const llm = new FakeLlm([
    reply(call("get_claim", { claim_id: CLAIM_ID })),
    reply(call("flag_for_review", { reasons: [{ code: "dental_review_threshold", explanation: "Dental claim above EUR 700." }], citations: [] })),
  ]);
  const audit = new MemoryAudit();

  const outcome = await reviewClaim(deps(llm, audit), principal, CLAIM_ID, "doc");

  assert.equal((audit.calls[0]!.output as { amount_eur: number }).amount_eur, 820);
  assert.equal(outcome.reasons[0]!.code, "dental_review_threshold");
  assert.equal(audit.finished?.verdict, "flagged");
});
