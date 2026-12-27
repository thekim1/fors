"""Tests for the rules of check.py, and for the readers of the console's texts. Standard
library only:

    python3 -I scripts/handbook/test_handbook.py
"""

import importlib.util
import json
import sys
import unittest
from pathlib import Path

sys.dont_write_bytecode = True

HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location("check", HERE / "check.py")
C = importlib.util.module_from_spec(spec)
sys.modules["check"] = C
spec.loader.exec_module(C)
S = C.S


def split_links(text: str, first: int = 1) -> list[str]:
    report = C.Report()
    C.check_split_links("docs/page.md", text.split("\n"), first, report)
    return report.errors


class SplitLinks(unittest.TestCase):
    def test_a_link_text_across_a_line_break_fails_at_its_first_line(self) -> None:
        self.assertEqual(split_links("Intro.\n\nSee [secrets and\ncertificates](s.md) for the keys."), [
            "docs/page.md:3: error: link [secrets and certificates]: its text spans a line break; put the text on one line"])
        self.assertTrue(split_links("[a\nb](c.md)", first=10)[0].startswith("docs/page.md:10:"))

    def test_every_split_link_and_image_is_named(self) -> None:
        self.assertEqual(len(split_links("[a\nb](c.md) and [d\ne](f.md)")), 2)
        self.assertEqual(len(split_links('![a\npicture](p.png "title")')), 1)

    def test_text_that_is_no_split_link_passes(self) -> None:
        for text in ("[a](b.md)\nand [b](c.md#d).", "[a\n\nb](c.md)", "```\n[a\nb](c.md)\n```", "~~~\n[a\nb](c.md)\n~~~", "`[a`\n`b](c.md)`",
                     "[a\nb]: c.md", "an array [1,\n2] and (x)", "\\[a\nb](c.md)"):
            self.assertEqual(split_links(text), [], text)


class Tables(unittest.TestCase):
    def test_every_column_of_a_table_has_a_heading(self) -> None:
        for text, faults in (("| | CPU |\n|---|---|\n| A | 1 |", 1), ("| Part | |\n| --- | :---: |", 1), ("| Part | CPU |\n|---|---|\n| | 1 |", 0)):
            report = C.Report()
            C.check_table_headings("docs/page.md", text.split("\n"), report)
            self.assertEqual(len(report.errors), faults, text)


def template(text: str) -> S._Template:
    parser = S._Template("Test.vue")
    parser.read_template(text)
    return parser


class ConsoleTexts(unittest.TestCase):
    def test_a_template_gives_its_texts_fixed_attributes_and_the_strings_of_its_expressions(self) -> None:
        texts = {t.strip() for t in template(
            """<UiButton variant="primary" label="Save key" :hint="edit ? 'Change it' : `Make ${n} keys`" @click="go('nowhere')">
              Fill in {{ n }} costs <b>now</b> {{ busy ? 'Saving…' : 'Save' }}
            </UiButton>""").texts}
        self.assertLessEqual({"Save key", "Change it", "Make", "keys", "Fill in", "costs", "now", "Saving…", "Save"}, texts)
        self.assertFalse({"primary", "nowhere"} & texts)

    def test_an_expression_with_a_comparison_does_not_end_the_text(self) -> None:
        self.assertIn("after", {t.strip() for t in template("<p>{{ a < b ? 'less' : 'more' }} after</p>").texts})

    def test_an_element_has_its_own_text_and_not_its_childrens(self) -> None:
        button = next(e for e in template("<uibutton>Rotate<AppIcon name='x' /></uibutton>").elements if e.tag == "uibutton")
        self.assertEqual(button.text, "Rotate")

    def test_names_in_the_code_are_no_labels(self) -> None:
        self.assertEqual([t for t in ("keys", "New key", "PII", "manage-keys", "90 days", "…") if C.is_label(t)], ["New key", "PII", "90 days"])

    def test_the_console_has_its_own_labels(self) -> None:
        self.assertLessEqual({"New key", "Rotate", "Revoke…", "Allowed client addresses", "Grace period"}, C.labels())


class Variants(unittest.TestCase):
    def read(self, expression: str) -> list[str]:
        return S.text_variants(S.ts_tokens(expression, "test"), {"context": "team"}, lambda name: ["One.", "Two."] if name == "TABLE" else None)

    def test_a_choice_gives_a_text_per_branch(self) -> None:
        self.assertEqual(self.read("ok ? 'Yes' : `No, ${item.context}`"), ["Yes", "No, {team}"])

    def test_one_or_several_reads_as_several(self) -> None:
        self.assertEqual(self.read("`It uses ${plural(n.length, 'model')}, which ${n.length === 1 ? 'does' : 'do'} not exist.`"),
                         ["It uses {number} models, which do not exist."])

    def test_joined_texts_keep_the_space_between_them_and_a_table_gives_its_values(self) -> None:
        self.assertEqual(self.read("'A.' + (b ? ' B.' : '')"), ["A. B.", "A."])
        self.assertEqual(self.read("TABLE[item.message as Failure] ?? 'Other.'"), ["One.", "Two.", "Other."])


class Links(unittest.TestCase):
    def errors(self, href: str) -> list[str]:
        report = C.Report()
        C.check_link("handbook/pages/keys.md", 1, href, False, report, {
            "bundle": {"docs/errors.md", "handbook/pages/keys.md"}, "addresses": {"/usage?tab=requests"}, "anchors": {}})
        return report.errors

    def test_a_link_lands_on_a_file_help_has_or_a_page_of_the_console(self) -> None:
        for href in ("../../docs/errors.md#key", "/usage?tab=requests", "https://example.org", "keys.md"):
            self.assertEqual(self.errors(href), [], href)
        for href in ("../../docs/errors.md#nothing", "../../docs/adr.md", "../../../secret", "/usage?tab=none", "missing.md"):
            self.assertEqual(len(self.errors(href)), 1, href)


class Questions(unittest.TestCase):
    def errors(self, *questions: dict) -> list[str]:
        report = C.Report()
        C.check_questions("\n".join(map(json.dumps, questions)), report, {"bundle": {"docs/errors.md", "handbook/pages/keys.md"}})
        return report.errors

    def test_a_question_names_a_section_help_has(self) -> None:
        good = {"id": "hb-001", "lang": "sv", "question": "Vad betyder key_expired?", "page": "operations/errors.md", "section": "Key",
                "also": [{"page": "pages/keys.md", "section": "Why does a key stop working?"}], "kind": "what-is", "baseline": False}
        self.assertEqual(self.errors(good), [])
        for wrong in ({"section": "Keyring"}, {"page": "operations/adr.md"}, {"also": [{"page": "pages/keys.md", "section": "Nothing"}]},
                      {"lang": "no"}, {"kind": "other"}, {"id": "q1"}, {"extra": 1}):
            self.assertEqual(len(self.errors({**good, **wrong})), 1, wrong)
        self.assertEqual(len(self.errors(good, good)), 1)


if __name__ == "__main__":
    unittest.main()
