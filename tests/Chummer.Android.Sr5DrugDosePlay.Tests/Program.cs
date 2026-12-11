using System.Globalization;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;

DrugDosePlayDisplayTests.Run(); // Existing no-dose/review/legacy pools and locales.
CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
var con = new CharacterSheetSkillValue("con", "Con", "CHA", 3, 29, null)
    { Specializations = [new("Fast Talk", 2, 31)] };
var sheet = new CharacterSheetDerivedSection([], [con], null, 9, 5, 4, 8, 6m, null);
var active = new SessionPlayProjection("operation", "cursor", sheet, null, [], [],
    [new("drug-dose-play-pools", "consumables", "Core-owned message")]);
var owner = new CoordinatorShape { Current = new("runner-A") };
var attempts = new List<CareerSocialEntry>();
var entryPanel = new Sr5LocalPlayPanel(owner, entry =>
{
    attempts.Add(entry);
    return Task.CompletedTask; // The page can decline navigation when another action owns its gate.
});
var savedDoses = entryPanel.RenderEntryForCheck();
savedDoses.Click();
Check(savedDoses.IsEnabled, "An unaccepted navigation must leave Saved doses available.");
savedDoses.Click();
Check(attempts.Count == 2 && attempts.All(entry => entry == owner.Current),
    "Retry must hand off the runner originally displayed.");
var replacement = entryPanel.RenderEntryForCheck();
savedDoses.Click();
Check(attempts.Count == 2, "A removed button must not open another review.");
owner.Current = new("runner-B");
replacement.Click();
Check(attempts.Count == 2, "A previous runner's button must not open the current runner.");
var currentDoseButton = entryPanel.RenderEntryForCheck();
currentDoseButton.Click();
Check(attempts.Count == 3 && attempts[^1] == owner.Current, "The new runner must open its own dose review.");

var panel = new Sr5LocalPlayPanel();
const string missing = "High Pain Tolerance from this dose could not be verified. Check wound modifiers for Con and Negotiation at the table.";
const string refused = "Active dose High Pain Tolerance: existing rating 2 plus requested rating 2 exceeds selected limit 3; partial grants are not admitted.";

Check(Support(active).Tolerance == missing, "A new/legacy runtime without a receipt must explain missing accepted authority.");
Check(Support(active).Explanation.Contains("Check the selected action before spending Edge.", StringComparison.Ordinal)
    && Support(active).Explanation.Contains("Resolve crash and addiction at the table.", StringComparison.Ordinal),
    "The retained scope, Core action eligibility and separate aftermath must stay visible.");
var unknown = active with { Derived = sheet with { SocialLimit = null,
    Skills = [con with { DicePool = null, Specializations = [], UnavailableReason = refused }] },
    Diagnostics = [.. active.Diagnostics, new("drug-dose-tolerance-unavailable", "consumables", refused)] };
Check(Support(unknown).Tolerance == "Dose High Pain Tolerance unavailable: " + refused,
    "Refusals must preserve the exact Core reason without inventing a partial grant.");
Check(Support(unknown).SocialLimit == "Social limit: unavailable", "Refused grants must keep null limits unknown.");
Check(Sr5LocalPlayDisplayText.SkillPool(unknown.Derived.Skills.Single(), null) == "Con: pool unavailable",
    "Refused pools must stay unavailable.");
Check(Support(active with { Diagnostics = [.. active.Diagnostics,
    new("drug-dose-tolerance-unavailable", "another-capability", refused)] }).Tolerance == missing,
    "Other diagnostic capabilities must not supply dose authority or reasons.");

#if TEST_NEW_CORE_CONTRACT
var evidence = new CharacterSheetDrugDoseTolerance(2, 1, 2, 3, new string('a', 64), new(), null);
var accepted = active with { Derived = sheet with { DrugDoseSocialTolerance = evidence } };
#if CHUMMER_CORE_DRUG_DOSE_SOCIAL_TOLERANCE
Check(Support(accepted).Tolerance == "High Pain Tolerance from this dose: rating 2. The available Con and Negotiation pools include the wound modifier.",
    "Only a source-bound accepted receipt may substantiate the wound explanation.");
Check(Support(accepted with { Diagnostics = [.. active.Diagnostics,
    new("drug-dose-tolerance-unavailable", "consumables", refused)] }).Tolerance!.EndsWith(refused, StringComparison.Ordinal),
    "A Core refusal diagnostic must not be hidden by inconsistent accepted evidence.");
Check(Sr5DrugDosePlayDisplay.Support(accepted with { Diagnostics = [] }) is null,
    "A retained receipt alone must not grant active dose support after expiry.");
var selectedRating = accepted with { Derived = accepted.Derived with {
    DrugDoseSocialTolerance = evidence with { RequestedRating = 9, ExistingRating = 9, AcceptedRating = 1 } } };
Check(Support(selectedRating).Tolerance!.Contains("rating 1.", StringComparison.Ordinal),
    "Display Core's accepted value, never add existing/requested ratings or infer a bonus.");
foreach (var incomplete in new[] {
    evidence with { AcceptedRating = null }, evidence with { Condition = null },
    evidence with { SourceDigest = null }, evidence with { SourceDigest = "" },
    evidence with { AcceptedRating = -1 } })
    Check(Support(accepted with { Derived = accepted.Derived with { DrugDoseSocialTolerance = incomplete } }).Tolerance == missing,
        "Incomplete evidence must not claim wound support.");
