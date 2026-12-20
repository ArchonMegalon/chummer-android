from pathlib import Path
import unittest


REPO = Path(__file__).resolve().parents[1]


class CareerManualKarmaSourceContractTests(unittest.TestCase):
    def test_phone_route_exposes_exact_fields_and_revision_bound_save(self) -> None:
        build = (REPO / "src/Chummer.Android/Native/BuildPage.cs").read_text(encoding="utf-8")
        page = (REPO / "src/Chummer.Android/Native/CareerManualKarmaPage.cs").read_text(encoding="utf-8")
        coordinator = (REPO / "src/Chummer.Android/Native/RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        self.assertIn('automationId: "build-career-manual-karma"', build)
        self.assertIn("new CareerManualKarmaPage", build)
        for marker in (
            'AutomationId = "career-manual-karma-page"',
            'NativeTheme.TextField("career-manual-karma-amount", "1")',
            '"career-manual-karma-reason"',
            'AutomationId = "career-manual-karma-date"',
            'AutomationId = "career-manual-karma-time"',
            '"career-manual-karma-refund"',
            '"career-manual-karma-exchange"',
            '"career-manual-karma-force-career-visible"',
            'AutomationId = "career-manual-karma-gain"',
            'AutomationId = "career-manual-karma-spend"',
            "_editor.ContentRevision",
        ):
            self.assertIn(marker, page)
        for marker in (
            "PrepareCareerManualKarmaEditAsync",
            "ApplyCareerManualKarmaEditAsync",
            "ExpectedContentRevision",
            "_presenter.SaveAsync",
        ):
            self.assertIn(marker, coordinator)

    def test_manual_routes_share_the_page_owned_review_and_retire_stale_context(self) -> None:
        shared = (REPO / "src/Chummer.Android/Native/CareerCreateExpensePage.cs").read_text(encoding="utf-8")
        self.assertIn("internal sealed class CareerExpenseReview : VerticalStackLayout", shared)
        self.assertIn("ReferenceEquals(_pending, pending)", shared)
        self.assertIn("_text.Text = string.Empty", shared)
        self.assertIn('new CareerExpenseReview("career-create-expense")', shared)
        for currency in ("Karma", "Nuyen"):
            page = (REPO / f"src/Chummer.Android/Native/CareerManual{currency}Page.cs").read_text(encoding="utf-8")
            for marker in (
                f'new CareerExpenseReview("career-manual-{currency.lower()}")',
                "_review.ShowAsync(", "CareerExpenseReviewText.NewEntry(", "_review.Dismiss();",
                "Coordinator.Changed += OnDraftContextChanged", "Coordinator.Changed -= OnDraftContextChanged",
                "Coordinator.SaveFeedbackContext.Selection == _selectionGeneration", "!_retired && IsSameRunnerContext()",
                "if (MatchesRunner() || IsOwnSave()) return;", "IsCurrentAppearanceGeneration(appearance)",
                "_summary.Text = string.Empty", "_date.Date = null", "_time.Time = null",
                "_attempted || _reviewing || !MatchesRunner()", "Coordinator.State.SavedRevision == Coordinator.State.ContentRevision",
            ):
                self.assertIn(marker, page)
            self.assertNotIn('DisplayAlertAsync(Text("Review entry")', page)


if __name__ == "__main__":
    unittest.main()
