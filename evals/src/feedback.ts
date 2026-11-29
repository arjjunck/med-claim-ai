/**
 * Feedback loop: turns thumbs-down answers into DRAFT evaluation questions.
 *
 *   API_URL=... EVAL_EMAIL=... EVAL_PASSWORD=... npm run feedback:export
 *
 * Writes datasets/candidates_from_feedback.jsonl. Each line needs a human to write the correct
 * expected_answer and check expected_pages (pre-filled from the pages the bad answer cited) before it
 * is moved into policy_qa.jsonl. Candidates are never added to the scored dataset automatically.
 */
import { writeFile } from "node:fs/promises";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { z } from "zod";
import { parsePages } from "./metrics.ts";

const root = join(dirname(fileURLToPath(import.meta.url)), "..");
const apiUrl = process.env.API_URL ?? "http://localhost:5050";
const email = process.env.EVAL_EMAIL;
const password = process.env.EVAL_PASSWORD;
if (!email || !password) throw new Error("Set EVAL_EMAIL and EVAL_PASSWORD for the account whose feedback to export.");

const Negative = z.array(z.object({
  chatId: z.string(),
  question: z.string(),
  answer: z.string(),
  feedbackComment: z.string().nullable(),
  citedPages: z.array(z.string().nullable()),
}));

const login = await fetch(`${apiUrl}/api/auth/login`, {
  method: "POST",
  headers: { "Content-Type": "application/json" },
  body: JSON.stringify({ email, password }),
});
if (!login.ok) throw new Error(`login failed: ${login.status}`);
const { token } = (await login.json()) as { token: string };

const response = await fetch(`${apiUrl}/api/chat/feedback/negative`, { headers: { Authorization: `Bearer ${token}` } });
if (!response.ok) throw new Error(`feedback export failed: ${response.status}`);
const items = Negative.parse(await response.json());

const lines = items.map((item) => JSON.stringify({
  id: `fb-${item.chatId.slice(0, 8)}`,
  category: "answerable",
  question: item.question,
  expected_answer: "TODO: write the correct answer",
  expected_pages: [...new Set(item.citedPages.flatMap((p) => parsePages(p)))],
  review_notes: { bad_answer: item.answer, user_comment: item.feedbackComment },
}));
const path = join(root, "datasets/candidates_from_feedback.jsonl");
await writeFile(path, lines.join("\n") + (lines.length ? "\n" : ""));
console.log(`Wrote ${lines.length} candidate(s) to ${path}. Review each before moving it into policy_qa.jsonl.`);
