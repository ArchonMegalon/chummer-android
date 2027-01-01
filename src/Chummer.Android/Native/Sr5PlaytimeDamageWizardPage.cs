using System.Globalization;
using Chummer.Application.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Dispatching;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

public sealed class Sr5PlaytimeDamageWizardPage : NativePageBase
{
    private readonly WorkspaceConditionMonitorTrack _track;
    private readonly CharacterWorkspaceId _workspaceId;
    private readonly OwnerContextStamp? _originalOwner;
    private readonly Sr5PlaytimeDamageJournalStore _store;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };
    private Sr5PlaytimeDamageSnapshot? _snapshot;
    private Sr5PlaytimeDamageJournal? _journal;
    private Sr5PlaytimeDamageSnapshot? _draftSnapshot;
    private int? _draftFilled;
    private Picker? _filledPicker;
    private string? _notice;
    private bool _loading;
    private long _renderGeneration;
    private readonly bool _preserveDraftOnContextChange;
    private Sr5CareerMutationOwner? _recoveryOwner;
    private Sr5PlaytimeDamageJournal? _recoveryJournal;
    private (long Appearance, LoadedDamage Damage)? _pendingLoad;

    public Sr5PlaytimeDamageWizardPage(
        RunnerSessionCoordinator coordinator,
        WorkspaceConditionMonitorTrack track,
        CharacterWorkspaceId workspaceId,
        bool preserveDraftOnContextChange = false)
        : this(
            coordinator,
            track,
            workspaceId,
            Sr5PlaytimeDamageJournalStore.CreateDefault(
                coordinator.State.DisplayOwnerContext is { IsValid: true } owner ? owner.Owner : default,
                track, workspaceId),
            preserveDraftOnContextChange)
    {
    }

    internal Sr5PlaytimeDamageWizardPage(
        RunnerSessionCoordinator coordinator,
        WorkspaceConditionMonitorTrack track,
        CharacterWorkspaceId workspaceId,
        Sr5PlaytimeDamageJournalStore store,
        bool preserveDraftOnContextChange = false,
        Sr5CareerMutationOwner? recoveryOwner = null,
        Sr5PlaytimeDamageJournal? recoveryJournal = null) : base(coordinator)
    {
        if (!Sr5PlaytimeDamageIntegrity.IsSupportedTrack(track))
            throw new ArgumentOutOfRangeException(nameof(track));
        if (string.IsNullOrWhiteSpace(workspaceId.Value))
            throw new ArgumentException("A loaded runner workspace is required.", nameof(workspaceId));
        _track = track;
        _preserveDraftOnContextChange = preserveDraftOnContextChange;
        _recoveryOwner = recoveryOwner;
        _recoveryJournal = recoveryJournal;
        _originalOwner = coordinator.State.DisplayOwnerContext;
        _workspaceId = workspaceId;
        _store = store ?? throw new ArgumentNullException(nameof(store));
        if (_originalOwner is not { IsValid: true } displayed
            || !_store.IsBoundTo(displayed.Owner, _workspaceId, _track))
            throw new InvalidOperationException("Damage history requires its exact original account, runner and track.");
        string token = Token(track);
        Title = Format("Playtime · {0} damage", TrackLabel(track));
        AutomationId = $"sr5-career/playtime/damage/{token}";
        Content = new ScrollView { Content = _body };
    }

    protected override Task PrepareForAppearanceRefreshAsync(
        CancellationToken cancellationToken)
        => LoadLatestAsync(cancellationToken);

    protected override void Refresh()
    {
        ++_renderGeneration;
        // An unsaved selection belongs only to the exact original owner and
        // saved track snapshot. Rebuilding the controls must not discard it.
        _filledPicker = null;
        _body.Clear();
        string token = Token(_track);
        _body.Add(NativeTheme.Eyebrow(Text("SR5 Playtime")));
        _body.Add(NativeTheme.Title(Format("{0} condition track", TrackLabel(_track))));
        _body.Add(NativeTheme.Body(
            Text("Choose filled boxes, then review the change."),
            NativeTheme.Muted));

        if (_loading)
        {
            AddStatus(Text("Loading the exact saved damage track…"),
                $"sr5-playtime-damage-{token}-loading", NativeTheme.Muted);
            return;
        }
        // Consume the worker result only in this presentation. One fresh owner-
        // verified projection admits both the loaded journal and its display;
        // later renders and action handlers must acquire their own projection.
        var pending = _pendingLoad;
        _pendingLoad = null;
        ConditionMonitorTrackState? savedTrack = null;
        var original = pending is { } load ? load.Damage.Original : _snapshot;
        var current = original is null ? null : ProjectCurrent(out savedTrack);
        if (pending is { } completed)
            AdmitLoadedDamage(completed.Damage, current, completed.Appearance);
        bool changedDraft = _draftSnapshot is not null
            && (_draftSnapshot != _snapshot || current != _draftSnapshot
                || _journal is { Phase: Sr5PlaytimeDamageTransactionPhase.Applying
                    or Sr5PlaytimeDamageTransactionPhase.Applied });
        if (changedDraft && !_preserveDraftOnContextChange)
        {
            _draftSnapshot = null;
            _draftFilled = null;
        }
        if (_snapshot is null)
        {
            AddStatus(
                _notice ?? Text("The exact clean saved SR5 damage track is unavailable. No mutation fallback was opened."),
                $"sr5-playtime-damage-{token}-unavailable",
                NativeTheme.Danger);
            return;
        }
        if (current is null || current != _snapshot)
        {
            AddStatus(Text("Reopen the Playtime damage wizard and review the current track."),
                $"sr5-playtime-damage-{token}-unavailable", NativeTheme.Danger);
            return;
        }

        _body.Add(NativeTheme.Card(NativeTheme.Body(
            PhysicalOverflowSummary(savedTrack) ?? Format(
                "Saved damage: {0} / {1} boxes",
                _snapshot.Filled,
                _snapshot.EditableMaximum),
            NativeTheme.Muted)));
        if (!string.IsNullOrWhiteSpace(_notice))
            AddStatus(_notice, $"sr5-playtime-damage-{token}-notice", NativeTheme.Muted);

        if (_journal is { Phase: Sr5PlaytimeDamageTransactionPhase.Applied, Receipt: { } receipt })
        {
            AddReceipt(receipt);
            return;
        }
        if (_journal is { Phase: Sr5PlaytimeDamageTransactionPhase.Applying })
        {
            AddStatus(
                UnconfirmedSaveNotice(),
                $"sr5-playtime-damage-{token}-applying-conflict",
                NativeTheme.Danger);
            return;
        }
        // After Run retains the player's unconfirmed choice as an inert draft.
        // Never rebase it onto another revision or show it to a changed owner.
        // Applied/Applying receipt recovery above keeps its existing priority.
        if (changedDraft && _preserveDraftOnContextChange)
        {
            AddStatus(Format("The saved wounds changed. Your earlier choice of {0} filled boxes is kept here. Reopen After Run to review a new correction.", _draftFilled),
                $"sr5-playtime-damage-{token}-retained-choice", NativeTheme.Muted);
            return;
        }
        var displayed = _snapshot;
        long appearance = CaptureAppearanceGeneration();
        Picker filled = NumberPicker(displayed);
        bool IsIssuedEditor() => ReferenceEquals(_filledPicker, filled)
                                 && IsCurrentAppearanceGeneration(appearance);
        Border? resume = null;
        if (_journal is { Phase: Sr5PlaytimeDamageTransactionPhase.Reviewed } review)
        {
            resume = NativeTheme.NavigationRow(
                Text("Resume exact damage review"),
                Detail(review.Quote),
                () => RunAsync(async () =>
                {
                    if (IsIssuedEditor() && _journal == review && ProjectCurrent() == review.Quote.Original)
                        await Navigation.PushAsync(new Sr5PlaytimeDamageReviewPage(Coordinator, _store, review));
                }),
                automationId: $"sr5-playtime-damage-{token}-resume");
            _body.Add(resume);
        }

        _body.Add(NativeTheme.FieldLabel(Text("Filled boxes")));
        _body.Add(filled);
        Button reviewButton = NativeTheme.PrimaryButton(Text("Review damage change"));
        reviewButton.AutomationId = $"sr5-playtime-damage-{token}-open-review";
        string preparing = Text("Preparing damage review…");
        var progress = new ActivityIndicator
        {
            AutomationId = $"sr5-playtime-damage-{token}-preparing",
            IsVisible = false
        };
        SemanticProperties.SetDescription(progress, preparing);
        string boundaryText = Text("Changes Physical or Stun damage only.");
        Label boundary = NativeTheme.Body(boundaryText, NativeTheme.Muted);
        boundary.AutomationId = $"sr5-playtime-damage-{token}-boundary";
        reviewButton.Clicked += async (_, _) => await RunAsync(async () =>
        {
            if (!IsIssuedEditor()) return;
            int requested = SelectedNumber(filled, displayed.Filled);
            string summary = Format(
                "{0} · {1} to {2} filled boxes. Awaiting confirmation.",
                TrackLabel(displayed.Track), displayed.Filled, requested);
            boundary.Text = summary;
            SemanticProperties.SetDescription(progress, summary);
            filled.IsEnabled = false;
            reviewButton.IsEnabled = false;
            if (resume is not null) resume.IsEnabled = false;
            reviewButton.Text = preparing;
            progress.IsVisible = true;
            progress.IsRunning = true;
            try
            {
                await OpenReviewAsync(displayed, requested, appearance);
            }
            finally
            {
                progress.IsRunning = false;
                progress.IsVisible = false;
                SemanticProperties.SetDescription(progress, preparing);
                if (IsIssuedEditor())
                {
                    boundary.Text = boundaryText;
                    filled.IsEnabled = true;
                    reviewButton.IsEnabled = true;
                    if (resume is not null) resume.IsEnabled = true;
                    reviewButton.Text = Text("Review damage change");
                }
            }
        });
        _body.Add(reviewButton);
        _body.Add(progress);
        _body.Add(NativeTheme.Card(boundary));
    }

    private sealed record LoadedDamage(Sr5PlaytimeDamageSnapshot? Original,
        Sr5PlaytimeDamageSnapshot? Snapshot, Sr5PlaytimeDamageJournal? Journal, string? Notice);

    private async Task LoadLatestAsync(CancellationToken cancellationToken)
    {
        long appearance = CaptureAppearanceGeneration();
        _pendingLoad = null;
        _loading = true;
        _notice = null;
        Refresh();
        try
        {
            // Commit/reconciliation can block on disk. Keep the synchronous owner
            // lease entirely on the worker; publish only to the issuing appearance.
            LoadedDamage loaded = await Task.Run(() => ReadLatest(cancellationToken), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            if (loaded.Journal is { Phase: Sr5PlaytimeDamageTransactionPhase.Applying } pending
                && loaded.Snapshot == pending.Quote.Original
                && Sr5CareerMutationOwnerStore.CaptureIdleExecutionGeneration() is { } generation)
            {
                // A committed response can be lost before presenter publication.
                // An unchanged display alone cannot make that action retryable.
                // Read canonical storage without resending or holding an owner lease
                // across the await, then recheck the exact journal and projection.
                var authority = await Coordinator.CaptureSr5CareerWizardWorkspaceAuthorityAsync(
                    cancellationToken, _originalOwner);
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsCurrentAppearanceGeneration(appearance)) return;
                if (authority is not null
                    && authority.WorkspaceId == pending.Quote.Original.WorkspaceId.Value
                    && authority.ContentRevision == pending.Quote.Original.WorkspaceRevision
                    && authority.SavedRevision == pending.Quote.Original.SavedRevision)
                    loaded = await Task.Run(() => ReadLatest(cancellationToken, (pending, generation)), cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsCurrentAppearanceGeneration(appearance)) return;
            }
            _pendingLoad = (appearance, loaded);
        }
        finally
        {
            // NativePageBase performs the completed render after checking the appearance again.
            _loading = false;
        }
    }

    private void AdmitLoadedDamage(LoadedDamage loaded, Sr5PlaytimeDamageSnapshot? current, long appearance)
    {
        if (!IsCurrentAppearanceGeneration(appearance)
            || loaded.Original is null || current != loaded.Original)
        {
            _snapshot = null;
            _journal = null;
            _notice = Text("The original account's saved damage track is unavailable. Return to Playtime and check the active account. If it is unchanged, check the runner's condition data in Windows, sync the corrected save, and reopen Playtime.");
            return;
        }
        // An After Run choice stops being a draft when this exact review
        // produced the saved track. Keep the receipt until acknowledgment.
        if (loaded.Journal is { Phase: Sr5PlaytimeDamageTransactionPhase.Applied, Receipt: { } receipt } applied
            && _journal?.Quote == applied.Quote
            && _draftSnapshot == applied.Quote.Original && _draftFilled == receipt.FilledAfter
            && loaded.Snapshot is { } saved && saved.WorkspaceRevision == receipt.AppliedWorkspaceRevision
            && saved.Filled == receipt.FilledAfter && saved.EditableMaximum == receipt.EditableMaximum)
        {
            _draftSnapshot = null;
            _draftFilled = null;
        }
        _snapshot = loaded.Snapshot;
        _journal = loaded.Journal;
        _notice = loaded.Notice;
        if (loaded.Snapshot is not null && loaded.Journal is { Phase: not Sr5PlaytimeDamageTransactionPhase.Applying })
        {
            _recoveryOwner = null;
            _recoveryJournal = null;
        }
    }

    private LoadedDamage ReadLatest(CancellationToken cancellationToken,
        (Sr5PlaytimeDamageJournal Journal, long Generation)? verifiedOriginal = null)
    {
        Sr5PlaytimeDamageSnapshot? original = null, snapshot = null;
        Sr5PlaytimeDamageJournal? journalResult = null;
        string? notice = null;
        LoadedDamage Result() => new(original, snapshot, journalResult, notice);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Coordinator.TryAcquireDamageJournalOwner(_originalOwner, _workspaceId, out var ownerLease))
            {
                snapshot = null;
                journalResult = null;
                notice = "Original-account damage history is unavailable. No journal was read or changed.";
                return Result();
            }
            using (ownerLease)
            {
                snapshot = ProjectWithHeldOwner(Coordinator, ownerLease!, _workspaceId, _track);
                original = snapshot;
                if (snapshot is null)
                {
                    journalResult = null;
                    return Result();
                }
                Sr5PlaytimeDamageJournal? journal;
                string blocker;
                bool found = _recoveryOwner is { } recoveryOwner
                    ? _store.TryReadRecovery(recoveryOwner, _recoveryJournal, out journal, out blocker)
                    : _store.TryRead(out journal, out blocker);
                if (!found)
                {
                    journalResult = null;
                    if (!string.IsNullOrWhiteSpace(blocker))
                    {
                        snapshot = null;
                        notice = JournalNotice(blocker);
                    }
                    return Result();
                }
                if (journal!.Quote.Original.AccountOwner != snapshot.AccountOwner
                    || journal.Quote.Original.Track != _track
                    || journal.Quote.Original.WorkspaceId != snapshot.WorkspaceId)
                {
                    snapshot = null;
                    journalResult = journal;
                    notice = Text("A damage transaction for another runner or track occupies this journal.");
                    return Result();
                }
                if (journal.Phase == Sr5PlaytimeDamageTransactionPhase.Applying)
                {
                    Sr5PlaytimeDamageRecoveryObservation observation =
                        Sr5PlaytimeDamageIntegrity.Observe(journal, snapshot, out _);
                    if (observation == Sr5PlaytimeDamageRecoveryObservation.Original
                        && verifiedOriginal is { } verified && journal == verified.Journal
                        && _store.TryReturnToReview(journal, verified.Generation,
                            out Sr5PlaytimeDamageJournal review, out blocker))
                    {
                        journal = review;
                        notice = Text("This damage change was not saved. Review it before confirming.");
                    }
                    else if (observation == Sr5PlaytimeDamageRecoveryObservation.Applied
                             && _store.TryComplete(journal, snapshot, out Sr5PlaytimeDamageJournal applied, out blocker))
                    {
                        journal = applied;
                        // Players see the recovered track and values on the saved card.
                        if (NativeTheme.TechnicalDetailsEnabled)
                            notice = Text("The exact next-revision damage receipt was recovered after restart.");
                    }
                    else if (!string.IsNullOrWhiteSpace(blocker))
                    {
                        notice = JournalNotice(blocker, saveResultUnconfirmed: true);
                    }
                }
                else if (journal.Phase == Sr5PlaytimeDamageTransactionPhase.Reviewed
                         && !journal.Quote.MatchesOriginal(snapshot))
                {
                    if (_preserveDraftOnContextChange)
                    {
                        snapshot = null;
                        notice = Text("A separate saved damage review is stale and has been preserved. Reopen Playtime to resolve it before correcting injuries here.");
                    }
                    else if (_store.TryDiscardReview(journal, out blocker))
                    {
                        journal = null;
                        notice = Text("The saved damage review was stale and was discarded before mutation.");
                    }
                    else
                    {
                        snapshot = null;
                        notice = JournalNotice(blocker);
                    }
                }
                journalResult = journal;
            } // Release account lease before rendering or any UI work.
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            snapshot = null;
            notice = LoadFailureNotice();
        }
        return Result();
    }

    private async Task OpenReviewAsync(Sr5PlaytimeDamageSnapshot displayed, int filledAfter, long appearance)
    {
        if (!Sr5PlaytimeDamageIntegrity.TryQuote(
                displayed,
                filledAfter,
                Guid.NewGuid(),
                out Sr5PlaytimeDamageQuote quote))
        {
            await DisplayAlertAsync(
                Text("No exact change"),
                Text("Choose a different valid box count before review."),
                Text("OK"));
            return;
        }
        Sr5PlaytimeDamageJournal review = null!;
        string blocker = "Original-account damage history is unavailable.";
        bool wrote = await Task.Run(() => TryJournalOperation(Coordinator, _originalOwner, _workspaceId, lease =>
            ProjectWithHeldOwner(Coordinator, lease, _workspaceId, _track) == displayed
            && _store.TryWriteReview(quote, Guid.NewGuid(), out review, out blocker)));
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        var current = ProjectCurrent();
        if (current is null) return;
        if (current != displayed)
        {
            await DisplayAlertAsync(Text("Runner changed"),
                Text("Reopen Playtime and quote the current saved damage track."), Text("OK"));
            return;
        }
        if (!wrote)
        {
            await DisplayAlertAsync(Text("Review unavailable"), JournalNotice(blocker), Text("OK"));
            return;
        }
        _journal = review;
        await Navigation.PushAsync(new Sr5PlaytimeDamageReviewPage(Coordinator, _store, review));
    }

    internal static string SavedChange(Sr5PlaytimeDamageReceipt receipt)
        => Format("{0}: {1} → {2}", TrackLabel(receipt.Track), receipt.FilledBefore, receipt.FilledAfter);

    private void AddReceipt(Sr5PlaytimeDamageReceipt receipt)
    {
        string token = Token(receipt.Track);
        VerticalStackLayout card = new() { Spacing = 8 };
        bool showDetails = NativeTheme.TechnicalDetailsEnabled;
        if (showDetails)
        {
            card.Add(NativeTheme.Eyebrow(Text("Verified Playtime damage receipt")));
            card.Add(NativeTheme.Body(Format(
                "{0}: {1} → {2} boxes · revision {3} → {4}",
                receipt.Label,
                receipt.FilledBefore,
                receipt.FilledAfter,
                receipt.ExpectedWorkspaceRevision,
                receipt.AppliedWorkspaceRevision)));
            Label digest = NativeTheme.Body(
                Format("Receipt {0}", Sr5TableWizardPage.ShortDigest(receipt.ReceiptDigest)),
                NativeTheme.Muted);
            digest.AutomationId = $"sr5-playtime-damage-{token}-receipt-digest";
            card.Add(digest);
        }
        else
        {
            card.Add(NativeTheme.Eyebrow(Text("Damage saved")));
            card.Add(NativeTheme.Body(SavedChange(receipt)));
        }
        Button acknowledge = NativeTheme.PrimaryButton(showDetails ? Text("Acknowledge receipt") : Text("Done"));
        acknowledge.AutomationId = $"sr5-playtime-damage-{token}-receipt-acknowledge";
        long render = _renderGeneration;
        long appearance = CaptureAppearanceGeneration();
        var applied = _journal;
        bool IsIssuedReceipt() => render == _renderGeneration
            && IsCurrentAppearanceGeneration(appearance) && IsVisibleDamagePage(this)
            && ReferenceEquals(_journal, applied)
            && applied is { Phase: Sr5PlaytimeDamageTransactionPhase.Applied }
            && applied.Receipt == receipt;
        acknowledge.Clicked += async (_, _) =>
        {
            if (!IsIssuedReceipt()) return;
            await RunAsync(async () =>
            {
                if (!IsIssuedReceipt()) return;
                Sr5PlaytimeDamageSnapshot? current = ProjectCurrent();
                if (current is null || !IsIssuedReceipt()) return;
                using var route = new ReceiptAcknowledgmentRoute(this);
                string blocker = "Original-account damage history is unavailable.";
                bool cleared = await Task.Run(() => TryJournalOperation(Coordinator, _originalOwner, _workspaceId,
                    _ => !route.IsRetired && IsCurrentAppearanceGeneration(appearance)
                        && _store.TryClearApplied(applied!, out blocker)));
                if (route.IsRetired || !IsIssuedReceipt() || ProjectCurrent() != current) return;
                if (!cleared)
                {
                    throw new InvalidOperationException(JournalNotice(blocker));
                }
                _journal = null;
                _notice = null;
            });
        };
        card.Add(acknowledge);
        View border = NativeTheme.Card(card);
        border.AutomationId = $"sr5-playtime-damage-{token}-receipt";
        _body.Add(border);
    }

    // Subscribe and dispose on the UI thread, only for the pending acknowledgment.
    // The worker reads a sticky flag, never navigation state, and never waits for UI
    // while holding the synchronous owner lease. Returning cannot revive the tap.
    private sealed class ReceiptAcknowledgmentRoute : IDisposable
    {
        private readonly List<Action> _detach = new();
        private int _retired;
        public bool IsRetired => Volatile.Read(ref _retired) != 0;

        public ReceiptAcknowledgmentRoute(Page page)
        {
            if (page.Window is not { } window)
            {
                Interlocked.Exchange(ref _retired, 1);
                return;
            }
            window.ModalPushing += Retire;
            window.PropertyChanged += OnRouteChanged;
            _detach.Add(() =>
            {
                window.ModalPushing -= Retire;
                window.PropertyChanged -= OnRouteChanged;
            });
            for (Element? ancestor = page; ancestor is not null; ancestor = ancestor.Parent)
            {
                if (ancestor is NavigationPage navigation)
                {
                    // CurrentPage changes before the push/pop animation completes.
                    navigation.PropertyChanged += OnRouteChanged;
                    _detach.Add(() => navigation.PropertyChanged -= OnRouteChanged);
                }
                if (ancestor is Shell shell)
                {
                    shell.Navigating += Retire;
                    _detach.Add(() => shell.Navigating -= Retire);
                }
            }
        }

        private void Retire(object? sender, EventArgs args)
            => Interlocked.Exchange(ref _retired, 1);

        private void OnRouteChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName is nameof(Window.Page) or nameof(NavigationPage.CurrentPage))
                Retire(sender, args);
        }

        public void Dispose()
        {
            foreach (Action detach in _detach) detach();
        }
    }

    // UI-thread only. Lifecycle callbacks can lag behind stack/modal changes.
    // Resolve the active window route, including the production MainShell.
    internal static bool IsVisibleDamagePage(Page page)
    {
        Page? current = page.Window?.Page;
        if (current is null || page.Navigation.ModalStack.Count != 0) return false;
        while (true)
        {
            if (current.Navigation.ModalStack.Count != 0) return false;
            if (ReferenceEquals(current, page)) return true;
            Page? next = current switch
            {
                Shell shell => shell.CurrentPage,
                NavigationPage navigation => navigation.CurrentPage,
                _ => null
            };
            if (next is null || ReferenceEquals(next, current)) return false;
            current = next;
        }
    }

    internal static bool CanPopDamagePage(Page page)
        => IsVisibleDamagePage(page) && page.Navigation.NavigationStack.Count > 1
           && ReferenceEquals(page.Navigation.NavigationStack.LastOrDefault(), page);

    private Sr5PlaytimeDamageSnapshot? ProjectCurrent()
        => ProjectForOriginalOwner(Coordinator, _originalOwner, _workspaceId, _track);

    private Sr5PlaytimeDamageSnapshot? ProjectCurrent(out ConditionMonitorTrackState? savedTrack)
    {
        savedTrack = null;
        if (!Coordinator.TryAcquireDamageJournalOwner(_originalOwner, _workspaceId, out var lease)) return null;
        using (lease)
        {
            var snapshot = ProjectWithHeldOwner(Coordinator, lease!, _workspaceId, _track, out var state);
            if (state is not null)
                savedTrack = state.ActiveConditionMonitor!.Tracks.Single(candidate => candidate is not null && candidate.Track == _track);
            return snapshot;
        }
    }

    internal static Sr5PlaytimeDamageSnapshot? ProjectForOriginalOwner(
        RunnerSessionCoordinator coordinator, OwnerContextStamp? originalOwner,
        CharacterWorkspaceId workspaceId, WorkspaceConditionMonitorTrack track)
    {
        if (!coordinator.TryAcquireDamageJournalOwner(originalOwner, workspaceId, out var lease)) return null;
        using (lease) return ProjectWithHeldOwner(coordinator, lease!, workspaceId, track);
    }

    internal static Sr5PlaytimeDamageSnapshot? ProjectWithHeldOwner(
        RunnerSessionCoordinator coordinator, IOwnerContextLease lease,
        CharacterWorkspaceId workspaceId, WorkspaceConditionMonitorTrack track)
        => ProjectWithHeldOwner(coordinator, lease, workspaceId, track, out _);

    private static Sr5PlaytimeDamageSnapshot? ProjectWithHeldOwner(
        RunnerSessionCoordinator coordinator, IOwnerContextLease lease,
        CharacterWorkspaceId workspaceId, WorkspaceConditionMonitorTrack track,
        out CharacterOverviewState? verifiedState)
    {
        verifiedState = null;
        CharacterOverviewState state = coordinator.State;
        OwnerContextStamp owner = lease.Stamp;
        if (state.WorkspaceId != workspaceId || state.DisplayOwnerContext != owner
            || state.Session.OwnerContext != owner) return null;
        if (!Sr5PlaytimeDamageIntegrity.TryProject(
            owner.Owner, state.Profile?.Created == true, state.Rules?.GameEdition,
            state.WorkspaceId, state.ContentRevision, state.SavedRevision, state.IsDirty,
            state.Error, state.ActiveConditionMonitor, track, out var snapshot)
            || !ReferenceEquals(coordinator.State, state)) return null;
        verifiedState = state;
        return snapshot;
    }

    internal static bool TryJournalOperation(RunnerSessionCoordinator coordinator,
        OwnerContextStamp? originalOwner, CharacterWorkspaceId workspaceId,
        Func<IOwnerContextLease, bool> operation)
    {
        if (!coordinator.TryAcquireDamageJournalOwner(originalOwner, workspaceId, out var lease)) return false;
        // Synchronous journal work only: no mutation, navigation, dialogs or awaits.
        using (lease) return operation(lease!);
    }

    internal static string LoadFailureNotice()
        => Text("Saved damage history is unavailable. Reopen the same runner and check its saved damage. If you already confirmed a change, check the original result before saving again.");

    internal static string UnconfirmedSaveNotice()
        => Text("The save result could not be confirmed. Reopen the same runner and check the original result. Do not save this change again.");

    internal static string JournalNotice(string blocker, bool saveResultUnconfirmed = false)
    {
        // A storage provider may include paths or account data in any error.
        // Only known, fixed business messages can cross into the page.
        if (saveResultUnconfirmed) return UnconfirmedSaveNotice();
        return blocker switch
        {
            Sr5PlaytimeDamageJournalStore.LegacyUnattributedBlocker =>
                Text(Sr5PlaytimeDamageJournalStore.LegacyUnattributedBlocker),
            "Original-account damage history is unavailable." =>
                Text("Original-account damage history is unavailable."),
            "The pending damage result changed. Return to Playtime and check the current pending action. No action was sent." =>
                Text("The pending damage result changed. Return to Playtime and check the current pending action. No action was sent."),
            "The damage quote belongs to another account, runner or track." =>
                Text("The damage quote belongs to another account, runner or track."),
            "The damage resolution belongs to another account, runner or track." =>
                Text("The damage resolution belongs to another account, runner or track."),
            "Resolve the existing Playtime damage transaction first." =>
                Text("Resolve the existing Playtime damage transaction first."),
            _ => LoadFailureNotice()
        };
    }

    private void AddStatus(string text, string automationId, Color color)
    {
        Label label = NativeTheme.Body(text, color);
        label.AutomationId = automationId;
        _body.Add(NativeTheme.Card(label));
    }

    private Picker NumberPicker(Sr5PlaytimeDamageSnapshot snapshot)
    {
        string[] values = Enumerable.Range(0, snapshot.EditableMaximum + 1)
            .Select(value => value.ToString(CultureInfo.InvariantCulture))
            .ToArray();
        Picker picker = new()
        {
            AutomationId = $"sr5-playtime-damage-{Token(snapshot.Track)}-filled",
            Title = Text("Filled boxes"),
            MinimumHeightRequest = 48,
            MinimumWidthRequest = 48,
            ItemsSource = values,
            SelectedIndex = _draftFilled ?? snapshot.Filled
        };
        _draftSnapshot = snapshot;
        _draftFilled = picker.SelectedIndex;
        _filledPicker = picker;
        SemanticProperties.SetDescription(picker, Text("Filled boxes"));
        SemanticProperties.SetHint(picker, Text("Choose filled boxes, then review the change."));
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (ReferenceEquals(_filledPicker, picker) && _draftSnapshot == snapshot
                && ProjectCurrent() == snapshot)
            {
                _draftFilled = SelectedNumber(picker, snapshot.Filled);
            }
        };
        return picker;
    }

    private static int SelectedNumber(Picker picker, int fallback)
        => picker.SelectedItem is string selected
           && int.TryParse(selected, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : fallback;

    internal static string Token(WorkspaceConditionMonitorTrack track)
        => track switch
        {
            WorkspaceConditionMonitorTrack.Physical => "physical",
            WorkspaceConditionMonitorTrack.Stun => "stun",
            _ => throw new ArgumentOutOfRangeException(nameof(track))
        };

    internal static string TrackLabel(WorkspaceConditionMonitorTrack track)
        => track switch
        {
            WorkspaceConditionMonitorTrack.Physical => Text("Physical"),
            WorkspaceConditionMonitorTrack.Stun => Text("Stun"),
            _ => throw new ArgumentOutOfRangeException(nameof(track))
        };

    internal static string? PhysicalOverflowSummary(ConditionMonitorTrackState? track)
    {
        // Split only an admitted ordinary Physical track with explicit capacities.
        // This is display arithmetic on saved data, not a rules calculation.
        if (track is not { Track: WorkspaceConditionMonitorTrack.Physical, ActsAsAlternateTrack: false,
                TrackMaximum: > 0, Overflow: > 0, Filled: >= 0 }
            || track.EditableMaximum != (long)track.TrackMaximum + track.Overflow
            || track.Filled > track.EditableMaximum) return null;
        return Format("{0}: {1}/{2} · Overflow {3}/{4}", TrackLabel(track.Track),
            Math.Min(track.Filled, track.TrackMaximum), track.TrackMaximum,
            Math.Max(0, track.Filled - track.TrackMaximum), track.Overflow);
    }

    internal static string Detail(Sr5PlaytimeDamageQuote quote)
        => Format(
            quote.Original.Track == WorkspaceConditionMonitorTrack.Physical
                ? "{0} boxes {1} → {2} · total maximum {3}"
                : "{0} boxes {1} → {2} · maximum {3}",
            quote.Original.Label,
            quote.Original.Filled,
            quote.FilledAfter,
            quote.Original.EditableMaximum);
}

