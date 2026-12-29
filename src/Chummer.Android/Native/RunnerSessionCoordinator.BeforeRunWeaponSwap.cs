using Chummer.Application.Characters;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    internal async Task<CharacterCareerGearEquipmentCommand> ReviewBeforeRunWeaponSwapAsync(Sr5BeforeRunGearFrame frame,
        CharacterOwnedWeaponSwapSelection selection, CancellationToken token = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        token.ThrowIfCancellationRequested();
        if (!IsBeforeRunGearCurrent(frame) || frame.Catalog?.WeaponSwaps is null || frame.Retained is not null || frame.Blocker is not null)
            throw new InvalidOperationException("Reopen weapon swaps for the current saved runner.");
        var request = new CharacterCareerGearEquipmentRequest(frame.Selection.WorkspaceId, Guid.NewGuid(),
            new(Array.Empty<Guid>()), "", false, WeaponSwap: selection);
        var preview = await ReadBeforeRunGearAsync(frame,
            _ => _careerGearEquipmentService!.Preview(frame.Owner, frame.Catalog.Binding, request), token);
        token.ThrowIfCancellationRequested();
        if (!IsBeforeRunGearCurrent(frame) || preview.Outcome != CharacterCareerGearEquipmentOutcome.Available
            || preview.Command is not { WeaponSwap: not null } command
            || !CharacterCareerGearEquipmentTransaction.Same(command.Request.WeaponSwap, selection))
            throw new InvalidOperationException("The selected records or mount rules changed. Reopen and review again.");
        return command;
    }
}
