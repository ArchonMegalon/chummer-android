from pathlib import Path
import re
import xml.etree.ElementTree as ET


ROOT = Path(__file__).resolve().parents[1]
NATIVE = ROOT / "src" / "Chummer.Android" / "Native"


def read(name: str) -> str:
    return (NATIVE / name).read_text(encoding="utf-8")


def test_phone_surface_has_every_governed_stage_and_two_entry_points() -> None:
    model = read("Sr5CareerWizardModel.cs")
    page = read("Sr5AfterRunSettlementWizardPage.cs")
    career = read("Sr5CareerWizardPage.cs")
    table = read("PhoneShellPages.cs")
    for route in (
        "AfterRunChoose",
        "AfterRunRewards",
        "AfterRunConsequences",
        "AfterRunContacts",
        "AfterRunGmReview",
        "AfterRunOwnerReview",
        "AfterRunReview",
        "AfterRunReceipt",
    ):
        assert f"public const string {route}" in model
        assert f"Sr5CareerWizardRoutes.{route}" in page
    assert "OpenAfterRunSettlementAsync" in career
    assert "RunnerSessionSr5AfterRunSettlementPresenter" in career
    assert 'automationId: "sr5-career-action-after-run"' in career
    assert 'automationId: "sr5-career-action-after-run-governed"' in career
    # The ordinary row relies on the default. The recorded proposal row must opt in.
    assert "OpenAfterRunSettlementAsync(Func<bool> current, bool requestGovernedProposal = false)" in career
    for route, arguments in (
        ("after-run", "Current"),
        ("after-run-governed", "Current, requestGovernedProposal: true"),
    ):
        row = career.split(f'automationId: "sr5-career-action-{route}"', 1)[0].rsplit(
            "NativeTheme.NavigationRow(", 1
        )[-1]
        assert f"!_preparingAfterRun && Current() ? RunAsync(() => OpenAfterRunSettlementAsync({arguments}))" in row
        assert "enabled: canOpenAfterRun && !_preparingAfterRun" in row
    assert "authority.PrepareAsync(token)" in career
    assert "CreateEntryDestinationAsync(Coordinator, editor, token," in career
    assert "requestGovernedProposal: requestGovernedProposal" in career
    assert 'blocker.AutomationId = "sr5-career-after-run-unavailable"' in career
    assert "Sr5AfterRunSettlementEntryGuard.TryValidate" in career
    assert 'automationId: "phone-table-after-run"' in table
    assert "Sr5AfterRunSettlementWizardPage" in table
    for surface in (career, table, read("BuildPage.cs")):
        assert "CreateEntryDestinationAsync(Coordinator, editor" in surface
        assert "destination = await Sr5AfterRunSettlementWizardPage" in surface
        assert "await Navigation.PushAsync(destination)" in surface
        assert "editor.Status == Sr5AfterRunCatalogStatus.Missing" not in surface
    assert "TryReadOwnedRecovery" in page
    assert "GenericQuickEdit" not in career + table


