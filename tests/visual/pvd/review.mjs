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
  fragment.surfaces.map(({ id, route, critical, states, colorCarriesCategory }) => ({ id, route, critical, states, colorCarriesCategory }));

export const tokenUsage = (audit, formaColor) => ({
  tool: "forma-color validate (@echelon-foundry/design-system 1.0.1) + tests/visual/pvd/token-audit.mjs",
  result: formaColor.valid && audit.undefinedEchelon.length === 0 && audit.literals.length === 0 ? "PASS" : "FAIL",
  unsupportedReferences: (formaColor.valid ? 0 : formaColor.findings) + audit.undefinedEchelon.length,
  unapprovedLiterals: audit.literals.length,
  evidence: `forma-color: ${formaColor.summary}. Audit: ${audit.files.reduce((sum, file) => sum + file.formaColorReferences, 0)} --forma-color-* and ${audit.files.reduce((sum, file) => sum + file.echelonReferences, 0)} --echelon-* references in ${audit.files.length} stylesheets; ${audit.undefinedEchelon.length} name a variable the pinned theme does not define; ${audit.literals.length} colour literals.`
});

const count = (items, test) => items.filter(test).length;

// Verdicts follow from the evidence by rule; none is chosen by hand.
export const verdicts = ({ token, contrast, unmeasured, missing }) => ({
  tokenValidity: {
    result: token.result === "PASS" ? "UNKNOWN" : "FAIL",
    basis: token.result === "PASS"
      ? "The design system's own check passes and no colour literal or undefined variable was found, but 46 of the 61 colour references in Signal's stylesheets are --echelon-* theme variables (text-secondary, border-subtle, accent-rule, surface-raised, surface-sunken). The Forma colour contract does not govern them, the decision does not declare them, and the standard (PVD-D07) does not say whether a brand theme's variables count as public roles. Until that is ruled, this is not a PASS."
      : "The token check reported unsupported references or colour literals."
  },
  accessibilitySemantics: {
    result: count(contrast, (pair) => pair.result === "FAIL") > 0 ? "FAIL" : missing > 0 || unmeasured > 0 ? "UNKNOWN" : "PASS",
    basis: `${contrast.length} distinct computed-colour pairs across ${new Set(contrast.map((pair) => pair.capture)).size} captures: ${count(contrast, (pair) => pair.result === "FAIL")} below threshold, ${unmeasured} unmeasured, ${missing} required captures missing. Non-colour cues for the declared critical and important states were looked at by an agent in the grayscale and forced-colours captures (see observations). The measurement covers text, form-control boundaries and the focus indicator; it does not cover icons or the progress bar.`
  },
  hierarchyCoherence: {
    result: "UNKNOWN",
    basis: "No person independent of the implementation has reviewed the captures, and the decision's task hierarchy is itself unconfirmed. The agent observations below are input to that review, not a substitute for it (PVD-V08)."
  }
});

export const buildReview = ({ fragment, decision, decisionSha256, revision, audit, formaColor, observations, unknowns, recordedAt }) => {
  const done = reached(fragment);
  const contrast = done.flatMap((result) => result.contrast);
  const unmeasured = done.flatMap((result) => result.unmeasured);
  const token = tokenUsage(audit, formaColor);
  return {
    format: "ve.visual-review/0.1",
    standardVersion: "0.1.0",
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
      tool: "tests/visual/pvd/capture.spec.js through the real WASM engine and Limen kernel. 200% zoom is a 640 CSS px layout viewport at device pixel ratio 2 (1280 device px), which is what browser zoom produces; screening uses Chromium's emulated vision deficiencies; the signed-in console uses the browser suite's test-only GitHub and Fides fakes."
    },
    surfaces: surfacesOf(fragment),
    captures: done.map((result) => result.capture),
    contrast,
    tokenUsage: token,
    observations,
    verdicts: verdicts({ token, contrast, unmeasured: unmeasured.length, missing: unreached(fragment).length }),
    exceptions: [],
    unknowns: [
      ...unknowns,
      ...[...new Set(unmeasured.map((entry) => `Not measured (${entry.reason}): ${entry.role} ${entry.element}`))],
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
