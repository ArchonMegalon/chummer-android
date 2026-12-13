using Chummer.Android.Native;

int generated = 0, saved = 0;
var session = new Sr5QuickDiceRollSession();
for (int attempt = 0; attempt < 2; attempt++)
{
    try
    {
        session.TryBegin(6, () => true, _ => saved++, out _, () => { generated++; return 6; });
        throw new Exception("An incompatible evaluator was admitted.");
    }
    catch (Sr5QuickDiceEvaluatorUnavailableException) { }
}
if (generated != 0 || saved != 0) throw new Exception("Incompatible evaluator consumed randomness or saved a result.");
Console.WriteLine("PASS incompatible shared evaluator is blocked before randomness/persistence; failed admission releases its guard.");

namespace Chummer.Rulesets.Sr5
{
    // Deliberately incompatible contract fixture, not an edition-rule implementation.
    public sealed class SR5DiceProvider
    {
        public SR5DiceRollResult Evaluate(IReadOnlyList<int> dice) => new(dice.Count, 0, 0, true, true);
    }
    public sealed record SR5DiceRollResult(int DicePool, int Hits, int Ones, bool Glitch, bool CriticalGlitch);
}
