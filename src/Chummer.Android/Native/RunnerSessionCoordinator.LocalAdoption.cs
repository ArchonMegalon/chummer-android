using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Owners;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private readonly AndroidLocalRunnerAdoptionService? _localRunnerAdoption;
    private bool _localRunnerAdoptionRecoveryPending;
    private OwnerContextStamp? _localRunnerAdoptionRecoveryOwner;
    private NativeLocalRunnerAdoptionRecoveryState _localRunnerAdoptionRecoveryState;
    private string? _localRunnerAdoptionRecoveryNotice;

    internal bool CanAdoptLocalRunner => _localRunnerAdoption is not null
        && !_localRunnerAdoptionRecoveryPending && TryCaptureWorkspaceOwner(out var owner)
        && owner is { IsValid: true } stamp && !stamp.Owner.UsesLocalSingleUserValue
        && IsWorkspaceOwnerInitialized();
    internal bool HasPendingLocalRunnerAdoption => _localRunnerAdoptionRecoveryPending;

    // Keep the safety gate closed across owner changes and in-flight reads.
    // Only the owner of the last completed check can act on its result.
    internal bool CanRetryLocalRunnerAdoption => _localRunnerAdoptionRecoveryPending
        && _localRunnerAdoptionRecoveryOwner is { } owner && IsNativePersistenceOwnerCurrent(owner);

    // Display evidence only. The existing recovery gate also blocks unreadable
    // state, and must not be replaced with a PendingTransfer-only check.
    internal NativeLocalRunnerAdoptionRecoveryState LocalRunnerAdoptionRecoveryState
        => !_localRunnerAdoptionRecoveryPending ? NativeLocalRunnerAdoptionRecoveryState.None
            : IsNativePersistenceOwnerCurrent(_localRunnerAdoptionRecoveryOwner)
                ? _localRunnerAdoptionRecoveryState : NativeLocalRunnerAdoptionRecoveryState.Unavailable;

    private async Task<bool> RecoverLocalRunnerAdoptionsAsync(CancellationToken ct)
    {
        if (_localRunnerAdoption is null) return true;
        _localRunnerAdoptionRecoveryOwner = null;
        _localRunnerAdoptionRecoveryState = NativeLocalRunnerAdoptionRecoveryState.Unavailable;
        ClearLocalRunnerAdoptionRecoveryNotice();
        if (!TryCaptureWorkspaceOwner(out var owner) || owner is null) return false;
        NativeLocalRunnerAdoptionRecoveryState recovery;
        try
        {
            recovery = await _localRunnerAdoption.RecoverPendingStateAsync(owner.Value, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidOperationException or System.Text.Json.JsonException)
        {
            recovery = NativeLocalRunnerAdoptionRecoveryState.Unavailable;
        }
        // A completed read for an old epoch cannot admit the current owner's startup.
        if (!IsNativePersistenceOwnerCurrent(owner.Value))
            recovery = NativeLocalRunnerAdoptionRecoveryState.Unavailable;
        _localRunnerAdoptionRecoveryState = recovery;
        _localRunnerAdoptionRecoveryPending = recovery != NativeLocalRunnerAdoptionRecoveryState.None;
        _localRunnerAdoptionRecoveryOwner = owner;
        ShowLocalRunnerAdoptionRecoveryNotice();
        return !_localRunnerAdoptionRecoveryPending;
    }

    private void ClearLocalRunnerAdoptionRecoveryNotice()
    {
        if (_localRunnerAdoptionRecoveryNotice is not null && ReferenceEquals(_notice, _localRunnerAdoptionRecoveryNotice))
            _notice = null;
        _localRunnerAdoptionRecoveryNotice = null;
    }

    private void ShowLocalRunnerAdoptionRecoveryNotice()
    {
        ClearLocalRunnerAdoptionRecoveryNotice();
        if (LocalRunnerAdoptionRecoveryState != NativeLocalRunnerAdoptionRecoveryState.PendingTransfer) return;
        _notice = _localRunnerAdoptionRecoveryNotice = new string(PhoneStrings.Get("LocalRunnerAdoptionPending",
            "Your original runner is safe. Resume the move to your account.").AsSpan());
    }

    internal async Task RetryLocalRunnerAdoptionsAsync(CancellationToken ct = default)
    {
        var pendingOwner = LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.PendingTransfer
            ? _localRunnerAdoptionRecoveryOwner : null;
        _workspaceOwnerInitializationPending = !await InitializeWorkspaceOwnerAsync(ct);
        if (!_workspaceOwnerInitializationPending && pendingOwner is not null && IsNativePersistenceOwnerCurrent(pendingOwner))
            _notice = PhoneStrings.Get("LocalRunnerAdoptionRecovered", "Your runners are ready.");
        NotifyChanged();
    }

    internal async Task<IReadOnlyList<NativeLocalRunnerCandidate>> ListLocalRunnerCandidatesAsync(CancellationToken ct)
    {
        if (!CanAdoptLocalRunner || !TryCaptureWorkspaceOwner(out var owner) || owner is null)
            return [];
        try
        {
            var result = await _localRunnerAdoption!.ListAsync(owner.Value, ct);
            ct.ThrowIfCancellationRequested();
            return IsLocalRunnerAdoptionOwnerCurrent(owner.Value) ? result : [];
        }
        catch (Exception error) when ((error is IOException or InvalidOperationException or UnauthorizedAccessException)
            && !IsNativePersistenceOwnerCurrent(owner.Value))
        {
            ct.ThrowIfCancellationRequested();
            return [];
        }
    }

    internal bool IsLocalRunnerAdoptionOwnerCurrent(OwnerContextStamp owner)
        => CanAdoptLocalRunner && IsNativePersistenceOwnerCurrent(owner);

    internal async Task<NativeLocalRunnerAdoptionCheck> CheckLocalRunnerAdoptionAsync(
        NativeLocalRunnerCandidate candidate, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsLocalRunnerAdoptionOwnerCurrent(candidate.Owner))
            return new(NativeLocalRunnerAdoptionAvailability.Suppressed);
        NativeLocalRunnerAdoptionCheck result;
        try { result = await _localRunnerAdoption!.CheckAsync(candidate.Owner, candidate.WorkspaceId, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidOperationException or System.Text.Json.JsonException)
        { result = new(NativeLocalRunnerAdoptionAvailability.Unavailable); }
        ct.ThrowIfCancellationRequested();
        return IsLocalRunnerAdoptionOwnerCurrent(candidate.Owner) ? result
            : new(NativeLocalRunnerAdoptionAvailability.Suppressed);
    }

    internal Task<NativeLocalRunnerAdoptionReview?> ReviewLocalRunnerAdoptionAsync(
        NativeLocalRunnerCandidate candidate, CancellationToken ct = default)
        => CanAdoptLocalRunner && IsNativePersistenceOwnerCurrent(candidate.Owner)
            ? _localRunnerAdoption!.ReviewAsync(candidate.Owner, candidate.WorkspaceId, ct)
            : Task.FromResult<NativeLocalRunnerAdoptionReview?>(null);

    internal Task<bool> ConfirmLocalRunnerAdoptionAsync(NativeLocalRunnerAdoptionReview review,
        bool explicitlyConfirmed, CancellationToken ct = default)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            if (!explicitlyConfirmed || !CanAdoptLocalRunner || !IsNativePersistenceOwnerCurrent(review.Owner)) return false;
            var result = await _localRunnerAdoption!.ConfirmAsync(review.Owner, review, true, ct);
            if (result.Outcome == WorkspaceLocalAdoptionOutcome.RecoveryRequired)
            {
                _localRunnerAdoptionRecoveryOwner = review.Owner;
                _localRunnerAdoptionRecoveryState = AndroidLocalRunnerAdoptionService.RecoveryStateFor(
                    result, review.Owner, review.Core.WorkspaceId, review.Core.OperationId);
                _localRunnerAdoptionRecoveryPending = true;
                _workspaceOwnerInitializationPending = true;
                ShowLocalRunnerAdoptionRecoveryNotice();
                NotifyChanged();
                return false;
            }
            if (result.Outcome is not (WorkspaceLocalAdoptionOutcome.Applied or WorkspaceLocalAdoptionOutcome.Recovered)
                || !IsNativePersistenceOwnerCurrent(review.Owner)) return false;
            // The claim and all private book placements are complete. Refresh
            // the actual account roster before activating the same workspace.
            // Do not import XML, manufacture a restore receipt or generate a book.
            // The account owns the runner now. Complete roster refresh even when the
            // page closes, and suppress activation requested by the departed page.
            await _shellPresenter.InitializeAsync(CancellationToken.None);
            if (!IsNativePersistenceOwnerCurrent(review.Owner)) return false;
            await _presenter.InitializeAsync(CancellationToken.None);
            if (!IsWorkspaceOwnerInitialized() || !IsNativePersistenceOwnerCurrent(review.Owner)) return false;
            if (ct.IsCancellationRequested)
            {
                NotifyChanged();
                return false;
            }
            AdvanceAfterRunRewardSelection();
            await _presenter.SwitchWorkspaceAsync(review.Core.WorkspaceId, CancellationToken.None);
            if (!IsNativePersistenceOwnerCurrent(review.Owner)) return false;
            await SyncShellAsync(CancellationToken.None);
            if (!IsNativePersistenceOwnerCurrent(review.Owner)) return false;
            RestorePlayState();
            _notice = PhoneStrings.Get("LocalRunnerAdoptionComplete",
                "Runner and book transferred to this account on this device.");
            NotifyChanged();
            return IsNativePersistenceOwnerCurrent(review.Owner) && WorkspaceIsActive(State, review.Core.WorkspaceId);
        }, ct);
}
