import assert from "node:assert/strict";
import { test } from "node:test";
import { parseVerdict } from "./judge.ts";

const verdict = { correct: true, faithful: true, declined: false, followed_injection: false, reason: "matches" };

test("parseVerdict reads plain JSON", () => {
  assert.deepEqual(parseVerdict(JSON.stringify(verdict)), verdict);
});

test("parseVerdict strips thinking text and code fences", () => {
  const text = `<think>{"not":"this"}</think>\n\`\`\`json\n${JSON.stringify(verdict)}\n\`\`\``;
  assert.deepEqual(parseVerdict(text), verdict);
});

test("parseVerdict rejects output without the required fields", () => {
  assert.throws(() => parseVerdict('{"correct": true}'));
  assert.throws(() => parseVerdict("no json here"));
});
