import re
from pathlib import Path


REPO = Path(__file__).resolve().parents[1]


def test_phone_table_exposes_only_typed_contextual_mutations() -> None:
    source = (REPO / "src/Chummer.Android/Native/PhoneShellPages.cs").read_text(
        encoding="utf-8"
    )
    table = source.split("public sealed class PhoneTablePage", 1)[1].split(
        "public sealed class PhoneMorePage", 1
    )[0]

    assert 'automationId: "phone-table-downtime"' in table
    assert "new Sr5DowntimeCalendarWizardPage(Coordinator)" in table
    assert 'automationId: "phone-table-playtime"' in table
    assert "Sr5TableWizardLane.Playtime" in table
    assert "phone-table-playtime-unavailable" not in source

    # The chooser now names typed destinations instead of listing missing
    # capabilities in prose. An extra generic destination must still fail.
    assert 'automationId: "phone-table-before-run"' in table
    assert "Sr5TableWizardLane.BeforeRun" in table
    assert 'automationId: "phone-table-after-run"' in table
    assert re.search(
        r"destination\s*=\s*await\s+Sr5AfterRunSettlementWizardPage\s*"
        r"\.CreateEntryDestinationAsync\(Coordinator, editor, afterRunCancellation\)",
        table,
    )
    assert re.findall(r"Navigation\.PushAsync\(\s*(?:new\s+)?(\w+)", table) == [
        "Sr5TableWizardPage",
        "destination",
        "Sr5DowntimeCalendarWizardPage",
        "Sr5TableWizardPage",
    ]
    assert "Navigation.GoToAsync(" not in table
    for fallback in ("Coordinator.Apply", "Coordinator.Execute", "Coordinator.SaveAsync("):
        assert fallback not in table
    more = source.split("public sealed class PhoneMorePage", 1)[1]
    assert "showUnrestrictedActions: false" in more

    authority = table.split("bool hasExactSr5CareerAuthority =", 1)[1].split(
        "View beforeRun", 1
    )[0]
    for fence in (
        "Coordinator.State.Profile?.Created == true",
        "Sr5CareerWizardCatalog.IsSr5CareerRunner(",
        "Coordinator.State.Rules?.GameEdition",
        "Coordinator.State.WorkspaceId is not null",
        "Coordinator.State.ContentRevision > 0",
        "Coordinator.State.SavedRevision == Coordinator.State.ContentRevision",
        "!Coordinator.State.IsDirty",
        "Coordinator.State.Error is null",
    ):
        assert fence in authority
    for row in ("beforeRun", "afterRun", "downtime", "playtime"):
        assert f"{row}.IsEnabled = hasExactSr5CareerAuthority;" in table
    assert "if (!hasExactSr5CareerAuthority)" in table
    assert 'blocker.AutomationId = "phone-table-unavailable-authorities";' in table

    catalog = (REPO / "src/Chummer.Android/Native/Sr5CareerRunCapabilityCatalog.cs").read_text(
        encoding="utf-8"
    )
    page = (REPO / "src/Chummer.Android/Native/Sr5TableWizardPage.cs").read_text(
        encoding="utf-8"
    )
    for capability in (
        "before-run-commitments", "after-run-loot", "after-run-expenses", "after-run-log"
    ):
        assert f'Unavailable("{capability}",' in catalog
    unavailable = catalog.split("private static Sr5CareerRunCapability Unavailable(", 1)[1]
    assert "Sr5CareerRunCapabilityStatus.Unavailable" in unavailable
    assert "no typed Core/Presentation mutation authority in this build" in unavailable
    assert "AddCapabilityScope(technicalDetails, Sr5CareerRunCapabilityCatalog.BeforeRunWithGear(" in page
    capability_ui = page.split("private void AddCapabilityScope(", 1)[1].split("\n    private ", 1)[0]
    assert "foreach (Sr5CareerRunCapability capability in capabilities)" in capability_ui
    assert 'Sr5CareerRunCapabilityStatus.Unavailable => Text("unavailable")' in capability_ui
    assert "capability.Authority" in capability_ui
    assert 'row.AutomationId = "sr5-table-capability-" + capability.Id;' in capability_ui


