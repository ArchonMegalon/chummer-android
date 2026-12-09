using Chummer.Application.Characters;
using Chummer.Application.Session;
using Chummer.Contracts.Session;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    internal Task<SessionDroneAttackLoadoutReview> ReviewDroneAttackLoadoutAsync(
        Sr5BeforeRunGearFrame frame, SessionDroneAttackSelection selection, CancellationToken token)
        => ReviewDroneAttackLoadoutAsync(frame, selection, token, null);

    internal async Task<SessionDroneAttackLoadoutReview> ReviewDroneAttackLoadoutAsync(
        Sr5BeforeRunGearFrame frame, SessionDroneAttackSelection selection, CancellationToken token, SessionOverlaySnapshot? sharedSession)
    {
        if (!IsBeforeRunGearCurrent(frame) || frame.Catalog is null || frame.Retained is not null || frame.Blocker is not null)
            throw new InvalidOperationException("Reload the saved runner's drone equipment.");
        // Same owner/workspace queue and retained-operation guard as Before Run. No new mutation lane.
        var current = await PrepareBeforeRunGearAsync(token);
        if (!IsBeforeRunGearCurrent(frame) || current.Retained is not null || current.Blocker is not null
            || current.Catalog is null || current.Owner != frame.Owner
            || !current.Selection.SameSelection(frame.Selection)
            || !CharacterCareerGearEquipmentTransaction.Same(current.Catalog.Binding, frame.Catalog.Binding))
            throw new InvalidOperationException("Equipment or rules changed. Reload the drone review.");
        return sharedSession is null
            ? SessionDroneAttackLoadoutQuery.Review("sr5", current.Catalog, selection)
            : SessionDroneAttackLoadoutQuery.ReviewSharedTargeting("sr5", current.Catalog, selection, sharedSession);
    }
}