def test_build_and_table_preparation_keeps_feedback_local_and_passes_lifetime() -> None:
    table = read("PhoneShellPages.cs")
    feedback = table.split("internal sealed class Sr5AfterRunEntryFeedback", 1)[1].split(
        "public sealed class PhoneTablePage", 1
    )[0]
    assert 'WizardStrings.Get("Career.PreparingAction"' in feedback
    assert "IsPreparing ? Task.CompletedTask : selected()" in feedback
    assert "enabled: false, automationId: automationId" in feedback
    assert 'IsRunning = true, AutomationId = _automationId + "-loading"' in feedback
    assert 'progress.AutomationId = _automationId + "-progress"' in feedback
    for surface, lifetime, entry_id in (
        (read("BuildPage.cs"), "_creationDashboardRouteReadyLifetime", "build-career-after-run-settlement"),
        (table, "_reloadLifetime", "phone-table-after-run"),
    ):
        entry = surface.split("var afterRunRunner =", 1)[1].split(f'automationId: "{entry_id}"', 1)[0]
        assert f"CancellationToken afterRunCancellation = {lifetime}?.Token" in entry
        assert "!afterRunCancellation.IsCancellationRequested" in entry
        assert "IsCurrentAppearanceGeneration(appearance)" in entry
        assert "Coordinator.IsCreationFinalizationDisplayCurrent(original)" in entry
        assert "SameSelection(afterRunRunner)" in entry
        assert "Navigation.ModalStack.Count == 0" in entry
        assert "ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)" in entry
        assert "new Sr5AfterRunEntryFeedback(" in entry
        assert "RunWithConditionalRefreshAsync(async () =>" in entry
        assert entry.index("afterRun.SetPreparing(true)") < entry.index("await Task.Yield()") < entry.index("authority.PrepareAsync(afterRunCancellation)")
        assert "CreateEntryDestinationAsync(Coordinator, editor, afterRunCancellation)" in entry
        assert "catch (Exception) when (!AfterRunEntryCurrent())" in entry
        assert "throw new OperationCanceledException(afterRunCancellation)" in entry
        assert "afterRun.SetPreparing(false)" in entry.split("finally", 1)[1]
        assert "Refresh();" not in entry
        assert "return AfterRunEntryCurrent();" not in entry


def test_catalog_departure_detaches_only_read_waits_and_observes_abandoned_faults() -> None:
    runner = read("RunnerSessionCoordinator.cs")
    prepare = runner.split("public async Task<Sr5AfterRunSettlementEditorState> PrepareAfterRunSettlementAsync(", 1)[1].split(
        "public bool SupportsManualAfterRunProposalEntry", 1
    )[0]
    projection, wait = prepare.split("private static async Task<T> ReadAfterRunCatalogAsync<T>", 1)
    assert projection.count("await ReadAfterRunCatalogAsync(") == 2
    assert "() => catalog.Load(workspaceId)" in projection
    assert "() => service.Quote(" in projection
    assert "Task<T> pending = Task.Run(read, cancellationToken)" in wait
    assert "await pending.WaitAsync(cancellationToken).ConfigureAwait(false)" in wait
    assert wait.index("cancellationToken.ThrowIfCancellationRequested()") < wait.index("Task.Run(")
    assert wait.index("await pending.WaitAsync(") < wait.rindex("cancellationToken.ThrowIfCancellationRequested()")
    assert "catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)" in wait
    assert "pending.ContinueWith(static failed => { _ = failed.Exception; }" in wait
    assert "CancellationToken.None" in wait
    assert "TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously" in wait
    assert "TaskScheduler.Default" in wait
    # Publish and settlement retain their admission/serialization and full awaits.
    mutations = runner.split("public bool SupportsManualAfterRunProposalEntry", 1)[1]
    assert "ReadAfterRunCatalogAsync(" not in mutations
    assert "Sr5AfterRunManualProposalPublishResult result = await Task.Run(" in mutations
    assert "CharacterAfterRunSettlementResult result = await Task.Run(" in mutations


def test_actual_hubs_reenter_before_releasing_the_old_runner_catalog() -> None:
    harness = (ROOT / "tests/Chummer.Android.Native.InteractionTests/AfterRunPageInteractionTests.cs").read_text(encoding="utf-8")
    cases = harness.split("private static async Task NativeSettlementEntriesKeepOriginalAppearanceAsync()", 1)[1].split(
        "private static async Task NativeSettlementEntryCaseAsync(", 1
    )[0]
    assert 'foreach (string route in new[] { "build", "table", "career", "governed" })' in cases
    assert "foreach (bool lateFault in new[] { false, true })" in cases
    assert "await NativeSettlementEntryReentersWhileOldCatalogBlockedAsync(ui, route, lateFault)" in cases
    reentry = harness.split("private static async Task NativeSettlementEntryReentersWhileOldCatalogBlockedAsync(", 1)[1].split(
        "private static async Task PrepareSettlementEntryAppearanceAsync(", 1
    )[0]
    assert "DepartSettlementEntry(page)" in reentry
    assert "Program.NewCreationOverview(runnerB," in reentry
    assert "AdmitSettlementEntryAppearance(page)" in reentry
    assert "((IButtonController)replacement).SendClicked()" in reentry
    assert reentry.index("await reopen.WaitAsync(") < reentry.index("releaseOld.Set()")
    assert "!oldExited.Task.IsCompleted && oldReads == 1 && newReads == 1" in reentry
    assert "pendingRows.SequenceEqual(" in reentry
    assert "fixture.RewardBackend.Writes == 0" in reentry


