import assert from "node:assert/strict";
import { test } from "node:test";
import { backoffMs, LlmRateLimitError, NvidiaLlmClient, retryAfterMs } from "../src/agent/llm.ts";

test("backoff grows exponentially and is capped at about 30 s", () => {
  assert.ok(backoffMs(1) >= 2000 && backoffMs(1) < 3000);
  assert.ok(backoffMs(3) >= 8000 && backoffMs(3) < 9000);
  assert.ok(backoffMs(10) >= 30_000 && backoffMs(10) < 31_000);
});

test("Retry-After is honoured in seconds or as a date, capped, and ignored when invalid", () => {
  assert.equal(retryAfterMs("5"), 5000);
  assert.equal(retryAfterMs("600"), 60_000);
  assert.equal(retryAfterMs(null), null);
  assert.equal(retryAfterMs("soon"), null);
  const inTenSeconds = new Date(Date.now() + 10_000).toUTCString();
  const parsed = retryAfterMs(inTenSeconds)!;
  assert.ok(parsed > 8000 && parsed <= 10_000);
});

test("rate limiting that outlasts every retry raises LlmRateLimitError with a Retry-After hint", async () => {
  const realFetch = globalThis.fetch;
  const realSetTimeout = globalThis.setTimeout;
  let calls = 0;
  globalThis.fetch = (async () => {
    calls++;
    return new Response("slow down", { status: 429, headers: { "retry-after": "7" } });
  }) as typeof fetch;
  // Skip the real waits.
  globalThis.setTimeout = ((fn: () => void) => realSetTimeout(fn, 0)) as typeof setTimeout;
  try {
    const client = new NvidiaLlmClient("key", "model", "http://llm.test/chat");
    await assert.rejects(client.chat([{ role: "user", content: "hi" }], []), (error: unknown) => {
      assert.ok(error instanceof LlmRateLimitError);
      assert.equal(error.attempts, NvidiaLlmClient.maxAttempts);
      assert.equal(error.retryAfterSeconds, 7);
      return true;
    });
    assert.equal(calls, NvidiaLlmClient.maxAttempts);
  } finally {
    globalThis.fetch = realFetch;
    globalThis.setTimeout = realSetTimeout;
  }
});
