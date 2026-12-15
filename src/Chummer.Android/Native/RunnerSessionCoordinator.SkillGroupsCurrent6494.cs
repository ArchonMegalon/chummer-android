using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;
namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    internal ISr5CareerCheckpointOwnerAuthority CreateSkillGroupCheckpointOwnerAuthority()
        => new Sr5CareerSkillGroupOwnerAuthority(_damageJournalOwnerAccessor, new PreferencesSr5CareerCheckpointOwnerAuthority());

    private T WithCurrentSkillGroupOwner<T>(OwnerContextStamp expected, CharacterWorkspaceId id, Func<T> action)
    {
        if (_damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor authority || !authority.TryAcquire(expected, out var lease))
            throw new InvalidOperationException("The skill-group owner changed.");
        using (lease)
        {
            RequireCurrentSkillGroupOwner(expected, id);
            var result = action();
            RequireCurrentSkillGroupOwner(expected, id);
            return result;
        }
    }
    private void RequireCurrentSkillGroupOwner(OwnerContextStamp expected, CharacterWorkspaceId id)
    {
        if (_disposed || _damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor authority
            || authority.Capture() != expected || State.WorkspaceId != id || State.IsDirty
            || State.ContentRevision != State.SavedRevision || State.ConflictState is not null
            || State.Error is not null || State.DisplayOwnerContext != expected
            || State.Session.OwnerContext != expected || _shellPresenter.State.OwnerContext != expected)
            throw new InvalidOperationException("The clean skill-group owner and runner changed.");
    }

    public async Task<CareerSkillGroupAdvanceEditorState?> PrepareCurrentCareerSkillGroupsAsync(CancellationToken token = default)
    {
        if (_careerSkillGroupService is null || !TryCaptureNativeDisplayOwner(out var captured) || captured is not { } owner) return null;
        if (State.WorkspaceId is not { } id) return null;
        long revision = State.ContentRevision;
        var read = await _client.GetWorkspaceAsync(id, token).ConfigureAwait(false);
        RequireCurrentSkillGroupOwner(owner, id);
        if (!read.Success || read.Value is not { } snapshot
            || snapshot.Id != id || snapshot.ContentRevision != revision || snapshot.SavedRevision != revision
            || snapshot.Document.Format != WorkspaceDocumentFormat.NativeXml || snapshot.Document.RulesetId != "sr5")
            return null;
        var editor = await Task.Run(() => WithCurrentSkillGroupOwner(owner, id, () =>
        {
            var identities = AndroidCharacterCareerSkillGroupAdvanceWorkspace.ReadSavedGroupIdentities(snapshot.Document.Content);
            token.ThrowIfCancellationRequested();
            var results = _careerSkillGroupService.QuoteGroups(id, identities, token);
            token.ThrowIfCancellationRequested();
            if (results is null || results.Count != identities.Length)
                throw new InvalidOperationException("The skill-group preview is no longer current.");
            var available = new List<CharacterCareerSkillGroupAdvanceQuote>(identities.Length);
            for (int index = 0; index < identities.Length; index++)
            {
                token.ThrowIfCancellationRequested();
                var identity = identities[index];
                var result = results[index];
                if (result.Binding is { } binding)
                {
                    if (binding.WorkspaceId != id || binding.WorkspaceRevision != revision || binding.Quote.Identity != identity)
                        throw new InvalidOperationException("The skill-group preview is no longer current.");
                    available.Add(binding.Quote);
                }
                else if (result.Outcome is not (CharacterCareerSkillGroupAdvanceServiceOutcome.Unavailable
                    or CharacterCareerSkillGroupAdvanceServiceOutcome.Missing or CharacterCareerSkillGroupAdvanceServiceOutcome.Blocked))
                    throw new InvalidOperationException("The skill-group preview is no longer current.");
            }
            return new CareerSkillGroupAdvanceEditorState(id, revision,
                available.OrderBy(q => q.Name, StringComparer.Ordinal).ThenBy(q => q.Identity.InternalId).ToArray(),
                identities.Length - available.Count);
        }), token).ConfigureAwait(false);
        RequireCurrentSkillGroupOwner(owner, id);
        if (State.ContentRevision != revision) throw new InvalidOperationException("The skill-group revision changed.");
        return editor;
    }

    public Task<CharacterCareerSkillGroupAdvanceResult?> AdvanceCurrentCareerSkillGroupAsync(
        CharacterCareerSkillGroupAdvanceCommand command, CancellationToken token = default)
        => RunCurrentSkillGroupCommandAsync(command, false, token);
    public Task<CharacterCareerSkillGroupAdvanceResult?> LookupCurrentCareerSkillGroupAsync(
        CharacterCareerSkillGroupAdvanceCommand command, CancellationToken token = default)
        => RunCurrentSkillGroupCommandAsync(command, true, token);

    private async Task<CharacterCareerSkillGroupAdvanceResult?> RunCurrentSkillGroupCommandAsync(
        CharacterCareerSkillGroupAdvanceCommand command, bool lookupOnly, CancellationToken token)
    {
        if (_careerSkillGroupService is null || !TryCaptureNativeDisplayOwner(out var captured) || captured is not { } owner) return null;
        if (!CharacterCareerSkillGroupAdvanceServiceIntegrity.TryComputeCommandDigest(command, out var digest))
            throw new InvalidOperationException("The skill-group command is invalid.");
        var result = await Task.Run(() => WithCurrentSkillGroupOwner(owner, command.WorkspaceId,
            () => lookupOnly ? _careerSkillGroupService.Lookup(command, token) : _careerSkillGroupService.Advance(command, token)), token).ConfigureAwait(false);
        RequireCurrentSkillGroupOwner(owner, command.WorkspaceId);
        if (result.ContractName != CharacterCareerSkillGroupAdvanceServiceSchemas.ResultV1
            || result.WorkspaceId != command.WorkspaceId || result.Identity != command.Identity
            || result.TransactionId != command.TransactionId || result.CommandDigest != digest
            || result.ExpectedWorkspaceRevision != command.ExpectedWorkspaceRevision)
            throw new InvalidOperationException("Core returned another skill-group operation.");
        if (result.CurrentWorkspaceRevision > 0 && result.CurrentWorkspaceRevision != State.ContentRevision)
            await _presenter.LoadAsync(command.WorkspaceId, token).ConfigureAwait(false);
        RequireCurrentSkillGroupOwner(owner, command.WorkspaceId);
        if (result.CurrentWorkspaceRevision > 0 && result.CurrentWorkspaceRevision != State.ContentRevision)
            throw new InvalidOperationException("The skill-group receipt revision could not be refreshed.");
        await SyncShellAsync(token).ConfigureAwait(false);
        NotifyChanged();
        return result;
    }
}
