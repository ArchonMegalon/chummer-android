using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Desktop.Runtime;
using System.Security.Cryptography;
using System.Text;
using static Chummer.Android.Platform.AndroidRuleEnvironmentTransferJournal;

namespace Chummer.Android.Native;

/// <summary>Full Core exports, durable original identities and signed remote CAS.
/// Stored owner epochs are provenance only; every call needs fresh current authority.</summary>
public sealed class AndroidWorkspaceContinuationRoamingSync(
    IOwnerContextLeaseAccessor owners,
    WorkspaceContinuationExportService exporter,
    IAndroidWorkspaceContinuationTransport transport,
    string statePath,
    Chummer.Presentation.IOwnerBoundWorkspaceRuleEnvironmentClient? ruleEnvironments = null)
    : IDesktopWorkspaceRoamingSync, IOwnerBoundPreparedDesktopWorkspaceRoamingSync
{
    private readonly object _sync = new();
    private readonly string _writeMarkers = MarkerRoot(statePath);
    private readonly AndroidRuleEnvironmentTransferJournal _journal = new(statePath);
    // One transient invocation slot, never an account history or a durable receipt.
    // Replacing the slot also fences completions from an earlier invocation.
    private sealed record RecoveryNotice(OwnerContextStamp Owner, string? Message);
    private RecoveryNotice? _recoveryNotice;
    public string? RecoveryMessage => ReadRecoveryMessage(owners.Capture());

    private string? ReadRecoveryMessage(OwnerContextStamp owner)
    {
        var notice = Volatile.Read(ref _recoveryNotice);
        if (notice is null) return null;
        if (!IsCurrent(notice.Owner))
        {
            Interlocked.CompareExchange(ref _recoveryNotice, null, notice);
            return null;
        }
        return notice.Owner == owner ? notice.Message : null;
    }
    // Display only: never an admission, readiness capability or durable receipt.
    // The invocation and full owner stamp prevent an older completion/owner ABA
    // from clearing or displaying another call's progress.
    private sealed record SyncProgress(Guid Invocation, OwnerContextStamp Owner,
        CharacterWorkspaceId WorkspaceId, CancellationToken Cancellation, string Message)
    {
        internal object? DisplayOperation { get; init; }
    }
    // Synchronous delivery keeps acknowledgement order; disposing rejects delayed
    // callbacks from a completed transport before another stage/call can display.
    private sealed class UploadProgressObserver(Action<AndroidRuleEnvironmentUploadProgress> report)
        : IProgress<AndroidRuleEnvironmentUploadProgress>, IDisposable
    {
        private readonly object _gate = new();
        private bool _stopped;
        public void Report(AndroidRuleEnvironmentUploadProgress value)
        { lock (_gate) { if (!_stopped) report(value); } }
        public void Dispose() { lock (_gate) _stopped = true; }
    }
    private SyncProgress? _progress;
    internal event EventHandler? ProgressChanged;

    internal string? GetProgressMessage(OwnerContextStamp owner, CharacterWorkspaceId workspaceId)
    {
        var progress = Volatile.Read(ref _progress);
        return progress is not null && !progress.Cancellation.IsCancellationRequested
            && progress.Owner == owner && progress.WorkspaceId == workspaceId
            && IsCurrent(owner) ? progress.Message : null;
    }

    internal string? GetDisplayProgressMessage(OwnerContextStamp owner, CharacterWorkspaceId workspaceId, object operation)
    {
        var progress = Volatile.Read(ref _progress);
        return progress is not null && ReferenceEquals(progress.DisplayOperation, operation)
            && !progress.Cancellation.IsCancellationRequested && progress.Owner == owner
            && progress.WorkspaceId == workspaceId && IsCurrent(owner) ? progress.Message : null;
    }

    private void NotifyProgressChanged()
    {
        // Presentation observers cannot turn an acknowledged operation into an
        // uncertain one or authorize another dispatch.
        if (ProgressChanged is not { } changed) return;
        foreach (EventHandler observer in changed.GetInvocationList())
            try { observer(this, EventArgs.Empty); }
            catch (Exception error) when (error is not OutOfMemoryException) { }
    }
    internal string? GetRecoveryMessage(OwnerContextStamp owner)
    {
        if (!IsCurrent(owner)) return PhoneStrings.Get("RoamingSyncOriginalAccount", "Link the original account before checking whether the last upload was saved.");
        try
        {
            bool pending = false;
            Persist(owner, () => pending = _journal.HasRoamingWrites(owner));
            return pending
                ? PhoneStrings.Get("RoamingSyncEarlierUpload", "Open the original runner with the original account. Chummer checks the earlier upload automatically.")
                : ReadRecoveryMessage(owner);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { return PhoneStrings.Get("RoamingSyncRecoveryUnreadable", "The last upload could not be checked. Keep this device's saved data and check again with the original account."); }
    }

    public Task<DesktopWorkspaceRoamingResult> SynchronizeInboundAsync(OwnerScope owner, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new DesktopWorkspaceRoamingResult(DesktopWorkspaceRoamingOutcome.Unavailable));
    }

    public Task<DesktopWorkspaceRoamingResult> SynchronizeOutboundAsync(
        OwnerScope owner, CharacterWorkspaceId workspaceId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new DesktopWorkspaceRoamingResult(DesktopWorkspaceRoamingOutcome.Unavailable, workspaceId));
    }

    // The mutable observation belongs to one Save call's execution context. The
    // runtime's serialized Task.Run queue flows that context; no global last-result
    // or message string can serve as a save receipt. Closing it fences late results
    // after the runtime's postcommit timeout, without canceling the durable save.
    private readonly AsyncLocal<SaveObservation?> _saveObservation = new();
    private readonly SemaphoreSlim _savedRunnerSync = new(1, 1);

    // An explicit user action can prepare and transfer a complete saved runner.
    // It does not extend the short post-commit Save observation or resave data.
    // Existing original-publication custody still decides whether to prepare,
    // resume an acknowledged step, or reconcile an uncertain publication.
    public Task<DesktopWorkspaceRoamingResult> SynchronizeSavedRunnerAsync(
        OwnerContextStamp owner, CharacterWorkspaceId workspaceId, long savedRevision,
        Func<bool> stillSelected, CancellationToken ct = default)
        => SynchronizeSavedRunnerCoreAsync(owner, workspaceId, savedRevision, stillSelected, ct, reopened: false);

    internal Task<DesktopWorkspaceRoamingResult> SynchronizeReopenedRunnerAsync(
        OwnerContextStamp owner, CharacterWorkspaceId workspaceId, long savedRevision,
        Func<bool> stillSelected, CancellationToken ct)
        => SynchronizeSavedRunnerCoreAsync(owner, workspaceId, savedRevision, stillSelected, ct, reopened: true);

    private async Task<DesktopWorkspaceRoamingResult> SynchronizeSavedRunnerCoreAsync(
        OwnerContextStamp owner, CharacterWorkspaceId workspaceId, long savedRevision,
        Func<bool> stillSelected, CancellationToken ct, bool reopened)
    {
        ArgumentNullException.ThrowIfNull(stillSelected);
        if (savedRevision < 1 || !stillSelected() || !IsCurrent(owner)
            || !await _savedRunnerSync.WaitAsync(0, ct).ConfigureAwait(false))
            return new(DesktopWorkspaceRoamingOutcome.Unavailable, workspaceId);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(Chummer.Presentation.WorkspaceTransferHttpRetry.TransferBudget);
            return await SynchronizeOutboundCoreAsync(owner, workspaceId, deadline.Token, recoveryOnly: false,
                stillSelected, snapshot => snapshot.ContentRevision == savedRevision && snapshot.SavedRevision == savedRevision,
                stillSelected, reopened: reopened).ConfigureAwait(false);
        }
        finally { _savedRunnerSync.Release(); }
    }

    // Eligibility survives process death in the existing common base and Core
    // checkpoint. It is not an upload receipt, nor permission to publish an
    // imported/unlinked runner. Full lineage, current grant and CAS are checked
    // again by the ordinary outbound path before any original write is created.
    internal enum ReopenWork { None, CheckOriginal, SyncNewerCheckpoint }

    internal ReopenWork ReadReopenWork(OwnerContextStamp owner, CharacterWorkspaceId id, long savedRevision)
    {
        if (savedRevision < 1 || owner.Owner.IsLocalSingleUser || !IsCurrent(owner)) return ReopenWork.None;
        try
        {
            var work = ReopenWork.None;
            Persist(owner, () =>
            {
                if (_journal.ReadRoamingWrite(owner, id) is not null)
                    work = ReopenWork.CheckOriginal;
                else if (HasNewerCheckpoint(_journal.ReadRoamingBase(owner, id), savedRevision))
                    work = ReopenWork.SyncNewerCheckpoint;
            });
            return IsCurrent(owner) ? work : ReopenWork.None;
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return ReopenWork.None; }
    }

    private static bool HasNewerCheckpoint(RoamingBase? known, long savedRevision)
        => known is not null && savedRevision > known.Local.ContentRevision && savedRevision > known.Local.SavedRevision;

    internal sealed class SaveObservation : IDisposable
    {
        private readonly AndroidWorkspaceContinuationRoamingSync _source;
        private readonly SaveObservation? _previous;
        private readonly OwnerContextStamp _owner;
        private readonly CharacterWorkspaceId _workspace;
        private readonly long _revision;
        private readonly Func<bool> _selected;
        private readonly object _gate = new();
        private bool _started, _closed, _snapshotMatches;
        private DesktopWorkspaceRoamingResult? _result;
        internal DesktopWorkspaceRoamingResult? Result { get { lock (_gate) return _result; } }
        internal bool DeferUntilSaved { get; }
        internal bool Deferred { get { lock (_gate) return DeferUntilSaved && _started; } }

        internal SaveObservation(AndroidWorkspaceContinuationRoamingSync source, OwnerContextStamp owner,
            CharacterWorkspaceId workspace, long revision, Func<bool> selected, bool deferUntilSaved)
        {
            (_source, _owner, _workspace, _revision, _selected) = (source, owner, workspace, revision, selected);
            DeferUntilSaved = deferUntilSaved;
            _previous = source._saveObservation.Value;
            source._saveObservation.Value = this;
        }
        internal bool TryStart(OwnerContextStamp owner, CharacterWorkspaceId workspace)
        {
            lock (_gate)
            {
                if (_closed || _started || owner != _owner || workspace != _workspace) return false;
                _started = true;
                return true;
            }
        }
        internal bool IsSelected()
        {
            lock (_gate) return !_closed && _selected();
        }
        internal bool AcceptSnapshot(RoamingSnapshot snapshot)
        {
            lock (_gate) return _snapshotMatches = !_closed && _selected()
                && snapshot.ContentRevision == _revision && snapshot.SavedRevision == _revision;
        }
        internal void Complete(DesktopWorkspaceRoamingResult result, CancellationToken ct)
        {
            lock (_gate)
                if (!_closed && _snapshotMatches && !ct.IsCancellationRequested && _selected()) _result = result;
        }
        public void Dispose()
        {
            lock (_gate) _closed = true;
            if (ReferenceEquals(_source._saveObservation.Value, this)) _source._saveObservation.Value = _previous;
        }
    }

    internal SaveObservation ObserveSave(OwnerContextStamp owner, CharacterWorkspaceId workspace,
        long revision, Func<bool> stillSelected, bool deferUntilSaved = false)
        => new(this, owner, workspace, revision, stillSelected, deferUntilSaved);

    internal bool? ReadPendingSync(OwnerContextStamp owner)
    {
        if (!IsCurrent(owner)) return null;
        if (owner.Owner.IsLocalSingleUser) return false;
        try
        {
            bool pending = false;
            Persist(owner, () => pending = _journal.HasRoamingWrites(owner));
            return IsCurrent(owner) ? pending : null;
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return null; }
    }

    internal bool? ReadPendingSync(OwnerContextStamp owner, CharacterWorkspaceId workspaceId)
    {
        if (!IsCurrent(owner)) return null;
        if (owner.Owner.IsLocalSingleUser) return false;
        try
        {
            bool pending = false;
            Persist(owner, () => pending = _journal.ReadRoamingWrite(owner, workspaceId) is not null);
            return IsCurrent(owner) ? pending : null;
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return null; }
    }

    public Task<DesktopWorkspaceRoamingResult> SynchronizeOutboundWithinBudgetAsync(
        OwnerContextStamp owner, CharacterWorkspaceId workspaceId, DesktopWorkspaceRoamingBudget budget)
        => SynchronizeObservedOutboundAsync(owner, workspaceId, budget.Token, budget.BeginOriginalTransfer);

    public Task<DesktopWorkspaceRoamingResult> SynchronizeOutboundAsync(
        OwnerContextStamp owner, CharacterWorkspaceId workspaceId, CancellationToken ct)
        => SynchronizeObservedOutboundAsync(owner, workspaceId, ct, null);

    private async Task<DesktopWorkspaceRoamingResult> SynchronizeObservedOutboundAsync(
        OwnerContextStamp owner, CharacterWorkspaceId workspaceId, CancellationToken ct, Action? beginOriginalTransfer)
    {
        var observation = _saveObservation.Value;
        if (observation is not null && !observation.TryStart(owner, workspaceId))
            return new(DesktopWorkspaceRoamingOutcome.Unavailable, workspaceId);
        // The native toolbar will offer this exact revision once it has joined
        // the canonical local save receipt. Do not start a short-lived export
        // here and then dispatch a second operation when its observation ends.
        if (observation?.DeferUntilSaved == true)
            return new(DesktopWorkspaceRoamingOutcome.Unavailable, workspaceId);
        var result = await SynchronizeOutboundCoreAsync(owner, workspaceId, ct, recoveryOnly: false,
            observation is null ? null : observation.IsSelected,
            observation is null ? null : observation.AcceptSnapshot, observation, beginOriginalTransfer).ConfigureAwait(false);
        observation?.Complete(result, ct);
        return result;
    }

    internal Task<DesktopWorkspaceRoamingResult> RecoverPendingOutboundAsync(
        OwnerContextStamp owner, CharacterWorkspaceId workspaceId, long contentRevision, long savedRevision,
        Func<bool> stillSelected, CancellationToken ct, Action<string>? needsAttention = null)
        => SynchronizeOutboundCoreAsync(owner, workspaceId, ct, recoveryOnly: true, stillSelected,
            snapshot => snapshot.ContentRevision == contentRevision && snapshot.SavedRevision == savedRevision, stillSelected, needsAttention: needsAttention);

    private async Task<DesktopWorkspaceRoamingResult> SynchronizeOutboundCoreAsync(
        OwnerContextStamp originalOwner, CharacterWorkspaceId workspaceId, CancellationToken ct,
        bool recoveryOnly, Func<bool>? stillSelected, Func<RoamingSnapshot, bool>? acceptSnapshot, object? displayOperation,
        Action? beginOriginalTransfer = null, bool reopened = false, Action<string>? needsAttention = null)
    {
        if (!Current()) return Result(DesktopWorkspaceRoamingOutcome.Unauthorized);
        if (originalOwner.Owner == OwnerScope.LocalSingleUser) return Result(DesktopWorkspaceRoamingOutcome.Unavailable);
        var recoveryNotice = new RecoveryNotice(originalOwner, null);
        Interlocked.Exchange(ref _recoveryNotice, recoveryNotice);
        bool preparingCompleteRunner = false;
        var progressInvocation = Guid.NewGuid();
        try
        {
            ReportProgress(PhoneStrings.Get("RoamingSyncPreparing", "Preparing the saved runner and rules for sync (1 of 4)."));
            if (recoveryOnly && _journal.ReadRoamingWrite(originalOwner, workspaceId) is null)
                return Pending(PhoneStrings.Get("RoamingSyncNoOriginalUpload", "No earlier upload could be verified for this runner. Open the runner whose upload was interrupted and check again with the original account."));
            // A crash after Core commit but before base persistence is recovered
            // by its original receipt, never by re-running review or Confirm.
            var restore = _journal.ReadRestore(originalOwner, workspaceId);
            if (restore is not null && !await RecordRecoveredAdoptionAsync(originalOwner, restore, ct).ConfigureAwait(false))
                return Pending(PhoneStrings.Get("RoamingSyncRestorePending", "Check the saved restore with the original account before syncing. Keep the runner on this device; do not repeat the restore."));
            // Opening a runner never bootstraps a publication. An unresolved
            // original takes the lookup-only path, including known-unsent prep.
            if (reopened)
            {
                recoveryOnly = _journal.ReadRoamingWrite(originalOwner, workspaceId) is not null;
                if (!recoveryOnly && _journal.ReadRoamingBase(originalOwner, workspaceId) is null)
                    return Result(DesktopWorkspaceRoamingOutcome.Unavailable);
            }
            // A known-unsent save must fail offline before an expensive retained-source
            // export can outlive its observation budget holding the local owner lease.
            // Pending original writes still reconcile first below. This is only a read;
            // the authoritative roster is read again after preparation before CAS.
            if (_journal.ReadRoamingWrite(originalOwner, workspaceId) is null)
                _ = await transport.ListContinuationsAsync(originalOwner, ct).ConfigureAwait(false);
            RequireCurrentPreparation();
            using var roaming = _journal.EnterRoaming(originalOwner, workspaceId);
            preparingCompleteRunner = true;
            using var environment = ruleEnvironments is null ? null
                : await ruleEnvironments.ExportAsync(originalOwner, workspaceId, ct).ConfigureAwait(false);
            var exported = environment is null
                ? await Task.Run(() => exporter.Export(originalOwner, workspaceId), ct).ConfigureAwait(false)
                : new CommandResult<WorkspaceContinuationExport>(true, environment.Continuation, null);
            preparingCompleteRunner = false;
            if (!exported.Success || exported.Value is null || !Current())
                return Result(Current() ? DesktopWorkspaceRoamingOutcome.Unavailable : DesktopWorkspaceRoamingOutcome.Unauthorized);
            var local = RoamingSnapshot.From(exported.Value, environment?.Transfer);
            if (!local.Valid(originalOwner.Owner.NormalizedValue, workspaceId.Value)
                || environment is not null && !environment.Transfer.MatchesBytes(environment.Bytes))
                return Pending(PhoneStrings.Get("RoamingSyncSavedRunnerUnavailable", "The complete saved runner and its rules are unavailable. Reopen the runner on this device before syncing."));
            if (acceptSnapshot is not null && !acceptSnapshot(local))
                return Pending(PhoneStrings.Get("RoamingSyncSavedRunnerChanged", "Reopen your runner to check the latest save."));
            ReportProgress(PhoneStrings.Get("RoamingSyncCheckingDevice", "Checking the saved runner on this device (2 of 4)."));
            var storage = await Task.Run(() => exporter.ObserveStorage(originalOwner, exported.Value), ct).ConfigureAwait(false);
            if (!storage.Success || storage.Value is not { } target || !Current())
                return Pending(PhoneStrings.Get("RoamingSyncStorageUnverified", "The saved runner on this device could not be verified. Keep it and reopen it before syncing."));
            ReportProgress(PhoneStrings.Get("RoamingSyncCheckingBranch", "Checking the runner's saved version (3 of 4)."));
            var known = _journal.ReadRoamingBase(originalOwner, workspaceId);
            var pending = _journal.ReadRoamingWrite(originalOwner, workspaceId);
            if (reopened)
            {
                recoveryOnly |= pending is not null;
                if (!recoveryOnly && !HasNewerCheckpoint(known, local.SavedRevision))
                    return Result(DesktopWorkspaceRoamingOutcome.Unavailable);
            }
            // An explicit check can only reconcile an existing original. Missing
            // custody is unavailable, never permission to create a replacement.
            if (recoveryOnly && pending is null)
                return Pending(PhoneStrings.Get("RoamingSyncNoOriginalUpload", "No earlier upload could be verified for this runner. Open the runner whose upload was interrupted and check again with the original account."));
            if (known is not null && !await VerifyLineageAsync(originalOwner, workspaceId, known, local, target, ct).ConfigureAwait(false))
                return Conflict(PhoneStrings.Get("RoamingSyncBranchConflict", "The saved runner no longer matches its original version. Review the online copy; your data on this device is retained."));
            ReportProgress(PhoneStrings.Get("RoamingSyncCheckingOnline", "Checking whether the last upload was saved to your account (4 of 4). Your local runner stays on this device."));
            bool recoveredWrite = false;
            if (pending is not null)
            {
                // Settle the ORIGINAL acknowledged write before looking at today's
                // remote row. Windows may already have advanced or deleted it.
                var expected = pending.Expected;
                string? incarnation = pending.LocalIncarnationId ?? expected?.LocalIncarnationId ?? expected?.AdoptionReceipt?.IncarnationId;
                string? slot = pending.LocalSlotGeneration ?? expected?.LocalSlotGeneration ?? expected?.AdoptionSlotGeneration;
                if (string.IsNullOrEmpty(incarnation) || string.IsNullOrEmpty(slot)
                    || incarnation != target.IncarnationId || slot != target.SlotGeneration
                    || local.ContentRevision < pending.Submitted.ContentRevision || local.SavedRevision < pending.Submitted.SavedRevision
                    || expected is not null && !await VerifyLineageAsync(originalOwner, workspaceId, expected, local, target, ct).ConfigureAwait(false))
                    return Conflict(PhoneStrings.Get("RoamingSyncOriginalBranchUnverified", "The earlier upload could not be matched to this runner's saved version. Keep both copies and review the original runner."));
                var acknowledged = _journal.ReadConfirmedRoamingPublication(originalOwner, workspaceId, pending);
                // Earlier receipt-bearing bases did not store the roaming
                // operation ID. Their exact predecessor-to-successor transition
                // is still proof; a revision alone or a different operation is not.
                bool persisted = known is not null && known.Remote == pending.Submitted && known.Local == pending.Submitted
                    && known.Revision == (expected?.Revision ?? 0) + 1 && known.Token != expected?.Token
                    && (known.PublicationOperationId == pending.OperationId
                        || known.PublicationOperationId is null && expected?.AdoptionReceipt is not null
                            && known == (expected with { Remote = pending.Submitted, Local = pending.Submitted,
                                Revision = known.Revision, Token = known.Token }));
                if (acknowledged is null && !persisted)
                {
                    RequireCurrentPreparation();
                    // The transport also supports resuming known-unsent preparation.
                    // This UI check is lookup-only: it must never enter that path.
                    if (recoveryOnly && !_journal.OriginalWasDispatched(originalOwner, pending.OperationId))
                {
                    string unsent = PhoneStrings.Get("RoamingSyncNotSent", "Saved on this device only. Choose Sync saved runner when connected.");
                    needsAttention?.Invoke(unsent);
                    return Pending(unsent);
                }
                    beginOriginalTransfer?.Invoke();
                    using var recoveredUploadProgress = ObserveUpload();
                    var recovered = await transport.RecoverOriginalContinuationAsync(originalOwner, workspaceId, pending.OperationId, ct, recoveredUploadProgress).ConfigureAwait(false);
                    if (!Current() || recovered.Outcome == AndroidWorkspaceContinuationWriteOutcome.Unauthorized)
                        return Result(DesktopWorkspaceRoamingOutcome.Unauthorized);
                    if (recovered.OriginalOperationId == pending.OperationId && recovered.DefinitivePublicationRefusal)
                    {
                        Persist(originalOwner, () => _journal.CompleteRoamingWrite(originalOwner, workspaceId, pending));
                        return Conflict(PhoneStrings.Get("RoamingSyncEarlierUploadRefused", "The earlier upload was not saved online. Your edits on this device are kept; review the online copy before syncing again."));
                    }
                    acknowledged = _journal.ReadConfirmedRoamingPublication(originalOwner, workspaceId, pending);
                    if (acknowledged is null)
                        return Pending(PhoneStrings.Get("RoamingSyncEarlierUploadUnresolved", "Online save unconfirmed. Keep the local copy. Don’t upload it again."));
                }
                if (persisted && acknowledged is not null
                    && (known!.Revision != acknowledged.Revision || known.Token != acknowledged.Token))
                    return Conflict(PhoneStrings.Get("RoamingSyncProofConflict", "The saved upload confirmations disagree. Keep the runner and its recovery data on this device."));
                // Recovery introduced an await. Recheck the actual local slot before
                // adopting its receipt; a concurrently replaced/edited runner keeps
                // both the original receipt and pending write for the next check.
                var afterRecovery = await Task.Run(() => exporter.ObserveStorage(originalOwner, exported.Value), ct).ConfigureAwait(false);
                if (!Current()) return Result(DesktopWorkspaceRoamingOutcome.Unauthorized);
                if (!afterRecovery.Success || afterRecovery.Value != target)
                    return Pending(PhoneStrings.Get("RoamingSyncChangedDuringCheck", "Your runner changed during the check. Keep the local copy and reopen it."));
                var reconciled = persisted ? known! with { PublicationOperationId = pending.OperationId,
                    LocalIncarnationId = target.IncarnationId, LocalSlotGeneration = target.SlotGeneration }
                    : Advance(originalOwner, expected, pending.Submitted,
                    acknowledged!.Revision, acknowledged.Token, target, pending.OperationId);
                Persist(originalOwner, () =>
                {
                    _journal.WriteRoamingBase(originalOwner, workspaceId, reconciled);
                    // An explicit check must remain available until the current
                    // online copy and local slot have also been verified.
                    if (!recoveryOnly) _journal.CompleteRoamingWrite(originalOwner, workspaceId, pending);
                });
                known = reconciled;
                recoveredWrite = true;
            }
            RequireCurrentPreparation();
            IReadOnlyList<AndroidWorkspaceContinuationItem> candidates;
            try { candidates = await transport.ListContinuationsAsync(originalOwner, ct).ConfigureAwait(false); }
            catch (Exception error) when (recoveredWrite && error is not OutOfMemoryException)
            {
                if (!Current() || error is UnauthorizedAccessException) return Result(DesktopWorkspaceRoamingOutcome.Unauthorized);
                return Pending(PhoneStrings.Get("RoamingSyncCurrentOnlineUnavailable", "The earlier upload was saved online, but the current online copy could not be checked. Your local edits are kept; check again when connected."));
            }
            if (!Current()) return Result(DesktopWorkspaceRoamingOutcome.Unauthorized);
            var matches = candidates.Where(item => item.Character.WorkspaceId == workspaceId.Value).Take(2).ToArray();
            if (matches.Length > 1) return Conflict(PhoneStrings.Get("RoamingSyncDuplicateOnline", "More than one online copy has this runner's identity. Review the copies in your account before syncing."));
            var remote = matches.SingleOrDefault();
            var remoteIdentity = Identity(remote);
            if (remote is not null && (remoteIdentity is null || !remoteIdentity.Valid(originalOwner.Owner.NormalizedValue, workspaceId.Value)
                || remote.RemoteRevision is not > 0 || string.IsNullOrEmpty(remote.ServerToken)))
                return Conflict(PhoneStrings.Get("RoamingSyncOnlineIdentityMissing", "The online copy could not be fully identified for sync. Refresh and review it before syncing."));

            // Check revision/token BEFORE the identical-content fast path: a
            // deleted/recreated row is not the original CAS base, even if equal.
            if (known is not null && (remoteIdentity != known.Remote || remote?.RemoteRevision != known.Revision
                || remote?.ServerToken != known.Token))
                return Conflict(PhoneStrings.Get("RoamingSyncOnlineChanged", "The online runner changed or was deleted and replaced. Keep your local runner and review the online copy before syncing."));
            if (recoveredWrite)
            {
                var latest = await Task.Run(() => exporter.ObserveStorage(originalOwner, exported.Value), ct).ConfigureAwait(false);
                if (!Current()) return Result(DesktopWorkspaceRoamingOutcome.Unauthorized);
                if (local != known!.Local || !latest.Success || latest.Value != target)
                {
                    // The original receipt, online CAS and unchanged local slot
                    // have all been joined. Retire only that proven original on
                    // any successful check, including the explicit recovery
                    // action. Newer durable edits remain eligible against its
                    // base. This invocation still performs no new publication.
                    if (latest.Success && latest.Value == target)
                        Persist(originalOwner, () => _journal.CompleteRoamingWrite(originalOwner, workspaceId, pending!));
                    string message = PhoneStrings.Get("RoamingSyncNewerEditsLocal", "The earlier upload was saved online. Your newer edits are still only on this device. Choose Sync saved runner when connected to sync them.");
                    needsAttention?.Invoke(message);
                    return Pending(message) with { SourceRecoveryMessage = message };
                }
                if (recoveryOnly)
                {
                    RequireCurrentPreparation();
                    Persist(originalOwner, () => _journal.CompleteRoamingWrite(originalOwner, workspaceId, pending!));
                }
                return new(DesktopWorkspaceRoamingOutcome.AlreadyCurrent, workspaceId, known.Revision, known.Token);
            }
            if (recoveryOnly)
                return Pending(PhoneStrings.Get("RoamingSyncOriginalUnverified", "It is not yet confirmed whether the last upload was saved online. Keep the local runner and check again with the original account."));
            var beforeWrite = await Task.Run(() => exporter.ObserveStorage(originalOwner, exported.Value), ct).ConfigureAwait(false);
            if (!beforeWrite.Success || beforeWrite.Value != target || !Current())
                return Conflict(PhoneStrings.Get("RoamingSyncLocalChanged", "Your runner changed during sync. Keep the local copy and reopen it."));
            if (remote is not null)
            {
                await Task.Run(() => MarkRemoteSeen(originalOwner, workspaceId, requireNew: false), ct).ConfigureAwait(false);
                RequireCurrentPreparation();
                if (remoteIdentity == local)
                {
                    RecordMatchingCopy(originalOwner, workspaceId, known, local,
                        remote.RemoteRevision!.Value, remote.ServerToken!, target);
                    return new(DesktopWorkspaceRoamingOutcome.AlreadyCurrent, workspaceId, remote.RemoteRevision, remote.ServerToken);
                }
                // Retain the old explicit continuation -> retained-environment
                // upgrade only for an exactly equal complete continuation.
                if (known is null && remote.RuleEnvironment is null && environment is not null
                    && remoteIdentity?.Digest == local.Digest)
                    known = new(remoteIdentity, remote.RemoteRevision!.Value, remote.ServerToken!, local,
                        originalOwner.AuthorityInstanceId, originalOwner.TransitionRevision)
                    { LocalIncarnationId = target.IncarnationId, LocalSlotGeneration = target.SlotGeneration };
                if (known is null) return Conflict(PhoneStrings.Get("RoamingSyncNoConfirmedBase", "The online and local runners differ, and their shared saved version could not be verified. Review the online runner before syncing."));
            }
            else if (!await Task.Run(() => MarkRemoteSeen(originalOwner, workspaceId, requireNew: true), ct).ConfigureAwait(false))
                return Conflict(PhoneStrings.Get("RoamingSyncMissingOnline", "This runner was previously saved online, but that copy is missing. Review its account history before syncing; it will not be recreated automatically."));
            if (!Current()) return Result(DesktopWorkspaceRoamingOutcome.Unauthorized);
            RoamingWrite original = null!;
            Persist(originalOwner, () => original = _journal.BeginRoamingWrite(originalOwner, workspaceId, local, known, target,
                exported.Value, environment is null ? ReadOnlyMemory<byte>.Empty : environment.Bytes));
            ct.ThrowIfCancellationRequested();
            if (!Current()) return Result(DesktopWorkspaceRoamingOutcome.Unauthorized);
            beginOriginalTransfer?.Invoke();
            ReportProgress(PhoneStrings.Get("RoamingSyncTransferringWithWait",
                "Syncing runner and original rules. If the Hub is busy, sync waits and continues automatically. Your local runner is saved."));
            using var uploadProgress = ObserveUpload();
            var written = await transport.PublishOriginalContinuationAsync(originalOwner, original.OperationId, exported.Value,
                environment?.Transfer, environment is null ? ReadOnlyMemory<byte>.Empty : environment.Bytes,
                known?.Revision ?? 0, known?.Token, ct, uploadProgress).ConfigureAwait(false);
            // Any stale/uncertain response retains ORIGINAL custody. Fresh
            // authorization resumes explicit preparation or reconciles a dispatched
            // original by lookup; it never republishes an uncertain operation.
            if (!Current()) return Result(DesktopWorkspaceRoamingOutcome.Unauthorized);
            if (written.UnknownRemoteOutcome)
                return Pending(PhoneStrings.Get("RoamingSyncUploadInterrupted", "Saved on this device. Chummer will check the upload when you reopen the runner."));
            var confirmed = _journal.ReadConfirmedRoamingPublication(originalOwner, workspaceId, original);
            if (written.OriginalOperationId == original.OperationId
                && written.Outcome is AndroidWorkspaceContinuationWriteOutcome.Applied or AndroidWorkspaceContinuationWriteOutcome.AlreadyCurrent
                && confirmed is not null && written.RemoteRevision == confirmed.Revision && written.ServerToken == confirmed.Token)
            {
                // Publication can outlive a local edit or slot replacement without
                // the displayed selection changing. Keep the original receipt in
                // custody until the actual local snapshot is checked again.
                var afterWrite = await Task.Run(() => exporter.ObserveStorage(originalOwner, exported.Value), ct).ConfigureAwait(false);
                if (!Current()) return Result(DesktopWorkspaceRoamingOutcome.Unauthorized);
                if (!afterWrite.Success || afterWrite.Value != target)
                    return Pending(PhoneStrings.Get("RoamingSyncChangedDuringCheck", "Your runner changed during the check. Keep the local copy and reopen it."));
                Persist(originalOwner, () =>
                {
                    _journal.WriteRoamingBase(originalOwner, workspaceId, Advance(originalOwner, known, local, confirmed.Revision, confirmed.Token, target, original.OperationId));
                    _journal.CompleteRoamingWrite(originalOwner, workspaceId, original);
                });
                return new(written.Outcome == AndroidWorkspaceContinuationWriteOutcome.Applied
                    ? DesktopWorkspaceRoamingOutcome.Applied : DesktopWorkspaceRoamingOutcome.AlreadyCurrent,
                    workspaceId, written.RemoteRevision, written.ServerToken);
            }
            if (written.OriginalOperationId == original.OperationId && written.DefinitivePublicationRefusal)
            {
                Persist(originalOwner, () => _journal.CompleteRoamingWrite(originalOwner, workspaceId, original));
                return Conflict(PhoneStrings.Get("RoamingSyncChangedBeforeUpload", "The online runner changed before the upload. Your edits are saved on this device; review the online copy before syncing again."));
            }
            return Pending(PhoneStrings.Get("RoamingSyncUploadUnconfirmed", "It is not confirmed whether the last upload was saved online. Keep the local runner and check again with the original account."));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            string message = preparingCompleteRunner && (ex is InvalidDataException or System.Text.Json.JsonException)
                ? PhoneStrings.Get("RoamingSyncCompleteRunnerUnsupported",
                    "The complete saved runner and original rules could not be prepared within the supported sync limits. Keep this copy and review its contents and rule sources in Windows before retrying.")
                : ReadPendingSync(originalOwner, workspaceId) == false
                ? PhoneStrings.SavedRunnerOnlineUnconfirmed(false)
                : PhoneStrings.Get("RoamingSyncCheckUnavailable", "Online save unconfirmed. Keep your local copy. Don’t repeat the restore or upload.");
            ReportRecovery(message);
            return Current() ? new(DesktopWorkspaceRoamingOutcome.Unavailable, workspaceId) { SourceRecoveryMessage = message }
                : Result(DesktopWorkspaceRoamingOutcome.Unauthorized);
        }
        finally
        {
            var progress = Volatile.Read(ref _progress);
            if (progress?.Invocation == progressInvocation
                && ReferenceEquals(Interlocked.CompareExchange(ref _progress, null, progress), progress))
                NotifyProgressChanged();
        }
        UploadProgressObserver ObserveUpload() => new(value =>
        {
            var previous = Volatile.Read(ref _progress);
            if (previous?.Invocation != progressInvocation || ct.IsCancellationRequested || !Current()) return;
            if (value.CompletedChunks < 0 || value.TotalChunks < value.CompletedChunks) return;
            string message;
            if (value.Phase == AndroidRuleEnvironmentUploadPhase.Uploading && value.TotalChunks > 0)
                message = PhoneStrings.Format("RoamingSyncUploadingRules",
                    "Uploading original rules · {0:N0} of {1:N0} parts saved. You can leave this screen.",
                    value.CompletedChunks, value.TotalChunks);
            else if (value.Phase == AndroidRuleEnvironmentUploadPhase.PublishingRunner)
                message = PhoneStrings.Get("RoamingSyncPublishingRunner",
                    "Publishing runner to your account. Your local runner is saved. You can leave this screen.");
            else return;
            if (ReferenceEquals(Interlocked.CompareExchange(ref _progress, previous with { Message = message }, previous), previous))
                NotifyProgressChanged();
        });
        void ReportProgress(string message)
        {
            RequireCurrentPreparation();
            if (needsAttention is not null) return; // A background receipt check has no upload progress.
            Volatile.Write(ref _progress, new(progressInvocation, originalOwner, workspaceId, ct, message)
                { DisplayOperation = displayOperation });
            NotifyProgressChanged();
            // Observers and completed local work are not authority. Recheck
            // cancellation/owner before starting the next expensive stage.
            RequireCurrentPreparation();
        }
        bool Current() => IsCurrent(originalOwner) && (stillSelected?.Invoke() ?? true);
        void RequireCurrentPreparation()
        {
            ct.ThrowIfCancellationRequested();
            if (!Current()) throw new UnauthorizedAccessException("The original sync owner changed.");
        }
        DesktopWorkspaceRoamingResult Result(DesktopWorkspaceRoamingOutcome outcome) => new(outcome, workspaceId);
        void ReportRecovery(string message)
        {
            if (IsCurrent(originalOwner))
                Interlocked.CompareExchange(ref _recoveryNotice, recoveryNotice with { Message = message }, recoveryNotice);
        }
        DesktopWorkspaceRoamingResult Pending(string message) { ReportRecovery(message); return Result(DesktopWorkspaceRoamingOutcome.Unavailable); }
        DesktopWorkspaceRoamingResult Conflict(string message)
        {
            needsAttention?.Invoke(message);
            ReportRecovery(message);
            return Result(DesktopWorkspaceRoamingOutcome.Conflict);
        }
    }

    // Compatibility path for exact-copy/no-op observations. Real private restores
    // use the receipt-bearing path below, including recovery after offline edits.
    public async Task<bool> RecordAdoptedRemoteAsync(OwnerContextStamp owner,
        AndroidWorkspaceContinuationItem selected, CancellationToken ct = default)
    {
        if (!IsCurrent(owner) || owner.Owner == OwnerScope.LocalSingleUser || selected.RemoteRevision is not > 0
            || string.IsNullOrEmpty(selected.ServerToken) || string.IsNullOrWhiteSpace(selected.Character.WorkspaceId)) return false;
        var id = new CharacterWorkspaceId(selected.Character.WorkspaceId);
        try
        {
            using var roaming = _journal.EnterRoaming(owner, id);
            if (_journal.ReadRoamingWrite(owner, id) is not null || _journal.ReadRestore(owner, id) is not null) return false;
            using var environment = selected.RuleEnvironment is null || ruleEnvironments is null ? null
                : await ruleEnvironments.ExportAsync(owner, id, ct).ConfigureAwait(false);
            if (selected.RuleEnvironment is not null && (environment is null || selected.RuleEnvironment != environment.Transfer
                || !environment.Transfer.MatchesBytes(environment.Bytes))) return false;
            var value = environment is null ? await Task.Run(() => exporter.Export(owner, id), ct).ConfigureAwait(false)
                : new CommandResult<WorkspaceContinuationExport>(true, environment.Continuation, null);
            if (!value.Success || value.Value is null) return false;
            var local = RoamingSnapshot.From(value.Value, environment?.Transfer);
            if (Identity(selected) != local || !local.Valid(owner.Owner.NormalizedValue, id.Value) || !IsCurrent(owner)) return false;
            var storage = await Task.Run(() => exporter.ObserveStorage(owner, value.Value), ct).ConfigureAwait(false);
            if (!storage.Success || storage.Value is not { } target || !IsCurrent(owner)) return false;
            var previous = _journal.ReadRoamingBase(owner, id);
            if (previous is not null && !await VerifyLineageAsync(owner, id, previous, local, target, ct).ConfigureAwait(false)) return false;
            await Task.Run(() => MarkRemoteSeen(owner, id, requireNew: false), ct).ConfigureAwait(false);
            RecordMatchingCopy(owner, id, previous, local, selected.RemoteRevision.Value, selected.ServerToken, target);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
    }

    internal async Task<bool> RecordRecoveredAdoptionAsync(OwnerContextStamp owner, PendingRestore pending, CancellationToken ct)
    {
        if (!IsCurrent(owner) || pending.Owner != owner.Owner.NormalizedValue || pending.Roaming is not { } original
            || ruleEnvironments is null || original.Local.Environment is not { } proposed
            || !original.Valid(owner.Owner.NormalizedValue, pending.Workspace)) return false;
        var id = new CharacterWorkspaceId(pending.Workspace);
        try
        {
            using var roaming = _journal.EnterRoaming(owner, id);
            if (_journal.ReadRoamingWrite(owner, id) is not null || _journal.ReadRestore(owner, id) != pending) return false;
            var recovered = await ruleEnvironments.RecoverAsync(owner, id, pending.OperationId, pending.AdmissionDigest, ct).ConfigureAwait(false);
            if (!Recovered(recovered, pending.OperationId, pending.AdmissionDigest, pending.Decision)
                || recovered.Receipt is not { } receipt || receipt.SnapshotDigest != original.Local.Digest
                || receipt.SourceDigest != proposed.Binding.ClosureDigest || receipt.SourceDigest != pending.ClosureDigest
                || receipt.ContentRevision != original.Local.ContentRevision || receipt.SavedRevision != original.Local.SavedRevision) return false;
            using var actual = await ruleEnvironments.ExportAsync(owner, id, ct).ConfigureAwait(false);
            var local = RoamingSnapshot.From(actual.Continuation, actual.Transfer);
            if (!actual.Transfer.MatchesBytes(actual.Bytes) || !TargetMatches(recovered, owner, id, local)
                || !IsCurrent(owner)) return false;
            var admitted = original with { AdoptionReceipt = receipt, AdoptionTransfer = proposed,
                AdoptionSlotGeneration = recovered.Target!.SlotGeneration, Decision = pending.Decision,
                LocalIncarnationId = recovered.Target.IncarnationId, LocalSlotGeneration = recovered.Target.SlotGeneration };
            await Task.Run(() => MarkRemoteSeen(owner, id, requireNew: false), ct).ConfigureAwait(false);
            Persist(owner, () =>
            {
                _journal.WriteRoamingBase(owner, id, admitted);
                // Base durability precedes retirement. A crash between these is
                // idempotent receipt lookup, not a new adoption or publication.
                _journal.CompleteRestore(owner, id, pending.OperationId, pending.AdmissionDigest);
            });
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
    }

    private async Task<bool> VerifyLineageAsync(OwnerContextStamp owner, CharacterWorkspaceId id, RoamingBase known,
        RoamingSnapshot local, WorkspaceContinuationRestoreTarget target, CancellationToken ct)
    {
        if (!known.Valid(owner.Owner.NormalizedValue, id.Value) || local.ContentRevision < known.Local.ContentRevision
            || local.SavedRevision < known.Local.SavedRevision) return false;
        string? incarnation = known.LocalIncarnationId ?? known.AdoptionReceipt?.IncarnationId;
        string? slot = known.LocalSlotGeneration ?? known.AdoptionSlotGeneration;
        if (string.IsNullOrEmpty(incarnation) || string.IsNullOrEmpty(slot) || target.SlotGeneration != slot) return false;
        if (target.IncarnationId != incarnation)
        {
            // First local capture retains rules without changing the saved runner.
            // Core still rotates the incarnation to protect earlier receipts.
            // Only a proven transition from the exact acknowledged plain base
            // can advance. Never rebind an adoption or an uncertain write here.
            if (known.AdoptionReceipt is not null || known.Remote != known.Local
                || known.Local.Environment is not null || local.Environment is null) return false;
            var predecessor = new WorkspaceContinuationRestoreTarget(owner.Owner.NormalizedValue, id, true,
                incarnation, known.Local.ContentRevision, known.Local.SavedRevision, known.Local.Digest, slot);
            return await Task.Run(() => exporter.IsLocalCaptureSuccessor(owner, predecessor, target), ct)
                .ConfigureAwait(false) && IsCurrent(owner);
        }
        if (known.AdoptionReceipt is not { } receipt) return IsCurrent(owner);
        if (ruleEnvironments is null || local.Environment is null) return false;
        var result = await ruleEnvironments.RecoverAsync(owner, id, receipt.OperationId, receipt.AdmissionDigest, ct).ConfigureAwait(false);
        return Recovered(result, receipt.OperationId, receipt.AdmissionDigest, known.Decision)
            && result.Receipt == receipt && result.Target?.SlotGeneration == known.AdoptionSlotGeneration
            && TargetMatches(result, owner, id, local) && IsCurrent(owner);
    }
    private static bool Recovered(WorkspaceContinuationRestoreResult value, Guid operation, string admission, string? decision)
        => value.Outcome == WorkspaceContinuationRestoreOutcome.Recovered && value.Receipt?.OperationId == operation
            && value.Receipt.AdmissionDigest == admission
            && (decision is null ? value.RuleUpdate is null : value.RuleUpdate is { State: WorkspaceRuleUpdateState.CommittedUpdate } progress
                && progress.OperationId == operation && progress.AdmissionDigest == admission && progress.Decision == decision);
    private static bool TargetMatches(WorkspaceContinuationRestoreResult result, OwnerContextStamp owner,
        CharacterWorkspaceId id, RoamingSnapshot local)
        => result.Target is { Exists: true } target && target.OwnerId == owner.Owner.NormalizedValue && target.WorkspaceId == id
            && target.IncarnationId == result.Receipt?.IncarnationId && !string.IsNullOrEmpty(target.SlotGeneration)
            && target.SnapshotDigest == local.Digest && target.ContentRevision == local.ContentRevision && target.SavedRevision == local.SavedRevision;
    private static RoamingSnapshot? Identity(AndroidWorkspaceContinuationItem? item)
        => item?.RuleEnvironment is { } environment ? RoamingSnapshot.From(environment)
            : item?.Continuation is { } continuation ? RoamingSnapshot.From(continuation, null) : null;
    private void RecordMatchingCopy(OwnerContextStamp owner, CharacterWorkspaceId id, RoamingBase? previous,
        RoamingSnapshot local, long revision, string token, WorkspaceContinuationRestoreTarget target)
    {
        Persist(owner, () =>
        {
            // An unchanged observation must leave the original publication ID intact.
            // A different server version or local slot cannot inherit that ID.
            if (previous is not null && previous.Remote == local && previous.Local == local
                && previous.Revision == revision && previous.Token == token
                && previous.LocalIncarnationId == target.IncarnationId && previous.LocalSlotGeneration == target.SlotGeneration)
                return;
            _journal.WriteRoamingBase(owner, id, Advance(owner, previous, local, revision, token, target));
        });
    }

    private static RoamingBase Advance(OwnerContextStamp owner, RoamingBase? previous, RoamingSnapshot local,
        long revision, string token, WorkspaceContinuationRestoreTarget target, Guid? publicationOperationId = null)
        => (previous is null ? new RoamingBase(local, revision, token, local, owner.AuthorityInstanceId, owner.TransitionRevision)
            : previous with { Remote = local, Revision = revision, Token = token, Local = local }) with
        {
            LocalIncarnationId = target.IncarnationId, LocalSlotGeneration = target.SlotGeneration,
            PublicationOperationId = publicationOperationId
        };
    private bool IsCurrent(OwnerContextStamp original) => original.IsValid && owners.Capture() == original;
    private void Persist(OwnerContextStamp owner, Action action)
    {
        if (!owners.TryAcquire(owner, out var lease)) throw new InvalidOperationException("The original owner is unavailable.");
        using (lease) action();
    }
    private static string MarkerRoot(string stateDirectory)
    {
        if (string.IsNullOrWhiteSpace(stateDirectory) || !Path.IsPathFullyQualified(stateDirectory))
            throw new ArgumentException("Continuation roaming requires an absolute private state directory.", nameof(stateDirectory));
        return Path.Combine(Path.GetFullPath(stateDirectory), "continuation-remote-seen-v1");
    }

    private bool MarkRemoteSeen(OwnerContextStamp owner, CharacterWorkspaceId workspace, bool requireNew)
    {
        if (!owners.TryAcquire(owner, out var lease))
            throw new InvalidOperationException("The original workspace owner is unavailable.");
        using var admittedOwner = lease;
        lock (_sync)
        {
            string parent = Path.GetDirectoryName(_writeMarkers)!;
            if ((File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Private state directory cannot be a link.");
            Directory.CreateDirectory(_writeMarkers);
            if ((File.GetAttributes(_writeMarkers) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Continuation markers cannot be linked.");
            string key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
                "chummer.android.remote-seen/v1\0" + owner.Owner.NormalizedValue + "\0" + workspace.Value)));
            string path = Path.Combine(_writeMarkers, key + ".seen");
            if (File.Exists(path))
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Continuation marker cannot be linked.");
                return !requireNew;
            }
            if (Directory.EnumerateFileSystemEntries(_writeMarkers).Take(513).Count() >= 512)
                throw new IOException("Continuation marker capacity reached; existing markers are retained.");
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                128, FileOptions.WriteThrough))
            {
                stream.Write("chummer.android.remote-seen/v1"u8);
                stream.Flush(flushToDisk: true);
            }
            AndroidPrivateFileDurability.SyncDirectory(_writeMarkers);
            AndroidPrivateFileDurability.SyncDirectory(parent);
            return true;
        }
    }
}
