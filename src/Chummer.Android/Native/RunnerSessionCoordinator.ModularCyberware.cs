using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

internal enum ModularMountOutcome { Unconfirmed, Rejected, Saved }

public sealed partial class RunnerSessionCoordinator
{
    internal bool IsCurrentModularMountRunner(CyberwareModularMountEditorState editor)
        => editor.OriginalOwner is { IsValid: true } owner && State.WorkspaceId == editor.WorkspaceId
            && State.DisplayOwnerContext == owner && State.Session.OwnerContext == owner
            && IsNativePersistenceOwnerCurrent(owner);

    public Task<CyberwareModularMountEditorState?> PrepareCyberwareModularMountAsync(Guid moduleId,
        CancellationToken ct = default)
        => _presenter is ICyberwareModularMountPresenter modular
            ? modular.PrepareCyberwareModularMountAsync(moduleId, ct)
            : Task.FromResult<CyberwareModularMountEditorState?>(null);

    public async Task<bool> ApplyCyberwareModularMountAsync(CyberwareModularMountEditRequest request,
        CancellationToken ct = default)
        => await SaveModularMountAsync(request, ct) == ModularMountOutcome.Saved;

    internal async Task<ModularMountOutcome> SaveModularMountAsync(CyberwareModularMountEditRequest request,
        CancellationToken ct = default)
    {
        CharacterOverviewState original = State;
        if (original.WorkspaceId != request.WorkspaceId || original.ContentRevision != request.ExpectedContentRevision
            || original.DisplayOwnerContext != request.OriginalOwner || request.OriginalOwner is null
            || !IsNativePersistenceOwnerCurrent(request.OriginalOwner)
            || _presenter is not ICyberwareModularMountPresenter modular)
            return ModularMountOutcome.Rejected;
        var result = await modular.ApplyCyberwareModularMountAsync(request, ct);
        // An unavailable response may follow a write. Never treat it as permission to submit again.
        if (result is { Success: false, Value: null, Outcome: WorkspaceOperationOutcome.Conflict or WorkspaceOperationOutcome.Missing })
            return ModularMountOutcome.Rejected;
        return await CompleteOriginalMutationSaveAsync(original, result, Sr5CareerFlowStrings.Text("Modular cyberlimb saved."), ct)
            ? ModularMountOutcome.Saved : ModularMountOutcome.Unconfirmed;
    }
}
