using Chummer.Contracts.Characters;
using Chummer.Contracts.Rulesets;
using Chummer.Presentation.Overview;
using System.Globalization;

namespace Chummer.Android.Native;

/// <summary>
/// Presentation-only boundary for the current internal phone-wizard scope.
/// This catalog labels visible routes and settings; it never grants runtime, persistence, or
/// publication authority.
/// </summary>
public static class CurrentPhoneWizardScope
{
    public static bool CoversCreationMethod(string buildMethod)
        => buildMethod is CharacterCreationBuildMethods.Priority;

    public static bool CoversCreationStage(string stepId)
        => string.Equals(
            stepId,
            CharacterCreationWizardStepIds.Resources,
            StringComparison.Ordinal);

    public static bool CoversCreationStage(
        string stepId,
        string rulesetId,
        string buildMethod,
        CharacterCreationAttributesState? attributes)
        => CoversCreationStage(stepId)
            || (stepId == CharacterCreationWizardStepIds.Attributes
                && rulesetId == RulesetDefaults.Sr5
                && CoversCreationMethod(buildMethod)
                && attributes is
                {
                    CanEdit: true,
                    Blockers.Count: 0,
                    HouseRules: null,
                    SeparateMagicPolicy: null,
                    PrerequisiteDraft:
                    {
                        BuildMethod: CharacterCreationBuildMethods.Priority,
                        HeritageSelection: { MetavariantSourceId: null },
                        TalentSelection: { Magic: null, Resonance: null, Depth: null }
                    }
                });

    public static bool CoversCareerAction(string actionId)
        => actionId is Sr5CareerWizardActionIds.AdvanceAttribute
            or Sr5CareerWizardActionIds.AdvanceActiveSkill
            or Sr5CareerWizardActionIds.BeforeRun
            or Sr5CareerWizardActionIds.Playtime
            or Sr5CareerWizardActionIds.ManageCalendarEntry;

    public static string MarkExperimental(string detail, CultureInfo? culture = null)
        => culture is null
            ? WizardStrings.Format(
                "CurrentPhoneWizard.ExperimentalRoute",
                "{0} · Experimental — not fully tested.",
                detail)
            : WizardStrings.Format(
                culture,
                "CurrentPhoneWizard.ExperimentalRoute",
                "{0} · Experimental — not fully tested.",
                detail);

    public static string ContainsExperimentalRoutes(string detail)
        => WizardStrings.Format(
            "CurrentPhoneWizard.ContainsExperimentalRoutes",
            "{0} · Includes Experimental options that are not fully tested.",
            detail);
}
