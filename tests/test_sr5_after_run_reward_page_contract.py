"""Page composition/resource guards, not Android runtime qualification."""
import re
import xml.etree.ElementTree as ET
from collections import Counter
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
NATIVE = ROOT / "src/Chummer.Android/Native"
RESOURCES = ROOT / "src/Chummer.Android/Resources/Localization"


def test_ordinary_reward_page_has_no_manual_authority_intake():
    page = (NATIVE / "Sr5AfterRunRewardWizardPage.cs").read_text()
    view = (NATIVE / "Sr5AfterRunRewardView.cs").read_text()
    assert "CreateAfterRunRewardModel" in page
    assert "PrepareForAppearanceRefreshAsync" in page
    assert "_model.InitializeAsync(cancellationToken)" in page
    assert "_lifetime?.Cancel()" in page
    assert "_view.SetLifetime(_lifetime.Token)" in page
    assert "Sr5AfterRunRewardWizardPage : NativePageBase" in page
    assert "_view = new(_model, RunRewardActionAsync, FinishAsync" in page
    # Viewport handling still runs the original action through the shared page gate.
    action = page.split("private Task RunRewardActionAsync", 1)[1].split("internal bool IsSavedContinuationFor", 1)[0]
    assert "return RunAsync(async () =>" in action
    assert action.count("await action();") == 1
    for current in (
        "ReferenceEquals(lifetime, _lifetime)", "!token.IsCancellationRequested",
        "ReferenceEquals(Content, scroll)", "Navigation.ModalStack.Count == 0",
        "ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)",
        "!Current()", "WaitAsync(token)",
    ):
        assert current in action
    execute = view.split("private Task ExecuteAsync", 1)[1].split("private void RefreshSavedProgress", 1)[0]
    assert execute.index("CancellationToken token = _lifetime") < execute.index("return _runAction(")
    assert execute.index("token.IsCancellationRequested") < execute.index("await action(token)")
    assert "!_model.HasCurrentSelection" in execute
    shared = (NATIVE / "NativePageBase.cs").read_text()
    run = shared.split("protected async Task RunAsync", 1)[1].split("protected Task RefreshAfterBackgroundReadAsync", 1)[0]
    assert run.index("_actionGate.TryClaim()") < run.index("await action();") < run.index("_actionGate.Release()")
    assert "IsCurrentAppearanceGeneration(actionGeneration)" in run
    appear = shared.split("protected override async void OnAppearing()", 1)[1].split("protected override void OnDisappearing()", 1)[0]
    depart = shared.split("protected override void OnDisappearing()", 1)[1].split("protected abstract void Refresh()", 1)[0]
    assert "await PrepareForAppearanceRefreshAsync(appearanceToken)" in appear
    assert "appearanceLifetime.Token" in appear
    assert "previousAppearance?.Cancel()" in appear
    assert "appearanceLifetime?.Cancel()" in depart
    for forbidden in ("Guid.NewGuid", "Guid.Parse", "SHA256", "QuickEdit", "PublishManualAfterRunProposal", "ReplaceWorkspaceDocument"):
        assert forbidden not in page + view
    for action in ("ConfirmAsync", "RecoverAsync", "RetryAsync", "ResumeRecordedRewardAsync"):
        assert action in view


def test_appearance_does_not_replay_and_controls_do_not_rebuild_on_refresh():
    view = (NATIVE / "Sr5AfterRunRewardView.cs").read_text()
    refresh = view.split("public void Refresh()", 1)[1].split("private void BindHistory", 1)[0]
    assert "Clear()" not in refresh
    assert "new Entry" not in refresh
    assert "_model.ConfirmAsync" not in refresh
    assert "_model.RetryAsync" not in refresh
    assert "HistoryPageSize = 25" in view
    assert "CancellationToken token = _lifetime" in view
    assert "token.IsCancellationRequested" in view
    assert "_model.CanContinue" in refresh


