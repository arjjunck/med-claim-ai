import { defineConfig, devices } from "@playwright/test";

/**
 * Runs against an already running stack (docker compose up), default http://localhost:8080.
 * These tests call the real NVIDIA models (embeddings, answers, the agent), so they are slow and
 * need NVIDIA_API_KEY configured for the API and agent containers.
 */
export default defineConfig({
  testDir: "tests",
  timeout: 180_000,
  expect: { timeout: 90_000 },
  fullyParallel: false,
  workers: 1,
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [["github"], ["html", { open: "never" }]] : "list",
  use: {
    baseURL: process.env.E2E_BASE_URL ?? "http://localhost:8080",
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
  },
  projects: [{ name: "chromium", use: { ...devices["Desktop Chrome"] } }],
});
