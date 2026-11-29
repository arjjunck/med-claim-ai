import { ApiProperty, ApiPropertyOptional } from "@nestjs/swagger";

export class ReviewClaimRequest {
  @ApiProperty({ format: "uuid", description: "Policy document the claim is checked against" })
  policyDocumentId!: string;
}

export class ReasonDto {
  @ApiProperty({ enum: ["duplicate_claim", "repeated_claims", "amount_above_limit", "dental_review_threshold", "excluded_service", "not_covered", "missing_referral_or_justification", "unregistered_provider", "other"] })
  code!: string;
  @ApiProperty() explanation!: string;
}

export class CitationDto {
  @ApiProperty({ example: "P2" }) label!: string;
  @ApiPropertyOptional({ nullable: true, type: String }) page!: string | null;
  @ApiProperty() text!: string;
}

export class ReviewResponse {
  @ApiProperty({ format: "uuid" }) runId!: string;
  @ApiProperty({ enum: ["flagged", "no_issues"], description: "The agent never approves; a human decides." }) verdict!: string;
  @ApiProperty() summary!: string;
  @ApiProperty({ type: [ReasonDto] }) reasons!: ReasonDto[];
  @ApiProperty({ type: [CitationDto] }) citations!: CitationDto[];
  @ApiProperty() steps!: number;
  @ApiProperty({ description: "True when the agent did not decide and the claim was flagged automatically" }) failSafe!: boolean;
  @ApiProperty() model!: string;
}

export class DecisionRequest {
  @ApiProperty({ enum: ["accepted", "overridden"], description: "Human reviewer accepts or overrides the agent's verdict" })
  decision!: "accepted" | "overridden";
  @ApiPropertyOptional() note?: string;
}

export class ToolCallDto {
  @ApiProperty() step!: number;
  @ApiProperty() tool!: string;
  @ApiProperty({ type: Object }) input!: unknown;
  @ApiPropertyOptional({ type: Object, nullable: true }) output!: unknown;
  @ApiPropertyOptional({ nullable: true, type: String }) error!: string | null;
  @ApiProperty() durationMs!: number;
}

export class RunDto {
  @ApiProperty({ format: "uuid" }) id!: string;
  @ApiProperty({ format: "uuid" }) claimId!: string;
  @ApiProperty({ enum: ["running", "completed", "failed"] }) status!: string;
  @ApiPropertyOptional({ enum: ["flagged", "no_issues"], nullable: true }) verdict!: string | null;
  @ApiPropertyOptional({ nullable: true, type: String }) summary!: string | null;
  @ApiProperty({ type: [ReasonDto] }) reasons!: ReasonDto[];
  @ApiProperty({ type: [CitationDto] }) citations!: CitationDto[];
  @ApiProperty() steps!: number;
  @ApiPropertyOptional({ nullable: true, type: String }) model!: string | null;
  @ApiPropertyOptional({ enum: ["accepted", "overridden"], nullable: true }) humanDecision!: string | null;
  @ApiPropertyOptional({ nullable: true, type: String }) humanNote!: string | null;
  @ApiProperty() createdAt!: string;
  @ApiPropertyOptional({ type: [ToolCallDto] }) toolCalls?: ToolCallDto[];
}