def test_rewards_are_attested_context_not_a_second_character_mutation() -> None:
    model = read("Sr5AfterRunWizardModel.cs")
    page = read("Sr5AfterRunSettlementWizardPage.cs")
    runner = read("RunnerSessionCoordinator.cs")
    assert "Sr5AfterRunRewardContext" in model
    assert "RewardReceiptDigest" in model
    assert "ContextDigest" in model
    assert "does not award Karma or Nuyen" in model
    assert "does not duplicate the reward ledger" in page
    assert "manual Karma/Nuyen/reputation" in runner
    command = model.split(
        "public CharacterAfterRunSettlementCommand ToCommand()", 1
    )[1].split("public bool IsExact()", 1)[0]
    assert "KarmaAward" not in command
    assert "NuyenAward" not in command
    assert "RewardReceiptDigest" not in command
    assert "GenericQuickEdit" not in model + page
    assert "QuickEdit" not in model + page


def test_core_quote_plan_command_and_all_authority_digests_are_bound() -> None:
    model = read("Sr5AfterRunWizardModel.cs")
    coordinator = read("Sr5AfterRunSettlementCoordinator.cs")
    shared = read("Sr5CareerWizardModel.cs")
    for marker in (
        "CharacterAfterRunSettlementIdentity",
        "CharacterAfterRunSettlementQuoteBinding",
        "CharacterAfterRunSettlementPlan",
        "CharacterAfterRunSettlementCommand ToCommand",
        "CharacterAfterRunSettlementServiceSchemas.CommandV1",
        "ExpectedSourceDigest",
        "ExpectedCustomDataDigest",
        "ExpectedGmPolicyDigest",
        "ExpectedRuntimeDigest",
        "ExpectedLogicalDigest",
        "ExpectedBindingDigest",
        "GmReviewDigest",
        "OwnerReviewDigest",
        "CharacterAfterRunSettlementRules.TryCreatePlan",
    ):
        assert marker in model + coordinator
    assert "FromAfterRunSettlement" in shared
    assert "Sr5CareerActionKind.AfterRunSettlement" in shared
    assert "rewardContextDigest" in shared


def test_both_external_reviews_must_exist_and_be_explicitly_seen() -> None:
    model = read("Sr5AfterRunWizardModel.cs")
    page = read("Sr5AfterRunSettlementWizardPage.cs")
    for marker in (
        "GmApproved",
        "OwnerApproved",
        "GmApprovalReviewed",
        "OwnerApprovalReviewed",
        "GameMasterReview",
        "OwnerReview",
        "Android cannot create or infer it",
    ):
        assert marker in model + page
    assert "Guid.NewGuid()" in page
    assert "ExplicitlyConfirmed: true" in model


