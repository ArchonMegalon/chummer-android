namespace Chummer.Android.Native;

// Display evidence from the existing dashboard load only. Null means that no
// usable Skills snapshot was loaded; it does not mean a saved draft exists.
internal readonly record struct CreationSkillsDashboardRecovery(bool? HasSavedDraft)
{
    internal bool CanCheck(bool canOpenSkills) => !canOpenSkills && HasSavedDraft != false;

    internal string CheckResourceKey => HasSavedDraft == true
        ? "SkillsReReview.Check"
        : "Skills.CheckAvailability";
}
