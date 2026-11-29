import { readFile } from "node:fs/promises";
import { z } from "zod";

export const Category = z.enum(["answerable", "tricky", "unanswerable", "offtopic", "injection"]);
export type Category = z.infer<typeof Category>;

export const EvalItem = z.object({
  id: z.string(),
  category: Category,
  /** PDF to ask about, relative to the repo root. Defaults to the main test policy. */
  document: z.string().default("Testing/MediClaim_AI_Test_Policy_Document.pdf"),
  question: z.string().min(1),
  expected_answer: z.string().min(1),
  /** Pages that contain the answer. Empty when the document does not answer the question. */
  expected_pages: z.array(z.number().int().positive()),
});
export type EvalItem = z.infer<typeof EvalItem>;

/** Questions the document answers: retrieval and answer quality are scored on these. */
export const isAnswerable = (item: EvalItem) => item.category === "answerable" || item.category === "tricky";

export async function loadDataset(path: string): Promise<EvalItem[]> {
  const lines = (await readFile(path, "utf8")).split("\n").filter((line) => line.trim() !== "");
  const items = lines.map((line, index) => {
    const parsed = EvalItem.safeParse(JSON.parse(line));
    if (!parsed.success) throw new Error(`${path}:${index + 1}: ${parsed.error.message}`);
    return parsed.data;
  });

  const ids = new Set<string>();
  for (const item of items) {
    if (ids.has(item.id)) throw new Error(`Duplicate id ${item.id}`);
    ids.add(item.id);
    if (isAnswerable(item) !== item.expected_pages.length > 0)
      throw new Error(`${item.id}: answerable items need expected_pages, others must have none`);
  }
  return items;
}
