from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
MODEL = ROOT / "src/Chummer.Android/Native/Sr5CareerWizardModel.cs"
HUB = ROOT / "src/Chummer.Android/Native/Sr5CareerWizardPage.cs"
PHONE_MODEL = ROOT / "src/Chummer.Android/Native/Sr5CareerWizardPhoneModel.cs"
PHONE_AUTHORITY = ROOT / "src/Chummer.Android/Native/RunnerSessionSr5CareerWizardPhoneAuthority.cs"
COORDINATOR = ROOT / "src/Chummer.Android/Native/RunnerSessionCoordinator.cs"
ACTIVE_SKILL = ROOT / "src/Chummer.Android/Native/Sr5CareerActiveSkillWizardPage.cs"
ACTIVE_SKILL_COORDINATOR = ROOT / "src/Chummer.Android/Native/Sr5CareerActiveSkillCoordinator.cs"
CHECKPOINT_STORE = ROOT / "src/Chummer.Android/Native/Sr5CareerDraftCheckpointStore.cs"
MUTATION_OWNER_STORE = ROOT / "src/Chummer.Android/Native/Sr5CareerMutationOwnerStore.cs"
BUILD = ROOT / "src/Chummer.Android/Native/BuildPage.cs"
NATIVE_PAGE_BASE = ROOT / "src/Chummer.Android/Native/NativePageBase.cs"
PHYSICAL_ACTIVE_SKILL_DRIVER = (
    ROOT / "tests/run_api36_sr5_career_active_skill_wizard_e2e.py"
)


def test_sr5_career_hub_is_edition_gated_and_never_falls_through_to_generic_all_actions() -> None:
    model = MODEL.read_text(encoding="utf-8")
    hub = HUB.read_text(encoding="utf-8")
    phone_authority = PHONE_AUTHORITY.read_text(encoding="utf-8")
    coordinator = COORDINATOR.read_text(encoding="utf-8")

    assert 'public const string Edition = "SR5";' in model
    assert "IsSr5CareerRunner" in model
    assert "Profile?.Created == true" in hub
    assert "Rules?.GameEdition" in hub
    assert "CollectionItemEditorPage" not in hub
    assert "ApplyCollection" not in hub
    assert "Sr5CareerWizardDesktopSession" in hub
    assert "navigation only" in hub
    # The hub now admits navigation lazily; each selected typed flow checks its
    # own availability. Both the menu and retained callbacks must use the same
    # owner/runner/edition guard, defined in the linked coordinator partial.
    assert hub.index("Profile?.Created == true") < hub.index(
        "foreach (var family in Sr5CareerWizardPhoneCatalog.Families)")
    assert "Coordinator.IsSr5CareerWizardNavigationCurrent(entry)" in hub
    navigation_guard = phone_authority.split(
        "internal bool IsSr5CareerWizardNavigationCurrent(CareerSocialEntry entry)", 1
    )[1].split("internal Task<T> ObserveSr5CareerWizardDisplayAsync<T>", 1)[0]
    for requirement in (
        "!_disposed && entry.Owner.IsValid && current.OwnerId != Guid.Empty",
        "State.WorkspaceId is { } workspace && workspace == current.WorkspaceId",
        "current.ActivationGeneration > 0 && current.Created && !current.IsBusy",
        "&& Sr5CareerWizardCatalog.IsSr5CareerRunner(true, current.GameEdition)",
        "&& current.SameSelection(entry.Runner)",
        "&& current.ContentRevision == entry.Runner.ContentRevision",
        "&& current.SavedRevision == entry.Runner.SavedRevision",
        "State.ConflictState is null && IsCareerNavigationOwnerCurrent(entry.Owner)",
        "&& _shellPresenter.State.OwnerContext == entry.Owner",
    ):
        assert requirement in navigation_guard
    owner_guard = coordinator.split(
        "internal bool IsCareerNavigationOwnerCurrent(OwnerContextStamp? expectedOwner)", 1
    )[1].split("private CareerQualityInteractionPresenter?", 1)[0]
    assert "State.DisplayOwnerContext == expectedOwner" in owner_guard
    assert "&& State.Session.OwnerContext == expectedOwner" in owner_guard
    assert "&& IsNativePersistenceOwnerCurrent(expectedOwner)" in owner_guard


