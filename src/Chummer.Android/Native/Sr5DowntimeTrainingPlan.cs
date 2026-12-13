using System.Text.Json;
using System.Text.Json.Serialization;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public enum Sr5TrainingSubject { Attribute, ActiveSkill, KnowledgeOrLanguage, SkillGroup, Other }
public enum Sr5TrainingPlanPhase { Review, Planned, Cancelled }

/// <summary>
/// A player-entered schedule, not an advancement quote or a completion receipt.
/// Dates are in-world dates (end exclusive), without device timezone or clock authority.
/// Original saved source/rule binding and operation identity survive every transition.
/// </summary>
public sealed record Sr5DowntimeTrainingPlan(
    Guid OperationId, string OwnerId, Sr5CareerWizardBinding Binding,
    Sr5TrainingSubject Subject, string Goal, DateOnly StartsOn, DateOnly EndsBefore,
    string SchedulingAuthority, Sr5TrainingPlanPhase Phase, string Digest)
{
    public const string Schema = "chummer.android.sr5.manual-training-plan.v1";
    public const string CompletionBlocker = "Saved attribute, active-skill, skill-group and knowledge/language plans can link one ordinary Core-supported Career action after explicit target selection, completion game date and GM decision. Other training remains free-form planning. Elapsed dates never grant a rating.";

    // Omit null to preserve the digest of existing v1 free-text plans.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Sr5TrainingAdvancementLink? Advancement { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Sr5TrainingAttributeAdvancementLink? AttributeAdvancement { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Sr5TrainingSkillGroupAdvancementLink? SkillGroupAdvancement { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Sr5TrainingKnowledgeAdvancementLink? KnowledgeAdvancement { get; init; }

    public bool IsExact() => OperationId != Guid.Empty && ValidText(OwnerId, 512)
        && Binding is not null && ValidText(Binding.WorkspaceId, 512)
        && Binding.WorkspaceRevision > 0 && Binding.SavedRevision == Binding.WorkspaceRevision
        && Binding.RulesetId == "sr5"
        && Binding.RuntimeFingerprint == Sr5DowntimeCalendarDesktopSession.RuntimeFingerprint
        && Sr5DowntimeCalendarPhoneProjection.IsDigest(Binding.SourceDigest)
        && Sr5DowntimeCalendarPhoneProjection.IsDigest(Binding.ContentDigest)
        && Enum.IsDefined(Subject) && Enum.IsDefined(Phase)
        && (Advancement is null || (Subject == Sr5TrainingSubject.ActiveSkill
            && Phase == Sr5TrainingPlanPhase.Planned && Advancement.IsExact(this)))
        && (AttributeAdvancement is null || (Subject == Sr5TrainingSubject.Attribute
            && Phase == Sr5TrainingPlanPhase.Planned && AttributeAdvancement.IsExact(this)))
        && (SkillGroupAdvancement is null || (Subject == Sr5TrainingSubject.SkillGroup
            && Phase == Sr5TrainingPlanPhase.Planned && SkillGroupAdvancement.IsExact(this)))
        && (KnowledgeAdvancement is null || (Subject == Sr5TrainingSubject.KnowledgeOrLanguage
            && Phase == Sr5TrainingPlanPhase.Planned && KnowledgeAdvancement.IsExact(this)))
        && ValidText(Goal, 256) && ValidText(SchedulingAuthority, 1024)
        && StartsOn.Year >= CharacterCareerCalendarRules.FirstWeekMinimumYear
        && EndsBefore.Year <= CharacterCareerCalendarRules.FirstWeekMaximumYear
        && EndsBefore > StartsOn
        && Digest == Sign(this).Digest;

    internal static Sr5DowntimeTrainingPlan Sign(Sr5DowntimeTrainingPlan plan) => plan with
    {
        Digest = Sr5DowntimeCalendarPhoneProjection.Hash(Schema + "\n" +
            JsonSerializer.Serialize(plan with { Digest = string.Empty }))
    };

    private static bool ValidText(string? value, int maximum) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximum && value == value.Trim()
        && !value.Any(char.IsControl);
}

/// <summary>
/// Uses the existing private, flushed/atomically replaced Career journal backend.
/// This separate planning ledger never writes character XML, spends Karma, advances
/// the calendar, or mutates Windows-authored sessions or the amend environment.
/// </summary>
public sealed partial class Sr5DowntimeTrainingStore(ISr5CareerCommandJournalBackend backend)
{
    private static readonly object Gate = new();
    private sealed record Ledger(string Schema, Sr5DowntimeTrainingPlan[] Plans, string Digest);
    private const int MaximumPlans = 4096;

    public static Sr5DowntimeTrainingStore CreateDefault(string directory) => new(
        new FileSr5CareerCommandJournalBackend(directory, Sr5CareerCommandJournalDomain.DowntimeTraining));

