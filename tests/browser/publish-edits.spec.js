// Edits made while a draft is being published are kept (WI-0113), in the
// real built page against the test-only fake GitHub store: the editor
// closes only when it still holds what was sent, otherwise the edits stay
// unsaved with a warning, as they do while a save runs (SIG-VIS-PENDING-002).
import { test, expect } from "./support.js";
import { signInWithStore, STORE_STEP_MS } from "./ui-conformance-fixtures.mjs";

test.describe.configure({ timeout: 300_000 });

const area = (page, name) => page.getByRole("navigation", { name: "Administration" }).getByRole("link", { name, exact: true }).click();
const notice = (page) => page.locator("#notice-message");
const REF_UPDATE = /\/git\/refs\/heads\/main$/;

async function startDraft(page) {
  await area(page, "Assessments");
  const start = page.locator("#new-draft");
  await start.getByRole("textbox", { name: "Survey identifier" }).fill("PULSE");
  await start.getByRole("textbox", { name: "Survey identifier" }).press("Tab");
  await start.getByRole("textbox", { name: "Title" }).fill("Team pulse");
  await start.getByRole("textbox", { name: "Title" }).press("Tab");
  await start.getByRole("button", { name: "Start draft" }).click();
  const draft = page.locator("#draft");
  await expect(draft.getByRole("heading", { name: "Team pulse (PULSE, draft)" })).toBeVisible();
  return draft;
}

async function saveDraft(page, draft) {
  await draft.getByRole("button", { name: "Save draft", exact: true }).click();
  await expect(notice(page)).toHaveText("The draft of PULSE was saved.", { timeout: STORE_STEP_MS });
}

test("edits made while a draft publishes stay in the editor, unsaved, with a warning (WI-0113)", async ({ page }) => {
  const store = await signInWithStore(page);
  const draft = await startDraft(page);
  await draft.getByRole("textbox", { name: "New section title" }).fill("Delivery");
  await draft.getByRole("textbox", { name: "New section title" }).press("Tab");
  await draft.getByRole("button", { name: "Add section" }).click();
  await draft.getByRole("textbox", { name: "New question" }).fill("We ship every week.");
  await draft.getByRole("textbox", { name: "New question" }).press("Tab");
  await draft.getByRole("button", { name: "Add the question below here" }).click();
  await draft.getByRole("button", { name: "Add a fixture: every answer at the midpoint" }).click();
  await saveDraft(page, draft);
  await draft.getByRole("button", { name: "Submit for review", exact: true }).click();
  await expect(page.locator("#draft-lifecycle")).toHaveText("In review", { timeout: STORE_STEP_MS });
  await draft.getByRole("button", { name: "Approve as reviewed", exact: true }).click();
  await expect(page.locator("#draft-lifecycle")).toHaveText("Reviewed", { timeout: STORE_STEP_MS });
  await draft.getByRole("checkbox", { name: "I have read the warnings and accept them" }).check();
  const hold = store.holdNext("PATCH", REF_UPDATE);
  await draft.getByRole("button", { name: "Publish", exact: true }).click();
  await hold.reached;
  const title = draft.locator('input[data-event="draftTitle"]');
  await title.fill("Team pulse, edited");
  await title.press("Tab");
  hold.release();
  await expect(notice(page)).toContainText(/^PULSE version 1 is published/, { timeout: STORE_STEP_MS });
  await expect(title).toHaveValue("Team pulse, edited");
  await expect(draft).toContainText("Unsaved changes");
  await expect(draft).toContainText("published without the changes made while it was publishing");
});
