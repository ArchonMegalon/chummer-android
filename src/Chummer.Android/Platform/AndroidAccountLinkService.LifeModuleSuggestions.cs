using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Chummer.Application.Owners;
using Chummer.Run.Contracts.Community;

namespace Chummer.Android.Platform;

public sealed partial class AndroidAccountLinkService : IAndroidLifeModuleSuggestionTransport
{
    // Mandatory parent composition hook; an absent private store fails closed.
    internal LifeModuleSuggestionFenceStore? LifeModuleSuggestionFences { get; set; }

    public Task<AndroidLifeModuleSuggestionResult> LifeModuleSuggestionsAsync(
        OwnerContextStamp owner, AndroidLifeModuleSuggestionInput input,
        bool explicitRequest, bool aiConsent, bool externalConsent, Func<bool> isCurrent,
        CancellationToken cancellationToken = default, bool explicitRecovery = false)
    {
        try
        {
            var captured = AndroidLifeModuleSuggestions.Capture(input);
            return Task.Run(() => LifeModuleSuggestionsCoreAsync(owner, captured, explicitRequest,
                aiConsent, externalConsent, isCurrent, cancellationToken, explicitRecovery));
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or JsonException)
        { return Task.FromResult(new AndroidLifeModuleSuggestionResult("unavailable")); }
    }

    private async Task<AndroidLifeModuleSuggestionResult> LifeModuleSuggestionsCoreAsync(
        OwnerContextStamp owner, AndroidLifeModuleSuggestionInput input, bool explicitRequest,
        bool aiConsent, bool externalConsent, Func<bool> isCurrent, CancellationToken ct, bool explicitRecovery)
    {
        AndroidAccountOwnerState? expected = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            expected = RequireContinuationOwner(owner);
            var store = LifeModuleSuggestionFences;
            if (store is null || !isCurrent()) return new("unavailable");
            var grant = await ReadContinuationGrantAsync(expected, ct);
            bool Current() => !ct.IsCancellationRequested && ReferenceEquals(OwnerAuthority.Capture(), expected) && isCurrent();
            string scope = AndroidLifeModuleSuggestions.Hash(new { domain = "native-life-suggestions/scope/v1",
                owner = owner.Owner.Value, grant.InstallationId, input.Binding.WorkspaceId, input.Binding.WorkspaceRevision,
                input.Binding.DecisionId, input.Binding.PromptId });
            string binding = AndroidLifeModuleSuggestions.Hash(new { domain = "native-life-suggestions/binding/v1",
                grant.GrantId, input.Binding, input.TurnSeedDigest });

            async Task<AndroidLifeModuleSuggestionResult> Send(bool create)
            {
                if (!Current()) return new("stale");
                bool released = false;
                try
                {
                    // Protocol has either both explicit consents or the exact
                    // durable previous admission. Hub checks live AI preferences.
                    var payload = new LifeModuleSuggestionRequest(grant.InstallationId, input.Binding, input.Context, true, true);
                    if (JsonSerializer.SerializeToUtf8Bytes(payload, AndroidLifeModuleSuggestions.Json).Length > 16 * 1024)
                        return new("unavailable");
                    var authority = CreateContinuationAuthority(expected, grant, () =>
                    {
                        if (!Current()) throw new UnauthorizedAccessException();
                        released = true;
                    });
                    using var response = await _httpTransport.PostJsonAsync(
                        "/api/v2/android/linked/origin/life-module-suggestions/" + (create ? explicitRecovery ? "recover" : "request" : "status"), payload, authority, ct);
                    if (!Current()) return new("stale");
                    RequireContinuationOwnerCurrent(expected);
                    if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized) return new("unauthorized");
                    if (response.StatusCode == HttpStatusCode.Conflict) return new("conflict");
                    if (!response.IsSuccessStatusCode) return new(create ? "outcome-unknown" : "unavailable");
                    var body = await _httpTransport.ReadJsonAsync<JsonElement>(response, ct, 24 * 1024);
                    RequireContinuationOwnerCurrent(expected);
                    if (!Current()) return new("stale");
                    RejectContinuationWireDuplicates(body);
                    if (body.GetProperty("advisoryOnly").ValueKind != JsonValueKind.True
                        || body.GetProperty("customAvailable").ValueKind != JsonValueKind.True) throw new JsonException();
                    var result = body.Deserialize<LifeModuleSuggestionResponse>(AndroidLifeModuleSuggestions.Json);
                    if (!AndroidLifeModuleSuggestions.Matches(result, input)) throw new JsonException();
                    return new(result!.Status, result);
                }
                catch (Exception error) when (error is IOException or JsonException or ArgumentException
                    or InvalidOperationException or KeyNotFoundException or HttpRequestException
                    or OperationCanceledException or CryptographicException or UnauthorizedAccessException)
                {
                    return new(!Current() ? "stale" : create && released ? "outcome-unknown" : "unavailable");
                }
            }

            var result = await LifeModuleSuggestionProtocol.RunAsync(store, scope, binding,
                explicitRequest, aiConsent, externalConsent, Current, Send, explicitRecovery);
            return Current() ? result : new("stale", Admitted: result.Admitted);
        }
        catch (UnauthorizedAccessException) { return new("unauthorized"); }
        catch (Exception error) when (error is IOException or JsonException or ArgumentException
            or InvalidOperationException or HttpRequestException or OperationCanceledException or CryptographicException or NotSupportedException)
        { return new(expected is not null && !ReferenceEquals(OwnerAuthority.Capture(), expected) ? "stale" : "unavailable"); }
    }
}