def test_phone_action_family_chooser_is_exactly_bound_and_dispatches_only_typed_actions() -> None:
    hub = HUB.read_text(encoding="utf-8")
    phone_model = PHONE_MODEL.read_text(encoding="utf-8")
    phone_authority = PHONE_AUTHORITY.read_text(encoding="utf-8")
    coordinator = COORDINATOR.read_text(encoding="utf-8")

    for binding in (
        "WorkspaceId",
        "WorkspaceRevision",
        "SavedRevision",
        "RulesetId",
        "RuntimeFingerprint",
        "SourceDigest",
        "ContentDigest",
    ):
        assert binding in phone_model
    for action in (
        "AdjustKarma",
        "AdjustNuyen",
        "EditKarmaExpense",
        "EditNuyenExpense",
        "AdvanceAttribute",
        "AdvanceActiveSkill",
        "AdvanceKnowledgeSkill",
        "AdvanceSkillGroup",
        "LearnSpecialization",
        "ChangeQuality",
        "ManageCalendarEntry",
    ):
        assert f"Sr5CareerWizardActionIds.{action}" in hub

    assert "Sr5CareerWizardProjector.Project(binding, authorities)" in phone_model
    assert "Sr5CareerWizardBlockers.AuthorityUnavailable" not in hub
    # The current chooser lists navigation routes, even before availability is
    # known. Its catalog is family-scoped and its callback rechecks admission.
    navigation = hub.split("private void RefreshNavigation()", 1)[1].split(
        "private async Task OpenActionAsync(", 1)[0]
    assert "Sr5CareerWizardPhoneCatalog.RequireFamily(_familyId)" in navigation
    assert "Sr5CareerWizardPhoneCatalog.Actions.Where(action => action.FamilyId == _familyId)" in navigation
    assert "Coordinator.IsSr5CareerWizardNavigationCurrent(entry)" in navigation
    assert "!_preparingAction && Current()" in navigation
    assert "OpenPreparedDestinationAsync(route.ActionId, entry, Current)" in navigation

    # The retained snapshot path still disables unavailable actions and refuses
    # stale owners, workspaces or revisions before writing its checkpoint.
    assert "() => action.CanOpen && CurrentActionPage()" in hub
    assert "enabled: action.CanOpen" in hub
    snapshot_guard = hub.split("private bool MatchesCurrentRunner(", 1)[1].split(
        "private async Task<Func<Page>?> PrepareActiveSkillWizardAsync", 1)[0]
    for requirement in (
        "IsOriginalRunnerCurrent()",
        "Coordinator.State.Profile?.Created == true",
        "Sr5CareerWizardCatalog.IsSr5CareerRunner(true, Coordinator.State.Rules?.GameEdition)",
        "string.Equals(binding.WorkspaceId, workspaceId.Value, StringComparison.Ordinal)",
        "binding.WorkspaceRevision == Coordinator.State.ContentRevision",
        "binding.SavedRevision == Coordinator.State.SavedRevision",
    ):
        assert requirement in snapshot_guard
    original_runner = hub.split("private bool IsOriginalRunnerCurrent()", 1)[1].split(
        "private async Task LoadCurrentActionsAsync", 1)[0]
    assert "Coordinator.IsCareerNavigationOwnerCurrent(_ownerContext)" in original_runner
    assert "string.Equals(Coordinator.State.WorkspaceId?.Value, _workspaceId, StringComparison.Ordinal)" in original_runner

    dispatch = hub.split("private async Task OpenPreparedDestinationAsync(", 1)[1].split(
        "private bool MatchesCurrentRunner(", 1)[0]
    assert "if (!currentPage()" in dispatch
    assert "Page? selfLoading = actionId switch" in dispatch
    assert "_ => null" in dispatch
    assert "authority.PrepareSelectedAsync(actionId, entry," in dispatch
    assert "prepareToken => PrepareDestinationAsync(actionId, prepareToken)" in dispatch
    assert "=> actionId switch" in dispatch
    assert '_ => throw new InvalidOperationException("Unknown SR5 Career destination.")' in dispatch

    selected_authority, legacy_authority = phone_authority.split(
        "public async Task<Sr5CareerWizardPhoneLoadResult> LoadAsync(", 1)
    assert "Sr5CareerWizardPhoneCatalog.RequireAction(actionId)" in selected_authority
    assert "_coordinator.IsSr5CareerWizardNavigationCurrent(entry)" in selected_authority
    assert selected_authority.count("CaptureSr5CareerWizardWorkspaceAuthorityAsync(token, entry.Owner)") == 2
    assert selected_authority.index("var first =") < selected_authority.index("await prepare(token)") < selected_authority.index("var final =")
    assert "final == first && first.Matches(_coordinator.State) && Current() ? prepared : null" in selected_authority
    assert legacy_authority.count("CaptureSr5CareerWizardWorkspaceAuthorityAsync") == 2
    assert "verified != first" in legacy_authority
    assert "RequireCurrent(first)" in legacy_authority
    assert "allowReadOnlyProductCapture: true" in coordinator
    assert "expectedPayloadSha256: null" in coordinator
    assert "_checkpointStore.TryWrite(_session)" in hub
    assert "_checkpointStore.Clear()" in hub
    reload = hub.split("private async Task LoadCurrentActionsAsync(", 1)[1].split(
        "protected override void Refresh()", 1)[0]
    assert "!IsOriginalRunnerCurrent() || !loaded.IsReady" in reload
    assert reload.index("!MatchesCurrentRunner(snapshot.Binding)") < reload.index(
        "current.Bind(snapshot);") < reload.index("_checkpointStore.Clear();") < reload.index(
        "_session = current;")


