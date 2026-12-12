using Chummer.Application.Owners;
using Chummer.Desktop.Runtime;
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
    internal Task AutomaticSavedRunnerSync { get; private set; } = Task.CompletedTask;
    private int _automaticSavedRunnerSyncBusy;

    private void StartReopenedSavedRunnerSync(CancellationToken ct)
    {
        var opened = State;
        if (ct.IsCancellationRequested || opened.IsDirty || opened.Error is not null
            || opened.DisplayOwnerContext is not { IsValid: true } owner || opened.WorkspaceId is not { } id
            || opened.ContentRevision != opened.SavedRevision || !IsNativePersistenceOwnerCurrent(owner)
            || _continuationRoaming?.HasReopenedSyncWork(owner, id, opened.SavedRevision) != true) return;
        var display = BeginSyncDisplay(opened, PhoneStrings.SavedRunnerOnlineUnconfirmed(
            _continuationRoaming.ReadPendingSync(owner, id)), recovery: true);
        StartAutomaticSavedRunnerSync(display, new(owner, id, opened.SavedRevision,
            ToolbarSaveStatus.Checked, display.Text, false), ct, reopened: true);
    }

    private void StartAutomaticSavedRunnerSync(NativeSyncDisplay display, ToolbarSaveOutcome saved, CancellationToken ct,
        bool reopened = false)
    {
        if (_continuationRoaming is null || saved.Owner.Owner.IsLocalSingleUser || ct.IsCancellationRequested
            || !IsSyncDisplayCurrent(display)) return;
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
                    Interlocked.Decrement(ref _automaticSavedRunnerSyncBusy);
                    try { NotifyChanged(); }
                    catch (Exception error) when (error is not OutOfMemoryException) { }
                }
            });
        }
    }

    private NativeSyncDisplay BeginSyncDisplay(CharacterOverviewState original, string text, bool recovery = false)
    {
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
        if (_syncDisplay is { } display && !IsSyncDisplayCurrent(display)) display.Retire();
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
            var result = await _continuationRoaming.SynchronizeSavedRunnerAsync(owner, id,
                original.SavedRevision, current, lifetime.Token);
            if (current()) SetSyncDisplayNotice(display, result.SourceRecoveryMessage ?? SaveSyncMessage(owner, result));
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

    public async Task CheckPendingSyncAsync(CancellationToken ct = default)
    {
        var original = State;
        var display = BeginSyncDisplay(original,
            PhoneStrings.Get("CheckingPendingSync", "Checking whether the last upload was saved…"), recovery: true);
        // This exact delegate also identifies progress; another operation for the
        // same runner cannot borrow this check's display.
        Func<bool> current = () => !ct.IsCancellationRequested && IsSyncDisplayCurrent(display);
        display.ProgressIdentity = current;
        bool admitted = false;
        NotifyChanged();
        try
        {
            await _workspaceActivationGate.WaitAsync(ct);
            admitted = true;
            if (!current()) return;
            if (display.Authority is not { IsValid: true } owner || owner.Owner.IsLocalSingleUser
                || original.WorkspaceId is not { } id || _continuationRoaming is null)
            {
                SetSyncDisplayNotice(display, PhoneStrings.Get("PendingSyncOpenRunner",
                    "Link the original account and open the runner whose sync is pending, then check again."));
                return;
            }
            var result = await _continuationRoaming.RecoverPendingOutboundAsync(owner, id,
                original.ContentRevision, original.SavedRevision, current, ct);
            if (!current()) return;
            SetSyncDisplayNotice(display, result.SourceRecoveryMessage ?? (result.Outcome switch
            {
                DesktopWorkspaceRoamingOutcome.Applied or DesktopWorkspaceRoamingOutcome.AlreadyCurrent
                    => PhoneStrings.Get("PendingSyncVerified", "The last upload was saved online. This runner is synced to your account."),
                DesktopWorkspaceRoamingOutcome.Conflict
                    => PhoneStrings.Get("PendingSyncConflict", "The online copy conflicts with this runner. Keep both copies and review the online runner before syncing again."),
                _ => PhoneStrings.Get("PendingSyncUnavailable", "Online saving is not confirmed for this runner. Keep your local data. When connected, open this runner with the original account and check again whether the last upload was saved. Newer edits may still need Save.")
            }));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (current()) SetSyncDisplayNotice(display, PhoneStrings.Get("PendingSyncUnavailable",
                "Online saving is not confirmed for this runner. Keep your local data. When connected, open this runner with the original account and check again whether the last upload was saved. Newer edits may still need Save."));
        }
        finally
        {
            if (admitted) _workspaceActivationGate.Release();
            FinishSyncDisplay(display);
            NotifyChanged();
        }
    }
}
