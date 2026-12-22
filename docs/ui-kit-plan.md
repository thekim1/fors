# Plan: one UI kit for Fors and Källa, and a calmer Usage page

Status: **in progress**, started 2026-12-22 on `main` after the admin UX plan (#175 to #183) was finished.
This page is what the implementation is checked against. If the work needs to differ from it, this page is changed first,
in the same pull request, with the reason. It is removed when the last work package is merged.

## Goal

> Controls that stand together look like they belong together, every list is filtered the same way, and every figure on
> the Usage page answers to the filters above it. Fors and Källa get this from the same files, and a copy that has
> drifted is noticed.

The goal is met when all of these are true:

| # | Check | Today (measured 2026-12-22, demo data) |
|---|---|---|
| G1 | No row on any page mixes control heights, at 1280 and at 390 px | 5 rows at 1280 px, 2 at 390 px |
| G2 | With no filter set, the filter bar is one line at 1280 px and at most two at 390 px, on every page | Usage: 2 to 3 lines and 304 to 382 px at 390 px; PII incidents: 2 lines and 330 px |
| G3 | One component draws every filter bar | 9 hand-made rows in 8 views |
| G4 | Every filter shown above a figure or a list on *Usage* changes it, and the export too | Key, model, provider and outcome do not change the summary; no filter but the period changes the export |
| G5 | The kit's files import nothing of the app, and a test says so | Not checked |
| G6 | Källa takes a new kit with one command, and its CI fails when a copied file was edited there | Copied by hand; 17 drift warnings, never a failure |
| G7 | Nothing is lost: every filtered address that works today still works, WCAG 2.2 AA in the three themes and at 390 px, targets at least 44 px on a phone | Holds |

**Not in this plan:** new colours, fonts, icons or radii; a new component framework; the order of the menu; Källa's own
pages. The gateway is not touched.

## What is wrong and why

- **Sizes.** `UiButton` md is 36 px, sm 32, form fields 40, chips 36, a segmented control 36 with 30 px segments. A search
  box beside chips is therefore 4 px taller, and *Clear filters* and *Look up* 4 px shorter, than what they stand beside.
  An icon-only button is 32 × 36. On a phone the 44 px target is added by hand in 14 places and forgotten in others.
- **Chips look randomly sized.** A native select is as wide as its *longest option*, not the chosen one: *Team: All
  teams* is 118 or 215 px wide depending on what teams exist.
- **Filters take the page.** *Usage* shows all eight whether used or not. On a phone they fill the first screen.
- **The Usage page needs a footnote** to say which filters its summary ignores.
- **Copying by hand does not hold.** Källa's lock lists 59 files from Fors. A menu fix (opening inside a drawer) is only
  in Fors, an accessibility fix to the same file only in Källa.

## How to share: what was compared

| Option | Verdict |
|---|---|
| **A self-contained set of source files with a list, copied by a script and checked in CI** | **Chosen.** It is what both repositories already do, made strict. Builds offline, no account, no new dependency |
| npm package on npmjs.com | An outside account and a release for every small fix, for two consumers. The chosen set can become this later, unchanged |
| npm package on GitHub Packages | Needs a token to install even public packages ([GitHub docs](https://docs.github.com/en/packages/working-with-a-github-packages-registry/working-with-the-npm-registry)), so nobody outside could build two public repositories |
| Tarball from a GitHub release, or a git dependency | npm 12 refuses both unless a project opts in (`allow-remote` and `allow-git` are `none`; checked with npm 12.2.3) |
| Git submodule or a third repository | A third place to review and release, for two consumers |
| A ready-made library (shadcn-vue, PrimeVue, Vuetify) | Replaces a design that meets WCAG 2.2 AA in three themes, and every page in both products, to fix sizes and filter rows |

## Design

**One size.** `--ctl` is the height of every control that can stand in a row (button, field, select, chip, search,
segmented control): 36 px, and 44 px on a phone. `--ctl-sm` is 32 px, also 44 on a phone, and only for a button that stands
alone in a table row, card or notice. A button and a field of the same height is also what
[Carbon](https://carbondesignsystem.com/components/button/usage/) prescribes. The phone height is in the token, so no
component or page adds it. Tabs are navigation and keep their 40 px (44 on a phone).

**One filter bar** (`FilterBar`), in this order: search, period, chips, *Add filter*, *Clear filters*, and the number of
matches at the end.
- A chip is as wide as the chosen value. It stays a native select, for the keyboard and screen readers.
- A page names its few **main** filters, always shown. The others are under *Add filter* and appear as a chip when chosen or
  when the address sets them, so a set filter is never hidden. A page with few filters has no *Add filter*.
- On a phone the search or period is shown, with *Filters (2)* opening a sheet that holds them all. The number says how
  many are set, and *Clear filters* is reachable without opening it ([Carbon](https://carbondesignsystem.com/patterns/filtering/),
  [PatternFly](https://www.patternfly.org/components/toolbar/design-guidelines)).
- Filters apply at once, as today, and live in the address under today's names.

**Usage: a filter stands above everything it changes.** Period, department, team, key, model and provider are in the bar on
both tabs, and change the summary and the export too. *Endpoint* is in the bar of the dashboard only. *Outcome* is in the
dashboard's bar and, on *Requests and costs*, at the request list, because a summary of only the failed requests would hide
the total. The four totals (requests, cost, tokens, errors) are summary tiles.

**The kit** is the files listed in `src/admin-ui/ui-kit.json`. They import only each other, Vue, and the shared text
groups of `utils/labels.ts` and `utils/format.ts` that both repositories have under the same names.

## Work packages

One pull request each, in this order. Each is finished, tested and merged on its own.

### UK1. One size, and the kit's list (G1, G5)
- `--ctl` and `--ctl-sm` in `tokens.css`; every kit control uses them; overrides in pages removed.
- `ui-kit.json` and the test of G5. Källa's accessibility fix to `MenuButton` is taken in.
- `components/ui/` is the kit and nothing else; the five components in it that only Fors has move to `components/shared/`.

**Accepted when**
- [x] A browser test measures every page at 1280 and 390 px and finds no row with mixed heights.
- [x] No view or feature component sets a control's height itself (test).
- [x] A kit file that imports a store, the API or a view fails a test.

### UK2. One filter bar (G2, G3)
- `FilterBar` and `SearchField`; content-wide chips; *Add filter*; the phone sheet. All nine rows use it.

**Accepted when**
- [x] G2 holds on every page with filters (browser test), and G3 (test).
- [x] An address with any filter shows that filter as a set chip, also one that is not a main filter.
- [x] With only the keyboard: add, change and remove a filter; focus never falls to the page body.

### UK3. Usage (G4)
- `GET /api/usage/summary` and `/export.csv` take `keyId`, `model` and `provider` (the export also `departmentId` and
  `teamId`). Without them they answer as today.
- The page as designed above.
- Found on the way: the dashboard's *All errors* answered 400, its *No provider* matched nothing, and a slow answer could
  replace a newer one. Fixed here, because G4 does not hold without it.

**Accepted when**
- [x] API test: the summary and the export with a filter equal the sum of the records that match it, monthly totals included.
- [x] A department admin gets no other department's figures through the new parameters.
- [x] The footnote about filters that do not apply is gone, because none is left.

### UK4. Källa takes the kit (G6)
- `scripts/ui-kit-sync.mjs`, a kit file: `update <fors checkout>` copies the listed files and writes the lock, and refuses to
  overwrite a file edited there; `check` fails when an unchanged copy was edited.
- In thekim1/kalla, work starts from an issue that a design session turns into items. The issue names the kit's version,
  the command, the pages with filters and the checks G1, G2 and G7.

**Accepted when**
- [ ] Tests of the script: updates, refuses an edited copy, fails on drift, and changes nothing on a second run.
- [ ] A trial `update` on a copy of Källa's `main` passes its typecheck, lint, unit tests and build, or each difference is
      listed in the issue.

## Tests that do not become flaky

The rules of the admin UX plan still hold: the lowest level that proves it; only the test's own data; no sleeps, retries
or `Flaky` label; fixed dates. New or changed test classes run 20 times in a row, new browser specs 10, before *ready*.
Heights are measured after `ready()`, on layout and not on screenshots. Each new test is shown to fail when the behaviour
is broken. The whole browser suite runs locally for every package, since CI does not run it.
