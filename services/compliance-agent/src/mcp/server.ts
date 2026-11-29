/**
 * MCP server (stdio) exposing the compliance tools to any MCP client, for example Claude Desktop.
 * It reuses the agent's tool implementations, so tenancy (row-level security), Zod validation and the
 * audit trail are the same as over HTTP. Acts as the user whose JWT is in MEDICLAIM_TOKEN.
 * stdout carries the protocol; logs go to stderr.
 */
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { StdioServerTransport } from "@modelcontextprotocol/sdk/server/stdio.js";
import { z } from "zod";
import { reviewClaim } from "../agent/agent.js";
import { PostgresAuditSink } from "../agent/audit.js";
import { NvidiaLlmClient } from "../agent/llm.js";
import { verifyToken } from "../auth.js";
import { loadConfig } from "../config.js";
import { Database } from "../db.js";
import { findRelatedClaims, getClaim, searchPolicy, type ToolContext } from "../tools/tools.js";

async function main() {
  const config = loadConfig();
  const token = process.env.MEDICLAIM_TOKEN;
  if (!token) throw new Error("Set MEDICLAIM_TOKEN to a MediClaim JWT (sign in through the API to get one).");
  const principal = await verifyToken(token, config);
  const db = Database.connect(config.databaseUrl);
  const context = (policyDocumentId = ""): ToolContext => ({ db, principal, apiUrl: config.apiUrl, policyDocumentId, seenLabels: new Set() });
  const asText = (value: unknown) => ({ content: [{ type: "text" as const, text: JSON.stringify(value, null, 2) }] });
  const fail = (error: unknown) => ({ isError: true, content: [{ type: "text" as const, text: error instanceof Error ? error.message : String(error) }] });

  const server = new McpServer({ name: "mediclaim-compliance", version: "0.1.0" });

  server.registerTool("get_claim", {
    title: "Get claim",
    description: getClaim.description,
    inputSchema: { claim_id: z.uuid() },
  }, async (args) => {
    try { return asText(await getClaim.run(getClaim.input.parse(args), context())); } catch (e) { return fail(e); }
  });

  server.registerTool("find_related_claims", {
    title: "Find related claims",
    description: findRelatedClaims.description,
    inputSchema: { claim_id: z.uuid() },
  }, async (args) => {
    try { return asText(await findRelatedClaims.run(findRelatedClaims.input.parse(args), context())); } catch (e) { return fail(e); }
  });

  server.registerTool("search_policy", {
    title: "Search policy",
    description: searchPolicy.description,
    inputSchema: { policy_document_id: z.uuid(), query: z.string().min(3).max(300) },
  }, async ({ policy_document_id, query }) => {
    try { return asText(await searchPolicy.run(searchPolicy.input.parse({ query }), context(policy_document_id))); } catch (e) { return fail(e); }
  });

  server.registerTool("review_claim", {
    title: "Review claim",
    description: "Run the compliance agent on a claim against a policy. Returns flagged or no_issues with reasons and policy citations. It never approves a claim; the run is recorded in the audit trail.",
    inputSchema: { claim_id: z.uuid(), policy_document_id: z.uuid() },
  }, async ({ claim_id, policy_document_id }) => {
    try {
      const outcome = await reviewClaim({
        db,
        llm: new NvidiaLlmClient(config.nvidiaApiKey, config.model, config.chatUrl),
        audit: new PostgresAuditSink(db),
        apiUrl: config.apiUrl,
        maxSteps: config.maxSteps,
      }, principal, claim_id, policy_document_id);
      return asText(outcome);
    } catch (e) { return fail(e); }
  });

  await server.connect(new StdioServerTransport());
  console.error(`mediclaim-compliance MCP server ready (organisation ${principal.organisationId})`);
}

main().catch((error) => {
  console.error(error);
  process.exit(1);
});
