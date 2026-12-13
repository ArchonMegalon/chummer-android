using Chummer.Contracts.Rulesets;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private long _quickDiceContext;
    internal Sr5QuickDiceRollSession QuickDiceSession { get; } = new();
    internal Sr5QuickDiceRollResult? LastSr5QuickDiceRoll { get; private set; }

    internal bool CanRollSr5QuickDice
    {
        get
        {
            var state = State;
            return state.Profile is not null && state.WorkspaceId is not null
                && state.Session.ActiveWorkspaceId == state.WorkspaceId
                && RulesetDefaults.NormalizeOptional(state.Rules?.GameEdition) == RulesetDefaults.Sr5
                && (RulesetDefaults.NormalizeOptional(state.ActiveWorkspace?.RulesetId) is not { } edition
                    || edition == RulesetDefaults.Sr5);
        }
    }

    internal Func<bool>? CaptureSr5QuickDiceOwner()
    {
        if (_disposed || !CanRollSr5QuickDice || !TryCaptureNativeDisplayOwner(out var owner)) return null;
        var workspace = State.WorkspaceId;
        string key = PlayPreferenceKey("pool");
        long context = Volatile.Read(ref _quickDiceContext);
        return () => !_disposed && context == Volatile.Read(ref _quickDiceContext) && CanRollSr5QuickDice
            && State.WorkspaceId == workspace && PlayPreferenceKey("pool") == key
            && TryCaptureNativeDisplayOwner(out var currentOwner) && currentOwner == owner;
    }

    internal void SaveSr5QuickDiceRoll(Sr5QuickDiceRollResult result)
    {
        // A free roll only remembers the pool. Do not write damage, Edge, ammunition,
        // notes, a workspace revision, or the Local Play resource journal.
        Preferences.Default.Set(PlayPreferenceKey("pool"), result.Summary.DicePool);
        LastSr5QuickDiceRoll = result;
        _play = _play with
        {
            LastPool = result.Summary.DicePool,
            LastRoll = result.Faces,
            Hits = result.Summary.Hits,
            Glitch = result.Summary.Glitch
        };
    }

    internal void PublishSr5QuickDiceRoll() => NotifyChanged();
}
