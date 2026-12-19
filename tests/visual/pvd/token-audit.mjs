// Product Visual Decision pilot (signal#125, visual-engineering WI-0027):
// the token half of the evidence. Pure functions from stylesheet text to
// findings; the only IO is the command line at the bottom.
//
// Forma's own check (`forma-color validate`) governs --forma-color-*
// references. Signal also reads the Echelon theme's --echelon-* variables,
// which that contract does not cover, so this audit adds two facts the
// review record needs: whether every --echelon-* reference names a variable
// the pinned theme defines, and which colour literals Signal's own
// stylesheets carry.
import { readFileSync } from "node:fs";
import { pathToFileURL } from "node:url";

export const stripComments = (css) => css.replace(/\/\*[\s\S]*?\*\//g, (comment) => comment.replace(/[^\n]/g, " "));

const lineOf = (text, index) => text.slice(0, index).split("\n").length;

const matches = (pattern, text) => [...text.matchAll(pattern)];

export const references = (css, prefix) =>
  matches(new RegExp(`var\\(\\s*(--${prefix}-[a-z0-9-]+)`, "g"), stripComments(css))
    .map((match) => ({ name: match[1], line: lineOf(css, match.index) }));

export const definitions = (css, prefix) =>
  new Set(matches(new RegExp(`(--${prefix}-[a-z0-9-]+)\\s*:`, "g"), stripComments(css)).map((match) => match[1]));

const LITERAL = /#[0-9a-fA-F]{3,8}\b|\b(?:rgba?|hsla?|oklch|oklab|lab|lch|color)\([^)]*\)/g;

export const literals = (css) =>
  matches(LITERAL, stripComments(css)).map((match) => ({ value: match[0], line: lineOf(css, match.index) }));

export const auditFile = ({ path, css }, defined) => {
  const echelon = references(css, "echelon");
  return {
    path,
    formaColorReferences: references(css, "forma-color").length,
    echelonReferences: echelon.length,
    undefinedEchelon: echelon.filter((reference) => !defined.has(reference.name)).map((reference) => ({ ...reference, path })),
    literals: literals(css).map((literal) => ({ ...literal, path }))
  };
};

export const audit = (files, themeCss) => {
  const defined = definitions(themeCss.join("\n"), "echelon");
  const perFile = files.map((file) => auditFile(file, defined));
  return {
    themeVariablesDefined: defined.size,
    files: perFile.map(({ path, formaColorReferences, echelonReferences }) => ({ path, formaColorReferences, echelonReferences })),
    undefinedEchelon: perFile.flatMap((file) => file.undefinedEchelon),
    literals: perFile.flatMap((file) => file.literals)
  };
};

export const STYLESHEETS = ["web/styles.css", "web/admin/admin.css", "web/home/home.css", "web-kernel/page.css"];
export const THEME = [
  "node_modules/@echelon-foundry/echelon-theme/dist/echelon.css",
  "node_modules/@echelon-foundry/echelon-theme/dist/echelon-app.css"
];

const read = (path) => readFileSync(path, "utf8");

if (import.meta.url === pathToFileURL(process.argv[1] ?? "").href) {
  const result = audit(STYLESHEETS.map((path) => ({ path, css: read(path) })), THEME.map(read));
  process.stdout.write(`${JSON.stringify(result, null, 2)}\n`);
}
