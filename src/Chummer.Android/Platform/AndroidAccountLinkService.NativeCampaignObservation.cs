using System.Security.Cryptography;
using System.Text.Json;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Run.Contracts.Completion;

namespace Chummer.Android.Platform;

public enum AndroidNativeCampaignObservationOutcome
{
    Response, OwnerChanged, OwnerLeaseHeld, InvalidRequest, InvalidResponse, Rejected, Canceled, Unavailable
}

// Not a live Core authority. The caller must reconcile committed receipts before
// requesting a new observation. This path never touches the paid-command journal.
public sealed record AndroidNativeCampaignObservationResult(
    AndroidNativeCampaignObservationOutcome Outcome, CompletionNativeCampaignResponse? Observation = null)
{
    public override string ToString() => nameof(AndroidNativeCampaignObservationResult);
}

public sealed partial class AndroidAccountLinkService
{
    private static readonly JsonSerializerOptions NativeCampaignJson = CompletionNativeCampaignProtocol.CreateJsonOptions();

    public Task<AndroidNativeCampaignObservationResult> ReadNativeCampaignObservationAsync(
        OwnerContextStamp owner, CompletionRoundSelection selection,
        WorkspaceContinuationCompletionIdentity coreIdentity, CharacterCreationCampaignPhase phase,
        CancellationToken ct = default)
    {
        // Detect the caller's thread before Task.Run. Otherwise a sync caller
        // could wait for a worker that is waiting on its own credential lease.
        if (OwnerAuthority.IsLeaseHeldOnCurrentThread)
            return Task.FromResult(new AndroidNativeCampaignObservationResult(AndroidNativeCampaignObservationOutcome.OwnerLeaseHeld));
        AndroidAccountOwnerState expected;
        try { expected = RequireContinuationOwner(owner); }
        catch (UnauthorizedAccessException)
        { return Task.FromResult(new AndroidNativeCampaignObservationResult(AndroidNativeCampaignObservationOutcome.OwnerChanged)); }
        // All fields are immutable scalars/records captured before the first await.
        var request = new CompletionNativeCampaignRequest(CompletionNativeCampaignProtocol.Schema, expected.InstallationId!,
            Guid.NewGuid().ToString("N"), new(owner.Owner.Value, owner.AuthorityInstanceId, owner.TransitionRevision),
            selection, coreIdentity, phase);
        if (!CompletionNativeCampaignProtocol.ValidRequest(request))
            return Task.FromResult(new AndroidNativeCampaignObservationResult(AndroidNativeCampaignObservationOutcome.InvalidRequest));
        return Task.Run(() => ReadNativeCampaignObservationCoreAsync(expected, request, ct));
    }

    private async Task<AndroidNativeCampaignObservationResult> ReadNativeCampaignObservationCoreAsync(
        AndroidAccountOwnerState expected, CompletionNativeCampaignRequest request, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(CompletionNativeCampaignProtocol.MaximumSeconds));
        var token = deadline.Token;
        void Current() { RequireContinuationOwnerCurrent(expected); token.ThrowIfCancellationRequested(); }
        bool received = false;
        try
        {
            Current();
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(request, NativeCampaignJson);
            JsonElement payload;
            try
            {
                if (bytes.Length > CompletionNativeCampaignProtocol.MaximumRequestBytes)
                    return new(AndroidNativeCampaignObservationOutcome.InvalidRequest);
                using var document = JsonDocument.Parse(bytes);
                payload = document.RootElement.Clone();
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
            // Never called from Core Observe/precommit or with an owner lease.
            var grant = await ReadContinuationGrantAsync(expected, token).ConfigureAwait(false);
            Current();
            var authority = CreateContinuationAuthority(expected, grant, static () => { });
            using var response = await _httpTransport.PostJsonAsync(
                CompletionNativeCampaignProtocol.Path, payload, authority, token).ConfigureAwait(false);
            received = true;
            Current();
            if (!response.IsSuccessStatusCode)
            {
                // Raw remote error bodies never escape. No retry or grant refresh.
                return new(AndroidNativeCampaignObservationOutcome.Rejected);
            }
            var body = await _httpTransport.ReadJsonAsync<JsonElement>(
                response, token, CompletionNativeCampaignProtocol.MaximumResponseBytes).ConfigureAwait(false);
            Current();
            RejectContinuationWireDuplicates(body);
            var observation = body.Deserialize<CompletionNativeCampaignResponse>(NativeCampaignJson);
            if (!CompletionNativeCampaignProtocol.MatchesResponse(observation, request))
                return new(AndroidNativeCampaignObservationOutcome.InvalidResponse);
            Current();
            return new(AndroidNativeCampaignObservationOutcome.Response, observation);
        }
        catch (UnauthorizedAccessException) { return new(AndroidNativeCampaignObservationOutcome.OwnerChanged); }
        catch (Exception error) when (IsContinuationDataError(error) || error is InvalidDataException
            or HttpRequestException or IOException or OperationCanceledException or CryptographicException)
        {
            if (!ReferenceEquals(OwnerAuthority.Capture(), expected))
                return new(AndroidNativeCampaignObservationOutcome.OwnerChanged);
            if (ct.IsCancellationRequested) return new(AndroidNativeCampaignObservationOutcome.Canceled);
            if (received && (IsContinuationDataError(error) || error is InvalidDataException))
                return new(AndroidNativeCampaignObservationOutcome.InvalidResponse);
            return new(AndroidNativeCampaignObservationOutcome.Unavailable);
        }
    }
}
