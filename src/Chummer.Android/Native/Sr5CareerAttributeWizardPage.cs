using System.Globalization;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed record Sr5CareerAttributeWizardDependencies(
    Sr5CareerAttributeCheckpointStore Store,
    ISr5CareerAttributeCheckpointAuthority CheckpointAuthority);

/// <summary>
/// Phone-deep first step. The page only selects an exact Core quote and creates
/// a durable review checkpoint; no mutation is reachable from this surface.
/// </summary>
public sealed class Sr5CareerAttributeWizardPage : NativePageBase
{
    private readonly CareerAttributeAdvanceEditorState _editor;
    private readonly IReadOnlyList<CharacterCareerAttributeAdvanceQuote> _attributeChoices;
    private readonly Sr5CareerAttributeCoordinator _authority;
    private readonly Sr5CareerAttributeCheckpointStore _store;
    private readonly ISr5CareerAttributeCheckpointAuthority _checkpointAuthority;
    private readonly VerticalStackLayout _choices;
    private readonly VerticalStackLayout _pending;
    private readonly Label _pendingSummary;
    private readonly Label _pendingBurnedEdge;
    private readonly Label _liveBalance;
    private readonly Picker _attributes;
    private readonly Label _rating;
    private readonly Label _cost;
    private readonly Label _blocker;
    private readonly Label _recovery;
    private readonly Button _review;
    private readonly Button _resume;
    private readonly Button _resolve;
    private readonly Button _abandon;
    private CharacterCareerAttributeAdvanceQuote? _selected;
    private Sr5CareerAttributeDraft? _recoveryDraft;
    private Sr5CareerAttributeCheckpoint? _checkpoint;
    private int _automaticResolutionStarted;
    private bool _checkpointLoaded;
    private bool _checkpointBlocked;
    private bool _checkingAdvancement;
    private long _checkpointReadGeneration;

    public Sr5CareerAttributeWizardPage(
        RunnerSessionCoordinator coordinator,
        CareerAttributeAdvanceEditorState editor)
        : this(coordinator, editor, CreateDependencies(coordinator, editor))
    {
    }

    private Sr5CareerAttributeWizardPage(
        RunnerSessionCoordinator coordinator,
        CareerAttributeAdvanceEditorState editor,
        Sr5CareerAttributeWizardDependencies dependencies)
        : this(
            coordinator,
            editor,
            new Sr5CareerAttributeCoordinator(
                new RunnerSessionSr5CareerAttributePresenter(coordinator),
                dependencies.CheckpointAuthority),
            dependencies.Store,
            dependencies.CheckpointAuthority)
    {
    }

