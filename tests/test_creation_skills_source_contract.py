import unittest
from pathlib import Path


REPO = Path(__file__).resolve().parents[1]
NATIVE = REPO / "src" / "Chummer.Android" / "Native"


class CreationSkillsSourceContractTests(unittest.TestCase):
    def test_missing_native_language_cue_waits_for_an_accepted_language_choice(self) -> None:
        page = (NATIVE / "CreationSkillsPage.cs").read_text(encoding="utf-8")
        native = page.split("private void AddNativeLanguage(", 1)[1].split("private void AddBinding(", 1)[0]
        self.assertIn("item.IsNativeLanguage", native)
        chosen, missing = native.split("if (chosen.Length > 0)", 1)[1].split("else", 1)
        self.assertNotIn("RequiredChoiceNotice", chosen)
        self.assertIn('RequiredChoiceNotice("creation-skills-native-language-required")', missing)
        self.assertIn("TitleColor = NativeTheme.Danger", missing)
        self.assertIn("if (chosen.Length == 0) NativeTheme.BindColor(border, global::Microsoft.Maui.Controls.Border.StrokeProperty, new SolidColorBrush(NativeTheme.Danger))", missing)
        # Selecting an item alone must not clear a required choice before Core preview accepts it.
        selection = missing.split("picker.SelectedIndexChanged +=", 1)[1].split("long renderGeneration", 1)[0]
        self.assertNotIn("IsVisible", selection)
        self.assertNotIn("Stroke", selection)

    def test_skills_ledgers_share_one_card_without_hiding_any_budget(self) -> None:
        page = (NATIVE / "CreationSkillsPage.cs").read_text(encoding="utf-8")
        self.assertIn('summary.AutomationId = "creation-skills-budgets"', page)
        self.assertIn('summary.AutomationId = "creation-skills-preview-budgets"', page)
        self.assertIn("CreationSkillsBudgetRow.Create(", page)
        self.assertIn("current.Remaining", page)
        self.assertIn("current.Used", page)
        self.assertIn("current.Total", page)
        self.assertIn("current.Remaining < 0 ? NativeTheme.Danger : NativeTheme.Text", page)

    def test_specializations_use_complete_catalog_and_guarded_direct_selection(self) -> None:
        page = (NATIVE / "CreationSkillsPage.cs").read_text(encoding="utf-8")
        self.assertNotIn("source.Specializations.Take(", page)
        self.assertIn("source.Specializations.ToArray()", page)
        self.assertIn("options.Select(option => SkillCatalogStrings.SpecializationName(", page)
        self.assertIn("options[index - 1].OptionId", page)
        self.assertIn("index == currentIndex", page)
        self.assertIn("renderGeneration != _renderGeneration", page)
        self.assertIn("!IsCurrentAppearanceGeneration(appearanceGeneration)", page)
        selection = page.split("private void AddSpecializationPicker(", 1)[1].split("private void ShowRatingFeedback", 1)[0]
        self.assertIn("_draft.TryPreviewPrepared", selection)
        self.assertIn("if (accepted) { currentIndex = index; DraftChanged(); }", selection)
        self.assertIn("picker.SelectedIndex = currentIndex", selection)
        self.assertNotIn("creation-skill-specialization-preview-", selection)

    def test_dashboard_reads_wait_for_original_owner_only_on_background_worker(self) -> None:
        page = (NATIVE / "BuildPage.cs").read_text(encoding="utf-8")
        start = page.index("private void ResolveCreationPhase<TResult>")
        phase = page[start:page.index("private void ScheduleCreationPhaseAcceptance", start)]
        self.assertLess(phase.index("CharacterOverviewState original = Coordinator.State"), phase.index("queue.TryRequest("))
        self.assertIn("Coordinator.ReadCreationAuthority(original, loader, cancellationToken)", phase)
        coordinator = (NATIVE / "RunnerSessionCoordinator.CreationAttributes.cs").read_text(encoding="utf-8")
        self.assertIn("androidOwner.RunScheduledRead(owner, read, ct)", coordinator)
        self.assertIn("if (!AttributesDisplayCurrent(original))", coordinator)
        accessor = (NATIVE / "AndroidAccountOwnerContextAccessor.cs").read_text(encoding="utf-8")
        self.assertRegex(accessor, r"finally\s*\{\s*_readAdmission = previous;")
        self.assertIn("read!.Expected != expected", accessor)
        self.assertIn("lease is not null && lease.IsActiveOnCurrentThread", accessor)
        self.assertIn("!active.IsActiveOnCurrentThread || active.Stamp != expected", accessor)

    def test_skill_card_shows_core_rank_and_edits_point_allocation(self) -> None:
        page = (NATIVE / "CreationSkillsPage.cs").read_text(encoding="utf-8")
        catalog = page.split("private void AddCatalog(", 1)[1].split("private static string SkillDetail(", 1)[0]
        self.assertIn("(_draft.Preview?.Skills ?? state.Skills).SingleOrDefault", catalog)
        self.assertIn("detail.Text = SkillDetail(source, projection, selected?.Rating ?? 0)", catalog)
        self.assertIn("_draft.PointSelection(source)", catalog)
        self.assertIn("target => _draft.WithSkill(source, target - (CurrentSelection()?.Rating ?? 0))", catalog)
        detail = page.split("private static string SkillDetail(", 1)[1].split("private void ResetCatalogPagingIfAuthorityChanged", 1)[0]
        self.assertIn("projection?.Rating ?? 0", detail)
        self.assertIn("projection?.IsNativeLanguage == true", detail)
        for key in ("Skills.PointAllocation", "Skills.RanksFromKarma", "Skills.RanksFromGroup"):
            self.assertIn(key, detail)

    def test_phone_stage_consumes_only_core_skills_projections(self) -> None:
        page = (NATIVE / "CreationSkillsPage.cs").read_text(encoding="utf-8")
        draft = (NATIVE / "CreationSkillsPhoneDraft.cs").read_text(encoding="utf-8")
        authority = (NATIVE / "CreationSkillsPhoneAuthority.cs").read_text(
            encoding="utf-8"
        )
        coordinator = (NATIVE / "RunnerSessionCoordinator.cs").read_text(
            encoding="utf-8"
        ) + (NATIVE / "RunnerSessionCoordinator.CreationSkills.cs").read_text(encoding="utf-8")

        for marker in (
            'AutomationId = "creation-skills-page"',
            "Coordinator.LoadCreationSkills()",
            "CreationSkillsPhoneAuthority.AvailableActiveSkills(state)",
            "state.Authority.KnowledgeSkills",
            "CreationSkillsPhoneAuthority.AvailableGroups(state)",
            "CreationSkillsCatalogPaging.NormalizeOffset(",
            ".Take(CatalogPageSize)",
            'AutomationId = $"creation-skills-{catalogToken}-catalog-range"',
            "_draft.Preview?.ActiveSkillPointBudget ?? state.ActiveSkillPointBudget",
            "_draft.Preview?.SkillGroupPointBudget ?? state.SkillGroupPointBudget",
            "_draft.Preview?.KnowledgeSkillPointBudget ?? state.KnowledgeSkillPointBudget",
            "Coordinator.PreviewCreationSkills(state.Binding, skills, groups)",
            "protected override async Task<SaveResult> SaveDraftAsync()",
            'AutomationId = "creation-skills-preview-page"',
            'AutomationId = "creation-skills-confirm"',
            "Coordinator.ConfirmCreationSkillsAsync(",
            'AutomationId = "creation-skills-confirm-receipt"',
            '"SkillsPreview.DurablePendingFinalization"',
        ):
            self.assertIn(marker, page)

        for marker in (
            "CreationSkillsPhoneAuthority.IsReady(state, overview)",
            "CreationSkillsPhoneAuthority.BindingEquals(_binding, state.Binding)",
            "foreach (CharacterCreationSkillProjection item in state.Skills)",
            "foreach (CharacterCreationSkillGroupProjection item in state.SkillGroups)",
            "_availableSkills.Contains((source.Kind, source.SourceSkillId))",
            "_availableGroups.Contains(source.GroupId)",
            "CharacterCreationSkillsDigest.EqualsFixedTime(_snapshotDigest, state.SnapshotDigest)",
            "current.SpecializationOptionId",
            "source.CanBeNativeLanguage",
            "foreach (CharacterCreationSkillProjection item in preview.Skills)",
            "foreach (CharacterCreationSkillGroupProjection item in preview.SkillGroups)",
        ):
            self.assertIn(marker, draft)

        for marker in (
            "CharacterCreationSkillsSchemas.SnapshotV1",
            "CharacterCreationSkillsSchemas.PreviewV1",
            "BindingEquals(",
            "CanAdoptPreview(",
            "CanConfirmPreview(",
            "preview.RequiresExplicitConfirmation",
            "preview.CanConfirm",
            "CanonicallyEquals(",
            "ComputeIdempotencyKey(",
            'Schema = "chummer.android.creation-skills-idempotency.v1"',
            "ReceiptMatchesBeforeActivation(",
            "ReceiptMatches(",
            "CharacterCreationSkillsDigest.IsValidReceipt(",
            "!receipt.CharacterDocumentChanged",
            "CharacterCreationSkillsBlockers.PostCommitRefreshRequired",
            "CharacterCreationSkillsService.IsValidEditorStateProjection(state)",
            "CharacterCreationSkillsService.MatchesCompositePointSelection(",
            "CharacterCreationSkillsAccessRules.IsSkillAvailable(",
            "CharacterCreationSkillsAccessRules.IsGroupAvailable(",
        ):
            self.assertIn(marker, authority)

        for marker in (
            "IOwnerBoundCharacterCreationSkillsService? _ownerBoundSkillsService",
            "LoadCreationSkills()",
            "PreviewCreationSkills(",
            "ConfirmCreationSkillsAsync(",
            "service.Confirm(owner, new(canonical.Binding, allocations, groups,",
            "canonical.PreviewDigest, idempotencyKey, true",
            "service.Load(owner, new(receipt.WorkspaceId))",
            "issued.Load.Display.DisplayOwnerContext is not { } owner",
            "IOwnerBoundWorkspaceRefreshPresenter bound",
            "bound.LoadAsync(owner, receipt.WorkspaceId",
            "CreationSkillsPhoneAuthority.ReceiptMatches(",
            "CreationSkillsPhoneConfirmResult NeedsReopen()",
            "CharacterCreationSkillsBlockers.PostCommitRefreshRequired",
        ):
            self.assertIn(marker, coordinator)

        combined = page + draft + authority
        for forbidden in (
            "System.Xml",
            "XmlDocument",
            "XDocument",
            "XElement",
            "ApplySkillEdit",
            "SkillEditRequest",
            "AttributeEditRequest",
            "Guid.NewGuid",
            "({INTUnaug} + {LOGUnaug}) * 2",
            'source.Category, "Language"',
            '"Magical Active"',
            '"Resonance Active"',
            '"Aspected Magician"',
            "unlockskills",
        ):
            self.assertNotIn(forbidden, combined)

    def test_autosave_retains_fresh_core_preview_and_receipt_admission(self) -> None:
        page = (NATIVE / "CreationSkillsPage.cs").read_text(encoding="utf-8")
        for mutation in ("_draft.WithSkill(", "_draft.WithGroup(", "_draft.WithSpecialization("):
            self.assertIn(mutation, page)
        self.assertIn("await Task.Run(() => PrepareSavePreview(state, savingDraft, original, skills, groups))", page)
        self.assertIn("await Task.Run(() => PrepareSavedDraft(confirmed))", page)
        preparation = page.split("private PreparedSkillsPreview PrepareSavePreview(", 1)[1].split(
            "protected override async Task OpenNextStepAsync", 1)[0]
        self.assertIn("Coordinator.ReadCreationAuthority(original,", preparation)
        self.assertIn("savingDraft.Matches(state, original)", preparation)
        self.assertIn("savedDraft.Bind(fresh, Coordinator.State)", preparation)
        self.assertNotIn("_draft.Bind(", preparation)
        self.assertNotIn("Coordinator.ConfirmCreationSkillsAsync(", preparation)
        self.assertIn("Coordinator.IsCreationSkillsDraftDisplayCurrent(prepared.State ?? state)", page)
        self.assertIn("Coordinator.PreviewCreationSkills(state.Binding, skills, groups)", page)
        self.assertIn("var skills = savingDraft.Skills.ToArray();", page)
        self.assertIn("var groups = savingDraft.Groups.ToArray();", page)
        self.assertIn("Coordinator.IsCreationSkillsReceiptCurrent(receipt)", page)
        self.assertIn('confirmed.Outcome == "outcome-unknown"', page)
        self.assertNotIn("ActivePointTotal =", page)
        self.assertNotIn("KnowledgePointTotal =", page)

    def test_rating_preview_uses_detached_core_rules_without_store_reads(self) -> None:
        page = (NATIVE / "CreationSkillsPage.cs").read_text(encoding="utf-8")
        rating = page[page.index("    private void AddRatingSlider("):
                      page.index("    private Task PreviewAsync(")]
        for marker in ("RunWithConditionalRefreshAsync", "render == _renderGeneration",
                       "IsCurrentAppearanceGeneration(appearance)",
                       "Coordinator.IsCreationSkillsDraftDisplayCurrent(state)",
                       "_draft.HasPreparedState(state)", "_draft.TryPreviewPrepared(",
                       "accepted && !_ratingShapeChecks.All(check => check())"):
            self.assertIn(marker, rating)
        self.assertLess(rating.index("_draft.TryPreviewPrepared("), rating.index("foreach (var update"))
        self.assertNotIn("Task.Run", rating)
        self.assertNotIn("Coordinator.PreviewCreationSkills", rating)
        self.assertNotIn("ConfirmCreationSkills", rating)
        self.assertNotIn("error.Message", rating)
        self.assertIn("_draft.RetireSession();", page)
        self.assertIn("new CreationIntegerSlider(", rating)

    def test_incomplete_selection_is_local_only_and_explained_before_catalogs(self) -> None:
        page = (NATIVE / "CreationSkillsPage.cs").read_text(encoding="utf-8")
        draft = (NATIVE / "CreationSkillsPhoneDraft.cs").read_text(encoding="utf-8")
        self.assertIn("CreationSkillsPhoneAuthority.CanStagePreview(", draft)
        self.assertIn("CreationSkillsPhoneAuthority.CanAdoptPreview(", page)
        self.assertIn("CreationSkillsPhoneAuthority.CanConfirmPreview(", page)
        self.assertLess(page.index('AddBlockers(_blockers, "creation-skills-review-top-blockers")'),
                        page.index("        AddCatalog("))
        self.assertNotIn("if (_blockers.Count > 0) AddBlockers(_blockers);", page)
        # The page delegates blocker copy to the shared localization mapper.
        self.assertIn("blockers.Select(CreationAllocationStrings.SkillBlocker)", page)
        self.assertIn('Get("Skills.NativeLanguageRequired",',
                      (NATIVE / "CreationAllocationStrings.cs").read_text(encoding="utf-8"))

    def test_confirmation_reprojects_then_validates_receipt_before_activation(self) -> None:
        coordinator = (NATIVE / "RunnerSessionCoordinator.CreationSkills.cs").read_text(
            encoding="utf-8"
        )
        confirmation = coordinator[
            coordinator.index("private async Task<CreationSkillsPhoneConfirmResult> ConfirmIssuedSkillsAsync(") :
        ]

        preview_index = confirmation.index("service.Preview(owner,")
        equality_index = confirmation.index("CreationSkillsPhoneAuthority.CanonicallyEquals(")
        confirm_index = confirmation.index("service.Confirm(owner,")
        direct_load_index = confirmation.index(
            "service.Load(owner, new(receipt.WorkspaceId))"
        )
        receipt_index = confirmation.index(
            "CreationSkillsPhoneAuthority.ReceiptMatchesBeforeActivation("
        )
        presenter_load_index = confirmation.index("bound.LoadAsync(owner, receipt.WorkspaceId")
        shell_index = confirmation.index("SyncShellAsync(ct)")

        self.assertLess(preview_index, equality_index)
        self.assertLess(equality_index, confirm_index)
        self.assertLess(confirm_index, direct_load_index)
        self.assertLess(direct_load_index, receipt_index)
        self.assertLess(receipt_index, presenter_load_index)
        self.assertLess(presenter_load_index, shell_index)
        self.assertIn("CharacterCreationSkillsBlockers.PostCommitRefreshRequired", confirmation)
        self.assertIn("issued.ConfirmationStarted = true", confirmation)
        self.assertIn("IsCreationSkillsPreviewCurrent(preview)", confirmation)
        self.assertIn("IsNativePersistenceOwnerCurrent(owner)", confirmation)
        self.assertNotIn("_creationSkillsService", coordinator)

    def test_dashboard_uses_core_ledgers_and_never_post_create_editor(self) -> None:
        dashboard = (NATIVE / "BuildPage.cs").read_text(encoding="utf-8")
        for marker in (
            "Coordinator.LoadCreationSkills",
            "HasAuthoritativeSkills(skills)",
            "CreationSkillsPhoneAuthority.IsReady(state, Coordinator.State)",
            "OpenCreationSkillsAsync",
            "SkillsStageDetail(",
            "skillState.ActiveSkillPointBudget",
            "skillState.SkillGroupPointBudget",
            "skillState.KnowledgeSkillPointBudget",
        ):
            self.assertIn(marker, dashboard)
        self.assertNotIn("SkillEditRequest", dashboard)


if __name__ == "__main__":
    unittest.main()
