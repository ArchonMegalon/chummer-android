using System.Runtime.CompilerServices;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Application.Session;
using Chummer.Presentation;
using Tx = Chummer.Application.Characters.CharacterSr5NaturalRecoveryTransaction;

namespace Chummer.Android.Native;

internal sealed record NativeRecoveryScreen(CareerSocialEntry Entry, Sr5RecoveryScreen State, Sr5NaturalRecoveryPending? Pending,
    Sr5SessionRecoveryView? Session = null, Sr5ConditionTransferPending? TransferPending = null);
internal sealed record NativeRecoveryReview(NativeRecoveryScreen Screen, Sr5RecoveryReview Review, SessionNaturalRecoveryReview? SessionReview = null);
internal sealed record NativeConditionTransferReview(NativeRecoveryScreen Screen, SessionConditionTransferReview Review);
internal enum NativeTransferDismissal { Refused, CleanupUnconfirmed, Dismissed }
internal enum NativeTransferCheckStep { OriginalResult, MatchReview, RefreshRunner, VerifyRunner }
internal sealed record NativeConditionTransferRefresh(CareerSocialEntry Entry, bool Complete = false,
    NativeRecoveryScreen? Screen = null, Sr5RecoveryActivity? SavedOutcome = null);
internal sealed record NativeConditionTransferResolution(CareerSocialEntry Entry, bool Pending)
{
    // Feedback for a matching, unresolved review only. Never used to authorize an action.
    internal NativeTransferCheckStep? IncompleteCheck { get; init; }

    // Only the journal can prove creation failed without an earlier retained original.
    internal bool NotDispatched { get; init; }

    // A missing intent permits a separate check. The original stays pending.
    internal bool MayInspectUnpublished { get; init; }
}
internal sealed record NativeRecoveryResolution(CareerSocialEntry Entry, Sr5RecoveryResult Result, bool Pending,
    NativeRecoveryScreen? PreparedScreen = null, NativeRecoveryPlanFailure? PlanFailure = null)
{
    // Display feedback only; this cannot establish success or absence.
    internal bool OriginalResultUnavailable { get; init; }
}
internal enum NativeRecoveryPlanFailure { Unavailable, Stale, ReadFailed, Interrupted }
internal enum NativeRecoveryStage { CheckingOriginalResult, RefreshingRunner }

public sealed partial class RunnerSessionCoordinator
{
    // Optional dependencies preserve canonical-only hosts. Production wires the leased live bridge.
    private readonly ICharacterSr5NaturalRecoveryService? _naturalRecovery;
    private readonly Sr5NaturalRecoveryJournal? _naturalRecoveryJournal;
    private readonly ISr5SessionRecoveryBridge? _sessionRecovery;
    private readonly ConditionalWeakTable<NativeConditionTransferReview, object> _conditionTransferReviews = new();
    private readonly ConditionalWeakTable<NativeRecoveryScreen, object> _recoveryScreens = new();
    private readonly ConditionalWeakTable<NativeRecoveryReview, object> _recoveryReviews = new();

    // Read one bounded, owner/runner-specific record on the worker thread. A
    // current saved revision does not prove an interrupted Play save resolved.
    // This is a veto only: it never looks up, retries or clears the original.
    internal string? ReadAfterRunConditionTransferBlocker(OwnerContextStamp? owner,
        Chummer.Contracts.Workspaces.CharacterWorkspaceId workspace)
    {
        if (_naturalRecoveryJournal is null) return null;
        try
        {
            if (owner is not { IsValid: true } current)
                throw new InvalidDataException("The condition-transfer owner is unavailable.");
            if (_naturalRecoveryJournal.ReadTransfer(current, workspace) is null) return null;
            return Sr5CareerFlowStrings.Text("Your Play save is unconfirmed. Check the original result. Do not save these changes again.")
                + " " + Sr5CareerFlowStrings.Text("Review recorded Play ammunition and wounds");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return PhoneStrings.Get("AfterRunRewardJournalUnavailable",
                "A pending Career operation or unreadable journal prevents a new reward. Resolve that operation first; nothing has been cleared.");
        }
    }