def test_reward_wizard_has_explicit_stages_and_optional_saved_actions():
    view = (NATIVE / "Sr5AfterRunRewardView.cs").read_text()
    for automation_id in (
        "sr5-reward-input-section",
        "sr5-reward-review-section",
        "sr5-reward-change",
        "sr5-reward-saved-section",
        "sr5-reward-options-toggle",
        "sr5-reward-options",
    ):
        assert view.count(f'"{automation_id}"') == 1, automation_id
    assert "_model.ChangeReview()" in view
    assert "ReferenceEquals(" in view, "Expanded actions must follow the exact saved-result handoff."
    # The managed native test exercises the buttons and actual Core persistence;
    # these source checks only retain stable renderer and resource entry points.
    runtime = (ROOT / "tests/Chummer.Android.Native.InteractionTests/AfterRunNativeRuntimeTests.cs").read_text()
    assert "RunRewardWizardStagesAsync" in runtime
    assert "NativeRewardWizardStagesAsync" in runtime


def test_change_review_is_an_uncommitted_model_transition_not_a_recovery_reset():
    model = (NATIVE / "Sr5AfterRunRewardPhoneModel.cs").read_text()
    change = model.split("public bool ChangeReview()", 1)[1].split("public ", 1)[0]
    assert "CanChangeReview" in change
    assert "Review = null" in change
    assert "Sr5AfterRunRewardPhoneStatus.Editing" in change
    for forbidden in (
        "Guid.NewGuid", "OperationId =", "RewardId =", "Draft =",
        "Checkpoint =", "_confirmedIntent =", "_coordinator.", "RetryAsync", "ConfirmAsync",
    ):
        assert forbidden not in change, forbidden


def test_saved_reward_planning_reuses_calendar_and_revalidates_destination_entry():
    page = (NATIVE / "Sr5AfterRunRewardWizardPage.cs").read_text()
    view = (NATIVE / "Sr5AfterRunRewardView.cs").read_text()
    calendar = (NATIVE / "Sr5DowntimeCalendarWizardPage.cs").read_text()
    route = page.split("internal async Task OpenDowntimeAsync", 1)[1].split("internal async Task OpenReputationAsync", 1)[0]
    assert "new Sr5DowntimeCalendarWizardPage" in route
    assert "Sr5DowntimeCalendarJournalStore.CreateDefault()" in route
    assert route.count("RequireCurrentReward(saved, cancellationToken)") == 2
    assert "entryStillCurrent:" in route
    assert "ReferenceEquals(saved, _model.Handoff)" in route
    assert "sr5-reward-downtime" in view
    assert "_downtime.IsEnabled = !busy && _downtime.IsVisible" in view
    load = calendar.split("private async Task LoadAndRecoverAsync", 1)[1].split("private void RequireCurrentEntry", 1)[0]
    assert load.count("RequireCurrentEntry(cancellationToken)") == 2
    assert load.index("var load = await _authority.LoadAsync") < load.rindex("RequireCurrentEntry(cancellationToken)") < load.index("_load = load")
    assert "entryStillCurrent?.Invoke() == false" in calendar
    for mutation in ("ApplyAsync", "SettleAfterRun", "PublishManual", "TryConfirm", "TryWriteReview"):
        assert mutation not in route


