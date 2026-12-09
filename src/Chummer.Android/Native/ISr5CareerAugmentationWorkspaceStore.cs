using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

public interface ISr5CareerAugmentationWorkspaceStore
{
    Sr5CareerCyberwareWorkspaceSnapshot? Read(CharacterWorkspaceId workspaceId);

    CharacterAugmentationPurchaseCommitResult CommitAugmentation(
        Sr5CareerCyberwareWorkspaceSnapshot expected,
        CharacterAugmentationPurchaseCommand command,
        ICharacterAugmentationPurchaseAuthority authority,
        CancellationToken cancellationToken = default);
}
