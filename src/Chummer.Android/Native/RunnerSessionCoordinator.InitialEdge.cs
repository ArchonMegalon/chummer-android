using Chummer.Application.Characters;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    internal async Task<CharacterInitialEdgeReview?> ReadInitialPlayEdgeAsync(Sr5LocalPlayContext context,
        CancellationToken token)
    {
        if (_localPlayClient is not { SupportsDurableLocalPlay: true } || !context.CleanSaved || CaptureLocalPlayContext(context.Appearance) != context
            || _careerGearEquipmentService is not ICharacterInitialEdgeService edge) return null;
        if (await ReadLocalPlayRecoveryBlockAsync(context, token) is not null) return null;
        CharacterInitialEdgeReview? Read()
        {
            try
            {
                if (_localPlayJournal is null || _localPlayJournal.ReadPending(context.Owner.Owner.NormalizedValue,
                    context.CharacterId) is not null) return null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException
                or InvalidOperationException or System.Text.Json.JsonException) { return null; }
            return edge.ReadInitialEdge(context.Owner, new(context.CharacterId), context.Revision, token);
        }
        var result = _damageJournalOwnerAccessor is AndroidAccountOwnerContextAccessor androidOwner
            ? await androidOwner.RunReadAsync(context.Owner, Read, token)
            : await Task.Run(Read, token);
        return CaptureLocalPlayContext(context.Appearance) == context ? result : null;
    }

}
