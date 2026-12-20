import ast
from pathlib import Path
import unittest
import xml.etree.ElementTree as ET


REPO = Path(__file__).resolve().parents[1]
DRIVER = REPO / "tests/run_api36_career_manual_nuyen_e2e.py"
FIXTURE = REPO / "tests/fixtures/career-manual-nuyen-e2e.chum5"


class Api36CareerManualNuyenDriverTests(unittest.TestCase):
    def test_optional_fields_remain_user_driven_and_exchange_amount_is_set_last(self) -> None:
        source = DRIVER.read_text(encoding="utf-8")
        self.assertEqual(2, source.count('device.tap("career-manual-nuyen-options-toggle"'))
        exchange = source.index('device.tap("career-manual-nuyen-exchange"')
        amount = source.index('device.set_text("career-manual-nuyen-amount", "Amount", "3000")')
        spend = source.index('device.tap("career-manual-nuyen-spend"')
        self.assertLess(exchange, amount, "Exchange prefill must not replace the tested3000 amount")
        self.assertLess(amount, spend)
        self.assertIn('shared.reset_scroll_to_top', source[exchange:amount])

    def test_driver_is_phone_only_api36_full_graph_and_restart_bound(self) -> None:
        source = DRIVER.read_text(encoding="utf-8")
        ast.parse(source)
        self.assertIn('CONTROLS = ("cmdNuyenGained", "cmdNuyenSpent")', source)
        self.assertIn('"profile": "phone"', source)
        self.assertIn('"journey": "career-manual-nuyen"', source)
        self.assertIn('api != "36"', source)
        self.assertIn('"careerManualNuyenRulesSha256"', source)
        self.assertIn('"sourceResolverSha256"', source)
        self.assertIn('"presenterPersistenceSha256"', source)
        self.assertIn('"workspaceStoreSha256"', source)
        self.assertGreaterEqual(source.count('device.shell("am", "force-stop"'), 2)
        self.assertIn('nuyen_row.findtext("amount") != "-3000"', source)
        self.assertIn('karma_row.findtext("amount") != "2"', source)
        self.assertNotIn('"tablet"', source)

    def test_inline_review_checks_facts_cancel_and_explicit_confirmation(self) -> None:
        source = DRIVER.read_text(encoding="utf-8")
        for marker in (
            '"career-manual-nuyen-review-title"', '"career-manual-nuyen-review-text"',
            '"career-manual-nuyen-review-confirm"', '"career-manual-nuyen-review-cancel"',
            'lines[:3] != [change, "New balance · " + balance, reason]',
            'len(lines) != 4', 'not lines[3].strip()', 'text != expected',
            '!= before_review', 'confirm=False', 'confirm=True, expected=reviewed',
            '"0 Karma · +150 Nuyen"', '"+2 Karma · -3000 Nuyen"',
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
            "Unrelated nested Nuyen must survive",
            root.findtext("./customstate/nuyen"),
        )


if __name__ == "__main__":
    unittest.main()
