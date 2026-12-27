using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private enum ToolbarSaveStatus { Saving, Refused, Uncertain, Saved, Review, Checked }

    // Transient UI feedback, not a persistence capability. Keep unresolved fences
    // per runner/account across navigation and A -> B -> A owner transitions.
    // A later check must acquire its own current owner authority; it never reuses
    // this stamp for a write or attributes an observed checkpoint to an old click.
    private sealed record ToolbarSaveOutcome(OwnerContextStamp Owner, CharacterWorkspaceId WorkspaceId,
        long Revision, ToolbarSaveStatus Status, string Message, bool RequiresReview);

    private readonly object _toolbarSaveSync = new();
    private readonly Dictionary<(OwnerScope, CharacterWorkspaceId), ToolbarSaveOutcome> _toolbarSaveOutcomes = new();
    private readonly Dictionary<(OwnerScope, CharacterWorkspaceId, long), NativeSyncDisplay> _toolbarSaveConfirmations = new();
    private int _toolbarSaveBusy;

    private static string UnverifiedToolbarSaveMessage => PhoneStrings.Get("ToolbarSaveUnverified",
        "The save couldn't be verified. Keep this runner open and keep any unsaved changes. Check local save before saving again.");

    private static string RefusedToolbarSaveMessage => PhoneStrings.Get("ToolbarSaveRefused",
        "Save was refused. Keep any unsaved changes. Check local save and review the current runner before trying again.");

    private ToolbarSaveOutcome? CurrentToolbarSaveOutcome
    {
        get
        {
            CharacterOverviewState current = State;
            if (current.DisplayOwnerContext is not { } owner || current.WorkspaceId is not { } id
                || !IsNativePersistenceOwnerCurrent(owner)) return null;
            lock (_toolbarSaveSync)
            {
                if (!_toolbarSaveOutcomes.TryGetValue((owner.Owner, id), out var outcome)) return null;
                if (outcome.Owner != owner || outcome.Revision != current.ContentRevision)
                    return outcome.RequiresReview
                        ? outcome.Status is ToolbarSaveStatus.Saved or ToolbarSaveStatus.Review
                            ? outcome with { Status = ToolbarSaveStatus.Review, Message = PhoneStrings.Get("ToolbarEarlierSaveReview",
                                "A local save was confirmed for the earlier runner view. Check local save for the current view and keep any newer unsaved changes.") }
                            : outcome with { Status = ToolbarSaveStatus.Uncertain, Message = UnverifiedToolbarSaveMessage }
                        : null;
                return outcome;
            }
        }
    }

    public bool CanSaveToolbarRunner => !IsBusy && Volatile.Read(ref _toolbarSaveBusy) == 0
        && State.Profile is not null && !HasPendingToolbarSaveConfirmation(State)
        && CurrentToolbarSaveOutcome?.RequiresReview != true;

    private bool HasPendingToolbarSaveConfirmation(CharacterOverviewState view)
    {
        if (view.DisplayOwnerContext is not { } owner || view.WorkspaceId is not { } id) return false;
        lock (_toolbarSaveSync)
            return _toolbarSaveConfirmations.ContainsKey((owner.Owner, id, view.ContentRevision));
    }

    public bool CanCheckToolbarSave => !IsBusy && Volatile.Read(ref _toolbarSaveBusy) == 0
        && CurrentToolbarSaveOutcome is { Status: not ToolbarSaveStatus.Saving }
        && _client is IOwnerBoundWorkspacePersistenceClient
        && _presenter is IOwnerBoundWorkspacePersistencePresenter;

    public string? ToolbarSaveText => CurrentToolbarSaveOutcome?.Status switch
    {
        ToolbarSaveStatus.Saving => PhoneStrings.Get("SavingRunnerSync", "Saving runner…"),
        ToolbarSaveStatus.Uncertain => PhoneStrings.Get("ToolbarSaveNotVerified", "Save unverified"),
        ToolbarSaveStatus.Saved => PhoneStrings.Get("ToolbarSavedLocally", "Saved locally"),
        ToolbarSaveStatus.Review => PhoneStrings.Get("ToolbarSaveReview", "Review save"),
        ToolbarSaveStatus.Refused => PhoneStrings.Get("ToolbarSaveStopped", "Save stopped"),
        _ => null
    };

    public string? ToolbarSaveMessage => CurrentToolbarSaveOutcome?.Message;

    public bool HasToolbarSaveIssue => CurrentToolbarSaveOutcome is { } outcome
        && (outcome.RequiresReview || outcome.Status == ToolbarSaveStatus.Refused);

    private static string SavedToolbarRefreshFailedMessage => PhoneStrings.Get("ToolbarSavedRefreshFailed",
        "Saved on this device. The runner view could not be refreshed. Keep any unsaved changes and check local save to refresh it. Online saving is not confirmed by this check.");

    private void SetToolbarSaveOutcome(ToolbarSaveOutcome outcome)
    {
        lock (_toolbarSaveSync) _toolbarSaveOutcomes[(outcome.Owner.Owner, outcome.WorkspaceId)] = outcome;
    }

    internal void RefuseToolbarSaveBeforeDispatch(CharacterOverviewState original)
    {
        if (original.DisplayOwnerContext is not { IsValid: true } owner || original.WorkspaceId is not { } id
            || !IsNativePersistenceViewCurrent(original, original.ContentRevision)) return;
        lock (_toolbarSaveSync)
        {
            if (_toolbarSaveOutcomes.TryGetValue((owner.Owner, id), out var retained) && retained.RequiresReview) return;
            _toolbarSaveOutcomes[(owner.Owner, id)] = new(owner, id, original.ContentRevision, ToolbarSaveStatus.Refused,
                PhoneStrings.Get("ToolbarSaveNotStarted", "Save did not start because the runner view changed. Keep any unsaved changes and check local save."), false);
        }
        NotifyChanged();
    }

    internal void ReportToolbarSaveRefreshFailure(CharacterOverviewState original)
    {
        if (!IsNativePersistenceViewCurrent(original, original.ContentRevision)) return;
        if (CurrentToolbarSaveOutcome is { Status: ToolbarSaveStatus.Saved } saved)
        {
            SetToolbarSaveOutcome(saved with { RequiresReview = true, Message = SavedToolbarRefreshFailedMessage });
            NotifyChanged();
        }
    }

    private async Task SaveToolbarRunnerAsync(CancellationToken ct)
    {
        if (!CanSaveToolbarRunner || Interlocked.CompareExchange(ref _toolbarSaveBusy, 1, 0) != 0) return;
        CharacterOverviewState original = State;
        ToolbarSaveOutcome? outcome = null;
        NativeSyncDisplay? display = null;
        try
        {
            if (original.DisplayOwnerContext is not { IsValid: true } owner || original.WorkspaceId is not { } id
                || original.ContentRevision <= 0 || !IsNativePersistenceOwnerCurrent(owner)
                || _presenter is not IOwnerBoundWorkspacePersistencePresenter bound)
            {
                RefuseToolbarSaveBeforeDispatch(original);
                return;
            }
            if (HasPendingToolbarSaveConfirmation(original)) return;
            lock (_toolbarSaveSync)
            {
                // Selection may have changed since toolbar availability was read.
                // Never overwrite that runner's unresolved fence with a new write.
                if (_toolbarSaveOutcomes.TryGetValue((owner.Owner, id), out var retained) && retained.RequiresReview) return;
                outcome = new(owner, id, original.ContentRevision, ToolbarSaveStatus.Saving,
                    PhoneStrings.Get("SavingRunnerSync", "Saving runner…"), true);
                _toolbarSaveOutcomes[(owner.Owner, id)] = outcome;
            }
            display = BeginSyncDisplay(original, outcome.Message);
            _durableSaveNotice = null;
            NotifyChanged();
            using var observation = _continuationRoaming?.ObserveSave(owner, id, original.ContentRevision,
                () => IsSyncDisplayCurrent(display), deferUntilSaved: true);
            display.ProgressIdentity = observation;
            WorkspaceSaveObservation observed = await bound.ObserveSaveAsync(owner, id, original.ContentRevision, ct);
            CommandResult<WorkspaceSaveReceipt>? saved = observed.CanonicalResult;

            // Only a matching joined canonical receipt proves this invocation's
            // local result. Unavailable is ambiguous even when observed: Core can
            // return it after publication if directory durability cannot be joined.
            // Missing/Conflict/Corrupt are explicit pre-publication refusals.
            bool verified = saved is { Success: true, Value: { } receipt }
                && receipt.Id == id && receipt.ContentRevision == original.ContentRevision
                && receipt.SavedRevision == original.ContentRevision;
            outcome = verified
                ? outcome with { Status = ToolbarSaveStatus.Saved, Message = SavedToolbarRefreshFailedMessage }
                : outcome with
                {
                    Status = observed.RefusedBeforeDispatch || saved is { Success: false, Value: null,
                        Outcome: WorkspaceOperationOutcome.Missing or WorkspaceOperationOutcome.Conflict or WorkspaceOperationOutcome.Corrupt }
                        ? ToolbarSaveStatus.Refused : ToolbarSaveStatus.Uncertain,
                    Message = UnverifiedToolbarSaveMessage
                };
            if (outcome.Status == ToolbarSaveStatus.Refused)
                outcome = outcome with { RequiresReview = false, Message = RefusedToolbarSaveMessage };
            SetToolbarSaveOutcome(outcome);
            // Freeze optional online observation only after retaining the local
            // result. Any exception below leaves that result intact, without replay.
            observation?.Dispose();
            if (!verified || !IsNativePersistenceViewCurrent(original, original.ContentRevision)) return;
            await RefreshLifeModuleDashboardAfterSaveAsync(original, saved!.Value!, ct);
            if (State.Error is not null || State.SavedRevision != original.ContentRevision) return;
            using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            _ = await TryRefreshWorkspaceAuthorityAsync(original.WorkspaceId, null, budget.Token,
                expectedOwner: owner);
            if (!IsSyncDisplayCurrent(display) || !IsNativePersistenceViewCurrent(original, original.ContentRevision)
                || State.Error is not null || State.SavedRevision != original.ContentRevision) return;
            string message = SaveSyncMessage(owner, observation?.Result);
            outcome = outcome with { Message = message, RequiresReview = false };
            SetToolbarSaveOutcome(outcome);
            _durableSaveNotice = new NativeDurableSaveNotice(id, original.ContentRevision) { OriginalOwner = owner };
            display.SavedRevision = original.ContentRevision;
            SetSyncDisplayNotice(display, message);
            if (observation?.Deferred == true) StartAutomaticSavedRunnerSync(display, outcome, ct);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (outcome is not null)
                SetToolbarSaveOutcome(outcome.Status == ToolbarSaveStatus.Saving
                    ? outcome with { Status = ToolbarSaveStatus.Uncertain, Message = UnverifiedToolbarSaveMessage }
                    : outcome);
        }
        finally
        {
            if (display is not null) FinishSyncDisplay(display);
            Interlocked.Exchange(ref _toolbarSaveBusy, 0);
            NotifyChanged();
        }
    }

    public Task CheckToolbarSaveAsync(CancellationToken ct = default)
        => CheckToolbarSaveAsync(State, ct);

    public async Task CheckToolbarSaveAsync(CharacterOverviewState expected, CancellationToken ct = default)
    {
        // A retained native callback belongs to the runner that rendered it.
        // Never reinterpret it as permission to inspect a different selection.
        if (!IsNativePersistenceViewCurrent(expected, expected.ContentRevision)
            || State.SavedRevision != expected.SavedRevision) return;
        if (!CanCheckToolbarSave || Interlocked.CompareExchange(ref _toolbarSaveBusy, 1, 0) != 0) return;
        CharacterOverviewState original = expected;
        ToolbarSaveOutcome? outcome = CurrentToolbarSaveOutcome;
        bool admitted = false;
        bool checkpointFound = false;
        try
        {
            if (outcome is null || original.DisplayOwnerContext is not { IsValid: true } owner
                || original.WorkspaceId is not { } id
                || outcome.WorkspaceId != id || outcome.Owner.Owner != owner.Owner
                || _client is not IOwnerBoundWorkspacePersistenceClient inventory
                || _presenter is not IOwnerBoundWorkspacePersistencePresenter refresh) return;
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
            budget.CancelAfter(TimeSpan.FromSeconds(30));
            ct = budget.Token;
            await _workspaceActivationGate.WaitAsync(ct);
            admitted = true;
            bool Current() => !ct.IsCancellationRequested && !_disposed
                && IsNativePersistenceViewCurrent(original, original.ContentRevision)
                && State.Session.OwnerContext == owner;
            if (!Current()) return;
            NotifyChanged();
            // Inventory reads the durable checkpoint, while the paired authority
            // read identifies the live workspace. Neither writes or replays Save.
            var before = await inventory.InspectLocalWorkspacesAsync(owner, ct);
            if (!Current() || !TryFindToolbarCheckpoint(before, id, out var checkpoint)) return;
            NativeWorkspaceAuthoritySnapshot authority = await ReadWorkspaceAuthorityAsync(id, ct, owner);
            var after = await inventory.InspectLocalWorkspacesAsync(owner, ct);
            if (!Current() || !TryFindToolbarCheckpoint(after, id, out var confirmed) || confirmed != checkpoint) return;
            checkpointFound = true;
            string found = string.Format(System.Globalization.CultureInfo.CurrentCulture,
                PhoneStrings.Get("ToolbarLocalRevisionFound", "Local saved revision {0} was found for this runner."), checkpoint.SavedRevision);
            found += " " + (outcome.Status == ToolbarSaveStatus.Saved
                ? PhoneStrings.Get("SyncSavedLocal", "Saved on this device.")
                : outcome.Status == ToolbarSaveStatus.Review ? PhoneStrings.Get("ToolbarEarlierReceiptKept",
                    "The earlier view has a confirmed local save; that receipt does not verify newer changes.")
                : outcome.Status == ToolbarSaveStatus.Refused ? RefusedToolbarSaveMessage
                : PhoneStrings.Get("ToolbarEarlierSaveUnknown", "This does not establish the outcome of the earlier Save."));
            outcome = outcome with { Owner = owner, Revision = original.ContentRevision,
                Message = found + " " + PhoneStrings.Get("ToolbarLocalViewUnverified",
                    "The runner view has not been refreshed. Keep any unsaved changes.") };
            SetToolbarSaveOutcome(outcome);
            // A same-runner reload may otherwise replace dirty/conflicted session
            // state. Leave all such work and its existing recovery/export gates intact.
            if (State.IsDirty || State.ConflictState is not null || State.PendingRecoveryExport is not null
                || State.ActiveDialog is not null || State.SavedRevision != original.SavedRevision
                || authority.ContentRevision != original.ContentRevision
                || authority.ContentRevision != checkpoint.ContentRevision
                || authority.SavedRevision != checkpoint.SavedRevision
                || authority.ContentRevision != authority.SavedRevision)
            {
                SetToolbarSaveOutcome(outcome with { Message = found + " " + PhoneStrings.Get("ToolbarLocalChangesKept",
                    "The open runner was kept unchanged. Preserve unsaved changes and resolve any recovery or revision conflict before saving again.") });
                return;
            }
            bool refreshed = await refresh.RefreshLocalSaveViewAsync(owner, id, original.ContentRevision, ct);
            if (!refreshed || !Current() || State.IsBusy || State.Error is not null || State.IsDirty
                || State.ConflictState is not null || State.PendingRecoveryExport is not null
                || !authority.Matches(State)) return;
            // Revalidate after loading. A readback is current evidence, never a
            // manufactured historical receipt; only now may the toolbar fence end.
            NativeWorkspaceAuthoritySnapshot fresh = await ReadWorkspaceAuthorityAsync(id, ct, owner);
            if (!Current() || fresh != authority) return;
            bool joinedSave = outcome.Status == ToolbarSaveStatus.Saved;
            SetToolbarSaveOutcome(outcome with
            {
                Status = joinedSave ? ToolbarSaveStatus.Saved : ToolbarSaveStatus.Checked,
                RequiresReview = false,
                Message = joinedSave ? PhoneStrings.Get("ToolbarSavedRefreshed", "Saved on this device. The runner view was refreshed. Online saving is not confirmed by this check.")
                    : found + " " + PhoneStrings.Get("ToolbarLocalViewRefreshed", "The runner view was refreshed. Review it before making further changes.")
            });
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Do not copy raw presenter/store errors or alter the recovery gates.
        }
        finally
        {
            if (!checkpointFound && outcome is not null
                && outcome.WorkspaceId == original.WorkspaceId
                && original.DisplayOwnerContext is { } originalOwner && outcome.Owner.Owner == originalOwner.Owner
                && IsNativePersistenceViewCurrent(original, original.ContentRevision))
                SetToolbarSaveOutcome(outcome with { Message = (outcome.Status == ToolbarSaveStatus.Review
                    ? PhoneStrings.Get("ToolbarEarlierSaveReview",
                        "A local save was confirmed for the earlier runner view. Check local save for the current view and keep any newer unsaved changes.")
                    : outcome.Status == ToolbarSaveStatus.Saved
                    ? SavedToolbarRefreshFailedMessage : outcome.Status == ToolbarSaveStatus.Refused
                    ? RefusedToolbarSaveMessage : UnverifiedToolbarSaveMessage) + " " + PhoneStrings.Get("ToolbarLocalCheckUnavailable",
                    "The local check could not verify a matching checkpoint. The open runner has been kept.") });
            if (admitted) _workspaceActivationGate.Release();
            Interlocked.Exchange(ref _toolbarSaveBusy, 0);
            NotifyChanged();
        }
    }

    private static bool TryFindToolbarCheckpoint(CommandResult<IReadOnlyList<WorkspaceStoreEntry>> result,
        CharacterWorkspaceId id, out WorkspaceStoreEntry checkpoint)
    {
        checkpoint = default;
        if (!result.Success || result.Value is null) return false;
        WorkspaceStoreEntry[] matches = result.Value.Where(entry => entry.Id == id).ToArray();
        if (matches.Length != 1 || matches[0].SavedRevision <= 0) return false;
        checkpoint = matches[0];
        return true;
    }
}
