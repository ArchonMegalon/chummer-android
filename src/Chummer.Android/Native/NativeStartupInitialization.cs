using Chummer.Application.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;

namespace Chummer.Android.Native;

// A display/navigation observation, never authority to load, edit or save.
// Completion is the original full initialization, including automatic restore.
internal sealed record NativeStartupInitialization(
    Task Completion, Task<NativeStartupRunner?> RestoringRunner);

internal sealed record NativeStartupRunner(OwnerContextStamp Owner, OpenWorkspaceState Workspace)
{
    internal bool MatchesRoster(OwnerContextStamp? liveOwner, CharacterOverviewState state, ShellState shell)
    {
        if (!Owner.IsValid || liveOwner != Owner || state.Session.OwnerContext != Owner
            || shell.OwnerContext != Owner || state.Error is not null || shell.Error is not null
            || Workspace.ContentRevision <= 0 || Workspace.SavedRevision < 0
            || Workspace.SavedRevision > Workspace.ContentRevision || Workspace.ConflictState is not null)
            return false;
        var rows = state.OpenWorkspaces.Where(candidate => candidate.Id == Workspace.Id).ToArray();
        var shellRows = shell.OpenWorkspaces.Where(candidate => candidate.Id == Workspace.Id).ToArray();
        return rows is [var row] && shellRows is [var shellRow]
            && row.ContentRevision == Workspace.ContentRevision && row.SavedRevision == Workspace.SavedRevision
            && row.ConflictState is null && row.Name == Workspace.Name && row.Alias == Workspace.Alias
            && row.RulesetId == Workspace.RulesetId && shellRow.Name == Workspace.Name
            && shellRow.Alias == Workspace.Alias && shellRow.RulesetId == Workspace.RulesetId;
    }

    internal bool CanOpen(OwnerContextStamp? liveOwner, CharacterOverviewState state, ShellState shell)
        => MatchesRoster(liveOwner, state, shell)
           && state is { IsBusy: false, Error: null, Profile: not null, ConflictState: null }
           && state.DisplayOwnerContext == Owner && state.WorkspaceId == Workspace.Id
           && state.Session.ActiveWorkspaceId == Workspace.Id
           && state.ContentRevision == Workspace.ContentRevision && state.SavedRevision == Workspace.SavedRevision
           && shell is { IsBusy: false, Error: null } && shell.ActiveWorkspaceId == Workspace.Id;
}