def test_local_reputation_uses_real_core_di_and_contextual_read_only_navigation():
    page = (NATIVE / "Sr5AfterRunRewardWizardPage.cs").read_text()
    route = page.split("internal async Task OpenReputationAsync", 1)[1].split("internal async Task OpenConsequencesAsync", 1)[0]
    assert route.count("RequireCurrentReward(saved, cancellationToken)") == 2
    assert "await Coordinator.PrepareCareerReputationEntryAsync(cancellationToken)" in route
    assert "destination.RequireCurrentEntry(cancellationToken)" in route
    assert "ReferenceEquals(saved, _model.Handoff)" in route
    assert "new Sr5CareerReputationWizardPage(Coordinator, model," in route
    assert "entryStillCurrent: () => _model.CanContinue" in route
    assert route.index("RequireCurrentReward(saved, cancellationToken)") < route.index("await Coordinator.PrepareCareerReputationEntryAsync")
    assert route.index("await Coordinator.PrepareCareerReputationEntryAsync") < route.rindex("RequireCurrentReward(saved, cancellationToken)")
    assert route.rindex("RequireCurrentReward(saved, cancellationToken)") < route.index("destination.RequireCurrentEntry(cancellationToken)") < route.index("await Navigation.PushAsync(destination)")
    require_reward = page.split("private void RequireCurrentReward", 1)[1].split("private static InvalidOperationException", 1)[0]
    assert "cancellationToken.ThrowIfCancellationRequested()" in require_reward
    assert "saved is null || !_model.CanContinue || !ReferenceEquals(saved, _model.Handoff)" in require_reward
    startup = (ROOT / "src/Chummer.Android/MauiProgram.cs").read_text()
    assert "Sr5CareerReputationJournal.CreateDefault" in startup
    assert "provider.GetRequiredService<ICharacterCareerReputationService>()" in startup
    assert "services.AddChummerLocalRuntimeClient(" in startup
    assert "services.AddSingleton<RunnerSessionCoordinator>()" in startup
    injection = (NATIVE / "RunnerSessionCoordinator.cs").read_text()
    assert "ICharacterCareerReputationService? careerReputationService = null" in injection
    assert "Sr5CareerReputationJournal? careerReputationJournal = null" in injection
    assert "InitializeCareerReputationHost(careerReputationService, careerReputationJournal)" in injection
    coordinator = (NATIVE / "RunnerSessionCoordinator.Reputation.cs").read_text()
    # The owner-bound adapter retains Core DI and the existing saved-runner reload host.
    compact = " ".join(coordinator.split())
    assert "var host = new ReputationRunnerHost(this, selectedOwner," in coordinator
    assert "RunnerSessionSr5AfterRunRewardHost _reload = new(coordinator, checkpointOwner)" in coordinator
    assert "new ReputationOwnerService(service, host, selectedOwner, _damageJournalOwnerAccessor)" in coordinator
    assert "new Sr5CareerReputationCoordinator(Bind(_careerReputationService!), host, _careerReputationJournal!.ForOwner(selectedOwner, Bind)), host, host)" in compact
    assert "state.Session.OwnerContext != selectedOwner || !IsNativePersistenceOwnerCurrent(selectedOwner)" in compact
    assert "return HasCurrentOwner ? current : current with { OwnerId = Guid.Empty }" in coordinator
    assert "android.RunScheduledRead(owner, Checked, token)" in coordinator
    assert "android.RunReputationCommit(owner, Checked, token)" in coordinator
    assert "new FileWorkspaceStore" not in coordinator
    prepare = coordinator.split("internal async Task<Sr5CareerReputationPhoneModel> PrepareCareerReputationEntryAsync", 1)[1]
    assert prepare.count("token.ThrowIfCancellationRequested()") == 2
    assert "var model = CreateCareerReputationModel(owner)" in prepare
    assert "await model.InitializeAsync(token)" in prepare
    assert "!model.HasCurrentSelection" in prepare
    model = (NATIVE / "Sr5CareerReputationPhoneModel.cs").read_text()
    initialize = model.split("public async Task InitializeAsync", 1)[1].split("public async Task PreviewAsync", 1)[0]
    assert "await _coordinator.InspectAsync(token)" in initialize
    assert "await _coordinator.ReadAsync(token)" in initialize
    for read_only in (route, prepare, initialize):
        for mutation in ("ConfirmAsync", "Commit(", "RetryAsync", "RecoverAsync", "Guid.NewGuid", "QuickEdit", "PublishManual"):
            assert mutation not in read_only
    destination = (NATIVE / "Sr5CareerReputationWizardPage.cs").read_text()
    assert "Sr5CareerReputationWizardPage : NativePageBase" in destination
    assert "_view = new(model, RunAsync, FinishAsync)" in destination
    require_entry = destination.split("internal void RequireCurrentEntry", 1)[1].split("private async Task FinishAsync", 1)[0]
    assert "token.ThrowIfCancellationRequested()" in require_entry
    assert "!_model.HasCurrentSelection || !_entryAccepted && _entryStillCurrent?.Invoke() == false" in require_entry
    appearance = destination.split("protected override void OnAppearing()", 1)[1].split("protected override void OnDisappearing()", 1)[0]
    departure = destination.split("protected override void OnDisappearing()", 1)[1].split("protected override async Task PrepareForAppearanceRefreshAsync", 1)[0]
    assert "_view.SetLifetime(new CancellationToken(canceled: true))" in appearance
    assert "_lifetime?.Cancel()" in departure
    assert "_view.SetLifetime(new CancellationToken(canceled: true))" in departure
    refresh = destination.split("protected override async Task PrepareForAppearanceRefreshAsync", 1)[1].split("protected override void Refresh()", 1)[0]
    assert "await _appearancePreparation.WaitAsync(cancellationToken)" in refresh
    assert refresh.count("RequireCurrentEntry(cancellationToken)") == 2
    assert refresh.index("RequireCurrentEntry(cancellationToken)") < refresh.index("_model.InitializeAsync(cancellationToken)")
    assert refresh.index("await preparation") < refresh.rindex("RequireCurrentEntry(cancellationToken)") < refresh.index("_entryAccepted = true") < refresh.index("_view.SetLifetime(lifetime.Token)")
    assert refresh.count("!ReferenceEquals(lifetime, _lifetime) || lifetime.IsCancellationRequested") == 2
    build = (NATIVE / "BuildPage.cs").read_text()
    assert "new Sr5CareerReputationWizardPage" in build
    assert "new CareerReputationPage" not in build