    public IReadOnlyList<Sr5DowntimeTrainingPlan> Read(string owner, string workspace)
    {
        lock (Gate) return ReadAll().Where(p => p.OwnerId == owner && p.Binding.WorkspaceId == workspace).ToArray();
    }

    public Sr5DowntimeTrainingPlan Review(string owner, Sr5CareerWizardBinding binding,
        Sr5TrainingSubject subject, string goal, DateOnly start, DateOnly end, string authority)
    {
        lock (Gate)
        {
            var all = ReadAll();
            if (all.Length >= MaximumPlans) throw new InvalidOperationException("Training plan storage is full. Preserve saved plans.");
            if (all.Any(p => p.OwnerId == owner && p.Binding.WorkspaceId == binding.WorkspaceId && p.Phase == Sr5TrainingPlanPhase.Review))
                throw new InvalidOperationException("Resume or cancel the existing training review first.");
            var review = Sr5DowntimeTrainingPlan.Sign(new(Guid.NewGuid(), owner, binding, subject,
                goal.Trim(), start, end, authority.Trim(), Sr5TrainingPlanPhase.Review, string.Empty));
            if (!review.IsExact()) throw new InvalidOperationException("Enter a training goal, valid scheduled dates and the manual scheduling authority.");
            Write([.. all, review]);
            return review;
        }
    }

    public Sr5DowntimeTrainingPlan Confirm(Sr5DowntimeTrainingPlan review, string owner, Sr5CareerWizardBinding current)
        => Transition(review, owner, current, Sr5TrainingPlanPhase.Planned);

    // This ledger links the existing Career operation; it never applies a character mutation.
    internal Sr5DowntimeTrainingPlan Link(Sr5DowntimeTrainingPlan expected, string owner,
        string workspace, Sr5TrainingAdvancementLink? link)
    {
        lock (Gate)
        {
            if (!expected.IsExact() || expected.OwnerId != owner || expected.Binding.WorkspaceId != workspace
                || expected.Phase != Sr5TrainingPlanPhase.Planned || expected.Subject != Sr5TrainingSubject.ActiveSkill)
                throw new InvalidOperationException("The original owner and saved active-skill plan are required.");
            var all = ReadAll();
            int index = Array.FindIndex(all, p => p.OperationId == expected.OperationId);
            var next = Sr5DowntimeTrainingPlan.Sign(expected with { Advancement = link });
            if (!next.IsExact()) throw new InvalidOperationException("The advancement link is inconsistent.");
            if (index >= 0 && all[index] == next) return all[index];
            if (index < 0 || all[index] != expected || expected.Advancement?.Receipt is not null)
                throw new InvalidOperationException("The original training operation changed. Reopen it; do not replay.");
            all[index] = next;
            Write(all);
            return next;
        }
    }

    internal Sr5DowntimeTrainingPlan LinkAttribute(Sr5DowntimeTrainingPlan expected, string owner,
        string workspace, Sr5TrainingAttributeAdvancementLink? link)
    {
        lock (Gate)
        {
            if (!expected.IsExact() || expected.OwnerId != owner || expected.Binding.WorkspaceId != workspace
                || expected.Phase != Sr5TrainingPlanPhase.Planned || expected.Subject != Sr5TrainingSubject.Attribute)
                throw new InvalidOperationException("The original owner and saved attribute plan are required.");
            var all = ReadAll();
            int index = Array.FindIndex(all, p => p.OperationId == expected.OperationId);
            var next = Sr5DowntimeTrainingPlan.Sign(expected with { AttributeAdvancement = link });
            if (!next.IsExact()) throw new InvalidOperationException("The attribute advancement link is inconsistent.");
            if (index >= 0 && all[index].Digest == next.Digest) return all[index];
            if (index < 0 || all[index].Digest != expected.Digest || expected.AttributeAdvancement?.Receipt is not null)
                throw new InvalidOperationException("The original training operation changed. Reopen it; do not replay.");
            all[index] = next;
            Write(all);
            return next;
        }
    }

    internal Sr5DowntimeTrainingPlan LinkSkillGroup(Sr5DowntimeTrainingPlan expected, string owner, string workspace,
        Sr5TrainingSkillGroupAdvancementLink? link) => LinkNamed(expected, owner, workspace, Sr5TrainingSubject.SkillGroup,
            expected with { SkillGroupAdvancement = link }, expected.SkillGroupAdvancement?.Receipt is not null);

    internal Sr5DowntimeTrainingPlan LinkKnowledge(Sr5DowntimeTrainingPlan expected, string owner, string workspace,
        Sr5TrainingKnowledgeAdvancementLink? link) => LinkNamed(expected, owner, workspace, Sr5TrainingSubject.KnowledgeOrLanguage,
            expected with { KnowledgeAdvancement = link }, expected.KnowledgeAdvancement?.Receipt is not null);

