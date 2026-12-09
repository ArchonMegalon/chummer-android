using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

public sealed class AndroidSr5CareerAugmentationOwnerContext(CareerCommerceOwnerAdmission admission)
    : ISr5CareerAugmentationOwnerContext
{
    public Sr5CareerAugmentationOwner RequireOwner(CharacterWorkspaceId workspace)
    {
        var owner = admission.RequireOwner(workspace);
        return new(owner.NormalizedValue, owner.IsLocalSingleUser);
    }

    public T BindSnapshot<T>(CharacterWorkspaceId workspace, T snapshot) where T : class
        => admission.BindSnapshot(workspace, snapshot);

    public void RequireSnapshot(CharacterWorkspaceId workspace, object snapshot)
        => admission.RequireSnapshot(workspace, snapshot);
}
