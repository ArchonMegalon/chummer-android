using Chummer.Application.Owners;

namespace Chummer.Android.Platform;

// Local acknowledgement is separate from the signed, account-owned AI preference.
// Scope contains hashes only; neither a consent read nor a write uploads story facts.
public sealed record AndroidLifeModuleSuggestionConsentScope(string WorkspaceId, string StoryDigest);
public sealed record AndroidLifeModuleSuggestionConsentResult(string Status, bool Granted = false);

public interface IAndroidLifeModuleSuggestionConsentTransport
{
    Task<AndroidLifeModuleSuggestionConsentResult> LifeModuleSuggestionConsentAsync(
        OwnerContextStamp owner, AndroidLifeModuleSuggestionConsentScope scope,
        bool? acknowledged, Func<bool> isCurrent);

    Task<AndroidLifeModuleSuggestionResult> PreparedLifeModuleSuggestionsAsync(
        OwnerContextStamp owner, AndroidLifeModuleSuggestionConsentScope scope,
        AndroidLifeModuleSuggestionInput input, Func<bool> isCurrent, bool explicitRecovery = false);
}
