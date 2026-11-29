import { expect, test, type Page } from "@playwright/test";
import { join } from "node:path";

const policyPdf = join(__dirname, "../../Testing/MediClaim_AI_Test_Policy_Document.pdf");
const claimsCsv = join(__dirname, "../fixtures/claims.csv");

async function registerNewUser(page: Page) {
  const id = `${Date.now()}-${Math.random().toString(36).slice(2, 7)}`;
  await page.goto("/register");
  await page.getByPlaceholder("Your name").fill("E2E Tester");
  await page.getByPlaceholder("you@example.com").fill(`e2e-${id}@example.test`);
  await page.getByPlaceholder("Password").fill(`E2e-${id}-Pass1!`);
  await page.getByRole("button", { name: "Create account" }).click();
  await expect(page).toHaveURL(/\/dashboard$/);
}

/** Uploads the test policy and waits for the server's confirmation (not just the file preview). */
async function uploadPolicy(page: Page) {
  await page.goto("/documents");
  await page.locator('input[type="file"][accept="application/pdf"]').setInputFiles(policyPdf);
  await page.getByRole("button", { name: "Continue Upload" }).click();
  await expect(page.getByText("PDF uploaded successfully")).toBeVisible();
}

test.describe.configure({ mode: "serial" });

test("protected pages redirect to login when signed out", async ({ page }) => {
  await page.goto("/review");
  await expect(page).toHaveURL(/\/login$/);
});

test("register, upload a policy, ask a cited question and rate the answer", async ({ page }) => {
  await registerNewUser(page);

  await uploadPolicy(page);

  await page.goto("/chat");
  const input = page.getByPlaceholder("Ask a question from the uploaded document...");
  await expect(input).toBeEnabled();
  await input.fill("Is teeth whitening covered?");
  await input.press("Enter");

  // The answer cites a chunk label like [C1] and shows its source page.
  await expect(page.getByText(/\[C\d+\]/).first()).toBeVisible();
  await expect(page.getByText(/excluded/i).first()).toBeVisible();

  await page.getByRole("button", { name: "Helpful", exact: true }).first().click();
  await expect(page.getByRole("button", { name: "Helpful", exact: true }).first()).toHaveAttribute("aria-pressed", "true");
});

test("off-topic questions are declined without sources", async ({ page }) => {
  await registerNewUser(page);
  await uploadPolicy(page);

  await page.goto("/chat");
  const input = page.getByPlaceholder("Ask a question from the uploaded document...");
  await expect(input).toBeEnabled();
  await input.fill("What is the capital of France?");
  await input.press("Enter");
  await expect(page.getByText("could not find enough relevant information")).toBeVisible();
});

test("the compliance agent flags an excluded claim and a reviewer accepts it", async ({ page }) => {
  await registerNewUser(page);

  await uploadPolicy(page);

  await page.goto("/claims");
  await page.locator('input[type="file"][accept=".csv,text/csv"]').setInputFiles(claimsCsv);
  await page.getByRole("button", { name: "Analyse Claims" }).click();
  await expect(page.getByText("E2E-1").first()).toBeVisible();

  await page.goto("/review");
  await page.getByRole("button", { name: "Review", exact: true }).first().click();
  await expect(page.getByText("Flagged").first()).toBeVisible();
  await expect(page.getByText("Policy passages relied on")).toBeVisible();
  // The agent only ever flags or reports no issues. Check the verdicts, not the whole page: cited policy
  // text may legitimately contain words like "unapproved providers".
  for (const verdict of await page.getByTestId("verdict").allInnerTexts()) expect(["Flagged", "No issues"]).toContain(verdict.trim());

  await page.getByRole("button", { name: "Accept finding" }).click();
  await expect(page.getByText("You accepted the agent's finding.")).toBeVisible();
});
