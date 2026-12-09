using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

/// <summary>A durable reference to the ordinary active-skill operation, never a second transaction.</summary>
public sealed record Sr5TrainingAdvancementLink(
    Sr5CareerWizardBinding Binding, Sr5CareerDraftCheckpoint Checkpoint,
    DateOnly CompletedOn, string GmDecision, Sr5CareerActiveSkillReceipt? Receipt = null)
{
    public bool IsExact(Sr5DowntimeTrainingPlan plan) => Binding is not null && Checkpoint is not null
        && Binding.WorkspaceId == plan.Binding.WorkspaceId && Binding.RulesetId == "sr5"
        && Binding.RuntimeFingerprint == plan.Binding.RuntimeFingerprint
        && Binding.WorkspaceRevision >= plan.Binding.WorkspaceRevision
        && Binding.SavedRevision == Binding.WorkspaceRevision
        && Sr5DowntimeCalendarPhoneProjection.IsDigest(Binding.ContentDigest)
        && Sr5DowntimeCalendarPhoneProjection.IsDigest(Binding.SourceDigest)
        && Checkpoint.IsStructurallyValid() && Checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed
        && Checkpoint.WorkspaceId == Binding.WorkspaceId
        && Checkpoint.ExpectedContentRevision == Binding.WorkspaceRevision
        && CompletedOn >= plan.StartsOn && CompletedOn.Year <= Chummer.Contracts.Characters.CharacterCareerCalendarRules.FirstWeekMaximumYear
        && Checkpoint.ExpenseDateLocal == CompletedOn.ToDateTime(TimeOnly.MinValue)
        && !string.IsNullOrWhiteSpace(GmDecision) && GmDecision == GmDecision.Trim()
        && GmDecision.Length <= 1024 && !GmDecision.Any(char.IsControl)
        && (Receipt is null || Sr5CareerDraftCheckpointStore.ReceiptMatchesCheckpoint(
            Checkpoint with { Phase = Sr5CareerCheckpointPhase.Applied, Version = Checkpoint.Version + 2 }, Receipt));
}

/// <summary>A reference to the existing typed Attribute checkpoint and its original receipt.</summary>
public sealed record Sr5TrainingAttributeAdvancementLink(
    Sr5CareerWizardBinding Binding, Sr5CareerAttributeCheckpoint Checkpoint,
    DateOnly CompletedOn, string GmDecision,
    Chummer.Contracts.Characters.CharacterCareerAttributeAdvanceReceipt? Receipt = null)
{
    public bool IsExact(Sr5DowntimeTrainingPlan plan) => Binding is not null && Checkpoint is not null
        && Binding.WorkspaceId == plan.Binding.WorkspaceId && Binding.RulesetId == "sr5"
        && Binding.RuntimeFingerprint == plan.Binding.RuntimeFingerprint
        && Binding.WorkspaceRevision >= plan.Binding.WorkspaceRevision
        && Binding.SavedRevision == Binding.WorkspaceRevision
        && Sr5DowntimeCalendarPhoneProjection.IsDigest(Binding.ContentDigest)
        && Sr5DowntimeCalendarPhoneProjection.IsDigest(Binding.SourceDigest)
        && Checkpoint.IsStructurallyValid() && Checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed
        && Checkpoint.Draft.WorkspaceId.Value == Binding.WorkspaceId
        && Checkpoint.Draft.ExpectedContentRevision == Binding.WorkspaceRevision
        && CompletedOn >= plan.StartsOn
        && CompletedOn.Year <= Chummer.Contracts.Characters.CharacterCareerCalendarRules.FirstWeekMaximumYear
        && Checkpoint.Draft.Plan.ExpenseDateLocal == CompletedOn.ToDateTime(TimeOnly.MinValue)
        && !string.IsNullOrWhiteSpace(GmDecision) && GmDecision == GmDecision.Trim()
        && GmDecision.Length <= 1024 && !GmDecision.Any(char.IsControl)
        && (Receipt is null || Sr5CareerAttributeCoordinator.ReceiptMatchesDraft(Checkpoint.Draft, Receipt));
}
