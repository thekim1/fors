# Fors for organisations: presentation and logo

For organisations that are thinking about an LLM gateway: why one is needed (private person, small company, large
company, public sector), what Fors does, and when something else fits better. In English and Swedish.

- `fors-gateway.html`: the presentation. One file, 18 slides, works offline and sends nothing.
- `fors-logo.html`: the logo sheet, with the idea, the themes, the sizes and the rules.
- `logo/`: the logo files for Fors, and the same set for Källa.
- `source/`: what they are built from.

## Presenting

Open `fors-gateway.html` in Chrome, Edge or Firefox. Safari has not been tested. The arrow keys or a clicker are enough:
a slide with steps goes through them before the next slide comes.

| Key | Does |
|---|---|
| → ↓ Space Page Down | Next step or slide |
| ← ↑ Page Up | Back |
| Home, End | First and last slide |
| T | Theme: Light, Dark, Lumen |
| L | English or Swedish |
| P | Stops and starts the motion |
| F | Full screen |

Add `?lang=sv&theme=dark` to the address to start that way, `&nofilm` to skip the opening film, and for example `#who` to
open a certain slide. Printing to PDF gives one page per slide. People who have asked their computer for less motion get
the slides without it.

## Before you present: check the facts

The figures were read on 24 December 2026, and the last slide links to every source. These go out of date first:

- the end dates of models, OpenAI's prices and the share of companies that use AI, in `source/deck/app.js`,
- the other figures and the date they were checked, in `source/deck/content.js`,
- what is said about Fors, which describes version 0.17.0. The slide about personal data has its own copy of the
  detection rules in `source/deck/pii.js`; `source/test/pii.mjs` compares it with Fors itself.

**Amazon Bedrock, Vertex AI and Gemini are shown as supported.** That holds from 0.17.0, and when the slides were written
nobody had tried them with a real account. Do that first.

The console pictures and the answers on the slide *Follow a request* come from Fors's trial version, built from `main` on
25 December 2026. Its data, provider names and credentials are made up.

## Changing it

All texts are in `source/deck/content.js`, as `[English, Swedish]`. Then, from the root of the repository:

```bash
node presentation/gateway/source/build.mjs
node presentation/gateway/source/test/test.mjs
node presentation/gateway/source/test/layout.mjs /tmp/slides 1280 720 "still&nofilm&lang=sv&theme=dark"
node presentation/gateway/source/test/pii.mjs        # after a change to the detection rules, here or in Fors
```

The tests use Playwright from `tests/e2e` (run `npm ci` there first). `layout.mjs` saves a picture of every slide and
reports text that is cut off, too small or overlapping. `pii.mjs` sends 200 000 random texts through the slide's rules and
Fors's own and reports every difference; it needs the .NET SDK.

## Drawing the logo again

The marks are defined in `source/logo/marks.js`. From `source/logo`:

```bash
npm install
node export.mjs                                   # the outlines: marks.json
node flow.mjs && node rings.mjs && node fields.mjs  # how the water runs around the stones
node files.mjs                                    # the SVG files in logo/
bash ../film/run.sh stones && node icons.mjs      # the stones in Blender, then the PNG icons
bash ../film/run.sh film                          # the opening film, about 10 minutes
```

`run.sh` starts Blender 5.2 on Windows from WSL. The typeface is Geist, under the SIL Open Font License 1.1.
No trademark search has been made for either mark.