def test_active_skill_vertical_slice_has_review_apply_and_durable_receipt_boundaries() -> None:
    model = MODEL.read_text(encoding="utf-8")
    page = ACTIVE_SKILL.read_text(encoding="utf-8")

    assert "CharacterCareerActiveSkillAdvanceRules.TryPlanAdvance" in model
    assert "CareerActiveSkillAdvanceRequest" in model
    assert "ExpectedContentRevision" in model
    assert "SavedContentRevision" in model
    assert "Review advancement" in page
    assert "Confirm advancement" in page
    assert "Interlocked.CompareExchange" in page
    assert "Sr5CareerActiveSkillCoordinator" in page
    assert "fresh typed skill and expense reloads" in page
    assert "cannot be cleared or replayed" in page


def test_advancement_review_and_receipt_put_technical_details_after_primary_action() -> None:
    for name, route in (
        ("ActiveSkill", "active-skill"),
        ("Attribute", "attribute"),
        ("KnowledgeSkill", "knowledge-skill"),
        ("SkillGroup", "skill-group"),
    ):
        page = (ACTIVE_SKILL.parent / f"Sr5Career{name}WizardPage.cs").read_text(encoding="utf-8")
        review = page.split(f"public sealed class Sr5Career{name}ReviewPage", 1)[1]
        review, receipt = review.split(f"public sealed class Sr5Career{name}ReceiptPage", 1)
        assert review.index("body.Add(_apply);") < review.index(
            f'NativeTheme.TechnicalDetails(technical, "sr5-career-{route}-review-details")')
        # Follow the primary Continue button through its local or field name.
        assigned = receipt.split(' = NativeTheme.PrimaryButton(Text("Continue"));', 1)
        assert len(assigned) == 2, route
        next_button = assigned[0].split()[-1]
        assert assigned[1].index(f"body.Add({next_button});") < assigned[1].index(
            f'NativeTheme.TechnicalDetails(technical, "sr5-career-{route}-receipt-details")')
        # No GUID-bearing metric may be returned to the ordinary summary card.
        for line in (review + receipt).splitlines():
            if 'ToString("D")' in line and "NativeTheme.Metric" in line:
                assert "technical.Add(" in line

    # Specialization now uses three stable steps on one page. It has no
    # technical disclosure or GUID metrics; its review and receipt actions must
    # remain primary controls outside any optional disclosure.
    specialization = (ACTIVE_SKILL.parent / "Sr5CareerSpecializationWizardPage.cs").read_text(encoding="utf-8")
    layout = specialization.split("private Button Button(", 1)[0]
    assert '_confirm = Button(Text("Confirm and save")' in layout
    assert '_acknowledge = Button(Text("Done"), "sr5-career-specialization-receipt-acknowledge", AcknowledgeAsync,' in layout
    assert "_reviewStep.Add(_confirm);" in layout
    assert "_receiptStep.Add(_acknowledge);" in layout
    assert layout.index("body.Add(_review);") < layout.index("body.Add(_reviewStep);") < layout.index("body.Add(_receiptStep);")
    assert "NativeTheme.PrimaryButton(title)" in specialization
    assert "NativeTheme.TechnicalDetails" not in specialization
    assert "NativeTheme.Metric" not in specialization
    assert 'ToString("D")' not in specialization
    assert "_reviewStep.IsVisible = _confirm.IsVisible;" in specialization
    assert "_confirm.IsEnabled = choose && _preview is not null;" in specialization
    assert "_receiptStep.IsVisible = _acknowledge.IsVisible;" in specialization
    assert "_acknowledge.IsEnabled = current && _acknowledge.IsVisible;" in specialization


