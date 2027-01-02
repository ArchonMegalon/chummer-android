using Chummer.Application.Owners;

namespace Chummer.Android.Native;

/// <summary>Local reward entry; separate from governed run consequences.</summary>
public sealed class Sr5AfterRunRewardWizardPage : NativePageBase
{
    private readonly Sr5AfterRunRewardPhoneModel _model;
    private readonly Sr5AfterRunRewardView _view;
    private readonly Func<CancellationToken, Task<Sr5AfterRunSettlementEditorState>> _prepareConsequences;
    private CancellationTokenSource? _lifetime;
    private readonly Button _naturalRecovery;
    private readonly Sr5AfterRunInjuriesView _injuries;
    private readonly Sr5AfterRunSavedReceiptAction _savedReceipt;
    private readonly bool _recoverAppliedOnAppearance;
    private readonly OwnerContextStamp? _ownerContext;
    private long _viewportRequest;

    public Sr5AfterRunRewardWizardPage(RunnerSessionCoordinator coordinator)
        : this(coordinator, coordinator.CreateAfterRunRewardModel(DateTime.Now))
    {
    }

    internal Sr5AfterRunRewardWizardPage(RunnerSessionCoordinator coordinator,
        Sr5AfterRunRewardPhoneModel model,
        Func<CancellationToken, Task<Sr5AfterRunSettlementEditorState>>? prepareConsequences = null,
        bool recoverAppliedOnAppearance = true) : base(coordinator)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _recoverAppliedOnAppearance = recoverAppliedOnAppearance;
        _prepareConsequences = prepareConsequences ?? coordinator.PrepareAfterRunSettlementAsync;
        Title = PhoneStrings.Get("AfterRunRewardTitle", "After Run · Rewards");
        AutomationId = "sr5-after-run-local-reward-page";
        _ownerContext = coordinator.State.DisplayOwnerContext;
        _view = new(_model, RunRewardActionAsync, FinishAsync, OpenConsequencesAsync, OpenDowntimeAsync,
            coordinator.SupportsCareerReputationEntry ? OpenReputationAsync : null,
            () => _model.CanContinue && _model.Handoff is { } saved
                ? coordinator.AfterRunSavedSyncHint(saved.Runner.WorkspaceId, _ownerContext) : null);
        _view.SetLifetime(new CancellationToken(canceled: true));
        _naturalRecovery = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Review recorded Play ammunition and wounds"));
        _naturalRecovery.AutomationId = "sr5-after-run-reward-natural-recovery";
        _naturalRecovery.Clicked += async (_, _) => await RunAsync(OpenNaturalRecoveryAsync);
        _injuries = new(coordinator,
            () => _lifetime is { IsCancellationRequested: false } && (_model.CanEdit || _model.CanContinue)
                && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this),
            RunAsync, page => Navigation.PushAsync(page), pageLifetime: InjuryLifetime);
        _savedReceipt = new(coordinator, () => _lifetime is { IsCancellationRequested: false }
            && (_model.CanEdit || _model.CanContinue)
            && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this),
            RunAsync, page => Navigation.PushAsync(page),
            () => _model.CanContinue ? _model.Handoff : null);
        Content = new ScrollView { Content = new VerticalStackLayout { Children = { _view, _savedReceipt, _injuries, _naturalRecovery,
            NativeTheme.Body(WizardStrings.Get("AfterRun.PlayChanges.Intro", "Record shots and reloads in Play. Compare saved and current Play rounds and wounds, then confirm to save them together. Ammunition stock is unchanged. After saving, reopen After Run for rewards and consequences.")) } } };
    }

    private Sr5AfterRunRewardPhoneStatus? ViewportPhase()
        => _model.CanContinue ? Sr5AfterRunRewardPhoneStatus.Recorded
            : _model.CanChangeReview ? Sr5AfterRunRewardPhoneStatus.Review
            : _model.CanEdit && _model.Review is null ? Sr5AfterRunRewardPhoneStatus.Editing : null;

    private Task RunRewardActionAsync(Func<Task> action)
    {
        var lifetime = _lifetime;
        var token = lifetime?.Token ?? new CancellationToken(canceled: true);
        var scroll = Content as ScrollView;
        bool Current() => lifetime is not null && ReferenceEquals(lifetime, _lifetime)
            && !token.IsCancellationRequested && ReferenceEquals(Content, scroll)
            && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
        return RunAsync(async () =>
        {
            if (!Current()) return;
            var before = ViewportPhase();
            await action();
            var after = ViewportPhase();
            if (before == after || after is null || scroll is null || !Current()) return;

            long request = ++_viewportRequest;
            var draft = _model.Draft;
            var review = _model.Review;
            var handoff = _model.Handoff;
            try
            {
                // The view has finished switching sections. Defer the viewport
                // work once; ordinary refreshes and keyboard changes never post it.
                Dispatcher.Dispatch(async () =>
                {
                    try
                    {
                        // Already at the top, no native scroll completion is needed.
                        if (!Current() || scroll.ScrollY <= 0 || request != _viewportRequest || ViewportPhase() != after
                            || !ReferenceEquals(_model.Draft, draft) || !ReferenceEquals(_model.Review, review)
                            || !ReferenceEquals(_model.Handoff, handoff)) return;
                        await scroll.ScrollToAsync(0, 0, animated: false).WaitAsync(token);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        // Detaching/disposal may retire a pending native scroll.
                        // Presentation failure must not retry a saved reward.
                    }
                });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A departed dispatcher is not a reason to replay the action.
            }
        });
    }

    // A completed child may advance the runner revision and retire CanContinue.
    // Leaving this saved parent must not recover or reapply its reward.
    internal bool IsSavedContinuationFor(RunnerSessionCoordinator coordinator)
        => UsesCoordinator(coordinator)
           && _model.Checkpoint?.Phase == Sr5AfterRunRewardCheckpointPhase.Applied;

    private async Task FinishAsync()
    {
        var lifetime = _lifetime;
        var saved = _model.Handoff;
        var navigation = Navigation;
        Page[] stack = navigation.NavigationStack.ToArray();
        bool Current() => lifetime is not null && ReferenceEquals(lifetime, _lifetime)
            && !lifetime.IsCancellationRequested && saved is not null
            && _model.HasCurrentSelection && _model.CanContinue && ReferenceEquals(saved, _model.Handoff)
            && Coordinator.State.DisplayOwnerContext == _ownerContext && Coordinator.State.Session.OwnerContext == _ownerContext
            && ReferenceEquals(stack.LastOrDefault(), this)
            && navigation.NavigationStack.SequenceEqual(stack) && navigation.ModalStack.Count == 0;
        if (!Current()) return;

        Page? origin = stack.Length > 1 ? stack[^2] : null;
        if (origin is NativePageBase native && !native.UsesCoordinator(Coordinator)) return;
        // BuildPage is the phone's Runner/Career destination. Table and guided
        // entry need an explicit destination; leave earlier pages intact for Back.
        // Reuse an adjacent Career page without unwinding unrelated editors.
        Page? career = origin is BuildPage or Sr5CareerWizardPage ? null : new BuildPage(Coordinator);
        if (!Current()) return;
        if (career is not null) navigation.InsertPageBefore(career, this);
        await navigation.PopAsync(); // Retire this completed wizard, including a standalone root.
    }

    internal async Task OpenDowntimeAsync(CancellationToken cancellationToken)
    {
        var saved = _model.Handoff;
        RequireCurrentReward(saved, cancellationToken);
        // Local planning has its own typed preview and confirmation. A saved
        // reward is an entry context, never a run proposal or GM approval.
        var destination = new Sr5DowntimeCalendarWizardPage(Coordinator,
            new RunnerSessionSr5DowntimeCalendarAuthority(Coordinator),
            Sr5DowntimeCalendarJournalStore.CreateDefault(),
            entryStillCurrent: () => _model.CanContinue && ReferenceEquals(saved, _model.Handoff));
        RequireCurrentReward(saved, cancellationToken);
        await Navigation.PushAsync(destination);
    }

    internal async Task OpenReputationAsync(CancellationToken cancellationToken)
    {
        var saved = _model.Handoff;
        RequireCurrentReward(saved, cancellationToken);
        var model = await Coordinator.PrepareCareerReputationEntryAsync(cancellationToken);
        RequireCurrentReward(saved, cancellationToken);
        var destination = new Sr5CareerReputationWizardPage(Coordinator, model,
            entryStillCurrent: () => _model.CanContinue && ReferenceEquals(saved, _model.Handoff));
        destination.RequireCurrentEntry(cancellationToken);
        await Navigation.PushAsync(destination);
    }

    internal async Task OpenConsequencesAsync(CancellationToken cancellationToken)
    {
        var saved = _model.Handoff;
        var editor = await PrepareConsequencesAsync(cancellationToken);
        RequireCurrentConsequences(editor, saved, cancellationToken);
        // This is the governed proposal route, not the general entry factory:
        // missing proposals must never loop back into another reward entry.
        var destination = new Sr5AfterRunSettlementWizardPage(Coordinator, editor);
        RequireCurrentConsequences(editor, saved, cancellationToken);
        await Navigation.PushAsync(destination);
    }

    internal async Task<Sr5AfterRunSettlementEditorState> PrepareConsequencesAsync(CancellationToken cancellationToken)
    {
        var saved = _model.Handoff;
        RequireCurrentReward(saved, cancellationToken);
        var editor = await _prepareConsequences(cancellationToken);
        RequireCurrentConsequences(editor, saved, cancellationToken);
        return editor;
    }

    private void RequireCurrentConsequences(Sr5AfterRunSettlementEditorState editor,
        Sr5AfterRunRewardConsequencesHandoff? saved, CancellationToken cancellationToken)
    {
        RequireCurrentReward(saved, cancellationToken);
        if (editor is null || !editor.IsExact()
            || editor.WorkspaceId != saved!.Runner.WorkspaceId
            || editor.WorkspaceRevision != saved.Runner.SavedRevision)
            throw ChangedConsequences();
    }

    private void RequireCurrentReward(Sr5AfterRunRewardConsequencesHandoff? saved,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (saved is null || !_model.CanContinue || !ReferenceEquals(saved, _model.Handoff))
            throw ChangedConsequences();
    }

    private static InvalidOperationException ChangedConsequences() => new(PhoneStrings.Get(
        "AfterRunRewardConsequencesChanged",
        "The saved runner or run proposal changed. Recheck the saved reward before continuing."));

    private CancellationToken InjuryLifetime()
        => _lifetime is { IsCancellationRequested: false } lifetime
            && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            ? lifetime.Token : new CancellationToken(canceled: true);

    protected override void OnAppearing()
    {
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = new();
        _view.SetLifetime(_lifetime.Token);
        _savedReceipt.Appear();
        base.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        // Cancel observation/refresh, never interpret departure as rollback or
        // replace a retained operation ID. Returning keeps this same model.
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
        _savedReceipt.Disappear();
        base.OnDisappearing();
    }

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        // A child wizard may have saved a newer revision. Re-establish the
        // existing Applied receipt's handoff through lookup and reload only.
        // Pending/unknown operations still require explicit user recovery;
        // appearing never confirms, retries or creates a new reward.
        Task preparation = _recoverAppliedOnAppearance
            && _model.Checkpoint?.Phase == Sr5AfterRunRewardCheckpointPhase.Applied
            && !_model.CanContinue && _model.CanRecover
            ? _model.RecoverAsync(cancellationToken)
            : _model.InitializeAsync(cancellationToken);
        _view.Refresh(); // Disable editors as soon as the journal read starts.
        await preparation;
        await _injuries.LoadAsync(InjuryLifetime());
    }

    private bool CanOpenNaturalRecovery() => _lifetime is { IsCancellationRequested: false }
        && !_model.IsBusy && _model.HasCurrentSelection && (!_model.HasRetainedIntent || _model.CanContinue);

    private async Task OpenNaturalRecoveryAsync()
    {
        if (!CanOpenNaturalRecovery() || Coordinator.CaptureNaturalRecoveryEntry() is not { } entry
            || Navigation.ModalStack.Count != 0 || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) return;
        _naturalRecovery.IsEnabled = false;
        if (CanOpenNaturalRecovery() && Coordinator.IsNaturalRecoveryEntryCurrent(entry))
            await Navigation.PushAsync(new Sr5NaturalRecoveryPage(Coordinator));
    }

    protected override void Refresh()
    {
        _savedReceipt.Refresh();
        _view.Refresh();
        _injuries.Refresh();
        _naturalRecovery.IsEnabled = CanOpenNaturalRecovery() && Coordinator.CaptureCareerSocialEntry() is not null;
    }
}
