using System.Security.Cryptography;
using System.Text;
using Chummer.Application.Owners;
namespace Chummer.Android.Native;

// A checkpoint identity is a stable owner label, not a mutation permit. Core still
// requires the original accessor's live lease, full transition stamp and current sources.
internal sealed class Sr5CareerSkillGroupOwnerAuthority(IOwnerContextAccessor? owners,
    ISr5CareerCheckpointOwnerAuthority legacyLocal) : ISr5CareerCheckpointOwnerAuthority
{
    public Guid CurrentOwnerId
    {
        get
        {
            if (owners is not IOwnerContextLeaseAccessor authority) return Guid.Empty;
            var stamp = authority.Capture();
            if (!stamp.IsValid) return Guid.Empty;
            // Preserve existing local checkpoints and operation digests.
            if (stamp.Owner.IsLocalSingleUser) return legacyLocal.CurrentOwnerId;
            byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes("chummer.skill-group.owner/v1\0" + stamp.Owner.NormalizedValue));
            return new Guid(digest.AsSpan(0, 16));
        }
    }
}