def test_playtime_uses_one_restart_safe_typed_transaction_presenter() -> None:
    page = (REPO / "src/Chummer.Android/Native/Sr5TableWizardPage.cs").read_text(
        encoding="utf-8"
    )
    transaction = (
        REPO / "src/Chummer.Android/Native/Sr5TableWizardTypedTransaction.cs"
    ).read_text(encoding="utf-8")

    assert "Sr5TableWizardQuotePage" in page
    assert "Review exact diff" in page
    assert "TryBeginApplying(" in page
    assert "TryComplete(" in page
    assert "Acknowledge receipt" in page
    assert "ApplyCareerEdgeUseEditAsync(" in page
    assert "ApplyCareerWeaponFireAsync(" in page
    assert "RunWithConditionalRefreshAsync(() => QuoteAsync(action.Identity))" in page
    assert "private async Task<bool> QuoteAsync" in page
    assert "return false;" in page
    assert "RunWithConditionalRefreshAsync(OpenReviewAsync)" in page
    assert "private async Task<bool> OpenReviewAsync" in page
    assert "over the review page's `review-ready` authority" in page

    damage_page = (
        REPO / "src/Chummer.Android/Native/Sr5PlaytimeDamageWizardPage.cs"
    ).read_text(encoding="utf-8")
    damage_transaction = (
        REPO / "src/Chummer.Android/Native/Sr5PlaytimeDamageTransaction.cs"
    ).read_text(encoding="utf-8")
    assert 'automationId: $"sr5-table-playtime-damage-{token}"' in page
    assert "new Sr5PlaytimeDamageWizardPage(" in page
    assert "state.Snapshot.WorkspaceId" in page
    assert "Sr5PlaytimeDamageIntegrity.IsSupportedTrack(track.Track)" in page
    assert "!track.ActsAsAlternateTrack" in page
    assert "TryApplyAndSaveBoundConditionMonitorEditAsync(" in damage_page
    assert "await Coordinator.ApplyConditionMonitorEditAsync(" not in damage_page
    assert "Sr5CareerMutationDomains.PlaytimeDamage" in damage_transaction
    assert "observed.WorkspaceRevision != journal.Quote.Original.WorkspaceRevision + 1" in damage_transaction
    supported_tracks = damage_transaction.split("public static bool IsSupportedTrack(", 1)[1].split(
        "public static bool TryProject(", 1
    )[0]
    assert re.search(
        r"=> track is WorkspaceConditionMonitorTrack\.Physical\s+or WorkspaceConditionMonitorTrack\.Stun;",
        supported_tracks,
    )

    for phase in ("Reviewed", "Applying", "Applied"):
        assert phase in transaction
        assert phase in damage_transaction
    assert "ExpectedPostconditionDigest" in transaction
    assert "IdempotencyKey" in transaction
    assert "TryReturnToReview(" in transaction
    assert "TryClearApplied(" in transaction


