import assert from "node:assert/strict";
import { test } from "node:test";
import { allPagesCovered, firstHitRank, hitAtK, mean, parsePages, percentile, reciprocalRank } from "./metrics.ts";

test("parsePages reads single pages, ranges and unknown values", () => {
  assert.deepEqual(parsePages("3"), [3]);
  assert.deepEqual(parsePages("1-2"), [1, 2]);
  assert.deepEqual(parsePages(" 2 - 4 "), [2, 3, 4]);
  assert.deepEqual(parsePages("Unknown"), []);
  assert.deepEqual(parsePages(null), []);
});

test("firstHitRank finds the first chunk whose page range overlaps the expected pages", () => {
  assert.equal(firstHitRank(["3", "1-2", "1"], [2]), 2);
  assert.equal(firstHitRank(["1"], [1]), 1);
  assert.equal(firstHitRank(["3"], [1]), null);
  assert.equal(firstHitRank([], [1]), null);
});

test("hitAtK and reciprocalRank", () => {
  assert.equal(hitAtK(2, 1), false);
  assert.equal(hitAtK(2, 3), true);
  assert.equal(hitAtK(null, 5), false);
  assert.equal(reciprocalRank(1), 1);
  assert.equal(reciprocalRank(4), 0.25);
  assert.equal(reciprocalRank(null), 0);
});

test("allPagesCovered needs every expected page within the first k chunks", () => {
  assert.equal(allPagesCovered(["1", "2-3"], [1, 2], 2), true);
  assert.equal(allPagesCovered(["1", "2-3"], [1, 2], 1), false);
});

test("mean and percentile", () => {
  assert.equal(mean([1, 2, 3]), 2);
  assert.ok(Number.isNaN(mean([])));
  assert.equal(percentile([5, 1, 3, 2, 4], 50), 3);
  assert.equal(percentile([5, 1, 3, 2, 4], 95), 5);
});
