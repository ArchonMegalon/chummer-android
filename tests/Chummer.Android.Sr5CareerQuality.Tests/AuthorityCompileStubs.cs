using Chummer.Contracts.Characters;
using Chummer.Application.Owners;

namespace Chummer.Presentation
{
    public interface IChummerClient
    {
    }
    public interface IOwnerBoundCareerQualityAtomicWorkspace
    {
        Overview.ICareerQualityAtomicWorkspace ForOwner(OwnerContextStamp expectedOwner);
    }
}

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

}

#if !ANDROID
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

#endif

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
        public OwnerContextStamp? DisplayOwnerContext { get; set; }
        public RunnerSessionProfileStub? Profile { get; set; }
        public RunnerSessionRulesStub? Rules { get; set; }
        public CharacterWorkspaceId? WorkspaceId { get; set; }
        public long ContentRevision { get; set; }
        public long SavedRevision { get; set; }
        public bool IsDirty { get; set; }
        public string? Error { get; set; }
    }

    public sealed class RunnerSessionCoordinator
    {
        public RunnerSessionStateStub State { get; } = new();
        public bool IsCareerQualityOwnerCurrent(OwnerContextStamp? owner, CharacterWorkspaceId workspaceId) => false;

        public Task<CharacterCareerQualityCommitResult?> RecoverCareerQualityReceiptAsync(
            CharacterCareerQualityPlan plan, CancellationToken ct, OwnerContextStamp? owner)
            => Task.FromResult<CharacterCareerQualityCommitResult?>(null);

        public Task<Chummer.Presentation.Overview.CareerQualityAuthoritySnapshot?> ReadCareerQualityRecoverySnapshotAsync(
            CancellationToken ct, OwnerContextStamp? owner)
            => Task.FromResult<Chummer.Presentation.Overview.CareerQualityAuthoritySnapshot?>(null);

        public Task<Chummer.Presentation.Overview.CareerQualityEditorState?>
            PrepareCareerQualityAsync(CancellationToken cancellationToken, OwnerContextStamp? owner)
            => Task.FromResult<Chummer.Presentation.Overview.CareerQualityEditorState?>(null);

        public Task<Chummer.Presentation.Overview.CareerQualityReview>
            ReviewCareerQualityAsync(
                Chummer.Presentation.Overview.CareerQualityDraft draft,
                CancellationToken cancellationToken, OwnerContextStamp? owner)
            => throw new InvalidOperationException();

        public Task<Chummer.Presentation.Overview.CareerQualityConfirmation>
            ConfirmCareerQualityAsync(
                Chummer.Presentation.Overview.CareerQualityReview review,
                Guid transactionId,
                DateTime expenseDateLocal,
                CancellationToken cancellationToken, OwnerContextStamp? owner)
            => throw new InvalidOperationException();

        public Task<Chummer.Presentation.Overview.CareerQualityCorrectionConfirmation>
            CorrectCareerQualityAsync(
                Chummer.Presentation.Overview.CareerQualityCorrectionRequest request,
                CancellationToken cancellationToken, OwnerContextStamp? owner)
            => throw new InvalidOperationException();
    }

}
