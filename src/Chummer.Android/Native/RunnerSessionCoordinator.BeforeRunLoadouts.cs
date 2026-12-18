using Chummer.Application.Characters;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

internal sealed record Sr5BeforeRunLoadoutReview(CharacterCareerLoadoutReview Review,
    CharacterCareerGearEquipmentCommand? Command);

public sealed partial class RunnerSessionCoordinator
{
    // Display continuity only. A presenter reload can temporarily be busy while
    // retaining this identity; all reads and writes still require the Gear gates.
    internal bool IsBeforeRunLoadoutIdentityCurrent(Sr5BeforeRunGearFrame frame)
        => SupportsBeforeRunGearEntry && frame.Owner.IsValid
            && IsSavedBeforeRunSelection(frame.Selection)
            && IsCareerNavigationOwnerCurrent(frame.Owner)
            && _shellPresenter.State.OwnerContext == frame.Owner
            && CaptureAfterRunRewardBinding(new PreferencesSr5CareerCheckpointOwnerAuthority().CurrentOwnerId)
                .SameSelection(frame.Selection);

    // Reuse the actual Gear catalog, owner/revision guards and original-command
    // journal. A preset never creates a second mutation owner or dispatch lane.
    internal async Task<Sr5BeforeRunLoadoutReview> ReviewBeforeRunLoadoutAsync(Sr5BeforeRunGearFrame frame,
        CharacterCareerLoadoutSelection selection, CancellationToken token = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        token.ThrowIfCancellationRequested();
        if (!IsBeforeRunGearCurrent(frame) || frame.Catalog?.Loadouts is null || frame.Retained is not null || frame.Blocker is not null)
            throw new InvalidOperationException("Reopen presets for the saved runner.");
        var result = await ReadBeforeRunGearAsync(frame, cancellation =>
        {
            var read = _careerGearEquipmentService!.Read(frame.Owner, frame.Selection.WorkspaceId, cancellation);
            if (read.Catalog?.Loadouts is not { } current || read.Outcome != CharacterCareerGearEquipmentOutcome.Available
                || read.Error is not null
                || !CharacterCareerGearEquipmentTransaction.Same(read.Catalog.Binding, frame.Catalog.Binding))
                throw new InvalidOperationException("Inventory or rules changed. Reopen and review again.");
            var review = CharacterCareerLoadoutTransaction.Review(current, selection);
            if (review.NoOp || review.Blockers.Count != 0) return new Sr5BeforeRunLoadoutReview(review, null);
            var request = new CharacterCareerGearEquipmentRequest(frame.Selection.WorkspaceId, Guid.NewGuid(),
                new(Array.Empty<Guid>()), "", false, selection);
            cancellation.ThrowIfCancellationRequested();
            if (!IsBeforeRunGearCurrent(frame)) throw new InvalidOperationException("The runner changed during review.");
            var preview = _careerGearEquipmentService.Preview(frame.Owner, read.Catalog.Binding, request);
            if (preview.Outcome != CharacterCareerGearEquipmentOutcome.Available || preview.Command is not { Loadout: not null } command
                || !CharacterCareerGearEquipmentTransaction.Same(command.Loadout, review.Plan))
                throw new InvalidOperationException("The complete preset delta is no longer eligible.");
            return new Sr5BeforeRunLoadoutReview(review, command);
        }, token);
        token.ThrowIfCancellationRequested();
        if (!IsBeforeRunGearCurrent(frame)) throw new InvalidOperationException("The runner changed during review.");
        return result;
    }
}
