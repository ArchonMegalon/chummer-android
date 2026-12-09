using System.Text.Json.Serialization;
// Exact record declarations from Chummer.Contracts/Characters/CharacterDroneAutosoft.cs
// at Core 5ae0c211445ddf0b7d023642bbbdd62d76c2cbd7. Test-only, with no rules or authority.
namespace Chummer.Contracts.Characters;
public sealed record CharacterDroneAutosoftCopy(Guid Id, Guid SourceId, string Name, string Model,
    int Rating, string Fingerprint, string? Blocker)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Equipped { get; init; }
}
public sealed record CharacterRccAutosoftConsole(Guid Id, Guid SourceId, string Name, string Fingerprint,
    int? DeviceRating, int? DataProcessing, int? ProgramSlots, bool Equipped,
    IReadOnlyList<CharacterDroneAutosoftCopy> Copies, string? Blocker)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ConfigurationBlocker { get; init; }
}
