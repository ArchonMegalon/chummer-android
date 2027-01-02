using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

// Display only. Derive the same numbers on both screens even if one list
// has been reordered. Commands and editable names always use the original data.
internal static class CareerLifestyleLabels
{
    internal static Dictionary<Guid, string> Duplicates(IEnumerable<(Guid Id, string Name)> entries)
    {
        var labels = new Dictionary<Guid, string>();
        foreach (var group in entries.Where(row => row.Id != Guid.Empty)
                     .GroupBy(row => row.Name.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            if (group.Count() < 2) continue;
            int number = 0;
            foreach (var row in group.OrderBy(row => row.Id))
                labels[row.Id] = $"#{++number} · {row.Name.Trim()}";
        }
        return labels;
    }
}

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
