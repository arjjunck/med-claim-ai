import { proxy } from "@/server/proxy";

export const dynamic = "force-dynamic";

const handler = (request: Request) => proxy(request, process.env.AGENT_UPSTREAM ?? "http://localhost:3001", "Agent");
export { handler as GET, handler as POST, handler as PUT, handler as PATCH, handler as DELETE };
