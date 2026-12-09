namespace Chummer.Android.Native;

/// <summary>
/// Renderer-owned description of the bounded SR5 Career and table lanes that
/// this Android build can actually reach. It contains no rule values and does
/// not make unavailable mutations look editable.
/// </summary>
public enum Sr5CareerRunCapabilityStatus
{
    Available,
    ReadOnly,
    Unavailable
}

public sealed record Sr5CareerRunCapability(
    string Id,
    string LabelKey,
    Sr5CareerRunCapabilityStatus Status,
    string AuthorityKey)
{
    public string Label => Sr5CareerFlowStrings.Text(LabelKey);

    public string Authority => Sr5CareerFlowStrings.Text(AuthorityKey);
}

public static class Sr5CareerRunCapabilityCatalog
{
    public const string CyberwareCommerceRoute = "sr5-career/commerce/cyberware";

    public static IReadOnlyList<Sr5CareerRunCapability> BeforeRun { get; } =
    [
        Available(
            "before-run-edge",
            "Edge preparation",
            "Review changes to your Edge and check the result"),
        ReadOnly(
            "before-run-wounds",
            "Saved wounds and condition tracks",
            "View saved damage. Use Natural recovery to review healing"),
        new("before-run-owned-gear", "Owned gear", Sr5CareerRunCapabilityStatus.Unavailable,
            "Gear cannot be loaded for this runner"),
        Unavailable("before-run-loadout", "Loadout presets"),
        Unavailable("before-run-sustained-spells", "Sustained spell registration"),
        Available("before-run-natural-recovery", "Natural recovery",
            "Review healing using your runner’s rules, condition tracks and calendar"),
        new("before-run-preparation", "Buy gear", Sr5CareerRunCapabilityStatus.Unavailable,
            "Choose gear, review its cost, and confirm a purchase."),
        new("before-run-contacts", "Contact selection for this run", Sr5CareerRunCapabilityStatus.Unavailable,
            "Choose contacts for this run, review the complete selection, and confirm the plan."),
        Unavailable("before-run-commitments", "Run commitments")
    ];

    // Gear mutations need a guarded Core catalog for the original entry.
    // Purchase navigation separately requires a current saved entry, a wired shop
    // and no pending table operation; the shop owns catalog/quote admission.
    // A current navigation frame can also admit read-only review/recovery before
    // the destination reads its catalog. This grants no mutation authority.
    public static IReadOnlyList<Sr5CareerRunCapability> BeforeRunWithGear(bool admitted, bool loadoutsAdmitted = false,
        bool sustainedSpellsAdmitted = false, bool gearReviewAdmitted = false,
        bool preparationPurchasesAdmitted = false, bool runContactsAdmitted = false)
        => BeforeRun.Select(capability => capability.Id switch
        {
            "before-run-contacts" when runContactsAdmitted => Available("before-run-contacts", "Contact selection for this run",
                "Choose contacts for this run, review the complete selection, and confirm the plan."),
            "before-run-owned-gear" when admitted => Available("before-run-owned-gear", "Owned gear",
                "Review equipped gear or check a previous change"),
            "before-run-owned-gear" when gearReviewAdmitted => ReadOnly("before-run-owned-gear", "Owned gear",
                "Review equipped gear or check a previous change"),
            "before-run-loadout" when loadoutsAdmitted => Available("before-run-loadout", "Loadout presets",
                "Save an equipment preset and review changes before applying it"),
            "before-run-sustained-spells" when sustainedSpellsAdmitted => Available("before-run-sustained-spells",
                "Sustained spell registration", "Track a spell you are already sustaining; review and confirm Core registration"),
            "before-run-preparation" when preparationPurchasesAdmitted => Available("before-run-preparation", "Buy gear",
                "Choose gear, review its cost, and confirm a purchase."),
            _ => capability
        }).ToArray();

    public static IReadOnlyList<Sr5CareerRunCapability> AfterRun { get; } =
    [
        ReadOnly(
            "after-run-karma",
            "Karma reward",
            "digest-bound completed-run proposal context; this settlement does not award it again"),
        ReadOnly(
            "after-run-nuyen",
            "Nuyen reward",
            "digest-bound completed-run proposal context; this settlement does not award it again"),
        Available(
            "after-run-heat",
            "Heat",
            "typed atomic After Run settlement"),
        Available(
            "after-run-street-cred",
            "Street Cred",
            "typed atomic After Run settlement"),
        Available(
            "after-run-notoriety",
            "Notoriety",
            "typed atomic After Run settlement"),
        Available(
            "after-run-public-awareness",
            "Public Awareness",
            "typed atomic After Run settlement"),
        Available(
            "after-run-contacts",
            "New contacts and contact Karma expense",
            "typed atomic After Run settlement"),
        ReadOnly("after-run-injuries", "Injuries",
            "Review saved injuries; corrections use a separate Playtime confirmation"),
        Available("after-run-ammo", "Recorded Play ammunition",
            "Review recorded expenditure; save through Play changes and recovery. Stock editing is unavailable"),
        Unavailable("after-run-loot", "Loot acquisition"),
        Unavailable("after-run-expenses", "Arbitrary expenses"),
        Unavailable("after-run-log", "Run log mutation")
    ];

    public static IReadOnlyList<string> ResourceKeys { get; } = BeforeRun
        .Concat(AfterRun)
        .SelectMany(static capability => new[]
        {
            capability.LabelKey,
            capability.AuthorityKey
        })
        .Distinct(StringComparer.Ordinal)
        .Order(StringComparer.Ordinal)
        .ToArray();

    private static Sr5CareerRunCapability Available(string id, string label, string authority)
        => new(id, label, Sr5CareerRunCapabilityStatus.Available, authority);

    private static Sr5CareerRunCapability ReadOnly(string id, string label, string authority)
        => new(id, label, Sr5CareerRunCapabilityStatus.ReadOnly, authority);

    private static Sr5CareerRunCapability Unavailable(string id, string label)
        => new(
            id,
            label,
            Sr5CareerRunCapabilityStatus.Unavailable,
            "no typed Core/Presentation mutation authority in this build");
}
