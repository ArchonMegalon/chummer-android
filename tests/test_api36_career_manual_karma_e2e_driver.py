import ast
from pathlib import Path
import unittest
import xml.etree.ElementTree as ET


REPO = Path(__file__).resolve().parents[1]
DRIVER = REPO / "tests/run_api36_career_manual_karma_e2e.py"
FIXTURE = REPO / "tests/fixtures/career-manual-karma-e2e.chum5"


class Api36CareerManualKarmaDriverTests(unittest.TestCase):
    def test_driver_is_phone_only_api36_full_graph_and_restart_bound(self) -> None:
        source = DRIVER.read_text(encoding="utf-8")
        ast.parse(source)
        self.assertIn('CONTROLS = ("cmdKarmaGained", "cmdKarmaSpent")', source)
        self.assertIn('"profile": "phone"', source)
        self.assertIn('"journey": "career-manual-karma"', source)
        self.assertIn('api != "36"', source)
        self.assertIn('"careerManualKarmaRulesSha256"', source)
        self.assertIn('"sourceResolverSha256"', source)
        self.assertIn('"presenterPersistenceSha256"', source)
        self.assertIn('"workspaceStoreSha256"', source)
        self.assertGreaterEqual(source.count('device.shell("am", "force-stop"'), 2)
        self.assertIn('nuyen_row.findtext("amount") != "6000"', source)
        self.assertNotIn('"tablet"', source)

    def test_inline_review_checks_facts_cancel_and_explicit_confirmation(self) -> None:
        source = DRIVER.read_text(encoding="utf-8")
        for marker in (
            '"career-manual-karma-review-title"', '"career-manual-karma-review-text"',
            '"career-manual-karma-review-confirm"', '"career-manual-karma-review-cancel"',
            'lines[:3] != [change, "New balance · " + balance, reason]',
            'len(lines) != 4', 'not lines[3].strip()', 'text != expected',
            '!= before_review', 'confirm=False', 'confirm=True, expected=reviewed',
            '"+2 Karma · 0 Nuyen"', '"-3 Karma · +6000 Nuyen"',
        ):
            self.assertIn(marker, source)
        tree = ast.parse(source)
        calls = [node for node in ast.walk(tree) if isinstance(node, ast.Call)
                 and isinstance(node.func, ast.Name) and node.func.id == "review_entry"]
        self.assertEqual(3, len(calls), "Gain Cancel/review and spend must all use the inline review")
        decisions = [next(arg.value.value for arg in call.keywords if arg.arg == "confirm") for call in calls]
        self.assertEqual([False, True, True], decisions)

    def test_fixture_has_exact_career_balances_expense_and_unrelated_xml(self) -> None:
        root = ET.parse(FIXTURE).getroot()
        self.assertEqual("True", root.findtext("created"))
        self.assertEqual("5", root.findtext("karma"))
        self.assertEqual("10000", root.findtext("nuyen"))
        self.assertEqual("2020-01-01T00:00:00", root.findtext("./expenses/expense/date"))
        self.assertEqual(
            "Unrelated nested Karma must survive",
            root.findtext("./customstate/karma"),
        )


if __name__ == "__main__":
    unittest.main()
