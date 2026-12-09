using System.Text.Json;
using Chummer.Application.Owners;

namespace Chummer.Android.Platform;

public sealed partial class AndroidAccountLinkService : IAndroidLifeModuleSuggestionConsentTransport
{
    private LifeModuleSuggestionConsentStore? _suggestionConsent;

    internal void ConfigureLifeModuleSuggestionConsent(string directory)
    {
        var store = new LifeModuleSuggestionConsentStore(directory);
        _suggestionConsent = store;
        // The old owner is already retired under credential exclusion. Optional
        // storage failure latches suggestion denial without stopping key cleanup.
        OwnerAuthority.IdentityChanging += next => store.BindAccount(
            next.SubjectId is null || next.DeviceLocal ? null : SuggestionAccount(next));
    }

    private static string SuggestionAccount(AndroidAccountOwnerState state)
        => AndroidLifeModuleSuggestions.Hash(new { domain = "suggestion-consent-account/v1",
            state.InstallationId, state.GrantId, state.SubjectId });

    private sealed record SuggestionConsentAuthority(AndroidLifeModuleSuggestionConsentResult Result,
        AndroidAccountOwnerState? Owner = null, string? Account = null, string? Key = null, string? Binding = null,
        LifeModuleSuggestionConsentStore.Grant? Grant = null);

    public async Task<AndroidLifeModuleSuggestionConsentResult> LifeModuleSuggestionConsentAsync(
        OwnerContextStamp owner, AndroidLifeModuleSuggestionConsentScope scope,
        bool? acknowledged, Func<bool> isCurrent)
        => (await SuggestionConsentAsync(owner, scope, acknowledged, isCurrent)).Result;

    private async Task<SuggestionConsentAuthority> SuggestionConsentAsync(OwnerContextStamp owner,
        AndroidLifeModuleSuggestionConsentScope scope, bool? acknowledged, Func<bool> isCurrent)
    {
        try
        {
            if (!AndroidLifeModuleSuggestions.Id(scope.WorkspaceId) || !AndroidLifeModuleSuggestions.Digest(scope.StoryDigest))
                return new(new("unavailable"));
            var expected = RequireContinuationOwner(owner);
            bool Current() => ReferenceEquals(OwnerAuthority.Capture(), expected) && isCurrent();
            var store = _suggestionConsent;
            if (store is null || !Current()) return new(new("unavailable"));
            string account = SuggestionAccount(expected);
            string key = AndroidLifeModuleSuggestions.Hash(new { owner = owner.Owner.Value, scope.WorkspaceId });
            // Revocation only reduces authority. It needs no online read or
            // credential lease; the store serializes it with account rebinding.
            if (acknowledged == false)
            {
                try { store.Revoke(account, key); }
                catch (Exception error) when (LifeModuleSuggestionConsentStore.StorageFailure(error))
                { return new(new("consent-storage-unavailable")); }
                return new(new("consent-required"));
            }
            LifeModuleSuggestionConsentStore.Intent intent;
            try { intent = store.CaptureIntent(account, key); }
            catch (Exception error) when (LifeModuleSuggestionConsentStore.StorageFailure(error))
            { return new(new("consent-storage-unavailable")); }
            // Intent is captured before the first await AND before scheduling
            // any worker. A revoke while the signed read waits wins its CAS.
            // Legacy AIenabled0 is never used; preference changes remain explicit.
            var preference = await ReadAiPreferenceAsync(owner, Current);
            if (!Current()) return new(new("stale"));
            if (preference.Status != "ready" || preference.Preference is not { } value)
                return new(new(preference.Status));
            string binding = AndroidLifeModuleSuggestions.Hash(new { LifeModuleSuggestionConsentStore.DisclosureVersion,
                scope.StoryDigest, value.Revision, value.RevisionId });
            if (!OwnerAuthority.TryAcquire(expected, out var lease)) return new(new("stale"));
            using (lease)
            {
                if (!Current()) return new(new("stale"));
                try
                {
                    if (!store.TryResolve(account, key, binding, intent, acknowledged == true, value.Enabled, out var grant))
                        return new(new("stale"));
                    if (!value.Enabled) return new(new("account-disabled"));
                    return new(new(grant is null ? "consent-required" : "ready", grant is not null),
                        expected, account, key, binding, grant);
                }
                catch (Exception error) when (LifeModuleSuggestionConsentStore.StorageFailure(error))
                { return new(new("consent-storage-unavailable")); }
            }
        }
        catch (UnauthorizedAccessException) { return new(new("unauthorized")); }
        catch (Exception error) when (error is IOException or InvalidOperationException or ArgumentException
            or JsonException or HttpRequestException or OperationCanceledException or NotSupportedException)
        { return new(new("unavailable")); }
    }

    public async Task<AndroidLifeModuleSuggestionResult> PreparedLifeModuleSuggestionsAsync(
        OwnerContextStamp owner, AndroidLifeModuleSuggestionConsentScope scope,
        AndroidLifeModuleSuggestionInput input, Func<bool> isCurrent, bool explicitRecovery = false)
    {
        try { input = AndroidLifeModuleSuggestions.Capture(input); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or JsonException)
        { return new("unavailable"); }
        if (input.Binding.WorkspaceId != scope.WorkspaceId) return new("stale");
        var authorization = await SuggestionConsentAsync(owner, scope, null, isCurrent);
        if (!authorization.Result.Granted || authorization.Grant is null) return new(authorization.Result.Status);
        bool Current() => isCurrent() && ReferenceEquals(OwnerAuthority.Capture(), authorization.Owner)
            && _suggestionConsent?.Matches(authorization.Account!, authorization.Key!, authorization.Binding!, authorization.Grant) == true;
        // Preserve the existing status-first durable admission and explicit
        // recovery protocol. Revoking/regranting never resets paid-work fences.
        return await LifeModuleSuggestionsAsync(owner, input, !explicitRecovery, true, true, Current,
            explicitRecovery: explicitRecovery);
    }
}
