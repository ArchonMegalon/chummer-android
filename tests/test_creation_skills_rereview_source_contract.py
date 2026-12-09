"""Structural guards only; actual behavior is in SkillsReReviewNativeRuntimeTests."""
from pathlib import Path
import re
import unittest
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
NATIVE = ROOT / "src/Chummer.Android/Native"
RESOURCES = ROOT / "src/Chummer.Android/Resources/Localization"


class SkillsReReviewSourceTests(unittest.TestCase):
    def test_dashboard_uses_loaded_draft_evidence_consistently(self):
        build = (NATIVE / "BuildPage.cs").read_text()
        observation = build[build.index("internal static CreationSkillsDashboardRecovery SkillsRecovery("):
                            build.index("internal static string SkillsRecoveryLabel(")]
        self.assertIn("Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } state", observation)
        self.assertIn("state.PendingDraft is not null", observation)
        self.assertNotIn("LoadCreation", observation)
        stages = build[build.index("private IReadOnlyDictionary<string, CreationBudgetRoute> AddWizardStages("):
                       build.index("private void AddLegalNextSteps(")]
        self.assertIn("skillsRecovery.CanCheck(canOpenSkills)", stages)
        self.assertIn("SkillsRecovery: skillStage ? skillsRecovery : null", stages)
        legal = build[build.index("private void AddLegalNextSteps("):
                      build.index("private static string? ProjectionStageBlocker(")]
        self.assertIn("skillsRoute?.SkillsRecovery", legal)
        self.assertIn("skillsRecovery.CanCheck(canOpenSkills: false)", legal)
        for surface in (stages, legal):
            self.assertIn("BuildPageUiProjection.SkillsRecoveryLabel(skillsRecovery)", surface)

    def test_neutral_check_and_attributes_dependency_have_three_resource_packs(self):
        for locale in ("", ".de", ".es"):
            allocation = ET.parse(RESOURCES / f"CreationAllocationStrings{locale}.resx").getroot()
            flow = ET.parse(RESOURCES / f"CreationFlowStrings{locale}.resx").getroot()
            neutral = allocation.find("data[@name='Skills.CheckAvailability']/value")
            attributes = flow.find("data[@name='Finalization.ReviewAttributes']/value")
            self.assertIsNotNone(neutral)
            self.assertIsNotNone(attributes)
            self.assertTrue(neutral.text.strip())
            self.assertTrue(attributes.text.strip())
        flow_source = (NATIVE / "CreationFlowStrings.cs").read_text()
        self.assertIn('or "creation-skills-attributes-draft-required"', flow_source)

    def test_saved_review_continues_without_reapplying_and_keeps_exact_lifetime(self):
        page = (NATIVE / "CreationSkillsReReviewPage.cs").read_text()
        self.assertIn("if (CurrentPage()) await ContinueToSkillsAsync(_confirmation, confirmationAppearance)", page)
        forward = page[page.index("private bool CanContinue("):page.index("private void AddChange(")]
        for marker in ("Coordinator.IsCreationSkillsReceiptCurrent(receipt)",
                       "Coordinator.IsCreationSkillsStateCurrent(state)",
                       "IsCurrentAppearanceGeneration(appearance)",
                       "navigation.NavigationStack.SequenceEqual(stack)",
                       "new CreationSkillsPage(Coordinator, state)", "navigation.RemovePage(this)"):
            self.assertIn(marker, forward)
        self.assertNotIn("ConfirmCreationSkills", forward)
        self.assertIn('"creation-skills-rereview-continue"', page)

    def test_dashboard_recovery_uses_the_actual_guarded_navigation_entry(self):
        build = (NATIVE / "BuildPage.cs").read_text()
        self.assertIn('OpenCreationSkillsReReviewAsync, enabled: true, automationId: "creation-skills-rereview-open"', build)
        entry = build[build.index("private async Task OpenCreationSkillsReReviewAsync()"):build.index("private Task OpenCreationQualitiesAsync()")]
        self.assertIn("if (_creationDashboardRouteReadyLifetime is not", entry)
        self.assertIn("generation != _creationDashboardAppearanceGeneration", entry)
        self.assertIn("await Task.Run(() => Coordinator.LoadCreationSkillsReReview())", entry)
        self.assertIn("new CreationSkillsReReviewPage(Coordinator, state)", entry)
        self.assertNotIn("new CreationSkillsPage", entry)

    def test_all_copy_and_placeholders_have_three_actual_resource_packs(self):
        catalogs = []
        for locale in ("", ".de", ".es"):
            entries = ET.parse(RESOURCES / f"CreationAllocationStrings{locale}.resx").getroot().findall("data")
            values = {row.attrib["name"]: row.findtext("value", "") for row in entries}
            self.assertEqual(len(entries), len(values), "Duplicate resource key")
            catalogs.append({key: value for key, value in values.items() if key.startswith("SkillsReReview.")})
        self.assertEqual(len(catalogs[0]), 32)
        self.assertIn("SkillsReReview.UnavailableSpecialization", catalogs[0])
        for catalog in catalogs:
            self.assertEqual(set(catalog), set(catalogs[0]))
            for key, value in catalog.items():
                self.assertTrue(value.strip(), key)
                self.assertEqual(re.findall(r"\{\d+\}", value), re.findall(r"\{\d+\}", catalogs[0][key]), key)
        page = (NATIVE / "CreationSkillsReReviewPage.cs").read_text()
        references = set(re.findall(r'(?:Text|Format)\("([A-Za-z]+)"', page))
        self.assertTrue({"SkillsReReview." + key for key in references} <= set(catalogs[0]))

    def test_page_does_not_mutate_or_resolve_rules_and_fences_departure(self):
        page = (NATIVE / "CreationSkillsReReviewPage.cs").read_text()
        self.assertIn("await Task.Run(() => Coordinator.PreviewCreationSkillsReReview", page)
        self.assertIn("Coordinator.ConfirmCreationSkillsReReviewAsync", page)
        self.assertIn("generation != Volatile.Read(ref _generation)", page)
        self.assertIn("_body.IsEnabled = false", page)
        self.assertIn("Coordinator.CanDisplayCreationSkillsReReviewReceipt(receipt)", page)
        self.assertIn("preview.Changes", page)
        self.assertIn("change.SourceAnchorIds", page)
        for forbidden in ("File.Write", "XDocument", "CanEdit = true", "FileWorkspaceStore", "EvaluateAllocations"):
            self.assertNotIn(forbidden, page)

    def test_coordinator_reprojects_before_commit_and_preserves_post_commit_receipt(self):
        source = (NATIVE / "RunnerSessionCoordinator.SkillsReReview.cs").read_text()
        confirm = source[source.index("internal Task<CreationSkillsPhoneConfirmResult> ConfirmCreationSkillsReReviewAsync"):]
        self.assertLess(confirm.index("service.PreviewReReview"), confirm.index("service.ConfirmReReview"))
        self.assertLess(confirm.index("Equal(preview, exact)"), confirm.index("service.ConfirmReReview"))
        self.assertIn("if (!explicitlyReviewed)", confirm)
        self.assertIn("PostCommitRefreshRequired", confirm)
        self.assertIn("WithWorkspaceActivationGateAsync", source)
        self.assertIn("IOwnerBoundCharacterCreationSkillsReReviewService", source)
        self.assertIn("service.ConfirmReReview(owner,", source)
        self.assertIn("service.PreviewReReview(owner,", source)
        self.assertIn("service.LoadReReview(owner,", source)
        self.assertIn("_skillsReviewPreviews.TryGetValue(preview", source)
        self.assertIn("SkillsDisplayCurrent(issued.Display)", source)
        self.assertIn("await bound.LoadAsync(owner,", source)
        self.assertNotIn("with { CanEdit = true", source)


if __name__ == "__main__":
    unittest.main()
