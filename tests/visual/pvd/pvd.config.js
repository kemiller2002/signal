// Product Visual Decision pilot capture (signal#125). Its own configuration,
// so neither the per-pull-request suite nor the visual-review capture runs
// it. It reuses the browser suite's repository-root server and launch options.
//
//   npm run build:wasm
//   npx playwright test -c tests/visual/pvd/pvd.config.js
//   node tests/visual/pvd/build-review.mjs
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { defineConfig } from "@playwright/test";
import suite from "../../../playwright.config.js";

const root = resolve(dirname(fileURLToPath(import.meta.url)), "../../..");
const chromium = suite.projects.find((project) => project.name === "chromium");

export default defineConfig({
  testDir: ".",
  testMatch: /capture\.spec\.js$/,
  fullyParallel: false,
  workers: 1,
  retries: 0,
  timeout: 60 * 60_000,
  reporter: [["list"]],
  outputDir: resolve(root, "test-results/pvd"),
  use: { ...suite.use, trace: "off", screenshot: "off" },
  projects: [{ name: "pvd-capture", use: { launchOptions: chromium.use.launchOptions } }],
  webServer: [{ ...suite.webServer[0], cwd: root }]
});
