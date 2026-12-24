# UI, CSS, JS and Blazor

This is the full text of D22 to D26, D55 and D56. AGENTS.md states each rule in brief; this document holds the detail and wins where they differ.

## D22

**D22 — `blazor.web.js` reaches the host through a `PackageReference`, not through a copy in this
package.** On .NET 10 the file is only a static web asset of `Microsoft.AspNetCore.App.Internal.Assets`, resolved only
for a project whose `RequiresAspNetWebAssets` is true (by default, one with `.razor` Content items *of its own*), and
**the package cannot set the property on the consumer's behalf**: NuGet excludes package-provided `.props`/`.targets`
from restore evaluation (`ExcludeRestorePackageImports`). A plain `PackageReference` does reach the consumer: the
pack's `buildTransitive` targets run in any Web SDK executable that references the studio, directly or transitively,
and make `_framework/blazor.web.js` **that project's own** static web asset, served by its `MapStaticAssets()` and
forwarded to by the studio's `{Path}/_framework/blazor.web.js` endpoint. `MapStudioFrameworkScript` tries the host
web root, then the host endpoint on the script's exact route (one that answers the request's method and host, never a content-encoded
copy), then a normally absent packaged copy
(`_content/DataStudio/_framework/blazor.web.js`), as the host's copy must always win. The same
studio-rooted `<base href>` is answered for the rest of the `_framework` tree, and for the `_content` tree of every other
package, by `MapHostFiles` (`{Path}/_framework/{**file}` and `{Path}/_content/{**file}`): each forwards to the endpoint the host's
routing would choose for `/{folder}/{file}` (the literal route `MapStaticAssets` registers per file, or a package's own route, as
Quartz.Dashboard's `_content/Quartz.Dashboard/{**path}`, found by template, constraints, required values, method and host and ranked by
order, route precedence, a named method and then a host restriction, though not by how specific a host entry is; a file's
content-encoding copies and endpoints routing never matches, suppressed or dynamic, are no candidates), else to the web root's `{folder}/`,
and answers 404 for a missing file or a path containing `..`. Unlike the other mirrored endpoints, which serve package content
and may be anonymous, these are the **host's** files, so the forwards never opt out and never serve a visitor what the host itself
would refuse: they carry the shell's `AuthorizationPolicy`, else they belong to the builder `MapDataStudio()` returns (the caller's
`RequireAuthorization()` / `AllowAnonymous()` and the host's `FallbackPolicy` govern them as they govern the page that imports
the files), skip a root endpoint that does not answer the request's method, and answer 404 where the root endpoint's own
authorization (or, for a web-root file, the `FallbackPolicy`) refuses the visitor (`IPolicyEvaluator`), so a package that gates its
own static assets with a policy, as Quartz.Dashboard does, stays gated. Blazor lists every JS initializer of the host's build among
the page's Blazor initializers, and a 404 on one stops `Blazor.start`: a Debug build with the .NET 11 SDK lists a hot-reload one
(`_framework/Microsoft.NET.Sdk.BlazorWeb.DotNetWatch.<hash>.lib.module.js`), and a referenced Razor class library with a
`*.lib.module.js` lists its own (`_content/{Package}/{Package}.<hash>.lib.module.js`, #164). D24 holds: the packages ship no
initializer, the forwards serve only the host's own files. Measurements, and the
vendored copy that was tried and dropped: decision-notes.md, D22.

## D23

**D23 — The studio has no forms, so it disables antiforgery on its own endpoints.** Every mutation is a
Blazor event over the circuit; there is no `<form>` and no `<EditForm>` anywhere in `Components/`, and
SignalR's own same-origin check is what stands between a cross-site page and that circuit. The
`<AntiforgeryToken />` in the shell was therefore protecting nothing — and it cost the host a hard
requirement, because `MapRazorComponents` stamps `IAntiforgeryMetadata` that *requires* validation and
the framework refuses to serve such an endpoint when the middleware is absent: a host that never called
`app.UseAntiforgery()` got a 500 for `GET /studio`. "Registering the studio must never change host
behaviour" includes not dictating the host's middleware order, so the token is gone from the shell and
the studio's component endpoints say `.DisableAntiforgery()`. A host that *does* use the middleware is
unaffected — it simply has nothing to validate here. If a screen ever grows a real form, it brings the
token back with it, scoped to that endpoint rather than to the whole studio.
`StudioEndpointsTest.A_host_that_never_calls_UseAntiforgery_still_serves_the_studio` is the regression.

## D24

**D24 — The packages ship no Blazor JS initializer; the shell loads `js/studio-head.js` and `js/studio.js` itself.** A file named
`*.lib.module.js` in an RCL's `wwwroot` *is* a JS initializer, and Blazor loads every referenced RCL's into **every**
Blazor app in the process, so a host's own app fetched the studio's from the **site root** on every page and, behind
`AuthorizationPolicy`, logged a MIME-type error on each (issue #2). The script is a classic one, the shell's
`wwwroot/js/studio.js`, loaded by the shell document `StudioDocument.razor` at the end of `<body>`, before
`blazor.web.js`, with a **relative** `src` that resolves against the studio-rooted `<base href>` to the
`_content/DataStudio` mirror under the mount path; its global keeps the name `window.martenStudio`. So the
remembered theme, and the remembered density beside it (`applyRememberedDensity`, at the same moment and place), apply to the
prerendered markup, and every global exists before the circuit starts. What must run
**before the first paint** is a second classic script, `wwwroot/js/studio-head.js`, loaded in the `<head>` (after the
stylesheet and the icon, before `<HeadOutlet>`, relative like the first, and neither `defer` nor `async`: it blocks
rendering, which is its whole purpose). It holds `martenStudio.remember` alone, the restore of the remembered folds and
panels, whose observer is on the document element so that each element the parser inserts is restored in the observer's
microtask; the browser paints what it has parsed while it waits for a parser-blocking script at the end of the body, and
a restore that waited for that script drew a remembered rail open and a remembered About hidden, and moved the page when
it arrived. The remembered theme's fallback and the remembered density's stay in `studio.js`: the main path of each is the cookie the
server renders.
`NoJsInitializerTests` holds both halves: no `*.lib.module.js` under `wwwroot`, and a shell that still asks for both
scripts, the head one in the head. A studio navigation resets the `<html>` element's attributes, so state the script keeps there lives in JS and an
observer re-applies it. History: decision-notes.md, D24.

## D25

**D25 — Every data table sits in its own labelled scroll region, and the shell never scrolls sideways.**
`.ms-main` hides horizontal overflow on purpose, so the studio never grows a page-level scrollbar inside
a host page; the cost was that a table wider than the content column was simply cut off with no cue and
no way to reach the columns on the right (measured: decision-notes.md, D25). So a `<table class="ms-table">` is always
inside `<TableScroll Label="…">` (`Components/Shared/TableScroll.razor`: `role="region"`, an accessible
name, `tabindex="0"`, `overflow-x: auto`) or, for the documents list, its own `.ms-table-wrap` carrying
the same three attributes. A document-wide observer in `js/studio.js` stamps
`data-scroll-start`/`data-scroll-end` on a region that can scroll further and the stylesheet fades that
edge with a `mask-image`; the mask is lifted while the region has `:focus-visible`, because a mask clips
the element's painted output to its border box and the focus ring is painted outside it — with both on,
the ~20 tab stops the regions add were invisible. The region is `position: relative`, so it is the
containing block of what is positioned inside it: visually hidden text (`.ms-sr-only`, a copy button's live
text) is absolute, and without a positioned region it is not clipped and widens the whole document; a table
needs no rule of its own for this. `TablesAreScrollableTests` walks every `.razor` in
`src/` with a tag stack and fails on a bare table, with an anti-vacuity theory of its own. Where a table
is wide because of what a column *prints* (an assembly-qualified type name, three constant scope
columns, a wrapped timestamp), fix the column first — the region is the floor, not the answer. The
Relationships diagram and the database browser's tab rows use the same region and edge cue: the diagram is
drawn at its natural size and scrolls sideways rather than shrinking until its labels are unreadable.

## D26

**D26 — The stylesheet's UX sections are appended in cascade order, and later wins on purpose.** Each packet
puts its new rules in a titled section appended to the shell's `wwwroot/css/studio.css`, which holds every module's
rules (a module's own sheet, if one is ever needed, is linked *after* it), and edits an existing rule in place only
where its report says so. Sections that re-declare an earlier selector (`.ms-event-card`, `.ms-projection-note`,
`.ms-overview-list-stream`, `.ms-doc-detail-actions`, and `UX-6`'s notices' contrast and heading focus ring) win by
source order: keep that when touching those selectors, as a rule added *before* the section that overrides it does
nothing. `StylesheetTests` (plus its `.Shell` part) pins the ones that were measured, `StylesheetTests.DatabasePolish`
`UX-6`, `StylesheetTests.FinalPolish` `UX-7` and `StylesheetTests.QueryRefusal` `UX-8`; from 0.5.0 each section's own
stylesheet test reads it out of `studio.css` by its header. 0.6.0 appended `M1`, `X3`, `M3` (tested in
`DeadLetterGroupsTests`), `M2`, `X1`, `X2`, `M47` and `UI-0.6` (tested in
`StylesheetTests.UiSweep`), in that order. 0.6.1 appended `UI-0.6.1`, tested there too. 0.8.0 appended `0.8-B` and `UI-0.8`; 0.9.0 appended `0.9-A` (the plan analyzer, tested in `PlanAnalyzerStylesheetTests`). `UI-0.6` holds the file's one rule for a bare link, `:where(.ms-studio a)`:
no specificity, so any rule that names a link wins over it. Earlier releases' sections: decision-notes.md, D26.
0.10.0 appended `0.10-Q35` (accepted checks) `0.10-A` (the plan facts panel, tested in `PlanFactsStylesheetTests`) and `0.10-B` (Compare and the settings what-if,
tested in `PlanCompareStylesheetTests`) and `UI-0.10` (the sweep's wrap for a node's values, tested in
`PlanUiSweepStylesheetTests`), in that order.
1.0.0 appended `1.0-UIFIX` (menus and the rail's credit), described next. 1.2.0 appended `1.2-H-A`, `1.2-H-C`, `1.2-FLOW`,
`1.2-H-B`, `1.2-SHAPE` (SHAPE-B's event rules at its end), `1.2-INDEX`, `1.2-STORES`, `1.2-LOCKS`, `1.2-TENANTS`,
`1.2-FLOW-LINKS`, `1.2-A11Y`, `1.2-POLISH`, `1.2-HEADER`, `1.2-FIND`, `1.2-UX`, `1.2-FINAL` and `1.2-FINAL-FIX-4`, in that
order; `1.2-FIND` re-declares
`1.2-HEADER`'s phone gaps on purpose (the Find box needs them), and `1.2-UX` (the UI sweep's fixes) re-declares the
Projections table's widths, `1.2-POLISH`'s Triggers name wrapping and the Overview's stat cards; `1.2-FINAL` and
`1.2-FINAL-FIX-4` re-declare the Projections table again (seven columns, the version and shard count in the name cell).
The Kafka module's sections are headed `KS-…` (`KS-SHELL` to `KS-PUI`, with classes prefixed `ms-k-`; D34), after the Marten ones, then `V2-C`, the shell's front page with one tile per module. The page-anatomy work (D55) appends `UX3-KIT` (the shared page parts, tested in `StylesheetTests.Ux3Kit`), `UX3-PARTS` (the fact line, stat links, finding row and collapsible, tested in `StylesheetTests.Ux3Parts`) and then one `UX3-…` section for each family of pages it converts, `UX3-BRAND` (D56), and last `UX3-LOOK` (how the tokens are used, below; tested in `StylesheetTests.Ux3Look`), the one section that restyles classes earlier sections own, on purpose, and declares none of its own. The final verification pass appended `UX3-FINAL` (tested in `StylesheetTests.Ux3Final`) among the page sections, after `UX3-POLISH-2` and before `UX3-BRAND`. The one part of the stylesheet that is not appended is its top: the `@font-face` rules (section 0), the two font tokens in the token block (D56), the `--ms-control-height` and `--ms-chip-height` tokens and the compact density block in section 1 (#206, and the chip height of task mczr), and the document's `color-scheme` beside each theme (#306, D56), which come before everything because everything uses them. The rail's host title is an edit in place too: `.ms-sidebar-brand-title` sits beside `.ms-sidebar-brand-text` among the rail's rules (#255), and sets none of the narrow rail's clip, which `.ms-sidebar-brand-text` keeps (`StylesheetTests.Shell`). The third edit in place is the base font rules after `.ms-studio`: `:where(.ms-studio) :where(button, input, select, textarea)` takes `font-family: inherit` and `:where(.ms-studio) :where(code, kbd, samp, pre)` the code font, with no specificity, so no element draws in a browser default and any class that sets a font still wins (D56; `FisherFinalBrowserTests` walks the Fisher sample for a visible element whose first family is not Plex).

**A shared base is the one exception to "appended" (#207).** Section 27 (*Chips and the capability popover*) holds two shared bases: the chip's base rule and its modifiers (a tone, a shape, the code font), and the count's (`.ms-count`, a solid pill for a number, with the tones `-danger` and `-warning` and `-dot` for a badge with no number; the sidebar's `ms-nav-badge` rides on it for its place in its row, and the shell's `StudioNavBadge` carries a tone, which the markup spells as the count's class). Both are edited in place by the packet that changes them, and no later section re-declares a base selector or a modifier as such. A page's own layout (a margin, a position, an overflow) and what only it draws (a hue, a legend stripe) go in its own appended section, on its own class, which wins over the base by source order on purpose; a rule that scopes the base's class to one page (`.ms-plan-table-node .ms-chip`) is such a page rule. A page class whose declarations all moved to the base stays in the markup as a hook with no rule, so that a test or a script that selects it keeps working. The chip's modifiers are `ms-chip-` and a word: the tones `success`, `warning`, `danger`, `info`, `executing` and `accent` set the border, the fill and the text from one token pair (the full tint, and no chip keeps the page's text colour to be readable: `StylesheetTests.ChipFamily` measures each tone's text on its fill in both themes against 4.5:1), and a chip that is no tone draws its outline in `--ms-color-border-strong`, the base's, as every chip with a rule of its own for it does; `muted` (the muted text colour), `flat` (no border), `square` (the small radius), `mono` (the code font) and `dashed` each set one thing, and `interactive` is a pointer, the hover fill, the page's font and no underline on a link, in a table cell and the other containers whose link rules would otherwise underline it. A chip's padding is the base's, `0 var(--ms-space-sm)` (8 px comfortable and 6 px compact; there is no size modifier), and its height is one per density: `--ms-chip-height`, 22 px comfortable and 20 px compact, declared beside `--ms-control-height` in the token block of section 1 and in the compact density block. The base takes it as `min-height`, not `height`, so a chip that wraps does not clip, and no rider sets a height, a line height or a vertical padding of its own; `ms-event-chip`, which keeps its own hue, takes the same height in its own rule, and `ms-count` keeps its own 1.25rem. A class moves onto the base when nothing visible changes and its residual costs fewer declarations than the move saves, and it stays off the base otherwise. A rider keeps in its own rule what the base cannot say, and that includes the undoing of what the base says and the class does not: `ms-follow-pill` keeps a wider inline padding, a pointer and `white-space: inherit` (the class never set the wrapping, so it takes it from where it stands, and the chip's `nowrap` would otherwise change that), and `ms-index-flag` keeps `display: inline-block`. The undos are what a move costs: a class that inherits its text colour, weight or wrapping, that is not an inline-flex box, or that sets one of those differently, pays one declaration for each, and it stays off the base when those add up to as many as the move saves; the classes that stayed off in #207 (`ms-db-chip`, `ms-event-meta-chip`, `ms-holders-tag`, `ms-search-chip`) are the ones where they did. A badge is a chip: the 36 uses of `ms-badge` (tinted text with no box before) are `ms-chip ms-chip-flat` and their tone (`ms-badge-warning` is `-warning`, `-deleted` `-danger`, `-tenant` `-info` and `-subclass` the plain chip, both in the code font, `ms-chip-mono`), and the `ms-badge*` classes stay in the markup as hooks with no rule, because tests select them. `StylesheetTests.ChipFamily` holds each tone's token pair and its contrast on its own fill in both themes, what each modifier and each rider declares, the chip height, the base's place before every class that rides on it (the riders are found in the markup, not listed), that the link chip outweighs the shell's table link rules, that no later section re-declares a modifier, and that each badge is a chip in its hook's tone; `StylesheetTests.CountFamily` holds the count's base, its tones and its dot in the same way.

## D55

**D55 — Page anatomy: every page leads with what the visitor came for.** The pages were built feature by feature, each
packet adding its block where the last one ended, so the content a page exists for came to start below its notes, its
status boxes and its rare actions (measured: decision-notes.md, D55). Six rules hold every page of every module:

1. **The first screen is the page's job.** A page names one main content (a grid, a timeline, a document, a list of
   findings) and marks its element `data-ms-main`. At 1440×900 it starts within 300 px of the top of the window, and
   only its own controls stand above it. The budget is measured on the quiet page: a notice that stays (rule 4) and an
   attention tile of a monitor stand above the main content when there is something to say and may push it down, so a
   test subtracts their rows before it compares with 300. On a workbench the input stands above the result by design: there the
   result starts within 48 px of its input and within 450 px of the top. Every settled state of a page has exactly one `data-ms-main`: the content, or the empty state, refusal, capability notice (with its gate
   paragraph, inside one marked element) or error that stands in for it; the loading line carries none, since the browser tests wait on the marker as the sign that the page has loaded.
2. **Input and output touch.** Between an editor or a filter and its result there is one bar at most: what the run did
   on the left, the result's tabs and its export on the right.
3. **What belongs together sits together.** An action is on the thing it acts on, facts about a result are tabs of the
   result, and nothing is shown twice.
4. **One line of standing text; the rest on request.** A page's explanations go in its `About`, closed until asked
   for, and a note about one control in an `InfoHint` beside it, in both cases word for word. A notice that changes
   how to read what is on screen stays visible, as one sentence (the list is below): **a notice is never cut**. "One line"
   means one sentence, drawn whole, which may wrap; "may open" means its body (a link, the rest of what it says) opens,
   never the sentence itself, and a notice with no body is a plain line, not a fold. What explains a notice rather than
   says it is its note, an `InfoHint` beside it, word for word.
5. **Weight follows importance.** One primary button per view. The danger style belongs to the button that confirms a
   destructive step, in its dialog; the control that opens the dialog is neutral, and a rare action is an item of a
   `⋯` menu. A number is drawn as a tile only when it links to what it counts.
6. **Same thing, same shape.** A page is one of five shapes, built from the shell's shared parts.

| Shape | Pages | Layout |
|---|---|---|
| List | Documents, Streams, Tables, Event types, Tenants, Stores, Activity, Kafka topics | A filter row, then the table |
| Workbench | Query (its three modes), Plan, Kafka Search, Tail and Related | Input, one bar, then the result, which fills the rest of the window |
| Detail | Document, Stream, Row, Table, Kafka record, Kafka topic | One identity line with the actions, then the thing itself, facts at the side |
| Monitor | The overviews, Sessions, Projections, Replication, Storage, Maintenance, Statements, Server | One status line that links to what needs attention, then the main table, detail on request |
| Report | Health, Connection, Configuration, Schema, Kafka settings | One row per finding or setting, opening in place |

**The notices that stay visible** (rule 4), each as one sentence, whole, that may have a body to open: the anonymous banner; `WriteRefusal` and
`CapabilityDisabled`, which name the property a host sets (D4); a scope a result crosses or narrows without being
asked (the console's "all tenants", a where clause's tenant and deleted chips); a result that is partial (the capped
and truncated chips, the Kafka module's "What this result does not cover", D38); the outcome or the error of an action
the visitor took; an empty state. A menu item that cannot be used is drawn disabled (`MenuButton.DisabledItems`: it
stays in the keyboard order and does nothing when chosen) and says why in its second line, never left out. That line is
the refusal's notice: an action refused in a closed menu needs no standing line of its own, while a refusal of a control
that is on screen, such as an Edit button, stays a line. A menu names the page it belongs to (`MenuButton.Owner`, required: `Owner="this"`, or `Owner="null"` with a comment for a menu whose items change no page state), which renders after an item runs, so no page writes its own `StateHasChanged` for a menu item.

**The shared parts** are the shell's, in `Components/Shared/`, so every module draws the same thing. `PageHeader` is
a page's title row with its actions, an optional identity line and the page's `About`, and a detail page puts its id
inside the `h1` with `TitleDetail`, so a visitor moving by headings hears which row, stream or document it is; `InfoHint` is the `ⓘ` button
that opens a control's note in a popover, placed by its own anchor as a menu is (its target is 24 px square, WCAG 2.2's 2.5.8, and its box in a line is one line of text, so a note never makes a fact, a cell or a header taller), and with a `Text` it is one quiet
text button (`read-only ⓘ`) whose accessible name is still its `Label`. A control whose note moved into a hint keeps
it as its description: the hint takes a `NoteId`, by convention the control's id and `-note`, and the control names
it in `aria-describedby` beside any description it already has (a closed popover still gives its text to the control
that names it). `Workbench` is the workbench shape (its zones
are `Editor`, the input, then one bar of `Actions`, `Status` and `Tools`, then `Result`, which it marks
`data-ms-main`; the first is not called `Input` because Razor reads a child element of that name as the HTML one).
From 1024 px a workbench's scroll region fills the rest of the window and scrolls inside: `martenStudio.workbench`
measures each scroll region (a `TableScroll` that is the result's direct child, or an element with
`ms-workbench-scroll`) and keeps two distances on the region itself: `--ms-workbench-top`, from the top of the
document to the region, and `--ms-workbench-below`, from the region's bottom edge to the bottom edge of `.ms-content`.
So neither what stands above the region in the result zone (a warning strip, an error) nor what follows it (a pager,
a folded disclosure, the footer) makes the page scroll as well. A property is written only when its value changed, at
most one pass runs between two frames, and a region the renderer draws is measured at once, before anything reads it.
The distance below relies on `.ms-content` being as tall as its content and no taller: on a short page the layout's
empty `1fr` row takes the slack, not the content. With more than one scroll region on a page the script measures them
from the last to the first and takes the later regions' heights out of the distance below an earlier one, so the
measures settle: the first region takes the window, a later one its 16rem floor, and the document may scroll. A
region that takes no room (hidden, or inside a closed disclosure) is not measured until it does. The stylesheet's `UX3-KIT` section caps the region at the window
less both distances (never under 16rem), makes it `position: relative` (a visually hidden live text inside it would
otherwise escape and lengthen the document) and makes its own table's header row sticky. Below 1024 px the page
flows. `FactLine` (with its `Fact`s) is one line of numbers that link nowhere, a middle dot before each fact that
the stylesheet draws and no reader reads, clipped at the start of a row so a wrapped row never starts with it, wrapping between facts; a fact is never wider than its line, so a value longer than the line breaks inside its own fact (its label stays whole) and is never cut; `Fact.OnClick` reveals a same-page target (Blazor raises no `LocationChanged` for a `#fragment` link); a `Fact` with an `Href` is one link with its label underlined, and
`LabelFirst` puts its label before its value; a `Note` (with `NoteLabel`, and a `NoteId` for a control that names it) is an `InfoHint` after the label and value, inside the fact and outside its link, for what a value means or the whole of a value the fact shows short (the platform, `self-hosted`, with "no provider marker found" in its note), never a tooltip alone, which neither a keyboard nor a touch screen reaches. `StatLinks` (with its `StatLink`s) are tiles that are links, for numbers that
matter and have a list to go to; only the tone (`""`, `"warning"` or `"danger"`) colours a tile, and only an accent on its left edge: the
value keeps the text colour (a warning yellow does not reach 3:1 as text), and a hover changes the border, never the background. `FindingRow` is a finding or a setting as one native `<details>` row that opens in place: its summary line says
the severity in a dot and a word (`critical`, `warning`, `info` or `ok`: colour is never alone), a code, a subject and the
finding in one line that wraps and is never cut, with room for chips or counts at its end; an optional `HeadingLevel` (0, or 2 to 6) wraps the subject and the summary in a heading of that level, so a page of findings keeps its heading list (the Health page draws `h3`); `Open` is read once, when the row is first drawn, and
the visitor's toggle is the browser's; its marker is drawn by the stylesheet, as the connection page's disclosure draws it. `Collapsible` is an optional panel that folds where it stands: a `<details>` with a
required `RememberKey`, which `martenStudio.remember` restores and stores per browser as it does a page's About. `Attention` marks a panel that holds something needing attention: it is drawn open and carries `data-ms-current`, so the script opens it on arrival whatever the browser remembered and stores nothing of that opening (the Wolverine module's Endpoints panel, for a latched sender); an optional `Id` is the element's id, for a link that lands on it. A tone and a
severity are strings checked against their fixed set, so none of the four adds a public type to the shell's API baseline. These four
were built in one packet (`UX3-PARTS`, section `UX3-PARTS` of the stylesheet) so that the page packets of phases 2 and 3
share them instead of each drawing its own; a part a later shape needs that is not among them is built with the first page that
draws it. The first such part is `LineDisclosure` (`UX3-POLISH`), one sentence on one line in one of two kinds, a string checked against a fixed set as `FindingRow`'s severity is, so the shell's API gains no type. A **notice** is the studio's own sentence that changes how to read the screen (the Statements window, the Dead letters parking notice): drawn whole, wrapping, never cut and never in a closed fold; with no body it is a plain line, and with a body (a link) the sentence is the summary of a `details` and only the body opens. A **datum** is text that comes from the object (a table's comment, a definition, a value): one line cut by an ellipsis while it is closed, whole when it is opened. The rule that tells them apart: the studio's own sentence is a notice, and text from the object is a datum. The SQL console's editor grows with its text (`QueryEditor.MaxRows`: two rows, then as tall as its text up to twelve, then it scrolls inside itself): the stylesheet does it with `field-sizing` where the browser has it, and `martenStudio.query.autosize` sets the height from the typed text, in the browser and with no round trip, where it does not. Every error the query alert draws is the outcome of the visitor's own action, so it is a light notice with a danger edge and never a danger fill; its excerpt is drawn only where the caret is past the start of its line.

**A collapsed JSON node says what is in it.** In every viewer of the studio a container drawn collapsed shows one
line: a preview of its direct members, then its count (`JsonPreview`, beside `JsonModel`). The preview is built from
what the model already displays, so it shows nothing the open tree would not: at most 160 characters, a key cut at
48 and a string or a number at 32, a nested container as `{…}` or `[…]` only, each key and string in a bidi isolate.
It is `aria-hidden` (a screen reader hears the key, the count and the expanded state), is cut by the row's edge, and
its class is `ms-json-peek`: `ms-json-preview` is the Documents list's own capped viewer. It is what lets rows of
documents start collapsed, as the Query page's where and LINQ modes do.

**How the tokens are used (`UX3-LOOK`).** One level of box: a table is bordered, and the section, card and scroll region round it are not
(`.ms-section`, `.ms-config-card` and `.ms-database-card` draw no border, background or shadow; inside `.ms-table-wrap` the wrap is the box and the
table draws none). A stripe on the left edge is for what asks for attention: three pixels or more, and only in the warning or the danger colour;
an `info` or `ok` finding says so with its dot and its word, a note is a tinted box, and primary, info, success and neutral are never a stripe. Three
kinds of bar stay by design and are not decoration: a focus or selection mark, a colour code that a legend explains (diff rows, plan heat, graph
rows), and a thin guide line. Uppercase is for column headers (`thead th`) alone: a section heading keeps its grey and its hairline and is sentence
case, and a row's or a group's header, a label, a chip, a status word and a column of identifiers (the console's, a document's members) keep their case,
since an identifier is never uppercased. The code font (`--ms-font-mono`) is for identifiers, code and the numbers in tables; a status
word, a label, a count outside a table and a fact's value take the UI font with tabular figures, while a badge that names a tenant, a subclass or an alias, and
an event's metadata key, are identifiers and keep the code font. Where a sentence stands in for a value ("could not be determined"), the sentence is
not set in the code font and the value is. A table row is 32 px in the comfortable density and 28 px in the compact one (`--ms-row-height`, with `--ms-row-pad` of 3 px or 2 px above and
below its cell, so a 24 px copy button fits either); `--ms-control-height` (32 px, 28 px in compact) sizes the icon button and the pagination button, and is the floor (`min-height`) of every other button: a small
button (`ms-btn-sm`, whose padding and type alone are lower than the floor) is the token's height, and a plain button's height is its padding's, 36 px in comfortable and
32 px in compact, so it is lower in compact and never below 24 px; the header bar is `--ms-header-height` (56 px, 48 px in compact), which keeps it within 1 px of
the rail's brand block, whose height is its padding round the mark; the density is a preference of the gear menu (#206), `data-density` on `.ms-studio`, and the
compact block in section 1 of the stylesheet moves tokens only; a row whose cells are top-aligned (a document's, a grid's, a key and its value) gets the same height from its padding, so its one
line is centred, and a finding row has the same minimum height. `ms-btn` is the one button class, with `ms-btn-primary` and `ms-btn-danger`; its old alias `ms-button` is gone
(`StylesheetTests.No_ms_button_class_token_remains_in_src`), and a link in a table underlines on hover, except a button's.

**What a visitor folds stays folded, and there is no setting that hides elements.** A setting would leave the default
as it is, every hideable element doubles the layouts to test, and some boxes are warnings. The density preference is not such a setting: it changes spacing and
hides nothing. An optional panel folds
where it stands instead, and the browser remembers it: a button with `data-ms-toggle="<key>"` and `aria-controls`
shows and hides its region (a page's `About` is one, under `about:<its key>`), and a `<details data-ms-remember>`
keeps its own state. The server renders such a region closed and never changes that; `martenStudio.remember` opens
what this browser's visitor opened, from one `localStorage` item (`ms_open`) and never the cookie that
`martenStudio.prefs` falls back to, because it is nothing the server needs on every request. A page that must bring
a panel up itself calls `martenStudio.remember.show(key)`. The restore runs from the head script (D24), so a remembered
fold or panel is restored before the page's first paint and nothing moves when the rest of the scripts arrive.

**The rail's sections fold the same way, drawn open.** Each section of the rail is a `<details class="ms-rail-fold">` with
`data-ms-remember="rail:<module>/<section>"` (the rail's key is the module's and the section's title), rendered open: a visitor
who never folds sees the rail as it was, and the script closes what was folded before the first paint. The section that holds the
page on screen carries `data-ms-current`, and `martenStudio.remember` opens it **on arrival** (a load, or a navigation that moves the
attribute to it) whatever was stored, and never stores that opening: arriving is not a choice. A visitor's own click on its summary folds
it like any other section and is stored; when the attribute moves away (a navigation) the script gives the section back its stored
fold. A folded section's summary wears the badges of its entries, each named by its own `aria-label` as an entry's badge is, so the
summary's name (its content: the title, then the badges) holds them only while it is folded, since the strip is not drawn while the
section is open; what needs attention is never folded away. Below 1024 px the rail is 56 px wide and a section is its chevron: the same
fold, a tooltip with the section's name, the heading's text hidden by the rail's own rule (a clipped copy of the title,
`.ms-rail-fold-name`, names the summary there), the summary focusable and Enter and Space toggling it. The front page's tiles show
the badges the rail last read, in words (`StudioRailBadges`, which `NavMenu` publishes after each of its reads and the front page
only reads: no new read and no poll), and the database kit's home marks the module's home body as its main content.

**What holds it.** `PageAnatomyTests` lists every page as converted or not yet, a list that only shrinks, and checks
that a converted page marks its main content. `StandingProseTests` counts the standing paragraphs of every component
(a `<p>` outside an `About`, an `InfoHint`, a dialog and an empty state) in a baseline that only falls. The Marten
browser suite's `PageAnatomyScenarioTests` measures a converted page in Chromium: that the rail's folds are remembered and restored before paint, that a workbench's result touches
its input, how many rows fit, that the document does not scroll while the region does, where a menu opens, and that
what a visitor folds is still folded after a reload.

## D56

**D56 — The studio ships its own typeface, palette and mark.** The shell looked like the stock slate and blue of any admin
template; the owner chose its own look from a brand sheet (2026-12-14: typeface pair B, palette 1 and mark X). Three parts, each held by a test:

1. **The typeface is IBM Plex Sans and IBM Plex Mono**, under the SIL Open Font License 1.1, as WOFF2 in the shell's
   `src/DataStudio/wwwroot/fonts/`, served under `_content/DataStudio/fonts/` with the licence beside them (`OFL.txt`, the upstream
   text with IBM's copyright line). **The files are IBM's own, unmodified**: `fonts/split/woff2/IBMPlexSans-{Regular,Medium,SemiBold,Bold,Italic}-Latin1.woff2`
   from the npm package `@ibm/plex-sans` **2.0.0** and `IBMPlexMono-{Regular,Bold}-Latin1.woff2` from `@ibm/plex-mono` **2.5.0** (both from
   github.com/IBM/plex), kept under those names, and each `@font-face` carries the `unicode-range` of the same package's `css/ibm-plex-*-default.css`.
   To update: fetch the new package's tarball from the npm registry, copy the same seven files over, copy the `unicode-range` of each from its default
   stylesheet, update the two versions here and re-run `StylesheetTests.Brand`. Only the faces the stylesheet uses are shipped: Plex Sans 400, 500, 600
   and 700 (the values of `--ms-font-weight-normal`, `-medium`, `-semibold` and `-bold`) and its 400 italic (the stylesheet's `font-style: italic`
   rules, so they are the face's own and not a synthesized slant), and Plex Mono 400 and 700, a heavier code weight being the nearest the browser has
   (the few italic rules in the code font are still slanted by the browser). The shell package's licence expression is `MIT AND OFL-1.1`. `@font-face` rules open `studio.css` (section 0), with `font-display: swap` and a `src` relative to the stylesheet (`../fonts/…`), which is
   what resolves under the mount and its mirror (D11); `--ms-font-family` and `--ms-font-mono` name the face first and keep the system stacks
   behind it as the fallback. Nothing is fetched from a CDN, and the rules are in the stylesheet that only the studio's own document loads, so
   nothing reaches a host's page (the first constraint of AGENTS.md). Adding a face means using it first: `The_fonts_shipped_are_the_faces_declared_and_the_weights_used`
   fails a font file no `@font-face` names and a sans weight the stylesheet does not use, or uses without a file.
2. **The palette is Harbor**: cool grey neutrals with a green cast, one deep teal accent, and the status colours kept apart from it (info is
   blue, running violet), in both themes. The 26 colour tokens were edited in place in the four theme blocks of section 1 and in the two
   later muted-text overrides (`1.1-UX-FIX-B` and `B2`, whose banners still quote the slate values), and the JSON viewer's chrome tokens follow the
   surfaces. Text on a status fill follows `--ms-color-text-inverse` (the nav badges and the anonymous banner), so a badge passes in the dark
   theme, where a fixed white did not. **The contrast tests read the stylesheet**: `StylesheetTests.Brand` parses the token values of each theme
   block (the light and dark system spellings and the two explicit themes, the later declaration winning), asserts the spellings agree and the
   whole palette is declared, and measures every pair the studio draws (text, secondary and muted text on the page, the surface, the table head and the
   hover surface; the accent as text and as an edge; button text on the accent; each status as text, on its notice and as an edge; badge text on the
   danger and warning fills; the control edge) at 4.5:1 for text and 3:1 for an edge. A palette change moves the numbers, and a value that fails fails the test.
   **What the browser draws itself follows the theme too** (#306): a scrollbar, a date field's button and picker, a checkbox, a select's open list. The
   document declares `color-scheme: light dark`, and an explicit theme's scheme is declared on `:root:has(.ms-studio[data-theme="…"])` rather than on
   `.ms-studio`, because the window's scrollbar is the document's (`StudioScenarioTests` asks the browser). A control that keeps a browser border or
   background turns with the scheme, so a button's class resets both.
3. **The mark is the sliced D**: a D cut into three rows, on its own accent tile, drawn by hand as one rectangle and two paths on a 32 unit
   grid (`Components/Shared/BrandMark.razor`; no icon library, no font outline). Its tile is `--ms-color-primary`, its D `--ms-color-text-inverse` and its
   slices the tile's colour again, by classes of the `UX3-BRAND` section, so it follows the theme. The rail draws it at 24 px beside the wordmark in
   the wide rail and alone in the 56 px one; the front page draws it at 36 px beside the title; `wwwroot/favicon.svg` is the same drawing with the
   two themes' accent in its own `style` element (`prefers-color-scheme`), which is the one place a colour is a literal, held equal to the tokens by a
   test. The wordmark (`BrandWordmark.razor`, "Data Studio" in a monoline alphabet drawn from paths) is used only while the host's title is the
   default, the one text it can draw; a host's own `Title` is set as text, in the UI face, and the title is the rail's accessible name either way.

Fonts and a hand-drawn mark are not a UI, CSS or icon library under hard rule 3: the studio ships a typeface under an open licence and drawings of
its own, and nothing in either is a component, a class set or an icon set that a host or the studio takes a dependency on.

## Menus and the rail

**A popover is placed by its own anchor, never by the user agent.** A `popover` is a top-layer element, and an unplaced one is
centred in the viewport over whatever is there: the Health page's Snapshot menu (a `MenuButton` with only `.ms-menu-popover`)
and the JSON viewer's copy menu (`.ms-copy-menu`) opened that way, because neither class had a `:popover-open` rule. So
`MenuButton` itself gives its button `anchor-name` and its popover `position-anchor`, inline, by a name made from the button's
id (`--<id>-button`), and the stylesheet's placement rules (`.ms-menu-popover`, `.ms-doc-copy-popover`, `.ms-db-copy-popover`)
anchor to that name and flip when there is no room; a new class given to `MenuButton` needs no rule of its own to be placed,
and two menus on a page never share a name. The JSON viewer has one menu for every row, so `studio.js` gives
`--ms-menu-invoker` to the key button that asked for it (or, from the keyboard, to the focused row's key) and
`.ms-copy-menu:popover-open` anchors to that. A popover in the top layer still needs a Playwright check: where it lands is the
browser's layout, and no bUnit test sees it (`PostgresMenuScenarioTests` measures each menu against its button). The
item detail of the Snapshot menu is prose and takes the UI font; a copy menu's details are values (names, statements) and
stay in the code font.

**The rail's own column sticks to the window.** `NavMenu` wraps its brand, list and credit in `.ms-sidebar-inner`, which is
`position: sticky`, as tall as the window and scrolls inside itself; the `aside` round it keeps the page's full height for the
rail's background and border and is therefore `overflow: visible` (a scroll container would be what the column stuck inside).
The credit is the column's last child with `margin-top: auto`: at the foot when the list is shorter than the window, after the
list when it is longer, and never over it. It is three `.ms-rail-credit-line` blocks (product and version, licence, author).
On the 56 px rail (at 1024 px and below) it is clipped out of sight the way the entries' names are, and stays in the
accessibility tree.

**The rail brings its active entry into view once for what it draws.** `NavMenu` keeps a key of the page and the section titles
and entry labels the markup drew, built by the markup itself while it renders (never read from state afterwards, which the
scope's facts, written on the thread pool, can have moved), and calls `martenStudio.scroll.revealWithin` only when the key
differs from the last one revealed for. An address is not in the key (a scope switch changes every address and moves no row,
so a visitor who has scrolled the rail away is not scrolled back), and a badge never is.

**The rail's entries have one definition, which Find reads.** `StudioRailEntries` (scoped, in the shell) holds which sections and entries are
shown for a circuit and the link each one wears, with its module's `IStudioModuleRail.Decorate` and `IsShown`; `NavMenu` draws it and the header's
Find box (`HeaderFind`, the one frame the database kit's `FindBox` also composes) offers it as its Page group, on Enter only, so Find can never
show or open an entry the rail hides and a page it offers grants nothing (D44). A page with no entry (a detail page, a topic, a record) is not offered.

## Time zone

**A visitor's default time zone is their browser's, not the server's.** The prerendered document is drawn in the server's zone
(the zone of the host, or of its cookie when the visitor chose one). When the circuit starts and the visitor has **no stored
zone** (no `ms_tz` in `localStorage` or the cookie), `StudioLayout` asks the browser once for its IANA id through
`martenStudio.timeZone.get` (`Intl.DateTimeFormat().resolvedOptions().timeZone`, in `studio.js`) and, when
`TimeZoneInfo.TryFindSystemTimeZoneById` knows it and it has the shape of a zone id, `StudioPreferences.TryUseBrowserTimeZone`
makes it the circuit's zone, and every time on screen is spelt again in it (below). Nothing is stored (only a choice in
Preferences is), no preference is counted as the visitor's (`PreferenceVersion` does not move, so a choice made while the
browser was being asked still wins), and an id the server does not know, a call that failed (interop loss is caught with
`StudioLiveUpdates.IsInteropUnavailable`) or a prerender leaves the server's zone. A visitor with a stored zone is never asked. The
Preferences select always holds the circuit's zone under its own id, even where the host's list names the same zone otherwise (a
Windows host names a zone by its region: "Europe/Kyiv" for the Helsinki visitor's "Europe/Helsinki"), adds the browser's under its
own id as well, and says "this browser" beside it ("Europe/Helsinki (UTC+02:00), this browser"). Every page formats through
`StudioPreferences`, and the Kafka search's absolute window reads the same zone and the same label.

**How the list names a zone (#80, #92), and which function decides.** A zone is listed under its IANA id: a Windows id is converted
(`StudioTimeZones.IanaId`, the host's region first), and CLDR's legacy spellings are replaced by the current names from one closed
table (`Asia/Calcutta` is `Asia/Kolkata`, `Europe/Kiev` is `Europe/Kyiv`, `America/Godthab` is `America/Nuuk`, and so on:
`StudioTimeZones.CurrentName`), **only where `TimeZoneInfo.TryFindSystemTimeZoneById` finds a zone by the current name**; a host that
cannot keeps the spelling it can read. `IanaId` applies it to every id it returns, so the select's values, the label of the selected
zone and the Kafka window's zone label cannot differ. A stored zone or a browser answer in a legacy spelling still works and is the
same entry: `StudioPreferences` keeps the current name (the cookie's `Asia/Calcutta` is read as `Asia/Kolkata`, and the select stores
the current name), so there is no second entry, the "this browser" mark stays, and a spelling alone moves neither `DisplayVersion` nor
`PreferenceVersion`. The two obsolete Windows zones (`Kamchatka Standard Time`, `Mid-Atlantic Standard Time`, by id, never by the
localized display name) are not listed; a visitor whose stored or browser zone is one still gets it as an option of its own. A Windows
zone with no IANA name (`British Columbia Standard Time`, which Windows hosts have and Linux hosts do not) is listed **after** the IANA
ids, named by its display name without the system's `(UTC-07:00) ` prefix and followed by the studio's own offset ("Pacific Time
(British Columbia) (UTC-07:00)"), with its id as the option's value, which the host reads back; a zone with no display name is named
by its id. A host with no such zone lists as it did.
The same name is used wherever a sentence names a zone (`StudioTimeZones.NameOf`): the Kafka window's zone label
(`KafkaSearchText.ZoneLabel`, which keeps the offset alone only for a zone whose one name is its id) and the tooltips that say which
zone a time is shown in (`StudioPreferences.SelectedTimeZoneName`), never a raw Windows id where a name can be had.

**A zone change is a display change, never a scope change, and it draws every time on screen in one render pass.** However the
circuit's zone moves (a choice in Preferences, a stored zone read once the circuit has started, the browser's own),
`StudioPreferences.DisplayVersion` moves with it, and nothing else does: there is no event, `StudioState.ScopeChanged` is not
raised, no page reads its data again, no cache is invalidated, nothing is audited and no address is rewritten. `StudioLayout`
cascades the number around everything it draws (`CascadingValue`, not fixed, under `StudioPreferences.DisplayVersionName`), and every
component that spells a time takes it by deriving from `StudioDisplayComponent`, which has no member but the cascading parameter. A
retained page is drawn again only when its parameters change and a page has none, so a value the components take is the one thing that
reaches a page of every module, the pages with no scope gate included; a component that derives draws again, and its children by the
usual rule. `DisplayVersionConventionTests` fails a component under `src/` that calls `Preferences.FormatInSelectedTimeZone`,
`ConvertToSelectedTimeZone`, `SelectedTimeZoneId` or `SinceMarkTime.When` and does not derive from it. What a page holds is spelt again
from the data it holds, so a time is spelt where it is drawn, never when it is read: a string made at load time and kept does not follow
the zone (the rail's health badge holds its glance and a `TitleOf` that spells its tooltip at each draw). A page in the middle of a load
when the zone changes keeps the load and draws what it reads in the new zone; a running search and a live tail are not touched, and a
window typed in the Kafka search's own "visitor's zone" keeps its instants and is spelt in the new one (`OnParametersSet`). A time in a
tooltip that is the same in every zone (a UTC `title`) is not a time to follow. The theme is one attribute on the layout's own root and
has no such value. `StudioDisplayComponent` is public only because the Razor SDK emits every component as `public` and a public class
cannot derive from an internal one; it is a `ComponentBase`, which the public API snapshot leaves out (D20).

## Navigation inside the studio

**The studio intercepts its own navigation.** `StudioRoutes` matches routes itself (D11), so nothing called
`EnableNavigationInterceptionAsync` and every link, Back and `NavigateTo` inside the mount was an enhanced navigation: a `GET`
of the whole page, which the next one aborted (`net::ERR_ABORTED`). `StudioRoutes` asks for interception once, in its
first interactive render, as the built-in `Router` does; a link or Back is then rendered by the circuit, and a page's
`NavigateTo` is a `replaceState` or `pushState` the browser reports back one round trip later. It is confined to the mount by
the studio-rooted `<base href>`, and it is per document, so a host's own Blazor app is untouched. An intercepted address that no
studio page matches is loaded by the browser (`forceLoad`), which is how a link to a file or an endpoint under the mount still
works; a link to a file says `download` or `target="_blank"` as well (`data-enhance-nav` means nothing under interception). After
a location change whose path or fragment changes, `StudioRoutes` scrolls to the fragment as the `Router` does; a page whose
content arrives after its first render reveals its own fragment once drawn (Health, Connection). Nothing waits for a
navigation to land, and the shell writes the scope into the address only after it has read the address's own scope.
A page applies an address's scope once, when the address is opened, and never one the shell wrote (`PageAddressScope`; the
history entry says which): a choice in the header decides the address, an opened address decides the scope.
`data-ms-interactive` on `.ms-studio` is the browser suites' sign that the circuit has rendered and interception is on. No
switch turns it off (`RemovedNavigationSwitchTests`). Apart from the static page before the circuit's first interactive render, the one remaining way interception is off is an ask
that failed (a closed circuit, or another renderer holding it), when the enhanced navigation handles links and `StudioRoutes`
neither force-loads nor scrolls to a fragment.

## Dialogs are native modals

A studio dialog is a `ModalDialog` (`<dialog class="ms-modal ms-confirm-overlay">`) that the server renders with `open`
and `studio.js` upgrades with `showModal()` (`martenStudio.dialog.present`/`release`): focus goes to the element marked
`data-ms-dialog-focus` (a typed confirmation's box, else Cancel; never a danger or save button), Tab loops inside, Esc
calls the owner's Cancel through `OnEscapeAsync`, and release restores focus to the invoker. Interop loss leaves the
rendered overlay (hard rule 15). The shortcut sheet is `ShortcutSheet` in the shell, shown by `?`; its list is
the shell's `StudioShortcuts.Shared` plus `StudioShellDescriptor.ExtraShortcuts`, which is every module's shortcuts in module order (the SQL editor's, the JSON viewer's, a table row's and the plan view's are the Postgres and Marten modules' own), and `ShortcutSheetMatchesHandlersTests` fails when a handler
and the list drift. `::backdrop` is the only new visual. Native `close` events may arrive late: never act on one while
`dialog.open`.

A confirmation is the shell's `ConfirmDialog`, never a module's own. By default it confirms a destructive step: an `alertdialog` whose confirm button
is the only danger-styled one (D55 rule 5), with a typed phrase when the step cannot be undone. With `ConfirmPrimary` it confirms a step that destroys
nothing (the Wolverine module's replay): a plain `dialog` whose confirm button is the view's primary. Focus, Esc, busy and the typed phrase behave the
same in both.

**The dialog for a lost connection is the studio's too** (`ReconnectDialog`). Blazor uses the element with the id `components-reconnect-modal` when the document
has one, and otherwise builds its own, which is white and serif in both themes. Its script sends that element one event per state
(`components-reconnect-state-changed`), and `martenStudio.reconnect` does the rest with no circuit: the sentence and the buttons of the state, Retry and
Resume as Blazor's own dialog does them, and a new page when the server no longer has the session.

- `StudioDocument` renders it in `<body>`, outside the circuit's markup, because Blazor keeps the first element it finds and a resumed circuit draws its
  markup again. The script moves it into `.ms-studio` when it shows it: the theme, the density and the font are that element's.
- It is a modal over any other dialog and cannot be dismissed, since the page behind it does nothing without its circuit. Esc is stopped before it reaches a
  dialog under it.
- It is drawn 0.3 seconds late, so a page that is being left, or a connection that is back at once, shows none.
- It is in every page, closed: a selector that counts spinners, buttons or dialogs in the whole document finds its own.

## Text kept as it is typed is bound

A box whose text the server keeps on every keystroke (a typed confirmation, a filter, a search predicate) is written
`@bind:get="field" @bind:event="oninput" @bind:set="Handler"`, never `value="@field"` beside an `@oninput` handler that
sets the field. With the hand-written pair, the render after each keystroke sends the box the value the server had, and
on a slow connection that arrives after later keystrokes and puts older text back: characters are lost, and a typed
confirmation stops matching its phrase. A bind tells the renderer what the box held when the event was raised, so a
render sends it nothing it already has. `TypedTextIsBoundTests` scans `src/` for the pair.

A box a chord commits (the SQL editor, LINQ mode's order-by box, the JSON editor: Ctrl+Enter, Ctrl+S, Esc) is bound on
`change`, and the script raises `change` on the box (`martenStudio.commitField`) before it calls the server: interop
carries no field value, so without it the render after the chord would erase the keys typed since. A date-and-time box
is bound on `change` too, because a browser commits it part by part while it is still being typed in; its `type` is not
written as a literal, so that it binds as text and not as a `DateTime`.
Its setter keeps the value to the minute (`KafkaLocalInput.Minutes`): the `change` event hands the component the value with
seconds added, while the renderer records the box as holding the browser's own text, and a field that differed from that
would be sent to the box again on every render.

## Circuit state stays on the dispatcher

`StudioState` (the database modules' scope) and `KafkaState` (the Kafka module's cluster) are a circuit's state, and their events'
handlers are component code: a page clears what it showed, draws "Loading..." and only then reads again, and Blazor refuses a render
from any thread but the circuit's dispatcher. So neither state lets go of its caller's context: no await in them says
`ConfigureAwait(false)`. Every caller is a component, on its circuit's dispatcher, so the fields a state changes and every handler it
calls, the second as much as the first, run there too. Until task 85p5 they did say it, and after a read that completed on a thread-pool
thread (a tenant searched for in a store's databases, a page's reload) the next handler ran there: its render threw, the state logged "A
Data Studio page failed to handle a scope change", and the page stayed on "Loading...".

The fix keeps the context in these two states rather than wrapping each subscription in the component's `InvokeAsync`: it is two
files instead of every subscriber, and it also keeps a state's own fields from being changed on one thread while a page reads them on
another. A caller that is not on a dispatcher (a service, a timer) must not call them. `StudioStateDispatcherTests` and
`KafkaStateDispatcherTests` drive each state through Blazor's own dispatcher with reads that complete on another thread, and hold the
rule at the source too. The other services whose events reach components (the toasts, the health mutes, the stores' checks) may raise
them from any thread: no handler of theirs touches a component's state before it marshals through `InvokeAsync`.
