---
title: One family each for chips, badges and buttons (#207), then the chips' visible normalization (task mczr)
status: in-progress
created: 2026-12-20
summary: '#207 moves the stylesheet''s 127 chip-like classes and its two button families onto shared bases without changing what any page shows, proven by a before-and-after computed-style capture. Task mczr then makes the chips look alike on purpose: one border colour, one tone recipe, one padding, one height per density, and ms-badge in the chip''s box, as a visible change of its own.'
---

# One family each for chips, badges and buttons (#207), then the chips' visible normalization (task mczr)

`studio.css` draws the same thing with different rules on different pages: 127 classes named chip, badge, pill, flag or tag, and two button families.
#207 gives them shared bases **without changing what any page shows**. Task `mczr` then makes them look alike on purpose, as a visible change of
its own. Neither belongs in a patch release's critical path. #207 lands on main after 3.1.2 and ships with the next release, and `mczr` lands after
#207 and ships with its CHANGELOG entry.

## Order of work

- [x] S2a. **Buttons.** `ms-button` was a strict alias of `ms-btn`:
  `StylesheetTests.Ms_button_is_an_alias_of_ms_btn_in_every_rule_that_names_either` enforced it. `ms-button`, `ms-button-primary` and
  `ms-button-danger` are renamed to their `ms-btn` names in every component and test. The alias selectors are deleted, and a test holds that no
  `ms-button` class remains.
  - **One visible change, accepted as a fix.** UX3-LOOK 6's `:not(.ms-button)` gave its underline-on-hover selectors the weight to beat UX3-FINAL 3's
    "a chip that is a link in a table cell is not underlined on hover". Without it, an event-type chip in a table on Event flow and Event types is no
    longer underlined on hover, as UX3-FINAL 3 meant. This is the capture's only difference: 112 hover states. A stylesheet test pins the order of weight.
  - **For the next release's CHANGELOG:** "Fix: an event-type chip that is a link in a table is no longer underlined on hover."
- [x] S2b-1. **The chip base and the chips that already ride on it, then the single-page chips** (the inventory's steps 0 to 2).
  - Step 2 moved `ms-follow-pill` only; the six it left are below.
  - The link chip in a table cell takes the plain chip's text colour. A toned or inked link chip in a cell needs a rule of its own, which the
    packet that draws the first one writes.
- [x] S2b-2. **The flat tints and the bordered statuses** (steps 3 and 4). All eight classes moved: `ms-index-flag`, `ms-maint-badge`,
  `ms-verdict-badge` and `ms-stores-chip`, then `ms-event-flag`, `ms-drift-badge`, `ms-db-badge` and `ms-env-badge`. Tests pin the tone each
  component chooses, not only its hook. `ms-follow-pill`'s residual became `white-space: inherit`, the identity, where S2b-1's `normal` would
  have wrapped it inside a no-wrap parent (no page has one).
- [x] S2b-3. **The count badge** as a new `ms-count`, with solid tones and a dot. `ms-nav-badge` becomes a layout hook. `StudioNavBadge` carries
  a tone, not a class string, so no C# code names a class of either family.
- [x] S3, task `mczr`. **The visible normalization** (below), after S2b-3. One commit per decision, then the screenshots; the review's
  follow-ups put the Stores severity chips on the chip's tones and widened the contrast test. The browser check is 3.1.3's step 2.

Each S2 step is proven by the capture script S2b-1 builds outside the repository. It records computed styles keyed by route, theme, density and a
class-free structural path, on every sample, at 1440×900, in both themes and both densities. A step is done when its diff is **empty**.
`studio-reviewer` reads each step.

## #207's decisions

- **Identity.** Every page looks exactly as before. The differences the pages have today survive as modifiers of `.ms-chip`: `-quiet`, `-ink`, `-xs`
  and `-square`, besides the tones `-success`, `-warning`, `-danger`, `-info`, `-executing` and `-accent`, and `-muted`, `-flat`, `-sm`, `-mono`,
  `-dashed` and `-interactive`.
- **The base is `.ms-chip`,** in section 27, edited in place. D26 gains a sentence on a shared base beside the appended sections, and two stylesheet
  tests hold it.
- **Old classes stay in the markup as hooks.** Their rules shrink to a residual (a margin, a position, an overflow), or go.
- **`ms-badge` is not migrated in #207.** It is tinted text with no box, and giving it one is a visible change, which is `mczr`'s.
- **Not merged at all:**
  - `ms-copy-badge`, `ms-s2-chip` (a tile), `ms-flow-chip` and `ms-graph-node-pill`;
  - `ms-collection-chip`, `ms-front-tile-badge` and `ms-rail-flag`;
  - `ms-plan-heat-chip` (a legend's stripe), `ms-json-badge` and `ms-json-flag` (the viewer's palette), and `ms-graph-*-chip` (graph hues);
  - the DCB-tag layout classes, `ms-chip-word` and `ms-event-chip` (its hue per event type).
- **Kept on their own rules by S2b-1's step 2:** `ms-db-chip` (a list item), `ms-event-meta-chip`, `ms-event-tag-chip`, `ms-holders-tag`,
  `ms-search-chip` and `ms-row-chip`. They inherit the text colour, the weight or the wrapping, or align to the baseline, and undoing the base would
  take about as much as the move saves. No "inherit" modifiers are added for them: such modifiers would keep the differences `mczr` removes.
  `mczr`'s decisions apply to their own rules where a decision names them, and a class joins the base in `mczr` once the base says what it says.

## Task mczr's decisions (the visible normalization)

The inventory measured every chip-like class at 1440 px (light, comfortable). These are the owner-visible changes, each applied as its own commit.
In each, the capture diff lists exactly what moved and nothing else does.

1. **One border colour: `--ms-color-border-strong`,** the base's. A chip's outline is what tells it from text on a tinted row, and the base
   `.ms-chip`, its 52 uses and the classes riding on it already take it. `ms-chip-quiet` goes. That moves `ms-db-badge`, `ms-event-flag`,
   `ms-event-meta-chip`, `ms-graph-table-chip`, `ms-holders-tag` and `ms-drift-badge`.
2. **One tone recipe: the full tint,** with the border, the background and the text all from the tone. `ms-chip-ink` goes. Every tone-on-tint pair of
   the Harbor palette (D56) is at least 5.08:1 in both themes, above WCAG AA's 4.5:1 for small text. The comments at studio.css L15171 and L14818
   that justified ink are corrected. A stylesheet test computes each pair, in both themes, against 4.5:1, so that a later palette change cannot make
   a tone unreadable. That moves the `ms-db-badge` tones, `ms-env-badge`'s tones, `ms-mark-chip-invalid` and `ms-stores-chip-ok`.
3. **One small padding: `1px var(--ms-space-sm)`.** `ms-chip-xs` (1px 6px) merges into `ms-chip-sm`.
4. **One chip height per density:** 22 px comfortable and 20 px compact.
   - Two new tokens, `--ms-chip-height` and its compact value in the density block, are written beside `--ms-row-height` (32 and 28 px), so a chip
     stays clear of its row in both.
   - The chip becomes `inline-flex`, centred, at that height: `min-height` and `padding-block: 0`, with `line-height` no longer setting the height.
     That replaces today's eight heights between 20 and 27.5 px. It is `min-height` and not `height`, because the chips that wrap (`ms-follow-pill`,
     a verdict in a narrow box, an index flag in a cell) must not clip. A one-line chip is exactly the token's height.
   - `ms-event-chip` keeps its own hue but takes the height, which ends `DensityScenarioTests`' 30 px compact stream rows. The row is then 29 px,
     held by its 24 px copy button and the cell's padding, and the test asserts that.
   - `ms-drift-badge` keeps its larger text and takes `line-height: 1.25`, which brings it to the token's height.
   - `ms-chip-sm` goes from the markup: with the base's padding and no block padding, it says nothing.
   - `ms-count` (the count badge) keeps its own 1.25rem.
5. **`ms-badge` gets the chip's box.** Its 36 uses move onto `ms-chip ms-chip-flat` with their tone, so a tenant, a subclass, a deleted or a warning
   label reads as a chip, padded and rounded, not as bare tinted text. `ms-badge`'s own rules go. Its `font-family` entries in UX3-LOOK item 4
   (`ms-badge-tenant` and `ms-badge-subclass` in the code font) move to the chips they become, with `ms-chip-mono`.

**For each decision:**
- the capture diff is the evidence of what moved, attached to the PR;
- the screenshots are retaken (`ScreenshotCaptureTests` and `WolverineScreenshotCaptureTests`, with `MARTENSTUDIO_SCREENSHOTS=1`);
- the stylesheet tests that pinned the old values are updated;
- the orchestrator writes one CHANGELOG entry for the whole of `mczr`, naming the five changes.

`studio-ui-verifier` checks the pages the capture names in a real browser, in both themes and both densities.
