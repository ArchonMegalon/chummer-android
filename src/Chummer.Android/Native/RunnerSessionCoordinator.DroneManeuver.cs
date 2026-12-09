using System.Security.Cryptography;
using Chummer.Application.Characters;
using Chummer.Application.Session;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private readonly ISessionDroneManeuverReader? _droneManeuverReader;
    internal static readonly Guid ManeuveringSourceId = CharacterDroneManeuverBasisQuery.ManeuveringSourceId;

    internal async Task<SessionDroneManeuverReview> ReviewDroneManeuverAsync(Sr5BeforeRunGearFrame gear,
        Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame play, SessionDroneManeuverSelection selection,
        CancellationToken token = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        if (_droneManeuverReader is null || !presenter.IsCurrent(play) || !IsBeforeRunGearCurrent(gear)
            || gear.Catalog is null || gear.Retained is not null || gear.Blocker is not null)
            throw new InvalidOperationException("Reload the saved runner and current Play.");
        var fresh = await PrepareBeforeRunGearAsync(token);
        if (!presenter.IsCurrent(play) || !IsBeforeRunGearCurrent(gear) || fresh.Catalog is null
            || fresh.Retained is not null || fresh.Blocker is not null || fresh.Owner != gear.Owner
            || !fresh.Selection.SameSelection(gear.Selection)
            || !CharacterCareerGearEquipmentTransaction.Same(fresh.Catalog.Binding, gear.Catalog.Binding))
            throw new InvalidOperationException("Equipment or rules changed. Reload the drone loadout.");
        var result = await Task.Run(() => _droneManeuverReader.Review(gear.Owner, gear.Catalog.Binding,
            selection, play.Snapshot, token), token);
        if (!presenter.IsCurrent(play) || !IsBeforeRunGearCurrent(gear))
            throw new InvalidOperationException("The runner changed during review.");
        return result;
    }

    internal async Task ConfirmDroneManeuverAsync(Sr5BeforeRunGearFrame gear, Sr5LocalPlayPresenter presenter,
        Sr5LocalPlayFrame play, SessionDroneManeuverReview review, CancellationToken token = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        if (!review.CanRoll) throw new InvalidOperationException(review.Blocker ?? "Review Maneuvering first.");
        var current = await ReviewDroneManeuverAsync(gear, presenter, play, review.Selection, token);
        if (!presenter.IsCurrent(play) || !IsBeforeRunGearCurrent(gear)
            || !CharacterCareerGearEquipmentTransaction.Same(current, review))
            throw new InvalidOperationException("The Maneuvering inputs changed. Review them again.");
        token.ThrowIfCancellationRequested();
        // Same cryptographic d6 API and durable note transaction as autonomous attack.
        // The panel consumes the review before this call; recovery uses the saved
        // original request and never calls this random boundary again.
        int[] dice = Enumerable.Range(0, current.Basis.DicePool!.Value)
            .Select(_ => RandomNumberGenerator.GetInt32(1, 7)).ToArray();
        await presenter.AddTextAsync(play, SessionDroneManeuverResult.Describe(current, dice), false, token);
    }
}
