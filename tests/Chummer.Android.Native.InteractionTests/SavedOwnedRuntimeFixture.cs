internal static partial class AfterRunAuthorityHarness
{
    // LoadAsync projects detail, but native pages also require an activated
    // saved roster entry and its current owner/session authority.
    private static async Task ActivateSavedOwnedRuntimeAsync(NativeRewardRuntime runtime,
        ControlledLinkedOwner owners, long revision)
    {
        await runtime.Shell.InitializeAsync(default);
        await runtime.Presenter.InitializeAsync(default);
        var activation = await runtime.Coordinator.SwitchWorkspaceAsync(
            runtime.Presenter.State.OpenWorkspaces.Single(item => item.Id == runtime.Id));
        Require(activation is not null, "SETUP: normal native runner activation failed.");
        var state = runtime.Coordinator.State;
        Require(state.WorkspaceId == runtime.Id && state.Session.ActiveWorkspaceId == runtime.Id
                && state.DisplayOwnerContext == owners.Capture() && state.Session.OwnerContext == owners.Capture()
                && runtime.Shell.State.OwnerContext == owners.Capture() && state.Error is null
                && state.ConflictState is null && !state.IsBusy && !state.IsDirty
                && state.ContentRevision == revision && state.SavedRevision == revision
                && state.Profile?.Created == true && state.Rules?.GameEdition == "SR5",
            "SETUP: live saved SR5 owner/display/session/shell/clean revision did not activate.");
    }
}
