/** Minimal OpenAI-compatible chat types (NVIDIA's API speaks this format). */
export interface ToolCall {
  id: string;
  type: "function";
  function: { name: string; arguments: string };
}

export type Message =
  | { role: "system" | "user"; content: string }
  | { role: "assistant"; content: string | null; tool_calls?: ToolCall[] }
  | { role: "tool"; tool_call_id: string; content: string };

export interface LlmReply {
  content: string | null;
  toolCalls: ToolCall[];
  inputTokens?: number;
  outputTokens?: number;
}

/**
 * The LLM provider kept rate limiting after every retry. This is an expected, temporary condition, so it
 * gets its own type: the HTTP layer answers 503 with Retry-After instead of a generic 500.
 */
export class LlmRateLimitError extends Error {
  constructor(readonly attempts: number, readonly retryAfterSeconds: number) {
    super(`LLM rate limited (HTTP 429) after ${attempts} attempts`);
    this.name = "LlmRateLimitError";
  }
}

export interface LlmClient {
  readonly model: string;
  chat(messages: Message[], tools: unknown[]): Promise<LlmReply>;
}

/**
 * NVIDIA-hosted model with tool calling. Rate limits (429) are expected on shared API keys, so they are
 * retried patiently: honour Retry-After when present, otherwise exponential backoff with jitter capped
 * at 30 s, up to 6 attempts. Other 5xx are retried too; other 4xx fail immediately.
 */
export class NvidiaLlmClient implements LlmClient {
  static readonly maxAttempts = 6;

  constructor(
    private readonly apiKey: string,
    readonly model: string,
    private readonly url: string,
  ) {}

  async chat(messages: Message[], tools: unknown[]): Promise<LlmReply> {
    for (let attempt = 1; ; attempt++) {
      let response: Response;
      try {
        response = await fetch(this.url, {
          method: "POST",
          headers: { Authorization: `Bearer ${this.apiKey}`, "Content-Type": "application/json" },
          body: JSON.stringify({ model: this.model, messages, tools, tool_choice: "auto", temperature: 0, max_tokens: 2048 }),
          signal: AbortSignal.timeout(90_000),
        });
      } catch (error) {
        // Network error or timeout: transient.
        if (attempt >= NvidiaLlmClient.maxAttempts) throw error;
        await sleep(backoffMs(attempt));
        continue;
      }

      if (response.status === 429 || response.status >= 500) {
        const waitMs = retryAfterMs(response.headers.get("retry-after")) ?? backoffMs(attempt);
        if (attempt >= NvidiaLlmClient.maxAttempts) {
          if (response.status === 429) throw new LlmRateLimitError(attempt, Math.ceil(waitMs / 1000));
          throw new Error(`LLM HTTP ${response.status} after ${attempt} attempts`);
        }
        await sleep(waitMs);
        continue;
      }
      if (!response.ok) throw new Error(`LLM HTTP ${response.status}: ${await response.text()}`);

      const body = (await response.json()) as {
        choices: { message: { content: string | null; tool_calls?: ToolCall[] } }[];
        usage?: { prompt_tokens?: number; completion_tokens?: number };
      };
      const message = body.choices[0]?.message;
      return {
        content: message?.content ?? null,
        toolCalls: message?.tool_calls ?? [],
        inputTokens: body.usage?.prompt_tokens,
        outputTokens: body.usage?.completion_tokens,
      };
    }
  }
}

const sleep = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms));

/** 2 s, 4 s, 8 s, ... capped at 30 s, plus up to 1 s of jitter so parallel callers spread out. */
export function backoffMs(attempt: number): number {
  return Math.min(30_000, 1000 * 2 ** attempt) + Math.random() * 1000;
}

/** Retry-After in seconds or as an HTTP date; null when absent or unusable. Capped at 60 s. */
export function retryAfterMs(header: string | null): number | null {
  if (!header) return null;
  const seconds = Number(header);
  const ms = Number.isFinite(seconds) ? seconds * 1000 : Date.parse(header) - Date.now();
  return Number.isFinite(ms) && ms >= 0 ? Math.min(ms, 60_000) : null;
}
