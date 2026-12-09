using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;
namespace Chummer.Presentation.Overview
{
    public sealed record CareerSkillGroupAdvanceEditorState(
        CharacterWorkspaceId WorkspaceId,
        long ContentRevision,
        IReadOnlyList<CharacterCareerSkillGroupAdvanceQuote> SkillGroups,
        int OmittedSkillGroupCount);

    public sealed record CareerSkillGroupAdvanceRequest(
        CharacterWorkspaceId WorkspaceId,
        long ExpectedContentRevision,
        CharacterCareerSkillGroupAdvanceQuote ExpectedSkillGroup,
        string ExpectedRuleDigest,
        bool Confirmed,
        Guid ExpenseId,
        DateTime ExpenseDateLocal);

    public sealed record CareerSkillSpecializationCandidate(
        CharacterCareerSkillIdentity Identity,
        string SkillName,
        string SkillCategory,
        string SkillGroup,
        int TotalBaseRating,
        int ExistingSpecializationCount,
        IReadOnlyList<CharacterCareerSkillSpecializationOption> AvailableOptions);

    public sealed record CareerSkillSpecializationEditorState(
        CharacterWorkspaceId WorkspaceId,
        long ContentRevision,
        IReadOnlyList<CareerSkillSpecializationCandidate> Skills,
        int OmittedSkillCount);

    public sealed record CareerSkillSpecializationQuoteRequest(
        CharacterWorkspaceId WorkspaceId,
        long ExpectedContentRevision,
        CharacterCareerSkillIdentity SkillIdentity,
        CharacterCareerSkillSpecializationSelection Selection);

    public sealed record CareerSkillSpecializationRequest(
        CharacterWorkspaceId WorkspaceId,
        long ExpectedContentRevision,
        CharacterCareerSkillSpecializationQuote ExpectedQuote,
        string ExpectedCharacterRevision,
        string ExpectedSourceRevision,
        string ExpectedRuleDigest,
        string ExpectedLogicalRevision,
        bool Confirmed,
        Guid SpecializationId,
        Guid ExpenseId,
        DateTime ExpenseDateLocal);

}
namespace Chummer.Android.Native
{
    public sealed partial class RunnerSessionCoordinator
    {
        public event EventHandler? Changed { add { } remove { } }
        internal ISr5CareerCheckpointOwnerAuthority CreateSkillGroupCheckpointOwnerAuthority()
            => new PreferencesSr5CareerCheckpointOwnerAuthority();
        public Task<CareerSkillGroupAdvanceEditorState?> PrepareCurrentCareerSkillGroupsAsync(CancellationToken token)
            => Task.FromResult<CareerSkillGroupAdvanceEditorState?>(null);
        public Task<CharacterCareerSkillGroupAdvanceResult?> AdvanceCurrentCareerSkillGroupAsync(CharacterCareerSkillGroupAdvanceCommand command, CancellationToken token)
            => Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(null);
        public Task<CharacterCareerSkillGroupAdvanceResult?> LookupCurrentCareerSkillGroupAsync(CharacterCareerSkillGroupAdvanceCommand command, CancellationToken token)
            => Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(null);
        public Task<CareerSkillSpecializationEditorState?> PrepareCareerSkillSpecializationAsync(CancellationToken token)
            => Task.FromResult<CareerSkillSpecializationEditorState?>(null);
        public Task<CharacterCareerSkillSpecializationQuote?> PrepareCareerSkillSpecializationQuoteAsync(CareerSkillSpecializationQuoteRequest request, CancellationToken token)
            => Task.FromResult<CharacterCareerSkillSpecializationQuote?>(null);
        public Task<Sr5CareerSpecializationApplyObservation?> ApplyCareerSkillSpecializationAsync(CareerSkillSpecializationRequest request, CancellationToken token)
            => Task.FromResult<Sr5CareerSpecializationApplyObservation?>(null);
        internal Sr5CareerSpecializationDurableCoordinator? CreateSpecializationCoordinator() => null;
        internal Task NotifySpecializationAcknowledgedAsync(Sr5CareerSpecializationDurableCoordinator authority) => Task.CompletedTask;
    }
}
namespace Chummer.Android.Platform
{
    internal static class AndroidPrivateFileDurability
    {
        // Tests here use the existing disk/cache preference model. File fsync
        // is not simulated or qualified by this managed composition.
        public static void SyncDirectory(string directory) => throw new NotSupportedException();
    }
}