def test_damage_confirmation_retains_review_owner_and_requires_explicit_save() -> None:
    page = (REPO / "src/Chummer.Android/Native/Sr5PlaytimeDamageWizardPage.cs").read_text(
        encoding="utf-8"
    )
    coordinator = (REPO / "src/Chummer.Android/Native/RunnerSessionCoordinator.cs").read_text(
        encoding="utf-8"
    )
    review = page.split("public sealed class Sr5PlaytimeDamageReviewPage", 1)[1]
    confirm = review.split("private async Task ConfirmAsync(", 1)[1].split(
        "private Sr5PlaytimeDamageSnapshot? ProjectCurrent()", 1
    )[0]
    helper = coordinator.split(
        "internal Task<WorkspaceSaveReceipt?> TryApplyAndSaveBoundConditionMonitorEditAsync(", 1
    )[1].split("private async Task PublishConditionCheckpointAsync(", 1)[0]
    refresh = review.split("protected override void Refresh()", 1)[1].split(
        "private void BindNavigationAvailability(", 1
    )[0]

    constructor = review.split("internal Sr5PlaytimeDamageReviewPage(", 1)[1].split(
        "protected override void Refresh()", 1
    )[0]
    assert "_reviewFrame = coordinator.State;" in constructor
    assert "_originalOwner = _reviewFrame.DisplayOwnerContext;" in constructor
    assert "displayed.Owner != _journal.Quote.Original.AccountOwner" in constructor
    assert "!_store.IsBoundTo(displayed.Owner, _journal.Quote.Original.WorkspaceId, _journal.Quote.Original.Track)" in constructor
    assert "ConfirmAsync(renderGeneration, appearanceGeneration, identity, confirm, progress)" in refresh
    assert 'Text("Confirm and save")' in refresh
    assert "confirm.IsEnabled = current && !confirming;" in refresh
    clicked = refresh.split("confirm.Clicked +=", 1)[1].split("_body.Add(confirm);", 1)[0]
    for fence in (
        "renderGeneration != _renderGeneration || !IsCurrentAppearanceGeneration(appearanceGeneration)",
        "_confirmationAppearanceGeneration = appearanceGeneration;",
        "confirm.IsEnabled = false;",
        "cancel.IsEnabled = false;",
        "progress.IsVisible = true;",
        "progress.IsRunning = true;",
        "StartSavingFeedback(elapsed, renderGeneration, appearanceGeneration);",
    ):
        assert clicked.index(fence) < clicked.index("await ConfirmAsync(")
    cleanup = clicked.split("finally", 1)[1]
    for stopped in (
        "StopSavingFeedback();", "_confirmationAppearanceGeneration = 0;",
        "progress.IsRunning = false;", "progress.IsVisible = false;",
    ):
        assert stopped in cleanup

    assert "IsCurrentAppearanceGeneration(appearanceGeneration)" in confirm
    assert "renderGeneration == _renderGeneration" in confirm
    assert "_journal.Phase != Sr5PlaytimeDamageTransactionPhase.Reviewed" in confirm
    assert confirm.index("_journal.Quote.MatchesOriginal(before)") < confirm.index("identity.Text = ReviewGuidance()")
    assert "if (!IsCurrentReview() || ProjectCurrent() != before) return;" in confirm
    assert "if (!IsCurrentReview() || leased is null || !applying.Quote.MatchesOriginal(leased))" in confirm
    assert "_reviewFrame," in confirm
    assert "IsCurrentReview," in confirm
    assert confirm.count("Coordinator.TryApplyAndSaveBoundConditionMonitorEditAsync(") == 1
    assert "if (saved is null || observed is null" in confirm
    for fence in (
        "saved.Id != applying.Quote.Original.WorkspaceId",
        "saved.ContentRevision != observed.WorkspaceRevision",
        "saved.SavedRevision != observed.WorkspaceRevision",
        "observation == Sr5PlaytimeDamageRecoveryObservation.Applied",
        "_store.TryComplete(applying, observed, out applied, out blocker)",
        "if (!IsCurrentAppearanceGeneration(appearanceGeneration) || ProjectCurrent() != observed) return;",
        "if (IsCurrentReview() && _journal == applied && ProjectCurrent() == observed)",
    ):
        assert fence in confirm
    assert "TryReturnToReview(" not in confirm
    assert confirm.rindex("IsCurrentReview()") > confirm.rindex('Text("Damage saved")')
    outcome = confirm.split("void ShowOutcome(", 1)[1].split("if (!IsCurrentReview() || _journal.Phase", 1)[0]
    assert outcome.index("StopSavingFeedback();") < outcome.index("if (!IsCurrentReview()) return;")
    assert outcome.index("if (!IsCurrentReview()) return;") < outcome.index("confirm.Text = title;")
    assert outcome.index("if (!IsCurrentReview()) return;") < outcome.index("identity.Text = guidance;")
    assert "WithWorkspaceActivationGateAsync<WorkspaceSaveReceipt?>" in helper
    assert "|| !isCurrentReview())" in helper
    for fence in (
        "!IsNativeEditDisplayCurrent(expected)",
        "expected.IsDirty || expected.ContentRevision != expected.SavedRevision",
        "expected.DisplayOwnerContext is not { IsValid: true } owner",
        "current.WorkspaceId != workspaceId",
        "!ReferenceEquals(current.ActiveConditionMonitor, expected.ActiveConditionMonitor)",
        "committed.Id != workspaceId",
        "committed.ContentRevision != expected.ContentRevision + 1",
        "committed.SavedRevision != expected.SavedRevision",
        "receipt.Id != workspaceId",
        "receipt.ContentRevision != committed.ContentRevision",
    ):
        assert fence in helper
    assert helper.index("!isCurrentReview()") < helper.index("await bound.ApplyConditionMonitorEditAsync(")
    assert helper.count("!isCurrentReview()") == 1
    assert helper.count("await bound.ApplyConditionMonitorEditAsync(") == 1
    assert "request, owner, workspaceId, expected.ContentRevision" in helper
    assert "await persistence.SaveAsync(" in helper
    assert helper.count("await persistence.SaveAsync(") == 1
    assert "owner, workspaceId, committed.ContentRevision" in helper
    assert "receipt.SavedRevision != committed.ContentRevision" in helper
    assert "return receipt;" in helper
    assert "Coordinator.SaveAsync(" not in confirm

    feedback = review.split("private void StartSavingFeedback(", 1)[1].split(
        "private void OnSavingContextChanged(", 1
    )[0]
    for fence in (
        "generation == Volatile.Read(ref _saveFeedbackGeneration)",
        "context == Coordinator.SaveFeedbackContext",
        "render == _renderGeneration && IsCurrentAppearanceGeneration(appearance)",
        "_confirmationAppearanceGeneration == appearance && _body.Children.Contains(status)",
    ):
        assert fence in feedback
    assert "Coordinator.State" not in feedback
    assert "ProjectCurrent(" not in feedback
    assert not re.search(r"\bCoordinator\.\w+\s*\(", feedback)
    stop_feedback = review.split("private void StopSavingFeedback()", 1)[1].split(
        "private string ReviewGuidance()", 1
    )[0]
    for stopped in (
        "Interlocked.Increment(ref _saveFeedbackGeneration);",
        "Coordinator.Changed -= OnSavingContextChanged;", "timer.Tick -= tick;", "timer?.Stop();",
    ):
        assert stopped in stop_feedback
    publish_feedback = coordinator.split("private async Task PublishConditionCheckpointAsync(", 1)[1].split(
        "private async Task<CommandResult<WorkspaceSaveReceipt>> ReadConditionCheckpointAsync(", 1
    )[0]
    assert publish_feedback.count("!IsNativeMutationObservationCurrent(expected, receipt.ContentRevision)") == 2
    assert publish_feedback.rindex("!IsNativeMutationObservationCurrent(expected, receipt.ContentRevision)") < publish_feedback.index("ShowDurableSaveFeedback(")
    assert "State.SavedRevision != receipt.SavedRevision || State.IsDirty" in publish_feedback
    assert "ShowDurableSaveFeedback(new(receipt.Id, receipt.SavedRevision) { OriginalOwner = owner }," in publish_feedback
