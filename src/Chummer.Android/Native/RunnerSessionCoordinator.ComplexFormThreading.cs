using Chummer.Application.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private readonly CharacterComplexFormThreadingService? _complexFormThreadingService;

    internal async Task<CharacterComplexFormThreadingCatalog?> ReadComplexFormThreadingAsync(
        Sr5LocalPlayContext context, CancellationToken token)
    {
        if (_complexFormThreadingService is null || !context.CleanSaved
            || CaptureLocalPlayContext(context.Appearance) != context) return null;
        var catalog = await Task.Run(() => _complexFormThreadingService.Read(context.Owner,
            new(context.CharacterId), context.Revision), token);
        token.ThrowIfCancellationRequested();
        return CaptureLocalPlayContext(context.Appearance) == context ? catalog : null;
    }
}