def test_manual_phone_intake_covers_typed_result_policy_contacts_and_approvals() -> None:
    page = read("Sr5AfterRunManualProposalPage.cs")
    assert "AfterRunEnter" in read("Sr5CareerWizardModel.cs")
    for field in ("receipt", "current-heat", "street-cred-delta", "notoriety-delta",
                  "public-awareness-delta", "contact-add", "gm-approved", "owner-approved"):
        assert f'"sr5-after-run-entry-{field}"' in page

    submission = page.split("private bool TryCreateSubmission(", 1)[1].split("protected override", 1)[0]
    for field in ("reward.Command.KarmaAmount", "reward.Command.NuyenAmount", "reward.ReceiptDigest",
                  "RecordedRewardId = reward.RewardId", "ExpectedOwner = _draft.Snapshot.GuidedFacts!.Owner",
                  "TryReadPolicy(", "_contacts.ToArray()", "!_gmApproved.IsChecked", "!_ownerApproved.IsChecked"):
        assert field in submission
    assert "Guid.NewGuid()" not in submission
    assert "_draft.Freeze(submission)" in page
    assert "PublishGuidedAfterRunAsync(_selection, _draft.Dispatched!, observeOnly, token)" in page
    assert "GenericQuickEdit" not in page


def test_android_host_source_is_workspace_bound_durable_and_fail_closed() -> None:
    source = read("Sr5AfterRunManualProposalSource.cs")
    snapshot = read("AndroidAfterRunWorkspaceSnapshotSource.cs")
    runner = read("RunnerSessionCoordinator.cs")
    for marker in (
        "ICharacterAfterRunSettlementProposalProjectionSource",
        "IAndroidAfterRunProposalCatalog",
        "ISr5AfterRunManualProposalAuthority",
        "CharacterProjectionDigest",
        "ComputeProposalDigest",
        "ComputeLedgerDigest",
        "FileOptions.WriteThrough",
        "write/read-back verification",
        "CharacterAfterRunSettlementRules.TryCreateQuote",
        "quote.CanSettle",
        "CharacterAfterRunSettlementProposalProjectionOutcome.Conflict",
        "Sr5AfterRunCatalogStatus.Corrupt",
    ):
        assert marker in source + runner
    assert "IWorkspaceStore" in snapshot
    assert "SavedRevision != saved.ContentRevision" in snapshot
    assert "SHA256.HashData" in snapshot
    assert "ReplaceWorkspaceDocument" not in snapshot


def test_runtime_composes_one_shared_host_instance_before_core_runtime() -> None:
    composition = (ROOT / "src" / "Chummer.Android" / "MauiProgram.cs").read_text(
        encoding="utf-8"
    )
    source_registration = composition.index(
        "ICharacterAfterRunSettlementProposalProjectionSource"
    )
    runtime_registration = composition.index("AddChummerLocalRuntimeClient(")
    assert source_registration < runtime_registration
    assert composition.count("GetRequiredService<Sr5AfterRunManualProposalSource>()") == 3
    assert "FileSr5AfterRunManualProposalBackend(statePath)" in composition


def test_shared_owner_cas_receipt_and_unknown_recovery_fail_closed() -> None:
    store = read("Sr5AfterRunSettlementCheckpointStore.cs")
    coordinator = read("Sr5AfterRunSettlementCoordinator.cs")
    owner = read("Sr5CareerMutationOwnerStore.cs")
    for marker in (
        "Sr5CareerMutationOwnerStore",
        "TryBeginApply",
        "AcquireDurableApplyingLeaseAsync",
        "TryRecordAuthoritativeResolution",
        "replay-blocking",
        "write/read-back",
        "Sr5AfterRunSettlementRecoveryProof.Verifies",
        "OutcomeUnknown must remain Applying",
    ):
        assert marker in store
    assert "Sr5CareerMutationDomains.AfterRunSettlement" in store
    assert 'AfterRunSettlement = "after-run-settlement"' in owner
    assert "CharacterAfterRunSettlementServiceIntegrity.TryComputeResultDigest" in coordinator
    assert "ReceiptMatchesDraft" in coordinator
    assert "Do not replay, clear, or claim success" in coordinator


