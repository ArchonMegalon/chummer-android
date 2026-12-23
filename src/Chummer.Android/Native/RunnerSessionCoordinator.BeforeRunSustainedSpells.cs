using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Tx = Chummer.Application.Characters.CharacterSustainedSpellTransaction;
using Gear = Chummer.Application.Characters.CharacterCareerGearEquipmentTransaction;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private readonly ICharacterSustainedSpellService? _sustainedSpellService;
    private readonly Sr5BeforeRunSustainedSpellJournal? _sustainedSpellJournal;
    public bool SupportsBeforeRunSustainedSpells => !_disposed && _sustainedSpellService is not null && _sustainedSpellJournal is not null;

    internal bool IsBeforeRunSustainedSpellCurrent(Sr5BeforeRunSustainedSpellFrame frame, bool requireRevision = true)
        => SupportsBeforeRunSustainedSpells && IsBeforeRunEntryCurrent(new(frame.Owner, frame.Selection), requireRevision);

    internal async Task<Sr5BeforeRunSustainedSpellFrame> PrepareBeforeRunSustainedSpellsAsync(
        CareerSocialEntry entry, CancellationToken token = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        token.ThrowIfCancellationRequested();
        var frame = new Sr5BeforeRunSustainedSpellFrame(entry.Owner, entry.Runner);
        if (!IsBeforeRunSustainedSpellCurrent(frame)) throw new InvalidOperationException("Reopen Before the run for the saved runner.");
        var next = await Task.Run(() =>
        {
            if (!_sustainedSpellJournal!.TryInspect(entry.Owner, entry.Runner.WorkspaceId, out var pending, out string error,
                refreshRevision: entry.Runner.ContentRevision))
                return frame with { Blocker = error };
            if (pending is not null) return frame with { Retained = pending };
            var result = _sustainedSpellService!.Read(entry.Owner, entry.Runner.WorkspaceId);
            return result is { Outcome: CharacterSustainedSpellOutcome.Available, Catalog: not null }
                ? frame with { Catalog = result.Catalog }
                : frame with { Blocker = "Core cannot load sustained spell registration for this saved runner." };
        }, token);
        token.ThrowIfCancellationRequested();
        if (!IsBeforeRunSustainedSpellCurrent(frame)) throw new InvalidOperationException("The runner or account changed while loading.");
        if (next.Catalog is { } catalog && !SustainedBindingMatches(frame, catalog.Binding))
            throw new InvalidOperationException("The saved runner changed. Reopen Before the run.");
        return next;
    }

    private static bool SustainedBindingMatches(Sr5BeforeRunSustainedSpellFrame frame, CharacterSustainedSpellBinding binding)
        => Tx.MatchesOwner(frame.Owner.Owner, binding.Preparation)
            && binding.OwnerAuthorityInstanceId == frame.Owner.AuthorityInstanceId
            && binding.OwnerTransitionRevision == frame.Owner.TransitionRevision
            && binding.Preparation.WorkspaceId == frame.Selection.WorkspaceId
            && binding.Preparation.ContentRevision == frame.Selection.ContentRevision
            && binding.Preparation.SavedRevision == frame.Selection.SavedRevision;

    internal async Task<CharacterSustainedSpellCommand> ReviewBeforeRunSustainedSpellAsync(
        Sr5BeforeRunSustainedSpellFrame frame, CharacterSustainedSpellPreparationRequest request,
        CancellationToken token = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        token.ThrowIfCancellationRequested();
        if (!IsBeforeRunSustainedSpellCurrent(frame) || frame is not { Catalog: { } catalog, Retained: null, Blocker: null }
            || !catalog.Preparation.Options.Any(o => o.SpellId == request.SpellId))
            throw new InvalidOperationException("Choose a supported learned spell from the current Core catalog.");
        Guid operationId = Guid.NewGuid();
        var result = await Task.Run(() => _sustainedSpellService!.Preview(frame.Owner, catalog.Binding, operationId, request), token);
        token.ThrowIfCancellationRequested();
        // Preview rechecks the complete source/environment/runtime/incarnation binding in Core.
        if (!IsBeforeRunSustainedSpellCurrent(frame) || result.Outcome != CharacterSustainedSpellOutcome.Available
            || result.Command is not { ExplicitlyConfirmed: false } command || command.OperationId != operationId
            || !Gear.Same(command.Binding, catalog.Binding) || !Gear.Same(result.Catalog?.Binding, catalog.Binding)
            || !Gear.Same(command.Review.Request, request) || !SustainedBindingMatches(frame, command.Binding)
            || !Tx.ValidCommand(command with { ExplicitlyConfirmed = true }))
            throw new InvalidOperationException("Core could not prepare this registration. Reload the saved runner and review again.");
        // Recheck the typed environment/runtime binding after the preview await before publishing it to the page.
        var fresh = await Task.Run(() => _sustainedSpellService!.Read(frame.Owner, frame.Selection.WorkspaceId), token);
        token.ThrowIfCancellationRequested();
        if (!IsBeforeRunSustainedSpellCurrent(frame) || fresh.Outcome != CharacterSustainedSpellOutcome.Available
            || !Gear.Same(fresh.Catalog?.Binding, command.Binding))
            throw new InvalidOperationException("The saved runner or rules changed during preview. Reopen and review again.");
        return command;
    }

    internal async Task<Sr5BeforeRunSustainedSpellResolution> CommitBeforeRunSustainedSpellAsync(
        Sr5BeforeRunSustainedSpellFrame frame, CharacterSustainedSpellCommand review,
        CancellationToken token = default, Func<bool>? pageCurrent = null)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        bool Current() => !token.IsCancellationRequested && (pageCurrent?.Invoke() ?? true) && IsBeforeRunSustainedSpellCurrent(frame);
        if (!Current() || frame is not { Catalog: { } catalog, Retained: null, Blocker: null }
            || review.ExplicitlyConfirmed || !Gear.Same(review.Binding, catalog.Binding))
            return new(false, "The runner changed. Reopen and review before confirming.");
        var command = review with { ExplicitlyConfirmed = true };
        // Re-read Core before custody; the final Core Confirm still validates under its owner/store leases.
        var fresh = await Task.Run(() => _sustainedSpellService!.Read(frame.Owner, frame.Selection.WorkspaceId), token);
        token.ThrowIfCancellationRequested();
        if (!Current() || fresh.Outcome != CharacterSustainedSpellOutcome.Available
            || !Gear.Same(fresh.Catalog?.Binding, command.Binding))
            return new(false, "The saved runner or rules changed. Reopen and prepare a fresh preview.");
        Sr5BeforeRunSustainedSpellCheckpoint? retained = null;
        string error = "Registration custody could not be retained. Reopen and check the original result.";
        bool started = await Task.Run(() => _sustainedSpellJournal!.TryStart(command, Current, out retained, out error), token);
        if (!started || retained is null) return new(false, error);
        // Once custody exists, cancellation/navigation leaves lookup-only recovery. Never create a new intent automatically.
        if (!Current()) return new(false, "The original registration is retained. Reopen the original runner and check its result.");
        await Task.Run(() => _sustainedSpellJournal!.DispatchOnceAsync(retained, frame.Owner, Current, token), CancellationToken.None);
        token.ThrowIfCancellationRequested();
        if (!Current()) return new(false, "The original registration is retained. Check its result for the original runner.");
        return await ResolveBeforeRunSustainedSpellAsync(frame with { Retained = retained }, token, pageCurrent);
    }

    internal async Task<Sr5BeforeRunSustainedSpellResolution> CancelBeforeRunSustainedSpellAsync(
        Sr5BeforeRunSustainedSpellFrame frame, CancellationToken token = default, Func<bool>? pageCurrent = null)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        bool Current() => !token.IsCancellationRequested && (pageCurrent?.Invoke() ?? true)
            && IsBeforeRunSustainedSpellCurrent(frame);
        if (!Current() || frame.Retained is not { } retained)
            return new(false, "Open the original runner and account to cancel this registration.");
        await Task.Run(() => _sustainedSpellJournal!.CancelOriginalAsync(retained, frame.Owner, Current, token), CancellationToken.None);
        token.ThrowIfCancellationRequested();
        if (!Current()) return new(false, "The original registration is retained. Reopen it and check the result.");
        return await ResolveBeforeRunSustainedSpellAsync(frame, token, pageCurrent);
    }

    internal async Task<Sr5BeforeRunSustainedSpellResolution> ResolveBeforeRunSustainedSpellAsync(
        Sr5BeforeRunSustainedSpellFrame frame, CancellationToken token = default, Func<bool>? pageCurrent = null)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        bool Current(bool revision = true) => !token.IsCancellationRequested && (pageCurrent?.Invoke() ?? true)
            && IsBeforeRunSustainedSpellCurrent(frame, revision);
        if (!Current() || frame.Retained is not { } retained)
            return new(false, "Open the original saved runner and account to check the registration.");
        string error = "The original outcome is unavailable. Keep the retained operation and check again.";
        CharacterSustainedSpellReceipt? receipt = null;
        CharacterSustainedSpellCancellationReceipt? cancellation = null;
        bool resolved = await Task.Run(() => _sustainedSpellJournal!.TryResolve(retained, frame.Owner,
            () => Current(), out receipt, out cancellation, out error), token);
        token.ThrowIfCancellationRequested();
        if (!Current()) return new(false, "The active view changed. Reopen the original runner to check its result.");
        if (!resolved) return new(false, error);
        if (cancellation is not null)
            return new(true, "Original registration cancelled: Core confirms it was not applied. You can leave or prepare another registration.");
        if (receipt is null) return new(false, error);
        bool Reloaded() => Current(false) && State.ContentRevision >= receipt.CommittedRevision
            && State.SavedRevision == State.ContentRevision;
        try
        {
            await _workspaceActivationGate.WaitAsync(token);
            try
            {
                if (!Current() || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh)
                    return new(true, "Registration saved. Reopen the original runner to refresh; do not reapply.");
                await refresh.LoadBeforeShellSyncAsync(frame.Owner, frame.Selection.WorkspaceId, token);
                if (!Reloaded()) return new(true, "Registration saved. Reopen the original runner to refresh its saved revision.");
                await SyncShellAsync(token);
                if (!Reloaded()) return new(true, "Registration saved. Reopen the original runner to refresh.");
                _notice = "Sustained spell registration saved.";
                NotifyChanged();
            }
            finally { _workspaceActivationGate.Release(); }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        { return new(true, "Registration saved. Reopen the original runner to refresh; do not reapply."); }
        return new(true, "Sustained spell registration saved and reloaded from Core.");
    }
}
