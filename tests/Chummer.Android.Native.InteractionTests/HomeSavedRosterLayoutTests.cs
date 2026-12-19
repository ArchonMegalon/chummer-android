using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using Chummer.Android.Native;
using Chummer.Contracts.Workspaces;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;

internal static partial class AfterRunAuthorityHarness
{
    private static async Task CheckHomeCreationAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (bool linked in new[] { false, true })
            {
                using var seed = new ActualAccountFixture();
                await seed.Owner.InitializeAsync();
                if (linked) await seed.LinkAsync("native-account-A", "native-grant-A");
                using var account = seed.Restart();
                await using var saved = new NativeRewardRuntime(contentRoot, linkedOwners: account.Owner,
                    accountService: account.Account, localRosterMetadata: true, localRunnerAdoption: true, creationBootstrap: true);
                HomePage page = linked ? new HomePage(saved.Coordinator) : new RunnersPage(saved.Coordinator);
                var window = new Window(page);
                using var alerts = new IssuedPageAlerts(page, window);
                var navigation = new NavigationPage(new ContentPage()).Navigation;
                ((NavigationProxy)page.Navigation).Inner = navigation;
                Button? Find(string id) => IssuedElements(page).OfType<Button>().SingleOrDefault(b => b.AutomationId == id);
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(45));
                await AccountStartupTask(saved.Coordinator).WaitAsync(TimeSpan.FromSeconds(25));
                await ui.DrainDispatchedAsyncVoidAsync();
                const string retryId = "home-local-runner-adoption-retry";
                Require(Find(retryId) is null, "A loaded empty roster asked for a retry.");
                if (linked)
                {
                    var owner = account.Owner.Capture();
                    var writer = (SemaphoreSlim)account.Account.GetType()
                        .GetField("_credentialCommitGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(account.Account)!;
                    var reads = (SemaphoreSlim)account.Owner.GetType()
                        .GetField("_scheduledReadGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(account.Owner)!;
                    await writer.WaitAsync();
                    Task<NativeLocalRunnerAdoptionRecoveryState> check;
                    try
                    {
                        check = saved.LocalAdoption!.RecoverPendingStateAsync(owner);
                        Require(SpinWait.SpinUntil(() => reads.CurrentCount == 0 || check.IsCompleted, TimeSpan.FromSeconds(5))
                            && !check.IsCompleted, "Credential contention was classified as a roster failure.");
                    }
                    finally { writer.Release(); }
                    Require(await check.WaitAsync(TimeSpan.FromSeconds(5)) == NativeLocalRunnerAdoptionRecoveryState.None,
                        "An ordinary linked startup invented a transfer.");
                    string directory = Path.Combine(saved.StateDirectory, "local-runner-book-adoptions",
                        OriginAdoptionFiles.Digest(owner.Owner.NormalizedValue));
                    Directory.CreateDirectory(directory);
                    string invalid = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".json");
                    File.WriteAllText(invalid, "{");
                    await saved.Coordinator.RetryLocalRunnerAdoptionsAsync();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    var retry = Find(retryId);
                    Require(retry is { IsVisible: true } && retry.Text == PhoneStrings.Get("LocalRunnerAdoptionUnavailable",
                        "Retry loading runners"), "A failed read did not offer recovery.");
                    Task pending;
                    using (await account.Owner.PauseScheduledReadsAsync(default))
                    {
                        pending = ui.BeginAsyncVoid(((IButtonController)retry!).SendClicked);
                        Require(!retry.IsVisible && !pending.IsCompleted, "Retry stayed visible while loading.");
                    }
                    await pending.WaitAsync(TimeSpan.FromSeconds(30));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(Find(retryId) is { IsVisible: true } && File.ReadAllText(invalid) == "{",
                        "An unreadable journal was dropped or admitted.");
                    File.Delete(invalid); // Synthetic fixture only. Next tap should recover the now-readable roster.
                }
                for (int attempt = 1; attempt <= 2; attempt++)
                {
                    var create = Find("home-new-runner");
                    Require(create is { IsEnabled: true }, "New runner was unavailable.");
                    await ui.BeginAsyncVoid(((IButtonController)create!).SendClicked).WaitAsync(TimeSpan.FromSeconds(30));
                    Require(navigation.ModalStack.Single() is NavigationPage { CurrentPage: NativeDialogPage }
                        && saved.Coordinator.State.ActiveDialog?.Id == "dialog.new_character"
                        && alerts.Messages.Count == 0 && Find(retryId) is null, "New runner did not open exactly once.");
                    // Simulate a platform dismissal without a NativeDialogPage.Closed callback.
                    await navigation.PopModalAsync();
                    await saved.Coordinator.CloseDialogAsync();
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
                IssuedPageLifecycle(page, "OnDisappearing");
                GC.KeepAlive(window);
            }
        });
        Console.WriteLine("PASS Home New runner, linked credential contention, failure-only retry and modal dismissal.");
    }

    public static async Task RunHomeSavedRosterLayoutAsync(string contentRoot)
    {
        await CheckHomeCreationAsync(contentRoot);
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            string directory = Directory.CreateTempSubdirectory("chummer-home-saved-layout-").FullName;
            CultureInfo previousCulture = CultureInfo.CurrentUICulture;
            using var seed = new ActualAccountFixture();
            await seed.Owner.InitializeAsync();
            var ids = new List<CharacterWorkspaceId>();
            try
            {
                await using (var saved = new NativeRewardRuntime(contentRoot,
                    linkedOwners: seed.Owner, accountService: seed.Account,
                    retainedStateDirectory: directory, localRosterMetadata: true))
                {
                    var empty = new RunnersPage(saved.Coordinator);
                    var emptyWindow = new Window(empty);
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(empty, "OnAppearing"))
                        .WaitAsync(TimeSpan.FromSeconds(30));
                    Require(saved.Coordinator.State.Profile is null
                        && saved.Coordinator.State.OpenWorkspaces.Count == 0,
                        "Fresh Home fixture did not start with an empty roster.");
                    foreach (string culture in new[] { "en", "de-AT", "es-MX" })
                    {
                        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                        Render(empty);
                        Button[] buttons = Buttons(empty);
                        var tools = buttons.Single(button => button.AutomationId == "home-runner-tools");
                    Require(tools.Text == "⋮" && tools.Parent is Grid && Grid.GetColumn(tools) == 1
                        && tools.MinimumWidthRequest >= 48 && tools.MinimumHeightRequest >= 48
                        && SemanticProperties.GetDescription(tools) == PhoneStrings.Get("HomeRunnerTools", "More runner actions"),
                        "The runner menu must be a labelled, tappable overflow button in the header.");
                    var refresh = buttons.Single(button => button.AutomationId == "home-refresh-local-runners");
                    Require(refresh.Parent is VerticalStackLayout { IsVisible: false },
                        "Local file tools crowded the empty runner list.");
                    ((IButtonController)tools).SendClicked();
                    Require(refresh.Parent is VerticalStackLayout { IsVisible: true } && refresh.IsEnabled,
                        "Device list refresh became inaccessible under More runner actions.");
                    ((IButtonController)tools).SendClicked();
                    Require(!buttons.Any(IsSavedOpen)
                            && buttons.Single(button => button.AutomationId == "home-new-runner").IsEnabled
                            && HasLabel(empty, "HomeNoRunner", "No runner open")
                            && HasLabel(empty, "HomeStartDetail", "Open a file, link your account, or start a runner."),
                            $"Empty Home lost its localized onboarding in {culture}.");
                    }
                    IssuedPageLifecycle(empty, "OnDisappearing");
                    GC.KeepAlive(emptyWindow);

                    foreach (bool created in new[] { false, true })
                    {
                        var imported = await saved.Client.ImportAsync(new WorkspaceImportDocument($"""
                            <character><name>Home layout {(created ? "Career" : "Creation")}</name>
                            <alias>Saved {(created ? "career" : "draft")}</alias><gameedition>SR5</gameedition>
                            <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
                            <buildmethod>Karma</buildmethod><createdversion>5.225.0</createdversion>
                            <appversion>5.225.0</appversion><created>{created}</created><karma>30</karma><nuyen>1000</nuyen>
                            <improvements/><contacts/><expenses/></character>
                            """, "sr5"), default);
                        Require((await saved.Client.SaveAsync(imported.Id, default)).Success,
                            "Home layout fixture could not save a runner.");
                        ids.Add(imported.Id);
                    }
                }

                var persisted = ids.Select(id => Directory.EnumerateFiles(directory,
                    id.Value + ".json", SearchOption.AllDirectories).Single())
                    .ToDictionary(path => path, File.ReadAllBytes);
                using var restarted = seed.Restart();
                await using var runtime = new NativeRewardRuntime(contentRoot,
                    linkedOwners: restarted.Owner, accountService: restarted.Account,
                    retainedStateDirectory: directory, localRosterMetadata: true);
                var page = new RunnersPage(runtime.Coordinator);
                var window = new Window(page);
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"))
                    .WaitAsync(TimeSpan.FromSeconds(30));
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                Require(restarted.Requests == 0 && runtime.Coordinator.State.Profile is null
                    && runtime.Coordinator.State.WorkspaceId is null
                    && runtime.Coordinator.State.OpenWorkspaces.Count == ids.Count,
                    "Restarted Home opened a runner, contacted the account service, or lost saved rows.");

                foreach (string culture in new[] { "en", "de-AT", "es-MX" })
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                    Render(page);
                    AssertSavedRows(page, ids);
                    Require(!Buttons(page).Any(button => button.AutomationId == "home-open-current-runner")
                        && !HasLabel(page, "HomeCurrent", "Current")
                        && !HasLabel(page, "HomeNoRunner", "No runner open")
                        && !HasLabel(page, "HomeStartDetail", "Open a file, link your account, or start a runner."),
                        $"Saved-only Home retained empty Current guidance in {culture}.");
                    var visible = Buttons(page).Where(b => b.IsVisible && b.Parent is not VerticalStackLayout { IsVisible: false }).ToArray();
                    Require(visible[0].AutomationId == "home-runner-tools" && IsSavedOpen(visible[1]),
                        "A named saved runner must be first below the overflow header.");
                    TraceOrder(page, "restarted-saved-only", culture);
                }
                Require(persisted.All(pair => File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)),
                    "Rendering the restarted Home mutated saved runner bytes.");
                Require(runtime.Coordinator.State.Profile is null && runtime.Coordinator.State.WorkspaceId is null,
                    "Rendering the saved roster automatically selected a runner.");

                foreach (var (id, created) in ids.Zip(new[] { false, true }))
                {
                    await runtime.Presenter.LoadAsync(id, default);
                    Require(runtime.Coordinator.State.WorkspaceId == id
                        && runtime.Coordinator.State.Profile?.Created == created,
                        "Current Home fixture did not select the expected Creation/Career runner.");
                    var beforeRender = persisted.Keys.ToDictionary(path => path, File.ReadAllBytes);
                    foreach (string culture in new[] { "en", "de-AT", "es-MX" })
                    {
                        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                        Render(page);
                        AssertSavedRows(page, ids.Where(other => other != id).ToArray());
                        Button[] buttons = Buttons(page);
                        Button current = buttons.Single(button => button.AutomationId == "home-open-current-runner");
                        Require(current.Text == (created ? PhoneStrings.Get("HomeOpenRunner", "Open runner")
                                : PhoneStrings.Get("HomeContinue", "Continue building"))
                            && current.IsEnabled && current.IsVisible
                            && buttons.Single(button => button.AutomationId == "home-delete-current-runner").IsVisible
                            && HasLabel(page, "HomeCurrent", "Current")
                            && !buttons.Any(button => button.AutomationId == SavedId(id))
                            && Array.IndexOf(buttons, current) < Array.FindIndex(buttons, IsSavedOpen),
                            $"Current Home lost its localized action/delete or duplicated the current runner in {culture}.");
                        TraceOrder(page, created ? "current-career" : "current-creation", culture);
                    }
                    Require(beforeRender.All(pair => File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)),
                        "Rendering current/other runner actions mutated saved runner bytes.");
                }
                IssuedPageLifecycle(page, "OnDisappearing");
                GC.KeepAlive(window);
                Console.WriteLine("PASS Home empty onboarding; managed account/runtime restart; saved rows after the overflow header and before file/new; current Creation/Career and distinct other rows; no render mutations or automatic selection");
            }
            finally
            {
                CultureInfo.CurrentUICulture = previousCulture;
                Directory.Delete(directory, true);
            }
        });

        static Button[] Buttons(HomePage page) => IssuedElements(page).OfType<Button>().ToArray();
        static bool IsSavedOpen(Button button) => button.AutomationId?.StartsWith("home-open-runner-", StringComparison.Ordinal) == true;
        static string SavedId(CharacterWorkspaceId id) => "home-open-runner-" + Convert.ToHexString(
            SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(id.Value))).ToLowerInvariant();
        static void Render(HomePage page) => typeof(HomePage).GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(page, null);
        static bool HasLabel(HomePage page, string key, string fallback) => IssuedElements(page).OfType<Label>()
            .Any(label => string.Equals(label.Text, PhoneStrings.Get(key, fallback), StringComparison.OrdinalIgnoreCase));
        static void AssertSavedRows(HomePage page, IReadOnlyCollection<CharacterWorkspaceId> expected)
        {
            Button[] buttons = Buttons(page);
            Button[] saved = buttons.Where(IsSavedOpen).ToArray();
            Require(saved.Length == expected.Count && expected.All(id => saved.Count(button => button.AutomationId == SavedId(id)) == 1)
                && saved.All(button => button.IsEnabled && button.IsVisible && !string.IsNullOrWhiteSpace(button.Text)),
                "Home must render exactly one visible, enabled, named action per other workspace.");
            foreach (string option in new[] { "home-import-portable-runner", "home-application-settings" })
                Require(buttons.Single(button => button.AutomationId == option).Parent is VerticalStackLayout { IsVisible: false },
                    $"A menu action crowded the roster: {option}.");
            foreach (string action in new[] { "home-open-file", "home-new-runner" })
            {
                int index = Array.FindIndex(buttons, button => button.AutomationId == action);
                Require(index >= 0 && saved.All(button => Array.IndexOf(buttons, button) < index),
                    $"A saved runner was rendered after {action}.");
            }
        }
        static void TraceOrder(HomePage page, string scenario, string culture) => Console.WriteLine(
            $"HOME_RENDER {scenario} {culture}: " + string.Join(" > ", Buttons(page)
                .Where(button => IsSavedOpen(button) || button.AutomationId is "home-open-current-runner" or "home-open-file"
                    or "home-new-runner" or "home-import-portable-runner" or "home-application-settings")
                .Select(button => button.AutomationId + "=" + button.Text)));
    }
}
