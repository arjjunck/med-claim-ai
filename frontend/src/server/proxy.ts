/**
 * Runtime reverse proxy used by app/api and app/agent. The upstream is read per request from the
 * environment (API_UPSTREAM / AGENT_UPSTREAM), so one image works in Docker Compose and in Azure without
 * rebuilding (as the nginx template did). Request and response bodies are streamed, so PDF uploads and
 * server-sent events (/api/chat/ask/stream) pass through without buffering.
 */
const HOP_BY_HOP = new Set(["connection", "keep-alive", "transfer-encoding", "upgrade", "host", "content-length"]);

export async function proxy(request: Request, upstream: string | undefined, prefix: string): Promise<Response> {
  if (!upstream) return new Response(`${prefix} upstream is not configured`, { status: 502 });

  const url = new URL(request.url);
  const target = new URL(url.pathname + url.search, upstream);

  const headers = new Headers();
  request.headers.forEach((value, key) => {
    if (!HOP_BY_HOP.has(key.toLowerCase())) headers.set(key, value);
  });
  headers.set("x-forwarded-host", url.host);
  headers.set("x-forwarded-proto", url.protocol.replace(":", ""));

  const hasBody = request.method !== "GET" && request.method !== "HEAD";
  const response = await fetch(target, {
    method: request.method,
    headers,
    body: hasBody ? request.body : undefined,
    // Required by Node's fetch to stream a request body.
    ...(hasBody ? { duplex: "half" } : {}),
    redirect: "manual",
    cache: "no-store",
  } as RequestInit);

  const responseHeaders = new Headers(response.headers);
  responseHeaders.delete("content-encoding"); // fetch already decoded the body
  responseHeaders.delete("content-length");
  return new Response(response.body, { status: response.status, statusText: response.statusText, headers: responseHeaders });
}
