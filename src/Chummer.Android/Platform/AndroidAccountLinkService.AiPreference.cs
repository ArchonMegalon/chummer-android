using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Chummer.Application.Owners;
using Chummer.Run.Contracts.Community;

namespace Chummer.Android.Platform;

public sealed partial class AndroidAccountLinkService : IAndroidAccountAiPreferenceTransport
{
    public Task<AndroidAccountAiPreferenceResult> ReadAiPreferenceAsync(OwnerContextStamp owner,
        Func<bool> current, CancellationToken cancellationToken = default)
        => Task.Run(() => AiPreferenceAsync(owner, null, current, cancellationToken));

    public Task<AndroidAccountAiPreferenceResult> UpdateAiPreferenceAsync(OwnerContextStamp owner,
        UpdateAccountAiPreferenceRequest update, Func<bool> current, CancellationToken cancellationToken = default)
        => Task.Run(() => AiPreferenceAsync(owner, update, current, cancellationToken));

    private async Task<AndroidAccountAiPreferenceResult> AiPreferenceAsync(OwnerContextStamp owner,
        UpdateAccountAiPreferenceRequest? update, Func<bool> isCurrent, CancellationToken ct)
    {
        AndroidAccountOwnerState? expected = null;
        bool released = false;
        bool Current() => !ct.IsCancellationRequested && isCurrent()
            && expected is not null && ReferenceEquals(OwnerAuthority.Capture(), expected);
        try
        {
            expected = RequireContinuationOwner(owner);
            if (!Current()) return new("stale");
            if (update is not null && !ValidAiRevision(update.ExpectedRevision, update.ExpectedRevisionId))
                return new("unavailable");
            try
            {
                return await SendAsync(expected);
            }
            catch (AndroidAccountLinkHttpTransport.InterruptedException) when (update is null && released)
            {
                // A deadline on the read can interrupt Preview before consent.
                // Recheck the same owner and sign one new read. No update or
                // suggestion request may be repeated here.
                if (!Current()) return new("stale");
                return await SendAsync(expected);
            }

            async Task<AndroidAccountAiPreferenceResult> SendAsync(AndroidAccountOwnerState original)
            {
                var grant = await ReadContinuationGrantAsync(original, ct);
                if (!Current()) return new("stale");
                object payload = update is null
                    ? new ReadAndroidLinkedAccountAiPreferenceRequest(grant.InstallationId)
                    : new UpdateAndroidLinkedAccountAiPreferenceRequest(grant.InstallationId, update);
                var authority = CreateContinuationAuthority(original, grant, () =>
                {
                    if (!Current()) throw new UnauthorizedAccessException();
                    released = true;
                });
                using var response = await _httpTransport.PostJsonAsync(
                    "/api/v2/android/linked/account/ai-preference/" + (update is null ? "read" : "update"), payload, authority, ct);
                if (!Current()) return new("stale");
                RequireContinuationOwnerCurrent(original);
                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized) return new("unauthorized");
                if (response.StatusCode == HttpStatusCode.Conflict) return new("conflict");
                if (response.StatusCode != HttpStatusCode.OK) return new(update is null ? "unavailable" : "outcome-unknown");
                var body = await _httpTransport.ReadJsonAsync<JsonElement>(response, ct, 4096);
                RejectContinuationWireDuplicates(body);
                var preference = body.Deserialize<AccountAiPreferenceDto>(AndroidLifeModuleSuggestions.Json);
                if (preference is null || !ValidAiRevision(preference.Revision, preference.RevisionId)) throw new JsonException();
                if (!Current()) return new("stale");
                RequireContinuationOwnerCurrent(original);
                return new("ready", preference);
            }
        }
        catch (UnauthorizedAccessException) { return new("unauthorized"); }
        catch (Exception error) when (error is IOException or InvalidDataException or JsonException or ArgumentException or InvalidOperationException
            or HttpRequestException or OperationCanceledException or CryptographicException or NotSupportedException)
        {
            return new(!Current() ? "stale" : update is not null && released ? "outcome-unknown" : "unavailable");
        }
    }

    private static bool ValidAiRevision(long revision, Guid id)
        => revision >= 0 && (revision == 0 ? id == Guid.Empty : id != Guid.Empty);
}
