using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Platform;
using Chummer.Run.Contracts.Community;
using Chummer.Application.Owners;
using System.Reflection;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunOriginChapterHttpCasesAsync()
    {
        OriginDossierBookRuntimeTests.RunAuthoringSource();
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        OriginChapterSource source = new("runner", "chapter", new string('a', 64), "choice-1", "de-AT",
            "Nera", [new("metatype", "choice-1", "Elf")]);
        string digest = OriginChapterSourceIdentity.Digest(source);
        string id = OriginChapterSourceIdentity.RequestId(source);
        var queued = new OriginChapterAuthoringJob(id, digest, source,
            OriginChapterAuthoringStates.AwaitingAuthoring, "first_book_ai", null, null);
        var ready = queued with { State = OriginChapterAuthoringStates.ReviewRequired,
            DraftText = "Ein ausdrücklich synthetischer Entwurf.", ProviderReceiptDigest = new string('b', 64) };
        string textDigest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(ready.DraftText))).ToLowerInvariant();
        var accepted = ready with { ReaderAcceptedTextDigest = textDigest };
        using (var fixture = new ContinuationAccountFixture())
        {
            await fixture.LinkAsync("subject", "chapter-registration-recovery");
            IAndroidOriginChapterTransport transport = fixture.Account;
            var owner = fixture.Owner.Capture();
            foreach (string body in new[] {
                JsonSerializer.Serialize(new { schema = "chummer.origin.chapter-missing/v1", requestId = id,
                    canRegisterSameRequest = true }, json),
                "", "missing", "{}",
                JsonSerializer.Serialize(new { schema = "chummer.origin.chapter-missing/v1", requestId = "another-chapter",
                    canRegisterSameRequest = true }, json),
                JsonSerializer.Serialize(new { schema = "chummer.origin.chapter-missing/v1", requestId = id,
                    canRegisterSameRequest = false }, json),
                "{\"schema\":\"chummer.origin.chapter-missing/v1\",\"requestId\":\"wrong\",\"requestId\":\"" + id
                    + "\",\"canRegisterSameRequest\":true}" })
            {
                fixture.ChapterResponse = (_, _) => new(HttpStatusCode.NotFound)
                    { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                var missing = await transport.ReadChapterAsync(owner, source);
                bool exact = body == JsonSerializer.Serialize(new { schema = "chummer.origin.chapter-missing/v1",
                    requestId = id, canRegisterSameRequest = true }, json);
                Require(missing.MissingRegistrationConfirmed == exact && missing.Job is null,
                    "Only the exact authenticated Hub absence response may recover a frozen registration.");
            }
        }
        using (var fixture = new ContinuationAccountFixture())
        using (var ui = new IssuedPageUiContext())
        {
            await fixture.LinkAsync("subject", "chapter-ui-thread");
            IAndroidOriginChapterTransport transport = fixture.Account;
            var owner = fixture.Owner.Capture();
            await ui.RunAsync(async () =>
            {
                foreach (int operation in new[] { 0, 1, 2 })
                {
                    bool disposed = false;
                    fixture.ChapterResponse = (_, _) =>
                    {
                        Require(!ReferenceEquals(SynchronizationContext.Current, ui),
                            "Chapter HTTP dispatch ran on the UI context.");
                        return new(operation == 0 ? HttpStatusCode.NotFound : HttpStatusCode.OK)
                        {
                            Content = new OffUiChapterContent(operation == 0 ? "missing" :
                                JsonSerializer.Serialize(operation == 1 ? queued : accepted, json), () =>
                                {
                                    Require(!ReferenceEquals(SynchronizationContext.Current, ui),
                                        "Chapter response disposal ran on the UI context.");
                                    disposed = true;
                                })
                        };
                    };
                    var response = operation switch
                    {
                        0 => await transport.ReadChapterAsync(owner, source),
                        1 => await transport.RequestChapterAsync(owner, source, true),
                        _ => await transport.AcceptChapterAsync(owner, source,
                            ready.ProviderReceiptDigest!, ready.DraftText!, true)
                    };
                    Require(response.Outcome == (operation == 0 ? AndroidOriginChapterOutcome.NotFound
                            : AndroidOriginChapterOutcome.Available) && disposed
                        && ReferenceEquals(SynchronizationContext.Current, ui),
                        "Chapter I/O must leave the UI context, dispose even unread responses off-thread, and return to its caller.");
                }
            });
        }
        // Parse with case-sensitive object keys, as an actual wire payload does.
        // SerializeToNode(Web options) would replace an existing property when
        // adding a differently cased alias, erasing the hostile test condition.
        JsonObject Wire(OriginChapterAuthoringJob job) => JsonNode.Parse(JsonSerializer.Serialize(job, json))!.AsObject();
        using (var fixture = new ContinuationAccountFixture())
        {
            await fixture.LinkAsync("subject", "chapter-opportunities");
            IAndroidOriginChapterTransport transport = fixture.Account;
            var owner = fixture.Owner.Capture();
            var approved = source with { NarrativeContext = new("turn", new string('c', 64),
                [new("school", "Military school", OriginChapterOpportunityAvailability.Unavailable)]) };
            var admitted = queued with { Source = approved, SourceDigest = OriginChapterSourceIdentity.Digest(approved) };
            Require(OriginChapterSourceIdentity.RequestId(approved) == id && admitted.SourceDigest != digest,
                "Optional hints created another lookup key or escaped the full consent digest.");
            fixture.ChapterResponse = (path, body) =>
            {
                Require(path.EndsWith("/read", StringComparison.Ordinal) && body["requestId"]!.GetValue<string>() == id
                    && !body.ContainsKey("authoring") && !body.ContainsKey("source"),
                    "Discovering an existing chapter sent facts or granted consent.");
                return ContinuationJsonResponse(Wire(admitted));
            };
            var recovered = await transport.ReadChapterAsync(owner, source);
            Require(recovered.Job is { } job && job.SourceDigest == admitted.SourceDigest
                && OriginChapterSourceIdentity.Digest(job.Source) == admitted.SourceDigest
                && job.Source.NarrativeContext?.Opportunities.Single().Availability == "unavailable",
                "Read-only recovery substituted new opportunities for the server-approved input.");
            fixture.ChapterResponse = (_, _) => ContinuationJsonResponse(Wire(admitted));
            Require((await transport.RequestChapterAsync(owner, source, true)).Job is null,
                "A source-changing creation response bypassed exact consent.");
            fixture.ChapterResponse = (_, _) => ContinuationJsonResponse(Wire(admitted with {
                State = ready.State, DraftText = ready.DraftText, ProviderReceiptDigest = ready.ProviderReceiptDigest,
                ReaderAcceptedTextDigest = textDigest }));
            Require((await transport.AcceptChapterAsync(owner, source, ready.ProviderReceiptDigest!, ready.DraftText!, true)).Job is null,
                "Reader acceptance ignored the full approved context digest.");
            var changedHistory = approved with { RunnerName = "Different runner" };
            fixture.ChapterResponse = (_, _) => ContinuationJsonResponse(Wire(admitted with {
                Source = changedHistory, SourceDigest = OriginChapterSourceIdentity.Digest(changedHistory) }));
            Require((await transport.ReadChapterAsync(owner, source)).Job is null,
                "Context recovery admitted a different history with a self-consistent source digest.");
        }
        using (var fixture = new ContinuationAccountFixture())
        {
            await fixture.LinkAsync("subject", "chapter-grant");
            IAndroidOriginChapterTransport transport = fixture.Account;
            var owner = fixture.Owner.Capture();
            var rejected = await transport.RequestChapterAsync(owner, source, false);
            Require(rejected.Job is null && fixture.ChapterRequests == 0, "Absent consent sent narrative facts.");
            var absent = await transport.ReadChapterAsync(owner, source);
            Require(absent.Outcome == AndroidOriginChapterOutcome.NotFound && fixture.ChapterRequests == 1,
                "A missing chapter was not distinguished from a transport failure.");
            fixture.ChapterResponse = (path, body) =>
            {
                Require(path.EndsWith("/request", StringComparison.Ordinal), "Unexpected chapter operation.");
                var request = body["authoring"]!.Deserialize<OriginChapterAuthoringRequest>(json)!;
                Require(request.RequestId == id && request.ExternalProcessingConsent
                    && OriginChapterSourceIdentity.Digest(request.Source) == digest, "Signed source or consent changed.");
                return ContinuationJsonResponse(Wire(queued));
            };
            var pending = await transport.RequestChapterAsync(owner, source, true);
            Require(pending.Job?.State == OriginChapterAuthoringStates.AwaitingAuthoring && !pending.UnknownRemoteOutcome,
                "The exact chapter request was not retained.");
            var previous = new OriginChapterPredecessor("accepted-previous", new string('c', 64), new string('d', 64), new string('e', 64));
            fixture.ChapterResponse = (path, body) =>
            {
                var request = body["authoring"]!.Deserialize<OriginChapterAuthoringRequest>(json)!;
                Require(request.Previous == previous, "The signed request lost its exact accepted predecessor.");
                return ContinuationJsonResponse(Wire(queued with { Previous = previous }));
            };
            Require((await transport.RequestChapterAsync(owner, source, true, previous: previous)).Job?.Previous == previous,
                "The exact predecessor was not retained in request readback.");
            fixture.ChapterResponse = (_, _) => ContinuationJsonResponse(Wire(queued));
            Require((await transport.RequestChapterAsync(owner, source, true, previous: previous)).Job is null,
                "The server silently dropping the predecessor was accepted.");
            fixture.ChapterResponse = (_, _) => ContinuationJsonResponse(Wire(queued with
                { Previous = previous with { TextDigest = new string('f', 64) } }));
            Require((await transport.RequestChapterAsync(owner, source, true, previous: previous)).Job is null,
                "A changed accepted predecessor was accepted.");
            int priorRequests = fixture.ChapterRequests;
            Require((await transport.RequestChapterAsync(owner, source, true, previous: previous with { SourceDigest = "invalid" })).Job is null
                && (await transport.RequestChapterAsync(owner, source, true, previous: previous with { RequestId = id })).Job is null
                && fixture.ChapterRequests == priorRequests, "Invalid/self predecessors reached the network.");
            int before = fixture.ChapterRequests;
            fixture.ChapterResponse = (_, _) => throw new HttpRequestException("Lost after possible write.");
            var lost = await transport.RequestChapterAsync(owner, source, true);
            Require(lost.UnknownRemoteOutcome && lost.Job is null && fixture.ChapterRequests == before + 1,
                "An uncertain write was retried or reported as definitely absent.");
            fixture.ChapterResponse = (path, body) =>
            {
                Require(path.EndsWith("/read", StringComparison.Ordinal) && body["requestId"]!.GetValue<string>() == id
                    && !body.ContainsKey("authoring"), "Recovery resent facts or changed job identity.");
                return ContinuationJsonResponse(Wire(ready));
            };
            var recovered = await transport.ReadChapterAsync(owner, source);
            Require(recovered.Job?.DraftText == ready.DraftText && recovered.Job.RequiresReaderReview
                && !recovered.Job.PublicationAuthorized && !recovered.Job.AffectsMechanics,
                "The readback did not preserve the review-only result.");
            Require(OriginChapterSourceIdentity.RequestId(JsonSerializer.Deserialize<OriginChapterSource>(
                JsonSerializer.Serialize(source, json), json)!) == id, "Cold reconstruction invented a second paid request.");
            before = fixture.ChapterRequests;
            Require((await transport.AcceptChapterAsync(owner, source, ready.ProviderReceiptDigest!, ready.DraftText, false)).Job is null
                && fixture.ChapterRequests == before, "Missing reader confirmation reached Hub.");
            fixture.ChapterResponse = (path, body) =>
            {
                Require(path.EndsWith("/accept", StringComparison.Ordinal) && body["sourceDigest"]!.GetValue<string>() == digest
                    && body["providerReceiptDigest"]!.GetValue<string>() == ready.ProviderReceiptDigest
                    && body["textDigest"]!.GetValue<string>() == textDigest && body["explicitlyConfirmed"]!.GetValue<bool>()
                    && !body.ContainsKey("authoring") && !body.ContainsKey("draftText"), "Acceptance did not bind exactly the reviewed bytes.");
                return ContinuationJsonResponse(Wire(accepted));
            };
            Require((await transport.AcceptChapterAsync(owner, source, ready.ProviderReceiptDigest!, ready.DraftText, true))
                .Job?.ReaderAcceptedTextDigest == textDigest, "The signed reader acceptance was not returned.");
            fixture.ChapterResponse = (_, _) => ContinuationJsonResponse(Wire(ready));
            Require((await transport.AcceptChapterAsync(owner, source, ready.ProviderReceiptDigest!, ready.DraftText, true))
                .Job is null, "An unchanged/unaccepted job was reported as accepted.");
            fixture.ChapterResponse = (_, _) => throw new HttpRequestException("Lost acceptance response.");
            before = fixture.ChapterRequests;
            var uncertainAcceptance = await transport.AcceptChapterAsync(owner, source, ready.ProviderReceiptDigest!, ready.DraftText, true);
            Require(uncertainAcceptance.UnknownRemoteOutcome && fixture.ChapterRequests == before + 1,
                "Unknown acceptance was blindly retried or reported as definitely absent.");
            fixture.ChapterResponse = (_, _) => ContinuationJsonResponse(Wire(accepted));
            Require((await transport.ReadChapterAsync(owner, source)).Job?.ReaderAcceptedTextDigest == textDigest,
                "Cold acceptance readback was not recoverable.");

            var attacks = new Action<JsonObject>[]
            {
                row => row["requestId"] = "other",
                row => row["sourceDigest"] = new string('c', 64),
                row => row["source"]!["workspaceId"] = "other",
                row => row["source"]!["facts"]![0]!["text"] = "unchosen future",
                row => row["state"] = "approved",
                row => row["provider"] = "unapproved",
                row => row["requiresReaderReview"] = false,
                row => row["affectsMechanics"] = true,
                row => row["publicationAuthorized"] = true,
                row => row["providerReceiptDigest"] = "unbound",
                row => row["draftText"] = new string('z', 65537),
                row => row["readerAcceptedTextDigest"] = new string('f', 64),
                row => row["DraftText"] = "case alias",
                row => row.Remove("source"),
                row => row["unexpectedSecret"] = "must-not-pass"
            };
            for (int attackIndex = 0; attackIndex < attacks.Length; attackIndex++)
            {
                var row = Wire(ready); attacks[attackIndex](row);
                fixture.ChapterResponse = (_, _) => ContinuationJsonResponse(row);
                var malformed = await transport.ReadChapterAsync(owner, source);
                Require(malformed.Outcome == AndroidOriginChapterOutcome.Unavailable && malformed.Job is null
                    && !malformed.RetryableReadFailure,
                    $"Malformed chapter case {attackIndex} returned {malformed.Outcome}; job present: {malformed.Job is not null}.");
            }
            fixture.ChapterResponse = (_, _) => new(HttpStatusCode.OK) { Content = new StringContent(new string(' ', 512 * 1024 + 1)) };
            var oversized = await transport.ReadChapterAsync(owner, source);
            Require(oversized.Job is null && !oversized.RetryableReadFailure,
                "Oversized chapter body was accepted or admitted for automatic retry.");
            fixture.ChapterResponse = (_, _) => new(HttpStatusCode.Conflict);
            string originalCredentials = JsonSerializer.Serialize(fixture.Metadata.Inner.Rows);
            Require((await transport.RequestChapterAsync(owner, source, true)).Outcome == AndroidOriginChapterOutcome.Conflict
                && fixture.Owner.Capture() == owner && fixture.Account.Snapshot.IsLinked
                && JsonSerializer.Serialize(fixture.Metadata.Inner.Rows) == originalCredentials,
                "Chapter conflict cleared or rotated account credentials.");
            fixture.ChapterResponse = (_, _) => new(HttpStatusCode.ServiceUnavailable);
            before = fixture.ChapterRequests;
            var unavailableRead = await transport.ReadChapterAsync(owner, source);
            var unavailableCreate = await transport.RequestChapterAsync(owner, source, true);
            var unavailableAccept = await transport.AcceptChapterAsync(owner, source,
                ready.ProviderReceiptDigest!, ready.DraftText, true);
            Require(unavailableRead.Outcome == AndroidOriginChapterOutcome.Unavailable
                && unavailableRead.RetryableReadFailure
                && unavailableCreate.Outcome == AndroidOriginChapterOutcome.Unavailable
                && unavailableAccept.Outcome == AndroidOriginChapterOutcome.Unavailable
                && !unavailableCreate.RetryableReadFailure && !unavailableAccept.RetryableReadFailure
                && unavailableRead.Job is null && unavailableCreate.Job is null && unavailableAccept.Job is null
                && !unavailableRead.UnknownRemoteOutcome && unavailableCreate.UnknownRemoteOutcome
                && unavailableAccept.UnknownRemoteOutcome && fixture.ChapterRequests == before + 3
                && fixture.Owner.Capture() == owner && fixture.Account.Snapshot.IsLinked
                && JsonSerializer.Serialize(fixture.Metadata.Inner.Rows) == originalCredentials,
                "Temporary Hub unavailability revoked credentials, exposed a job, retried, or hid an uncertain write.");
            foreach (var status in new[] { HttpStatusCode.BadGateway, HttpStatusCode.GatewayTimeout,
                HttpStatusCode.InternalServerError, HttpStatusCode.TooManyRequests, HttpStatusCode.Unauthorized,
                HttpStatusCode.Forbidden, HttpStatusCode.Conflict, HttpStatusCode.NotFound, HttpStatusCode.Redirect })
            {
                fixture.ChapterResponse = (path, body) =>
                {
                    Require(path.EndsWith("/read", StringComparison.Ordinal)
                        && body["requestId"]!.GetValue<string>() == id && !body.ContainsKey("authoring"),
                        "Status classification changed the job or resent narrative facts.");
                    return new(status);
                };
                before = fixture.ChapterRequests;
                var response = await transport.ReadChapterAsync(owner, source);
                Require(response.RetryableReadFailure == (status is HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout)
                    && response.Job is null && !response.UnknownRemoteOutcome && fixture.ChapterRequests == before + 1,
                    $"HTTP {status} classification retried, exposed a job or admitted a non-transient read.");
            }
            // Android's typed Java DNS cause is qualified on-device. A message
            // that merely resembles it, or an arbitrary nested I/O exception,
            // must never turn Unknown/TLS/invalid responses into retry grants.
            foreach (var classification in new[] { HttpRequestError.Unknown,
                HttpRequestError.SecureConnectionError, HttpRequestError.InvalidResponse })
            {
                fixture.ChapterResponse = (_, _) => throw new HttpRequestException(classification,
                    "Java.Net.UnknownHostException: synthetic text is not type authority",
                    new IOException("DNS lookup failed; synthetic untyped I/O"));
                before = fixture.ChapterRequests;
                var response = await transport.ReadChapterAsync(owner, source);
                Require(!response.RetryableReadFailure && response.Job is null
                    && !response.UnknownRemoteOutcome && fixture.ChapterRequests == before + 1,
                    "Unknown or unsafe nested errors were accepted by message matching.");
            }
            foreach (var error in new[] { HttpRequestError.NameResolutionError, HttpRequestError.ConnectionError,
                HttpRequestError.ResponseEnded, HttpRequestError.SecureConnectionError,
                HttpRequestError.InvalidResponse, HttpRequestError.Unknown })
            {
                fixture.ChapterResponse = (_, _) => throw new HttpRequestException(error, "Synthetic transport interruption.");
                before = fixture.ChapterRequests;
                var response = await transport.ReadChapterAsync(owner, source);
                bool retryable = error is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError
                    or HttpRequestError.ResponseEnded;
                Require(response.RetryableReadFailure == retryable && response.Job is null
                    && !response.UnknownRemoteOutcome && fixture.ChapterRequests == before + 1,
                    $"Transport failure {error} was retried or misclassified.");
                var createResponse = await transport.RequestChapterAsync(owner, source, true);
                var acceptResponse = await transport.AcceptChapterAsync(owner, source,
                    ready.ProviderReceiptDigest!, ready.DraftText, true);
                Require(!createResponse.RetryableReadFailure && !acceptResponse.RetryableReadFailure
                    && createResponse.UnknownRemoteOutcome && acceptResponse.UnknownRemoteOutcome
                    && fixture.ChapterRequests == before + 3,
                    "A write transport interruption became an automatic retry.");
            }
            fixture.ChapterResponse = (_, _) => throw new TaskCanceledException("Synthetic internal deadline.");
            Require((await transport.ReadChapterAsync(owner, source)).RetryableReadFailure,
                "An internal read deadline could not be observed again.");
            using var cancellation = new CancellationTokenSource();
            fixture.ChapterResponse = (_, _) =>
            {
                cancellation.Cancel();
                throw new OperationCanceledException(cancellation.Token);
            };
            before = fixture.ChapterRequests;
            var canceled = await transport.ReadChapterAsync(owner, source, cancellation.Token);
            Require(!canceled.RetryableReadFailure && canceled.Job is null && fixture.ChapterRequests == before + 1,
                "Caller cancellation was treated as a recoverable deadline.");
            Require(!(await transport.ReadChapterAsync(owner, source, cancellation.Token)).RetryableReadFailure
                && fixture.ChapterRequests == before + 1, "Pre-canceled status read reached the network.");
            Require(fixture.Owner.Capture() == owner && fixture.Account.Snapshot.IsLinked
                && JsonSerializer.Serialize(fixture.Metadata.Inner.Rows) == originalCredentials,
                "Read-failure classification mutated account authority.");
        }
        foreach (bool signing in new[] { true, false })
        foreach (int operation in new[] { 0, 1, 2 })
        {
            using var fixture = new ContinuationAccountFixture();
            await fixture.LinkAsync("subject", "chapter-A");
            var owner = fixture.Owner.Capture();
            IAndroidOriginChapterTransport transport = fixture.Account;
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task Wait() { started.SetResult(); await release.Task; }
            if (signing) fixture.Keys.BeforeRelease = async () => { fixture.Keys.BeforeRelease = null; await Wait(); };
            else fixture.BeforeHttpResponse = Wait;
            fixture.ChapterResponse = (_, _) => operation == 0
                ? throw new HttpRequestException(HttpRequestError.ConnectionError, "Read interrupted after owner changed.")
                : ContinuationJsonResponse(Wire(operation == 2 ? accepted : ready));
            var pending = operation switch
            {
                0 => transport.ReadChapterAsync(owner, source),
                1 => transport.RequestChapterAsync(owner, source, true),
                _ => transport.AcceptChapterAsync(owner, source, ready.ProviderReceiptDigest!, ready.DraftText, true)
            };
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await fixture.LinkAsync("other-subject", "chapter-B").WaitAsync(TimeSpan.FromSeconds(5));
            await fixture.LinkAsync("subject", "chapter-A2").WaitAsync(TimeSpan.FromSeconds(5));
            release.SetResult();
            var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
            Require(result.Outcome == AndroidOriginChapterOutcome.Unauthorized && result.Job is null && !result.RetryableReadFailure
                && fixture.ChapterRequests == (signing ? 0 : 1), "Retired A-to-B-to-A owner accepted a chapter.");
        }
        Console.WriteLine("PASS signed Origin chapter consent/reader acceptance, stable recovery, 15 hostile readbacks, bounds, classified transient reads, cancellation, no write retry and owner ABA");
    }

    private sealed class OffUiChapterContent(string text, Action onDispose)
        : StringContent(text, Encoding.UTF8, "application/json")
    {
        protected override void Dispose(bool disposing)
        {
            if (disposing) onDispose();
            base.Dispose(disposing);
        }
    }
}

