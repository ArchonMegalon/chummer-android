using Chummer.Contracts.Workspaces;
using Chummer.Presentation;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    // Display admission only. An unrelated action-probe error is not history authority.
    // The complete owner stamp and selection generation also fence A -> B -> A.
    internal bool IsSr5RunnerHistoryCurrent(CareerSocialEntry entry)
        => IsBeforeRunEntryCurrent(entry)
            && State.WorkspaceId == entry.Runner.WorkspaceId
            && State.Session.ActiveWorkspaceId == entry.Runner.WorkspaceId
            && _shellPresenter.State.ActiveWorkspaceId == entry.Runner.WorkspaceId
            && _client is IOwnerBoundWorkspaceMutationClient bound
            && bound.CaptureOwnerContext() == entry.Owner;

    internal async Task<WorkspaceChangeHistoryResult?> LoadSr5RunnerHistoryAsync(
        CareerSocialEntry entry, CancellationToken cancellationToken)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        CancellationToken token = lifetime.Token;
        token.ThrowIfCancellationRequested();
        if (!IsSr5RunnerHistoryCurrent(entry) || _client is not IOwnerBoundWorkspaceMutationClient bound)
            return null;

        // The existing display observation owns complete local snapshot admission. No
        // initialization, recovery, save, outbox, source lookup or network refresh occurs.
        // Keep synchronous local reads and projection off the first native render.
        return await Task.Run(() => ObserveSr5CareerWizardDisplayAsync(observationToken =>
            Sr5RunnerHistoryReader.ReadAsync(
                async readToken => RequireWorkspaceSnapshot(
                    await bound.GetWorkspaceAsync(entry.Owner, entry.Runner.WorkspaceId, readToken),
                    entry.Runner.WorkspaceId),
                () => IsSr5RunnerHistoryCurrent(entry),
                snapshot => snapshot.Id == entry.Runner.WorkspaceId
                    && snapshot.ContentRevision == entry.Runner.ContentRevision
                    && snapshot.SavedRevision == entry.Runner.SavedRevision
                    && snapshot.ContentRevision > 0
                    && snapshot.SavedRevision == snapshot.ContentRevision
                    && string.Equals(snapshot.Document.RulesetId, "sr5", StringComparison.OrdinalIgnoreCase),
                AuthoritySnapshotsMatch,
                observationToken), token), token);
    }
}
