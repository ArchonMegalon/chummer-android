using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Run.Contracts.Completion;

// AUTHORED, UNRUN. Uses the real account signer and real synchronous adapter;
// only the terminal wire response is synthetic. No real network or provider.
internal static partial class AfterRunAuthorityHarness
{
    private static async Task Native564PrecommitCasesAsync()
    {
        await Native564FreshLeaseAsync();
        await Native564CredentialAbaAsync();
        await Native564OwnerDuringResponseAsync();
        await Native564InvalidResponsesAsync();
        await Native564DeadlineAsync();
        await Native564ExhaustionAsync();
    }

    private static async Task Native564FreshLeaseAsync()
    {
        using var f = new ContinuationAccountFixture();
        await f.LinkAsync("subject", "native564");
        var owner = f.Owner.Capture();
        bool denied = false;
        var handler = new Native564Handler(f, (request, _) => Native564Json(denied
            ? Native551Response(request) with { State = CompletionNativeCampaignState.Denied,
                Failure = CompletionNativeCampaignFailure.Denied, AuthorityTransitionDigest = null }
            : Native551Response(request)));
        using var transport = new AndroidNativeCampaignHttpTransport(handler);
        using var capability = await f.Account.AdmitNativeCampaignOperationAsync(owner,
            CompletionOpen(f).Open!.Selection, Native551Identity(owner), static () => true, transport: transport, admittedPhase: CharacterCreationCampaignPhase.Apply);
        Require(capability is not null && handler.Calls == 0, "Admission performed an observation or failed signing.");
        // Any reentrant request during Observe fails immediately, rather than hanging this test.
        f.Metadata.BeforeRead = _ => throw new InvalidOperationException("Credentials reacquired under lease.");
        f.Keys.BeforeRelease = () => throw new InvalidOperationException("Signing attempted under lease.");
        await Task.Run(() =>
        {
            Require(f.Owner.TryAcquire(owner, out var lease), "Original native owner lease unavailable.");
            using (lease)
            {
                var recursive = f.Account.AdmitNativeCampaignOperationAsync(owner,
                    CompletionOpen(f).Open!.Selection, Native551Identity(owner), static () => true);
                Require(recursive.IsCompletedSuccessfully && recursive.Result is null,
                    "Admission scheduled credential work under the held owner lease.");
                var context = CharacterCreationCampaignExecutionContext.Capture(capability!, CharacterCreationCampaignPhase.Apply);
                Require(context.Revalidate(context.Binding).Failure == CharacterCreationCampaignFailure.None && handler.Calls == 2,
                    "Two Core observations did not each execute a fresh HTTP request.");
                denied = true; // same transition during a final precommit observation must refuse
                Require(context.Revalidate(context.Binding).State == CharacterCreationCampaignState.Denied && handler.Calls == 3,
                    "Fresh revocation was hidden by an earlier positive response.");
            }
        });
        Require(handler.Ids.Count == 3 && handler.PacketIds.Count == 3 && handler.AsyncCalls == 0,
            "Observations reused request identities or used an asynchronous transport.");
    }

    private static async Task Native564CredentialAbaAsync()
    {
        using var f = new ContinuationAccountFixture();
        await f.LinkAsync("subject", "native564-aba-a");
        var owner = f.Owner.Capture();
        var handler = new Native564Handler(f, (request, _) => Native564Json(Native551Response(request)));
        using var transport = new AndroidNativeCampaignHttpTransport(handler);
        using var capability = await f.Account.AdmitNativeCampaignOperationAsync(owner,
            CompletionOpen(f).Open!.Selection, Native551Identity(owner), static () => true, transport: transport, admittedPhase: CharacterCreationCampaignPhase.Review);
        Require(capability is not null, "ABA fixture admission failed.");
        await f.LinkAsync("other", "native564-aba-b");
        await f.LinkAsync("subject", "native564-aba-a2");
        var denied = capability!.Observe(CharacterCreationCampaignPhase.Review, default);
        Require(denied.Failure != CharacterCreationCampaignFailure.None && handler.Calls == 0,
            "Owner/credential ABA reused the old operation signing capability.");
        Require(await f.Account.AdmitNativeCampaignOperationAsync(owner,
            CompletionOpen(f).Open!.Selection, Native551Identity(owner), static () => true) is null,
            "An old issuer/revision was replaced with the current stamp.");
    }

