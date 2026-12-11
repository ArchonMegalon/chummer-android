// Modeled signatures only. This executable tests Android presentation, not Core
// rules/replay or MAUI. The Legacy fixture intentionally has no tolerance member.
namespace Chummer.Contracts.Characters
{
    public sealed record CharacterSheetSkillValue(string Guid, string Name, string Attribute, int? EffectiveRating,
        int? DicePool, string? UnavailableReason, bool IsNativeLanguage = false)
    { public IReadOnlyList<CharacterSheetSpecializationValue> Specializations { get; init; } = []; }
    public sealed record CharacterSheetSpecializationValue(string Name, int Bonus, int DicePool);
#if TEST_NEW_CORE_CONTRACT
    public sealed record CharacterSheetDrugDoseTolerance(int RequestedRating, int ExistingRating,
        int? AcceptedRating, int? RatingLimit, string? SourceDigest,
        CharacterSheetConditionValues? Condition, string? UnavailableReason);
    public sealed record CharacterSheetConditionValues;
#endif
    public enum CharacterInitiativeMode { Physical }
    public static class CharacterInitiativeModes
    {
        public static string Label(CharacterInitiativeMode mode) => mode.ToString();
        public static bool TryParse(string? value, out CharacterInitiativeMode mode) => Enum.TryParse(value, out mode);
    }
    public enum CharacterWeaponFireMode { SingleShot, ShortBurst, LongBurst, FullBurst, SuppressiveFire }
}
namespace Chummer.Contracts.Session
{
    public sealed record SessionPlayDiagnostic(string Code, string Capability, string Message, bool AuthorizesMutation = false);
    public sealed record SessionPlayProjection(string OperationId, string ReplicaCursor, Chummer.Contracts.Characters.CharacterSheetDerivedSection Derived,
        int? InitiativeScore, IReadOnlyList<object> Weapons, IReadOnlyList<object> History, IReadOnlyList<SessionPlayDiagnostic> Diagnostics);
}
