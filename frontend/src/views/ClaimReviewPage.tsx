import { useEffect, useMemo, useState } from "react";
import { AlertCircle, Bot, CheckCircle2, ChevronDown, Flag, RefreshCw, ShieldCheck, Undo2 } from "lucide-react";
import AppShell from "../components/AppShell";
import Button from "../components/Button";
import { getClaims, type ClaimResponse } from "../api/claimApi";
import { getUploadedDocuments, type DocumentListItem } from "../api/documentApi";
import { getRun, getRuns, recordDecision, reviewClaim, type AgentRun } from "../api/agentApi";
import { track } from "../analytics";

/**
 * Human-in-the-loop claim review: the compliance agent flags a claim or reports no issues, with reason
 * codes and the policy passages it relied on; a reviewer accepts or overrides. The agent never approves.
 */
export default function ClaimReviewPage() {
  const token = typeof window !== "undefined" ? localStorage.getItem("token") ?? "" : "";
  const [claims, setClaims] = useState<ClaimResponse[]>([]);
  const [documents, setDocuments] = useState<DocumentListItem[]>([]);
  const [policyId, setPolicyId] = useState("");
  const [runs, setRuns] = useState<Record<string, AgentRun>>({});
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [busyClaim, setBusyClaim] = useState<string | null>(null);
  const [error, setError] = useState("");
  // Draft notes per run, so switching claims keeps what was typed.
  const [notes, setNotes] = useState<Record<string, string>>({});
  const [showTrail, setShowTrail] = useState(false);

  useEffect(() => {
    Promise.all([getClaims(token), getUploadedDocuments(token), getRuns(token).catch(() => [] as AgentRun[])])
      .then(([claimList, documentList, runList]) => {
        setClaims(claimList);
        setDocuments(documentList);
        setPolicyId((current) => current || documentList[0]?.id || "");
        // Latest run per claim (the list is newest first).
        const latest: Record<string, AgentRun> = {};
        for (const run of runList) latest[run.claimId] ??= run;
        setRuns(latest);
      })
      .catch((e: Error) => setError(e.message));
  }, [token]);

  const selectedClaim = claims.find((c) => c.id === selectedId) ?? null;
  const selectedRun = selectedId ? runs[selectedId] : undefined;

  useEffect(() => {
    // Load the audit trail for the selected run.
    if (selectedRun && !selectedRun.toolCalls)
      getRun(selectedRun.id, token).then((full) => setRuns((r) => ({ ...r, [full.claimId]: full }))).catch(() => undefined);
  }, [selectedRun, token]);

  const note = selectedRun ? notes[selectedRun.id] ?? selectedRun.humanNote ?? "" : "";
  const setNote = (value: string) => selectedRun && setNotes((n) => ({ ...n, [selectedRun.id]: value }));

  const counts = useMemo(() => {
    const values = Object.values(runs);
    return {
      flagged: values.filter((r) => r.verdict === "flagged").length,
      clear: values.filter((r) => r.verdict === "no_issues").length,
      pending: values.filter((r) => r.verdict && !r.humanDecision).length,
    };
  }, [runs]);

  async function runReview(claimId: string) {
    if (!policyId) return setError("Upload a policy document first, then choose it above.");
    setError("");
    setBusyClaim(claimId);
    setSelectedId(claimId);
    try {
      const run = await reviewClaim(claimId, policyId, token);
      setRuns((r) => ({ ...r, [claimId]: run }));
      if (run.verdict) track("agent_review_run", { verdict: run.verdict, steps: run.steps, fail_safe: run.reasons.some((x) => x.explanation.includes("step limit")) });
    } catch (e) {
      setError(e instanceof Error ? e.message : "The review failed.");
    } finally {
      setBusyClaim(null);
    }
  }

  async function decide(decision: "accepted" | "overridden") {
    if (!selectedRun) return;
    try {
      const updated = await recordDecision(selectedRun.id, decision, note, token);
      setRuns((r) => ({ ...r, [updated.claimId]: { ...selectedRun, ...updated } }));
      // "overridden" on a flagged claim = a human disagreed with an agent flag.
      track("agent_decision", { decision, verdict: selectedRun.verdict ?? "unknown" });
    } catch (e) {
      setError(e instanceof Error ? e.message : "Could not record the decision.");
    }
  }

  return (
    <AppShell title="Claim Review" subtitle="Compliance agent with human sign-off">
      <div className="mb-6 grid gap-4 md:grid-cols-3">
        <Stat label="Flagged by the agent" value={counts.flagged} tone="text-red-600" />
        <Stat label="No issues found" value={counts.clear} tone="text-emerald-600" />
        <Stat label="Awaiting your decision" value={counts.pending} tone="text-[#0071e3]" />
      </div>

      {error && (
        <div className="mb-6 flex items-start gap-3 rounded-3xl bg-red-50 p-4 text-sm text-red-700">
          <AlertCircle size={18} className="mt-0.5 shrink-0" />
          <span className="break-words">{error}</span>
        </div>
      )}

      <div className="grid gap-6 xl:grid-cols-[1fr_1.1fr]">
        <section className="rounded-[2rem] border border-white/80 bg-white p-6 shadow-sm">
          <div className="mb-5 flex flex-wrap items-end justify-between gap-4">
            <div>
              <h2 className="text-2xl font-semibold tracking-tight">Claims</h2>
              <p className="mt-1 text-sm text-gray-500">The agent checks each claim against the selected policy.</p>
            </div>
            <label className="text-sm">
              <span className="mb-1 block text-xs font-medium text-gray-500">Policy document</span>
              <select
                value={policyId}
                onChange={(e) => setPolicyId(e.target.value)}
                className="max-w-[16rem] rounded-full border border-gray-200 bg-[#fbfbfd] px-4 py-2 text-sm"
              >
                {documents.length === 0 && <option value="">No documents uploaded</option>}
                {documents.map((d) => (
                  <option key={d.id} value={d.id}>{d.fileName}</option>
                ))}
              </select>
            </label>
          </div>

          {claims.length === 0 ? (
            <p className="rounded-3xl bg-[#fbfbfd] p-6 text-sm text-gray-500">No claims yet. Upload a CSV on the Claims page.</p>
          ) : (
            <ul className="space-y-2">
              {claims.map((claim) => {
                const run = runs[claim.id];
                return (
                  <li key={claim.id}>
                    <div
                      className={`flex w-full flex-wrap items-center justify-between gap-3 rounded-3xl border p-4 transition ${selectedId === claim.id ? "border-[#0071e3] bg-blue-50/40" : "border-gray-100 hover:bg-[#fbfbfd]"}`}
                    >
                      <button type="button" onClick={() => setSelectedId(claim.id)} className="min-w-0 flex-1 text-left">
                        <p className="font-semibold">{claim.claimNumber} <span className="font-normal text-gray-500">· {claim.procedureCode} · EUR {claim.amount.toFixed(2)}</span></p>
                        <p className="truncate text-xs text-gray-500">{claim.description || claim.providerName}</p>
                      </button>
                      <div className="flex items-center gap-2">
                        {run?.verdict && <VerdictBadge verdict={run.verdict} />}
                        <Button variant="secondary" className="px-4 py-2" disabled={busyClaim !== null} onClick={() => runReview(claim.id)}>
                          {busyClaim === claim.id ? <RefreshCw size={14} className="animate-spin" /> : run ? "Re-run" : "Review"}
                        </Button>
                      </div>
                    </div>
                  </li>
                );
              })}
            </ul>
          )}
        </section>

        <section className="rounded-[2rem] border border-white/80 bg-white p-6 shadow-sm">
          {!selectedClaim ? (
            <div className="flex h-full min-h-64 flex-col items-center justify-center text-center text-gray-500">
              <Bot size={32} className="mb-3 text-[#0071e3]" />
              <p className="text-sm">Select a claim and run the agent to see its findings.</p>
            </div>
          ) : busyClaim === selectedClaim.id ? (
            <div className="flex min-h-64 flex-col items-center justify-center text-sm text-gray-500">
              <RefreshCw size={24} className="mb-3 animate-spin text-[#0071e3]" />
              Reviewing {selectedClaim.claimNumber}: looking up the claim, related claims and the policy...
            </div>
          ) : !selectedRun ? (
            <p className="text-sm text-gray-500">No review yet for {selectedClaim.claimNumber}.</p>
          ) : (
            <div>
              <div className="mb-4 flex flex-wrap items-center justify-between gap-3">
                <h2 className="text-2xl font-semibold tracking-tight">{selectedClaim.claimNumber}</h2>
                {selectedRun.verdict && <VerdictBadge verdict={selectedRun.verdict} />}
              </div>
              <p className="text-sm leading-6 text-gray-700">{selectedRun.summary}</p>

              {selectedRun.reasons.length > 0 && (
                <ul className="mt-4 space-y-2">
                  {selectedRun.reasons.map((reason, i) => (
                    <li key={i} className="rounded-2xl bg-red-50 p-3 text-sm">
                      <span className="mr-2 rounded-full bg-white px-2 py-0.5 text-xs font-semibold text-red-700">{reason.code.replaceAll("_", " ")}</span>
                      {reason.explanation}
                    </li>
                  ))}
                </ul>
              )}

              {selectedRun.citations.length > 0 && (
                <div className="mt-5">
                  <h3 className="mb-2 text-sm font-semibold">Policy passages relied on</h3>
                  <ul className="space-y-2">
                    {selectedRun.citations.map((c) => (
                      <li key={c.label} className="rounded-2xl border border-gray-100 bg-[#fbfbfd] p-3 text-xs leading-5 text-gray-600">
                        <span className="mr-2 font-semibold text-[#0071e3]">{c.label} · page {c.page ?? "?"}</span>
                        {c.text.length > 420 ? `${c.text.slice(0, 420)}...` : c.text}
                      </li>
                    ))}
                  </ul>
                </div>
              )}

              <div className="mt-6 rounded-3xl border border-gray-100 p-4">
                <h3 className="mb-2 flex items-center gap-2 text-sm font-semibold"><ShieldCheck size={16} /> Your decision</h3>
                {selectedRun.humanDecision ? (
                  <p className="text-sm text-gray-600">
                    You {selectedRun.humanDecision === "accepted" ? "accepted" : "overrode"} the agent&apos;s finding.
                    {selectedRun.humanNote ? ` Note: ${selectedRun.humanNote}` : ""}
                  </p>
                ) : (
                  <>
                    <textarea
                      value={note}
                      onChange={(e) => setNote(e.target.value)}
                      placeholder="Optional note for the audit trail"
                      className="mb-3 w-full rounded-2xl border border-gray-200 p-3 text-sm"
                      rows={2}
                    />
                    <div className="flex flex-wrap gap-2">
                      <Button onClick={() => decide("accepted")} className="flex items-center gap-2"><CheckCircle2 size={16} /> Accept finding</Button>
                      <Button variant="secondary" onClick={() => decide("overridden")} className="flex items-center gap-2"><Undo2 size={16} /> Override</Button>
                    </div>
                  </>
                )}
              </div>

              <button type="button" onClick={() => setShowTrail((s) => !s)} className="mt-5 flex items-center gap-1 text-xs font-semibold text-gray-500">
                <ChevronDown size={14} className={showTrail ? "rotate-180" : ""} /> Agent audit trail ({selectedRun.toolCalls?.length ?? "..."} tool calls, {selectedRun.steps} steps, {selectedRun.model})
              </button>
              {showTrail && (
                <ol className="mt-2 space-y-1 text-xs text-gray-600">
                  {selectedRun.toolCalls?.map((call, i) => (
                    <li key={i} className="rounded-xl bg-[#fbfbfd] px-3 py-2 font-mono">
                      {call.step}. {call.tool} ({call.durationMs} ms){call.error ? <span className="text-red-600"> - {call.error}</span> : null}
                    </li>
                  ))}
                </ol>
              )}
            </div>
          )}
        </section>
      </div>
    </AppShell>
  );
}

function VerdictBadge({ verdict }: { verdict: "flagged" | "no_issues" }) {
  return verdict === "flagged" ? (
    <span data-testid="verdict" className="flex items-center gap-1 rounded-full bg-red-100 px-3 py-1 text-xs font-semibold text-red-700"><Flag size={12} /> Flagged</span>
  ) : (
    <span data-testid="verdict" className="flex items-center gap-1 rounded-full bg-emerald-100 px-3 py-1 text-xs font-semibold text-emerald-700"><CheckCircle2 size={12} /> No issues</span>
  );
}

function Stat({ label, value, tone }: { label: string; value: number; tone: string }) {
  return (
    <div className="rounded-[2rem] border border-white/80 bg-white p-5 shadow-sm">
      <p className="text-xs font-medium text-gray-500">{label}</p>
      <p className={`mt-1 text-3xl font-semibold ${tone}`}>{value}</p>
    </div>
  );
}