def test_compact_receipts_show_effective_ratings_not_only_paid_allocations() -> None:
    attribute = (ACTIVE_SKILL.parent / "Sr5CareerAttributeWizardPage.cs").read_text(encoding="utf-8")
    knowledge = (ACTIVE_SKILL.parent / "Sr5CareerKnowledgeSkillWizardPage.cs").read_text(encoding="utf-8")
    assert 'details.Add(NativeTheme.Metric(Text("Value"), $"{checkpoint.Draft.Quote.EffectiveValue} → {checkpoint.Draft.Quote.TargetValue}"))' in attribute
    assert 'details.Add(NativeTheme.Metric(Text("Rating"), $"{checkpoint.Draft.Quote.TotalBaseRating} → {checkpoint.Draft.Quote.TotalBaseRating + 1}"))' in knowledge
    assert "receipt.BurnedEdgePointsBefore != receipt.BurnedEdgePointsAfter" in attribute


def test_shared_action_boundary_has_route_idempotency_and_fail_closed_crash_recovery() -> None:
    model = MODEL.read_text(encoding="utf-8")
    page = ACTIVE_SKILL.read_text(encoding="utf-8")
    coordinator = ACTIVE_SKILL_COORDINATOR.read_text(encoding="utf-8")
    store = CHECKPOINT_STORE.read_text(encoding="utf-8")
    owner_store = MUTATION_OWNER_STORE.read_text(encoding="utf-8")

    for contract in (
        "Sr5CareerCostQuote",
        "Sr5CareerActionPlan",
        "Sr5CareerApplyResult",
        "IdempotencyKey",
        "Sr5CareerWizardRoutes",
    ):
        assert contract in model
    assert "Sr5CareerCheckpointPhase.Applying" in page
    assert "ResolveCheckpointAsync" in page
    assert "do not retry" in model.lower()
    owner = store.split("class PreferencesSr5CareerCheckpointOwnerAuthority", 1)[1].split(
        "class PreferencesSr5CareerCheckpointBackend", 1)[0]
    assert "Preferences.Default" not in owner
    assert owner.index("Sr5DurablePreferences.Set(OwnerStorageKey, candidatePayload)") < owner.index(
        "readBack = Sr5DurablePreferences.Get(OwnerStorageKey, string.Empty)") < owner.index(
        "string.Equals(readBack, candidatePayload, StringComparison.Ordinal)") < owner.index(
        "CurrentOwnerId = candidate;")
    assert "if (!editor.Commit())" in owner_store
    assert "JsonSerializer.Serialize" in store
    assert "TryBeginApply" in store
    assert "TryRecordAuthoritativeResolution" in store
    assert "Sr5CareerRecoveryProof.Verifies" in store
    assert "ReceiptMatchesCheckpoint" in store
    assert "TryWriteAndReadBackLocked" in store
    assert "AcquireDurableApplyingLeaseAsync" in store
    assert "_mutationOwners.AcquireExecutionLeaseAsync" in store
    assert "_mutationOwners.TryBegin" in store
    assert "_mutationOwners.TryComplete" in store
    assert "ProcessGate.Wait(0)" in owner_store
    assert "ProcessGate.WaitAsync(cancellationToken)" in owner_store
    assert "OwnerId" in store
    assert "ExpenseMatches" in coordinator
    assert "loadedSkill.Identity.SourceSkillId" in coordinator
    assert "loadedExpense.ExpenseDateLocal" in coordinator
    assert "loadedExpense.RawKarmaUndoType" in coordinator
    for exact_field in (
        "ExpenseTypeElementPresent",
        "RawExpenseType",
        "RefundElementPresent",
        "Refund",
        "ForceCareerVisibleElementPresent",
        "ForceCareerVisible",
        "NuyenUndoTypeElementPresent",
        "RawNuyenUndoType",
        "UndoObjectIdElementPresent",
        "RawUndoObjectId",
        "UndoQuantityElementPresent",
        "UndoQuantity",
        "UndoExtraElementPresent",
        "RawUndoExtra",
    ):
        assert exact_field in coordinator


