using System.Globalization;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

// UI state only. The saved catalog selects an identity; only Core can review it.
internal sealed record Sr5DrugDoseFrame(CareerSocialEntry Entry,
    CharacterCareerCustomDrugPurchaseCatalog? Catalog, string? Blocker);
internal sealed record Sr5DrugDoseReview(Sr5DrugDoseFrame Frame,
    CharacterCareerCustomDrugPurchaseCatalogRow Stack, WorkspaceWizardRequest Request, WorkspaceWizardResult Result);

internal static class Sr5DrugDoseReviewContract
{
    internal const string Unavailable = "Dose review is unavailable in this Core version. No dose was consumed. Restore a Core version with a supported dose review, then reopen the saved runner.";
    internal static bool Available
    {
        get
        {
#if CHUMMER_CORE_DRUG_DOSE_REVIEW
            return true;
#else
            return false;
#endif
        }
    }

    // Purchase bounds and prices are not consumption permission. In particular a
    // full stack or insufficient Nuyen must not be interpreted on the phone.
    internal static bool CanChoose(CharacterCareerCustomDrugPurchaseCatalogRow row)
        => row.TargetDrugId != Guid.Empty && row.CurrentQuantity >= 1m;

    internal static WorkspaceWizardRequest? Request(CharacterWorkspaceId workspace, long revision, Guid target)
    {
#if CHUMMER_CORE_DRUG_DOSE_REVIEW
        var action = new WorkspaceDrugDoseInspect(target);
        return new(workspace, revision, WorkspaceWizardTransaction.OperationIdentity(workspace, revision, action), action);
#else
        return null;
#endif
    }

    internal static bool Matches(Sr5DrugDoseReview review)
    {
#if CHUMMER_CORE_DRUG_DOSE_REVIEW
        var entry = review.Frame.Entry;
        return review.Request.Action is WorkspaceDrugDoseInspect action
            && action.TargetDrugId == review.Stack.TargetDrugId
            && review.Request.WorkspaceId == entry.Runner.WorkspaceId
            && review.Request.ExpectedContentRevision == entry.Runner.ContentRevision
            && review.Request.OperationId != Guid.Empty
            && review.Result.DrugDose is { } dose
            && dose.WorkspaceId == review.Request.WorkspaceId
            && dose.OwnerId == entry.Owner.Owner.NormalizedValue
            && dose.ContentRevision == review.Request.ExpectedContentRevision
            && dose.OperationId == review.Request.OperationId
            && dose.TargetDrugId == action.TargetDrugId
            && dose.StockQuantity == review.Stack.CurrentQuantity
            && dose.StockQuantity >= dose.RequestedDoses && dose.RequestedDoses > 0m
            && new[] { dose.RecipeDigest, dose.CatalogDigest, dose.RulesDigest, dose.RuleStateDigest }
                .All(value => value is { Length: 64 } && value.All(Uri.IsHexDigit))
            && !string.IsNullOrWhiteSpace(dose.SettingsProfileId);
#else
        return false;
#endif
    }

    internal static string Refusal(Sr5DrugDoseReview review)
    {
#if CHUMMER_CORE_DRUG_DOSE_REVIEW
        if (Matches(review) && !string.IsNullOrWhiteSpace(review.Result.DrugDose!.BlockerReason))
            return review.Result.DrugDose.BlockerReason;
#endif
        return "The selected recipe could not be verified. Reload the runner and choose the stack again.";
    }

    internal static IReadOnlyList<string> Evidence(Sr5DrugDoseReview review)
    {
#if CHUMMER_CORE_DRUG_DOSE_REVIEW
        if (!Matches(review)) return [];
        var dose = review.Result.DrugDose!;
        var effects = dose.RecipeEffects;
        string Number(decimal value) => value.ToString("+0.############################;-0.############################;0", CultureInfo.CurrentCulture);
        var lines = new List<string>();
        lines.AddRange(effects.Attributes.Select(effect => $"{effect.Attribute}: {Number(effect.Value)}"));
        lines.AddRange(effects.Limits.Select(effect => $"{effect.Limit}: {Number(effect.Value)}"));
        lines.AddRange(effects.Qualities.Select(effect => $"{effect.Name}: {effect.Rating}"));
        lines.Add($"Initiative: {Number(effects.Initiative)} · Initiative dice: {Number(effects.InitiativeDice)}");
        lines.Add($"Speed modifier: {Number(effects.Speed)} · Duration modifier: {Number(effects.Duration)} · Crash damage: {effects.CrashDamage}");
        lines.AddRange(effects.Information);
        lines.AddRange(dose.Components.Select(component => $"{component.Name} · {component.SourceBook} {component.Page}"));
        lines.Add($"Settings profile: {dose.SettingsProfileId}");
        return lines;
#else
        return [];
#endif
    }
}
