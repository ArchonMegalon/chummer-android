using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunHomeRunnerActionAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            await using var runtime = new NativeRewardRuntime(contentRoot,
                linkedOwners: account.Owner, accountService: account.Account);
            var page = new RunnersPage(runtime.Coordinator);
            var window = new Window(page);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            var cultureBefore = CultureInfo.CurrentUICulture;
            try
            {
                // Reuse the same Home instance: returning to Creation must not
                // retain the Career label from the previously selected runner.
                foreach (bool created in new[] { false, true, false })
                {
                    var imported = await runtime.Client.ImportAsync(new WorkspaceImportDocument($"""
                        <character><name>Home action fixture</name><gameedition>SR5</gameedition>
                        <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
                        <buildmethod>Karma</buildmethod><createdversion>5.225.0</createdversion>
                        <appversion>5.225.0</appversion><created>{created}</created><karma>30</karma><nuyen>1000</nuyen>
                        <improvements/><contacts/><expenses/></character>
                        """, "sr5"), default);
                    Require((await runtime.Client.SaveAsync(imported.Id, default)).Success,
                        "Home action fixture could not be saved.");
                    await runtime.Presenter.LoadAsync(imported.Id, default);
                    Require(runtime.Coordinator.State.WorkspaceId == imported.Id
                        && runtime.Coordinator.State.Profile?.Created == created
                        && runtime.Coordinator.State.Error is null,
                        "Home action fixture has the wrong Creation/Career state.");
                    var store = new FileWorkspaceStore(runtime.StateDirectory);
                    string before = JsonSerializer.Serialize(store.Get(imported.Id).Value!);
                    foreach (var (culture, draftText, careerText) in new[]
                    {
                        ("en", "Continue building", "Open runner"),
                        ("de-AT", "Weiterbauen", "Runner öffnen"),
                        ("es-MX", "Continuar creando", "Abrir runner")
                    })
                    {
                        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                        typeof(HomePage).GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!
                            .Invoke(page, null);
                        var action = IssuedElements(page).OfType<Button>()
                            .Single(button => button.AutomationId == "home-open-current-runner");
                        Require(action.Text == (created ? careerText : draftText),
                            $"Home action mislabels created={created} in {culture}: {action.Text}");
                        Require(action.IsEnabled,
                            "Home lost the current runner action.");
                    }
                    Require(JsonSerializer.Serialize(store.Get(imported.Id).Value!) == before,
                        "Rendering the Home action changed persisted runner data.");
                }
            }
            finally { CultureInfo.CurrentUICulture = cultureBefore; }
            Require(alerts.Titles.Count == 0, "Rendering Home opened an unexpected dialog.");
            Console.WriteLine("PASS Home Creation/Career/Creation action labels: EN/DE/ES, no persisted changes");
        });
    }

    public static async Task RunHomeTransitionFeedbackAsync(string contentRoot)
    {
        foreach (var (name, alias, expected) in new[]
        {
            (" Alice ", " Runner ", "Alice"), ("Alice", "", "Alice"),
            ("Alice", "alice", "Alice"), ("Alice", "Shade", "Shade · Alice"),
            ("Bob", "Shade", "Shade · Bob"), ("", "Shade", "Shade"),
            (" ", " ", PhoneStrings.Get("RunnerFallback", "Runner"))
        })
            Require(PhoneStrings.RunnerName(name, alias) == expected, "Runner label lost a human name or alias.");
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            await using var runtime = new NativeRewardRuntime(contentRoot,
                linkedOwners: account.Owner, accountService: account.Account);
            await runtime.LoadRunnerAsync("""
                <character><name>Native reward runner</name><alias>Runner</alias><gameedition>SR5</gameedition>
                <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
                <buildmethod>Karma</buildmethod><createdversion>5.225.0</createdversion>
                <appversion>5.225.0</appversion><created>True</created><karma>30</karma><nuyen>1000</nuyen>
                <improvements/><contacts/><expenses/></character>
                """);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            var savedId = runtime.Id;
            var dirty = await runtime.Client.ImportAsync(new WorkspaceImportDocument("""
                <character><name>Unsaved home fixture</name><alias>Runner</alias><gameedition>SR5</gameedition>
                <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
                <buildmethod>Karma</buildmethod><createdversion>5.225.0</createdversion>
                <appversion>5.225.0</appversion><created>True</created><karma>30</karma><nuyen>1000</nuyen>
                <improvements/><contacts/><expenses/><notes>Never discard this draft.</notes></character>
                """, "sr5"), default);
            await runtime.Presenter.LoadAsync(dirty.Id, default);
            Require(runtime.Coordinator.State.WorkspaceId == dirty.Id
                && runtime.Coordinator.State.Session.ActiveWorkspace?.IsDirty == true,
                "Home transition fixture must really have unsaved local changes.");
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            string dirtyBefore = JsonSerializer.Serialize(store.Get(dirty.Id).Value!);
            string savedBefore = JsonSerializer.Serialize(store.Get(savedId).Value!);
            var page = new RunnersPage(runtime.Coordinator);
            var window = new Window(page);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            Require(IssuedElements(page).OfType<Label>().Any(label => label.Text == "Unsaved home fixture"),
                "The current runner name was hidden behind its default alias.");
            var pickerPage = new BuildPage(runtime.Coordinator);
            typeof(BuildPage).GetMethod("AddWorkspacePicker", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(pickerPage, new object?[] { null });
            var picker = IssuedElements(pickerPage).OfType<Picker>()
                .Single(control => control.AutomationId == "build-workspace-picker");
            var expectedNames = runtime.Coordinator.State.OpenWorkspaces.Select(workspace => workspace.Name).ToArray();
            Require(picker.Items.SequenceEqual(expectedNames) && picker.Items.Distinct().Count() == 2
                && runtime.Coordinator.State.OpenWorkspaces[picker.SelectedIndex].Id == dirty.Id,
                "Runner picker hid distinct names or changed the exact current-workspace index.");
            var switchButton = IssuedElements(page).OfType<Button>()
                .Single(button => button.Text == "Native reward runner");
            Require(switchButton.LineBreakMode == LineBreakMode.WordWrap && switchButton.HeightRequest == -1,
                "Long runner labels must wrap without clipping the distinguishing name.");
            Require(IssuedElements(page).OfType<Button>().Any(button =>
                    button.AutomationId == "home-delete-runner"
                    && SemanticProperties.GetDescription(button).Contains("Native reward runner", StringComparison.Ordinal)),
                "The delete action's accessible name still hides which runner it affects.");
            await ui.BeginAsyncVoid(switchButton.SendClicked).WaitAsync(TimeSpan.FromSeconds(20));
            Require(runtime.Coordinator.State.WorkspaceId == dirty.Id
                && runtime.Coordinator.State.Session.ActiveWorkspace?.IsDirty == true,
                "Blocked Home switch must not discard or activate another runner.");
            Require(!IssuedElements(page).Any(view => view.AutomationId == "home-portable-export-status"),
                "Collapsed tools should not show an unrelated export restriction.");
            ((IButtonController)IssuedElements(page).OfType<Button>()
                .Single(button => button.AutomationId == "home-runner-tools")).SendClicked();
            Require(IssuedElements(page).Any(view => view.AutomationId == "home-portable-export-status"),
                "Expanded tools must explain why portable export is unavailable.");
            string originalNotice = runtime.Coordinator.Notice!;
            Require(originalNotice == $"Save or discard local changes for '{dirty.Id.Value}' before you switch dossiers.",
                "The actual presenter did not produce the expected unsaved-transition notice.");
            var priorCulture = CultureInfo.CurrentUICulture;
            Button? retainedOpen = null;
            try
            {
                foreach (var (culture, expected) in new[]
                {
                    ("en", "Save your current runner before switching."),
                    ("de-AT", "Speichere deinen aktuellen Runner vor dem Wechsel."),
                    ("es-MX", "Guarda el runner actual antes de cambiar.")
                })
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                    typeof(HomePage).GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(page, null);
                    var notice = IssuedElements(page).OfType<Label>()
                        .SingleOrDefault(label => label.AutomationId == "home-action-notice");
                    Require(notice is not null && notice.IsVisible && notice.Text == expected
                        && !notice.Text.Contains(dirty.Id.Value, StringComparison.Ordinal),
                        "Blocked switch must expose a readable, localized notice without the workspace ID.");
                    Require(IssuedElements(page).OfType<Label>().Any(label =>
                            label.AutomationId == "home-portable-export-status" && label.IsVisible),
                        "The unsaved switch notice hid the current portable export status.");
                    var scroll = IssuedElements(page).OfType<ScrollView>().Single();
                    Require(!IssuedElements(scroll).Contains(notice),
                        "Home action feedback must not disappear below the scrollable runner list.");
                    retainedOpen = IssuedElements(page).OfType<Button>()
                        .Single(button => button.AutomationId == "home-review-current-runner");
                    Require(retainedOpen.IsEnabled, "Blocked switch needs a direct route back to the current runner.");
                    var runnerPage = new BuildPage(runtime.Coordinator);
                    typeof(BuildPage).GetMethod("AddFeedback", BindingFlags.NonPublic | BindingFlags.Instance)!
                        .Invoke(runnerPage, null);
                    var runnerNotice = IssuedElements(runnerPage).OfType<Label>().Single();
                    Require(runnerNotice.Text == expected
                        && !runnerNotice.Text.Contains(dirty.Id.Value, StringComparison.Ordinal),
                        "Returning to the runner must not expose the same raw workspace ID again.");
                }
            }
            finally { CultureInfo.CurrentUICulture = priorCulture; }
            Require(JsonSerializer.Serialize(store.Get(dirty.Id).Value!) == dirtyBefore
                && JsonSerializer.Serialize(store.Get(savedId).Value!) == savedBefore,
                "Showing a blocked transition must not save or change either runner.");
            IssuedPageLifecycle(page, "OnDisappearing");
            Require(!IssuedElements(page).Any(element => element.AutomationId == "home-action-notice"),
                "Departed Home must clear its previous-account feedback.");
            await ui.BeginAsyncVoid(retainedOpen!.SendClicked);
            Require(alerts.Titles.Count == 0, "Departed feedback action attempted navigation.");
            Console.WriteLine("PASS Home blocked switch: visible EN/DE/ES feedback, no GUID, retained dirty runner, no writes, retired action");
        });
    }

    public static async Task RunHomeStartupRecoveryAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            bool failRead = true;
            int reads = 0;
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            await using var runtime = new NativeRewardRuntime(contentRoot,
                linkedOwners: account.Owner, accountService: account.Account,
                beforeShellWorkspaceList: () =>
                {
                    Interlocked.Increment(ref reads);
                    if (failRead) throw new IOException("Deliberate startup read failure.");
                });
            var imported = await runtime.Client.ImportAsync(new WorkspaceImportDocument("""
                <character><name>Startup retry fixture</name><gameedition>SR5</gameedition>
                <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
                <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion>
                <appversion>5.225.0</appversion><created>False</created><karma>30</karma><nuyen>1000</nuyen>
                <improvements/><contacts/><expenses/><notes>Keep this saved runner.</notes></character>
                """, "sr5"), default);
            Require((await runtime.Client.SaveAsync(imported.Id, default)).Success, "Startup retry fixture did not save.");
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            string before = JsonSerializer.Serialize(store.Get(imported.Id).Value!);
            var page = new RunnersPage(runtime.Coordinator);
            var window = new Window(page);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            Button Retry()
            {
                var actions = IssuedElements(page).OfType<Button>().ToArray();
                Require(actions.Length == 1 && actions[0].AutomationId == "home-startup-retry",
                    "Failed startup exposes runner actions instead of one visible retry on the same page.");
                Require(!IssuedElements(page).OfType<ActivityIndicator>().Any(indicator => indicator.IsRunning),
                    "Failed startup still looks like a running operation.");
                return actions[0];
            }
            var retiredRetry = Retry();
            var cultureBefore = CultureInfo.CurrentUICulture;
            try
            {
                foreach (var (culture, expected) in new[]
                {
                    ("en", "Your runners could not be opened."),
                    ("de-AT", "Deine Runner konnten nicht geöffnet werden."),
                    ("es-MX", "No se pudieron abrir tus runners.")
                })
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                    typeof(HomePage).GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(page, null);
                    Require(IssuedElements(page).OfType<Label>().Any(label =>
                        label.AutomationId == "home-startup-error" && label.Text == expected),
                        "Startup failure lacks localized, content-free feedback.");
                    Retry();
                }
            }
            finally { CultureInfo.CurrentUICulture = cultureBefore; }
            int readsBeforeRetired = reads;
            await ui.BeginAsyncVoid(retiredRetry.SendClicked);
            Require(reads == readsBeforeRetired, "Replaced retry control started a new read.");
            var departedRetry = Retry();
            IssuedPageLifecycle(page, "OnDisappearing");
            await ui.BeginAsyncVoid(departedRetry.SendClicked);
            Require(reads == readsBeforeRetired, "Departed retry control started a new read.");
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            var retry = Retry();
            failRead = false;
            var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_initializeGate",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
            await gate.WaitAsync();
            Task retryTask;
            try
            {
                retryTask = ui.BeginAsyncVoid(retry.SendClicked);
                Require(!retryTask.IsCompleted && IssuedElements(page).OfType<ActivityIndicator>()
                    .Any(indicator => indicator.IsRunning), "Explicit retry lacks immediate progress.");
                Require(!IssuedElements(page).OfType<Button>().Any(), "Retry exposes actions before initialization.");
                // Keep the first callback's completion tracker. A retained
                // second tap must return synchronously while that retry waits.
                int readsBeforeDoubleTap = reads;
                retry.SendClicked();
                Require(reads == readsBeforeDoubleTap && !retryTask.IsCompleted,
                    "Retained double tap read again or completed the pending retry.");
                var heartbeat = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                ui.Post(_ => heartbeat.SetResult(), null);
                await heartbeat.Task.WaitAsync(TimeSpan.FromSeconds(2));
            }
            finally { gate.Release(); }
            await retryTask.WaitAsync(TimeSpan.FromSeconds(20));
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            Require(runtime.Coordinator.State.WorkspaceId == imported.Id
                && runtime.Coordinator.State.Profile?.Name == "Startup retry fixture"
                && runtime.Coordinator.State.Error is null
                && runtime.Coordinator.CaptureInitialPhoneRouteReadiness().Kind == PhoneInitialRouteReadinessKind.Ready,
                "Same-page retry did not restore the exact saved runner and owner.");
            Require(IssuedElements(page).OfType<Button>().Any(button => button.AutomationId == "home-open-current-runner")
                && !IssuedElements(page).Any(element => element.AutomationId == "home-startup-error"),
                "Recovered Home still displays a failed or pending load.");
            Require(JsonSerializer.Serialize(store.Get(imported.Id).Value!) == before,
                "Startup recovery changed saved runner data.");
            Require(alerts.Titles.Count == 0, "Inline startup recovery opened an unrelated modal error.");
            IssuedPageLifecycle(page, "OnDisappearing");
            Console.WriteLine("PASS Home failed restore: localized same-page retry, stale/double taps inert, progress heartbeat, exact owner and unchanged saved runner");
        });
    }

    public static async Task RunHomeStartupFeedbackAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await using var runtime = new NativeRewardRuntime(contentRoot);
            var page = new RunnersPage(runtime.Coordinator);
            var window = new Window(page);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            ActivityIndicator Progress() => IssuedElements(page).OfType<ActivityIndicator>()
                .Single(indicator => indicator.AutomationId == "home-startup-progress");
            void AssertLoading()
            {
                Require(IssuedElements(page).OfType<Label>().Any(label => label.IsVisible
                        && label.AutomationId == "home-startup-status" && !string.IsNullOrWhiteSpace(label.Text)),
                    "Cold Home is blank before owner/workspace initialization completes.");
                Require(Progress().IsRunning && Progress().IsVisible
                    && !IssuedElements(page).OfType<Button>().Any(),
                    "Home must show progress without exposing actions before initialization.");
            }
            AssertLoading(); // Also covers the first frame before OnAppearing.
            var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_initializeGate",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
            await gate.WaitAsync();
            Task appearance = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            ActivityIndicator progress = Progress();
            try
            {
                AssertLoading();
                var heartbeat = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                ui.Post(_ => heartbeat.SetResult(), null);
                await heartbeat.Task.WaitAsync(TimeSpan.FromSeconds(2));
                IssuedPageLifecycle(page, "OnDisappearing");
                Require(!progress.IsRunning, "Departed Home left its loading animation running.");
            }
            finally { gate.Release(); }
            await appearance.WaitAsync(TimeSpan.FromSeconds(20));
            Require(!IssuedElements(page).OfType<Button>().Any() && !progress.IsRunning,
                "Late initialization rendered actions or restarted progress on a departed Home.");
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"))
                .WaitAsync(TimeSpan.FromSeconds(20));
            Require(IssuedElements(page).OfType<Button>().Any(button => button.AutomationId == "home-open-file")
                && !IssuedElements(page).Any(element => element.AutomationId == "home-startup-status")
                && !progress.IsRunning && alerts.Titles.Count == 0,
                "Returning Home did not replace startup progress with settled actions.");
            IssuedPageLifecycle(page, "OnDisappearing");
            Console.WriteLine("PASS Home first frame, held initialization, UI heartbeat, departure and settled reappearance");
        });
    }

    public static async Task RunInitialPhoneRouteCasesAsync(string contentRoot)
    {
        RunInitialPhoneRoutePolicyCases();
        await RunStartupShellReuseAsync(contentRoot);
        await RunStartupOwnerRecoveryAsync(contentRoot);
        await RunUnknownRecoveringInitialPhoneRouteCaseAsync(contentRoot);
        await RunEmptyAndUnknownInitialPhoneRouteCasesAsync(contentRoot);
        await RunEmptyRunnerCreateGuardsAsync(contentRoot);
        await RunEmptyLocalFirstSaveOfflineReopenAsync(contentRoot);
    }

    public static async Task RunStartupOwnerRecoveryAsync(string contentRoot)
    {
        await RunOfflinePendingLinkStartupAsync(contentRoot);
        await RunStartupPreferredHintAdmissionAsync(contentRoot);
        await RunDelayedInitialPhoneRouteCaseAsync(contentRoot, navigateAway: false);
        await RunDelayedInitialPhoneRouteCaseAsync(contentRoot, navigateAway: true);
    }

    private static async Task RunOfflinePendingLinkStartupAsync(string contentRoot)
    {
        string directory = Directory.CreateTempSubdirectory("chummer-pending-link-startup-").FullName;
        using var seed = new ActualAccountFixture();
        await seed.Owner.InitializeAsync();
        CharacterWorkspaceId id;
        // Leave a failed fixture intact if teardown cannot prove quiescence.
        {
            // Save once through the real local owner. Restart the account and
            // runtime below; neither presenter is preloaded for startup.
            await using (var saved = new NativeRewardRuntime(contentRoot, linkedOwners: seed.Owner,
                accountService: seed.Account, retainedStateDirectory: directory, retainedRuleSources: true))
            {
                var imported = await saved.Client.ImportAsync(new WorkspaceImportDocument("""
                    <character><name>Offline pending link runner</name><gameedition>SR5</gameedition>
                    <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
                    <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion>
                    <appversion>5.225.0</appversion><created>True</created><karma>30</karma><nuyen>1000</nuyen>
                    <improvements/><contacts/><expenses/><notes>Preserve the saved local runner.</notes></character>
                    """, "sr5"), default);
                id = imported.Id;
                Require((await saved.Client.SaveAsync(id, default)).Success, "Offline startup fixture did not save.");
                await ((Chummer.Presentation.Shell.IOwnerBoundShellStateClient)saved.Client)
                    .SaveShellSessionAsync(seed.Owner.Capture(), new Chummer.Contracts.Presentation.ShellSessionState(
                        ActiveWorkspaceId: id.Value, ActiveTabId: "tab-info"), default);
            }
            var before = SavedHashes();
            await seed.Account.BeginLinkAsync(); // Actual immutable operation; no approval/grant.
            Require(seed.Account.Snapshot.IsPending && seed.Requests == 0,
                "Fixture must begin with an unapproved link and no backend request.");
            var pending = PendingRows(seed);
            Require(pending.ContainsKey("chummer.account.pending-poll-operation.v1")
                && !pending.ContainsKey("chummer.account.installation-grant.v1"),
                "Fixture did not persist the actual pending operation without a grant.");
            using var restart = seed.Restart();
            Require(!restart.Owner.Capture().IsValid, "Cold account fixture already has owner authority.");
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            restart.BeforePoll = async _ =>
            {
                entered.TrySetResult();
                // Deliberately hold the transport beyond any HTTP timer. Only
                // the test releases it, with an offline failure, never a grant.
                await release.Task;
                throw new System.Net.Http.HttpRequestException("Synthetic offline transport.");
            };
            Task poll = restart.Account.ResumePendingLinkAsync(); // MainActivity.OnResume path.
            Task? initialization = null;
            OwnerContextStamp restoredOwner = default;
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: restart.Owner,
                accountService: restart.Account, retainedStateDirectory: directory, retainedRuleSources: true);
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Require(runtime.Presenter.State.Profile is null && restart.Account.Snapshot.IsLoading,
                    "The regression did not hold real pending-link recovery over cold startup.");
                initialization = runtime.Coordinator.InitializeAsync();
                await initialization.WaitAsync(TimeSpan.FromSeconds(20));
                var owner = restart.Owner.Capture();
                restoredOwner = owner;
                Require(owner.IsValid && owner.Owner == Chummer.Contracts.Owners.OwnerScope.LocalSingleUser
                    && !poll.IsCompleted && !AccountStartupTask(runtime.Coordinator).IsCompleted,
                    "Local startup waited for pending account HTTP or invented linked authority.");
                RequireNativeAccountDisplay(runtime, restart, owner, id, "offline pending-link startup");
                var readiness = runtime.Coordinator.CaptureInitialPhoneRouteReadiness();
                Require(readiness.Kind == PhoneInitialRouteReadinessKind.Ready && readiness.Owner == owner
                    && readiness.WorkspaceId == id && readiness.HasProfile && restart.Requests == 1,
                    "Actual owner-bound startup did not restore the saved runner while the poll was unresolved.");
                await AssertAccountLinkWaitingAsync(runtime);

                // Removing the network gate must retain the actual credential
                // gate and cancellation. Release the thread-bound Core lease
                // before awaiting; do not replace it with a synthetic owner.
                Require(restart.Owner.TryAcquire(owner, out var lease), "Local Core lease was unavailable.");
                using var cancellation = new CancellationTokenSource();
                Task hydration;
                try
                {
                    hydration = ((IAndroidAccountLocalIdentityInitializer)restart.Account)
                        .InitializeLocalIdentityAsync(cancellation.Token);
                    Require(!hydration.IsCompleted, "Local hydration bypassed credential exclusion.");
                    cancellation.Cancel();
                }
                finally { lease!.Dispose(); }
                bool cancelled = false;
                try { await hydration; }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { cancelled = true; }
                Require(cancelled && restart.Owner.Capture() == owner && !poll.IsCompleted,
                    "Cancelled local hydration changed owner authority or settled the pending poll.");
                RequirePendingRowsUnchanged();
                RequireSavedBytesUnchanged();
            }
            finally
            {
                release.TrySetResult();
                await poll.WaitAsync(TimeSpan.FromSeconds(10));
                // Also drain a pre-fix startup after the watchdog fires, so a
                // failing regression does not leave work using a deleted store.
                if (initialization is not null) await initialization.WaitAsync(TimeSpan.FromSeconds(20));
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            }
            Require(restart.Account.Snapshot.IsPending && restart.Requests == 1,
                "Offline recovery lost the pending link or replayed its request.");
            var settled = runtime.Coordinator.CaptureInitialPhoneRouteReadiness();
            Require(settled.Kind == PhoneInitialRouteReadinessKind.Ready && settled.Owner == restoredOwner
                && settled.WorkspaceId == id && settled.HasProfile,
                "Offline account recovery retired or replaced the restored local runner.");
            RequirePendingRowsUnchanged();
            RequireSavedBytesUnchanged();
            Console.WriteLine("PASS actual cold local startup survives pending offline link; saved bytes, pending operation, credential exclusion and cancellation retained");

            void RequirePendingRowsUnchanged()
            {
                var current = PendingRows(restart);
                Require(current.Count == pending.Count && pending.All(row => current.TryGetValue(row.Key, out var value)
                    && value == row.Value), "Startup or offline recovery changed immutable pending account state.");
            }
            void RequireSavedBytesUnchanged()
            {
                var after = SavedHashes();
                Require(after.Count == before.Count && before.All(row => after.TryGetValue(row.Key, out var hash)
                    && hash == row.Value), "Offline startup changed saved runner/source bytes.");
            }
        }
        Directory.Delete(directory, recursive: true);

        Dictionary<string, string> SavedHashes() => Directory.EnumerateFiles(Path.Combine(directory, "workspaces"),
            "*", SearchOption.AllDirectories).ToDictionary(path => Path.GetRelativePath(directory, path),
                path => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))),
                StringComparer.Ordinal);

        static Dictionary<string, string> PendingRows(ActualAccountFixture account)
        {
            lock (account.Metadata.Rows)
                return account.Metadata.Rows.Where(row => row.Key != "chummer.account.last-proof-timestamp.v1")
                    .ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
        }
    }

    private static async Task RunStartupPreferredHintAdmissionAsync(string contentRoot)
    {
        using var fixture = new ActualAccountFixture();
        await fixture.Owner.InitializeAsync();
        var owners = new DeniedStartupOwner(fixture.Owner);
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            accountService: fixture.Account);
        var startup = (Chummer.Presentation.IOwnerBoundWorkspaceStartupObservationClient)runtime.Client;
        OwnerContextStamp owner = fixture.Owner.Capture();
        owners.Deny = true;
        int projected = 0;
        int value = await startup.ObserveStartupDisplayAsync(owner, _ =>
        {
            projected++;
            return Task.FromResult(7);
        }, default);
        Require(value == 7 && projected == 1,
            "Denied optional startup hint blocked or replayed the initialization callback.");
        Console.WriteLine("PASS denied optional startup hint permits one initialization callback");

        using var cancellation = new CancellationTokenSource();
        owners.BeforeFirstDenial = cancellation.Cancel;
        bool cancelled = false;
        try
        {
            await startup.ObserveStartupDisplayAsync(owner, _ =>
            {
                projected++;
                return Task.FromResult(0);
            }, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { cancelled = true; }
        Require(cancelled && projected == 1,
            "Cancellation during optional hint admission invoked startup initialization.");
        Console.WriteLine("PASS cancellation during optional startup hint prevents initialization");

        var projectionFailure = new InvalidOperationException("Synthetic startup projection failure.");
        bool propagated = false;
        try
        {
            await startup.ObserveStartupDisplayAsync<int>(owner, _ =>
            {
                projected++;
                return Task.FromException<int>(projectionFailure);
            }, default);
        }
        catch (InvalidOperationException exception) when (ReferenceEquals(exception, projectionFailure))
        {
            propagated = true;
        }
        Require(propagated && projected == 2,
            "Optional hint fallback swallowed or replayed a real initialization failure.");
        Console.WriteLine("PASS optional startup hint preserves initialization failure and no replay");

        var stale = new OwnerContextStamp(owner.Owner, owner.AuthorityInstanceId, owner.TransitionRevision + 1);
        bool refused = false;
        try
        {
            await startup.ObserveStartupDisplayAsync(stale, _ =>
            {
                projected++;
                return Task.FromResult(0);
            }, default);
        }
        catch (InvalidOperationException) { refused = true; }
        Require(refused && projected == 2 && fixture.Requests == 0,
            "Optional hint fallback admitted stale owner authority or contacted Hub.");
        Console.WriteLine("PASS optional startup hint retains exact owner admission without Hub");
    }

    // Opt-in diagnostic using copied synthetic workspace records. Never open
    // the source store for mutation or include its contents in diagnostic logs.
    public static async Task RunLocalRosterMetadataStartupAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            int detailCalls = 0;
            var detailEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var detailRelease = new ManualResetEventSlim(false);
            using var stages = new System.Diagnostics.ActivityListener
            {
                ShouldListenTo = source => source.Name == "Chummer.Startup.Shell8910",
                Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) => System.Diagnostics.ActivitySamplingResult.AllData,
                ActivityStarted = activity =>
                {
                    if (activity.OperationName != "workspace-open") return;
                    Interlocked.Increment(ref detailCalls);
                    detailEntered.TrySetResult();
                    if (!detailRelease.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("Synthetic detail was not released.");
                }
            };
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: account.Owner,
                accountService: account.Account, productionCreationOverview: true, localRosterMetadata: true);
            var imported = await runtime.Client.ImportAsync(new WorkspaceImportDocument("""
                <character><name>Saved roster fixture</name><alias>Metadata label</alias><gameedition>SR5</gameedition>
                <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
                <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion>
                <appversion>5.225.0</appversion><created>True</created><karma>30</karma><nuyen>1000</nuyen>
                <improvements/><contacts/><expenses/></character>
                """, "sr5"), default);
            Require((await runtime.Client.SaveAsync(imported.Id, default)).Success, "Roster fixture did not save.");
            string path = Directory.EnumerateFiles(runtime.StateDirectory, imported.Id.Value + ".json", SearchOption.AllDirectories).Single();
            byte[] before = File.ReadAllBytes(path);
            runtime.Settings.Set("chummer.android.selected-workspace.v1", imported.Id.Value);
            System.Diagnostics.ActivitySource.AddActivityListener(stages);
            var page = new RunnersPage(runtime.Coordinator);
            var window = new Window(page);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(20));
            Require(runtime.Coordinator.State.Profile is null && detailCalls == 0
                && runtime.Coordinator.State.OpenWorkspaces.Count == 1,
                "Roster startup opened detail or lost its persisted runner.");
            var row = runtime.Coordinator.State.OpenWorkspaces.Single();
            Require(row.Name == "Saved roster fixture" && row.Alias == "Metadata label"
                && row.ContentRevision == 0 && row.SavedRevision == 0,
                "Metadata roster invented detail/edit authority or lost labels.");
            Require(IssuedElements(page).OfType<Button>().Any(button => button.Text.Contains("Metadata label", StringComparison.Ordinal))
                && IssuedElements(page).OfType<Button>().Any(button => button.AutomationId == "home-refresh-local-runners" && button.IsEnabled),
                "Home did not expose an actionable roster.");
            Require(runtime.Coordinator.CaptureInitialPhoneRouteReadiness().Kind == PhoneInitialRouteReadinessKind.Ready,
                "Owner-bound roster did not complete the Home destination.");
            Console.WriteLine($"ROSTER10754 Home ready elapsedMs={watch.ElapsedMilliseconds} rows=1 strictOpens={detailCalls}");
            Button SavedRunnerButton() => IssuedElements(page).OfType<Button>().Single(button =>
                button.Text.Contains("Metadata label", StringComparison.Ordinal));

            // A refused overview restores the previous active workspace and propagates
            // its exception. Exercise the same path as an explicit saved-runner tap.
            var priorCulture = CultureInfo.CurrentUICulture;
            try
            {
                using var refusedRead = new System.Diagnostics.ActivityListener
                {
                    ShouldListenTo = source => source.Name == "Chummer.Startup.Shell8910",
                    Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) =>
                        System.Diagnostics.ActivitySamplingResult.AllData,
                    ActivityStarted = activity =>
                    {
                        if (activity.OperationName == "restore-overview-read")
                            throw new InvalidOperationException(WorkspaceDisplayRefusal.IncompleteProjection);
                    }
                };
                System.Diagnostics.ActivitySource.AddActivityListener(refusedRead);
                using var alerts = new IssuedPageAlerts(page, window, args =>
                {
                    Require(args.Accept == PhoneStrings.Get("ApplicationSettings", "Settings")
                        && args.Cancel == PhoneStrings.Get("RunnerDisplayBack", "Back to saved runners"),
                        "Saved-runner recovery must offer Settings and a way back to the roster.");
                    args.SetResult(false);
                });
                foreach (string culture in new[] { "en", "de", "es" })
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                    int previousCount = alerts.Titles.Count;
                    await ui.BeginAsyncVoid(SavedRunnerButton().SendClicked).WaitAsync(TimeSpan.FromSeconds(20));
                    Require(alerts.Titles.Count == previousCount + 1
                        && alerts.Titles[^1] == PhoneStrings.Get("RunnerDisplayUnavailableTitle", "Runner unavailable")
                        && alerts.Messages[^1] == PhoneStrings.RunnerDisplayRefusal(WorkspaceDisplayRefusal.IncompleteProjection)
                        && runtime.Coordinator.State.Profile is null && File.ReadAllBytes(path).SequenceEqual(before),
                        "A refused saved runner needs a localized recovery dialog and unchanged saved bytes.");
                }
            }
            finally { CultureInfo.CurrentUICulture = priorCulture; }

            var openButton = SavedRunnerButton();
            Task open = ui.BeginAsyncVoid(openButton.SendClicked);
            try
            {
                await detailEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Require(!open.IsCompleted && runtime.Coordinator.State.Profile is null,
                    "Selection published sensitive detail before strict validation completed.");
                IssuedPageLifecycle(page, "OnDisappearing");
                Require(File.ReadAllBytes(path).SequenceEqual(before), "Metadata startup changed saved bytes.");
            }
            finally { detailRelease.Set(); }
            await open.WaitAsync(TimeSpan.FromSeconds(30));
            Require(runtime.Coordinator.State.Profile is not null,
                "Explicit strict open did not complete after validation.");
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(20));
            Require(runtime.Coordinator.State.WorkspaceId == imported.Id, "Reappearance lost the strictly opened runner.");
            IssuedPageLifecycle(page, "OnDisappearing");
            int callsBeforeStaleAction = detailCalls;
            await ui.BeginAsyncVoid(openButton.SendClicked);
            Require(detailCalls == callsBeforeStaleAction, "Departed row action reopened a runner.");
            await account.LinkAsync("roster-other-owner10754", "synthetic-grant10754");
            Require(runtime.Coordinator.State.Profile is null && runtime.Coordinator.State.OpenWorkspaces.Count == 0,
                "A changed owner exposed the old roster or profile.");
            await ui.BeginAsyncVoid(openButton.SendClicked);
            Require(detailCalls == callsBeforeStaleAction, "An old-owner row action executed after account change.");
            Console.WriteLine("PASS metadata Home, blocked strict button selection, departure/reappearance, old-owner action and saved bytes");
        });
    }

    public static async Task RunLocalRosterMetadataRestartAsync(string contentRoot)
    {
        string directory = Directory.CreateTempSubdirectory("chummer-roster-restart10754-").FullName;
        using var seed = new ActualAccountFixture();
        await seed.Owner.InitializeAsync();
        CharacterWorkspaceId id;
        try
        {
            await using (var saved = new NativeRewardRuntime(contentRoot, linkedOwners: seed.Owner,
                accountService: seed.Account, retainedStateDirectory: directory, localRosterMetadata: true))
            {
                var imported = await saved.Client.ImportAsync(new WorkspaceImportDocument("""
                    <character><name>Restarted roster</name><alias>Offline saved label</alias><gameedition>SR5</gameedition>
                    <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
                    <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion>
                    <appversion>5.225.0</appversion><created>True</created><karma>30</karma><nuyen>1000</nuyen>
                    <improvements/><contacts/><expenses/></character>
                    """, "sr5"), default);
                id = imported.Id;
                Require((await saved.Client.SaveAsync(id, default)).Success, "Restart fixture did not save.");
            }
            string path = Directory.EnumerateFiles(directory, id.Value + ".json", SearchOption.AllDirectories).Single();
            byte[] before = File.ReadAllBytes(path);
            using var restarted = seed.Restart();
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: restarted.Owner,
                accountService: restarted.Account, retainedStateDirectory: directory, localRosterMetadata: true);
            await runtime.Coordinator.InitializeAsync().WaitAsync(TimeSpan.FromSeconds(20));
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            Require(restarted.Requests == 0 && runtime.Coordinator.State.Profile is null
                && runtime.Coordinator.State.OpenWorkspaces.Single().Id == id
                && runtime.Coordinator.State.OpenWorkspaces.Single().Alias == "Offline saved label",
                "Offline managed restart lost the owner roster or eagerly opened a runner.");
            await runtime.Coordinator.RefreshLocalRunnersAsync();
            Require(runtime.Coordinator.State.OpenWorkspaces.Single().Id == id && runtime.Coordinator.State.Profile is null,
                "Roster refresh opened a runner or lost its identity.");
            Require(File.ReadAllBytes(path).SequenceEqual(before), "Restart/refresh mutated the persisted runner.");
            Console.WriteLine("PASS offline managed runtime/account restart and metadata refresh preserve saved runner bytes");
        }
        finally { Directory.Delete(directory, true); }
    }

    public static async Task RunSavedRosterStartupAsync(string contentRoot, string fixtureDirectory, string selectedId)
    {
        Require(Guid.TryParseExact(selectedId, "N", out _), "Expected a synthetic workspace ID.");
        string[] files = Directory.GetFiles(fixtureDirectory, "*.json");
        Require(files.Length is > 0 and <= 20, "Expected a bounded synthetic roster.");
        int rosterReads = 0;
        var owners = new ControlledLinkedOwner();
        owners.Set(OwnerScope.LocalSingleUser);
        var metrics = new List<BootstrapProductionStage>();
        StartupFinalizationOverviewProbe? finalization = null;
        await using var runtime = new NativeRewardRuntime(contentRoot,
            productionCreationOverview: true, linkedOwners: owners,
            finalizationDecorator: actual => finalization = new(actual, owners.Capture(), metrics),
            foundationReaderDecorator: actual => new StartupFoundationOverviewProbe(actual, owners.Capture(), metrics),
            beforeShellWorkspaceList: () => Interlocked.Increment(ref rosterReads));
        string destination = Path.Combine(runtime.StateDirectory, "workspaces");
        Directory.CreateDirectory(destination);
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string path in files)
        {
            string name = Path.GetFileName(path);
            Require(Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out _)
                && new FileInfo(path).LinkTarget is null, "Expected regular synthetic workspace records.");
            hashes.Add(name, Hash(path));
            File.Copy(path, Path.Combine(destination, name), overwrite: false);
        }
        Require(hashes.ContainsKey(selectedId + ".json"), "Selected fixture is absent from the roster.");
        runtime.Settings.Set("chummer.android.selected-workspace.v1", selectedId);
        // The canonical Shell session takes precedence over Android's fallback
        // hint. Copying runner files alone gives Shell no saved selection and
        // makes it select a recent row instead of the fixture under measurement.
        await ((Chummer.Presentation.Shell.IOwnerBoundShellStateClient)runtime.Client)
            .SaveShellSessionAsync(owners.Capture(), new Chummer.Contracts.Presentation.ShellSessionState(
                ActiveWorkspaceId: selectedId, ActiveTabId: "tab-info"), default);
        Require(runtime.Presenter.State.Profile is null, "Saved fixture was warmed before startup.");
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        await runtime.Coordinator.InitializeAsync().WaitAsync(TimeSpan.FromSeconds(20));
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        var state = runtime.Coordinator.State;
        Console.WriteLine($"Saved synthetic roster: count={files.Length}, rosterReads={rosterReads}, elapsedMs={elapsed.ElapsedMilliseconds}");
        Console.WriteLine($"Saved roster readiness: busy={state.IsBusy}, error={state.Error is not null}, profile={state.Profile is not null}, selected={state.WorkspaceId?.Value == selectedId}, owner={state.DisplayOwnerContext == owners.Capture()}, open={state.OpenWorkspaces.Count}, route={runtime.Coordinator.CaptureInitialPhoneRouteReadiness().Kind}");
        foreach (var metric in metrics)
            Console.WriteLine("STARTUP_PRODUCTION_STAGE " + JsonSerializer.Serialize(metric));
        // Numeric metadata only: the resolver's diagnostics also contain paths,
        // which deliberately must not be serialized into this observation.
        var resolver = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<ICharacterSourceDataResolver>(runtime.Services);
        var diagnostics = resolver.GetType().GetProperty("LastSourceInputSnapshotDiagnostics",
            BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(resolver);
        if (diagnostics is not null)
        {
            foreach (string name in new[] { "PhysicalReadCount", "PhysicalXmlParseCount", "CacheHitCount",
                "ValidationReadCount", "ValidationBytesRead", "DirectoryValidationCount", "PrerequisiteProjectionCount" })
                Console.WriteLine($"STARTUP_SOURCE_COUNT {name}={diagnostics.GetType().GetProperty(name)?.GetValue(diagnostics)}");
            if (diagnostics.GetType().GetProperty("PhysicalReadsByPath")?.GetValue(diagnostics)
                is IReadOnlyDictionary<string, int> captured)
            {
                string root = Path.GetFullPath(contentRoot).TrimEnd(Path.DirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                foreach (var group in captured.Keys.GroupBy(path =>
                    Path.GetFullPath(path).StartsWith(root, StringComparison.Ordinal)
                        ? Path.GetFileName(path) : "outside-content-root").OrderBy(group => group.Key, StringComparer.Ordinal))
                    Console.WriteLine($"STARTUP_SOURCE_FILE name={group.Key}, count={group.Count()}, bytes={group.Sum(path => new FileInfo(path).Length)}");
            }
        }
        Require(state is { IsBusy: false, Error: null, Profile: not null }
            && state.WorkspaceId?.Value == selectedId && state.DisplayOwnerContext == owners.Capture()
            && state.OpenWorkspaces.Count == files.Length && rosterReads == 1
            && runtime.Coordinator.CaptureInitialPhoneRouteReadiness().Kind == PhoneInitialRouteReadinessKind.Ready,
            "Saved roster startup lost a runner, selection, owner, readiness or one-read bound.");
        Require(finalization is { OverviewCalls: 1, LastOverview: not null }
            && ReferenceEquals(state.CreationFinalization, finalization.LastOverview.Finalization.Value),
            "Saved Priority roster must exercise the shared Core overview used by the app.");
        Console.WriteLine("STARTUP_CREATION_OVERVIEW_SHA256 " + Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(finalization!.LastOverview))));
        foreach (var (name, hash) in hashes)
            Require(Hash(Path.Combine(destination, name)) == hash && Hash(Path.Combine(fixtureDirectory, name)) == hash,
                "Read-only startup changed a saved fixture or the retained source bytes.");
        Console.WriteLine("PASS exact saved roster restore: selected owner-bound runner, no saved-byte changes");

        var coldStore = new FileWorkspaceStore(runtime.StateDirectory);
        int row = 0;
        foreach (string path in files.Order(StringComparer.Ordinal))
        {
            var id = new CharacterWorkspaceId(Path.GetFileNameWithoutExtension(path));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var read = coldStore.Get(id);
            Console.WriteLine($"STARTUP_COLD_STORE_ROW index={row++}, bytes={new FileInfo(path).Length}, elapsedMs={watch.ElapsedMilliseconds}, accepted={read.Success}");
        }
        foreach (var (name, hash) in hashes)
            Require(Hash(Path.Combine(destination, name)) == hash && Hash(Path.Combine(fixtureDirectory, name)) == hash,
                "Cold store observation changed a saved fixture or its retained source.");

        // Run wire regressions only AFTER the cold startup measurement. They
        // intentionally use the old reflection contracts as an independent oracle.
        CheckStartupJsonContracts9175(Path.Combine(fixtureDirectory, selectedId + ".json"));
        CheckStartupRestoreDiagnostic9222();
        CheckStartupOverviewDiagnostic9258();
        CheckContactsCompositePreviewReuse9276(runtime.Services, coldStore,
            new CharacterWorkspaceId(selectedId), owners.Capture(), finalization!.LastOverview!);
        foreach (var (name, hash) in hashes)
            Require(Hash(Path.Combine(destination, name)) == hash && Hash(Path.Combine(fixtureDirectory, name)) == hash,
                "Contacts preview regressions changed a saved fixture or its retained source.");

        static string Hash(string path)
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
        }
    }

    // Exercise the actual complete saved runner AFTER cold timing and existing
    // wire/diagnostic checks. The uncached path is the independent result oracle.
    private static void CheckContactsCompositePreviewReuse9276(IServiceProvider services, FileWorkspaceStore store,
        CharacterWorkspaceId id, OwnerContextStamp owner, CharacterCreationOverviewRead overview)
    {
        var workspace = store.Get(id).Value!;
        var resolver = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<ICharacterSourceDataResolver>(services);
        var queries = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<ICharacterFileQueries>(services);
        Type reuseType = typeof(CharacterCreationContactsService).GetNestedType("CompletionPreviewReuse", BindingFlags.NonPublic)!;
        MethodInfo load = typeof(OwnerBoundCharacterCreationCompletionReader)
            .GetMethod("LoadForCompositeEdit", BindingFlags.Static | BindingFlags.NonPublic)!;
        MethodInfo review = typeof(OwnerBoundCharacterCreationCompletionReader)
            .GetMethod("ReviewCompositeEdit", BindingFlags.Static | BindingFlags.NonPublic)!;
        MethodInfo preview = typeof(CharacterCreationContactsService).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(method => method.Name == "PreviewCompletion" && method.GetParameters().Length == 6);
        object stage = Enum.Parse(review.GetParameters()[3].ParameterType, "None");
        IDisposable NewReuse() => (IDisposable)Activator.CreateInstance(reuseType, nonPublic: true)!;
        int Hits(object reuse) => (int)reuseType.GetProperty("ReuseCount", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(reuse)!;
        int UpstreamHits(object reuse) => (int)reuseType.GetProperty("UpstreamReuseCount", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(reuse)!;
        int LifestyleHits(object reuse) => (int)reuseType.GetProperty("LifestyleReuseCount", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(reuse)!;
        CharacterCreationFoundationResult<CharacterCreationCompletionReviewInputs> Load(ICharacterSourceDataResolver source, object? reuse)
        {
            using var operation = (source as ICharacterSourceDataResolverOperationScopeFactory)?.CreateOperationScope();
            return (CharacterCreationFoundationResult<CharacterCreationCompletionReviewInputs>)
                load.Invoke(null, [workspace, operation ?? source, queries, reuse])!;
        }
        CharacterCreationFoundationResult<CharacterCreationCompletionReview> Review(CharacterCreationCompletionReviewInputs inputs, object? reuse)
            => (CharacterCreationFoundationResult<CharacterCreationCompletionReview>)review.Invoke(null,
                [workspace, inputs, inputs.Skills.CompositeBaseline!.Selections, stage, reuse])!;

        var cold = Load(resolver, null);
        Require(cold.Value is not null && cold.Blockers.Count == 0,
            "SETUP complete saved Contacts inputs failed current source/history admission.");
        var inputs = cold.Value!;
        CheckCompletionInputJson9429(inputs);
        var choices = inputs.Skills.CompositeBaseline!.Selections;
        var coldReview = Review(inputs, null);
        using (var reuse = NewReuse())
        {
            var loaded = Load(resolver, reuse);
            Require(UpstreamHits(reuse) == 1 && JsonSerializer.Serialize(loaded) == JsonSerializer.Serialize(cold),
                "Contacts did not consume the exact Lifestyle upstream calculation or changed the current input bundle.");
            var reviewed = Review(loaded.Value!, reuse);
            Require(Hits(reuse) == 1 && LifestyleHits(reuse) == 1
                && JsonSerializer.Serialize(reviewed) == JsonSerializer.Serialize(coldReview),
                "Combined review did not consume one exact Contacts calculation or changed its full result.");
            Require(JsonSerializer.Serialize(Review(loaded.Value!, reuse)) == JsonSerializer.Serialize(coldReview)
                && Hits(reuse) == 1 && LifestyleHits(reuse) == 1,
                "Consumed composite preparation was replayed or independent review changed.");
        }

        // Resources changes the cash conversion while retaining the same Contacts
        // selections. Compare its entire review with an independent uncached read,
        // Baseline review consumes the private preparation; the subsequent changed
        // amount must independently price its funding and retain the same result.
        object resourcesStage = Enum.Parse(review.GetParameters()[3].ParameterType, "Resources");
        CharacterCreationFoundationResult<CharacterCreationCompletionReview> ReviewResourcesBaseline(
            CharacterCreationCompletionReviewInputs current, object? reuse)
            => (CharacterCreationFoundationResult<CharacterCreationCompletionReview>)review.Invoke(null,
                [workspace, current, choices, resourcesStage, reuse])!;
        var independentBaseline = ReviewResourcesBaseline(inputs, null);
        foreach (int investment in new[] { choices.TotalKarmaInvestment, choices.TotalKarmaInvestment == 0 ? 1 : 0 })
        {
            var selected = choices with { TotalKarmaInvestment = investment };
            CharacterCreationFoundationResult<CharacterCreationCompletionReview> ReviewResources(
                CharacterCreationCompletionReviewInputs current, object? reuse)
                => (CharacterCreationFoundationResult<CharacterCreationCompletionReview>)review.Invoke(null,
                    [workspace, current, selected, resourcesStage, reuse])!;
            var independent = ReviewResources(inputs, null);
            Require(independent.Value is not null && independent.Blockers.Count == 0,
                "SETUP actual saved Resources review must allow the chosen conversion.");
            using var reuse = NewReuse();
            var loaded = Load(resolver, reuse);
            Require(JsonSerializer.Serialize(loaded) == JsonSerializer.Serialize(cold) && UpstreamHits(reuse) == 1,
                "Resources reuse changed current source/history admission or skipped its upstream calculation.");
            Require(JsonSerializer.Serialize(ReviewResourcesBaseline(loaded.Value!, reuse))
                == JsonSerializer.Serialize(independentBaseline) && LifestyleHits(reuse) == 1 && Hits(reuse) == 1,
                "Resources did not reuse its exact baseline preparation or changed its full review.");
            var reviewed = ReviewResources(loaded.Value!, reuse);
            Require(JsonSerializer.Serialize(reviewed) == JsonSerializer.Serialize(independent) && Hits(reuse) == 1,
                "Resources changed balances, authority or review digest after consuming its baseline preparation.");
            Require(JsonSerializer.Serialize(Review(loaded.Value!, reuse)) == JsonSerializer.Serialize(coldReview)
                && Hits(reuse) == 1 && LifestyleHits(reuse) == 1,
                "Resources reused a consumed preparation in a later review.");
        }
        Console.WriteLine("PASS Resources composite reuse: unchanged and changed Karma retain full uncached reviews and one-use bounds");

        // The preparation deliberately excludes the basket/loadout. Their prices
        // must still be evaluated, including the actual saved typed loadout.
        var purchased = choices.Gear.First(selection => inputs.Lifestyles.Gear.State.Authority.Options
            .Single(option => option.OptionId == selection.OptionId).PackageCost > 0m);
        var changedBasket = choices.Gear.Select(selection => selection == purchased
            ? selection with { Quantity = checked(selection.Quantity + 1) } : selection).ToArray();
        var gearChoices = choices with { Gear = changedBasket };
        object gearStage = Enum.Parse(review.GetParameters()[3].ParameterType, "Gear");
        CharacterCreationFoundationResult<CharacterCreationCompletionReview> ReviewGear(
            CharacterCreationCompletionReviewInputs current, object? reuse)
            => (CharacterCreationFoundationResult<CharacterCreationCompletionReview>)review.Invoke(null,
                [workspace, current, gearChoices, gearStage, reuse])!;
        var independentGear = ReviewGear(inputs, null);
        Require(independentGear.Value is not null && independentGear.Blockers.Count == 0
            && independentGear.Value.Lifestyles!.Gear.Budget.BasketCost > coldReview.Value!.Lifestyles!.Gear.Budget.BasketCost,
            "SETUP changed basket must be affordable and increase the actual purchase cost.");
        using (var reuse = NewReuse())
        {
            var loaded = Load(resolver, reuse);
            Require(JsonSerializer.Serialize(ReviewGear(loaded.Value!, reuse)) == JsonSerializer.Serialize(independentGear)
                && LifestyleHits(reuse) == 1, "Reused preparation failed to independently price changed Gear and the actual loadout.");
        }

        MethodInfo lifestyleKey = reuseType.GetMethod("CreateLifestyleKey", BindingFlags.Instance | BindingFlags.NonPublic)!;
        MethodInfo takeLifestyle = reuseType.GetMethod("TryTakeLifestyle", BindingFlags.Instance | BindingFlags.NonPublic)!;
        string LifestyleKey(object reuse, CharacterCreationLifestylesCompletionInputs current, int investment)
            => (string)lifestyleKey.Invoke(reuse, [current, inputs.Magic, choices.AttributeAllocations,
                choices.MagicSelections, choices.QualityOptionIds, investment])!;
        foreach (var changed in new[]
        {
            inputs.Lifestyles with { Qualities = inputs.Lifestyles.Qualities with
                { Binding = inputs.Lifestyles.Qualities.Binding with
                    { ContentRevision = inputs.Lifestyles.Qualities.Binding.ContentRevision + 1 } } },
            inputs.Lifestyles with { Qualities = inputs.Lifestyles.Qualities with
                { Authority = inputs.Lifestyles.Qualities.Authority with { Options = [] } } }
        })
        {
            using var reuse = NewReuse();
            Require(Load(resolver, reuse).Value is not null, "SETUP preparation load failed.");
            Require(takeLifestyle.Invoke(reuse, [LifestyleKey(reuse, changed, choices.TotalKarmaInvestment), CancellationToken.None]) is null
                && LifestyleHits(reuse) == 0, "Changed nested authority/revision reused Lifestyle preparation under the old SnapshotDigest.");
            Require(takeLifestyle.Invoke(reuse, [LifestyleKey(reuse, inputs.Lifestyles, choices.TotalKarmaInvestment), CancellationToken.None]) is null,
                "A mismatched Lifestyle preparation survived one-use invalidation.");
        }
        using (var reuse = NewReuse())
        {
            Require(Load(resolver, reuse).Value is not null, "SETUP preparation load failed.");
            int changedInvestment = choices.TotalKarmaInvestment == 0 ? 1 : 0;
            Require(takeLifestyle.Invoke(reuse, [LifestyleKey(reuse, inputs.Lifestyles, changedInvestment), CancellationToken.None]) is null
                && LifestyleHits(reuse) == 0, "Different Karma funding reused the baseline preparation.");
        }
        using (var reuse = NewReuse())
        {
            Require(Load(resolver, reuse).Value is not null, "SETUP preparation load failed.");
            string key = LifestyleKey(reuse, inputs.Lifestyles, choices.TotalKarmaInvestment);
            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            bool cancellationRejected = false;
            try { takeLifestyle.Invoke(reuse, [key, canceled.Token]); }
            catch (TargetInvocationException error) when (error.InnerException is OperationCanceledException)
            { cancellationRejected = true; }
            Require(cancellationRejected && LifestyleHits(reuse) == 0,
                "Canceled review consumed a Lifestyle preparation.");
            reuse.Dispose();
            Require(reuseType.GetField("_lifestyleSession", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(reuse) is null,
                "Disposed operation retained the private Lifestyle preparation.");
            bool disposedRejected = false;
            try { takeLifestyle.Invoke(reuse, [key, CancellationToken.None]); }
            catch (TargetInvocationException error) when (error.InnerException is ObjectDisposedException)
            { disposedRejected = true; }
            Require(disposedRejected, "Disposed operation revived a Lifestyle preparation.");
        }
        Console.WriteLine("PASS Lifestyle preparation reuse: full review equivalence, changed basket/loadout pricing, stale inputs and one-use invalidation");

        CharacterCreationContactResult<CharacterCreationContactsCompletionProjection> Preview(
            CharacterCreationContactsCompletionInputs input, object? reuse,
            IReadOnlyList<CharacterCreationKarmaContactSelection>? selections = null, CancellationToken cancellationToken = default)
            => (CharacterCreationContactResult<CharacterCreationContactsCompletionProjection>)preview.Invoke(null,
                [input, choices.AttributeAllocations, choices.QualityOptionIds, selections ?? choices.Contacts, cancellationToken, reuse])!;
        var pure = Preview(inputs.Contacts, null);
        Require(pure.Value is not null && pure.Blockers.Count == 0 && pure.Value.Contacts.Count > 0,
            "SETUP actual saved Contacts preview is unavailable.");
        string expected = JsonSerializer.Serialize(pure);
        var rememberUpstream = reuseType.GetMethod("RememberUpstream", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var takeUpstream = reuseType.GetMethod("TryTakeUpstream", BindingFlags.Instance | BindingFlags.NonPublic)!;
        void SeedUpstream(object reuse) => rememberUpstream.Invoke(reuse,
            [inputs.Contacts.Qualities, choices.AttributeAllocations, choices.QualityOptionIds, pure.Value!.Upstream]);
        using (var reuse = NewReuse())
        {
            SeedUpstream(reuse);
            Require(JsonSerializer.Serialize(Preview(inputs.Contacts, reuse)) == expected && UpstreamHits(reuse) == 1,
                "Reusing the actual upstream calculation changed full Contacts pricing.");
        }
        foreach (var changed in new[]
        {
            inputs.Contacts.Qualities with { Binding = inputs.Contacts.Qualities.Binding with
                { ContentRevision = inputs.Contacts.Qualities.Binding.ContentRevision + 1 } },
            inputs.Contacts.Qualities with { Binding = inputs.Contacts.Qualities.Binding with { AuxiliaryStateDigest = new string('0', 64) } },
            // Keep the supplied SnapshotDigest: the private key must hash the
            // entire nested authority, not trust an old digest or DTO identity.
            inputs.Contacts.Qualities with { Authority = inputs.Contacts.Qualities.Authority with { Options = [] } }
        })
        {
            using var reuse = NewReuse();
            SeedUpstream(reuse);
            Require(takeUpstream.Invoke(reuse,
                [changed, choices.AttributeAllocations, choices.QualityOptionIds, CancellationToken.None]) is null
                && UpstreamHits(reuse) == 0, "Changed source/history/revision reused upstream authority.");
            Require(takeUpstream.Invoke(reuse,
                [inputs.Contacts.Qualities, choices.AttributeAllocations, choices.QualityOptionIds, CancellationToken.None]) is null,
                "A mismatched upstream calculation survived one-shot invalidation.");
        }
        using (var reuse = NewReuse())
        {
            SeedUpstream(reuse);
            Require(takeUpstream.Invoke(reuse, [inputs.Contacts.Qualities, choices.AttributeAllocations,
                choices.QualityOptionIds.Append("different-quality-choice-9276").ToArray(), CancellationToken.None]) is null
                && UpstreamHits(reuse) == 0, "Different quality selections reused an old upstream calculation.");
        }
        using (var reuse = NewReuse())
        {
            var first = Preview(inputs.Contacts, reuse);
            var mutable = (IList<CharacterCreationContactProjection>)first.Value!.Contacts;
            mutable[0] = mutable[0] with { Loyalty = mutable[0].Loyalty + 1 };
            var second = Preview(inputs.Contacts, reuse);
            Require(Hits(reuse) == 1 && JsonSerializer.Serialize(second) == expected,
                "Caller mutation reached the privately retained Contacts result.");
            ((IList<CharacterCreationContactProjection>)second.Value!.Contacts)[0] = mutable[0];
            Require(JsonSerializer.Serialize(Preview(inputs.Contacts, reuse)) == expected && Hits(reuse) == 1,
                "A returned reused DTO contaminated a later calculation.");
        }
        using (var reuse = NewReuse())
        {
            var changed = choices.Contacts.ToArray();
            _ = Preview(inputs.Contacts, reuse, changed);
            changed[0] = changed[0] with { Identity = changed[0].Identity with { Notes = "changed contact choice 9276" } };
            Require(JsonSerializer.Serialize(Preview(inputs.Contacts, reuse, changed))
                    == JsonSerializer.Serialize(Preview(inputs.Contacts, null, changed)) && Hits(reuse) == 0,
                "A same-object selection mutation reused the prior calculation.");
            Require(JsonSerializer.Serialize(Preview(inputs.Contacts, reuse)) == expected && Hits(reuse) == 0,
                "A mismatched one-shot calculation survived and was reused after restoration.");
        }
        foreach (var changed in new[]
        {
            inputs.Contacts with { Binding = inputs.Contacts.Binding with { WorkspaceId = new(Guid.NewGuid().ToString("N")) } },
            inputs.Contacts with { Binding = inputs.Contacts.Binding with { ContentRevision = inputs.Contacts.Binding.ContentRevision + 1 } },
            inputs.Contacts with { Binding = inputs.Contacts.Binding with { AuxiliaryStateDigest = new string('0', 64) } },
            inputs.Contacts with { Binding = inputs.Contacts.Binding with { SourceDigest = new string('0', 64) } },
            inputs.Contacts with { Qualities = inputs.Contacts.Qualities with
                { Authority = inputs.Contacts.Qualities.Authority with { Options = [] } } }
        })
        {
            using var reuse = NewReuse();
            _ = Preview(inputs.Contacts, reuse);
            var result = Preview(changed, reuse);
            Require(result.Value is null && Hits(reuse) == 0
                && JsonSerializer.Serialize(result) == JsonSerializer.Serialize(Preview(changed, null)),
                "Changed workspace/revision/history/source or nested authority bypassed current input checks.");
        }
        using (var reuse = NewReuse())
        {
            _ = Preview(inputs.Contacts, reuse);
            var denied = Load(new MissingContactsSource9276(), reuse);
            Require(denied.Value is null && denied.Blockers.Count != 0 && Hits(reuse) == 0,
                "Retained pure pricing substituted for current source loading.");
        }
        using (var retry = NewReuse())
        {
            var loaded = Load(resolver, retry);
            Require(loaded.Value is not null && JsonSerializer.Serialize(Review(loaded.Value, retry))
                == JsonSerializer.Serialize(coldReview) && Hits(retry) == 1,
                "Fresh read/review could not recover independently after source failure.");
        }
        using (var reuse = NewReuse())
        {
            _ = Preview(inputs.Contacts, reuse);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            bool cancelled = false;
            try { _ = Preview(inputs.Contacts, reuse, cancellationToken: cancellation.Token); }
            catch (TargetInvocationException error) when (error.InnerException is OperationCanceledException) { cancelled = true; }
            Require(cancelled && Hits(reuse) == 0, "Contacts reuse ignored cancellation.");
        }
        var disposed = NewReuse();
        _ = Preview(inputs.Contacts, disposed);
        disposed.Dispose();
        bool refused = false;
        try { _ = Preview(inputs.Contacts, disposed); }
        catch (TargetInvocationException error) when (error.InnerException is ObjectDisposedException) { refused = true; }
        Require(refused, "Disposed Contacts reuse retained a usable result.");

        var finalizer = (IOwnerBoundCharacterCreationOverviewReader)Microsoft.Extensions.DependencyInjection
            .ServiceProviderServiceExtensions.GetRequiredService<IOwnerBoundCharacterCreationFinalizationService>(services);
        var foreign = new OwnerContextStamp(owner.Owner, owner.AuthorityInstanceId, owner.TransitionRevision + 1);
        Require(finalizer.LoadOverview(foreign, id, true) is null,
            "A stale owner acquired a retained Contacts preview through shared overview.");
        var differentOwner = new OwnerContextStamp(new OwnerScope("contacts-other-owner-9276"),
            owner.AuthorityInstanceId, owner.TransitionRevision);
        Require(finalizer.LoadOverview(differentOwner, id, true) is null,
            "A different owner acquired Contacts data through shared overview.");
        Require(JsonSerializer.Serialize(finalizer.LoadOverview(owner, id, true)) == JsonSerializer.Serialize(overview),
            "Independent admitted overview changed after reuse, source failure or rejected owner.");
        Console.WriteLine("PASS Contacts composite preview reuse: exact full review, detached results, current source/owner/revision, mutation/cancellation/disposal");
    }

    private sealed class MissingContactsSource9276 : ICharacterSourceDataResolver
    {
        public ICharacterSourceDataContext? TryCreateContext(string characterXml) => null;
    }

    // Run after the real cold restore and wire checks. These synthetic events
    // test diagnostic privacy/lifetime/bounds, never application performance.
    internal static void RunStartupTimingDiagnostics9730()
    {
        CheckStartupRestoreDiagnostic9222();
        CheckStartupAdmissionDiagnostic9887();
        CheckStartupOverviewDiagnostic9258();
        CheckInitialPhoneRouteFailureDiagnostic9815();
    }

    private static void CheckStartupAdmissionDiagnostic9887()
    {
        Type observerType = typeof(RunnerSessionCoordinator).GetNestedType(
            "StartupShellTiming8910", BindingFlags.NonPublic)!;
        ConstructorInfo constructor = observerType.GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null)!;
        MethodInfo beginRestore = observerType.GetMethod("BeginSelectedRestore",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        using var source = new System.Diagnostics.ActivitySource("Chummer.Startup.Shell8910");
        using var caller = new System.Diagnostics.Activity("fixture-caller-9887").Start();
        using var captured = new StringWriter(CultureInfo.InvariantCulture);
        TextWriter previous = Console.Out;
        IDisposable? observer = null;
        string[] phases =
        [
            "admission-context", "admission-scope-open", "admission-catalog-profile",
            "admission-execute-profile", "admission-catalog-metatypes", "admission-execute-metatypes",
            "admission-catalog-priorities", "admission-execute-priorities", "admission-catalog-skills",
            "admission-execute-skills", "admission-catalog-qualities", "admission-execute-qualities",
            "admission-catalog-traditions", "admission-execute-traditions", "admission-catalog-streams",
            "admission-execute-streams", "admission-catalog-powers", "admission-execute-powers",
            "admission-catalog-spells", "admission-execute-spells", "admission-catalog-complex-forms",
            "admission-execute-complex-forms", "admission-catalog-gear", "admission-execute-gear",
            "admission-catalog-lifestyles", "admission-execute-lifestyles", "admission-catalog-weapons",
            "admission-execute-weapons", "admission-catalog-armor", "admission-execute-armor",
            "admission-scope-retire", "admission-final-fences", "admission-issue",
        ];
        try
        {
            Console.SetOut(captured);
            observer = (IDisposable)constructor.Invoke(null);
            Require(source.StartActivity("admission-evaluate") is null,
                "Admission diagnostic must wait for a retained-record boundary.");
            Require(source.StartActivity(phases[0]) is null,
                "Admission subdivision was sampled outside its first evaluation.");
            using (source.StartActivity("record-current-environment"))
            {
                using var admission = source.StartActivity("admission-evaluate");
                Require(admission is not null, "First retained admission was not sampled.");
                foreach (string phase in phases)
                {
                    using var activity = source.StartActivity(phase);
                    Require(activity is not null, "Fixed admission subdivision was not sampled.");
                    activity!.SetTag("fixture-private-tag", "fixture-private-content-9887");
                    activity.AddBaggage("fixture-private-baggage", "fixture-private-content-9887");
                }
                Require(source.StartActivity("admission-fixture-private-9887") is null,
                    "Unknown admission stage was sampled.");
            }
            // Another listener may create activities even when this observer declines them.
            // Emission must still be restricted to the exact first admission ancestry.
            using (var other = new System.Diagnostics.ActivityListener
            {
                ShouldListenTo = candidate => candidate.Name == "Chummer.Startup.Shell8910",
                Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) =>
                    System.Diagnostics.ActivitySamplingResult.PropagationData,
                SampleUsingParentId = (ref System.Diagnostics.ActivityCreationOptions<string> _) =>
                    System.Diagnostics.ActivitySamplingResult.PropagationData
            })
            {
                System.Diagnostics.ActivitySource.AddActivityListener(other);
                using var boundary = source.StartActivity("record-current-environment");
                using var later = source.StartActivity("admission-evaluate");
                Require(later is not null, "Competing listener did not exercise later admission activities.");
                foreach (string phase in phases)
                    using (source.StartActivity(phase)) { }
            }
            using ((IDisposable?)beginRestore.Invoke(observer, null))
            using (source.StartActivity("record-current-environment"))
                Require(source.StartActivity("admission-evaluate") is null,
                    "Restore phase reset the first-admission observation.");
            Require(captured.ToString().Length == 0,
                "Admission diagnostic wrote synchronously on the admission path.");
            DisposeStartupDiagnostic9723(observer);
            Require(ReferenceEquals(System.Diagnostics.Activity.Current, caller),
                "Admission diagnostic did not restore caller ancestry.");
        }
        finally
        {
            if (observer is not null) DisposeStartupDiagnostic9723(observer);
            Console.SetOut(previous);
        }
        const string prefix = "CHUMMER_STARTUP_STAGE ";
        string output = captured.ToString();
        string[] lines = output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Require(lines.Length == phases.Length + 9 && !output.Contains("fixture-private", StringComparison.Ordinal),
            "Admission observation was repeated, leaked private data, or lost its surrounding boundaries.");
        var observed = new List<string>();
        foreach (string line in lines)
        {
            Require(line.StartsWith(prefix, StringComparison.Ordinal), "Unexpected admission diagnostic record.");
            using var record = JsonDocument.Parse(line[prefix.Length..]);
            JsonElement row = record.RootElement;
            Require(row.EnumerateObject().Select(property => property.Name).SequenceEqual(
                    new[] { "schema", "stage", "elapsedMs" })
                && row.GetProperty("schema").GetString() == "chummer.android.startup-stage-timing/v1"
                && row.GetProperty("elapsedMs").TryGetInt64(out long elapsed) && elapsed >= 0,
                "Admission diagnostic emitted a non-metadata field or invalid duration.");
            string stage = row.GetProperty("stage").GetString()!;
            if (stage.StartsWith("shell-detail-admission-", StringComparison.Ordinal)) observed.Add(stage);
        }
        Require(observed.SequenceEqual(phases.Append("admission-evaluate")
                .Select(name => "shell-detail-" + name + "-end")),
            "First admission subdivisions must be fixed, ordered, stop-only, and observed once.");
        Console.WriteLine("PASS first retained admission diagnostic: bounded fixed metadata, stop-only, no repeat after restore");
    }

    private static void CheckInitialPhoneRouteFailureDiagnostic9815()
    {
        const string privateText = "fixture-private-startup-failure-9815";
        const string prefix = "CHUMMER_INITIAL_PHONE_ROUTE_FAILURE ";
        (InitialPhoneRouteFailureStage Stage, string Label)[] stages =
        [
            (InitialPhoneRouteFailureStage.Initialize, "initialize"),
            (InitialPhoneRouteFailureStage.Queue, "queue"),
            (InitialPhoneRouteFailureStage.Navigate, "navigate"),
            (InitialPhoneRouteFailureStage.OwnerCheck, "post-presenter-owner-check"),
            (InitialPhoneRouteFailureStage.SelectedRestore, "selected-workspace-restore"),
            (InitialPhoneRouteFailureStage.SelectedRestoreRejected, "selected-workspace-rejected")
        ];
        (Exception Error, string Category)[] errors =
        [
            (new InvalidOperationException(privateText, new Exception(privateText)), "invalid-operation"),
            (new OperationCanceledException(privateText), "cancelled"),
            (new IOException(privateText), "io"),
            (new UnauthorizedAccessException(privateText), "unauthorized"),
            (new PrivateStartupFailure9815(), "other")
        ];
        TextWriter previous = Console.Out;
        using var captured = new StringWriter(CultureInfo.InvariantCulture);
        using var failing = new FailingStartupFailureWriter9815();
        try
        {
            Console.SetOut(captured);
            foreach (var stage in stages)
                foreach (var error in errors)
                    InitialPhoneRouteFailureDiagnostic.Write(stage.Stage, error.Error);
            string beforeUnknown = captured.ToString();
            InitialPhoneRouteFailureDiagnostic.Write((InitialPhoneRouteFailureStage)int.MaxValue, errors[0].Error);
            Require(captured.ToString() == beforeUnknown, "Unknown startup failure stage was serialized.");
            Console.SetOut(failing);
            InitialPhoneRouteFailureDiagnostic.Write(InitialPhoneRouteFailureStage.Initialize, errors[0].Error);
            Require(failing.Attempts == 1, "Startup failure sink was skipped or retried.");
        }
        finally { Console.SetOut(previous); }

        string output = captured.ToString();
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Require(lines.Length == stages.Length * errors.Length
            && !output.Contains(privateText, StringComparison.Ordinal)
            && !output.Contains(nameof(PrivateStartupFailure9815), StringComparison.Ordinal),
            "Startup failure diagnostic exposed private exception content or emitted extra records.");
        for (int index = 0; index < lines.Length; index++)
        {
            Require(lines[index].StartsWith(prefix, StringComparison.Ordinal), "Unexpected startup failure prefix.");
            using var record = JsonDocument.Parse(lines[index][prefix.Length..]);
            JsonElement row = record.RootElement;
            Require(row.EnumerateObject().Select(property => property.Name).SequenceEqual(
                    new[] { "schema", "stage", "exceptionCategory" })
                && row.GetProperty("schema").GetString() == "chummer.android.initial-phone-route-failure/v1"
                && row.GetProperty("stage").GetString() == stages[index / errors.Length].Label
                && row.GetProperty("exceptionCategory").GetString() == errors[index % errors.Length].Category,
                "Startup failure diagnostic lost its fixed stage/category or added non-metadata fields.");
        }
        Console.WriteLine("PASS startup failure diagnostic: fixed stages/categories, private exceptions, unknown-stage silence, failing sink");
    }

    private sealed class PrivateStartupFailure9815 : Exception { }

    private sealed class FailingStartupFailureWriter9815 : StringWriter
    {
        internal int Attempts { get; private set; }
        public override void WriteLine(string? value)
        {
            Attempts++;
            throw new IOException("fixture-private-startup-sink-9815");
        }
    }

    private static void CheckStartupRestoreDiagnostic9222()
    {
        Type observerType = typeof(RunnerSessionCoordinator).GetNestedType(
            "StartupShellTiming8910", BindingFlags.NonPublic)!;
        ConstructorInfo constructor = observerType.GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null)!;
        using var source = new System.Diagnostics.ActivitySource("Chummer.Startup.Shell8910");
        using var foreign = new System.Diagnostics.ActivitySource("fixture-foreign-source-9222");
        using var caller = new System.Diagnostics.Activity("fixture-caller-9222").Start();
        TextWriter previous = Console.Out;
        using var captured = new StringWriter(CultureInfo.InvariantCulture);
        IDisposable? observer = null;
        string[] initialization = ["bootstrap-request", "bootstrap-dispatched", "bootstrap-inbound",
            "bootstrap-projection", "bootstrap-settings-catalogs", "shell-roster", "roster-inventory"];
        string[] boundaries = ["restore-overview-load", "restore-overview-read", "restore-overview-prepare",
            "roster-selected-read", "roster-non-selected-read", "roster-selection-unknown-read",
            "display-read-roster", "display-read-overview", "display-read-verification", "display-read-condition",
            "record-read-decode", "record-materialize", "record-history-ledger", "record-rule-sources",
            "record-current-environment", "record-augmentation-ledger"];
        try
        {
            Console.SetOut(captured);
            using (source.StartActivity(boundaries[0])) { }
            Require(captured.ToString().Length == 0, "Restore diagnostic emitted outside its invocation.");
            observer = (IDisposable)constructor.Invoke(null);
            var root = System.Diagnostics.Activity.Current;
            Require(root is not null && !ReferenceEquals(root, caller), "Restore diagnostic has no invocation root.");
            using (foreign.StartActivity(boundaries[0])) { }
            using (source.StartActivity("fixture-private-name-9222")) { }
            // A matching source/name from a different ancestry must stay silent.
            System.Diagnostics.Activity.Current = caller;
            try { using (source.StartActivity(boundaries[0])) { } }
            finally { System.Diagnostics.Activity.Current = root; }
            Require(captured.ToString().Length == 0, "Restore diagnostic accepted an unknown source/name or foreign invocation.");
            foreach (string boundary in initialization)
                using (var activity = source.StartActivity(boundary))
                    Require(activity is not null, "Startup diagnostic did not sample an initialization boundary.");
            for (int index = 0; index < 60; index++)
                using (source.StartActivity("workspace-open")) { }
            MethodInfo beginRestore = observerType.GetMethod("BeginSelectedRestore",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            using ((IDisposable?)beginRestore.Invoke(observer, null)) { }
            foreach (string boundary in boundaries)
            {
                using var activity = source.StartActivity(boundary);
                Require(activity is not null, "Restore diagnostic did not sample a fixed overview boundary.");
                activity!.SetTag("fixture-private-tag", "fixture-private-content-9222");
                activity.AddBaggage("fixture-private-baggage", "fixture-private-content-9222");
            }
            for (int index = 0; index < 120; index++)
                using (source.StartActivity("workspace-open")) { }
            // Re-entering the restore phase cannot reset or enlarge its budget.
            using ((IDisposable?)beginRestore.Invoke(observer, null)) { }
            Require(captured.ToString().Length == 0, "Timing callbacks synchronously called the log writer.");
            DisposeStartupDiagnostic9723(observer);
            observer = null;
            Require(ReferenceEquals(System.Diagnostics.Activity.Current, caller),
                "Restore diagnostic did not restore its caller's activity.");
            string beforeLate = captured.ToString();
            using (source.StartActivity(boundaries[0])) { }
            Require(captured.ToString() == beforeLate, "Disposed restore diagnostic emitted late activity.");
        }
        finally
        {
            try { if (observer is not null) DisposeStartupDiagnostic9723(observer); }
            finally { Console.SetOut(previous); }
        }

        const string prefix = "CHUMMER_STARTUP_STAGE ";
        string output = captured.ToString();
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Require(lines.Length == 290 && !output.Contains("fixture-private", StringComparison.Ordinal),
            "Startup diagnostic exceeded 96 + 192 details plus two markers or exposed private activity data.");
        string[] expectedInitialize = initialization.SelectMany(name => new[]
            { "shell-detail-" + name + "-begin", "shell-detail-" + name + "-end" }).ToArray();
        string[] expectedRestore = new[] { "restore-selected" }.Concat(boundaries).SelectMany(name => new[]
            { "shell-detail-" + name + "-begin", "shell-detail-" + name + "-end" }).ToArray();
        for (int index = 0; index < lines.Length; index++)
        {
            Require(lines[index].StartsWith(prefix, StringComparison.Ordinal), "Unexpected diagnostic output.");
            using var record = JsonDocument.Parse(lines[index][prefix.Length..]);
            JsonElement row = record.RootElement;
            Require(row.EnumerateObject().Select(property => property.Name).SequenceEqual(
                new[] { "schema", "stage", "elapsedMs" })
                && row.GetProperty("schema").GetString() == "chummer.android.startup-stage-timing/v1"
                && row.GetProperty("elapsedMs").TryGetInt64(out long elapsed) && elapsed >= 0,
                "Restore diagnostic emitted non-metadata fields or an invalid duration.");
            string stage = row.GetProperty("stage").GetString()!;
            int phaseIndex = index < 97 ? index : index - 97;
            int phaseLimit = index < 97 ? 96 : 192;
            string[] expectedFirst = index < 97 ? expectedInitialize : expectedRestore;
            string truncation = index < 97 ? "shell-detail-initialize-truncated" : "shell-detail-truncated";
            Require(stage == (phaseIndex < expectedFirst.Length ? expectedFirst[phaseIndex]
                : phaseIndex == phaseLimit ? truncation
                : "shell-detail-workspace-open-" + (phaseIndex % 2 == 0 ? "begin" : "end")),
                "Restore diagnostic lost ordering or its explicit truncation marker.");
            if (stage.EndsWith("-begin", StringComparison.Ordinal) || stage.EndsWith("-truncated", StringComparison.Ordinal))
                Require(row.GetProperty("elapsedMs").GetInt64() == 0, "Diagnostic entry/marker duration was nonzero.");
        }
        Console.WriteLine("PASS startup diagnostic: scoped fixed metadata, 96 + 192 details, two truncation markers, deferred writer, disposed listener");
    }

    private static void DisposeStartupDiagnostic9723(IDisposable observer)
    {
        observer.Dispose();
        ((Task)observer.GetType().GetProperty("FlushTask", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(observer)!).GetAwaiter().GetResult();
    }

    // Fixed wire-name admission only; the real startup harness above exercises Core.
    // Synthetic activities do not measure application or native performance.
    private static void CheckStartupOverviewDiagnostic9258()
    {
        Type observerType = typeof(RunnerSessionCoordinator).GetNestedType(
            "StartupShellTiming8910", BindingFlags.NonPublic)!;
        ConstructorInfo constructor = observerType.GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null)!;
        using var source = new System.Diagnostics.ActivitySource("Chummer.Application.CharacterCreation.Completion");
        string[] boundaries = ["overview-foundation", "overview-contacts", "overview-lifestyles",
            "overview-finalization", "overview-qualities", "overview-magic",
            "contacts-composite-load", "contacts-composite-review",
            "contacts-input-skills", "contacts-input-magic", "contacts-input-lifestyles",
            "contacts-input-contacts", "contacts-input-compose"];
        TextWriter previous = Console.Out;
        using var captured = new StringWriter(CultureInfo.InvariantCulture);
        var caller = System.Diagnostics.Activity.Current;
        try
        {
            Console.SetOut(captured);
            foreach (string boundary in boundaries)
                using (var activity = source.StartActivity(boundary))
                    Require(activity is null, "Disabled overview diagnostic sampled a boundary.");
            Require(captured.ToString().Length == 0, "Disabled overview diagnostic emitted output.");
            var observer = (IDisposable)constructor.Invoke(null);
            try
            {
                using (source.StartActivity("contacts-input-unlisted")) { }
                foreach (string boundary in boundaries)
                    using (var activity = source.StartActivity(boundary))
                    {
                        Require(activity is not null, "Overview diagnostic did not admit a fixed Core boundary.");
                        activity!.SetTag("fixture-private-tag", "fixture-private-content-9303");
                        activity.AddBaggage("fixture-private-baggage", "fixture-private-content-9303");
                    }
            }
            finally { DisposeStartupDiagnostic9723(observer); }
            Require(ReferenceEquals(System.Diagnostics.Activity.Current, caller),
                "Overview diagnostic did not restore its caller's activity.");
            string beforeLate = captured.ToString();
            foreach (string boundary in boundaries)
                using (var activity = source.StartActivity(boundary))
                    Require(activity is null, "Disposed overview diagnostic sampled a boundary.");
            Require(captured.ToString() == beforeLate, "Disposed overview diagnostic emitted output.");
        }
        finally { Console.SetOut(previous); }

        const string prefix = "CHUMMER_STARTUP_STAGE ";
        string[] stages = captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line =>
            {
                Require(line.StartsWith(prefix, StringComparison.Ordinal), "Unexpected overview diagnostic output.");
                using var record = JsonDocument.Parse(line[prefix.Length..]);
                JsonElement row = record.RootElement;
                Require(row.EnumerateObject().Select(property => property.Name).SequenceEqual(
                        new[] { "schema", "stage", "elapsedMs" })
                    && row.GetProperty("schema").GetString() == "chummer.android.startup-stage-timing/v1"
                    && row.GetProperty("elapsedMs").TryGetInt64(out long elapsed) && elapsed >= 0,
                    "Overview diagnostic emitted non-metadata fields or an invalid duration.");
                return row.GetProperty("stage").GetString()!;
            }).ToArray();
        Require(stages.SequenceEqual(boundaries.SelectMany(name => new[]
            { "shell-detail-" + name + "-begin", "shell-detail-" + name + "-end" })),
            "Overview diagnostic lost a fixed begin/end mapping or ordering.");
        Console.WriteLine("PASS overview diagnostic: fixed Core boundaries, disabled/disposed silence");
    }

    private static void CheckStartupJsonContracts9175(string fixturePath)
    {
        using var saved = JsonDocument.Parse(File.ReadAllBytes(fixturePath));
        var state = saved.RootElement.GetProperty("AuxiliaryState")
            .Deserialize<WorkspaceDocumentAuxiliaryState>()!;
        var options = new JsonSerializerOptions
        { Converters = { new WorkspaceDocumentAuxiliaryStateJsonConverter() } };
        var stateInfo = (System.Text.Json.Serialization.Metadata.JsonTypeInfo<WorkspaceDocumentAuxiliaryState>)
            typeof(WorkspaceDocumentAuxiliaryStateJsonConverter).GetProperty("TypeInfo",
                BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        Require(ReferenceEquals(stateInfo, typeof(WorkspaceDocumentAuxiliaryStateJsonConverter)
                .GetProperty("TypeInfo", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)),
            "Workspace metadata was not reused.");
        foreach (var type in new[] { typeof(IReadOnlyList<CharacterCareerLoadoutPreset>),
            typeof(IReadOnlyList<CharacterCareerGearSaleReceipt>), typeof(Sr5RecoveryLedger) })
            Require(stateInfo.Options.GetTypeInfo(type).Kind == System.Text.Json.Serialization.Metadata.JsonTypeInfoKind.None,
                "An optional Career section eagerly expanded its object/collection metadata.");

        CheckState(state);
        CheckState(new());
        CheckState(state with
        {
            CharacterCareerLoadoutPresets = [new(Guid.Parse("12345678-1234-1234-1234-123456789abc"),
                "é<&\n", [new("gear", "fingerprint", true)])],
            Sr5NaturalRecovery = new([]),
            ExtensionData = new Dictionary<string, JsonElement>
            { ["FutureLedger"] = JsonSerializer.SerializeToElement(new { Decimal = 1.2300m, Values = new[] { "é", "<&" } }) }
        });
        // Empty collections are present sections, not the same wire value as null.
        foreach (var property in typeof(WorkspaceDocumentAuxiliaryState).GetProperties()
            .Where(property => property.PropertyType.IsGenericType
                && property.PropertyType.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)))
            CheckState(JsonSerializer.Deserialize<WorkspaceDocumentAuxiliaryState>(
                "{\"" + property.Name + "\":[]}")!);
        foreach (string json in new[] { "{}", "{\"CharacterCareerLoadoutPresets\":null}",
            "{\"future\":{\"x\":1.00}}", "{\"charactercreationcompletiondrafts\":[]}" })
        {
            var expected = JsonSerializer.Deserialize<WorkspaceDocumentAuxiliaryState>(json)!;
            var actual = JsonSerializer.Deserialize<WorkspaceDocumentAuxiliaryState>(json, options)!;
            Require(JsonSerializer.Serialize(expected) == JsonSerializer.Serialize(actual)
                && WorkspaceDocumentAuxiliaryState.HasSafeExtensionData(expected)
                    == WorkspaceDocumentAuxiliaryState.HasSafeExtensionData(actual),
                "Default unknown-field or case-shadow rejection semantics changed.");
        }
        foreach (string json in new[] { "{\"CharacterCareerLoadoutPresets\":{}}",
            "{\"Sr5NaturalRecovery\":[]}" })
        {
            Require(ThrowsJson(() => JsonSerializer.Deserialize<WorkspaceDocumentAuxiliaryState>(json))
                && ThrowsJson(() => JsonSerializer.Deserialize<WorkspaceDocumentAuxiliaryState>(json, options)),
                "Deferred section accepted a malformed shape.");
        }

        var entry = state.CharacterCreationCompletionDrafts!.Single();
        Type commandType = typeof(CharacterCreationCompletionDraftRules).Assembly.GetType(
            "Chummer.Contracts.Characters.CharacterCreationCompletionDraftCommandDigest", throwOnError: true)!;
        var commandInfo = stateInfo.Options.GetTypeInfo(commandType);
        var capture = typeof(CharacterCreationFinalizationDigest).GetMethod("CaptureDefaultJson",
            BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(commandType);
        foreach (bool confirmed in new[] { false, true })
        foreach (var review in new CharacterCreationCompletionDraftReview?[] { entry.Baseline.Review, null })
        {
            string schema = "schema<&é\n", key = "key\"\\";
            var legacy = new { Schema = schema, Mode = "editable-creation", Review = review,
                KeyDigest = key, ExplicitlyConfirmed = confirmed };
            object command = Activator.CreateInstance(commandType, [schema, "editable-creation", review, key, confirmed])!;
            using var captured = (JsonDocument)capture.Invoke(null, [command])!;
            Require(captured.RootElement.GetRawText() == JsonSerializer.Serialize(legacy)
                && JsonSerializer.Serialize(command, commandInfo) == JsonSerializer.Serialize(legacy)
                && CharacterCreationCompletionDraftRules.CommandDigest(schema, review!, key, confirmed)
                    == CharacterCreationFinalizationDigest.Compute(legacy),
                "Named command root changed exact wire bytes, null handling or canonical digest.");
        }
        CheckDefaultCapture(entry.Receipt);
        CheckDefaultCapture(entry.Baseline.Review);
        CheckCanonicalShapeAlternation9411(state);
        CheckStartupReplayContracts9175(entry.Baseline.SelectedReplay);
        Console.WriteLine("PASS startup JSON contracts: generated selection, wire/digest equivalence, strict replay negatives");

        void CheckState(WorkspaceDocumentAuxiliaryState value)
        {
            byte[] expected = JsonSerializer.SerializeToUtf8Bytes(value);
            Require(expected.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(value, options)),
                "Generated auxiliary writer changed default wire bytes.");
            JsonElement captured = WorkspaceDocumentAuxiliaryStateJsonConverter.CaptureAuxiliaryState(value);
            Require(captured.GetRawText() == System.Text.Encoding.UTF8.GetString(expected),
                "Continuation capture changed default wire bytes.");
            var first = WorkspaceDocumentAuxiliaryStateJsonConverter.RestoreAuxiliaryState(captured);
            var second = WorkspaceDocumentAuxiliaryStateJsonConverter.RestoreAuxiliaryState(captured);
            Require(expected.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(first))
                && expected.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(second))
                && !ReferenceEquals(first, second),
                "Continuation copies lost fields or shared the candidate graph.");
            if (first.CharacterCreationCompletionDrafts is { Count: > 0 })
                Require(!ReferenceEquals(first.CharacterCreationCompletionDrafts, second.CharacterCreationCompletionDrafts),
                    "Continuation copies shared a populated draft history.");
            if (first.ExtensionData is { Count: > 0 })
                Require(!ReferenceEquals(first.ExtensionData, second.ExtensionData),
                    "Continuation copies shared extension data.");
            var decoded = JsonSerializer.Deserialize<WorkspaceDocumentAuxiliaryState>(expected, options)!;
            Require(expected.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(decoded))
                && WorkspaceDocumentAuxiliaryStateDigest.Compute(decoded)
                    == CharacterCreationFinalizationDigest.Compute(value)["sha256:".Length..],
                "Auxiliary roundtrip lost data or changed canonical digest.");
        }

        static void CheckDefaultCapture<T>(T value)
        {
            var method = typeof(CharacterCreationFinalizationDigest).GetMethod("CaptureDefaultJson",
                BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(typeof(T));
            using var captured = (JsonDocument)method.Invoke(null, [value])!;
            Require(captured.RootElement.GetRawText() == JsonSerializer.Serialize(value)
                && CharacterCreationFinalizationDigest.Compute(value)
                    == CharacterCreationFinalizationDigest.Compute(JsonSerializer.SerializeToElement(value)),
                "Generated default capture or digest differs from its reflection contract.");
        }

        static bool ThrowsJson(Action action)
        {
            try { action(); return false; }
            catch (JsonException) { return true; }
        }
    }

    private static void CheckCompletionInputJson9429(CharacterCreationCompletionReviewInputs inputs)
    {
        Check(inputs);
        Check(inputs.Skills);
        Check(inputs.Magic);
        Check(inputs.Lifestyles);
        Check(inputs.Contacts);
        Check<CharacterCreationCompletionReviewInputs?>(null);
        Check<CharacterCreationSkillsCompletionInputs?>(null);
        Check<CharacterCreationMagicResonanceCompletionInputs?>(null);
        Check<CharacterCreationLifestylesCompletionInputs?>(null);
        Check<CharacterCreationContactsCompletionInputs?>(null);
        // Object roots must retain their ordinary runtime-type serialization.
        Check<object>(inputs);

        string original = JsonSerializer.Serialize(inputs);
        var copy = WorkspaceDocumentAuxiliaryStateJsonConverter.DetachCreationCompletion(inputs);
        Require(!ReferenceEquals(copy, inputs) && !ReferenceEquals(copy.Contacts, inputs.Contacts)
            && !ReferenceEquals(copy.Contacts.Qualities.Authority.Options, inputs.Contacts.Qualities.Authority.Options),
            "Generated Creation copy shared a nested authority collection.");
        var options = (System.Collections.IList)copy.Contacts.Qualities.Authority.Options;
        Require(options.Count > 0, "SETUP full fixture has no quality authority options.");
        object? first = options[0];
        string digest = CharacterCreationFinalizationDigest.Compute(copy);
        options[0] = null;
        Require(CharacterCreationFinalizationDigest.Compute(copy) != digest
            && JsonSerializer.Serialize(inputs) == original
            && JsonSerializer.Serialize(WorkspaceDocumentAuxiliaryStateJsonConverter.DetachCreationCompletion(inputs)) == original,
            "Generated metadata hid a nested mutation or a detached copy contaminated another observation.");
        options[0] = first;
        Require(CharacterCreationFinalizationDigest.Compute(copy) == digest,
            "Generated input capture retained a value from an earlier call.");

        static void Check<T>(T value)
        {
            var capture = typeof(CharacterCreationFinalizationDigest).GetMethod("CaptureDefaultJson",
                BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(typeof(T));
            using var captured = (JsonDocument)capture.Invoke(null, [value])!;
            string expected = JsonSerializer.Serialize(value);
            Require(captured.RootElement.GetRawText() == expected
                && JsonSerializer.Serialize(WorkspaceDocumentAuxiliaryStateJsonConverter.DetachCreationCompletion(value)) == expected
                && CharacterCreationFinalizationDigest.Compute(value)
                    == CharacterCreationFinalizationDigest.Compute(JsonSerializer.SerializeToElement(value)),
                "Generated Creation inputs changed default wire bytes, canonical digest or detached roundtrip.");
        }
    }

    private static void CheckCanonicalShapeAlternation9411(WorkspaceDocumentAuxiliaryState savedState)
    {
        // Exercise alternating same-sized layouts, late name mismatches, stable
        // duplicate keys, capacity overflow and nested/sibling scratch reuse.
        string[] shapes =
        [
            "{\"z\":1.2300,\"a\":{\"z\":false,\"a\":null}}",
            "{\"z\":\"<&é\",\"b\":[{\"y\":2,\"x\":1}]}",
            "{\"a\":2,\"z\":3}",
            "{\"z\":1.00,\"a\":2,\"z\":3.0}",
            "{\"z\":4,\"c\":true}",
            "{\"z\":5,\"d\":[]}",
            "{\"z\":6,\"é\":\"\\u00e9\"}",
            "{\"z\":7,\"a\":{\"z\":8,\"a\":{\"x\":1,\"w\":2}}}"
        ];
        string alternating = "[" + string.Join(",", Enumerable.Range(0, 96)
            .Select(index => shapes[index % shapes.Length])) + "]";
        string deep = "{\"z\":1,\"a\":2}";
        for (int i = 0; i < 20; i++) deep = "{\"z\":" + deep + ",\"a\":0}";
        foreach (string json in new[] { alternating, deep, JsonSerializer.Serialize(savedState) })
        {
            using var document = JsonDocument.Parse(json);
            Require(CharacterCreationFinalizationDigest.Compute(document.RootElement)
                    == ReferenceDigest(document.RootElement),
                "Alternating canonical layouts changed complete current-value digest bytes.");
        }

        // Neither a previous call nor identical property layouts can hide an
        // in-place change to a nested value in the caller's graph.
        var values = new List<Dictionary<string, string>>
        {
            new() { ["z"] = "first", ["a"] = "original" },
            new() { ["z"] = "second", ["b"] = "original" },
            new() { ["z"] = "third", ["a"] = "original" }
        };
        string before = CharacterCreationFinalizationDigest.Compute(values);
        values[2]["a"] = "changed";
        string changed = CharacterCreationFinalizationDigest.Compute(values);
        Require(changed != before && changed == ReferenceDigest(JsonSerializer.SerializeToElement(values)),
            "Canonical layout reuse concealed a current nested value mutation.");
        values[2]["a"] = "original";
        Require(CharacterCreationFinalizationDigest.Compute(values) == before,
            "Canonical layout reuse retained data from an earlier call.");

        static string ReferenceDigest(JsonElement value)
        {
            using var bytes = new MemoryStream();
            using (var writer = new Utf8JsonWriter(bytes)) Write(value, writer);
            return "sha256:" + Convert.ToHexStringLower(
                System.Security.Cryptography.SHA256.HashData(bytes.ToArray()));
        }

        static void Write(JsonElement value, Utf8JsonWriter writer)
        {
            if (value.ValueKind == JsonValueKind.Object)
            {
                writer.WriteStartObject();
                foreach (JsonProperty property in value.EnumerateObject()
                    .OrderBy(property => property.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    Write(property.Value, writer);
                }
                writer.WriteEndObject();
            }
            else if (value.ValueKind == JsonValueKind.Array)
            {
                writer.WriteStartArray();
                foreach (JsonElement item in value.EnumerateArray()) Write(item, writer);
                writer.WriteEndArray();
            }
            else value.WriteTo(writer);
        }
    }

    private static void CheckStartupReplayContracts9175(CharacterCreationCompletionReplayArchive archive)
    {
        Type codec = typeof(CharacterCreationCompletionDraftTransaction).Assembly.GetType(
            "Chummer.Application.Characters.CharacterCreationCompletionReplayCodec", throwOnError: true)!;
        var decode = codec.GetMethod("TryDecode", BindingFlags.Static | BindingFlags.NonPublic)!;
        var encode = codec.GetMethod("TryEncode", BindingFlags.Static | BindingFlags.NonPublic)!;
        var read = codec.GetMethod("TryReadPayload", BindingFlags.Static | BindingFlags.NonPublic)!;
        var strict = (JsonSerializerOptions)codec.GetField("Options", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        Type payloadType = codec.GetNestedType("Payload", BindingFlags.NonPublic)!;
        Require(strict.TypeInfoResolver is System.Text.Json.Serialization.JsonSerializerContext
            && ReferenceEquals(strict.GetTypeInfo(payloadType), strict.GetTypeInfo(payloadType)),
            "Replay metadata did not use its cached generated strict contract.");
        var reflection = new JsonSerializerOptions(strict)
        { TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver() };
        object?[] decoded = [archive, null, null];
        Require((bool)decode.Invoke(null, decoded)!, "Existing replay archive no longer decodes.");
        object?[] encoded = [decoded[1], decoded[2], null];
        Require((bool)encode.Invoke(null, encoded)! && archive == (CharacterCreationCompletionReplayArchive)encoded[2]!,
            "Generated replay changed existing compressed bytes, encoding, size or digest.");
        object payload = Activator.CreateInstance(payloadType, [decoded[1], decoded[2]])!;
        byte[] legacy = JsonSerializer.SerializeToUtf8Bytes(payload, payloadType, reflection);
        Require(legacy.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(payload, payloadType, strict)),
            "Generated replay writer differs from the old strict reflection bytes.");
        var roundtrip = JsonSerializer.Deserialize(legacy, payloadType, strict)!;
        Require(legacy.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(roundtrip, payloadType, reflection)),
            "Generated replay reader lost a field or changed a computed property.");
        var original = System.Text.Json.Nodes.JsonNode.Parse(legacy)!.AsObject();
        foreach (string member in new[] { "Bootstrap", "Witness" })
        {
            var missing = original.DeepClone().AsObject(); missing.Remove(member);
            RejectTyped(missing.ToJsonString());
            var nullValue = original.DeepClone().AsObject(); nullValue[member] = null;
            RejectTyped(nullValue.ToJsonString());
            var nestedMissing = original.DeepClone().AsObject(); nestedMissing[member]!.AsObject().Remove("Schema");
            RejectTyped(nestedMissing.ToJsonString());
            var nestedNull = original.DeepClone().AsObject(); nestedNull[member]!["Schema"] = null;
            RejectTyped(nestedNull.ToJsonString());
        }
        var unknown = original.DeepClone().AsObject(); unknown["Future"] = 1;
        RejectTyped(unknown.ToJsonString());
        RejectRetained("{\"Bootstrap\":null,\"Bootstrap\":null,\"Witness\":null}");
        RejectRetained(" " + System.Text.Encoding.UTF8.GetString(legacy)); // exact bytes, not just equivalent JSON
        object?[] invalidDigest = [archive with { UncompressedDigest = new string('0', 64) }, null, null];
        Require(!(bool)decode.Invoke(null, invalidDigest)! && invalidDigest[1] is null && invalidDigest[2] is null,
            "Replay digest corruption exposed decoded authority.");
        object?[] invalidLength = [archive with { UncompressedBytes = archive.UncompressedBytes + 1 }, null, null];
        Require(!(bool)decode.Invoke(null, invalidLength)!, "Replay accepted a decoded-length lie.");

        void RejectTyped(string json)
        {
            foreach (var options in new[] { reflection, strict })
            {
                bool rejected = false;
                try { _ = JsonSerializer.Deserialize(json, payloadType, options); }
                catch (JsonException) { rejected = true; }
                Require(rejected, "Replay required/null/unknown-member rejection changed.");
            }
            RejectRetained(json);
        }

        void RejectRetained(string json)
        {
            object?[] args = [System.Text.Encoding.UTF8.GetBytes(json), null, false];
            bool rejected;
            try { rejected = !(bool)read.Invoke(null, args)!; }
            catch (TargetInvocationException exception) when (exception.InnerException is JsonException)
            { rejected = true; }
            Require(rejected && args[1] is null, "Replay admitted malformed or non-exact retained bytes.");
        }
    }

    public static async Task RunStartupShellReuseAsync(string contentRoot)
    {
        CheckStartupOverviewDiagnostic9258();
        foreach (var (method, created) in new[]
        {
            (CharacterCreationBuildMethods.Priority, false),
            (CharacterCreationBuildMethods.SumToTen, false),
            (CharacterCreationBuildMethods.Karma, false),
            (CharacterCreationBuildMethods.LifeModules, false),
            (CharacterCreationBuildMethods.Priority, true)
        })
        {
            int rosterReads = 0;
            var owners = new ControlledLinkedOwner();
            owners.Set(OwnerScope.LocalSingleUser);
            var metrics = new List<BootstrapProductionStage>();
            StartupFinalizationOverviewProbe? finalization = null;
            StartupFoundationOverviewProbe? foundation = null;
            await using var runtime = new NativeRewardRuntime(contentRoot,
                // Exercise the same owner-bound Creation projections as MauiProgram.
                // The default reduced factory cannot establish real restore behavior.
                productionCreationOverview: true,
                linkedOwners: owners,
                finalizationDecorator: actual => finalization = new(actual, owners.Capture(), metrics),
                foundationReaderDecorator: actual => foundation = new(actual, owners.Capture(), metrics),
                beforeShellWorkspaceList: () => Interlocked.Increment(ref rosterReads));
            var imported = await runtime.Client.ImportAsync(new WorkspaceImportDocument($"""
                <character><name>Cold restore fixture</name><gameedition>SR5</gameedition>
                <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
                <buildmethod>{method}</buildmethod><createdversion>5.225.0</createdversion>
                <appversion>5.225.0</appversion><created>{created}</created><karma>30</karma><nuyen>1000</nuyen>
                <improvements/><contacts/><expenses/><notes>Restoration must not edit this.</notes></character>
                """, "sr5"), default);
            Require((await runtime.Client.SaveAsync(imported.Id, default)).Success, "Cold fixture did not save.");
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            string before = JsonSerializer.Serialize(store.Get(imported.Id).Value!);
            Require(runtime.Presenter.State.Profile is null, "Cold fixture accidentally initialized its presenter.");
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            await runtime.Coordinator.InitializeAsync().WaitAsync(TimeSpan.FromSeconds(20));
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            var state = runtime.Coordinator.State;
            Console.WriteLine($"Cold restore method={method} created={created}: shell roster reads={rosterReads}, elapsedMs={elapsed.ElapsedMilliseconds}");
            foreach (var metric in metrics)
                Console.WriteLine("STARTUP_PRODUCTION_STAGE " + JsonSerializer.Serialize(metric));
            bool sharedFoundation = !created && method == CharacterCreationBuildMethods.LifeModules;
            Require(finalization is not null && finalization.OverviewCalls == (created || sharedFoundation ? 0 : 1),
                "Cold restore must preserve the app's shared Core overview composition.");
            Require(foundation is not null && foundation.OverviewCalls == (sharedFoundation ? 1 : 0)
                    && foundation.LoadCalls == 0,
                "Life Modules must share one Foundation overview read; unrelated methods must not load its catalog.");
            if (sharedFoundation)
            {
                Require(foundation!.LastOverview?.Foundation?.Value is not null
                        && ReferenceEquals(state.CreationFoundation, foundation.LastOverview.Foundation.Value)
                        && ReferenceEquals(state.CreationContacts, foundation.LastOverview.Contacts.Value)
                        && ReferenceEquals(state.CreationLifestyles, foundation.LastOverview.Lifestyles.Value),
                    "Cold restore must display the actual owner-bound shared Core results, not discard or replace them.");
                // The shared reader includes the Priority finalizer's explicit
                // capability rejection. Life Modules uses its own typed
                // Foundation finalizer, not a synthetic Priority completion.
                Require(foundation.LastOverview!.Finalization.Outcome == CharacterCreationFinalizationOutcomes.Blocked
                        && foundation.LastOverview.Finalization.Blockers.Contains(CharacterCreationFinalizationBlockers.BuildMethodNotReady)
                        && state.CreationFinalization is null,
                    "Life Modules restore promoted an unevaluated Priority finalization rejection.");
            }
            else if (!created && method == CharacterCreationBuildMethods.Karma)
                Require(finalization!.LastOverview?.Finalization.Outcome == CharacterCreationFinalizationOutcomes.Blocked
                        && finalization.LastOverview.Finalization.Blockers.Contains(CharacterCreationFinalizationBlockers.BuildMethodUnsupported)
                        && state.CreationFinalization is null,
                    "Karma restore promoted an unsupported Priority finalization projection.");
            else
                Require(ReferenceEquals(state.CreationFinalization, finalization!.LastOverview?.Finalization.Value),
                    "Cold restore discarded or replaced the shared Core finalization projection.");
            if (!created && !sharedFoundation)
                Require(ReferenceEquals(state.CreationContacts, finalization!.LastOverview!.Contacts.Value)
                    && ReferenceEquals(state.CreationLifestyles, finalization.LastOverview.Lifestyles.Value),
                    "Startup must display the exact shared contact and lifestyle projections.");
            Require(state is { IsBusy: false, Error: null, Profile: not null }
                && state.Profile.Created == created && state.WorkspaceId == imported.Id
                && state.Profile.BuildMethod == method
                && runtime.Shell.State.ActiveWorkspaceId == imported.Id
                && runtime.Shell.State.OwnerContext == state.DisplayOwnerContext
                && state.Session.OwnerContext == state.DisplayOwnerContext
                && runtime.Coordinator.CaptureInitialPhoneRouteReadiness().Kind == PhoneInitialRouteReadinessKind.Ready,
                "Cold restore lost its exact owner, runner, method or ready route.");
            Require((state.CreationFoundation is not null)
                    == (!created && method == CharacterCreationBuildMethods.LifeModules),
                "Production restore must retain Life Modules foundation without loading it for other methods.");
            Require(JsonSerializer.Serialize(store.Get(imported.Id).Value!) == before,
                "Startup shell reuse changed the persisted runner.");
            Require(rosterReads == 1,
                $"Cold restore repeated the presenter's completed shell roster read: {rosterReads} reads.");
            await runtime.Coordinator.InitializeAsync();
            Require(rosterReads == 1, "Already initialized startup repeated its roster read.");
            var owner = state.DisplayOwnerContext!.Value;
            var shell = runtime.Shell.State;
            Require(RunnerSessionCoordinator.CanReuseRestoredShellContext(owner, imported.Id, state, shell),
                "Completed exact startup did not admit reuse.");
            foreach (var invalid in new[]
            {
                state with { IsBusy = true }, state with { Error = "Incomplete load" },
                state with { Profile = null }, state with { WorkspaceId = null },
                state with { DisplayOwnerContext = null },
                state with { DisplayOwnerContext = new OwnerContextStamp(owner.Owner,
                    owner.AuthorityInstanceId, owner.TransitionRevision + 2) }
            })
                Require(!RunnerSessionCoordinator.CanReuseRestoredShellContext(owner, imported.Id, invalid, shell),
                    "Incomplete or owner-ABA display incorrectly skipped Shell synchronization.");
            foreach (var invalid in new[]
            {
                shell with { IsBusy = true }, shell with { Error = "Incomplete Shell" },
                shell with { ActiveWorkspaceId = null }, shell with { OpenWorkspaces = [] },
                shell with { OwnerContext = null },
                shell with { OwnerContext = new OwnerContextStamp(owner.Owner,
                    owner.AuthorityInstanceId, owner.TransitionRevision + 2) }
            })
                Require(!RunnerSessionCoordinator.CanReuseRestoredShellContext(owner, imported.Id, state, invalid),
                    "Incomplete or owner-ABA Shell incorrectly skipped synchronization.");
            Require(!RunnerSessionCoordinator.CanReuseRestoredShellContext(null, imported.Id, state, shell),
                "Unbound startup invented completed owner authority.");
            var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_shellSyncGate",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
            await gate.WaitAsync();
            Task retained;
            const string preferenceKey = "chummer.android.selected-workspace.v1";
            try
            {
                retained = (Task)typeof(RunnerSessionCoordinator).GetMethod("FinalizeShellAsync",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(runtime.Coordinator,
                    [false, CancellationToken.None, state, null])!;
                Require(!retained.IsCompleted, "Retained startup refresh did not wait for Shell admission.");
                await runtime.Presenter.LoadAsync(imported.Id, default);
                Require(!ReferenceEquals(runtime.Coordinator.State, state), "Reload did not replace the display.");
                runtime.Settings.Set(preferenceKey, "newer-selection");
            }
            finally { gate.Release(); }
            await retained;
            Require(runtime.Settings.Get(preferenceKey, string.Empty) == "newer-selection",
                "Queued retained refresh overwrote a newer selection after display replacement.");
            Require(JsonSerializer.Serialize(store.Get(imported.Id).Value!) == before,
                "Retained refresh/reload changed the saved runner.");
            Console.WriteLine("PASS cold runner restore reuses completed owner-bound shell synchronization without mutation");
        }
        await RunStartupShellFailureFallbackAsync(contentRoot);
    }

    // A decorator that hides this interface silently selects independent reads
    // in WorkspaceOverviewStateFactory and no longer profiles MauiProgram's path.
    private sealed class StartupFinalizationOverviewProbe(
        IOwnerBoundCharacterCreationFinalizationService actual,
        OwnerContextStamp expectedOwner, List<BootstrapProductionStage> metrics)
        : IOwnerBoundCharacterCreationFinalizationService, IOwnerBoundCharacterCreationOverviewReader
    {
        public int OverviewCalls { get; private set; }
        public CharacterCreationOverviewRead? LastOverview { get; private set; }

        public CharacterCreationOverviewRead? LoadOverview(OwnerContextStamp owner,
            CharacterWorkspaceId workspaceId, bool includePriorityDrafts)
        {
            Require(owner == expectedOwner, "Shared startup overview recaptured another owner.");
            OverviewCalls++;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                return LastOverview = ((IOwnerBoundCharacterCreationOverviewReader)actual)
                    .LoadOverview(owner, workspaceId, includePriorityDrafts);
            }
            finally
            {
                metrics.Add(new("finalization-shared-overview",
                    System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds));
            }
        }

        public CharacterCreationFinalizationResult<CharacterCreationFinalizationState> Load(
            OwnerContextStamp owner, CharacterCreationFinalizationLoadRequest request)
            => throw new InvalidOperationException("Startup must share its finalization overview read.");

        public CharacterCreationFinalizationResult<CharacterCreationFinalizationReview> Review(
            OwnerContextStamp owner, CharacterCreationFinalizationReviewRequest request)
            => throw new InvalidOperationException("Startup must not review finalization.");

        public CharacterCreationFinalizationResult<CharacterCreationFinalizationReceipt> Confirm(
            OwnerContextStamp owner, CharacterCreationFinalizationConfirmRequest request)
            => throw new InvalidOperationException("Startup must not confirm finalization.");

        public CharacterCreationFinalizationResult<CharacterCreationFinalizationReceipt> LookupReceipt(
            OwnerContextStamp owner, CharacterCreationFinalizationReceiptLookupRequest request)
            => throw new InvalidOperationException("Startup must not look up a finalization receipt.");
    }

    private sealed class StartupFoundationOverviewProbe(
        IOwnerBoundCharacterCreationLifeModuleFinalizationService actual,
        OwnerContextStamp expectedOwner, List<BootstrapProductionStage> metrics)
        : IOwnerBoundCharacterCreationLifeModuleFinalizationService, IOwnerBoundCharacterCreationOverviewReader
    {
        public CharacterCreationLifeModuleCatalogProjection? LoadSuggestionCatalog(OwnerContextStamp owner,
            CharacterCreationFoundationState foundation, string? expectedEnvironmentDigest = null)
        {
            Require(owner == expectedOwner, "Suggestion catalog read recaptured another owner.");
            return actual.LoadSuggestionCatalog(owner, foundation, expectedEnvironmentDigest);
        }

        public int OverviewCalls { get; private set; }
        public int LoadCalls { get; private set; }
        public CharacterCreationOverviewRead? LastOverview { get; private set; }

        public CharacterCreationOverviewRead? LoadOverview(OwnerContextStamp owner,
            CharacterWorkspaceId workspaceId, bool includePriorityDrafts)
        {
            Require(owner == expectedOwner, "Shared Foundation restore recaptured another owner.");
            Require(!includePriorityDrafts, "Life Modules restore requested unrelated Priority drafts.");
            OverviewCalls++;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                return LastOverview = ((IOwnerBoundCharacterCreationOverviewReader)actual)
                    .LoadOverview(owner, workspaceId, includePriorityDrafts);
            }
            finally
            {
                metrics.Add(new("foundation-shared-overview",
                    System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds));
            }
        }

        public CharacterCreationFoundationResult<CharacterCreationFoundationState> Load(
            OwnerContextStamp owner, CharacterWorkspaceId workspaceId)
        {
            Require(owner == expectedOwner, "Independent Foundation restore recaptured another owner.");
            LoadCalls++;
            return actual.Load(owner, workspaceId);
        }

        public CharacterCreationFoundationResult<CharacterCreationFoundationFinalizationPreview> Preview(
            OwnerContextStamp owner, CharacterCreationFoundationFinalizationPreviewRequest request)
            => throw new InvalidOperationException("Startup must not preview Life Modules finalization.");

        public CharacterCreationFoundationResult<CharacterCreationFoundationFinalizationReceipt> Confirm(
            OwnerContextStamp owner, CharacterCreationFoundationFinalizationConfirmRequest request)
            => throw new InvalidOperationException("Startup must not confirm Life Modules finalization.");
    }

    private static async Task RunStartupShellFailureFallbackAsync(string contentRoot)
    {
        int rosterReads = 0;
        bool failRead = true;
        var owners = new ControlledLinkedOwner();
        owners.Set(OwnerScope.LocalSingleUser);
        var owner = owners.Capture();
        await using var runtime = new NativeRewardRuntime(contentRoot,
            productionCreationOverview: true, linkedOwners: owners, beforeShellWorkspaceList: () =>
        {
            Interlocked.Increment(ref rosterReads);
            if (failRead) throw new IOException("Deliberate startup Shell read failure.");
        });
        var imported = await runtime.Client.ImportAsync(new WorkspaceImportDocument("""
            <character><name>Failed startup fixture</name><gameedition>SR5</gameedition>
            <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
            <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion>
            <appversion>5.225.0</appversion><created>False</created>
            <karma>30</karma><nuyen>1000</nuyen><improvements/><contacts/><expenses/></character>
            """, "sr5"), default);
        Require((await runtime.Client.SaveAsync(imported.Id, default)).Success, "Failed-startup fixture did not save.");
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        string before = JsonSerializer.Serialize(store.Get(imported.Id).Value!);
        string payload = Path.Combine(runtime.StateDirectory, "workspaces", imported.Id.Value + ".json");
        string payloadBefore = PayloadHash();
        CharacterOverviewState? failedState = null;
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            // Join the actual startup completion, including the progress observation.
            // Presenter.LoadAsync captures the injected IOException in its state;
            // the coordinator must report failure before latching initialization.
            var startup = runtime.Coordinator.BeginStartupInitialization();
            bool faulted = false;
            try { await startup.Completion.WaitAsync(TimeSpan.FromSeconds(20)); }
            catch (InvalidOperationException error) when (error.Message == "The selected runner could not be restored.")
            {
                faulted = true;
            }
            var runner = await startup.RestoringRunner.WaitAsync(TimeSpan.FromSeconds(10));
            failedState = runtime.Presenter.State;
            var readiness = runtime.Coordinator.CaptureInitialPhoneRouteReadiness();
            Console.WriteLine("STARTUP_FAILURE_PREDICATES " + JsonSerializer.Serialize(new
            {
                attempt, faulted, rosterReads,
                initialized = NativeAccountInitializationField<bool>(runtime, "_initialized"),
                pending = NativeAccountInitializationField<bool>(runtime, "_workspaceOwnerInitializationPending"),
                readiness = readiness.Kind.ToString(),
                presenterFault = failedState.Error == "Deliberate startup Shell read failure.",
                presenterOwnerRetired = failedState.DisplayOwnerContext is null,
                savedPayloadSha256 = PayloadHash()
            }));
            Require(faulted, "Failed restore completed successfully instead of leaving explicit retry available.");
            Require(rosterReads == attempt, "Failed restore reused or silently repeated a Shell read.");
            Require(failedState.Error == "Deliberate startup Shell read failure."
                && failedState.DisplayOwnerContext is null && failedState.WorkspaceId == imported.Id
                && failedState.Session.OwnerContext == owner && runtime.Shell.State.OwnerContext == owner
                && owners.Capture() == owner, "Failure was not the injected exact-owner presenter synchronization fault.");
            Require(!RunnerSessionCoordinator.CanReuseRestoredShellContext(owner, imported.Id, failedState, runtime.Shell.State),
                "Failed presenter synchronization was admitted for reuse.");
            // Progress is optional: the initial Shell bootstrap has no revisions,
            // so MatchesRoster can reject its row before LoadAsync. Still exercise
            // the open guard with the exact-owner failed row when no observation
            // was emitted; absent progress must not skip the no-openable check.
            var failedRunner = runner ?? new NativeStartupRunner(owner,
                failedState.OpenWorkspaces.Single(row => row.Id == imported.Id));
            Require(readiness.Kind == PhoneInitialRouteReadinessKind.Pending
                && runtime.Coordinator.State.Profile is null && runtime.Coordinator.State.WorkspaceId is null
                && failedRunner.Owner == owner && failedRunner.Workspace.Id == imported.Id
                && !runtime.Coordinator.CanOpenStartupRunner(failedRunner), "Failed restore exposed a ready/openable runner.");
            Require(!NativeAccountInitializationField<bool>(runtime, "_initialized")
                && NativeAccountInitializationField<Task?>(runtime, "_accountInitialization") is null
                && NativeAccountInitializationField<int>(runtime, "_workspaceOwnerInitializationScheduled") == 0
                && NativeAccountInitializationField<int>(runtime, "_workspaceOwnerInitializationRequested") == 0,
                "Failed restore latched startup or scheduled an implicit retry.");
            Require(PayloadHash() == payloadBefore && JsonSerializer.Serialize(store.Get(imported.Id).Value!) == before,
                "Failed startup synchronization changed saved bytes.");
        }

        failRead = false;
        await runtime.Coordinator.InitializeAsync().WaitAsync(TimeSpan.FromSeconds(20));
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        var recovered = runtime.Coordinator.State;
        Require(rosterReads == 3 && recovered is { Error: null, IsBusy: false, Profile: not null }
            && recovered.WorkspaceId == imported.Id && recovered.DisplayOwnerContext == owner
            && recovered.Session.OwnerContext == owner && recovered.Session.ActiveWorkspaceId == imported.Id
            && runtime.Shell.State.OwnerContext == owner && runtime.Shell.State.ActiveWorkspaceId == imported.Id
            && runtime.Coordinator.CaptureInitialPhoneRouteReadiness().Kind == PhoneInitialRouteReadinessKind.Ready,
            "Explicit retry did not perform a fresh read and restore the exact saved runner/owner.");
        await runtime.Coordinator.InitializeAsync();
        Require(rosterReads == 3, "Successful retry did not retain initialized startup.");

        const string preferenceKey = "chummer.android.selected-workspace.v1";
        runtime.Settings.Set(preferenceKey, "newer-selection");
        await FinalizeRetainedAsync(failedState!);
        Require(ReferenceEquals(runtime.Coordinator.State, recovered)
            && runtime.Settings.Get(preferenceKey, string.Empty) == "newer-selection",
            "Stale failed projection replaced the recovered runner or newer selection.");
        var retainedRunner = new NativeStartupRunner(owner, recovered.OpenWorkspaces.Single(row => row.Id == imported.Id));
        owners.Set(new OwnerScope("startup-failure-other-owner"));
        owners.Set(owner.Owner);
        Require(owners.Capture().Owner == owner.Owner && owners.Capture() != owner, "Owner ABA did not advance authority.");
        await FinalizeRetainedAsync(recovered);
        Require(runtime.Coordinator.CaptureInitialPhoneRouteReadiness().Kind != PhoneInitialRouteReadinessKind.Ready
            && runtime.Coordinator.State.Profile is null && !runtime.Coordinator.CanOpenStartupRunner(retainedRunner)
            && runtime.Settings.Get(preferenceKey, string.Empty) == "newer-selection" && rosterReads == 3,
            "Owner ABA revived a stale ready runner or overwrote the newer selection.");
        Require(PayloadHash() == payloadBefore && JsonSerializer.Serialize(store.Get(imported.Id).Value!) == before,
            "Retry or stale/owner-ABA finalization changed saved bytes.");
        Console.WriteLine("STARTUP_FAILURE_SAVED_PAYLOAD_SHA256 " + payloadBefore + " " + PayloadHash());
        Console.WriteLine("PASS failed startup Shell read faults before initialization; explicit retry restores exact owner without mutation");

        Task FinalizeRetainedAsync(CharacterOverviewState retained)
            => (Task)typeof(RunnerSessionCoordinator).GetMethod("FinalizeShellAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(runtime.Coordinator,
                [false, CancellationToken.None, retained, null])!;

        string PayloadHash()
        {
            using var stream = File.OpenRead(payload);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
        }
    }

    private static HomePage RenderAccountHome(NativeRewardRuntime runtime)
    {
        var page = new HomePage(runtime.Coordinator);
        typeof(HomePage).GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(page, null);
        return page;
    }

    private static async Task AssertAccountLinkWaitingAsync(NativeRewardRuntime runtime)
    {
        Require(runtime.Coordinator.Account.IsLoading, "Recovery test missed the actual Loading state.");
        var page = RenderAccountHome(runtime);
        var link = IssuedElements(page).OfType<Button>().Single(button => button.Text ==
            PhoneStrings.Get("LinkAccount", "Link account"));
        Require(!link.IsEnabled, "Home offers account linking while actual startup recovery is still active.");
        Require(IssuedElements(page).OfType<ActivityIndicator>().Any(indicator => indicator.IsRunning),
            "Home gives no visible account-recovery progress while linking is disabled.");
        // A retained control can still deliver an old event. It must not begin
        // another link or overwrite credentials while the real gate is held.
        await runtime.Coordinator.BeginAccountLinkAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Require(runtime.Coordinator.Notice == "Account recovery is still finishing.",
            "The stale link event did not report the actual pending recovery.");
    }

    private static void AssertAccountLinkSettled(NativeRewardRuntime runtime, bool linked)
    {
        Require(!runtime.Coordinator.Account.IsLoading && runtime.Coordinator.Account.IsLinked == linked
            && runtime.Coordinator.Notice != "Account recovery is still finishing.",
            "Finished account recovery left a permanent waiting notice.");
        var notice = typeof(RunnerSessionCoordinator).GetField("_notice", BindingFlags.NonPublic | BindingFlags.Instance)!;
        object? previousNotice = notice.GetValue(runtime.Coordinator);
        try
        {
            // Simulate completion between the old handler's Loading check and
            // its notice assignment. No account transition or relink is needed.
            notice.SetValue(runtime.Coordinator, "Account recovery is still finishing.");
            Require(runtime.Coordinator.Notice != "Account recovery is still finishing.",
                "A late stale-control notice resurrected completed account recovery.");
            notice.SetValue(runtime.Coordinator, "Unrelated saved action.");
            Require(runtime.Coordinator.Notice == "Unrelated saved action.",
                "Account completion hid an unrelated action notice.");
        }
        finally { notice.SetValue(runtime.Coordinator, previousNotice); }
        var page = RenderAccountHome(runtime);
        Require(!IssuedElements(page).OfType<ActivityIndicator>().Any(indicator => indicator.IsRunning),
            "Home retained account recovery progress after the real operation finished.");
        var links = IssuedElements(page).OfType<Button>().Where(button => button.Text ==
            PhoneStrings.Get("LinkAccount", "Link account")).ToArray();
        Require(linked ? links.Length == 0 : links is [{ IsEnabled: true }],
            "Home did not replace pending recovery with the actual linked/unlinked action.");
        Console.WriteLine("PASS account recovery UI settles without relinking, lost readiness or stale waiting notice");
    }

    private static void RunInitialPhoneRoutePolicyCases()
    {
        var owner = new OwnerContextStamp(OwnerScope.LocalSingleUser, "initial-phone-route-test", 1);
        var workspace = new CharacterWorkspaceId("1f5c4717d6a642ac80f6767a14a93498");
        var pending = new PhoneInitialRouteReadiness(PhoneInitialRouteReadinessKind.Pending, owner, null, false);
        var ready = new PhoneInitialRouteReadiness(PhoneInitialRouteReadinessKind.Ready, owner, workspace, true);
        var policy = new PhoneInitialRoutePolicy();
        for (int index = 0; index < 20; index++)
        {
            policy.Observe(pending);
            Require(!policy.TryResolve(pending) && !policy.IsRetired,
                "Pending readiness consumed the initial route or admitted a profile.");
        }
        Require(policy.TryResolve(ready) && !policy.TryResolve(ready),
            "Settled startup did not resolve exactly once.");
        Console.WriteLine("PASS initial route pending and duplicate notifications resolve exactly once");

        policy = new();
        policy.Observe(pending);
        policy.ObserveNavigation(null, "//runners", isDefaultRunnersPage: true);
        policy.ObserveNavigation("//implicit-root", "//implicit-root/runners", isDefaultRunnersPage: true);
        Require(!policy.IsRetired && !policy.TryResolve(pending),
            "Initial Shell default-item attachment was mistaken for a user departure.");
        Require(policy.TryResolve(ready), "Default Shell settling lost the pending automatic route.");
        policy = new();
        policy.Observe(pending);
        policy.ObserveNavigation("//runners", "//more", isDefaultRunnersPage: true);
        policy.ObserveNavigation("//more", "//runners", isDefaultRunnersPage: false);
        Require(!policy.TryResolve(ready), "Leaving and returning to Home revived initial routing.");
        Console.WriteLine("PASS initial Shell default navigation is distinct from user destination ABA");

        foreach (string boundary in new[] { "user-navigation-ABA", "unload", "cancel", "navigation-failure" })
        {
            policy = new();
            policy.Observe(pending);
            policy.Retire();
            Require(!policy.TryResolve(ready), "A late callback revived initial navigation after " + boundary);
            Console.WriteLine("PASS initial route superseded by " + boundary);
        }
        foreach (string boundary in new[] { "owner-change", "owner-ABA", "owner-unavailable" })
        {
            policy = new();
            policy.Observe(pending);
            var changed = pending with { Owner = boundary == "owner-unavailable" ? null
                : new OwnerContextStamp(new OwnerScope("route-other-owner"), owner.AuthorityInstanceId,
                    owner.TransitionRevision + 1) };
            policy.Observe(changed);
            var returned = ready with { Owner = new OwnerContextStamp(owner.Owner, owner.AuthorityInstanceId,
                owner.TransitionRevision + 2) };
            Require(!policy.TryResolve(boundary == "owner-ABA" ? returned : ready),
                "Queued initial navigation survived " + boundary);
            Console.WriteLine("PASS initial route rejects " + boundary);
        }
        policy = new();
        var unavailable = new PhoneInitialRouteReadiness(PhoneInitialRouteReadinessKind.Unavailable, null, null, false);
        Require(!policy.TryResolve(unavailable) && policy.IsRetired && !policy.TryResolve(ready),
            "Unavailable startup waited for or adopted a later unrelated account owner.");
        Console.WriteLine("PASS unknown initial owner stays Home without adopting later authority");
    }

    private static async Task RunDelayedInitialPhoneRouteCaseAsync(string contentRoot, bool navigateAway)
    {
        using var fixture = new ActualAccountFixture();
        await fixture.Owner.InitializeAsync();
        var owners = new DeniedStartupOwner(fixture.Owner);
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            accountService: fixture.Account);
        // Seed through the real owner-bound client and store, but do not load or
        // initialize either presenter. The coordinator must restore this row.
        var imported = await runtime.Client.ImportAsync(new WorkspaceImportDocument("""
            <character><name>Initial route saved runner</name><gameedition>SR5</gameedition>
            <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
            <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion>
            <appversion>5.225.0</appversion><created>True</created><karma>30</karma><nuyen>1000</nuyen>
            <improvements/><contacts/><expenses/><notes>Initial route must never mutate this.</notes></character>
            """, "sr5"), default);
        Require((await runtime.Client.SaveAsync(imported.Id, default)).Success, "Initial route seed did not save.");
        var before = new FileWorkspaceStore(runtime.StateDirectory).Get(imported.Id).Value!;
        string beforeBytes = JsonSerializer.Serialize(before);
        Require(runtime.Presenter.State.Profile is null, "Seed bypassed the actual startup presenter restoration.");
        var accountGate = (SemaphoreSlim)typeof(Chummer.Android.Platform.AndroidAccountLinkService).GetField("_gate",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.Account)!;
        int heldAccountGate = 0;
        owners.BeforeFirstDenial = () =>
        {
            // Local hydration has finished before Core requests this lease.
            // Hold the real background account initializer until the test has
            // observed Pending; its first genuine notification will resume it.
            Require(accountGate.Wait(0), "The post-hydration account gate was unexpectedly occupied.");
            Volatile.Write(ref heldAccountGate, 1);
        };
        owners.Deny = true;
        var policy = new PhoneInitialRoutePolicy();
        var callbacks = new ConcurrentQueue<Action>();
        int routeCount = 0;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void QueueObservation(object? sender, EventArgs args)
        {
            PhoneInitialRouteReadiness observation = runtime.Coordinator.CaptureInitialPhoneRouteReadiness();
            policy.Observe(observation);
            // Match MainShell's non-reentrant event boundary: observers enqueue
            // work, and the UI later captures the current state again.
            callbacks.Enqueue(() =>
            {
                var current = runtime.Coordinator.CaptureInitialPhoneRouteReadiness();
                if (policy.TryResolve(current))
                {
                    Require(current.Owner == fixture.Owner.Capture() && current.WorkspaceId == imported.Id
                        && current.HasProfile, "Initial route selected a stale owner or runner.");
                    routeCount++;
                }
            });
            if (observation.Kind == PhoneInitialRouteReadinessKind.Ready) ready.TrySetResult();
        }
        runtime.Coordinator.Changed += QueueObservation;
        try
        {
            await runtime.Coordinator.InitializeAsync().WaitAsync(TimeSpan.FromSeconds(20));
            Require(Volatile.Read(ref heldAccountGate) == 1 && !AccountStartupTask(runtime.Coordinator).IsCompleted
                && runtime.Coordinator.CaptureInitialPhoneRouteReadiness().Kind == PhoneInitialRouteReadinessKind.Pending
                && NativeAccountInitializationField<bool>(runtime, "_workspaceOwnerInitializationPending"),
                "The denied admission did not exercise real pending owner initialization.");
            while (callbacks.TryDequeue(out Action? early)) early();
            Require(routeCount == 0 && !policy.IsRetired, "Pending actual startup chose the empty Home terminal state.");
            await AssertAccountLinkWaitingAsync(runtime);

            var activationGate = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_workspaceActivationGate",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
            await activationGate.WaitAsync();
            try
            {
                owners.Deny = false;
                if (Interlocked.Exchange(ref heldAccountGate, 0) == 1) accountGate.Release();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                AssertAccountLinkSettled(runtime, linked: false);
                Require(runtime.Coordinator.CaptureInitialPhoneRouteReadiness().Kind == PhoneInitialRouteReadinessKind.Pending
                    && !ready.Task.IsCompleted && routeCount == 0,
                    "Account callback re-entered the gated native initialization or routed inline.");
                if (navigateAway) policy.Retire(); // A leave-and-return cannot revive this intent.
            }
            finally { activationGate.Release(); }

            await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
            await AwaitNativeAccountOwnerInitializationAsync(runtime, fixture, fixture.Owner.Capture());
            Require(routeCount == 0, "An account callback performed UI routing before dispatch.");
            while (callbacks.TryDequeue(out Action? callback)) callback();
            QueueObservation(null, EventArgs.Empty);
            while (callbacks.TryDequeue(out Action? repeated)) repeated();
            Require(routeCount == (navigateAway ? 0 : 1), "Initial route was lost, replayed, or ignored user navigation.");
            RequireNativeAccountDisplay(runtime, fixture, fixture.Owner.Capture(), imported.Id, "initial route readiness");
            var after = new FileWorkspaceStore(runtime.StateDirectory).Get(imported.Id).Value!;
            Require(beforeBytes == JsonSerializer.Serialize(after)
                && after.ContentRevision == before.ContentRevision && after.SavedRevision == before.SavedRevision
                && fixture.Requests == 0,
                "Initial route changed durable bytes/revisions or waited for Hub.");
            Console.WriteLine("PASS actual delayed owner startup restores unchanged runner and "
                + (navigateAway ? "preserves user navigation" : "routes once only after UI dispatch"));
        }
        finally
        {
            owners.Deny = false;
            if (Interlocked.Exchange(ref heldAccountGate, 0) == 1) accountGate.Release();
            runtime.Coordinator.Changed -= QueueObservation;
        }
    }

    private static async Task RunUnknownRecoveringInitialPhoneRouteCaseAsync(string contentRoot)
    {
        using var seed = new ActualAccountFixture();
        await seed.Account.InitializeAsync();
        await seed.LinkAsync("initial-route-linked", "initial-route-grant");
        using var restart = seed.Restart();
        await restart.Owner.InitializeAsync();
        OwnerContextStamp beforeOwner = restart.Owner.Capture();
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: restart.Owner,
            accountService: restart.Account);
        var imported = await runtime.Client.ImportAsync(new WorkspaceImportDocument("""
            <character><name>Legacy owner startup runner</name><gameedition>SR5</gameedition>
            <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
            <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion>
            <appversion>5.225.0</appversion><created>True</created><karma>30</karma><nuyen>1000</nuyen>
            <improvements/><contacts/><expenses/><notes>Keep this saved owner-bound row.</notes></character>
            """, "sr5"), default);
        Require((await runtime.Client.SaveAsync(imported.Id, default)).Success, "Legacy startup seed did not save.");
        string before = JsonSerializer.Serialize(new FileWorkspaceStore(runtime.StateDirectory)
            .Get(beforeOwner.Owner, imported.Id).Value!);
        Require(runtime.Presenter.State.Profile is null, "Legacy fixture manually initialized the presenter.");
        restart.Metadata.Rows.Remove("chummer.account.grant-owner.v1");
        await restart.Owner.InitializeAsync();
        Require(!restart.Owner.Capture().IsValid, "Missing local owner binding still exposed owner authority.");
        var statusStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseStatus = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        restart.BeforeStatus = async ct =>
        {
            statusStarted.TrySetResult();
            await releaseStatus.Task.WaitAsync(ct);
        };
        var policy = new PhoneInitialRoutePolicy();
        void Observe(object? sender, EventArgs args)
        {
            var observation = runtime.Coordinator.CaptureInitialPhoneRouteReadiness();
            policy.Observe(observation);
            if (observation.Kind == PhoneInitialRouteReadinessKind.Ready) ready.TrySetResult();
        }
        runtime.Coordinator.Changed += Observe;
        try
        {
            await runtime.Coordinator.InitializeAsync().WaitAsync(TimeSpan.FromSeconds(20));
            await statusStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var pending = runtime.Coordinator.CaptureInitialPhoneRouteReadiness();
            Require(pending.Kind == PhoneInitialRouteReadinessKind.Pending && pending.Owner is null
                && !policy.TryResolve(pending) && !policy.IsRetired && !ready.Task.IsCompleted
                && runtime.Presenter.State.Profile is null && !runtime.Coordinator.IsBusy,
                "In-flight legacy owner recovery consumed initial navigation, exposed data, or blocked Home.");
            await AssertAccountLinkWaitingAsync(runtime);
            var activationGate = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_workspaceActivationGate",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
            await activationGate.WaitAsync();
            try
            {
                releaseStatus.TrySetResult();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                AssertAccountLinkSettled(runtime, linked: true);
                Require(restart.Owner.Capture().IsValid && restart.Owner.Capture().Owner == beforeOwner.Owner
                    && runtime.Coordinator.CaptureInitialPhoneRouteReadiness().Kind == PhoneInitialRouteReadinessKind.Pending
                    && !policy.IsRetired && !ready.Task.IsCompleted,
                    "Authenticated owner recovery bypassed the pending native hydration barrier.");
            }
            finally { activationGate.Release(); }
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
            await AwaitNativeAccountOwnerInitializationAsync(runtime, restart, restart.Owner.Capture());
            var settled = runtime.Coordinator.CaptureInitialPhoneRouteReadiness();
            Require(settled.Owner == restart.Owner.Capture() && settled.WorkspaceId == imported.Id && settled.HasProfile
                && policy.TryResolve(settled) && !policy.TryResolve(settled) && restart.Requests == 1,
                "The same authenticated grant did not restore and resolve the exact initial runner once.");
            Require(before == JsonSerializer.Serialize(new FileWorkspaceStore(runtime.StateDirectory)
                .Get(beforeOwner.Owner, imported.Id).Value!), "Legacy startup routing changed saved bytes or revisions.");
            Console.WriteLine("PASS actual unknown legacy owner stays pending until authenticated recovery and native hydration settle");
        }
        finally
        {
            releaseStatus.TrySetResult();
            runtime.Coordinator.Changed -= Observe;
        }
    }

    private static async Task RunEmptyAndUnknownInitialPhoneRouteCasesAsync(string contentRoot)
    {
        foreach (bool corrupt in new[] { false, true })
        {
            using var seed = new ActualAccountFixture();
            if (corrupt)
            {
                // Corrupt an actual linked credential bundle, not an orphan
                // owner row in an otherwise empty store. The latter is an
                // explicitly recoverable incomplete grant that becomes Local.
                await seed.Account.InitializeAsync();
                await seed.LinkAsync("initial-route-corrupt", "initial-route-corrupt-grant");
                Require(seed.Owner.Capture().IsValid && seed.Account.Snapshot.IsLinked,
                    "Corrupt startup fixture did not first establish a real linked grant.");
                seed.Metadata.Rows["chummer.account.grant-owner.v1"] = "{corrupt";
            }
            using var fixture = seed.Restart();
            int requestsBeforeStartup = fixture.Requests;
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: fixture.Owner,
                accountService: fixture.Account);
            await runtime.Coordinator.InitializeAsync().WaitAsync(TimeSpan.FromSeconds(20));
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            if (!corrupt) await AwaitNativeAccountOwnerInitializationAsync(runtime, fixture, fixture.Owner.Capture());
            PhoneInitialRouteReadiness observation = runtime.Coordinator.CaptureInitialPhoneRouteReadiness();
            var policy = new PhoneInitialRoutePolicy();
            Require(observation.WorkspaceId is null && !observation.HasProfile
                && fixture.Requests == requestsBeforeStartup && !runtime.Coordinator.IsBusy,
                "Empty/unknown initial owner invented a runner or required Hub.");
            if (corrupt)
                Require(observation.Kind == PhoneInitialRouteReadinessKind.Unavailable
                    && !fixture.Owner.Capture().IsValid && !policy.TryResolve(observation) && policy.IsRetired
                    && fixture.Metadata.Rows.GetValueOrDefault("chummer.account.grant-owner.v1") == "{corrupt",
                    "Corrupt credentials invented Local or retained an auto-navigation intent.");
            else
                Require(observation.Kind == PhoneInitialRouteReadinessKind.Ready
                    && policy.TryResolve(observation) && !policy.TryResolve(observation),
                    "Known empty owner did not settle exactly once on Home.");
            Console.WriteLine("PASS actual initial route " + (corrupt ? "corrupt owner stays usable Home" : "known empty owner settles on Home"));
        }
    }

    private static void AttachEmptyRunnerScroll(BuildPage page)
    {
        // A managed Window has no platform handler to complete the Runner
        // tab's scroll reset. Acknowledge only that presentation request.
        foreach (var scroll in IssuedElements(page).OfType<ScrollView>())
            scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
    }

    private static async Task ClickRetiredCreateAsync(IssuedPageUiContext ui, Button button)
    {
        // MAUI may suppress the event entirely after retirement disables the
        // button. Drain any real callback without requiring a disabled tap to run.
        ((IButtonController)button).SendClicked();
        await JoinIssuedPageAsync(ui.DrainDispatchedAsyncVoidAsync());
    }

    public static async Task RunEmptyRunnerCreateGuardsAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var owners = new ControlledLinkedOwner();
            owners.Set(OwnerScope.LocalSingleUser);
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                localRosterMetadata: true);
            var page = new BuildPage(runtime.Coordinator);
            AttachEmptyRunnerScroll(page);
            var window = new Window(page);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            void Render() => typeof(BuildPage).GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(page, null);
            void AssertNoCreate(string reason)
            {
                Render();
                Require(!IssuedElements(page).OfType<Button>().Any(button => button.AutomationId == "build-new-runner")
                    && IssuedElements(page).OfType<Button>().Any(button => button.Text == PhoneStrings.Get("OpenFile", "Open file")),
                    reason);
            }
            Require(runtime.Coordinator.CaptureInitialPhoneRouteReadiness().Kind == PhoneInitialRouteReadinessKind.Pending,
                "Uninitialized empty-roster fixture was already confirmed.");
            AssertNoCreate("Pending ownership was treated as an empty roster, or lost Open file.");
            await runtime.Coordinator.InitializeAsync().WaitAsync(TimeSpan.FromSeconds(20));
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            try
            {
                var owner = owners.Capture();
                var retained = IssuedElements(page).OfType<Button>()
                    .Single(button => button.AutomationId == "build-new-runner");
                Require(retained.IsVisible && retained.IsEnabled,
                    "Confirmed empty owner lost its create action.");

                // Change only the test authority. Keep the old control and old
                // presenter session to exercise the click's own owner check.
                owners.Set(new OwnerScope("empty-runner-other-owner"));
                await ClickRetiredCreateAsync(ui, retained);
                Require(runtime.Coordinator.State.ActiveDialog is null,
                    "A retained empty-roster action created under another account.");
                AssertNoCreate("A different-account roster was presented as confirmed empty.");
                owners.Set(owner.Owner);
                Require(owners.Capture() != owner, "Empty-roster owner ABA did not advance authority.");
                await ClickRetiredCreateAsync(ui, retained);
                AssertNoCreate("Returning to the same account revived an unconfirmed empty roster.");

                owners.Set(default);
                Require(runtime.Coordinator.CaptureInitialPhoneRouteReadiness().Kind == PhoneInitialRouteReadinessKind.Unavailable,
                    "Invalid owner fixture did not become unavailable.");
                AssertNoCreate("Unavailable ownership was treated as empty, or lost Open file.");
                Require(runtime.Coordinator.State.ActiveDialog is null && alerts.Titles.Count == 0
                    && runtime.Coordinator.State.Profile is null && runtime.Coordinator.State.OpenWorkspaces.Count == 0,
                    "Rejected empty-roster actions opened a dialog or invented a runner.");
            }
            finally { IssuedPageLifecycle(page, "OnDisappearing"); }
            Console.WriteLine("PASS empty Runner action rejects pending, unavailable, different-account and owner-ABA rosters");
        });
    }

    public static async Task RunEmptyLocalFirstSaveOfflineReopenAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            string directory = Directory.CreateTempSubdirectory("chummer-empty-first-save-").FullName;
            using var seed = new ActualAccountFixture();
            CharacterWorkspaceId id;
            try
            {
                await using (var saved = new NativeRewardRuntime(contentRoot, linkedOwners: seed.Owner,
                    accountService: seed.Account, retainedStateDirectory: directory, retainedRuleSources: true,
                    localRosterMetadata: true, creationBootstrap: true, productionCreationOverview: true))
                {
                    await saved.Coordinator.InitializeAsync().WaitAsync(TimeSpan.FromSeconds(20));
                    await AccountStartupTask(saved.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                    await AwaitNativeAccountOwnerInitializationAsync(saved, seed, seed.Owner.Capture());
                    var empty = saved.Coordinator.CaptureInitialPhoneRouteReadiness();
                    var policy = new PhoneInitialRoutePolicy();
                    Require(empty.Kind == PhoneInitialRouteReadinessKind.Ready && empty.WorkspaceId is null
                        && !empty.HasProfile && policy.TryResolve(empty) && !policy.TryResolve(empty)
                        && seed.Owner.Capture().Owner == OwnerScope.LocalSingleUser
                        && saved.Coordinator.State.OpenWorkspaces.Count == 0 && seed.Requests == 0,
                        "Empty local startup did not settle without an account or runner.");

                    var runners = new RunnersPage(saved.Coordinator);
                    typeof(HomePage).GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!
                        .Invoke(runners, null);
                    Require(IssuedElements(runners).OfType<Button>()
                        .Single(button => button.AutomationId == "home-new-runner").IsEnabled,
                        "The empty Runners destination lost its fresh-create entrypoint.");

                    // Visit the empty Runner tab as well as the default Runners
                    // destination and exercise its real create click.
                    var page = new BuildPage(saved.Coordinator);
                    AttachEmptyRunnerScroll(page);
                    var window = new Window(page);
                    using var alerts = new IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    // The same managed MAUI modal host used by Home's test;
                    // no Android handler or installed-device result is implied.
                    var navigation = new NavigationPage(new ContentPage()).Navigation;
                    ((NavigationProxy)page.Navigation).Inner = navigation;
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    var cultureBefore = CultureInfo.CurrentUICulture;
                    try
                    {
                        Button? retired = null;
                        foreach (var (culture, createText, openText) in new[]
                        {
                            ("en", "New runner", "Open file"),
                            ("de-AT", "Neuer Runner", "Datei öffnen"),
                            ("es-MX", "Nuevo runner", "Abrir archivo")
                        })
                        {
                            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                            typeof(BuildPage).GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!
                                .Invoke(page, null);
                            var actions = IssuedElements(page).OfType<Button>().ToArray();
                            var create = actions.Single(button => button.AutomationId == "build-new-runner");
                            Require(actions.Length == 2 && create.IsVisible && create.IsEnabled && create.Text == createText
                                && actions.Any(button => button.IsVisible && button.IsEnabled && button.Text == openText),
                                "The empty Runner tab needs localized create and file actions.");
                            retired ??= create;
                        }
                        Require(!retired!.IsEnabled, "Replaced empty-roster action remained enabled.");
                        await ClickRetiredCreateAsync(ui, retired);
                        Require(saved.Coordinator.State.ActiveDialog is null,
                            "Replaced empty-roster action opened creation.");
                        var departed = IssuedElements(page).OfType<Button>()
                            .Single(button => button.AutomationId == "build-new-runner");
                        IssuedPageLifecycle(page, "OnDisappearing");
                        await ClickRetiredCreateAsync(ui, departed);
                        Require(!departed.IsEnabled && saved.Coordinator.State.ActiveDialog is null,
                            "Departed empty-roster action opened creation.");
                        CultureInfo.CurrentUICulture = cultureBefore;
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                        var current = IssuedElements(page).OfType<Button>()
                            .Single(button => button.AutomationId == "build-new-runner");
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(current.SendClicked).WaitAsync(TimeSpan.FromSeconds(20)));
                        Require(alerts.Titles.Count == 0
                            && navigation.ModalStack.Single() is NavigationPage { CurrentPage: NativeDialogPage },
                            "Empty Runner creation did not open exactly one canonical dialog.");
                        await navigation.PopModalAsync();
                    }
                    finally
                    {
                        CultureInfo.CurrentUICulture = cultureBefore;
                        IssuedPageLifecycle(page, "OnDisappearing");
                    }
                    Require(saved.Coordinator.State.ActiveDialog?.Id == "dialog.new_character",
                        "The empty local guest could not open canonical creation.");
                    await saved.Coordinator.UpdateDialogFieldAsync("newCharacterName", "First local runner");
                    await saved.Coordinator.UpdateDialogFieldAsync("newCharacterBuildMethod", "Priority");
                    await saved.Coordinator.ExecuteDialogActionAsync("create_character");
                    var created = saved.Coordinator.State;
                    id = created.WorkspaceId ?? throw new InvalidOperationException("Fresh creation returned no runner.");
                    Require(created.ActiveDialog is null && created.Profile?.Created == false
                        && created.Rules?.GameEdition == "SR5" && created.Error is null
                        && saved.Coordinator.CanSaveToolbarRunner,
                        "Fresh SR5 creation did not reach a savable local draft.");
                    await saved.Coordinator.SaveAsync();
                    var row = new FileWorkspaceStore(directory).Get(id).Value;
                    Require(saved.Coordinator.HasDurableSaveNotice && row is not null
                        && row.SavedRevision > 0 && row.SavedRevision == row.ContentRevision
                        && seed.Requests == 0 && !seed.Account.Snapshot.IsLinked,
                        "First local Save did not durably save the fresh SR5 runner without an account.");
                }

                string path = Directory.EnumerateFiles(directory, id.Value + ".json", SearchOption.AllDirectories).Single();
                byte[] before = File.ReadAllBytes(path);
                using var restarted = seed.Restart();
                await using var reopened = new NativeRewardRuntime(contentRoot, linkedOwners: restarted.Owner,
                    accountService: restarted.Account, retainedStateDirectory: directory, retainedRuleSources: true,
                    localRosterMetadata: true, creationBootstrap: true, productionCreationOverview: true);
                await reopened.Coordinator.InitializeAsync().WaitAsync(TimeSpan.FromSeconds(20));
                await AccountStartupTask(reopened.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                await AwaitNativeAccountOwnerInitializationAsync(reopened, restarted, restarted.Owner.Capture());
                var roster = reopened.Coordinator.State;
                Require(roster.Profile is null && roster.OpenWorkspaces.Single().Id == id
                    && reopened.Coordinator.CaptureInitialPhoneRouteReadiness() is
                        { Kind: PhoneInitialRouteReadinessKind.Ready, WorkspaceId: null, HasProfile: false },
                    "Offline restart did not expose the first saved runner on the metadata-only roster.");
                var rosterPage = new BuildPage(reopened.Coordinator);
                typeof(BuildPage).GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(rosterPage, null);
                Require(!IssuedElements(rosterPage).OfType<Button>().Any(button => button.AutomationId == "build-new-runner")
                    && IssuedElements(rosterPage).OfType<Button>().Any(button => button.Text == PhoneStrings.Get("OpenFile", "Open file")),
                    "A saved, unselected runner was mistaken for an empty roster, or lost Open file.");
                var activation = await reopened.Coordinator.SwitchWorkspaceAsync(roster.OpenWorkspaces.Single());
                Require(activation?.Matches(reopened.Coordinator.State, NativeWorkspaceActivationKind.WorkspaceSwitch) == true
                    && reopened.Coordinator.State.WorkspaceId == id && reopened.Coordinator.State.Profile?.Created == false
                    && reopened.Coordinator.State.Rules?.GameEdition == "SR5"
                    && reopened.Coordinator.State.OpenWorkspaces.Single().Id == id
                    && restarted.Owner.Capture().Owner == OwnerScope.LocalSingleUser
                    && !restarted.Account.Snapshot.IsLinked && restarted.Requests == 0,
                    "Offline guest could not reopen the same saved SR5 draft without another creation or account.");
                Require(File.ReadAllBytes(path).SequenceEqual(before),
                    "Offline startup or reopen changed the first saved runner bytes.");
                Console.WriteLine("PASS empty local roster creates SR5, saves once and reopens the same unchanged draft offline");
            }
            finally { Directory.Delete(directory, true); }
        });
    }

    // Denial-only fault injection models a contended non-reentrant lease. It
    // never manufactures a stamp or grants authority the actual account denies.
    private sealed class DeniedStartupOwner(AndroidAccountOwnerContextAccessor actual) : IOwnerContextLeaseAccessor
    {
        internal volatile bool Deny;
        internal Action? BeforeFirstDenial;
        public OwnerScope Current => actual.Current;
        public OwnerContextStamp Capture() => actual.Capture();
        public bool TryAcquire(OwnerContextStamp expected, [NotNullWhen(true)] out IOwnerContextLease? lease)
        {
            lease = null;
            if (!Deny) return actual.TryAcquire(expected, out lease);
            Interlocked.Exchange(ref BeforeFirstDenial, null)?.Invoke();
            return false;
        }
    }
}
