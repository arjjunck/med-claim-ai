import { z } from "zod";
import type { Database } from "../db.js";
import type { Principal } from "../auth.js";
import {
  Claim,
  ClaimIdInput,
  FlagForReviewInput,
  RelatedClaimsOutput,
  ReportNoIssuesInput,
  SearchPolicyInput,
  SearchPolicyOutput,
  TerminalOutput,
} from "./schemas.js";

/** What a tool may touch. The policy document is fixed per review: the model cannot search another one. */
export interface ToolContext {
  db: Database;
  principal: Principal;
  apiUrl: string;
  policyDocumentId: string;
  /** Policy passage labels returned so far in this run; terminal tools may only cite these. */
  seenLabels: Set<string>;
}

export interface ToolDefinition<I extends z.ZodType = z.ZodType, O extends z.ZodType = z.ZodType> {
  name: string;
  description: string;
  input: I;
  output: O;
  /** Terminal tools end the review. */
  terminal?: "flagged" | "no_issues";
  run(args: z.infer<I>, ctx: ToolContext): Promise<z.infer<O>>;
}

const define = <I extends z.ZodType, O extends z.ZodType>(tool: ToolDefinition<I, O>) => tool;

interface ClaimRow {
  id: string;
  claim_number: string;
  patient_reference: string;
  procedure_code: string;
  amount: string;
  claim_date: Date;
  provider_name: string;
  description: string | null;
}

const toClaim = (row: ClaimRow): Claim => ({
  id: row.id,
  claim_number: row.claim_number,
  patient_reference: row.patient_reference,
  procedure_code: row.procedure_code,
  amount_eur: Number(row.amount),
  claim_date: row.claim_date.toISOString().slice(0, 10),
  provider_name: row.provider_name,
  description: row.description,
});

const CLAIM_COLUMNS = `"Id" AS id, "ClaimNumber" AS claim_number, "PatientReference" AS patient_reference,
  "ProcedureCode" AS procedure_code, "Amount" AS amount, "ClaimDate" AS claim_date,
  "ProviderName" AS provider_name, "Description" AS description`;

export const getClaim = define({
  name: "get_claim",
  description: "Look up a claim: number, patient reference, procedure code, amount in EUR, date, provider and description.",
  input: ClaimIdInput,
  output: Claim,
  async run({ claim_id }, ctx) {
    const rows = await ctx.db.withTenant(ctx.principal.organisationId, (c) =>
      c.query<ClaimRow>(`SELECT ${CLAIM_COLUMNS} FROM "Claims" WHERE "Id" = $1 AND "UserId" = $2`, [claim_id, ctx.principal.userId]));
    if (rows.rows.length === 0) throw new Error(`Claim ${claim_id} not found`);
    return toClaim(rows.rows[0]!);
  },
});

export const searchPolicy = define({
  name: "search_policy",
  description: "Search the policy document for rules relevant to the claim (coverage, limits, exclusions, required documents, review triggers). Returns labelled passages to cite.",
  input: SearchPolicyInput,
  output: SearchPolicyOutput,
  async run({ query }, ctx) {
    // Reuses the .NET RAG pipeline (hybrid search + rerank) with the user's own token.
    const response = await fetch(`${ctx.apiUrl}/api/search`, {
      method: "POST",
      headers: { Authorization: `Bearer ${ctx.principal.token}`, "Content-Type": "application/json" },
      body: JSON.stringify({ documentId: ctx.policyDocumentId, query }),
    });
    if (!response.ok) throw new Error(`Policy search failed: HTTP ${response.status}`);
    const hits = (await response.json()) as { chunkId: string; sourcePage: string | null; content: string }[];
    // Labels are unique per run (P1, P2, ...) so citations from different searches cannot collide.
    const passages = hits.map((hit) => {
      const label = `P${ctx.seenLabels.size + 1}`;
      ctx.seenLabels.add(label);
      return { label, page: hit.sourcePage, text: hit.content.slice(0, 1500) };
    });
    return { passages };
  },
});

export const findRelatedClaims = define({
  name: "find_related_claims",
  description: "Find other claims with the same claim number (possible duplicates) or for the same patient and procedure (repeated claims).",
  input: ClaimIdInput,
  output: RelatedClaimsOutput,
  async run({ claim_id }, ctx) {
    return ctx.db.withTenant(ctx.principal.organisationId, async (c) => {
      const claim = await c.query<ClaimRow>(`SELECT ${CLAIM_COLUMNS} FROM "Claims" WHERE "Id" = $1 AND "UserId" = $2`, [claim_id, ctx.principal.userId]);
      if (claim.rows.length === 0) throw new Error(`Claim ${claim_id} not found`);
      const target = claim.rows[0]!;
      const pick = (row: ClaimRow) => {
        const { id, claim_number, procedure_code, amount_eur, claim_date } = toClaim(row);
        return { id, claim_number, procedure_code, amount_eur, claim_date };
      };
      const sameNumber = await c.query<ClaimRow>(
        `SELECT ${CLAIM_COLUMNS} FROM "Claims" WHERE "UserId" = $1 AND "ClaimNumber" = $2 AND "Id" <> $3`,
        [ctx.principal.userId, target.claim_number, claim_id]);
      const samePatient = await c.query<ClaimRow>(
        `SELECT ${CLAIM_COLUMNS} FROM "Claims" WHERE "UserId" = $1 AND "PatientReference" = $2 AND "ProcedureCode" = $3
           AND "ClaimNumber" <> $4 AND "Id" <> $5`,
        [ctx.principal.userId, target.patient_reference, target.procedure_code, target.claim_number, claim_id]);
      return { same_claim_number: sameNumber.rows.map(pick), same_patient_and_procedure: samePatient.rows.map(pick) };
    });
  },
});

function checkCitations(citations: string[], ctx: ToolContext) {
  const unknown = citations.filter((label) => !ctx.seenLabels.has(label));
  if (unknown.length > 0)
    throw new Error(`Unknown citation label(s) ${unknown.join(", ")}. Cite only labels returned by search_policy.`);
}

export const flagForReview = define({
  name: "flag_for_review",
  description: "End the review: flag the claim for a human reviewer, with reason codes and policy citations. Use when any policy rule or risk indicator applies.",
  input: FlagForReviewInput,
  output: TerminalOutput,
  terminal: "flagged",
  async run({ citations }, ctx) {
    checkCitations(citations, ctx);
    return { recorded: true as const };
  },
});

export const reportNoIssues = define({
  name: "report_no_issues",
  description: "End the review: report that no policy issue or risk indicator applies. This is NOT an approval; a human still decides.",
  input: ReportNoIssuesInput,
  output: TerminalOutput,
  terminal: "no_issues",
  async run({ citations }, ctx) {
    checkCitations(citations, ctx);
    return { recorded: true as const };
  },
});

/** The fixed allow-list. A tool name the model invents is rejected; nothing here can approve a claim. */
export const TOOLS: readonly ToolDefinition[] = [getClaim, searchPolicy, findRelatedClaims, flagForReview, reportNoIssues];

export const toolByName = new Map(TOOLS.map((tool) => [tool.name, tool]));

/** OpenAI-compatible tool definitions, generated from the Zod input schemas. */
export function toolDefinitionsForLlm() {
  return TOOLS.map((tool) => ({
    type: "function" as const,
    function: { name: tool.name, description: tool.description, parameters: z.toJSONSchema(tool.input) },
  }));
}