    internal async Task<IDisposable> AdmitAfterRunRewardMutationAsync(Sr5AfterRunRewardRunnerBinding expected,
        CancellationToken token)
    {
        var owner = State.DisplayOwnerContext;
        await _workspaceActivationGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                if (CaptureAfterRunRewardBinding(expected.OwnerId) != expected
                    || State.DisplayOwnerContext != owner || !IsNativePersistenceOwnerCurrent(owner))
                    throw new InvalidOperationException("The selected reward runner changed.");
            }, token).ConfigureAwait(false);
            // Transfer publication uses this same asynchronous gate. Retain it
            // through preparation/dispatch, never through presenter reload.
            return new AfterRunMutationAdmission(_workspaceActivationGate);
        }
        catch { _workspaceActivationGate.Release(); throw; }
    }

    private sealed class AfterRunMutationAdmission(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }

    // Navigation must not inherit an unrelated legacy action-probe error (for
    // example, a portable runner with no legacy <weapons> collection). Keep
    // that diagnostic in the presenter. These saved owner/revision checks do
    // not grant transfer or healing authority: each Core read/review/write and
    // the original-operation journals below still admit the operation afresh.
    internal CareerSocialEntry? CaptureNaturalRecoveryEntry() => CaptureBeforeRunEntry();

    internal Task<CareerSocialEntry?> CaptureNaturalRecoveryOpeningAsync(CancellationToken token)
    {
        // An interrupted lookup may still own the account lease. Even State
        // captures that lease's owner synchronously. Wait for the operation
        // before admission. The presenter snapshot can only veto a switch.
        var expected = _presenter.State;
        long selection = Volatile.Read(ref _afterRunRewardSelectionGeneration);
        return WithWorkspaceActivationGateAsync<CareerSocialEntry?>(() =>
        {
            token.ThrowIfCancellationRequested();
            var entry = CaptureNaturalRecoveryEntry();
            return Task.FromResult(entry is not null && entry.Owner == expected.DisplayOwnerContext
                && entry.Runner.WorkspaceId == expected.WorkspaceId
                && selection == Volatile.Read(ref _afterRunRewardSelectionGeneration) ? entry : null);
        }, token);
    }
    internal bool IsNaturalRecoveryEntryCurrent(CareerSocialEntry entry) => IsBeforeRunEntryCurrent(entry);

    private bool RecoveryIdentityCurrent(CareerSocialEntry entry) => !_disposed && IsCareerNavigationOwnerCurrent(entry.Owner)
        && _shellPresenter.State.OwnerContext == entry.Owner
        && CaptureAfterRunRewardBinding(entry.Runner.OwnerId).SameSelection(entry.Runner);
    private bool RecoveryScreenCurrent(NativeRecoveryScreen screen) => _recoveryScreens.TryGetValue(screen, out _)
        && IsNaturalRecoveryEntryCurrent(screen.Entry);
    // The entry check includes the owner, shell and selection checks above, plus
    // clean saved-state admission. Avoid duplicate identity reads within this
    // synchronous admission; every read/review/write still checks afresh.
    private bool RecoverySelectionCurrent(CareerSocialEntry entry, bool exact)
        => IsBeforeRunEntryCurrent(entry, requireRevision: exact);

    private T WithCanonicalRecoveryOwner<T>(CareerSocialEntry entry, bool exact, Func<bool> current,
        Func<IOwnerContextLease, bool> admit, Func<T> action)
        => Sr5NaturalRecoveryOwnerAdmission.Run(entry.Owner, () => current() && RecoverySelectionCurrent(entry, exact), admit, action);

    private T WithRecoveryOwner<T>(CareerSocialEntry entry, bool exact, Func<IOwnerContextLease, T> action)
    {
        if (_damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor authority || !authority.TryAcquire(entry.Owner, out var lease))
            throw new InvalidOperationException("The recovery owner changed.");
        using (lease)
        {
            if (lease.Stamp != entry.Owner || !RecoverySelectionCurrent(entry, exact))
                throw new InvalidOperationException("The recovery selection changed.");
            return action(lease);
        }
    }
    // A credential refresh can overlap the read immediately after a saved result.
    // Wait off the UI thread for the same owner. Each reader still takes its own
    // lease. Keep submission, original-result resolution and journal writes outside.
    private Task<T> ReadNaturalRecoveryDisplayAsync<T>(CareerSocialEntry entry, Func<T> read, CancellationToken token)
        => _damageJournalOwnerAccessor is AndroidAccountOwnerContextAccessor android
            ? android.RunReadAsync(entry.Owner, read, token)
            : Task.Run(read, token);

    internal Task<Sr5RecoveryActivity?> LoadSavedNaturalRecoveryOutcomeAsync(CareerSocialEntry entry,
        Func<bool> current, CancellationToken token)
        => WithWorkspaceActivationGateAsync<Sr5RecoveryActivity?>(
            () => LoadSavedNaturalRecoveryOutcomeWithinActivationAsync(entry, current, token), token);

    private async Task<Sr5RecoveryActivity?> LoadSavedNaturalRecoveryOutcomeWithinActivationAsync(CareerSocialEntry entry,
        Func<bool> current, CancellationToken token)
    {
        if (!current() || !IsNaturalRecoveryEntryCurrent(entry) || _sessionRecovery is null) return null;
        var result = await ReadNaturalRecoveryDisplayAsync(entry, () => WithRecoveryOwner(entry, true, lease =>
            _sessionRecovery.ReadSavedOutcome(entry.Owner, lease, entry.Runner.WorkspaceId.Value, entry.Runner.SavedRevision)), token);
        return current() && IsNaturalRecoveryEntryCurrent(entry) && !token.IsCancellationRequested ? result : null;
    }

    // A completion can advance the saved revision before the app receives its reply.
    // Offer only the original lookup on reopening. Its receipt and fresh condition
    // must still match before we clear the journal or show a successful result.
    private static bool CanCheckRetainedRecovery(Sr5NaturalRecoveryPending pending, long savedRevision,
        Sr5RecoveryCommand? attemptedCommand, bool openingPage)
    {
        var command = pending.Command;
        // After a restart the journal is the only record of the attempted command.
        // A manual reload still reads current wounds and ammunition.
        bool checkOriginal = attemptedCommand is null ? openingPage : command == attemptedCommand;
        if (command.Request.Action == Sr5RecoveryAction.Reserve)
            return checkOriginal && command.WorkspaceRevision == savedRevision
                && pending.OriginalReview?.Activity is { Phase: Sr5RecoveryPhase.Reserved } reservation
                && reservation.Reservation.Plan.ActivityId == command.Request.ActivityId
                && Tx.ValidActivity(reservation);

        if (command.Request.Action == Sr5RecoveryAction.Roll)
            return checkOriginal && command.WorkspaceRevision == savedRevision
                && pending.OriginalReview?.Activity is { Phase: Sr5RecoveryPhase.Started } interval
                && interval.Reservation.Plan.ActivityId == command.Request.ActivityId
                && interval.Quote.Track == command.Request.Track && Tx.ValidActivity(interval);
        if (command.Request.Action == Sr5RecoveryAction.Start)
            return command.WorkspaceRevision == savedRevision;

        // Cancel and Complete can advance the saved runner before the reply is
        // received. Offer only the original lookup until its readback succeeds.
        if (command.WorkspaceRevision != savedRevision
            && (savedRevision <= 0 || command.WorkspaceRevision != savedRevision - 1)) return false;
        if (command.Request.Action == Sr5RecoveryAction.Cancel)
            return (attemptedCommand is null || command == attemptedCommand)
                && pending.OriginalReview is { Activity: { } subject, Cancellation: { } cancellation }
                && subject.Phase is Sr5RecoveryPhase.Reserved or Sr5RecoveryPhase.Started or Sr5RecoveryPhase.Rolled
                && Tx.ValidActivity(subject) && subject.Quote.Track == command.Request.Track
                && command.QuoteDigest == subject.Quote.QuoteDigest
                && command.ActivityDigest == Tx.Digest(subject)
                && cancellation.WorkspaceId == command.Request.WorkspaceId
                && cancellation.ExpectedWorkspaceRevision == command.WorkspaceRevision
                && cancellation.ActivityId == command.Request.ActivityId
                && cancellation.RequestedAtUtc == command.Request.GameTimeUtc
                && CharacterSr5DowntimeHealingRules.IsCoherent(cancellation, subject.Quote,
                    subject.Started is null ? subject.Reservation : null, subject.Started);

        return command.Request.Action == Sr5RecoveryAction.Complete
            && pending.OriginalReview is { Activity: { Phase: Sr5RecoveryPhase.Rolled } activity,
                Completion: { CanComplete: true } completion }
            && completion == activity.Completion
            && completion.WorkspaceId == command.Request.WorkspaceId
            && completion.ActivityId == command.Request.ActivityId
            && completion.Track == command.Request.Track
            && completion.CompletedAtUtc == command.Request.GameTimeUtc
            && Tx.ValidActivity(activity);
    }

    internal Task<NativeRecoveryScreen?> LoadRetainedNaturalRecoveryCheckAsync(CareerSocialEntry entry,
        Func<bool> current, CancellationToken token, Sr5RecoveryCommand? attemptedCommand = null, bool openingPage = false,
        Sr5ConditionTransferPending? checkedTransfer = null, SessionConditionTransferReview? checkedTransferReview = null)
        => WithWorkspaceActivationGateAsync<NativeRecoveryScreen?>(async () =>
    {
        if (!current() || !IsNaturalRecoveryEntryCurrent(entry) || _naturalRecovery is null
            || _naturalRecoveryJournal is null || _sessionRecovery is null) return null;
        var screen = await ReadNaturalRecoveryDisplayAsync(entry, () => WithRecoveryOwner<NativeRecoveryScreen?>(entry, true, lease =>
        {
            token.ThrowIfCancellationRequested();
            if (!current()) return null;
            var transfer = _naturalRecoveryJournal.ReadTransfer(entry.Owner, entry.Runner.WorkspaceId);
            var pending = _naturalRecoveryJournal.Read(entry.Owner, entry.Runner.WorkspaceId);
            if (transfer is not null)
            {
                // Opening or an unresolved confirmation/check needs only the durable original.
                // Compare a fresh confirmation's review with the actual journal; do not
                // manufacture a pending record from the page's proposed selections.
                // Its reviewed revision may precede a committed save's reply; it
                // cannot establish current condition, eligibility or save authority.
                if ((!openingPage && checkedTransfer is null && checkedTransferReview is null)
                    || (checkedTransfer is not null && !checkedTransfer.SameOriginal(transfer))
                    || (checkedTransferReview is not null
                        && SessionPlayEncoding.Digest(checkedTransferReview) != SessionPlayEncoding.Digest(transfer.Review))
                    || attemptedCommand is not null || pending is not null
                    || !transfer.IsValid || !transfer.Matches(entry.Owner, entry.Runner.WorkspaceId)) return null;
                var lookup = new Sr5RecoveryScreen(entry.Runner.WorkspaceId, entry.Runner.SavedRevision,
                    "", "", [], [], [], PendingPlayReadOnlyNotice);
                return new NativeRecoveryScreen(entry, lookup, null, TransferPending: transfer);
            }
            if (checkedTransfer is not null || checkedTransferReview is not null
                || pending is not { IsValid: true, SessionReview: not null, OriginalReview: { Activity: not null } }
                || !pending.Matches(entry.Owner, entry.Runner.WorkspaceId)
                || !CanCheckRetainedRecovery(pending, entry.Runner.SavedRevision, attemptedCommand, openingPage)) return null;
            var state = new Sr5RecoveryScreen(entry.Runner.WorkspaceId, entry.Runner.SavedRevision, "", "", [], [], [],
                "Check the original recovery result before planning another action.");
            // No session projection was read: do not infer current wounds or AI
            // eligibility from the retained review, or manufacture live authority.
            return new NativeRecoveryScreen(entry, state, pending);
        }), token);
        if (screen is null || !current() || !IsNaturalRecoveryEntryCurrent(entry) || token.IsCancellationRequested) return null;
        _recoveryScreens.Add(screen, new()); return screen;
    }, token);

    internal Task<NativeRecoveryScreen?> LoadNaturalRecoveryAsync(CareerSocialEntry entry, Func<bool> current, CancellationToken token)
        => WithWorkspaceActivationGateAsync<NativeRecoveryScreen?>(() => LoadNaturalRecoveryWithinActivationAsync(entry, current, token), token);

    // The caller already owns the activation gate. A verified readback belongs only
    // to the resolving operation; planning and owner admission still run afresh.
    private async Task<NativeRecoveryScreen?> LoadNaturalRecoveryWithinActivationAsync(CareerSocialEntry entry,
        Func<bool> current, CancellationToken token, Sr5SessionRecoveryView? verifiedReadback = null,
        Action<NativeRecoveryPlanFailure>? planFailed = null)
    {
        if (!current() || !IsNaturalRecoveryEntryCurrent(entry) || _naturalRecovery is null || _naturalRecoveryJournal is null) return null;
        var screen = await ReadNaturalRecoveryDisplayAsync(entry, () =>
        {
            var (pending, transfer, session) = WithRecoveryOwner(entry, true, lease =>
            {
                var retained = _naturalRecoveryJournal.Read(entry.Owner, entry.Runner.WorkspaceId);
                var retainedTransfer = _naturalRecoveryJournal.ReadTransfer(entry.Owner, entry.Runner.WorkspaceId);
                Sr5SessionRecoveryView liveView;
                try { liveView = verifiedReadback ?? ReadRecoverySession(entry, lease); }
                catch (Exception ex) when (ex is not OutOfMemoryException && (retained is not null || retainedTransfer is not null))
                { liveView = new(true, Blocker: "Current condition is unavailable. Check the original result; no action will be sent again."); }
                return (retained, retainedTransfer, liveView);
            });
            token.ThrowIfCancellationRequested();
            if (!current() || !IsNaturalRecoveryEntryCurrent(entry)) return null;
            if (session.CanonicalRevision is { } revision && revision != entry.Runner.SavedRevision)
            {
                // A Play save can advance the store before its reply reaches the phone.
                // Never display that other revision or authorize a new action from it.
                // Only expose the owner-checked journal's original receipt lookup.
                if (transfer is null || pending is not null || verifiedReadback is not null) return null;
                var lookup = new Sr5RecoveryScreen(entry.Runner.WorkspaceId, entry.Runner.SavedRevision,
                    "", "", [], [], [], PendingPlayReadOnlyNotice);
                return new NativeRecoveryScreen(entry, lookup, null, TransferPending: transfer);
            }
            Sr5RecoveryScreen? state;
            // A pending Start can only look up its original operation. Keep
            // the live condition read above, but skip planning another action
            // until the original is resolved and the page loads again.
            if (transfer is null && session.LiveAi is null
                && pending is { SessionReview: not null, OriginalReview: { Activity: not null } }
                && pending.Command.Request.Action == Sr5RecoveryAction.Start
                && pending.Command.WorkspaceRevision == entry.Runner.SavedRevision
                && pending.Matches(entry.Owner, entry.Runner.WorkspaceId))
                state = new(entry.Runner.WorkspaceId, entry.Runner.SavedRevision, "", "", [], [], [],
                    "Check the original recovery result before planning another action.");
            else if (session.LiveAi is not null)
                state = new(entry.Runner.WorkspaceId, entry.Runner.SavedRevision, "", "", [], [], [], "AI recovery and terminal effects are unavailable. Only reviewed nonterminal Core/Home damage can be saved.");
            else try { state = WithCanonicalRecoveryOwner(entry, true, current, _ => true,
                () => _naturalRecovery.Read(entry.Owner.Owner, entry.Runner.WorkspaceId)); }
            catch (Exception ex) when (ex is not OutOfMemoryException && (pending is not null || transfer is not null)) { state = null; }
            // Original recovery remains reachable even when current source admission is unavailable.
            if (state is null && (pending is not null || transfer is not null))
                state = new(entry.Runner.WorkspaceId, entry.Runner.SavedRevision, "", "", [], [], [], "Check the original recovery result before planning another action.");
            if (state is null) return null;
            if (state.WorkspaceId != entry.Runner.WorkspaceId
                || pending is null && transfer is null && state.WorkspaceRevision != entry.Runner.SavedRevision)
            {
                planFailed?.Invoke(NativeRecoveryPlanFailure.Stale);
                return null;
            }
            return new NativeRecoveryScreen(entry, state, pending, session, transfer);
        }, token);
        if (screen is null || !current() || !IsNaturalRecoveryEntryCurrent(entry) || token.IsCancellationRequested) return null;
        _recoveryScreens.Add(screen, new()); return screen;
    }

    internal Task<NativeRecoveryReview?> PreviewNaturalRecoveryAsync(NativeRecoveryScreen screen, Sr5RecoveryRequest request,
        Func<bool> current, CancellationToken token) => WithWorkspaceActivationGateAsync<NativeRecoveryReview?>(async () =>
    {
        if (!current() || !RecoveryScreenCurrent(screen) || screen.Pending is not null || screen.TransferPending is not null
            || screen.Session is { Blocker: not null }
            || screen.Session is { NeedsTransfer: true } && request.Action != Sr5RecoveryAction.Cancel
            || request.WorkspaceId != screen.Entry.Runner.WorkspaceId) return null;
        var result = await Task.Run(() =>
        {
            bool Admit(IOwnerContextLease lease)
            {
                if (!current() || _naturalRecoveryJournal!.Read(screen.Entry.Owner, request.WorkspaceId) is not null
                    || _naturalRecoveryJournal.ReadTransfer(screen.Entry.Owner, request.WorkspaceId) is not null) return false;
                // The concrete bridge checks the existing Play session, live
                // condition and pending checkpoint inside the Core review below.
                if (screen.Session?.HasJournal == true && _sessionRecovery is Sr5SessionRecoveryBridge) return true;
                var now = ReadRecoverySession(screen.Entry, lease);
                return now.HasJournal == (screen.Session?.HasJournal == true) && now.Blocker is null
                    && (!now.NeedsTransfer || request.Action == Sr5RecoveryAction.Cancel);
            }
            if (screen.Session?.HasJournal == true)
                return WithRecoveryOwner<NativeRecoveryReview?>(screen.Entry, true, lease =>
                {
                    if (!Admit(lease)) return null;
                    var live = _sessionRecovery is Sr5SessionRecoveryBridge bridge
                        ? bridge.ReviewExisting(screen.Entry.Owner, lease, request, screen.Entry.Runner.SavedRevision)
                        : _sessionRecovery!.Review(screen.Entry.Owner, lease, request);
                    return live.Failure is null && live.Payload is { } liveReview ? new NativeRecoveryReview(screen, liveReview.Recovery, liveReview) : null;
                });
            var canonical = WithCanonicalRecoveryOwner(screen.Entry, true, current, Admit,
                () => _naturalRecovery!.Preview(screen.Entry.Owner.Owner, request));
            return canonical is { Outcome: Sr5RecoveryOutcome.Available, Review: { } review } ? new NativeRecoveryReview(screen, review) : null;
        }, token);
        if (!current() || !RecoveryScreenCurrent(screen) || token.IsCancellationRequested || result is null) return null;
        var value = result.Review;
        if (value.Command.Request != request || value.Command.OwnerId != screen.Entry.Owner.Owner.NormalizedValue
            || value.Command.WorkspaceRevision != screen.Entry.Runner.SavedRevision || value.Command.ExplicitlyConfirmed
            || !Tx.ValidCommand(value.Command with { ExplicitlyConfirmed = true })
            || value.Command.AuxiliaryDigest != screen.State.AuxiliaryDigest || value.Command.LedgerDigest != screen.State.LedgerDigest) return null;
        _recoveryReviews.Add(result, new()); return result;
    }, token);

    private Sr5SessionRecoveryView ReadRecoverySession(CareerSocialEntry entry, IOwnerContextLease lease)
        => _sessionRecovery?.Read(entry.Owner, lease, entry.Runner.WorkspaceId.Value)
            ?? (_localPlayClient is { SupportsDurableLocalPlay: true }
                ? new(true, Blocker: "Live recovery is unavailable. Reopen the saved runner after recovery services are restored.") : new(false));

    internal void DiscardNaturalRecoveryReview(NativeRecoveryReview review) => _recoveryReviews.Remove(review);
    internal Task<NativeRecoveryResolution?> ConfirmNaturalRecoveryAsync(NativeRecoveryReview review,
        Func<bool> current, CancellationToken token, Action<NativeRecoveryStage>? stageChanged = null,
        Action<NativeRecoveryResolution>? readbackAccepted = null)
        => WithWorkspaceActivationGateAsync<NativeRecoveryResolution?>(async () =>
    {
        if (!current() || !RecoveryScreenCurrent(review.Screen) || !_recoveryReviews.TryGetValue(review, out _)) return null;
        token.ThrowIfCancellationRequested(); _recoveryReviews.Remove(review);
        var entry = review.Screen.Entry;
        var command = review.Review.Command with { ExplicitlyConfirmed = true };
        var pending = new Sr5NaturalRecoveryPending(command, Tx.Digest(command), entry.Owner.Owner.IsLocalSingleUser)
        { OriginalReview = review.Review, SessionReview = review.SessionReview };
        // Create rejects existing originals. Only its successful return proves
        // this invocation published the exact request; a failed write is uncertain.
        bool created = await Task.Run(() => WithRecoveryOwner(entry, true, lease => { token.ThrowIfCancellationRequested(); if (!current()) return false; _naturalRecoveryJournal!.Create(pending); return true; }), token);
        bool dispatchEntered = false;
        async Task<NativeRecoveryResolution> NotDispatchedAsync()
        {
            bool cleared = false;
            if (created && !dispatchEntered)
            {
                try
                {
                    // Back invalidates the page/token, not ownership. Keep the
                    // activation gate and revalidate the saved owner/selection
                    // off the UI thread, without the canceled page token.
                    cleared = await Task.Run(() => WithRecoveryOwner(entry, true, lease =>
                    {
                        if (!pending.Matches(entry.Owner, entry.Runner.WorkspaceId)
                            || !pending.SameOriginal(_naturalRecoveryJournal!.Read(entry.Owner, entry.Runner.WorkspaceId))
                            || _naturalRecoveryJournal.ReadTransfer(entry.Owner, entry.Runner.WorkspaceId) is not null) return false;
                        _naturalRecoveryJournal.ClearResolved(pending);
                        return _naturalRecoveryJournal.Read(entry.Owner, entry.Runner.WorkspaceId) is null;
                    }));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { }
            }
            return new(entry, new(Sr5RecoveryOutcome.Unknown), !cleared);
        }
        if (!created) return await NotDispatchedAsync();
        if (!current() || !IsNaturalRecoveryEntryCurrent(entry) || token.IsCancellationRequested)
            return await NotDispatchedAsync();
        SessionNaturalRecoveryReceipt? acknowledged = null;
        bool interrupted = false;
        try
        {
            await Task.Run(() =>
            {
                bool Admit(IOwnerContextLease lease)
                {
                    token.ThrowIfCancellationRequested();
                    return current() && pending.SameOriginal(_naturalRecoveryJournal!.Read(entry.Owner, entry.Runner.WorkspaceId));
                }
                if (pending.SessionReview is { } sessionReview)
                    acknowledged = WithRecoveryOwner<SessionNaturalRecoveryReceipt?>(entry, true, lease =>
                    {
                        if (!Admit(lease)) return null;
                        dispatchEntered = true;
                        var result = _sessionRecovery!.Execute(entry.Owner, lease, sessionReview, token);
                        return ConfirmedExecutionReceipt(entry, pending, result);
                    });
                else
                    // The production canonical service acquires the only lease, with Native admission inside it.
                    WithCanonicalRecoveryOwner(entry, true, current,
                        lease => Admit(lease) && !ReadRecoverySession(entry, lease).HasJournal,
                        () =>
                        {
                            dispatchEntered = true;
                            return _naturalRecovery!.Execute(entry.Owner.Owner, command, token);
                        });
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { interrupted = true; }
        if (!dispatchEntered) return await NotDispatchedAsync();
        var resolution = await ResolveNaturalRecoveryAsync(entry, pending, current, token, stageChanged, readbackAccepted, acknowledged);
        return interrupted && resolution.Pending && pending.SessionReview is not null
            && command.Request.Action == Sr5RecoveryAction.Reserve
            ? resolution with { OriginalResultUnavailable = true } : resolution;
    }, token);

    internal Task<NativeRecoveryResolution?> RecoverNaturalRecoveryAsync(NativeRecoveryScreen screen,
        Func<bool> current, CancellationToken token, Action<NativeRecoveryStage>? stageChanged = null,
        Action<NativeRecoveryResolution>? readbackAccepted = null)
        => WithWorkspaceActivationGateAsync<NativeRecoveryResolution?>(async () =>
    {
        if (!current() || !RecoveryScreenCurrent(screen) || screen.Pending is not { } pending) return null;
        return await ResolveNaturalRecoveryAsync(screen.Entry, pending, current, token, stageChanged, readbackAccepted);
    }, token);

    internal Task<bool> DismissUncommittedRecoveryReservationAsync(NativeRecoveryScreen screen,
        Func<bool> current, CancellationToken token) => WithWorkspaceActivationGateAsync<bool>(async () =>
    {
        if (!current() || !RecoveryScreenCurrent(screen) || screen.TransferPending is not null
            || screen.Pending is not { IsValid: true, SessionReview: { } review } pending
            || pending.Command.Request.Action != Sr5RecoveryAction.Reserve) return false;
        try
        {
            return await Task.Run(() => WithRecoveryOwner(screen.Entry, true, lease =>
            {
                bool OriginalCurrent() => current() && !token.IsCancellationRequested && RecoveryScreenCurrent(screen)
                    && pending.Matches(screen.Entry.Owner, screen.Entry.Runner.WorkspaceId)
                    // A lost dismissal response can outlive a later unrelated save.
                    // The screen must still be current. Core proves the *original* review.
                    && pending.Command.WorkspaceRevision <= screen.Entry.Runner.SavedRevision
                    && pending.SameOriginal(_naturalRecoveryJournal!.Read(screen.Entry.Owner, screen.Entry.Runner.WorkspaceId))
                    && _naturalRecoveryJournal.ReadTransfer(screen.Entry.Owner, screen.Entry.Runner.WorkspaceId) is null;
                if (!OriginalCurrent()) return false;
                var proof = _sessionRecovery?.InspectUncommittedReservation(screen.Entry.Owner, lease, review);
                if (proof is { IsImplemented: true, Payload: null, Failure: { Code: "recovery-original-needs-inspection" } failure }
                    && (failure.OperationId is null || failure.OperationId == pending.Command.Request.OperationId.ToString("D")))
                {
                    // This explicit dismissal authorizes only the still-current original.
                    // Never resolve from ordinary checking, or automatically retry a lost response.
                    if (!OriginalCurrent()) return false;
                    proof = _sessionRecovery?.ResolveInterruptedReservation(screen.Entry.Owner, lease, review);
                }
                // Only an exact retained Core intent can explain an older pending
                // request. Never accept a simple missing-intent result across revisions.
                else if (pending.Command.WorkspaceRevision != screen.Entry.Runner.SavedRevision) return false;
                if (proof is not { IsImplemented: true, Failure: null, Payload: { } absent }
                    || absent.OperationId != pending.Command.Request.OperationId || absent.CommandDigest != pending.CommandDigest
                    || !OriginalCurrent()) return false;
                _naturalRecoveryJournal!.ClearResolved(pending);
                return true;
            }), token);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
    }, token);

    // Execute already reconciles the original intent in Core. A live Complete
    // also confirms its durable acknowledgement there. Reuse an exact response
    // only for this submission. Missing responses and explicit checks use Recover.
    private static SessionNaturalRecoveryReceipt? ConfirmedExecutionReceipt(CareerSocialEntry entry,
        Sr5NaturalRecoveryPending pending, SessionApiResult<SessionNaturalRecoveryReceipt>? result)
    {
        if (result is not { IsImplemented: true, Failure: null, Payload: { } response }
            || pending.SessionReview is not { } review
            || pending.Command.WorkspaceRevision != entry.Runner.SavedRevision
            || pending.Command.Request.Action is not (Sr5RecoveryAction.Reserve or Sr5RecoveryAction.Start
                or Sr5RecoveryAction.Roll or Sr5RecoveryAction.Complete))
            return null;

        // Freeze the response before the next UI callback. Validate the copy
        // using the same rules as the session ledger and the retained request.
        var receipt = System.Text.Json.JsonSerializer.Deserialize<SessionNaturalRecoveryReceipt>(
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(response, SessionPlayEncoding.Json), SessionPlayEncoding.Json);
        if (receipt is null || receipt.Intent.Command != pending.Command
            || receipt.Operation.Command != pending.Command || receipt.Operation.CommandDigest != pending.CommandDigest
            || receipt.Operation.Activity.Phase == Sr5RecoveryPhase.RollUnresolved
            || receipt.Operation.Activity.Quote.ActivityId != pending.Command.Request.ActivityId
            || !Tx.ValidActivity(receipt.Operation.Activity)
            || SessionPlayEncoding.Digest(receipt.Intent.Review) != SessionPlayEncoding.Digest(review)) return null;
        long revision = receipt.Operation.RecordedRevision;
        if (pending.Command.Request.Action == Sr5RecoveryAction.Complete)
        {
            if (receipt.Operation.Activity.Phase != Sr5RecoveryPhase.Completed
                || revision <= 0 || revision - 1 != pending.Command.WorkspaceRevision) return null;
        }
        else if (revision != entry.Runner.SavedRevision) return null;
        SessionNaturalRecoveryRules.ValidateReview(review, entry.Owner.Owner, entry.Runner.WorkspaceId.Value);
        SessionNaturalRecoveryRules.ValidateReceipt(receipt, receipt.Intent);
        return receipt;
    }

    private async Task<NativeRecoveryResolution> ResolveNaturalRecoveryAsync(CareerSocialEntry entry,
        Sr5NaturalRecoveryPending pending, Func<bool> current, CancellationToken token, Action<NativeRecoveryStage>? stageChanged,
        Action<NativeRecoveryResolution>? readbackAccepted, SessionNaturalRecoveryReceipt? acknowledged = null)
    {
        var unknown = new NativeRecoveryResolution(entry, new(Sr5RecoveryOutcome.Unknown), true);
        SessionNaturalRecoveryReceipt? liveReceipt = null;
        if (!current() || !RecoveryIdentityCurrent(entry) || token.IsCancellationRequested) return unknown;
        try
        {
            // Feedback must not interrupt the original lookup or its readback.
            // A callback can also cancel the page or change the selection.
            bool Report(NativeRecoveryStage stage)
            {
                if (stageChanged is null) return true;
                try { stageChanged(stage); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { }
                return !token.IsCancellationRequested && current() && RecoveryIdentityCurrent(entry);
            }

            if (!Report(NativeRecoveryStage.CheckingOriginalResult)) return unknown;
            var result = await Task.Run(() =>
            {
                bool Admit(IOwnerContextLease lease) => current() && !token.IsCancellationRequested
                    && pending.Matches(entry.Owner, entry.Runner.WorkspaceId)
                    && pending.SameOriginal(_naturalRecoveryJournal!.Read(entry.Owner, entry.Runner.WorkspaceId));
                if (pending.SessionReview is not null)
                    return WithRecoveryOwner(entry, false, lease =>
                    {
                        if (!Admit(lease)) return new Sr5RecoveryResult(Sr5RecoveryOutcome.Conflict);
                        if (acknowledged is not null && RecoverySelectionCurrent(entry, true))
                    {
                        liveReceipt = acknowledged;
                        return new Sr5RecoveryResult(Sr5RecoveryOutcome.Recovered, acknowledged.Operation);
                    }
                    var original = _sessionRecovery?.Recover(entry.Owner, lease, entry.Runner.WorkspaceId.Value, pending.Command.Request.OperationId);
                        if (original?.Failure is not null || original?.Payload is not { } receipt
                            || SessionPlayEncoding.Digest(receipt.Intent.Review) != SessionPlayEncoding.Digest(pending.SessionReview)
                            || receipt.Intent.Command != pending.Command) return new Sr5RecoveryResult(Sr5RecoveryOutcome.Unknown);
                        liveReceipt = receipt;
                        return new Sr5RecoveryResult(Sr5RecoveryOutcome.Recovered, receipt.Operation);
                    });
                return WithCanonicalRecoveryOwner(entry, false, current, Admit,
                    () => _naturalRecovery!.Recover(entry.Owner.Owner, pending.Command.Request.WorkspaceId,
                        pending.Command.Request.OperationId, pending.CommandDigest));
            });
            if (!current() || !RecoveryIdentityCurrent(entry) || token.IsCancellationRequested) return unknown;
            bool saved = result.Outcome is Sr5RecoveryOutcome.Applied or Sr5RecoveryOutcome.Recovered
                && result.Operation is { } operation && operation.Command == pending.Command
                && operation.CommandDigest == pending.CommandDigest && Tx.ValidActivity(operation.Activity)
                && operation.Activity.Phase != Sr5RecoveryPhase.RollUnresolved;
            if ((!saved && (pending.SessionReview is not null || result.Outcome != Sr5RecoveryOutcome.NotFound))
                || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).CanReloadSavedSr5()) return unknown with { Result = result };
            // Report on the awaiting UI continuation, after the owner lease has been released.
            // A matched original operation permits refresh, not success; full readback below still decides that.
            if (saved && !Report(NativeRecoveryStage.RefreshingRunner)) return unknown;
            // Reserve, Start and a settled Roll update the recovery history at the
            // same saved revision. Keep the runner selected while the page reloads
            // that history. Complete and Cancel still require the new revision.
            var fresh = entry;
            bool historyOnly = saved && liveReceipt is not null
                && pending.Command.WorkspaceRevision == entry.Runner.SavedRevision
                && liveReceipt.Operation.RecordedRevision == entry.Runner.SavedRevision
                && (pending.Command.Request.Action, liveReceipt.Operation.Activity.Phase) is
                    (Sr5RecoveryAction.Reserve, Sr5RecoveryPhase.Reserved)
                    or (Sr5RecoveryAction.Start, Sr5RecoveryPhase.Started)
                    or (Sr5RecoveryAction.Roll, Sr5RecoveryPhase.Rolled);
            if (!historyOnly)
            {
                // Complete advances the selected runner. Stage its overview and
                // initial section together before synchronizing the shell, so the
                // page never treats a partial refresh as a new selection.
                bool completing = saved && pending.Command.Request.Action == Sr5RecoveryAction.Complete;
                if (completing)
                    await refresh.LoadBeforeShellSyncAsync(entry.Owner, entry.Runner.WorkspaceId, token);
                else
                    await refresh.LoadAsync(entry.Owner, entry.Runner.WorkspaceId, token);
                if (!current() || token.IsCancellationRequested || !RecoveryIdentityCurrent(entry)
                    || CaptureNaturalRecoveryEntry() is not { } reloaded) return unknown;
                fresh = reloaded;
                if (completing) await SyncShellAsync(token);
                else await RefreshShellAfterPresenterSyncAsync(token);
            }
            if (!current() || token.IsCancellationRequested || !IsNaturalRecoveryEntryCurrent(fresh) || !RecoveryIdentityCurrent(entry)) return unknown;
            // The refreshed runner must be this completion's direct successor.
            // A later save with identical wounds cannot acknowledge this response.
            bool directReceipt = acknowledged is not null && ReferenceEquals(liveReceipt, acknowledged);
            if (directReceipt && pending.Command.Request.Action == Sr5RecoveryAction.Complete
                && fresh.Runner.SavedRevision != acknowledged?.Operation.RecordedRevision) return unknown;
            Sr5SessionRecoveryView? verifiedReadback = null;
            var cleared = await Task.Run(() => WithRecoveryOwner(fresh, true, lease =>
            {
                bool OriginalCurrent() => current() && !token.IsCancellationRequested
                    && RecoverySelectionCurrent(fresh, true) && pending.Matches(fresh.Owner, fresh.Runner.WorkspaceId)
                    && pending.SameOriginal(_naturalRecoveryJournal!.Read(fresh.Owner, fresh.Runner.WorkspaceId));
                if (!OriginalCurrent()) return false;
                if (pending.SessionReview is not null)
                {
                    if (liveReceipt is null) return false;
                    // 5485 Cancel preserves the exact reviewed live damage and acknowledges unchanged canonical wounds.
                    var expectedLive = pending.Command.Request.Action == Sr5RecoveryAction.Cancel
                        ? pending.SessionReview.Condition.Current : liveReceipt.Condition;
                    var readback = directReceipt
                        ? _sessionRecovery!.ReadAcknowledged(fresh.Owner, lease, fresh.Runner.WorkspaceId.Value,
                            pending.Command.Request.OperationId, SessionPlayEncoding.Digest(liveReceipt))
                        : ReadRecoverySession(fresh, lease);
                    if (!RecoveryReadbackMatches(fresh, readback, liveReceipt.Condition, expectedLive)) return false;
                    verifiedReadback = readback;
                }
                else
                {
                    // Legacy commands retain their canonical recovery route. If Play now exists,
                    // its current continuation must also be readable before native success.
                    var continued = ReadRecoverySession(fresh, lease);
                    if (continued.HasJournal && (continued.Blocker is not null || continued.Live is null
                        || continued.Live != continued.Canonical || continued.CanonicalRevision != fresh.Runner.SavedRevision)) return false;
                }
                if (!OriginalCurrent()) return false;
                _naturalRecoveryJournal!.ClearResolved(pending); return true;
            }));
            if (!cleared || !current() || !IsNaturalRecoveryEntryCurrent(fresh) || token.IsCancellationRequested) return unknown;
            NativeRecoveryScreen? prepared = null;
            NativeRecoveryPlanFailure? failure = null;
            // Complete advances the runner. Only lend the readback after the
            // presenter's reload and verification of the exact successor. Later
            // revisions, Cancel and canonical recovery keep their own reload.
            bool completed = saved && pending.Command.Request.Action == Sr5RecoveryAction.Complete
                && liveReceipt?.Operation is { Activity.Phase: Sr5RecoveryPhase.Completed } completion
                && completion.RecordedRevision == fresh.Runner.SavedRevision
                && completion.RecordedRevision > 0
                && pending.Command.WorkspaceRevision == completion.RecordedRevision - 1;
            if ((historyOnly || completed) && verifiedReadback is not null)
            {
                // A failed progress display says nothing about which actions are
                // available. Check the selection again before requesting a fresh plan.
                try { readbackAccepted?.Invoke(new(fresh, result, false)); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { }
                if (token.IsCancellationRequested || !current() || !RecoveryIdentityCurrent(entry)
                    || !IsNaturalRecoveryEntryCurrent(fresh)) return unknown;
                try
                {
                    // Planning acquires a fresh lease inside this activation gate.
                    prepared = await LoadNaturalRecoveryWithinActivationAsync(fresh, current, token,
                        verifiedReadback, reason => failure = reason);
                    if (prepared is null) failure ??= NativeRecoveryPlanFailure.Unavailable;
                }
                catch (OperationCanceledException)
                {
                    // A reader can stop independently of the page's lifetime.
                    // Page cancellation and selection changes are checked below.
                    failure = NativeRecoveryPlanFailure.Interrupted;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    failure = NativeRecoveryPlanFailure.ReadFailed;
                }
                // A failed plan cannot revoke the accepted acknowledgement. A later
                // explicit reload must start with fresh owner and session checks.
                if (!current() || !IsNaturalRecoveryEntryCurrent(fresh) || token.IsCancellationRequested) return unknown;
            }
            // The exact receipt and condition matched and the journal was
            // cleared. A view subscriber cannot make that operation pending.
            try { NotifyChanged(); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Keep the freshly admitted screen or its actual load failure.
                // A subscriber may have navigated away. Recheck before returning.
            }
            if (token.IsCancellationRequested || !current() || !RecoveryIdentityCurrent(entry)
                || !IsNaturalRecoveryEntryCurrent(fresh)) return unknown;
            return new(fresh, result, false, prepared, failure);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return unknown with { OriginalResultUnavailable = pending.SessionReview is not null
                && pending.Command.Request.Action == Sr5RecoveryAction.Reserve };
        }
    }
    internal bool IsNaturalRecoverySelectionCurrent(CareerSocialEntry entry) => RecoveryIdentityCurrent(entry);

    private bool RecoveryReadbackMatches(CareerSocialEntry fresh, IOwnerContextLease lease, SessionPlayConditionState5412 expected,
        SessionPlayConditionState5412? expectedLive = null, SessionPlayAmmunition? expectedAmmunition = null)
        => RecoveryReadbackMatches(fresh, ReadRecoverySession(fresh, lease), expected, expectedLive, expectedAmmunition);

    private static bool RecoveryReadbackMatches(CareerSocialEntry fresh, Sr5SessionRecoveryView readback, SessionPlayConditionState5412 expected,
        SessionPlayConditionState5412? expectedLive = null, SessionPlayAmmunition? expectedAmmunition = null)
    {
        return readback.HasJournal && readback.Blocker is null && readback.Live == (expectedLive ?? expected) && readback.Canonical == expected
            && readback.CanonicalRevision == fresh.Runner.SavedRevision
            && (expectedAmmunition is null || !readback.AmmunitionCheckpointPending
                && SessionAmmunitionSettlementRules5712.SameQuantities(readback.CanonicalAmmunition, expectedAmmunition)
                && SessionAmmunitionSettlementRules5712.SameQuantities(readback.LiveAmmunition, expectedAmmunition));
    }

    private static bool ConditionTransferReadbackMatches10984(CareerSocialEntry fresh, Sr5SessionRecoveryView readback, SessionConditionTransferReview review)
    {
        if (review.AiCondition is not { } ai)
            return RecoveryReadbackMatches(fresh, readback, review.Condition!.Current, expectedAmmunition: review.Ammunition?.After);
        return readback.HasJournal && readback.Blocker is null && readback.CanonicalRevision == fresh.Runner.SavedRevision
            && readback.LiveAi == ai.Current && readback.CanonicalAi == ai.Current;
    }

    internal void DiscardConditionTransferReview(NativeConditionTransferReview review) => _conditionTransferReviews.Remove(review);
    internal Task<NativeConditionTransferReview?> PreviewRecoveryConditionTransferAsync(NativeRecoveryScreen screen,
        Func<bool> current, CancellationToken token) => WithWorkspaceActivationGateAsync<NativeConditionTransferReview?>(async () =>
    {
        if (!current() || !RecoveryScreenCurrent(screen) || screen.Pending is not null || screen.TransferPending is not null
            || screen.Session is not { NeedsTransfer: true, Blocker: null } || _sessionRecovery is null) return null;
        string operationId = Guid.NewGuid().ToString("D");
        var result = await Task.Run(() => WithRecoveryOwner(screen.Entry, true, lease =>
        {
            if (!current() || _naturalRecoveryJournal!.Read(screen.Entry.Owner, screen.Entry.Runner.WorkspaceId) is not null
                || _naturalRecoveryJournal.ReadTransfer(screen.Entry.Owner, screen.Entry.Runner.WorkspaceId) is not null) return null;
            var review = _sessionRecovery.ReviewTransfer(screen.Entry.Owner, lease, screen.Entry.Runner.WorkspaceId.Value, operationId);
            return review.Failure is null ? review.Payload : null;
        }), token);
        if (!current() || token.IsCancellationRequested || !RecoveryScreenCurrent(screen) || result is null
            || result.OwnerId != screen.Entry.Owner.Owner.NormalizedValue || result.CharacterId != screen.Entry.Runner.WorkspaceId.Value
            || result.OperationId != operationId || result.Canonical.SavedRevision != screen.Entry.Runner.SavedRevision
            || result.Condition?.Current != screen.Session.Live || result.AiCondition?.Current != screen.Session.LiveAi) return null;
        var issued = new NativeConditionTransferReview(screen, result); _conditionTransferReviews.Add(issued, new()); return issued;
    }, token);

    internal Task<NativeConditionTransferResolution?> ConfirmRecoveryConditionTransferAsync(NativeConditionTransferReview review,
        Func<bool> current, CancellationToken token, Action<NativeRecoveryStage>? stageChanged = null,
        Func<NativeConditionTransferRefresh, bool>? refreshDisplay = null)
        => WithWorkspaceActivationGateAsync<NativeConditionTransferResolution?>(async () =>
    {
        if (!current() || !RecoveryScreenCurrent(review.Screen) || !_conditionTransferReviews.TryGetValue(review, out _)) return null;
        token.ThrowIfCancellationRequested(); _conditionTransferReviews.Remove(review);
        var entry = review.Screen.Entry;
        var pending = new Sr5ConditionTransferPending(review.Review, entry.Owner.Owner.IsLocalSingleUser);
        try
        {
            await Task.Run(() => WithRecoveryOwner(entry, true, lease =>
            {
                token.ThrowIfCancellationRequested(); if (!current()) return false;
                _naturalRecoveryJournal!.CreateTransfer(pending); return true;
            }), token);
        }
        catch (Sr5ConditionTransferNotDispatchedException)
        {
            return new(entry, true) { NotDispatched = true };
        }
        if (!current() || !IsNaturalRecoveryEntryCurrent(entry) || token.IsCancellationRequested) return new(entry, true);
        try
        {
            await Task.Run(() => WithRecoveryOwner(entry, true, lease =>
            {
                token.ThrowIfCancellationRequested();
                if (!current() || !pending.SameOriginal(_naturalRecoveryJournal!.ReadTransfer(entry.Owner, entry.Runner.WorkspaceId))) return false;
                _sessionRecovery!.Transfer(entry.Owner, lease, pending.Review); return true;
            }));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
        if (!current() || !RecoveryIdentityCurrent(entry) || token.IsCancellationRequested) return new(entry, true);
        return await ResolveRecoveryConditionTransferAsync(entry, pending, current, token, stageChanged, refreshDisplay);
    }, token);

    internal Task<NativeConditionTransferResolution?> RecoverRecoveryConditionTransferAsync(NativeRecoveryScreen screen,
        Func<bool> current, CancellationToken token, Action<NativeRecoveryStage>? stageChanged = null,
        Func<NativeConditionTransferRefresh, bool>? refreshDisplay = null)
        => WithWorkspaceActivationGateAsync<NativeConditionTransferResolution?>(async () =>
    {
        if (!current() || !RecoveryScreenCurrent(screen) || screen.TransferPending is not { } pending) return null;
        return await ResolveRecoveryConditionTransferAsync(screen.Entry, pending, current, token, stageChanged, refreshDisplay);
    }, token);

    internal Task<NativeTransferDismissal> DismissUnpublishedConditionTransferAsync(NativeRecoveryScreen screen,
        Func<bool> current, CancellationToken token) => WithWorkspaceActivationGateAsync<NativeTransferDismissal>(async () =>
    {
        if (!current() || !RecoveryScreenCurrent(screen) || screen.Pending is not null
            || screen.TransferPending is not { IsValid: true } pending) return NativeTransferDismissal.Refused;
        var entry = screen.Entry;
        if (pending.Review.Canonical.SavedRevision != entry.Runner.SavedRevision) return NativeTransferDismissal.Refused;
        try
        {
            return await Task.Run(() => WithRecoveryOwner(entry, true, lease =>
            {
                bool OriginalCurrent() => current() && !token.IsCancellationRequested && RecoveryScreenCurrent(screen)
                    && pending.Matches(entry.Owner, entry.Runner.WorkspaceId)
                    && pending.SameOriginal(_naturalRecoveryJournal!.ReadTransfer(entry.Owner, entry.Runner.WorkspaceId))
                    && _naturalRecoveryJournal.Read(entry.Owner, entry.Runner.WorkspaceId) is null;
                if (!OriginalCurrent()) return NativeTransferDismissal.Refused;
                var proof = _sessionRecovery?.InspectUnpublishedTransfer(entry.Owner, lease, pending.Review);
                if (proof is not { IsImplemented: true, Failure: null, Payload: { } absent }
                    || absent.OperationId != pending.Review.OperationId || absent.ReviewDigest != pending.Review.Digest
                    || !OriginalCurrent()) return NativeTransferDismissal.Refused;
                // Clear only the exact phone review. Neither the live operation
                // ledger nor the saved runner is changed or redispatched.
                try
                {
                    _naturalRecoveryJournal!.ClearTransfer(pending);
                    return NativeTransferDismissal.Dismissed;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // A directory sync can fail after deletion. Only a fresh
                    // read can say whether the phone still has this review.
                    return NativeTransferDismissal.CleanupUnconfirmed;
                }
            }), token);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return NativeTransferDismissal.Refused; }
    }, token);

    // A credential refresh can overlap either check after the one confirmed
    // save. Wait off the UI thread for one lease on the same account revision.
    // The local intent, dispatch and any subsequent UI refresh stay outside it.
    private Task<T> CheckTransferResultAsync<T>(CareerSocialEntry entry, Func<T> check, CancellationToken token)
        => _damageJournalOwnerAccessor is AndroidAccountOwnerContextAccessor android
            ? android.RunSingleLeaseSaveStepAsync(entry.Owner, check, token)
            : Task.Run(check, token);

    private async Task<NativeConditionTransferResolution> ResolveRecoveryConditionTransferAsync(CareerSocialEntry entry,
        Sr5ConditionTransferPending pending, Func<bool> current, CancellationToken token,
        Action<NativeRecoveryStage>? stageChanged, Func<NativeConditionTransferRefresh, bool>? refreshDisplay)
    {
        var unknown = new NativeConditionTransferResolution(entry, true);
        if (!current() || !RecoveryIdentityCurrent(entry) || token.IsCancellationRequested) return unknown;
        try
        {
            // Keep presentation callbacks outside owner leases. A retired view
            // cannot authorize further work, even if it changed during reporting.
            bool Report(NativeRecoveryStage stage)
            {
                if (stageChanged is null) return true;
                try { stageChanged(stage); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { }
                return !token.IsCancellationRequested && current() && RecoveryIdentityCurrent(entry);
            }
            if (!Report(NativeRecoveryStage.CheckingOriginalResult)) return unknown;
            var lookup = await CheckTransferResultAsync(entry, () => WithRecoveryOwner(entry, false, lease =>
            {
                if (token.IsCancellationRequested || !current() || !pending.Matches(entry.Owner, entry.Runner.WorkspaceId)
                    || !pending.SameOriginal(_naturalRecoveryJournal!.ReadTransfer(entry.Owner, entry.Runner.WorkspaceId))) return null;
                return _sessionRecovery?.RecoverTransfer(entry.Owner, lease, entry.Runner.WorkspaceId.Value, pending.Review.OperationId);
            }), token);
            if (!current() || !RecoveryIdentityCurrent(entry) || token.IsCancellationRequested || lookup is null) return unknown;
            if (lookup is { Payload: null, Failure.Code: "condition-transfer-not-prepared" })
                return unknown with { MayInspectUnpublished = true };
            if (lookup is not { IsImplemented: true, Failure: null, Payload: { } original })
                return unknown with { IncompleteCheck = NativeTransferCheckStep.OriginalResult };
            unknown = unknown with { IncompleteCheck = NativeTransferCheckStep.MatchReview };
            if (SessionPlayEncoding.Digest(original.Canonical.Intent.Review) != SessionPlayEncoding.Digest(pending.Review))
                return unknown;
            unknown = unknown with { IncompleteCheck = NativeTransferCheckStep.RefreshRunner };
            if (_presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh
                || !CaptureAfterRunRewardBinding(entry.Runner.OwnerId).CanReloadSavedSr5()) return unknown;
            if (!Report(NativeRecoveryStage.RefreshingRunner)) return unknown;
            var beforeRefresh = State;
            await refresh.LoadBeforeShellSyncAsync(entry.Owner, entry.Runner.WorkspaceId, token);
            if (!current() || !RecoveryIdentityCurrent(entry) || token.IsCancellationRequested || CaptureNaturalRecoveryEntry() is not { } fresh) return unknown;
            // Checkpointing damage or ammunition changes neither shell commands
            // nor navigation. The presenter has already loaded the saved runner.
            // Reuse only an exact owner and roster on a direct successor. The
            // live and saved quantities must still match before clearing intent.
            if (pending.Review is { Condition: not null, AiCondition: null }
                && pending.Review.Canonical.SavedRevision == entry.Runner.SavedRevision
                && beforeRefresh.ContentRevision == entry.Runner.SavedRevision
                && beforeRefresh.SavedRevision == beforeRefresh.ContentRevision
                && original.Canonical.RecordedRevision == fresh.Runner.SavedRevision)
                await RefreshShellAfterCareerNonstructuralSaveAsync(beforeRefresh, token);
            else
                await SyncShellAsync(token);
            if (!current() || !RecoveryIdentityCurrent(entry) || !IsNaturalRecoveryEntryCurrent(fresh) || token.IsCancellationRequested) return unknown;
            unknown = unknown with { IncompleteCheck = NativeTransferCheckStep.VerifyRunner };
            // The save may have advanced the presenter before readback failed.
            // Keep the journal-only lookup on the exact refreshed successor.
            // Its revision alone cannot prove settlement or allow a resubmission.
            if (fresh.Owner == entry.Owner && fresh.Runner.SameSelection(entry.Runner)
                && original.Canonical.RecordedRevision == fresh.Runner.SavedRevision
                && pending.Review.Canonical.SavedRevision == entry.Runner.SavedRevision
                && fresh.Runner.SavedRevision - 1 == entry.Runner.SavedRevision)
                unknown = unknown with { Entry = fresh };
            Sr5SessionRecoveryView? verifiedReadback = null;
            bool cleared = await CheckTransferResultAsync(fresh, () => WithRecoveryOwner(fresh, true, lease =>
            {
                if (!current() || token.IsCancellationRequested) return false;
                var readback = ReadRecoverySession(fresh, lease);
                if (!ConditionTransferReadbackMatches10984(fresh, readback, pending.Review)
                    || token.IsCancellationRequested || !current() || !RecoverySelectionCurrent(fresh, true)) return false;
                verifiedReadback = readback;
                _naturalRecoveryJournal!.ClearTransfer(pending); return true;
            }), token);
            if (!cleared || !current() || !RecoveryIdentityCurrent(entry) || !IsNaturalRecoveryEntryCurrent(fresh) || token.IsCancellationRequested) return unknown;
            // The original transfer and readback matched and the journal was
            // cleared. A view subscriber cannot make that operation pending.
            try { NotifyChanged(); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A subscriber may have navigated away. Recheck before returning.
            }
            if (token.IsCancellationRequested || !current() || !RecoveryIdentityCurrent(entry)
                || !IsNaturalRecoveryEntryCurrent(fresh)) return unknown;
            // This one display handoff never escapes the resolving activation gate.
            // Only the exact original successor can lend its verified live read;
            // history, planning and owner admission still run afresh. Callers that
            // cannot bind now keep the ordinary fresh reload path.
            if (refreshDisplay is not null && verifiedReadback is not null
                && original.Canonical.RecordedRevision == fresh.Runner.SavedRevision
                && fresh.Runner.SavedRevision > 0
                && pending.Review.Canonical.SavedRevision == fresh.Runner.SavedRevision - 1)
            {
                try
                {
                    if (refreshDisplay(new(fresh)))
                    {
                        Sr5RecoveryActivity? outcome = null;
                        try { outcome = await LoadSavedNaturalRecoveryOutcomeWithinActivationAsync(fresh, current, token); }
                        catch (Exception ex) when (ex is not OutOfMemoryException && ex is not OperationCanceledException) { }
                        var prepared = await LoadNaturalRecoveryWithinActivationAsync(fresh, current, token, verifiedReadback);
                        if (current() && !token.IsCancellationRequested && RecoveryIdentityCurrent(entry)
                            && IsNaturalRecoveryEntryCurrent(fresh)
                            && prepared is { Pending: null, TransferPending: null } && prepared.Entry == fresh)
                            refreshDisplay(new(fresh, true, prepared, outcome));
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { }
                // Optional display failure cannot undo the settled original.
                if (token.IsCancellationRequested || !current() || !RecoveryIdentityCurrent(entry)
                    || !IsNaturalRecoveryEntryCurrent(fresh)) return unknown;
            }
            return new(fresh, false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return unknown; }
    }

}
