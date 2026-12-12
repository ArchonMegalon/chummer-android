using System.Globalization;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    internal string? StandaloneOriginDossierBlockReason(CharacterOverviewState display)
        => OriginDossierAvailability.BlockReasonKey(display) is { } key
            ? AndroidSurfaceStrings.Resolve(CultureInfo.CurrentUICulture.Name)[key] : null;

    internal bool CanOpenStandaloneOriginDossier(CharacterOverviewState original)
        => OriginDossierAvailability.BlockReasonKey(State) is null
            && IsNativeEditDisplayCurrent(original);

    // Recheck the current edition/method under the activation gate. A control
    // captured before a method or runner switch cannot authorize this route.
    internal Task OpenStandaloneOriginDossierAsync(CharacterOverviewState original,
        Func<Task> open, Func<bool>? isCurrentControl = null, CancellationToken cancellationToken = default)
        => WithWorkspaceActivationGateAsync(
            () => (isCurrentControl?.Invoke() ?? true) && CanOpenStandaloneOriginDossier(original)
                ? open() : Task.CompletedTask,
            cancellationToken);
}
