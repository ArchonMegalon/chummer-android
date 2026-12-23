using System.Runtime.CompilerServices;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    // Optional constructor dependencies: absent wiring exposes a specific unavailable reason.
    private readonly ICharacterCareerLifestyleMaintenanceService? _careerLifestyleMaintenance;
    private readonly CareerLifestyleMaintenanceJournal? _careerLifestyleMaintenanceJournal;
    private readonly ConditionalWeakTable<CareerLifestyleMaintenanceScreen, object> _lifestyleMaintenanceScreens = new();
    private readonly ConditionalWeakTable<CareerLifestyleMaintenanceReview, object> _lifestyleMaintenanceReviews = new();

    internal string? CareerLifestyleMaintenanceUnavailableReason => _careerLifestyleMaintenance is null
        ? "lifestyle_maintenance_service_unavailable" : _careerLifestyleMaintenanceJournal is null
            ? "lifestyle_maintenance_journal_unavailable" : null;
    internal string? CareerLifestylePaymentUnavailableReason => _careerLifestylePayments is null
        ? "Lifestyle payments are unavailable. Viewing this list does not spend Nuyen."
        : _careerLifestyleJournal is null
            ? "Payments are unavailable because this device cannot safely track saved payments."
            : null;
    internal string CareerLifestylesEntryDetail => Sr5CareerFlowStrings.Text(
        CareerLifestylePaymentUnavailableReason ?? "View costs, edit lifestyles or review a payment.");

    internal bool IsCareerLifestyleMaintenanceIdentityCurrent(CareerSocialEntry entry)
        => !_disposed && IsCareerNavigationOwnerCurrent(entry.Owner)
            && _shellPresenter.State.OwnerContext == entry.Owner
            && CaptureAfterRunRewardBinding(entry.Runner.OwnerId).SameSelection(entry.Runner);

    private bool LifestyleMaintenanceScreenCurrent(CareerLifestyleMaintenanceScreen screen)
        => _lifestyleMaintenanceScreens.TryGetValue(screen, out _)
            && IsCareerSocialEntryCurrent(screen.Entry);

    private T WithLifestyleMaintenanceOwner<T>(CareerSocialEntry entry, bool exactRevision, Func<T> action)
        => WithLifestyleMaintenanceOwner(entry, exactRevision, _ => action());

    private T WithLifestyleMaintenanceOwner<T>(CareerSocialEntry entry, bool exactRevision, Func<IOwnerContextLease, T> action)
    {
        // Carry the existing real owner authority and lease into Core.
        // Acquire/use/dispose on this worker thread without an await.
        // Do not stretch the coordinator's journal-only helper across Core dispatch.
        if (_damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor authority
            || !authority.TryAcquire(entry.Owner, out var lease))
            throw new InvalidOperationException("The lifestyle maintenance owner changed.");
        using (lease)
        {
            if (lease.Stamp != entry.Owner || !IsCareerLifestyleMaintenanceIdentityCurrent(entry)
                || State.ConflictState is not null
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).IsCleanSavedSr5()
                || exactRevision && !IsCareerSocialEntryCurrent(entry))
                throw new InvalidOperationException("The lifestyle maintenance selection changed.");
            return action(lease);
        }
    }

    internal Task<CareerLifestyleMaintenanceScreen?> LoadCareerLifestyleMaintenanceAsync(CareerSocialEntry entry,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerLifestyleMaintenanceScreen?>(async () =>
    {
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry)
            || _careerLifestyleMaintenance is null || _careerLifestyleMaintenanceJournal is null) return null;
        var pending = await Task.Run(() => WithLifestyleMaintenanceOwner(entry, true,
            () => _careerLifestyleMaintenanceJournal.Read(entry.Owner, entry.Runner.WorkspaceId)), token);
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested) return null;
        var loaded = pending is null ? await Task.Run(() => WithLifestyleMaintenanceOwner(entry, true,
            lease => _careerLifestyleMaintenance!.LoadCurrent(_damageJournalOwnerAccessor!, entry.Owner, lease, entry.Runner.WorkspaceId)), token) : null;
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested) return null;
        if (loaded?.State is not null && loaded.CurrentWorkspaceRevision != entry.Runner.SavedRevision) return null;
        var screen = new CareerLifestyleMaintenanceScreen(entry, pending, loaded?.State, loaded?.Error);
        _lifestyleMaintenanceScreens.Add(screen, new());
        return screen;
    }, token);

    internal Task<CareerLifestyleMaintenanceReview?> PreviewCareerLifestyleMaintenanceAsync(CareerLifestyleMaintenanceScreen screen,
        CareerLifestyleMaintenanceDraft draft, Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerLifestyleMaintenanceReview?>(async () =>
    {
        if (!currentPage() || !LifestyleMaintenanceScreenCurrent(screen) || screen.Pending is not null) return null;
        var entry = screen.Entry;
        var result = await Task.Run(() => WithLifestyleMaintenanceOwner(entry, true, lease =>
        {
            token.ThrowIfCancellationRequested();
            // Read before allocating an operation. Reopen never replaces a pending command.
            if (_careerLifestyleMaintenanceJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) is not null) return null;
            var request = new CharacterCareerLifestyleMaintenanceRequest(entry.Runner.WorkspaceId,
                Guid.NewGuid(), draft.LifestyleId, draft.Kind, draft.OptionId, draft.Name, draft.Percentage,
                draft.Roommates, draft.Split, draft.TrustFund)
            { Configuration = draft.Configuration is { } configuration ? configuration with
                { LifestyleId = draft.LifestyleId, BaseLifestyleOptionId = draft.OptionId, Name = draft.Name,
                  Percentage = draft.Percentage, Roommates = draft.Roommates, SplitCostWithRoommates = draft.Split, TrustFund = draft.TrustFund } : null };
            var quoted = _careerLifestyleMaintenance!.PreviewCurrent(_damageJournalOwnerAccessor!, entry.Owner, lease, request);
            return quoted.Preview is not null && !CharacterCareerLifestyleMaintenanceTransaction.Same(quoted.Preview.Command.Request, request)
                ? new CharacterCareerLifestyleMaintenancePreviewResult(CharacterCareerLifestyleMaintenanceOutcome.Conflict,
                    Error: "lifestyle_maintenance_command_mismatch") : quoted;
        }), token);
        if (!currentPage() || !LifestyleMaintenanceScreenCurrent(screen) || token.IsCancellationRequested) return null;
        var preview = result?.Preview;
        if (result?.Outcome != CharacterCareerLifestyleMaintenanceOutcome.Available || preview is null)
            return new(screen, null, result?.Error ?? "lifestyle_maintenance_preview_unavailable");
        if (preview is null || preview.Command.ExplicitlyConfirmed
            || !CharacterCareerLifestyleMaintenanceTransaction.IsBoundCommand(preview.Command)
            || preview.Command.ExpectedPreviewDigest != preview.PreviewDigest
            || !CharacterCareerLifestyleMaintenanceTransaction.IsDigest(preview.PreviewDigest)
            || preview.Command.Binding.OwnerId != entry.Owner.Owner.NormalizedValue
            || preview.Command.Binding.WorkspaceRevision != entry.Runner.SavedRevision
            || preview.Command.Request.LifestyleId != draft.LifestyleId) return null;
        var review = new CareerLifestyleMaintenanceReview(screen, preview);
        _lifestyleMaintenanceReviews.Add(review, new());
        return review;
    }, token);

    internal void CancelCareerLifestyleMaintenance(CareerLifestyleMaintenanceReview review)
        => _lifestyleMaintenanceReviews.Remove(review);

    internal Task<CareerLifestyleMaintenanceResolution?> ConfirmCareerLifestyleMaintenanceAsync(CareerLifestyleMaintenanceReview review,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerLifestyleMaintenanceResolution?>(async () =>
    {
        if (!currentPage() || !LifestyleMaintenanceScreenCurrent(review.Screen)
            || !_lifestyleMaintenanceReviews.TryGetValue(review, out _) || review.Preview is null) return null;
        token.ThrowIfCancellationRequested();
        _lifestyleMaintenanceReviews.Remove(review);
        var entry = review.Screen.Entry;
        var command = review.Preview.Command with { ExplicitlyConfirmed = true };
        var pending = new CareerLifestyleMaintenancePending(command,
            CharacterCareerLifestyleMaintenanceTransaction.CommandDigest(command), entry.Owner.Owner.IsLocalSingleUser);
        // A failed write/flush/readback never reaches dispatch. Uncertain writes remain recoverable.
        await Task.Run(() => WithLifestyleMaintenanceOwner(entry, true, () =>
        {
            token.ThrowIfCancellationRequested();
            _careerLifestyleMaintenanceJournal!.Create(pending);
            return true;
        }), token);
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested)
            return new(CareerLifestyleMaintenanceStatus.Pending, entry, pending);
        try
        {
            await Task.Run(() => WithLifestyleMaintenanceOwner(entry, true, lease =>
            {
                token.ThrowIfCancellationRequested();
                if (!CareerLifestyleMaintenancePending.Same(_careerLifestyleMaintenanceJournal!.Read(entry.Owner, entry.Runner.WorkspaceId), pending))
                    throw new InvalidOperationException("Lifestyle recovery changed before dispatch.");
                return _careerLifestyleMaintenance!.CommitCurrent(_damageJournalOwnerAccessor!, entry.Owner, lease, command, token);
            }));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A thrown/canceled response can still have committed. Never submit this command again.
        }
        return await ResolveLifestyleMaintenanceAsync(entry, pending, currentPage, token);
    }, token);

    internal Task<CareerLifestyleMaintenanceResolution?> RecoverCareerLifestyleMaintenanceAsync(CareerLifestyleMaintenanceScreen screen,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerLifestyleMaintenanceResolution?>(async () =>
    {
        if (!currentPage() || !LifestyleMaintenanceScreenCurrent(screen) || screen.Pending is not { } pending) return null;
        var retained = await Task.Run(() => WithLifestyleMaintenanceOwner(screen.Entry, true,
            () => _careerLifestyleMaintenanceJournal!.Read(screen.Entry.Owner, screen.Entry.Runner.WorkspaceId)), token);
        if (!CareerLifestyleMaintenancePending.Same(retained, pending) || !currentPage() || !LifestyleMaintenanceScreenCurrent(screen)) return null;
        // A fresh live owner stamp may recover the same owner's cold journal; persisted metadata
        // never recreates authority, and an old in-memory screen cannot survive owner/runner ABA.
        return await ResolveLifestyleMaintenanceAsync(screen.Entry, pending, currentPage, token);
    }, token);

    private async Task<CareerLifestyleMaintenanceResolution> ResolveLifestyleMaintenanceAsync(CareerSocialEntry entry,
        CareerLifestyleMaintenancePending pending, Func<bool> currentPage, CancellationToken token)
    {
        var unresolved = new CareerLifestyleMaintenanceResolution(CareerLifestyleMaintenanceStatus.Pending, entry, pending);
        if (!currentPage() || !IsCareerLifestyleMaintenanceIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
        try
        {
            var result = await Task.Run(() => WithLifestyleMaintenanceOwner(entry, false, lease =>
            {
                if (!pending.Matches(entry.Owner, entry.Runner.WorkspaceId)
                    || !CareerLifestyleMaintenancePending.Same(_careerLifestyleMaintenanceJournal!.Read(entry.Owner, entry.Runner.WorkspaceId), pending))
                    return new CharacterCareerLifestyleMaintenanceResult(CharacterCareerLifestyleMaintenanceOutcome.Conflict);
                return _careerLifestyleMaintenance!.LookupCurrent(_damageJournalOwnerAccessor!, entry.Owner, lease, pending.Command);
            }));
            if (!currentPage() || !IsCareerLifestyleMaintenanceIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
            var receipt = result.Receipt;
            bool saved = result.Outcome is CharacterCareerLifestyleMaintenanceOutcome.Applied or CharacterCareerLifestyleMaintenanceOutcome.Replayed
                && receipt is not null && CharacterCareerLifestyleMaintenanceTransaction.Same(receipt.Command, pending.Command) && receipt.CommandDigest == pending.CommandDigest
                && CharacterCareerLifestyleMaintenanceTransaction.IsCoherent(receipt);
            bool notApplied = result.Outcome == CharacterCareerLifestyleMaintenanceOutcome.NotFound && receipt is null
                && result.CurrentWorkspaceRevision is { } observedRevision
                && observedRevision >= pending.Command.Binding.WorkspaceRevision;
            if ((!saved && !notApplied) || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).CanReloadSavedSr5()) return unresolved;
            // Core already atomically saved payload and maintenance receipt. This only reloads that result.
            await refresh.LoadBeforeShellSyncAsync(entry.Owner, entry.Runner.WorkspaceId, token);
            if (!currentPage() || !IsCareerLifestyleMaintenanceIdentityCurrent(entry)
                || CaptureCareerSocialEntry() is not { } fresh
                || saved && fresh.Runner.SavedRevision < receipt!.CommittedWorkspaceRevision) return unresolved;
            await SyncShellAsync(token);
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh)
                || !IsCareerLifestyleMaintenanceIdentityCurrent(entry)) return unresolved;
            await Task.Run(() => WithLifestyleMaintenanceOwner(fresh, true, () =>
            {
                _careerLifestyleMaintenanceJournal!.ClearResolved(pending);
                return true;
            }));
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh)) return unresolved;
            NotifyChanged();
            return new(saved ? CareerLifestyleMaintenanceStatus.Saved : CareerLifestyleMaintenanceStatus.NotApplied,
                fresh, null, saved ? receipt : null);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return unresolved; }
    }
}
