using Chummer.Application.Characters;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    internal async Task<CharacterRccAutosoftReview> ReviewBeforeRunRccAsync(Sr5BeforeRunGearFrame frame,
        CharacterRccAutosoftSelection selection, CancellationToken token = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        if (!IsBeforeRunGearCurrent(frame) || frame.Catalog is null || frame.Retained is not null || frame.Blocker is not null)
            throw new InvalidOperationException("Reload the saved runner before inspecting RCC equipment.");
        var current = await PrepareBeforeRunGearAsync(token);
        token.ThrowIfCancellationRequested();
        if (!IsBeforeRunGearCurrent(frame) || current.Catalog is null || current.Retained is not null || current.Blocker is not null
            || current.Owner != frame.Owner || !current.Selection.SameSelection(frame.Selection)
            || !CharacterCareerGearEquipmentTransaction.Same(current.Catalog.Binding, frame.Catalog.Binding))
            throw new InvalidOperationException("Equipment or rules changed. Reload the RCC loadout.");
        return CharacterRccAutosoftQuery.Review("sr5", current.Catalog, selection);
    }

    internal async Task<CharacterCareerGearEquipmentCommand> ReviewBeforeRunAutosoftAsync(Sr5BeforeRunGearFrame frame,
        CharacterDroneAutosoftSelection selection, CancellationToken token = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        token.ThrowIfCancellationRequested();
        if (!IsBeforeRunGearCurrent(frame) || frame.Catalog?.Autosofts is null || frame.Retained is not null || frame.Blocker is not null)
            throw new InvalidOperationException("Reopen autosoft assignments for the current saved runner.");
        var request = new CharacterCareerGearEquipmentRequest(frame.Selection.WorkspaceId, Guid.NewGuid(),
            new(Array.Empty<Guid>()), "", false, Autosoft: selection);
        var preview = await ReadBeforeRunGearAsync(frame,
            _ => _careerGearEquipmentService!.Preview(frame.Owner, frame.Catalog.Binding, request), token);
        token.ThrowIfCancellationRequested();
        if (!IsBeforeRunGearCurrent(frame) || preview.Outcome != CharacterCareerGearEquipmentOutcome.Available
            || preview.Command is not { Autosoft: not null } command
            || !CharacterCareerGearEquipmentTransaction.Same(command.Request.Autosoft, selection))
            throw new InvalidOperationException("The selected records or autosoft rules changed. Reopen and review again.");
        return command;
    }
}
