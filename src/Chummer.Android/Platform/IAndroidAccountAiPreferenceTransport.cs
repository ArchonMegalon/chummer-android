using Chummer.Application.Owners;
using Chummer.Run.Contracts.Community;

namespace Chummer.Android.Platform;

public sealed record AndroidAccountAiPreferenceResult(string Status, AccountAiPreferenceDto? Preference = null);

public interface IAndroidAccountAiPreferenceTransport
{
    Task<AndroidAccountAiPreferenceResult> ReadAiPreferenceAsync(OwnerContextStamp owner,
        Func<bool> current, CancellationToken cancellationToken = default);
    Task<AndroidAccountAiPreferenceResult> UpdateAiPreferenceAsync(OwnerContextStamp owner,
        UpdateAccountAiPreferenceRequest update, Func<bool> current, CancellationToken cancellationToken = default);
}
