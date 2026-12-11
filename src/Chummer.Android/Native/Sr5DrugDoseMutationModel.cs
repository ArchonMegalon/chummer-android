using Chummer.Application.Workspaces;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

internal sealed record Sr5DrugDoseMutationReview(Sr5DrugDoseFrame Frame,
    WorkspaceWizardCommand Command, Sr5DrugDoseReview? Dose = null);
internal sealed record Sr5DrugDoseResolution(bool Resolved, bool Applied, bool CanRetry, string Message);

internal static partial class Sr5DrugDoseReviewContract
{
    internal static bool IsMutation(WorkspaceWizardAction action)
    {
#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING
        return WorkspaceDrugDoseLifecycle.IsAction(action);
#else
        return false;
#endif
    }

#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING
    internal static bool ChoiceRequired(Sr5DrugDoseReview review) => Matches(review)
        && review.Result.DrugDose!.BlockerCode == WorkspaceDrugDoseTableRules.ChoiceCode;

    internal static bool MatchesApply(Sr5DrugDoseReview review)
    {
        if (!Matches(review) || review.Result.DrugDose is not { CanApply: true, Plan: { } plan, ApplyRequest: { } apply }
            || review.Request.Action is not WorkspaceDrugDoseInspect inspect
            || apply.Action is not WorkspaceDrugDoseApply action) return false;
        return apply.WorkspaceId == review.Request.WorkspaceId
            && apply.ExpectedContentRevision == review.Request.ExpectedContentRevision
            && WorkspaceWizardTransaction.Valid(apply)
            && action.TargetDrugId == review.Stack.TargetDrugId
            && action.PlanDigest == WorkspaceDrugDoseLifecycle.PlanDigest(plan)
            && action.Time == plan.ConsumedAt && inspect.Time == plan.ConsumedAt
            && action.TableRuling == inspect.TableRuling
            && plan.TargetDrugId == review.Stack.TargetDrugId
            && plan.Doses == review.Result.DrugDose.RequestedDoses;
    }
#endif
}
