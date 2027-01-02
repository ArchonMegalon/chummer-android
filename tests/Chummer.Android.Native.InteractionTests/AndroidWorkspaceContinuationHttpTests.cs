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
        await RunContinuationDeniedOriginalRecoveryAsync(cancelPreparedSignature: false);
        await RunContinuationDeniedOriginalRecoveryAsync(cancelPreparedSignature: true);
        await RunContinuationOwnerWaitsAsync();
        await RunContinuationBoundsAsync();
        await RunRunnerGrantsReviewAsync();
        await RunRunnerGrantsMalformedAsync();
        await RunRunnerGrantsOwnerWaitsAsync();
        await RunRunnerGrantAssociationReviewAsync();
        await RunRunnerGrantAssociationNegativeAsync();
        await RunRunnerGrantAssociationMalformedAsync();
        await RunRunnerGrantAssociationWaitsAsync();
        await RunRunnerGrantAssociationUnknownAsync();
    }

    private const string RunnerGrantsGroup = "runner-review-group";
    private const string RunnerGrantsPath = "/api/v2/android/linked/groups/runner-grants";
    private const string RunnerGrantReviewPath = "/api/v2/android/linked/groups/runner-grant-review";
    private const string RunnerGrantConfirmPath = RunnerGrantReviewPath + "/confirm";

    private static JsonObject RunnerGrantsBody() => new()
    {
        ["groupId"] = RunnerGrantsGroup,
        ["revision"] = "1234567890abcdef1234567890abcdef",
        ["edition"] = "sr5", ["bonusKarma"] = 99999, ["bonusNuyen"] = 999999999,
        ["qualityId"] = "12345678-90ab-cdef-1234-567890abcdef",
        ["qualitySelection"] = "Chosen detail", ["qualityRequired"] = true,
        ["qualityRuleExceptions"] = new JsonObject
        {
            ["waiveKarmaCost"] = true, ["waiveKarmaLimit"] = false,
            ["waivePrerequisites"] = true, ["suppressKarmaReward"] = true
        },
        ["wareId"] = "abcdef12-3456-7890-abcd-ef1234567890", ["wareRating"] = 100,
        ["wareRuleExceptions"] = new JsonObject
        {
            ["waiveNuyenCost"] = true, ["waiveAvailabilityLimit"] = false, ["waiveLegality"] = true,
            ["waivePrerequisites"] = false, ["waiveEssenceCost"] = true
        }
    };

    private static AndroidRunnerGrantReviewContext RunnerGrantContext(OwnerContextStamp owner) => new(
        owner, RunnerGrantsGroup, "own-runner-ticket", "own-runner-dossier",
        "1234567890abcdef1234567890abcdef", "selected-runner", 4294967296L,
        new string('b', 64), "sha256:" + new string('c', 64));

    private static JsonObject RunnerGrantReviewBody(AndroidRunnerGrantReviewContext context, long bindingVersion = 1) => new()
    {
        ["reviewId"] = "3fabce0123456789abcf111111111111", ["bindingVersion"] = bindingVersion,
        ["runnerDossierId"] = context.RunnerDossierId, ["workspaceId"] = context.WorkspaceId,
        ["remoteRevision"] = context.ExpectedRemoteRevision, ["continuationDigest"] = context.ExpectedContinuationDigest,
        ["grants"] = RunnerGrantsBody()
    };

    private static async Task RunRunnerGrantAssociationReviewAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "runner-association");
        AndroidRunnerGrantReviewContext context = RunnerGrantContext(fixture.Owner.Capture());
        IAndroidAccountLinkService account = fixture.Account;
        JsonObject group = new()
        {
            ["groupId"] = RunnerGrantsGroup, ["name"] = "Group", ["groupType"] = "campaign", ["visibility"] = "private",
            ["role"] = "member", ["canManage"] = false, ["runnerDossierId"] = context.RunnerDossierId,
            ["runnerHandle"] = "Runner", ["updatedAtUtc"] = DateTimeOffset.UtcNow,
            ["members"] = new JsonArray(new JsonObject
            {
                ["role"] = "member", ["runnerHandle"] = "Other runner", ["runnerTicketId"] = "someone-else-ticket"
            })
        };
        fixture.LinkedGroupsResponse = new JsonObject { ["groups"] = new JsonArray(group) };
        Require((await account.ListGroupsAsync()).Single().RunnerTicketId is null,
            "An older group response inferred a ticket from another member.");
        group["runnerTicketId"] = context.RunnerTicketId;
        var listed = (await account.ListGroupsAsync()).Single();
        Require(listed.RunnerTicketId == context.RunnerTicketId && listed.RunnerDossierId == context.RunnerDossierId
            && listed.ToString() == nameof(AndroidLinkedGroup), "Signed own-ticket parsing or diagnostic redaction failed.");

        fixture.RunnerGrantReviewResponse = (confirm, _) => ContinuationJsonResponse(RunnerGrantReviewBody(context));
        var read = await account.ReadRunnerGrantReviewAsync(context, () => context);
        Require(read.Outcome == AndroidRunnerGrantReviewOutcome.Review && read.Review is
            { ReviewId: "3fabce0123456789abcf111111111111", BindingVersion: 1, RemoteRevision: 4294967296L }
            && read.Review.WorkspaceId == context.WorkspaceId && read.Review.RunnerDossierId == context.RunnerDossierId
            && read.Review.ContinuationDigest == context.ExpectedContinuationDigest
            && read.Review.Grants == new AndroidRunnerGrantsReview(RunnerGrantsGroup,
                Guid.ParseExact(context.BriefRevision, "N"), "sr5", 99999, 999999999,
                Guid.Parse("12345678-90ab-cdef-1234-567890abcdef"), "Chosen detail", true, new(true, false, true, true),
                Guid.Parse("abcdef12-3456-7890-abcd-ef1234567890"), 100, new(true, false, true, false, true))
            && !read.UnknownConfirmationOutcome && fixture.RunnerGrantConfirmRequests == 0,
            "The exact signed review did not retain the matching claims or wrote an association.");
        JsonObject request = fixture.LastRunnerGrantReviewRequest!;
        Require(request["groupId"]!.GetValue<string>() == context.GroupId
            && request["runnerTicketId"]!.GetValue<string>() == context.RunnerTicketId
            && request["runnerDossierId"]!.GetValue<string>() == context.RunnerDossierId
            && request["briefRevision"]!.GetValue<string>() == context.BriefRevision
            && request["workspaceId"]!.GetValue<string>() == context.WorkspaceId
            && request["expectedRemoteRevision"]!.GetValue<long>() == context.ExpectedRemoteRevision
            && request["expectedServerToken"]!.GetValue<string>() == context.ExpectedServerToken
            && request["expectedContinuationDigest"]!.GetValue<string>() == context.ExpectedContinuationDigest,
            "Runner review changed the exact ticket-bound selection or truncated a long revision.");
        var denied = await account.ConfirmRunnerGrantReviewAsync(context, false, () => context);
        Require(denied.Outcome == AndroidRunnerGrantReviewOutcome.ConsentRequired && fixture.RunnerGrantConfirmRequests == 0,
            "Runner association dispatched without explicit owner approval.");
        var confirmed = await account.ConfirmRunnerGrantReviewAsync(context, true, () => context);
        Require(confirmed.Outcome == AndroidRunnerGrantReviewOutcome.Confirmed && confirmed.Review?.BindingVersion == 1
            && !confirmed.UnknownConfirmationOutcome && fixture.RunnerGrantConfirmRequests == 1
            && fixture.LastRunnerGrantReviewRequest!["ownerApproved"]!.GetValue<bool>(),
            "The first association confirmation lost explicit owner approval.");
        fixture.RunnerGrantReviewResponse = (confirm, _) => ContinuationJsonResponse(
            RunnerGrantReviewBody(context, confirm ? 4294967298L : 4294967297L));
        read = await account.ReadRunnerGrantReviewAsync(context, () => context);
        confirmed = await account.ConfirmRunnerGrantReviewAsync(context, true, () => context);
        Require(confirmed.Outcome == AndroidRunnerGrantReviewOutcome.Confirmed && confirmed.Review?.BindingVersion == 4294967298L
            && read.Review?.BindingVersion == 4294967297L,
            "A runner association binding version was truncated to an integer.");
        confirmed = await account.ConfirmRunnerGrantReviewAsync(context, true, () => context);
        Require(confirmed.Outcome == AndroidRunnerGrantReviewOutcome.Confirmed && confirmed.Review?.BindingVersion == 4294967298L,
            "An explicit confirmation of an already matching association required an invented version increment.");
        Require(context.ToString() == nameof(AndroidRunnerGrantReviewContext)
            && confirmed.ToString() == nameof(AndroidRunnerGrantReviewResult)
            && confirmed.Review!.ToString() == nameof(AndroidRunnerGrantReview)
            && confirmed.Review.Grants.ToString() == nameof(AndroidRunnerGrantsReview)
            && fixture.Owner.Capture() == context.OriginalOwner && fixture.Account.Snapshot.IsLinked
            && fixture.ContinuationRequests == 0 && fixture.BusinessPaths.Count == 0 && fixture.StarterAiPreferenceReads == 0
            && fixture.CompletionRequests == 0 && fixture.ChapterRequests == 0 && fixture.SceneRequests == 0,
            "Runner association leaked diagnostic context, switched account, mutated a runner or activated hosted AI.");
    }

    private static async Task RunRunnerGrantAssociationNegativeAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "runner-association-negative");
        var context = RunnerGrantContext(fixture.Owner.Capture());
        foreach (var invalid in new[]
        {
            context with { GroupId = "" }, context with { GroupId = new string('g', 129) },
            context with { RunnerTicketId = "other ticket" }, context with { RunnerDossierId = "\0" },
            context with { WorkspaceId = "" }, context with { BriefRevision = new string('0', 32) },
            context with { BriefRevision = "not-a-revision" }, context with { ExpectedRemoteRevision = 0 },
            context with { ExpectedRemoteRevision = -1 }, context with { ExpectedServerToken = "invalid" },
            context with { ExpectedContinuationDigest = "invalid" }
        })
        {
            var result = await fixture.Account.ReadRunnerGrantReviewAsync(invalid, () => invalid);
            Require(result.Outcome == AndroidRunnerGrantReviewOutcome.InvalidRequest && result.Review is null,
                "Invalid runner review context was accepted.");
        }
        foreach (var changed in new[]
        {
            context with { GroupId = "another-group" }, context with { RunnerTicketId = "another-ticket" },
            context with { RunnerDossierId = "another-dossier" }, context with { WorkspaceId = "another-runner" },
            context with { BriefRevision = new string('a', 32) }, context with { ExpectedRemoteRevision = 1 },
            context with { ExpectedServerToken = new string('a', 64) },
            context with { ExpectedContinuationDigest = "sha256:" + new string('a', 64) }
        })
        {
            foreach (bool confirm in new[] { false, true })
            {
                var result = confirm
                    ? await fixture.Account.ConfirmRunnerGrantReviewAsync(context, true, () => changed)
                    : await fixture.Account.ReadRunnerGrantReviewAsync(context, () => changed);
                Require(result.Outcome == AndroidRunnerGrantReviewOutcome.Stale && result.Review is null
                    && !result.UnknownConfirmationOutcome, "A mismatched caller selection was dispatched.");
            }
        }
        Require((await fixture.Account.ReadRunnerGrantReviewAsync(context, null!)).Outcome == AndroidRunnerGrantReviewOutcome.InvalidRequest
            && (await fixture.Account.ReadRunnerGrantReviewAsync(context, () => null)).Outcome == AndroidRunnerGrantReviewOutcome.Stale
            && (await fixture.Account.ReadRunnerGrantReviewAsync(context, () => throw new InvalidOperationException("private"))).Outcome
                == AndroidRunnerGrantReviewOutcome.Stale, "Missing or failing freshness observations authorized a review.");
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        Require((await fixture.Account.ConfirmRunnerGrantReviewAsync(context, true, () => context, canceled.Token)).Outcome
            == AndroidRunnerGrantReviewOutcome.Canceled, "A pre-canceled confirmation was admitted.");
        await fixture.LinkAsync("other-subject", "runner-association-other");
        await fixture.LinkAsync("subject", "runner-association-returned");
        var ownerChanged = await fixture.Account.ConfirmRunnerGrantReviewAsync(context, true, () => context);
        Require(ownerChanged.Outcome == AndroidRunnerGrantReviewOutcome.OwnerChanged && ownerChanged.Review is null
            && !ownerChanged.UnknownConfirmationOutcome && fixture.RunnerGrantReviewRequests == 0 && fixture.RunnerGrantConfirmRequests == 0,
            "A delayed approval survived an A-to-B-to-A owner change or a negative control sent HTTP.");
    }

    private static async Task RunRunnerGrantAssociationMalformedAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "runner-association-malformed");
        var context = RunnerGrantContext(fixture.Owner.Capture());
        async Task Invalid(string raw)
        {
            fixture.RunnerGrantReviewResponse = (_, _) => new(HttpStatusCode.OK)
                { Content = new StringContent(raw, Encoding.UTF8, "application/json") };
            int before = fixture.RunnerGrantReviewRequests;
            var result = await fixture.Account.ReadRunnerGrantReviewAsync(context, () => context);
            Require(result.Outcome == AndroidRunnerGrantReviewOutcome.InvalidResponse && result.Review is null
                && !result.UnknownConfirmationOutcome && fixture.RunnerGrantReviewRequests == before + 1,
                "A malformed review escaped strict parsing or replayed the read.");
        }
        foreach (Action<JsonObject> mutate in new Action<JsonObject>[]
        {
            b => b["reviewId"] = "", b => b["reviewId"] = new string('r', 129), b => b["bindingVersion"] = -1, b => b["bindingVersion"] = 0,
            b => b["reviewId"] = Guid.Empty.ToString("N"), b => b["reviewId"] = "invalid",
            b => b["bindingVersion"] = "1", b => b["bindingVersion"] = 1.5, b => b["bindingVersion"] = ulong.MaxValue,
            b => b["runnerDossierId"] = "another-dossier", b => b["workspaceId"] = "another-runner",
            b => b["remoteRevision"] = 1, b => b["remoteRevision"] = "4294967296",
            b => b["continuationDigest"] = "sha256:" + new string('a', 64), b => b["serverToken"] = "unexpected",
            b => b["grants"] = null, b => b["grants"]!["groupId"] = "another-group",
            b => b["grants"]!["revision"] = new string('a', 32), b => b["grants"]!["bonusKarma"] = -1,
            b => b["grants"]!["edition"] = "sr7", b => b["grants"]!["wareRating"] = 101,
            b => b["grants"]!["qualityRuleExceptions"]!["waiveKarmaCost"] = "true",
            b => b["grants"]!["prompt"] = "not grant authority", b => b["grants"]!["payload"] = "<character />"
        })
        {
            JsonObject body = RunnerGrantReviewBody(context); mutate(body); await Invalid(body.ToJsonString());
        }
        foreach (string field in new[] { "reviewId", "bindingVersion", "runnerDossierId", "workspaceId", "remoteRevision",
            "continuationDigest", "grants" })
        {
            JsonObject body = RunnerGrantReviewBody(context); body.Remove(field); await Invalid(body.ToJsonString());
        }
        string valid = RunnerGrantReviewBody(context).ToJsonString();
        foreach (string raw in new[] { "null", "[]", "{}", "{", new string(' ', 16 * 1024) + valid,
            valid.Replace("\"bindingVersion\":1", "\"bindingVersion\":1,\"bindingVersion\":1", StringComparison.Ordinal),
            valid.Replace("\"bonusKarma\":99999", "\"bonusKarma\":99999,\"bonusKarma\":0", StringComparison.Ordinal) })
            await Invalid(raw);
        fixture.RunnerGrantReviewResponse = (_, _) => ContinuationJsonResponse(RunnerGrantReviewBody(context, 0));
        var unchanged = await fixture.Account.ConfirmRunnerGrantReviewAsync(context, true, () => context);
        Require(unchanged.Outcome == AndroidRunnerGrantReviewOutcome.InvalidResponse && unchanged.Review is null
            && unchanged.UnknownConfirmationOutcome && fixture.RunnerGrantConfirmRequests == 1,
            "An absent confirmation binding became success or a safe-to-retry failure.");
    }

    private static async Task RunRunnerGrantAssociationWaitsAsync()
    {
        foreach (bool confirm in new[] { false, true })
        foreach (bool changeOwner in new[] { false, true })
        foreach (string stage in new[] { "credentials", "signature", "headers", "body" })
        {
            using var fixture = new ContinuationAccountFixture();
            await fixture.LinkAsync("subject", "runner-association-wait");
            var context = RunnerGrantContext(fixture.Owner.Capture());
            AndroidRunnerGrantReviewContext? current = context;
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task Wait() { started.SetResult(); await release.Task; }
            fixture.RunnerGrantReviewResponse = (_, _) => stage == "body"
                ? new(HttpStatusCode.OK) { Content = new RunnerGrantsWaitContent(Wait, RunnerGrantReviewBody(context, 1).ToJsonString()) }
                : ContinuationJsonResponse(RunnerGrantReviewBody(context, 1));
            if (stage == "credentials") fixture.Metadata.BeforeRead = async key =>
            {
                if (key != "chummer.account.installation-grant.v1") return;
                fixture.Metadata.BeforeRead = null; await Wait();
            };
            if (stage == "signature") fixture.Keys.BeforeRelease = async () => { fixture.Keys.BeforeRelease = null; await Wait(); };
            if (stage == "headers") fixture.BeforeHttpResponse = Wait;
            var pending = confirm ? fixture.Account.ConfirmRunnerGrantReviewAsync(context, true, () => current)
                : fixture.Account.ReadRunnerGrantReviewAsync(context, () => current);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (changeOwner)
            {
                if (stage == "credentials") fixture.Clock.Now = fixture.Clock.Now.AddDays(31);
                else await fixture.LinkAsync("other-subject", "runner-association-wait-other").WaitAsync(TimeSpan.FromSeconds(5));
            }
            else current = context with { RunnerTicketId = "replacement-ticket", WorkspaceId = "replacement-runner" };
            release.SetResult();
            var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
            bool dispatched = stage is "headers" or "body";
            Require(result.Outcome == (changeOwner ? AndroidRunnerGrantReviewOutcome.OwnerChanged : AndroidRunnerGrantReviewOutcome.Stale)
                && result.Review is null && result.UnknownConfirmationOutcome == (confirm && dispatched)
                && fixture.RunnerGrantConfirmRequests + fixture.RunnerGrantReviewRequests == (dispatched ? 1 : 0),
                "Runner review survived a selection/owner race or lost the uncertain confirmation distinction.");
        }
    }

    private static async Task RunRunnerGrantAssociationUnknownAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "runner-association-unknown");
        var context = RunnerGrantContext(fixture.Owner.Capture());
        foreach (HttpStatusCode status in new[] { HttpStatusCode.NotFound, HttpStatusCode.Conflict, HttpStatusCode.PreconditionFailed,
            HttpStatusCode.BadRequest, HttpStatusCode.UnprocessableEntity, HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden,
            HttpStatusCode.TooManyRequests, HttpStatusCode.ServiceUnavailable })
        {
            fixture.RunnerGrantReviewResponse = (_, _) => new(status) { Content = new StringContent("private error details") };
            foreach (bool confirm in new[] { false, true })
            {
                int before = fixture.RunnerGrantConfirmRequests + fixture.RunnerGrantReviewRequests;
                var result = confirm ? await fixture.Account.ConfirmRunnerGrantReviewAsync(context, true, () => context)
                    : await fixture.Account.ReadRunnerGrantReviewAsync(context, () => context);
                var expected = status switch
                {
                    HttpStatusCode.NotFound => AndroidRunnerGrantReviewOutcome.Missing,
                    HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed => AndroidRunnerGrantReviewOutcome.Stale,
                    HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => AndroidRunnerGrantReviewOutcome.InvalidRequest,
                    HttpStatusCode.TooManyRequests => AndroidRunnerGrantReviewOutcome.Unavailable,
                    HttpStatusCode.ServiceUnavailable => confirm ? AndroidRunnerGrantReviewOutcome.UnknownConfirmation
                        : AndroidRunnerGrantReviewOutcome.Unavailable,
                    _ => AndroidRunnerGrantReviewOutcome.Rejected
                };
                Require(result.Outcome == expected && result.Review is null
                    && result.UnknownConfirmationOutcome == (confirm && status == HttpStatusCode.ServiceUnavailable)
                    && fixture.RunnerGrantConfirmRequests + fixture.RunnerGrantReviewRequests == before + 1
                    && fixture.Owner.Capture() == context.OriginalOwner && fixture.Account.Snapshot.IsLinked,
                    "A review refusal replayed, cleared credentials, leaked claims or lost its failure distinction.");
            }
        }
        foreach (string failure in new[] { "network", "body", "cancellation" })
        {
            using var canceled = new CancellationTokenSource();
            bool associated = false;
            fixture.RunnerGrantReviewResponse = (_, _) =>
            {
                associated = true; // Hub may have committed before the response is lost.
                if (failure == "body") return new(HttpStatusCode.OK) { Content = new StringContent("{") };
                if (failure == "cancellation") { canceled.Cancel(); throw new OperationCanceledException(canceled.Token); }
                throw new HttpRequestException("private transport context");
            };
            int before = fixture.RunnerGrantConfirmRequests;
            var result = await fixture.Account.ConfirmRunnerGrantReviewAsync(context, true, () => context, canceled.Token);
            Require(result.Outcome == (failure == "body" ? AndroidRunnerGrantReviewOutcome.InvalidResponse
                    : failure == "cancellation" ? AndroidRunnerGrantReviewOutcome.Canceled : AndroidRunnerGrantReviewOutcome.UnknownConfirmation)
                && result.UnknownConfirmationOutcome && result.Review is null && fixture.RunnerGrantConfirmRequests == before + 1,
                "An uncertain confirmation became safe to replay or exposed unverified claims.");
            fixture.RunnerGrantReviewResponse = (confirm, _) =>
            {
                Require(!confirm && associated, "Unknown confirmation recovery replayed the mutation.");
                return ContinuationJsonResponse(RunnerGrantReviewBody(context, 1));
            };
            var observed = await fixture.Account.ReadRunnerGrantReviewAsync(context, () => context);
            Require(observed.Outcome == AndroidRunnerGrantReviewOutcome.Review && observed.Review?.BindingVersion == 1
                && !observed.UnknownConfirmationOutcome && fixture.RunnerGrantConfirmRequests == before + 1,
                "Confirmation recovery was not a read-only observation of the matching association.");
        }
        Require(fixture.BusinessPaths.Count == 0 && fixture.StarterAiPreferenceReads == 0 && fixture.CompletionRequests == 0,
            "Runner association recovery invoked generation or character publication.");
    }

    private static async Task RunRunnerGrantsReviewAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        var unlinked = await fixture.Account.ReadRunnerGrantsAsync(fixture.Owner.Capture(), RunnerGrantsGroup);
        Require(unlinked.Outcome == AndroidRunnerGrantsReviewOutcome.OwnerChanged && unlinked.Review is null
            && fixture.RunnerGrantsRequests == 0, "An unlinked runner-grant read dispatched HTTP.");
        await fixture.LinkAsync("subject", "runner-review");
        OwnerContextStamp owner = fixture.Owner.Capture();
        JsonObject body = RunnerGrantsBody();
        fixture.RunnerGrantsResponse = _ => ContinuationJsonResponse(body);
        var result = await fixture.Account.ReadRunnerGrantsAsync(owner, RunnerGrantsGroup);
        Require(result.Outcome == AndroidRunnerGrantsReviewOutcome.Review
            && result.Review == new AndroidRunnerGrantsReview(RunnerGrantsGroup,
                Guid.ParseExact("1234567890abcdef1234567890abcdef", "N"), "sr5", 99999, 999999999,
                Guid.Parse("12345678-90ab-cdef-1234-567890abcdef"), "Chosen detail", true,
                new(true, false, true, true), Guid.Parse("abcdef12-3456-7890-abcd-ef1234567890"), 100,
                new(true, false, true, false, true))
            && fixture.RunnerGrantsRequests == 1 && fixture.Owner.Capture() == owner
            && fixture.BusinessPaths.Count == 0 && fixture.Account.Snapshot.IsLinked,
            "The signed runner-grant review lost its exact values or changed local account state.");
        body["bonusKarma"] = 0;
        Require(result.Review!.BonusKarma == 99999, "Runner-grant review retained mutable wire data.");
        body["edition"] = "sr6"; body["bonusNuyen"] = 0;
        body["qualityId"] = null; body["qualitySelection"] = null; body["qualityRequired"] = false;
        body["qualityRuleExceptions"] = null; body["wareId"] = null; body["wareRating"] = null;
        body["wareRuleExceptions"] = null;
        result = await fixture.Account.ReadRunnerGrantsAsync(owner, RunnerGrantsGroup);
        Require(result.Outcome == AndroidRunnerGrantsReviewOutcome.Review
            && result.Review is { Edition: "sr6", BonusKarma: 0, BonusNuyen: 0, QualityId: null,
                QualitySelection: null, QualityRequired: false, QualityRuleExceptions: null,
                WareId: null, WareRating: null, WareRuleExceptions: null }, "Empty SR6 grants were rejected.");
        body.Remove("qualityRuleExceptions"); body.Remove("wareRuleExceptions");
        result = await fixture.Account.ReadRunnerGrantsAsync(owner, RunnerGrantsGroup);
        Require(result.Outcome == AndroidRunnerGrantsReviewOutcome.Review, "Omitted optional exceptions were rejected.");
        body = RunnerGrantsBody(); body["qualityRequired"] = false; body["qualitySelection"] = new string('x', 120);
        body["wareRating"] = 1; body.Remove("qualityRuleExceptions"); body.Remove("wareRuleExceptions");
        result = await fixture.Account.ReadRunnerGrantsAsync(owner, RunnerGrantsGroup);
        Require(result.Outcome == AndroidRunnerGrantsReviewOutcome.Review,
            "Attached grants without optional exceptions or valid boundary values were rejected.");

        int sent = fixture.RunnerGrantsRequests;
        foreach (string invalid in new[] { null!, "", " ", "a b", "a\tb", "a\0b", new string('g', 129) })
        {
            result = await fixture.Account.ReadRunnerGrantsAsync(owner, invalid);
            Require(result.Outcome == AndroidRunnerGrantsReviewOutcome.InvalidRequest && result.Review is null,
                "An invalid runner-grant group selector was accepted.");
        }
        Require(fixture.RunnerGrantsRequests == sent, "An invalid runner-grant selector dispatched HTTP.");
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        result = await fixture.Account.ReadRunnerGrantsAsync(owner, RunnerGrantsGroup, canceled.Token);
        Require(result.Outcome == AndroidRunnerGrantsReviewOutcome.Canceled && result.Review is null
            && fixture.RunnerGrantsRequests == sent, "A canceled runner-grant read dispatched HTTP.");
        foreach (var status in new[] { HttpStatusCode.NotFound, HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden,
            HttpStatusCode.TooManyRequests, HttpStatusCode.ServiceUnavailable })
        {
            fixture.RunnerGrantsResponse = _ => new(status) { Content = new StringContent("private error body") };
            result = await fixture.Account.ReadRunnerGrantsAsync(owner, RunnerGrantsGroup);
            Require(result.Outcome == (status == HttpStatusCode.NotFound
                    ? AndroidRunnerGrantsReviewOutcome.NotFound : AndroidRunnerGrantsReviewOutcome.Rejected)
                && result.Review is null && fixture.RunnerGrantsRequests == ++sent && fixture.Owner.Capture() == owner,
                "Runner-grant rejection was retried, leaked a review or lost the not-found distinction.");
        }
        fixture.RunnerGrantsResponse = _ => throw new HttpRequestException("private network detail");
        result = await fixture.Account.ReadRunnerGrantsAsync(owner, RunnerGrantsGroup);
        Require(result.Outcome == AndroidRunnerGrantsReviewOutcome.Unavailable && result.Review is null
            && fixture.RunnerGrantsRequests == ++sent, "A network failure became a missing grant or was retried.");
    }

    private static async Task RunRunnerGrantsMalformedAsync()
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "runner-malformed");
        OwnerContextStamp owner = fixture.Owner.Capture();
        async Task Invalid(HttpResponseMessage response)
        {
            int before = fixture.RunnerGrantsRequests;
            fixture.RunnerGrantsResponse = _ => response;
            var result = await fixture.Account.ReadRunnerGrantsAsync(owner, RunnerGrantsGroup);
            Require(result.Outcome == AndroidRunnerGrantsReviewOutcome.InvalidResponse && result.Review is null
                && fixture.RunnerGrantsRequests == before + 1, "Malformed runner grants escaped validation or were retried.");
        }
        foreach (Action<JsonObject> mutate in new Action<JsonObject>[]
        {
            b => b["groupId"] = "another-group", b => b["groupId"] = RunnerGrantsGroup.ToUpperInvariant(),
            b => b["revision"] = Guid.NewGuid().ToString("D"), b => b["revision"] = new string('0', 32),
            b => b["revision"] = " " + b["revision"]!.GetValue<string>(), b => b["revision"] = null,
            b => b["edition"] = "SR5", b => b["edition"] = null,
            b => b["bonusKarma"] = -1, b => b["bonusKarma"] = 100000, b => b["bonusKarma"] = 1.5,
            b => b["bonusKarma"] = "1", b => b["bonusKarma"] = null,
            b => b["bonusNuyen"] = -1, b => b["bonusNuyen"] = 1000000000, b => b["bonusNuyen"] = long.MaxValue,
            b => b["qualityId"] = "Lucky", b => b["qualityId"] = Guid.Empty.ToString("D"),
            b => b["qualityId"] = Guid.NewGuid().ToString("N"), b => b["qualityId"] = null,
            b => b["qualitySelection"] = " ", b => b["qualitySelection"] = "two\nlines",
            b => b["qualitySelection"] = new string('x', 121), b => b["qualityRequired"] = "true",
            b => b["qualityRuleExceptions"]!["suppressKarmaReward"] = false,
            b => b["qualityRuleExceptions"] = null, b => b.Remove("qualityRuleExceptions"),
            b => b["qualityRuleExceptions"]!["waiveKarmaCost"] = 1,
            b => b["qualityRuleExceptions"]!.AsObject().Remove("waivePrerequisites"),
            b => b["qualityRuleExceptions"]!["authorizeAll"] = true,
            b => b["wareId"] = "ware", b => b["wareId"] = Guid.Empty.ToString("D"),
            b => b["wareId"] = Guid.NewGuid().ToString("N"), b => b["wareId"] = null,
            b => b["wareRating"] = 0, b => b["wareRating"] = 101, b => b["wareRating"] = 1.5,
            b => b["wareRuleExceptions"] = new JsonArray(),
            b => b["wareRuleExceptions"]!["waiveEssenceCost"] = "true",
            b => b["wareRuleExceptions"]!.AsObject().Remove("waiveLegality"),
            b => b["wareRuleExceptions"]!["authorizeAll"] = true,
            b => b["policy"] = new JsonObject { ["authorize"] = true },
            b => { b["qualityId"] = null; b["qualitySelection"] = null; b["qualityRequired"] = false;
                b["qualityRuleExceptions"] = new JsonObject { ["waiveKarmaCost"] = false, ["waiveKarmaLimit"] = false,
                    ["waivePrerequisites"] = false, ["suppressKarmaReward"] = false }; },
            b => { b["wareId"] = null; b["wareRating"] = null;
                b["wareRuleExceptions"] = new JsonObject { ["waiveNuyenCost"] = false, ["waiveAvailabilityLimit"] = false,
                    ["waiveLegality"] = false, ["waivePrerequisites"] = false, ["waiveEssenceCost"] = false }; }
        })
        {
            JsonObject body = RunnerGrantsBody(); mutate(body);
            await Invalid(ContinuationJsonResponse(body));
        }
        foreach (string field in new[] { "groupId", "revision", "edition", "bonusKarma", "bonusNuyen", "qualityId",
            "qualitySelection", "qualityRequired", "wareId", "wareRating" })
        {
            JsonObject body = RunnerGrantsBody(); body.Remove(field);
            await Invalid(ContinuationJsonResponse(body));
        }
        string valid = RunnerGrantsBody().ToJsonString();
        foreach (string raw in new[] { "[]", "null", "{", "{}", "{\"groupId\":\"runner-review-group\"," + valid[1..],
            valid.Replace("\"waiveKarmaCost\":true", "\"waiveKarmaCost\":true,\"waiveKarmaCost\":false", StringComparison.Ordinal),
            valid.Replace("\"waiveEssenceCost\":true", "\"waiveEssenceCost\":true,\"waiveEssenceCost\":false", StringComparison.Ordinal),
            new string(' ', 16 * 1024) + valid })
            await Invalid(new(HttpStatusCode.OK) { Content = new StringContent(raw, Encoding.UTF8, "application/json") });
    }

    private static async Task RunRunnerGrantsOwnerWaitsAsync()
    {
        using (var fixture = new ContinuationAccountFixture())
        {
            await fixture.LinkAsync("subject", "runner-owner-A");
            OwnerContextStamp original = fixture.Owner.Capture();
            await fixture.LinkAsync("other-subject", "runner-owner-B");
            await fixture.LinkAsync("subject", "runner-owner-A2");
            var result = await fixture.Account.ReadRunnerGrantsAsync(original, RunnerGrantsGroup);
            Require(result.Outcome == AndroidRunnerGrantsReviewOutcome.OwnerChanged && result.Review is null
                && fixture.RunnerGrantsRequests == 0, "A queued runner-grant read survived A-to-B-to-A.");
        }
        foreach (string stage in new[] { "credentials", "signature", "headers", "body", "not-found" })
        {
            using var fixture = new ContinuationAccountFixture();
            await fixture.LinkAsync("subject", "runner-wait-A");
            OwnerContextStamp original = fixture.Owner.Capture();
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task Wait() { started.SetResult(); await release.Task; }
            fixture.RunnerGrantsResponse = _ => stage == "not-found" ? new(HttpStatusCode.NotFound)
                : stage == "body" ? new(HttpStatusCode.OK) { Content = new RunnerGrantsWaitContent(Wait, RunnerGrantsBody().ToJsonString()) }
                : ContinuationJsonResponse(RunnerGrantsBody());
            if (stage == "credentials") fixture.Metadata.BeforeRead = async key =>
            {
                if (key != "chummer.account.installation-grant.v1") return;
                fixture.Metadata.BeforeRead = null; await Wait();
            };
            if (stage == "signature") fixture.Keys.BeforeRelease = async () => { fixture.Keys.BeforeRelease = null; await Wait(); };
            if (stage is "headers" or "not-found") fixture.BeforeHttpResponse = Wait;
            var pending = fixture.Account.ReadRunnerGrantsAsync(original, RunnerGrantsGroup);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (stage == "credentials") fixture.Clock.Now = fixture.Clock.Now.AddDays(31);
            else await fixture.LinkAsync("other-subject", "runner-wait-B").WaitAsync(TimeSpan.FromSeconds(5));
            release.SetResult();
            var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
            Require(result.Outcome == AndroidRunnerGrantsReviewOutcome.OwnerChanged && result.Review is null
                && fixture.RunnerGrantsRequests == (stage is "credentials" or "signature" ? 0 : 1),
                "A runner-grant response survived a credential, signer or HTTP owner transition.");
        }
    }

    private sealed class RunnerGrantsWaitContent(Func<Task> wait, string json) : HttpContent
    {
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await wait();
            await stream.WriteAsync(Encoding.UTF8.GetBytes(json));
        }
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

    private static async Task RunContinuationDeniedOriginalRecoveryAsync(bool cancelPreparedSignature)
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
                .Invoke(journal, [owner, full.Snapshot.Workspace.Id, submitted, null, null,
                    cancelPreparedSignature ? full : null, ReadOnlyMemory<byte>.Empty])!;
            Guid operation = (Guid)pending.GetType().GetProperty("OperationId")!.GetValue(pending)!;
            bool Dispatched() => (bool)journal.GetType().GetMethod("OriginalWasDispatched", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(journal, [owner, operation])!;
            object? Original() => journal.GetType().GetMethod("ReadOriginalPublication", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(journal, [owner, full.Snapshot.Workspace.Id, operation]);
            bool fencedOnSend = false;
            fixture.UpsertResponse = _ =>
            {
                fencedOnSend = Dispatched();
                return ContinuationGatewayDenial();
            };
            int requests = fixture.ContinuationRequests;
            AndroidWorkspaceContinuationWriteResult first;
            if (cancelPreparedSignature)
            {
                using var cancellation = new CancellationTokenSource();
                fixture.Keys.BeforeRelease = () =>
                {
                    fixture.Keys.BeforeRelease = null;
                    cancellation.Cancel();
                    return Task.CompletedTask;
                };
                var stopped = await fixture.Transport.PublishOriginalContinuationAsync(owner, operation, full, null,
                    ReadOnlyMemory<byte>.Empty, 0, null, cancellation.Token);
                var retained = Original();
                Require(cancellation.IsCancellationRequested && stopped.Outcome == AndroidWorkspaceContinuationWriteOutcome.Unavailable
                    && !stopped.UnknownRemoteOutcome && !stopped.DefinitivePublicationRefusal
                    && retained is not null && !Dispatched() && fixture.ContinuationRequests == requests,
                    "Cancelling a prepared signature lost the original or marked an unsent request as dispatched.");
                first = await fixture.Transport.RecoverOriginalContinuationAsync(owner, full.Snapshot.Workspace.Id, operation);
                Require(Equals(retained, Original()), "Resuming a cancelled signature replaced the retained request.");
            }
            else first = await fixture.Transport.PublishOriginalContinuationAsync(owner, operation, full, null, ReadOnlyMemory<byte>.Empty, 0, null);
            Require(fencedOnSend && first.Outcome == AndroidWorkspaceContinuationWriteOutcome.Unauthorized && first.UnknownRemoteOutcome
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
            bool safeRepeat = cancelPreparedSignature
                ? repeated.Outcome == AndroidWorkspaceContinuationWriteOutcome.Unauthorized && fixture.ContinuationRequests == requests + 3
                    && fixture.LastContinuationPath!.EndsWith("/publications/recover", StringComparison.Ordinal)
                : repeated.Outcome == AndroidWorkspaceContinuationWriteOutcome.Unavailable && fixture.ContinuationRequests == requests + 2;
            Require(safeRepeat && repeated.UnknownRemoteOutcome && Custody() == custody,
                "A denied uncertain original was dispatched again or lost its durable no-replay fence.");
            Console.WriteLine(cancelPreparedSignature
                ? "PASS cancelled prepared signature keeps original unsent until proof release then permits lookup only"
                : "PASS denied original publication/recovery retains exact custody and never republishes");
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
        private readonly Func<AndroidAccountLinkService> _createAccount;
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
        internal int StarterAiPreferenceReads;
        internal bool EnableStarterAi { get; init; }
        internal int RunnerGrantsRequests;
        internal Func<JsonObject, HttpResponseMessage>? RunnerGrantsResponse;
        internal int RunnerGrantReviewRequests;
        internal int RunnerGrantConfirmRequests;
        internal JsonObject? LastRunnerGrantReviewRequest;
        internal Func<bool, JsonObject, HttpResponseMessage>? RunnerGrantReviewResponse;
        internal JsonObject? LinkedGroupsResponse;
        private string _subject = "subject";
        private string _grant = "continuation-grant";
        private DateTimeOffset _issuedAt;
        private DateTimeOffset _expiresAt;
        internal int GrantStatusReads;

        internal ContinuationAccountFixture(Func<AndroidNativeCampaignHttpTransport>? nativeCampaignTransportFactory = null,
            bool productionDeadlines = false)
        {
            var keyAuthority = new AndroidAccountLinkKeyAuthority(Keys, Metadata);
            var store = new AccountSystem();
            Type httpType = typeof(AndroidAccountLinkService).Assembly.GetType(
                "Chummer.Android.Platform.AndroidAccountLinkHttpTransport", throwOnError: true)!;
            object http = Activator.CreateInstance(httpType, BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object?[] { new AccountHandler(RespondAsync), productionDeadlines ? null : TimeSpan.FromSeconds(10) }, null)!;
            _http = (IDisposable)http;
            _createAccount = () => (AndroidAccountLinkService)Activator.CreateInstance(typeof(AndroidAccountLinkService),
                BindingFlags.Instance | BindingFlags.NonPublic, null, new object?[] { http, store,
                    keyAuthority, Metadata, (Func<string>)(() => "continuation-test"),
                    (Func<string>)(() => "test-only"), (Func<string>)(() => "x64"), Clock,
                nativeCampaignTransportFactory ?? (static () => new AndroidNativeCampaignHttpTransport(new Native577NoNetworkHandler())) }, null)!;
            Account = _createAccount();
            Owner = new(Account);
        }

        internal async Task<(AndroidAccountLinkService Account, AndroidAccountOwnerContextAccessor Owner)> CreateFreshAccountAsync()
        {
            var account = _createAccount();
            await account.InitializeAsync(default);
            Require(account.Snapshot.IsLinked, "Fresh continuation fixture account did not restore its retained link.");
            return (account, new AndroidAccountOwnerContextAccessor(account));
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
            bool grantStatus = path == "/api/v2/install-linking/grants/status";
            if (grantStatus || path.Contains("/continuation/workspaces/", StringComparison.Ordinal)
                || path == "/api/v2/android/linked/account/ai-preference/read"
                || path == RunnerGrantsPath
                || path is RunnerGrantReviewPath or RunnerGrantConfirmPath or "/api/v2/android/linked/groups"
                || path.StartsWith("/api/v2/android/linked/origin/chapters/", StringComparison.Ordinal)
                || path.StartsWith("/api/v2/android/linked/origin/scenes/", StringComparison.Ordinal)
                || (path.StartsWith("/api/v2/android/linked/characters/completion-rounds/", StringComparison.Ordinal)
                    || path == Chummer.Run.Contracts.Completion.CompletionNativeCampaignProtocol.Path))
            {
                bool chapterRequest = path.StartsWith("/api/v2/android/linked/origin/chapters/", StringComparison.Ordinal);
                bool sceneRequest = path.StartsWith("/api/v2/android/linked/origin/scenes/", StringComparison.Ordinal);
                bool completionRequest = (path.StartsWith("/api/v2/android/linked/characters/completion-rounds/", StringComparison.Ordinal)
                    || path == Chummer.Run.Contracts.Completion.CompletionNativeCampaignProtocol.Path);
                bool aiPreferenceRead = path == "/api/v2/android/linked/account/ai-preference/read";
                bool runnerGrantsRequest = path == RunnerGrantsPath;
                bool runnerGrantReviewRequest = path is RunnerGrantReviewPath or RunnerGrantConfirmPath;
                bool runnerGrantConfirmRequest = path == RunnerGrantConfirmPath;
                bool linkedGroupsRequest = path == "/api/v2/android/linked/groups";
                if (grantStatus) GrantStatusReads++;
                else if (aiPreferenceRead) StarterAiPreferenceReads++;
                else if (runnerGrantsRequest) RunnerGrantsRequests++;
                else if (runnerGrantReviewRequest)
                {
                    if (runnerGrantConfirmRequest) RunnerGrantConfirmRequests++; else RunnerGrantReviewRequests++;
                    LastRunnerGrantReviewRequest = (JsonObject)body.DeepClone();
                }
                else if (linkedGroupsRequest) { }
                else if (completionRequest) CompletionRequests++;
                else if (chapterRequest) ChapterRequests++; else if (sceneRequest) SceneRequests++;
                else { ContinuationRequests++; LastContinuationPath = path; }
                Require(request.Headers.Authorization?.Scheme == "Bearer"
                    && request.Headers.Authorization.Parameter == "continuation-test-token"
                    && !Encoding.UTF8.GetString(bytes).Contains("continuation-test-token", StringComparison.Ordinal)
                    && body.All(property => !property.Key.Equals("accessToken", StringComparison.OrdinalIgnoreCase)),
                    "The real continuation packet omitted its header credential or leaked it into the body.");
                string Header(string name) => request.Headers.GetValues(name).Single();
                if (grantStatus || completionRequest || runnerGrantsRequest || runnerGrantReviewRequest || linkedGroupsRequest || aiPreferenceRead)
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
                if (grantStatus)
                {
                    Require(body.Count == 1 && _issuedAt != default, "The startup grant check lost its original installation.");
                    return ContinuationJsonResponse(new JsonObject
                    {
                        ["installationId"] = Header("X-Chummer-Installation"),
                        ["grantId"] = _grant,
                        ["subjectId"] = _subject,
                        ["status"] = "active",
                        ["issuedAtUtc"] = _issuedAt,
                        ["expiresAtUtc"] = _expiresAt,
                        ["observedAtUtc"] = DateTimeOffset.UtcNow
                    });
                }
                if (runnerGrantsRequest)
                    Require(body.Count == 2 && body["groupId"]!.GetValue<string>() == RunnerGrantsGroup,
                        "Runner-grant read sent more than the exact installation/group selectors.");
                if (runnerGrantReviewRequest)
                {
                    string[] fields = ["installationId", "groupId", "runnerTicketId", "runnerDossierId", "briefRevision",
                        "workspaceId", "expectedRemoteRevision", "expectedServerToken", "expectedContinuationDigest"];
                    Require(body.Count == fields.Length + (runnerGrantConfirmRequest ? 1 : 0)
                        && fields.All(body.ContainsKey)
                        && (!runnerGrantConfirmRequest || body["ownerApproved"]!.GetValue<bool>()),
                        "Runner review sent unexpected fields or omitted explicit confirmation consent.");
                }
                if (BeforeHttpResponse is not null) await BeforeHttpResponse();
                if (aiPreferenceRead)
                {
                    Require(body.Count == 1, "The AI preference check must not send runner data.");
                    return ContinuationJsonResponse(new JsonObject
                    {
                        ["enabled"] = EnableStarterAi,
                        ["revision"] = EnableStarterAi ? 1 : 0,
                        ["revisionId"] = EnableStarterAi ? "683743a2-42de-471e-8329-dac632406ed3" : Guid.Empty.ToString("D")
                    });
                }
                if (runnerGrantsRequest) return RunnerGrantsResponse?.Invoke(body) ?? new(HttpStatusCode.NotFound);
                if (runnerGrantReviewRequest)
                    return RunnerGrantReviewResponse?.Invoke(runnerGrantConfirmRequest, body) ?? new(HttpStatusCode.NotFound);
                if (linkedGroupsRequest)
                {
                    Require(body.Count == 1, "Signed group listing sent unexpected data.");
                    return ContinuationJsonResponse(LinkedGroupsResponse ?? new JsonObject { ["groups"] = new JsonArray() });
                }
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
            _issuedAt = DateTimeOffset.UtcNow;
            _expiresAt = _issuedAt.AddDays(30);
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    installation = new { installationId = installation, grantId = _grant, subjectId = _subject, status = "active" },
                    grant = new { installationId = installation, grantId = _grant, status = "active",
                        issuedAtUtc = _issuedAt, expiresAtUtc = _expiresAt },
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
