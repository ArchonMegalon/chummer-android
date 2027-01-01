import ast
import importlib.util
import re
import sys
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path
from unittest import mock


REPO = Path(__file__).resolve().parents[1]
NATIVE = REPO / "src" / "Chummer.Android" / "Native"
MAUI_PROGRAM = REPO / "src" / "Chummer.Android" / "MauiProgram.cs"
DRIVER = REPO / "tests" / "run_api36_creation_wizard_foundation_e2e.py"


sys.path.insert(0, str(DRIVER.parent))
SPEC = importlib.util.spec_from_file_location("creation_foundation_driver", DRIVER)
assert SPEC is not None and SPEC.loader is not None
driver = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(driver)


class MetatypeNavigationDevice:
    """Small rendered-navigation fixture; it never invokes device transport."""

    parent_id = "creation-metatype-parent-fixture-core-parent"
    option_id = "creation-metatype-option-fixture-core-leaf"

    def __init__(self):
        self.level = "foundation"
        self.taps = []
        self.backs = []

    def hierarchy(self):
        selector = self.parent_id if self.level == "families" else self.option_id
        if self.level not in ("families", "leaves"):
            raise AssertionError(f"Unexpected option scan on {self.level}")
        return [driver.shared.UiNode({
            "resource-id": selector,
            "text": "Display text does not establish ancestry",
            "enabled": "true", "clickable": "true", "bounds": "[20,100][900,200]",
        })]

    def node_has_tappable_bounds(self, _node):
        return True

    def shell(self, *args):
        if args[:2] != ("input", "tap"):
            raise AssertionError(args)
        selector = self.hierarchy()[0].attributes["resource-id"]
        self.tap(selector)

    def tap(self, selector, **_kwargs):
        expected, destination = {
            "foundation": ("creation-foundation-open-metatype", "families"),
            "families": (self.parent_id, "leaves"),
            "leaves": (self.option_id, "preview"),
        }[self.level]
        if selector != expected:
            raise AssertionError(f"{self.level}: expected {expected}, got {selector}")
        self.taps.append(selector)
        self.level = destination

    def wait(self, selector, **_kwargs):
        visible = {
            "foundation": {"creation-foundation-open-metatype"},
            "families": {"creation-metatype-page", "creation-metatype-budget", self.parent_id},
            "leaves": {"creation-metatype-page", "creation-metatype-budget", self.option_id},
            "preview": {"creation-metatype-preview-page"},
        }[self.level]
        if selector not in visible:
            raise AssertionError(f"{selector} is absent on {self.level}")

    def wait_for_single_exact_resource_id(self, selector, **kwargs):
        self.wait(selector, **kwargs)

    def back(self):
        self.backs.append(self.level)
        self.level = {"preview": "leaves", "leaves": "families", "families": "foundation"}[self.level]


