using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    // Read-only continuation uses fresh, exact saved authority, never a synthetic
    // edit receipt or a second save. Existing owner/display admission stays in place.
    internal async Task<Page?> PrepareCreationAfterLockedQualitiesPageAsync(
        CharacterOverviewState display, CancellationToken cancellationToken)
    {
        var loaded = await LoadCreationQualitiesForDisplayAsync(display, cancellationToken);
        bool saved = await Task.Run(() => loaded.Value is { IsAugmentationContextLocked: true, PendingDraft: not null } state
            && CreationQualitiesPhoneAuthority.IsReady(state, display), cancellationToken);
        if (!saved || !IsCreationCatalogDisplayCurrent(display)) return null;
        return await PrepareCreationAfterQualitiesPageAsync(display, cancellationToken);
    }

    internal async Task<Page?> PrepareCreationAfterLockedMagicPageAsync(
        CharacterOverviewState display, CancellationToken cancellationToken)
    {
        var loaded = await LoadCreationMagicResonanceForDisplayAsync(display, cancellationToken);
        bool saved = await Task.Run(() => loaded.Value is { IsAugmentationContextLocked: true, PendingDraft: not null } state
            && CreationMagicResonancePhoneAuthority.TryProjectForOverview(state, display, out _), cancellationToken);
        if (!saved || !IsCreationCatalogDisplayCurrent(display)) return null;
        return await PrepareCreationResourcesPageAsync(display, cancellationToken);
    }
}
