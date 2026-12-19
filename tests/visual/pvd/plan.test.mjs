// Unit tests for the pilot's pure functions: node --test tests/visual/pvd/
import assert from "node:assert/strict";
import { test } from "node:test";
import { SURFACES, captureId, cells, contextOptions, contrastRecord, distinctPairs, measuresContrast, plan, ratio } from "./plan.mjs";
import { audit, literals, references, stripComments } from "./token-audit.mjs";
import { lowContrastDarkFixture, verdicts, wrongHierarchyFixture } from "./review.mjs";

const surface = (id) => SURFACES.find((entry) => entry.id === id);
const has = (items, wanted) => items.some((item) => Object.entries(wanted).every(([key, value]) => item[key] === value));

test("every surface gets the standard's covering set", () => {
  for (const entry of SURFACES) {
    const items = cells(entry);
    for (const mode of ["light", "dark"]) {
      for (const viewport of [390, 1280]) assert.ok(has(items, { state: "default", mode, viewport, zoom: 100, focus: false, condition: "none" }));
      for (const state of entry.states.filter((name) => name !== "default")) assert.ok(has(items, { state, mode, condition: "none" }));
      assert.ok(has(items, { mode, focus: true }));
    }
    for (const viewport of [320, 768]) assert.ok(has(items, { state: "default", viewport }));
    assert.ok(has(items, { zoom: 200, viewport: 1280 }));
    assert.ok(has(items, { condition: "forced-colors" }));
  }
});

test("screening is captured only where colour carries a category", () => {
  assert.equal(cells(surface("survey")).filter((item) => item.rule === "PVD-E07").length, 0);
  assert.equal(cells(surface("assessment")).filter((item) => item.rule === "PVD-E07").length, 8);
});

test("capture ids are unique and say what differs", () => {
  const ids = plan().map(captureId);
  assert.equal(new Set(ids).size, ids.length);
  assert.equal(captureId({ surface: "survey", state: "default", mode: "dark", viewport: 1280, zoom: 200, focus: true, condition: "protan" }), "survey-default-dark-1280-zoom200-focus-protan");
});

test("200% zoom halves the layout viewport and doubles the pixel ratio", () => {
  const options = contextOptions({ viewport: 1280, zoom: 200, mode: "light", condition: "none" });
  assert.deepEqual(options.viewport, { width: 640, height: 450 });
  assert.equal(options.deviceScaleFactor, 2);
  assert.equal(measuresContrast({ zoom: 200, condition: "none" }), false);
  assert.equal(measuresContrast({ zoom: 100, condition: "grayscale" }), false);
});

test("contrast is computed from composed colours", () => {
  assert.equal(Math.round(ratio([0, 0, 0], [255, 255, 255])), 21);
  const record = contrastRecord("c", { element: "p", role: "body text", kind: "text", foreground: [0, 0, 0, 0.5], backdrop: [[255, 255, 255, 1]] });
  assert.equal(record.foreground, "#808080");
  assert.equal(record.result, "FAIL");
  assert.equal(contrastRecord("c", { element: "p", role: "r", kind: "text", foreground: [0, 0, 0, 1], backdrop: [[0, 0, 0, 0.5]] }), null);
});

test("identical pairs collapse to one record that counts the rest", () => {
  const pair = { capture: "c", element: "p", role: "body text", kind: "text", foreground: "#000000", background: "#ffffff", ratio: 21, result: "PASS" };
  const [only, ...rest] = distinctPairs([pair, pair, { ...pair, element: "a" }]);
  assert.equal(rest.length, 0);
  assert.match(only.element, /\+2 more/);
});

test("the token audit ignores comments and finds literals and undefined variables", () => {
  const css = "/* #136 var(--echelon-gone) */ a { color: var(--echelon-text); border-color: var(--echelon-missing); background: #fff; }";
  assert.equal(stripComments(css).includes("#136"), false);
  assert.deepEqual(references(css, "echelon").map((entry) => entry.name), ["--echelon-text", "--echelon-missing"]);
  assert.deepEqual(literals(css).map((entry) => entry.value), ["#fff"]);
  const result = audit([{ path: "x.css", css }], [":root { --echelon-text: #000; }"]);
  assert.deepEqual(result.undefinedEchelon.map((entry) => entry.name), ["--echelon-missing"]);
});

test("verdicts follow the evidence and never pass hierarchy", () => {
  const pass = { capture: "c", result: "PASS" };
  const clean = verdicts({ token: { result: "PASS" }, contrast: [pass], unmeasured: 0, missing: 0 });
  assert.equal(clean.accessibilitySemantics.result, "PASS");
  assert.equal(clean.hierarchyCoherence.result, "UNKNOWN");
  assert.equal(clean.tokenValidity.result, "UNKNOWN");
  assert.equal(verdicts({ token: { result: "PASS" }, contrast: [pass], unmeasured: 0, missing: 1 }).accessibilitySemantics.result, "UNKNOWN");
  assert.equal(verdicts({ token: { result: "FAIL" }, contrast: [{ capture: "c", result: "FAIL" }], unmeasured: 0, missing: 0 }).accessibilitySemantics.result, "FAIL");
});

test("the negative fixtures each carry exactly one false claim", () => {
  const review = {
    captures: [{ id: "l", mode: "light" }, { id: "d", mode: "dark" }],
    contrast: [{ capture: "l", kind: "text", ratio: 9, result: "PASS" }, { capture: "d", kind: "text", ratio: 9, result: "PASS" }],
    verdicts: { hierarchyCoherence: { result: "UNKNOWN" }, accessibilitySemantics: { result: "PASS" } },
    disposition: { result: "provisional" }
  };
  const wrong = wrongHierarchyFixture(review);
  assert.equal(wrong.disposition.result, "accepted");
  assert.equal(wrong.verdicts.hierarchyCoherence.result, "PASS");
  const low = lowContrastDarkFixture(review, () => ({ ratio: 4.1 }));
  assert.deepEqual(low.contrast.map((pair) => pair.ratio), [9, 4.1]);
  assert.equal(review.contrast[1].ratio, 9);
});