    private Sr5DowntimeTrainingPlan LinkNamed(Sr5DowntimeTrainingPlan expected, string owner, string workspace,
        Sr5TrainingSubject subject, Sr5DowntimeTrainingPlan candidate, bool receipted)
    {
        lock (Gate)
        {
            if (!expected.IsExact() || expected.OwnerId != owner || expected.Binding.WorkspaceId != workspace
                || expected.Phase != Sr5TrainingPlanPhase.Planned || expected.Subject != subject)
                throw new InvalidOperationException("The original owner and saved training subject are required.");
            var all = ReadAll();
            int index = Array.FindIndex(all, p => p.OperationId == expected.OperationId);
            var next = Sr5DowntimeTrainingPlan.Sign(candidate);
            if (!next.IsExact()) throw new InvalidOperationException("The training advancement link is inconsistent.");
            if (index >= 0 && all[index].Digest == next.Digest) return all[index];
            if (index < 0 || all[index].Digest != expected.Digest || receipted)
                throw new InvalidOperationException("The original training operation changed. Reopen it; do not replay.");
            all[index] = next;
            Write(all);
            return next;
        }
    }

    // Cancellation may discard a stale review, but can never remove a confirmed plan.
    public Sr5DowntimeTrainingPlan Cancel(Sr5DowntimeTrainingPlan review, string owner, string workspace)
    {
        if (review.Binding.WorkspaceId != workspace) throw new InvalidOperationException("The training review belongs to another runner.");
        return Transition(review, owner, null, Sr5TrainingPlanPhase.Cancelled);
    }

    private Sr5DowntimeTrainingPlan Transition(Sr5DowntimeTrainingPlan review, string owner,
        Sr5CareerWizardBinding? current, Sr5TrainingPlanPhase phase)
    {
        lock (Gate)
        {
            if (!review.IsExact() || review.Phase != Sr5TrainingPlanPhase.Review || review.OwnerId != owner)
                throw new InvalidOperationException("The original training review and owner are required.");
            var all = ReadAll();
            int index = Array.FindIndex(all, p => p.OperationId == review.OperationId);
            if (index < 0) throw new InvalidOperationException("The original training review is missing; do not replay it.");
            var expected = Sr5DowntimeTrainingPlan.Sign(review with { Phase = phase });
            // Read back an interrupted durable write under its ORIGINAL identity. No second write.
            if (all[index] == expected) return all[index];
            if (all[index] != review) throw new InvalidOperationException("The training operation already changed; reopen Downtime.");
            if (phase == Sr5TrainingPlanPhase.Planned && review.Binding != current)
                throw new InvalidOperationException("The saved runner changed. Cancel this review and review a new plan.");
            all[index] = expected;
            Write(all);
            return expected;
        }
    }

    private Sr5DowntimeTrainingPlan[] ReadAll()
    {
        string payload = backend.Read();
        if (payload.Length == 0) return [];
        if (payload.Length > FileSr5CareerCommandJournalBackend.MaximumBytes)
            throw new InvalidDataException("Training plan storage is oversized; preserve it.");
        using var json = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 16 });
        RequireUniqueProperties(json.RootElement);
        var ledger = JsonSerializer.Deserialize<Ledger>(payload);
        if (ledger is null || ledger.Schema != Sr5DowntimeTrainingPlan.Schema || ledger.Plans is null
            || ledger.Plans.Length > MaximumPlans || ledger.Plans.Any(p => p is null || !p.IsExact())
            || ledger.Plans.Select(p => p.OperationId).Distinct().Count() != ledger.Plans.Length
            || ledger.Plans.Where(p => p.Phase == Sr5TrainingPlanPhase.Review)
                .GroupBy(p => (p.OwnerId, p.Binding.WorkspaceId)).Any(g => g.Count() > 1)
            || ledger.Digest != Seal(ledger.Plans).Digest)
            throw new InvalidDataException("Training plan storage is inconsistent; preserve it and reopen Downtime.");
        return ledger.Plans;
    }

    private void Write(Sr5DowntimeTrainingPlan[] plans)
    {
        backend.Write(JsonSerializer.Serialize(Seal(plans)));
        // Attribute quotes contain prerequisite lists whose record equality is by
        // reference. Each validated digest covers the complete serialized plan.
        if (!ReadAll().Select(p => p.Digest).SequenceEqual(plans.Select(p => p.Digest)))
            throw new IOException("Training save needs read-back recovery. Reopen Downtime.");
    }

    private static Ledger Seal(Sr5DowntimeTrainingPlan[] plans) => new(Sr5DowntimeTrainingPlan.Schema, plans,
        Sr5DowntimeCalendarPhoneProjection.Hash(Sr5DowntimeTrainingPlan.Schema + "\n" + JsonSerializer.Serialize(plans)));

    private static void RequireUniqueProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in element.EnumerateObject())
            {
                if (!names.Add(item.Name)) throw new InvalidDataException("Duplicate training plan fields; preserve the journal.");
                RequireUniqueProperties(item.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) RequireUniqueProperties(item);
    }
}