// Only the remote job is synthetic here. Page/coordinator/Core/file-store paths
// are real; signed HTTP and owner admission are exercised separately above.
public class OriginSuccessorAccount : StrictPageProxy, IAndroidOriginChapterTransport
{
    private OriginChapterAuthoringJob? _previous, _next;
    public int Reads { get; private set; }
    public int Requests, Acceptances;
    public bool FailAcceptance, CorruptPredecessor;
    public bool LoseAcceptanceResponseAfterCommit;
    public bool LoseRequestResponse;
    public bool DropRequestBeforeCommit;
    public bool ConfirmMissingRegistration;
    public AndroidOriginChapterOutcome? PredecessorReadFailure;
    public AndroidOriginChapterResult? SuccessorReadFailure;
    public Action? AfterPredecessorRead, AfterAcceptance;
    public Action<OriginChapterSource>? BeforeRequest;
    public Func<Task>? BeforeSuccessorRead;
    public Func<Task>? BeforePredecessorRead;
    public Func<OriginChapterAuthoringJob, OriginChapterAuthoringJob>? RewriteReadJob;
    public Func<CancellationToken, Task>? BeforeAcceptance;
    public void ResetCounts() { Requests = Acceptances = 0; }
    public void RemoveSuccessor() => _next = null;
    public void Seed(OriginChapterSource source, Chummer.Presentation.OriginBooks.OriginBookProseDraft draft)
        => _previous = new(draft.JobId, OriginChapterSourceIdentity.Digest(source), source,
            OriginChapterAuthoringStates.ReviewRequired, "first_book_ai", draft.Text, draft.ProviderReceiptDigest);
    protected override object? Invoke(MethodInfo? method, object?[]? args)
        => method?.Name switch
        {
            "get_Snapshot" => new AndroidAccountLinkSnapshot(AndroidAccountLinkStatus.Linked, "Test account"),
            "InitializeAsync" or "RefreshAsync" => Task.CompletedTask,
            _ => base.Invoke(method, args)
        };
    public async Task<AndroidOriginChapterResult> ReadChapterAsync(OwnerContextStamp owner, OriginChapterSource source, CancellationToken ct = default)
    {
        Reads++;
        var job = _previous?.SourceDigest == OriginChapterSourceIdentity.Digest(source) ? _previous : _next;
        if (ReferenceEquals(job, _previous) && job is not null)
        {
            if (BeforePredecessorRead is { } pause) await pause();
            AfterPredecessorRead?.Invoke();
            if (PredecessorReadFailure is { } failure) return new AndroidOriginChapterResult(failure);
            if (CorruptPredecessor) job = job with { DraftText = "Different unselected prose." };
            if (RewriteReadJob is { } rewrite) job = rewrite(job);
        }
        else
        {
            if (BeforeSuccessorRead is { } pause) await pause();
            if (SuccessorReadFailure is { } failure) return failure;
        }
        return job is null ? new AndroidOriginChapterResult(AndroidOriginChapterOutcome.NotFound,
                MissingRegistrationConfirmed: ConfirmMissingRegistration)
            : new AndroidOriginChapterResult(AndroidOriginChapterOutcome.Available, job);
    }
    public async Task<AndroidOriginChapterResult> AcceptChapterAsync(OwnerContextStamp owner, OriginChapterSource source,
        string providerReceiptDigest, string draftText, bool explicitlyConfirmed, CancellationToken ct = default)
    {
        if (!explicitlyConfirmed || _previous?.SourceDigest != OriginChapterSourceIdentity.Digest(source)
            || _previous.DraftText != draftText || _previous.ProviderReceiptDigest != providerReceiptDigest)
            throw new InvalidOperationException($"Wrong recovered acceptance: confirmed={explicitlyConfirmed}, "
                + $"source={_previous?.SourceDigest == OriginChapterSourceIdentity.Digest(source)}, "
                + $"text={_previous?.DraftText == draftText}, receipt={_previous?.ProviderReceiptDigest == providerReceiptDigest}.");
        Acceptances++;
        if (BeforeAcceptance is { } pause) await pause(ct);
        if (FailAcceptance) return new AndroidOriginChapterResult(AndroidOriginChapterOutcome.Unavailable, UnknownRemoteOutcome: true);
        _previous = _previous with { ReaderAcceptedTextDigest = Convert.ToHexStringLower(
            System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(draftText))) };
        AfterAcceptance?.Invoke();
        if (LoseAcceptanceResponseAfterCommit)
            return new AndroidOriginChapterResult(AndroidOriginChapterOutcome.Unavailable, UnknownRemoteOutcome: true);
        return new AndroidOriginChapterResult(AndroidOriginChapterOutcome.Available, _previous);
    }
    public Task<AndroidOriginChapterResult> RequestChapterAsync(OwnerContextStamp owner, OriginChapterSource source,
        bool externalProcessingConsent, CancellationToken ct = default, OriginChapterPredecessor? previous = null)
    {
        Requests++;
        BeforeRequest?.Invoke(source);
        if (!externalProcessingConsent || previous is null || previous.RequestId != _previous?.RequestId
            || previous.TextDigest != _previous.ReaderAcceptedTextDigest)
            return Task.FromResult(new AndroidOriginChapterResult(AndroidOriginChapterOutcome.Conflict));
        if (DropRequestBeforeCommit)
            return Task.FromResult(new AndroidOriginChapterResult(AndroidOriginChapterOutcome.Unavailable, UnknownRemoteOutcome: true));
        _next ??= new(OriginChapterSourceIdentity.RequestId(source), OriginChapterSourceIdentity.Digest(source), source,
            OriginChapterAuthoringStates.AwaitingAuthoring, "first_book_ai", null, null) { Previous = previous };
        if (LoseRequestResponse)
            return Task.FromResult(new AndroidOriginChapterResult(AndroidOriginChapterOutcome.Unavailable, UnknownRemoteOutcome: true));
        return Task.FromResult(new AndroidOriginChapterResult(AndroidOriginChapterOutcome.Available, _next));
    }
}

