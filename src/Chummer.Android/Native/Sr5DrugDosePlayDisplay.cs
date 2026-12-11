using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed record Sr5DrugDosePlaySupport(string Heading, string Explanation, string? SocialLimit = null,
    string? Tolerance = null);

// Presentation only: never convert recipe contributions into dice or limits.
internal static class Sr5DrugDosePlayDisplay
{
    internal static string PhaseExplanation(string phase) => phase switch
    {
        "Scheduled" => "Scheduled: this dose has no active contributions yet.",
        "Active" => "Active at the saved game clock. These are reviewed contributions; check Local play for applied totals.",
        "Expired" => "Expired: this dose has no active contributions. Outstanding aftermath still needs table resolution.",
        _ => "Dose status is unavailable. Reload saved doses."
    };

    internal static Sr5DrugDosePlaySupport? Support(SessionPlayProjection play)
    {
        // These diagnostics and result fields already exist on the wire. An older
        // Core, a recipe name or an Active label grants no new arithmetic authority.
        bool applied = play.Diagnostics.Any(d => d.Capability == "consumables" && d.Code == "drug-dose-play-pools");
        bool review = play.Diagnostics.Any(d => d.Capability == "consumables" && d.Code == "drug-dose-review-only");
        if (!applied && !review) return null;
        if (play.Derived.UnavailableReason is not null)
            return new("Dose totals unavailable", "Core could not supply current dose totals. Reviewed contributions are not dice-pool bonuses.");
        if (!applied)
            return new("Dose review only", "The dice pools below are unchanged by this dose.");
        return new("Active dose · partial Play support",
            "This dose affects the Social limit and available Charisma-based Con and Negotiation pools. Check the selected action before spending Edge. Resolve crash and addiction at the table.",
            Format("Social limit: {0}", play.Derived.SocialLimit?.ToString() ?? Text("unavailable")),
            Tolerance(play));
    }

    private static string Tolerance(SessionPlayProjection play)
    {
        string? reason = play.Diagnostics.FirstOrDefault(d => d.Capability == "consumables"
            && d.Code == "drug-dose-tolerance-unavailable")?.Message;
#if CHUMMER_CORE_DRUG_DOSE_SOCIAL_TOLERANCE
        // Core #192 supplies action-scoped evidence. Never inspect recipe names,
        // quality flags or damage tracks to infer a grant or recalculate wounds.
        var tolerance = play.Derived.DrugDoseSocialTolerance;
        if (reason is null && tolerance is { AcceptedRating: >= 0, Condition: not null, UnavailableReason: null,
                SourceDigest: { Length: > 0 } })
            return Format("High Pain Tolerance from this dose: rating {0}. The available Con and Negotiation pools include the wound modifier.",
                tolerance.AcceptedRating);
        reason = tolerance?.UnavailableReason ?? reason;
#endif
        return string.IsNullOrWhiteSpace(reason)
            ? Text("High Pain Tolerance from this dose could not be verified. Check wound modifiers for Con and Negotiation at the table.")
            : Format("Dose High Pain Tolerance unavailable: {0}", reason);
    }
}
