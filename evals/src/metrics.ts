/**
 * Retrieval metrics checked against page numbers, so they need no LLM and are deterministic.
 * A retrieved chunk "hits" when its page range overlaps the pages that contain the answer.
 */

/** Parses the API's SourcePage values: "3" -> [3], "1-2" -> [1, 2], "Unknown" -> []. */
export function parsePages(sourcePage: string | null | undefined): number[] {
  const match = /^\s*(\d+)\s*(?:-\s*(\d+))?\s*$/.exec(sourcePage ?? "");
  if (!match) return [];
  const start = Number(match[1]);
  const end = match[2] ? Number(match[2]) : start;
  const pages: number[] = [];
  for (let page = start; page <= end; page++) pages.push(page);
  return pages;
}

const overlaps = (pages: number[], expected: number[]) => pages.some((page) => expected.includes(page));

/** 1-based rank of the first retrieved chunk that overlaps an expected page, or null if none does. */
export function firstHitRank(retrievedPages: string[], expectedPages: number[]): number | null {
  const index = retrievedPages.findIndex((sourcePage) => overlaps(parsePages(sourcePage), expectedPages));
  return index === -1 ? null : index + 1;
}

/** Did any of the first k chunks hit? */
export const hitAtK = (rank: number | null, k: number) => rank !== null && rank <= k;

/** Reciprocal rank: 1 for a hit at rank 1, 1/2 at rank 2, 0 for no hit. Averaged over items it is MRR. */
export const reciprocalRank = (rank: number | null) => (rank === null ? 0 : 1 / rank);

/** Are all expected pages covered by the first k chunks? Matters for multi-page questions. */
export function allPagesCovered(retrievedPages: string[], expectedPages: number[], k: number): boolean {
  const covered = new Set(retrievedPages.slice(0, k).flatMap(parsePages));
  return expectedPages.every((page) => covered.has(page));
}

export const mean = (values: number[]) => (values.length === 0 ? Number.NaN : values.reduce((a, b) => a + b, 0) / values.length);

export function percentile(values: number[], p: number): number {
  if (values.length === 0) return Number.NaN;
  const sorted = [...values].sort((a, b) => a - b);
  const index = Math.min(sorted.length - 1, Math.max(0, Math.ceil((p / 100) * sorted.length) - 1));
  return sorted[index]!;
}
