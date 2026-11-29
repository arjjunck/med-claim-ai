import type { Database } from "../db.js";
import type { Principal } from "../auth.js";

export interface ToolCallRecord {
  step: number;
  tool: string;
  input: unknown;
  output?: unknown;
  error?: string;
  durationMs: number;
}

export interface RunResult {
  verdict: "flagged" | "no_issues";
  summary: string;
  reasons: { code: string; explanation: string }[];
  citations: { label: string; page: string | null; text: string }[];
  steps: number;
  failSafe: boolean;
}

/** Where a review is recorded. Postgres in the service; in memory in tests. */
export interface AuditSink {
  startRun(principal: Principal, claimId: string, policyDocumentId: string, model: string): Promise<string>;
  recordToolCall(principal: Principal, runId: string, call: ToolCallRecord): Promise<void>;
  finishRun(principal: Principal, runId: string, result: RunResult): Promise<void>;
  failRun(principal: Principal, runId: string, error: string, steps: number): Promise<void>;
}

/** Writes AgentRuns / AgentToolCalls (schema in the EF migrations, row-level security per tenant). */
export class PostgresAuditSink implements AuditSink {
  constructor(private readonly db: Database) {}

  async startRun(principal: Principal, claimId: string, policyDocumentId: string, model: string): Promise<string> {
    const id = crypto.randomUUID();
    await this.db.withTenant(principal.organisationId, (c) =>
      c.query(
        `INSERT INTO "AgentRuns" ("Id","OrganisationId","UserId","ClaimId","PolicyDocumentId","Status","Reasons","Citations","Steps","Model","CreatedAt")
         VALUES ($1,$2,$3,$4,$5,'running','[]','[]',0,$6,now())`,
        [id, principal.organisationId, principal.userId, claimId, policyDocumentId, model]));
    return id;
  }

  async recordToolCall(principal: Principal, runId: string, call: ToolCallRecord): Promise<void> {
    await this.db.withTenant(principal.organisationId, (c) =>
      c.query(
        `INSERT INTO "AgentToolCalls" ("Id","OrganisationId","RunId","Step","Tool","Input","Output","Error","DurationMs","CreatedAt")
         VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,now())`,
        [crypto.randomUUID(), principal.organisationId, runId, call.step, call.tool,
         JSON.stringify(call.input ?? null), call.output === undefined ? null : JSON.stringify(call.output), call.error ?? null, call.durationMs]));
  }

  async finishRun(principal: Principal, runId: string, result: RunResult): Promise<void> {
    await this.db.withTenant(principal.organisationId, (c) =>
      c.query(
        `UPDATE "AgentRuns" SET "Status"='completed', "Verdict"=$2, "Summary"=$3, "Reasons"=$4, "Citations"=$5,
           "Steps"=$6, "CompletedAt"=now() WHERE "Id"=$1`,
        [runId, result.verdict, result.summary, JSON.stringify(result.reasons), JSON.stringify(result.citations), result.steps]));
  }

  async failRun(principal: Principal, runId: string, error: string, steps: number): Promise<void> {
    await this.db.withTenant(principal.organisationId, (c) =>
      c.query(`UPDATE "AgentRuns" SET "Status"='failed', "Error"=$2, "Steps"=$3, "CompletedAt"=now() WHERE "Id"=$1`,
        [runId, error.slice(0, 2000), steps]));
  }
}