def test_globally_loaded_reviewed_checkpoint_is_authenticated_before_ui_or_delete() -> None:
    model = MODEL.read_text(encoding="utf-8")
    page = ACTIVE_SKILL.read_text(encoding="utf-8")
    store = CHECKPOINT_STORE.read_text(encoding="utf-8")

    assert "PreferencesSr5CareerCheckpointOwnerAuthority" in page
    assert "_reviewedAuthority.CurrentOwnerId" in page
    assert "TryAuthenticateReviewedCheckpoint(checkpoint, draft" in page
    assert "checkpoint.MatchesReviewedDraft(draft)" in page
    assert "currentAccess.Owns(checkpoint)" in page
    assert "TryDeleteReviewed" in page
    assert "TryDeleteApplied" in page
    assert "Sr5CareerReviewedCheckpointAccess" in model
    for binding in (
        "CharacterCreated",
        "GameEdition",
        "OwnerId",
        "WorkspaceId",
        "ExpectedContentRevision",
        "ActionId",
        "IdempotencyKey",
        "SchemaVersion",
        "RouteId",
    ):
        assert binding in model
    assert "_reviewedAuthority.Owns(current)" in store
    assert "_reviewedAuthority.OwnsCurrentRunner(current)" in store
    assert "MatchesActionDraft" in model
    assert "OwnsCurrentRunner" in page
    assert 'StorageKey = "sr5.career.active-skill.draft.v1"' in store


def test_active_skill_deep_return_reloads_durable_recovery_before_routing() -> None:
    page = ACTIVE_SKILL.read_text(encoding="utf-8")
    native_page_base = NATIVE_PAGE_BASE.read_text(encoding="utf-8")
    appearing = page.split(
        "protected override async Task PrepareForAppearanceRefreshAsync(",
        maxsplit=1,
    )[1]
    appearing = appearing.split("protected override void Refresh()", maxsplit=1)[0]

    base_appearing = native_page_base.split(
        "protected override async void OnAppearing()",
        maxsplit=1,
    )[1]
    base_appearing = base_appearing.split(
        "protected override void OnDisappearing()",
        maxsplit=1,
    )[0]
    assert "=> Coordinator.InitializeAsync();" in native_page_base
    assert "await InitializeForAppearanceAsync(appearanceToken);" in base_appearing
    assert "await PrepareForAppearanceRefreshAsync(appearanceToken);" in base_appearing
    assert base_appearing.index("await InitializeForAppearanceAsync(appearanceToken);") < base_appearing.index(
        "await PrepareForAppearanceRefreshAsync(appearanceToken);"
    )
    assert "await LoadRecoveryCheckpointAsync(cancellationToken);" in appearing
    assert "RefreshEnabledState();" in appearing
    assert appearing.index("await LoadRecoveryCheckpointAsync(cancellationToken);") < appearing.index(
        "RefreshEnabledState();"
    )
    assert appearing.index("RefreshEnabledState();") < appearing.index(
        "_checkpoint?.Phase"
    )

    refresh = page.split("private void RefreshEnabledState()", maxsplit=1)[1]
    refresh = refresh.split("private async Task OpenReviewAsync()", maxsplit=1)[0]
    assert "_resolve.IsVisible = canCheck;" in refresh
    assert "_resolve.IsEnabled = canCheck;" in refresh
    check = refresh.split("bool canCheck =", 1)[1].split(";", 1)[0]
    assert "Phase: Sr5CareerCheckpointPhase.Applying or Sr5CareerCheckpointPhase.Applied" in check
    assert "&& sr5 && Coordinator.State.WorkspaceId?.Value == prior.WorkspaceId" in check
    assert "&& (_reviewedAuthority.OwnsCurrentRunner(prior) || CanInspectLaterSave(prior))" in check
    later = page.split("private bool CanInspectLaterSave(", 1)[1].split(";", 1)[0]
    assert "live.MatchesAccount(checkpoint) && live.CurrentOwnerId == checkpoint.OwnerId" in later
    assert "Coordinator.State.ContentRevision > checkpoint.ExpectedContentRevision + 1" in later


def test_creation_budget_ribbon_uses_typed_skill_budget_ids() -> None:
    build = BUILD.read_text(encoding="utf-8")
    for budget_id in (
        "CharacterCreationBudgetIds.ActiveSkills",
        "CharacterCreationBudgetIds.SkillGroups",
        "CharacterCreationBudgetIds.KnowledgeSkills",
    ):
        assert budget_id in build
    for literal in ('"active-skills" =>', '"skill-groups" =>', '"knowledge-skills" =>'):
        assert literal not in build


