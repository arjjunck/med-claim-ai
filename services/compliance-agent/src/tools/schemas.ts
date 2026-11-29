import { z } from "zod";

/**
 * Zod schemas for every tool's input and output. Inputs are validated before a tool runs (the model's
 * arguments are untrusted), outputs before they go back to the model or into the audit table. The same
 * input schemas are converted to JSON Schema for the LLM's tool definitions, so the two cannot drift.
 */

export const ClaimIdInput = z.object({
  claim_id: z.uuid().describe("Id of the claim"),
});

export const Claim = z.object({
  id: z.uuid(),
  claim_number: z.string(),
  patient_reference: z.string(),
  procedure_code: z.string(),
  amount_eur: z.number(),
  claim_date: z.string(),
  provider_name: z.string(),
  description: z.string().nullable(),
});
export type Claim = z.infer<typeof Claim>;

export const SearchPolicyInput = z.object({
  query: z.string().min(3).max(300).describe("What to look up in the policy, e.g. 'dental treatment coverage'"),
});

export const PolicyPassage = z.object({
  label: z.string().describe("Cite this label, e.g. C2"),
  page: z.string().nullable(),
  text: z.string(),
});

export const SearchPolicyOutput = z.object({
  passages: z.array(PolicyPassage),
});

const RelatedClaim = Claim.pick({ id: true, claim_number: true, procedure_code: true, amount_eur: true, claim_date: true });

export const RelatedClaimsOutput = z.object({
  same_claim_number: z.array(RelatedClaim).describe("Other claims with the same claim number (possible duplicates)"),
  same_patient_and_procedure: z.array(RelatedClaim).describe("Other claims for the same patient and procedure code"),
});

export const ReasonCode = z.enum([
  "duplicate_claim",
  "repeated_claims",
  "amount_above_limit",
  "dental_review_threshold",
  "excluded_service",
  "not_covered",
  "missing_referral_or_justification",
  "unregistered_provider",
  "other",
]);

export const FlagForReviewInput = z.object({
  reasons: z.array(z.object({
    code: ReasonCode,
    explanation: z.string().min(5).max(500),
  })).min(1).max(5),
  citations: z.array(z.string()).max(10).describe("Policy passage labels (from search_policy) that support the reasons"),
});

export const ReportNoIssuesInput = z.object({
  summary: z.string().min(5).max(500).describe("Why no policy issue applies"),
  citations: z.array(z.string()).max(10).describe("Policy passage labels (from search_policy) that support this"),
});

export const TerminalOutput = z.object({ recorded: z.literal(true) });
