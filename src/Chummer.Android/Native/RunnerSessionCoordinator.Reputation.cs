using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private ICharacterCareerReputationService? _careerReputationService;
    private Sr5CareerReputationJournal? _careerReputationJournal;

    private void InitializeCareerReputationHost(ICharacterCareerReputationService? service, Sr5CareerReputationJournal? journal)
        => (_careerReputationService, _careerReputationJournal) = (service, journal);

    public bool SupportsCareerReputationEntry
        => !_disposed && _careerReputationService is not null && _careerReputationJournal is not null;

    internal Sr5CareerReputationPhoneModel CreateCareerReputationModel(ISr5CareerCheckpointOwnerAuthority? owner = null)
    {
        if (!SupportsCareerReputationEntry)
            throw new InvalidOperationException(PhoneStrings.Get("ReputationWizardUnavailable", "The local reputation authority is unavailable."));
        // The checkpoint GUID is still required, but is not an account identity.
        // Capture the presenter's real owner, including its transient epoch.
        var state = State;
        if (state.DisplayOwnerContext is not { IsValid: true } selectedOwner
            || state.Session.OwnerContext != selectedOwner || !IsNativePersistenceOwnerCurrent(selectedOwner))
            throw new InvalidOperationException("The selected reputation owner is unavailable.");
        var host = new ReputationRunnerHost(this, selectedOwner,
            owner ?? new PreferencesSr5CareerCheckpointOwnerAuthority());
        if (!host.Current.IsCleanSavedSr5())
            throw new InvalidOperationException(PhoneStrings.Get("ReputationWizardRunnerChanged", "Open a clean saved SR5 Career runner."));
        ICharacterCareerReputationService Bind(ICharacterCareerReputationService service)
            => new ReputationOwnerService(service, host, selectedOwner, _damageJournalOwnerAccessor);
        return new(new Sr5CareerReputationCoordinator(Bind(_careerReputationService!), host,
            _careerReputationJournal!.ForOwner(selectedOwner, Bind)), host, host);
    }

    private sealed class ReputationRunnerHost(RunnerSessionCoordinator coordinator,
        OwnerContextStamp owner, ISr5CareerCheckpointOwnerAuthority checkpointOwner)
        : ISr5AfterRunRewardRunnerAuthority, ISr5AfterRunRewardSavedRunnerRefresh, ISr5CareerReputationOwnerFrame
    {
        private readonly RunnerSessionSr5AfterRunRewardHost _reload = new(coordinator, checkpointOwner);

        public OwnerContextStamp Owner => owner;
        public bool HasCurrentOwner => coordinator.State.DisplayOwnerContext == owner
            && coordinator.State.Session.OwnerContext == owner && coordinator.IsNativePersistenceOwnerCurrent(owner);

        public Sr5AfterRunRewardRunnerBinding Current
        {
            get
            {
                lock (coordinator._afterRunRewardSelectionGate)
                {
                    var current = coordinator.CaptureAfterRunRewardBinding(checkpointOwner.CurrentOwnerId);
                    return HasCurrentOwner ? current : current with { OwnerId = Guid.Empty };
                }
            }
        }

        public async Task ReloadAsync(CharacterWorkspaceId workspaceId, CancellationToken token)
        {
            var before = Current;
            if (!before.CanReloadSavedSr5() || before.WorkspaceId != workspaceId)
                throw new InvalidOperationException("The reputation owner changed before reload.");
            await _reload.ReloadAsync(workspaceId, token);
            if (!Current.IsCleanSavedSr5() || !Current.SameSelection(before))
                throw new InvalidOperationException("The reputation owner changed during reload.");
        }
    }

    // Core's current-owner service must acquire the captured owner's lease,
    // not whichever account happens to be current after background dispatch.
    // Reuse Android's existing admission; never hold a lease across an await.
    private sealed class ReputationOwnerService(ICharacterCareerReputationService core,
        ReputationRunnerHost host, OwnerContextStamp owner, IOwnerContextAccessor? accessor)
        : ICharacterCareerReputationService
    {
        private T Run<T>(Func<T> action, bool mutation = false, CancellationToken token = default)
        {
            T Checked()
            {
                if (!host.Current.IsCleanSavedSr5()) throw new InvalidOperationException("The reputation owner changed.");
                T result = action();
                if (!host.Current.IsCleanSavedSr5()) throw new InvalidOperationException("The reputation owner changed.");
                return result;
            }
            if (accessor is AndroidAccountOwnerContextAccessor android)
                return mutation
                    ? android.RunReputationCommit(owner, Checked, token)
                    : android.RunScheduledRead(owner, Checked, token);
            // Legacy local hosts have no linked-account writer. A linked host
            // without exact Android admission cannot safely call a current API.
            if (!owner.Owner.IsLocalSingleUser)
                throw new InvalidOperationException("Owner-bound reputation admission is unavailable.");
            return Checked();
        }

        public CharacterCareerReputationReadResult Read(CharacterWorkspaceId workspace)
            => Run(() => core.Read(workspace));
        public CharacterCareerReputationPreviewResult Preview(CharacterCareerReputationRequest request)
            => Run(() => core.Preview(request));
        public CharacterCareerReputationResult Lookup(CharacterWorkspaceId workspace, Guid operation, string digest)
            => Run(() => core.Lookup(workspace, operation, digest));
        public string? ReviewModuleDigest => core.ReviewModuleDigest;
        public bool CanRetireExpiredReview(CharacterCareerReputationCommand command, string originalAuthorityId,
            long originalTransitionRevision, string? originalModuleDigest = null)
            => Run(() => core.CanRetireExpiredReview(command, originalAuthorityId, originalTransitionRevision, originalModuleDigest));
        public CharacterCareerReputationResult Commit(CharacterCareerReputationCommand command, CancellationToken token = default)
            => Run(() => core.Commit(command, token), mutation: true, token: token);
    }

    internal async Task<Sr5CareerReputationPhoneModel> PrepareCareerReputationEntryAsync(
        CancellationToken token = default, ISr5CareerCheckpointOwnerAuthority? owner = null)
    {
        token.ThrowIfCancellationRequested();
        var model = CreateCareerReputationModel(owner);
        await model.InitializeAsync(token);
        token.ThrowIfCancellationRequested();
        if (!model.HasCurrentSelection)
            throw new InvalidOperationException(PhoneStrings.Get("ReputationWizardRunnerChanged", "The selected runner changed."));
        // Pending/corrupt state remains visible as recovery, never falls through
        // to the old generic edit route or fabricates a new operation.
        return model;
    }
}
