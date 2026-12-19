import hashlib
import json
import pathlib
import re
import unittest
import xml.etree.ElementTree as ET


REPO = pathlib.Path(__file__).resolve().parents[1]
NATIVE = REPO / "src" / "Chummer.Android" / "Native"


class CareerSkillGroupWizardSourceContractTests(unittest.TestCase):
    def read(self, name: str) -> str:
        return (NATIVE / name).read_text(encoding="utf-8")

    def test_typed_quote_plan_and_all_revision_digests_are_bound(self) -> None:
        model = self.read("Sr5CareerSkillGroupWizardModel.cs")
        shared = self.read("Sr5CareerWizardModel.cs")
        for marker in (
            "CharacterCareerSkillGroupQuoteBinding Binding",
            "CharacterCareerSkillGroupAdvancePlan Plan",
            "CharacterCareerSkillGroupAdvanceRules.IsCoherent(Quote)",
            "CharacterCareerSkillGroupAdvanceRules.TryPlanAdvance",
            "Quote.LogicalRevision",
            "Quote.SourceRevision",
            "Quote.RuleDigest",
            "CharacterCareerSkillGroupPrerequisite.Sr5Ruleset",
            "CharacterCareerSkillGroupAdvanceCommand ToCommand",
            "CharacterCareerSkillGroupAdvanceServiceSchemas.CommandV1",
            "Binding.BindingDigest",
            "Sr5CareerSkillGroupRuntimeAuthority RuntimeAuthority",
            "RuntimeAuthority.ContentDigest",
            "RuntimeAuthority.RuntimeDigest",
            "CareerSkillGroupAdvanceRequest",
        ):
            self.assertIn(marker, model)
        self.assertIn("FromSkillGroup", shared)
        self.assertIn("ComputeSkillGroupIdempotencyKey", shared)
        self.assertIn("Sr5CareerActionKind.SkillGroupAdvance", shared)

    def test_content_and_runtime_authority_match_the_exact_product_graph(self) -> None:
        model = self.read("Sr5CareerSkillGroupWizardModel.cs")
        manifest = json.loads(
            (REPO / "src/Chummer.Android/Content/chummer-content-manifest.json")
            .read_text(encoding="utf-8")
        )

        def constant(name: str) -> str:
            match = re.search(rf'{name}\s*=\s*\n?\s*"([0-9a-z.\-/]+)"', model)
            self.assertIsNotNone(match, f"missing {name}")
            return match.group(1)

        contract = constant("CurrentContractName")
        core = constant("CurrentCoreRevision")
        presentation = constant("CurrentPresentationRevision")
        content = constant("CurrentContentDigest")
        runtime = constant("CurrentRuntimeDigest")
        self.assertEqual(content, manifest["bundleDigest"])
        self.assertEqual(core, "d007b96b62244eb3a96dfbe6b9c16cbb0bbb12c7")
        self.assertEqual(presentation, "2258f103226d51ecb7f4d8f2bb71e4bbda70c5e3")
        payload = f"{contract}\n{core}\n{presentation}\n{content}\n".encode()
        self.assertEqual(runtime, hashlib.sha256(payload).hexdigest())
        self.assertIn("contentDigest", shared := self.read("Sr5CareerWizardModel.cs"))
        self.assertIn("runtimeDigest", shared)

    def test_preview_is_a_distinct_phone_navigation_step(self) -> None:
        page = self.read("Sr5CareerSkillGroupWizardPage.cs")
        model = self.read("Sr5CareerWizardModel.cs")
        for route in (
            "SkillGroupChoose",
            "SkillGroupReview",
            "SkillGroupReceipt",
        ):
            self.assertIn(route, model)
            self.assertIn(f"Sr5CareerWizardRoutes.{route}", page)
        self.assertIn("class Sr5CareerSkillGroupWizardPage", page)
        self.assertIn("class Sr5CareerSkillGroupReviewPage", page)
        self.assertIn("class Sr5CareerSkillGroupReceiptPage", page)
        self.assertIn("Review advancement", page)
        self.assertIn("Confirm advancement", page)
        choose_section, review_section = page.split(
            "public sealed class Sr5CareerSkillGroupReviewPage", maxsplit=1
        )
        self.assertNotIn("ApplyAndSaveAsync", choose_section)
        self.assertIn("_authority.ApplyAsync", review_section)

    def test_empty_groups_have_one_helpful_message_without_selection_controls(self) -> None:
        page = self.read("Sr5CareerSkillGroupWizardPage.cs")
        refresh = page.split("private void RefreshEnabledState()", 1)[1].split(
            "private async Task OpenReviewAsync()", 1
        )[0]
        guard = refresh.split("bool showEmptyState =", 1)[1].split(";", 1)[0]
        for condition in (
            "revisionMatches", "!hasGroups", "_editor.OmittedSkillGroupCount == 0",
            "_checkpoint is null", "!_checkpointBlocked",
        ):
            self.assertIn(condition, guard)
        self.assertIn("bool hasGroups = _editor.SkillGroups.Count > 0;", refresh)
        self.assertIn("_rating.IsVisible = hasGroups || showEmptyState;", refresh)
        self.assertIn(
            '? Text("No skill groups are available to advance.")', refresh
        )
        for diagnostic in ("quote", "projection"):
            self.assertIn(
                f'(hasGroups ? Text("No exact skill-group {diagnostic} is available.") : string.Empty)',
                refresh,
            )
        selection = page.split("VerticalStackLayout selection = new()", 1)[1].split("};", 1)[0]
        self.assertIn("IsVisible = editor.SkillGroups.Count > 0", selection)
        self.assertIn('selection.Add(NativeTheme.FieldLabel(Text("Skill group")))', page)
        self.assertIn("selection.Add(_groups)", page)
        self.assertIn("_cost.IsVisible = hasGroups;", refresh)
        self.assertIn("_review.IsVisible = _choices.IsVisible && hasGroups;", refresh)
        self.assertIn("if (editor.OmittedSkillGroupCount > 0)", page)
        self.assertIn('omitted.AutomationId = "sr5-career-skill-group-omitted"', page)

    def test_empty_group_availability_copy_has_supported_phone_translations(self) -> None:
        page = self.read("Sr5CareerSkillGroupWizardPage.cs")
        tablet = self.read("TabletBuildPage.SkillGroup.cs")
        self.assertIn("editor.SkillGroups.Count == 0 && editor.OmittedSkillGroupCount == 0", tablet)
        directory = NATIVE.parent / "Resources" / "Localization"
        for key in ("No skill groups are available to advance.", "Some skill groups are unavailable ({0})."):
            self.assertIn(f'"{key}"', page)
            self.assertIn(f'"{key}"', tablet)
            for suffix in ("", ".de", ".es"):
                with self.subTest(key=key, locale=suffix):
                    catalog = ET.parse(directory / f"Sr5CareerFlowStrings{suffix}.resx")
                    values = [entry.findtext("value") for entry in catalog.findall("data") if entry.get("name") == key]
                    self.assertEqual(len(values), 1)
                    self.assertTrue(values[0].strip())
                    self.assertEqual(values[0].count("{0}"), key.count("{0}"))
                    if suffix:
                        self.assertNotEqual(values[0], key)

    def test_core_blockers_are_visible_and_fail_closed(self) -> None:
        model = self.read("Sr5CareerSkillGroupWizardModel.cs")
        page = self.read("Sr5CareerSkillGroupWizardPage.cs")
        for blocker in (
            "NotCareerCharacter",
            "UnsupportedRuleset",
            "ForeignTarget",
            "InvalidMemberProjection",
            "Broken",
            "Disabled",
            "AtMaximum",
            "InsufficientKarma",
        ):
            self.assertIn(f"CharacterCareerSkillGroupAdvanceBlocker.{blocker}", model)
        self.assertIn("_selected is { CanAdvance: true }", page)
        self.assertIn("CharacterCareerSkillGroupAdvanceRules.IsCoherent(_selected)", page)
        self.assertIn("OmittedSkillGroupCount", page)
        self.assertNotIn("OmittedReceiptCount", page)

    def test_atomic_save_and_fresh_receipt_recovery_are_required(self) -> None:
        runner = self.read("RunnerSessionCoordinator.cs")
        coordinator = self.read("Sr5CareerSkillGroupCoordinator.cs")
        page = self.read("Sr5CareerSkillGroupWizardPage.cs")
        shared = self.read("Sr5CareerWizardModel.cs")
        self.assertIn("ICharacterCareerSkillGroupAdvanceService", runner)
        self.assertIn("=> PrepareCurrentCareerSkillGroupsAsync(cancellationToken)", runner)
        self.assertIn("=> AdvanceCurrentCareerSkillGroupAsync(command, cancellationToken)", runner)
        current = self.read("RunnerSessionCoordinator.SkillGroupsCurrent6494.cs")
        self.assertIn("RunCurrentSkillGroupCommandAsync(command, false, token)", current)
        self.assertIn("RunCurrentSkillGroupCommandAsync(command, true, token)", current)
        dispatch = current.split("private async Task<CharacterCareerSkillGroupAdvanceResult?> RunCurrentSkillGroupCommandAsync(", 1)[1]
        ordered = (
            "CharacterCareerSkillGroupAdvanceServiceIntegrity.TryComputeCommandDigest(command",
            "WithCurrentSkillGroupOwner(owner, command.WorkspaceId",
            "lookupOnly ? _careerSkillGroupService.Lookup(command, token) : _careerSkillGroupService.Advance(command, token)",
            "RequireCurrentSkillGroupOwner(owner, command.WorkspaceId)",
            "result.WorkspaceId != command.WorkspaceId",
            "result.Identity != command.Identity",
            "result.TransactionId != command.TransactionId",
            "result.CommandDigest != digest",
            "result.ExpectedWorkspaceRevision != command.ExpectedWorkspaceRevision",
            "_presenter.LoadAsync(command.WorkspaceId, token)",
            "RequireCurrentSkillGroupOwner(owner, command.WorkspaceId)",
            "result.CurrentWorkspaceRevision != State.ContentRevision",
        )
        for marker in ordered:
            self.assertIn(marker, dispatch)
            dispatch = dispatch.split(marker, 1)[1]
        resolve = coordinator.split(" ResolveAsync(", 1)[1].split(" LookupTrainingReceiptAsync(", 1)[0]
        self.assertIn(".LookupAsync(checkpoint.Draft.ToCommand(), cancellationToken)", resolve)
        self.assertNotIn(".AdvanceAsync(", resolve)
        settlement = coordinator.split("RecoveryResolution ResolveServiceResult(", 1)[1]
        for marker in (
            "binding.IsDirty", "binding.SavedRevision == binding.ContentRevision",
            "result.CurrentWorkspaceRevision == binding.ContentRevision",
            "result.WorkspaceId != checkpoint.Draft.WorkspaceId",
            "result.TransactionId != checkpoint.Draft.Plan.TransactionId",
        ):
            self.assertIn(marker, settlement)
        self.assertIn(".AdvanceAsync(", coordinator)
        self.assertIn("CharacterCareerSkillGroupAdvanceServiceIntegrity.TryComputeResultDigest", coordinator)
        self.assertIn("ReceiptMatchesDraft", coordinator)
        self.assertNotIn("ApplyAndSaveAsync", coordinator)
        self.assertNotIn("CareerSkillGroupCorrectionRequest", coordinator)
        self.assertIn("public static class Sr5CareerRunnerGuard", shared)
        self.assertIn("Sr5CareerRunnerGuard.RequireCreated", coordinator + page)
        self.assertNotIn(
            "Sr5CareerActiveSkillCoordinator.RequireCreatedSr5",
            coordinator + page,
        )

    def test_restart_checkpoint_is_cas_bound_and_malformed_data_remains_a_lock(self) -> None:
        store = self.read("Sr5CareerSkillGroupCheckpointStore.cs")
        coordinator = self.read("Sr5CareerSkillGroupCoordinator.cs")
        for marker in (
            "Sr5CareerCheckpointPhase.Reviewed",
            "Sr5CareerCheckpointPhase.Applying",
            "Sr5CareerCheckpointPhase.Applied",
            "TryBeginApply",
            "TryRecordAuthoritativeResolution",
            "TryDeleteReviewed",
            "TryDeleteApplied",
            "OwnsResolution",
            "RestoreExactLocked",
            "read-back",
            "replay-blocking lock",
        ):
            self.assertIn(marker, store)
        self.assertIn("Sr5CareerSkillGroupRecoveryProof.Verifies", store)
        self.assertIn("AcquireDurableApplyingLeaseAsync", store)
        self.assertIn("Sr5CareerMutationOwnerStore", store)
        self.assertIn("Sr5CareerMutationDomains.SkillGroupAdvance", store)
        self.assertNotIn("ApplyingMutationGate", store)
        self.assertIn("TryDeleteCorrected", store)
        self.assertIn("CryptographicOperations.FixedTimeEquals", coordinator)
        self.assertIn("checkpointStore.AcquireDurableApplyingLeaseAsync", coordinator)

    def test_exact_member_prerequisites_time_and_compensating_correction_are_visible(self) -> None:
        page = self.read("Sr5CareerSkillGroupWizardPage.cs")
        coordinator = self.read("Sr5CareerSkillGroupCoordinator.cs")
        for marker in (
            "EnabledMemberCount",
            "CharacterCareerSkillGroupPrerequisiteResult",
            "ApplicationDuration",
            "TimeAuthority",
            "Correct this advancement",
            "You cannot undo a saved skill group advancement here.",
        ):
            self.assertIn(marker, page)
        self.assertIn("correct.IsEnabled = false;", page)
        self.assertNotIn("correct.Clicked +=", page)
        self.assertIn("CorrectAsync", coordinator)
        self.assertIn("Atomic skill-group correction authority is not exposed", coordinator)

    def test_career_and_build_surfaces_enter_the_phone_wizard(self) -> None:
        career = self.read("Sr5CareerWizardPage.cs")
        build = self.read("BuildPage.cs")
        phone_model = self.read("Sr5CareerWizardPhoneModel.cs")
        for source in (career, build):
            self.assertIn("Sr5CareerSkillGroupCoordinator", source)
            self.assertIn("new Sr5CareerSkillGroupWizardPage", source)
        self.assertIn(
            "Sr5CareerWizardActionIds.AdvanceSkillGroup => PrepareSkillGroupWizardAsync(token)", career,
        )
        prepare = career.split("PrepareSkillGroupWizardAsync(CancellationToken token)", 1)[1].split("}", 1)[0]
        self.assertLess(prepare.index("await authority.PrepareAsync(token)"),
                        prepare.index("() => new Sr5CareerSkillGroupWizardPage(Coordinator, editor)"))
        navigate = career.split("await authority.PrepareSelectedAsync(actionId, entry", 1)[1]
        self.assertLess(navigate.index("if (!currentPage()) return;"),
                        navigate.index("await Navigation.PushAsync(destination());"))
        self.assertIn("Sr5CareerWizardActionIds.AdvanceSkillGroup", phone_model)
        self.assertIn('"sr5-career/advancement/skill-group/choose"', phone_model)
        self.assertIn('automationId: "build-career-skill-group-editor"', build)

    def test_all_career_domains_use_the_shared_created_sr5_guard(self) -> None:
        affected = "\n".join(
            self.read(name)
            for name in (
                "Sr5CareerSkillGroupCoordinator.cs",
                "Sr5CareerSkillGroupWizardPage.cs",
                "Sr5CareerKnowledgeSkillWizardPage.cs",
                "Sr5CareerQualityCoordinator.cs",
            )
        )
        self.assertGreaterEqual(affected.count("Sr5CareerRunnerGuard.RequireCreated"), 10)
        self.assertNotIn("Sr5CareerActiveSkillCoordinator.RequireCreatedSr5", affected)

    def test_behavioral_authority_harness_covers_restart_tampering_and_blockers(self) -> None:
        harness = (
            REPO
            / "tests"
            / "Chummer.Android.Sr5CareerSkillGroup.Tests"
            / "Program.cs"
        ).read_text(encoding="utf-8")
        for marker in (
            "ExactDraftBindsTypedIdentityQuotePlanAndDigests",
            "BlockedQuotesNeverBecomeDrafts",
            "SharedRunnerGuardIsDomainNeutral",
            "CheckpointRejectsTamperingAndPriorSchemaLocks",
            "CoordinatorVerifiesOnlyAtomicCoreResultAsync",
            "ApplyingCrashResolvesByExactCommandReplayAsync",
            "CheckpointCasRejectsForgedResolutionAndWrongOwner",
            "SharedMutationOwnerBlocksCrossLaneApply",
        ):
            self.assertIn(marker, harness)


if __name__ == "__main__":
    unittest.main()
