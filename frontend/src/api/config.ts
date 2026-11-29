// Same origin by default: the Next.js server proxies /api to the .NET API and /agent to the
// compliance agent (app/api and app/agent route handlers). Override for a separate API host.
export const API_BASE_URL = process.env.NEXT_PUBLIC_API_BASE_URL ?? "/api";
export const AGENT_BASE_URL = process.env.NEXT_PUBLIC_AGENT_BASE_URL ?? "/agent";
