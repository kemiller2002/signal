# Signal Product Visual Decision pilot — 2026-12-19

Standard: `visual-engineering/PRODUCT-VISUAL-DECISION@0.2.0` (**proposed**, not
accepted; first run against 0.1.0, re-run against 0.2.0 the same day; rule IDs PVD-D*, PVD-E*, PVD-R*, PVD-V*), piloted under
[signal#125](https://github.com/kemiller2002/signal/issues/125)
(SIGNAL-VIS-001) for visual-engineering work item WI-0027. Praxis work item
here: `GH-125-PVD-PILOT`, then `GH-125-PVD-REV2` for the 0.2.0 re-run. Verdict vocabulary is the standard's: PASS, FAIL,
UNKNOWN (no evidence), NOT_APPLICABLE, EXCEPTION.

**Nothing here is accepted, and nothing here approves a palette.** The
decision record was drafted by an agent from what Signal ships and is
`provisional`; the review's disposition is `provisional`. A person decides
SIGNAL-VIS-001.1 and reviews hierarchy.

## Result

| Dimension | Verdict | Why |
|---|---|---|
| Token validity | **PASS** | Both colour sources the decision declares were checked at their pinned versions: 15 `--forma-color-*` references by `forma-color validate`, 54 `--echelon-*` references confirmed as defined by the pinned theme. No colour literal, and no colour reference outside those two sources. Under 0.1.0 this was UNKNOWN, because that version did not say whether a theme's variables count. |
| Accessibility semantics | **PASS** | 326 distinct computed-colour pairs measured in 40 captures, none below threshold, none unmeasured; 54 of 54 required captures present and every screenshot digest verified. Lowest text ratio is 4.6:1 (threshold 4.5). The verdict is for the measured scope: text, form-control boundaries and the focus indicator. Icons, the progress bar and indicator bars were not measured. |
| Hierarchy coherence | **UNKNOWN** | No independent human review. One agent observation records a failure (below). |

Disposition: **provisional**.

## What was reviewed

- Source: `kemiller2002/signal` at `20afb0f699539168b24405bf3ea0c8a2ffc30ada`
  (`main`); this branch adds only the tooling and records below.
- Design system as pinned: `@echelon-foundry/design-system` 1.0.1,
  `@echelon-foundry/echelon-theme` 1.1.0, `data-forma-brand="echelon"`, no
  `data-forma-theme`; light and dark follow `prefers-color-scheme`.
- Renderer: Chromium 158 (headless, Playwright 1.63.0), the real WASM engine
  and Limen kernel. The signed-in console uses the browser suite's test-only
  GitHub and Fides fakes.
- Decision: [`docs/visual-decision/signal.visual-decision.json`](../../visual-decision/signal.visual-decision.json)
  (`PVD-SIGNAL-2026-0001`, provisional).
- Review record: [`visual-review.json`](visual-review.json); raw capture
  output: [`fragment.json`](fragment.json); screenshots: [`captures/`](captures/).

| Surface | Route | States captured |
|---|---|---|
| assessment | `web/index.html` | default, selected, error (results refused), success (results) |
| survey | `web/survey/` (published paged demo) | default, loading, error (Next refused), success (submitted) |
| administration | `web/admin/index.html` | default (signed in, Overview), empty (no store configured), error (store unreachable) |

Each surface: default at 390 and 1280 px in light and dark, 320 and 768 px in
light; every other state in light and dark; keyboard focus in light and dark;
200% zoom (a 640 px layout viewport at device pixel ratio 2); forced colours;
and grayscale, protan, deutan and tritan screening of the two states declared
as ones where colour could be read as a category: the assessment results and
the console's unreachable-store state. 54 captures in all. (The 0.1.0 run
also screened the default states, 62 captures; 0.2.0 no longer asks for that.)

## Findings

1. **The console's unreachable-store state gives its most important message
   its weakest treatment** (agent observation, hierarchy, FAIL;
   `captures/administration-error-light-1280.png`, `…-dark-1280.png`). Under
   the dataset name the page reads "Signed in; changes can be saved.", then
   "Read-only.", then "Offline: … Changes are unavailable and nothing is
   queued.", all three in the same secondary text at 4.6:1. The first line
   contradicts the next two, and the critical state is told in the
   lowest-contrast text on the surface. The bordered notice further down is
   clear. Every contrast pair passes, which is the case the standard exists
   for: contrast is not hierarchy.
