using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunAndroidContinuationTransportCasesAsync()
    {
        await RunContinuationRoundTripAsync();
        await RunContinuationMalformedRowsAsync();
        await RunContinuationConflictAndUnknownAsync();
        await RunContinuationDenialFeedbackAsync();
        await RunContinuationDeniedOriginalRecoveryAsync();
        await RunContinuationOwnerWaitsAsync();
        await RunContinuationBoundsAsync();
    }

    private static async Task RunContinuationRoundTripAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "continuation-grant");
        OwnerContextStamp stamp = fixture.Owner.Capture();
        Require(stamp.Owner.NormalizedValue == "install-account-v1:32fc53336d923859934f26f4dfbcddc3cf226ad874aed338112961467fdd8748",
            "The actual Android credential authority disagrees with the fixed Hub interoperability vector.");
        WorkspaceContinuationExport full = ContinuationFixture(stamp);
        var result = await fixture.Transport.UpsertContinuationAsync(stamp, full, 0, null);
        Require(result.Outcome == AndroidWorkspaceContinuationWriteOutcome.Applied
            && result.RemoteRevision == 1 && result.ServerToken == new string('b', 64)
            && !result.UnknownRemoteOutcome && fixture.ContinuationRequests == 1,
            "The signed full-continuation request did not yield the exact CAS receipt.");
        JsonObject written = fixture.LastWrite!;
        Require(written["workspaceContinuation"]!["Snapshot"]!["Workspace"]!["SavedRevision"]!.GetValue<long>() == 5
            && written["workspaceContinuation"]!["Snapshot"]!["DelegatedGmHistorySegmentStarts"]!.AsArray().Count == 1
            && written["workspaceContinuation"]!["Snapshot"]!["DelegatedGmCharacterEdits"]!.AsArray().Count == 2,
            "The signed carrier dropped private receipts, grouping metadata or dirty checkpoint revisions.");
        var row = ContinuationRow(full);
        var legacy = (JsonObject)row.DeepClone();
        legacy["workspaceId"] = "legacy-runner";
        legacy.Remove("workspaceContinuation");
        legacy.Remove("workspaceContinuationDigest");
        fixture.ListRows = new JsonArray(legacy, row);
        IReadOnlyList<AndroidWorkspaceContinuationItem> listed = await fixture.Transport.ListContinuationsAsync(stamp);
        Require(listed.Count == 2 && listed.Single(item => item.Character.WorkspaceId == "legacy-runner") is
            { Continuation: null, RemoteRevision: null, ServerToken: null, UnavailableReason: "complete-continuation-unavailable" },
            "A legacy runner was hidden or silently promoted to a full restore candidate.");
        WorkspaceContinuationExport returned = listed.Single(item => item.Continuation is not null).Continuation!;
        Require(WorkspaceContinuationCodec.Encode(returned, 512 * 1024)
                .SequenceEqual(WorkspaceContinuationCodec.Encode(full, 512 * 1024)),
            "The actual account HTTP roundtrip changed full history, dictionary keys, revisions or timestamp.");
        // The upsert response communicates no-op through the unchanged CAS pair.
        fixture.UpsertResponse = _ => ContinuationJsonResponse(new JsonObject { ["snapshot"] = ContinuationRow(full) });
        result = await fixture.Transport.UpsertContinuationAsync(stamp, full, 1, new string('b', 64));
        Require(result.Outcome == AndroidWorkspaceContinuationWriteOutcome.AlreadyCurrent && !result.UnknownRemoteOutcome,
            "An exact unchanged server CAS pair was not recognized as a no-op.");
        Console.WriteLine("PASS actual signed continuation roundtrip, full GM/aux history, opaque bytes and explicit legacy-unavailable row");
    }

    private static async Task RunContinuationMalformedRowsAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "continuation-malformed");
        OwnerContextStamp stamp = fixture.Owner.Capture();
        WorkspaceContinuationExport full = ContinuationFixture(stamp);
        var attacks = new (string Name, Action<JsonObject> Change)[]
        {
            ("outer digest", row => row["workspaceContinuationDigest"] = new string('0', 64)),
            ("inner digest", row => row["workspaceContinuation"]!["SnapshotDigest"] = new string('0', 64)),
            ("payload projection", row => row["payload"] = "<character><name>other</name></character>"),
            ("workspace projection", row => row["workspaceId"] = "other-runner"),
            ("schema projection", row => row["schemaVersion"] = 2),
            ("timestamp offset", row => row["updatedAtUtc"] = full.Snapshot.Workspace.LastUpdatedUtc.ToOffset(TimeSpan.FromHours(1))),
            ("saved revision", row => row["workspaceContinuation"]!["Snapshot"]!["Workspace"]!["SavedRevision"] = 6),
            ("unknown full member", row => row["workspaceContinuation"]!["Snapshot"]!["unrecognized"] = 7),
            ("missing paired envelope", row => row.Remove("workspaceContinuation")),
            ("missing CAS token", row => row.Remove("serverToken")),
            ("invalid CAS revision", row => row["remoteRevision"] = 0),
            ("foreign owner", row =>
            {
                var foreign = full.Snapshot with { OwnerId = "foreign-owner" };
                var export = new WorkspaceContinuationExport(foreign, WorkspaceContinuationSnapshotDigest.Compute(foreign));
                row["workspaceContinuation"] = JsonNode.Parse(WorkspaceContinuationCodec.Encode(export, 512 * 1024));
                row["workspaceContinuationDigest"] = export.SnapshotDigest;
            })
        };
        foreach ((string name, Action<JsonObject> change) in attacks)
        {
            JsonObject row = ContinuationRow(full);
            change(row);
            // A valid neighbour cannot cause corrupt full history to be skipped.
            fixture.ListRows = new JsonArray(ContinuationRow(ContinuationFixture(stamp, "valid-neighbour")), row);
            await RequireContinuationListRejectedAsync(fixture, stamp, name);
        }
        string valid = new JsonObject { ["snapshots"] = new JsonArray(ContinuationRow(full)) }.ToJsonString();
        string duplicate = valid.Replace("\"SnapshotDigest\":", "\"SnapshotDigest\":\"" + full.SnapshotDigest + "\",\"SnapshotDigest\":", StringComparison.Ordinal);
        Require(duplicate != valid, "The duplicate-property adversarial fixture did not change its input.");
        fixture.ListResponse = () => new(HttpStatusCode.OK) { Content = new StringContent(duplicate, Encoding.UTF8, "application/json") };
        await RequireContinuationListRejectedAsync(fixture, stamp, "duplicate full property");
        Require(fixture.Owner.Capture() == stamp && fixture.Account.Snapshot.IsLinked,
            "A malformed continuation response changed authenticated account ownership.");
        Console.WriteLine("PASS actual continuation list rejects 13 malformed full-carrier cases without partial corruption skipping");
    }

    private static async Task RunContinuationConflictAndUnknownAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "continuation-conflicts");
        OwnerContextStamp stamp = fixture.Owner.Capture();
        WorkspaceContinuationExport full = ContinuationFixture(stamp);
        string credentialBefore = JsonSerializer.Serialize(fixture.Metadata.Inner.Rows.OrderBy(pair => pair.Key));
        foreach (int status in new[] { 409, 428 })
        {
            fixture.UpsertResponse = _ => new((HttpStatusCode)status) { Content = new StringContent("{}") };
            var result = await fixture.Transport.UpsertContinuationAsync(stamp, full, 1, new string('a', 64));
            Require(result.Outcome == AndroidWorkspaceContinuationWriteOutcome.Conflict && !result.UnknownRemoteOutcome
                && fixture.Owner.Capture() == stamp && fixture.Account.Snapshot.IsLinked
                && credentialBefore == JsonSerializer.Serialize(fixture.Metadata.Inner.Rows.OrderBy(pair => pair.Key)),
                "A remote CAS conflict cleared or rotated the actual grant.");
        }
        fixture.UpsertResponse = _ => throw new HttpRequestException("Simulated connection loss after possible commit.");
        int before = fixture.ContinuationRequests;
        var unknown = await fixture.Transport.UpsertContinuationAsync(stamp, full, 1, new string('a', 64));
        Require(unknown.Outcome == AndroidWorkspaceContinuationWriteOutcome.Unavailable && unknown.UnknownRemoteOutcome
            && fixture.ContinuationRequests == before + 1 && fixture.Owner.Capture() == stamp,
            "An unknown remote commit was retried or mistaken for a definite rejection.");
        fixture.UpsertResponse = _ => ContinuationJsonResponse(new JsonObject { ["snapshot"] = new JsonObject() });
        unknown = await fixture.Transport.UpsertContinuationAsync(stamp, full, 1, new string('a', 64));
        Require(unknown.Outcome == AndroidWorkspaceContinuationWriteOutcome.Unavailable && unknown.UnknownRemoteOutcome,
            "A malformed success response incorrectly granted a safe mutation retry.");
        Console.WriteLine("PASS actual continuation 409/428 preserve grants; lost or malformed write outcomes never replay");
    }

    private static HttpResponseMessage ContinuationGatewayDenial()
        => new(HttpStatusCode.Forbidden)
        {
            Content = new StringContent("error code: 1010", Encoding.UTF8, "text/plain")
        };

    private static async Task RunContinuationDenialFeedbackAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "continuation-denial");
        OwnerContextStamp stamp = fixture.Owner.Capture();
        string metadata = JsonSerializer.Serialize(fixture.Metadata.Inner.Rows.OrderBy(pair => pair.Key));
        fixture.ListResponse = ContinuationGatewayDenial;
        int requests = fixture.ContinuationRequests;
        Exception? denied = null;
        try { await fixture.Transport.ListContinuationsAsync(stamp); }
        catch (Exception error) { denied = error; }
        Require(denied is UnauthorizedAccessException
            && denied.Message == "Online runner access was denied. Check your connection and try again later. Your saved runners remain on this device."
            && fixture.ContinuationRequests == requests + 1
            && fixture.Account.Snapshot.IsLinked && fixture.Owner.Capture() == stamp
            && metadata == JsonSerializer.Serialize(fixture.Metadata.Inner.Rows.OrderBy(pair => pair.Key)),
            "A generic gateway denial must stay denied with neutral feedback, no replay and unchanged credentials.");

        fixture.UpsertResponse = _ => ContinuationGatewayDenial();
        requests = fixture.ContinuationRequests;
        var written = await fixture.Transport.UpsertContinuationAsync(stamp, ContinuationFixture(stamp), 0, null);
        Require(written.Outcome == AndroidWorkspaceContinuationWriteOutcome.Unauthorized
            && !written.UnknownRemoteOutcome && written.RemoteRevision is null && written.ServerToken is null
            && fixture.ContinuationRequests == requests + 1
            && fixture.Owner.Capture() == stamp && fixture.Account.Snapshot.IsLinked
            && metadata == JsonSerializer.Serialize(fixture.Metadata.Inner.Rows.OrderBy(pair => pair.Key)),
            "A generic upsert denial changed the existing refusal semantics or credentials, or replayed a write.");

        fixture.ListResponse = () => new(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("unavailable") };
        denied = null;
        try { await fixture.Transport.ListContinuationsAsync(stamp); }
        catch (Exception error) { denied = error; }
        Require(denied is InvalidDataException && denied.Message == "The complete online workspace list is unavailable."
            && fixture.Account.Snapshot.IsLinked && fixture.Owner.Capture() == stamp,
            "Explicit availability failure lost its existing outcome or invalidated the linked owner.");

        // Existing Hub continuation contract: an unknown/expired grant is 401.
        // It is distinct from an unclassified 403, not inferred from gateway text.
        fixture.ListResponse = () => new(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("{\"status\":401,\"detail\":\"installation grant is unknown or expired.\"}",
                Encoding.UTF8, "application/problem+json")
        };
        denied = null;
        try { await fixture.Transport.ListContinuationsAsync(stamp); }
        catch (Exception error) { denied = error; }
        Require(denied is UnauthorizedAccessException && denied.Message == "The original linked account cannot read continuations."
            && !fixture.Account.Snapshot.IsLinked && fixture.Owner.Capture() != stamp,
            "Authoritative grant rejection no longer clears its exact rejected generation.");

        await fixture.LinkAsync("subject", "continuation-denial-old");
        OwnerContextStamp old = fixture.Owner.Capture();
        fixture.BeforeHttpResponse = async () =>
        {
            fixture.BeforeHttpResponse = null;
            await fixture.LinkAsync("subject", "continuation-denial-new");
        };
        denied = null;
        try { await fixture.Transport.ListContinuationsAsync(old); }
        catch (Exception error) { denied = error; }
        Require(denied is UnauthorizedAccessException && fixture.Account.Snapshot.IsLinked
            && fixture.Owner.Capture() != old,
            "A stale 401 erased the concurrently replaced grant.");
        Console.WriteLine("PASS generic continuation denial feedback, unchanged write refusal, explicit unavailability and exact 401 grant rejection");
    }

    private static async Task RunContinuationDeniedOriginalRecoveryAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        var directory = Directory.CreateTempSubdirectory("continuation-denial-recovery-");
        try
        {
            await fixture.LinkAsync("subject", "continuation-denial-recovery");
            typeof(AndroidAccountLinkService).GetMethod("ConfigureRuleEnvironmentTransfers", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(fixture.Account, [directory.FullName, null, null]);
            OwnerContextStamp owner = fixture.Owner.Capture();
            var full = ContinuationFixture(owner);
            object journal = typeof(AndroidAccountLinkService).GetField("_ruleEnvironmentJournal", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(fixture.Account)!;
            Type snapshotType = journal.GetType().GetNestedType("RoamingSnapshot", BindingFlags.NonPublic)!;
            object submitted = snapshotType.GetMethod("From", BindingFlags.Static | BindingFlags.NonPublic, null,
                [typeof(WorkspaceContinuationExport), typeof(WorkspaceRuleEnvironmentTransfer)], null)!.Invoke(null, [full, null])!;
            // Admit the original through the same durable journal used by roaming.
            object pending = journal.GetType().GetMethod("BeginRoamingWrite", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(journal, [owner, full.Snapshot.Workspace.Id, submitted, null, null, null, ReadOnlyMemory<byte>.Empty])!;
            Guid operation = (Guid)pending.GetType().GetProperty("OperationId")!.GetValue(pending)!;
            fixture.UpsertResponse = _ => ContinuationGatewayDenial();
            int requests = fixture.ContinuationRequests;
            var first = await fixture.Transport.PublishOriginalContinuationAsync(owner, operation, full, null, ReadOnlyMemory<byte>.Empty, 0, null);
            Require(first.Outcome == AndroidWorkspaceContinuationWriteOutcome.Unauthorized && first.UnknownRemoteOutcome
                && first.OriginalOperationId is null && !first.DefinitivePublicationRefusal
                && fixture.ContinuationRequests == requests + 1
                && fixture.LastContinuationPath!.EndsWith("/publications/publish", StringComparison.Ordinal),
                "A bare denial was treated as a definitive original-publication receipt.");
            string Custody() => JsonSerializer.Serialize(Directory.GetFiles(directory.FullName, "*", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.Ordinal).Select(path => new
                {
                    Path = Path.GetRelativePath(directory.FullName, path),
                    Digest = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))
                }));
            string custody = Custody();
            Require(Directory.GetFiles(directory.FullName, "*", SearchOption.AllDirectories).Length > 0,
                "Denied original fixture did not retain any publication custody.");
            var recovered = await fixture.Transport.RecoverOriginalContinuationAsync(owner, full.Snapshot.Workspace.Id, operation);
            Require(recovered.Outcome == AndroidWorkspaceContinuationWriteOutcome.Unauthorized && recovered.UnknownRemoteOutcome
                && recovered.OriginalOperationId is null && !recovered.DefinitivePublicationRefusal
                && fixture.ContinuationRequests == requests + 2
                && fixture.LastContinuationPath!.EndsWith("/publications/recover", StringComparison.Ordinal)
                && Custody() == custody && fixture.Account.Snapshot.IsLinked && fixture.Owner.Capture() == owner,
                "Denied reconciliation replayed a publication, changed its exact custody, or invalidated the account.");
            var repeated = await fixture.Transport.PublishOriginalContinuationAsync(owner, operation, full, null, ReadOnlyMemory<byte>.Empty, 0, null);
            Require(repeated.Outcome == AndroidWorkspaceContinuationWriteOutcome.Unavailable && repeated.UnknownRemoteOutcome
                && fixture.ContinuationRequests == requests + 2 && Custody() == custody,
                "A denied uncertain original was dispatched again or lost its durable no-replay fence.");
            Console.WriteLine("PASS denied original publication/recovery retains exact custody and never republishes");
        }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task RunContinuationOwnerWaitsAsync()
    {
        using (var fixture = new ContinuationAccountFixture())
        {
            await fixture.LinkAsync("subject", "continuation-owner-A");
            OwnerContextStamp original = fixture.Owner.Capture();
            WorkspaceContinuationExport full = ContinuationFixture(original);
            await fixture.LinkAsync("other-subject", "continuation-owner-B");
            await fixture.LinkAsync("subject", "continuation-owner-A2");
            var result = await fixture.Transport.UpsertContinuationAsync(original, full, 0, null);
            Require(result.Outcome == AndroidWorkspaceContinuationWriteOutcome.Unauthorized
                && !result.UnknownRemoteOutcome && fixture.ContinuationRequests == 0,
                "A queued original owner stamp survived an actual account A-to-B-to-A transition.");
        }
        using (var fixture = new ContinuationAccountFixture())
        {
            await fixture.LinkAsync("subject", "continuation-signing-A");
            OwnerContextStamp original = fixture.Owner.Capture();
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.Keys.BeforeRelease = async () => { fixture.Keys.BeforeRelease = null; started.SetResult(); await release.Task; };
            Task<AndroidWorkspaceContinuationWriteResult> pending = fixture.Transport.UpsertContinuationAsync(original,
                ContinuationFixture(original), 0, null);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            // This must finish while the hardware signer is suspended; retaining
            // the non-reentrant credential lease across await would deadlock.
            await fixture.LinkAsync("other-subject", "continuation-signing-B").WaitAsync(TimeSpan.FromSeconds(5));
            release.SetResult();
            var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
            Require(result.Outcome == AndroidWorkspaceContinuationWriteOutcome.Unauthorized
                && !result.UnknownRemoteOutcome && fixture.ContinuationRequests == 0,
                "A completed old-key signature escaped after the real account changed.");
        }
        using (var fixture = new ContinuationAccountFixture())
        {
            await fixture.LinkAsync("subject", "continuation-storage-A");
            OwnerContextStamp original = fixture.Owner.Capture();
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.Metadata.BeforeRead = async key =>
            {
                if (key != "chummer.account.installation-grant.v1") return;
                fixture.Metadata.BeforeRead = null;
                started.SetResult();
                await release.Task;
            };
            Task<AndroidWorkspaceContinuationWriteResult> pending = fixture.Transport.UpsertContinuationAsync(original,
                ContinuationFixture(original), 0, null);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            fixture.Clock.Now = fixture.Clock.Now.AddDays(31);
            release.SetResult();
            var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
            Require(result.Outcome == AndroidWorkspaceContinuationWriteOutcome.Unauthorized
                && !result.UnknownRemoteOutcome && fixture.ContinuationRequests == 0,
                "An owner which expired during the secure-store await dispatched a packet.");
        }
        foreach (bool write in new[] { false, true })
        {
            using var fixture = new ContinuationAccountFixture();
            await fixture.LinkAsync("subject", "continuation-http-A");
            OwnerContextStamp original = fixture.Owner.Capture();
            WorkspaceContinuationExport full = ContinuationFixture(original);
            fixture.ListRows = new JsonArray(ContinuationRow(full));
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.BeforeHttpResponse = async () => { started.SetResult(); await release.Task; };
            Task pending = write
                ? fixture.Transport.UpsertContinuationAsync(original, full, 0, null)
                : fixture.Transport.ListContinuationsAsync(original);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await fixture.LinkAsync("other-subject", "continuation-http-B").WaitAsync(TimeSpan.FromSeconds(5));
            release.SetResult();
            if (write)
            {
                var result = await ((Task<AndroidWorkspaceContinuationWriteResult>)pending).WaitAsync(TimeSpan.FromSeconds(5));
                Require(result.Outcome == AndroidWorkspaceContinuationWriteOutcome.Unauthorized && result.UnknownRemoteOutcome,
                    "A possible old-owner commit was reported as authorized or safely retryable under the new owner.");
            }
            else
            {
                bool rejected = false;
                try { await pending.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (UnauthorizedAccessException) { rejected = true; }
                Require(rejected, "An old-owner list response was returned after the actual account changed.");
            }
        }
        using (var fixture = new ContinuationAccountFixture())
        {
            await fixture.LinkAsync("subject", "continuation-owned-capture");
            OwnerContextStamp original = fixture.Owner.Capture();
            WorkspaceContinuationExport full = ContinuationFixture(original);
            byte[] before = WorkspaceContinuationCodec.Encode(full, 512 * 1024);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.Metadata.BeforeRead = async key =>
            {
                if (key != "chummer.account.installation-grant.v1") return;
                fixture.Metadata.BeforeRead = null;
                started.SetResult();
                await release.Task;
            };
            Task<AndroidWorkspaceContinuationWriteResult> pending = fixture.Transport.UpsertContinuationAsync(original, full, 0, null);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            ((Dictionary<string, string>)full.Snapshot.Workspace.Document.AuxiliaryState
                .CharacterCreationFoundationDraft!.FollowUpValues)["story"] = "Changed after capture";
            release.SetResult();
            var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
            byte[] sent = Encoding.UTF8.GetBytes(fixture.LastWrite!["workspaceContinuation"]!.ToJsonString());
            Require(result.Outcome == AndroidWorkspaceContinuationWriteOutcome.Applied
                && WorkspaceContinuationCodec.TryDecodeCandidate(sent, 512 * 1024, out var captured)
                && WorkspaceContinuationCodec.Encode(captured, 512 * 1024).SequenceEqual(before),
                "Caller-owned auxiliary history was reread after secure-store capture or not independently owned.");
        }
        Console.WriteLine("PASS actual continuation owner ABA, secure-store expiry, signer and list/write HTTP transition fences");
    }

    // Hub keeps these public projection/request limits independently of Core's
    // optional 512 KiB wire / 2 MiB canonical transport. Private portable closures
    // have a separate 64 MiB continuation budget and never inline their payload.
    private const int ContinuationRequestLimit = 768 * 1024;

    private static WorkspaceContinuationExport ContinuationWithPayload(WorkspaceContinuationExport full, string payload)
    {
        var snapshot = full.Snapshot with { Workspace = full.Snapshot.Workspace with
        {
            Document = full.Snapshot.Workspace.Document with
            { State = full.Snapshot.Workspace.Document.State with { Payload = payload } }
        } };
        return new(snapshot, WorkspaceContinuationSnapshotDigest.Compute(snapshot));
    }

    private static WorkspaceContinuationExport ContinuationWithStory(WorkspaceContinuationExport full, string story)
    {
        var state = full.Snapshot.Workspace.Document.State;
        var draft = state.AuxiliaryState.CharacterCreationFoundationDraft!;
        var values = new Dictionary<string, string>(draft.FollowUpValues) { ["story"] = story };
        var snapshot = full.Snapshot with { Workspace = full.Snapshot.Workspace with
        {
            Document = full.Snapshot.Workspace.Document with { State = state with
            {
                AuxiliaryState = state.AuxiliaryState with
                { CharacterCreationFoundationDraft = draft with { FollowUpValues = values } }
            } }
        } };
        return new(snapshot, WorkspaceContinuationSnapshotDigest.Compute(snapshot));
    }

    private static byte[] ContinuationCanonical(WorkspaceContinuationExport full)
        => WorkspaceContinuationCodec.Encode(full, WorkspacePrivateRuleSourceClosureBinding.MaximumContinuationBytes);

    private static WorkspaceContinuationExport ContinuationAtCanonicalSize(WorkspaceContinuationExport full, int bytes)
    {
        var empty = ContinuationWithStory(full, "");
        int overhead = ContinuationCanonical(empty).Length;
        Require(bytes >= overhead, "Canonical boundary fixture is smaller than its unchanged history.");
        var sized = ContinuationWithStory(empty, new string('x', bytes - overhead));
        Require(ContinuationCanonical(sized).Length == bytes, "Canonical boundary fixture did not reach the exact byte limit.");
        return sized;
    }

    private static async Task RequireContinuationAcceptedAsync(ContinuationAccountFixture fixture, OwnerContextStamp owner,
        WorkspaceContinuationExport full, bool segmented, string label)
    {
        int requests = fixture.BusinessPaths.Count;
        var result = await fixture.Transport.UpsertContinuationAsync(owner, full, 0, null);
        Require(result.Outcome == AndroidWorkspaceContinuationWriteOutcome.Applied && !result.UnknownRemoteOutcome
            && result.RemoteRevision == 1 && result.ServerToken == new string('b', 64)
            && fixture.BusinessPaths.Count == requests + 1
            && fixture.BusinessPaths[^1] == "/api/v2/install-linking/continuation/workspaces/upsert"
            && fixture.LastWriteRequestBytes <= ContinuationRequestLimit,
            "A supported continuation did not make exactly one bounded signed upsert: " + label);
        var wire = fixture.LastWrite!["workspaceContinuation"]!;
        Require(wire["ContractName"]!.GetValue<string>() == (segmented
                ? WorkspaceContinuationTransport.ContractName : WorkspaceContinuationSnapshot.ContractName)
            && fixture.LastWrite["ruleEnvironment"] is null
            && WorkspaceContinuationTransport.TryDecodeCandidate(Encoding.UTF8.GetBytes(wire.ToJsonString()),
                WorkspaceContinuationTransport.MaximumWireBytes, out var decoded)
            && ContinuationCanonical(decoded).SequenceEqual(ContinuationCanonical(full)),
            "The selected carrier changed complete history or silently chose multipart: " + label);
        fixture.ListRows = new JsonArray(ContinuationRow(full));
        var listed = await fixture.Transport.ListContinuationsAsync(owner);
        Require(listed.Count == 1 && listed[0].Continuation is { } returned
            && ContinuationCanonical(returned).SequenceEqual(ContinuationCanonical(full))
            && fixture.BusinessPaths.Count == requests + 2
            && fixture.BusinessPaths[^1] == "/api/v2/install-linking/continuation/workspaces/list",
            "Signed roster readback did not preserve the full continuation: " + label);
        Console.WriteLine($"PASS continuation {label}: canonical={ContinuationCanonical(full).Length}, "
            + $"request={fixture.LastWriteRequestBytes}, segmented={segmented}, upserts=1, lists=1");
    }

    private static async Task RequireContinuationUnsentAsync(ContinuationAccountFixture fixture, OwnerContextStamp owner,
        WorkspaceContinuationExport full, string label)
    {
        int requests = fixture.BusinessPaths.Count;
        var result = await fixture.Transport.UpsertContinuationAsync(owner, full, 0, null);
        Require(result.Outcome == AndroidWorkspaceContinuationWriteOutcome.Unavailable && !result.UnknownRemoteOutcome
            && result.RemoteRevision is null && result.ServerToken is null
            && fixture.BusinessPaths.Count == requests && fixture.Owner.Capture() == owner && fixture.Account.Snapshot.IsLinked,
            "An out-of-bounds ordinary continuation dispatched, changed authority, or chose another lane: " + label
                + $"; outcome={result.Outcome}, unknown={result.UnknownRemoteOutcome}, requests={fixture.BusinessPaths.Count - requests}, bytes={fixture.LastWriteRequestBytes}");
        Console.WriteLine("PASS continuation rejected before dispatch: " + label);
    }

    private static async Task RunContinuationBoundsAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "continuation-bounds");
        OwnerContextStamp stamp = fixture.Owner.Capture();
        WorkspaceContinuationExport full = ContinuationFixture(stamp);
        await RequireContinuationAcceptedAsync(fixture, stamp, full, false, "ordinary small");

        // The former red case is supported: its canonical envelope exceeds 512
        // KiB but Core's explicit segmented carrier fits the unchanged wire cap.
        var payloadBoundary = ContinuationWithPayload(full, new string('x', 512 * 1024));
        await RequireContinuationAcceptedAsync(fixture, stamp, payloadBoundary, true, "512 KiB public payload");
        await RequireContinuationUnsentAsync(fixture, stamp,
            ContinuationWithPayload(full, new string('x', 512 * 1024 + 1)), "public payload limit + 1 character");

        foreach (int length in new[] { WorkspaceContinuationTransport.MaximumWireBytes,
            WorkspaceContinuationTransport.MaximumWireBytes + 1, WorkspaceContinuationTransport.MaximumCanonicalBytes })
            await RequireContinuationAcceptedAsync(fixture, stamp, ContinuationAtCanonicalSize(full, length),
                length > WorkspaceContinuationTransport.MaximumWireBytes, $"canonical boundary {length}");
        await RequireContinuationUnsentAsync(fixture, stamp,
            ContinuationAtCanonicalSize(full, WorkspaceContinuationTransport.MaximumCanonicalBytes + 1), "canonical limit + 1 byte");

        // Incompressible synthetic history must still fit the wire cap. A fixed
        // seed keeps this transport-only fixture reproducible; it is not a key.
        byte[] entropy = new byte[600 * 1024];
        new Random(1729).NextBytes(entropy);
        var uncompressible = ContinuationWithStory(full, Convert.ToHexStringLower(entropy));
        Require(ContinuationCanonical(uncompressible).Length < WorkspaceContinuationTransport.MaximumCanonicalBytes,
            "Wire-cap fixture must fit the separate canonical cap.");
        await RequireContinuationUnsentAsync(fixture, stamp, uncompressible, "incompressible wire above 512 KiB");

        // Use the actual signed request size to account for installation and
        // JSON framing. Each unescaped payload byte occurs in both projections.
        var seed = ContinuationWithStory(ContinuationWithPayload(full, "x"), "");
        await RequireContinuationAcceptedAsync(fixture, stamp, seed, false, "combined body sizing");
        int remaining = ContinuationRequestLimit - fixture.LastWriteRequestBytes;
        var combined = ContinuationWithStory(ContinuationWithPayload(seed, new string('x', 1 + remaining / 2)),
            remaining % 2 == 0 ? "" : "x");
        Require(ContinuationCanonical(combined).Length < WorkspaceContinuationTransport.MaximumWireBytes,
            "The combined-body fixture must fit the independent full-envelope limit.");
        await RequireContinuationAcceptedAsync(fixture, stamp, combined, false, "768 KiB complete request");
        Require(fixture.LastWriteRequestBytes == ContinuationRequestLimit, "Request boundary was not exact.");
        await RequireContinuationUnsentAsync(fixture, stamp,
            ContinuationWithStory(combined, (remaining % 2 == 0 ? "" : "x") + "x"), "complete request limit + 1 byte");
        await RequireContinuationUnsentAsync(fixture, stamp,
            ContinuationWithPayload(full, new string('x', 400 * 1024)), "original duplicated 400 KiB payload");

        var segmented = ContinuationAtCanonicalSize(full, WorkspaceContinuationTransport.MaximumWireBytes + 1);
        foreach (var attack in new[] { "segment bytes", "canonical length", "carrier digest" })
        {
            var row = ContinuationRow(segmented);
            var envelope = row["workspaceContinuation"]!;
            if (attack == "segment bytes") envelope["Segments"]![0]!["Data"] = "AA";
            else if (attack == "canonical length") envelope["Length"] = WorkspaceContinuationTransport.MaximumCanonicalBytes + 1;
            else envelope["SnapshotDigest"] = new string('0', 64);
            fixture.ListRows = new JsonArray(row);
            await RequireContinuationListRejectedAsync(fixture, stamp, attack);
        }

        var rows = Enumerable.Range(0, 201).Select(index => (JsonNode)ContinuationRow(
            ContinuationFixture(stamp, "bounded-runner-" + index))).ToArray();
        fixture.ListRows = new JsonArray(rows.Take(200).ToArray());
        Require((await fixture.Transport.ListContinuationsAsync(stamp)).Count == 200,
            "The documented 200-row roster boundary was rejected.");
        fixture.ListRows.Add(rows[200]);
        await RequireContinuationListRejectedAsync(fixture, stamp, "201 distinct rows");
        fixture.ListResponse = () =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"snapshots\":[]}") };
            response.Content.Headers.ContentLength = AndroidAccountLinkHttpTransport.MaxResponseBodyBytes + 1;
            return response;
        };
        await RequireContinuationListRejectedAsync(fixture, stamp, "HTTP response byte cap");
        string deep = new string('[', 65) + "0" + new string(']', 65);
        fixture.ListResponse = () => new(HttpStatusCode.OK) { Content = new StringContent(deep) };
        await RequireContinuationListRejectedAsync(fixture, stamp, "HTTP JSON depth cap");
        fixture.ListResponse = null;
        await RunContinuationPortableBoundsAsync(fixture, stamp, full);
        Console.WriteLine("PASS actual continuation carrier integrity, row-count and HTTP reader bounds");
    }

    private static async Task RunContinuationPortableBoundsAsync(ContinuationAccountFixture fixture, OwnerContextStamp stamp,
        WorkspaceContinuationExport full)
    {
        // Portable's Core codec has its own budget. This is a synthetic complete
        // candidate and pointer observation, not a source-admission or upload test.
        var large = ContinuationAtCanonicalSize(ContinuationWithPayload(full, new string('x', 600 * 1024)),
            3 * 1024 * 1024);
        byte[] canonical = ContinuationCanonical(large);
        Require(WorkspaceContinuationCodec.TryDecodeCandidate(canonical,
                WorkspacePrivateRuleSourceClosureBinding.MaximumContinuationBytes, out var portable)
            && ContinuationCanonical(portable).SequenceEqual(canonical),
            "The separate portable codec lost a larger complete character/history.");
        await RequireContinuationUnsentAsync(fixture, stamp, large, "3 MiB portable candidate on ordinary lane");
        var workspace = large.Snapshot.Workspace;
        var binding = new WorkspacePrivateRuleSourceClosureBinding(WorkspacePrivateRuleSourceClosureBinding.SchemaV2,
            stamp.Owner.NormalizedValue, workspace.Id, workspace.ContentRevision, workspace.SavedRevision,
            large.SnapshotDigest, "sha256:" + new string('a', 64), 1, 1024, 0)
        { CurrentEnvironmentDigest = "sha256:" + new string('b', 64) };
        var transfer = new WorkspaceRuleEnvironmentTransfer(WorkspaceRuleEnvironmentTransfer.SchemaV1, binding,
            canonical.Length + 2048);
        var projection = WorkspaceRoamingRuleEnvironmentSnapshot.From(large, transfer);
        Require(projection.Payload == "" && projection.Matches(stamp.Owner.NormalizedValue, large),
            "The larger portable candidate was truncated or inlined into the public projection.");
        var row = JsonSerializer.SerializeToNode(projection, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
        row["remoteRevision"] = 1; row["serverToken"] = new string('b', 64);
        fixture.ListRows = new JsonArray(row);
        int requests = fixture.BusinessPaths.Count;
        var listed = await fixture.Transport.ListContinuationsAsync(stamp);
        Require(listed.Count == 1 && listed[0].Continuation is null && listed[0].RuleEnvironment == transfer
            && listed[0].RemoteRevision == 1 && listed[0].ServerToken == new string('b', 64)
            && fixture.BusinessPaths.Count == requests + 1
            && fixture.BusinessPaths[^1] == "/api/v2/install-linking/continuation/workspaces/list",
            "A valid large portable pointer was rejected or promoted to an ordinary restore candidate.");
        row["payload"] = "must not inline portable character bytes";
        await RequireContinuationListRejectedAsync(fixture, stamp, "mixed portable/ordinary payload");
        row["payload"] = "";
        row["workspaceContinuationDigest"] = new string('0', 64);
        await RequireContinuationListRejectedAsync(fixture, stamp, "portable pointer digest mismatch");
        Console.WriteLine("PASS separate 3 MiB portable codec/pointer path; complete history retained, no inline upload or restore admission");
    }

    private static async Task RequireContinuationListRejectedAsync(ContinuationAccountFixture fixture,
        OwnerContextStamp stamp, string reason)
    {
        bool rejected = false;
        try { await fixture.Transport.ListContinuationsAsync(stamp); }
        catch (InvalidDataException) { rejected = true; }
        Require(rejected, "The actual continuation transport accepted " + reason + ".");
    }

    private static WorkspaceContinuationExport ContinuationFixture(OwnerContextStamp owner,
        string workspaceId = "continuation-runner")
    {
        string ownerId = owner.Owner.NormalizedValue;
        var id = new CharacterWorkspaceId(workspaceId);
        var draft = new CharacterCreationFoundationDraftLedger("unverified-transport-fixture/v1", id, 3, 4,
            new string('a', 64), new string('b', 64), "Human", new("street", "v1"), [], [],
            new Dictionary<string, string> { ["story"] = "Straßenkind — live choice", ["Story"] = "distinct key" },
            ["anchor"], "review", false, new string('c', 64));
        var auxiliary = new WorkspaceDocumentAuxiliaryState(CharacterCreationFoundationDraft: draft,
            CharacterCreationFinalizationArchive: new(new(CharacterCreationFoundationDraft: draft)));
        var workspace = new WorkspaceDocumentSnapshot(id, new(new WorkspaceDocumentState("sr5", 1, "workspace",
            "<character><name>Runner</name></character>") { AuxiliaryState = auxiliary }),
            new DateTimeOffset(2026, 9, 9, 12, 0, 0, TimeSpan.Zero).AddTicks(1234567), 7, 5);
        // Synthetic historical claims test transport fidelity only; neither
        // their digest nor successful HTTP delivery is semantic restore admission.
        var receipts = Enumerable.Range(1, 2).Select(index => new DelegatedGmCharacterEditAuditReceipt(
            DelegatedGmCharacterEditContract.Name, "unverified-" + index, "campaign", "delegation", "gm-owner", ownerId,
            "authority", index, "gm", DelegatedGmCharacterEditContract.GameMasterRole, ownerId, id,
            "Unverified history", new string('a', 64), new string('b', 64), index, index + 1,
            workspace.LastUpdatedUtc, [new(DelegatedGmCharacterPatchOperationKind.Replace,
                DelegatedGmCharacterEditContract.ProfileNotesPath, new string('c', 64), 3)])).ToArray();
        var snapshot = new WorkspaceContinuationSnapshot(ownerId, workspace, receipts) { DelegatedGmHistorySegmentStarts = [1] };
        return new(snapshot, WorkspaceContinuationSnapshotDigest.Compute(snapshot));
    }

    private static JsonObject ContinuationRow(WorkspaceContinuationExport full)
    {
        WorkspaceDocumentSnapshot workspace = full.Snapshot.Workspace;
        return new()
        {
            ["workspaceId"] = workspace.Id.Value, ["rulesetId"] = workspace.Document.RulesetId,
            ["format"] = "NativeXml", ["schemaVersion"] = workspace.Document.SchemaVersion,
            ["payloadKind"] = workspace.Document.PayloadKind, ["payload"] = workspace.Document.Content,
            ["updatedAtUtc"] = workspace.LastUpdatedUtc,
            ["summary"] = new JsonObject { ["name"] = "Runner", ["alias"] = "R", ["metatype"] = "Human" },
            ["remoteRevision"] = 1, ["serverToken"] = new string('b', 64),
            ["workspaceContinuation"] = JsonNode.Parse(WorkspaceContinuationTransport.Encode(full, WorkspaceContinuationTransport.MaximumWireBytes)),
            ["workspaceContinuationDigest"] = full.SnapshotDigest
        };
    }

    private static HttpResponseMessage ContinuationJsonResponse(JsonNode body)
        => new(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    private sealed class ContinuationAccountFixture : IDisposable
    {
        private readonly IDisposable _http;
        internal readonly ContinuationMetadata Metadata = new();
        internal readonly ContinuationKeys Keys = new();
        internal readonly AccountClock Clock = new();
        internal AndroidAccountLinkService Account { get; }
        internal AndroidAccountOwnerContextAccessor Owner { get; }
        internal IAndroidWorkspaceContinuationTransport Transport => Account;
        internal JsonArray ListRows = new();
        internal JsonObject? LastWrite;
        internal int ContinuationRequests;
        internal string? LastContinuationPath;
        internal int LastWriteRequestBytes;
        internal readonly List<string> BusinessPaths = new();
        internal Func<HttpRequestMessage, HttpResponseMessage>? UpsertResponse;
        internal Func<HttpResponseMessage>? ListResponse;
        internal Func<Task>? BeforeHttpResponse;
        internal int ChapterRequests;
        internal Func<string, JsonObject, HttpResponseMessage>? ChapterResponse;
        internal int CompletionRequests;
        internal Func<string, JsonObject, HttpResponseMessage>? CompletionResponse;
        internal int SceneRequests;
        internal Func<string, JsonObject, HttpResponseMessage>? SceneResponse;
        private string _subject = "subject";
        private string _grant = "continuation-grant";

        internal ContinuationAccountFixture(Func<AndroidNativeCampaignHttpTransport>? nativeCampaignTransportFactory = null,
            bool productionDeadlines = false)
        {
            var keyAuthority = new AndroidAccountLinkKeyAuthority(Keys, Metadata);
            Type httpType = typeof(AndroidAccountLinkService).Assembly.GetType(
                "Chummer.Android.Platform.AndroidAccountLinkHttpTransport", throwOnError: true)!;
            object http = Activator.CreateInstance(httpType, BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object?[] { new AccountHandler(RespondAsync), productionDeadlines ? null : TimeSpan.FromSeconds(10) }, null)!;
            _http = (IDisposable)http;
            Account = (AndroidAccountLinkService)Activator.CreateInstance(typeof(AndroidAccountLinkService),
                BindingFlags.Instance | BindingFlags.NonPublic, null, new object?[] { http, new AccountSystem(),
                    keyAuthority, Metadata, (Func<string>)(() => "continuation-test"),
                    (Func<string>)(() => "test-only"), (Func<string>)(() => "x64"), Clock,
                nativeCampaignTransportFactory ?? (static () => new AndroidNativeCampaignHttpTransport(new Native577NoNetworkHandler())) }, null)!;
            Owner = new(Account);
        }

        internal async Task LinkAsync(string subject, string grant)
        {
            _subject = subject;
            _grant = grant;
            await Account.BeginLinkAsync();
            await Account.ResumePendingLinkAsync();
            Require(Account.Snapshot.IsLinked, "Actual continuation fixture account linking failed.");
        }

        private async Task<HttpResponseMessage> RespondAsync(HttpRequestMessage request, CancellationToken token)
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path.Contains("/continuation/", StringComparison.Ordinal)) BusinessPaths.Add(path);
            byte[] bytes = await request.Content!.ReadAsByteArrayAsync(token);
            JsonObject body = JsonNode.Parse(bytes)!.AsObject();
            if (path.Contains("/continuation/workspaces/", StringComparison.Ordinal)
                || path.StartsWith("/api/v2/android/linked/origin/chapters/", StringComparison.Ordinal)
                || path.StartsWith("/api/v2/android/linked/origin/scenes/", StringComparison.Ordinal)
                || (path.StartsWith("/api/v2/android/linked/characters/completion-rounds/", StringComparison.Ordinal)
                    || path == Chummer.Run.Contracts.Completion.CompletionNativeCampaignProtocol.Path))
            {
                bool chapterRequest = path.StartsWith("/api/v2/android/linked/origin/chapters/", StringComparison.Ordinal);
                bool sceneRequest = path.StartsWith("/api/v2/android/linked/origin/scenes/", StringComparison.Ordinal);
                bool completionRequest = (path.StartsWith("/api/v2/android/linked/characters/completion-rounds/", StringComparison.Ordinal)
                    || path == Chummer.Run.Contracts.Completion.CompletionNativeCampaignProtocol.Path);
                if (completionRequest) CompletionRequests++;
                else if (chapterRequest) ChapterRequests++; else if (sceneRequest) SceneRequests++;
                else { ContinuationRequests++; LastContinuationPath = path; }
                Require(request.Headers.Authorization?.Scheme == "Bearer"
                    && request.Headers.Authorization.Parameter == "continuation-test-token"
                    && !Encoding.UTF8.GetString(bytes).Contains("continuation-test-token", StringComparison.Ordinal)
                    && body.All(property => !property.Key.Equals("accessToken", StringComparison.OrdinalIgnoreCase)),
                    "The real continuation packet omitted its header credential or leaked it into the body.");
                string Header(string name) => request.Headers.GetValues(name).Single();
                if (completionRequest)
                    Require(request.Method == HttpMethod.Post && request.RequestUri.Scheme == "https"
                        && request.RequestUri.Host == "chummer.run" && request.RequestUri.Port == 443
                        && request.RequestUri.UserInfo.Length == 0 && request.RequestUri.Query.Length == 0
                        && body["installationId"]!.GetValue<string>() == Header("X-Chummer-Installation")
                        && Header("X-Chummer-Grant") == _grant
                        && Header("X-Chummer-App-Proof") == "chummer.android.packet.v2",
                        "Completion request lost the exact signed origin/installation/grant binding.");
                string canonical = string.Join('\n', "chummer.android.packet.v2", "POST", path,
                    Header("X-Chummer-Installation"), Header("X-Chummer-Grant"), Header("X-Chummer-Packet-Issued"),
                    Header("X-Chummer-Packet-Key"), "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes)));
                using var rsa = RSA.Create();
                rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(Keys.PublicKey!), out _);
                Require(rsa.VerifyData(Encoding.UTF8.GetBytes(canonical),
                    Convert.FromBase64String(Header("X-Chummer-Packet-Signature")), HashAlgorithmName.SHA256,
                    RSASignaturePadding.Pkcs1), "The real continuation HTTP body was not covered by the device signature.");
                if (BeforeHttpResponse is not null) await BeforeHttpResponse();
                if (completionRequest) return CompletionResponse?.Invoke(path, body) ?? new(HttpStatusCode.NotFound);
                if (sceneRequest)
                    return SceneResponse?.Invoke(path, body) ?? new(HttpStatusCode.NotFound);
                if (chapterRequest)
                    return ChapterResponse?.Invoke(path, body) ?? new(HttpStatusCode.NotFound);
                if (path.EndsWith("/list", StringComparison.Ordinal))
                    return ListResponse?.Invoke() ?? ContinuationJsonResponse(new JsonObject { ["snapshots"] = ListRows.DeepClone() });
                LastWrite = body;
                LastWriteRequestBytes = bytes.Length;
                if (UpsertResponse is not null) return UpsertResponse(request);
                JsonObject row = (JsonObject)body.DeepClone();
                row["summary"] = new JsonObject();
                row["remoteRevision"] = body["expectedRemoteRevision"]!.GetValue<long>() + 1;
                row["serverToken"] = new string('b', 64);
                return ContinuationJsonResponse(new JsonObject { ["snapshot"] = row });
            }
            if (path.EndsWith("/revoke", StringComparison.Ordinal)) return ContinuationJsonResponse(new JsonObject());
            string installation = body["installationId"]!.GetValue<string>();
            string operation = body["operationId"]!.GetValue<string>();
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    installation = new { installationId = installation, grantId = _grant, subjectId = _subject, status = "active" },
                    grant = new { installationId = installation, grantId = _grant, status = "active",
                        issuedAtUtc = DateTimeOffset.UtcNow, expiresAtUtc = DateTimeOffset.UtcNow.AddDays(30) },
                    alreadyClaimed = false, rotated = true, operationId = operation, grantTransport = "android-linked-v2"
                }), Encoding.UTF8, "application/json")
            };
            response.Headers.TryAddWithoutValidation("Authorization", "Bearer continuation-test-token");
            response.Headers.TryAddWithoutValidation("X-Chummer-Grant", _grant);
            return response;
        }

        public void Dispose() { _http.Dispose(); Keys.Dispose(); }
    }

    private sealed class ContinuationMetadata : IAndroidAccountLinkKeyMetadataStore
    {
        internal readonly AccountMetadata Inner = new();
        internal Func<string, Task>? BeforeRead;
        public async Task<string?> GetAsync(string key, CancellationToken token = default)
        { if (BeforeRead is not null) await BeforeRead(key); return await Inner.GetAsync(key, token); }
        public Task SetAsync(string key, string value, CancellationToken token = default) => Inner.SetAsync(key, value, token);
        public Task RemoveAsync(string key, CancellationToken token = default) => Inner.RemoveAsync(key, token);
    }

    private sealed class ContinuationKeys : IAndroidDeviceKeyStore, IDisposable
    {
        private readonly AccountDeviceKeys _inner = new();
        internal string? PublicKey;
        internal Func<Task>? BeforeRelease;
        public async Task<AndroidDevicePublicKey> CreateAsync(string alias, CancellationToken token = default)
        { var key = await _inner.CreateAsync(alias, token); PublicKey = key.PublicKey; return key; }
        public async Task<AndroidDevicePublicKey> GetPublicKeyAsync(string alias, CancellationToken token = default)
        { var key = await _inner.GetPublicKeyAsync(alias, token); PublicKey = key.PublicKey; return key; }
        public async Task<byte[]> SignAsync(string alias, ReadOnlyMemory<byte> payload, CancellationToken token = default)
        { byte[] signature = await _inner.SignAsync(alias, payload, token); if (BeforeRelease is not null) await BeforeRelease(); return signature; }
        public Task DeleteAsync(string alias, CancellationToken token = default) => _inner.DeleteAsync(alias, token);
        public void Dispose() => _inner.Dispose();
    }
}