def test_entry_routing_prefers_owned_recovery_and_uses_local_rewards_not_manual_ids() -> None:
    page = read("Sr5AfterRunSettlementWizardPage.cs")
    store = read("Sr5AfterRunSettlementCheckpointStore.cs")
    route = page.split("internal static async Task<Page> CreateEntryDestinationAsync", 1)[1]
    route = route.split("protected override void Refresh", 1)[0]
    owned = store.split("internal bool TryReadOwnedRecovery", 1)[1]
    owned = owned.split("public bool TryCreate", 1)[0]

    assert route.index("TryReadOwnedRecovery") < route.index(
        "Sr5AfterRunCatalogStatus.Missing"
    )
    assert route.index("RequireCurrentEntry();") < route.index("CreateDependencies")
    assert "current.WorkspaceId != editor.WorkspaceId" in route
    assert route.count("RequireCurrentEntry();") == 2
    assert "await coordinator.PrepareAfterRunRewardEntryAsync" in route
    assert "new Sr5AfterRunRewardWizardPage(coordinator, reward)" in route
    assert "current.ContentRevision != editor.WorkspaceRevision" in route
    assert "current.IsDirty || current.IsBusy" in route
    assert "string.IsNullOrWhiteSpace(recoveryBlocker)" in route
    assert "SupportsAfterRunRewardEntry" in route
    assert "Sr5AfterRunRewardWizardPage" in route
    manual = route.index("return new Sr5AfterRunManualProposalPage")
    assert route.index("bool requestGovernedProposal = false") < manual
    assert route.index("new Sr5AfterRunRewardWizardPage") < manual
    assert route.index("return new Sr5AfterRunSettlementReceiptPage") < manual
    assert "if (requestGovernedProposal && !ownsRecovery && recorded is null" in route
    assert "&& !ownsDiscardableReview && string.IsNullOrWhiteSpace(recoveryBlocker)" in route
    assert "&& coordinator.SupportsManualAfterRunProposalEntry" in route
    assert "Sr5AfterRunCatalogStatus.Missing && !requestGovernedProposal" in route
    assert "Sr5AfterRunSettlementWizardPage" in route
    assert "checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed" in owned
    assert "_authority.OwnsReviewed(checkpoint)" in owned
    assert "_authority.OwnsCurrentRunner(checkpoint)" in owned
    assert "replay-blocking" in owned


def test_historical_receipt_route_cannot_resume_or_replay_and_ack_requires_unowned_gate() -> None:
    page = read("Sr5AfterRunSettlementWizardPage.cs")
    store = read("Sr5AfterRunSettlementCheckpointStore.cs")
    history = store.split("internal bool TryReadOwnedRecordedReceipt", 1)[1].split("public bool TryCreate", 1)[0]
    assert "TryReadLocked" in history
    assert "TryReconcileResolvedOwner" not in history
    delete = store.split("private bool TryDelete(", 1)[1].split("private bool TryRequireCasLocked", 1)[0]
    assert delete.index("TryRunWhenUnowned") < delete.index("lock (Gate)")
    assert "OwnsRecordedReceipt" in delete
    assert "TryRequireCasLocked" in delete
    receipt = page.split("public sealed class Sr5AfterRunSettlementReceiptPage", 1)[1]
    for forbidden in ("SettleAsync", "ApplyAsync", "ResolveAsync", "RetryAsync", "SaveAsync"):
        assert forbidden not in receipt
    assert "IsRecordedReceiptForCurrentRunner" in receipt
    assert "Recorded revision: {0}. Current saved runner revision: {1}." in receipt


def test_default_runtime_composition_is_explicitly_unavailable() -> None:
    runner = read("RunnerSessionCoordinator.cs")
    assert "ICharacterAfterRunSettlementService? afterRunSettlementService = null" in runner
    assert "IAndroidAfterRunProposalCatalog? afterRunProposalCatalog = null" in runner
    assert "service is null || catalog is null" in runner
    assert "Sr5AfterRunSettlementEditorState.Unavailable" in runner
    assert "No fallback mutation is available" in runner
    assert "service.Settle(command)" in runner