2. **Secondary text sits 0.1 above the threshold.** `#686d68` on `#f2efe7` is
   4.6:1 in light mode and carries body notes, status lines and the inactive
   navigation links. It passes; any lighter surface or thinner weight would
   not.
3. **The requirement record's finding is out of date.**
   `docs/requirements/SIGNAL-VISUAL-INTENT.md` says the HTML has no deliberate
   brand or theme assignment and that the console navigation is unstyled.
   Every page now sets `data-forma-brand="echelon"`, and the navigation is
   styled at every captured width. What is still missing is the owner
   decision (SIGNAL-VIS-001.1), not the assignment.
4. **Signal's colour meaning is almost entirely achromatic.** Refusals, the
   selected answer, "Not scored" and the current console area are carried by
   words, a glyph, borders, inverse fill and weight; bronze is the only hue
   and nothing depends on it. No chart is rendered on these surfaces.

## What is not known

The review record's `unknowns` is the authoritative list. In short: no owner
decision on palette, brand or mode policy; no independent hierarchy review;
contrast of icons, the progress bar and indicator bars; only Chromium; simulated screening only; refusal,
selected-answer and submitted states not captured under forced colours; and
everything outside the three surfaces (landing, start-up, print, console
Groups detail, authoring, Compare, Reports, Administrators, Storage), which
SIGNAL-VIS-001.2 and .4 also cover.

## Reproduce

```
npm ci && npm run build:wasm
npx playwright test -c tests/visual/pvd/pvd.config.js      # writes pvd-capture/ (or $PVD_OUT)
node tests/visual/pvd/build-review.mjs [EVIDENCE_DIR]       # review record + negative fixtures
node --test tests/visual/pvd/plan.test.mjs                  # pure-function tests
node tests/visual/pvd/verify.mjs PATH/TO/visual-engineering # validator, digests, fixtures
```

Run on 2026-12-19 against 0.2.0: capture 54 of 54 cells reached, no page errors; unit tests
12 of 12 pass; `verify.mjs` 6 of 6 checks pass (decision valid, review valid,
matrix 54/54, 54 screenshot digests match, both negative fixtures refused).
Not run here: `npm test`, `npm run test:browser`, `npm run ui:conformance`
(no product code changed), WebKit, Firefox.

## Negative fixtures

`fixtures/` holds the real review with one false claim each; the validator
must refuse both (SIGNAL-VIS-001.6, rollout protocol stage 1 step 6).

| Fixture | False claim | Refused for |
|---|---|---|
| `review.wrong-hierarchy-contrast-passes.json` | hierarchy PASS and disposition accepted, while every contrast pair passes and the only hierarchy judgment is an agent's FAIL | PVD-V05, PVD-V07, PVD-V08 |
| `review.low-contrast-dark.json` | one dark-mode text pair dimmed to below 4.5:1 but recorded PASS, accessibility PASS | PVD-R05, PVD-V03 |

## Friction reported to the standard, and what 0.2.0 did with it

Reported on visual-engineering#49 after the 0.1.0 run; 0.2.0 answers all but
one.

| Friction | In 0.2.0 |
|---|---|
| PVD-D07 did not say whether a brand theme's variables are public roles | The decision declares its colour sources; each is checked (PVD-D07, PVD-V02) |
| PVD-E07 pinned screening to the default state | Screening follows `colorCategoryStates` |
| The validator did not check screenshot digests | It reads the files (PVD-E08) |
| A two-band focus ring measured 1:1 from `outline` alone | The indicator is the band that differs most; the pair names its property (PVD-R04) |
| PVD-E05 appeared to forbid the only automatable zoom | `device-pixel-ratio` is a recorded method |
| Ranks unique across the whole decision | Unique per surface |
| Which parts a PASS covers was unstated | `contrastScope` and `unmeasuredElements` (PVD-R09) |
| The validator is a script in another repository | Unchanged; `verify.mjs` still calls it by path |
