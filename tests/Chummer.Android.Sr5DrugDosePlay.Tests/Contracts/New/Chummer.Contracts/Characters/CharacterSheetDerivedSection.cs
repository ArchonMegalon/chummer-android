namespace Chummer.Contracts.Characters;
// Test signature fixture, not Core implementation. Matches the consumed record
// surface before/after Core #192 (1620aaa80e63b82c9e56bea9cc34032f652ff398).
public sealed record CharacterSheetDerivedSection(IReadOnlyList<object> Attributes,
    IReadOnlyList<CharacterSheetSkillValue> Skills, object? PhysicalInitiative,
    int? DefensePool, int? PhysicalLimit, int? MentalLimit, int? SocialLimit,
    decimal? Essence, string? UnavailableReason)
{
    public CharacterSheetDrugDoseTolerance? DrugDoseSocialTolerance { get; init; }
}