class CreationWizardSourceContractTests(unittest.TestCase):
    def test_metatype_driver_enters_observed_parent_before_observed_leaf(self) -> None:
        device = MetatypeNavigationDevice()
        with mock.patch.object(driver.shared, "reset_scroll_to_top"):
            selection = driver.open_metatype_preview(device)
        self.assertEqual((device.parent_id, device.option_id), selection)
        self.assertEqual("preview", device.level)
        self.assertEqual([
            "creation-foundation-open-metatype", device.parent_id, device.option_id,
        ], device.taps)

    def test_metatype_driver_reopens_same_ids_and_cancels_through_both_lists(self) -> None:
        device = MetatypeNavigationDevice()
        selection = (device.parent_id, device.option_id)
        with mock.patch.object(driver.shared, "reset_scroll_to_top"), mock.patch.object(
            driver, "tap_first_enabled_prefix", side_effect=AssertionError("Reopen must reuse observed IDs"),
        ):
            self.assertEqual(selection, driver.open_metatype_preview(device, selection=selection))
            driver.cancel_metatype_preview(device, selection[0])
        self.assertEqual("foundation", device.level)
        self.assertEqual(["preview", "leaves", "families"], device.backs)
        self.assertEqual([
            "creation-foundation-open-metatype", device.parent_id, device.option_id,
        ], device.taps)

    def test_prerequisite_missing_choices_reuse_exact_selection_and_grant_readiness(self) -> None:
        source = (NATIVE / "CreationPrerequisitePage.cs").read_text(encoding="utf-8")
        self.assertIn("missingRequired: selected is null", source)
        self.assertIn("missingRequired: selectedHeritage is null", source)
        missing = source.split("bool missingTalentChoice =", 1)[1].split(";", 1)[0]
        self.assertIn("selectedTalent is null", missing)
        self.assertIn("!CreationPrerequisitePhoneAuthority.TalentGrantSelectionsComplete(", missing)
        self.assertIn("_draft.TalentActiveSkillSelectionIds(state, Coordinator.State)", missing)
        self.assertIn("_draft.TalentSkillGroupSelectionIds(state, Coordinator.State)", missing)
        self.assertNotIn(".Quantity", missing)
        self.assertIn("missingRequired: missingTalentChoice", source)

    def test_dashboard_marks_only_current_required_incomplete_choices(self) -> None:
        source = (NATIVE / "BuildPage.cs").read_text(encoding="utf-8")
        missing = source.split("private bool IsMissingRequiredCreationChoice(", 1)[1].split("private ", 1)[0]
        self.assertIn("stepId == CharacterCreationWizardStepIds.Review", missing)
        self.assertIn("Outcome: CharacterCreationFinalizationOutcomes.Available", missing)
        self.assertIn("_creationFinalizationBinding?.Matches(Coordinator.State, snapshot) != true", missing)
        self.assertIn("!Coordinator.IsCreationFinalizationDisplayCurrent(Coordinator.State)", missing)
        self.assertNotIn("IsCreationFinalizationStateCurrent", missing)
        self.assertIn("step.StepId == stepId && step.IsRequired && !step.IsComplete", missing)
        self.assertNotIn(".Remaining", missing)
        stages = source.split("private IReadOnlyDictionary<string, CreationBudgetRoute> AddWizardStages(", 1)[1].split("private ", 1)[0]
        self.assertIn("missingRequired: IsMissingRequiredCreationChoice(stage.StepId)", stages)
        self.assertIn("enabled: canOpen", stages)
        wrapper = source.split("private Border CreationNavigationRow(", 1)[1].split("private ", 1)[0]
        self.assertIn("missingRequired: missingRequired", wrapper)
        self.assertIn("RunCreationNavigationAsync(selected, pressGeneration)", wrapper)

    def test_missing_required_choice_style_is_readable_and_not_color_only(self) -> None:
        source = (NATIVE / "NativeTheme.cs").read_text(encoding="utf-8")
        row = source.split("public static Border NavigationRow(", 1)[1].split("public static ", 1)[0]
        self.assertIn("bool missingRequired = false", row)
        self.assertIn("Body(title, missingRequired ? Danger : Text)", row)
        self.assertIn("if (missingRequired)\n            card.Stroke = Danger", row)
        self.assertIn("copy.Add(RequiredChoiceNotice(", row)
        self.assertIn("card.Opacity = enabled || missingRequired ? 1 : 0.55", row)
        self.assertIn("IsEnabled = enabled", row)
        self.assertIn("SemanticProperties.SetDescription(interaction, description)", row)
        self.assertIn('description += ". " + CreationFlowStrings.Get("Common.RequiredChoiceMissing"', row)

    def test_required_choice_notice_has_all_existing_creation_localizations(self) -> None:
        resources = REPO / "src" / "Chummer.Android" / "Resources" / "Localization"
        for suffix in ("", ".de", ".es"):
            root = ET.parse(resources / f"CreationFlowStrings{suffix}.resx").getroot()
            notices = root.findall("data[@name='Common.RequiredChoiceMissing']/value")
            self.assertEqual(1, len(notices), suffix)
            self.assertTrue(notices[0].text and notices[0].text.strip(), suffix)

    def test_dashboard_budgets_use_one_flat_card_without_repeated_action_copy(self) -> None:
        source = (NATIVE / "BuildPage.cs").read_text(encoding="utf-8")
        ribbon = source.split("private void AddBudgetRibbon(", 1)[1].split("private ", 1)[0]
        self.assertIn("VerticalStackLayout ribbon", ribbon)
        self.assertNotIn("FlexLayout ribbon", ribbon)
        self.assertIn('AutomationId = "creation-budget-list"', ribbon)
        self.assertIn("NativeTheme.Card(ribbon, new Thickness(0))", ribbon)
        self.assertIn("budgetCard.StrokeThickness = 0", ribbon)
        self.assertIn("budget.IsExact ? detail : null", ribbon)
        self.assertIn("SemanticProperties.SetDescription(interaction, accessibleCopy)", ribbon)
        self.assertNotIn("MinimumWidthRequest = 164", ribbon)
        self.assertIn("route.OpenBudgetAsync(projectedBudget.BudgetId)", ribbon)

    def test_compact_readiness_preserves_navigation_and_render_local_warnings(self) -> None:
        source = (NATIVE / "BuildPage.cs").read_text(encoding="utf-8")
        dashboard = source.split("private void AddCreationWizardDashboard()", 1)[1].split("private ", 1)[0]
        self.assertIn("AddWizardStages(", dashboard)
        self.assertIn("AddLegalNextSteps(snapshot, readiness, budgetRoutes, methodRoute, continueIndex)", dashboard)
        self.assertIn("var shownCompletionWarnings = new HashSet<string>(StringComparer.Ordinal)", dashboard)
        self.assertIn("AddFinalizationReviewAction(shownCompletionWarnings)", dashboard)
        self.assertIn("AddCompletionBlockers(snapshot, shownCompletionWarnings)", dashboard)
        self.assertIn(".Concat(snapshot.CompletionBlockers)", dashboard)
        readiness = source.split("private void AddCreationFinalizationStatus(", 1)[1].split("private ", 1)[0]
        self.assertIn('"creation-finalization-progress"', readiness)
        self.assertIn("progress.FontAttributes = FontAttributes.Bold", readiness)
        self.assertIn("diagnostics.Add(row)", readiness)
        self.assertNotIn("card.Add(row)", readiness)
        self.assertIn("projection.CanOpenReview", readiness)

    def test_refused_workspace_switch_is_visible_without_scrolling_or_auto_save(self) -> None:
        source = (NATIVE / "BuildPage.cs").read_text(encoding="utf-8")
        refresh = source.split("protected override void Refresh()", 1)[1].split("private void AddRouteMarker", 1)[0]
        self.assertEqual(1, refresh.count("AddFeedback();"))
        self.assertLess(refresh.index("AddFeedback();"), refresh.index("AddCreationWizardDashboard();"))
        picker = source.split("private bool AddWorkspacePicker(", 1)[1].split("private ", 1)[0]
        self.assertLess(picker.index("await Task.Yield();"), picker.index("BeginRunnerLoad();"))
        refused = picker.split("if (activated is null)", 1)[1].split("if (Coordinator.State.WorkspaceId", 1)[0]
        self.assertIn("HasUnsavedWorkspaceSwitchNotice", refused)
        self.assertIn('DisplayAlertAsync("Chummer", ReadableNotice!, "OK")', refused)
        self.assertNotIn("SaveAsync", picker)
        self.assertNotIn("Discard", picker)

    def test_workspace_picker_pairs_its_light_surface_with_readable_text(self) -> None:
        source = (NATIVE / "BuildPage.cs").read_text(encoding="utf-8")
        picker = source.split("private bool AddWorkspacePicker(", 1)[1].split("private ", 1)[0]
        self.assertIn("BackgroundColor = NativeTheme.Surface", picker)
        self.assertIn("TextColor = NativeTheme.Ink", picker)
        self.assertIn("TitleColor = NativeTheme.Muted", picker)
        self.assertIn('AutomationId = "build-workspace-picker"', picker)
        self.assertIn("(destination ?? _body).Add(picker)", picker)
        dashboard = source.split("private void AddCreationWizardDashboard()", 1)[1].split("private ", 1)[0]
        self.assertIn("if (!AddWorkspacePicker(header))", dashboard)
        self.assertIn("header.Loaded +=", dashboard)
        self.assertIn("ScheduleCreationDashboardRouteReady(", dashboard)

    def test_both_dashboard_routes_bind_each_typed_authority_to_its_own_step(self) -> None:
        source = (NATIVE / "BuildPage.cs").read_text(encoding="utf-8")
        # The compiled interaction matrix verifies the admission policy. This
        # separate wiring guard covers the shared card/Continue route table:
        # forwarding stage.StepId would wrongly authorize a different domain.
        calls = re.findall(
            r"bool canOpen(Attributes|Skills|Qualities|Contacts|Resources)\s*=\s*\w+(?:Stage|Step)\s*&&\s*"
            r"BuildPageUiProjection\.CanOpenExactTypedCreationStage\(\s*stage,\s*"
            r"CharacterCreationWizardStepIds\.(\w+),\s*readiness\.(\w+)\)",
            source,
        )
        expected = {
            "Attributes": ("Attributes", "Attributes"),
            "Skills": ("Skills", "Skills"),
            "Qualities": ("Qualities", "Qualities"),
            "Contacts": ("ContactsLifestyles", "Contacts"),
            "Resources": ("Resources", "Resources"),
        }
        self.assertEqual(5, len(calls))
        for route, (step, predicate) in expected.items():
            self.assertEqual(1, calls.count((route, step, predicate)), route)
        self.assertIn("AddLegalNextSteps(snapshot, readiness, budgetRoutes, methodRoute, continueIndex);", source)
        continuation = source.split("private void AddLegalNextSteps(", 1)[1].split("private ", 1)[0]
        self.assertIn("? methodRoute", continuation)
        self.assertIn("routes.GetValueOrDefault(stepId)", continuation)
        self.assertIn("if (route?.CanOpen != true) continue;", continuation)
        self.assertIn("route.Open,", continuation)
        self.assertIn("_body.Insert(insertAt, CreationNavigationRow(", continuation)
        self.assertIn("break;", continuation)
        self.assertNotIn(".Concat(readiness.", continuation)

    def test_readiness_is_local_to_one_dashboard_render(self) -> None:
        source = (NATIVE / "BuildPage.cs").read_text(encoding="utf-8")
        self.assertEqual(1, source.count("new CreationDashboardRenderReadiness("))
        self.assertIn("var readiness = new CreationDashboardRenderReadiness(", source)
        self.assertIn("AddBudgetRibbon(snapshot, attributes, skills, readiness, budgetRoutes, projection)", source)
        dashboard = source.split("private void AddCreationWizardDashboard()", 1)[1].split("private ", 1)[0]
        self.assertLess(dashboard.index("int continueIndex = _body.Count;"), dashboard.index("AddCreationMethodRoute("))
        self.assertLess(dashboard.index("AddWizardStages("), dashboard.index("AddBudgetRibbon("))
        self.assertEqual(1, source.count("creationResources, readiness);"))
        for method in ("AddBudgetRibbon", "AddWizardStages", "AddLegalNextSteps"):
            return_type = "IReadOnlyDictionary<string, CreationBudgetRoute>" if method == "AddWizardStages" else "void"
            section = source.split(f"private {return_type} {method}(", 1)[1].split("private ", 1)[0]
            self.assertNotRegex(section, r"HasAuthoritative(?:Attributes|Skills|Qualities|MagicResonance|CreationContacts|Resources)\(", method)

    def test_synchronous_creation_completions_drain_and_render_current_progress(self) -> None:
        source = (NATIVE / "BuildPage.cs").read_text(encoding="utf-8")
        resolver = source.split("private CreationDashboardAuthorityProjection? ResolveCreationProjection(", 1)[1].split(
            "private static void ResolveCreationPhase", 1)[0]
        self.assertIn("observedProgress = projection.Progress;", resolver)
        self.assertIn("!updated.Progress.Equals(observedProgress)", resolver)
        self.assertIn("_creationProjection = _creationProjection! with", resolver)
        self.assertIn("Progress = _creationProjection!.Progress.WithTerminal(phase, failed: true)", resolver)
        completion = source.split("private void ScheduleCreationPhaseAcceptance<TResult>(", 1)[1].split(
            "private static void TraceCreationPhase", 1)[0]
        after_refill = completion.split("ResolveCreationProjection(snapshot);", 1)[1]
        self.assertNotIn("return;", after_refill)
        self.assertIn("_creationProjection is { } refreshed", after_refill)
        self.assertIn("refreshed.Progress", after_refill)

    def test_android_injects_authoritative_foundation_into_overview_state_factory(self) -> None:
        source = MAUI_PROGRAM.read_text(encoding="utf-8")
        runtime_registration = source.index("builder.Services.AddChummerLocalRuntimeClient(")
        factory_registration = source.index(
            "builder.Services.AddSingleton<IWorkspaceOverviewStateFactory>(provider =>"
        )
        presenter_registration = source.index(
            "builder.Services.AddSingleton<ICharacterOverviewPresenter, CharacterOverviewPresenter>();"
        )

        self.assertLess(runtime_registration, factory_registration)
        self.assertLess(factory_registration, presenter_registration)
        self.assertIn(
            "provider.GetRequiredService<ICharacterCreationFoundationService>()",
            source[factory_registration:presenter_registration],
        )
        self.assertIn(
            "builder.Services.AddSingleton<ICharacterCreationFoundationInteractionPresenter>(provider =>",
            source,
        )
        self.assertIn("new CharacterCreationFoundationInteractionPresenter(", source)

    def test_foundation_interaction_stays_behind_presentation_and_refreshes_overview(self) -> None:
        source = (NATIVE / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")
        for marker in (
            "ICharacterCreationFoundationInteractionPresenter foundationInteractionPresenter",
            "LoadCreationFoundation()",
            "PrepareCreationFoundation(",
            "ConfirmCreationFoundationAsync(",
            "_foundationInteractionPresenter.Load(State)",
            "_foundationInteractionPresenter.Prepare(State, input)",
            "_foundationInteractionPresenter.Confirm(State, confirmation)",
            "await _presenter.LoadAsync(receipt.WorkspaceId, cancellationToken)",
            "OverviewMatchesFoundationReceipt(State, result, receipt)",
            "CharacterCreationFoundationInteractionBlockers.RefreshAuthorityRequired",
            "foundation.PendingDraft is { } draft",
            "!draft.CharacterEffectsApplied",
        ):
            self.assertIn(marker, source)

    def test_phone_foundation_pages_render_authority_and_keep_explicit_preview(self) -> None:
        selection = (NATIVE / "CreationFoundationPage.cs").read_text(encoding="utf-8")
        preview = (NATIVE / "CreationFoundationPreviewPage.cs").read_text(encoding="utf-8")
        authority = (NATIVE / "CreationFoundationPhoneAuthority.cs").read_text(encoding="utf-8")
        dashboard = (NATIVE / "BuildPage.cs").read_text(encoding="utf-8")

        for marker in (
            "Coordinator.LoadCreationFoundation()",
            "state.MetatypeOptions",
            "AddNationalitySelection(state)",
            "new CreationNationalityPage(Coordinator, _phoneDraft)",
            '"creation-foundation-open-nationality"',
            "nationality.FollowUps.Concat(version?.FollowUps ?? [])",
            'string.Equals(prompt.InputKind, "select"',
            'string.Equals(prompt.InputKind, "single-select"',
            "option.SourceValue",
            "Unsupported follow-up kind:",
            "new CreationMetatypePage(Coordinator, _phoneDraft)",
            '"creation-foundation-open-metatype"',
            "Coordinator.PrepareCreationFoundation(",
            "new CreationFoundationPreviewPage(Coordinator, prepared)",
            '"creation-foundation-prepare-preview"',
            '"creation-foundation-pending-draft"',
            '"creation-foundation-pending-compilation-status"',
            '"creation-foundation-pending-character-effects-applied"',
        ):
            self.assertIn(marker, selection)
        for forbidden in ('?? "Human"', "Picker", "SelectedIndex = 0"):
            self.assertNotIn(forbidden, selection)

        for marker in (
            "IsMetatypeEvaluationCandidate(",
            "HasExactCandidateIdentityCostAndSource(",
            "HasOnlyEligibilityAuthorityBlocker(",
            "CharacterCreationFoundationBlockers.CharacterEligibilityAuthorityRequired",
            "HasOnlyTypedMetatypeRequirements(",
            "requirement.RequiresCharacterAuthority",
            'string.Equals(requirement.Operator, "oneof"',
            'string.Equals(requirement.SubjectKind, "metatype"',
            "selectedMetatype.Label",
        ):
            self.assertIn(marker, authority)

        for marker in (
            "private readonly CharacterCreationFoundationPreparedPreview _prepared",
            "_prepared.PreviewDigest",
            "ExplicitlyConfirmed: true",
            "Coordinator.ConfirmCreationFoundationAsync(",
            "_prepared.LifeModuleBudgetBefore",
            "_prepared.LifeModuleBudgetAfter",
            "foreach (CharacterCreationFoundationDiffEntry diff in _prepared.Diff)",
            '"creation-foundation-preview-diff-',
            '"creation-foundation-confirm"',
            '"creation-foundation-character-effects-applied"',
            '"creation-foundation-compilation-status"',
            '"creation-foundation-save"',
        ):
            self.assertIn(marker, preview)
        self.assertLess(
            selection.index("Coordinator.PrepareCreationFoundation("),
            selection.index("new CreationFoundationPreviewPage(Coordinator, prepared)"),
        )
        self.assertNotIn("Coordinator.PrepareCreationFoundation", preview)

        for marker in (
            "HasAuthoritativeFoundationOptions()",
            "CharacterCreationWizardStepIds.Foundation",
            "CharacterCreationWizardStepIds.LifeModules",
            "new CreationFoundationPage(Coordinator)",
            "Coordinator.State.Profile?.Created == false",
            "!foundation.CharacterCreated",
        ):
            self.assertIn(marker, dashboard)

    def test_phone_metatype_deep_navigation_is_typed_exact_and_non_writing(self) -> None:
        draft = (NATIVE / "CreationFoundationPhoneDraft.cs").read_text(encoding="utf-8")
        options = (NATIVE / "CreationMetatypePage.cs").read_text(encoding="utf-8")
        preview = (NATIVE / "CreationMetatypePreviewPage.cs").read_text(encoding="utf-8")
        foundation = (NATIVE / "CreationFoundationPage.cs").read_text(encoding="utf-8")

        for marker in (
            "ConfirmedMetatypeOptionId",
            "BindingEquals(_binding, state.Binding)",
            "left.WorkspaceId.Equals(right.WorkspaceId)",
            "left.ContentRevision == right.ContentRevision",
            "left.SavedRevision == right.SavedRevision",
            "left.RawCharacterXmlDigest",
            "left.SourceDigest",
            "left.EnabledSources.SequenceEqual",
            "state.FoundationSnapshotDigest",
            "ResolveUniqueEnabledOption",
            "ResolveUniqueOption",
            "option.OptionId",
            "matches.Length == 1",
            "pending.RequestedMetatype",
            "pending.CharacterEffectsApplied",
            "pending.WorkspaceId.Equals(state.Binding.WorkspaceId)",
            "pending.SourceDigest",
        ):
            self.assertIn(marker, draft)

        for marker in (
            'AutomationId = "creation-metatype-page"',
            "Coordinator.LoadCreationFoundation()",
            "Coordinator.State.Profile?.Created != false",
            "_draft.Matches(state)",
            "state.MetatypeOptions",
            "option.OptionId",
            "option.IsEnabled",
            "option.DisableReasonKey",
            "option.DisableReasonArguments",
            "option.Costs",
            "cost.BudgetId",
            "option.SourceId",
            "option.SourcePage",
            "option.SourceAnchorIds",
            "budget.Remaining",
            "budget.IsExact",
            "new CreationMetatypePreviewPage(",
            '"creation-metatype-option-',
        ):
            self.assertIn(marker, options)

        for marker in (
            'AutomationId = "creation-metatype-preview-page"',
            "_draft.ResolveCandidate(state, _candidateOptionId)",
            "state.AuthorityBlockers",
            "state.LifeModuleBudget.Blockers",
            "state.LifeModuleBudget.IsExact",
            "option.Consequences",
            "consequence.SourceAnchorIds",
            "option.SourceAnchorIds",
            "option.DisableReasonArguments",
            "NativeTheme.PrimaryButton(CreationAllocationStrings.Get(",
            '"MetatypePreview.Confirm",',
            '"Use this metatype"));',
            'AutomationId = "creation-metatype-confirm"',
            "_draft.TryConfirmMetatype(state, _candidateOptionId)",
            "Navigation.PopAsync(animated: false)",
            "Navigation.NavigationStack.LastOrDefault() is CreationMetatypePage",
            "No character data is written here",
        ):
            self.assertIn(marker, preview)

        self.assertIn("_phoneDraft.Bind(state)", foundation)
        self.assertIn("_phoneDraft.ResolveConfirmedMetatype(state)", foundation)
        self.assertIn("metatype.Label", foundation)
        combined = draft + options + preview
        for forbidden in (
            '"Human"',
            '"Elf"',
            "Picker",
            "Coordinator.PrepareCreationFoundation",
            "Coordinator.ConfirmCreationFoundationAsync",
            "SaveAsync(",
            "System.Xml",
            "XmlDocument",
            "NativeCommandPage",
            "AddSectionActions",
            "AddQuickActions",
        ):
            self.assertNotIn(forbidden, combined)

    def test_phone_nationality_deep_navigation_is_typed_exact_and_non_writing(self) -> None:
        draft = (NATIVE / "CreationFoundationPhoneDraft.cs").read_text(encoding="utf-8")
        authority = (NATIVE / "CreationFoundationPhoneAuthority.cs").read_text(encoding="utf-8")
        options = (NATIVE / "CreationNationalityPage.cs").read_text(encoding="utf-8")
        preview = (NATIVE / "CreationNationalityPreviewPage.cs").read_text(encoding="utf-8")
        foundation = (NATIVE / "CreationFoundationPage.cs").read_text(encoding="utf-8")

        for marker in (
            "ConfirmedNationalityModuleId",
            "ConfirmedNationalityVersionId",
            "ResolveUniqueModule",
            "ResolveUniqueVersion",
            "TryConfirmNationality",
            "ResolvePendingNationalitySelection",
            "ResolvePendingFollowUpValues",
            "pending.Selection.ModuleId",
            "pending.Selection.VersionId",
            "pending.RequirementEvaluations.All",
            "!requirement.RequiresCharacterAuthority || requirement.IsMet",
            "option.SourceValue",
        ):
            self.assertIn(marker, draft)

        for marker in (
            "CanOpenModule",
            "CanReviewSelection",
            "state.MetatypeOptions.Count",
            "selectedMetatype.Label",
            "module.StageOrder != LifeModuleJourneyStageOrders.Nationality",
            "module.StageId",
            "module.CanRepeat",
            "module.KarmaIsExact",
            "version.KarmaIsExact",
            "module.SourceAnchorIds",
            "version.SourceAnchorIds",
            "module.AuthorityBlockers",
            "version?.AuthorityBlockers",
            "HasOnlyTypedMetatypeRequirements",
            "AcceptedValues.Contains",
        ):
            self.assertIn(marker, authority)

        for marker in (
            'AutomationId = "creation-nationality-page"',
            'AutomationId = "creation-nationality-version-page"',
            'AutomationId = "creation-nationality-version-budget"',
            "Coordinator.LoadCreationFoundation()",
            "_draft.Matches(state)",
            "_draft.ResolveConfirmedMetatype(state)",
            "state.NationalityOptions",
            "module.ModuleId",
            "version.VersionId",
            "module.KarmaCost",
            "version.KarmaCost",
            "module.AuthorityBlockers",
            "version.AuthorityBlockers",
            "module.SourceAnchorIds",
            "version.SourceAnchorIds",
            "budget.Remaining",
            "CreationNationalityPreviewPage",
            '"creation-nationality-option-',
            '"creation-nationality-version-option-',
        ):
            self.assertIn(marker, options)

        for marker in (
            'AutomationId = "creation-nationality-preview-page"',
            "CreationFoundationPhoneAuthority.ResolveUniqueModule",
            "CreationFoundationPhoneAuthority.ResolveUniqueVersion",
            "CreationFoundationPhoneAuthority.CanReviewSelection",
            "module.IsEnabled",
            "version.IsEnabled",
            "module.Requirements.Concat",
            "module.Effects.Concat",
            "module.FollowUps.Concat",
            "requirement.RequirementId",
            "requirement.Operator",
            "requirement.SubjectKind",
            "requirement.AcceptedValues",
            "requirement.DisableReasonArguments",
            "effect.EffectId",
            "effect.SourceAnchorIds",
            'NativeTheme.PrimaryButton("Use this Nationality")',
            'AutomationId = "creation-nationality-confirm"',
            "_draft.TryConfirmNationality(state, _moduleId, _versionId)",
            "Navigation.PopAsync(animated: false)",
            "CreationNationalityPage",
            "CreationNationalityVersionPage",
            "No character data is written here",
        ):
            self.assertIn(marker, preview)

        self.assertIn("_phoneDraft.ResolveConfirmedNationality(state)", foundation)
        self.assertIn("_phoneDraft.ResolveConfirmedNationalityVersion(state)", foundation)
        self.assertIn("SelectedNationalityVersion(state)?.VersionId", foundation)
        combined = draft + authority + options + preview
        for forbidden in (
            "Picker",
            "SelectedIndex = 0",
            "Coordinator.PrepareCreationFoundation",
            "Coordinator.ConfirmCreationFoundationAsync",
            "ApplyAttributeEditAsync",
            "AttributeEditRequest",
            "SaveAsync(",
            "System.Xml",
            "XmlDocument",
            '"Human"',
            '"Elf"',
        ):
            self.assertNotIn(forbidden, combined)

    def test_uncreated_build_is_gated_before_exhaustive_editor(self) -> None:
        source = (NATIVE / "BuildPage.cs").read_text(encoding="utf-8")
        start = source.index("if (Coordinator.State.Profile.Created == false)")
        end = source.index('Title = PhoneStrings.Get("RunnerSheet", "Sheet");', start)
        creation_branch = source[start:end]

        self.assertNotIn("SetExhaustiveActionsVisible", source)
        self.assertIn("AddCreationWizardDashboard();", creation_branch)
        self.assertIn("return;", creation_branch)
        for forbidden in ("AddDossier();", "AddBuildAreas();"):
            self.assertNotIn(forbidden, creation_branch)
        self.assertNotIn("AddTools", source)

        refresh = source[source.index("protected override void Refresh()") :]
        refresh = refresh[: refresh.index("private void AddRouteMarker")]
        self.assertNotIn("AddDossier();", refresh)
        self.assertNotIn("AddBuildAreas();", refresh)
        self.assertGreater(source.index("private void AddDossier()"), end)
        self.assertGreater(source.index("private void AddBuildAreas()"), end)
        self.assertIn('automationId: "build-free-sprite-conversion"', source)
        self.assertGreater(source.index('automationId: "build-free-sprite-conversion"'), end)

    def test_dashboard_is_projection_only_and_life_modules_fail_closed(self) -> None:
        source = (NATIVE / "BuildPage.cs").read_text(encoding="utf-8")
        for marker in (
            "Coordinator.State.CreationWizard",
            "CharacterCreationWizardSnapshot",
            "snapshot.Budgets",
            "snapshot.Steps",
            "snapshot.CompletionBlockers",
            "active?.LegalNextStepIds",
            '"creation-wizard-binding"',
            '"creation-wizard-life-modules-blocked"',
            "CharacterCreationBuildMethods.LifeModules",
            "lifeModuleStage.IsAvailable",
            "will not substitute or claim",
            'PhoneStrings.Get("CreationBudgetsUnavailable",',
        ):
            self.assertIn(marker, source)
        self.assertNotIn("new CharacterCreationBudgetState", source)
        self.assertNotIn("BuildNewCharacterKarmaWorkflowDialog", source)
        self.assertNotIn("new RookConversationPage", source)
        self.assertNotIn('"creation-wizard-rook"', source)

    def test_attributes_use_dedicated_creation_authority_not_post_create_editor(self) -> None:
        dashboard = (NATIVE / "BuildPage.cs").read_text(encoding="utf-8")
        editor = (NATIVE / "AttributeEditPage.cs").read_text(encoding="utf-8")
        creation = (NATIVE / "CreationAttributesPage.cs").read_text(encoding="utf-8")

        self.assertIn("Coordinator.LoadCreationAttributes", dashboard)
        self.assertIn("CreationAttributesPhoneAuthority.IsReady", dashboard)
        self.assertIn("new CreationAttributesPage(Coordinator, authority, budgetId)", dashboard)
        self.assertIn("CreationPageAuthorityCache.Resolve(", creation)
        self.assertIn("OpenCreationAttributesAsync", dashboard)
        self.assertIn("AttributeEditRequest path must", dashboard)
        self.assertIn("AttributeEditRequest", editor)
        self.assertIn("ApplyAttributeEditAsync", editor)
        self.assertNotIn("AttributeEditRequest", creation)
        self.assertNotIn("ApplyAttributeEditAsync", creation)

    def test_rook_is_workspace_revision_digest_bound_and_non_mutating(self) -> None:
        store = (NATIVE / "RookConversation.cs").read_text(encoding="utf-8")
        page = (NATIVE / "RookConversationPage.cs").read_text(encoding="utf-8")
        coordinator = (NATIVE / "RunnerSessionCoordinator.cs").read_text(encoding="utf-8")

        for marker in (
            "Dictionary<string, Thread>",
            'PreferencePrefix = "chummer.android.rook-thread.v1."',
            "Preferences.Default.Get",
            "Preferences.Default.Set",
            "MaximumMessagesPerThread = 80",
            "IsValidPersistedMessage",
            "CharacterCreationWizardStepIds.LifeModules",
            "lifeModuleStage.IsAvailable",
            "snapshot.WorkspaceId",
            "snapshot.WorkspaceRevision",
            "snapshot.SnapshotDigest",
            "IsStale(long currentRevision, string? currentSnapshotDigest)",
            "RookLocalGroundedResponder.Answer",
            "Local grounded fallback",
        ):
            self.assertIn(marker, store)
        for marker in (
            '"rook-local-grounded-fallback"',
            '"rook-current-binding"',
            "bool stale = message.IsStale(currentSnapshot.WorkspaceRevision, currentSnapshot.SnapshotDigest)",
            '? PhoneStrings.Format("EditorUXRookEarlierAnswer",',
            'PhoneStrings.Get("EditorUXRookStaleHelp",',
            "message.Text, stale ? NativeTheme.Muted : NativeTheme.Text",
        ):
            self.assertIn(marker, page)
        self.assertIn('PhoneStrings.Get("EditorUXRookStaleHelp",', page.split("if (stale)", 1)[1].split("_messages.Add(", 1)[0])
        self.assertIn("snapshot.WorkspaceRevision != State.ContentRevision", coordinator)
        self.assertIn("_rookConversations.AddGroundedTurn(snapshot, question)", coordinator)
        combined = store + page
        for forbidden in ("HttpClient", "BuildGhostAlicePacketLoader", "ApplyAttributeEditAsync", "SaveAsync("):
            self.assertNotIn(forbidden, combined)

    def test_completed_setup_routes_only_authoritative_uncreated_workspace(self) -> None:
        source = (NATIVE / "NativeDialogPage.cs").read_text(encoding="utf-8")
        route = source[source.index("bool routeToCreationWizard"):source.index("else", source.index("bool routeToCreationWizard"))]
        self.assertIn("CreateCharacterActionId", route)
        self.assertIn("CompleteNewCharacterWorkflowActionId", route)
        self.assertIn("_coordinator.State.WorkspaceId is not null", route)
        self.assertIn("_coordinator.State.Profile?.Created == false", route)
        self.assertIn("UsesTabletComposition: false", route)
        self.assertIn("await shell.GoToAsync(PhoneShellRoutes.RunnerAbsolute)", route)
        self.assertLess(
            route.index("await CloseCoreAsync(updatePresenter: false)"),
            route.index("await shell.GoToAsync(PhoneShellRoutes.RunnerAbsolute)"),
        )

    def test_api36_driver_is_scripted_but_not_executed_by_unit_tests(self) -> None:
        source = DRIVER.read_text(encoding="utf-8")
        ast.parse(source)
        self.assertIn('"profile": "phone"', source)
        self.assertIn('"status": "scripted_not_executed"', source)
        self.assertIn("shared.open_creation_dashboard(", source)
        self.assertNotIn('device.wait("creation-wizard-dashboard"', source)
        self.assertNotIn('device.tap("Continue building"', source)
        self.assertNotIn('device.tap("creation-wizard-rook"', source)
        self.assertNotIn('device.set_text("rook-question"', source)
        self.assertNotIn('device.tap("rook-send-question"', source)
        self.assertIn("def assert_creation_editor_gated", source)
        self.assertIn('"build-career-create-expense"', source)
        self.assertGreaterEqual(source.count("assert_creation_editor_gated(device)"), 3)
        for marker in (
            'device.tap_until_visible(\n        "creation-stage-foundation"',
            'device.tap("creation-foundation-open-metatype"',
            'tap_first_enabled_prefix(device, "creation-metatype-option-")',
            'device.wait("creation-metatype-preview-page"',
            'device.tap("creation-metatype-confirm"',
            'device.tap("creation-foundation-open-nationality"',
            'device.wait("creation-nationality-page"',
            'tap_first_enabled_prefix(device, "creation-nationality-option-")',
            '"creation-nationality-version-page"',
            '"creation-nationality-preview-page"',
            'tap_first_enabled_prefix(\n            device,\n            "creation-nationality-version-option-"',
            'device.tap("creation-nationality-confirm"',
            'Back navigation did not restore the confirmed Nationality selection',
            'Pending Foundation draft did not resume its typed Nationality IDs',
            'Process restart did not resume the typed Nationality IDs',
            'device.tap("creation-foundation-prepare-preview"',
            'device.wait("creation-foundation-preview-diff-"',
            'device.tap("creation-foundation-confirm"',
            'device.wait("creation-foundation-confirm-receipt"',
            'device.tap("creation-foundation-save"',
            'device.wait("creation-foundation-pending-draft"',
            '"foundationDraftSaveReloadAndProcessRestart": "pass"',
            '"foundationMetatypeDeepNavigation": "pass"',
            '"foundationMetatypeBackRestoration": "pass"',
            '"foundationNationalityDeepNavigation": "pass"',
            '"foundationNationalityExplicitDraftConfirm": "pass"',
            '"foundationNationalityBackRestoration": "pass"',
            '"foundationNationalityPendingDraftResume": "pass"',
            '"foundationCharacterEffectsAppliedFalse": "pass"',
            '"foundationCompilationPending": "pass"',
            '"advancedEditorNeverExposedWhileCreatedFalse": "pass"',
        ):
            self.assertIn(marker, source)
        self.assertIn('device.shell("am", "force-stop", shared.PACKAGE)', source)
        self.assertIn('"rookLaunchPostponedAndAbsent": "pass"', source)
        self.assertNotIn('"profile": "tablet"', source)


if __name__ == "__main__":
    unittest.main()
