// Product Visual Decision pilot (signal#125): checks the committed evidence
// against the standard's validator, which lives in kemiller2002/visual-engineering
// (scripts/visual-review.mjs) and is not published as a package.
//
//   node tests/visual/pvd/verify.mjs PATH/TO/visual-engineering [EVIDENCE_DIR]
//
// Passes when: the review is valid, which since standard 0.2.0 includes
// every screenshot matching its recorded digest (PVD-E08, re-checked here
// independently); and each negative fixture is refused for exactly the
// rules it breaks.
import { execFileSync } from "node:child_process";
import { createHash } from "node:crypto";
import { readFileSync } from "node:fs";
import { join, resolve } from "node:path";

const [validatorRoot, evidence = "docs/verification/visual-decision-2026-12-19"] = process.argv.slice(2);
const DECISION = "docs/visual-decision/signal.visual-decision.json";

const validate = (review) => {
  try {
    return JSON.parse(execFileSync("node", [join(resolve(validatorRoot), "scripts/visual-review.mjs"), "--decision", DECISION, "--review", review, "--evidence-root", evidence, "--json"], { encoding: "utf8" }));
  } catch (error) {
    return JSON.parse(error.stdout);
  }
};
const rules = (result) => new Set(result.review.errors.map((error) => error.rule));
const digest = (path) => createHash("sha256").update(readFileSync(path)).digest("hex");

const review = JSON.parse(readFileSync(join(evidence, "visual-review.json"), "utf8"));
const real = validate(join(evidence, "visual-review.json"));
const refused = (file, expected) => {
  const found = rules(validate(join(evidence, "fixtures", file)));
  return { check: `${file} refused for exactly ${expected.join(", ")}`, ok: found.size === expected.length && expected.every((rule) => found.has(rule)), detail: [...found].join(", ") };
};

const checks = [
  { check: "decision is valid", ok: real.decision.valid, detail: JSON.stringify(real.decision.errors) },
  { check: "review is valid", ok: real.review.valid, detail: JSON.stringify(real.review.errors) },
  { check: "evidence matrix is complete", ok: real.review.coverage?.missing.length === 0, detail: `${real.review.coverage?.covered}/${real.review.coverage?.required}` },
  { check: "every screenshot matches its digest", ok: review.captures.every((capture) => digest(join(evidence, capture.screenshot.path)) === capture.screenshot.sha256), detail: `${review.captures.length} screenshots` },
  refused("review.wrong-hierarchy-contrast-passes.json", ["PVD-V05", "PVD-V07", "PVD-V08"]),
  refused("review.low-contrast-dark.json", ["PVD-R05", "PVD-V03"])
];

checks.forEach((entry) => process.stdout.write(`${entry.ok ? "ok  " : "FAIL"} ${entry.check} (${entry.detail})\n`));
process.exitCode = checks.every((entry) => entry.ok) ? 0 : 1;