public class OriginAuthoringPageAccount : StrictPageProxy, IAndroidOriginChapterTransport, IAndroidOriginSceneTransport
{
    public int Requests { get; private set; }
    public int Reads { get; private set; }
    public int Acceptances { get; private set; }
    public bool FailAcceptance { get; set; }
    public bool FailRead { get; set; }
    public bool TransientReadFailure { get; set; }
    public bool Dispatched { get; set; }
    public bool Ready { get; set; }
    public AndroidAccountLinkStatus Status { get; set; } = AndroidAccountLinkStatus.Linked;
    public int LinkStarts { get; private set; }
    private OriginChapterAuthoringJob? _job;
    public int SceneRequests { get; private set; }
    public int SceneReads { get; private set; }
    public int SceneDecisions { get; private set; }
    public int AutomaticSceneRequests { get; private set; }
    public Func<Task>? BeforeAutomaticSceneReturn { get; set; }
    public bool FailSceneDecision { get; set; }
    public bool FailSceneRead { get; set; }
    public AndroidOriginSceneResult? SceneReadOverride { get; set; }
    public byte[] SceneBytes { get; set; } = [];
    private string? _sceneState;
    private string _sceneAlt = "";
    private string? _insertionPolicy;

    public void ResetSyntheticScenes()
    {
        SceneRequests = SceneReads = SceneDecisions = AutomaticSceneRequests = 0;
        _sceneState = _insertionPolicy = null; _sceneAlt = "";
        BeforeAutomaticSceneReturn = null;
    }

