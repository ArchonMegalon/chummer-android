using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;

// Only presenter/session scaffolding is substituted. The actual reward partial
// and host adapter are compiled below, alongside real Core and file persistence.
// This does not compile/qualify the rest of RunnerSessionCoordinator or MAUI.
namespace Chummer.Android.Native;

public interface ISr5CareerCheckpointOwnerAuthority { Guid CurrentOwnerId { get; } }

internal sealed class PreferencesSr5CareerCheckpointOwnerAuthority : ISr5CareerCheckpointOwnerAuthority
{
    public Guid CurrentOwnerId => throw new NotSupportedException("Inject the explicit local test owner.");
}

// Only the surrounding navigation state is a test input. The reward host
// still checks the runner, owner, selection generation and saved revision.
internal sealed record CareerSocialEntry(OwnerContextStamp Owner, Sr5AfterRunRewardRunnerBinding Runner);

internal sealed record RewardHostTestProfile(bool Created);
internal sealed record RewardHostTestRules(string GameEdition);
internal sealed record RewardHostTestSession(OwnerContextStamp? OwnerContext = null);
internal sealed record RewardHostTestState(CharacterWorkspaceId? WorkspaceId,
    long ContentRevision, long SavedRevision, bool IsDirty, bool IsBusy, string? Error,
    RewardHostTestProfile? Profile, RewardHostTestRules? Rules)
{
    internal OwnerContextStamp? DisplayOwnerContext { get; init; }
    internal RewardHostTestSession Session { get; init; } = new();
}

internal sealed class RewardHostPresenterProbe(RewardHostTestState initial,
    Func<CharacterWorkspaceId, RewardHostTestState> loadSaved) : IOwnerBoundWorkspaceRefreshPresenter
{
    private RewardHostTestState _state = initial;
    internal RewardHostTestState State => Volatile.Read(ref _state);
    internal event Action? Changed;
    internal int Loads;
    internal int OwnerBoundLoads;
    internal int LoadsBeforeShellSync;
    internal Func<CancellationToken, Task>? BeforeLoad;

    internal void Publish(RewardHostTestState state)
    {
        Volatile.Write(ref _state, state);
        Changed?.Invoke();
    }

    public Task LoadAsync(OwnerContextStamp expectedOwner, CharacterWorkspaceId workspaceId,
        CancellationToken cancellationToken) => LoadOwnedAsync(expectedOwner, workspaceId, cancellationToken);

    public Task LoadBeforeShellSyncAsync(OwnerContextStamp expectedOwner, CharacterWorkspaceId workspaceId,
        CancellationToken cancellationToken)
    {
        LoadsBeforeShellSync++;
        return LoadOwnedAsync(expectedOwner, workspaceId, cancellationToken);
    }

    private async Task LoadOwnedAsync(OwnerContextStamp expectedOwner, CharacterWorkspaceId workspaceId,
        CancellationToken cancellationToken)
    {
        if (!expectedOwner.IsValid || State.DisplayOwnerContext != expectedOwner
            || State.Session.OwnerContext != expectedOwner)
            throw new InvalidOperationException("The test presenter does not own this refresh.");
        OwnerBoundLoads++;
        await LoadAsync(workspaceId, cancellationToken);
    }

    public async Task LoadAsync(CharacterWorkspaceId workspaceId, CancellationToken cancellationToken)
    {
        Loads++;
        Publish(State with { IsBusy = true, Error = null });
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (BeforeLoad is not null) await BeforeLoad(cancellationToken);
            Publish(loadSaved(workspaceId));
        }
        catch (Exception error)
        {
            // Matches the inspected presenter's error publication. A normal
            // return from LoadAsync alone is not proof of a successful reload.
            Publish(State with { IsBusy = false, Error = error.Message });
        }
    }
}

