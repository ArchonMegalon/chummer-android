using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

public interface ISr5CareerAugmentationWorkspaceStore
{
    // Optional on older stores. True requires a durable, exact-command decision
    // under the commit lease that also excludes a delayed writer after restart.
    bool TryFinalizeUnappliedAugmentation(
        Sr5CareerCyberwareWorkspaceSnapshot expected, CharacterAugmentationPurchaseCommand command,
        ICharacterAugmentationPurchaseAuthority authority) => false;

    Sr5CareerCyberwareWorkspaceSnapshot? Read(CharacterWorkspaceId workspaceId);

    CharacterAugmentationPurchaseCommitResult CommitAugmentation(
        Sr5CareerCyberwareWorkspaceSnapshot expected,
        CharacterAugmentationPurchaseCommand command,
        ICharacterAugmentationPurchaseAuthority authority,
        CancellationToken cancellationToken = default);
}
