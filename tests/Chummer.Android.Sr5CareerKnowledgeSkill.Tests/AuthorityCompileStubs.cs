using Chummer.Application.Characters;
using Chummer.Contracts.Characters;

namespace Chummer.Contracts.Workspaces
{
    public readonly record struct CharacterWorkspaceId(string Value);
}

namespace Chummer.Presentation.Overview
{
    using Chummer.Contracts.Workspaces;

    public sealed record CareerActiveSkillAdvanceEditorState(
        CharacterWorkspaceId WorkspaceId,
        long ContentRevision,
        IReadOnlyList<CharacterCareerActiveSkillAdvanceQuote> Skills,
        int OmittedSkillCount);

    public sealed record CareerActiveSkillAdvanceRequest(
        CharacterWorkspaceId WorkspaceId,
        long ExpectedContentRevision,
        CharacterCareerActiveSkillAdvanceQuote ExpectedSkill,
        string ExpectedRuleDigest,
        bool Confirmed,
        Guid ExpenseId,
        DateTime ExpenseDateLocal);

    public sealed record CareerKnowledgeSkillAdvanceEditorState(
        CharacterWorkspaceId WorkspaceId,
        long ContentRevision,
        IReadOnlyList<CharacterCareerKnowledgeSkillAdvanceQuote> Skills,
        int OmittedSkillCount,
        IReadOnlyList<CharacterCareerKnowledgeSkillAdvanceReceipt> RecoverableReceipts,
        int OmittedReceiptCount)
    {
        public IReadOnlyList<CharacterCareerKnowledgeSkillLearningChoice> LearningSkills { get; init; } = [];
        public IReadOnlyList<string> CustomLearningCategories { get; init; } = [];
        internal Func<string, string, CharacterCareerKnowledgeSkillLearningChoice?>? NamedLearningQuote { get; init; }
        internal Func<CharacterCareerKnowledgeSkillLearningIntent, CharacterCareerKnowledgeSkillLearningChoice?>? LearningQuote { get; init; }

        public bool TryCreateNamedLearning(string name, string category, out CharacterCareerKnowledgeSkillLearningChoice choice)
        {
            choice = NamedLearningQuote?.Invoke(name, category)!;
            return choice is not null;
        }

        // Re-resolves from this editor's saved XML and source resolver, including cold
        // retained selections absent from the finite catalog-picker choices.
        public bool TryResolveLearning(CharacterCareerKnowledgeSkillLearningIntent intent,
            out CharacterCareerKnowledgeSkillLearningChoice choice)
        {
            choice = LearningQuote is not null ? LearningQuote(intent)!
                : LearningSkills.SingleOrDefault(x => x.Intent == intent)!;
            return choice is not null;
        }

    }

    public sealed record CareerKnowledgeSkillAdvanceRequest(
        CharacterWorkspaceId WorkspaceId,
        long ExpectedContentRevision,
        CharacterCareerKnowledgeSkillAdvanceQuote ExpectedSkill,
        string ExpectedCharacterRevision,
        string ExpectedLogicalRevision,
        string ExpectedSourceRevision,
        string ExpectedRuleDigest,
        bool Confirmed,
        Guid ExpenseId,
        DateTime ExpenseDateLocal)
    {
        public CharacterCareerKnowledgeSkillLearningIntent? LearningIntent { get; init; }
    }



}

namespace Microsoft.Maui.Storage
{
    public interface IPreferences
    {
        string Get(string key, string fallback);
        void Set(string key, string value);
        void Remove(string key);
    }

    internal sealed class MemoryPreferences : IPreferences
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public string Get(string key, string fallback)
            => _values.TryGetValue(key, out string? value) ? value : fallback;

        public void Set(string key, string value) => _values[key] = value;
        public void Remove(string key) => _values.Remove(key);
    }

    public static class Preferences
    {
        public static IPreferences Default { get; } = new MemoryPreferences();
    }
}

namespace Chummer.Android.Native
{
    using Chummer.Contracts.Workspaces;

    public static class Sr5CareerWizardPage
    {
        public static string LaneToken(Sr5CareerWizardLane lane)
            => lane.ToString().ToLowerInvariant();
    }

    public interface ISr5CareerCheckpointBackend
    {
        string Read();
        void Write(string payload);
        void Remove();
    }

    public interface ISr5CareerCheckpointOwnerAuthority
    {
        Guid CurrentOwnerId { get; }
    }

    public sealed record RunnerSessionProfileStub(bool Created);
    public sealed record RunnerSessionRulesStub(string? GameEdition);

    public sealed class RunnerSessionStateStub
    {
        public object? DisplayOwnerContext { get; set; }
        public (object? OwnerContext, bool TestOnly) Session { get; set; }
        public object? ConflictState { get; set; }
        public RunnerSessionProfileStub? Profile { get; init; }
        public RunnerSessionRulesStub? Rules { get; init; }
        public CharacterWorkspaceId? WorkspaceId { get; init; }
        public long ContentRevision { get; init; }
        public long SavedRevision { get; init; }
        public bool IsDirty { get; init; }
        public string? Error { get; init; }
    }

    public sealed class RunnerSessionCoordinator
    {
        public RunnerSessionStateStub State { get; } = new();

        public Task<Chummer.Presentation.Overview.CareerKnowledgeSkillAdvanceEditorState?>
            PrepareCareerKnowledgeSkillAdvanceAsync(CancellationToken cancellationToken)
            => Task.FromResult<Chummer.Presentation.Overview.CareerKnowledgeSkillAdvanceEditorState?>(null);

        public Task<bool> ApplyCareerKnowledgeSkillAdvanceAsync(
            Chummer.Presentation.Overview.CareerKnowledgeSkillAdvanceRequest request,
            CancellationToken cancellationToken)
            => Task.FromResult(false);
    }

}

// Signature-only learning contracts copied from the frozen Application source.
// Normal advancement tests do not qualify learning/source resolution.
namespace Chummer.Application.Characters
{
public sealed record CharacterCareerKnowledgeSkillLearningIntent(Guid SkillId, Guid SourceSkillId)
{
    // Null/null preserves the original catalog-picker contract. Typed selections
    // retain both values even when their exact name resolves to a real source row.
    public string? Name { get; init; }
    public string? Category { get; init; }
    public bool MatchesQuote(CharacterCareerKnowledgeSkillAdvanceQuote quote)
        => SkillId != Guid.Empty && quote.Identity.SkillId == SkillId
            && quote.Identity.SourceSkillId == (SourceSkillId == Guid.Empty ? (Guid?)null : SourceSkillId)
            && (Name is null && Category is null ? SourceSkillId != Guid.Empty
                : !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Category)
                    && Name == quote.Name && Category == quote.SkillType && Category == quote.SkillCategory);
}

public sealed record CharacterCareerKnowledgeSkillLearningChoice(
    CharacterCareerKnowledgeSkillLearningIntent Intent,
    CharacterCareerKnowledgeSkillAdvanceQuote Quote);

}
