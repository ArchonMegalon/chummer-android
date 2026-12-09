using Chummer.Application.Characters;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    internal async Task<CharacterRccConfigurationReview> ReviewRccConfigurationAsync(
        Sr5BeforeRunGearFrame frame, CharacterRccConfigurationRequest request, CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        if (!IsBeforeRunGearCurrent(frame) || frame.Catalog is null || frame.Retained is not null || frame.Blocker is not null)
            throw new InvalidOperationException("Reload the saved runner's drone equipment.");
        var current = await PrepareBeforeRunGearAsync(token);
        token.ThrowIfCancellationRequested();
        if (!IsBeforeRunGearCurrent(frame) || current.Catalog is null || current.Retained is not null
            || current.Blocker is not null || current.Owner != frame.Owner
            || !current.Selection.SameSelection(frame.Selection)
            || !CharacterCareerGearEquipmentTransaction.Same(current.Catalog.Binding, frame.Catalog.Binding))
            throw new InvalidOperationException("Equipment or rules changed. Reload the drone review.");
        // Core compares the complete original parent with the freshly resolved catalog.
        // This service quotes only: it never applies, saves, or spends a Play action.
        return CharacterRccConfigurationQuery.Review("sr5", current.Catalog, request);
    }
}
