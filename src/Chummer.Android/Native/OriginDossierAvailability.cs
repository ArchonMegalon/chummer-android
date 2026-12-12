using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

internal static class OriginDossierAvailability
{
    internal static string? BlockReasonKey(CharacterOverviewState display)
    {
        // The current wizard can reflect a method change before the profile is
        // reloaded. Never borrow a projection from another runner or revision.
        if (display.CreationWizard is { } wizard
            && wizard.WorkspaceId == display.WorkspaceId?.Value
            && wizard.WorkspaceRevision == display.ContentRevision)
            return BlockReasonKey(wizard.RulesetId, wizard.BuildMethod);

        return BlockReasonKey(display.Rules?.GameEdition ?? display.ActiveWorkspace?.RulesetId,
            display.Profile?.BuildMethod);
    }

    internal static string? BlockReasonKey(string? rulesetId, string? buildMethod)
    {
        string method = Normalize(buildMethod);
        return Normalize(rulesetId) switch
        {
            "sr5" when method == Normalize(CharacterCreationBuildMethods.LifeModules)
                || method == "lifemodules" => "Origin.DossierOwnedByLifeModules",
            "sr6" when method == Normalize(Sr6CharacterCreationBuildMethods.LifePath)
                => "Origin.DossierOwnedByLifePath",
            _ => null
        };
    }

    // Wire IDs and their normalized storage forms, never translated labels.
    private static string Normalize(string? value)
        => new((value ?? string.Empty).Where(character =>
            character != '-' && character != '_' && !char.IsWhiteSpace(character))
            .Select(char.ToLowerInvariant).ToArray());
}
