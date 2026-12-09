using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

/// <summary>References the existing Career checkpoint and original receipt; never a transaction engine.</summary>
public sealed record Sr5TrainingSkillGroupAdvancementLink(
    Sr5CareerWizardBinding Binding, Sr5CareerSkillGroupCheckpoint Checkpoint,
    DateOnly CompletedOn, string GmDecision, CharacterCareerSkillGroupAdvanceReceipt? Receipt = null)
{
    public bool IsExact(Sr5DowntimeTrainingPlan plan) => Checkpoint is not null
        && Sr5TrainingNamedLinkRules.IsExact(plan, Binding, CompletedOn, GmDecision)
        && Checkpoint.IsStructurallyValid() && Checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed
        && Checkpoint.Draft.WorkspaceId.Value == Binding.WorkspaceId
        && Checkpoint.Draft.ExpectedContentRevision == Binding.WorkspaceRevision
        && Checkpoint.Draft.Plan.ExpenseDateLocal == CompletedOn.ToDateTime(TimeOnly.MinValue)
        && (Receipt is null || Sr5CareerSkillGroupCoordinator.ReceiptMatchesDraft(Checkpoint.Draft, Receipt));
}

public sealed record Sr5TrainingKnowledgeAdvancementLink(
    Sr5CareerWizardBinding Binding, Sr5CareerKnowledgeSkillCheckpoint Checkpoint,
    DateOnly CompletedOn, string GmDecision, CharacterCareerKnowledgeSkillAdvanceReceipt? Receipt = null)
{
    public bool IsExact(Sr5DowntimeTrainingPlan plan) => Checkpoint is not null
        && Sr5TrainingNamedLinkRules.IsExact(plan, Binding, CompletedOn, GmDecision)
        && Checkpoint.IsStructurallyValid() && Checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed
        && Checkpoint.Draft.WorkspaceId.Value == Binding.WorkspaceId
        && Checkpoint.Draft.ExpectedContentRevision == Binding.WorkspaceRevision
        && Checkpoint.Draft.Plan.ExpenseDateLocal == CompletedOn.ToDateTime(TimeOnly.MinValue)
        && (Receipt is null || Sr5CareerKnowledgeSkillCoordinator.ReceiptMatchesDraft(Checkpoint.Draft, Receipt));
}

internal static class Sr5TrainingNamedLinkRules
{
    internal static bool IsExact(Sr5DowntimeTrainingPlan plan, Sr5CareerWizardBinding binding, DateOnly date, string gm)
        => binding is not null && binding.WorkspaceId == plan.Binding.WorkspaceId && binding.RulesetId == "sr5"
        && binding.RuntimeFingerprint == plan.Binding.RuntimeFingerprint
        && binding.WorkspaceRevision >= plan.Binding.WorkspaceRevision && binding.SavedRevision == binding.WorkspaceRevision
        && Sr5DowntimeCalendarPhoneProjection.IsDigest(binding.ContentDigest)
        && Sr5DowntimeCalendarPhoneProjection.IsDigest(binding.SourceDigest)
        && date >= plan.StartsOn && date.Year <= CharacterCareerCalendarRules.FirstWeekMaximumYear
        && !string.IsNullOrWhiteSpace(gm) && gm == gm.Trim() && gm.Length <= 1024 && !gm.Any(char.IsControl);
}