    private static Sr5CareerAttributeWizardDependencies CreateDependencies(
        RunnerSessionCoordinator coordinator,
        CareerAttributeAdvanceEditorState editor)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(editor);
        PreferencesSr5CareerCheckpointOwnerAuthority ownerAuthority = new();
        var account = coordinator.State.DisplayOwnerContext;
        Sr5CareerAttributeLiveCheckpointAuthority checkpointAuthority = new(
            ownerAuthority,
            editor,
            () => new RunnerSessionSr5CareerAttributePresenter(coordinator).Binding, coordinator,
            account, () => coordinator.TryAcquireDamageJournalOwner(account, editor.WorkspaceId, out var lease) ? lease : null,
            standaloneReview: true,
            selectionGeneration: () => coordinator.RunnerSelectionGeneration);
        return new(
            Sr5CareerAttributeCheckpointStore.CreateDefault(checkpointAuthority),
            checkpointAuthority);
    }

    internal Sr5CareerAttributeWizardPage(
        RunnerSessionCoordinator coordinator,
        CareerAttributeAdvanceEditorState editor,
        Sr5CareerAttributeCoordinator authority,
        Sr5CareerAttributeCheckpointStore store,
        ISr5CareerAttributeCheckpointAuthority checkpointAuthority) : base(coordinator)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        _authority = authority ?? throw new ArgumentNullException(nameof(authority));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _checkpointAuthority = checkpointAuthority
            ?? throw new ArgumentNullException(nameof(checkpointAuthority));
        Sr5CareerRunnerGuard.RequireCreated(
            new RunnerSessionSr5CareerAttributePresenter(coordinator).Binding);
        if (coordinator.State.WorkspaceId != editor.WorkspaceId
            || coordinator.State.ContentRevision != editor.ContentRevision)
        {
            throw new InvalidOperationException(
                Text("The SR5 Attribute route requires the current exact runner revision."));
        }

        _attributeChoices = Sr5CareerAttributeChoices.ForPicker(editor);
        _selected = _attributeChoices.FirstOrDefault();
        Title = Text("Advance attribute");
        AutomationId = Sr5CareerWizardRoutes.AttributeChoose;

        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(Text("SR5 Career · 1 of 3")));
        _choices = new VerticalStackLayout { Spacing = 14 };
        body.Add(_choices);
        _choices.Add(NativeTheme.Title(Text("Choose an attribute")));

        _choices.Add(NativeTheme.FieldLabel(Text("Attribute")));
        _attributes = NativeTheme.WithColors(new Picker
        {
            AutomationId = "sr5-career-attribute-picker",
            Title = Text("Saved attribute"),
            ItemsSource = _attributeChoices.Select(AttributeLabel).ToArray(),
            SelectedIndex = _attributeChoices.Count > 0 ? 0 : -1,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _attributes.SelectedIndexChanged += (_, _) => SelectAttribute();
        _choices.Add(_attributes);

        _rating = NativeTheme.Body(string.Empty, NativeTheme.Text);
        _rating.AutomationId = "sr5-career-attribute-rating";
        _choices.Add(_rating);
        _cost = NativeTheme.Body(string.Empty, NativeTheme.Text);
        _cost.AutomationId = "sr5-career-attribute-cost";
        _choices.Add(_cost);
        _pending = new VerticalStackLayout { Spacing = 8 };
        _pending.Add(NativeTheme.Title(Text("Review advancement")));
        _pendingSummary = NativeTheme.Body(string.Empty, NativeTheme.Text);
        _pendingSummary.AutomationId = "sr5-career-attribute-pending-summary";
        _pending.Add(_pendingSummary);
        _pendingBurnedEdge = NativeTheme.Body(string.Empty, NativeTheme.Text);
        _pendingBurnedEdge.AutomationId = "sr5-career-attribute-pending-burned-edge";
        _pending.Add(_pendingBurnedEdge);
        _liveBalance = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _liveBalance.AutomationId = "sr5-career-attribute-live-balance";
        _pending.Add(_liveBalance);
        body.Add(_pending);
        _blocker = NativeTheme.Body(string.Empty, NativeTheme.Danger);
        _blocker.AutomationId = "sr5-career-attribute-blocker";
        body.Add(_blocker);
        _recovery = NativeTheme.Body(Text("Checking saved advancement…"), NativeTheme.Muted);
        _recovery.AutomationId = "sr5-career-attribute-recovery";
        body.Add(_recovery);

        if (editor.OmittedAttributeCount > 0 || editor.OmittedReceiptCount > 0)
        {
            Label omitted = NativeTheme.Body(
                Format(
                    "{0} attribute quote(s) and {1} receipt(s) were omitted because exact authority could not be reproduced.",
                    editor.OmittedAttributeCount.ToString(CultureInfo.InvariantCulture),
                    editor.OmittedReceiptCount.ToString(CultureInfo.InvariantCulture)),
                NativeTheme.Danger);
            omitted.AutomationId = "sr5-career-attribute-omitted";
            _choices.Add(NativeTheme.Card(omitted));
        }

        _review = NativeTheme.PrimaryButton(Text("Review exact advancement"));
        _review.AutomationId = "sr5-career-attribute-review";
        _review.Clicked += async (_, _) => await RunAsync(OpenReviewAsync);
        body.Add(_review);
        _resume = NativeTheme.SecondaryButton(Text("Resume reviewed advancement"));
        _resume.AutomationId = "sr5-career-attribute-resume";
        _resume.Clicked += async (_, _) => await RunAsync(ResumeReviewAsync);
        body.Add(_resume);
        _resolve = NativeTheme.PrimaryButton(Text("Check saved result"));
        _resolve.AutomationId = "sr5-career-attribute-resolve-outcome";
        _resolve.Clicked += async (_, _) => await RunAsync(ResolveCheckpointAsync);
        body.Add(_resolve);
        _abandon = NativeTheme.SecondaryButton(Text("Abandon reviewed draft"));
        _abandon.AutomationId = "sr5-career-attribute-abandon-reviewed";
        _abandon.Clicked += async (_, _) => await RunAsync(AbandonReviewedAsync);
        body.Add(_abandon);

        Content = new ScrollView { Content = body };
        RefreshEnabledState();
    }

    protected override async Task PrepareForAppearanceRefreshAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Coordinator.Changed -= OnRecoveryContextChanged;
        Coordinator.Changed += OnRecoveryContextChanged;
        // A child review page may have durably moved Applying back to
        // Reviewed, or forward to Applied, while this chooser was hidden.
        // Re-read the journal before deciding whether recovery may run.
        await LoadRecoveryCheckpointAsync(cancellationToken);
        RefreshEnabledState();
        if (RecoveryView().CanCheck
            && Interlocked.CompareExchange(ref _automaticResolutionStarted, 1, 0) == 0)
        {
            await RunAsync(ResolveCheckpointAsync);
        }
        cancellationToken.ThrowIfCancellationRequested();
    }

    protected override void Refresh() => RefreshEnabledState();

    protected override void OnPageActionAvailabilityChanged() => RefreshEnabledState();

    protected override void OnDisappearing()
    {
        Coordinator.Changed -= OnRecoveryContextChanged;
        base.OnDisappearing();
        _checkpointLoaded = false;
        ++_checkpointReadGeneration;
        _recovery.Text = string.Empty;
        RefreshEnabledState();
    }

    private void OnRecoveryContextChanged(object? sender, EventArgs args)
    {
        long appearance = CaptureAppearanceGeneration();
        void RefreshCurrent()
        {
            if (IsCurrentAppearanceGeneration(appearance) && _checkpointLoaded) RefreshEnabledState();
        }
        // The base page defers normal refreshes during a lookup. Private
        // reviewed details must still disappear as soon as their context changes.
        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(RefreshCurrent);
        else RefreshCurrent();
    }

    private Sr5CareerAttributeRecoveryView RecoveryView()
        => Sr5CareerAttributeRecoveryView.Create(
            _checkpointLoaded && !_checkpointBlocked,
            _checkpointAuthority.CurrentOwnerId,
            new RunnerSessionSr5CareerAttributePresenter(Coordinator).Binding,
            _editor,
            _checkpoint,
            _checkpoint is not null && _recoveryDraft is not null
                && _checkpoint.MatchesActionDraft(_recoveryDraft)
                && _checkpointAuthority.OwnsReviewed(_checkpoint),
            _checkpoint is not null && _checkpointAuthority.OwnsCurrentRunner(_checkpoint));

    private static string AttributeLabel(CharacterCareerAttributeAdvanceQuote attribute)
        => attribute.KarmaCost >= 0
            ? Format(
                "{0} · {1} → {2} · {3} Karma",
                attribute.DisplayName,
                attribute.EffectiveValue.ToString(CultureInfo.InvariantCulture),
                attribute.TargetValue.ToString(CultureInfo.InvariantCulture),
                attribute.KarmaCost.ToString(CultureInfo.InvariantCulture))
            : Format(
                "{0} · {1} → {2} · blocked",
                attribute.DisplayName,
                attribute.EffectiveValue.ToString(CultureInfo.InvariantCulture),
                attribute.TargetValue.ToString(CultureInfo.InvariantCulture));

    private void SelectAttribute()
    {
        if (!RecoveryView().CanChoose) return;
        _selected = _attributes.SelectedIndex >= 0
            && _attributes.SelectedIndex < _attributeChoices.Count
            ? _attributeChoices[_attributes.SelectedIndex]
            : null;
        RefreshEnabledState();
    }

    private void RefreshEnabledState()
    {
        var view = RecoveryView();
        bool discard = CanDiscardSuperseded();
        bool showChoices = view.CanChoose || view.CanResume;
        _choices.IsVisible = showChoices;
        _attributes.IsVisible = showChoices;
        _attributes.IsEnabled = view.CanChoose && !IsPageActionRunning && _attributeChoices.Count > 0;
        _rating.IsVisible = _cost.IsVisible = showChoices;
        _rating.Text = !showChoices ? string.Empty : _selected is null
            ? Text("No exact attribute quote is available.")
            : Format(
                _selected.RepairsBurnedEdge
                    ? "Current {0} · after {1} · natural maximum {2} · repairs one Burned Edge point"
                    : "Current {0} · after {1} · natural maximum {2}",
                _selected.EffectiveValue.ToString(CultureInfo.InvariantCulture),
                _selected.TargetValue.ToString(CultureInfo.InvariantCulture),
                _selected.NaturalMaximum.ToString(CultureInfo.InvariantCulture));
        _cost.Text = !showChoices || _selected is null
            ? string.Empty
            : Format(
                "Cost {0} Karma · available {1} · after {2}",
                _selected.KarmaCost.ToString(CultureInfo.InvariantCulture),
                _selected.AvailableKarma.ToString(CultureInfo.InvariantCulture),
                (_selected.AvailableKarma - Math.Max(0, _selected.KarmaCost)).ToString(CultureInfo.InvariantCulture));
        var pendingQuote = discard ? _checkpoint!.Draft.Quote : view.ReviewedQuote;
        _pending.IsVisible = view.CanCheck || discard;
        _pendingSummary.Text = pendingQuote is { } reviewed ? AttributeLabel(reviewed) : string.Empty;
        _pendingBurnedEdge.IsVisible = pendingQuote is { RepairsBurnedEdge: true };
        _pendingBurnedEdge.Text = _pendingBurnedEdge.IsVisible
            ? $"{Text("Burned Edge")}: {pendingQuote!.BurnedEdgePoints} → {_checkpoint!.Draft.Plan.SavedBurnedEdgePoints}"
            : string.Empty;
        _liveBalance.IsVisible = view.AvailableKarma.HasValue;
        _liveBalance.Text = view.AvailableKarma is { } available
            ? Format("{0} Karma available", available.ToString(CultureInfo.InvariantCulture))
            : string.Empty;
        _blocker.Text = showChoices
            ? _selected is null ? Text("No exact attribute projection is available.")
                : Sr5CareerAttributeDraft.BlockerText(_selected.Blocker)
            : string.Empty;
        if (discard)
            _recovery.Text = Text("Open the original runner and account to review this advancement. If the runner changed, discard the old review first.");
        else if (_checkpointLoaded && !_checkpointBlocked && !showChoices && !view.CanCheck)
            _recovery.Text = Text("Reopen the original runner with the same account to check the saved advancement.");
        _review.IsVisible = view.CanChoose;
        _review.IsEnabled = view.CanChoose && !IsPageActionRunning
            && _selected is { CanAdvance: true }
            && CharacterCareerAttributeAdvanceRules.IsCoherent(_selected);
        _resume.IsVisible = view.CanResume;
        _resume.IsEnabled = view.CanResume && !IsPageActionRunning;
        _abandon.IsVisible = view.CanResume || discard;
        _abandon.IsEnabled = _abandon.IsVisible && !IsPageActionRunning;
        _resolve.IsVisible = view.CanCheck;
        _resolve.IsEnabled = view.CanCheck && !_checkingAdvancement && !IsPageActionRunning;
        _resolve.Text = _checkingAdvancement ? Text("Checking saved advancement…") : Text("Check saved result");
    }

    private async Task OpenReviewAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (!CanHandleWizardAction(appearance)
            || !RecoveryView().CanChoose || _selected is null) return;
        Sr5CareerRunnerGuard.RequireCreated(
            new RunnerSessionSr5CareerAttributePresenter(Coordinator).Binding);
        if (!Sr5CareerAttributeDraft.TryCreate(
                _editor,
                _selected,
                _checkpointAuthority.CurrentOwnerId,
                Guid.NewGuid(),
                DateTime.Now,
                out Sr5CareerAttributeDraft draft,
                out string blocker))
        {
            await DisplayAlertAsync(Text("Cannot review"), blocker, Text("OK"));
            return;
        }
        if (!draft.Matches(Coordinator.State.WorkspaceId, Coordinator.State.ContentRevision))
        {
            await DisplayAlertAsync(
                Text("Runner changed"),
                Text("Reopen attribute advancement."),
                Text("OK"));
            return;
        }

        Sr5CareerAttributeCheckpoint candidate = Sr5CareerAttributeCheckpoint.FromDraft(draft);
        if (_checkpointAuthority is Sr5CareerAttributeLiveCheckpointAuthority live)
            candidate = live.BindStandaloneReview(candidate);
        var created = await Task.Run(() =>
        {
            bool success = _store.TryCreate(candidate, out var saved, out var failure);
            return (Success: success, Saved: saved, Blocker: failure);
        });
        Sr5CareerAttributeCheckpoint stored = created.Saved;
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        blocker = created.Blocker;
        if (!created.Success)
        {
            await LoadRecoveryCheckpointAsync();
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            await DisplayAlertAsync(Text("Review not checkpointed"), blocker, Text("OK"));
            return;
        }
        _checkpoint = stored;
        _recoveryDraft = draft;
        RefreshEnabledState();
        if (!RecoveryView().CanResume) return;
        await Navigation.PushAsync(new Sr5CareerAttributeReviewPage(
            Coordinator,
            draft,
            stored,
            _authority,
            _store,
            _checkpointAuthority));
    }

    private async Task ResumeReviewAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (!CanHandleWizardAction(appearance)
            || !RecoveryView().CanResume) return;
        if (_recoveryDraft is null
            || _checkpoint is null
            || !_checkpointAuthority.OwnsReviewed(_checkpoint)
            || !_checkpoint.MatchesActionDraft(_recoveryDraft)
            || !_recoveryDraft.Matches(
                Coordinator.State.WorkspaceId,
                Coordinator.State.ContentRevision))
        {
            await DisplayAlertAsync(
                Text("Draft cannot resume"),
                Text("The saved review no longer owns this exact runner revision."),
                Text("OK"));
            return;
        }
        await Navigation.PushAsync(new Sr5CareerAttributeReviewPage(
            Coordinator,
            _recoveryDraft,
            _checkpoint,
            _authority,
            _store,
            _checkpointAuthority));
    }

    private async Task ResolveCheckpointAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (!CanHandleWizardAction(appearance)
            || _checkingAdvancement || !RecoveryView().CanCheck || _checkpoint is not { } original) return;
        _checkingAdvancement = true;
        RefreshEnabledState();
        try
        {
            // This is a read of the original action's outcome, never an apply.
            Sr5CareerAttributeRecoveryResolution resolution = await _authority.ResolveAsync(original);
            if (!IsCurrentAppearanceGeneration(appearance)
                || !ReferenceEquals(_checkpoint, original) || !RecoveryView().CanCheck) return;
            if (resolution.Status == Sr5CareerAttributeRecoveryStatus.OutcomeUnknown
                || (original.Phase == Sr5CareerCheckpointPhase.Applied
                    && resolution.Status != Sr5CareerAttributeRecoveryStatus.AppliedVerified)
                || (resolution.Status == Sr5CareerAttributeRecoveryStatus.AppliedVerified
                    && (resolution.Receipt is null
                        || !Sr5CareerAttributeCoordinator.ReceiptMatchesDraft(original.Draft, resolution.Receipt))))
            {
                _recovery.Text = Text("Check whether this advancement was saved. Checking will not spend Karma again.");
                NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
                return;
            }

            Sr5CareerAttributeCheckpoint stored = original;
            if (stored.Phase == Sr5CareerCheckpointPhase.Applying)
            {
                var expected = Sr5CareerAttributeCheckpointCas.From(stored);
                var outcome = await Task.Run(() =>
                {
                    bool recorded = _store.TryRecordAuthoritativeResolution(
                        expected, resolution, out var saved, out var failure);
                    return (Recorded: recorded, Saved: saved, Blocker: failure);
                });
                if (!IsCurrentAppearanceGeneration(appearance) || !ReferenceEquals(_checkpoint, original)) return;
                if (!outcome.Recorded)
                {
                    await LoadRecoveryCheckpointAsync();
                    return;
                }
                stored = outcome.Saved;
            }
            _checkpoint = stored;
            if (!_checkpointAuthority.OwnsCurrentRunner(stored)) return;
            if (resolution.Status == Sr5CareerAttributeRecoveryStatus.AppliedVerified
                && resolution.Receipt is { } receipt)
            {
                _recovery.Text = Text("The saved receipt confirms this advancement.");
                NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
                await Navigation.PushAsync(new Sr5CareerAttributeReceiptPage(
                    Coordinator,
                    receipt,
                    stored,
                    _store,
                    _checkpointAuthority));
                return;
            }

            await LoadRecoveryCheckpointAsync();
            if (IsCurrentAppearanceGeneration(appearance) && RecoveryView().CanResume
                && _checkpoint?.MatchesActionDraft(original.Draft) == true)
            {
                _recovery.Text = Text("You can resume your review. No Karma has been spent.");
                NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
            }
        }
        finally
        {
            _checkingAdvancement = false;
            if (IsCurrentAppearanceGeneration(appearance)) RefreshEnabledState();
        }
    }

    private bool CanDiscardSuperseded()
        => _checkpointLoaded && !_checkpointBlocked && _checkpoint is not null
            && _checkpointAuthority is Sr5CareerAttributeLiveCheckpointAuthority live
            && live.CanDiscardSuperseded(_checkpoint);

    private bool IsCurrentReviewRequest(long appearance, long read, Sr5CareerRunnerBinding binding)
        => read == _checkpointReadGeneration && CanHandleWizardAction(appearance)
            && new RunnerSessionSr5CareerAttributePresenter(Coordinator).Binding == binding;

    private bool CanHandleWizardAction(long appearance)
        => IsCurrentAppearanceGeneration(appearance)
            && _checkpointAuthority.CurrentOwnerId != Guid.Empty
            && Navigation.ModalStack.Count == 0
            && (Navigation.NavigationStack.Count == 0 || Navigation.NavigationStack.Last() == this);

    private async Task AbandonReviewedAsync()
    {
        bool superseded = CanDiscardSuperseded();
        if (!superseded && !RecoveryView().CanResume) return;
        long appearance = CaptureAppearanceGeneration();
        long read = _checkpointReadGeneration;
        var binding = new RunnerSessionSr5CareerAttributePresenter(Coordinator).Binding;
        if (!IsCurrentReviewRequest(appearance, read, binding)) return;
        if (_checkpoint is null || (!superseded && !_checkpointAuthority.OwnsReviewed(_checkpoint)))
        {
            await DisplayAlertAsync(
                Text("Cannot abandon"),
                Text("Only the current owner and exact runner revision may abandon this review."),
                Text("OK"));
            return;
        }
        var original = _checkpoint;
        var expected = Sr5CareerAttributeCheckpointCas.From(original);
        bool confirmed = await DisplayAlertAsync(
            Text("Abandon reviewed attribute?"),
            Text("This removes only the durable review checkpoint and does not change the runner."),
            Text("Abandon"),
            Text("Keep"));
        if (!confirmed || !IsCurrentReviewRequest(appearance, read, binding)
            || !ReferenceEquals(_checkpoint, original)
            || !(superseded ? CanDiscardSuperseded() : RecoveryView().CanResume))
        {
            return;
        }
        long? reservation = superseded ? null : await Task.Run(() => _store.CaptureReviewReservation(original));
        if (!IsCurrentReviewRequest(appearance, read, binding) || !ReferenceEquals(_checkpoint, original)) return;
        Sr5CareerAttributeRecoveryResolution? resolution = null;
        if (reservation.HasValue)
        {
            var previous = _recovery.Text;
            _recovery.Text = Text("Checking saved advancement…");
            try
            {
                resolution = await _authority.ResolveAsync(original);
            }
            finally
            {
                if (IsCurrentReviewRequest(appearance, read, binding) && ReferenceEquals(_checkpoint, original))
                    _recovery.Text = previous;
            }
            if (!IsCurrentReviewRequest(appearance, read, binding)
                || !ReferenceEquals(_checkpoint, original) || !RecoveryView().CanResume) return;
        }
        var removed = await Task.Run(() =>
        {
            string failure;
            bool success = superseded
                ? _store.TryDiscardSuperseded(original, out failure)
                : reservation is long generation && resolution is not null
                    ? _store.TryAbandonReservedReview(original, generation, resolution, out failure)
                    : _store.TryDeleteReviewed(expected, out failure, original);
            return (Success: success, Blocker: failure);
        });
        if (!IsCurrentReviewRequest(appearance, read, binding) || !ReferenceEquals(_checkpoint, original)) return;
        string blocker = removed.Blocker;
        if (!removed.Success)
        {
            await LoadRecoveryCheckpointAsync();
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            await DisplayAlertAsync(Text("Checkpoint not deleted"), Text(blocker), Text("OK"));
            return;
        }
        _checkpoint = null;
        _recoveryDraft = null;
        // A stale review's quote is never a substitute for the current editor.
        _selected = _attributeChoices.FirstOrDefault();
        _attributes.SelectedIndex = _selected is null ? -1 : 0;
        _recovery.Text = string.Empty;
        RefreshEnabledState();
    }

    private async Task LoadRecoveryCheckpointAsync(CancellationToken cancellationToken = default)
    {
        long appearance = CaptureAppearanceGeneration();
        long read = ++_checkpointReadGeneration;
        Guid owner = _checkpointAuthority.CurrentOwnerId;
        _checkpointLoaded = false;
        _checkpointBlocked = true;
        _recovery.Text = Text("Checking saved advancement…");
        NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
        RefreshEnabledState();
        try
        {
            var loaded = await Task.Run(() =>
            {
                bool found = _store.TryRead(out var saved, out var failure);
                return (Found: found, Saved: saved, Blocker: failure);
            }, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCurrentAppearanceGeneration(appearance) || read != _checkpointReadGeneration) return;
            // Even a foreign or stale checkpoint remains a lock. Only a
            // successful empty read can admit a new review.
            _checkpoint = loaded.Found ? loaded.Saved : null;
            _recoveryDraft = null;
            _checkpointBlocked = !string.IsNullOrWhiteSpace(loaded.Blocker)
                || owner == Guid.Empty || owner != _checkpointAuthority.CurrentOwnerId;
            _checkpointLoaded = true;
            if (_checkpointBlocked)
            {
                _recovery.Text = Text("Reopen attribute advancement.");
                NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
                return;
            }
            if (_checkpoint is not { } checkpoint)
            {
                _recovery.Text = string.Empty;
                return;
            }
            if (CanDiscardSuperseded()) return;
            if (checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed)
            {
                if (!checkpoint.TryResume(_editor, out Sr5CareerAttributeDraft draft, out _)
                    || !_checkpointAuthority.OwnsReviewed(checkpoint))
                {
                    _recovery.Text = Text("Reopen the original runner with the same account to check the saved advancement.");
                    NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
                    return;
                }
                _recoveryDraft = draft;
                _selected = draft.Quote;
                _recovery.Text = Text("You can resume your review. No Karma has been spent.");
                int index = _attributeChoices
                    .Select((candidate, candidateIndex) => (candidate, candidateIndex))
                    .First(pair => pair.candidate.Identity == draft.Quote.Identity)
                    .candidateIndex;
                _attributes.SelectedIndex = index;
                return;
            }
            if (!_checkpointAuthority.OwnsCurrentRunner(checkpoint))
            {
                _recovery.Text = Text("Reopen the original runner with the same account to check the saved advancement.");
                NativeTheme.BindColor(_recovery, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
                return;
            }
            _recovery.Text = Text("Check whether this advancement was saved. Checking will not spend Karma again.");
        }
        finally
        {
            if (IsCurrentAppearanceGeneration(appearance) && read == _checkpointReadGeneration)
            {
                if (!_checkpointLoaded) _recovery.Text = Text("Reopen attribute advancement.");
                RefreshEnabledState();
            }
        }
    }
}

