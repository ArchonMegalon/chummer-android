using System.Globalization;
using Chummer.Application.Characters;
using Chummer.Android.Platform;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

/// <summary>Read-only completion advice followed by one explicit, Core-reviewed atomic Apply.</summary>
public sealed partial class CreationCompletionPage : NativePageBase
{
    // Display-only findings for known local stages; never infer dispatch from an exception.
    private const string SuggestionsOpenFailed = "completion-ui-open-failed";
    private const string SuggestionInputsUnverified = "completion-ui-inputs-unverified";
    private const string SuggestionValidationFailed = "completion-ui-validation-failed";
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18), Spacing = 12 };
    private readonly VerticalStackLayout _footer = new() { Padding = new Thickness(20, 10, 20, 16), Spacing = 8 };
    private CharacterOverviewState? _display;
    private CharacterOverviewState? _accountLinkDisplay, _accountLinkRefreshAttempt;
    private bool _linkingAccount;
    private Task? _accountLinkRefreshTask;
    private CharacterCreationCompletionReviewInputs? _inputs;
    // Display-only authority for an already saved composite; never proposal input.
    private CharacterCreationCompletionReviewInputs? _savedDraftInputs;
    private CharacterCreationPrerequisiteState? _missingPrerequisite;
    private CharacterCreationStartingNuyenSource[] _cashSources = [];
    private CompletionArchetypeSuggestion? _archetype;
    private CompletionAssistantProposal? _proposal;
    private CompletionAssistantProposal? _proposalNeedingStatus;
    private CharacterCreationCompletionApplyReview? _review;
    private CharacterCreationCompletionDraftReview? _draftReview;
    private CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt>? _draftCompletion;
    private bool _draftMode, _openingDraft, _draftOpenFailed;
    private CancellationTokenSource? _draftOpenLifetime;
    private ActivityIndicator? _draftOpenSpinner;
    private Label? _draftOpenStatus;
    private CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt>? _completion;
    private CancellationTokenSource? _reads;
    internal CompletionSuggestionSession Suggestions { get; } = new();
    private TaskCompletionSource<bool>? _appearanceNavigation;
    private bool _discarding;
    private bool _preparationDeferredForRecovery;
    private bool _localHistoryUnavailable;
    private long _completionSelectionGeneration;
    private string _archetypeId = string.Empty, _roll = string.Empty;
    private string? _cashDigest, _nativeLanguageId, _idempotencyKey;
    private bool _languagePickedByPlayer;
    private CharacterCreationMagicResonanceOptionIdentity? _preferredTradition, _preferredStream;
    private IReadOnlyList<string> _blockers = [];
    private bool _checkingSaveStatus;
    private Func<bool>? _careerSaveConfirmedCurrent;
    private bool _busy, _visible, _applyStarted, _outcomeLookupAllowed, _leaving, _confirming;
    private long _render, _inputVersion, _rollVersion;
    private ReadAnalysis? _analysis;
    private Grid? _analysisView;
    private ActivityIndicator? _analysisSpinner;
    private ProgressBar? _analysisBar;
    private Label? _analysisStatus, _analysisCount;

    private sealed class ReadAnalysis(CompletionReadProgress progress)
    {
        public CompletionReadProgress Progress { get; } = progress;
        public string? IndeterminateStatus { get; set; }
        public Func<VerticalStackLayout?>? StarterSummary { get; set; }
        public CompletionAnalysisProgress? Status => Progress.Deterministic;
        public Action<CompletionAnalysisProgress> Report { get; set; } = null!;
        public Action<CompletionRoundProgress> ReportRound { get; set; } = null!;
    }

    // Local harness observation only: no character/source text, exception messages,
    // stacks, persistence, telemetry or UI diagnostics. Each appearance owns its list.
    internal sealed record LoadObservation(string Stage, string? Outcome, IReadOnlyList<string> Blockers,
        string? ExceptionType, bool AppearanceCurrent, bool DisplayCurrent, bool? InputsCurrent);
    internal IReadOnlyList<LoadObservation> LoadObservations { get; private set; } = [];
    internal sealed record PreviewObservation(string Stage, long ElapsedMilliseconds, string? Outcome);
    internal IReadOnlyList<PreviewObservation> PreviewObservations { get; private set; } = [];

    // A prior operation remains inspectable after opt-out. Removing or
    // settling its journal must never turn this route into a new request.
    internal bool OriginalRequestOnly { get; set; }

    private readonly ScrollView _suggestionScroll = new();

    public CreationCompletionPage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        Title = Copy("Title", "Finish this character");
        AutomationId = "creation-completion-page";
        Grid layout = new()
        {
            RowDefinitions = { new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) }
        };
        _suggestionScroll.Content = _body;
        layout.Add(_suggestionScroll);
        layout.Add(_footer, 0, 1);
        Content = layout;
        _body.Add(NativeTheme.Body(CreationKarmaCopy.Loading, NativeTheme.Muted));
    }

    internal static bool Supports(CharacterOverviewState state)
        => state.Profile?.Created == false && state.CreationWizard is { RulesetId: "sr5" } wizard
           && wizard.BuildMethod is CharacterCreationBuildMethods.Priority or CharacterCreationBuildMethods.SumToTen;

    internal static bool HasUnresolvedHostedResult(IEnumerable<string> blockers)
        => blockers.Any(code => code is HostedRequestResultUnavailable or "completion-ui-load-failed");

    private void OnAccountAiPreferenceChanged(NativeAccountAiPreferenceSession source)
    {
        if (!_visible || _applyStarted || !Coordinator.IsAccountAiDisabled) return;
        ShowAccountDisabled();
        Refresh();
    }

    private void ShowAccountDisabled()
    {
        if (OriginalRequestOnly || Coordinator.TryGetPendingCreationCompletion(out _, out _, out _)) return;
        // WorkerPageCurrent checks this generation before dispatch, including
        // after asynchronous preparation. Leave the recovery lifetime intact.
        if (!Suggestions.Recovering) Interlocked.Increment(ref _inputVersion);
        OriginalRequestOnly = true;
        _vehiclePreferenceReview = null;
        Title = Copy("Ai.DisabledTitle", "Account AI is off");
        if (!HasUnresolvedHostedResult(_blockers)) _blockers = ["completion.ai-disabled"];
    }

    protected override void OnAppearing()
    {
        _visible = true;
        Coordinator.AccountAiPreferenceChanged -= OnAccountAiPreferenceChanged;
        Coordinator.AccountAiPreferenceChanged += OnAccountAiPreferenceChanged;
        if (!_applyStarted && Coordinator.IsAccountAiDisabled) ShowAccountDisabled();
        _leaving = false;
        _reads = new CancellationTokenSource();
        _appearanceNavigation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        base.OnAppearing();
    }

    protected override void OnNavigatedTo(NavigatedToEventArgs args)
    {
        var navigation = _appearanceNavigation;
        base.OnNavigatedTo(args);
        navigation?.TrySetResult(true);
    }

    protected override void OnDisappearing()
    {
        ForgetStarterPlans();
        Coordinator.AccountAiPreferenceChanged -= OnAccountAiPreferenceChanged;
        ResetPlayStylePreference();
        Suggestions.ForgetObservation();
        RetireAiRead();
        if (!_applyStarted && !_localHistoryUnavailable && _proposal is { } proposal)
            Coordinator.DiscardCreationCompletion(proposal);
        _visible = false;
        _careerSaveConfirmedCurrent = null;
        _draftOpenLifetime?.Cancel();
        StopDraftOpeningFeedback();
        EndReadAnalysis(_analysis);
        _render++;
        _inputVersion++;
        _reads?.Cancel();
        _reads?.Dispose();
        _reads = null;
        _body.IsEnabled = false;
        _footer.IsEnabled = false;
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed()
    {
        if (_vehiclePreferenceReview is { } review)
        {
            CancelVehiclePreference(review);
            return true;
        }
        return _applyStarted || _leaving || base.OnBackButtonPressed();
    }

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        // A dispatched review is never regenerated, including after navigation.
        if (_applyStarted) return;
        if (Coordinator.TryGetPendingCreationCompletion(out var draft, out var career, out var pendingKey))
        {
            _display = Coordinator.State;
            _draftReview = draft; _review = career; _idempotencyKey = pendingKey;
            _draftMode = draft is not null;
            _applyStarted = true;
            _outcomeLookupAllowed = true;
            if (_draftMode) _draftCompletion = Coordinator.RetainedDraftCompletion(draft!) ?? new("outcome-unknown", null, []);
            else _completion = Coordinator.RetainedCareerCompletion(career!) ?? new("outcome-unknown", null, []);
            return;
        }
        if (Coordinator.ReadColdCompletionCustodyState() != RunnerSessionCoordinator.CompletionColdCustodyState.Empty)
        {
            _display = Coordinator.State;
            _busy = false;
            return;
        }
        if (!Coordinator.Account.IsLinked) { _busy = false; return; }
        long appearance = CaptureAppearanceGeneration();
        _completionSelectionGeneration = Coordinator.SaveFeedbackContext.Selection;
        var original = Coordinator.State;
        var display = original;
        bool keepSourceChoices = IsSourceRecoveryRunner(display);
        bool keepLinkChoices = IsAccountLinkRunner(display) || keepSourceChoices;
        var previousDisplay = _display;
        ResetPlayStylePreference();
        var languageInputs = _languagePickedByPlayer ? _inputs?.SnapshotDigest : null;
        var observations = new List<LoadObservation>();
        LoadObservations = observations;
        string stage = "completion-inputs";
        CharacterCreationCompletionReviewInputs? observedInputs = null;
        _display = original;
        if (!keepLinkChoices || !keepSourceChoices && !ReferenceEquals(_primarySkillDisplay, original)) ResetPrimarySkillPreference();
        _inputs = null;
        _savedDraftInputs = null;
        _missingPrerequisite = null;
        if (_proposal is { } previous) Coordinator.DiscardCreationCompletion(previous);
        _groupProposal = null;
        _excludedGroups = StarterGroup.None;
        _proposal = _proposalNeedingStatus = null;
        _review = null;
        _draftReview = null;
        _cashSources = [];
        _blockers = [];
        Suggestions.ForgetObservation();
        _preparationDeferredForRecovery = false;
        if (!AiRecoveryReadScopeCurrent(original, appearance) || cancellationToken.IsCancellationRequested) return;
        // The first appearance may precede navigation-stack publication. Await
        // that lifecycle event once, before any read, regardless of read timing.
        if (!IsCurrentPage(appearance))
        {
            if (_appearanceNavigation is not { } navigation) return;
            await navigation.Task.WaitAsync(cancellationToken);
        }
        if (!await RefreshAiRecoveryAsync(original, appearance, cancellationToken)) return;
        if (!AiRecoveryScopeCurrent(original, appearance) || cancellationToken.IsCancellationRequested) return;
        if (AiRecoveryUnavailable() || AiRoundCapacityReached()) { _busy = false; return; }
        if (Suggestions.HasOriginal)
        {
            // Positively observed custody needs only the original-request actions.
            // Acquire inputs on explicit recovery; do not prepare a new preview here.
            _preparationDeferredForRecovery = true;
            _busy = false;
            return;
        }
        if (Coordinator.IsAccountAiDisabled) ShowAccountDisabled();
        if (OriginalRequestOnly) { _busy = false; return; }
        _busy = true;
        if (!Supports(original)) { _busy = false; return; }
        long inputGeneration = _inputVersion;
        var analysis = BeginReadAnalysis(new(CompletionAnalysisStage.LoadingChoices, 0, 3),
            () => inputGeneration == _inputVersion && CurrentLoad(), cancellationToken);
        Refresh();
        try
        {
            Observe();
            var loaded = await Coordinator.LoadCreationCompletionDisplayInputsAsync(cancellationToken);
            observedInputs = loaded.Value;
            Observe(loaded.Outcome, loaded.Blockers);
            var replacement = Coordinator.State;
            if (!CurrentLoad() && CanRetryInitialRead(replacement, loaded))
            {
                // A same-saved-state hydration retires profile-bound authority.
                // Acquire fresh inputs once; never rebind the discarded inputs.
                display = replacement;
                _display = display;
                if (!await RefreshAiRecoveryAsync(display, appearance, cancellationToken)) return;
                if (!CurrentLoad() || AiRecoveryUnavailable() || AiRoundCapacityReached()) return;
                if (Suggestions.HasOriginal) { _preparationDeferredForRecovery = true; return; }
                observedInputs = null;
                stage = "completion-inputs-retry";
                Observe();
                loaded = await Coordinator.LoadCreationCompletionDisplayInputsAsync(cancellationToken);
                observedInputs = loaded.Value;
                Observe(loaded.Outcome, loaded.Blockers);
            }
            if (!CurrentLoad()) return;
            _blockers = loaded.Blockers;
            if (loaded is { Outcome: CharacterCreationFoundationOutcomes.Success,
                Value: { CompositeBaseline: not null } savedInputs })
            {
                // Already accepted choices are display-only. The reader selected
                // and validated this composite in the same owner-bound operation;
                // it is never handed to manual suggestions or a new AI request.
                if (Coordinator.IsCreationCompletionInputsCurrent(savedInputs))
                    _savedDraftInputs = savedInputs;
                return;
            }
            if (loaded is not { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } inputs })
            {
                // A downstream input (for example Skills) can be absent because
                // the real priority prerequisite has not been confirmed yet.
                // Only a current, owner-bound Core read may choose that guidance.
                stage = "prerequisite-fallback";
                analysis.Report(new(CompletionAnalysisStage.Prerequisites, 0, 3));
                Observe();
                var prerequisite = await Coordinator.LoadCreationPrerequisiteAsync(cancellationToken);
                Observe(prerequisite.Outcome, prerequisite.Blockers);
                if (!CurrentLoad()) return;
                if (prerequisite is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { CanEnterAttributes: false } required }
                    && Coordinator.IsCreationPrerequisiteStateCurrent(required))
                    _missingPrerequisite = required;
                return;
            }
            if (!Coordinator.IsCreationCompletionInputsCurrent(inputs)) return;
            stage = "archetype";
            analysis.Report(new(CompletionAnalysisStage.Archetype, 1, 3));
            Observe();
            var suggestion = await Task.Run(() => CompletionRecommendationBuilder.SuggestArchetype(
                inputs, cancellationToken: cancellationToken), cancellationToken);
            Observe(suggestion.Outcome, suggestion.Blockers);
            if (!CurrentLoad() || !Coordinator.IsCreationCompletionInputsCurrent(inputs)) return;
            stage = "finalization-cash";
            analysis.Report(new(CompletionAnalysisStage.StartingCash, 2, 3));
            CharacterCreationStartingNuyenSource[] cashSources = [];
            // Cash is only Career setup; its failure must not suppress editable drafts.
            try
            {
                Observe();
                var cash = await Task.Run(() => Coordinator.LoadCreationFinalizationInBackground(
                    display, cancellationToken), cancellationToken);
                Observe(cash.Outcome, cash.Blockers);
                if (cash.Value is { } authority)
                    cashSources = authority.StartingCashSources?.ToArray()
                        ?? (authority.StartingCashSource is { } source ? [source] : []);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Observe(error: error);
                cashSources = [];
            }
            // Cash can yield through another hydration or fail. Publish choices only
            // after both display and input authority are still current in either case.
            if (!CurrentLoad() || !Coordinator.IsCreationCompletionInputsCurrent(inputs)) return;
            _inputs = inputs;
            // A picker preference can survive leaving and reopening this page. A reviewed
            // proposal and its approval are always discarded on a fresh load.
            if (!CanRetainLanguage(previousDisplay, display, languageInputs, inputs.SnapshotDigest))
            {
                _nativeLanguageId = null;
                _languagePickedByPlayer = false;
            }
            if (keepSourceChoices)
            {
                // Preferences are not approvals. Rebind only a still available preference
                // after the normal owner-bound read; never reuse a proposal or quote.
                if (RolePrimarySkillOptions(inputs, _archetypeId).Any(row => row.SourceSkillId == _primarySkillSourceId))
                    _primarySkillDisplay = display;
                else ResetPrimarySkillPreference();
            }
            _archetype = suggestion.Value;
            if (!keepLinkChoices)
                _archetypeId = suggestion.Value?.ArchetypeId ?? CompletionAssistantRules.GeneralSurvivor;
            _blockers = suggestion.Blockers;
            _cashSources = cashSources;
            if (!keepLinkChoices || !_cashSources.Any(source => source.AuthorityDigest == _cashDigest))
            {
                _cashDigest = _cashSources.FirstOrDefault()?.AuthorityDigest;
                _roll = string.Empty;
            }
            if (!keepLinkChoices)
            {
                _preferredTradition = null;
                _preferredStream = null;
            }
            if (keepLinkChoices && Coordinator.Account.IsLinked) _accountLinkDisplay = null;
            _inputVersion++;
            stage = "choices-ready";
            Observe();
        }
        catch (OperationCanceledException error) when (cancellationToken.IsCancellationRequested) { Observe(error: error); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Observe(error: error);
            if (CurrentLoad()) _blockers = [SuggestionsOpenFailed];
        }
        finally
        {
            EndReadAnalysis(analysis);
            if (IsCurrentAppearanceGeneration(appearance)) _busy = false;
        }
        bool PageLoadCurrent() => IsCurrentPage(appearance) && ReferenceEquals(Shell.Current?.CurrentPage, this)
            && !_leaving && !_applyStarted
            && !cancellationToken.IsCancellationRequested && !ReadToken.IsCancellationRequested;
        bool CurrentLoad() => PageLoadCurrent() && !Coordinator.State.IsBusy
            && Coordinator.State.ConflictState is null
            && CompletionRunnerCurrent(display)
            && Coordinator.State.Session.ActiveWorkspaceId == original.Session.ActiveWorkspaceId
            && Supports(Coordinator.State)
            && Coordinator.State.CreationWizard?.BuildMethod == original.CreationWizard?.BuildMethod
            && Coordinator.IsCreationFinalizationDisplayCurrent(display);
        bool CanRetryInitialRead(CharacterOverviewState candidate,
            CharacterCreationFoundationResult<CharacterCreationCompletionReviewInputs> result)
            => PageLoadCurrent() && _inputs is null
               && original.Error is null && !original.IsBusy && original.ConflictState is null
               && original.DisplayOwnerContext is { IsValid: true }
               && candidate.DisplayOwnerContext == original.DisplayOwnerContext
               && candidate.Session.OwnerContext == original.Session.OwnerContext
               && CompletionRunnerCurrent(original)
               && candidate.WorkspaceId is not null && candidate.WorkspaceId == original.WorkspaceId
               && candidate.Session.ActiveWorkspaceId == original.Session.ActiveWorkspaceId
               && candidate.Session.ActiveWorkspaceId == original.WorkspaceId
               && candidate.ContentRevision == original.ContentRevision && candidate.SavedRevision == original.SavedRevision
               && candidate.ActiveTabId == original.ActiveTabId && candidate.ActiveActionId == original.ActiveActionId
               && candidate.ActiveSectionId == original.ActiveSectionId
               && Supports(candidate) && candidate.CreationWizard?.BuildMethod == original.CreationWizard?.BuildMethod
               && candidate.Error is null && !candidate.IsBusy && candidate.ConflictState is null
               && !ReferenceEquals(candidate.Profile, original.Profile)
               // This also checks the live owner transition stamp, including ABA.
               && Coordinator.IsCreationFinalizationDisplayCurrent(candidate)
               && (result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: not null }
                   || result is { Outcome: CharacterCreationFoundationOutcomes.Blocked, Value: null }
                      && result.Blockers.Count == 1
                      && result.Blockers[0] == CharacterCreationFinalizationBlockers.StaleWorkspaceRevision);

        void Observe(string? outcome = null, IReadOnlyList<string>? blockers = null, Exception? error = null)
            => observations.Add(new(stage, outcome, blockers?.ToArray() ?? [], error?.GetType().FullName,
                IsCurrentAppearanceGeneration(appearance), Coordinator.IsCreationFinalizationDisplayCurrent(display),
                observedInputs is null ? null : Coordinator.IsCreationCompletionInputsCurrent(observedInputs)));
    }

    protected override void Refresh()
    {
        if (!PlayStylePreferenceCurrent()) ResetPlayStylePreference();
        long appearance = CaptureAppearanceGeneration();
        RetireStaleProposal(appearance);
        if (_applyStarted || _proposal is null
            || (_comparedProposal is not null && !ReferenceEquals(_comparedProposal, _proposal)))
            ForgetStarterPlans();
        if (Suggestions.Observed is not null && !AiRecoveryObservationCurrent()) Suggestions.ForgetObservation();
        TryRefreshAccountLink(appearance);
        long render = ++_render;
        if (_vehiclePreferenceReview is { } pendingVehicle && !VehiclePreferenceCurrent(pendingVehicle))
        {
            _vehiclePreferenceReview = null;
            ReportVehiclePreferenceChanged();
        }
        DetachReadProgress();
        _body.Clear();
        _footer.Clear();
        _body.IsEnabled = !_busy;
        _footer.IsEnabled = true;
        _body.Add(NativeTheme.Title(Title));
        if (_draftCompletion is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } draftReceipt })
        {
            RenderSavedDraft(draftReceipt, appearance, render);
            return;
        }
        if (_completion is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } receipt })
        {
            RenderSaved(receipt, appearance, render);
            return;
        }
        if (_applyStarted)
        {
            if (_careerSaveConfirmedCurrent?.Invoke() == true)
            {
                var saved = NativeTheme.Body(PhoneStrings.Get("RunnerNoticeSaved", "Saved."));
                saved.AutomationId = "creation-completion-career-save-confirmed";
                _body.Add(saved);
                string opening = WizardStrings.Get("Creation.Completion.Opening", "Opening your saved runner…");
                _body.Add(NativeTheme.LoadingIndicator("creation-completion-career-opening", opening));
                var status = NativeTheme.Body(opening, NativeTheme.Muted);
                status.AutomationId = "creation-completion-career-opening-status";
                SemanticProperties.SetDescription(status, opening);
                _body.Add(status);
                return;
            }
            var operationOutcome = _draftMode ? _draftCompletion?.Outcome : _completion?.Outcome;
            var operationBlockers = _draftMode ? _draftCompletion?.Blockers : _completion?.Blockers;
            if (!_busy && operationOutcome is not null && operationOutcome != "outcome-unknown")
            {
                _body.Add(NativeTheme.Body(Copy("Rejected", "These changes were not applied. Return to creation and review your choices."), NativeTheme.Danger));
                AddBlockers(operationBlockers ?? []);
                AddCancel(appearance, render, afterRejection: true);
                return;
            }
            _body.Add(NativeTheme.Body(_busy
                ? _checkingSaveStatus
                    ? WizardStrings.Get("Creation.Completion.Checking", "Checking your last save…")
                    : _draftMode ? Copy("Draft.Saving", "Saving and reopening Creation…") : Copy("Saving", "Saving and opening Career…")
                : Copy("Unknown", "We haven’t confirmed whether your last changes were saved. Check save status to find out."), NativeTheme.Muted));
            if (!_busy && _outcomeLookupAllowed && operationOutcome == "outcome-unknown")
                AddAction(_footer, Copy("CheckResult", "Check save status"), "creation-completion-check-result",
                    () => _draftMode ? ApplyDraftAsync(recoveryOnly: true) : ApplyAsync(recoveryOnly: true), appearance, render);
            return;
        }
        var coldCustody = Coordinator.ReadColdCompletionCustodyState();
        _localHistoryUnavailable = coldCustody == RunnerSessionCoordinator.CompletionColdCustodyState.Unavailable
            || coldCustody == RunnerSessionCoordinator.CompletionColdCustodyState.Empty && AiRecoveryUnavailable();
        if (_localHistoryUnavailable)
        {
            var status = NativeTheme.Body(LocalHistoryUnavailableText, NativeTheme.Muted);
            status.AutomationId = "creation-completion-ai-local-history-unavailable";
            _body.Add(status);
            AddReturnToCreation(appearance, render);
            return;
        }
        if (coldCustody == RunnerSessionCoordinator.CompletionColdCustodyState.Retained)
        {
            _body.Add(NativeTheme.Body(Copy("Unknown", "We haven’t confirmed whether your last changes were saved. Check save status to find out.")));
            AddAction(_footer, Copy("CheckResult", "Check save status"), "creation-completion-cold-open",
                async () =>
                {
                    if (Coordinator.ReadColdCompletionCustodyState() == RunnerSessionCoordinator.CompletionColdCustodyState.Retained)
                        await Navigation.PushAsync(new CreationCompletionRecoveryPage(Coordinator));
                    else Refresh();
                }, appearance, render);
            return;
        }
        if (!Coordinator.Account.IsLinked)
        {
            _body.Add(NativeTheme.Body(Copy("Stale", "Your runner or account changed. Return to creation and open a fresh review.")));
            // A link can change before inputs load. Leave like system Back, without discarding or applying.
            AddReturnToCreation(appearance, render, requireUnlinked: true);
            return;
        }
        if (AiRoundCapacityReached() && Suggestions.Pending is null && !Suggestions.Recovering && _proposal is null
            && !HasUnresolvedHostedResult(_blockers))
        {
            var status = NativeTheme.Body(AiRoundCapacityText, NativeTheme.Muted);
            status.AutomationId = "creation-completion-ai-round-capacity";
            _body.Add(status);
            AddReturnToCreation(appearance, render);
            return;
        }
        if (_busy && _analysis is not null)
        {
            // Comparing hides the interactive choices. Keep the current explanation
            // above the footer until an alternative has actually been selected.
            if (_analysis.StarterSummary is { } renderSummary && !Suggestions.Recovering
                && Suggestions.Pending is null && !Coordinator.IsAccountAiDisabled && renderSummary() is { } summary)
                _body.Add(summary);
            AddReadProgress();
        }
        // Leaving an original check only cancels observation on this page.
        // Never offer discard or start a competing remote action during the read.
        if (_busy && Suggestions.Recovering && _analysis?.IndeterminateStatus is not null)
        {
            AddReturnToCreation(appearance, render, stopWaiting: true);
            return;
        }
        bool aiDisabled = OriginalRequestOnly && Coordinator.IsAccountAiDisabled;
        if (OriginalRequestOnly && (_proposal is null || aiDisabled)) AddReturnToCreation(appearance, render);
        else AddCancel(appearance, render);
        if (_busy && _analysis?.IndeterminateStatus is not null) return;
        if (aiDisabled && !Suggestions.HasOriginal)
        {
            if (HasUnresolvedHostedResult(_blockers)) AddBlockers(_blockers);
            else AddBlockers(["completion.ai-disabled"]);
            return;
        }
        RenderSourceRecovery(appearance, render);
        if (_accountLinkDisplay is not null) AddAccountLink(appearance, render);
        if (Suggestions.Pending is not null && !Suggestions.Recovering)
        {
            // Cancellation must bypass RunAsync's single-action gate while the
            // long-running AI action owns it, just like the existing Discard.
            Button stop = NativeTheme.SecondaryButton(Copy("Ai.Cancel", "Stop AI and check cancellation"));
            stop.AutomationId = "creation-completion-ai-cancel";
            stop.Clicked += async (_, _) =>
            {
                if (IsCurrentPage(appearance) && render == _render && !Suggestions.Recovering)
                    await RecoverAiAsync(cancel: true);
            };
            _footer.Add(stop);
        }
        if (aiDisabled && _proposal is not null)
        {
            // Status may have recovered a proposal. Keep custody and an exit,
            // without rendering suggested choices or offering Apply.
            if (!_busy && AiRecoveryCurrent() && Suggestions.HasOriginal && !Suggestions.Recovering)
                AddAction(_footer, Copy("Ai.Status", "Check original AI request"), "creation-completion-ai-status",
                    () => RecoverAiAsync(cancel: false), appearance, render);
            if (HasUnresolvedHostedResult(_blockers)) AddBlockers(_blockers);
            else AddBlockers(["completion.ai-disabled"]);
            return;
        }
        AddAttachedProposalStatus(appearance, render);
        if (!OriginalRequestOnly && AiRecoveryCurrent() && Suggestions.HasOriginal && !_busy && !Suggestions.Recovering
            && _proposal is null && !HasInvalidConfirmedQualityResponse()
            && Coordinator.CanResumeCreationCompletionAi())
            AddAction(_footer, Copy("Ai.ResumeOriginal", "Continue original request"), "creation-completion-ai-resume",
                () => RecoverAiAsync(cancel: false, resumeInterrupted: true), appearance, render);
        if (!OriginalRequestOnly && AiRecoveryCurrent() && Suggestions.HasOriginal && _proposal is null && !Coordinator.CanDiscardRecoveredCreationCompletionAi()
            && RenderQualityChoices(appearance, render)) return;
        if (Suggestions.HasOriginal && !_busy && _proposal is null)
        {
            bool settled = Coordinator.CanDiscardRecoveredCreationCompletionAi();
            _body.Add(NativeTheme.Body(settled
                ? Copy("Ai.SettledRetained", "The earlier request has finished. Its suggestions cannot be restored here. Discard them explicitly before planning again.")
                : Copy("Ai.Retained", "An earlier AI request is retained. Check its status; a new request will not be sent."), NativeTheme.Muted));
            if (settled)
                AddAction(_footer, OriginalRequestOnly ? Copy("Discard", "Discard suggestions")
                    : Copy("Ai.DiscardSettled", "Discard old suggestions and plan again"),
                    "creation-completion-ai-discard-settled", DiscardRecoveredAiAsync, appearance, render);
            AddAction(_footer, Copy("Ai.Status", "Check original AI request"), "creation-completion-ai-status",
                () => RecoverAiAsync(cancel: false), appearance, render);
            if (!settled)
                AddAction(_footer, Copy("Ai.Cancel", "Stop AI and check cancellation"), "creation-completion-ai-cancel",
                    () => RecoverAiAsync(cancel: true), appearance, render);
            AddBlockers(_blockers);
            return;
        }
        if (HasUnresolvedHostedResult(_blockers))
        {
            // Empty custody does not resolve missing feedback. Keep the guidance
            // visible without offering new choices or a pending Rigger review.
            AddBlockers(_blockers);
            return;
        }
        if (OriginalRequestOnly && _proposal is null)
        {
            if (_blockers.Count != 0) AddBlockers(_blockers);
            else _body.Add(NativeTheme.Body(Copy("Ai.NoOriginal", "There is no earlier request to check."), NativeTheme.Muted));
            return;
        }
        if (_display is null || !Supports(_display))
        {
            _body.Add(NativeTheme.Body(Copy("Unsupported", "Starter suggestions currently support SR5 Priority and Sum-to-Ten. Continue with this build method’s normal creation steps.")));
            return;
        }
        if (_inputs is null)
        {
            if (!_busy && _savedDraftInputs is { } savedInputs
                && Coordinator.IsCreationCompletionInputsCurrent(savedInputs))
            {
                RenderSavedDraftQualities(savedInputs);
                AddBlockers(_blockers);
                return;
            }
            if (_busy) _body.Add(NativeTheme.Body(CreationKarmaCopy.Loading, NativeTheme.Muted));
            else if (_missingPrerequisite is { } prerequisite)
                _body.Add(NativeTheme.Body(Coordinator.IsCreationPrerequisiteStateCurrent(prerequisite)
                    ? Copy("LoadBlocked", "Complete Build method first, then reopen these suggestions. Your existing choices are unchanged.")
                    : Copy("Stale", "Your runner or account changed. Return to creation and open a fresh review."), NativeTheme.Muted));
            else if (_preparationDeferredForRecovery)
            {
                // A retired custody observation cannot turn a deferred read into
                // a missing-input failure or authorize preparation for another runner.
                _body.Add(NativeTheme.Body(Copy("Stale", "Your runner or account changed. Return to creation and open a fresh review."), NativeTheme.Muted));
                AddBlockers(_blockers);
            }
            else AddBlockers(_blockers.Count == 0 ? [SuggestionsOpenFailed] : _blockers);
            return;
        }
        if (!InputsCurrent())
        {
            RetireAiRead();
            // Stale inputs cannot authorize Discard. Leave through navigation only
            // so the player can explicitly open a new, current review from Creation.
            _footer.Clear();
            AddReturnToCreation(appearance, render);
            if (_blockers.Contains(VehiclePreferenceChanged, StringComparer.Ordinal))
                AddBlockers([VehiclePreferenceChanged]);
            else
                _body.Add(NativeTheme.Body(Copy("Stale", "Your runner or account changed. Return to creation and open a fresh review."), NativeTheme.Danger));
            return;
        }
        if (_vehiclePreferenceReview is { } vehicleReview)
        {
            RenderVehiclePreference(vehicleReview, render);
            return;
        }
        if (_proposal is null)
        {
            RenderSavedDraftQualities(_inputs);
            _body.Add(NativeTheme.Body(Copy("Scope", "Starter suggestions can help you spend unused points and choose contacts, a lifestyle, basic supplies, a weapon and armor. Points or money may remain unspent, and some equipment and magic choices need manual review. Only Apply changes your character."), NativeTheme.Muted));
        }
        else
        {
            PrepareDraftGroups(_proposal);
            RenderStarterPlans(_proposal, appearance, render);
        }
        if (_inputs.Magic.SelectedTalent.Kind == CharacterCreationMagicResonanceKinds.MysticAdept)
        {
            Label boundary = NativeTheme.Body(CreationAllocationStrings.Get("Completion.MysticFoundation",
                "Suggestions are only a foundation. Review tradition and spells, and choose adept powers manually; this is not a complete Mystic Adept build."), NativeTheme.Muted);
            boundary.AutomationId = "creation-completion-mystic-foundation";
            _body.Add(boundary);
        }
        if (_review is not null)
        {
            if (_proposal is { } reviewed) _body.Add(PlayStyleSummary(reviewed.Intent.PlayStyle));
            RenderFinalReview(appearance, render);
            return;
        }
        RenderChoices(appearance, render);
        if (_proposal is null)
        {
            if (CanStartHostedRequest())
                AddAction(_footer, Copy("Preview", "Preview suggestions"), "creation-completion-ai-request",
                    BuildAiAsync, appearance, render);
        }
        else
        {
            RenderDraftGroups(_proposal, appearance, render);
            RenderProposal();
            AddDraftAction(appearance, render);
            if (_excludedGroups == StarterGroup.None) RenderCashAndReview(appearance, render);
        }
        AddBlockers(_blockers);
    }

    // Completion inputs retain the original stage receipts for rule/history checks.
    // The admitted composite baseline is the saved Finish choice, including later edits.
    private void RenderSavedDraftQualities(CharacterCreationCompletionReviewInputs inputs)
    {
        if (inputs.CompositeBaseline is not { } saved) return;
        var section = new VerticalStackLayout { Spacing = 6, AutomationId = "creation-completion-saved-qualities" };
        section.Add(NativeTheme.Eyebrow(Copy("Draft.SavedQualities", "Saved draft qualities")));
        if (saved.Selections.QualityOptionIds.Count == 0)
            section.Add(NativeTheme.Body(Copy("Draft.NoSavedQualities", "No chosen qualities.")));
        foreach (string id in saved.Selections.QualityOptionIds)
        {
            var matches = inputs.Lifestyles.Qualities.Authority.Options.Where(option => option.OptionId == id).Take(2).ToArray();
            string text = matches.Length == 1
                ? string.Format(CultureInfo.CurrentCulture, Copy("Draft.SavedQuality", "{0} · Rating {1}"), matches[0].Name, matches[0].Rating)
                : Copy("Draft.SavedQualityUnavailable", "A saved quality is unavailable in the current catalog.");
            var label = NativeTheme.Body(text);
            label.AutomationId = "creation-completion-saved-quality:" + id;
            section.Add(label);
        }
        _body.Add(section);
    }

    private void AddReadProgress()
    {
        Grid progress = new()
        {
            AutomationId = "creation-completion-read-busy",
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) },
            ColumnSpacing = 10, RowSpacing = 6
        };
        _analysisView = progress;
        _analysisSpinner = NativeTheme.WithColors(new ActivityIndicator
        {
            AutomationId = "creation-completion-read-progress", IsRunning = true,
            Color = NativeTheme.Text, WidthRequest = 24, HeightRequest = 24,
            VerticalOptions = LayoutOptions.Center
        }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
        progress.Add(_analysisSpinner);
        _analysisStatus = NativeTheme.Body(string.Empty);
        _analysisStatus.AutomationId = "creation-completion-read-status";
        _analysisStatus.VerticalOptions = LayoutOptions.Center;
        progress.Add(_analysisStatus, 1);
        _analysisBar = NativeTheme.WithColors(new ProgressBar
        {
            AutomationId = "creation-completion-stage-progress", ProgressColor = NativeTheme.Text,
            BackgroundColor = NativeTheme.Surface, HeightRequest = 6
        }, global::Microsoft.Maui.Controls.ProgressBar.ProgressColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
        progress.Add(_analysisBar, 0, 1);
        Grid.SetColumnSpan(_analysisBar, 2);
        _analysisCount = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _analysisCount.AutomationId = "creation-completion-stage-count";
        progress.Add(_analysisCount, 0, 2);
        Grid.SetColumnSpan(_analysisCount, 2);
        _footer.Add(progress);
        UpdateReadProgress();
    }

    private ReadAnalysis BeginReadAnalysis(CompletionAnalysisProgress initial, Func<bool> current,
        CancellationToken cancellationToken)
        => BeginProgress(new CompletionReadProgress(initial), current, cancellationToken);

    // Integration entry point for actual OODA/admitted transport events. Keep the
    // existing owner/input-generation predicate and token for the entire operation.
    private ReadAnalysis BeginRoundAnalysis(CompletionRoundProgress initial, Func<bool> current,
        CancellationToken cancellationToken)
        => BeginProgress(new CompletionReadProgress(initial), current, cancellationToken);

    private ReadAnalysis BeginProgress(CompletionReadProgress progress, Func<bool> current,
        CancellationToken cancellationToken)
    {
        EndReadAnalysis(_analysis);
        var analysis = new ReadAnalysis(progress);
        _analysis = analysis;
        var dispatcher = Dispatcher;
        analysis.Report = status => Dispatch(() => analysis.Progress.TryReport(status));
        analysis.ReportRound = status => Dispatch(() => analysis.Progress.TryReport(status));
        return analysis;

        void Dispatch(Func<bool> accept)
        {
            // Never capture UI authority on the worker thread. Recheck all of it
            // at dispatch time, including operation identity and the live owner.
            dispatcher.Dispatch(() =>
            {
                if (!ReferenceEquals(_analysis, analysis) || !_busy || !_visible || _leaving || _applyStarted
                    || cancellationToken.IsCancellationRequested || ReadToken.IsCancellationRequested || !current()
                    || !accept()) return;
                UpdateReadProgress(); // no Refresh: keep controls and cancel handlers attached
            });
        }
    }

    private void EndReadAnalysis(ReadAnalysis? analysis)
    {
        if (!ReferenceEquals(_analysis, analysis)) return;
        _analysis = null;
        DetachReadProgress();
    }

    private void DetachReadProgress()
    {
        if (_analysisSpinner is not null) _analysisSpinner.IsRunning = false;
        if (_analysisView is not null) _analysisView.IsVisible = false;
        _analysisView = null;
        _analysisSpinner = null;
        _analysisBar = null;
        _analysisStatus = _analysisCount = null;
    }

    private void UpdateReadProgress()
    {
        if (_analysis is not { Progress: var progress } || _analysisBar is null) return;
        string? indeterminateStatus = _analysis.IndeterminateStatus;
        _analysisBar.IsVisible = indeterminateStatus is null && progress.Fraction.HasValue;
        _analysisBar.Progress = progress.Fraction ?? 0;
        _analysisSpinner!.IsRunning = _analysisSpinner.IsVisible = indeterminateStatus is not null || progress.IsAnalyzing;
        _analysisStatus!.Text = indeterminateStatus ?? (progress.RoundProgress is { } round
            ? CompletionReadProgress.PhaseText(round.Phase)
            : progress.Deterministic is { } status ? AnalysisStageText(status.Stage) : string.Empty);
        _analysisCount!.IsVisible = indeterminateStatus is null;
        _analysisCount.Text = indeterminateStatus is null ? progress.CountText : string.Empty;
    }

    internal static string AnalysisStageText(CompletionAnalysisStage stage)
        => CreationAllocationStrings.Get("Completion.Progress." + stage, stage switch
        {
            CompletionAnalysisStage.LoadingChoices => "Loading choices and checking rules…",
            CompletionAnalysisStage.Prerequisites => "Checking build method prerequisites…",
            CompletionAnalysisStage.Archetype => "Analyzing your existing role…",
            CompletionAnalysisStage.PreparingChoices => "Preparing your choices and locks…",
            CompletionAnalysisStage.Skills => "Analyzing skill and group suggestions…",
            CompletionAnalysisStage.Magic => "Preparing magic and resonance suggestions…",
            CompletionAnalysisStage.Attributes => "Checking attribute allocations…",
            CompletionAnalysisStage.Contacts => "Checking contacts and their budgets…",
            CompletionAnalysisStage.RulesAndBudgets => "Checking skills, magic, qualities and budgets together…",
            CompletionAnalysisStage.Equipment => "Checking equipment and lifestyle options…",
            CompletionAnalysisStage.Karma => "Analyzing remaining Karma options…",
            CompletionAnalysisStage.FinalBudgets => "Checking the complete plan and final budgets…",
            CompletionAnalysisStage.PreparingReview => "Preparing your proposal review…",
            CompletionAnalysisStage.StartingCash => "Checking starting-cash terms…",
            CompletionAnalysisStage.FinalReview => "Checking final budgets and completion…",
            _ => "Checking your choices…"
        });

    internal static string? SuggestStarterLanguage(IReadOnlyList<CharacterCreationSkillCatalogEntry> catalog,
        string? hint, string deviceLanguage)
    {
        var local = hint?.Split(' ') ?? [];
        // For multilingual regions prefer the device language when it fits. The server
        // does not pick a skill or grant a native-language slot.
        var candidates = local.Contains(deviceLanguage, StringComparer.Ordinal)
            ? local.Prepend(deviceLanguage) : local.AsEnumerable();
        foreach (var tag in candidates.Append(deviceLanguage).Append("en").Distinct(StringComparer.Ordinal))
        {
            string? name = tag switch
            {
                "de" => "German", "en" => "English", "fr" => "French", "es" => "Spanish",
                "it" => "Italian", "pt" => "Portuguese", "pl" => "Polish", "da" => "Danish",
                "hr" => "Croatian", "bg" => "Bulgarian", "ja" => "Japanese", "ko" => "Korean",
                "th" => "Thai", "id" => "Indonesian", "ru" => "Russian", "tr" => "Turkish",
                "he" => "Hebrew", "fa" => "Persian", "zh" => "Mandarin", "yue" => "Cantonese",
                "hi" or "ur" => "Hindi-Urdu", "bn" => "Bengali", "pa" => "Punjabi", "ar" => "Arabic",
                "nl" => "Dutch", "lb" => "Luxembourgish", "sv" => "Swedish", "fi" => "Finnish",
                "nb" or "no" => "Norwegian", "el" => "Greek", "hu" => "Hungarian", "cs" => "Czech",
                _ => null
            };
            if (name is null) continue;
            var offered = catalog.Where(row => row.CanBeNativeLanguage
                && row.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if (offered.Length == 1) return offered[0].SourceSkillId;
        }
        return null;
    }

    internal static bool CanRetainLanguage(CharacterOverviewState? previous, CharacterOverviewState current,
        string? previousDigest, string? currentDigest) =>
        !string.IsNullOrEmpty(previousDigest) && previousDigest == currentDigest
        && previous?.DisplayOwnerContext is { IsValid: true } owner
        && previous.Session.OwnerContext == owner && current.DisplayOwnerContext == owner
        && current.Session.OwnerContext == owner
        && previous.WorkspaceId is not null && previous.WorkspaceId == current.WorkspaceId
        && previous.Session.ActiveWorkspaceId == previous.WorkspaceId
        && current.Session.ActiveWorkspaceId == current.WorkspaceId
        && previous.ContentRevision == current.ContentRevision && previous.SavedRevision == current.SavedRevision;

    private void RefreshSuggestedLanguage(CharacterCreationCompletionReviewInputs inputs)
    {
        if (_proposal is not null) return;
        var selected = inputs.CompositeBaseline?.Selections.SkillAllocations ?? inputs.Skills.Allocations;
        if (selected.Any(row => row.IsNativeLanguage))
        {
            _nativeLanguageId = null;
            _languagePickedByPlayer = false;
            return;
        }
        var catalog = inputs.Skills.Authority.KnowledgeSkills;
        // Never suggest converting a paid skill into a native slot.
        var available = catalog.Where(row => !selected.Any(skill =>
            skill.Kind == row.Kind && skill.SourceSkillId == row.SourceSkillId)).ToArray();
        if (_languagePickedByPlayer && available.Count(row => row.CanBeNativeLanguage && row.SourceSkillId == _nativeLanguageId) == 1)
            return;
        _languagePickedByPlayer = false;
        _nativeLanguageId = SuggestStarterLanguage(available, Coordinator.StarterLanguages,
            CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
    }

    private void RenderArchetypeChoice(long appearance, long render)
    {
        // The inferred identity belongs to the original inputs, not the current
        // suggestion style. Keep it available after the player tries another style.
        string[] archetypes = new[] { _archetypeId, _archetype?.ArchetypeId ?? _archetypeId, CompletionAssistantRules.GeneralSurvivor,
            CompletionAssistantRules.StreetSamurai, CompletionAssistantRules.Face, CompletionAssistantRules.Mage,
            CompletionAssistantRules.Decker, CompletionAssistantRules.Rigger }.Distinct(StringComparer.Ordinal).ToArray();
        Picker picker = NativeTheme.WithColors(new Picker()
        {
            Title = Copy("Archetype", "Archetype"), AutomationId = "creation-completion-archetype",
            ItemsSource = archetypes.Select(ArchetypeLabel).ToArray(), SelectedIndex = Array.IndexOf(archetypes, _archetypeId),
            TextColor = NativeTheme.Text, TitleColor = NativeTheme.Muted, BackgroundColor = NativeTheme.Surface
        }, global::Microsoft.Maui.Controls.Picker.TextColorProperty, global::Microsoft.Maui.Controls.Picker.TitleColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (!Current(appearance, render) || _busy || !ReferenceEquals(picker.Parent, _body) || picker.SelectedIndex < 0
                || picker.SelectedIndex >= archetypes.Length) return;
            _archetypeId = archetypes[picker.SelectedIndex];
            InvalidateProposal();
        };
        _body.Add(NativeTheme.FieldLabel(Copy("Archetype", "Archetype")));
        _body.Add(picker);
    }

    private void RenderChoices(long appearance, long render)
    {
        RenderArchetypeChoice(appearance, render);
        _body.Add(NativeTheme.Body(_archetype?.Confidence == CompletionArchetypeConfidence.NoEvidence
            ? Copy("Neutral", "No clear role yet: a general starter is selected. You can change it.")
            : Copy("Prefill", "Suggested from your current choices. You can change the archetype."), NativeTheme.Muted));
        RenderPrimarySkillPreference(appearance, render);
        RenderPlayStylePreference(appearance, render);
        if (CompletionRecommendationBuilder.GetRecommendationPack(_archetypeId) is null)
            _body.Add(NativeTheme.Body(Copy("NoPack", "This archetype has no starter suggestions yet. Keep your talent and continue manually, or choose another suggestion style."), NativeTheme.Danger));
        _body.Add(NativeTheme.Body(Copy("KeepChoices", "Your existing choices stay unchanged. Suggestions only fill choices you have not made yet."), NativeTheme.Muted));
        if (!(_inputs!.CompositeBaseline?.Selections.SkillAllocations ?? _inputs.Skills.Allocations)
            .Any(row => row.IsNativeLanguage))
        {
            var languages = _inputs.Skills.Authority.KnowledgeSkills.Where(row => row.CanBeNativeLanguage).ToArray();
            RefreshSuggestedLanguage(_inputs);
            _body.Add(NativeTheme.FieldLabel(CreationKarmaCopy.NativeLanguage));
            var language = NativeTheme.WithColors(new Picker
            {
                Title = CreationKarmaCopy.NativeLanguage,
                AutomationId = "creation-completion-native-language", TextColor = NativeTheme.Text,
                TitleColor = NativeTheme.Muted, BackgroundColor = NativeTheme.Surface,
                ItemsSource = languages.Select(row => SkillCatalogStrings.SkillName(row.Kind, row.SourceSkillId, row.Name)).ToArray(),
                SelectedIndex = Array.FindIndex(languages, row => row.SourceSkillId ==
                    (_proposal?.Request.Skills.NativeLanguageSourceId ?? _nativeLanguageId))
            }, global::Microsoft.Maui.Controls.Picker.TextColorProperty, global::Microsoft.Maui.Controls.Picker.TitleColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
            language.SelectedIndexChanged += (_, _) =>
            {
                if (!Current(appearance, render) || _busy || language.SelectedIndex < 0
                    || language.SelectedIndex >= languages.Length || !ReferenceEquals(language.Parent, _body)) return;
                _nativeLanguageId = languages[language.SelectedIndex].SourceSkillId;
                _languagePickedByPlayer = true;
                InvalidateProposal();
            };
            _body.Add(language);
        }
        RenderMagicIdentityChoice(CharacterCreationMagicResonanceKinds.Tradition,
            Copy("MagicTradition", "Tradition"), "creation-completion-tradition", _inputs.Magic.Selections.Tradition,
            _preferredTradition, value => _preferredTradition = value, appearance, render);
        RenderMagicIdentityChoice(CharacterCreationMagicResonanceKinds.Stream,
            Copy("MagicStream", "Stream"), "creation-completion-stream", _inputs.Magic.Selections.Stream,
            _preferredStream, value => _preferredStream = value, appearance, render);
    }

    private void RenderMagicIdentityChoice(string kind, string title, string automationId,
        CharacterCreationMagicResonanceOptionIdentity? original,
        CharacterCreationMagicResonanceOptionIdentity? preferred,
        Action<CharacterCreationMagicResonanceOptionIdentity> select, long appearance, long render)
    {
        if (original is not null)
        {
            Label retained = NativeTheme.Body(title + ": " + MagicOptionLabel(original)
                + " · " + Copy("Locked", "kept unchanged"), NativeTheme.Muted);
            retained.AutomationId = automationId + "-retained";
            _body.Add(retained);
            return;
        }
        var choices = CompletionRecommendationBuilder.GetMagicIdentityChoices(_inputs!, kind).ToArray();
        if (choices.Length == 0) return;
        // Initialize visibly before subscribing. Refreshes retain the player's
        // exact choice; a missing prior choice is never silently replaced.
        if (preferred is null)
        {
            preferred = choices[0].Identity;
            select(preferred);
        }
        var picker = CreateMagicIdentityPicker(title, automationId, choices.Select(option =>
            (option.Identity, MagicCatalogStrings.OptionName(option.Identity.Kind, option.Identity.SourceId, option.Name))).ToArray(),
            preferred, select, appearance, render);
        _body.Add(NativeTheme.FieldLabel(title));
        _body.Add(picker);
        _body.Add(NativeTheme.Body(Copy("MagicChoiceHelp",
            "You can change this suggestion before previewing. Saved magic choices stay unchanged."), NativeTheme.Muted));
    }

    private Picker CreateMagicIdentityPicker(string title, string automationId,
        (CharacterCreationMagicResonanceOptionIdentity Identity, string Label)[] choices,
        CharacterCreationMagicResonanceOptionIdentity preferred,
        Action<CharacterCreationMagicResonanceOptionIdentity> select, long appearance, long render)
    {
        Picker picker = NativeTheme.WithColors(new Picker()
        {
            Title = title, AutomationId = automationId,
            ItemsSource = choices.Select(option => option.Label).ToArray(),
            SelectedIndex = Array.FindIndex(choices, option => option.Identity == preferred),
            TextColor = NativeTheme.Text, TitleColor = NativeTheme.Muted, BackgroundColor = NativeTheme.Surface
        }, global::Microsoft.Maui.Controls.Picker.TextColorProperty, global::Microsoft.Maui.Controls.Picker.TitleColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
        picker.SelectedIndexChanged += (_, _) =>
        {
            // A detached or canceled control must not edit a future preference or
            // consult authority after this presentation has been retired.
            if (!ReferenceEquals(picker.Parent, _body) || !picker.IsEnabled || _busy || _leaving
                || _confirming || _discarding || _applyStarted || ReadToken.IsCancellationRequested
                || HasUnresolvedHostedResult(_blockers) || !Current(appearance, render) || picker.SelectedIndex < 0
                || picker.SelectedIndex >= choices.Length) return;
            select(choices[picker.SelectedIndex].Identity);
            InvalidateProposal();
        };
        return picker;
    }

    private bool ProposalCurrent(CompletionAssistantProposal proposal)
        => ReferenceEquals(_proposal, proposal) && InputsCurrent()
           && Coordinator.IsCreationCompletionProposalCurrent(proposal);

    private void RetireStaleProposal(long appearance)
    {
        if (_applyStarted || !IsCurrentPage(appearance) || _proposal is not { } proposal
            || ProposalCurrent(proposal)) return;
        // Renewed metadata alone need not retire Core authority. When authority
        // is stale, retire only this page's presentation; keep original custody
        // for explicit recovery and never clear a newer, current proposal.
        _proposal = _proposalNeedingStatus = null;
        _groupProposal = null;
        _excludedGroups = StarterGroup.None;
        _review = null;
        _draftReview = null;
        _roll = string.Empty;
        _cashSources = [];
        _cashDigest = null;
        _blockers = ["completion.android.original-recovery-required"];
    }

    private void InvalidateProposal()
    {
        // A stale choice control cannot resolve the outcome of an earlier request.
        if (_applyStarted || HasUnresolvedHostedResult(_blockers)) return;
        RetireAiRead();
        if (_proposal is { } proposal) Coordinator.DiscardCreationCompletion(proposal);
        _inputVersion++;
        _groupProposal = null;
        _excludedGroups = StarterGroup.None;
        _proposal = _proposalNeedingStatus = null;
        _review = null;
        _draftReview = null;
        _roll = string.Empty;
        _blockers = [];
        Refresh();
    }

    private async Task BuildAiAsync()
    {
        if (!CanStartHostedRequest() || _vehiclePreferenceReview is not null) return;
        if (!Coordinator.Account.IsLinked)
        {
            _blockers = ["completion.android.link-required"];
            Refresh();
            return;
        }
        long appearance = CaptureAppearanceGeneration(), version = _inputVersion;
        _busy = true;
        var loading = BeginReadAnalysis(new(CompletionAnalysisStage.LoadingChoices, 0, 1),
            () => CurrentInput(appearance, version), ReadToken);
        Refresh();
        try
        {
            var loaded = await Coordinator.LoadCreationCompletionPolicyInputsAsync(ReadToken);
            if (!CurrentInput(appearance, version)) return;
            if (loaded.Value is not { } inputs)
            {
                _blockers = loaded.Blockers.Count == 0 ? [SuggestionInputsUnverified] : loaded.Blockers;
                return;
            }
            _inputs = inputs;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (CurrentInput(appearance, version)) _blockers = [SuggestionInputsUnverified];
            return;
        }
        finally
        {
            EndReadAnalysis(loading);
            if (IsCurrentAppearanceGeneration(appearance)) { _busy = false; Refresh(); }
        }
        if (!CanStartHostedRequest() || !CurrentInput(appearance, version)) return;
        if (_archetypeId == CompletionAssistantRules.Rigger)
        {
            if (_display is not { } display || _inputs is not { } inputs) return;
            var review = new VehiclePreferenceReview(display, inputs, appearance, version, _archetypeId);
            // Refresh validates the review and explains any incompatible change.
            _vehiclePreferenceReview = review;
            Refresh();
            return;
        }
        await RequestSuggestionsAsync();
    }

    private void RetireAiRead()
    {
        _vehiclePreferenceReview = null;
        Coordinator.RetireCreationCompletionAdvice();
        // Page retirement only cancels local work. Remote Stop needs an explicit gesture.
        Suggestions.Pending?.Cancel();
    }

    // Roster refresh renews the session. Selection generation still fences A -> B -> A.
    private bool CompletionRunnerCurrent(CharacterOverviewState display)
        => Coordinator.SaveFeedbackContext.Selection == _completionSelectionGeneration
           && display.Session.OwnerContext == display.DisplayOwnerContext
           && display.Session.ActiveWorkspaceId == display.WorkspaceId
           && Coordinator.State.Session.ActiveWorkspaceId == display.WorkspaceId
           && Coordinator.IsCreationCompletionRecoveryOwnerCurrent(display);

    // Custody belongs to the original owner/session/runner, not to profile-bound
    // proposal inputs. Hydration may retire those inputs without retiring recovery.
    private bool AiRecoveryReadScopeCurrent(CharacterOverviewState display, long appearance)
        => _visible && IsCurrentAppearanceGeneration(appearance)
           && !_leaving && !_applyStarted && !ReadToken.IsCancellationRequested
           && ReferenceEquals(_display, display) && Coordinator.Account.IsLinked
           && CompletionRunnerCurrent(display);

    private bool AiRecoveryScopeCurrent(CharacterOverviewState display, long appearance)
        => IsCurrentPage(appearance) && AiRecoveryReadScopeCurrent(display, appearance);

    private bool AiRecoveryObservationCurrent()
        => Suggestions.Observed is { } observed
           && AiRecoveryScopeCurrent(observed.Display, observed.Appearance);

    private bool AiRecoveryCurrent()
        => AiRecoveryObservationCurrent() && Suggestions.Observed?.State != RunnerSessionCoordinator.CompletionAiCustodyState.Unavailable;

    private bool AiRecoveryUnavailable()
        => AiRecoveryObservationCurrent() && Suggestions.Observed?.State == RunnerSessionCoordinator.CompletionAiCustodyState.Unavailable;

    private bool CanCheckAttachedProposalStatus(CompletionAssistantProposal proposal)
        => ReferenceEquals(_proposal, proposal) && ReferenceEquals(_proposalNeedingStatus, proposal)
           && !_busy && !_confirming && !_discarding && Suggestions.Pending is null && !Suggestions.Recovering
           && AiRecoveryCurrent() && Suggestions.HasOriginal && Navigation.ModalStack.Count == 0;

    private void AddAttachedProposalStatus(long appearance, long render)
    {
        if (_proposal is not { } proposal || !CanCheckAttachedProposalStatus(proposal)) return;
        // A failed review does not retire the original. Recheck this exact
        // presentation and custody at the gesture; recovery rereads custody.
        AddAction(_footer, Copy("Ai.Status", "Check original AI request"), "creation-completion-ai-status",
            () => CanCheckAttachedProposalStatus(proposal) ? RecoverAiAsync(cancel: false) : Task.CompletedTask,
            appearance, render);
    }

    private Task<bool> RefreshAiRecoveryAsync(CharacterOverviewState display, long appearance,
        CancellationToken cancellationToken)
        => Suggestions.ReadAsync(Coordinator, display, appearance,
            () => AiRecoveryScopeCurrent(display, appearance), cancellationToken);

    private async Task DiscardRecoveredAiAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (!AiRecoveryCurrent() || !Suggestions.HasOriginal || _display is not { } display || _busy
            || !Coordinator.CanDiscardRecoveredCreationCompletionAi()) return;
        if (!Suggestions.StartRecovery()) return;
        _busy = true;
        ++_inputVersion;
        RetireAiRead();
        Refresh();
        try
        {
            bool Current() => AiRecoveryScopeCurrent(display, appearance);
            await RefreshAiRecoveryAsync(display, appearance, ReadToken);
            if (!Current() || !AiRecoveryCurrent() || !Suggestions.HasOriginal) return;
            bool retired = await Coordinator.DiscardRecoveredCreationCompletionAiAsync(Current, ReadToken);
            if (!Current()) return;
            _blockers = retired ? [] : ["completion.android.original-recovery-required"];
            if (retired) { Suggestions.ForgetObservation(); _qualityDraft = null; }
            await RefreshAiRecoveryAsync(display, appearance, ReadToken);
            if (retired && Current() && AiRecoveryCurrent() && !Suggestions.HasOriginal)
                await PrepareForAppearanceRefreshAsync(ReadToken);
        }
        catch (OperationCanceledException) { }
        finally
        {
            Suggestions.EndRecovery();
            if (IsCurrentAppearanceGeneration(appearance)) { _busy = false; Refresh(); }
        }
    }

    private async Task RecoverAiAsync(bool cancel, bool resumeInterrupted = false)
    {
        long appearance = CaptureAppearanceGeneration();
        if (_display is not { } display || !AiRecoveryScopeCurrent(display, appearance)
            || AiRecoveryUnavailable() || !AiRecoveryCurrent() && Suggestions.Pending is null) return;
        var cancelAttempt = cancel ? Suggestions.Pending?.Attempt : null;
        if (!Suggestions.StartRecovery()) return;
        long version = ++_inputVersion;
        long selection = _completionSelectionGeneration;
        var token = ReadToken;
        bool Current() => version == _inputVersion && !token.IsCancellationRequested
            && AiRecoveryScopeCurrent(display, appearance);
        // The coordinator evaluates this guard off the UI thread after waiting
        // for Send's gate; never read controls or revive a switched-away runner.
        bool RecoveryCurrent() => !token.IsCancellationRequested
            && Interlocked.Read(ref _inputVersion) == version
            && Coordinator.SaveFeedbackContext.Selection == selection;
        RetireAiRead();
        if (_proposal is { } proposal) Coordinator.DiscardCreationCompletion(proposal);
        _groupProposal = null;
        _excludedGroups = StarterGroup.None;
        _proposal = _proposalNeedingStatus = null; _review = null; _draftReview = null;
        _busy = true;
        var analysis = BeginRoundAnalysis(new(CompletionRoundPhase.Reconciling, 0, 0),
            Current, ReadToken);
        if (!cancel && !resumeInterrupted)
            analysis.IndeterminateStatus = Copy("Ai.CheckingOriginal",
                "Checking the original request and reviewing its suggestions. This may take a while…");
        Refresh();
        try
        {
            await RefreshAiRecoveryAsync(display, appearance, token);
            // Send can publish custody after this Empty snapshot was taken. Only
            // its explicit Stop may recheck under the gate, for that exact attempt.
            if (!Current() || !AiRecoveryCurrent()) return;
            if (!Suggestions.HasOriginal && cancelAttempt is null)
            {
                if (_preparationDeferredForRecovery) await PrepareForAppearanceRefreshAsync(token);
                return;
            }
            // Recovery may hydrate the runner or replace its signed quality quote.
            // Old page inputs cannot authorize the recovered result, even if current.
            _preparationDeferredForRecovery = true;
            _inputs = null;
            _savedDraftInputs = null;
            var result = await Coordinator.RecoverCreationCompletionAiAsync(cancel, token, resumeInterrupted,
                cancelAttempt, RecoveryCurrent);
            if (!Current()) return;
            _blockers = result.Blockers;
            if ((result.Value is not null || Coordinator.CreationCompletionQualitySnapshot() is not null)
                && await RefreshRecoveredInputsAsync(display, Current, token)
                && result.Value is { } recoveredProposal)
                await AdoptQualityProposalAsync(recoveredProposal,
                    () => Current() && CurrentInput(appearance, version), token);
            if (Current())
            {
                await RefreshAiRecoveryAsync(display, appearance, token);
                if (Current() && AiRecoveryCurrent() && !Suggestions.HasOriginal && _proposal is null)
                    await PrepareForAppearanceRefreshAsync(token);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            EndReadAnalysis(analysis);
            Suggestions.EndRecovery();
            if (IsCurrentAppearanceGeneration(appearance)) { _busy = false; Refresh(); }
        }
    }

    private async Task RequestSuggestionsAsync(VehiclePreferenceReview? vehicleReview = null,
        CharacterCreationVehicleRequirements? vehicleRequirements = null)
    {
        if (!CanStartHostedRequest() || _inputs is not { } inputs
            || _display is not { } display || display.DisplayOwnerContext is not { } owner) return;
        if (!PrimarySkillPreferenceCurrent(inputs) || !PlayStylePreferenceCurrent())
        {
            _blockers = ["completion.ooda.stale"];
            Refresh();
            return;
        }
        // Only the current, explicitly accepted review (including Skip/null) can
        // authorize a new Rigger request. Consume it before any asynchronous work.
        if (_archetypeId == CompletionAssistantRules.Rigger)
        {
            if (vehicleReview is null || !ReferenceEquals(_vehiclePreferenceReview, vehicleReview)
                || !VehiclePreferenceCurrent(vehicleReview) || vehicleRequirements is not null && !vehicleRequirements.IsValid()) return;
        }
        else if (vehicleReview is not null || vehicleRequirements is not null) return;
        _vehiclePreferenceReview = null;
        long appearance = CaptureAppearanceGeneration(), version = _inputVersion;
        var intent = await ConfirmHostedRequestAsync(inputs, () => CreateBuildIntent(inputs, owner, vehicleRequirements),
            appearance, version);
        if (intent is null)
        {
            // Nothing was dispatched. Only restore editable values, never the
            // old consent or its controls. An account/selection change retires both.
            if (vehicleReview is not null && CanStartHostedRequest() && VehiclePreferenceCurrent(vehicleReview))
            {
                _vehiclePreferenceReview = vehicleReview;
                Refresh();
            }
            else if (vehicleReview is not null && IsCurrentPage(appearance) && !VehiclePreferenceCurrent(vehicleReview))
            {
                ReportVehiclePreferenceChanged();
                Refresh();
            }
            return;
        }
        if (!CanStartHostedRequest()) return;
        var send = Suggestions.StartSend(ReadToken);
        if (send is null) return;
        _busy = true;
        CancellationToken readToken = send.Token;
        long selection = _completionSelectionGeneration;
        // Worker guard reads only a token and an atomic generation. UI dispatch
        // separately checks appearance/controls before publishing any result.
        bool WorkerPageCurrent() => !readToken.IsCancellationRequested && Interlocked.Read(ref _inputVersion) == version
            && Coordinator.SaveFeedbackContext.Selection == selection;
        var analysis = BeginRoundAnalysis(new(CompletionRoundPhase.Waiting, 0, 0),
            () => CurrentInput(appearance, version), readToken);
        Refresh();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var observations = new List<PreviewObservation>();
        PreviewObservations = observations;
        bool validatingProposal = false;
        bool previewFailed = false;
        try
        {
            Observe("proposal-start");
            var result = await Coordinator.BuildCreationCompletionAiProposalAsync(inputs, intent, true,
                WorkerPageCurrent, analysis.ReportRound, readToken, send.Attempt);
            Observe("proposal-returned", result.Outcome);
            readToken.ThrowIfCancellationRequested();
            if (!CurrentInput(appearance, version)
                || result.Value is { } candidate && !Coordinator.IsCreationCompletionProposalCurrent(candidate)) return;
            _proposal = result.Value;
            _proposalNeedingStatus = null;
            // Missing feedback says nothing about dispatch or whether another
            // Send is safe. Recovery below supplies only its existing custody read.
            _blockers = _proposal is null && result.Blockers.Count == 0
                ? [HostedRequestResultUnavailable] : RequiredProposalBlockers(_proposal, result.Blockers);
            _roll = string.Empty;
            // Retire the previous proposal's terms before the next authority
            // read. An exception/cancellation must not make stale cash reviewable.
            var candidateCashSources = _cashSources;
            _cashSources = [];
            _cashDigest = null;
            _draftReview = null;
            if (_proposal is { } proposal)
            {
                validatingProposal = true;
                analysis.Progress.BeginProposalReview();
                UpdateReadProgress();
                await Task.Yield();
                readToken.ThrowIfCancellationRequested();
                if (!CurrentInput(appearance, version) || !ProposalCurrent(proposal)) return;
                // Draft review is independent of cash, carryover and Career readiness.
                Observe("draft-review-start");
                var draft = await Coordinator.ReviewCreationCompletionDraftAsync(proposal, readToken);
                Observe("draft-review-returned", draft.Outcome);
                readToken.ThrowIfCancellationRequested();
                if (!CurrentInput(appearance, version) || !ProposalCurrent(proposal)) return;
                _draftReview = draft is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } reviewedDraft, Blockers.Count: 0 }
                    && Coordinator.IsCreationCompletionDraftReviewCurrent(reviewedDraft) ? reviewedDraft : null;
                if (_draftReview is null)
                {
                    _proposalNeedingStatus = proposal;
                    _blockers = [.. _blockers, .. draft.Blockers];
                    // The original-account authority refusal also ends cash review.
                    if (draft.Blockers.Contains(CharacterCreationCampaignExecutionContext.Blocker, StringComparer.Ordinal)
                        || draft.Blockers.Contains("completion.android.campaign-expired", StringComparer.Ordinal)) return;
                }
                // A suggested home is not saved yet. Read its genuine source
                // terms through the admitted proposal, never use the original
                // Street fallback or construct an authority from display values.
                Observe("cash-start");
                analysis.Report(new(CompletionAnalysisStage.StartingCash, 1, 2));
                readToken.ThrowIfCancellationRequested();
                if (!CurrentInput(appearance, version) || !ProposalCurrent(proposal)) return;
                if (TryReuseDraftStartingCash(candidateCashSources))
                {
                    Observe("cash-reused", CharacterCreationFoundationOutcomes.Success);
                    Observe("cash-returned", CharacterCreationFoundationOutcomes.Success);
                }
                else
                {
                    var cash = await Coordinator.LoadCreationCompletionStartingCashAsync(proposal, readToken);
                    Observe("cash-returned", cash.Outcome);
                    readToken.ThrowIfCancellationRequested();
                    if (!CurrentInput(appearance, version) || !ProposalCurrent(proposal)) return;
                    if (cash is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } source, Blockers.Count: 0 })
                        AdoptStartingCashSource(source, candidateCashSources);
                    else
                    {
                        _proposalNeedingStatus = proposal;
                        _blockers = [.. _blockers, .. cash.Blockers];
                    }
                }
            }
        }
        catch (OperationCanceledException) { Observe("canceled"); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Observe("failed", error.GetType().FullName);
            previewFailed = true;
        }
        finally
        {
            // Stale inputs and request cancellation still leave original custody.
            // Use this appearance's lifetime, never replay or admit the stale proposal.
            // Explicit recovery owns its custody reads while canceling Send; cleanup
            // must not supersede that read and prevent the requested cancellation.
            if (!Suggestions.Recovering) await RefreshAiRecoveryAsync(display, appearance, ReadToken);
            if (previewFailed && !readToken.IsCancellationRequested && CurrentInput(appearance, version))
            {
                if (validatingProposal) _proposalNeedingStatus = _proposal;
                _blockers = validatingProposal ? [SuggestionValidationFailed]
                    : [HostedRequestResultUnavailable];
            }
            EndReadAnalysis(analysis);
            Suggestions.EndSend(send);
            if (IsCurrentAppearanceGeneration(appearance))
            {
                if (!Suggestions.Recovering) _busy = false;
                Refresh();
            }
            Observe("callback-finished");
        }
        void Observe(string stage, string? outcome = null)
            => observations.Add(new(stage, clock.ElapsedMilliseconds, outcome));
    }

    private bool TryReuseDraftStartingCash(CharacterCreationStartingNuyenSource[] candidateCashSources)
    {
        if (_excludedGroups != StarterGroup.None || _draftReview is not { } draft
            || !Coordinator.IsCreationCompletionDraftReviewCurrent(draft)
            || Coordinator.GetCreationCompletionDraftStartingCash(draft) is not { } source) return false;
        AdoptStartingCashSource(source, candidateCashSources);
        return true;
    }

    private void AdoptStartingCashSource(CharacterCreationStartingNuyenSource source,
        CharacterCreationStartingNuyenSource[] candidateCashSources)
    {
        _cashSources = candidateCashSources.Any(row => row.AuthorityDigest == source.AuthorityDigest)
            ? candidateCashSources.Select(row => row.AuthorityDigest == source.AuthorityDigest ? source : row).ToArray()
            : [source];
        _cashDigest = source.AuthorityDigest;
    }

    private void RenderProposal()
    {
        // A selected draft has its own projection. Never show the original quote or
        // a proposed rating as the result of a different (or still unchecked) plan.
        var selectedReview = SelectedStarterReview;
        if (_excludedGroups != StarterGroup.None && selectedReview is null) return;
        _body.Add(NativeTheme.Eyebrow(Copy("Proposal", "Proposed ratings")));
        if (_proposal!.Request.Skills.ConcentrateActiveSkills)
            _body.Add(NativeTheme.Body(Copy("Draft.SkillPolicy", "New active skill points go to full ratings first. A single rank can unlock a trained-only skill."), NativeTheme.Muted));
        foreach (var suggestion in _proposal!.Suggestions)
        {
            if (!Includes(suggestion.Choice.Domain == CompletionChoiceDomain.Attribute
                    ? StarterGroup.Attributes : StarterGroup.Skills)) continue;
            string label = SuggestionLabel(suggestion.Choice);
            if (_excludedGroups != StarterGroup.None)
            {
                if (SelectedRating(selectedReview!, suggestion.Choice) is int rating && rating > 0)
                    _body.Add(NativeTheme.Metric(label, Number(rating)));
                continue;
            }
            string actual = suggestion.EvaluatedRating?.ToString(CultureInfo.CurrentCulture) ?? "—";
            if (_proposal.FillsRemainingResources)
            {
                if (suggestion.EvaluatedRating is > 0 && suggestion.State is
                        CompletionSuggestionState.TargetMet or CompletionSuggestionState.TargetUnmet)
                    _body.Add(NativeTheme.Metric(label, actual));
                continue;
            }
            string state = suggestion.State switch
            {
                CompletionSuggestionState.TargetMet => Copy("Met", "target met"),
                CompletionSuggestionState.Locked or CompletionSuggestionState.Excluded => Copy("Locked", "kept unchanged"),
                CompletionSuggestionState.SourceUnavailable => Copy("Unavailable", "source unavailable"),
                CompletionSuggestionState.TargetUnmet => Copy("Unmet", "target not reached"),
                _ => Copy("NotEvaluated", "not evaluated")
            };
            _body.Add(NativeTheme.Body(CreationFlowStrings.Format("Completion.Rating", "{0}: proposed {1}, target {2} · {3}",
                label, actual, suggestion.TargetRating, state)));
        }
        RenderMagicProposal();
        if (Includes(StarterGroup.Qualities)) RenderKarmaQualityProposal();
        if (Includes(StarterGroup.Skills)) RenderKarmaSkillProposal();
        RenderResourceProposal();
        RenderLoadoutProposal();
        if (_excludedGroups == StarterGroup.None) RenderOptionalAttributeKarmaGoals();
        if (_excludedGroups != StarterGroup.None)
        {
            if (selectedReview?.Balances is { } updated)
            {
                _body.Add(NativeTheme.Metric(Copy("KarmaBefore", "Remaining Karma"), Number(updated.RemainingCreationKarma)));
                _body.Add(NativeTheme.Metric(Copy("NuyenBefore", "Remaining nuyen"), Number(updated.RemainingNuyen)));
            }
            return;
        }
        _body.Add(NativeTheme.Eyebrow(Copy("Remaining", "Still needs attention")));
        foreach (var task in VisibleRemainingTasks(_proposal))
            _body.Add(NativeTheme.Body(RemainingTask(task), NativeTheme.Muted));
        if (_proposal.Evaluation.Value?.Review.Balances is { } balance)
        {
            _body.Add(NativeTheme.Metric(Copy("KarmaBefore", "Creation Karma remaining"), Number(balance.RemainingCreationKarma)));
            if (balance.RemainingCreationKarma is > 0
                && _proposal.Coverage.FirstOrDefault(row => row.Category == "karma-remaining") is { } remainder)
            {
                Label explanation = NativeTheme.Body(KarmaExplanation(remainder.ExplanationKey), NativeTheme.Muted);
                explanation.AutomationId = "creation-completion-karma-remainder";
                _body.Add(explanation);
            }
            _body.Add(NativeTheme.Metric(Copy("NuyenBefore", "Creation nuyen remaining"), Number(balance.RemainingNuyen)));
        }
    }

    private void RenderKarmaQualityProposal()
    {
        if (_inputs is not { } inputs || _proposal is not { } proposal) return;
        var qualities = SelectedStarterReview?.UpstreamBudget?.Qualities.Qualities;
        VerticalStackLayout changes = new() { AutomationId = "creation-completion-quality-changes", Spacing = 6 };
        var savedIds = RunnerSessionCoordinator.RetainedCompletionQualityIds(inputs);
        var retained = savedIds.ToHashSet(StringComparer.Ordinal);
        if (qualities is null)
        {
            // Missing combined review does not erase captured selections. Catalog
            // prices are base costs only; they cannot establish the net budget.
            var authority = inputs.Lifestyles.Qualities.Authority;
            var requested = SelectedStarterReview?.Request.Selections.QualityOptionIds ?? proposal.Request.QualityOptionIds;
            foreach (bool kept in new[] { true, false })
            {
                var ids = requested.Where(id => retained.Contains(id) == kept)
                    .Distinct(StringComparer.Ordinal).ToArray();
                var grants = kept && authority.IsAuthoritative ? authority.GrantedQualities : [];
                if (ids.Length == 0 && grants.Count == 0) continue;
                changes.Add(NativeTheme.Eyebrow(kept
                    ? Copy("Karma.KeptQualities", "Kept qualities")
                    : Copy("Karma.Qualities", "Proposed qualities")));
                foreach (string id in ids)
                {
                    var matches = authority.Options.Where(row => row.OptionId == id).Take(2).ToArray();
                    var option = authority.IsAuthoritative && matches.Length == 1 && matches[0].SourceAnchorIds.Count > 0
                        ? matches[0] : null;
                    AddQuality(option?.SourceId, option?.Name ?? Copy("UnknownQuality", "Unavailable quality"),
                        option is null ? null : option.CountsAgainstKarma ? option.KarmaCost : 0, kept);
                }
                foreach (var grant in grants)
                    AddQuality(grant.SourceId, grant.Name, grant.CountsAgainstKarma ? grant.KarmaCost : 0, kept: true);
            }
            if (changes.Children.Count == 0) return;
            Label unavailable = NativeTheme.Body(Copy("Karma.QualityTotalUnavailable",
                "Total quality Karma cost is unavailable until the selections can be reviewed."), NativeTheme.Muted);
            unavailable.AutomationId = "creation-completion-quality-total-unavailable";
            changes.Add(unavailable);
            _body.Add(changes);
            return;
        }
        foreach (bool kept in new[] { true, false })
        {
            var rows = qualities.Selections.Where(row => retained.Contains(row.OptionId) == kept).ToArray();
            if (rows.Length == 0 && (!kept || qualities.GrantedQualities.Count == 0)) continue;
            changes.Add(NativeTheme.Eyebrow(kept
                ? Copy("Karma.KeptQualities", "Kept qualities")
                : Copy("Karma.Qualities", "Proposed qualities")));
            foreach (var option in rows)
            {
                AddQuality(option.SourceId, option.Name, option.CountsAgainstKarma ? option.KarmaCost : 0, kept);
                if (kept) continue;
                var reason = _proposal.Coverage.FirstOrDefault(row => row.Category == "karma-quality-" + option.SourceId);
                if (reason is not null) changes.Add(NativeTheme.Body(KarmaExplanation(reason.ExplanationKey), NativeTheme.Muted));
            }
            if (kept)
                foreach (var grant in qualities.GrantedQualities)
                    AddQuality(grant.SourceId, grant.Name, grant.CountsAgainstKarma ? grant.KarmaCost : 0, kept: true);
        }
        if (changes.Children.Count == 0) return;
        // Base source costs above stay distinct from the exact policy-priced
        // total, which includes the active quality limits and rebates.
        int totalCost = inputs.Lifestyles.Qualities.Binding.CreationKarmaTotal
            - qualities.ProposedAttributeKarmaUsed - qualities.KarmaRemaining;
        changes.Add(NativeTheme.Metric(Copy("Review.QualityKarma", "Quality Karma after limits and rebates"), Number(totalCost)));
        _body.Add(changes);

        void AddQuality(Guid? sourceId, string fallbackName, int? cost, bool kept)
        {
            Label name = NativeTheme.Body(SafeReviewName(sourceId is { } knownSource
                ? QualityCatalogStrings.Name(knownSource, fallbackName) : fallbackName));
            name.AutomationId = kept ? "creation-completion-kept-quality" : "creation-completion-proposed-quality";
            changes.Add(name);
            Label karma = NativeTheme.Body(cost is { } knownCost
                ? string.Format(CultureInfo.CurrentCulture, Copy("Karma.QualityBaseCost", "Base Karma cost: {0}"), Number(knownCost))
                : Copy("Karma.QualityCostUnavailable", "Karma cost unavailable"), NativeTheme.Muted);
            karma.AutomationId = "creation-completion-quality-karma-cost";
            changes.Add(karma);
        }
    }

    private void RenderKarmaSkillProposal()
    {
        if (_inputs is not { } inputs) return;
        var review = SelectedStarterReview;
        IReadOnlyList<FinalReviewRow> rows = review is null ? [] :
            SkillKarmaPurchaseRows(inputs, review, review.Request.Selections.SkillKarmaPurchases);
        bool unavailable = inputs.Skills.KarmaPurchasePolicy is null || review?.Skills is null;
        bool limited = _proposal?.Coverage.Any(row => row.Category == "karma-skills" && row.CoreBlockers.Count > 0) == true;
        if (rows.Count == 0 && !unavailable && !limited) return;
        _body.Add(NativeTheme.Eyebrow(Copy("Karma.Skills", "Proposed skill Karma purchases")));
        VerticalStackLayout changes = new() { AutomationId = "creation-completion-skill-karma-changes", Spacing = 6 };
        foreach (var row in rows)
        {
            Label detail = NativeTheme.Body(row.Label + ": " + row.Value);
            detail.AutomationId = "creation-completion-proposed-skill-karma";
            changes.Add(detail);
        }
        if (unavailable || limited)
            changes.Add(NativeTheme.Body(unavailable
                ? Copy("Karma.SkillsUnavailable", "Skill Karma purchase authority is unavailable. No purchase can be quoted from these inputs.")
                : Copy("Karma.SkillsLimited", "Some skill purchases could not be quoted. Only reviewed purchases are shown; existing choices stay unchanged."), NativeTheme.Muted));
        _body.Add(changes);
    }

    // Display only: consume the combined Core review, never price a purchase or
    // infer a specialization from the first catalog option. Null is unavailable.
    internal static IReadOnlyList<FinalReviewRow> SkillKarmaPurchaseRows(
        CharacterCreationCompletionReviewInputs inputs, CharacterCreationCompletionPlan plan)
        => SkillKarmaPurchaseRows(inputs, plan.Review, plan.Selections.SkillKarmaPurchases);

    private static IReadOnlyList<FinalReviewRow> SkillKarmaPurchaseRows(
        CharacterCreationCompletionReviewInputs inputs, CharacterCreationCompletionReview review,
        IReadOnlyList<CharacterCreationSkillKarmaPurchase>? purchases)
        => (purchases ?? []).Select(purchase =>
        {
            var skill = ReviewedSkillKarmaPurchase(inputs, review, purchase);
            return new FinalReviewRow(Copy("Review.Skills", "Skills and languages"),
                skill is null ? Copy("UnknownSkill", "Unavailable skill") : SkillKarmaName(skill),
                skill is null ? Copy("Karma.PurchaseUnavailable", "The exact skill purchase and its Karma cost could not be reviewed.")
                    : SkillKarmaDetails(skill) + " · " + CreationFlowStrings.Format("Completion.Karma.SkillCost",
                        "source-quoted total: {0} Karma", Number(skill.KarmaCost)));
        }).ToArray();

    private static CharacterCreationSkillProjection? ReviewedSkillKarmaPurchase(
        CharacterCreationCompletionReviewInputs inputs, CharacterCreationCompletionReview review,
        CharacterCreationSkillKarmaPurchase purchase)
    {
        var sources = inputs.Skills.Authority.ActiveSkills.Concat(inputs.Skills.Authority.KnowledgeSkills)
            .Where(row => row.Kind == purchase.Kind && row.SourceSkillId == purchase.SourceSkillId).Take(2).ToArray();
        var source = sources.Length == 1 ? sources[0] : null;
        var skills = review.Skills?.Skills
            .Where(row => row.Kind == purchase.Kind && row.SourceSkillId == purchase.SourceSkillId).Take(2).ToArray();
        var skill = skills is { Length: 1 } ? skills[0] : null;
        return inputs.Skills.KarmaPurchasePolicy is not null && source is not null
            && source.SourceNodeDigest == purchase.SourceNodeDigest
            && skill is { IsNativeLanguage: false, IsEnabled: true, Blockers.Count: 0, SourceAnchorIds.Count: > 0,
                Rating: not null, EffectiveRating: not null, KarmaCost: >= 0, KarmaLevels: >= 0 }
            && skill.Rating == purchase.Rating && skill.KarmaLevels <= skill.Rating
            && (skill.KarmaLevels > 0 || skill.KarmaSpecialization)
            && skill.KarmaSpecialization == (purchase.SpecializationOptionId is not null)
            && (purchase.SpecializationOptionId is null
                || skill.SpecializationOptionId == purchase.SpecializationOptionId
                    && !string.IsNullOrWhiteSpace(skill.SpecializationName)
                    && source.Specializations.Any(row => row.OptionId == purchase.SpecializationOptionId))
            ? skill : null;
    }

    private static string SkillKarmaName(CharacterCreationSkillProjection skill)
        => CreationFlowStrings.Format(skill.Kind == CharacterCreationSkillKinds.Active
                ? "Completion.Karma.ActiveSkill" : "Completion.Karma.KnowledgeSkill",
            skill.Kind == CharacterCreationSkillKinds.Active ? "Active skill · {0}" : "Knowledge skill · {0}",
            SafeReviewName(SkillCatalogStrings.SkillName(skill.Kind, skill.SourceSkillId, skill.Name)));

    private static string SkillKarmaDetails(CharacterCreationSkillProjection skill)
    {
        // Rating already includes both grants and KarmaLevels. This subtraction
        // exposes Core's quoted interval; it does not calculate a rules price.
        string value = CreationFlowStrings.Format("Completion.Karma.SkillRating",
            "Karma purchase: rating {0} → {1} ({2} Karma-funded levels)",
            Number(skill.Rating - skill.KarmaLevels), Number(skill.Rating), Number(skill.KarmaLevels));
        value += " · " + CreationFlowStrings.Format("Completion.Karma.SkillFunding",
            "{0} granted levels; {1} skill points", Number(skill.GrantedRating), Number(skill.PointCost));
        if (skill.SpecializationName is { } specialization)
            value += " · " + CreationFlowStrings.Format(skill.KarmaSpecialization
                    ? "Completion.Karma.Specialization" : "Completion.Karma.SpecializationUnchanged",
                skill.KarmaSpecialization ? "Karma specialization: {0}" : "Specialization unchanged by this purchase: {0}",
                SafeReviewName(SkillCatalogStrings.SpecializationName(skill.Kind, skill.SourceSkillId, skill.Name, specialization)));
        return value;
    }

    internal static string KarmaExplanation(string key)
        => key switch
        {
            "completion.karma.explicit-reserve" => Copy("Karma.Reserved", "This Karma is reserved and stays unspent."),
            "completion.karma.reason.courage" => Copy("Karma.Courage", "Helps this character face fear."),
            "completion.karma.reason.handedness" => Copy("Karma.Handedness", "Supports using either hand."),
            "completion.karma.reason.judgment" => Copy("Karma.Judgment", "Supports practical judgment in risky situations."),
            "completion.karma.reason.timing" => Copy("Karma.Timing", "Supports precise timing."),
            "completion.karma.reason.reading" => Copy("Karma.Reading", "Helps process written information quickly."),
            "completion.karma.reason.driving" => Copy("Karma.Driving", "Fits this character's vehicle-focused role."),
            "completion.karma.reason.repair" => Copy("Karma.Repair", "Fits hands-on technical improvisation."),
            "completion.karma.reason.matrix" => Copy("Karma.Matrix", "Fits this character's Matrix-focused role."),
            "completion.karma.reason.recovery" => Copy("Karma.Recovery", "Supports recovery after injury."),
            "completion.karma.reason.stealth" => Copy("Karma.Stealth", "Supports moving unnoticed."),
            "completion.karma.reason.mobility" => Copy("Karma.Mobility", "Supports physical mobility."),
            "completion.karma.reason.resilience" => Copy("Karma.Resilience", "Supports surviving physical danger."),
            "completion.karma.reason.memory" => Copy("Karma.Memory", "Supports remembering useful details."),
            "completion.karma.reason.analysis" => Copy("Karma.Analysis", "Supports analytical problem-solving."),
            "completion.karma.reason.first-impression" => Copy("Karma.FirstImpression", "Fits a role that depends on meeting new people."),
            _ => Copy("Karma.Remaining", "The checked suggestions leave Karma available. Further legal options may exist; Karma purchases for skills and specializations still need manual selection.")
        };

    private void RenderMagicProposal()
    {
        if (_inputs is not { } inputs || SelectedStarterReview is not { } review) return;
        var original = inputs.Magic.Selections;
        var proposed = review.Request.Selections.MagicSelections;
        VerticalStackLayout changes = new() { AutomationId = "creation-completion-magic-changes", Spacing = 6 };
        if (original.Tradition is null && proposed.Tradition is { } tradition)
            Add(tradition, Copy("MagicTradition", "Tradition"), "creation-completion-proposed-tradition");
        if (original.Stream is null && proposed.Stream is { } stream)
            Add(stream, Copy("MagicStream", "Stream"), "creation-completion-proposed-stream");
        foreach (var spell in proposed.Spells.Where(identity => Includes(StarterGroup.Spells) && !original.Spells.Contains(identity)))
            Add(spell, Copy("MagicSpell", "Spell"), "creation-completion-proposed-spell");
        foreach (var form in proposed.ComplexForms.Where(identity => !original.ComplexForms.Contains(identity)))
            Add(form, Copy("MagicComplexForm", "Complex form"), "creation-completion-proposed-complex-form");
        if (changes.Children.Count == 0) return;
        _body.Add(NativeTheme.Eyebrow(Copy("MagicChanges", "Proposed magic choices")));
        _body.Add(changes);

        void Add(CharacterCreationMagicResonanceOptionIdentity identity, string title, string automationId)
        {
            Label value = NativeTheme.Body(title + ": " + MagicOptionLabel(identity));
            value.AutomationId = automationId;
            changes.Add(value);
        }
    }

    private string MagicOptionLabel(CharacterCreationMagicResonanceOptionIdentity identity)
    {
        var authority = _inputs!.Magic.Authority;
        IReadOnlyList<CharacterCreationMagicResonanceCatalogOption> options = identity.Kind switch
        {
            CharacterCreationMagicResonanceKinds.Tradition => authority.Traditions,
            CharacterCreationMagicResonanceKinds.Stream => authority.Streams,
            CharacterCreationMagicResonanceKinds.Spell => authority.Spells,
            CharacterCreationMagicResonanceKinds.ComplexForm => authority.ComplexForms,
            _ => []
        };
        var matches = options.Where(option => option.Identity == identity).Take(2).ToArray();
        return matches.Length == 1 && !string.IsNullOrWhiteSpace(matches[0].Name)
            ? MagicCatalogStrings.OptionName(identity.Kind, identity.SourceId, matches[0].Name)
            : Copy("MagicUnknown", "Unavailable magic choice");
    }

    private void RenderResourceProposal()
    {
        if (_inputs is not { } inputs || SelectedStarterReview is not { } review) return;
        var selections = review.Request.Selections;
        if (Includes(StarterGroup.Skills) && !inputs.Skills.Allocations.Any(row => row.IsNativeLanguage)
            && selections.SkillAllocations.SingleOrDefault(row => row.IsNativeLanguage) is { } native
            && inputs.Skills.Authority.KnowledgeSkills.FirstOrDefault(row => row.SourceSkillId == native.SourceSkillId) is { } language)
        {
            Label value = NativeTheme.Body(CreationKarmaCopy.NativeLanguage + ": "
                + SkillCatalogStrings.SkillName(language.Kind, language.SourceSkillId, language.Name));
            value.AutomationId = "creation-completion-proposed-native-language";
            _body.Add(value);
        }
        foreach (var contact in selections.Contacts.Where(row =>
                     !inputs.Contacts.Contacts.Any(original => original.ContactId == row.ContactId)))
        {
            Label value = NativeTheme.Body(CreationFlowStrings.Format("Completion.ContactAddition",
                "{0} · Connection {1}, Loyalty {2}", contact.Identity.Name, contact.Connection, contact.Loyalty)
                + ContactPointPrice(review, contact.ContactId));
            value.AutomationId = "creation-completion-proposed-contact";
            _body.Add(value);
        }
        if (review.Lifestyles is not { } purchases) return;
        foreach (var home in purchases.Lifestyles.Where(row =>
                     !inputs.Lifestyles.Lifestyles.Any(original => original.LifestyleId == row.Configuration.LifestyleId)))
        {
            Label value = NativeTheme.Body(home.BaseLifestyleName + ": " + Number(home.Economics.TotalCost) + " ¥");
            value.AutomationId = "creation-completion-proposed-lifestyle";
            _body.Add(value);
        }
        foreach (var item in purchases.Gear.Lines.Where(row =>
                     inputs.Lifestyles.Gear.State.PendingDraft?.Lines.Any(original => original.OptionId == row.OptionId) != true))
        {
            Label value = NativeTheme.Body(item.Name + " × " + item.Quantity.ToString(CultureInfo.CurrentCulture)
                + ": " + Number(item.TotalCost) + " ¥");
            value.AutomationId = "creation-completion-proposed-equipment";
            _body.Add(value);
        }
    }

    private void RenderLoadoutProposal()
    {
        var basket = _excludedGroups == StarterGroup.None ? _proposal?.Loadout : SelectedStarterReview?.Loadout;
        if (basket is not { Lines.Count: > 0 } loadout) return;
        _body.Add(NativeTheme.Eyebrow(Copy("LoadoutItems", "Proposed weapons and armor (including retained choices)")));
        foreach (var item in loadout.Lines)
        {
            Label value = NativeTheme.Body(CreationFlowStrings.Format("Completion.LoadoutLine", "{0} × {1}: {2} ¥",
                item.Name, item.Quantity.ToString(CultureInfo.CurrentCulture), Number(item.TotalCost)));
            value.AutomationId = "creation-completion-proposed-loadout";
            _body.Add(value);
        }
    }

    private void RenderCashAndReview(long appearance, long render)
    {
        if (_cashSources.FirstOrDefault(row => row.AuthorityDigest == _cashDigest) is not { } source)
        {
            _body.Add(NativeTheme.Body(Copy("CashUnavailable", "Starting-cash terms are unavailable. Review your lifestyle in creation, then reopen these suggestions."), NativeTheme.Danger));
            return;
        }
        _body.Add(NativeTheme.Eyebrow(CreationKarmaCopy.DiceTotal));
        _body.Add(NativeTheme.Body(CreationKarmaCopy.StartingCash(source.Name, source.Dice, source.Multiplier)));
        if (_cashSources.Length > 1)
        {
            Picker lifestyle = NativeTheme.WithColors(new Picker()
            {
                Title = CreationAllocationStrings.Get("Finalization.StartingLifestyle", "Lifestyle for starting cash"),
                AutomationId = "creation-completion-cash-source", TextColor = NativeTheme.Text,
                BackgroundColor = NativeTheme.Surface,
                ItemsSource = _cashSources.Select(row => CreationKarmaCopy.StartingCash(row.Name, row.Dice, row.Multiplier)).ToArray(),
                SelectedIndex = Array.FindIndex(_cashSources, row => row.AuthorityDigest == _cashDigest)
            }, global::Microsoft.Maui.Controls.Picker.TextColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
            lifestyle.SelectedIndexChanged += (_, _) =>
            {
                if (!Current(appearance, render) || _busy || lifestyle.SelectedIndex < 0) return;
                _cashDigest = _cashSources[lifestyle.SelectedIndex].AuthorityDigest;
                _roll = string.Empty;
                InvalidateProposal();
            };
            _body.Add(lifestyle);
        }
        _body.Add(NativeTheme.Body(CreationKarmaCopy.DiceTotalHelp, NativeTheme.Muted));
        Entry dice = NativeTheme.WithColors(new Entry()
        {
            Text = _roll, Keyboard = Keyboard.Numeric, TextColor = NativeTheme.Text,
            BackgroundColor = NativeTheme.Surface, AutomationId = "creation-completion-cash-roll"
        }, global::Microsoft.Maui.Controls.Entry.TextColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
        Button review = AddAction(_footer, Copy("Review", "Review and check completion"), "creation-completion-review",
            ReviewAsync, appearance, render, CanReview());
        dice.TextChanged += (_, _) =>
        {
            if (!Current(appearance, render) || _busy) return;
            _roll = dice.Text ?? string.Empty;
            // The hosted proposal keeps its original input version for owner and
            // selection checks. A roll edit invalidates only the final cash review.
            _rollVersion++;
            _review = null;
            review.IsEnabled = CanReview();
        };
        _body.Add(dice);
        bool CanReview() => !_busy && _proposal?.Evaluation.Value is not null
            && int.TryParse(_roll, NumberStyles.None, CultureInfo.InvariantCulture, out _);
    }

    private async Task ReviewAsync()
    {
        if (_busy || !InputsCurrent() || _proposal is not { } proposal
            || !Coordinator.IsCreationCompletionProposalCurrent(proposal)
            || _cashSources.FirstOrDefault(row => row.AuthorityDigest == _cashDigest) is not { } source
            || !int.TryParse(_roll, NumberStyles.None, CultureInfo.InvariantCulture, out int dice)) return;
        long appearance = CaptureAppearanceGeneration(), version = _inputVersion, rollVersion = _rollVersion;
        bool CurrentRoll() => CurrentInput(appearance, version) && ProposalCurrent(proposal)
            && rollVersion == _rollVersion;
        _busy = true;
        CancellationToken readToken = ReadToken;
        var analysis = BeginReadAnalysis(new(CompletionAnalysisStage.FinalReview, 0, 1), CurrentRoll, readToken);
        Refresh();
        try
        {
            var result = await Coordinator.ReviewCreationCompletionAsync(proposal, new(source.AuthorityDigest, dice), readToken);
            if (!CurrentRoll()) return;
            _blockers = result.Blockers;
            _review = result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } review, Blockers.Count: 0 }
                && Coordinator.IsCreationCompletionReviewCurrent(review) ? review : null;
            _proposalNeedingStatus = _review is null ? proposal : null;
            if (_review is not null)
            {
                _idempotencyKey = $"creation-completion:{_review.Projection.Binding.WorkspaceId.Value}:{_review.Projection.Binding.ContentRevision}:{_review.Projection.ProjectionDigest}";
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (CurrentRoll())
            {
                _proposalNeedingStatus = proposal;
                _blockers = [SuggestionValidationFailed];
            }
        }
        finally
        {
            EndReadAnalysis(analysis);
            if (IsCurrentAppearanceGeneration(appearance))
            {
                _busy = false;
                Refresh();
            }
        }
    }

    private void RenderFinalReview(long appearance, long render)
    {
        var projection = _review!.Projection;
        _body.Add(NativeTheme.Eyebrow(Copy("FinalReview", "Review before Apply")));
        RenderOptionalAttributeKarmaGoals();
        var rows = FinalReviewRows(projection.OrderedDeltas, _inputs!, _proposal!.Evaluation.Value!);
        AddReviewGroups(_body, rows.Where(row => !row.Retained && !row.Setup));
        var details = new VerticalStackLayout { Spacing = 8, IsVisible = false,
            AutomationId = "creation-completion-retained-details" };
        AddReviewGroups(details, rows.Where(row => row.Retained || row.Setup));
        if (details.Children.Count > 0)
        {
            Button toggle = NativeTheme.PrimaryButton(Copy("Review.ShowRetained", "Show retained choices and Career setup"));
            toggle.AutomationId = "creation-completion-retained-toggle";
            // This display-only gesture must not use RunAsync: its final Refresh
            // replaces these controls with a newly collapsed details group.
            toggle.Clicked += (_, _) =>
            {
                if (!Current(appearance, render) || _busy || _applyStarted || _leaving
                    || !ReferenceEquals(toggle.Parent, _body) || !ReferenceEquals(details.Parent, _body)
                    || !toggle.IsEnabled) return;
                details.IsVisible = !details.IsVisible;
                toggle.Text = details.IsVisible ? Copy("Review.HideRetained", "Hide retained choices and Career setup")
                    : Copy("Review.ShowRetained", "Show retained choices and Career setup");
            };
            toggle.HeightRequest = -1;
            toggle.MinimumHeightRequest = 50;
            toggle.LineBreakMode = LineBreakMode.WordWrap;
            toggle.BackgroundColor = Colors.Transparent;
            NativeTheme.BindColor(toggle, global::Microsoft.Maui.Controls.Button.TextColorProperty, NativeTheme.Ink);
            NativeTheme.BindColor(toggle, global::Microsoft.Maui.Controls.Button.BorderColorProperty, NativeTheme.Line);
            toggle.BorderWidth = 1;
            _body.Add(toggle);
            _body.Add(details);
        }
        var remaining = VisibleRemainingTasks(_proposal)
            .Select(RemainingTask).Distinct().ToArray();
        if (remaining.Length > 0)
        {
            _body.Add(NativeTheme.Eyebrow(Copy("Remaining", "Still needs attention")));
            foreach (string task in remaining) _body.Add(NativeTheme.Body(task, NativeTheme.Muted));
        }
        _body.Add(NativeTheme.Metric(Copy("KarmaAfter", "Career Karma"), Number(projection.KarmaRemaining)));
        _body.Add(NativeTheme.Metric(Copy("NuyenAfter", "Career nuyen"), Number(projection.NuyenRemaining)));
        var losses = LossItems(projection);
        if (losses.Count > 0)
        {
            Label warning = NativeTheme.Eyebrow(Copy("Loss.Title", "Unused resources that will be lost"));
            NativeTheme.BindColor(warning, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            _body.Add(warning);
            foreach (var loss in losses)
            {
                Label amount = NativeTheme.Body(loss.Label + ": " + Number(loss.Amount), NativeTheme.Danger);
                amount.AutomationId = "creation-completion-loss-" + loss.Id;
                _body.Add(amount);
            }
            _body.Add(NativeTheme.Body(Copy("Loss.Help", "These resources will not carry into Career. Keep editing to use them, or explicitly continue."), NativeTheme.Muted));
        }
        if (losses.Count == 0)
            _body.Add(NativeTheme.Body(Copy("NoLoss", "No unused points or excess funds will be lost."), NativeTheme.Muted));
        _body.Add(NativeTheme.Body(Copy("ConfirmHelp", "Discard leaves your runner unchanged. Save in Creation to keep editing, or enter Career with the cash and losses shown above."), NativeTheme.Muted));
        AddDraftAction(appearance, render);
        AddAction(_footer, Copy("Apply", "Apply and enter Career"), "creation-completion-apply",
            () => ApplyAsync(recoveryOnly: false), appearance, render,
            !_busy && Coordinator.IsCreationCompletionReviewCurrent(_review));
    }


    private void AddDraftAction(long appearance, long render)
    {
        if (_proposal is not { } proposal) return;
        if (_draftReview is { } draft && Coordinator.IsCreationCompletionDraftReviewCurrent(draft))
        {
            _body.Add(NativeTheme.Body(Copy("Draft.Help",
                "Apply these suggestions and keep editing in Creation."), NativeTheme.Muted));
            AddAction(_footer, Copy("Draft.Apply", "Apply starter suggestions"), "creation-completion-apply-draft",
                () => ApplyDraftAsync(recoveryOnly: false), appearance, render, !_busy && !_confirming, first: true);
            return;
        }

        if (_excludedGroups != StarterGroup.None)
        {
            AddAction(_footer, Copy("Draft.ReviewSelected", "Review selected changes"),
                "creation-completion-review-selected", () => RefreshDraftReviewAsync(proposal, appearance),
                appearance, render, !_busy && !_confirming, first: true);
            return;
        }
        if (!proposal.CanReview && proposal.RemoteAdvice is null && proposal.RemoteQualityAdvice is null && proposal.Ooda is null)
        {
            _body.Add(NativeTheme.Body(Copy("Draft.AdjustHelp",
                "This combination cannot be saved. Adjust the starter choices and preview them again."), NativeTheme.Muted));
            AddAction(_footer, Copy("Draft.Adjust", "Adjust starter choices"), "creation-completion-adjust-draft",
                () => { InvalidateProposal(); return Task.CompletedTask; }, appearance, render, !_busy && !_confirming, first: true);
            return;
        }
        _body.Add(NativeTheme.Body(Copy("Draft.NeedsReview",
            "These suggestions haven’t passed the save checks yet. Review them again to see what you can apply."), NativeTheme.Muted));
        AddAction(_footer, Copy("Draft.ReviewAgain", "Review suggestions again"), "creation-completion-review-draft",
            () => RefreshDraftReviewAsync(proposal, appearance), appearance, render, !_busy && !_confirming, first: true);
    }

    private async Task RefreshDraftReviewAsync(CompletionAssistantProposal proposal, long appearance)
    {
        long version = _inputVersion;
        StarterGroup excludedGroups = _excludedGroups;
        bool Current() => CurrentInput(appearance, version) && ProposalCurrent(proposal)
            && _excludedGroups == excludedGroups;
        if (_busy || _applyStarted || !Current()) return;
        _busy = true;
        var token = ReadToken;
        var analysis = BeginReadAnalysis(new(CompletionAnalysisStage.FinalReview, 0, 1), Current, token);
        var candidateCashSources = _cashSources;
        _cashSources = [];
        _cashDigest = null;
        _draftReview = null;
        Refresh();
        try
        {
            var result = await Coordinator.ReviewSelectedDraftAsync(proposal, excludedGroups, token);
            token.ThrowIfCancellationRequested();
            if (!Current()) return;
            _draftReview = result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } draft, Blockers.Count: 0 }
                && Coordinator.IsCreationCompletionDraftReviewCurrent(draft) ? draft : null;
            _proposalNeedingStatus = _draftReview is null ? proposal : null;
            _blockers = _draftReview is null ? result.Blockers
                : excludedGroups == StarterGroup.None ? RequiredProposalBlockers(proposal, proposal.Evaluation.Blockers) : [];
            if (excludedGroups == StarterGroup.None && !TryReuseDraftStartingCash(candidateCashSources)
                && !result.Blockers.Contains(CharacterCreationCampaignExecutionContext.Blocker, StringComparer.Ordinal)
                && !result.Blockers.Contains("completion.android.campaign-expired", StringComparer.Ordinal))
            {
                var cash = await Coordinator.LoadCreationCompletionStartingCashAsync(proposal, token);
                token.ThrowIfCancellationRequested();
                if (!Current()) return;
                if (cash is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } source, Blockers.Count: 0 })
                    AdoptStartingCashSource(source, candidateCashSources);
                else
                {
                    _proposalNeedingStatus = proposal;
                    _blockers = [.. _blockers, .. cash.Blockers];
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (Current())
            {
                _proposalNeedingStatus = proposal;
                _blockers = [SuggestionValidationFailed];
            }
        }
        finally
        {
            EndReadAnalysis(analysis);
            if (IsCurrentAppearanceGeneration(appearance)) { _busy = false; Refresh(); }
        }
    }

    private async Task ApplyDraftAsync(bool recoveryOnly)
    {
        if (_busy || _confirming || _draftReview is not { } review
            || recoveryOnly != _applyStarted || _applyStarted && !_draftMode
            || !IsCurrentPage(CaptureAppearanceGeneration()) || _leaving
            || recoveryOnly && !_outcomeLookupAllowed
            || !recoveryOnly && (!InputsCurrent() || !Coordinator.IsCreationCompletionDraftReviewCurrent(review))) return;
        long appearance = CaptureAppearanceGeneration();
        long selection = Coordinator.SaveFeedbackContext.Selection;
        Page[] stack = Navigation.NavigationStack.ToArray();
        if (!recoveryOnly)
            _idempotencyKey = $"creation-completion-draft:{review.Binding.WorkspaceId.Value}:{review.Binding.ContentRevision}:{review.DraftReviewDigest}";
        if (_idempotencyKey is not { } key) return;
        _draftMode = true;
        _applyStarted = true;
        _busy = true;
        _checkingSaveStatus = recoveryOnly;
        Refresh();
        try
        {
            _draftCompletion = await Coordinator.ApplyCreationCompletionDraftAsync(review, key, true,
                isCurrentPage: () => IsCurrentPage(appearance) && !_leaving && _draftMode
                    && Coordinator.SaveFeedbackContext.Selection == selection
                    && Navigation.NavigationStack.SequenceEqual(stack));
            _outcomeLookupAllowed = _draftCompletion.Outcome == "outcome-unknown";
            if (!IsCurrentPage(appearance) || !Navigation.NavigationStack.SequenceEqual(stack)) return;
            if (_draftCompletion is { Outcome: CharacterCreationFoundationOutcomes.Conflict, Value: null }
                && _draftCompletion.Blockers.SequenceEqual(new[] { "creation-completion-review-refresh-required" }))
            {
                // The coordinator guarantees this outcome precedes command
                // retention/dispatch. Keep the paid proposal, show review again,
                // and require a new explicit Apply of that reviewed result.
                _applyStarted = false;
                _draftMode = false;
                _idempotencyKey = null;
                _draftReview = null;
                _draftCompletion = null;
                _blockers = [CharacterCreationCompletionReviewSchemas.SnapshotConflict];
                return;
            }
            if (_draftCompletion is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: not null })
                await OpenSavedDraftAsync(appearance, stack, retryReopen: false);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (_draftCompletion?.Value is null)
            {
                _outcomeLookupAllowed = false;
                _draftCompletion = new("outcome-unknown", null, ["creation-completion-apply-outcome-unknown"]);
            }
        }
        finally
        {
            _checkingSaveStatus = false;
            _busy = false;
            if (IsCurrentPage(appearance)) Refresh();
        }
    }

    private void StopDraftOpeningFeedback()
    {
        if (_draftOpenSpinner is not null) _draftOpenSpinner.IsRunning = _draftOpenSpinner.IsVisible = false;
        if (_draftOpenStatus is not null) _draftOpenStatus.IsVisible = false;
        _draftOpenSpinner = null;
        _draftOpenStatus = null;
    }

    private void RenderSavedDraft(CharacterCreationCompletionDraftReceipt receipt, long appearance, long render)
    {
        if (!Coordinator.CanDisplayCreationCompletionDraftReceipt(receipt))
        {
            _draftOpenLifetime?.Cancel();
            StopDraftOpeningFeedback();
            _body.Add(NativeTheme.Body(Copy("ReceiptAccount", "Return to the original account to view this confirmation."), NativeTheme.Danger));
            return;
        }
        _body.Add(NativeTheme.Body(Copy("Draft.Saved",
            "Your suggestions are saved in Creation. Continue editing your saved draft; you can finish again later.")));
        if (_draftOpenFailed || _draftCompletion!.Blockers.Count > 0)
            _body.Add(NativeTheme.Body(Copy("Draft.ReopenRequired",
                "The draft is saved, but reopening did not finish. Reopen the saved draft to continue."), NativeTheme.Muted));
        StopDraftOpeningFeedback();
        if (_openingDraft && _draftOpenLifetime?.IsCancellationRequested == false)
        {
            string status = WizardStrings.Get("Creation.Completion.Draft.Opening", "Opening your saved draft…");
            _draftOpenSpinner = NativeTheme.LoadingIndicator("creation-completion-draft-opening", status);
            _footer.Add(_draftOpenSpinner);
            _draftOpenStatus = NativeTheme.Body(status, NativeTheme.Muted);
            _draftOpenStatus.AutomationId = "creation-completion-draft-opening-status";
            SemanticProperties.SetDescription(_draftOpenStatus, status);
            _footer.Add(_draftOpenStatus);
        }
        AddAction(_footer, Copy("Draft.Continue", "Continue editing saved draft"), "creation-completion-continue-draft",
            () => OpenSavedDraftAsync(appearance, Navigation.NavigationStack.ToArray(), retryReopen: true), appearance, render,
            !_busy && !_openingDraft);
    }

    private async Task OpenSavedDraftAsync(long appearance, IReadOnlyList<Page> stack, bool retryReopen)
    {
        bool Current() => IsCurrentPage(appearance) && !_leaving && Navigation.NavigationStack.SequenceEqual(stack);
        if (_openingDraft || !Current() || _draftCompletion?.Value is not { } receipt || _draftReview is not { } review
            || !Coordinator.CanDisplayCreationCompletionDraftReceipt(receipt)) return;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ReadToken);
        _draftOpenLifetime = lifetime;
        void RetireForAccountChange(object? sender, EventArgs args) => Dispatcher.Dispatch(() =>
        {
            if (!ReferenceEquals(_draftOpenLifetime, lifetime)
                || Coordinator.CanDisplayCreationCompletionDraftReceipt(receipt)) return;
            lifetime.Cancel();
            StopDraftOpeningFeedback();
        });
        Coordinator.Changed += RetireForAccountChange;
        _openingDraft = true;
        _draftOpenFailed = false;
        try
        {
            Refresh();
            // Yield a frame before reopening can enter synchronous projection work.
            await Task.Delay(50, lifetime.Token);
            if (!Current() || !Coordinator.CanDisplayCreationCompletionDraftReceipt(receipt)) return;
            if (retryReopen && !Coordinator.IsCreationCompletionDraftReceiptCurrent(receipt) && _idempotencyKey is { } key)
            {
                // A consumed review can only recover/reopen its original receipt.
                var result = await Coordinator.ApplyCreationCompletionDraftAsync(review, key, true);
                if (Current() && !lifetime.IsCancellationRequested && result.Value?.ReceiptDigest == receipt.ReceiptDigest)
                    _draftCompletion = result;
            }
            if (!Current() || lifetime.IsCancellationRequested) return;
            if (!Coordinator.IsCreationCompletionDraftReceiptCurrent(receipt))
            {
                _draftOpenFailed = true;
                return;
            }
            await Navigation.PopToRootAsync(animated: false);
            await Coordinator.CompleteSavedDraftNavigationAsync(review, receipt);
        }
        catch (OperationCanceledException)
        {
            if (Current() && Coordinator.CanDisplayCreationCompletionDraftReceipt(receipt)) _draftOpenFailed = true;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Keep the confirmed receipt; another Continue only reopens/navigates.
            if (Current()) _draftOpenFailed = true;
        }
        finally
        {
            Coordinator.Changed -= RetireForAccountChange;
            StopDraftOpeningFeedback();
            _draftOpenLifetime = null;
            _openingDraft = false;
            if (IsCurrentPage(CaptureAppearanceGeneration())) Refresh();
        }
    }

    private async Task ApplyAsync(bool recoveryOnly)
    {
        if (_busy || _confirming || _draftMode || _review is not { } review || _idempotencyKey is not { } key
            || recoveryOnly != _applyStarted || !IsCurrentPage(CaptureAppearanceGeneration())
            || recoveryOnly && !_outcomeLookupAllowed
            || !recoveryOnly && (!InputsCurrent() || !Coordinator.IsCreationCompletionReviewCurrent(review))) return;
        long appearance = CaptureAppearanceGeneration();
        long selection = Coordinator.SaveFeedbackContext.Selection;
        Page[] stack = Navigation.NavigationStack.ToArray();
        var display = _display;
        var appearanceToken = ReadToken;
        bool CurrentSaveOperation() => !appearanceToken.IsCancellationRequested && _busy && _applyStarted && !_draftMode && !_leaving
            && IsCurrentPage(appearance) && Navigation.NavigationStack.SequenceEqual(stack)
            && Coordinator.SaveFeedbackContext.Selection == selection
            && ReferenceEquals(_review, review) && _idempotencyKey == key
            && display is not null && ReferenceEquals(_display, display)
            && Coordinator.CanReturnFromCreationCompletion(display)
            && Coordinator.State.Session.ActiveWorkspaceId == display.WorkspaceId;
        if (!recoveryOnly)
        {
            var losses = LossItems(review.Projection);
            if (losses.Count > 0)
            {
                // The acknowledgement applies only to this exact admitted
                // projection. It is neither a reusable setting nor save authority.
                string projectionDigest = review.Projection.ProjectionDigest;
                _confirming = true;
                bool accepted;
                try { accepted = await DisplayAlertAsync(Copy("Loss.Title", "Unused resources that will be lost"),
                    string.Join(Environment.NewLine, losses.Select(loss => loss.Label + ": " + Number(loss.Amount)))
                        + Environment.NewLine + Environment.NewLine
                        + Copy("Loss.Help", "These resources will not carry into Career. Keep editing to use them, or explicitly continue."),
                    Copy("Loss.Continue", "Continue with these losses"), Copy("Loss.Back", "Keep editing")); }
                finally { _confirming = false; }
                if (!accepted || _busy || _applyStarted || _leaving || ReadToken.IsCancellationRequested
                    || !ReferenceEquals(_review, review)
                    || _idempotencyKey != key || review.Projection.ProjectionDigest != projectionDigest
                    || !IsCurrentPage(appearance) || !Navigation.NavigationStack.SequenceEqual(stack)
                    || !InputsCurrent() || !Coordinator.IsCreationCompletionReviewCurrent(review)) return;
            }
        }
        _applyStarted = true;
        _busy = true;
        _checkingSaveStatus = recoveryOnly;
        _careerSaveConfirmedCurrent = null;
        Refresh();
        try
        {
            // Once dispatched, observe the result even if the page disappears.
            // The coordinator consumes this exact review and owns receipt-only recovery.
            _completion = await Coordinator.ApplyCreationCompletionAsync(review, key, explicitlyConfirmed: true,
                cancellationToken: default, isCurrentPage: CurrentSaveOperation,
                onSaveConfirmed: () => ReportCareerSaveConfirmedAsync(CurrentSaveOperation, appearanceToken));
            _outcomeLookupAllowed = _completion.Outcome == "outcome-unknown";
            if (!IsCurrentPage(appearance) || !Navigation.NavigationStack.SequenceEqual(stack)) return;
            if (_completion is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: not null })
                await OpenSavedAsync(appearance, stack);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A navigation failure must never erase a durable receipt. If the
            // call itself unexpectedly throws, do not assume dispatch occurred
            // and offer a recovery call that might start a fresh Apply.
            if (_completion?.Value is null)
            {
                _outcomeLookupAllowed = false;
                _completion = new("outcome-unknown", null, ["creation-completion-apply-outcome-unknown"]);
            }
        }
        finally
        {
            _careerSaveConfirmedCurrent = null;
            _checkingSaveStatus = false;
            _busy = false;
            if (IsCurrentPage(CaptureAppearanceGeneration())) Refresh();
        }
    }

    private async Task ReportCareerSaveConfirmedAsync(Func<bool> current, CancellationToken appearanceToken)
    {
        if (appearanceToken.IsCancellationRequested) return;
        var posted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!Dispatcher.Dispatch(() =>
            {
                try
                {
                    if (posted.Task.IsCompleted || appearanceToken.IsCancellationRequested || !current()) return;
                    _careerSaveConfirmedCurrent = current;
                    Refresh();
                }
                catch (Exception error) when (error is not OutOfMemoryException) { posted.TrySetException(error); }
                finally { posted.TrySetResult(true); }
            })) return;

        // A disappearing page or a dropped post must never hold the workspace
        // gate. Only the optional message expires. The receipt is already saved.
        try { await posted.Task.WaitAsync(TimeSpan.FromSeconds(2), appearanceToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (appearanceToken.IsCancellationRequested) { }
        catch (TimeoutException) { }
        finally { posted.TrySetResult(false); }
    }

    internal static IReadOnlyList<(string Id, string Label, decimal Amount)> LossItems(
        CharacterCreationCompletionFinalizationProjection projection)
    {
        // Display differences from Core's reviewed projection, not local
        // carryover rules. Starting cash must never conceal discarded funds.
        (string Id, string Label, decimal Amount)[] losses =
        [
            ("normal-attributes", Copy("Loss.NormalAttributes", "Normal attribute points"), projection.UnusedPoints.NormalAttributes),
            ("special-attributes", Copy("Loss.SpecialAttributes", "Special attribute points"), projection.UnusedPoints.SpecialAttributes),
            ("active-skills", Copy("Loss.ActiveSkills", "Active skill points"), projection.UnusedPoints.ActiveSkills),
            ("skill-groups", Copy("Loss.SkillGroups", "Skill group points"), projection.UnusedPoints.SkillGroups),
            ("knowledge-skills", Copy("Loss.KnowledgeSkills", "Knowledge skill points"), projection.UnusedPoints.KnowledgeSkills),
            ("karma", Copy("Loss.Karma", "Creation Karma"), projection.KarmaBeforeCarryover - projection.KarmaRemaining),
            ("nuyen", Copy("Loss.Nuyen", "Creation nuyen"), projection.NuyenBeforeCarryover - projection.CarriedNuyen)
        ];
        return losses.Where(loss => loss.Amount > 0).ToArray();
    }

    private void RenderSaved(CharacterCreationFinalizationReceipt receipt, long appearance, long render)
    {
        if (!Coordinator.CanDisplayCreationFinalizationReceipt(receipt))
        {
            _body.Add(NativeTheme.Body(Copy("ReceiptAccount", "Return to the original account to view this confirmation."), NativeTheme.Danger));
            return;
        }
        _body.Add(NativeTheme.Body(Copy("Saved", "Your changes are saved. Continue to your saved Career runner.")));
        AddAction(_footer, Copy("Continue", "Continue to saved runner"), "creation-completion-continue",
            () => OpenSavedAsync(appearance, Navigation.NavigationStack.ToArray()), appearance, render, !_busy);
    }

    private async Task OpenSavedAsync(long appearance, IReadOnlyList<Page> stack)
    {
        bool Current() => IsCurrentPage(appearance) && Navigation.NavigationStack.SequenceEqual(stack);
        if (!Current() || _completion?.Value is not { } receipt || !Coordinator.CanDisplayCreationFinalizationReceipt(receipt)) return;
        if (_completion.Blockers.Count == 0 && Coordinator.IsCreationFinalizationReceiptCurrent(receipt))
        {
            try
            {
                await Navigation.PopToRootAsync(animated: false);
                if (_review is { } review) Coordinator.CompleteCreationCompletionNavigation(review);
                return;
            }
            catch (Exception error) when (error is not OutOfMemoryException) { }
        }
        if (Current() && Coordinator.CanDisplayCreationFinalizationReceipt(receipt))
        {
            Action? completionNavigationSucceeded = _review is { } review
                ? () => Coordinator.CompleteCreationCompletionNavigation(review) : null;
            await Navigation.PushAsync(new CreationFinalizationReceiptPage(
                Coordinator, receipt, _completion.Blockers, completionNavigationSucceeded));
        }
    }

    private void AddCancel(long appearance, long render, bool afterRejection = false)
    {
        bool returnWithoutDiscard = !afterRejection && !AiRecoveryCurrent();
        Button cancel = returnWithoutDiscard || !afterRejection && HasInvalidConfirmedQualityResponse()
            ? NativeTheme.PrimaryButton(Copy("Quality.ReturnToCreation", "Return to manual Creation"))
            : NativeTheme.SecondaryButton(afterRejection
                ? Copy("Loss.Back", "Keep editing") : Copy("Discard", "Discard suggestions"));
        cancel.AutomationId = returnWithoutDiscard ? "creation-completion-return" : "creation-completion-cancel";
        cancel.Clicked += async (_, _) =>
        {
            if (!IsCurrentPage(appearance) || render != _render || _leaving || _discarding
                || _applyStarted && !afterRejection) return;
            if (returnWithoutDiscard)
            {
                if (AiRecoveryCurrent()) return;
                await ReturnToCreationAsync(cancel, appearance);
                return;
            }
            if (_display is not { } original || !Coordinator.CanReturnFromCreationCompletion(original)) return;
            if (!_applyStarted && !AiRecoveryCurrent())
            {
                // Leaving retires presentation only; unreadable custody is never discarded.
                await ReturnToCreationAsync(cancel, appearance);
                return;
            }
            if (!_applyStarted && _proposal is { } proposal)
            {
                bool discardFailed = false;
                _discarding = true;
                cancel.IsEnabled = false;
                try
                {
                    bool Current() => IsCurrentPage(appearance) && render == _render && !_applyStarted
                        && AiRecoveryScopeCurrent(original, appearance)
                        && Coordinator.CanReturnFromCreationCompletion(original);
                    await RefreshAiRecoveryAsync(original, appearance, ReadToken);
                    if (!Current() || !AiRecoveryCurrent()) return;
                    bool discarded = await Coordinator.DiscardCreationCompletionExplicitAsync(proposal, Current, ReadToken);
                    if (!Current()) return;
                    await RefreshAiRecoveryAsync(original, appearance, ReadToken);
                    if (!Current() || !AiRecoveryCurrent()) return;
                    if (!discarded)
                    {
                        _proposalNeedingStatus = proposal;
                        discardFailed = true;
                        return;
                    }
                }
                catch (OperationCanceledException) { return; }
                finally
                {
                    _discarding = false;
                    if (IsCurrentPage(appearance) && Coordinator.CanReturnFromCreationCompletion(original))
                    {
                        cancel.IsEnabled = true;
                        if (discardFailed || AiRecoveryUnavailable()) Refresh();
                        if (discardFailed && AiRecoveryCurrent())
                            _body.Add(NativeTheme.Body(Copy("Ai.DiscardFailed",
                                "The earlier request could not be safely closed. Check its status; no new request was sent."), NativeTheme.Danger));
                    }
                }
            }
            if (!Coordinator.CanReturnFromCreationCompletion(original)) return;
            if (afterRejection)
            {
                if (_draftReview is { } draft) Coordinator.CompleteCreationCompletionNavigation(draft);
                if (_review is { } career) Coordinator.CompleteCreationCompletionNavigation(career);
            }
            _groupProposal = null;
            _excludedGroups = StarterGroup.None;
            _proposal = _proposalNeedingStatus = null;
            _review = null;
            _draftReview = null;
            _inputVersion++;
            await ReturnToCreationAsync(cancel, appearance);
        };
        _footer.Add(cancel);
    }

    private void AddReturnToCreation(long appearance, long render, bool requireUnlinked = false, bool stopWaiting = false)
    {
        var back = NativeTheme.PrimaryButton(stopWaiting
            ? Copy("Ai.StopWaiting", "Stop waiting and return to Creation")
            : Copy("Quality.ReturnToCreation", "Return to manual Creation"));
        back.AutomationId = stopWaiting ? "creation-completion-stop-waiting" : "creation-completion-return";
        back.Clicked += async (_, _) =>
        {
            if (!IsCurrentPage(appearance) || render != _render || _leaving || _discarding
                || _applyStarted || requireUnlinked && Coordinator.Account.IsLinked) return;
            // Navigation only: unavailable local history cannot authorize discard or recovery.
            await ReturnToCreationAsync(back, appearance);
        };
        _footer.Add(back);
    }

    private async Task ReturnToCreationAsync(Button button, long appearance)
    {
        _leaving = true;
        button.IsEnabled = false;
        RetireAiRead();
        _reads?.Cancel();
        EndReadAnalysis(_analysis);
        try { await Navigation.PopAsync(); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (IsCurrentPage(appearance))
                _body.Add(NativeTheme.Body(Copy("BackFailed", "Could not return to creation. Please try Back again."), NativeTheme.Danger));
        }
        finally
        {
            _leaving = false;
            if (IsCurrentPage(appearance)) button.IsEnabled = true;
        }
    }

    private Button AddAction(VerticalStackLayout parent, string title, string id, Func<Task> action,
        long appearance, long render, bool enabled = true, bool first = false)
    {
        Button button = NativeTheme.PrimaryButton(title);
        button.AutomationId = id;
        button.IsEnabled = enabled;
        button.HeightRequest = -1;
        button.MinimumHeightRequest = 50;
        button.Clicked += async (_, _) =>
        {
            if (IsCurrentPage(appearance) && render == _render && ReferenceEquals(button.Parent, parent) && button.IsEnabled)
                await RunAsync(action);
        };
        if (first) parent.Insert(0, button);
        else parent.Add(button);
        return button;
    }

    private void AddAccountLink(long appearance, long render)
    {
        const string id = "creation-completion-account-link";
        if (_body.Children.OfType<Button>().Any(button => button.AutomationId == id)) return;
        AndroidAccountLinkSnapshot account = Coordinator.Account;
        if (account.IsLinked) return;
        var display = _display;
        if (account.IsLoading || account.IsPending || _accountLinkDisplay is not null)
        {
            var status = NativeTheme.Body(account.Label, NativeTheme.Muted);
            status.AutomationId = "creation-completion-account-status";
            _body.Add(status);
            if (account.IsLoading)
                _body.Add(NativeTheme.WithColors(new ActivityIndicator
                {
                    AutomationId = "creation-completion-account-progress",
                    IsRunning = true,
                    Color = NativeTheme.Ink
                }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty));
            if (!string.IsNullOrWhiteSpace(account.Detail))
                _body.Add(NativeTheme.Body(account.Detail, NativeTheme.Muted));
        }
        AddAction(_body, PhoneStrings.Get("LinkAccount", "Link account"), id, async () =>
        {
            // Recheck the live account and owner after the gesture enters RunAsync.
            if (!CanLink()) return;
            _accountLinkDisplay = display;
            _accountLinkRefreshAttempt = null;
            _linkingAccount = _busy = true;
            try
            {
                Task linking = Coordinator.BeginAccountLinkAsync(ReadToken);
                Refresh();
                await linking;
            }
            finally
            {
                _linkingAccount = false;
                if (IsCurrentAppearanceGeneration(appearance)) _busy = false;
            }
        }, appearance, render, enabled: CanLink());

        bool CanLink() => !_busy && !_linkingAccount && !_leaving && !_confirming && !_applyStarted
            && Suggestions.Pending is null && !Suggestions.Recovering && !_discarding && !Suggestions.HasOriginal
            && !ReadToken.IsCancellationRequested && IsCurrentPage(appearance)
            && !account.IsLoading && !account.IsPending && !account.IsLinked
            && ReferenceEquals(Coordinator.Account, account) && ReferenceEquals(_display, display)
            && display is not null && !Coordinator.State.IsBusy && Coordinator.State.ConflictState is null
            && Coordinator.IsCreationFinalizationDisplayCurrent(display) && InputsCurrent()
            && !Coordinator.HasColdCompletionCustody();
    }

    private bool IsAccountLinkRunner(CharacterOverviewState display) => _accountLinkDisplay is { } original
        && original.WorkspaceId is not null && display.WorkspaceId == original.WorkspaceId
        && display.Session.ActiveWorkspaceId == original.Session.ActiveWorkspaceId
        && display.ContentRevision == original.ContentRevision && display.SavedRevision == original.SavedRevision
        && display.CreationWizard?.BuildMethod == original.CreationWizard?.BuildMethod && Supports(display);

    private void TryRefreshAccountLink(long appearance)
    {
        if (_accountLinkDisplay is null || _busy || _linkingAccount || _applyStarted || _leaving
            || !IsCurrentPage(appearance) || ReadToken.IsCancellationRequested || !Coordinator.Account.IsLinked) return;
        var display = Coordinator.State;
        if (!IsAccountLinkRunner(display) || display.IsBusy || display.ConflictState is not null
            || _accountLinkRefreshAttempt is not null
            || !Coordinator.IsCreationFinalizationDisplayCurrent(display)) return;
        // Account Changed and browser return both use the existing read/admission lifecycle.
        // No proposal, provider retry or completion dispatch belongs to account linking.
        _accountLinkRefreshAttempt = display;
        _busy = true;
        _accountLinkRefreshTask = RefreshAccountLinkAsync(appearance, ReadToken);
    }

    private async Task RefreshAccountLinkAsync(long appearance, CancellationToken cancellationToken)
    {
        try { await PrepareForAppearanceRefreshAsync(cancellationToken); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (IsCurrentPage(appearance)) _blockers = [SuggestionsOpenFailed];
        }
        finally
        {
            if (IsCurrentPage(appearance))
            {
                _busy = false;
                Refresh();
            }
        }
    }

    // Display classification only. A rejected candidate can leave a legal partial
    // plan; only its accepted complete review tells us what is actually affordable.
    // Neither this disclosure nor the plan outcome authorizes Review or Apply.
    internal static IReadOnlyList<(string AttributeId, int Actual, int Desired)> OptionalAttributeKarmaShortfalls(
        CompletionAssistantProposal? proposal)
    {
        if (proposal is not { Request.AllocateRemainingAttributeKarma: true,
                Evaluation.Outcome: CharacterCreationFoundationOutcomes.Success or CharacterCreationFoundationOutcomes.Blocked,
                Evaluation.Value.Attributes: not null,
                Evaluation.Value.Review: { Blockers.Count: 0, Skills: { Blockers.Count: 0,
                    Attributes: { CanConfirm: true, Blockers.Count: 0 } } } review }
            || proposal.Request.Attributes.KarmaTargets is not { Count: > 0 } goals
            || proposal.Evaluation.Value.Blockers.Contains(CharacterCreationAttributeCompletionBlockers.AutomaticPermissionUnavailable)
            || review.Balances.RemainingCreationKarma is not int karma
            || review.Balances.RemainingNuyen is not decimal nuyen
            || review.Balances.KarmaOverspend != 0 || review.Balances.NuyenOverspend != 0)
            return [];

        var request = proposal.Request;
        var skills = review.Skills!;
        var attributes = skills.Attributes;
        if (karma < Math.Max(0, request.KarmaToReserve) || nuyen < Math.Max(0m, request.NuyenToReserve)
            || attributes.NormalPointBudget.Remaining < request.Attributes.NormalPointsToReserve
            || attributes.SpecialPointBudget.Remaining < request.Attributes.SpecialPointsToReserve
            || skills.ActiveSkillPointBudget.Remaining < request.Skills.ActivePointsToReserve
            || skills.SkillGroupPointBudget.Remaining < request.Skills.GroupPointsToReserve
            || skills.KnowledgeSkillPointBudget.Remaining < request.Skills.KnowledgePointsToReserve)
            return [];

        List<(string AttributeId, int Actual, int Desired)> shortfalls = [];
        foreach (var goal in goals)
        {
            var actual = attributes.Attributes.FirstOrDefault(row => row.AttributeId == goal.AttributeId);
            if (actual is null || !request.Attributes.PermittedAttributeOrder.Contains(goal.AttributeId)
                || CreationAllocationStrings.AttributeName(goal.AttributeId) == goal.AttributeId)
                return []; // Unknown identities must never become user-facing labels.
            if (actual.UnaugmentedCurrent < goal.TargetUnaugmentedRating)
                shortfalls.Add((goal.AttributeId, actual.UnaugmentedCurrent, goal.TargetUnaugmentedRating));
        }
        return shortfalls;
    }

    private static bool IsAttributeKarmaFundingFinding(string code) => code is
        CharacterCreationAttributeCompletionBlockers.KarmaSpendLimit
        or CharacterCreationCompletionPlanBlockers.KarmaReserveRequired
        or CharacterCreationCompletionPlanBlockers.NuyenReserveRequired
        or CharacterCreationAttributesBlockers.GlobalKarmaExceeded
        or CharacterCreationFinalizationBlockers.GlobalKarmaExceeded
        or CharacterCreationResourcesBlockers.InsufficientCreationKarma;

    internal static IReadOnlyList<string> RequiredProposalBlockers(
        CompletionAssistantProposal? proposal, IReadOnlyList<string> blockers)
        => OptionalAttributeKarmaShortfalls(proposal).Count == 0 ? blockers
            : blockers.Where(code => !proposal!.Evaluation.Value!.Attributes!.Blockers.Contains(code)
                || code != CharacterCreationAttributeCompletionBlockers.KarmaTargetsUnfulfilled
                    && !IsAttributeKarmaFundingFinding(code)).ToArray();

    private void RenderOptionalAttributeKarmaGoals()
    {
        var shortfalls = OptionalAttributeKarmaShortfalls(_proposal);
        if (shortfalls.Count == 0) return;
        string message = _proposal!.Evaluation.Value!.Attributes!.Blockers.Any(IsAttributeKarmaFundingFinding)
            ? Copy("OptionalKarmaFunding", "More attribute recommendations could not be funded within the requested limits. Existing choices and reserves are preserved. Review this proposal before choosing Apply.")
            : Copy("OptionalKarmaGoals", "Some optional attribute goals remain unmet. Existing choices and reserves are preserved. Review this proposal before choosing Apply.");
        Label explanation = NativeTheme.Body(message, NativeTheme.Muted);
        explanation.AutomationId = "creation-completion-optional-karma";
        _body.Add(explanation);
        foreach (var goal in shortfalls)
        {
            Label rating = NativeTheme.Body(CreationFlowStrings.Format("Completion.OptionalKarmaRating",
                "{0}: proposed {1}, optional goal {2}", CreationAllocationStrings.AttributeName(goal.AttributeId),
                goal.Actual, goal.Desired), NativeTheme.Muted);
            rating.AutomationId = "creation-completion-optional-karma-" + goal.AttributeId;
            _body.Add(rating);
        }
    }

    private void AddBlockers(IEnumerable<string> blockers)
    {
        string[] codes = blockers.ToArray();
        bool sourceRecoveryShown = _body.Children.OfType<Label>().Any(label => label.AutomationId == "completion-source-mismatch");
        foreach (string message in codes.Where(code => !sourceRecoveryShown
            || code is not ("completion.android.source-sync-required" or "completion.android.selection-unavailable")).Select(code => code switch
        {
            SuggestionsOpenFailed => Copy("Recovery.OpenFailed", "Starter suggestions could not be displayed. Return to creation and continue editing manually."),
            SuggestionInputsUnverified or "completion.android.execution-identity-invalid" => Copy("Recovery.InputsUnverified", "The app could not verify the character and rules needed for suggestions. Review your saved creation choices and enabled rules, or continue editing manually."),
            SuggestionValidationFailed => Copy("Recovery.ValidationFailed", "The app could not finish validating these suggestions. Review your choices manually in creation. If an original AI request is retained, check its status."),
            HostedRequestPreparationFailed => Copy("Ai.RequestPreparationFailed", "The app could not finish preparing this request. Return to creation and review your choices manually. No suggestion request was sent."),
            HostedRequestResultUnavailable or "completion-ui-load-failed" => HostedRequestFailureText(),
            VehiclePreferenceChanged => VehicleCopy("ReviewChanged", "Vehicle and drone preferences are no longer current. Return to creation and review them again before requesting suggestions."),
            RunnerSessionCoordinator.QualityReviewRequired => Copy("Quality.ReviewUnavailable", "The original request is waiting for quality review. The quality choices and costs could not be displayed here."),
            RunnerSessionCoordinator.QualityReviewExpired => ConfirmedQualityExpiredText(),
            "physical-initiative-source-unavailable" => Copy("Ai.PhysicalInitiativeUnavailable", "The app could not verify this metatype’s physical initiative for suggestions. You can continue editing manually."),
            "creation-complete-fixed-authority-unavailable" => Copy("Ai.CreationAuthorityUnavailable", "The app could not verify the character creation rules needed for suggestions. You can continue editing manually."),
            "creation-complete-assessment-invalid" => Copy("Ai.AssessmentUnavailable", "The app could not verify the assessment needed for suggestions. You can continue editing manually."),
            "creation-effective-policy-coverage-unavailable" => Copy("Recovery.RuleCoverage", "The app could not verify every rule for this build. You can continue editing manually."),
            "creation-sourcebooks-execution-authority-required" or "creation-sourcebooks-reexport-required" or
            "creation-sourcebooks-authority-unavailable" or "creation-sourcebooks-authority-invalid" => Copy("Ai.SourcebooksUnavailable", "The app could not verify the enabled sourcebooks for suggestions. You can continue editing manually."),
            "creation-completion-review-authority-unavailable" => Copy("Ai.ReviewAuthorityUnavailable", "The app could not verify the character review needed for suggestions. You can continue editing manually."),
            "creation-complete-campaign-authority-unavailable" => Copy("Ai.CampaignAuthorityUnavailable", "The app could not verify the campaign requirements for suggestions. You can continue editing manually."),
            "completion.ooda.coverage.weapons.no-evaluated-line" => Copy("Coverage.WeaponsMissing", "These suggestions include no verified weapon. Review your weapon choice manually in creation."),
            "completion.ooda.coverage.armor.no-evaluated-line" => Copy("Coverage.ArmorMissing", "These suggestions include no verified armor. Review your armor choice manually in creation."),
            "completion.ooda.coverage.ammunition.blocked" => Copy("Coverage.AmmunitionBlocked", "These suggestions did not pass the ammunition check. In creation, check your firearms, compatible ammunition and initial load."),
            "completion.ooda.coverage.ammunition.core-coverage-unavailable" => Copy("Coverage.AmmunitionUnavailable", "Ammunition could not be verified for these suggestions. Review ammunition manually in creation."),
            "completion.round.time-budget-unsupported" => Copy("Ai.TimeBudgetUnsupported", "This server cannot accept the requested Finish Character time budget. No new AI round was started. Update the server before starting a new Finish request."),
            "completion.round.complete-capability-unavailable" => Copy("Ai.CompleteUnavailable", "Core cannot yet verify all source, settings, active-effect and campaign requirements for Finish Character. Continue editing manually; no AI completion was accepted."),
            "completion.ai-disabled" => Copy("Ai.Disabled", "Account AI is off or consent was not given. Review your account AI setting before requesting suggestions."),
            "completion.android.preference-unavailable" => Copy("Ai.PreferenceUnavailable", "We couldn’t confirm whether AI is on for this account. Check your connection and try again. No suggestion request was sent."),
            "completion.android.preference-access" => Copy("Ai.PreferenceAccess", "The app couldn’t access your account’s AI setting. Check your account link or continue editing manually. No suggestion request was sent."),
            "completion.android.campaign-expired"
                => Copy("Ai.CampaignExpired", "The campaign check timed out before it finished. Your saved choices are unchanged."),
            "completion-assistant-intent-invalid" or "completion.ooda.input-invalid"
                => Copy("Ai.Setup", "Preview could not validate the current choices. Check the suggested role, skill preferences and native language against your saved choices."),
            "completion-assistant-archetype-baseline-unavailable"
                => Copy("Ai.SkillBaseline", "The skill list for this role could not be verified. Check your saved skills and enabled rules."),
            "completion.ooda.advice.operation-conflict"
                => Copy("Ai.RequestMismatch", "The app could not verify the original request. No suggestions were applied."),
            "completion.ooda.advice.history-conflict"
                => Copy("Ai.HistoryConflict", "The app could not match the suggestion history to the original request. Check the original AI request or continue editing manually."),
            "completion.ooda.advice.data-invalid"
                => Copy("Ai.AdviceInvalid", "The app could not verify the suggested choices. Check the original AI request or review your choices manually in creation."),
            "completion-assistant-snapshot-conflict"
                => Copy("Ai.SavedReview", "This preview no longer matches the saved runner. Return to creation and reopen the saved runner."),
            "completion.ooda.rule-source-execution-unavailable" or "completion.ooda.scope-invalid" or "completion.ooda.authority-invalid" or "completion.ooda.advice.capture-invalid"
                => Copy("Ai.RulesReview", "Preview could not verify the rules for this selection. Check your enabled sourcebooks and creation settings."),
            "completion.ooda.no-candidate-proposed" or "completion.ooda.no-reviewable-proposal"
                => Copy("Ai.NoProposal", "The service returned no suggestions that could be reviewed. Your saved choices are unchanged."),
            "completion.ooda.response-invalid" or "completion.ooda.unvalidated-selection" or "completion.round.invalid"
                => Copy("Ai.ResponseInvalid", "The service could not validate the suggested choices. Nothing was applied."),
            "completion.ooda.observation-not-admissible"
                => Copy("Ai.ObservationInvalid", "The service could not verify the character details needed for this round. Nothing was applied."),
            "completion.round.unavailable"
                => Copy("Ai.RoundUnavailable", "The service could not finish this round. No suggestions were applied."),
            "completion.android.link-required" => Copy("Ai.LinkRequired", "Link your account before asking AI to finish this runner."),
            "completion.android.selection-unavailable" => Copy("Ai.SelectionUnavailable", "The current online runner could not be verified. Check your connection and refresh online runners. If its online copy is missing or older, save and synchronize this runner. Nothing has been changed."),
            "completion.android.source-sync-required" => Copy("Ai.SourceSyncRequired", "Finish could not verify the same saved runner and rules on this device and chummer.run. Synchronize this runner together with its enabled rules, settings and amends, then return for a fresh review. Your character has not been changed."),
            "completion.android.intent-binding-unavailable" => Copy("Ai.IntentUnavailable", "These unsaved preferences or permissions cannot be sent by this AI connection. Keep them, finish the choices in creation, and review again."),
            "completion.android.storage-unavailable" => Copy("Ai.StorageUnavailable", "AI request recovery storage is unavailable. Keep app data and reopen the app before trying again."),
            RunnerSessionCoordinator.CompletionRoundCapacity => AiRoundCapacityText,
            "completion.android.canceled-local" => Copy("Ai.CanceledLocal", "Suggestions were retired on this device. Check the original request to confirm whether the service canceled it."),
            "completion.android.canceled-remote" => Copy("Ai.CanceledRemote", "The service confirmed cancellation. Suggestions are retired; the original request remains retained."),
            "completion.android.pending-original" => Copy("Ai.Pending", "The original request is still unresolved. Check its status later; no paid round will be repeated."),
            "completion.android.missing-original" => Copy("Ai.Missing", "The service could not find the original request. Its identity is retained; a replacement will not be sent."),
            "completion.android.no-operation" => Copy("Ai.NoOperation", "No retained AI request was found for this runner."),
            "completion.android.history-unavailable" => Copy("Ai.HistoryUnavailable", "The service replied, but this device cannot verify the original round history. Continue editing manually; the original request stays retained."),
            "completion.android.hosted-interrupted" => Copy("Ai.Interrupted", "The review was interrupted. Continue the original request to recover its result; no new generation will be requested."),
            "completion.android.hosted-superseded" => Copy("Ai.Superseded", "This result no longer matches the original character or permission. It cannot be used."),
            "completion.android.original-recovery-required" or "completion.quality-bundle.confirmed-review-required"
                => Copy("Ai.RecoveryRequired", "The original AI request needs checking. Use Check original AI request or Stop AI; reopening this page will not repeat it."),
            CompletionQualityFinalReview.AuthorityExpired => Copy("Ai.QualityAuthorityExpired", "The character review took too long to verify account access. Your confirmed choices are saved. Continue character review to check them again."),
            CompletionQualityFinalReview.ReviewChanged => Copy("Quality.ReviewChanged", "The quality review no longer matches the current rules or choices. Continue character review to check it again."),
            "completion.quality-bundle.negative-consent-required" => Copy("Quality.NegativeConsentRequired", "Review the selected negative qualities. Accept each disadvantage you want to keep, or remove that quality."),
            "completion.ooda.stale" => Copy("Stale", "Your runner or account changed. Return to creation and open a fresh review."),
            CharacterCreationFinalizationBlockers.StartingCashChoiceInvalid => CreationAllocationStrings.Get("Finalization.InvalidDiceTotal", "That total does not match these dice. Check your roll and try again."),
            _ => CreationFlowStrings.FinalizationBlocker(code) is var known && known != code ? known
                : Copy("Blocked", "The app could not verify the information needed for suggestions. You can continue editing manually.")
        }).Distinct(StringComparer.Ordinal)) _body.Add(NativeTheme.Body(message, NativeTheme.Danger));
        if (codes.Contains("completion.android.link-required", StringComparer.Ordinal))
            AddAccountLink(CaptureAppearanceGeneration(), _render);
    }

    private string SuggestionLabel(CompletionChoiceIdentity choice) => choice.Domain switch
    {
        CompletionChoiceDomain.Attribute => CreationAllocationStrings.AttributeName(choice.SourceId),
        CompletionChoiceDomain.ActiveSkill => _inputs!.Skills.Authority.ActiveSkills.FirstOrDefault(row => row.SourceSkillId == choice.SourceId) is { } skill
            ? SkillCatalogStrings.SkillName(skill.Kind, skill.SourceSkillId, skill.Name) : Copy("UnknownSkill", "Unavailable skill"),
        CompletionChoiceDomain.KnowledgeSkill => _inputs!.Skills.Authority.KnowledgeSkills.FirstOrDefault(row => row.SourceSkillId == choice.SourceId) is { } knowledge
            ? SkillCatalogStrings.SkillName(knowledge.Kind, knowledge.SourceSkillId, knowledge.Name) : Copy("UnknownSkill", "Unavailable skill"),
        CompletionChoiceDomain.SkillGroup => _inputs!.Skills.Authority.SkillGroups.FirstOrDefault(row => row.GroupId == choice.SourceId) is { } group
            ? SkillCatalogStrings.GroupName(group.Name) : Copy("SkillGroup", "Skill group"),
        _ => Copy("SkillGroup", "Skill group")
    };

    private IEnumerable<string> VisibleRemainingTasks(CompletionAssistantProposal proposal)
    {
        // A confirmed hosted plan carries its own digest. Explain locked legacy
        // allocations in the view without rewriting the signed proposal.
        var keys = proposal.RemainingTasks.Where(key => key != "completion.remaining.finalization-review");
        if (proposal.RemoteQualityAdvice is not null
            && _inputs is { Skills.Attributes.PendingDraft: { PlayerChosenAttributeIds: null } } inputs
            && inputs.SnapshotDigest == proposal.Intent.InputsSnapshotDigest
            && proposal.Request.Attributes.PermittedAttributeOrder.Count == 0
            && proposal.Evaluation.Value?.Attributes?.Preview is { } preview
            && (preview.NormalPointBudget.Remaining > proposal.Intent.Reserves.NormalAttributePoints
                || preview.SpecialPointBudget.Remaining > proposal.Intent.Reserves.SpecialAttributePoints))
            keys = keys.Append(CompletionAssistantRules.AttributeChoiceIntentRequired);
        return keys.Distinct(StringComparer.Ordinal);
    }

    private static string RemainingTask(string key) => key switch
    {
        "completion.remaining.practical-loadout" => Copy("Loadout", "Basic supplies, a weapon and armor do not make a complete loadout."),
        "completion.remaining.ammo-modifications-rated-gear" => Copy("LoadoutExtras", "Review ammunition, modifications and rated gear in creation; these are not included in the weapon and armor suggestions."),
        "completion.remaining.ammo-binding-loading-modifications" => Copy("AmmoExtras", "Loose ammunition may be proposed. Weapon assignment, loading and modifications still need review."),
        "completion.remaining.commlinks-rated-gear-child-graphs" => Copy("AdvancedGear", "Commlinks, rated gear and bundled accessories are not included in these suggestions."),
        "completion.remaining.weapon-choices" => Copy("WeaponNeeded", "Review your weapon choices in creation."),
        "completion.remaining.armor-choices" => Copy("ArmorNeeded", "Review your armor choices in creation."),
        "completion.remaining.identity-review" => Copy("Identity", "Review your name, identity and story yourself."),
        "completion.remaining.starter-targets" => Copy("Targets", "Some starter targets are locked, unavailable or unmet. They are advice, not automatic permission to change your choices."),
        "completion.remaining.magic-choices" or "completion.remaining.magic-evaluation" => Copy("Magic", "Review the magic choices required by your talent."),
        "completion.remaining.skills-choices" or "completion.remaining.skills-evaluation" => Copy("SkillsNeeded", "Review skills, native language and any unallocated skill points."),
        "completion.remaining.attributes-choices" or "completion.remaining.attributes-evaluation" => Copy("AttributesNeeded", "Review your attribute allocations."),
        "completion.remaining.attribute-choice-intent" => Copy("AttributeChoiceIntent", "Your saved attribute allocation stays unchanged. The assistant cannot tell which values you deliberately kept, so finish any remaining attribute points in creation."),
        "completion.remaining.lifestyle-choices" or "completion.remaining.lifestyle-evaluation" => Copy("LifestyleNeeded", "Review your lifestyle and starting-cash selection."),
        "completion.remaining.contacts-choices" or "completion.remaining.contacts-evaluation" => Copy("ContactsNeeded", "Review your contacts."),
        "completion.remaining.resources-choices" or "completion.remaining.resources-evaluation" => Copy("ResourcesNeeded", "Review your creation funding."),
        "completion.remaining.gear-choices" or "completion.remaining.gear-evaluation" => Copy("GearNeeded", "Review your equipment choices."),
        "completion.remaining.qualities-choices" or "completion.remaining.qualities-evaluation" => Copy("QualitiesNeeded", "Review your qualities."),
        _ => Copy("ManualNeeded", "This part still needs manual review in creation.")
    };

    private static string ArchetypeLabel(string id) => id switch
    {
        CompletionAssistantRules.GeneralSurvivor => Copy("Archetype.General", "General survivor"),
        CompletionAssistantRules.StreetSamurai => Copy("Archetype.Samurai", "Street samurai"),
        CompletionAssistantRules.Face => Copy("Archetype.Face", "Face"),
        CompletionAssistantRules.Mage => Copy("Archetype.Mage", "Mage"),
        CompletionAssistantRules.Decker => Copy("Archetype.Decker", "Decker"),
        CompletionAssistantRules.Rigger => Copy("Archetype.Rigger", "Rigger"),
        CharacterCreationMagicResonanceKinds.Adept => CreationAllocationStrings.Get("Completion.Archetype.Adept", "Adept"),
        CharacterCreationMagicResonanceKinds.MysticAdept => CreationAllocationStrings.Get("Completion.Archetype.MysticAdept", "Mystic adept"),
        CharacterCreationMagicResonanceKinds.Technomancer => CreationAllocationStrings.Get("Completion.Archetype.Technomancer", "Technomancer"),
        CharacterCreationMagicResonanceKinds.ArtificialIntelligence => CreationAllocationStrings.Get("Completion.Archetype.ArtificialIntelligence", "Artificial intelligence"),
        _ => CreationAllocationStrings.Get("Completion.Archetype.Unknown", "Other suggestion style")
    };

    internal sealed record FinalReviewRow(string Area, string Label, string Value, bool Retained = false, bool Setup = false);

    private static void AddReviewGroups(VerticalStackLayout parent, IEnumerable<FinalReviewRow> rows)
    {
        foreach (var group in rows.GroupBy(row => row.Area))
        {
            parent.Add(NativeTheme.Eyebrow(group.Key));
            foreach (var row in group)
                parent.Add(NativeTheme.Body(row.Label + ": " + row.Value));
        }
    }

    // Core deltas describe the complete projected graph, including baseline assignments.
    // This is display only: compare admitted original rows, never alter the review or its digest.
    internal static IReadOnlyList<FinalReviewRow> FinalReviewRows(
        IEnumerable<CharacterCreationFinalizationDelta> deltas, CharacterCreationCompletionReviewInputs inputs,
        CharacterCreationCompletionPlan plan)
    {
        List<FinalReviewRow> rows = [];
        foreach (var delta in deltas.OrderBy(row => row.Order))
        {
            string area = Copy("Review.Other", "Other reviewed details");
            string label = Copy("Review.Unknown", "Choice details unavailable");
            string? before = delta.BeforeValue, after = delta.AfterValue;
            bool retained = false, setup = false;
            bool names = false;
            string? skillKarmaDetails = null;
            switch (delta.Kind)
            {
                case CharacterCreationFinalizationDeltaKinds.Build:
                    area = Copy("Review.Build", "Build choices");
                    var assignment = inputs.Skills.PrerequisiteDraft.Assignments.FirstOrDefault(row =>
                        delta.DeltaId == "priority:" + row.CategoryId && delta.TargetId == row.CategoryId
                        && delta.AfterValue == string.Create(CultureInfo.InvariantCulture, $"{row.Rank},{row.SumToTenValue}"));
                    if (assignment is not null && assignment.Rank is "A" or "B" or "C" or "D" or "E")
                    {
                        label = WizardStrings.PriorityCategory(assignment.CategoryId, label);
                        after = inputs.Skills.PrerequisiteDraft.BuildMethod switch
                        {
                            CharacterCreationBuildMethods.Priority => CreationFlowStrings.Format("Completion.Review.Priority", "Priority {0}", assignment.Rank),
                            CharacterCreationBuildMethods.SumToTen => CreationFlowStrings.Format("Completion.Review.SumToTen", "{0} ({1} Sum-to-Ten points)", assignment.Rank, assignment.SumToTenValue),
                            _ => Copy("Review.Unknown", "Choice details unavailable")
                        };
                        before = after;
                        retained = names = true;
                    }
                    else if (delta.DeltaId == "qualities:karma-adjustment")
                        label = Copy("Review.QualityKarma", "Quality Karma after limits and rebates");
                    break;
                case CharacterCreationFinalizationDeltaKinds.Metatype:
                    area = Copy("Review.Build", "Build choices");
                    label = Copy("Review.Metatype", "Metatype");
                    var heritage = inputs.Skills.PrerequisiteDraft.HeritageSelection;
                    retained = heritage is not null && heritage.MetatypeSourceId == delta.TargetId && heritage.MetatypeName == after;
                    if (retained) before = after;
                    before = before is null ? null : MagicCatalogStrings.MetatypeName(before);
                    after = after is null ? null : MagicCatalogStrings.MetatypeName(after);
                    names = true;
                    break;
                case CharacterCreationFinalizationDeltaKinds.Attribute:
                    area = Copy("Review.Attributes", "Attributes");
                    label = CreationAllocationStrings.AttributeName(delta.TargetId);
                    if (label == delta.TargetId) label = Copy("Review.Unknown", "Choice details unavailable");
                    if (inputs.Skills.Attributes.Attributes.FirstOrDefault(row => row.AttributeId == delta.TargetId) is { } attribute)
                        before = attribute.Current.ToString(CultureInfo.InvariantCulture);
                    retained = before == after;
                    break;
                case CharacterCreationFinalizationDeltaKinds.Skill:
                    area = Copy("Review.Skills", "Skills and languages");
                    var skill = plan.Review.Skills?.Skills.FirstOrDefault(row =>
                        delta.DeltaId == $"skill:{row.Kind}:{row.SourceSkillId}");
                    if (skill is not null)
                    {
                        label = SkillCatalogStrings.SkillName(skill.Kind, skill.SourceSkillId, skill.Name);
                        var purchase = plan.Selections.SkillKarmaPurchases?.FirstOrDefault(row =>
                            row.Kind == skill.Kind && row.SourceSkillId == skill.SourceSkillId);
                        if (purchase is not null)
                        {
                            if (ReviewedSkillKarmaPurchase(inputs, plan.Review, purchase) is null
                                || delta.TargetId != skill.SourceSkillId || delta.KarmaCost != skill.KarmaCost
                                || delta.AfterValue != skill.EffectiveRating?.ToString(CultureInfo.InvariantCulture))
                            {
                                before = null;
                                after = Copy("Karma.PurchaseUnavailable", "The exact skill purchase and its Karma cost could not be reviewed.");
                                names = true;
                                break;
                            }
                            label = SkillKarmaName(skill);
                            skillKarmaDetails = SkillKarmaDetails(skill);
                        }
                        var original = inputs.Skills.SavedSkillsState?.Skills.FirstOrDefault(row => row.Kind == skill.Kind && row.SourceSkillId == skill.SourceSkillId);
                        var allocation = inputs.Skills.Allocations.FirstOrDefault(row => row.Kind == skill.Kind && row.SourceSkillId == skill.SourceSkillId);
                        before = original is not null ? SkillValue(original.IsNativeLanguage, original.EffectiveRating)
                            : allocation is not null ? SkillValue(allocation.IsNativeLanguage, allocation.Rating) : null;
                        after = SkillValue(skill.IsNativeLanguage, skill.EffectiveRating);
                        // Specializations are part of a skill choice, even when its rating is unchanged.
                        string? oldSpecialization = original?.SpecializationName
                            ?? inputs.Skills.Authority.ActiveSkills.Concat(inputs.Skills.Authority.KnowledgeSkills)
                                .FirstOrDefault(row => row.Kind == skill.Kind && row.SourceSkillId == skill.SourceSkillId)
                                ?.Specializations.FirstOrDefault(row => row.OptionId == allocation?.SpecializationOptionId)?.Name;
                        if (oldSpecialization is not null) before += " (" + SafeReviewName(SkillCatalogStrings.SpecializationName(skill.Kind, skill.SourceSkillId, skill.Name, oldSpecialization)) + ")";
                        if (skill.SpecializationName is { } specialization) after += " (" + SafeReviewName(SkillCatalogStrings.SpecializationName(skill.Kind, skill.SourceSkillId, skill.Name, specialization)) + ")";
                        retained = purchase is null && before == after;
                        names = true;
                    }
                    break;
                case CharacterCreationFinalizationDeltaKinds.SkillGroup:
                    area = Copy("Review.Skills", "Skills and languages");
                    if (inputs.Skills.Authority.SkillGroups.FirstOrDefault(row => row.GroupId == delta.TargetId) is { } group)
                    {
                        label = SkillCatalogStrings.GroupName(group.Name);
                        before = (inputs.Skills.SavedSkillsState?.SkillGroups.FirstOrDefault(row => row.GroupId == group.GroupId)?.Rating
                            ?? inputs.Skills.GroupAllocations.FirstOrDefault(row => row.GroupId == group.GroupId)?.Rating)?.ToString(CultureInfo.InvariantCulture);
                        retained = before == after;
                    }
                    break;
                case CharacterCreationFinalizationDeltaKinds.Quality:
                    area = Copy("Review.Qualities", "Qualities");
                    if (Guid.TryParse(delta.TargetId, out var qualityId) && delta.TargetName is { } qualityName)
                        label = QualityCatalogStrings.Name(qualityId, qualityName);
                    retained = RunnerSessionCoordinator.RetainedCompletionQualityIds(inputs).Any(id => delta.DeltaId == "quality:" + id)
                        || delta.DeltaId.StartsWith("talent-quality:", StringComparison.Ordinal)
                        || delta.DeltaId.StartsWith("racial-quality:", StringComparison.Ordinal);
                    if (retained) before = after;
                    names = after == delta.TargetName;
                    if (names) { after = label; if (retained) before = after; }
                    break;
                case CharacterCreationFinalizationDeltaKinds.Gear:
                case "weapon":
                case "armor":
                    area = Copy("Review.Equipment", "Equipment");
                    label = delta.TargetName ?? label;
                    if (delta.Kind == CharacterCreationFinalizationDeltaKinds.Gear)
                        before = inputs.Lifestyles.Gear.State.PendingDraft?.Lines.FirstOrDefault(row => delta.DeltaId == "gear:" + row.OptionId)?.Quantity.ToString(CultureInfo.InvariantCulture);
                    else if (delta.Kind == "weapon")
                        before = inputs.Loadout?.OriginalSelections.Weapons.FirstOrDefault(row => row.OptionId == delta.TargetId)?.Quantity.ToString(CultureInfo.InvariantCulture);
                    else
                        before = inputs.Loadout?.OriginalSelections.Armor.FirstOrDefault(row => row.OptionId == delta.TargetId)?.Quantity.ToString(CultureInfo.InvariantCulture);
                    retained = before == after;
                    if (delta.DeltaId.StartsWith("talent-gear:", StringComparison.Ordinal))
                    { before = after; retained = names = true; }
                    else label = CreationFlowStrings.Format("Completion.Review.Quantity", "{0} · quantity", SafeReviewName(label));
                    break;
                case "contact":
                    area = Copy("Review.Contacts", "Contacts and lifestyle");
                    var contact = plan.Selections.Contacts.FirstOrDefault(row => row.ContactId.ToString("D") == delta.TargetId);
                    var oldContact = inputs.Contacts.Contacts.FirstOrDefault(row => row.ContactId.ToString("D") == delta.TargetId);
                    label = Copy("Review.Contact", "Contact");
                    before = oldContact is null ? null : ContactValue(oldContact);
                    after = contact is null ? delta.AfterValue : ContactValue(contact) + ContactPointPrice(plan.Review, contact.ContactId);
                    retained = oldContact is not null && oldContact == contact;
                    names = true;
                    break;
                case "lifestyle":
                    area = Copy("Review.Contacts", "Contacts and lifestyle");
                    var home = plan.Review.Lifestyles?.Lifestyles.FirstOrDefault(row => row.Configuration.LifestyleId.ToString("D") == delta.TargetId);
                    var oldHome = inputs.Lifestyles.Lifestyles.FirstOrDefault(row => row.LifestyleId.ToString("D") == delta.TargetId);
                    // Only the admitted configuration supplies a home name; raw delta keys are not labels.
                    if (home is not null)
                    {
                        label = SafeReviewName(home.Configuration.Name);
                        if (!string.Equals(home.Configuration.Name, home.BaseLifestyleName, StringComparison.Ordinal))
                            label += " (" + SafeReviewName(home.BaseLifestyleName) + ")";
                    }
                    before = oldHome?.Increments.ToString(CultureInfo.InvariantCulture);
                    retained = home is not null && oldHome is not null
                        && CharacterCreationFinalizationDigest.Compute(oldHome) == CharacterCreationFinalizationDigest.Compute(home.Configuration);
                    label = CreationFlowStrings.Format("Completion.Review.Increments", "{0} · periods", SafeReviewName(label));
                    break;
                case CharacterCreationFinalizationDeltaKinds.MagicResonance:
                    area = Copy("Review.Magic", "Magic and resonance");
                    var catalog = inputs.Magic.Authority;
                    var option = catalog.Traditions.Concat(catalog.Streams).Concat(catalog.Spells).Concat(catalog.ComplexForms).Concat(catalog.AdeptPowers)
                        .FirstOrDefault(row => delta.DeltaId == row.Identity.Kind + ":" + row.Identity.SourceId);
                    if (option is not null)
                    {
                        string optionName = MagicCatalogStrings.OptionName(option.Identity.Kind, option.Identity.SourceId, option.Name);
                        label = option.Identity.Kind switch
                        {
                            CharacterCreationMagicResonanceKinds.Tradition => Copy("MagicTradition", "Tradition"),
                            CharacterCreationMagicResonanceKinds.Stream => Copy("MagicStream", "Stream"),
                            CharacterCreationMagicResonanceKinds.Spell => Copy("MagicSpell", "Spell"),
                            CharacterCreationMagicResonanceKinds.ComplexForm => Copy("MagicComplexForm", "Complex form"),
                            _ => optionName
                        };
                        var original = inputs.Magic.Selections;
                        retained = original.Tradition == option.Identity || original.Stream == option.Identity
                            || original.Spells.Contains(option.Identity) || original.ComplexForms.Contains(option.Identity);
                        after = optionName;
                        before = retained ? after : null;
                        if (option.Identity.Kind == CharacterCreationMagicResonanceKinds.AdeptPower)
                        {
                            label = optionName;
                            before = original.AdeptPowers.FirstOrDefault(row => row.Identity == option.Identity)?.Levels.ToString(CultureInfo.InvariantCulture);
                            after = plan.Selections.MagicSelections.AdeptPowers.FirstOrDefault(row => row.Identity == option.Identity)?.Levels.ToString(CultureInfo.InvariantCulture);
                            retained = before == after && before is not null;
                        }
                        names = true;
                    }
                    else if (delta.DeltaId == "talent-flag:" + delta.TargetId && after == "True"
                        && delta.TargetId is "magenabled" or "resenabled" or "depenabled" or "adept" or "magician" or "technomancer" or "ai")
                    {
                        label = delta.TargetId switch
                        {
                            "magenabled" => Copy("Review.MagicEnabled", "Magic attribute enabled"),
                            "resenabled" => Copy("Review.ResonanceEnabled", "Resonance attribute enabled"),
                            "depenabled" => Copy("Review.DepthEnabled", "Depth attribute enabled"),
                            "adept" => Copy("Review.Adept", "Adept talent"),
                            "magician" => Copy("Review.Magician", "Magician talent"),
                            "technomancer" => Copy("Review.Technomancer", "Technomancer talent"),
                            "ai" => Copy("Review.Ai", "AI talent"),
                            _ => label
                        };
                        // These are effects of the unchanged, admitted talent, not new talent choices.
                        before = after = Copy("Review.Enabled", "Enabled");
                        retained = names = true;
                    }
                    else if (delta.DeltaId == "mystic-adept:power-points")
                    {
                        label = Copy("Review.PowerPoints", "Purchased power points");
                        before = inputs.Magic.Selections.MysticAdeptPowerPoints.ToString(CultureInfo.InvariantCulture);
                        retained = before == after;
                    }
                    break;
                case CharacterCreationFinalizationDeltaKinds.Resources:
                    area = Copy("Review.Resources", "Resources and carryover");
                    label = delta.DeltaId switch
                    {
                        "resources:starting-nuyen" => Copy("Review.Funding", "Creation funds"),
                        "resources:remaining-nuyen" => Copy("NuyenBefore", "Creation nuyen remaining"),
                        "carryover:karma" => Copy("Review.KarmaCarryover", "Karma carried into Career"),
                        "carryover:nuyen" => Copy("Review.NuyenCarryover", "Nuyen carried into Career"),
                        "starting-cash:lifestyle" => Copy("Review.CashLifestyle", "Starting-cash lifestyle"),
                        "starting-cash:dice" => Copy("Review.CashDice", "Starting-cash dice total"),
                        "starting-cash:nuyen" => Copy("Review.CashAdded", "Nuyen after starting cash"),
                        _ => label
                    };
                    names = delta.DeltaId == "starting-cash:lifestyle";
                    break;
                case CharacterCreationFinalizationDeltaKinds.Lifecycle:
                    area = Copy("Review.Career", "Career");
                    if (delta.TargetId == "created" && before == "False" && after == "True")
                    {
                        rows.Add(new(area, Copy("Review.Mode", "Mode"), Copy("CareerTransition", "Creation → Career")));
                        continue;
                    }
                    if (delta.DeltaId == "career-initialization:" + delta.TargetId)
                    {
                        setup = true;
                        area = Copy("Review.Setup", "Career setup");
                        label = delta.TargetId switch
                        {
                            "streetcred" => Copy("Review.StreetCred", "Street Cred"),
                            "notoriety" => Copy("Review.Notoriety", "Notoriety"),
                            "publicawareness" => Copy("Review.PublicAwareness", "Public Awareness"),
                            "burntstreetcred" => Copy("Review.BurntStreetCred", "Spent Street Cred"),
                            "expenses" => Copy("Review.Expenses", "Expense history"),
                            "improvements" => Copy("Review.Effects", "Effects"),
                            "contacts" => Copy("Review.ContactList", "Contact list"),
                            _ => label
                        };
                    }
                    break;
            }
            string value = retained ? CreationFlowStrings.Format("Completion.Review.Retained", "{0} · retained", ReviewValue(after, names))
                : before is null ? ReviewValue(after, names)
                : CreationFlowStrings.Format("Completion.Review.BeforeAfter", "before {0} → after {1}", ReviewValue(before, names), ReviewValue(after, names));
            if (skillKarmaDetails is not null) value += " · " + skillKarmaDetails;
            if (delta.KarmaCost != 0 || delta.NuyenCost != 0 || skillKarmaDetails is not null)
                value += " · " + CreationFlowStrings.Format("Completion.Review.Cost", "reviewed total: {0} Karma, {1} ¥", Number(delta.KarmaCost), Number(delta.NuyenCost));
            rows.Add(new(area, SafeReviewName(label), value, retained, setup));
        }
        return rows;
    }

    private static string ContactPointPrice(CharacterCreationCompletionReview review, Guid id)
    {
        var priced = review.Contacts?.Contacts.SingleOrDefault(row => row.ContactId == id);
        if (priced is not { CountsAgainstHighPlacesBudget: true }) return string.Empty;
        return CreationFlowStrings.Format("Completion.ContactPointPrice", " · {0} Friends in High Places contact points",
            priced.ContactPointCost);
    }

    private static string? SkillValue(bool native, int? rating) => native ? CreationKarmaCopy.NativeLanguage : rating?.ToString(CultureInfo.InvariantCulture);
    private static string ContactValue(CharacterCreationKarmaContactSelection contact) => CreationFlowStrings.Format(
        "Completion.ContactAddition", "{0} · Connection {1}, Loyalty {2}", SafeReviewName(contact.Identity.Name), contact.Connection, contact.Loyalty);
    private static string ReviewValue(string? value, bool name) => string.IsNullOrEmpty(value) ? "—"
        : name ? SafeReviewName(value)
        : decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
            ? Number(number) : Copy("Review.Unknown", "Choice details unavailable");

    // Punctuation belongs in real names (for example, Dr.-Singer-Schule).
    // Unknown delta semantics are handled by their typed branches, not guessed from punctuation.
    private static string SafeReviewName(string? value) => string.IsNullOrWhiteSpace(value)
        || System.Text.RegularExpressions.Regex.IsMatch(value,
            @"(?i)[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}|\b[0-9a-f]{32,}\b|\binternal[._:/][a-z0-9_.:/-]+\b")
        ? Copy("Review.Unknown", "Choice details unavailable") : value;
    private Guid? SelectedLifestyleId(CharacterCreationCompletionReviewInputs inputs)
    {
        var source = _cashSources.FirstOrDefault(row => row.AuthorityDigest == _cashDigest);
        var option = inputs.Lifestyles.Authority.LifestyleOptions.FirstOrDefault(row => row.SourceId.ToString("D") == source?.SourceId);
        return option is null ? null : inputs.Lifestyles.Lifestyles.FirstOrDefault(row => row.BaseLifestyleOptionId == option.OptionId)?.LifestyleId;
    }
    private bool InputsCurrent() => _display is { } display && CompletionRunnerCurrent(display)
        && _inputs is not null && Coordinator.IsCreationCompletionInputsCurrent(_inputs);
    private bool IsCurrentPage(long appearance) => _visible && IsCurrentAppearanceGeneration(appearance)
        && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    private bool Current(long appearance, long render) => IsCurrentPage(appearance) && render == _render && InputsCurrent();
    private bool CurrentInput(long appearance, long version) => IsCurrentPage(appearance) && !_leaving
        && !ReadToken.IsCancellationRequested && version == _inputVersion && InputsCurrent();
    private CancellationToken ReadToken => _reads?.Token ?? new CancellationToken(canceled: true);
    private static string Number(decimal? value) => value?.ToString("0.##", CultureInfo.CurrentCulture) ?? "—";
    internal static string LocalHistoryUnavailableText => Copy("Ai.LocalHistoryUnavailable",
        "Local completion history is unavailable. Try restarting the app once. If this keeps happening, return to manual Creation. Keep your app data and don’t send another request.");

    internal static string Copy(string key, string fallback) => CreationFlowStrings.Get("Completion." + key, fallback);
}
