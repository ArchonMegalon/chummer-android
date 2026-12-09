using Chummer.Application.Owners;

namespace Chummer.Android.Platform;

// Optional capability, like the existing Origin transports. The common account
// interface and its standalone HTTP graph need no Core/Run dependencies.
public interface IAndroidLifeModuleSuggestionTransport
{
    Task<AndroidLifeModuleSuggestionResult> LifeModuleSuggestionsAsync(
        OwnerContextStamp owner, AndroidLifeModuleSuggestionInput input,
        bool explicitRequest, bool aiConsent, bool externalConsent, Func<bool> isCurrent,
        CancellationToken cancellationToken = default, bool explicitRecovery = false);
}