    private static async Task Native564OwnerDuringResponseAsync()
    {
        using var f = new ContinuationAccountFixture();
        await f.LinkAsync("subject", "native564-response-a");
        var owner = f.Owner.Capture();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var handler = new Native564Handler(f, (request, token) =>
        {
            started.TrySetResult();
            release.Wait(token);
            return Native564Json(Native551Response(request));
        });
        using var transport = new AndroidNativeCampaignHttpTransport(handler);
        using var capability = await f.Account.AdmitNativeCampaignOperationAsync(owner,
            CompletionOpen(f).Open!.Selection, Native551Identity(owner), static () => true, transport: transport);
        Require(capability is not null, "Response-race fixture admission failed.");
        var pending = Task.Run(() => capability!.Observe(CharacterCreationCampaignPhase.Preparation, default));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            await f.LinkAsync("other", "native564-response-b").WaitAsync(TimeSpan.FromSeconds(5));
            await f.LinkAsync("subject", "native564-response-a2").WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { release.Set(); }
        Require((await pending).Failure != CharacterCreationCampaignFailure.None && handler.Calls == 1,
            "A valid response survived owner/credential ABA during delivery.");
    }

    private static async Task Native564InvalidResponsesAsync()
    {
        foreach (string fault in new[] { "cached", "digest", "denied", "redirect", "oversize", "malformed", "http", "after-owner" })
        {
            using var f = new ContinuationAccountFixture();
            await f.LinkAsync("subject", "native564-" + fault);
            var owner = f.Owner.Capture();
            CompletionNativeCampaignResponse? old = null;
            bool current = true;
            var handler = new Native564Handler(f, (request, _) =>
            {
                var response = Native551Response(request);
                if (fault == "cached") { if (old is null) old = response; else response = old; }
                if (fault == "digest") response = response with { RequestDigest = new string('a', 64) };
                if (fault == "denied") response = response with { State = CompletionNativeCampaignState.Denied,
                    Failure = CompletionNativeCampaignFailure.Denied, AuthorityTransitionDigest = null };
                if (fault == "after-owner") current = false;
                var result = fault == "oversize" ? CompletionRaw(new string('x', 4097))
                    : fault == "malformed" ? CompletionRaw("{}") : Native564Json(response);
                if (fault == "redirect") { result.StatusCode = HttpStatusCode.TemporaryRedirect; result.Headers.Location = new("https://example.invalid/"); }
                if (fault == "http") result.StatusCode = HttpStatusCode.Unauthorized;
                return result;
            });
            using var transport = new AndroidNativeCampaignHttpTransport(handler);
            using var capability = await f.Account.AdmitNativeCampaignOperationAsync(owner,
                CompletionOpen(f).Open!.Selection, Native551Identity(owner), () => current, transport: transport, admittedPhase: CharacterCreationCampaignPhase.Review);
            Require(capability is not null, "Response fixture admission failed.");
            var result = capability!.Observe(CharacterCreationCampaignPhase.Review, default);
            if (fault == "cached")
            {
                Require(result.Failure == CharacterCreationCampaignFailure.None, "First synthetic observation failed.");
                result = capability.Observe(CharacterCreationCampaignPhase.Review, default);
            }
            Require(result.Failure != CharacterCreationCampaignFailure.None && handler.Calls == (fault == "cached" ? 2 : 1),
                "Invalid/redirect/stale response admitted or retried: " + fault);
        }
    }

    private static async Task Native564DeadlineAsync()
    {
        using var f = new ContinuationAccountFixture();
        await f.LinkAsync("subject", "native564-deadline");
        var owner = f.Owner.Capture();
        var handler = new Native564Handler(f, (_, token) =>
        {
            Require(token.CanBeCanceled && token.WaitHandle.WaitOne(TimeSpan.FromSeconds(18)),
                "Synchronous transport did not receive the intrinsic bounded deadline.");
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException();
        });
        using var transport = new AndroidNativeCampaignHttpTransport(handler);
        using var capability = await f.Account.AdmitNativeCampaignOperationAsync(owner,
            CompletionOpen(f).Open!.Selection, Native551Identity(owner), static () => true, transport: transport, admittedPhase: CharacterCreationCampaignPhase.Apply);
        Require(capability is not null, "Deadline fixture admission failed.");
        var result = await Task.Run(() => capability!.Observe(CharacterCreationCampaignPhase.Apply, default));
        Require(result.State == CharacterCreationCampaignState.Unavailable && handler.Calls == 1,
            "Deadline admitted authority or resent the request.");
    }

