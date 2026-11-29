import { API_BASE_URL } from "./config";

export type SourceChunk = {
  chunkId: string;
  chunkIndex: number;
  sourcePage: string | null;
  content: string;
  /** Label the answer uses for this chunk, e.g. "C2". */
  label: string;
  /** False when the answer cited nothing and all retrieved chunks are shown instead. */
  cited: boolean;
};

export type AskQuestionResponse = {
  answer: string;
  sources: SourceChunk[];
  /** Stored chat turn id, for feedback. Null when the app abstained. */
  chatId?: string | null;
};

export async function askDocumentQuestion(
  documentId: string,
  question: string,
  token: string
) {
  const response = await fetch(`${API_BASE_URL}/Chat/ask`, {
    method: "POST",
    headers: {
      "Content-Type": "application/json",
      Authorization: `Bearer ${token}`,
    },
    body: JSON.stringify({
      documentId,
      question,
    }),
  });

  if (!response.ok) {
    const message = await response.text();
    throw new Error(message || "Unable to ask document question.");
  }

  return (await response.json()) as AskQuestionResponse;
}
/** Thumbs up/down on an answer; thumbs-down answers become evaluation candidates. */
export async function sendFeedback(chatId: string, rating: "up" | "down", token: string) {
  const response = await fetch(`${API_BASE_URL}/Chat/${chatId}/feedback`, {
    method: "POST",
    headers: { Authorization: `Bearer ${token}`, "Content-Type": "application/json" },
    body: JSON.stringify({ rating }),
  });
  if (!response.ok) throw new Error("Unable to save feedback.");
}

export type ChatHistoryItem = {
  id: string;
  documentId: string;
  question: string;
  answer: string;
  createdAt: string;
};

export async function getChatHistory(documentId: string, token: string) {
  const response = await fetch(`${API_BASE_URL}/Chat/history/${documentId}`, {
    headers: {
      Authorization: `Bearer ${token}`,
    },
  });

  if (!response.ok) {
    throw new Error("Unable to load chat history.");
  }

  return (await response.json()) as ChatHistoryItem[];
}