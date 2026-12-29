using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Workspaces;
using Microsoft.Maui.ApplicationModel;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private ICharacterCareerSpecializationService? _careerSpecialization;
    private Sr5CareerSpecializationJournal? _specializationJournal;
    private NativeDurableSaveNotice? _specializationAcknowledgement;
    private const string SpecializationAcknowledgedNotice = "Skill specialization result acknowledged.";

    internal async Task NotifySpecializationAcknowledgedAsync(Sr5CareerSpecializationDurableCoordinator authority)
    {
        if (!authority.IsCurrent) return;
        var entry = await Task.Run(() => authority.Journal.TryRead(out var saved, out _) ? saved : null);
        if (!authority.IsCurrent || entry is not { Phase: SpecializationJournalPhase.Acknowledged }
            || State.DisplayOwnerContext is not { } owner || State.WorkspaceId is not { } workspace
            || entry.Command.Request.WorkspaceId != workspace) return;
        var acknowledgement = new NativeDurableSaveNotice(workspace, State.SavedRevision) { OriginalOwner = owner };
        if (!acknowledgement.Matches(State)) return;
        _specializationAcknowledgement = acknowledgement;
        _notice = SpecializationAcknowledgedNotice;
        NotifyChanged();
    }

    private void RetireSpecializationAcknowledgementNotice()
    {
        // Career availability probes may publish and then clear an error without
        // changing the saved runner. Errors still take priority in page feedback;
        // retire this result only when its owner/workspace/revisions change.
        if (_specializationAcknowledgement is not { } acknowledgement
            || acknowledgement.Matches(State with { Error = null })) return;
        _specializationAcknowledgement = null;
        if (_notice == SpecializationAcknowledgedNotice) _notice = null;
    }

    internal Sr5CareerSpecializationDurableCoordinator? CreateSpecializationCoordinator()
    {
        if (_careerSpecialization is null || _specializationJournal is null || State.DisplayOwnerContext is not { IsValid: true } owner
            || State.WorkspaceId is not { } workspace || !IsCareerQualityOwnerCurrent(owner, workspace)) return null;
        return new(_careerSpecialization, new SpecializationNativeHost(this),
            _specializationJournal.ForRunner(owner, workspace), owner, workspace);
    }

    private sealed class SpecializationNativeHost(RunnerSessionCoordinator coordinator) : ISpecializationNativeHost
    {
        public Sr5CareerRunnerBinding Binding => new RunnerSessionSr5CareerSpecializationPresenter(coordinator).Binding;
        public long RunnerSelectionGeneration => coordinator.RunnerSelectionGeneration;
        public Guid LocalOwnerId => new PreferencesSr5CareerCheckpointOwnerAuthority().CurrentOwnerId;
        public OwnerContextStamp? DisplayOwner => coordinator.State.DisplayOwnerContext;
        public bool TryAcquire(OwnerContextStamp expected, CharacterWorkspaceId workspace, out IDisposable? lease)
        {
            bool acquired = coordinator.TryAcquireDamageJournalOwner(expected, workspace, out var ownerLease);
            lease = ownerLease; return acquired;
        }
        public Task RefreshAsync(CharacterWorkspaceId workspace, OwnerContextStamp owner, long selection, CancellationToken token)
            => MainThread.InvokeOnMainThreadAsync(async () =>
            {
                if (RunnerSelectionGeneration != selection || !coordinator.IsCareerQualityOwnerCurrent(owner, workspace))
                    throw new InvalidOperationException("Reopen the original runner to view this result.");
                await coordinator._presenter.LoadAsync(workspace, token);
                if (RunnerSelectionGeneration != selection || !coordinator.IsCareerNavigationOwnerCurrent(owner)
                    || coordinator.State.WorkspaceId != workspace)
                    throw new InvalidOperationException("The runner changed while loading the saved result.");
                await coordinator.SyncShellAsync(token);
                if (RunnerSelectionGeneration == selection && coordinator.IsCareerNavigationOwnerCurrent(owner)
                    && coordinator.State.WorkspaceId == workspace)
                    coordinator.NotifyChanged();
            });
    }
}
