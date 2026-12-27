using System.Globalization;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

/// <summary>Fixed localized copy and recorded numeric/catalog identities only.</summary>
internal static class Sr5RunnerHistoryText
{
    internal static string Title(WorkspaceChangeKind kind, CultureInfo culture) => Text(kind switch
    {
        WorkspaceChangeKind.AfterRunSettlement => "Run settlement",
        WorkspaceChangeKind.AfterRunReward => "Run reward",
        WorkspaceChangeKind.CareerReputation => "Reputation change",
        WorkspaceChangeKind.CareerQuality => "Quality change",
        WorkspaceChangeKind.CareerInitiation => "Initiation or submersion",
        WorkspaceChangeKind.CareerPower => "Power change",
        WorkspaceChangeKind.CareerGearPurchase => "Gear purchase",
        WorkspaceChangeKind.CareerSpellLearning => "Spell learning",
        WorkspaceChangeKind.CareerComplexFormLearning => "Complex form learning",
        WorkspaceChangeKind.CareerLifestylePayment => "Lifestyle payment",
        WorkspaceChangeKind.CareerLifestyleMaintenance => "Lifestyle change",
        WorkspaceChangeKind.CareerContacts => "Contact change",
        WorkspaceChangeKind.ConditionTransfer => "Saved condition transfer",
        WorkspaceChangeKind.NaturalRecovery => "Natural recovery entry",
        WorkspaceChangeKind.PlayOperation => "Play entry",
        _ => "Recorded change"
    }, culture);

    internal static IEnumerable<string> Details(WorkspaceChangeHistoryRow row, CultureInfo culture)
    {
        yield return Text(row.Observation switch
        {
            WorkspaceChangeObservation.Committed => "Committed entry",
            WorkspaceChangeObservation.Recorded => "Recorded entry",
            WorkspaceChangeObservation.Pending => "Pending entry; not a confirmed change",
            WorkspaceChangeObservation.Failed => "Failed entry; not a confirmed change",
            _ => "Entry status unknown"
        }, culture);
        yield return row.Revision is { } revision
            ? Format(culture, "Recorded revision {0}", revision)
            : Text("Revision not recorded", culture);
        if (row.Values.Count == 0) yield return Text("No recorded numeric values.", culture);
        foreach (WorkspaceChangeValueDelta value in row.Values)
            yield return Format(culture, "{0}: {1} → {2}; change {3}",
                ValueName(value.Value, culture), Number(value.Before), Number(value.After), Number(value.Delta, signed: true));
        foreach (WorkspaceChangeSourceReference source in row.Sources)
            yield return Format(culture, "Catalog source · {0}: {1}", SourceName(source.Kind, culture), source.SourceId.ToString("D"));

        string Number(decimal? number, bool signed = false) => number is { } value
            ? (signed && value > 0 ? "+" : "") + value.ToString(culture)
            : Text("not recorded", culture);
    }

    internal static IEnumerable<string> Coverage(WorkspaceChangeHistoryResult result, CultureInfo culture)
    {
        yield return Text("Incomplete history. Older, imported, external and unsupported changes may be missing; their number is unknown.", culture);
        yield return Text("Event times are not recorded in this view. Revision order does not establish timing or causality.", culture);
        yield return Text("Values are historical observations, not current balances. Catalog references do not include source names or book pages.", culture);
        yield return Format(culture, "Showing {0} of {1} retained supported entries; {2} omitted by the display limit.",
            result.Rows.Count, result.Coverage.SupportedEntryCount, result.Coverage.LimitOmittedCount);
        if (result.Coverage.UnprojectedSources.Count > 0)
            yield return Format(culture, "{0} additional saved data groups are not shown.", result.Coverage.UnprojectedSources.Count);
    }

    private static string ValueName(WorkspaceChangeValue value, CultureInfo culture) => Text(value switch
    {
        WorkspaceChangeValue.Karma => "Karma",
        WorkspaceChangeValue.Nuyen => "Nuyen",
        WorkspaceChangeValue.Heat => "Heat",
        WorkspaceChangeValue.StreetCred => "Street Cred",
        WorkspaceChangeValue.Notoriety => "Notoriety",
        WorkspaceChangeValue.PublicAwareness => "Public Awareness",
        WorkspaceChangeValue.Grade => "Initiation / submersion grade",
        WorkspaceChangeValue.PowerRating => "Power rating",
        WorkspaceChangeValue.RemainingPowerPoints => "Remaining power points",
        WorkspaceChangeValue.LifestyleCostPerInterval => "Lifestyle cost per interval",
        WorkspaceChangeValue.PhysicalMonitorDamage => "Physical monitor damage",
        WorkspaceChangeValue.StunDamage => "Stun damage",
        WorkspaceChangeValue.OverflowDamage => "Overflow damage",
        WorkspaceChangeValue.CumulativePhysicalDamage => "Cumulative physical damage",
        _ => "Recorded value"
    }, culture);

    private static string SourceName(WorkspaceChangeSourceKind kind, CultureInfo culture) => Text(kind switch
    {
        WorkspaceChangeSourceKind.Quality => "Quality",
        WorkspaceChangeSourceKind.Power => "Power",
        WorkspaceChangeSourceKind.Gear => "Gear",
        WorkspaceChangeSourceKind.Spell => "Spell",
        WorkspaceChangeSourceKind.ComplexForm => "Complex form",
        WorkspaceChangeSourceKind.Lifestyle => "Lifestyle",
        _ => "Source"
    }, culture);

    private static string Text(string source, CultureInfo culture) => Sr5CareerFlowStrings.Text(source, culture);
    private static string Format(CultureInfo culture, string source, params object?[] values)
        => Sr5CareerFlowStrings.Format(culture, source, values);
}