var refusedReceipt = unknown with { Derived = unknown.Derived with { DrugDoseSocialTolerance =
    evidence with { AcceptedRating = null, Condition = null, UnavailableReason = refused } }, Diagnostics = active.Diagnostics };
Check(Support(refusedReceipt).Tolerance!.EndsWith(refused, StringComparison.Ordinal),
    "The receipt's reason must be displayed even without a separate diagnostic.");
Check(Support(accepted with { Derived = accepted.Derived with { DrugDoseSocialTolerance =
    evidence with { UnavailableReason = refused } } }).Tolerance!.EndsWith(refused, StringComparison.Ordinal),
    "A refusal must take precedence over a stale accepted number.");
Check(Support(accepted with { Derived = accepted.Derived with { UnavailableReason = "unavailable" } })
    is { Tolerance: null, SocialLimit: null }, "An unavailable sheet must not advertise tolerance evidence.");
foreach (string locale in new[] { "en-US", "de-AT", "es-MX" })
{
    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
    var labels = panel.RenderForCheck(accepted);
    var tolerance = labels.Single(l => l.AutomationId == "sr5-local-play-drug-dose-tolerance").Text;
    Check(tolerance == Support(accepted).Tolerance && tolerance.Contains('2'), "The native row must render Core's accepted rating.");
    if (locale != "en-US")
        Check(!tolerance.StartsWith("High Pain Tolerance from this dose", StringComparison.Ordinal), "The accepted rating template must be localized.");
}
Console.WriteLine("PASS: Core #192 receipt presentation, selected rating, missing/refused evidence and native tolerance selector.");
#else
Check(Support(accepted).Tolerance == missing,
    "Package-only/absent selected source must retain fallback even if the test DTO happens to have the member.");
Console.WriteLine("PASS: new DTO with unavailable selected source retains legacy presentation.");
#endif
#else
#if CHUMMER_CORE_DRUG_DOSE_SOCIAL_TOLERANCE
#error Legacy source must not select the tolerance macro.
#endif
Console.WriteLine("PASS: legacy contract compiles without any tolerance type/member.");
#endif

foreach (string locale in new[] { "en-US", "de-AT", "es-MX" })
{
    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
    var missingLabels = panel.RenderForCheck(active);
    Check(missingLabels.Single(l => l.AutomationId == "sr5-local-play-drug-dose-tolerance").Text == Support(active).Tolerance,
        "The native fallback row must remain visible.");
    Check(missingLabels.Single(l => l.AutomationId == "sr5-local-play-drug-dose-social-limit").Text.EndsWith(": 8", StringComparison.Ordinal),
        "The existing social limit selector must preserve the authoritative number.");
    Check(panel.RenderForCheck(unknown).Single(l => l.AutomationId == "sr5-local-play-drug-dose-tolerance").Text
        .EndsWith(refused, StringComparison.Ordinal), "Localize only the label; preserve the Core reason verbatim.");
    if (locale != "en-US") Check(Support(active).Tolerance != missing, "Localize missing authority copy.");
}
CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
foreach (string phase in new[] { "Scheduled", "Expired", "Healed", "Active" })
{
    // Review/phase names alone (including a healed/expired projection) confer no
    // authority. Core owns the clock, damage state and active-dose diagnostic.
    var noDoseAuthority = active with { Diagnostics = [new("status", "consumables", phase)] };
    Check(panel.RenderForCheck(noDoseAuthority).Count == 0, "Phase names must not manufacture active dose support.");
}
Check(panel.RenderForCheck(null).Count == 0, "No-projection rendering must have no dose totals.");
Check(panel.RenderForCheck(active with { Diagnostics = [new("drug-dose-review-only", "consumables", "Active")] })
    .All(l => l.AutomationId != "sr5-local-play-drug-dose-tolerance" && l.AutomationId != "sr5-local-play-drug-dose-social-limit"),
    "Review-only projections must not advertise applied values.");
Check(ReferenceEquals(active.Derived, sheet) && con.DicePool == 29 && con.Specializations.Single().DicePool == 31
    && sheet.DefensePool == 9, "Rendering must not mutate supplied results or specializations.");

var root = new DirectoryInfo(AppContext.BaseDirectory);
while (root is not null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent;
Check(root is not null, "Cannot find repository resources.");
foreach (string suffix in new[] { "", ".de", ".es" })
{
    var xml = XDocument.Load(Path.Combine(root!.FullName, "src/Chummer.Android/Resources/Localization",
        "Sr5CareerFlowStrings" + suffix + ".resx"));
    Check(!xml.Root!.Elements("data").GroupBy(d => (string)d.Attribute("name")!, StringComparer.OrdinalIgnoreCase)
        .Any(g => g.Count() > 1), "Resource keys must remain unique ignoring case.");
}
Console.WriteLine("PASS: actual Android display/panel source, legacy regressions, EN/DE/ES resources and read-only rendering (modeled DTO/UI seams; no Core/MAUI execution).");

static Sr5DrugDosePlaySupport Support(SessionPlayProjection play) => Sr5DrugDosePlayDisplay.Support(play)
    ?? throw new InvalidOperationException("Missing support.");
static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
