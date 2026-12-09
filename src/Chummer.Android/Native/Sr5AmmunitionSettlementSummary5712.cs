using Chummer.Contracts.Session;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

/// <summary>Formats Core's reviewed quantities. It never derives costs, stock or compatibility.</summary>
public static class Sr5AmmunitionSettlementSummary5712
{
    public static string Status(Sr5SessionRecoveryView? session, bool pending)
    {
        if (pending) return Text("The original Play save needs readback. Check its result before saving ammunition again.");
        if (session is null || session.Blocker is not null)
            return Text("Recorded Play ammunition is unavailable. Reload the saved runner before reviewing expenditure.");
        if (session.LiveAi is not null)
            return Text("Recorded Play ammunition reconciliation is unavailable for this runner.");
        if (!session.HasJournal)
            return Text("No recorded Play session is available. Record weapon fire and reloads in Play, then return here to review expenditure.");
        if (session.CanonicalAmmunition is null || session.LiveAmmunition is null)
            return Text("Recorded Play ammunition is unavailable. Reload the saved runner before reviewing expenditure.");
        return session.AmmunitionCheckpointPending
            ? Text("Recorded Play ammunition has changes to review and save.")
            : Text("No unsaved recorded Play ammunition changes. Already saved expenditure will not be deducted again.");
    }

    public static IEnumerable<string> Lines(SessionAmmunitionSettlement5712 review)
    {
        yield return Format("Recorded Play ammunition: {0} operation(s), {1} event(s).",
            review.Operations.Count, review.Operations.SelectMany(x => x.EventIds).Distinct(StringComparer.Ordinal).Count());
        yield return Text("Ammunition totals include loaded rounds. Available rounds exclude loaded rounds.");
        foreach (var after in review.After.Inventory)
        {
            var before = review.Before.Inventory.Single(x => x.GearId == after.GearId);
            yield return Format("{0}: total {1} → {2}; available {3} → {4}.",
                after.DisplayName, before.TotalRounds, after.TotalRounds, before.AvailableRounds, after.AvailableRounds);
        }
        foreach (var after in review.After.Weapons)
        {
            var before = review.Before.Weapons.Single(x => x.WeaponId == after.WeaponId);
            string Name(Guid gear) => gear == Guid.Empty ? Text("empty") : review.After.Inventory.Single(x => x.GearId == gear).DisplayName;
            yield return Format("{0}: loaded {1} {2} → {3} {4}; feed {5}.",
                after.DisplayName, before.LoadedRounds, Name(before.LoadedGearId), after.LoadedRounds,
                Name(after.LoadedGearId), Text(after.Feed ?? "unselected"));
        }
        yield return Text("The accepted Play operations and original results will be retained with this saved character for return sync.");
    }
}
