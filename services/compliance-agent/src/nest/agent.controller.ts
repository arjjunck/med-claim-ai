import { BadRequestException, Body, Controller, Get, Inject, NotFoundException, Param, ParseUUIDPipe, Post, Query, Req, UseGuards } from "@nestjs/common";
import { ApiBearerAuth, ApiOkResponse, ApiOperation, ApiQuery, ApiTags } from "@nestjs/swagger";
import { reviewClaim } from "../agent/agent.js";
import type { AuditSink } from "../agent/audit.js";
import type { LlmClient } from "../agent/llm.js";
import type { Config } from "../config.js";
import type { Database } from "../db.js";
import { AuthGuard, type AuthedRequest } from "./auth.guard.js";
import { DecisionRequest, ReviewClaimRequest, ReviewResponse, RunDto } from "./dto.js";
import { AUDIT, CONFIG, DATABASE, LLM } from "./tokens.js";

const RUN_COLUMNS = `"Id" AS id, "ClaimId" AS "claimId", "Status" AS status, "Verdict" AS verdict, "Summary" AS summary,
  "Reasons" AS reasons, "Citations" AS citations, "Steps" AS steps, "Model" AS model,
  "HumanDecision" AS "humanDecision", "HumanNote" AS "humanNote", "CreatedAt" AS "createdAt"`;

@ApiTags("agent")
@ApiBearerAuth()
@UseGuards(AuthGuard)
@Controller("agent")
export class AgentController {
  constructor(
    @Inject(CONFIG) private readonly config: Config,
    @Inject(DATABASE) private readonly db: Database,
    @Inject(LLM) private readonly llm: LlmClient,
    @Inject(AUDIT) private readonly audit: AuditSink,
  ) {}

  @Post("claims/:claimId/review")
  @ApiOperation({ summary: "Run the compliance agent on a claim. Returns flagged or no_issues; never approves." })
  @ApiOkResponse({ type: ReviewResponse })
  async review(@Req() req: AuthedRequest, @Param("claimId", new ParseUUIDPipe()) claimId: string, @Body() body: ReviewClaimRequest): Promise<ReviewResponse> {
    if (!body?.policyDocumentId || !/^[0-9a-f-]{36}$/i.test(body.policyDocumentId))
      throw new BadRequestException("policyDocumentId (uuid) is required.");
    const principal = req.principal!;
    const owned = await this.db.withTenant(principal.organisationId, (c) =>
      c.query(`SELECT 1 FROM "Claims" WHERE "Id" = $1 AND "UserId" = $2`, [claimId, principal.userId]));
    if (owned.rowCount === 0) throw new NotFoundException("Claim not found.");

    return reviewClaim({ db: this.db, llm: this.llm, audit: this.audit, apiUrl: this.config.apiUrl, maxSteps: this.config.maxSteps },
      principal, claimId, body.policyDocumentId);
  }

  @Get("runs")
  @ApiOperation({ summary: "List agent runs, newest first, optionally for one claim." })
  @ApiQuery({ name: "claimId", required: false })
  @ApiOkResponse({ type: [RunDto] })
  async runs(@Req() req: AuthedRequest, @Query("claimId") claimId?: string): Promise<RunDto[]> {
    const principal = req.principal!;
    const result = await this.db.withTenant(principal.organisationId, (c) =>
      c.query(`SELECT ${RUN_COLUMNS} FROM "AgentRuns" WHERE "UserId" = $1 AND ($2::uuid IS NULL OR "ClaimId" = $2::uuid)
               ORDER BY "CreatedAt" DESC LIMIT 200`, [principal.userId, claimId ?? null]));
    return result.rows;
  }

  @Get("runs/:runId")
  @ApiOperation({ summary: "One run with its full tool-call audit trail." })
  @ApiOkResponse({ type: RunDto })
  async run(@Req() req: AuthedRequest, @Param("runId", new ParseUUIDPipe()) runId: string): Promise<RunDto> {
    const principal = req.principal!;
    return this.db.withTenant(principal.organisationId, async (c) => {
      const run = await c.query(`SELECT ${RUN_COLUMNS} FROM "AgentRuns" WHERE "Id" = $1 AND "UserId" = $2`, [runId, principal.userId]);
      if (run.rowCount === 0) throw new NotFoundException("Run not found.");
      const calls = await c.query(`SELECT "Step" AS step, "Tool" AS tool, "Input" AS input, "Output" AS output, "Error" AS error,
          "DurationMs" AS "durationMs" FROM "AgentToolCalls" WHERE "RunId" = $1 ORDER BY "CreatedAt"`, [runId]);
      return { ...run.rows[0], toolCalls: calls.rows };
    });
  }

  @Post("runs/:runId/decision")
  @ApiOperation({ summary: "Record the human reviewer's decision on the agent's verdict." })
  @ApiOkResponse({ type: RunDto })
  async decide(@Req() req: AuthedRequest, @Param("runId", new ParseUUIDPipe()) runId: string, @Body() body: DecisionRequest): Promise<RunDto> {
    if (body?.decision !== "accepted" && body?.decision !== "overridden")
      throw new BadRequestException('decision must be "accepted" or "overridden".');
    const principal = req.principal!;
    const result = await this.db.withTenant(principal.organisationId, (c) =>
      c.query(`UPDATE "AgentRuns" SET "HumanDecision" = $3, "HumanNote" = $4, "DecidedAt" = now()
               WHERE "Id" = $1 AND "UserId" = $2 AND "Status" = 'completed' RETURNING ${RUN_COLUMNS}`,
        [runId, principal.userId, body.decision, body.note?.slice(0, 2000) ?? null]));
    if (result.rowCount === 0) throw new NotFoundException("Completed run not found.");
    return result.rows[0];
  }
}

@Controller("agent/health")
export class HealthController {
  @Get()
  health() {
    return { status: "ok" };
  }
}
