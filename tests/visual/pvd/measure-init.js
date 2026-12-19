// Product Visual Decision pilot: read the colours the browser composed.
// Injected into the page; exposes window.__pvdMeasure(), which returns one
// sample per visible text run and per form-control boundary: the foreground
// colour and the stack of background layers under it, as [r, g, b, a] in
// sRGB. plan.mjs turns samples into contrast records. A sample whose
// backdrop is an image or gradient, or that sits under an opacity that cannot be composed, is
// returned in `unmeasured` with the reason, never guessed.
window.__pvdMeasure = () => {
  const canvas = document.createElement("canvas");
  canvas.width = canvas.height = 1;
  const context = canvas.getContext("2d", { willReadFrequently: true });
  const parse = (css) => {
    context.clearRect(0, 0, 1, 1);
    context.fillStyle = "#000";
    context.fillStyle = css;
    context.fillRect(0, 0, 1, 1);
    const [r, g, b, a] = context.getImageData(0, 0, 1, 1).data;
    const alpha = a / 255;
    return [r, g, b, Math.round(alpha * 1000) / 1000];
  };
  const chain = (element) => (element ? [element, ...chain(element.parentElement)] : []);
  const backdrop = (element) => {
    const layers = [];
    for (const ancestor of chain(element)) {
      const style = getComputedStyle(ancestor);
      if (style.backgroundImage !== "none") return { problem: "background image or gradient" };
      const colour = parse(style.backgroundColor);
      if (colour[3] > 0) layers.unshift(colour);
      if (colour[3] >= 1) return { layers, owner: ancestor };
    }
    return { problem: "no opaque background up to the root" };
  };
  // Opacity between an element and its opaque backdrop fades the foreground
  // toward that backdrop, which is composed here. Opacity on the backdrop's
  // owner or above it, or over a translucent layer of its own, is not.
  const fade = (element, under) => {
    const all = chain(element);
    const between = all.slice(0, Math.max(all.indexOf(under.owner), 0));
    const opacity = (node) => Number(getComputedStyle(node).opacity);
    const product = between.reduce((value, node) => value * opacity(node), 1);
    const outside = all.slice(between.length).some((node) => opacity(node) < 1);
    const layered = between.some((node) => parse(getComputedStyle(node).backgroundColor)[3] > 0);
    return outside || (product < 1 && layered) ? null : product;
  };
  const shown = (element) => {
    const style = getComputedStyle(element);
    const box = element.getBoundingClientRect();
    return style.visibility === "visible" && style.display !== "none" && box.width > 1 && box.height > 1 && !element.closest("[hidden], [aria-hidden='true'], .forma-visually-hidden");
  };
  const label = (element, text = "") => {
    const name = element.id ? `#${element.id}` : element.classList.length ? `.${element.classList[0]}` : "";
    const words = text.replace(/\s+/g, " ").trim().slice(0, 48);
    return `${element.tagName.toLowerCase()}${name}${words ? ` "${words}"` : ""}`;
  };
  const role = (element) => {
    const host = element.closest("button, a, h1, h2, h3, h4, label, legend, th, td, [role='status'], [role='alert'], .forma-chip, .forma-badge, nav, summary");
    if (!host) return "body text";
    if (host.matches("button")) return "button text";
    if (host.matches("a")) return host.closest("nav") ? "navigation link" : "link";
    if (host.matches("h1, h2, h3, h4")) return "heading";
    if (host.matches("[role='alert']")) return "alert text";
    if (host.matches("[role='status']")) return "status text";
    if (host.matches(".forma-chip, .forma-badge")) return "chip or badge text";
    if (host.matches("label, legend")) return "form label";
    if (host.matches("th, td")) return "table text";
    if (host.matches("nav")) return "navigation text";
    return "body text";
  };
  const samples = [];
  const unmeasured = [];
  const push = (element, kind, roleName, foregroundCss, base, text, part, source) => {
    const under = backdrop(base);
    const entry = { element: label(element, text), role: roleName, kind, part, ...(source ? { source } : {}) };
    if (under.problem) return unmeasured.push({ ...entry, reason: under.problem });
    const opacity = fade(element, under);
    if (opacity === null) return unmeasured.push({ ...entry, reason: "under an opacity that cannot be composed from computed styles" });
    const [r, g, b, a] = parse(foregroundCss);
    return samples.push({ ...entry, foreground: [r, g, b, a * opacity], backdrop: under.layers });
  };
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  for (let node = walker.nextNode(); node; node = walker.nextNode()) {
    const element = node.parentElement;
    if (!node.nodeValue.trim() || !element || !shown(element)) continue;
    if (element.closest("script, style, noscript, svg, option")) continue;
    if (element.closest(":disabled, [aria-disabled='true']")) continue;
    const style = getComputedStyle(element);
    const size = parseFloat(style.fontSize);
    const weight = Number(style.fontWeight) || 400;
    const kind = size >= 24 || (size >= 18.66 && weight >= 700) ? "large-text" : "text";
    push(element, kind, role(element), style.color, element, node.nodeValue, "text");
  }
  for (const control of document.querySelectorAll("input, select, textarea")) {
    if (!shown(control) || control.disabled || control.type === "hidden") continue;
    const style = getComputedStyle(control);
    if (parseFloat(style.borderTopWidth) <= 0 || style.borderTopStyle === "none") continue;
    push(control, "non-text", `${control.type || control.tagName.toLowerCase()} control boundary`, style.borderTopColor, control.parentElement, "", "control-boundary", "border-top-color");
  }
  // The focus indicator. A ring may be an outline, a spread box-shadow, or
  // both (a two-tone ring whose inner band matches the surface). Every band
  // is read; the one that differs most from the backdrop is the indicator a
  // person sees, and it is the one recorded, named by where it came from.
  const focused = document.activeElement;
  if (focused && focused !== document.body && focused.matches(":focus-visible")) {
    // A visually hidden native input (Forma's ordinal scale) shows its ring
    // on the label that wraps it.
    const host = Number(getComputedStyle(focused).opacity) === 0 ? focused.closest("label") ?? focused : focused;
    const style = getComputedStyle(host);
    const name = host.innerText || focused.getAttribute("aria-label") || "";
    const outline = style.outlineStyle !== "none" && parseFloat(style.outlineWidth) > 0 ? [{ source: "outline", colour: style.outlineColor }] : [];
    const shadows = style.boxShadow === "none" ? [] : style.boxShadow.split(/,(?![^(]*\))/)
      .map((shadow) => shadow.trim())
      .filter((shadow) => !shadow.includes("inset"))
      .map((shadow) => ({ colour: shadow.match(/^[a-z-]+\([^)]*\)|^#[0-9a-f]+|^[a-z]+/i)?.[0], lengths: (shadow.match(/-?[\d.]+px/g) ?? []).map(parseFloat) }))
      .filter((shadow) => shadow.colour && shadow.lengths[2] === 0 && shadow.lengths[3] > 0)
      .map((shadow) => ({ source: `box-shadow ring (${shadow.lengths[3]}px spread)`, colour: shadow.colour }));
    const under = backdrop(host.parentElement);
    const bands = [...outline, ...shadows];
    if (bands.length === 0 || under.problem) {
      unmeasured.push({ element: label(host, name), role: "focus indicator", kind: "non-text", part: "focus-indicator", reason: under.problem ?? "no outline or ring on the focused element" });
    } else {
      const base = under.layers[0];
      const distance = (band) => parse(band.colour).slice(0, 3).reduce((sum, channel, index) => sum + Math.abs(channel - base[index]), 0);
      const band = bands.reduce((best, candidate) => (distance(candidate) > distance(best) ? candidate : best));
      push(host, "non-text", `focus indicator (${band.source}; ${bands.length} band${bands.length > 1 ? "s" : ""})`, band.colour, host.parentElement, name, "focus-indicator", band.source.startsWith("outline") ? "outline-color" : `box-shadow (${band.source})`);
    }
  }
  return { samples, unmeasured };
};
