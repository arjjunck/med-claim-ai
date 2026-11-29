import { AGENT_BASE_URL } from "./config";

export type AgentReason = { code: string; explanation: string };
export type AgentCitation = { label: string; page: string | null; text: string };

export type AgentToolCall = {
  step: number;
  tool: string;
  input: unknown;
  output: unknown;
  error: string | null;
  durationMs: number;
};

export type AgentRun = {
  id: string;
  claimId: string;
  status: "running" | "completed" | "failed";
  verdict: "flagged" | "no_issues" | null;
  summary: string | null;
  reasons: AgentReason[];
  citations: AgentCitation[];
  steps: number;
  model: string | null;
  humanDecision: "accepted" | "overridden" | null;
  humanNote: string | null;
  createdAt: string;
  toolCalls?: AgentToolCall[];
};

async function request<T>(path: string, token: string, init?: RequestInit): Promise<T> {
  const response = await fetch(`${AGENT_BASE_URL}${path}`, {
    ...init,
    headers: { Authorization: `Bearer ${token}`, "Content-Type": "application/json", ...init?.headers },
  });
  if (!response.ok) throw new Error((await response.text()) || `Agent request failed (${response.status}).`);
  return (await response.json()) as T;
}

/** Runs the compliance agent. It returns flagged or no_issues; it never approves a claim. */
export async function reviewClaim(claimId: string, policyDocumentId: string, token: string) {
  const outcome = await request<{ runId: string }>(`/claims/${claimId}/review`, token, {
    method: "POST",
    body: JSON.stringify({ policyDocumentId }),
  });
  return getRun(outcome.runId, token);
}

export const getRuns = (token: string) => request<AgentRun[]>("/runs", token);

export const getRun = (runId: string, token: string) => request<AgentRun>(`/runs/${runId}`, token);

export const recordDecision = (runId: string, decision: "accepted" | "overridden", note: string, token: string) =>
  request<AgentRun>(`/runs/${runId}/decision`, token, { method: "POST", body: JSON.stringify({ decision, note }) });
