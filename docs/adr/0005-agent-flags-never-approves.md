# 0005: The agent can flag or report no issues, never approve

**Status:** Accepted, November 2026

## Context

An LLM agent reviewing medical claims can be wrong, and it reads untrusted text (claim descriptions,
policy PDFs) that could contain instructions. Approving or paying a claim is a decision with financial
and legal consequences.

## Decision

The agent's only outcomes are `flagged` (for a human) and `no_issues` (not an approval). A human
reviewer accepts or overrides either; the decision is recorded. This is enforced in layers:

1. No tool can approve or pay; the tool list is a fixed allow-list.
2. Zod validates every tool argument and output.
3. Terminal tools must cite policy passages returned in the same run.
4. Step limit, failing closed: if the agent does not decide, the claim is flagged.
5. A database check constraint limits `AgentRuns.Verdict` to `flagged | no_issues` (it rejects
   `approved` even from a superuser).
6. Every tool call is written to an audit table.

## Consequences

- Wrong `no_issues` verdicts are the costly error (a missed flag); the agent evaluation reports
  `flag_recall` and `no_issues_precision` separately, and ties in majority voting count as flagged.
- Reviewers see the reasons and the policy passages, which makes overriding quick.
- Full automation of clear-cut claims would need a separate, explicitly approved design.
