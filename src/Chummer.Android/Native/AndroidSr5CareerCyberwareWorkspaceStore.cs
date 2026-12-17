using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

/// <summary>
/// Narrow CAS adapter. Only XML returned by the typed Core purchase authority
/// reaches this boundary.
/// </summary>
public sealed class AndroidSr5CareerCyberwareWorkspaceStore(
    IWorkspaceStore store, CareerCommerceOwnerAdmission admission)
    : ISr5CareerCyberwareWorkspaceStore, ISr5CareerAugmentationWorkspaceStore
{
    public bool TryFinalizeUnappliedAugmentation(
        Sr5CareerCyberwareWorkspaceSnapshot expected, CharacterAugmentationPurchaseCommand command,
        ICharacterAugmentationPurchaseAuthority authority)
    {
        admission.RequireSnapshot(expected.WorkspaceId, expected);
        var owner = admission.RequireOwner(expected.WorkspaceId);
        return expected.WorkspaceIncarnationId is { } incarnation
            && store is ICharacterAugmentationPurchaseResolutionCapability recovery
            && recovery.TryFinalizeUnappliedAugmentationPurchase(owner, expected.WorkspaceId, incarnation, command, authority);
    }

    public CharacterAugmentationPurchaseCommitResult CommitAugmentation(
        Sr5CareerCyberwareWorkspaceSnapshot expected,
        CharacterAugmentationPurchaseCommand command,
        ICharacterAugmentationPurchaseAuthority authority,
        CancellationToken cancellationToken = default)
    {
        admission.RequireSnapshot(expected.WorkspaceId, expected);
        var owner = admission.RequireOwner(expected.WorkspaceId);
        if (store is ICharacterAugmentationPurchaseResolutionCapability guarded)
        {
            if (expected.WorkspaceIncarnationId is not { } incarnation)
                throw new InvalidOperationException("Reopen the saved runner before buying an implant.");
            return guarded.CommitAugmentationPurchaseForIncarnation(
                owner, expected.WorkspaceId, incarnation, command, authority, cancellationToken);
        }
        if (store is not ICharacterAugmentationPurchaseCommitCapability atomic)
            throw new InvalidOperationException("The saved runner store cannot commit this purchase.");
        return atomic.CommitAugmentationPurchase(owner, expected.WorkspaceId, command, authority, cancellationToken);
    }

    public Sr5CareerCyberwareWorkspaceSnapshot? Read(CharacterWorkspaceId workspaceId)
    {
        var owner = admission.RequireOwner(workspaceId);
        WorkspaceStoreReadResult read = owner.IsLocalSingleUser ? store.Get(workspaceId) : store.Get(owner, workspaceId);
        return read.Success && read.Value is { } value
            ? admission.BindSnapshot(workspaceId, new Sr5CareerCyberwareWorkspaceSnapshot(
                workspaceId,
                value.ContentRevision,
                value.SavedRevision,
                value.Document) { WorkspaceIncarnationId = value.LocalHistory?.IncarnationId })
            : null;
    }

    public Sr5CareerCyberwareWorkspaceWriteResult ReplaceAndCheckpoint(
        Sr5CareerCyberwareWorkspaceSnapshot expected,
        string characterXml)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentException.ThrowIfNullOrWhiteSpace(characterXml);
        admission.RequireSnapshot(expected.WorkspaceId, expected);
        WorkspaceDocument replacement = expected.Document with
        {
            State = expected.Document.State with { Payload = characterXml }
        };
        var owner = admission.RequireOwner(expected.WorkspaceId);
        WorkspaceStoreMutationResult result = owner.IsLocalSingleUser
            ? store.ReplaceWorkspaceDocumentAndCheckpoint(expected.WorkspaceId, expected.ContentRevision, replacement)
            : store.ReplaceWorkspaceDocumentAndCheckpoint(owner, expected.WorkspaceId, expected.ContentRevision, replacement);
        return result.Entry is { } entry
            ? new Sr5CareerCyberwareWorkspaceWriteResult(
                result.Success,
                result.Outcome == WorkspaceOperationOutcome.Conflict,
                entry.ContentRevision,
                entry.SavedRevision,
                result.Error ?? string.Empty)
            : new Sr5CareerCyberwareWorkspaceWriteResult(
                Applied: false,
                result.Outcome == WorkspaceOperationOutcome.Conflict,
                expected.ContentRevision,
                expected.SavedRevision,
                result.Error ?? string.Empty);
    }
}