    private static async Task Native564ExhaustionAsync()
    {
        using var f = new ContinuationAccountFixture();
        await f.LinkAsync("subject", "native564-budget");
        var owner = f.Owner.Capture();
        var handler = new Native564Handler(f, (request, _) => Native564Json(Native551Response(request)));
        using var transport = new AndroidNativeCampaignHttpTransport(handler);
        using var capability = await f.Account.AdmitNativeCampaignOperationAsync(owner,
            CompletionOpen(f).Open!.Selection, Native551Identity(owner), static () => true, transport: transport, admittedPhase: CharacterCreationCampaignPhase.Review);
        Require(capability is not null, "Budget fixture admission failed.");
        for (int i = 0; i < AndroidAccountLinkService.NativeCampaignOperation.ObservationsPerPhase; i++)
            Require(capability!.Observe(CharacterCreationCampaignPhase.Review, default).Failure == CharacterCreationCampaignFailure.None,
                "Unused single-use observation was rejected.");
        Require(capability!.Observe(CharacterCreationCampaignPhase.Review, default).Failure != CharacterCreationCampaignFailure.None
            && handler.Calls == AndroidAccountLinkService.NativeCampaignOperation.ObservationsPerPhase,
            "Exhaustion replenished credentials, resent a request or reused a response.");
        capability.Dispose();
        Require(capability.Observe(CharacterCreationCampaignPhase.Apply, default).Failure != CharacterCreationCampaignFailure.None,
            "Disposed capability admitted another phase.");
    }

    private static HttpResponseMessage Native564Json(CompletionNativeCampaignResponse response)
        => CompletionRaw(JsonSerializer.Serialize(response, CompletionNativeCampaignProtocol.CreateJsonOptions()));

    private sealed class Native564Handler(ContinuationAccountFixture fixture,
        Func<CompletionNativeCampaignRequest, CancellationToken, HttpResponseMessage> respond) : HttpMessageHandler
    {
        internal int Calls, AsyncCalls;
        internal HashSet<string> Ids = [], PacketIds = [];
        protected override HttpResponseMessage Send(HttpRequestMessage message, CancellationToken ct)
        {
            Calls++;
            using var bytes = new MemoryStream();
            message.Content!.CopyTo(bytes, null, ct);
            var body = bytes.ToArray();
            var request = JsonSerializer.Deserialize<CompletionNativeCampaignRequest>(body,
                CompletionNativeCampaignProtocol.CreateJsonOptions())!;
            string Header(string name) => message.Headers.GetValues(name).Single();
            Require(Ids.Add(request.RequestId) && PacketIds.Add(Header(AndroidAccountLinkRequestAuthority.PacketKeyHeader)),
                "An observation repeated an HTTP/proof identity.");
            Require(message.RequestUri == new Uri("https://chummer.run" + (request.Schema == CompletionNativeCampaignProtocol.PurchaseSchema
                    ? CompletionNativeCampaignProtocol.PurchasePath : CompletionNativeCampaignProtocol.Path))
                && message.Version == HttpVersion.Version11 && message.VersionPolicy == HttpVersionPolicy.RequestVersionExact
                && message.Headers.Authorization?.Parameter == "continuation-test-token", "Signed origin/version/credential mismatch.");
            var canonical = AndroidAccountLinkRequestAuthority.CreateCanonicalPayload(message.Method,
                message.RequestUri!.AbsolutePath, Header(AndroidAccountLinkRequestAuthority.InstallationHeader),
                Header(AndroidAccountLinkRequestAuthority.GrantHeader), long.Parse(Header(AndroidAccountLinkRequestAuthority.IssuedHeader)),
                Header(AndroidAccountLinkRequestAuthority.PacketKeyHeader), body);
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(fixture.Keys.PublicKey!), out _);
            Require(rsa.VerifyData(canonical, Convert.FromBase64String(Header(AndroidAccountLinkRequestAuthority.SignatureHeader)),
                HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1), "Prepared packet did not preserve real account signing.");
            return respond(request, ct);
        }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken ct)
        {
            AsyncCalls++;
            throw new InvalidOperationException("The native proof-only adapter used SendAsync.");
        }
    }
}