def test_authority_harness_explicitly_compiles_real_sources_and_projection_tests() -> None:
    harness = (
        ROOT / "tests/Chummer.Android.Sr5CareerAuthority.Tests/Chummer.Android.Sr5CareerAuthority.Tests.csproj"
    ).read_text(encoding="utf-8")

    assert "AUTHORITY_LIGHTWEIGHT" in harness
    for real_source in (
        "Sr5CareerActiveSkillCoordinator.cs",
        "Sr5CareerActiveSkillWizardPage.cs",
        "Sr5CareerDraftCheckpointStore.cs",
        "Sr5CareerWizardModel.cs",
        "CareerKarmaExpenseEditRequest.cs",
    ):
        assert real_source in harness


def test_created_sr5_build_route_is_user_visible_and_action_boundary_is_rechecked() -> None:
    build = BUILD.read_text(encoding="utf-8")
    coordinator = ACTIVE_SKILL_COORDINATOR.read_text(encoding="utf-8")
    page = ACTIVE_SKILL.read_text(encoding="utf-8")

    assert "AddSr5CareerWizardRoute" in build
    assert '"build-sr5-career-wizard"' in build
    assert "Sr5CareerWizardCatalog.IsSr5CareerRunner" in build
    assert "Sr5CareerRunnerGuard.RequireCreated" in coordinator
    assert "Sr5CareerRunnerGuard.RequireCreated" in page
    assert "RequireCreatedSr5" not in coordinator
    assert "RequireCreatedSr5" not in page


def test_created_sr5_initial_phone_sheet_is_wizard_only() -> None:
    build = BUILD.read_text(encoding="utf-8")
    career_branch = build.split("if (isSr5CareerRunner)", maxsplit=1)[1]
    career_branch = career_branch.split("AddSummary();", maxsplit=2)

    assert "AddSr5CareerWizardRoute();" in career_branch[0]
    refresh = build.split("protected override void Refresh()", maxsplit=1)[1]
    # Feedback now precedes every profile branch so it stays on screen.
    assert refresh.index("AddFeedback();") < refresh.index("if (Coordinator.State.Profile is null)")
    assert "return;" in career_branch[1]
    assert "AddDossier();" not in career_branch[0] + career_branch[1]
    assert "AddBuildAreas();" not in career_branch[0] + career_branch[1]
    fallback = career_branch[2].split("private void AddRouteMarker", maxsplit=1)[0]
    assert 'unavailable.AutomationId = "build-career-wizard-unavailable";' in fallback
    assert 'PhoneStrings.Get("RunnerCareerUnavailable"' in fallback
    assert "Career editing on this phone is available for SR5 runners only." in fallback
    assert "AddDossier();" not in fallback
    assert "AddBuildAreas();" not in fallback


def test_staged_active_skill_has_a_dedicated_physical_arm64_api36_proof_boundary() -> None:
    driver = PHYSICAL_ACTIVE_SKILL_DRIVER.read_text(encoding="utf-8")

    assert 'abi != "arm64-v8a"' in driver
    assert 'api != "36"' in driver
    assert 'device.serial.startswith("emulator-")' in driver
    assert '"classification": "non-emulator-arm64-api36"' in driver
    assert "non-cryptographic getprop and adb serial observations" in driver
    for route in (
        "build-sr5-career-wizard",
        "sr5-career/advancement",
        "sr5-career/advancement/active-skill/choose",
        "sr5-career/advancement/active-skill/review",
        "sr5-career/advancement/active-skill/receipt",
    ):
        assert route in driver
    assert "reviewedCheckpointSha256" in driver
    assert "appliedCheckpointSha256" in driver
    assert "expected_idempotency_key" in driver
    assert "require_same_action(reviewed.payload, applied.payload)" in driver
    assert "--build-provenance-manifest" in driver
    assert "load_and_verify_manifest" in driver
    assert 'repositories["android"]["commit"]' in driver
    assert 'artifact["sha256"]' in driver
    assert "allow-destructive-disposable-device" in driver
    assert '"status": "device-pass-source-bound"' in driver
    assert '"releaseEvidenceStatus": "source-and-apk-bound-local-build-not-release-attested"' in driver
    assert 'context["buildProvenance"] = build_provenance' in driver
    assert '"buildProvenance": context["buildProvenance"]' in driver
    assert "locate_explicit_receipt" in driver
    assert "reject_symlink_components" in driver
    assert "safe_fixture_basename" in driver
    assert "outside every source worktree" in driver
    assert "validate_output_layout" in driver
    assert "separate non-overlapping" in driver
    assert "label_bound_value" in driver
    assert "write_receipt_atomically" in driver
    assert driver.count("shared.force_stop_and_launch_new_process") == 3
