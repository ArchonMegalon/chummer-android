using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private readonly object _afterRunRewardSelectionGate = new();
    private long _afterRunRewardSelectionGeneration = 1;
    private CharacterWorkspaceId? _afterRunRewardObservedWorkspace;
    // A shell refresh can fail after the presenter has cleared its own
    // error. Keep only a navigation hint, never a receipt or write authority.
    private volatile CareerSocialEntry? _afterRunRefreshPending;
    private ICharacterAfterRunRewardService? _afterRunRewardService;
    private Sr5AfterRunRewardCheckpointStore? _afterRunRewardCheckpoints;

    private void InitializeAfterRunRewardHost(ICharacterAfterRunRewardService? service,
        Sr5AfterRunRewardCheckpointStore? checkpoints)
    {
        _afterRunRewardService = service;
        _afterRunRewardCheckpoints = checkpoints;
        lock (_afterRunRewardSelectionGate) _afterRunRewardObservedWorkspace = State.WorkspaceId;
    }

    public bool SupportsAfterRunRewardEntry
        => !_disposed && _afterRunRewardService is not null && _afterRunRewardCheckpoints is not null;

    // Display only: these Core transactions save locally, without invoking the
    // explicit More > Save roaming callback. Never save or recover an upload here.
    internal string? AfterRunSavedSyncHint(CharacterWorkspaceId workspaceId, OwnerContextStamp? expectedOwner)
    {
        var state = State;
        if (_disposed || state.IsBusy || state.IsDirty || state.Error is not null
            || state.WorkspaceId != workspaceId || state.ContentRevision <= 0
            || state.SavedRevision != state.ContentRevision
            || expectedOwner is not { IsValid: true } owner
            || state.DisplayOwnerContext != owner || state.Session.OwnerContext != owner
            || !IsNativePersistenceOwnerCurrent(owner)) return null;
        return owner.Owner.IsLocalSingleUser
            ? PhoneStrings.Get("SyncSavedLocal", "Saved on this device.")
            : PhoneStrings.SavedAfterRunSyncHint();
    }

    internal Sr5AfterRunRewardPhoneModel CreateAfterRunRewardModel(DateTime localNow,
        ISr5CareerCheckpointOwnerAuthority? owner = null)
    {
        if (!SupportsAfterRunRewardEntry)
            throw new InvalidOperationException("The local Core reward authority is unavailable.");
        var host = new RunnerSessionSr5AfterRunRewardHost(this,
            owner ?? new PreferencesSr5CareerCheckpointOwnerAuthority());
        if (!host.Current.IsCleanSavedSr5())
            throw new InvalidOperationException("Open a clean saved SR5 Career runner before recording rewards.");
        return new(new Sr5AfterRunRewardCoordinator(_afterRunRewardService!, host,
            _afterRunRewardCheckpoints!), host, host, localNow, ReadPreparedRunRewardIdAsync);
    }

    /// <summary>
    /// Observe local recovery before choosing a catalog route. A newly available
    /// run proposal must not strand an older local reward. No lookup, retry,
    /// confirmation, journal write or owner release happens during this read.
    /// </summary>
    internal async Task<Sr5AfterRunRewardPhoneModel?> PrepareAfterRunRewardEntryAsync(
        bool allowNewReward, CancellationToken cancellationToken = default,
        ISr5CareerCheckpointOwnerAuthority? owner = null,
        bool allowRecordedReceiptFallback = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!SupportsAfterRunRewardEntry) return null;
        var model = CreateAfterRunRewardModel(DateTime.Now, owner);
        await model.InitializeAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!model.HasCurrentSelection)
            throw new InvalidOperationException(PhoneStrings.Get("AfterRunRewardRunnerChanged",
                "The selected runner changed. Reopen After Run for the current saved runner."));
        // Only an independently owned, read-only historical receipt may remain
        // visible when this observation is blocked. It grants no write access;
        // its acknowledgment still requires the shared unowned gate.
        if (!allowNewReward && !allowRecordedReceiptFallback
            && model.Status == Sr5AfterRunRewardPhoneStatus.JournalUnavailable)
            throw new InvalidOperationException(PhoneStrings.Get("AfterRunRewardJournalUnavailable",
                "A pending Career operation or unreadable journal prevents a new reward. Resolve that operation first; nothing has been cleared."));
        return allowNewReward || model.HasRetainedIntent ? model : null;
    }

    // Explicit selection expires an open review even if account, workspace
    // and saved revision all match. Ordinary same-runner saves keep it live.
    internal long RunnerSelectionGeneration
    {
        get
        {
            lock (_afterRunRewardSelectionGate)
            {
                ObserveAfterRunRewardWorkspaceLocked(State.WorkspaceId);
                return _afterRunRewardSelectionGeneration;
            }
        }
    }

    // These reads contain no Preferences, controls, XML parsing or file I/O.
    // One immutable presenter state and one selection generation form the frame.
    internal Sr5AfterRunRewardRunnerBinding CaptureAfterRunRewardBinding(Guid ownerId)
    {
        lock (_afterRunRewardSelectionGate)
        {
            var state = State;
            ObserveAfterRunRewardWorkspaceLocked(state.WorkspaceId);
            return new(_disposed ? Guid.Empty : ownerId, state.WorkspaceId ?? default, _afterRunRewardSelectionGeneration,
                state.Profile?.Created == true, state.Rules?.GameEdition,
                state.ContentRevision, state.SavedRevision, state.IsDirty,
                _disposed ? "The runner session is closed."
                    : state.IsBusy ? "The selected runner is still loading." : state.Error,
                IsBusy: state.IsBusy);
        }
    }

    private void ObserveAfterRunRewardSelection()
    {
        lock (_afterRunRewardSelectionGate) ObserveAfterRunRewardWorkspaceLocked(State.WorkspaceId);
    }

    private void ObserveAfterRunRewardWorkspaceLocked(CharacterWorkspaceId? workspaceId)
    {
        if (_afterRunRewardObservedWorkspace == workspaceId) return;
        _afterRunRewardObservedWorkspace = workspaceId;
        _afterRunRefreshPending = null;
        _afterRunRewardSelectionGeneration = checked(_afterRunRewardSelectionGeneration + 1);
    }

    // Explicit selection/import intents fence an A -> B -> A cycle even if a
    // queued page refresh only observes the final A. Ordinary same-runner loads
    // and revision updates must not invalidate the reward's own reload handoff.
    private void AdvanceAfterRunRewardSelection()
    {
        lock (_afterRunRewardSelectionGate)
        {
            _afterRunRewardSelectionGeneration = checked(_afterRunRewardSelectionGeneration + 1);
            _afterRunRewardObservedWorkspace = State.WorkspaceId;
            _afterRunRefreshPending = null;
        }
    }

    internal CareerSocialEntry? CaptureAfterRunReload()
    {
        var pending = _afterRunRefreshPending;
        if (!SupportsAfterRunRewardEntry || (pending is null && string.IsNullOrWhiteSpace(State.Error))
            || CaptureSr5CareerWizardNavigation() is not { } entry
            || !entry.Runner.CanReloadSavedSr5()) return null;

        return !entry.Runner.IsCleanSavedSr5()
            || (pending is not null && pending.Owner == entry.Owner && entry.Runner.SameSelection(pending.Runner))
            ? entry : null;
    }

    internal async Task ReloadAfterRunRewardWorkspaceAsync(Sr5AfterRunRewardRunnerBinding expected,
        CancellationToken cancellationToken, CareerSocialEntry? returning = null)
    {
        ArgumentNullException.ThrowIfNull(expected);
        long refreshStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        TraceAfterRunRewardRefreshTiming("reload-started", refreshStarted);
        await _workspaceActivationGate.WaitAsync(cancellationToken);
        try
        {
            TraceAfterRunRewardRefreshTiming("activation-entered", refreshStarted);
            var original = State;
            // Revalidate the page's original selection after acquiring the gate.
            if (returning is not null && (returning.Runner != expected
                || CaptureAfterRunReload() != returning))
                throw new InvalidOperationException("The selected reward runner changed before reload.");
            var before = CaptureAfterRunRewardBinding(expected.OwnerId);
            if (!expected.CanReloadSavedSr5() || before != expected
                || original.WorkspaceId != expected.WorkspaceId)
                throw new InvalidOperationException("The selected reward runner changed before reload.");

            async Task<bool> RefreshAndSynchronizeAsync(CancellationToken token)
            {
                // Read the existing runtime store into the existing presenter.
                // Keep the original owner and every fresh read/admission fence.
                // Neither this callback nor its display scope can credit a reward.
                await RefreshAfterRunSavedWorkspaceAsync(
                    original.DisplayOwnerContext, expected.WorkspaceId, token);
                TraceAfterRunRewardRefreshTiming("presenter-reloaded", refreshStarted);
                token.ThrowIfCancellationRequested();
                RequireRewardReloadSelection(expected, original.DisplayOwnerContext);
                await SyncShellAsync(token);
                TraceAfterRunRewardRefreshTiming("shell-synchronized", refreshStarted);
                RequireRewardReloadSelection(expected, original.DisplayOwnerContext);
                return true;
            }

            if (original.DisplayOwnerContext is { IsValid: true } displayOwner)
                _afterRunRefreshPending = new(displayOwner, expected);
            if (original.DisplayOwnerContext is { } owner
                && _client is IOwnerBoundWorkspaceRefreshObservationClient observations)
                await observations.ObserveWorkspaceRefreshAsync(owner, expected.WorkspaceId,
                    RefreshAndSynchronizeAsync, cancellationToken);
            else
                await RefreshAndSynchronizeAsync(cancellationToken);
            RequireRewardReloadSelection(expected, original.DisplayOwnerContext);
            _afterRunRefreshPending = null;
            NotifyChanged();
            TraceAfterRunRewardRefreshTiming("host-reload-completed", refreshStarted);
        }
        finally { _workspaceActivationGate.Release(); }
    }

    // Call under the workspace activation gate with the caller's original
    // selection checks. A canceled post-commit read must retain the admitted
    // display owner so the same durable reward or settlement can be recovered.
    private async Task RefreshAfterRunSavedWorkspaceAsync(OwnerContextStamp? expectedOwner,
        CharacterWorkspaceId workspaceId, CancellationToken cancellationToken)
    {
        if (expectedOwner is { } owner)
        {
            if (_presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh)
                throw new InvalidOperationException("Owner-bound After Run refresh is unavailable.");
            // Both reward and settlement callers validate the refreshed owner
            // and perform their own shell sync under the activation gate. Avoid
            // a second roster/inbound pass inside this presenter reload.
            await refresh.LoadBeforeShellSyncAsync(owner, workspaceId, cancellationToken).ConfigureAwait(false);
        }
        else
            await _presenter.LoadAsync(workspaceId, cancellationToken).ConfigureAwait(false);
    }

    // Local diagnostic metadata only. Fixed stages and cumulative durations do
    // not contain runner/account data and never grant acknowledgement authority.
    private static void TraceAfterRunRewardRefreshTiming(string stage, long started)
    {
        try
        {
            long elapsed = checked((long)Math.Round(
                System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                MidpointRounding.AwayFromZero));
            string payload = FormattableString.Invariant(
                $"CHUMMER_REWARD_REFRESH {{\"schema\":\"chummer.android.reward-refresh-timing/v1\",\"stage\":\"{stage}\",\"elapsedMs\":{elapsed}}}");
#if ANDROID
            global::Android.Util.Log.Info("ChummerRewardRefresh", payload);
#else
            Console.WriteLine(payload);
#endif
        }
        catch (Exception) { /* Diagnostics must not alter the reward/read outcome. */ }
    }

    private void RequireRewardReloadSelection(Sr5AfterRunRewardRunnerBinding expected,
        OwnerContextStamp? originalOwner)
    {
        var current = CaptureAfterRunRewardBinding(expected.OwnerId);
        if (!current.IsCleanSavedSr5() || !current.SameSelection(expected)
            || State.DisplayOwnerContext != originalOwner)
            throw new InvalidOperationException("The saved reward runner could not be reloaded in its original selection.");
    }
}
