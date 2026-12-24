using Chummer.Android.Native;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Platform;
using Chummer.Run.Contracts.Community;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunLifeModuleSuggestionHttp9694Async()
    {
        await RunConsentUnlinkFailures9738Async();
        await RunConsentRaces9738Async();
        await RunStorySuggestionConsent9734Async();
        using var fixture = new SuggestionAccountFixture();
        await fixture.LinkAsync();
        var owner = fixture.Owner.Capture();
        var input = LifeModuleSuggestionTests.Input();
        int requests = 0, reads = 0;
        fixture.Reply = (path, body) =>
        {
            var request = body.Deserialize<LifeModuleSuggestionRequest>(AndroidLifeModuleSuggestions.Json)!;
            Require(request.Binding == input.Binding && LifeModuleSuggestionIdentity.ContextDigest(request.Context) == input.Binding.ContextDigest
                && request.AiSuggestionsConsent && request.ExternalProcessingConsent, "Signed context/consents changed.");
            bool create = path.EndsWith("/request", StringComparison.Ordinal);
            if (create) requests++; else reads++;
            if (create) throw new HttpRequestException("Synthetic lost response after dispatch.");
            return SuggestionReply(LifeModuleSuggestionTests.Response(input, "not-requested"));
        };
        await fixture.Account.LifeModuleSuggestionsAsync(owner, input, false, false, false, () => true);
        Require(reads == 0 && requests == 0, "Unconsented reopen sent private context.");
        var unknown = await fixture.Account.LifeModuleSuggestionsAsync(owner, input, true, true, true, () => true);
        Require(unknown.Admitted && unknown.Status == "outcome-unknown" && requests == 1 && reads == 1,
            "Signed explicit request failed to fence an uncertain outcome.");
        fixture.Account.LifeModuleSuggestionFences = new(fixture.Directory);
        await fixture.Account.LifeModuleSuggestionsAsync(owner, input, true, true, true, () => true);
        Require(reads == 2 && requests == 1, "Transport replayed after durable reconstruction.");
        fixture.Reply = (_, _) => SuggestionReply(LifeModuleSuggestionTests.Response(input));
        var ready = await fixture.Account.LifeModuleSuggestionsAsync(owner, input, false, false, false, () => true);
        Require(ready.Response?.Suggestions.Count == 3 && ready.Admitted, "Exact cached response was not recovered.");
        foreach (Action<JsonObject> corrupt in new Action<JsonObject>[] {
            body => body["advisoryOnly"] = false,
            body => body["customAvailable"] = false,
            body => body["schema"] = "foreign",
            body => body["binding"]!["workspaceRevision"] = 999,
            body => body["binding"]!["promptId"] = "foreign",
            body => body["suggestions"]![0]!["answer"] = "<script>",
            body => body["suggestions"]![0]!["context"] = new string('x', 181),
            body => body["providerKey"] = "must-not-be-displayed" })
        {
            fixture.Reply = (_, _) => { var body = JsonSerializer.SerializeToNode(LifeModuleSuggestionTests.Response(input), AndroidLifeModuleSuggestions.Json)!.AsObject();
                corrupt(body); return new(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") }; };
            var rejected = await fixture.Account.LifeModuleSuggestionsAsync(owner, input, false, false, false, () => true);
            Require(rejected.Response is null && rejected.Admitted, "Invalid response displayed or erased its replay fence.");
        }
        var recoveryInput = LifeModuleSuggestionTests.Input("recover-question");
        int recoveryRequests = 0, recoveries = 0;
        fixture.Reply = (path, body) =>
        {
            var request = body.Deserialize<LifeModuleSuggestionRequest>(AndroidLifeModuleSuggestions.Json)!;
            Require(request.Binding == recoveryInput.Binding, "Recovery changed the original binding.");
            string status;
            if (path.EndsWith("/request", StringComparison.Ordinal)) { recoveryRequests++; status = "admitted-not-started"; }
            else if (path.EndsWith("/recover", StringComparison.Ordinal)) { recoveries++; status = "completed"; }
            else status = recoveryRequests == 0 ? "not-requested" : "admitted-not-started";
            return SuggestionReply(LifeModuleSuggestionTests.Response(recoveryInput, status));
        };
        await fixture.Account.LifeModuleSuggestionsAsync(owner, recoveryInput, true, true, true, () => true);
        fixture.Account.LifeModuleSuggestionFences = new(fixture.Directory);
        await fixture.Account.LifeModuleSuggestionsAsync(owner, recoveryInput, false, false, false, () => true);
        Require(recoveryRequests == 1 && recoveries == 0, "Readiness-race status replayed/auto-recovered.");
        var recovered = await fixture.Account.LifeModuleSuggestionsAsync(owner, recoveryInput, false, false, false,
            () => true, explicitRecovery: true);
        Require(recovered.Status == "completed" && recovered.Admitted && recoveryRequests == 1 && recoveries == 1,
            "Explicit recovery failed to use its signed dedicated route and original fence.");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.BeforeReply = async () => { started.TrySetResult(); await release.Task; };
        fixture.Reply = (_, _) => SuggestionReply(LifeModuleSuggestionTests.Response(input));
        bool current = true;
        var late = fixture.Account.LifeModuleSuggestionsAsync(owner, input, false, false, false, () => current);
        await started.Task; current = false; release.SetResult();
        Require((await late).Response is null, "Late workspace response displayed.");
        fixture.BeforeReply = null;
        await fixture.Account.UnlinkAsync();
        var foreign = await fixture.Account.LifeModuleSuggestionsAsync(owner, input, true, true, true, () => true);
        Require(foreign.Response is null && foreign.Status == "unauthorized", "Old owner could request after unlink.");
        Console.WriteLine("PASS signed suggestion paths/body, durable unknown-outcome recovery, strict response flags/bindings and stale transport rejection.");
    }

    private static HttpResponseMessage EnabledSuggestionPreference9738()
        => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(
            new AccountAiPreferenceDto(true, 0, Guid.Empty), AndroidLifeModuleSuggestions.Json), Encoding.UTF8, "application/json") };

    private static async Task RunConsentRaces9738Async()
    {
        using var fixture = new SuggestionAccountFixture();
        await fixture.LinkAsync();
        var owner = fixture.Owner.Capture();
        var input = LifeModuleSuggestionTests.Input();
        var scope = new AndroidLifeModuleSuggestionConsentScope(input.Binding.WorkspaceId, new('f', 64));
        int statusReads = 0, requests = 0;
        fixture.Reply = (path, _) =>
        {
            if (path.EndsWith("/read", StringComparison.Ordinal)) return EnabledSuggestionPreference9738();
            if (path.EndsWith("/request", StringComparison.Ordinal)) requests++; else statusReads++;
            return SuggestionReply(LifeModuleSuggestionTests.Response(input,
                path.EndsWith("/request", StringComparison.Ordinal) ? "completed" : "not-requested"));
        };
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.BeforeRouteReply = async path =>
        { if (path.EndsWith("/read", StringComparison.Ordinal)) { started.TrySetResult(); await release.Task; } };
        var delayedGrant = fixture.Account.LifeModuleSuggestionConsentAsync(owner, scope, true, () => true);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            Require((await fixture.Account.LifeModuleSuggestionConsentAsync(owner, scope, false, () => true)).Status == "consent-required",
                "Revocation waited for the pending preference read.");
        }
        finally { release.TrySetResult(); }
        Require(!(await delayedGrant).Granted, "Delayed signed preference restored revoked consent.");
        fixture.BeforeRouteReply = null;
        Require(!(await fixture.Account.LifeModuleSuggestionConsentAsync(owner, scope, null, () => true)).Granted,
            "Delayed acknowledgement changed the durable tombstone.");
        Require((await fixture.Account.LifeModuleSuggestionConsentAsync(owner, scope, true, () => true)).Granted,
            "Fresh explicit acknowledgement failed.");

        started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.BeforeRouteReply = async path =>
        { if (path.EndsWith("/status", StringComparison.Ordinal)) { started.TrySetResult(); await release.Task; } };
        var oldContinuation = fixture.Account.PreparedLifeModuleSuggestionsAsync(owner, scope, input, () => true);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            await fixture.Account.LifeModuleSuggestionConsentAsync(owner, scope, false, () => true);
            Require((await fixture.Account.LifeModuleSuggestionConsentAsync(owner, scope, true, () => true)).Granted,
                "Same-scope regrant failed.");
        }
        finally { release.TrySetResult(); }
        var oldResult = await oldContinuation;
        Require(oldResult.Status == "stale" && oldResult.Response is null && requests == 0,
            "Same-scope regrant revived old status continuation or dispatched paid work.");
        fixture.BeforeRouteReply = null;
        await fixture.Account.PreparedLifeModuleSuggestionsAsync(owner, scope, input, () => true);
        Require(requests == 1, "Fresh grant could not authorize its own continuation.");

        string pending = Path.Combine(fixture.Directory, "life-module-suggestion-consent-v1.json.pending");
        System.IO.Directory.CreateDirectory(pending);
        var failedStop = await fixture.Account.LifeModuleSuggestionConsentAsync(owner, scope, false, () => true);
        int before = statusReads;
        Require(failedStop.Status == "consent-storage-unavailable" && !failedStop.Granted,
            "Failed local save claimed a durable revocation.");
        Require((await fixture.Account.PreparedLifeModuleSuggestionsAsync(owner, scope, input, () => true)).Status == "consent-storage-unavailable"
            && statusReads == before, "Failed revoke permitted further sharing.");
        System.IO.Directory.Delete(pending);
        Require(!(await fixture.Account.LifeModuleSuggestionConsentAsync(owner, scope, true, () => true)).Granted,
            "Unresolved revocation was bypassed by a grant.");
        Require((await fixture.Account.LifeModuleSuggestionConsentAsync(owner, scope, false, () => true)).Status == "consent-required",
            "Explicit local reconciliation failed.");
        await fixture.Account.LifeModuleSuggestionConsentAsync(owner, scope, true, () => true);
        await fixture.Account.PreparedLifeModuleSuggestionsAsync(owner, scope, input, () => true);
        Require(requests == 1, "Consent reconciliation removed a durable paid-work fence.");
    }

    private static async Task RunConsentUnlinkFailures9738Async()
    {
        foreach (bool corrupt in new[] { true, false })
        {
            using var fixture = new SuggestionAccountFixture();
            await fixture.LinkAsync();
            var owner = fixture.Owner.Capture();
            var authority = fixture.Account.OwnerAuthority.Capture()!;
            string alias = AndroidAccountLinkKeyAuthority.AliasForInstallation(authority.InstallationId!);
            var scope = new AndroidLifeModuleSuggestionConsentScope("runner", new('f', 64));
            fixture.Reply = (_, _) => EnabledSuggestionPreference9738();
            Require((await fixture.Account.LifeModuleSuggestionConsentAsync(owner, scope, true, () => true)).Granted,
                "Unlink fixture did not acknowledge consent.");
            string file = Path.Combine(fixture.Directory, "life-module-suggestion-consent-v1.json");
            if (corrupt) File.WriteAllText(file, "{broken");
            else System.IO.Directory.CreateDirectory(file + ".pending");
            await fixture.Account.UnlinkAsync();
            Require(!fixture.Account.Snapshot.IsLinked && fixture.Owner.Capture() != owner,
                "Consent failure preserved the old owner after unlink.");
            bool oldLease = fixture.Owner.TryAcquire(owner, out var lease);
            lease?.Dispose();
            Require(!oldLease, "Old owner stamp acquired a lease after failed consent invalidation.");
            bool rawLease = fixture.Account.OwnerAuthority.TryAcquire(authority, out var raw);
            raw?.Dispose();
            Require(!rawLease, "Old raw authority survived consent invalidation failure.");
            Require((await fixture.Keys.GetPublicKeyAsync(alias)).Availability == AndroidDeviceKeyAvailability.Missing,
                "Optional consent failure prevented device-key deletion.");
            foreach (string field in new[] { "AccessTokenKey", "OwnerBindingKey", "GrantExpiryKey", "RefreshAttemptKey",
                "StagedGrantCommitKey", "PendingStateKey", "PendingStartedKey", "PendingInstallationIdKey", "PendingPollOperationKey", "LastProofTimestampKey" })
            {
                string key = (string)typeof(AndroidAccountLinkService).GetField(field, BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;
                Require(!fixture.Metadata.Inner.Rows.ContainsKey(key), "Consent failure skipped credential/pending cleanup: " + field);
            }
            Require((await fixture.Account.PreparedLifeModuleSuggestionsAsync(owner, scope, LifeModuleSuggestionTests.Input(), () => true)).Status == "unauthorized",
                "Old owner sent suggestions after unlink.");
            await fixture.LinkAsync();
            var linked = fixture.Owner.Capture();
            bool newLease = fixture.Owner.TryAcquire(linked, out var currentLease);
            currentLease?.Dispose();
            Require(newLease, "Optional consent failure disabled unrelated account authority.");
            var consent = await fixture.Account.LifeModuleSuggestionConsentAsync(linked, scope, null, () => true);
            Require(!consent.Granted && (corrupt || consent.Status == "consent-storage-unavailable"),
                "Unreconciled account consent authorized the new owner.");
            if (!corrupt) System.IO.Directory.Delete(file + ".pending");
            await fixture.Account.LifeModuleSuggestionConsentAsync(linked, scope, false, () => true);
            Require(!(await fixture.Account.LifeModuleSuggestionConsentAsync(linked, scope, null, () => true)).Granted,
                "Reconciliation restored old account consent.");
        }
    }

    private static async Task RunStorySuggestionConsent9734Async()
    {
        using var fixture = new SuggestionAccountFixture();
        await fixture.LinkAsync();
        var owner = fixture.Owner.Capture();
        var input = LifeModuleSuggestionTests.Input();
        var scope = new AndroidLifeModuleSuggestionConsentScope(input.Binding.WorkspaceId, new('f', 64));
        AccountAiPreferenceDto preference = new(true, 0, Guid.Empty);
        int requests = 0, statusReads = 0, preferenceReads = 0;
        fixture.Reply = (path, body) =>
        {
            if (path.Contains("/account/ai-preference/", StringComparison.Ordinal))
            {
                Require(path.EndsWith("/read", StringComparison.Ordinal) && body.Count == 1,
                    "Consent silently changed account preference or uploaded facts with its read.");
                preferenceReads++;
                return new(HttpStatusCode.OK) { Content = new StringContent(
                    JsonSerializer.Serialize(preference, AndroidLifeModuleSuggestions.Json), Encoding.UTF8, "application/json") };
            }
            if (path.EndsWith("/request", StringComparison.Ordinal))
            { requests++; throw new HttpRequestException("Synthetic uncertain paid outcome."); }
            Require(path.EndsWith("/status", StringComparison.Ordinal), "Uncertain work recovered automatically.");
            statusReads++;
            return SuggestionReply(LifeModuleSuggestionTests.Response(input, "not-requested"));
        };
        var absent = await fixture.Account.PreparedLifeModuleSuggestionsAsync(owner, scope, input, () => true);
        Require(absent.Status == "consent-required" && requests == 0 && statusReads == 0,
            "Enabled account or absent legacy preference authorized private fact sharing.");
        Require((await fixture.Account.LifeModuleSuggestionConsentAsync(owner, scope, true, () => true)).Granted,
            "Explicit story acknowledgement was not saved.");
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => fixture.Account.PreparedLifeModuleSuggestionsAsync(owner, scope, input, () => true)));
        Require(requests == 1, "Concurrent automatic loads duplicated paid work.");
        fixture.Account.LifeModuleSuggestionFences = new(fixture.Directory);
        await fixture.Account.PreparedLifeModuleSuggestionsAsync(owner, scope, input, () => true);
        Require(requests == 1, "Reconstructed fence replayed uncertain paid work.");
        int readBeforeRevoke = preferenceReads;
        await fixture.Account.LifeModuleSuggestionConsentAsync(owner, scope, false, () => true);
        Require(preferenceReads == readBeforeRevoke, "Local revocation required an online preference read.");
        int statusBefore = statusReads;
        await fixture.Account.PreparedLifeModuleSuggestionsAsync(owner, scope, input, () => true);
        Require(statusReads == statusBefore, "Revoked consent still uploaded status context.");
        await fixture.Account.LifeModuleSuggestionConsentAsync(owner, scope, true, () => true);
        await fixture.Account.PreparedLifeModuleSuggestionsAsync(owner, scope, input, () => true);
        Require(requests == 1, "Re-acknowledgement reset paid-work history.");
        var changed = scope with { StoryDigest = new('a', 64) };
        Require(!(await fixture.Account.LifeModuleSuggestionConsentAsync(owner, changed, null, () => true)).Granted
            && !(await fixture.Account.LifeModuleSuggestionConsentAsync(owner, scope, null, () => true)).Granted,
            "Returning to previous source/provenance resurrected acknowledgement.");
        await fixture.Account.LifeModuleSuggestionConsentAsync(owner, scope, true, () => true);
        preference = new(false, 1, Guid.NewGuid()); statusBefore = statusReads;
        Require((await fixture.Account.PreparedLifeModuleSuggestionsAsync(owner, scope, input, () => true)).Status == "account-disabled"
            && statusReads == statusBefore, "Disabled account sent facts or enabled itself.");
        preference = new(true, 2, Guid.NewGuid());
        Require((await fixture.Account.PreparedLifeModuleSuggestionsAsync(owner, scope, input, () => true)).Status == "consent-required",
            "Account preference revision revived old consent.");
        await fixture.Account.LifeModuleSuggestionConsentAsync(owner, scope, true, () => true);
        await fixture.Account.UnlinkAsync(); await fixture.LinkAsync(); owner = fixture.Owner.Capture();
        Require(!(await fixture.Account.LifeModuleSuggestionConsentAsync(owner, scope, null, () => true)).Granted,
            "Unlink/relink revived prior story consent.");
        Console.WriteLine("PASS story consent signed preference read, no pre-ack facts, concurrent durable fences, offline revocation and account/source invalidation.");
    }

    public static async Task RunAiPreferenceHttp9714Async()
    {
        await RunAiPreferenceReadInterruptionAsync();
        using var fixture = new SuggestionAccountFixture();
        await fixture.LinkAsync();
        var owner = fixture.Owner.Capture();
        AccountAiPreferenceDto stored = new(false, 5, Guid.NewGuid());
        int reads = 0, writes = 0;
        // Web defaults match the production server DTO names.
        HttpResponseMessage PreferenceReply() => new(HttpStatusCode.OK) { Content = new StringContent(
            JsonSerializer.Serialize(stored, AndroidLifeModuleSuggestions.Json), Encoding.UTF8, "application/json") };
        fixture.Reply = (path, body) =>
        {
            Require(path.EndsWith("/read", StringComparison.Ordinal) && body.Count == 1, "Preference read changed state or disclosed extra data.");
            reads++; return PreferenceReply();
        };
        var loaded = await fixture.Account.ReadAiPreferenceAsync(owner, () => true);
        Require(loaded.Preference == stored && reads == 1 && writes == 0, "Signed preference read lost exact revisions.");
        fixture.Reply = (path, body) =>
        {
            Require(path.EndsWith("/update", StringComparison.Ordinal), "Wrong update route.");
            var request = body.Deserialize<UpdateAndroidLinkedAccountAiPreferenceRequest>(AndroidLifeModuleSuggestions.Json)!;
            Require(request.Update.Enabled && request.Update.ExpectedRevision == stored.Revision
                && request.Update.ExpectedRevisionId == stored.RevisionId && body.Count == 2, "CAS changed either revision or owner envelope.");
            writes++; return new(HttpStatusCode.Conflict);
        };
        var conflict = await fixture.Account.UpdateAiPreferenceAsync(owner, new(true, stored.Revision, stored.RevisionId), () => true);
        Require(conflict.Status == "conflict" && conflict.Preference is null && writes == 1, "Stale CAS was retried or treated as a DTO.");
        fixture.Reply = (_, _) => new(HttpStatusCode.Forbidden);
        Require((await fixture.Account.ReadAiPreferenceAsync(owner, () => true)).Preference is null,
            "Forbidden preference response retained eligibility.");
        foreach (string bad in new[] { "{\"enabled\":true,\"revision\":0,\"revisionId\":\"11111111-1111-1111-1111-111111111111\"}",
            "{\"enabled\":true,\"enabled\":false,\"revision\":0,\"revisionId\":\"00000000-0000-0000-0000-000000000000\"}",
            "{\"enabled\":true" })
        {
            int malformedReads = 0, malformedWrites = 0;
            fixture.Reply = (path, _) =>
            {
                if (path.EndsWith("/read", StringComparison.Ordinal)) malformedReads++;
                else
                {
                    Require(path.EndsWith("/update", StringComparison.Ordinal), "Unexpected malformed preference route.");
                    malformedWrites++;
                }
                return new(HttpStatusCode.OK) { Content = new StringContent(bad, Encoding.UTF8, "application/json") };
            };
            var malformedRead = await fixture.Account.ReadAiPreferenceAsync(owner, () => true);
            Require(malformedRead.Preference is null, "Malformed preference became eligibility.");
            Require(malformedRead.Status == "unavailable" && malformedReads == 1 && malformedWrites == 0,
                "Malformed preference read was retried or treated as authoritative.");
            var malformedUpdate = await fixture.Account.UpdateAiPreferenceAsync(owner, new(true, stored.Revision, stored.RevisionId), () => true);
            Require(malformedUpdate.Status == "outcome-unknown" && malformedUpdate.Preference is null
                && malformedReads == 1 && malformedWrites == 1,
                "Malformed dispatched update was replayed or reported as a safe rejection.");
        }
        fixture.Reply = (_, _) => throw new HttpRequestException("Synthetic lost preference update response.");
        var unknown = await fixture.Account.UpdateAiPreferenceAsync(owner, new(true, stored.Revision, stored.RevisionId), () => true);
        Require(unknown.Status == "outcome-unknown", "Unknown update was reported as a safe rejection.");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.BeforeReply = async () => { started.TrySetResult(); await release.Task; };
        fixture.Reply = (_, _) => PreferenceReply();
        bool current = true;
        var late = fixture.Account.ReadAiPreferenceAsync(owner, () => current);
        await started.Task; current = false; release.SetResult();
        Require((await late).Preference is null, "Late preference read escaped its owner/view fence.");
        fixture.BeforeReply = null;
        await fixture.Account.UnlinkAsync();
        Require((await fixture.Account.UpdateAiPreferenceAsync(owner, new(true, stored.Revision, stored.RevisionId), () => true)).Status == "unauthorized",
            "Old owner updated preferences after unlink.");
        Console.WriteLine("PASS signed preference read/update envelope and exact revisions, conflict, malformed/denied/unknown response, late owner/view refusal.");
    }

    private static async Task RunAiPreferenceReadInterruptionAsync()
    {
        using var preferenceFixture = new SuggestionAccountFixture();
        await preferenceFixture.LinkAsync();
        var preferenceOwner = preferenceFixture.Owner.Capture();
        var preferenceStored = new AccountAiPreferenceDto(false, 7, Guid.NewGuid());
        var preferenceUpdate = new UpdateAccountAiPreferenceRequest(true, preferenceStored.Revision, preferenceStored.RevisionId);
        const string preferenceReadRoute = "/api/v2/android/linked/account/ai-preference/read";
        const string preferenceUpdateRoute = "/api/v2/android/linked/account/ai-preference/update";
        var preferenceRoutes = new List<string>();
        var preferencePacketKeys = new HashSet<string>(StringComparer.Ordinal);
        var preferenceSignatures = new HashSet<string>(StringComparer.Ordinal);
        string? preferenceInstallation = null;
        bool preferenceWireValid = true;
        preferenceFixture.ObserveSignedRequest = (request, body) =>
        {
            string route = request.RequestUri!.AbsolutePath;
            preferenceRoutes.Add(route);
            string installation = request.Headers.GetValues("X-Chummer-Installation").Single();
            preferenceInstallation ??= installation;
            var expectedBody = new JsonObject { ["installationId"] = preferenceInstallation };
            if (route == preferenceUpdateRoute)
                expectedBody["update"] = JsonSerializer.SerializeToNode(preferenceUpdate, AndroidLifeModuleSuggestions.Json);
            // Assert outside the HTTP callback: the service can catch assertion exceptions as failures.
            preferenceWireValid &= (route == preferenceReadRoute || route == preferenceUpdateRoute)
                && installation == preferenceInstallation && JsonNode.DeepEquals(body, expectedBody)
                && preferenceFixture.Owner.Capture() == preferenceOwner
                && preferencePacketKeys.Add(request.Headers.GetValues("X-Chummer-Packet-Key").Single())
                && preferenceSignatures.Add(request.Headers.GetValues("X-Chummer-Packet-Signature").Single());
        };
        void PreferenceDispatches(int before, int count, string route = preferenceReadRoute)
            => Require(preferenceWireValid && preferenceRoutes.Count == before + count
                && preferenceRoutes.Skip(before).All(sent => sent == route),
                "Preference recovery changed owner, reused signed proof, disclosed facts, or dispatched unexpected work.");
        HttpResponseMessage PreferenceReady() => new(HttpStatusCode.OK) { Content = new StringContent(
            JsonSerializer.Serialize(preferenceStored, AndroidLifeModuleSuggestions.Json), Encoding.UTF8, "application/json") };
        Type preferenceInterruptedType = typeof(AndroidAccountLinkService).Assembly.GetType(
            "Chummer.Android.Platform.AndroidAccountLinkHttpTransport+InterruptedException", true)!;
        Exception PreferenceInterrupted(bool readingBody) => (Exception)Activator.CreateInstance(
            preferenceInterruptedType, BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { readingBody }, null)!;
        Func<Exception>[] preferenceDeadlines = [() => PreferenceInterrupted(false),
            () => PreferenceInterrupted(true), () => new TaskCanceledException("Synthetic handler deadline; caller is not cancelled.")];
        foreach (var deadline in preferenceDeadlines)
        {
            int before = preferenceRoutes.Count, attempts = 0;
            preferenceFixture.Reply = (_, _) => ++attempts == 1 ? throw deadline() : PreferenceReady();
            var recovered = await preferenceFixture.Account.ReadAiPreferenceAsync(preferenceOwner, () => true);
            Require(recovered.Status == "ready" && recovered.Preference == preferenceStored && attempts == 2,
                "An interrupted signed preference read did not recover exact revisions with one fresh read.");
            PreferenceDispatches(before, 2);

            before = preferenceRoutes.Count;
            int exhaustedAttempts = 0;
            preferenceFixture.Reply = (_, _) => ++exhaustedAttempts <= 2 ? throw deadline() : PreferenceReady();
            var exhausted = await preferenceFixture.Account.ReadAiPreferenceAsync(preferenceOwner, () => true);
            Require(exhausted.Status == "unavailable" && exhausted.Preference is null && exhaustedAttempts == 2,
                "Two preference deadlines retained eligibility or escaped the read failure result.");
            PreferenceDispatches(before, 2);

            before = preferenceRoutes.Count;
            int updateAttempts = 0;
            preferenceFixture.Reply = (_, _) => ++updateAttempts == 1 ? throw deadline() : PreferenceReady();
            var uncertainUpdate = await preferenceFixture.Account.UpdateAiPreferenceAsync(preferenceOwner, preferenceUpdate, () => true);
            Require(uncertainUpdate.Status == "outcome-unknown" && uncertainUpdate.Preference is null && updateAttempts == 1,
                "An interrupted dispatched preference update was reported as safely rejected.");
            PreferenceDispatches(before, 1, preferenceUpdateRoute);

            using var callerCancellation = new CancellationTokenSource();
            before = preferenceRoutes.Count;
            preferenceFixture.Reply = (_, _) => { callerCancellation.Cancel(); throw deadline(); };
            var cancelled = await preferenceFixture.Account.ReadAiPreferenceAsync(preferenceOwner, () => true, callerCancellation.Token);
            Require(cancelled.Status == "stale" && cancelled.Preference is null, "Cancelled preference read retained eligibility.");
            PreferenceDispatches(before, 1);

            bool viewCurrent = true;
            before = preferenceRoutes.Count;
            preferenceFixture.Reply = (_, _) => { viewCurrent = false; throw deadline(); };
            var staleView = await preferenceFixture.Account.ReadAiPreferenceAsync(preferenceOwner, () => viewCurrent);
            Require(staleView.Status == "stale" && staleView.Preference is null, "Interrupted preference read escaped its current-view fence.");
            PreferenceDispatches(before, 1);
        }

        foreach (HttpStatusCode status in new[] { HttpStatusCode.BadRequest, HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden,
            HttpStatusCode.RequestTimeout, HttpStatusCode.Conflict, HttpStatusCode.TooManyRequests,
            HttpStatusCode.InternalServerError, HttpStatusCode.ServiceUnavailable, HttpStatusCode.GatewayTimeout })
        {
            int before = preferenceRoutes.Count;
            preferenceFixture.Reply = (_, _) => new(status);
            var denied = await preferenceFixture.Account.ReadAiPreferenceAsync(preferenceOwner, () => true);
            string expectedStatus = status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ? "unauthorized"
                : status == HttpStatusCode.Conflict ? "conflict" : "unavailable";
            Require(denied.Status == expectedStatus && denied.Preference is null,
                "An ordinary HTTP preference failure retained eligibility or became a deadline.");
            PreferenceDispatches(before, 1);
        }
        Func<Exception>[] preferenceFailures = [() => new HttpRequestException("Synthetic ordinary HTTP failure."),
            () => new IOException("Synthetic IO failure."), () => new UnauthorizedAccessException("Synthetic authorization failure."),
            () => new CryptographicException("Synthetic authentication failure."),
            () => new HttpRequestException("Synthetic TLS failure.", new System.Security.Authentication.AuthenticationException())];
        foreach (var failure in preferenceFailures)
        {
            int before = preferenceRoutes.Count;
            preferenceFixture.Reply = (_, _) => throw failure();
            var failed = await preferenceFixture.Account.ReadAiPreferenceAsync(preferenceOwner, () => true);
            Require((failed.Status is "unavailable" or "unauthorized") && failed.Preference is null,
                "An ordinary preference transport/auth failure retained eligibility.");
            PreferenceDispatches(before, 1);
        }
        int malformedBefore = preferenceRoutes.Count;
        preferenceFixture.Reply = (_, _) => new(HttpStatusCode.OK) { Content = new StringContent("{", Encoding.UTF8, "application/json") };
        var malformed = await preferenceFixture.Account.ReadAiPreferenceAsync(preferenceOwner, () => true);
        Require(malformed.Status == "unavailable" && malformed.Preference is null, "Invalid preference JSON retained eligibility.");
        PreferenceDispatches(malformedBefore, 1);

        // A typed interruption during signing has not released an actual HTTP read or update.
        foreach (bool updateBeforeRelease in new[] { false, true })
        {
            int before = preferenceRoutes.Count, signingAttempts = 0;
            preferenceFixture.Keys.BeforeRelease = () => { signingAttempts++; throw PreferenceInterrupted(false); };
            try
            {
                var unreleased = updateBeforeRelease
                    ? await preferenceFixture.Account.UpdateAiPreferenceAsync(preferenceOwner, preferenceUpdate, () => true)
                    : await preferenceFixture.Account.ReadAiPreferenceAsync(preferenceOwner, () => true);
                Require(unreleased.Status == "unavailable" && unreleased.Preference is null && signingAttempts == 1,
                    "An unreleased signing interruption was retried or treated as an uncertain dispatched update.");
                PreferenceDispatches(before, 0);
            }
            finally { preferenceFixture.Keys.BeforeRelease = null; }
        }
        int inactiveBefore = preferenceRoutes.Count;
        preferenceFixture.Reply = (_, _) => PreferenceReady();
        using (var alreadyCancelled = new CancellationTokenSource())
        {
            alreadyCancelled.Cancel();
            var inactive = await preferenceFixture.Account.ReadAiPreferenceAsync(preferenceOwner, () => true, alreadyCancelled.Token);
            Require(inactive.Status == "stale" && inactive.Preference is null, "A pre-cancelled preference read became eligible.");
        }
        var inactiveView = await preferenceFixture.Account.ReadAiPreferenceAsync(preferenceOwner, () => false);
        Require(inactiveView.Status == "stale" && inactiveView.Preference is null, "An inactive preference view became eligible.");
        PreferenceDispatches(inactiveBefore, 0);

        foreach (bool relinkBeforeFailure in new[] { false, true })
        {
            int before = preferenceRoutes.Count;
            preferenceFixture.BeforeReply = async () =>
            {
                await preferenceFixture.Account.UnlinkAsync();
                if (relinkBeforeFailure) await preferenceFixture.LinkAsync();
            };
            preferenceFixture.Reply = (_, _) => throw PreferenceInterrupted(false);
            var retiredOwner = await preferenceFixture.Account.ReadAiPreferenceAsync(preferenceOwner, () => true);
            preferenceFixture.BeforeReply = null;
            Require(retiredOwner.Status == "stale" && retiredOwner.Preference is null
                && preferenceFixture.Owner.Capture() != preferenceOwner,
                "An interrupted preference read survived unlink or retargeted a replacement owner epoch.");
            PreferenceDispatches(before, 1);
            if (!relinkBeforeFailure) await preferenceFixture.LinkAsync();
            preferenceOwner = preferenceFixture.Owner.Capture();
            preferenceInstallation = null;
        }
        Console.WriteLine("PASS preference signed-read deadline recovery bound, same-owner/current/cancellation fences, metadata-only fresh proofs and no update/error replay.");
    }

    private static HttpResponseMessage SuggestionReply(LifeModuleSuggestionResponse response)
        => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(response, AndroidLifeModuleSuggestions.Json), Encoding.UTF8, "application/json") };

    // Reuses the existing harness's local RSA/key/metadata/account doubles.
    // No network, provider or real account is used by this fixture.
    private sealed class SuggestionAccountFixture : IDisposable
    {
        private readonly IDisposable _http;
        internal readonly ContinuationKeys Keys = new();
        internal readonly ContinuationMetadata Metadata = new();
        internal readonly string Directory = Path.Combine(Path.GetTempPath(), "suggestion-http-" + Guid.NewGuid().ToString("N"));
        internal AndroidAccountLinkService Account { get; }
        internal AndroidAccountOwnerContextAccessor Owner { get; }
        internal Func<string, JsonObject, HttpResponseMessage>? Reply;
        internal Func<Task>? BeforeReply;
        internal Func<string, Task>? BeforeRouteReply;
        internal Action<HttpRequestMessage, JsonObject>? ObserveSignedRequest;
        internal SuggestionAccountFixture()
        {
            var metadata = Metadata;
            var keys = new AndroidAccountLinkKeyAuthority(Keys, metadata);
            Type httpType = typeof(AndroidAccountLinkService).Assembly.GetType("Chummer.Android.Platform.AndroidAccountLinkHttpTransport", true)!;
            object http = Activator.CreateInstance(httpType, BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object?[] { new AccountHandler(Respond), TimeSpan.FromSeconds(10) }, null)!;
            _http = (IDisposable)http;
            Account = (AndroidAccountLinkService)Activator.CreateInstance(typeof(AndroidAccountLinkService),
                BindingFlags.Instance | BindingFlags.NonPublic, null, new object?[] { http, new AccountSystem(), keys, metadata,
                    (Func<string>)(() => "suggestion-test"), (Func<string>)(() => "test"), (Func<string>)(() => "x64"), new AccountClock(),
                    (Func<AndroidNativeCampaignHttpTransport>)(() => new(new Native577NoNetworkHandler())) }, null)!;
            Account.LifeModuleSuggestionFences = new(Directory);
            Account.ConfigureLifeModuleSuggestionConsent(Directory);
            Owner = new(Account);
        }
        internal async Task LinkAsync() { await Account.BeginLinkAsync(); await Account.ResumePendingLinkAsync(); Require(Account.Snapshot.IsLinked, "Fixture did not link."); }
        private async Task<HttpResponseMessage> Respond(HttpRequestMessage request, CancellationToken ct)
        {
            string path = request.RequestUri!.AbsolutePath;
            byte[] bytes = await request.Content!.ReadAsByteArrayAsync(ct);
            var body = JsonNode.Parse(bytes)!.AsObject();
            if (path.StartsWith("/api/v2/android/linked/origin/life-module-suggestions/", StringComparison.Ordinal)
                || path.StartsWith("/api/v2/android/linked/account/ai-preference/", StringComparison.Ordinal))
            {
                Require(path.EndsWith("/status", StringComparison.Ordinal) || path.EndsWith("/request", StringComparison.Ordinal)
                    || path.EndsWith("/recover", StringComparison.Ordinal) || path.EndsWith("/read", StringComparison.Ordinal)
                    || path.EndsWith("/update", StringComparison.Ordinal), "Unexpected route.");
                string Header(string name) => request.Headers.GetValues(name).Single();
                Require(request.Method == HttpMethod.Post && request.RequestUri.Scheme == "https" && request.RequestUri.Host == "chummer.run"
                    && request.RequestUri.Port == 443 && request.RequestUri.Query.Length == 0 && request.RequestUri.UserInfo.Length == 0
                    && request.Headers.Authorization?.Parameter == "suggestion-test-token"
                    && !Encoding.UTF8.GetString(bytes).Contains("suggestion-test-token", StringComparison.Ordinal)
                    && body["installationId"]!.GetValue<string>() == Header("X-Chummer-Installation")
                    && Header("X-Chummer-Grant") == "suggestion-grant", "Signed origin/credential boundary changed.");
                string canonical = string.Join('\n', "chummer.android.packet.v2", "POST", path, Header("X-Chummer-Installation"),
                    Header("X-Chummer-Grant"), Header("X-Chummer-Packet-Issued"), Header("X-Chummer-Packet-Key"),
                    "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes)));
                using var rsa = RSA.Create(); rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(Keys.PublicKey!), out _);
                Require(rsa.VerifyData(Encoding.UTF8.GetBytes(canonical), Convert.FromBase64String(Header("X-Chummer-Packet-Signature")),
                    HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1), "Suggestion body/path not covered by installation signature.");
                ObserveSignedRequest?.Invoke(request, body);
                if (BeforeRouteReply is not null) await BeforeRouteReply(path);
                if (BeforeReply is not null) await BeforeReply();
                return Reply?.Invoke(path, body) ?? new(HttpStatusCode.ServiceUnavailable);
            }
            if (path.EndsWith("/revoke", StringComparison.Ordinal)) return ContinuationJsonResponse(new JsonObject());
            string installation = body["installationId"]!.GetValue<string>();
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new {
                installation = new { installationId = installation, grantId = "suggestion-grant", subjectId = "suggestion-subject", status = "active" },
                grant = new { installationId = installation, grantId = "suggestion-grant", status = "active", issuedAtUtc = DateTimeOffset.UtcNow,
                    expiresAtUtc = DateTimeOffset.UtcNow.AddDays(30) }, alreadyClaimed = false, rotated = true,
                operationId = body["operationId"]!.GetValue<string>(), grantTransport = "android-linked-v2"
            }), Encoding.UTF8, "application/json") };
            response.Headers.TryAddWithoutValidation("Authorization", "Bearer suggestion-test-token");
            response.Headers.TryAddWithoutValidation("X-Chummer-Grant", "suggestion-grant");
            return response;
        }
        public void Dispose() { _http.Dispose(); Keys.Dispose(); if (System.IO.Directory.Exists(Directory)) System.IO.Directory.Delete(Directory, true); }
    }
}
