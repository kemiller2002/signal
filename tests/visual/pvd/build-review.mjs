// Product Visual Decision pilot (signal#125): the IO half of the review
// record. Reads the capture fragment, the decision and the stylesheets, and
// writes visual-review.json plus the two negative fixtures beside it.
//
//   node tests/visual/pvd/build-review.mjs [EVIDENCE_DIR]
import { execFileSync } from "node:child_process";
import { createHash } from "node:crypto";
import { mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { STYLESHEETS, THEME, audit } from "./token-audit.mjs";
import { hex, over, ratio } from "./plan.mjs";
import { AGENT, buildReview, lowContrastDarkFixture, wrongHierarchyFixture } from "./review.mjs";

const out = resolve(process.argv[2] ?? "docs/verification/visual-decision-2026-12-19");
const DECISION = "docs/visual-decision/signal.visual-decision.json";

const read = (path) => readFileSync(path, "utf8");
const json = (path) => JSON.parse(read(path));
const write = (path, value) => writeFileSync(path, `${JSON.stringify(value, null, 2)}\n`);

const formaColor = (() => {
  try {
    const summary = execFileSync("npx", ["forma-color", "validate", ...STYLESHEETS], { encoding: "utf8" }).trim();
    return { valid: true, findings: 0, summary };
  } catch (error) {
    const text = `${error.stdout ?? ""}${error.stderr ?? ""}`.trim();
    return { valid: false, findings: text.split("\n").length, summary: text.split("\n")[0] };
  }
})();

const observation = (dimension, captures, result, finding) => ({ reviewer: { ...AGENT, independent: false }, dimension, captures, finding, result });

// What an agent saw in the captures. Recorded as an agent's, and as not
// independent: the same agent wrote the decision's hierarchy and this
// capture, so none of it can stand in for the independent review.
const OBSERVATIONS = [
  observation("accessibilitySemantics", ["assessment-error-light-1280", "assessment-error-dark-1280", "survey-error-light-1280", "survey-error-dark-1280"], "PASS",
    "Refusal: the notice carries an exclamation glyph, a border, an inline-start bar and its words in both modes; the bronze of the bar is the only hue and nothing depends on it. The refusal was not captured under grayscale or forced colours."),
  observation("accessibilitySemantics", ["assessment-selected-light-1280", "assessment-selected-dark-1280"], "PASS",
    "Selected answer: the chosen option is an inverse fill, a luminance change, in both modes; the bronze numeral disc is an addition, not the cue. Whether the selection survives forced colours was not captured."),
  observation("accessibilitySemantics", ["assessment-success-light-1280", "assessment-success-light-1280-grayscale"], "PASS",
    "Not scored: stated in words in the place of the numeral and explained in the table's note; no hue is involved."),
  observation("hierarchy", ["administration-error-light-1280", "administration-error-dark-1280"], "FAIL",
    "Store unreachable (decision rank 6, declared critical): \"Read-only.\" and \"Offline: …\" are set in the same secondary text as the routine status, at 4.6:1, the lowest text contrast on the surface, and the line above them still reads \"Signed in; changes can be saved.\" The bordered notice lower down carries the glyph and primary text, but the first three lines a person reads under the dataset name contradict one another and give the critical state the weakest treatment on the page. Every contrast pair passes."),
  observation("hierarchy", ["assessment-default-light-1280", "assessment-default-light-390", "survey-default-light-1280", "survey-success-light-1280", "survey-success-dark-1280"], "UNKNOWN",
    "Respondent surfaces: the question and its scale dominate, and the one filled bronze action appears only on the submitted screen. Whether that order is the intended one is for the product owner; an agent wrote the hierarchy it is being compared with."),
  observation("hierarchy", ["administration-default-light-1280", "administration-default-light-320", "administration-default-dark-1280"], "UNKNOWN",
    "Console: the navigation is styled (current area in primary weight with a bronze bar; a vertical list at 320 px), which the 2026-10-13 conformance report had recorded as unstyled. Whether it satisfies SIGNAL-VIS-001.3 is a person's call.")
];

const UNKNOWNS = [
  "The decision is provisional and agent-drafted; SIGNAL-VIS-001.1 (which palette, brand and mode policy Signal intends) has no owner decision.",
  "No independent human hierarchy review has taken place.",
  "Whether --echelon-* theme variables satisfy PVD-D07 (see the tokenValidity basis).",
  "Icons, the progress bar and other non-text graphics were photographed but their contrast was not measured.",
  "Screening used Chromium's simulated deficiencies only; simulation is screening, not proof.",
  "Only Chromium was captured. WebKit and Firefox render forced colours and focus rings differently.",
  "Surfaces outside the decision's scope were not captured: landing page, start-up screens, print, and the console's Groups detail, authoring, Compare, Reports, Administrators and Storage areas.",
  "Forced colours were captured for each surface's default state only, and screening for default states plus the assessment results and the console error; the refusal, selected-answer and submitted states were not captured under either.",
  "Loading was declared and captured only for the survey; the assessment and console loading states were not."
];

// Dims a pair's foreground toward its background until it falls below 4.4:1.
const dim = (pair) => {
  const rgb = (value) => [1, 3, 5].map((start) => parseInt(value.slice(start, start + 2), 16));
  const [foreground, background] = [rgb(pair.foreground), rgb(pair.background)];
  const alpha = Array.from({ length: 100 }, (_, step) => 1 - step / 100).find((value) => ratio(over([...foreground, value], background).map(Math.round), background) < 4.4);
  const dimmed = over([...foreground, alpha], background).map(Math.round);
  return { foreground: hex(dimmed), ratio: Math.round(ratio(dimmed, background) * 100) / 100 };
};

const fragment = json(join(out, "fragment.json"));
const review = buildReview({
  fragment,
  decision: json(DECISION),
  decisionSha256: createHash("sha256").update(readFileSync(DECISION)).digest("hex"),
  revision: process.env.PVD_REVISION ?? execFileSync("git", ["rev-parse", "HEAD"], { encoding: "utf8" }).trim(),
  audit: audit(STYLESHEETS.map((path) => ({ path, css: read(path) })), THEME.map(read)),
  formaColor,
  observations: OBSERVATIONS,
  unknowns: UNKNOWNS,
  recordedAt: new Date().toISOString()
});

mkdirSync(join(out, "fixtures"), { recursive: true });
write(join(out, "visual-review.json"), review);
write(join(out, "fixtures", "review.wrong-hierarchy-contrast-passes.json"), wrongHierarchyFixture(review));
write(join(out, "fixtures", "review.low-contrast-dark.json"), lowContrastDarkFixture(review, dim));
process.stdout.write(`${review.captures.length} captures, ${review.contrast.length} contrast pairs, ${review.unknowns.length} unknowns -> ${join(out, "visual-review.json")}\n`);
