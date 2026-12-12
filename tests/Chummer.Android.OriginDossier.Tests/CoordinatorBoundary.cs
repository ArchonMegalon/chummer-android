using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

// Only the surrounding owner/activation boundary is substituted. The production
// Origin command handler and policy are source-linked by this bounded probe.
public sealed partial class RunnerSessionCoordinator
{
    internal CharacterOverviewState State { get; set; } = CharacterOverviewState.Empty;
    internal SemaphoreSlim ActivationGate { get; } = new(1, 1);

    private bool IsNativeEditDisplayCurrent(CharacterOverviewState original)
        => ReferenceEquals(State, original);

    private async Task WithWorkspaceActivationGateAsync(Func<Task> action, CancellationToken ct)
    {
        await ActivationGate.WaitAsync(ct);
        try { await action(); }
        finally { ActivationGate.Release(); }
    }
}
