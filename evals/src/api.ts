import { openAsBlob } from "node:fs";
import { basename } from "node:path";
import { setTimeout as sleep } from "node:timers/promises";
import { z } from "zod";

const AuthResponse = z.object({ token: z.string() });
const UploadResponse = z.object({ id: z.string(), chunkCount: z.number() });
const DocumentResponse = z.object({
  chunks: z.array(z.object({ id: z.string(), chunkIndex: z.number(), sourcePage: z.string().nullable(), content: z.string() })),
});
export const AskResponse = z.object({
  answer: z.string(),
  sources: z.array(z.object({ chunkId: z.string(), chunkIndex: z.number(), sourcePage: z.string().nullable(), content: z.string() })),
});
export type AskResponse = z.infer<typeof AskResponse>;

/** Thin client for the MediClaim API. Waits and retries on 429 so a full eval run survives rate limits. */
export class MediClaimApi {
  private token = "";

  /** The signed-in user's JWT, for calling other services (the compliance agent) as the same user. */
  get bearerToken(): string {
    return this.token;
  }

  constructor(private readonly baseUrl: string) {}

  private async request(path: string, init: RequestInit, attempt = 1): Promise<Response> {
    const headers = new Headers(init.headers);
    if (this.token) headers.set("Authorization", `Bearer ${this.token}`);
    const response = await fetch(`${this.baseUrl}${path}`, { ...init, headers });

    if (response.status === 429 && attempt <= 5) {
      const waitSeconds = Number(response.headers.get("retry-after") ?? "10");
      console.warn(`  429 from ${path}; waiting ${waitSeconds}s (attempt ${attempt})`);
      await sleep(waitSeconds * 1000);
      return this.request(path, init, attempt + 1);
    }
    if (!response.ok) throw new Error(`${init.method ?? "GET"} ${path} -> ${response.status}: ${await response.text()}`);
    return response;
  }

  private json = (body: unknown): RequestInit => ({
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
  });

  /** Registers a throwaway user for this run and signs in as it. */
  async signInAsNewUser(): Promise<void> {
    const suffix = `${Date.now()}-${Math.random().toString(36).slice(2, 8)}`;
    const email = `eval-${suffix}@example.test`;
    const password = `Eval-${crypto.randomUUID()}-A1!`;
    await this.request("/api/auth/register", this.json({ fullName: "Eval Runner", email, password }));
    const auth = AuthResponse.parse(await (await this.request("/api/auth/login", this.json({ email, password }))).json());
    this.token = auth.token;
  }

  async uploadPdf(path: string) {
    const form = new FormData();
    form.append("file", await openAsBlob(path, { type: "application/pdf" }), basename(path));
    return UploadResponse.parse(await (await this.request("/api/documents/upload", { method: "POST", body: form })).json());
  }

  /** Full text of the document's first chunks (the API returns up to 5), keyed by chunk id. */
  async chunkTexts(documentId: string): Promise<Map<string, string>> {
    const document = DocumentResponse.parse(await (await this.request(`/api/documents/${documentId}`, { method: "GET" })).json());
    return new Map(document.chunks.map((chunk) => [chunk.id, chunk.content]));
  }

  /** Uploads claims as CSV; returns claim ids in CSV row order. */
  async uploadClaimsCsv(csv: string): Promise<string[]> {
    const form = new FormData();
    form.append("file", new Blob([csv], { type: "text/csv" }), "claims.csv");
    const body = (await (await this.request("/api/claims/upload", { method: "POST", body: form })).json()) as { claims: { id: string }[] };
    return body.claims.map((c) => c.id);
  }

  async ask(documentId: string, question: string): Promise<{ response: AskResponse; latencyMs: number }> {
    const started = performance.now();
    const raw = await (await this.request("/api/chat/ask", this.json({ documentId, question }))).json();
    return { response: AskResponse.parse(raw), latencyMs: performance.now() - started };
  }
}
