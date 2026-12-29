using System.Text.Json;
using Chummer.Contracts.Characters;
using Microsoft.Maui.Storage;

namespace Chummer.Android.Native;

// A lost reply can bring a purchase started in Downtime to the ordinary
// Career receipt page. Save the original receipt before that page clears
// its checkpoint. The current rating may change again before Training opens.
internal static class Sr5TrainingReceiptRetention
{
    internal static Func<bool> Capture(RunnerSessionCoordinator coordinator,
        Func<Sr5DowntimeTrainingStore, string?, Func<bool>, bool> retain,
        Sr5DowntimeTrainingStore? trainingStore = null)
    {
        // The same account can return to exactly the same saved revision while
        // a receipt is open or the journal read is waiting behind another writer.
        long activation = coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration;
        var issued = coordinator.State;
        var displayOwner = issued.DisplayOwnerContext;
        var session = issued.Session.OwnerContext;
        var workspace = issued.WorkspaceId;
        long revision = issued.ContentRevision;
        bool Current()
        {
            var state = coordinator.State;
            return coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration == activation
                && state.DisplayOwnerContext == displayOwner
                && state.Session.OwnerContext == session
                && workspace is not null && state.WorkspaceId == workspace
                && state.ConflictState is null && !state.IsDirty && string.IsNullOrWhiteSpace(state.Error)
                && state.ContentRevision == revision && state.SavedRevision == state.ContentRevision;
        }

        return () =>
        {
            if (!Current()) return false;
            try
            {
                var store = trainingStore ?? Sr5DowntimeTrainingStore.CreateDefault(FileSystem.Current.AppDataDirectory);
                string? owner = displayOwner is { IsValid: true } stamp
                    ? stamp.Owner.NormalizedValue : null;
                return retain(store, owner, Current) && Current();
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                // A failed read or interrupted replace leaves the Career checkpoint intact.
                return false;
            }
        };
    }
}

public sealed partial class Sr5DowntimeTrainingStore
{
    // A training screen has already linked its receipt. Before releasing the
    // Career checkpoint, read back that exact plan on the same device.
    internal bool HasLinkedReceipt(Sr5DowntimeTrainingPlan expected)
    {
        if (!expected.IsExact() || (expected.Advancement?.Receipt is null
            && expected.AttributeAdvancement?.Receipt is null
            && expected.KnowledgeAdvancement?.Receipt is null)) return false;
        lock (Gate)
        {
            var matches = ReadAll().Where(p => p.OperationId == expected.OperationId).Take(2).ToArray();
            return matches.Length == 1 && matches[0].Digest == expected.Digest;
        }
    }

    internal bool RetainReceipt(string? owner, Func<bool> current,
        Sr5CareerDraftCheckpoint applied, Sr5CareerActiveSkillReceipt receipt)
        => applied.Phase == Sr5CareerCheckpointPhase.Applied && applied.Version >= 3
            && RetainReceipt(owner, current, applied.WorkspaceId, applied.ActionId, plan =>
        {
            if (plan.Advancement is not { } link
                || (applied with { Phase = link.Checkpoint.Phase, Version = link.Checkpoint.Version }) != link.Checkpoint)
                return null;
            return plan with { Advancement = link with { Receipt = receipt } };
        });

    internal bool RetainReceipt(string? owner, Func<bool> current,
        Sr5CareerAttributeCheckpoint applied, CharacterCareerAttributeAdvanceReceipt receipt)
        => applied.Phase == Sr5CareerCheckpointPhase.Applied && applied.Version >= 3
            && RetainReceipt(owner, current, applied.Draft.WorkspaceId.Value, applied.Draft.Plan.ExpenseId, plan =>
        {
            if (plan.AttributeAdvancement is not { } link
                || !SameReview(applied with { Phase = link.Checkpoint.Phase, Version = link.Checkpoint.Version }, link.Checkpoint))
                return null;
            return plan with { AttributeAdvancement = link with { Receipt = receipt } };
        });

    internal bool RetainReceipt(string? owner, Func<bool> current,
        Sr5CareerKnowledgeSkillCheckpoint applied, CharacterCareerKnowledgeSkillAdvanceReceipt receipt)
        => applied.Phase == Sr5CareerCheckpointPhase.Applied && applied.Version >= 3
            && RetainReceipt(owner, current, applied.Draft.WorkspaceId.Value, applied.Draft.Plan.ExpenseId, plan =>
        {
            if (plan.KnowledgeAdvancement is not { } link
                || !SameReview(applied with { Phase = link.Checkpoint.Phase, Version = link.Checkpoint.Version }, link.Checkpoint))
                return null;
            return plan with { KnowledgeAdvancement = link with { Receipt = receipt } };
        });

    // Quoted prerequisites can contain collections with reference equality.
    private static bool SameReview<T>(T applied, T reviewed)
        => JsonSerializer.Serialize(applied) == JsonSerializer.Serialize(reviewed);

    private bool RetainReceipt(string? owner, Func<bool> current, string workspace, Guid action,
        Func<Sr5DowntimeTrainingPlan, Sr5DowntimeTrainingPlan?> associate)
    {
        lock (Gate)
        {
            if (!current() || action == Guid.Empty) return false;
            var plans = ReadAll();
            int found = -1;
            for (int i = 0; i < plans.Length; i++)
            {
                var p = plans[i];
                if (p.Advancement?.Checkpoint.ActionId != action
                    && p.AttributeAdvancement?.Checkpoint.Draft.Plan.ExpenseId != action
                    && p.KnowledgeAdvancement?.Checkpoint.Draft.Plan.ExpenseId != action)
                    continue;
                if (found >= 0 || p.OwnerId != owner || p.Binding.WorkspaceId != workspace) return false;
                found = i;
            }
            if (found < 0) return current(); // An ordinary Career purchase has no training link.
            var saved = plans[found];
            if (associate(saved) is not { } updated) return false;
            var next = Sr5DowntimeTrainingPlan.Sign(updated);
            if (!next.IsExact() || !current()) return false;
            if (next.Digest == saved.Digest) return true; // Prior link committed before interruption.
            if (saved.Advancement?.Receipt is not null || saved.AttributeAdvancement?.Receipt is not null
                || saved.KnowledgeAdvancement?.Receipt is not null)
                return false;
            plans[found] = next;
            Write(plans);
            return current();
        }
    }
}