/// <summary>
/// Step two is a pure preview. Apply is exposed only after the durable CAS
/// journal has moved this exact owner/action from Reviewed to Applying.
/// </summary>
public sealed class Sr5CareerAttributeReviewPage : NativePageBase
{
    private readonly Sr5CareerAttributeDraft _draft;
    private Sr5CareerAttributeCheckpoint _checkpoint;
    private readonly Sr5CareerAttributeCoordinator _authority;
    private readonly Sr5CareerAttributeCheckpointStore _store;
    private readonly ISr5CareerAttributeCheckpointAuthority _checkpointAuthority;
    private readonly Button _apply;
    private readonly Label _blocker;
    private readonly View _privateSummary;
    private readonly View? _privateDetails;
    private readonly bool _hasPrivateDetails;
    private int _attempted;

    internal Sr5CareerAttributeReviewPage(
        RunnerSessionCoordinator coordinator,
        Sr5CareerAttributeDraft draft,
        Sr5CareerAttributeCheckpoint checkpoint,
        Sr5CareerAttributeCoordinator authority,
        Sr5CareerAttributeCheckpointStore store,
        ISr5CareerAttributeCheckpointAuthority checkpointAuthority) : base(coordinator)
    {
        _draft = draft ?? throw new ArgumentNullException(nameof(draft));
        _checkpoint = checkpoint ?? throw new ArgumentNullException(nameof(checkpoint));
        _authority = authority ?? throw new ArgumentNullException(nameof(authority));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _checkpointAuthority = checkpointAuthority
            ?? throw new ArgumentNullException(nameof(checkpointAuthority));
        if (!_checkpoint.MatchesActionDraft(_draft)
            || !_checkpointAuthority.OwnsReviewed(_checkpoint))
        {
            throw new InvalidOperationException(
                Text("The attribute preview does not own its durable review checkpoint."));
        }

        Title = Text("Review attribute");
        AutomationId = Sr5CareerWizardRoutes.AttributeReview;
        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(Text("SR5 Career · 2 of 3")));
        body.Add(NativeTheme.Title(Text("Review advancement")));
        VerticalStackLayout diff = new() { Spacing = 8 };
        diff.Add(NativeTheme.Metric(Text("Attribute"), _draft.Quote.DisplayName));
        diff.Add(NativeTheme.Metric(
            Text("Value"),
            $"{_draft.Quote.EffectiveValue} → {_draft.Quote.TargetValue}"));
        diff.Add(NativeTheme.Metric(
            Text("Runner Karma"),
            $"{_draft.Quote.AvailableKarma} → {_draft.Plan.SavedCharacterKarma}"));
        diff.Add(NativeTheme.Metric(Text("Karma cost"), _draft.Quote.KarmaCost.ToString(CultureInfo.InvariantCulture)));
        if (_draft.Quote.BurnedEdgePoints != _draft.Plan.SavedBurnedEdgePoints)
        {
            diff.Add(NativeTheme.Metric(Text("Burned Edge"),
                $"{_draft.Quote.BurnedEdgePoints} → {_draft.Plan.SavedBurnedEdgePoints}"));
        }
        _privateSummary = NativeTheme.Card(diff);
        _privateSummary.AutomationId = "sr5-career-attribute-review-summary";
        body.Add(_privateSummary);
        _blocker = NativeTheme.Body(string.Empty, NativeTheme.Danger);
        _blocker.AutomationId = "sr5-career-attribute-apply-status";
        body.Add(_blocker);
        _apply = NativeTheme.PrimaryButton(Text("Confirm advancement"));
        _apply.AutomationId = "sr5-career-attribute-apply";
        _apply.Clicked += async (_, _) =>
        {
            if (!IsCurrentAppearanceGeneration(CaptureAppearanceGeneration())
                || Navigation.ModalStack.Count != 0
                || (Navigation.NavigationStack.Count > 0
                    && !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))) return;
            if (Interlocked.CompareExchange(ref _attempted, 1, 0) == 0)
            {
                RefreshEnabledState();
                await RunAsync(ApplyAsync);
            }
        };
        body.Add(_apply);
        if (NativeTheme.TechnicalDetailsEnabled)
        {
            VerticalStackLayout technical = new() { Spacing = 8 };
            technical.Add(NativeTheme.Metric(Text("Attribute Karma points"),
                $"{_draft.Quote.KarmaPoints} → {_draft.Plan.SavedAttributeKarmaPoints}"));
            technical.Add(NativeTheme.Metric(
                Text("Burned Edge"),
                $"{_draft.Quote.BurnedEdgePoints} → {_draft.Plan.SavedBurnedEdgePoints}"));
            technical.Add(NativeTheme.Metric(Text("Natural maximum"), _draft.Quote.NaturalMaximum.ToString(CultureInfo.InvariantCulture)));
            technical.Add(NativeTheme.Metric(Text("Expense"), _draft.Plan.ExpenseReason));
            technical.Add(NativeTheme.Metric(Text("Expense identity"), _draft.Plan.ExpenseId.ToString("D")));
            technical.Add(NativeTheme.Metric(Text("Date"), _draft.Plan.ExpenseDateLocal.ToString("O", CultureInfo.InvariantCulture)));
            technical.Add(NativeTheme.Metric(Text("Undo"), $"{_draft.Plan.KarmaUndoType} · {_draft.Plan.UndoObjectId}"));
            technical.Add(NativeTheme.Body(
                Text("The exact checkpoint moves to Applying before mutation. Success is shown only after atomic save and a fresh recoverable receipt projection match the reviewed identity, costs and digests."),
                NativeTheme.Muted));
            _privateDetails = NativeTheme.TechnicalDetails(technical, "sr5-career-attribute-review-details");
            _hasPrivateDetails = _privateDetails.IsVisible;
            body.Add(_privateDetails);
        }
        Content = new ScrollView { Content = body };
        RefreshEnabledState();
    }

    protected override void Refresh() => RefreshEnabledState();

    protected override void OnPageActionAvailabilityChanged() => RefreshEnabledState();

    protected override void OnAppearing()
    {
        if (_privateDetails is not null) _privateDetails.IsVisible = false;
        _privateSummary.IsVisible = false;
        base.OnAppearing();
    }

    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Coordinator.Changed -= OnPrivacyContextChanged;
        Coordinator.Changed += OnPrivacyContextChanged;
        RefreshEnabledState();
        return Task.CompletedTask;
    }

    protected override void OnDisappearing()
    {
        Coordinator.Changed -= OnPrivacyContextChanged;
        _apply.IsEnabled = false;
        if (_privateDetails is not null) _privateDetails.IsVisible = false;
        _privateSummary.IsVisible = false;
        base.OnDisappearing();
    }

    private void OnPrivacyContextChanged(object? sender, EventArgs args)
    {
        long appearance = CaptureAppearanceGeneration();
        void RefreshCurrent()
        {
            if (IsCurrentAppearanceGeneration(appearance)) RefreshEnabledState();
        }
        // Privacy cannot wait for the base page's pending-action refresh guard.
        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(RefreshCurrent);
        else RefreshCurrent();
    }

    private void RefreshEnabledState()
    {
        bool current = _draft.Matches(
                Coordinator.State.WorkspaceId,
                Coordinator.State.ContentRevision)
            && _checkpoint.MatchesActionDraft(_draft)
            && _checkpointAuthority.OwnsReviewed(_checkpoint);
        bool attempted = Volatile.Read(ref _attempted) != 0;
        _privateSummary.IsVisible = current;
        if (_privateDetails is not null) _privateDetails.IsVisible = current && _hasPrivateDetails;
        _apply.IsEnabled = current && !attempted && !IsPageActionRunning;
        // A confirmed action cannot still be Reviewed once its save begins.
        // Progress never makes the preview actionable or restores private data.
        bool submitted = attempted
            && _checkpoint.Phase is (Sr5CareerCheckpointPhase.Applying or Sr5CareerCheckpointPhase.Applied)
            && _checkpoint.MatchesActionDraft(_draft)
            && _checkpointAuthority.OwnsCurrentRunner(_checkpoint);
        bool saving = attempted && IsPageActionRunning && (current || submitted);
        NativeTheme.BindColor(_blocker, global::Microsoft.Maui.Controls.Label.TextColorProperty,
            saving ? NativeTheme.Muted : NativeTheme.Danger);
        if (saving)
            _blocker.Text = Text("Saving attribute advancement and Karma expense. Please wait for the saved result.");
        else if (submitted || attempted && current)
            _blocker.Text = Text("Reopen the original runner with the same account to check the saved advancement.");
        else
            _blocker.Text = current ? string.Empty : Text("This review is out of date. Reopen Attributes to review the change.");
    }

    private async Task ApplyAsync()
    {
        if (!_checkpoint.MatchesActionDraft(_draft)
            || !_checkpointAuthority.OwnsReviewed(_checkpoint))
        {
            await DisplayAlertAsync(
                Text("Apply blocked"),
                Text("The exact reviewed action no longer owns this runner."),
                Text("OK"));
            return;
        }
        long appearance = CaptureAppearanceGeneration();
        var expected = Sr5CareerAttributeCheckpointCas.From(_checkpoint);
        // Commit blocks until disk completion. Departure does not cancel the
        // confirmed operation; only presentation is tied to this appearance.
        var transition = await Task.Run(() =>
        {
            bool began = _store.TryBeginApply(expected, out var saved, out var failure);
            return (Began: began, Saved: saved, Blocker: failure);
        });
        Sr5CareerAttributeCheckpoint applying = transition.Saved;
        string blocker = transition.Blocker;
        if (!transition.Began)
        {
            if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsAccount(_checkpoint)) return;
            await DisplayAlertAsync(
                Text("Apply blocked"),
                blocker,
                Text("OK"));
            return;
        }
        _checkpoint = applying;
        // Recheck the original owner/runner after waiting for storage, even if
        // this page is no longer visible. The coordinator checks the lease too.
        if (!_checkpointAuthority.OwnsCurrentRunner(applying)
            || !_draft.Matches(Coordinator.State.WorkspaceId, Coordinator.State.ContentRevision)
            || Coordinator.State.SavedRevision != _draft.ExpectedContentRevision
            || Coordinator.State.IsDirty) return;
        RefreshEnabledState();
        Sr5CareerAttributeApplyResult result = await _authority.ApplyAsync(
            _draft,
            applying,
            _store);
        if (result.Status == Sr5CareerAttributeApplyStatus.OutcomeUnknown)
        {
            if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsAccount(_checkpoint)) return;
            await DisplayAlertAsync(
                Text("Outcome unresolved"),
                Format("{0} The Applying checkpoint cannot be cleared or replayed.", result.Message),
                Text("OK"));
            return;
        }
        var outcome = await Task.Run(() =>
        {
            bool recorded = _store.TryRecordAuthoritativeResolution(
                Sr5CareerAttributeCheckpointCas.From(applying), result.Resolution, out var saved, out var failure);
            return (Recorded: recorded, Saved: saved, Blocker: failure);
        });
        if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsAccount(_checkpoint)) return;
        Sr5CareerAttributeCheckpoint resolved = outcome.Saved;
        blocker = outcome.Blocker;
        if (!outcome.Recorded)
        {
            await DisplayAlertAsync(Text("Outcome not checkpointed"), blocker, Text("OK"));
            return;
        }
        _checkpoint = resolved;
        if (!_checkpointAuthority.OwnsCurrentRunner(resolved)) return;
        if (result.Status == Sr5CareerAttributeApplyStatus.RejectedBeforeMutation)
        {
            await DisplayAlertAsync(
                Text("Not applied"),
                Text("Fresh typed projections prove no attribute or receipt mutation was saved. Return and resume the review before retrying."),
                Text("OK"));
            return;
        }

        await Navigation.PushAsync(new Sr5CareerAttributeReceiptPage(
            Coordinator,
            result.Receipt!,
            resolved,
            _store,
            _checkpointAuthority));
    }
}

