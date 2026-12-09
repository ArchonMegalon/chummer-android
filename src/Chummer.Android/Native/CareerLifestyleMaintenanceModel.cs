using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

// Native interaction state only. Prices, effects, command identity and receipts belong to Core.
internal sealed record CareerLifestyleMaintenanceScreen(CareerSocialEntry Entry, CareerLifestyleMaintenancePending? Pending,
    CharacterCareerLifestyleMaintenanceState? State, string? Error);
internal sealed record CareerLifestyleMaintenanceReview(CareerLifestyleMaintenanceScreen Screen,
    CharacterCareerLifestyleMaintenancePreview? Preview, string? Error = null);
internal enum CareerLifestyleMaintenanceStatus { Pending, Saved, NotApplied }
internal sealed record CareerLifestyleMaintenanceResolution(CareerLifestyleMaintenanceStatus Status,
    CareerSocialEntry Entry, CareerLifestyleMaintenancePending? Pending,
    CharacterCareerLifestyleMaintenanceReceipt? Receipt = null);

internal sealed record CareerLifestyleMaintenanceDraft(Guid LifestyleId,
    CharacterCareerLifestyleMaintenanceKind Kind, string OptionId, string Name,
    decimal Percentage, int Roommates, bool Split, bool TrustFund)
{
    public CharacterCreationLifestyleConfiguration? Configuration { get; init; }
}
