using System.Net;
using System.Text.Json;
using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Run.Contracts.Completion;

// AUTHORED, UNRUN. Transport/owner tests with the existing signature-checking
// HTTP fixture. Synthetic responses are not proof of real campaign admission.
internal static partial class AfterRunAuthorityHarness
{
    private static async Task RunNativeCampaignObservationCasesAsync()
    {
        await Native564PrecommitCasesAsync();
        await Native551TransportAsync();
        await Native551LeaseAsync();
        await Native551OwnerRaceAsync();
        await Native551ResponseValidationAsync();
    }

    private static WorkspaceContinuationCompletionIdentity Native551Identity(OwnerContextStamp owner)
    {
        string digest = CharacterCreationFinalizationDigest.ComputeUtf8("native-observation-fixture");
        var value = new WorkspaceContinuationCompletionIdentity(owner.Owner.Value, new("runner"), 7, 7,
            new string('a', 64), digest, digest, new string('b', 64), digest, digest, string.Empty);
        // Synthetic transport comparison only; the Hub tests use actual Core.
        return value with { ObservationDigest = CharacterCreationFinalizationDigest.Compute(value) };
    }

    private static CompletionNativeCampaignResponse Native551Response(CompletionNativeCampaignRequest request)
        => new(CompletionNativeCampaignProtocol.Schema, request.RequestId,
            CompletionNativeCampaignProtocol.RequestDigest(request), CompletionNativeCampaignState.AuthenticatedAbsence,
            CompletionNativeCampaignFailure.None, CharacterCreationFinalizationDigest.ComputeUtf8("synthetic-transition"));

    private static async Task Native551TransportAsync()
    {
        using var f = new ContinuationAccountFixture();
        await f.LinkAsync("subject", "native551");
        var owner = f.Owner.Capture();
        var identity = Native551Identity(owner);
        var selection = CompletionOpen(f).Open!.Selection;
        CompletionNativeCampaignRequest? sent = null;
        f.CompletionResponse = (path, body) =>
        {
            Require(path == CompletionNativeCampaignProtocol.Path, "Native observation used the wrong signed route.");
            sent = body.Deserialize<CompletionNativeCampaignRequest>(CompletionNativeCampaignProtocol.CreateJsonOptions())!;
            return CompletionRaw(JsonSerializer.Serialize(Native551Response(sent), RoundTestJson));
        };
        var response = await f.Account.ReadNativeCampaignObservationAsync(owner, selection, identity, CharacterCreationCampaignPhase.Review);
        Require(response.Outcome == AndroidNativeCampaignObservationOutcome.Response && f.CompletionRequests == 1
            && sent?.Owner == new CompletionNativeOwnerIdentity(owner.Owner.Value, owner.AuthorityInstanceId, owner.TransitionRevision)
            && sent.CoreIdentity == identity && sent.Selection == selection, "Native observation lost captured identity.");
        // It remains detached data; a second operation receives a fresh request ID.
        var previous = response.Observation!;
        f.CompletionResponse = (_, _) => CompletionRaw(JsonSerializer.Serialize(previous, RoundTestJson));
        response = await f.Account.ReadNativeCampaignObservationAsync(owner, selection, identity, CharacterCreationCampaignPhase.Review);
        Require(response.Outcome == AndroidNativeCampaignObservationOutcome.InvalidResponse && response.Observation is null,
            "A cached observation was accepted for another request.");
        f.CompletionResponse = (_, _) => throw new HttpRequestException("Synthetic transport loss.");
        int before = f.CompletionRequests;
        response = await f.Account.ReadNativeCampaignObservationAsync(owner, selection, identity, CharacterCreationCampaignPhase.Apply);
        Require(response.Outcome == AndroidNativeCampaignObservationOutcome.Unavailable
            && f.CompletionRequests == before + 1, "Observation loss replayed a request.");
    }

