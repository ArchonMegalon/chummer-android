using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

// UI state only. The saved catalog selects an identity; only Core can review it.
internal sealed record Sr5DrugDoseFrame(CareerSocialEntry Entry,
    CharacterCareerCustomDrugPurchaseCatalog? Catalog, string? Blocker)
{
    internal IReadOnlyList<Sr5SavedDrugDoseStatus> SavedUses { get; init; } = [];
    internal string? SavedUsesBlocker { get; init; }
    internal Sr5DrugDosePending? Pending { get; init; }
#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING
    internal WorkspaceDrugDoseTime? Clock { get; init; }
    internal string? ClockBlocker { get; init; }
#endif
}
internal sealed record Sr5SavedDrugDoseStatus(string? Name, string Phase, IReadOnlyList<string> Contributions)
{
    internal IReadOnlyList<string> Obligations { get; init; } = [];
}
internal sealed record Sr5DrugDoseReview(Sr5DrugDoseFrame Frame,
    CharacterCareerCustomDrugPurchaseCatalogRow Stack, WorkspaceWizardRequest Request, WorkspaceWizardResult Result);

internal static partial class Sr5DrugDoseReviewContract
{
    // The earlier recipe review and lifecycle contracts also exist in Core versions
    // without the owner-bound sheet projection. Require that exact read capability.
    internal static bool SavedStatusAvailable
    {
        get
        {
#if CHUMMER_CORE_DRUG_DOSE_REVIEW
            var property = typeof(CharacterSheetDerivedSection).GetProperty("DrugDoseReview");
            return property?.GetMethod is { IsPublic: true, IsStatic: false }
                && property.PropertyType == typeof(IReadOnlyList<WorkspaceDrugDoseProjection>);
#else
            return false;
#endif
        }
    }

    internal static IReadOnlyList<Sr5SavedDrugDoseStatus> SavedStatuses(JsonNode payload)
    {
#if CHUMMER_CORE_DRUG_DOSE_REVIEW
        if (!SavedStatusAvailable) return [];
        if (payload is not JsonObject sheet) throw new JsonException("Missing saved sheet.");
        // Core omits this optional field for characters without saved lifecycle state.
        if (sheet["drugDoseReview"] is null) return [];
        if (sheet["drugDoseReview"] is not JsonArray uses) throw new JsonException("Invalid saved dose projection.");
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        json.Converters.Add(new JsonStringEnumConverter<WorkspaceDrugDosePhase>());
        return uses.Select(item =>
        {
            if (item is not JsonObject fields || fields["phase"] is null
                || fields["contributions"] is not JsonArray contributionsPayload
                || contributionsPayload.Any(effect => effect is not JsonObject contribution
                    || contribution["target"] is null || contribution["delta"] is null))
                throw new JsonException("Incomplete saved dose projection.");
            var dose = fields.Deserialize<WorkspaceDrugDoseProjection>(json)
                ?? throw new JsonException("Missing saved dose projection.");
            string? Name(string key) => fields[key] is JsonValue value && value.TryGetValue<string>(out var name)
                && !string.IsNullOrWhiteSpace(name) && !Guid.TryParse(name, out _) ? name : null;
            return SavedStatus(dose, Name("displayName") ?? Name("name"));
        }).ToArray();
#else
        return [];
#endif
    }

#if CHUMMER_CORE_DRUG_DOSE_REVIEW
    internal static Sr5SavedDrugDoseStatus SavedStatus(WorkspaceDrugDoseProjection dose, string? name)
    {
        var phase = dose.Phase switch
        {
            WorkspaceDrugDosePhase.Pending => "Scheduled",
            WorkspaceDrugDosePhase.Active => "Active",
            WorkspaceDrugDosePhase.Expired => "Expired",
            _ => throw new JsonException("Unknown saved dose phase.")
        };
        if (dose.ApplicationId == Guid.Empty || dose.Contributions is null
            || dose.Contributions.Any(effect => effect is null || string.IsNullOrWhiteSpace(effect.Target)))
            throw new JsonException("Invalid saved dose contributions.");
        // Only Core's active projection is shown. Never infer effects from stock,
        // recipe evidence, timestamps, or an application/operation identifier.
        var contributions = dose.Phase == WorkspaceDrugDosePhase.Active
            ? dose.Contributions.Select(effect => $"{effect.Target}: {effect.Delta.ToString("+0.############################;-0.############################;0", CultureInfo.CurrentCulture)}").ToArray()
            : [];
        return new Sr5SavedDrugDoseStatus(name, phase, contributions)
        {
#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING
            Obligations = dose.TableEvidence?.OutstandingObligations ?? []
#endif
        };
    }
#endif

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

    internal static WorkspaceWizardRequest? Request(CharacterWorkspaceId workspace, long revision, Guid target
#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING
        , WorkspaceDrugDoseTime? time = null, WorkspaceDrugDoseTableRuling? ruling = null
#endif
        )
    {
#if CHUMMER_CORE_DRUG_DOSE_REVIEW
        var action = new WorkspaceDrugDoseInspect(target
#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING
            , time, ruling
#endif
            );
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
        lines.Add(Sr5CareerFlowStrings.Format("Initiative: {0} · Initiative dice: {1}", Number(effects.Initiative), Number(effects.InitiativeDice)));
        lines.Add(Sr5CareerFlowStrings.Format("Speed modifier: {0} · Duration modifier: {1} · Crash damage: {2}", Number(effects.Speed), Number(effects.Duration), effects.CrashDamage));
        lines.AddRange(effects.Information);
        lines.AddRange(dose.Components.Select(component => $"{component.Name} · {component.SourceBook} {component.Page}"));
        lines.Add(Sr5CareerFlowStrings.Format("Settings profile: {0}", dose.SettingsProfileId));
        return lines;
#else
        return [];
#endif
    }
}
