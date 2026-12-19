// Product Visual Decision pilot (signal#125; standard
// visual-engineering/PRODUCT-VISUAL-DECISION@0.2.0): the pure half of the
// evidence capture. Which surfaces are critical, which capture cells the
// standard's evidence matrix (PVD-E02..E07) asks of each, how a capture is
// named, and how measured colours become contrast records. No IO here;
// capture.spec.js drives the browser and build-review.mjs writes the record.
//
// Evidence tooling, not a test: a capture proves what was on the screen,
// never that the screen is right.

export const MODES = Object.freeze(["light", "dark"]);

export const VIEWPORTS = Object.freeze({
  320: Object.freeze({ width: 320, height: 640 }),
  390: Object.freeze({ width: 390, height: 844 }),
  768: Object.freeze({ width: 768, height: 1024 }),
  1280: Object.freeze({ width: 1280, height: 900 })
});

export const SCREENING = Object.freeze(["grayscale", "protan", "deutan", "tritan"]);

// Declared surfaces (PVD-E01). `colorCategoryStates` names the states in
// which colour could be read as a category (a score against "Not scored", a
// status); those are the states screened (PVD-E07).
export const SURFACES = Object.freeze([
  Object.freeze({
    id: "assessment",
    route: "web/index.html",
    critical: true,
    states: Object.freeze(["default", "selected", "error", "success"]),
    colorCategoryStates: Object.freeze(["success"])
  }),
  Object.freeze({
    id: "survey",
    route: "web/survey/#r=… (the published paged demo survey)",
    critical: true,
    states: Object.freeze(["default", "loading", "error", "success"]),
    colorCategoryStates: Object.freeze([])
  }),
  Object.freeze({
    id: "administration",
    route: "web/admin/index.html",
    critical: true,
    states: Object.freeze(["default", "empty", "error"]),
    colorCategoryStates: Object.freeze(["error"])
  })
]);

const cell = (surface, overrides) => Object.freeze({
  surface: surface.id,
  state: "default",
  mode: MODES[0],
  viewport: 1280,
  zoom: 100,
  focus: false,
  condition: "none",
  ...overrides
});

// The covering set of the standard, with every "any mode / any viewport"
// made concrete (the first mode at 1280 px).
export const cells = (surface, modes = MODES) => [
  ...modes.flatMap((mode) => [390, 1280].map((viewport) => cell(surface, { mode, viewport, rule: "PVD-E02" }))),
  ...[320, 768].map((viewport) => cell(surface, { viewport, rule: "PVD-E02" })),
  ...modes.flatMap((mode) => surface.states.filter((state) => state !== "default").map((state) => cell(surface, { mode, state, rule: "PVD-E03" }))),
  ...modes.map((mode) => cell(surface, { mode, focus: true, rule: "PVD-E04" })),
  cell(surface, { zoom: 200, rule: "PVD-E05" }),
  cell(surface, { condition: "forced-colors", rule: "PVD-E06" }),
  ...surface.colorCategoryStates.flatMap((state) => SCREENING.map((condition) => cell(surface, { condition, state, rule: "PVD-E07" })))
];

export const plan = (surfaces = SURFACES, modes = MODES) => surfaces.flatMap((surface) => cells(surface, modes));

export const captureId = (item) =>
  [
    item.surface,
    item.state,
    item.mode,
    String(item.viewport),
    ...(item.zoom === 100 ? [] : [`zoom${item.zoom}`]),
    ...(item.focus ? ["focus"] : []),
    ...(item.condition === "none" ? [] : [item.condition])
  ].join("-");

// A capture measures colour only where nothing stands between the page's
// own colours and the pixels: no emulated condition, no zoom.
export const measuresContrast = (item) => item.condition === "none" && item.zoom === 100;

// 200 % browser zoom at 1280 CSS px halves the layout viewport and doubles
// the device pixel ratio. A headless browser has no zoom control, so that is
// reproduced exactly: a 640 CSS px layout viewport at a device pixel ratio
// of 2, which is 1280 device px wide (PVD-E05, method device-pixel-ratio).
export const contextOptions = (item) => {
  const size = VIEWPORTS[item.viewport];
  const zoomFactor = item.zoom / 100;
  return {
    viewport: { width: Math.round(size.width / zoomFactor), height: Math.round(size.height / zoomFactor) },
    deviceScaleFactor: zoomFactor,
    colorScheme: item.mode,
    forcedColors: item.condition === "forced-colors" ? "active" : "none",
    reducedMotion: "reduce"
  };
};

// Chromium's emulated vision deficiencies for the standard's screening names.
// What a zoomed capture records about how it was zoomed.
export const zoomRecord = (item) =>
  item.zoom === 100
    ? {}
    : { zoomMethod: "device-pixel-ratio", layoutViewport: contextOptions(item).viewport.width, devicePixelRatio: item.zoom / 100 };

export const VISION = Object.freeze({ grayscale: "achromatopsia", protan: "protanopia", deutan: "deuteranopia", tritan: "tritanopia" });

// ---------------------------------------------------------------------------
// Contrast (WCAG 2.x), from colours the browser composed.

const linear = (value) => (value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4);

export const luminance = ([r, g, b]) =>
  [r, g, b].map((channel) => linear(channel / 255)).reduce((sum, value, index) => sum + value * [0.2126, 0.7152, 0.0722][index], 0);

export const ratio = (foreground, background) => {
  const [lighter, darker] = [luminance(foreground), luminance(background)].sort((a, b) => b - a);
  return (lighter + 0.05) / (darker + 0.05);
};

// `over` composites one [r, g, b, a] layer onto an opaque [r, g, b].
export const over = ([r, g, b, a], [br, bg, bb]) => [r * a + br * (1 - a), g * a + bg * (1 - a), b * a + bb * (1 - a)];

export const hex = (rgb) => `#${rgb.map((channel) => Math.round(channel).toString(16).padStart(2, "0")).join("")}`;

export const THRESHOLDS = Object.freeze({ text: 4.5, "large-text": 3, "non-text": 3 });

// One measured sample (layers bottom-up, all [r, g, b, a]) to a contrast
// record, or null when no opaque backdrop was found (reported as unmeasured).
export const contrastRecord = (capture, sample) => {
  const [base, ...layers] = sample.backdrop;
  if (!base || base[3] < 1) return null;
  const background = layers.reduce((under, layer) => over(layer, under), base.slice(0, 3)).map(Math.round);
  const foreground = over(sample.foreground, background).map(Math.round);
  const value = ratio(foreground, background);
  return {
    capture,
    element: sample.element,
    role: sample.role,
    foreground: hex(foreground),
    background: hex(background),
    ratio: Math.round(value * 100) / 100,
    kind: sample.kind,
    part: sample.part,
    ...(sample.source ? { source: sample.source } : {}),
    result: value >= THRESHOLDS[sample.kind] ? "PASS" : "FAIL"
  };
};

const pairKey = (record) => [record.capture, record.role, record.kind, record.part, record.foreground, record.background].join("|");

// One record per distinct (capture, role, kind, colours): the first element
// seen stands for the rest, with how many it stands for.
export const distinctPairs = (records) =>
  Object.values(
    records.reduce((byKey, record) => {
      const key = pairKey(record);
      const seen = byKey[key];
      return { ...byKey, [key]: seen ? { ...seen, count: seen.count + 1 } : { ...record, count: 1 } };
    }, {})
  ).map(({ count, ...record }) => ({ ...record, element: count > 1 ? `${record.element} (+${count - 1} more with the same colours)` : record.element }));