    private void RequireChapterSource(OriginChapterSource source)
    {
        if (_job?.SourceDigest != OriginChapterSourceIdentity.Digest(source))
            throw new InvalidOperationException("The scene lost the accepted chapter's exact story source.");
    }

    public Task<AndroidOriginSceneResult> ReadSceneAsync(OwnerContextStamp owner, OriginChapterSource source,
        string acceptedText, CancellationToken ct = default)
    {
        RequireChapterSource(source);
        SceneReads++;
        if (SceneReadOverride is { } result) return Task.FromResult(result);
        if (FailSceneRead) return Task.FromResult(new AndroidOriginSceneResult(AndroidOriginSceneOutcome.Unavailable));
        if (_sceneState is null) return Task.FromResult(new AndroidOriginSceneResult(AndroidOriginSceneOutcome.NotFound));
        var image = _sceneState is "review" or "persisted" ? new AndroidOriginSceneImage(_sceneAlt,
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(SceneBytes)), "onemin", new string('e', 64), SceneBytes.ToArray(), _insertionPolicy) : null;
        return Task.FromResult(new AndroidOriginSceneResult(AndroidOriginSceneOutcome.Available, _sceneState, image));
    }

    public Task<AndroidOriginSceneResult> RequestSceneAsync(OwnerContextStamp owner, OriginChapterSource source,
        string acceptedText, string sceneExcerpt, string altText, bool externalProcessingConsent, CancellationToken ct = default)
    {
        RequireChapterSource(source);
        if (!externalProcessingConsent || !acceptedText.Contains(sceneExcerpt, StringComparison.Ordinal)
            || _job?.ReaderAcceptedTextDigest != Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(acceptedText))))
            throw new InvalidOperationException("No scene or acknowledged prose consent.");
        SceneRequests++; _sceneState ??= "review"; _sceneAlt = altText;
        return Task.FromResult(new AndroidOriginSceneResult(AndroidOriginSceneOutcome.Available, _sceneState));
    }

    public async Task<AndroidOriginSceneResult> RequestAutomaticSceneAsync(OwnerContextStamp owner, OriginChapterSource source,
        string acceptedText, bool externalProcessingConsent, CancellationToken ct = default)
    {
        RequireChapterSource(source);
        if (!externalProcessingConsent || _job?.ReaderAcceptedTextDigest != Convert.ToHexStringLower(
            System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(acceptedText))))
            throw new InvalidOperationException("Missing illustrated-book consent or exact accepted prose.");
        AutomaticSceneRequests++;
        if (BeforeAutomaticSceneReturn is { } pause) await pause();
        _sceneState = "persisted"; _sceneAlt = "The same growing character";
        _insertionPolicy = "automatic-private-book/v1";
        return new(AndroidOriginSceneOutcome.Available, _sceneState);
    }

    public Task<AndroidOriginSceneResult> DecideSceneAsync(OwnerContextStamp owner, OriginChapterSource source,
        string acceptedText, string expectedImageHash, bool approve, bool explicitlyConfirmed, CancellationToken ct = default)
    {
        RequireChapterSource(source);
        if (!explicitlyConfirmed || expectedImageHash != Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(SceneBytes)))
            throw new InvalidOperationException("No exact scene confirmation.");
        SceneDecisions++;
        if (FailSceneDecision) return Task.FromResult(new AndroidOriginSceneResult(AndroidOriginSceneOutcome.Unavailable, UnknownRemoteOutcome: true));
        _sceneState = approve ? "persisted" : "rejected";
        return Task.FromResult(new AndroidOriginSceneResult(AndroidOriginSceneOutcome.Available, _sceneState));
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method?.Name == "get_Snapshot") return new AndroidAccountLinkSnapshot(Status, "Test account");
        if (method?.Name == "BeginLinkAsync") { LinkStarts++; return Task.CompletedTask; }
        if (method?.Name is "InitializeAsync" or "RefreshAsync") return Task.CompletedTask;
        return base.Invoke(method, args);
    }

    public Task<AndroidOriginChapterResult> RequestChapterAsync(OwnerContextStamp owner, OriginChapterSource source,
        bool externalProcessingConsent, CancellationToken ct = default, OriginChapterPredecessor? previous = null)
    {
        if (!externalProcessingConsent) throw new InvalidOperationException("No consent.");
        Requests++;
        _job ??= new(OriginChapterSourceIdentity.RequestId(source), OriginChapterSourceIdentity.Digest(source), source,
            OriginChapterAuthoringStates.AwaitingAuthoring, "first_book_ai", null, null) { Previous = previous };
        return Task.FromResult(new AndroidOriginChapterResult(AndroidOriginChapterOutcome.Available, _job));
    }

    public Task<AndroidOriginChapterResult> ReadChapterAsync(OwnerContextStamp owner, OriginChapterSource source,
        CancellationToken ct = default)
    {
        Reads++;
        if (TransientReadFailure) return Task.FromResult(new AndroidOriginChapterResult(
            AndroidOriginChapterOutcome.Unavailable, RetryableReadFailure: true));
        if (FailRead) return Task.FromResult(new AndroidOriginChapterResult(AndroidOriginChapterOutcome.Unavailable));
        if (_job is null) return Task.FromResult(new AndroidOriginChapterResult(AndroidOriginChapterOutcome.NotFound));
        if (Dispatched) _job = _job with { State = OriginChapterAuthoringStates.ReconciliationRequired };
        if (Ready) _job = _job with { State = OriginChapterAuthoringStates.ReviewRequired,
            DraftText = "Synthetic transport chapter for explicit review.", ProviderReceiptDigest = new string('d', 64) };
        return Task.FromResult(new AndroidOriginChapterResult(AndroidOriginChapterOutcome.Available, _job));
    }

    public Task<AndroidOriginChapterResult> AcceptChapterAsync(OwnerContextStamp owner, OriginChapterSource source,
        string providerReceiptDigest, string draftText, bool explicitlyConfirmed, CancellationToken ct = default)
    {
        // The local-reading part of the page test predates any remote job.
        // Match transport's confirmed-absence result, not an exception/dialog.
        if (explicitlyConfirmed && _job is null)
            return Task.FromResult(new AndroidOriginChapterResult(AndroidOriginChapterOutcome.NotFound));
        if (!explicitlyConfirmed || _job?.SourceDigest != OriginChapterSourceIdentity.Digest(source)
            || _job.DraftText != draftText || _job.ProviderReceiptDigest != providerReceiptDigest)
            throw new InvalidOperationException("Wrong reader acceptance.");
        Acceptances++;
        if (FailAcceptance) return Task.FromResult(new AndroidOriginChapterResult(
            AndroidOriginChapterOutcome.Unavailable, UnknownRemoteOutcome: true));
        _job = _job with { ReaderAcceptedTextDigest = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(draftText))).ToLowerInvariant() };
        return Task.FromResult(new AndroidOriginChapterResult(AndroidOriginChapterOutcome.Available, _job));
    }
}
