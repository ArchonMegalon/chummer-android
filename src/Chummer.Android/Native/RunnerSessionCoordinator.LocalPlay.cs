using Chummer.Application.Content;
using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    // Optional Root constructor wiring. Absence never supplies a successful fake session.
    private readonly ISessionClient? _localPlayClient;
    private readonly Sr5LocalPlayJournal? _localPlayJournal;
    private readonly IActiveRuntimeStatusService? _localPlayRuntime;
    private readonly SemaphoreSlim _localPlayMutations = new(1, 1);
    private sealed record LocalPlayRuntimeObservation(OwnerContextStamp Owner, string Fingerprint);
    private LocalPlayRuntimeObservation? _localPlayObservedRuntime;

    internal const string LocalPlayContextUnavailableBlock = "Open the current runner's Career screen, then reopen Local play.";
    internal const string LocalPlayRecoveryUnknownBlock = "Play changes are paused until saved actions can be checked. Reload current local play to check again. Read-only Play remains available.";
    internal const string ConditionSavePendingPlayBlock = "An earlier Play save needs checking. Choose Review or recover saved Play changes, then Check original Play save result. Read-only Play remains available.";
    internal const string NaturalRecoveryPendingPlayBlock = "A natural recovery action needs checking. Choose Review or recover saved Play changes, then check the original result on the recovery page. Read-only Play remains available.";
    internal const string RccSetupPendingPlayBlock = "An earlier RCC setup needs checking. Open RCC setup or recover original outcome. Read-only Play remains available.";
    internal const string PendingPlayReadOnlyNotice = "Play changes remain paused until this original action is resolved. Read-only Play remains available.";

    // Reads use the current owner and workspace only; another runner's pending file cannot block this one.
    internal Task<string?> ReadLocalPlayRecoveryBlockAsync(Sr5LocalPlayContext context, CancellationToken token)
    {
        string? Read()
        {
            if (_naturalRecoveryJournal is null && _rccJournal is null) return null;
            if (_damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor owners) return LocalPlayContextUnavailableBlock;
            if (!owners.TryAcquire(context.Owner, out var lease))
                return owners.Capture() == context.Owner ? LocalPlayRecoveryUnknownBlock : LocalPlayContextUnavailableBlock;
            using (lease)
            {
                if (lease.Stamp != context.Owner || !IsNativePersistenceOwnerCurrent(context.Owner)) return LocalPlayContextUnavailableBlock;
                try
                {
                    if (_rccJournal?.ReadPending(context.Owner.Owner.NormalizedValue, context.CharacterId) is not null)
                        return RccSetupPendingPlayBlock;
                    if (_naturalRecoveryJournal?.Read(context.Owner, new(context.CharacterId)) is not null)
                        return NaturalRecoveryPendingPlayBlock;
                    return _naturalRecoveryJournal?.ReadTransfer(context.Owner, new(context.CharacterId)) is not null
                        ? ConditionSavePendingPlayBlock : null;
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException)
                { return LocalPlayRecoveryUnknownBlock; }
            }
        }

        // This is a cancellable read only: wait out a short credential writer,
        // then acquire the exact original stamp. Never carry read admission or
        // its lease into the mutation below, or substitute a later owner.
        return _damageJournalOwnerAccessor is AndroidAccountOwnerContextAccessor androidOwner
            ? androidOwner.RunReadAsync(context.Owner, Read, token)
            : Task.Run(Read, token);
    }

    // Every Native Play write (including resuming an original) enters the same gate as
    // pending creation, Core dispatch and original readback/clearance. No lease spans await.
    internal Task<string?> RunLocalPlayMutationAsync(Sr5LocalPlayContext context, Func<bool> current,
        Func<Task> action, CancellationToken token)
        => WithWorkspaceActivationGateAsync<string?>(async () =>
        {
            if (!current() || CaptureLocalPlayContext(context.Appearance) != context) return LocalPlayContextUnavailableBlock;
            var blocker = await ReadLocalPlayRecoveryBlockAsync(context, token);
            if (blocker is not null) return blocker;
            if (!current() || CaptureLocalPlayContext(context.Appearance) != context) return LocalPlayContextUnavailableBlock;
            await action();
            return null;
        }, token);

    internal Sr5LocalPlayContext? CaptureLocalPlayContext(long appearance)
    {
        try
        {
            var state = State;
            if (_disposed || state.WorkspaceId is not { } workspace || state.DisplayOwnerContext is not { IsValid: true } owner
                || _shellPresenter.State.OwnerContext != owner || !IsNativePersistenceOwnerCurrent(owner)
                || !Sr5CareerWizardCatalog.IsSr5CareerRunner(state.Profile?.Created == true, state.Rules?.GameEdition)) return null;
            // Fast UI admission. Profile/filesystem work is refreshed off-thread at each command boundary.
            var runtime = Volatile.Read(ref _localPlayObservedRuntime);
            long selection;
            lock (_afterRunRewardSelectionGate)
            {
                ObserveAfterRunRewardWorkspaceLocked(state.WorkspaceId);
                selection = _afterRunRewardSelectionGeneration;
            }
            if (!ReferenceEquals(state, State) || !IsNativePersistenceOwnerCurrent(owner)) return null;
            return new(owner, workspace.Value, state.ContentRevision, runtime is { } observed && observed.Owner == owner ? observed.Fingerprint : "", selection, appearance,
                !state.IsBusy && state.Error is null && !state.IsDirty && state.ConflictState is null
                && state.ContentRevision > 0 && state.SavedRevision == state.ContentRevision);
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        { return null; }
    }

    // Non-authoritative, already-published view state only. Loading feedback
    // must keep repainting while Core holds an owner lease. All action/review
    // paths still use CaptureLocalPlayContext and their existing authority gates.
    internal readonly record struct LocalPlayOpeningView(
        OwnerContextStamp Owner, string CharacterId, long Revision, long SelectionGeneration);

    internal LocalPlayOpeningView? CaptureLocalPlayOpeningView(AndroidAccountLinkSnapshot account)
    {
        long selection = Volatile.Read(ref _afterRunRewardSelectionGeneration);
        var state = _presenter.State;
        if (_disposed || _account.Snapshot != account || state.WorkspaceId is not { } workspace
            || state.DisplayOwnerContext is not { IsValid: true } owner || state.Session.OwnerContext != owner
            || _shellPresenter.State.OwnerContext != owner
            || selection != Volatile.Read(ref _afterRunRewardSelectionGeneration)) return null;
        return new(owner, workspace.Value, state.ContentRevision, selection);
    }

    internal bool IsLocalPlayOpeningViewCurrent(Sr5LocalPlayContext context,
        AndroidAccountLinkSnapshot account)
        => CaptureLocalPlayOpeningView(account) == new LocalPlayOpeningView(
            context.Owner, context.CharacterId, context.Revision, context.SelectionGeneration);

    internal async Task<Chummer.Application.Characters.CharacterArmorResistanceDisplay?> ReadLocalPlayArmorResistanceDisplayAsync(
        Sr5LocalPlayContext context, CancellationToken cancellationToken)
    {
        if (CaptureLocalPlayContext(context.Appearance) != context || _careerGearEquipmentService is null) return null;
        var display = await Task.Run(() => _careerGearEquipmentService.ReadArmorResistanceDisplay(
            context.Owner, new Chummer.Contracts.Workspaces.CharacterWorkspaceId(context.CharacterId),
            context.Revision, cancellationToken), cancellationToken);
        return CaptureLocalPlayContext(context.Appearance) == context ? display : null;
    }

    internal Sr5LocalPlayPresenter? CreateLocalPlayPresenter(Func<Sr5LocalPlayContext?> capture)
        => _localPlayClient is { SupportsDurableLocalPlay: true } && _localPlayJournal is not null && _localPlayRuntime is not null
            ? new(_localPlayClient, _localPlayJournal, capture, _localPlayMutations,
                () => Task.Run(() => { if (capture() is { } context) ReadLocalPlayRuntime(context); }), ReadLocalPlayRuntime) : null;

    // Called only on a worker; InProcessSessionClient invokes the final check inside its original-owner lease.
    private bool ReadLocalPlayRuntime(Sr5LocalPlayContext context)
    {
        if (!IsNativePersistenceOwnerCurrent(context.Owner)) return false;
        var status = _localPlayRuntime?.GetActiveProfileStatus(context.Owner.Owner, "sr5");
        var fingerprint = status is { RulesetId: "sr5" } active ? active.RuntimeFingerprint : "";
        if (!IsNativePersistenceOwnerCurrent(context.Owner)) return false;
        Volatile.Write(ref _localPlayObservedRuntime, new(context.Owner, fingerprint));
        return !string.IsNullOrWhiteSpace(fingerprint) && fingerprint == context.RuntimeFingerprint;
    }
}
