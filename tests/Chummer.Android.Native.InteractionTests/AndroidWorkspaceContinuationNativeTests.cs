using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Networking;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunAndroidContinuationNativeCasesAsync(string contentRoot)
    {
        await RunNativeContinuationCanceledAsync(contentRoot);
        await RunNativeContinuationRestoreAsync(contentRoot);
        await RunNativeContinuationLegacyAsync(contentRoot);
        foreach (bool returnToOwner in new[] { false, true })
            await RunNativeContinuationDialogOwnerAsync(contentRoot, returnToOwner);
        foreach (bool cancel in new[] { false, true })
            await RunNativeContinuationPostcommitAsync(contentRoot, cancel);
        await RunNativeContinuationActivationOwnerAsync(contentRoot);
        await RunOnlineRunnerReviewCasesAsync(contentRoot);
        await RunAndroidCatalogSequencingCasesAsync(contentRoot);
        Console.WriteLine("PASS 14 actual native/Core continuation review, restore, receipt, sequencing and owner cases");
    }

    public static async Task RunOnlineRunnerReviewCasesAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
            using var review = await fixture.ReviewAsync();
            var navigation = new NavigationPage(new ContentPage()).Navigation;
            const string privateName = "Private runner from the first account";
            async Task<(Task<bool> Decision, OnlineRunnerReviewPage Page)> OpenAsync()
            {
                var decision = OnlineRunnerReviewPage.ShowAsync(navigation, review, privateName);
                await ui.DrainDispatchedAsyncVoidAsync();
                var page = navigation.ModalStack.OfType<OnlineRunnerReviewPage>().Single();
                Require(!decision.IsCompleted && IssuedElements(page).OfType<Label>().Any(label =>
                    label.AutomationId == "online-runner-review-summary" && label.Text?.Contains(privateName) == true),
                    "The open review did not display the selected runner.");
                return (decision, page);
            }
            Button Action(Page page, string id) => IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == id);
            Task Click(Button button) => ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
            foreach (bool confirm in new[] { false, true })
            {
                var prompt = await OpenAsync();
                await Click(Action(prompt.Page, confirm ? "online-runner-confirm" : "online-runner-cancel"));
                Require(await prompt.Decision.WaitAsync(TimeSpan.FromSeconds(5)) == confirm && navigation.ModalStack.Count == 0,
                    "The ordinary restore decision was lost or the review stayed open.");
                fixture.AssertNoTarget();
            }
            var active = await OpenAsync();
            var staleConfirm = Action(active.Page, "online-runner-confirm");
            await fixture.Account.LinkAsync("native-continuation-B", "native-continuation-B");
            await ui.DrainDispatchedAsyncVoidAsync();
            void RequireCleared()
            {
                Require(!IssuedElements(active.Page).OfType<Label>().Any(l => l.Text?.Contains(privateName) == true)
                    && !IssuedElements(active.Page).Any(e => e.AutomationId is "online-runner-confirm" or "online-runner-review-summary"),
                    "An account change left the original runner or a usable restore action on screen.");
            }
            RequireCleared();
            Require(!await active.Decision.WaitAsync(TimeSpan.FromSeconds(5)), "An expired review returned approval.");
            var other = fixture.Account.Owner.Capture();
            Require(!new FileWorkspaceStore(fixture.Runtime.StateDirectory).Get(other.Owner, fixture.Id).Success,
                "A review created a runner for the other account.");
            await fixture.Account.LinkAsync("subject", "native-continuation-A2");
            await ui.DrainDispatchedAsyncVoidAsync();
            RequireCleared();
            await Click(staleConfirm);
            Require(!review.IsDisplayCurrent && !await active.Decision, "A stale button revived an earlier review.");
            fixture.AssertNoTarget();
            Console.WriteLine("PASS online restore review, explicit decisions and visible account retirement across A-B-A");
        });
        await ui.RunAsync(async () =>
        {
            // PopModalAsync can complete before Home reappears. Drive the real row,
            // then hold back the next appearance until the restore has finished.
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
            var home = new RunnersPage(fixture.Runtime.Coordinator);
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(home, "OnAppearing"));
            var row = IssuedElements(home).OfType<Button>().Single(b =>
                b.AutomationId == "home-online-rule-review-" + fixture.Character.WorkspaceId);
            Task opened = ui.BeginAsyncVoid(() => ((IButtonController)row).SendClicked());
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            while (!opened.IsCompleted && home.Navigation.ModalStack.Count == 0)
                await Task.Delay(10, timeout.Token);
            var page = home.Navigation.ModalStack.OfType<OnlineRunnerReviewPage>().Single();
            IssuedPageLifecycle(home, "OnDisappearing");
            var confirm = IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == "online-runner-confirm");
            ((IButtonController)confirm).SendClicked();
            await opened.WaitAsync(timeout.Token);
            await ui.DrainDispatchedAsyncVoidAsync();
            var restored = new FileWorkspaceStore(fixture.Runtime.StateDirectory).Get(fixture.Owner.Owner, fixture.Id).Value;
            Require(restored is { ContentRevision: 2, SavedRevision: 1, LocalHistory.LastRestore: not null }
                && restored.Document.AuxiliaryState.CharacterCreationBootstrapBinding is not null,
                "The approved restore was discarded while Home was waiting to reappear.");
            string saved = fixture.TargetBytes();
            await ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked());
            Require(fixture.TargetBytes() == saved && home.Navigation.ModalStack.Count == 0,
                "The detached action repeated a restore or reopened the comparison.");
            Console.WriteLine("PASS restore from the real online row before Home reappears, with one saved receipt");
        });
    }

    public static async Task RunAndroidCatalogSequencingCasesAsync(string contentRoot)
    {
        await RunNativeCatalogSingleAuthenticationAsync(contentRoot);
        await RunNativeCatalogUiLoadingAsync(contentRoot);
        await RunNativeCatalogEmptyUiAsync(contentRoot);
        await RunNativeRosterRetryUiAsync(contentRoot);
        await RunNativeRosterReconnectUiAsync(contentRoot);
        await RunNativeRosterReconnectManualUiAsync(contentRoot);
        await RunNativeRosterReconnectLifetimeUiAsync(contentRoot);
        await RunNativeRosterConnectivityUnavailableUiAsync(contentRoot);
        await RunNativeUnlinkOffUiAsync(contentRoot);
        await RunNativeCatalogDeadlineAsync(contentRoot);
        await RunNativeCatalogCredentialQueueCancellationAsync(contentRoot);
        await RunNativeCatalogCredentialReadCancellationAsync(contentRoot);
        await RunNativeCatalogRecoveryProbeCancellationAsync(contentRoot);
        foreach (bool runnersOnly in new[] { false, true })
        foreach (string ending in new[] { "complete", "cancel", "failure", "owner-b", "owner-aba" })
            await RunNativeCatalogSequencingAsync(contentRoot, ending, runnersOnly);
        Console.WriteLine("PASS 10 full-account/runner-only catalog sequencing cases");
    }

    private static async Task RunNativeCatalogSingleAuthenticationAsync(string contentRoot)
    {
        foreach (HttpStatusCode outcome in new[] { HttpStatusCode.OK, HttpStatusCode.Unauthorized,
                     HttpStatusCode.Forbidden, HttpStatusCode.Conflict })
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
            int statuses = fixture.Account.SignedStatuses;
            int lists = fixture.Account.SignedLists;
            int groups = fixture.Account.SignedGroupLists;
            var previous = fixture.Runtime.Coordinator.OnlineCharacters.ToArray();
            fixture.Account.ListStatus = outcome;
            bool rejected = false;
            try { await fixture.Runtime.Coordinator.RefreshOnlineRunnersAsync(); }
            catch (Exception error) when (error is UnauthorizedAccessException or InvalidDataException)
            { rejected = true; }
            Require(fixture.Account.SignedStatuses == statuses && fixture.Account.SignedLists == lists + 1
                && fixture.Account.SignedGroupLists == groups,
                "A ready, owner-bound runner catalog issued a redundant grant-status preflight or skipped signed authentication.");
            Require(rejected == (outcome != HttpStatusCode.OK), "A rejected signed roster was presented as loaded.");
            if (outcome == HttpStatusCode.Unauthorized)
                Require(!fixture.Account.Service.Snapshot.IsLinked
                    && !fixture.Runtime.Coordinator.OnlineRunnersLoaded,
                    "A revoked exact grant left an authorized linked catalog.");
            else
                Require(fixture.Account.Service.Snapshot.IsLinked && fixture.Account.Owner.Capture() == fixture.Owner,
                    "A successful read, scope denial or data conflict cleared the current account.");
            if (outcome is HttpStatusCode.Forbidden or HttpStatusCode.Conflict)
                Require(fixture.Runtime.Coordinator.OnlineCharacters.SequenceEqual(previous),
                    "A denied read replaced the previously admitted catalog.");
        }
        Console.WriteLine("PASS catalog uses one signed read; exact revocation clears, scope/CAS rejection preserves credentials");
    }

    private static async Task RunNativeCatalogUiLoadingAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
            fixture.Account.ForbiddenContext = ui;
            foreach (string entry in new[] { "runners", "campaign-button", "campaign-toolbar" })
            foreach (string ending in entry == "runners"
                ? new[] { "cancel", "departure", "complete" }
                : new[] { "cancel", "other-control", "departure", "complete" })
            {
                NativePageBase page = entry == "runners"
                    ? new RunnersPage(fixture.Runtime.Coordinator)
                    : new CampaignPage(fixture.Runtime.Coordinator);
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                var button = IssuedElements(page).OfType<Button>()
                    .Single(item => entry == "runners"
                        ? item.AutomationId == "home-load-online-runners"
                        : item.Text == "Load groups");
                ToolbarItem? toolbar = page.ToolbarItems.SingleOrDefault();
                string originalLabel = button.Text;
                string? originalToolbarLabel = toolbar?.Text;
                void TapButton() => ((IButtonController)button).SendClicked();
                void TapToolbar() => toolbar!.Command.Execute(null);
                Action start = entry == "campaign-toolbar" ? TapToolbar : TapButton;
                var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                fixture.Account.ListEntered = entered;
                fixture.Account.ReleaseList = release;
                fixture.Account.FailGroups = entry == "runners";
                int groups = fixture.Account.SignedGroupLists;
                int lists = fixture.Account.SignedLists;
                var previousCharacters = fixture.Runtime.Coordinator.OnlineCharacters.ToArray();
                Task load = ui.BeginAsyncVoid(start);
                try
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    Require(fixture.Account.UiReads == 0, "Manual account refresh performed credential/HTTP work on the UI context.");
                    Require(button.IsEnabled && button.Text.Contains("Cancel", StringComparison.Ordinal),
                        "An in-flight account load has no enabled cancellation affordance.");
                    Require(toolbar is null || toolbar.IsEnabled
                        && toolbar.Text.Contains("Cancel", StringComparison.Ordinal),
                        "Campaign toolbar does not expose the same cancel action as its page button.");
                    if (ending == "cancel") start();
                    else if (ending == "other-control")
                    {
                        if (entry == "campaign-toolbar") TapButton();
                        else TapToolbar();
                    }
                    else if (ending == "departure") IssuedPageLifecycle(page, "OnDisappearing");
                    else release.TrySetResult();
                    await load.WaitAsync(TimeSpan.FromSeconds(5));
                    Require(button.Text == originalLabel && button.IsEnabled,
                        "The account button stayed loading after completion/cancellation/departure.");
                    Require(toolbar is null || toolbar.Text == originalToolbarLabel && toolbar.IsEnabled,
                        "Campaign toolbar stayed loading after completion/cancellation/departure.");
                    Require(fixture.Account.SignedGroupLists == groups + (ending == "complete" && entry != "runners" ? 1 : 0),
                        "Runner-only, canceled or departed loading dispatched unrelated account requests.");
                    Require(fixture.Account.SignedLists == lists + 1,
                        "Loading runners skipped or replayed the actual signed roster read.");
                    if (ending == "complete")
                        Require(fixture.Runtime.Coordinator.OnlineCharacters.Count == previousCharacters.Length
                            && !ReferenceEquals(fixture.Runtime.Coordinator.OnlineCharacters[0], previousCharacters[0]),
                            "A successful roster read left the previous catalog instead of publishing the new one.");
                    bool actionRan = false;
                    await (Task)typeof(NativePageBase).GetMethod("RunAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(page, new object[] { (Func<Task>)(() => { actionRan = true; return Task.CompletedTask; }) })!;
                    Require(actionRan, "Account loading left the page action gate stuck.");
                }
                finally
                {
                    release.TrySetResult();
                    await load.WaitAsync(TimeSpan.FromSeconds(5));
                    IssuedPageLifecycle(page, "OnDisappearing");
                }
                Console.WriteLine("PASS actual MAUI account loading: " + entry + "/" + ending);
            }
        });
    }

    private static async Task RunNativeRosterRetryUiAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot, preloadRoster: false);
            var page = new RunnersPage(fixture.Runtime.Coordinator);
            Button Refresh() => IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == "home-load-online-runners");
            string retry = PhoneStrings.Get("HomeOnlineRetry", "Retry online runners");
            fixture.Account.ListStatus = HttpStatusCode.ServiceUnavailable;
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
            Require(fixture.Account.SignedLists == 1 && !fixture.Runtime.Coordinator.OnlineRunnersLoaded
                && Refresh().Text == retry, "A failed online read offered no retry.");
            fixture.Account.ListStatus = HttpStatusCode.OK;
            fixture.Account.Rows = new JsonArray();
            await ui.BeginAsyncVoid(((IButtonController)Refresh()).SendClicked).WaitAsync(TimeSpan.FromSeconds(5));
            Require(fixture.Runtime.Coordinator.OnlineRunnersLoaded && Refresh().Text == PhoneStrings.Get("Refresh", "Refresh"),
                "A successful empty online retry still displayed failure.");
            IssuedPageLifecycle(page, "OnDisappearing");

            await using var other = await NativeContinuationFixture.CreateAsync(contentRoot, preloadRoster: false);
            page = new RunnersPage(other.Runtime.Coordinator);
            other.Account.ListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            other.Account.ReleaseList = new(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                await other.Account.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Require(Refresh().Text != retry, "Retry appeared before the first read finished.");
                await ui.BeginAsyncVoid(((IButtonController)Refresh()).SendClicked);
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                Require(Refresh().Text == PhoneStrings.Get("Refresh", "Refresh"), "Cancellation was displayed as a failure.");
            }
            finally
            {
                other.Account.ReleaseList.TrySetResult();
                IssuedPageLifecycle(page, "OnDisappearing");
            }
        });
        Console.WriteLine("PASS Home online roster retry follows failure only.");
    }

    private static async Task RunNativeRosterReconnectUiAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        foreach (bool succeeds in new[] { false, true })
        await ui.RunAsync(async () =>
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot, preloadRoster: false);
            var connectivity = new NativeRosterConnectivity { Access = NetworkAccess.Internet };
            var page = new HomePage(fixture.Runtime.Coordinator, connectivity);
            fixture.Account.ListStatus = HttpStatusCode.ServiceUnavailable;
            try
            {
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                connectivity.Raise(NetworkAccess.Internet);
                connectivity.Raise(NetworkAccess.Unknown);
                connectivity.Raise(NetworkAccess.Internet);
                IssuedPageLifecycle(page, "Refresh");
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(fixture.Account.SignedLists == 1 && connectivity.Subscribers == 1 && connectivity.Adds == 1,
                    "Rendering, repeated Internet or unknown connectivity retried or subscribed again.");

                fixture.Account.ListStatus = succeeds ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable;
                fixture.Account.Rows = new JsonArray();
                connectivity.Raise(NetworkAccess.None);
                connectivity.Raise(NetworkAccess.Internet);
                connectivity.Raise(NetworkAccess.Internet);
                await ui.DrainDispatchedAsyncVoidAsync();
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                await ui.DrainDispatchedAsyncVoidAsync();
                Button refresh = IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == "home-load-online-runners");
                Require(fixture.Account.SignedLists == 2 && fixture.Runtime.Coordinator.OnlineRunnersLoaded == succeeds
                    && refresh.Text == (succeeds ? PhoneStrings.Get("Refresh", "Refresh")
                        : PhoneStrings.Get("HomeOnlineRetry", "Retry online runners")),
                    "Restored Internet did not make exactly one bounded roster retry with the correct result.");
                connectivity.Raise(NetworkAccess.Local);
                connectivity.Raise(NetworkAccess.Internet);
                connectivity.Raise(NetworkAccess.ConstrainedInternet);
                connectivity.Raise(NetworkAccess.Internet);
                IssuedPageLifecycle(page, "Refresh");
                await ui.DrainDispatchedAsyncVoidAsync();
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                Require(fixture.Account.SignedLists == 2 && fixture.Account.SignedGroupLists == 0
                    && connectivity.Subscribers == 1 && connectivity.Adds == 1,
                    "A connectivity flap, failed retry or render repeated the roster read or read campaigns.");
                fixture.AssertNoTarget();
            }
            finally
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                Require(connectivity.Subscribers == 0, "Home retained its connectivity subscription after departure.");
            }
        });
        Console.WriteLine("PASS Home reconnect retries a failed roster once, with no render/event/flap duplicates.");
    }

    private static async Task RunNativeRosterReconnectManualUiAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        foreach (bool initiallyLoading in new[] { false, true })
        await ui.RunAsync(async () =>
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot, preloadRoster: false);
            var connectivity = new NativeRosterConnectivity();
            var page = new HomePage(fixture.Runtime.Coordinator, connectivity);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.Account.ListEntered = entered;
            fixture.Account.ReleaseList = release;
            fixture.Account.ListStatus = initiallyLoading ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable;
            Task manual = Task.CompletedTask;
            try
            {
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                if (initiallyLoading)
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    connectivity.Raise(NetworkAccess.Internet);
                    await Task.Yield();
                    Require(fixture.Account.SignedLists == 1, "Restoration duplicated an unfinished initial roster read.");
                    connectivity.Raise(NetworkAccess.None);
                }
                else await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                fixture.Account.ListStatus = HttpStatusCode.OK;
                // Queue restoration before the user's tap; the manual refresh or
                // cancellation must own recovery even when the callback runs later.
                connectivity.Raise(NetworkAccess.Internet);
                Button refresh = IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == "home-load-online-runners");
                manual = ui.BeginAsyncVoid(((IButtonController)refresh).SendClicked);
                if (!initiallyLoading) await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                connectivity.Raise(NetworkAccess.None);
                connectivity.Raise(NetworkAccess.Internet);
                await Task.Yield();
                release.TrySetResult();
                await manual.WaitAsync(TimeSpan.FromSeconds(5));
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                await ui.DrainDispatchedAsyncVoidAsync();
                connectivity.Raise(NetworkAccess.None);
                connectivity.Raise(NetworkAccess.Internet);
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(fixture.Account.SignedLists == (initiallyLoading ? 1 : 2)
                    && fixture.Runtime.Coordinator.OnlineRunnersLoaded == !initiallyLoading,
                    "Restoration duplicated a manual retry or restarted an explicitly canceled read.");
            }
            finally
            {
                release.TrySetResult();
                await manual.WaitAsync(TimeSpan.FromSeconds(5));
                IssuedPageLifecycle(page, "OnDisappearing");
            }
        });
        Console.WriteLine("PASS queued reconnect yields to manual roster refresh and cancellation.");
    }

    private static async Task RunNativeRosterReconnectLifetimeUiAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        foreach (bool changeOwner in new[] { false, true })
        await ui.RunAsync(async () =>
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot, preloadRoster: false);
            var connectivity = new NativeRosterConnectivity();
            var page = new HomePage(fixture.Runtime.Coordinator, connectivity);
            fixture.Account.ListStatus = HttpStatusCode.ServiceUnavailable;
            try
            {
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                Action stale = connectivity.Capture(NetworkAccess.Internet);
                if (changeOwner)
                {
                    foreach (string subject in new[] { "native-reconnect-B", "subject" })
                    {
                        await fixture.Account.LinkAsync(subject, "native-reconnect-" + subject);
                        await fixture.Runtime.Coordinator.InitializeAsync();
                        IssuedPageLifecycle(page, "Refresh");
                        await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                        await ui.DrainDispatchedAsyncVoidAsync();
                        int lists = fixture.Account.SignedLists;
                        stale();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(fixture.Account.SignedLists == lists && connectivity.Subscribers == 1,
                            "A departed owner's connectivity callback retried after an owner switch or ABA return.");
                    }
                    Require(connectivity.Removes == connectivity.Adds - 1,
                        "Switching roster owner retained an earlier connectivity subscription.");
                }
                else
                {
                    connectivity.Raise(NetworkAccess.Internet);
                    IssuedPageLifecycle(page, "OnDisappearing");
                    stale();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(fixture.Account.SignedLists == 1 && connectivity.Subscribers == 0,
                        "A queued or detached callback retried after Home departed.");
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                    stale();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(fixture.Account.SignedLists == 2 && connectivity.Subscribers == 1 && connectivity.Adds == 2,
                        "A new appearance duplicated subscriptions or revived an old callback.");
                }
                int before = fixture.Account.SignedLists;
                connectivity.Raise(NetworkAccess.None);
                connectivity.Raise(NetworkAccess.Internet);
                await ui.DrainDispatchedAsyncVoidAsync();
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                Require(fixture.Account.SignedLists == before + 1,
                    "A new owner/appearance did not receive its own bounded reconnect recovery.");
            }
            finally
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                Require(connectivity.Subscribers == 0 && connectivity.Adds == connectivity.Removes,
                    "Home leaked a connectivity subscription across lifetimes.");
            }
        });
        Console.WriteLine("PASS reconnect callbacks are fenced and detached across departure, return and owner ABA.");
    }

    private static async Task RunNativeRosterConnectivityUnavailableUiAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        foreach (bool unavailableOnSubscribe in new[] { false, true })
        await ui.RunAsync(async () =>
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot, preloadRoster: false);
            var connectivity = new NativeRosterConnectivity
            {
                UnavailableOnRead = !unavailableOnSubscribe, UnavailableOnSubscribe = unavailableOnSubscribe
            };
            var page = new HomePage(fixture.Runtime.Coordinator, connectivity);
            fixture.Account.ListStatus = HttpStatusCode.ServiceUnavailable;
            try
            {
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                fixture.Account.ListStatus = HttpStatusCode.OK;
                Button refresh = IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == "home-load-online-runners");
                await ui.BeginAsyncVoid(((IButtonController)refresh).SendClicked).WaitAsync(TimeSpan.FromSeconds(5));
                Require(fixture.Account.SignedLists == 2 && fixture.Runtime.Coordinator.OnlineRunnersLoaded
                    && connectivity.Subscribers == 0, "Unavailable MAUI connectivity broke initial loading or manual retry.");
            }
            finally { IssuedPageLifecycle(page, "OnDisappearing"); }
        });
        Console.WriteLine("PASS unavailable managed-host connectivity preserves initial roster load and manual retry.");
    }

    private sealed class NativeRosterConnectivity : IConnectivity
    {
        private EventHandler<ConnectivityChangedEventArgs>? _changed;
        internal NetworkAccess Access = NetworkAccess.None;
        internal bool UnavailableOnRead;
        internal bool UnavailableOnSubscribe;
        internal int Adds;
        internal int Removes;
        internal int Subscribers => _changed?.GetInvocationList().Length ?? 0;
        public NetworkAccess NetworkAccess => UnavailableOnRead
            ? throw new Microsoft.Maui.ApplicationModel.NotImplementedInReferenceAssemblyException() : Access;
        public IEnumerable<ConnectionProfile> ConnectionProfiles => [];
        public event EventHandler<ConnectivityChangedEventArgs> ConnectivityChanged
        {
            add
            {
                _changed += value;
                Adds++;
                if (UnavailableOnSubscribe) throw new PlatformNotSupportedException();
            }
            remove { _changed -= value; Removes++; }
        }
        internal Action Capture(NetworkAccess access)
        {
            var handlers = _changed;
            return () => handlers?.Invoke(this, new ConnectivityChangedEventArgs(access, []));
        }
        internal void Raise(NetworkAccess access)
        {
            Access = access;
            Capture(access)();
        }
    }

    private static async Task RunNativeCatalogEmptyUiAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot, preloadRoster: false);
            fixture.Account.Rows = new JsonArray();
            fixture.Account.FailGroups = true;
            fixture.Account.ForbiddenContext = ui;
            var page = new RunnersPage(fixture.Runtime.Coordinator);
            int before = fixture.Account.SignedLists;
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.Account.ListEntered = entered;
            fixture.Account.ReleaseList = release;
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(5));
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                var buttons = IssuedElements(page).OfType<Button>().ToArray();
                Require(buttons.Any(item => item.AutomationId == "home-new-runner" && item.IsEnabled)
                    && buttons.All(item => item.AutomationId != "home-check-pending-sync"),
                    "Automatic loading blocked local runners or asked the player to check an upload.");
                Require(buttons.Single(item => item.AutomationId == "home-load-online-runners").Text.Contains("Cancel"),
                    "The automatic roster read did not offer cancellation.");
                release.TrySetResult();
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                await (Task)typeof(NativePageBase).GetMethod("RunAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(page, new object[] { (Func<Task>)(() => Task.CompletedTask) })!;
                fixture.AssertNoTarget();
                Require(fixture.Account.UiReads == 0 && fixture.Account.SignedGroupLists == 0,
                    "Roster loading used the UI context or requested campaign data.");
                Require(fixture.Account.SignedLists == before + 1
                    && fixture.Runtime.Coordinator.OnlineCharacters.Count == 0,
                    "Empty-roster check did not complete the real signed list read.");
                Require(IssuedElements(page).OfType<Label>().Any(item =>
                        item.AutomationId == "home-online-runners-empty" && !string.IsNullOrWhiteSpace(item.Text))
                    && IssuedElements(page).OfType<Button>().Single(item =>
                        item.AutomationId == "home-load-online-runners").Text == "Refresh",
                    "A completed empty account roster looks like loading did nothing.");
                fixture.Account.ForbiddenContext = null;
                fixture.Account.ListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                fixture.Account.ReleaseList = new(TaskCreationOptions.RunContinuationsAsynchronously);
                await fixture.Account.LinkAsync("other-subject", "other-empty-roster-grant");
                await (Task)typeof(NativePageBase).GetMethod("RunAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(page, new object[] { (Func<Task>)(() => Task.CompletedTask) })!;
                Require(!IssuedElements(page).OfType<Label>().Any(item =>
                        item.AutomationId == "home-online-runners-empty"),
                    "An old account's empty-roster result survived an owner transition.");
                await fixture.Account.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                IssuedPageLifecycle(page, "OnDisappearing");
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                Require(!fixture.Runtime.Coordinator.OnlineRunnersLoaded
                    && fixture.Account.SignedLists == before + 2, "A departed page published or repeated its signed read.");
            }
            finally
            {
                release.TrySetResult();
                fixture.Account.ReleaseList?.TrySetResult();
                IssuedPageLifecycle(page, "OnDisappearing");
            }
            Console.WriteLine("PASS automatic linked roster, local availability, owner transition and departure");
        });
    }

    private static async Task RunNativeUnlinkOffUiAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
            fixture.Account.ForbiddenContext = ui;
            await fixture.Runtime.Coordinator.UnlinkAccountAsync();
            Require(fixture.Account.SignedRevokes == 1 && fixture.Account.RevokeDisposals == 1,
                "Unlink skipped or replayed the signed revoke or failed to dispose its response.");
            Require(fixture.Account.UiReads == 0 && fixture.Account.UiRevokeDisposals == 0,
                "Unlink performed credential/HTTP work or native response disposal on the UI context.");
            Require(fixture.Runtime.Coordinator.Account.Status == AndroidAccountLinkStatus.Unlinked
                && fixture.Runtime.Coordinator.OnlineCharacters.Count == 0,
                "Successful unlink did not publish the unlinked state and clear the old catalog.");
            Require(ReferenceEquals(SynchronizationContext.Current, ui),
                "The native unlink caller did not resume on its UI context.");
            Console.WriteLine("PASS native unlink off-UI signed request/disposal and owner cleanup");
        });
    }

    private static async Task RunNativeCatalogDeadlineAsync(string contentRoot)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Account.ListEntered = entered;
        fixture.Account.ReleaseList = release;
        var before = fixture.Runtime.Coordinator.OnlineCharacters.ToArray();
        int groups = fixture.Account.SignedGroupLists;
        var method = typeof(RunnerSessionCoordinator).GetMethod("RefreshLinkedDataWithBudgetAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        Task refresh = (Task)method.Invoke(fixture.Runtime.Coordinator,
            new object[] { TimeSpan.FromMilliseconds(500), CancellationToken.None })!;
        Exception? failure = null;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            bool duplicateRejected = false;
            try { await fixture.Runtime.Coordinator.RefreshLinkedDataAsync(); }
            catch (InvalidOperationException) { duplicateRejected = true; }
            Require(duplicateRejected, "Overlapping account loads were allowed to compete for signed reads.");
            try { await refresh.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (Exception error) { failure = error; }
            Require(failure is TimeoutException && failure.Message.Contains("Local runners", StringComparison.Ordinal),
                "Account deadline did not return a bounded, usable offline error.");
            Require(fixture.Account.SignedGroupLists == groups
                && fixture.Runtime.Coordinator.OnlineCharacters.SequenceEqual(before),
                "Timed-out loading dispatched another request or replaced the prior catalog.");
        }
        finally { release.TrySetResult(); }
        // A new explicit request, not automatic replay, must still work.
        await fixture.Runtime.Coordinator.RefreshLinkedDataAsync();
        Require(fixture.Account.SignedGroupLists == groups + 1, "Timeout leaked the account refresh gate.");
        Console.WriteLine("PASS bounded account refresh deadline, retained catalog and explicit retry");
    }

    private static async Task RunNativeCatalogCredentialQueueCancellationAsync(string contentRoot)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        var gate = (SemaphoreSlim)typeof(AndroidAccountLinkService).GetField("_credentialCommitGate",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.Account.Service)!;
        using var canceled = new CancellationTokenSource();
        await gate.WaitAsync();
        Task? pending = null;
        bool canceledBeforeWriterFinished = false;
        int before = fixture.Account.SignedLists;
        try
        {
            pending = ((IAndroidWorkspaceContinuationTransport)fixture.Account.Service)
                .ListContinuationsAsync(fixture.Owner, canceled.Token);
            Require(!pending.IsCompleted, "Credential queue cancellation did not actually wait for a writer.");
            canceled.Cancel();
            try { await pending.WaitAsync(TimeSpan.FromSeconds(2)); }
            catch (OperationCanceledException) { canceledBeforeWriterFinished = true; }
            catch (TimeoutException) { }
        }
        finally { gate.Release(); }
        try { await pending!; } catch (OperationCanceledException) { }
        Require(canceledBeforeWriterFinished && fixture.Account.Owner.Capture() == fixture.Owner
            && fixture.Account.Service.Snapshot.IsLinked && fixture.Account.SignedLists == before,
            "Canceled credential admission waited indefinitely, invalidated its owner, or dispatched a request.");
        Console.WriteLine("PASS cancellation leaves credential wait without clearing or changing the linked owner");
    }

    private static async Task RunNativeCatalogCredentialReadCancellationAsync(string contentRoot)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        using var canceled = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Account.Metadata.BeforeReadAsync = async key =>
        {
            if (key != "chummer.account.installation-id.v1") return;
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, canceled.Token);
        };
        int before = fixture.Account.SignedLists;
        Task pending = ((IAndroidWorkspaceContinuationTransport)fixture.Account.Service)
            .ListContinuationsAsync(fixture.Owner, canceled.Token);
        try { await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
        finally { canceled.Cancel(); }
        try { await pending; } catch (OperationCanceledException) { }
        Require(fixture.Account.Owner.Capture() == fixture.Owner && fixture.Account.Service.Snapshot.IsLinked
            && fixture.Account.SignedLists == before,
            "Canceling a credential read revoked the known owner or dispatched a signed request.");
        fixture.Account.Metadata.BeforeReadAsync = null;
        await fixture.Runtime.Coordinator.RefreshLinkedDataAsync();
        Console.WriteLine("PASS canceled credential read retains owner and permits an explicit later load");
    }

    private static async Task RunNativeCatalogRecoveryProbeCancellationAsync(string contentRoot)
    {
        foreach (string entry in new[] { "refresh-cancel", "refresh-deadline", "local-identity", "continuations" })
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
            using var canceled = new CancellationTokenSource();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var before = fixture.Account.Metadata.Rows.ToDictionary(item => item.Key, item => item.Value);
            int requests = fixture.Account.SignedLists + fixture.Account.SignedGroupLists;
            fixture.Account.Metadata.BeforeReadWithCancellationAsync = async (key, token) =>
            {
                if (key != "chummer.account.staged-grant-commit.v1") return;
                entered.TrySetResult();
                await release.Task.WaitAsync(token);
            };
            Task pending = entry switch
            {
                "local-identity" => ((IAndroidAccountLocalIdentityInitializer)fixture.Account.Service)
                    .InitializeLocalIdentityAsync(canceled.Token),
                "continuations" => ((IAndroidWorkspaceContinuationTransport)fixture.Account.Service)
                    .ListContinuationsAsync(fixture.Owner, canceled.Token),
                "refresh-deadline" => (Task)typeof(RunnerSessionCoordinator)
                    .GetMethod("RefreshLinkedDataWithBudgetAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(fixture.Runtime.Coordinator, new object[] { TimeSpan.FromMilliseconds(500), canceled.Token })!,
                _ => fixture.Runtime.Coordinator.RefreshLinkedDataAsync(canceled.Token)
            };
            Exception? failure = null;
            bool returnedBeforeStorageReleased;
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                if (entry != "refresh-deadline") canceled.Cancel();
                try { await pending.WaitAsync(TimeSpan.FromSeconds(2)); }
                catch (Exception error) { failure = error; }
                returnedBeforeStorageReleased = pending.IsCompleted;
            }
            finally
            {
                release.TrySetResult();
                try { await pending.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (OperationCanceledException) { }
                catch (TimeoutException) { }
                fixture.Account.Metadata.BeforeReadWithCancellationAsync = null;
            }
            Require(returnedBeforeStorageReleased
                && (entry == "refresh-deadline" ? failure is TimeoutException : failure is OperationCanceledException),
                "Read-only staged-credential probe ignored account cancellation/deadline: " + entry);
            Require(fixture.Account.Owner.Capture() == fixture.Owner && fixture.Account.Service.Snapshot.IsLinked
                && fixture.Account.Metadata.Rows.Count == before.Count
                && before.All(item => fixture.Account.Metadata.Rows.GetValueOrDefault(item.Key) == item.Value)
                && fixture.Account.SignedLists + fixture.Account.SignedGroupLists == requests,
                "Canceled recovery probe changed credentials/owner or dispatched follow-on requests: " + entry);
            await fixture.Runtime.Coordinator.RefreshLinkedDataAsync();
            Require(fixture.Account.SignedLists + fixture.Account.SignedGroupLists == requests + 2,
                "Canceled recovery probe leaked an account gate: " + entry);
            Console.WriteLine("PASS read-only recovery probe cancellation preserves owner and later explicit load: " + entry);
        }
    }

    private static async Task RunNativeCatalogSequencingAsync(string contentRoot, string ending, bool runnersOnly)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Account.ListEntered = entered;
        fixture.Account.ReleaseList = release;
        fixture.Account.FailList = ending == "failure";
        int groupsBefore = fixture.Account.SignedGroupLists;
        Task refresh = runnersOnly
            ? fixture.Runtime.Coordinator.RefreshOnlineRunnersAsync(cancellation.Token)
            : fixture.Runtime.Coordinator.RefreshLinkedDataAsync(cancellation.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Require(fixture.Account.SignedGroupLists == groupsBefore,
                "Group admission overlapped the in-flight continuation read.");
            if (ending == "cancel") cancellation.Cancel();
            if (ending.StartsWith("owner-", StringComparison.Ordinal))
            {
                await fixture.Account.LinkAsync("sequence-B", "sequence-B");
                if (ending == "owner-aba") await fixture.Account.LinkAsync("subject", "sequence-A2");
            }
        }
        finally { release.TrySetResult(); }

        Exception? failure = null;
        try { await refresh.WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (Exception error) { failure = error; }
        Require(ending switch
        {
            "cancel" => failure is OperationCanceledException,
            "failure" => failure is HttpRequestException,
            "owner-b" or "owner-aba" => failure is UnauthorizedAccessException,
            _ => failure is null
        }, "Catalog sequencing lost the expected failure/cancellation contract: " + failure?.GetType().Name);
        Require(fixture.Account.SignedGroupLists == groupsBefore + (ending == "complete" && !runnersOnly ? 1 : 0),
            "A failed, cancelled or retired-owner continuation dispatched a follow-on signed group request.");
        if (ending == "complete")
            Require(fixture.Runtime.Coordinator.OnlineCharacters.Count == 2,
                "Successful sequential reads did not publish the complete native catalog.");
        if (ending.StartsWith("owner-", StringComparison.Ordinal))
            Require(!fixture.Runtime.Coordinator.HasCompleteOnlineContinuation(fixture.Character),
                "Old-owner catalog survived a credential transition during the sequential read.");
        Console.WriteLine("PASS native catalog sequencing: " + (runnersOnly ? "runners/" : "account/") + ending);
    }

    private static async Task RunNativeContinuationCanceledAsync(string contentRoot)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        using var review = await fixture.ReviewAsync();
        fixture.AssertNoTarget();
        var canceled = await fixture.Runtime.Coordinator.ConfirmOnlineAsync(review, explicitlyConfirmed: false);
        Require(canceled.Restore.Outcome == WorkspaceContinuationRestoreOutcome.Canceled
            && canceled.Restore.Receipt is null && canceled.Activation is null && !review.CanConfirm,
            "An unconfirmed native continuation review mutated state or retained a reusable admission.");
        fixture.AssertNoTarget();
        var reused = await fixture.Runtime.Coordinator.ConfirmOnlineAsync(review, explicitlyConfirmed: true);
        Require(reused.Restore.Outcome == WorkspaceContinuationRestoreOutcome.ReviewConsumed,
            "A canceled native review could be reused to restore the workspace.");
        fixture.AssertNoTarget();
        Console.WriteLine("PASS actual native continuation review/cancel remains read-only and consumes its opaque handle");
    }

    private static async Task RunNativeContinuationRestoreAsync(string contentRoot)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        using var review = await fixture.ReviewAsync();
        var restored = await fixture.Runtime.Coordinator.ConfirmOnlineAsync(review, explicitlyConfirmed: true);
        fixture.AssertRestored(restored.Restore);
        Require(restored.Activation is not null
            && fixture.Runtime.Coordinator.IsWorkspaceActivationCurrent(restored.Activation, NativeWorkspaceActivationKind.OnlineCharacter)
            && fixture.Runtime.Coordinator.State.ContentRevision == 2
            && fixture.Runtime.Coordinator.State.SavedRevision == 1,
            "The actual native/Core restore did not activate the exact owner-scoped dirty Bootstrap workspace.");
        string after = fixture.TargetBytes();
        var reused = await fixture.Runtime.Coordinator.ConfirmOnlineAsync(review, explicitlyConfirmed: true);
        Require(reused.Restore.Outcome == WorkspaceContinuationRestoreOutcome.ReviewConsumed
            && fixture.TargetBytes() == after, "A consumed native handle repeated the canonical restore.");
        Console.WriteLine("PASS actual native owner-scoped restore preserves full Bootstrap auxiliary state, dirty revisions and exact snapshot identity");
    }

    private static async Task RunNativeContinuationLegacyAsync(string contentRoot)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        var coordinator = fixture.Runtime.Coordinator;
        AndroidOnlineCharacter legacy = coordinator.OnlineCharacters.Single(item => item.WorkspaceId == "native-legacy-runner");
        Require(coordinator.OnlineCharacters.Count == 2
            && !coordinator.HasCompleteOnlineContinuation(legacy)
            && coordinator.HasCompleteOnlineContinuation(fixture.Character),
            "The actual catalog hid legacy rows or enabled their XML as a complete restore source.");
        Require(await coordinator.ReviewOnlineAsync(legacy) is null
            && await coordinator.OpenOnlineAsync(legacy) is null,
            "A legacy XML-only row reached either review admission or the retired automatic importer.");
        fixture.AssertNoTarget();
        Require(new FileWorkspaceStore(fixture.Runtime.StateDirectory).List(fixture.Owner.Owner).Count == 0,
            "The legacy compatibility entry point imported a different workspace identity.");
        Console.WriteLine("PASS actual signed catalog shows but disables XML-only rows; old online import is non-mutating");
    }

    private static async Task RunNativeContinuationDialogOwnerAsync(string contentRoot, bool returnToOwner)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        using var review = await fixture.ReviewAsync();
        await fixture.Account.LinkAsync("native-continuation-B", "native-continuation-B");
        if (returnToOwner) await fixture.Account.LinkAsync("subject", "native-continuation-A2");
        var result = await fixture.Runtime.Coordinator.ConfirmOnlineAsync(review, explicitlyConfirmed: true);
        Require(result.Restore.Outcome == WorkspaceContinuationRestoreOutcome.Conflict && result.Restore.Receipt is null
            && result.Activation is null && !fixture.Runtime.Coordinator.HasCompleteOnlineContinuation(fixture.Character),
            "A real account change during the confirmation dialog retained an old native restore admission.");
        fixture.AssertNoTarget();
        var current = fixture.Account.Owner.Capture();
        Require(!new FileWorkspaceStore(fixture.Runtime.StateDirectory).Get(current.Owner, fixture.Id).Success,
            "The old confirmation was rebound to the replacement account's workspace partition.");
        Console.WriteLine("PASS actual native continuation dialog owner " + (returnToOwner ? "A-to-B-to-A" : "A-to-B") + " refuses restore");
    }

    private static async Task RunNativeContinuationPostcommitAsync(string contentRoot, bool cancel)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        using var review = await fixture.ReviewAsync();
        using var cancellation = new CancellationTokenSource();
        int afterCommitCallbacks = 0;
        EventHandler observer = (_, _) =>
        {
            var observed = new FileWorkspaceStore(fixture.Runtime.StateDirectory).Get(fixture.Owner.Owner, fixture.Id);
            if (observed.Value?.LocalHistory?.LastRestore is null) return;
            Interlocked.Increment(ref afterCommitCallbacks);
            if (cancel) cancellation.Cancel();
            else throw new InvalidOperationException("Synthetic native view failure after actual Core restore commit.");
        };
        fixture.Runtime.Coordinator.Changed += observer;
        NativeWorkspaceContinuationOpenResult restored;
        try
        {
            restored = await fixture.Runtime.Coordinator.ConfirmOnlineAsync(review, explicitlyConfirmed: true, cancellation.Token);
        }
        finally { fixture.Runtime.Coordinator.Changed -= observer; }
        Require(afterCommitCallbacks > 0,
            "The postcommit native failure injection never observed an actual persisted Core restore receipt.");
        fixture.AssertRestored(restored.Restore);
        Require(restored.Restore.Receipt is not null,
            "Display failure or cancellation replaced the successful native restore result with a retryable failure.");
        string bytes = fixture.TargetBytes();
        Require((await fixture.Runtime.Coordinator.ConfirmOnlineAsync(review, true)).Restore.Outcome
                == WorkspaceContinuationRestoreOutcome.ReviewConsumed && fixture.TargetBytes() == bytes,
            "A view failure permitted a second native restore attempt.");
        Console.WriteLine("PASS actual native committed receipt survives " + (cancel ? "postcommit cancellation" : "throwing Changed subscriber"));
    }

    private static async Task RunNativeContinuationActivationOwnerAsync(string contentRoot)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        using var review = await fixture.ReviewAsync();
        var restored = await fixture.Runtime.Coordinator.ConfirmOnlineAsync(review, true);
        fixture.AssertRestored(restored.Restore);
        var activation = restored.Activation
            ?? throw new InvalidOperationException("The successful native restore did not return an activation.");
        Require(fixture.Runtime.Coordinator.IsWorkspaceActivationCurrent(activation, NativeWorkspaceActivationKind.OnlineCharacter),
            "The stale-owner activation fixture never established a genuine successful current activation.");
        var activationGate = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_workspaceActivationGate",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.Runtime.Coordinator)!;
        await activationGate.WaitAsync();
        try
        {
            // Pause only the native selection/rebind queue, not the credential
            // lease. The real account transition must still complete normally.
            await fixture.Account.LinkAsync("native-activation-B", "native-activation-B");
            Require(activation.Matches(fixture.Runtime.Presenter.State, NativeWorkspaceActivationKind.OnlineCharacter),
                "The blocked presenter did not retain the original selection for this test.");
            Require(!activation.Matches(fixture.Runtime.Coordinator.State, NativeWorkspaceActivationKind.OnlineCharacter)
                && fixture.Runtime.Coordinator.State.WorkspaceId is null
                && !fixture.Runtime.Coordinator.IsWorkspaceActivationCurrent(activation, NativeWorkspaceActivationKind.OnlineCharacter),
                "The runner list exposed the retired owner while the presenter was waiting to switch.");
        }
        finally { activationGate.Release(); }
        Require(restored.Restore.Receipt is not null, "A later owner change discarded the completed restore receipt.");
        Console.WriteLine("PASS native routing rejects live-owner mismatch while genuine old-owner presenter state awaits rebind");
    }

    private sealed class NativeContinuationFixture : IAsyncDisposable
    {
        private readonly DirectoryInfo _sourceDirectory = Directory.CreateTempSubdirectory("android-native-continuation-source-");
        internal readonly NativeContinuationAccount Account = new();
        internal NativeRewardRuntime Runtime { get; private set; } = null!;
        internal OwnerContextStamp Owner { get; private set; }
        internal WorkspaceContinuationExport Exported { get; private set; } = null!;
        internal CharacterWorkspaceId Id => Exported.Snapshot.Workspace.Id;
        internal AndroidOnlineCharacter Character { get; private set; } = null!;

        internal static async Task<NativeContinuationFixture> CreateAsync(string contentRoot, bool preloadRoster = true)
        {
            var fixture = new NativeContinuationFixture();
            try
            {
                await fixture.Account.LinkAsync("subject", "native-continuation-A");
                fixture.Owner = fixture.Account.Owner.Capture();
                fixture.Runtime = new NativeRewardRuntime(contentRoot, linkedOwners: fixture.Account.Owner,
                    creationBootstrap: true, accountService: fixture.Account.Service);
                await fixture.Runtime.Coordinator.InitializeAsync();
                // Finish the genuine deferred account hydration before the
                // synchronous Core Bootstrap lease competes with credential IO.
                if (typeof(RunnerSessionCoordinator).GetField("_accountInitialization",
                        BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.Runtime.Coordinator) is Task startup)
                    await startup.WaitAsync(TimeSpan.FromSeconds(10));
                var source = new FileWorkspaceStore(fixture._sourceDirectory.FullName);
                IServiceProvider services = fixture.Runtime.Services;
                var bootstrap = new OwnerBoundCharacterCreationBootstrapService(new CharacterCreationBootstrapService(source,
                    services.GetRequiredService<IRulesetWorkspaceCodecResolver>(),
                    services.GetRequiredService<ICharacterFileQueries>(),
                    services.GetRequiredService<ICharacterSourceDataResolver>()), fixture.Account.Owner);
                Require(CharacterCreationBootstrapProfiles.TryResolveCanonicalSettingsProfileId(
                    CharacterCreationBuildMethods.Priority, out string profile), "The canonical Priority Bootstrap profile is missing.");
                var created = bootstrap.Create(fixture.Owner, new(CharacterCreationBootstrapSchemas.RequestV1,
                    CharacterCreationBootstrapStages.AwaitingFoundationSelection, "sr5", "Native full continuation", "Restore",
                    CharacterCreationBuildMethods.Priority, profile));
                Require(created.Outcome == CharacterCreationBootstrapOutcomes.Success && created.Value is not null,
                    "Actual owner-scoped source Bootstrap failed: " + string.Join(",", created.Blockers));
                CharacterWorkspaceId id = created.Value!.WorkspaceId;
                var initial = source.Get(fixture.Owner.Owner, id).Value!;
                Require(source.SaveCheckpoint(fixture.Owner.Owner, id, initial.ContentRevision).Success
                    && source.ReplaceWorkspaceDocument(fixture.Owner.Owner, id, initial.ContentRevision, initial.Document).Success,
                    "The actual Bootstrap source could not establish dirty content revision 2 / checkpoint 1.");
                var exported = new WorkspaceContinuationExportService(source, fixture.Account.Owner).Export(fixture.Owner, id);
                Require(exported.Success && exported.Value is not null, "Actual owner-leased source export failed.");
                fixture.Exported = exported.Value!;
                Require(fixture.Exported.Snapshot.Workspace.Document.AuxiliaryState.CharacterCreationBootstrapBinding is not null,
                    "Native full-history fixture must carry real Core-issued auxiliary Bootstrap state.");
                JsonObject full = ContinuationRow(fixture.Exported);
                JsonObject legacy = (JsonObject)full.DeepClone();
                legacy["workspaceId"] = "native-legacy-runner";
                legacy.Remove("workspaceContinuation");
                legacy.Remove("workspaceContinuationDigest");
                fixture.Account.Rows = new JsonArray(full, legacy);
                if (!preloadRoster) return fixture;
                await fixture.Runtime.Coordinator.RefreshLinkedDataAsync();
                fixture.Character = fixture.Runtime.Coordinator.OnlineCharacters.Single(item => item.WorkspaceId == id.Value);
                Require(fixture.Runtime.Coordinator.HasCompleteOnlineContinuation(fixture.Character)
                    && fixture.Runtime.Coordinator.State.Session.OwnerContext == fixture.Owner
                    && !fixture.Runtime.Coordinator.State.IsDirty && fixture.Account.SignedLists > 0,
                    "The real signed catalog did not publish into the actual original-owner native session.");
                fixture.AssertNoTarget();
                return fixture;
            }
            catch { await fixture.DisposeAsync(); throw; }
        }

        internal async Task<NativeWorkspaceContinuationReview> ReviewAsync()
        {
            var review = await Runtime.Coordinator.ReviewOnlineAsync(Character);
            Require(review is { CanConfirm: true } && review.Result.Outcome == WorkspaceContinuationRestoreOutcome.Available,
                "The actual Core candidate evaluator rejected the real Bootstrap continuation: "
                + JsonSerializer.Serialize(review?.Result));
            return review!;
        }

        internal void AssertNoTarget()
            => Require(!new FileWorkspaceStore(Runtime.StateDirectory).Get(Owner.Owner, Id).Success,
                "The native review-only or rejected path unexpectedly persisted the original owner's target.");

        internal void AssertRestored(WorkspaceContinuationRestoreResult result)
        {
            Require(result.Outcome is WorkspaceContinuationRestoreOutcome.Applied or WorkspaceContinuationRestoreOutcome.Recovered
                && result.Receipt is not null, "Native Core restore did not return a durable receipt: " + JsonSerializer.Serialize(result));
            var coldStore = new FileWorkspaceStore(Runtime.StateDirectory);
            var cold = coldStore.Get(Owner.Owner, Id).Value;
            Require(cold is { ContentRevision: 2, SavedRevision: 1 }
                && cold.LocalHistory is { ImportedThroughRevision: 2 } history && history.LastRestore == result.Receipt
                && cold.Document.AuxiliaryState.CharacterCreationBootstrapBinding is not null,
                "Cold native restore lost dirty revisions, imported-history boundary, Bootstrap state or its actual receipt.");
            var snapshot = coldStore.ReadContinuation(Owner.Owner, Id);
            Require(snapshot.Success && snapshot.Value is not null
                && WorkspaceContinuationCodec.Encode(new(snapshot.Value, WorkspaceContinuationSnapshotDigest.Compute(snapshot.Value)), 512 * 1024)
                    .SequenceEqual(WorkspaceContinuationCodec.Encode(Exported, 512 * 1024)),
                "Cold owner-scoped restore changed the complete snapshot, exact timestamp or auxiliary/history bytes.");
            Require(!coldStore.Get(Id).Success, "The owner-scoped restore also wrote a trusted-local copy.");
        }

        internal string TargetBytes() => JsonSerializer.Serialize(new FileWorkspaceStore(Runtime.StateDirectory).Get(Owner.Owner, Id).Value);
        public async ValueTask DisposeAsync()
        {
            if (Runtime is not null) await Runtime.DisposeAsync();
            Account.Dispose();
            _sourceDirectory.Delete(recursive: true);
        }
    }

    // Real service/key authority/HTTP transport, with only the remote endpoint
    // replaced. Source evaluation, restore admission and FileStore commits are real.
    private sealed class NativeContinuationAccount : IDisposable
    {
        private readonly IDisposable _http;
        private readonly AccountMetadata _metadata = new();
        internal AccountMetadata Metadata => _metadata;
        private readonly AccountDeviceKeys _keys = new();
        private readonly AccountClock _clock = new();
        private string _subject = "subject";
        private string _grant = "native-continuation-A";
        internal AndroidAccountLinkService Service { get; }
        internal AndroidAccountOwnerContextAccessor Owner { get; }
        internal JsonArray Rows = new();
        internal int SignedLists;
        internal int SignedStatuses;
        internal HttpStatusCode ListStatus = HttpStatusCode.OK;
        internal int SignedGroupLists;
        internal TaskCompletionSource? ListEntered;
        internal TaskCompletionSource? ReleaseList;
        internal bool FailList;
        internal bool FailGroups;
        internal SynchronizationContext? ForbiddenContext;
        internal int UiReads;
        internal int SignedRevokes;
        internal int RevokeDisposals;
        internal int UiRevokeDisposals;

        internal NativeContinuationAccount()
        {
            Type httpType = typeof(AndroidAccountLinkService).Assembly.GetType(
                "Chummer.Android.Platform.AndroidAccountLinkHttpTransport", throwOnError: true)!;
            object http = Activator.CreateInstance(httpType, BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object?[] { new AccountHandler(RespondAsync), TimeSpan.FromSeconds(10) }, null)!;
            _http = (IDisposable)http;
            Service = (AndroidAccountLinkService)Activator.CreateInstance(typeof(AndroidAccountLinkService),
                BindingFlags.Instance | BindingFlags.NonPublic, null, new object?[] { http, new AccountSystem(),
                    new AndroidAccountLinkKeyAuthority(_keys, _metadata), _metadata,
                    (Func<string>)(() => "native-continuation"), (Func<string>)(() => "test-only"),
                    (Func<string>)(() => "x64"), _clock }, null)!;
            Owner = new(Service);
        }

        internal async Task LinkAsync(string subject, string grant)
        {
            _subject = subject; _grant = grant;
            await Service.BeginLinkAsync();
            await Service.ResumePendingLinkAsync();
            Require(Service.Snapshot.IsLinked, "The actual native account fixture failed to commit its grant.");
        }

        private async Task<HttpResponseMessage> RespondAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (ForbiddenContext is not null && ReferenceEquals(SynchronizationContext.Current, ForbiddenContext))
                Interlocked.Increment(ref UiReads);
            using JsonDocument document = JsonDocument.Parse(await request.Content!.ReadAsByteArrayAsync(ct));
            string installation = document.RootElement.GetProperty("installationId").GetString()!;
            string path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/status", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref SignedStatuses);
                return ContinuationJsonResponse(JsonSerializer.SerializeToNode(new
                {
                    installationId = installation, grantId = request.Headers.GetValues("X-Chummer-Grant").Single(),
                    status = "active", subjectId = _subject, issuedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1),
                    expiresAtUtc = DateTimeOffset.Parse(_metadata.Rows["chummer.account.installation-grant-expiry.v1"],
                        System.Globalization.CultureInfo.InvariantCulture), observedAtUtc = DateTimeOffset.UtcNow
                })!);
            }
            if (path.EndsWith("/continuation/workspaces/list", StringComparison.Ordinal))
            {
                Require(request.Headers.Authorization?.Scheme == "Bearer"
                    && request.Headers.Contains("X-Chummer-Packet-Signature")
                    && !document.RootElement.TryGetProperty("accessToken", out _),
                    "The native catalog bypassed the actual signed credential-free-body transport.");
                Interlocked.Increment(ref SignedLists);
                if (ListStatus != HttpStatusCode.OK) return new HttpResponseMessage(ListStatus);
                if (ListEntered is not null && ReleaseList is not null)
                {
                    ListEntered.TrySetResult();
                    await ReleaseList.Task.WaitAsync(ct);
                    if (FailList) throw new IOException("Synthetic continuation network failure.");
                }
                return ContinuationJsonResponse(new JsonObject { ["snapshots"] = Rows.DeepClone() });
            }
            if (path.EndsWith("/linked/groups", StringComparison.Ordinal))
            {
                Require(ReleaseList is null || ReleaseList.Task.IsCompleted,
                    "Signed catalog reads overlapped before the first response completed.");
                Interlocked.Increment(ref SignedGroupLists);
                if (FailGroups) throw new IOException("Synthetic unavailable campaign service.");
                return ContinuationJsonResponse(new JsonObject { ["groups"] = new JsonArray() });
            }
            if (path.EndsWith("/revoke", StringComparison.Ordinal))
            {
                Require(request.Headers.Authorization?.Scheme == "Bearer"
                    && request.Headers.Contains("X-Chummer-Packet-Signature")
                    && !document.RootElement.TryGetProperty("accessToken", out _),
                    "Unlink bypassed the signed, credential-free-body transport.");
                Interlocked.Increment(ref SignedRevokes);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new RevokeContent(this) };
            }
            string operation = document.RootElement.GetProperty("operationId").GetString()!;
            var response = ContinuationJsonResponse(JsonSerializer.SerializeToNode(new
            {
                installation = new { installationId = installation, grantId = _grant, subjectId = _subject, status = "active" },
                grant = new { installationId = installation, grantId = _grant, status = "active",
                    issuedAtUtc = DateTimeOffset.UtcNow, expiresAtUtc = DateTimeOffset.UtcNow.AddDays(30) },
                alreadyClaimed = false, rotated = true, operationId = operation, grantTransport = "android-linked-v2"
            })!);
            response.Headers.TryAddWithoutValidation("Authorization", "Bearer native-continuation-test-token");
            response.Headers.TryAddWithoutValidation("X-Chummer-Grant", _grant);
            return response;
        }

        public void Dispose() { _http.Dispose(); _keys.Dispose(); }

        private sealed class RevokeContent(NativeContinuationAccount account) : StringContent("{}")
        {
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    Interlocked.Increment(ref account.RevokeDisposals);
                    if (account.ForbiddenContext is not null
                        && ReferenceEquals(SynchronizationContext.Current, account.ForbiddenContext))
                        Interlocked.Increment(ref account.UiRevokeDisposals);
                }
                base.Dispose(disposing);
            }
        }
    }
}
