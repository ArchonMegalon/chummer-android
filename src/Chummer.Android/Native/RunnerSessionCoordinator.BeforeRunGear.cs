using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private readonly ICharacterCareerGearEquipmentService? _careerGearEquipmentService;
    private readonly Sr5BeforeRunGearJournal? _beforeRunGearJournal;

    private async Task<bool> CompactDeletedBeforeRunGearAsync(OwnerContextStamp owner, CharacterWorkspaceId workspace)
    {
        if (_beforeRunGearJournal is null) return true;
        try { return await Task.Run(() => _beforeRunGearJournal.TryCompactResolved(owner, workspace, out _), CancellationToken.None); }
        catch (Exception e) when (e is not OutOfMemoryException) { return false; }
    }

    public bool SupportsBeforeRunGearEntry => !_disposed && _careerGearEquipmentService is not null && _beforeRunGearJournal is not null;

    // Display only. The overview becomes busy while a confirmed swap reloads
    // this runner. A matching selection never authorizes a read or a write.
    internal bool IsBeforeRunGearSelectionCurrent(Sr5BeforeRunGearFrame frame)
        => SupportsBeforeRunGearEntry && frame.Owner.IsValid
            && CaptureCareerNavigationBinding() is { } current && current.SameSelection(frame.Selection)
            && State.ConflictState is null && IsCareerNavigationOwnerCurrent(frame.Owner)
            && _shellPresenter.State.OwnerContext == frame.Owner;

    internal bool IsBeforeRunGearCurrent(Sr5BeforeRunGearFrame frame, bool requireRevision = true)
    {
        // A failed unrelated presenter probe is not Gear authority. This frame
        // still needs the exact typed Core catalog, preview and durable journal
        // before any confirmed write; never clear errors or retained operations.
        return SupportsBeforeRunGearEntry
            && IsBeforeRunEntryCurrent(new(frame.Owner, frame.Selection), requireRevision);
    }

    internal Task<Sr5BeforeRunGearFrame> PrepareBeforeRunGearAsync(CancellationToken token = default)
        => PrepareBeforeRunGearAsync(CaptureBeforeRunEntry()
            ?? throw new InvalidOperationException("Open a clean, saved, owned SR5 Career runner."), token);

    internal async Task<Sr5BeforeRunGearFrame> PrepareBeforeRunGearAsync(CareerSocialEntry entry,
        CancellationToken token = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        token.ThrowIfCancellationRequested();
        var selection = entry.Runner;
        var owner = entry.Owner;
        if (!SupportsBeforeRunGearEntry || !IsBeforeRunEntryCurrent(entry))
            throw new InvalidOperationException("Open a clean, saved, owned SR5 Career runner.");
        var frame = new Sr5BeforeRunGearFrame(owner, selection, null, null, null);
        if (!IsBeforeRunGearCurrent(frame)) throw new InvalidOperationException("The displayed owner changed.");
        var result = await ReadBeforeRunGearAsync(frame, current =>
        {
            if (!_beforeRunGearJournal!.TryInspect(owner, selection.WorkspaceId, out var retained, out var saved, out string error))
                return frame with { Blocker = error };
            if (retained is not null) return frame with { Retained = retained };
            var read = _careerGearEquipmentService!.Read(owner, selection.WorkspaceId, current);
            return read is { Outcome: CharacterCareerGearEquipmentOutcome.Available, Catalog: not null, Error: null }
                ? frame with
                {
                    Catalog = read.Catalog,
                    LastSavedEquipment = Sr5BeforeRunGearFrame.MatchSavedEquipment(read.Catalog, saved)
                }
                : frame with { Blocker = "Equipped gear is unavailable for this runner." };
        }, token);
        if (result.Catalog is { } catalog && (!CharacterCareerGearEquipmentTransaction.MatchesOwner(owner.Owner, catalog.Binding)
            || catalog.Binding.WorkspaceId != selection.WorkspaceId || catalog.Binding.ContentRevision != selection.ContentRevision
            || catalog.Binding.SavedRevision != selection.SavedRevision))
            return frame with { Blocker = "Reload the saved runner before reviewing Gear." };
        return result;
    }

    // A previous page can leave while Core still holds its owner lease. Queue only
    // display reads and previews. Each Core call still acquires its own exact lease.
    private async Task<T> ReadBeforeRunGearAsync<T>(Sr5BeforeRunGearFrame frame,
        Func<CancellationToken, T> read, CancellationToken token)
    {
        var execution = await _workspaceOperationCoordinator.RunCurrentAsync(
            frame.Selection.WorkspaceId, current =>
            {
                T Observe()
                {
                    current.ThrowIfCancellationRequested();
                    if (!IsBeforeRunGearCurrent(frame))
                        throw new InvalidOperationException("The runner changed before loading Gear.");
                    return read(current);
                }

                return _damageJournalOwnerAccessor is AndroidAccountOwnerContextAccessor androidOwner
                    ? androidOwner.RunReadAsync(frame.Owner, Observe, current)
                    : Task.Run(Observe, current);
            }, token);
        token.ThrowIfCancellationRequested();
        if (!execution.CanPublish || !execution.HasValue || !IsBeforeRunGearCurrent(frame))
            throw new InvalidOperationException("The runner changed while loading Gear.");
        return execution.Value;
    }

    internal async Task<CharacterCareerGearEquipmentCommand> ReviewBeforeRunGearAsync(Sr5BeforeRunGearFrame frame,
        CharacterGearEquipmentState node, bool desired, CancellationToken token = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        token.ThrowIfCancellationRequested();
        if (!IsBeforeRunGearCurrent(frame) || frame.Catalog is null || frame.Retained is not null || frame.Blocker is not null)
            throw new InvalidOperationException("Reopen Gear for the current runner.");
        if (!node.CanChangeEquip || node.Equipped == desired
            || !frame.Catalog.Nodes.Any(candidate => CharacterCareerGearEquipmentTransaction.Same(candidate, node)))
            throw new InvalidOperationException("Choose an eligible saved Gear node with a different desired Equipped value.");
        var request = new CharacterCareerGearEquipmentRequest(frame.Selection.WorkspaceId, Guid.NewGuid(),
            node.Identity, node.Revision, desired);
        var preview = await ReadBeforeRunGearAsync(frame,
            _ => _careerGearEquipmentService!.Preview(frame.Owner, frame.Catalog.Binding, request), token);
        token.ThrowIfCancellationRequested();
        if (!IsBeforeRunGearCurrent(frame) || preview.Outcome != CharacterCareerGearEquipmentOutcome.Available
            || preview.Command is not { } command)
            throw new InvalidOperationException("This node is unchanged, ineligible, or no longer current.");
        return command;
    }

    internal async Task<Sr5BeforeRunGearResolution> CommitBeforeRunGearAsync(Sr5BeforeRunGearFrame frame,
        CharacterCareerGearEquipmentCommand review, CancellationToken token = default, Func<bool>? pageCurrent = null)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        token.ThrowIfCancellationRequested();
        bool Current() => !token.IsCancellationRequested && (pageCurrent?.Invoke() ?? true) && IsBeforeRunGearCurrent(frame);
        if (!Current() || frame.Catalog is null || frame.Retained is not null || frame.Blocker is not null
            || !CharacterCareerGearEquipmentTransaction.Same(review.Binding, frame.Catalog.Binding))
            return new(false, false, "Your runner changed. Reload before changing equipment.");
        var command = review with { ExplicitlyConfirmed = true };
        Sr5BeforeRunGearCheckpoint? retained = null;
        string error = "Equipment changes are unavailable right now.";
        bool started = await Task.Run(() => _beforeRunGearJournal!.TryStart(command, Current,
            out retained, out error), token);
        if (!started || retained is null) return new(false, false, error);
        await Task.Run(() => _beforeRunGearJournal!.DispatchOnceAsync(retained, frame.Owner,
            Current, token), CancellationToken.None);
        return await ResolveBeforeRunGearAsync(frame with { Retained = retained }, token);
    }

    internal async Task<Sr5BeforeRunGearResolution> ResolveBeforeRunGearAsync(Sr5BeforeRunGearFrame frame,
        CancellationToken token = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        token.ThrowIfCancellationRequested();
        if (!IsBeforeRunGearCurrent(frame) || frame.Retained is not { } retained)
            return new(false, false, "Open the runner and account used for that equipment change to check its result.");
        CharacterCareerGearEquipmentResult result = new(CharacterCareerGearEquipmentOutcome.Unavailable);
        string error = "Could not check whether the earlier equipment change was saved. Try checking again.";
        bool resolved = await Task.Run(() => _beforeRunGearJournal!.TryResolve(retained, frame.Owner,
            () => !token.IsCancellationRequested && IsBeforeRunGearCurrent(frame), out result, out error), token);
        token.ThrowIfCancellationRequested();
        if (!resolved) return new(false, false, error);
        bool applied = result.Outcome == CharacterCareerGearEquipmentOutcome.Recorded;
        if (result.OriginalLocation != CharacterCareerGearEquipmentOriginalLocation.LiveOriginal
            || retained.Command.Request.WorkspaceId != frame.Selection.WorkspaceId)
            return new(true, applied, applied
                ? "That equipment change was saved for the original runner. Your current runner is unchanged."
                : "That equipment change was not saved. Your current runner is unchanged.");
        if (!applied) return new(true, false, "The original operation was rejected before changing Gear. Reopen to review current state.");
        try
        {
            await _workspaceActivationGate.WaitAsync(token);
            try
            {
                if (!IsBeforeRunGearCurrent(frame) || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh)
                    return new(true, true, "Gear was saved. Reopen the original runner to refresh.");
                await refresh.LoadBeforeShellSyncAsync(frame.Owner, frame.Selection.WorkspaceId, token);
                if (!IsBeforeRunGearCurrent(frame, requireRevision: false))
                    return new(true, true, "Gear was saved. The active view changed during refresh.");
                await SyncShellAsync(token);
                if (!IsBeforeRunGearCurrent(frame, requireRevision: false))
                    return new(true, true, "Gear was saved. Reopen the original runner to refresh.");
                _notice = "Owned Gear Equipped saved." + (frame.Owner.Owner.IsLocalSingleUser
                    ? string.Empty : " " + PhoneStrings.SavedGearSyncHint());
                NotifyChanged();
            }
            finally { _workspaceActivationGate.Release(); }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        { return new(true, true, "Gear was saved. Reopen the original runner to refresh; do not reapply."); }
        return new(true, true, "Gear Equipped saved. Nuyen and Karma unchanged." + (frame.Owner.Owner.IsLocalSingleUser
            ? string.Empty : " " + PhoneStrings.SavedGearSyncHint()));
    }

}
