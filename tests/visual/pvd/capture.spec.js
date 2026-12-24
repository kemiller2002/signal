// Product Visual Decision pilot (signal#125): the evidence capture. For every
// cell of plan.mjs it opens a fresh browser context in that cell's mode,
// viewport, zoom and condition, drives the real built app to the cell's
// state, photographs the viewport and, where nothing is emulated, reads the
// composed colours. One JSON fragment per run; build-review.mjs turns it into
// the review record. Run through tests/visual/pvd/pvd.config.js only.
//
// Evidence tooling, not a test: nothing here asserts a design. The waits
// exist only to reach the state named; a cell that cannot be reached is
// recorded as unreached with the reason and the run carries on.
import { createHash } from "node:crypto";
import { mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { expect, test } from "@playwright/test";
import { FakeGitHubStore } from "../../browser/fakes/github-store.js";
import { links, origin, routeSignIn } from "../../browser/ui-conformance-fixtures.mjs";
import { pick } from "../../browser/survey-answers.mjs";
import { SURFACES, VISION, captureId, contextOptions, contrastRecord, distinctPairs, measuresContrast, plan, zoomRecord } from "./plan.mjs";

const HERE = dirname(fileURLToPath(import.meta.url));
const OUT = resolve(process.env.PVD_OUT ?? "pvd-capture");
const MEASURE = join(HERE, "measure-init.js");
const KERNEL_MS = 60_000;
const STORE_MS = 90_000;

const kernelRunning = (page) => expect(page.locator("html")).toHaveAttribute("data-kernel", "running", { timeout: KERNEL_MS });
const open = async (page, path) => { await page.goto(`${origin}/${path}`); await kernelRunning(page); };
const radio = (page, item, value) => page.locator(`section[data-item="${item}"] input[type="radio"][value="${value}"]`);
const ITEMS = Array.from({ length: 15 }, (_, index) => `CORE-${String(index + 1).padStart(3, "0")}`);
const SPECIAL = [["CORE-006", "4"], ["CORE-007", "dont-know"], ["CORE-011", "dont-know"], ["CORE-012", "not-observed"], ["CORE-013", "not-applicable"]];

const signedIn = async (page) => {
  const store = new FakeGitHubStore({ origin });
  await routeSignIn(page);
  await store.install(page);
  await open(page, "web/admin/index.html");
  await page.getByRole("button", { name: "Sign in", exact: true }).click();
  await page.waitForURL(/\/web\/admin\/index\.html/);
  await kernelRunning(page);
  await expect(page.getByRole("status").filter({ hasText: "Signed in; changes can be saved." })).toBeVisible({ timeout: STORE_MS });
  return store;
};

// How each declared state is reached, and the element the photograph is
// scrolled to. Each returns nothing; the page is left in the state.
const REACH = {
  assessment: {
    default: { anchor: "h1", go: async (page) => { await open(page, "web/index.html"); await expect(page.locator("#progress")).toHaveText("0 of 15 answered"); } },
    selected: {
      anchor: 'section[data-item="CORE-001"]',
      go: async (page) => {
        await open(page, "web/index.html");
        await radio(page, "CORE-001", "3").check();
        await radio(page, "CORE-002", "dont-know").check();
        await expect(page.locator("#progress")).toHaveText("2 of 15 answered");
      }
    },
    error: {
      anchor: "#refusal-message",
      go: async (page) => {
        await open(page, "web/index.html");
        await radio(page, "CORE-001", "3").check();
        await page.click("#see-results");
        await expect(page.locator("#refusal-message")).toBeVisible();
      }
    },
    success: {
      anchor: "#results-body",
      go: async (page) => {
        await open(page, "web/index.html");
        for (const item of ITEMS) await radio(page, item, "3").check();
        for (const [item, value] of SPECIAL) await radio(page, item, value).check();
        await page.click("#see-results");
        await expect(page.locator("#results-body tr")).toHaveCount(3);
      }
    }
  },
  survey: {
    default: { anchor: "h1", go: async (page) => { await open(page, links.paged); await expect(page.locator("#page-label")).toHaveText("Page 1 of 3"); } },
    loading: {
      anchor: "#loading",
      go: async (page) => {
        await page.route(`**/${links.pagedFile}`, () => new Promise(() => {}));
        await open(page, links.paged);
        await expect(page.locator("#loading")).toBeVisible({ timeout: 15_000 });
      }
    },
    error: {
      anchor: "#submit-refusal-message",
      go: async (page) => {
        await open(page, links.paged);
        await expect(page.locator("#page-label")).toHaveText("Page 1 of 3");
        await page.locator("#page-next").click();
        await expect(page.locator("#submit-refusal-message")).toBeVisible();
      }
    },
    success: {
      anchor: "#submitted-title",
      go: async (page) => {
        await open(page, links.paged);
        await pick(page, "0-3").check();
        await pick(page, "1-4").check();
        await page.locator("#page-next").click();
        await expect(page.locator("#page-label")).toHaveText("Page 2 of 3");
        await pick(page, "2-6").check();
        await page.locator("#page-next").click();
        await expect(page.locator("#page-label")).toHaveText("Page 3 of 3");
        await pick(page, "3-1").check();
        await pick(page, "4-2").check();
        await page.locator("#submit-answers").click();
        await expect(page.locator("#submitted-title")).toHaveText("Submitted");
      }
    }
  },
  administration: {
    default: { anchor: "h1", go: async (page) => { await signedIn(page); await expect(page.getByRole("heading", { level: 2, name: "Overview" })).toBeVisible(); } },
    empty: { anchor: "h1", go: async (page) => { await open(page, "web/admin/index.html"); await expect(page.getByRole("heading", { name: "No data store is configured" })).toBeVisible(); } },
    error: {
      anchor: "h1",
      go: async (page) => {
        const store = await signedIn(page);
        store.failNext("PATCH", /\/git\/refs\/heads\/main$/);
        store.failNext("PATCH", /\/git\/refs\/heads\/main$/);
        await page.getByRole("navigation", { name: "Administration" }).getByRole("link", { name: "Groups", exact: true }).click();
        const form = page.locator("#new-group");
        const box = form.getByRole("spinbutton", { name: "Expected surveys" });
        await box.fill("2");
        await box.press("Tab");
        await form.getByRole("button", { name: "Create group" }).click();
        await expect(page.getByRole("status").filter({ hasText: "Engagement" })).toContainText("Read-only.", { timeout: STORE_MS });
      }
    }
  }
};

const settle = (page) =>
  page.evaluate(async () => {
    await document.fonts?.ready;
    await Promise.all(document.getAnimations().filter((animation) => animation.effect?.getTiming().iterations !== Infinity).map((animation) => animation.finished.catch(() => {})));
    await new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done)));
  }).catch(() => {});

