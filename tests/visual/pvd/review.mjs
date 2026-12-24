// Product Visual Decision pilot (signal#125): the pure half of the review
// record. From one capture fragment, the decision, and the token audit it
// derives a ve.visual-review/0.1 record, and from that record the two
// negative fixtures the rollout protocol asks for. No IO here;
// build-review.mjs reads and writes.
//
// Nothing here can accept a review: the disposition is always provisional,
// and the hierarchy verdict stays UNKNOWN until a person has looked.

export const AGENT = Object.freeze({ kind: "agent", id: "anthropic/claude-code" });

const reached = (fragment) => fragment.results.filter((result) => result.reached);
const unreached = (fragment) => fragment.results.filter((result) => !result.reached);

export const surfacesOf = (fragment) =>
  fragment.surfaces.map(({ id, route, critical, states, colorCategoryStates }) => ({ id, route, critical, states, colorCategoryStates }));

const sum = (items, value) => items.reduce((total, item) => total + value(item), 0);

// One entry per colour source the decision declares (PVD-V02), from the
// check that covers it.
export const tokenUsage = (audit, formaColor) => {
  const clean = formaColor.valid && audit.undefinedEchelon.length === 0 && audit.literals.length === 0 && audit.unclassified.length === 0;
  return {
    tool: "forma-color validate (@echelon-foundry/design-system 1.0.1) + tests/visual/pvd/token-audit.mjs",
    result: clean ? "PASS" : "FAIL",
    unsupportedReferences: (formaColor.valid ? 0 : formaColor.findings) + audit.undefinedEchelon.length,
    unapprovedLiterals: audit.literals.length,
    unclassifiedReferences: audit.unclassified.length,
    sources: [
      { source: "forma-color-contract", tool: "forma-color validate", references: sum(audit.files, (file) => file.formaColorReferences), unresolved: formaColor.valid ? 0 : formaColor.findings },
      { source: "echelon-theme", tool: "tests/visual/pvd/token-audit.mjs", references: sum(audit.files, (file) => file.echelonReferences), unresolved: audit.undefinedEchelon.length }
    ],
    evidence: `forma-color: ${formaColor.summary}. Audit of ${audit.files.length} stylesheets: ${audit.undefinedEchelon.length} --echelon-* references the pinned theme does not define; ${audit.literals.length} colour literals; ${audit.unclassified.length} colour references outside the declared sources.`
  };
};

const count = (items, test) => items.filter(test).length;

// Verdicts follow from the evidence by rule; none is chosen by hand.
export const verdicts = ({ token, contrast, unmeasured, missing }) => ({
  tokenValidity: {
    result: token.result,
    basis: token.result === "PASS"
      ? "Each colour source the decision declares was checked at its pinned version: the Forma colour contract by Forma's own validator, the Echelon theme by confirming every --echelon-* reference is defined in the theme's CSS. No colour literal and no colour reference outside those sources was found in Signal's four stylesheets. Inline SVG in the HTML (the approved brand mark, web/brand/identity.json) is outside this check."
      : "The token check reported unresolved references, colour literals, or colour references outside the declared sources."
  },
  accessibilitySemantics: {
    result: count(contrast, (pair) => pair.result === "FAIL") > 0 ? "FAIL" : missing > 0 || unmeasured > 0 ? "UNKNOWN" : "PASS",
    basis: `${contrast.length} distinct computed-colour pairs across ${new Set(contrast.map((pair) => pair.capture)).size} captures: ${count(contrast, (pair) => pair.result === "FAIL")} below threshold, ${unmeasured} unmeasured, ${missing} required captures missing. Non-colour cues for the declared critical and important states were looked at by an agent in the grayscale and forced-colours captures (see observations). The verdict is for the stated scope (contrastScope): text, form-control boundaries and the focus indicator.`
  },
  hierarchyCoherence: {
    result: "UNKNOWN",
    basis: "No person independent of the implementation has reviewed the captures, and the decision's task hierarchy is itself unconfirmed. The agent observations below are input to that review, not a substitute for it (PVD-V08)."
  }
});

