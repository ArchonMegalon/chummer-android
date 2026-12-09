using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    public Task<CyberwareModularMountEditorState?> PrepareCyberwareModularMountAsync(Guid moduleId,
        CancellationToken ct = default)
        => _presenter is ICyberwareModularMountPresenter modular
            ? modular.PrepareCyberwareModularMountAsync(moduleId, ct)
            : Task.FromResult<CyberwareModularMountEditorState?>(null);

    public async Task<bool> ApplyCyberwareModularMountAsync(CyberwareModularMountEditRequest request,
        CancellationToken ct = default)
    {
        CharacterOverviewState original = State;
        if (original.WorkspaceId != request.WorkspaceId || original.ContentRevision != request.ExpectedContentRevision
            || original.DisplayOwnerContext != request.OriginalOwner || request.OriginalOwner is null
            || !IsNativePersistenceOwnerCurrent(request.OriginalOwner)
            || _presenter is not ICyberwareModularMountPresenter modular)
            throw new InvalidOperationException(Sr5CareerFlowStrings.Text("The runner or account changed. Reopen modular cyberlimbs."));
        var result = await modular.ApplyCyberwareModularMountAsync(request, ct);
        return await CompleteOriginalMutationSaveAsync(original, result, Sr5CareerFlowStrings.Text("Modular cyberlimb saved."), ct);
    }
}
