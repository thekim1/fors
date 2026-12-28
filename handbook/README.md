# The handbook: how it is laid out and written

The handbook is Fors's documentation for the people who use the admin console, as Markdown in this folder. This file is for
those who write it: the rules, and how the scripts keep them.

## Who reads the handbook?

The handbook is read in the admin console, under *Help* (`/help`), beside the pages of `docs/` that help the people who use
or run Fors. A section is read alone: by a person who skims, by one who comes from the search, and later by an assistant that
answers from it. That is why every rule here makes a section stand on its own.

## Which folder does a file go in?

Each file is about one topic, and its folder says what kind of topic it is:

| Folder | One file per | Written by | `kind` |
|---|---|---|---|
| `pages/` | page of the admin console, and tab or Settings section | a person, from a generated skeleton | `page` |
| `reference/` | part of the code | `scripts/handbook/generate.py`, never by hand | `reference` |
| `tasks/` | thing to do | a person | `task` |
| `concepts/` | idea | a person | `concept` |
| `troubleshooting/` | symptom | a person | `troubleshooting` |

The pages of `docs/` are not copied here. Help shows them as they are, as `operations/<name>`, and links to them are written
to their real path. The error codes have a page there, [docs/errors.md](../docs/errors.md), so there is no second table of
them here.

## How is a section written?

1. One topic per file, one question per `##` section of 100 to 350 words. A longer section is two questions.
2. Every section stands alone: it names its subject in its first sentence and never says "as above" or "this page".
3. Headings are questions or tasks in the user's words, such as `Why does a key stop working?` or `Give an application access`.

A section is the text from one heading to the next, at any level, so a `###` field of a page file is a section of its own.
Write from the view, its components, the admin API's code and the matching `docs/` page, never from guesses.

## How are the console's words, steps and tables written?

4. The console's own words, exactly, in single asterisks: `*New key*`. Nothing else uses single asterisks. Ordinary emphasis
   and Swedish words in the text use underscores, `_nyckel_`, and strong emphasis uses double asterisks.
5. Steps are numbered, one action each, with what the user should see. A condition comes before the step it guards.
6. Tables are for reference only, and a row can be read alone.

The check looks each marked label up in the texts of the console's components and `.ts` files, and fails when none is
exactly the same, so a renamed button fails the check until the handbook follows. Copy the label from the code, with its … and
its typographic apostrophe (’). A text with a figure or name in it is marked by its fixed part. Error messages are quoted,
not marked: the check does not look them up.

## How are search words, pictures and links written?

7. Synonyms go in the `also` line of the front matter, with the Swedish words people use, so that a Swedish search finds an
   English section. Name symptoms too, the way a person asks about them (`nyckeln fungerar inte`). They are never shown.
8. No fact only in a picture.
9. A page file ends with Related. Links are relative Markdown links that resolve in this repository, to another handbook
   file (`../reference/roles.md#what-is-a-role`) or to a `docs/` page (`../../docs/runbook.md`). The target must be a file
   that Help has. A link to a page of the console itself is its address, `/usage?tab=requests` or `/settings/retention`. A
   link's text stays on one line, so that the check finds its target.

## What goes in the front matter?

Every file but this one starts with front matter between two `---` lines:

| Field | Value |
|---|---|
| `title` | the file's title, as its `#` heading says it |
| `kind` | `page`, `reference`, `task`, `concept` or `troubleshooting`, as its folder says |
| `route` | a page file's page, by its name in the router: `keys`, `usage?tab=requests` or `settings/retention` |
| `policy` | what a user must hold to open the page or do what the file describes: a policy of `AdminPolicies`, or `signed-in` |
| `topics` | lower case letters, digits and hyphens |
| `also` | synonyms, the Swedish ones included |
| `since` | the release the file first ships in |
| `generated` | `true` for the files of `reference/`, `false` for every other |
| `sources` | a generated file's sources (written by the generator) |

It is plain YAML of one kind: one `key: value` per line, a list as `[a, b]` on one line, and a value with `: ` or ` #` in it
in double quotes.

## What sections does a page file have?

A page file has these `##` sections, in this order, and ends with the last: What it is for · Who sees it · What is on it ·
What you can do here · When something looks wrong · Related. What is on it has one `###` per field, button or state: what it
means, its default, its limits and the error it can lead to. [pages/keys.md](pages/keys.md) is the pattern for the others.

`generate.py --pages keys` writes the skeleton of a page file that does not exist yet, with a `TODO` for each field, button
and column it finds; without a name it writes all that are missing. It never overwrites a file. The file's name follows from
the page: `pages/<page>.md`, `pages/<page>-<tab>.md` or `pages/settings-<section>.md`, and Help opens it by that name.

## How is the reference generated?

`scripts/handbook/generate.py` writes every file of `reference/` from the code it describes. Run it after changing one of its
sources (each file's `sources` names them) and commit what it writes. A source whose shape the generator does not know stops
it with a message naming the source. To change a generated text, change the source or the generator, never the file.

## How does the handbook reach the admin console?

The admin API's project file copies the handbook, except this file, and the chosen pages of `docs/` into its output, so a
build or a container image always has the version that belongs to it. The admin API reads them when it starts, and serves
only those files. A new page of `docs/` is included by itself; one that is not for the people who use or run Fors is added to
the project file's `Exclude`.

## What do the checks enforce?

Run both before you push. `scripts/Test-BeforePush.ps1` runs them too, and so does CI:

```bash
python3 -I scripts/handbook/generate.py
python3 -I scripts/handbook/check.py
```

The top of `scripts/handbook/check.py` lists what fails. `--release` also fails on a `TODO` in a page file, and
`--every-route` on a page of the console without a page file.

## What are the test questions for?

`scripts/handbook/questions.jsonl` has questions that people ask, in Swedish and English, each with the section that answers it.
They measure whether the assistant finds the right section, in the format of Källa's own set. One question is one line, edited
by hand:

| Field | Value |
|---|---|
| `id` | `hb-` and three digits. A question keeps its id, and the id of a removed one is not used again |
| `lang` | `sv` or `en` |
| `question` | the question as a person would ask it, not in the words of the section |
| `page`, `section` | the section that answers it: Help's path of the file, such as `pages/keys.md` or `operations/runbook.md`, and the heading as written |
| `also` | other sections that answer it as well, each with `page` and `section`; left out when there are none |
| `kind` | `how-to`, `what-is`, `why`, `troubleshoot`, `who-can` or `operator` |
| `baseline` | `true` for the questions of a first measurement that later ones are compared with; they keep their wording. None yet |

The check fails when a question names a section that Help does not have, so a renamed heading needs its questions changed too.
Do not copy a question's words into a page or its `also` line to make it found: then the set no longer measures anything.
