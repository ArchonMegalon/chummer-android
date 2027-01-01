using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Platform;

internal static class Program
{
    private const string AccessToken = "hostile-secret-token-that-must-never-be-logged";
    private const string RotatedAccessToken = "rotated-secret-token-that-must-never-be-logged";
    private const string StoredAccessTokenKey = "chummer.account.installation-grant.v1";
    private const string StoredGrantExpiryKey = "chummer.account.installation-grant-expiry.v1";
    private const string RefreshAttemptKey = "chummer.account.installation-grant-refresh-attempt.v1";
    private const string StagedGrantCommitKey = "chummer.account.staged-grant-commit.v1";
    private const string PendingPollOperationKey = "chummer.account.pending-poll-operation.v1";
    private const string PendingStateKey = "chummer.account.pending-state.v1";
    private const string PendingStartedKey = "chummer.account.pending-started.v1";
    private const string PendingInstallationIdKey = "chummer.account.pending-installation-id.v2";
    private const string InstallationIdKey = AndroidAccountLinkKeyAuthority.InstallationIdStorageKey;
    private const string OwnerBindingKey = "chummer.account.grant-owner.v1";

    private static async Task Main()
    {
        await AuthenticatedRequestPreparationPreservesRecoveryAsync();
        await ResponseDeadlineCannotRestartAfterHeadersAsync();
        await ResponseBodyUsesOnlyRemainingRequestBudgetAsync();
        await ResponseDeadlinesAreIndependentAndCallerCancellationWinsAsync();
        await OriginSceneAdmissionHasItsOwnSingleBoundedBudgetAsync();
        AccountOwnerKeyPreservesOpaqueSubjectIdentity();
        await LegacyOwnerHydratesFromExactStatusAsync();
        await RequestDeadlinesPreserveLinkedAccountAsync();
        await RequestDeadlineRetainsRedactedInterruptionTypeAsync();
        await CallerCancellationRemainsCancellationAsync();
        await AccountInitializationCancellationSettlesAsync();
        await CancelingQueuedInitializationCannotSettleActiveCheckAsync();
        await NativeIoFailuresPreserveLinkedAccountAsync();
        await NativeIoFailuresAreRedactedAndDoNotGrantRetriesAsync();
        await NativeIoCallerCancellationRemainsCancellationAsync();
        await NativeDeadlineCancellationIsDistinguishedFromCallerAndTlsAsync();
        await GrantStatusCannotInventOrReplaceOwnerAsync();
        await LegacyOwnerCommitIsRestartableAndFencedAsync();
        await InFlightStatusCannotResurrectRevokedOwnerAsync();
        await BearerTokenIsRequestBoundAndRedacted();
        await PacketProofBindsExactBodyAndCaseSensitivePath();
        await BootstrapProofAndPollBodyMatchV2Contract();
        ResponseGrantHeadersAreSingleBoundedAndRedacted();
        await ResponseGrantAuthorityIsRedactedAndOneShot();
        await TransportPathRejectsMalformedAndMultipleResponseAuthoritiesOnce();
        await ConcurrentResponseAuthorityReadsHaveOneWinner();
        await BearerTokenCannotBeSerializedIntoRequestBody();
        ServiceRequestDtosCannotCarryAccessToken();
        BearerAuthorityRejectsHeaderInjectionWithoutEchoingCredential();
        await ResponseHeadersReadAvoidsImplicitBuffering();
        await OversizedChunkedResponseIsRejected();
        await MissingAndOversizedContentLengthAreHandledSafely();
        await ResponseBodyReadRetainsABoundedTimeout();
        await CrossOriginRedirectCannotReceiveBearerToken();
        await MalformedRedirectLocationStillDisposesResponse();
        await SameOriginRedirectAndUnsafePathsFailClosed();
        await MalformedCollectionsFailClosedWithoutEchoingResponseData();
        await BrowserLaunchAndFirstPollShareOperationAcrossRestartAsync();
        await ReopeningPendingLinkReusesBrowserOperationAsync();
        await ObsoleteCallbackCannotReplaceCurrentPendingLinkAsync();
        await BrowserOpenFailureRetainsRecoverableOperationAsync();
        await CallerCancellationCannotInterruptCredentialCommitAsync();
        await StagedRecoveryQueueCanCancelBeforeCommitAsync();
        await FailedRecoveryProbeStillInvalidatesOwnerAsync();
        await CallerCancellationCannotInterruptStagedRecoveryAsync();
        await StagedCredentialCommitRecoversAfterEveryWriteAsync();
        await CredentialCommitCleanupFailureRemainsRestartableAsync();
        await StaleLinkedRejectionCannotClearConcurrentRefreshAsync();
        await RefreshOperationPublicationClosesPreVisibilityRaceAsync();
        await InvalidStagedCredentialIsQuarantinedWithoutDeletingNewerGrantAsync();
        await InvalidStagedInstallationCannotReachKeyAuthorityAsync();
        await LostBootstrapResponseSurvivesProcessRestartAsync();
        await AlreadyRedeemedBootstrapConflictRetainsFreshCredentialsAsync();
        await SuccessfulUnlinkCannotLeaveAStaleLinkedSnapshotAsync();
        await SuccessfulErasureCannotLeaveAStaleLinkedSnapshotAsync();
        await ErasureChecksOriginalContextAtQueueAndCredentialBoundariesAsync();
        await ErasureOwnerCorrelationRequiresExactFreshGrantAsync();
        await LostRefreshResponseSurvivesProcessRestartAsync();
        await MismatchedOperationResponsesRetainRecoveryStateAsync();
        await UnsupportedBootstrapGrantTransportCannotCommitAsync();
        await UnsupportedRefreshGrantTransportCannotRotateAsync();
        await VerifiedGrantOwnerIsPersistedAndRefreshCannotReassignItAsync();
        await MalformedResponseOwnersCannotCommitAsync();
        await StoredOwnerBindingsFailClosedAcrossRestartAsync();
        await LegacyStagedGrantCannotInheritAnOwnerAsync();
        await BoundOwnerErasureAndUnlinkCleanupAsync();
        Console.WriteLine("Account-link HTTP hardening tests passed (including native I/O regressions).");
    }

    private static async Task AuthenticatedRequestPreparationPreservesRecoveryAsync()
    {
        LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(30));
        var handler = new RecordingHandler(_ => ExactGrantStatus(fixture));
        using var transport = CreateTransport(handler);
        var service = CreateService(transport, fixture);
        await service.InitializeForAuthenticatedRequestAsync(CancellationToken.None);
        Require(service.Snapshot.IsLinked && handler.Requests.Count == 1); // Cold startup still checks Hub.
        var original = service.OwnerAuthority.Capture();
        await service.InitializeForAuthenticatedRequestAsync(CancellationToken.None);
        Require(handler.Requests.Count == 1 && ReferenceEquals(original, service.OwnerAuthority.Capture()));
        using (var canceled = new CancellationTokenSource())
        {
            canceled.Cancel();
            await RequireThrowsAsync<OperationCanceledException>(() =>
                service.InitializeForAuthenticatedRequestAsync(canceled.Token));
            Require(handler.Requests.Count == 1 && service.Snapshot.IsLinked);
        }
        await service.InitializeAsync(); // The ordinary account check remains a real remote check.
        Require(handler.Requests.Count == 2);
        await fixture.Metadata.RemoveAsync(OwnerBindingKey);
        await service.InitializeForAuthenticatedRequestAsync(CancellationToken.None);
        Require(handler.Requests.Count == 3 && service.OwnerAuthority.Capture()?.SubjectId == "subject-owner-A");
        fixture.Metadata.SetRaw(OwnerBindingKey, "invalid");
        await service.InitializeForAuthenticatedRequestAsync(CancellationToken.None);
        Require(service.Snapshot.Status == AndroidAccountLinkStatus.Error
            && service.OwnerAuthority.Capture() is null && handler.Requests.Count == 3);

