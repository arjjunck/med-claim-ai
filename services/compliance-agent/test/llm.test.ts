import assert from "node:assert/strict";
import { test } from "node:test";
import { backoffMs, retryAfterMs } from "../src/agent/llm.ts";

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
