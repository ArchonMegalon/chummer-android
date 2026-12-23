using System.Runtime.CompilerServices;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    // Root supplies these two optional constructor dependencies; absent wiring fails closed.
    private readonly ICharacterCareerLifestylePaymentService? _careerLifestylePayments;
    private readonly CareerLifestylePaymentJournal? _careerLifestyleJournal;
    private readonly ConditionalWeakTable<CareerLifestylePaymentScreen, object> _lifestylePaymentScreens = new();
    private readonly ConditionalWeakTable<CareerLifestylePaymentReview, object> _lifestylePaymentReviews = new();

    internal bool IsCareerLifestylePaymentIdentityCurrent(CareerSocialEntry entry)
        => !_disposed && IsCareerNavigationOwnerCurrent(entry.Owner)
            && _shellPresenter.State.OwnerContext == entry.Owner
            && CaptureAfterRunRewardBinding(entry.Runner.OwnerId).SameSelection(entry.Runner);

    private bool LifestyleScreenCurrent(CareerLifestylePaymentScreen screen)
        => _lifestylePaymentScreens.TryGetValue(screen, out _)
            && IsCareerSocialEntryCurrent(screen.Entry);

    private T WithLifestyleOwner<T>(CareerSocialEntry entry, bool exactRevision, Func<T> action)
        => WithLifestyleOwner(entry, exactRevision, _ => action());

    private T WithLifestyleOwner<T>(CareerSocialEntry entry, bool exactRevision, Func<IOwnerContextLease, T> action)
    {
        // These Core APIs take OwnerScope, not a stamp. Admit on the existing real
        // authority, and acquire/use/dispose on this worker thread without an await.
        // Do not stretch the coordinator's journal-only helper across Core dispatch.
        if (_damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor authority
            || !authority.TryAcquire(entry.Owner, out var lease))
            throw new InvalidOperationException("The lifestyle payment owner changed.");
        using (lease)
        {
            if (lease.Stamp != entry.Owner || !IsCareerLifestylePaymentIdentityCurrent(entry)
                || State.ConflictState is not null
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).IsCleanSavedSr5()
                || exactRevision && !IsCareerSocialEntryCurrent(entry))
                throw new InvalidOperationException("The lifestyle payment selection changed.");
            return action(lease);
        }
    }

    internal Task<CareerLifestylePaymentScreen?> LoadCareerLifestylePaymentAsync(CareerSocialEntry entry,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerLifestylePaymentScreen?>(async () =>
    {
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry)
            || _careerLifestylePayments is null || _careerLifestyleJournal is null) return null;
        var pending = await Task.Run(() => WithLifestyleOwner(entry, true,
            () => _careerLifestyleJournal.Read(entry.Owner, entry.Runner.WorkspaceId)), token);
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested) return null;
        var screen = new CareerLifestylePaymentScreen(entry, pending);
        _lifestylePaymentScreens.Add(screen, new());
        return screen;
    }, token);

    internal Task<CareerLifestylePaymentReview?> PreviewCareerLifestylePaymentAsync(CareerLifestylePaymentScreen screen,
        Guid lifestyleId, Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerLifestylePaymentReview?>(async () =>
    {
        if (!currentPage() || !LifestyleScreenCurrent(screen) || screen.Pending is not null) return null;
        var entry = screen.Entry;
        var preview = await Task.Run(() => WithLifestyleOwner(entry, true, lease =>
        {
            token.ThrowIfCancellationRequested();
            // Read before allocating an operation. Reopen never replaces a pending command.
            if (_careerLifestyleJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) is not null) return null;
            var request = new CharacterCareerLifestylePaymentRequest(entry.Runner.WorkspaceId,
                Guid.NewGuid(), lifestyleId, DateTime.SpecifyKind(DateTime.Today, DateTimeKind.Unspecified));
            var result = _careerLifestylePayments!.PreviewCurrent(_damageJournalOwnerAccessor!, entry.Owner, lease, request);
            return result.Outcome == CharacterCareerLifestylePaymentOutcome.Available
                && result.Preview?.Command.Request == request ? result.Preview : null;
        }), token);
        if (!currentPage() || !LifestyleScreenCurrent(screen) || token.IsCancellationRequested
            || preview is null || preview.Command.ExplicitlyConfirmed
            || !CharacterCareerLifestylePaymentTransaction.IsBoundCommand(preview.Command)
            || preview.Command.ExpectedPreviewDigest != preview.PreviewDigest
            || !CharacterCareerLifestylePaymentTransaction.IsDigest(preview.PreviewDigest)
            || preview.Command.Binding.OwnerId != entry.Owner.Owner.NormalizedValue
            || preview.Command.Binding.WorkspaceRevision != entry.Runner.SavedRevision
            || !preview.Quote.Increment.Exact) return null;
        var review = new CareerLifestylePaymentReview(screen, preview);
        _lifestylePaymentReviews.Add(review, new());
        return review;
    }, token);

    internal void CancelCareerLifestylePayment(CareerLifestylePaymentReview review)
        => _lifestylePaymentReviews.Remove(review);

    internal Task<CareerLifestylePaymentResolution?> ConfirmCareerLifestylePaymentAsync(CareerLifestylePaymentReview review,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerLifestylePaymentResolution?>(async () =>
    {
        if (!currentPage() || !LifestyleScreenCurrent(review.Screen)
            || !_lifestylePaymentReviews.TryGetValue(review, out _)) return null;
        token.ThrowIfCancellationRequested();
        _lifestylePaymentReviews.Remove(review);
        var entry = review.Screen.Entry;
        var command = review.Preview.Command with { ExplicitlyConfirmed = true };
        var pending = new CareerLifestylePaymentPending(command,
            CharacterCareerLifestylePaymentTransaction.CommandDigest(command), entry.Owner.Owner.IsLocalSingleUser);
        // A failed write/flush/readback never reaches dispatch. Uncertain writes remain recoverable.
        await Task.Run(() => WithLifestyleOwner(entry, true, () =>
        {
            token.ThrowIfCancellationRequested();
            _careerLifestyleJournal!.Create(pending);
            return true;
        }), token);
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested)
            return new(CareerLifestylePaymentStatus.Pending, entry, pending);
        try
        {
            await Task.Run(() => WithLifestyleOwner(entry, true, lease =>
            {
                token.ThrowIfCancellationRequested();
                if (_careerLifestyleJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) != pending)
                    throw new InvalidOperationException("Lifestyle recovery changed before dispatch.");
                return _careerLifestylePayments!.CommitCurrent(_damageJournalOwnerAccessor!, entry.Owner, lease, command, token);
            }));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A thrown/canceled response can still have committed. Never submit this command again.
        }
        return await ResolveLifestylePaymentAsync(entry, pending, currentPage, token);
    }, token);

    internal Task<CareerLifestylePaymentResolution?> RecoverCareerLifestylePaymentAsync(CareerLifestylePaymentScreen screen,
        Func<bool> currentPage, CancellationToken token) => WithWorkspaceActivationGateAsync<CareerLifestylePaymentResolution?>(async () =>
    {
        if (!currentPage() || !LifestyleScreenCurrent(screen) || screen.Pending is not { } pending) return null;
        var retained = await Task.Run(() => WithLifestyleOwner(screen.Entry, true,
            () => _careerLifestyleJournal!.Read(screen.Entry.Owner, screen.Entry.Runner.WorkspaceId)), token);
        if (retained != pending || !currentPage() || !LifestyleScreenCurrent(screen)) return null;
        // A fresh live owner stamp may recover the same owner's cold journal; persisted metadata
        // never recreates authority, and an old in-memory screen cannot survive owner/runner ABA.
        return await ResolveLifestylePaymentAsync(screen.Entry, pending, currentPage, token);
    }, token);

    private async Task<CareerLifestylePaymentResolution> ResolveLifestylePaymentAsync(CareerSocialEntry entry,
        CareerLifestylePaymentPending pending, Func<bool> currentPage, CancellationToken token)
    {
        var unresolved = new CareerLifestylePaymentResolution(CareerLifestylePaymentStatus.Pending, entry, pending);
        if (!currentPage() || !IsCareerLifestylePaymentIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
        try
        {
            var result = await Task.Run(() => WithLifestyleOwner(entry, false, lease =>
            {
                if (!pending.Matches(entry.Owner, entry.Runner.WorkspaceId)
                    || _careerLifestyleJournal!.Read(entry.Owner, entry.Runner.WorkspaceId) != pending)
                    return new CharacterCareerLifestylePaymentResult(CharacterCareerLifestylePaymentOutcome.Conflict);
                return _careerLifestylePayments!.LookupCurrent(_damageJournalOwnerAccessor!, entry.Owner, lease, pending.Command.Request.WorkspaceId,
                    pending.Command.Request.OperationId, pending.CommandDigest);
            }));
            if (!currentPage() || !IsCareerLifestylePaymentIdentityCurrent(entry) || token.IsCancellationRequested) return unresolved;
            var receipt = result.Receipt;
            bool saved = result.Outcome is CharacterCareerLifestylePaymentOutcome.Applied or CharacterCareerLifestylePaymentOutcome.Replayed
                && receipt is not null && receipt.Command == pending.Command && receipt.CommandDigest == pending.CommandDigest
                && CharacterCareerLifestylePaymentTransaction.IsCoherent(receipt);
        bool notApplied = result.Outcome == CharacterCareerLifestylePaymentOutcome.NotFound && receipt is null
            && result.CurrentWorkspaceRevision is { } observedRevision
            && observedRevision >= pending.Command.Binding.WorkspaceRevision;
            if ((!saved && !notApplied) || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).CanReloadSavedSr5()) return unresolved;
            // Core already atomically saved payload, expense and receipt. This only reloads that result.
            await refresh.LoadBeforeShellSyncAsync(entry.Owner, entry.Runner.WorkspaceId, token);
            if (!currentPage() || !IsCareerLifestylePaymentIdentityCurrent(entry)
                || CaptureCareerSocialEntry() is not { } fresh
                || saved && fresh.Runner.SavedRevision < receipt!.CommittedWorkspaceRevision) return unresolved;
            await SyncShellAsync(token);
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh)
                || !IsCareerLifestylePaymentIdentityCurrent(entry)) return unresolved;
            await Task.Run(() => WithLifestyleOwner(fresh, true, () =>
            {
                _careerLifestyleJournal!.ClearResolved(pending);
                return true;
            }));
            if (!currentPage() || !IsCareerSocialEntryCurrent(fresh)) return unresolved;
            NotifyChanged();
            return new(saved ? CareerLifestylePaymentStatus.Saved : CareerLifestylePaymentStatus.NotApplied,
                fresh, null, saved ? receipt : null);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return unresolved; }
    }
}