public sealed class Sr5CareerAttributeReceiptPage : NativePageBase
{
    private readonly CharacterCareerAttributeAdvanceReceipt _receipt;
    private readonly Sr5CareerAttributeCheckpoint _checkpoint;
    private readonly Sr5CareerAttributeCheckpointStore _store;
    private readonly ISr5CareerAttributeCheckpointAuthority _checkpointAuthority;
    private readonly Label _durability;
    private readonly View _privateSummary;
    private readonly View? _privateDetails;
    private readonly bool _hasPrivateDetails;
    private readonly Button _acknowledge;

    internal Sr5CareerAttributeReceiptPage(
        RunnerSessionCoordinator coordinator,
        CharacterCareerAttributeAdvanceReceipt receipt,
        Sr5CareerAttributeCheckpoint checkpoint,
        Sr5CareerAttributeCheckpointStore store,
        ISr5CareerAttributeCheckpointAuthority checkpointAuthority) : base(coordinator)
    {
        _receipt = receipt ?? throw new ArgumentNullException(nameof(receipt));
        _checkpoint = checkpoint ?? throw new ArgumentNullException(nameof(checkpoint));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _checkpointAuthority = checkpointAuthority
            ?? throw new ArgumentNullException(nameof(checkpointAuthority));
        if (checkpoint.Phase != Sr5CareerCheckpointPhase.Applied
            || !Sr5CareerAttributeCoordinator.ReceiptMatchesDraft(checkpoint.Draft, receipt)
            || !_checkpointAuthority.OwnsCurrentRunner(checkpoint))
        {
            throw new InvalidOperationException(
                Text("The typed attribute receipt does not own the resolved checkpoint."));
        }

        Title = Text("Attribute receipt");
        AutomationId = Sr5CareerWizardRoutes.AttributeReceipt;
        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(Text("SR5 Career · 3 of 3")));
        body.Add(NativeTheme.Title(Text("Advancement saved")));
        VerticalStackLayout details = new() { Spacing = 8 };
        details.Add(NativeTheme.Metric(Text("Attribute"), receipt.Identity.Abbreviation));
        details.Add(NativeTheme.Metric(Text("Value"), $"{checkpoint.Draft.Quote.EffectiveValue} → {checkpoint.Draft.Quote.TargetValue}"));
        details.Add(NativeTheme.Metric(Text("Runner Karma"), $"{receipt.CharacterKarmaBefore} → {receipt.CharacterKarmaAfter}"));
        if (receipt.BurnedEdgePointsBefore != receipt.BurnedEdgePointsAfter)
            details.Add(NativeTheme.Metric(Text("Burned Edge"), $"{receipt.BurnedEdgePointsBefore} → {receipt.BurnedEdgePointsAfter}"));
        details.Add(NativeTheme.Metric(Text("Expense"), receipt.ExpenseAmount.ToString(CultureInfo.InvariantCulture)));
        _privateSummary = NativeTheme.Card(details);
        _privateSummary.AutomationId = "sr5-career-attribute-receipt-summary";
        body.Add(_privateSummary);
        _durability = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        body.Add(_durability);
        _acknowledge = NativeTheme.PrimaryButton(Text("Continue"));
        var retainTrainingReceipt = Sr5TrainingReceiptRetention.Capture(coordinator,
            (plans, owner, current) => plans.RetainReceipt(owner, current, checkpoint, receipt));
        _acknowledge.AutomationId = "sr5-career-attribute-receipt-acknowledge";
        _acknowledge.Clicked += async (_, _) =>
        {
            long appearance = CaptureAppearanceGeneration();
            if (!IsCurrentAppearanceGeneration(appearance)
                || Navigation.ModalStack.Count != 0
                || (Navigation.NavigationStack.Count > 0
                    && !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))) return;
            await RunAsync(async () =>
            {
                if (!_checkpointAuthority.OwnsCurrentRunner(_checkpoint)) return;
                var expected = Sr5CareerAttributeCheckpointCas.From(_checkpoint);
                var removed = await Task.Run(() =>
                {
                    bool success = _store.TryDeleteApplied(expected, _receipt, out var failure, retainTrainingReceipt);
                    return (Success: success, Blocker: failure);
                });
                if (!IsCurrentAppearanceGeneration(appearance) || !_checkpointAuthority.OwnsCurrentRunner(_checkpoint)) return;
                string blocker = removed.Blocker;
                if (!removed.Success)
                {
                    await DisplayAlertAsync(Text("Receipt remains pending"), blocker, Text("OK"));
                    return;
                }
                await Navigation.PopToRootAsync();
            });
        };
        body.Add(_acknowledge);
        if (NativeTheme.TechnicalDetailsEnabled)
        {
            VerticalStackLayout technical = new() { Spacing = 8 };
            technical.Add(NativeTheme.Metric(Text("Attribute Karma"), $"{receipt.AttributeKarmaBefore} → {receipt.AttributeKarmaAfter}"));
            technical.Add(NativeTheme.Metric(Text("Transaction"), receipt.TransactionId.ToString("D")));
            technical.Add(NativeTheme.Metric(
                Text("Saved revision"),
                checked(checkpoint.Draft.ExpectedContentRevision + 1).ToString(CultureInfo.InvariantCulture)));
            technical.Add(NativeTheme.Body(
                Format(
                    "receipt {0} · reviewed source {1} · rule {2} · owner {3}",
                    receipt.ReceiptDigest,
                    receipt.SourceRevision,
                    receipt.RuleDigest,
                    checkpoint.Draft.OwnerId.ToString("D")),
                NativeTheme.Muted));
            _privateDetails = NativeTheme.TechnicalDetails(technical, "sr5-career-attribute-receipt-details");
            _hasPrivateDetails = _privateDetails.IsVisible;
            body.Add(_privateDetails);
        }
        Content = new ScrollView { Content = body };
        Refresh();
    }

    protected override void OnPageActionAvailabilityChanged() => Refresh();

    protected override void OnAppearing()
    {
        if (_privateDetails is not null) _privateDetails.IsVisible = false;
        _privateSummary.IsVisible = false;
        base.OnAppearing();
    }

    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Coordinator.Changed -= OnPrivacyContextChanged;
        Coordinator.Changed += OnPrivacyContextChanged;
        Refresh();
        return Task.CompletedTask;
    }

    protected override void OnDisappearing()
    {
        Coordinator.Changed -= OnPrivacyContextChanged;
        _acknowledge.IsEnabled = false;
        if (_privateDetails is not null) _privateDetails.IsVisible = false;
        _privateSummary.IsVisible = false;
        base.OnDisappearing();
    }

    private void OnPrivacyContextChanged(object? sender, EventArgs args)
    {
        long appearance = CaptureAppearanceGeneration();
        void RefreshCurrent()
        {
            if (IsCurrentAppearanceGeneration(appearance)) Refresh();
        }
        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(RefreshCurrent);
        else RefreshCurrent();
    }

    protected override void Refresh()
    {
        bool owned = _checkpointAuthority.OwnsCurrentRunner(_checkpoint);
        _privateSummary.IsVisible = owned;
        if (_privateDetails is not null) _privateDetails.IsVisible = owned && _hasPrivateDetails;
        _acknowledge.IsEnabled = owned && !IsPageActionRunning;
        if (!owned)
        {
            _durability.Text = Text("Reopen the original runner with the same account to check the saved advancement.");
            NativeTheme.BindColor(_durability, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            return;
        }
        long savedRevision = checked(_checkpoint.Draft.ExpectedContentRevision + 1);
        bool stillExact = Coordinator.State.WorkspaceId == _checkpoint.Draft.WorkspaceId
            && Coordinator.State.ContentRevision == savedRevision
            && Coordinator.State.SavedRevision == savedRevision
            && !Coordinator.State.IsDirty;
        _durability.Text = stillExact
            ? Text("The receipt was recovered from the exact clean saved revision.")
            : Text("The runner moved past this receipt; it remains bound to its earlier saved revision.");
        NativeTheme.BindColor(_durability, global::Microsoft.Maui.Controls.Label.TextColorProperty, stillExact ? NativeTheme.Muted : NativeTheme.Danger);
    }
}
