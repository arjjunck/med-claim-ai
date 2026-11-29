# Spec: compliance agent

## Problem
Reviewers check claims against the policy by hand. Rule-based risk scoring misses policy context
(exclusions, referral requirements, review thresholds).

## Scope
- NestJS + TypeScript service; tool-calling agent that reviews one claim: look up the claim, related
  claims, search the policy (reuse the existing RAG), then flag for review or report no issues.
- Guardrails: tool allow-list, Zod on inputs and outputs, step limit, never approve, audit every call.
- OpenAPI; MCP server with the same tools; human accept/override recorded.

## Acceptance criteria
- [x] Unit tests with a scripted fake LLM: invented tool, invalid arguments, unknown citations,
      never deciding (fails closed).
- [x] "approved" cannot be stored, even by a direct database write.
- [x] MCP server answers initialize, tools/list and tools/call over stdio; invalid input is an error.
- [x] 30 labelled claims, each run several times; accuracy and consistency reported, thresholds in CI.
