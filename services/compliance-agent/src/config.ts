/** Environment-driven configuration. Required values fail fast at start-up. */
function required(name: string): string {
  const value = process.env[name];
  if (!value) throw new Error(`Missing required environment variable ${name}`);
  return value;
}

export interface Config {
  port: number;
  /** Optional: without it, node-postgres reads PGHOST, PGUSER, PGPASSWORD, PGDATABASE, PGPORT. */
  databaseUrl: string | undefined;
  jwtKey: string;
  jwtIssuer: string;
  jwtAudience: string;
  /** Base URL of the .NET API, used for policy search (its RAG pipeline). */
  apiUrl: string;
  nvidiaApiKey: string;
  chatUrl: string;
  model: string;
  /** Hard cap on LLM turns per review. */
  maxSteps: number;
}

export function loadConfig(): Config {
  return {
    port: Number(process.env.PORT ?? 3001),
    databaseUrl: process.env.DATABASE_URL || undefined,
    jwtKey: required("JWT_KEY"),
    jwtIssuer: process.env.JWT_ISSUER ?? "MediClaimAI",
    jwtAudience: process.env.JWT_AUDIENCE ?? "MediClaimAIUsers",
    apiUrl: process.env.MEDICLAIM_API_URL ?? "http://localhost:5050",
    nvidiaApiKey: required("NVIDIA_API_KEY"),
    chatUrl: process.env.NVIDIA_CHAT_URL ?? "https://integrate.api.nvidia.com/v1/chat/completions",
    model: process.env.AGENT_MODEL ?? "nvidia/nemotron-3.5-lightning-30b-a3b",
    maxSteps: Number(process.env.AGENT_MAX_STEPS ?? 8),
  };
}
