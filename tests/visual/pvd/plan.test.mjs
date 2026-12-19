// Unit tests for the pilot's pure functions: node --test tests/visual/pvd/
import assert from "node:assert/strict";
import { test } from "node:test";
import { SURFACES, captureId, cells, contextOptions, contrastRecord, distinctPairs, measuresContrast, plan, ratio, zoomRecord } from "./plan.mjs";
import { audit, literals, references, stripComments, unclassified } from "./token-audit.mjs";
import { contrastScope, lowContrastDarkFixture, tokenUsage, verdicts, wrongHierarchyFixture } from "./review.mjs";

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
  const screened = cells(surface("assessment")).filter((item) => item.rule === "PVD-E07");
  assert.equal(screened.length, 4);
  assert.ok(screened.every((item) => item.state === "success"), "screening follows the state that carries the category");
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
  assert.deepEqual(zoomRecord({ viewport: 1280, zoom: 200, mode: "light", condition: "none" }), { zoomMethod: "device-pixel-ratio", layoutViewport: 640, devicePixelRatio: 2 });
  assert.deepEqual(zoomRecord({ viewport: 1280, zoom: 100 }), {});
  assert.equal(measuresContrast({ zoom: 200, condition: "none" }), false);
  assert.equal(measuresContrast({ zoom: 100, condition: "grayscale" }), false);
});

test("contrast is computed from composed colours", () => {
  assert.equal(Math.round(ratio([0, 0, 0], [255, 255, 255])), 21);
  const record = contrastRecord("c", { element: "p", role: "body text", kind: "text", part: "text", foreground: [0, 0, 0, 0.5], backdrop: [[255, 255, 255, 1]] });
  assert.equal(record.part, "text");
  assert.equal("source" in record, false);
  assert.equal(contrastRecord("c", { element: "i", role: "r", kind: "non-text", part: "control-boundary", source: "border-top-color", foreground: [0, 0, 0, 1], backdrop: [[255, 255, 255, 1]] }).source, "border-top-color");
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

test("colour references outside the declared sources are found, lengths are not", () => {
  const css = "a { color: var(--other-ink); outline: var(--forma-focus-ring-width) solid var(--forma-color-focus-ring); margin: var(--other-gap); border-color: var(--echelon-border-subtle); }";
  assert.deepEqual(unclassified(css, ["--forma-color-", "--echelon-"]).map((entry) => entry.name), ["--other-ink"]);
});

test("token usage reports one entry per declared source and fails on anything unclassified", () => {
  const clean = { files: [{ formaColorReferences: 2, echelonReferences: 3 }], undefinedEchelon: [], literals: [], unclassified: [] };
  const usage = tokenUsage(clean, { valid: true, findings: 0, summary: "ok" });
  assert.equal(usage.result, "PASS");
  assert.deepEqual(usage.sources.map((entry) => [entry.source, entry.references, entry.unresolved]), [["forma-color-contract", 2, 0], ["echelon-theme", 3, 0]]);
  assert.equal(tokenUsage({ ...clean, unclassified: [{}] }, { valid: true, findings: 0, summary: "ok" }).result, "FAIL");
});

test("the contrast scope lists exactly the parts that were measured", () => {
  const scope = contrastScope([{ part: "focus-indicator" }, { part: "text" }, { part: "text" }], [{ part: "icon", reason: "r" }]);
  assert.deepEqual(scope.measured, ["text", "focus-indicator"]);
  assert.deepEqual(scope.notMeasured, [{ part: "icon", reason: "r" }]);
});

test("verdicts follow the evidence and never pass hierarchy", () => {
  const pass = { capture: "c", result: "PASS" };
  const clean = verdicts({ token: { result: "PASS" }, contrast: [pass], unmeasured: 0, missing: 0 });
  assert.equal(clean.accessibilitySemantics.result, "PASS");
  assert.equal(clean.hierarchyCoherence.result, "UNKNOWN");
  assert.equal(clean.tokenValidity.result, "PASS");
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
