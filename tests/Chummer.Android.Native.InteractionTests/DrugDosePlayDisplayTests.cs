using System.Globalization;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;

internal static class DrugDosePlayDisplayTests
{
    internal static void Run()
    {
        var prior = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            var con = new CharacterSheetSkillValue("con", "Con", "CHA", 3, 29, null)
            { Specializations = [new("Fast Talk", 2, 31)] };
            var negotiation = new CharacterSheetSkillValue("negotiation", "Negotiation", "CHA", 4, null,
                "Active dose: wounded Con/Negotiation needs High Pain Tolerance resolution at the table.");
            var ordinary = new CharacterSheetSkillValue("ordinary", "Perception", "INT", 2, 13, null);
            var sheet = new CharacterSheetDerivedSection([], [con, negotiation, ordinary], null, 9, 5, 4, 8, 6m, null);
            var play = new SessionPlayProjection("operation", "cursor", sheet, null, [], [], []);
            Check(Sr5DrugDosePlayDisplay.Support(play) is null,
                "An older backend without the diagnostic must not advertise applied dose support.");
            Check(Sr5LocalPlayDisplayText.SkillPool(ordinary, null) == "Perception: 13 dice",
                "Ordinary authoritative Play pools must retain their supplied values.");

            var review = play with { Diagnostics = [new("drug-dose-review-only", "consumables", "Active Standard/Tank")] };
            Check(Sr5DrugDosePlayDisplay.Support(review) is { Heading: "Dose review only", SocialLimit: null },
                "Review-only Core must not expose applied totals even when a label names a supported active recipe.");
            Check(Sr5DrugDosePlayDisplay.Support(play with {
                Diagnostics = [new("drug-dose-play-pools", "another-capability", "Active")] }) is null,
                "A similarly named diagnostic outside the dose capability must not grant support.");

            var active = play with { Diagnostics = [new("drug-dose-play-pools", "consumables", "Core-owned message")] };
            Check(Sr5DrugDosePlayDisplay.Support(active) is { Heading: "Active dose · partial Play support",
                SocialLimit: "Social limit: 8" }, "Only the current authoritative Play limit may be displayed.");
            Check(Sr5LocalPlayDisplayText.SkillPool(con, null) == "Con: 29 dice"
                && Sr5LocalPlayDisplayText.SkillPool(negotiation, null) == "Negotiation: pool unavailable",
                "Display supplied totals as-is; a wounded null pool must stay unavailable, never zero or reconstructed.");
            Check(Sr5LocalPlayDisplayText.SkillPool(con with { UnavailableReason = "unresolved" }, null) == "Con: pool unavailable",
                "An unavailable reason must take precedence over a stale numeric pool.");
            Check(Sr5DrugDosePlayDisplay.Support(active with { Derived = sheet with { SocialLimit = null } })?.SocialLimit
                == "Social limit: unavailable", "Unknown limits must not become zero.");
            Check(Sr5DrugDosePlayDisplay.Support(active with { Derived = sheet with { SocialLimit = 0 } })?.SocialLimit
                == "Social limit: 0", "A supplied zero limit is a real result.");
            Check(Sr5DrugDosePlayDisplay.Support(active with { Derived = sheet with { UnavailableReason = "unavailable" } })
                is { Heading: "Dose totals unavailable", SocialLimit: null }
                && Sr5LocalPlayDisplayText.SkillPool(con, "unavailable") == "Con: pool unavailable",
                "An unavailable sheet must not advertise numeric dose results.");
            Check(ReferenceEquals(active.Derived, sheet) && con.Specializations.Single().DicePool == 31
                && sheet.DefensePool == 9 && sheet.PhysicalLimit == 5 && sheet.MentalLimit == 4,
                "Dose presentation must not mutate supplied pools, specializations or unrelated limits.");

            foreach (string locale in new[] { "en-US", "de-AT", "es-MX" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
                var support = Sr5DrugDosePlayDisplay.Support(active)!;
                Check(support.SocialLimit!.EndsWith(": 8", StringComparison.Ordinal), "Localized totals must preserve Core numbers.");
                if (locale == "en-US") continue;
                foreach (string source in new[] { support.Heading, support.Explanation, negotiation.UnavailableReason!,
                    Sr5DrugDosePlayDisplay.PhaseExplanation("Scheduled"), Sr5DrugDosePlayDisplay.PhaseExplanation("Active"),
                    Sr5DrugDosePlayDisplay.PhaseExplanation("Expired") })
                    Check(Sr5CareerFlowStrings.Text(source) != source, $"Missing {locale} dose copy: {source}");
            }
        }
        finally { CultureInfo.CurrentUICulture = prior; }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
