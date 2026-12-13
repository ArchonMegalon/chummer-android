using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

// The training ledger also declares these unrelated operation types. A group-only
// fixture must never accept their data or reach their confirmation paths.
public sealed record Sr5TrainingAdvancementLink
{
    public object? Receipt => throw new NotSupportedException();
    public bool IsExact(Sr5DowntimeTrainingPlan plan) => throw new NotSupportedException();
}

public sealed record Sr5TrainingAttributeAdvancementLink
{
    public CharacterCareerAttributeAdvanceReceipt? Receipt => throw new NotSupportedException();
    public bool IsExact(Sr5DowntimeTrainingPlan plan) => throw new NotSupportedException();
}

public sealed record Sr5CareerKnowledgeSkillCheckpoint
{
    public bool IsStructurallyValid() => throw new NotSupportedException();
    public Sr5CareerCheckpointPhase Phase => throw new NotSupportedException();
    public UnusedKnowledgeDraft Draft => throw new NotSupportedException();
}

public sealed record UnusedKnowledgeDraft(CharacterWorkspaceId WorkspaceId,
    long ExpectedContentRevision, CharacterCareerKnowledgeSkillAdvancePlan Plan);

internal static class Sr5CareerKnowledgeSkillCoordinator
{
    public static bool ReceiptMatchesDraft(UnusedKnowledgeDraft draft, CharacterCareerKnowledgeSkillAdvanceReceipt receipt)
        => throw new NotSupportedException();
}

internal static class Sr5WizardReceiptRecovery
{
    internal static bool Matches(WorkspaceWizardReceipt? receipt, WorkspaceWizardRequest? request,
        string? ownerId, CharacterWorkspaceId workspaceId, long currentRevision) => throw new NotSupportedException();
}