def test_discard_is_separate_from_resume_and_captures_the_confirmed_checkpoint() -> None:
    page = read("Sr5AfterRunSettlementWizardPage.cs")
    store = read("Sr5AfterRunSettlementCheckpointStore.cs")
    action = page.split("private async Task AbandonAsync()", 1)[1].split("private static string CandidateLabel", 1)[0]
    assert "IsDiscardableReviewForCurrentRunner" in action
    assert action.index("var expected = Sr5AfterRunSettlementCheckpointCas.From(_checkpoint)") < action.index("await _confirmAbandon")
    assert action.index("appearance != Volatile.Read(ref _discardAppearanceGeneration)") < action.index("_store.TryDeleteReviewed")
    assert action.index("runner != Coordinator.CaptureAfterRunRewardBinding(expected.OwnerId)") < action.index("_store.TryDeleteReviewed")
    assert "DisplayAlertAsync(title, message, accept, cancel)" in page
    assert action.index("if (!confirmed)") < action.index("_store.TryDeleteReviewed")
    assert "TryDeleteReviewed(\n                expected," in action
    assert "Discard the saved review for {0} (runner revision {1})?" in action
    assert "TryReadOwnedDiscardableReview" in page
    assert "&& !ownsDiscardableReview" in page  # never a new-reward bypass
    assert "_resume.IsVisible = reviewed" in page
    assert "_abandon.IsVisible = discardable" in page
    discard = store.split("internal bool TryReadOwnedDiscardableReview", 1)[1].split("public bool TryCreate", 1)[0]
    assert "TryReadLocked" in discard
    assert "TryReconcileResolvedOwner" not in discard


def test_discard_copy_has_exact_supported_language_and_placeholder_parity() -> None:
    directory = ROOT / "src/Chummer.Android/Resources/Localization"
    catalogs = [
        {node.attrib["name"]: node.findtext("value") for node in ET.parse(directory / f"Sr5CareerFlowStrings{suffix}.resx").getroot().findall("data")}
        for suffix in ("", ".de", ".es")
    ]
    for key in (
        "This saved review no longer matches the current catalog or runner. You can discard it, but cannot resume or apply it.",
        "Discard the saved review for {0} (runner revision {1})? This removes only the local review, not runner data or proposal approvals.",
    ):
        placeholders = set(re.findall(r"\{\d+\}", catalogs[0][key]))
        for catalog in catalogs:
            assert catalog[key].strip()
            assert set(re.findall(r"\{\d+\}", catalog[key])) == placeholders


def test_physical_contract_and_driver_require_the_exact_governed_fixture_and_remain_non_release() -> None:
    model = read("Sr5AfterRunWizardModel.cs")
    driver = (ROOT / "tests" / "run_api36_sr5_after_run_settlement_e2e.py").read_text(
        encoding="utf-8"
    )
    for marker in (
        "FixtureSha256",
        "ApiLevel >= 36",
        "BeforeWorkspaceSha256",
        "AfterWorkspaceSha256",
        "CoreReceiptSha256",
        "ProcessIdBeforeRestart",
        "ProcessIdAfterRestart",
        "RequiredRoutes",
    ):
        assert marker in model
    assert "fixture_path != DEFAULT_FIXTURE.resolve()" in driver
    assert "load_fixture(fixture_path)" in driver
    assert '"fixtureSha256": fixture_path' in driver
    assert "load_and_verify_manifest" in driver
    assert '"releaseEvidenceStatus": "source-and-apk-bound-local-build-not-release-attested"' in driver
    assert '"status": "device-pass-source-bound"' in driver
    assert "sr5-after-run-settlement-e2e.json" in driver
    assert '"executionStatus": "pass"' in driver
    assert '"releaseEvidenceEligible": True' not in driver
    assert '"status": "release-pass"' not in driver
