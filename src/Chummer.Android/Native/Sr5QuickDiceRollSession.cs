using System.Security.Cryptography;
using Chummer.Rulesets.Sr5;

namespace Chummer.Android.Native;

internal sealed record Sr5QuickDiceRollResult(IReadOnlyList<int> Faces, SR5DiceRollResult Summary);

internal sealed class Sr5QuickDiceEvaluatorUnavailableException()
    : InvalidOperationException("The SR5 dice evaluator requires the Core strict-majority correction.");

/// <summary>One admitted roll, including its whole result-view lifetime. No resource transaction.</summary>
internal sealed class Sr5QuickDiceRollSession
{
    internal const int MaximumPool = 1000;
    private int _active;

    internal bool TryBegin(int pool, Func<bool> isCurrent, Action<Sr5QuickDiceRollResult> save,
        out Roll? roll, Func<int>? nextFace = null)
    {
        roll = null;
        if (Interlocked.CompareExchange(ref _active, 1, 0) != 0) return false;
        try
        {
            if (!isCurrent()) return false;
            ArgumentOutOfRangeException.ThrowIfLessThan(pool, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(pool, MaximumPool);
            var evaluator = new SR5DiceProvider();
            // Older runtime packages classify exactly half ones as a glitch. Fail closed
            // before consuming randomness or saving; the edition rule belongs to Core.
            if (evaluator.Evaluate([1, 5]).Glitch)
                throw new Sr5QuickDiceEvaluatorUnavailableException();
            int[] faces = new int[pool];
            for (int i = 0; i < faces.Length; i++)
                faces[i] = nextFace is null ? RandomNumberGenerator.GetInt32(1, 7) : nextFace();
            var result = new Sr5QuickDiceRollResult(Array.AsReadOnly(faces), evaluator.Evaluate(faces));
            if (!isCurrent()) return false;
            save(result);
            roll = new Roll(this, result);
            return true;
        }
        finally
        {
            if (roll is null) Volatile.Write(ref _active, 0);
        }
    }

    internal sealed class Roll(Sr5QuickDiceRollSession session, Sr5QuickDiceRollResult result) : IDisposable
    {
        private Sr5QuickDiceRollSession? _session = session;
        internal Sr5QuickDiceRollResult Result { get; } = result;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _session, null) is { } owner)
                Volatile.Write(ref owner._active, 0);
        }
    }

    internal static bool ShouldAnimate(bool userEnabled, bool systemMotionEnabled, bool isCurrent)
        => userEnabled && systemMotionEnabled && isCurrent;
}