// Keyboard focus on the first control inside <main> that takes it.
const focusFirst = async (page) => {
  for (let presses = 0; presses < 12; presses += 1) {
    await page.keyboard.press("Tab");
    const inMain = await page.evaluate(() => Boolean(document.activeElement?.closest("main")) && document.activeElement.matches(":focus-visible"));
    if (inMain) break;
  }
  return page.evaluate(() => {
    const element = document.activeElement;
    element?.scrollIntoView({ block: "center" });
    return element && element !== document.body ? `${element.tagName.toLowerCase()}${element.id ? `#${element.id}` : ""} "${(element.innerText || element.getAttribute("aria-label") || element.value || "").trim().slice(0, 40)}"` : null;
  });
};

const sha256 = (file) => createHash("sha256").update(readFileSync(file)).digest("hex");

const captureCell = async (browser, item) => {
  const id = captureId(item);
  const context = await browser.newContext(contextOptions(item));
  const page = await context.newPage();
  const consoleErrors = [];
  page.on("pageerror", (error) => consoleErrors.push(error.message.slice(0, 200)));
  await page.addInitScript({ path: MEASURE });
  try {
    const reach = REACH[item.surface][item.state];
    await reach.go(page);
    if (item.condition in VISION) {
      const session = await context.newCDPSession(page);
      await session.send("Emulation.setEmulatedVisionDeficiency", { type: VISION[item.condition] });
    }
    await page.mouse.move(1, 1);
    // A state's own element is centred; a default state is shown from the top.
    await page.locator(reach.anchor).first().evaluate((element, top) => (top ? window.scrollTo(0, 0) : element.scrollIntoView({ block: "center" })), reach.anchor === "h1").catch(() => {});
    const focused = item.focus ? await focusFirst(page) : null;
    await settle(page);
    const file = join(OUT, "captures", `${id}.png`);
    mkdirSync(dirname(file), { recursive: true });
    await page.screenshot({ path: file, fullPage: false });
    const measured = measuresContrast(item) ? await page.evaluate(() => window.__pvdMeasure()) : { samples: [], unmeasured: [] };
    const environment = await page.evaluate(() => ({
      brand: document.documentElement.dataset.formaBrand ?? null,
      theme: document.documentElement.dataset.formaTheme ?? null,
      innerWidth: window.innerWidth,
      devicePixelRatio: window.devicePixelRatio,
      prefersDark: matchMedia("(prefers-color-scheme: dark)").matches,
      forcedColors: matchMedia("(forced-colors: active)").matches,
      url: location.pathname
    }));
    return {
      reached: true,
      capture: { id, surface: item.surface, state: item.state, mode: item.mode, viewport: item.viewport, zoom: item.zoom, focus: item.focus, condition: item.condition, ...zoomRecord(item), screenshot: { path: `captures/${id}.png`, sha256: sha256(file) } },
      rule: item.rule,
      focused,
      environment,
      contrast: distinctPairs(measured.samples.map((sample) => contrastRecord(id, sample)).filter(Boolean)),
      unmeasured: measured.unmeasured.map((entry) => ({ capture: id, ...entry })),
      consoleErrors
    };
  } catch (error) {
    return { reached: false, id, rule: item.rule, cell: item, reason: error.message.split("\n")[0].slice(0, 300) };
  } finally {
    await context.close();
  }
};

test("capture the Product Visual Decision evidence matrix", async ({ browser }) => {
  const only = process.env.PVD_ONLY ? new RegExp(process.env.PVD_ONLY) : null;
  const items = plan().filter((item) => !only || only.test(captureId(item)));
  const results = [];
  for (const item of items) results.push(await captureCell(browser, item));
  mkdirSync(OUT, { recursive: true });
  writeFileSync(join(OUT, "fragment.json"), `${JSON.stringify({
    capturedAt: new Date().toISOString(),
    browser: `${browser.browserType().name()} ${browser.version()} (headless, Playwright)`,
    surfaces: SURFACES,
    planned: items.length,
    results
  }, null, 2)}\n`);
});