    private static async Task Native551LeaseAsync()
    {
        using var f = new ContinuationAccountFixture();
        await f.LinkAsync("subject", "native551-lease");
        var owner = f.Owner.Capture();
        Require(f.Owner.TryAcquire(owner, out var lease), "Fixture owner lease unavailable.");
        using (lease)
        {
            // Deliberately do not await while holding the thread-affine lease.
            var refused = f.Account.ReadNativeCampaignObservationAsync(owner, CompletionOpen(f).Open!.Selection,
                Native551Identity(owner), CharacterCreationCampaignPhase.Apply);
            Require(refused.IsCompletedSuccessfully
                && refused.Result.Outcome == AndroidNativeCampaignObservationOutcome.OwnerLeaseHeld
                && f.CompletionRequests == 0, "Native observation reentered credentials under a Core owner lease.");
        }
        f.CompletionResponse = (_, body) => CompletionRaw(JsonSerializer.Serialize(Native551Response(
            body.Deserialize<CompletionNativeCampaignRequest>(CompletionNativeCampaignProtocol.CreateJsonOptions())!), RoundTestJson));
        Require((await f.Account.ReadNativeCampaignObservationAsync(owner, CompletionOpen(f).Open!.Selection,
            Native551Identity(owner), CharacterCreationCampaignPhase.Apply)).Outcome == AndroidNativeCampaignObservationOutcome.Response,
            "Disposed owner lease permanently blocked observations.");
    }

    private static async Task Native551OwnerRaceAsync()
    {
        using var f = new ContinuationAccountFixture();
        await f.LinkAsync("subject", "native551-race-a");
        var owner = f.Owner.Capture();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.BeforeHttpResponse = async () => { started.TrySetResult(); await release.Task; };
        f.CompletionResponse = (_, body) => CompletionRaw(JsonSerializer.Serialize(Native551Response(
            body.Deserialize<CompletionNativeCampaignRequest>(CompletionNativeCampaignProtocol.CreateJsonOptions())!), RoundTestJson));
        var pending = f.Account.ReadNativeCampaignObservationAsync(owner, CompletionOpen(f).Open!.Selection,
            Native551Identity(owner), CharacterCreationCampaignPhase.Review);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            await f.LinkAsync("other-subject", "native551-race-b").WaitAsync(TimeSpan.FromSeconds(5));
            await f.LinkAsync("subject", "native551-race-a2").WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { release.TrySetResult(); }
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Require(result.Outcome == AndroidNativeCampaignObservationOutcome.OwnerChanged && result.Observation is null
            && f.CompletionRequests == 1, "Owner/grant ABA released an old native observation.");
    }

    private static async Task Native551ResponseValidationAsync()
    {
        using var f = new ContinuationAccountFixture();
        await f.LinkAsync("subject", "native551-response");
        var owner = f.Owner.Capture();
        foreach (string change in new[] { "duplicate", "unknown", "digest", "state", "oversize", "missing", "redirect" })
        {
            f.CompletionResponse = (_, body) =>
            {
                var request = body.Deserialize<CompletionNativeCampaignRequest>(CompletionNativeCampaignProtocol.CreateJsonOptions())!;
                var response = Native551Response(request);
                if (change == "digest") response = response with { RequestDigest = CharacterCreationFinalizationDigest.ComputeUtf8("wrong") };
                if (change == "state") response = response with { State = (CompletionNativeCampaignState)99 };
                string json = JsonSerializer.Serialize(response, RoundTestJson);
                if (change == "duplicate") json = json.Insert(1, "\"schema\":\"wrong\",");
                if (change == "unknown") json = json.Insert(1, "\"hasAuthority\":true,");
                if (change == "oversize") json += new string(' ', CompletionNativeCampaignProtocol.MaximumResponseBytes);
                if (change == "missing") json = "{}";
                var reply = CompletionRaw(json, change == "redirect" ? HttpStatusCode.TemporaryRedirect : HttpStatusCode.OK);
                if (change == "redirect") reply.Headers.Location = new Uri("https://example.invalid/");
                return reply;
            };
            int before = f.CompletionRequests;
            var result = await f.Account.ReadNativeCampaignObservationAsync(owner, CompletionOpen(f).Open!.Selection,
                Native551Identity(owner), CharacterCreationCampaignPhase.Preparation);
            Require(result.Observation is null && result.Outcome != AndroidNativeCampaignObservationOutcome.Response
                && f.CompletionRequests == before + 1, "Malformed/redirect observation escaped: " + change);
        }
    }
}