        LinkFixture expiring = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(1));
        var refresh = new RecordingHandler(request => request.RequestUri!.AbsolutePath.EndsWith("/status", StringComparison.Ordinal)
            ? ExactGrantStatus(expiring) : RefreshGrantResponse(expiring.Identity, RequestOperationId(request)));
        using var refreshTransport = CreateTransport(refresh);
        await CreateService(refreshTransport, expiring).InitializeForAuthenticatedRequestAsync(CancellationToken.None);
        Require(refresh.Requests.Count == 2);
        await RequireCommittedGrantAsync(expiring, "grant-after-refresh");

        LinkFixture expired = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddMinutes(-1));
        var forbidden = new RecordingHandler(_ => throw new InvalidOperationException("Unexpected recovery network request."));
        using var noNetwork = CreateTransport(forbidden);
        var expiredService = CreateService(noNetwork, expired);
        await expiredService.InitializeForAuthenticatedRequestAsync(CancellationToken.None);
        Require(!expiredService.Snapshot.IsLinked && !expired.Metadata.Contains(StoredAccessTokenKey));

        foreach (bool rotated in new[] { false, true })
        {
            LinkFixture staged = rotated ? await CreateInterruptedRefreshStageAsync() : await CreateInterruptedBootstrapStageAsync();
            await CreateService(noNetwork, staged).InitializeForAuthenticatedRequestAsync(CancellationToken.None);
            await RequireCommittedGrantAsync(staged, rotated ? "grant-after-refresh" : "grant-after-response-loss");
            Require(!staged.Metadata.Contains(StagedGrantCommitKey));
        }
        Require(forbidden.Requests.Count == 0);
        Console.WriteLine("PASS authenticated-request preparation preserves cold/legacy validation, cancellation, expiry, refresh and staged recovery");
    }

    private static async Task ResponseDeadlineCannotRestartAfterHeadersAsync()
    {
        var terminal = new RecordingHandler(_ => JsonResponse("{\"items\":[]}"));
        using var transport = CreateTransport(terminal, TimeSpan.FromMilliseconds(50));
        using var response = await transport.PostJsonAsync(
            "/api/v2/android/linked/groups", new InstallationRequest("android-install"),
            CreateAuthority(), CancellationToken.None);
        // Even an already buffered body must not renew an expired request.
        await Task.Delay(100);
        var error = await RequireThrowsAsync<AndroidAccountLinkHttpTransport.InterruptedException>(() =>
            transport.ReadJsonAsync<CollectionEnvelope>(response, CancellationToken.None));
        Require(error.InnerException is null && terminal.Requests.Count == 1
            && !error.ToString().Contains(AccessToken, StringComparison.Ordinal));
        Console.WriteLine("PASS expired header-to-body deadline cannot be renewed by buffered JSON");
    }

    private static async Task ResponseBodyUsesOnlyRemainingRequestBudgetAsync()
    {
        // Most of the real request budget is spent receiving headers. The
        // observation window distinguishes its remainder from a second budget.
        var terminal = new RecordingHandler(async (_, token) =>
        {
            await Task.Delay(1200, token);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new NeverCompletingReadStream())
            };
        });
        using var transport = CreateTransport(terminal, TimeSpan.FromMilliseconds(1500));
        using var cancellation = new CancellationTokenSource();
        using var response = await transport.PostJsonAsync(
            "/api/v2/android/linked/groups", new InstallationRequest("android-install"),
            CreateAuthority(), cancellation.Token);
        Task<CollectionEnvelope> read = transport.ReadJsonAsync<CollectionEnvelope>(response, cancellation.Token);
        try
        {
            await RequireThrowsAsync<AndroidAccountLinkHttpTransport.InterruptedException>(() =>
                read.WaitAsync(TimeSpan.FromMilliseconds(900)));
            Require(terminal.Requests.Count == 1);
        }
        finally
        {
            cancellation.Cancel();
            try { await read; } catch (Exception error) when (error is HttpRequestException or OperationCanceledException) { }
        }
        Console.WriteLine("PASS stalled body receives only the remaining headers-plus-body budget");
    }

    private static async Task ResponseDeadlinesAreIndependentAndCallerCancellationWinsAsync()
    {
        var terminal = new RecordingHandler(_ => JsonResponse("{\"items\":[]}"));
        using var transport = CreateTransport(terminal, TimeSpan.FromMilliseconds(100));
        using var old = await transport.PostJsonAsync(
            "/api/v2/android/linked/groups", new InstallationRequest("android-install"),
            CreateAuthority(), CancellationToken.None);
        await Task.Delay(150);
        using var fresh = await transport.PostJsonAsync(
            "/api/v2/android/linked/groups", new InstallationRequest("android-install"),
            CreateAuthority(), CancellationToken.None);
        Require((await transport.ReadJsonAsync<CollectionEnvelope>(fresh, CancellationToken.None)).Items.Count == 0);
        await RequireThrowsAsync<AndroidAccountLinkHttpTransport.InterruptedException>(() =>
            transport.ReadJsonAsync<CollectionEnvelope>(old, CancellationToken.None));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var error = await RequireThrowsAsync<OperationCanceledException>(() =>
            transport.ReadJsonAsync<CollectionEnvelope>(old, canceled.Token));
        Require(error.CancellationToken == canceled.Token && terminal.Requests.Count == 2);

        using var infinite = CreateTransport(new RecordingHandler(_ => JsonResponse("{\"items\":[]}")),
            Timeout.InfiniteTimeSpan);
        using var unlimited = await infinite.PostJsonAsync(
            "/api/v2/android/linked/groups", new InstallationRequest("android-install"),
            CreateAuthority(), CancellationToken.None);
        Require((await infinite.ReadJsonAsync<CollectionEnvelope>(unlimited, CancellationToken.None)).Items.Count == 0);
        Console.WriteLine("PASS response deadlines stay independent; caller cancellation and infinite budget are preserved");
    }

    private static async Task OriginSceneAdmissionHasItsOwnSingleBoundedBudgetAsync()
    {
        const string scene = "/api/v2/android/linked/origin/scenes/request";
        var delayed = new RecordingHandler(async (_, token) =>
        {
            await Task.Delay(300, token);
            return JsonResponse("{\"items\":[]}");
        });
        using (var defaults = CreateTransport(delayed))
        {
            Require(defaults.ResolveRequestTimeout(scene) == TimeSpan.FromMinutes(3));
            Require(defaults.ResolveRequestTimeout("/api/v2/android/linked/origin/scenes/read") == TimeSpan.FromMinutes(1));
            foreach (string path in new[] { "/api/v2/android/linked/origin/scenes/read/",
                "/api/v2/android/linked/origin/scenes/decide", "/api/v2/android/linked/origin/chapters/read",
                "/api/v2/install-linking/grants/status", scene + "/", scene.ToUpperInvariant() })
                Require(defaults.ResolveRequestTimeout(path) == TimeSpan.FromSeconds(20));
        }
        // Scaled budgets exercise the real header/body path without waiting
        // three minutes. No deadline is changed for ordinary account requests.
        var terminal = new RecordingHandler(async (_, token) =>
        {
            await Task.Delay(300, token);
            return JsonResponse("{\"items\":[]}");
        });
        using (var transport = new AndroidAccountLinkHttpTransport(terminal,
            TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(1500)))
        {
            using var response = await transport.PostJsonAsync(scene, new { }, CreateAuthority(), CancellationToken.None);
            Require((await transport.ReadJsonAsync<CollectionEnvelope>(response, CancellationToken.None)).Items.Count == 0);
            await RequireThrowsAsync<AndroidAccountLinkHttpTransport.InterruptedException>(() =>
                transport.PostJsonAsync("/api/v2/android/linked/groups", new { }, CreateAuthority(), CancellationToken.None));
            Require(terminal.Requests.Count == 2); // One attempt per call, no automatic replay.
            await Task.Delay(1600);
            await RequireThrowsAsync<AndroidAccountLinkHttpTransport.InterruptedException>(() =>
                transport.ReadJsonAsync<CollectionEnvelope>(response, CancellationToken.None));
        }
        var stalledBody = new RecordingHandler(async (_, token) =>
        {
            await Task.Delay(1200, token);
            return new(HttpStatusCode.OK) { Content = new StreamContent(new NeverCompletingReadStream()) };
        });
        using (var transport = new AndroidAccountLinkHttpTransport(stalledBody,
            TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(1500)))
        using (var caller = new CancellationTokenSource())
        using (var response = await transport.PostJsonAsync(scene, new { }, CreateAuthority(), caller.Token))
        {
            Task<CollectionEnvelope> read = transport.ReadJsonAsync<CollectionEnvelope>(response, caller.Token);
            try
            {
                await RequireThrowsAsync<AndroidAccountLinkHttpTransport.InterruptedException>(() =>
                    read.WaitAsync(TimeSpan.FromMilliseconds(900)));
                Require(stalledBody.Requests.Count == 1);
            }
            finally
            {
                caller.Cancel();
                try { await read; } catch (Exception error) when (error is HttpRequestException or OperationCanceledException) { }
            }
        }
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stalled = new RecordingHandler(async (_, token) =>
        {
            entered.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return JsonResponse("{}");
        });
        using (var transport = CreateTransport(stalled))
        using (var caller = new CancellationTokenSource())
        {
            Task<HttpResponseMessage> pending = transport.PostJsonAsync(scene, new { }, CreateAuthority(), caller.Token);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            caller.Cancel();
            await RequireThrowsAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(2)));
            Require(stalled.Requests.Count == 1);
        }
        // Explicit test/host overrides still constrain every request, including scenes.
        using var overridden = CreateTransport(new RecordingHandler(_ => JsonResponse("{}")), TimeSpan.FromMilliseconds(50));
        Require(overridden.ResolveRequestTimeout(scene) == TimeSpan.FromMilliseconds(50));
        Require(overridden.ResolveRequestTimeout("/api/v2/android/linked/origin/scenes/read") == TimeSpan.FromMilliseconds(50));
        await OriginSceneReadHasItsOwnSingleBoundedBudgetAsync();
        Console.WriteLine("PASS scene admission has one scoped bounded header/body budget; ordinary deadlines, cancellation and no replay remain");
    }

    private static async Task OriginSceneReadHasItsOwnSingleBoundedBudgetAsync()
    {
        const string readPath = "/api/v2/android/linked/origin/scenes/read";
        var terminal = new RecordingHandler(async (_, token) =>
        {
            await Task.Delay(300, token);
            return JsonResponse("{\"items\":[]}");
        });
        using var transport = new AndroidAccountLinkHttpTransport(terminal,
            TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(2000), TimeSpan.FromMilliseconds(1500));
        Require(transport.ResolveRequestTimeout(readPath) == TimeSpan.FromMilliseconds(1500));
        Require(transport.ResolveRequestTimeout(readPath.ToUpperInvariant()) == TimeSpan.FromMilliseconds(100));
        using var response = await transport.PostJsonAsync(readPath, new { }, CreateAuthority(), CancellationToken.None);
        Require((await transport.ReadJsonAsync<CollectionEnvelope>(response, CancellationToken.None)).Items.Count == 0);
        await RequireThrowsAsync<AndroidAccountLinkHttpTransport.InterruptedException>(() =>
            transport.PostJsonAsync("/api/v2/android/linked/origin/scenes/decide", new { }, CreateAuthority(), CancellationToken.None));
        await Task.Delay(1600);
        await RequireThrowsAsync<AndroidAccountLinkHttpTransport.InterruptedException>(() =>
            transport.ReadJsonAsync<CollectionEnvelope>(response, CancellationToken.None));
        Require(terminal.Requests.Count == 2); // One read, one decision; no creation or automatic replay.
        Console.WriteLine("PASS image read has its own exact-route budget without extending decisions or renewing the response deadline");
    }

    private static void AccountOwnerKeyPreservesOpaqueSubjectIdentity()
    {
        // Fixed vectors freeze the local namespace across client restarts and
        // upgrades. Padding is defensive encoder coverage, not wire admission.
        (string Subject, string Digest)[] vectors =
        [
            ("opaque-A", "d51880aa630551faff947f6bf0620e9c14232af0bca3f6b1a2ebe15f0f9a5a32"),
            ("opaque-a", "8c95ef921efbc35b7cf639352a0b7a2a582d12c8f1a07420b904e341e2d85a80"),
            (" opaque-A", "329acdd51fa2a17079d1e31d9b5cc59ed44d24126a64299b04241c8aa3c0cabf"),
            ("opaque-A ", "5e3775707a7ded0182b8bc849382655e536becfc87ef0f112bafbcfd5d9e6dcf"),
            ("e\u0301", "b749ca9a5d2ae28501f20e832b270e93f655fb44ca0bb3fec8d8f6c7ad7e464e"),
            ("\u00e9", "312ceecd9baa9a1423b357038051e626e5c90048a28a85c4a1c9fa95e32648d6")
        ];
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string subject, string digest) in vectors)
        {
            Require(AndroidAccountOwnerKey.TryCreate(subject, out string key)
                && key == "install-account-v1:" + digest && keys.Add(key));
            Require(AndroidAccountOwnerKey.TryCreate(subject, out string repeated) && repeated == key);
            Require(key == key.Trim().ToLowerInvariant() && key != "install-account:" + subject);
        }
        foreach (string? invalid in new string?[] { null, "", "opaque-\ud800", "opaque-\ud801", "opaque-\udc00" })
            Require(!AndroidAccountOwnerKey.TryCreate(invalid, out string key) && key.Length == 0);
        Require(AndroidAccountOwnerKey.TryCreate("opaque-\ufffd", out _));
        Console.WriteLine("PASS exact opaque subject owner keys, stable v1 vectors and malformed Unicode rejection");
    }

    private static HttpResponseMessage ExactGrantStatus(LinkFixture fixture, string subject = "subject-owner-A")
        => JsonResponse(JsonSerializer.Serialize(new
        {
            installationId = fixture.Identity.InstallationId,
            grantId = StoredBindingGrantId(fixture),
            status = "active",
            subjectId = subject,
            issuedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5),
            expiresAtUtc = DateTimeOffset.Parse(fixture.Metadata.GetRaw(StoredGrantExpiryKey)!, CultureInfo.InvariantCulture),
            observedAtUtc = DateTimeOffset.UtcNow
        }));

    private static async Task LegacyOwnerHydratesFromExactStatusAsync()
    {
        LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(30));
        await fixture.Metadata.RemoveAsync(OwnerBindingKey);
        var handler = new RecordingHandler(_ => ExactGrantStatus(fixture));
        using var transport = CreateTransport(handler);
        var service = CreateService(transport, fixture);
        await service.InitializeOwnerContextAsync();
        Require(service.OwnerAuthority.Capture() is null && handler.Requests.Count == 0);
        await service.InitializeAsync();
        Require(service.Snapshot.IsLinked);
        string binding = fixture.Metadata.GetRaw(OwnerBindingKey)
            ?? throw new InvalidOperationException("Fresh authenticated status did not bind the legacy account owner.");
        Require(service.OwnerAuthority.Capture()?.SubjectId == "subject-owner-A");
        Require(!binding.Contains(AccessToken, StringComparison.Ordinal));
        Require(fixture.Metadata.GetRaw(StoredAccessTokenKey) == AccessToken);
        long epoch = service.OwnerAuthority.Revision;
        await service.InitializeAsync();
        Require(service.OwnerAuthority.Revision == epoch && fixture.Metadata.GetRaw(OwnerBindingKey) == binding);
        var offlineHandler = new RecordingHandler(_ => throw new HttpRequestException("offline"));
        using var offline = CreateTransport(offlineHandler);
        var restart = CreateService(offline, fixture);
        await restart.InitializeOwnerContextAsync();
        Require(offlineHandler.Requests.Count == 0 && restart.OwnerAuthority.Capture()?.SubjectId == "subject-owner-A");
        await restart.InitializeAsync();
        Require(restart.Snapshot.IsLinked && fixture.Metadata.GetRaw(OwnerBindingKey) == binding);
        Console.WriteLine("PASS legacy owner fresh status, idempotent validation and zero-network restart");
    }

    private static async Task RequestDeadlinesPreserveLinkedAccountAsync()
    {
        foreach (bool beforeHeaders in new[] { true, false })
        {
            LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(30));
            string? ownerBinding = fixture.Metadata.GetRaw(OwnerBindingKey);
            string? expiry = fixture.Metadata.GetRaw(StoredGrantExpiryKey);
            var terminal = new RecordingHandler(async (_, token) =>
            {
                if (beforeHeaders) await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StreamContent(new NeverCompletingReadStream())
                };
            });
            using var transport = CreateTransport(terminal, TimeSpan.FromMilliseconds(100));
            var service = CreateService(transport, fixture);
            await service.InitializeOwnerContextAsync();
            var owner = service.OwnerAuthority.Capture();
            Stopwatch elapsed = Stopwatch.StartNew();
            await service.InitializeAsync();
            Require(elapsed.Elapsed < TimeSpan.FromSeconds(5));
            Require(service.Snapshot.IsLinked);
            Require(service.Snapshot.Detail == "Available offline.");
            Require(service.OwnerAuthority.Capture() == owner && owner is not null);
            Require(fixture.Metadata.GetRaw(StoredAccessTokenKey) == AccessToken
                && fixture.Metadata.GetRaw(OwnerBindingKey) == ownerBinding
                && fixture.Metadata.GetRaw(StoredGrantExpiryKey) == expiry
                && !fixture.Metadata.Contains(RefreshAttemptKey));
            Require(terminal.Requests.Count == 1);
            Require(!service.Snapshot.ToString().Contains(AccessToken, StringComparison.Ordinal));
            Console.WriteLine($"PASS bounded account deadline preserves existing identity: headers={beforeHeaders}");
        }
    }

    private static async Task RequestDeadlineRetainsRedactedInterruptionTypeAsync()
    {
        var terminal = new RecordingHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return JsonResponse("{}");
        });
        using var transport = CreateTransport(terminal, TimeSpan.FromMilliseconds(100));
        var error = await RequireThrowsAsync<AndroidAccountLinkHttpTransport.InterruptedException>(() =>
            transport.PostJsonAsync("/api/v2/android/linked/groups", new InstallationRequest("android-install"),
                CreateAuthority(), CancellationToken.None));
        Require(error.InnerException is null && terminal.Requests.Count == 1
            && !error.ToString().Contains(AccessToken, StringComparison.Ordinal));
    }

    private static async Task CallerCancellationRemainsCancellationAsync()
    {
        foreach (bool beforeHeaders in new[] { true, false })
        {
            using var cancellation = new CancellationTokenSource();
            var terminal = new RecordingHandler((_, token) =>
            {
                if (beforeHeaders)
                {
                    cancellation.Cancel();
                    token.ThrowIfCancellationRequested();
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StreamContent(new NeverCompletingReadStream())
                });
            });
            using var transport = CreateTransport(terminal);
            if (beforeHeaders)
            {
                await RequireThrowsAsync<OperationCanceledException>(() => transport.PostJsonAsync(
                    "/api/v2/android/linked/groups", new InstallationRequest("android-install"),
                    CreateAuthority(), cancellation.Token));
            }
            else
            {
                using var response = await transport.PostJsonAsync(
                    "/api/v2/android/linked/groups", new InstallationRequest("android-install"),
                    CreateAuthority(), cancellation.Token);
                cancellation.Cancel();
                await RequireThrowsAsync<OperationCanceledException>(() =>
                    transport.ReadJsonAsync<CollectionEnvelope>(response, cancellation.Token));
            }
            Require(cancellation.IsCancellationRequested && terminal.Requests.Count == 1);
            Console.WriteLine($"PASS caller cancellation is not converted to offline: headers={beforeHeaders}");
        }
    }

    private static async Task AccountInitializationCancellationSettlesAsync()
    {
        foreach (bool alreadyLinked in new[] { false, true })
        {
            LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(30));
            using var cancellation = new CancellationTokenSource();
            bool cancelNext = false;
            var terminal = new RecordingHandler((_, token) =>
            {
                if (cancelNext)
                {
                    cancellation.Cancel();
                    token.ThrowIfCancellationRequested();
                }
                return Task.FromResult(ExactGrantStatus(fixture));
            });
            using var transport = CreateTransport(terminal);
            var service = CreateService(transport, fixture);
            await service.InitializeOwnerContextAsync();
            if (alreadyLinked) await service.InitializeAsync();
            var owner = service.OwnerAuthority.Capture();
            AndroidAccountLinkSnapshot previous = service.Snapshot;
            string? binding = fixture.Metadata.GetRaw(OwnerBindingKey);
            string? expiry = fixture.Metadata.GetRaw(StoredGrantExpiryKey);
            int changed = 0;
            service.Changed += (_, _) => changed++;
            int previousRequests = terminal.Requests.Count;
            cancelNext = true;
            await RequireThrowsAsync<OperationCanceledException>(() => service.InitializeAsync(cancellation.Token));
            Require(!service.Snapshot.IsLoading && changed == (alreadyLinked ? 0 : 1));
            Require(alreadyLinked ? ReferenceEquals(service.Snapshot, previous)
                : service.Snapshot.Status == AndroidAccountLinkStatus.Error
                    && service.Snapshot.Label == "Account check canceled"
                    && service.Snapshot.Detail == "Load account data again to continue.");
            Require(service.OwnerAuthority.Capture() == owner && owner is not null
                && fixture.Metadata.GetRaw(StoredAccessTokenKey) == AccessToken
                && fixture.Metadata.GetRaw(OwnerBindingKey) == binding
                && fixture.Metadata.GetRaw(StoredGrantExpiryKey) == expiry
                && !fixture.Metadata.Contains(RefreshAttemptKey)
                && terminal.Requests.Count == previousRequests + 1);
            Require(!service.Snapshot.ToString().Contains(AccessToken, StringComparison.Ordinal));
            cancelNext = false;
            await service.InitializeAsync();
            Require(service.Snapshot.IsLinked && service.OwnerAuthority.Capture() == owner);
            Console.WriteLine($"PASS canceled account check settles initial loading and preserves known owner: linked={alreadyLinked}");
        }
    }

    private static async Task CancelingQueuedInitializationCannotSettleActiveCheckAsync()
    {
        LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(30));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var terminal = new RecordingHandler(async (_, token) =>
        {
            entered.TrySetResult();
            await resume.Task.WaitAsync(token);
            return ExactGrantStatus(fixture);
        });
        using var transport = CreateTransport(terminal);
        var service = CreateService(transport, fixture);
        int changed = 0;
        service.Changed += (_, _) => changed++;
        Task active = service.InitializeAsync();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var cancellation = new CancellationTokenSource();
            Task queued = service.InitializeAsync(cancellation.Token);
            Require(!queued.IsCompleted);
            cancellation.Cancel();
            await RequireThrowsAsync<OperationCanceledException>(() => queued.WaitAsync(TimeSpan.FromSeconds(5)));
            Require(service.Snapshot.IsLoading && changed == 0 && !active.IsCompleted
                && terminal.Requests.Count == 1);
        }
        finally { resume.TrySetResult(); }
        await active.WaitAsync(TimeSpan.FromSeconds(5));
        Require(service.Snapshot.IsLinked && changed == 1 && terminal.Requests.Count == 1);
        Console.WriteLine("PASS canceled queued initializer cannot settle another caller's active account check");
    }

    private static IEnumerable<Func<Exception>> NativeIoFailures()
    {
        yield return () => new WebException(AccessToken, new IOException(RotatedAccessToken));
        yield return () => new IOException(AccessToken, new IOException(RotatedAccessToken));
        yield return () => new WebException(AccessToken, null, WebExceptionStatus.TrustFailure, null);
        yield return () => new WebException(AccessToken, null, WebExceptionStatus.SecureChannelFailure, null);
        yield return () => new WebException(AccessToken, null, WebExceptionStatus.ProtocolError, null);
        yield return () => new IOException(AccessToken,
            new System.Security.Authentication.AuthenticationException(RotatedAccessToken));
    }

    private static async Task NativeDeadlineCancellationIsDistinguishedFromCallerAndTlsAsync()
    {
        foreach (bool beforeHeaders in new[] { true, false })
        foreach (bool callerCancels in new[] { false, true })
        foreach (Func<Exception> failure in NativeIoFailures())
        {
            using var caller = new CancellationTokenSource();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task FailAfterNativeCancellation(CancellationToken token)
            {
                entered.TrySetResult();
                try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
                catch (OperationCanceledException) { throw failure(); }
            }
            var terminal = new RecordingHandler(async (_, token) =>
            {
                if (beforeHeaders) await FailAfterNativeCancellation(token);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StreamContent(new NativeCancellationReadStream(FailAfterNativeCancellation))
                };
            });
            using var transport = CreateTransport(terminal,
                callerCancels ? Timeout.InfiniteTimeSpan : TimeSpan.FromMilliseconds(100));
            async Task Observe()
            {
                using var response = await transport.PostJsonAsync(
                    "/api/v2/android/linked/groups", new InstallationRequest("android-install"),
                    CreateAuthority(), caller.Token);
                await transport.ReadJsonAsync<CollectionEnvelope>(response, caller.Token);
            }
            Task observation = Observe();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (callerCancels) caller.Cancel();
            Exception error = await RequireThrowsAsync<Exception>(() => observation);
            bool tls = failure() is WebException { Status: WebExceptionStatus.TrustFailure
                or WebExceptionStatus.SecureChannelFailure or WebExceptionStatus.ProtocolError }
                or IOException { InnerException: System.Security.Authentication.AuthenticationException };
            Require(callerCancels ? error is OperationCanceledException
                : tls ? error is HttpRequestException { HttpRequestError: HttpRequestError.Unknown }
                    && error is not AndroidAccountLinkHttpTransport.InterruptedException
                : error is AndroidAccountLinkHttpTransport.InterruptedException);
            Require(error.InnerException is null && terminal.Requests.Count == 1
                && !error.ToString().Contains(AccessToken, StringComparison.Ordinal)
                && !error.ToString().Contains(RotatedAccessToken, StringComparison.Ordinal));
        }
        Console.WriteLine("PASS native cancellation after owned deadline is redacted; caller/TLS stay distinct; one dispatch only");
    }

    private static RecordingHandler FailingTransportHandler(bool beforeHeaders, Func<Exception> failure)
        => new((_, _) => beforeHeaders
            ? Task.FromException<HttpResponseMessage>(failure())
            : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new FailingReadStream(failure))
            }));

    private static async Task NativeIoFailuresPreserveLinkedAccountAsync()
    {
        foreach (bool beforeHeaders in new[] { true, false })
        foreach (Func<Exception> failure in NativeIoFailures())
        {
            LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(30));
            string? ownerBinding = fixture.Metadata.GetRaw(OwnerBindingKey);
            string? expiry = fixture.Metadata.GetRaw(StoredGrantExpiryKey);
            var terminal = FailingTransportHandler(beforeHeaders, failure);
            using var transport = CreateTransport(terminal);
            var service = CreateService(transport, fixture);
            await service.InitializeOwnerContextAsync();
            var owner = service.OwnerAuthority.Capture();
            await service.InitializeAsync();
            Require(service.Snapshot.IsLinked && service.Snapshot.Detail == "Available offline.");
            Require(owner is not null && service.OwnerAuthority.Capture() == owner);
            Require(fixture.Metadata.GetRaw(StoredAccessTokenKey) == AccessToken
                && fixture.Metadata.GetRaw(OwnerBindingKey) == ownerBinding
                && fixture.Metadata.GetRaw(StoredGrantExpiryKey) == expiry
                && !fixture.Metadata.Contains(RefreshAttemptKey));
            Require(terminal.Requests.Count == 1);
            Require(!service.Snapshot.ToString().Contains(AccessToken, StringComparison.Ordinal));
        }
        Console.WriteLine("PASS native socket/I/O failures preserve exact linked identity without replay");
    }

    private static async Task NativeIoFailuresAreRedactedAndDoNotGrantRetriesAsync()
    {
        foreach (bool beforeHeaders in new[] { true, false })
        foreach (Func<Exception> failure in NativeIoFailures())
        {
            var terminal = FailingTransportHandler(beforeHeaders, failure);
            using var transport = CreateTransport(terminal);
            HttpRequestException error;
            if (beforeHeaders)
                error = await RequireThrowsAsync<HttpRequestException>(() => transport.PostJsonAsync(
                    "/api/v2/android/linked/groups", new InstallationRequest("android-install"),
                    CreateAuthority(), CancellationToken.None));
            else
            {
                using var response = await transport.PostJsonAsync(
                    "/api/v2/android/linked/groups", new InstallationRequest("android-install"),
                    CreateAuthority(), CancellationToken.None);
                error = await RequireThrowsAsync<HttpRequestException>(() =>
                    transport.ReadJsonAsync<CollectionEnvelope>(response, CancellationToken.None));
            }
            Require(error is not AndroidAccountLinkHttpTransport.InterruptedException
                && error.HttpRequestError == HttpRequestError.Unknown && error.InnerException is null
                && terminal.Requests.Count == 1);
            Require(!error.ToString().Contains(AccessToken, StringComparison.Ordinal)
                && !error.ToString().Contains(RotatedAccessToken, StringComparison.Ordinal));
        }
        Console.WriteLine("PASS native I/O and TLS failures are redacted, not classified as retryable timeouts");
    }

    private static async Task NativeIoCallerCancellationRemainsCancellationAsync()
    {
        foreach (bool beforeHeaders in new[] { true, false })
        foreach (Func<Exception> failure in NativeIoFailures())
        {
            using var cancellation = new CancellationTokenSource();
            var terminal = FailingTransportHandler(beforeHeaders, () =>
            {
                cancellation.Cancel();
                return failure();
            });
            using var transport = CreateTransport(terminal);
            OperationCanceledException error;
            if (beforeHeaders)
                error = await RequireThrowsAsync<OperationCanceledException>(() => transport.PostJsonAsync(
                    "/api/v2/android/linked/groups", new InstallationRequest("android-install"),
                    CreateAuthority(), cancellation.Token));
            else
            {
                using var response = await transport.PostJsonAsync(
                    "/api/v2/android/linked/groups", new InstallationRequest("android-install"),
                    CreateAuthority(), cancellation.Token);
                error = await RequireThrowsAsync<OperationCanceledException>(() =>
                    transport.ReadJsonAsync<CollectionEnvelope>(response, cancellation.Token));
            }
            Require(cancellation.IsCancellationRequested && error.CancellationToken == cancellation.Token
                && error.InnerException is null && terminal.Requests.Count == 1);
            Require(!error.ToString().Contains(AccessToken, StringComparison.Ordinal));
        }
        Console.WriteLine("PASS native I/O cancellation retains caller token without leaking handler details");
    }

    private static async Task GrantStatusCannotInventOrReplaceOwnerAsync()
    {
        (string Name, Action<JsonObject> Corrupt)[] corruptions =
        [
            ("installation", body => body["installationId"] = "foreign-install"),
            ("grant", body => body["grantId"] = "foreign-grant"),
            ("status", body => body["status"] = "revoked"),
            ("missing-subject", body => body.Remove("subjectId")),
            ("null-subject", body => body["subjectId"] = null),
            ("trim-subject", body => body["subjectId"] = " subject-owner-A"),
            ("control-subject", body => body["subjectId"] = "subject\nA"),
            ("large-subject", body => body["subjectId"] = new string('x', 257)),
            ("number-subject", body => body["subjectId"] = 5),
            ("alias-subject", body => body["SubjectId"] = "subject-owner-A"),
            ("missing-issued", body => body["issuedAtUtc"] = default(DateTimeOffset)),
            ("future-issued", body => body["issuedAtUtc"] = DateTimeOffset.UtcNow.AddDays(1)),
            ("wrong-expiry", body => body["expiresAtUtc"] = DateTimeOffset.UtcNow.AddDays(31)),
            ("stale-observation", body => body["observedAtUtc"] = DateTimeOffset.UtcNow.AddMinutes(-5)),
            ("future-observation", body => body["observedAtUtc"] = DateTimeOffset.UtcNow.AddMinutes(5))
        ];
        foreach (bool legacy in new[] { false, true })
        foreach ((string name, Action<JsonObject> corrupt) in corruptions)
        {
            LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(30));
            if (legacy) await fixture.Metadata.RemoveAsync(OwnerBindingKey);
            string? before = fixture.Metadata.GetRaw(OwnerBindingKey);
            var terminal = new RecordingHandler(_ => MutateGrantResponse(ExactGrantStatus(fixture), corrupt));
            using var transport = CreateTransport(terminal);
            var service = CreateService(transport, fixture);
            await service.InitializeAsync();
            Require(service.Snapshot.Status == AndroidAccountLinkStatus.Error);
            Require(fixture.Metadata.GetRaw(OwnerBindingKey) == before
                && fixture.Metadata.GetRaw(StoredAccessTokenKey) == AccessToken);
            Require(!service.Snapshot.ToString().Contains(AccessToken, StringComparison.Ordinal));
            if (legacy) Require(service.OwnerAuthority.Capture() is null);
            Console.WriteLine($"PASS status identity rejected: legacy={legacy}, {name}");
        }
        LinkFixture known = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(30));
        string original = known.Metadata.GetRaw(OwnerBindingKey)!;
        using var wrong = CreateTransport(new RecordingHandler(_ => ExactGrantStatus(known, "subject-owner-B")));
        var sameAccountOnly = CreateService(wrong, known);
        await sameAccountOnly.InitializeAsync();
        Require(sameAccountOnly.Snapshot.Status == AndroidAccountLinkStatus.Error
            && known.Metadata.GetRaw(OwnerBindingKey) == original);
        Console.WriteLine("PASS fresh status cannot reassign an existing owner");
    }

    private static async Task LegacyOwnerCommitIsRestartableAndFencedAsync()
    {
        foreach (string scenario in new[] { "cancel-before", "cancel-after", "crash-after", "replaced-token" })
        {
            LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(30));
            await fixture.Metadata.RemoveAsync(OwnerBindingKey);
            using var cancellation = new CancellationTokenSource();
            if (scenario == "crash-after") fixture.Metadata.ThrowAfterSetKey = OwnerBindingKey;
            if (scenario == "cancel-after") fixture.Metadata.AfterSet = key =>
            { if (key == OwnerBindingKey) cancellation.Cancel(); };
            var terminal = new RecordingHandler(_ =>
            {
                HttpResponseMessage response = ExactGrantStatus(fixture);
                if (scenario == "cancel-before") cancellation.Cancel();
                if (scenario == "replaced-token") fixture.Metadata.SetRaw(StoredAccessTokenKey, RotatedAccessToken);
                return response;
            });
            using var transport = CreateTransport(terminal);
            var service = CreateService(transport, fixture);
            try { await service.InitializeAsync(cancellation.Token); }
            catch (OperationCanceledException) when (scenario == "cancel-before") { }
            bool committed = scenario is "cancel-after" or "crash-after";
            Require(fixture.Metadata.Contains(OwnerBindingKey) == committed);
            Require(fixture.Metadata.GetRaw(StoredAccessTokenKey)
                == (scenario == "replaced-token" ? RotatedAccessToken : AccessToken));
            Require(!fixture.Metadata.Contains(StagedGrantCommitKey) && !fixture.Metadata.Contains(RefreshAttemptKey));
            if (scenario == "cancel-after") Require(service.Snapshot.IsLinked);
            if (committed)
            {
                var offline = new RecordingHandler(_ => throw new InvalidOperationException("Local hydration contacted Hub."));
                using var localTransport = CreateTransport(offline);
                var cold = CreateService(localTransport, fixture);
                await cold.InitializeOwnerContextAsync();
                Require(offline.Requests.Count == 0 && cold.OwnerAuthority.Capture()?.SubjectId == "subject-owner-A");
            }
            else Require(service.OwnerAuthority.Capture() is null);
            Console.WriteLine("PASS status owner commit boundary: " + scenario);
        }
    }

    private static async Task InFlightStatusCannotResurrectRevokedOwnerAsync()
    {
        foreach (bool legacy in new[] { false, true })
        {
            LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(30));
            if (legacy) await fixture.Metadata.RemoveAsync(OwnerBindingKey);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var handler = new RecordingHandler(async (request, cancellationToken) =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("/status", StringComparison.Ordinal))
                {
                    HttpResponseMessage original = ExactGrantStatus(fixture);
                    started.TrySetResult();
                    await release.Task.WaitAsync(cancellationToken);
                    return original;
                }
                Require(request.RequestUri.AbsolutePath == "/api/v2/android/linked/groups");
                return JsonResponse("{}", HttpStatusCode.Unauthorized);
            });
            using var transport = CreateTransport(handler);
            var service = CreateService(transport, fixture);
            Task validation = service.InitializeAsync();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            try
            {
                await RequireThrowsAsync<InvalidOperationException>(() => service.ListGroupsAsync());
                Require(service.OwnerAuthority.Capture() is { DeviceLocal: true });
            }
            finally { release.TrySetResult(); }
            await validation.WaitAsync(TimeSpan.FromSeconds(5));
            Require(!fixture.Metadata.Contains(OwnerBindingKey) && !fixture.Metadata.Contains(StoredAccessTokenKey)
                && service.OwnerAuthority.Capture() is { DeviceLocal: true });
            Console.WriteLine($"PASS delayed status cannot resurrect actual revoked credentials: legacy={legacy}");
        }
    }

    private static async Task VerifiedGrantOwnerIsPersistedAndRefreshCannotReassignItAsync()
    {
        LinkFixture fixture = await CreatePendingFixtureAsync();
        var terminal = new RecordingHandler(request => BootstrapGrantResponse(fixture.Identity,
            RequestOperationId(request), alreadyClaimed: false));
        using (var transport = CreateTransport(terminal))
        {
            var service = CreateService(transport, fixture);
            await service.ResumePendingLinkAsync();
            Require(service.Snapshot.IsLinked);
        }
        string ownerBytes = fixture.Metadata.GetRaw(OwnerBindingKey)
            ?? throw new InvalidOperationException("The authenticated grant subject was discarded during commit.");
        using (var owner = JsonDocument.Parse(ownerBytes))
        {
            Require(owner.RootElement.GetProperty("subjectId").GetString() == "subject-owner-A");
            Require(owner.RootElement.GetProperty("grantId").GetString() == "grant-after-response-loss");
            Require(owner.RootElement.GetProperty("installationId").GetString() == fixture.Identity.InstallationId);
        }
        Require(!ownerBytes.Contains(RotatedAccessToken, StringComparison.Ordinal));
        // Queue an exact refresh operation for the already committed grant, as
        // a previous process could have done before losing its HTTP response.
        using var restartTransport = CreateTransport(new RecordingHandler(request =>
            RefreshGrantResponse(fixture.Identity, RequestOperationId(request), "subject-owner-B")));
        var restart = CreateService(restartTransport, fixture);
        var read = typeof(AndroidAccountLinkService).GetMethod("ReadStoredGrantAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var readTask = (Task)read.Invoke(restart, [CancellationToken.None])!;
        await readTask;
        object grant = readTask.GetType().GetProperty("Result")!.GetValue(readTask)!;
        var create = typeof(AndroidAccountLinkService).GetMethod("CreateAndPersistRefreshOperationAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var operationTask = (Task)create.Invoke(restart, [grant, CancellationToken.None])!;
        await operationTask;
        await restart.InitializeAsync();
        Require(!restart.Snapshot.IsLinked && fixture.Metadata.GetRaw(OwnerBindingKey) == ownerBytes);
        Require(fixture.Metadata.GetRaw(StoredAccessTokenKey) == RotatedAccessToken);
        Require(fixture.Metadata.Contains(RefreshAttemptKey));
        Require(!fixture.Metadata.Contains(StagedGrantCommitKey));
        var recovery = new RecordingHandler(request => RefreshGrantResponse(fixture.Identity, RequestOperationId(request)));
        using var recoveryTransport = CreateTransport(recovery);
        var recovered = CreateService(recoveryTransport, fixture);
        await recovered.InitializeAsync();
        Require(recovered.Snapshot.IsLinked && recovery.Requests.Count == 1);
        await RequireCommittedGrantAsync(fixture, "grant-after-refresh");
        Require(!fixture.Metadata.Contains(RefreshAttemptKey));
    }

    private static async Task MalformedResponseOwnersCannotCommitAsync()
    {
        (string Name, Action<JsonObject> Corrupt)[] cases =
        [
            ("missing-installation", body => body.Remove("installation")),
            ("null-installation", body => body["installation"] = null),
            ("wrong-installation", body => body["installation"]!["installationId"] = "other-installation"),
            ("wrong-grant", body => body["installation"]!["grantId"] = "other-grant"),
            ("missing-subject", body => body["installation"]!.AsObject().Remove("subjectId")),
            ("null-subject", body => body["installation"]!["subjectId"] = null),
            ("empty-subject", body => body["installation"]!["subjectId"] = ""),
            ("trimmed-subject", body => body["installation"]!["subjectId"] = " subject-owner-A "),
            ("control-subject", body => body["installation"]!["subjectId"] = "subject\nowner"),
            ("large-subject", body => body["installation"]!["subjectId"] = new string('a', 257)),
            ("number-subject", body => body["installation"]!["subjectId"] = 42),
            ("inactive-installation", body => body["installation"]!["status"] = "revoked"),
            ("inactive-grant", body => body["grant"]!["status"] = "revoked"),
            ("missing-issued", body => body["grant"]!["issuedAtUtc"] = default(DateTimeOffset)),
            ("future-issued", body => body["grant"]!["issuedAtUtc"] = DateTimeOffset.UtcNow.AddDays(1)),
            ("duplicate-subject-alias", body => body["installation"]!["SubjectId"] = "subject-owner-A")
        ];
        foreach (bool refresh in new[] { false, true })
        foreach ((string name, Action<JsonObject> corrupt) in cases)
        {
            LinkFixture fixture = refresh
                ? await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(1))
                : await CreatePendingFixtureAsync();
            string? originalToken = fixture.Metadata.GetRaw(StoredAccessTokenKey);
            string? originalBinding = fixture.Metadata.GetRaw(AndroidAccountLinkKeyAuthority.BindingStorageKey);
            string? originalOwner = fixture.Metadata.GetRaw(OwnerBindingKey);
            List<string> writes = ObserveCredentialWrites(fixture);
            var terminal = new RecordingHandler(request => request.RequestUri!.AbsolutePath.EndsWith("/status", StringComparison.Ordinal)
                ? ExactGrantStatus(fixture)
                : MutateGrantResponse(refresh
                    ? RefreshGrantResponse(fixture.Identity, RequestOperationId(request))
                    : BootstrapGrantResponse(fixture.Identity, RequestOperationId(request), false), corrupt));
            using (var transport = CreateTransport(terminal))
            {
                var service = CreateService(transport, fixture);
                if (refresh) await service.InitializeAsync();
                else await service.ResumePendingLinkAsync();
                Require(!service.Snapshot.IsLinked);
            }
            Require(writes.Count == 0);
            Require(fixture.Metadata.GetRaw(OwnerBindingKey) == originalOwner && !fixture.Metadata.Contains(StagedGrantCommitKey));
            Require(fixture.Metadata.GetRaw(StoredAccessTokenKey) == originalToken);
            Require(fixture.Metadata.GetRaw(AndroidAccountLinkKeyAuthority.BindingStorageKey) == originalBinding);
            Require(fixture.Metadata.Contains(refresh ? RefreshAttemptKey : PendingPollOperationKey));
            // The same persisted operation can recover with a valid response;
            // rejection never rolls it forward or loses the approval/replay ID.
            string priorOperation = RequestOperationId(terminal.Requests.Last());
            var recovery = new RecordingHandler(request => refresh
                ? RefreshGrantResponse(fixture.Identity, RequestOperationId(request))
                : BootstrapGrantResponse(fixture.Identity, RequestOperationId(request), true));
            using (var transport = CreateTransport(recovery))
            {
                var service = CreateService(transport, fixture);
                if (refresh) await service.InitializeAsync();
                else await service.ResumePendingLinkAsync();
                Require(service.Snapshot.IsLinked);
            }
            Require(recovery.Requests.Count == 1 && RequestOperationId(recovery.Requests[0]) == priorOperation);
            await RequireCommittedGrantAsync(fixture, refresh ? "grant-after-refresh" : "grant-after-response-loss");
            Console.WriteLine($"PASS response owner rejection/recovery: {(refresh ? "refresh" : "bootstrap")}/{name}");
        }
    }

    private static async Task StoredOwnerBindingsFailClosedAcrossRestartAsync()
    {
        foreach (string scenario in new[] { "valid", "legacy-absent", "empty", "malformed", "null", "large",
                     "version", "installation", "grant", "subject", "expiry", "issued", "duplicate", "alias", "unknown" })
        {
            LinkFixture fixture = await CreatePendingFixtureAsync();
            using (var transport = CreateTransport(new RecordingHandler(request => BootstrapGrantResponse(
                       fixture.Identity, RequestOperationId(request), false))))
            {
                var service = CreateService(transport, fixture);
                await service.ResumePendingLinkAsync();
                Require(service.Snapshot.IsLinked);
            }
            string original = fixture.Metadata.GetRaw(OwnerBindingKey)!;
            JsonObject binding = JsonNode.Parse(original)!.AsObject();
            switch (scenario)
            {
                case "valid": break; // Preserve the actual persisted bytes, including encoder choices.
                case "legacy-absent": await fixture.Metadata.RemoveAsync(OwnerBindingKey); break;
                case "empty": fixture.Metadata.SetRaw(OwnerBindingKey, ""); break;
                case "malformed": fixture.Metadata.SetRaw(OwnerBindingKey, "{"); break;
                case "null": fixture.Metadata.SetRaw(OwnerBindingKey, "null"); break;
                case "large": fixture.Metadata.SetRaw(OwnerBindingKey, new string(' ', 4097)); break;
                case "duplicate": fixture.Metadata.SetRaw(OwnerBindingKey, original[..^1] + ",\"subjectId\":\"subject-owner-A\"}"); break;
                default:
                    switch (scenario)
                    {
                        case "version": binding["version"] = 2; break;
                        case "installation": binding["installationId"] = "other-installation"; break;
                        case "grant": binding["grantId"] = "other-grant"; break;
                        case "subject": binding["subjectId"] = " owner "; break;
                        case "expiry": binding["expiresAtUtc"] = DateTimeOffset.UtcNow.AddDays(60); break;
                        case "issued": binding["issuedAtUtc"] = default(DateTimeOffset); break;
                        case "alias": binding["SubjectId"] = "subject-owner-A"; break;
                        case "unknown": binding["ownerScope"] = "local-single-user"; break;
                    }
                    fixture.Metadata.SetRaw(OwnerBindingKey, binding.ToJsonString());
                    break;
            }
            string? observed = fixture.Metadata.GetRaw(OwnerBindingKey);
            var terminal = new RecordingHandler(_ => throw new HttpRequestException("offline"));
            using var restartTransport = CreateTransport(terminal);
            var restart = CreateService(restartTransport, fixture);
            await restart.InitializeAsync();
            bool valid = scenario is "valid" or "legacy-absent";
            if (restart.Snapshot.IsLinked != valid)
                throw new InvalidOperationException($"Stored owner admission differed for {scenario}.");
            Require(terminal.Requests.Count == (valid ? 1 : 0));
            Require(fixture.Metadata.GetRaw(OwnerBindingKey) == observed);
            Require(fixture.Metadata.GetRaw(StoredAccessTokenKey) == RotatedAccessToken);
            if (valid)
            {
                var read = typeof(AndroidAccountLinkService).GetMethod("ReadStoredGrantAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var task = (Task)read.Invoke(restart, [CancellationToken.None])!;
                await task;
                object grant = task.GetType().GetProperty("Result")!.GetValue(task)!;
                string? subject = (string?)grant.GetType().GetProperty("SubjectId", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(grant);
                Require(subject == (scenario == "valid" ? "subject-owner-A" : null));
                Require(!grant.ToString()!.Contains("subject-owner-A", StringComparison.Ordinal));
                Require(!grant.ToString()!.Contains(RotatedAccessToken, StringComparison.Ordinal));
            }
            Console.WriteLine($"PASS stored owner restart admission: {scenario}");
        }
    }

    private static async Task LegacyStagedGrantCannotInheritAnOwnerAsync()
    {
        LinkFixture fixture = await CreateInterruptedBootstrapStageAsync();
        JsonObject stage = JsonNode.Parse(fixture.Metadata.GetRaw(StagedGrantCommitKey)!)!.AsObject();
        stage["grant"]!.AsObject().Remove("subjectId");
        fixture.Metadata.SetRaw(StagedGrantCommitKey, stage.ToJsonString());
        fixture.Metadata.SetRaw(OwnerBindingKey, "{stale-unrelated-owner}");
        fixture.Metadata.ThrowBeforeRemoveKey = OwnerBindingKey;
        var terminal = new RecordingHandler(_ => throw new InvalidOperationException("Legacy staged recovery cannot call Hub."));
        using var transport = CreateTransport(terminal);
        var interrupted = CreateService(transport, fixture);
        await interrupted.InitializeAsync();
        Require(!interrupted.Snapshot.IsLinked && fixture.Metadata.Contains(StagedGrantCommitKey));
        var restart = CreateService(transport, fixture);
        await restart.InitializeAsync();
        Require(restart.Snapshot.IsLinked && terminal.Requests.Count == 0);
        Require(!fixture.Metadata.Contains(OwnerBindingKey) && !fixture.Metadata.Contains(StagedGrantCommitKey));
        Require(fixture.Metadata.GetRaw(StoredAccessTokenKey) == RotatedAccessToken);
        Require(StoredBindingGrantId(fixture) == "grant-after-response-loss");
    }

    private static async Task BoundOwnerErasureAndUnlinkCleanupAsync()
    {
        foreach (string scenario in new[] { "same-owner", "other-owner", "unlink" })
        {
            LinkFixture fixture = await CreatePendingFixtureAsync();
            var terminal = new RecordingHandler(request =>
            {
                string path = request.RequestUri!.AbsolutePath;
                if (path.EndsWith("/status", StringComparison.Ordinal))
                {
                    using JsonDocument owner = JsonDocument.Parse(fixture.Metadata.GetRaw(OwnerBindingKey)!);
                    return JsonResponse(JsonSerializer.Serialize(new
                    {
                        installationId = fixture.Identity.InstallationId,
                        grantId = "grant-after-response-loss",
                        subjectId = scenario == "other-owner" ? "subject-owner-B" : "subject-owner-A",
                        status = "active",
                        issuedAtUtc = owner.RootElement.GetProperty("issuedAtUtc").GetDateTimeOffset(),
                        expiresAtUtc = owner.RootElement.GetProperty("expiresAtUtc").GetDateTimeOffset(),
                        observedAtUtc = DateTimeOffset.UtcNow
                    }));
                }
                if (path.EndsWith("/erase", StringComparison.Ordinal)) return AccountErasureResponse();
                if (path.EndsWith("/revoke", StringComparison.Ordinal)) return JsonResponse("{}");
                return BootstrapGrantResponse(fixture.Identity, RequestOperationId(request), false);
            });
            using var transport = CreateTransport(terminal);
            var service = CreateService(transport, fixture);
            await service.ResumePendingLinkAsync();
            await RequireCommittedGrantAsync(fixture, "grant-after-response-loss");
            if (scenario == "unlink") await service.UnlinkAsync();
            else
            {
                AndroidAccountErasureReceipt receipt = await service.EraseAccountAsync(
                    AndroidAccountErasureConfirmation.RequiredPhrase, () => true);
                Require(receipt.Erased);
                Require(receipt.LocalWorkspaceOwnerKey == (scenario == "same-owner"
                    ? "install-account-v1:5988219081b6fc9f4b7de3e451fa45c8e9f78a1db808eb3027185baa005fad3f" : null));
                Require(!JsonSerializer.Serialize(receipt).Contains("subject-owner-A", StringComparison.Ordinal));
            }
            Require(!service.Snapshot.IsLinked);
            Require(!fixture.Metadata.Contains(OwnerBindingKey));
            Require(!fixture.Metadata.Contains(StoredAccessTokenKey));
            Require(!fixture.Metadata.Contains(StagedGrantCommitKey));
            Console.WriteLine($"PASS bound owner cleanup: {scenario}");
        }
    }

    private static async Task BearerTokenIsRequestBoundAndRedacted()
    {
        var terminal = new RecordingHandler(_ => JsonResponse("{\"ok\":true}"));
        using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);

        using HttpResponseMessage response = await transport.PostJsonAsync(
            "/api/v2/android/linked/groups/create",
            new GroupRequest("android-install", "Runners", "private"),
            CreateAuthority(),
            CancellationToken.None);

        ObservedRequest observed = RequireSingle(terminal.Requests);
        Require(observed.AuthorizationScheme == "Bearer");
        Require(observed.AuthorizationParameter == AccessToken);
        Require(!observed.Body.Contains(AccessToken, StringComparison.Ordinal));
        Require(!observed.Body.Contains("accessToken", StringComparison.OrdinalIgnoreCase));
        Require(!observed.Diagnostic.Contains(AccessToken, StringComparison.Ordinal));
        Require(observed.Diagnostic.Contains("Bearer [REDACTED]", StringComparison.Ordinal));
        Require(observed.ContentType == "application/json; charset=utf-8");
        Require(response.RequestMessage is null
            || !response.RequestMessage.ToString().Contains(AccessToken, StringComparison.Ordinal));
    }

    private static async Task PacketProofBindsExactBodyAndCaseSensitivePath()
    {
        const string exactPath = "/api/v2/android/linked/groups/CaseSensitive-42/update";
        const string installationId = "android-install";
        const string grantId = "grant-v2";
        const long issuedAt = 1_788_543_210;
        using RSA signingKey = RSA.Create(2048);
        var terminal = new RecordingHandler(_ => JsonResponse("{\"ok\":true}"));
        using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);
        var authority = new AndroidAccountLinkRequestAuthority(
            installationId,
            grantId,
            AccessToken,
            issuedAt,
            (canonical, _) => Task.FromResult(signingKey.SignData(
                canonical.Span,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1)));

        using HttpResponseMessage response = await transport.PostJsonAsync(
            exactPath,
            new GroupRequest(installationId, "Rünners ∆", "private"),
            authority,
            CancellationToken.None);

        ObservedRequest observed = RequireSingle(terminal.Requests);
        Require(observed.ProofScheme == AndroidAccountLinkRequestAuthority.Scheme);
        Require(observed.InstallationId == installationId);
        Require(observed.GrantId == grantId);
        Require(observed.IssuedAt == issuedAt.ToString(CultureInfo.InvariantCulture));
        Require(observed.PacketKey is { Length: 43 });
        Require(observed.Signature is not null);
        byte[] canonical = AndroidAccountLinkRequestAuthority.CreateCanonicalPayload(
            HttpMethod.Post,
            exactPath,
            installationId,
            grantId,
            issuedAt,
            observed.PacketKey!,
            observed.BodyBytes);
        try
        {
            Require(signingKey.VerifyData(
                canonical,
                Convert.FromBase64String(observed.Signature!),
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1));
            string canonicalText = Encoding.UTF8.GetString(canonical);
            string expectedDigest = Convert.ToHexString(SHA256.HashData(observed.BodyBytes))
                .ToLowerInvariant();
            string expectedCanonical = string.Join(
                '\n',
                AndroidAccountLinkRequestAuthority.Scheme,
                "POST",
                exactPath,
                installationId,
                grantId,
                issuedAt.ToString(CultureInfo.InvariantCulture),
                observed.PacketKey,
                $"sha256:{expectedDigest}");
            Require(canonicalText == expectedCanonical);
            Require(!canonicalText.EndsWith('\n'));
            Require(canonicalText.Split('\n').Length == 8);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(canonical);
        }
    }

    private static async Task BootstrapProofAndPollBodyMatchV2Contract()
    {
        const long issuedAt = 1_788_543_210;
        const string operationId = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        const string nonce = "bootstrap-nonce";
        const string hostLabel = "Runner Phone";
        byte[] canonical = AndroidAccountLinkBootstrapProof.CreateCanonicalPayload(
            "proof_poll_v2",
            operationId,
            "android-install",
            "android",
            "0.1.0-preview.11",
            "preview",
            "android",
            "arm64",
            issuedAt,
            nonce,
            hostLabel);
        try
        {
            Require(Encoding.UTF8.GetString(canonical) == string.Join(
                '\n',
                AndroidAccountLinkBootstrapProof.Scheme,
                "POST",
                AndroidAccountLinkBootstrapProof.PollPath,
                "proof_poll_v2",
                operationId,
                "android-install",
                "android",
                "0.1.0-preview.11",
                "preview",
                "android",
                "arm64",
                issuedAt.ToString(CultureInfo.InvariantCulture),
                nonce,
                hostLabel));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(canonical);
        }

        var terminal = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.Accepted));
        using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);
        using HttpResponseMessage response = await transport.PostJsonAsync(
            AndroidAccountLinkBootstrapProof.PollPath,
            new
            {
                InstallLinkTransport = "proof_poll_v2",
                OperationId = operationId,
                InstallationId = "android-install",
                HeadId = "android",
                ApplicationVersion = "0.1.0-preview.11",
                ChannelId = "preview",
                Platform = "android",
                Architecture = "arm64",
                PublicKey = "spki",
                IssuedAtUnixSeconds = issuedAt,
                Nonce = nonce,
                Signature = "signature",
                HostLabel = hostLabel
            },
            authority: null,
            CancellationToken.None);
        ObservedRequest observed = RequireSingle(terminal.Requests);
        Require(observed.AuthorizationScheme is null);
        Require(observed.ProofScheme is null);
        Require(observed.Body.Contains("\"installLinkTransport\":\"proof_poll_v2\"", StringComparison.Ordinal));
        Require(observed.Body.Contains($"\"operationId\":\"{operationId}\"", StringComparison.Ordinal));
        Require(observed.Body.Contains("\"architecture\":\"arm64\"", StringComparison.Ordinal));
        Require(!observed.Body.Contains("\"arch\"", StringComparison.Ordinal));
        Require(!observed.Body.Contains("accessToken", StringComparison.OrdinalIgnoreCase));
    }

    private static void ResponseGrantHeadersAreSingleBoundedAndRedacted()
    {
        using var valid = new HttpResponseMessage(HttpStatusCode.OK);
        valid.Headers.TryAddWithoutValidation("Authorization", $"Bearer {RotatedAccessToken}");
        valid.Headers.TryAddWithoutValidation(AndroidAccountLinkRequestAuthority.GrantHeader, "grant-next");
        AndroidAccountLinkResponseGrantAuthority authority =
            AndroidAccountLinkHttpTransport.ReadResponseGrantAuthority(valid);
        Require(authority.GrantId == "grant-next");
        Require(authority.AccessToken == RotatedAccessToken);
        Require(!authority.ToString().Contains(RotatedAccessToken, StringComparison.Ordinal));
        Require(!valid.Headers.Contains("Authorization"));

        foreach (HttpResponseMessage hostile in new[]
                 {
                     GrantResponse(null, "grant-next"),
                     GrantResponse($"Basic {RotatedAccessToken}", "grant-next"),
                     GrantResponse("Bearer", "grant-next"),
                     GrantResponse($"Bearer {RotatedAccessToken}"),
                     GrantResponse($"Bearer {RotatedAccessToken}", "grant-a", "grant-b"),
                     GrantResponse($"Bearer {RotatedAccessToken}", "grant-a,grant-b"),
                     GrantResponse($"Bearer {RotatedAccessToken}", " grant-next")
                 })
        {
            using (hostile)
            {
                InvalidDataException error = RequireThrows<InvalidDataException>(() =>
                    AndroidAccountLinkHttpTransport.ReadResponseGrantAuthority(hostile));
                Require(!error.ToString().Contains(RotatedAccessToken, StringComparison.Ordinal));
            }
        }
    }

    private static HttpResponseMessage GrantResponse(
        string? authorization,
        params string?[] grantIds)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK);
        if (authorization is not null)
        {
            response.Headers.TryAddWithoutValidation("Authorization", authorization);
        }
        foreach (string? grantId in grantIds)
        {
            if (grantId is not null)
            {
                response.Headers.TryAddWithoutValidation(
                    AndroidAccountLinkRequestAuthority.GrantHeader,
                    grantId);
            }
        }
        return response;
    }

    private static async Task ResponseGrantAuthorityIsRedactedAndOneShot()
    {
        var terminal = new RecordingHandler(_ => GrantResponse(
            "grant-next",
            RotatedAccessToken,
            "{\"ok\":true}"));
        using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);

        using HttpResponseMessage response = await transport.PostJsonAsync(
            "/api/v2/install-linking/grants/refresh",
            new InstallationRequest("android-install"),
            CreateAuthority(),
            CancellationToken.None);

        Require(!response.Headers.Contains("Authorization"));
        Require(!response.ToString().Contains(RotatedAccessToken, StringComparison.Ordinal));
        Require(response.RequestMessage is null
            || !response.RequestMessage.ToString().Contains(
                RotatedAccessToken,
                StringComparison.Ordinal));

        AndroidAccountLinkResponseGrantAuthority authority =
            AndroidAccountLinkHttpTransport.ReadResponseGrantAuthority(response);
        Require(authority.GrantId == "grant-next");
        Require(authority.AccessToken == RotatedAccessToken);

        InvalidDataException replay = RequireThrows<InvalidDataException>(() =>
            AndroidAccountLinkHttpTransport.ReadResponseGrantAuthority(response));
        Require(!replay.ToString().Contains(RotatedAccessToken, StringComparison.Ordinal));
    }

    private static async Task TransportPathRejectsMalformedAndMultipleResponseAuthoritiesOnce()
    {
        foreach (string[] authorizationValues in new[]
                 {
                     new[] { $"Basic {RotatedAccessToken}" },
                     new[] { "Bearer" },
                     new[] { $"Bearer {RotatedAccessToken}", $"Bearer {AccessToken}" }
                 })
        {
            var terminal = new RecordingHandler(_ =>
            {
                HttpResponseMessage hostile = GrantResponse(null, "grant-next");
                hostile.Headers.TryAddWithoutValidation("Authorization", authorizationValues);
                return hostile;
            });
            using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);
            using HttpResponseMessage response = await transport.PostJsonAsync(
                "/api/v2/install-linking/grants/refresh",
                new InstallationRequest("android-install"),
                CreateAuthority(),
                CancellationToken.None);

            Require(!response.Headers.Contains("Authorization"));
            Require(!response.ToString().Contains(RotatedAccessToken, StringComparison.Ordinal));
            Require(!response.ToString().Contains(AccessToken, StringComparison.Ordinal));
            InvalidDataException first = RequireThrows<InvalidDataException>(() =>
                AndroidAccountLinkHttpTransport.ReadResponseGrantAuthority(response));
            Require(!first.ToString().Contains(RotatedAccessToken, StringComparison.Ordinal));
            Require(!first.ToString().Contains(AccessToken, StringComparison.Ordinal));

            // Even replacing the public header collection after a failed extraction cannot turn
            // the same response into a fresh credential-delivery boundary.
            response.Headers.TryAddWithoutValidation(
                "Authorization",
                $"Bearer {RotatedAccessToken}");
            InvalidDataException replay = RequireThrows<InvalidDataException>(() =>
                AndroidAccountLinkHttpTransport.ReadResponseGrantAuthority(response));
            Require(!replay.ToString().Contains(RotatedAccessToken, StringComparison.Ordinal));
            Require(!replay.ToString().Contains(AccessToken, StringComparison.Ordinal));
            Require(!response.Headers.Contains("Authorization"));
        }
    }

    private static async Task ConcurrentResponseAuthorityReadsHaveOneWinner()
    {
        var terminal = new RecordingHandler(_ => GrantResponse(
            "grant-next",
            RotatedAccessToken,
            "{\"ok\":true}"));
        using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);
        using HttpResponseMessage response = await transport.PostJsonAsync(
            "/api/v2/install-linking/grants/refresh",
            new InstallationRequest("android-install"),
            CreateAuthority(),
            CancellationToken.None);

        static AndroidAccountLinkResponseGrantAuthority? TryRead(HttpResponseMessage response)
        {
            try
            {
                return AndroidAccountLinkHttpTransport.ReadResponseGrantAuthority(response);
            }
            catch (InvalidDataException error)
            {
                Require(!error.ToString().Contains(RotatedAccessToken, StringComparison.Ordinal));
                return null;
            }
        }

        AndroidAccountLinkResponseGrantAuthority?[] results = await Task.WhenAll(
            Task.Run(() => TryRead(response)),
            Task.Run(() => TryRead(response)));
        AndroidAccountLinkResponseGrantAuthority winner = results.Single(result => result is not null)!;
        Require(winner.GrantId == "grant-next");
        Require(winner.AccessToken == RotatedAccessToken);
        Require(results.Count(result => result is null) == 1);
    }

    private static async Task BearerTokenCannotBeSerializedIntoRequestBody()
    {
        var terminal = new RecordingHandler(_ => JsonResponse("{\"ok\":true}"));
        using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);

        InvalidOperationException namedProperty = await RequireThrowsAsync<InvalidOperationException>(
            () => transport.PostJsonAsync(
                "/api/v2/install-linking/grants/status",
                new LegacyCredentialRequest("android-install", AccessToken),
                CreateAuthority(),
                CancellationToken.None));
        InvalidOperationException nestedValue = await RequireThrowsAsync<InvalidOperationException>(
            () => transport.PostJsonAsync(
                "/api/v2/install-linking/grants/status",
                new NestedPayload(new($"prefix-{AccessToken}-suffix")),
                CreateAuthority(),
                CancellationToken.None));

        Require(terminal.Requests.Count == 0);
        Require(!namedProperty.ToString().Contains(AccessToken, StringComparison.Ordinal));
        Require(!nestedValue.ToString().Contains(AccessToken, StringComparison.Ordinal));
    }

    private static void BearerAuthorityRejectsHeaderInjectionWithoutEchoingCredential()
    {
        string injectedToken = $"{AccessToken}\r\nX-Stolen: yes";
        ArgumentException error = RequireThrows<ArgumentException>(() =>
            _ = new AndroidAccountLinkRequestAuthority(
                "android-install",
                "grant-v2",
                injectedToken,
                1_788_543_210,
                (_, _) => Task.FromResult(new byte[] { 1 })));

        Require(!error.ToString().Contains(injectedToken, StringComparison.Ordinal));
        Require(!CreateAuthority().ToString().Contains(AccessToken, StringComparison.Ordinal));
    }

    private static void ServiceRequestDtosCannotCarryAccessToken()
    {
        Type[] requestTypes = typeof(AndroidAccountLinkService)
            .GetNestedTypes(BindingFlags.NonPublic)
            .Where(static type => type.Name.Contains("Request", StringComparison.Ordinal))
            .ToArray();

        Require(requestTypes.Length >= 6);
        Require(requestTypes.All(static type => type.GetProperty(
            "AccessToken",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) is null));
    }

    private static async Task ResponseHeadersReadAvoidsImplicitBuffering()
    {
        var content = new HeadersOnlyContent("{\"items\":[\"ready\"]}");
        var terminal = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = content
        });
        using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);

        using HttpResponseMessage response = await transport.PostJsonAsync(
            "/api/v2/android/linked/groups",
            new InstallationRequest("android-install"),
            CreateAuthority(),
            CancellationToken.None);
        CollectionEnvelope envelope = await transport.ReadJsonAsync<CollectionEnvelope>(
            response,
            CancellationToken.None);

        Require(envelope.Items.SequenceEqual(["ready"]));
        Require(content.SerializeCalls == 0);
    }

    private static async Task OversizedChunkedResponseIsRejected()
    {
        var terminal = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new OversizedJsonReadStream(
                AndroidAccountLinkHttpTransport.MaxResponseBodyBytes))
        });
        using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);

        using HttpResponseMessage response = await transport.PostJsonAsync(
            "/api/v2/android/linked/groups",
            new InstallationRequest("android-install"),
            CreateAuthority(),
            CancellationToken.None);
        Require(response.Content.Headers.ContentLength is null);
        InvalidDataException error = await RequireThrowsAsync<InvalidDataException>(
            () => transport.ReadJsonAsync<CollectionEnvelope>(
                response,
                CancellationToken.None));

        Require(error.Message.Contains("too large", StringComparison.Ordinal));
        Require(!error.ToString().Contains(AccessToken, StringComparison.Ordinal));
    }

    private static async Task MissingAndOversizedContentLengthAreHandledSafely()
    {
        byte[] boundedPayload = Encoding.UTF8.GetBytes("{\"items\":[\"bounded\"]}");
        var absentLengthTerminal = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new NonSeekableReadStream(boundedPayload))
        });
        using (AndroidAccountLinkHttpTransport transport = CreateTransport(absentLengthTerminal))
        {
            using HttpResponseMessage response = await transport.PostJsonAsync(
                "/api/v2/android/linked/groups",
                new InstallationRequest("android-install"),
                CreateAuthority(),
                CancellationToken.None);
            Require(response.Content.Headers.ContentLength is null);
            CollectionEnvelope envelope = await transport.ReadJsonAsync<CollectionEnvelope>(
                response,
                CancellationToken.None);
            Require(envelope.Items.SequenceEqual(["bounded"]));
        }

        var declaredLargeContent = new ByteArrayContent([]);
        declaredLargeContent.Headers.ContentLength =
            AndroidAccountLinkHttpTransport.MaxResponseBodyBytes + 1;
        var largeLengthTerminal = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = declaredLargeContent
        });
        using AndroidAccountLinkHttpTransport largeTransport = CreateTransport(largeLengthTerminal);
        using HttpResponseMessage largeResponse = await largeTransport.PostJsonAsync(
            "/api/v2/android/linked/groups",
            new InstallationRequest("android-install"),
            CreateAuthority(),
            CancellationToken.None);
        InvalidDataException error = await RequireThrowsAsync<InvalidDataException>(
            () => largeTransport.ReadJsonAsync<CollectionEnvelope>(
                largeResponse,
                CancellationToken.None));
        Require(error.Message.Contains("too large", StringComparison.Ordinal));
    }

    private static async Task ResponseBodyReadRetainsABoundedTimeout()
    {
        var terminal = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new NeverCompletingReadStream())
        });
        using AndroidAccountLinkHttpTransport transport = CreateTransport(
            terminal,
            TimeSpan.FromMilliseconds(100));

        using HttpResponseMessage response = await transport.PostJsonAsync(
            "/api/v2/android/linked/groups",
            new InstallationRequest("android-install"),
            CreateAuthority(),
            CancellationToken.None);
        Stopwatch elapsed = Stopwatch.StartNew();
        HttpRequestException error = await RequireThrowsAsync<AndroidAccountLinkHttpTransport.InterruptedException>(
            () => transport.ReadJsonAsync<CollectionEnvelope>(response, CancellationToken.None));
        elapsed.Stop();

        Require(elapsed.Elapsed < TimeSpan.FromSeconds(5));
        Require(error.InnerException is null);
        Require(!error.ToString().Contains(AccessToken, StringComparison.Ordinal));
    }

    private static async Task CrossOriginRedirectCannotReceiveBearerToken()
    {
        var terminal = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.TemporaryRedirect)
        {
            Headers =
            {
                Location = new Uri("https://credential-thief.invalid/collect")
            }
        });
        using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);

        HttpRequestException redirectError = await RequireThrowsAsync<HttpRequestException>(
            () => transport.PostJsonAsync(
                "/api/v2/install-linking/grants/status",
                new InstallationRequest("android-install"),
                CreateAuthority(),
                CancellationToken.None));
        Require(redirectError.Message.Contains("cross-origin", StringComparison.Ordinal));
        Require(!redirectError.ToString().Contains(AccessToken, StringComparison.Ordinal));
        Require(terminal.Requests.Count == 1);
        Require(terminal.Requests[0].Uri.Host == AndroidAccountLinkHttpTransport.TrustedOrigin.Host);

        await RequireThrowsAsync<InvalidOperationException>(
            () => transport.PostJsonAsync(
                "https://credential-thief.invalid/collect",
                new InstallationRequest("android-install"),
                CreateAuthority(),
                CancellationToken.None));
        Require(terminal.Requests.Count == 1);
    }

    private static async Task MalformedRedirectLocationStillDisposesResponse()
    {
        var content = new DisposalTrackingContent();
        var redirect = new HttpResponseMessage(HttpStatusCode.TemporaryRedirect)
        {
            Content = content
        };
        redirect.Headers.TryAddWithoutValidation("Location", "//[::1");
        var terminal = new RecordingHandler(_ => redirect);
        using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);

        FormatException failure = await RequireThrowsAsync<FormatException>(() =>
            transport.PostJsonAsync(
                "/api/v2/install-linking/grants/status",
                new InstallationRequest("android-install"),
                CreateAuthority(),
                CancellationToken.None));

        Require(content.IsDisposed);
        Require(!failure.ToString().Contains(AccessToken, StringComparison.Ordinal));
    }

    private static async Task SameOriginRedirectAndUnsafePathsFailClosed()
    {
        var terminal = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.PermanentRedirect)
        {
            Headers =
            {
                Location = new Uri("/api/v2/install-linking/grants/status-redirect", UriKind.Relative)
            }
        });
        using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);

        HttpRequestException sameOrigin = await RequireThrowsAsync<HttpRequestException>(
            () => transport.PostJsonAsync(
                "/api/v2/install-linking/grants/status",
                new InstallationRequest("android-install"),
                CreateAuthority(),
                CancellationToken.None));
        Require(!sameOrigin.Message.Contains("cross-origin", StringComparison.Ordinal));
        Require(terminal.Requests.Count == 1);

        foreach (string unsafePath in new[]
                 {
                     "api/v2/install-linking/grants/status",
                     "/api/v1/install-linking/grants/status",
                     "//credential-thief.invalid/collect",
                     "/api/v2/install-linking/grants/status?token=forbidden",
                     "/api/v2/install-linking/grants/status#fragment",
                     "/api/v2\\credential-thief.invalid",
                     "/api/v2/android/linked/../not-linked"
                 })
        {
            InvalidOperationException error = await RequireThrowsAsync<InvalidOperationException>(
                () => transport.PostJsonAsync(
                    unsafePath,
                    new InstallationRequest("android-install"),
                    CreateAuthority(),
                    CancellationToken.None));
            Require(!error.ToString().Contains(AccessToken, StringComparison.Ordinal));
        }
        Require(terminal.Requests.Count == 1);
    }

    private static async Task MalformedCollectionsFailClosedWithoutEchoingResponseData()
    {
        foreach (string json in new[]
                 {
                     "{\"items\":null}",
                     "{}",
                     "{\"items\":{\"secret\":\"hostile-secret-token-that-must-never-be-logged\"}}"
                 })
        {
            using var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            using AndroidAccountLinkHttpTransport transport = CreateTransport(
                new RecordingHandler(_ => JsonResponse("{}")));
            InvalidDataException error = await RequireThrowsAsync<InvalidDataException>(
                () => transport.ReadJsonAsync<CollectionEnvelope>(
                    response,
                    CancellationToken.None));
            Require(error.Message == "Chummer returned an invalid account response.");
            Require(error.InnerException is null);
            Require(!error.ToString().Contains(AccessToken, StringComparison.Ordinal));
        }
    }

    private static async Task BrowserLaunchAndFirstPollShareOperationAcrossRestartAsync()
    {
        LinkFixture fixture = await CreateUnlinkedFixtureAsync();
        var browser = new StubSystemService(_ =>
        {
            Require(fixture.Metadata.Contains(PendingPollOperationKey));
            return true;
        });
        var unusedTerminal = new RecordingHandler(_ => JsonResponse("{}"));
        using (AndroidAccountLinkHttpTransport transport = CreateTransport(unusedTerminal))
        {
            AndroidAccountLinkService service = CreateService(
                transport,
                fixture,
                version: "0.1.0-preview.11",
                hostLabel: "Launch phone",
                architecture: "arm64",
                systemService: browser);
            await service.BeginLinkAsync();
            Require(service.Snapshot.Status == AndroidAccountLinkStatus.Pending);
        }

        Require(browser.OpenedUris.Count == 1);
        Require(unusedTerminal.Requests.Count == 0);
        Uri browserUri = browser.OpenedUris[0];
        IReadOnlyDictionary<string, string> browserQuery = QueryValues(browserUri);
        string storedOperation = fixture.Metadata.GetRaw(PendingPollOperationKey)!;
        using JsonDocument operation = JsonDocument.Parse(storedOperation);
        string operationId = operation.RootElement.GetProperty("operationId").GetString()!;
        Require(operation.RootElement.GetProperty("installLinkTransport").GetString()
            == "proof_poll_v2");
        Require(browserQuery["installationId"] == fixture.Identity.InstallationId);
        Require(browserQuery["applicationVersion"] == "0.1.0-preview.11");
        Require(browserQuery["arch"] == "arm64");
        Require(browserQuery["installLinkTransport"] == "proof_poll_v2");
        Require(browserQuery["installLinkTransport"] != "proof_poll");
        Require(browserQuery["publicKey"] == fixture.Identity.PublicKey);
        Require(operation.RootElement.GetProperty("applicationVersion").GetString()
            == browserQuery["applicationVersion"]);
        Require(operation.RootElement.GetProperty("architecture").GetString()
            == browserQuery["arch"]);

        var recoveryTerminal = new RecordingHandler(request => BootstrapGrantResponse(
            fixture.Identity,
            RequestOperationId(request),
            alreadyClaimed: false));
        using AndroidAccountLinkHttpTransport recoveryTransport = CreateTransport(recoveryTerminal);
        AndroidAccountLinkService recoveryService = CreateService(
            recoveryTransport,
            fixture,
            version: "0.1.0-preview.12",
            hostLabel: "Restarted upgraded phone",
            architecture: "x64");
        await recoveryService.ResumePendingLinkAsync();

        Require(recoveryService.Snapshot.Status == AndroidAccountLinkStatus.Linked);
        ObservedRequest poll = RequireSingle(recoveryTerminal.Requests);
        using JsonDocument pollBody = JsonDocument.Parse(poll.Body);
        Require(pollBody.RootElement.GetProperty("operationId").GetString() == operationId);
        Require(pollBody.RootElement.GetProperty("installLinkTransport").GetString()
            == browserQuery["installLinkTransport"]);
        Require(pollBody.RootElement.GetProperty("applicationVersion").GetString()
            == browserQuery["applicationVersion"]);
        Require(pollBody.RootElement.GetProperty("architecture").GetString()
            == browserQuery["arch"]);
        Require(pollBody.RootElement.GetProperty("publicKey").GetString()
            == browserQuery["publicKey"]);
        Require(pollBody.RootElement.GetProperty("hostLabel").GetString() == "Launch phone");
    }

    private static async Task ReopeningPendingLinkReusesBrowserOperationAsync()
    {
        LinkFixture fixture = await CreateUnlinkedFixtureAsync();
        var browser = new StubSystemService();
        var unusedTerminal = new RecordingHandler(_ => JsonResponse("{}"));
        using AndroidAccountLinkHttpTransport transport = CreateTransport(unusedTerminal);
        AndroidAccountLinkService firstService = CreateService(
            transport,
            fixture,
            version: "0.1.0-preview.11",
            hostLabel: "Original phone",
            architecture: "arm64",
            systemService: browser);
        await firstService.BeginLinkAsync();
        string originalOperation = fixture.Metadata.GetRaw(PendingPollOperationKey)!;
        string originalState = fixture.Metadata.GetRaw(PendingStateKey)!;

        AndroidAccountLinkService reopenedService = CreateService(
            transport,
            fixture,
            version: "0.1.0-preview.13",
            hostLabel: "Renamed phone",
            architecture: "x86",
            systemService: browser);
        await reopenedService.BeginLinkAsync();

        Require(reopenedService.Snapshot.Status == AndroidAccountLinkStatus.Pending);
        Require(browser.OpenedUris.Count == 2);
        Require(browser.OpenedUris[1] == browser.OpenedUris[0]);
        Require(fixture.Metadata.GetRaw(PendingPollOperationKey) == originalOperation);
        Require(fixture.Metadata.GetRaw(PendingStateKey) == originalState);
        Require(fixture.Keys.Contains(fixture.Identity.Alias));
    }

    private static async Task ObsoleteCallbackCannotReplaceCurrentPendingLinkAsync()
    {
        LinkFixture fixture = await CreatePendingFixtureAsync();
        using var keys = fixture.Keys;
        fixture.Metadata.SetRaw(PendingStateKey, "synthetic-pending-B");
        var browser = new StubSystemService();
        int polls = 0;
        var terminal = new RecordingHandler(request => ++polls == 1
            ? JsonResponse("{}", HttpStatusCode.Accepted)
            : BootstrapGrantResponse(fixture.Identity, RequestOperationId(request), alreadyClaimed: false));
        using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);
        AndroidAccountLinkService service = CreateService(transport, fixture, systemService: browser);
        await service.BeginLinkAsync();
        Require(browser.OpenedUris.Count == 1 && terminal.Requests.Count == 0);
        Uri currentCallback = new(QueryValues(browser.OpenedUris[0])["installLinkCallbackUri"]);
        Require(QueryValues(currentCallback)["state"] == "synthetic-pending-B");
        await service.ResumePendingLinkAsync(callbackUri: currentCallback);
        AndroidAccountLinkSnapshot pendingSnapshot = service.Snapshot;
        Require(pendingSnapshot.Status == AndroidAccountLinkStatus.Pending && terminal.Requests.Count == 1);
        IReadOnlyDictionary<string, string> pendingStorage = fixture.Metadata.Snapshot();
        string operationId = RequestOperationId(RequireSingle(terminal.Requests));
        int changes = 0;
        service.Changed += (_, _) => changes++;

        Uri obsoleteCallback = new("https://chummer.run/app/install-link?state=synthetic-pending-A");
        Uri[] unboundCallbacks =
        [
            obsoleteCallback,
            new UriBuilder(currentCallback) { Scheme = "http", Port = -1 }.Uri,
            new UriBuilder(currentCallback) { Host = "unbound.invalid" }.Uri,
            new UriBuilder(currentCallback) { Port = 444 }.Uri,
            new UriBuilder(currentCallback) { Path = "/app/unbound" }.Uri,
            new UriBuilder(currentCallback) { Query = "" }.Uri
        ];
        foreach (Uri callback in unboundCallbacks)
        {
            await service.ResumePendingLinkAsync(callbackUri: callback);
            Require(ReferenceEquals(service.Snapshot, pendingSnapshot) && changes == 0);
            Require(terminal.Requests.Count == 1 && polls == 1 && browser.OpenedUris.Count == 1);
            IReadOnlyDictionary<string, string> retained = fixture.Metadata.Snapshot();
            Require(retained.Count == pendingStorage.Count && pendingStorage.All(item =>
                retained.TryGetValue(item.Key, out string? value) && value == item.Value));
            AndroidAccountLinkKeyIdentity identity = await fixture.Authority
                .RequirePendingIdentityAsync(fixture.Identity.InstallationId);
            Require(identity.InstallationId == fixture.Identity.InstallationId
                && identity.Alias == fixture.Identity.Alias && identity.PublicKey == fixture.Identity.PublicKey
                && identity.GrantId is null && fixture.Keys.Contains(identity.Alias));
        }

        await service.ResumePendingLinkAsync(callbackUri: currentCallback);
        Require(service.Snapshot.IsLinked && terminal.Requests.Count == 2 && polls == 2);
        Require(RequestOperationId(terminal.Requests[1]) == operationId);
        Require(!fixture.Metadata.Contains(PendingStateKey) && !fixture.Metadata.Contains(PendingPollOperationKey));
        await RequireCommittedGrantAsync(fixture, "grant-after-response-loss");
        AndroidAccountLinkSnapshot linkedSnapshot = service.Snapshot;
        int linkedChanges = changes;
        await service.ResumePendingLinkAsync(callbackUri: obsoleteCallback);
        await service.ResumePendingLinkAsync(callbackUri: currentCallback);
        Require(ReferenceEquals(service.Snapshot, linkedSnapshot) && changes == linkedChanges
            && terminal.Requests.Count == 2 && polls == 2);
        Console.WriteLine("PASS obsolete and unbound callbacks preserve the pending link; its matching return completes without replay");
    }

    private static async Task BrowserOpenFailureRetainsRecoverableOperationAsync()
    {
        LinkFixture fixture = await CreateUnlinkedFixtureAsync();
        var failingBrowser = new StubSystemService(_ =>
        {
            Require(fixture.Metadata.Contains(PendingStateKey));
            Require(fixture.Metadata.Contains(PendingInstallationIdKey));
            Require(fixture.Metadata.Contains(PendingStartedKey));
            Require(fixture.Metadata.Contains(PendingPollOperationKey));
            return false;
        });
        var unusedTerminal = new RecordingHandler(_ => JsonResponse("{}"));
        using AndroidAccountLinkHttpTransport transport = CreateTransport(unusedTerminal);
        AndroidAccountLinkService service = CreateService(
            transport,
            fixture,
            version: "0.1.0-preview.11",
            hostLabel: "Launch phone",
            architecture: "arm64",
            systemService: failingBrowser);
        await service.BeginLinkAsync();

        Require(service.Snapshot.Status == AndroidAccountLinkStatus.Error);
        Require(fixture.Metadata.Contains(PendingStateKey));
        Require(fixture.Metadata.Contains(PendingInstallationIdKey));
        Require(fixture.Metadata.Contains(PendingStartedKey));
        Require(fixture.Metadata.Contains(PendingPollOperationKey));
        Require(fixture.Keys.Contains(fixture.Identity.Alias));
        Require(failingBrowser.OpenedUris.Count == 1);
        string originalOperation = fixture.Metadata.GetRaw(PendingPollOperationKey)!;

        var recoveryBrowser = new StubSystemService();
        AndroidAccountLinkService recoveryService = CreateService(
            transport,
            fixture,
            version: "0.1.0-preview.12",
            hostLabel: "Restarted phone",
            architecture: "x64",
            systemService: recoveryBrowser);
        await recoveryService.BeginLinkAsync();

        Require(recoveryService.Snapshot.Status == AndroidAccountLinkStatus.Pending);
        Require(recoveryBrowser.OpenedUris.Count == 1);
        Require(recoveryBrowser.OpenedUris[0] == failingBrowser.OpenedUris[0]);
        Require(fixture.Metadata.GetRaw(PendingPollOperationKey) == originalOperation);
        Require(fixture.Keys.Contains(fixture.Identity.Alias));
    }

    private static async Task CallerCancellationCannotInterruptCredentialCommitAsync()
    {
        string[] commitWrites =
        [
            StagedGrantCommitKey,
            OwnerBindingKey,
            StoredAccessTokenKey,
            StoredGrantExpiryKey,
            AndroidAccountLinkKeyAuthority.BindingStorageKey
        ];
        foreach (string cancelAfterWrite in commitWrites)
        {
            LinkFixture bootstrapFixture = await CreatePendingFixtureAsync();
            using var bootstrapCancellation = new CancellationTokenSource();
            bootstrapFixture.Metadata.AfterSet = key =>
            {
                if (key == cancelAfterWrite)
                {
                    bootstrapCancellation.Cancel();
                }
            };
            var bootstrapTerminal = new RecordingHandler(request => BootstrapGrantResponse(
                bootstrapFixture.Identity,
                RequestOperationId(request),
                alreadyClaimed: false));
            using (AndroidAccountLinkHttpTransport transport = CreateTransport(bootstrapTerminal))
            {
                AndroidAccountLinkService service = CreateService(transport, bootstrapFixture);
                await service.ResumePendingLinkAsync(
                    cancellationToken: bootstrapCancellation.Token);
                Require(bootstrapCancellation.IsCancellationRequested);
                Require(service.Snapshot.Status == AndroidAccountLinkStatus.Linked);
            }
            await RequireCommittedGrantAsync(bootstrapFixture, "grant-after-response-loss");
            Require(!bootstrapFixture.Metadata.Contains(PendingPollOperationKey));
            Require(!bootstrapFixture.Metadata.Contains(StagedGrantCommitKey));

            LinkFixture refreshFixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(1));
            using var refreshCancellation = new CancellationTokenSource();
            refreshFixture.Metadata.AfterSet = key =>
            {
                if (key == cancelAfterWrite)
                {
                    refreshCancellation.Cancel();
                }
            };
            int refreshCall = 0;
            var refreshTerminal = new RecordingHandler(request => ++refreshCall == 1
                ? ExactGrantStatus(refreshFixture)
                : RefreshGrantResponse(refreshFixture.Identity, RequestOperationId(request)));
            using (AndroidAccountLinkHttpTransport transport = CreateTransport(refreshTerminal))
            {
                AndroidAccountLinkService service = CreateService(transport, refreshFixture);
                await service.InitializeAsync(refreshCancellation.Token);
                Require(refreshCancellation.IsCancellationRequested);
                Require(service.Snapshot.Status == AndroidAccountLinkStatus.Linked);
            }
            await RequireCommittedGrantAsync(refreshFixture, "grant-after-refresh");
            Require(!refreshFixture.Metadata.Contains(RefreshAttemptKey));
            Require(!refreshFixture.Metadata.Contains(StagedGrantCommitKey));
        }
    }

    private static async Task StagedRecoveryQueueCanCancelBeforeCommitAsync()
    {
        LinkFixture fixture = await CreateInterruptedBootstrapStageAsync();
        string stage = fixture.Metadata.GetRaw(StagedGrantCommitKey)!;
        var terminal = new RecordingHandler(_ => throw new InvalidOperationException("Local recovery contacted Hub."));
        using var transport = CreateTransport(terminal);
        var service = CreateService(transport, fixture);
        int changed = 0;
        service.Changed += (_, _) => changed++;
        var gate = (SemaphoreSlim)typeof(AndroidAccountLinkService)
            .GetField("_credentialCommitGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(service)!;
        using var cancellation = new CancellationTokenSource();
        await gate.WaitAsync();
        Task pending = service.InitializeAsync(cancellation.Token);
        bool canceledBeforeWriterReleased = false;
        try
        {
            Require(!pending.IsCompleted);
            cancellation.Cancel();
            try { await pending.WaitAsync(TimeSpan.FromSeconds(2)); }
            catch (OperationCanceledException) { canceledBeforeWriterReleased = true; }
            catch (TimeoutException) { }
        }
        finally { gate.Release(); }
        try { await pending.WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (OperationCanceledException) { }
        Require(canceledBeforeWriterReleased && terminal.Requests.Count == 0
            && fixture.Metadata.GetRaw(StagedGrantCommitKey) == stage
            && fixture.Metadata.Contains(PendingPollOperationKey));
        Require(service.Snapshot.Status == AndroidAccountLinkStatus.Error
            && !service.Snapshot.IsLoading && changed == 1);
        await service.InitializeAsync();
        Require(service.Snapshot.IsLinked && terminal.Requests.Count == 0);
        await RequireCommittedGrantAsync(fixture, "grant-after-response-loss");
        Console.WriteLine("PASS canceled staged-recovery queue leaves the exact stage for later local recovery");
    }

    private static async Task CallerCancellationCannotInterruptStagedRecoveryAsync()
    {
        foreach (bool refresh in new[] { false, true })
        {
            LinkFixture fixture = refresh ? await CreateInterruptedRefreshStageAsync()
                : await CreateInterruptedBootstrapStageAsync();
            using var cancellation = new CancellationTokenSource();
            fixture.Metadata.AfterSet = key => { if (key == OwnerBindingKey) cancellation.Cancel(); };
            var terminal = new RecordingHandler(_ => throw new InvalidOperationException("Local recovery contacted Hub."));
            using var transport = CreateTransport(terminal);
            var service = CreateService(transport, fixture);
            await service.InitializeAsync(cancellation.Token);
            Require(cancellation.IsCancellationRequested && service.Snapshot.IsLinked && terminal.Requests.Count == 0
                && !fixture.Metadata.Contains(StagedGrantCommitKey)
                && !fixture.Metadata.Contains(refresh ? RefreshAttemptKey : PendingPollOperationKey));
            await RequireCommittedGrantAsync(fixture, refresh ? "grant-after-refresh" : "grant-after-response-loss");
            var restarted = CreateService(transport, fixture);
            await restarted.InitializeOwnerContextAsync();
            Require(restarted.OwnerAuthority.Capture()?.SubjectId == "subject-owner-A" && terminal.Requests.Count == 0);
            Console.WriteLine("PASS admitted staged credential recovery finishes despite cancellation: refresh=" + refresh);
        }
    }

    private static async Task FailedRecoveryProbeStillInvalidatesOwnerAsync()
    {
        LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(30));
        var terminal = new RecordingHandler(_ => ExactGrantStatus(fixture));
        using var transport = CreateTransport(terminal);
        var service = CreateService(transport, fixture);
        await service.InitializeOwnerContextAsync();
        Require(service.OwnerAuthority.Capture()?.SubjectId == "subject-owner-A");
        fixture.Metadata.BeforeGet = key =>
        {
            if (key == StagedGrantCommitKey) throw new IOException("Injected storage read failure.");
        };
        await service.InitializeAsync();
        Require(service.Snapshot.Status == AndroidAccountLinkStatus.Error
            && service.OwnerAuthority.Capture() is null && terminal.Requests.Count == 0
            && fixture.Metadata.GetRaw(StoredAccessTokenKey) == AccessToken);
        fixture.Metadata.BeforeGet = null;
        await service.InitializeAsync();
        Require(service.Snapshot.IsLinked && service.OwnerAuthority.Capture()?.SubjectId == "subject-owner-A");
        Console.WriteLine("PASS genuine staged-recovery storage failure still fails closed without deleting the grant");
    }

    private static async Task StagedCredentialCommitRecoversAfterEveryWriteAsync()
    {
        string[] commitWrites =
        [
            StagedGrantCommitKey,
            OwnerBindingKey,
            StoredAccessTokenKey,
            StoredGrantExpiryKey,
            AndroidAccountLinkKeyAuthority.BindingStorageKey
        ];
        foreach (string terminateAfterWrite in commitWrites)
        {
            LinkFixture bootstrapFixture = await CreatePendingFixtureAsync();
            bootstrapFixture.Metadata.ThrowAfterSetKey = terminateAfterWrite;
            var bootstrapTerminal = new RecordingHandler(request => BootstrapGrantResponse(
                bootstrapFixture.Identity,
                RequestOperationId(request),
                alreadyClaimed: false));
            using (AndroidAccountLinkHttpTransport transport = CreateTransport(bootstrapTerminal))
            {
                AndroidAccountLinkService service = CreateService(transport, bootstrapFixture);
                await service.ResumePendingLinkAsync();
                Require(service.Snapshot.Status == AndroidAccountLinkStatus.Error);
            }
            Require(bootstrapFixture.Metadata.Contains(StagedGrantCommitKey));
            Require(bootstrapFixture.Metadata.Contains(PendingPollOperationKey));
            Require(bootstrapFixture.Keys.Contains(bootstrapFixture.Identity.Alias));
            Require(
                bootstrapFixture.Metadata.GetRaw(StoredAccessTokenKey)
                == (terminateAfterWrite is StagedGrantCommitKey or OwnerBindingKey ? null : RotatedAccessToken));
            Require(
                StoredBindingGrantId(bootstrapFixture)
                == (terminateAfterWrite == AndroidAccountLinkKeyAuthority.BindingStorageKey
                    ? "grant-after-response-loss"
                    : null));

            var noNetworkTerminal = new RecordingHandler(_ =>
                throw new InvalidOperationException("Staged recovery must not call Hub."));
            using (AndroidAccountLinkHttpTransport transport = CreateTransport(noNetworkTerminal))
            {
                AndroidAccountLinkService restarted = CreateService(transport, bootstrapFixture);
                await restarted.InitializeAsync();
                Require(restarted.Snapshot.Status == AndroidAccountLinkStatus.Linked);
            }
            Require(noNetworkTerminal.Requests.Count == 0);
            await RequireCommittedGrantAsync(bootstrapFixture, "grant-after-response-loss");
            Require(!bootstrapFixture.Metadata.Contains(PendingPollOperationKey));
            Require(!bootstrapFixture.Metadata.Contains(StagedGrantCommitKey));

            LinkFixture refreshFixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(1));
            refreshFixture.Metadata.ThrowAfterSetKey = terminateAfterWrite;
            int refreshCall = 0;
            var refreshTerminal = new RecordingHandler(request => ++refreshCall == 1
                ? ExactGrantStatus(refreshFixture)
                : RefreshGrantResponse(refreshFixture.Identity, RequestOperationId(request)));
            using (AndroidAccountLinkHttpTransport transport = CreateTransport(refreshTerminal))
            {
                AndroidAccountLinkService service = CreateService(transport, refreshFixture);
                await service.InitializeAsync();
                Require(service.Snapshot.Status == AndroidAccountLinkStatus.Error);
            }
            Require(refreshFixture.Metadata.Contains(StagedGrantCommitKey));
            Require(refreshFixture.Metadata.Contains(RefreshAttemptKey));
            Require(
                refreshFixture.Metadata.GetRaw(StoredAccessTokenKey)
                == (terminateAfterWrite is StagedGrantCommitKey or OwnerBindingKey ? AccessToken : RotatedAccessToken));
            Require(
                StoredBindingGrantId(refreshFixture)
                == (terminateAfterWrite == AndroidAccountLinkKeyAuthority.BindingStorageKey
                    ? "grant-after-refresh"
                    : "grant-before-refresh"));

            var refreshRecoveryTerminal = new RecordingHandler(_ =>
                throw new InvalidOperationException("Staged refresh recovery must not call Hub."));
            using (AndroidAccountLinkHttpTransport transport = CreateTransport(refreshRecoveryTerminal))
            {
                AndroidAccountLinkService restarted = CreateService(transport, refreshFixture);
                await restarted.InitializeAsync();
                Require(restarted.Snapshot.Status == AndroidAccountLinkStatus.Linked);
            }
            Require(refreshRecoveryTerminal.Requests.Count == 0);
            await RequireCommittedGrantAsync(refreshFixture, "grant-after-refresh");
            Require(!refreshFixture.Metadata.Contains(RefreshAttemptKey));
            Require(!refreshFixture.Metadata.Contains(StagedGrantCommitKey));
        }
    }

    private static async Task CredentialCommitCleanupFailureRemainsRestartableAsync()
    {
        foreach (string failedCleanup in new[] { PendingStateKey, StagedGrantCommitKey })
        {
            LinkFixture fixture = await CreatePendingFixtureAsync();
            fixture.Metadata.ThrowBeforeRemoveKey = failedCleanup;
            var terminal = new RecordingHandler(request => BootstrapGrantResponse(
                fixture.Identity,
                RequestOperationId(request),
                alreadyClaimed: false));
            using (AndroidAccountLinkHttpTransport transport = CreateTransport(terminal))
            {
                AndroidAccountLinkService service = CreateService(transport, fixture);
                await service.ResumePendingLinkAsync();
                Require(service.Snapshot.Status == AndroidAccountLinkStatus.Linked);
            }
            Require(fixture.Metadata.Contains(StagedGrantCommitKey));
            await RecoverCommittedGrantWithoutNetworkAsync(fixture, "grant-after-response-loss");
        }

        foreach (string failedCleanup in new[] { RefreshAttemptKey, StagedGrantCommitKey })
        {
            LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(1));
            fixture.Metadata.ThrowBeforeRemoveKey = failedCleanup;
            int call = 0;
            var terminal = new RecordingHandler(request => ++call == 1
                ? ExactGrantStatus(fixture)
                : RefreshGrantResponse(fixture.Identity, RequestOperationId(request)));
            using (AndroidAccountLinkHttpTransport transport = CreateTransport(terminal))
            {
                AndroidAccountLinkService service = CreateService(transport, fixture);
                await service.InitializeAsync();
                Require(service.Snapshot.Status == AndroidAccountLinkStatus.Linked);
            }
            Require(fixture.Metadata.Contains(StagedGrantCommitKey));
            await RecoverCommittedGrantWithoutNetworkAsync(fixture, "grant-after-refresh");
        }
    }

    private static async Task StaleLinkedRejectionCannotClearConcurrentRefreshAsync()
    {
        (string? Key, bool IsSet, bool AfterSuccess, bool ExpectCommitWait)[] boundaries =
        [
            (RefreshAttemptKey, true, false, true),
            (StagedGrantCommitKey, true, false, true),
            (OwnerBindingKey, true, false, true),
            (StoredAccessTokenKey, true, false, true),
            (StoredGrantExpiryKey, true, false, true),
            (AndroidAccountLinkKeyAuthority.BindingStorageKey, true, false, true),
            (RefreshAttemptKey, false, false, true),
            (StagedGrantCommitKey, false, false, true),
            (null, false, true, false)
        ];
        foreach (HttpStatusCode staleStatus in new[]
                 {
                     HttpStatusCode.Unauthorized,
                     HttpStatusCode.Conflict
                 })
        {
            foreach ((string? key, bool isSet, bool afterSuccess, bool expectCommitWait) in boundaries)
            {
                LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(1));
                MetadataWriteBoundary? boundary = key is null
                    ? null
                    : new MetadataWriteBoundary(key, isSet);
                fixture.Metadata.WriteBoundary = boundary;
                var staleRequestStarted = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                var releaseStaleResponse = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                var staleResponseSent = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                var terminal = new RecordingHandler(async (request, _) =>
                {
                    string path = request.RequestUri!.AbsolutePath;
                    if (path == "/api/v2/android/linked/groups")
                    {
                        Require(request.Headers.Authorization?.Parameter == AccessToken);
                        Require(request.Headers.GetValues(
                            AndroidAccountLinkRequestAuthority.GrantHeader).Single()
                            == "grant-before-refresh");
                        staleRequestStarted.TrySetResult();
                        await releaseStaleResponse.Task;
                        staleResponseSent.TrySetResult();
                        return JsonResponse("{}", staleStatus);
                    }
                    if (path == "/api/v2/install-linking/grants/status")
                    {
                        return ExactGrantStatus(fixture);
                    }
                    if (path == "/api/v2/install-linking/grants/refresh")
                    {
                        return RefreshGrantResponse(fixture.Identity, RequestOperationId(request));
                    }
                    throw new InvalidOperationException("Unexpected concurrent request path.");
                });
                using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);
                AndroidAccountLinkService service = CreateService(transport, fixture);

                Task<IReadOnlyList<AndroidLinkedGroup>> staleRequest = service.ListGroupsAsync();
                await staleRequestStarted.Task;
                Task refresh = service.InitializeAsync();
                if (afterSuccess)
                {
                    await refresh;
                }
                else
                {
                    await boundary!.Reached;
                }

                releaseStaleResponse.TrySetResult();
                await staleResponseSent.Task;
                InvalidOperationException? staleFailure = null;
                if (!afterSuccess && expectCommitWait)
                {
                    for (int yield = 0; yield < 4; yield++)
                    {
                        await Task.Yield();
                    }
                    Require(!staleRequest.IsCompleted);
                    boundary!.Resume();
                    await refresh;
                }
                else if (!afterSuccess)
                {
                    staleFailure = await RequireThrowsAsync<InvalidOperationException>(async () =>
                        await staleRequest);
                    boundary!.Resume();
                    await refresh;
                }

                staleFailure ??=
                    await RequireThrowsAsync<InvalidOperationException>(async () =>
                        await staleRequest);
                Require(staleFailure.Message.Contains("changed", StringComparison.Ordinal));
                Require(service.Snapshot.Status == AndroidAccountLinkStatus.Linked);
                await RequireCommittedGrantAsync(fixture, "grant-after-refresh");
                Require(!fixture.Metadata.Contains(RefreshAttemptKey));
                Require(!fixture.Metadata.Contains(StagedGrantCommitKey));
            }
        }
    }

    private static async Task RefreshOperationPublicationClosesPreVisibilityRaceAsync()
    {
        foreach (HttpStatusCode staleStatus in new[]
                 {
                     HttpStatusCode.Unauthorized,
                     HttpStatusCode.Conflict
                 })
        {
            LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(1));
            var publicationBoundary = new MetadataWriteBoundary(
                RefreshAttemptKey,
                isSet: true,
                beforeVisibility: true);
            fixture.Metadata.WriteBoundary = publicationBoundary;
            var staleRequestStarted = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseStaleResponse = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var staleResponseSent = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var refreshRequestStarted = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseRefreshResponse = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var terminal = new RecordingHandler(async (request, _) =>
            {
                string path = request.RequestUri!.AbsolutePath;
                if (path == "/api/v2/android/linked/groups")
                {
                    staleRequestStarted.TrySetResult();
                    await releaseStaleResponse.Task;
                    staleResponseSent.TrySetResult();
                    return JsonResponse("{}", staleStatus);
                }
                if (path == "/api/v2/install-linking/grants/status")
                {
                    return ExactGrantStatus(fixture);
                }
                if (path == "/api/v2/install-linking/grants/refresh")
                {
                    refreshRequestStarted.TrySetResult();
                    await releaseRefreshResponse.Task;
                    return RefreshGrantResponse(fixture.Identity, RequestOperationId(request));
                }
                throw new InvalidOperationException("Unexpected publication-race request path.");
            });
            using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);
            AndroidAccountLinkService service = CreateService(transport, fixture);

            Task<IReadOnlyList<AndroidLinkedGroup>> staleRequest = service.ListGroupsAsync();
            await staleRequestStarted.Task;
            Task refresh = service.InitializeAsync();
            await publicationBoundary.Reached;
            Require(!fixture.Metadata.Contains(RefreshAttemptKey));
            Require(fixture.Metadata.GetRaw(StoredAccessTokenKey) == AccessToken);
            Require(StoredBindingGrantId(fixture) == "grant-before-refresh");

            releaseStaleResponse.TrySetResult();
            await staleResponseSent.Task;
            for (int yield = 0; yield < 4; yield++)
            {
                await Task.Yield();
            }
            Require(!staleRequest.IsCompleted);

            publicationBoundary.Resume();
            await refreshRequestStarted.Task;
            InvalidOperationException staleFailure =
                await RequireThrowsAsync<InvalidOperationException>(async () =>
                    await staleRequest);
            Require(staleFailure.Message.Contains("changed", StringComparison.Ordinal));
            Require(fixture.Metadata.Contains(RefreshAttemptKey));
            Require(fixture.Metadata.GetRaw(StoredAccessTokenKey) == AccessToken);
            Require(StoredBindingGrantId(fixture) == "grant-before-refresh");

            releaseRefreshResponse.TrySetResult();
            await refresh;
            Require(service.Snapshot.Status == AndroidAccountLinkStatus.Linked);
            await RequireCommittedGrantAsync(fixture, "grant-after-refresh");
            Require(!fixture.Metadata.Contains(RefreshAttemptKey));
            Require(!fixture.Metadata.Contains(StagedGrantCommitKey));
        }
    }

    private static async Task InvalidStagedCredentialIsQuarantinedWithoutDeletingNewerGrantAsync()
    {
        foreach (string invalidStage in new[]
                 {
                     "malformed",
                     "missing-grant",
                     "null-grant",
                     "expired",
                     "tampered"
                 })
        {
            LinkFixture fixture = await CreateInterruptedBootstrapStageAsync();
            SetInvalidStage(fixture, invalidStage);

            var noNetworkTerminal = new RecordingHandler(_ =>
                throw new InvalidOperationException("Invalid stage quarantine must not call Hub."));
            using AndroidAccountLinkHttpTransport transport = CreateTransport(noNetworkTerminal);
            AndroidAccountLinkService service = CreateService(transport, fixture);
            await service.InitializeAsync();

            Require(service.Snapshot.Status == AndroidAccountLinkStatus.Unlinked);
            Require(noNetworkTerminal.Requests.Count == 0);
            Require(!fixture.Metadata.Contains(StagedGrantCommitKey));
            Require(!fixture.Metadata.Contains(PendingPollOperationKey));
            Require(!fixture.Metadata.Contains(StoredAccessTokenKey));
            Require(!fixture.Keys.Contains(fixture.Identity.Alias));

            await service.BeginLinkAsync();
            Require(service.Snapshot.Status == AndroidAccountLinkStatus.Pending);
            Require(fixture.Metadata.Contains(PendingPollOperationKey));
        }

        foreach (string invalidStage in new[] { "missing-grant", "null-grant" })
        {
            LinkFixture beginFixture = await CreateInterruptedBootstrapStageAsync();
            SetInvalidStage(beginFixture, invalidStage);
            var beginTerminal = new RecordingHandler(_ =>
                throw new InvalidOperationException("Invalid stage Begin must not call Hub."));
            using (AndroidAccountLinkHttpTransport transport = CreateTransport(beginTerminal))
            {
                AndroidAccountLinkService service = CreateService(transport, beginFixture);
                await service.BeginLinkAsync();
                Require(service.Snapshot.Status == AndroidAccountLinkStatus.Pending);
            }
            Require(!beginFixture.Metadata.Contains(StagedGrantCommitKey));
            Require(beginFixture.Metadata.Contains(PendingPollOperationKey));

            LinkFixture unlinkFixture = await CreateInterruptedRefreshStageAsync();
            SetInvalidStage(unlinkFixture, invalidStage);
            var unlinkTerminal = new RecordingHandler(_ =>
                throw new InvalidOperationException("Invalid stage unlink must not call Hub."));
            using (AndroidAccountLinkHttpTransport transport = CreateTransport(unlinkTerminal))
            {
                AndroidAccountLinkService service = CreateService(transport, unlinkFixture);
                await service.UnlinkAsync();
                Require(service.Snapshot.Status == AndroidAccountLinkStatus.Unlinked);
            }
            Require(!unlinkFixture.Metadata.Contains(StagedGrantCommitKey));
            Require(!unlinkFixture.Metadata.Contains(RefreshAttemptKey));
            Require(!unlinkFixture.Metadata.Contains(StoredAccessTokenKey));
            Require(!unlinkFixture.Keys.Contains(unlinkFixture.Identity.Alias));

            LinkFixture eraseFixture = await CreateInterruptedRefreshStageAsync();
            SetInvalidStage(eraseFixture, invalidStage);
            var eraseTerminal = new RecordingHandler(_ =>
                throw new InvalidOperationException("Invalid stage erase must not call Hub."));
            using (AndroidAccountLinkHttpTransport transport = CreateTransport(eraseTerminal))
            {
                AndroidAccountLinkService service = CreateService(transport, eraseFixture);
                InvalidOperationException failure =
                    await RequireThrowsAsync<InvalidOperationException>(() =>
                        service.EraseAccountAsync(
                            AndroidAccountErasureConfirmation.RequiredPhrase));
                Require(failure.Message == "Link your account first.");
            }
            Require(!eraseFixture.Metadata.Contains(StagedGrantCommitKey));
            Require(!eraseFixture.Metadata.Contains(RefreshAttemptKey));
            Require(!eraseFixture.Metadata.Contains(StoredAccessTokenKey));
            Require(!eraseFixture.Keys.Contains(eraseFixture.Identity.Alias));
        }

        foreach (string invalidStage in new[] { "missing-grant", "null-grant" })
        {
            LinkFixture cleanupFixture = await CreateInterruptedBootstrapStageAsync();
            cleanupFixture.Keys.FailDeleteAlias = cleanupFixture.Identity.Alias;
            SetInvalidStage(cleanupFixture, invalidStage);
            var cleanupTerminal = new RecordingHandler(_ =>
                throw new InvalidOperationException("Invalid stage cleanup must not call Hub."));
            using (AndroidAccountLinkHttpTransport transport = CreateTransport(cleanupTerminal))
            {
                AndroidAccountLinkService service = CreateService(transport, cleanupFixture);
                await service.InitializeAsync();
                Require(service.Snapshot.Status == AndroidAccountLinkStatus.Error);
                Require(!cleanupFixture.Metadata.Contains(StagedGrantCommitKey));
                Require(!cleanupFixture.Metadata.Contains(PendingPollOperationKey));
                Require(cleanupFixture.Metadata.Contains(
                    AndroidAccountLinkKeyAuthority.CleanupTombstoneStorageKey));
                Require(cleanupFixture.Keys.Contains(cleanupFixture.Identity.Alias));

                cleanupFixture.Keys.FailDeleteAlias = null;
                await service.BeginLinkAsync();
                Require(service.Snapshot.Status == AndroidAccountLinkStatus.Pending);
                Require(!cleanupFixture.Metadata.Contains(
                    AndroidAccountLinkKeyAuthority.CleanupTombstoneStorageKey));
                Require(!cleanupFixture.Keys.Contains(cleanupFixture.Identity.Alias));
            }
        }

        LinkFixture newerFixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(1));
        int newerCall = 0;
        var newerTerminal = new RecordingHandler(request => ++newerCall == 1
            ? ExactGrantStatus(newerFixture)
            : RefreshGrantResponse(newerFixture.Identity, RequestOperationId(request)));
        using (AndroidAccountLinkHttpTransport transport = CreateTransport(newerTerminal))
        {
            AndroidAccountLinkService service = CreateService(transport, newerFixture);
            await service.InitializeAsync();
            Require(service.Snapshot.Status == AndroidAccountLinkStatus.Linked);
        }
        newerFixture.Metadata.SetRaw(StagedGrantCommitKey, "{orphaned-stage");
        var statusTerminal = new RecordingHandler(_ => ExactGrantStatus(newerFixture));
        using (AndroidAccountLinkHttpTransport transport = CreateTransport(statusTerminal))
        {
            AndroidAccountLinkService restarted = CreateService(transport, newerFixture);
            await restarted.InitializeAsync();
            Require(restarted.Snapshot.Status == AndroidAccountLinkStatus.Linked);
        }
        await RequireCommittedGrantAsync(newerFixture, "grant-after-refresh");
        Require(!newerFixture.Metadata.Contains(StagedGrantCommitKey));

        LinkFixture concurrentFixture = await CreateInterruptedRefreshStageAsync();
        string newerStage = concurrentFixture.Metadata.GetRaw(StagedGrantCommitKey)!;
        concurrentFixture.Metadata.SetRaw(StagedGrantCommitKey, "{stale-stage");
        int stageReads = 0;
        concurrentFixture.Metadata.BeforeGet = key =>
        {
            if (key == StagedGrantCommitKey && ++stageReads == 2)
            {
                concurrentFixture.Metadata.SetRaw(StagedGrantCommitKey, newerStage);
            }
        };
        var concurrentTerminal = new RecordingHandler(_ =>
            throw new InvalidOperationException("Newer staged recovery must not call Hub."));
        using (AndroidAccountLinkHttpTransport transport = CreateTransport(concurrentTerminal))
        {
            AndroidAccountLinkService restarted = CreateService(transport, concurrentFixture);
            await restarted.InitializeAsync();
            Require(restarted.Snapshot.Status == AndroidAccountLinkStatus.Linked);
        }
        concurrentFixture.Metadata.BeforeGet = null;
        await RequireCommittedGrantAsync(concurrentFixture, "grant-after-refresh");
        Require(!concurrentFixture.Metadata.Contains(StagedGrantCommitKey));
    }

    private static void SetInvalidStage(LinkFixture fixture, string invalidStage)
    {
        if (invalidStage == "malformed")
        {
            fixture.Metadata.SetRaw(StagedGrantCommitKey, "{not-json");
            return;
        }

        JsonObject staged = JsonNode.Parse(
            fixture.Metadata.GetRaw(StagedGrantCommitKey)!)!.AsObject();
        switch (invalidStage)
        {
            case "missing-grant":
                Require(staged.Remove("grant"));
                break;
            case "null-grant":
                staged["grant"] = null;
                break;
            case "expired":
                staged["grant"]!["expiresAtUtc"] = DateTimeOffset.UtcNow.AddMinutes(-1);
                break;
            case "tampered":
                staged["operationId"] = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";
                break;
            default:
                throw new InvalidOperationException("Unknown invalid staged-grant scenario.");
        }
        fixture.Metadata.SetRaw(StagedGrantCommitKey, staged.ToJsonString());
    }

    private static async Task InvalidStagedInstallationCannotReachKeyAuthorityAsync()
    {
        foreach (string invalidInstallation in new[]
                 {
                     "missing",
                     "null",
                     "blank",
                     "oversized"
                 })
        {
            LinkFixture initializeFixture = await CreateNoOperationInvalidInstallationStageAsync(
                invalidInstallation);
            var initializeTerminal = new RecordingHandler(_ =>
                throw new InvalidOperationException(
                    "Invalid staged installation Initialize must not call Hub."));
            using (AndroidAccountLinkHttpTransport transport = CreateTransport(initializeTerminal))
            {
                AndroidAccountLinkService service = CreateService(transport, initializeFixture);
                await service.InitializeAsync();
                Require(service.Snapshot.Status == AndroidAccountLinkStatus.Unlinked);
            }
            Require(initializeTerminal.Requests.Count == 0);
            Require(!initializeFixture.Metadata.Contains(StagedGrantCommitKey));
            Require(!initializeFixture.Metadata.Contains(StoredAccessTokenKey));
            Require(!initializeFixture.Keys.Contains(initializeFixture.Identity.Alias));

            LinkFixture beginFixture = await CreateNoOperationInvalidInstallationStageAsync(
                invalidInstallation);
            var beginTerminal = new RecordingHandler(_ =>
                throw new InvalidOperationException(
                    "Invalid staged installation Begin must not call Hub."));
            using (AndroidAccountLinkHttpTransport transport = CreateTransport(beginTerminal))
            {
                AndroidAccountLinkService service = CreateService(transport, beginFixture);
                await service.BeginLinkAsync();
                Require(service.Snapshot.Status == AndroidAccountLinkStatus.Pending);
            }
            Require(beginTerminal.Requests.Count == 0);
            Require(!beginFixture.Metadata.Contains(StagedGrantCommitKey));
            Require(!beginFixture.Keys.Contains(beginFixture.Identity.Alias));
            Require(beginFixture.Metadata.Contains(PendingPollOperationKey));

            LinkFixture unlinkFixture = await CreateNoOperationInvalidInstallationStageAsync(
                invalidInstallation);
            var unlinkTerminal = new RecordingHandler(_ =>
                throw new InvalidOperationException(
                    "Invalid staged installation Unlink must not call Hub."));
            using (AndroidAccountLinkHttpTransport transport = CreateTransport(unlinkTerminal))
            {
                AndroidAccountLinkService service = CreateService(transport, unlinkFixture);
                await service.UnlinkAsync();
                Require(service.Snapshot.Status == AndroidAccountLinkStatus.Unlinked);
            }
            Require(unlinkTerminal.Requests.Count == 0);
            Require(!unlinkFixture.Metadata.Contains(StagedGrantCommitKey));
            Require(!unlinkFixture.Metadata.Contains(StoredAccessTokenKey));
            Require(!unlinkFixture.Keys.Contains(unlinkFixture.Identity.Alias));
        }
    }

    private static async Task LostBootstrapResponseSurvivesProcessRestartAsync()
    {
        LinkFixture fixture = await CreatePendingFixtureAsync();
        var lostResponseTerminal = new RecordingHandler(_ =>
        {
            Require(fixture.Metadata.Contains(PendingPollOperationKey));
            throw new HttpRequestException("Injected response loss after redemption.");
        });
        using (AndroidAccountLinkHttpTransport transport = CreateTransport(lostResponseTerminal))
        {
            AndroidAccountLinkService service = CreateService(transport, fixture);
            await service.ResumePendingLinkAsync();
            Require(service.Snapshot.Status == AndroidAccountLinkStatus.Pending);
        }

        Require(fixture.Metadata.Contains(PendingStateKey));
        Require(fixture.Metadata.Contains(PendingPollOperationKey));
        Require(fixture.Keys.Contains(fixture.Identity.Alias));
        Require(lostResponseTerminal.Requests.Count == 1);
        string persistedOperation = fixture.Metadata.GetRaw(PendingPollOperationKey)!;
        Require(!persistedOperation.Contains("signature", StringComparison.OrdinalIgnoreCase));
        Require(!persistedOperation.Contains("nonce", StringComparison.OrdinalIgnoreCase));
        Require(!persistedOperation.Contains(AccessToken, StringComparison.Ordinal));

        var recoveryTerminal = new RecordingHandler(request =>
            BootstrapGrantResponse(
                fixture.Identity,
                RequestOperationId(request),
                alreadyClaimed: true));
        using AndroidAccountLinkHttpTransport recoveryTransport = CreateTransport(recoveryTerminal);
        AndroidAccountLinkService recoveryService = CreateService(
            recoveryTransport,
            fixture,
            version: "0.1.0-preview.12",
            hostLabel: "Renamed restart phone");
        await recoveryService.ResumePendingLinkAsync();

        Require(recoveryService.Snapshot.Status == AndroidAccountLinkStatus.Linked);
        Require(fixture.Metadata.GetRaw(StoredAccessTokenKey) == RotatedAccessToken);
        Require(!fixture.Metadata.Contains(PendingStateKey));
        Require(!fixture.Metadata.Contains(PendingPollOperationKey));
        AndroidAccountLinkKeyIdentity linked = await fixture.Authority.RequireLinkedIdentityAsync(
            fixture.Identity.InstallationId);
        Require(linked.GrantId == "grant-after-response-loss");
        Require(recoveryTerminal.Requests.Count == 1);
        RequireBootstrapRetriesShareOnlyStableOperation(
            lostResponseTerminal.Requests[0],
            recoveryTerminal.Requests[0]);
    }

    private static async Task AlreadyRedeemedBootstrapConflictRetainsFreshCredentialsAsync()
    {
        LinkFixture fixture = await CreatePendingFixtureAsync();
        int call = 0;
        var terminal = new RecordingHandler(request => ++call switch
        {
            1 => throw new HttpRequestException("Injected response loss after redemption."),
            2 => AlreadyRedeemedResponse(RequestOperationId(request)),
            _ => BootstrapGrantResponse(
                fixture.Identity,
                RequestOperationId(request),
                alreadyClaimed: true)
        });
        using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);
        AndroidAccountLinkService service = CreateService(transport, fixture);

        await service.ResumePendingLinkAsync();
        await service.ResumePendingLinkAsync();

        Require(service.Snapshot.Status == AndroidAccountLinkStatus.Pending);
        Require(fixture.Metadata.Contains(PendingStateKey));
        Require(fixture.Metadata.Contains(PendingInstallationIdKey));
        Require(fixture.Metadata.Contains(PendingPollOperationKey));
        Require(fixture.Metadata.Contains(AndroidAccountLinkKeyAuthority.BindingStorageKey));
        Require(fixture.Metadata.Contains(AndroidAccountLinkKeyAuthority.InstallationIdStorageKey));
        Require(fixture.Keys.Contains(fixture.Identity.Alias));
        AndroidAccountLinkKeyIdentity pending = await fixture.Authority.RequirePendingIdentityAsync(
            fixture.Identity.InstallationId);
        Require(pending.GrantId is null);

        await service.ResumePendingLinkAsync();
        Require(service.Snapshot.Status == AndroidAccountLinkStatus.Linked);
        Require(terminal.Requests.Count == 3);
    }

    private static async Task SuccessfulUnlinkCannotLeaveAStaleLinkedSnapshotAsync()
    {
        LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(30));
        var terminal = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/v2/install-linking/grants/status" => ExactGrantStatus(fixture),
            "/api/v2/install-linking/grants/revoke" => JsonResponse("{}"),
            _ => throw new InvalidOperationException("Unexpected account-link route.")
        });
        using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);
        AndroidAccountLinkService service = CreateService(transport, fixture);
        await service.InitializeAsync();
        Require(service.Snapshot.Status == AndroidAccountLinkStatus.Linked);
        fixture.Keys.FailDeleteAlias = fixture.Identity.Alias;

        await service.UnlinkAsync();

        Require(service.Snapshot.Status == AndroidAccountLinkStatus.Unlinked);
        Require(!service.Snapshot.IsLinked);
        Require(!fixture.Metadata.Contains(StoredAccessTokenKey));
        Require(fixture.Metadata.Contains(AndroidAccountLinkKeyAuthority.CleanupTombstoneStorageKey));
        Require(fixture.Keys.Contains(fixture.Identity.Alias));
        fixture.Keys.FailDeleteAlias = null;
        await fixture.Authority.RemoveAsync();
    }

    private static async Task SuccessfulErasureCannotLeaveAStaleLinkedSnapshotAsync()
    {
        LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(30));
        var terminal = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/v2/install-linking/grants/status" => ExactGrantStatus(fixture),
            "/api/v2/android/linked/account/erase" => AccountErasureResponse(),
            _ => throw new InvalidOperationException("Unexpected account-link route.")
        });
        using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);
        AndroidAccountLinkService service = CreateService(transport, fixture);
        await service.InitializeAsync();
        Require(service.Snapshot.Status == AndroidAccountLinkStatus.Linked);
        fixture.Keys.FailDeleteAlias = fixture.Identity.Alias;

        AndroidAccountErasureReceipt receipt = await service.EraseAccountAsync(
            AndroidAccountErasureConfirmation.RequiredPhrase);

        Require(receipt.Erased);
        Require(service.Snapshot.Status == AndroidAccountLinkStatus.Unlinked);
        Require(!service.Snapshot.IsLinked);
        Require(!fixture.Metadata.Contains(StoredAccessTokenKey));
        Require(fixture.Metadata.Contains(AndroidAccountLinkKeyAuthority.CleanupTombstoneStorageKey));
        Require(fixture.Keys.Contains(fixture.Identity.Alias));
        fixture.Keys.FailDeleteAlias = null;
        await fixture.Authority.RemoveAsync();
    }

    private static async Task ErasureChecksOriginalContextAtQueueAndCredentialBoundariesAsync()
    {
        foreach (string scenario in new[] { "same", "before", "queued", "credential-read", "cancelled" })
        {
            LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(30));
            int erasures = 0;
            var terminal = new RecordingHandler(request =>
            {
                if (request.RequestUri!.AbsolutePath == "/api/v2/install-linking/grants/status") return ExactGrantStatus(fixture);
                Require(request.RequestUri.AbsolutePath == "/api/v2/android/linked/account/erase");
                erasures++;
                return AccountErasureResponse();
            });
            using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);
            AndroidAccountLinkService service = CreateService(transport, fixture);
            await service.InitializeAsync();
            bool current = scenario != "before";
            using var cancellation = new CancellationTokenSource();
            if (scenario == "cancelled") cancellation.Cancel();
            if (scenario == "credential-read")
                fixture.Metadata.BeforeGet = key => { if (key == StoredAccessTokenKey) current = false; };
            var gate = (SemaphoreSlim)typeof(AndroidAccountLinkService)
                .GetField("_gate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(service)!;
            if (scenario == "queued") await gate.WaitAsync();
            Task<AndroidAccountErasureReceipt> pending = service.EraseAccountAsync(
                AndroidAccountErasureConfirmation.RequiredPhrase, () => current, cancellation.Token);
            if (scenario == "queued")
            {
                Require(!pending.IsCompleted);
                current = false;
                gate.Release();
            }
            AndroidAccountErasureReceipt? receipt = null;
            Exception? failure = null;
            try { receipt = await pending.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (Exception error) when (error is InvalidOperationException or OperationCanceledException) { failure = error; }
            Require(scenario == "same"
                ? receipt?.Erased == true && erasures == 1 && failure is null
                : receipt is null && erasures == 0 && failure is not null && fixture.Metadata.Contains(StoredAccessTokenKey));
            Require(gate.CurrentCount == 1);
            Console.WriteLine("PASS actual account transport erasure boundary: " + scenario);
        }
    }

    private static async Task ErasureOwnerCorrelationRequiresExactFreshGrantAsync()
    {
        foreach (string scenario in new[] { "same", "legacy", "grant", "installation", "inactive",
            "missing-subject", "trimmed-subject", "control-subject", "large-subject", "expired",
            "expiry-mismatch", "stale", "future", "issued-after-observed", "missing-issued", "offline", "malformed",
            "during-owner-change", "during-cancel", "injected-owner" })
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            DateTimeOffset expiry = now.AddDays(30);
            LinkFixture fixture = await CreateLinkedFixtureAsync(expiry, "subject-A");
            bool current = true;
            using var cancellation = new CancellationTokenSource();
            int statusCalls = 0, erasures = 0;
            var terminal = new RecordingHandler(request =>
            {
                if (request.RequestUri!.AbsolutePath == "/api/v2/install-linking/grants/status")
                {
                    if (++statusCalls == 1) return ExactGrantStatus(fixture, "subject-A");
                    if (scenario == "during-owner-change") current = false;
                    if (scenario == "during-cancel") cancellation.Cancel();
                    if (scenario is "legacy" or "injected-owner") return JsonResponse("{}");
                    if (scenario == "malformed") return JsonResponse("{");
                    if (scenario == "offline") return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                    return JsonResponse(JsonSerializer.Serialize(new
                    {
                        installationId = scenario == "installation" ? "another-install" : fixture.Identity.InstallationId,
                        grantId = scenario == "grant" ? "another-grant" : "grant-before-refresh",
                        status = scenario == "inactive" ? "revoked" : "active",
                        subjectId = scenario switch
                        {
                            "missing-subject" => null,
                            "trimmed-subject" => " subject-A ",
                            "control-subject" => "subject\0A",
                            "large-subject" => new string('x', 257),
                            _ => "subject-A"
                        },
                        issuedAtUtc = scenario == "issued-after-observed" ? now.AddMinutes(1)
                            : scenario == "missing-issued" ? default : now.AddMinutes(-5),
                        expiresAtUtc = scenario == "expired" ? now.AddMinutes(-1)
                            : scenario == "expiry-mismatch" ? expiry.AddMinutes(1) : expiry,
                        observedAtUtc = scenario == "stale" ? now.AddMinutes(-5)
                            : scenario == "future" ? now.AddMinutes(5) : now
                    }));
                }
                Require(request.RequestUri.AbsolutePath == "/api/v2/android/linked/account/erase");
                erasures++;
                return AccountErasureResponse();
            });
            using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);
            AndroidAccountLinkService service = CreateService(transport, fixture);
            await service.InitializeAsync();
            AndroidAccountErasureReceipt? receipt = null;
            Exception? failure = null;
            try
            {
                receipt = await service.EraseAccountAsync(AndroidAccountErasureConfirmation.RequiredPhrase,
                    () => current, cancellation.Token);
            }
            catch (Exception error) when (error is InvalidOperationException or OperationCanceledException) { failure = error; }
            bool interrupted = scenario is "during-owner-change" or "during-cancel";
            Require(interrupted
                ? receipt is null && failure is not null && erasures == 0 && fixture.Metadata.Contains(StoredAccessTokenKey)
                : receipt is { Erased: true } && failure is null && erasures == 1
                    && receipt.LocalWorkspaceOwnerKey == (scenario == "same"
                        ? "install-account-v1:1df895c42e2fe3a608a26448f2ec6f3a36393a751cab99d92764ad4f7ec86d0f" : null));
            Require(statusCalls == 2);
            foreach (ObservedRequest sent in terminal.Requests)
                Require(sent.AuthorizationParameter == AccessToken && sent.GrantId == "grant-before-refresh"
                    && !sent.Body.Contains(AccessToken, StringComparison.Ordinal));
            if (receipt is not null)
            {
                string json = JsonSerializer.Serialize(receipt);
                Require(!json.Contains("subject-A", StringComparison.Ordinal)
                    && !json.Contains("LocalWorkspaceOwnerKey", StringComparison.Ordinal)
                    && !receipt.ToString().Contains("subject-A", StringComparison.Ordinal));
                Require(JsonSerializer.Deserialize<AndroidAccountErasureReceipt>(json)!.LocalWorkspaceOwnerKey is null);
                string injected = json[..^1] + ",\"localWorkspaceOwnerKey\":\"install-account:subject-A\"}";
                Require(JsonSerializer.Deserialize<AndroidAccountErasureReceipt>(injected)!.LocalWorkspaceOwnerKey is null);
            }
            Console.WriteLine("PASS actual account grant/owner erasure correlation: " + scenario);
        }
    }

    private static async Task LostRefreshResponseSurvivesProcessRestartAsync()
    {
        LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(1));
        int firstPhaseCall = 0;
        var lostResponseTerminal = new RecordingHandler(_ =>
        {
            if (++firstPhaseCall == 1)
            {
                return ExactGrantStatus(fixture);
            }

            Require(fixture.Metadata.Contains(RefreshAttemptKey));
            throw new HttpRequestException("Injected response loss after grant rotation.");
        });
        using (AndroidAccountLinkHttpTransport transport = CreateTransport(lostResponseTerminal))
        {
            AndroidAccountLinkService service = CreateService(transport, fixture);
            await service.InitializeAsync();
            Require(service.Snapshot.Status == AndroidAccountLinkStatus.Error);
        }

        Require(lostResponseTerminal.Requests.Count == 2);
        string originalRefreshBody = lostResponseTerminal.Requests[1].Body;
        Require(lostResponseTerminal.Requests[1].AuthorizationParameter == AccessToken);
        Require(lostResponseTerminal.Requests[1].GrantId == "grant-before-refresh");
        string persistedOperation = fixture.Metadata.GetRaw(RefreshAttemptKey)!;
        Require(!persistedOperation.Contains(AccessToken, StringComparison.Ordinal));
        Require(!persistedOperation.Contains(RotatedAccessToken, StringComparison.Ordinal));
        string requestOperationId;
        using (JsonDocument body = JsonDocument.Parse(originalRefreshBody))
        {
            requestOperationId = body.RootElement.GetProperty("operationId").GetString()!;
            Require(requestOperationId.Length == 32);
        }
        using (JsonDocument stored = JsonDocument.Parse(persistedOperation))
        {
            Require(stored.RootElement.GetProperty("operationId").GetString() == requestOperationId);
            Require(stored.RootElement.GetProperty("sourceGrantId").GetString() == "grant-before-refresh");
        }
        Require(fixture.Metadata.GetRaw(StoredAccessTokenKey) == AccessToken);
        Require((await fixture.Authority.RequireLinkedIdentityAsync(fixture.Identity.InstallationId)).GrantId
            == "grant-before-refresh");

        int recoveryCall = 0;
        var recoveryTerminal = new RecordingHandler(request => ++recoveryCall == 1
            ? AlreadyRedeemedResponse(RequestOperationId(request))
            : RefreshGrantResponse(fixture.Identity, RequestOperationId(request)));
        using AndroidAccountLinkHttpTransport recoveryTransport = CreateTransport(recoveryTerminal);
        AndroidAccountLinkService recoveryService = CreateService(
            recoveryTransport,
            fixture,
            version: "0.1.0-preview.12",
            hostLabel: "Renamed restart phone");

        await recoveryService.InitializeAsync();
        Require(recoveryService.Snapshot.Status == AndroidAccountLinkStatus.Error);
        Require(fixture.Metadata.GetRaw(StoredAccessTokenKey) == AccessToken);
        Require(fixture.Metadata.Contains(RefreshAttemptKey));
        Require(recoveryTerminal.Requests[0].Body == originalRefreshBody);
        Require(recoveryTerminal.Requests[0].AuthorizationParameter == AccessToken);
        Require(recoveryTerminal.Requests[0].GrantId == "grant-before-refresh");
        Require(
            recoveryTerminal.Requests[0].PacketKey
            != lostResponseTerminal.Requests[1].PacketKey);
        Require(
            recoveryTerminal.Requests[0].Signature
            != lostResponseTerminal.Requests[1].Signature);

        await recoveryService.InitializeAsync();
        Require(recoveryService.Snapshot.Status == AndroidAccountLinkStatus.Linked);
        Require(fixture.Metadata.GetRaw(StoredAccessTokenKey) == RotatedAccessToken);
        Require(!fixture.Metadata.Contains(RefreshAttemptKey));
        Require(recoveryTerminal.Requests[1].Body == originalRefreshBody);
        Require(
            recoveryTerminal.Requests[1].PacketKey
            != recoveryTerminal.Requests[0].PacketKey);
        Require(
            recoveryTerminal.Requests[1].Signature
            != recoveryTerminal.Requests[0].Signature);
        Require((await fixture.Authority.RequireLinkedIdentityAsync(fixture.Identity.InstallationId)).GrantId
            == "grant-after-refresh");
    }

    private static async Task MismatchedOperationResponsesRetainRecoveryStateAsync()
    {
        const string mismatchedOperationId = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";
        LinkFixture pendingFixture = await CreatePendingFixtureAsync();
        var bootstrapTerminal = new RecordingHandler(_ => BootstrapGrantResponse(
            pendingFixture.Identity,
            mismatchedOperationId,
            alreadyClaimed: false));
        using (AndroidAccountLinkHttpTransport transport = CreateTransport(bootstrapTerminal))
        {
            AndroidAccountLinkService service = CreateService(transport, pendingFixture);
            await service.ResumePendingLinkAsync();
            Require(service.Snapshot.Status == AndroidAccountLinkStatus.Error);
        }
        Require(pendingFixture.Metadata.Contains(PendingStateKey));
        Require(pendingFixture.Metadata.Contains(PendingPollOperationKey));
        Require(!pendingFixture.Metadata.Contains(StoredAccessTokenKey));
        Require(pendingFixture.Keys.Contains(pendingFixture.Identity.Alias));

        LinkFixture refreshFixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(1));
        int call = 0;
        var refreshTerminal = new RecordingHandler(_ => ++call == 1
            ? ExactGrantStatus(refreshFixture)
            : RefreshGrantResponse(refreshFixture.Identity, mismatchedOperationId));
        using (AndroidAccountLinkHttpTransport transport = CreateTransport(refreshTerminal))
        {
            AndroidAccountLinkService service = CreateService(transport, refreshFixture);
            await service.InitializeAsync();
            Require(service.Snapshot.Status == AndroidAccountLinkStatus.Error);
        }
        Require(refreshFixture.Metadata.GetRaw(StoredAccessTokenKey) == AccessToken);
        Require(refreshFixture.Metadata.Contains(RefreshAttemptKey));
        Require((await refreshFixture.Authority.RequireLinkedIdentityAsync(
            refreshFixture.Identity.InstallationId)).GrantId == "grant-before-refresh");
    }

    private static async Task UnsupportedBootstrapGrantTransportCannotCommitAsync()
    {
        foreach ((string name, Func<HttpResponseMessage, HttpResponseMessage> corrupt) in UnsupportedGrantResponses())
        {
            LinkFixture fixture = await CreatePendingFixtureAsync();
            string? originalBinding = fixture.Metadata.GetRaw(AndroidAccountLinkKeyAuthority.BindingStorageKey);
            List<string> credentialWrites = ObserveCredentialWrites(fixture);
            var terminal = new RecordingHandler(request => corrupt(
                BootstrapGrantResponse(fixture.Identity, RequestOperationId(request), alreadyClaimed: false)));
            using (AndroidAccountLinkHttpTransport transport = CreateTransport(terminal))
            {
                AndroidAccountLinkService service = CreateService(transport, fixture);
                await service.ResumePendingLinkAsync();
                Require(service.Snapshot.Status == AndroidAccountLinkStatus.Error);
                Require(!service.Snapshot.ToString().Contains(RotatedAccessToken, StringComparison.Ordinal));
            }
            Require(credentialWrites.Count == 0);
            Require(!fixture.Metadata.Contains(StoredAccessTokenKey));
            Require(!fixture.Metadata.Contains(StoredGrantExpiryKey));
            Require(!fixture.Metadata.Contains(StagedGrantCommitKey));
            Require(fixture.Metadata.GetRaw(AndroidAccountLinkKeyAuthority.BindingStorageKey) == originalBinding);
            Require(fixture.Metadata.Contains(PendingStateKey));
            Require(fixture.Metadata.Contains(PendingPollOperationKey));
            Require(fixture.Keys.Contains(fixture.Identity.Alias));

            // Restart and retry the retained operation with a fresh proof, not a new link/key.
            var recovery = new RecordingHandler(request => BootstrapGrantResponse(
                fixture.Identity, RequestOperationId(request), alreadyClaimed: true));
            using AndroidAccountLinkHttpTransport recoveryTransport = CreateTransport(recovery);
            AndroidAccountLinkService restarted = CreateService(recoveryTransport, fixture);
            await restarted.ResumePendingLinkAsync();
            Require(restarted.Snapshot.Status == AndroidAccountLinkStatus.Linked);
            await RequireCommittedGrantAsync(fixture, "grant-after-response-loss");
            Require(!fixture.Metadata.Contains(PendingPollOperationKey));
            RequireBootstrapRetriesShareOnlyStableOperation(
                RequireSingle(terminal.Requests), RequireSingle(recovery.Requests));
            Console.WriteLine($"PASS bootstrap grant transport rejection/recovery: {name}");
        }
    }

    private static async Task UnsupportedRefreshGrantTransportCannotRotateAsync()
    {
        foreach ((string name, Func<HttpResponseMessage, HttpResponseMessage> corrupt) in UnsupportedGrantResponses())
        {
            LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(1));
            string? originalBinding = fixture.Metadata.GetRaw(AndroidAccountLinkKeyAuthority.BindingStorageKey);
            string? originalExpiry = fixture.Metadata.GetRaw(StoredGrantExpiryKey);
            List<string> credentialWrites = ObserveCredentialWrites(fixture);
            int calls = 0;
            var terminal = new RecordingHandler(request => ++calls == 1
                ? ExactGrantStatus(fixture)
                : corrupt(RefreshGrantResponse(fixture.Identity, RequestOperationId(request))));
            using (AndroidAccountLinkHttpTransport transport = CreateTransport(terminal))
            {
                AndroidAccountLinkService service = CreateService(transport, fixture);
                await service.InitializeAsync();
                Require(service.Snapshot.Status == AndroidAccountLinkStatus.Error);
                Require(!service.Snapshot.ToString().Contains(RotatedAccessToken, StringComparison.Ordinal));
            }
            Require(calls == 2);
            Require(credentialWrites.Count == 0);
            Require(fixture.Metadata.GetRaw(StoredAccessTokenKey) == AccessToken);
            Require(fixture.Metadata.GetRaw(StoredGrantExpiryKey) == originalExpiry);
            Require(fixture.Metadata.GetRaw(AndroidAccountLinkKeyAuthority.BindingStorageKey) == originalBinding);
            Require(!fixture.Metadata.Contains(StagedGrantCommitKey));
            Require(fixture.Metadata.Contains(RefreshAttemptKey));
            Require(fixture.Keys.Contains(fixture.Identity.Alias));

            var recovery = new RecordingHandler(request => RefreshGrantResponse(
                fixture.Identity, RequestOperationId(request)));
            using AndroidAccountLinkHttpTransport recoveryTransport = CreateTransport(recovery);
            AndroidAccountLinkService restarted = CreateService(recoveryTransport, fixture);
            await restarted.InitializeAsync();
            Require(restarted.Snapshot.Status == AndroidAccountLinkStatus.Linked);
            await RequireCommittedGrantAsync(fixture, "grant-after-refresh");
            Require(!fixture.Metadata.Contains(RefreshAttemptKey));
            ObservedRequest retry = RequireSingle(recovery.Requests);
            Require(retry.Body == terminal.Requests[1].Body);
            Require(retry.PacketKey != terminal.Requests[1].PacketKey);
            Require(retry.Signature != terminal.Requests[1].Signature);
            Console.WriteLine($"PASS refresh grant transport rejection/recovery: {name}");
        }
    }

    private static List<string> ObserveCredentialWrites(LinkFixture fixture)
    {
        List<string> writes = [];
        fixture.Metadata.AfterSet = key =>
        {
            if (key is StoredAccessTokenKey or StoredGrantExpiryKey or StagedGrantCommitKey or OwnerBindingKey
                or InstallationIdKey or AndroidAccountLinkKeyAuthority.BindingStorageKey)
                writes.Add(key);
        };
        return writes;
    }

    private static IEnumerable<(string Name, Action<JsonObject> Mutate)> UnsupportedGrantTransports()
    {
        yield return ("missing", body => { body.Remove("grantTransport"); });
        yield return ("null", body => { body["grantTransport"] = null; });
        yield return ("empty", body => { body["grantTransport"] = ""; });
        yield return ("legacy", body => { body["grantTransport"] = "legacy-v1"; });
        yield return ("future", body => { body["grantTransport"] = "android-linked-v3"; });
        yield return ("case", body => { body["grantTransport"] = "ANDROID-LINKED-V2"; });
        yield return ("whitespace", body => { body["grantTransport"] = " android-linked-v2 "; });
        yield return ("number", body => { body["grantTransport"] = 2; });
        yield return ("credential", body => { body["grantTransport"] = RotatedAccessToken; });
    }

    private static IEnumerable<(string Name, Func<HttpResponseMessage, HttpResponseMessage> Corrupt)> UnsupportedGrantResponses()
    {
        foreach ((string name, Action<JsonObject> mutate) in UnsupportedGrantTransports())
            yield return (name, response => MutateGrantResponse(response, mutate));
        yield return ("duplicate-valid-last", response => DuplicateGrantTransport(
            response, "legacy-v1", "android-linked-v2"));
        yield return ("duplicate-valid-first", response => DuplicateGrantTransport(
            response, "android-linked-v2", "legacy-v1"));
        yield return ("duplicate-identical", response => DuplicateGrantTransport(
            response, "android-linked-v2", "android-linked-v2"));
        yield return ("duplicate-alias-valid-last", response => DuplicateGrantTransport(
            response, "legacy-v1", "android-linked-v2", "GrantTransport"));
        yield return ("duplicate-alias-valid-first", response => DuplicateGrantTransport(
            response, "android-linked-v2", "legacy-v1", "GrantTransport"));
    }

    private static HttpResponseMessage DuplicateGrantTransport(
        HttpResponseMessage response, string first, string last, string lastPropertyName = "grantTransport")
    {
        JsonObject body = JsonNode.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult())!.AsObject();
        body.Remove("grantTransport");
        string prefix = body.ToJsonString()[..^1];
        string duplicateBody = prefix + ",\"grantTransport\":" + JsonSerializer.Serialize(first)
            + "," + JsonSerializer.Serialize(lastPropertyName) + ":" + JsonSerializer.Serialize(last) + "}";
        response.Content.Dispose();
        response.Content = new StringContent(duplicateBody, Encoding.UTF8, "application/json");
        return response;
    }

    private static HttpResponseMessage MutateGrantResponse(
        HttpResponseMessage response, Action<JsonObject> mutate)
    {
        JsonObject body = JsonNode.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult())!.AsObject();
        mutate(body);
        response.Content.Dispose();
        response.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        return response;
    }

    private static AndroidAccountLinkService CreateService(
        AndroidAccountLinkHttpTransport transport,
        LinkFixture fixture,
        string version = "0.1.0-preview.11",
        string hostLabel = "Hostile test phone",
        string architecture = "arm64",
        IAndroidSystemService? systemService = null)
        => new(
            transport,
            systemService ?? new StubSystemService(),
            fixture.Authority,
            fixture.Metadata,
            versionProvider: () => version,
            hostLabelProvider: () => hostLabel,
            architectureProvider: () => architecture);

    private static async Task RequireCommittedGrantAsync(
        LinkFixture fixture,
        string expectedGrantId)
    {
        Require(fixture.Metadata.GetRaw(StoredAccessTokenKey) == RotatedAccessToken);
        Require(DateTimeOffset.TryParse(
            fixture.Metadata.GetRaw(StoredGrantExpiryKey),
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out DateTimeOffset expiresAtUtc));
        Require(expiresAtUtc > DateTimeOffset.UtcNow);
        AndroidAccountLinkKeyIdentity linked = await fixture.Authority
            .RequireLinkedIdentityAsync(fixture.Identity.InstallationId);
        Require(linked.GrantId == expectedGrantId);
        using JsonDocument owner = JsonDocument.Parse(fixture.Metadata.GetRaw(OwnerBindingKey)!);
        Require(owner.RootElement.GetProperty("subjectId").GetString() == "subject-owner-A");
        Require(owner.RootElement.GetProperty("grantId").GetString() == expectedGrantId);
        Require(owner.RootElement.GetProperty("installationId").GetString() == linked.InstallationId);
        Require(owner.RootElement.GetProperty("expiresAtUtc").GetDateTimeOffset() == expiresAtUtc);
    }

    private static string? StoredBindingGrantId(LinkFixture fixture)
    {
        using JsonDocument binding = JsonDocument.Parse(
            fixture.Metadata.GetRaw(AndroidAccountLinkKeyAuthority.BindingStorageKey)!);
        JsonElement grantId = binding.RootElement.GetProperty("grantId");
        return grantId.ValueKind == JsonValueKind.Null ? null : grantId.GetString();
    }

    private static async Task RecoverCommittedGrantWithoutNetworkAsync(
        LinkFixture fixture,
        string expectedGrantId)
    {
        var terminal = new RecordingHandler(_ =>
            throw new InvalidOperationException("Staged cleanup recovery must not call Hub."));
        using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);
        AndroidAccountLinkService restarted = CreateService(transport, fixture);
        await restarted.InitializeAsync();
        Require(restarted.Snapshot.Status == AndroidAccountLinkStatus.Linked);
        Require(terminal.Requests.Count == 0);
        await RequireCommittedGrantAsync(fixture, expectedGrantId);
        Require(!fixture.Metadata.Contains(StagedGrantCommitKey));
    }

    private static async Task<LinkFixture> CreateUnlinkedFixtureAsync()
    {
        MemoryMetadataStore metadata = new();
        MemoryDeviceKeyStore keys = new();
        AndroidAccountLinkKeyAuthority authority = new(keys, metadata);
        AndroidAccountLinkKeyIdentity identity = await authority.StartOrResumeExplicitLinkAsync();
        return new(metadata, keys, authority, identity);
    }

    private static async Task<LinkFixture> CreatePendingFixtureAsync()
    {
        LinkFixture fixture = await CreateUnlinkedFixtureAsync();
        await fixture.Metadata.SetAsync(PendingStateKey, "pending-state");
        await fixture.Metadata.SetAsync(PendingInstallationIdKey, fixture.Identity.InstallationId);
        await fixture.Metadata.SetAsync(
            PendingStartedKey,
            DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return fixture;
    }

    private static async Task<LinkFixture> CreateLinkedFixtureAsync(DateTimeOffset expiresAtUtc, string subject = "subject-owner-A")
    {
        MemoryMetadataStore metadata = new();
        MemoryDeviceKeyStore keys = new();
        AndroidAccountLinkKeyAuthority authority = new(keys, metadata);
        AndroidAccountLinkKeyIdentity identity = await authority.StartOrResumeExplicitLinkAsync();
        await authority.BindGrantAsync(identity.InstallationId, "grant-before-refresh");
        await metadata.SetAsync(StoredAccessTokenKey, AccessToken);
        await metadata.SetAsync(
            StoredGrantExpiryKey,
            expiresAtUtc.ToString("O", CultureInfo.InvariantCulture));
        // Current linked fixtures retain the owner written by a real grant
        // commit. Legacy hydration tests explicitly remove this row.
        await metadata.SetAsync(OwnerBindingKey, JsonSerializer.Serialize(new
        {
            version = 1, installationId = identity.InstallationId, grantId = "grant-before-refresh",
            subjectId = subject, issuedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5), expiresAtUtc
        }));
        return new(metadata, keys, authority, identity);
    }

    private static async Task<LinkFixture> CreateInterruptedBootstrapStageAsync()
    {
        LinkFixture fixture = await CreatePendingFixtureAsync();
        fixture.Metadata.ThrowAfterSetKey = StagedGrantCommitKey;
        var terminal = new RecordingHandler(request => BootstrapGrantResponse(
            fixture.Identity,
            RequestOperationId(request),
            alreadyClaimed: false));
        using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);
        AndroidAccountLinkService service = CreateService(transport, fixture);
        await service.ResumePendingLinkAsync();
        Require(service.Snapshot.Status == AndroidAccountLinkStatus.Error);
        Require(fixture.Metadata.Contains(StagedGrantCommitKey));
        Require(fixture.Metadata.Contains(PendingPollOperationKey));
        return fixture;
    }

    private static async Task<LinkFixture> CreateInterruptedRefreshStageAsync()
    {
        LinkFixture fixture = await CreateLinkedFixtureAsync(DateTimeOffset.UtcNow.AddDays(1));
        fixture.Metadata.ThrowAfterSetKey = StagedGrantCommitKey;
        int call = 0;
        var terminal = new RecordingHandler(request => ++call == 1
            ? ExactGrantStatus(fixture)
            : RefreshGrantResponse(fixture.Identity, RequestOperationId(request)));
        using AndroidAccountLinkHttpTransport transport = CreateTransport(terminal);
        AndroidAccountLinkService service = CreateService(transport, fixture);
        await service.InitializeAsync();
        Require(service.Snapshot.Status == AndroidAccountLinkStatus.Error);
        Require(fixture.Metadata.Contains(StagedGrantCommitKey));
        Require(fixture.Metadata.Contains(RefreshAttemptKey));
        return fixture;
    }

    private static async Task<LinkFixture> CreateNoOperationInvalidInstallationStageAsync(
        string invalidInstallation)
    {
        LinkFixture fixture = await CreateInterruptedRefreshStageAsync();
        await fixture.Metadata.RemoveAsync(RefreshAttemptKey);

        JsonObject staged = JsonNode.Parse(
            fixture.Metadata.GetRaw(StagedGrantCommitKey)!)!.AsObject();
        JsonObject grant = staged["grant"]!.AsObject();
        string? storedInstallationId;
        switch (invalidInstallation)
        {
            case "missing":
                Require(grant.Remove("installationId"));
                storedInstallationId = null;
                break;
            case "null":
                grant["installationId"] = null;
                storedInstallationId = null;
                break;
            case "blank":
                grant["installationId"] = "   ";
                storedInstallationId = "   ";
                break;
            case "oversized":
                storedInstallationId = "android-" + new string('A', 4096);
                grant["installationId"] = storedInstallationId;
                break;
            default:
                throw new InvalidOperationException("Unknown invalid installation scenario.");
        }

        fixture.Metadata.SetRaw(StagedGrantCommitKey, staged.ToJsonString());
        if (storedInstallationId is null)
        {
            await fixture.Metadata.RemoveAsync(InstallationIdKey);
        }
        else
        {
            fixture.Metadata.SetRaw(InstallationIdKey, storedInstallationId);
        }
        return fixture;
    }

    private static HttpResponseMessage BootstrapGrantResponse(
        AndroidAccountLinkKeyIdentity identity,
        string operationId,
        bool alreadyClaimed)
        => GrantResponse(
            "grant-after-response-loss",
            RotatedAccessToken,
            JsonSerializer.Serialize(new
            {
                grant = GrantMetadata("grant-after-response-loss", identity.InstallationId),
                installation = new { installationId = identity.InstallationId, grantId = "grant-after-response-loss", subjectId = "subject-owner-A", status = "active" },
                alreadyClaimed,
                operationId,
                grantTransport = "android-linked-v2"
            }));

    private static HttpResponseMessage RefreshGrantResponse(
        AndroidAccountLinkKeyIdentity identity,
        string operationId,
        string subjectId = "subject-owner-A")
        => GrantResponse(
            "grant-after-refresh",
            RotatedAccessToken,
            JsonSerializer.Serialize(new
            {
                grant = GrantMetadata("grant-after-refresh", identity.InstallationId),
                installation = new { installationId = identity.InstallationId, grantId = "grant-after-refresh", subjectId, status = "active" },
                rotated = true,
                operationId,
                grantTransport = "android-linked-v2"
            }));

    private static HttpResponseMessage AlreadyRedeemedResponse(string operationId)
        => JsonResponse(
            JsonSerializer.Serialize(new { alreadyRedeemed = true, operationId }),
            HttpStatusCode.Conflict);

    private static string RequestOperationId(HttpRequestMessage request)
    {
        string body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
        using JsonDocument json = JsonDocument.Parse(body);
        return json.RootElement.GetProperty("operationId").GetString()
            ?? throw new InvalidOperationException("Operation ID is required.");
    }

    private static string RequestOperationId(ObservedRequest request)
    {
        using JsonDocument json = JsonDocument.Parse(request.Body);
        return json.RootElement.GetProperty("operationId").GetString()
            ?? throw new InvalidOperationException("Operation ID is required.");
    }

    private static IReadOnlyDictionary<string, string> QueryValues(Uri uri)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string pair in uri.Query.TrimStart('?').Split(
            '&',
            StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = pair.Split('=', 2);
            string key = Uri.UnescapeDataString(parts[0]);
            string value = parts.Length == 2
                ? Uri.UnescapeDataString(parts[1].Replace('+', ' '))
                : string.Empty;
            values.Add(key, value);
        }
        return values;
    }

    private static void RequireBootstrapRetriesShareOnlyStableOperation(
        ObservedRequest original,
        ObservedRequest retry)
    {
        using JsonDocument originalJson = JsonDocument.Parse(original.Body);
        using JsonDocument retryJson = JsonDocument.Parse(retry.Body);
        foreach (string property in new[]
                 {
                     "operationId",
                     "installLinkTransport",
                     "installationId",
                     "headId",
                     "applicationVersion",
                     "channelId",
                     "platform",
                     "architecture",
                     "publicKey",
                     "hostLabel"
                 })
        {
            Require(
                originalJson.RootElement.GetProperty(property).GetString()
                == retryJson.RootElement.GetProperty(property).GetString());
        }

        long originalIssued = originalJson.RootElement.GetProperty("issuedAtUnixSeconds").GetInt64();
        long retryIssued = retryJson.RootElement.GetProperty("issuedAtUnixSeconds").GetInt64();
        Require(retryIssued > originalIssued);
        Require(
            originalJson.RootElement.GetProperty("nonce").GetString()
            != retryJson.RootElement.GetProperty("nonce").GetString());
        Require(
            originalJson.RootElement.GetProperty("signature").GetString()
            != retryJson.RootElement.GetProperty("signature").GetString());
    }

    private static object GrantMetadata(string grantId, string installationId)
        => new
        {
            grantId,
            installationId,
            status = "active",
            issuedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1),
            expiresAtUtc = DateTimeOffset.UtcNow.AddDays(30)
        };

    private static HttpResponseMessage GrantResponse(
        string grantId,
        string accessToken,
        string json)
    {
        HttpResponseMessage response = JsonResponse(json);
        response.Headers.TryAddWithoutValidation("Authorization", $"Bearer {accessToken}");
        response.Headers.TryAddWithoutValidation(
            AndroidAccountLinkRequestAuthority.GrantHeader,
            grantId);
        return response;
    }

    private static HttpResponseMessage AccountErasureResponse()
    {
        string digest = new('a', 64);
        return JsonResponse(JsonSerializer.Serialize(new
        {
            erased = true,
            subjectKeySha256 = digest,
            userKeySha256 = digest,
            components = new[]
            {
                "hosted_build_workspaces",
                "support",
                "first_party_auxiliary_stores",
                "community",
                "identity"
            }.Select(component => new
            {
                component,
                completed = true,
                recordsRemoved = 1,
                receiptSha256 = digest
            }),
            erasedAtUtc = DateTimeOffset.UtcNow,
            receiptSha256 = digest
        }));
    }

    private static AndroidAccountLinkHttpTransport CreateTransport(
        HttpMessageHandler terminal,
        TimeSpan? timeout = null)
        => new(terminal, timeout);

    private static AndroidAccountLinkRequestAuthority CreateAuthority()
        => new(
            "android-install",
            "grant-v2",
            AccessToken,
            1_788_543_210,
            (canonical, _) => Task.FromResult(SHA256.HashData(canonical.Span)));

    private static HttpResponseMessage JsonResponse(
        string json,
        HttpStatusCode statusCode = HttpStatusCode.OK)
        => new(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private static ObservedRequest RequireSingle(IReadOnlyList<ObservedRequest> requests)
    {
        Require(requests.Count == 1);
        return requests[0];
    }

    private static async Task<TException> RequireThrowsAsync<TException>(Func<Task> action)
        where TException : Exception
    {
        try
        {
            await action();
        }
        catch (TException exception)
        {
            return exception;
        }
        throw new InvalidOperationException($"Expected {typeof(TException).Name}.");
    }

    private static TException RequireThrows<TException>(Action action)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException exception)
        {
            return exception;
        }
        throw new InvalidOperationException($"Expected {typeof(TException).Name}.");
    }

    private static void Require(bool condition)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Account-link HTTP hardening assertion failed.");
        }
    }

    private sealed record InstallationRequest(string InstallationId);

    private sealed record GroupRequest(
        string InstallationId,
        string Name,
        string Visibility);

    private sealed record LegacyCredentialRequest(
        string InstallationId,
        string AccessToken);

    private sealed record NestedPayload(NestedValue Metadata);

    private sealed record NestedValue(string Note);

    private sealed record CollectionEnvelope(IReadOnlyList<string> Items);

    private sealed record LinkFixture(
        MemoryMetadataStore Metadata,
        MemoryDeviceKeyStore Keys,
        AndroidAccountLinkKeyAuthority Authority,
        AndroidAccountLinkKeyIdentity Identity);

    private sealed record ObservedRequest(
        Uri Uri,
        string Body,
        byte[] BodyBytes,
        string? AuthorizationScheme,
        string? AuthorizationParameter,
        string Diagnostic,
        string? ContentType,
        string? ProofScheme,
        string? InstallationId,
        string? GrantId,
        string? PacketKey,
        string? IssuedAt,
        string? Signature);

    private sealed class MemoryMetadataStore : IAndroidAccountLinkKeyMetadataStore
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        internal Action<string>? BeforeGet { get; set; }

        internal Action<string>? AfterSet { get; set; }

        internal string? ThrowAfterSetKey { get; set; }

        internal string? ThrowBeforeRemoveKey { get; set; }

        internal MetadataWriteBoundary? WriteBoundary { get; set; }

        public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            BeforeGet?.Invoke(key);
            return Task.FromResult(_values.GetValueOrDefault(key));
        }

        public async Task SetAsync(
            string key,
            string value,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (WriteBoundary is { IsSet: true, BeforeVisibility: true } beforeBoundary
                && string.Equals(beforeBoundary.Key, key, StringComparison.Ordinal))
            {
                await beforeBoundary.PauseAsync();
            }
            _values[key] = value;
            AfterSet?.Invoke(key);
            if (string.Equals(ThrowAfterSetKey, key, StringComparison.Ordinal))
            {
                ThrowAfterSetKey = null;
                throw new SimulatedProcessTerminationException();
            }
            if (WriteBoundary is { IsSet: true, BeforeVisibility: false } boundary
                && string.Equals(boundary.Key, key, StringComparison.Ordinal))
            {
                await boundary.PauseAsync();
            }
        }

        public async Task RemoveAsync(string key, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(ThrowBeforeRemoveKey, key, StringComparison.Ordinal))
            {
                ThrowBeforeRemoveKey = null;
                throw new IOException("Injected SecureStorage cleanup failure.");
            }
            if (WriteBoundary is { IsSet: false } boundary
                && string.Equals(boundary.Key, key, StringComparison.Ordinal))
            {
                await boundary.PauseAsync();
            }
            _values.Remove(key);
        }

        internal bool Contains(string key) => _values.ContainsKey(key);

        internal string? GetRaw(string key) => _values.GetValueOrDefault(key);

        internal IReadOnlyDictionary<string, string> Snapshot()
            => new Dictionary<string, string>(_values, StringComparer.Ordinal);

        internal void SetRaw(string key, string value) => _values[key] = value;
    }

    private sealed class SimulatedProcessTerminationException : IOException
    {
        internal SimulatedProcessTerminationException()
            : base("Injected process termination after a durable SecureStorage write.")
        {
        }
    }

    private sealed class MetadataWriteBoundary
    {
        private readonly TaskCompletionSource _reached = new(
            TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _resume = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        internal MetadataWriteBoundary(
            string key,
            bool isSet,
            bool beforeVisibility = false)
        {
            Key = key;
            IsSet = isSet;
            BeforeVisibility = beforeVisibility;
        }

        internal string Key { get; }

        internal bool IsSet { get; }

        internal bool BeforeVisibility { get; }

        internal Task Reached => _reached.Task;

        internal async Task PauseAsync()
        {
            _reached.TrySetResult();
            await _resume.Task;
        }

        internal void Resume() => _resume.TrySetResult();
    }

    private sealed class MemoryDeviceKeyStore : IAndroidDeviceKeyStore, IDisposable
    {
        private readonly Dictionary<string, RSA> _keys = new(StringComparer.Ordinal);

        internal string? FailDeleteAlias { get; set; }

        public Task<AndroidDevicePublicKey> CreateAsync(
            string alias,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RSA key = RSA.Create(2048);
            _keys.Add(alias, key);
            return Task.FromResult(new AndroidDevicePublicKey(
                AndroidDeviceKeyAvailability.Available,
                Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())));
        }

        public Task<AndroidDevicePublicKey> GetPublicKeyAsync(
            string alias,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_keys.TryGetValue(alias, out RSA? key)
                ? new AndroidDevicePublicKey(
                    AndroidDeviceKeyAvailability.Available,
                    Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()))
                : new AndroidDevicePublicKey(AndroidDeviceKeyAvailability.Missing));
        }

        public Task<byte[]> SignAsync(
            string alias,
            ReadOnlyMemory<byte> payload,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_keys.TryGetValue(alias, out RSA? key))
            {
                throw new AndroidDeviceRelinkRequiredException(
                    AndroidDeviceKeyAvailability.Missing,
                    "Test key missing.");
            }
            return Task.FromResult(key.SignData(
                payload.Span,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1));
        }

        public Task DeleteAsync(string alias, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(FailDeleteAlias, alias, StringComparison.Ordinal))
            {
                throw new CryptographicException("Injected Android Keystore deletion failure.");
            }
            if (_keys.Remove(alias, out RSA? key))
            {
                key.Dispose();
            }
            return Task.CompletedTask;
        }

        internal bool Contains(string alias) => _keys.ContainsKey(alias);

        public void Dispose()
        {
            foreach (RSA key in _keys.Values)
            {
                key.Dispose();
            }
            _keys.Clear();
        }
    }

    private sealed class StubSystemService : IAndroidSystemService
    {
        private readonly Func<Uri, bool> _openUri;

        internal StubSystemService(Func<Uri, bool>? openUri = null)
        {
            _openUri = openUri ?? (_ => true);
        }

        internal List<Uri> OpenedUris { get; } = [];

        public Task<bool> OpenUriAsync(Uri uri)
        {
            OpenedUris.Add(uri);
            return Task.FromResult(_openUri(uri));
        }

        public Task<AndroidUpdateCheckResult> CheckForUpdatesAsync()
            => Task.FromResult(AndroidUpdateCheckResult.Unavailable);

        public Task ShareTextAsync(string text) => Task.CompletedTask;

        public Task<bool> PrintPdfAsync(
            string fileName,
            string contentBase64,
            string title,
            CancellationToken cancellationToken)
            => Task.FromResult(false);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _response;

        internal RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> response)
        {
            _response = (request, _) => Task.FromResult(response(request));
        }

        internal RecordingHandler(
            Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> response)
        {
            _response = response;
        }

        internal List<ObservedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            AuthenticationHeaderValue? authorization = request.Headers.Authorization;
            byte[] bodyBytes = request.Content is null
                ? []
                : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            string body = Encoding.UTF8.GetString(bodyBytes);
            Requests.Add(new ObservedRequest(
                request.RequestUri ?? throw new InvalidOperationException("Request URI is required."),
                body,
                bodyBytes,
                authorization?.Scheme,
                authorization?.Parameter,
                request.ToString(),
                request.Content?.Headers.ContentType?.ToString(),
                Header(request, AndroidAccountLinkRequestAuthority.SchemeHeader),
                Header(request, AndroidAccountLinkRequestAuthority.InstallationHeader),
                Header(request, AndroidAccountLinkRequestAuthority.GrantHeader),
                Header(request, AndroidAccountLinkRequestAuthority.PacketKeyHeader),
                Header(request, AndroidAccountLinkRequestAuthority.IssuedHeader),
                Header(request, AndroidAccountLinkRequestAuthority.SignatureHeader)));
            HttpResponseMessage response = await _response(request, cancellationToken);
            response.RequestMessage = request;
            return response;
        }

        private static string? Header(HttpRequestMessage request, string name)
            => request.Headers.TryGetValues(name, out IEnumerable<string>? values)
                ? values.SingleOrDefault()
                : null;
    }

    private sealed class HeadersOnlyContent : HttpContent
    {
        private readonly byte[] _payload;

        internal HeadersOnlyContent(string json)
        {
            _payload = Encoding.UTF8.GetBytes(json);
            Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        internal int SerializeCalls { get; private set; }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            SerializeCalls++;
            throw new InvalidOperationException("Response body was buffered before headers returned.");
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override Task<Stream> CreateContentReadStreamAsync()
            => Task.FromResult<Stream>(new NonSeekableReadStream(_payload));
    }

    private sealed class DisposalTrackingContent : HttpContent
    {
        internal bool IsDisposed { get; private set; }

        protected override Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context)
            => Task.CompletedTask;

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = disposing;
            base.Dispose(disposing);
        }
    }

    private sealed class NonSeekableReadStream : Stream
    {
        private readonly byte[] _payload;
        private int _position;

        internal NonSeekableReadStream(byte[] payload)
        {
            _payload = payload;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int available = Math.Min(count, _payload.Length - _position);
            if (available <= 0)
            {
                return 0;
            }
            _payload.AsSpan(_position, available).CopyTo(buffer.AsSpan(offset, available));
            _position += available;
            return available;
        }

        public override int Read(Span<byte> buffer)
        {
            int available = Math.Min(buffer.Length, _payload.Length - _position);
            if (available <= 0)
            {
                return 0;
            }
            _payload.AsSpan(_position, available).CopyTo(buffer);
            _position += available;
            return available;
        }

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
            => ValueTask.FromResult(Read(buffer.Span));

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class OversizedJsonReadStream : Stream
    {
        private static readonly byte[] Prefix = Encoding.UTF8.GetBytes("{\"items\":[\"");
        private static readonly byte[] Suffix = Encoding.UTF8.GetBytes("\"]}");
        private readonly long _repeatedBytes;
        private long _position;

        internal OversizedJsonReadStream(long repeatedBytes)
        {
            _repeatedBytes = repeatedBytes;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
            => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            int written = 0;
            while (!buffer.IsEmpty && _position < Prefix.Length + _repeatedBytes + Suffix.Length)
            {
                if (_position < Prefix.Length)
                {
                    int length = (int)Math.Min(buffer.Length, Prefix.Length - _position);
                    Prefix.AsSpan((int)_position, length).CopyTo(buffer);
                    _position += length;
                    written += length;
                    buffer = buffer[length..];
                    continue;
                }

                long repeatedEnd = Prefix.Length + _repeatedBytes;
                if (_position < repeatedEnd)
                {
                    int length = (int)Math.Min(buffer.Length, repeatedEnd - _position);
                    buffer[..length].Fill((byte)'x');
                    _position += length;
                    written += length;
                    buffer = buffer[length..];
                    continue;
                }

                int suffixOffset = (int)(_position - repeatedEnd);
                int suffixLength = Math.Min(buffer.Length, Suffix.Length - suffixOffset);
                Suffix.AsSpan(suffixOffset, suffixLength).CopyTo(buffer);
                _position += suffixLength;
                written += suffixLength;
                buffer = buffer[suffixLength..];
            }

            return written;
        }

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
            => ValueTask.FromResult(Read(buffer.Span));

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class FailingReadStream(Func<Exception> failure) : MemoryStream
    {
        public override bool CanSeek => false;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer,
            CancellationToken cancellationToken = default)
            => ValueTask.FromException<int>(failure());
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count,
            CancellationToken cancellationToken)
            => Task.FromException<int>(failure());
    }

    private sealed class NativeCancellationReadStream(Func<CancellationToken, Task> fail) : MemoryStream
    {
        public override bool CanSeek => false;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            await fail(cancellationToken);
            return 0;
        }
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count,
            CancellationToken cancellationToken)
        {
            await fail(cancellationToken);
            return 0;
        }
    }

    private sealed class NeverCompletingReadStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
            => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