public sealed class Sr5PlaytimeDamageReviewPage : NativePageBase
{
    private readonly Sr5PlaytimeDamageJournalStore _store;
    private Sr5PlaytimeDamageJournal _journal;
    private readonly CharacterOverviewState _reviewFrame;
    private readonly OwnerContextStamp? _originalOwner;
    private long _renderGeneration;
    private long _confirmationAppearanceGeneration;
    private Action? _updateNavigationAvailability;
    private readonly TimeProvider _saveFeedbackClock;
    private readonly Func<IDispatcherTimer>? _saveFeedbackTimerFactory;
    private IDispatcherTimer? _saveFeedbackTimer;
    private EventHandler? _saveFeedbackTick;
    private Label? _saveElapsed;
    private long _saveFeedbackGeneration;
    private (long Notifications, long Selection, long Authority) _saveFeedbackContext;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };

    public Sr5PlaytimeDamageReviewPage(
        RunnerSessionCoordinator coordinator,
        Sr5PlaytimeDamageJournalStore store,
        Sr5PlaytimeDamageJournal journal)
        : this(coordinator, store, journal, TimeProvider.System, null) { }

    internal Sr5PlaytimeDamageReviewPage(
        RunnerSessionCoordinator coordinator,
        Sr5PlaytimeDamageJournalStore store,
        Sr5PlaytimeDamageJournal journal,
        TimeProvider saveFeedbackClock,
        Func<IDispatcherTimer>? saveFeedbackTimerFactory) : base(coordinator)
    {
        _saveFeedbackClock = saveFeedbackClock;
        _saveFeedbackTimerFactory = saveFeedbackTimerFactory;
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _reviewFrame = coordinator.State;
        _originalOwner = _reviewFrame.DisplayOwnerContext;
        if (!_journal.IsExact() || _journal.Phase != Sr5PlaytimeDamageTransactionPhase.Reviewed)
            throw new ArgumentException("Review requires an exact Playtime damage journal.", nameof(journal));
        if (_originalOwner is not { IsValid: true } displayed
            || displayed.Owner != _journal.Quote.Original.AccountOwner
            || !_store.IsBoundTo(displayed.Owner, _journal.Quote.Original.WorkspaceId, _journal.Quote.Original.Track))
            throw new InvalidOperationException("Damage review belongs to another account, runner or track.");
        string token = Sr5PlaytimeDamageWizardPage.Token(journal.Quote.Original.Track);
        Title = Text("Review Playtime damage");
        AutomationId = $"sr5-career/playtime/damage/{token}/review";
        Content = new ScrollView { Content = _body };
    }

    protected override void Refresh()
    {
        StopSavingFeedback();
        _updateNavigationAvailability = null;
        long renderGeneration = ++_renderGeneration;
        long appearanceGeneration = CaptureAppearanceGeneration();
        // A replaced tree must not keep animating its detached indicator.
        foreach (ActivityIndicator old in _body.Children.OfType<ActivityIndicator>())
        {
            old.IsRunning = false;
            old.IsVisible = false;
        }
        _body.Clear();
        Sr5PlaytimeDamageQuote quote = _journal.Quote;
        Sr5PlaytimeDamageJournal issuedJournal = _journal;
        bool IsIssuedRender() => renderGeneration == _renderGeneration
            && IsCurrentAppearanceGeneration(appearanceGeneration)
            && Sr5PlaytimeDamageWizardPage.IsVisibleDamagePage(this);
        var displayed = ProjectCurrent();
        bool current = _journal.Phase == Sr5PlaytimeDamageTransactionPhase.Reviewed
                       && displayed == quote.Original;
        bool confirming = displayed is not null
                          && IsCurrentAppearanceGeneration(_confirmationAppearanceGeneration);
        Label? identity = null;
        _body.Add(NativeTheme.Eyebrow(Text("Review damage change")));
        if (displayed is null && _journal.Phase != Sr5PlaytimeDamageTransactionPhase.Reviewed)
        {
            // A lost display cannot establish whether the write committed. Keep
            // the journal intact and never show the prior runner's values here.
            bool waiting = IsCurrentAppearanceGeneration(_confirmationAppearanceGeneration);
            Label guidance = NativeTheme.Body(waiting
                ? Text("Waiting for confirmation. Do not repeat this change.")
                : Sr5PlaytimeDamageWizardPage.UnconfirmedSaveNotice(), NativeTheme.Muted);
            guidance.AutomationId = "sr5-playtime-damage-review-unconfirmed";
            _body.Add(NativeTheme.Card(guidance));
            Button back = NativeTheme.SecondaryButton(Text("Back"));
            back.AutomationId = "sr5-playtime-damage-review-back";
            BindNavigationAvailability(back, renderGeneration, appearanceGeneration);
            back.Clicked += async (_, _) =>
            {
                if (!IsIssuedRender()) return;
                await RunAsync(async () =>
                {
                    if (!IsIssuedRender() || !Sr5PlaytimeDamageWizardPage.CanPopDamagePage(this)) return;
                    await Navigation.PopAsync();
                });
            };
            _body.Add(back);
            return;
        }
        if (displayed is not null)
        {
            _body.Add(NativeTheme.Title(Format("{0} condition track", quote.Original.Label)));
            _body.Add(NativeTheme.Card(NativeTheme.Body(Sr5PlaytimeDamageWizardPage.Detail(quote))));
            identity = NativeTheme.Body(ReviewGuidance(), NativeTheme.Muted);
            identity.AutomationId = "sr5-playtime-damage-review-identity";
            _body.Add(NativeTheme.Card(identity));
        }
        if (!current && _journal.Phase == Sr5PlaytimeDamageTransactionPhase.Reviewed)
        {
            Label stale = NativeTheme.Body(
                Text("The saved runner changed after review. This damage action cannot be applied."),
                NativeTheme.Danger);
            stale.AutomationId = "sr5-playtime-damage-review-stale";
            _body.Add(NativeTheme.Card(stale));
        }
        string saving = Text("Saving runner…");
        Button confirm = NativeTheme.PrimaryButton(confirming ? saving : Text("Confirm and save"));
        confirm.AutomationId = $"sr5-playtime-damage-{Sr5PlaytimeDamageWizardPage.Token(quote.Original.Track)}-confirm";
        confirm.IsEnabled = current && !confirming;
        Button cancel = NativeTheme.SecondaryButton(Text("Cancel"));
        BindNavigationAvailability(cancel, renderGeneration, appearanceGeneration);
        var progress = new ActivityIndicator
        {
            AutomationId = $"sr5-playtime-damage-{Sr5PlaytimeDamageWizardPage.Token(quote.Original.Track)}-saving",
            IsVisible = confirming,
            IsRunning = confirming
        };
        SemanticProperties.SetDescription(progress, saving);
        Label elapsed = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        elapsed.AutomationId = $"sr5-playtime-damage-{Sr5PlaytimeDamageWizardPage.Token(quote.Original.Track)}-saving-elapsed";
        elapsed.IsVisible = false;
        confirm.Clicked += async (_, _) =>
        {
            if (!IsIssuedRender() || !ReferenceEquals(_journal, issuedJournal)) return;
            await RunAsync(async () =>
            {
                if (!IsIssuedRender() || !ReferenceEquals(_journal, issuedJournal)) return;
                _confirmationAppearanceGeneration = appearanceGeneration;
                confirm.IsEnabled = false;
                cancel.IsEnabled = false;
                confirm.Text = saving;
                progress.IsVisible = true;
                progress.IsRunning = true;
                try
                {
                    StartSavingFeedback(elapsed, renderGeneration, appearanceGeneration);
                    await ConfirmAsync(renderGeneration, appearanceGeneration, issuedJournal, identity, confirm, progress);
                }
                finally
                {
                    StopSavingFeedback();
                    _confirmationAppearanceGeneration = 0;
                    // Also stop the original indicator when the page just closed.
                    // RunAsync refreshes the current appearance after the action joins.
                    progress.IsRunning = false;
                    progress.IsVisible = false;
                }
            });
        };
        _body.Add(confirm);
        _body.Add(progress);
        _body.Add(elapsed);
        cancel.AutomationId = $"sr5-playtime-damage-{Sr5PlaytimeDamageWizardPage.Token(quote.Original.Track)}-cancel";
        cancel.Clicked += async (_, _) =>
        {
            if (!IsIssuedRender()) return;
            await RunAsync(async () =>
            {
                if (!IsIssuedRender() || !Sr5PlaytimeDamageWizardPage.CanPopDamagePage(this)) return;
                await Navigation.PopAsync();
            });
        };
        _body.Add(cancel);
    }

    private void BindNavigationAvailability(Button button, long render, long appearance)
    {
        button.IsEnabled = !IsPageActionRunning;
        _updateNavigationAvailability = () =>
        {
            if (render != _renderGeneration || !IsCurrentAppearanceGeneration(appearance)) return;
            button.IsEnabled = !IsPageActionRunning;
        };
    }

    protected override void OnPageActionAvailabilityChanged()
        => _updateNavigationAvailability?.Invoke();

    protected override void OnAppearing()
    {
        StopSavingFeedback();
        base.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        StopSavingFeedback();
        _updateNavigationAvailability = null;
        base.OnDisappearing();
    }

    private void StartSavingFeedback(Label status, long render, long appearance)
    {
        StopSavingFeedback();
        long generation = Volatile.Read(ref _saveFeedbackGeneration);
        var context = _saveFeedbackContext = Coordinator.SaveFeedbackContext;
        _saveElapsed = status;
        try
        {
            var culture = CultureInfo.CurrentUICulture;
            string waiting = Text("Waiting for confirmation. Do not repeat this change.");
            string elapsed = Text("Still working. {0} s elapsed.");
            status.Text = waiting;
            status.IsVisible = true;
            SemanticProperties.SetDescription(status, waiting);
            Coordinator.Changed += OnSavingContextChanged;
            long started = _saveFeedbackClock.GetTimestamp();
            _saveFeedbackTimer = _saveFeedbackTimerFactory?.Invoke() ?? _body.Dispatcher.CreateTimer();
            _saveFeedbackTick = (_, _) =>
            {
                try
                {
                    // UI lifetime only: never query the owner or character on a tick.
                    bool current = generation == Volatile.Read(ref _saveFeedbackGeneration)
                        && context == Coordinator.SaveFeedbackContext
                        && render == _renderGeneration && IsCurrentAppearanceGeneration(appearance)
                        && _confirmationAppearanceGeneration == appearance && _body.Children.Contains(status);
                    if (!current)
                    {
                        if (ReferenceEquals(_saveElapsed, status)) StopSavingFeedback();
                        return;
                    }
                    long seconds = (long)_saveFeedbackClock.GetElapsedTime(started).TotalSeconds;
                    if (seconds >= 5) status.Text = $"{waiting}\n{string.Format(culture, elapsed, seconds)}";
                    // Keep the accessible description stable; do not announce every tick.
                }
                catch (Exception error) when (error is not OutOfMemoryException) { StopSavingFeedback(); }
            };
            // Match the Play opening feedback's monotonic clock and five-second cadence.
            _saveFeedbackTimer.Interval = TimeSpan.FromSeconds(5);
            _saveFeedbackTimer.IsRepeating = true;
            _saveFeedbackTimer.Tick += _saveFeedbackTick;
            _saveFeedbackTimer.Start();
        }
        catch (Exception error) when (error is not OutOfMemoryException) { StopSavingFeedback(); }
    }

    private void OnSavingContextChanged(object? sender, EventArgs args)
    {
        if (_saveFeedbackContext == Coordinator.SaveFeedbackContext) return;
        // Changed can arrive on a worker. Invalidate immediately, then retire UI
        // on its dispatcher without reading state or waiting for the owner lease.
        long generation = Interlocked.Increment(ref _saveFeedbackGeneration);
        try
        {
            _body.Dispatcher.Dispatch(() =>
            {
                if (generation == Volatile.Read(ref _saveFeedbackGeneration)) StopSavingFeedback();
            });
        }
        catch (Exception error) when (error is not OutOfMemoryException) { }
    }

    private void StopSavingFeedback()
    {
        Interlocked.Increment(ref _saveFeedbackGeneration);
        Coordinator.Changed -= OnSavingContextChanged;
        var timer = _saveFeedbackTimer;
        var tick = _saveFeedbackTick;
        var status = _saveElapsed;
        _saveFeedbackTimer = null;
        _saveFeedbackTick = null;
        _saveElapsed = null;
        // Optional feedback must never replace a mutation outcome or mask a receipt.
        try { if (timer is not null && tick is not null) timer.Tick -= tick; }
        catch (Exception error) when (error is not OutOfMemoryException) { }
        try { timer?.Stop(); }
        catch (Exception error) when (error is not OutOfMemoryException) { }
        try { if (status is not null) status.IsVisible = false; }
        catch (Exception error) when (error is not OutOfMemoryException) { }
    }

    private string ReviewGuidance()
        => _journal.Phase == Sr5PlaytimeDamageTransactionPhase.Applied
            ? Text("Damage saved")
            : IsCurrentAppearanceGeneration(_confirmationAppearanceGeneration)
                ? Text("Saving your damage change. Please wait.")
                : _journal.Phase == Sr5PlaytimeDamageTransactionPhase.Applying
                    ? Sr5PlaytimeDamageWizardPage.UnconfirmedSaveNotice()
                    : Text("Nothing is saved until you confirm.");

    private async Task ConfirmAsync(long renderGeneration, long appearanceGeneration,
        Sr5PlaytimeDamageJournal reviewed, Label? identity,
        Button confirm, ActivityIndicator progress)
    {
        bool IsCurrentReview()
            => renderGeneration == _renderGeneration
               && IsCurrentAppearanceGeneration(appearanceGeneration)
               && Sr5PlaytimeDamageWizardPage.IsVisibleDamagePage(this);

        void ShowOutcome(string title, string guidance)
        {
            StopSavingFeedback();
            progress.IsRunning = false;
            progress.IsVisible = false;
            if (!IsCurrentReview()) return;
            confirm.Text = title;
            if (identity is not null) identity.Text = guidance;
        }

        if (!IsCurrentReview() || !ReferenceEquals(_journal, reviewed)
            || reviewed.Phase != Sr5PlaytimeDamageTransactionPhase.Reviewed)
            return;
        Sr5PlaytimeDamageSnapshot? before = ProjectCurrent();
        if (before is null) return;
        if (!_journal.Quote.MatchesOriginal(before))
        {
            ShowOutcome(Text("Runner changed"),
                Text("Reopen the Playtime damage wizard and review the current track."));
            await DisplayAlertAsync(
                Text("Runner changed"),
                Text("Reopen the Playtime damage wizard and review the current track."),
                Text("OK"));
            return;
        }
        // Use the verified review for guidance before the first await. Journal
        // admission still checks the runner again under its own owner lease.
        if (identity is not null) identity.Text = ReviewGuidance();
        if (!IsCurrentReview()) return;
        Sr5PlaytimeDamageJournal applying = null!;
        string blocker = "Original-account damage history is unavailable.";
        bool began = await Task.Run(() => Sr5PlaytimeDamageWizardPage.TryJournalOperation(Coordinator, _originalOwner,
            reviewed.Quote.Original.WorkspaceId, lease =>
                Sr5PlaytimeDamageWizardPage.ProjectWithHeldOwner(Coordinator, lease,
                    reviewed.Quote.Original.WorkspaceId, reviewed.Quote.Original.Track) == before
                && _store.TryBeginApplying(reviewed, out applying, out blocker)));
        // Admission is durable even if a cover or redraw arrived during IO.
        if (began && ReferenceEquals(_journal, reviewed)) _journal = applying;
        if (!IsCurrentReview() || ProjectCurrent() != before) return;
        if (!began)
        {
            ShowOutcome(Text("Confirmation unavailable"), Sr5PlaytimeDamageWizardPage.JournalNotice(blocker));
            await DisplayAlertAsync(Text("Confirmation unavailable"),
                Sr5PlaytimeDamageWizardPage.JournalNotice(blocker), Text("OK"));
            return;
        }
        _journal = applying;

        WorkspaceSaveReceipt? saved;
        try
        {
            using (await Task.Run(() => _store.AcquireApplyingLeaseAsync(applying, CancellationToken.None)))
            {
                Sr5PlaytimeDamageSnapshot? leased = ProjectCurrent();
                if (!IsCurrentReview() || leased is null || !applying.Quote.MatchesOriginal(leased))
                    throw new InvalidOperationException(
                        "The exact reviewed damage snapshot was lost before the mutation lease.");
                saved = await Coordinator.TryApplyAndSaveBoundConditionMonitorEditAsync(
                    new ConditionMonitorEditRequest(
                        applying.Quote.Original.Track,
                        applying.Quote.FilledAfter),
                    _reviewFrame,
                    // This coordinator gate resumes on the calling UI context;
                    // never move the route predicate into journal Task.Run work.
                    IsCurrentReview,
                    CancellationToken.None);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (!IsCurrentReview() || ProjectCurrent() is null) return;
            ShowOutcome(Text("Damage outcome unknown"), Sr5PlaytimeDamageWizardPage.UnconfirmedSaveNotice());
            await DisplayAlertAsync(
                Text("Damage outcome unknown"),
                Sr5PlaytimeDamageWizardPage.UnconfirmedSaveNotice(),
                Text("OK"));
            return;
        }

        Sr5PlaytimeDamageSnapshot? observed = ProjectCurrent();
        if (saved is null || observed is null
            || saved.Id != applying.Quote.Original.WorkspaceId
            || saved.ContentRevision != observed.WorkspaceRevision
            || saved.SavedRevision != observed.WorkspaceRevision)
        {
            if (!IsCurrentReview() || observed is null) return;
            ShowOutcome(Text("Damage outcome unknown"), Sr5PlaytimeDamageWizardPage.UnconfirmedSaveNotice());
            await DisplayAlertAsync(
                Text("Damage outcome unknown"),
                Sr5PlaytimeDamageWizardPage.UnconfirmedSaveNotice(),
                Text("OK"));
            return;
        }
        Sr5PlaytimeDamageRecoveryObservation observation =
            Sr5PlaytimeDamageIntegrity.Observe(applying, observed, out _);
        // A failed/unknown joined dispatch is never made retryable here merely
        // because a later view resembles the original. Recovery is a separate
        // original-account operation after all execution leases have ended.
        Sr5PlaytimeDamageJournal applied = null!;
        bool completed = observation == Sr5PlaytimeDamageRecoveryObservation.Applied
            && await Task.Run(() => Sr5PlaytimeDamageWizardPage.TryJournalOperation(Coordinator, _originalOwner,
                applying.Quote.Original.WorkspaceId, lease =>
                    Sr5PlaytimeDamageWizardPage.ProjectWithHeldOwner(Coordinator, lease,
                        applying.Quote.Original.WorkspaceId, applying.Quote.Original.Track) == observed
                    && _store.TryComplete(applying, observed, out applied, out blocker)));
        // The journal has joined. Do not retain pending feedback while the
        // completed/unknown outcome dialog or navigation is still awaiting UI.
        StopSavingFeedback();
        // The confirmation belongs to the reviewed journal, even if a refresh
        // replaced its button while the original save was completing. Only the
        // issuing render may show a dialog or navigate.
        if (!IsCurrentAppearanceGeneration(appearanceGeneration) || ProjectCurrent() != observed) return;
        if (completed) _journal = applied;
        if (!IsCurrentReview()) return;
        if (!completed)
        {
            if (!IsCurrentReview() || ProjectCurrent() is null) return;
            ShowOutcome(Text("Damage outcome unknown"), Sr5PlaytimeDamageWizardPage.UnconfirmedSaveNotice());
            await DisplayAlertAsync(
                Text("Damage outcome unknown"),
                Sr5PlaytimeDamageWizardPage.UnconfirmedSaveNotice(),
                Text("OK"));
            return;
        }
        ShowOutcome(Text("Damage saved"), Text("Damage saved"));
        // The returning wizard shows the persisted change and owns the Done action.
        if (NativeTheme.TechnicalDetailsEnabled)
        {
            await DisplayAlertAsync(
                Text("Damage saved"),
                Format("Verified runner revision {0}. Receipt {1}.",
                    applied.Receipt!.AppliedWorkspaceRevision, Sr5TableWizardPage.ShortDigest(applied.Receipt.ReceiptDigest)),
                Text("OK"));
        }
        if (IsCurrentReview() && _journal == applied && ProjectCurrent() == observed
            && Sr5PlaytimeDamageWizardPage.CanPopDamagePage(this))
            await Navigation.PopAsync();
    }

    private Sr5PlaytimeDamageSnapshot? ProjectCurrent()
    {
        if (_originalOwner is not { IsValid: true } owner
            || owner.Owner != _journal.Quote.Original.AccountOwner) return null;
        return Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(Coordinator, _originalOwner,
            _journal.Quote.Original.WorkspaceId, _journal.Quote.Original.Track);
    }
}