public sealed partial class RunnerSessionCoordinator : IDisposable
{
    private readonly RewardHostPresenterProbe _presenter;
    // Explicit surrounding-client probe; it grants no Core mutation authority.
    private readonly IOwnerBoundWorkspaceRefreshObservationClient? _client;
    private readonly SemaphoreSlim _workspaceActivationGate = new(1, 1);
    private bool _disposed;
    internal RewardHostTestState State => _presenter.State;
    internal int Notifications;
    internal Func<Task>? ShellSync;
    internal Func<CancellationToken, Task<Guid?>>? PreparedRunRewardId;
    internal Func<OwnerContextStamp?>? CurrentPersistenceOwner;
    internal Func<CareerSocialEntry?>? CurrentCareerNavigation { get; set; }
    // Explicit test inputs for the production adapter's admission contract.
    // Admission mirrors the production predicate; its owner lookup and transfer
    // blocker remain test doubles, not the real persistence guard or journal.
    internal Action? BeforeRewardMutationAdmission;
    internal TaskCompletionSource? RewardMutationAdmissionQueued;
    internal Func<OwnerContextStamp?, CharacterWorkspaceId, string?>? ConditionTransferBlocker;
    internal int RewardMutationAdmissions;
    internal int RewardMutationReleases;
    private CareerSocialEntry? CaptureSr5CareerWizardNavigation() => CurrentCareerNavigation?.Invoke();

    internal RunnerSessionCoordinator(RewardHostPresenterProbe presenter,
        ICharacterAfterRunRewardService? service, Sr5AfterRunRewardCheckpointStore? store,
        IOwnerBoundWorkspaceRefreshObservationClient? client = null)
    {
        _presenter = presenter;
        _client = client;
        InitializeAfterRunRewardHost(service, store);
        _presenter.Changed += ObserveAfterRunRewardSelection;
    }

    // Run Contacts is outside this harness. Its unconfigured production path
    // returns no prepared identity; tests can inject that callback explicitly.
    internal Task<Guid?> ReadPreparedRunRewardIdAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return PreparedRunRewardId?.Invoke(cancellationToken) ?? Task.FromResult<Guid?>(null);
    }

    private bool IsNativePersistenceOwnerCurrent(OwnerContextStamp? expectedOwner)
        => expectedOwner is { IsValid: true } && CurrentPersistenceOwner is not null
            && CurrentPersistenceOwner() == expectedOwner;

    internal string? ReadAfterRunConditionTransferBlocker(OwnerContextStamp? owner,
        CharacterWorkspaceId workspace) => ConditionTransferBlocker?.Invoke(owner, workspace);

    internal async Task<IDisposable> AdmitAfterRunRewardMutationAsync(
        Sr5AfterRunRewardRunnerBinding expected, CancellationToken token)
    {
        var owner = State.DisplayOwnerContext;
        BeforeRewardMutationAdmission?.Invoke();
        var pendingAdmission = _workspaceActivationGate.WaitAsync(token);
        // Signal only after WaitAsync has actually queued behind the held gate.
        if (!pendingAdmission.IsCompleted) RewardMutationAdmissionQueued?.TrySetResult();
        await pendingAdmission.ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();
            if (CaptureAfterRunRewardBinding(expected.OwnerId) != expected
                || State.DisplayOwnerContext != owner || !IsNativePersistenceOwnerCurrent(owner))
                throw new InvalidOperationException("The test admission no longer owns this runner.");
            Interlocked.Increment(ref RewardMutationAdmissions);
            return new RewardMutationLease(this);
        }
        catch
        {
            _workspaceActivationGate.Release();
            throw;
        }
    }

    private sealed class RewardMutationLease(RunnerSessionCoordinator session) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) != 0) return;
            Interlocked.Increment(ref session.RewardMutationReleases);
            session._workspaceActivationGate.Release();
        }
    }

    private Task SyncShellAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ShellSync?.Invoke() ?? Task.CompletedTask;
    }

    private void NotifyChanged() => Notifications++;
    internal void AdvanceSelectionForTest() => AdvanceAfterRunRewardSelection();
    internal Task HoldActivationForTest() => _workspaceActivationGate.WaitAsync();
    internal void ReleaseActivationForTest() => _workspaceActivationGate.Release();

    public void Dispose()
    {
        _disposed = true;
        AdvanceAfterRunRewardSelection();
        _presenter.Changed -= ObserveAfterRunRewardSelection;
    }
}
