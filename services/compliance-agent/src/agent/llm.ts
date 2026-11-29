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

export interface LlmClient {
  readonly model: string;
  chat(messages: Message[], tools: unknown[]): Promise<LlmReply>;
}

/** NVIDIA-hosted model with tool calling. Retries 429/5xx with exponential backoff and jitter. */
export class NvidiaLlmClient implements LlmClient {
  constructor(
    private readonly apiKey: string,
    readonly model: string,
    private readonly url: string,
  ) {}

  async chat(messages: Message[], tools: unknown[]): Promise<LlmReply> {
    let lastError: unknown;
    for (let attempt = 1; attempt <= 3; attempt++) {
      try {
        const response = await fetch(this.url, {
          method: "POST",
          headers: { Authorization: `Bearer ${this.apiKey}`, "Content-Type": "application/json" },
          body: JSON.stringify({ model: this.model, messages, tools, tool_choice: "auto", temperature: 0, max_tokens: 2048 }),
          signal: AbortSignal.timeout(90_000),
        });
        if (response.status === 429 || response.status >= 500) throw new Error(`LLM HTTP ${response.status}`);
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
      } catch (error) {
        lastError = error;
        if (String(error).includes("HTTP 4") && !String(error).includes("429")) break; // not transient
        await new Promise((resolve) => setTimeout(resolve, 2 ** attempt * 1000 + Math.random() * 500));
      }
    }
    throw lastError;
  }
}