def test_every_reward_resource_has_nonempty_exact_locale_and_placeholder_parity():
    catalogs = []
    for suffix in ("", ".de", ".es"):
        nodes = ET.parse(RESOURCES / f"PhoneStrings{suffix}.resx").getroot().findall("data")
        keys = [node.attrib["name"] for node in nodes]
        assert len(keys) == len(set(keys)), f"duplicate keys: {suffix}"
        catalogs.append({node.attrib["name"]: node.findtext("value") for node in nodes})
    source = "\n".join((NATIVE / name).read_text() for name in ("Sr5AfterRunRewardView.cs", "Sr5AfterRunRewardWizardPage.cs"))
    keys = set(re.findall(r'"(AfterRunReward\w+)"', source))
    assert len(keys) >= 35
    for key in keys:
        placeholders = set(re.findall(r"\{\d+\}", catalogs[0][key]))
        for catalog in catalogs:
            assert catalog[key].strip()
            assert set(re.findall(r"\{\d+\}", catalog[key])) == placeholders, key
    assert "Experimenteller" in catalogs[1]["AfterRunRewardExperimental"]
    assert "experimental" in catalogs[2]["AfterRunRewardExperimental"]


def test_reputation_resources_preserve_locale_and_placeholder_parity():
    catalogs = []
    for suffix in ("", ".de", ".es"):
        nodes = ET.parse(RESOURCES / f"PhoneStrings{suffix}.resx").getroot().findall("data")
        names = [node.attrib["name"] for node in nodes]
        assert len(names) == len(set(names)), f"duplicate keys: {suffix}"
        catalogs.append({node.attrib["name"]: node.findtext("value") for node in nodes})
    expected = """
        Awareness Burn CancelReview ChooseHistory CloseSuperseded ClosedReceipt Comparison Confirm
        Done Editing History HistoryRow InputHelp Intro InvalidInput Loading Newer
        Notoriety Older OutcomeUnknown Pending PendingAdjustment PendingBurn Preview
        Reason Recorded Recover RefreshRequired Reload Resume Retry Review
        ReviewUnavailable RunnerChanged SavedReceipt Scope SeparateBurn StreetCred
        Superseded Title Unavailable Values Working
    """
    keys = {"ReputationWizard" + name for name in expected.split()}
    for suffix, catalog in zip(("", ".de", ".es"), catalogs):
        assert {key for key in catalog if key.startswith("ReputationWizard")} == keys
        for key in keys:
            assert catalog[key] and catalog[key].strip(), (suffix, key)
            # Keep every placeholder, including its format and occurrence count.
            placeholders = r"\{\d+(?:,-?\d+)?(?::[^{}]+)?\}"
            assert Counter(re.findall(placeholders, catalog[key])) == Counter(re.findall(placeholders, catalogs[0][key])), (suffix, key)
    view = (NATIVE / "Sr5CareerReputationView.cs").read_text()
    assert '_cancel = AddButton(body, "cancel", "CancelReview",' in view
    assert "model.CancelReview()" in view
    for forbidden in ("XElement", "ReplaceWorkspaceDocument", "Guid.Parse", "Guid.NewGuid", "SHA256"):
        assert forbidden not in view