const PART_ORDER = ["text", "control-boundary", "focus-indicator", "icon", "graphic", "status-indicator"];

export const contrastScope = (contrast, notMeasured) => ({
  measured: PART_ORDER.filter((part) => contrast.some((pair) => pair.part === part)),
  notMeasured
});

export const buildReview = ({ fragment, decision, decisionSha256, revision, audit, formaColor, observations, unknowns, notMeasured, recordedAt }) => {
  const done = reached(fragment);
  const contrast = done.flatMap((result) => result.contrast);
  const unmeasured = done.flatMap((result) => result.unmeasured);
  const token = tokenUsage(audit, formaColor);
  return {
    format: "ve.visual-review/0.2",
    standardVersion: "0.2.0",
    repository: decision.application.repository,
    revision,
    reviewKind: "initial",
    decision: { id: decision.decisionId, status: decision.status, sha256: decisionSha256 },
    designSystem: {
      name: decision.designSystem.name,
      version: decision.designSystem.version,
      colorContract: decision.designSystem.colorContract,
      brand: decision.designSystem.brand,
      modes: decision.designSystem.modes
    },
    requirements: ["SIGNAL-VIS-001.5", "SIGNAL-VIS-001.6", "VE-COLOR-001.2"],
    environment: {
      browser: fragment.browser,
      capturedAt: fragment.capturedAt,
      tool: "tests/visual/pvd/capture.spec.js through the real WASM engine and Limen kernel. Screening uses Chromium's emulated vision deficiencies; the signed-in console uses the browser suite's test-only GitHub and Fides fakes."
    },
    surfaces: surfacesOf(fragment),
    captures: done.map((result) => result.capture),
    contrast,
    contrastScope: contrastScope(contrast, notMeasured),
    unmeasuredElements: unmeasured.map(({ capture, element, part, reason }) => ({ capture, element, part, reason })),
    tokenUsage: token,
    observations,
    verdicts: verdicts({ token, contrast, unmeasured: unmeasured.length, missing: unreached(fragment).length }),
    exceptions: [],
    unknowns: [
      ...unknowns,
      ...unreached(fragment).map((result) => `Not captured: ${result.id} (${result.reason})`)
    ],
    disposition: {
      result: "provisional",
      by: AGENT,
      at: recordedAt,
      rationale: "Pilot evidence against a provisional, agent-drafted decision. An agent cannot accept a first review (PVD-V08) and the decision is not approved (PVD-V07); a person decides."
    }
  };
};

// ---------------------------------------------------------------------------
// Negative fixtures (rollout protocol, stage 1 step 6): real records with one
// false claim each. A validator that accepts either is broken.

// A hierarchy inversion that every contrast check passes, claimed as accepted.
export const wrongHierarchyFixture = (review) => ({
  ...review,
  verdicts: { ...review.verdicts, hierarchyCoherence: { result: "PASS", basis: "Fixture: claims PASS although the only hierarchy judgment on record is an agent's FAIL." } },
  disposition: { ...review.disposition, result: "accepted", rationale: "Fixture: claims acceptance because every contrast pair passes." }
});

// One dark-mode text pair dimmed below 4.5:1 but still recorded as PASS.
export const lowContrastDarkFixture = (review, dimmed) => {
  const darkCaptures = new Set(review.captures.filter((capture) => capture.mode === "dark").map((capture) => capture.id));
  const target = review.contrast.findIndex((pair) => darkCaptures.has(pair.capture) && pair.kind === "text");
  return {
    ...review,
    contrast: review.contrast.map((pair, index) => (index === target ? { ...pair, ...dimmed(pair), result: "PASS" } : pair)),
    verdicts: { ...review.verdicts, accessibilitySemantics: { result: "PASS", basis: "Fixture: claims PASS with a dark-mode text pair below 4.5:1." } }
  };
};
