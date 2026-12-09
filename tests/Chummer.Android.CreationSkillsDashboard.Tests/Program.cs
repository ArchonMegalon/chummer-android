using Chummer.Android.Native;

// Compile the shipping predicate itself; no MAUI, Core reads or Android build.
foreach (var (hasSavedDraft, canOpenSkills, canCheck, resourceKey) in new (bool?, bool, bool, string)[]
{
    (false, false, false, "Skills.CheckAvailability"), // Fresh and blocked on a prerequisite.
    (true, false, true, "SkillsReReview.Check"),       // Actual saved draft, ordinary editor blocked.
    (null, false, true, "Skills.CheckAvailability"),  // Unknown/unloaded: check without claiming history.
    (false, true, false, "Skills.CheckAvailability"),
    (true, true, false, "SkillsReReview.Check"),
    (null, true, false, "Skills.CheckAvailability")
})
{
    var recovery = new CreationSkillsDashboardRecovery(hasSavedDraft);
    if (recovery.CanCheck(canOpenSkills) != canCheck || recovery.CheckResourceKey != resourceKey)
        throw new InvalidOperationException($"Incorrect Skills recovery offer: saved={hasSavedDraft}, editable={canOpenSkills}.");
}
Console.WriteLine("PASS: 6 shipping Skills recovery predicate cases (fresh, saved, unknown; blocked/editable).");
