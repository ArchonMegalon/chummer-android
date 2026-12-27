using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Android.Platform;
using Chummer.Contracts.Workspaces;
using Chummer.Desktop.Runtime;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    // Display ownership is separate from NativeDurableSaveNotice. Once a view
    // departs, returning to the same runner/revision cannot revive an old result.
    private sealed class NativeSyncDisplay(CharacterOverviewState original, string text, bool checkSavedRevision)
    {
        internal CharacterOverviewState Original { get; } = original;
        internal OwnerContextStamp? Authority;
        internal string Text = text;
        internal object? ProgressIdentity;
        internal bool Terminal;
        internal long? SavedRevision = checkSavedRevision ? original.SavedRevision : null;
        private int _retired;

        internal bool Observe(CharacterOverviewState current)
        {
            if (current.DisplayOwnerContext != Original.DisplayOwnerContext
                || current.WorkspaceId != Original.WorkspaceId || current.ContentRevision != Original.ContentRevision
                || SavedRevision is { } saved && current.SavedRevision != saved)
                Interlocked.Exchange(ref _retired, 1);
            return Volatile.Read(ref _retired) == 0;
        }
        internal void Retire() => Interlocked.Exchange(ref _retired, 1);
    }

    private NativeSyncDisplay? _syncDisplay;
    // Transient evidence from a completed sync, never inferred from an empty
    // journal or carried across a reload, activation, owner change or edit.
    private sealed record SavedRunnerSyncConfirmation(CharacterOverviewState Original, long Activation);
    private SavedRunnerSyncConfirmation? _savedRunnerSyncConfirmation;

    // Typed, transient evidence only. A notice string or a cached roster cannot
    // create this action, and returning to an old selection cannot revive it.
    internal sealed record SavedRunnerSyncConflict(CharacterOverviewState Original, long Activation);
    private SavedRunnerSyncConflict? _savedRunnerSyncConflict;

    internal SavedRunnerSyncConflict? CurrentSavedRunnerSyncConflict
        => CanSyncSavedRunner && Volatile.Read(ref _savedRunnerSyncConflict) is { } conflict
            && IsSavedRunnerSyncConflictCurrent(conflict) ? conflict : null;

    internal bool IsSavedRunnerSyncConflictCurrent(SavedRunnerSyncConflict conflict)
    {
        bool current = ReferenceEquals(Volatile.Read(ref _savedRunnerSyncConflict), conflict)
            && IsSavedRunnerSyncSelectionCurrent(conflict.Original, conflict.Activation)
            && conflict.Original.Profile?.Created == true && State.Profile?.Created == true
            && string.Equals(conflict.Original.Rules?.GameEdition, "SR5", StringComparison.OrdinalIgnoreCase)
            && string.Equals(State.Rules?.GameEdition, "SR5", StringComparison.OrdinalIgnoreCase)
            && conflict.Original.DisplayOwnerContext is { IsValid: true } owner
            && !owner.Owner.IsLocalSingleUser && LinkedRosterOwner == owner;
        if (!current) Interlocked.CompareExchange(ref _savedRunnerSyncConflict, null, conflict);
        return current;
    }

    private bool IsSavedRunnerSyncConfirmationCurrent(SavedRunnerSyncConfirmation confirmation)
        => IsSavedRunnerSyncSelectionCurrent(confirmation.Original, confirmation.Activation);

    private bool IsSavedRunnerSyncSelectionCurrent(CharacterOverviewState original, long activation)
    {
        var current = State;
        return !_lifetime.IsCancellationRequested && !_disposed && !current.IsDirty && current.Error is null
            && !original.IsDirty && original.Error is null && original.ContentRevision == original.SavedRevision
            && original.SavedRevision > 0 && current.ContentRevision == original.SavedRevision
            && current.SavedRevision == original.SavedRevision && current.WorkspaceId == original.WorkspaceId
            && current.DisplayOwnerContext == original.DisplayOwnerContext
            && ReferenceEquals(current.Session, original.Session)
            && CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration == activation
            && IsNativePersistenceOwnerCurrent(original.DisplayOwnerContext);
    }

    private async Task ObserveSavedRunnerSyncOutcomeAsync(SavedRunnerSyncConfirmation selection,
        DesktopWorkspaceRoamingResult result, Func<bool> current)
    {
        if (!current() || !IsSavedRunnerSyncConfirmationCurrent(selection)) return;
        if (result.Outcome is DesktopWorkspaceRoamingOutcome.Applied or DesktopWorkspaceRoamingOutcome.AlreadyCurrent)
        {
            if (Interlocked.Exchange(ref _savedRunnerSyncConflict, null) is not null) NotifyChanged();
        }
        else if (result.Outcome == DesktopWorkspaceRoamingOutcome.Conflict && result.SourceRecoveryMessage is null)
        {
            if (selection.Original.DisplayOwnerContext is not { } owner
                || selection.Original.WorkspaceId is not { } id) return;
            // Conflict can retain an unmatched original upload. Only verified
            // absence of this runner's custody permits the review shortcut.
            bool? pending = await Task.Run(() => _continuationRoaming?.ReadPendingSync(owner, id)).ConfigureAwait(false);
            if (pending != false || !current() || !IsSavedRunnerSyncConfirmationCurrent(selection)) return;
            var conflict = new SavedRunnerSyncConflict(selection.Original, selection.Activation);
            Volatile.Write(ref _savedRunnerSyncConflict, conflict);
            if (IsSavedRunnerSyncConflictCurrent(conflict)) NotifyChanged();
        }
    }

    internal sealed record SavedRunnerOnlineReviewTarget(AndroidOnlineCharacter Character,
        IReadOnlyList<AndroidOnlineCharacter> Roster, Func<bool> IsCurrent);

    internal static string SavedRunnerOnlineReviewUnavailable => PhoneStrings.Get("SyncReviewOnlineUnavailable",
        "A fresh online runner list could not be verified. Keep this saved copy and try again.");

    internal async Task<(SavedRunnerOnlineReviewTarget? Target, string? Failure)> LoadSavedRunnerOnlineReviewAsync(
        SavedRunnerSyncConflict conflict, Func<bool> currentPage, CancellationToken ct)
    {
        using var read = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
        read.CancelAfter(TimeSpan.FromSeconds(30));
        bool Current() => !read.IsCancellationRequested && currentPage() && IsSavedRunnerSyncConflictCurrent(conflict);
        bool admitted = false;
        try
        {
            if (!Current()) return (null, null);
            admitted = await _linkedDataRefreshGate.WaitAsync(0, read.Token);
            if (!admitted) return (null, SavedRunnerOnlineReviewUnavailable);
            if (!Current() || conflict.Original.DisplayOwnerContext is not { } owner
                || conflict.Original.WorkspaceId is not { } id) return (null, null);
            var previous = Volatile.Read(ref _continuationCatalog);
            long generation = unchecked(Volatile.Read(ref _continuationCatalogGeneration) + 1);
            // Reuse signed roster admission, but deliberately bypass the recent-list
            // shortcut. A failed, superseded or unadmitted read has no fallback.
            await Task.Run(async () =>
            {
                // Recheck custody under roster admission, off the UI thread.
                // A missing service or unreadable journal also forbids dispatch.
                if (!Current() || _continuationRoaming?.ReadPendingSync(owner, id) != false || !Current()) return;
                await RefreshContinuationCatalogAsync(read.Token, includeCampaigns: false, automaticOwner: owner);
            }, read.Token);
            if (!Current()) return (null, null);
            var catalog = Volatile.Read(ref _continuationCatalog);
            if (catalog is null || ReferenceEquals(catalog, previous) || catalog.Owner != owner || !OnlineRunnersLoaded
                || Volatile.Read(ref _continuationCatalogGeneration) != generation)
                return (null, SavedRunnerOnlineReviewUnavailable);
            var matches = catalog.Items.Where(item => string.Equals(item.Character.WorkspaceId,
                conflict.Original.WorkspaceId!.Value.Value, StringComparison.Ordinal)).Take(2).ToArray();
            if (matches.Length != 1)
                return (null, PhoneStrings.Get("SyncReviewOnlineMissing",
                    "The fresh online list does not contain exactly one matching runner. Keep this saved copy and check Online runners."));
            var item = matches[0];
            if (!HasCompleteOnlineContinuation(item.Character)
                || item.RuleEnvironment is not null && (_ruleEnvironments is null || _ruleEnvironmentJournal is null
                    || _presenter is not IOwnerBoundWorkspaceRuleEnvironmentPresenter)
                || _client is not IOwnerBoundWorkspaceContinuationClient
                || _presenter is not IOwnerBoundWorkspaceContinuationPresenter)
                return (null, PhoneStrings.Get("SyncReviewOnlineIneligible",
                    "The matching online runner has no complete workspace and rules available for review. Keep this saved copy and check the upload on the source device."));
            var roster = OnlineCharacters;
            bool TargetCurrent() => IsSavedRunnerSyncConflictCurrent(conflict)
                && ReferenceEquals(Volatile.Read(ref _continuationCatalog), catalog)
                && Volatile.Read(ref _continuationCatalogGeneration) == generation
                && ReferenceEquals(OnlineCharacters, roster) && HasCompleteOnlineContinuation(item.Character);
            return TargetCurrent() ? (new SavedRunnerOnlineReviewTarget(item.Character, roster, TargetCurrent), null) : (null, null);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return (null, SavedRunnerOnlineReviewUnavailable);
        }
        finally
        {
            if (admitted) _linkedDataRefreshGate.Release();
        }
    }

    internal bool ShouldOfferSavedRunnerSync => CanSyncSavedRunner
        && !(Volatile.Read(ref _savedRunnerSyncConfirmation) is { } confirmed
            && IsSavedRunnerSyncConfirmationCurrent(confirmed));

    private async Task ConfirmSavedRunnerSyncAsync(SavedRunnerSyncConfirmation confirmation,
        DesktopWorkspaceRoamingResult result, Func<bool> current)
    {
        await ObserveSavedRunnerSyncOutcomeAsync(confirmation, result, current);
        if (result.Outcome is not (DesktopWorkspaceRoamingOutcome.Applied or DesktopWorkspaceRoamingOutcome.AlreadyCurrent)
            || result.SourceRecoveryMessage is not null || !current()
            || !IsSavedRunnerSyncConfirmationCurrent(confirmation)
            || confirmation.Original.DisplayOwnerContext is not { } owner
            || confirmation.Original.WorkspaceId is not { } id) return;
        // The journal is local, but this also runs after manual sync on the UI
        // caller. Keep the final custody read off that caller's thread.
        bool? pending = await Task.Run(() => _continuationRoaming?.ReadPendingSync(owner, id)).ConfigureAwait(false);
        if (pending == false && current() && IsSavedRunnerSyncConfirmationCurrent(confirmation))
            Volatile.Write(ref _savedRunnerSyncConfirmation, confirmation);
    }

    internal Task AutomaticSavedRunnerSync { get; private set; } = Task.CompletedTask;
    private int _automaticSavedRunnerSyncBusy;

    private async Task StartReopenedSavedRunnerSyncAsync(CancellationToken ct)
    {
        var opened = State;
        if (ct.IsCancellationRequested || opened.IsDirty || opened.Error is not null
            || opened.DisplayOwnerContext is not { IsValid: true } owner || owner.Owner.IsLocalSingleUser
            || opened.WorkspaceId is not { } id || opened.SavedRevision < 1
            || opened.ContentRevision != opened.SavedRevision || !IsNativePersistenceOwnerCurrent(owner)
            || _continuationRoaming is not { } roaming) return;

        // Read the original operation and base under one owner lease, away from
        // the UI. Reopening waits only for local admission, never for transport.
        var selection = new SavedRunnerSyncConfirmation(opened, CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration);
        var prior = _syncDisplay;
        var work = await Task.Run(() => roaming.ReadReopenWork(owner, id, opened.SavedRevision));
        if (work == AndroidWorkspaceContinuationRoamingSync.ReopenWork.None || ct.IsCancellationRequested
            || !ReferenceEquals(prior, _syncDisplay) || !IsSavedRunnerSyncConfirmationCurrent(selection)) return;
        if (work == AndroidWorkspaceContinuationRoamingSync.ReopenWork.CheckOriginal)
        {
            _ = QueueUploadLookup(automatic: false, ct);
            return;
        }
        var display = BeginSyncDisplay(opened, PhoneStrings.SavedRunnerOnlineUnconfirmed(false), recovery: true);
        StartAutomaticSavedRunnerSync(display, new(owner, id, opened.SavedRevision,
            ToolbarSaveStatus.Checked, display.Text, false), ct, reopened: true);
    }

    private void StartAutomaticSavedRunnerSync(NativeSyncDisplay display, ToolbarSaveOutcome saved, CancellationToken ct,
        bool reopened = false)
    {
        if (_continuationRoaming is null || saved.Owner.Owner.IsLocalSingleUser || ct.IsCancellationRequested
            || !IsSyncDisplayCurrent(display)) return;
        var confirmation = new SavedRunnerSyncConfirmation(State, CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration);
        Volatile.Write(ref _savedRunnerSyncConfirmation, null);
        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
        bool CanReport() => IsSyncDisplayCurrent(display)
            && State.ContentRevision == saved.Revision && State.SavedRevision == saved.Revision && !State.IsDirty;
        bool Current() => !lifetime.IsCancellationRequested && CanReport();
        Func<bool> current = Current;
        display.ProgressIdentity = current;
        string preparing = PhoneStrings.Get("SyncSavedRunnerProgress",
            "Syncing the saved runner and its original rules… Keep this copy until online saving is confirmed.");
        SetSyncDisplayNotice(display, preparing);
        var automatic = saved with { Message = preparing };
        SetToolbarSaveOutcome(automatic);
        void Report(string message)
        {
            lock (_toolbarSaveSync)
            {
                if (!CanReport() || !_toolbarSaveOutcomes.TryGetValue((saved.Owner.Owner, saved.WorkspaceId), out var retained)
                    || !ReferenceEquals(retained, automatic)) return;
                _toolbarSaveOutcomes[(saved.Owner.Owner, saved.WorkspaceId)] = saved with { Message = message };
            }
            SetSyncDisplayNotice(display, message);
        }
        // The existing saved-runner service owns bounded transfer, single-flight
        // admission and durable original-publication recovery. Keep its entire
        // preparation off the UI/local persistence queue. No Save is repeated.
        // Toolbar Save serializes admission. A later durable revision waits for the
        // earlier transfer to settle and rechecks its own context before dispatch.
        // Save and normal reopen have different UI admission gates. Join the
        // same tail atomically so concurrent arrivals cannot drop the latest
        // durable revision or overlap the transfer service's single-flight slot.
        lock (_toolbarSaveSync)
        {
            Task previous = AutomaticSavedRunnerSync;
            var key = (saved.Owner.Owner, saved.WorkspaceId, saved.Revision);
            _lastUploadLookup = null;
            Interlocked.Increment(ref _automaticSavedRunnerSyncBusy);
            AutomaticSavedRunnerSync = Task.Run(async () =>
            {
                try
                {
                    await previous.ConfigureAwait(false);
                    if (!Current()) return;
                    var result = await (reopened
                        ? _continuationRoaming.SynchronizeReopenedRunnerAsync(saved.Owner, saved.WorkspaceId,
                            saved.Revision, current, lifetime.Token)
                        : _continuationRoaming.SynchronizeSavedRunnerAsync(saved.Owner, saved.WorkspaceId,
                            saved.Revision, current, lifetime.Token)).ConfigureAwait(false);
                    if (!CanReport()) return;
                    await ConfirmSavedRunnerSyncAsync(confirmation, result, Current).ConfigureAwait(false);
                    string message = result.SourceRecoveryMessage ?? SaveSyncMessage(saved.Owner, result);
                    Report(message);
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    if (!CanReport()) return;
                    string message = SaveSyncMessage(saved.Owner, null);
                    Report(message);
                }
                finally
                {
                    lifetime.Dispose();
                    lock (_toolbarSaveSync)
                        if (_toolbarSaveConfirmations.TryGetValue(key, out var latest) && ReferenceEquals(latest, display))
                            _toolbarSaveConfirmations.Remove(key);
                    Interlocked.Decrement(ref _automaticSavedRunnerSyncBusy);
                    try { NotifyChanged(); }
                    catch (Exception error) when (error is not OutOfMemoryException) { }
                }
            });
            // Bind the Save button to this exact confirmation under the same lock
            // as its task. A later reopen can join the tail before this task exits.
            _toolbarSaveConfirmations[key] = display;
        }
    }

    private NativeSyncDisplay BeginSyncDisplay(CharacterOverviewState original, string text, bool recovery = false)
    {
        Interlocked.Exchange(ref _savedRunnerSyncConflict, null);
        _syncDisplay?.Retire();
        string owned = new(text.AsSpan());
        var display = new NativeSyncDisplay(original, owned, recovery);
        display.Authority = original.DisplayOwnerContext
            ?? (TryCaptureNativeDisplayOwner(out var owner) ? owner : null);
        _syncDisplay = display;
        _notice = owned;
        return display;
    }

    private bool IsSyncDisplayCurrent(NativeSyncDisplay display)
        => ReferenceEquals(_syncDisplay, display) && !_lifetime.IsCancellationRequested
            && display.Observe(State) && IsNativePersistenceOwnerCurrent(display.Authority);

    private void ObserveSyncDisplay()
    {
        if (Volatile.Read(ref _savedRunnerSyncConflict) is { } conflict) IsSavedRunnerSyncConflictCurrent(conflict);
        if (_syncDisplay is { } display && !IsSyncDisplayCurrent(display)) display.Retire();
        if (Volatile.Read(ref _savedRunnerSyncConfirmation) is { } confirmed
            && !IsSavedRunnerSyncConfirmationCurrent(confirmed))
            Interlocked.CompareExchange(ref _savedRunnerSyncConfirmation, null, confirmed);
    }

    private bool HasStaleSyncDisplayNotice => _syncDisplay is { } display
        && ReferenceEquals(_notice, display.Text) && !IsSyncDisplayCurrent(display);

    private void SetSyncDisplayNotice(NativeSyncDisplay display, string text)
    {
        if (!IsSyncDisplayCurrent(display) || !ReferenceEquals(_notice, display.Text)) return;
        display.Text = new(text.AsSpan());
        display.Terminal = true;
        _notice = display.Text;
    }

    private void FinishSyncDisplay(NativeSyncDisplay display)
    {
        if (!ReferenceEquals(_syncDisplay, display) || display.Terminal) return;
        if (ReferenceEquals(_notice, display.Text)) _notice = null;
        display.Retire();
        _syncDisplay = null;
    }

    private string SaveSyncMessage(OwnerContextStamp? owner, DesktopWorkspaceRoamingResult? result)
    {
        if (owner is not { } authorized || authorized.Owner.IsLocalSingleUser)
            return PhoneStrings.Get("SyncSavedLocal", "Saved on this device.");
        return result?.Outcome switch
        {
            DesktopWorkspaceRoamingOutcome.Applied or DesktopWorkspaceRoamingOutcome.AlreadyCurrent
                => PhoneStrings.Get("SyncSavedOnline", "Saved on this device. Online save confirmed for your account."),
            DesktopWorkspaceRoamingOutcome.Conflict
                => PhoneStrings.Get("SyncSavedConflict", "Saved on this device. The online copy conflicts with this runner. Keep both copies and review the online runner."),
            _ => PhoneStrings.SavedRunnerOnlineUnconfirmed(
                _syncDisplay is { } display && display.Authority == authorized
                    && display.Original.WorkspaceId is { } workspace
                    ? _continuationRoaming?.ReadPendingSync(authorized, workspace) : null)
        };
    }

    public bool CanSyncSavedRunner => !IsBusy && Volatile.Read(ref _toolbarSaveBusy) == 0
        && Volatile.Read(ref _automaticSavedRunnerSyncBusy) == 0
        && _continuationRoaming is not null
        && State.DisplayOwnerContext is { IsValid: true } owner && !owner.Owner.IsLocalSingleUser
        && IsNativePersistenceOwnerCurrent(owner) && State.WorkspaceId is not null
        && State.ContentRevision > 0 && State.ContentRevision == State.SavedRevision;

    public async Task SyncSavedRunnerAsync(CancellationToken ct = default)
    {
        if (!CanSyncSavedRunner || Interlocked.CompareExchange(ref _toolbarSaveBusy, 1, 0) != 0) return;
        var original = State;
        var confirmation = new SavedRunnerSyncConfirmation(original, CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration);
        Volatile.Write(ref _savedRunnerSyncConfirmation, null);
        var display = BeginSyncDisplay(original, PhoneStrings.Get("SyncSavedRunnerProgress",
            "Syncing the saved runner and its original rules… Keep this copy until online saving is confirmed."), recovery: true);
        bool admitted = false;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
        Func<bool> current = () => !lifetime.IsCancellationRequested && IsSyncDisplayCurrent(display);
        display.ProgressIdentity = current;
        NotifyChanged();
        try
        {
            await _workspaceActivationGate.WaitAsync(lifetime.Token);
            admitted = true;
            if (!current() || display.Authority is not { IsValid: true } owner
                || original.WorkspaceId is not { } id || _continuationRoaming is null) return;
            // The transfer can reach synchronous journal reads before its first
            // network await, including the offline or interrupted-upload path.
            var result = await Task.Run(() => _continuationRoaming.SynchronizeSavedRunnerAsync(owner, id,
                original.SavedRevision, current, lifetime.Token), lifetime.Token);
            await ConfirmSavedRunnerSyncAsync(confirmation, result, current);
            if (!current()) return;
            string message = result.SourceRecoveryMessage ?? await Task.Run(() => SaveSyncMessage(owner, result));
            if (current()) SetSyncDisplayNotice(display, message);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (current()) SetSyncDisplayNotice(display, PhoneStrings.Get("SyncSavedRunnerUnconfirmed",
                "Sync is not confirmed. Keep the saved runner. Reconnect with the original account and use Sync saved runner to continue; an uncertain upload will be checked before anything is sent."));
        }
        finally
        {
            if (admitted) _workspaceActivationGate.Release();
            Interlocked.Exchange(ref _toolbarSaveBusy, 0);
            FinishSyncDisplay(display);
            NotifyChanged();
        }
    }

    // A check can finish the original receipt, never prepare or send a replacement.
    // Share the Save tail so a new revision cannot overtake the original lookup.
    private (SavedRunnerSyncConfirmation Confirmation, long At)? _lastUploadLookup;
    private sealed record UploadLookupRequest(SavedRunnerSyncConfirmation Confirmation,
        NativeSyncDisplay? Display, string? Notice, ToolbarSaveOutcome? Save, CancellationToken Cancellation);
    private UploadLookupRequest? _activeUploadLookup;
    private UploadLookupRequest? _queuedUploadLookup;

    private bool IsUploadLookupCurrent(UploadLookupRequest request)
        => !request.Cancellation.IsCancellationRequested
            && IsSavedRunnerSyncConfirmationCurrent(request.Confirmation)
            && ReferenceEquals(_syncDisplay, request.Display);

    internal void CheckUploadInBackground()
        => _ = QueueUploadLookup(automatic: true, _lifetime.Token);

    internal Task CheckPendingSyncAsync(CancellationToken ct = default)
        => QueueUploadLookup(automatic: false, ct);

    private Task QueueUploadLookup(bool automatic, CancellationToken ct)
    {
        var original = State;
        var confirmation = new SavedRunnerSyncConfirmation(original, CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration);
        if (_continuationRoaming is null || original.IsDirty || original.SavedRevision < 1
            || original.ContentRevision != original.SavedRevision || original.WorkspaceId is null
            || original.DisplayOwnerContext is not { IsValid: true } owner || owner.Owner.IsLocalSingleUser
            || ct.IsCancellationRequested || !IsNativePersistenceOwnerCurrent(owner)) return Task.CompletedTask;
        lock (_toolbarSaveSync)
        {
            if (Volatile.Read(ref _toolbarSaveBusy) != 0 || Volatile.Read(ref _automaticSavedRunnerSyncBusy) != 0)
                return AutomaticSavedRunnerSync;
            var request = new UploadLookupRequest(confirmation, _syncDisplay, _notice, CurrentToolbarSaveOutcome, ct);
            if (!IsUploadLookupCurrent(request)) return Task.CompletedTask;
            if (_activeUploadLookup is { } active && IsUploadLookupCurrent(active)
                || _queuedUploadLookup is { } queued && IsUploadLookupCurrent(queued))
                return AutomaticSavedRunnerSync;
            if (automatic && _lastUploadLookup is { } recent
                && IsSavedRunnerSyncConfirmationCurrent(recent.Confirmation)
                && Environment.TickCount64 - recent.At < 30_000)
                return Task.CompletedTask;

            // Keep one waiting request, replacing departed activations. Repeated
            // Home renders join it; no completion schedules its own retry.
            bool alreadyQueued = _queuedUploadLookup is not null;
            _queuedUploadLookup = request;
            if (alreadyQueued) return AutomaticSavedRunnerSync;
            Task previous = AutomaticSavedRunnerSync;
            AutomaticSavedRunnerSync = Task.Run(async () =>
            {
                await previous.ConfigureAwait(false);
                UploadLookupRequest next;
                lock (_toolbarSaveSync)
                {
                    next = _queuedUploadLookup!;
                    _queuedUploadLookup = null;
                    _activeUploadLookup = next;
                }
                try
                {
                    await RecoverUploadLookupAsync(next).ConfigureAwait(false);
                }
                finally
                {
                    lock (_toolbarSaveSync)
                    {
                        if (ReferenceEquals(_activeUploadLookup, next)) _activeUploadLookup = null;
                    }
                }
            });
            return AutomaticSavedRunnerSync;
        }
    }

    private async Task RecoverUploadLookupAsync(UploadLookupRequest request)
    {
        try
        {
            var confirmation = request.Confirmation;
            var original = confirmation.Original;
            var owner = original.DisplayOwnerContext!.Value;
            var id = original.WorkspaceId!.Value;
            var prior = request.Display;
            var priorSave = request.Save;
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(request.Cancellation, _lifetime.Token);
            lifetime.CancelAfter(TimeSpan.FromSeconds(30));
            bool Current() => !lifetime.IsCancellationRequested && IsUploadLookupCurrent(request);
            if (!Current()) return;
            lock (_toolbarSaveSync)
            {
                if (!Current()) return;
                _lastUploadLookup = (confirmation, Environment.TickCount64);
            }
            bool? pending = _continuationRoaming!.ReadPendingSync(owner, id);
            if (!Current()) return;
            if (pending != false && Interlocked.Exchange(ref _savedRunnerSyncConfirmation, null) is not null)
                NotifyChanged();
            if (pending != true) return;
            string? attention = null;
            var result = await _continuationRoaming.RecoverPendingOutboundAsync(owner, id,
                original.ContentRevision, original.SavedRevision, Current, lifetime.Token,
                message => attention = message).ConfigureAwait(false);
            if (attention is null)
                await ConfirmSavedRunnerSyncAsync(confirmation, result, Current).ConfigureAwait(false);
            if (!Current() || attention is null && !result.Success) return;
            lock (_toolbarSaveSync)
            {
                if (!Current()) return;
                if (priorSave is { RequiresReview: false } && ReferenceEquals(CurrentToolbarSaveOutcome, priorSave))
                {
                    if (attention is null) _toolbarSaveOutcomes.Remove((owner.Owner, id));
                    else _toolbarSaveOutcomes[(owner.Owner, id)] = priorSave with { Message = attention };
                }
                // A definitive refusal may already have retired the pending
                // original. Keep its warning visible even if a local UI action
                // replaced the notice while the lookup was waiting; an empty
                // journal cannot recover that warning on the next check.
                if (attention is not null) BeginSyncDisplay(original, attention, recovery: true).Terminal = true;
                else if (ReferenceEquals(_notice, request.Notice) && prior is not null
                    && ReferenceEquals(prior.Text, request.Notice) && IsSyncDisplayCurrent(prior))
                    _notice = null;
            }
            NotifyChanged();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Unknown stays pending in the journal. Never infer rejection from a timeout.
        }
    }
}
